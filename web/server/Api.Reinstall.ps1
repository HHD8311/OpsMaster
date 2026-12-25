# ═══════════════════════════════════════════════════════════
#  重装方案 ReinstallPlan · 接口（v10.0 新增）
#  重装系统前的备份方案 / 重装后的还原方案 / 一键备份 / 方案导出
# ═══════════════════════════════════════════════════════════

$script:ReDir = Join-Path $script:DataDir 'reinstall'
if (-not (Test-Path $script:ReDir)) { New-Item -ItemType Directory -Force -Path $script:ReDir | Out-Null }
$script:ReChecks = Join-Path $script:ReDir 'checks.json'

function New-ReItem([string]$id, [string]$title, [string]$how, [bool]$must, [string]$tip) {
    return [pscustomobject]@{ id = $id; title = $title; how = $how; must = $must; tip = $tip }
}

# 备份方案（重装前）与还原方案（重装后）的分阶段清单
function Get-RePlans {
    $pre = @(
        [pscustomobject]@{
            id = 'pre-plan'; name = '提前 3 天 · 规划与清点'; sub = '先把"有什么、放哪里、怎么装"弄清楚'
            items = @(
                (New-ReItem 'p01' '确认重装原因与目标版本' '记录故障现象、要保留的功能；确认装 Win10 还是 Win11、专业版还是家庭版、64 位。' $true '别在重装当天才决定版本，驱动和软件兼容性都要提前对。'),
                (New-ReItem 'p02' '清点磁盘与分区结构' '记录系统盘容量、分区数量、剩余空间、是否有第二块硬盘、BitLocker 是否开启。' $true '多硬盘机器一定要记住哪块是系统盘，避免装错盘。'),
                (New-ReItem 'p03' '导出本机驱动包' '到「驱动备份」模块导出全部驱动（或本模块「一键备份」勾选驱动），存到移动硬盘。' $true '老机器网卡驱动最容易缺，没有网卡驱动就上不了网。'),
                (New-ReItem 'p04' '记录系统激活方式' '执行 slmgr /dli 记录激活类型；品牌机记下主板 OEM 数字许可证；记 Office 账号。' $true '数字许可证绑定主板，重装同版本会自动激活；零售密钥要留好。'),
                (New-ReItem 'p05' '导出已安装软件清单' '「一键备份」会导出软件清单 CSV（名称/版本/发布者），也可用 winget list 留档。' $true '行业软件、加密软件要单独确认安装包和授权。'),
                (New-ReItem 'p06' '记录网络配置' '记录 IP/掩码/网关/DNS、WiFi 名称与密码、hosts 内容、代理设置、映射驱动器。' $true '公司固定 IP 机器漏记就上不了网。'),
                (New-ReItem 'p07' '记录共享与打印机配置' '记录共享目录与权限、共享名、打印机名称/IP/驱动型号、扫描仪配置。' $false '「共享管家」「打印雷达」里可以直接看到这些信息。'),
                (New-ReItem 'p08' '备份用户资料' '复制桌面、文档、图片、下载、收藏夹、微信/QQ 接收文件到移动硬盘；路径不在 C 盘的也要确认。' $true '微信/QQ 默认存在文档目录，最容易漏。'),
                (New-ReItem 'p09' '备份浏览器与软件配置' '导出浏览器书签、密码管理器数据；记录常用软件登录账号（不要明文存密码）。' $false '只导配置，不要把密码明文写在纸上或 txt 里。'),
                (New-ReItem 'p10' '备份计划任务与服务清单' '记录自建计划任务、随系统启动的服务、开机启动项（任务计划程序 / services.msc / msconfig）。' $false '业务机上的定时备份任务漏了很难补。'),
                (New-ReItem 'p11' '记录主机名 / 域 / 工作组' '记录计算机名、是否加域、域账号、工作组名称。' $true '加域机器重装后要重新加域，需域管理员配合。'),
                (New-ReItem 'p12' '准备安装介质与空间' '准备系统镜像 U 盘（≥8G）、移动硬盘容量 ≥ 已用空间 1.5 倍、网卡与存储驱动。' $true '目标盘数据会被清空，备份盘不要和系统盘是同一块物理盘。'),
                (New-ReItem 'p13' '关闭或挂起 BitLocker' '控制面板 → BitLocker → 关闭或挂起保护，并保存恢复密钥。' $true '不关闭直接重装会锁盘，数据取不出来。'),
                (New-ReItem 'p14' '确认加密狗 / 授权绑定' '行业软件、财务软件的加密狗序列号、绑定机器码、授权服务器地址要提前记录。' $false '换系统后机器码变化可能需要厂商重新授权。'),
                (New-ReItem 'p15' '约定停机时间并通知使用者' '选在下班或周末，提前通知使用者停止写入数据。' $false '重装期间的数据写入会丢失，先停手再动手。')
            )
        },
        [pscustomobject]@{
            id = 'pre-day'; name = '重装前 1 天 · 数据与账号'; sub = '最后一遍增量备份，别在当天才发现漏东西'
            items = @(
                (New-ReItem 'p21' '做一次增量备份' '把桌面、下载、文档里新增的文件再复制一遍，核对文件数量与大小。' $true '备份完随机打开几个文件确认能打开，未损坏。'),
                (New-ReItem 'p22' '退出所有账号与同步盘' '退出微信、QQ、网盘、邮箱客户端，避免备份到一半还在写文件。' $true '同步盘退出前确认云端已同步完成。'),
                (New-ReItem 'p23' '导出邮件与通讯录' 'Outlook / Foxmail 导出 pst 或邮件目录，企业邮箱确认服务端已保留。' $false 'IMAP 邮箱服务端有副本的可跳过。'),
                (New-ReItem 'p24' '导出证书与加密密钥' '个人证书、代码签名证书、SSH 密钥、VPN 证书导出并记密码。' $false '开发机与运维机必做。'),
                (New-ReItem 'p25' '记录软件授权与序列号' '把常用软件的序列号、授权邮箱整理到一处，随备份盘一起保存。' $false '与本机绑定激活的软件要记录解绑方式。'),
                (New-ReItem 'p26' '清点外设与接口' '记录 USB 外设、串口设备、多屏接线、打印机 IP。' $false '工控机 / 收银机务必拍照记录接线。'),
                (New-ReItem 'p27' '准备驱动与安装包离线副本' '网卡、芯片组、显卡、打印机驱动和常用安装包放到备份盘。' $true '新系统可能没有网卡驱动，离线包是保底手段。')
            )
        },
        [pscustomobject]@{
            id = 'pre-now'; name = '重装当天 · 最后确认'; sub = '动手前的 10 分钟检查'
            items = @(
                (New-ReItem 'p31' '核对备份可读' '在另一台电脑或 PE 下打开备份盘，确认目录结构和关键文件都在。' $true '备份没验证过等于没备份。'),
                (New-ReItem 'p32' '记录当前系统信息' '主机名、系统版本、补丁号、IP、MAC、已装驱动版本，截图保存。' $false '本模块「一键备份」会自动生成系统信息.txt。'),
                (New-ReItem 'p33' '拔掉多余 U 盘与外设' '只保留键盘、鼠标和安装 U 盘，避免装错盘或识别混乱。' $true '移动硬盘在装完后拔掉，别留在机器上。'),
                (New-ReItem 'p34' '确认引导模式与分区格式' '进 BIOS 确认 UEFI/Legacy、Secure Boot、SATA 模式（AHCI/RAID）。' $true 'RAID 模式重装后可能识别不到硬盘，需先加载驱动。'),
                (New-ReItem 'p35' '拍照记录机箱与硬盘顺序' '多硬盘机器记录数据线顺序与非系统盘内容。' $false '避免格式化错盘。')
            )
        }
    )

    $post = @(
        [pscustomobject]@{
            id = 'post-os'; name = '第 1 步 · 系统与驱动'; sub = '先让机器能正常开机上网'
            items = @(
                (New-ReItem 'r01' '装系统并完成初始设置' '按原版本安装，分区建议：系统盘 ≥120G，其余做数据盘。' $true '加域机器先建本地账号，装完驱动再加域。'),
                (New-ReItem 'r02' '先装网卡与芯片组驱动' '用备份的驱动包或厂商驱动安装，确保能上网。' $true '网卡没驱动时可用手机 USB 共享网络临时联网。'),
                (New-ReItem 'r03' '用「驱动备份」还原全部驱动' '本模块一键还原，或驱动备份 → 导入驱动包（含 zip）。' $true '装完重启，设备管理器不应有黄色感叹号。'),
                (New-ReItem 'r04' '安装系统更新与运行库' 'Windows Update 打完补丁；装 VC++ 运行库、.NET、DirectX。' $true '「运行库医生」可以体检并补装缺失运行库。'),
                (New-ReItem 'r05' '设置计算机名与电源计划' '改回原计算机名；台式机设高性能，笔记本按需；关闭休眠按需。' $false '计算机名影响共享访问路径，尽量与原来一致。')
            )
        },
        [pscustomobject]@{
            id = 'post-app'; name = '第 2 步 · 软件与账号'; sub = '按清单恢复，不装多余的东西'
            items = @(
                (New-ReItem 'r11' '按软件清单恢复软件' '对照备份的软件清单 CSV 逐个安装，优先办公、行业软件、驱动工具。' $true '行业软件注意版本与授权，先装加密狗驱动再装软件。'),
                (New-ReItem 'r12' '恢复浏览器与书签' '导入书签、密码库、扩展；重新登录常用账号。' $false '密码建议走密码管理器，不要存明文。'),
                (New-ReItem 'r13' '恢复办公与协作客户端' 'Office、邮箱、企业微信/钉钉、输入法、PDF 工具。' $false 'Office 需重新激活或登录账号。'),
                (New-ReItem 'r14' '恢复开发/运维工具' '按需装 Git、SSH 客户端、远程工具、终端、编辑器，导入 SSH 密钥。' $false '密钥文件权限要收紧，避免被其他用户读取。')
            )
        },
        [pscustomobject]@{
            id = 'post-net'; name = '第 3 步 · 网络 / 共享 / 打印'; sub = '恢复到原来的网络位置与共享关系'
            items = @(
                (New-ReItem 'r21' '恢复 IP / DNS / hosts' '静态 IP 机器按记录填回；hosts 覆盖回原文件；刷新 DNS。' $true '改完用 ping 与 nslookup 验证。'),
                (New-ReItem 'r22' '重新加入域 / 工作组' '加域机器用域管理员账号加域并重启；工作组机器设同名工作组。' $false '加域后域账号首次登录需要网络连通。'),
                (New-ReItem 'r23' '重建用户与用户组' '「共享管家」→ 用户管理，新建用户默认加入 Users 组。' $false '共享权限依赖账号，先建账号再配共享。'),
                (New-ReItem 'r24' '恢复共享文件夹' '「共享管家」按记录重建共享与权限（共享权限 + NTFS 权限同时给）。' $true '共享名尽量与原来一致，避免别人快捷方式失效。'),
                (New-ReItem 'r25' '恢复打印机与扫描仪' '「打印雷达」按 IP 或共享方式重装打印机；扫描仪按「扫描搭档」重新配置扫描到 PC。' $true '打印机 IP 变了要先在打印机面板改回或重新发现。'),
                (New-ReItem 'r26' '恢复映射驱动器' '「共享管家」→ 映射驱动器，勾选登录时重新连接。' $false '注意选择以当前用户还是管理员身份映射。')
            )
        },
        [pscustomobject]@{
            id = 'post-data'; name = '第 4 步 · 数据回迁与验证'; sub = '把资料放回原位并逐项确认'
            items = @(
                (New-ReItem 'r31' '回迁用户资料' '桌面、文档、图片、下载、收藏夹按原路径放回；确认微信/QQ 文件目录。' $true '回迁后再核对文件数量与大小。'),
                (New-ReItem 'r32' '恢复计划任务与启动项' '按记录重建计划任务、服务、开机启动项。' $false '业务机定时任务要现场跑一次验证。'),
                (New-ReItem 'r33' '验证常用业务软件' '逐个打开关键软件，登录、打印、导出各测一次。' $true '财务/收银类软件要完整走一遍业务流程。'),
                (New-ReItem 'r34' '恢复安全软件与策略' '装回杀毒/EDR，更新病毒库；恢复本地安全策略与 USB 管控。' $false '公司统一管控的终端需重新注册。'),
                (New-ReItem 'r35' '跑「一键体检」' '本机首页 → 一键体检；再到「智能问答」问一句"体检一下"。' $true '共享、打印、USB、网络、日志五项都要通过。')
            )
        },
        [pscustomobject]@{
            id = 'post-final'; name = '第 5 步 · 激活与收尾'; sub = '确认授权、做基线与交接'
            items = @(
                (New-ReItem 'r41' '激活系统与 Office' '设置 → 激活确认已激活；品牌机数字许可证联网自动激活。' $true '未激活先查版本是否与原来一致（家庭版/专业版）。'),
                (New-ReItem 'r42' '检查设备管理器与事件日志' '确认无黄色感叹号；事件查看器无重复的关键错误。' $true '有未知设备先用驱动备份还原，再查硬件 ID。'),
                (New-ReItem 'r43' '做一次系统基线备份' '用「驱动备份」再导出一次新系统驱动，记录本次安装的软件版本。' $false '下次重装可以直接用新基线。'),
                (New-ReItem 'r44' '保留本次备份 7 天' '确认新系统稳定运行一周后再删除旧备份。' $true '一周内发现问题还能从备份里取回数据。'),
                (New-ReItem 'r45' '交接与使用说明' '把新系统账号、共享路径、打印机名称告知使用者。' $false '记录本次重装的问题与处理，方便下次复用。')
            )
        }
    )

    return [pscustomobject]@{ pre = @($pre); post = @($post) }
}

function Get-ReCheckMap {
    if (-not (Test-Path $script:ReChecks)) { return @{} }
    try {
        $obj = [IO.File]::ReadAllText($script:ReChecks, $script:Utf8) | ConvertFrom-Json
        $map = @{}
        if ($null -ne $obj) {
            foreach ($p in $obj.PSObject.Properties) { $map[$p.Name] = [bool]$p.Value }
        }
        return $map
    } catch { return @{} }
}

function Save-ReCheckMap($map) {
    [IO.File]::WriteAllText($script:ReChecks, (ConvertTo-Json -InputObject $map -Depth 4 -Compress), $script:Utf8)
}

# 备份动作清单（一键备份的勾选项）
function Get-ReBackupOptions {
    return @(
        [pscustomobject]@{ id = 'system'; name = '系统信息'; desc = '系统版本 / 主机名 / 硬件概要 / 补丁'; must = $true },
        [pscustomobject]@{ id = 'drivers'; name = '驱动包'; desc = 'pnputil 导出全部第三方驱动（最慢，建议勾选）'; must = $true },
        [pscustomobject]@{ id = 'software'; name = '软件清单'; desc = '已安装软件 CSV + winget 清单'; must = $true },
        [pscustomobject]@{ id = 'network'; name = '网络配置'; desc = 'IP / DNS / 路由 / WiFi 配置 / hosts / 代理'; must = $true },
        [pscustomobject]@{ id = 'registry'; name = '注册表关键项'; desc = 'HKLM/HKCU 关键分支与自启动项导出'; must = $false },
        [pscustomobject]@{ id = 'users'; name = '用户资料清单'; desc = '桌面/文档/图片/下载 文件清单与占用'; must = $true },
        [pscustomobject]@{ id = 'activation'; name = '激活信息'; desc = 'slmgr 激活状态与 OEM 密钥信息'; must = $true },
        [pscustomobject]@{ id = 'shares'; name = '共享与权限'; desc = '共享列表、权限、连接会话'; must = $false },
        [pscustomobject]@{ id = 'printers'; name = '打印机清单'; desc = '打印机、端口、驱动型号'; must = $false },
        [pscustomobject]@{ id = 'tasks'; name = '计划任务与服务'; desc = '自建计划任务、自启服务、启动项'; must = $false }
    )
}

function Get-ReBackupHistory {
    $items = @()
    try {
        # 只列「重装备份_*」，排除「一键还原」生成的还原回滚_* 目录
        Get-ChildItem -LiteralPath $script:ReDir -Directory -Filter '重装备份_*' -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTime -Descending | Select-Object -First 12 | ForEach-Object {
                $md = Join-Path $_.FullName '重装备份清单.md'
                $items += [pscustomobject]@{
                    name = $_.Name; path = $_.FullName
                    time = $_.LastWriteTime.ToString('yyyy-MM-dd HH:mm')
                    report = $(if (Test-Path $md) { $md } else { '' })
                }
            }
    } catch { }
    return @($items)
}

Register-Route 'GET' '/api/reinstall/init' {
    param($ctx)
    $plans = Get-RePlans
    $map = Get-ReCheckMap
    $pre = @(); $post = @()
    foreach ($ph in $plans.pre) {
        $its = @()
        foreach ($it in $ph.items) {
            $its += [pscustomobject]@{ id = $it.id; title = $it.title; how = $it.how; must = $it.must; tip = $it.tip; done = [bool]($map.ContainsKey($it.id) -and $map[$it.id]) }
        }
        $pre += [pscustomobject]@{ id = $ph.id; name = $ph.name; sub = $ph.sub; items = @($its) }
    }
    foreach ($ph in $plans.post) {
        $its = @()
        foreach ($it in $ph.items) {
            $its += [pscustomobject]@{ id = $it.id; title = $it.title; how = $it.how; must = $it.must; tip = $it.tip; done = [bool]($map.ContainsKey($it.id) -and $map[$it.id]) }
        }
        $post += [pscustomobject]@{ id = $ph.id; name = $ph.name; sub = $ph.sub; items = @($its) }
    }
    return OkJson ([pscustomobject]@{
        pre = @($pre); post = @($post)
        options = @(Get-ReBackupOptions)
        history = @(Get-ReBackupHistory)
        defaultDir = $script:ReDir
        admin = (Test-Admin)
        host = $env:COMPUTERNAME
    })
}

Register-Route 'POST' '/api/reinstall/check' {
    param($ctx)
    $id = [string](B $ctx 'id' '')
    if ($id -notmatch '^[a-z]\d{2}$') { return ErrJson '勾选项编号不合法' }
    $done = [bool](B $ctx 'done' $false)
    $map = Get-ReCheckMap
    if ($done) { $map[$id] = $true } else { $map.Remove($id) }
    Save-ReCheckMap $map
    return OkJson ([pscustomobject]@{ id = $id; done = $done })
}

Register-Route 'POST' '/api/reinstall/check/reset' {
    param($ctx)
    $map = Get-ReCheckMap
    $all = [bool](B $ctx 'all' $false)
    if ($all) { $map = @{} } else { $map.Remove('') }
    Save-ReCheckMap $map
    return OkJson ([pscustomobject]@{ cleared = $true })
}

Register-Route 'POST' '/api/reinstall/backup' {
    param($ctx)
    $dir = [string](B $ctx 'dir' '')
    $items = @(B $ctx 'items' @())
    $list = @()
    foreach ($x in $items) { $s = [string]$x; if ($s) { $list += $s } }
    if ($list.Count -eq 0) { $list = @('system', 'software', 'network', 'users', 'activation') }
    if ([string]::IsNullOrWhiteSpace($dir)) {
        $dir = Join-Path $script:ReDir ("重装备份_{0}_{1}" -f $env:COMPUTERNAME, (Get-Date -Format 'yyyyMMdd_HHmmss'))
    }
    # 新任务开始前清掉上一次的取消标记
    try {
        $flag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_reinstall_cancel.flag'
        if (Test-Path -LiteralPath $flag) { Remove-Item -LiteralPath $flag -Force -ErrorAction SilentlyContinue }
    } catch { }
    $task = Start-BackgroundTask 'reinstallbackup' '重装前备份' ([pscustomobject]@{ dir = $dir; items = @($list) })
    return OkJson $task
}

# 取消备份：写取消标记，后台执行器在当前步骤结束后停止并删除本次已备份的目录
Register-Route 'POST' '/api/reinstall/cancel' {
    param($ctx)
    $flag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_reinstall_cancel.flag'
    $dir = [string](B $ctx 'dir' '')
    try {
        [IO.File]::WriteAllText($flag, $dir, $script:Utf8)
        return OkJson ([pscustomobject]@{ cancel = $true; dir = $dir })
    } catch {
        throw ('写入取消标记失败：' + $_.Exception.Message)
    }
}

Register-Route 'GET' '/api/reinstall/history' {
    param($ctx)
    return OkJson ([pscustomobject]@{ items = @(Get-ReBackupHistory); dir = $script:ReDir })
}

# 生成可保存的方案文本（Markdown）
Register-Route 'GET' '/api/reinstall/report' {
    param($ctx)
    $plans = Get-RePlans
    $map = Get-ReCheckMap
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('# 重装系统 备份 / 还原方案')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine(('- 生成时间：{0}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')))
    [void]$sb.AppendLine(('- 计算机：{0} · 用户：{1}' -f $env:COMPUTERNAME, $env:USERNAME))
    [void]$sb.AppendLine(('- 系统：{0}' -f ([Environment]::OSVersion.VersionString)))
    [void]$sb.AppendLine('')
    foreach ($part in @([pscustomobject]@{ t = '一、重装前：备份方案'; list = $plans.pre },
                        [pscustomobject]@{ t = '二、重装后：还原方案'; list = $plans.post })) {
        [void]$sb.AppendLine('## ' + $part.t)
        foreach ($ph in $part.list) {
            [void]$sb.AppendLine('### ' + $ph.name)
            [void]$sb.AppendLine('> ' + $ph.sub)
            foreach ($it in $ph.items) {
                $mark = $(if ($map.ContainsKey($it.id) -and $map[$it.id]) { '[x]' } else { '[ ]' })
                $must = $(if ($it.must) { '（必做）' } else { '' })
                [void]$sb.AppendLine(("- {0} {1}{2}" -f $mark, $it.title, $must))
                [void]$sb.AppendLine(('  - 做法：' + $it.how))
                if ($it.tip) { [void]$sb.AppendLine(('  - 提醒：' + $it.tip)) }
                [void]$sb.AppendLine(('  - 编号：' + $it.id))
            }
            [void]$sb.AppendLine('')
        }
    }
    [void]$sb.AppendLine('## 三、一键备份内容对照')
    foreach ($o in (Get-ReBackupOptions)) {
        [void]$sb.AppendLine(('- {0}：{1}（{2}）' -f $o.name, $o.desc, $(if ($o.must) { '建议必做' } else { '按需' })))
    }
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('## 四、还原顺序口诀')
    [void]$sb.AppendLine('1. 系统 → 2. 网卡/芯片组驱动 → 3. 其余驱动 → 4. 运行库与更新 → 5. 软件 → 6. 网络/域 → 7. 账号与共享 → 8. 打印机/扫描 → 9. 资料回迁 → 10. 激活与体检')
    $text = $sb.ToString()
    return OkJson ([pscustomobject]@{ text = $text; name = ('重装方案_{0}_{1}.md' -f $env:COMPUTERNAME, (Get-Date -Format 'yyyyMMdd')) })
}

Register-Route 'POST' '/api/reinstall/report/save' {
    param($ctx)
    $text = [string](B $ctx 'text' '')
    if ([string]::IsNullOrWhiteSpace($text)) { return ErrJson '方案内容为空' }
    $dir = [string](B $ctx 'dir' '')
    if ([string]::IsNullOrWhiteSpace($dir)) { $dir = $script:ReDir }
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $name = [string](B $ctx 'name' '')
    if ([string]::IsNullOrWhiteSpace($name)) { $name = ('重装方案_{0}_{1}.md' -f $env:COMPUTERNAME, (Get-Date -Format 'yyyyMMdd_HHmmss')) }
    $path = Join-Path $dir $name
    [IO.File]::WriteAllText($path, $text, $script:Utf8)
    return OkJson ([pscustomobject]@{ path = $path })
}

# ═══════════════════════════════════════════════════════════
#  一键还原（v10.7 新增）
#  扫描备份目录里可自动还原的内容：驱动包 / hosts / WiFi / 注册表 / 网络接口
# ═══════════════════════════════════════════════════════════

function Get-ReFileCount([string]$dir, [string]$pattern) {
    try {
        if (-not (Test-Path -LiteralPath $dir)) { return 0 }
        return @(Get-ChildItem -LiteralPath $dir -Filter $pattern -File -Recurse -ErrorAction SilentlyContinue).Count
    } catch { return 0 }
}

function Get-ReRestoreItems([string]$dir) {
    $items = @()
    $d2 = Join-Path $dir '02_驱动包'
    $inf = Get-ReFileCount $d2 '*.inf'
    $items += [pscustomobject]@{
        id = 'drivers'; name = '驱动包'; available = ($inf -gt 0); on = ($inf -gt 0)
        desc = $(if ($inf -gt 0) { "$inf 个 INF 驱动，用 pnputil 批量安装" } else { '未找到 02_驱动包 下的 INF 文件' })
    }
    $hosts = Join-Path $dir '04_网络配置\hosts.txt'
    $hasHosts = Test-Path -LiteralPath $hosts
    $items += [pscustomobject]@{
        id = 'hosts'; name = 'hosts 文件'; available = $hasHosts; on = $hasHosts
        desc = $(if ($hasHosts) { '覆盖回系统 hosts（原文件先导出到回滚目录）' } else { '未找到 04_网络配置\hosts.txt' })
    }
    $wifi = Get-ReFileCount (Join-Path $dir '04_网络配置\WiFi配置') '*.xml'
    $items += [pscustomobject]@{
        id = 'wifi'; name = 'WiFi 配置'; available = ($wifi -gt 0); on = ($wifi -gt 0)
        desc = $(if ($wifi -gt 0) { "$wifi 个 WiFi 配置 XML，自动导入全部用户" } else { '未找到 WiFi 配置 XML' })
    }
    $reg = Get-ReFileCount (Join-Path $dir '05_注册表') '*.reg'
    $items += [pscustomobject]@{
        id = 'registry'; name = '注册表关键项'; available = ($reg -gt 0); on = ($reg -gt 0)
        desc = $(if ($reg -gt 0) { "$reg 个 .reg（启动项 / 环境变量）" } else { '未找到 05_注册表 下的 .reg 文件' })
    }
    $dump = Join-Path $dir '04_网络配置\netsh接口配置.txt'
    $hasDump = Test-Path -LiteralPath $dump
    $items += [pscustomobject]@{
        id = 'network'; name = '网络接口配置'; available = $hasDump; on = $false
        desc = $(if ($hasDump) { '导入 netsh 接口配置（会覆盖当前 IP / DNS）' } else { '未找到 netsh接口配置.txt' })
    }
    return @($items)
}

Register-Route 'POST' '/api/reinstall/restore/scan' {
    param($ctx)
    $dir = [string](B $ctx 'dir' '')
    if ([string]::IsNullOrWhiteSpace($dir) -or -not (Test-Path -LiteralPath $dir)) {
        return ErrJson '请选择有效的备份目录'
    }
    $dir = [IO.Path]::GetFullPath($dir)
    $items = @(Get-ReRestoreItems $dir)
    $avail = @($items | Where-Object { $_.available }).Count
    return OkJson ([pscustomobject]@{ dir = $dir; items = $items; available = $avail })
}

Register-Route 'POST' '/api/reinstall/restore' {
    param($ctx)
    $dir = [string](B $ctx 'dir' '')
    if ([string]::IsNullOrWhiteSpace($dir) -or -not (Test-Path -LiteralPath $dir)) { return ErrJson '请选择有效的备份目录' }
    $items = @(B $ctx 'items' @())
    $list = @()
    foreach ($x in $items) { $s = [string]$x; if ($s) { $list += $s } }
    if ($list.Count -eq 0) { return ErrJson '至少勾选一项可还原内容' }
    try {
        $flag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_reinstall_restore_cancel.flag'
        if (Test-Path -LiteralPath $flag) { Remove-Item -LiteralPath $flag -Force -ErrorAction SilentlyContinue }
    } catch { }
    $task = Start-BackgroundTask 'reinstallrestore' '一键还原' ([pscustomobject]@{ dir = [IO.Path]::GetFullPath($dir); items = @($list) })
    return OkJson $task
}

Register-Route 'POST' '/api/reinstall/restore/cancel' {
    param($ctx)
    $flag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_reinstall_restore_cancel.flag'
    try {
        [IO.File]::WriteAllText($flag, '1', $script:Utf8)
        return OkJson ([pscustomobject]@{ cancel = $true })
    } catch {
        throw ('写入取消标记失败：' + $_.Exception.Message)
    }
}
