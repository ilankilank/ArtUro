Unicode true
RequestExecutionLevel user
ManifestLongPathAware true
CRCCheck force
SetCompressor /SOLID zlib

!include "MUI2.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"
!include "nsDialogs.nsh"
!include "Payload.nsh"

!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ArtUro"
!define PROGRAM_ROOT "$LOCALAPPDATA\Programs\ArtUro"
!define START_SHORTCUT "$SMPROGRAMS\ArtUro\ArtUro.lnk"
!define DESKTOP_SHORTCUT "$DESKTOP\ArtUro.lnk"
!define INSTALL_MARKER ".arturo-install"

Name "ArtUro ${PRODUCT_VERSION}"
OutFile "${SETUP_FILE}"
InstallDir "${PROGRAM_ROOT}"
InstallDirRegKey HKCU "${UNINSTALL_KEY}" "InstallRoot"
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
!define MUI_DIRECTORYPAGE_TEXT_TOP "Scegli la cartella di ArtUro. Il setup installerà il programma nella sottocartella ${PRODUCT_VERSION}."
!insertmacro MUI_PAGE_DIRECTORY
Page custom ShortcutsPage ShortcutsPageLeave
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Italian"

Var previousDirectory
Var installRoot
Var startShortcut
Var desktopShortcut
Var previousStartShortcut
Var previousDesktopShortcut
Var startCheckbox
Var desktopCheckbox

Function HasArtUroPayload
    Exch $0
    ${If} ${FileExists} "$0\ArtUro.exe"
    ${AndIf} ${FileExists} "$0\ArtUro.dll"
    ${AndIf} ${FileExists} "$0\ArtUro.runtimeconfig.json"
    ${AndIf} ${FileExists} "$0\release-manifest.json"
        StrCpy $0 1
    ${Else}
        StrCpy $0 0
    ${EndIf}
    Exch $0
FunctionEnd

Function .onInit
    ${IfNot} ${RunningX64}
        MessageBox MB_OK|MB_ICONSTOP "Questo pacchetto richiede Windows a 64 bit." /SD IDOK
        SetErrorLevel 1
        Quit
    ${EndIf}
    SetShellVarContext current
    SetRegView 64
    StrCpy $startShortcut ${BST_CHECKED}
    StrCpy $desktopShortcut ${BST_UNCHECKED}
    StrCpy $previousStartShortcut ${BST_UNCHECKED}
    StrCpy $previousDesktopShortcut ${BST_UNCHECKED}

    ReadRegStr $previousDirectory HKCU "${UNINSTALL_KEY}" "InstallLocation"
    ${If} $previousDirectory == ""
        Return
    ${EndIf}
    GetFullPathName $previousDirectory "$previousDirectory"
    Push "$previousDirectory"
    Call HasArtUroPayload
    Pop $0
    ${If} $0 != 1
    ${OrIfNot} ${FileExists} "$previousDirectory\Uninstall.exe"
        StrCpy $previousDirectory ""
        Return
    ${EndIf}

    ClearErrors
    ReadRegDWORD $previousStartShortcut HKCU "${UNINSTALL_KEY}" "StartShortcut"
    ${If} ${Errors}
        # Older setups always created their Start menu entry and never a desktop shortcut.
        StrCpy $previousStartShortcut ${BST_CHECKED}
    ${EndIf}
    ClearErrors
    ReadRegDWORD $previousDesktopShortcut HKCU "${UNINSTALL_KEY}" "DesktopShortcut"
    ${If} ${Errors}
        StrCpy $previousDesktopShortcut ${BST_UNCHECKED}
    ${EndIf}
    StrCpy $startShortcut $previousStartShortcut
    StrCpy $desktopShortcut $previousDesktopShortcut
FunctionEnd

Function ShortcutsPage
    !insertmacro MUI_HEADER_TEXT "Collegamenti" "Scegli da dove avviare ArtUro."
    nsDialogs::Create 1018
    Pop $0
    ${If} $0 == error
        Abort
    ${EndIf}
    ${NSD_CreateCheckbox} 0 10u 100% 14u "Crea un collegamento nel menu Start"
    Pop $startCheckbox
    ${NSD_SetState} $startCheckbox $startShortcut
    ${NSD_CreateCheckbox} 0 34u 100% 14u "Crea un collegamento sul desktop"
    Pop $desktopCheckbox
    ${NSD_SetState} $desktopCheckbox $desktopShortcut
    nsDialogs::Show
FunctionEnd

Function ShortcutsPageLeave
    ${NSD_GetState} $startCheckbox $startShortcut
    ${NSD_GetState} $desktopCheckbox $desktopShortcut
FunctionEnd

Function un.onInit
    SetShellVarContext current
    SetRegView 64
    GetFullPathName $INSTDIR "$INSTDIR"
    ${GetFileName} "$INSTDIR" $0
    ${If} $0 != "${PRODUCT_VERSION}"
    ${OrIfNot} ${FileExists} "$INSTDIR\${INSTALL_MARKER}"
        MessageBox MB_OK|MB_ICONSTOP "Impossibile individuare la cartella di questa installazione di ArtUro." /SD IDOK
        SetErrorLevel 1
        Quit
    ${EndIf}
FunctionEnd

Section "ArtUro"
    StrCpy $INSTDIR "$INSTDIR\${PRODUCT_VERSION}"
    ${If} ${FileExists} "$INSTDIR\*.*"
        GetFullPathName $INSTDIR "$INSTDIR"
    ${EndIf}
    ${If} ${FileExists} "$INSTDIR\*.*"
    ${AndIf} $INSTDIR != $previousDirectory
    ${AndIfNot} ${FileExists} "$INSTDIR\${INSTALL_MARKER}"
        Push "$INSTDIR"
        Call HasArtUroPayload
        Pop $0
        ${If} $0 != 1
            MessageBox MB_OK|MB_ICONSTOP "La sottocartella ${PRODUCT_VERSION} contiene altri file. Scegli una cartella diversa." /SD IDOK
            SetErrorLevel 1
            Abort
        ${EndIf}
    ${EndIf}

    ${If} ${FileExists} "$INSTDIR\ArtUro.exe"
        ClearErrors
        FileOpen $0 "$INSTDIR\ArtUro.exe" a
        ${If} ${Errors}
            MessageBox MB_OK|MB_ICONSTOP "Chiudi ArtUro prima di aggiornare e riprova l’installazione." /SD IDOK
            SetErrorLevel 1
            Abort
        ${EndIf}
        FileClose $0
    ${EndIf}

    ClearErrors
    SetOutPath "$INSTDIR"
    IfErrors installError
    # NSIS can only resolve the long path once the destination has been created.
    GetFullPathName $INSTDIR "$INSTDIR"
    IfErrors installError
    ${GetParent} "$INSTDIR" $installRoot
    FileOpen $0 "$INSTDIR\${INSTALL_MARKER}" w
    IfErrors installError
    FileWrite $0 "ArtUro ${PRODUCT_VERSION}"
    FileClose $0
    !insertmacro InstallPayload
    SetOutPath "$INSTDIR"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    IfErrors installError

    ${If} $startShortcut == ${BST_CHECKED}
        ${If} $previousStartShortcut == ${BST_CHECKED}
        ${OrIfNot} ${FileExists} "${START_SHORTCUT}"
            CreateDirectory "$SMPROGRAMS\ArtUro"
            CreateShortcut "${START_SHORTCUT}" "$INSTDIR\ArtUro.exe"
        ${Else}
            StrCpy $startShortcut ${BST_UNCHECKED}
            DetailPrint "Il collegamento già presente nel menu Start è stato conservato."
        ${EndIf}
    ${ElseIf} $previousStartShortcut == ${BST_CHECKED}
        Delete "${START_SHORTCUT}"
        RMDir "$SMPROGRAMS\ArtUro"
        ClearErrors
    ${EndIf}
    IfErrors installError

    ${If} $desktopShortcut == ${BST_CHECKED}
        ${If} $previousDesktopShortcut == ${BST_CHECKED}
        ${OrIfNot} ${FileExists} "${DESKTOP_SHORTCUT}"
            CreateShortcut "${DESKTOP_SHORTCUT}" "$INSTDIR\ArtUro.exe"
        ${Else}
            StrCpy $desktopShortcut ${BST_UNCHECKED}
            DetailPrint "Il collegamento già presente sul desktop è stato conservato."
        ${EndIf}
    ${ElseIf} $previousDesktopShortcut == ${BST_CHECKED}
        Delete "${DESKTOP_SHORTCUT}"
    ${EndIf}
    IfErrors installError

    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "ArtUro"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${PRODUCT_VERSION}"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "ArtUro Team"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallRoot" "$installRoot"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "StartShortcut" $startShortcut
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "DesktopShortcut" $desktopShortcut
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\ArtUro.exe"
    WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
    WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
    WriteRegStr HKCU "${UNINSTALL_KEY}" "URLInfoAbout" "https://github.com/ilankilank/ArtUro"
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
    IfErrors installError

    ${If} $previousDirectory != ""
    ${AndIf} $previousDirectory != $INSTDIR
        ClearErrors
        ExecWait '$\"$previousDirectory\Uninstall.exe$\" /S _?=$previousDirectory' $1
        ${IfNot} ${Errors}
        ${AndIf} $1 == 0
            Delete "$previousDirectory\Uninstall.exe"
            RMDir "$previousDirectory"
        ${Else}
            DetailPrint "Chiudi la precedente versione di ArtUro e riprova a disinstallarla."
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
        ReadRegDWORD $1 HKCU "${UNINSTALL_KEY}" "StartShortcut"
        ${If} $1 == ${BST_CHECKED}
            Delete "${START_SHORTCUT}"
            RMDir "$SMPROGRAMS\ArtUro"
        ${EndIf}
        ReadRegDWORD $1 HKCU "${UNINSTALL_KEY}" "DesktopShortcut"
        ${If} $1 == ${BST_CHECKED}
            Delete "${DESKTOP_SHORTCUT}"
        ${EndIf}
        DeleteRegKey HKCU "${UNINSTALL_KEY}"
    ${EndIf}

    Delete "$INSTDIR\${INSTALL_MARKER}"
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
