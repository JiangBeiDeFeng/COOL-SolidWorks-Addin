@echo off
title COOL SolidWorks 插件卸载程序

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo 正在请求管理员权限...
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b 0
)

for %%I in ("%~dp0..") do set "ROOT=%%~fI"
set "DLL_PATH=%ROOT%\bin\COOL.dll"
set "REGASM=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe"

echo ====================================================
echo   正在卸载 COOL SolidWorks 插件...
echo ====================================================
echo.

if exist "%DLL_PATH%" (
    "%REGASM%" /u "%DLL_PATH%" >nul 2>&1
)

reg delete "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /f >nul 2>&1
reg delete "HKCU\Software\SolidWorks\AddInsStartup\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /f >nul 2>&1
reg delete "HKCR\CLSID\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /f >nul 2>&1

echo.
echo ====================================================
echo   [成功] COOL 插件已从 SolidWorks 彻底卸载。
echo ====================================================
echo.
pause