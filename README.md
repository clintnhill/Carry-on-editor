# Carry-on Editor

A simple Windows writing app for a newspaper columnist, in extra large type. Write each article with or without the internet. Two buttons do the rest:

- **Polish It:** the article goes to Google's Gemini (free tier) as soon as the laptop is online. When it comes back, the article gets a green check in the list, the edited version shows in the writing box and a note says what the editor changed (the note can be hidden). If any name of a person or place doesn't match what the writer wrote, a red box lists them. Polish It stays available, so the article can go back to the editor for another look any time. The writer's own first version is always kept: **See my original**.
- **Ideas:** the Ideas tab starts a column from a rough story and a publish date. The editor asks about the story one question at a time (a chat), suggests titles and an overall message, can look up a few outside facts with Google Search (each with its source and marked "Check before print"), builds an outline the writer edits and, if asked, writes a rough draft from the writer's own material only, with gaps in [brackets]. **Turn into an article** moves it to Articles for Polish It and Publish. A pop-up reminds the writer the morning before the publish date.
- **Publish:** emails the article to the publisher as a Word file, with the headline in bold and one empty line between every paragraph. A fuller publishing process can replace this later (`Publisher.Publish` in `Services.cs`).

It's a small compiled program for the .NET Framework 4.8, which comes with Windows 10 and 11. Nothing else to install, and no PowerShell.

## Get it

Download **CarryOnEditorSetup.exe** from the Releases page: https://github.com/clintnhill/Carry-on-editor/releases/latest/download/CarryOnEditorSetup.exe

Double-click it, signed in to Windows as the writer. No admin rights needed. The setup program isn't code-signed, so Windows SmartScreen may say it protected your PC (click **More info**, then **Run anyway**) and some antivirus programs may warn the first time.

To include the writer's private voice guide and names list, put `voice.txt` and `names.txt` in the same folder as the setup program before running it. They're never in this repository.

The first time the app opens, a step-by-step setup walks through the free Gemini key (from https://aistudio.google.com/apikey), names, the publisher, email, the voice guide and names list (found in Downloads by itself) and the save folder. Settings has "Walk me through setup" to run it again. On the free plan, Google may use what is sent to improve its products.

## Settings

Open Settings with the gear at the top right. Ctrl+F finds words in the article (F3 finds the next one), and each name in the red names box jumps to where it is.


- **Setup:** the Gemini key (with a Check the key button), names, the publisher's email, how email goes out (a new email in the mail program, Outlook classic, or straight from the email account by SMTP), where articles are saved, and which Gemini model Polish It and ideas use. The model lists come from Google for that key, each with a rough smarts, speed and cost rank and whether it has a free plan.
- **Email:** the newspaper's name, the subject and the message to the publisher. `{PublisherName}`, `{Paper}`, `{Title}` and `{SenderName}` are filled in.
- **Editor instructions:** the prompt sent to Gemini, editable, with Reset to default. `{Writer}`, `{Title}`, `{Names}` and `{VoiceGuide}` are filled in. Keep the `===== NOTES FOR THE WRITER =====` line.
- **Voice guide:** how the writer sounds. **Load from a file** brings in a voice.txt (or a Word file), on this tab and the others.
- **Names:** the right spelling of people and places, one per line.

## Where things are

- Articles: `G:\My Drive\Documents\Carry-on Editor` (Google Drive for desktop) when the laptop has it, otherwise `Documents\Carry-on Editor`. Changeable in Settings; when changed, existing articles are copied over. Inside: `Articles`, `Sent copies` (every Word file that was published) and `Deleted`.
- Program and settings: `%LOCALAPPDATA%\CarryOnEditor` (`settings.json`, `log.txt`, `voice.txt`, `names.txt`). The key and email password are encrypted with Windows DPAPI for this Windows user.
- At sign-in, `CarryOnEditor.exe --background` runs once (no window) to send articles still waiting for the editor and check for updates.

## Updates

Every 6 hours (or when you click Check for updates in Settings) the app checks this repository's latest release. If it's newer, it downloads `CarryOnEditorSetup.exe` and `SHA256SUMS.txt`, keeps the download only if the SHA-256 matches, and installs it quietly when the app is closed. Articles, settings, the voice guide and the names list are never touched.

To ship an update: change the code, run `python3 tools/make-version.py 3.0.1` (a higher number), commit and push. The GitHub workflow builds the app and the setup program and publishes the release.

## Build it yourself

```
dotnet build src/CarryOnEditor -c Release
mkdir -p dist && cd installer && makensis CarryOnEditorSetup.nsi
```

Optional: `makensis -DVOICE=/path/voice.txt -DNAMES=/path/names.txt CarryOnEditorSetup.nsi` builds a copy with the private files inside (don't publish that one).

## Free tier limits

Google limits free keys per minute and per day. The editor sends articles 8 seconds apart. If Google says slow down it waits a few minutes; if the daily allowance is used up it waits until it resets (midnight Pacific). Articles just stay "With the editor" meanwhile.

## Earlier versions

`legacy-powershell/` holds the PowerShell version (2.x). The setup program moves an earlier install over by itself: settings and the key from `%LOCALAPPDATA%\CarryOnEditor` or `%LOCALAPPDATA%\ChatGPTEditor`, and articles from `Documents\Carry-on Editor`, `Documents\Article Editor` or `Documents\ChatGPT Editor` (copied, the old copies stay). `version.json` is only read by 2.x installs and stays at 2.1.0.
