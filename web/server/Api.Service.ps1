# ═══════════════════════════════════════════════════════════
#  服务医生 ServiceMedic · 接口（v10.8 新增）
#  · 服务清单：状态 / 启动类型 / 登录身份 / 依赖（注册表 + SCM，不依赖 WMI）
#  · 服务诊断：启动类型、依赖链、可执行文件、ServiceDll、账户、端口、
#    Server/SMB 专项、系统事件日志（Service Control Manager）
#  · 一键修复：改启动类型、启动服务与依赖、启用被禁用的依赖、补引号、
#    改回 LocalSystem、SMB 依赖修复
# ═══════════════════════════════════════════════════════════

try { Add-Type -AssemblyName System.ServiceProcess -ErrorAction Stop } catch { }

# 显示名常写成「@%SystemRoot%\system32\xxx.dll,-1001」的间接字符串，用 shlwapi 解析成人话
try {
    if (-not ('OpsSvc.Native' -as [type])) {
        Add-Type -Namespace OpsSvc -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
public static extern int SHLoadIndirectString(string src, System.Text.StringBuilder outBuf, int cch, System.IntPtr reserved);
'@
    }
} catch { }

function ConvertTo-SvcDisplay([string]$text) {
    if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    if (-not $text.StartsWith('@')) { return $text }
    try {
        $sb = New-Object System.Text.StringBuilder 1024
        if ([OpsSvc.Native]::SHLoadIndirectString($text, $sb, $sb.Capacity, [IntPtr]::Zero) -eq 0 -and $sb.Length -gt 0) {
            return $sb.ToString()
        }
    } catch { }
    return $text
}

$script:SvcCache = $null
$script:SvcCacheAt = [datetime]::MinValue

# ── 文本映射 ─────────────────────────────────────────
function Get-SvcStateText([string]$s) {
    switch ($s) {
        'Running' { return '运行中' }
        'Stopped' { return '已停止' }
        'StartPending' { return '启动中' }
        'StopPending' { return '停止中' }
        'Paused' { return '已暂停' }
        'PausePending' { return '暂停中' }
        'ContinuePending' { return '恢复中' }
        'Missing' { return '不存在/待删除' }
        default { return '未知' }
    }
}

function Get-SvcStartText([int]$start, [bool]$delayed) {
    switch ($start) {
        0 { return '引导启动' }
        1 { return '系统启动' }
        2 { if ($delayed) { return '自动（延迟）' } else { return '自动' } }
        3 { return '手动' }
        4 { return '已禁用' }
        default { return '未知' }
    }
}

function Get-SvcTypeText([int]$type) {
    if ($type -eq 0) { return '未知' }
    if ($type -band 0x02) { return '文件系统驱动' }
    if ($type -band 0x01) { return '内核驱动' }
    if ($type -band 0x08) { return '识别器驱动' }
    if ($type -band 0x04) { return '适配器驱动' }
    if ($type -band 0x100) { return '交互式服务' }
    if ($type -band 0x20) { return '共享进程服务' }
    if ($type -band 0x10) { return '独立进程服务' }
    if ($type -band 0x200) { return '打包服务' }
    return '服务'
}

function Get-SvcAccountText([string]$acc) {
    if ([string]::IsNullOrWhiteSpace($acc)) { return 'LocalSystem' }
    if ($acc -ieq 'LocalSystem') { return 'LocalSystem' }
    if ($acc -ieq 'NT AUTHORITY\LocalService') { return 'LocalService' }
    if ($acc -ieq 'NT AUTHORITY\NetworkService') { return 'NetworkService' }
    return $acc
}

# ── 服务清单 ─────────────────────────────────────────
function Get-SvcAll([switch]$Refresh) {
    if (-not $Refresh -and $null -ne $script:SvcCache -and ((Get-Date) - $script:SvcCacheAt).TotalSeconds -lt 8) {
        return $script:SvcCache
    }
    $list = New-Object System.Collections.ArrayList
    $key = $null
    try { $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services') } catch { }
    if ($null -eq $key) { return @() }

    foreach ($name in $key.GetSubKeyNames()) {
        $sk = $null
        try { $sk = $key.OpenSubKey($name) } catch { }
        if ($null -eq $sk) { continue }
        try {
            $type = 0
            try { $type = [int]$sk.GetValue('Type', 0) } catch { $type = 0 }
            if ($type -eq 0) { continue }

            $start = -1
            try { $start = [int]$sk.GetValue('Start', -1) } catch { }
            $delayed = $false
            try { if ([int]$sk.GetValue('DelayedAutoStart', 0) -eq 1) { $delayed = $true } } catch { }

            $imagePath = ''
            try { $imagePath = [string]$sk.GetValue('ImagePath', '') } catch { }
            $account = ''
            try { $account = [string]$sk.GetValue('ObjectName', '') } catch { }
            $display = ''
            try { $display = [string]$sk.GetValue('DisplayName', '') } catch { }
            if ([string]::IsNullOrWhiteSpace($display)) { $display = $name }
            else { $display = ConvertTo-SvcDisplay $display }
            $desc = ''
            try { $desc = ConvertTo-SvcDisplay ([string]$sk.GetValue('Description', '')) } catch { }
            $deps = @()
            try { $d = $sk.GetValue('DependOnService', @()); if ($null -ne $d) { $deps = @($d) } } catch { }
            $serviceDll = ''
            if ($imagePath -match 'svchost') {
                try {
                    $pk = $sk.OpenSubKey('Parameters')
                    if ($null -ne $pk) { $serviceDll = [string]$pk.GetValue('ServiceDll', ''); $pk.Close() }
                } catch { }
            }

            $stateRaw = 'Unknown'
            try {
                $sc = New-Object System.ServiceProcess.ServiceController($name)
                $stateRaw = $sc.Status.ToString()
                $sc.Close()
            } catch { $stateRaw = 'Missing' }

            $isDriver = (($type -band 0x0F) -ne 0)
            $abnormal = ((-not $isDriver) -and $start -ge 0 -and $start -le 2 -and $stateRaw -ne 'Running')

            [void]$list.Add([pscustomobject]@{
                name        = $name
                display     = $display
                state       = (Get-SvcStateText $stateRaw)
                stateRaw    = $stateRaw
                start       = $start
                startText   = (Get-SvcStartText $start $delayed)
                delayed     = $delayed
                account     = (Get-SvcAccountText $account)
                accountRaw  = $account
                imagePath   = $imagePath
                serviceDll  = $serviceDll
                deps        = @($deps)
                type        = $type
                typeText    = (Get-SvcTypeText $type)
                isDriver    = $isDriver
                desc        = $desc
                abnormal    = $abnormal
            })
        } catch { }
        finally { try { if ($null -ne $sk) { $sk.Close() } } catch { } }
    }
    try { $key.Close() } catch { }

    $arr = @($list | Sort-Object display)
    $script:SvcCache = $arr
    $script:SvcCacheAt = Get-Date
    return $arr
}

function Find-Svc($all, [string]$name) {
    if ([string]::IsNullOrWhiteSpace($name)) { return $null }
    foreach ($s in $all) { if ($s.name -ieq $name) { return $s } }
    return $null
}

# ── 可执行文件解析 ───────────────────────────────────
function ConvertTo-SvcExe([string]$imagePath) {
    $quoted = $false
    $spaceNoQuote = $false
    $raw = ''
    if ($null -ne $imagePath) { $raw = $imagePath.Trim() }
    if ($raw.Length -eq 0) { return [pscustomobject]@{ path = ''; quoted = $false; spaceNoQuote = $false } }

    if ($raw.StartsWith('"')) {
        $quoted = $true
        $end = $raw.IndexOf('"', 1)
        if ($end -gt 1) { $raw = $raw.Substring(1, $end - 1) } else { $raw = $raw.Trim('"') }
        try { $raw = [Environment]::ExpandEnvironmentVariables($raw) } catch { }
        $raw = ConvertTo-SvcFullPath $raw
        return [pscustomobject]@{ path = $raw; quoted = $true; spaceNoQuote = $false }
    }

    # 未加引号：整串就是一个真实文件（路径本身含空格）也算「没加引号」
    $whole = ''
    try { $whole = [Environment]::ExpandEnvironmentVariables($raw) } catch { $whole = $raw }
    $whole = ConvertTo-SvcFullPath $whole
    if (Test-Path -LiteralPath $whole -PathType Leaf) {
        return [pscustomobject]@{ path = $whole; quoted = $false; spaceNoQuote = ($whole.IndexOf(' ') -gt 0) }
    }

    # svchost.exe -k netsvcs / xxx.exe -service：切到 .exe 为止
    $head = $raw
    $exeIdx = $raw.IndexOf('.exe', [StringComparison]::OrdinalIgnoreCase)
    if ($exeIdx -gt 0) { $head = $raw.Substring(0, $exeIdx + 4) }
    else {
        $sp = $raw.IndexOf(' ')
        if ($sp -gt 0) { $head = $raw.Substring(0, $sp) }
    }
    $path = ''
    try { $path = [Environment]::ExpandEnvironmentVariables($head) } catch { $path = $head }
    $path = ConvertTo-SvcFullPath $path
    return [pscustomobject]@{ path = $path; quoted = $false; spaceNoQuote = ($path.IndexOf(' ') -gt 0) }
}

function ConvertTo-SvcFullPath([string]$p) {
    $raw = $p
    if ($null -eq $raw) { return '' }
    if ($raw.StartsWith('\??\')) { $raw = $raw.Substring(4) }
    if ($raw -like '\SystemRoot\*') { $raw = Join-Path $env:windir $raw.Substring(12) }
    elseif ($raw -like '\System32\*') { $raw = Join-Path $env:windir $raw.Substring(1) }
    elseif ($raw -like 'system32\*') { $raw = Join-Path $env:windir $raw }
    if ($raw -notmatch '^[a-zA-Z]:' -and -not $raw.StartsWith('\\')) { $raw = Join-Path $env:windir $raw }
    return $raw
}

# ── 端口占用 ─────────────────────────────────────────
function Get-PortOwners {
    $map = @{}
    try {
        $r = Invoke-Native 'netstat.exe' '-ano -p tcp' 8000
        foreach ($line in (($r.out + "`r`n" + $r.err) -split "`r?`n")) {
            $t = $line.Trim()
            if ($t -notmatch '^TCP\s') { continue }
            $parts = $t -split '\s+'
            if ($parts.Count -lt 5) { continue }
            if ($parts[3] -notmatch 'LISTEN') { continue }
            $local = $parts[1]
            $idx = $local.LastIndexOf(':')
            if ($idx -le 0) { continue }
            $port = 0
            if (-not [int]::TryParse($local.Substring($idx + 1), [ref]$port)) { continue }
            $pid2 = 0
            if (-not [int]::TryParse($parts[4], [ref]$pid2)) { continue }
            if (-not $map.ContainsKey($port)) { $map[$port] = $pid2 }
        }
    } catch { }
    return $map
}

function Get-ProcName([int]$procId) {
    try { return (Get-Process -Id $procId -ErrorAction Stop).ProcessName } catch { return '未知' }
}

# ── 诊断 ─────────────────────────────────────────────
$script:ScmHints = @{
    7000 = '服务因「系统找不到指定的文件」无法启动 —— 可执行文件被删/被杀软隔离，或 ImagePath 写错'
    7001 = '依赖服务无法启动 —— 先修依赖链（「启用/启动依赖」）'
    7003 = '服务登录身份无效 —— 改回 LocalSystem 或重设账户密码'
    7005 = '服务账户权限不足'
    7009 = '等待服务连接超时（30 秒）—— 服务卡在初始化，常见于数据库/磁盘/网络挂载'
    7011 = '等待服务事务响应超时 —— 服务内部死锁或磁盘 IO 卡住'
    7023 = '服务终止并返回错误码 —— 看应用程序日志里对应进程的崩溃记录'
    7024 = '服务因特定于服务的错误终止 —— 多为程序自身配置/数据文件问题'
    7031 = '服务意外终止，系统将重新启动它 —— 程序崩溃，建议升级/重装'
    7034 = '服务意外终止 —— 重点看进程崩溃日志'
    7038 = '服务无法使用当前配置的密码登录 —— 账户密码已改或已过期'
    7045 = '系统安装了新服务 —— 若时间点异常，需核查是否为第三方软件/可疑程序'
}

$script:DepNote = @{
    'SamSS'      = '安全账户管理器，被禁用/停止后 Server 等服务都起不来'
    'Srv2'       = 'SMB 2.x 服务器驱动，共享服务 Server 的核心依赖'
    'Srvnet'     = 'SMB 网络驱动，与 Srv2 一起提供共享传输'
    'Srv'        = 'SMB 1.x 服务器驱动，被精简时常见缺失'
    'mrxsmb'     = 'SMB 客户端驱动'
    'mrxsmb20'   = 'SMB 2.x 客户端驱动'
    'Rdbss'      = '网络微型重定向器'
    'Mup'        = '多 UNC 提供程序，访问 \\服务器\共享 需要它'
    'BFE'        = '基础筛选引擎，防火墙/安全软件依赖'
    'RpcSs'      = '远程过程调用，绝大多数服务都依赖它'
    'DcomLaunch' = 'DCOM 服务进程启动器'
    'PlugPlay'   = '即插即用'
    'Winmgmt'    = 'WMI 服务'
}

function New-Finding([int]$level, [string]$title, [string]$detail, [string]$fixId, [string]$fixLabel, [bool]$danger) {
    $lvlText = '正常'
    if ($level -eq 1) { $lvlText = '提示' }
    elseif ($level -eq 2) { $lvlText = '警告' }
    elseif ($level -eq 3) { $lvlText = '错误' }
    $fixText = ''
    if ($fixId) { if ($fixLabel) { $fixText = $fixLabel } else { $fixText = '一键修复' } }
    return [pscustomobject]@{
        level = $level; levelText = $lvlText; title = $title; detail = $detail
        fixId = $(if ($fixId) { $fixId } else { '' })
        fixText = $fixText; danger = $danger
    }
}

function Get-DepDetail($deps) {
    $sb = New-Object System.Text.StringBuilder
    foreach ($d in $deps) {
        if ($script:DepNote.ContainsKey($d)) {
            [void]$sb.Append('· ' + $d + '：' + $script:DepNote[$d] + '  ')
        }
    }
    return $sb.ToString()
}

function Get-DepChain($all, $svc, [int]$depth, $chain, $missing, $disabled, $stopped) {
    if ($null -eq $svc -or $depth -gt 6) { return }
    foreach ($dn in @($svc.deps)) {
        if ([string]::IsNullOrWhiteSpace($dn)) { continue }
        if ($chain -contains $dn) { continue }
        [void]$chain.Add($dn)
        $d = Find-Svc $all $dn
        if ($null -eq $d) { if (-not $missing.Contains($dn)) { [void]$missing.Add($dn) }; continue }
        if ($d.start -eq 4) { if (-not $disabled.Contains($dn)) { [void]$disabled.Add($dn) } }
        elseif ($d.stateRaw -ne 'Running') { if (-not $stopped.Contains($dn)) { [void]$stopped.Add($dn) } }
        Get-DepChain $all $d ($depth + 1) $chain $missing $disabled $stopped
    }
}

function Get-SvcDiag([string]$name) {
    $all = Get-SvcAll
    $s = Find-Svc $all $name
    $items = New-Object System.Collections.ArrayList

    if ($null -eq $s) {
        [void]$items.Add((New-Finding 3 '服务不存在' ('注册表 HKLM\SYSTEM\CurrentControlSet\Services 下没有 ' + $name +
            '。可能是服务已被卸载（1075），或名称写错。请确认 services.msc 里的「服务名称」。') '' '' $false))
        return [pscustomobject]@{ name = $name; display = ''; errors = 1; warns = 0; summary = '没有找到这个服务（注册表项不存在）。'; items = @($items) }
    }

    if ($s.start -eq 4) {
        [void]$items.Add((New-Finding 3 '启动类型被设为「已禁用」' ('被禁用是最常见的「服务起不来」原因：优化工具、第三方安全软件、手动操作系统会把它改成禁用。改回自动（或手动）后即可尝试启动。') 'setauto' '改为自动并启动' $false))
    } elseif ($s.start -eq 3 -and $s.stateRaw -ne 'Running') {
        [void]$items.Add((New-Finding 1 '手动启动，当前已停止' ('手动类型的服务平时不运行是正常的；如果某个功能依赖它，可以启动并改成自动。') 'start' '启动服务' $false))
    } elseif ($s.start -ge 0 -and $s.start -le 2 -and $s.stateRaw -ne 'Running') {
        [void]$items.Add((New-Finding 3 '设为自动启动，但当前没有运行' ('服务应当随系统自动运行却停在「' + $s.state + '」。多数情况下直接启动即可；如果启动后马上又停止，说明是程序内部问题（错误 1067/7023），请看下面的事件日志与依赖检查结果。') 'start' '立即启动' $false))
    } elseif ($s.stateRaw -eq 'Running') {
        [void]$items.Add((New-Finding 0 '服务正在运行' ('当前状态正常（' + $s.startText + '）。如果功能仍然不可用，问题通常不在服务本身，而是端口/防火墙/权限（例如 Server 服务在跑但共享访问不了，多半是 445 被防火墙拦）。') '' '' $false))
    } elseif ($s.stateRaw -eq 'Missing') {
        [void]$items.Add((New-Finding 3 '服务已标记删除（1075）' ('注册表里有键、但服务控制管理器里查不到，通常是卸载残留。需要重启一次让系统清理标记，或重新安装提供该服务的程序。') '' '' $false))
    }

    # ② 依赖链
    $chain = New-Object System.Collections.ArrayList
    $missing = New-Object System.Collections.ArrayList
    $disabled = New-Object System.Collections.ArrayList
    $stopped = New-Object System.Collections.ArrayList
    Get-DepChain $all $s 0 $chain $missing $disabled $stopped

    if ($missing.Count -gt 0) {
        [void]$items.Add((New-Finding 3 ('依赖项不存在：' + ($missing -join '、')) ('这些依赖在注册表里找不到，通常是系统被精简/优化工具删掉了组件，或依赖它的程序被卸载。这是 1068 / 1075 的典型来源，需要恢复该组件（SFC / DISM 或重装对应程序）。') '' '' $false))
    }
    if ($disabled.Count -gt 0) {
        [void]$items.Add((New-Finding 3 ('依赖被禁用：' + ($disabled -join '、')) ((Get-DepDetail $disabled) + '依赖处于「已禁用」时，本身再正常的主服务也起不来（错误 1068 / 1058）。') 'enabledeps' '启用依赖并启动' $true))
    }
    if ($stopped.Count -gt 0) {
        [void]$items.Add((New-Finding 2 ('依赖未运行：' + ($stopped -join '、')) ('依赖服务已停止，主服务启动时会返回 1068 或一直卡在「启动中」。可以先手动启动依赖，也可以一键按顺序全部启动。') 'startdeps' '启动依赖链' $false))
    }
    if ($missing.Count -eq 0 -and $disabled.Count -eq 0 -and $stopped.Count -eq 0 -and $chain.Count -gt 0) {
        [void]$items.Add((New-Finding 0 '依赖链正常' ('共 ' + $chain.Count + ' 级依赖均已就绪：' + ($chain -join ' → ')) '' '' $false))
    }

    # ③ 可执行文件 / ServiceDll
    if ([string]::IsNullOrWhiteSpace($s.imagePath)) {
        if (-not $s.isDriver) {
            [void]$items.Add((New-Finding 3 '缺少可执行文件路径（ImagePath）' ('注册表里没有 ImagePath，服务控制器无法启动它。多见于被清理软件改坏的残留项，建议卸载后重装对应程序。') '' '' $false))
        }
    } else {
        $exe = ConvertTo-SvcExe $s.imagePath
        if ($exe.spaceNoQuote) {
            [void]$items.Add((New-Finding 2 '可执行文件路径带空格但未加引号' ('ImagePath = ' + $s.imagePath + '。路径含空格又没引号时，系统会把前半截当程序、后半截当参数，导致「找不到文件」（错误 2 / 1053）。') 'quote' '自动补引号' $true))
        }
        if (-not (Test-Path -LiteralPath $exe.path -PathType Leaf)) {
            [void]$items.Add((New-Finding 3 '可执行文件不存在' ('找不到 ' + $exe.path + '。原因通常是：程序被卸载/被杀软隔离、盘符或路径被改动、系统文件被精简。' +
                $(if ($s.isDriver) { '驱动文件缺失时先用「系统修复」跑 SFC + DISM 修复系统文件；仍缺则重装对应驱动。' } else { '若属于 Windows 自带服务，用「系统修复」跑 SFC + DISM；若是第三方程序，请重新安装该程序。' })) '' '' $false))
        } elseif (-not $s.isDriver) {
            [void]$items.Add((New-Finding 0 '可执行文件存在' $exe.path '' '' $false))
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($s.serviceDll)) {
        $dll = ''
        try { $dll = [Environment]::ExpandEnvironmentVariables($s.serviceDll) } catch { $dll = $s.serviceDll }
        $dllOk = Test-Path -LiteralPath $dll -PathType Leaf
        [void]$items.Add((New-Finding $(if ($dllOk) { 0 } else { 3 }) $(if ($dllOk) { 'ServiceDll 存在' } else { 'ServiceDll 缺失' }) (
            $(if ($dllOk) { 'svchost 加载的模块：' } else { 'svchost 型服务加载的模块不存在：' }) + $dll +
            $(if ($dllOk) { '' } else { '。这会让服务在启动瞬间失败（错误 2 / 1053），用 SFC + DISM 修复，或重装对应组件。' })) '' '' $false))
    }

    # ④ 登录身份
    $acc = $s.account
    if ($acc -ine 'LocalSystem' -and $acc -ine 'LocalService' -and $acc -ine 'NetworkService') {
        [void]$items.Add((New-Finding 2 ('使用自定义登录账户：' + $acc) ('自定义账户一旦密码被改、账户被禁用或「作为服务登录」权限被收回，就会返回错误 1069 / 7038。如果这个服务不需要访问网络共享，改回 LocalSystem 最稳。') 'fixaccount' '改回 LocalSystem' $true))
    }

    # ⑤ 端口占用
    $portMap = @{ 'LanmanServer' = 445; 'Dnscache' = 53; 'W32Time' = 123; 'WinRM' = 5985; 'TermService' = 3389; 'MSSQLSERVER' = 1433; 'MySQL' = 3306; 'W3SVC' = 80; 'FTPSVC' = 21; 'SMTPSVC' = 25; 'RpcSs' = 135; 'LanmanWorkstation' = 445 }
    if ($portMap.ContainsKey($s.name) -and $s.stateRaw -ne 'Running') {
        $port = $portMap[$s.name]
        $owners = Get-PortOwners
        if ($owners.ContainsKey($port)) {
            $pid2 = $owners[$port]
            [void]$items.Add((New-Finding 2 ('端口 ' + $port + ' 已被占用（PID ' + $pid2 + ' ' + (Get-ProcName $pid2) + '）') ('该服务没在运行，但端口已被别的进程占用，启动时会出现绑定失败（1053 / 1067）。请结束占用进程或改端口，再启动服务。') '' '' $false))
        }
    }

    # ⑥ Server 服务专项
    if ($s.name -ieq 'LanmanServer') {
        $need = @('Srv2', 'Srvnet', 'SamSS')
        $bad = @()
        $lost = @()
        foreach ($n in $need) {
            $d = Find-Svc $all $n
            if ($null -eq $d) { $lost += $n; continue }
            if ($d.start -eq 4) { $bad += $n }
            elseif ($d.start -eq 3 -and $d.stateRaw -ne 'Running' -and $n -ne 'SamSS') { $bad += $n }
        }
        if ($lost.Count -gt 0) {
            [void]$items.Add((New-Finding 3 ('SMB 依赖组件缺失：' + ($lost -join '、')) ('Server 服务依赖 ' + ($lost -join '、') + '，注册表里已经没有了。常见于「系统精简版」或卸载了 SMB 功能：在「启用或关闭 Windows 功能」里勾选「SMB 1.0/CIFS 文件共享支持」，再执行 DISM 修复。') '' '' $false))
        }
        if ($bad.Count -gt 0) {
            [void]$items.Add((New-Finding 3 ('SMB 相关驱动/服务被禁用：' + ($bad -join '、')) ((Get-DepDetail $bad) + '把它们恢复为系统/自动启动后，Server 服务才能正常监听 445 端口。') 'smbdeps' '修复 SMB 依赖' $true))
        }
        try {
            $k = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters')
            if ($null -ne $k) {
                $smb1 = -1
                try { $smb1 = [int]$k.GetValue('SMB1', -1) } catch { }
                if ($smb1 -eq 0) {
                    [void]$items.Add((New-Finding 1 'SMB1 协议已关闭（SMB1=0）' ('Win10/11 默认已移除 SMB1。老式扫描仪、复印机、XP/Win7 设备访问共享可能失败，但不会影响 Server 服务启动。') '' '' $false))
                }
                $k.Close()
            }
        } catch { }
        if ($s.stateRaw -eq 'Running') {
            $owners = Get-PortOwners
            if (-not $owners.ContainsKey(445)) {
                [void]$items.Add((New-Finding 2 'Server 在运行，但 445 端口没有监听' ('共享访问会失败。检查：① 网卡属性里是否勾选「Microsoft 网络的文件和打印机共享」；② Srv2 / Srvnet 驱动是否正常；③ 是否有安全软件拦截了 SMB。') '' '' $false))
            } else {
                [void]$items.Add((New-Finding 0 ('445 端口正常监听（PID ' + $owners[445] + '）') ('若客户端仍访问不了共享，重点排查防火墙放行与账号密码，而不是服务本身。') '' '' $false))
            }
        }
    }

    # ⑦ 事件日志
    try {
        $evs = Get-WinEvent -FilterHashtable @{ LogName = 'System'; ProviderName = 'Service Control Manager'; StartTime = (Get-Date).AddDays(-7) } -MaxEvents 300 -ErrorAction Stop
        $lines = @()
        $worst = 0
        foreach ($e in $evs) {
            if ($lines.Count -ge 8) { break }
            $msg = ''
            try { $msg = [string]$e.Message } catch { $msg = '' }
            if ([string]::IsNullOrWhiteSpace($msg)) { continue }
            if ($msg -notmatch [regex]::Escape($s.display) -and $msg -notmatch ('(?i)' + [regex]::Escape($s.name))) { continue }
            $hint = ''
            if ($script:ScmHints.ContainsKey([int]$e.Id)) { $hint = $script:ScmHints[[int]$e.Id] }
            $lvl = '错误'
            try { if ($e.LevelDisplayName -match '警告|Warning|Informational|信息') { $lvl = '警告' } } catch { }
            $lines += ('[' + $e.TimeCreated.ToString('MM-dd HH:mm') + '] ' + $e.Id + ' ' + $lvl + $(if ($hint) { '｜' + $hint } else { '' }))
            if ($lvl -eq '错误') { $worst = 3 } elseif ($worst -lt 2) { $worst = 2 }
        }
        if ($lines.Count -eq 0) {
            [void]$items.Add((New-Finding 0 '最近 7 天没有该服务的报错事件' ('系统日志里没有出现这个服务的 Service Control Manager 错误，说明失败点可能在启动之前（依赖/文件/账户）。') '' '' $false))
        } else {
            $lvl = $worst
            if ($s.stateRaw -eq 'Running' -and $lvl -gt 2) { $lvl = 2 }
            $tail = '（事件 ID 对照见「故障对照」页）'
            if ($s.stateRaw -eq 'Running') { $tail = '（该服务当前正在运行，以上为历史记录；若是 7001/7023 反复出现，说明失败根源还没排除）' }
            [void]$items.Add((New-Finding $lvl ('系统日志里的失败记录（最近 7 天 ' + $lines.Count + ' 条）') (($lines -join "`r`n") + "`r`n" + $tail) '' '' $false))
        }
    } catch {
        [void]$items.Add((New-Finding 1 '无法读取系统事件日志' ($_.Exception.Message + '（管理员身份下可读取更完整）') '' '' $false))
    }

    $sorted = @($items | Sort-Object -Property @{ Expression = { $_.level }; Descending = $true })
    $errors = @($sorted | Where-Object { $_.level -eq 3 }).Count
    $warns = @($sorted | Where-Object { $_.level -eq 2 }).Count
    $summary = ''
    if ($errors -eq 0 -and $warns -eq 0) { $summary = '未发现会阻止启动的问题（依赖、文件、账户、日志均正常）。' }
    else { $summary = '发现 ' + $errors + ' 项错误、' + $warns + ' 项警告。' }
    return [pscustomobject]@{
        name = $s.name; display = $s.display; state = $s.state; startText = $s.startText
        account = $s.account; imagePath = $s.imagePath
        errors = $errors; warns = $warns; summary = $summary; items = @($sorted)
    }
}

# ── 修复 ─────────────────────────────────────────────
function Add-Log($log, [string]$text) { if ($null -ne $log) { [void]$log.Add($text) } }

function Invoke-ScCmd($log, [string]$params, [string]$what) {
    $r = Invoke-Native 'sc.exe' $params 20000
    $txt = ConvertTo-PlainText ($r.out + ' ' + $r.err)
    $txt = $txt -replace "`r?`n", ' '
    if ($txt.Length -gt 240) { $txt = $txt.Substring(0, 240) + '…' }
    $ok = ($r.code -eq 0)
    Add-Log $log (($(if ($ok) { '✔ ' } else { '✘ ' })) + $what + '（sc 退出码 ' + $r.code + '）' + $(if ($txt) { '  ' + $txt } else { '' }))
    if (-not $ok -and $txt -match '拒绝访问|Access is denied') {
        Add-Log $log '→ 权限不足：请用「启动网页版.exe」（管理员）重新打开后再试'
    }
    return $ok
}

function Start-SvcSafe($log, [string]$name) {
    try {
        $s = Get-Service -Name $name -ErrorAction Stop
        if ($s.Status -eq 'Running') { Add-Log $log ('· ' + $name + ' 已经在运行'); return $true }
        Add-Log $log ('· 正在启动 ' + $name + ' …')
        Start-Service -Name $name -ErrorAction Stop
        Start-Sleep -Milliseconds 700
        $s.Refresh()
        if ($s.Status -eq 'Running') { Add-Log $log ('✔ ' + $name + ' 已启动'); return $true }
        Add-Log $log ('✘ ' + $name + ' 没能起来（当前 ' + $s.Status + '）')
        Add-Log $log '→ 启动失败时看诊断里的「依赖」「可执行文件」「事件日志」三项，通常能直接定位原因'
        return $false
    } catch {
        Add-Log $log ('✘ 启动 ' + $name + ' 失败：' + $_.Exception.Message)
        Add-Log $log '→ 若提示 1068，说明依赖没起来；若提示 1053，说明进程启动后没响应；5 表示权限不足'
        return $false
    }
}

function Invoke-SvcFix([string]$name, [string]$fixId) {
    $log = New-Object System.Collections.ArrayList
    $all = Get-SvcAll -Refresh
    $s = Find-Svc $all $name
    if ($null -eq $s) { Add-Log $log ('找不到服务：' + $name); return [pscustomobject]@{ ok = $false; log = @($log) } }
    $ok = $false

    switch ($fixId) {
        'setauto' {
            $ok = Invoke-ScCmd $log ('config "' + $name + '" start= auto') '启动类型改为自动'
            $ok = (Start-SvcSafe $log $name) -and $ok
        }
        'setmanual' {
            $ok = Invoke-ScCmd $log ('config "' + $name + '" start= demand') '启动类型改为手动'
        }
        'start' {
            $ok = Start-SvcSafe $log $name
        }
        'startdeps' {
            $chain = New-Object System.Collections.ArrayList
            $missing = New-Object System.Collections.ArrayList
            $disabled = New-Object System.Collections.ArrayList
            $stopped = New-Object System.Collections.ArrayList
            Get-DepChain $all $s 0 $chain $missing $disabled $stopped
            $ok = $true
            foreach ($dn in $chain) {
                $d = Find-Svc $all $dn
                if ($null -eq $d) { Add-Log $log ('· 依赖 ' + $dn + ' 不存在，跳过（需重装/修复组件）'); $ok = $false; continue }
                if ($d.start -eq 4) { Add-Log $log ('· 依赖 ' + $dn + ' 已被禁用，先执行「启用依赖并启动」'); $ok = $false; continue }
                if (-not (Start-SvcSafe $log $dn)) { $ok = $false }
            }
            if ($ok) { Add-Log $log '✔ 依赖链已全部启动，可再次点「立即启动」' }
        }
        'enabledeps' {
            $chain = New-Object System.Collections.ArrayList
            $missing = New-Object System.Collections.ArrayList
            $disabled = New-Object System.Collections.ArrayList
            $stopped = New-Object System.Collections.ArrayList
            Get-DepChain $all $s 0 $chain $missing $disabled $stopped
            $ok = $true
            foreach ($dn in $disabled) {
                $d = Find-Svc $all $dn
                if ($null -eq $d) { continue }
                $mode = $(if ($d.isDriver) { 'system' } else { 'auto' })
                Add-Log $log ('· ' + $dn + ' 恢复为 ' + $(if ($mode -eq 'system') { '系统启动' } else { '自动' }) + ' 启动类型')
                if (-not (Invoke-ScCmd $log ('config "' + $dn + '" start= ' + $mode) ('恢复 ' + $dn + ' 启动类型'))) { $ok = $false }
            }
            foreach ($dn in $chain) {
                $d = Find-Svc $all $dn
                if ($null -eq $d -or $d.stateRaw -eq 'Running') { continue }
                if (-not (Start-SvcSafe $log $dn)) { $ok = $false }
            }
            $ok = (Start-SvcSafe $log $name) -and $ok
        }
        'quote' {
            $exe = ConvertTo-SvcExe $s.imagePath
            if ([string]::IsNullOrWhiteSpace($exe.path)) {
                Add-Log $log '✘ 无法解析出真实路径，请手动到 services.msc 里改「可执行文件的路径」'
                $ok = $false
            } else {
                $ok = Invoke-ScCmd $log ('config "' + $name + '" binpath= "\"' + $exe.path + '\""') '补全可执行文件路径的引号'
                if ($ok) { Add-Log $log ('→ 新路径：' + $exe.path) }
                $ok = (Start-SvcSafe $log $name) -and $ok
            }
        }
        'fixaccount' {
            $ok = Invoke-ScCmd $log ('config "' + $name + '" obj= LocalSystem') '登录身份改为 LocalSystem'
            $ok = (Start-SvcSafe $log $name) -and $ok
        }
        'smbdeps' {
            $ok = $true
            foreach ($n in @('Srv2', 'Srvnet', 'Srv', 'mrxsmb', 'mrxsmb20', 'Rdbss', 'Mup')) {
                $d = Find-Svc $all $n
                if ($null -eq $d) { Add-Log $log ('· ' + $n + ' 不存在（若系统已移除 SMB 组件，需在「Windows 功能」中重新启用）'); continue }
                if ($d.start -eq 4) {
                    $mode = $(if ($d.isDriver) { 'system' } else { 'auto' })
                    if (-not (Invoke-ScCmd $log ('config "' + $n + '" start= ' + $mode) ('恢复 ' + $n + ' 为 ' + $mode))) { $ok = $false }
                }
            }
            $sam = Find-Svc $all 'SamSS'
            if ($null -ne $sam) {
                if ($sam.start -eq 4) { if (-not (Invoke-ScCmd $log 'config "SamSS" start= auto' '恢复安全账户管理器 SamSS')) { $ok = $false } }
                if ($sam.stateRaw -ne 'Running') { Start-SvcSafe $log 'SamSS' | Out-Null }
            }
            foreach ($n in @('Srv2', 'Srvnet')) {
                $d = Find-Svc $all $n
                if ($null -ne $d -and $d.stateRaw -ne 'Running') { Start-SvcSafe $log $n | Out-Null }
            }
            $server = Find-Svc $all 'LanmanServer'
            if ($null -ne $server) {
                if ($server.start -eq 4) { if (-not (Invoke-ScCmd $log 'config "LanmanServer" start= auto' '恢复 Server 为自动')) { $ok = $false } }
                if (-not (Start-SvcSafe $log 'LanmanServer')) { $ok = $false }
            }
            if ($ok) { Add-Log $log '✔ SMB 相关依赖已恢复；若网络里仍看不到共享，重启一次让驱动重新加载' }
        }
        default {
            Add-Log $log ('未知的修复项：' + $fixId)
            $ok = $false
        }
    }

    $script:SvcCache = $null
    return [pscustomobject]@{ ok = $ok; log = @($log) }
}

# ── 路由 ─────────────────────────────────────────────
Register-Route 'GET' '/api/service/list' {
    param($ctx)
    $all = Get-SvcAll -Refresh:($(Q $ctx 'refresh' '' ) -eq '1')
    $items = @()
    foreach ($s in $all) {
        $items += [pscustomobject]@{
            name = $s.name; display = $s.display; state = $s.state; stateRaw = $s.stateRaw
            start = $s.start; startText = $s.startText; account = $s.account
            type = $s.type; typeText = $s.typeText; isDriver = $s.isDriver
            deps = @($s.deps); desc = $s.desc; abnormal = $s.abnormal
        }
    }
    $svcOnly = @($all | Where-Object { -not $_.isDriver })
    return OkJson ([pscustomobject]@{
        items    = @($items)
        total    = @($all).Count
        services = @($svcOnly).Count
        drivers  = @($all | Where-Object { $_.isDriver }).Count
        running  = @($all | Where-Object { $_.stateRaw -eq 'Running' }).Count
        off      = @($all | Where-Object { $_.stateRaw -ne 'Running' }).Count
        abnormal = @($all | Where-Object { $_.abnormal }).Count
        disabled = @($all | Where-Object { $_.start -eq 4 }).Count
        admin    = (Test-Admin)
        at       = (Get-Date).ToString('HH:mm:ss')
    })
}

Register-Route 'GET' '/api/service/diag' {
    param($ctx)
    $name = [string](Q $ctx 'name' '')
    if ([string]::IsNullOrWhiteSpace($name)) { throw '缺少服务名' }
    return OkJson (Get-SvcDiag $name.Trim())
}

Register-Route 'POST' '/api/service/fix' {
    param($ctx)
    $name = ([string](B $ctx 'name' '')).Trim()
    $fixId = ([string](B $ctx 'fixId' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($name)) { throw '缺少服务名' }
    if ([string]::IsNullOrWhiteSpace($fixId)) { throw '缺少修复项' }
    if (-not (Test-Admin)) { throw '修复系统服务需要管理员权限：请用「启动网页版.exe」（管理员）重新打开本页面' }
    $r = Invoke-SvcFix $name $fixId
    Write-Audit '服务医生' ('修复 ' + $fixId) $name ([bool]$r.ok) (($r.log -join ' / '))
    return OkJson $r
}
