# ═══════════════════════════════════════════════════════════
#  磁盘清理 DiskClean · 扫描 / 清理核心（v11.0 新增）
#  本文件只定义函数，不在顶层执行任务；
#  由 Worker.ps1 以 Kind=diskclean 调用 Invoke-DiskCleanTask，
#  Api.DiskClean.ps1 也会 dot-source 本文件以复用扫描函数。
#  兼容 PowerShell 5.1（禁止 PS7 语法）
# ═══════════════════════════════════════════════════════════

# ── 通用小工具（本文件独立可用，不依赖 Worker 进程的函数集） ──

function Test-DcAdmin {
    try {
        $id = [Security.Principal.WindowsIdentity]::GetCurrent()
        $pr = New-Object Security.Principal.WindowsPrincipal($id)
        return $pr.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    } catch { return $false }
}

function Write-DcLog([string]$text, [string]$level = 'info') {
    try {
        if (Get-Command Add-Log -CommandType Function -ErrorAction SilentlyContinue) { Add-Log $text $level }
    } catch { }
}

# 审计：Worker 进程没有 Api.Tools.ps1 的 Write-Audit，这里做本地兼容
function Write-DiskAudit([string]$cat, [string]$action, [string]$target, [bool]$ok, [string]$detail) {
    try {
        if (Get-Command Write-Audit -CommandType Function -ErrorAction SilentlyContinue) {
            Write-Audit $cat $action $target $ok $detail
            return
        }
        $dir = Join-Path $script:ProjectDir 'logs'
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        $cat = [string]$cat -replace "[\t\r\n]", ' '
        $action = [string]$action -replace "[\t\r\n]", ' '
        $target = [string]$target -replace "[\t\r\n]", ' '
        $detail = [string]$detail -replace "[\t\r\n]", ' '
        $res = $(if ($ok) { '成功' } else { '失败' })
        $line = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + "`t" + $cat + "`t" + $action + "`t" + $target + "`t" + $res + "`t" + $detail
        $enc = New-Object System.Text.UTF8Encoding($true)
        [IO.File]::AppendAllText((Join-Path $dir '操作审计.log'), $line + "`r`n", $enc)
    } catch { }
}

# 统一调用原生命令：Worker 进程用 Invoke-Capture，Api 进程用 Invoke-Native
function Invoke-DiskNative([string]$file, [string]$arguments, [int]$timeoutMs = 120000) {
    if (Get-Command Invoke-Capture -CommandType Function -ErrorAction SilentlyContinue) {
        $r = Invoke-Capture $file $arguments $timeoutMs
        return [pscustomobject]@{ code = [int]$r.code; text = [string]$r.text }
    }
    $r = Invoke-Native $file $arguments $timeoutMs
    return [pscustomobject]@{ code = [int]$r.code; text = ([string]$r.out + "`r`n" + [string]$r.err) }
}

# 目录递归统计（无权限项跳过；不跟随重解析点）
function Get-DcDirStat([string]$path) {
    $size = [int64]0
    $files = 0
    if ([string]::IsNullOrWhiteSpace($path)) { return [pscustomobject]@{ size = [int64]0; files = 0 } }
    if (-not (Test-Path -LiteralPath $path)) { return [pscustomobject]@{ size = [int64]0; files = 0 } }
    try {
        $m = Get-ChildItem -LiteralPath $path -Recurse -File -Force -ErrorAction SilentlyContinue -Attributes !ReparsePoint |
             Measure-Object -Property Length -Sum
        if ($m.Sum) { $size = [int64]$m.Sum }
        $files = [int]$m.Count
    } catch { }
    return [pscustomobject]@{ size = $size; files = $files }
}

# 多路径汇总
function Get-DcMultiStat([string[]]$paths) {
    $size = [int64]0
    $files = 0
    if ($null -eq $paths) { return [pscustomobject]@{ size = [int64]0; files = 0 } }
    foreach ($p in $paths) {
        if ([string]::IsNullOrWhiteSpace($p)) { continue }
        $r = Get-DcDirStat $p
        $size += $r.size
        $files += $r.files
    }
    return [pscustomobject]@{ size = $size; files = $files }
}

function Get-DcFileStat([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return [pscustomobject]@{ size = [int64]0; files = 0 } }
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        try {
            $fi = Get-Item -LiteralPath $path -Force
            return [pscustomobject]@{ size = [int64]$fi.Length; files = 1 }
        } catch { }
    }
    return [pscustomobject]@{ size = [int64]0; files = 0 }
}

# 解析 powercfg / vssadmin 输出中的容量文本（如 "1.15 GB"）
function Parse-DcSizeText([string]$text) {
    $v = [int64]0
    if ([string]::IsNullOrWhiteSpace($text)) { return $v }
    $m = [regex]::Match($text, '([0-9]+(?:\.[0-9]+)?)\s*(B|KB|MB|GB|TB)\b', 'IgnoreCase')
    if (-not $m.Success) { return $v }
    $num = [double]$m.Groups[1].Value
    switch ($m.Groups[2].Value.ToUpperInvariant()) {
        'B'  { $v = [int64][Math]::Round($num) }
        'KB' { $v = [int64][Math]::Round($num * 1KB) }
        'MB' { $v = [int64][Math]::Round($num * 1MB) }
        'GB' { $v = [int64][Math]::Round($num * 1GB) }
        'TB' { $v = [int64][Math]::Round($num * 1TB) }
    }
    return $v
}

function Get-DcRecycleRoots {
    $roots = @()
    try {
        foreach ($d in [IO.DriveInfo]::GetDrives()) {
            if (-not $d.IsReady) { continue }
            if ($d.DriveType -ne [IO.DriveType]::Fixed) { continue }
            $rb = Join-Path $d.RootDirectory '$Recycle.Bin'
            if (Test-Path -LiteralPath $rb) { $roots += $rb }
        }
    } catch { }
    return $roots
}

# Edge / Chrome 只统计指定缓存子目录（不碰书签、密码、历史）
function Get-DcBrowserCachePaths {
    $roots = @()
    $bases = @(
        (Join-Path $env:LOCALAPPDATA 'Microsoft\Edge\User Data'),
        (Join-Path $env:LOCALAPPDATA 'Google\Chrome\User Data')
    )
    foreach ($base in $bases) {
        if (-not (Test-Path -LiteralPath $base)) { continue }
        $profs = @()
        try { $profs = @(Get-ChildItem -LiteralPath $base -Directory -Force -ErrorAction SilentlyContinue) } catch { }
        foreach ($prof in $profs) {
            if ($prof.Name -ne 'Default' -and $prof.Name -notlike 'Profile *') { continue }
            foreach ($sub in @('Cache', 'CacheData', 'Code Cache', 'GPUCache')) {
                $cp = Join-Path $prof.FullName $sub
                if (Test-Path -LiteralPath $cp) { $roots += $cp }
            }
        }
    }
    return $roots
}

# ── 扫描项解释（与 exe 版同口径，id 固定） ──

function Get-DcExplain([string]$id) {
    switch ($id) {
        'temp-user' {
            return '这是当前用户的临时文件目录（%TEMP%），软件安装、解压、运行时产生的中转文件都放在这里。删除影响：正在运行的程序若占用个别文件会自动跳过，不影响系统与已安装软件；删除后不能恢复，但这些文件本就是一次性中转数据。建议：可直接清理，安全项，系统会自动重建需要的目录。'
        }
        'temp-windows' {
            return '这是 Windows 系统级临时目录（C:\Windows\Temp），系统服务与安装程序使用。删除影响：普通权限下无权限的文件会被跳过，已存在的临时文件删除后不可恢复但通常无用途。建议：可安全清理；若以管理员身份运行可清得更彻底。'
        }
        'thumbnails' {
            return '这是资源管理器的缩略图与图标缓存（thumbcache_*.db、iconcache_*.db、IconCache.db）。删除影响：仅让文件夹缩略图、图标需要重新生成，不会删除任何照片或文档；缓存被系统占用时会跳过，重启资源管理器或电脑后可再清。建议：可安全清理，首次打开图片文件夹会稍慢一瞬。'
        }
        'dxcache' {
            return '这是 DirectX 着色器缓存（D3DSCache），游戏与 3D 程序编译着色器后缓存于此。删除影响：不影响游戏存档与设置，下次运行游戏时会重新编译着色器，首次加载可能略慢。建议：可安全清理。'
        }
        'wer' {
            return '这是 Windows 错误报告队列（ProgramData 与用户目录下的 WER），保存程序崩溃报告与内存转储副本。删除影响：只影响历史故障报告，不影响系统运行；报告删除后不可恢复，若近期需要向厂商排查崩溃可先保留。建议：没有正在排查的蓝屏/崩溃问题时可清理。'
        }
        'delivery' {
            return '这是 Windows 更新传递优化（Delivery Optimization）的下载缓存，位于 NetworkService 配置文件下。删除影响：仅清除已下载的更新安装包缓存，不影响已安装更新；系统需要时会重新下载。建议：可安全清理，完整统计需要管理员权限。'
        }
        'recycle' {
            return '这是各盘回收站（$Recycle.Bin），存放你删除到回收站的文件。删除影响：清空后回收站中的文件无法再通过“还原”找回，请先确认没有误删文件。建议：确认无误后再清理；可与“仅安全项”一起执行。'
        }
        'browser-cache' {
            return '这是 Edge / Chrome 各配置文件下的网页缓存（仅 Cache、CacheData、Code Cache、GPUCache 子目录）。删除影响：网页首次打开会稍慢，需要重新缓存；书签、密码、自动填充、历史记录均不会被触碰。建议：可安全清理；清理前最好关闭浏览器，占用中的文件会自动跳过。'
        }
        'update-cache' {
            return '这是 Windows 更新下载缓存（SoftwareDistribution\Download），已下载的更新安装包。删除影响：已安装的更新不受影响；未完成的更新下次检查时会重新下载。清理时会临时停止 wuauserv（Windows Update）服务并在结束后重新启动。需要管理员权限。建议：磁盘紧张时可清理，谨慎操作。'
        }
        'prefetch' {
            return '这是 Windows 预读取目录（Prefetch），记录应用启动跟踪信息以加速开机与启动。删除影响：短期内应用启动可能变慢，系统会在使用中重新生成；不影响功能与数据。需要管理员权限。建议：可清理但收益较小，不建议频繁清理。'
        }
        'dumps' {
            return '这是系统内存转储文件（C:\Windows\MEMORY.DMP 与 Minidump 目录），蓝屏或崩溃时生成，供排查故障使用。删除影响：删除后无法再分析历史蓝屏原因；不影响系统运行。需要管理员权限。建议：确认近期没有需要分析的蓝屏问题后再删除。'
        }
        'logs-old' {
            return '这是旧的系统组件日志（C:\Windows\Logs\CBS 等）与 WindowsUpdate.log，记录系统服务与更新安装过程。删除影响：仅丢失历史排障日志，不影响系统功能；删除后不可恢复。需要管理员权限。建议：系统运行稳定、不需要回溯安装日志时可清理。'
        }
        'windows-old' {
            return '这是系统升级/重装后保留的旧 Windows 目录（Windows.old），用于回退到上一版本系统。删除影响：删除后将无法通过“恢复”回退到旧版本 Windows，目录内旧系统文件不可恢复；你的个人文档通常在新系统用户目录中，不受影响。高风险，需要管理员权限。建议：确认新系统运行稳定、不需要回退后再删除，优先使用系统自带“磁盘清理/以前的 Windows 安装”。'
        }
        'shadow' {
            return '这是系统还原点与卷影副本（VSS），用于系统还原、文件以前版本恢复。删除影响：删除全部还原点后无法再把系统还原到之前的状态，也无法恢复文件的“以前的版本”；不影响当前系统运行。高风险，需要管理员权限，删除动作执行 vssadmin delete shadows /all /quiet。建议：清理前先确认当前系统状态良好，必要时先在“系统保护”中新建一个还原点。'
        }
        'hiberfil' {
            return '这是休眠文件 C:\hiberfil.sys，大小约为物理内存的 40%–75%，用于休眠与快速启动。直接删除文件会被系统重建，因此本模块通过 powercfg /hibernate off 关闭休眠来移除它。删除影响：关闭后“休眠”功能与“快速启动”不可用，开机可能略慢；以后可用 powercfg /hibernate on 重新开启。高风险，需要管理员权限。建议：笔记本若依赖休眠/快速启动请保留；台式机或不需要休眠时可关闭释放数 GB 空间。'
        }
        'dism' {
            return '这是系统组件存储（WinSxS）清理动作，通过 DISM /Online /Cleanup-Image /StartComponentCleanup 执行，清理被取代的旧系统更新组件。无法提前精确预估可释放大小（需 DISM 分析），通常为数百 MB 到数 GB；执行时间可能长达十几分钟到半小时，期间系统正常使用但磁盘占用较高。删除影响：清理后无法卸载已被取代的旧更新，不影响当前系统；操作安全、微软官方支持。建议：作为独立动作单独执行，适合磁盘长期紧张时使用。'
        }
    }
    return ''
}

function New-DcItem([string]$id, [string]$name, [string]$path, [int64]$size, [int]$files,
        [string]$level, [bool]$needAdmin, [string]$kind, [bool]$available) {
    return [pscustomobject]@{
        id        = $id
        name      = $name
        path      = $path
        size      = $size
        files     = $files
        level     = $level
        explain   = (Get-DcExplain $id)
        needAdmin = $needAdmin
        kind      = $kind
        available = $available
    }
}

# ── 扫描入口 ──
function Invoke-DiskCleanScan {
    $admin = Test-DcAdmin
    $list = New-Object System.Collections.ArrayList

    # 1 用户临时文件
    $tempPaths = @($env:TEMP)
    if ($env:TMP -and $env:TMP -ne $env:TEMP) { $tempPaths += $env:TMP }
    $st = Get-DcMultiStat $tempPaths
    [void]$list.Add((New-DcItem 'temp-user' '用户临时文件' ($tempPaths -join '；') $st.size $st.files 'safe' $false 'dir' $true))

    # 2 Windows 临时文件
    $winTemp = Join-Path $env:SystemRoot 'Temp'
    $st = Get-DcDirStat $winTemp
    [void]$list.Add((New-DcItem 'temp-windows' 'Windows 临时文件' $winTemp $st.size $st.files 'safe' $false 'dir' $true))

    # 3 缩略图 / 图标缓存
    $expDir = Join-Path $env:LOCALAPPDATA 'Microsoft\Windows\Explorer'
    $thumbSize = [int64]0; $thumbFiles = 0
    if (Test-Path -LiteralPath $expDir) {
        foreach ($pat in @('thumbcache_*.db', 'iconcache_*.db')) {
            try {
                $fs = @(Get-ChildItem -LiteralPath $expDir -Filter $pat -File -Force -ErrorAction SilentlyContinue)
                foreach ($f in $fs) { $thumbSize += [int64]$f.Length; $thumbFiles++ }
            } catch { }
        }
    }
    $iconDb = Join-Path $env:LOCALAPPDATA 'IconCache.db'
    $ist = Get-DcFileStat $iconDb
    $thumbSize += $ist.size; $thumbFiles += $ist.files
    [void]$list.Add((New-DcItem 'thumbnails' '缩略图与图标缓存' ($expDir + '（thumbcache/iconcache）；' + $iconDb) $thumbSize $thumbFiles 'safe' $false 'dir' $true))

    # 4 DirectX 着色器缓存
    $dxc = Join-Path $env:LOCALAPPDATA 'D3DSCache'
    $st = Get-DcDirStat $dxc
    [void]$list.Add((New-DcItem 'dxcache' 'DirectX 着色器缓存' $dxc $st.size $st.files 'safe' $false 'dir' $true))

    # 5 Windows 错误报告
    $werPaths = @(
        (Join-Path $env:ProgramData 'Microsoft\Windows\WER'),
        (Join-Path $env:LOCALAPPDATA 'Microsoft\Windows\WER')
    )
    $st = Get-DcMultiStat $werPaths
    [void]$list.Add((New-DcItem 'wer' 'Windows 错误报告' ($werPaths -join '；') $st.size $st.files 'safe' $false 'dir' $true))

    # 6 传递优化缓存
    $doCache = Join-Path $env:SystemRoot 'ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache'
    $st = Get-DcDirStat $doCache
    [void]$list.Add((New-DcItem 'delivery' '传递优化缓存' $doCache $st.size $st.files 'safe' $false 'dir' $true))

    # 7 回收站
    $rbPaths = Get-DcRecycleRoots
    $st = Get-DcMultiStat $rbPaths
    [void]$list.Add((New-DcItem 'recycle' '回收站' (($rbPaths | ForEach-Object { $_ }) -join '；') $st.size $st.files 'safe' $false 'recycle' $true))

    # 8 浏览器缓存（仅指定子目录）
    $browserPaths = Get-DcBrowserCachePaths
    $st = Get-DcMultiStat $browserPaths
    $browserPathText = 'Edge/Chrome 各配置文件下的 Cache / CacheData / Code Cache / GPUCache'
    [void]$list.Add((New-DcItem 'browser-cache' 'Edge / Chrome 缓存' $browserPathText $st.size $st.files 'safe' $false 'dir' $true))

    # 9 Windows 更新下载缓存
    $wuCache = Join-Path $env:SystemRoot 'SoftwareDistribution\Download'
    $st = Get-DcDirStat $wuCache
    [void]$list.Add((New-DcItem 'update-cache' 'Windows 更新下载缓存' $wuCache $st.size $st.files 'warn' $true 'dir' $true))

    # 10 Prefetch
    $prefetch = Join-Path $env:SystemRoot 'Prefetch'
    $st = Get-DcDirStat $prefetch
    [void]$list.Add((New-DcItem 'prefetch' 'Prefetch 预读取' $prefetch $st.size $st.files 'warn' $true 'dir' $true))

    # 11 内存转储
    $memDmp = Join-Path $env:SystemRoot 'MEMORY.DMP'
    $miniDir = Join-Path $env:SystemRoot 'Minidump'
    $dmpSize = [int64]0; $dmpFiles = 0
    $m1 = Get-DcFileStat $memDmp; $dmpSize += $m1.size; $dmpFiles += $m1.files
    $m2 = Get-DcDirStat $miniDir; $dmpSize += $m2.size; $dmpFiles += $m2.files
    [void]$list.Add((New-DcItem 'dumps' '内存转储文件' ($memDmp + '；' + $miniDir + '\*.dmp') $dmpSize $dmpFiles 'warn' $true 'dir' $true))

    # 12 旧系统日志
    $cbsDir = Join-Path $env:SystemRoot 'Logs\CBS'
    $winUpdateLog = Join-Path $env:SystemRoot 'WindowsUpdate.log'
    $logsSize = [int64]0; $logsFiles = 0
    $l1 = Get-DcDirStat $cbsDir; $logsSize += $l1.size; $logsFiles += $l1.files
    $l2 = Get-DcFileStat $winUpdateLog; $logsSize += $l2.size; $logsFiles += $l2.files
    [void]$list.Add((New-DcItem 'logs-old' '旧系统日志（CBS / WindowsUpdate）' ($cbsDir + '；' + $winUpdateLog) $logsSize $logsFiles 'warn' $true 'dir' $true))

    # 13 Windows.old
    $oldDir = Join-Path $env:SystemDrive 'Windows.old'
    $st = Get-DcDirStat $oldDir
    [void]$list.Add((New-DcItem 'windows-old' 'Windows.old 旧系统' $oldDir $st.size $st.files 'danger' $true 'windowsold' $true))

    # 14 系统还原点 / 卷影副本
    $shadowCount = 0; $shadowUsed = [int64]0; $shadowAvailable = $true
    if (-not $admin) {
        $shadowAvailable = $false
    } else {
        try {
            $sr = Invoke-DiskNative 'vssadmin.exe' 'list shadows' 30000
            if ($sr.code -eq 0) {
                # 兼容中英文输出：Shadow Copy ID / 卷影副本 ID
                $shadowCount = ([regex]::Matches($sr.text, '(?:Shadow Copy ID|卷影副本\s*ID)\s*[:：]')).Count
            }
            $ss = Invoke-DiskNative 'vssadmin.exe' 'list shadowstorage' 30000
            if ($ss.code -eq 0) {
                $mm = [regex]::Match($ss.text, '(?:Used Shadow Copy Storage space|已用卷影(?:副本|复制)存储空间|已使用卷影(?:副本|复制)存储空间)\s*[:：]\s*([0-9]+(?:\.[0-9]+)?\s*[KMGTP]?B)', 'IgnoreCase')
                if ($mm.Success) { $shadowUsed = Parse-DcSizeText $mm.Groups[1].Value }
            }
        } catch { $shadowAvailable = $false }
    }
    $shadowPath = 'vssadmin list shadows（系统还原点 / 卷影副本，跨盘统计）'
    [void]$list.Add((New-DcItem 'shadow' '系统还原点 / 卷影副本' $shadowPath $shadowUsed $shadowCount 'danger' $true 'shadow' $shadowAvailable))

    # 15 休眠文件
    $hiber = Join-Path $env:SystemDrive 'hiberfil.sys'
    $hst = Get-DcFileStat $hiber
    [void]$list.Add((New-DcItem 'hiberfil' '休眠文件 hiberfil.sys' $hiber $hst.size $hst.files 'danger' $true 'hiberfil' $hst.files -gt 0))

    # 16 DISM 组件存储清理（非目录扫描，大小无法预估）
    [void]$list.Add((New-DcItem 'dism' '系统组件存储清理（DISM）' 'Dism.exe /Online /Cleanup-Image /StartComponentCleanup' 0 0 'warn' $true 'dism' $true))

    # 枚举输出，调用方用 @() 收集；不要用逗号包裹（否则 JSON 会多一层数组）
    return $list
}

# ── 删除实现 ──

# 删除目录内容但保留根目录；返回 deleted/skipped/failed
function Remove-DcDirContents([string]$path) {
    $deleted = 0; $skipped = 0; $failed = 0
    if ([string]::IsNullOrWhiteSpace($path) -or -not (Test-Path -LiteralPath $path)) {
        return [pscustomobject]@{ deleted = 0; skipped = 0; failed = 0 }
    }
    $files = @()
    try { $files = @(Get-ChildItem -LiteralPath $path -Recurse -File -Force -ErrorAction SilentlyContinue) } catch { }
    foreach ($f in $files) {
        try {
            Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop
            $deleted++
        } catch {
            $msg = [string]$_.Exception.Message
            if ($msg -match '正在使用|占用|拒绝访问|Access is denied|being used|another process|另一个进程|锁定|locked|denied') {
                $skipped++
            } else {
                $failed++
            }
        }
    }
    # 删除已清空的子目录（从最深层开始）
    try {
        $dirs = @(Get-ChildItem -LiteralPath $path -Directory -Recurse -Force -ErrorAction SilentlyContinue |
            Sort-Object -Property FullName -Descending)
        foreach ($d in $dirs) {
            try { Remove-Item -LiteralPath $d.FullName -Force -Recurse -ErrorAction Stop } catch { }
        }
    } catch { }
    return [pscustomobject]@{ deleted = $deleted; skipped = $skipped; failed = $failed }
}

# 整棵目录删除（Windows.old）：优先用 Worker 进程已有的 Remove-TreeFast，否则 robocopy 镜像兜底
function Remove-DcTree([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path) -or -not (Test-Path -LiteralPath $path)) { return }
    if (Get-Command Remove-TreeFast -CommandType Function -ErrorAction SilentlyContinue) {
        Remove-TreeFast $path
        return
    }
    $empty = Join-Path $env:TEMP ('opsdc_empty_' + [Guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Force -Path $empty | Out-Null
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = 'robocopy.exe'
        $psi.Arguments = "`"$empty`" `"$path`" /MIR /MT:32 /R:1 /W:1 /NFL /NDL /NP /NJH /NJS"
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $p = [System.Diagnostics.Process]::Start($psi)
        $p.WaitForExit(900000) | Out-Null
        try { $p.Close() } catch { }
    } catch { } finally {
        try { Remove-Item -LiteralPath $empty -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    }
    if (Test-Path -LiteralPath $path) {
        try { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    }
}

# 清空回收站（SHEmptyRecycleBin；失败回退 Clear-RecycleBin）
function Clear-DcRecycleBin {
    $pre = Get-DcMultiStat (Get-DcRecycleRoots)
    $deleted = 0; $skipped = 0; $failed = 0; $message = ''
    try {
        if (-not ('OpsDcRecycleBin' -as [type])) {
            Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class OpsDcRecycleBin {
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern uint SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);
}
'@
        }
        # SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND
        $rc = [OpsDcRecycleBin]::SHEmptyRecycleBin([IntPtr]::Zero, $null, 7)
        if ($rc -eq 0) {
            $deleted = $pre.files
            $message = '回收站已清空'
        } else {
            $failed = 1
            $message = "SHEmptyRecycleBin 返回 0x$('{0:X8}' -f $rc)"
        }
    } catch {
        try {
            Clear-RecycleBin -Force -ErrorAction Stop
            $deleted = $pre.files
            $message = '回收站已清空（Clear-RecycleBin）'
        } catch {
            $skipped = 1
            $message = '清空回收站失败：' + $_.Exception.Message
        }
    }
    return [pscustomobject]@{ deleted = $deleted; skipped = $skipped; failed = $failed; message = $message }
}

# 各盘可用空间快照
function Get-DcFreeMap {
    $h = @{}
    try {
        foreach ($d in [IO.DriveInfo]::GetDrives()) {
            if ($d.IsReady) { $h[$d.Name.TrimEnd('\').ToUpperInvariant()] = [int64]$d.AvailableFreeSpace }
        }
    } catch { }
    return $h
}

function Get-DcOptValue($opt, [string]$key, $default) {
    if ($null -ne $opt -and $opt.ContainsKey($key) -and $null -ne $opt[$key]) { return $opt[$key] }
    return $default
}

# ── 按 id 执行清理 ──
function Invoke-DiskCleanByIds([string[]]$ids, [hashtable]$opt) {
    if ($null -eq $ids) { $ids = @() }
    $runDism = [bool](Get-DcOptValue $opt 'runDism' $false)
    $recycleBin = [bool](Get-DcOptValue $opt 'recycleBin' $false)
    $stopUpdateService = [bool](Get-DcOptValue $opt 'stopUpdateService' $true)
    $cancelFlag = [string](Get-DcOptValue $opt 'cancelFlag' '')

    # 回收站选项与 id 去重合并
    if ($recycleBin -and ($ids -notcontains 'recycle')) { $ids = @($ids) + @('recycle') }
    if ($runDism -and ($ids -notcontains 'dism')) { $ids = @($ids) + @('dism') }

    $before = Get-DcFreeMap
    $details = New-Object System.Collections.ArrayList
    $totalDeleted = 0; $totalSkipped = 0; $totalFailed = 0
    $cancelled = $false
    $wuStopped = $false

    foreach ($id in $ids) {
        if (-not [string]::IsNullOrWhiteSpace($cancelFlag) -and (Test-Path -LiteralPath $cancelFlag)) {
            $cancelled = $true
            Write-DcLog '收到取消请求，停止后续清理项' 'warn'
            break
        }
        $id = [string]$id
        Write-DcLog "▶ 清理：$id" 'step'
        $itemDeleted = 0; $itemSkipped = 0; $itemFailed = 0; $msg = ''; $ok = $true

        switch ($id) {
            'temp-user' {
                foreach ($p in @($env:TEMP, $env:TMP)) {
                    if ([string]::IsNullOrWhiteSpace($p) -or $p -eq 'C:\Windows\Temp') { continue }
                    $r = Remove-DcDirContents $p
                    $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                }
                $msg = '用户临时目录已清理（占用文件已跳过）'
            }
            'temp-windows' {
                $r = Remove-DcDirContents (Join-Path $env:SystemRoot 'Temp')
                $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                $msg = 'Windows 临时目录已清理'
            }
            'thumbnails' {
                $expDir = Join-Path $env:LOCALAPPDATA 'Microsoft\Windows\Explorer'
                $targets = @()
                if (Test-Path -LiteralPath $expDir) {
                    foreach ($pat in @('thumbcache_*.db', 'iconcache_*.db')) {
                        try { $targets += @(Get-ChildItem -LiteralPath $expDir -Filter $pat -File -Force -ErrorAction SilentlyContinue) } catch { }
                    }
                }
                $iconDb = Join-Path $env:LOCALAPPDATA 'IconCache.db'
                if (Test-Path -LiteralPath $iconDb -PathType Leaf) { $targets += (Get-Item -LiteralPath $iconDb -Force) }
                foreach ($f in $targets) {
                    try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop; $itemDeleted++ }
                    catch {
                        $itemSkipped++
                        if (-not $msg) { $msg = '部分缓存被资源管理器占用，已跳过，可重启后再清' }
                    }
                }
                if (-not $msg) { $msg = '缩略图/图标缓存已清理' }
            }
            'dxcache' {
                $r = Remove-DcDirContents (Join-Path $env:LOCALAPPDATA 'D3DSCache')
                $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                $msg = 'DirectX 着色器缓存已清理'
            }
            'wer' {
                foreach ($p in @((Join-Path $env:ProgramData 'Microsoft\Windows\WER'), (Join-Path $env:LOCALAPPDATA 'Microsoft\Windows\WER'))) {
                    $r = Remove-DcDirContents $p
                    $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                }
                $msg = 'Windows 错误报告已清理'
            }
            'delivery' {
                $p = Join-Path $env:SystemRoot 'ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache'
                $r = Remove-DcDirContents $p
                $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                $msg = '传递优化缓存已清理'
            }
            'recycle' {
                $rb = Clear-DcRecycleBin
                $itemDeleted += $rb.deleted; $itemSkipped += $rb.skipped; $itemFailed += $rb.failed
                $msg = $rb.message
                if ($rb.failed -gt 0) { $ok = $false }
            }
            'browser-cache' {
                foreach ($p in (Get-DcBrowserCachePaths)) {
                    $r = Remove-DcDirContents $p
                    $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                }
                $msg = '浏览器缓存目录已清理（书签/密码/历史未触碰）'
            }
            'update-cache' {
                $wu = Join-Path $env:SystemRoot 'SoftwareDistribution\Download'
                if ($stopUpdateService) {
                    Write-DcLog '停止 Windows Update 服务（wuauserv）…'
                    try { Stop-Service -Name wuauserv -Force -ErrorAction Stop; $wuStopped = $true }
                    catch {
                        Write-DcLog ('停止 wuauserv 失败，继续尝试删除：' + $_.Exception.Message) 'warn'
                    }
                }
                try {
                    $r = Remove-DcDirContents $wu
                    $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                    $msg = '更新下载缓存已清理'
                } finally {
                    if ($stopUpdateService -and $wuStopped) {
                        try { Start-Service -Name wuauserv -ErrorAction SilentlyContinue } catch { }
                    }
                }
            }
            'prefetch' {
                $r = Remove-DcDirContents (Join-Path $env:SystemRoot 'Prefetch')
                $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                $msg = 'Prefetch 已清理（系统会重新预读）'
            }
            'dumps' {
                $memDmp = Join-Path $env:SystemRoot 'MEMORY.DMP'
                if (Test-Path -LiteralPath $memDmp -PathType Leaf) {
                    try { Remove-Item -LiteralPath $memDmp -Force -ErrorAction Stop; $itemDeleted++ }
                    catch { $itemSkipped++ }
                }
                $r = Remove-DcDirContents (Join-Path $env:SystemRoot 'Minidump')
                $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                $msg = '内存转储已清理'
            }
            'logs-old' {
                $r = Remove-DcDirContents (Join-Path $env:SystemRoot 'Logs\CBS')
                $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                $wuLog = Join-Path $env:SystemRoot 'WindowsUpdate.log'
                if (Test-Path -LiteralPath $wuLog -PathType Leaf) {
                    try { Remove-Item -LiteralPath $wuLog -Force -ErrorAction Stop; $itemDeleted++ }
                    catch { $itemSkipped++ }
                }
                $msg = '旧系统日志已清理'
            }
            'windows-old' {
                $oldDir = Join-Path $env:SystemDrive 'Windows.old'
                if (Test-Path -LiteralPath $oldDir) {
                    Remove-DcTree $oldDir
                    if (Test-Path -LiteralPath $oldDir) {
                        $itemFailed = 1; $ok = $false
                        $msg = 'Windows.old 未能完全删除（可能需要管理员权限或文件被占用）'
                    } else {
                        $msg = 'Windows.old 已删除'
                    }
                } else {
                    $msg = 'Windows.old 不存在，无需处理'
                }
            }
            'shadow' {
                $sr = Invoke-DiskNative 'vssadmin.exe' 'delete shadows /all /quiet' 300000
                if ($sr.code -eq 0) {
                    $msg = '全部卷影副本/还原点已删除'
                } else {
                    $ok = $false; $itemFailed = 1
                    $msg = '删除卷影副本失败（需管理员权限）：' + ($sr.text.Trim() -split "`r?`n" | Select-Object -Last 2 | Out-String).Trim()
                }
            }
            'hiberfil' {
                # 不直接删除文件：通过 powercfg 关闭休眠，系统自行移除 hiberfil.sys
                $hr = Invoke-DiskNative 'powercfg.exe' '/hibernate off' 60000
                if ($hr.code -eq 0) {
                    $msg = '已关闭休眠，hiberfil.sys 将由系统移除；快速启动同步关闭'
                    Start-Sleep -Seconds 2
                } else {
                    $ok = $false; $itemFailed = 1
                    $msg = '关闭休眠失败（需管理员权限）：' + $hr.text.Trim()
                }
            }
            'dism' {
                Write-DcLog 'DISM 组件存储清理可能需要较长时间，请耐心等待…' 'step'
                $dr = Invoke-DiskNative 'Dism.exe' '/Online /Cleanup-Image /StartComponentCleanup' 1800000
                if ($dr.code -eq 0) {
                    $msg = 'DISM 组件清理完成'
                } else {
                    $ok = $false; $itemFailed = 1
                    $msg = 'DISM 清理返回码 ' + $dr.code
                }
                $tail = ($dr.text -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 6) -join ' / '
                if ($tail) { Write-DcLog $tail }
            }
            default {
                $msg = '未知清理项：' + $id
                $ok = $false
            }
        }

        if (-not $msg) { $msg = '处理完成' }
        Write-DcLog ("  " + $msg + "（删除文件 $itemDeleted，跳过 $itemSkipped，失败 $itemFailed）") $(if ($ok) { 'ok' } else { 'warn' })
        [void]$details.Add([pscustomobject]@{
            id = $id; name = $id; ok = $ok
            deletedFiles = $itemDeleted; skipped = $itemSkipped; failed = $itemFailed; message = $msg
        })
        $totalDeleted += $itemDeleted
        $totalSkipped += $itemSkipped
        $totalFailed += $itemFailed
    }

    # 恢复 wuauserv（兜底：正常分支已恢复，这里防止异常退出）
    if ($stopUpdateService -and $wuStopped) {
        try { Start-Service -Name wuauserv -ErrorAction SilentlyContinue } catch { }
    }

    $after = Get-DcFreeMap
    $freed = [int64]0
    foreach ($k in $after.Keys) {
        if ($before.ContainsKey($k)) {
            $delta = $after[$k] - $before[$k]
            if ($delta -gt 0) { $freed += $delta }
        }
    }

    Write-DiskAudit '磁盘清理' '执行清理' (($ids -join ',')) $true ("释放约 " + $freed + " 字节；删除 $totalDeleted 文件，跳过 $totalSkipped，失败 $totalFailed")

    return [pscustomobject]@{
        freedBytes   = $freed
        deletedFiles = $totalDeleted
        failed       = $totalFailed
        skipped      = $totalSkipped
        cancelled    = $cancelled
        details      = @($details)
    }
}

# ── 后台任务入口（Worker.ps1 switch 调用；本文件不做顶层执行） ──
function Invoke-DiskCleanTask {
    $ids = @()
    if ($null -ne $script:Args -and $null -ne $script:Args.items) {
        foreach ($x in @($script:Args.items)) { $s = [string]$x; if ($s) { $ids += $s } }
    }
    if ($ids.Count -eq 0) { throw '没有选择任何清理项' }

    $runDism = [bool]$script:Args.runDism
    $recycleBin = [bool]$script:Args.recycleBin
    $stopServices = $true
    try { if ($null -ne $script:Args.PSObject.Properties['stopServices']) { $stopServices = [bool]$script:Args.stopServices } } catch { }

    $cancelFlag = Join-Path ([IO.Path]::GetTempPath()) 'opsmaster_diskclean_cancel.flag'
    try { if (Test-Path -LiteralPath $cancelFlag) { Remove-Item -LiteralPath $cancelFlag -Force -ErrorAction SilentlyContinue } } catch { }

    Set-Stage '正在清理所选项目' 5
    Add-Log ("清理项（" + $ids.Count + "）：" + ($ids -join ', '))
    if ($runDism) { Add-Log '已包含 DISM 组件存储清理，该项可能耗时较长' 'warn' }

    $opt = @{
        runDism           = $runDism
        recycleBin        = $recycleBin
        stopUpdateService = $stopServices
        cancelFlag        = $cancelFlag
    }
    $result = Invoke-DiskCleanByIds $ids $opt

    Set-Stage '清理完成' 99
    Add-Log ("实际释放空间：{0:N1} MB；删除 {1} 个文件，跳过 {2}，失败 {3}" -f ($result.freedBytes / 1MB), $result.deletedFiles, $result.skipped, $result.failed) $(if ($result.cancelled) { 'warn' } else { 'ok' })
    Complete-Task $result
}
