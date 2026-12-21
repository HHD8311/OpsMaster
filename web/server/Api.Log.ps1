# ═══════════════════════════════════════════════════════════
#  日志哨兵 LogSentry · 接口
#  采集系统+应用日志 / 解析 evtx / 导出 / 独立报告
# ═══════════════════════════════════════════════════════════

$script:LogLatestFile = 'log_latest.json'
$script:LogReportFile = 'logsentry_report.html'

Register-Route 'GET' '/api/log/latest' {
    param($ctx)
    $d = Read-DataJson $script:LogLatestFile $null
    if ($null -eq $d) {
        return OkJson ([pscustomobject]@{ exists = $false; items = @(); counts = $null; health = $null })
    }
    $d | Add-Member -NotePropertyName exists -NotePropertyValue $true -Force
    return OkJson $d
}

Register-Route 'POST' '/api/log/collect' {
    param($ctx)
    $days = [int](B $ctx 'days' 7)
    if ($days -lt 1) { $days = 1 }
    if ($days -gt 30) { $days = 30 }
    $max = [int](B $ctx 'max' 2000)
    if ($max -lt 100) { $max = 100 }
    if ($max -gt 5000) { $max = 5000 }
    $task = Start-BackgroundTask 'logcollect' "采集最近 $days 天系统与应用日志" ([pscustomobject]@{ days = $days; max = $max })
    return OkJson $task
}

Register-Route 'POST' '/api/log/evtx' {
    param($ctx)
    $path = ([string](B $ctx 'path' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($path)) { throw '请填写 .evtx 文件路径' }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "文件不存在：$path" }
    if ([IO.Path]::GetExtension($path).ToLower() -ne '.evtx') { throw '只支持 .evtx 文件' }
    $task = Start-BackgroundTask 'evtxparse' "解析 EVTX：$(Split-Path $path -Leaf)" ([pscustomobject]@{ path = $path })
    return OkJson $task
}

Register-Route 'POST' '/api/log/export' {
    param($ctx)
    $items = @(B $ctx 'items' @())
    if ($items.Count -eq 0) { throw '没有可导出的记录' }
    $sb = New-Object Text.StringBuilder
    [void]$sb.AppendLine('时间,级别,日志,来源,事件ID,消息')
    foreach ($i in $items) {
        $msg = ([string]$i.msg) -replace '"', '""'
        $line = '"' + [string]$i.t + '","' + [string]$i.level + '","' + [string]$i.log + '","' + [string]$i.provider + '","' + [string]$i.id + '","' + $msg + '"'
        [void]$sb.AppendLine($line)
    }
    $name = "事件导出_$env:COMPUTERNAME_$(Get-Date -Format 'yyyyMMdd_HHmmss').csv"
    $p = Join-Path $script:DataDir $name
    [IO.File]::WriteAllText($p, $sb.ToString(), (New-Object Text.UTF8Encoding($true)))
    return OkJson ([pscustomobject]@{ file = $p; name = $name; count = $items.Count })
}

Register-Route 'POST' '/api/log/report' {
    param($ctx)
    $d = Read-DataJson $script:LogLatestFile $null
    if ($null -eq $d) { throw '还没有采集结果，请先采集日志' }
    $html = Build-LogReport $d
    $p = Join-Path $script:DataDir $script:LogReportFile
    [IO.File]::WriteAllText($p, $html, (New-Object Text.UTF8Encoding($false)))
    return OkJson ([pscustomobject]@{ url = "/report/log"; file = $p })
}

Register-Route 'GET' '/report/log' {
    param($ctx)
    $p = Join-Path $script:DataDir $script:LogReportFile
    if (-not (Test-Path $p)) { throw '报告尚未生成' }
    return @{ '__file' = $p; '__mime' = 'text/html; charset=utf-8' }
}

function Build-LogReport($d) {
    $rows = New-Object Text.StringBuilder
    $i = 0
    foreach ($it in @($d.items)) {
        $i++
        if ($i -gt 300) { break }
        $cls = switch ([string]$it.level) { 'critical' { 'lv-c' } 'error' { 'lv-e' } 'warn' { 'lv-w' } default { 'lv-i' } }
        $msg = [Security.SecurityElement]::Escape(([string]$it.msg))
        if ($msg.Length -gt 400) { $msg = $msg.Substring(0, 400) + '…' }
        [void]$rows.AppendLine("<tr><td>$([Security.SecurityElement]::Escape([string]$it.t))</td><td class=""$cls"">$([Security.SecurityElement]::Escape([string]$it.levelText))</td><td>$([Security.SecurityElement]::Escape([string]$it.provider))</td><td>$([Security.SecurityElement]::Escape([string]$it.id))</td><td class=""msg"">$msg</td></tr>")
    }
    $provRows = New-Object Text.StringBuilder
    foreach ($p in @($d.byProvider)) {
        [void]$provRows.AppendLine("<tr><td>$([Security.SecurityElement]::Escape([string]$p.provider))</td><td>$($p.count)</td></tr>")
    }
    $score = $d.health.score
    $grade = $d.health.grade
    return @"
<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8"><title>日志哨兵报告 · $([Security.SecurityElement]::Escape([string]$d.computer))</title>
<style>
body{margin:0;background:#101A18;color:#DCEBE6;font:14px/1.6 "Microsoft YaHei UI",sans-serif}
.wrap{max-width:1180px;margin:0 auto;padding:28px}
h1{font-size:20px;margin:0 0 6px}
.sub{color:#7FA79B;font-size:12px;margin-bottom:22px}
.cards{display:grid;grid-template-columns:repeat(5,1fr);gap:12px;margin-bottom:22px}
.card{background:#172623;border:1px solid #24443D;border-radius:10px;padding:14px}
.card .k{font-size:12px;color:#7FA79B}
.card .v{font-size:24px;font-weight:700;margin-top:6px;color:#7CF0D3}
h2{font-size:15px;margin:26px 0 10px;color:#9FE8D6}
table{width:100%;border-collapse:collapse;font-size:12.5px}
th,td{border-bottom:1px solid #223832;padding:7px 9px;text-align:left;vertical-align:top}
th{color:#8FB9AD;font-weight:600;background:#152321}
td.msg{color:#BFD8D1}
.lv-c{color:#FF7B72}.lv-e{color:#FFA198}.lv-w{color:#F2CC60}.lv-i{color:#7FB0A2}
table.tight{max-width:520px}
</style></head><body><div class="wrap">
<h1>日志哨兵 · 系统日志诊断报告</h1>
<div class="sub">$([Security.SecurityElement]::Escape([string]$d.computer)) · 采集时间 $([Security.SecurityElement]::Escape([string]$d.generatedAt)) · 窗口 $($d.windowDays) 天 · 数据源 $([Security.SecurityElement]::Escape([string]$d.source))</div>
<div class="cards">
<div class="card"><div class="k">事件总数</div><div class="v">$($d.counts.total)</div></div>
<div class="card"><div class="k">严重</div><div class="v">$($d.counts.critical)</div></div>
<div class="card"><div class="k">错误</div><div class="v">$($d.counts.error)</div></div>
<div class="card"><div class="k">警告</div><div class="v">$($d.counts.warn)</div></div>
<div class="card"><div class="k">健康评分</div><div class="v">$score</div></div>
</div>
<h2>健康评级：$grade</h2>
<h2>来源分布（前 20）</h2>
<table class="tight"><tr><th>来源</th><th>条数</th></tr>$($provRows.ToString())</table>
<h2>事件明细（前 300 条）</h2>
<table><tr><th>时间</th><th>级别</th><th>来源</th><th>ID</th><th>消息</th></tr>$($rows.ToString())</table>
<div class="sub" style="margin-top:24px">由 运维总管 OpsMaster · 日志哨兵 生成</div>
</div></body></html>
"@
}
