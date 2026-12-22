# ═══════════════════════════════════════════════════════════
#  运维总管 OpsMaster 网页版 · 启动器
#  1. 未提权时自动请求管理员（共享/修复/驱动等需要）
#  2. 后台启动本地服务（仅 127.0.0.1）
#  3. 用 Edge 应用窗口打开界面
# ═══════════════════════════════════════════════════════════
param(
    [int]$Port = 17866,
    [switch]$NoBrowser
)

$ErrorActionPreference = 'Stop'
$webRoot = Split-Path -Parent $PSScriptRoot
$projectDir = Split-Path -Parent $webRoot
$logDir = Join-Path $projectDir 'logs\web'
if (-not (Test-Path $logDir)) { New-Item -ItemType Directory -Force -Path $logDir | Out-Null }
$pidFile = Join-Path $logDir 'server.pid'

function Test-AdminNow {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    $pr = New-Object Security.Principal.WindowsPrincipal($id)
    return $pr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-AdminNow)) {
    Write-Host '需要管理员权限（共享、日志、驱动等操作），正在请求提权…' -ForegroundColor Yellow
    $argsList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Port', $Port)
    if ($NoBrowser) { $argsList += '-NoBrowser' }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $argsList | Out-Null
    exit
}

function Test-PortOpen([int]$p) {
    try {
        $c = New-Object Net.Sockets.TcpClient
        $ar = $c.BeginConnect('127.0.0.1', $p, $null, $null)
        $ok = $ar.AsyncWaitHandle.WaitOne(400, $false)
        if ($ok) { try { $c.EndConnect($ar) } catch { $ok = $false } }
        $c.Close()
        return $ok
    } catch { return $false }
}

if (-not (Test-PortOpen $Port)) {
    $server = Join-Path $PSScriptRoot 'Server.ps1'
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$server`"", '-Port', $Port)
    Start-Process powershell.exe -ArgumentList $argList -WindowStyle Hidden | Out-Null
    Write-Host "正在启动本地服务（端口 $Port）…" -ForegroundColor Cyan
    $ready = $false
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 250
        if (Test-PortOpen $Port) { $ready = $true; break }
    }
    if (-not $ready) {
        Write-Host '服务启动失败，请查看 logs\web\server.log' -ForegroundColor Red
        Start-Sleep -Seconds 4
        exit 1
    }
} else {
    Write-Host "服务已在运行（端口 $Port）" -ForegroundColor DarkGray
}

Write-Host '运维总管 OpsMaster 网页版已就绪：' -ForegroundColor Green
Write-Host "  http://127.0.0.1:$Port/" -ForegroundColor Cyan

if ($NoBrowser) { exit 0 }

# 读取本次启动生成的本机会话令牌（服务已在运行时直接读文件）
$keyFile = Join-Path $logDir 'session.key'
$sessionKey = ''
for ($i = 0; $i -lt 30; $i++) {
    if (Test-Path $keyFile) {
        try { $sessionKey = ([IO.File]::ReadAllText($keyFile)).Trim() } catch { $sessionKey = '' }
    }
    if ($sessionKey) { break }
    Start-Sleep -Milliseconds 200
}
if (-not $sessionKey) {
    Write-Host '未能读取会话令牌（logs\web\session.key），将直接打开首页（会显示令牌提示页）' -ForegroundColor Yellow
}

$url = "http://127.0.0.1:$Port/"
if ($sessionKey) {
    $url = "http://127.0.0.1:$Port/?key=$sessionKey"
    Write-Host "  会话令牌：$sessionKey" -ForegroundColor DarkGray
}
$edge = @(
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe",
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if ($edge) {
    Start-Process -FilePath $edge -ArgumentList @("--app=$url", '--window-size=1500,940', '--window-position=80,40') | Out-Null
} else {
    Start-Process $url | Out-Null
}

Start-Sleep -Milliseconds 600
exit 0
