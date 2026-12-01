Unicode true
RequestExecutionLevel user
CRCCheck force
SetCompressor /SOLID zlib

!include "MUI2.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"
!include "Payload.nsh"

!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ArtUro"
!define PROGRAM_ROOT "$LOCALAPPDATA\Programs\ArtUro"

Name "ArtUro ${PRODUCT_VERSION}"
OutFile "${SETUP_FILE}"
InstallDir "${PROGRAM_ROOT}\${PRODUCT_VERSION}"
VIProductVersion "${FILE_VERSION}"
VIAddVersionKey "ProductName" "ArtUro"
VIAddVersionKey "CompanyName" "ArtUro Team"
VIAddVersionKey "LegalCopyright" "Copyright (C) 2026 ArtUro Team e contributori"
VIAddVersionKey "ProductVersion" "${PRODUCT_VERSION}"
VIAddVersionKey "FileDescription" "Programma di installazione di ArtUro"
VIAddVersionKey "FileVersion" "${PRODUCT_VERSION}"

!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\ArtUro.exe"
!define MUI_FINISHPAGE_RUN_NOTCHECKED
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Italian"

Var previousDirectory

Function .onInit
    ${IfNot} ${RunningX64}
        MessageBox MB_OK|MB_ICONSTOP "Questo pacchetto richiede Windows a 64 bit." /SD IDOK
        SetErrorLevel 1
        Quit
    ${EndIf}
    SetShellVarContext current
    SetRegView 64
    StrCpy $INSTDIR "${PROGRAM_ROOT}\${PRODUCT_VERSION}"
FunctionEnd

Function un.onInit
    SetShellVarContext current
    SetRegView 64
    StrCpy $INSTDIR "${PROGRAM_ROOT}\${PRODUCT_VERSION}"
FunctionEnd

Section "ArtUro"
    ReadRegStr $previousDirectory HKCU "${UNINSTALL_KEY}" "InstallLocation"
    ClearErrors
    !insertmacro InstallPayload
    SetOutPath "$INSTDIR"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    IfErrors installError

    CreateDirectory "$SMPROGRAMS\ArtUro"
    CreateShortcut "$SMPROGRAMS\ArtUro\ArtUro.lnk" "$INSTDIR\ArtUro.exe"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "ArtUro"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${PRODUCT_VERSION}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "ArtUro Team"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\ArtUro.exe"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
    WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
    WriteRegStr HKCU "${UNINSTALL_KEY}" "URLInfoAbout" "https://github.com/ilankilank/ArtUro"
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
    IfErrors installError

    ${If} $previousDirectory != ""
    ${AndIf} $previousDirectory != $INSTDIR
        GetFullPathName $previousDirectory "$previousDirectory"
        ${GetParent} "$previousDirectory" $0
        ${If} $0 == "${PROGRAM_ROOT}"
        ${AndIf} ${FileExists} "$previousDirectory\Uninstall.exe"
            ExecWait '$\"$previousDirectory\Uninstall.exe$\" /S _?=$previousDirectory' $1
            ${If} $1 == 0
                Delete "$previousDirectory\Uninstall.exe"
                RMDir "$previousDirectory"
            ${EndIf}
        ${EndIf}
    ${EndIf}
    Goto installDone

    installError:
        MessageBox MB_OK|MB_ICONSTOP "Installazione incompleta. Chiudi ArtUro e riprova." /SD IDOK
        SetErrorLevel 1
        Abort
    installDone:
SectionEnd

Section "Uninstall"
    SetOutPath "$LOCALAPPDATA"
    ClearErrors
    !insertmacro RemovePayload
    IfErrors uninstallError
    !insertmacro RemoveEmptyDirectories

    ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
    ${If} $0 == $INSTDIR
        Delete "$SMPROGRAMS\ArtUro\ArtUro.lnk"
        RMDir "$SMPROGRAMS\ArtUro"
        DeleteRegKey HKCU "${UNINSTALL_KEY}"
    ${EndIf}

    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
    RMDir "${PROGRAM_ROOT}"
    Goto uninstallDone

    uninstallError:
        MessageBox MB_OK|MB_ICONSTOP "Chiudi ArtUro e riprova a disinstallare." /SD IDOK
        SetErrorLevel 1
        Abort
    uninstallDone:
SectionEnd
