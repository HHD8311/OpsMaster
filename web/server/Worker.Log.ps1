# ═══════════════════════════════════════════════════════════
#  日志哨兵：采集 / 解析 / 聚合 / 健康评分（Worker 侧）
# ═══════════════════════════════════════════════════════════

function Test-NoiseEvent([string]$provider, [int]$id) {
    if ($id -eq 10016 -and $provider -match 'DistributedCOM|DCOM') { return $true }
    if ($provider -match '^CAPI2$|Microsoft-Windows-CAPI2') { return $true }
    if ($id -eq 10016) { return $true }
    return $false
}

function Build-LogAnalysis($events, [int]$days, [string]$source) {
    $items = @()
    $critical = 0; $errorCount = 0; $warn = 0; $noise = 0
    $total = @($events).Count
    $n = 0
    foreach ($e in $events) {
        $n++
        if ($n % 300 -eq 0) { Set-Stage "整理事件 $n/$total" (30 + [int](50 * $n / [Math]::Max($total, 1))) }
        $lvlNum = 3
        try { $lvlNum = [int]$e.Level } catch { }
        $lvl = 'warn'; $lvlText = '警告'
        if ($lvlNum -eq 1) { $lvl = 'critical'; $lvlText = '严重'; $critical++ }
        elseif ($lvlNum -eq 2) { $lvl = 'error'; $lvlText = '错误'; $errorCount++ }
        else { $warn++ }

        $msg = ''
        try { $msg = [string]$e.Message } catch { }
        if ($msg.Length -gt 1200) { $msg = $msg.Substring(0, 1200) + '…' }
        $prov = [string]$e.ProviderName
        $isNoise = Test-NoiseEvent $prov ([int]$e.Id)
        if ($isNoise) { $noise++ }
        $items += [pscustomobject]@{
            t         = $e.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss')
            level     = $lvl
            levelText = $lvlText
            provider  = $prov
            id        = [int]$e.Id
            log       = [string]$e.LogName
            msg       = $msg
            noise     = $isNoise
        }
    }

    $byProvider = @()
    foreach ($g in ($items | Group-Object provider | Sort-Object Count -Descending | Select-Object -First 20)) {
        $byProvider += [pscustomobject]@{ provider = $g.Name; count = $g.Count }
    }

    $realCritical = @($items | Where-Object { $_.level -eq 'critical' -and -not $_.noise }).Count
    $realError = @($items | Where-Object { $_.level -eq 'error' -and -not $_.noise }).Count
    $realWarn = @($items | Where-Object { $_.level -eq 'warn' -and -not $_.noise }).Count
    $score = 100
    $score -= [Math]::Min(45, $realCritical * 6)
    $score -= [Math]::Min(30, [int]($realError * 1.5))
    $score -= [Math]::Min(10, [int]($realWarn * 0.3))
    if ($score -lt 0) { $score = 0 }
    $grade = '较差'
    if ($score -ge 90) { $grade = '优秀' } elseif ($score -ge 75) { $grade = '良好' } elseif ($score -ge 60) { $grade = '一般' }

    return [pscustomobject]@{
        computer    = $env:COMPUTERNAME
        generatedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        windowDays  = $days
        source      = $source
        items       = @($items)
        counts      = [pscustomobject]@{ total = $total; critical = $critical; error = $errorCount; warn = $warn; noise = $noise }
        byProvider  = @($byProvider)
        health      = [pscustomobject]@{
            score = $score; grade = $grade
            detail = [pscustomobject]@{ critical = $realCritical; error = $realError; warn = $realWarn; noise = $noise }
        }
    }
}

function Invoke-LogCollect {
    $days = [int]$script:Args.days
    $max = [int]$script:Args.max
    if ($days -le 0) { $days = 7 }
    if ($max -le 0) { $max = 2000 }
    Set-Stage "读取最近 $days 天系统与应用日志" 5
    Add-Log "窗口：最近 $days 天；上限 $max 条；级别：严重 / 错误 / 警告"
    $start = (Get-Date).AddDays(-$days)
    $events = @()
    try {
        $events = @(Get-WinEvent -FilterHashtable @{ LogName = @('System', 'Application'); Level = 1, 2, 3; StartTime = $start } -MaxEvents $max -ErrorAction Stop)
    } catch {
        $m = $_.Exception.Message
        if ($m -match 'No events were found|没有找到') { Add-Log '该时间范围内没有符合条件的事件' 'warn' }
        else { throw "读取事件日志失败：$m" }
    }
    Add-Log "已读取 $($events.Count) 条事件"
    Set-Stage '聚合统计与健康评分' 30
    $analysis = Build-LogAnalysis $events $days 'System + Application'
    Set-Stage '写入分析结果' 90
    $file = Join-Path $script:DataDir 'log_latest.json'
    [IO.File]::WriteAllText($file, (ConvertTo-Json -InputObject $analysis -Depth 8 -Compress), $script:Utf8)
    Add-Log "健康评分 $($analysis.health.score)（$($analysis.health.grade)）" 'ok'
    Add-Log "结果已写入 $file"
    Complete-Task ([pscustomobject]@{
            total = $analysis.counts.total; critical = $analysis.counts.critical
            error = $analysis.counts.error; warn = $analysis.counts.warn
            score = $analysis.health.score; grade = $analysis.health.grade
            file = $file; days = $days
        })
}

function Invoke-EvtxParse {
    $path = [string]$script:Args.path
    Set-Stage '读取 EVTX 文件' 10
    Add-Log "文件：$path"
    if (-not (Test-Path -LiteralPath $path)) { throw "文件不存在：$path" }
    $sizeMb = [Math]::Round((Get-Item -LiteralPath $path).Length / 1MB, 1)
    Add-Log "文件大小：$sizeMb MB"
    $events = @()
    try {
        $events = @(Get-WinEvent -Path $path -MaxEvents 2000 -ErrorAction Stop)
    } catch {
        throw "解析 EVTX 失败：$($_.Exception.Message)"
    }
    Add-Log "共读取 $($events.Count) 条记录"
    Set-Stage '聚合统计' 60
    $analysis = Build-LogAnalysis $events 0 ("EVTX: " + (Split-Path $path -Leaf))
    $file = Join-Path $script:DataDir 'log_latest.json'
    [IO.File]::WriteAllText($file, (ConvertTo-Json -InputObject $analysis -Depth 8 -Compress), $script:Utf8)

    $txt = Join-Path $script:DataDir ("evtx分析_{0}.txt" -f (Get-Date -Format 'yyyyMMdd_HHmmss'))
    $lines = @()
    $lines += "EVTX 分析：$path"
    $lines += "时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
    $lines += "事件：$($analysis.counts.total)  严重：$($analysis.counts.critical)  错误：$($analysis.counts.error)  警告：$($analysis.counts.warn)"
    $lines += "健康评分：$($analysis.health.score)（$($analysis.health.grade)）"
    $lines += ('-' * 60)
    foreach ($i in ($analysis.items | Select-Object -First 200)) {
        $lines += "[$($i.t)] [$($i.levelText)] $($i.provider) #$($i.id)"
        $lines += (($i.msg -split "`r?`n")[0])
    }
    [IO.File]::WriteAllLines($txt, $lines, $script:Utf8)
    Add-Log "文本摘要：$txt" 'ok'
    Complete-Task ([pscustomobject]@{
            total = $analysis.counts.total; critical = $analysis.counts.critical
            error = $analysis.counts.error; warn = $analysis.counts.warn
            score = $analysis.health.score; grade = $analysis.health.grade
            file = $file; text = $txt; name = (Split-Path $path -Leaf)
        })
}
