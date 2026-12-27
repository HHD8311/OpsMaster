# ═══════════════════════════════════════════════════════════
#  磁盘清理 DiskClean · 接口（v11.0 新增）
#  扫描 / 后台清理任务 / DISM 独立任务 / cleanmgr 入口
#  扫描核心函数与 Worker 进程共用 Worker.DiskClean.ps1
# ═══════════════════════════════════════════════════════════

. (Join-Path $PSScriptRoot 'Worker.DiskClean.ps1')

$script:DiskCleanIds = @(
    'temp-user', 'temp-windows', 'thumbnails', 'dxcache', 'wer', 'delivery',
    'recycle', 'browser-cache', 'update-cache', 'prefetch', 'dumps', 'logs-old',
    'windows-old', 'shadow', 'hiberfil', 'dism'
)

# ── 扫描：清单项 + 固定磁盘总览 + 管理员状态 ──
Register-Route 'GET' '/api/diskclean/scan' {
    param($ctx)
    $items = @(Invoke-DiskCleanScan)
    $disks = @()
    try {
        foreach ($d in [IO.DriveInfo]::GetDrives()) {
            if (-not $d.IsReady) { continue }
            if ($d.DriveType -ne [IO.DriveType]::Fixed) { continue }
            $total = [int64]$d.TotalSize
            if ($total -le 0) { continue }
            $free = [int64]$d.AvailableFreeSpace
            $used = $total - $free
            $pctFree = [int][Math]::Round($free * 100.0 / $total)
            $disks += [pscustomobject]@{
                name    = $d.Name
                label   = $d.VolumeLabel
                format  = $d.DriveFormat
                total   = $total
                free    = $free
                used    = $used
                freePct = $pctFree
                usedPct = 100 - $pctFree
            }
        }
    } catch { }
    return OkJson ([pscustomobject]@{
        items = $items
        disks = $disks
        admin = (Test-DcAdmin)
    })
}

# ── 启动清理任务（后台 diskclean） ──
Register-Route 'POST' '/api/diskclean/clean' {
    param($ctx)
    $rawItems = @(B $ctx 'items' @())
    $ids = New-Object System.Collections.ArrayList
    foreach ($x in $rawItems) {
        $s = [string]$x
        if ($s -and ($script:DiskCleanIds -contains $s) -and -not $ids.Contains($s)) { [void]$ids.Add($s) }
    }
    $runDism = [bool](B $ctx 'runDism' $false)
    $recycleBin = [bool](B $ctx 'recycleBin' $false)
    $stopServices = B $ctx 'stopServices' $true
    if ($runDism -and -not $ids.Contains('dism')) { [void]$ids.Add('dism') }
    if ($recycleBin -and -not $ids.Contains('recycle')) { [void]$ids.Add('recycle') }
    if ($ids.Count -eq 0) { throw '请至少选择一个清理项' }

    $flag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_diskclean_cancel.flag'
    try { if (Test-Path -LiteralPath $flag) { Remove-Item -LiteralPath $flag -Force -ErrorAction SilentlyContinue } } catch { }

    Write-Audit '磁盘清理' '启动清理任务' ($ids -join ',') $true ('DISM=' + $runDism + '，停更新服务=' + $stopServices)
    $task = Start-BackgroundTask 'diskclean' ('磁盘清理（' + $ids.Count + ' 项）') ([pscustomobject]@{
        items         = @($ids)
        runDism       = [bool]$runDism
        recycleBin    = [bool]$recycleBin
        stopServices  = [bool]$stopServices
    })
    return OkJson $task
}

# ── 独立 DISM 组件清理（复用同一任务类型） ──
Register-Route 'POST' '/api/diskclean/dism' {
    param($ctx)
    $flag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_diskclean_cancel.flag'
    try { if (Test-Path -LiteralPath $flag) { Remove-Item -LiteralPath $flag -Force -ErrorAction SilentlyContinue } } catch { }
    Write-Audit '磁盘清理' 'DISM 组件存储清理' 'StartComponentCleanup' $true '独立长任务'
    $task = Start-BackgroundTask 'diskclean' '系统组件清理（DISM）' ([pscustomobject]@{
        items         = @('dism')
        runDism       = $true
        recycleBin    = $false
        stopServices  = $false
    })
    return OkJson $task
}

# ── 取消任务（后台在当前项结束后停止） ──
Register-Route 'POST' '/api/diskclean/cancel' {
    param($ctx)
    $flag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_diskclean_cancel.flag'
    try { [IO.File]::WriteAllText($flag, (Get-Date).ToString('s'), $script:Utf8) } catch { throw '写入取消标记失败' }
    Write-Audit '磁盘清理' '请求取消清理任务' '' $true '已写取消标记'
    return OkJson ([pscustomobject]@{ cancelled = $true })
}

# ── 打开系统自带磁盘清理 cleanmgr ──
Register-Route 'POST' '/api/diskclean/cleanmgr' {
    param($ctx)
    try {
        Start-Process -FilePath 'cleanmgr.exe' -ArgumentList '/d C:' | Out-Null
    } catch {
        throw ('启动系统磁盘清理失败：' + $_.Exception.Message)
    }
    Write-Audit '磁盘清理' '打开系统磁盘清理(cleanmgr)' 'C:' $true ''
    return OkJson ([pscustomobject]@{ started = $true })
}
