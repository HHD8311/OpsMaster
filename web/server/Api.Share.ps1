# ═══════════════════════════════════════════════════════════
#  共享管家 ShareKeeper · 接口
#  共享 / 会话 / 打开文件 / 本地用户 / 驱动器 / 凭证 / 体检
# ═══════════════════════════════════════════════════════════

$script:DisabledShareFile = 'disabled_shares.json'

# ── 提速与防卡死 ───────────────────────────────────────
# 1) LanmanServer 停止时 Get-SmbShare/Get-SmbSession 会卡 40~80 秒并报 RPC 忙，
#    而服务端是单线程，一个慢请求会把整站堵住。这里先花几毫秒查服务状态，直接给结论。
# 2) 共享列表 5 秒内重复请求直接复用上次结果（切页面/刷新不再重新枚举）。
$script:ShareListCache = @{ at = [datetime]::MinValue; data = $null }

function Test-LanmanServerRunning {
    try {
        $s = Get-Service -Name LanmanServer -ErrorAction Stop
        return ($s.Status -eq 'Running')
    } catch { return $true }
}

function Err-LanmanStopped {
    return ErrJson '本机「Server」服务（LanmanServer）没有运行，共享相关的读取做不了。' '处理：services.msc → 找到 Server → 右键启动（长期用建议设为「自动」）。该服务停着时，别人也访问不到这台电脑上的共享。'
}

function Get-DisabledShares {
    $d = Read-DataJson $script:DisabledShareFile @()
    if ($null -eq $d) { return @() }
    return @($d)
}

function Save-DisabledShares($list) {
    Write-DataJson $script:DisabledShareFile @($list)
}

function Get-SmbSessionCounts {
    $map = @{}
    try {
        foreach ($g in (Get-SmbSession -ErrorAction Stop | Group-Object ShareName)) {
            $map[$g.Name] = $g.Count
        }
    } catch { }
    return $map
}

Register-Route 'GET' '/api/share/list' {
    param($ctx)
    if (-not (Test-LanmanServerRunning)) { return (Err-LanmanStopped) }
    if ($script:ShareListCache.data -and ((Get-Date) - $script:ShareListCache.at).TotalSeconds -lt 5) {
        return $script:ShareListCache.data
    }
    $counts = Get-SmbSessionCounts
    $disabled = Get-DisabledShares
    $disabledNames = @{}
    foreach ($d in $disabled) { $disabledNames[$d.name] = $true }

    $items = @()
    try {
        foreach ($s in (Get-SmbShare -ErrorAction Stop)) {
            $typeText = '文件夹'
            if ($s.Name -eq 'IPC$') { $typeText = 'IPC' }
            elseif ([string]::IsNullOrEmpty($s.Path)) { $typeText = '打印机' }
            $items += [pscustomobject]@{
                name        = $s.Name
                path        = $s.Path
                description = $s.Description
                special     = [bool]$s.Special
                type        = $typeText
                connections = $(if ($counts.ContainsKey($s.Name)) { $counts[$s.Name] } else { 0 })
                disabled    = $false
                maxUsers    = $s.ConcurrentUserLimit
            }
        }
    } catch {
        throw "读取共享失败：$($_.Exception.Message)（需要管理员权限）"
    }
    foreach ($d in $disabled) {
        if ($items | Where-Object { $_.name -eq $d.name }) { continue }
        $items += [pscustomobject]@{
            name = $d.name; path = $d.path; description = $d.description; special = $false
            type = '文件夹'; connections = 0; disabled = $true; maxUsers = 0
        }
    }
    $sessions = 0
    try { $sessions = @(Get-SmbSession -ErrorAction Stop).Count } catch { }
    $out = OkJson ([pscustomobject]@{
            items       = @($items)
            total       = @($items | Where-Object { -not $_.disabled }).Count
            inUse       = @($items | Where-Object { $_.connections -gt 0 }).Count
            folderCount = @($items | Where-Object { $_.type -eq '文件夹' -and -not $_.disabled }).Count
            printerCount = @($items | Where-Object { $_.type -eq '打印机' }).Count
            sessions    = $sessions
            disabledCount = @($disabled).Count
        })
    $script:ShareListCache = @{ at = Get-Date; data = $out }
    return $out
}

Register-Route 'POST' '/api/share/create' {
    param($ctx)
    $name = ([string](B $ctx 'name' '')).Trim()
    $path = ([string](B $ctx 'path' '')).Trim()
    $desc = ([string](B $ctx 'description' '')).Trim()
    $maxUsers = [int](B $ctx 'maxUsers' 0)
    $syncNtfs = [bool](B $ctx 'syncNtfs' $true)
    $users = @(B $ctx 'users' @())

    if ([string]::IsNullOrWhiteSpace($name)) { throw '共享名不能为空' }
    if ($name -match '[\\/:*?"<>|]') { throw '共享名不能包含 \ / : * ? " < > |' }
    if ([string]::IsNullOrWhiteSpace($path)) { throw '共享路径不能为空' }
    if ($path -match '^[A-Za-z]:\\?$') { throw '安全限制：禁止直接共享磁盘根目录，请选择其下的具体文件夹' }
    if (-not (Test-Path -LiteralPath $path -PathType Container)) { throw "目录不存在：$path" }
    if (Get-SmbShare -Name $name -ErrorAction SilentlyContinue) { throw "共享名已存在：$name" }

    $full = @(); $change = @(); $read = @()
    foreach ($u in $users) {
        $n = [string]$u.name
        if ([string]::IsNullOrWhiteSpace($n)) { continue }
        $lvl = [string]$u.level
        if ($lvl -eq 'full') { $full += $n } elseif ($lvl -eq 'read') { $read += $n } else { $change += $n }
    }

    $p = @{ Name = $name; Path = $path }
    if ($desc) { $p['Description'] = $desc }
    if ($maxUsers -gt 0) { $p['ConcurrentUserLimit'] = $maxUsers }
    if ($full.Count -gt 0) { $p['FullAccess'] = $full }
    if ($change.Count -gt 0) { $p['ChangeAccess'] = $change }
    if ($read.Count -gt 0) { $p['ReadAccess'] = $read }
    New-SmbShare @p -ErrorAction Stop | Out-Null

    $ntfsResult = @()
    if ($syncNtfs) {
        foreach ($u in $users) {
            $n = [string]$u.name
            if ([string]::IsNullOrWhiteSpace($n)) { continue }
            $perm = switch ([string]$u.level) { 'full' { 'F' } 'read' { 'R' } default { 'M' } }
            $r = Invoke-Native 'icacls.exe' "`"$path`" /grant `"${n}:(OI)(CI)$perm`"" 60000
            $ntfsResult += [pscustomobject]@{ user = $n; code = $r.code; output = (ConvertTo-PlainText $r.out) }
        }
    }
    Write-SrvLog "新建共享 $name -> $path"
    return OkJson ([pscustomobject]@{ name = $name; path = $path; ntfs = @($ntfsResult) })
}

Register-Route 'POST' '/api/share/delete' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    if ([string]::IsNullOrWhiteSpace($name)) { throw '缺少共享名' }
    $exists = Get-SmbShare -Name $name -ErrorAction SilentlyContinue
    if ($exists) {
        try { Remove-SmbShare -Name $name -Force -ErrorAction Stop } catch { throw "删除共享失败：$($_.Exception.Message)" }
    }
    $list = @(Get-DisabledShares | Where-Object { $_.name -ne $name })
    Save-DisabledShares $list
    Write-SrvLog "删除共享 $name（本地文件保留）"
    return OkJson ([pscustomobject]@{ name = $name; deleted = $true })
}

Register-Route 'POST' '/api/share/stop' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    if ([string]::IsNullOrWhiteSpace($name)) { throw '缺少共享名' }
    $s = Get-SmbShare -Name $name -ErrorAction Stop
    $rights = @()
    try {
        foreach ($a in (Get-SmbShareAccess -Name $name -ErrorAction Stop)) {
            $rights += [pscustomobject]@{ name = $a.AccountName; access = $a.AccessControlType; level = $a.AccessRight }
        }
    } catch { }
    $rec = [pscustomobject]@{
        name = $s.Name; path = $s.Path; description = $s.Description
        maxUsers = $s.ConcurrentUserLimit; rights = @($rights); stoppedAt = (Get-Date).ToString('s')
    }
    $list = @(Get-DisabledShares | Where-Object { $_.name -ne $name })
    $list += $rec
    Save-DisabledShares $list
    Remove-SmbShare -Name $name -Force -ErrorAction Stop
    Write-SrvLog "停用共享 $name（配置已保存）"
    return OkJson ([pscustomobject]@{ name = $name; stopped = $true })
}

Register-Route 'POST' '/api/share/resume' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    $list = Get-DisabledShares
    $rec = $list | Where-Object { $_.name -eq $name } | Select-Object -First 1
    if ($null -eq $rec) { throw "未找到停用记录：$name" }
    if (Get-SmbShare -Name $name -ErrorAction SilentlyContinue) { throw "共享 $name 已存在" }
    if (-not (Test-Path -LiteralPath $rec.path -PathType Container)) { throw "原路径已不存在：$($rec.path)" }

    $full = @(); $change = @(); $read = @()
    foreach ($r in @($rec.rights)) {
        if ($r.access -ne 'Allow') { continue }
        if ($r.level -eq 'Full') { $full += $r.name }
        elseif ($r.level -eq 'Read') { $read += $r.name }
        else { $change += $r.name }
    }
    $p = @{ Name = $name; Path = $rec.path }
    if ($rec.description) { $p['Description'] = $rec.description }
    if ($rec.maxUsers -gt 0) { $p['ConcurrentUserLimit'] = [int]$rec.maxUsers }
    if ($full.Count -gt 0) { $p['FullAccess'] = $full }
    if ($change.Count -gt 0) { $p['ChangeAccess'] = $change }
    if ($read.Count -gt 0) { $p['ReadAccess'] = $read }
    New-SmbShare @p -ErrorAction Stop | Out-Null

    Save-DisabledShares @($list | Where-Object { $_.name -ne $name })
    Write-SrvLog "恢复共享 $name"
    return OkJson ([pscustomobject]@{ name = $name; resumed = $true; path = $rec.path })
}

Register-Route 'GET' '/api/share/sessions' {
    param($ctx)
    if (-not (Test-LanmanServerRunning)) { return (Err-LanmanStopped) }
    $items = @()
    try {
        foreach ($s in (Get-SmbSession -ErrorAction Stop)) {
            $items += [pscustomobject]@{
                id       = $s.SessionId
                client   = $s.ClientComputerName
                user     = $s.ClientUserName
                opens    = $s.NumOpens
                seconds  = $s.SecondsExists
                share    = $s.ShareName
                dialekt  = $s.Dialect
            }
        }
    } catch { throw "读取会话失败：$($_.Exception.Message)" }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

Register-Route 'POST' '/api/share/session/close' {
    param($ctx)
    $id = [string](B $ctx 'id' '')
    if ([string]::IsNullOrWhiteSpace($id)) { throw '缺少会话编号' }
    Close-SmbSession -SessionId $id -Force -ErrorAction Stop
    return OkJson ([pscustomobject]@{ id = $id; closed = $true })
}

Register-Route 'GET' '/api/share/openfiles' {
    param($ctx)
    if (-not (Test-LanmanServerRunning)) { return (Err-LanmanStopped) }
    $items = @()
    try {
        foreach ($f in (Get-SmbOpenFile -ErrorAction Stop)) {
            $items += [pscustomobject]@{
                id      = $f.FileId
                path    = $f.Path
                client  = $f.ClientComputerName
                user    = $f.ClientUserName
                opens   = $f.NumberOfLocks
                seconds = $f.SecondsExists
            }
        }
    } catch { throw "读取打开文件失败：$($_.Exception.Message)" }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

Register-Route 'POST' '/api/share/openfile/close' {
    param($ctx)
    $id = [string](B $ctx 'id' '')
    Close-SmbOpenFile -FileId $id -Force -ErrorAction Stop
    return OkJson ([pscustomobject]@{ id = $id; closed = $true })
}

Register-Route 'GET' '/api/share/printers' {
    param($ctx)
    $items = @()
    foreach ($p in (Get-Printer -ErrorAction SilentlyContinue)) {
        $items += [pscustomobject]@{
            name = $p.Name; driver = $p.DriverName; port = $p.PortName
            shared = [bool]$p.Shared; shareName = $p.ShareName
            status = $p.PrinterStatus.ToString(); published = [bool]$p.Published
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

# ── 本地用户组 ───────────────────────────────────────
Register-Route 'GET' '/api/groups' {
    param($ctx)
    $items = @()
    foreach ($g in (Get-LocalGroup -ErrorAction Stop | Sort-Object Name)) {
        $cnt = 0
        try { $cnt = @(Get-LocalGroupMember -Group $g.Name -ErrorAction Stop).Count } catch { $cnt = 0 }
        $items += [pscustomobject]@{ name = $g.Name; description = $g.Description; members = $cnt }
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

Register-Route 'POST' '/api/groups/create' {
    param($ctx)
    $name = ([string](B $ctx 'name' '')).Trim()
    $desc = [string](B $ctx 'description' '')
    if ([string]::IsNullOrWhiteSpace($name)) { throw '用户组名称不能为空' }
    if (Get-LocalGroup -Name $name -ErrorAction SilentlyContinue) { throw "用户组已存在：$name" }
    if ($desc) { New-LocalGroup -Name $name -Description $desc -ErrorAction Stop | Out-Null }
    else { New-LocalGroup -Name $name -ErrorAction Stop | Out-Null }
    return OkJson ([pscustomobject]@{ name = $name; created = $true })
}

Register-Route 'POST' '/api/users/group' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    $group = [string](B $ctx 'group' '')
    if ([string]::IsNullOrWhiteSpace($name)) { throw '请指定用户' }
    if ([string]::IsNullOrWhiteSpace($group)) { throw '请指定用户组' }
    if (-not (Get-LocalUser -Name $name -ErrorAction SilentlyContinue)) { throw "用户不存在：$name" }
    if (-not (Get-LocalGroup -Name $group -ErrorAction SilentlyContinue)) { throw "用户组不存在：$group" }
    try { Add-LocalGroupMember -Group $group -Member $name -ErrorAction Stop | Out-Null }
    catch { if ($_.Exception.Message -notmatch '已存在|already') { throw } }
    return OkJson ([pscustomobject]@{ name = $name; group = $group; added = $true })
}

# ── 本地用户 ─────────────────────────────────────────
Register-Route 'GET' '/api/users' {
    param($ctx)
    $items = @()
    foreach ($u in (Get-LocalUser -ErrorAction Stop)) {
        $items += [pscustomobject]@{
            name        = $u.Name
            fullName    = $u.FullName
            description = $u.Description
            enabled     = [bool]$u.Enabled
            lastLogon   = $(if ($u.LastLogon) { $u.LastLogon.ToString('yyyy-MM-dd HH:mm') } else { '从未登录' })
            passwordSet = $(if ($u.PasswordLastSet) { $u.PasswordLastSet.ToString('yyyy-MM-dd') } else { '' })
            expires     = $(if ($u.PasswordExpires) { $u.PasswordExpires.ToString('yyyy-MM-dd') } else { '永不过期' })
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

Register-Route 'POST' '/api/users/create' {
    param($ctx)
    $name = ([string](B $ctx 'name' '')).Trim()
    $pwd = [string](B $ctx 'password' '')
    $full = [string](B $ctx 'fullName' '')
    $desc = [string](B $ctx 'description' '')
    $group = ([string](B $ctx 'group' 'Users')).Trim()
    if ([string]::IsNullOrWhiteSpace($name)) { throw '用户名不能为空' }
    if ($pwd.Length -lt 4) { throw '密码至少 4 位' }
    if (Get-LocalUser -Name $name -ErrorAction SilentlyContinue) { throw "用户已存在：$name" }
    $sec = ConvertTo-SecureString $pwd -AsPlainText -Force
    $p = @{ Name = $name; Password = $sec; PasswordNeverExpires = $true; AccountNeverExpires = $true }
    if ($full) { $p['FullName'] = $full }
    if ($desc) { $p['Description'] = $desc }
    New-LocalUser @p -ErrorAction Stop | Out-Null
    $grpErr = ''
    if ($group) {
        try {
            if (-not (Get-LocalGroup -Name $group -ErrorAction SilentlyContinue)) { throw "用户组不存在：$group" }
            Add-LocalGroupMember -Group $group -Member $name -ErrorAction Stop | Out-Null
        } catch {
            if ($_.Exception.Message -notmatch '已存在|already') { $grpErr = $_.Exception.Message }
        }
    }
    return OkJson ([pscustomobject]@{ name = $name; group = $group; groupError = $grpErr; created = $true })
}

Register-Route 'POST' '/api/users/password' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    $pwd = [string](B $ctx 'password' '')
    if ($pwd.Length -lt 4) { throw '密码至少 4 位' }
    $sec = ConvertTo-SecureString $pwd -AsPlainText -Force
    Set-LocalUser -Name $name -Password $sec -ErrorAction Stop
    return OkJson ([pscustomobject]@{ name = $name; changed = $true })
}

Register-Route 'POST' '/api/users/state' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    $enable = [bool](B $ctx 'enabled' $true)
    if ($enable) { Enable-LocalUser -Name $name -ErrorAction Stop } else { Disable-LocalUser -Name $name -ErrorAction Stop }
    return OkJson ([pscustomobject]@{ name = $name; enabled = $enable })
}

Register-Route 'POST' '/api/users/delete' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    Remove-LocalUser -Name $name -ErrorAction Stop
    return OkJson ([pscustomobject]@{ name = $name; deleted = $true })
}

# ── 驱动器映射 ───────────────────────────────────────
function ConvertTo-CredTarget([string]$t) {
    $t = $t.Trim()
    if ($t.StartsWith('\\')) {
        $hostPart = ($t.TrimStart('\') -split '\\')[0]
        if ($hostPart) { return $hostPart }
    }
    return $t
}

function Get-NetUseRows {
    $r = Invoke-Native 'net.exe' 'use' 45000
    $rows = @()
    foreach ($line in (($r.out -split "`r?`n"))) {
        if ($line -match '^\s*(OK|Unavailable|Disconnected|断开|不可用|正在连接|重新连接|连接中|[A-Za-z\u4e00-\u9fa5]+)\s+([A-Za-z]):\s+(\\\\[^\s]+)') {
            $rows += [pscustomobject]@{ status = $matches[1]; letter = $matches[2].ToUpper(); remote = $matches[3] }
        }
    }
    return $rows
}

Register-Route 'GET' '/api/drives' {
    param($ctx)
    $netUse = Get-NetUseRows
    $reg = @{}
    try {
        foreach ($k in (Get-ChildItem 'HKCU:\Network' -ErrorAction SilentlyContinue)) {
            $props = Get-ItemProperty $k.PSPath -ErrorAction SilentlyContinue
            $letter = $k.PSChildName.ToUpper()
            $reg[$letter] = [pscustomobject]@{ remote = $props.RemotePath; user = $props.UserName }
        }
    } catch { }

    $items = @()
    foreach ($r in $netUse) {
        $u = ''
        if ($reg.ContainsKey($r.letter) -and $reg[$r.letter].user) { $u = $reg[$r.letter].user }
        $stateText = if ($r.status -match 'OK|正在连接|重新连接') { '已连接' } else { '未连接' }
        $items += [pscustomobject]@{ letter = $r.letter; remote = $r.remote; user = $u; status = $stateText; persistent = $reg.ContainsKey($r.letter) }
    }
    foreach ($k in $reg.Keys) {
        if ($items | Where-Object { $_.letter -eq $k }) { continue }
        $items += [pscustomobject]@{ letter = $k; remote = $reg[$k].remote; user = $reg[$k].user; status = '未连接'; persistent = $true }
    }
    return OkJson ([pscustomobject]@{ items = @($items | Sort-Object letter) })
}

Register-Route 'POST' '/api/drives/connect' {
    param($ctx)
    $letter = ([string](B $ctx 'letter' '')).Trim().TrimEnd(':').ToUpper()
    $unc = ([string](B $ctx 'remote' '')).Trim()
    $user = ([string](B $ctx 'user' '')).Trim()
    $pass = [string](B $ctx 'password' '')
    $persistent = [bool](B $ctx 'persistent' $true)
    $runAs = ([string](B $ctx 'runAs' 'admin')).Trim().ToLower()
    if ($letter -notmatch '^[A-Z]$') { throw '盘符必须是 A-Z 单个字母' }
    if ($letter -in @('A', 'B', 'C')) { throw '不允许映射到 A/B/C 盘' }
    if ($unc -notmatch '^\\\\[^\\]+\\') { throw '网络路径格式应为 \\服务器\共享名' }
    if (Test-Path "${letter}:\") { throw "盘符 $letter 已被占用" }

    # 当前用户方式：经资源管理器以非提权身份执行，凭据归当前用户，开机重连更稳
    if ($runAs -eq 'user') {
        $stamp = [guid]::NewGuid().ToString('N')
        $cmdPath = Join-Path $env:TEMP ("ops_map_$stamp.cmd")
        $logPath = Join-Path $env:TEMP ("ops_map_$stamp.log")
        $lines = @('@echo off')
        if ($user) {
            $credTarget = ConvertTo-CredTarget $unc
            $lines += "cmdkey /add:`"$credTarget`" /user:`"$user`" /pass:`"$pass`""
        }
        $nl = "net use `"${letter}:`" `"$unc`""
        if ($user) { $nl += " `"$pass`" /user:`"$user`"" }
        $nl += $(if ($persistent) { ' /persistent:yes' } else { ' /persistent:no' })
        $lines += "$nl > `"$logPath`" 2>&1"
        [IO.File]::WriteAllText($cmdPath, ($lines -join "`r`n"), [Text.Encoding]::Default)
        Start-Process explorer.exe -ArgumentList "`"$cmdPath`"" | Out-Null
        $ok = $false
        for ($i = 0; $i -lt 60; $i++) {
            Start-Sleep -Milliseconds 500
            if (Test-Path -LiteralPath "${letter}:\") { $ok = $true; break }
        }
        $txt = ''
        if (Test-Path -LiteralPath $logPath) {
            try { $txt = Get-Content -LiteralPath $logPath -Raw -Encoding Default } catch { }
        }
        Remove-Item -LiteralPath $cmdPath, $logPath -Force -ErrorAction SilentlyContinue
        if (-not $ok) { throw "当前用户方式连接失败：$(ConvertTo-PlainText $txt)" }
        Write-SrvLog "映射驱动器 ${letter}: -> $unc（当前用户方式）"
        return OkJson ([pscustomobject]@{ letter = $letter; remote = $unc; connected = $true; persistent = $persistent; runAs = 'user' })
    }

    if ($user) {
        $credTarget = ConvertTo-CredTarget $unc
        $cr = Invoke-Native 'cmdkey.exe' "/add:$credTarget /user:`"$user`" /pass:`"$pass`"" 30000
        if ($cr.code -ne 0) { throw "写入凭证失败：$(ConvertTo-PlainText $cr.out)" }
    }
    # 直接带上凭据连接，避免依赖凭据管理器时序
    $args = "net use `"${letter}:`" `"$unc`""
    if ($user) { $args += " `"$pass`" /user:`"$user`"" }
    if ($persistent) { $args += ' /persistent:yes' } else { $args += ' /persistent:no' }
    $r = Invoke-Native 'net.exe' $args 90000
    if ($r.code -ne 0) {
        $msg = ConvertTo-PlainText ($r.out + ' ' + $r.err)
        throw "连接失败（返回码 $($r.code)）：$msg"
    }
    Write-SrvLog "映射驱动器 ${letter}: -> $unc"
    return OkJson ([pscustomobject]@{ letter = $letter; remote = $unc; connected = $true; persistent = $persistent })
}

Register-Route 'POST' '/api/drives/disconnect' {
    param($ctx)
    $letter = ([string](B $ctx 'letter' '')).Trim().TrimEnd(':').ToUpper()
    $removeCred = [bool](B $ctx 'removeCred' $false)
    $remote = [string](B $ctx 'remote' '')
    if ($letter -notmatch '^[A-Z]$') { throw '盘符不合法' }
    $r = Invoke-Native 'net.exe' "use `"${letter}:`" /delete /y" 60000
    if ($r.code -ne 0) { throw "断开失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    if ($removeCred -and $remote) { [void](Invoke-Native 'cmdkey.exe' "/delete:`"$(ConvertTo-CredTarget $remote)`"" 30000) }
    return OkJson ([pscustomobject]@{ letter = $letter; connected = $false })
}

# ── Windows 凭证 ─────────────────────────────────────
Register-Route 'GET' '/api/creds' {
    param($ctx)
    $r = Invoke-Native 'cmdkey.exe' '/list' 30000
    $items = @()
    $cur = $null
    foreach ($line in ($r.out -split "`r?`n")) {
        $t = $line.Trim()
        if ($t -match '^(目标|Target)\s*[:：]\s*(.+)$') {
            if ($cur) { $items += $cur }
            $cur = [pscustomobject]@{ target = $matches[2].Trim(); type = ''; user = '' }
        } elseif ($cur -and $t -match '^(类型|Type)\s*[:：]\s*(.+)$') {
            $cur.type = $matches[2].Trim()
        } elseif ($cur -and $t -match '^(用户|User)\s*[:：]\s*(.+)$') {
            $cur.user = $matches[2].Trim()
        }
    }
    if ($cur) { $items += $cur }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

Register-Route 'POST' '/api/creds/add' {
    param($ctx)
    $target = ([string](B $ctx 'target' '')).Trim()
    $user = ([string](B $ctx 'user' '')).Trim()
    $pass = [string](B $ctx 'password' '')
    if ([string]::IsNullOrWhiteSpace($target)) { throw '目标不能为空（如 \\192.168.1.5 或 192.168.1.5）' }
    if ([string]::IsNullOrWhiteSpace($user)) { throw '用户名不能为空' }
    $norm = ConvertTo-CredTarget $target
    $r = Invoke-Native 'cmdkey.exe' "/add:`"$norm`" /user:`"$user`" /pass:`"$pass`"" 30000
    if ($r.code -ne 0) { throw "写入凭证失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    return OkJson ([pscustomobject]@{ target = $norm; user = $user; saved = $true })
}

Register-Route 'POST' '/api/creds/delete' {
    param($ctx)
    $target = ([string](B $ctx 'target' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($target)) { throw '缺少目标' }
    $norm = ConvertTo-CredTarget $target
    $r = Invoke-Native 'cmdkey.exe' "/delete:`"$norm`"" 30000
    if ($r.code -ne 0 -and $norm -ne $target) {
        $r = Invoke-Native 'cmdkey.exe' "/delete:`"$target`"" 30000
    }
    if ($r.code -ne 0) { throw "删除凭证失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    return OkJson ([pscustomobject]@{ target = $norm; deleted = $true })
}

# ── 共享环境体检 ─────────────────────────────────────
Register-Route 'GET' '/api/share/health' {
    param($ctx)
    $items = @()
    function HC([string]$name, [string]$state, [string]$note) {
        [pscustomobject]@{ name = $name; state = $state; note = $note }
    }

    $items += HC '管理员权限' $(if (Test-Admin) { 'pass' } else { 'fail' }) $(if (Test-Admin) { '已提权，可管理共享' } else { '未提权，无法管理共享' })

    $srv = Get-Service LanmanServer -ErrorAction SilentlyContinue
    $items += HC 'Server 服务' $(if ($srv -and $srv.Status -eq 'Running') { 'pass' } else { 'fail' }) $(if ($srv) { $srv.Status.ToString() } else { '未找到' })

    # v10.6：这里原来用 Get-NetTCPConnection / Get-NetConnectionProfile / Get-NetFirewallRule / Get-SmbShare，
    #        本机 WinRM 未启动时每条要卡 40 秒（整个页面像卡死），改用 .NET + DCOM WMI + 注册表后就很快。
    $listen = $false
    try {
        $tc = New-Object System.Net.Sockets.TcpClient
        try {
            $ar = $tc.BeginConnect('127.0.0.1', 445, $null, $null)
            $listen = $ar.AsyncWaitHandle.WaitOne(500)
        } finally { $tc.Close() }
    } catch { }
    $items += HC 'SMB 445 端口' $(if ($listen) { 'pass' } else { 'warn' }) $(if ($listen) { '正在监听' } else { '未监听，客户端无法访问共享' })

    $profiles = @()
    try {
        $profiles = @(Get-WmiObject -Namespace 'root/StandardCimv2' -Class MSFT_NetConnectionProfile -ErrorAction Stop)
    } catch { }
    # NetworkCategory：0 公用 / 1 专用 / 2 域
    $public = @($profiles | Where-Object { [int]$_.NetworkCategory -eq 0 })
    if ($profiles.Count -eq 0) { $items += HC '网络位置' 'warn' '未获取到网络配置' }
    elseif ($public.Count -gt 0) { $items += HC '网络位置' 'warn' ("有 $($public.Count) 个网络为「公用」，共享默认被阻止，建议改为「专用」") }
    else { $items += HC '网络位置' 'pass' '均为专用网络' }

    $fwOk = $false
    try {
        $fwAll = @(Get-WmiObject -Namespace 'root/StandardCimv2' -Class MSFT_NetFirewallRule -ErrorAction Stop)
        $fwOk = @($fwAll | Where-Object { $_.DisplayGroup -like '*打印机共享*' -and [int]$_.Enabled -eq 1 }).Count -gt 0
    } catch { }
    $items += HC '共享防火墙规则' $(if ($fwOk) { 'pass' } else { 'warn' }) $(if ($fwOk) { '已启用' } else { '未启用「文件和打印机共享」入站规则' })

    $count = 0
    try {
        $sk = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\LanmanServer\Shares')
        if ($sk -ne $null) {
            foreach ($n in $sk.GetValueNames()) {
                if ([string]::IsNullOrWhiteSpace($n) -or $n -eq 'Security' -or $n.EndsWith('$')) { continue }
                $count++
            }
            $sk.Close()
        }
    } catch { }
    $items += HC '自定义共享' $(if ($srv -and $srv.Status -eq 'Running') { 'pass' } else { 'warn' }) "当前 $count 个（不含系统默认共享）"

    $hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
    $hw = $false
    try { $fs = [IO.File]::Open($hosts, 'Open', 'ReadWrite', 'ReadWrite'); $fs.Close(); $hw = $true } catch { }
    $items += HC 'hosts 可写' $(if ($hw) { 'pass' } else { 'warn' }) $(if ($hw) { '可写（跨网段可加静态解析）' } else { '不可写' })

    $sp = Get-Service Spooler -ErrorAction SilentlyContinue
    $items += HC '打印服务' $(if ($sp -and $sp.Status -eq 'Running') { 'pass' } else { 'warn' }) $(if ($sp) { $sp.Status.ToString() } else { '未找到' })

    return OkJson ([pscustomobject]@{ items = @($items) })
}
