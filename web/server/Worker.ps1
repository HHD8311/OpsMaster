# ═══════════════════════════════════════════════════════════
#  运维总管 OpsMaster · 后台任务执行器
#  由服务端以独立 powershell 进程启动，写 data\web\tasks\<id>.json
# ═══════════════════════════════════════════════════════════
param(
    [Parameter(Mandatory = $true)][string]$Id,
    [Parameter(Mandatory = $true)][string]$Kind,
    [Parameter(Mandatory = $true)][string]$Payload,
    [Parameter(Mandatory = $true)][string]$Root
)

$ErrorActionPreference = 'Continue'
try { [Console]::OutputEncoding = [Text.Encoding]::GetEncoding(936) } catch { }

$script:Utf8 = New-Object Text.UTF8Encoding($false)
$script:Root = $Root
$script:ProjectDir = Split-Path -Parent $Root
$script:DataDir = Join-Path $script:ProjectDir 'data\web'
$script:TaskDir = Join-Path $script:DataDir 'tasks'
$script:StatePath = Join-Path $script:TaskDir "$Id.json"
$script:LogDir = Join-Path $script:ProjectDir 'logs\web'
$script:Logs = New-Object System.Collections.ArrayList

if (-not (Test-Path $script:DataDir)) { New-Item -ItemType Directory -Force -Path $script:DataDir | Out-Null }
if (-not (Test-Path $script:LogDir)) { New-Item -ItemType Directory -Force -Path $script:LogDir | Out-Null }

try {
    $json = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($Payload))
    $script:Args = $json | ConvertFrom-Json
} catch {
    $script:Args = $null
}

$script:State = [ordered]@{
    id         = $Id
    kind       = $Kind
    title      = ''
    state      = 'running'
    progress   = 0
    stage      = '启动'
    startedAt  = (Get-Date).ToString('s')
    finishedAt = $null
    logs       = @()
    result     = $null
}

function Save-State {
    try {
        $script:State.logs = @($script:Logs)
        [IO.File]::WriteAllText($script:StatePath, (ConvertTo-Json -InputObject $script:State -Depth 8 -Compress), $script:Utf8)
    } catch { }
}

function Add-Log([string]$text, [string]$level = 'info') {
    if ($null -eq $text) { $text = '' }
    $text = $text.TrimEnd()
    if ($text.Length -gt 4000) { $text = $text.Substring(0, 4000) + '…（已截断）' }
    [void]$script:Logs.Add([pscustomobject]@{ t = (Get-Date).ToString('HH:mm:ss'); level = $level; text = $text })
    while ($script:Logs.Count -gt 600) { $script:Logs.RemoveAt(0) }
    Save-State
}

function Set-Stage([string]$stage, [int]$progress) {
    $script:State.stage = $stage
    if ($progress -ge 0) { $script:State.progress = [Math]::Min(99, $progress) }
    Save-State
}

function Complete-Task($result) {
    $script:State.state = 'done'
    $script:State.progress = 100
    $script:State.stage = '已完成'
    $script:State.finishedAt = (Get-Date).ToString('s')
    $script:State.result = $result
    Add-Log '任务完成' 'ok'
}

function Fail-Task([string]$message) {
    $script:State.state = 'error'
    $script:State.stage = '失败'
    $script:State.finishedAt = (Get-Date).ToString('s')
    Add-Log $message 'error'
}

function Invoke-Capture([string]$file, [string]$arguments, [int]$timeoutMs = 1800000) {
    $stamp = [guid]::NewGuid().ToString('N')
    $o = Join-Path $env:TEMP "ops_$stamp.out"
    $e = Join-Path $env:TEMP "ops_$stamp.err"
    $p = Start-Process -FilePath $file -ArgumentList $arguments -NoNewWindow -RedirectStandardOutput $o -RedirectStandardError $e -PassThru -ErrorAction Stop
    try {
        $sec = [int]($timeoutMs / 1000)
        $p | Wait-Process -Timeout $sec -ErrorAction SilentlyContinue
        if (-not $p.HasExited) {
            try { $p.Kill() } catch { }
        }
        try { $p.WaitForExit(5000) | Out-Null } catch { }
    } catch { }
    $enc = [Text.Encoding]::GetEncoding(936)
    $text = ''
    # 子进程退出后临时文件可能还被句柄占用，重试读取
    for ($i = 0; $i -lt 12; $i++) {
        try {
            if (Test-Path $o) { $text = [IO.File]::ReadAllText($o, $enc) }
            break
        } catch { Start-Sleep -Milliseconds 200 }
    }
    if (Test-Path $e) {
        for ($i = 0; $i -lt 12; $i++) {
            try {
                $et = [IO.File]::ReadAllText($e, $enc)
                if ($et.Trim().Length -gt 0) { $text += "`r`n" + $et }
                break
            } catch { Start-Sleep -Milliseconds 200 }
        }
    }
    $code = -1
    try { if ($p.HasExited) { $code = $p.ExitCode } } catch { }
    Remove-Item $o, $e -Force -ErrorAction SilentlyContinue
    return [pscustomobject]@{ code = $code; text = $text }
}

function Run-Command([string]$command, [string]$label, [int]$timeoutMs = 1800000) {
    if ($label) { Add-Log "▶ $label" 'step' }
    Add-Log "  > $command" 'cmd'
    $r = Invoke-Capture 'cmd.exe' "/c $command" $timeoutMs
    if (-not [string]::IsNullOrWhiteSpace($r.text)) { Add-Log $r.text $(if ($r.code -eq 0) { 'info' } else { 'warn' }) }
    Add-Log "  ← 返回码 $($r.code)" $(if ($r.code -eq 0) { 'ok' } else { 'warn' })
    return $r
}

. (Join-Path $PSScriptRoot 'Worker.Repair.ps1')
. (Join-Path $PSScriptRoot 'Worker.Log.ps1')
. (Join-Path $PSScriptRoot 'Worker.Printer.ps1')
. (Join-Path $PSScriptRoot 'Worker.Folder.ps1')
. (Join-Path $PSScriptRoot 'Worker.Runtime.ps1')
. (Join-Path $PSScriptRoot 'Worker.Reinstall.ps1')
. (Join-Path $PSScriptRoot 'Worker.DiskClean.ps1')
. (Join-Path $PSScriptRoot 'Worker.Power.ps1')
. (Join-Path $PSScriptRoot 'Worker.Checkup.ps1')

# ── 驱动导出 / 导入 ──────────────────────────────────
function Invoke-DriverExport {
    $dir = [string]$script:Args.path
    $zip = [bool]$script:Args.zip
    if ([string]::IsNullOrWhiteSpace($dir)) {
        $dir = Join-Path $script:ProjectDir ("驱动备份_{0}_{1}" -f $env:COMPUTERNAME, (Get-Date -Format 'yyyyMMdd_HHmmss'))
    }
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    Add-Log "导出目录：$dir"
    Set-Stage '调用 pnputil 导出驱动' 5
    $r = Invoke-Capture 'pnputil.exe' "/export-driver * `"$dir`"" 900000
    Add-Log $r.text $(if ($r.code -eq 0) { 'info' } else { 'warn' })

    $count = @(Get-ChildItem -LiteralPath $dir -Directory -ErrorAction SilentlyContinue).Count
    if ($count -eq 0) {
        Add-Log 'pnputil 未导出任何驱动，改用 DISM 兜底' 'warn'
        Set-Stage 'DISM 兜底导出' 45
        $r2 = Invoke-Capture 'dism.exe' "/online /export-driver /destination:`"$dir`"" 1800000
        Add-Log $r2.text $(if ($r2.code -eq 0) { 'info' } else { 'warn' })
        $count = @(Get-ChildItem -LiteralPath $dir -Directory -ErrorAction SilentlyContinue).Count
    }

    Set-Stage '写入备份清单' 75
    $manifest = @()
    $manifest += '驱动备份清单'
    $manifest += '========================================'
    $manifest += "导出时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    $manifest += "计算机名：$env:COMPUTERNAME"
    $manifest += "操作系统：$((Get-CimInstance Win32_OperatingSystem).Caption)"
    $manifest += "驱动数量：$count"
    $manifest += '恢复命令：pnputil /add-driver "<本目录>\<驱动子目录>\*.inf" /subdirs /install'
    $manifest += '========================================'
    foreach ($d in (Get-ChildItem -LiteralPath $dir -Directory -ErrorAction SilentlyContinue)) {
        $manifest += $d.Name
    }
    $mf = Join-Path $dir '备份清单.txt'
    [IO.File]::WriteAllLines($mf, $manifest, $script:Utf8)

    $zipPath = ''
    if ($zip -and $count -gt 0) {
        Set-Stage '打包 ZIP' 88
        $zipPath = "$dir.zip"
        try {
            if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
            Compress-Archive -Path (Join-Path $dir '*') -DestinationPath $zipPath -CompressionLevel Optimal -ErrorAction Stop
            Add-Log "已打包：$zipPath（$([Math]::Round((Get-Item $zipPath).Length / 1MB, 1)) MB）" 'ok'
        } catch {
            Add-Log "打包失败：$($_.Exception.Message)" 'warn'
            $zipPath = ''
        }
    }
    Set-Stage '完成' 100
    Complete-Task ([pscustomobject]@{ folder = $dir; count = $count; zip = $zipPath; manifest = $mf })
}

function Invoke-DriverImport {
    $path = [string]$script:Args.path
    Add-Log "导入来源：$path"
    if (-not (Test-Path -LiteralPath $path)) { throw "路径不存在：$path" }
    $work = $path
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        if ([IO.Path]::GetExtension($path).ToLower() -eq '.zip') {
            $work = Join-Path $env:TEMP ("OpsDriverImport_" + [guid]::NewGuid().ToString('N').Substring(0, 8))
            New-Item -ItemType Directory -Force -Path $work | Out-Null
            Set-Stage '解压 ZIP' 10
            Expand-Archive -LiteralPath $path -DestinationPath $work -Force
            Add-Log "已解压到 $work"
        }
    }
    $infs = @()
    if (Test-Path -LiteralPath $work -PathType Leaf) {
        if ([IO.Path]::GetExtension($work).ToLower() -eq '.inf') { $infs = @(Get-Item -LiteralPath $work) }
    } else {
        Set-Stage '扫描 INF 文件' 20
        $infs = @(Get-ChildItem -LiteralPath $work -Filter '*.inf' -File -Recurse -ErrorAction SilentlyContinue)
        if (-not $script:Args.path) { }
        if ($infs.Count -eq 0) { Add-Log '未找到 INF 文件，改为整目录 pnputil 导入' 'warn' }
    }

    if ($infs.Count -eq 0) {
        $r = Invoke-Capture 'pnputil.exe' "/add-driver `"$work`" /subdirs /install" 1800000
        Add-Log $r.text $(if ($r.code -eq 0) { 'info' } else { 'warn' })
        Complete-Task ([pscustomobject]@{ total = 0; success = 0; failed = $(if ($r.code -eq 0) { 0 } else { 1 }); mode = 'subdirs' })
        return
    }

    $ok = 0; $fail = 0; $details = @()
    $i = 0
    foreach ($inf in $infs) {
        $i++
        Set-Stage "安装 $($inf.Name)" (20 + [int](70 * $i / [Math]::Max($infs.Count, 1)))
        Add-Log "▶ $($inf.FullName)" 'step'
        $r = Invoke-Capture 'pnputil.exe' "/add-driver `"$($inf.FullName)`" /install" 600000
        if ($r.code -eq 0) {
            $ok++
            Add-Log "  安装成功" 'ok'
        } else {
            $fail++
            Add-Log $r.text 'warn'
        }
        $details += [pscustomobject]@{ inf = $inf.FullName; code = $r.code; output = $r.text }
    }
    Complete-Task ([pscustomobject]@{ total = $infs.Count; success = $ok; failed = $fail; details = @($details) })
}

# ── 主流程 ──────────────────────────────────────────
try {
    Add-Log "任务类型：$Kind"
    switch ($Kind) {
        'repair' { Invoke-RepairRun }
        'logcollect' { Invoke-LogCollect }
        'evtxparse' { Invoke-EvtxParse }
        'printerscan' { Invoke-PrinterScan }
        'driverexport' { Invoke-DriverExport }
        'driverimport' { Invoke-DriverImport }
        'foldersize' { Invoke-FolderSize }
        'foldermigrate' { Invoke-FolderMigrate }
        'folderrollback' { Invoke-FolderRollback }
        'folderscan' { Invoke-FolderScan }
        'folderprofile' { Invoke-FolderProfile }
        'folderappdelete' { Invoke-FolderAppDelete }
        'folderprofiledel' { Invoke-FolderProfileDelete }
        'runtimefix' { Invoke-RuntimeFix }
        'runtimeplan' { Invoke-RuntimePlan }
        'reinstallbackup' { Invoke-ReinstallBackup }
        'reinstallrestore' { Invoke-ReinstallRestore }
        'diskclean' { Invoke-DiskCleanTask }
        'checkupopt' { Invoke-CheckupOpt }
        default { throw "未知任务类型：$Kind" }
    }
    if ($script:State.state -eq 'running') { Complete-Task $script:State.result }
} catch {
    Fail-Task ("执行失败：" + $_.Exception.Message)
    Add-Log $_.ScriptStackTrace 'error'
}
