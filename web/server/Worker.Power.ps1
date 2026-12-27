# ═══════════════════════════════════════════════════════════
#  电源管理 Power · 状态查询 / 计划切换 / 动作 / 设置（v11.0 新增）
#  本文件只定义函数，不执行任务；Worker 进程与 Api 进程共用。
#  兼容 PowerShell 5.1（禁止 PS7 语法）
# ═══════════════════════════════════════════════════════════

function Test-PowerAdmin {
    try {
        $id = [Security.Principal.WindowsIdentity]::GetCurrent()
        $pr = New-Object Security.Principal.WindowsPrincipal($id)
        return $pr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch { return $false }
}

# ── 电源计划固定 GUID（别名在所有 Windows 版本一致） ──
$script:PowerPlanGuids = @{
    balanced   = '381b4222-f694-41f0-9685-ff5bb260df2e'
    high       = '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'
    powerSaver = 'a1841308-3541-4fab-bc81-f71556f20b4a'
    ultimate   = 'e9a42b02-d5df-448d-aa00-03f14749eb61'
}

# 常用子组 / 设置 GUID
$script:PowerSubVideo   = '7516b95f-f776-4464-8c53-06167f40cc99'
$script:PowerSetDisplay = '3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e'
$script:PowerSubSleep   = '238c9fa8-0aad-41ed-83f4-97be242c8f20'
$script:PowerSetSleep   = '29f6c1db-86da-48c5-9fdb-f2b67b1f44da'
$script:PowerSubDisk    = '0012ee47-9041-4b5d-9b77-535fba8b1442'
$script:PowerSetDisk    = '6738e2c4-e8a5-4a42-b16a-e040e769756e'
$script:PowerSubButton  = '4f971e89-eebd-4455-a8de-9e59040e7347'
$script:PowerSetLid      = '5ca83367-6e45-459f-a27b-476b1d01c936'
$script:PowerSubWireless = '19cbb8fa-5279-450e-9fac-8a3d5fedd0c1'
$script:PowerSetWireless = '12bbebe6-58d6-4636-95bb-3217ef867c1a'
$script:PowerSubPcie     = 'ee12f906-d277-404b-b6da-e5fa1a576df5'
$script:PowerSetPcie     = '501a4d13-42af-4429-9fd1-a8218c268e20'
# 唤醒时需要密码：SUB_NONE / CONSOLELOCK（0=不需要，1=需要）
$script:PowerSubNone        = 'fea3413e-7e05-4911-9a71-700331f1c294'
$script:PowerSetConsoleLock = '0e796bdb-100d-47d6-a2d5-f7d2daa51f51'

# 统一原生命令调用（Worker 用 Invoke-Capture，Api 用 Invoke-Native）
function Invoke-PowerNative([string]$file, [string]$arguments, [int]$timeoutMs = 30000) {
    if (Get-Command Invoke-Capture -CommandType Function -ErrorAction SilentlyContinue) {
        $r = Invoke-Capture $file $arguments $timeoutMs
        return [pscustomobject]@{ code = [int]$r.code; text = [string]$r.text }
    }
    $r = Invoke-Native $file $arguments $timeoutMs
    return [pscustomobject]@{ code = [int]$r.code; text = ([string]$r.out + "`r`n" + [string]$r.err) }
}

# 读取请求字段（兼容 hashtable 与 PSCustomObject）
function Get-PowerField($obj, [string]$name) {
    if ($null -eq $obj) { return $null }
    if ($obj -is [System.Collections.IDictionary]) {
        if ($obj.Contains($name)) { return $obj[$name] }
        return $null
    }
    $p = $obj.PSObject.Properties[$name]
    if ($null -ne $p) { return $p.Value }
    return $null
}

# 解析 powercfg /getactivescheme：中英文输出都形如 "GUID: xxxx  (名称)"
function Get-PowerActiveScheme {
    $guid = ''; $name = ''
    try {
        $r = Invoke-PowerNative 'powercfg.exe' '/getactivescheme' 20000
        $m = [regex]::Match($r.text, '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\(([^)]*)\)')
        if ($m.Success) {
            $guid = $m.Groups[1].Value.ToLowerInvariant()
            $name = $m.Groups[2].Value.Trim()
        }
    } catch { }
    return [pscustomobject]@{ guid = $guid; name = $name }
}

# 解析某设置的交流/直流索引（秒）；不存在时返回 $null
function Get-PowerIndexPair([string]$subGuid, [string]$setGuid) {
    $ac = $null; $dc = $null
    try {
        $r = Invoke-PowerNative 'powercfg.exe' (" /q SCHEME_CURRENT {0} {1}" -f $subGuid, $setGuid) 20000
        if ($r.code -eq 0 -or $r.text) {
            $ma = [regex]::Match($r.text, '当前交流电源设置索引\s*[:：]\s*(0x[0-9a-fA-F]+|\d+)')
            $md = [regex]::Match($r.text, '当前直流电源设置索引\s*[:：]\s*(0x[0-9a-fA-F]+|\d+)')
            if ($ma.Success) { $ac = Convert-PowerIndexValue $ma.Groups[1].Value }
            if ($md.Success) { $dc = Convert-PowerIndexValue $md.Groups[1].Value }
        }
    } catch { }
    return [pscustomobject]@{ ac = $ac; dc = $dc }
}

function Convert-PowerIndexValue([string]$v) {
    try {
        if ($v -match '^0x[0-9a-fA-F]+$') { return [Convert]::ToInt32($v, 16) }
        return [int]$v
    } catch { return $null }
}

# 秒转分钟（0 表示从不，保持 0）
function Convert-PowerSecondsToMinutes($sec) {
    if ($null -eq $sec) { return $null }
    $s = [int]$sec
    if ($s -le 0) { return 0 }
    return [int][Math]::Round($s / 60.0)
}

# ── 睡眠能力（powercfg /a 解析，返回文本数组） ──
function Get-PowerSleepStates {
    $out = New-Object System.Collections.ArrayList
    try {
        $r = Invoke-PowerNative 'powercfg.exe' '/a' 20000
        $lines = @($r.text -split "`r?`n")
        $section = ''
        $lastState = ''
        foreach ($raw in $lines) {
            $line = $raw.Trim()
            if (-not $line) { continue }
            # 注意：“没有以下睡眠状态”包含“有以下睡眠状态”子串，必须先判 no；同时兼容英文系统
            if ($line -match '没有以下睡眠状态|无以下睡眠状态|没有以下休眠|not available on this system|are not available') { $section = 'no'; continue }
            if ($line -match '有以下睡眠状态|有以下休眠|following sleep states are available|sleep states available on this system') { $section = 'ok'; continue }
            if ($line -match '此系统上有|以下休眠状态|以下睡眠|sleep states') { continue }
            # 状态行以状态名开头且不以句号结尾；原因行（如“休眠不可用。”）带句号
            $isState = ($line -match '^(待机|休眠|快速启动|混合睡眠|休眠文件|S0|S1|S2|S3|S4|Hibernate|Standby|Fast Startup|Hybrid)') -and ($line -notmatch '。\s*$')
            if ($isState) {
                $prefix = $(if ($section -eq 'ok') { '可用' } else { '不可用' })
                $lastState = $line
                [void]$out.Add($line + ' · ' + $prefix)
            } elseif ($section -eq 'no' -and $lastState -and ($raw -match '^\s+\S')) {
                # 紧跟状态行的原因（如“系统固件不支持此待机状态。”）
                if ($out.Count -gt 0) {
                    $out[$out.Count - 1] = $out[$out.Count - 1] + '（' + $line + '）'
                }
            }
        }
    } catch { }
    return @($out)
}

# ── 电池：root\wmi 带 3 秒超时，失败/无电池返回 present=false ──
function Get-PowerBattery {
    $b = [pscustomobject]@{
        present = $false; status = ''; chargePercent = $null
        designCapacity = $null; fullChargedCapacity = $null; mappedCapacity = $null
        healthPercent = $null; name = ''
    }
    try {
        $static = $null; $full = $null; $bs = $null; $win = $null

        $q1 = New-Object System.Management.ManagementObjectSearcher('root\wmi', 'SELECT * FROM BatteryStaticData')
        try { $q1.Options.Timeout = [TimeSpan]::FromSeconds(3) } catch { }
        foreach ($o in $q1.Get()) { $static = $o; break }

        $q2 = New-Object System.Management.ManagementObjectSearcher('root\wmi', 'SELECT * FROM BatteryFullChargedCapacity')
        try { $q2.Options.Timeout = [TimeSpan]::FromSeconds(3) } catch { }
        foreach ($o in $q2.Get()) { $full = $o; break }

        $q3 = New-Object System.Management.ManagementObjectSearcher('root\wmi', 'SELECT * FROM BatteryStatus')
        try { $q3.Options.Timeout = [TimeSpan]::FromSeconds(3) } catch { }
        foreach ($o in $q3.Get()) { $bs = $o; break }

        $q4 = New-Object System.Management.ManagementObjectSearcher('root\cimv2', 'SELECT EstimatedChargeRemaining,BatteryStatus,Name FROM Win32_Battery')
        try { $q4.Options.Timeout = [TimeSpan]::FromSeconds(3) } catch { }
        foreach ($o in $q4.Get()) { $win = $o; break }

        # 台式机/无电池设备可能仍返回空的 BatteryStatus 占位实例（PNP0C0A），
        # 必须有容量/在线/充放电等实质证据才判定为有电池
        $hasEvidence = $false
        if ($null -ne $win) { $hasEvidence = $true }
        if ($null -ne $static) {
            try { if ([int64]$static.DesignedCapacity -gt 0) { $hasEvidence = $true } } catch { }
        }
        if ($null -ne $full) {
            try { if ([int64]$full.FullChargedCapacity -gt 0) { $hasEvidence = $true } } catch { }
        }
        if ($null -ne $bs) {
            try {
                if ([bool]$bs.Charging -or [bool]$bs.Discharging -or [bool]$bs.PowerOnline -or [int64]$bs.RemainingCapacity -gt 0) {
                    $hasEvidence = $true
                }
            } catch { }
        }
        if (-not $hasEvidence) { return $b }
        $b.present = $true

        $design = $null; $fullCap = $null
        if ($null -ne $static) {
            try { $design = [int64]$static.DesignedCapacity } catch { }
            try { if ($static.Name) { $b.name = [string]$static.Name } } catch { }
            if (-not $b.name) {
                try { if ($static.DeviceName) { $b.name = [string]$static.DeviceName } } catch { }
            }
        }
        if ($null -ne $full) {
            try { $fullCap = [int64]$full.FullChargedCapacity } catch { }
        }
        $b.designCapacity = $design
        $b.fullChargedCapacity = $fullCap
        $b.mappedCapacity = $fullCap
        if ($design -and $fullCap -and $design -gt 0) {
            $hp = [int][Math]::Round($fullCap * 100.0 / $design)
            if ($hp -gt 100) { $hp = 100 }
            if ($hp -ge 0) { $b.healthPercent = $hp }
        }

        $pct = $null; $statusText = ''
        if ($null -ne $win) {
            try { $pct = [int]$win.EstimatedChargeRemaining } catch { }
            try {
                $code = [int]$win.BatteryStatus
                switch ($code) {
                    1 { $statusText = '使用电池（放电中）' }
                    2 { $statusText = '已接通电源' }
                    3 { $statusText = '充电中' }
                    4 { $statusText = '充电中（电量高）' }
                    5 { $statusText = '电量严重不足' }
                    6 { $statusText = '充电中' }
                    7 { $statusText = '充电中' }
                    8 { $statusText = '充电中（电量低）' }
                    9 { $statusText = '充电中（电量严重不足）' }
                    10 { $statusText = '未接电池/未知' }
                    11 { $statusText = '电池已充满' }
                    default { $statusText = '状态未知' }
                }
            } catch { }
        }
        if ($null -eq $pct -and $null -ne $bs) {
            try {
                $rem = [int64]$bs.RemainingCapacity
                if ($fullCap -and $fullCap -gt 0) { $pct = [int][Math]::Round($rem * 100.0 / $fullCap) }
            } catch { }
        }
        if ($null -ne $bs) {
            try {
                $charging = [bool]$bs.Charging
                $discharging = [bool]$bs.Discharging
                $online = [bool]$bs.PowerOnline
                if ($charging) { $statusText = '充电中' }
                elseif ($discharging) { $statusText = '使用电池（放电中）' }
                elseif ($online) { $statusText = '已接通电源（未充电）' }
            } catch { }
        }
        $b.chargePercent = $pct
        if (-not $statusText) { $statusText = '状态未知' }
        $b.status = $statusText
        return $b
    } catch {
        $b.present = $false
        $b.status = '电池信息读取失败：' + $_.Exception.Message
        return $b
    }
}

# ── 完整状态 ──
function Get-PowerStatus {
    $active = Get-PowerActiveScheme

    $schemes = @()
    try {
        $r = Invoke-PowerNative 'powercfg.exe' '/list' 20000
        foreach ($ln in @($r.text -split "`r?`n")) {
            $m = [regex]::Match($ln, '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\(([^)]*)\)')
            if (-not $m.Success) { continue }
            $g = $m.Groups[1].Value.ToLowerInvariant()
            $schemes += [pscustomobject]@{
                guid   = $g
                name   = $m.Groups[2].Value.Trim()
                active = ($ln -match '\*')
            }
        }
    } catch { }

    $sleepStates = Get-PowerSleepStates

    # 休眠是否开启：hiberfil.sys 存在 / 注册表 / /a 可用区
    $hiberfilPath = Join-Path $env:SystemDrive 'hiberfil.sys'
    $hiberfilSize = [int64]0
    if (Test-Path -LiteralPath $hiberfilPath) {
        try { $hiberfilSize = [int64](Get-Item -LiteralPath $hiberfilPath -Force).Length } catch { }
    }
    $hibernateEnabled = ($hiberfilSize -gt 0)
    try {
        $hv = Get-ItemPropertyValue -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\Power' -Name HibernateEnabled -ErrorAction SilentlyContinue
        if ($null -ne $hv) { $hibernateEnabled = ([int]$hv -eq 1) }
    } catch { }
    if (-not $hibernateEnabled -and ($sleepStates -join "`n") -match '休眠 · 可用') { $hibernateEnabled = $true }

    # 快速启动（注册表；值缺失时系统默认开启）
    $fastStartup = $true
    try {
        $fv = Get-ItemPropertyValue -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -Name HiberbootEnabled -ErrorAction Stop
        $fastStartup = ([int]$fv -eq 1)
    } catch { $fastStartup = $true }

    $monitor = Get-PowerIndexPair $script:PowerSubVideo $script:PowerSetDisplay
    $sleep = Get-PowerIndexPair $script:PowerSubSleep $script:PowerSetSleep
    $disk = Get-PowerIndexPair $script:PowerSubDisk $script:PowerSetDisk
    $lid = Get-PowerIndexPair $script:PowerSubButton $script:PowerSetLid
    $wireless = Get-PowerIndexPair $script:PowerSubWireless $script:PowerSetWireless
    $pcie = Get-PowerIndexPair $script:PowerSubPcie $script:PowerSetPcie
    # CONSOLELOCK 默认隐藏，query 不返回索引；先取消隐藏（需管理员，失败则忽略，写入仍可成功）
    try { Invoke-PowerNative 'powercfg.exe' '-attributes SUB_NONE CONSOLELOCK -ATTRIB_HIDE' 10000 | Out-Null } catch { }
    $consoleLock = Get-PowerIndexPair $script:PowerSubNone $script:PowerSetConsoleLock

    return [pscustomobject]@{
        activeScheme  = [pscustomobject]@{ guid = $active.guid; name = $active.name }
        schemes       = $schemes
        sleepStates   = $sleepStates
        hibernateEnabled = [bool]$hibernateEnabled
        hiberfilSize  = $hiberfilSize
        fastStartup   = [bool]$fastStartup
        battery       = (Get-PowerBattery)
        monitorAc     = Convert-PowerSecondsToMinutes $monitor.ac
        monitorDc     = Convert-PowerSecondsToMinutes $monitor.dc
        sleepAc       = Convert-PowerSecondsToMinutes $sleep.ac
        sleepDc       = Convert-PowerSecondsToMinutes $sleep.dc
        diskAc        = Convert-PowerSecondsToMinutes $disk.ac
        diskDc        = Convert-PowerSecondsToMinutes $disk.dc
        lidAc         = $lid.ac
        lidDc         = $lid.dc
        wireless      = $wireless.ac
        pcie          = $pcie.ac
        consoleLockAc = $consoleLock.ac
        consoleLockDc = $consoleLock.dc
        consoleLock   = ($consoleLock.ac -eq 1 -or $consoleLock.dc -eq 1)
        admin         = (Test-PowerAdmin)
    }
}

# ── 切换电源计划（支持别名 / GUID；卓越性能不存在则复制创建） ──
function Set-PowerPlan([string]$aliasOrGuid) {
    if ([string]::IsNullOrWhiteSpace($aliasOrGuid)) { throw '请指定电源计划' }
    $key = $aliasOrGuid.Trim().ToLowerInvariant()
    $guid = ''
    if ($key -match '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$') {
        $guid = $key
    } elseif ($script:PowerPlanGuids.ContainsKey($key)) {
        $guid = $script:PowerPlanGuids[$key]
    } elseif ($key -in @('power-saver', 'powersaver', '节能')) {
        $guid = $script:PowerPlanGuids.powerSaver
    } elseif ($key -in @('high', 'highperformance', '高性能')) {
        $guid = $script:PowerPlanGuids.high
    } elseif ($key -in @('balanced', '平衡')) {
        $guid = $script:PowerPlanGuids.balanced
    } else {
        throw "不支持的电源计划：$aliasOrGuid（可选 balanced/high/powerSaver/ultimate 或 GUID）"
    }

    $r = Invoke-PowerNative 'powercfg.exe' (" /setactive " + $guid) 30000
    if ($r.code -ne 0) {
        # 卓越性能：模板 GUID 不存在时 duplicatescheme 创建后再激活
        if ($guid -eq $script:PowerPlanGuids.ultimate -or $key -eq 'ultimate') {
            $d = Invoke-PowerNative 'powercfg.exe' (" -duplicatescheme " + $script:PowerPlanGuids.ultimate) 30000
            $m = [regex]::Match($d.text, '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})')
            if (-not $m.Success) {
                throw ('卓越性能计划创建失败：' + $d.text.Trim())
            }
            $guid = $m.Groups[1].Value.ToLowerInvariant()
            $r = Invoke-PowerNative 'powercfg.exe' (" /setactive " + $guid) 30000
        }
        if ($r.code -ne 0) { throw ('切换电源计划失败：' + $r.text.Trim()) }
    }
    Start-Sleep -Milliseconds 400
    $active = Get-PowerActiveScheme
    return [pscustomobject]@{ guid = $active.guid; name = $active.name }
}

# ── 电源动作（Worker 可直接执行；Api 层对关机/重启要求 confirm=true） ──
function Invoke-PowerAction([string]$action) {
    $a = ([string]$action).Trim().ToLowerInvariant()
    switch ($a) {
        'sleep' {
            $r = Invoke-PowerNative 'powercfg.exe' '/standby' 20000
            return [pscustomobject]@{ action = 'sleep'; ok = ($r.code -eq 0); code = $r.code; message = '正在进入睡眠…' }
        }
        'hibernate' {
            Invoke-PowerNative 'powercfg.exe' '/hibernate on' 20000 | Out-Null
            $r = Invoke-PowerNative 'shutdown.exe' '/h' 20000
            return [pscustomobject]@{ action = 'hibernate'; ok = ($r.code -eq 0); code = $r.code; message = '正在进入休眠…' }
        }
        'shutdown' {
            $r = Invoke-PowerNative 'shutdown.exe' '/s /t 30 /c "OpsMaster 即将关机，运行 shutdown /a 取消"' 20000
            return [pscustomobject]@{ action = 'shutdown'; ok = ($r.code -eq 0); code = $r.code; message = '已安排 30 秒后关机，可运行 shutdown /a 取消' }
        }
        'restart' {
            $r = Invoke-PowerNative 'shutdown.exe' '/r /t 30 /c "OpsMaster 即将重启，运行 shutdown /a 取消"' 20000
            return [pscustomobject]@{ action = 'restart'; ok = ($r.code -eq 0); code = $r.code; message = '已安排 30 秒后重启，可运行 shutdown /a 取消' }
        }
        default { throw "不支持的电源动作：$action" }
    }
}

# ── 电源设置（字段白名单；兼容 hashtable / PSCustomObject） ──
function Set-PowerSettings($s) {
    $results = New-Object System.Collections.ArrayList
    $needSetActive = $false

    function Add-PowerResult([string]$key, [bool]$ok, [string]$message) {
        [void]$results.Add([pscustomobject]@{ key = $key; ok = $ok; message = $message })
    }

    # 分钟超时：powercfg /change
    $timeoutMap = @{
        monitorAc = @{ alias = 'monitor-timeout-ac'; label = '显示器关闭（接通电源）' }
        monitorDc = @{ alias = 'monitor-timeout-dc'; label = '显示器关闭（电池）' }
        sleepAc   = @{ alias = 'standby-timeout-ac'; label = '计算机睡眠（接通电源）' }
        sleepDc   = @{ alias = 'standby-timeout-dc'; label = '计算机睡眠（电池）' }
        diskAc    = @{ alias = 'disk-timeout-ac'; label = '硬盘关闭（接通电源）' }
        diskDc    = @{ alias = 'disk-timeout-dc'; label = '硬盘关闭（电池）' }
    }
    foreach ($k in @('monitorAc', 'monitorDc', 'sleepAc', 'sleepDc', 'diskAc', 'diskDc')) {
        $v = Get-PowerField $s $k
        if ($null -eq $v) { continue }
        $mins = 0
        if (-not [int]::TryParse([string]$v, [ref]$mins)) {
            Add-PowerResult $k $false '分钟数不合法'
            continue
        }
        if ($mins -lt 0) { $mins = 0 }
        $r = Invoke-PowerNative 'powercfg.exe' (" /change {0} {1}" -f $timeoutMap[$k].alias, $mins) 20000
        if ($r.code -eq 0) {
            Add-PowerResult $k $true ($timeoutMap[$k].label + ' = ' + $(if ($mins -eq 0) { '从不' } else { $mins.ToString() + ' 分钟' }))
        } else {
            Add-PowerResult $k $false ($timeoutMap[$k].label + ' 设置失败：' + $r.text.Trim())
        }
    }

    # 合盖动作 / 无线 / PCIe：setacvalueindex + setdcvalueindex
    $indexMap = @{
        lidAc      = @{ sub = $script:PowerSubButton; set = $script:PowerSetLid; dc = $false; label = '合盖动作（接通电源）' }
        lidDc      = @{ sub = $script:PowerSubButton; set = $script:PowerSetLid; dc = $true;  label = '合盖动作（电池）' }
        wireless   = @{ sub = $script:PowerSubWireless; set = $script:PowerSetWireless; dc = $false; label = '无线适配器节能' }
        pcie       = @{ sub = $script:PowerSubPcie; set = $script:PowerSetPcie; dc = $false; label = 'PCIe 链接状态电源管理' }
    }
    foreach ($k in @('lidAc', 'lidDc', 'wireless', 'pcie')) {
        $v = Get-PowerField $s $k
        if ($null -eq $v) { continue }
        $val = 0
        if (-not [int]::TryParse([string]$v, [ref]$val)) {
            Add-PowerResult $k $false '取值不合法（应为整数）'
            continue
        }
        if ($val -lt 0 -or $val -gt 3) {
            Add-PowerResult $k $false '取值超出范围（0-3）'
            continue
        }
        $cfg = $indexMap[$k]
        $acOrDc = $(if ($cfg.dc) { 'dc' } else { 'ac' })
        # 注意：不能用 `v 转义（会被解释成垂直制表符），用字符串拼接
        $args = (' /set' + $acOrDc + 'valueindex SCHEME_CURRENT {0} {1} {2}') -f $cfg.sub, $cfg.set, $val
        $r = Invoke-PowerNative 'powercfg.exe' $args 20000
        if ($r.code -eq 0) {
            Add-PowerResult $k $true ($cfg.label + ' = ' + $val)
            $needSetActive = $true
        } else {
            Add-PowerResult $k $false ($cfg.label + ' 设置失败（可能本机不支持）：' + $r.text.Trim())
        }
    }

    # 休眠开关
    $hib = Get-PowerField $s 'hibernate'
    if ($null -ne $hib) {
        $on = [bool]$hib
        $r = Invoke-PowerNative 'powercfg.exe' $(if ($on) { ' /hibernate on' } else { ' /hibernate off' }) 30000
        if ($r.code -eq 0) {
            Add-PowerResult 'hibernate' $true $(if ($on) { '已开启休眠' } else { '已关闭休眠（hiberfil.sys 将被移除，快速启动同步关闭）' })
        } else {
            Add-PowerResult 'hibernate' $false ('休眠开关设置失败：' + $r.text.Trim())
        }
    }

    # 快速启动（注册表；开启时确保休眠可用）
    $fs = Get-PowerField $s 'fastStartup'
    if ($null -ne $fs) {
        $on = [bool]$fs
        try {
            if ($on) {
                Invoke-PowerNative 'powercfg.exe' '/hibernate on' 30000 | Out-Null
            }
            $key = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power'
            if (-not (Test-Path $key)) { New-Item -Path $key -Force | Out-Null }
            New-ItemProperty -Path $key -Name 'HiberbootEnabled' -Value $(if ($on) { 1 } else { 0 }) -PropertyType DWord -Force | Out-Null
            Add-PowerResult 'fastStartup' $true $(if ($on) { '已开启快速启动' } else { '已关闭快速启动' })
        } catch {
            Add-PowerResult 'fastStartup' $false ('快速启动设置失败（需要管理员权限）：' + $_.Exception.Message)
        }
    }

    # 唤醒后需要密码：AC/DC 均设置为 0/1
    $cl = Get-PowerField $s 'consoleLock'
    if ($null -ne $cl) {
        $val = if ([bool]$cl) { 1 } else { 0 }
        $okAll = $true
        foreach ($acOrDc in @('ac', 'dc')) {
            $args = (' /set' + $acOrDc + 'valueindex SCHEME_CURRENT {0} {1} {2}') -f $script:PowerSubNone, $script:PowerSetConsoleLock, $val
            $r = Invoke-PowerNative 'powercfg.exe' $args 20000
            if ($r.code -ne 0) { $okAll = $false }
        }
        if ($okAll) {
            Invoke-PowerNative 'powercfg.exe' '/setactive SCHEME_CURRENT' 20000 | Out-Null
            Add-PowerResult 'consoleLock' $true $(if ($val -eq 1) { '唤醒后需要密码' } else { '唤醒后不需要密码' })
        } else {
            Add-PowerResult 'consoleLock' $false '唤醒密码设置失败（可能需要管理员权限）'
        }
    }

    if ($needSetActive) {
        Invoke-PowerNative 'powercfg.exe' '/setactive SCHEME_CURRENT' 20000 | Out-Null
    }

    $ok = $true
    foreach ($r in $results) { if (-not $r.ok) { $ok = $false } }
    return [pscustomobject]@{
        ok        = $ok
        results   = @($results)
        status    = (Get-PowerStatus)
    }
}
