@echo off
title COOL SolidWorks 2021 插件安装程序
echo ====================================================
echo   COOL - SolidWorks 2021 加工件智能出图插件 安装程序
echo ====================================================
echo.

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [错误] 需要管理员权限才能注册 SolidWorks 插件！
    echo 请关闭本窗口，右键点击本文件 -^> 选择【以管理员身份运行】。
    echo.
    pause
    exit /b 1
)

set "DLL_PATH=%~dp0bin\COOL.dll"
set "REGASM=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe"

if not exist "%DLL_PATH%" (
    echo [错误] 找不到文件：%DLL_PATH%
    pause
    exit /b 1
)

echo 正在注册 COM 组件与 SolidWorks 插件项...
"%REGASM%" /codebase "%DLL_PATH%"
if %errorlevel% neq 0 (
    echo.
    echo [失败] RegAsm 注册返回错误，请确保已关闭 SolidWorks 后重试。
    pause
    exit /b 1
)

reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /ve /t REG_DWORD /d 1 /f >nul
reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /v "Title" /t REG_SZ /d "COOL" /f >nul
reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /v "Description" /t REG_SZ /d "COOL 加工件智能扫描、钣金1:1 DXF、机加STEP与自动标注出图插件" /f >nul
reg add "HKCU\Software\SolidWorks\AddInsStartup\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /ve /t REG_DWORD /d 1 /f >nul

echo.
echo ====================================================
echo   [成功] COOL 插件已安装并设为随 SolidWorks 自动启动！
echo   请重新打开 SolidWorks 2021：
echo     1. 右侧任务窗格会出现蓝色 [C] 图标（COOL 面板）
echo     2. 顶部菜单和标签栏会出现 [COOL] 工具栏
echo   注意：请勿移动或删除本文件夹中的 bin\COOL.dll
echo ====================================================
echo.
pause