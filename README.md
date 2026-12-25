# Carry-on Editor

A simple Windows writing app for a newspaper columnist, in extra large type. Write each article with or without the internet. Two buttons do the rest:

- **Send to editor:** the article goes to Google's Gemini (free tier) as soon as the laptop is online, with no other steps. When it comes back, the article gets a green check in the list, the edited version shows in the writing box, and a note at the top says what the editor changed. The writer's own version is always kept: **See my original**.
- **Publish:** emails the article to the publisher as a Word file. A fuller publishing process can replace this later (`Publish-Article` in `Common.ps1`).

It checks this repository for updates every few hours and updates itself safely.

Editing uses the **free tier of Google's Gemini API**. No card or billing. On the free tier, Google may use what is sent to improve its products.

Runs on Windows PowerShell 5.1, which ships with Windows 10 and 11. Nothing else to install.

## Files

| File | What it is |
| --- | --- |
| `ChatGPTEditor.ps1` | The writing app |
| `Background.ps1` | Runs with no window: sends waiting articles to the editor and installs updates |
| `Common.ps1` | Shared code (articles, Word files, Gemini, email, publishing) |
| `instructions.txt` | The editing request sent to Gemini. `{Title}`, `{Writer}` and `{VoiceGuide}` are filled in. Keep the `===== NOTES FOR THE WRITER =====` line, which is how the app separates the note from the article |
| `version.json` | The version and file list the updater reads (made by `tools/make-version.py`) |
| `Install-CarryOnEditor.ps1`, `Install Carry-on Editor.cmd` | Setup from a folder |
| `installer/` | NSIS script and camo pictures for the Windows setup program |
| `tools/` | `make-version.py` (for updates) and `make-installer-art.py` |

**voice.txt** (not in this repository): an optional voice and style guide for the writer, put next to the program by the setup program. It's filled into `{VoiceGuide}` and is never touched by updates.

## Install

**Setup program:** download `CarryOnEditorSetup.exe` from this repository's Releases page (direct link: https://github.com/clintnhill/Carry-on-editor/releases/latest/download/CarryOnEditorSetup.exe) (GitHub builds it automatically whenever `version.json` gets a new version). To add the writer's voice guide, put `voice.txt` in the same folder as the setup program before running it. To build it yourself instead, `makensis -DVOICE=/path/to/voice.txt installer/CarryOnEditorSetup.nsi` (NSIS 3; leave out `-DVOICE=...` to build without a voice guide). It writes `dist/CarryOnEditorSetup.exe`. Copy that to the laptop, sign in to Windows as the writer and double-click it. No admin rights needed.

1. The first page explains what it does. The second has a link to Google AI Studio to get the free Gemini key.
2. Click **Install**. A setup window asks for the key, the writer's name, the publisher's email, how email is sent and the update settings. When it says "All set", press Enter.
3. **Carry-on Editor** appears on the desktop, in the Start menu and under right-click > Send to.
4. To remove it: Settings > Apps > Installed apps > Carry-on Editor > Uninstall. Articles stay in Documents.

The setup program isn't code-signed, so Windows SmartScreen and some antivirus programs (McAfee, for one) may warn about it or block it the first time. If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**. If Smart App Control blocks it, there's no way past that: use the folder install instead (`Install Carry-on Editor.cmd`).

**Email:** Outlook (classic) opens a ready email for the writer to send. Sending straight from their account (SMTP) sends in one click; Gmail and Google Workspace need an app password. Or any mail program: the email opens and they drag the file in.

## Updates

The background task (at sign-in and every 15 minutes) checks `version.json` in this repository every 6 hours (`UpdateEveryHours` in config.json).

- **Public repository:** nothing else needed. Nothing personal is in it.
- **Private repository:** setup asks for a GitHub token. Use a fine-grained token with **Contents: Read-only** on this one repository only. It's stored encrypted for the writer's Windows account.

To ship an update: change the files, run `python3 tools/make-version.py 2.0.1` (a higher number), commit and push. Laptops update within a few hours, when the app is closed, and GitHub publishes a new setup program on the Releases page.

How it stays safe: it only updates the files listed in `version.json` (program files and `instructions.txt`, never articles, `config.json` or `voice.txt`); every download must match its SHA-256 in the list and every script must parse; the old files are backed up and put back if anything fails. The checksums catch damaged or cut-off downloads. They don't prove who wrote the update, so protect who can push to this repository.

## Free tier limits

Google limits free keys per minute and per day (see https://aistudio.google.com/rate-limit). The background editor sends articles 8 seconds apart. If Google says slow down it waits a few minutes; if the daily allowance is used up it waits until it resets (midnight Pacific). Articles just stay "With the editor" meanwhile. Nothing is lost.

## Where things are

- Articles: `Documents\Carry-on Editor\Articles`. Deleted ones: `Documents\Carry-on Editor\Deleted`. Published Word files: `Documents\Carry-on Editor\Sent copies`.
- Program, settings and log: `%LOCALAPPDATA%\CarryOnEditor` (`config.json`, `log.txt`). The Gemini key, email password and GitHub token are encrypted with Windows DPAPI.
- `Model` in config.json: `gemini-3.5-flash-lite` by default. Google retires models over time; if editing says the model isn't available, set a newer free model from https://ai.google.dev/gemini-api/docs/models.

## Limits

- The Word file sent is plain text in a clean layout. Bold, italics and pictures from an imported Word file are not kept.
- Imports `.docx` and `.txt`.
- Very long articles can be cut off by the editor. Splitting in two is safest.

## Upgrading from Article Editor

Setup moves an earlier Article Editor install over by itself: settings, keys and the voice guide from `%LOCALAPPDATA%\ChatGPTEditor`, articles from `Documents\Article Editor`, and the old shortcuts, background task and uninstall entry are replaced. A copy that updates itself without running setup again keeps working from its old folders.
