# ═══════════════════════════════════════════════════════════
#  打印雷达：网段发现（端口扫描 + SNMP + HTTP 标题）
# ═══════════════════════════════════════════════════════════

function ConvertTo-IpLong([string]$ip) {
    $b = [Net.IPAddress]::Parse($ip).GetAddressBytes()
    return ([uint32]$b[0] * 16777216 + [uint32]$b[1] * 65536 + [uint32]$b[2] * 256 + [uint32]$b[3])
}

function ConvertFrom-IpLong([uint32]$v) {
    $a = [int](($v -shr 24) -band 255)
    $b = [int](($v -shr 16) -band 255)
    $c = [int](($v -shr 8) -band 255)
    $d = [int]($v -band 255)
    return "$a.$b.$c.$d"
}

function New-BerTlv([byte]$tag, [byte[]]$content) {
    $len = $content.Length
    $lenBytes = @()
    if ($len -lt 128) { $lenBytes = @([byte]$len) }
    else {
        $tmp = @()
        $v = $len
        while ($v -gt 0) { $tmp = @([byte]($v -band 255)) + $tmp; $v = $v -shr 8 }
        $lenBytes = @([byte](0x80 -bor $tmp.Count)) + $tmp
    }
    $out = New-Object 'System.Collections.Generic.List[byte]'
    $out.Add($tag)
    foreach ($x in $lenBytes) { $out.Add([byte]$x) }
    foreach ($x in $content) { $out.Add([byte]$x) }
    return $out.ToArray()
}

function Get-SnmpString([string]$ip, [byte[]]$oid, [int]$timeoutMs = 1500) {
    try {
        $vb = New-BerTlv 0x30 ((New-BerTlv 0x06 $oid) + [byte[]](0x05, 0x00))
        $vbl = New-BerTlv 0x30 $vb
        $reqId = [byte[]](0x02, 0x04, 0x12, 0x34, 0x56, 0x78)
        $pdu = New-BerTlv 0xA0 ($reqId + [byte[]](0x02, 0x01, 0x00, 0x02, 0x01, 0x00) + $vbl)
        $community = New-BerTlv 0x04 ([Text.Encoding]::ASCII.GetBytes('public'))
        $msg = New-BerTlv 0x30 ([byte[]](0x02, 0x01, 0x01) + $community + $pdu)

        $udp = New-Object Net.Sockets.UdpClient
        $udp.Client.ReceiveTimeout = $timeoutMs
        $ep = New-Object Net.IPEndPoint([Net.IPAddress]::Parse($ip), 161)
        [void]$udp.Send($msg, $msg.Length, $ep)
        $task = $udp.ReceiveAsync()
        if (-not $task.Wait($timeoutMs)) { $udp.Close(); return '' }
        $data = $task.Result.Buffer
        $udp.Close()
        if ($null -eq $data -or $data.Length -lt 10) { return '' }

        # 在响应里定位 OID，再取其后第一个 OctetString
        $idx = -1
        for ($i = 0; $i -lt $data.Length - $oid.Length; $i++) {
            $hit = $true
            for ($j = 0; $j -lt $oid.Length; $j++) { if ($data[$i + $j] -ne $oid[$j]) { $hit = $false; break } }
            if ($hit) { $idx = $i + $oid.Length; break }
        }
        if ($idx -lt 0) { return '' }
        while ($idx -lt $data.Length -and $data[$idx] -ne 0x04) { $idx++ }
        if ($idx + 1 -ge $data.Length) { return '' }
        $len = [int]$data[$idx + 1]
        $start = $idx + 2
        if ($len -ge 128) {
            $cnt = $len - 128
            $len = 0
            for ($k = 0; $k -lt $cnt; $k++) { $len = $len * 256 + [int]$data[$start + $k] }
            $start = $start + $cnt
        }
        if ($start + $len -gt $data.Length) { return '' }
        $raw = New-Object byte[] $len
        [Array]::Copy($data, $start, $raw, 0, $len)
        $text = [Text.Encoding]::UTF8.GetString($raw)
        $text = ($text -replace '[^\x20-\x7E\u4e00-\u9fa5]', ' ').Trim()
        return $text
    } catch { return '' }
}

function Get-HttpTitle([string]$ip) {
    try {
        $req = [Net.HttpWebRequest]::Create("http://$ip/")
        $req.Timeout = 2500
        $req.ReadWriteTimeout = 2500
        $req.UserAgent = 'Mozilla/5.0 OpsMaster'
        $req.Method = 'GET'
        $resp = $req.GetResponse()
        $stream = $resp.GetResponseStream()
        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)
        $buf = New-Object char[] 4096
        $n = $reader.Read($buf, 0, $buf.Length)
        $reader.Close()
        $resp.Close()
        if ($n -le 0) { return '' }
        $html = New-Object string($buf, 0, $n)
        if ($html -match '(?is)<title[^>]*>(.*?)</title>') {
            $t = $matches[1].Trim() -replace '\s+', ' '
            return $t
        }
        return ''
    } catch { return '' }
}

function Get-PrinterBrand([string]$text) {
    $map = @(
        @{ k = 'KONICA MINOLTA|bizhub|柯尼卡'; b = '柯尼卡美能达' },
        @{ k = 'HEWLETT|LaserJet|OfficeJet|DeskJet|HP '; b = '惠普 HP' },
        @{ k = 'Canon|imageRUNNER|iR-ADV|imageCLASS'; b = '佳能 Canon' },
        @{ k = 'EPSON|Epson|L3[0-9]{3}|LQ-'; b = '爱普生 Epson' },
        @{ k = 'Brother|brother'; b = '兄弟 Brother' },
        @{ k = 'FUJI XEROX|Fuji Xerox|Apeos'; b = '富士施乐' },
        @{ k = 'RICOH|Ricoh|Aficio|IM C'; b = '理光 Ricoh' },
        @{ k = 'KYOCERA|TASKalfa|ECOSYS'; b = '京瓷 Kyocera' },
        @{ k = 'LEXMARK|Lexmark'; b = '利盟 Lexmark' },
        @{ k = 'Samsung|三星'; b = '三星 Samsung' },
        @{ k = 'SHARP|Sharp'; b = '夏普 Sharp' },
        @{ k = 'TOSHIBA|Tec'; b = '东芝 Toshiba' },
        @{ k = 'PANTUM|奔图'; b = '奔图 Pantum' },
        @{ k = 'DELL|Dell'; b = '戴尔 Dell' }
    )
    foreach ($m in $map) { if ($text -match $m.k) { return $m.b } }
    return '未知设备'
}

function Invoke-PrinterScan {
    $startIp = [string]$script:Args.start
    $endIp = [string]$script:Args.end
    $timeout = [int]$script:Args.timeout
    if ($timeout -lt 100) { $timeout = 400 }

    Set-Stage '生成扫描地址列表' 2
    $s = ConvertTo-IpLong $startIp
    $e = ConvertTo-IpLong $endIp
    if ($e -lt $s) { $tmp = $s; $s = $e; $e = $tmp }
    $count = $e - $s + 1
    if ($count -gt 1024) { throw '单次扫描最多 1024 个地址，请缩小范围' }
    $ips = @()
    for ($i = $s; $i -le $e; $i++) { $ips += (ConvertFrom-IpLong ([uint32]$i)) }
    Add-Log "扫描范围 $startIp - $endIp，共 $count 个地址，超时 ${timeout}ms"

    Set-Stage '端口探测（9100 / 631 / 80）' 10
    $ports = @(9100, 631, 80)
    $pending = New-Object System.Collections.ArrayList
    foreach ($ip in $ips) {
        foreach ($p in $ports) {
            try {
                $c = New-Object Net.Sockets.TcpClient
                $ar = $c.BeginConnect($ip, $p, $null, $null)
                [void]$pending.Add([pscustomobject]@{ ip = $ip; port = $p; client = $c; ar = $ar })
            } catch { }
        }
    }
    Start-Sleep -Milliseconds ($timeout + 150)

    $open = @{}
    foreach ($p in $pending) {
        $done = $false
        try { $done = $p.ar.AsyncWaitHandle.WaitOne(0) } catch { }
        if ($done) {
            try {
                $p.client.EndConnect($p.ar)
                if (-not $open.ContainsKey($p.ip)) { $open[$p.ip] = @() }
                $open[$p.ip] = @($open[$p.ip]) + $p.port
            } catch { }
        }
        try { $p.client.Close() } catch { }
    }
    Add-Log "端口探测完成，响应主机 $($open.Keys.Count) 台"
    Set-Stage '识别品牌与型号' 45

    $rows = @()
    $n = 0
    foreach ($ip in $open.Keys) {
        $n++
        $openPorts = @($open[$ip])
        $descr = ''
        if ($openPorts -contains 161 -or $openPorts -contains 9100) {
            $descr = Get-SnmpString $ip ([byte[]](0x2B, 0x06, 0x01, 0x02, 0x01, 0x01, 0x01, 0x00))
        }
        $title = ''
        if ($openPorts -contains 80) { $title = Get-HttpTitle $ip }
        $combined = "$descr $title"
        $brand = Get-PrinterBrand $combined
        $isPrinter = ($openPorts -contains 9100) -or ($openPorts -contains 631) -or ($descr -match 'print|打印机') -or ($brand -ne '未知设备')
        if (-not $isPrinter) { continue }

        $model = ''
        if ($descr) { $model = $descr }
        elseif ($title) { $model = $title }
        if ($model.Length -gt 80) { $model = $model.Substring(0, 80) }

        $rows += [pscustomobject]@{
            ip     = $ip
            brand  = $brand
            model  = $model
            ports  = (@($openPorts | Sort-Object) -join ', ')
            descr  = $descr
            title  = $title
            web    = "http://$ip/"
            status = '在线'
        }
        Add-Log "发现 $ip · $brand · $model" 'ok'
        $script:State.result = [pscustomobject]@{ items = @($rows) }
        Save-State
    }

    Set-Stage '整理结果' 90
    if ($rows.Count -eq 0) {
        Add-Log '该范围内未发现打印机。建议确认打印机 IP、网段是否一致，或先在打印机面板打印配置页核对地址。' 'warn'
    }
    $file = Join-Path $script:DataDir 'printer_scan_latest.json'
    [IO.File]::WriteAllText($file, (ConvertTo-Json -InputObject ([pscustomobject]@{ time = (Get-Date).ToString('s'); start = $startIp; end = $endIp; items = @($rows) }) -Depth 6 -Compress), $script:Utf8)
    Complete-Task ([pscustomobject]@{ items = @($rows); total = @($rows).Count; checked = $count; file = $file })
}
