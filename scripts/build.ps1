#Requires -Version 5.1
<#
.SYNOPSIS
    一键构建 MayeNano「黑屏与定时电源」插件（payload + DLL + 插件目录 + zip）。

.EXAMPLE
    pwsh -File scripts\build.ps1

.EXAMPLE
    pwsh -File scripts\build.ps1 -MingwBin "C:\msys64\mingw64\bin"
#>
param(
    [string]$Configuration = 'Release',
    [string]$MingwBin = '',
    [switch]$SkipPayload,
    [switch]$SkipDll
)

$ErrorActionPreference = 'Stop'
$ProgressPreference    = 'SilentlyContinue'

$root        = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$pluginDir   = Join-Path $root 'src\MayeNanoPlugin'
$appProj     = Join-Path $root 'src\BlackoutTimer\BlackoutTimer.csproj'
$appBin      = Join-Path $root "src\BlackoutTimer\bin\$Configuration\net8.0-windows10.0.19041.0\win-x64"
$distDir     = Join-Path $root 'dist\mn.cc.arae.BlackoutTimer'
$distPayload = Join-Path $distDir 'payload'
$distZip     = Join-Path $root 'dist\mn.cc.arae.BlackoutTimer.zip'
$buildDir    = Join-Path $root 'build'

function Write-Step($text) { Write-Host "`n==> $text" -ForegroundColor Cyan }

# ---------------------------------------------------------------- payload
if (-not $SkipPayload) {
    Write-Step "构建 payload（.NET 8 + WinUI 3）"
    & dotnet build $appProj -c $Configuration -v minimal
    if ($LASTEXITCODE -ne 0) { throw "payload 构建失败（dotnet 退出码 $LASTEXITCODE）" }
}
if (-not (Test-Path -LiteralPath (Join-Path $appBin 'BlackoutTimer.exe'))) {
    throw "找不到 payload 输出：$appBin。请先去掉 -SkipPayload 重新构建。"
}

# ---------------------------------------------------------------- DLL
# DLL 先产出到 build\，避免和后面「清空并重建 dist」互相覆盖
$dllOut = Join-Path $buildDir 'mn.cc.arae.BlackoutTimer.dll'
if (-not $SkipDll) {
    Write-Step "构建插件 DLL（C++17）"

    $gpp = $null
    if ($MingwBin) {
        $candidate = Join-Path $MingwBin 'g++.exe'
        if (Test-Path -LiteralPath $candidate) { $gpp = $candidate }
    }
    if (-not $gpp) {
        $cmd = Get-Command g++ -ErrorAction SilentlyContinue
        if ($cmd) { $gpp = $cmd.Source }
    }
    if (-not $gpp) {
        throw "找不到 g++。请安装 MinGW-w64 并加入 PATH，或用 -MingwBin 指定其 bin 目录。"
    }
    Write-Host "编译器：$gpp"

    New-Item -ItemType Directory -Force -Path $buildDir | Out-Null
    Push-Location $pluginDir
    try {
        & $gpp -std=c++17 -O2 -DUNICODE -D_UNICODE -shared `
            -static -static-libgcc -static-libstdc++ -Wall `
            -I. -I.. `
            p_BlackoutTimer.cpp `
            src\ConfigStore.cpp src\ProcessRunner.cpp src\PluginCore.cpp src\SearchCommands.cpp `
            -o $dllOut `
            -lshell32 -ladvapi32 -luser32 -lole32
        if ($LASTEXITCODE -ne 0) { throw "DLL 构建失败（g++ 退出码 $LASTEXITCODE）" }
    }
    finally {
        Pop-Location
    }
}
if (-not (Test-Path -LiteralPath $dllOut)) {
    throw "找不到 DLL：$dllOut。请先去掉 -SkipDll 重新构建。"
}

# ---------------------------------------------------------------- 组装插件目录
Write-Step "组装插件目录"
if (Test-Path -LiteralPath $distDir) { Remove-Item -LiteralPath $distDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $distPayload | Out-Null

Copy-Item -LiteralPath (Join-Path $pluginDir 'plugin.manifest.json') -Destination $distDir -Force
Copy-Item -LiteralPath (Join-Path $pluginDir 'icon.png')             -Destination $distDir -Force
Copy-Item -LiteralPath (Join-Path $pluginDir 'README.md')            -Destination $distDir -Force
Copy-Item -LiteralPath $dllOut                                       -Destination $distDir -Force

# payload 运行时文件（跳过调试符号与构建中间产物）
Get-ChildItem -LiteralPath $appBin -File |
    Where-Object { $_.Extension -ne '.pdb' } |
    ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $distPayload -Force }

# ---------------------------------------------------------------- 打包
Write-Step "打包 zip"
if (Test-Path -LiteralPath $distZip) { Remove-Item -LiteralPath $distZip -Force }
Compress-Archive -Path (Join-Path $distDir '*') -DestinationPath $distZip -Force

$size = [Math]::Round((Get-Item -LiteralPath $distZip).Length / 1MB, 2)
Write-Host ""
Write-Host "完成：" -ForegroundColor Green
Write-Host "  插件目录  $distDir"
Write-Host "  压缩包    $distZip ($size MB)"
Write-Host ""
Write-Host "把 dist\mn.cc.arae.BlackoutTimer 整个目录复制到 <MayeNano>\plugin\ 下即可。"
