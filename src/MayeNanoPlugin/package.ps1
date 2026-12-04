$ErrorActionPreference = 'Stop'

$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $srcDir '..\..')).Path
$installedDir = Join-Path $repoRoot 'plugin\mn.cc.arae.BlackoutTimer'
$dll = Join-Path $installedDir 'mn.cc.arae.BlackoutTimer.dll'
$payload = Join-Path $installedDir 'payload\BlackoutTimer.exe'

if (-not (Test-Path -LiteralPath $dll)) {
    throw "DLL not found: $dll. Build BlackoutTimerPlugin.vcxproj first."
}
if (-not (Test-Path -LiteralPath $payload)) {
    throw "Payload not found: $payload."
}

$zip = Join-Path $repoRoot 'mn.cc.arae.BlackoutTimer.zip'
if (Test-Path -LiteralPath $zip) {
    Remove-Item -LiteralPath $zip -Force
}
Compress-Archive -Path (Join-Path $installedDir '*') -DestinationPath $zip -Force

Write-Host "Plugin packaged: $zip"
