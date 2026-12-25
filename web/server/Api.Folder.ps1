# ═══════════════════════════════════════════════════════════
#  目录管家 FolderSteward · 接口
#  用户目录 / 磁盘空间 / 迁移与回滚 / 大文件与缓存 / 应用数据 / 其他用户与 Profile
# ═══════════════════════════════════════════════════════════

$script:FolderSizeCacheFile = Join-Path $script:DataDir 'folder_sizes.json'
$script:FolderRecordFile = Join-Path $script:DataDir 'folder_records.tsv'
$script:USFKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders'

# 已知目录：注册表值名 / 中文名 / 默认相对路径 / 是否默认勾选
$script:FolderDefs = @(
    [pscustomobject]@{ id = 'Desktop'; name = '桌面'; rel = 'Desktop'; pick = $true },
    [pscustomobject]@{ id = 'Personal'; name = '文档'; rel = 'Documents'; pick = $true },
    [pscustomobject]@{ id = '{374DE290-123F-4565-9164-39C4925E467B}'; name = '下载'; rel = 'Downloads'; pick = $true },
    [pscustomobject]@{ id = 'My Pictures'; name = '图片'; rel = 'Pictures'; pick = $false },
    [pscustomobject]@{ id = 'My Music'; name = '音乐'; rel = 'Music'; pick = $false },
    [pscustomobject]@{ id = 'My Video'; name = '视频'; rel = 'Videos'; pick = $false },
    [pscustomobject]@{ id = 'Favorites'; name = '收藏夹'; rel = 'Favorites'; pick = $false },
    [pscustomobject]@{ id = '{4C5C32FF-BB9D-43b0-B5B4-2D72E54EAAA4}'; name = '保存的游戏'; rel = 'Saved Games'; pick = $false },
    [pscustomobject]@{ id = 'AppData'; name = 'AppData (Roaming)'; rel = 'AppData\Roaming'; pick = $false },
    [pscustomobject]@{ id = 'Local AppData'; name = 'AppData (Local)'; rel = 'AppData\Local'; pick = $false }
)

function Get-ShellFolderRaw([string]$id) {
    try { return [string](Get-ItemProperty -Path $script:USFKey -Name $id -ErrorAction Stop).$id } catch { return '' }
}

# ── 应用数据内置清单：名称 / 位置（D 文档 L 本机 R 漫游 W LocalLow P ProgramData）/ 相对路径 / 说明 ──
$script:AppCatalog = @(
    @{ n = '微信文件（4.x）'; f = 'D'; p = 'xwechat_files'; d = '聊天与传输文件（迁移后请用 Junction 兼容层）' },
    @{ n = '微信文件（3.x）'; f = 'D'; p = 'WeChat Files'; d = '聊天与传输文件（迁移后请用 Junction 兼容层）' },
    @{ n = 'QQ 文件'; f = 'D'; p = 'Tencent Files'; d = '聊天与传输文件（迁移后请用 Junction 兼容层）' },
    @{ n = '企业微信文件'; f = 'D'; p = 'WXWork'; d = '聊天与传输文件' },
    @{ n = '钉钉文件'; f = 'D'; p = 'DingTalk'; d = '聊天与传输文件' },
    @{ n = '飞书文件'; f = 'D'; p = 'Feishu'; d = '聊天与传输文件' },
    @{ n = 'WPS 云文档'; f = 'D'; p = 'WPS Cloud Files'; d = '云端文档本地缓存' },
    @{ n = '微信配置'; f = 'R'; p = 'Tencent\WeChat'; d = '程序配置与登录状态' },
    @{ n = 'QQ 配置'; f = 'R'; p = 'Tencent\QQ'; d = '程序配置与登录状态' },
    @{ n = 'TIM 配置'; f = 'R'; p = 'Tencent\TIM'; d = '程序配置与登录状态' },
    @{ n = '企业微信配置'; f = 'R'; p = 'Tencent\WXWork'; d = '程序配置与登录状态' },
    @{ n = '腾讯会议'; f = 'R'; p = 'Tencent\WeMeet'; d = '程序配置与缓存' },
    @{ n = 'QQ 音乐'; f = 'R'; p = 'Tencent\QQMusic'; d = '程序配置与缓存' },
    @{ n = 'QQ 浏览器'; f = 'R'; p = 'Tencent\QQBrowser'; d = '浏览器配置' },
    @{ n = 'WeGame'; f = 'R'; p = 'Tencent\WeGame'; d = '游戏平台配置' },
    @{ n = '钉钉配置'; f = 'R'; p = 'DingTalk'; d = '程序配置与登录状态' },
    @{ n = '飞书配置'; f = 'R'; p = 'Feishu'; d = '程序配置与登录状态' },
    @{ n = '豆包'; f = 'R'; p = 'Doubao'; d = '程序配置与登录状态' },
    @{ n = '千牛（阿里旺旺）'; f = 'R'; p = 'AliWorkbench'; d = '程序配置与聊天记录' },
    @{ n = 'WPS Office 配置'; f = 'R'; p = 'kingsoft'; d = '程序配置与模板' },
    @{ n = '网易云音乐'; f = 'R'; p = 'NetEase\CloudMusic'; d = '程序配置与缓存' },
    @{ n = '迅雷'; f = 'R'; p = 'Thunder Network'; d = '下载任务与配置' },
    @{ n = '百度网盘'; f = 'R'; p = 'baidu\BaiduYunGuanjia'; d = '程序配置与缓存' },
    @{ n = '阿里云盘'; f = 'R'; p = 'aDrive'; d = '程序配置与缓存' },
    @{ n = '坚果云'; f = 'R'; p = 'Nutstore'; d = '同步配置与缓存' },
    @{ n = '向日葵'; f = 'R'; p = 'Oray'; d = '远程控制配置' },
    @{ n = 'ToDesk'; f = 'R'; p = 'ToDesk'; d = '远程控制配置' },
    @{ n = 'AnyDesk'; f = 'R'; p = 'AnyDesk'; d = '远程控制配置' },
    @{ n = 'TeamViewer'; f = 'R'; p = 'TeamViewer'; d = '远程控制配置' },
    @{ n = '剪映'; f = 'R'; p = 'JianyingPro'; d = '草稿与缓存' },
    @{ n = 'Adobe 系列'; f = 'R'; p = 'Adobe'; d = 'Creative Cloud 与插件配置' },
    @{ n = 'Autodesk 系列'; f = 'R'; p = 'Autodesk'; d = 'CAD 系列配置' },
    @{ n = 'Office 配置'; f = 'R'; p = 'Microsoft\Office'; d = 'Office 模板与最近使用记录' },
    @{ n = 'Firefox 配置'; f = 'R'; p = 'Mozilla\Firefox\Profiles'; d = '浏览器配置' },
    @{ n = 'VS Code 配置'; f = 'R'; p = 'Code'; d = '编辑器配置与插件' },
    @{ n = 'JetBrains 配置'; f = 'R'; p = 'JetBrains'; d = 'IDE 配置' },
    @{ n = 'Notion'; f = 'R'; p = 'Notion'; d = '笔记缓存' },
    @{ n = 'Obsidian'; f = 'R'; p = 'obsidian'; d = '笔记库缓存' },
    @{ n = '印象笔记'; f = 'R'; p = 'Evernote'; d = '笔记缓存' },
    @{ n = '有道云笔记'; f = 'R'; p = 'YNote'; d = '笔记缓存' },
    @{ n = 'Steam'; f = 'R'; p = 'Steam'; d = '游戏平台配置' },
    @{ n = 'Slack'; f = 'R'; p = 'Slack'; d = '聊天缓存' },
    @{ n = 'Discord'; f = 'R'; p = 'discord'; d = '聊天缓存' },
    @{ n = '微信开发者工具'; f = 'R'; p = '微信开发者工具'; d = '小程序缓存' },
    @{ n = 'WhatsApp'; f = 'R'; p = 'WhatsApp'; d = '聊天缓存' },
    @{ n = '微信本机数据'; f = 'L'; p = 'Tencent\WeChat'; d = '程序数据（建议关闭程序后处理）' },
    @{ n = 'QQ 本机数据'; f = 'L'; p = 'Tencent\QQ'; d = '程序数据（建议关闭程序后处理）' },
    @{ n = '企业微信本机数据'; f = 'L'; p = 'Tencent\WXWork'; d = '程序数据（建议关闭程序后处理）' },
    @{ n = '腾讯会议本机数据'; f = 'L'; p = 'Tencent\WeMeet'; d = '程序数据与缓存' },
    @{ n = '腾讯电脑管家'; f = 'L'; p = 'Tencent\QQPCMgr'; d = '程序数据与日志' },
    @{ n = 'QQ 音乐本机数据'; f = 'L'; p = 'Tencent\QQMusic'; d = '缓存与下载' },
    @{ n = '钉钉本机数据'; f = 'L'; p = 'DingTalk'; d = '程序数据与缓存' },
    @{ n = '飞书本机数据'; f = 'L'; p = 'Feishu'; d = '程序数据与缓存' },
    @{ n = '豆包本机数据'; f = 'L'; p = 'Doubao'; d = '程序数据与缓存' },
    @{ n = '千牛（阿里旺旺）本机数据'; f = 'L'; p = 'AliWorkbench'; d = '程序数据与聊天文件' },
    @{ n = 'WPS Office 本机数据'; f = 'L'; p = 'Kingsoft'; d = '程序数据与缓存' },
    @{ n = 'Chrome 用户数据'; f = 'L'; p = 'Google\Chrome\User Data'; d = '浏览器配置与缓存' },
    @{ n = 'Edge 用户数据'; f = 'L'; p = 'Microsoft\Edge\User Data'; d = '浏览器配置与缓存' },
    @{ n = '360 安全浏览器'; f = 'L'; p = '360Chrome'; d = '浏览器配置与缓存' },
    @{ n = '搜狗浏览器'; f = 'L'; p = 'SogouExplorer'; d = '浏览器配置与缓存' },
    @{ n = '搜狗输入法'; f = 'L'; p = 'SogouInput'; d = '词库与配置' },
    @{ n = '百度输入法'; f = 'L'; p = 'Baidu\BaiduPinyin'; d = '词库与配置' },
    @{ n = '网易云音乐本机数据'; f = 'L'; p = 'NetEase\CloudMusic'; d = '缓存与下载' },
    @{ n = '酷狗音乐'; f = 'L'; p = 'KuGou'; d = '缓存与下载' },
    @{ n = '迅雷本机数据'; f = 'L'; p = 'Thunder Network'; d = '缓存与下载' },
    @{ n = '百度网盘本机数据'; f = 'L'; p = 'baidu\BaiduNetdisk'; d = '缓存与下载' },
    @{ n = '阿里云盘本机数据'; f = 'L'; p = 'aDrive'; d = '缓存与下载' },
    @{ n = '夸克网盘'; f = 'L'; p = 'Quark'; d = '缓存与下载' },
    @{ n = '剪映本机数据'; f = 'L'; p = 'JianyingPro'; d = '草稿缓存与素材' },
    @{ n = 'CapCut'; f = 'L'; p = 'CapCut'; d = '草稿缓存与素材' },
    @{ n = '爱奇艺'; f = 'L'; p = 'iQIYI'; d = '缓存与下载' },
    @{ n = '优酷'; f = 'L'; p = 'Youku'; d = '缓存与下载' },
    @{ n = '哔哩哔哩'; f = 'L'; p = 'bilibili'; d = '缓存与下载' },
    @{ n = 'Steam 本机数据'; f = 'L'; p = 'Steam'; d = '客户端缓存与创意工坊' },
    @{ n = 'Epic 客户端'; f = 'L'; p = 'EpicGamesLauncher'; d = '客户端缓存' },
    @{ n = '向日葵本机数据'; f = 'L'; p = 'Oray\SunLogin'; d = '远程控制日志与缓存' },
    @{ n = 'ToDesk 本机数据'; f = 'L'; p = 'ToDesk'; d = '远程控制日志与缓存' },
    @{ n = 'AnyDesk 本机数据'; f = 'L'; p = 'AnyDesk'; d = '远程控制日志与缓存' },
    @{ n = 'Adobe 本机数据'; f = 'L'; p = 'Adobe'; d = '缓存与预览文件' },
    @{ n = 'Autodesk 本机数据'; f = 'L'; p = 'Autodesk'; d = '缓存与材质库' },
    @{ n = '微信开发者工具本机数据'; f = 'L'; p = '微信开发者工具'; d = '小程序缓存' },
    @{ n = 'PowerToys'; f = 'L'; p = 'Microsoft\PowerToys'; d = '工具配置' },
    @{ n = 'Windows 终端'; f = 'L'; p = 'Microsoft\Windows Terminal'; d = '终端配置与日志' },
    @{ n = '向日葵服务端'; f = 'P'; p = 'Oray'; d = '服务端配置与日志' },
    @{ n = 'ToDesk 服务端'; f = 'P'; p = 'ToDesk'; d = '服务端配置与日志' },
    @{ n = 'AnyDesk 服务端'; f = 'P'; p = 'AnyDesk'; d = '服务端配置与日志' },
    @{ n = 'TeamViewer 服务端'; f = 'P'; p = 'TeamViewer'; d = '服务端配置与日志' },
    @{ n = '火绒安全'; f = 'P'; p = 'Huorong'; d = '日志与隔离区' },
    @{ n = 'NVIDIA 缓存'; f = 'P'; p = 'NVIDIA Corporation'; d = '着色器缓存与日志' }
)

# 全盘扫描时跳过的系统目录（小写比较）
$script:AppDeepSkip = @(
    'temp', 'packages', 'publishers', 'connecteddevicesplatform', 'comms', 'virtualstore', 'd3dscache',
    'crashdumps', 'application data', 'history', 'iconcache', 'placeholder tile logofolder',
    'microsoft\windows', 'microsoft\windowsapps', 'microsoft\cryptneturlcache', 'microsoft\inetcache',
    'microsoft\device metadata'
)

function Get-AppRoot([string]$flag) {
    switch ($flag) {
        'D' { return [Environment]::GetFolderPath('MyDocuments') }
        'L' { return $env:LOCALAPPDATA }
        'R' { return $env:APPDATA }
        'W' { return (Join-Path $env:USERPROFILE 'AppData\LocalLow') }
        'P' { return $env:ProgramData }
        default { return $env:USERPROFILE }
    }
}

function Get-AppRootLabel([string]$flag) {
    switch ($flag) {
        'D' { return 'Documents' }
        'L' { return 'AppData\Local' }
        'R' { return 'AppData\Roaming' }
        'W' { return 'AppData\LocalLow' }
        'P' { return 'ProgramData' }
        default { return '用户目录' }
    }
}

function Test-ParentOfKnown([string]$path, $known) {
    $pre = $path.TrimEnd('\') + '\'
    foreach ($k in $known.Keys) {
        if ($k.StartsWith($pre, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

# 候选目录位于某个已识别目录内部（如 Local\Adobe 已识别，则 Adobe\Acrobat 不再重复列）
function Test-UnderKnown([string]$path, $known) {
    $p = $path.TrimEnd('\')
    foreach ($k in $known.Keys) {
        $pre = $k.TrimEnd('\') + '\'
        if ($p.Length -gt $pre.Length -and $p.StartsWith($pre, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Test-DirHasEntry([string]$path) {
    try { return (@([IO.Directory]::GetFileSystemEntries($path)).Count -gt 0) } catch { return $false }
}

# 扫描 AppData(Local/Roaming/LocalLow)、ProgramData 下的应用数据目录
function Get-AppDeepItems($known) {
    $items = @()
    foreach ($flag in @('L', 'R', 'W', 'P')) {
        $root = Get-AppRoot $flag
        if ([string]::IsNullOrWhiteSpace($root)) { continue }
        if (-not (Test-Path -LiteralPath $root -PathType Container)) { continue }
        $label = Get-AppRootLabel $flag
        foreach ($d1 in @(Get-ChildItem -LiteralPath $root -Directory -Force -ErrorAction SilentlyContinue)) {
            $n1 = $d1.Name
            if ($script:AppDeepSkip -contains $n1.ToLower()) { continue }
            if (-not $known.ContainsKey($d1.FullName)) {
                if (Test-DirHasEntry $d1.FullName) {
                    $known[$d1.FullName] = 1
                    $items += [pscustomobject]@{ name = $n1; path = $d1.FullName; note = ('全盘扫描 · ' + $label) }
                }
            }
            if (@('L', 'R') -notcontains $flag) { continue }
            foreach ($d2 in @(Get-ChildItem -LiteralPath $d1.FullName -Directory -Force -ErrorAction SilentlyContinue)) {
                $rel = ($n1 + '\' + $d2.Name).ToLower()
                if ($script:AppDeepSkip -contains $rel) { continue }
                if ($known.ContainsKey($d2.FullName)) { continue }
                if (Test-ParentOfKnown $d2.FullName $known) { continue }
                if (Test-UnderKnown $d2.FullName $known) { continue }
                if (-not (Test-DirHasEntry $d2.FullName)) { continue }
                $known[$d2.FullName] = 1
                $items += [pscustomobject]@{ name = ($n1 + '\' + $d2.Name); path = $d2.FullName; note = ('全盘扫描 · ' + $label + '\' + $n1) }
            }
        }
    }
    return $items
}

# 删除前的安全校验：不允许删盘符根、用户目录根本身、系统目录
function Test-SafeDeletePath([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return $false }
    $full = ''
    try { $full = [IO.Path]::GetFullPath($path).TrimEnd('\') } catch { return $false }
    if ($full.Length -lt 4) { return $false }
    if ($full -match '^[a-zA-Z]:$') { return $false }
    $banned = @(
        $env:USERPROFILE, $env:LOCALAPPDATA, $env:APPDATA, (Join-Path $env:USERPROFILE 'AppData\LocalLow'),
        $env:ProgramData, $env:windir, $env:SystemRoot, $env:ProgramFiles, ${env:ProgramFiles(x86)},
        (Join-Path ([IO.Path]::GetPathRoot($env:USERPROFILE)) 'Users'),
        [Environment]::GetFolderPath('MyDocuments')
    )
    foreach ($b in $banned) {
        if ([string]::IsNullOrWhiteSpace($b)) { continue }
        if ($full -ieq $b.TrimEnd('\')) { return $false }
    }
    return $true
}

function Resolve-FolderPath([string]$raw, [string]$rel) {
    if ([string]::IsNullOrWhiteSpace($raw)) { $raw = Join-Path $env:USERPROFILE $rel }
    try { $raw = [Environment]::ExpandEnvironmentVariables($raw) } catch { }
    if ($raw -notmatch '^[a-zA-Z]:' -and -not $raw.StartsWith('\\')) { $raw = Join-Path $env:USERPROFILE $raw }
    return $raw.TrimEnd('\')
}

function Get-FolderSizeCache {
    $h = @{}
    if (Test-Path -LiteralPath $script:FolderSizeCacheFile) {
        try {
            $o = [IO.File]::ReadAllText($script:FolderSizeCacheFile, $script:Utf8) | ConvertFrom-Json
            foreach ($p in $o.PSObject.Properties) { $h[$p.Name] = $p.Value }
        } catch { }
    }
    return $h
}

function Get-LinkTarget([string]$path) {
    try {
        $it = Get-Item -LiteralPath $path -Force -ErrorAction Stop
        if (($it.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) { return '' }
        $t = @($it.Target)
        if ($t.Count -gt 0 -and $t[0]) { return [string]$t[0] }
        return '（链接）'
    } catch { return '' }
}

function Get-FolderRecords {
    $items = @()
    if (-not (Test-Path -LiteralPath $script:FolderRecordFile)) { return $items }
    $lines = @([IO.File]::ReadAllLines($script:FolderRecordFile, $script:Utf8))
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        $p = $lines[$i] -split "`t"
        if ($p.Count -lt 9) { continue }
        $items += [pscustomobject]@{
            time = $p[0]; id = $p[1]; name = $p[2]; from = $p[3]; to = $p[4]
            raw = $p[5]; mode = $p[6]; junction = ($p[7] -eq '1'); status = $p[8]
        }
    }
    return $items
}

function Add-FolderRecord($r) {
    try {
        $line = $r.time + "`t" + $r.id + "`t" + $r.name + "`t" + $r.from + "`t" + $r.to + "`t" + $r.raw + "`t" +
                $r.mode + "`t" + $(if ($r.junction) { '1' } else { '0' }) + "`t" + $r.status
        [IO.File]::AppendAllText($script:FolderRecordFile, $line + "`r`n", $script:Utf8)
    } catch { }
}

# ── 用户目录列表 ─────────────────────────────────────
Register-Route 'GET' '/api/folder/known' {
    param($ctx)
    $cache = Get-FolderSizeCache
    $items = @()
    foreach ($d in $script:FolderDefs) {
        $raw = Get-ShellFolderRaw $d.id
        $path = Resolve-FolderPath $raw $d.rel
        $exists = Test-Path -LiteralPath $path -PathType Container
        $target = ''
        if ($exists) { $target = Get-LinkTarget $path }
        $key = 'k:' + $d.id
        $size = -1; $files = -1; $at = ''
        if ($cache.ContainsKey($key)) {
            $c = $cache[$key]
            $size = [int64]$c.size; $files = [int]$c.files; $at = [string]$c.at
        }
        $items += [pscustomobject]@{
            key = $key; id = $d.id; name = $d.name; path = $path; raw = $raw
            exists = $exists; link = [bool]$target; target = $target
            defaultPick = $d.pick; size = $size; files = $files; sizeAt = $at
            kind = '用户目录'; note = ''
        }
    }
    return OkJson ([pscustomobject]@{
        items = @($items); user = $env:USERNAME; profile = $env:USERPROFILE; admin = (Test-Admin)
    })
}

Register-Route 'GET' '/api/folder/drives' {
    param($ctx)
    $items = @()
    foreach ($d in [IO.DriveInfo]::GetDrives()) {
        try {
            if (-not $d.IsReady) { continue }
            if (@('Fixed', 'Removable', 'Network') -notcontains $d.DriveType.ToString()) { continue }
            $items += [pscustomobject]@{
                name = $d.Name; format = $d.DriveFormat; total = $d.TotalSize
                free = $d.AvailableFreeSpace; used = ($d.TotalSize - $d.AvailableFreeSpace)
            }
        } catch { }
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}

# ── 缓存 / 应用数据清单（大小来自缓存文件） ─────────
function Add-CachedSize($items, $cache, $prefix) {
    $out = @()
    foreach ($it in $items) {
        $k = "$prefix" + $it.path
        $it | Add-Member -NotePropertyName key -NotePropertyValue $k -Force
        $size = -1; $files = -1
        if ($cache.ContainsKey($k)) { $size = [int64]$cache[$k].size; $files = [int]$cache[$k].files }
        $it | Add-Member -NotePropertyName size -NotePropertyValue $size -Force
        $it | Add-Member -NotePropertyName files -NotePropertyValue $files -Force
        $out += $it
    }
    return $out
}

Register-Route 'GET' '/api/folder/caches' {
    param($ctx)
    $la = $env:LOCALAPPDATA; $ra = $env:APPDATA; $win = $env:windir
    $defs = @(
        @{ name = '用户临时目录'; path = $env:TEMP },
        @{ name = '本地临时目录'; path = (Join-Path $la 'Temp') },
        @{ name = 'Chrome 缓存'; path = (Join-Path $la 'Google\Chrome\User Data\Default\Cache') },
        @{ name = 'Chrome 代码缓存'; path = (Join-Path $la 'Google\Chrome\User Data\Default\Code Cache') },
        @{ name = 'Edge 缓存'; path = (Join-Path $la 'Microsoft\Edge\User Data\Default\Cache') },
        @{ name = 'Edge 代码缓存'; path = (Join-Path $la 'Microsoft\Edge\User Data\Default\Code Cache') },
        @{ name = 'Firefox 缓存'; path = (Join-Path $la 'Mozilla\Firefox\Profiles') },
        @{ name = '缩略图缓存'; path = (Join-Path $la 'Microsoft\Windows\Explorer') },
        @{ name = '微信配置缓存'; path = (Join-Path $ra 'Tencent\WeChat') },
        @{ name = 'Windows 更新缓存'; path = (Join-Path $win 'SoftwareDistribution\Download') },
        @{ name = '系统临时目录'; path = (Join-Path $win 'Temp') }
    )
    $cache = Get-FolderSizeCache
    $items = @()
    foreach ($d in $defs) {
        if ([string]::IsNullOrWhiteSpace($d.path)) { continue }
        if (-not (Test-Path -LiteralPath $d.path -PathType Container)) { continue }
        $items += [pscustomobject]@{ name = $d.name; path = $d.path; kind = '缓存' }
    }
    return OkJson ([pscustomobject]@{ items = @(Add-CachedSize $items $cache 'c:') })
}

Register-Route 'GET' '/api/folder/apps' {
    param($ctx)
    $deep = ([string](Q $ctx 'deep' '0')) -eq '1'
    $known = @{}
    $items = @()
    foreach ($c in $script:AppCatalog) {
        $root = Get-AppRoot $c.f
        if ([string]::IsNullOrWhiteSpace($root)) { continue }
        $path = (Join-Path $root $c.p).TrimEnd('\')
        if (-not (Test-Path -LiteralPath $path -PathType Container)) { continue }
        if ($known.ContainsKey($path)) { continue }
        $known[$path] = 1
        $items += [pscustomobject]@{ name = $c.n; path = $path; kind = '应用数据'; note = $c.d; scanned = $false }
    }
    # 微信自定义保存路径（注册表 FileSavePath）
    try {
        $fs = [string](Get-ItemProperty -Path 'HKCU:\Software\Tencent\WeChat' -Name 'FileSavePath' -ErrorAction SilentlyContinue).FileSavePath
        if (-not [string]::IsNullOrWhiteSpace($fs) -and $fs.Length -gt 2) {
            $p = ([Environment]::ExpandEnvironmentVariables($fs)).TrimEnd('\')
            if ((Test-Path -LiteralPath $p -PathType Container) -and -not $known.ContainsKey($p)) {
                $known[$p] = 1
                $items += [pscustomobject]@{ name = '微信（自定义保存路径）'; path = $p; kind = '应用数据';
                    note = '来自 HKCU\Software\Tencent\WeChat\FileSavePath'; scanned = $false }
            }
        }
    } catch { }
    if ($deep) {
        foreach ($it in (Get-AppDeepItems $known)) {
            $items += [pscustomobject]@{ name = $it.name; path = $it.path; kind = '应用数据'; note = $it.note; scanned = $true }
        }
    }
    $cache = Get-FolderSizeCache
    $out = @()
    foreach ($it in $items) {
        $target = Get-LinkTarget $it.path
        $out += [pscustomobject]@{
            name = $it.name; path = $it.path; kind = '应用数据'; note = $it.note; scanned = $it.scanned
            link = [bool]$target; target = $target
        }
    }
    return OkJson ([pscustomobject]@{ items = @(Add-CachedSize $out $cache 'a:'); deep = $deep })
}

# ── 应用数据：删除（回收站 / 永久） ───────────────────
Register-Route 'POST' '/api/folder/apps/delete' {
    param($ctx)
    $items = @(B $ctx 'items' @())
    $mode = [string](B $ctx 'mode' 'permanent')
    if ($items.Count -eq 0) { throw '请先勾选要删除的应用数据目录' }
    if (@('recycle', 'permanent') -notcontains $mode) { throw '删除方式不合法' }
    $clean = @()
    foreach ($it in $items) {
        $p = ([string]$it.path).TrimEnd('\')
        if (-not (Test-Path -LiteralPath $p -PathType Container)) { continue }
        if (-not (Test-SafeDeletePath $p)) { throw ("出于安全考虑，不允许删除该位置：" + $p) }
        $clean += [pscustomobject]@{ path = $p; name = [string]$it.name }
    }
    if ($clean.Count -eq 0) { throw '目录已不存在，无需删除' }
    Write-Audit '目录管家' '删除应用数据' ($clean.Count.ToString() + ' 项') $true ('方式=' + $mode)
    $task = Start-BackgroundTask 'folderappdelete' ('删除应用数据（' + $clean.Count + ' 项）') ([pscustomobject]@{
        items = @($clean); mode = $mode
    })
    return OkJson $task
}

# ── 用户配置目录：删除 ───────────────────────────────
Register-Route 'POST' '/api/folder/profile/delete' {
    param($ctx)
    $sid = [string](B $ctx 'sid' '')
    $profile = ([string](B $ctx 'profile' '')).TrimEnd('\')
    $mode = [string](B $ctx 'mode' 'permanent')
    $removeReg = [bool](B $ctx 'removeReg' $false)
    if ($sid -notmatch '^S-1-5-') { throw 'SID 不合法' }
    if (@('recycle', 'permanent') -notcontains $mode) { throw '删除方式不合法' }
    if (-not (Test-Admin)) { throw '需要管理员权限才能删除用户配置目录' }
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    if ($sid -eq $me) { throw '不能删除当前正在登录用户的配置目录，请用另一个管理员账户登录后操作' }
    if (-not (Test-Path -LiteralPath $profile -PathType Container)) { throw "配置目录不存在：$profile" }
    if (-not (Test-SafeDeletePath $profile)) { throw '出于安全考虑，不允许删除该位置' }
    try {
        $fs = [IO.File]::Open((Join-Path $profile 'NTUSER.DAT'), 'Open', 'Read', 'None')
        $fs.Close()
    } catch { throw '该用户仍处于登录状态（NTUSER.DAT 被占用），请先注销该用户' }
    Write-Audit '目录管家' '删除用户配置目录' ($profile) $true ('方式=' + $mode + $(if ($removeReg) { '，清理注册表残留' } else { '' }))
    $task = Start-BackgroundTask 'folderprofiledel' ('删除用户配置目录：' + $profile) ([pscustomobject]@{
        sid = $sid; profile = $profile; mode = $mode; removeReg = $removeReg
    })
    return OkJson $task
}

# ── 大小统计（后台任务） ─────────────────────────────
Register-Route 'POST' '/api/folder/size' {
    param($ctx)
    $targets = @(B $ctx 'targets' @())
    if ($targets.Count -eq 0) { throw '没有要统计的目录' }
    $task = Start-BackgroundTask 'foldersize' ("统计目录大小（" + $targets.Count + " 项）") ([pscustomobject]@{ targets = @($targets) })
    return OkJson $task
}

# ── 迁移 / 回滚 ──────────────────────────────────────
Register-Route 'POST' '/api/folder/checkdest' {
    param($ctx)
    $target = [string](B $ctx 'target' '')
    $name = [string](B $ctx 'name' '')
    if ([string]::IsNullOrWhiteSpace($target) -or [string]::IsNullOrWhiteSpace($name)) { throw '参数不全' }
    $dst = Join-Path $target $name
    $exists = Test-Path -LiteralPath $dst -PathType Container
    $count = 0
    if ($exists) { try { $count = @(Get-ChildItem -LiteralPath $dst -Force -ErrorAction Stop).Count } catch { } }
    return OkJson ([pscustomobject]@{ exists = $exists; dest = $dst; count = $count })
}

Register-Route 'POST' '/api/folder/migrate' {
    param($ctx)
    $id = [string](B $ctx 'id' '')
    $pathIn = [string](B $ctx 'path' '')
    $nameIn = [string](B $ctx 'name' '')
    $target = [string](B $ctx 'target' '')
    $mode = [string](B $ctx 'mode' 'registry')
    $verify = [bool](B $ctx 'verify' $true)
    $restart = [bool](B $ctx 'restart' $true)
    $merge = [bool](B $ctx 'merge' $false)
    if ([string]::IsNullOrWhiteSpace($target)) { throw '请选择目标位置' }
    if (@('registry', 'junction', 'both') -notcontains $mode) { throw '迁移方式不合法' }

    $raw = ''
    $fname = $nameIn
    if (-not [string]::IsNullOrWhiteSpace($id)) {
        $def = $script:FolderDefs | Where-Object { $_.id -eq $id } | Select-Object -First 1
        if ($null -eq $def) { throw '要迁移的目录不存在' }
        $raw = Get-ShellFolderRaw $def.id
        $from = Resolve-FolderPath $raw $def.rel
        $fname = $def.name
    } elseif (-not [string]::IsNullOrWhiteSpace($pathIn)) {
        $from = $pathIn.TrimEnd('\')
        $id = ''
        if ([string]::IsNullOrWhiteSpace($fname)) { $fname = Split-Path -Path $from -Leaf }
    } else {
        throw '缺少要迁移的目录'
    }

    if (-not (Test-Path -LiteralPath $from -PathType Container)) { throw "源目录不存在：$from" }
    $linkTarget = Get-LinkTarget $from
    if ($linkTarget) { throw "该目录已经是 Junction（→ $linkTarget），无需迁移" }
    if (-not (Test-Path -LiteralPath $target -PathType Container)) {
        New-Item -ItemType Directory -Force -Path $target | Out-Null
    }
    $targetFull = (Resolve-Path -LiteralPath $target).Path.TrimEnd('\')
    if ($from.TrimEnd('\') -ieq $targetFull) { throw '目标位置不能与源目录相同' }
    if ($targetFull.StartsWith($from + '\')) { throw '目标位置不能是源目录的子目录' }
    if ($from.StartsWith($targetFull + '\')) { throw '目标位置不能是源目录的上级目录' }

    $free = 0
    try { $free = (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($targetFull))).AvailableFreeSpace } catch { }

    Write-Audit '目录管家' '迁移用户目录' ($fname + ' → ' + $targetFull) $true ('方式=' + $mode + '，目标可用 ' + (Format-OpsSize $free))
    $payload = [pscustomobject]@{
        id = $id; name = $fname; from = $from; raw = $raw; target = $targetFull
        mode = $mode; verify = $verify; restart = $restart; merge = $merge
    }
    $task = Start-BackgroundTask 'foldermigrate' ("迁移用户目录：" + $fname) $payload
    return OkJson $task
}

Register-Route 'GET' '/api/folder/records' {
    param($ctx)
    return OkJson ([pscustomobject]@{ items = @(Get-FolderRecords) })
}

Register-Route 'POST' '/api/folder/rollback' {
    param($ctx)
    $time = [string](B $ctx 'time' '')
    $from = [string](B $ctx 'from' '')
    $to = [string](B $ctx 'to' '')
    $rec = Get-FolderRecords | Where-Object { $_.time -eq $time -and $_.from -eq $from } | Select-Object -First 1
    if ($null -eq $rec) { throw '迁移记录不存在' }
    if ($rec.status -eq '已回滚') { throw '该记录已经回滚过了' }
    if (-not (Test-Path -LiteralPath $rec.to -PathType Container)) { throw "新位置已不存在：$($rec.to)" }
    Write-Audit '目录管家' '回滚用户目录' ($rec.name + ' ← ' + $rec.to) $true '已加入后台任务'
    $task = Start-BackgroundTask 'folderrollback' ("回滚用户目录：" + $rec.name) $rec
    return OkJson $task
}

# ── 大文件扫描（后台任务） ───────────────────────────
Register-Route 'POST' '/api/folder/scan' {
    param($ctx)
    $path = [string](B $ctx 'path' $env:USERPROFILE)
    $minMB = [int](B $ctx 'minMB' 100)
    if (-not (Test-Path -LiteralPath $path -PathType Container)) { throw "扫描位置不存在：$path" }
    if ($minMB -lt 1) { $minMB = 1 }
    $task = Start-BackgroundTask 'folderscan' ("扫描大文件（≥ " + $minMB + " MB）") ([pscustomobject]@{ path = $path; minMB = $minMB })
    return OkJson $task
}

# ── 大文件：移入回收站 ───────────────────────────────
Register-Route 'POST' '/api/folder/recycle' {
    param($ctx)
    $path = [string](B $ctx 'path' '')
    if ([string]::IsNullOrWhiteSpace($path)) { throw '缺少文件路径' }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "文件不存在：$path" }
    $size = 0
    try { $size = (Get-Item -LiteralPath $path -Force).Length } catch { }
    try {
        Add-Type -AssemblyName Microsoft.VisualBasic
        [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($path, 'OnlyErrorDialogs', 'SendToRecycleBin')
    } catch {
        Write-Audit '目录管家' '删除大文件' $path $false $_.Exception.Message
        throw ("移入回收站失败：" + $_.Exception.Message)
    }
    Write-Audit '目录管家' '删除大文件' $path $true (Format-OpsSize $size)
    return OkJson ([pscustomobject]@{ path = $path; size = $size })
}

# ── 清理缓存 ─────────────────────────────────────────
Register-Route 'POST' '/api/folder/clean' {
    param($ctx)
    $paths = @(B $ctx 'paths' @())
    if ($paths.Count -eq 0) { throw '请先勾选要清理的缓存目录' }
    $freed = 0
    $details = @()
    foreach ($p in $paths) {
        $p = [string]$p
        if ([string]::IsNullOrWhiteSpace($p) -or -not (Test-Path -LiteralPath $p -PathType Container)) { continue }
        $before = 0
        try { $before = (Get-ChildItem -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue | Measure-Object -Property Length -Sum).Sum } catch { }
        Get-ChildItem -LiteralPath $p -Force -ErrorAction SilentlyContinue | ForEach-Object {
            try { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction Stop } catch { }
        }
        $after = 0
        try { $after = (Get-ChildItem -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue | Measure-Object -Property Length -Sum).Sum } catch { }
        $delta = [int64]($before - $after)
        if ($delta -lt 0) { $delta = 0 }
        $freed += $delta
        $details += ($p + '：' + (Format-OpsSize $delta))
        Write-Audit '目录管家' '清理缓存' $p $true ('释放 ' + (Format-OpsSize $delta))
    }
    return OkJson ([pscustomobject]@{ freed = $freed; freedText = (Format-OpsSize $freed); details = @($details) })
}

# ── 其他用户 / Profile ───────────────────────────────
Register-Route 'GET' '/api/folder/users' {
    param($ctx)
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $items = @()
    $root = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList'
    if (Test-Path $root) {
        foreach ($k in (Get-ChildItem $root -ErrorAction SilentlyContinue)) {
            $sid = $k.PSChildName
            if ($sid.Length -lt 20) { continue }
            $p = [string](Get-ItemProperty -Path $k.PSPath -Name ProfileImagePath -ErrorAction SilentlyContinue).ProfileImagePath
            if ([string]::IsNullOrWhiteSpace($p)) { continue }
            $p = [Environment]::ExpandEnvironmentVariables($p)
            $acct = $sid
            try { $acct = (New-Object Security.Principal.SecurityIdentifier($sid)).Translate([Security.Principal.NTAccount]).Value } catch { }
            $orphan = ($acct -eq $sid)
            $inUse = $true
            try {
                $dat = Join-Path $p 'NTUSER.DAT'
                if (Test-Path -LiteralPath $dat) {
                    $fs = [IO.File]::Open($dat, 'Open', 'Read', 'None')
                    $fs.Close(); $inUse = $false
                }
            } catch { $inUse = $true }
            $items += [pscustomobject]@{
                sid = $sid; account = $acct; profile = $p
                current = ($sid -eq $me); inUse = $inUse; orphan = $orphan
                exists = (Test-Path -LiteralPath $p -PathType Container)
            }
        }
    }
    return OkJson ([pscustomobject]@{ items = @($items); admin = (Test-Admin) })
}

Register-Route 'POST' '/api/folder/users/folders' {
    param($ctx)
    $profile = [string](B $ctx 'profile' '')
    if (-not (Test-Path -LiteralPath $profile -PathType Container)) { throw '配置目录不存在' }
    if (-not (Test-Admin)) { throw '需要管理员权限才能读取其他用户的注册表配置' }
    $tmp = '_OpsMasterWebTmp'
    $dat = Join-Path $profile 'NTUSER.DAT'
    if (-not (Test-Path -LiteralPath $dat)) { throw '找不到 NTUSER.DAT' }
    $r = Invoke-Native 'reg.exe' ("load HKU\$tmp `"$dat`"") 20000
    if ($r.code -ne 0) { throw ('读取失败：该用户可能已登录（配置单元被占用）' + (ConvertTo-PlainText $r.out)) }
    $items = @()
    try {
        $base = "Registry::HKEY_USERS\$tmp\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"
        foreach ($d in $script:FolderDefs) {
            $raw = ''
            try { $raw = [string](Get-ItemProperty -LiteralPath $base -Name $d.id -ErrorAction Stop).$d.id } catch { }
            if ([string]::IsNullOrWhiteSpace($raw)) { continue }
            $p = $raw.Replace('%USERPROFILE%', $profile)
            try { $p = [Environment]::ExpandEnvironmentVariables($p) } catch { }
            $p = $p.TrimEnd('\')
            $target = Get-LinkTarget $p
            $items += [pscustomobject]@{
                id = $d.id; name = $d.name; path = $p; raw = $raw
                exists = (Test-Path -LiteralPath $p -PathType Container)
                link = [bool]$target; target = $target; size = -1; files = -1
            }
        }
    } finally {
        Invoke-Native 'reg.exe' ("unload HKU\$tmp") 15000 | Out-Null
    }
    return OkJson ([pscustomobject]@{ items = @($items); profile = $profile })
}

Register-Route 'POST' '/api/folder/profile/migrate' {
    param($ctx)
    $sid = [string](B $ctx 'sid' '')
    $profile = [string](B $ctx 'profile' '')
    $target = [string](B $ctx 'target' '')
    if ($sid -notmatch '^S-1-5-') { throw 'SID 不合法' }
    if ([string]::IsNullOrWhiteSpace($target)) { throw '请选择目标位置' }
    if (-not (Test-Admin)) { throw '需要管理员权限' }
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    if ($sid -eq $me) { throw '不能迁移当前正在登录用户的整份配置，请用另一个管理员账户登录后操作' }
    try {
        $fs = [IO.File]::Open((Join-Path $profile 'NTUSER.DAT'), 'Open', 'Read', 'None')
        $fs.Close()
    } catch { throw '该用户仍处于登录状态（NTUSER.DAT 被占用），请先注销该用户' }
    if (-not (Test-Path -LiteralPath $target -PathType Container)) { New-Item -ItemType Directory -Force -Path $target | Out-Null }
    Write-Audit '目录管家' '迁移整份用户配置' ($sid + ' → ' + $target) $true '已加入后台任务'
    $task = Start-BackgroundTask 'folderprofile' ("迁移整份用户配置：" + $sid) ([pscustomobject]@{
        sid = $sid; profile = $profile; target = $target
    })
    return OkJson $task
}
