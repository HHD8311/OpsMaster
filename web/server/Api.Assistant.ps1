# ═══════════════════════════════════════════════════════════
#  智能问答 SmartAssist · 接口（v8.3 新增，首页第二位）
#  本地知识库问答 / 教它（学习） / 反馈调权 / 待学习 / 安全动作执行
#  与 exe 端同一套知识库与匹配规则
# ═══════════════════════════════════════════════════════════

$script:AssistDir = Join-Path $script:DataDir 'assistant'
if (-not (Test-Path $script:AssistDir)) { New-Item -ItemType Directory -Force -Path $script:AssistDir | Out-Null }
$script:AssistLearned = Join-Path $script:AssistDir 'learned.json'
$script:AssistFeedback = Join-Path $script:AssistDir 'feedback.json'
$script:AssistHistory = Join-Path $script:AssistDir 'history.tsv'
$script:AssistUnmatched = Join-Path $script:AssistDir 'unmatched.tsv'

$script:AssistMods = @(
    [pscustomobject]@{ id = 'share'; name = '共享管家' },
    [pscustomobject]@{ id = 'assistant'; name = '智能问答' },
    [pscustomobject]@{ id = 'scan'; name = '扫描搭档' },
    [pscustomobject]@{ id = 'printer'; name = '打印雷达' },
    [pscustomobject]@{ id = 'usb'; name = 'USB 值守' },
    [pscustomobject]@{ id = 'net'; name = '网络管家' },
    [pscustomobject]@{ id = 'log'; name = '日志哨兵' },
    [pscustomobject]@{ id = 'repair'; name = '系统修复' },
    [pscustomobject]@{ id = 'driver'; name = '驱动备份' },
    [pscustomobject]@{ id = 'registry'; name = '注册表管理' },
    [pscustomobject]@{ id = 'folder'; name = '目录管家' },
    [pscustomobject]@{ id = 'runtime'; name = '运行库医生' },
    [pscustomobject]@{ id = 'reinstall'; name = '重装方案' }
)

# ── 内置知识库 ─────────────────────────────────────────
function New-Akb([string]$id, [string]$title, [string]$kw, [string]$answer, [string]$module, [int]$idx, [string]$moduleId, [string]$action) {
    return [pscustomobject]@{
        id = $id; title = $title; keywords = $kw; answer = $answer
        module = $module; moduleIdx = $idx; moduleId = $moduleId; action = $action
        good = 0; bad = 0; hits = 0; learned = $false
    }
}

function Get-AssistBuiltin {
    $l = New-Object System.Collections.ArrayList

    [void]$l.Add((New-Akb 'prt-offline' '打印机脱机 / 打不出来' '打印 打印机 脱机 无法打印 不打印 队列 卡住 不响应' `
        "1) 打开「打印雷达」，看本机打印机是不是显示「脱机 / 暂停」。`r`n2) 右键把它设为默认打印机，并在属性里取消「脱机使用打印机」。`r`n3) 队列里卡着旧任务的话，点下面的「重启打印后台服务」，任务会一起清掉。`r`n4) 网络打印机：确认打印机 IP 能 ping 通；USB 打印机换一个 USB 口再试。`r`n5) 还是不行：到「打印雷达」重新安装一次驱动。" `
        '打印雷达' 3 'printer' 'restart_spooler'))

    [void]$l.Add((New-Akb 'prt-add' '添加网络打印机 / 找不到打印机' '添加 安装 网络打印机 共享打印机 搜索不到 找不到 添加打印机' `
        "1) 先确认打印机已经开机并接在同一局域网，能 ping 到它的 IP。`r`n2) 打开「打印雷达」→「局域网发现」，扫描出设备后直接点安装。`r`n3) 只知道 IP 时，用「安装打印机（网络）」填 IP，程序会自动识别型号并匹配驱动。`r`n4) 共享打印机：在「共享管家」里找到那台共享打印机，双击连接。`r`n5) 驱动装不上时先看「运行库医生」，缺 VC++ / .NET 会导致驱动安装失败。" `
        '打印雷达' 3 'printer' ''))

    [void]$l.Add((New-Akb 'prt-driver' '打印机驱动装不上 / 型号识别不到' '驱动 打印 装不上 安装失败 型号 驱动包 inf 不匹配' `
        "1) 「打印雷达」支持两种驱动来源：系统已安装的本机驱动、本地 INF 驱动包。`r`n2) 先试系统驱动库；没有对应型号时，把厂商驱动解压到本地文件夹，选「本地 INF 驱动包」加载。`r`n3) 打印机是 USB 的，用「添加 USB 打印机」窗口，勾选驱动来源后再装。`r`n4) 报「无法安装驱动 / 拒绝访问」：用管理员身份运行，或先到「运行库医生」补 VC++ 运行库。`r`n5) 装完仍不出现在列表里：到「日志哨兵」看 PrintService 相关错误。" `
        '打印雷达' 3 'printer' ''))

    [void]$l.Add((New-Akb 'prt-queue' '打印队列卡住 / 任务删不掉' '队列 卡住 删不掉 一直 正在打印 卡死 打印任务' `
        "1) 打印任务删不掉一般是 Spooler 卡住，不是任务本身的问题。`r`n2) 直接点下面「重启打印后台服务」，会清空队列并恢复服务。`r`n3) 想手动清：停止 Print Spooler 服务 → 清空 C:\Windows\System32\spool\PRINTERS → 再启动服务。`r`n4) 反复卡住：换驱动（优先厂商原版驱动），或用「打印雷达」重装。" `
        '打印雷达' 3 'printer' 'restart_spooler'))

    [void]$l.Add((New-Akb 'prt-usb' 'USB 打印机识别不到 / 装不上' 'usb 打印机 无法识别 添加 usb打印机 不识别' `
        "1) 换一个 USB 口（优先主板后置口），换线排除线材问题。`r`n2) 打开「打印雷达」→「添加 USB 打印机」，选中设备后按向导装驱动。`r`n3) 设备管理器里出现黄色感叹号：先到「驱动备份」导出/还原驱动，或用厂商驱动包安装。`r`n4) 被禁用的情况：到「USB 值守」看端口策略与白名单。" `
        '打印雷达' 3 'printer' ''))

    [void]$l.Add((New-Akb 'shr-access' '共享文件夹别人访问不了' '共享 文件夹 访问不了 打不开 看不到 网上邻居 局域网' `
        "1) 「共享管家」里看共享是否还在、共享名是否带 `$（隐藏共享别人看不到）。`r`n2) 看「连接会话」有没有对方在连；权限里至少给「读取」。`r`n3) 对方用 \\本机IP\共享名 直接访问，先确认能 ping 通。`r`n4) 防火墙要放行「文件和打印机共享」，网络类型设为「专用网络」。`r`n5) 提示凭据错误：在对方电脑上清掉旧的网络凭据再连。" `
        '共享管家' 0 'share' ''))

    [void]$l.Add((New-Akb 'shr-perm' '共享提示没有权限 / 拒绝访问' '权限 拒绝访问 没有权限 访问不了 共享 用户组' `
        "1) 「共享管家」→ 共享属性 → 权限，确认对应账号有读取/更改权限。`r`n2) 共享权限和 NTFS 权限要同时放开：只开共享权限、NTFS 拒绝一样进不去。`r`n3) 账号问题：到「用户管理」把账号加入 Users 组，或直接用共享账号登录。`r`n4) 域环境确认电脑在域内、时间同步正常（差 5 分钟以上会认证失败）。" `
        '共享管家' 0 'share' ''))

    [void]$l.Add((New-Akb 'shr-printer' '共享打印机连不上' '共享打印机 连接 连不上 添加 共享 打印' `
        "1) 在「共享管家」确认打印机仍处于共享状态。`r`n2) 对方用 \\本机IP 打开共享列表，双击打印机连接。`r`n3) 提示驱动不匹配：在对方电脑上先装同型号驱动，再连接。`r`n4) 本机睡眠/关机后共享会断，检查电源计划。`r`n5) 还是不行就到「打印雷达」用 IP 方式直连安装。" `
        '共享管家' 0 'share' ''))

    [void]$l.Add((New-Akb 'shr-map' '映射网络驱动器' '映射 网络驱动器 盘符 z盘 连接 断开 共享盘' `
        "1) 「共享管家」→「映射驱动器」，填 \\服务器\共享名 和盘符。`r`n2) 运行方式可选「当前用户」或「管理员」，按需要选；管理员映射的盘普通窗口可能看不到。`r`n3) 勾选「登录时重新连接」可开机自动挂载。`r`n4) 断不开/删不掉：先断开再删，或用 net use /delete 清理。" `
        '共享管家' 0 'share' ''))

    [void]$l.Add((New-Akb 'shr-user' '新建用户 / 改密码 / 加用户组' '用户 账户 密码 新建 重置 管理员 用户组 users' `
        "1) 「共享管家」→「用户管理」，可新建用户、重置密码、启用/禁用账号。`r`n2) 新建用户默认加入 Users 组；需要管理权限再单独加到 Administrators。`r`n3) 也可新建用户组，再把用户分配进去。`r`n4) STC 账户创建/重置后程序会自动校验并补进 Users 组。`r`n5) 改完立即生效，不需要重启电脑。" `
        '共享管家' 0 'share' ''))

    [void]$l.Add((New-Akb 'scan-pc' '扫描仪扫描不到电脑 / 扫描到 PC 失败' '扫描 扫描仪 扫描到pc 扫描到电脑 smb ftp 文件夹' `
        "1) 确认扫描仪和电脑在同一网段，能 ping 通扫描仪 IP。`r`n2) 打开「扫描搭档」，选设备 →「扫描到 PC」，按向导配置共享目录与账号。`r`n3) 扫描仪端要填对：电脑 IP、共享名、账号密码、SMB 版本。`r`n4) 共享目录权限要给到扫描仪用的账号（读取+写入）。`r`n5) 老设备只支持 SMB1 时，需要单独开启 SMB1 支持（有安全风险，尽量用新设备）。" `
        '扫描搭档' 2 'scan' ''))

    [void]$l.Add((New-Akb 'scan-reg' '扫描仪注册 / 一键配置' '扫描仪 注册 配置 设备 一键 扫描搭档' `
        "1) 「扫描搭档」可以自动发现局域网扫描仪并注册到本机。`r`n2) 选中设备后点「一键配置」，程序会建共享目录、建账号、写设备配置。`r`n3) 配置完在扫描仪面板上选「扫描到 PC/文件夹」测试一次。`r`n4) 失败时看窗口里的日志，多数是账号密码或共享权限不对。" `
        '扫描搭档' 2 'scan' ''))

    [void]$l.Add((New-Akb 'usb-nodev' 'U 盘 / USB 设备插上没反应' 'usb u盘 无法识别 不识别 插入 没反应 读不出来' `
        "1) 换 USB 口和线，优先主板后置口；换一台电脑试，排除 U 盘本身坏了。`r`n2) 打开「USB 值守」看端口设备列表，插入时有没有新设备出现。`r`n3) 设备管理器有黄色感叹号 → 驱动问题，到「驱动备份」还原或用厂商驱动。`r`n4) 完全没反应：可能被策略禁用，到「USB 值守」检查端口禁用与白名单。`r`n5) 能识别但不出盘符：到「磁盘管理」看是否需要分配盘符。" `
        'USB 值守' 4 'usb' ''))

    [void]$l.Add((New-Akb 'usb-eject' 'U 盘无法安全弹出 / 被占用' '弹出 安全移除 占用 无法弹出 u盘' `
        "1) 关掉正在读写 U 盘的程序（资源管理器窗口、播放器、同步工具）。`r`n2) 「USB 值守」里选设备点「安全移除」，程序会先释放占用再弹出。`r`n3) 还提示占用：注销当前用户再弹，或关机后拔。`r`n4) 千万不要直接拔，容易损坏分区表。" `
        'USB 值守' 4 'usb' ''))

    [void]$l.Add((New-Akb 'usb-block' 'USB 存储被禁用 / 白名单' '禁用 usb 存储 权限 策略 白名单 只允许' `
        "1) 「USB 值守」可以查看当前 USB 存储策略与白名单。`r`n2) 需要只允许指定 U 盘：把设备加入白名单，其余拒绝。`r`n3) 解除禁用后重新插拔设备生效。`r`n4) 域环境可能被组策略强制覆盖，需在域控上调整。" `
        'USB 值守' 4 'usb' ''))

    [void]$l.Add((New-Akb 'net-nonet' '上不了网 / 网页打不开' '上网 断网 网页打不开 没网 网络 连接 网站' `
        "1) 先看右下角网络图标：红叉 = 网线/网卡问题，黄色感叹号 = 能连不能上网。`r`n2) 能上 QQ 打不开网页：点下面「刷新 DNS 缓存」，再换浏览器试。`r`n3) 「网络管家」里检查 IP、网关、DNS 是否正确（网关一般 192.168.x.1）。`r`n4) ping 网关通、ping 外网不通 → 路由器/上级网络问题。`r`n5) 都不行：点「重置网络协议栈」，重启电脑后再试。" `
        '网络管家' 5 'net' 'flush_dns'))

    [void]$l.Add((New-Akb 'net-dns' 'DNS 解析失败 / 域名打不开' 'dns 解析 域名 打不开 网站 hosts 解析失败' `
        "1) 先刷新 DNS 缓存（下面按钮直接执行）。`r`n2) 「网络管家」把 DNS 改成 223.5.5.5 / 119.29.29.29 再测。`r`n3) 检查 hosts 里有没有把域名指到错误 IP（「网络管家」→ hosts）。`r`n4) nslookup 域名 看解析结果是否符合预期。`r`n5) 只有个别网站打不开，多半是 hosts 或代理设置问题。" `
        '网络管家' 5 'net' 'flush_dns'))

    [void]$l.Add((New-Akb 'net-hosts' '修改 hosts / 屏蔽网站' 'hosts 修改 域名 解析 屏蔽 映射' `
        "1) 「网络管家」→「hosts」可以直接编辑，保存前会自动备份。`r`n2) 格式：IP 在前、域名在后，一行一条，例如 192.168.1.10 nas.local。`r`n3) 改完执行 ipconfig /flushdns 立即生效。`r`n4) 想屏蔽某站：把它指到 0.0.0.0。`r`n5) 改坏了用「hosts 备份」一键还原。" `
        '网络管家' 5 'net' 'flush_dns'))

    [void]$l.Add((New-Akb 'net-ip' 'IP 地址冲突 / IP 设置' 'ip 地址 冲突 dhcp 静态 网关 子网掩码 设置' `
        "1) 「网络管家」→「IP 配置」查看当前 IP、网关、DNS。`r`n2) 冲突提示：改成自动获取（DHCP），或换一个没人用的静态 IP。`r`n3) 静态 IP 要同网段、网关正确、子网掩码一致。`r`n4) 改完禁用再启用网卡，或重启生效。`r`n5) 需要批量配置时用「网络管家」的配置导入导出。" `
        '网络管家' 5 'net' ''))

    [void]$l.Add((New-Akb 'net-wifi' 'WiFi 连不上 / 信号差' 'wifi 无线 信号 连不上 密码 热点 无线网络' `
        "1) 「网络管家」→「无线网络」查看可用热点与信号强度。`r`n2) 忘记网络后重连，排除保存的旧密码问题。`r`n3) 只有本机连不上：更新无线网卡驱动（「驱动备份」可还原）。`r`n4) 信号弱：换 5G/2.4G 频段，避开干扰、缩短距离。`r`n5) 公司网络可能需要认证页面，先用浏览器打开任意 http 网站触发。" `
        '网络管家' 5 'net' ''))

    [void]$l.Add((New-Akb 'sys-bsod' '电脑蓝屏 / 自动重启' '蓝屏 死机 重启 崩溃 bsod 0x 自动重启' `
        "1) 先别急着重装：打开「日志哨兵」，筛选「系统」日志里的 Critical / Error，找蓝屏前后的记录。`r`n2) 记下蓝屏代码（如 0x0000007B、0x000000D1），代码指向的通常是驱动或内存。`r`n3) 最近装过驱动/更新？回退驱动或卸载更新。`r`n4) 内存条接触不良：关机断电后重插内存，或跑一次内存诊断。`r`n5) 系统文件损坏：到「系统修复」跑 SFC / DISM。" `
        '日志哨兵' 6 'log' ''))

    [void]$l.Add((New-Akb 'sys-slow' '电脑卡顿 / 开机慢' '卡 慢 卡顿 开机 启动 性能 反应慢' `
        "1) 先看任务管理器 CPU/内存/磁盘占用，找出占用最高的程序。`r`n2) 「目录管家」清理临时文件与缓存（下面按钮可直接清）。`r`n3) 关掉不必要的开机启动项（「系统修复」→ 启动项）。`r`n4) C 盘空间低于 15% 会明显变慢，先把桌面/下载迁走。`r`n5) 机械硬盘做系统盘的话，换 SSD 提升最明显。" `
        '目录管家' 10 'folder' 'clean_temp'))

    [void]$l.Add((New-Akb 'sys-cdisk' 'C 盘空间不足' 'c盘 空间 不足 满了 磁盘 红色 容量' `
        "1) 「目录管家」→「空间分析」看哪些目录最占地方。`r`n2) 先清缓存与临时文件（下面按钮直接清）。`r`n3) 「大文件」按大小排序，删掉不用的镜像/安装包。`r`n4) 桌面、文档、下载可整目录迁到 D 盘（自动建 Junction，程序无感）。`r`n5) 微信/QQ 聊天文件单独迁走，往往能腾出几十 GB。" `
        '目录管家' 10 'folder' 'clean_temp'))

    [void]$l.Add((New-Akb 'rt-0xc000007b' '程序报 0xc000007b 无法启动' '0xc000007b 无法启动 应用程序 错误 缺少 运行库' `
        "1) 0xc000007b 基本是位数不匹配：32 位程序加载了 64 位 DLL（或相反），或者 DirectX/VC++ 运行库损坏。`r`n2) 「运行库医生」→「缺失依赖诊断」，选中这个 exe，看缺哪些 DLL、程序是 32 位还是 64 位。`r`n3) 按提示装对应位数的 VC++ 运行库（x64 和 x86 都装最省事）。`r`n4) 还报错：装 DirectX 最终用户运行库，再重启。`r`n5) 程序目录里有同名旧 DLL 时，删掉旧的再启动。" `
        '运行库医生' 11 'runtime' ''))

    [void]$l.Add((New-Akb 'rt-dll' '提示找不到 xxx.dll' 'dll 找不到 缺少 丢失 msvcp vcruntime vcruntime140 api-ms-win' `
        "1) 先确认缺的是哪个 DLL，不同 DLL 对应不同运行库。`r`n2) msvcp140 / vcruntime140 / vcruntime140_1 → 装 VC++ 2015-2022（x64 + x86）。`r`n3) msvcp120 / msvcr120 → VC++ 2013；msvcp110 → VC++ 2012。`r`n4) api-ms-win-crt-*.dll → 通用 C 运行库，Win7/8 装 KB2999226，Win10 以上用 SFC/DISM 修。`r`n5) 「运行库医生」有官方下载入口和一键修复，按提示走即可。" `
        '运行库医生' 11 'runtime' ''))

    [void]$l.Add((New-Akb 'rt-dotnet' '.NET Framework 初始化错误' 'net framework 初始化 错误 0x800 组件 损坏' `
        "1) 「运行库医生」看 .NET 2.0/3.5/4.x 是否齐全。`r`n2) 用「一键修复」里的 DISM /RestoreHealth 修组件存储。`r`n3) 再装一次 .NET Framework 4.8（覆盖安装可修复）。`r`n4) 老软件要 .NET 3.5：在「运行库医生」→「一键修复」里启用 .NET 3.5。`r`n5) 仍失败：到「日志哨兵」看 .NET Runtime 错误详情。" `
        '运行库医生' 11 'runtime' ''))

    [void]$l.Add((New-Akb 'rt-directx' '缺少 d3dx9 / xinput1_3 等 DirectX 组件' 'directx d3dx9 xinput 游戏 缺少 directx9' `
        "1) 这是 DirectX 9 遗留组件，Win10/11 默认不再自带。`r`n2) 装「DirectX 最终用户运行库」（dxwebsetup / directx_Jun2010_redist）。`r`n3) 「运行库医生」的修复方案里有对应安装项，勾选后一键修复。`r`n4) 装完重启程序再测。`r`n5) 注意别从第三方站点下 DLL 直接丢进系统目录，容易引入病毒。" `
        '运行库医生' 11 'runtime' ''))

    [void]$l.Add((New-Akb 'rep-sfc' '系统文件损坏 / SFC 修复' 'sfc 系统文件 损坏 修复 dism scannow' `
        "1) 「系统修复」里有一键 SFC 扫描（sfc /scannow），耗时约 10-30 分钟。`r`n2) SFC 修不好时先跑 DISM /Online /Cleanup-Image /RestoreHealth，再跑 SFC。`r`n3) 修复期间不要断电，日志在 CBS.log。`r`n4) 反复损坏：检查硬盘健康（SMART）与内存。`r`n5) 修复完重启一次再验证。" `
        '系统修复' 7 'repair' ''))

    [void]$l.Add((New-Akb 'rep-update' 'Windows 更新失败' '更新 update 失败 补丁 0x800 安装不上' `
        "1) 先跑「系统修复」里的更新组件修复（重置 SoftwareDistribution / catroot2）。`r`n2) 确认 C 盘有足够空间（至少 8 GB）。`r`n3) 时间/时区不对也会导致更新失败。`r`n4) 公司网络走 WSUS 时，需联系管理员放行。`r`n5) 记录错误码，可在「日志哨兵」里搜到对应组件日志。" `
        '系统修复' 7 'repair' ''))

    [void]$l.Add((New-Akb 'rep-netreset' '网络重置 / 修复网络组件' '重置 网络 netsh winsock 修复 网络组件' `
        "1) 「系统修复」里有网络重置项，等价于 netsh winsock reset + int ip reset。`r`n2) 也可以点下面「重置网络协议栈」直接执行。`r`n3) 执行后需要重启电脑才完全生效。`r`n4) 重置会清掉代理与自定义 DNS，记好原配置。`r`n5) 重置后仍不行，检查网卡驱动与路由器。" `
        '系统修复' 7 'repair' 'net_reset'))

    [void]$l.Add((New-Akb 'rep-icon' '桌面图标 / 快捷方式异常' '图标 快捷方式 白图标 丢失 桌面 desktop.ini 箭头' `
        "1) 白图标：先重启资源管理器（下面按钮可执行），再清图标缓存。`r`n2) 「系统修复」→「桌面/快捷方式/图标」有 desktop.ini 修复、失效快捷方式归档、图标丢失修复。`r`n3) 快捷方式打不开：右键属性看目标路径是否还存在。`r`n4) 桌面文件不见了：检查是否被「目录管家」迁到了其他盘（看迁移记录）。`r`n5) 图标缓存重建后需要重新登录才完全生效。" `
        '系统修复' 7 'repair' 'restart_explorer'))

    [void]$l.Add((New-Akb 'drv-backup' '驱动备份 / 重装系统前导出驱动' '驱动 备份 还原 导出 重装系统 网卡 驱动包' `
        "1) 重装系统前：打开「驱动备份」→ 导出全部驱动到 U 盘或 D 盘。`r`n2) 重装后：同一界面「还原安装」，按目录批量装回。`r`n3) 只备份关键驱动（网卡/存储/芯片组）也能救急。`r`n4) 导出的驱动可作为「打印雷达」的本地驱动包来源。`r`n5) 备份包建议保留两份，别只放 C 盘。" `
        '驱动备份' 8 'driver' ''))

    [void]$l.Add((New-Akb 'drv-yellow' '设备管理器黄色感叹号' '感叹号 设备 驱动 未安装 未知设备 黄色' `
        "1) 先点下面「打开设备管理器」，看是哪个设备、错误代码是多少。`r`n2) 代码 28 = 没装驱动：右键更新驱动，或到「驱动备份」还原。`r`n3) 代码 10/43 = 设备启动失败：换口/换线/断电重插，再更新驱动。`r`n4) 未知设备可先装芯片组驱动，很多「未知设备」就消失了。`r`n5) 打印机/扫描仪类问题回「打印雷达」「扫描搭档」处理。" `
        '驱动备份' 8 'driver' 'open_devmgr'))

    [void]$l.Add((New-Akb 'reg-backup' '注册表误删 / 备份还原' '注册表 误删 还原 备份 导入 导出 reg' `
        "1) 「注册表管理」写操作前会自动备份，先看「备份」列表找到改动前的那一份。`r`n2) 选中备份点还原，程序会先再备份一次当前状态。`r`n3) 也可以导出 .reg 手动导入。`r`n4) 不确定的键不要直接删，先导出留底。`r`n5) 系统起不来时只能进 PE 用注册表编辑器恢复。" `
        '注册表管理' 9 'registry' ''))

    [void]$l.Add((New-Akb 'reg-startup' '开机启动项太多 / 自启动管理' '启动项 开机启动 自启 慢 msconfig run' `
        "1) 「注册表管理」可查看 Run / RunOnce 下的自启动项。`r`n2) 不确定用途的先禁用而不是删除，观察几天没问题再删。`r`n3) 任务计划里的自启在「系统修复」里也能看。`r`n4) 安全软件、输入法、云盘客户端是常见「拖慢开机」的元凶。`r`n5) 改完重启验证开机时间。" `
        '注册表管理' 9 'registry' ''))

    [void]$l.Add((New-Akb 'fld-move' '把桌面 / 文档 / 下载搬到 D 盘' '桌面 文档 下载 搬到 迁移 d盘 目录 空间 用户目录' `
        "1) 「目录管家」→「用户目录」，勾选要迁的目录（默认桌面/文档/下载）。`r`n2) 选目标位置（如 D:\Users\你的名字），方式选「改注册表 + 建链接」最稳。`r`n3) 程序会先统计大小、做空间预检，再复制、校验、改注册表、建 Junction。`r`n4) 迁移记录里可以一键回滚。`r`n5) 迁移前关掉正在使用这些目录的程序（微信、IDE 等）。" `
        '目录管家' 10 'folder' ''))

    [void]$l.Add((New-Akb 'fld-wechat' '微信 / QQ 文件太占空间' '微信 qq 文件 缓存 占空间 聊天记录 wechat tencent' `
        "1) 「目录管家」→「应用数据」能看到微信/QQ/浏览器数据目录及占用大小。`r`n2) 微信文件可整体迁到 D 盘，程序仍按原路径访问（Junction）。`r`n3) 微信自带「存储空间管理」也能清聊天文件，两边结合最省事。`r`n4) 迁移前退出微信/QQ，否则文件占用会导致复制失败。`r`n5) 清缓存不会删聊天记录，删聊天文件才会。" `
        '目录管家' 10 'folder' ''))

    [void]$l.Add((New-Akb 'fld-clean' '清理垃圾 / 缓存 / 临时文件' '垃圾 清理 缓存 temp 临时 磁盘 空间' `
        "1) 点下面「清理临时文件」先清当前用户临时目录。`r`n2) 「目录管家」→「缓存清理」可清浏览器缓存、缩略图、Windows 更新缓存等。`r`n3) 删除走回收站，误删可还原。`r`n4) 想更彻底用「打开磁盘清理」清系统更新残留。`r`n5) 清理前保存好正在编辑的文档。" `
        '目录管家' 10 'folder' 'clean_temp'))

    [void]$l.Add((New-Akb 'log-view' '查看系统错误日志' '日志 错误 事件 查看 诊断 蓝屏记录 事件查看器' `
        "1) 「日志哨兵」会采集系统/应用日志并按严重级别归类。`r`n2) 按时间倒序看 Critical / Error，蓝屏前后通常有驱动或硬件报错。`r`n3) 可按来源筛选（如 PrintService、Disk、WHEA）。`r`n4) 右侧会给常见错误的修复建议。`r`n5) 需要给同事/厂商看时，导出报告即可。" `
        '日志哨兵' 6 'log' ''))

    [void]$l.Add((New-Akb 'log-report' '生成日志报告 / 导出诊断' '日志 报告 导出 采集 分析 诊断报告' `
        "1) 「日志哨兵」→「采集日志」，选时间范围后开始采集。`r`n2) 采集完点「导出报告」，会生成带错误摘要的 HTML/TXT。`r`n3) 报告可直接发给厂商或留档。`r`n4) 采集较慢时会在后台执行，界面不卡。`r`n5) 敏感信息（用户名/路径）导出前留意一下。" `
        '日志哨兵' 6 'log' ''))

    [void]$l.Add((New-Akb 'chk-checkup' '一键体检 / 全面检查' '体检 检查 全面 系统 健康 状态 一键' `
        "1) 首页「运维工具」里的「一键体检」会检查 9 大模块的关键项（共 19 项）。`r`n2) 也可以直接在这里问「体检一下」，我会实时读取磁盘、内存、打印机、服务状态给结论。`r`n3) 体检发现问题时，按建议进对应模块处理。`r`n4) 体检报告可导出留档。`r`n5) 建议每月至少跑一次。" `
        '' -1 '' ''))

    [void]$l.Add((New-Akb 'adm-admin' '为什么有些操作需要管理员权限' '管理员 权限 提权 为什么 需要 权限不足' `
        "1) 重启服务、重置网络、改系统目录、装驱动都属于系统级操作，普通权限会被拒绝。`r`n2) 程序会在需要时提示提权，确认后以管理员身份重新执行。`r`n3) 想省事：右键程序「以管理员身份运行」。`r`n4) 公司电脑若被策略限制，需要联系 IT 分配权限。`r`n5) 普通查询类功能不需要管理员。" `
        '' -1 '' ''))

    [void]$l.Add((New-Akb 'net-fw' '共享 / 打印被防火墙拦截' '防火墙 端口 445 共享 访问 被拦 拦截' `
        "1) 控制面板 → Windows Defender 防火墙 → 允许应用通过防火墙，勾选「文件和打印机共享」。`r`n2) 网络类型设为「专用网络」，公用网络默认限制更严。`r`n3) 第三方安全软件（360/火绒）也有网络防护，先临时关闭测试。`r`n4) 只放行必要端口：445（SMB）、139、9100（打印）。`r`n5) 改完在对方电脑重新访问验证。" `
        '网络管家' 5 'net' ''))

    [void]$l.Add((New-Akb 'prt-scan' '一体机扫描 / 打印都不正常' '一体机 扫描 打印 不正常 扫描不到 多功能' `
        "1) 先确认打印是否正常：不正常先按「打印机脱机/打不出来」处理。`r`n2) 扫描走「扫描搭档」，配置扫描到 PC 的共享目录。`r`n3) 一体机固件版本过旧也会导致 SMB 扫描失败，能升级就升级。`r`n4) 网络型一体机建议固定 IP，避免 DHCP 换地址后失效。`r`n5) 驱动尽量用厂商完整包，不要只用系统自带通用驱动。" `
        '扫描搭档' 2 'scan' ''))

    [void]$l.Add((New-Akb 'sys-restart' '什么时候该重启电脑' '重启 需要重启 生效 重启电脑' `
        "1) 装完驱动、改完网络协议栈、系统更新后都建议重启一次。`r`n2) 内存占用高、句柄泄漏（开机超过 7 天）也建议重启。`r`n3) 重启前保存工作，本程序不会自动重启电脑。`r`n4) 只想重启资源管理器：用「重启资源管理器」动作即可。`r`n5) 频繁需要重启才能恢复正常，说明有软件在泄漏资源，查日志定位。" `
        '' -1 '' ''))

    return $l
}

# ── 可执行动作（与 exe 端一致，只放安全项）────────────────
$script:AssistActions = @(
    [pscustomobject]@{
        id = 'restart_spooler'; name = '重启打印后台服务'; admin = $true
        desc = '清掉卡死的打印任务，恢复打印机响应'
        confirm = '将重启 Print Spooler 服务，正在打印的任务会被清空。继续？'
        script = "Stop-Service Spooler -Force -ErrorAction SilentlyContinue; Get-Process spoolsv -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 800; Start-Service Spooler -ErrorAction SilentlyContinue; Start-Sleep -Milliseconds 500; 'Spooler 状态：' + (Get-Service Spooler).Status"
    },
    [pscustomobject]@{
        id = 'clean_temp'; name = '清理临时文件'; admin = $false
        desc = '清理当前用户临时目录（占用中的文件自动跳过）'
        confirm = '将清理当前用户的临时文件（%TEMP%），正在使用的文件会自动跳过。继续？'
        script = "`$t=`$env:TEMP; `$n=0; `$sz=0; Get-ChildItem -LiteralPath `$t -Force -ErrorAction SilentlyContinue | ForEach-Object { `$p=`$_.FullName; `$s=0; if(`$_.PSIsContainer){ `$s=(Get-ChildItem -LiteralPath `$p -Recurse -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum } else { `$s=`$_.Length }; Remove-Item -LiteralPath `$p -Recurse -Force -ErrorAction SilentlyContinue; if(-not (Test-Path -LiteralPath `$p)){ `$n++; `$sz+=[double]`$s } }; '已清理 ' + `$n + ' 项，释放 ' + [math]::Round(`$sz/1MB,1) + ' MB'"
    },
    [pscustomobject]@{
        id = 'flush_dns'; name = '刷新 DNS 缓存'; admin = $false
        desc = '解决能上 QQ 打不开网页、域名解析异常'
        confirm = '将执行 ipconfig /flushdns 清空本机 DNS 缓存。继续？'
        script = "ipconfig /flushdns | Out-String; 'DNS 缓存已刷新'"
    },
    [pscustomobject]@{
        id = 'restart_explorer'; name = '重启资源管理器'; admin = $false
        desc = '任务栏 / 桌面卡死、图标不刷新时用'
        confirm = '将重启资源管理器，桌面和任务栏会闪一下。继续？'
        script = "Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue; Start-Sleep -Seconds 2; if(-not (Get-Process explorer -ErrorAction SilentlyContinue)){ Start-Process explorer.exe }; '资源管理器已重启'"
    },
    [pscustomobject]@{
        id = 'net_reset'; name = '重置网络协议栈'; admin = $true
        desc = '重置 Winsock 与 IP，修复「连上但上不了网」'
        confirm = '将重置 Winsock 与 TCP/IP 协议栈，需要重启电脑后完全生效。继续？'
        script = "netsh winsock reset | Out-String; netsh int ip reset | Out-String; ipconfig /flushdns | Out-String; '已重置，重启电脑后生效'"
    },
    [pscustomobject]@{
        id = 'open_cleanmgr'; name = '打开磁盘清理'; admin = $false
        desc = '调用系统磁盘清理工具，可清 Windows 更新缓存'
        confirm = ''
        script = "Start-Process cleanmgr.exe -ArgumentList '/d C:'; '已打开磁盘清理'"
    },
    [pscustomobject]@{
        id = 'open_devmgr'; name = '打开设备管理器'; admin = $false
        desc = '查看黄色感叹号的驱动问题'
        confirm = ''
        script = "Start-Process devmgmt.msc; '已打开设备管理器'"
    }
)

# ── 数据读写 ───────────────────────────────────────────
function Read-AssistJson([string]$path, $default) {
    if (-not (Test-Path -LiteralPath $path)) { return $default }
    try { return ([IO.File]::ReadAllText($path, $script:Utf8) | ConvertFrom-Json) } catch { return $default }
}

function Write-AssistJson([string]$path, $obj) {
    [IO.File]::WriteAllText($path, (ConvertTo-JsonSafe $obj), $script:Utf8)
}

function Get-AssistLearned {
    $raw = Read-AssistJson $script:AssistLearned @()
    $list = New-Object System.Collections.ArrayList
    foreach ($e in @($raw)) {
        if ($null -eq $e -or -not $e.title) { continue }
        [void]$list.Add([pscustomobject]@{
            id = [string]$e.id; title = [string]$e.title; keywords = [string]$e.keywords; answer = [string]$e.answer
            module = [string]$e.module; moduleIdx = [int]$e.moduleIdx; moduleId = [string]$e.moduleId; action = [string]$e.action
            good = 0; bad = 0; hits = 0; learned = $true
        })
    }
    return ,$list
}

function Get-AssistAll {
    $all = New-Object System.Collections.ArrayList
    foreach ($e in (Get-AssistBuiltin)) { [void]$all.Add($e) }
    $fb = Read-AssistJson $script:AssistFeedback @{}
    $hits = @{}
    if (Test-Path -LiteralPath $script:AssistHistory) {
        foreach ($ln in [IO.File]::ReadAllLines($script:AssistHistory, $script:Utf8)) {
            $p = $ln -split "`t"
            if ($p.Count -ge 4 -and $p[3]) {
                if ($hits.ContainsKey($p[3])) { $hits[$p[3]] = $hits[$p[3]] + 1 } else { $hits[$p[3]] = 1 }
            }
        }
    }
    foreach ($e in (Get-AssistLearned)) { [void]$all.Add($e) }
    foreach ($e in $all) {
        if ($fb -and -not ($fb -is [System.Collections.IDictionary]) -and $fb.PSObject.Properties[$e.id]) {
            $f = $fb.PSObject.Properties[$e.id].Value
            if ($f) { $e.good = [int]$f.good; $e.bad = [int]$f.bad }
        }
        if ($hits.ContainsKey($e.id)) { $e.hits = $hits[$e.id] }
    }
    return $all
}

function Save-AssistLearned($list) {
    $arr = @()
    foreach ($e in $list) {
        if (-not $e.learned) { continue }
        $arr += [pscustomobject]@{
            id = $e.id; title = $e.title; keywords = $e.keywords; answer = $e.answer
            module = $e.module; moduleIdx = $e.moduleIdx; moduleId = $e.moduleId; action = $e.action
        }
    }
    Write-AssistJson $script:AssistLearned @($arr)
}

function Get-AssistFeedbackMap {
    $fb = Read-AssistJson $script:AssistFeedback @{}
    if ($null -eq $fb -or ($fb -is [System.Collections.IDictionary])) { return @{} }
    $map = @{}
    foreach ($p in $fb.PSObject.Properties) { $map[$p.Name] = [pscustomobject]@{ good = [int]$p.Value.good; bad = [int]$p.Value.bad } }
    return $map
}

# ── 匹配算法（与 exe 端同一套规则）──────────────────────
$script:AkbSyn = @(
    @('打不出来', '打印'), @('打印不了', '打印'), @('不能打印', '打印'), @('打印失败', '打印'),
    @('无法打印', '打印'), @('不打印', '打印'), @('打印不出', '打印'),
    @('连不上', '连接'), @('连接不上', '连接'), @('链接不上', '连接'), @('掉线', '断网'),
    @('上不了网', '上网'), @('没网', '上网'), @('断网', '上网'), @('无法上网', '上网'),
    @('优盘', 'u盘'), @('usb设备', 'usb'),
    @('卡死', '卡'), @('卡住', '卡'), @('卡顿', '卡'), @('很卡', '卡'), @('变慢', '慢'),
    @('蓝屏重启', '蓝屏'), @('死机', '蓝屏'), @('崩溃', '蓝屏'),
    @('系统盘', 'c盘'), @('满了', '空间'), @('没空间', '空间'), @('不足', '空间'),
    @('缺失', '缺少'), @('丢失', '缺少'), @('找不到', '缺少'), @('没有找到', '缺少'),
    @('安装失败', '装不上'), @('装不了', '装不上'), @('安装不了', '装不上'),
    @('白图标', '图标'), @('快捷方式失效', '快捷方式'),
    @('连不上网', '上网'), @('网卡', '网络'), @('无法访问', '访问不了'),
    @('没有权限', '权限'), @('拒绝访问', '权限'), @('打不开', '访问不了'),
    @('网页', '网站'), @('上网慢', '慢')
)

function Get-AkbNorm([string]$s) {
    if ([string]::IsNullOrEmpty($s)) { return '' }
    $t = $s.ToLower()
    $t = [regex]::Replace($t, '[^a-z0-9\u4e00-\u9fff]', '')
    foreach ($pair in $script:AkbSyn) {
        if ($t.Contains($pair[0])) { $t = $t.Replace($pair[0], $pair[1]) }
    }
    return $t
}

function Get-AkbBigram([string]$a, [string]$b) {
    if ($a.Length -lt 2 -or $b.Length -lt 2) { return 0 }
    $n = 0
    for ($i = 0; $i -le $b.Length - 2; $i++) {
        $g = $b.Substring($i, 2)
        if ($a.Contains($g)) { $n++ }
        if ($n -ge 6) { break }
    }
    return $n
}

function Get-AkbScore($e, [string]$norm) {
    $s = 0
    $seen = @{}
    foreach ($kw in ($e.keywords -split '[\s,，、;；]+')) {
        if (-not $kw) { continue }
        $k = Get-AkbNorm $kw
        if (-not $k -or $seen.ContainsKey($k)) { continue }
        $seen[$k] = 1
        if ($norm.Contains($k)) {
            $s += 6 + [Math]::Min(8, $k.Length)
            if ($norm -eq $k) { $s += 10 }
        }
    }
    $ov = Get-AkbBigram $norm (Get-AkbNorm $e.title)
    if ($ov -gt 0) { $s += [Math]::Min(9, $ov * 2) }
    $fb = [int]$e.good - [int]$e.bad
    if ($fb -gt 6) { $fb = 6 }
    if ($fb -lt -6) { $fb = -6 }
    $s += $fb
    if ($e.learned) { $s += 3 }
    if ($s -lt 0) { $s = 0 }
    return $s
}

function Test-AssistCheckupIntent([string]$q) {
    $s = Get-AkbNorm $q
    if ($s.Contains('体检')) { return $true }
    if ($s.Contains('健康') -and $s.Contains('检查')) { return $true }
    if ($s.Contains('电脑') -and ($s.Contains('怎么样') -or $s.Contains('状态'))) { return $true }
    if ($s.Contains('系统') -and ($s.Contains('状态') -or $s.Contains('概况'))) { return $true }
    return $false
}

# ── 实时体检 ───────────────────────────────────────────
function Get-AssistCheckup {
    $lines = New-Object System.Collections.ArrayList
    $tips = New-Object System.Collections.ArrayList
    $admin = Test-Admin
    [void]$lines.Add("系统：$([Environment]::OSVersion.VersionString)（$(if([Environment]::Is64BitOperatingSystem){'64 位'}else{'32 位'})）")
    [void]$lines.Add("计算机：$env:COMPUTERNAME · 当前用户：$env:USERNAME$(if($admin){'（管理员）'}else{'（普通权限）'})")

    try {
        $d = Get-PSDrive C -ErrorAction Stop
        $pct = if ($d.Used -ne $null -and ($d.Used + $d.Free) -gt 0) { [math]::Round($d.Free * 100 / ($d.Used + $d.Free)) } else { 0 }
        [void]$lines.Add("C 盘：剩余 $(Format-OpsSize $d.Free) / 共 $(Format-OpsSize ($d.Used + $d.Free))（空闲 $pct%）")
        if ($pct -lt 10) { [void]$tips.Add('C 盘快满了：建议用「目录管家」清理缓存 / 大文件，并把桌面、下载迁到其他盘。') }
        elseif ($pct -lt 20) { [void]$tips.Add('C 盘余量偏低：可以顺手清一下临时文件与微信 / QQ 缓存。') }
    } catch { }

    try {
        $os = Get-WmiObject Win32_OperatingSystem -ErrorAction SilentlyContinue
        if ($os) {
            $mem = [int]($os.TotalVisibleMemorySize / 1024)
            $free = [int]($os.FreePhysicalMemory / 1024)
            $up = [int]((Get-Date) - $os.ConvertToDateTime($os.LastBootUpTime)).TotalHours
            [void]$lines.Add("内存：$([math]::Round($mem/1024,1)) GB，可用 $([math]::Round($free/1024,1)) GB；已开机 $up 小时")
            if ($mem -gt 0 -and $free * 100 / $mem -lt 12) { [void]$tips.Add('可用内存偏低：关掉不用的程序，或重启一次再干活。') }
            if ($up -gt 168) { [void]$tips.Add("已经开机 $([math]::Floor($up/24)) 天：建议重启一次，释放句柄与内存。") }
        }
    } catch { }

    try {
        $pn = @(Get-Printer -ErrorAction SilentlyContinue).Count
        [void]$lines.Add("打印机：$pn 台")
    } catch { }
    try {
        $sp = Get-Service Spooler -ErrorAction SilentlyContinue
        if ($sp) {
            [void]$lines.Add("打印后台服务（Spooler）：$($sp.Status)")
            if ($sp.Status -ne 'Running') { [void]$tips.Add('打印后台服务没在运行：打印会全部失败，可直接执行「重启打印后台服务」。') }
        }
    } catch { }

    if (-not $admin) { [void]$tips.Add('当前不是管理员权限：修复类操作（重启服务、重置网络）会受限，建议右键以管理员身份运行。') }
    if ($tips.Count -eq 0) { [void]$tips.Add('没有发现明显问题：磁盘、内存、打印服务状态都正常。') }

    $sb = New-Object System.Text.StringBuilder
    foreach ($x in $lines) { [void]$sb.AppendLine($x) }
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('建议：')
    $i = 1
    foreach ($t in $tips) { [void]$sb.AppendLine("$i) $t"); $i++ }
    return $sb.ToString().TrimEnd()
}

# ── 历史 / 未答 ────────────────────────────────────────
function Add-AssistHistory([bool]$matched, [int]$score, [string]$id, [string]$q) {
    try {
        $q2 = ($q -replace "[`t`r`n]", ' ')
        $line = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + "`t" + $(if ($matched) { '1' } else { '0' }) + "`t" + $score + "`t" + $id + "`t" + $q2
        [IO.File]::AppendAllText($script:AssistHistory, $line + "`r`n", $script:Utf8)
    } catch { }
}

function Get-AssistStats {
    $total = 0; $matched = 0
    if (Test-Path -LiteralPath $script:AssistHistory) {
        foreach ($ln in [IO.File]::ReadAllLines($script:AssistHistory, $script:Utf8)) {
            $p = $ln -split "`t"
            if ($p.Count -ge 4) { $total++; if ($p[1] -eq '1') { $matched++ } }
        }
    }
    $learned = @(Get-AssistLearned).Count
    $rate = if ($total -gt 0) { [int][math]::Round($matched * 100 / $total) } else { 0 }
    return [pscustomobject]@{ builtin = @(Get-AssistBuiltin).Count; learned = $learned; total = $total; matched = $matched; rate = $rate }
}

function Get-AssistUnmatchedList {
    $list = @()
    if (Test-Path -LiteralPath $script:AssistUnmatched) {
        foreach ($ln in [IO.File]::ReadAllLines($script:AssistUnmatched, $script:Utf8)) {
            if (-not $ln) { continue }
            $p = $ln -split "`t"
            if ($p.Count -lt 3) { continue }
            $list += [pscustomobject]@{ question = $p[0]; count = [int]$p[1]; last = $p[2] }
        }
    }
    return @($list | Sort-Object -Property @{ Expression = 'count'; Descending = $true }, @{ Expression = 'last'; Descending = $true })
}

function Add-AssistUnmatched([string]$q) {
    try {
        $list = Get-AssistUnmatchedList
        $now = (Get-Date).ToString('yyyy-MM-dd HH:mm')
        $found = $false
        foreach ($it in $list) { if ($it.question -eq $q) { $it.count++; $it.last = $now; $found = $true; break } }
        if (-not $found) { $list = @($list) + [pscustomobject]@{ question = $q; count = 1; last = $now } }
        if ($list.Count -gt 300) { $list = $list[0..299] }
        $sb = New-Object System.Text.StringBuilder
        foreach ($it in $list) { [void]$sb.AppendLine("$($it.question)`t$($it.count)`t$($it.last)") }
        [IO.File]::WriteAllText($script:AssistUnmatched, $sb.ToString(), $script:Utf8)
    } catch { }
}

function Remove-AssistUnmatched([string]$q) {
    try {
        $list = Get-AssistUnmatchedList
        $sb = New-Object System.Text.StringBuilder
        foreach ($it in $list) { if ($it.question -ne $q) { [void]$sb.AppendLine("$($it.question)`t$($it.count)`t$($it.last)") } }
        [IO.File]::WriteAllText($script:AssistUnmatched, $sb.ToString(), $script:Utf8)
    } catch { }
}

# ════════════════════════ 接口 ════════════════════════
Register-Route 'GET' '/api/assistant/init' {
    param($ctx)
    $st = Get-AssistStats
    $hot = @(
        '打印机脱机打不出来怎么办', 'C 盘空间不足怎么清理', '共享文件夹别人访问不了', '上不了网 / 网页打不开',
        '软件提示缺少 dll 或 0xc000007b', 'U 盘插上没反应 / 无法弹出', '扫描仪扫描不到电脑', '电脑体检一下，看看有什么问题'
    )
    $acts = @()
    foreach ($a in $script:AssistActions) {
        $acts += [pscustomobject]@{ id = $a.id; name = $a.name; desc = $a.desc; admin = $a.admin; confirm = $a.confirm }
    }
    return OkJson ([pscustomobject]@{ stats = $st; hot = $hot; actions = $acts; modules = $script:AssistMods })
}

Register-Route 'POST' '/api/assistant/ask' {
    param($ctx)
    $q = [string](B $ctx 'q')
    $q = $q.Trim()
    if (-not $q) { return ErrJson '问题不能为空' }

    if (Test-AssistCheckupIntent $q) {
        Add-AssistHistory $true 99 'sys-checkup' $q
        $text = Get-AssistCheckup
        return OkJson ([pscustomobject]@{
            matched = $true; checkup = $true
            entry = [pscustomobject]@{ id = 'sys-checkup'; title = '系统快速体检'; answer = $text; module = ''; moduleId = ''; action = ''; learned = $false }
            others = @(); stats = (Get-AssistStats)
        })
    }

    $norm = Get-AkbNorm $q
    $all = Get-AssistAll
    $scored = @()
    foreach ($e in $all) {
        $s = Get-AkbScore $e $norm
        if ($s -ge 4) { $scored += [pscustomobject]@{ e = $e; s = $s } }
    }
    $scored = @($scored | Sort-Object -Property s -Descending)
    if ($scored.Count -gt 0 -and $scored[0].s -ge 8) {
        $best = $scored[0]
        Add-AssistHistory $true $best.s $best.e.id $q
        $others = @()
        for ($i = 1; $i -lt $scored.Count -and $others.Count -lt 3; $i++) {
            $o = $scored[$i].e
            $others += [pscustomobject]@{ id = $o.id; title = $o.title; moduleId = $o.moduleId }
        }
        $e = $best.e
        return OkJson ([pscustomobject]@{
            matched = $true; checkup = $false; score = $best.s
            entry = [pscustomobject]@{
                id = $e.id; title = $e.title; answer = $e.answer; module = $e.module; moduleId = $e.moduleId
                action = $e.action; learned = $e.learned; keywords = $e.keywords
            }
            others = @($others); stats = (Get-AssistStats)
        })
    }

    Add-AssistHistory $false 0 '' $q
    Add-AssistUnmatched $q
    return OkJson ([pscustomobject]@{ matched = $false; checkup = $false; score = 0; entry = $null; others = @(); stats = (Get-AssistStats) })
}

Register-Route 'POST' '/api/assistant/teach' {
    param($ctx)
    $q = ([string](B $ctx 'question')).Trim()
    $kw = ([string](B $ctx 'keywords')).Trim()
    $ans = ([string](B $ctx 'answer')).Trim()
    $modId = [string](B $ctx 'moduleId')
    $actId = [string](B $ctx 'action')
    if ($q.Length -lt 2) { return ErrJson '问题 / 说法太短' }
    if ($ans.Length -lt 4) { return ErrJson '答案 / 处理步骤写完整一点' }

    $modName = ''; $modIdx = -1
    foreach ($m in $script:AssistMods) { if ($m.id -eq $modId) { $modName = $m.name; break } }
    for ($i = 0; $i -lt $script:AssistMods.Count; $i++) { if ($script:AssistMods[$i].id -eq $modId) { $modIdx = $i } }
    $actOk = ''
    foreach ($a in $script:AssistActions) { if ($a.id -eq $actId) { $actOk = $a.id } }

    $learned = Get-AssistLearned
    $id = 'u' + (Get-Date).ToString('yyMMddHHmmssfff')
    [void]$learned.Add([pscustomobject]@{
        id = $id; title = $q; keywords = $(if ($kw) { $kw } else { $q }); answer = $ans
        module = $modName; moduleIdx = $modIdx; moduleId = $modId; action = $actOk
        good = 0; bad = 0; hits = 0; learned = $true
    })
    Save-AssistLearned $learned
    Remove-AssistUnmatched $q
    Write-SrvLog "智能问答：学会新知识 $id $q"
    return OkJson ([pscustomobject]@{ id = $id; title = $q; keywords = $(if ($kw) { $kw } else { $q }); module = $modName; stats = (Get-AssistStats) })
}

Register-Route 'POST' '/api/assistant/feedback' {
    param($ctx)
    $id = [string](B $ctx 'id')
    $useful = [bool](B $ctx 'useful')
    if (-not $id) { return ErrJson '缺少知识编号' }
    $map = Get-AssistFeedbackMap
    $cur = if ($map.ContainsKey($id)) { $map[$id] } else { [pscustomobject]@{ good = 0; bad = 0 } }
    if ($useful) { $cur.good++ } else { $cur.bad++ }
    $map[$id] = $cur
    Write-AssistJson $script:AssistFeedback $map
    return OkJson ([pscustomobject]@{ id = $id; good = $cur.good; bad = $cur.bad })
}

Register-Route 'GET' '/api/assistant/kb' {
    param($ctx)
    $q = ([string](Q $ctx 'q' '')).Replace(' ', '')
    $items = @()
    foreach ($e in (Get-AssistAll)) {
        if ($q) {
            $blob = ($e.title + ' ' + $e.keywords).Replace(' ', '')
            if (-not $blob.Contains($q)) { continue }
        }
        $actName = ''
        foreach ($a in $script:AssistActions) { if ($a.id -eq $e.action) { $actName = $a.name } }
        $items += [pscustomobject]@{
            id = $e.id; type = $(if ($e.learned) { '我教的' } else { '内置' }); title = $e.title; keywords = $e.keywords
            answer = $e.answer; module = $e.module; moduleId = $e.moduleId; action = $e.action; actionName = $actName
            hits = $e.hits; good = $e.good; bad = $e.bad; learned = $e.learned
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items); total = @($items).Count; stats = (Get-AssistStats) })
}

Register-Route 'POST' '/api/assistant/kb/delete' {
    param($ctx)
    $id = [string](B $ctx 'id')
    if (-not $id) { return ErrJson '缺少知识编号' }
    $list = Get-AssistLearned
    $keep = New-Object System.Collections.ArrayList
    $hit = $false
    foreach ($e in $list) { if ($e.id -eq $id) { $hit = $true } else { [void]$keep.Add($e) } }
    if (-not $hit) { return ErrJson '只能删除「我教的」知识' }
    Save-AssistLearned $keep
    $map = Get-AssistFeedbackMap
    if ($map.ContainsKey($id)) { $map.Remove($id); Write-AssistJson $script:AssistFeedback $map }
    Write-SrvLog "智能问答：删除知识 $id"
    return OkJson ([pscustomobject]@{ id = $id; stats = (Get-AssistStats) })
}

Register-Route 'GET' '/api/assistant/unmatched' {
    param($ctx)
    $items = @()
    foreach ($it in (Get-AssistUnmatchedList)) { $items += $it }
    return OkJson ([pscustomobject]@{ items = @($items); total = @($items).Count })
}

Register-Route 'POST' '/api/assistant/unmatched/delete' {
    param($ctx)
    $all = [bool](B $ctx 'all')
    if ($all) {
        [IO.File]::WriteAllText($script:AssistUnmatched, '', $script:Utf8)
        return OkJson ([pscustomobject]@{ cleared = $true })
    }
    $q = [string](B $ctx 'question')
    if (-not $q) { return ErrJson '缺少问题内容' }
    Remove-AssistUnmatched $q
    return OkJson ([pscustomobject]@{ removed = $q })
}

Register-Route 'POST' '/api/assistant/action' {
    param($ctx)
    $id = [string](B $ctx 'id')
    $act = $null
    foreach ($a in $script:AssistActions) { if ($a.id -eq $id) { $act = $a; break } }
    if ($null -eq $act) { return ErrJson '不支持的动作' }
    if ($act.admin -and -not (Test-Admin)) {
        return ErrJson '该动作需要管理员权限：请以管理员身份重新启动「启动网页版.exe」'
    }
    try {
        $out = & ([ScriptBlock]::Create($act.script)) 2>&1 | Out-String
        Write-Audit '智能问答' '执行动作' $act.name $true ($out -replace "[\r\n]", ' ')
        return OkJson ([pscustomobject]@{ id = $act.id; name = $act.name; output = (ConvertTo-PlainText $out) })
    } catch {
        Write-Audit '智能问答' '执行动作' $act.name $false $_.Exception.Message
        return ErrJson ("执行失败：" + $_.Exception.Message)
    }
}

# ═══════════════════════════════════════════════════════════
#  联网问答（v10.5：豆包 / 千问 / 自动）
#  · 对话提供方：豆包（火山方舟）/ 千问（阿里云百炼）/ 自定义 OpenAI 兼容接口
#  · 默认「自动」：先豆包、再千问，都不可用才退回内置免密钥联网检索
# ═══════════════════════════════════════════════════════════
$script:AssistOnlineCfg = Join-Path $script:AssistDir 'online.json'
$script:AssistOnlineBuiltin = 'https://text.pollinations.ai/openai'
$script:AssistOnlineBuiltinModel = 'openai'
$script:DoubaoUrl = 'https://ark.cn-beijing.volces.com/api/v3/chat/completions'
$script:DoubaoDefaultModel = 'doubao-seed-1-6-flash-250828'
$script:QwenUrl = 'https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions'
$script:QwenDefaultModel = 'qwen-flash'
try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 } catch { }

function Get-OnlineConfig {
    $def = [pscustomobject]@{
        enabled = $true; provider = 'auto'
        endpoint = ''; key = ''; model = ''; builtin = $true
        doubaoKey = ''; doubaoModel = $script:DoubaoDefaultModel
        qwenKey = ''; qwenModel = $script:QwenDefaultModel
    }
    if (-not (Test-Path $script:AssistOnlineCfg)) { return $def }
    try {
        $o = [IO.File]::ReadAllText($script:AssistOnlineCfg, $script:Utf8) | ConvertFrom-Json
        foreach ($p in @('enabled', 'provider', 'endpoint', 'key', 'model', 'builtin', 'doubaoKey', 'doubaoModel', 'qwenKey', 'qwenModel')) {
            $v = $o.PSObject.Properties[$p]
            if ($null -ne $v -and $null -ne $v.Value) { $def.$p = $v.Value }
        }
        if (@('auto', 'doubao', 'qwen', 'custom') -notcontains [string]$def.provider) { $def.provider = 'auto' }
        if ([string]::IsNullOrWhiteSpace([string]$def.doubaoModel)) { $def.doubaoModel = $script:DoubaoDefaultModel }
        if ([string]::IsNullOrWhiteSpace([string]$def.qwenModel)) { $def.qwenModel = $script:QwenDefaultModel }
        return $def
    } catch { return $def }
}

function Save-OnlineConfig($cfg) {
    [IO.File]::WriteAllText($script:AssistOnlineCfg, (ConvertTo-Json -InputObject $cfg -Depth 4 -Compress), $script:Utf8)
}

# 当前配置的文字说明（顶栏 / 弹窗共用）
function Get-OnlineLabel($c) {
    if ($null -eq $c) { $c = Get-OnlineConfig }
    if (-not [bool]$c.enabled) { return '联网已关闭' }
    $p = [string]$c.provider
    if ($p -eq 'doubao') {
        if ([string]::IsNullOrWhiteSpace([string]$c.doubaoKey)) { return '豆包 · 未填密钥' }
        return '豆包 · ' + [string]$c.doubaoModel
    }
    if ($p -eq 'qwen') {
        if ([string]::IsNullOrWhiteSpace([string]$c.qwenKey)) { return '千问 · 未填密钥' }
        return '千问 · ' + [string]$c.qwenModel
    }
    if ($p -eq 'custom') {
        if ([string]::IsNullOrWhiteSpace([string]$c.endpoint)) { return '自定义 · 未配置' }
        return '自定义 · ' + $(if ([string]::IsNullOrWhiteSpace([string]$c.model)) { '接口' } else { [string]$c.model })
    }
    $parts = @()
    if (-not [string]::IsNullOrWhiteSpace([string]$c.doubaoKey)) { $parts += '豆包' }
    if (-not [string]::IsNullOrWhiteSpace([string]$c.qwenKey)) { $parts += '千问' }
    if (-not [string]::IsNullOrWhiteSpace([string]$c.endpoint)) { $parts += '自定义' }
    if ($parts.Count -eq 0) { return '自动 · 免密钥检索（未填密钥）' }
    return '自动 · ' + ($parts -join ' → ')
}

# 按当前选择拼出要尝试的对话通道（没填密钥的跳过）
function Get-OnlineCands($c) {
    $list = New-Object System.Collections.ArrayList
    if ($null -eq $c) { $c = Get-OnlineConfig }
    $p = [string]$c.provider
    if (@('auto', 'doubao', 'qwen', 'custom') -notcontains $p) { $p = 'auto' }
    if (($p -eq 'doubao' -or $p -eq 'auto') -and -not [string]::IsNullOrWhiteSpace([string]$c.doubaoKey)) {
        [void]$list.Add([pscustomobject]@{ name = '豆包'; url = $script:DoubaoUrl; key = [string]$c.doubaoKey; model = [string]$c.doubaoModel })
    }
    if (($p -eq 'qwen' -or $p -eq 'auto') -and -not [string]::IsNullOrWhiteSpace([string]$c.qwenKey)) {
        [void]$list.Add([pscustomobject]@{ name = '千问'; url = $script:QwenUrl; key = [string]$c.qwenKey; model = [string]$c.qwenModel })
    }
    if (($p -eq 'custom' -or $p -eq 'auto') -and -not [string]::IsNullOrWhiteSpace([string]$c.endpoint)) {
        $md = [string]$c.model
        if ([string]::IsNullOrWhiteSpace($md)) { $md = 'gpt-4o-mini' }
        [void]$list.Add([pscustomobject]@{ name = '自定义接口'; url = [string]$c.endpoint; key = [string]$c.key; model = $md })
    }
    return ,$list
}

Register-Route 'GET' '/api/assistant/online/config' {
    param($ctx)
    $c = Get-OnlineConfig
    $custom = -not [string]::IsNullOrWhiteSpace([string]$c.endpoint)
    return OkJson ([pscustomobject]@{
        enabled      = [bool]$c.enabled
        provider     = [string]$c.provider
        providerLabel = $(switch ([string]$c.provider) { 'doubao' { '豆包' } 'qwen' { '千问' } 'custom' { '自定义接口' } default { '自动' } })
        doubaoModel  = [string]$c.doubaoModel
        qwenModel    = [string]$c.qwenModel
        hasDoubaoKey = -not [string]::IsNullOrWhiteSpace([string]$c.doubaoKey)
        hasQwenKey   = -not [string]::IsNullOrWhiteSpace([string]$c.qwenKey)
        endpoint     = $(if ($custom) { [string]$c.endpoint } else { '' })
        model        = [string]$c.model
        label        = (Get-OnlineLabel $c)
        hasKey       = -not [string]::IsNullOrWhiteSpace([string]$c.key)
        custom       = $custom
        builtinMode  = 'search'
        builtinUrl   = '必应检索（Bing RSS）'
    })
}

Register-Route 'POST' '/api/assistant/online/config' {
    param($ctx)
    $c = Get-OnlineConfig
    if ($null -ne (B $ctx 'enabled' $null)) { $c.enabled = [bool](B $ctx 'enabled') }
    $pv = [string](B $ctx 'provider' '')
    if ($pv -and @('auto', 'doubao', 'qwen', 'custom') -contains $pv) { $c.provider = $pv }
    $ep = [string](B $ctx 'endpoint' '')
    $md = [string](B $ctx 'model' '')
    $ky = B $ctx 'key' $null
    $dk = B $ctx 'doubaoKey' $null
    $qk = B $ctx 'qwenKey' $null
    $dm = [string](B $ctx 'doubaoModel' '')
    $qm = [string](B $ctx 'qwenModel' '')
    if ($ep) {
        $ep = $ep.Trim().TrimEnd('/')
        if ($ep -notmatch '^https?://') { return ErrJson '接口地址必须以 http:// 或 https:// 开头' }
        $c.endpoint = $ep
        $c.builtin = $false
    }
    if ((B $ctx 'reset' $false)) {
        $c.provider = 'auto'
        $c.endpoint = ''; $c.model = ''; $c.key = ''; $c.builtin = $true
        $c.doubaoKey = ''; $c.doubaoModel = $script:DoubaoDefaultModel
        $c.qwenKey = ''; $c.qwenModel = $script:QwenDefaultModel
    }
    if ($md) { $c.model = $md.Trim() }
    if ($null -ne $ky) { $c.key = [string]$ky }
    if ($null -ne $dk) { $c.doubaoKey = ([string]$dk).Trim() }
    if ($null -ne $qk) { $c.qwenKey = ([string]$qk).Trim() }
    if ($dm) { $c.doubaoModel = $dm.Trim() } elseif ([string]::IsNullOrWhiteSpace([string]$c.doubaoModel)) { $c.doubaoModel = $script:DoubaoDefaultModel }
    if ($qm) { $c.qwenModel = $qm.Trim() } elseif ([string]::IsNullOrWhiteSpace([string]$c.qwenModel)) { $c.qwenModel = $script:QwenDefaultModel }
    Save-OnlineConfig $c
    Write-Audit '智能问答' '保存联网配置' ('provider=' + [string]$c.provider) $true ''
    $cfg = Get-OnlineConfig
    $customNow = -not [string]::IsNullOrWhiteSpace([string]$cfg.endpoint)
    return OkJson ([pscustomobject]@{
        enabled      = [bool]$cfg.enabled
        provider     = [string]$cfg.provider
        providerLabel = $(switch ([string]$cfg.provider) { 'doubao' { '豆包' } 'qwen' { '千问' } 'custom' { '自定义接口' } default { '自动' } })
        doubaoModel  = [string]$cfg.doubaoModel
        qwenModel    = [string]$cfg.qwenModel
        hasDoubaoKey = -not [string]::IsNullOrWhiteSpace([string]$cfg.doubaoKey)
        hasQwenKey   = -not [string]::IsNullOrWhiteSpace([string]$cfg.qwenKey)
        endpoint     = $(if ($customNow) { [string]$cfg.endpoint } else { '' })
        model        = [string]$cfg.model
        label        = (Get-OnlineLabel $cfg)
        hasKey       = -not [string]::IsNullOrWhiteSpace([string]$cfg.key)
        custom       = $customNow
    })
}

# 调一次 OpenAI 兼容接口；返回 { ok, text, model, error }
function Invoke-OnlineChat($messages, [string]$endpoint, [string]$apiKey, [string]$model, [int]$timeoutSec = 90) {
    $url = $endpoint
    if ($url -notmatch '/chat/completions$') { $url = $url + '/chat/completions' }

    $body = @{ model = $model; messages = @($messages); temperature = 0.4; max_tokens = 1200 } | ConvertTo-Json -Depth 8 -Compress

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $resp = $null; $rd = $null
    try {
        # 用 HttpWebRequest 而不是 Invoke-RestMethod：后者在 4xx 时拿不到响应体，
        # 就没法把「模型未开通 / 密钥无效」这类真实原因显示给用户
        $req = [Net.HttpWebRequest]::Create($url)
        $req.Method = 'POST'
        $req.ContentType = 'application/json; charset=utf-8'
        $req.Timeout = $timeoutSec * 1000
        $req.ReadWriteTimeout = $timeoutSec * 1000
        $req.UserAgent = 'OpsMaster/10.7'
        if (-not [string]::IsNullOrWhiteSpace($apiKey)) { $req.Headers.Add('Authorization', 'Bearer ' + $apiKey) }
        $bytes = $script:Utf8.GetBytes($body)
        $req.ContentLength = $bytes.Length
        $st = $req.GetRequestStream()
        $st.Write($bytes, 0, $bytes.Length)
        $st.Close()

        $resp = $req.GetResponse()
        $rd = New-Object IO.StreamReader($resp.GetResponseStream(), $script:Utf8)
        $raw = $rd.ReadToEnd()
        $rd.Close(); $rd = $null
        $resp.Close(); $resp = $null
        $sw.Stop()

        $o = $raw | ConvertFrom-Json
        $text = ''
        if ($o.choices -and $o.choices.Count -gt 0) { $text = [string]$o.choices[0].message.content }
        if ([string]::IsNullOrWhiteSpace($text) -and $o.PSObject.Properties['response']) { $text = [string]$o.response }
        if ([string]::IsNullOrWhiteSpace($text)) { return [pscustomobject]@{ ok = $false; text = ''; model = $model; error = '接口没有返回有效内容'; ms = $sw.ElapsedMilliseconds } }
        return [pscustomobject]@{ ok = $true; text = $text.Trim(); model = $model; error = ''; ms = $sw.ElapsedMilliseconds }
    } catch {
        $sw.Stop()
        $code = 0; $respBody = ''
        try {
            # GetResponse 抛出的 WebException 会被包在 MethodInvocationException 里，往里剥一层
            $ex = $_.Exception
            while ($null -ne $ex -and -not ($ex -is [Net.WebException]) -and $null -ne $ex.InnerException) { $ex = $ex.InnerException }
            if ($null -ne $ex -and $null -ne $ex.Response) {
                $resp = $ex.Response
                $code = [int]$resp.StatusCode
                $stream = $resp.GetResponseStream()
                if ($null -ne $stream) {
                    $sr = New-Object IO.StreamReader($stream, $script:Utf8)
                    $respBody = $sr.ReadToEnd()
                    $sr.Close()
                }
            }
        } catch { }
        try { if ($null -ne $rd) { $rd.Close() } } catch { }
        try { if ($null -ne $resp) { $resp.Close() } } catch { }
        $msg = Get-OnlineFriendlyError $code $respBody $model $_.Exception.Message
        return [pscustomobject]@{ ok = $false; text = ''; model = $model; error = $msg; ms = $sw.ElapsedMilliseconds }
    }
}

# 把大模型接口的错误翻译成用户能看懂的一句话
function Get-OnlineFriendlyError([int]$code, [string]$body, [string]$model, [string]$fallback) {
    $b = [string]$body
    if ($b -match 'ModelNotOpen') {
        return ('账号还没开通模型「' + $model + '」：到火山方舟控制台 → 模型广场 → 开通服务（有免费额度），开通后再试')
    }
    if ($b -match 'InvalidEndpointOrModel|model_not_found') {
        return ('模型名「' + $model + '」不存在或未开通：检查「模型名称」是否写错')
    }
    if ($code -eq 401 -or $code -eq 403) { return ('密钥无效或没有权限（HTTP ' + $code + '）：确认 API Key 复制完整、没有多余空格') }
    if ($code -eq 429) { return '请求太频繁或免费额度已用完（HTTP 429）：等一会儿再试' }
    if ($code -ge 500) { return ('服务端暂时异常（HTTP ' + $code + '）：稍后再试') }
    $m = [regex]::Match($b, '"message"\s*:\s*"([^"]{0,200})"')
    if ($m.Success) { return ('接口返回 ' + $code + '：' + $m.Groups[1].Value) }
    if ($code -gt 0) { return ('接口返回 HTTP ' + $code + '（' + $fallback + '）') }
    if ($fallback -match 'timed out|超时|Timeout') { return '联网请求超时，请稍后重试或换一个模型' }
    return $fallback
}

# 内置免密钥联网通道：必应 RSS 检索 + 摘要整理（不依赖任何大模型密钥）
# 提速：同一问题 30 分钟内复用上次结果（0 网络等待）；超时压到 8 秒；失败时若有旧结果就先给旧的。
$script:WebDigestCache = @{}
$script:WebDigestTtlMin = 30

function Invoke-WebSearchDigest([string]$q) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $ck = $q.Trim().ToLower()
    if ($script:WebDigestCache.ContainsKey($ck)) {
        $hit = $script:WebDigestCache[$ck]
        if (((Get-Date) - $hit.at).TotalMinutes -lt $script:WebDigestTtlMin) {
            $copy = $hit.value
            return [pscustomobject]@{ ok = $true; text = $copy.text; sources = $copy.sources; ms = 0; error = ''; cached = $true }
        }
    }

    $query = $q + ' 解决方法 步骤'
    $url = 'https://cn.bing.com/search?q=' + [uri]::EscapeDataString($query) + '&format=rss&count=10'
    try {
        $resp = Invoke-WebRequest -UseBasicParsing $url -TimeoutSec 8 -ErrorAction Stop
        $xml = [xml]$resp.Content
        $items = @($xml.rss.channel.item)
        if ($items.Count -eq 0) { throw '没有检索到结果' }

        # 关键词打分：只保留和问题真正相关的条目，避免“公司”这类泛词带偏
        $stop = @('怎么', '如何', '什么', '为什', '可以', '一下', '解决', '方法', '步骤', '问题', '电脑', '请问', '我们', '我的', '办法', '出现', '提示', '显示')
        $words = @()
        $raw = [regex]::Replace($q, '[^\u4e00-\u9fa5A-Za-z0-9]+', ' ')
        foreach ($seg in ($raw -split '\s+')) {
            if ([string]::IsNullOrWhiteSpace($seg)) { continue }
            if ($seg -match '^[A-Za-z0-9]+$') { if ($seg.Length -ge 3) { $words += $seg.ToLower() } ; continue }
            if ($seg.Length -le 4) { $words += $seg; continue }
            for ($i = 0; $i -le $seg.Length - 2; $i++) {
                $w = $seg.Substring($i, 2)
                if ($stop -contains $w) { continue }
                $words += $w
            }
        }
        $words = @($words | Select-Object -Unique)

        $picked = @()
        foreach ($it in $items) {
            $title = ([string]$it.title).Trim()
            $desc = [string]$it.description
            $desc = [regex]::Replace($desc, '<[^>]+>', ' ')
            try { $desc = [System.Net.WebUtility]::HtmlDecode($desc) } catch { }
            $desc = ($desc -replace '\s+', ' ').Trim()
            $hay = ($title + ' ' + $desc).ToLower()
            $score = 0
            foreach ($w in $words) { if ($hay.Contains($w.ToLower())) { $score++ } }
            foreach ($b in @('解决', '方法', '教程', '排查', '修复', '设置', '步骤')) {
                if ($title.Contains($b)) { $score += 2 }
            }
            $picked += [pscustomobject]@{
                title = $title; desc = $desc; link = [string]$it.link; score = $score
            }
        }
        $good = @($picked | Where-Object { $_.score -gt 0 } | Sort-Object -Property score -Descending | Select-Object -First 5)
        if ($good.Count -eq 0) { $good = @($picked | Select-Object -First 4) }

        $sb = New-Object System.Text.StringBuilder
        $sources = @()
        [void]$sb.AppendLine('【联网检索整理】')
        [void]$sb.AppendLine('问题：' + $q)
        [void]$sb.AppendLine('')
        $n = 0
        foreach ($it in $good) {
            $n++
            $desc = $it.desc
            if ($desc.Length -gt 240) { $desc = $desc.Substring(0, 240) + '…' }
            [void]$sb.AppendLine("$n. " + $it.title)
            if ($desc) { [void]$sb.AppendLine('   ' + $desc) }
            [void]$sb.AppendLine('   来源：' + $it.link)
            [void]$sb.AppendLine('')
            $sources += [pscustomobject]@{ title = $it.title; url = $it.link }
        }
        [void]$sb.AppendLine('以上是联网检索到的公开资料摘要，按标题关键词逐条核对即可。')
        [void]$sb.AppendLine('想要连续对话式解答，可在「联网设置」里填自己的大模型接口（DeepSeek / 通义 / Kimi / 本机 Ollama 均可）。')
        $sw.Stop()
        $res = [pscustomobject]@{ ok = $true; text = $sb.ToString().Trim(); sources = @($sources); ms = $sw.ElapsedMilliseconds; error = '' }
        $script:WebDigestCache[$ck] = @{ at = Get-Date; value = $res }
        return $res
    } catch {
        $sw.Stop()
        # 网络抖一下时，与其报错不如先给上次的结果（并注明是缓存）
        if ($script:WebDigestCache.ContainsKey($ck)) {
            $old = $script:WebDigestCache[$ck].value
            return [pscustomobject]@{ ok = $true; text = ("（网络较慢，以下是上次检索到的结果）`r`n`r`n" + $old.text); sources = $old.sources; ms = $sw.ElapsedMilliseconds; error = ''; cached = $true }
        }
        return [pscustomobject]@{ ok = $false; text = ''; sources = @(); ms = $sw.ElapsedMilliseconds; error = ('联网检索失败：' + $_.Exception.Message) }
    }
}

Register-Route 'POST' '/api/assistant/online/ask' {
    param($ctx)
    $q = ([string](B $ctx 'q' '')).Trim()
    if (-not $q) { return ErrJson '问题不能为空' }
    $cfg = Get-OnlineConfig
    if (-not [bool]$cfg.enabled) { return ErrJson '联网问答已在设置里关闭' }
    $cands = Get-OnlineCands $cfg

    # ① 大模型：按「自动 / 豆包 / 千问 / 自定义」拼出的通道依次尝试
    if ($cands.Count -gt 0) {
        $sys = @'
你是「运维总管 OpsMaster」内置的 Windows 桌面运维助手，服务对象是不太懂电脑的一线使用者。
回答要求：
1) 先用一句话给结论或最可能的原因，再给分步骤的操作办法（1) 2) 3)），每步说清楚点哪里、看什么。
2) 优先给 Windows 自带工具的做法（设置、控制面板、cmd / PowerShell 命令），命令要完整可复制。
3) 涉及删除、格式化、改注册表、重装系统等风险操作，先提醒备份，并说明后果。
4) 不确定时说明不确定点，给出两种可能性和对应的验证方法，不要编造不存在的菜单或命令。
5) 用简体中文，简洁，避免长篇大论；能落到本机操作（共享、打印、USB、网络、日志、驱动、重装备份）时优先。
'@
        try {
            $sys += "`r`n本机环境：计算机名 $env:COMPUTERNAME，用户 $env:USERNAME，系统 $([Environment]::OSVersion.VersionString)，管理员=$((Test-Admin))。"
        } catch { }
        $msgs = New-Object System.Collections.ArrayList
        [void]$msgs.Add(@{ role = 'system'; content = $sys })
        $hist = @(B $ctx 'history' @())
        $start = [Math]::Max(0, $hist.Count - 8)
        for ($i = $start; $i -lt $hist.Count; $i++) {
            $h = $hist[$i]
            $role = [string]$h.role
            $content = [string]$h.content
            if (($role -eq 'user' -or $role -eq 'assistant') -and $content) {
                [void]$msgs.Add(@{ role = $role; content = $content })
            }
        }
        [void]$msgs.Add(@{ role = 'user'; content = $q })

        $errs = @()
        $lastMs = 0
        foreach ($c in $cands) {
            $r = Invoke-OnlineChat $msgs $c.url $c.key $c.model
            $lastMs = $r.ms
            if ($r.ok) {
                Add-AssistHistory $true 0 'online' $q
                return OkJson ([pscustomobject]@{ ok = $true; online = $true; mode = 'llm'; provider = $c.name; answer = $r.text; model = ($c.name + ' · ' + $c.model); ms = $r.ms; sources = @() })
            }
            $errs += ($c.name + '：' + $r.error)
        }
        # 大模型都没通：自动退到联网检索
        $s = Invoke-WebSearchDigest $q
        if ($s.ok) {
            Add-AssistHistory $true 0 'online-search' $q
            $note = ($errs -join '；')
            $text = "大模型接口没有响应（" + $note + "），已自动改用联网检索：`r`n`r`n" + $s.text
            return OkJson ([pscustomobject]@{ ok = $true; online = $true; mode = 'search'; answer = $text; model = '联网检索'; ms = $s.ms; sources = @($s.sources); note = $note })
        }
        Add-AssistHistory $false 0 '' $q
        return OkJson ([pscustomobject]@{ ok = $false; online = $true; error = (($errs -join '；') + ' / ' + $s.error); model = ([string]$cfg.provider); ms = $lastMs })
    }

    # ② 没填任何密钥：免密钥联网检索
    $s = Invoke-WebSearchDigest $q
    if (-not $s.ok) {
        Add-AssistHistory $false 0 '' $q
        return OkJson ([pscustomobject]@{ ok = $false; online = $true; error = $s.error; model = '联网检索'; ms = $s.ms })
    }
    Add-AssistHistory $true 0 'online-search' $q
    return OkJson ([pscustomobject]@{ ok = $true; online = $true; mode = 'search'; answer = $s.text; model = '联网检索'; ms = $s.ms; sources = @($s.sources) })
}

Register-Route 'POST' '/api/assistant/online/test' {
    param($ctx)
    $cfg = Get-OnlineConfig
    $cands = Get-OnlineCands $cfg
    if ($cands.Count -gt 0) {
        $c = $cands[0]
        $msgs = @(
            @{ role = 'system'; content = '你是测试助手，只回答"联网正常"四个字。' },
            @{ role = 'user'; content = '测试' }
        )
        $r = Invoke-OnlineChat $msgs $c.url $c.key $c.model 45
        return OkJson ([pscustomobject]@{ ok = $r.ok; mode = 'llm'; provider = $c.name; model = ($c.name + ' · ' + $c.model); ms = $r.ms; sample = $r.text; error = $r.error })
    }
    if (@('doubao', 'qwen', 'custom') -contains [string]$cfg.provider) {
        $tip = $(switch ([string]$cfg.provider) {
            'doubao' { '豆包还没填 API Key：去火山方舟控制台拿密钥后填进来' }
            'qwen' { '千问还没填 API Key：去阿里云百炼控制台拿密钥后填进来' }
            default { '自定义接口还没填地址' }
        })
        return OkJson ([pscustomobject]@{ ok = $false; mode = 'llm'; model = ''; ms = 0; sample = ''; error = $tip })
    }
    $s = Invoke-WebSearchDigest 'Windows 打印机脱机 解决方法'
    $sample = ''
    if ($s.ok) { $sample = (($s.text -split "`r`n") | Select-Object -First 6) -join ' ' }
    return OkJson ([pscustomobject]@{ ok = $s.ok; mode = 'search'; model = '联网检索（豆包 / 千问未填密钥）'; ms = $s.ms; sample = $sample; error = $s.error })
}

