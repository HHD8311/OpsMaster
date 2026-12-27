# ═══════════════════════════════════════════════════════════
#  公共接口：环境、任务状态、白名单动作、文件浏览、兼容性自检
# ═══════════════════════════════════════════════════════════

# 白名单动作：前端只传 key，不接受任意命令
$script:ActionMap = @{
    'eventvwr'    = @{ file = 'eventvwr.msc'; args = ''; admin = $false; label = '事件查看器' }
    'appwiz'      = @{ file = 'appwiz.cpl'; args = ''; admin = $false; label = '程序和功能' }
    'services'    = @{ file = 'services.msc'; args = ''; admin = $false; label = '服务' }
    'taskmgr'     = @{ file = 'taskmgr.exe'; args = ''; admin = $false; label = '任务管理器' }
    'taskmgrstartup' = @{ file = 'taskmgr.exe'; args = '/0 /startup'; admin = $false; label = '任务管理器-启动应用' }
    'devmgmt'     = @{ file = 'devmgmt.msc'; args = ''; admin = $false; label = '设备管理器' }
    'diskmgmt'    = @{ file = 'diskmgmt.msc'; args = ''; admin = $true; label = '磁盘管理' }
    'ncpa'        = @{ file = 'ncpa.cpl'; args = ''; admin = $false; label = '网络连接' }
    'powercfg'    = @{ file = 'powercfg.cpl'; args = ''; admin = $false; label = '电源选项' }
    'timedate'    = @{ file = 'timedate.cpl'; args = ''; admin = $false; label = '日期和时间' }
    'dcomcnfg'    = @{ file = 'dcomcnfg.exe'; args = ''; admin = $true; label = '组件服务' }
    'printers'    = @{ file = 'ms-settings:printers'; args = ''; admin = $false; label = '打印机设置' }
    'wupdate'     = @{ file = 'ms-settings:windowsupdate'; args = ''; admin = $false; label = 'Windows 更新' }
    'storage'     = @{ file = 'ms-settings:storagesense'; args = ''; admin = $false; label = '存储设置' }
    'mdsched'     = @{ file = 'mdsched.exe'; args = ''; admin = $true; label = '内存诊断' }
    'cleanmgr'    = @{ file = 'cleanmgr.exe'; args = '/d C:'; admin = $true; label = '磁盘清理' }
    'regedit'     = @{ file = 'regedit.exe'; args = ''; admin = $true; label = '注册表编辑器' }
    'sysprops'    = @{ file = 'SystemPropertiesAdvanced.exe'; args = ''; admin = $true; label = '系统属性' }
    'explorer'    = @{ file = 'explorer.exe'; args = ''; admin = $false; label = '资源管理器' }
    'vcx64'       = @{ url = 'https://aka.ms/vs/17/release/vc_redist.x64.exe'; label = 'VC++ x64' }
    'vcx86'       = @{ url = 'https://aka.ms/vs/17/release/vc_redist.x86.exe'; label = 'VC++ x86' }
    'dotnet'      = @{ url = 'https://dotnet.microsoft.com/zh-cn/download/dotnet'; label = '.NET 运行时' }
    'sfc'         = @{ file = 'cmd.exe'; args = '/c sfc /scannow & echo. & pause'; admin = $true; label = 'SFC 扫描' }
    'dism'        = @{ file = 'cmd.exe'; args = '/c DISM /Online /Cleanup-Image /RestoreHealth & echo. & pause'; admin = $true; label = 'DISM 修复' }
    'chkdsk'      = @{ file = 'cmd.exe'; args = '/c chkdsk C: /f /r & echo. & pause'; admin = $true; label = 'chkdsk' }
    'flushdns'    = @{ file = 'cmd.exe'; args = '/c ipconfig /flushdns & echo. & pause'; admin = $true; label = '刷新 DNS' }
    'winsock'     = @{ file = 'cmd.exe'; args = '/c netsh winsock reset & echo. & pause'; admin = $true; label = '重置 Winsock' }
    'spooler'     = @{ file = 'cmd.exe'; args = '/c net stop spooler & del /q %windir%\System32\spool\PRINTERS\*.* & net start spooler & echo. & pause'; admin = $true; label = '重启打印服务' }
    'w32tm'       = @{ file = 'cmd.exe'; args = '/c net start w32time & w32tm /resync & echo. & pause'; admin = $true; label = '同步时间' }
    'wureset'     = @{ file = 'cmd.exe'; args = '/c net stop wuauserv & net stop bits & rd /s /q %windir%\SoftwareDistribution\Download & net start bits & net start wuauserv & echo. & pause'; admin = $true; label = '清空更新缓存' }
    'ippconfig'   = @{ file = 'cmd.exe'; args = '/c ipconfig /release & ipconfig /renew & echo. & pause'; admin = $true; label = '续订 IP' }
}

Register-Route 'GET' '/api/env' {
    param($ctx)
    # 读注册表取系统名：比 Get-CimInstance 快一两个数量级（WMI 首次调用常要几秒到几十秒）
    $os = ''
    try {
        $k = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction Stop
        $os = [string]$k.ProductName
        if ($k.DisplayVersion) { $os = $os + ' ' + [string]$k.DisplayVersion }
    } catch { $os = [Environment]::OSVersion.VersionString }
    $data = [pscustomobject]@{
        product   = '运维总管 OpsMaster'
        edition   = 'HTML 网页版'
        version   = $script:Version
        host      = $env:COMPUTERNAME
        user      = $env:USERNAME
        os        = $os
        admin     = (Test-Admin)
        ps        = $PSVersionTable.PSVersion.ToString()
        localIp   = (Get-LocalIPv4)
        port      = $Port
        startedAt = $script:StartedAt.ToString('yyyy-MM-dd HH:mm:ss')
        uptime    = ([int]((Get-Date) - $script:StartedAt).TotalMinutes)
        dataDir   = $script:DataDir
    }
    return OkJson $data
}

Register-Route 'GET' '/api/task/status' {
    param($ctx)
    $id = Q $ctx 'id'
    return OkJson (Get-TaskState $id)
}

Register-Route 'POST' '/api/action/run' {
    param($ctx)
    $key = [string](B $ctx 'action' '')
    if (-not $script:ActionMap.ContainsKey($key)) { throw "不支持的操作为：$key" }
    $a = $script:ActionMap[$key]
    if ($a.ContainsKey('url')) {
        Start-Process $a['url'] | Out-Null
        return OkJson ([pscustomobject]@{ action = $key; label = $a['label']; mode = 'url' })
    }
    $file = $a['file']
    $args = $a['args']
    try {
        if ($a['admin'] -and -not (Test-Admin)) {
            $p = @{ FilePath = $file; Verb = 'RunAs' }
            if ($args) { $p['ArgumentList'] = $args }
            Start-Process @p | Out-Null
        } else {
            if ($args) { Start-Process -FilePath $file -ArgumentList $args | Out-Null }
            else { Start-Process -FilePath $file | Out-Null }
        }
    } catch {
        $m = $_.Exception.Message
        if ($m -match '取消|cancel') { throw '操作已取消（UAC 未确认）' }
        throw "启动失败：$m"
    }
    return OkJson ([pscustomobject]@{ action = $key; label = $a['label']; mode = 'process' })
}

Register-Route 'POST' '/api/action/reveal' {
    param($ctx)
    $path = [string](B $ctx 'path' '')
    if ([string]::IsNullOrWhiteSpace($path)) { throw '缺少路径' }
    if (-not (Test-Path -LiteralPath $path)) { throw "路径不存在：$path" }
    Start-Process explorer.exe -ArgumentList "`"$path`"" | Out-Null
    return OkJson ([pscustomobject]@{ path = $path })
}

# 目录浏览（用于选择共享目录 / 驱动目录 / 导出目录）
Register-Route 'GET' '/api/fs/list' {
    param($ctx)
    $path = [string](Q $ctx 'path' '')
    $mode = [string](Q $ctx 'mode' 'dir')
    if ([string]::IsNullOrWhiteSpace($path)) {
        $drives = @()
        foreach ($d in (Get-PSDrive -PSProvider FileSystem)) {
            $free = 0; $total = 0
            try { $free = $d.Free; $total = $d.Used + $d.Free } catch { }
            $drives += [pscustomobject]@{ name = $d.Name + ':\'; path = $d.Root; type = 'drive'; size = $total; free = $free }
        }
        return OkJson ([pscustomobject]@{ path = ''; parent = $null; items = @($drives) })
    }
    if (-not (Test-Path -LiteralPath $path)) { throw "路径不存在：$path" }
    $items = @()
    try {
        foreach ($d in (Get-ChildItem -LiteralPath $path -Directory -ErrorAction SilentlyContinue)) {
            $items += [pscustomobject]@{ name = $d.Name; path = $d.FullName; type = 'dir'; modified = $d.LastWriteTime.ToString('yyyy-MM-dd HH:mm') }
        }
        if ($mode -eq 'file' -or $mode -eq 'all') {
            foreach ($f in (Get-ChildItem -LiteralPath $path -File -ErrorAction SilentlyContinue)) {
                $items += [pscustomobject]@{ name = $f.Name; path = $f.FullName; type = 'file'; size = $f.Length; modified = $f.LastWriteTime.ToString('yyyy-MM-dd HH:mm') }
            }
        }
    } catch { throw "读取目录失败：$($_.Exception.Message)" }
    $parent = $null
    try {
        $pi = Get-Item -LiteralPath $path
        if ($pi.Parent) { $parent = $pi.Parent.FullName }
    } catch { }
    return OkJson ([pscustomobject]@{ path = (Get-Item -LiteralPath $path).FullName; parent = $parent; items = @($items) })
}

# 兼容性自检
Register-Route 'GET' '/api/compat' {
    param($ctx)
    $items = New-Object System.Collections.ArrayList
    function Add-Check([string]$name, [string]$state, [string]$note) {
        [void]$items.Add([pscustomobject]@{ name = $name; state = $state; note = $note })
    }

    Add-Check '操作系统' 'pass' ([Environment]::OSVersion.VersionString)
    $rel = 0
    try { $rel = [int](Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' -Name Release -ErrorAction Stop).Release } catch { }
    if ($rel -ge 528040) { Add-Check '.NET Framework' 'pass' ("4.8+ (Release $rel)") }
    elseif ($rel -gt 0) { Add-Check '.NET Framework' 'warn' ("Release $rel，建议 4.8") }
    else { Add-Check '.NET Framework' 'fail' '未检测到 4.x' }

    if (Test-Admin) { Add-Check '管理员权限' 'pass' '已提权' } else { Add-Check '管理员权限' 'fail' '未提权，关键操作会被拒绝' }

    try { [void](Get-CimInstance Win32_OperatingSystem -ErrorAction Stop); Add-Check 'WMI 查询' 'pass' '正常' } catch { Add-Check 'WMI 查询' 'fail' $_.Exception.Message }
    try { [void](Get-SmbShare -ErrorAction Stop); Add-Check 'SMB 共享模块' 'pass' 'Get-SmbShare 可用' } catch { Add-Check 'SMB 共享模块' 'fail' $_.Exception.Message }
    try { [void](Get-Printer -ErrorAction Stop); Add-Check '打印管理模块' 'pass' 'Get-Printer 可用' } catch { Add-Check '打印管理模块' 'fail' $_.Exception.Message }

    $hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
    if (Test-Path $hosts) {
        try { $fs = [IO.File]::Open($hosts, 'Open', 'ReadWrite', 'ReadWrite'); $fs.Close(); Add-Check 'hosts 可写' 'pass' $hosts } catch { Add-Check 'hosts 可写' 'fail' '需要管理员权限' }
    } else { Add-Check 'hosts 可写' 'fail' '文件不存在' }

    $wlan = & netsh wlan show interfaces 2>&1 | Out-String
    if ($wlan -match '没有无线接口|no wireless|Wireless AutoConfig') { Add-Check '无线网卡' 'skip' '本机无无线硬件或服务未运行' }
    else { Add-Check '无线网卡' 'pass' 'netsh wlan 可用' }

    foreach ($svc in @('LanmanServer', 'Spooler', 'Winmgmt')) {
        $s = Get-Service $svc -ErrorAction SilentlyContinue
        if ($null -eq $s) { Add-Check "服务 $svc" 'fail' '不存在' }
        elseif ($s.Status -eq 'Running') { Add-Check "服务 $svc" 'pass' '正在运行' }
        else { Add-Check "服务 $svc" 'warn' $s.Status.ToString() }
    }

    $pp = & pnputil /? 2>&1 | Out-String
    if ($pp.Length -gt 0) { Add-Check 'pnputil' 'pass' '可用' } else { Add-Check 'pnputil' 'fail' '不可用' }
    if (Test-Path (Join-Path $env:SystemRoot 'System32\Dism.exe')) { Add-Check 'DISM' 'pass' '存在' } else { Add-Check 'DISM' 'fail' '缺失' }
    if (Test-Path (Join-Path $env:SystemRoot 'System32\sfc.exe')) { Add-Check 'SFC' 'pass' '存在' } else { Add-Check 'SFC' 'fail' '缺失' }

    $pass = @($items | Where-Object { $_.state -eq 'pass' }).Count
    $fail = @($items | Where-Object { $_.state -eq 'fail' }).Count
    $warn = @($items | Where-Object { $_.state -eq 'warn' }).Count
    $skip = @($items | Where-Object { $_.state -eq 'skip' }).Count
    return OkJson ([pscustomobject]@{ items = @($items); pass = $pass; fail = $fail; warn = $warn; skip = $skip })
}
