param(
    [string]$SolidWorksDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "src"
$bin = Join-Path $root "bin"
$staging = Join-Path $bin "_staging"
New-Item -ItemType Directory -Force -Path $bin | Out-Null
New-Item -ItemType Directory -Force -Path $staging | Out-Null

# 1. Locate SolidWorks Interop DLLs if not already in bin\
$interops = @(
    "SolidWorks.Interop.sldworks.dll",
    "SolidWorks.Interop.swconst.dll",
    "SolidWorks.Interop.swpublished.dll"
)

$needCopy = $false
foreach ($dll in $interops) {
    if (-not (Test-Path (Join-Path $bin $dll))) { $needCopy = $true; break }
}

if ($needCopy) {
    $candidates = @()
    if ($SolidWorksDir) { $candidates += $SolidWorksDir }
    $candidates += @(
        "C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS",
        "D:\SOLIDWORKS Corp\SOLIDWORKS",
        "D:\SolideWroks\SOLIDWORKS",
        "D:\Program Files\SOLIDWORKS Corp\SOLIDWORKS"
    )
    # Also probe registry for SolidWorks install path
    foreach ($ver in @("2025","2024","2023","2022","2021","2020")) {
        $regPath = "HKLM:\SOFTWARE\SolidWorks\SOLIDWORKS $ver\Setup"
        if (Test-Path $regPath) {
            $loc = (Get-ItemProperty -Path $regPath -ErrorAction SilentlyContinue).'SolidWorks Folder'
            if ($loc) { $candidates = @($loc) + $candidates }
        }
    }

    $foundDir = $null
    foreach ($dir in $candidates) {
        if ($dir -and (Test-Path (Join-Path $dir "SolidWorks.Interop.sldworks.dll"))) {
            $foundDir = $dir
            break
        }
        $apiDir = if ($dir) { Join-Path $dir "api\redist" } else { "" }
        if ($apiDir -and (Test-Path (Join-Path $apiDir "SolidWorks.Interop.sldworks.dll"))) {
            $foundDir = $apiDir
            break
        }
    }

    if (-not $foundDir) {
        throw "未找到 SolidWorks.Interop.*.dll，请通过参数指定 SolidWorks 安装目录：.\build.ps1 -SolidWorksDir 'C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS'"
    }

    Write-Host "从 [$foundDir] 复制 SolidWorks Interop 引用库..." -ForegroundColor Cyan
    foreach ($dll in $interops) {
        Copy-Item -Path (Join-Path $foundDir $dll) -Destination (Join-Path $bin $dll) -Force
    }
}

# 2. Compile with built-in 64-bit .NET Framework 4.x csc.exe (zero VS dependency)
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "未找到 64 位 .NET 编译器：$csc"
}

$outDll = Join-Path $staging "COOL.dll"
$csFiles = @(
    "AssemblyInfo.cs",
    "Models.cs",
    "ScannerEngine.cs",
    "ProjectBomEngine.cs",
    "XlsxExporter.cs",
    "DrawingAndExportEngine.cs",
    "CoolTaskPaneControl.cs",
    "CoolAddin.cs"
) | ForEach-Object { Join-Path $src $_ }

Write-Host "正在编译 COOL (x64)..." -ForegroundColor Cyan
& $csc /nologo /target:library /platform:x64 /optimize+ /utf8output `
    /out:$outDll `
    /r:"$(Join-Path $bin 'SolidWorks.Interop.sldworks.dll')" `
    /r:"$(Join-Path $bin 'SolidWorks.Interop.swconst.dll')" `
    /r:"$(Join-Path $bin 'SolidWorks.Interop.swpublished.dll')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.Xml.dll /r:System.IO.Compression.dll /r:Microsoft.CSharp.dll `
    @csFiles

if ($LASTEXITCODE -ne 0) {
    throw "编译失败（退出码 $LASTEXITCODE）"
}

# Verify Assembly manifest name == COOL
$an = [System.Reflection.AssemblyName]::GetAssemblyName($outDll)
if ($an.Name -ne "COOL") {
    throw "程序集名称校验失败：$($an.FullName)"
}
Write-Host "编译成功：$($an.FullName) ($((Get-Item $outDll).Length) bytes)" -ForegroundColor Green

# 3. Deploy to bin\COOL.dll (or leave in _staging if SolidWorks is currently open)
$targetDll = Join-Path $bin "COOL.dll"
try {
    Copy-Item -Path $outDll -Destination $targetDll -Force -ErrorAction Stop
    Remove-Item -Path $outDll -Force -ErrorAction SilentlyContinue
    Write-Host "已部署至：$targetDll" -ForegroundColor Green
} catch {
    Write-Host "SolidWorks 正在运行，新版本已暂存至 $outDll；请关闭 SolidWorks 后运行 双击更新COOL(先关SW).bat 完成替换。" -ForegroundColor Yellow
}
