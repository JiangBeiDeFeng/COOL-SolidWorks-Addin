@echo off
title 更新 COOL 插件到 v2.0
echo ====================================================
echo   正在准备更新 COOL 插件到 v2.0 ...
echo ====================================================
echo.
if not exist "%~dp0bin\_staging\COOL.dll" (
    echo [提示] 已经是最新版本，无需重复更新！
    pause
    exit /b 0
)

:WAIT_LOOP
copy /Y "%~dp0bin\_staging\COOL.dll" "%~dp0bin\COOL.dll" >nul 2>&1
if %errorlevel% neq 0 (
    echo [等待中] 检测到 SolidWorks 仍在运行或正在后台退出，请先关闭 SolidWorks ...
    timeout /t 2 /nobreak >nul
    goto WAIT_LOOP
)

del /Q "%~dp0bin\_staging\COOL.dll" >nul 2>&1
echo.
echo ====================================================
echo   [成功] COOL 插件已彻底更新到 v2.0！
echo   现在请重新打开 SolidWorks 2021：
echo   确认右侧 COOL 面板标题小字变为【v2.0】即可扫描！
echo ====================================================
echo.
pause