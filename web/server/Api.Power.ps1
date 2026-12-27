# ═══════════════════════════════════════════════════════════
#  电源管理 Power · 接口（v11.0 新增）
#  状态 / 电源计划 / 电源动作（关机重启需 confirm）/ 设置
#  核心函数与 Worker 进程共用 Worker.Power.ps1
# ═══════════════════════════════════════════════════════════

. (Join-Path $PSScriptRoot 'Worker.Power.ps1')

$script:PowerActions = @('sleep', 'hibernate', 'shutdown', 'restart')
$script:PowerSettingKeys = @(
    'monitorAc', 'monitorDc', 'sleepAc', 'sleepDc', 'diskAc', 'diskDc',
    'lidAc', 'lidDc', 'hibernate', 'fastStartup', 'wireless', 'pcie', 'consoleLock'
)

# ── 当前电源状态 ──
Register-Route 'GET' '/api/power/status' {
    param($ctx)
    return OkJson (Get-PowerStatus)
}

# ── 切换电源计划 ──
Register-Route 'POST' '/api/power/plan' {
    param($ctx)
    $plan = [string](B $ctx 'plan' '')
    if ([string]::IsNullOrWhiteSpace($plan)) { throw '请指定电源计划（balanced/high/powerSaver/ultimate 或 GUID）' }
    $r = Set-PowerPlan $plan
    Write-Audit '电源管理' '切换电源计划' $r.name $true $r.guid
    return OkJson ([pscustomobject]@{
        guid   = $r.guid
        name   = $r.name
        status = (Get-PowerStatus)
    })
}

# ── 电源动作：sleep/hibernate 直接执行；shutdown/restart 必须 confirm=true ──
Register-Route 'POST' '/api/power/action' {
    param($ctx)
    $action = ([string](B $ctx 'action' '')).Trim().ToLowerInvariant()
    if ($script:PowerActions -notcontains $action) { throw '不支持的电源动作（sleep/hibernate/shutdown/restart）' }
    $confirm = [bool](B $ctx 'confirm' $false)
    if (($action -eq 'shutdown' -or $action -eq 'restart') -and -not $confirm) {
        return ErrJson '关机/重启需要显式确认（confirm=true）' '服务端拒绝未确认的关机/重启请求'
    }
    $r = Invoke-PowerAction $action
    Write-Audit '电源管理' ('电源动作-' + $action) $env:COMPUTERNAME ([bool]$r.ok) $r.message
    return OkJson $r
}

# ── 电源设置（字段白名单） ──
Register-Route 'POST' '/api/power/settings' {
    param($ctx)
    $body = B $ctx 'settings' $null
    if ($null -eq $body) { $body = $ctx.Body }
    if ($null -eq $body) { throw '缺少 settings 参数' }

    # 仅保留白名单字段，避免注入未知键
    $clean = @{}
    foreach ($k in $script:PowerSettingKeys) {
        $v = Get-PowerField $body $k
        if ($null -ne $v) { $clean[$k] = $v }
    }
    if ($clean.Count -eq 0) { throw '没有可保存的电源设置项' }

    $r = Set-PowerSettings $clean
    $failedKeys = @($r.results | Where-Object { -not $_.ok } | ForEach-Object { $_.key })
    Write-Audit '电源管理' '保存电源设置' ($clean.Keys -join ',') ($failedKeys.Count -eq 0) $(if ($failedKeys.Count) { '失败项：' + ($failedKeys -join ',') } else { '全部成功' })
    return OkJson $r
}
