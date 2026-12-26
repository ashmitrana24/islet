; Per-user installer. Build with:  makensis -DVERSION=0.2.0 -DAPP=<folder with Islet.exe> installer\islet.nsi
Unicode true
!include "MUI2.nsh"
!ifndef VERSION
  !define VERSION "0.0.0"
!endif
!define UNINST "Software\Microsoft\Windows\CurrentVersion\Uninstall\Islet"

Name "Islet"
OutFile "..\dist\Islet-Setup.exe"
RequestExecutionLevel user
SetCompressor /SOLID lzma
InstallDir "$LOCALAPPDATA\Programs\Islet"
VIProductVersion "${VERSION}.0"
VIAddVersionKey ProductName "Islet"
VIAddVersionKey FileDescription "Islet Setup"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey LegalCopyright "MIT License"

!define MUI_ICON "..\src\Islet\Assets\islet.ico"
!define MUI_UNICON "..\src\Islet\Assets\islet.ico"
; There is no folder page on purpose: the uninstaller removes this folder outright, so it must be ours alone.
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\Islet.exe"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

!macro StopRunning
  ${If} ${FileExists} "$INSTDIR\Islet.exe"
    nsExec::Exec 'taskkill /IM Islet.exe /F'
    Pop $0
    Sleep 700
  ${EndIf}
!macroend

Section "Islet" Main
  SectionIn RO
  !insertmacro StopRunning
  RMDir /r "$INSTDIR"
  SetOutPath "$INSTDIR"
  File /r "${APP}\*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Islet.lnk" "$INSTDIR\Islet.exe"
  WriteRegStr HKCU "${UNINST}" "DisplayName" "Islet"
  WriteRegStr HKCU "${UNINST}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINST}" "DisplayIcon" "$INSTDIR\Islet.exe"
  WriteRegStr HKCU "${UNINST}" "Publisher" "Islet contributors"
  WriteRegStr HKCU "${UNINST}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${UNINST}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST}" "NoRepair" 1
SectionEnd

; Off unless ticked.
Section /o "Start with Windows"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Islet" '"$INSTDIR\Islet.exe"'
SectionEnd

Section "Uninstall"
  !insertmacro StopRunning
  RMDir /r "$INSTDIR"
  Delete "$SMPROGRAMS\Islet.lnk"
  DeleteRegKey HKCU "${UNINST}"
  DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "Islet"
  ; Settings in %APPDATA%\Islet are left alone so a reinstall keeps them.
SectionEnd
