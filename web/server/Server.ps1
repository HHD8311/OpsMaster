# ═══════════════════════════════════════════════════════════
#  运维总管 OpsMaster · 网页版本地服务
#  说明：HttpListener 提供静态页面 + JSON API
#        默认仅监听 127.0.0.1，端口 17866，需管理员权限
# ═══════════════════════════════════════════════════════════
param(
    [int]$Port = 17866
)

$ErrorActionPreference = 'Stop'
$script:ServerDir = $PSScriptRoot
$script:Root = Split-Path -Parent $PSScriptRoot
$script:ProjectDir = Split-Path -Parent $script:Root
$script:DataDir = Join-Path $script:ProjectDir 'data\web'
$script:LogDir = Join-Path $script:ProjectDir 'logs\web'
$script:TaskDir = Join-Path $script:DataDir 'tasks'
$script:Utf8 = New-Object System.Text.UTF8Encoding($false)
$script:ServerLogPath = Join-Path $script:LogDir 'server.log'
$script:PidPath = Join-Path $script:LogDir 'server.pid'
$script:StartedAt = Get-Date
$script:Version = '11.0'

# 提速：放宽每主机连接数，联网检索/更新检查等请求可复用连接（默认 2 会排队）
try {
    [Net.ServicePointManager]::DefaultConnectionLimit = 16
    [Net.ServicePointManager]::Expect100Continue = $false
} catch { }

foreach ($d in @($script:DataDir, $script:LogDir, $script:TaskDir)) {
    if (-not (Test-Path $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
}

# ── 本机会话令牌 ─────────────────────────────────────
# 每次启动生成随机 32 位 key，写入 logs\web\session.key
# /api/* 必须带 key，静态资源放行，用于挡住跨站/外部调用
$script:SessionKeyPath = Join-Path $script:LogDir 'session.key'
$script:SessionKey = ([guid]::NewGuid().ToString('N'))
try { [IO.File]::WriteAllText($script:SessionKeyPath, $script:SessionKey + "`r`n", $script:Utf8) } catch { }

. (Join-Path $PSScriptRoot 'Common.ps1')
foreach ($api in @('Api.Common.ps1', 'Api.Share.ps1', 'Api.Scan.ps1', 'Api.Printer.ps1', 'Api.Usb.ps1',
        'Api.Net.ps1', 'Api.Log.ps1', 'Api.Repair.ps1', 'Api.Driver.ps1', 'Api.Registry.ps1',
        'Api.Folder.ps1', 'Api.Tools.ps1', 'Api.Extra.ps1', 'Api.Runtime.ps1', 'Api.Reinstall.ps1',
        'Api.Service.ps1', 'Api.DiskClean.ps1', 'Api.Power.ps1', 'Api.Assistant.ps1', 'Api.Update.ps1')) {
    $p = Join-Path $PSScriptRoot $api
    if (Test-Path $p) { . $p }
}

# ── 静态文件 ─────────────────────────────────────────
$script:MimeMap = @{
    '.html' = 'text/html; charset=utf-8'
    '.htm'  = 'text/html; charset=utf-8'
    '.css'  = 'text/css; charset=utf-8'
    '.js'   = 'application/javascript; charset=utf-8'
    '.json' = 'application/json; charset=utf-8'
    '.svg'  = 'image/svg+xml'
    '.png'  = 'image/png'
    '.jpg'  = 'image/jpeg'
    '.jpeg' = 'image/jpeg'
    '.gif'  = 'image/gif'
    '.ico'  = 'image/x-icon'
    '.woff' = 'font/woff'
    '.woff2' = 'font/woff2'
    '.txt'  = 'text/plain; charset=utf-8'
    '.map'  = 'application/json; charset=utf-8'
}

function Write-Response([byte[]]$bytes, [string]$contentType, [int]$status = 200) {
    $resp = $script:ActiveResponse
    if ($null -eq $resp) { return }
    try {
        $resp.StatusCode = $status
        $resp.ContentType = $contentType
        $resp.Headers['Cache-Control'] = 'no-store'
        $resp.Headers['X-Content-Type-Options'] = 'nosniff'
        $resp.ContentLength64 = $bytes.Length
        if ($bytes.Length -gt 0) { $resp.OutputStream.Write($bytes, 0, $bytes.Length) }
        $resp.OutputStream.Flush()
    } catch {
        Write-SrvLog ("响应写入失败：" + $_.Exception.Message) 'WARN'
    } finally {
        try { $resp.Close() } catch { }
    }
}

function Write-JsonResponse($obj, [int]$status = 200) {
    $json = ConvertTo-JsonSafe $obj
    Write-Response ([Text.Encoding]::UTF8.GetBytes($json)) 'application/json; charset=utf-8' $status
}

function Write-HtmlResponse([string]$text) {
    Write-Response ([Text.Encoding]::UTF8.GetBytes($text)) 'text/html; charset=utf-8' 200
}

# ── 会话令牌校验 ─────────────────────────────────────
function Get-RequestKey($ctx) {
    $k = ''
    if ($ctx.Query -and $ctx.Query.ContainsKey('key')) { $k = [string]$ctx.Query['key'] }
    if ([string]::IsNullOrWhiteSpace($k) -and $ctx.Headers.ContainsKey('x-ops-key')) { $k = [string]$ctx.Headers['x-ops-key'] }
    if ([string]::IsNullOrWhiteSpace($k) -and $ctx.Headers.ContainsKey('cookie')) {
        foreach ($part in ([string]$ctx.Headers['cookie']).Split(';')) {
            $kv = $part.Trim().Split('=', 2)
            if ($kv.Count -eq 2 -and $kv[0] -eq 'ops_key') { $k = [Uri]::UnescapeDataString($kv[1]); break }
        }
    }
    return $k
}

function Test-SessionKey([string]$k) {
    if ([string]::IsNullOrWhiteSpace($k)) { return $false }
    return [string]::Equals($k.Trim(), $script:SessionKey, [StringComparison]::Ordinal)
}

function Write-Redirect([string]$location, [string]$cookie) {
    $resp = $script:ActiveResponse
    if ($null -eq $resp) { return }
    try {
        $resp.StatusCode = 302
        $resp.RedirectLocation = $location
        if (-not [string]::IsNullOrWhiteSpace($cookie)) { $resp.AppendHeader('Set-Cookie', $cookie) }
        $resp.Headers['Cache-Control'] = 'no-store'
        $resp.ContentLength64 = 0
        $resp.OutputStream.Flush()
    } catch {
        Write-SrvLog ("重定向失败：" + $_.Exception.Message) 'WARN'
    } finally {
        try { $resp.Close() } catch { }
    }
}

function Write-TokenPage {
    $key = $script:SessionKey
    $tpl = @'
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="color-scheme" content="light dark">
<title>运维总管 OpsMaster · 本机会话令牌</title>
<style>
  :root { --bg:#f5f6f8; --card:#fff; --line:#e5e7ec; --text:#181a20; --sub:#80848e;
          --primary:#e8a33d; --primary-l:#f3be69; --field-bg:#fffbf3; --field-line:#e7ba76; }
  @media (prefers-color-scheme: dark) {
    :root { --bg:#16181d; --card:#1e2128; --line:#2e323b; --text:#e8eaf0; --sub:#9aa0ac;
            --field-bg:#211f19; --field-line:#8a6a34; }
  }
  * { box-sizing:border-box; }
  body { margin:0; min-height:100vh; display:flex; align-items:center; justify-content:center;
         background:var(--bg); color:var(--text);
         font-family:"Microsoft YaHei UI","Microsoft YaHei","Segoe UI",sans-serif; font-size:13px; }
  .box { width:520px; max-width:calc(100vw - 40px); background:var(--card); border:1px solid var(--line);
         border-radius:14px; padding:26px 26px 22px; box-shadow:0 24px 60px rgba(0,0,0,.18); }
  .logo { width:30px; height:30px; border-radius:9px; background:linear-gradient(180deg,var(--primary-l),var(--primary));
          display:flex; flex-direction:column; justify-content:center; gap:2.6px; padding-left:8px; margin-bottom:14px; }
  .logo i { display:block; height:1.8px; border-radius:1px; background:rgba(255,255,255,.96); }
  .logo i:nth-child(1), .logo i:nth-child(3) { width:13px; }
  .logo i:nth-child(2) { width:10px; }
  h1 { font-size:16px; margin:0 0 8px; letter-spacing:.2px; }
  p { margin:0 0 10px; font-size:12.5px; line-height:1.8; color:var(--sub); }
  .key { font-family:Consolas,"Cascadia Mono",monospace; font-size:13px; letter-spacing:.5px;
         background:var(--field-bg); border:1.3px solid var(--field-line); border-radius:8px;
         padding:10px 12px; word-break:break-all; color:var(--text); user-select:all; margin:12px 0 16px; }
  .row { display:flex; gap:10px; align-items:center; flex-wrap:wrap; }
  .btn { display:inline-flex; align-items:center; height:32px; padding:0 16px; border-radius:8px;
         border:1px solid var(--line); background:var(--card); color:var(--text);
         font-size:12.5px; text-decoration:none; }
  .btn.primary { background:linear-gradient(180deg,var(--primary-l),var(--primary)); border-color:#d99c37;
                 color:#fff; font-weight:600; }
  .tip { margin-top:16px; font-size:11px; color:var(--sub); line-height:1.7; }
</style>
</head>
<body>
  <div class="box">
    <div class="logo"><i></i><i></i><i></i></div>
    <h1>已启用本机会话令牌</h1>
    <p>为挡住跨站与外部调用，运维总管网页版的接口需要本机会话令牌。请用桌面上的
       <b>「启动网页版.exe」</b> 打开，或点击下面的按钮带上当前令牌进入。</p>
    <div class="key" title="当前会话令牌">__KEY__</div>
    <div class="row">
      <a class="btn primary" href="/?key=__KEY__">带上令牌打开</a>
      <span class="tip" style="margin:0">令牌每次启动服务都会重新生成</span>
    </div>
    <div class="tip">令牌文件：运维总管\logs\web\session.key</div>
  </div>
</body>
</html>
'@
    $html = $tpl.Replace('__KEY__', $key)
    Write-HtmlResponse $html
}

function Serve-Static([string]$urlPath) {
    $rel = [Uri]::UnescapeDataString($urlPath.TrimStart('/'))
    if ([string]::IsNullOrEmpty($rel)) { $rel = 'index.html' }
    $rel = $rel.Replace('/', '\')
    $full = Join-Path $script:Root $rel
    try { $full = [IO.Path]::GetFullPath($full) } catch { Write-Response ([Text.Encoding]::UTF8.GetBytes('Bad path')) 'text/plain; charset=utf-8' 400; return }
    $rootFull = [IO.Path]::GetFullPath($script:Root).TrimEnd('\')
    if (-not $full.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) {
        Write-Response ([Text.Encoding]::UTF8.GetBytes('Forbidden')) 'text/plain; charset=utf-8' 403
        return
    }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        Write-Response ([Text.Encoding]::UTF8.GetBytes("404 Not Found: $urlPath")) 'text/plain; charset=utf-8' 404
        return
    }
    $ext = [IO.Path]::GetExtension($full).ToLower()
    $mime = 'application/octet-stream'
    if ($script:MimeMap.ContainsKey($ext)) { $mime = $script:MimeMap[$ext] }
    Write-Response ([IO.File]::ReadAllBytes($full)) $mime 200
}

# ── 请求处理 ─────────────────────────────────────────
function ConvertFrom-HttpListenerRequest($request) {
    $target = $request.RawUrl
    if ([string]::IsNullOrEmpty($target)) { $target = '/' }
    $bodyText = ''
    try {
        if ($request.HasEntityBody) {
            $ms = New-Object IO.MemoryStream
            $request.InputStream.CopyTo($ms)
            $bodyText = [Text.Encoding]::UTF8.GetString($ms.ToArray())
            $ms.Dispose()
        }
    } catch { }
    $headers = @{}
    foreach ($k in $request.Headers.AllKeys) { $headers[$k.ToLower()] = $request.Headers[$k] }
    return [pscustomobject]@{
        Method   = $request.HttpMethod.ToUpper()
        Target   = $target
        Headers  = $headers
        BodyText = $bodyText
    }
}

function Handle-Request($context) {
    $script:ActiveResponse = $context.Response
    $ctx = New-Context (ConvertFrom-HttpListenerRequest $context.Request)

    if ($ctx.Path -eq '/favicon.ico') {
        # Edge 应用窗口的标题栏图标取自这里：直接输出程序图标，避免显示成灰色地球
        $ico = Join-Path $script:Root 'assets\icons\app.ico'
        if (Test-Path -LiteralPath $ico) {
            Write-Response ([IO.File]::ReadAllBytes($ico)) 'image/x-icon' 200
        } else {
            Write-Response (New-Object byte[] 0) 'image/x-icon' 404
        }
        return
    }

    $isApi = $ctx.Path.StartsWith('/api/')
    $reqKey = Get-RequestKey $ctx

    # 页面入口：带有效令牌才放行，否则给出令牌提示页（静态资源不加校验）
    if ($ctx.Method -eq 'GET' -and ($ctx.Path -eq '/' -or $ctx.Path -eq '/index.html')) {
        if (Test-SessionKey $reqKey) {
            if ($ctx.Query.ContainsKey('key')) {
                # 地址栏带令牌访问：写 Cookie 后 302 去掉 query，令牌不留在地址栏/历史里
                Write-Redirect '/' ("ops_key=" + $reqKey.Trim() + "; Path=/; SameSite=Strict")
                return
            }
            Serve-Static '/index.html'
            return
        }
        Write-TokenPage
        return
    }

    # 接口一律要令牌
    if ($isApi -and -not (Test-SessionKey $reqKey)) {
        Write-JsonResponse (ErrJson '会话令牌无效，请通过「启动网页版.exe」打开' '缺少有效 key（query ?key= / 请求头 X-Ops-Key / Cookie ops_key）') 401
        return
    }

    $route = $(if ($isApi -or $ctx.Method -eq 'GET') { Find-Route $ctx.Method $ctx.Path } else { $null })

    if ($null -ne $route) {
        try {
            $result = & $route.Handler $ctx
            if ($result -is [System.Collections.IDictionary] -and $result.Contains('__file')) {
                $fp = [string]$result['__file']
                if (-not (Test-Path -LiteralPath $fp)) { throw "文件不存在：$fp" }
                $mime = 'application/octet-stream'
                if ($result.Contains('__mime')) { $mime = [string]$result['__mime'] }
                Write-Response ([IO.File]::ReadAllBytes($fp)) $mime 200
                return
            }
            if ($null -eq $result) { $result = OkJson $null }
            Write-JsonResponse $result 200
        } catch {
            $msg = $_.Exception.Message
            Write-SrvLog ("接口异常 $($ctx.Path)：$msg`r`n$($_.ScriptStackTrace)") 'ERROR'
            Write-JsonResponse (ErrJson $msg ($_.ScriptStackTrace)) 200
        }
        return
    }

    if ($isApi) {
        Write-JsonResponse (ErrJson '接口不存在' "$($ctx.Method) $($ctx.Path)") 404
        return
    }

    if ($ctx.Method -ne 'GET') {
        Write-JsonResponse (ErrJson '不支持的请求方法') 405
        return
    }
    Serve-Static $ctx.Path
}

# ── 启动 ─────────────────────────────────────────────
$listener = New-Object System.Net.HttpListener
$prefix = "http://127.0.0.1:$Port/"
[void]$listener.Prefixes.Add($prefix)
try {
    $listener.Start()
} catch {
    Write-Host "监听 $prefix 失败：$($_.Exception.Message)" -ForegroundColor Red
    Write-Host "请确认服务已提权运行，且端口未被占用。" -ForegroundColor DarkGray
    Write-SrvLog "监听失败：$($_.Exception.Message)" 'ERROR'
    exit 1
}

try { [IO.File]::WriteAllText($script:PidPath, $PID.ToString(), $script:Utf8) } catch { }
Write-SrvLog "服务启动 · $prefix · PID $PID · 管理员=$(Test-Admin) · 会话令牌=$($script:SessionKey)"
Write-Host ""
Write-Host "  运维总管 OpsMaster 网页版服务已启动" -ForegroundColor Green
Write-Host "  地址：$prefix" -ForegroundColor Cyan
Write-Host "  会话令牌：$($script:SessionKey)（已写入 logs\web\session.key）" -ForegroundColor DarkGray
Write-Host "  关闭本窗口即停止服务" -ForegroundColor DarkGray
Write-Host ""

while ($true) {
    try {
        $context = $listener.GetContext()
        $reqSw = [Diagnostics.Stopwatch]::StartNew()
        try { Handle-Request $context } catch {
            Write-SrvLog ("请求处理异常：" + $_.Exception.Message) 'ERROR'
            try { $context.Response.StatusCode = 500; $context.Response.Close() } catch { }
        }
        $reqSw.Stop()
        # 慢请求留痕：以后查“哪里慢”看 server.log 里的 SLOW 行
        if ($reqSw.ElapsedMilliseconds -ge 800) {
            try {
                Write-SrvLog ("SLOW " + $reqSw.ElapsedMilliseconds + "ms  " + $context.Request.HttpMethod + " " + $context.Request.Url.AbsolutePath) 'WARN'
            } catch { }
        }
    } catch {
        Write-SrvLog ("监听异常：" + $_.Exception.Message) 'ERROR'
        Start-Sleep -Milliseconds 200
    }
}
