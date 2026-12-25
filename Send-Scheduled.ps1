<#
  Send-Scheduled.ps1: the background sender for Article Editor.
  Windows Task Scheduler runs it when the writer signs in and every 15 minutes after that,
  and the writing app also starts it when something is due. It shows no window.

  For each article set to send:
    - Not due yet: leave it.
    - Due, and the laptop is online: email it to the publisher.
    - Due, but offline: leave it and try again on the next run.
    - More than LateLimitHours late (24 by default, in config.json): don't send it.
      Mark it "Missed" and open the app so the writer can send it now or pick a new time.
    - Failed 5 times in a row: mark it "Didn't send" and open the app to tell the writer.
  If the writer sends their own email (no SMTP or Outlook set up), it opens the app at the
  scheduled time so they can send it with one click.
#>

. (Join-Path $PSScriptRoot 'Common.ps1')

$MaxAttempts = 5
$sendLock = Enter-Lock 'ChatGPTEditorSend' 0
if (-not $sendLock) { exit 0 }   # another send is already running

try {
    $config = Get-Config
    if (-not $config) { exit 0 }
    if (-not (Test-Path -LiteralPath $ArticlesDir)) { exit 0 }

    $wakeApp = $false
    $online = $null   # checked once, only if something is due

    foreach ($article in @(Get-Articles)) {
        $id = $article.Id

        # A send that was interrupted (laptop shut mid-send). Don't risk sending twice: ask the writer.
        if ($article.Status -eq 'Sending') {
            $since = Get-Time $article.SendingSince
            if ($null -eq $since -or ([DateTimeOffset]::Now - $since).TotalMinutes -gt 30) {
                Update-Article $id { param($a)
                    if ($a.Status -eq 'Sending') {
                        $a.Status = 'Problem'
                        $a.LastError = "I'm not sure this one went out. Check your sent email before sending it again."
                        $a.Notified = ''
                    }
                } | Out-Null
                $wakeApp = $true
            }
            continue
        }

        $state = Get-DueState $article $config
        if ($state -eq 'TooLate') {
            Update-Article $id { param($a)
                if ($a.Status -eq 'Scheduled') { $a.Status = 'Missed'; $a.Notified = '' }
            } | Out-Null
            Write-Log "Missed: $($article.Title) was due $($article.ScheduledFor)"
            $wakeApp = $true
            continue
        }
        if ($state -ne 'Due') { continue }

        if ($config.EmailMode -ne 'smtp' -and $config.EmailMode -ne 'outlook') {
            # The writer sends these themselves: open the app to remind them, at most once an hour.
            $last = Get-Time $article.RemindedAt
            if ($null -eq $last -or ([DateTimeOffset]::Now - $last).TotalMinutes -ge 60) { $wakeApp = $true }
            continue
        }

        if ($null -eq $online) { $online = Test-MailOnline $config }
        if (-not $online) { Write-Log "Offline, holding: $($article.Title)"; continue }

        $fresh = Update-Article $id { param($a)
            if ($a.Status -eq 'Scheduled') { $a.Status = 'Sending'; $a.SendingSince = Get-NowText }
        }
        if (-not $fresh -or $fresh.Status -ne 'Sending') { continue }

        try {
            $result = Send-Article $fresh $config $false
            $sentFile = $result.File
            $sentNote = $result.Message
            Update-Article $id { param($a)
                $a.Status = 'Sent'; $a.SentAt = Get-NowText; $a.SentFile = $sentFile
                $a.Note = $sentNote; $a.LastError = ''; $a.SendingSince = ''
            } | Out-Null
        } catch {
            $err = $_.Exception.Message
            Write-Log "Scheduled send failed for $($fresh.Title): $err"
            $after = Update-Article $id { param($a)
                $a.Attempts = [int]$a.Attempts + 1
                $a.LastError = $err
                $a.SendingSince = ''
                if ([int]$a.Attempts -ge $MaxAttempts) { $a.Status = 'Problem'; $a.Notified = '' } else { $a.Status = 'Scheduled' }
            }
            if ($after -and $after.Status -eq 'Problem') { $wakeApp = $true }
        }
    }

    if ($wakeApp) { Start-EditorApp }
} catch {
    Write-Log "Sender error: $($_.Exception.Message)"
} finally {
    Exit-Lock $sendLock
}
