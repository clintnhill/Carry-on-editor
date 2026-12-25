; Carry-on Editor: Windows setup program, built with NSIS 3 (makensis).
; Build (from the repo folder, after building the app):
;   dotnet build src/CarryOnEditor -c Release
;   makensis installer/CarryOnEditorSetup.nsi
; Optional private files that are kept out of the public code:
;   makensis -DVOICE=/path/voice.txt -DNAMES=/path/names.txt installer/CarryOnEditorSetup.nsi
; or put voice.txt and names.txt next to the setup program before running it.
;
; Installs for the current Windows user only (no admin rights) into %LOCALAPPDATA%\CarryOnEditor.
; It copies the program, adds shortcuts, and starts the app at sign-in with --background so
; articles waiting for the editor go out. It downloads nothing and runs no scripts.
; The key, names and email are set inside the app (Settings).

Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"

!define APPNAME "Carry-on Editor"
!define APPVER "3.0.10"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\CarryOnEditor"
!define OLDUNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ArticleEditor"
!define RUNKEY "Software\Microsoft\Windows\CurrentVersion\Run"
!define BUILD "..\src\CarryOnEditor\bin\Release\net48"

Name "${APPNAME}"
OutFile "..\dist\CarryOnEditorSetup.exe"
InstallDir "$LOCALAPPDATA\CarryOnEditor"
RequestExecutionLevel user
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
VIAddVersionKey "Comments" "Per-user install. No admin rights. Copies the program and adds shortcuts. Downloads nothing and runs no scripts."

!define MUI_ICON "..\src\CarryOnEditor\app.ico"
!define MUI_UNICON "..\src\CarryOnEditor\app.ico"
!define MUI_ABORTWARNING
!define MUI_HEADERIMAGE
!define MUI_HEADERIMAGE_RIGHT
!define MUI_HEADERIMAGE_BITMAP "header.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP "welcome.bmp"
!define MUI_UNWELCOMEFINISHPAGE_BITMAP "welcome.bmp"
!define MUI_WELCOMEPAGE_TITLE "Set up ${APPNAME}"
!define MUI_WELCOMEPAGE_TEXT "Carry-on Editor is a simple writing app. Write articles with or without the internet. Click Polish It and Google's free Gemini edits each one for the paper in your own voice. Click Publish to email it to your publisher.$\r$\n$\r$\nAfter it installs, the app asks for a free Gemini key, your name and your publisher's email.$\r$\n$\r$\nClick Next to begin."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "${APPNAME} is ready"
!define MUI_FINISHPAGE_TEXT "Open Carry-on Editor from the desktop or the Start menu.$\r$\n$\r$\nTo pin it to the taskbar: open Start, right-click Carry-on Editor and choose Pin to taskbar.$\r$\n$\r$\nTo remove it, use Settings > Apps."
!define MUI_FINISHPAGE_RUN "$INSTDIR\CarryOnEditor.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Open Carry-on Editor now"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!macro OldShortcuts NAME
    Delete "$DESKTOP\${NAME}.lnk"
    Delete "$SMPROGRAMS\${NAME}.lnk"
    Delete "$SENDTO\${NAME}.lnk"
!macroend

Section "Install"
    ; An automatic update runs this quietly right after the app closes. Give it a moment to finish.
    IfSilent 0 +2
        Sleep 4000

    ; Tidy up the earlier PowerShell version, keeping its settings (the app brings them over).
    nsExec::Exec 'schtasks.exe /Delete /TN "Carry-on Editor - background" /F'
    nsExec::Exec 'schtasks.exe /Delete /TN "Article Editor - background" /F'
    nsExec::Exec 'schtasks.exe /Delete /TN "Article Editor - send scheduled articles" /F'
    nsExec::Exec 'schtasks.exe /Delete /TN "ChatGPT Editor - send scheduled articles" /F'
    Delete "$INSTDIR\*.ps1"
    Delete "$INSTDIR\Uninstall Article Editor.exe"
    RMDir /r "$INSTDIR\setup"
    RMDir /r "$INSTDIR\update-new"
    RMDir /r "$INSTDIR\update-backup"
    !insertmacro OldShortcuts "Article Editor"
    !insertmacro OldShortcuts "ChatGPT Editor"
    DeleteRegKey HKCU "${OLDUNINSTKEY}"

    SetOutPath "$INSTDIR"
    SetOverwrite on
    File "${BUILD}\CarryOnEditor.exe"
    File "${BUILD}\CarryOnEditor.exe.config"
    File "/oname=README.md" "..\README.md"
!ifdef VOICE
    File "/oname=voice.default.txt" "${VOICE}"
!endif
!ifdef NAMES
    File "/oname=names.default.txt" "${NAMES}"
!endif
    IfFileExists "$EXEDIR\voice.txt" 0 +2
        CopyFiles /SILENT "$EXEDIR\voice.txt" "$INSTDIR\voice.default.txt"
    IfFileExists "$EXEDIR\names.txt" 0 +2
        CopyFiles /SILENT "$EXEDIR\names.txt" "$INSTDIR\names.default.txt"

    CreateShortcut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\CarryOnEditor.exe" "" "$INSTDIR\CarryOnEditor.exe" 0 SW_SHOWNORMAL "" "Write articles, send them to the editor and publish them"
    CreateShortcut "$SMPROGRAMS\${APPNAME}.lnk" "$INSTDIR\CarryOnEditor.exe" "" "$INSTDIR\CarryOnEditor.exe" 0 SW_SHOWNORMAL "" "Write articles, send them to the editor and publish them"
    CreateShortcut "$SENDTO\${APPNAME}.lnk" "$INSTDIR\CarryOnEditor.exe" "" "$INSTDIR\CarryOnEditor.exe" 0
    ; At sign-in, send any articles still waiting for the editor and check for updates. No window.
    WriteRegStr HKCU "${RUNKEY}" "${APPNAME}" '"$INSTDIR\CarryOnEditor.exe" --background'

    WriteUninstaller "$INSTDIR\Uninstall ${APPNAME}.exe"
    WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "${APPNAME}"
    WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${APPVER}"
    WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "Carry-on Editor project"
    WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\CarryOnEditor.exe"
    WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall ${APPNAME}.exe"'
    WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1

    ; After an update the user asked for from Settings, open the app again.
    ${GetParameters} $R0
    ClearErrors
    ${GetOptions} $R0 "/reopen" $R1
    IfErrors +2
        Exec '"$INSTDIR\CarryOnEditor.exe"'
SectionEnd

Section "Uninstall"
    DeleteRegValue HKCU "${RUNKEY}" "${APPNAME}"
    Delete "$DESKTOP\${APPNAME}.lnk"
    Delete "$SMPROGRAMS\${APPNAME}.lnk"
    Delete "$SENDTO\${APPNAME}.lnk"
    RMDir /r "$INSTDIR"
    DeleteRegKey HKCU "${UNINSTKEY}"
SectionEnd
