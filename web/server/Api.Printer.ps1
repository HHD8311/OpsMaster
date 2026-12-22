# ═══════════════════════════════════════════════════════════
#  打印雷达 PrintScout · 接口
#  局域网发现 / 本机打印机 / 驱动安装
# ═══════════════════════════════════════════════════════════

# ── 从 INF 里解析出型号名（装完驱动包后用型号名向打印子系统注册驱动）──
function Get-InfDriverNames([string]$inf, [int]$max = 60) {
    $names = New-Object System.Collections.ArrayList
    $lines = @()
    try { $lines = @(Get-Content -LiteralPath $inf -Encoding Default -ErrorAction Stop) } catch { return @() }

    $strings = @{}
    $sections = @{}
    $cur = ''
    foreach ($raw in $lines) {
        $t = $raw.Trim()
        if ($t.Length -eq 0 -or $t.StartsWith(';')) { continue }
        if ($t.StartsWith('[') -and $t.EndsWith(']')) {
            $cur = $t.Substring(1, $t.Length - 2).Trim().ToLower()
            if (-not $sections.ContainsKey($cur)) { $sections[$cur] = New-Object System.Collections.ArrayList }
            continue
        }
        if ($cur -eq '') { continue }
        [void]$sections[$cur].Add($t)
    }

    if ($sections.ContainsKey('strings')) {
        foreach ($l in $sections['strings']) {
            $i = $l.IndexOf('=')
            if ($i -le 0) { continue }
            $k = $l.Substring(0, $i).Trim().Trim('%').ToLower()
            $v = $l.Substring($i + 1).Trim()
            $j = $v.IndexOf(';')
            if ($j -ge 0) { $v = $v.Substring(0, $j).Trim() }
            if ($k) { $strings[$k] = $v }
        }
    }

    # 把 %字符串键% 展开成真实文本
    function Expand-Str([string]$s) {
        if (-not $s) { return '' }
        $out = $s
        for ($n = 0; $n -lt 10; $n++) {
            $m = [regex]::Match($out, '%([^%]+)%')
            if (-not $m.Success) { break }
            $key = $m.Groups[1].Value.ToLower()
            if (-not $strings.ContainsKey($key)) { break }
            $out = $out.Substring(0, $m.Index) + $strings[$key] + $out.Substring($m.Index + $m.Length)
        }
        return $out.Trim().Trim('"')
    }

    # [Manufacturer] 段里 = 右边第一段就是型号段名
    $cand = New-Object System.Collections.ArrayList
    foreach ($k in @($sections.Keys)) {
        if ($k -notlike 'manufacturer*') { continue }
        foreach ($l in $sections[$k]) {
            $i = $l.IndexOf('=')
            if ($i -le 0) { continue }
            $rhs = $l.Substring($i + 1)
            $j = $rhs.IndexOf(';')
            if ($j -ge 0) { $rhs = $rhs.Substring(0, $j) }
            $first = ($rhs -split ',')[0].Trim()
            if ($first) { [void]$cand.Add($first.ToLower()) }
        }
    }
    if ($sections.ContainsKey('models')) { [void]$cand.Add('models') }

    $variants = @('', '.nt', '.ntx86', '.ntamd64', '.ntarm', '.ntarm64', '.ntia64')
    foreach ($c in $cand) {
        foreach ($sfx in $variants) {
            $sn = $c + $sfx
            if (-not $sections.ContainsKey($sn)) { continue }
            foreach ($l in $sections[$sn]) {
                $i = $l.IndexOf('=')
                if ($i -le 0) { continue }
                $left = $l.Substring(0, $i).Trim()
                $name = Expand-Str $left
                if ($name.Length -ge 2 -and $name.IndexOf('%') -lt 0 -and -not $names.Contains($name)) {
                    [void]$names.Add($name)
                }
                if ($names.Count -ge $max) { break }
            }
        }
    }
    return @($names)
}

Register-Route 'GET' '/api/printer/local' {
    param($ctx)
    $items = @()
    foreach ($p in (Get-Printer -ErrorAction SilentlyContinue)) {
        $jobs = 0
        try { $jobs = @(Get-PrintJob -PrinterName $p.Name -ErrorAction SilentlyContinue).Count } catch { }
        $items += [pscustomobject]@{
            name = $p.Name; driver = $p.DriverName; port = $p.PortName
            shared = [bool]$p.Shared; status = $p.PrinterStatus.ToString()
            jobs = $jobs; published = [bool]$p.Published; location = $p.Location
            type = $p.Type.ToString()
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

# ── 建打印队列看护：Add-Printer 在部分驱动（HP Universal 等）上会长时间不返回，
#    这里改成限时创建 + 以注册表里队列是否真的出现来判定，避免接口和页面一起卡住 ──
function Test-PrintQueue([string]$name) {
    if ([string]::IsNullOrWhiteSpace($name)) { return $false }
    try { return (Test-Path -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers\' + $name)) } catch { return $false }
}

function Add-PrintQueueSafe([string]$name, [string]$driver, [string]$port, [int]$waitSec = 90) {
    if (Test-PrintQueue $name) { return $true }

    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('ops_queue_' + [Guid]::NewGuid().ToString('N') + '.ps1')
    $n = ([string]$name).Replace("'", "''")
    $d = ([string]$driver).Replace("'", "''")
    $p = ([string]$port).Replace("'", "''")
    $code = "`$ErrorActionPreference = 'Stop'`r`nAdd-Printer -Name '$n' -DriverName '$d' -PortName '$p'`r`nexit 0`r`n"
    [IO.File]::WriteAllText($tmp, $code, (New-Object System.Text.UTF8Encoding($true)))

    $psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $proc = $null
    try {
        $proc = Start-Process -FilePath $psExe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NonInteractive', '-File', $tmp) -PassThru -WindowStyle Hidden
        $deadline = (Get-Date).AddSeconds($waitSec)
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 600
            if (Test-PrintQueue $name) { break }
            try { if ($proc.HasExited) { break } } catch { }
        }
        if (Test-PrintQueue $name) {
            try { if (-not $proc.HasExited) { $proc.Kill() } } catch { }
            Start-Sleep -Milliseconds 400
        } else {
            try { if (-not $proc.HasExited) { $proc.Kill() } } catch { }
        }
    } catch { }

    if (Test-PrintQueue $name) {
        try { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue } catch { }
        return $true
    }

    # 兜底：printui.dll 方式再建一次
    $infPath = ''
    try { $dd = Get-PrinterDriver -Name $driver -ErrorAction SilentlyContinue; if ($dd) { $infPath = [string]$dd.InfPath } } catch { }
    if ([string]::IsNullOrWhiteSpace($infPath) -or -not (Test-Path -LiteralPath $infPath)) { $infPath = Join-Path $env:SystemRoot 'inf\ntprint.inf' }
    $argLine = 'printui.dll,PrintUIEntry /if /b "' + $name + '" /f "' + $infPath + '" /r "' + $port + '" /m "' + $driver + '"'
    try {
        $p2 = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList $argLine -PassThru -WindowStyle Hidden
        $deadline2 = (Get-Date).AddSeconds(45)
        while ((Get-Date) -lt $deadline2) {
            Start-Sleep -Milliseconds 600
            if (Test-PrintQueue $name) { break }
            try { if ($p2.HasExited) { break } } catch { }
        }
        if (-not (Test-PrintQueue $name)) { try { $p2.Kill() } catch { } }
        Start-Sleep -Milliseconds 400
    } catch { }

    try { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue } catch { }
    return (Test-PrintQueue $name)
}

Register-Route 'GET' '/api/printer/drivers' {
    param($ctx)
    $items = @()
    foreach ($d in (Get-PrinterDriver -ErrorAction SilentlyContinue)) {
        $items += [pscustomobject]@{
            name = $d.Name; manufacturer = $d.Manufacturer; version = $d.DriverVersion
            environment = $d.PrinterEnvironment; path = $d.InfPath
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

Register-Route 'GET' '/api/printer/jobs' {
    param($ctx)
    $name = [string](Q $ctx 'name' '')
    $items = @()
    foreach ($j in (Get-PrintJob -PrinterName $name -ErrorAction SilentlyContinue)) {
        $items += [pscustomobject]@{
            id = $j.Id; document = $j.DocumentName; user = $j.UserName
            status = $j.JobStatus.ToString(); submitted = $(if ($j.SubmittedTime) { $j.SubmittedTime.ToString('yyyy-MM-dd HH:mm:ss') } else { '' })
            size = $j.Size
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

Register-Route 'POST' '/api/printer/remove' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    if ([string]::IsNullOrWhiteSpace($name)) { throw '缺少打印机名称' }
    Remove-Printer -Name $name -ErrorAction Stop
    Write-SrvLog "删除打印机 $name"
    return OkJson ([pscustomobject]@{ name = $name; removed = $true })
}

Register-Route 'POST' '/api/printer/clear' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    if ([string]::IsNullOrWhiteSpace($name)) { throw '缺少打印机名称' }
    $n = 0
    foreach ($j in (Get-PrintJob -PrinterName $name -ErrorAction SilentlyContinue)) {
        try { Remove-PrintJob -PrinterName $name -ID $j.Id -ErrorAction Stop; $n++ } catch { }
    }
    return OkJson ([pscustomobject]@{ name = $name; cleared = $n })
}

Register-Route 'POST' '/api/printer/default' {
    param($ctx)
    $name = [string](B $ctx 'name' '')
    $r = Invoke-Native 'rundll32.exe' 'printui.dll,PrintUIEntry /y /n "' + $name + '"' 30000
    if ($r.code -ne 0) { throw "设置默认打印机失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    return OkJson ([pscustomobject]@{ name = $name; default = $true })
}

Register-Route 'POST' '/api/printer/install' {
    param($ctx)
    $inf = ([string](B $ctx 'inf' '')).Trim()
    $name = ([string](B $ctx 'name' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($inf)) { throw '请选择 INF 文件或驱动目录' }
    $target = $inf
    if (Test-Path -LiteralPath $inf -PathType Container) {
        $infs = @(Get-ChildItem -LiteralPath $inf -Filter *.inf -File -ErrorAction SilentlyContinue)
        if ($infs.Count -eq 0) { throw "目录中没有 INF：$inf" }
        $target = $infs[0].FullName
    } elseif (-not (Test-Path -LiteralPath $inf -PathType Leaf)) {
        throw "文件不存在：$inf"
    }
    $r = Invoke-Native 'pnputil.exe' "/add-driver `"$target`" /install" 600000
    $out = ConvertTo-PlainText ($r.out + "`r`n" + $r.err)
    $ok = ($r.code -eq 0 -or $r.code -eq 3010)

    # 装进驱动库后还要向打印子系统注册，否则「添加打印机」里选不到这个驱动
    $driver = ''
    if ($ok) {
        $cands = @()
        if ($name) { $cands = @($name) }
        else { $cands = @(Get-InfDriverNames $target) }
        foreach ($c in ($cands | Select-Object -First 8)) {
            if (Get-PrinterDriver -Name $c -ErrorAction SilentlyContinue) { $driver = $c; break }
            try {
                try { Add-PrinterDriver -Name $c -InfPath $target -ErrorAction Stop }
                catch { Add-PrinterDriver -Name $c -ErrorAction Stop }
                $driver = $c
                break
            } catch { $out += "`r`n注册驱动 $c 失败：$($_.Exception.Message)" }
        }
        if ($driver) { $out += "`r`n已注册打印机驱动：$driver" }
        elseif ($cands.Count -eq 0) { $out += "`r`n没有从 INF 里解析到型号名，请改用「添加网络打印机」里已有的驱动，或在主程序里安装。" }
    }

    Write-SrvLog "安装驱动 $target 返回码 $($r.code) 注册驱动 $driver"
    return OkJson ([pscustomobject]@{ inf = $target; code = $r.code; output = $out; success = $ok; driver = $driver })
}

Register-Route 'POST' '/api/printer/extract' {
    param($ctx)
    $src = ([string](B $ctx 'path' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($src) -or -not (Test-Path -LiteralPath $src -PathType Leaf)) { throw "驱动包不存在：$src" }
    $ext = [IO.Path]::GetExtension($src).ToLower()
    if (@('.zip', '.cab', '.exe') -notcontains $ext) { throw '仅支持 .zip / .cab / .exe（自解压包）' }

    Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
    try {
        Add-Type -TypeDefinition 'public static class OpsZipSig { public static int Find(byte[] b){ for(int i=0;i<b.Length-4;i++){ if(b[i]==0x50&&b[i+1]==0x4B&&b[i+2]==0x03&&b[i+3]==0x04) return i; } return -1; } }' -ErrorAction Stop
    } catch { }

    $dir = Join-Path $env:TEMP ("OpsMaster_Driver\" + (Get-Date -Format 'yyyyMMdd_HHmmss') + '_' + (Get-Random -Maximum 99999))
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $mode = ''
    if ($ext -eq '.zip') {
        [IO.Compression.ZipFile]::ExtractToDirectory($src, $dir)
        $mode = 'zip'
    } elseif ($ext -eq '.cab') {
        # 用 Shell 命名空间解包（expand.exe 在部分环境会把目标目录当成文件名）
        $ok = $false
        try {
            $sh = New-Object -ComObject Shell.Application
            $cabNs = $sh.NameSpace($src)
            $dstNs = $sh.NameSpace($dir)
            if ($cabNs -and $dstNs) {
                foreach ($it in $cabNs.Items()) { $dstNs.CopyHere($it, 0x14) }
                $deadline = (Get-Date).AddSeconds(30)
                while ((Get-Date) -lt $deadline) {
                    if (@(Get-ChildItem -LiteralPath $dir -Recurse -File -ErrorAction SilentlyContinue).Count -gt 0) { break }
                    Start-Sleep -Milliseconds 300
                }
                $ok = @(Get-ChildItem -LiteralPath $dir -Recurse -File -ErrorAction SilentlyContinue).Count -gt 0
            }
        } catch { }
        if (-not $ok) {
            $r = Invoke-Native 'expand.exe' "`"$src`" -F:* `"$dir`"" 300000
            if ($r.code -ne 0) { throw "cab 解包失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
        }
        $mode = 'cab'
    } else {
        $bytes = [IO.File]::ReadAllBytes($src)
        $off = [OpsZipSig]::Find($bytes)
        if ($off -lt 0) { throw '没有在 exe 中找到内嵌 ZIP（可能不是自解压包），请先手动解压后再选择 .inf' }
        $zipTmp = Join-Path $dir '_embedded.zip'
        $fs = [IO.File]::Create($zipTmp)
        try { $fs.Write($bytes, $off, $bytes.Length - $off) } finally { $fs.Close() }
        $sub = Join-Path $dir 'files'
        New-Item -ItemType Directory -Force -Path $sub | Out-Null
        [IO.Compression.ZipFile]::ExtractToDirectory($zipTmp, $sub)
        Remove-Item $zipTmp -Force -ErrorAction SilentlyContinue
        $mode = 'exe-sfx'
    }

    $items = @()
    foreach ($f in (Get-ChildItem -LiteralPath $dir -Filter '*.inf' -File -Recurse -ErrorAction SilentlyContinue)) {
        $low = $f.FullName.ToLower()
        $arch = 'x86'; $score = 20
        if ($low -match 'arm64|a64') { $arch = 'ARM64'; $score = 10 }
        elseif ($low -match 'x64|amd64') { $arch = 'x64'; $score = 30 }
        $items += [pscustomobject]@{ path = $f.FullName; name = $f.Name; arch = $arch; score = $score; size = $f.Length }
    }
    $items = @($items | Sort-Object -Property score -Descending)
    if ($items.Count -eq 0) { throw '解压完成，但包内没有找到 INF 文件' }
    Write-SrvLog "解压驱动包 $src（$mode），找到 $($items.Count) 个 INF"
    return OkJson ([pscustomobject]@{ dir = $dir; source = $src; mode = $mode; count = $items.Count; items = $items })
}

Register-Route 'POST' '/api/printer/add' {
    param($ctx)
    $ip = ([string](B $ctx 'ip' '')).Trim()
    $name = ([string](B $ctx 'name' '')).Trim()
    $driver = ([string](B $ctx 'driver' '')).Trim()
    if ($ip -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw '打印机 IP 不合法' }
    if ([string]::IsNullOrWhiteSpace($driver)) { throw '请选择已安装的打印机驱动' }
    if ([string]::IsNullOrWhiteSpace($name)) { $name = "网络打印机 $ip" }
    $portName = "IP_$ip"
    if (-not (Get-PrinterPort -Name $portName -ErrorAction SilentlyContinue)) {
        Add-PrinterPort -Name $portName -PrinterHostAddress $ip -ErrorAction Stop
    }
    if (Test-PrintQueue $name) { throw "打印机名称已存在：$name" }
    if (-not (Add-PrintQueueSafe $name $driver $portName)) {
        throw "创建打印队列失败：打印后台超过 90 秒没有建出队列。可重启 Print Spooler 服务后重试，或用 exe 版「打印雷达」再试一次"
    }
    return OkJson ([pscustomobject]@{ name = $name; ip = $ip; port = $portName; driver = $driver })
}

Register-Route 'POST' '/api/printer/scan' {
    param($ctx)
    $startIp = ([string](B $ctx 'start' '')).Trim()
    $endIp = ([string](B $ctx 'end' '')).Trim()
    $timeout = [int](B $ctx 'timeout' 500)
    if ($startIp -notmatch '^\d{1,3}(\.\d{1,3}){3}$' -or $endIp -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw '起止 IP 格式不正确' }
    if ($timeout -lt 100) { $timeout = 100 }
    if ($timeout -gt 3000) { $timeout = 3000 }
    $task = Start-BackgroundTask 'printerscan' "局域网打印机发现 $startIp - $endIp" ([pscustomobject]@{ start = $startIp; end = $endIp; timeout = $timeout })
    return OkJson $task
}

Register-Route 'GET' '/api/printer/vendors' {
    param($ctx)
    $items = @(
        [pscustomobject]@{ brand = '惠普 HP'; url = 'https://support.hp.com/cn-zh/drivers' },
        [pscustomobject]@{ brand = '柯尼卡美能达 KONICA MINOLTA'; url = 'https://www.konicaminolta.com.cn/support/download/' },
        [pscustomobject]@{ brand = '佳能 Canon'; url = 'https://www.canon.com.cn/supports/download/' },
        [pscustomobject]@{ brand = '爱普生 Epson'; url = 'https://www.epson.com.cn/Apps/tech_support/guide/' },
        [pscustomobject]@{ brand = '兄弟 Brother'; url = 'https://www.brother.cn/support/download' },
        [pscustomobject]@{ brand = '富士施乐 Fuji Xerox'; url = 'https://www.fujifilm.com/fbcn/support/download' },
        [pscustomobject]@{ brand = '理光 Ricoh'; url = 'https://www.ricoh.com.cn/support/download' },
        [pscustomobject]@{ brand = '京瓷 Kyocera'; url = 'https://www.kyoceradocumentsolutions.com.cn/support/' }
    )
    return OkJson ([pscustomobject]@{ items = $items })
}
