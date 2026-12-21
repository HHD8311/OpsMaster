# ═══════════════════════════════════════════════════════════
#  网络管家 NetPilot · 接口
#  网卡 / IP / DNS / hosts / 无线 / 诊断 / 备份
# ═══════════════════════════════════════════════════════════

$script:HostsPath = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
$script:DefaultHosts = @"
# Copyright (c) 1993-2009 Microsoft Corp.
#
# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.
#
# localhost name resolution is handled within DNS itself.
#	127.0.0.1       localhost
#	::1             localhost

"@

function Get-NetAdapters {
    $list = @()
    $configs = @{}
    try {
        foreach ($c in (Get-NetIPConfiguration -ErrorAction Stop)) { $configs[$c.InterfaceIndex] = $c }
    } catch { }
    foreach ($a in (Get-NetAdapter -ErrorAction Stop)) {
        $cfg = $null
        if ($configs.ContainsKey($a.ifIndex)) { $cfg = $configs[$a.ifIndex] }
        $ip = ''; $prefix = 0; $gw = ''; $dns = @(); $dhcp = $null
        if ($cfg) {
            if ($cfg.IPv4Address) { $ip = ($cfg.IPv4Address | Select-Object -First 1).IPAddress; $prefix = ($cfg.IPv4Address | Select-Object -First 1).PrefixLength }
            if ($cfg.IPv4DefaultGateway) { $gw = ($cfg.IPv4DefaultGateway | Select-Object -First 1).NextHop }
            if ($cfg.DNSServer) { $dns = @($cfg.DNSServer | Where-Object { $_.AddressFamily -eq 2 } | ForEach-Object { $_.ServerAddresses } | ForEach-Object { $_ }) }
            try { $dhcp = (Get-NetIPInterface -InterfaceIndex $a.ifIndex -AddressFamily IPv4 -ErrorAction Stop).Dhcp } catch { }
        }
        $list += [pscustomobject]@{
            index = $a.ifIndex; name = $a.Name; description = $a.InterfaceDescription
            status = $a.Status.ToString(); mac = $a.MacAddress; speed = $a.LinkSpeed
            ip = $ip; prefix = $prefix; gateway = $gw
            dns = (@($dns) -join ', ')
            dhcp = $(if ($dhcp -eq 'Enabled') { 'DHCP' } elseif ($null -eq $dhcp) { '-' } else { '静态' })
            type = $(if ($a.InterfaceDescription -match 'Wireless|Wi-Fi|WLAN|无线') { '无线' } else { '有线' })
        }
    }
    return $list
}

Register-Route 'GET' '/api/net/adapters' {
    param($ctx)
    $items = @(Get-NetAdapters)
    return OkJson ([pscustomobject]@{ items = $items; localIp = (Get-LocalIPv4); host = $env:COMPUTERNAME })
}

Register-Route 'POST' '/api/net/ip' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    $mode = [string](B $ctx 'mode' 'dhcp')
    $ip = [string](B $ctx 'ip' '')
    $mask = [string](B $ctx 'mask' '255.255.255.0')
    $gw = [string](B $ctx 'gateway' '')
    if ([string]::IsNullOrWhiteSpace($name)) { throw '缺少网卡名称' }

    if ($mode -eq 'dhcp') {
        $r = Invoke-Native 'netsh.exe' "interface ipv4 set address name=`"$name`" source=dhcp" 60000
    } else {
        if ($ip -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw 'IP 地址格式不正确' }
        if ($mask -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw '子网掩码格式不正确' }
        $arg = "interface ipv4 set address name=`"$name`" static $ip $mask"
        if ($gw -match '^\d{1,3}(\.\d{1,3}){3}$') { $arg += " $gw" }
        $r = Invoke-Native 'netsh.exe' $arg 60000
    }
    if ($r.code -ne 0) { throw "设置失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    Write-SrvLog "设置网卡 $name 为 $mode $ip"
    return OkJson ([pscustomobject]@{ name = $name; mode = $mode; ip = $ip; output = (ConvertTo-PlainText $r.out) })
}

Register-Route 'POST' '/api/net/dns' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    $mode = [string](B $ctx 'mode' 'static')
    $servers = @(B $ctx 'servers' @())
    if ([string]::IsNullOrWhiteSpace($name)) { throw '缺少网卡名称' }
    if ($mode -eq 'dhcp') {
        $r = Invoke-Native 'netsh.exe' "interface ipv4 set dnsservers name=`"$name`" source=dhcp" 60000
    } else {
        if ($servers.Count -eq 0) { throw '至少填写一个 DNS 地址' }
        $r = $null
        for ($i = 0; $i -lt $servers.Count; $i++) {
            $s = [string]$servers[$i]
            if ($s -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw "DNS 地址不合法：$s" }
            if ($i -eq 0) { $r = Invoke-Native 'netsh.exe' "interface ipv4 set dnsservers name=`"$name`" static $s primary" 60000 }
            else { $r = Invoke-Native 'netsh.exe' "interface ipv4 add dnsservers name=`"$name`" address=$s index=$($i + 1)" 60000 }
        }
    }
    if ($r -and $r.code -ne 0) { throw "设置 DNS 失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    [void](Invoke-Native 'ipconfig.exe' '/flushdns' 30000)
    return OkJson ([pscustomobject]@{ name = $name; mode = $mode; servers = @($servers) })
}

# ── hosts ────────────────────────────────────────────
function Read-HostsFile {
    if (-not (Test-Path $script:HostsPath)) { return $script:DefaultHosts }
    return [IO.File]::ReadAllText($script:HostsPath, [Text.Encoding]::Default)
}

function ConvertFrom-Hosts([string]$raw) {
    $entries = @()
    $i = 0
    foreach ($line in ($raw -split "`r?`n")) {
        $i++
        $t = $line.Trim()
        if ($t.Length -eq 0) { continue }
        if ($t.StartsWith('#')) { continue }
        $comment = ''
        $ci = $t.IndexOf('#')
        if ($ci -ge 0) { $comment = $t.Substring($ci + 1).Trim(); $t = $t.Substring(0, $ci).Trim() }
        $parts = $t -split '\s+'
        if ($parts.Count -lt 2) { continue }
        $ip = $parts[0]
        $names = ($parts[1..($parts.Count - 1)] -join ' ')
        $entries += [pscustomobject]@{ ip = $ip; names = $names; comment = $comment; line = $i }
    }
    return $entries
}

Register-Route 'GET' '/api/net/hosts' {
    param($ctx)
    $raw = Read-HostsFile
    $backups = @()
    foreach ($f in (Get-ChildItem $script:DataDir -Filter 'hosts_backup_*.txt' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 10)) {
        $backups += [pscustomobject]@{ name = $f.Name; size = $f.Length; time = $f.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') }
    }
    return OkJson ([pscustomobject]@{
            path = $script:HostsPath; raw = $raw; entries = @(ConvertFrom-Hosts $raw)
            backups = @($backups); writable = $true
        })
}

Register-Route 'POST' '/api/net/hosts/save' {
    param($ctx)
    $raw = [string](B $ctx 'raw' '')
    if ($null -eq $raw) { throw '缺少内容' }
    if ($raw.Length -gt 1048576) { throw 'hosts 内容过大' }
    $backupName = "hosts_backup_$(Get-Date -Format 'yyyyMMdd_HHmmss').txt"
    try {
        Copy-Item -LiteralPath $script:HostsPath -Destination (Join-Path $script:DataDir $backupName) -Force -ErrorAction Stop
    } catch { throw "备份现有 hosts 失败：$($_.Exception.Message)" }
    $raw = $raw -replace "`r`n", "`n" -replace "`n", "`r`n"
    try {
        [IO.File]::WriteAllText($script:HostsPath, $raw, (New-Object Text.UTF8Encoding($false)))
    } catch { throw "写入 hosts 失败（需要管理员权限）：$($_.Exception.Message)" }
    [void](Invoke-Native 'ipconfig.exe' '/flushdns' 30000)
    Write-SrvLog "hosts 已更新，备份 $backupName"
    return OkJson ([pscustomobject]@{ saved = $true; backup = $backupName })
}

Register-Route 'POST' '/api/net/hosts/backup' {
    param($ctx)
    $backupName = "hosts_backup_$(Get-Date -Format 'yyyyMMdd_HHmmss').txt"
    Copy-Item -LiteralPath $script:HostsPath -Destination (Join-Path $script:DataDir $backupName) -Force
    return OkJson ([pscustomobject]@{ backup = $backupName })
}

Register-Route 'POST' '/api/net/hosts/restore' {
    param($ctx)
    $file = [string](B $ctx 'file' '')
    if ($file -notmatch '^hosts_backup_[0-9_]+\.txt$') { throw '备份文件名不合法' }
    $src = Join-Path $script:DataDir $file
    if (-not (Test-Path $src)) { throw "备份不存在：$file" }
    $cur = "hosts_backup_before_restore_$(Get-Date -Format 'yyyyMMdd_HHmmss').txt"
    Copy-Item -LiteralPath $script:HostsPath -Destination (Join-Path $script:DataDir $cur) -Force
    Copy-Item -LiteralPath $src -Destination $script:HostsPath -Force
    [void](Invoke-Native 'ipconfig.exe' '/flushdns' 30000)
    return OkJson ([pscustomobject]@{ restored = $file; preBackup = $cur })
}

Register-Route 'POST' '/api/net/hosts/reset' {
    param($ctx)
    $backupName = "hosts_backup_$(Get-Date -Format 'yyyyMMdd_HHmmss').txt"
    Copy-Item -LiteralPath $script:HostsPath -Destination (Join-Path $script:DataDir $backupName) -Force
    [IO.File]::WriteAllText($script:HostsPath, $script:DefaultHosts, (New-Object Text.UTF8Encoding($false)))
    [void](Invoke-Native 'ipconfig.exe' '/flushdns' 30000)
    return OkJson ([pscustomobject]@{ reset = $true; backup = $backupName })
}

# ── 无线 ─────────────────────────────────────────────
Register-Route 'GET' '/api/net/wifi' {
    param($ctx)
    $r = Invoke-Native 'netsh.exe' 'wlan show interfaces' 20000
    $text = ConvertTo-PlainText $r.out
    $iface = [pscustomobject]@{ ssid = ''; state = '未连接'; signal = ''; auth = ''; radio = ''; mac = '' }
    if ($text -match '没有无线接口|no wireless interface') {
        return OkJson ([pscustomobject]@{ supported = $false; iface = $iface; profiles = @(); networks = @() })
    }
    $m = [regex]::Match($text, '(?m)^\s*SSID\s*[:：]\s*(.+)$'); if ($m.Success) { $iface.ssid = $m.Groups[1].Value.Trim() }
    $m = [regex]::Match($text, '(?m)^\s*(?:状态|State)\s*[:：]\s*(.+)$'); if ($m.Success) { $iface.state = $m.Groups[1].Value.Trim() }
    $m = [regex]::Match($text, '(?m)^\s*(?:信号|Signal)\s*[:：]\s*(.+)$'); if ($m.Success) { $iface.signal = $m.Groups[1].Value.Trim() }
    $m = [regex]::Match($text, '(?m)^\s*(?:身份验证|Authentication)\s*[:：]\s*(.+)$'); if ($m.Success) { $iface.auth = $m.Groups[1].Value.Trim() }
    $m = [regex]::Match($text, '(?m)^\s*(?:无线电类型|Radio type)\s*[:：]\s*(.+)$'); if ($m.Success) { $iface.radio = $m.Groups[1].Value.Trim() }
    $m = [regex]::Match($text, '(?m)^\s*(?:物理地址|Physical address)\s*[:：]\s*(.+)$'); if ($m.Success) { $iface.mac = $m.Groups[1].Value.Trim() }

    $profiles = @()
    $pr = Invoke-Native 'netsh.exe' 'wlan show profiles' 20000
    foreach ($line in ((ConvertTo-PlainText $pr.out) -split "`r?`n")) {
        $m = [regex]::Match($line, ':\s*(.+)$')
        if ($line -match '所有用户配置文件|All User Profile' -and $m.Success) {
            $profiles += [pscustomobject]@{ name = $m.Groups[1].Value.Trim() }
        }
    }
    $networks = Get-WifiNetworks
    return OkJson ([pscustomobject]@{ supported = $true; iface = $iface; profiles = @($profiles); networks = @($networks) })
}

function Get-WifiNetworks {
    $list = @()
    $r = Invoke-Native 'netsh.exe' 'wlan show networks mode=bssid' 25000
    $cur = $null
    foreach ($line in ((ConvertTo-PlainText $r.out) -split "`r?`n")) {
        $m = [regex]::Match($line, '^\s*SSID\s+\d+\s*:\s*(.*)$')
        if ($m.Success) {
            if ($cur) { $list += $cur }
            $cur = [pscustomobject]@{ ssid = $m.Groups[1].Value.Trim(); auth = ''; encryption = ''; signal = '' }
            continue
        }
        if ($null -eq $cur) { continue }
        $m = [regex]::Match($line, '^\s*(?:身份验证|Authentication)\s*:\s*(.+)$'); if ($m.Success) { $cur.auth = $m.Groups[1].Value.Trim() }
        $m = [regex]::Match($line, '^\s*(?:加密|Encryption)\s*:\s*(.+)$'); if ($m.Success) { $cur.encryption = $m.Groups[1].Value.Trim() }
        $m = [regex]::Match($line, '^\s*(?:信号|Signal)\s*:\s*(.+)$'); if ($m.Success -and -not $cur.signal) { $cur.signal = $m.Groups[1].Value.Trim() }
    }
    if ($cur) { $list += $cur }
    return $list
}

Register-Route 'GET' '/api/net/wifi/scan' {
    param($ctx)
    return OkJson ([pscustomobject]@{ items = @(Get-WifiNetworks) })
}

Register-Route 'POST' '/api/net/wifi/connect' {
    param($ctx)
    $ssid = [string](B $ctx 'ssid' '')
    $password = [string](B $ctx 'password' '')
    if ([string]::IsNullOrWhiteSpace($ssid)) { throw '缺少 SSID' }

    $exists = $false
    $pr = Invoke-Native 'netsh.exe' 'wlan show profiles' 20000
    foreach ($line in ((ConvertTo-PlainText $pr.out) -split "`r?`n")) {
        if ($line -match [regex]::Escape($ssid)) { $exists = $true; break }
    }

    if (-not $exists) {
        if ([string]::IsNullOrWhiteSpace($password)) { throw '该网络没有已保存的配置文件，请填写无线密码' }
        $escSsid = [Security.SecurityElement]::Escape($ssid)
        $escPwd = [Security.SecurityElement]::Escape($password)
        $xml = @"
<?xml version="1.0"?>
<WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
  <name>$escSsid</name>
  <SSIDConfig><SSID><name>$escSsid</name></SSID></SSIDConfig>
  <connectionType>ESS</connectionType>
  <connectionMode>auto</connectionMode>
  <MSM>
    <security>
      <authEncryption>
        <authentication>WPA2PSK</authentication>
        <encryption>AES</encryption>
        <useOneX>false</useOneX>
      </authEncryption>
      <sharedKey>
        <keyType>passPhrase</keyType>
        <protected>false</protected>
        <keyMaterial>$escPwd</keyMaterial>
      </sharedKey>
    </security>
  </MSM>
</WLANProfile>
"@
        $tmp = Join-Path $env:TEMP "opsmaster_wlan_$([guid]::NewGuid().ToString('N')).xml"
        [IO.File]::WriteAllText($tmp, $xml, (New-Object Text.UTF8Encoding($false)))
        $r = Invoke-Native 'netsh.exe' "wlan add profile filename=`"$tmp`" user=all" 30000
        Remove-Item $tmp -Force -ErrorAction SilentlyContinue
        if ($r.code -ne 0) { throw "创建无线配置失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    }
    $r2 = Invoke-Native 'netsh.exe' "wlan connect name=`"$ssid`" ssid=`"$ssid`"" 30000
    if ($r2.code -ne 0) { throw "连接失败：$(ConvertTo-PlainText ($r2.out + ' ' + $r2.err))" }
    return OkJson ([pscustomobject]@{ ssid = $ssid; connecting = $true })
}

Register-Route 'POST' '/api/net/wifi/disconnect' {
    param($ctx)
    $r = Invoke-Native 'netsh.exe' 'wlan disconnect' 20000
    if ($r.code -ne 0) { throw "断开失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    return OkJson ([pscustomobject]@{ disconnected = $true })
}

Register-Route 'GET' '/api/net/bluetooth' {
    param($ctx)
    $svc = Get-Service bthserv -ErrorAction SilentlyContinue
    $devices = @()
    try {
        foreach ($d in (Get-PnpDevice -Class Bluetooth -ErrorAction SilentlyContinue)) {
            $devices += [pscustomobject]@{ name = $d.FriendlyName; status = $d.Status.ToString(); instance = $d.InstanceId }
        }
    } catch { }
    return OkJson ([pscustomobject]@{
            service = $(if ($svc) { $svc.Status.ToString() } else { '不存在' })
            devices = @($devices)
        })
}

# ── 诊断 ─────────────────────────────────────────────
Register-Route 'GET' '/api/net/diag' {
    param($ctx)
    $items = @()
    $adapters = @(Get-NetAdapters)
    $active = $adapters | Where-Object { $_.status -eq 'Up' -and $_.ip } | Select-Object -First 1

    if (-not $active) {
        $items += [pscustomobject]@{ name = '网卡连接'; state = 'fail'; detail = '没有已连接且带 IP 的网卡'; ms = 0 }
    } else {
        $items += [pscustomobject]@{ name = '网卡连接'; state = 'pass'; detail = "$($active.name) · $($active.ip)/$($active.prefix) · 网关 $($active.gateway)"; ms = 0 }
    }

    $gw = ''
    if ($active) { $gw = $active.gateway }
    if ($gw) {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        $ok = $false
        try { $ok = Test-Connection -ComputerName $gw -Count 2 -Quiet -ErrorAction Stop } catch { }
        $sw.Stop()
        $items += [pscustomobject]@{ name = '网关连通'; state = $(if ($ok) { 'pass' } else { 'fail' }); detail = "$gw $(if ($ok) { '可达' } else { '不通' })"; ms = [int]$sw.ElapsedMilliseconds }
    } else {
        $items += [pscustomobject]@{ name = '网关连通'; state = 'skip'; detail = '未配置默认网关'; ms = 0 }
    }

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $ok2 = $false
    try { $ok2 = Test-Connection -ComputerName '223.5.5.5' -Count 2 -Quiet -ErrorAction Stop } catch { }
    $sw.Stop()
    $items += [pscustomobject]@{ name = '公网连通'; state = $(if ($ok2) { 'pass' } else { 'fail' }); detail = '223.5.5.5（阿里 DNS）'; ms = [int]$sw.ElapsedMilliseconds }

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $dnsOk = $false; $dnsDetail = ''
    try {
        $r = Resolve-DnsName -Name 'www.baidu.com' -Type A -ErrorAction Stop
        $ip = @($r | Where-Object { $_.IPAddress } | Select-Object -First 1).IPAddress
        $dnsOk = -not [string]::IsNullOrEmpty($ip)
        $dnsDetail = "www.baidu.com -> $ip"
    } catch { $dnsDetail = $_.Exception.Message }
    $sw.Stop()
    $items += [pscustomobject]@{ name = 'DNS 解析'; state = $(if ($dnsOk) { 'pass' } else { 'fail' }); detail = $dnsDetail; ms = [int]$sw.ElapsedMilliseconds }

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $httpOk = $false; $httpDetail = ''
    try {
        $req = [Net.HttpWebRequest]::Create('http://www.baidu.com/')
        $req.Timeout = 6000
        $req.Method = 'HEAD'
        $req.UserAgent = 'OpsMaster'
        $resp = $req.GetResponse()
        $httpOk = $true
        $httpDetail = "HTTP $([int]$resp.StatusCode)"
        $resp.Close()
    } catch { $httpDetail = $_.Exception.Message }
    $sw.Stop()
    $items += [pscustomobject]@{ name = 'HTTP 访问'; state = $(if ($httpOk) { 'pass' } else { 'warn' }); detail = $httpDetail; ms = [int]$sw.ElapsedMilliseconds }

    $items += [pscustomobject]@{ name = 'DNS 服务器'; state = 'info'; detail = $(if ($active) { $active.dns } else { '-' }); ms = 0 }
    return OkJson ([pscustomobject]@{ items = @($items); time = (Get-Date).ToString('HH:mm:ss') })
}

# ── IP 台账 ──────────────────────────────────────────
Register-Route 'GET' '/api/net/ipbook' {
    param($ctx)
    $d = Read-DataJson 'ipbook.json' @()
    return OkJson ([pscustomobject]@{ items = @($d) })
}

Register-Route 'POST' '/api/net/ipbook' {
    param($ctx)
    $items = @(B $ctx 'items' @())
    $clean = @()
    foreach ($i in $items) {
        $clean += [pscustomobject]@{ name = [string]$i.name; ip = [string]$i.ip; note = [string]$i.note }
    }
    Write-DataJson 'ipbook.json' @($clean)
    return OkJson ([pscustomobject]@{ saved = $true; total = @($clean).Count })
}

Register-Route 'POST' '/api/net/ping' {
    param($ctx)
    $target = [string](B $ctx 'target' '')
    $count = [int](B $ctx 'count' 3)
    if ([string]::IsNullOrWhiteSpace($target)) { throw '缺少目标地址' }
    if ($count -lt 1) { $count = 1 }
    if ($count -gt 10) { $count = 10 }
    $r = Invoke-Native 'ping.exe' "-n $count $target" 30000
    return OkJson ([pscustomobject]@{ target = $target; output = (ConvertTo-PlainText ($r.out + "`r`n" + $r.err)); code = $r.code })
}
