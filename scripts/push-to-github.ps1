<#
.SYNOPSIS
    把本仓库推送到 GitHub，并按需创建 Release 上传插件包。

.DESCRIPTION
    - 令牌只通过参数或环境变量传入，不会写入 .git/config。
    - 自动探测本机系统代理（GitHub 在国内通常需要代理）。
    - 推送 main 与全部标签，可选调用 API 建 Release 并上传 zip。

.EXAMPLE
    $env:GITHUB_TOKEN = 'github_pat_xxx'
    pwsh -File scripts\push-to-github.ps1

.EXAMPLE
    .\scripts\push-to-github.ps1 -Token 'github_pat_xxx' -Release -Tag v1.0.0.1
#>
[CmdletBinding()]
param(
    [string]$Repo   = '',
    [string]$Token  = $env:GITHUB_TOKEN,
    [string]$Proxy  = '',
    [string]$Branch = 'main',
    [string]$Zip    = '',
    [string]$Tag    = '',
    [switch]$Release,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference    = 'SilentlyContinue'

function Write-Step($m) { Write-Host "==> $m" -ForegroundColor Cyan }
function Write-Ok($m)   { Write-Host "    $m" -ForegroundColor Green }
function Fail($m)       { Write-Host "!!  $m" -ForegroundColor Red; exit 1 }

$root = $PSScriptRoot
if (-not $root) { $root = Split-Path -Parent $MyInvocation.MyCommand.Path }
$root = Split-Path -Parent $root

# ---------- 0. 前置检查 ----------
Write-Step '检查仓库与令牌'
if (-not (Test-Path -LiteralPath (Join-Path $root '.git'))) {
    Fail "当前目录不是 git 仓库：$root"
}
if ([string]::IsNullOrWhiteSpace($Token)) {
    Fail '缺少令牌。请设置环境变量 GITHUB_TOKEN，或用 -Token 传入。'
}
if ($Token -notmatch '^(ghp_|github_pat_)') {
    Write-Host '    警告：令牌前缀不像 GitHub PAT，继续尝试。' -ForegroundColor Yellow
}
Write-Ok "仓库：$root"

# 未指定 -Repo 时沿用现有 origin，避免脚本里写死某个账号
if ([string]::IsNullOrWhiteSpace($Repo)) {
    $Repo = (& git -C $root remote get-url origin 2>$null)
    if ([string]::IsNullOrWhiteSpace($Repo)) {
        Fail '未指定 -Repo，且当前仓库没有 origin。用法：-Repo https://github.com/<用户>/<仓库>.git'
    }
    $Repo = $Repo.Trim()
    Write-Ok "沿用 origin：$Repo"
}

# ---------- 1. 代理 ----------
function Get-SystemProxy {
    try {
        $ie = Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' -ErrorAction Stop
        if ($ie.ProxyEnable -eq 1 -and $ie.ProxyServer) {
            $s = [string]$ie.ProxyServer
            if ($s -match '=') {
                # 形如 "http=127.0.0.1:7897;https=127.0.0.1:7897"
                $part = ($s -split ';' | Where-Object { $_ -match '^https?=' } | Select-Object -First 1)
                if ($part) { $s = ($part -split '=', 2)[1] }
            }
            if ($s -notmatch '^[a-z]+://') { $s = 'http://' + $s }
            return $s
        }
    } catch { }
    return ''
}

if ([string]::IsNullOrWhiteSpace($Proxy)) { $Proxy = Get-SystemProxy }
if ($Proxy) {
    Write-Step "使用代理 $Proxy"
    $hp = $Proxy -replace '^[a-z]+://', ''
    $h, $p = ($hp -split ':', 2)
    $probe = $null
    try { $probe = New-Object System.Net.Sockets.TcpClient } catch { }
    $ok = $false
    if ($probe) {
        try { $ok = $probe.ConnectAsync($h, [int]$p).Wait(1500) } catch { $ok = $false }
        $probe.Close()
    }
    if (-not $ok) {
        Write-Host "    代理端口不可达，将尝试直连（大概率失败）。" -ForegroundColor Yellow
        $Proxy = ''
    } else {
        Write-Ok '代理可用'
    }
} else {
    Write-Host '    未发现系统代理，尝试直连。' -ForegroundColor Yellow
}

# ---------- 2. 远端 ----------
Write-Step '配置远端'
$existing = @(& git -C $root remote 2>$null | ForEach-Object { $_.Trim() })
if ($existing -contains 'origin') {
    & git -C $root remote set-url origin $Repo
} else {
    & git -C $root remote add origin $Repo
}
if ($LASTEXITCODE -ne 0) { Fail '设置 remote 失败' }
Write-Ok $Repo

# ---------- 3. 推送 ----------
Write-Step "推送分支 $Branch"
$b64 = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes("x-access-token:$Token"))
$auth = "AUTHORIZATION: basic $b64"

$gitArgs = @('-C', $root)
if ($Proxy) { $gitArgs += @('-c', "http.proxy=$Proxy") }
$gitArgs += @('-c', "http.https://github.com/.extraheader=$auth")

$pushArgs = @($gitArgs)
$pushArgs += @('push', 'origin', "refs/heads/${Branch}:refs/heads/${Branch}")
if ($Force) { $pushArgs += '--force' }
& git @pushArgs
if ($LASTEXITCODE -ne 0) {
    Write-Host ''
    Write-Host '推送被拒绝。常见原因：' -ForegroundColor Yellow
    Write-Host '  · fine-grained 令牌的 Contents 权限是 Read（需改为 Read and write）'
    Write-Host '  · fine-grained 令牌的 Repository access 未包含该仓库'
    Write-Host '  · classic 令牌未勾选 repo'
    Fail '推送分支失败'
}
Write-Ok '分支已推送'

Write-Step '推送标签'
$tagPush = @($gitArgs) + @('push', 'origin', '--tags')
if ($Force) { $tagPush += '--force' }
& git @tagPush
if ($LASTEXITCODE -ne 0) { Write-Host '    标签推送失败（可能已存在），继续。' -ForegroundColor Yellow }
else { Write-Ok '标签已推送' }

# ---------- 4. 可选：Release ----------
if ($Release) {
    Write-Step '创建 Release'
    if ([string]::IsNullOrWhiteSpace($Tag)) {
        $Tag = (& git -C $root describe --tags --abbrev=0 2>$null)
        if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($Tag)) { Fail '没有可用标签，请用 -Tag 指定' }
    }
    if ([string]::IsNullOrWhiteSpace($Zip)) {
        $Zip = Join-Path $root 'dist\mn.cc.arae.BlackoutTimer.zip'
    }
    if (-not (Test-Path -LiteralPath $Zip)) { Fail "找不到插件包：$Zip（先运行 scripts\build.ps1）" }

    if ($Repo -match 'github\.com[:/]+([^/]+)/([^/.]+)') {
        $owner = $matches[1]; $name = $matches[2]
    } else {
        Fail "无法从仓库地址解析 owner/name：$Repo"
    }

    $headers = @{
        Authorization          = "Bearer $Token"
        Accept                 = 'application/vnd.github+json'
        'User-Agent'           = 'maye-blackout-timer-push'
        'X-GitHub-Api-Version' = '2022-11-28'
    }
    $relArgs = @{
        Uri         = "https://api.github.com/repos/$owner/$name/releases"
        Method      = 'Get'
        Headers     = $headers
        ErrorAction = 'Stop'
    }
    if ($Proxy) { $relArgs['Proxy'] = $Proxy }
    $rels = Invoke-RestMethod @relArgs
    $cur = $rels | Where-Object { $_.tag_name -eq $Tag } | Select-Object -First 1

    if ($cur) {
        Write-Ok "Release $Tag 已存在，复用（id=$($cur.id)）"
    } else {
        $body = @{
            tag_name   = $Tag
            name       = "MayeNano Blackout Timer $Tag"
            body       = "安装：下载 ``mn.cc.arae.BlackoutTimer.zip``，解压到 ``<MayeNano 安装目录>\plugin\``，重启宿主并在设置中启用插件。详见 README。"
            draft      = $false
            prerelease = $false
        } | ConvertTo-Json -Depth 3
        $newArgs = @{
            Uri         = "https://api.github.com/repos/$owner/$name/releases"
            Method      = 'Post'
            Headers     = $headers
            Body        = ([Text.Encoding]::UTF8.GetBytes($body))
            ContentType = 'application/json; charset=utf-8'
            ErrorAction = 'Stop'
        }
        if ($Proxy) { $newArgs['Proxy'] = $Proxy }
        $cur = Invoke-RestMethod @newArgs
        Write-Ok "已创建 Release $Tag"
    }

    $fileName = Split-Path -Leaf $Zip
    $already = $cur.assets | Where-Object { $_.name -eq $fileName } | Select-Object -First 1
    if ($already) {
        Write-Ok "$fileName 已存在，跳过上传（如需替换请先在网页删除）"
    } else {
        $upload = ($cur.upload_url -replace '\{.*$', '') + '?name=' + [uri]::EscapeDataString($fileName)
        $upArgs = @{
            Uri         = $upload
            Method      = 'Post'
            Headers     = $headers
            InFile      = $Zip
            ContentType = 'application/zip'
            ErrorAction = 'Stop'
            TimeoutSec  = 600
        }
        if ($Proxy) { $upArgs['Proxy'] = $Proxy }
        $asset = Invoke-RestMethod @upArgs
        Write-Ok ("已上传 {0}（{1:N1} MB）" -f $asset.name, ($asset.size / 1MB))
    }
    Write-Ok "下载页：https://github.com/$owner/$name/releases/tag/$Tag"
}

Write-Host ''
Write-Host "完成：$Repo" -ForegroundColor Green
