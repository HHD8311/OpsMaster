# ═══════════════════════════════════════════════════════════
#  系统修复 SysRepair · 任务清单（30 项 / 8 组）
#  id / 分组 / 名称 / 说明 / 风险 / 是否需重启 / 默认勾选
# ═══════════════════════════════════════════════════════════

function Get-RepairTaskList {
    $list = @(
        [pscustomobject]@{ id = 'sfc'; group = '一、系统文件与组件存储'; name = '系统文件完整性扫描与修复 (SFC)'; detail = '运行 sfc /scannow，逐文件校验受保护文件，发现损坏时用组件存储中的正确副本替换。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'dism-check'; group = '一、系统文件与组件存储'; name = '组件存储健康检查 (DISM CheckHealth)'; detail = '快速读取组件存储标记位，判断映像是否存在损坏，耗时短。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'dism-scan'; group = '一、系统文件与组件存储'; name = '组件存储深度扫描 (DISM ScanHealth)'; detail = '完整扫描 WinSxS 组件存储并比对哈希，耗时数分钟到数十分钟，不修改系统。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'dism-restore'; group = '一、系统文件与组件存储'; name = '组件存储修复 (DISM RestoreHealth)'; detail = '从 Windows Update / 本地源获取正确组件副本，修复 SFC 无法解决的组件存储损坏。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'sfc-rescan'; group = '一、系统文件与组件存储'; name = '修复后复扫确认'; detail = 'DISM 修复完成后再次运行 sfc /scannow，确认受保护文件均已恢复。'; risk = 'safe'; restart = $false; defaultOn = $false },

        [pscustomobject]@{ id = 'chkdsk-scan'; group = '二、磁盘与文件系统'; name = '系统盘在线错误扫描 (chkdsk /scan)'; detail = '只读扫描文件系统元数据与坏簇索引，不修改数据，可提前发现潜在错误。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'chkdsk-schedule'; group = '二、磁盘与文件系统'; name = '标记系统盘，下次启动时完整检查'; detail = '设置卷脏位，下次重启时对系统盘执行 chkdsk /f，开机检查可能持续较久。'; risk = 'caution'; restart = $true; defaultOn = $false },
        [pscustomobject]@{ id = 'clean-temp'; group = '二、磁盘与文件系统'; name = '清理临时文件与更新残留'; detail = '清理用户临时目录、Windows\Temp、SoftwareDistribution\Download 中的残留文件并统计释放空间。'; risk = 'safe'; restart = $false; defaultOn = $true },

        [pscustomobject]@{ id = 'flush-dns'; group = '三、网络与连接'; name = '刷新 DNS 解析缓存'; detail = '执行 ipconfig /flushdns，清除过期或被污染的域名解析缓存。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'winsock'; group = '三、网络与连接'; name = '重置 Winsock 目录（修复上网异常）'; detail = '把 Winsock 分层协议目录还原为出厂状态，用于修复代理/VPN/恶意软件导致的无法联网。执行后需重启。'; risk = 'caution'; restart = $true; defaultOn = $true },
        [pscustomobject]@{ id = 'tcpip'; group = '三、网络与连接'; name = '重置 TCP/IP 协议栈'; detail = '将 IPv4/IPv6 协议栈及路由注册表项重写为默认值，修复 IP 配置损坏。执行后需重启。'; risk = 'caution'; restart = $true; defaultOn = $true },
        [pscustomobject]@{ id = 'winhttp'; group = '三、网络与连接'; name = '重置 WinHTTP 代理设置'; detail = '清除系统级 HTTP 代理残留，修复更新、商店、部分软件无法联网。'; risk = 'safe'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'firewall-reset'; group = '三、网络与连接'; name = '防火墙策略恢复默认'; detail = '删除全部自定义规则并恢复默认策略，会清除手工添加的放行规则。'; risk = 'sensitive'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'hosts-reset'; group = '三、网络与连接'; name = '备份并还原 hosts 文件'; detail = '先把现有 hosts 备份到 data 目录，再写入 Windows 默认内容，清除劫持或错误解析。'; risk = 'sensitive'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'ip-renew'; group = '三、网络与连接'; name = '释放并重新获取 IP 地址'; detail = '执行 ipconfig /release 与 /renew，执行期间网络会短暂中断。'; risk = 'caution'; restart = $false; defaultOn = $false },

        [pscustomobject]@{ id = 'wu-reset'; group = '四、Windows 更新组件'; name = '重置 Windows 更新组件'; detail = '停止更新相关服务，重命名 SoftwareDistribution 与 catroot2 备份后重建，修复更新卡住/下载失败。'; risk = 'sensitive'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'regdll'; group = '四、Windows 更新组件'; name = '重新注册系统组件库 (DLL)'; detail = '对 urlmon、mshtml、wuapi、crypt32 等组件执行 regsvr32 重新注册，修复安装失败、界面空白。'; risk = 'caution'; restart = $false; defaultOn = $false },

        [pscustomobject]@{ id = 'wmi'; group = '五、系统服务与 WMI'; name = '检查并修复 WMI 存储库'; detail = '校验 WMI 存储库一致性，不一致时自动重建，修复读不到硬件信息等问题。'; risk = 'caution'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'service-reset'; group = '五、系统服务与 WMI'; name = '恢复关键服务启动类型并启动'; detail = '把更新、BITS、加密、DNS、共享、打印、时间、搜索等服务的启动类型恢复默认并尝试启动。'; risk = 'safe'; restart = $false; defaultOn = $true },

        [pscustomobject]@{ id = 'icon-cache'; group = '六、外壳 / 策略 / 时间 / 电源'; name = '重建图标与缩略图缓存'; detail = '重启资源管理器并删除图标与缩略图缓存，修复图标变白、缩略图错乱。执行时桌面会闪一下。'; risk = 'caution'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'gpupdate'; group = '六、外壳 / 策略 / 时间 / 电源'; name = '强制刷新组策略'; detail = '执行 gpupdate /force，重新下发本机与域策略。'; risk = 'safe'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'time-sync'; group = '六、外壳 / 策略 / 时间 / 电源'; name = '重新同步系统时间'; detail = '启用 w32time，设置阿里云与微软时间源并强制同步，修复证书与登录异常。'; risk = 'safe'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'power-reset'; group = '六、外壳 / 策略 / 时间 / 电源'; name = '重置电源计划为默认'; detail = '执行 powercfg -restoredefaultschemes，恢复平衡/高性能/节能默认计划。'; risk = 'safe'; restart = $false; defaultOn = $false },

        [pscustomobject]@{ id = 'restore-point'; group = '七、系统保护与诊断'; name = '创建系统还原点'; detail = '调用 Checkpoint-Computer 创建还原点；系统保护未开启时会尝试开启。建议修复前执行。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'diagnostics'; group = '七、系统保护与诊断'; name = '采集系统诊断快照'; detail = '收集系统信息、磁盘容量、内存、最近补丁与近 3 天严重/错误事件，写入日志。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'export-events'; group = '七、系统保护与诊断'; name = '导出错误事件清单 (CSV)'; detail = '把最近 7 天系统与应用日志中的错误/严重事件导出为 CSV 到 data 目录。'; risk = 'safe'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'defender-exclusion'; group = '七、系统保护与诊断'; name = '将本程序目录加入安全中心排除项（避免误报）'; detail = '调用 Add-MpPreference 把本程序目录加入排除项，避免 SFC / DISM / netsh 操作被误判。'; risk = 'safe'; restart = $false; defaultOn = $false },

        [pscustomobject]@{ id = 'desktop-ini'; group = '八、桌面 / 快捷方式 / 图标'; name = '修复 desktop.ini（文件夹显示名与图标）'; detail = '检查桌面、文档、图片、音乐、视频、下载以及公共桌面/公共文档：缺失的按默认内容重建，缺少 [.ShellClassInfo] 的补齐，属性被改坏的恢复 System + Hidden，并给文件夹补回 System 属性。'; risk = 'safe'; restart = $false; defaultOn = $true },
        [pscustomobject]@{ id = 'broken-shortcuts'; group = '八、桌面 / 快捷方式 / 图标'; name = '清理失效的快捷方式（移入备份，不直接删除）'; detail = '扫描桌面、公共桌面、开始菜单（当前用户 / 所有用户）、任务栏固定项下的 .lnk，目标已不存在的移入 data\web\broken_shortcuts 按时间归档，可手工还原。'; risk = 'caution'; restart = $false; defaultOn = $false },
        [pscustomobject]@{ id = 'shortcut-icons'; group = '八、桌面 / 快捷方式 / 图标'; name = '修复快捷方式图标丢失（重指图标 + 重建缓存）'; detail = '图标来源文件已不存在的快捷方式改回使用目标程序自身图标，随后重启资源管理器并清理图标缓存，修复白图标与通用图标。执行时桌面会闪一下。'; risk = 'caution'; restart = $false; defaultOn = $false }
    )
    return $list
}

function Get-RepairRiskText([string]$risk) {
    switch ($risk) {
        'safe' { return '安全' }
        'caution' { return '注意' }
        'sensitive' { return '谨慎' }
        default { return $risk }
    }
}
