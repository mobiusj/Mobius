Unicode true
RequestExecutionLevel user
ManifestDPIAware true
!include MUI2.nsh
!include LogicLib.nsh
!include x64.nsh
!include WinVer.nsh
!define APPKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP}.Desktop.x64"
!define UNINSTALL "Uninstall-${APP}.exe"
Name "${APP} ${VERSION}"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\${APP}"
InstallDirRegKey HKCU "${APPKEY}" "InstallLocation"
ShowInstDetails nevershow
ShowUninstDetails nevershow
VIProductVersion "${VER4}"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "${APP} 安装程序"
VIAddVersionKey "LegalCopyright" "${APP} contributors"
!ifdef LEGACY
SetCompressor /SOLID zlib
!else
SetCompress off
!endif
!define MUI_ICON "..\src\Mobius.ico"
!define MUI_UNICON "..\src\Mobius.ico"
!define MUI_ABORTWARNING
!define MUI_DIRECTORYPAGE_TEXT_TOP "选择 ${APP} 的安装目录。点击“浏览”选择其他位置。请先从托盘退出正在运行的 ${APP}。"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP}.exe"
!define MUI_FINISHPAGE_RUN_TEXT "启动 ${APP}"
!define MUI_FINISHPAGE_SHOWREADME
!define MUI_FINISHPAGE_SHOWREADME_TEXT "创建桌面快捷方式"
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION DesktopLink
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "从此目录卸载 ${APP}。用户配置和数据将保留。请先从托盘退出程序。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
    MessageBox MB_ICONSTOP "请使用 64 位 Windows 10 或更高版本。" /SD IDOK
    SetErrorLevel 3
    Abort
  ${EndIf}
!ifndef LEGACY
  ${IfNot} ${AtLeastBuild} 17763
    MessageBox MB_ICONSTOP "Mobius 需要 Windows 10 1809（内部版本 17763）或更高版本。按 Win+R 输入 winver 可查看版本。" /SD IDOK
    SetErrorLevel 3
    Abort
  ${EndIf}
!endif
FunctionEnd

Function DesktopLink
  CreateShortCut "$DESKTOP\${APP}.lnk" "$INSTDIR\${APP}.exe"
FunctionEnd

Section "${APP}"
  SetShellVarContext current
  ReadRegStr $0 HKCU "${APPKEY}" "InstallLocation"
  ${If} $0 != ""
  ${AndIf} $0 != $INSTDIR
  ${AndIf} ${FileExists} "$0\${UNINSTALL}"
    MessageBox MB_ICONSTOP "已安装至 $0。更换位置前，请从 Windows 设置中卸载原版本。" /SD IDOK
    Abort
  ${EndIf}
  ${IfNot} ${FileExists} "$INSTDIR\${UNINSTALL}"
  ${AndIf} ${FileExists} "$INSTDIR\*.*"
    MessageBox MB_ICONSTOP "请选择空文件夹或已有的 ${APP} 安装目录。" /SD IDOK
    Abort
  ${EndIf}
  ; Extract beside the target, then replace in one step. A running or locked
  ; executable must keep its old bytes and its original uninstall metadata.
  ClearErrors
  SetOutPath "$INSTDIR"
  IfErrors install_failed
  SetOverwrite on
  GetTempFileName $1 "$INSTDIR"
  IfErrors install_failed
  File /oname=$1 "${SOURCE}\${APP}.exe"
  IfErrors extract_failed
  System::Call 'kernel32::MoveFileExW(w r1, w "$INSTDIR\${APP}.exe", i 0x9) i.r2'
  StrCmp $2 0 extract_failed install_ok
extract_failed:
  Delete "$1"
install_failed:
  MessageBox MB_ICONSTOP "程序未替换，请从托盘退出 ${APP}，检查磁盘空间和目录权限后重试。" /SD IDOK
  SetErrorLevel 2
  Abort
install_ok:
!ifdef LEGACY
  File "${SOURCE}\.portable"
  File "${SOURCE}\LICENSE"
  File "${SOURCE}\THIRD_PARTY_NOTICES"
  File "${SOURCE}\WORKBENCH.md"
!endif
  WriteUninstaller "$INSTDIR\${UNINSTALL}"
  WriteRegStr HKCU "${APPKEY}" "DisplayName" "${APP}"
  WriteRegStr HKCU "${APPKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${APPKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${APPKEY}" "DisplayIcon" "$INSTDIR\${APP}.exe"
  WriteRegStr HKCU "${APPKEY}" "UninstallString" '"$INSTDIR\${UNINSTALL}"'
  WriteRegDWORD HKCU "${APPKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${APPKEY}" "NoRepair" 1
  CreateShortCut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${APP}.exe"
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  ReadRegStr $0 HKCU "${APPKEY}" "InstallLocation"
  ${If} $0 != $INSTDIR
    Abort
  ${EndIf}
  ClearErrors
  Delete "$INSTDIR\${APP}.exe"
  IfErrors 0 +3
    MessageBox MB_ICONSTOP "请退出 ${APP} 后再卸载。" /SD IDOK
    Abort
!ifdef LEGACY
  Delete "$INSTDIR\.portable"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\THIRD_PARTY_NOTICES"
  Delete "$INSTDIR\WORKBENCH.md"
!endif
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$DESKTOP\${APP}.lnk"
  DeleteRegKey HKCU "${APPKEY}"
  Delete "$INSTDIR\${UNINSTALL}"
  RMDir "$INSTDIR"
SectionEnd
