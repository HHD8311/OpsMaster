# ═══════════════════════════════════════════════════════════
#  运行库医生 RuntimeMedic · 接口（v8.1 新增，v8.2 增加修复方案 / 一键修复）
#  运行库体检 / 一键修复 / 缺失依赖诊断
# ═══════════════════════════════════════════════════════════

# ── 运行库体检 ─────────────────────────────────────────
function Get-RtFileVer([string]$p) {
    try {
        if (-not (Test-Path -LiteralPath $p)) { return '' }
        $v = (Get-Item -LiteralPath $p).VersionInfo
        if ($v -and $v.FileVersion) { return [string]$v.FileVersion }
        return '已存在'
    } catch { return '已存在' }
}

function Get-RtReg([string]$key, [string]$name) {
    try {
        $v = Get-ItemProperty -LiteralPath ("Registry::HKEY_LOCAL_MACHINE\" + $key) -Name $name -ErrorAction Stop
        return [string]$v.$name
    } catch { return $null }
}

function New-RtItem([string]$name, [string]$ver, [int]$level, [string]$status, [string]$note) {
    return [pscustomobject]@{ name = $name; version = $ver; level = $level; status = $status; note = $note }
}

function Get-RtVcRedist {
    $res = @{ }
    foreach ($root in @('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall')) {
        try {
            $base = "Registry::HKEY_LOCAL_MACHINE\$root"
            if (-not (Test-Path -LiteralPath $base)) { continue }
            foreach ($sub in (Get-ChildItem -LiteralPath $base -ErrorAction SilentlyContinue)) {
                try {
                    $p = Get-ItemProperty -LiteralPath $sub.PSPath -ErrorAction Stop
                    $dn = [string]$p.DisplayName
                    if ($dn -notmatch 'Visual C\+\+') { continue }
                    if ($dn -notmatch 'Redistributable') { continue }
                    $year = ''
                    if ($dn -match '2015|2017|2019|2022') { $year = '2015-2022' }
                    elseif ($dn -match '2013') { $year = '2013' }
                    elseif ($dn -match '2012') { $year = '2012' }
                    elseif ($dn -match '2010') { $year = '2010' }
                    elseif ($dn -match '2008') { $year = '2008' }
                    elseif ($dn -match '2005') { $year = '2005' }
                    if (-not $year) { continue }
                    $is64 = $dn -match 'x64'
                    $is86 = $dn -match 'x86'
                    $key = $year
                    if (-not $res.ContainsKey($key)) { $res[$key] = @{ x64 = ''; x86 = '' } }
                    if ($is64 -and -not $res[$key].x64) { $res[$key].x64 = [string]$p.DisplayVersion }
                    if ($is86 -and -not $res[$key].x86) { $res[$key].x86 = [string]$p.DisplayVersion }
                    if (-not $is64 -and -not $is86 -and -not $res[$key].x64) { $res[$key].x64 = [string]$p.DisplayVersion }
                } catch { }
            }
        } catch { }
    }
    $v14x64 = Get-RtReg 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64' 'Version'
    $v14x86 = Get-RtReg 'SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\x86' 'Version'
    if ($v14x64 -and -not $res.ContainsKey('2015-2022')) { $res['2015-2022'] = @{ x64 = $v14x64; x86 = '' } }
    if ($v14x64 -and $res.ContainsKey('2015-2022') -and -not $res['2015-2022'].x64) { $res['2015-2022'].x64 = $v14x64 }
    if ($v14x86 -and $res.ContainsKey('2015-2022') -and -not $res['2015-2022'].x86) { $res['2015-2022'].x86 = $v14x86 }
    return $res
}

function Get-RuntimeItems {
    $items = New-Object System.Collections.ArrayList
    $win = $env:SystemRoot
    $sys32 = Join-Path $win 'System32'
    $wow = Join-Path $win 'SysWOW64'
    $x64 = [Environment]::Is64BitOperatingSystem

    [void]$items.Add((New-RtItem 'Windows 系统' ([Environment]::OSVersion.VersionString + $(if ($x64) { '（64 位）' } else { '（32 位）' })) 0 '正常' '运行库版本与系统位数相关'))

    # .NET Framework
    $rel = Get-RtReg 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full' 'Release'
    $n = 0
    if ($rel) { [void][int]::TryParse($rel, [ref]$n) }
    if ($n -ge 533320) { [void]$items.Add((New-RtItem '.NET Framework 4.8.1' ('Release ' + $n) 0 '正常' '已安装')) }
    elseif ($n -ge 528040) { [void]$items.Add((New-RtItem '.NET Framework 4.8' ('Release ' + $n) 0 '正常' '已安装')) }
    elseif ($n -ge 461808) { [void]$items.Add((New-RtItem '.NET Framework 4.7.2+' ('Release ' + $n) 0 '正常' '已安装')) }
    elseif ($n -ge 394802) { [void]$items.Add((New-RtItem '.NET Framework 4.6.2+' ('Release ' + $n) 0 '正常' '较旧，建议升到 4.8')) }
    elseif ($n -gt 0) { [void]$items.Add((New-RtItem '.NET Framework 4.x' ('Release ' + $n) 1 '注意' '版本偏低，部分程序要求 4.8')) }
    else { [void]$items.Add((New-RtItem '.NET Framework 4.x' '未检测到' 2 '缺失' '可用 DISM 修复或安装 4.8')) }

    $v35 = Get-RtReg 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v3.5' 'Install'
    if ($v35 -eq '1') { [void]$items.Add((New-RtItem '.NET Framework 3.5' '已启用' 0 '正常' '老版软件 / 部分打印驱动需要')) }
    else { [void]$items.Add((New-RtItem '.NET Framework 3.5' '未启用' 1 '注意' '可在「一键修复」里用 DISM 启用')) }

    $v20 = Get-RtReg 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v2.0.50727' 'Install'
    if ($v20 -eq '1') { [void]$items.Add((New-RtItem '.NET Framework 2.0 / 3.0' '已安装' 0 '正常' '与 3.5 同一套组件')) }
    else { [void]$items.Add((New-RtItem '.NET Framework 2.0 / 3.0' '未安装' 1 '注意' '极老的程序才需要，一般不用管')) }

    # VC++ 运行库
    $vc = Get-RtVcRedist
    foreach ($y in @('2015-2022', '2013', '2012', '2010', '2008', '2005')) {
        $has = $vc.ContainsKey($y)
        $a = @{ x64 = ''; x86 = '' }
        if ($has) { $a = $vc[$y] }
        $ver = ''
        if ($a.x64) { $ver += 'x64 ' }
        if ($a.x86) { $ver += 'x86 ' }
        if ($a.x64) { $ver += $a.x64 }
        if ($a.x64 -and $a.x86) { [void]$items.Add((New-RtItem ('Visual C++ ' + $y + ' 运行库') $ver.Trim() 0 '正常' '32 位 / 64 位程序都可用')) }
        elseif ($a.x64 -or $a.x86) { [void]$items.Add((New-RtItem ('Visual C++ ' + $y + ' 运行库') $ver.Trim() 1 '注意' '只装了一种位数，另一种位数的程序会缺 DLL')) }
        else {
            $lv = 2
            if ($y -eq '2005' -or $y -eq '2008') { $lv = 1 }
            [void]$items.Add((New-RtItem ('Visual C++ ' + $y + ' 运行库') '未安装' $lv $(if ($lv -eq 2) { '缺失' } else { '注意' }) '按需安装（老程序才用）'))
        }
    }

    # 通用 C 运行库 / DirectX / MSXML / WebView2
    $ucrt = Join-Path $sys32 'ucrtbase.dll'
    $ucrtFwd = Join-Path $sys32 'api-ms-win-crt-runtime-l1-1-0.dll'
    $hasUcrt = (Test-Path -LiteralPath $ucrt) -or (Test-Path -LiteralPath $ucrtFwd)
    if ($hasUcrt) {
        $p = $ucrt
        if (-not (Test-Path -LiteralPath $p)) { $p = $ucrtFwd }
        [void]$items.Add((New-RtItem '通用 C 运行库 (UCRT)' (Get-RtFileVer $p) 0 '正常' 'KB2999226 / Win10 起自带'))
    } else {
        [void]$items.Add((New-RtItem '通用 C 运行库 (UCRT)' '未找到' 2 '缺失' '缺它会出现 api-ms-win-crt-*.dll 报错'))
    }

    $d3d11 = Join-Path $sys32 'd3d11.dll'
    $d3dc = Join-Path $sys32 'd3dcompiler_47.dll'
    if ((Test-Path -LiteralPath $d3d11) -and (Test-Path -LiteralPath $d3dc)) {
        [void]$items.Add((New-RtItem 'DirectX 11 / 12 组件' (Get-RtFileVer $d3d11) 0 '正常' '系统自带'))
    } else {
        [void]$items.Add((New-RtItem 'DirectX 11 / 12 组件' '不完整' 1 '注意' '部分游戏和图形软件需要'))
    }

    $d3dx9 = Join-Path $sys32 'd3dx9_43.dll'
    if (Test-Path -LiteralPath $d3dx9) { [void]$items.Add((New-RtItem 'DirectX 9 遗留组件' (Get-RtFileVer $d3dx9) 0 '正常' '老游戏 / 老软件常用')) }
    else { [void]$items.Add((New-RtItem 'DirectX 9 遗留组件' '未安装' 1 '注意' '只影响老游戏，按需安装')) }

    $msxml = Join-Path $sys32 'msxml6.dll'
    if (Test-Path -LiteralPath $msxml) { [void]$items.Add((New-RtItem 'MSXML 6.0' (Get-RtFileVer $msxml) 0 '正常' 'XML 解析组件')) }
    else { [void]$items.Add((New-RtItem 'MSXML 6.0' '未找到' 2 '缺失' '部分业务系统 / 打印驱动会报错')) }

    $wv = Get-RtReg 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}' 'pv'
    if (-not $wv) { $wv = Get-RtReg 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}' 'pv' }
    if ($wv) { [void]$items.Add((New-RtItem 'WebView2 运行时' $wv 0 '正常' '新版内置浏览器的程序需要')) }
    else { [void]$items.Add((New-RtItem 'WebView2 运行时' '未安装' 1 '注意' 'Office / 新版客户端可能打不开')) }

    # 常见运行库文件
    $common = @(
        @('msvcp140.dll', 'VC++ 2015-2022'),
        @('vcruntime140.dll', 'VC++ 2015-2022'),
        @('vcruntime140_1.dll', 'VC++ 2015-2022'),
        @('msvcp120.dll', 'VC++ 2013'),
        @('msvcr120.dll', 'VC++ 2013'),
        @('mfc140u.dll', 'VC++ 2015-2022（MFC）')
    )
    foreach ($c in $common) {
        $fn = $c[0]
        $h64 = Test-Path -LiteralPath (Join-Path $sys32 $fn)
        $h86 = Test-Path -LiteralPath (Join-Path $wow $fn)
        $ver = '未找到'
        if ($h64) { $ver = Get-RtFileVer (Join-Path $sys32 $fn) }
        elseif ($h86) { $ver = Get-RtFileVer (Join-Path $wow $fn) }
        if ($h64 -and $h86) { [void]$items.Add((New-RtItem ('运行库文件 ' + $fn) $ver 0 '正常' ('64 / 32 位都有，来源：' + $c[1]))) }
        elseif ($h64) { [void]$items.Add((New-RtItem ('运行库文件 ' + $fn) $ver 1 '注意' '只有 64 位，32 位程序会提示找不到')) }
        elseif ($h86) { [void]$items.Add((New-RtItem ('运行库文件 ' + $fn) $ver 1 '注意' '只有 32 位，64 位程序会提示找不到')) }
        else { [void]$items.Add((New-RtItem ('运行库文件 ' + $fn) '未找到' 2 '缺失' ('缺它会报「找不到 ' + $fn + '」，需装 ' + $c[1]))) }
    }

    # COM / OCX 组件
    $com = @(
        @('scrrun.dll', 'Windows Script Host（脚本运行）'),
        @('msado15.dll', 'ADO 数据库访问组件'),
        @('mscomctl.ocx', 'VB6 通用控件（老业务软件）'),
        @('comdlg32.ocx', 'VB6 通用对话框控件'),
        @('msflxgrd.ocx', 'VB6 表格控件'),
        @('mscomct2.ocx', 'VB6 日期 / 树控件')
    )
    foreach ($c in $com) {
        $fn = $c[0]
        $has = (Test-Path -LiteralPath (Join-Path $sys32 $fn)) -or (Test-Path -LiteralPath (Join-Path $wow $fn))
        if (-not $has) {
            foreach ($root in @(${env:CommonProgramFiles}, ${env:CommonProgramFiles(x86)})) {
                if (-not $root) { continue }
                if (Test-Path -LiteralPath (Join-Path $root ('System\' + $fn))) { $has = $true; break }
                if (Test-Path -LiteralPath (Join-Path $root ('System\ado\' + $fn))) { $has = $true; break }
            }
        }
        if ($has) { [void]$items.Add((New-RtItem ('组件 ' + $fn) '已存在' 0 '正常' $c[1])) }
        else { [void]$items.Add((New-RtItem ('组件 ' + $fn) '未找到' 1 '注意' ($c[1] + '；报「部件未注册」时需手动注册'))) }
    }

    return @($items)
}

# ── 修复方案（体检 / 依赖诊断共用）──────────────────────
# 诊断出问题后自动生成：可自动项由后台任务下载微软官方安装包静默安装，
# 手动项给出官方下载页（老版本 VC++ 等没有稳定直链的）。
function Get-RtPlanDef([string]$id) {
    switch ($id) {
        'vc2022' { return [pscustomobject]@{ name = '安装 VC++ 2015-2022 运行库（x64 + x86）'; kind = 'auto'; url = ''; on = $true } }
        'vc2013' { return [pscustomobject]@{ name = '安装 VC++ 2013 运行库（x64 + x86）'; kind = 'auto'; url = ''; on = $true } }
        'vc2012' { return [pscustomobject]@{ name = '安装 VC++ 2012 运行库（x64 + x86）'; kind = 'auto'; url = ''; on = $true } }
        'vc2010' { return [pscustomobject]@{ name = '安装 VC++ 2010 运行库（x64 + x86）'; kind = 'auto'; url = ''; on = $true } }
        'vc2008' { return [pscustomobject]@{ name = '安装 VC++ 2008 运行库（手动）'; kind = 'manual'; url = 'https://www.microsoft.com/en-us/download/details.aspx?id=29'; on = $false } }
        'vc2005' { return [pscustomobject]@{ name = '安装 VC++ 2005 运行库（手动）'; kind = 'manual'; url = 'https://www.microsoft.com/en-us/download/details.aspx?id=3387'; on = $false } }
        'dx9' { return [pscustomobject]@{ name = '安装 DirectX 9 最终用户运行库（含 d3dx9 / xinput）'; kind = 'auto'; url = ''; on = $true } }
        'dotnet48' { return [pscustomobject]@{ name = '安装 .NET Framework 4.8'; kind = 'auto'; url = ''; on = $true } }
        'dotnet35' { return [pscustomobject]@{ name = '启用 .NET Framework 3.5（DISM）'; kind = 'auto'; url = ''; on = $true } }
        'webview2' { return [pscustomobject]@{ name = '安装 WebView2 运行时'; kind = 'auto'; url = ''; on = $true } }
        'regcom' { return [pscustomobject]@{ name = '重新注册系统运行库组件（DLL / OCX / MSXML）'; kind = 'auto'; url = ''; on = $true } }
        'dism' { return [pscustomobject]@{ name = '修复组件存储（DISM /RestoreHealth，约 5~20 分钟）'; kind = 'auto'; url = ''; on = $true } }
        'sfc' { return [pscustomobject]@{ name = '系统文件完整性修复（sfc /scannow）'; kind = 'auto'; url = ''; on = $false } }
        'ngen' { return [pscustomobject]@{ name = '重建 .NET 原生映像缓存（ngen）'; kind = 'auto'; url = ''; on = $false } }
        'vb6' { return [pscustomobject]@{ name = '补装 VB6 / 老业务组件（mscomctl、comdlg32 等，手动）'; kind = 'manual'; url = ''; on = $false } }
        'other' { return [pscustomobject]@{ name = '补齐程序自带的同名 DLL（程序目录 / 杀软隔离）'; kind = 'manual'; url = ''; on = $false } }
    }
    return $null
}

function Get-RtDepCat([string]$dll) {
    $n = ([string]$dll).ToLower()
    if ($n.StartsWith('api-ms-win-crt') -or $n -eq 'ucrtbase.dll') { return 'ucrt' }
    if ($n.StartsWith('vcruntime140') -or $n.StartsWith('msvcp140') -or $n.StartsWith('concrt140') -or $n.StartsWith('mfc140')) { return 'vc2022' }
    if ($n.StartsWith('msvcp120') -or $n.StartsWith('msvcr120') -or $n.StartsWith('mfc120')) { return 'vc2013' }
    if ($n.StartsWith('msvcp110') -or $n.StartsWith('msvcr110') -or $n.StartsWith('mfc110')) { return 'vc2012' }
    if ($n.StartsWith('msvcp100') -or $n.StartsWith('msvcr100') -or $n.StartsWith('mfc100')) { return 'vc2010' }
    if ($n.StartsWith('msvcp90') -or $n.StartsWith('msvcr90') -or $n.StartsWith('mfc90')) { return 'vc2008' }
    if ($n.StartsWith('msvcp80') -or $n.StartsWith('msvcr80') -or $n.StartsWith('mfc80')) { return 'vc2005' }
    if ($n.StartsWith('d3dx9') -or $n -eq 'd3d9.dll' -or $n.StartsWith('xinput1_3')) { return 'dx9' }
    if ($n.StartsWith('d3dcompiler') -or $n.StartsWith('d3d1') -or $n -eq 'dxgi.dll') { return 'dx11' }
    if ($n -eq 'mscoree.dll' -or $n.StartsWith('system.') -or $n -eq 'mscorlib.dll') { return 'dotnet' }
    if ($n.StartsWith('msxml')) { return 'msxml' }
    if ($n -eq 'webview2loader.dll') { return 'webview2' }
    if ($n -eq 'scrrun.dll' -or $n -eq 'msado15.dll' -or $n.Contains('.ocx') -or $n -eq 'vbscript.dll' -or $n -eq 'jscript.dll') { return 'com' }
    return 'other'
}

function Get-RtPlanIdOfCat([string]$cat) {
    switch ($cat) {
        'ucrt' { return 'dism' }
        'dx11' { return 'dism' }
        'dotnet' { return 'dotnet48' }
        'msxml' { return 'regcom' }
        'com' { return 'regcom' }
    }
    return $cat
}

function New-RtPlanItem([string]$id, $names) {
    $def = Get-RtPlanDef $id
    if (-not $def) { return $null }
    $detail = ''
    if ($names -and @($names).Count -gt 0) {
        $head = @(@($names) | Select-Object -First 3) -join '、'
        $detail = '涉及：' + $head
        if (@($names).Count -gt 3) { $detail += (' 等 ' + @($names).Count + ' 项') }
    }
    if ($id -eq 'other') { $detail = '未识别的依赖，需从安装目录补齐：' + $detail.Replace('涉及：', '') }
    return [pscustomobject]@{
        id = $id; name = $def.name; detail = $detail
        kind = $def.kind; url = $def.url; defaultOn = [bool]$def.on
    }
}

function Get-RtPlanFromGroups($groups) {
    $order = @('vc2022', 'vc2013', 'vc2012', 'vc2010', 'vc2008', 'vc2005',
        'dx9', 'dotnet48', 'dotnet35', 'webview2', 'regcom', 'dism', 'sfc', 'ngen', 'vb6', 'other')
    $plan = @()
    foreach ($id in $order) {
        if (-not $groups.ContainsKey($id)) { continue }
        $it = New-RtPlanItem $id $groups[$id]
        if ($it) { $plan += $it }
    }
    return @($plan)
}

function Get-RtPlanFromDeps($names) {
    $groups = @{ }
    foreach ($n in $names) {
        $id = Get-RtPlanIdOfCat (Get-RtDepCat $n)
        if (-not $id) { continue }
        if (-not $groups.ContainsKey($id)) { $groups[$id] = New-Object System.Collections.ArrayList }
        if (-not $groups[$id].Contains($n)) { [void]$groups[$id].Add($n) }
    }
    return (Get-RtPlanFromGroups $groups)
}

function Get-RtPlanFromCheck($items) {
    $groups = @{ }
    $onlyWarn = @{ }
    foreach ($it in $items) {
        if ([int]$it.level -lt 1) { continue }
        $n = [string]$it.name
        $id = ''
        if ($n -like '*Visual C++*') {
            if ($n -like '*2015-2022*') { $id = 'vc2022' }
            elseif ($n -like '*2013*') { $id = 'vc2013' }
            elseif ($n -like '*2012*') { $id = 'vc2012' }
            elseif ($n -like '*2010*') { $id = 'vc2010' }
            elseif ($n -like '*2008*') { $id = 'vc2008' }
            elseif ($n -like '*2005*') { $id = 'vc2005' }
            else { $id = 'vc2022' }
        }
        elseif ($n -like '运行库文件 *') { $id = Get-RtPlanIdOfCat (Get-RtDepCat ($n.Substring(6))) }
        elseif ($n -like '*.NET Framework 4*') { $id = 'dotnet48' }
        elseif ($n -like '*.NET Framework 3.5*') { $id = 'dotnet35' }
        elseif ($n -like '*.NET Framework 2.0*') { $id = 'dotnet35' }
        elseif ($n -like '*通用 C 运行库*') { $id = 'dism' }
        elseif ($n -like '*DirectX 9*') { $id = 'dx9' }
        elseif ($n -like '*DirectX 11*') { $id = 'dism' }
        elseif ($n -like '*MSXML*') { $id = 'regcom' }
        elseif ($n -like '*WebView2*') { $id = 'webview2' }
        elseif ($n -like '组件 *') { $id = 'vb6' }
        if (-not $id) { continue }
        if (-not $groups.ContainsKey($id)) {
            $groups[$id] = New-Object System.Collections.ArrayList
            $onlyWarn[$id] = $true
        }
        if (-not $groups[$id].Contains($n)) { [void]$groups[$id].Add($n) }
        if ([int]$it.level -ge 2) { $onlyWarn[$id] = $false }
    }
    $plan = @(Get-RtPlanFromGroups $groups)
    foreach ($p in $plan) {
        if ($onlyWarn.ContainsKey($p.id) -and $onlyWarn[$p.id]) {
            if ($p.id -eq 'dx9' -or $p.id -eq 'vc2008' -or $p.id -eq 'vc2005') { $p.defaultOn = $false }
        }
    }
    return @($plan)
}

Register-Route 'GET' '/api/runtime/check' {
    param($ctx)
    $items = @(Get-RuntimeItems)
    $ok = @($items | Where-Object { $_.level -eq 0 }).Count
    $warn = @($items | Where-Object { $_.level -eq 1 }).Count
    $bad = @($items | Where-Object { $_.level -eq 2 }).Count
    $plan = @(Get-RtPlanFromCheck $items)
    return OkJson ([pscustomobject]@{ items = $items; total = $items.Count; ok = $ok; warn = $warn; missing = $bad; plan = @($plan) })
}

# ── 一键修复 ───────────────────────────────────────────
$script:RuntimeActions = @(
    [pscustomobject]@{ id = 'regcom'; name = '重新注册系统运行库组件（DLL / OCX）'; detail = 'regsvr32 逐个注册脚本、XML、ADO、VB6 控件等组件，修「部件未注册」类报错'; risk = 'safe'; riskText = '安全'; restart = $false; defaultOn = $true },
    [pscustomobject]@{ id = 'ngen'; name = '重建 .NET Framework 4.x 原生映像缓存'; detail = 'ngen update，修 .NET 程序启动慢、加载失败'; risk = 'safe'; riskText = '安全'; restart = $false; defaultOn = $true },
    [pscustomobject]@{ id = 'pathfix'; name = '修复系统 PATH（补回 System32 / PowerShell 目录）'; detail = 'PATH 缺目录会导致「找不到 DLL / 命令」'; risk = 'caution'; riskText = '谨慎'; restart = $false; defaultOn = $true },
    [pscustomobject]@{ id = 'dotnet35'; name = '启用 .NET Framework 3.5（DISM）'; detail = '老软件和老打印驱动需要，耗时几分钟'; risk = 'caution'; riskText = '谨慎'; restart = $false; defaultOn = $false },
    [pscustomobject]@{ id = 'dism'; name = '修复组件存储（DISM /RestoreHealth）'; detail = '修系统 DLL / 运行库损坏，通常 5~20 分钟'; risk = 'caution'; riskText = '谨慎'; restart = $false; defaultOn = $false },
    [pscustomobject]@{ id = 'sfc'; name = '系统文件完整性修复（sfc /scannow）'; detail = '扫描并修复被替换或损坏的系统文件'; risk = 'caution'; riskText = '谨慎'; restart = $false; defaultOn = $false }
)

Register-Route 'GET' '/api/runtime/actions' {
    param($ctx)
    $items = @()
    foreach ($a in $script:RuntimeActions) {
        $items += [pscustomobject]@{
            id = $a.id; name = $a.name; detail = $a.detail
            risk = $a.risk; riskText = $a.riskText; restart = $a.restart; defaultOn = $a.defaultOn
        }
    }
    return OkJson ([pscustomobject]@{ items = $items; total = $items.Count })
}

Register-Route 'POST' '/api/runtime/repair' {
    param($ctx)
    $ids = @(B $ctx 'ids' @())
    if ($ids.Count -eq 0) { throw '请至少勾选一项修复任务' }
    $valid = @()
    foreach ($i in $ids) {
        $d = $script:RuntimeActions | Where-Object { $_.id -eq [string]$i } | Select-Object -First 1
        if ($d) { $valid += $d.id }
    }
    if ($valid.Count -eq 0) { throw '没有有效的修复项' }
    foreach ($v in $valid) {
        $d = $script:RuntimeActions | Where-Object { $_.id -eq $v } | Select-Object -First 1
        Write-Audit '运行库医生' '执行修复项' $d.name $true '已加入后台任务'
    }
    $task = Start-BackgroundTask 'runtimefix' ("运行库修复：" + $valid.Count + " 项") ([pscustomobject]@{ ids = @($valid) })
    return OkJson $task
}

# ── 修复方案一键执行（体检 / 依赖诊断共用）─────────────
$script:RtAutoPlanIds = @('vc2022', 'vc2013', 'vc2012', 'vc2010', 'dx9', 'dotnet48', 'dotnet35', 'webview2', 'regcom', 'dism', 'sfc', 'ngen')

Register-Route 'POST' '/api/runtime/fixplan' {
    param($ctx)
    $ids = @(B $ctx 'ids' @())
    if ($ids.Count -eq 0) { throw '请至少勾选一项可自动执行的方案' }
    $valid = @()
    foreach ($i in $ids) {
        $id = [string]$i
        if ($script:RtAutoPlanIds -contains $id -and -not ($valid -contains $id)) { $valid += $id }
    }
    if ($valid.Count -eq 0) { throw '没有可自动执行的方案项（手动项请用官方下载页安装）' }
    foreach ($v in $valid) {
        $def = Get-RtPlanDef $v
        Write-Audit '运行库医生' '执行修复方案' $def.name $true '已加入后台任务'
    }
    $task = Start-BackgroundTask 'runtimeplan' ("运行库一键修复：" + $valid.Count + " 项") ([pscustomobject]@{ ids = @($valid) })
    return OkJson $task
}

# ── 缺失依赖诊断（解析 PE 导入表）─────────────────────
$script:PeReady = $false

function Initialize-PeParser {
    if ($script:PeReady) { return }
    $code = @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

public static class OpsPeScan
{
    public static string Arch;
    public static string Error;
    public static List<string> Imports(string path)
    {
        Arch = "unknown"; Error = null;
        List<string> list = new List<string>();
        byte[] b;
        try { b = File.ReadAllBytes(path); }
        catch (Exception ex) { Error = "read fail: " + ex.Message; return list; }
        try
        {
            if (b.Length < 0x100) { Error = "file too small"; return list; }
            int pe = BitConverter.ToInt32(b, 0x3C);
            if (pe <= 0 || pe + 24 > b.Length) { Error = "bad PE header"; return list; }
            if (b[pe] != 0x50 || b[pe + 1] != 0x45) { Error = "not a PE file"; return list; }
            int machine = U16(b, pe + 4);
            int nsec = U16(b, pe + 6);
            int optSize = U16(b, pe + 20);
            int opt = pe + 24;
            int magic = U16(b, opt);
            bool is64 = (magic == 0x20B);
            Arch = (machine == 0x8664) ? "x64" : (machine == 0x14C ? "x86" : ("0x" + machine.ToString("X")));
            if (is64 && Arch == "x86") Arch = "x64";
            if (!is64 && Arch == "x64") Arch = "x86";
            uint sizeOfHeaders = U32(b, opt + 60);
            int dd = opt + (is64 ? 112 : 96);
            int importRva = (int)U32(b, dd + 8);
            if (importRva == 0) { Error = ".NET or no import table"; return list; }
            int secStart = opt + optSize;
            int[] va = new int[nsec], vsz = new int[nsec], raw = new int[nsec], rsz = new int[nsec];
            for (int i = 0; i < nsec; i++)
            {
                int o = secStart + i * 40;
                if (o + 40 > b.Length) break;
                vsz[i] = (int)U32(b, o + 8);
                va[i] = (int)U32(b, o + 12);
                rsz[i] = (int)U32(b, o + 16);
                raw[i] = (int)U32(b, o + 20);
            }
            int desc = Rva2Off(importRva, va, vsz, raw, rsz, (int)sizeOfHeaders, b.Length);
            if (desc < 0) { Error = "bad import offset"; return list; }
            int guard = 0;
            while (guard++ < 512)
            {
                if (desc + 20 > b.Length) break;
                int nameRva = (int)U32(b, desc + 12);
                if (nameRva == 0) break;
                int nameOff = Rva2Off(nameRva, va, vsz, raw, rsz, (int)sizeOfHeaders, b.Length);
                if (nameOff < 0) break;
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 260 && nameOff + i < b.Length; i++)
                {
                    byte c = b[nameOff + i];
                    if (c == 0) break;
                    sb.Append((char)c);
                }
                string nm = sb.ToString().Trim();
                if (nm.Length > 0 && !list.Contains(nm)) list.Add(nm);
                desc += 20;
            }
        }
        catch (Exception ex) { Error = "parse fail: " + ex.Message; }
        return list;
    }

    static int Rva2Off(int rva, int[] va, int[] vsz, int[] raw, int[] rsz, int sizeOfHeaders, int fileLen)
    {
        if (rva <= 0) return -1;
        if (rva < sizeOfHeaders) return rva < fileLen ? rva : -1;
        for (int i = 0; i < va.Length; i++)
        {
            int size = vsz[i] > 0 ? vsz[i] : rsz[i];
            if (rva >= va[i] && rva < va[i] + size)
            {
                int off = raw[i] + (rva - va[i]);
                return (off >= 0 && off < fileLen) ? off : -1;
            }
        }
        return -1;
    }

    static int U16(byte[] b, int off)
    {
        if (off < 0 || off + 2 > b.Length) return 0;
        return b[off] | (b[off + 1] << 8);
    }

    static uint U32(byte[] b, int off)
    {
        if (off < 0 || off + 4 > b.Length) return 0;
        return (uint)(b[off] | (b[off + 1] << 8) | (b[off + 2] << 16) | (b[off + 3] << 24));
    }
}
'@
    Add-Type -TypeDefinition $code -Language CSharp -ErrorAction Stop
    $script:PeReady = $true
}

function Get-RtDepHint([string]$dll) {
    $n = ([string]$dll).ToLower()
    if ($n.StartsWith('api-ms-win-crt') -or $n -eq 'ucrtbase.dll') { return '通用 C 运行库（VC++ 2015+ / KB2999226）' }
    if ($n.StartsWith('vcruntime140') -or $n.StartsWith('msvcp140') -or $n.StartsWith('concrt140') -or $n.StartsWith('mfc140')) { return 'VC++ 2015-2022 运行库' }
    if ($n.StartsWith('msvcp120') -or $n.StartsWith('msvcr120') -or $n.StartsWith('mfc120')) { return 'VC++ 2013 运行库' }
    if ($n.StartsWith('msvcp110') -or $n.StartsWith('msvcr110') -or $n.StartsWith('mfc110')) { return 'VC++ 2012 运行库' }
    if ($n.StartsWith('msvcp100') -or $n.StartsWith('msvcr100') -or $n.StartsWith('mfc100')) { return 'VC++ 2010 运行库' }
    if ($n.StartsWith('msvcp90') -or $n.StartsWith('msvcr90') -or $n.StartsWith('mfc90')) { return 'VC++ 2008 运行库' }
    if ($n.StartsWith('msvcp80') -or $n.StartsWith('msvcr80') -or $n.StartsWith('mfc80')) { return 'VC++ 2005 运行库' }
    if ($n.StartsWith('d3dx9') -or $n -eq 'd3d9.dll') { return 'DirectX 9 最终用户运行库' }
    if ($n.StartsWith('d3dcompiler') -or $n -eq 'd3d11.dll' -or $n -eq 'dxgi.dll') { return 'DirectX 组件（可用 DISM / SFC 修复）' }
    if ($n -eq 'mscoree.dll' -or $n.StartsWith('system.') -or $n -eq 'mscorlib.dll') { return '.NET Framework' }
    if ($n.StartsWith('msxml')) { return 'MSXML 运行库' }
    if ($n -eq 'scrrun.dll') { return 'Windows Script Host' }
    if ($n.Contains('.ocx')) { return 'VB6 / 老业务组件（需手动注册）' }
    if ($n.StartsWith('python') -or $n.StartsWith('sqlite3')) { return '随程序自带，检查是否被杀软隔离' }
    return ''
}

Register-Route 'POST' '/api/runtime/deps' {
    param($ctx)
    $path = ([string](B $ctx 'path' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($path)) { throw '请选择要检查的 exe / dll 文件' }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "文件不存在：$path" }
    Initialize-PeParser
    $names = [OpsPeScan]::Imports($path)
    $errText = [OpsPeScan]::Error
    $arch = [OpsPeScan]::Arch
    if ($names.Count -eq 0) {
        if ($errText -eq '.NET or no import table') { throw '这个文件没有原生导入表（多半是 .NET 程序），依赖由 .NET Framework 管理；可先到「运行库体检」看 .NET 状态' }
        throw ("无法解析这个文件：" + $errText)
    }

    $baseDir = Split-Path -Parent $path
    $target32 = ($arch -eq 'x86')
    $dirs = New-Object System.Collections.ArrayList
    if ($baseDir) { [void]$dirs.Add($baseDir) }
    $win = $env:SystemRoot
    if (-not $target32 -or -not [Environment]::Is64BitOperatingSystem) { [void]$dirs.Add((Join-Path $win 'System32')) }
    if ([Environment]::Is64BitOperatingSystem) { [void]$dirs.Add((Join-Path $win 'SysWOW64')) }
    foreach ($d in (($env:Path -split ';'))) {
        if ($d -and $d.Trim().Length -gt 0 -and -not $dirs.Contains($d.Trim())) { [void]$dirs.Add($d.Trim()) }
    }

    $items = @()
    $missing = 0
    $missingNames = New-Object System.Collections.ArrayList
    foreach ($nm in $names) {
        $low = $nm.ToLower()
        $hit = ''
        if ($low.StartsWith('api-ms-win-') -or $low.StartsWith('ext-ms-win-')) {
            $hit = '（Windows API 集，系统自带）'
        } else {
            foreach ($d in $dirs) {
                try {
                    $f = Join-Path $d $nm
                    if (Test-Path -LiteralPath $f) { $hit = $f; break }
                } catch { }
            }
        }
        if (-not $hit) { $missing++; [void]$missingNames.Add($nm) }
        $items += [pscustomobject]@{
            name = $nm
            status = $(if ($hit) { '正常' } else { '缺失' })
            path = $(if ($hit) { $hit } else { '未找到' })
            hint = (Get-RtDepHint $nm)
        }
    }
    $plan = @(Get-RtPlanFromDeps $missingNames)
    Write-SrvLog ("依赖诊断 " + $path + "：共 " + $items.Count + " 个依赖，缺失 " + $missing + "，修复方案 " + $plan.Count + " 项")
    return OkJson ([pscustomobject]@{ file = $path; arch = $arch; items = @($items); total = @($items).Count; missing = $missing; plan = @($plan) })
}
