@echo off
title COOL SolidWorks 插件一键安装 / 更新程序

net session >nul 2>&1
if %errorlevel% neq 0 (
    echo 正在请求管理员权限...
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b 0
)

for %%I in ("%~dp0..") do set "ROOT=%%~fI"
set "BIN_DIR=%ROOT%\bin"
set "DLL_PATH=%BIN_DIR%\COOL.dll"
set "STAGING_DLL=%BIN_DIR%\_staging\COOL.dll"
set "REGASM=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\RegAsm.exe"

echo ====================================================
echo   COOL v2.0 - SolidWorks 64位插件 一键安装程序
echo ====================================================
echo.

echo [1/4] 正在解除 Windows 下载文件安全拦截...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -Path '%ROOT%' -Recurse -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue"

if exist "%STAGING_DLL%" (
    echo [部署] 检测到待更新版本，正在部署到 bin\COOL.dll ...
    :WAIT_DEPLOY
    copy /Y "%STAGING_DLL%" "%DLL_PATH%" >nul 2>&1
    if %errorlevel% neq 0 (
        echo [等待中] 检测到 SolidWorks 正在运行，请先关闭 SolidWorks，程序将自动继续...
        timeout /t 2 /nobreak >nul
        goto WAIT_DEPLOY
    )
    del /Q "%STAGING_DLL%" >nul 2>&1
)

if not exist "%DLL_PATH%" (
    echo [错误] 找不到主程序：%DLL_PATH%
    echo 请先运行 scripts\build.ps1 编译后再安装。
    pause
    exit /b 1
)

echo [2/4] 正在同步图标与本机 SolidWorks 引用库...
if exist "%ROOT%\assets\icons" (
    if not exist "%BIN_DIR%\icons" mkdir "%BIN_DIR%\icons"
    copy /Y "%ROOT%\assets\icons\*" "%BIN_DIR%\icons\" >nul 2>&1
)
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$bin = '%BIN_DIR%'; $dlls = @('SolidWorks.Interop.sldworks.dll','SolidWorks.Interop.swconst.dll','SolidWorks.Interop.swpublished.dll');" ^
  "$need = $false; foreach($d in $dlls){ if(!(Test-Path (Join-Path $bin $d))){ $need=$true } };" ^
  "if($need){" ^
  "  $cands = @('C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS','D:\SOLIDWORKS Corp\SOLIDWORKS','D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS','D:\SolideWroks\SOLIDWORKS');" ^
  "  foreach($v in @('2025','2024','2023','2022','2021','2020')){ $rp = 'HKLM:\SOFTWARE\SolidWorks\SOLIDWORKS ' + $v + '\Setup'; if(Test-Path $rp){ $loc = (Get-ItemProperty $rp -EA SilentlyContinue).'SolidWorks Folder'; if($loc){ $cands = @($loc) + $cands } } };" ^
  "  $found = $null; foreach($dir in $cands){ if($dir -and (Test-Path (Join-Path $dir 'SolidWorks.Interop.sldworks.dll'))){ $found=$dir; break }; $api = if($dir){ Join-Path $dir 'api\redist' } else { '' }; if($api -and (Test-Path (Join-Path $api 'SolidWorks.Interop.sldworks.dll'))){ $found=$api; break } };" ^
  "  if($found){ Write-Host ('  已定位本机 SolidWorks 库：' + $found); foreach($d in $dlls){ Copy-Item (Join-Path $found $d) (Join-Path $bin $d) -Force } } else { Write-Host '  [提示] 未自动定位到 Interop 目录，将尝试直接使用系统 GAC 注册...' }" ^
  "}"

echo [3/4] 正在注册 64 位 COM 组件...
"%REGASM%" /codebase "%DLL_PATH%"
if %errorlevel% neq 0 (
    echo.
    echo [失败] COM 注册失败！请确认：
    echo   1. 已完全关闭 SolidWorks；
    echo   2. 压缩包已完整解压到本地固定磁盘（不要在压缩软件里直接双击运行）；
    echo   3. 若使用 SolidWorks 2022~2025，请先运行 scripts\build.ps1 重新编译后再安装。
    pause
    exit /b 1
)

echo [4/4] 正在写入 SolidWorks 自动加载注册表项...
reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /ve /t REG_DWORD /d 1 /f >nul
reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /v "Title" /t REG_SZ /d "COOL" /f >nul
reg add "HKLM\SOFTWARE\SolidWorks\Addins\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /v "Description" /t REG_SZ /d "COOL 加工件智能出图与全项目BOM检索插件" /f >nul
reg add "HKCU\Software\SolidWorks\AddInsStartup\{C0012026-4A7E-4D8B-9F1A-8E5D3B2C1A01}" /ve /t REG_DWORD /d 1 /f >nul

echo.
echo ====================================================
echo   [成功] COOL v2.0 插件已安装完成！
echo   请重新打开 SolidWorks：
echo     1. 右侧任务窗格出现蓝色 [C] 图标（COOL 面板）
echo     2. 顶部命令栏出现 [COOL] 工具栏
echo   重要：安装后请勿移动或删除本文件夹！
echo ====================================================
echo.
pause