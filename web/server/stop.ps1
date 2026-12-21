# ═══════════════════════════════════════════════════════════
#  运维总管 OpsMaster 网页版 · 停止本地服务
# ═══════════════════════════════════════════════════════════
$ErrorActionPreference = 'Continue'
$webRoot = Split-Path -Parent $PSScriptRoot
$projectDir = Split-Path -Parent $webRoot
$pidFile = Join-Path $projectDir 'logs\web\server.pid'

# 服务以管理员身份运行，停止时同样需要管理员权限
$wid = [Security.Principal.WindowsIdentity]::GetCurrent()
$wpr = New-Object Security.Principal.WindowsPrincipal($wid)
if (-not $wpr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell.exe -Verb RunAs -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"") | Out-Null
    exit
}

$stopped = $false
if (Test-Path $pidFile) {
    $serverPid = 0
    [void][int]::TryParse(([IO.File]::ReadAllText($pidFile)).Trim(), [ref]$serverPid)
    if ($serverPid -gt 0) {
        $p = Get-Process -Id $serverPid -ErrorAction SilentlyContinue
        if ($p) {
            try {
                Stop-Process -Id $serverPid -Force -ErrorAction Stop
                Write-Host "已停止本地服务（PID $serverPid）" -ForegroundColor Green
                $stopped = $true
            } catch {
                Write-Host "停止失败：$($_.Exception.Message)" -ForegroundColor Red
            }
        }
    }
    Remove-Item $pidFile -Force -ErrorAction SilentlyContinue
}

if (-not $stopped) {
    # 兜底：找监听 Commands 行含 Server.ps1 的进程
    $targets = Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match '-File .*server\.ps1' }
    foreach ($t in $targets) {
        try { Stop-Process -Id $t.ProcessId -Force -ErrorAction Stop; Write-Host "已停止 PID $($t.ProcessId)" -ForegroundColor Green; $stopped = $true } catch { }
    }
}

if (-not $stopped) { Write-Host '没有在运行的服务进程' -ForegroundColor DarkGray }
Start-Sleep -Milliseconds 800
