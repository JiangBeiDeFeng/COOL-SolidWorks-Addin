@echo off
title COOL SolidWorks 插件安装 / 更新程序

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo 正在请求管理员权限...
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b 0
)

for %%I in ("%~dp0..") do set "ROOT=%%~fI"
set "DLL_PATH=%ROOT%\bin\COOL.dll"
set "STAGING_DLL=%ROOT%\bin\_staging\COOL.dll"
set "REGASM=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe"

echo ====================================================
echo   COOL - SolidWorks 64位插件 安装 / 更新程序
echo ====================================================
echo.

if exist "%STAGING_DLL%" (
    echo 检测到待更新版本，正在部署到 bin\COOL.dll ...
    :WAIT_DEPLOY
    copy /Y "%STAGING_DLL%" "%DLL_PATH%" >nul 2>&1
    if %errorlevel% neq 0 (
        echo [等待中] 请先关闭 SolidWorks，程序将自动继续...
        timeout /t 2 /nobreak >nul
        goto WAIT_DEPLOY
    )
    del /Q "%STAGING_DLL%" >nul 2>&1
)

if not exist "%DLL_PATH%" (
    echo [错误] 找不到文件：%DLL_PATH%
    echo 如果是从源码下载，请先运行 scripts\build.ps1 编译后再安装。
    pause
    exit /b 1
)

echo 正在注册 COM 组件与 SolidWorks 插件...
"%REGASM%" /codebase "%DLL_PATH%"
if %errorlevel% neq 0 (
    echo [失败] RegAsm 注册失败，请确保已关闭 SolidWorks 后重试。
    pause
    exit /b 1
)

reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /ve /t REG_DWORD /d 1 /f >nul
reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /v "Title" /t REG_SZ /d "COOL" /f >nul
reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /v "Description" /t REG_SZ /d "COOL 加工件智能出图与全项目BOM检索插件" /f >nul
reg add "HKCU\Software\SolidWorks\AddInsStartup\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /ve /t REG_DWORD /d 1 /f >nul

echo.
echo ====================================================
echo   [成功] COOL 插件已安装并设为随 SolidWorks 自动启动！
echo   重新打开 SolidWorks 即可在右侧面板与顶部工具栏使用。
echo ====================================================
echo.
pause