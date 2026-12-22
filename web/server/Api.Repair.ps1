# ═══════════════════════════════════════════════════════════
#  系统修复 SysRepair · 接口 + 驱动备份 · 接口
# ═══════════════════════════════════════════════════════════

. (Join-Path $PSScriptRoot 'RepairTasks.ps1')

Register-Route 'GET' '/api/repair/tasks' {
    param($ctx)
    $items = @()
    foreach ($t in (Get-RepairTaskList)) {
        $items += [pscustomobject]@{
            id = $t.id; group = $t.group; name = $t.name; detail = $t.detail
            risk = $t.risk; riskText = (Get-RepairRiskText $t.risk)
            restart = $t.restart; defaultOn = $t.defaultOn
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items); total = @($items).Count; defaultCount = @($items | Where-Object { $_.defaultOn }).Count })
}

Register-Route 'POST' '/api/repair/run' {
    param($ctx)
    $ids = @(B $ctx 'ids' @())
    if ($ids.Count -eq 0) { throw '请至少勾选一项修复任务' }
    $defs = Get-RepairTaskList
    $valid = @()
    foreach ($i in $ids) {
        $d = $defs | Where-Object { $_.id -eq [string]$i } | Select-Object -First 1
        if ($d) { $valid += $d.id }
    }
    if ($valid.Count -eq 0) { throw '没有有效的修复项' }
    $needRestart = @($defs | Where-Object { $valid -contains $_.id -and $_.restart }).Count
    foreach ($vid in $valid) {
        $d = $defs | Where-Object { $_.id -eq $vid } | Select-Object -First 1
        if ($d) { Write-Audit '系统修复' '执行修复项' $d.name $true '已加入后台任务' }
    }
    $task = Start-BackgroundTask 'repair' "系统修复：$($valid.Count) 项" ([pscustomobject]@{ ids = @($valid); needRestart = $needRestart })
    return OkJson $task
}

Register-Route 'POST' '/api/repair/exclusion' {
    param($ctx)
    $dir = $script:ProjectDir
    $out = @()
    try {
        Add-MpPreference -ExclusionPath $dir -ErrorAction Stop
        $out += "已加入目录排除：$dir"
    } catch {
        throw "加入排除项失败：$($_.Exception.Message)（可能被组策略拦截或非管理员）"
    }
    try {
        Add-MpPreference -ExclusionProcess 'powershell.exe' -ErrorAction Stop
        $out += '已加入进程排除：powershell.exe'
    } catch {
        $out += "进程排除未生效：$($_.Exception.Message)"
    }
    return OkJson ([pscustomobject]@{ result = @($out) })
}

# ── 驱动备份 DriverVault ─────────────────────────────
Register-Route 'GET' '/api/driver/list' {
    param($ctx)
    $r = Invoke-Native 'pnputil.exe' '/enum-drivers' 120000
    $text = ConvertTo-PlainText ($r.out + "`r`n" + $r.err)
    if ([string]::IsNullOrWhiteSpace($text)) { throw 'pnputil 无输出（可能被策略限制）' }
    $items = @()
    $cur = @{}
    foreach ($line in ($text -split "`r?`n")) {
        $t = $line.Trim()
        if ($t.Length -eq 0) {
            if ($cur.Count -gt 0) { $items += [pscustomobject]$cur; $cur = @{} }
            continue
        }
        if ($t -match '^(?:发布名称|Published Name)\s*[:：]\s*(.+)$') { $cur['published'] = $matches[1].Trim() }
        elseif ($t -match '^(?:原始名称|Original Name)\s*[:：]\s*(.+)$') { $cur['original'] = $matches[1].Trim() }
        elseif ($t -match '^(?:提供程序名称|提供程序|Provider Name)\s*[:：]\s*(.+)$') { $cur['provider'] = $matches[1].Trim() }
        elseif ($t -match '^(?:类名称|Class Name)\s*[:：]\s*(.+)$') { $cur['class'] = $matches[1].Trim() }
        elseif ($t -match '^(?:类 GUID|Class GUID)\s*[:：]\s*(.+)$') { $cur['guid'] = $matches[1].Trim() }
        elseif ($t -match '^(?:驱动程序版本|Driver Version)\s*[:：]\s*(.+)$') { $cur['version'] = $matches[1].Trim() }
        elseif ($t -match '^(?:签名者姓名|Signer Name)\s*[:：]\s*(.+)$') { $cur['signer'] = $matches[1].Trim() }
    }
    if ($cur.Count -gt 0) { $items += [pscustomobject]$cur }
    $clean = @()
    foreach ($i in $items) {
        if (-not $i.published) { continue }
        $clean += [pscustomobject]@{
            published = $i.published
            original = $(if ($i.original) { $i.original } else { '' })
            provider = $(if ($i.provider) { $i.provider } else { '' })
            class = $(if ($i.class) { $i.class } else { '' })
            version = $(if ($i.version) { $i.version } else { '' })
            signer = $(if ($i.signer) { $i.signer } else { '' })
        }
    }
    return OkJson ([pscustomobject]@{ items = @($clean); total = @($clean).Count; cost = 'pnputil /enum-drivers' })
}

Register-Route 'POST' '/api/driver/export' {
    param($ctx)
    $dir = ([string](B $ctx 'path' '')).Trim()
    $zip = [bool](B $ctx 'zip' $false)
    if ($dir -and (Test-Path -LiteralPath $dir -PathType Leaf)) { throw "目标路径是文件，请选择文件夹：$dir" }
    $task = Start-BackgroundTask 'driverexport' '导出第三方驱动' ([pscustomobject]@{ path = $dir; zip = $zip })
    return OkJson $task
}

Register-Route 'POST' '/api/driver/import' {
    param($ctx)
    $path = ([string](B $ctx 'path' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($path)) { throw '请选择驱动文件夹、.zip 或 .inf 文件' }
    if (-not (Test-Path -LiteralPath $path)) { throw "路径不存在：$path" }
    $task = Start-BackgroundTask 'driverimport' "导入驱动：$(Split-Path $path -Leaf)" ([pscustomobject]@{ path = $path })
    return OkJson $task
}

Register-Route 'GET' '/api/driver/backups' {
    param($ctx)
    $items = @()
    foreach ($d in (Get-ChildItem -LiteralPath $script:ProjectDir -Directory -Filter '驱动备份_*' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)) {
        $count = @(Get-ChildItem -LiteralPath $d.FullName -Directory -ErrorAction SilentlyContinue).Count
        $items += [pscustomobject]@{ name = $d.Name; path = $d.FullName; time = $d.LastWriteTime.ToString('yyyy-MM-dd HH:mm'); count = $count }
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}
