# ═══════════════════════════════════════════════════════════
#  运维工具 · 操作审计 / 任务中心 / 一键体检 / 配置包
#  （配套首页「运维工具」四块入口，与 exe 端保持一致）
# ═══════════════════════════════════════════════════════════

$script:AuditFile = Join-Path $script:ProjectDir 'logs\操作审计.log'
$script:AuditUtf8 = New-Object System.Text.UTF8Encoding($true)
$script:ProjDataDir = Join-Path $script:ProjectDir 'data'

# 写一条审计（所有高风险操作都调用它）
function Write-Audit([string]$cat, [string]$action, [string]$target, [bool]$ok, [string]$detail) {
    try {
        $dir = Split-Path -Parent $script:AuditFile
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        $cat = [string]$cat -replace "[\t\r\n]", ' '
        $action = [string]$action -replace "[\t\r\n]", ' '
        $target = [string]$target -replace "[\t\r\n]", ' '
        $detail = [string]$detail -replace "[\t\r\n]", ' '
        $res = $(if ($ok) { '成功' } else { '失败' })
        $line = ((Get-Date).ToString('yyyy-MM-dd HH:mm:ss')) + "`t" + $cat + "`t" + $action + "`t" + $target + "`t" + $res + "`t" + $detail
        [IO.File]::AppendAllText($script:AuditFile, $line + "`r`n", $script:AuditUtf8)
    } catch { }
}

function Format-OpsSize([double]$bytes) {
    if ($bytes -lt 1024) { return ([string][math]::Round($bytes)) + ' B' }
    if ($bytes -lt 1048576) { return ([math]::Round($bytes / 1024, 1)).ToString() + ' KB' }
    if ($bytes -lt 1073741824) { return ([math]::Round($bytes / 1048576, 1)).ToString() + ' MB' }
    return ([math]::Round($bytes / 1073741824, 2)).ToString() + ' GB'
}

function Read-AuditItems {    $items = @()
    if (-not (Test-Path $script:AuditFile)) { return $items }
    $lines = @([IO.File]::ReadAllLines($script:AuditFile, $script:AuditUtf8))
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        $p = $lines[$i] -split "`t"
        if ($p.Count -lt 6) { continue }
        $items += [pscustomobject]@{ time = $p[0]; cat = $p[1]; action = $p[2]; target = $p[3]; result = $p[4]; detail = $p[5] }
        if ($items.Count -ge 2000) { break }
    }
    return $items
}

Register-Route 'GET' '/api/audit/list' {
    param($ctx)
    $cat = [string](Q $ctx 'cat' '')
    $q = ([string](Q $ctx 'q' '')).Trim()
    $all = @(Read-AuditItems)
    $items = @()
    foreach ($r in $all) {
        if ($cat -and $r.cat -ne $cat) { continue }
        if ($q) {
            $blob = ($r.cat + ' ' + $r.action + ' ' + $r.target + ' ' + $r.detail + ' ' + $r.result)
            if ($blob.IndexOf($q, [StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
        }
        $items += $r
    }
    $cats = @()
    foreach ($r in $all) { if ($cats -notcontains $r.cat) { $cats += $r.cat } }
    return OkJson ([pscustomobject]@{ items = @($items); total = @($items).Count; cats = @($cats); file = $script:AuditFile })
}

Register-Route 'POST' '/api/audit/clear' {
    param($ctx)
    if (Test-Path $script:AuditFile) { Remove-Item -LiteralPath $script:AuditFile -Force }
    Write-SrvLog '清空操作审计记录'
    return OkJson ([pscustomobject]@{ cleared = $true })
}

Register-Route 'GET' '/api/audit/export' {
    param($ctx)
    $dir = Join-Path (Join-Path $script:ProjectDir 'logs') '导出'
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $file = Join-Path $dir ('操作审计_' + (Get-Date).ToString('yyyyMMdd_HHmmss') + '.csv')
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('时间,大类,操作,对象,结果,详情')
    $all = @(Read-AuditItems)
    for ($i = $all.Count - 1; $i -ge 0; $i--) {
        $r = $all[$i]
        $cells = @($r.time, $r.cat, $r.action, $r.target, $r.result, $r.detail) | ForEach-Object { '"' + ([string]$_ -replace '"', '""') + '"' }
        [void]$sb.AppendLine(($cells -join ','))
    }
    [IO.File]::WriteAllText($file, $sb.ToString(), $script:AuditUtf8)
    return @{ '__file' = $file; '__mime' = 'text/csv; charset=utf-8' }
}

# ── 任务中心：读取 tasks 目录里的任务状态 ──
Register-Route 'GET' '/api/task/list' {
    param($ctx)
    $items = @()
    foreach ($f in (Get-ChildItem -LiteralPath $script:TaskDir -Filter '*.json' -ErrorAction SilentlyContinue)) {
        try {
            $j = ([IO.File]::ReadAllText($f.FullName, $script:Utf8) | ConvertFrom-Json)
            $items += [pscustomobject]@{
                id = $j.id; kind = $j.kind; title = $j.title; state = $j.state
                progress = $j.progress; stage = $j.stage
                startedAt = $j.startedAt; finishedAt = $j.finishedAt
            }
        } catch { }
    }
    $sorted = @($items | Sort-Object { [string]$_.startedAt } -Descending)
    return OkJson ([pscustomobject]@{ items = $sorted; running = @($sorted | Where-Object { $_.state -in @('queued', 'running') }).Count })
}

Register-Route 'POST' '/api/task/clear' {
    param($ctx)
    $n = 0
    foreach ($f in (Get-ChildItem -LiteralPath $script:TaskDir -Filter '*.json' -ErrorAction SilentlyContinue)) {
        try {
            $j = ([IO.File]::ReadAllText($f.FullName, $script:Utf8) | ConvertFrom-Json)
            if ($j.state -in @('queued', 'running')) { continue }
            Remove-Item -LiteralPath $f.FullName -Force
            $n++
        } catch { }
    }
    return OkJson ([pscustomobject]@{ cleared = $n })
}

# ── 一键体检（v11.0 重构：系统资源体检 + 优化闭环）──────────────
#   全部使用 .NET / 注册表 / 带超时原生命令，不依赖 WMI/CIM 慢查询；
#   采集 CPU / 内存 / 磁盘 / 显卡 / 网络 / 进程 TOP / 启动项 / 电源计划，
#   输出评分、HTML 报告、可执行优化项与仅建议项。
# ────────────────────────────────────────────────────────────────
if (-not ('OpsCheckupNativeV11' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public class OpsCheckupNativeV11 {
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);
    static long Ft(FILETIME f) { return ((long)f.dwHighDateTime << 32) | (long)f.dwLowDateTime; }
    // 两次采样（含内核时间，内核时间包含空闲时间），返回 CPU 占用百分比
    public static double CpuUsage(int sleepMs) {
        FILETIME i1, k1, u1, i2, k2, u2;
        if (!GetSystemTimes(out i1, out k1, out u1)) return -1;
        System.Threading.Thread.Sleep(sleepMs);
        if (!GetSystemTimes(out i2, out k2, out u2)) return -1;
        long idle = Ft(i2) - Ft(i1);
        long kern = Ft(k2) - Ft(k1);
        long user = Ft(u2) - Ft(u1);
        long total = kern + user;
        if (total <= 0) return 0;
        double busy = 100.0 * (total - idle) / total;
        if (busy < 0) busy = 0;
        if (busy > 100) busy = 100;
        return Math.Round(busy, 1);
    }
    // 返回 [物理总量, 物理可用, 内存占用%, 提交总量, 提交可用]
    public static long[] MemStatus() {
        MEMORYSTATUSEX m = new MEMORYSTATUSEX();
        m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        if (!GlobalMemoryStatusEx(ref m)) return new long[] { 0, 0, 0, 0, 0 };
        return new long[] { (long)m.ullTotalPhys, (long)m.ullAvailPhys, (long)m.dwMemoryLoad,
                            (long)m.ullTotalPageFile, (long)m.ullAvailPageFile };
    }
}
'@
}

function Get-CheckupGpuInfo {
    $list = @()
    try {
        $base = 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}'
        if (Test-Path $base) {
            foreach ($sub in Get-ChildItem -LiteralPath $base -ErrorAction SilentlyContinue) {
                $p = Get-ItemProperty -LiteralPath $sub.PSPath -ErrorAction SilentlyContinue
                if (-not $p -or -not $p.DriverDesc) { continue }
                $memMB = 0
                try {
                    $qm = $p.'HardwareInformation.qwMemorySize'
                    if ($qm -and [int64]$qm -gt 0) { $memMB = [math]::Round([int64]$qm / 1MB) }
                } catch { }
                $list += [pscustomobject]@{
                    name = [string]$p.DriverDesc
                    driver = [string]$p.DriverVersion
                    memMB = $memMB
                    util = $null
                }
            }
        }
    } catch { }
    return @($list)
}

# GPU 3D 占用率（PDH 计数器在部分系统上初始化很慢），供后台作业调用
function Get-GpuEngineUtil {
    $util = $null
    try {
        foreach ($catName in @('GPU Engine', 'GPU 引擎')) {
            try {
                $cat = New-Object System.Diagnostics.PerformanceCounterCategory($catName)
                $insts = @($cat.GetInstanceNames() | Where-Object { $_ -match 'engtype_3D' })
                if ($insts.Count -eq 0) { continue }
                $counters = @()
                foreach ($ins in $insts) {
                    foreach ($cn in @('Utilization Percentage', '利用率百分比')) {
                        try {
                            $c = New-Object System.Diagnostics.PerformanceCounter($catName, $cn, $ins, $true)
                            [void]$c.NextValue()
                            $counters += $c
                            break
                        } catch { }
                    }
                }
                if ($counters.Count -gt 0) {
                    Start-Sleep -Milliseconds 450
                    $sum = 0.0
                    foreach ($c in $counters) { try { $sum += [double]$c.NextValue() } catch { } }
                    $util = [math]::Round([math]::Min(100, $sum), 1)
                    break
                }
            } catch { }
        }
    } catch { }
    return $util
}

function Get-CheckupPhysicalDisks {
    $out = @()
    try {
        $r = Invoke-Native 'powershell.exe' '-NoProfile -Command "Get-PhysicalDisk | Select-Object FriendlyName,MediaType,Size | ConvertTo-Json -Compress"' 5000
        if ($r.code -eq 0 -and $r.out.Trim()) {
            $arr = @($r.out | ConvertFrom-Json)
            foreach ($d in $arr) {
                $out += [pscustomobject]@{
                    name = [string]$d.FriendlyName
                    mediaType = [string]$d.MediaType
                    sizeGB = [math]::Round(([int64]$d.Size) / 1GB, 0)
                }
            }
        }
    } catch { }
    return @($out)
}

# 慢指标（物理磁盘 CIM + GPU 计数器）放到独立 Runspace 与其他采集并行，最多等 2.8 秒
function Start-SlowMetricsJob {
    try {
        $ps = [System.Management.Automation.PowerShell]::Create()
        [void]$ps.AddScript({
            $phys = $null
            try { $phys = @(Get-PhysicalDisk | Select-Object FriendlyName,MediaType,Size) } catch { }
            $gpu = $null
            try {
                foreach ($catName in @('GPU Engine', 'GPU 引擎')) {
                    try {
                        $cat = New-Object System.Diagnostics.PerformanceCounterCategory($catName)
                        $insts = @($cat.GetInstanceNames() | Where-Object { $_ -match 'engtype_3D' })
                        if ($insts.Count -eq 0) { continue }
                        $counters = @()
                        foreach ($ins in $insts) {
                            foreach ($cn in @('Utilization Percentage', '利用率百分比')) {
                                try { $c = New-Object System.Diagnostics.PerformanceCounter($catName, $cn, $ins, $true); [void]$c.NextValue(); $counters += $c; break } catch { }
                            }
                        }
                        if ($counters.Count -gt 0) {
                            Start-Sleep -Milliseconds 400
                            $sum = 0.0
                            foreach ($c in $counters) { try { $sum += [double]$c.NextValue() } catch { } }
                            $gpu = [math]::Round([math]::Min(100, $sum), 1)
                            break
                        }
                    } catch { }
                }
            } catch { }
            [pscustomobject]@{ phys = $phys; gpuUtil = $gpu }
        })
        $ar = $ps.BeginInvoke()
        return [pscustomobject]@{ Ps = $ps; Ar = $ar }
    } catch { return $null }
}

function Wait-SlowMetricsJob($job, [int]$timeoutMs = 2800) {
    $res = [pscustomobject]@{ physical = @(); gpuUtil = $null }
    if ($null -eq $job) { return $res }
    try {
        if ($job.Ar.AsyncWaitHandle.WaitOne($timeoutMs)) {
            $coll = $job.Ps.EndInvoke($job.Ar)
            $obj = @($coll | Where-Object { $_ } | Select-Object -First 1)
            if ($obj) {
                if ($obj.phys) {
                    foreach ($d in @($obj.phys)) {
                        $res.physical += [pscustomobject]@{
                            name = [string]$d.FriendlyName
                            mediaType = [string]$d.MediaType
                            sizeGB = [math]::Round(([int64]$d.Size) / 1GB, 0)
                        }
                    }
                }
                $res.gpuUtil = $obj.gpuUtil
            }
        } else { try { $job.Ps.Stop() } catch { } }
    } catch { } finally { try { $job.Ps.Dispose() } catch { } }
    return $res
}

function Get-CheckupSnapshot {
    $findings = New-Object System.Collections.ArrayList
    function Add-Finding([string]$group, [string]$name, [string]$value, [int]$level, [string]$tip) {
        [void]$findings.Add([pscustomobject]@{ group = $group; name = $name; value = $value; level = $level; tip = $tip })
    }

    $admin = $false
    try { $admin = Test-Admin } catch { }
    $slowJob = Start-SlowMetricsJob

    # ── 系统 ──
    $osName = 'Windows'; $displayVer = ''; $build = ''; $ubr = ''
    try {
        $osKey = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -ErrorAction Stop
        if ($osKey.ProductName) { $osName = [string]$osKey.ProductName }
        $displayVer = [string]$osKey.DisplayVersion
        $build = [string]$osKey.CurrentBuild
        $ubr = [string]$osKey.UBR
    } catch { }
    $osText = $osName
    if ($displayVer) { $osText += ' ' + $displayVer }
    if ($build) { $osText += '（内部版本 ' + $build + $(if ($ubr) { '.' + $ubr }) + '）' }

    $uptimeMs = 0
    try { $uptimeMs = [uint32][Environment]::TickCount } catch { }
    $upSec = [int64]($uptimeMs / 1000)
    $bootTime = (Get-Date).AddSeconds(-$upSec)
    $upText = if ($upSec -ge 86400) { ('{0} 天 {1} 小时' -f [math]::Floor($upSec / 86400), [math]::Floor(($upSec % 86400) / 3600)) }
              elseif ($upSec -ge 3600) { ('{0} 小时 {1} 分钟' -f [math]::Floor($upSec / 3600), [math]::Floor(($upSec % 3600) / 60)) }
              else { ('{0} 分钟' -f [math]::Max(1, [math]::Floor($upSec / 60))) }

    Add-Finding '系统' '操作系统' $osText 0 '建议保持 Windows Update 为最新，及时安装安全补丁。'
    Add-Finding '系统' '开机运行时长' ($upText + '（上次开机 ' + $bootTime.ToString('MM-dd HH:mm') + '）') 0 '长时间不关机可能累积内存碎片，可在方便时重启一次。'
    Add-Finding '系统' '管理员权限' $(if ($admin) { '已提权' } else { '普通权限' }) $(if ($admin) { 0 } else { 1 }) `
        $(if ($admin) { '清理系统目录、电源高级设置等可正常执行。' } else { '部分清理/修复操作需要管理员权限，建议以管理员身份运行本程序。' })

    # ── CPU ──
    $cpuName = ''; $cores = [Environment]::ProcessorCount
    try {
        $cpuName = [string](Get-ItemProperty 'HKLM:\HARDWARE\DESCRIPTION\System\CentralProcessor\0' -ErrorAction Stop).ProcessorNameString
    } catch { }
    $cpuUsage = -1.0
    try { $cpuUsage = [OpsCheckupNativeV11]::CpuUsage(450) } catch { }
    if ($cpuUsage -ge 0) {
        $cpuLevel = if ($cpuUsage -ge 85) { 2 } elseif ($cpuUsage -ge 70) { 1 } else { 0 }
        Add-Finding 'CPU' '处理器占用率' ($cpuUsage.ToString('0.0') + '%（' + $cores + ' 逻辑核心）') $cpuLevel `
            $(if ($cpuLevel -eq 2) { 'CPU 持续高占用，可能有程序异常或后台任务在跑，请看下方 TOP 进程。' }
               elseif ($cpuLevel -eq 1) { 'CPU 占用偏高，可关闭暂时不用的程序后再观察。' }
               else { 'CPU 负载正常。' })
    } else {
        Add-Finding 'CPU' '处理器' ($cpuName + '（' + $cores + ' 逻辑核心）') 0 '占用率采集不可用。'
    }

    # ── 内存 ──
    $mem = [OpsCheckupNativeV11]::MemStatus()
    $memTotal = [int64]$mem[0]; $memAvail = [int64]$mem[1]; $memLoad = [int]$mem[2]
    $commitTotal = [int64]$mem[3]; $commitAvail = [int64]$mem[4]
    if ($memTotal -gt 0) {
        $memLevel = if ($memLoad -ge 90) { 2 } elseif ($memLoad -ge 75) { 1 } else { 0 }
        Add-Finding '内存' '物理内存占用' ($memLoad.ToString() + '%（' + (Format-OpsSize ($memTotal - $memAvail)) + ' / ' + (Format-OpsSize $memTotal) + '）') $memLevel `
            $(if ($memLevel -eq 2) { '内存几乎占满，系统会频繁使用虚拟内存导致卡顿，建议关闭大内存程序或加装内存条。' }
               elseif ($memLevel -eq 1) { '内存占用偏高，关闭部分不用的程序可改善流畅度。' }
               else { '内存充足。' })
    }

    # ── 磁盘 ──
    $disks = @()
    $sysDrive = $env:SystemDrive.TrimEnd('\')
    foreach ($d in [System.IO.DriveInfo]::GetDrives()) {
        if (-not $d.IsReady -or $d.DriveType -ne [System.IO.DriveType]::Fixed) { continue }
        $total = [int64]$d.TotalSize; $free = [int64]$d.AvailableFreeSpace
        if ($total -le 0) { continue }
        $freePct = [math]::Round($free * 100.0 / $total)
        $isSys = ($d.Name.TrimEnd('\') -eq $sysDrive)
        $level = if ($freePct -lt 8) { 2 } elseif ($freePct -lt 15) { 1 } else { 0 }
        $disks += [pscustomobject]@{ name = $d.Name.TrimEnd('\'); totalBytes = $total; freeBytes = $free; freePct = $freePct; isSystem = $isSys }
        Add-Finding '磁盘' ($d.Name.TrimEnd('\') + ' 剩余空间') ((Format-OpsSize $free) + ' / ' + (Format-OpsSize $total) + '（剩 ' + $freePct + '%）') $level `
            $(if ($level -eq 2) { '剩余空间严重不足，更新、休眠文件与虚拟内存都可能失败，请立即清理。' }
               elseif ($level -eq 1) { '空间偏紧，建议用「磁盘清理」与「目录管家」清理缓存和大文件。' }
               else { '空间充足。' })
    }

    # ── 显卡 ──
    $gpus = @(Get-CheckupGpuInfo)
    foreach ($g in $gpus) {
        $basic = ($g.name -match 'Basic Render|基本显示|Microsoft Basic')
        Add-Finding '显卡' $g.name ($(if ($g.driver) { '驱动 ' + $g.driver } else { '驱动版本未知' }) + $(if ($g.memMB) { ' · 显存约 ' + $g.memMB + ' MB' } else { '' }) + $(if ($null -ne $g.util) { ' · 3D 占用 ' + $g.util + '%' } else { '' })) `
            $(if ($basic) { 1 } else { 0 }) `
            $(if ($basic) { '当前使用系统基本显示驱动，硬件加速与性能受限，建议到显卡厂商官网安装正式驱动。' } else { '显卡驱动信息正常；若有花屏/卡顿可检查驱动更新。' })
    }

    # ── 网络 ──
    $nets = @()
    try {
        foreach ($ni in [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            if ($ni.OperationalStatus -ne [System.Net.NetworkInformation.OperationalStatus]::Up) { continue }
            if ($ni.NetworkInterfaceType -eq [System.Net.NetworkInformation.NetworkInterfaceType]::Loopback) { continue }
            $props = $ni.GetIPProperties()
            $ip4 = @($props.UnicastAddresses | Where-Object { $_.Address.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork -and $_.Address.ToString() -notlike '169.254.*' } | ForEach-Object { $_.Address.ToString() })
            if ($ip4.Count -eq 0) { continue }
            $gw = ''
            foreach ($g in $props.GatewayAddresses) { if ($g.Address -and $g.Address.ToString() -ne '0.0.0.0') { $gw = $g.Address.ToString(); break } }
            $dns = @($props.DnsAddresses | Where-Object { $_.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork } | ForEach-Object { $_.ToString() }) -join ', '
            $b1 = $ni.GetIPv4Statistics()
            Start-Sleep -Milliseconds 650
            $b2 = $ni.GetIPv4Statistics()
            $upBps = [int64](($b2.BytesSent - $b1.BytesSent) / 0.65)
            $downBps = [int64](($b2.BytesReceived - $b1.BytesReceived) / 0.65)
            $pingMs = $null
            if ($gw) {
                try {
                    $ping = New-Object System.Net.NetworkInformation.Ping
                    $reply = $ping.Send($gw, 800)
                    if ($reply -and $reply.Status -eq [System.Net.NetworkInformation.IPStatus]::Success) { $pingMs = [int]$reply.RoundtripTime }
                    $ping.Dispose()
                } catch { }
            }
            $speedMbps = [math]::Round($ni.Speed / 1000000)
            $n = [pscustomobject]@{ name = $ni.Name; description = $ni.Description; ip = ($ip4 -join ', '); gw = $gw; dns = $dns; speedMbps = $speedMbps; upBps = $upBps; downBps = $downBps; pingMs = $pingMs }
            $nets += $n
            $pingLevel = 0
            $tip = '网络连通正常。'
            if (-not $gw) { $pingLevel = 2; $tip = '未获取默认网关，检查网线 / 无线连接与 IP 配置。' }
            elseif ($null -eq $pingMs) { $pingLevel = 2; $tip = '网关不通，可能是网线、路由器或 IP 配置问题。' }
            elseif ($pingMs -ge 100) { $pingLevel = 1; $tip = '网关延迟偏高，可能存在网线质量、路由器负载或无线信号问题。' }
            Add-Finding '网络' ($ni.Name + ' 网关延迟') $(if ($null -eq $pingMs) { '不可达' } else { $pingMs.ToString() + ' ms' }) $pingLevel $tip
            Add-Finding '网络' ($ni.Name + ' 链路速率') ($speedMbps.ToString() + ' Mbps · 实时下行 ' + (Format-OpsSize $downBps) + '/s · 上行 ' + (Format-OpsSize $upBps) + '/s') 0 '速率为网卡协商速率与实时流量；高峰拥塞时可改用有线。'
        }
    } catch { }
    $proxyOn = $false; $proxyServer = ''
    try {
        $pi = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' -ErrorAction SilentlyContinue
        if ($pi.ProxyEnable -eq 1) { $proxyOn = $true; $proxyServer = [string]$pi.ProxyServer }
    } catch { }

    # ── 进程 TOP ──
    $topMem = @(); $topCpu = @()
    try {
        $p1 = @{}
        foreach ($pr in [System.Diagnostics.Process]::GetProcesses()) {
            try { $p1[$pr.Id] = $pr.TotalProcessorTime.TotalMilliseconds } catch { }
        }
        Start-Sleep -Milliseconds 450
        $cpuList = @()
        foreach ($pr in [System.Diagnostics.Process]::GetProcesses()) {
            try {
                $memMB = [math]::Round($pr.WorkingSet64 / 1MB, 1)
                $name = $pr.ProcessName
                $cpuPct = 0.0
                if ($p1.ContainsKey($pr.Id)) {
                    $dt = $pr.TotalProcessorTime.TotalMilliseconds - [double]$p1[$pr.Id]
                    if ($dt -gt 0) { $cpuPct = [math]::Round($dt / (450 * [math]::Max(1, $cores)) * 100, 1) }
                }
                $cpuList += [pscustomobject]@{ name = $name; pid = $pr.Id; memMB = $memMB; cpuPct = $cpuPct }
            } catch { }
        }
        $topMem = @($cpuList | Sort-Object memMB -Descending | Select-Object -First 5)
        $topCpu = @($cpuList | Sort-Object cpuPct -Descending | Select-Object -First 5)
        if ($topMem.Count -gt 0) {
            Add-Finding '进程' '内存占用 TOP1' ($topMem[0].name + '（PID ' + $topMem[0].pid + '）· ' + $topMem[0].memMB + ' MB') 0 '可在任务管理器中查看该程序是否必要。'
        }
    } catch { }

    # ── 启动项 ──
    $startupCount = 0
    foreach ($rk in @('HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run',
                      'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run',
                      'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run')) {
        try { $startupCount += @((Get-ItemProperty $rk -ErrorAction SilentlyContinue).PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' }).Count } catch { }
    }
    try {
        foreach ($sf in @([Environment]::GetFolderPath('Startup'), [Environment]::GetFolderPath('CommonStartupPrograms'))) {
            if ($sf -and (Test-Path $sf)) { $startupCount += @(Get-ChildItem -LiteralPath $sf -Filter *.lnk -ErrorAction SilentlyContinue).Count }
        }
    } catch { }
    $startupLevel = if ($startupCount -ge 25) { 2 } elseif ($startupCount -ge 15) { 1 } else { 0 }
    Add-Finding '启动项' '开机自启条目' ($startupCount.ToString() + ' 项（注册表 Run + 启动文件夹）') $startupLevel `
        $(if ($startupLevel -gt 0) { '自启项越多开机越慢；可在任务管理器「启动应用」中禁用不常用项，禁用而非删除，可随时恢复。' } else { '自启项数量正常。' })

    # ── 慢指标（物理磁盘 + GPU 计数器，后台并行，最多等 2.8 秒）──
    $slow = Wait-SlowMetricsJob $slowJob 2800
    $physical = @($slow.physical)
    foreach ($g in $gpus) { $g.util = $slow.gpuUtil }
    $hasHdd = @($physical | Where-Object { $_.mediaType -match 'HDD' }).Count -gt 0
    if ($physical.Count -gt 0) {
        Add-Finding '存储介质' '物理磁盘' ((@($physical | ForEach-Object { $_.name + '（' + $_.mediaType + ' ' + $_.sizeGB + 'GB）' }) -join '；')) $(if ($hasHdd) { 1 } else { 0 }) `
            $(if ($hasHdd) { '检测到机械硬盘（HDD），系统盘换成 SSD 是提升流畅度最明显的升级。' } else { '存储介质为 SSD/未知，无明显机械盘瓶颈。' })
    }

    # ── 电源 ──
    $powerName = ''; $powerGuid = ''; $hibernateOn = $false; $fastOn = $true
    try {
        $pa = Invoke-Native 'powercfg.exe' '/getactivescheme' 10000
        $m = [regex]::Match($pa.out, '([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\(([^)]*)\)')
        if ($m.Success) { $powerGuid = $m.Groups[1].Value.ToLower(); $powerName = $m.Groups[2].Value.Trim() }
    } catch { }
    try { $hv = Get-ItemPropertyValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Power' -Name HibernateEnabled -ErrorAction Stop; $hibernateOn = ([int]$hv -eq 1) } catch { }
    try { $fv = Get-ItemPropertyValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power' -Name HiberbootEnabled -ErrorAction Stop; $fastOn = ([int]$fv -eq 1) } catch { }
    Add-Finding '电源' '当前电源计划' $(if ($powerName) { $powerName } else { '未知' }) 0 '台式机可切换高性能；笔记本用平衡更省电，可在「电源管理」模块调整。'

    # ── 评分（与历史规则一致：异常 -12，注意 -5）──
    $score = 100
    foreach ($it in $findings) { if ($it.level -eq 2) { $score -= 12 } elseif ($it.level -eq 1) { $score -= 5 } }
    if ($score -lt 0) { $score = 0 }
    $bad = @($findings | Where-Object { $_.level -eq 2 }).Count
    $warn = @($findings | Where-Object { $_.level -eq 1 }).Count
    $good = @($findings | Where-Object { $_.level -eq 0 }).Count

    # ── 可自动执行的优化动作 ──
    $highGuid = '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c'
    $isHigh = ($powerGuid -eq $highGuid) -or ($powerName -match '高性能|High Performance')
    $actions = @(
        [pscustomobject]@{ id = 'clean-safe'; title = '清理安全项垃圾'; desc = '临时文件、缩略图缓存、错误报告、浏览器缓存、回收站等（只清缓存，不碰文档）'; available = $true; needAdmin = $false },
        [pscustomobject]@{ id = 'recycle'; title = '清空回收站'; desc = '删除各盘回收站中的全部内容，执行前请确认没有待还原文件'; available = $true; needAdmin = $false },
        [pscustomobject]@{ id = 'flushdns'; title = '刷新 DNS 缓存'; desc = '解决网站解析异常、旧 IP 缓存导致的网络访问问题'; available = $true; needAdmin = $false },
        [pscustomobject]@{ id = 'power-high'; title = '切换到高性能电源计划'; desc = '提升 CPU 性能释放（笔记本会增加耗电与发热，可随时在电源管理切回平衡）'; available = (-not $isHigh); needAdmin = $false },
        [pscustomobject]@{ id = 'faststartup-on'; title = '开启快速启动'; desc = '加快开机速度（会保持休眠文件开启，双系统/需要完整关机时不建议）'; available = (-not $fastOn); needAdmin = $true },
        [pscustomobject]@{ id = 'hibernate-off'; title = '关闭休眠并释放休眠文件'; desc = '删除 hiberfil.sys（通常与内存等大，可达数 GB）；关闭后无法休眠、快速启动会失效'; available = $hibernateOn; needAdmin = $true },
        [pscustomobject]@{ id = 'trim'; title = 'SSD 执行 TRIM 优化'; desc = '对所有固定盘执行重新 TRIM，延长 SSD 寿命并维持写入性能（可能耗时数分钟）'; available = $true; needAdmin = $true },
        [pscustomobject]@{ id = 'sfc-dism'; title = 'SFC + DISM 修复系统文件'; desc = '扫描并修复受损系统组件，耗时较长（10-30 分钟），完成后可能需要重启'; available = $true; needAdmin = $true }
    )

    # ── 仅建议项（不可自动或不适合自动）──
    $advice = New-Object System.Collections.ArrayList
    if ($memLoad -ge 75) {
        $top = (@($topMem | Select-Object -First 3 | ForEach-Object { $_.name + '(' + $_.memMB + 'MB)' }) -join '、')
        [void]$advice.Add([pscustomobject]@{ id = 'mem-high'; title = '内存占用偏高'; why = ('当前占用 ' + $memLoad + '%' + $(if ($top) { '，占用最多：' + $top })); steps = @('在任务管理器「进程」页按内存排序，确认是否为必要程序。', '关闭暂时不用的浏览器标签、文档与后台程序后重新体检。', '若长期 >85% 且有多余内存插槽，加装内存条是最有效的升级。'); entry = [pscustomobject]@{ type = 'action'; key = 'taskmgr' } })
    }
    if ($cpuUsage -ge 70) {
        $top = (@($topCpu | Select-Object -First 3 | ForEach-Object { $_.name + ' ' + $_.cpuPct + '%' }) -join '、')
        [void]$advice.Add([pscustomobject]@{ id = 'cpu-high'; title = 'CPU 占用偏高'; why = ('采样占用 ' + $cpuUsage + '%' + $(if ($top) { '，最高：' + $top })); steps = @('打开任务管理器「进程」页按 CPU 排序，定位异常高占用程序。', '若非必要程序，右键结束任务；若为系统进程且持续高占用，建议重启后再观察。', '全盘杀毒、检查 Windows Update 后台更新；持续高占用可到「系统修复」执行 SFC/DISM。'); entry = [pscustomobject]@{ type = 'action'; key = 'taskmgr' } })
    }
    $sysDisk = @($disks | Where-Object { $_.isSystem -and $_.freePct -lt 15 }) | Select-Object -First 1
    if ($sysDisk) {
        [void]$advice.Add([pscustomobject]@{ id = 'disk-low'; title = '系统盘空间不足'; why = ('系统盘仅剩 ' + $sysDisk.freePct + '%（' + (Format-OpsSize $sysDisk.freeBytes) + '）'); steps = @('先在「磁盘清理」勾选安全项与谨慎项，可清理更新缓存与转储文件。', '到「目录管家」做空间分析，清理大文件与微信/QQ 缓存（只清理缓存，聊天记录不受影响）。', '把桌面、文档、下载中的大文件移到其他盘；系统盘建议至少保留 15% 空闲。', '如存在 Windows.old，确认不需要回退旧系统后可在磁盘清理中删除。'); entry = [pscustomobject]@{ type = 'goto'; module = 'diskclean' } })
    }
    if ($hasHdd) {
        [void]$advice.Add([pscustomobject]@{ id = 'hdd'; title = '检测到机械硬盘（HDD）'; why = '机械硬盘随机读写慢，是开机与程序启动卡顿的常见原因。'; steps = @('关机后将系统迁移或重装到 SATA/NVMe SSD（容量建议 ≥256GB）。', '迁移可使用磁盘克隆工具，或直接在 SSD 上重装系统后用「重装方案」还原数据与配置。', '机械盘可作为数据盘继续使用。'); entry = [pscustomobject]@{ type = 'goto'; module = 'diskclean' } })
    }
    if ($startupCount -ge 20) {
        [void]$advice.Add([pscustomobject]@{ id = 'startup-many'; title = '开机自启项过多'; why = ('当前 ' + $startupCount + ' 个自启条目，会拉长开机时间并占用后台资源。'); steps = @('打开任务管理器「启动应用」页，按启动影响排序。', '对不需要开机运行的软件右键「禁用」（只是禁用，随时可重新启用，不会删除程序）。', '安全软件、显卡/声卡驱动相关项建议保留。'); entry = [pscustomobject]@{ type = 'action'; key = 'taskmgrstartup' } })
    }
    if ($nets.Count -gt 0 -and $nets[0].pingMs -ne $null -and $nets[0].pingMs -ge 80) {
        [void]$advice.Add([pscustomobject]@{ id = 'net-slow'; title = '网关延迟偏高'; why = ('到默认网关延迟 ' + $nets[0].pingMs + ' ms，可能影响内网与上网体验。'); steps = @('有线网络：更换网线/路由器 LAN 口，检查网卡协商速率。', '无线网络：靠近路由器、切换 5GHz 频段或更换信道。', '重启路由器；若多台设备同时卡顿，检查是否有人在占用带宽下载。', '可在「网络管家」检查 DNS 与代理设置。'); entry = [pscustomobject]@{ type = 'action'; key = 'ncpa' } })
    }
    if (@($gpus | Where-Object { $_.name -match 'Basic Render|基本显示' }).Count -gt 0) {
        [void]$advice.Add([pscustomobject]@{ id = 'gpu-basic'; title = '显卡使用基本显示驱动'; why = '未安装厂商正式驱动，硬件加速、多屏与游戏性能受限。'; steps = @('笔记本优先到笔记本品牌官网，按机型下载显卡驱动。', '台式机到 NVIDIA/AMD/Intel 官网按显卡型号下载最新 WHQL 驱动。', '也可打开设备管理器确认显示适配器状态，安装后重启。'); entry = [pscustomobject]@{ type = 'action'; key = 'devmgmt' } })
    }

    $metrics = [pscustomobject]@{
        admin = $admin; os = $osText; uptime = $upText; bootTime = $bootTime.ToString('yyyy-MM-dd HH:mm')
        cpu = [pscustomobject]@{ name = $cpuName; cores = $cores; usage = $cpuUsage }
        mem = [pscustomobject]@{ totalBytes = $memTotal; availBytes = $memAvail; load = $memLoad; usedBytes = ($memTotal - $memAvail); commitTotal = $commitTotal; commitAvail = $commitAvail }
        disks = $disks; gpu = $gpus; net = $nets; topMem = $topMem; topCpu = $topCpu
        startup = $startupCount; physical = $physical; proxy = [pscustomobject]@{ on = $proxyOn; server = $proxyServer }
        power = [pscustomobject]@{ guid = $powerGuid; name = $powerName; hibernate = $hibernateOn; fastStartup = $fastOn }
    }

    return [pscustomobject]@{
        score = $score; total = $findings.Count; bad = $bad; warn = $warn; good = $good
        metrics = $metrics; findings = @($findings); actions = @($actions); advice = @($advice)
    }
}

function Build-CheckupHtml($s) {
    $tone = if ($s.score -ge 85) { '#169670' } elseif ($s.score -ge 65) { '#C68320' } else { '#D34B4B' }
    $enc = { param($v) [System.Net.WebUtility]::HtmlEncode([string]$v) }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><title>运维总管 · 系统体检报告</title><style>')
    [void]$sb.Append('body{margin:0;background:#F5F6F8;color:#181A20;font:14px/1.7 "Microsoft YaHei",sans-serif}')
    [void]$sb.Append('.wrap{max-width:1020px;margin:0 auto;padding:28px 22px 50px}.hero{background:#fff;border:1px solid #E5E7EC;border-radius:14px;padding:22px 24px;display:flex;align-items:center;gap:24px}')
    [void]$sb.Append('.score{font-size:46px;font-weight:700;color:' + $tone + ';line-height:1}.meta{color:#80848E;font-size:12.5px}')
    [void]$sb.Append('.kpis{display:flex;gap:12px;margin:16px 0 4px}.kpi{flex:1;background:#fff;border:1px solid #E5E7EC;border-radius:12px;padding:14px 16px}.kpi b{display:block;font-size:22px;margin-top:2px}')
    [void]$sb.Append('h2{font-size:15px;margin:26px 0 10px}.card{background:#fff;border:1px solid #E5E7EC;border-radius:12px;overflow:hidden}')
    [void]$sb.Append('table{width:100%;border-collapse:collapse}th,td{text-align:left;padding:10px 14px;border-bottom:1px solid #F0F1F4;font-size:13px;vertical-align:top}')
    [void]$sb.Append('th{background:#F7F8FA;color:#80848E;font-weight:600}.dot{display:inline-block;width:8px;height:8px;border-radius:50%;margin-right:7px}.g{background:#169670}.y{background:#C68320}.r{background:#D34B4B}')
    [void]$sb.Append('.tip{color:#80848E}.bar{height:8px;border-radius:5px;background:#EEF0F4;overflow:hidden;margin-top:6px}.bar i{display:block;height:100%;border-radius:5px}')
    [void]$sb.Append('.act{padding:12px 14px;border-bottom:1px solid #F0F1F4}.act b{font-size:13.5px}.act em{font-style:normal;color:#80848E;font-size:12px;display:block;margin-top:2px}')
    [void]$sb.Append('.foot{margin-top:22px;color:#9AA0AA;font-size:12px;text-align:center}@media print{body{background:#fff}.card,.hero,.kpi{break-inside:avoid}}')
    [void]$sb.Append('</style></head><body><div class="wrap">')
    [void]$sb.Append('<div class="hero"><div><div class="score">' + $s.score + '<span style="font-size:14px;color:#80848E;font-weight:400"> / 100</span></div><div class="meta">健康评分</div></div><div style="flex:1">')
    [void]$sb.Append('<div style="font-size:19px;font-weight:700">运维总管 · 系统体检报告</div>')
    [void]$sb.Append('<div class="meta">' + (& $enc $s.metrics.os) + ' · ' + $env:COMPUTERNAME + ' · ' + $env:USERNAME + ' · ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' · OpsMaster v11.1</div>')
    [void]$sb.Append('<div class="meta" style="margin-top:4px">开机 ' + (& $enc $s.metrics.uptime) + '（上次开机 ' + (& $enc $s.metrics.bootTime) + '）</div></div></div>')
    $m = $s.metrics
    [void]$sb.Append('<div class="kpis">')
    [void]$sb.Append('<div class="kpi"><span class="meta">CPU 占用</span><b>' + $(if ($m.cpu.usage -ge 0) { $m.cpu.usage.ToString('0.0') + '%' } else { '—' }) + '</b><div class="bar"><i style="width:' + $(if ($m.cpu.usage -ge 0) { $m.cpu.usage } else { 0 }) + '%;background:' + $(if ($m.cpu.usage -ge 85) { '#D34B4B' } elseif ($m.cpu.usage -ge 70) { '#C68320' } else { '#169670' }) + '"></i></div></div>')
    [void]$sb.Append('<div class="kpi"><span class="meta">内存占用</span><b>' + $m.mem.load.ToString() + '%</b><div class="bar"><i style="width:' + $m.mem.load.ToString() + '%;background:' + $(if ($m.mem.load -ge 90) { '#D34B4B' } elseif ($m.mem.load -ge 75) { '#C68320' } else { '#169670' }) + '"></i></div></div>')
    $sysD = @($m.disks | Where-Object { $_.isSystem } | Select-Object -First 1)
    [void]$sb.Append('<div class="kpi"><span class="meta">系统盘剩余</span><b>' + $(if ($sysD) { $sysD.freePct.ToString() + '%' } else { '—' }) + '</b><div class="bar"><i style="width:' + $(if ($sysD) { $sysD.freePct.ToString() } else { '0' }) + '%;background:' + $(if ($sysD -and $sysD.freePct -lt 8) { '#D34B4B' } elseif ($sysD -and $sysD.freePct -lt 15) { '#C68320' } else { '#169670' }) + '"></i></div></div>')
    $net = @($m.net | Select-Object -First 1)
    [void]$sb.Append('<div class="kpi"><span class="meta">网关延迟</span><b>' + $(if ($net -and $null -ne $net.pingMs) { $net.pingMs.ToString() + ' ms' } else { '—' }) + '</b><div class="bar"><i style="width:' + $(if ($net -and $net.pingMs) { [math]::Min(100, $net.pingMs).ToString() } else { '0' }) + '%;background:' + $(if ($net -and $net.pingMs -ge 100) { '#D34B4B' } elseif ($net -and $net.pingMs -ge 80) { '#C68320' } else { '#169670' }) + '"></i></div></div>')
    [void]$sb.Append('</div>')
    [void]$sb.Append('<div class="kpis"><div class="kpi"><span class="meta">正常</span><b style="color:#169670">' + $s.good + '</b></div><div class="kpi"><span class="meta">注意</span><b style="color:#C68320">' + $s.warn + '</b></div><div class="kpi"><span class="meta">异常</span><b style="color:#D34B4B">' + $s.bad + '</b></div><div class="kpi"><span class="meta">检查项</span><b>' + $s.total + '</b></div></div>')

    $lastGroup = $null
    foreach ($it in $s.findings) {
        if ($it.group -ne $lastGroup) {
            if ($null -ne $lastGroup) { [void]$sb.Append('</tbody></table></div>') }
            [void]$sb.Append('<h2>' + (& $enc $it.group) + '</h2><div class="card"><table><thead><tr><th style="width:30%">检查项</th><th style="width:26%">结果</th><th>说明与建议</th></tr></thead><tbody>')
            $lastGroup = $it.group
        }
        $cls = if ($it.level -eq 2) { 'r' } elseif ($it.level -eq 1) { 'y' } else { 'g' }
        [void]$sb.Append('<tr><td><span class="dot ' + $cls + '"></span>' + (& $enc $it.name) + '</td><td>' + (& $enc $it.value) + '</td><td class="tip">' + (& $enc $it.tip) + '</td></tr>')
    }
    if ($null -ne $lastGroup) { [void]$sb.Append('</tbody></table></div>') }

    if ($m.topMem.Count -gt 0) {
        [void]$sb.Append('<h2>内存占用 TOP5 进程</h2><div class="card"><table><thead><tr><th>进程</th><th>PID</th><th>内存 MB</th></tr></thead><tbody>')
        foreach ($p in $m.topMem) { [void]$sb.Append('<tr><td>' + (& $enc $p.name) + '</td><td>' + $p.pid + '</td><td>' + $p.memMB + '</td></tr>') }
        [void]$sb.Append('</tbody></table></div>')
    }
    if ($m.topCpu.Count -gt 0) {
        [void]$sb.Append('<h2>CPU 占用 TOP5 进程</h2><div class="card"><table><thead><tr><th>进程</th><th>PID</th><th>CPU %</th></tr></thead><tbody>')
        foreach ($p in $m.topCpu) { [void]$sb.Append('<tr><td>' + (& $enc $p.name) + '</td><td>' + $p.pid + '</td><td>' + $p.cpuPct + '</td></tr>') }
        [void]$sb.Append('</tbody></table></div>')
    }

    [void]$sb.Append('<h2>可一键执行的优化</h2><div class="card">')
    foreach ($a in $s.actions) {
        [void]$sb.Append('<div class="act"><b>☐ ' + (& $enc $a.title) + '</b><em>' + (& $enc $a.desc) + '</em></div>')
    }
    [void]$sb.Append('</div>')
    if ($s.advice.Count -gt 0) {
        [void]$sb.Append('<h2>详细优化建议（需人工操作）</h2><div class="card">')
        foreach ($ad in $s.advice) {
            [void]$sb.Append('<div class="act"><b>' + (& $enc $ad.title) + '</b><em>' + (& $enc $ad.why) + '</em>')
            [void]$sb.Append('<ol style="margin:6px 0 0 18px;padding:0;color:#606672;font-size:12.5px">')
            foreach ($st in $ad.steps) { [void]$sb.Append('<li>' + (& $enc $st) + '</li>') }
            [void]$sb.Append('</ol></div>')
        }
        [void]$sb.Append('</div>')
    }
    [void]$sb.Append('<div class="foot">本报告由 运维总管 OpsMaster v11.1 生成 · 资源数据为采样时刻快照</div></div></body></html>')
    return $sb.ToString()
}

Register-Route 'POST' '/api/checkup/run' {
    param($ctx)
    $s = Get-CheckupSnapshot
    $html = Build-CheckupHtml $s
    $file = Join-Path $script:DataDir ('体检报告_' + (Get-Date).ToString('yyyyMMdd_HHmmss') + '.html')
    [IO.File]::WriteAllText($file, $html, $script:Utf8)
    Write-Audit '体检' '系统资源体检' $env:COMPUTERNAME $true ('得分 ' + $s.score + '，异常 ' + $s.bad + ' / 注意 ' + $s.warn)
    return OkJson ([pscustomobject]@{
        score = $s.score; total = $s.total; bad = $s.bad; warn = $s.warn; good = $s.good
        file = (Split-Path $file -Leaf); at = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        metrics = $s.metrics; findings = $s.findings; actions = $s.actions; advice = $s.advice
    })
}

Register-Route 'POST' '/api/checkup/optimize' {
    param($ctx)
    $allowed = @('clean-safe', 'recycle', 'flushdns', 'power-high', 'faststartup-on', 'hibernate-off', 'trim', 'sfc-dism')
    $raw = @(B $ctx 'actions' @())
    $list = @()
    foreach ($x in $raw) {
        $v = [string]$x
        if ($allowed -contains $v -and $list -notcontains $v) { $list += $v }
    }
    if ($list.Count -eq 0) { throw '请至少选择一个优化项' }
    $task = Start-BackgroundTask 'checkupopt' '体检优化' ([pscustomobject]@{ actions = @($list) })
    return OkJson $task
}


Register-Route 'GET' '/api/checkup/report' {
    param($ctx)
    $name = [string](Q $ctx 'name' '')
    if ($name -notmatch '^体检报告_\d{8}_\d{6}\.html$') { throw '文件名不合法' }
    $p = Join-Path $script:DataDir $name
    if (-not (Test-Path $p)) { throw '报告不存在' }
    return @{ '__file' = $p; '__mime' = 'text/html; charset=utf-8' }
}

# ── 配置包 ──
$script:ConfigEntries = @(
    'data\收藏模块.txt',
    'data\ipbook.tsv',
    'data\whitelist.txt',
    'data\port-bindings.txt',
    'data\history.csv',
    'data\web\disabled_shares.json',
    'data\web\usb_whitelist.json',
    'data\web\usb_history.json'
)

Register-Route 'GET' '/api/config/info' {
    param($ctx)
    $items = @()
    foreach ($rel in $script:ConfigEntries) {
        $full = Join-Path $script:ProjectDir $rel
        $exists = Test-Path $full
        $size = 0
        if ($exists) { try { $size = (Get-Item $full).Length } catch { } }
        $items += [pscustomobject]@{ name = $rel; exists = $exists; size = $size }
    }
    return OkJson ([pscustomobject]@{ items = @($items); root = $script:ProjectDir })
}

Register-Route 'GET' '/api/config/export' {
    param($ctx)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $dir = Join-Path $script:DataDir 'exports'
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $file = Join-Path $dir ('OpsMaster配置_' + $env:COMPUTERNAME + '_' + (Get-Date).ToString('yyyyMMdd_HHmmss') + '.opsconfig')
    $zip = [IO.Compression.ZipFile]::Open($file, 'Create')
    $n = 0
    try {
        foreach ($rel in $script:ConfigEntries) {
            $full = Join-Path $script:ProjectDir $rel
            if (-not (Test-Path $full)) { continue }
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $full, ($rel -replace '\\', '/'))
            $n++
        }
        $info = '运维总管 OpsMaster 配置包' + "`r`n" + '时间：' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + "`r`n" + '机器：' + $env:COMPUTERNAME + "`r`n" + '文件：' + $n
        $e = $zip.CreateEntry('opsconfig.txt')
        $w = New-Object IO.StreamWriter($e.Open(), (New-Object System.Text.UTF8Encoding($true)))
        $w.Write($info)
        $w.Dispose()
    } finally { $zip.Dispose() }
    Write-Audit '配置' '导出配置包' (Split-Path $file -Leaf) $true ('文件 ' + $n + ' 个')
    return @{ '__file' = $file; '__mime' = 'application/octet-stream' }
}

Register-Route 'POST' '/api/config/import' {
    param($ctx)
    $path = ([string](B $ctx 'path' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($path)) { throw '请填写配置包路径' }
    if (-not (Test-Path $path -PathType Leaf)) { throw "文件不存在：$path" }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stamp = (Get-Date).ToString('yyyyMMdd_HHmmss')
    $bak = Join-Path $script:ProjectDir ('logs\配置备份\' + $stamp)
    if (-not (Test-Path $bak)) { New-Item -ItemType Directory -Force -Path $bak | Out-Null }
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    $n = 0
    try {
        foreach ($e in $zip.Entries) {
            if ($e.FullName.EndsWith('/')) { continue }
            $rel = $e.FullName -replace '/', '\'
            if ($rel -eq 'opsconfig.txt') { continue }
            if (-not $rel.StartsWith('data\', [StringComparison]::OrdinalIgnoreCase)) { continue }
            if ($rel.Contains('..')) { continue }
            $dst = Join-Path $script:ProjectDir $rel
            $dstDir = Split-Path $dst -Parent
            if (-not (Test-Path $dstDir)) { New-Item -ItemType Directory -Force -Path $dstDir | Out-Null }
            if (Test-Path $dst) { try { Copy-Item $dst (Join-Path $bak (Split-Path $dst -Leaf)) -Force } catch { } }
            $in = $e.Open()
            $fs = [IO.File]::Create($dst)
            try { $in.CopyTo($fs) } finally { $fs.Dispose(); $in.Dispose() }
            $n++
        }
    } finally { $zip.Dispose() }
    Write-Audit '配置' '导入配置包' (Split-Path $path -Leaf) $true ('文件 ' + $n + ' 个')
    return OkJson ([pscustomobject]@{ imported = $n; backup = $bak })
}