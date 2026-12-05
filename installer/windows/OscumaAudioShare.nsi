; -*- coding: utf-8 -*-
; Included by scripts/build-installer.py after its generated defines.
; No recursive deletion, driver installation, elevation or firewall changes.
Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "Sections.nsh"
!include "WinVer.nsh"
!include "x64.nsh"
!include "${CHECK_PAYLOAD_INCLUDE}"

!define APP_ID "OscumaAudioShare.PerUser.v1"
!define INSTALL_KEY "Software\OscumaAudioShare\Install"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\OscumaAudioShare"
!define STARTUP_KEY "Software\Microsoft\Windows\CurrentVersion\Run"
!define STARTUP_VALUE "OscumaAudioShare"
!define MARKER ".oscumaaudio-install.ini"
!define START_LINK "$SMPROGRAMS\OscumaAudio Share\OscumaAudio Share.lnk"
!define DESKTOP_LINK "$DESKTOP\OscumaAudio Share.lnk"

Name "OscumaAudio Share"
OutFile "${OUTPUT_FILE}"
InstallDir "$LOCALAPPDATA\Programs\OscumaAudioShare"
InstallDirRegKey HKCU "${INSTALL_KEY}" "InstallLocation"
RequestExecutionLevel user
ManifestSupportedOS all
ManifestDPIAware true
CRCCheck force
SetCompressor zlib
; Every File operation is immediately checked. A failed copy stops installation.
SetOverwrite try
ShowInstDetails show
ShowUninstDetails show

Var FailureMessage
Var SetupMutex
Var CheckedPath
Var HadDesktopShortcut
Var HadStartMenuShortcut

!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "Instalar OscumaAudio Share"
!define MUI_WELCOMEPAGE_TEXT "Este asistente instalará OscumaAudio Share ${APP_VERSION} y sus dependencias para tu usuario.$\r$\n$\r$\nAntes de actualizar, elige 'Salir y desconectar' en el icono de OscumaAudio Share junto al reloj. La X solo oculta la ventana.$\r$\n$\r$\nLa instalación no modifica tus dispositivos de audio. Puedes seleccionar un dispositivo virtual existente desde la aplicación."
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!define MUI_DIRECTORYPAGE_TEXT_TOP "Elige una carpeta llamada OscumaAudioShare. Debe estar vacía o contener una instalación creada por este asistente."
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE VerifyDirectoryName
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\OscumaAudioShare.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Abrir OscumaAudio Share"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "Spanish"

VIProductVersion "${FILE_VERSION}"
VIAddVersionKey /LANG=${LANG_SPANISH} "ProductName" "OscumaAudio Share"
VIAddVersionKey /LANG=${LANG_SPANISH} "ProductVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=${LANG_SPANISH} "FileDescription" "Instalador de OscumaAudio Share"
VIAddVersionKey /LANG=${LANG_SPANISH} "FileVersion" "${FILE_VERSION}"
VIAddVersionKey /LANG=${LANG_SPANISH} "LegalCopyright" "OscumaAudio Share"

Section "OscumaAudio Share (necesario)" ApplicationSection
  SectionIn RO
  Call VerifyInstallTarget
  !insertmacro OAS_CHECK_PAYLOAD ""
  Push "$INSTDIR\Uninstall.exe"
  Call CheckFile
  Call CheckInstallLinks

  ClearErrors
  CreateDirectory "$INSTDIR"
  IfErrors InstallFilesFailed
  ; Write recovery metadata before copying any payload. Failed copies can be
  ; retried or cleaned up by this uninstaller, without touching unknown files.
  ClearErrors
  WriteINIStr "$INSTDIR\${MARKER}" "Install" "AppId" "${APP_ID}"
  WriteINIStr "$INSTDIR\${MARKER}" "Install" "Version" "${APP_VERSION}"
  WriteINIStr "$INSTDIR\${MARKER}" "Install" "InstallLocation" "$INSTDIR"
  WriteINIStr "$INSTDIR\${MARKER}" "Install" "DesktopShortcut" "$HadDesktopShortcut"
  WriteINIStr "$INSTDIR\${MARKER}" "Install" "StartMenuShortcut" "$HadStartMenuShortcut"
  IfErrors InstallFilesFailed
  ClearErrors
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  IfErrors InstallFilesFailed

  !include "${INSTALL_FILES_INCLUDE}"

  ClearErrors
  SetOutPath "$INSTDIR"
  IfErrors InstallFilesFailed
  ClearErrors
  CreateDirectory "$SMPROGRAMS\OscumaAudio Share"
  IfErrors InstallFilesFailed
  ClearErrors
  CreateShortCut "${START_LINK}" "$INSTDIR\OscumaAudioShare.exe"
  IfErrors InstallFilesFailed
  ClearErrors
  WriteINIStr "$INSTDIR\${MARKER}" "Install" "StartMenuShortcut" "1"
  IfErrors InstallFilesFailed
  Goto InstallFilesDone

InstallFilesFailed:
  StrCpy $FailureMessage "No se pudo completar la copia de OscumaAudio Share. Elige 'Salir y desconectar' desde su icono junto al reloj y vuelve a ejecutar el instalador en esta misma carpeta. La X solo oculta la ventana. Se conserva el desinstalador para poder limpiar una instalación incompleta."
  Call Fail
InstallFilesDone:
SectionEnd

Section "Crear acceso directo en el escritorio" DesktopSection
  ClearErrors
  CreateShortCut "${DESKTOP_LINK}" "$INSTDIR\OscumaAudioShare.exe"
  IfErrors DesktopShortcutFailed
  ClearErrors
  WriteINIStr "$INSTDIR\${MARKER}" "Install" "DesktopShortcut" "1"
  IfErrors DesktopShortcutFailed
  Goto DesktopShortcutDone
DesktopShortcutFailed:
  StrCpy $FailureMessage "No se pudo crear el acceso directo del escritorio. Vuelve a ejecutar el instalador o desmarca ese componente."
  Call Fail
DesktopShortcutDone:
SectionEnd

; Register only after all selected installation sections completed successfully.
Section "-Registrar instalación"
  ClearErrors
  WriteRegStr HKCU "${INSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "OscumaAudio Share"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "OscumaAudio Share"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" '$\"$INSTDIR\OscumaAudioShare.exe$\",0'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "EstimatedSize" ${PAYLOAD_SIZE_KB}
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  IfErrors RegistrationFailed
  SetErrorLevel 0
  Goto RegistrationDone
RegistrationFailed:
  StrCpy $FailureMessage "Los archivos se copiaron, pero Windows no pudo registrar la instalación para tu usuario. Vuelve a ejecutar este instalador o usa Uninstall.exe en la carpeta de la aplicación."
  Call Fail
RegistrationDone:
SectionEnd

Section "Uninstall"
  Call un.VerifyUninstallTarget
  !insertmacro OAS_CHECK_PAYLOAD "un."
  Push "$INSTDIR\Uninstall.exe"
  Call un.CheckFile
  Call un.CheckUninstallLinks
  Call un.RemoveOwnStartup
  ; Do not retain the installation directory as this process's working folder.
  SetOutPath "$TEMP"
  !include "${UNINSTALL_FILES_INCLUDE}"

  ${If} $HadStartMenuShortcut == 1
    IfFileExists "${START_LINK}" 0 +4
    ClearErrors
    Delete "${START_LINK}"
    IfErrors UninstallFilesFailed
  ${EndIf}
  ${If} $HadDesktopShortcut == 1
    IfFileExists "${DESKTOP_LINK}" 0 +4
    ClearErrors
    Delete "${DESKTOP_LINK}"
    IfErrors UninstallFilesFailed
  ${EndIf}

  Push "${UNINSTALL_KEY}"
  Call un.RemoveRegistryKey
  Push "${INSTALL_KEY}"
  Call un.RemoveRegistryKey
  DeleteRegKey /ifempty HKCU "Software\OscumaAudioShare"
  ; Always address the installed copy, never $EXEPATH (which may be in TEMP).
  ClearErrors
  Delete "$INSTDIR\Uninstall.exe"
  IfErrors UninstallFilesFailed
  ClearErrors
  Delete "$INSTDIR\${MARKER}"
  IfErrors UninstallFilesFailed
  !include "${REMOVE_DIRECTORIES_INCLUDE}"
  ${If} $HadStartMenuShortcut == 1
    RMDir "$SMPROGRAMS\OscumaAudio Share"
  ${EndIf}
  ; Extra user files deliberately keep their containing directories intact.
  RMDir "$INSTDIR"
  ClearErrors
  SetErrorLevel 0
  Goto UninstallDone
UninstallFilesFailed:
  StrCpy $FailureMessage "No se pudo completar la desinstalación. Elige 'Salir y desconectar' desde el icono de OscumaAudio Share junto al reloj, cierra cualquier archivo abierto de su carpeta y vuelve a intentarlo. La X solo oculta la ventana."
  Call un.Fail
UninstallDone:
SectionEnd

; Shared preflight functions do not modify installation targets or the registry.
; They reject unsafe targets before mutation; failures may append a TEMP log.
!macro OAS_GUARDS PREFIX
Function ${PREFIX}Fail
  ; Silent runs retain the same failure details as the interactive installer.
  ; Logging is best effort and must never change the original failure status.
  ClearErrors
  FileOpen $0 "$TEMP\OscumaAudioShare-Setup-error.log" a
  ${IfNot} ${Errors}
    FileSeek $0 0 END
    FileWriteUTF16LE $0 "OscumaAudio Share ${APP_VERSION}$\r$\nDestino: $INSTDIR$\r$\n$FailureMessage$\r$\n$\r$\n"
    FileClose $0
  ${EndIf}
  ClearErrors
  IfSilent +2
    MessageBox MB_OK|MB_ICONSTOP "$FailureMessage" /SD IDOK
  SetErrorLevel 20
  Quit
FunctionEnd

Function ${PREFIX}AcquireMutex
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\OscumaAudioShare.Setup.PerUser.v1") p.r0 ?e'
  Pop $1
  StrCpy $SetupMutex $0
  ${If} $0 == 0
  ${OrIf} $1 == 183
    StrCpy $FailureMessage "Ya hay un instalador o desinstalador de OscumaAudio Share abierto. Ciérralo antes de continuar."
    Call ${PREFIX}Fail
  ${EndIf}
  ; Keep the handle open until exit, including while displaying the finish page.
FunctionEnd

Function ${PREFIX}CheckDirectory
  Pop $CheckedPath
  System::Call 'kernel32::GetFileAttributesW(w "$CheckedPath") i.r0 ?e'
  Pop $1
  ${If} $0 == -1
    ${If} $1 == 2
    ${OrIf} $1 == 3
      Return
    ${EndIf}
    StrCpy $FailureMessage "No se puede comprobar la carpeta:$\r$\n$CheckedPath"
    Call ${PREFIX}Fail
  ${EndIf}
  IntOp $2 $0 & 0x400
  IntOp $3 $0 & 0x10
  ${If} $2 != 0
  ${OrIf} $3 == 0
    StrCpy $FailureMessage "La ruta debe ser una carpeta normal, sin enlaces ni redirecciones:$\r$\n$CheckedPath"
    Call ${PREFIX}Fail
  ${EndIf}
FunctionEnd

Function ${PREFIX}CheckFile
  Pop $CheckedPath
  System::Call 'kernel32::GetFileAttributesW(w "$CheckedPath") i.r0 ?e'
  Pop $1
  ${If} $0 == -1
    ${If} $1 == 2
    ${OrIf} $1 == 3
      Return
    ${EndIf}
    StrCpy $FailureMessage "No se puede comprobar el archivo:$\r$\n$CheckedPath"
    Call ${PREFIX}Fail
  ${EndIf}
  IntOp $2 $0 & 0x410
  ${If} $2 != 0
    StrCpy $FailureMessage "Se esperaba un archivo normal, sin enlaces ni redirecciones:$\r$\n$CheckedPath"
    Call ${PREFIX}Fail
  ${EndIf}
  ; OPEN_EXISTING with share mode zero checks for locks and sufficient access.
  ; No data is written, truncated, created or removed by this preflight.
  System::Call 'kernel32::CreateFileW(w "$CheckedPath", i 0xC0010000, i 0, p 0, i 3, i 0x80, p 0) p.r0'
  ${If} $0 == -1
    StrCpy $FailureMessage "El archivo está abierto o protegido. Elige 'Salir y desconectar' desde el icono de OscumaAudio Share junto al reloj y vuelve a intentarlo. La X solo oculta la ventana:$\r$\n$CheckedPath"
    Call ${PREFIX}Fail
  ${EndIf}
  System::Call 'kernel32::CloseHandle(p r0)'
FunctionEnd

Function ${PREFIX}VerifyRoot
  ClearErrors
  ; Normalize lexically even when the target does not exist yet. Keep the input
  ; intact until the API has returned a complete, non-truncated result.
  StrCpy $0 "$INSTDIR"
  System::Call 'kernel32::GetFullPathNameW(w r0, i ${NSIS_MAX_STRLEN}, w .r1, p 0) i.r2'
  ${If} $2 <= 0
  ${OrIf} $2 >= ${NSIS_MAX_STRLEN}
    StrCpy $FailureMessage "No se puede resolver la carpeta de instalación."
    Call ${PREFIX}Fail
  ${EndIf}
  StrCpy $INSTDIR "$1"
  ${GetFileName} "$INSTDIR" $0
  StrCmp $0 "OscumaAudioShare" RootNameValid
    StrCpy $FailureMessage "La carpeta de instalación debe llamarse OscumaAudioShare."
    Call ${PREFIX}Fail
RootNameValid:
  Push "$INSTDIR"
  Call ${PREFIX}CheckDirectory
FunctionEnd

Function ${PREFIX}CheckRegistryLocation
  ClearErrors
  ReadRegStr $0 HKCU "${INSTALL_KEY}" "InstallLocation"
  ${If} $0 != ""
    System::Call 'kernel32::GetFullPathNameW(w r0, i ${NSIS_MAX_STRLEN}, w .r1, p 0) i.r2'
    ${If} $2 <= 0
    ${OrIf} $2 >= ${NSIS_MAX_STRLEN}
      StrCpy $FailureMessage "No se puede resolver la carpeta registrada de instalación:$\r$\n$0"
      Call ${PREFIX}Fail
    ${EndIf}
    StrCmp $1 "$INSTDIR" RegistryLocationValid
      StrCpy $FailureMessage "Hay otra instalación registrada en:$\r$\n$0$\r$\n$\r$\nActualízala en esa carpeta o desinstálala antes de elegir otra ubicación."
      Call ${PREFIX}Fail
  ${EndIf}
RegistryLocationValid:
  ClearErrors
FunctionEnd

Function ${PREFIX}CheckMarker
  Push "$INSTDIR\${MARKER}"
  Call ${PREFIX}CheckFile
  ClearErrors
  ReadINIStr $0 "$INSTDIR\${MARKER}" "Install" "AppId"
  StrCmpS $0 "${APP_ID}" MarkerValid
    StrCpy $FailureMessage "Esta carpeta no contiene una instalación reconocida de OscumaAudio Share. No se modificó ningún archivo."
    Call ${PREFIX}Fail
MarkerValid:
  StrCpy $HadDesktopShortcut 0
  StrCpy $HadStartMenuShortcut 0
  ReadINIStr $0 "$INSTDIR\${MARKER}" "Install" "DesktopShortcut"
  ${If} $0 == 1
    StrCpy $HadDesktopShortcut 1
  ${EndIf}
  ReadINIStr $0 "$INSTDIR\${MARKER}" "Install" "StartMenuShortcut"
  ${If} $0 == 1
    StrCpy $HadStartMenuShortcut 1
  ${EndIf}
  ClearErrors
FunctionEnd
!macroend

!insertmacro OAS_GUARDS ""
!insertmacro OAS_GUARDS "un."

Function .onInit
  SetShellVarContext current
  SetRegView 64
  ${IfNot} ${IsNativeAMD64}
    StrCpy $FailureMessage "Esta edición requiere Windows x64 en un procesador AMD64 (Intel o AMD)."
    Call Fail
  ${EndIf}
  ${IfNot} ${AtLeastWin10}
  ${OrIfNot} ${AtLeastBuild} 19041
    StrCpy $FailureMessage "OscumaAudio Share requiere Windows 10 versión 2004 (compilación 19041) o posterior."
    Call Fail
  ${EndIf}
  Call AcquireMutex
FunctionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  Call un.AcquireMutex
FunctionEnd

Function VerifyDirectoryName
  ${GetFileName} "$INSTDIR" $0
  StrCmp $0 "OscumaAudioShare" DirectoryNameValid
    MessageBox MB_OK|MB_ICONEXCLAMATION "La carpeta elegida debe llamarse OscumaAudioShare."
    Abort
DirectoryNameValid:
FunctionEnd

Function VerifyInstallTarget
  StrCpy $HadDesktopShortcut 0
  StrCpy $HadStartMenuShortcut 0
  Call VerifyRoot
  Call CheckRegistryLocation
  Push "$INSTDIR\${MARKER}"
  Call CheckFile
  IfFileExists "$INSTDIR\${MARKER}" ExistingInstall NoMarker
ExistingInstall:
  Call CheckMarker
  Return
NoMarker:
  System::Call 'kernel32::GetFileAttributesW(w "$INSTDIR") i.r0'
  ${If} $0 == -1
    ClearErrors
    Return
  ${EndIf}
  ${DirState} "$INSTDIR" $0
  ${If} $0 != 0
    StrCpy $FailureMessage "La carpeta elegida contiene archivos ajenos a este instalador o no se puede leer. Elige una carpeta vacía llamada OscumaAudioShare."
    Call Fail
  ${EndIf}
  ClearErrors
FunctionEnd

Function CheckInstallLinks
  Push "$SMPROGRAMS\OscumaAudio Share"
  Call CheckDirectory
  Push "${START_LINK}"
  Call CheckFile
  SectionGetFlags ${DesktopSection} $0
  IntOp $0 $0 & ${SF_SELECTED}
  ${If} $0 != 0
    Push "${DESKTOP_LINK}"
    Call CheckFile
  ${EndIf}
  ClearErrors
FunctionEnd

Function un.VerifyUninstallTarget
  Call un.VerifyRoot
  Call un.CheckRegistryLocation
  Call un.CheckMarker
FunctionEnd

Function un.CheckUninstallLinks
  ${If} $HadStartMenuShortcut == 1
    Push "$SMPROGRAMS\OscumaAudio Share"
    Call un.CheckDirectory
    Push "${START_LINK}"
    Call un.CheckFile
  ${EndIf}
  ${If} $HadDesktopShortcut == 1
    Push "${DESKTOP_LINK}"
    Call un.CheckFile
  ${EndIf}
  ClearErrors
FunctionEnd

Function un.RemoveRegistryKey
  Pop $CheckedPath
  ; Missing registration is valid after an interrupted first installation.
  System::Call 'advapi32::RegOpenKeyExW(p 0x80000001, w "$CheckedPath", i 0, i 0x20119, *p.r0) i.r1'
  ${If} $1 == 2
    Return
  ${EndIf}
  ${If} $1 != 0
    StrCpy $FailureMessage "No se puede comprobar el registro de instalación para tu usuario."
    Call un.Fail
  ${EndIf}
  System::Call 'advapi32::RegCloseKey(p r0)'
  ClearErrors
  DeleteRegKey HKCU "$CheckedPath"
  ${If} ${Errors}
    StrCpy $FailureMessage "Windows no pudo quitar el registro de instalación de OscumaAudio Share para tu usuario."
    Call un.Fail
  ${EndIf}
  ClearErrors
FunctionEnd

Function un.RemoveOwnStartup
  ; Startup is opt-in from the application, never created by this installer.
  ; Remove only the exact command owned by this installation. A value pointing
  ; to another copy, or a user-edited command with arguments, is preserved.
  ClearErrors
  ReadRegStr $0 HKCU "${STARTUP_KEY}" "${STARTUP_VALUE}"
  StrCmp $0 '$\"$INSTDIR\OscumaAudioShare.exe$\"' 0 StartupCleanupDone
  ClearErrors
  DeleteRegValue HKCU "${STARTUP_KEY}" "${STARTUP_VALUE}"
  ${If} ${Errors}
    StrCpy $FailureMessage "Windows no pudo quitar el inicio automático de esta instalación. Desactívalo desde la aplicación o los ajustes de Inicio de Windows y vuelve a intentarlo."
    Call un.Fail
  ${EndIf}
StartupCleanupDone:
  ClearErrors
FunctionEnd
