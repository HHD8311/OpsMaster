# ═══════════════════════════════════════════════════════════
#  运维工具 · 操作审计 / 任务中心 / 一键体检 / 配置包
#  （配套首页「运维工具」四块入口，与 exe 端保持一致）
# ═══════════════════════════════════════════════════════════

$script:AuditFile = Join-Path $script:ProjectDir 'logs\操作审计.log'
$script:AuditUtf8 = New-Object System.Text.UTF8Encoding($true)
$script:ProjDataDir = Join-Path $script:ProjectDir 'data'

# 写一条审计（所有高风险操作都调用它）
function Write-Audit([string]$cat, [string]$action, [string]$target, [bool]$ok, [string]$detail) {
    try {
        $dir = Split-Path -Parent $script:AuditFile
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        $cat = [string]$cat -replace "[\t\r\n]", ' '
        $action = [string]$action -replace "[\t\r\n]", ' '
        $target = [string]$target -replace "[\t\r\n]", ' '
        $detail = [string]$detail -replace "[\t\r\n]", ' '
        $res = $(if ($ok) { '成功' } else { '失败' })
        $line = ((Get-Date).ToString('yyyy-MM-dd HH:mm:ss')) + "`t" + $cat + "`t" + $action + "`t" + $target + "`t" + $res + "`t" + $detail
        [IO.File]::AppendAllText($script:AuditFile, $line + "`r`n", $script:AuditUtf8)
    } catch { }
}

function Format-OpsSize([double]$bytes) {
    if ($bytes -lt 1024) { return ([string][math]::Round($bytes)) + ' B' }
    if ($bytes -lt 1048576) { return ([math]::Round($bytes / 1024, 1)).ToString() + ' KB' }
    if ($bytes -lt 1073741824) { return ([math]::Round($bytes / 1048576, 1)).ToString() + ' MB' }
    return ([math]::Round($bytes / 1073741824, 2)).ToString() + ' GB'
}

function Read-AuditItems {    $items = @()
    if (-not (Test-Path $script:AuditFile)) { return $items }
    $lines = @([IO.File]::ReadAllLines($script:AuditFile, $script:AuditUtf8))
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        $p = $lines[$i] -split "`t"
        if ($p.Count -lt 6) { continue }
        $items += [pscustomobject]@{ time = $p[0]; cat = $p[1]; action = $p[2]; target = $p[3]; result = $p[4]; detail = $p[5] }
        if ($items.Count -ge 2000) { break }
    }
    return $items
}

Register-Route 'GET' '/api/audit/list' {
    param($ctx)
    $cat = [string](Q $ctx 'cat' '')
    $q = ([string](Q $ctx 'q' '')).Trim()
    $all = @(Read-AuditItems)
    $items = @()
    foreach ($r in $all) {
        if ($cat -and $r.cat -ne $cat) { continue }
        if ($q) {
            $blob = ($r.cat + ' ' + $r.action + ' ' + $r.target + ' ' + $r.detail + ' ' + $r.result)
            if ($blob.IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
        }
        $items += $r
    }
    $cats = @()
    foreach ($r in $all) { if ($cats -notcontains $r.cat) { $cats += $r.cat } }
    return OkJson ([pscustomobject]@{ items = @($items); total = @($items).Count; cats = @($cats); file = $script:AuditFile })
}

Register-Route 'POST' '/api/audit/clear' {
    param($ctx)
    if (Test-Path $script:AuditFile) { Remove-Item -LiteralPath $script:AuditFile -Force }
    Write-SrvLog '清空操作审计记录'
    return OkJson ([pscustomobject]@{ cleared = $true })
}

Register-Route 'GET' '/api/audit/export' {
    param($ctx)
    $dir = Join-Path (Join-Path $script:ProjectDir 'logs') '导出'
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $file = Join-Path $dir ('操作审计_' + (Get-Date).ToString('yyyyMMdd_HHmmss') + '.csv')
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('时间,大类,操作,对象,结果,详情')
    $all = @(Read-AuditItems)
    for ($i = $all.Count - 1; $i -ge 0; $i--) {
        $r = $all[$i]
        $cells = @($r.time, $r.cat, $r.action, $r.target, $r.result, $r.detail) | ForEach-Object { '"' + ([string]$_ -replace '"', '""') + '"' }
        [void]$sb.AppendLine(($cells -join ','))
    }
    [IO.File]::WriteAllText($file, $sb.ToString(), $script:AuditUtf8)
    return @{ '__file' = $file; '__mime' = 'text/csv; charset=utf-8' }
}

# ── 任务中心：读取 tasks 目录里的任务状态 ──
Register-Route 'GET' '/api/task/list' {
    param($ctx)
    $items = @()
    foreach ($f in (Get-ChildItem -LiteralPath $script:TaskDir -Filter '*.json' -ErrorAction SilentlyContinue)) {
        try {
            $j = ([IO.File]::ReadAllText($f.FullName, $script:Utf8) | ConvertFrom-Json)
            $items += [pscustomobject]@{
                id = $j.id; kind = $j.kind; title = $j.title; state = $j.state
                progress = $j.progress; stage = $j.stage
                startedAt = $j.startedAt; finishedAt = $j.finishedAt
            }
        } catch { }
    }
    $sorted = @($items | Sort-Object { [string]$_.startedAt } -Descending)
    return OkJson ([pscustomobject]@{ items = $sorted; running = @($sorted | Where-Object { $_.state -in @('queued', 'running') }).Count })
}

Register-Route 'POST' '/api/task/clear' {
    param($ctx)
    $n = 0
    foreach ($f in (Get-ChildItem -LiteralPath $script:TaskDir -Filter '*.json' -ErrorAction SilentlyContinue)) {
        try {
            $j = ([IO.File]::ReadAllText($f.FullName, $script:Utf8) | ConvertFrom-Json)
            if ($j.state -in @('queued', 'running')) { continue }
            Remove-Item -LiteralPath $f.FullName -Force
            $n++
        } catch { }
    }
    return OkJson ([pscustomobject]@{ cleared = $n })
}

# ── 一键体检 ──
Register-Route 'POST' '/api/checkup/run' {
    param($ctx)
    $items = @()
    function Add-Item([string]$gruop, [string]$name, [string]$value, [int]$level, [string]$tip) {
        return [pscustomobject]@{ group = $gruop; name = $name; value = $value; level = $level; tip = $tip }
    }

    $admin = Test-Admin
    $items += Add-Item '运行环境' '管理员权限' $(if ($admin) { '已提权' } else { '普通权限' }) $(if ($admin) { 0 } else { 1 }) `
        $(if ($admin) { '删除共享、卸载驱动等操作可正常执行。' } else { '部分操作会失败，建议以管理员身份启动服务。' })

    $srv = ''
    try { $srv = (Get-Service -Name 'LanmanServer' -ErrorAction Stop).Status.ToString() } catch { $srv = '未知' }
    $items += Add-Item '共享' 'Server 共享服务' $srv $(if ($srv -eq 'Running') { 0 } else { 2 }) `
        $(if ($srv -eq 'Running') { '共享功能可用。' } else { '共享服务未运行，局域网无法访问本机共享。' })

    $shareText = ''
    $shareLevel = 0
    try {
        $shares = @(Get-SmbShare -ErrorAction Stop | Where-Object { -not $_.Special })
        $inUse = @($shares | Where-Object { $_.CurrentUsers -gt 0 }).Count
        $shareText = $shares.Count.ToString() + ' 个（正在使用 ' + $inUse + ' 个）'
    } catch {
        $shareText = '读取失败：' + $_.Exception.Message
        $shareLevel = 2
    }
    $items += Add-Item '共享' '共享文件夹' $shareText $shareLevel $(if ($shareLevel -eq 0) { '共享列表可正常枚举。' } else { '无法枚举共享，检查权限或共享服务。' })

    $spool = ''
    try { $spool = (Get-Service -Name 'Spooler' -ErrorAction Stop).Status.ToString() } catch { $spool = '未知' }
    $items += Add-Item '打印' '打印后台服务' $spool $(if ($spool -eq 'Running') { 0 } else { 2 }) `
        $(if ($spool -eq 'Running') { '打印功能可用。' } else { '打印服务未运行，打印与共享打印都会失败。' })

    $pn = 0
    try { $pn = @(Get-Printer -ErrorAction SilentlyContinue).Count } catch { }
    $items += Add-Item '打印' '已安装打印机' ($pn.ToString() + ' 台') $(if ($pn -gt 0) { 0 } else { 1 }) `
        $(if ($pn -gt 0) { '驱动与队列正常。' } else { '没有检测到打印机，可在「打印雷达」里添加。' })

    $wl = @(Read-DataJson 'usb_whitelist.json' @())
    $hist = @(Read-DataJson 'usb_history.json' @())
    $items += Add-Item 'USB' 'USB 白名单' ($wl.Count.ToString() + ' 条（历史 ' + $hist.Count + ' 条）') $(if ($wl.Count -gt 0) { 0 } else { 1 }) `
        $(if ($wl.Count -gt 0) { '插入未登记设备会产生告警。' } else { '白名单为空时不告警，建议把常用 U 盘加入白名单。' })

    $gw = $null
    try {
        $cfg = Get-NetIPConfiguration -ErrorAction SilentlyContinue | Where-Object { $_.IPv4DefaultGateway -ne $null } | Select-Object -First 1
        if ($cfg) { $gw = $cfg.IPv4DefaultGateway.NextHop }
    } catch { }
    if (-not $gw) {
        $items += Add-Item '网络' '默认网关连通性' '未找到默认网关' 2 '本机没有默认网关，检查网线 / 无线连接。'
    } else {
        $okPing = $false
        try { $okPing = Test-Connection -ComputerName $gw -Count 2 -Quiet -ErrorAction SilentlyContinue } catch { }
        $items += Add-Item '网络' '默认网关连通性' ($gw + $(if ($okPing) { ' 可达' } else { ' 不通' })) $(if ($okPing) { 0 } else { 2 }) `
            $(if ($okPing) { '内网出口正常。' } else { '网关不通，可能是网线、IP 配置或交换机问题。' })
    }

    $latest = Join-Path $script:DataDir 'log_latest.json'
    $hasLog = Test-Path $latest
    $errCnt = 0
    if ($hasLog) {
        try {
            $txt = [IO.File]::ReadAllText($latest, $script:Utf8)
            $errCnt = ([regex]::Matches($txt, '"严重"|"错误"')).Count
        } catch { }
    }
    $items += Add-Item '日志' '日志哨兵采集数据' $(if ($hasLog) { '已采集 · 严重/错误约 ' + $errCnt + ' 条' } else { '尚未采集' }) `
        $(if (-not $hasLog) { 1 } elseif ($errCnt -gt 40) { 2 } elseif ($errCnt -gt 8) { 1 } else { 0 }) `
        $(if (-not $hasLog) { '还没有采集系统日志，可到「日志哨兵」点「采集并分析」。' } else { '可按问题分组排查高发事件。' })

    $pkgs = @(Get-ChildItem -LiteralPath $script:ProjectDir -Directory -Filter '驱动备份_*' -ErrorAction SilentlyContinue)
    $items += Add-Item '驱动' '驱动备份包' ($pkgs.Count.ToString() + ' 个') $(if ($pkgs.Count -gt 0) { 0 } else { 1 }) `
        $(if ($pkgs.Count -gt 0) { '已留有驱动备份，可用于重装后恢复。' } else { '还没有驱动备份，建议在「驱动备份」里导出一次。' })

    try {
        foreach ($d in (Get-PSDrive -PSProvider FileSystem -ErrorAction SilentlyContinue)) {
            if ($d.Free -eq $null -or $d.Used -eq $null) { continue }
            $total = [double]$d.Free + [double]$d.Used
            if ($total -le 0) { continue }
            $pct = [math]::Round([double]$d.Free * 100 / $total)
            $items += Add-Item '磁盘' ($d.Name + ': 剩余空间') ((Format-OpsSize ([double]$d.Free)) + '（' + $pct + '%）') `
                $(if ($pct -lt 8) { 2 } elseif ($pct -lt 18) { 1 } else { 0 }) `
                $(if ($pct -lt 8) { '剩余空间过小，更新与驱动安装可能失败。' } elseif ($pct -lt 18) { '空间偏紧，建议清理临时文件与旧备份。' } else { '空间充足。' })
        }
    } catch { }

    $score = 100
    foreach ($it in $items) { if ($it.level -eq 2) { $score -= 12 } elseif ($it.level -eq 1) { $score -= 5 } }
    if ($score -lt 0) { $score = 0 }

    $hostName = $env:COMPUTERNAME
    $userName = $env:USERNAME

    $tone = $(if ($score -ge 85) { '#169670' } elseif ($score -ge 65) { '#C68320' } else { '#D34B4B' })
    $bad = @($items | Where-Object { $_.level -eq 2 }).Count
    $warn = @($items | Where-Object { $_.level -eq 1 }).Count
    $good = @($items | Where-Object { $_.level -eq 0 }).Count

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><title>运维总管 · 一键体检报告</title><style>')
    [void]$sb.Append('body{margin:0;background:#F5F6F8;color:#181A20;font:14px/1.7 "Microsoft YaHei",sans-serif}')
    [void]$sb.Append('.wrap{max-width:980px;margin:0 auto;padding:28px 22px 50px}.hero{background:#fff;border:1px solid #E5E7EC;border-radius:14px;padding:22px 24px;display:flex;align-items:center;gap:24px}')
    [void]$sb.Append('.score{font-size:46px;font-weight:700;color:' + $tone + ';line-height:1}.meta{color:#80848E;font-size:12.5px}')
    [void]$sb.Append('.kpis{display:flex;gap:12px;margin:16px 0 4px}.kpi{flex:1;background:#fff;border:1px solid #E5E7EC;border-radius:12px;padding:14px 16px}.kpi b{display:block;font-size:22px;margin-top:2px}')
    [void]$sb.Append('h2{font-size:15px;margin:26px 0 10px}.card{background:#fff;border:1px solid #E5E7EC;border-radius:12px;overflow:hidden}')
    [void]$sb.Append('table{width:100%;border-collapse:collapse}th,td{text-align:left;padding:10px 14px;border-bottom:1px solid #F0F1F4;font-size:13px;vertical-align:top}')
    [void]$sb.Append('th{background:#F7F8FA;color:#80848E;font-weight:600}.dot{display:inline-block;width:8px;height:8px;border-radius:50%;margin-right:7px}.g{background:#169670}.y{background:#C68320}.r{background:#D34B4B}')
    [void]$sb.Append('.tip{color:#80848E}.foot{margin-top:22px;color:#9AA0AA;font-size:12px;text-align:center}@media print{body{background:#fff}.card,.hero,.kpi{break-inside:avoid}}')
    [void]$sb.Append('</style></head><body><div class="wrap">')
    [void]$sb.Append('<div class="hero"><div><div class="score">' + $score + '<span style="font-size:14px;color:#80848E;font-weight:400"> / 100</span></div><div class="meta">健康评分</div></div><div style="flex:1">')
    [void]$sb.Append('<div style="font-size:19px;font-weight:700">运维总管 · 一键体检报告</div>')
    [void]$sb.Append('<div class="meta">' + [System.Net.WebUtility]::HtmlEncode($hostName) + ' · ' + [System.Net.WebUtility]::HtmlEncode($userName) + ' · ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' · OpsMaster v' + $script:Version + '</div></div></div>')
    [void]$sb.Append('<div class="kpis"><div class="kpi"><span class="meta">正常</span><b style="color:#169670">' + $good + '</b></div>')
    [void]$sb.Append('<div class="kpi"><span class="meta">注意</span><b style="color:#C68320">' + $warn + '</b></div>')
    [void]$sb.Append('<div class="kpi"><span class="meta">异常</span><b style="color:#D34B4B">' + $bad + '</b></div>')
    [void]$sb.Append('<div class="kpi"><span class="meta">检查项</span><b>' + $items.Count + '</b></div></div>')

    $lastGroup = $null
    foreach ($it in $items) {
        if ($it.group -ne $lastGroup) {
            if ($lastGroup -ne $null) { [void]$sb.Append('</tbody></table></div>') }
            [void]$sb.Append('<h2>' + [System.Net.WebUtility]::HtmlEncode($it.group) + '</h2><div class="card"><table><thead><tr><th style="width:32%">检查项</th><th style="width:24%">结果</th><th>说明与建议</th></tr></thead><tbody>')
            $lastGroup = $it.group
        }
        $cls = $(if ($it.level -eq 2) { 'r' } elseif ($it.level -eq 1) { 'y' } else { 'g' })
        [void]$sb.Append('<tr><td><span class="dot ' + $cls + '"></span>' + [System.Net.WebUtility]::HtmlEncode($it.name) + '</td><td>' + [System.Net.WebUtility]::HtmlEncode($it.value) + '</td><td class="tip">' + [System.Net.WebUtility]::HtmlEncode($it.tip) + '</td></tr>')
    }
    if ($lastGroup -ne $null) { [void]$sb.Append('</tbody></table></div>') }
    [void]$sb.Append('<div class="foot">本报告由 运维总管 OpsMaster 网页版生成</div></div></body></html>')

    $file = Join-Path $script:DataDir ('体检报告_' + (Get-Date).ToString('yyyyMMdd_HHmmss') + '.html')
    [IO.File]::WriteAllText($file, $sb.ToString(), $script:Utf8)
    Write-Audit '体检' '一键体检' $hostName $true ('得分 ' + $score + ' 分')
    return OkJson ([pscustomobject]@{ score = $score; total = $items.Count; bad = $bad; warn = $warn; good = $good; file = (Split-Path $file -Leaf) })
}

Register-Route 'GET' '/api/checkup/report' {
    param($ctx)
    $name = [string](Q $ctx 'name' '')
    if ($name -notmatch '^体检报告_\d{8}_\d{6}\.html$') { throw '文件名不合法' }
    $p = Join-Path $script:DataDir $name
    if (-not (Test-Path $p)) { throw '报告不存在' }
    return @{ '__file' = $p; '__mime' = 'text/html; charset=utf-8' }
}

# ── 配置包 ──
$script:ConfigEntries = @(
    'data\收藏模块.txt',
    'data\ipbook.tsv',
    'data\whitelist.txt',
    'data\port-bindings.txt',
    'data\history.csv',
    'data\web\disabled_shares.json',
    'data\web\usb_whitelist.json',
    'data\web\usb_history.json'
)

Register-Route 'GET' '/api/config/info' {
    param($ctx)
    $items = @()
    foreach ($rel in $script:ConfigEntries) {
        $full = Join-Path $script:ProjectDir $rel
        $exists = Test-Path $full
        $size = 0
        if ($exists) { try { $size = (Get-Item $full).Length } catch { } }
        $items += [pscustomobject]@{ name = $rel; exists = $exists; size = $size }
    }
    return OkJson ([pscustomobject]@{ items = @($items); root = $script:ProjectDir })
}

Register-Route 'GET' '/api/config/export' {
    param($ctx)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $dir = Join-Path $script:DataDir 'exports'
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $file = Join-Path $dir ('OpsMaster配置_' + $env:COMPUTERNAME + '_' + (Get-Date).ToString('yyyyMMdd_HHmmss') + '.opsconfig')
    $zip = [IO.Compression.ZipFile]::Open($file, 'Create')
    $n = 0
    try {
        foreach ($rel in $script:ConfigEntries) {
            $full = Join-Path $script:ProjectDir $rel
            if (-not (Test-Path $full)) { continue }
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $full, ($rel -replace '\\', '/'))
            $n++
        }
        $info = '运维总管 OpsMaster 配置包' + "`r`n" + '时间：' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + "`r`n" + '机器：' + $env:COMPUTERNAME + "`r`n" + '文件：' + $n
        $e = $zip.CreateEntry('opsconfig.txt')
        $w = New-Object IO.StreamWriter($e.Open(), (New-Object System.Text.UTF8Encoding($true)))
        $w.Write($info)
        $w.Dispose()
    } finally { $zip.Dispose() }
    Write-Audit '配置' '导出配置包' (Split-Path $file -Leaf) $true ('文件 ' + $n + ' 个')
    return @{ '__file' = $file; '__mime' = 'application/octet-stream' }
}

Register-Route 'POST' '/api/config/import' {
    param($ctx)
    $path = ([string](B $ctx 'path' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($path)) { throw '请填写配置包路径' }
    if (-not (Test-Path $path -PathType Leaf)) { throw "文件不存在：$path" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stamp = (Get-Date).ToString('yyyyMMdd_HHmmss')
    $bak = Join-Path $script:ProjectDir ('logs\配置备份\' + $stamp)
    if (-not (Test-Path $bak)) { New-Item -ItemType Directory -Force -Path $bak | Out-Null }
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    $n = 0
    try {
        foreach ($e in $zip.Entries) {
            if ($e.FullName.EndsWith('/')) { continue }
            $rel = $e.FullName -replace '/', '\'
            if ($rel -eq 'opsconfig.txt') { continue }
            if (-not $rel.StartsWith('data\', [StringComparison]::OrdinalIgnoreCase)) { continue }
            if ($rel.Contains('..')) { continue }
            $dst = Join-Path $script:ProjectDir $rel
            $dstDir = Split-Path $dst -Parent
            if (-not (Test-Path $dstDir)) { New-Item -ItemType Directory -Force -Path $dstDir | Out-Null }
            if (Test-Path $dst) { try { Copy-Item $dst (Join-Path $bak (Split-Path $dst -Leaf)) -Force } catch { } }
            $in = $e.Open()
            $fs = [IO.File]::Create($dst)
            try { $in.CopyTo($fs) } finally { $fs.Dispose(); $in.Dispose() }
            $n++
        }
    } finally { $zip.Dispose() }
    Write-Audit '配置' '导入配置包' (Split-Path $path -Leaf) $true ('文件 ' + $n + ' 个')
    return OkJson ([pscustomobject]@{ imported = $n; backup = $bak })
}
