# ═══════════════════════════════════════════════════════════
#  系统体检 · 优化项执行器（v11.0）
#  由 Worker.ps1 以 Kind=checkupopt 调用
#  复用 Worker.DiskClean.ps1（清理）与 Worker.Power.ps1（电源）
# ═══════════════════════════════════════════════════════════

function Invoke-CheckupOpt {
    $actions = @()
    if ($null -ne $script:Args -and $null -ne $script:Args.actions) {
        foreach ($x in @($script:Args.actions)) { $s = [string]$x; if ($s) { $actions += $s } }
    }
    if ($actions.Count -eq 0) { throw '没有选择优化项' }

    $allowed = @('clean-safe', 'recycle', 'flushdns', 'power-high', 'faststartup-on', 'hibernate-off', 'trim', 'sfc-dism')
    $results = New-Object System.Collections.ArrayList
    $i = 0
    $total = [Math]::Max(1, $actions.Count)

    foreach ($act in $actions) {
        $i++
        $pct = [int](4 + 92 * ($i - 1) / $total)
        Set-Stage ("优化：" + $act) $pct
        if ($allowed -notcontains $act) {
            [void]$results.Add([pscustomobject]@{ id = $act; ok = $false; detail = '不支持的优化项' })
            continue
        }
        try {
            switch ($act) {
                'clean-safe' {
                    Add-Log '▶ 扫描并清理安全项垃圾' 'step'
                    $scan = @(Invoke-DiskCleanScan)
                    $ids = @($scan | Where-Object { $_.level -eq 'safe' -and $_.kind -ne 'dism' } | ForEach-Object { $_.id })
                    Add-Log ("  安全项 " + $ids.Count + " 类：" + ($ids -join ', '))
                    $r = Invoke-DiskCleanByIds $ids @{ recycleBin = $false; runDism = $false; stopUpdateService = $true }
                    Add-Log ("  释放 {0:N1} MB，删除 {1} 个文件，跳过 {2}，失败 {3}" -f ($r.freedBytes / 1MB), $r.deletedFiles, $r.skipped, $r.failed) $(if ($r.failed -gt 0) { 'warn' } else { 'ok' })
                    [void]$results.Add([pscustomobject]@{ id = $act; ok = ($r.failed -eq 0); detail = ('释放 {0:N1} MB，删除 {1} 个文件' -f ($r.freedBytes / 1MB), $r.deletedFiles) })
                }
                'recycle' {
                    Add-Log '▶ 清空回收站' 'step'
                    $r = Invoke-DiskCleanByIds @('recycle') @{ recycleBin = $true; runDism = $false }
                    Add-Log ("  回收站处理完成，释放 {0:N1} MB" -f ($r.freedBytes / 1MB)) 'ok'
                    [void]$results.Add([pscustomobject]@{ id = $act; ok = $true; detail = ('释放 {0:N1} MB' -f ($r.freedBytes / 1MB)) })
                }
                'flushdns' {
                    Add-Log '▶ 刷新 DNS 缓存' 'step'
                    $r = Invoke-Capture 'ipconfig.exe' '/flushdns' 30000
                    $ok = ($r.code -eq 0)
                    Add-Log ("  返回码 $($r.code)") $(if ($ok) { 'ok' } else { 'warn' })
                    [void]$results.Add([pscustomobject]@{ id = $act; ok = $ok; detail = $(if ($ok) { 'DNS 缓存已刷新' } else { $r.text.Trim() }) })
                }
                'power-high' {
                    Add-Log '▶ 切换高性能电源计划' 'step'
                    $r = Set-PowerPlan 'high'
                    Add-Log ("  当前计划：" + $r.name) 'ok'
                    [void]$results.Add([pscustomobject]@{ id = $act; ok = $true; detail = ('已切换到：' + $r.name) })
                }
                'hibernate-off' {
                    Add-Log '▶ 关闭休眠（删除 hiberfil.sys）' 'step'
                    $rr = Set-PowerSettings @{ hibernate = $false }
                    $line = @($rr.results | Where-Object { $_.key -eq 'hibernate' } | Select-Object -First 1)
                    $ok = $true; $msg = '休眠已关闭，休眠文件将被移除（快速启动同步关闭）'
                    if ($line) { $ok = [bool]$line.ok; $msg = [string]$line.message }
                    Add-Log ("  $msg") $(if ($ok) { 'ok' } else { 'warn' })
                    [void]$results.Add([pscustomobject]@{ id = $act; ok = $ok; detail = $msg })
                }
                'faststartup-on' {
                    Add-Log '▶ 开启快速启动' 'step'
                    $rr = Set-PowerSettings @{ fastStartup = $true }
                    $line = @($rr.results | Where-Object { $_.key -eq 'fastStartup' } | Select-Object -First 1)
                    $ok = $true; $msg = '快速启动已开启（需休眠功能可用）'
                    if ($line) { $ok = [bool]$line.ok; $msg = [string]$line.message }
                    Add-Log ("  $msg") $(if ($ok) { 'ok' } else { 'warn' })
                    [void]$results.Add([pscustomobject]@{ id = $act; ok = $ok; detail = $msg })
                }
                'trim' {
                    Add-Log '▶ 对所有固定盘执行 TRIM 优化' 'step'
                    $letters = @()
                    foreach ($d in [System.IO.DriveInfo]::GetDrives()) {
                        if ($d.IsReady -and $d.DriveType -eq [System.IO.DriveType]::Fixed) { $letters += $d.Name.TrimEnd('\') }
                    }
                    $allOk = $true
                    foreach ($ln in $letters) {
                        Add-Log ("  TRIM $ln") 'info'
                        $r = Invoke-Capture 'defrag.exe' ("$ln /L") 1800000
                        if ($r.code -ne 0) { $allOk = $false; Add-Log ("  $ln 优化失败：" + $r.text.Trim()) 'warn' }
                    }
                    [void]$results.Add([pscustomobject]@{ id = $act; ok = $allOk; detail = ('已处理 ' + $letters.Count + ' 个固定盘') })
                }
                'sfc-dism' {
                    Add-Log '▶ SFC 系统文件检查（可能需要 10 分钟以上）' 'step'
                    $r1 = Invoke-Capture 'sfc.exe' '/scannow' 1800000
                    Add-Log $r1.text $(if ($r1.code -eq 0) { 'ok' } else { 'warn' })
                    Add-Log '▶ DISM 组件存储修复' 'step'
                    $r2 = Invoke-Capture 'dism.exe' '/Online /Cleanup-Image /RestoreHealth' 1800000
                    Add-Log $r2.text $(if ($r2.code -eq 0) { 'ok' } else { 'warn' })
                    [void]$results.Add([pscustomobject]@{ id = $act; ok = ($r1.code -eq 0 -and $r2.code -eq 0); detail = 'SFC 与 DISM 已执行，部分修复可能需要重启后生效' })
                }
            }
        } catch {
            Add-Log ("  优化项 $act 失败：" + $_.Exception.Message) 'warn'
            [void]$results.Add([pscustomobject]@{ id = $act; ok = $false; detail = $_.Exception.Message })
        }
    }

    Set-Stage '优化完成' 100
    if (Get-Command Write-Audit -ErrorAction SilentlyContinue) {
        Write-Audit '体检' '执行优化' $env:COMPUTERNAME $true (($results | ForEach-Object { $_.id }) -join ',')
    }
    Complete-Task ([pscustomobject]@{ results = @($results) })
}
