<#
  Article Editor: the writer's writing app.

  - Each article is kept separately and saves itself as they types. Works with no internet.
  - "Edit with Gemini" hands one article to Google's Gemini (free tier), which edits it for a
    small town Southern newspaper in the writer's own voice and leaves them a note on what it changed.
    If they're offline, the article waits, and the app asks them once they're back online.
  - They checks the edit side by side with their own (and can change it), or approves their own version as is.
  - Approved articles go to the publisher now, or at a day and time they pick.
    The background sender (Send-Scheduled.ps1) does the scheduled sending.

  Opening a Word file with it (drag onto the icon, or Send to > Article Editor) adds it as a new article.
  Runs on Windows PowerShell 5.1. Settings are in %LOCALAPPDATA%\ChatGPTEditor\config.json.
#>
param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Paths
)

. (Join-Path $PSScriptRoot 'Common.ps1')
[System.Windows.Forms.Application]::EnableVisualStyles()

# The background sender opens the app with this marker (never a real file path).
$FromSenderMarker = 'CGE:FROM-SENDER'
$fromSender = [bool]($Paths -contains $FromSenderMarker)
$filesToAdd = @($Paths | Where-Object { $_ -and $_ -ne $FromSenderMarker })

# Lets Windows treat this window and the pinned "Article Editor" icon as the same app on the taskbar.
try {
    Add-Type -Namespace CGE -Name AppId -MemberDefinition '[DllImport("shell32.dll")] public static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string id);'
    [void][CGE.AppId]::SetCurrentProcessExplicitAppUserModelID($AppUserModelId)
} catch { }

$config = Get-Config
if (-not $config) {
    if (-not $fromSender) { Show-Message "Article Editor isn't set up yet. Run the installer first." 'Warning' }
    exit 1
}
Initialize-DataFolders

# ---------------------------------------------------------------- only one copy open at a time

$appLock = Enter-Lock 'ChatGPTEditorApp' 0
if (-not $appLock) {
    # Already open. Add any files to the shared store; the open window picks them up shortly.
    if ($filesToAdd.Count -gt 0) {
        $added = @()
        foreach ($f in $filesToAdd) {
            try { $added += (Import-ArticleFromFile $f).Title } catch { Show-Message $_.Exception.Message 'Warning' }
        }
        if ($added.Count -gt 0) { Show-Message ("Added to Article Editor: " + ($added -join ', ') + ".`r`nIt will show in your list in a few seconds.") }
    } elseif (-not $fromSender) {
        Show-Message 'Article Editor is already open. Look for it on the taskbar at the bottom of the screen.'
    }
    exit 0
}

# ---------------------------------------------------------------- state

$script:current     = $null    # the article shown on the right
$script:loading     = $false   # true while filling the boxes, so that doesn't count as typing
$script:dirty       = $false   # typed since the last save
$script:busy        = $false   # a dialog or Gemini edit is running
$script:refreshing  = $false
$script:online      = $null
$script:askedThisConnection = $false
$script:asked       = @{}      # article id + status we already asked about this session
$script:lastSenderKick = [DateTime]::MinValue
$script:tick        = 0
$script:lastEditMessage = ''
$script:lastLimit   = ''
$BulkGapSeconds     = 8      # pause between articles in 'Edit all waiting' (free tier allows only a few a minute)

$EditableStatuses = @('Draft', 'WaitingForEdit')
$SendableStatuses = @('Approved', 'Scheduled', 'Missed', 'Problem')

# ---------------------------------------------------------------- the writing box
# A WPF text box gives spell check (red underlines) that works offline. If that can't load,
# fall back to a plain Windows text box.

$script:wpfBox = $null
$script:plainBox = $null
try {
    Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, WindowsFormsIntegration
    $script:wpfBox = New-Object System.Windows.Controls.TextBox
    $script:wpfBox.AcceptsReturn = $true
    $script:wpfBox.AcceptsTab = $true
    $script:wpfBox.TextWrapping = [System.Windows.TextWrapping]::Wrap
    $script:wpfBox.VerticalScrollBarVisibility = [System.Windows.Controls.ScrollBarVisibility]::Auto
    $script:wpfBox.FontFamily = New-Object System.Windows.Media.FontFamily('Segoe UI')
    $script:wpfBox.FontSize = 18
    $script:wpfBox.Padding = New-Object System.Windows.Thickness(8)
    $script:wpfBox.SpellCheck.IsEnabled = $true
    $editorControl = New-Object System.Windows.Forms.Integration.ElementHost
    $editorControl.Child = $script:wpfBox
} catch {
    Write-Log "Spell-check box unavailable, using a plain box: $($_.Exception.Message)"
    $script:wpfBox = $null
    $script:plainBox = New-Object System.Windows.Forms.RichTextBox
    $script:plainBox.Font = $TextFont
    $script:plainBox.DetectUrls = $false
    $editorControl = $script:plainBox
}
$editorControl.Dock = 'Fill'

function Get-EditorText {
    if ($script:wpfBox) { return $script:wpfBox.Text }
    return $script:plainBox.Text
}
function Set-EditorText([string]$Text) {
    $t = ConvertTo-WindowsNewlines $Text
    if ($script:wpfBox) { $script:wpfBox.Text = $t; $script:wpfBox.CaretIndex = 0; $script:wpfBox.ScrollToHome() }
    else { $script:plainBox.Text = $t }
}
function Set-EditorReadOnly([bool]$ReadOnly) {
    if ($script:wpfBox) {
        $script:wpfBox.IsReadOnly = $ReadOnly
        if ($ReadOnly) { $script:wpfBox.Background = [System.Windows.Media.Brushes]::WhiteSmoke } else { $script:wpfBox.Background = [System.Windows.Media.Brushes]::White }
    } else {
        $script:plainBox.ReadOnly = $ReadOnly
        if ($ReadOnly) { $script:plainBox.BackColor = [System.Drawing.Color]::WhiteSmoke } else { $script:plainBox.BackColor = [System.Drawing.Color]::White }
    }
}

# ---------------------------------------------------------------- the main window

$form = New-Object System.Windows.Forms.Form
$form.Text = $AppName
$form.Size = New-Object System.Drawing.Size(1250, 820)
$form.MinimumSize = New-Object System.Drawing.Size(900, 600)
$form.StartPosition = 'CenterScreen'
$form.Font = $BigFont
try { $form.Icon = [System.Drawing.Icon]::ExtractAssociatedIcon((Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe')) } catch { }

# Left side: the list of articles
$left = New-Object System.Windows.Forms.Panel
$left.Dock = 'Left'
$left.Width = 400
$left.Padding = New-Object System.Windows.Forms.Padding(10)

$listLabel = New-Object System.Windows.Forms.Label
$listLabel.Text = 'Your articles'
$listLabel.Dock = 'Top'
$listLabel.Height = 32
$listLabel.Font = New-Object System.Drawing.Font('Segoe UI', 13, [System.Drawing.FontStyle]::Bold)

$list = New-Object System.Windows.Forms.ListView
$list.View = 'Details'
$list.FullRowSelect = $true
$list.HideSelection = $false
$list.MultiSelect = $false
$list.HeaderStyle = 'Nonclickable'
$list.Dock = 'Fill'
[void]$list.Columns.Add('Title', 200)
[void]$list.Columns.Add('Where it is', 170)

$leftButtons = New-Object System.Windows.Forms.FlowLayoutPanel
$leftButtons.Dock = 'Bottom'
$leftButtons.Height = 160
$leftButtons.Padding = New-Object System.Windows.Forms.Padding(0, 8, 0, 0)

function New-Button([string]$Text, [int]$Width = 0) {
    $b = New-Object System.Windows.Forms.Button
    $b.Text = $Text
    $b.Height = 44
    if ($Width -gt 0) { $b.Width = $Width } else { $b.AutoSize = $true; $b.Padding = New-Object System.Windows.Forms.Padding(8, 0, 8, 0) }
    $b.Margin = New-Object System.Windows.Forms.Padding(0, 0, 8, 8)
    return $b
}

$btnNew    = New-Button 'New article' 180
$btnImport = New-Button 'Add a Word file' 180
$btnDelete = New-Button 'Delete' 180
$btnEditAll = New-Button 'Edit all waiting' 180
$btnEditAll.Visible = $false
$leftButtons.Controls.AddRange(@($btnNew, $btnImport, $btnDelete, $btnEditAll))

$left.Controls.Add($list)
$left.Controls.Add($listLabel)
$left.Controls.Add($leftButtons)
$list.BringToFront()

# Right side: title, banner, writing box, buttons
$right = New-Object System.Windows.Forms.Panel
$right.Dock = 'Fill'
$right.Padding = New-Object System.Windows.Forms.Padding(10)

$titleRow = New-Object System.Windows.Forms.Panel
$titleRow.Dock = 'Top'
$titleRow.Height = 46
$titleRow.Padding = New-Object System.Windows.Forms.Padding(0, 4, 0, 6)
$titleLabel = New-Object System.Windows.Forms.Label
$titleLabel.Text = 'Title:'
$titleLabel.Dock = 'Left'
$titleLabel.Width = 60
$titleLabel.TextAlign = 'MiddleLeft'
$titleBox = New-Object System.Windows.Forms.TextBox
$titleBox.Dock = 'Fill'
$titleBox.Font = New-Object System.Drawing.Font('Segoe UI', 14)
$titleRow.Controls.Add($titleBox)
$titleRow.Controls.Add($titleLabel)
$titleBox.BringToFront()

$banner = New-Object System.Windows.Forms.Label
$banner.Dock = 'Top'
$banner.Height = 76
$banner.Padding = New-Object System.Windows.Forms.Padding(10, 8, 10, 8)
$banner.BackColor = [System.Drawing.Color]::FromArgb(232, 240, 254)

$actions = New-Object System.Windows.Forms.FlowLayoutPanel
$actions.Dock = 'Bottom'
$actions.Height = 62
$actions.Padding = New-Object System.Windows.Forms.Padding(0, 10, 0, 0)

$btnEdit       = New-Button 'Edit with Gemini'
$btnApproveAs  = New-Button 'Approve as is'
$btnReview     = New-Button 'Check the edited version'
$btnSendNow    = New-Button 'Publish now (send to publisher)'
$btnSchedule   = New-Button 'Schedule to publish later'
$btnUnschedule = New-Button "Don't publish it after all"
$btnReopen     = New-Button 'Make changes'
$btnNewVersion = New-Button 'Start a new version'
$btnSaveWord   = New-Button 'Save as Word file'
$actionButtons = @($btnEdit, $btnApproveAs, $btnReview, $btnSendNow, $btnSchedule, $btnUnschedule, $btnReopen, $btnNewVersion, $btnSaveWord)
$actions.Controls.AddRange($actionButtons)
$btnEdit.BackColor = [System.Drawing.Color]::FromArgb(214, 234, 248)
$btnReview.BackColor = $btnEdit.BackColor
$btnSendNow.BackColor = $btnEdit.BackColor

$right.Controls.Add($editorControl)
$right.Controls.Add($banner)
$right.Controls.Add($titleRow)
$right.Controls.Add($actions)
$editorControl.BringToFront()

# Bottom status bar
$statusBar = New-Object System.Windows.Forms.StatusStrip
$statusBar.Font = $BigFont
$statusSaved = New-Object System.Windows.Forms.ToolStripStatusLabel
$statusSaved.Spring = $true
$statusSaved.TextAlign = 'MiddleLeft'
$statusWords = New-Object System.Windows.Forms.ToolStripStatusLabel
$statusOnline = New-Object System.Windows.Forms.ToolStripStatusLabel
[void]$statusBar.Items.Add($statusSaved)
[void]$statusBar.Items.Add($statusWords)
[void]$statusBar.Items.Add($statusOnline)

$form.Controls.Add($right)
$form.Controls.Add($left)
$form.Controls.Add($statusBar)
$right.BringToFront()

# ---------------------------------------------------------------- small dialogs

# A message with a few buttons. Returns the index of the button clicked, or -1 if closed.
function Show-Choice([string]$Text, [string[]]$Buttons) {
    $dlg = New-Object System.Windows.Forms.Form
    $dlg.Text = $AppName
    $dlg.Font = $BigFont
    $dlg.StartPosition = 'CenterParent'
    $dlg.FormBorderStyle = 'FixedDialog'
    $dlg.MaximizeBox = $false
    $dlg.MinimizeBox = $false
    $dlg.ClientSize = New-Object System.Drawing.Size(640, 250)

    $label = New-Object System.Windows.Forms.Label
    $label.Text = $Text
    $label.Location = New-Object System.Drawing.Point(20, 20)
    $label.Size = New-Object System.Drawing.Size(600, 150)
    $dlg.Controls.Add($label)

    $row = New-Object System.Windows.Forms.FlowLayoutPanel
    $row.FlowDirection = 'RightToLeft'
    $row.Location = New-Object System.Drawing.Point(10, 180)
    $row.Size = New-Object System.Drawing.Size(620, 60)
    $script:choiceResult = -1
    for ($i = $Buttons.Count - 1; $i -ge 0; $i--) {
        $b = New-Button $Buttons[$i]
        $b.Tag = $i
        $b.Add_Click({ param($s, $e) $script:choiceResult = [int]$s.Tag; $s.FindForm().Close() })
        $row.Controls.Add($b)
    }
    $dlg.Controls.Add($row)
    [void]$dlg.ShowDialog($form)
    $dlg.Dispose()
    return $script:choiceResult
}

# Pick a day and time. Returns a DateTimeOffset, or $null if cancelled.
function Show-ScheduleDialog([string]$ArticleTitle, [string]$Current) {
    $start = (Get-Date).Date.AddDays(1).AddHours(9)
    $existing = Get-Time $Current
    if ($existing -and $existing.LocalDateTime -gt (Get-Date)) { $start = $existing.LocalDateTime }

    $dlg = New-Object System.Windows.Forms.Form
    $dlg.Text = "$AppName  -  Schedule to publish"
    $dlg.Font = $BigFont
    $dlg.StartPosition = 'CenterParent'
    $dlg.FormBorderStyle = 'FixedDialog'
    $dlg.MaximizeBox = $false
    $dlg.MinimizeBox = $false
    $dlg.ClientSize = New-Object System.Drawing.Size(640, 360)

    $q = New-Object System.Windows.Forms.Label
    $q.Text = "When should `"$ArticleTitle`" be published (sent to your publisher)?"
    $q.Location = New-Object System.Drawing.Point(20, 20)
    $q.Size = New-Object System.Drawing.Size(600, 50)
    $dlg.Controls.Add($q)

    $lDay = New-Object System.Windows.Forms.Label
    $lDay.Text = 'Day:'
    $lDay.Location = New-Object System.Drawing.Point(20, 85)
    $lDay.AutoSize = $true
    $dlg.Controls.Add($lDay)
    $day = New-Object System.Windows.Forms.DateTimePicker
    $day.Format = 'Long'
    $day.MinDate = (Get-Date).Date
    $day.Value = $start.Date
    $day.Location = New-Object System.Drawing.Point(90, 80)
    $day.Width = 360
    $dlg.Controls.Add($day)

    $lTime = New-Object System.Windows.Forms.Label
    $lTime.Text = 'Time:'
    $lTime.Location = New-Object System.Drawing.Point(20, 135)
    $lTime.AutoSize = $true
    $dlg.Controls.Add($lTime)
    $time = New-Object System.Windows.Forms.DateTimePicker
    $time.Format = 'Time'
    $time.ShowUpDown = $true
    $time.Value = $start
    $time.Location = New-Object System.Drawing.Point(90, 130)
    $time.Width = 200
    $dlg.Controls.Add($time)

    $note = New-Object System.Windows.Forms.Label
    if ($config.EmailMode -eq 'smtp' -or $config.EmailMode -eq 'outlook') {
        $note.Text = "The laptop needs to be on and online at that time. If it's off or offline, it goes as soon as it's back, up to a day late. Later than that, I'll ask you first."
    } else {
        $note.Text = "At that time I'll open the email for you, and you press Send. The laptop needs to be on then. If it isn't, I'll ask you when you're back."
    }
    $note.Location = New-Object System.Drawing.Point(20, 185)
    $note.Size = New-Object System.Drawing.Size(600, 90)
    $dlg.Controls.Add($note)

    $ok = New-Button 'Schedule it' 160
    $ok.Location = New-Object System.Drawing.Point(460, 295)
    $ok.DialogResult = [System.Windows.Forms.DialogResult]::OK
    $cancel = New-Button 'Cancel' 120
    $cancel.Location = New-Object System.Drawing.Point(330, 295)
    $cancel.DialogResult = [System.Windows.Forms.DialogResult]::Cancel
    $dlg.Controls.Add($ok)
    $dlg.Controls.Add($cancel)
    $dlg.AcceptButton = $ok
    $dlg.CancelButton = $cancel

    while ($true) {
        if ($dlg.ShowDialog($form) -ne [System.Windows.Forms.DialogResult]::OK) { $dlg.Dispose(); return $null }
        $picked = $day.Value.Date.Add($time.Value.TimeOfDay)
        if ($picked -le (Get-Date).AddMinutes(1)) {
            Show-Message 'Please pick a time later than now.'
            continue
        }
        $dlg.Dispose()
        return (New-Object System.DateTimeOffset($picked))
    }
}

# Side-by-side window: their version on the left, Gemini's edit on the right (which they can change).
# Returns Choice (Yes = approve, No = throw away, Cancel = decide later) and Text (the right side).
function Show-CompareWindow($Article) {
    $dlg = New-Object System.Windows.Forms.Form
    $dlg.Text = "$AppName  -  Gemini's edit of `"$($Article.Title)`""
    $dlg.Size = New-Object System.Drawing.Size(1250, 820)
    $dlg.MinimumSize = New-Object System.Drawing.Size(800, 500)
    $dlg.StartPosition = 'CenterParent'
    $dlg.Font = $BigFont

    $header = New-Object System.Windows.Forms.Label
    $header.Dock = 'Top'
    $header.Height = 70
    $header.Padding = New-Object System.Windows.Forms.Padding(12, 10, 12, 4)
    $header.Text = "Your version is on the left. Gemini's edit is on the right.`r`nRead the edit over. You can fix anything on the right before you approve it."

    # Gemini's note on what it changed. Shown here only; it is never part of the article.
    $notePanel = New-Object System.Windows.Forms.Panel
    $notePanel.Dock = 'Top'
    $notePanel.Height = 160
    $notePanel.Padding = New-Object System.Windows.Forms.Padding(12, 4, 12, 8)
    $noteTitle = New-Object System.Windows.Forms.Label
    $noteTitle.Text = 'What Gemini changed'
    $noteTitle.Dock = 'Top'
    $noteTitle.Height = 30
    $noteTitle.Font = New-Object System.Drawing.Font('Segoe UI', 12, [System.Drawing.FontStyle]::Bold)
    $noteBox = New-Object System.Windows.Forms.TextBox
    $noteBox.Multiline = $true
    $noteBox.ReadOnly = $true
    $noteBox.ScrollBars = 'Vertical'
    $noteBox.Dock = 'Fill'
    $noteBox.Font = $TextFont
    $noteBox.BackColor = [System.Drawing.Color]::FromArgb(255, 250, 230)
    $noteText = [string]$Article.EditSummary
    if (-not $noteText.Trim()) { $noteText = "No note this time. Compare the two sides to see what changed." }
    $noteBox.Text = ConvertTo-WindowsNewlines $noteText
    $notePanel.Controls.Add($noteBox)
    $notePanel.Controls.Add($noteTitle)

    $split = New-Object System.Windows.Forms.SplitContainer
    $split.Dock = 'Fill'
    $split.Orientation = 'Vertical'

    $boldFont = New-Object System.Drawing.Font('Segoe UI', 12, [System.Drawing.FontStyle]::Bold)
    $leftTitle = New-Object System.Windows.Forms.Label
    $leftTitle.Text = 'What you wrote'
    $leftTitle.Dock = 'Top'
    $leftTitle.Height = 34
    $leftTitle.Font = $boldFont
    $boxMine = New-Object System.Windows.Forms.RichTextBox
    $boxMine.Dock = 'Fill'
    $boxMine.Font = $TextFont
    $boxMine.ReadOnly = $true
    $boxMine.BackColor = [System.Drawing.Color]::WhiteSmoke
    $boxMine.DetectUrls = $false
    $boxMine.Text = ConvertTo-WindowsNewlines $Article.Text
    $split.Panel1.Controls.Add($boxMine)
    $split.Panel1.Controls.Add($leftTitle)

    $rightTitle = New-Object System.Windows.Forms.Label
    $rightTitle.Text = "Gemini's edit (you can change it)"
    $rightTitle.Dock = 'Top'
    $rightTitle.Height = 34
    $rightTitle.Font = $boldFont
    $boxTheirs = New-Object System.Windows.Forms.RichTextBox
    $boxTheirs.Dock = 'Fill'
    $boxTheirs.Font = $TextFont
    $boxTheirs.DetectUrls = $false
    $boxTheirs.Text = ConvertTo-WindowsNewlines $Article.EditedText
    $split.Panel2.Controls.Add($boxTheirs)
    $split.Panel2.Controls.Add($rightTitle)

    $buttons = New-Object System.Windows.Forms.FlowLayoutPanel
    $buttons.Dock = 'Bottom'
    $buttons.Height = 64
    $buttons.FlowDirection = 'RightToLeft'
    $buttons.Padding = New-Object System.Windows.Forms.Padding(8)

    $bApprove = New-Button 'Approve this edit'
    $bApprove.BackColor = [System.Drawing.Color]::FromArgb(214, 234, 248)
    $bLater = New-Button 'Decide later'
    $bLater.DialogResult = [System.Windows.Forms.DialogResult]::Cancel
    $bDrop = New-Button 'Throw it away and keep mine'
    $bDrop.DialogResult = [System.Windows.Forms.DialogResult]::No
    $buttons.Controls.AddRange(@($bApprove, $bLater, $bDrop))

    $origText = [string]$Article.Text
    $bApprove.Add_Click({
        $t = $boxTheirs.Text
        if (-not $t.Trim()) { Show-Message "The edit is empty. Click 'Throw it away and keep mine', or 'Decide later'."; return }
        $mine = Get-WordCount $origText
        $theirs = Get-WordCount $t
        if ($mine -gt 50 -and $theirs -lt ($mine * 0.75)) {
            if (-not (Ask-YesNo "The edit has $theirs words and yours has $mine. Part of it may be missing.`r`n`r`nApprove it anyway?")) { return }
        }
        $dlg.DialogResult = [System.Windows.Forms.DialogResult]::Yes
        $dlg.Close()
    })

    $dlg.Controls.Add($split)
    $dlg.Controls.Add($notePanel)
    $dlg.Controls.Add($header)
    $dlg.Controls.Add($buttons)
    $split.BringToFront()
    $dlg.CancelButton = $bLater
    $dlg.Add_Shown({ try { $split.SplitterDistance = [int]($split.Width / 2) } catch { } })

    $choice = $dlg.ShowDialog($form)
    $text = $boxTheirs.Text
    $dlg.Dispose()
    return [pscustomobject]@{ Choice = $choice; Text = $text }
}

# ---------------------------------------------------------------- showing articles

function Set-Saved([string]$Text) { $statusSaved.Text = $Text }

function Get-BannerText($a) {
    $to = $config.PublisherEmail
    switch ($a.Status) {
        'Draft'          { return "Write here. Everything saves by itself, with or without the internet. When it's ready, click 'Edit with Gemini', or 'Approve as is' if it doesn't need editing." }
        'WaitingForEdit' { return "This one is waiting for the internet. When you're back online I'll ask if you're ready for Gemini to edit it. You can keep writing in the meantime." }
        'EditReady'      { return "Gemini has edited this article and left you a note on what it changed. Click 'Check the edited version' to read both and approve it." }
        'Approved'       { return "Approved. This is the final version. Click 'Publish now' to send it to $to right away, or 'Schedule to publish later' to pick a day and time." }
        'Scheduled'      {
            $when = Format-Time $a.ScheduledFor
            if ($config.EmailMode -eq 'smtp' -or $config.EmailMode -eq 'outlook') { return "Set to go to $to on $when. The laptop needs to be on and online then. If it isn't, it goes as soon as it's back, up to a day late." }
            return "Set for $when. At that time I'll open the email to $to for you to send."
        }
        'Sending'        { return 'Sending now...' }
        'Sent'           {
            $line = "Sent to $to on $(Format-Time $a.SentAt). A copy is in Documents > Article Editor > Sent copies."
            if ($a.Note -and $a.Note -like '*Outbox*') { $line = "$line $($a.Note)" }
            return $line
        }
        'Missed'         { return "This was set to go on $(Format-Time $a.ScheduledFor), but the laptop was off or offline for too long, so I held it. Publish it now or schedule a new time." }
        'Problem'        { return "This didn't send. $($a.LastError) Try 'Publish now', or schedule a new time." }
        default          { return '' }
    }
}

function Update-Buttons($a) {
    foreach ($b in $actionButtons) { $b.Visible = $false }
    if (-not $a) { return }
    $s = $a.Status
    if ($s -in $EditableStatuses) {
        $btnEdit.Visible = $true
        $btnApproveAs.Visible = $true
        if ($s -eq 'WaitingForEdit') { $btnEdit.Text = 'Edit with Gemini now' } else { $btnEdit.Text = 'Edit with Gemini' }
    }
    if ($s -eq 'EditReady') { $btnReview.Visible = $true }
    if ($s -in $SendableStatuses) {
        $btnSendNow.Visible = $true
        $btnSchedule.Visible = $true
        if ($s -eq 'Scheduled') { $btnSchedule.Text = 'Change the publish time'; $btnSendNow.Text = 'Publish now instead'; $btnUnschedule.Visible = $true }
        else { $btnSchedule.Text = 'Schedule to publish later'; $btnSendNow.Text = 'Publish now (send to publisher)' }
        if ($s -ne 'Scheduled') { $btnReopen.Visible = $true }
    }
    if ($s -eq 'Sent') { $btnNewVersion.Visible = $true }
    $btnSaveWord.Visible = $true
}

function Show-Article($a) {
    $script:loading = $true
    try {
        $script:current = $a
        if (-not $a) {
            $titleBox.Text = ''
            $titleBox.ReadOnly = $true
            Set-EditorText ''
            Set-EditorReadOnly $true
            $banner.Text = "Click 'New article' to start writing, or 'Add a Word file' to bring in something you've already written."
            $statusWords.Text = ''
            Update-Buttons $null
            return
        }
        $editable = $a.Status -in $EditableStatuses
        $titleBox.Text = $a.Title
        $titleBox.ReadOnly = -not $editable
        if ($a.FinalText -and -not $editable) { Set-EditorText $a.FinalText } else { Set-EditorText $a.Text }
        Set-EditorReadOnly (-not $editable)
        $banner.Text = Get-BannerText $a
        $statusWords.Text = "$(Get-WordCount (Get-EditorText)) words"
        Update-Buttons $a
    } finally {
        $script:loading = $false
        $script:dirty = $false
    }
}

function Refresh-List([string]$SelectId) {
    $script:refreshing = $true
    try {
        if (-not $SelectId -and $script:current) { $SelectId = $script:current.Id }
        $articles = @(Get-Articles)
        $list.BeginUpdate()
        $list.Items.Clear()
        $selected = $null
        foreach ($a in $articles) {
            $title = $a.Title
            if (-not $title) { $title = '(no title)' }
            $item = New-Object System.Windows.Forms.ListViewItem($title)
            [void]$item.SubItems.Add((Get-StatusText $a))
            $item.Tag = $a.Id
            if ($a.Status -in @('EditReady', 'Missed', 'Problem')) { $item.ForeColor = [System.Drawing.Color]::DarkRed }
            elseif ($a.Status -eq 'Sent') { $item.ForeColor = [System.Drawing.Color]::DimGray }
            [void]$list.Items.Add($item)
            if ($a.Id -eq $SelectId) { $item.Selected = $true; $selected = $a }
        }
        $list.EndUpdate()
        $btnEditAll.Visible = (@($articles | Where-Object { $_.Status -eq 'WaitingForEdit' }).Count -gt 1)
        if (-not $selected -and $articles.Count -gt 0) { $list.Items[0].Selected = $true; $selected = $articles[0] }

        # Reload the right side if a different article is selected, or the open one changed
        # status (for example the background sender just sent it).
        if (-not $selected) { if ($script:current) { Show-Article $null } }
        elseif (-not $script:current -or $selected.Id -ne $script:current.Id -or $selected.Status -ne $script:current.Status) { Show-Article $selected }
        else { $script:current = $selected }
        if ($list.SelectedItems.Count -gt 0) { $list.SelectedItems[0].EnsureVisible() }
        return $articles
    } finally {
        $script:refreshing = $false
    }
}

function Save-Current {
    if (-not $script:current -or -not $script:dirty) { return }
    $saveTitle = $titleBox.Text.Trim()
    if (-not $saveTitle) { $saveTitle = 'Untitled article' }
    $saveText = Get-EditorText
    $updated = Update-Article $script:current.Id { param($a)
        if ($a.Status -in $EditableStatuses) { $a.Title = $saveTitle; $a.Text = $saveText }
    }
    $script:dirty = $false
    if ($updated) {
        $script:current = $updated
        Set-Saved ('Saved at ' + (Get-Date).ToString('h:mm tt'))
        foreach ($item in $list.Items) { if ($item.Tag -eq $updated.Id) { $item.Text = $updated.Title } }
    }
}

# ---------------------------------------------------------------- doing things

function Invoke-Safe([scriptblock]$Action) {
    if ($script:busy) { return }
    $script:busy = $true
    try { & $Action }
    catch {
        Write-Log "Error: $($_.Exception.Message)"
        Show-Message $_.Exception.Message 'Warning'
    } finally {
        $script:busy = $false
    }
}

function Confirm-Length([string]$Text) {
    if ($Text.Length -gt 60000) {
        return (Ask-YesNo "This is a long article. Gemini may cut off part of a very long one. Splitting it into two articles works best.`r`n`r`nSend the whole thing anyway?")
    }
    return $true
}

# Has Gemini edit one article. Returns 'ok', 'offline', 'cancelled' or 'failed'.
# With $Quiet, problems aren't shown here: the caller reads $script:lastEditMessage.
# Returns 'ok', 'offline', 'cancelled', 'limited' (Google's free limit) or 'failed'.
function Invoke-ArticleEdit([string]$Id, [bool]$OpenReview, [bool]$Quiet = $false, [string]$ProgressNote = '') {
    $script:lastEditMessage = ''
    $a = Get-Article $Id
    if (-not $a -or $a.Status -notin $EditableStatuses) { return 'failed' }
    if (-not $a.Text -or -not $a.Text.Trim()) { Show-Message "`"$($a.Title)`" is empty, so there's nothing to edit yet."; return 'failed' }
    if (-not (Test-GeminiOnline)) {
        Update-Article $Id { param($x) if ($x.Status -in $EditableStatuses) { $x.Status = 'WaitingForEdit' } } | Out-Null
        $script:online = $false
        $script:askedThisConnection = $false
        Refresh-List $Id | Out-Null
        return 'offline'
    }
    if (-not $Quiet -and -not (Confirm-Length $a.Text)) { return 'cancelled' }

    $form.Enabled = $false
    try { $r = Invoke-Edit $a.Text $a.Title $config $ProgressNote } finally { $form.Enabled = $true; $form.Activate() }

    if ($r.Cancelled) { return 'cancelled' }
    if ($r.Offline) {
        Update-Article $Id { param($x) if ($x.Status -in $EditableStatuses) { $x.Status = 'WaitingForEdit' } } | Out-Null
        $script:askedThisConnection = $false
        Refresh-List $Id | Out-Null
        return 'offline'
    }
    if (-not $r.Ok) {
        $script:lastEditMessage = $r.Message
        if (-not $Quiet) { Show-Message $r.Message 'Warning' }
        if ($r.Limit) { $script:lastLimit = $r.Limit; return 'limited' }
        return 'failed'
    }

    $sentText = $a.Text
    $editedText = $r.EditedText
    $editNote = $r.Note
    $after = Update-Article $Id { param($x)
        # Only use the edit if they didn't change the article while Gemini was working on it.
        if ($x.Status -in $EditableStatuses -and $x.Text -eq $sentText) { $x.Status = 'EditReady'; $x.EditedText = $editedText; $x.EditSummary = $editNote }
    }
    if (-not $after -or $after.Status -ne 'EditReady') {
        $script:lastEditMessage = "`"$($a.Title)`" changed while Gemini was working, so I set the edit aside. Ask again when you're ready."
        if (-not $Quiet) { Show-Message $script:lastEditMessage }
        return 'failed'
    }
    Refresh-List $Id | Out-Null
    if ($OpenReview) { Invoke-Review $Id }
    return 'ok'
}

# Waits without freezing the window.
function Wait-Responsive([int]$Seconds) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $Seconds) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 150 }
}

# Edits every waiting article, one after another, spaced out for Google's free limits.
# Each one comes back marked 'Edit ready to check'; the writer then approves them one by one.
function Invoke-BulkEdit {
    $waiting = @(Get-Articles | Where-Object { $_.Status -eq 'WaitingForEdit' -and $_.Text -and $_.Text.Trim() } | Sort-Object -Property Modified)
    if ($waiting.Count -eq 0) { Show-Message 'No articles are waiting for an edit.'; return }
    if (-not (Test-GeminiOnline)) { Show-Message "You're not online yet. I'll ask you again when the internet is back."; return }

    $done = New-Object System.Collections.Generic.List[string]
    $stopNote = ''
    for ($i = 0; $i -lt $waiting.Count; $i++) {
        $w = $waiting[$i]
        if ($i -gt 0) { Wait-Responsive $BulkGapSeconds }   # space the requests out for the free tier
        $outcome = Invoke-ArticleEdit $w.Id $false $true "Article $($i + 1) of $($waiting.Count)"
        if ($outcome -eq 'limited' -and $script:lastLimit -eq 'minute') {
            # Wait once and try this article again before giving up.
            Wait-Responsive 65
            $outcome = Invoke-ArticleEdit $w.Id $false $true "Article $($i + 1) of $($waiting.Count) (trying again)"
        }
        if ($outcome -eq 'ok') { $done.Add($w.Id); continue }
        $left = $waiting.Count - $i
        if ($outcome -eq 'limited') {
            if ($script:lastLimit -eq 'day') { $stopNote = "Google's free editing allowance for today ran out, so $left are still waiting. Try them tomorrow." }
            else { $stopNote = "Google's free plan asked me to slow down, so $left are still waiting. Click 'Edit all waiting' again in a few minutes." }
            break
        }
        if ($outcome -eq 'offline') { $stopNote = "The internet dropped, so $left are still waiting. I'll ask you when you're back online."; break }
        if ($outcome -eq 'cancelled') { $stopNote = "You stopped it, so $left are still waiting."; break }
        # Something went wrong with just this one: note it and carry on with the rest.
        $stopNote = "`"$($w.Title)`" couldn't be edited: $($script:lastEditMessage)"
    }
    Refresh-List $null | Out-Null

    $msg = "Gemini edited $($done.Count) of $($waiting.Count). Nothing is lost."
    if ($stopNote) { $msg = "$msg`r`n`r`n$stopNote" }
    if ($done.Count -eq 0) { Show-Message $msg; return }
    if (-not (Ask-YesNo "$msg`r`n`r`nCheck them now, one by one? Each one shows Gemini's note on what it changed.")) { return }
    for ($j = 0; $j -lt $done.Count; $j++) {
        $id = $done[$j]
        Show-Article (Get-Article $id)
        Invoke-Review $id
        if ($j -lt $done.Count - 1 -and -not (Ask-YesNo "Check the next one?")) { break }
    }
}

function Invoke-Review([string]$Id) {
    $a = Get-Article $Id
    if (-not $a -or $a.Status -ne 'EditReady') { return }
    $r = Show-CompareWindow $a
    $editText = $r.Text
    if ($r.Choice -eq [System.Windows.Forms.DialogResult]::Yes) {
        Update-Article $Id { param($x) if ($x.Status -eq 'EditReady') { $x.Status = 'Approved'; $x.EditedText = $editText; $x.FinalText = $editText; $x.ApprovedAt = Get-NowText } } | Out-Null
        Refresh-List $Id | Out-Null
        Invoke-AfterApprove $Id
        return
    }
    if ($r.Choice -eq [System.Windows.Forms.DialogResult]::No) {
        if (Ask-YesNo "Throw away Gemini's edit and keep your own version?") {
            Update-Article $Id { param($x) if ($x.Status -eq 'EditReady') { $x.Status = 'Draft'; $x.EditedText = ''; $x.EditSummary = '' } } | Out-Null
        }
    } else {
        # Decide later: keep any fixes they made on the right.
        Update-Article $Id { param($x) if ($x.Status -eq 'EditReady') { $x.EditedText = $editText } } | Out-Null
    }
    Refresh-List $Id | Out-Null
}

function Invoke-AfterApprove([string]$Id) {
    $a = Get-Article $Id
    $pick = Show-Choice "`"$($a.Title)`" is approved.`r`n`r`nPublish it now (send it to your publisher right away), or schedule it to publish on a later day and time?" @('Publish now', 'Schedule for later', 'Not yet')
    if ($pick -eq 0) { Invoke-SendNow $Id }
    elseif ($pick -eq 1) { Invoke-Schedule $Id }
}

function Invoke-Schedule([string]$Id) {
    $a = Get-Article $Id
    if (-not $a -or $a.Status -notin $SendableStatuses) { return }
    $when = Show-ScheduleDialog $a.Title $a.ScheduledFor
    if ($null -eq $when) { return }
    $whenText = $when.ToString('o')
    Update-Article $Id { param($x)
        if ($x.Status -in $SendableStatuses) {
            $x.Status = 'Scheduled'; $x.ScheduledFor = $whenText; $x.Attempts = 0
            $x.LastError = ''; $x.RemindedAt = ''; $x.Notified = ''
        }
    } | Out-Null
    Refresh-List $Id | Out-Null
    Show-Message "`"$($a.Title)`" is scheduled to publish. It goes to your publisher on $(Format-Time $whenText)."
}

function Invoke-SendNow([string]$Id) {
    $a = Get-Article $Id
    if (-not $a -or $a.Status -notin $SendableStatuses) { return }
    $selfSend = ($config.EmailMode -ne 'smtp' -and $config.EmailMode -ne 'outlook')

    if (-not $selfSend -and -not (Test-MailOnline $config)) {
        if (Ask-YesNo "You're not online right now.`r`n`r`nShould I send `"$($a.Title)`" as soon as the laptop is back online?") {
            $nowText = Get-NowText
            Update-Article $Id { param($x) if ($x.Status -in $SendableStatuses) { $x.Status = 'Scheduled'; $x.ScheduledFor = $nowText; $x.Attempts = 0; $x.LastError = ''; $x.Notified = '' } } | Out-Null
            Refresh-List $Id | Out-Null
        }
        return
    }

    $lock = Enter-Lock 'ChatGPTEditorSend' 5000
    if (-not $lock) { Show-Message 'Another article is being sent right now. Try again in a minute.'; return }
    try {
        $prev = $a.Status
        $fresh = Update-Article $Id { param($x) if ($x.Status -in $SendableStatuses) { $x.Status = 'Sending'; $x.SendingSince = Get-NowText } }
        if (-not $fresh -or $fresh.Status -ne 'Sending') { return }
        Refresh-List $Id | Out-Null
        try {
            $result = Send-Article $fresh $config $true
        } catch {
            $err = $_.Exception.Message
            Update-Article $Id { param($x) $x.Status = $prev; $x.SendingSince = ''; $x.LastError = $err } | Out-Null
            Refresh-List $Id | Out-Null
            Show-Message $err 'Warning'
            return
        }
        if (-not $result.Done) {
            Update-Article $Id { param($x) $x.Status = $prev; $x.SendingSince = '' } | Out-Null
            Refresh-List $Id | Out-Null
            Show-Message $result.Message
            return
        }
        $sentFile = $result.File
        $sentNote = $result.Message
        Update-Article $Id { param($x)
            $x.Status = 'Sent'; $x.SentAt = Get-NowText; $x.SentFile = $sentFile; $x.Note = $sentNote
            $x.LastError = ''; $x.SendingSince = ''
        } | Out-Null
        Refresh-List $Id | Out-Null
        Show-Message $sentNote
    } finally {
        Exit-Lock $lock
    }
}

# ---------------------------------------------------------------- background checks

function Invoke-BackgroundCheck([bool]$CheckOnline) {
    Save-Current
    $articles = @(Refresh-List $null)

    if ($CheckOnline) {
        $now = Test-GeminiOnline
        if ($now -and -not $script:online) { $script:askedThisConnection = $false }
        $script:online = $now
        if ($now) { $statusOnline.Text = 'Online'; $statusOnline.ForeColor = [System.Drawing.Color]::DarkGreen }
        else { $statusOnline.Text = "Offline (you can keep writing)"; $statusOnline.ForeColor = [System.Drawing.Color]::DarkOrange }
    }

    # Back online with articles waiting for an edit: ask once per connection.
    $waiting = @($articles | Where-Object { $_.Status -eq 'WaitingForEdit' } | Sort-Object -Property Modified)
    if ($script:online -and $waiting.Count -gt 0 -and -not $script:askedThisConnection) {
        $script:askedThisConnection = $true
        $form.Activate()
        if ($waiting.Count -eq 1) {
            $first = $waiting[0]
            if (Ask-YesNo "You're back online.`r`n`r`n`"$($first.Title)`" is waiting for an edit. Are you ready for Gemini to edit it now?") {
                Show-Article (Get-Article $first.Id)
                $outcome = Invoke-ArticleEdit $first.Id $true
                if ($outcome -eq 'offline') { Show-Message "The internet dropped again. I'll ask you next time you're back online." }
            }
        } else {
            $names = ($waiting | ForEach-Object { "  - $($_.Title)" }) -join "`r`n"
            $pick = Show-Choice "You're back online. $($waiting.Count) articles are waiting for an edit:`r`n$names`r`n`r`nEdit them all now? You'll check and approve each one after." @("Edit all $($waiting.Count)", 'Just one for now', 'Not now')
            if ($pick -eq 0) { Invoke-BulkEdit }
            elseif ($pick -eq 1) {
                Show-Article (Get-Article $waiting[0].Id)
                $outcome = Invoke-ArticleEdit $waiting[0].Id $true
                if ($outcome -eq 'offline') { Show-Message "The internet dropped again. I'll ask you next time you're back online." }
            }
        }
        $articles = @(Refresh-List $null)
    }

    foreach ($a in $articles) {
        $key = "$($a.Id)|$($a.Status)"
        if ($script:asked.ContainsKey($key)) { continue }

        if ($a.Status -eq 'Missed') {
            $script:asked[$key] = $true
            $form.Activate()
            $pick = Show-Choice "`"$($a.Title)`" was set to go to your publisher on $(Format-Time $a.ScheduledFor), but the laptop was off or offline for more than a day after that, so I held it.`r`n`r`nWhat would you like to do?" @('Publish now', 'Schedule a new time', 'Decide later')
            if ($pick -eq 0) { Invoke-SendNow $a.Id } elseif ($pick -eq 1) { Invoke-Schedule $a.Id }
        }
        elseif ($a.Status -eq 'Problem' -and -not $a.Notified) {
            $script:asked[$key] = $true
            $aid = $a.Id
            Update-Article $aid { param($x) $x.Notified = Get-NowText } | Out-Null
            $form.Activate()
            $pick = Show-Choice "`"$($a.Title)`" didn't go to your publisher.`r`n$($a.LastError)`r`n`r`nWhat would you like to do?" @('Try publishing now', 'Schedule a new time', 'Decide later')
            if ($pick -eq 0) { Invoke-SendNow $a.Id } elseif ($pick -eq 1) { Invoke-Schedule $a.Id }
        }
        elseif ((Get-DueState $a $config) -eq 'Due' -and $config.EmailMode -ne 'smtp' -and $config.EmailMode -ne 'outlook') {
            # They sends their own email: it's time, so offer to open it.
            $script:asked[$key] = $true
            $aid = $a.Id
            Update-Article $aid { param($x) $x.RemindedAt = Get-NowText } | Out-Null
            $form.Activate()
            if (Ask-YesNo "It's time to send `"$($a.Title)`" to your publisher.`r`n`r`nOpen the email now?") { Invoke-SendNow $a.Id }
        }
    }

    # Something due and this laptop sends on its own: start the sender now rather than waiting.
    if ($config.EmailMode -eq 'smtp' -or $config.EmailMode -eq 'outlook') {
        $due = @($articles | Where-Object { (Get-DueState $_ $config) -in @('Due', 'TooLate') })
        if ($due.Count -gt 0 -and ((Get-Date) - $script:lastSenderKick).TotalMinutes -ge 3) {
            $script:lastSenderKick = Get-Date
            try { Start-Sender } catch { Write-Log "Couldn't start the sender: $($_.Exception.Message)" }
        }
    }
}

# ---------------------------------------------------------------- wiring up the buttons

$saveTimer = New-Object System.Windows.Forms.Timer
$saveTimer.Interval = 1500
$saveTimer.Add_Tick({ $saveTimer.Stop(); try { Save-Current } catch { Write-Log "Autosave failed: $($_.Exception.Message)"; Set-Saved 'Could not save. Trying again...'; $script:dirty = $true } })

$onTyped = {
    if ($script:loading -or -not $script:current) { return }
    $script:dirty = $true
    Set-Saved 'Saving...'
    $statusWords.Text = "$(Get-WordCount (Get-EditorText)) words"
    $saveTimer.Stop(); $saveTimer.Start()
}
if ($script:wpfBox) { $script:wpfBox.Add_TextChanged($onTyped) } else { $script:plainBox.Add_TextChanged($onTyped) }
$titleBox.Add_TextChanged($onTyped)

$list.Add_SelectedIndexChanged({
    if ($script:refreshing -or $script:loading) { return }
    if ($list.SelectedItems.Count -eq 0) { return }
    $id = [string]$list.SelectedItems[0].Tag
    if ($script:current -and $script:current.Id -eq $id) { return }
    try { Save-Current } catch { Write-Log "Save on switch failed: $($_.Exception.Message)" }
    Show-Article (Get-Article $id)
})

$btnNew.Add_Click({ Invoke-Safe {
    Save-Current
    $a = New-Article 'Untitled article' ''
    Refresh-List $a.Id | Out-Null
    $titleBox.Focus(); $titleBox.SelectAll()
} })

$btnImport.Add_Click({ Invoke-Safe {
    $picker = New-Object System.Windows.Forms.OpenFileDialog
    $picker.Title = 'Pick a Word document to add as an article'
    $picker.Filter = 'Word or text documents (*.docx;*.txt)|*.docx;*.txt'
    $picker.InitialDirectory = [Environment]::GetFolderPath('MyDocuments')
    $picker.Multiselect = $true
    if ($picker.ShowDialog($form) -ne [System.Windows.Forms.DialogResult]::OK) { return }
    Save-Current
    $lastId = $null
    foreach ($f in $picker.FileNames) {
        try { $lastId = (Import-ArticleFromFile $f).Id } catch { Show-Message $_.Exception.Message 'Warning' }
    }
    if ($lastId) { Refresh-List $lastId | Out-Null }
} })

$btnDelete.Add_Click({ Invoke-Safe {
    $a = $script:current
    if (-not $a) { return }
    $a = Get-Article $a.Id
    if ($a.Status -eq 'Sending') { Show-Message "This one is being sent right now. Try again in a minute."; return }
    $extra = ''
    if ($a.Status -eq 'Scheduled') { $extra = "`r`n`r`nIt is set to send on $(Format-Time $a.ScheduledFor). Deleting it means it won't be sent." }
    if (-not (Ask-YesNo "Delete `"$($a.Title)`"?$extra`r`n`r`n(It goes to Documents > Article Editor > Deleted, in case you need it back.)")) { return }
    Remove-ArticleToBin $a.Id
    $script:current = $null
    Refresh-List $null | Out-Null
} })

$btnEdit.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $script:dirty = $true
    Save-Current
    $outcome = Invoke-ArticleEdit $script:current.Id $true
    if ($outcome -eq 'offline') {
        Show-Message "You're not connected to the internet right now, and that's fine.`r`n`r`nThis article is waiting. As soon as you're back online, I'll ask if you're ready for Gemini to edit it. You can keep writing in the meantime."
    }
} })

$btnApproveAs.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $script:dirty = $true
    Save-Current
    $id = $script:current.Id
    if (-not (Ask-YesNo "Approve `"$($script:current.Title)`" just as you wrote it, without Gemini's edit?`r`n`r`nAfter that it can't be changed unless you click 'Make changes'.")) { return }
    Update-Article $id { param($x) if ($x.Status -in $EditableStatuses) { $x.Status = 'Approved'; $x.FinalText = $x.Text; $x.ApprovedAt = Get-NowText } } | Out-Null
    Refresh-List $id | Out-Null
    Invoke-AfterApprove $id
} })

$btnReview.Add_Click({ Invoke-Safe { if ($script:current) { Invoke-Review $script:current.Id } } })
$btnEditAll.Add_Click({ Invoke-Safe { Save-Current; Invoke-BulkEdit } })
$btnSendNow.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $a = $script:current
    $how = "email it to $($config.PublisherEmail)"
    if ($config.EmailMode -eq 'outlook') { $how = "open an email to $($config.PublisherEmail) in Outlook" }
    elseif ($config.EmailMode -ne 'smtp') { $how = "open an email to $($config.PublisherEmail) for you to send" }
    if (Ask-YesNo "Send `"$($a.Title)`" now? I'll $how with the article attached as a Word file.") { Invoke-SendNow $a.Id }
} })
$btnSchedule.Add_Click({ Invoke-Safe { if ($script:current) { Invoke-Schedule $script:current.Id } } })

$btnUnschedule.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $id = $script:current.Id
    if (-not (Ask-YesNo "Cancel sending `"$($script:current.Title)`"? It stays approved, and you can send or schedule it later.")) { return }
    Update-Article $id { param($x) if ($x.Status -eq 'Scheduled') { $x.Status = 'Approved'; $x.ScheduledFor = '' } } | Out-Null
    Refresh-List $id | Out-Null
} })

$btnReopen.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $id = $script:current.Id
    if (-not (Ask-YesNo "Make changes to `"$($script:current.Title)`"?`r`n`r`nIt goes back to writing, starting from the approved version. You'll approve it again when you're done.")) { return }
    Update-Article $id { param($x)
        if ($x.Status -in @('Approved', 'Missed', 'Problem')) {
            if ($x.FinalText) { $x.Text = $x.FinalText }
            $x.Status = 'Draft'; $x.FinalText = ''; $x.EditedText = ''; $x.EditSummary = ''
            $x.ScheduledFor = ''; $x.LastError = ''; $x.Attempts = 0
        }
    } | Out-Null
    Refresh-List $id | Out-Null
} })

$btnNewVersion.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $src = Get-Article $script:current.Id
    $text = $src.FinalText
    if (-not $text) { $text = $src.Text }
    $a = New-Article "$($src.Title) (new version)" $text
    Refresh-List $a.Id | Out-Null
} })

$btnSaveWord.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    Save-Current
    $a = Get-Article $script:current.Id
    $text = $a.Text
    if ($a.FinalText -and $a.Status -notin $EditableStatuses) { $text = $a.FinalText }
    $dlg = New-Object System.Windows.Forms.SaveFileDialog
    $dlg.Title = 'Save as a Word file'
    $dlg.Filter = 'Word document (*.docx)|*.docx'
    $dlg.InitialDirectory = [Environment]::GetFolderPath('MyDocuments')
    $dlg.FileName = (Get-SafeFileName $a.Title) + '.docx'
    if ($dlg.ShowDialog($form) -ne [System.Windows.Forms.DialogResult]::OK) { return }
    Write-DocxFile $dlg.FileName $text
    Show-Message "Saved as $($dlg.FileName)"
} })

# Every 20 seconds: save, refresh the list. Every minute: check the internet and anything due.
$checkTimer = New-Object System.Windows.Forms.Timer
$checkTimer.Interval = 20000
$checkTimer.Add_Tick({
    if ($script:busy) { return }
    $script:tick++
    $script:busy = $true
    try { Invoke-BackgroundCheck (($script:tick % 3) -eq 0) }
    catch { Write-Log "Background check failed: $($_.Exception.Message)" }
    finally { $script:busy = $false }
})

$form.Add_Shown({
    $script:busy = $true
    try {
        foreach ($f in $filesToAdd) {
            try { $null = Import-ArticleFromFile $f } catch { Show-Message $_.Exception.Message 'Warning' }
        }
        Invoke-BackgroundCheck $true
    } catch {
        Write-Log "Startup check failed: $($_.Exception.Message)"
    } finally {
        $script:busy = $false
    }
    $checkTimer.Start()
})

$form.Add_FormClosing({
    $checkTimer.Stop()
    $saveTimer.Stop()
    try { Save-Current } catch { Write-Log "Save on close failed: $($_.Exception.Message)" }
})

# ---------------------------------------------------------------- go

try {
    Show-Article $null
    $statusOnline.Text = 'Checking the internet...'
    Set-Saved ''
    [System.Windows.Forms.Application]::Run($form)
} catch {
    Write-Log "Error: $($_.Exception.Message)"
    Show-Message $_.Exception.Message 'Warning'
} finally {
    Exit-Lock $appLock
}
