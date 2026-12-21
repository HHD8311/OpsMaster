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
$script:Version = '6.3'

foreach ($d in @($script:DataDir, $script:LogDir, $script:TaskDir)) {
    if (-not (Test-Path $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
}

. (Join-Path $PSScriptRoot 'Common.ps1')
foreach ($api in @('Api.Common.ps1', 'Api.Share.ps1', 'Api.Scan.ps1', 'Api.Printer.ps1', 'Api.Usb.ps1',
        'Api.Net.ps1', 'Api.Log.ps1', 'Api.Repair.ps1', 'Api.Driver.ps1', 'Api.Registry.ps1')) {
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
        Write-Response (New-Object byte[] 0) 'image/x-icon' 204
        return
    }

    $isApi = $ctx.Path.StartsWith('/api/')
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
Write-SrvLog "服务启动 · $prefix · PID $PID · 管理员=$(Test-Admin)"
Write-Host ""
Write-Host "  运维总管 OpsMaster 网页版服务已启动" -ForegroundColor Green
Write-Host "  地址：$prefix" -ForegroundColor Cyan
Write-Host "  关闭本窗口即停止服务" -ForegroundColor DarkGray
Write-Host ""

while ($true) {
    try {
        $context = $listener.GetContext()
        try { Handle-Request $context } catch {
            Write-SrvLog ("请求处理异常：" + $_.Exception.Message) 'ERROR'
            try { $context.Response.StatusCode = 500; $context.Response.Close() } catch { }
        }
    } catch {
        Write-SrvLog ("监听异常：" + $_.Exception.Message) 'ERROR'
        Start-Sleep -Milliseconds 200
    }
}
