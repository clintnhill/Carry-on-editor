<#
  Carry-on Editor: the writing app.

  Two buttons do the work:
  - "Send to editor": the article goes to Gemini (Google's free tier) as soon as the laptop is
    online, with no other steps. When the edit is back, the article gets a green check in the
    list, the edited version shows in the writing box and a note says what the editor changed.
    The writer's own version is always kept ("See my original").
  - "Publish": emails the article to the publisher as a Word file. A fuller publishing process
    can replace this later (Publish-Article in Common.ps1).

  Everything saves as you type and works without the internet. Background.ps1 does the edits
  and the update checks with no window.
  Opening a Word file with it (drag onto the icon, or Send to > Carry-on Editor) adds it as an article.
  Runs on Windows PowerShell 5.1. Settings are in %LOCALAPPDATA%\CarryOnEditor\config.json.
#>
param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Paths
)

. (Join-Path $PSScriptRoot 'Common.ps1')
[System.Windows.Forms.Application]::EnableVisualStyles()

$filesToAdd = @($Paths | Where-Object { $_ -and $_ -notlike 'CGE:*' })

# Lets Windows treat this window and the pinned "Carry-on Editor" icon as the same app on the taskbar.
try {
    Add-Type -Namespace CGE -Name AppId -MemberDefinition '[DllImport("shell32.dll")] public static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string id);'
    [void][CGE.AppId]::SetCurrentProcessExplicitAppUserModelID($AppUserModelId)
} catch { }

$config = Get-Config
if (-not $config) { Show-Message "Carry-on Editor isn't set up yet. Run the setup program first." 'Warning'; exit 1 }
Initialize-DataFolders

# ---------------------------------------------------------------- only one copy open at a time

# If an update is being installed right now, wait for it (it takes a few seconds).
$flagClock = [Diagnostics.Stopwatch]::StartNew()
while ((Test-Path -LiteralPath $UpdateFlagPath) -and $flagClock.Elapsed.TotalSeconds -lt 60) { Start-Sleep -Seconds 1 }

$appLock = Enter-Lock 'ChatGPTEditorApp' 0
if (-not $appLock) {
    if ($filesToAdd.Count -gt 0) {
        $added = @()
        foreach ($f in $filesToAdd) { try { $added += (Import-ArticleFromFile $f).Title } catch { Show-Message $_.Exception.Message } }
        if ($added.Count -gt 0) { Show-Message ("Added to Carry-on Editor: " + ($added -join ', ') + ".`r`nIt shows in your list in a few seconds.") }
    } else {
        Show-Message 'Carry-on Editor is already open. Look for it on the taskbar at the bottom of the screen.'
    }
    exit 0
}

# ---------------------------------------------------------------- state

$script:current     = $null    # the article shown on the right
$script:loading     = $false   # true while filling the boxes, so that doesn't count as typing
$script:dirty       = $false
$script:busy        = $false
$script:refreshing  = $false
$script:showingOriginal = $false
$script:online      = $null
$script:lastKick    = [DateTime]::MinValue
$script:tick        = 0
$script:knownStatus = @{}

$White = [System.Drawing.Color]::White
$ColorWarn = [System.Drawing.Color]::FromArgb(180, 83, 9)
$ColorError = [System.Drawing.Color]::FromArgb(185, 28, 28)

# ---------------------------------------------------------------- list icons

function New-StatusIcon([string]$Kind) {
    $bmp = New-Object System.Drawing.Bitmap(40, 40)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $colors = @{ Draft = $ColorLine; Queued = [System.Drawing.Color]::FromArgb(245, 158, 11); Edited = $ColorPublish; Published = $ColorAccent; Problem = [System.Drawing.Color]::FromArgb(220, 38, 38) }
    $g.FillEllipse((New-Object System.Drawing.SolidBrush($colors[$Kind])), 6, 6, 28, 28)
    $pen = New-Object System.Drawing.Pen($White, 3.5)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $thin = New-Object System.Drawing.Pen($White, 2.5)
    $pt = { param($x, $y) New-Object System.Drawing.PointF($x, $y) }
    switch ($Kind) {
        'Edited'    { $g.DrawLines($pen, [System.Drawing.PointF[]]@((& $pt 13 20), (& $pt 18 25), (& $pt 27 15))) }
        'Published' { $g.DrawRectangle($thin, 12, 14, 16, 12); $g.DrawLines($thin, [System.Drawing.PointF[]]@((& $pt 12 14), (& $pt 20 21), (& $pt 28 14))) }
        'Queued'    { $g.DrawEllipse($thin, 12, 12, 16, 16); $g.DrawLines($thin, [System.Drawing.PointF[]]@((& $pt 20 15), (& $pt 20 20), (& $pt 24 22))) }
        'Problem'   { $g.DrawLine($pen, 20, 13, 20, 22); $g.FillEllipse((New-Object System.Drawing.SolidBrush($White)), 18, 25, 4, 4) }
        default     { $g.FillEllipse((New-Object System.Drawing.SolidBrush($White)), 15, 15, 10, 10) }
    }
    $g.Dispose()
    return $bmp
}
$icons = New-Object System.Windows.Forms.ImageList
$icons.ImageSize = New-Object System.Drawing.Size(40, 40)
$icons.ColorDepth = 'Depth32Bit'
foreach ($k in @('Draft', 'Queued', 'Edited', 'Published', 'Problem')) { $icons.Images.Add($k, (New-StatusIcon $k)) }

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
    $script:wpfBox.FontFamily = New-Object System.Windows.Media.FontFamily('Georgia')
    $script:wpfBox.FontSize = 26
    $script:wpfBox.Padding = New-Object System.Windows.Thickness(18, 14, 18, 14)
    $script:wpfBox.BorderThickness = New-Object System.Windows.Thickness(0)
    $script:wpfBox.SpellCheck.IsEnabled = $true
    $editorControl = New-Object System.Windows.Forms.Integration.ElementHost
    $editorControl.Child = $script:wpfBox
} catch {
    Write-Log "Spell-check box unavailable, using a plain box: $($_.Exception.Message)"
    $script:wpfBox = $null
    $script:plainBox = New-Object System.Windows.Forms.RichTextBox
    $script:plainBox.Font = New-Object System.Drawing.Font('Georgia', 19)
    $script:plainBox.BorderStyle = 'None'
    $script:plainBox.DetectUrls = $false
    $editorControl = $script:plainBox
}
$editorControl.Dock = 'Fill'

function Get-EditorText { if ($script:wpfBox) { return $script:wpfBox.Text } else { return $script:plainBox.Text } }
function Set-EditorText([string]$Text) {
    $t = ConvertTo-WindowsNewlines $Text
    if ($script:wpfBox) { $script:wpfBox.Text = $t; $script:wpfBox.CaretIndex = 0; $script:wpfBox.ScrollToHome() } else { $script:plainBox.Text = $t }
}
function Set-EditorReadOnly([bool]$ReadOnly) {
    if ($script:wpfBox) {
        $script:wpfBox.IsReadOnly = $ReadOnly
        if ($ReadOnly) { $script:wpfBox.Background = New-Object System.Windows.Media.SolidColorBrush([System.Windows.Media.Color]::FromRgb(249, 250, 251)) } else { $script:wpfBox.Background = [System.Windows.Media.Brushes]::White }
    } else {
        $script:plainBox.ReadOnly = $ReadOnly
        if ($ReadOnly) { $script:plainBox.BackColor = [System.Drawing.Color]::FromArgb(249, 250, 251) } else { $script:plainBox.BackColor = $White }
    }
}

# ---------------------------------------------------------------- building blocks

function New-Button([string]$Text, [string]$Style = 'secondary') {
    $b = New-Object System.Windows.Forms.Button
    $b.Text = $Text
    $b.Font = $ButtonFont
    $b.FlatStyle = 'Flat'
    $b.Cursor = [System.Windows.Forms.Cursors]::Hand
    $b.Margin = New-Object System.Windows.Forms.Padding(0, 0, 14, 0)
    $b.AutoSize = $true
    $b.MinimumSize = New-Object System.Drawing.Size(180, 62)
    $b.Padding = New-Object System.Windows.Forms.Padding(20, 0, 20, 0)
    switch ($Style) {
        'primary' { $b.BackColor = $ColorAccent; $b.ForeColor = $White; $b.FlatAppearance.BorderSize = 0 }
        'publish' { $b.BackColor = $ColorPublish; $b.ForeColor = $White; $b.FlatAppearance.BorderSize = 0 }
        'link'    { $b.BackColor = $ColorNote; $b.ForeColor = $ColorAccent; $b.FlatAppearance.BorderSize = 0; $b.MinimumSize = New-Object System.Drawing.Size(0, 44); $b.Font = $BigFont }
        default   { $b.BackColor = $White; $b.ForeColor = $ColorText; $b.FlatAppearance.BorderColor = $ColorLine }
    }
    return $b
}

# ---------------------------------------------------------------- the camo banner
# Woodland camo drawn in code (no picture files), with a dark band behind the title so the
# white text is always easy to read. If drawing fails, it falls back to solid forest green.

$ColorForest = [System.Drawing.Color]::FromArgb(34, 70, 42)
$script:camo = $null

function New-CamoBitmap([int]$W, [int]$H) {
    $bmp = New-Object System.Drawing.Bitmap([Math]::Max($W, 1), [Math]::Max($H, 1))
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::FromArgb(86, 107, 62))
    $shades = @(
        [System.Drawing.Color]::FromArgb(52, 74, 40),    # dark green
        [System.Drawing.Color]::FromArgb(107, 89, 59),   # brown
        [System.Drawing.Color]::FromArgb(128, 135, 88),  # khaki
        [System.Drawing.Color]::FromArgb(33, 40, 28)     # near black
    )
    $rnd = New-Object System.Random(1944)   # same pattern every time
    $count = [int](($W * $H) / 900)
    for ($i = 0; $i -lt $count; $i++) {
        $brush = New-Object System.Drawing.SolidBrush($shades[$i % $shades.Count])
        $cx = $rnd.Next(-40, $W + 40); $cy = $rnd.Next(-30, $H + 30)
        $pts = New-Object 'System.Collections.Generic.List[System.Drawing.PointF]'
        $n = 7
        $r = $rnd.Next(14, 46)
        for ($k = 0; $k -lt $n; $k++) {
            $ang = (2 * [Math]::PI * $k / $n)
            $rr = $r * (0.55 + $rnd.NextDouble() * 0.7)
            $pts.Add((New-Object System.Drawing.PointF(($cx + [Math]::Cos($ang) * $rr * 1.7), ($cy + [Math]::Sin($ang) * $rr))))
        }
        $g.FillClosedCurve($brush, $pts.ToArray(), [System.Drawing.Drawing2D.FillMode]::Winding, 0.6)
        $brush.Dispose()
    }
    $g.Dispose()
    return $bmp
}

$banner = New-Object System.Windows.Forms.Panel
$banner.Dock = 'Top'
$banner.Height = 104
$banner.BackColor = $ColorForest
$bannerTitle = 'Carry-on Editor'
if ($config.SenderName) { $bannerTitle = "$($config.SenderName)'s Carry-on Editor" }
$bannerFont = New-Object System.Drawing.Font('Georgia', 30, [System.Drawing.FontStyle]::Bold)
$bannerSub = New-Object System.Drawing.Font('Segoe UI Semibold', 15)
$banner.Add_Paint({ param($sender, $e)
    $g = $e.Graphics
    $w = $sender.Width; $h = $sender.Height
    try {
        if (-not $script:camo -or $script:camo.Width -lt $w) { if ($script:camo) { $script:camo.Dispose() }; $script:camo = New-CamoBitmap ($w + 200) $h }
        $g.DrawImage($script:camo, 0, 0)
    } catch {
        $g.Clear($ColorForest)
    }
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $size = $g.MeasureString($bannerTitle, $bannerFont)
    $bandW = [Math]::Min($w - 20, [int]$size.Width + 70)
    $band = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(205, 20, 36, 24))
    $g.FillRectangle($band, 0, 0, $bandW, $h)
    $band.Dispose()
    $g.DrawString($bannerTitle, $bannerFont, [System.Drawing.Brushes]::White, 30, 10)
    $g.DrawString('Write it. Send it to the editor. Publish it.', $bannerSub, (New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(220, 232, 214))), 33, 62)
})
$banner.Add_Resize({ $banner.Invalidate() })

# ---------------------------------------------------------------- the main window

$form = New-Object System.Windows.Forms.Form
$form.Text = $bannerTitle
$form.Size = New-Object System.Drawing.Size(1440, 960)
$form.MinimumSize = New-Object System.Drawing.Size(1100, 720)
$form.StartPosition = 'CenterScreen'
$form.Font = $BigFont
$form.BackColor = $White
try { $form.Icon = [System.Drawing.Icon]::ExtractAssociatedIcon($LauncherPath) } catch { }

# Left: the list of articles
$side = New-Object System.Windows.Forms.Panel
$side.Dock = 'Left'
$side.Width = 470
$side.BackColor = $ColorSide
$side.Padding = New-Object System.Windows.Forms.Padding(22, 22, 22, 18)


$btnNew = New-Button '+  New article' 'primary'
$btnNew.Dock = 'Top'
$btnNew.Height = 64

$gap1 = New-Object System.Windows.Forms.Panel; $gap1.Dock = 'Top'; $gap1.Height = 18

$listTitle = New-Object System.Windows.Forms.Label
$listTitle.Text = 'YOUR ARTICLES'
$listTitle.Font = New-Object System.Drawing.Font('Segoe UI Semibold', 13)
$listTitle.ForeColor = $ColorMuted
$listTitle.Dock = 'Top'
$listTitle.Height = 34

$list = New-Object System.Windows.Forms.ListView
$list.View = 'Details'
$list.FullRowSelect = $true
$list.HideSelection = $false
$list.MultiSelect = $false
$list.HeaderStyle = 'None'
$list.BorderStyle = 'None'
$list.BackColor = $ColorSide
$list.ForeColor = $ColorText
$list.Font = New-Object System.Drawing.Font('Segoe UI', 16)
$list.SmallImageList = $icons
$list.ShowItemToolTips = $true
$list.Dock = 'Fill'
[void]$list.Columns.Add('Article', 410)

$sideBottom = New-Object System.Windows.Forms.FlowLayoutPanel
$sideBottom.Dock = 'Bottom'
$sideBottom.Height = 80
$sideBottom.Padding = New-Object System.Windows.Forms.Padding(0, 14, 0, 0)
$btnImport = New-Button 'Add a Word file'
$btnDelete = New-Button 'Delete'
$btnDelete.MinimumSize = New-Object System.Drawing.Size(120, 62)
$sideBottom.Controls.AddRange(@($btnImport, $btnDelete))

$side.Controls.Add($list)
$side.Controls.Add($listTitle)
$side.Controls.Add($gap1)
$side.Controls.Add($btnNew)
$side.Controls.Add($sideBottom)
$list.BringToFront()

# Right: title, status line, editor's note, writing box, buttons
$main = New-Object System.Windows.Forms.Panel
$main.Dock = 'Fill'
$main.BackColor = $White
$main.Padding = New-Object System.Windows.Forms.Padding(34, 26, 34, 20)

$titleBox = New-Object System.Windows.Forms.TextBox
$titleBox.Dock = 'Top'
$titleBox.Font = New-Object System.Drawing.Font('Georgia', 26, [System.Drawing.FontStyle]::Bold)
$titleBox.BorderStyle = 'None'
$titleBox.ForeColor = $ColorText

$titleLine = New-Object System.Windows.Forms.Panel; $titleLine.Dock = 'Top'; $titleLine.Height = 2; $titleLine.BackColor = $ColorLine

$statusLine = New-Object System.Windows.Forms.Label
$statusLine.Dock = 'Top'
$statusLine.Height = 66
$statusLine.Font = $BigFont
$statusLine.ForeColor = $ColorMuted
$statusLine.TextAlign = 'MiddleLeft'

# The editor's note (only for edited articles)
$notePanel = New-Object System.Windows.Forms.Panel
$notePanel.Dock = 'Top'
$notePanel.Height = 240
$notePanel.BackColor = $ColorNote
$notePanel.Padding = New-Object System.Windows.Forms.Padding(22, 14, 22, 10)
$noteHead = New-Object System.Windows.Forms.Panel; $noteHead.Dock = 'Top'; $noteHead.Height = 48; $noteHead.BackColor = $ColorNote
$noteTitle = New-Object System.Windows.Forms.Label
$noteTitle.Text = 'What the editor changed'
$noteTitle.Font = $HeadFont
$noteTitle.ForeColor = $ColorText
$noteTitle.Dock = 'Left'
$noteTitle.Width = 440
$btnOriginal = New-Button 'See my original' 'link'
$btnOriginal.Dock = 'Right'
$noteHead.Controls.Add($noteTitle)
$noteHead.Controls.Add($btnOriginal)
$noteBox = New-Object System.Windows.Forms.TextBox
$noteBox.Multiline = $true
$noteBox.ReadOnly = $true
$noteBox.BorderStyle = 'None'
$noteBox.BackColor = $ColorNote
$noteBox.ForeColor = $ColorText
$noteBox.Font = $TextFont
$noteBox.ScrollBars = 'Vertical'
$noteBox.Dock = 'Fill'
$notePanel.Controls.Add($noteBox)
$notePanel.Controls.Add($noteHead)
$noteBox.BringToFront()
$noteGap = New-Object System.Windows.Forms.Panel; $noteGap.Dock = 'Top'; $noteGap.Height = 16

$editorFrame = New-Object System.Windows.Forms.Panel
$editorFrame.Dock = 'Fill'
$editorFrame.Padding = New-Object System.Windows.Forms.Padding(1)
$editorFrame.BackColor = $ColorLine
$editorFrame.Controls.Add($editorControl)

$actions = New-Object System.Windows.Forms.FlowLayoutPanel
$actions.Dock = 'Bottom'
$actions.Height = 92
$actions.Padding = New-Object System.Windows.Forms.Padding(0, 22, 0, 0)
$btnSendEditor = New-Button 'Send to editor' 'primary'
$btnPublish    = New-Button 'Publish' 'publish'
$btnTakeBack   = New-Button 'Take it back'
$btnSaveWord   = New-Button 'Save as Word file'
$actions.Controls.AddRange(@($btnSendEditor, $btnPublish, $btnTakeBack, $btnSaveWord))

$main.Controls.Add($editorFrame)
$main.Controls.Add($noteGap)
$main.Controls.Add($notePanel)
$main.Controls.Add($statusLine)
$main.Controls.Add($titleLine)
$main.Controls.Add($titleBox)
$main.Controls.Add($actions)
$editorFrame.BringToFront()

# Bottom bar
$bar = New-Object System.Windows.Forms.StatusStrip
$bar.Font = $BigFont
$bar.BackColor = $ColorSide
$bar.SizingGrip = $false
$barSaved = New-Object System.Windows.Forms.ToolStripStatusLabel; $barSaved.Spring = $true; $barSaved.TextAlign = 'MiddleLeft'
$barWords = New-Object System.Windows.Forms.ToolStripStatusLabel
$barOnline = New-Object System.Windows.Forms.ToolStripStatusLabel
$barOnline.Margin = New-Object System.Windows.Forms.Padding(24, 3, 8, 3)
[void]$bar.Items.Add($barSaved); [void]$bar.Items.Add($barWords); [void]$bar.Items.Add($barOnline)

$form.Controls.Add($main)
$form.Controls.Add($side)
$form.Controls.Add($bar)
$form.Controls.Add($banner)
$main.BringToFront()

# ---------------------------------------------------------------- showing articles

function Get-StatusLineText($a) {
    switch ($a.Status) {
        'Queued'    { if ($script:online -eq $false) { return "With the editor. It goes as soon as the laptop is back online, and comes back by itself." } else { return "With the editor. It usually comes back in a minute or two, by itself." } }
        'Edited'    { return "Edited. This is the editor's version, and you can still change it. When it's ready, click Publish." }
        'Published' { return "Published. Sent to $($config.PublisherEmail) on $(Format-Time $a.PublishedAt)." }
        'Problem'   { return "The editor couldn't finish this one. $($a.LastError)" }
        default     { return "Saves by itself as you type, with or without the internet." }
    }
}

function Set-OnlineText {
    if ($script:online) { $barOnline.Text = 'Online'; $barOnline.ForeColor = $ColorPublish }
    else { $barOnline.Text = 'Offline (you can keep writing)'; $barOnline.ForeColor = $ColorWarn }
}

function Update-Buttons($a) {
    foreach ($b in @($btnSendEditor, $btnPublish, $btnTakeBack, $btnSaveWord)) { $b.Visible = $false }
    if (-not $a) { return }
    $btnSaveWord.Visible = $true
    switch ($a.Status) {
        'Queued'    { $btnTakeBack.Visible = $true }
        'Published' { $btnPublish.Visible = $true; $btnPublish.Text = 'Publish again' }
        'Problem'   { $btnSendEditor.Visible = $true; $btnSendEditor.Text = 'Send to editor again'; $btnPublish.Visible = $true; $btnPublish.Text = 'Publish' }
        'Edited'    { $btnPublish.Visible = $true; $btnPublish.Text = 'Publish' }
        default     { $btnSendEditor.Visible = $true; $btnSendEditor.Text = 'Send to editor'; $btnPublish.Visible = $true; $btnPublish.Text = 'Publish' }
    }
}

function Show-Article($a) {
    $script:loading = $true
    try {
        $script:current = $a
        $script:showingOriginal = $false
        if (-not $a) {
            $titleBox.Text = ''
            $titleBox.ReadOnly = $true
            Set-EditorText ''
            Set-EditorReadOnly $true
            $statusLine.Text = "Click 'New article' to start writing, or 'Add a Word file' to bring one in."
            $statusLine.ForeColor = $ColorMuted
            $notePanel.Visible = $false; $noteGap.Visible = $false
            $barWords.Text = ''
            Update-Buttons $null
            return
        }
        $hasEdit = ($a.EditedText -and $a.Status -in @('Edited', 'Published'))
        $locked = ($a.Status -in @('Queued', 'Published'))
        $titleBox.Text = $a.Title
        $titleBox.ReadOnly = $locked
        if ($hasEdit) { Set-EditorText $a.EditedText } else { Set-EditorText $a.Text }
        Set-EditorReadOnly $locked
        $notePanel.Visible = $hasEdit; $noteGap.Visible = $hasEdit
        $noteBox.Text = ConvertTo-WindowsNewlines ([string]$a.EditSummary)
        $btnOriginal.Text = 'See my original'
        $statusLine.Text = Get-StatusLineText $a
        if ($a.Status -eq 'Problem') { $statusLine.ForeColor = $ColorError } else { $statusLine.ForeColor = $ColorMuted }
        $barWords.Text = "$(Get-WordCount (Get-EditorText)) words"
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
            $title = $a.Title; if (-not $title) { $title = '(no title)' }
            $kind = [string]$a.Status
            if ($kind -notin @('Queued', 'Edited', 'Published', 'Problem')) { $kind = 'Draft' }
            $item = New-Object System.Windows.Forms.ListViewItem($title)
            $item.ImageKey = $kind
            $item.ToolTipText = Get-StatusText $a
            $item.Tag = $a.Id
            if ($kind -eq 'Published') { $item.ForeColor = $ColorMuted }
            [void]$list.Items.Add($item)
            if ($a.Id -eq $SelectId) { $item.Selected = $true; $selected = $a }

            # Tell the writer, quietly, when the editor finishes one.
            $prev = $script:knownStatus[$a.Id]
            if ($prev -eq 'Queued' -and $a.Status -eq 'Edited') { $barSaved.Text = "The editor finished `"$title`"." }
            $script:knownStatus[$a.Id] = $a.Status
        }
        $list.EndUpdate()
        if (-not $selected -and $articles.Count -gt 0) { $list.Items[0].Selected = $true; $selected = $articles[0] }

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
    if (-not $script:current -or -not $script:dirty -or $script:showingOriginal) { return }
    $saveTitle = $titleBox.Text.Trim(); if (-not $saveTitle) { $saveTitle = 'Untitled article' }
    $saveText = Get-EditorText
    $updated = Update-Article $script:current.Id { param($x)
        if ($x.Status -eq 'Edited') { $x.Title = $saveTitle; $x.EditedText = $saveText }
        elseif ($x.Status -notin @('Queued', 'Published')) { $x.Title = $saveTitle; $x.Text = $saveText }
    }
    $script:dirty = $false
    if ($updated) {
        $script:current = $updated
        $barSaved.Text = 'Saved at ' + (Get-Date).ToString('h:mm tt')
        foreach ($item in $list.Items) { if ($item.Tag -eq $updated.Id) { $item.Text = $updated.Title } }
    }
}

function Invoke-Safe([scriptblock]$Action) {
    if ($script:busy) { return }
    $script:busy = $true
    try { & $Action }
    catch { Write-Log "Error: $($_.Exception.Message)"; Show-Message $_.Exception.Message 'Warning' }
    finally { $script:busy = $false }
}

function Start-EditorWork {
    $script:lastKick = Get-Date
    try { Start-Background -EditsOnly } catch { Write-Log "Couldn't start the editor work: $($_.Exception.Message)" }
}

# ---------------------------------------------------------------- buttons

$saveTimer = New-Object System.Windows.Forms.Timer
$saveTimer.Interval = 1500
$saveTimer.Add_Tick({ $saveTimer.Stop(); try { Save-Current } catch { Write-Log "Autosave failed: $($_.Exception.Message)"; $barSaved.Text = 'Could not save. Trying again...'; $script:dirty = $true } })

$onTyped = {
    if ($script:loading -or -not $script:current -or $script:showingOriginal) { return }
    $script:dirty = $true
    $barSaved.Text = 'Saving...'
    $barWords.Text = "$(Get-WordCount (Get-EditorText)) words"
    $saveTimer.Stop(); $saveTimer.Start()
}
if ($script:wpfBox) { $script:wpfBox.Add_TextChanged($onTyped) } else { $script:plainBox.Add_TextChanged($onTyped) }
$titleBox.Add_TextChanged($onTyped)

$list.Add_SelectedIndexChanged({
    if ($script:refreshing -or $script:loading -or $list.SelectedItems.Count -eq 0) { return }
    $id = [string]$list.SelectedItems[0].Tag
    if ($script:current -and $script:current.Id -eq $id) { return }
    try { Save-Current } catch { }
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
    foreach ($f in $picker.FileNames) { try { $lastId = (Import-ArticleFromFile $f).Id } catch { Show-Message $_.Exception.Message } }
    if ($lastId) { Refresh-List $lastId | Out-Null }
} })

$btnDelete.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $a = Get-Article $script:current.Id
    if (-not (Ask-YesNo "Delete `"$($a.Title)`"?`r`n`r`nIt goes to Documents > $(Split-Path -Leaf $DataDir) > Deleted, in case you need it back." 'Delete' 'Keep it')) { return }
    Remove-ArticleToBin $a.Id
    $script:current = $null
    Refresh-List $null | Out-Null
} })

# Send to editor: no questions. It goes when the laptop is online and comes back by itself.
$btnSendEditor.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $script:dirty = $true
    Save-Current
    $a = Get-Article $script:current.Id
    if (-not $a.Text -or -not $a.Text.Trim()) { Show-Message "There's nothing to edit yet. Write the article first."; return }
    Update-Article $a.Id { param($x) if ($x.Status -notin @('Queued', 'Edited', 'Published')) { $x.Status = 'Queued'; $x.QueuedAt = Get-NowText; $x.LastError = '' } } | Out-Null
    Refresh-List $a.Id | Out-Null
    Start-EditorWork
} })

$btnTakeBack.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    Update-Article $script:current.Id { param($x) if ($x.Status -eq 'Queued') { $x.Status = 'Draft' } } | Out-Null
    Refresh-List $script:current.Id | Out-Null
} })

# See my original: switches the writing box between the editor's version and the writer's own.
$btnOriginal.Add_Click({
    if (-not $script:current) { return }
    Save-Current
    $a = Get-Article $script:current.Id
    $script:loading = $true
    try {
        if (-not $script:showingOriginal) {
            $script:showingOriginal = $true
            Set-EditorText $a.Text
            Set-EditorReadOnly $true
            $btnOriginal.Text = "Back to the edited version"
            $statusLine.Text = 'This is what you wrote, kept just as it was. It is not what gets published.'
        } else {
            $script:showingOriginal = $false
            Set-EditorText $a.EditedText
            Set-EditorReadOnly ($a.Status -eq 'Published')
            $btnOriginal.Text = 'See my original'
            $statusLine.Text = Get-StatusLineText $a
        }
    } finally { $script:loading = $false }
})

# Publish: today this emails the article to the publisher (see Publish-Article in Common.ps1).
$btnPublish.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    $script:dirty = $true
    Save-Current
    $a = Get-Article $script:current.Id
    if ($a.Status -eq 'Queued') { return }
    $what = 'as you wrote it'
    if ($a.Status -in @('Edited', 'Published') -and $a.EditedText) { $what = "with the editor's changes" }
    if (-not (Ask-YesNo "Publish `"$($a.Title)`" $what?`r`n`r`nThis emails it to your publisher, $($config.PublisherEmail), as a Word file." 'Publish' 'Not yet')) { return }
    if ($config.EmailMode -eq 'smtp' -and -not (Test-MailOnline $config)) { Show-Message "You're not online right now, so it can't be emailed yet. Try again when the internet is back. Nothing is lost."; return }
    $r = Publish-Article $a $config
    if (-not $r.Done) { Show-Message $r.Message; return }
    $file = $r.File; $note = $r.Message
    Update-Article $a.Id { param($x) $x.Status = 'Published'; $x.PublishedAt = Get-NowText; $x.PublishedFile = $file; $x.Note = $note } | Out-Null
    Refresh-List $a.Id | Out-Null
    Show-Message $note
} })

$btnSaveWord.Add_Click({ Invoke-Safe {
    if (-not $script:current) { return }
    Save-Current
    $a = Get-Article $script:current.Id
    $dlg = New-Object System.Windows.Forms.SaveFileDialog
    $dlg.Title = 'Save as a Word file'
    $dlg.Filter = 'Word document (*.docx)|*.docx'
    $dlg.InitialDirectory = [Environment]::GetFolderPath('MyDocuments')
    $dlg.FileName = (Get-SafeFileName $a.Title) + '.docx'
    if ($dlg.ShowDialog($form) -ne [System.Windows.Forms.DialogResult]::OK) { return }
    Write-DocxFile $dlg.FileName (Get-PublishText $a)
    Show-Message "Saved as $($dlg.FileName)"
} })

# Every 15 seconds: save and refresh the list. Every minute: check the internet and start any waiting edits.
$checkTimer = New-Object System.Windows.Forms.Timer
$checkTimer.Interval = 15000
$checkTimer.Add_Tick({
    if ($script:busy) { return }
    $script:tick++
    $script:busy = $true
    try {
        Save-Current
        $articles = @(Refresh-List $null)
        if (($script:tick % 4) -eq 1) {
            $script:online = Test-GeminiOnline
            Set-OnlineText
            if ($script:current -and $script:current.Status -eq 'Queued') { $statusLine.Text = Get-StatusLineText $script:current }
        }
        $waiting = @($articles | Where-Object { $_.Status -eq 'Queued' }).Count
        if ($waiting -gt 0 -and $script:online -and ((Get-Date) - $script:lastKick).TotalSeconds -ge 60) { Start-EditorWork }
    } catch { Write-Log "Background check failed: $($_.Exception.Message)" }
    finally { $script:busy = $false }
})

$form.Add_Shown({
    $script:busy = $true
    try {
        foreach ($f in $filesToAdd) { try { $null = Import-ArticleFromFile $f } catch { Show-Message $_.Exception.Message } }
        foreach ($a in @(Get-Articles)) { $script:knownStatus[$a.Id] = $a.Status }
        Refresh-List $null | Out-Null
        $script:online = Test-GeminiOnline
        Set-OnlineText
        if ($script:online -and @(Get-Articles | Where-Object { $_.Status -eq 'Queued' }).Count -gt 0) { Start-EditorWork }
    } catch { Write-Log "Startup failed: $($_.Exception.Message)" }
    finally { $script:busy = $false }
    $checkTimer.Start()
})

$form.Add_FormClosing({
    $checkTimer.Stop(); $saveTimer.Stop()
    try { Save-Current } catch { Write-Log "Save on close failed: $($_.Exception.Message)" }
})

try {
    Show-Article $null
    $barOnline.Text = 'Checking the internet...'
    [System.Windows.Forms.Application]::Run($form)
} catch {
    Write-Log "Error: $($_.Exception.Message)"
    Show-Message $_.Exception.Message
} finally {
    Exit-Lock $appLock
}
