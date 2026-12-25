# Article Editor

A simple Windows writing app. The writer writes each article in it, with or without the internet. When they're ready, they hand it to Google's Gemini, which acts as their editor: it returns a clean version edited for a small town Southern newspaper, in their own voice, plus a short note on what it changed. They checks the edit side by side with their own and approves it (or approves their own version as is). The article then goes to their publisher as a Word attachment, either right away or at a day and time they pick.

Editing uses the **free tier of Google's Gemini API**. No card or billing. On the free tier, Google may use what is sent (their articles) to improve its products.

Runs on Windows PowerShell 5.1, which ships with Windows 10 and 11. Nothing else to install.

## Files

| File | What it is |
| --- | --- |
| `Install Article Editor.cmd` | Double-click to install, update or change settings |
| `Install-ArticleEditor.ps1` | The installer the .cmd runs |
| `ChatGPTEditor.ps1` | The writing app |
| `Send-Scheduled.ps1` | Sends scheduled articles in the background |
| `Common.ps1` | Shared code used by both |
| `installer/ArticleEditorSetup.nsi` | The NSIS script that builds the Windows setup program |
| `instructions.txt` | The editing request sent to Gemini with each article (editor for a small town Southern paper, keep their voice, add a note on changes). Plain text, safe to tweak. `{Title}` is filled in. Keep the `===== NOTES FOR JEFF =====` line, which is how the app separates the note from the article |

## Before you install

1. **A free Gemini API key.** Go to https://aistudio.google.com/apikey, sign in with a Google account (the writer's or yours), click **Create API key**, accept the terms if asked, and copy the key. No billing is needed for the free tier.
2. **Publisher's email address** and the contact's first name.
3. **How the writer sends email.** The installer offers three ways:
   - **Outlook (classic):** "Send now" opens a ready email in Outlook for them to press Send. Scheduled articles go through Outlook by themselves. Only works with classic Outlook, not the new Outlook app.
   - **Straight from their account (SMTP):** best for scheduling. Needs their outgoing server settings. Gmail and Google Workspace need an app password (Google Account > Security > App passwords, which requires 2-Step Verification).
   - **Any mail program:** opens a new email with To and Subject filled in and highlights the file so they drag it in. With this one, a scheduled article pops up at its time and the writer presses Send themselves.

## Install

**Easiest: the setup program.** Copy `ArticleEditorSetup.exe` to the writer's laptop, sign in to Windows as them, and double-click it. No admin rights needed; it installs for that Windows user only.

1. The first page explains what it does. The second page has a link that opens Google AI Studio to get the free Gemini key.
2. Click **Install**. A blue setup window opens and asks for the key, the writer's name, the publisher's email and how email is sent. When it says "All set", press Enter.
3. **Article Editor** appears on the desktop, in the Start menu and under right-click > Send to. To pin it: open Start, right-click Article Editor, choose Pin to taskbar.
4. To remove it: Settings > Apps > Installed apps > Article Editor > Uninstall. Articles stay in Documents.

The setup program isn't code-signed, so Windows may warn about it:

- **"Windows protected your PC" (SmartScreen):** click **More info**, then **Run anyway**. This shows when the file was downloaded from the internet.
- **"Smart App Control blocked an app":** there is no Run anyway button. Use the folder install below instead.
- Some antivirus programs flag unsigned setup programs. If that happens, use the folder install below.

**Or from the folder.** Copy this folder to the writer's laptop, double-click `Install Article Editor.cmd` and answer the same questions. Remove it with `"Install Article Editor.cmd" -Uninstall` from a Command Prompt in this folder.

Run setup again any time to change settings or the key. Press Enter to keep a value. Close the app first.

To rebuild the setup program (on Linux or Windows with NSIS 3 installed): `makensis installer/ArticleEditorSetup.nsi`. It writes `dist/ArticleEditorSetup.exe`.

## How the writer uses it

1. Open **Article Editor**. Their articles are listed on the left. Click **New article**, type a title and write. It saves by itself and checks spelling as they types, even offline.
2. When it's ready, click **Edit with Gemini**. Gemini edits that one article; it usually takes under a minute.
   - Offline: the article is marked "Waiting for internet". When the laptop is back online the app asks before anything goes to Gemini. With one article waiting it asks about that one. With several it offers **Edit all**, **Just one for now** or **Not now**. The **Edit all waiting** button on the left does the same any time.
   - Edit all sends the waiting articles one after another, a few seconds apart so Google's free limits aren't hit. If Google asks it to slow down it waits a minute and tries once more; if a limit still stops it, the rest simply stay waiting. Nothing is lost. Then it offers to show each edit, with its note, so they approve them one by one.
   - Or click **Approve as is** to skip editing.
3. A window shows **What Gemini changed** (Gemini's note to them) at the top, **What you wrote** on the left and **Gemini's edit** on the right. The note is never part of the article. They can fix anything on the right, then click **Approve this edit**. If the edit is much shorter than their version, the app warns that part may be missing. **Decide later** keeps the edit for **Check the edited version**.
4. Pick **Publish now** or **Schedule for later**. Each approved article has its own **Publish now (send to publisher)** and **Schedule to publish later** buttons, so articles go one by one, when they choose. The status on the left shows when each will go, and later when it went.

They can also drag a Word file onto the desktop icon (or **Add a Word file**) to bring it in as a new article. Approved articles are locked; **Make changes** reopens one.

## Free tier limits

Google limits how many requests a free key can make per minute and per day. The exact numbers are shown in AI Studio (https://aistudio.google.com/rate-limit). When a limit is hit, nothing is lost and the app says so in plain words:

- **Per minute:** "wait a minute or two, then try again."
- **Per day:** "try again tomorrow, or approve it as you wrote it." Daily limits reset at midnight Pacific time.

For one person editing a few articles a day this shouldn't come up. **Edit all waiting** spaces its requests 8 seconds apart (`$BulkGapSeconds` in ChatGPTEditor.ps1).

## Scheduled sending and missed times

- A Windows scheduled task checks when the writer signs in and every 15 minutes while the laptop is on. The app also checks every minute while it's open.
- The laptop must be on and online at the set time. If it's asleep, off or offline, the article goes at the next check after it's back, up to 24 hours late.
- More than 24 hours late, it is not sent. It's marked "Missed its time", and the app opens and asks: **Publish now**, **Schedule a new time** or **Decide later**. Change the 24 with `LateLimitHours` in config.json.
- If sending fails (for example a mail server error), it retries at each check. After 5 failures it's marked "Didn't send" and the app tells them why.
- If the laptop shuts down in the middle of a send, the app doesn't resend on its own (it might have gone). It asks the writer to check their sent mail first.
- Every sent article is also saved as a Word file in Documents > Article Editor > Sent copies.

## Where things are

- Articles: `Documents\Article Editor\Articles` (one file each; backed up if OneDrive covers Documents). Deleted ones go to `Documents\Article Editor\Deleted`.
- Program and settings: `%LOCALAPPDATA%\ChatGPTEditor\config.json`
  - `Model`: defaults to `gemini-3.5-flash-lite`, a free-tier model. Change it here or with `-Model` on the installer.
  - `LateLimitHours`: how late a scheduled article can go before the app asks first (default 24).
  - `EmailSubject`, `EmailBody`: templates. `{Title}`, `{PublisherName}` and `{SenderName}` are filled in.
  - The Gemini key and any email password are encrypted with Windows DPAPI, so they only work for the writer's Windows account on that laptop.
- Errors are logged to `%LOCALAPPDATA%\ChatGPTEditor\log.txt`.

## Limits

- The Word file sent is plain text in a clean layout (Times New Roman 12, 1.5 line spacing). Bold, italics, footnotes and pictures from an imported Word file are not kept.
- Imports `.docx` and `.txt`. Old `.doc` files need Save As `.docx` first.
- Very long articles can be cut off. Splitting in two is safest.
- If the laptop's clock or time zone is wrong, scheduled times will be too.
- Google retires models over time. If editing says the model isn't available, run the installer with a newer free model id from https://ai.google.dev/gemini-api/docs/models.

## Remove

If it was installed with the setup program: Settings > Apps > Installed apps > Article Editor > Uninstall. If it was installed from the folder: `"Install Article Editor.cmd" -Uninstall` from a Command Prompt in this folder. Either way this removes the program, shortcuts and scheduled task. Articles stay in Documents.
