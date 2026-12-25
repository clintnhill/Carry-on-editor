; Carry-on Editor: Windows setup program, built with NSIS 3 (makensis).
; Build:  makensis installer/CarryOnEditorSetup.nsi   (from the repo folder)
; Installs for the current Windows user only (no admin needed) into
; %LOCALAPPDATA%\CarryOnEditor, then runs the PowerShell setup, which asks for the
; free Gemini key and the publisher's email, adds the shortcuts and the scheduled task.

Unicode true
!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"

!define APPNAME "Carry-on Editor"
!define APPVER "2.1.0"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\CarryOnEditor"
!define OLDUNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ArticleEditor"

Name "${APPNAME}"
OutFile "..\dist\CarryOnEditorSetup.exe"
InstallDir "$LOCALAPPDATA\CarryOnEditor"
RequestExecutionLevel user
; Extra large type on every page.
SetFont "Segoe UI" 14
ShowInstDetails show
BrandingText "${APPNAME} ${APPVER}"
VIProductVersion "${APPVER}.0"
VIAddVersionKey "ProductName" "${APPNAME}"
VIAddVersionKey "FileDescription" "${APPNAME} setup"
VIAddVersionKey "FileVersion" "${APPVER}"
VIAddVersionKey "ProductVersion" "${APPVER}"
VIAddVersionKey "CompanyName" "Carry-on Editor project"
VIAddVersionKey "LegalCopyright" "Free to use. Source: github.com/clintnhill/Carry-on-editor"
VIAddVersionKey "OriginalFilename" "CarryOnEditorSetup.exe"
VIAddVersionKey "InternalName" "CarryOnEditorSetup"
VIAddVersionKey "Comments" "Per-user install. No admin rights. Runs the bundled setup script; downloads nothing."

!define MUI_ABORTWARNING
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "header.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP "welcome.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "welcome.bmp"
!define MUI_WELCOMEPAGE_TITLE "Set up ${APPNAME}"
!define MUI_WELCOMEPAGE_TEXT "Carry-on Editor is a simple writing app. Write articles with or without the internet. Click Send to editor and Google's free Gemini edits each one for the paper in your own voice. Click Publish to email it to your publisher.$\r$\n$\r$\nYou'll need:$\r$\n  - a free Gemini key (the next page shows how to get one)$\r$\n  - your publisher's email address$\r$\n  - your email settings, if the app should send by itself$\r$\n$\r$\nClick Next to begin."
!insertmacro MUI_PAGE_WELCOME
Page custom GeminiKeyPage
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "${APPNAME} is ready"
!define MUI_FINISHPAGE_TEXT "Open Carry-on Editor from the desktop or the Start menu.$\r$\n$\r$\nTo pin it to the taskbar: open Start, right-click Carry-on Editor and choose Pin to taskbar.$\r$\n$\r$\nTo change the key or email settings later, run this setup again. To remove it, use Settings > Apps."
!define MUI_FINISHPAGE_RUN "$INSTDIR\CarryOnEditor.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Open Carry-on Editor now"
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Var Dialog
Var Link

Function GeminiKeyPage
    !insertmacro MUI_HEADER_TEXT "Get a free Gemini key" "Carry-on Editor uses Google's free Gemini plan to edit articles."
    nsDialogs::Create 1018
    Pop $Dialog
    ${If} $Dialog == error
        Abort
    ${EndIf}
    ${NSD_CreateLabel} 0 0 100% 96u "1. Click the link below. It opens Google AI Studio in your web browser.$\r$\n2. Sign in with a Google account.$\r$\n3. Click Create API key (accept the terms if asked), then click Copy.$\r$\n4. Come back here and click Next. A setup window opens and asks you to paste the key (right-click to paste; nothing shows as you paste, and that's normal).$\r$\n$\r$\nNo card or billing is needed. On the free plan, Google may use what you send to Gemini to improve its products, so keep private things out of your articles."
    Pop $0
    ${NSD_CreateLink} 0 104u 100% 14u "Open Google AI Studio to get a key"
    Pop $Link
    ${NSD_OnClick} $Link OpenAIStudio
    nsDialogs::Show
FunctionEnd

Function OpenAIStudio
    ExecShell "open" "https://aistudio.google.com/apikey"
FunctionEnd

Section "Install"
    SetOutPath "$INSTDIR\setup"
    File "..\Common.ps1"
    File "..\ChatGPTEditor.ps1"
    File "..\Install-CarryOnEditor.ps1"
    File "..\instructions.txt"
    File "..\README.md"
    File "..\Background.ps1"
    File "..\version.json"
    ; The writer's voice and style guide is kept out of the public code. Build with
    ;   makensis -DVOICE=/path/to/voice.txt installer/CarryOnEditorSetup.nsi
    ; to include it.
!ifdef VOICE
    File "/oname=voice.txt" "${VOICE}"
!endif
    ; Or put voice.txt in the same folder as this setup program (like Downloads).
    IfFileExists "$EXEDIR\voice.txt" 0 +3
        CopyFiles /SILENT "$EXEDIR\voice.txt" "$INSTDIR\setup\voice.txt"
        DetailPrint "Added the voice and style guide from $EXEDIR."

    DetailPrint "Opening the setup window. Answer its questions, then press Enter to close it."
    ExecWait '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$INSTDIR\setup\Install-CarryOnEditor.ps1" -PauseAtEnd' $0
    ${If} $0 != 0
        MessageBox MB_ICONEXCLAMATION|MB_OK "Setup didn't finish (code $0). Close Carry-on Editor if it's open, then run this setup again."
        Abort "Setup didn't finish."
    ${EndIf}

    WriteUninstaller "$INSTDIR\Uninstall Carry-on Editor.exe"
    WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "${APPNAME}"
    WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${APPVER}"
    WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "Carry-on Editor project"
    WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\CarryOnEditor.exe"
    DeleteRegKey HKCU "${OLDUNINSTKEY}"
    WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall Carry-on Editor.exe"'
    WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
    MessageBox MB_YESNO|MB_ICONQUESTION "Remove Carry-on Editor?$\r$\n$\r$\nYour articles stay in Documents > Carry-on Editor." IDYES +2
    Abort
    ExecWait '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$INSTDIR\setup\Install-CarryOnEditor.ps1" -Uninstall'
    RMDir /r "$INSTDIR"
    DeleteRegKey HKCU "${UNINSTKEY}"
SectionEnd
