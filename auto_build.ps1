# ============================================================
#  运维总管 —— 自动更新守护（后台轮询，无窗口）
#
#  它盯着本工程的 src（Fusion.cs / LogView.cs / src\modules 下各模块源码）和 usb.ids：
#  v4.0 之后上游独立程序目录已并入本工程，不再监视上级目录。
#  一旦检测到源码有改动（保存/更新完成、文件稳定后），就自动调用 build.ps1
#  重新「同步 + 编译」出新的 运维总管 v4.0.exe。
#
#  · 由「启动自动更新.vbs」以隐藏窗口方式拉起；开机自启放在
#    「启动」文件夹（运维总管-自动更新.vbs）。
#  · 若 运维总管.exe 正在运行，会等它关闭后再编译（不会强杀正在用的程序），
#    下次打开就是新版本。
#  · 日志写在同目录 自动更新.log。
#  · 想关掉：双击同目录「关闭自动更新.bat」。
# ============================================================

$ErrorActionPreference = 'Continue'

$root    = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe     = Join-Path $root '运维总管 OpsMaster v11.2.exe'
$build   = Join-Path $root 'build.ps1'
$logDir  = Join-Path $root 'logs'
$logFile = Join-Path $logDir '自动更新.log'
$pidFile = Join-Path $logDir '.auto_build.pid'
if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }

# 单实例：已经在跑就直接退出
$created = $false
$mutex = New-Object System.Threading.Mutex($true, 'Local\CommonToolsAutoBuildWatcher', [ref]$created)
if (-not $created) { exit 0 }

function Log([string]$msg) {
    $line = "[{0:yyyy-MM-dd HH:mm:ss}] {1}" -f (Get-Date), $msg
    try { Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8 } catch { }
}

try { Set-Content -LiteralPath $pidFile -Value $PID -Encoding ASCII } catch { }

# 监视范围：本工程 src 下所有 .cs / .js（含 src\modules 各模块），外加 usb.ids。
# v4.0 之后上游独立源码已并入本工程，不再监视上级目录。
function Get-WatchFiles {
    $list = New-Object System.Collections.ArrayList
    $srcDir = Join-Path $root 'src'
    if (Test-Path -LiteralPath $srcDir) {
        Get-ChildItem -LiteralPath $srcDir -Recurse -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Extension -eq '.cs' -or $_.Extension -eq '.js' } |
            Sort-Object FullName |
            ForEach-Object { [void]$list.Add($_.FullName) }
    }
    $ids = Join-Path $root 'usb.ids'
    if (Test-Path -LiteralPath $ids) { [void]$list.Add($ids) }
    return $list
}

function Get-Fingerprint {
    $sb = New-Object System.Text.StringBuilder
    foreach ($p in (Get-WatchFiles)) {
        if (Test-Path -LiteralPath $p) {
            $it = Get-Item -LiteralPath $p
            [void]$sb.Append($p).Append('|').Append($it.Length).Append('|').Append($it.LastWriteTimeUtc.Ticks).Append("`n")
        } else {
            [void]$sb.Append($p).Append("|missing`n")
        }
    }
    return $sb.ToString()
}

# exe 不存在，或任何一个被监视的源文件比 exe 新 → 需要编一次
function Test-NeedsBuild {
    if (-not (Test-Path -LiteralPath $exe)) { return $true }
    $exeTime = (Get-Item -LiteralPath $exe).LastWriteTimeUtc
    foreach ($p in (Get-WatchFiles)) {
        if (Test-Path -LiteralPath $p) {
            if ((Get-Item -LiteralPath $p).LastWriteTimeUtc -gt $exeTime) { return $true }
        }
    }
    return $false
}

function Invoke-Build([string]$reason) {
    Log ("$reason → 开始同步并编译")
    # 程序正在运行：等它自己关闭（不强杀），关闭后编译，下次打开就是新版本
    $waited = $false
    while (Get-Process -Name '运维总管 OpsMaster v11.2','运维总管 OpsMaster v11.1','运维总管 OpsMaster v11.0','运维总管 OpsMaster v10.8','运维总管 OpsMaster v10.7','运维总管 OpsMaster v10.6','运维总管 OpsMaster v10.5','运维总管 OpsMaster v10.4','运维总管 OpsMaster v10.3','运维总管 OpsMaster v9.0','运维总管 OpsMaster v8.0','运维总管 OpsMaster v7.0','运维总管 v4.0','运维总管','SysKit v3.1','SysKit' -ErrorAction SilentlyContinue) {
        if (-not $waited) { Log '  运维总管 OpsMaster v11.0.exe 正在运行，等它关闭后自动编译…'; $waited = $true }
        Start-Sleep -Seconds 2
    }
    for ($try = 1; $try -le 3; $try++) {
        $out = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $build -NoKill 2>&1 | Out-String)
        $code = $LASTEXITCODE
        if ($code -eq 0 -and (Test-Path -LiteralPath $exe)) {
            $it = Get-Item -LiteralPath $exe
            Log ("  编译成功：{0}  {1:N0} 字节  {2:yyyy-MM-dd HH:mm:ss}" -f $it.Name, $it.Length, $it.LastWriteTime)
            return $true
        }
        Log ("  编译失败（第 $try 次，exit=$code）：`r`n" + $out.Trim())
        if (Get-Process -Name '运维总管 OpsMaster v11.2','运维总管 OpsMaster v11.1','运维总管 OpsMaster v11.0','运维总管 OpsMaster v10.8','运维总管 OpsMaster v10.7','运维总管 OpsMaster v10.6','运维总管 OpsMaster v10.5','运维总管 OpsMaster v10.4','运维总管 OpsMaster v10.3','运维总管 OpsMaster v9.0','运维总管 OpsMaster v8.0','运维总管 OpsMaster v7.0','运维总管 v4.0','运维总管','SysKit v3.1','SysKit' -ErrorAction SilentlyContinue) {
            Log '  程序刚刚被启动占用了 exe，等它关闭后重试…'
            while (Get-Process -Name '运维总管 OpsMaster v11.2','运维总管 OpsMaster v11.1','运维总管 OpsMaster v11.0','运维总管 OpsMaster v10.8','运维总管 OpsMaster v10.7','运维总管 OpsMaster v10.6','运维总管 OpsMaster v10.5','运维总管 OpsMaster v10.4','运维总管 OpsMaster v10.3','运维总管 OpsMaster v9.0','运维总管 OpsMaster v8.0','运维总管 OpsMaster v7.0','运维总管 v4.0','运维总管','SysKit v3.1','SysKit' -ErrorAction SilentlyContinue) { Start-Sleep -Seconds 2 }
        } else {
            Start-Sleep -Seconds 3
        }
    }
    Log '  连续 3 次编译失败，先跳过；下次源程序有改动会再试。'
    return $false
}

# ---- 主循环 ----
$script:baseline = Get-Fingerprint
Log '自动更新守护已启动（开机自启：启动文件夹 运维总管-自动更新.vbs）'
if (Test-NeedsBuild) {
    [void](Invoke-Build '启动时发现源程序比 exe 新')
    $script:baseline = Get-Fingerprint
}

while ($true) {
    Start-Sleep -Seconds 3
    $fp = Get-Fingerprint
    if ($fp -eq $script:baseline) { continue }

    # 文件还在写：等到连续 3 秒指纹不变再动手（避免拷到一半的文件）
    while ($true) {
        Start-Sleep -Seconds 3
        $fp2 = Get-Fingerprint
        if ($fp2 -eq $fp) { break }
        $fp = $fp2
    }
    $script:baseline = $fp
    [void](Invoke-Build '检测到源程序有更新')
    $script:baseline = Get-Fingerprint
}