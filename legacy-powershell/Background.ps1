<#
  Background.ps1: the part of Carry-on Editor that works with no window.
  Windows Task Scheduler runs it at sign-in and every 15 minutes; the app also starts it
  right after the writer clicks "Send to editor".

  1. Edits: every article marked "With the editor" goes to Gemini, one at a time, a few
     seconds apart for Google's free limits. Offline: nothing happens, it tries next time.
     If Google says slow down or today's free allowance is used up, the rest wait and it
     tries again later. The writer's own version is never changed.
  2. Updates (skipped with -EditsOnly): every few hours it checks the GitHub repo for a newer
     version and installs it safely (see Update-Program below).
#>
param([switch]$EditsOnly)

. (Join-Path $PSScriptRoot 'Common.ps1')

$GapSeconds = 8

function Invoke-QueuedEdits($Config) {
    if (-not $Config.GeminiKey) { return }
    $state = Get-State
    $next = Get-Time ([string]$state.NextEditTry)
    if ($next -and $next -gt [DateTimeOffset]::Now) { return }

    $queued = @(Get-Articles | Where-Object { $_.Status -eq 'Queued' } | Sort-Object -Property QueuedAt)
    if ($queued.Count -eq 0) { return }
    if (-not (Test-GeminiOnline)) { Write-Log 'Offline: edits wait.'; return }

    $first = $true
    foreach ($a in $queued) {
        if (-not $first) { Start-Sleep -Seconds $GapSeconds }
        $first = $false
        $fresh = Get-Article $a.Id
        if (-not $fresh -or $fresh.Status -ne 'Queued') { continue }   # taken back meanwhile
        $sentText = [string]$fresh.Text
        $r = Invoke-Edit $sentText $fresh.Title $Config

        if ($r.Ok) {
            $edited = $r.EditedText; $note = $r.Note
            Update-Article $fresh.Id { param($x)
                # Only if it is still waiting and the writer didn't change it meanwhile.
                if ($x.Status -eq 'Queued' -and $x.Text -eq $sentText) {
                    $x.Status = 'Edited'; $x.EditedText = $edited; $x.EditSummary = $note
                    $x.EditedAt = Get-NowText; $x.LastError = ''
                }
            } | Out-Null
            continue
        }
        if ($r.Offline) { Write-Log 'Went offline during edits.'; break }
        if ($r.Limit -eq 'day') {
            # Daily free limits reset at midnight Pacific time (08:00 UTC, or 07:00 in summer). Try a bit after.
            $utc = [DateTimeOffset]::UtcNow
            $reset = New-Object DateTimeOffset($utc.Year, $utc.Month, $utc.Day, 8, 15, 0, [TimeSpan]::Zero)
            if ($reset -le $utc) { $reset = $reset.AddDays(1) }
            Set-StateValue 'NextEditTry' $reset.ToString('o')
            Write-Log "Daily free limit reached; edits wait until $reset."
            break
        }
        if ($r.Limit -eq 'minute') {
            Set-StateValue 'NextEditTry' ([DateTimeOffset]::Now.AddMinutes(3).ToString('o'))
            Write-Log 'Asked to slow down; edits wait a few minutes.'
            break
        }
        $msg = $r.Message
        Update-Article $fresh.Id { param($x) if ($x.Status -eq 'Queued') { $x.Status = 'Problem'; $x.LastError = $msg } } | Out-Null
    }
}

# ---------------------------------------------------------------- updates
#
# The repo holds version.json: { "version": "2.0.1", "files": [ { "path": "Common.ps1", "sha256": "..." }, ... ] }
# An update happens only when that version is newer than the installed one. Then:
#   1. every listed file is downloaded to a staging folder and its SHA-256 must match the list
#      (so a cut-off or damaged download is never installed), and every .ps1 must parse;
#   2. it waits until the app is closed;
#   3. the current files are copied to a backup folder, the new ones copied in, and checked again;
#   4. on any problem the backup is put back.
# Articles (Documents\Carry-on Editor), config.json, voice.txt and the log are never touched:
# only plain file names from the list, of the kinds below, are ever written.

$UpdatableExtensions = @('.ps1', '.txt', '.json', '.md')
$NeverUpdate = @('config.json', 'state.json', 'voice.txt', 'log.txt')

function Get-RepoFile($Config, [string]$Path, [string]$OutFile) {
    $repo = [string]$Config.UpdateRepo
    $branch = 'main'
    if ($Config.UpdateBranch) { $branch = [string]$Config.UpdateBranch }
    $uri = "https://api.github.com/repos/$repo/contents/$([uri]::EscapeDataString($Path))?ref=$([uri]::EscapeDataString($branch))"
    $headers = @{ 'User-Agent' = 'CarryOnEditor-Updater'; 'Accept' = 'application/vnd.github.raw' }
    if ($Config.UpdateToken) { $headers['Authorization'] = 'Bearer ' + (Unprotect-Secret $Config.UpdateToken) }
    if ($OutFile) { Invoke-WebRequest -Uri $uri -Headers $headers -UseBasicParsing -TimeoutSec 120 -OutFile $OutFile | Out-Null; return }
    $r = Invoke-WebRequest -Uri $uri -Headers $headers -UseBasicParsing -TimeoutSec 60
    return [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray())
}

function Get-InstalledVersion {
    try { if (Test-Path -LiteralPath $VersionPath) { return [version]((Get-Content -LiteralPath $VersionPath -Raw | ConvertFrom-Json).version) } } catch { }
    return [version]$ProgramVersion
}

function Update-Program($Config) {
    if (-not $Config.UpdateRepo) { return }
    $hours = 6
    try { if ($Config.UpdateEveryHours) { $hours = [double]$Config.UpdateEveryHours } } catch { }
    $state = Get-State
    $last = Get-Time ([string]$state.LastUpdateCheck)
    if ($last -and ([DateTimeOffset]::Now - $last).TotalHours -lt $hours) { return }
    if (-not (Test-Reachable 'api.github.com' 443)) { return }
    Set-StateValue 'LastUpdateCheck' (Get-NowText)

    try { $manifest = (Get-RepoFile $Config 'version.json' $null) | ConvertFrom-Json }
    catch { Write-Log "Update check failed: $($_.Exception.Message)"; return }
    $newVersion = [version]$manifest.version
    if ($newVersion -le (Get-InstalledVersion)) { return }
    Write-Log "Update available: $newVersion"

    $files = @($manifest.files)
    foreach ($f in $files) {
        $name = [string]$f.path
        if ($name -notmatch '^[A-Za-z0-9 ._-]+$' -or $name -match '\.\.' -or ([IO.Path]::GetExtension($name).ToLowerInvariant() -notin $UpdatableExtensions) -or ($name -in $NeverUpdate)) {
            Write-Log "Update refused: '$name' isn't a file the updater may change."; return
        }
        if ([string]$f.sha256 -notmatch '^[0-9a-fA-F]{64}$') { Write-Log "Update refused: no checksum for $name."; return }
    }

    $stage = Join-Path $AppDir 'update-new'
    $backup = Join-Path $AppDir 'update-backup'
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    try {
        foreach ($f in $files) {
            $out = Join-Path $stage $f.path
            Get-RepoFile $Config $f.path $out
            $hash = (Get-FileHash -LiteralPath $out -Algorithm SHA256).Hash
            if ($hash -ne ([string]$f.sha256).ToUpperInvariant()) { throw "checksum didn't match for $($f.path)" }
            if ($out -like '*.ps1') {
                $tokens = $null; $errors = $null
                [void][System.Management.Automation.Language.Parser]::ParseFile($out, [ref]$tokens, [ref]$errors)
                if ($errors -and $errors.Count -gt 0) { throw "$($f.path) has a code error: $($errors[0].Message)" }
            }
        }
    } catch {
        Write-Log "Update not installed: $($_.Exception.Message)"
        Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
        return
    }

    # Install only while the app is closed; hold its lock so it can't open mid-update.
    $appLock = Enter-Lock 'ChatGPTEditorApp' 0
    if (-not $appLock) { Write-Log 'Update downloaded; will install when the app is closed.'; Set-StateValue 'LastUpdateCheck' ''; return }
    try {
        Set-Content -LiteralPath $UpdateFlagPath -Value (Get-NowText)
        if (Test-Path -LiteralPath $backup) { Remove-Item -LiteralPath $backup -Recurse -Force }
        New-Item -ItemType Directory -Path $backup -Force | Out-Null
        foreach ($f in $files) {
            $cur = Join-Path $AppDir $f.path
            if (Test-Path -LiteralPath $cur) { Copy-Item -LiteralPath $cur -Destination (Join-Path $backup $f.path) -Force }
        }
        if (Test-Path -LiteralPath $VersionPath) { Copy-Item -LiteralPath $VersionPath -Destination (Join-Path $backup 'version.json.installed') -Force }
        try {
            foreach ($f in $files) {
                $dest = Join-Path $AppDir $f.path
                Copy-Item -LiteralPath (Join-Path $stage $f.path) -Destination $dest -Force
                if ((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne ([string]$f.sha256).ToUpperInvariant()) { throw "copy check failed for $($f.path)" }
            }
            $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $VersionPath -Encoding UTF8
            Write-Log "Updated to $newVersion."
        } catch {
            Write-Log "Update failed, putting the old version back: $($_.Exception.Message)"
            foreach ($f in $files) {
                $b = Join-Path $backup $f.path
                $dest = Join-Path $AppDir $f.path
                if (Test-Path -LiteralPath $b) { Copy-Item -LiteralPath $b -Destination $dest -Force }
                elseif (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Force }
            }
            $bv = Join-Path $backup 'version.json.installed'
            if (Test-Path -LiteralPath $bv) { Copy-Item -LiteralPath $bv -Destination $VersionPath -Force }
        }
    } finally {
        Remove-Item -LiteralPath $UpdateFlagPath -Force -ErrorAction SilentlyContinue
        Exit-Lock $appLock
        Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# ---------------------------------------------------------------- run

$worker = Enter-Lock 'ChatGPTEditorWorker' 0
if (-not $worker) { exit 0 }   # already running
try {
    $config = Get-Config
    if (-not $config) { exit 0 }
    Initialize-DataFolders
    try { Invoke-QueuedEdits $config } catch { Write-Log "Edit run failed: $($_.Exception.Message)" }
    if (-not $EditsOnly) {
        try { Update-Program $config } catch { Write-Log "Update run failed: $($_.Exception.Message)" }
    }
} finally {
    Exit-Lock $worker
}
