# ═══════════════════════════════════════════════════════════
#  重装方案 · 后台备份执行器（v10.0）
#  由 Worker.ps1 以 Kind=reinstallbackup 调用
#  输出：重装备份清单.md / 还原说明.md + 分类子目录
# ═══════════════════════════════════════════════════════════

function Write-ReFile([string]$path, [string]$text) {
    try {
        $d = Split-Path -Parent $path
        if ($d -and -not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
        [IO.File]::WriteAllText($path, $text, $script:Utf8)
        Add-Log ("  写入 " + (Split-Path -Leaf $path)) 'info'
    } catch {
        Add-Log ("  写入失败 " + $path + "：" + $_.Exception.Message) 'warn'
    }
}

function Get-ReSizeText([double]$bytes) {
    if ($bytes -ge 1GB) { return ('{0:N1} GB' -f ($bytes / 1GB)) }
    if ($bytes -ge 1MB) { return ('{0:N1} MB' -f ($bytes / 1MB)) }
    if ($bytes -ge 1KB) { return ('{0:N0} KB' -f ($bytes / 1KB)) }
    return ('{0:N0} B' -f $bytes)
}

function Invoke-ReinstallBackup {
    $dir = [string]$script:Args.dir
    $items = @($script:Args.items)
    if ([string]::IsNullOrWhiteSpace($dir)) {
        $dir = Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) ("重装备份_{0}_{1}" -f $env:COMPUTERNAME, (Get-Date -Format 'yyyyMMdd_HHmmss'))
    }
    $dir = [IO.Path]::GetFullPath($dir)
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    Add-Log "备份目录：$dir"
    Add-Log ("勾选项目：" + ($items -join ', '))

    $sub = @{
        system = '01_系统信息'; drivers = '02_驱动包'; software = '03_软件清单'; network = '04_网络配置'
        registry = '05_注册表'; users = '06_用户资料清单'; activation = '07_激活信息'
        shares = '08_共享与打印'; printers = '08_共享与打印'; tasks = '09_计划任务与服务'
    }
    foreach ($k in $sub.Keys) {
        $p = Join-Path $dir $sub[$k]
        if (-not (Test-Path -LiteralPath $p)) { New-Item -ItemType Directory -Force -Path $p | Out-Null }
    }

    $summary = New-Object System.Collections.ArrayList
    $fail = New-Object System.Collections.ArrayList
    $i = 0
    $total = [Math]::Max(1, $items.Count)
    $cancelFlag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_reinstall_cancel.flag'

    foreach ($it in $items) {
        $i++
        $pct = [int](5 + 85 * ($i - 1) / $total)
        if (Test-Path -LiteralPath $cancelFlag) {
            Add-Log '已收到取消请求：停止后续项目，并删除本次已备份的目录' 'warn'
            try { Remove-Item -LiteralPath $cancelFlag -Force -ErrorAction SilentlyContinue } catch { }
            Remove-TreeFast $dir
            throw '已取消备份（本次备份目录已删除）'
        }
        switch ($it) {
            'system' {
                Set-Stage '采集系统信息' $pct
                Add-Log '▶ 系统信息' 'step'
                try {
                    # 全部改用注册表 / .NET / 外部命令（带超时），避免 WMI 卡住整个任务
                    $osKey = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction SilentlyContinue
                    $bios = Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\BIOS' -ErrorAction SilentlyContinue
                    $cpuInfo = Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0' -ErrorAction SilentlyContinue
                    $sb = New-Object System.Text.StringBuilder
                    [void]$sb.AppendLine('重装前系统信息')
                    [void]$sb.AppendLine('=' * 60)
                    [void]$sb.AppendLine("采集时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
                    [void]$sb.AppendLine("计算机名：$env:COMPUTERNAME")
                    [void]$sb.AppendLine("当前用户：$env:USERDOMAIN\$env:USERNAME")
                    [void]$sb.AppendLine("操作系统：$($osKey.ProductName)  $($osKey.DisplayVersion)  Build $($osKey.CurrentBuild).$($osKey.UBR)")
                    [void]$sb.AppendLine("系统架构：$env:PROCESSOR_ARCHITECTURE    64 位系统：$([Environment]::Is64BitOperatingSystem)")
                    [void]$sb.AppendLine("安装时间（Unix）：$($osKey.InstallDate)")
                    [void]$sb.AppendLine("制造商/型号：$($bios.SystemManufacturer) $($bios.SystemProductName)")
                    [void]$sb.AppendLine("序列号：$($bios.SystemSerialNumber)")
                    [void]$sb.AppendLine("BIOS：$($bios.BIOSVersion)  $($bios.BIOSReleaseDate)")
                    [void]$sb.AppendLine("处理器：$($cpuInfo.ProcessorNameString.Trim())")
                    [void]$sb.AppendLine("逻辑处理器：$env:NUMBER_OF_PROCESSORS")
                    [void]$sb.AppendLine("域/工作组：$env:USERDOMAIN")
                    [void]$sb.AppendLine('')
                    [void]$sb.AppendLine('逻辑磁盘：')
                    try {
                        foreach ($d in [IO.DriveInfo]::GetDrives()) {
                            if (-not $d.IsReady) { continue }
                            [void]$sb.AppendLine(("  {0}  {1}  可用 {2} / 总计 {3}" -f $d.Name, $d.DriveFormat, (Get-ReSizeText $d.AvailableFreeSpace), (Get-ReSizeText $d.TotalSize)))
                        }
                    } catch { }
                    [void]$sb.AppendLine('')
                    [void]$sb.AppendLine('物理磁盘：')
                    $dd = Invoke-Capture 'wmic.exe' 'diskdrive get Model,Size,InterfaceType,SerialNumber /format:list' 45000
                    [void]$sb.AppendLine($dd.text)
                    [void]$sb.AppendLine('')
                    [void]$sb.AppendLine('已安装更新（最近 40 个）：')
                    $hf = Invoke-Capture 'wmic.exe' 'qfe get HotFixID,InstalledOn,Description /format:csv' 90000
                    [void]$sb.AppendLine($hf.text)
                    [void]$sb.AppendLine('')
                    [void]$sb.AppendLine('BitLocker 状态：')
                    $bl = Invoke-Capture 'manage-bde.exe' '-status' 30000
                    [void]$sb.AppendLine($bl.text)
                    Write-ReFile (Join-Path $dir '01_系统信息\系统信息.txt') $sb.ToString()
                    [void]$summary.Add('系统信息：已生成 系统信息.txt')
                } catch { [void]$fail.Add('系统信息：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
            }
            'drivers' {
                Set-Stage '导出驱动包（pnputil）' $pct
                Add-Log '▶ 导出驱动包' 'step'
                $dd = Join-Path $dir '02_驱动包'
                $r = Invoke-Capture 'pnputil.exe' "/export-driver * `"$dd`"" 1200000
                Add-Log $r.text $(if ($r.code -eq 0) { 'info' } else { 'warn' })
                $n = @(Get-ChildItem -LiteralPath $dd -Directory -ErrorAction SilentlyContinue).Count
                if ($n -eq 0) {
                    Add-Log 'pnputil 未导出驱动，尝试 DISM 兜底' 'warn'
                    $r2 = Invoke-Capture 'dism.exe' "/online /export-driver /destination:`"$dd`"" 1800000
                    Add-Log $r2.text $(if ($r2.code -eq 0) { 'info' } else { 'warn' })
                    $n = @(Get-ChildItem -LiteralPath $dd -Directory -ErrorAction SilentlyContinue).Count
                }
                if ($n -gt 0) { [void]$summary.Add("驱动包：$n 个驱动目录（还原：pnputil /add-driver `"02_驱动包\*\*.inf`" /subdirs /install）") }
                else { [void]$fail.Add('驱动包：未导出任何驱动（可能需要管理员权限）') }
            }
            'software' {
                Set-Stage '导出软件清单' $pct
                Add-Log '▶ 已安装软件清单' 'step'
                $rows = @()
                $paths = @(
                    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
                    'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
                    'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*'
                )
                foreach ($p in $paths) {
                    try {
                        Get-ItemProperty $p -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName } | ForEach-Object {
                            $rows += [pscustomobject]@{
                                名称 = $_.DisplayName; 版本 = $_.DisplayVersion; 发布者 = $_.Publisher
                                安装日期 = $_.InstallDate; 安装位置 = $_.InstallLocation; 来源 = $p
                            }
                        }
                    } catch { }
                }
                $rows = @($rows | Sort-Object 名称 -Unique)
                $csv = Join-Path $dir '03_软件清单\已安装软件.csv'
                if ($rows.Count -gt 0) {
                    $rows | Export-Csv -LiteralPath $csv -NoTypeInformation -Encoding UTF8
                    Add-Log "  已导出 $($rows.Count) 个软件" 'ok'
                }
                $wg = Invoke-Capture 'cmd.exe' '/c winget list --accept-source-agreements' 120000
                if ($wg.code -eq 0 -and $wg.text.Trim().Length -gt 0) {
                    Write-ReFile (Join-Path $dir '03_软件清单\winget清单.txt') $wg.text
                }
                [void]$summary.Add("软件清单：$($rows.Count) 个已安装软件")
            }
            'network' {
                Set-Stage '导出网络配置' $pct
                Add-Log '▶ 网络配置' 'step'
                $nd = Join-Path $dir '04_网络配置'
                $ip = Invoke-Capture 'ipconfig.exe' '/all' 60000
                Write-ReFile (Join-Path $nd 'ipconfig_all.txt') $ip.text
                $rt = Invoke-Capture 'cmd.exe' '/c route print' 60000
                Write-ReFile (Join-Path $nd '路由表.txt') $rt.text
                $dmp = Invoke-Capture 'cmd.exe' '/c netsh -c interface dump' 60000
                Write-ReFile (Join-Path $nd 'netsh接口配置.txt') $dmp.text
                $wlan = Invoke-Capture 'cmd.exe' '/c netsh wlan show profiles' 60000
                Write-ReFile (Join-Path $nd 'WiFi配置清单.txt') $wlan.text
                try {
                    $wdir = Join-Path $nd 'WiFi配置'
                    if (-not (Test-Path $wdir)) { New-Item -ItemType Directory -Force -Path $wdir | Out-Null }
                    Invoke-Capture 'cmd.exe' "/c netsh wlan export profile folder=`"$wdir`" key=clear" 120000 | Out-Null
                } catch { }
                $hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
                if (Test-Path $hosts) { try { Copy-Item -LiteralPath $hosts -Destination (Join-Path $nd 'hosts.txt') -Force } catch { } }
                $lm = Invoke-Capture 'cmd.exe' '/c net use' 30000
                Write-ReFile (Join-Path $nd '映射驱动器.txt') $lm.text
                $arp = Invoke-Capture 'cmd.exe' '/c arp -a' 30000
                Write-ReFile (Join-Path $nd 'ARP表.txt') $arp.text
                try {
                    $px = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' -ErrorAction SilentlyContinue
                    Write-ReFile (Join-Path $nd '代理设置.txt') ("ProxyEnable=" + $px.ProxyEnable + "`r`nProxyServer=" + $px.ProxyServer + "`r`nAutoConfigURL=" + $px.AutoConfigURL)
                } catch { }
                [void]$summary.Add('网络配置：IP / 路由 / WiFi / hosts / 映射驱动器 / 代理')
            }
            'registry' {
                Set-Stage '导出注册表关键项' $pct
                Add-Log '▶ 注册表关键项' 'step'
                $rd = Join-Path $dir '05_注册表'
                $keys = @(
                    @{ p = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; f = 'HKLM_Run.reg' },
                    @{ p = 'HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'; f = 'HKLM_Run_WOW64.reg' },
                    @{ p = 'HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; f = 'HKCU_Run.reg' },
                    @{ p = 'HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment'; f = 'HKLM_环境变量.reg' },
                    @{ p = 'HKCU\Environment'; f = 'HKCU_环境变量.reg' },
                    @{ p = 'HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer'; f = 'HKCU_资源管理器.reg' }
                )
                $okc = 0
                foreach ($k in $keys) {
                    $r = Invoke-Capture 'reg.exe' ("export `"{0}`" `"{1}`" /y" -f $k.p, (Join-Path $rd $k.f)) 60000
                    if ($r.code -eq 0) { $okc++ } else { Add-Log ("  导出失败 " + $k.p) 'warn' }
                }
                [void]$summary.Add("注册表：导出 $okc 个关键分支")
            }
            'users' {
                Set-Stage '统计用户资料' $pct
                Add-Log '▶ 用户资料清单' 'step'
                $ud = Join-Path $dir '06_用户资料清单'
                $folders = @('Desktop', 'Documents', 'Pictures', 'Downloads', 'Favorites', 'Videos', 'Music')
                $lines = New-Object System.Text.StringBuilder
                [void]$lines.AppendLine('用户资料清单（只统计，不复制文件；请手工复制到移动硬盘）')
                [void]$lines.AppendLine('=' * 70)
                $roots = @()
                try {
                    $usersRoot = Join-Path (Split-Path -Qualifier $env:SystemRoot) 'Users'
                    if (Test-Path -LiteralPath $usersRoot) {
                        foreach ($d in (Get-ChildItem -LiteralPath $usersRoot -Directory -ErrorAction SilentlyContinue)) {
                            if ($d.Name -in @('Public', 'Default', 'Default User', 'All Users')) { continue }
                            $roots += $d.FullName
                        }
                    }
                } catch { }
                if ($roots.Count -eq 0) { $roots = @($env:USERPROFILE) }
                foreach ($root in $roots) {
                    if ([string]::IsNullOrWhiteSpace($root)) { continue }
                    $name = Split-Path -Leaf $root
                    [void]$lines.AppendLine('')
                    [void]$lines.AppendLine("用户：$name   （$root）")
                    foreach ($f in $folders) {
                        $p = Join-Path $root $f
                        if (-not (Test-Path -LiteralPath $p)) { continue }
                        try {
                            $files = @(Get-ChildItem -LiteralPath $p -File -Recurse -ErrorAction SilentlyContinue)
                            $size = ($files | Measure-Object -Property Length -Sum).Sum
                            [void]$lines.AppendLine(("  {0,-10} {1,6} 个文件  {2}" -f $f, $files.Count, (Get-ReSizeText ([double]$size))))
                        } catch {
                            [void]$lines.AppendLine(("  {0,-10} 读取失败：{1}" -f $f, $_.Exception.Message))
                        }
                    }
                    # 用户目录下常见业务数据（微信 / QQ / 企业微信）
                    foreach ($k in @('Documents\WeChat Files', 'Documents\Tencent Files', 'Documents\WXWork', 'AppData\Local\WeChat')) {
                        $p = Join-Path $root $k
                        if (Test-Path -LiteralPath $p) { [void]$lines.AppendLine("  业务数据：$k  ← 记得单独备份") }
                    }
                }
                [void]$lines.AppendLine('')
                [void]$lines.AppendLine('提醒：桌面 / 文档 / 图片 / 下载 / 收藏夹 建议整体复制；微信、QQ 接收文件默认在「文档」下。')
                Write-ReFile (Join-Path $ud '用户资料清单.txt') $lines.ToString()
                [void]$summary.Add('用户资料：已统计各用户目录占用（需手工复制文件）')
            }
            'activation' {
                Set-Stage '采集激活信息' $pct
                Add-Log '▶ 激活信息' 'step'
                $ad = Join-Path $dir '07_激活信息'
                $r1 = Invoke-Capture 'cmd.exe' '/c cscript //nologo %windir%\system32\slmgr.vbs /dli' 60000
                Write-ReFile (Join-Path $ad 'Windows激活状态.txt') $r1.text
                $r2 = Invoke-Capture 'cmd.exe' '/c cscript //nologo %windir%\system32\slmgr.vbs /dlv' 60000
                Write-ReFile (Join-Path $ad 'Windows激活详情.txt') $r2.text
                try {
                    $oa3 = (Get-CimInstance SoftwareLicensingService -ErrorAction Stop).OA3xOriginalProductKey
                    if ($oa3) { Write-ReFile (Join-Path $ad 'OEM密钥.txt') ("OEM 原始密钥（主板内嵌）：$oa3`r`n重装同版本系统会自动激活。") }
                } catch { }
                [void]$summary.Add('激活信息：Windows 激活状态 / 详情 / OEM 密钥（如有）')
            }
            'shares' {
                Set-Stage '导出共享与权限' $pct
                Add-Log '▶ 共享与权限' 'step'
                $sd = Join-Path $dir '08_共享与打印'
                $r = Invoke-Capture 'net.exe' 'share' 30000
                Write-ReFile (Join-Path $sd '共享清单.txt') ("共享列表（net share）`r`n" + ('=' * 60) + "`r`n" + $r.text)
                [void]$summary.Add('共享：共享名称与路径（net share）')
            }
            'printers' {
                Set-Stage '导出打印机清单' $pct
                Add-Log '▶ 打印机清单' 'step'
                $pd = Join-Path $dir '08_共享与打印'
                $r = Invoke-Capture 'wmic.exe' 'printer get Name,DriverName,PortName,Shared,ShareName /format:list' 60000
                Write-ReFile (Join-Path $pd '打印机清单.txt') ("打印机清单（wmic printer）`r`n" + ('=' * 60) + "`r`n" + $r.text)
                $rp = Invoke-Capture 'wmic.exe' 'porttcpip get Name,HostAddress,PortNumber /format:list' 45000
                Write-ReFile (Join-Path $pd '打印机端口.txt') $rp.text
                [void]$summary.Add('打印机：清单与 TCP/IP 端口')
            }
            'tasks' {
                Set-Stage '导出计划任务与服务' $pct
                Add-Log '▶ 计划任务与服务' 'step'
                $td = Join-Path $dir '09_计划任务与服务'
                $tk = Invoke-Capture 'schtasks.exe' '/query /fo CSV /v' 120000
                Write-ReFile (Join-Path $td '计划任务.csv') $tk.text
                $sv = Invoke-Capture 'wmic.exe' 'service where StartMode="Auto" get Name,DisplayName,State,PathName /format:list' 90000
                Write-ReFile (Join-Path $td '自启动服务.txt') $sv.text
                $su = Invoke-Capture 'wmic.exe' 'startup get Name,Command,Location,User /format:list' 60000
                Write-ReFile (Join-Path $td '开机启动项.txt') $su.text
                [void]$summary.Add('计划任务与服务：计划任务 / 自启服务 / 启动项')
            }
            default { Add-Log "未知备份项：$it" 'warn' }
        }
    }

    # ── 生成清单与还原说明 ──
    if (Test-Path -LiteralPath $cancelFlag) {
        Add-Log '已收到取消请求：删除本次已备份的目录' 'warn'
        try { Remove-Item -LiteralPath $cancelFlag -Force -ErrorAction SilentlyContinue } catch { }
        Remove-TreeFast $dir
        throw '已取消备份（本次备份目录已删除）'
    }
    Set-Stage '生成重装备份清单' 94
    $md = New-Object System.Text.StringBuilder
    [void]$md.AppendLine('# 重装系统 备份清单')
    [void]$md.AppendLine('')
    [void]$md.AppendLine(('- 备份时间：{0}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')))
    [void]$md.AppendLine(('- 计算机：{0} · 用户：{1}' -f $env:COMPUTERNAME, $env:USERNAME))
    [void]$md.AppendLine(('- 备份目录：{0}' -f $dir))
    [void]$md.AppendLine('')
    [void]$md.AppendLine('## 已备份内容')
    foreach ($s in $summary) { [void]$md.AppendLine('- ' + $s) }
    if ($fail.Count -gt 0) {
        [void]$md.AppendLine('')
        [void]$md.AppendLine('## 未完成 / 需人工处理')
        foreach ($f in $fail) { [void]$md.AppendLine('- ' + $f) }
    }
    [void]$md.AppendLine('')
    [void]$md.AppendLine('## 重装前最后检查')
    [void]$md.AppendLine('- [ ] 用户资料已复制到移动硬盘，并随机打开验证')
    [void]$md.AppendLine('- [ ] BitLocker 已关闭或已保存恢复密钥')
    [void]$md.AppendLine('- [ ] 已确认系统版本 / 位数 / 分区方案')
    [void]$md.AppendLine('- [ ] 已记录 IP / DNS / 计算机名 / 是否加域')
    [void]$md.AppendLine('')
    [void]$md.AppendLine('## 还原顺序')
    [void]$md.AppendLine('1. 装系统 → 2. 网卡/芯片组驱动 → 3. 其余驱动（驱动包目录） → 4. 运行库与更新')
    [void]$md.AppendLine('5. 按「已安装软件.csv」恢复软件 → 6. 网络与 hosts → 7. 账号/共享/打印机')
    [void]$md.AppendLine('8. 用户资料回迁 → 9. 激活 → 10. 一键体检')
    Write-ReFile (Join-Path $dir '重装备份清单.md') $md.ToString()

    $rs = New-Object System.Text.StringBuilder
    [void]$rs.AppendLine('# 重装后还原说明')
    [void]$rs.AppendLine('')
    [void]$rs.AppendLine(('本文件对应备份：{0}' -f $dir))
    [void]$rs.AppendLine('')
    [void]$rs.AppendLine('## 一、还原驱动')
    [void]$rs.AppendLine('```')
    [void]$rs.AppendLine('pnputil /add-driver "' + (Join-Path $dir '02_驱动包') + '\*\*.inf" /subdirs /install')
    [void]$rs.AppendLine('```')
    [void]$rs.AppendLine('也可以在「驱动备份」模块里选择「02_驱动包」整个目录导入。')
    [void]$rs.AppendLine('')
    [void]$rs.AppendLine('## 二、还原网络')
    [void]$rs.AppendLine('- 静态 IP：按 04_网络配置\ipconfig_all.txt 手工填回，或导入 netsh接口配置.txt 中的命令。')
    [void]$rs.AppendLine('- WiFi：netsh wlan add profile filename="04_网络配置\WiFi配置\xxx.xml" user=all')
    [void]$rs.AppendLine('- hosts：把 04_网络配置\hosts.txt 覆盖回 C:\Windows\System32\drivers\etc\hosts')
    [void]$rs.AppendLine('- 映射驱动器：按 04_网络配置\映射驱动器.txt 用 net use 重建。')
    [void]$rs.AppendLine('')
    [void]$rs.AppendLine('## 三、还原软件')
    [void]$rs.AppendLine('- 打开 03_软件清单\已安装软件.csv，按名称与版本逐个安装。')
    [void]$rs.AppendLine('- winget 用户可用 03_软件清单\winget清单.txt 对照。')
    [void]$rs.AppendLine('')
    [void]$rs.AppendLine('## 四、还原共享与打印')
    [void]$rs.AppendLine('- 「共享管家」按 08_共享与打印\共享与权限.txt 重建共享与权限。')
    [void]$rs.AppendLine('- 「打印雷达」按 打印机清单.csv / 端口 / 驱动 重新安装打印机。')
    [void]$rs.AppendLine('')
    [void]$rs.AppendLine('## 五、用户资料')
    [void]$rs.AppendLine('- 按 06_用户资料清单\用户资料清单.txt 把桌面/文档/图片/下载/收藏夹放回原路径。')
    [void]$rs.AppendLine('- 微信/QQ 文件目录要单独确认（默认在「文档」下）。')
    [void]$rs.AppendLine('')
    [void]$rs.AppendLine('## 六、激活')
    [void]$rs.AppendLine('- 品牌机：装同版本系统联网自动激活（数字许可证绑定主板）。')
    [void]$rs.AppendLine('- 零售密钥：按 07_激活信息 里的信息重新输入。')
    Write-ReFile (Join-Path $dir '还原说明.md') $rs.ToString()

    $files = @(Get-ChildItem -LiteralPath $dir -File -Recurse -ErrorAction SilentlyContinue)
    $size = ($files | Measure-Object -Property Length -Sum).Sum
    Add-Log ("备份完成：{0} 个文件，{1}" -f $files.Count, (Get-ReSizeText ([double]$size))) 'ok'
    Complete-Task ([pscustomobject]@{
        folder = $dir
        files  = $files.Count
        size   = [double]$size
        sizeText = (Get-ReSizeText ([double]$size))
        items  = @($items)
        summary = @($summary)
        failed = @($fail)
        report = (Join-Path $dir '重装备份清单.md')
        restore = (Join-Path $dir '还原说明.md')
    })
}

# ═══════════════════════════════════════════════════════════
#  一键还原（v10.7 新增）
#  把备份目录里的驱动包 / hosts / WiFi / 注册表 / 网络接口写回当前系统
#  还原前先导出当前状态到「还原回滚_*」目录，出问题可手工回滚
# ═══════════════════════════════════════════════════════════

function Export-ReRollback([string]$dir) {
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $nd = Join-Path $dir '网络配置'
    $rd = Join-Path $dir '注册表'
    foreach ($p in @($nd, $rd)) { if (-not (Test-Path -LiteralPath $p)) { New-Item -ItemType Directory -Force -Path $p | Out-Null } }

    $hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
    if (Test-Path -LiteralPath $hosts) {
        try { Copy-Item -LiteralPath $hosts -Destination (Join-Path $nd 'hosts.txt') -Force } catch { }
    }
    $dump = Invoke-Capture 'cmd.exe' '/c netsh -c interface dump' 60000
    Write-ReFile (Join-Path $nd 'netsh接口配置.txt') $dump.text
    $ip = Invoke-Capture 'ipconfig.exe' '/all' 60000
    Write-ReFile (Join-Path $nd 'ipconfig_all.txt') $ip.text
    $keys = @(
        @{ p = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; f = 'HKLM_Run.reg' },
        @{ p = 'HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'; f = 'HKLM_Run_WOW64.reg' },
        @{ p = 'HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; f = 'HKCU_Run.reg' },
        @{ p = 'HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment'; f = 'HKLM_环境变量.reg' },
        @{ p = 'HKCU\Environment'; f = 'HKCU_环境变量.reg' }
    )
    foreach ($k in $keys) {
        Invoke-Capture 'reg.exe' ("export `"{0}`" `"{1}`" /y" -f $k.p, (Join-Path $rd $k.f)) 60000 | Out-Null
    }

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('# 还原前回滚快照')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine(('- 生成时间：{0}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')))
    [void]$sb.AppendLine('- 本目录是执行「一键还原」之前自动导出的当前系统状态，用于回滚。')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('## 回滚 hosts')
    [void]$sb.AppendLine('把 网络配置\hosts.txt 覆盖回 C:\Windows\System32\drivers\etc\hosts')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('## 回滚网络')
    [void]$sb.AppendLine('netsh -f "' + (Join-Path $nd 'netsh接口配置.txt') + '"')
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine('## 回滚注册表')
    [void]$sb.AppendLine('reg import "注册表\HKLM_Run.reg"')
    Write-ReFile (Join-Path $dir '回滚说明.md') $sb.ToString()
}

function Invoke-ReinstallRestore {
    $dir = [string]$script:Args.dir
    $items = @($script:Args.items)
    if ([string]::IsNullOrWhiteSpace($dir) -or -not (Test-Path -LiteralPath $dir)) { throw ('备份目录不存在：' + $dir) }
    $dir = [IO.Path]::GetFullPath($dir)
    Add-Log "备份目录：$dir"
    Add-Log ("还原项目：" + ($items -join ', '))

    $cancelFlag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_reinstall_restore_cancel.flag'
    $rollback = Join-Path $script:DataDir ('reinstall\还原回滚_{0}_{1}' -f $env:COMPUTERNAME, (Get-Date -Format 'yyyyMMdd_HHmmss'))
    Set-Stage '导出还原前快照' 3
    Add-Log '▶ 导出还原前快照（可回滚）' 'step'
    Export-ReRollback $rollback
    Add-Log "  回滚目录：$rollback" 'ok'

    $ok = New-Object System.Collections.ArrayList
    $bad = New-Object System.Collections.ArrayList
    $i = 0
    $total = [Math]::Max(1, $items.Count)

    foreach ($it in $items) {
        $i++
        $pct = [int](5 + 90 * ($i - 1) / $total)
        if (Test-Path -LiteralPath $cancelFlag) {
            Add-Log '已收到取消请求：停止后续还原项目' 'warn'
            break
        }
        switch ($it) {
            'drivers' {
                Set-Stage '安装驱动包' $pct
                Add-Log '▶ 安装驱动包（pnputil /add-driver）' 'step'
                $pat = Join-Path $dir '02_驱动包\*.inf'
                $r = Invoke-Capture 'pnputil.exe' "/add-driver `"$pat`" /subdirs /install" 1800000
                if ($r.code -eq 0) { [void]$ok.Add('驱动包'); Add-Log '  驱动安装完成' 'ok' }
                else { [void]$bad.Add('驱动包：' + $r.text.Trim()); Add-Log $r.text 'warn' }
            }
            'hosts' {
                Set-Stage '还原 hosts' $pct
                Add-Log '▶ 还原 hosts' 'step'
                try {
                    $src = Join-Path $dir '04_网络配置\hosts.txt'
                    $dst = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
                    Copy-Item -LiteralPath $src -Destination $dst -Force
                    [void]$ok.Add('hosts')
                    Add-Log "  已覆盖 $dst" 'ok'
                } catch { [void]$bad.Add('hosts：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
            }
            'wifi' {
                Set-Stage '导入 WiFi 配置' $pct
                Add-Log '▶ 导入 WiFi 配置' 'step'
                $wdir = Join-Path $dir '04_网络配置\WiFi配置'
                $xmls = @(Get-ChildItem -LiteralPath $wdir -Filter '*.xml' -File -Recurse -ErrorAction SilentlyContinue)
                $good = 0; $fail = 0
                foreach ($x in $xmls) {
                    if (Test-Path -LiteralPath $cancelFlag) { break }
                    $r = Invoke-Capture 'netsh.exe' ("wlan add profile filename=`"{0}`" user=all" -f $x.FullName) 60000
                    if ($r.code -eq 0) { $good++ } else { $fail++; Add-Log ("  " + $x.Name + ' 导入失败：' + $r.text) 'warn' }
                }
                if ($good -gt 0) { [void]$ok.Add("WiFi $good 个") }
                if ($fail -gt 0) { [void]$bad.Add("WiFi 失败 $fail 个") }
                Add-Log ("  已导入 {0} 个，失败 {1} 个" -f $good, $fail) $(if ($fail -eq 0) { 'ok' } else { 'warn' })
            }
            'registry' {
                Set-Stage '导入注册表关键项' $pct
                Add-Log '▶ 导入注册表关键项' 'step'
                $rd = Join-Path $dir '05_注册表'
                $regs = @(Get-ChildItem -LiteralPath $rd -Filter '*.reg' -File -Recurse -ErrorAction SilentlyContinue)
                $good = 0; $fail = 0
                foreach ($x in $regs) {
                    if (Test-Path -LiteralPath $cancelFlag) { break }
                    $r = Invoke-Capture 'reg.exe' ("import `"{0}`"" -f $x.FullName) 60000
                    if ($r.code -eq 0) { $good++ } else { $fail++; Add-Log ("  " + $x.Name + ' 导入失败：' + $r.text) 'warn' }
                }
                if ($good -gt 0) { [void]$ok.Add("注册表 $good 项") }
                if ($fail -gt 0) { [void]$bad.Add("注册表失败 $fail 项") }
                Add-Log ("  已导入 {0} 个，失败 {1} 个" -f $good, $fail) $(if ($fail -eq 0) { 'ok' } else { 'warn' })
            }
            'network' {
                Set-Stage '导入网络接口配置' $pct
                Add-Log '▶ 导入网络接口配置（netsh）' 'step'
                $dumpFile = Join-Path $dir '04_网络配置\netsh接口配置.txt'
                $r = Invoke-Capture 'netsh.exe' ("-f `"{0}`"" -f $dumpFile) 120000
                if ($r.code -eq 0) { [void]$ok.Add('网络接口配置'); Add-Log '  已导入接口配置' 'ok' }
                else { [void]$bad.Add('网络接口配置：' + $r.text.Trim()); Add-Log $r.text 'warn' }
            }
            default { Add-Log "未知还原项：$it" 'warn' }
        }
    }

    $cancelled = Test-Path -LiteralPath $cancelFlag
    if ($cancelled) { try { Remove-Item -LiteralPath $cancelFlag -Force -ErrorAction SilentlyContinue } catch { } }
    Set-Stage '还原完成' 99
    $msg = $(if ($cancelled) { '已取消' } else { '还原结束' })
    Add-Log ("{0}：成功 {1} 项，失败 {2} 项" -f $msg, $ok.Count, $bad.Count) $(if ($bad.Count -eq 0 -and -not $cancelled) { 'ok' } else { 'warn' })

    Complete-Task ([pscustomobject]@{
        dir      = $dir
        cancelled = $cancelled
        ok       = @($ok)
        failed   = @($bad)
        rollback = $rollback
        tips     = '驱动安装完建议重启一次；软件、共享、打印机请按「还原方案」继续手工恢复。'
    })
}
