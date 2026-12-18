@echo off
setlocal EnableExtensions DisableDelayedExpansion
"%SystemRoot%\System32\chcp.com" 65001 >nul
echo Mobius 3.1.1 x64
ver
set "rc=3"
if not exist "%SystemRoot%\SysWOW64\kernel32.dll" goto unsupported
set "build=0"
for /f "tokens=3 delims=." %%B in ('ver') do set "build=%%B"
if %build% LSS 17763 goto unsupported
set "rc=2"
for %%F in (Mobius.exe Mobius.dll Mobius.Core.dll hostfxr.dll coreclr.dll WebView2Loader.dll engine\mihomo.exe engine\presets.json) do if not exist "%~dp0%%F" goto missing
echo 正在检查主窗口、内置网关、管理页和快捷面板，请稍候…
set "MAGPIE_PARTNERS=off"
set "MAGPIE_NO_ACCOUNTS=1"
set "MAGPIE_NO_INSTALL=1"
set "DOTNET_DISABLE_GUI_ERRORS=1"
"%~dp0Mobius.exe" --self-test
set "rc=%errorlevel%"
if "%rc%"=="0" echo 自检通过。请从托盘退出旧版，再打开本文件夹内的 Mobius.exe。
if "%rc%"=="3" goto unsupported
if "%rc%"=="10" echo 主窗口或预设加载失败，请重新完整解压。
if "%rc%"=="11" echo 管理页无法载入，请更新 WebView2 运行时。
if "%rc%"=="12" echo 线路组件或许可文件校验失败，请重新获取完整压缩包。
if "%rc%"=="13" echo 网页数据目录异常，请检查 WebView2 的用户目录配置。
if "%rc%"=="14" echo 本机网关或端口初始化失败，请退出其他 Mobius 进程并检查本机回环连接。
if "%rc%"=="15" echo 快捷面板或端口检查失败，请更新 WebView2 后重试。
if "%rc%"=="16" echo 找不到 WebView2 运行时，请安装或修复 Microsoft Edge WebView2 Runtime。
if "%rc%"=="17" echo WebView2 初始化失败，请检查用户目录写入权限或修复运行时。
if "%rc%"=="18" echo 无法使用临时目录，请检查 TEMP 目录权限和剩余磁盘空间。
goto finish
:unsupported
echo 需要 Windows 10 1809 或更新版本，内部版本至少 17763，支持 x64 应用。
goto finish
:missing
echo 组件不完整。请先右键 ZIP 选择全部提取，再到解压后的文件夹运行。
:finish
echo 自检代码 %rc%
if not "%rc%"=="0" echo 请记录上方 Windows 版本与自检代码，参阅使用说明.txt。
if /i not "%~1"=="--no-pause" pause
exit /b %rc%
