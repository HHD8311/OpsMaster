# ═══════════════════════════════════════════════════════════
#  重装方案 · 后台备份执行器（v11.0 细化：二级子项 / 文件级还原）
#  由 Worker.ps1 以 Kind=reinstallbackup / reinstallrestore 调用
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

# ── FR-1 子项定义（与 Api.Reinstall.ps1 的 Get-ReBackupSubs 保持一致） ──
function Get-ReBackupSubDefs {
    return @(
        [pscustomobject]@{ id = 'system'; subs = @(
            [pscustomobject]@{ id = 'os'; name = '系统版本/补丁' },
            [pscustomobject]@{ id = 'host'; name = '主机名/域/工作组' },
            [pscustomobject]@{ id = 'hardware'; name = 'CPU/内存/主板/BIOS' },
            [pscustomobject]@{ id = 'disk'; name = '磁盘与分区' },
            [pscustomobject]@{ id = 'hotfix'; name = '补丁列表' } ) },
        [pscustomobject]@{ id = 'drivers'; subs = @(
            [pscustomobject]@{ id = 'thirdparty'; name = '第三方驱动包' },
            [pscustomobject]@{ id = 'log'; name = '导出日志' } ) },
        [pscustomobject]@{ id = 'software'; subs = @(
            [pscustomobject]@{ id = 'csv'; name = '已安装软件 CSV' },
            [pscustomobject]@{ id = 'winget'; name = 'winget 清单' } ) },
        [pscustomobject]@{ id = 'network'; subs = @(
            [pscustomobject]@{ id = 'ipconfig'; name = 'IP/DNS/路由/ARP/netsh 接口' },
            [pscustomobject]@{ id = 'wifi'; name = 'WiFi 配置 XML' },
            [pscustomobject]@{ id = 'hosts'; name = 'hosts 文件' },
            [pscustomobject]@{ id = 'drives'; name = '映射驱动器' },
            [pscustomobject]@{ id = 'proxy'; name = '代理设置' } ) },
        [pscustomobject]@{ id = 'registry'; subs = @(
            [pscustomobject]@{ id = 'run-hklm'; name = 'HKLM 运行项' },
            [pscustomobject]@{ id = 'run-wow64'; name = 'HKLM 32 位运行项' },
            [pscustomobject]@{ id = 'run-hkcu'; name = 'HKCU 运行项' },
            [pscustomobject]@{ id = 'env-hklm'; name = '系统环境变量' },
            [pscustomobject]@{ id = 'env-hkcu'; name = '用户环境变量' } ) },
        [pscustomobject]@{ id = 'users'; subs = @(
            [pscustomobject]@{ id = 'desktop'; name = '桌面' },
            [pscustomobject]@{ id = 'documents'; name = '文档' },
            [pscustomobject]@{ id = 'pictures'; name = '图片' },
            [pscustomobject]@{ id = 'downloads'; name = '下载' },
            [pscustomobject]@{ id = 'favorites'; name = '收藏夹' } ) },
        [pscustomobject]@{ id = 'activation'; subs = @(
            [pscustomobject]@{ id = 'dli'; name = '激活状态（dli）' },
            [pscustomobject]@{ id = 'dlv'; name = '激活详情（dlv）' },
            [pscustomobject]@{ id = 'oem'; name = 'OEM 密钥' } ) },
        [pscustomobject]@{ id = 'shares'; subs = @(
            [pscustomobject]@{ id = 'list'; name = '共享列表' },
            [pscustomobject]@{ id = 'perm'; name = '共享权限' },
            [pscustomobject]@{ id = 'sessions'; name = '连接会话' } ) },
        [pscustomobject]@{ id = 'printers'; subs = @(
            [pscustomobject]@{ id = 'printers'; name = '打印机清单' },
            [pscustomobject]@{ id = 'ports'; name = '打印机端口' },
            [pscustomobject]@{ id = 'drivers'; name = '驱动型号' } ) },
        [pscustomobject]@{ id = 'tasks'; subs = @(
            [pscustomobject]@{ id = 'tasks'; name = '计划任务' },
            [pscustomobject]@{ id = 'services'; name = '自启服务' },
            [pscustomobject]@{ id = 'startup'; name = '启动项' } ) }
    )
}

# 兼容 hashtable 与 PSCustomObject 两种负载形态
function Get-ReSubArgMap {
    $h = @{}
    $raw = $null
    try { $raw = $script:Args.subs } catch { $raw = $null }
    if ($null -eq $raw) { return $h }
    if ($raw -is [System.Collections.IDictionary]) {
        foreach ($k in $raw.Keys) {
            $vals = @()
            foreach ($v in @($raw[$k])) { if ($null -ne $v -and ("$v").Trim().Length -gt 0) { $vals += ("$v").Trim() } }
            $h[[string]$k] = $vals
        }
    } else {
        foreach ($p in $raw.PSObject.Properties) {
            $vals = @()
            foreach ($v in @($p.Value)) { if ($null -ne $v -and ("$v").Trim().Length -gt 0) { $vals += ("$v").Trim() } }
            $h[[string]$p.Name] = $vals
        }
    }
    return $h
}

# 取某大类选中的子项；map 中缺该大类键（旧请求）= 全部；显式空数组 = 一个都不选
function Get-ReCatSubs($map, $defs, [string]$cat) {
    $all = @()
    $d = $defs | Where-Object { $_.id -eq $cat } | Select-Object -First 1
    if ($d) { $all = @($d.subs | ForEach-Object { $_.id }) }
    if ($map.ContainsKey($cat)) {
        return @($map[$cat] | Where-Object { $all -contains $_ })
    }
    return $all
}

function Get-ReSubDisplayName($defs, [string]$cat, [string]$id) {
    $d = $defs | Where-Object { $_.id -eq $cat } | Select-Object -First 1
    if ($d) {
        $s = $d.subs | Where-Object { $_.id -eq $id } | Select-Object -First 1
        if ($s) { return [string]$s.name }
    }
    return $id
}

# ── 用户资料：已知文件夹解析（.NET + User Shell Folders + OneDrive 重定向） ──
function Get-ReUserProfileRoots {
    $roots = @()
    try {
        $usersRoot = Join-Path (Split-Path -Qualifier $env:SystemRoot) 'Users'
        if (Test-Path -LiteralPath $usersRoot) {
            foreach ($d in (Get-ChildItem -LiteralPath $usersRoot -Directory -ErrorAction SilentlyContinue)) {
                if ($d.Name -in @('Public', 'Default', 'Default User', 'All Users', 'DefaultAppPool')) { continue }
                $roots += $d.FullName
            }
        }
    } catch { }
    if ($roots.Count -eq 0) { $roots = @($env:USERPROFILE) }
    return @($roots | Select-Object -Unique)
}

function Resolve-ReUserFolder([string]$root, $cfg) {
    $cands = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    $add = {
        param($p)
        if ($p) {
            try {
                $exp = [Environment]::ExpandEnvironmentVariables([string]$p)
                if (-not $seen.ContainsKey($exp.ToLowerInvariant()) -and (Test-Path -LiteralPath $exp)) {
                    $seen[$exp.ToLowerInvariant()] = $true
                    $cands.Add($exp)
                }
            } catch { }
        }
    }
    # 1) 当前用户：[Environment]::GetFolderPath
    if ($cfg.special -and ($root.TrimEnd('\') -ieq $env:USERPROFILE.TrimEnd('\'))) {
        try {
            $enum = [Environment+SpecialFolder]$cfg.special
            & $add ([Environment]::GetFolderPath($enum))
        } catch { }
    }
    # 2) ProfileList 找 SID，再读已加载注册表蜂巢里的 User Shell Folders
    try {
        $pl = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList'
        foreach ($sidKey in @(Get-ChildItem -LiteralPath $pl -ErrorAction SilentlyContinue)) {
            $ip = $null
            try { $ip = (Get-ItemProperty -LiteralPath $sidKey.PSPath -Name ProfileImagePath -ErrorAction SilentlyContinue).ProfileImagePath } catch { }
            if ($ip -and ($ip.TrimEnd('\') -ieq $root.TrimEnd('\'))) {
                $sid = Split-Path -Leaf $sidKey.PSPath
                $regPath = "Registry::HKEY_USERS\$sid\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"
                if (Test-Path -LiteralPath $regPath) {
                    $v = (Get-ItemProperty -LiteralPath $regPath -Name $cfg.reg -ErrorAction SilentlyContinue).$($cfg.reg)
                    & $add $v
                }
                break
            }
        }
    } catch { }
    # 3) 默认目录 + OneDrive / 中文目录兜底
    foreach ($rel in @($cfg.rel)) { & $add (Join-Path $root $rel) }
    if ($cands.Count -gt 0) { return $cands[0] }
    return $null
}

function Get-ReUserFolderConfig([string]$key) {
    switch ($key) {
        'desktop'    { return [pscustomobject]@{ special = 'Desktop';    reg = 'Desktop'; rel = @('Desktop', 'OneDrive\Desktop', '桌面', 'OneDrive\桌面') } }
        'documents'  { return [pscustomobject]@{ special = 'MyDocuments'; reg = 'Personal'; rel = @('Documents', 'OneDrive\Documents', '文档', 'OneDrive\文档') } }
        'pictures'   { return [pscustomobject]@{ special = 'MyPictures'; reg = 'My Pictures'; rel = @('Pictures', 'OneDrive\Pictures', '图片', 'OneDrive\图片') } }
        'downloads'  { return [pscustomobject]@{ special = ''; reg = '{374DE290-123F-4565-9164-39C4925E467B}'; rel = @('Downloads', 'OneDrive\Downloads', '下载', 'OneDrive\下载') } }
        'favorites'  { return [pscustomobject]@{ special = 'Favorites'; reg = 'Favorites'; rel = @('Favorites', 'OneDrive\Favorites', '收藏夹', 'OneDrive\收藏夹') } }
        default      { return $null }
    }
}

# 统计单个已知文件夹并写 txt，返回文件数（失败 -1）
function Write-ReUserFolderStats([string]$outFile, [string]$title, [string]$key, [bool]$businessHint) {
    $cfg = Get-ReUserFolderConfig $key
    if ($null -eq $cfg) { return -1 }
    $lines = New-Object System.Text.StringBuilder
    [void]$lines.AppendLine("用户资料 · $title（只统计，不复制文件；请手工复制到移动硬盘）")
    [void]$lines.AppendLine(('=' * 70))
    $roots = Get-ReUserProfileRoots
    foreach ($root in $roots) {
        if ([string]::IsNullOrWhiteSpace($root)) { continue }
        $name = Split-Path -Leaf $root
        $p = Resolve-ReUserFolder $root $cfg
        [void]$lines.AppendLine('')
        [void]$lines.AppendLine("用户：$name   （$root）")
        if (-not $p) {
            [void]$lines.AppendLine('  未找到该已知文件夹（可能已重定向或不存在）')
            continue
        }
        try {
            $files = @(Get-ChildItem -LiteralPath $p -File -Recurse -ErrorAction SilentlyContinue)
            $size = ($files | Measure-Object -Property Length -Sum).Sum
            [void]$lines.AppendLine(("  路径：{0}" -f $p))
            [void]$lines.AppendLine(("  {0,6} 个文件  {1}" -f $files.Count, (Get-ReSizeText ([double]$size))))
            if ($businessHint) {
                foreach ($k in @('WeChat Files', 'Tencent Files', 'WXWork')) {
                    $bp = Join-Path $p $k
                    if (Test-Path -LiteralPath $bp) { [void]$lines.AppendLine("  业务数据：$k  ← 记得单独备份（$bp）") }
                }
                $appdata = Join-Path $root 'AppData\Local\WeChat'
                if (Test-Path -LiteralPath $appdata) { [void]$lines.AppendLine("  业务数据：AppData\Local\WeChat  ← 记得单独备份") }
            }
        } catch {
            [void]$lines.AppendLine(("  读取失败：{0}" -f $_.Exception.Message))
        }
    }
    [void]$lines.AppendLine('')
    [void]$lines.AppendLine('提醒：建议整体复制该目录；微信 / QQ 接收文件默认在「文档」下。')
    Write-ReFile $outFile $lines.ToString()
    return $roots.Count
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

    $defs = Get-ReBackupSubDefs
    $subMap = Get-ReSubArgMap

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
        $sel = Get-ReCatSubs $subMap $defs $it
        switch ($it) {
            'system' {
                Set-Stage '采集系统信息' $pct
                Add-Log '▶ 系统信息' 'step'
                $sd = Join-Path $dir '01_系统信息'
                $osKey = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction SilentlyContinue
                $bios = Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\BIOS' -ErrorAction SilentlyContinue
                $cpuInfo = Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0' -ErrorAction SilentlyContinue

                if ($sel -contains 'os') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                        $sb = New-Object System.Text.StringBuilder
                        [void]$sb.AppendLine('操作系统版本与补丁概况')
                        [void]$sb.AppendLine('=' * 60)
                        [void]$sb.AppendLine("采集时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
                        [void]$sb.AppendLine("计算机名：$env:COMPUTERNAME")
                        [void]$sb.AppendLine("当前用户：$env:USERDOMAIN\$env:USERNAME")
                        [void]$sb.AppendLine("操作系统：$($osKey.ProductName)  $($osKey.DisplayVersion)  Build $($osKey.CurrentBuild).$($osKey.UBR)")
                        [void]$sb.AppendLine("系统架构：$env:PROCESSOR_ARCHITECTURE    64 位系统：$([Environment]::Is64BitOperatingSystem)")
                        [void]$sb.AppendLine("安装时间（Unix）：$($osKey.InstallDate)")
                        [void]$sb.AppendLine('')
                        [void]$sb.AppendLine('BitLocker 状态：')
                        try {
                            $bl = Invoke-Capture 'manage-bde.exe' '-status' 30000
                            [void]$sb.AppendLine($bl.text)
                        } catch { [void]$sb.AppendLine('（读取失败）') }
                        [void]$sb.AppendLine('')
                        [void]$sb.AppendLine('已安装更新（最近 40 个）：')
                        try {
                            $hf = Invoke-Capture 'wmic.exe' 'qfe get HotFixID,InstalledOn,Description /format:csv' 90000
                            [void]$sb.AppendLine($hf.text)
                        } catch { [void]$sb.AppendLine('（读取失败）') }
                        Write-ReFile (Join-Path $sd '系统版本.txt') $sb.ToString()
                        [void]$summary.Add('系统信息 · 系统版本/补丁：已写入 系统版本.txt')
                    } catch { [void]$fail.Add('系统信息·系统版本：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'host') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                        $hb = New-Object System.Text.StringBuilder
                        [void]$hb.AppendLine('主机名 / 域 / 工作组')
                        [void]$hb.AppendLine('=' * 60)
                        [void]$hb.AppendLine("计算机名：$env:COMPUTERNAME")
                        [void]$hb.AppendLine("当前用户：$env:USERDOMAIN\$env:USERNAME")
                        [void]$hb.AppendLine("用户域 DNS：$env:USERDNSDOMAIN")
                        try {
                            $cn = Invoke-Capture 'net.exe' 'config workstation' 30000
                            [void]$hb.AppendLine('')
                            [void]$hb.AppendLine($cn.text)
                        } catch { }
                        Write-ReFile (Join-Path $sd '主机名与域.txt') $hb.ToString()
                        [void]$summary.Add('系统信息 · 主机名/域/工作组：已写入 主机名与域.txt')
                    } catch { [void]$fail.Add('系统信息·主机名：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'hardware') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                        $memText = '未读取到'
                        try {
                            $ci = New-Object Microsoft.VisualBasic.Devices.ComputerInfo
                            $memText = ('{0:N1} GB' -f ($ci.TotalPhysicalMemory / 1GB))
                        } catch { }
                        $hb2 = New-Object System.Text.StringBuilder
                        [void]$hb2.AppendLine('CPU / 内存 / 主板 / BIOS 概要')
                        [void]$hb2.AppendLine('=' * 60)
                        [void]$hb2.AppendLine("制造商/型号：$($bios.SystemManufacturer) $($bios.SystemProductName)")
                        [void]$hb2.AppendLine("序列号：$($bios.SystemSerialNumber)")
                        [void]$hb2.AppendLine("BIOS：$($bios.BIOSVersion)  $($bios.BIOSReleaseDate)")
                        [void]$hb2.AppendLine("处理器：$($cpuInfo.ProcessorNameString.Trim())")
                        [void]$hb2.AppendLine("逻辑处理器：$env:NUMBER_OF_PROCESSORS")
                        [void]$hb2.AppendLine("物理内存：$memText")
                        Write-ReFile (Join-Path $sd '硬件概要.txt') $hb2.ToString()
                        [void]$summary.Add('系统信息 · CPU/内存/主板/BIOS：已写入 硬件概要.txt')
                    } catch { [void]$fail.Add('系统信息·硬件：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'disk') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                        $db = New-Object System.Text.StringBuilder
                        [void]$db.AppendLine('磁盘与分区')
                        [void]$db.AppendLine('=' * 60)
                        [void]$db.AppendLine('逻辑磁盘（DriveInfo）：')
                        try {
                            foreach ($d in [IO.DriveInfo]::GetDrives()) {
                                if (-not $d.IsReady) { continue }
                                [void]$db.AppendLine(("  {0}  {1}  可用 {2} / 总计 {3}" -f $d.Name, $d.DriveFormat, (Get-ReSizeText $d.AvailableFreeSpace), (Get-ReSizeText $d.TotalSize)))
                            }
                        } catch { }
                        [void]$db.AppendLine('')
                        [void]$db.AppendLine('PowerShell 驱动器（Get-PSDrive）：')
                        try {
                            foreach ($p in (Get-PSDrive -PSProvider FileSystem -ErrorAction SilentlyContinue)) {
                                [void]$db.AppendLine(("  {0}:  已用 {1} / 剩余 {2}" -f $p.Name, $(if ($p.Used) { Get-ReSizeText ([double]$p.Used) } else { '-' }), $(if ($p.Free) { Get-ReSizeText ([double]$p.Free) } else { '-' })))
                            }
                        } catch { }
                        [void]$db.AppendLine('')
                        [void]$db.AppendLine('物理磁盘：')
                        try {
                            $dd = Invoke-Capture 'wmic.exe' 'diskdrive get Model,Size,InterfaceType,SerialNumber /format:list' 45000
                            [void]$db.AppendLine($dd.text)
                        } catch { [void]$db.AppendLine('（读取失败）') }
                        Write-ReFile (Join-Path $sd '磁盘分区.txt') $db.ToString()
                        [void]$summary.Add('系统信息 · 磁盘与分区：已写入 磁盘分区.txt')
                    } catch { [void]$fail.Add('系统信息·磁盘：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'hotfix') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                        $csvPath = Join-Path $sd '补丁列表.csv'
                        $cnt = 0
                        try {
                            $hf = @(Get-HotFix -ErrorAction Stop | Sort-Object InstalledOn -Descending)
                            $cnt = $hf.Count
                            $hf | Select-Object HotFixID, Description, InstalledOn | Export-Csv -LiteralPath $csvPath -NoTypeInformation -Encoding UTF8
                        } catch {
                            $hf2 = Invoke-Capture 'wmic.exe' 'qfe get HotFixID,InstalledOn,Description /format:csv' 90000
                            Write-ReFile $csvPath $hf2.text
                        }
                        [void]$summary.Add("系统信息 · 补丁列表：已写入 补丁列表.csv（$cnt 条）")
                    } catch { [void]$fail.Add('系统信息·补丁列表：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
            }
            'drivers' {
                Set-Stage '导出驱动包（pnputil）' $pct
                Add-Log '▶ 导出驱动包' 'step'
                $dd = Join-Path $dir '02_驱动包'
                $exportText = ''
                $n = 0
                if ($sel -contains 'thirdparty') {
                    if (-not (Test-Path -LiteralPath $dd)) { New-Item -ItemType Directory -Force -Path $dd | Out-Null }
                    $r = Invoke-Capture 'pnputil.exe' "/export-driver * `"$dd`"" 1200000
                    $exportText = '[pnputil /export-driver] 返回码 ' + $r.code + "`r`n" + $r.text
                    Add-Log $r.text $(if ($r.code -eq 0) { 'info' } else { 'warn' })
                    $n = @(Get-ChildItem -LiteralPath $dd -Directory -ErrorAction SilentlyContinue).Count
                    if ($n -eq 0) {
                        Add-Log 'pnputil 未导出驱动，尝试 DISM 兜底' 'warn'
                        $r2 = Invoke-Capture 'dism.exe' "/online /export-driver /destination:`"$dd`"" 1800000
                        $exportText += "`r`n`r`n[DISM /online /export-driver] 返回码 " + $r2.code + "`r`n" + $r2.text
                        Add-Log $r2.text $(if ($r2.code -eq 0) { 'info' } else { 'warn' })
                        $n = @(Get-ChildItem -LiteralPath $dd -Directory -ErrorAction SilentlyContinue).Count
                    }
                    if ($n -gt 0) { [void]$summary.Add("驱动包 · 第三方驱动包：$n 个驱动目录（还原：pnputil /add-driver `"02_驱动包\目录\*.inf`" /subdirs /install）") }
                    else { [void]$fail.Add('驱动包：未导出任何驱动（可能需要管理员权限）') }
                }
                if ($sel -contains 'log') {
                    if ($exportText) {
                        Write-ReFile (Join-Path $dd '导出日志.txt') $exportText
                        [void]$summary.Add('驱动包 · 导出日志：已写入 导出日志.txt')
                    } else {
                        if (-not (Test-Path -LiteralPath $dd)) { New-Item -ItemType Directory -Force -Path $dd | Out-Null }
                        Write-ReFile (Join-Path $dd '导出日志.txt') '未执行第三方驱动导出（未选择「第三方驱动包」子项），故无导出日志。'
                        [void]$summary.Add('驱动包 · 导出日志：已写入说明（未选择驱动包子项）')
                    }
                }
            }
            'software' {
                Set-Stage '导出软件清单' $pct
                Add-Log '▶ 已安装软件清单' 'step'
                $sd3 = Join-Path $dir '03_软件清单'
                if ($sel -contains 'csv') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd3)) { New-Item -ItemType Directory -Force -Path $sd3 | Out-Null }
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
                        $csv = Join-Path $sd3 '已安装软件.csv'
                        if ($rows.Count -gt 0) {
                            $rows | Export-Csv -LiteralPath $csv -NoTypeInformation -Encoding UTF8
                            Add-Log "  已导出 $($rows.Count) 个软件" 'ok'
                        } else {
                            Write-ReFile $csv '未读取到已安装软件（注册表 Uninstall 项为空）。'
                        }
                        [void]$summary.Add("软件清单 · CSV：$($rows.Count) 个已安装软件")
                    } catch { [void]$fail.Add('软件清单·CSV：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'winget') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd3)) { New-Item -ItemType Directory -Force -Path $sd3 | Out-Null }
                        $wg = Invoke-Capture 'cmd.exe' '/c winget list --accept-source-agreements' 120000
                        if ($wg.code -eq 0 -and $wg.text.Trim().Length -gt 0) {
                            Write-ReFile (Join-Path $sd3 'winget清单.txt') $wg.text
                            [void]$summary.Add('软件清单 · winget：已写入 winget清单.txt')
                        } else {
                            Write-ReFile (Join-Path $sd3 'winget清单.txt') ("winget 清单获取失败或为空（退出码 $($wg.code)，可能未安装 winget）。`r`n`r`n" + $wg.text)
                            [void]$summary.Add('软件清单 · winget：获取失败，已写入降级说明')
                        }
                    } catch { [void]$fail.Add('软件清单·winget：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
            }
            'network' {
                Set-Stage '导出网络配置' $pct
                Add-Log '▶ 网络配置' 'step'
                $nd = Join-Path $dir '04_网络配置'
                if ($sel -contains 'ipconfig') {
                    try {
                        if (-not (Test-Path -LiteralPath $nd)) { New-Item -ItemType Directory -Force -Path $nd | Out-Null }
                        $ip = Invoke-Capture 'ipconfig.exe' '/all' 60000
                        Write-ReFile (Join-Path $nd 'ipconfig_all.txt') $ip.text
                        $rt = Invoke-Capture 'cmd.exe' '/c route print' 60000
                        Write-ReFile (Join-Path $nd '路由表.txt') $rt.text
                        $arp = Invoke-Capture 'cmd.exe' '/c arp -a' 30000
                        Write-ReFile (Join-Path $nd 'ARP表.txt') $arp.text
                        $dmp = Invoke-Capture 'cmd.exe' '/c netsh -c interface dump' 60000
                        Write-ReFile (Join-Path $nd 'netsh接口配置.txt') $dmp.text
                        [void]$summary.Add('网络配置 · IP/DNS/路由/ARP/netsh：已写入 ipconfig_all / 路由表 / ARP表 / netsh接口配置')
                    } catch { [void]$fail.Add('网络配置·ipconfig：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'wifi') {
                    try {
                        if (-not (Test-Path -LiteralPath $nd)) { New-Item -ItemType Directory -Force -Path $nd | Out-Null }
                        $wlan = Invoke-Capture 'cmd.exe' '/c netsh wlan show profiles' 60000
                        Write-ReFile (Join-Path $nd 'WiFi导出.txt') $wlan.text
                        $wdir = Join-Path $nd 'WiFi配置'
                        if (-not (Test-Path -LiteralPath $wdir)) { New-Item -ItemType Directory -Force -Path $wdir | Out-Null }
                        Invoke-Capture 'cmd.exe' "/c netsh wlan export profile folder=`"$wdir`" key=clear" 120000 | Out-Null
                        $xmln = @(Get-ChildItem -LiteralPath $wdir -Filter '*.xml' -File -ErrorAction SilentlyContinue).Count
                        [void]$summary.Add("网络配置 · WiFi：已导出清单与 $xmln 个配置 XML")
                    } catch { [void]$fail.Add('网络配置·WiFi：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'hosts') {
                    try {
                        if (-not (Test-Path -LiteralPath $nd)) { New-Item -ItemType Directory -Force -Path $nd | Out-Null }
                        $hosts = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
                        if (Test-Path -LiteralPath $hosts) {
                            Copy-Item -LiteralPath $hosts -Destination (Join-Path $nd 'hosts.txt') -Force
                            [void]$summary.Add('网络配置 · hosts：已复制 hosts.txt')
                        } else {
                            Write-ReFile (Join-Path $nd 'hosts.txt') '未找到系统 hosts 文件。'
                            [void]$summary.Add('网络配置 · hosts：系统 hosts 不存在，已写说明')
                        }
                    } catch { [void]$fail.Add('网络配置·hosts：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'drives') {
                    try {
                        if (-not (Test-Path -LiteralPath $nd)) { New-Item -ItemType Directory -Force -Path $nd | Out-Null }
                        $lm = Invoke-Capture 'cmd.exe' '/c net use' 30000
                        Write-ReFile (Join-Path $nd '映射驱动器.txt') $lm.text
                        [void]$summary.Add('网络配置 · 映射驱动器：已写入 映射驱动器.txt')
                    } catch { [void]$fail.Add('网络配置·映射驱动器：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'proxy') {
                    try {
                        if (-not (Test-Path -LiteralPath $nd)) { New-Item -ItemType Directory -Force -Path $nd | Out-Null }
                        $px = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' -ErrorAction SilentlyContinue
                        $pt = "ProxyEnable=" + $px.ProxyEnable + "`r`nProxyServer=" + $px.ProxyServer + "`r`nAutoConfigURL=" + $px.AutoConfigURL
                        Write-ReFile (Join-Path $nd '代理设置.txt') $pt
                        [void]$summary.Add('网络配置 · 代理：已写入 代理设置.txt')
                    } catch { [void]$fail.Add('网络配置·代理：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
            }
            'registry' {
                Set-Stage '导出注册表关键项' $pct
                Add-Log '▶ 注册表关键项' 'step'
                $rd = Join-Path $dir '05_注册表'
                $keys = @(
                    @{ id = 'run-hklm'; p = 'HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; f = 'HKLM_Run.reg' },
                    @{ id = 'run-wow64'; p = 'HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'; f = 'HKLM_Run_WOW64.reg' },
                    @{ id = 'run-hkcu'; p = 'HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; f = 'HKCU_Run.reg' },
                    @{ id = 'env-hklm'; p = 'HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment'; f = 'HKLM_环境变量.reg' },
                    @{ id = 'env-hkcu'; p = 'HKCU\Environment'; f = 'HKCU_环境变量.reg' }
                )
                $runKeys = @($keys | Where-Object { $sel -contains $_.id })
                if ($runKeys.Count -gt 0) {
                    if (-not (Test-Path -LiteralPath $rd)) { New-Item -ItemType Directory -Force -Path $rd | Out-Null }
                    $okc = 0
                    $names = @()
                    foreach ($k in $runKeys) {
                        $r = Invoke-Capture 'reg.exe' ("export `"{0}`" `"{1}`" /y" -f $k.p, (Join-Path $rd $k.f)) 60000
                        if ($r.code -eq 0) { $okc++; $names += (Get-ReSubDisplayName $defs 'registry' $k.id) }
                        else { Add-Log ("  导出失败 " + $k.p) 'warn' }
                    }
                    [void]$summary.Add(("注册表：已导出 {0}/{1} 个分支（{2}）" -f $okc, $keys.Count, ($names -join '、')))
                    if ($okc -lt $runKeys.Count) { [void]$fail.Add('注册表：部分分支导出失败，详见日志') }
                }
            }
            'users' {
                Set-Stage '统计用户资料' $pct
                Add-Log '▶ 用户资料清单' 'step'
                $ud = Join-Path $dir '06_用户资料清单'
                if ($sel.Count -gt 0 -and -not (Test-Path -LiteralPath $ud)) { New-Item -ItemType Directory -Force -Path $ud | Out-Null }
                if ($sel -contains 'desktop') {
                    Write-ReUserFolderStats (Join-Path $ud '桌面.txt') '桌面' 'desktop' $false | Out-Null
                    [void]$summary.Add('用户资料 · 桌面：已写入 桌面.txt')
                }
                if ($sel -contains 'documents') {
                    Write-ReUserFolderStats (Join-Path $ud '文档.txt') '文档' 'documents' $true | Out-Null
                    [void]$summary.Add('用户资料 · 文档：已写入 文档.txt（含微信/QQ 提示）')
                }
                if ($sel -contains 'pictures') {
                    Write-ReUserFolderStats (Join-Path $ud '图片.txt') '图片' 'pictures' $false | Out-Null
                    [void]$summary.Add('用户资料 · 图片：已写入 图片.txt')
                }
                if ($sel -contains 'downloads') {
                    Write-ReUserFolderStats (Join-Path $ud '下载.txt') '下载' 'downloads' $false | Out-Null
                    [void]$summary.Add('用户资料 · 下载：已写入 下载.txt')
                }
                if ($sel -contains 'favorites') {
                    Write-ReUserFolderStats (Join-Path $ud '收藏夹.txt') '收藏夹' 'favorites' $false | Out-Null
                    [void]$summary.Add('用户资料 · 收藏夹：已写入 收藏夹.txt')
                }
            }
            'activation' {
                Set-Stage '采集激活信息' $pct
                Add-Log '▶ 激活信息' 'step'
                $ad = Join-Path $dir '07_激活信息'
                if ($sel -contains 'dli') {
                    try {
                        if (-not (Test-Path -LiteralPath $ad)) { New-Item -ItemType Directory -Force -Path $ad | Out-Null }
                        $r1 = Invoke-Capture 'cmd.exe' '/c cscript //nologo %windir%\system32\slmgr.vbs /dli' 60000
                        Write-ReFile (Join-Path $ad 'Windows激活状态.txt') $r1.text
                        [void]$summary.Add('激活信息 · dli：已写入 Windows激活状态.txt')
                    } catch { [void]$fail.Add('激活信息·dli：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'dlv') {
                    try {
                        if (-not (Test-Path -LiteralPath $ad)) { New-Item -ItemType Directory -Force -Path $ad | Out-Null }
                        $r2 = Invoke-Capture 'cmd.exe' '/c cscript //nologo %windir%\system32\slmgr.vbs /dlv' 60000
                        Write-ReFile (Join-Path $ad 'Windows激活详情.txt') $r2.text
                        [void]$summary.Add('激活信息 · dlv：已写入 Windows激活详情.txt')
                    } catch { [void]$fail.Add('激活信息·dlv：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'oem') {
                    try {
                        if (-not (Test-Path -LiteralPath $ad)) { New-Item -ItemType Directory -Force -Path $ad | Out-Null }
                        $oemText = '未读取到 OEM 密钥（可能为数字许可证激活、虚拟机或非品牌机）。'
                        try {
                            $oa3 = (Get-CimInstance SoftwareLicensingService -ErrorAction Stop).OA3xOriginalProductKey
                            if ($oa3) { $oemText = "OEM 原始密钥（主板内嵌）：$oa3`r`n重装同版本系统会自动激活。" }
                        } catch { }
                        Write-ReFile (Join-Path $ad 'OEM密钥.txt') $oemText
                        [void]$summary.Add('激活信息 · OEM：已写入 OEM密钥.txt（无密钥时为提示说明）')
                    } catch { [void]$fail.Add('激活信息·OEM：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
            }
            'shares' {
                Set-Stage '导出共享与权限' $pct
                Add-Log '▶ 共享与权限' 'step'
                $sd = Join-Path $dir '08_共享与打印'
                if ($sel -contains 'list') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                        $r = Invoke-Capture 'net.exe' 'share' 30000
                        Write-ReFile (Join-Path $sd '共享清单.txt') ("共享列表（net share）`r`n" + ('=' * 60) + "`r`n" + $r.text)
                        [void]$summary.Add('共享与权限 · 共享列表：已写入 共享清单.txt')
                    } catch { [void]$fail.Add('共享·列表：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'perm') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                        $pl = New-Object System.Text.StringBuilder
                        [void]$pl.AppendLine('共享权限')
                        [void]$pl.AppendLine('=' * 60)
                        $okPerm = $false
                        try {
                            $shares = @(Get-SmbShare -ErrorAction Stop | Where-Object { -not $_.Special })
                            foreach ($s in $shares) {
                                [void]$pl.AppendLine('')
                                [void]$pl.AppendLine(("共享：{0}    路径：{1}" -f $s.Name, $s.Path))
                                try {
                                    $acc = @(Get-SmbShareAccess -Name $s.Name -ErrorAction SilentlyContinue)
                                    if ($acc.Count -gt 0) {
                                        foreach ($a in $acc) { [void]$pl.AppendLine(("  {0,-30} {1}" -f $a.AccountName, $a.AccessRight)) }
                                    } else {
                                        [void]$pl.AppendLine('  （未读取到访问规则，可能需要管理员权限）')
                                    }
                                } catch { [void]$pl.AppendLine('  权限读取失败：' + $_.Exception.Message) }
                            }
                            $okPerm = $true
                        } catch {
                            [void]$pl.AppendLine('Get-SmbShareAccess 不可用，使用注册表兜底（仅共享路径，不含 ACL 明细）：')
                            try {
                                $svc = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\LanmanServer\Shares' -ErrorAction SilentlyContinue
                                if ($svc) {
                                    foreach ($p in $svc.PSObject.Properties) {
                                        if ($p.Name -notlike 'PS*') { [void]$pl.AppendLine(("  {0} = {1}" -f $p.Name, $p.Value)) }
                                    }
                                }
                                [void]$pl.AppendLine('完整权限（安全描述符）可在「共享管家」模块查看，或在服务器管理器中核对。')
                            } catch { [void]$pl.AppendLine('注册表兜底也失败：' + $_.Exception.Message) }
                        }
                        Write-ReFile (Join-Path $sd '共享权限.txt') $pl.ToString()
                        [void]$summary.Add('共享与权限 · 权限：已写入 共享权限.txt')
                    } catch { [void]$fail.Add('共享·权限：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'sessions') {
                    try {
                        if (-not (Test-Path -LiteralPath $sd)) { New-Item -ItemType Directory -Force -Path $sd | Out-Null }
                        $sl = New-Object System.Text.StringBuilder
                        [void]$sl.AppendLine('SMB 连接会话')
                        [void]$sl.AppendLine('=' * 60)
                        try {
                            $sess = @(Get-SmbSession -ErrorAction Stop)
                            if ($sess.Count -eq 0) {
                                [void]$sl.AppendLine('当前没有 SMB 连接会话。')
                            } else {
                                foreach ($s in $sess) {
                                    [void]$sl.AppendLine(("  {0}  用户 {1}  客户端 {2}" -f $s.ClientComputerName, $s.ClientUserName, $s.NumOpens))
                                }
                            }
                        } catch {
                            [void]$sl.AppendLine('无法获取连接会话（可能需要管理员权限，或当前没有 SMB 会话）。')
                            [void]$sl.AppendLine($_.Exception.Message)
                        }
                        Write-ReFile (Join-Path $sd '连接会话.txt') $sl.ToString()
                        [void]$summary.Add('共享与权限 · 连接会话：已写入 连接会话.txt')
                    } catch { [void]$fail.Add('共享·会话：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
            }
            'printers' {
                Set-Stage '导出打印机清单' $pct
                Add-Log '▶ 打印机清单' 'step'
                $pd = Join-Path $dir '08_共享与打印'
                if ($sel -contains 'printers') {
                    try {
                        if (-not (Test-Path -LiteralPath $pd)) { New-Item -ItemType Directory -Force -Path $pd | Out-Null }
                        $pt = New-Object System.Text.StringBuilder
                        [void]$pt.AppendLine('打印机清单')
                        [void]$pt.AppendLine(('=' * 60))
                        try {
                            $list = @(Get-Printer -ErrorAction Stop)
                            if ($list.Count -gt 0) {
                                $list | Format-List Name, DriverName, PortName, Shared, ShareName, PrinterStatus | Out-String | ForEach-Object { [void]$pt.AppendLine($_) }
                            } else { [void]$pt.AppendLine('未读取到打印机。') }
                        } catch {
                            $r = Invoke-Capture 'wmic.exe' 'printer get Name,DriverName,PortName,Shared,ShareName /format:list' 60000
                            [void]$pt.AppendLine($r.text)
                        }
                        Write-ReFile (Join-Path $pd '打印机清单.txt') $pt.ToString()
                        [void]$summary.Add('打印机 · 清单：已写入 打印机清单.txt')
                    } catch { [void]$fail.Add('打印机·清单：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'ports') {
                    try {
                        if (-not (Test-Path -LiteralPath $pd)) { New-Item -ItemType Directory -Force -Path $pd | Out-Null }
                        $pp = New-Object System.Text.StringBuilder
                        [void]$pp.AppendLine('打印机端口')
                        [void]$pp.AppendLine(('=' * 60))
                        try {
                            $ports = @(Get-PrinterPort -ErrorAction Stop)
                            $ports | Format-List Name, PrinterHostAddress, PortNumber, Description | Out-String | ForEach-Object { [void]$pp.AppendLine($_) }
                        } catch {
                            [void]$pp.AppendLine('Get-PrinterPort 不可用，尝试 wmic / 注册表：')
                            $rp = Invoke-Capture 'wmic.exe' 'porttcpip get Name,HostAddress,PortNumber /format:list' 45000
                            [void]$pp.AppendLine($rp.text)
                        }
                        [void]$pp.AppendLine('注册表 TCP/IP 端口（Standard TCP/IP Port\Ports）：')
                        try {
                            $regPorts = Get-ChildItem 'HKLM:\SYSTEM\CurrentControlSet\Control\Print\Monitors\Standard TCP/IP Port\Ports' -ErrorAction SilentlyContinue
                            foreach ($k in $regPorts) { [void]$pp.AppendLine('  ' + $k.PSChildName) }
                        } catch { [void]$pp.AppendLine('  （注册表读取失败）') }
                        Write-ReFile (Join-Path $pd '打印机端口.txt') $pp.ToString()
                        [void]$summary.Add('打印机 · 端口：已写入 打印机端口.txt')
                    } catch { [void]$fail.Add('打印机·端口：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'drivers') {
                    try {
                        if (-not (Test-Path -LiteralPath $pd)) { New-Item -ItemType Directory -Force -Path $pd | Out-Null }
                        $dr = New-Object System.Text.StringBuilder
                        [void]$dr.AppendLine('打印机驱动型号')
                        [void]$dr.AppendLine(('=' * 60))
                        try {
                            $drivers = @(Get-PrinterDriver -ErrorAction Stop)
                            if ($drivers.Count -gt 0) {
                                $drivers | Format-List Name, InfPath, PrinterEnvironment, DriverVersion | Out-String | ForEach-Object { [void]$dr.AppendLine($_) }
                            } else { [void]$dr.AppendLine('未读取到打印机驱动。') }
                        } catch {
                            [void]$dr.AppendLine('Get-PrinterDriver 不可用，按打印机清单中的 DriverName 汇总：')
                            $r = Invoke-Capture 'wmic.exe' 'printer get Name,DriverName /format:list' 60000
                            [void]$dr.AppendLine($r.text)
                        }
                        Write-ReFile (Join-Path $pd '打印机驱动型号.txt') $dr.ToString()
                        [void]$summary.Add('打印机 · 驱动型号：已写入 打印机驱动型号.txt')
                    } catch { [void]$fail.Add('打印机·驱动：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
            }
            'tasks' {
                Set-Stage '导出计划任务与服务' $pct
                Add-Log '▶ 计划任务与服务' 'step'
                $td = Join-Path $dir '09_计划任务与服务'
                if ($sel -contains 'tasks') {
                    try {
                        if (-not (Test-Path -LiteralPath $td)) { New-Item -ItemType Directory -Force -Path $td | Out-Null }
                        $tk = Invoke-Capture 'schtasks.exe' '/query /fo CSV /v' 120000
                        Write-ReFile (Join-Path $td '计划任务.csv') $tk.text
                        [void]$summary.Add('计划任务与服务 · 计划任务：已写入 计划任务.csv')
                    } catch { [void]$fail.Add('任务·计划任务：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'services') {
                    try {
                        if (-not (Test-Path -LiteralPath $td)) { New-Item -ItemType Directory -Force -Path $td | Out-Null }
                        $sv = New-Object System.Text.StringBuilder
                        [void]$sv.AppendLine('自启动服务（StartMode=Auto / StartType=Automatic）')
                        [void]$sv.AppendLine(('=' * 60))
                        try {
                            $list = @(Get-Service -ErrorAction Stop | Where-Object { $_.StartType -eq 'Automatic' })
                            $list | Sort-Object Name | Format-Table Name, DisplayName, Status, StartType -AutoSize | Out-String -Width 240 | ForEach-Object { [void]$sv.AppendLine($_) }
                        } catch {
                            $r = Invoke-Capture 'wmic.exe' 'service where StartMode="Auto" get Name,DisplayName,State,PathName /format:list' 90000
                            [void]$sv.AppendLine($r.text)
                        }
                        Write-ReFile (Join-Path $td '自启服务.txt') $sv.ToString()
                        [void]$summary.Add('计划任务与服务 · 自启服务：已写入 自启服务.txt')
                    } catch { [void]$fail.Add('任务·服务：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
                if ($sel -contains 'startup') {
                    try {
                        if (-not (Test-Path -LiteralPath $td)) { New-Item -ItemType Directory -Force -Path $td | Out-Null }
                        $su = New-Object System.Text.StringBuilder
                        [void]$su.AppendLine('开机启动项（注册表 Run 键 + 启动文件夹）')
                        [void]$su.AppendLine(('=' * 60))
                        $runKeys = @(
                            @{ h = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; n = 'HKLM 本机 Run' },
                            @{ h = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run'; n = 'HKLM WOW64 Run' },
                            @{ h = 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'; n = 'HKCU 当前用户 Run' }
                        )
                        foreach ($rk in $runKeys) {
                            [void]$su.AppendLine('')
                            [void]$su.AppendLine('[' + $rk.n + ']')
                            try {
                                $props = Get-ItemProperty -LiteralPath $rk.h -ErrorAction SilentlyContinue
                                if ($props) {
                                    foreach ($pp in $props.PSObject.Properties) {
                                        if ($pp.Name -notlike 'PS*' -and $pp.Name -ne '(default)') { [void]$su.AppendLine(("  {0} = {1}" -f $pp.Name, $pp.Value)) }
                                    }
                                } else { [void]$su.AppendLine('  （键不存在）') }
                            } catch { [void]$su.AppendLine('  读取失败：' + $_.Exception.Message) }
                        }
                        [void]$su.AppendLine('')
                        [void]$su.AppendLine('[启动文件夹]')
                        $startDirs = @()
                        try { $startDirs += [Environment]::GetFolderPath('Startup') } catch { }
                        try { $startDirs += [Environment]::GetFolderPath('CommonStartup') } catch { }
                        $ws = $null
                        try { $ws = New-Object -ComObject WScript.Shell } catch { }
                        foreach ($sd0 in ($startDirs | Select-Object -Unique)) {
                            [void]$su.AppendLine("  目录：$sd0")
                            if (-not (Test-Path -LiteralPath $sd0)) { [void]$su.AppendLine('    （目录不存在）'); continue }
                            foreach ($f in @(Get-ChildItem -LiteralPath $sd0 -File -ErrorAction SilentlyContinue)) {
                                $extra = ''
                                if ($ws -and $f.Extension -ieq '.lnk') {
                                    try {
                                        $sc = $ws.CreateShortcut($f.FullName)
                                        $extra = '  -> ' + $sc.TargetPath
                                    } catch { }
                                }
                                [void]$su.AppendLine(("    {0}{1}" -f $f.Name, $extra))
                            }
                        }
                        Write-ReFile (Join-Path $td '启动项.txt') $su.ToString()
                        [void]$summary.Add('计划任务与服务 · 启动项：已写入 启动项.txt')
                    } catch { [void]$fail.Add('任务·启动项：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
                }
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
    [void]$md.AppendLine('## 本次勾选的大类与子项')
    foreach ($it in $items) {
        $sel2 = Get-ReCatSubs $subMap $defs $it
        $d = $defs | Where-Object { $_.id -eq $it } | Select-Object -First 1
        $catName = $it
        if ($d) {
            $catName = switch ($it) {
                'system' { '系统信息' } 'drivers' { '驱动包' } 'software' { '软件清单' }
                'network' { '网络配置' } 'registry' { '注册表关键项' } 'users' { '用户资料清单' }
                'activation' { '激活信息' } 'shares' { '共享与权限' } 'printers' { '打印机清单' }
                'tasks' { '计划任务与服务' } default { $it }
            }
        }
        if ($sel2.Count -gt 0) {
            $names = @()
            foreach ($sid in $sel2) { $names += (Get-ReSubDisplayName $defs $it $sid) }
            [void]$md.AppendLine(('- {0}：{1}' -f $catName, ($names -join '、')))
        } else {
            [void]$md.AppendLine(('- {0}：未选择任何子项（未生成文件）' -f $catName))
        }
    }
    [void]$md.AppendLine('')
    [void]$md.AppendLine('## 已生成内容')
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
    [void]$rs.AppendLine('pnputil /add-driver "' + (Join-Path $dir '02_驱动包') + '\<驱动目录>\*.inf" /subdirs /install')
    [void]$rs.AppendLine('```')
    [void]$rs.AppendLine('网页版「一键还原」可按具体驱动目录勾选安装；也可以在「驱动备份」模块里选择目录导入。')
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
    [void]$rs.AppendLine('- 「共享管家」按 08_共享与打印\共享清单.txt / 共享权限.txt 重建共享与权限。')
    [void]$rs.AppendLine('- 「打印雷达」按 打印机清单.txt / 打印机端口.txt / 打印机驱动型号.txt 重新安装打印机。')
    [void]$rs.AppendLine('')
    [void]$rs.AppendLine('## 五、用户资料')
    [void]$rs.AppendLine('- 按 06_用户资料清单 下的 桌面.txt / 文档.txt / 图片.txt / 下载.txt / 收藏夹.txt 把资料放回原路径。')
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
#  一键还原（v10.7 新增 / v11.0 文件级）
#  按叶子 id 只处理选中的驱动目录 / hosts / WiFi XML / .reg / 网络 dump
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

# 叶子 id 解析：'registry:HKLM_Run.reg' → prefix=registry, leaf=HKLM_Run.reg；裸 id 整组处理
function Split-ReRestoreId([string]$it) {
    if ($it -match '^([a-z]+):(.+)$') {
        return [pscustomobject]@{ prefix = $Matches[1]; leaf = $Matches[2] }
    }
    return [pscustomobject]@{ prefix = $it; leaf = '' }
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
        $parts = Split-ReRestoreId ([string]$it)
        $prefix = $parts.prefix
        $leaf = $parts.leaf
        # 防御性校验：叶子名不允许路径穿越
        if ($leaf -and ($leaf -match '[\\/]|\.\.')) {
            [void]$bad.Add("$prefix 叶子名不合法：$leaf")
            continue
        }
        switch ($prefix) {
            'drivers' {
                Set-Stage '安装驱动包' $pct
                if ($leaf) {
                    $target = Join-Path (Join-Path $dir '02_驱动包') $leaf
                    if (-not (Test-Path -LiteralPath $target -PathType Container)) {
                        [void]$bad.Add("驱动目录 $leaf：目录不存在")
                        Add-Log "  驱动目录不存在：$target" 'warn'
                        continue
                    }
                    Add-Log "▶ 安装驱动目录：$leaf" 'step'
                    $pat = Join-Path $target '*.inf'
                    $r = Invoke-Capture 'pnputil.exe' "/add-driver `"$pat`" /subdirs /install" 1800000
                    if ($r.code -eq 0) { [void]$ok.Add("驱动目录：$leaf"); Add-Log '  驱动安装完成' 'ok' }
                    else { [void]$bad.Add("驱动目录 $leaf：" + $r.text.Trim()); Add-Log $r.text 'warn' }
                } else {
                    Add-Log '▶ 安装全部驱动包（pnputil /add-driver）' 'step'
                    $pat = Join-Path $dir '02_驱动包\*.inf'
                    $r = Invoke-Capture 'pnputil.exe' "/add-driver `"$pat`" /subdirs /install" 1800000
                    if ($r.code -eq 0) { [void]$ok.Add('驱动包（整目录）'); Add-Log '  驱动安装完成' 'ok' }
                    else { [void]$bad.Add('驱动包（整目录）：' + $r.text.Trim()); Add-Log $r.text 'warn' }
                }
            }
            'hosts' {
                Set-Stage '还原 hosts' $pct
                Add-Log '▶ 还原 hosts' 'step'
                try {
                    $src = Join-Path $dir '04_网络配置\hosts.txt'
                    if (-not (Test-Path -LiteralPath $src)) { throw '备份中未找到 hosts.txt' }
                    $dst = Join-Path $env:SystemRoot 'System32\drivers\etc\hosts'
                    Copy-Item -LiteralPath $src -Destination $dst -Force
                    [void]$ok.Add('hosts')
                    Add-Log "  已覆盖 $dst" 'ok'
                } catch { [void]$bad.Add('hosts：' + $_.Exception.Message); Add-Log $_.Exception.Message 'warn' }
            }
            'wifi' {
                Set-Stage '导入 WiFi 配置' $pct
                $wdir = Join-Path $dir '04_网络配置\WiFi配置'
                if ($leaf) {
                    $file = Join-Path $wdir $leaf
                    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
                        [void]$bad.Add("WiFi $leaf：文件不存在")
                        Add-Log "  WiFi 配置不存在：$file" 'warn'
                        continue
                    }
                    Add-Log "▶ 导入 WiFi 配置：$leaf" 'step'
                    $r = Invoke-Capture 'netsh.exe' ("wlan add profile filename=`"{0}`" user=all" -f $file) 60000
                    if ($r.code -eq 0) { [void]$ok.Add("WiFi：$leaf"); Add-Log "  $leaf 导入成功" 'ok' }
                    else { [void]$bad.Add("WiFi $leaf：" + $r.text.Trim()); Add-Log $r.text 'warn' }
                } else {
                    Add-Log '▶ 导入全部 WiFi 配置' 'step'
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
            }
            'registry' {
                Set-Stage '导入注册表关键项' $pct
                $rd = Join-Path $dir '05_注册表'
                if ($leaf) {
                    $file = Join-Path $rd $leaf
                    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
                        [void]$bad.Add("注册表 $leaf：文件不存在")
                        Add-Log "  .reg 不存在：$file" 'warn'
                        continue
                    }
                    Add-Log "▶ 导入注册表：$leaf" 'step'
                    $r = Invoke-Capture 'reg.exe' ("import `"{0}`"" -f $file) 60000
                    if ($r.code -eq 0) { [void]$ok.Add("注册表：$leaf"); Add-Log "  $leaf 导入成功" 'ok' }
                    else { [void]$bad.Add("注册表 $leaf：" + $r.text.Trim()); Add-Log $r.text 'warn' }
                } else {
                    Add-Log '▶ 导入全部注册表关键项' 'step'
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
            }
            'network' {
                Set-Stage '导入网络接口配置' $pct
                Add-Log '▶ 导入网络接口配置（netsh）' 'step'
                $dumpFile = Join-Path $dir '04_网络配置\netsh接口配置.txt'
                if (-not (Test-Path -LiteralPath $dumpFile)) {
                    [void]$bad.Add('网络接口配置：备份中未找到 netsh接口配置.txt')
                } else {
                    $r = Invoke-Capture 'netsh.exe' ("-f `"{0}`"" -f $dumpFile) 120000
                    if ($r.code -eq 0) { [void]$ok.Add('网络接口配置'); Add-Log '  已导入接口配置' 'ok' }
                    else { [void]$bad.Add('网络接口配置：' + $r.text.Trim()); Add-Log $r.text 'warn' }
                }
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
