<#
  Common.ps1: shared pieces for Carry-on Editor (edits with Google's free Gemini tier).
  Dot-sourced by ChatGPTEditor.ps1 (the writing app) and Background.ps1 (edits waiting
  articles and checks for updates, with no window).
  Runs on Windows PowerShell 5.1, which ships with Windows 10 and 11.
#>

$ErrorActionPreference = 'Stop'
$ProgramVersion = '2.1.0'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$AppName          = 'Carry-on Editor'
# The program folder is wherever this file lives (new installs: %LOCALAPPDATA%\CarryOnEditor;
# copies installed before the rename keep working from %LOCALAPPDATA%\ChatGPTEditor).
$AppDir           = Join-Path $env:LOCALAPPDATA 'CarryOnEditor'
if ($PSScriptRoot -and (Split-Path -Leaf $PSScriptRoot) -in @('CarryOnEditor', 'ChatGPTEditor')) { $AppDir = $PSScriptRoot }
$ConfigPath       = Join-Path $AppDir 'config.json'
$InstructionsPath = Join-Path $AppDir 'instructions.txt'
$LogPath          = Join-Path $AppDir 'log.txt'
$LauncherPath     = Join-Path $AppDir 'CarryOnEditor.exe'
if (-not (Test-Path -LiteralPath $LauncherPath) -and (Test-Path -LiteralPath (Join-Path $AppDir 'ChatGPTEditor.exe'))) { $LauncherPath = Join-Path $AppDir 'ChatGPTEditor.exe' }
$AppUserModelId   = 'CarryOnEditor.Writer'
if ((Split-Path -Leaf $AppDir) -eq 'ChatGPTEditor') { $AppUserModelId = 'ChatGPTEditor.Writer' }
$StatePath        = Join-Path $AppDir 'state.json'
$VersionPath      = Join-Path $AppDir 'version.json'
$UpdateFlagPath   = Join-Path $AppDir 'updating.flag'

# The writer's articles live in Documents so they can find them (and so OneDrive backs them up if it's on).
$DataDir     = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Carry-on Editor'
# Copies installed before the rename keep using their old folder until setup moves it.
$__oldData  = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Article Editor'
if (-not (Test-Path -LiteralPath $DataDir) -and (Test-Path -LiteralPath $__oldData)) { $DataDir = $__oldData }
$ArticlesDir = Join-Path $DataDir 'Articles'
$SentDir     = Join-Path $DataDir 'Sent copies'
$DeletedDir  = Join-Path $DataDir 'Deleted'

# Extra large type everywhere, for easy reading.
$BigFont    = New-Object System.Drawing.Font('Segoe UI', 16)
$TextFont   = New-Object System.Drawing.Font('Segoe UI', 18)
$HeadFont   = New-Object System.Drawing.Font('Segoe UI Semibold', 20)
$ButtonFont = New-Object System.Drawing.Font('Segoe UI Semibold', 16)

# Colors
$ColorAccent  = [System.Drawing.Color]::FromArgb(37, 99, 235)    # blue: Send to editor
$ColorPublish = [System.Drawing.Color]::FromArgb(22, 128, 61)    # green: Publish
$ColorSide    = [System.Drawing.Color]::FromArgb(243, 244, 246)  # sidebar
$ColorNote    = [System.Drawing.Color]::FromArgb(254, 249, 231)  # editor's note
$ColorText    = [System.Drawing.Color]::FromArgb(31, 41, 55)
$ColorMuted   = [System.Drawing.Color]::FromArgb(107, 114, 128)
$ColorLine    = [System.Drawing.Color]::FromArgb(209, 213, 219)

# ---------------------------------------------------------------- small helpers

function Write-Log([string]$Message) {
    try { Add-Content -LiteralPath $LogPath -Value ('{0}  {1}' -f (Get-Date -Format s), $Message) -Encoding UTF8 } catch { }
}

# Message boxes in extra large type (Windows' own message box can't be made bigger).
# Returns the index of the button clicked (0 = first), or -1 if the window was closed.
function Show-BigDialog([string]$Text, [string[]]$Buttons, [int]$Default = 0) {
    $dlg = New-Object System.Windows.Forms.Form
    $dlg.Text = $AppName
    $dlg.Font = $BigFont
    $dlg.BackColor = [System.Drawing.Color]::White
    $dlg.StartPosition = 'CenterScreen'
    $dlg.FormBorderStyle = 'FixedDialog'
    $dlg.MaximizeBox = $false
    $dlg.MinimizeBox = $false
    $dlg.TopMost = $true
    $dlg.ClientSize = New-Object System.Drawing.Size(760, 320)

    $label = New-Object System.Windows.Forms.Label
    $label.Text = $Text
    $label.Font = $TextFont
    $label.ForeColor = $ColorText
    $label.Location = New-Object System.Drawing.Point(32, 28)
    $label.MaximumSize = New-Object System.Drawing.Size(696, 0)
    $label.AutoSize = $true
    $dlg.Controls.Add($label)
    $needed = $label.GetPreferredSize((New-Object System.Drawing.Size(696, 0))).Height + 150
    if ($needed -gt 320) { $dlg.ClientSize = New-Object System.Drawing.Size(760, [Math]::Min($needed, 760)) }

    $row = New-Object System.Windows.Forms.FlowLayoutPanel
    $row.FlowDirection = 'RightToLeft'
    $row.Dock = 'Bottom'
    $row.Height = 88
    $row.Padding = New-Object System.Windows.Forms.Padding(24, 16, 24, 16)
    $row.BackColor = [System.Drawing.Color]::FromArgb(249, 250, 251)
    $script:bigDialogResult = -1
    for ($i = $Buttons.Count - 1; $i -ge 0; $i--) {
        $b = New-Object System.Windows.Forms.Button
        $b.Text = $Buttons[$i]
        $b.Font = $ButtonFont
        $b.AutoSize = $true
        $b.MinimumSize = New-Object System.Drawing.Size(150, 54)
        $b.Padding = New-Object System.Windows.Forms.Padding(14, 0, 14, 0)
        $b.Margin = New-Object System.Windows.Forms.Padding(12, 0, 0, 0)
        $b.FlatStyle = 'Flat'
        $b.FlatAppearance.BorderColor = $ColorLine
        if ($i -eq $Default) { $b.BackColor = $ColorAccent; $b.ForeColor = [System.Drawing.Color]::White; $b.FlatAppearance.BorderSize = 0; $dlg.AcceptButton = $b }
        else { $b.BackColor = [System.Drawing.Color]::White; $b.ForeColor = $ColorText }
        $b.Tag = $i
        $b.Add_Click({ param($s, $e) $script:bigDialogResult = [int]$s.Tag; $s.FindForm().Close() })
        $row.Controls.Add($b)
    }
    $dlg.Controls.Add($row)
    [void]$dlg.ShowDialog()
    $dlg.Dispose()
    return $script:bigDialogResult
}

function Show-Message([string]$Text, [string]$Icon = 'Information') { [void](Show-BigDialog $Text @('OK')) }

function Ask-YesNo([string]$Text, [string]$Yes = 'Yes', [string]$No = 'No') {
    return ((Show-BigDialog $Text @($Yes, $No)) -eq 0)
}

function Unprotect-Secret([string]$Cipher) {
    # Secrets are encrypted with Windows DPAPI for this Windows user only.
    $secure = ConvertTo-SecureString $Cipher
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

function Get-HelpLine($Config) {
    if ($Config -and $Config.HelpContact) { return "If this keeps happening, call $($Config.HelpContact)." }
    return ''
}

function ConvertTo-WindowsNewlines([string]$Text) {
    return (($Text -replace "`r`n", "`n") -replace "`r", "`n") -replace "`n", "`r`n"
}

function Get-WordCount([string]$Text) {
    if (-not $Text) { return 0 }
    return @($Text -split '\s+' | Where-Object { $_ }).Count
}

function Get-Config {
    if (-not (Test-Path -LiteralPath $ConfigPath)) { return $null }
    $c = Get-Content -LiteralPath $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $defaults = [ordered]@{
        Model           = 'gemini-3.5-flash-lite'
        GeminiKey       = ''
        PublishMethod   = 'email'
        ReviewEmail     = $false
        UpdateRepo      = ''
        UpdateBranch    = 'main'
        UpdateToken     = ''
        UpdateEveryHours = 6
        EmailMode       = 'manual'
        EmailSubject    = 'New article: {Title}'
        EmailBody       = "Hi {PublisherName},`n`nAttached is my new article, `"{Title}`".`n`nThanks,`n{SenderName}"
        HelpContact     = ''
        SenderName      = ''
        PublisherName   = ''
        PublisherEmail  = ''
    }
    foreach ($k in $defaults.Keys) {
        if (-not $c.PSObject.Properties[$k]) { $c | Add-Member -NotePropertyName $k -NotePropertyValue $defaults[$k] }
    }
    return $c
}

function Initialize-DataFolders {
    foreach ($d in @($DataDir, $ArticlesDir, $SentDir)) {
        if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Path $d -Force | Out-Null }
    }
}

function Get-SafeFileName([string]$Name) {
    $clean = ($Name -replace '[\\/:*?"<>|\x00-\x1F]', ' ').Trim().TrimEnd('.')
    $clean = $clean -replace '\s{2,}', ' '
    if (-not $clean) { $clean = 'Article' }
    if ($clean.Length -gt 80) { $clean = $clean.Substring(0, 80).Trim() }
    return $clean
}

function Get-UniquePath([string]$Folder, [string]$BaseName, [string]$Extension) {
    $candidate = Join-Path $Folder "$BaseName$Extension"
    $n = 2
    while (Test-Path -LiteralPath $candidate) {
        $candidate = Join-Path $Folder "$BaseName ($n)$Extension"
        $n++
    }
    return $candidate
}

function Get-Time([string]$Text) {
    if (-not $Text) { return $null }
    return [DateTimeOffset]::Parse($Text, [Globalization.CultureInfo]::InvariantCulture)
}

function Format-Time([string]$Text) {
    $t = Get-Time $Text
    if ($null -eq $t) { return '' }
    return $t.LocalDateTime.ToString('dddd, MMMM d \a\t h:mm tt')
}

function Get-NowText { return [DateTimeOffset]::Now.ToString('o') }

# A named lock shared by the app and the background sender, so they never write the same file at once.
function Use-Lock([string]$Name, [scriptblock]$Body, [int]$TimeoutMs = 15000) {
    $__mutex = New-Object System.Threading.Mutex($false, "Local\$Name")
    $__have = $false
    try {
        try { $__have = $__mutex.WaitOne($TimeoutMs) }
        catch {
            if ($_.Exception -is [System.Threading.AbandonedMutexException] -or $_.Exception.InnerException -is [System.Threading.AbandonedMutexException]) { $__have = $true }
            else { throw }
        }
        if (-not $__have) { throw 'Carry-on Editor is busy for a moment. Please try again.' }
        & $Body
    } finally {
        if ($__have) { $__mutex.ReleaseMutex() }
        $__mutex.Dispose()
    }
}

# Try to take a lock without waiting long. Returns the mutex if we got it, otherwise $null.
function Enter-Lock([string]$Name, [int]$TimeoutMs = 0) {
    $m = New-Object System.Threading.Mutex($false, "Local\$Name")
    $have = $false
    try { $have = $m.WaitOne($TimeoutMs) }
    catch {
        if ($_.Exception -is [System.Threading.AbandonedMutexException] -or $_.Exception.InnerException -is [System.Threading.AbandonedMutexException]) { $have = $true }
        else { $m.Dispose(); throw }
    }
    if ($have) { return $m }
    $m.Dispose()
    return $null
}

function Exit-Lock($Mutex) {
    if ($Mutex) { try { $Mutex.ReleaseMutex() } catch { }; $Mutex.Dispose() }
}

# ---------------------------------------------------------------- the article store
#
# One JSON file per article in Documents\Carry-on Editor\Articles.
# Status is one of:
#   Draft      the writer is writing it
#   Queued     sent to the editor; goes to Gemini as soon as the laptop is online
#   Edited     the editor's version is back (EditedText) with a note (EditSummary).
#              The writer's own version stays in Text, untouched.
#   Published  emailed to the publisher (PublishedAt)
#   Problem    the editor couldn't finish (LastError); the writer can send it again

$ArticleFields = [ordered]@{
    Id = ''; Title = ''; Text = ''; EditedText = ''; EditSummary = ''
    Status = 'Draft'; Created = ''; Modified = ''; QueuedAt = ''; EditedAt = ''
    PublishedAt = ''; PublishedFile = ''; LastError = ''; Note = ''
}

function Get-ArticlePath([string]$Id) { return (Join-Path $ArticlesDir "$Id.json") }

function Read-ArticleFile([string]$Path) {
    $a = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) | ConvertFrom-Json
    foreach ($k in $ArticleFields.Keys) {
        if (-not $a.PSObject.Properties[$k]) { $a | Add-Member -NotePropertyName $k -NotePropertyValue $ArticleFields[$k] }
        elseif ($null -eq $a.$k) { $a.$k = $ArticleFields[$k] }
    }
    return $a
}

function Write-ArticleFile($Article) {
    $Article.Modified = Get-NowText
    $path = Get-ArticlePath $Article.Id
    $tmp = "$path.tmp"
    [IO.File]::WriteAllText($tmp, ($Article | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
    if (Test-Path -LiteralPath $path) {
        try { [IO.File]::Replace($tmp, $path, $null) }
        catch { Copy-Item -LiteralPath $tmp -Destination $path -Force; Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
    } else {
        [IO.File]::Move($tmp, $path)
    }
}

function New-Article([string]$Title, [string]$Text) {
    $now = Get-NowText
    $a = New-Object psobject
    foreach ($k in $ArticleFields.Keys) { $a | Add-Member -NotePropertyName $k -NotePropertyValue $ArticleFields[$k] }
    $a.Id = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6)
    $a.Title = $Title
    $a.Text = $Text
    $a.Created = $now
    Use-Lock 'ChatGPTEditorStore' { Write-ArticleFile $a }
    return $a
}

function Get-Article([string]$Id) {
    $path = Get-ArticlePath $Id
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    return Read-ArticleFile $path
}

function Get-Articles {
    $list = New-Object System.Collections.Generic.List[object]
    if (-not (Test-Path -LiteralPath $ArticlesDir)) { return $list }
    foreach ($f in Get-ChildItem -LiteralPath $ArticlesDir -Filter '*.json' -File) {
        try { $list.Add((Read-ArticleFile $f.FullName)) }
        catch { Write-Log "Skipped unreadable article file $($f.Name): $($_.Exception.Message)" }
    }
    return @($list | Sort-Object -Property Created -Descending)
}

# Read the newest copy from disk, change it, write it back, all under the store lock.
# $Change gets the article as its only argument. Returns the updated article, or $null if it is gone.
function Update-Article([string]$Id, [scriptblock]$Change) {
    $__id = $Id
    $__change = $Change
    return (Use-Lock 'ChatGPTEditorStore' {
        $__path = Get-ArticlePath $__id
        if (-not (Test-Path -LiteralPath $__path)) { return $null }
        $__a = Read-ArticleFile $__path
        & $__change $__a | Out-Null
        Write-ArticleFile $__a
        return $__a
    })
}

function Remove-ArticleToBin([string]$Id) {
    Use-Lock 'ChatGPTEditorStore' {
        $p = Get-ArticlePath $Id
        if (Test-Path -LiteralPath $p) {
            if (-not (Test-Path -LiteralPath $DeletedDir)) { New-Item -ItemType Directory -Path $DeletedDir -Force | Out-Null }
            Move-Item -LiteralPath $p -Destination (Join-Path $DeletedDir "$Id.json") -Force
        }
    }
}

function Get-StatusText($Article) {
    switch ($Article.Status) {
        'Draft'     { return 'Writing' }
        'Queued'    { return 'With the editor' }
        'Edited'    { return 'Edited' }
        'Published' { $t = Get-Time $Article.PublishedAt; if ($t) { return 'Published ' + $t.LocalDateTime.ToString('MMM d') } else { return 'Published' } }
        'Problem'   { return 'Needs another try' }
        default     { return 'Writing' }
    }
}

# The text that gets published: the editor's version if there is one, otherwise the writer's.
function Get-PublishText($Article) {
    if ($Article.EditedText -and $Article.Status -in @('Edited', 'Published')) { return [string]$Article.EditedText }
    return [string]$Article.Text
}

# Small settings the program keeps for itself (next edit try, last update check).
function Get-State {
    try { if (Test-Path -LiteralPath $StatePath) { return ([IO.File]::ReadAllText($StatePath, [Text.Encoding]::UTF8) | ConvertFrom-Json) } } catch { }
    return [pscustomobject]@{}
}
function Set-StateValue([string]$Key, $Val) {
    # (Not named $Name/$Body: those belong to Use-Lock and would be hidden inside the block.)
    $__key = $Key; $__val = $Val
    Use-Lock 'ChatGPTEditorState' {
        $st = Get-State
        if ($st.PSObject.Properties[$__key]) { $st.$__key = $__val } else { $st | Add-Member -NotePropertyName $__key -NotePropertyValue $__val }
        [IO.File]::WriteAllText($StatePath, ($st | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
    }
}

# ---------------------------------------------------------------- being online

function Test-Reachable([string]$HostName, [int]$Port, [int]$TimeoutMs = 4000) {
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $iar = $client.BeginConnect($HostName, $Port, $null, $null)
        if (-not $iar.AsyncWaitHandle.WaitOne($TimeoutMs)) { return $false }
        $client.EndConnect($iar)
        return $true
    } catch {
        return $false
    } finally {
        $client.Close()
    }
}

function Test-GeminiOnline { return (Test-Reachable 'generativelanguage.googleapis.com' 443) }

function Test-MailOnline($Config) {
    if ($Config.EmailMode -eq 'smtp' -and $Config.Smtp -and $Config.Smtp.Host) {
        return (Test-Reachable $Config.Smtp.Host ([int]$Config.Smtp.Port))
    }
    return ((Test-Reachable 'www.msftconnecttest.com' 80) -or (Test-Reachable 'www.google.com' 443))
}

# ---------------------------------------------------------------- reading Word files

function Read-DocxText([string]$Path) {
    # Copy first so this works even while the file is open in Word.
    $tmp = Join-Path $env:TEMP ('cge_' + [guid]::NewGuid().ToString() + '.docx')
    Copy-Item -LiteralPath $Path -Destination $tmp
    try {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($tmp)
        try {
            $entry = $zip.GetEntry('word/document.xml')
            if (-not $entry) { throw "That file doesn't look like a Word document." }
            $reader = New-Object System.IO.StreamReader($entry.Open(), [System.Text.Encoding]::UTF8)
            try { $xmlText = $reader.ReadToEnd() } finally { $reader.Dispose() }
        } finally { $zip.Dispose() }
    } finally { Remove-Item -LiteralPath $tmp -ErrorAction SilentlyContinue }

    $xml = New-Object System.Xml.XmlDocument
    $xml.PreserveWhitespace = $true
    $xml.LoadXml($xmlText)
    $ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $ns.AddNamespace('w', 'http://schemas.openxmlformats.org/wordprocessingml/2006/main')

    $paragraphs = New-Object System.Collections.Generic.List[string]
    # Every body paragraph (tables and content controls included). Text boxes are skipped
    # because Word stores them twice (a modern copy and a fallback copy).
    foreach ($p in $xml.SelectNodes('/w:document/w:body//w:p[not(ancestor::w:txbxContent)]', $ns)) {
        $sb = New-Object System.Text.StringBuilder
        foreach ($node in $p.SelectNodes('.//w:r[not(ancestor::w:txbxContent)]/*[self::w:t or self::w:tab or self::w:br or self::w:cr]', $ns)) {
            switch ($node.LocalName) {
                't'     { [void]$sb.Append($node.InnerText) }
                'tab'   { [void]$sb.Append("`t") }
                default { [void]$sb.Append(' ') }
            }
        }
        $paragraphs.Add($sb.ToString())
    }
    return ($paragraphs -join "`n")
}

function Read-DocumentText([string]$Path) {
    $ext = [IO.Path]::GetExtension($Path).ToLowerInvariant()
    switch ($ext) {
        '.docx' { return Read-DocxText $Path }
        '.txt'  { return (Get-Content -LiteralPath $Path -Raw -Encoding UTF8) }
        '.doc'  { throw "This is an older Word file (.doc). Open it in Word, choose File > Save As, pick 'Word Document (*.docx)', then add the new file." }
        default { throw "I can only bring in Word documents (.docx) and text files (.txt)." }
    }
}

function Import-ArticleFromFile([string]$Path) {
    $text = Read-DocumentText $Path
    if (-not $text -or -not $text.Trim()) { throw "$([IO.Path]::GetFileName($Path)) looks empty." }
    $title = [IO.Path]::GetFileNameWithoutExtension($Path)
    $a = New-Article $title (($text -replace "`r`n", "`n") -replace "`n", "`r`n")
    Write-Log "Imported $Path as article $($a.Id)"
    return $a
}

# ---------------------------------------------------------------- writing a .docx

function Get-XmlSafe([string]$Text) {
    $clean = $Text -replace '[\x00-\x08\x0B\x0C\x0E-\x1F]', ''
    return [System.Security.SecurityElement]::Escape($clean)
}

function Write-DocxFile([string]$Path, [string]$Text) {
    $w = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
    $body = New-Object System.Text.StringBuilder
    [void]$body.Append('<?xml version="1.0" encoding="UTF-8" standalone="yes"?>')
    [void]$body.Append('<w:document xmlns:w="' + $w + '"><w:body>')
    $lines = (($Text -replace "`r`n", "`n") -replace "`r", "`n").Split("`n")
    foreach ($line in $lines) {
        [void]$body.Append('<w:p>')
        $pieces = $line.Split("`t")
        for ($i = 0; $i -lt $pieces.Length; $i++) {
            if ($i -gt 0) { [void]$body.Append('<w:r><w:tab/></w:r>') }
            if ($pieces[$i].Length -gt 0) {
                [void]$body.Append('<w:r><w:t xml:space="preserve">' + (Get-XmlSafe $pieces[$i]) + '</w:t></w:r>')
            }
        }
        [void]$body.Append('</w:p>')
    }
    [void]$body.Append('<w:sectPr><w:pgSz w:w="12240" w:h="15840"/><w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="720" w:footer="720" w:gutter="0"/></w:sectPr>')
    [void]$body.Append('</w:body></w:document>')

    $parts = [ordered]@{
        '[Content_Types].xml' = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/></Types>'
        '_rels/.rels' = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>'
        'word/_rels/document.xml.rels' = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>'
        'word/styles.xml' = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:styles xmlns:w="' + $w + '"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="Times New Roman" w:hAnsi="Times New Roman" w:cs="Times New Roman" w:eastAsia="Times New Roman"/><w:sz w:val="24"/><w:szCs w:val="24"/><w:lang w:val="en-US"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after="160" w:line="360" w:lineRule="auto"/></w:pPr></w:pPrDefault></w:docDefaults><w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/><w:qFormat/></w:style></w:styles>'
        'word/document.xml' = $body.ToString()
    }

    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Force }
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::CreateNew)
    try {
        $zip = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($name in $parts.Keys) {
                $entry = $zip.CreateEntry($name)
                $writer = New-Object System.IO.StreamWriter($entry.Open(), $utf8)
                try { $writer.Write($parts[$name]) } finally { $writer.Dispose() }
            }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
}

# ---------------------------------------------------------------- talking to Gemini (Google's free tier)
#
# Uses Google's Gemini API with a free key from Google AI Studio. Only plain, long-standing
# request fields are used: the editing request and the article go in one text message, and
# the edited article comes back as plain text.

$GeminiBase = 'https://generativelanguage.googleapis.com/v1beta/models'

$ApiJob = {
    param([string]$Uri, [string]$Key, [string]$Json)
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    try {
        $r = Invoke-WebRequest -Uri $Uri -Method Post -UseBasicParsing -TimeoutSec 600 `
            -Headers @{ 'x-goog-api-key' = $Key } `
            -ContentType 'application/json; charset=utf-8' `
            -Body ([Text.Encoding]::UTF8.GetBytes($Json))
        # Decode as UTF-8 ourselves: Windows PowerShell 5.1 can garble curly quotes otherwise.
        [pscustomobject]@{ Ok = $true; Status = [int]$r.StatusCode; Body = [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray()); Message = '' }
    } catch {
        $status = 0
        try { $status = [int]$_.Exception.Response.StatusCode } catch { }
        [pscustomobject]@{ Ok = $false; Status = $status; Body = [string]$_.ErrorDetails.Message; Message = $_.Exception.Message }
    }
}

function New-EditResult([bool]$Ok, [string]$Message, [bool]$Offline = $false, [bool]$Cancelled = $false, [string]$EditedText = '', [string]$Note = '', [string]$Limit = '') {
    # Limit is 'minute' or 'day' when Google's free-tier limit stopped the edit.
    return [pscustomobject]@{ Ok = $Ok; Message = $Message; Offline = $Offline; Cancelled = $Cancelled; EditedText = $EditedText; Note = $Note; Limit = $Limit }
}

$NotesMarker = 'NOTES FOR THE WRITER'

# Splits Gemini's answer into the clean article and the note to the writer.
function Split-EditAnswer([string]$Answer) {
    $t = ($Answer -replace "`r`n", "`n") -replace "`r", "`n"
    $lines = $t.Split("`n")
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        if ($lines[$i] -match "(?i)^\W*$NotesMarker\W*$") {
            $article = ($lines[0..([Math]::Max(0, $i - 1))] -join "`n")
            if ($i -eq 0) { $article = '' }
            $note = ''
            if ($i -lt $lines.Count - 1) { $note = ($lines[($i + 1)..($lines.Count - 1)] -join "`n").Trim() }
            $note = $note -replace '\*\*(.+?)\*\*', '$1'
            $note = $note -replace '(?m)^\s*\*\s+', '- '
            return [pscustomobject]@{ Article = $article; Note = $note }
        }
    }
    return [pscustomobject]@{ Article = $t; Note = '' }
}

function Get-EditRequest([string]$Title, [string]$Text) {
    $instructions = ''
    if (Test-Path -LiteralPath $InstructionsPath) { $instructions = (Get-Content -LiteralPath $InstructionsPath -Raw -Encoding UTF8).Trim() }
    if (-not $instructions) { $instructions = 'Please copy edit the article below. Fix spelling, grammar and punctuation, keep my voice, and reply with only the edited article.' }
    $writer = 'the writer'
    if ($script:EditWriterName) { $writer = $script:EditWriterName }
    # Optional voice and style guide for this writer (voice.txt next to the program). It is kept
    # out of the public code and out of updates, so it stays the writer's own.
    $voice = ''
    $voicePath = Join-Path $AppDir 'voice.txt'
    if (Test-Path -LiteralPath $voicePath) { $voice = (Get-Content -LiteralPath $voicePath -Raw -Encoding UTF8).Trim() }
    $instructions = $instructions.Replace('{VoiceGuide}', $voice)
    $instructions = $instructions.Replace('{Title}', $Title).Replace('{Writer}', $writer)
    $instructions = $instructions -replace "(\r?\n){3,}", "`n`n"
    $body = ($Text -replace "`r`n", "`n").Trim()
    return "$instructions`n`n----- ARTICLE -----`n`n$body"
}

# Tidies the edited text so it fits the app's one-paragraph-per-line layout.
function Repair-EditedText([string]$Edited, [string]$Original) {
    $t = (($Edited -replace "`r`n", "`n") -replace "`r", "`n").Trim()
    if ($t -match '^```[^\n]*\n([\s\S]*?)\n```$') { $t = $Matches[1].Trim() }
    $t = $t -replace '^-{3,}\s*ARTICLE\s*-{3,}\s*', ''
    $t = $t -replace '(?m)^#{1,6}\s+', ''
    $t = $t -replace '\*\*(.+?)\*\*', '$1'
    # If their original had no blank lines between paragraphs, drop any the model added.
    $orig = ($Original -replace "`r`n", "`n").Trim()
    if ($orig -notmatch "\n\s*\n") { $t = $t -replace "\n\s*\n+", "`n" }
    else { $t = $t -replace "\n\s*\n\s*\n+", "`n`n" }
    return $t
}

function Get-GeminiErrorText($Body) {
    try {
        $e = ($Body | ConvertFrom-Json).error
        return [pscustomobject]@{ Message = [string]$e.message; Status = [string]$e.status; Reason = [string](@($e.details | ForEach-Object { $_.reason }) -join ' ') }
    } catch { return [pscustomobject]@{ Message = ''; Status = ''; Reason = '' } }
}

# Sends one article to Gemini for a copy edit. Never throws for Gemini problems: check .Ok.
# Runs with no window (from Background.ps1), so it never shows anything itself.
function Invoke-Edit([string]$Text, [string]$Title, $Config) {
    $script:EditWriterName = [string]$Config.SenderName
    if (-not $Config.GeminiKey) { return (New-EditResult $false "There's no Gemini key set up yet. $(Get-HelpLine $Config)") }
    $apiKey = Unprotect-Secret $Config.GeminiKey
    $request = [ordered]@{
        contents = @(
            [ordered]@{ role = 'user'; parts = @([ordered]@{ text = (Get-EditRequest $Title $Text) }) }
        )
    }
    $json = $request | ConvertTo-Json -Depth 10 -Compress
    $uri = "$GeminiBase/$($Config.Model):generateContent"

    $words = Get-WordCount $Text
    $outcome = & $ApiJob $uri $apiKey $json

    if (-not $outcome.Ok) {
        $e = Get-GeminiErrorText $outcome.Body
        Write-Log "Gemini error $($outcome.Status) $($e.Status) $($e.Reason): $($e.Message) $($outcome.Message)"
        $daily = ([string]$outcome.Body -match '(?i)PerDay|per day|daily')
        if ($outcome.Status -eq 429 -or $e.Status -eq 'RESOURCE_EXHAUSTED') {
            if ($daily) { return (New-EditResult $false "Google's free editing allowance for today is used up. It will try again tomorrow by itself." $false $false '' '' 'day') }
            return (New-EditResult $false "Google's free plan asked to slow down. It will try again in a few minutes by itself." $false $false '' '' 'minute')
        }
        if ($e.Reason -match 'API_KEY' -or $e.Message -match '(?i)api key' -or $outcome.Status -in @(401, 403)) {
            return (New-EditResult $false "Google didn't accept the editing key. $(Get-HelpLine $Config)")
        }
        if ($outcome.Status -eq 404) { return (New-EditResult $false "Google says the editing model ($($Config.Model)) isn't available any more. $(Get-HelpLine $Config)") }
        if ($outcome.Status -in @(500, 503, 504)) { return (New-EditResult $false "The editor is busy right now. It will try again in a few minutes by itself." $false $false '' '' 'minute') }
        if ($outcome.Status -eq 0) { return (New-EditResult $false "I couldn't reach Gemini. The internet may have dropped." $true) }
        return (New-EditResult $false "Gemini couldn't edit this one ($($outcome.Status)). $(Get-HelpLine $Config)")
    }

    try { $response = $outcome.Body | ConvertFrom-Json }
    catch { return (New-EditResult $false "Gemini's answer came back garbled. Please try again.") }
    if ($response.promptFeedback -and $response.promptFeedback.blockReason) {
        Write-Log "Gemini blocked the request: $($response.promptFeedback.blockReason)"
        return (New-EditResult $false "The editor wouldn't edit this article. You can still publish it as you wrote it.")
    }
    $cand = @($response.candidates)[0]
    $sb = New-Object System.Text.StringBuilder
    if ($cand -and $cand.content -and $cand.content.parts) {
        foreach ($part in $cand.content.parts) {
            if ($part.thought -eq $true) { continue }
            if ($part.text) { [void]$sb.Append($part.text) }
        }
    }
    $finish = ''
    if ($cand) { $finish = [string]$cand.finishReason }
    if ($finish -eq 'MAX_TOKENS') {
        Write-Log "Gemini stopped early (MAX_TOKENS), $words words."
        return (New-EditResult $false "This article was too long for the editor to finish in one go. Try splitting it into two articles.")
    }
    if ($sb.Length -eq 0) {
        Write-Log "Gemini returned no text. finishReason=$finish"
        if ($finish -and $finish -ne 'STOP') { return (New-EditResult $false "The editor wouldn't edit this article. You can still publish it as you wrote it.") }
        return (New-EditResult $false "Gemini sent back an empty answer. Please try again.")
    }
    $split = Split-EditAnswer $sb.ToString()
    if (-not $split.Article.Trim()) { return (New-EditResult $false "Gemini sent back only notes, not the article. Please try again.") }
    if (-not $split.Note) { $split.Note = "The editor didn't leave a note this time. Click See my original to compare." }
    Write-Log "Edited OK with $($Config.Model), $words words."
    return (New-EditResult $true '' $false $false (Repair-EditedText $split.Article $Text) $split.Note)
}

# ---------------------------------------------------------------- email

function Expand-Template([string]$Template, $Config, [string]$Title) {
    if (-not $Config.PublisherName) { $Template = $Template.Replace(' {PublisherName}', '') }
    return $Template.Replace('{PublisherName}', [string]$Config.PublisherName).Replace('{SenderName}', [string]$Config.SenderName).Replace('{Title}', $Title)
}

function Show-EmailWindow([string]$To, [string]$Subject, [string]$Body, [string]$AttachmentName) {
    $form = New-Object System.Windows.Forms.Form
    $form.Text = "$AppName  -  Email to publisher"
    $form.Size = New-Object System.Drawing.Size(1000, 720)
    $form.StartPosition = 'CenterScreen'
    $form.Font = $BigFont

    $y = 15
    foreach ($pair in @(@('To:', $To), @('Attached:', $AttachmentName))) {
        $l = New-Object System.Windows.Forms.Label
        $l.Text = "$($pair[0])  $($pair[1])"
        $l.Location = New-Object System.Drawing.Point(15, $y)
        $l.Size = New-Object System.Drawing.Size(940, 34)
        $form.Controls.Add($l)
        $y += 40
    }
    $ls = New-Object System.Windows.Forms.Label
    $ls.Text = 'Subject:'
    $ls.Location = New-Object System.Drawing.Point(15, ($y + 4))
    $ls.AutoSize = $true
    $form.Controls.Add($ls)
    $subjectBox = New-Object System.Windows.Forms.TextBox
    $subjectBox.Text = $Subject
    $subjectBox.Location = New-Object System.Drawing.Point(120, $y)
    $subjectBox.Size = New-Object System.Drawing.Size(835, 36)
    $subjectBox.Anchor = 'Top, Left, Right'
    $form.Controls.Add($subjectBox)
    $y += 52

    $bodyBox = New-Object System.Windows.Forms.TextBox
    $bodyBox.Multiline = $true
    $bodyBox.ScrollBars = 'Vertical'
    $bodyBox.Text = ConvertTo-WindowsNewlines $Body
    $bodyBox.Font = $TextFont
    $bodyBox.Location = New-Object System.Drawing.Point(15, $y)
    $bodyBox.Size = New-Object System.Drawing.Size(940, (570 - $y))
    $bodyBox.Anchor = 'Top, Bottom, Left, Right'
    $form.Controls.Add($bodyBox)

    $send = New-Object System.Windows.Forms.Button
    $send.Text = 'Send it'
    $send.Size = New-Object System.Drawing.Size(180, 54)
    $send.Font = $ButtonFont
    $send.Location = New-Object System.Drawing.Point(775, 590)
    $send.Anchor = 'Bottom, Right'
    $send.DialogResult = [System.Windows.Forms.DialogResult]::OK
    $form.Controls.Add($send)

    $cancel = New-Object System.Windows.Forms.Button
    $cancel.Text = "Don't send"
    $cancel.Size = New-Object System.Drawing.Size(180, 54)
    $cancel.Font = $ButtonFont
    $cancel.Location = New-Object System.Drawing.Point(580, 590)
    $cancel.Anchor = 'Bottom, Right'
    $cancel.DialogResult = [System.Windows.Forms.DialogResult]::Cancel
    $form.Controls.Add($cancel)
    $form.CancelButton = $cancel

    $choice = $form.ShowDialog()
    $result = [pscustomobject]@{ Send = ($choice -eq [System.Windows.Forms.DialogResult]::OK); Subject = $subjectBox.Text; Body = $bodyBox.Text }
    $form.Dispose()
    return $result
}

function Send-Smtp($Config, [string]$To, [string]$Subject, [string]$Body, [string]$File) {
    $msg = New-Object System.Net.Mail.MailMessage
    $msg.From = New-Object System.Net.Mail.MailAddress($Config.Smtp.From, [string]$Config.SenderName)
    $msg.To.Add($To)
    if ($Config.Smtp.BccMe) { $msg.Bcc.Add($Config.Smtp.From) }
    $msg.Subject = $Subject
    $msg.Body = $Body
    $attachment = New-Object System.Net.Mail.Attachment($File)
    $msg.Attachments.Add($attachment)
    $client = New-Object System.Net.Mail.SmtpClient($Config.Smtp.Host, [int]$Config.Smtp.Port)
    $client.EnableSsl = $true
    $client.Timeout = 120000
    $client.Credentials = New-Object System.Net.NetworkCredential($Config.Smtp.User, (Unprotect-Secret $Config.Smtp.Password))
    try { $client.Send($msg) }
    catch {
        Write-Log "SMTP error: $($_.Exception.Message) $($_.Exception.InnerException.Message)"
        throw "The email didn't go through ($($_.Exception.InnerException.Message)). $(Get-HelpLine $Config)"
    }
    finally { $attachment.Dispose(); $msg.Dispose(); $client.Dispose() }
}

# Emails one article to the publisher as a Word attachment.
# $Interactive = $true when the writer clicked a button (they can look the email over first).
# $Interactive = $false when nobody is watching (not used by the app today).
# Returns Done (false if the writer chose not to send), Message and File. Throws if sending failed.
function Send-Article($Article, $Config, [bool]$Interactive) {
    $text = Get-PublishText $Article
    $title = [string]$Article.Title
    Initialize-DataFolders
    $file = Get-UniquePath $SentDir (Get-SafeFileName $title) '.docx'
    Write-DocxFile $file $text

    $subject = Expand-Template $Config.EmailSubject $Config $title
    $body    = ConvertTo-WindowsNewlines (Expand-Template $Config.EmailBody $Config $title)
    $to      = $Config.PublisherEmail

    switch ($Config.EmailMode) {
        'outlook' {
            $outlook = New-Object -ComObject Outlook.Application
            $mail = $outlook.CreateItem(0)
            $mail.To = $to
            $mail.Subject = $subject
            $mail.Body = $body
            [void]$mail.Attachments.Add($file)
            if ($Interactive) {
                $mail.Display($false)
                return [pscustomobject]@{ Done = $true; File = $file; Message = 'Your email is open in Outlook with the article attached. Look it over and press Send.' }
            }
            $ns = $outlook.GetNamespace('MAPI')
            $outbox = $ns.GetDefaultFolder(4)
            $before = $outbox.Items.Count
            $mail.Send()
            # Give Outlook up to two minutes to push it out of the Outbox.
            try { $ns.SendAndReceive($false) } catch { }
            $clock = [Diagnostics.Stopwatch]::StartNew()
            while ($outbox.Items.Count -gt $before -and $clock.Elapsed.TotalSeconds -lt 120) { Start-Sleep -Seconds 3 }
            $note = "Sent through Outlook to $to."
            if ($outbox.Items.Count -gt $before) { $note = "Handed to Outlook for $to. It was still in Outlook's Outbox, so it goes out the next time Outlook is open and online." }
            Write-Log "Scheduled send via Outlook: $title. $note"
            return [pscustomobject]@{ Done = $true; File = $file; Message = $note }
        }
        'smtp' {
            if ($Interactive -and $Config.ReviewEmail -eq $true) {
                $draft = Show-EmailWindow $to $subject $body ([IO.Path]::GetFileName($file))
                if (-not $draft.Send) {
                    Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue
                    return [pscustomobject]@{ Done = $false; File = ''; Message = 'The email was not sent.' }
                }
                $subject = $draft.Subject
                $body = $draft.Body
            }
            Send-Smtp $Config $to $subject $body $file
            Write-Log "Emailed $title to $to"
            return [pscustomobject]@{ Done = $true; File = $file; Message = "Sent to $to." }
        }
        default {
            if (-not $Interactive) { throw 'This laptop is set up so the writer sends the email themselves, so it cannot send on its own.' }
            # Any mail program: open a new email, then show the file so the writer can drag it in.
            $mailto = 'mailto:' + $to + '?subject=' + [uri]::EscapeDataString($subject) + '&body=' + [uri]::EscapeDataString($body)
            Start-Process $mailto
            Start-Process explorer.exe "/select,`"$file`""
            return [pscustomobject]@{ Done = $true; File = $file; Message = "A new email to your publisher is open. Drag the highlighted file '$([IO.Path]::GetFileName($file))' into the email, then press Send." }
        }
    }
}

# ---------------------------------------------------------------- publishing
#
# The Publish button calls Publish-Article. Today "publishing" means emailing the article to
# the publisher as a Word file. A fuller publishing process can replace this one function later
# (for example a publisher's website or a review step) without touching the rest of the app:
# set PublishMethod in config.json and add a branch here.
# Returns Done, Message and File. Throws if publishing failed.
function Publish-Article($Article, $Config) {
    $method = 'email'
    if ($Config.PublishMethod) { $method = [string]$Config.PublishMethod }
    switch ($method) {
        'email' { return (Send-Article $Article $Config $true) }
        default { throw "Publishing method '$method' isn't set up yet." }
    }
}

# Starts Background.ps1 with no window: it edits waiting articles and checks for updates.
function Start-Background([switch]$EditsOnly) {
    $extra = @()
    if ($EditsOnly) { $extra = @('-EditsOnly') }
    if (Test-Path -LiteralPath $LauncherPath) {
        Start-Process -FilePath $LauncherPath -ArgumentList (@('--background') + $extra)
    } else {
        $ps = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
        Start-Process -FilePath $ps -WindowStyle Hidden -ArgumentList (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-WindowStyle', 'Hidden', '-File', "`"$(Join-Path $AppDir 'Background.ps1')`"") + $extra)
    }
}
