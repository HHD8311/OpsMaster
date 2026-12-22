# ═══════════════════════════════════════════════════════════
#  删除 / 清理类补充接口（第一批、第二批改进项）
#   共享批量删除 · 用户组成员/删除组 · 扫描一键卸载
#   USB 白名单与历史清理 · 日志数据清理 · 驱动备份包删除
#   打印机联动卸载驱动 · 注册表备份清理
# ═══════════════════════════════════════════════════════════

# ── 共享：批量删除 ───────────────────────────────────
Register-Route 'POST' '/api/share/delete-batch' {
    param($ctx)
    $names = @(B $ctx 'names' @())
    if ($names.Count -eq 0) { throw '请至少选择一个共享' }
    $ok = @(); $fail = @()
    foreach ($n in $names) {
        $name = [string]$n
        if ([string]::IsNullOrWhiteSpace($name)) { continue }
        try {
            $exists = Get-SmbShare -Name $name -ErrorAction SilentlyContinue
            if ($exists) { Remove-SmbShare -Name $name -Force -ErrorAction Stop }
            $list = @(Get-DisabledShares | Where-Object { $_.name -ne $name })
            Save-DisabledShares $list
            $ok += $name
            Write-Audit '共享' '批量删除共享' $name $true ''
            Write-SrvLog "批量删除共享 $name"
        } catch {
            $fail += [pscustomobject]@{ name = $name; error = $_.Exception.Message }
            Write-Audit '共享' '批量删除共享' $name $false $_.Exception.Message
        }
    }
    return OkJson ([pscustomobject]@{ removed = @($ok); failed = @($fail); count = @($ok).Count })
}

# ── 用户组：成员 / 移出成员 / 删除组 ─────────────────
Register-Route 'GET' '/api/groups/members' {
    param($ctx)
    $group = [string](Q $ctx 'group' '')
    if ([string]::IsNullOrWhiteSpace($group)) { throw '请指定用户组' }
    $items = @()
    foreach ($m in (Get-LocalGroupMember -Group $group -ErrorAction SilentlyContinue)) {
        $items += [pscustomobject]@{
            name = $m.Name
            short = ($m.Name -split '\\')[-1]
            type = $m.ObjectClass
            source = $m.PrincipalSource
        }
    }
    return OkJson ([pscustomobject]@{ group = $group; items = @($items); total = @($items).Count })
}

Register-Route 'POST' '/api/groups/remove-member' {
    param($ctx)
    $group = ([string](B $ctx 'group' '')).Trim()
    $member = ([string](B $ctx 'member' '')).Trim()
    if (-not $group -or -not $member) { throw '请指定用户组与成员' }
    try { Remove-LocalGroupMember -Group $group -Member $member -ErrorAction Stop }
    catch { throw "移出成员失败：$($_.Exception.Message)" }
    Write-Audit '用户组' '移出组成员' ($group + ' ← ' + $member) $true ''
    return OkJson ([pscustomobject]@{ group = $group; member = $member; removed = $true })
}

Register-Route 'POST' '/api/groups/delete' {
    param($ctx)
    $group = ([string](B $ctx 'group' '')).Trim()
    if (-not $group) { throw '请指定用户组' }
    $builtin = @('Administrators', 'Users', 'Guests', 'Power Users', 'Backup Operators', 'Remote Desktop Users',
        'Network Configuration Operators', 'Performance Monitor Users', 'Performance Log Users',
        'Distributed COM Users', 'IIS_IUSRS', 'Cryptographic Operators', 'Event Log Readers',
        'Certificate Service DCOM Access', 'Replicator', 'Remote Management Users',
        'System Managed Accounts Group', 'Device Owners', 'Storage Replica Administrators',
        'Hyper-V Administrators', 'Access Control Assistance Operators')
    if ($builtin -contains $group) { throw "「$group」是 Windows 内置用户组，不能删除" }
    $members = @(Get-LocalGroupMember -Group $group -ErrorAction SilentlyContinue)
    if ($members.Count -gt 0) { throw "组内还有 $($members.Count) 个成员，请先移出成员再删除" }
    try { Remove-LocalGroup -Name $group -ErrorAction Stop }
    catch { throw "删除用户组失败：$($_.Exception.Message)" }
    Write-Audit '用户组' '删除用户组' $group $true ''
    return OkJson ([pscustomobject]@{ group = $group; deleted = $true })
}

# ── 扫描搭档：一键卸载配置 ───────────────────────────
Register-Route 'POST' '/api/scan/uninstall' {
    param($ctx)
    $share = ([string](B $ctx 'share' 'Scan')).Trim()
    if (-not $share) { $share = 'Scan' }
    $deleteFolder = [bool](B $ctx 'deleteFolder' $false)
    $account = 'STC'
    $steps = @()
    $ok = $true

    $folder = $null
    $s = Get-SmbShare -Name $share -ErrorAction SilentlyContinue
    if ($s) {
        $folder = $s.Path
        try { Remove-SmbShare -Name $share -Force -ErrorAction Stop; $steps += "已删除共享 \\$env:COMPUTERNAME\$share" }
        catch { $ok = $false; $steps += "删除共享失败：$($_.Exception.Message)" }
    } else { $steps += '共享不存在，跳过' }

    foreach ($r in @('ScanMate-SMB-445', 'ScanMate-SMB-139', 'ScanMate-NetBIOS-137', 'ScanMate-NetBIOS-138')) {
        try { Remove-NetFirewallRule -DisplayName $r -ErrorAction SilentlyContinue | Out-Null } catch { }
    }
    $steps += '已清理扫描用的防火墙放行规则'

    if (Get-LocalUser -Name $account -ErrorAction SilentlyContinue) {
        try { Remove-LocalUser -Name $account -ErrorAction Stop; $steps += "已删除扫描账号 $account" }
        catch { $ok = $false; $steps += "删除账号失败：$($_.Exception.Message)" }
    } else { $steps += "账号 $account 不存在，跳过" }

    if (-not $folder) {
        $root = $(if (Test-Path 'D:\') { 'D:\' } else { (Split-Path -Qualifier $script:ProjectDir) + '\' })
        $folder = Join-Path $root '扫描文件夹'
    }

    if ($deleteFolder) {
        if (Test-Path -LiteralPath $folder) {
            try {
                $full = [IO.Path]::GetFullPath($folder)
                if ($full.Length -gt 4 -and $full -notmatch '^[A-Za-z]:\\$') {
                    Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction Stop
                    $steps += "已删除文件夹 $full（含扫描件）"
                } else { $ok = $false; $steps += '文件夹路径异常，已跳过删除' }
            } catch { $ok = $false; $steps += "删除文件夹失败：$($_.Exception.Message)" }
        } else { $steps += "文件夹 $folder 不存在，跳过" }
    } elseif (Test-Path -LiteralPath $folder) {
        $steps += "已保留文件夹 $folder（扫描件不删除）"
    }

    Write-Audit '扫描' '卸载扫描配置' ('\\' + $env:COMPUTERNAME + '\' + $share) $ok ($steps -join ' / ')
    return OkJson ([pscustomobject]@{ ok = $ok; steps = @($steps) })
}

# ── USB：清空白名单 / 清空历史 ───────────────────────
Register-Route 'POST' '/api/usb/whitelist/clear' {
    param($ctx)
    Write-DataJson $script:UsbWhitelistFile @()
    Write-Audit 'USB' '清空白名单' $script:UsbWhitelistFile $true ''
    return OkJson ([pscustomobject]@{ total = 0 })
}

Register-Route 'POST' '/api/usb/history/clear' {
    param($ctx)
    Write-DataJson $script:UsbHistoryFile @()
    Write-Audit 'USB' '清空历史记录' $script:UsbHistoryFile $true ''
    return OkJson ([pscustomobject]@{ total = 0 })
}

# ── 日志哨兵：清理采集数据 ───────────────────────────
Register-Route 'GET' '/api/log/data-files' {
    param($ctx)
    $items = @()
    $dir = $script:DataDir
    foreach ($f in (Get-ChildItem -LiteralPath $dir -File -ErrorAction SilentlyContinue)) {
        $ext = $f.Extension.ToLower()
        $keep = ($f.Name -eq 'latest.js' -or $f.Name -eq 'logsentry_report.html' -or $f.Name -eq 'log_latest.json' -or
                 ($f.Name -like 'analysis_*' -and $ext -eq '.txt') -or $ext -eq '.csv' -or ($f.Name -like '体检报告_*' -and $ext -eq '.html'))
        if (-not $keep) { continue }
        $items += [pscustomobject]@{ name = $f.Name; size = $f.Length; time = $f.LastWriteTime.ToString('yyyy-MM-dd HH:mm'); ext = $ext }
    }
    $sorted = @($items | Sort-Object { [string]$_.time } -Descending)
    $total = 0
    foreach ($i in $sorted) { $total += $i.size }
    return OkJson ([pscustomobject]@{ items = $sorted; total = $total; dir = $dir })
}

Register-Route 'POST' '/api/log/clean' {
    param($ctx)
    $names = @(B $ctx 'names' @())
    if ($names.Count -eq 0) { throw '请至少选择一个文件' }
    $ok = 0; $fail = @()
    $base = [IO.Path]::GetFullPath($script:DataDir).TrimEnd('\')
    foreach ($n in $names) {
        $name = [string]$n
        if ($name -match '[\\/]') { continue }
        $p = Join-Path $script:DataDir $name
        $full = [IO.Path]::GetFullPath($p)
        if (-not $full.StartsWith($base + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
        try {
            if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Force -ErrorAction Stop }
            $ok++
            Write-Audit '日志' '清理日志数据' $name $true ''
        } catch { $fail += [pscustomobject]@{ name = $name; error = $_.Exception.Message } }
    }
    return OkJson ([pscustomobject]@{ deleted = $ok; failed = @($fail) })
}

# ── 驱动备份：备份包列表（含体积）/ 删除 ─────────────
Register-Route 'GET' '/api/driver/backups-full' {
    param($ctx)
    $items = @()
    foreach ($d in (Get-ChildItem -LiteralPath $script:ProjectDir -Directory -Filter '驱动备份_*' -ErrorAction SilentlyContinue)) {
        $size = 0
        try { $size = (Get-ChildItem -LiteralPath $d.FullName -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum } catch { }
        $items += [pscustomobject]@{ name = $d.Name; path = $d.FullName; kind = '文件夹'; size = [double]$size; time = $d.LastWriteTime.ToString('yyyy-MM-dd HH:mm') }
    }
    foreach ($z in (Get-ChildItem -LiteralPath $script:ProjectDir -File -Filter '驱动备份_*.zip' -ErrorAction SilentlyContinue)) {
        $items += [pscustomobject]@{ name = $z.Name; path = $z.FullName; kind = 'ZIP 包'; size = [double]$z.Length; time = $z.LastWriteTime.ToString('yyyy-MM-dd HH:mm') }
    }
    return OkJson ([pscustomobject]@{ items = @($items | Sort-Object { [string]$_.time } -Descending) })
}

Register-Route 'POST' '/api/driver/backup/delete' {
    param($ctx)
    $names = @(B $ctx 'names' @())
    if ($names.Count -eq 0) { throw '请至少选择一个备份包' }
    $ok = 0; $fail = @()
    $root = [IO.Path]::GetFullPath($script:ProjectDir).TrimEnd('\')
    foreach ($n in $names) {
        $name = [string]$n
        if ($name -notmatch '^驱动备份_[^\\/]+$') { continue }
        $full = [IO.Path]::GetFullPath((Join-Path $script:ProjectDir $name))
        if (-not $full.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
        try {
            if (Test-Path -LiteralPath $full -PathType Container) { Remove-Item -LiteralPath $full -Recurse -Force -ErrorAction Stop }
            elseif (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Force -ErrorAction Stop }
            $ok++
            Write-Audit '驱动' '删除驱动备份包' $name $true ''
        } catch { $fail += [pscustomobject]@{ name = $name; error = $_.Exception.Message } }
    }
    return OkJson ([pscustomobject]@{ deleted = $ok; failed = @($fail) })
}

# ── 打印雷达：删除打印机并卸载驱动 / 清理孤立驱动 ───
Register-Route 'POST' '/api/printer/remove-with-driver' {
    param($ctx)
    $name = ([string](B $ctx 'name' '')).Trim()
    if (-not $name) { throw '缺少打印机名称' }
    $steps = @()
    $p = Get-Printer -Name $name -ErrorAction SilentlyContinue
    if (-not $p) { throw "打印机不存在：$name" }
    $drv = $p.DriverName
    $port = $p.PortName
    $inf = $null
    try { $inf = (Get-PrinterDriver -Name $drv -ErrorAction SilentlyContinue).InfPath } catch { }
    Remove-Printer -Name $name -ErrorAction Stop
    $steps += "已删除打印队列 $name"

    $left = @(Get-Printer -ErrorAction SilentlyContinue | Where-Object { $_.PortName -eq $port })
    if ($left.Count -eq 0 -and $port -notmatch '^(COM|LPT)\d+$' -and $port -notmatch '^USB\d+$' -and $port -notlike 'DOT4*' -and $port -notin @('PORTPROMPT:', 'FILE:', 'SHRFAX:')) {
        try { Remove-PrinterPort -Name $port -ErrorAction Stop; $steps += "已删除端口 $port" } catch { $steps += "端口 $port 未删除：$($_.Exception.Message)" }
    }
    $usedBy = @(Get-Printer -ErrorAction SilentlyContinue | Where-Object { $_.DriverName -eq $drv })
    if ($usedBy.Count -eq 0) {
        try { Remove-PrinterDriver -Name $drv -ErrorAction Stop; $steps += "已移除驱动记录 $drv" } catch { $steps += "驱动记录未移除：$($_.Exception.Message)" }
        if ($inf) {
            $base = Split-Path $inf -Leaf
            $r = Invoke-Native 'pnputil.exe' '/enum-drivers' 60000
            $pub = $null
            foreach ($line in (($r.out + "`r`n" + $r.err) -split "`r?`n")) {
                $t = $line.Trim()
                if ($t -match '^(?:发布名称|Published Name)\s*[:：]\s*(.+)$') { $pub = $matches[1].Trim() }
                elseif ($t -match '^(?:原始名称|Original Name)\s*[:：]\s*(.+)$') {
                    if ($pub -and $matches[1].Trim() -ieq $base) {
                        $d = Invoke-Native 'pnputil.exe' ("/delete-driver $pub /uninstall /force") 120000
                        $steps += "卸载驱动包 $pub（退出码 $($d.code)）"
                        break
                    }
                }
            }
        }
    } else {
        $steps += "驱动 $drv 仍被 $($usedBy.Count) 台打印机使用，已保留"
    }

    Write-Audit '打印' '删除打印机并卸载驱动' $name $true ($steps -join ' / ')
    return OkJson ([pscustomobject]@{ name = $name; steps = @($steps) })
}

Register-Route 'GET' '/api/printer/orphan-drivers' {
    param($ctx)
    $used = @()
    foreach ($p in (Get-Printer -ErrorAction SilentlyContinue)) { $used += $p.DriverName }
    $items = @()
    foreach ($d in (Get-PrinterDriver -ErrorAction SilentlyContinue)) {
        if ($used -contains $d.Name) { continue }
        # 系统内置驱动（Microsoft / Generic）不列为可清理项
        if ($d.Manufacturer -eq 'Microsoft' -or $d.Name -like 'Microsoft *' -or $d.Name -like 'Generic *') { continue }
        $items += [pscustomobject]@{ name = $d.Name; manufacturer = $d.Manufacturer; version = $d.DriverVersion; inf = $d.InfPath }
    }
    return OkJson ([pscustomobject]@{ items = @($items); total = @($items).Count })
}

Register-Route 'POST' '/api/printer/driver/remove' {
    param($ctx)
    $names = @(B $ctx 'names' @())
    if ($names.Count -eq 0) { throw '请至少选择一个驱动' }
    $ok = 0; $fail = @()
    foreach ($n in $names) {
        $name = [string]$n
        try {
            Remove-PrinterDriver -Name $name -ErrorAction Stop
            $ok++
            Write-Audit '打印' '卸载打印机驱动' $name $true ''
        } catch { $fail += [pscustomobject]@{ name = $name; error = $_.Exception.Message } }
    }
    return OkJson ([pscustomobject]@{ removed = $ok; failed = @($fail) })
}

# ── 注册表：备份列表 / 删除备份 ───────────────────────
Register-Route 'GET' '/api/registry/backups' {
    param($ctx)
    $dir = Join-Path $script:ProjDataDir 'regbackup'
    $items = @()
    if (Test-Path $dir) {
        foreach ($f in (Get-ChildItem -LiteralPath $dir -File -Filter '*.reg' -ErrorAction SilentlyContinue)) {
            $items += [pscustomobject]@{ name = $f.Name; size = $f.Length; time = $f.LastWriteTime.ToString('yyyy-MM-dd HH:mm') }
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items | Sort-Object { [string]$_.time } -Descending); dir = $dir })
}

Register-Route 'POST' '/api/registry/backup/delete' {
    param($ctx)
    $names = @(B $ctx 'names' @())
    if ($names.Count -eq 0) { throw '请至少选择一个备份' }
    $dir = [IO.Path]::GetFullPath((Join-Path $script:ProjDataDir 'regbackup')).TrimEnd('\')
    $ok = 0; $fail = @()
    foreach ($n in $names) {
        $name = [string]$n
        if ($name -match '[\\/]') { continue }
        $full = [IO.Path]::GetFullPath((Join-Path $dir $name))
        if (-not $full.StartsWith($dir + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
        try {
            if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Force -ErrorAction Stop }
            $ok++
            Write-Audit '注册表' '删除注册表备份' $name $true ''
        } catch { $fail += [pscustomobject]@{ name = $name; error = $_.Exception.Message } }
    }
    return OkJson ([pscustomobject]@{ deleted = $ok; failed = @($fail) })
}
