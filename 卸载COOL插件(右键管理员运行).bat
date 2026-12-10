@echo off
title COOL SolidWorks 2021 插件卸载程序
echo ====================================================
echo   COOL - SolidWorks 2021 插件 卸载程序
echo ====================================================
echo.

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [错误] 请关闭本窗口，右键点击本文件 -^> 选择【以管理员身份运行】。
    echo.
    pause
    exit /b 1
)

set "DLL_PATH=%~dp0bin\COOL.dll"
set "REGASM=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe"

if exist "%DLL_PATH%" (
    "%REGASM%" /unregister "%DLL_PATH%"
)

reg delete "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /f >nul 2>&1
reg delete "HKCU\Software\SolidWorks\AddInsStartup\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /f >nul 2>&1

echo.
echo [成功] COOL 插件已彻底从 SolidWorks 卸载干净！
echo.
pause