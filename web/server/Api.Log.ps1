# ═══════════════════════════════════════════════════════════
#  日志哨兵 LogSentry · 接口
#  采集系统+应用日志 / 解析 evtx / 导出 / 独立完整报告
#  报告支持：双击事件查看「问题诊断与修复建议」、按问题分类分析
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

# ── 单条事件的诊断建议（供报告与外部调用）──
Register-Route 'POST' '/api/log/advice' {
    param($ctx)
    $adv = Get-LogAdvice ([string](B $ctx 'provider' '')) ([string](B $ctx 'id' '')) ([string](B $ctx 'msg' ''))
    return OkJson $adv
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

# ═══════════════════════════════════════════════════════════
#  诊断知识库（与前端 log.js 的 KB 规则保持一致）
# ═══════════════════════════════════════════════════════════
function New-Adv($title, $cause, $steps, $actions) {
    return [pscustomobject]@{
        matched = $true
        title   = $title
        cause   = $cause
        steps   = @($steps)
        actions = @($actions)
    }
}

function Get-LogAdvice($provider, $id, $msg) {
    $p = [string]$provider
    $m = [string]$msg
    $eid = 0
    [void][int]::TryParse([string]$id, [ref]$eid)

    if (($p -match 'sidebyside') -or ($m -match '并行配置|激活上下文|side-by-side|dependent assembly')) {
        return New-Adv '并行配置错误（SideBySide 59/33）：缺少 VC++ 运行库或清单损坏' `
            '系统启动该程序时找不到它声明的「并行程序集」：最常见是没有安装对应版本的 Microsoft Visual C++ 运行库（x86 与 x64 要分别装），其次是程序自带的 manifest 或私有 DLL 被删除、被安全软件隔离。' `
            @(
            '记下消息里的程序完整路径，确认是哪个软件、最近有没有升级或搬动位置。',
            '打开「程序和功能」，检查对应年份的 VC++ 运行库，x86 与 x64 都要装，装完重启。',
            '若是刚安装/升级的软件报错，卸载后重新安装，安装包会自带所需运行库。',
            '管理员运行 sfc /scannow，扫到 100% 后重启。',
            '仍报错时补齐 VC++ 运行库，或在「系统修复」跑一次 SFC + DISM。'
        ) @('vcx64', 'vcx86', 'sfc', 'appwiz')
    }

    if (($p -match 'windowsupdate|update orchestrator|wuau') -and (($eid -eq 20) -or ($eid -eq 16) -or ($m -match '失败|failed|错误'))) {
        return New-Adv 'Windows 更新安装失败（WindowsUpdateClient 20/16）' `
            '更新包下载不完整（SoftwareDistribution 缓存损坏）、组件存储 WinSxS 有损坏、更新/BITS/加密服务被停用，或 C 盘空间不足，都会让更新反复失败。' `
            @(
            '先看 C 盘剩余空间，至少留 10 GB，清理临时文件后再试。',
            '管理员运行 DISM /Online /Cleanup-Image /RestoreHealth 修复系统映像（5~20 分钟）。',
            '清理更新缓存：停 wuauserv → 删除 SoftwareDistribution\Download → 启动服务。',
            '设置 → 系统 → 疑难解答 → 其他疑难解答，运行「Windows 更新」疑难解答。',
            '仍失败就记下 KB 号，到 Microsoft 更新目录下载离线补丁手动安装。'
        ) @('dism', 'wureset', 'wupdate', 'storage')
    }

    if (($p -match '\.net runtime|netruntime') -or ($eid -eq 1026) -or (($p -match 'application error') -and ($eid -eq 1000))) {
        return New-Adv '应用程序崩溃（.NET Runtime 1026 / Application Error 1000）' `
            '消息里的「异常类型」与「出错模块」是关键：1026 多为程序自身未处理的 .NET 异常或缺少对应 .NET 运行库；1000 若出错模块是第三方 DLL（输入法、插件、安全软件注入），问题出在那个组件。' `
            @(
            '记下「应用程序名 / 模块名 / 异常代码」，这三个词决定排查方向。',
            '若为 .NET 程序，安装对应版本的 .NET 桌面运行时后重启。',
            '到「程序和功能」修复或升级该程序；仍崩溃就彻底卸载重装。',
            '关闭该程序的第三方插件/加载项后再复现。',
            '出错模块是显卡或安全软件 DLL 时，更新显卡驱动、临时退出安全软件验证。'
        ) @('appwiz', 'dotnet', 'sfc')
    }

    if (($p -match 'application hang') -or (($eid -eq 1002) -and ($m -match '响应'))) {
        return New-Adv '应用程序无响应（Application Hang 1002）' `
            '程序长时间不响应被系统判定挂起：自身死锁、第三方插件冲突、等待磁盘或网络共享超时、运行库版本不匹配都会触发。' `
            @(
            '打开任务管理器结束该程序残留进程。',
            '到「程序和功能」修复或升级该程序。',
            '禁用第三方插件/宏/加载项后再复现。',
            '若程序会打开网络共享或数据库，先确认不是卡在等网络超时。',
            '反复出现就卸载重装，并检查安全软件实时扫描是否拖慢了安装目录。'
        ) @('taskmgr', 'appwiz', 'dotnet')
    }

    if ((($p -match 'kernel-power') -and ($eid -eq 41)) -or (($p -match 'bugcheck') -and ($eid -eq 1001)) -or ($eid -eq 6008) -or ($m -match 'bugcheck|蓝屏')) {
        return New-Adv '非正常关机 / 蓝屏（Kernel-Power 41 · 6008 · BugCheck 1001）' `
            'Kernel-Power 41 表示系统没走正常关机流程就掉电或死机（电源、内存、过热、驱动都可能）；6008 记录上次关机是意外的；BugCheck 1001 存的是蓝屏错误码。三条常一起出现，重点查供电与内存。' `
            @(
            '记下 BugCheck 1001 的错误码与可疑驱动名：0x9F 多为电源管理，0x7E/0x50 多家内存与驱动。',
            '运行「Windows 内存诊断」→「立即重启并检查问题」。',
            '管理员运行 chkdsk C: /f /r，同意下次重启执行。',
            '在设备管理器更新或回滚显卡、芯片组驱动；关闭超频/XMP 观察。',
            '取消「启用快速启动」，再关机测试。'
        ) @('mdsched', 'chkdsk', 'powercfg', 'sysprops')
    }

    $svcIds = @(7000, 7001, 7009, 7011, 7023, 7024, 7031, 7034, 7043)
    if (($p -match 'service control manager') -and ($svcIds -contains $eid)) {
        return New-Adv '服务启动失败 / 意外终止（服务控制管理器 7000/7009/7011/7031/7034）' `
            '7000/7009 是服务没能启动或启动超时（路径不对、依赖服务没起来、登录账户密码过期）；7011 是等待响应超时；7031/7034 表示服务自身崩溃退出。' `
            @(
            '打开「服务」找到该服务，核对「可执行文件路径」指向的文件是否存在。',
            '查看「依存关系」，确认依赖服务已启动、启动类型不是「禁用」。',
            '管理员执行 net start "服务名"，按返回码判断：5=权限不足、1067=进程异常退出、1069=账户密码错。',
            '1069 在服务属性「登录」页重新输入账户与密码；5 需补「作为服务登录」权限。',
            '服务程序损坏时修复或重装对应软件，最后跑一次 SFC。'
        ) @('services', 'sfc', 'dism')
    }

    $diskIds = @(7, 9, 11, 51, 52, 55, 98, 129, 137, 140, 161)
    if (($p -match 'disk|ntfs|volmgr|volsnap|storahci|stornvme|storport|partmgr|chkdsk') -and (($diskIds -contains $eid) -or ($m -match '坏道|i/o'))) {
        return New-Adv '磁盘 I/O 错误（Disk / Ntfs / volmgr 51/98/55/129）' `
            '51 表示磁盘 I/O 请求失败（坏道、数据线接触不良、SSD 掉盘），55、98 是 NTFS 结构损坏，129 是磁盘被重置（多为硬件或线材问题）。数据安全优先于修复。' `
            @(
            '先把这块盘上的重要资料复制到别的盘或移动硬盘。',
            '管理员运行 chkdsk C: /f /r，同意下次重启执行。',
            '用 SMART 工具看重映射/待映射扇区是否不为 0，不为 0 就要准备换盘。',
            '台式机重插 SATA 数据线与电源线、换主板接口；笔记本 SSD 检查是否插紧。',
            'SSD 到厂商官网更新固件，主板存储驱动/BIOS 升到较新版本。'
        ) @('chkdsk', 'diskmgmt', 'explorer', 'devmgmt')
    }

    if ((@(153, 157) -contains $eid) -or ($m -match '空间不足|磁盘空间|disk full')) {
        return New-Adv '磁盘空间不足 / 卷异常（153/157）' `
            '系统卷剩余空间低于阈值：卷影副本、更新缓存或临时文件把盘写满，也可能卷本身处于「需要修复」状态。空间不足会让更新、打印、备份一起失败。' `
            @(
            '打开「此电脑」看各分区剩余空间，C 盘建议保留 15% 或 20 GB 以上。',
            '存储设置 → 临时文件，勾选临时文件、下载、以前的 Windows 安装后清理。',
            '收一收占地方的：系统保护上限、Windows.old、休眠文件（powercfg /h off）。',
            '磁盘管理里确认卷状态，「需要修复」时运行 chkdsk C: /f。',
            '长期不够用就扩容或加盘，把数据与缓存目录迁到其他分区。'
        ) @('storage', 'cleanmgr', 'diskmgmt', 'chkdsk')
    }

    $netIds = @(1001, 1003, 1014, 4087, 4227)
    if (($p -match 'dhcp|tcpip|dns|dnscache|netbt|ndis|wlan') -and (($netIds -contains $eid) -or ($m -match '地址租约|地址冲突|解析'))) {
        return New-Adv '网络地址 / DNS 异常（DHCP · TCP/IP · DNS 1001/4227/1014/4087）' `
            '1014（名称解析超时）说明本机向 DNS 查询没有回应，多为 DNS 地址不可达或网络丢包；Dhcp 1001 表示拿不到或冲突了 IP；Tcpip 4227/4087 常是地址重复、端口耗尽。' `
            @(
            '确认链路正常（网口灯、路由器指示灯），打开网络连接看适配器是否已连接。',
            '执行 ipconfig /release 再 /renew 重新获取地址。',
            '执行 ipconfig /flushdns，并把 DNS 改为 223.5.5.5 / 119.29.29.29 再试。',
            '路由器后台把 DHCP 地址池调大，或给本机设固定地址排除冲突。',
            '最后重置网络：netsh winsock reset 与 netsh int ip reset，然后重启。'
        ) @('ippconfig', 'flushdns', 'winsock', 'ncpa')
    }

    $prnIds = @(372, 4909, 808, 824, 842)
    if (($p -match 'printservice|print|spooler') -and (($prnIds -contains $eid) -or ($m -match '打印'))) {
        return New-Adv '打印后台处理程序异常（PrintService 372/808/4909）' `
            '372 是打印作业被后台处理程序放弃（队列卡了坏作业、驱动不匹配），808、4909 多为打印处理器或驱动加载失败。清空队列并用原厂驱动重装通常能解决。' `
            @(
            '一键重启打印服务并清空 spool\PRINTERS 队列。',
            '到「打印机和扫描仪」取消卡住的作业，再打印测试页。',
            '驱动不匹配就删除该打印机，到厂商官网下载对应型号与位数的驱动重装。',
            '网络打印机确认 IP 没变，必要时设固定 IP 并按 IP 重建端口。',
            '仍异常时用「打印雷达」做一次驱动体检与端口核对。'
        ) @('spooler', 'printers', 'services')
    }

    $timeIds = @(36, 37, 38, 50, 129, 134)
    if (($p -match 'time-service|w32time|time service') -and (($timeIds -contains $eid) -or ($m -match '时间'))) {
        return New-Adv '系统时间同步失败（Time-Service 129/134/50）' `
            '129、134 表示时间服务找不到可用时间源或与源偏差过大（时区被改、主板电池没电、UDP 123 被拦截）；50 是时间服务被异常停止。时间不准会连带 HTTPS 证书报错、域登录失败。' `
            @(
            '先核对「日期和时间」里的时区（中国为 UTC+08:00）。',
            '确认 Windows Time（w32time）启动类型为「自动」且已启动。',
            '执行 w32tm /resync 立即同步。',
            '换国内时间源 ntp.aliyun.com，再重启 w32time 服务。',
            '仍不同步就检查防火墙是否放行出站 UDP 123；台式机换 CR2032 电池。'
        ) @('w32tm', 'timedate')
    }

    if (($eid -eq 10016) -and ($p -match 'distributedcom|dcom')) {
        return New-Adv 'DCOM 组件权限不足（DistributedCOM 10016，多半无害）' `
            '某进程调用了没有对该账户开放「本地启动/本地激活」权限的 COM 组件。Windows 自带组件经常报这条，只要相关功能正常，属于已知噪音。' `
            @(
            '先判断有没有实际故障：打印、蓝牙、商店应用正常时可以直接忽略。',
            '只有功能异常才处理：消息里会给出 CLSID/APPID 与账户名。',
            '运行 dcomcnfg 打开「组件服务 → 计算机 → 我的电脑 → DCOM 配置」。',
            '按 APPID 找到组件，在「安全 → 启动和激活权限」加入该账户并勾选本地启动/激活。',
            '改系统组件权限有风险，动之前先导出注册表备份。'
        ) @('dcomcnfg', 'regedit')
    }

    return [pscustomobject]@{
        matched = $false
        title   = '通用排查建议（未命中内置知识库）'
        cause   = '这条事件不在内置常见故障清单里。绝大多数「错误 / 警告」是某个程序或驱动的一次性失败，先确认现象是否复现，再决定是否深入处理。'
        steps   = @(
            '记录事件发生时间，回想当时在做什么（安装、更新、插拔设备、断网）。',
            '同一来源、同一事件 ID 偶发一两次通常可以忽略；连续大量出现才需要处理。',
            '管理员运行 sfc /scannow 与 DISM /Online /Cleanup-Image /RestoreHealth 做一次系统体检。',
            '把消息里的程序名或驱动名复制出来搜索，确认是否有已知问题与新版修复。',
            '仍无法判断时，导出事件清单连同现象一并反馈给厂商或运维。'
        )
        actions = @('eventvwr', 'sfc', 'dism')
    }
}

# ═══════════════════════════════════════════════════════════
#  完整报告：深色看板 + 诊断分析 + 双击详情
# ═══════════════════════════════════════════════════════════
function Build-LogReport($d) {
    $maxRows = 300
    $all = @($d.items)
    $take = @($all | Select-Object -First $maxRows)

    $advs = New-Object System.Collections.ArrayList
    $advMap = @{}
    $rows = New-Object System.Collections.ArrayList
    foreach ($it in $take) {
        $adv = Get-LogAdvice ([string]$it.provider) ([string]$it.id) ([string]$it.msg)
        $title = [string]$adv.title
        if (-not $advMap.ContainsKey($title)) {
            $advMap[$title] = $advs.Count
            [void]$advs.Add($adv)
        }
        $aid = [int]$advMap[$title]
        [void]$rows.Add([pscustomobject]@{
                t         = [string]$it.t
                level     = [string]$it.level
                levelText = [string]$it.levelText
                provider  = [string]$it.provider
                id        = [string]$it.id
                log       = [string]$it.log
                msg       = [string]$it.msg
                noise     = [bool]$it.noise
                aid       = $aid
            })
    }

    # 按建议标题归类统计（命中知识库的排在前面）
    $catCount = @{}
    $catLevel = @{}
    $catMatched = @{}
    foreach ($r in $rows) {
        $a = $advs[$r.aid]
        $title = [string]$a.title
        if (-not $catCount.ContainsKey($title)) {
            $catCount[$title] = 0
            $catLevel[$title] = 0
            $catMatched[$title] = [bool]$a.matched
        }
        $catCount[$title] = $catCount[$title] + 1
        $lv = 0
        if ($r.level -eq 'warn') { $lv = 1 } elseif ($r.level -eq 'error') { $lv = 2 } elseif ($r.level -eq 'critical') { $lv = 3 }
        if ($lv -gt $catLevel[$title]) { $catLevel[$title] = $lv }
    }
    $catList = @()
    foreach ($k in $catCount.Keys) {
        $catList += [pscustomobject]@{
            title   = $k
            count   = [int]$catCount[$k]
            level   = [int]$catLevel[$k]
            matched = [bool]$catMatched[$k]
        }
    }
    $catList = @($catList | Sort-Object -Property @{ Expression = { $_.matched }; Descending = $true }, @{ Expression = { $_.count }; Descending = $true })

    $payload = [pscustomobject]@{
        computer    = [string]$d.computer
        generatedAt = [string]$d.generatedAt
        windowDays  = $d.windowDays
        source      = [string]$d.source
        counts      = $d.counts
        health      = $d.health
        byProvider  = @($d.byProvider)
        items       = @($rows)
        advs        = @($advs)
        cats        = @($catList)
        shownCount  = $rows.Count
        totalItems  = $all.Count
        maxRows     = $maxRows
    }
    $json = ConvertTo-Json -InputObject $payload -Depth 8 -Compress
    $json = $json.Replace('</', '<\/')

    $css = @'
*{box-sizing:border-box}
body{margin:0;background:#0F1715;color:#DCEBE6;font:13.5px/1.62 "Microsoft YaHei UI","Segoe UI",sans-serif}
h1{font-size:17px;margin:0 0 4px;font-weight:700}
h2{font-size:14px;margin:0 0 12px;color:#9FE8D6;font-weight:600;display:flex;align-items:center;gap:8px}
.top{position:sticky;top:0;z-index:30;display:flex;align-items:center;gap:16px;padding:14px 26px;background:rgba(15,23,21,.97);border-bottom:1px solid #213A34}
.brand{display:flex;align-items:center;gap:11px}
.dot{width:30px;height:30px;border-radius:9px;background:linear-gradient(135deg,#2FD6B0,#0E8C74);display:flex;align-items:center;justify-content:center;font-weight:700;color:#05221C;font-size:15px}
.meta{color:#7FA79B;font-size:12px}
.grow{flex:1}
.score{display:flex;align-items:center;gap:10px;background:#172623;border:1px solid #24443D;border-radius:10px;padding:8px 14px}
.score b{font-size:22px;font-family:Consolas,monospace}
.score span{font-size:12px;color:#7FA79B}
.wrap{max-width:1320px;margin:0 auto;padding:22px 26px 50px}
.kpis{display:grid;grid-template-columns:repeat(5,1fr);gap:12px;margin-bottom:18px}
.kpi{background:#172623;border:1px solid #24443D;border-radius:10px;padding:13px 15px}
.kpi .k{font-size:12px;color:#7FA79B}
.kpi .v{font-size:23px;font-weight:700;margin-top:5px;color:#7CF0D3;font-family:Consolas,monospace}
.kpi.err .v{color:#FF7B72}.kpi.warn .v{color:#F2CC60}
.grid{display:grid;grid-template-columns:1.35fr 1fr;gap:14px;margin-bottom:14px}
.card{background:#141F1D;border:1px solid #223832;border-radius:12px;padding:16px 18px}
.cat{display:flex;align-items:flex-start;gap:10px;padding:9px 10px;border-radius:8px;cursor:pointer;border:1px solid transparent}
.cat:hover{background:#182826;border-color:#26524A}
.cat.on{background:#16352F;border-color:#2F6E60}
.cat .n{min-width:34px;font-family:Consolas,monospace;font-weight:700;color:#7CF0D3;font-size:14px;text-align:right}
.cat .tt{flex:1;font-size:12.8px}
.cat .tt em{display:block;color:#7FA79B;font-style:normal;font-size:11.5px;margin-top:2px}
.bar{display:flex;align-items:center;gap:10px;flex-wrap:wrap;margin-bottom:12px}
select,input{background:#0F1B19;border:1px solid #2A4C45;color:#DCEBE6;border-radius:7px;padding:6px 9px;font:inherit;font-size:12.5px;outline:none}
select:focus,input:focus{border-color:#2FD6B0;box-shadow:0 0 0 3px rgba(47,214,176,.14)}
input{width:260px}
.chk{display:flex;align-items:center;gap:6px;color:#9FBEB5;font-size:12.5px;cursor:pointer;user-select:none}
.chk input{width:auto;accent-color:#2FD6B0}
.hint{color:#7FA79B;font-size:12px;font-weight:400}
.tblwrap{max-height:62vh;overflow:auto;border:1px solid #223832;border-radius:9px}
table{width:100%;border-collapse:collapse;font-size:12.4px}
th,td{border-bottom:1px solid #1D302C;padding:7px 9px;text-align:left;vertical-align:top}
th{position:sticky;top:0;background:#182826;color:#8FB9AD;font-weight:600;z-index:2}
tbody tr{cursor:pointer}
tbody tr:hover{background:#182826}
tbody tr.sel{background:#16352F}
tbody tr.sel td{color:#EAFBF6}
td.msg{color:#BFD8D1;max-width:520px}
td.diag{color:#8FD9C7;font-size:12px;max-width:230px}
.lv-c{color:#FF7B72}.lv-e{color:#FFA198}.lv-w{color:#F2CC60}.lv-i{color:#7FB0A2}
.tag{display:inline-block;padding:1px 6px;border-radius:5px;font-size:11px;border:1px solid #2A4C45;color:#8FB9AD}
.tag.noise{color:#8A9C97;border-color:#2B3B37}
.tag.hit{color:#7CF0D3;border-color:#2F6E60;background:#12302A}
.rows{display:flex;flex-direction:column;gap:2px}
.prov{display:flex;align-items:center;gap:9px;font-size:12.3px;padding:3px 0}
.prov .nm{width:190px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;color:#BFD8D1}
.prov .bg{flex:1;height:7px;background:#0F1B19;border-radius:4px;overflow:hidden}
.prov .bg i{display:block;height:100%;background:linear-gradient(90deg,#2FD6B0,#0E8C74)}
.prov .ct{width:44px;text-align:right;font-family:Consolas,monospace;color:#7FA79B}
.foot{margin-top:20px;color:#6F8F87;font-size:11.5px}
.mask{position:fixed;inset:0;background:rgba(3,8,7,.62);opacity:0;pointer-events:none;transition:opacity .18s;z-index:40}
.mask.on{opacity:1;pointer-events:auto}
.drawer{position:fixed;top:0;right:0;bottom:0;width:480px;max-width:94vw;background:#13201D;border-left:1px solid #2A4C45;transform:translateX(102%);transition:transform .2s ease;z-index:50;display:flex;flex-direction:column;box-shadow:-18px 0 46px rgba(0,0,0,.45)}
.drawer.on{transform:translateX(0)}
.dhead{padding:16px 18px 12px;border-bottom:1px solid #223832}
.dhead .t{font-size:14px;font-weight:700;line-height:1.45;color:#EAFBF6}
.dbody{flex:1;overflow:auto;padding:16px 18px}
.dfoot{padding:12px 18px;border-top:1px solid #223832;display:flex;flex-wrap:wrap;gap:8px}
.kv{display:grid;grid-template-columns:58px 1fr;gap:5px 10px;font-size:12.5px;margin-bottom:14px}
.kv .k{color:#7FA79B}
.kv .v{color:#D8EDE7;word-break:break-all}
.sec{margin-bottom:14px}
.sec .cap{font-size:12px;color:#7FA79B;margin-bottom:6px}
.cause{background:#182826;border:1px solid #24443D;border-radius:8px;padding:10px 12px;color:#D3E9E3;font-size:12.6px}
ol.steps{margin:0;padding-left:20px;color:#CFE5DF;font-size:12.6px}
ol.steps li{margin-bottom:5px}
pre.raw{margin:0;background:#0F1B19;border:1px solid #223832;border-radius:8px;padding:10px 12px;color:#AFC8C1;font:12px/1.6 Consolas,"Microsoft YaHei UI",monospace;white-space:pre-wrap;word-break:break-word;max-height:230px;overflow:auto}
.btn{background:#1B2E29;border:1px solid #2C554C;color:#CFE5DF;border-radius:7px;padding:6px 11px;font:inherit;font-size:12.3px;cursor:pointer}
.btn:hover{border-color:#3E8576;background:#1E3833}
.btn.primary{background:linear-gradient(135deg,#2FD6B0,#0E8C74);border-color:#2FD6B0;color:#062520;font-weight:600}
.toast{position:fixed;left:50%;bottom:28px;transform:translateX(-50%) translateY(10px);background:#16352F;border:1px solid #2F6E60;color:#D6F5EC;padding:9px 16px;border-radius:9px;font-size:12.5px;opacity:0;transition:all .18s;z-index:60;pointer-events:none}
.toast.on{opacity:1;transform:translateX(-50%) translateY(0)}
.toast.err{background:#3A1C1C;border-color:#7A3A3A;color:#FFC9C4}
@media (max-width:1000px){.grid{grid-template-columns:1fr}.kpis{grid-template-columns:repeat(2,1fr)}}
@media print{.top{position:static}.bar,.mask,.drawer,.toast{display:none}.tblwrap{max-height:none;overflow:visible}}
'@

    $body = @'
<div class="top">
  <div class="brand"><div class="dot">日</div><div><h1>日志哨兵 · 系统日志完整报告</h1><div class="meta" id="meta"></div></div></div>
  <div class="grow"></div>
  <button class="btn" id="btnPrint">打印 / 另存 PDF</button>
  <div class="score"><div><b id="scoreVal">--</b><br><span id="scoreGrade">健康评分</span></div></div>
</div>
<div class="wrap">
  <div class="kpis" id="kpis"></div>
  <div class="grid">
    <section class="card"><h2>诊断分析 <span class="hint" id="catHint"></span></h2><div class="rows" id="cats"></div></section>
    <section class="card"><h2>来源分布 <span class="hint">前 20</span></h2><div class="rows" id="prov"></div></section>
  </div>
  <section class="card">
    <h2>事件明细 <span class="hint" id="evHint"></span></h2>
    <div class="bar">
      <select id="fLevel">
        <option value="all">全部级别</option>
        <option value="critical">仅严重</option>
        <option value="error">仅错误</option>
        <option value="warn">仅警告</option>
      </select>
      <label class="chk"><input type="checkbox" id="fHit"> 只看命中知识库</label>
      <label class="chk"><input type="checkbox" id="fNoise"> 隐藏无害告警</label>
      <input id="fText" placeholder="搜索来源、事件ID、消息…">
      <div class="grow"></div>
      <span class="hint" id="cnt"></span>
    </div>
    <div class="tblwrap">
      <table>
        <thead><tr><th style="width:150px">时间</th><th style="width:70px">级别</th><th style="width:220px">来源</th><th style="width:72px">事件 ID</th><th style="width:250px">诊断</th><th>消息</th></tr></thead>
        <tbody id="ev"></tbody>
      </table>
    </div>
  </section>
  <div class="foot" id="foot"></div>
</div>
<div class="mask" id="mask"></div>
<aside class="drawer" id="drawer"></aside>
<div class="toast" id="toast"></div>
'@

    $js = @'
(function () {
  var asArr = function (v) { return Array.isArray(v) ? v : (v == null ? [] : [v]); };
  var D = DATA || {};
  var ITEMS = asArr(D.items), ADV = asArr(D.advs), CATS = asArr(D.cats), PROV = asArr(D.byProvider);
  var LABEL = {
    eventvwr: '打开事件查看器', appwiz: '程序和功能', services: '服务管理器', taskmgr: '任务管理器',
    devmgmt: '设备管理器', diskmgmt: '磁盘管理', ncpa: '网络连接', powercfg: '电源选项',
    timedate: '日期和时间', dcomcnfg: '组件服务', printers: '打印机设置', wupdate: 'Windows 更新',
    storage: '存储设置', mdsched: '内存诊断', cleanmgr: '磁盘清理', regedit: '注册表编辑器',
    sysprops: '系统属性', explorer: '资源管理器', vcx64: '下载 VC++ x64', vcx86: '下载 VC++ x86',
    dotnet: '下载 .NET 运行时', sfc: '运行 sfc /scannow', dism: '修复系统映像（DISM）',
    chkdsk: '检查磁盘 chkdsk', flushdns: '刷新 DNS', winsock: '重置 Winsock',
    spooler: '重启打印服务', w32tm: '立即同步时间', wureset: '清空更新缓存', ippconfig: '释放并续订 IP'
  };
  function esc(s) {
    return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) {
      return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c];
    });
  }
  function el(id) { return document.getElementById(id); }
  var toastEl = el('toast'), toastTimer = null;
  function toast(msg, isErr) {
    toastEl.textContent = msg;
    toastEl.className = 'toast on' + (isErr ? ' err' : '');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(function () { toastEl.className = 'toast'; }, 2600);
  }

  var counts = D.counts || {}, health = D.health || {};
  el('meta').textContent = (D.computer || '') + ' · 采集时间 ' + (D.generatedAt || '') +
    ' · 窗口 ' + (D.windowDays || 0) + ' 天 · 数据源 ' + (D.source || '');
  el('scoreVal').textContent = (health.score == null ? '--' : health.score);
  el('scoreGrade').textContent = '健康评分 · ' + (health.grade || '');
  el('foot').textContent = '双击任意事件行查看「问题诊断与修复建议」 · 明细显示 ' + (D.shownCount || 0) + ' / 共 ' + (D.totalItems || 0) + ' 条' +
    ((D.totalItems || 0) > (D.shownCount || 0) ? '（超出 ' + (D.maxRows || 300) + ' 条的部分请用「导出 CSV」查看）' : '') +
    ' · 由 运维总管 OpsMaster · 日志哨兵 生成';

  /* KPI */
  var kpis = [
    { k: '事件总数', v: counts.total, c: '' },
    { k: '严重', v: counts.critical, c: counts.critical ? 'err' : '' },
    { k: '错误', v: counts.error, c: counts.error ? 'err' : '' },
    { k: '警告', v: counts.warn, c: 'warn' },
    { k: '无害告警', v: (counts.noise || 0), c: '' }
  ];
  el('kpis').innerHTML = kpis.map(function (x) {
    return '<div class="kpi ' + x.c + '"><div class="k">' + esc(x.k) + '</div><div class="v">' + esc(x.v == null ? 0 : x.v) + '</div></div>';
  }).join('');

  /* 诊断分析 */
  var hitCats = CATS.filter(function (c) { return c.matched; });
  el('catHint').textContent = hitCats.length ? ('命中 ' + hitCats.length + ' 类问题，点击可筛选明细') : '未命中内置知识库';
  var catHtml = ['<div class="cat" data-cat="">' +
    '<div class="n">' + ITEMS.length + '</div><div class="tt">全部事件<em>不做问题归类，显示所有采集到的事件</em></div></div>'];
  CATS.forEach(function (c) {
    var lvTxt = ['信息', '警告', '错误', '严重'][c.level || 0] || '信息';
    catHtml.push('<div class="cat" data-cat="' + esc(c.title) + '">' +
      '<div class="n">' + c.count + '</div><div class="tt">' + esc(c.title) +
      '<em>' + (c.matched ? '最高级别：' + lvTxt : '未命中知识库 · 通用排查') + '</em></div></div>');
  });
  el('cats').innerHTML = catHtml.join('');

  /* 来源分布 */
  var provMax = 1;
  PROV.forEach(function (p) { if (p.count > provMax) provMax = p.count; });
  el('prov').innerHTML = PROV.length ? PROV.map(function (p) {
    var w = Math.max(3, Math.round(p.count / provMax * 100));
    return '<div class="prov"><div class="nm" title="' + esc(p.provider) + '">' + esc(p.provider) + '</div>' +
      '<div class="bg"><i style="width:' + w + '%"></i></div><div class="ct">' + p.count + '</div></div>';
  }).join('') : '<div class="hint">没有来源统计</div>';

  /* 明细 */
  var fLevel = 'all', fCat = '', fHit = false, fNoise = false, fText = '', selIdx = -1, shown = [];
  function pass(r) {
    if (fLevel !== 'all' && r.level !== fLevel) return false;
    if (fHit) { var a = ADV[r.aid]; if (!a || !a.matched) return false; }
    if (fNoise && r.noise) return false;
    if (fCat) { var b = ADV[r.aid]; if (!b || b.title !== fCat) return false; }
    if (fText) {
      var s = (String(r.provider) + ' ' + r.id + ' ' + r.msg).toLowerCase();
      if (s.indexOf(fText) < 0) return false;
    }
    return true;
  }
  function draw() {
    var html = [];
    shown = [];
    for (var i = 0; i < ITEMS.length; i++) {
      var r = ITEMS[i];
      if (!pass(r)) continue;
      shown.push(i);
      var a = ADV[r.aid] || null;
      var diag = a ? (a.matched ? a.title : '通用排查建议') : '';
      if (diag.length > 26) diag = diag.slice(0, 26) + '…';
      var level = String(r.levelText || '');
      var lvCls = r.level === 'critical' ? 'lv-c' : r.level === 'error' ? 'lv-e' : r.level === 'warn' ? 'lv-w' : 'lv-i';
      var one = String(r.msg || '').split('\n')[0];
      if (one.length > 150) one = one.slice(0, 150) + '…';
      html.push('<tr data-i="' + i + '"' + (i === selIdx ? ' class="sel"' : '') + '>' +
        '<td style="font-family:Consolas,monospace;color:#9FBEB5">' + esc(r.t) + '</td>' +
        '<td class="' + lvCls + '">' + esc(level) + '</td>' +
        '<td>' + esc(r.provider) + '</td>' +
        '<td style="font-family:Consolas,monospace">' + esc(r.id) + '</td>' +
        '<td class="diag">' + (a && a.matched ? '<span class="tag hit">命中</span> ' : (r.noise ? '<span class="tag noise">噪音</span> ' : '')) + esc(diag) + '</td>' +
        '<td class="msg">' + esc(one) + '</td></tr>');
    }
    el('ev').innerHTML = html.length ? html.join('') : '<tr><td colspan="6" class="hint" style="padding:22px;text-align:center">当前筛选条件下没有事件</td></tr>';
    el('cnt').textContent = '显示 ' + shown.length + ' / ' + ITEMS.length + ' 条';
    el('evHint').textContent = '双击任意一行查看诊断详情';
  }

  el('fLevel').addEventListener('change', function (e) { fLevel = e.target.value; draw(); });
  el('fHit').addEventListener('change', function (e) { fHit = e.target.checked; draw(); });
  el('fNoise').addEventListener('change', function (e) { fNoise = e.target.checked; draw(); });
  el('fText').addEventListener('input', function (e) { fText = e.target.value.trim().toLowerCase(); draw(); });
  el('cats').addEventListener('click', function (e) {
    var node = e.target.closest('.cat');
    if (!node) return;
    fCat = node.getAttribute('data-cat') || '';
    Array.prototype.forEach.call(document.querySelectorAll('.cat'), function (n) { n.classList.toggle('on', n === node); });
    draw();
    el('ev').closest('.card').scrollIntoView({ behavior: 'smooth', block: 'start' });
  });

  /* 抽屉详情 */
  var drawer = el('drawer'), mask = el('mask');
  function closeDrawer() { drawer.className = 'drawer'; mask.className = 'mask'; }
  function copyText(txt) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(txt).then(function () { toast('已复制诊断信息'); }, function () { toast('复制失败，请手动选择文本', true); });
    } else {
      var ta = document.createElement('textarea');
      ta.value = txt; document.body.appendChild(ta); ta.select();
      try { document.execCommand('copy'); toast('已复制诊断信息'); } catch (e) { toast('复制失败', true); }
      document.body.removeChild(ta);
    }
  }
  function openDetail(idx) {
    var r = ITEMS[idx]; if (!r) return;
    selIdx = idx; draw();
    var a = ADV[r.aid] || { title: '通用排查建议', cause: '', steps: [], actions: [], matched: false };
    var actBtns = (a.actions || []).slice(0, 4).map(function (k) {
      return '<button class="btn" data-act="' + esc(k) + '">' + esc(LABEL[k] || k) + '</button>';
    }).join('');
    drawer.innerHTML =
      '<div class="dhead"><div class="t">' + esc(a.title) + '</div>' +
      '<div class="hint" style="margin-top:6px">' + (a.matched ? '命中内置诊断知识库' : '未命中内置知识库 · 通用排查建议') + '</div></div>' +
      '<div class="dbody">' +
      '<div class="kv">' +
      '<div class="k">时间</div><div class="v">' + esc(r.t) + '</div>' +
      '<div class="k">级别</div><div class="v">' + esc(r.levelText) + '</div>' +
      '<div class="k">来源</div><div class="v">' + esc(r.provider) + '</div>' +
      '<div class="k">事件 ID</div><div class="v">' + esc(r.id) + '</div>' +
      '<div class="k">日志</div><div class="v">' + esc(r.log) + '</div>' +
      '</div>' +
      '<div class="sec"><div class="cap">可能原因</div><div class="cause">' + esc(a.cause) + '</div></div>' +
      '<div class="sec"><div class="cap">处理步骤（按顺序）</div><ol class="steps">' +
      (a.steps || []).map(function (s) { return '<li>' + esc(s) + '</li>'; }).join('') + '</ol></div>' +
      '<div class="sec"><div class="cap">原始事件消息</div><pre class="raw">' + esc(r.msg || '（无消息内容）') + '</pre></div>' +
      '</div>' +
      '<div class="dfoot">' +
      '<button class="btn primary" data-act="__copy">复制诊断信息</button>' +
      '<button class="btn" data-act="eventvwr">打开事件查看器</button>' + actBtns +
      '<button class="btn" data-act="__close">关闭</button></div>';
    drawer.className = 'drawer on';
    mask.className = 'mask on';
    drawer.setAttribute('data-idx', String(idx));
  }
  function runAct(key) {
    if (key === '__copy') {
      var r = ITEMS[Number(drawer.getAttribute('data-idx'))];
      var a = ADV[r.aid] || {};
      var lines = ['问题：' + (a.title || ''), '时间：' + r.t + '  级别：' + r.levelText + '  来源：' + r.provider + '  事件ID：' + r.id,
        '可能原因：' + (a.cause || ''), '处理步骤：'];
      (a.steps || []).forEach(function (s, i) { lines.push((i + 1) + '. ' + s); });
      lines.push('原始消息：'); lines.push(r.msg || '');
      copyText(lines.join('\r\n'));
      return;
    }
    if (key === '__close') { closeDrawer(); return; }
    fetch('/api/action/run', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ action: key })
    }).then(function (r) { return r.json(); }).then(function (j) {
      if (j && j.ok === false) throw new Error(j.error || '执行失败');
      toast('已执行：' + (LABEL[key] || key));
    }).catch(function () {
      toast('需要本地服务在运行才能执行该操作', true);
    });
  }
  el('ev').addEventListener('click', function (e) {
    var tr = e.target.closest('tr[data-i]');
    if (!tr) return;
    selIdx = Number(tr.getAttribute('data-i'));
    Array.prototype.forEach.call(el('ev').querySelectorAll('tr'), function (n) { n.classList.remove('sel'); });
    tr.classList.add('sel');
  });
  el('ev').addEventListener('dblclick', function (e) {
    var tr = e.target.closest('tr[data-i]');
    if (!tr) return;
    openDetail(Number(tr.getAttribute('data-i')));
  });
  drawer.addEventListener('click', function (e) {
    var b = e.target.closest('[data-act]');
    if (b) runAct(b.getAttribute('data-act'));
  });
  mask.addEventListener('click', closeDrawer);
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape') closeDrawer(); });
  el('btnPrint').addEventListener('click', function () { window.print(); });

  draw();
})();
'@

    $sb = New-Object Text.StringBuilder
    [void]$sb.AppendLine('<!doctype html>')
    [void]$sb.AppendLine('<html lang="zh-CN"><head><meta charset="utf-8">')
    [void]$sb.AppendLine('<meta name="viewport" content="width=device-width,initial-scale=1">')
    [void]$sb.AppendLine('<title>日志哨兵 · 系统日志完整报告</title>')
    [void]$sb.AppendLine('<style>')
    [void]$sb.AppendLine($css)
    [void]$sb.AppendLine('</style></head><body>')
    [void]$sb.AppendLine($body)
    [void]$sb.AppendLine('<script>var DATA = ' + $json + ';</script>')
    [void]$sb.AppendLine('<script>')
    [void]$sb.AppendLine($js)
    [void]$sb.AppendLine('</script></body></html>')
    return $sb.ToString()
}
