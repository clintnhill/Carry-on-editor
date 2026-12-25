<#
  Installs Carry-on Editor for the current Windows user.
  Run it by double-clicking "Install Carry-on Editor.cmd" (same folder), signed in as the writer.
  Safe to run again later to change settings: press Enter to keep each current value.

  What it does:
    - Copies the program to %LOCALAPPDATA%\CarryOnEditor
    - Asks for a free Gemini API key (from Google AI Studio), the publisher's email and how
      email should be sent
    - Stores the key (and any email password) encrypted for this Windows user only
    - Builds a small CarryOnEditor.exe starter so no black PowerShell windows flash up
    - Adds a background task (at sign-in and every 15 minutes) that sends waiting articles to
      the editor and checks GitHub for updates
    - Puts "Carry-on Editor" on the desktop, in the Start menu and in the right-click "Send to" menu
  the writer's articles are kept in Documents\Carry-on Editor. Removing the program leaves them there.

  To remove it:  Install Carry-on Editor.cmd -Uninstall
#>
param(
    [switch]$Uninstall,
    [switch]$PauseAtEnd,
    [string]$Model = 'gemini-3.5-flash-lite',
    [string]$DefaultUpdateRepo = 'clintnhill/Carry-on-editor',
    [switch]$ResetInstructions
)

$ErrorActionPreference = 'Stop'
trap {
    Write-Host ''
    Write-Host "Setup stopped: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host 'Nothing of the writer''s was changed. Fix the problem and run setup again.' -ForegroundColor Red
    if ($PauseAtEnd) { [void](Read-Host 'Press Enter to close this window') }
    exit 1
}
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$AppDir       = Join-Path $env:LOCALAPPDATA 'CarryOnEditor'
$OldAppDir    = Join-Path $env:LOCALAPPDATA 'ChatGPTEditor'   # before the rename to Carry-on Editor
$ConfigPath   = Join-Path $AppDir 'config.json'
$SourceDir    = Split-Path -Parent $MyInvocation.MyCommand.Path
$ShortcutName = 'Carry-on Editor.lnk'
$OldShortcuts = @('Desktop', 'SendTo', 'Programs') | ForEach-Object { $f = [Environment]::GetFolderPath($_); (Join-Path $f 'ChatGPT Editor.lnk'); (Join-Path $f 'Article Editor.lnk') }
$OldDataDirs  = @('Article Editor', 'ChatGPT Editor') | ForEach-Object { Join-Path ([Environment]::GetFolderPath('MyDocuments')) $_ }
$DesktopLink  = Join-Path ([Environment]::GetFolderPath('Desktop')) $ShortcutName
$SendToLink   = Join-Path ([Environment]::GetFolderPath('SendTo')) $ShortcutName
$StartLink    = Join-Path ([Environment]::GetFolderPath('Programs')) $ShortcutName
$LauncherPath = Join-Path $AppDir 'CarryOnEditor.exe'
$TaskName     = 'Carry-on Editor - background'
$OldTaskNames = @('Article Editor - background', 'Article Editor - send scheduled articles', 'ChatGPT Editor - send scheduled articles')
$AppUserModelId = 'CarryOnEditor.Writer'
$DataDir      = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Carry-on Editor'
$ProgramFiles = @('Common.ps1', 'ChatGPTEditor.ps1', 'Background.ps1')

function Write-Step([string]$Text) { Write-Host ''; Write-Host "== $Text" -ForegroundColor Cyan }

function Ask([string]$Prompt, [string]$Default) {
    $suffix = ''
    if ($Default) { $suffix = " [$Default]" }
    $answer = Read-Host "$Prompt$suffix"
    if ([string]::IsNullOrWhiteSpace($answer)) { return $Default }
    return $answer.Trim()
}

function Ask-Secret([string]$Prompt, [bool]$HaveExisting) {
    if ($HaveExisting) { $Prompt = "$Prompt (press Enter to keep the current one)" }
    $secure = Read-Host $Prompt -AsSecureString
    if ($secure.Length -eq 0) { return $null }
    return $secure
}

function Get-Plain([Security.SecureString]$Secure) {
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

function Unprotect-Secret([string]$Cipher) { return Get-Plain (ConvertTo-SecureString $Cipher) }

function Test-ClassicOutlook {
    foreach ($key in @('Registry::HKEY_CLASSES_ROOT\Outlook.Application\CLSID', 'Registry::HKEY_CURRENT_USER\Software\Classes\Outlook.Application\CLSID')) {
        if (Test-Path $key) { return $true }
    }
    return $false
}

# ------------------------------------------------------------ uninstall

if ($Uninstall) {
    foreach ($t in @($TaskName) + $OldTaskNames) { try { Unregister-ScheduledTask -TaskName $t -Confirm:$false -ErrorAction Stop; Write-Host 'Removed the background task.' } catch { } }
    foreach ($p in @($DesktopLink, $SendToLink, $StartLink) + $OldShortcuts) { if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force } }
    if (Test-Path -LiteralPath $AppDir) { Remove-Item -LiteralPath $AppDir -Recurse -Force }
    if (Test-Path -LiteralPath $OldAppDir) { Remove-Item -LiteralPath $OldAppDir -Recurse -Force -ErrorAction SilentlyContinue }
    Write-Host 'Carry-on Editor has been removed.' -ForegroundColor Green
    Write-Host "the writer's articles are still in $DataDir. Delete that folder yourself only if they don't need them." -ForegroundColor Green
    if ($PauseAtEnd) { [void](Read-Host 'Press Enter to close this window') }
    return
}

Write-Host 'Carry-on Editor setup' -ForegroundColor Green
Write-Host 'Press Enter to accept the value shown in [brackets].'

# ------------------------------------------------------------ copy files

Write-Step 'Copying the program'
New-Item -ItemType Directory -Path $AppDir -Force | Out-Null
if (Get-Process -Name 'powershell' -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -match '(Article|Carry.on) Editor' }) {
    Write-Host 'Carry-on Editor is open. Close it first (their writing is already saved), then run setup again.' -ForegroundColor Yellow
    if ($PauseAtEnd) { [void](Read-Host 'Press Enter to close this window') }
    exit 2
}
# Moving from before the rename: bring settings, the voice guide and state over from the old folder.
$movedFromOld = $false
if ((Test-Path -LiteralPath $OldAppDir) -and ($OldAppDir -ne $AppDir)) {
    foreach ($n in @('config.json', 'state.json', 'voice.txt', 'instructions.txt', 'log.txt')) {
        $from = Join-Path $OldAppDir $n; $to = Join-Path $AppDir $n
        if ((Test-Path -LiteralPath $from) -and -not (Test-Path -LiteralPath $to)) { Copy-Item -LiteralPath $from -Destination $to }
    }
    $movedFromOld = $true
    Write-Host 'Brought the settings over from the old Article Editor folder.'
}
foreach ($f in $ProgramFiles) { Copy-Item -LiteralPath (Join-Path $SourceDir $f) -Destination $AppDir -Force }
Remove-Item -LiteralPath (Join-Path $AppDir 'Send-Scheduled.ps1') -Force -ErrorAction SilentlyContinue
foreach ($t in $OldTaskNames) { try { Unregister-ScheduledTask -TaskName $t -Confirm:$false -ErrorAction Stop } catch { } }
if (Test-Path -LiteralPath (Join-Path $SourceDir 'version.json')) { Copy-Item -LiteralPath (Join-Path $SourceDir 'version.json') -Destination $AppDir -Force }
# The writer's voice and style guide, if one came with this copy. It is never in the public code.
if (Test-Path -LiteralPath (Join-Path $SourceDir 'voice.txt')) {
    Copy-Item -LiteralPath (Join-Path $SourceDir 'voice.txt') -Destination $AppDir -Force
    Write-Host 'Added the writer''s voice and style guide.'
}
# Earlier test versions kept articles under the old name. Move them over.
foreach ($old in $OldDataDirs) {
  if ((Test-Path -LiteralPath $old) -and -not (Test-Path -LiteralPath $DataDir)) {
    Move-Item -LiteralPath $old -Destination $DataDir
    Write-Host "Moved existing articles to $DataDir"
  }
}
foreach ($p in $OldShortcuts) { if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force } }
New-Item -ItemType Directory -Path (Join-Path $DataDir 'Articles') -Force | Out-Null
$instructionsTarget = Join-Path $AppDir 'instructions.txt'
$oldStyle = $false
if (Test-Path -LiteralPath $instructionsTarget) { $oldStyle = (Get-Content -LiteralPath $instructionsTarget -Raw -Encoding UTF8) -match 'edited_text|ARTICLE STARTS|NOTES FOR J[E]FF' }
if ($ResetInstructions -or $oldStyle -or -not (Test-Path -LiteralPath $instructionsTarget)) {
    Copy-Item -LiteralPath (Join-Path $SourceDir 'instructions.txt') -Destination $instructionsTarget -Force
} else {
    Write-Host 'Kept the existing instructions.txt (run with -ResetInstructions to replace it).'
}
Get-ChildItem -LiteralPath $AppDir -File | Unblock-File -ErrorAction SilentlyContinue

$old = $null
if (Test-Path -LiteralPath $ConfigPath) {
    try { $old = Get-Content -LiteralPath $ConfigPath -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $old = $null }
}

# ------------------------------------------------------------ Gemini key

Write-Step 'Free Gemini API key'
Write-Host 'Carry-on Editor uses Google Gemini on its free tier to edit the writer''s articles. No card or billing needed.'
Write-Host 'To get a key:'
Write-Host '  1. Go to https://aistudio.google.com/apikey and sign in with a Google account.'
Write-Host '  2. Click "Create API key" (accept the terms if asked), then copy the key.'
Write-Host '  3. Paste it below. Nothing shows as you paste; that''s normal.'
Write-Host 'Note: on the free tier, Google may use what is sent to improve its products.' -ForegroundColor Yellow
$haveKey = [bool]($old -and $old.GeminiKey)
$modelToUse = $Model
if ($old -and $old.Model -and $old.Model -like 'gemini*' -and -not $PSBoundParameters.ContainsKey('Model')) { $modelToUse = $old.Model }

$plainKey = $null
$verified = $false
while (-not $verified) {
    if (-not $plainKey) {
        $secure = Ask-Secret 'Paste the Gemini API key' $haveKey
        if ($secure) { $plainKey = (Get-Plain $secure).Trim() }
        elseif ($haveKey) { $plainKey = Unprotect-Secret $old.GeminiKey }
        else { Write-Host 'A key is required.' -ForegroundColor Yellow; continue }
    }

    Write-Host 'Checking the key with Google...'
    try {
        Invoke-RestMethod -Uri "https://generativelanguage.googleapis.com/v1beta/models/$modelToUse" -Headers @{ 'x-goog-api-key' = $plainKey } -TimeoutSec 60 | Out-Null
        Write-Host "OK: the key works and '$modelToUse' is available." -ForegroundColor Green
        $verified = $true
    } catch {
        $status = 0
        try { $status = [int]$_.Exception.Response.StatusCode } catch { }
        $detail = [string]$_.ErrorDetails.Message
        if ($status -eq 404) {
            Write-Host "The key works, but Google doesn't offer the model '$modelToUse'." -ForegroundColor Yellow
            $modelToUse = Ask 'Type a different model id (see ai.google.dev/gemini-api/docs/models)' $modelToUse
        } elseif ($status -in @(400, 401, 403)) {
            Write-Host "Google didn't accept that key. $detail" -ForegroundColor Yellow
            Write-Host 'Paste it again, or make a new one at https://aistudio.google.com/apikey.' -ForegroundColor Yellow
            $plainKey = $null; $haveKey = $false
        } elseif ($status -eq 429) {
            Write-Host 'The key works (Google says it is busy right now, which is fine).' -ForegroundColor Green
            $verified = $true
        } else {
            Write-Host "Couldn't check with Google right now ($($_.Exception.Message)). Saving the key anyway." -ForegroundColor Yellow
            $verified = $true
        }
    }
}
$keyCipher = ConvertFrom-SecureString (ConvertTo-SecureString $plainKey -AsPlainText -Force)
$plainKey = $null

# ------------------------------------------------------------ people

Write-Step 'Who the emails are from and to'
$senderName     = Ask "The writer's first name, as they sign emails" $(if ($old) { $old.SenderName } else { '' })
$publisherEmail = ''
while ($publisherEmail -notmatch '^[^@\s]+@[^@\s]+\.[^@\s]+$') {
    $publisherEmail = Ask "Publisher's email address" $(if ($old) { $old.PublisherEmail } else { '' })
}
$publisherName  = Ask "Publisher contact's first name (for 'Hi ...')" $(if ($old) { $old.PublisherName } else { '' })
$helpContact    = Ask 'Who the writer should call if something goes wrong (a name, or leave blank)' $(if ($old -and $old.HelpContact) { $old.HelpContact } else { '' })

# ------------------------------------------------------------ email method

Write-Step 'How the email gets sent'
$hasOutlook = Test-ClassicOutlook
Write-Host 'Publish sends the article right away with 1 or 2. With 3, the email opens and the writer presses Send.'
Write-Host '  1) Outlook (classic). Publish opens a ready email in Outlook; the writer presses Send.'
if (-not $hasOutlook) { Write-Host '     (Classic Outlook was not found on this laptop.)' -ForegroundColor DarkGray }
Write-Host '  2) Send straight from their email account (simplest: Publish sends it in one click).'
Write-Host '     Needs their outgoing mail (SMTP) settings. Gmail and Google Workspace need an app password.'
Write-Host '  3) Open their usual email program with the To and Subject filled in. They drags the file in and presses Send.'
$defaultMode = '3'
if ($old -and $old.EmailMode -eq 'outlook') { $defaultMode = '1' }
elseif ($old -and $old.EmailMode -eq 'smtp') { $defaultMode = '2' }
elseif ($old -and $old.EmailMode -eq 'manual') { $defaultMode = '3' }
elseif ($hasOutlook) { $defaultMode = '1' }
$modeChoice = ''
while ($modeChoice -notin @('1', '2', '3')) { $modeChoice = Ask 'Pick 1, 2 or 3' $defaultMode }
$emailMode = @{ '1' = 'outlook'; '2' = 'smtp'; '3' = 'manual' }[$modeChoice]

$smtp = $null
if ($emailMode -eq 'smtp') {
    $oldSmtp = $null
    if ($old -and $old.Smtp) { $oldSmtp = $old.Smtp }
    $from = Ask "The writer's email address" $(if ($oldSmtp) { $oldSmtp.From } else { '' })
    Write-Host 'Common servers: Gmail or Google Workspace = smtp.gmail.com, Microsoft 365 = smtp.office365.com'
    $hostName = Ask 'Outgoing mail server' $(if ($oldSmtp) { $oldSmtp.Host } else { 'smtp.gmail.com' })
    $port     = Ask 'Port' $(if ($oldSmtp) { [string]$oldSmtp.Port } else { '587' })
    $user     = Ask 'Sign-in name for that server' $(if ($oldSmtp) { $oldSmtp.User } else { $from })
    $pwSecure = Ask-Secret 'Email password or app password' ([bool]($oldSmtp -and $oldSmtp.Password))
    if ($pwSecure) { $pwCipher = ConvertFrom-SecureString $pwSecure } else { $pwCipher = $oldSmtp.Password }
    $bcc = (Ask 'Send the writer a hidden copy of each email for their records? (y/n)' 'y') -match '^[yY]'
    $smtp = [ordered]@{ From = $from; Host = $hostName; Port = [int]$port; User = $user; Password = $pwCipher; BccMe = $bcc }

    if ((Ask 'Send a test email to the writer now? (y/n)' 'y') -match '^[yY]') {
        try {
            $client = New-Object System.Net.Mail.SmtpClient($hostName, [int]$port)
            $client.EnableSsl = $true
            $client.Credentials = New-Object System.Net.NetworkCredential($user, (Unprotect-Secret $pwCipher))
            $client.Send($from, $from, 'Carry-on Editor test', 'If you can read this, Carry-on Editor can send email from this laptop.')
            $client.Dispose()
            Write-Host "Test email sent to $from." -ForegroundColor Green
        } catch {
            Write-Host "The test email failed: $($_.Exception.Message) $($_.Exception.InnerException.Message)" -ForegroundColor Yellow
            Write-Host 'Setup will finish anyway. Run it again to fix the email settings.' -ForegroundColor Yellow
        }
    }
}

# ------------------------------------------------------------ updates

Write-Step 'Automatic updates'
Write-Host 'Carry-on Editor checks its GitHub repository every few hours and updates itself when there is a new version.'
Write-Host 'If the repository is private, it needs a read-only GitHub token (a fine-grained token with Contents: Read-only on that one repository).'
$updateRepo = Ask 'GitHub repository to update from (owner/name, or "none" to turn updates off)' $(if ($old -and $old.UpdateRepo) { $old.UpdateRepo } else { $DefaultUpdateRepo })
if ($updateRepo -eq 'none') { $updateRepo = '' }
$updateTokenCipher = $(if ($old -and $old.UpdateToken) { $old.UpdateToken } else { '' })
if ($updateRepo) {
    $tok = Ask-Secret 'GitHub token for a private repository (press Enter to skip if the repository is public)' ([bool]$updateTokenCipher)
    if ($tok) { $updateTokenCipher = ConvertFrom-SecureString $tok }
    try {
        $h = @{ 'User-Agent' = 'CarryOnEditor-Setup'; 'Accept' = 'application/vnd.github.raw' }
        if ($updateTokenCipher) { $h['Authorization'] = 'Bearer ' + (Unprotect-Secret $updateTokenCipher) }
        Invoke-WebRequest -Uri "https://api.github.com/repos/$updateRepo/contents/version.json?ref=main" -Headers $h -UseBasicParsing -TimeoutSec 30 | Out-Null
        Write-Host 'OK: updates can be read from that repository.' -ForegroundColor Green
    } catch {
        Write-Host "Couldn't read updates from $updateRepo right now ($($_.Exception.Message)). If it's private, check the token. Setup will finish anyway." -ForegroundColor Yellow
    }
}

# ------------------------------------------------------------ save settings

$config = [ordered]@{
    Model           = $modelToUse
    GeminiKey       = $keyCipher
    SenderName      = $senderName
    PublisherEmail  = $publisherEmail
    PublisherName   = $publisherName
    HelpContact     = $helpContact
    PublishMethod   = 'email'
    ReviewEmail     = $(if ($old -and $old.ReviewEmail) { $true } else { $false })
    UpdateRepo      = $updateRepo
    UpdateBranch    = 'main'
    UpdateToken     = $updateTokenCipher
    UpdateEveryHours = $(if ($old -and $old.UpdateEveryHours) { $old.UpdateEveryHours } else { 6 })
    EmailMode       = $emailMode
    EmailSubject    = $(if ($old -and $old.EmailSubject) { $old.EmailSubject } else { 'New article: {Title}' })
    EmailBody       = $(if ($old -and $old.EmailBody) { $old.EmailBody } else { "Hi {PublisherName},`n`nAttached is my new article, `"{Title}`".`n`nThanks,`n{SenderName}" })
    Smtp            = $smtp
}
$config | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $ConfigPath -Encoding UTF8

# ------------------------------------------------------------ starter program

Write-Step 'Building the Carry-on Editor starter'
# A tiny Windows program that starts the PowerShell scripts with no console window.
$launcherSource = @'
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

public static class ChatGPTEditorLauncher {
    [STAThread]
    public static int Main(string[] args) {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        string script = "ChatGPTEditor.ps1";
        int first = 0;
        if (args.Length > 0 && args[0] == "--background") { script = "Background.ps1"; first = 1; }
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        StringBuilder sb = new StringBuilder();
        sb.Append("-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File \"").Append(Path.Combine(dir, script)).Append("\"");
        for (int i = first; i < args.Length; i++) {
            string a = args[i].Replace("\"", "").TrimEnd('\\');
            sb.Append(" \"").Append(a).Append("\"");
        }
        ProcessStartInfo psi = new ProcessStartInfo(ps, sb.ToString());
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WorkingDirectory = dir;
        Process.Start(psi);
        return 0;
    }
}
'@
$haveLauncher = $false
try {
    $tmpExe = Join-Path $env:TEMP ('CarryOnEditor_' + [guid]::NewGuid().ToString('N') + '.exe')
    Add-Type -TypeDefinition $launcherSource -Language CSharp -OutputAssembly $tmpExe -OutputType WindowsApplication
    Copy-Item -LiteralPath $tmpExe -Destination $LauncherPath -Force
    Remove-Item -LiteralPath $tmpExe -Force -ErrorAction SilentlyContinue
    $haveLauncher = $true
    Write-Host 'OK.' -ForegroundColor Green
} catch {
    Write-Host "Couldn't build the starter ($($_.Exception.Message)). Using PowerShell directly; a dark window may flash briefly." -ForegroundColor Yellow
    if (Test-Path -LiteralPath $LauncherPath) { $haveLauncher = $true }
}

$psExe = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
if ($haveLauncher) {
    $appTarget = $LauncherPath; $appArgs = ''
    $sendTarget = $LauncherPath; $sendArgs = '--background'
} else {
    $appTarget = $psExe; $appArgs = "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File `"$(Join-Path $AppDir 'ChatGPTEditor.ps1')`""
    $sendTarget = $psExe; $sendArgs = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$(Join-Path $AppDir 'Background.ps1')`""
}

# ------------------------------------------------------------ shortcuts

Write-Step 'Adding Carry-on Editor to the desktop, the Start menu and the Send to menu'
# Tags each shortcut with the app's id, so the window groups with a pinned taskbar icon.
$appIdSource = @'
using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public static class CgeShortcutAppId {
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct PropertyKey { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Explicit)]
    public struct PropVariant {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr p;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PropertyKey pkey);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant pv);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    public class CShellLink { }

    public static void Set(string lnkPath, string appId) {
        object link = new CShellLink();
        try {
            IPersistFile file = (IPersistFile)link;
            file.Load(lnkPath, 2);
            IPropertyStore store = (IPropertyStore)link;
            PropertyKey key = new PropertyKey();
            key.fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
            key.pid = 5;
            PropVariant pv = new PropVariant();
            pv.vt = 31;
            pv.p = Marshal.StringToCoTaskMemUni(appId);
            try {
                int hr = store.SetValue(ref key, ref pv);
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);
                hr = store.Commit();
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);
                file.Save(lnkPath, true);
            } finally {
                Marshal.FreeCoTaskMem(pv.p);
            }
        } finally {
            Marshal.ReleaseComObject(link);
        }
    }
}
'@
$canTag = $false
try { if (-not ('CgeShortcutAppId' -as [type])) { Add-Type -TypeDefinition $appIdSource -Language CSharp }; $canTag = $true } catch { }

$shell = New-Object -ComObject WScript.Shell
foreach ($path in @($DesktopLink, $StartLink, $SendToLink)) {
    $lnk = $shell.CreateShortcut($path)
    $lnk.TargetPath = $appTarget
    $lnk.Arguments = $appArgs
    $lnk.WorkingDirectory = $AppDir
    $lnk.IconLocation = (Join-Path $env:WINDIR 'System32\shell32.dll') + ',1'
    $lnk.Description = 'Write articles, send them to the editor and publish them'
    $lnk.Save()
    if ($canTag) { try { [CgeShortcutAppId]::Set($path, $AppUserModelId) } catch { } }
}

# ------------------------------------------------------------ background task

Write-Step 'Setting up the background editor and updates'
try {
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $action = New-ScheduledTaskAction -Execute $sendTarget -Argument $sendArgs -WorkingDirectory $AppDir
    $atLogon = New-ScheduledTaskTrigger -AtLogOn -User $me
    $every15 = New-ScheduledTaskTrigger -Once -At (Get-Date).Date -RepetitionInterval (New-TimeSpan -Minutes 15) -RepetitionDuration (New-TimeSpan -Days 3650)
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 30)
    $principal = New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger @($atLogon, $every15) -Settings $settings -Principal $principal -Description 'Carry-on Editor: sends waiting articles to the editor and checks for updates.' -Force | Out-Null
    Write-Host 'OK: runs when the writer signs in and every 15 minutes while the laptop is on.' -ForegroundColor Green
} catch {
    Write-Host "Couldn't set up the background task ($($_.Exception.Message))." -ForegroundColor Yellow
    Write-Host 'Edits still happen while the Carry-on Editor window is open. Updates need the task.' -ForegroundColor Yellow
}

Write-Host ''
Write-Host 'All set.' -ForegroundColor Green
if ($movedFromOld) {
    try { Remove-Item -LiteralPath $OldAppDir -Recurse -Force -ErrorAction Stop } catch { Write-Host "Couldn't remove the old folder $OldAppDir. It's safe to delete it yourself." -ForegroundColor Yellow }
}
Write-Host 'Open "Carry-on Editor" from the desktop or the Start menu.'
Write-Host 'To pin it: open Start, right-click Carry-on Editor, choose Pin to taskbar.'
Write-Host "the writer's articles are kept in $DataDir"
Write-Host "Settings: $ConfigPath"
Write-Host "Editing rules (plain text, safe to change): $instructionsTarget"
if ($PauseAtEnd) { Write-Host ''; [void](Read-Host 'Press Enter to close this window') }
