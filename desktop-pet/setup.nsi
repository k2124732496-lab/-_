; 小丝侑单用户离线安装器。只管理程序、专属快捷方式与卸载登记。
Unicode true
RequestExecutionLevel user
ManifestSupportedOS all
!include "MUI2.nsh"
!include "x64.nsh"
!include "WinVer.nsh"

!define PRODUCT "小丝侑桌面宠物"
!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\XiaosiyouDesktop"
Name "${PRODUCT}"
!ifndef RELEASE_DIR
!define RELEASE_DIR "dist"
!endif
OutFile "${RELEASE_DIR}\Xiaosiyou-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\Xiaosiyou"
InstallDirRegKey HKCU "${ARP}" "InstallLocation"
SetCompressor /SOLID lzma
!define MUI_ICON "Xiaosiyou.ico"
!define MUI_UNICON "Xiaosiyou.ico"
!define MUI_ABORTWARNING
!define MUI_DIRECTORYPAGE_TEXT_TOP "请选择当前用户可写的安装目录。程序可离线安装，聊天功能需自行配置 API。个人数据保存在安装目录的 Data 文件夹中，卸载时保留。"
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\Xiaosiyou.exe"
!define MUI_FINISHPAGE_RUN_TEXT "启动小丝侑"
!insertmacro MUI_PAGE_FINISH
!define MUI_UNCONFIRMPAGE_TEXT_TOP "请先从托盘退出小丝侑。卸载会移除程序与快捷方式，保留 Data 内的聊天记录、人设与 API 配置。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
    ${IfNot} ${RunningX64}
    ${OrIfNot} ${AtLeastBuild} 18362
        MessageBox MB_ICONSTOP "需要 64 位 Windows 10 1903 或更新版本。" /SD IDOK
        Abort
    ${EndIf}
FunctionEnd

Section "小丝侑"
    ReadRegStr $0 HKCU "${ARP}" "InstallLocation"
    ${If} $0 != ""
    ${AndIf} $0 != $INSTDIR
        MessageBox MB_ICONSTOP "已安装到 $0。更换目录前请先卸载旧版本。" /SD IDOK
        Abort
    ${EndIf}
    ${If} $0 == ""
        IfFileExists "$INSTDIR\Xiaosiyou.exe" occupied
        IfFileExists "$INSTDIR\Uninstall.exe" occupied
        IfFileExists "$DESKTOP\${PRODUCT}.lnk" occupied
        IfFileExists "$SMPROGRAMS\${PRODUCT}.lnk" occupied
        Goto available
        occupied:
            MessageBox MB_ICONSTOP "已有同名程序、卸载器或快捷方式。请检查目标目录和快捷方式，避免覆盖。" /SD IDOK
            Abort
        available:
    ${EndIf}
    SetOutPath "$INSTDIR"
    ; 只检查目标文件的写入占用，不触碰正在运行的便携版或用户数据。
    checkApp:
        IfFileExists "$INSTDIR\Xiaosiyou.exe" 0 installApp
        System::Call 'kernel32::CreateFileW(w "$INSTDIR\Xiaosiyou.exe", i 0x40000000, i 0, p 0, i 3, i 0, p 0) p.r1'
        StrCmp $1 -1 busyApp
        System::Call 'kernel32::CloseHandle(p r1)'
        Goto installApp
    busyApp:
        MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "程序正在运行或目录不可写。请从托盘退出小丝侑，确认写入权限后重试。" /SD IDCANCEL IDRETRY checkApp
        Abort
    installApp:
    File "${RELEASE_DIR}\Xiaosiyou.exe"
    ClearErrors
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    IfErrors failed
    WriteRegStr HKCU "${ARP}" "DisplayName" "${PRODUCT}"
    WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\Xiaosiyou.exe"
    WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegDWORD HKCU "${ARP}" "NoModify" 1
    WriteRegDWORD HKCU "${ARP}" "NoRepair" 1
    CreateShortcut "$SMPROGRAMS\${PRODUCT}.lnk" "$INSTDIR\Xiaosiyou.exe"
    CreateShortcut "$DESKTOP\${PRODUCT}.lnk" "$INSTDIR\Xiaosiyou.exe"
    IfErrors failed done
    failed:
        MessageBox MB_ICONSTOP "无法完成卸载登记或创建快捷方式，请检查目录写入权限。" /SD IDOK
        Abort
    done:
SectionEnd

Section "Uninstall"
    ReadRegStr $0 HKCU "${ARP}" "InstallLocation"
    ${If} $0 != $INSTDIR
        MessageBox MB_ICONSTOP "请从原安装目录运行卸载程序。" /SD IDOK
        Abort
    ${EndIf}
    retry:
        ClearErrors
        Delete "$INSTDIR\Xiaosiyou.exe"
        IfErrors 0 removed
        MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "请从托盘退出小丝侑后重试。" /SD IDCANCEL IDRETRY retry
        Abort
    removed:
    Delete "$DESKTOP\${PRODUCT}.lnk"
    Delete "$SMPROGRAMS\${PRODUCT}.lnk"
    DeleteRegKey HKCU "${ARP}"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"
SectionEnd
