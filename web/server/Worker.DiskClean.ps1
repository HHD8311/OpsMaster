# ═══════════════════════════════════════════════════════════
#  磁盘清理 DiskClean · 扫描 / 清理核心（v11.1 重构）
#  目录化清单：清理组（一级）→ 明细叶子（二级，按软件 + 文件类型）
#  本文件只定义函数，不在顶层执行任务；
#  由 Worker.ps1 以 Kind=diskclean 调用 Invoke-DiskCleanTask，
#  Api.DiskClean.ps1 也会 dot-source 本文件以复用扫描函数。
#  兼容 PowerShell 5.1（禁止 PS7 语法）
# ═══════════════════════════════════════════════════════════

# ── 通用小工具 ──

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

# 仅统计目录根下文件（Prefetch）
function Get-DcRootFileStat([string]$path) {
    $size = [int64]0; $files = 0
    if ([string]::IsNullOrWhiteSpace($path) -or -not (Test-Path -LiteralPath $path)) {
        return [pscustomobject]@{ size = [int64]0; files = 0 }
    }
    try {
        $fs = @(Get-ChildItem -LiteralPath $path -File -Force -ErrorAction SilentlyContinue)
        foreach ($f in $fs) { $size += [int64]$f.Length; $files++ }
    } catch { }
    return [pscustomobject]@{ size = $size; files = $files }
}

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

# 解析 powercfg / vssadmin 输出中的容量文本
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

# ── 目录化清单（与 exe DiskCleanCore.cs 同 id / 同顺序）──

function Get-DcGroups {
    return @(
        @{ id='temp-user'; name='用户临时文件'; kind='dir'; level='safe' }
        @{ id='temp-windows'; name='Windows 临时文件'; kind='dir'; level='safe' }
        @{ id='thumbnails'; name='缩略图与图标缓存'; kind='cache'; level='safe' }
        @{ id='dxcache'; name='DirectX 着色器缓存'; kind='cache'; level='safe' }
        @{ id='wer'; name='Windows 错误报告'; kind='wer'; level='safe' }
        @{ id='delivery'; name='传递优化缓存'; kind='update'; level='safe' }
        @{ id='recycle'; name='回收站'; kind='recycle'; level='safe' }
        @{ id='browser-cache'; name='浏览器缓存'; kind='browser'; level='safe' }
        @{ id='inet-cache'; name='Windows 网络缓存（INetCache）'; kind='cache'; level='safe' }
        @{ id='store-apps'; name='商店应用临时数据'; kind='dir'; level='safe' }
        @{ id='wechat'; name='微信缓存（聊天软件）'; kind='wechat'; level='safe' }
        @{ id='qq'; name='QQ / TIM 缓存与日志'; kind='qq'; level='safe' }
        @{ id='wxwork'; name='企业微信缓存'; kind='wechat'; level='safe' }
        @{ id='dingtalk'; name='钉钉缓存与日志'; kind='dingtalk'; level='safe' }
        @{ id='editors'; name='VS Code / Cursor 编辑器缓存'; kind='dev'; level='safe' }
        @{ id='teams'; name='Microsoft Teams 缓存'; kind='cache'; level='safe' }
        @{ id='slack'; name='Slack 缓存'; kind='cache'; level='safe' }
        @{ id='discord'; name='Discord 缓存'; kind='cache'; level='safe' }
        @{ id='dev-npm'; name='npm 包缓存'; kind='dev'; level='safe' }
        @{ id='dev-pip'; name='pip 包缓存'; kind='dev'; level='safe' }
        @{ id='dev-yarn'; name='Yarn 包缓存'; kind='dev'; level='safe' }
        @{ id='dev-nuget'; name='NuGet 包缓存'; kind='dev'; level='warn' }
        @{ id='dev-maven'; name='Maven 本地依赖仓库'; kind='dev'; level='warn' }
        @{ id='dev-gradle'; name='Gradle 缓存'; kind='dev'; level='warn' }
        @{ id='jetbrains'; name='JetBrains IDE 缓存与日志'; kind='dev'; level='safe' }
        @{ id='music-cache'; name='音乐软件缓存'; kind='cache'; level='warn' }
        @{ id='office-filecache'; name='Office 文件缓存'; kind='data'; level='warn' }
        @{ id='update-cache'; name='Windows 更新下载缓存'; kind='update'; level='warn' }
        @{ id='prefetch'; name='预读取文件 Prefetch'; kind='system'; level='warn' }
        @{ id='dumps'; name='内存转储（蓝屏日志）'; kind='dump'; level='warn' }
        @{ id='logs-old'; name='旧系统日志（CBS / DISM / Setup）'; kind='logs'; level='warn' }
        @{ id='windows-old'; name='Windows.old 旧系统'; kind='windowsold'; level='danger' }
        @{ id='upgrade-temp'; name='Windows 升级临时文件'; kind='windowsold'; level='danger' }
        @{ id='shadow'; name='系统还原点 / 卷影副本'; kind='shadow'; level='danger' }
        @{ id='hiberfil'; name='休眠文件 hiberfil.sys'; kind='hiberfil'; level='danger' }
        @{ id='dism'; name='组件存储清理（DISM）'; kind='dism'; level='warn' }
    )
}

# 组说明（长文本，与 exe 一致）
function Get-DcGroupExplain([string]$id) {
    switch ($id) {
        'temp-user' { '当前登录用户的临时文件目录（%TEMP%，通常位于 AppData\Local\Temp）。软件安装、解压、运行时产生的一次性中转文件都在这里。删除不影响已安装软件和个人文档；占用中的文件会自动跳过，可由系统或软件随时重建。' }
        'temp-windows' { 'Windows 系统临时目录（C:\Windows\Temp）。系统级安装、更新与运行产生的临时文件，删除只影响临时数据；普通权限下受保护文件会跳过，管理员身份可清得更彻底。' }
        'thumbnails' { '资源管理器缩略图与图标缓存（thumbcache_*.db、iconcache_*.db、IconCache.db）。删除后浏览文件夹时自动重建，不会删除任何图片或文档；首次打开图片文件夹可能稍慢。' }
        'dxcache' { 'DirectX 着色器缓存（%LOCALAPPDATA%\D3DSCache）。游戏与 3D 应用的着色器缓存，删除后首次运行会重新编译，可能短暂加载变慢，不影响存档与设置。' }
        'wer' { 'Windows 错误报告（WER）队列、归档与用户崩溃转储（CrashDumps）。删除不影响系统运行；若近期正在排查软件崩溃，建议先保留。' }
        'delivery' { '传递优化（Delivery Optimization）下载缓存：Windows 更新与商店下载的安装包分片。清理不影响已安装更新与应用，需要时重新下载；完整统计需要管理员权限。' }
        'recycle' { '所有固定盘回收站（$Recycle.Bin）。清空后无法从回收站还原，请先确认没有误删文件。' }
        'browser-cache' { 'Edge、Chrome、QQ浏览器、360浏览器、Firefox、Brave 等浏览器各配置文件下的网页缓存（Cache/CacheData/Code Cache/GPUCache/cache2 等）。仅清缓存，不触碰收藏夹、密码、Cookie、历史与登录状态；建议关闭浏览器后清理。' }
        'inet-cache' { 'Windows / IE / WinINet 网络临时缓存（INetCache），包括网页与媒体缓存。Cookie 单独存放、不在清理范围，不影响登录状态。' }
        'store-apps' { 'Microsoft Store 应用的 TempState 与 AC\Temp 临时目录（Packages\*）。只清临时状态文件，不影响应用、账号与已保存数据；占用文件会跳过。' }
        'wechat' { '微信（4.0 xwechat_files 与旧版 WeChat Files）账号目录下的 cache、temp、log 等缓存与临时文件。不触碰聊天记录、接收文件、图片视频原文件与表情收藏；缩略图会按需重新加载。' }
        'qq' { 'QQ NT（Documents\Tencent Files）账号目录下的 log、log-cache、wmpf\cache 等日志与小程序运行缓存。不触碰聊天记录、接收文件（File）、照片墙等用户数据。' }
        'wxwork' { '企业微信（WXWork）目录下的 Cache/Temp/Log 缓存与日志，不触碰文档与聊天文件。' }
        'dingtalk' { '钉钉（DingTalk）目录下的 Cache/Temp/Log 缓存、临时文件与运行日志，不触碰聊天记录与接收文件。' }
        'editors' { 'VS Code、Cursor、VSCodium 的 Cache、CachedData、Code Cache、GPUCache 与 logs。删除后首次启动重建缓存，不影响设置、插件与工程文件。' }
        'teams' { '经典版 Microsoft Teams 的 Cache、Code Cache、GPUCache、blob_storage、logs、tmp。部分版本清理后需要重新登录；聊天数据在云端不受影响。' }
        'slack' { 'Slack 的 Cache、Code Cache、GPUCache 与 logs，删除后首次启动重新加载，不影响工作区数据。' }
        'discord' { 'Discord 的 Cache、Code Cache、GPUCache 与 logs，资源重新下载，不影响账号与聊天记录。' }
        'dev-npm' { 'npm 全局下载缓存（%LOCALAPPDATA%\npm-cache）。清理后 npm install 重新下载，不影响已安装的 node_modules 与项目代码。' }
        'dev-pip' { 'Python pip 下载缓存（%LOCALAPPDATA%\pip\Cache）。清理后安装包重新下载，不影响已安装环境。' }
        'dev-yarn' { 'Yarn 包缓存（%LOCALAPPDATA%\Yarn\Cache）。清理后安装依赖重新下载，不影响项目 node_modules。' }
        'dev-nuget' { 'NuGet v3-cache 为 HTTP 下载缓存（可安全清理）；.nuget\packages 为全局依赖包（谨慎：离线构建失效，需要时自动还原）。' }
        'dev-maven' { 'Maven 本地仓库（.m2\repository），构建依赖 jar/pom。清理后下次构建重新下载，不删除项目源码。' }
        'dev-gradle' { 'Gradle 缓存（.gradle\caches），依赖包与构建缓存。清理后首次构建重新下载，不影响项目源码。' }
        'jetbrains' { 'JetBrains IDE 的 caches、tmp、log（%LOCALAPPDATA%\JetBrains）。清理后首次打开项目重建索引，大项目可能耗时；不影响工程与设置。' }
        'music-cache' { '网易云音乐、QQ音乐等的播放缓存（加密在线数据）。清理后需重新联网加载；不扫描下载目录，不影响已保存歌曲。' }
        'office-filecache' { 'Office 上传中心文件缓存（OfficeFileCache），可能含尚未同步的文档临时副本。确认所有文档已同步后再清理，故列为谨慎项。' }
        'update-cache' { 'Windows 更新下载缓存（SoftwareDistribution\Download）。清理时自动停止并重启 wuauserv，不删除已安装更新；需要管理员权限，建议更新重启后执行。' }
        'prefetch' { '预读取目录 C:\Windows\Prefetch，记录程序启动轨迹。清理后短期首次启动软件可能略慢，系统自动重建；需要管理员权限。' }
        'dumps' { '系统崩溃转储 C:\MEMORY.DMP、C:\Windows\Minidump 与用户 CrashDumps。删除不影响系统运行；若要排查蓝屏请先保留；需要管理员权限。' }
        'logs-old' { 'Windows 组件服务旧日志（Logs\CBS、DISM、Setup、WindowsUpdate.log）。仅丢失历史排障日志，正在写入的会跳过；需要管理员权限。' }
        'windows-old' { '系统升级后保留的旧 Windows 副本（常达十几 GB），用于约 10 天内回退。删除后无法卸载更新或回退，不可恢复；需要管理员权限。' }
        'upgrade-temp' { '升级临时目录 $WINDOWS.~BT / $WINDOWS.~WS（系统盘根目录隐藏目录），含安装介质与回退文件。确认系统正常后可清理，删除后不可回退；需要管理员权限。' }
        'shadow' { '系统还原点与卷影副本（vssadmin）。删除后无法系统还原或恢复“以前的版本”，不可恢复；需要管理员权限，操作删除全部卷影副本。' }
        'hiberfil' { '休眠文件 C:\hiberfil.sys（约等于物理内存）。通过 powercfg /hibernate off 关闭休眠由系统移除；关闭后休眠与快速启动不可用，可在电源管理重新开启；需要管理员权限。' }
        'dism' { 'WinSxS 组件存储清理（DISM StartComponentCleanup），扫描不预估大小，耗时数分钟到数十分钟；清理后已安装更新无法卸载，需要管理员权限。' }
    }
    return ''
}

# 叶子目录：用构造函数保持表格紧凑
function New-DcLeaf([string]$id, [string]$group, [string]$name, [string]$sw, [string]$type,
        [string]$level, [bool]$admin, [string]$src, [hashtable]$extra, [string]$note) {
    $h = [ordered]@{
        id = $id; group = $group; name = $name; sw = $sw; type = $type
        level = $level; admin = $admin; src = $src; note = $note
        paths = @(); patterns = @(); names = @(); roots = @(); depth = 0
        special = ''; stopService = $false
    }
    if ($null -ne $extra) {
        foreach ($k in $extra.Keys) { $h[$k] = $extra[$k] }
    }
    return [pscustomobject]$h
}

# ── 叶子清单（与 exe BuildLeaves 同构）──
function Get-DcLeaves {
    $win = $env:SystemRoot
    $la = $env:LOCALAPPDATA
    $ad = $env:APPDATA
    $pd = $env:ProgramData
    $up = $env:USERPROFILE
    $sysDrive = $env:SystemDrive
    $docs = Join-Path $up 'Documents'
    $L = New-Object System.Collections.ArrayList
    function Add-L($leaf) { [void]$script:DcLeavesList.Add($leaf) }

    $script:DcLeavesList = New-Object System.Collections.ArrayList

    # 系统基础
    Add-L (New-DcLeaf 'temp-user' 'temp-user' '用户临时目录 %TEMP% / %TMP%' 'Windows' '临时文件' 'safe' $false 'dirs' @{ paths=@($env:TEMP,$env:TMP) } '软件安装与运行时的一次性中转文件，占用中的会跳过。')
    Add-L (New-DcLeaf 'temp-windows' 'temp-windows' 'Windows 临时目录 C:\Windows\Temp' 'Windows' '临时文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $win 'Temp')) } '系统级临时文件，受保护文件会跳过。')
    Add-L (New-DcLeaf 'thumbnails' 'thumbnails' '缩略图 / 图标缓存数据库' 'Windows' '缓存文件' 'safe' $false 'glob' @{ paths=@((Join-Path $la 'Microsoft\Windows\Explorer')); patterns=@('thumbcache_*.db','iconcache*.db') } 'thumbcache_*.db 与 IconCache.db，系统自动重建。')
    Add-L (New-DcLeaf 'thumbnails-icon' 'thumbnails' '用户目录 IconCache.db' 'Windows' '缓存文件' 'safe' $false 'files' @{ paths=@((Join-Path $la 'IconCache.db')) } '图标缓存主文件。')
    Add-L (New-DcLeaf 'dxcache' 'dxcache' 'DirectX 着色器缓存 D3DSCache' 'Windows / 游戏' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $la 'D3DSCache')) } '游戏着色器缓存，删除后首次启动重新编译。')
    Add-L (New-DcLeaf 'wer-system' 'wer' '系统错误报告（ProgramData\WER）' 'Windows' '报告文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $pd 'Microsoft\Windows\WER')) } '系统级崩溃报告队列与归档。')
    Add-L (New-DcLeaf 'wer-user' 'wer' '用户错误报告（AppData\WER）' 'Windows' '报告文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $la 'Microsoft\Windows\WER')) } '当前用户的崩溃报告。')
    Add-L (New-DcLeaf 'delivery' 'delivery' '传递优化下载缓存' 'Windows Update' '更新安装包' 'safe' $false 'dirs' @{ paths=@((Join-Path $win 'ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache')) } '更新与商店下载分片，完整统计需要管理员权限。')
    Add-L (New-DcLeaf 'recycle' 'recycle' '各固定盘回收站（$Recycle.Bin）' 'Windows' '回收站' 'safe' $false 'special' @{ special='recycle' } '清空所有盘回收站，不可恢复，请先检查。')

    # 浏览器
    $browsers = @(
        @('edge','Edge', (Join-Path $la 'Microsoft\Edge\User Data')),
        @('chrome','Chrome', (Join-Path $la 'Google\Chrome\User Data')),
        @('qq','QQ浏览器', (Join-Path $la 'Tencent\QQBrowser\User Data')),
        @('360','360浏览器', (Join-Path $la '360Chrome\Chrome\User Data')),
        @('360x','360极速浏览器X', (Join-Path $la '360ChromeX\Chrome\User Data')),
        @('brave','Brave', (Join-Path $la 'BraveSoftware\Brave-Browser\User Data'))
    )
    foreach ($b in $browsers) {
        Add-L (New-DcLeaf ("browser-" + $b[0]) 'browser-cache' ($b[1] + ' 缓存（Cache / Code Cache / GPUCache 等）') $b[1] '缓存文件' 'safe' $false 'chromium' @{ paths=@($b[2]) } '仅清理各 Profile 下的 Cache、CacheData、Code Cache、GPUCache；不触碰书签、密码、Cookie。')
    }
    $ff = Join-Path $la 'Mozilla\Firefox\Profiles'
    Add-L (New-DcLeaf 'browser-firefox' 'browser-cache' 'Firefox 缓存（cache2 / startupCache / shader-cache）' 'Firefox' '缓存文件' 'safe' $false 'wild' @{ paths=@((Join-Path $ff '*\cache2'),(Join-Path $ff '*\startupCache'),(Join-Path $ff '*\shader-cache')) } 'Firefox 磁盘缓存与着色器缓存。')

    # INetCache / 商店应用
    Add-L (New-DcLeaf 'inet-cache' 'inet-cache' 'IE / WinINet 网络缓存 INetCache' 'Windows' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $la 'Microsoft\Windows\INetCache')) } '网页与媒体临时缓存，不影响 Cookie 与登录。')
    Add-L (New-DcLeaf 'store-tempstate' 'store-apps' '商店应用 TempState 临时状态' 'Microsoft Store 应用' '临时文件' 'safe' $false 'discover' @{ roots=@((Join-Path $la 'Packages')); names=@('TempState'); depth=2 } '各商店应用的 TempState 目录。')
    Add-L (New-DcLeaf 'store-ac-temp' 'store-apps' '商店应用 AC\Temp 临时目录' 'Microsoft Store 应用' '临时文件' 'safe' $false 'wild' @{ paths=@((Join-Path $la 'Packages\*\AC\Temp')) } '应用访问令牌目录下的临时文件。')

    # 微信 / QQ / 企业微信 / 钉钉
    $wxRoots = @((Join-Path $docs 'xwechat_files'), (Join-Path $docs 'WeChat Files'))
    Add-L (New-DcLeaf 'wechat-cache' 'wechat' '微信 cache 缓存目录' '微信' '缓存文件' 'safe' $false 'discover' @{ roots=$wxRoots; names=@('cache','Cache'); depth=5 } '微信账号 cache 缓存（4.0 与旧版均覆盖）；不含聊天文件。')
    Add-L (New-DcLeaf 'wechat-temp' 'wechat' '微信 temp 临时目录' '微信' '临时文件' 'safe' $false 'discover' @{ roots=$wxRoots; names=@('temp','Temp'); depth=5 } '微信运行临时文件。')
    Add-L (New-DcLeaf 'wechat-log' 'wechat' '微信日志目录' '微信' '日志文件' 'safe' $false 'discover' @{ roots=$wxRoots; names=@('log','logs','Log','Logs'); depth=5 } '微信运行日志，不影响聊天记录。')
    Add-L (New-DcLeaf 'qq-log' 'qq' 'QQ NT 日志（log / log-cache）' 'QQ / TIM' '日志文件' 'safe' $false 'discover' @{ roots=@((Join-Path $docs 'Tencent Files')); names=@('log','logs','log-cache','Log','Logs'); depth=5 } 'QQ NT 运行日志与日志缓存。')
    Add-L (New-DcLeaf 'qq-cache' 'qq' 'QQ 小程序/运行缓存（wmpf\cache 等）' 'QQ / TIM' '缓存文件' 'safe' $false 'discover' @{ roots=@((Join-Path $docs 'Tencent Files')); names=@('cache','Cache'); depth=5 } 'QQ 小程序运行框架缓存；不触碰 File 与 PhotoWall。')
    Add-L (New-DcLeaf 'wxwork-cache' 'wxwork' '企业微信 Cache / Temp / Log' '企业微信' '缓存文件' 'safe' $false 'discover' @{ roots=@((Join-Path $docs 'WXWork')); names=@('Cache','cache','Temp','temp','Log','log'); depth=5 } '企业微信缓存、临时文件与日志。')
    Add-L (New-DcLeaf 'dingtalk-cache' 'dingtalk' '钉钉 Cache / Temp / Log' '钉钉' '缓存文件' 'safe' $false 'discover' @{ roots=@((Join-Path $docs 'DingTalk'),(Join-Path $ad 'DingTalk'),(Join-Path $la 'DingTalk')); names=@('Cache','cache','Temp','temp','Log','log'); depth=5 } '钉钉缓存、临时文件与日志。')

    # 编辑器
    foreach ($ed in @(@('vscode','VS Code','Code'), @('cursor','Cursor','Cursor'), @('vscodium','VSCodium','VSCodium'))) {
        $root = Join-Path $ad $ed[2]
        Add-L (New-DcLeaf ("editor-" + $ed[0] + "-cache") 'editors' ($ed[1] + ' 缓存（Cache/CachedData/Code Cache/GPUCache）') $ed[1] '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $root 'Cache'),(Join-Path $root 'CachedData'),(Join-Path $root 'Code Cache'),(Join-Path $root 'GPUCache')) } '编辑器网页/编译缓存，自动重建。')
        Add-L (New-DcLeaf ("editor-" + $ed[0] + "-log") 'editors' ($ed[1] + ' 日志（logs）') $ed[1] '日志文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $root 'logs')) } '编辑器运行日志。')
    }

    # Teams / Slack / Discord
    $teams = Join-Path $ad 'Microsoft\Teams'
    Add-L (New-DcLeaf 'teams-cache' 'teams' 'Teams 缓存（Cache/Code Cache/GPUCache/blob_storage）' 'Microsoft Teams' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $teams 'Cache'),(Join-Path $teams 'Code Cache'),(Join-Path $teams 'GPUCache'),(Join-Path $teams 'blob_storage')) } '经典版 Teams 网页缓存。')
    Add-L (New-DcLeaf 'teams-log' 'teams' 'Teams 日志与临时目录（logs/tmp）' 'Microsoft Teams' '日志文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $teams 'logs'),(Join-Path $teams 'tmp')) } 'Teams 运行日志与临时文件。')
    $slack = Join-Path $ad 'Slack'
    Add-L (New-DcLeaf 'slack-cache' 'slack' 'Slack 缓存（Cache/Code Cache/GPUCache）' 'Slack' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $slack 'Cache'),(Join-Path $slack 'Code Cache'),(Join-Path $slack 'GPUCache')) } 'Slack 资源缓存。')
    Add-L (New-DcLeaf 'slack-log' 'slack' 'Slack 日志（logs）' 'Slack' '日志文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $slack 'logs')) } 'Slack 运行日志。')
    $discord = Join-Path $ad 'discord'
    Add-L (New-DcLeaf 'discord-cache' 'discord' 'Discord 缓存（Cache/Code Cache/GPUCache）' 'Discord' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $discord 'Cache'),(Join-Path $discord 'Code Cache'),(Join-Path $discord 'GPUCache')) } 'Discord 资源缓存。')
    Add-L (New-DcLeaf 'discord-log' 'discord' 'Discord 日志（logs）' 'Discord' '日志文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $discord 'logs')) } 'Discord 运行日志。')

    # 开发工具
    Add-L (New-DcLeaf 'dev-npm' 'dev-npm' 'npm-cache 下载缓存' 'npm' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $la 'npm-cache')) } 'npm 包下载缓存，可安全清理。')
    Add-L (New-DcLeaf 'dev-pip' 'dev-pip' 'pip Cache 下载缓存' 'Python pip' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $la 'pip\Cache')) } 'pip 安装包缓存。')
    Add-L (New-DcLeaf 'dev-yarn' 'dev-yarn' 'Yarn Cache 包缓存' 'Yarn' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $la 'Yarn\Cache')) } 'Yarn 包缓存。')
    Add-L (New-DcLeaf 'nuget-v3' 'dev-nuget' 'NuGet HTTP 缓存（v3-cache）' 'NuGet' '缓存文件' 'safe' $false 'dirs' @{ paths=@((Join-Path $la 'NuGet\v3-cache')) } 'NuGet HTTP 下载缓存，可安全清理。')
    Add-L (New-DcLeaf 'nuget-packages' 'dev-nuget' '全局依赖包 .nuget\packages' 'NuGet' '数据文件' 'warn' $false 'dirs' @{ paths=@((Join-Path $up '.nuget\packages')) } '全局 NuGet 包；离线构建会失效，需要时自动还原。')
    Add-L (New-DcLeaf 'dev-maven' 'dev-maven' 'Maven 本地仓库 .m2\repository' 'Maven' '数据文件' 'warn' $false 'dirs' @{ paths=@((Join-Path $up '.m2\repository')) } '构建依赖仓库，清理后重新下载。')
    Add-L (New-DcLeaf 'dev-gradle' 'dev-gradle' 'Gradle caches 构建缓存' 'Gradle' '缓存文件' 'warn' $false 'dirs' @{ paths=@((Join-Path $up '.gradle\caches')) } '依赖与构建缓存，清理后首次构建较慢。')
    Add-L (New-DcLeaf 'jetbrains-cache' 'jetbrains' 'IDE caches / tmp 缓存' 'JetBrains IDE' '缓存文件' 'safe' $false 'discover' @{ roots=@((Join-Path $la 'JetBrains')); names=@('caches','tmp'); depth=2 } '各版本 IDE 的 caches/tmp，重建索引需要时间。')
    Add-L (New-DcLeaf 'jetbrains-log' 'jetbrains' 'IDE log 日志' 'JetBrains IDE' '日志文件' 'safe' $false 'discover' @{ roots=@((Join-Path $la 'JetBrains')); names=@('log','logs'); depth=2 } 'IDE 运行日志。')
    Add-L (New-DcLeaf 'music-cache' 'music-cache' '音乐播放缓存（网易云/QQ音乐）' '音乐软件' '缓存文件' 'warn' $false 'discover' @{ roots=@((Join-Path $la 'NetEase\CloudMusic'),(Join-Path $la 'Tencent\QQMusic')); names=@('Cache','cache'); depth=3 } '在线播放缓存，清理后需重新联网加载；不影响下载歌曲。')
    Add-L (New-DcLeaf 'office-filecache' 'office-filecache' 'Office 上传中心文件缓存' 'Microsoft Office' '数据文件' 'warn' $false 'dirs' @{ paths=@((Join-Path $la 'Microsoft\Office\16.0\OfficeFileCache')) } '可能含未同步文档副本，确认同步后再清理。')

    # 系统项
    Add-L (New-DcLeaf 'update-cache' 'update-cache' 'SoftwareDistribution\Download 更新安装包' 'Windows Update' '更新安装包' 'warn' $true 'dirs' @{ paths=@((Join-Path $win 'SoftwareDistribution\Download')); stopService=$true } '清理时自动停止并重启 wuauserv。')
    Add-L (New-DcLeaf 'prefetch' 'prefetch' 'Prefetch 预读取文件' 'Windows' '系统文件' 'warn' $true 'rootfiles' @{ paths=@((Join-Path $win 'Prefetch')) } '仅删除目录根下文件，子目录保留。')
    Add-L (New-DcLeaf 'dumps-mem' 'dumps' '完整内存转储 MEMORY.DMP' 'Windows' '崩溃转储' 'warn' $true 'files' @{ paths=@((Join-Path $sysDrive 'MEMORY.DMP')) } '蓝屏完整内核转储，常达数 GB。')
    Add-L (New-DcLeaf 'dumps-mini' 'dumps' '小型转储 Minidump' 'Windows' '崩溃转储' 'warn' $true 'dirs' @{ paths=@((Join-Path $win 'Minidump')) } '蓝屏小型转储文件。')
    Add-L (New-DcLeaf 'dumps-user' 'dumps' '用户崩溃转储 CrashDumps' '应用程序' '崩溃转储' 'warn' $false 'dirs' @{ paths=@((Join-Path $la 'CrashDumps')) } '应用程序崩溃转储（.dmp）。')
    Add-L (New-DcLeaf 'logs-cbs' 'logs-old' 'CBS 组件服务日志' 'Windows' '日志文件' 'warn' $true 'dirs' @{ paths=@((Join-Path $win 'Logs\CBS')) } '组件更新与修复日志。')
    Add-L (New-DcLeaf 'logs-dism' 'logs-old' 'DISM 日志' 'Windows' '日志文件' 'warn' $true 'dirs' @{ paths=@((Join-Path $win 'Logs\DISM')) } 'DISM 操作日志。')
    Add-L (New-DcLeaf 'logs-setup' 'logs-old' 'Setup 安装日志' 'Windows' '日志文件' 'warn' $true 'dirs' @{ paths=@((Join-Path $win 'Logs\Setup')) } '系统安装/升级日志。')
    Add-L (New-DcLeaf 'logs-windowsupdate' 'logs-old' 'WindowsUpdate.log' 'Windows' '日志文件' 'warn' $true 'files' @{ paths=@((Join-Path $win 'WindowsUpdate.log')) } 'Windows Update 客户端日志。')
    Add-L (New-DcLeaf 'windows-old' 'windows-old' '旧系统目录 Windows.old' 'Windows' '旧系统文件' 'danger' $true 'tree' @{ paths=@((Join-Path $sysDrive 'Windows.old')) } '整目录删除，不可恢复；建议用 cleanmgr。')
    Add-L (New-DcLeaf 'upgrade-bt' 'upgrade-temp' '$WINDOWS.~BT 升级临时目录' 'Windows' '升级临时文件' 'danger' $true 'tree' @{ paths=@((Join-Path $sysDrive '$WINDOWS.~BT')) } '升级安装介质与回退文件。')
    Add-L (New-DcLeaf 'upgrade-ws' 'upgrade-temp' '$WINDOWS.~WS 升级临时目录' 'Windows' '升级临时文件' 'danger' $true 'tree' @{ paths=@((Join-Path $sysDrive '$WINDOWS.~WS')) } '升级工作目录。')
    Add-L (New-DcLeaf 'shadow' 'shadow' '全部卷影副本 / 系统还原点' 'Windows' '系统还原' 'danger' $true 'special' @{ special='shadow' } 'vssadmin delete shadows /all，删除全部还原点。')
    Add-L (New-DcLeaf 'hiberfil' 'hiberfil' '休眠文件（powercfg /hibernate off）' 'Windows' '休眠文件' 'danger' $true 'special' @{ special='hiberfil' } '关闭休眠由系统移除 hiberfil.sys。')
    Add-L (New-DcLeaf 'dism' 'dism' 'DISM 组件存储清理' 'Windows' '系统组件' 'warn' $true 'special' @{ special='dism' } 'StartComponentCleanup，耗时较长。')

    return @($script:DcLeavesList)
}

# 全部合法 id（组 + 叶子），供接口白名单
function Get-DcCatalogIds {
    $ids = New-Object System.Collections.ArrayList
    foreach ($g in (Get-DcGroups)) { [void]$ids.Add($g.id) }
    foreach ($lf in (Get-DcLeaves)) { [void]$ids.Add($lf.id) }
    return @($ids)
}

# ── 目标解析 ──

function Find-DcDirs([string]$root, [string[]]$names, [int]$maxDepth) {
    $found = New-Object System.Collections.ArrayList
    if (-not (Test-Path -LiteralPath $root)) { return @() }
    $stack = New-Object System.Collections.Stack
    $stack.Push(@{ path = $root; depth = 0 })
    while ($stack.Count -gt 0) {
        $cur = $stack.Pop()
        $dir = [string]$cur.path; $depth = [int]$cur.depth
        if ($depth -gt $maxDepth) { continue }
        $subs = @()
        try { $subs = @(Get-ChildItem -LiteralPath $dir -Directory -Force -ErrorAction SilentlyContinue) } catch { }
        foreach ($d in $subs) {
            try {
                if (($d.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
            } catch { continue }
            $match = $false
            foreach ($n in $names) { if ($d.Name -ieq $n) { $match = $true; break } }
            if ($match) { [void]$found.Add($d.FullName) }
            elseif ($depth + 1 -lt $maxDepth) { $stack.Push(@{ path = $d.FullName; depth = ($depth + 1) }) }
        }
    }
    return @($found)
}

function Get-DcChromiumTargets([string]$root) {
    $targets = New-Object System.Collections.ArrayList
    if (-not (Test-Path -LiteralPath $root)) { return @() }
    $profs = @()
    try { $profs = @(Get-ChildItem -LiteralPath $root -Directory -Force -ErrorAction SilentlyContinue) } catch { }
    foreach ($p in $profs) {
        if ($p.Name -ne 'Default' -and $p.Name -notlike 'Profile *') { continue }
        foreach ($cn in @('Cache','CacheData','Code Cache','GPUCache')) {
            $cp = Join-Path $p.FullName $cn
            if (Test-Path -LiteralPath $cp) { [void]$targets.Add($cp) }
        }
    }
    return @($targets)
}

# 返回 target 数组：@{ path; mode }，mode=dirs/rootfiles/files/tree/special
function Get-DcLeafTargets($leaf) {
    $targets = New-Object System.Collections.ArrayList
    switch ($leaf.src) {
        'dirs' {
            foreach ($p in @($leaf.paths)) {
                if ($p -and (Test-Path -LiteralPath $p)) { [void]$targets.Add(@{ path = $p; mode = 'dirs' }) }
            }
        }
        'wild' {
            foreach ($p in @($leaf.paths)) {
                $dir = Split-Path -Path $p -Parent
                $filter = Split-Path -Path $p -Leaf
                if ($dir -and (Test-Path -LiteralPath $dir)) {
                    try {
                        foreach ($h in @(Get-ChildItem -LiteralPath $dir -Directory -Filter $filter -Force -ErrorAction SilentlyContinue)) {
                            [void]$targets.Add(@{ path = $h.FullName; mode = 'dirs' })
                        }
                    } catch { }
                } elseif (Test-Path -LiteralPath $p) {
                    [void]$targets.Add(@{ path = $p; mode = 'dirs' })
                }
            }
        }
        'rootfiles' {
            foreach ($p in @($leaf.paths)) {
                if ($p -and (Test-Path -LiteralPath $p)) { [void]$targets.Add(@{ path = $p; mode = 'rootfiles' }) }
            }
        }
        'glob' {
            $dir = @($leaf.paths | Select-Object -First 1)[0]
            if ($dir -and (Test-Path -LiteralPath $dir)) {
                foreach ($pat in @($leaf.patterns)) {
                    try {
                        foreach ($f in @(Get-ChildItem -LiteralPath $dir -File -Filter $pat -Force -ErrorAction SilentlyContinue)) {
                            [void]$targets.Add(@{ path = $f.FullName; mode = 'files' })
                        }
                    } catch { }
                }
            }
        }
        'files' {
            foreach ($p in @($leaf.paths)) {
                if ($p -and (Test-Path -LiteralPath $p -PathType Leaf)) { [void]$targets.Add(@{ path = $p; mode = 'files' }) }
            }
        }
        'tree' {
            foreach ($p in @($leaf.paths)) {
                if ($p -and (Test-Path -LiteralPath $p)) { [void]$targets.Add(@{ path = $p; mode = 'tree' }) }
            }
        }
        'discover' {
            foreach ($root in @($leaf.roots)) {
                foreach ($d in (Find-DcDirs $root @($leaf.names) ([int]$leaf.depth))) {
                    [void]$targets.Add(@{ path = $d; mode = 'dirs' })
                }
            }
        }
        'chromium' {
            foreach ($root in @($leaf.paths)) {
                foreach ($d in (Get-DcChromiumTargets $root)) {
                    [void]$targets.Add(@{ path = $d; mode = 'dirs' })
                }
            }
        }
        'special' {
            [void]$targets.Add(@{ path = ''; mode = 'special' })
        }
    }
    # 同一路径去重（TEMP/TMP 可能相同，避免重复统计与删除）
    $seenPath = @{}
    $uniq = New-Object System.Collections.ArrayList
    foreach ($t in $targets) {
        $key = ([string]$t.path).TrimEnd('\').ToLowerInvariant()
        if ($seenPath.ContainsKey($key)) { continue }
        $seenPath[$key] = $true
        [void]$uniq.Add($t)
    }
    return @($uniq)
}

# ── 扫描入口：组（聚合叶子）──

function Invoke-DiskCleanScan {
    $admin = Test-DcAdmin
    $groups = Get-DcGroups
    $leaves = Get-DcLeaves
    $leafByGroup = @{}
    foreach ($lf in $leaves) {
        if (-not $leafByGroup.ContainsKey($lf.group)) { $leafByGroup[$lf.group] = New-Object System.Collections.ArrayList }
        [void]$leafByGroup[$lf.group].Add($lf)
    }

    $win = $env:SystemRoot
    $sysDrive = $env:SystemDrive
    $la = $env:LOCALAPPDATA
    $pd = $env:ProgramData

    # 卷影副本数量（仅管理员）
    $shadowCount = 0
    $shadowUsed = [int64]0
    if ($admin) {
        try {
            $sr = Invoke-DiskNative 'vssadmin.exe' 'list shadows' 30000
            if ($sr.code -eq 0) {
                $shadowCount = ([regex]::Matches($sr.text, '(?:Shadow Copy ID|卷影副本\s*ID)\s*[:：]')).Count
            }
            $ss = Invoke-DiskNative 'vssadmin.exe' 'list shadowstorage' 30000
            if ($ss.code -eq 0) {
                $mm = [regex]::Match($ss.text, '(?:Used Shadow Copy Storage space|已用卷影(?:副本|复制)存储空间|已使用卷影(?:副本|复制)存储空间)\s*[:：]\s*([0-9]+(?:\.[0-9]+)?\s*[KMGTP]?B)', 'IgnoreCase')
                if ($mm.Success) { $shadowUsed = Parse-DcSizeText $mm.Groups[1].Value }
            }
        } catch { }
    }

    $list = New-Object System.Collections.ArrayList

    foreach ($g in $groups) {
        $children = New-Object System.Collections.ArrayList
        $gSize = [int64]0; $gFiles = 0; $gLevel = $g.level; $gAdmin = $false
        $paths = New-Object System.Collections.Generic.List[string]

        foreach ($lf in @($leafByGroup[$g.id])) {
            $targets = Get-DcLeafTargets $lf
            $cSize = [int64]0; $cFiles = 0; $available = $true; $pathParts = @()

            if ($lf.src -eq 'special') {
                switch ($lf.special) {
                    'shadow' {
                        $cFiles = $shadowCount
                        $cSize = $shadowUsed
                        $pathParts = @('vssadmin list shadows（系统还原点 / 卷影副本，跨盘统计）')
                        $available = ($admin -and $shadowCount -gt 0)
                    }
                    'hiberfil' {
                        $h = Join-Path $sysDrive 'hiberfil.sys'
                        $st = Get-DcFileStat $h
                        $cSize = $st.size; $cFiles = $st.files
                        $pathParts = @($h)
                        $available = ($cFiles -gt 0)
                    }
                    'recycle' {
                        $rb = Get-DcRecycleRoots
                        $st = Get-DcMultiStat $rb
                        $cSize = $st.size; $cFiles = $st.files
                        $pathParts = @('所有固定盘的 \$Recycle.Bin')
                    }
                    'dism' {
                        $pathParts = @('Dism.exe /Online /Cleanup-Image /StartComponentCleanup')
                    }
                }
            } else {
                foreach ($t in $targets) {
                    if ($t.mode -eq 'files') {
                        $st = Get-DcFileStat $t.path
                    } elseif ($t.mode -eq 'rootfiles') {
                        $st = Get-DcRootFileStat $t.path
                    } else {
                        $st = Get-DcDirStat $t.path
                    }
                    $cSize += $st.size
                    $cFiles += $st.files
                    if ($pathParts.Count -lt 6 -and $t.path) { $pathParts += $t.path }
                }
                if ($targets.Count -eq 0) { $available = $false }
            }

            $child = [pscustomobject]@{
                id        = $lf.id
                name      = $lf.name
                software  = $lf.sw
                ftype     = $lf.type
                path      = ($pathParts -join '；')
                note      = $lf.note
                size      = $cSize
                files     = $cFiles
                level     = $lf.level
                needAdmin = [bool]$lf.admin
                available = $available
            }
            [void]$children.Add($child)
            $gSize += $cSize; $gFiles += $cFiles
            if ($lf.level -eq 'danger') { $gLevel = 'danger' }
            elseif ($lf.level -eq 'warn' -and $gLevel -ne 'danger') { $gLevel = 'warn' }
            if ($lf.admin) { $gAdmin = $true }
            foreach ($pp in $pathParts) {
                if ($paths.Count -ge 3) { break }
                if ($pp -and -not $paths.Contains($pp)) { [void]$paths.Add($pp) }
            }
        }

        $item = [pscustomobject]@{
            id        = $g.id
            name      = $g.name
            path      = ($paths -join '；')
            size      = $gSize
            files     = $gFiles
            level     = $gLevel
            explain   = (Get-DcGroupExplain $g.id)
            needAdmin = $gAdmin
            kind      = $g.kind
            available = $true
            children  = @($children)
        }
        [void]$list.Add($item)
    }

    return @($list)
}

# ── 删除实现 ──

# 删除目录内容但保留根目录
function Remove-DcDirContents([string]$path) {
    $deleted = 0; $skipped = 0; $failed = 0
    if ([string]::IsNullOrWhiteSpace($path) -or -not (Test-Path -LiteralPath $path)) {
        return [pscustomobject]@{ deleted = 0; skipped = 0; failed = 0 }
    }
    $files = @()
    try { $files = @(Get-ChildItem -LiteralPath $path -Recurse -File -Force -ErrorAction SilentlyContinue -Attributes !ReparsePoint) } catch { }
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
    try {
        $dirs = @(Get-ChildItem -LiteralPath $path -Directory -Recurse -Force -ErrorAction SilentlyContinue -Attributes !ReparsePoint |
            Sort-Object -Property FullName -Descending)
        foreach ($d in $dirs) {
            try { Remove-Item -LiteralPath $d.FullName -Force -Recurse -ErrorAction Stop } catch { }
        }
    } catch { }
    return [pscustomobject]@{ deleted = $deleted; skipped = $skipped; failed = $failed }
}

# 仅删除目录根下文件（Prefetch）
function Remove-DcRootFiles([string]$path) {
    $deleted = 0; $skipped = 0; $failed = 0
    if (-not (Test-Path -LiteralPath $path)) { return [pscustomobject]@{ deleted = 0; skipped = 0; failed = 0 } }
    try {
        $files = @(Get-ChildItem -LiteralPath $path -File -Force -ErrorAction SilentlyContinue)
        foreach ($f in $files) {
            try { Remove-Item -LiteralPath $f.FullName -Force -ErrorAction Stop; $deleted++ }
            catch { $skipped++ }
        }
    } catch { }
    return [pscustomobject]@{ deleted = $deleted; skipped = $skipped; failed = $failed }
}

# 整棵目录删除（Windows.old / 升级临时目录）：优先 Remove-TreeFast，否则 robocopy 镜像兜底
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

# 清空回收站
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

# 组 id → 叶子 id 展开
function Get-DcLeafIdsFor([string[]]$ids) {
    $leaves = Get-DcLeaves
    $byGroup = @{}
    foreach ($lf in $leaves) {
        if (-not $byGroup.ContainsKey($lf.group)) { $byGroup[$lf.group] = New-Object System.Collections.ArrayList }
        [void]$byGroup[$lf.group].Add($lf.id)
    }
    $leafIds = New-Object System.Collections.ArrayList
    $seen = @{}
    foreach ($raw in $ids) {
        $s = [string]$raw
        if (-not $s) { continue }
        if ($byGroup.ContainsKey($s)) {
            foreach ($kid in $byGroup[$s]) {
                if (-not $seen.ContainsKey($kid)) { $seen[$kid] = $true; [void]$leafIds.Add($kid) }
            }
        } else {
            $hit = $false
            foreach ($lf in $leaves) { if ($lf.id -eq $s) { $hit = $true; break } }
            if ($hit -and -not $seen.ContainsKey($s)) { $seen[$s] = $true; [void]$leafIds.Add($s) }
        }
    }
    return @($leafIds)
}

# ── 按 id 执行清理（组 / 叶子均可）──
function Invoke-DiskCleanByIds([string[]]$ids, [hashtable]$opt) {
    if ($null -eq $ids) { $ids = @() }
    $runDism = [bool](Get-DcOptValue $opt 'runDism' $false)
    $recycleBin = [bool](Get-DcOptValue $opt 'recycleBin' $false)
    $stopUpdateService = [bool](Get-DcOptValue $opt 'stopUpdateService' $true)
    $cancelFlag = [string](Get-DcOptValue $opt 'cancelFlag' '')

    if ($recycleBin -and ($ids -notcontains 'recycle')) { $ids = @($ids) + @('recycle') }
    if ($runDism -and ($ids -notcontains 'dism')) { $ids = @($ids) + @('dism') }

    # 展开为叶子 id
    $ids = Get-DcLeafIdsFor $ids

    $leaves = Get-DcLeaves
    $leafMap = @{}
    foreach ($lf in $leaves) { $leafMap[$lf.id] = $lf }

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
        $lf = $leafMap[$id]
        if ($null -eq $lf) {
            Write-DcLog "未知清理项，已跳过：$id" 'warn'
            continue
        }
        if ($lf.special -eq 'dism') { $runDism = $true; continue }

        Write-DcLog ("▶ " + $lf.sw + " · " + $lf.name) 'step'
        $itemDeleted = 0; $itemSkipped = 0; $itemFailed = 0; $msg = ''; $ok = $true

        # 特殊动作
        if ($lf.src -eq 'special') {
            switch ($lf.special) {
                'recycle' {
                    $rb = Clear-DcRecycleBin
                    $itemDeleted += $rb.deleted; $itemSkipped += $rb.skipped; $itemFailed += $rb.failed
                    $msg = $rb.message
                    if ($rb.failed -gt 0) { $ok = $false }
                }
                'shadow' {
                    $sr = Invoke-DiskNative 'vssadmin.exe' 'delete shadows /all /quiet' 300000
                    if ($sr.code -eq 0) { $msg = '全部卷影副本/还原点已删除' }
                    else {
                        $ok = $false; $itemFailed = 1
                        $tail = ($sr.text.Trim() -split "`r?`n" | Select-Object -Last 2 | Out-String).Trim()
                        $msg = '删除卷影副本失败（需管理员权限）：' + $tail
                    }
                }
                'hiberfil' {
                    $hr = Invoke-DiskNative 'powercfg.exe' '/hibernate off' 60000
                    if ($hr.code -eq 0) {
                        $msg = '已关闭休眠，hiberfil.sys 将由系统移除；快速启动同步关闭'
                        Start-Sleep -Seconds 2
                    } else {
                        $ok = $false; $itemFailed = 1
                        $msg = '关闭休眠失败（需管理员权限）：' + $hr.text.Trim()
                    }
                }
            }
        } else {
            # 更新缓存：停启 wuauserv
            $svcStoppedHere = $false
            if ($lf.stopService -and $stopUpdateService) {
                Write-DcLog '停止 Windows Update 服务（wuauserv）…'
                try {
                    Stop-Service -Name wuauserv -Force -ErrorAction Stop
                    $wuStopped = $true; $svcStoppedHere = $true
                } catch {
                    Write-DcLog ('停止 wuauserv 失败，继续尝试删除：' + $_.Exception.Message) 'warn'
                }
            }
            try {
                $targets = Get-DcLeafTargets $lf
                foreach ($t in $targets) {
                    if (-not [string]::IsNullOrWhiteSpace($cancelFlag) -and (Test-Path -LiteralPath $cancelFlag)) {
                        $cancelled = $true; break
                    }
                    switch ($t.mode) {
                        'dirs' {
                            $r = Remove-DcDirContents $t.path
                            $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                        }
                        'rootfiles' {
                            $r = Remove-DcRootFiles $t.path
                            $itemDeleted += $r.deleted; $itemSkipped += $r.skipped; $itemFailed += $r.failed
                        }
                        'files' {
                            try {
                                Remove-Item -LiteralPath $t.path -Force -ErrorAction Stop
                                $itemDeleted++
                            } catch { $itemSkipped++ }
                        }
                        'tree' {
                            Remove-DcTree $t.path
                            if (Test-Path -LiteralPath $t.path) { $itemFailed++; $ok = $false }
                            else { $itemDeleted++ }
                        }
                    }
                }
                if (-not $msg) { $msg = $lf.name + ' 处理完成' }
            } finally {
                if ($svcStoppedHere) {
                    try { Start-Service -Name wuauserv -ErrorAction SilentlyContinue } catch { }
                }
            }
        }

        if (-not $msg) { $msg = '处理完成' }
        Write-DcLog ("  " + $msg + "（删除文件 $itemDeleted，跳过 $itemSkipped，失败 $itemFailed）") $(if ($ok) { 'ok' } else { 'warn' })
        [void]$details.Add([pscustomobject]@{
            id = $id; name = $lf.name; software = $lf.sw; ok = $ok
            deletedFiles = $itemDeleted; skipped = $itemSkipped; failed = $itemFailed; message = $msg
        })
        $totalDeleted += $itemDeleted
        $totalSkipped += $itemSkipped
        $totalFailed += $itemFailed
    }

    # DISM 独立动作
    if ($runDism -and -not $cancelled) {
        Write-DcLog 'DISM 组件存储清理可能需要较长时间，请耐心等待…' 'step'
        $dr = Invoke-DiskNative 'Dism.exe' '/Online /Cleanup-Image /StartComponentCleanup' 1800000
        if ($dr.code -eq 0) {
            Write-DcLog 'DISM 组件清理完成' 'ok'
        } else {
            $totalFailed++
            Write-DcLog ('DISM 清理返回码 ' + $dr.code) 'warn'
        }
        $tail = ($dr.text -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 6) -join ' / '
        if ($tail) { Write-DcLog $tail }
        [void]$details.Add([pscustomobject]@{
            id = 'dism'; name = 'DISM 组件存储清理'; software = 'Windows'; ok = ($dr.code -eq 0)
            deletedFiles = 0; skipped = 0; failed = $(if ($dr.code -eq 0) { 0 } else { 1 }); message = 'DISM StartComponentCleanup'
        })
    }

    # 兜底恢复 wuauserv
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

# ── 后台任务入口 ──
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
