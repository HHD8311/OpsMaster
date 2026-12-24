# ═══════════════════════════════════════════════════════════
#  运维总管 OpsMaster · 网页版服务端公共层
#  HTTP 解析/响应、路由注册、JSON、后台任务、系统工具
# ═══════════════════════════════════════════════════════════

# ── 日志 ──────────────────────────────────────────────
function Write-SrvLog([string]$msg, [string]$level = 'INFO') {
    try {
        $line = ('{0} [{1}] {2}' -f (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'), $level, $msg)
        [IO.File]::AppendAllText($script:ServerLogPath, $line + "`r`n", $script:Utf8)
    } catch { }
}

# ── JSON ──────────────────────────────────────────────
function ConvertTo-JsonSafe($obj) {
    if ($null -eq $obj) { return 'null' }
    return (ConvertTo-Json -InputObject $obj -Depth 12 -Compress)
}

function OkJson($data) {
    [pscustomobject]@{ ok = $true; data = $data }
}

function ErrJson([string]$msg, [string]$detail = '') {
    [pscustomobject]@{ ok = $false; error = $msg; detail = $detail }
}

# ── 路由 ──────────────────────────────────────────────
$script:Routes = New-Object System.Collections.ArrayList

function Register-Route([string]$Method, [string]$Path, [scriptblock]$Handler) {
    [void]$script:Routes.Add([pscustomobject]@{ Method = $Method.ToUpper(); Path = $Path; Handler = $Handler })
}

function Find-Route([string]$Method, [string]$Path) {
    foreach ($r in $script:Routes) {
        if ($r.Method -eq $Method -and $r.Path -eq $Path) { return $r }
    }
    return $null
}

# ── HTTP 读取 ─────────────────────────────────────────
function Read-HttpRequest($stream) {
    $raw = New-Object 'System.Collections.Generic.List[byte]'
    $buf = New-Object byte[] 8192
    $headerEnd = -1
    while ($true) {
        $n = $stream.Read($buf, 0, $buf.Length)
        if ($n -le 0) { break }
        for ($i = 0; $i -lt $n; $i++) { $raw.Add($buf[$i]) }
        $cnt = $raw.Count
        if ($cnt -ge 4) {
            $t = $cnt - 4
            if ($raw[$t] -eq 13 -and $raw[$t + 1] -eq 10 -and $raw[$t + 2] -eq 13 -and $raw[$t + 3] -eq 10) { $headerEnd = $t; break }
        }
        if ($cnt -gt 262144) { break }
    }
    if ($headerEnd -lt 0) { return $null }

    $headBytes = New-Object byte[] $headerEnd
    for ($i = 0; $i -lt $headerEnd; $i++) { $headBytes[$i] = $raw[$i] }
    $text = [Text.Encoding]::ASCII.GetString($headBytes)
    $lines = $text -split "`r`n"
    if (-not $lines -or $lines.Count -lt 1) { return $null }
    $first = $lines[0] -split ' '
    if ($first.Count -lt 2) { return $null }
    $method = $first[0]
    $target = $first[1]

    $headers = @{}
    for ($i = 1; $i -lt $lines.Count; $i++) {
        $ln = $lines[$i]
        if ([string]::IsNullOrWhiteSpace($ln)) { continue }
        $idx = $ln.IndexOf(':')
        if ($idx -gt 0) {
            $k = $ln.Substring(0, $idx).Trim().ToLower()
            $headers[$k] = $ln.Substring($idx + 1).Trim()
        }
    }

    $len = 0
    if ($headers.ContainsKey('content-length')) { [void][int]::TryParse($headers['content-length'], [ref]$len) }
    $bodyBytes = New-Object byte[] ([Math]::Max($len, 0))
    $read = 0
    $remain = $raw.Count - ($headerEnd + 4)
    if ($remain -gt 0 -and $len -gt 0) {
        $copy = [Math]::Min($remain, $len)
        for ($i = 0; $i -lt $copy; $i++) { $bodyBytes[$i] = $raw[$headerEnd + 4 + $i] }
        $read = $copy
    }
    while ($read -lt $len) {
        $n = $stream.Read($bodyBytes, $read, $len - $read)
        if ($n -le 0) { break }
        $read += $n
    }
    $bodyText = ''
    if ($len -gt 0) { $bodyText = [Text.Encoding]::UTF8.GetString($bodyBytes, 0, $read) }

    return [pscustomobject]@{ Method = $method.ToUpper(); Target = $target; Headers = $headers; BodyText = $bodyText }
}

# ── HTTP 响应 ─────────────────────────────────────────
$script:StatusText = @{
    200 = 'OK'; 201 = 'Created'; 204 = 'No Content'; 301 = 'Moved Permanently'; 302 = 'Found'
    304 = 'Not Modified'; 400 = 'Bad Request'; 403 = 'Forbidden'; 404 = 'Not Found'
    405 = 'Method Not Allowed'; 500 = 'Internal Server Error'
}

function Send-HttpBytes($stream, [byte[]]$bytes, [string]$contentType, [int]$status = 200, [string]$extra = '') {
    $st = 'OK'
    if ($script:StatusText.ContainsKey($status)) { $st = $script:StatusText[$status] }
    $head = "HTTP/1.1 $status $st`r`n" +
            "Content-Type: $contentType`r`n" +
            "Content-Length: $($bytes.Length)`r`n" +
            "Cache-Control: no-store`r`n" +
            "X-Content-Type-Options: nosniff`r`n" +
            "Connection: close`r`n" + $extra + "`r`n"
    $hb = [Text.Encoding]::ASCII.GetBytes($head)
    $stream.Write($hb, 0, $hb.Length)
    if ($bytes.Length -gt 0) { $stream.Write($bytes, 0, $bytes.Length) }
    $stream.Flush()
}

function Send-Json($stream, $obj, [int]$status = 200) {
    $json = ConvertTo-JsonSafe $obj
    Send-HttpBytes $stream ([Text.Encoding]::UTF8.GetBytes($json)) 'application/json; charset=utf-8' $status
}

# ── 请求上下文 ────────────────────────────────────────
function New-Context($req) {
    $target = $req.Target
    $path = $target
    $query = @{}
    $qi = $target.IndexOf('?')
    if ($qi -ge 0) {
        $path = $target.Substring(0, $qi)
        $qs = $target.Substring($qi + 1)
        foreach ($pair in $qs.Split('&')) {
            if ([string]::IsNullOrWhiteSpace($pair)) { continue }
            $kv = $pair.Split('=', 2)
            $k = [Uri]::UnescapeDataString($kv[0])
            $v = ''
            if ($kv.Count -gt 1) { $v = [Uri]::UnescapeDataString($kv[1].Replace('+', ' ')) }
            $query[$k] = $v
        }
    }
    $body = $null
    if (-not [string]::IsNullOrWhiteSpace($req.BodyText)) {
        try { $body = $req.BodyText | ConvertFrom-Json } catch { $body = $null }
    }
    return [pscustomobject]@{
        Method  = $req.Method
        Path    = $path
        Query   = $query
        Body    = $body
        RawBody = $req.BodyText
        Headers = $req.Headers
    }
}

function Q($ctx, [string]$name, $default = $null) {
    if ($ctx.Query.ContainsKey($name)) { return $ctx.Query[$name] }
    return $default
}

function B($ctx, [string]$name, $default = $null) {
    if ($null -eq $ctx.Body) { return $default }
    $p = $ctx.Body.PSObject.Properties[$name]
    if ($null -eq $p -or $null -eq $p.Value) { return $default }
    return $p.Value
}

# ── 后台任务 ─────────────────────────────────────────
function New-TaskId { return [guid]::NewGuid().ToString('N').Substring(0, 12) }

function Start-BackgroundTask([string]$Kind, [string]$Title, $Payload) {
    $id = New-TaskId
    $json = ConvertTo-JsonSafe $Payload
    $b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($json))
    $statePath = Join-Path $script:TaskDir "$id.json"
    $init = [pscustomobject]@{
        id = $id; kind = $Kind; title = $Title; state = 'queued'; progress = 0
        stage = '已排队'; startedAt = (Get-Date).ToString('s'); finishedAt = $null
        logs = @([pscustomobject]@{ t = (Get-Date).ToString('HH:mm:ss'); level = 'info'; text = "任务已创建：$Title" })
        result = $null
    }
    [IO.File]::WriteAllText($statePath, (ConvertTo-JsonSafe $init), $script:Utf8)

    $worker = Join-Path $PSScriptRoot 'Worker.ps1'
    $argList = @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$worker`"",
        '-Id', $id, '-Kind', $Kind, '-Payload', $b64, '-Root', "`"$script:Root`""
    )
    Start-Process -FilePath 'powershell.exe' -ArgumentList $argList -WindowStyle Hidden | Out-Null
    Write-SrvLog "启动任务 $id ($Kind) $Title"
    return [pscustomobject]@{ id = $id; kind = $Kind; title = $Title }
}

function Get-TaskState([string]$id) {
    if ($id -notmatch '^[a-f0-9]{8,32}$') { throw '任务编号不合法' }
    $p = Join-Path $script:TaskDir "$id.json"
    if (-not (Test-Path $p)) { throw '任务不存在或已过期' }
    $txt = [IO.File]::ReadAllText($p, $script:Utf8)
    return ($txt | ConvertFrom-Json)
}

# ── 数据文件 ─────────────────────────────────────────
function Read-DataJson([string]$name, $default) {
    $p = Join-Path $script:DataDir $name
    if (-not (Test-Path $p)) { return $default }
    try { return ([IO.File]::ReadAllText($p, $script:Utf8) | ConvertFrom-Json) } catch { return $default }
}

function Write-DataJson([string]$name, $obj) {
    $p = Join-Path $script:DataDir $name
    [IO.File]::WriteAllText($p, (ConvertTo-JsonSafe $obj), $script:Utf8)
}

# ── 系统小工具 ───────────────────────────────────────
function Test-Admin {
    try {
        $id = [Security.Principal.WindowsIdentity]::GetCurrent()
        $pr = New-Object Security.Principal.WindowsPrincipal($id)
        return $pr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch { return $false }
}

function Invoke-Native([string]$file, [string]$arguments, [int]$timeoutMs = 60000) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $file
    $psi.Arguments = $arguments
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $enc = [Text.Encoding]::GetEncoding(936)
    $psi.StandardOutputEncoding = $enc
    $psi.StandardErrorEncoding = $enc
    $p = [System.Diagnostics.Process]::Start($psi)
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit($timeoutMs)) {
        try { $p.Kill() } catch { }
        return [pscustomobject]@{ code = -1; out = '命令超时'; err = '' }
    }
    $p.WaitForExit()
    return [pscustomobject]@{ code = $p.ExitCode; out = $outTask.Result; err = $errTask.Result }
}

function Get-LocalIPv4 {
    # 用 .NET 网卡信息取本机 IPv4：比 Get-NetIPAddress（CIM）快一两个数量级
    try {
        $best = ''
        foreach ($ni in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            if ($ni.OperationalStatus -ne [Net.NetworkInformation.OperationalStatus]::Up) { continue }
            if ($ni.NetworkInterfaceType -eq [Net.NetworkInformation.NetworkInterfaceType]::Loopback) { continue }
            foreach ($ua in $ni.GetIPProperties().UnicastAddresses) {
                if ($ua.Address.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork) { continue }
                $s = $ua.Address.ToString()
                if ($s -eq '127.0.0.1' -or $s -like '169.254.*') { continue }
                if (-not $best) { $best = $s }
            }
        }
        if ($best) { return $best }
    } catch { }
    return '127.0.0.1'
}

function ConvertTo-PlainText([string]$s) {
    if ($null -eq $s) { return '' }
    return ($s -replace "`0", '').Trim()
}
