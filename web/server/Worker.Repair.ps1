# ═══════════════════════════════════════════════════════════
#  系统修复任务实现（Worker 侧）
# ═══════════════════════════════════════════════════════════
. (Join-Path $PSScriptRoot 'RepairTasks.ps1')

function Write-DefaultHosts {
    $hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
    $backupDir = Join-Path $script:DataDir 'hosts_backup'
    if (-not (Test-Path $backupDir)) { New-Item -ItemType Directory -Force -Path $backupDir | Out-Null }
    $bak = Join-Path $backupDir ("hosts_{0}.txt" -f (Get-Date -Format 'yyyyMMdd_HHmmss'))
    Copy-Item -LiteralPath $hosts -Destination $bak -Force
    $default = @"
# Copyright (c) 1993-2009 Microsoft Corp.
#
# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.
#
# localhost name resolution is handled within DNS itself.
#	127.0.0.1       localhost
#	::1             localhost

"@
    [IO.File]::WriteAllText($hosts, $default, (New-Object Text.UTF8Encoding($false)))
    return $bak
}

function Get-ShortcutDirs {
    $dirs = @(
        (Join-Path $env:USERPROFILE 'Desktop'),
        (Join-Path $env:PUBLIC 'Desktop'),
        (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'),
        (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs'),
        (Join-Path $env:APPDATA 'Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar')
    )
    return @($dirs | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique)
}

function Clear-IconCache {
    Add-Log '▶ 重启资源管理器并清理图标缓存' 'step'
    Get-Process explorer -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
    $cacheDirs = @(
        (Join-Path $env:LOCALAPPDATA 'IconCache.db'),
        (Join-Path $env:LOCALAPPDATA 'Microsoft\Windows\Explorer')
    )
    $n = 0
    foreach ($p in $cacheDirs) {
        if (Test-Path -LiteralPath $p -PathType Leaf) {
            try { Remove-Item -LiteralPath $p -Force -ErrorAction Stop; $n++ } catch { }
        } elseif (Test-Path -LiteralPath $p -PathType Container) {
            foreach ($f in (Get-ChildItem -LiteralPath $p -Filter '*cache*' -Force -ErrorAction SilentlyContinue)) {
                try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop; $n++ } catch { }
            }
        }
    }
    Start-Process explorer.exe | Out-Null
    Add-Log "已删除 $n 个缓存文件，资源管理器已重启" 'ok'
    return $n
}

function Invoke-RepairItem([string]$id) {
    switch ($id) {
        'sfc' {
            $r = Run-Command 'sfc /scannow' '系统文件扫描 SFC' 3600000
            if ($r.text -match '未发现完整性冲突|did not find any integrity violations') { Add-Log 'SFC 未发现完整性冲突' 'ok' }
            elseif ($r.text -match '已成功修复|successfully repaired') { Add-Log 'SFC 已修复损坏文件，建议重启' 'ok' }
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = 'SFC 扫描完成'; restart = ($r.text -match '重启|reboot') }
        }
        'dism-check' {
            $r = Run-Command 'DISM /Online /Cleanup-Image /CheckHealth' '组件存储健康检查' 900000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '检查完成' }
        }
        'dism-scan' {
            $r = Run-Command 'DISM /Online /Cleanup-Image /ScanHealth' '组件存储深度扫描' 3600000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '扫描完成' }
        }
        'dism-restore' {
            $r = Run-Command 'DISM /Online /Cleanup-Image /RestoreHealth' '组件存储修复' 5400000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '修复完成' }
        }
        'sfc-rescan' {
            $r = Run-Command 'sfc /scannow' '修复后复扫' 3600000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '复扫完成' }
        }
        'chkdsk-scan' {
            $r = Run-Command 'chkdsk C: /scan' '在线磁盘扫描' 3600000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '扫描完成' }
        }
        'chkdsk-schedule' {
            $r = Run-Command 'echo Y| chkdsk C: /f' '标记系统盘下次启动检查' 600000
            return [pscustomobject]@{ ok = $true; message = '已安排下次启动检查'; restart = $true }
        }
        'clean-temp' {
            $targets = @($env:TEMP, (Join-Path $env:SystemRoot 'Temp'), (Join-Path $env:SystemRoot 'SoftwareDistribution\Download'))
            $freed = 0; $skipped = 0
            foreach ($t in $targets) {
                if (-not (Test-Path -LiteralPath $t)) { continue }
                Add-Log "▶ 清理 $t" 'step'
                $items = @(Get-ChildItem -LiteralPath $t -Recurse -Force -ErrorAction SilentlyContinue)
                foreach ($f in $items) {
                    if ($f.PSIsContainer) { continue }
                    $freed += $f.Length
                    try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop } catch { $skipped++ }
                }
            }
            Add-Log ("释放约 {0} MB，跳过 {1} 个被占用文件" -f [Math]::Round($freed / 1MB, 1), $skipped) 'ok'
            return [pscustomobject]@{ ok = $true; message = "释放 $([Math]::Round($freed / 1MB, 1)) MB" }
        }
        'flush-dns' {
            $r = Run-Command 'ipconfig /flushdns' '刷新 DNS 缓存' 60000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '缓存已刷新' }
        }
        'winsock' {
            $r = Run-Command 'netsh winsock reset' '重置 Winsock' 120000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '已重置，需重启生效'; restart = $true }
        }
        'tcpip' {
            $r = Run-Command 'netsh int ip reset' '重置 TCP/IP' 180000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '已重置，需重启生效'; restart = $true }
        }
        'winhttp' {
            $r = Run-Command 'netsh winhttp reset proxy' '重置 WinHTTP 代理' 120000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '代理已重置' }
        }
        'firewall-reset' {
            $r = Run-Command 'netsh advfirewall reset' '防火墙恢复默认' 180000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '防火墙已恢复默认' }
        }
        'hosts-reset' {
            $bak = Write-DefaultHosts
            [void](Invoke-Capture 'ipconfig.exe' '/flushdns' 30000)
            Add-Log "hosts 已还原默认，原文件备份：$bak" 'ok'
            return [pscustomobject]@{ ok = $true; message = 'hosts 已还原默认' }
        }
        'ip-renew' {
            $r1 = Run-Command 'ipconfig /release' '释放 IP' 120000
            Start-Sleep -Seconds 2
            $r2 = Run-Command 'ipconfig /renew' '重新获取 IP' 180000
            return [pscustomobject]@{ ok = ($r2.code -eq 0); message = 'IP 已重新获取' }
        }
        'wu-reset' {
            $svcs = @('wuauserv', 'bits', 'cryptsvc', 'msiserver')
            foreach ($s in $svcs) { [void](Run-Command "net stop $s /y" "停止服务 $s" 120000) }
            $stamp = Get-Date -Format 'yyyyMMddHHmmss'
            foreach ($pair in @(@('SoftwareDistribution', "$env:SystemRoot\SoftwareDistribution"), @('catroot2', "$env:SystemRoot\System32\catroot2"))) {
                if (Test-Path $pair[1]) {
                    $newName = "$($pair[1]).old_$stamp"
                    try { Rename-Item -LiteralPath $pair[1] -NewName (Split-Path $newName -Leaf) -ErrorAction Stop; Add-Log "已重命名为 $(Split-Path $newName -Leaf)" 'ok' }
                    catch { Add-Log "重命名 $($pair[1]) 失败：$($_.Exception.Message)" 'warn' }
                }
            }
            foreach ($s in $svcs) { [void](Run-Command "net start $s" "启动服务 $s" 120000) }
            return [pscustomobject]@{ ok = $true; message = '更新组件已重置' }
        }
        'regdll' {
            $dlls = @(
                'urlmon.dll', 'mshtml.dll', 'shdocvw.dll', 'browseui.dll', 'jscript.dll', 'vbscript.dll',
                'msxml3.dll', 'msxml6.dll', 'wuapi.dll', 'wuaueng.dll', 'crypt32.dll', 'initpki.dll',
                'softpub.dll', 'wintrust.dll', 'oleaut32.dll', 'actxprxy.dll'
            )
            $ok = 0; $fail = 0
            foreach ($d in $dlls) {
                $full = Join-Path $env:SystemRoot "System32\$d"
                if (-not (Test-Path $full)) { Add-Log "跳过（不存在）：$d" 'info'; continue }
                $r = Invoke-Capture 'regsvr32.exe' "/s `"$full`"" 60000
                if ($r.code -eq 0) { $ok++ } else { $fail++; Add-Log "注册失败：$d" 'warn' }
            }
            Add-Log "组件注册完成：成功 $ok，失败 $fail" 'ok'
            return [pscustomobject]@{ ok = ($fail -eq 0); message = "成功 $ok / 失败 $fail" }
        }
        'wmi' {
            $r = Run-Command 'winmgmt /verifyrepository' '校验 WMI 存储库' 300000
            if ($r.text -match '不一致|not consistent|inconsistent') {
                [void](Run-Command 'winmgmt /salvagerepository' '重建 WMI 存储库' 1200000)
                return [pscustomobject]@{ ok = $true; message = '存储库已修复' }
            }
            Add-Log 'WMI 存储库一致，无需修复' 'ok'
            return [pscustomobject]@{ ok = $true; message = '存储库一致' }
        }
        'service-reset' {
            $map = @{
                'wuauserv' = 'Manual'; 'bits' = 'Automatic'; 'cryptsvc' = 'Automatic'; 'msiserver' = 'Manual'
                'Dnscache' = 'Automatic'; 'Dhcp' = 'Automatic'; 'LanmanServer' = 'Automatic'; 'LanmanWorkstation' = 'Automatic'
                'Spooler' = 'Automatic'; 'Audiosrv' = 'Automatic'; 'Themes' = 'Automatic'; 'W32Time' = 'Manual'
                'WSearch' = 'Automatic'
            }
            $okS = 0; $failS = 0
            foreach ($k in $map.Keys) {
                $svc = Get-Service -Name $k -ErrorAction SilentlyContinue
                if (-not $svc) { Add-Log "跳过（不存在）：$k" 'info'; continue }
                try {
                    Set-Service -Name $k -StartupType $map[$k] -ErrorAction Stop
                    if ($svc.Status -ne 'Running') { try { Start-Service -Name $k -ErrorAction Stop } catch { } }
                    $okS++
                    Add-Log "  $k -> $($map[$k]) 已恢复" 'ok'
                } catch {
                    $failS++
                    Add-Log "  $k 恢复失败：$($_.Exception.Message)" 'warn'
                }
            }
            return [pscustomobject]@{ ok = ($failS -eq 0); message = "恢复 $okS 项，失败 $failS 项" }
        }
        'icon-cache' {
            $n = Clear-IconCache
            return [pscustomobject]@{ ok = $true; message = "清理 $n 个缓存文件" }
        }
        'gpupdate' {
            $r = Run-Command 'gpupdate /force' '强制刷新组策略' 600000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '组策略已刷新' }
        }
        'time-sync' {
            [void](Run-Command 'net start w32time' '启动时间服务' 120000)
            [void](Run-Command 'w32tm /config /manualpeerlist:"ntp.aliyun.com,time.windows.com" /syncfromflags:manual /reliable:yes /update' '配置时间源' 120000)
            [void](Run-Command 'net stop w32time' '重启时间服务' 120000)
            [void](Run-Command 'net start w32time' '启动时间服务' 120000)
            $r = Run-Command 'w32tm /resync' '强制同步时间' 120000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '时间已同步' }
        }
        'power-reset' {
            $r = Run-Command 'powercfg -restoredefaultschemes' '恢复默认电源计划' 120000
            return [pscustomobject]@{ ok = ($r.code -eq 0); message = '电源计划已恢复' }
        }
        'restore-point' {
            Add-Log '▶ 检查系统保护状态' 'step'
            $r = Invoke-Capture 'powershell.exe' '-NoProfile -Command "Enable-ComputerRestore -Drive ''C:\'' -ErrorAction SilentlyContinue; Checkpoint-Computer -Description ''运维总管自动还原点'' -RestorePointType ''MODIFY_SETTINGS''; exit $LASTEXITCODE"' 600000
            if ($r.text) { Add-Log $r.text $(if ($r.code -eq 0) { 'info' } else { 'warn' }) }
            if ($r.code -eq 0) { Add-Log '还原点创建成功' 'ok'; return [pscustomobject]@{ ok = $true; message = '还原点已创建' } }
            Add-Log '还原点创建未成功（常见原因：系统保护未开启，或 24 小时内已创建过）' 'warn'
            return [pscustomobject]@{ ok = $false; message = '还原点未创建' }
        }
        'diagnostics' {
            Add-Log '▶ 采集系统诊断信息' 'step'
            $os = Get-CimInstance Win32_OperatingSystem
            $cs = Get-CimInstance Win32_ComputerSystem
            Add-Log ("操作系统：{0} {1}" -f $os.Caption, $os.Version)
            Add-Log ("计算机：{0}  内存：{1} GB" -f $cs.Name, [Math]::Round($cs.TotalPhysicalMemory / 1GB, 1))
            Add-Log ("开机时间：{0}" -f $os.LastBootUpTime)
            foreach ($d in (Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3')) {
                Add-Log ("磁盘 {0} 剩余 {1} GB / 共 {2} GB" -f $d.DeviceID, [Math]::Round($d.FreeSpace / 1GB, 1), [Math]::Round($d.Size / 1GB, 1))
            }
            try {
                $hf = Get-HotFix -ErrorAction Stop | Sort-Object InstalledOn -Descending | Select-Object -First 5
                foreach ($h in $hf) { Add-Log ("补丁 {0}  {1}" -f $h.HotFixID, $h.InstalledOn) }
            } catch { }
            try {
                $ev = Get-WinEvent -FilterHashtable @{ LogName = @('System', 'Application'); Level = 1, 2; StartTime = (Get-Date).AddDays(-3) } -MaxEvents 15 -ErrorAction Stop
                foreach ($e in $ev) {
                    Add-Log ("[{0}] {1} #{2} {3}" -f $e.TimeCreated, $e.ProviderName, $e.Id, (($e.Message -split "`n")[0]))
                }
            } catch { Add-Log '近 3 天无严重/错误事件' 'ok' }
            return [pscustomobject]@{ ok = $true; message = '诊断快照已写入日志' }
        }
        'export-events' {
            Add-Log '▶ 导出错误事件' 'step'
            $rows = @()
            try {
                $ev = Get-WinEvent -FilterHashtable @{ LogName = @('System', 'Application'); Level = 1, 2; StartTime = (Get-Date).AddDays(-7) } -MaxEvents 3000 -ErrorAction Stop
                foreach ($e in $ev) {
                    $rows += [pscustomobject]@{
                        时间 = $e.TimeCreated; 级别 = $e.LevelDisplayName; 日志 = $e.LogName
                        来源 = $e.ProviderName; 事件ID = $e.Id; 消息 = (($e.Message -replace "`r?`n", ' '))
                    }
                }
            } catch { Add-Log '近 7 天没有错误/严重事件' 'ok' }
            $file = Join-Path $script:DataDir ("错误事件_$env:COMPUTERNAME_$(Get-Date -Format 'yyyyMMdd_HHmmss').csv")
            if ($rows.Count -gt 0) { $rows | Export-Csv -Path $file -NoTypeInformation -Encoding UTF8 }
            Add-Log "已导出 $($rows.Count) 条 -> $file" 'ok'
            return [pscustomobject]@{ ok = $true; message = "导出 $($rows.Count) 条"; file = $file }
        }
        'defender-exclusion' {
            Add-Log '▶ 加入安全中心排除项' 'step'
            Add-MpPreference -ExclusionPath $script:ProjectDir -ErrorAction Stop
            Add-Log "已排除目录：$script:ProjectDir" 'ok'
            return [pscustomobject]@{ ok = $true; message = '已加入排除项' }
        }
        'desktop-ini' {
            Add-Log '▶ 检查用户与公共文件夹的 desktop.ini' 'step'
            $folders = @(
                (Join-Path $env:USERPROFILE 'Desktop'),
                (Join-Path $env:USERPROFILE 'Documents'),
                (Join-Path $env:USERPROFILE 'Pictures'),
                (Join-Path $env:USERPROFILE 'Music'),
                (Join-Path $env:USERPROFILE 'Videos'),
                (Join-Path $env:USERPROFILE 'Downloads'),
                (Join-Path $env:PUBLIC 'Desktop'),
                (Join-Path $env:PUBLIC 'Documents')
            )
            $checked = 0; $created = 0; $patched = 0; $attrFixed = 0
            $body = "[.ShellClassInfo]`r`nIconResource=%SystemRoot%\system32\imageres.dll,-183`r`n"
            foreach ($dir in $folders) {
                if (-not $dir -or -not (Test-Path -LiteralPath $dir -PathType Container)) { continue }
                $checked++
                $ini = Join-Path $dir 'desktop.ini'
                if (-not (Test-Path -LiteralPath $ini -PathType Leaf)) {
                    try {
                        [IO.File]::WriteAllText($ini, $body, (New-Object Text.UnicodeEncoding($false, $true)))
                        $created++
                        Add-Log "  新建 $ini"
                    } catch { Add-Log "  新建失败 $ini：$($_.Exception.Message)" 'warn' }
                } else {
                    try {
                        $txt = [IO.File]::ReadAllText($ini)
                        if ($txt -notmatch '(?im)^\s*\[\.ShellClassInfo\]') {
                            [IO.File]::WriteAllText($ini, "[.ShellClassInfo]`r`n" + $txt, (New-Object Text.UnicodeEncoding($false, $true)))
                            $patched++
                            Add-Log "  补写 [.ShellClassInfo]：$ini"
                        }
                    } catch { Add-Log "  读取失败 $ini：$($_.Exception.Message)" 'warn' }
                }
                try {
                    $want = [IO.FileAttributes]::System -bor [IO.FileAttributes]::Hidden
                    $f = Get-Item -LiteralPath $ini -Force -ErrorAction Stop
                    if (($f.Attributes -band $want) -ne $want) { $f.Attributes = $f.Attributes -bor $want; $attrFixed++ }
                    $d = Get-Item -LiteralPath $dir -Force -ErrorAction Stop
                    if (-not ($d.Attributes -band [IO.FileAttributes]::System)) { $d.Attributes = $d.Attributes -bor [IO.FileAttributes]::System; $attrFixed++ }
                } catch { Add-Log "  设置属性失败：$dir" 'warn' }
            }
            Add-Log "检查 $checked 个文件夹：新建 $created，补写 $patched，恢复属性 $attrFixed" 'ok'
            return [pscustomobject]@{ ok = $true; message = "新建 $created / 补写 $patched / 属性 $attrFixed" }
        }
        'broken-shortcuts' {
            Add-Log '▶ 扫描失效快捷方式（不直接删除）' 'step'
            $backup = Join-Path $script:DataDir ('broken_shortcuts\' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
            $shell = New-Object -ComObject WScript.Shell
            $total = 0; $moved = 0
            foreach ($dir in (Get-ShortcutDirs)) {
                foreach ($lnk in (Get-ChildItem -LiteralPath $dir -Filter '*.lnk' -File -Recurse -ErrorAction SilentlyContinue)) {
                    $total++
                    try {
                        $sc = $shell.CreateShortcut($lnk.FullName)
                        $target = $sc.TargetPath
                        if ($target -and -not (Test-Path -LiteralPath $target)) {
                            if (-not (Test-Path -LiteralPath $backup)) { New-Item -ItemType Directory -Force -Path $backup | Out-Null }
                            $dest = Join-Path $backup $lnk.Name
                            $i = 2
                            while (Test-Path -LiteralPath $dest) {
                                $dest = Join-Path $backup ("{0}_{1}{2}" -f [IO.Path]::GetFileNameWithoutExtension($lnk.Name), $i, $lnk.Extension)
                                $i++
                            }
                            Move-Item -LiteralPath $lnk.FullName -Destination $dest -Force
                            $moved++
                            Add-Log "  移出：$($lnk.FullName)（目标：$target）"
                        }
                    } catch { }
                }
            }
            if ($moved -eq 0) { Add-Log "共检查 $total 个快捷方式，没有发现失效项" 'ok' }
            else { Add-Log "共检查 $total 个，移出失效项 $moved 个；备份在 $backup" 'ok' }
            return [pscustomobject]@{ ok = $true; message = "检查 $total，移出 $moved" }
        }
        'shortcut-icons' {
            Add-Log '▶ 检查快捷方式图标来源' 'step'
            $shell = New-Object -ComObject WScript.Shell
            $total = 0; $fixedIcon = 0
            foreach ($dir in (Get-ShortcutDirs)) {
                foreach ($lnk in (Get-ChildItem -LiteralPath $dir -Filter '*.lnk' -File -Recurse -ErrorAction SilentlyContinue)) {
                    $total++
                    try {
                        $sc = $shell.CreateShortcut($lnk.FullName)
                        $icon = [string]$sc.IconLocation
                        $path = ($icon -split ',')[0].Trim().Trim('"')
                        if ($path -and $path -notmatch '^%' -and -not (Test-Path -LiteralPath $path)) {
                            $target = $sc.TargetPath
                            if ($target -and (Test-Path -LiteralPath $target)) {
                                $sc.IconLocation = "$target,0"
                                $sc.Save()
                                $fixedIcon++
                                Add-Log "  图标重指：$($lnk.FullName) -> $target,0"
                            }
                        }
                    } catch { }
                }
            }
            Add-Log "共检查 $total 个快捷方式，重指图标 $fixedIcon 个" 'ok'
            $n = Clear-IconCache
            return [pscustomobject]@{ ok = $true; message = "重指 $fixedIcon 个，清理缓存 $n 个" }
        }
        default { throw "未知修复项：$id" }
    }
}

function Invoke-RepairRun {
    $ids = @($script:Args.ids)
    $defs = Get-RepairTaskList
    $total = $ids.Count
    $i = 0
    $ok = 0; $fail = 0; $needRestart = $false
    $summary = @()
    foreach ($id in $ids) {
        $i++
        $def = $defs | Where-Object { $_.id -eq $id } | Select-Object -First 1
        $name = $(if ($def) { $def.name } else { $id })
        Set-Stage "第 $i/$total 项：$name" ([int](($i - 1) * 100 / $total))
        Add-Log ('═' * 46) 'step'
        Add-Log "开始：$name" 'step'
        $t0 = Get-Date
        try {
            $r = Invoke-RepairItem $id
            $secs = [Math]::Round(((Get-Date) - $t0).TotalSeconds, 1)
            if ($r.ok) { $ok++ } else { $fail++ }
            if ($r.restart) { $needRestart = $true }
            $summary += [pscustomobject]@{ id = $id; name = $name; ok = [bool]$r.ok; message = $r.message; seconds = $secs; restart = [bool]$r.restart }
            Add-Log ("结束：{0}（{1} 秒）{2}" -f $name, $secs, $(if ($r.ok) { '成功' } else { '未成功' })) $(if ($r.ok) { 'ok' } else { 'warn' })
        } catch {
            $fail++
            $summary += [pscustomobject]@{ id = $id; name = $name; ok = $false; message = $_.Exception.Message; seconds = 0; restart = $false }
            Add-Log ("失败：{0} —— {1}" -f $name, $_.Exception.Message) 'error'
        }
    }
    Set-Stage '全部完成' 99
    $msg = "完成 $($ok + $fail) 项：成功 $ok，未成功 $fail"
    if ($needRestart) { $msg += '；部分项目需重启后生效' }
    Add-Log $msg 'ok'
    Complete-Task ([pscustomobject]@{ ok = $ok; fail = $fail; needRestart = $needRestart; items = @($summary); message = $msg })
}
