# ═══════════════════════════════════════════════════════════
#  运行库医生 · 后台修复任务（runtimefix）
#  由 Worker.ps1 调用，脚本里已有 Add-Log / Set-Stage / Invoke-Capture
# ═══════════════════════════════════════════════════════════

function Invoke-RuntimeRegCom {
    $root = $env:SystemRoot
    $names = @('scrrun.dll', 'vbscript.dll', 'jscript.dll', 'msxml3.dll', 'msxml6.dll',
        'oleaut32.dll', 'olepro32.dll', 'asycfilt.dll', 'comcat.dll', 'msado15.dll',
        'mscomctl.ocx', 'mscomct2.ocx', 'comdlg32.ocx', 'msflxgrd.ocx', 'tabctl32.ocx',
        'comct232.ocx', 'comct332.ocx', 'mswinsck.ocx')
    $ok = 0
    $fail = 0
    foreach ($n in $names) {
        foreach ($dir in @((Join-Path $root 'System32'), (Join-Path $root 'SysWOW64'))) {
            $p = Join-Path $dir $n
            if (-not (Test-Path -LiteralPath $p)) { continue }
            $r = Invoke-Capture 'regsvr32.exe' ("/s `"" + $p + "`"") 60000
            if ($r.code -eq 0) { $ok++ } else { $fail++; Add-Log ("注册失败：" + $p + "（返回码 " + $r.code + "）") 'warn' }
        }
    }
    Add-Log ("重新注册组件完成：成功 " + $ok + " 个，失败 " + $fail + " 个") $(if ($fail -eq 0) { 'ok' } else { 'warn' })
}

function Invoke-RuntimeNgen {
    $root = $env:SystemRoot
    $ngen = Join-Path $root 'Microsoft.NET\Framework64\v4.0.30319\ngen.exe'
    if (-not (Test-Path -LiteralPath $ngen)) { $ngen = Join-Path $root 'Microsoft.NET\Framework\v4.0.30319\ngen.exe' }
    if (-not (Test-Path -LiteralPath $ngen)) { Add-Log '本机没有 .NET Framework 4.x，跳过' 'warn'; return }
    Add-Log ("执行 " + $ngen + " update")
    $r = Invoke-Capture $ngen 'update' 600000
    if ($r.text) { Add-Log $r.text $(if ($r.code -eq 0) { 'info' } else { 'warn' }) }
    Add-Log ("ngen 返回码 " + $r.code) $(if ($r.code -eq 0) { 'ok' } else { 'warn' })
}

function Invoke-RuntimePathFix {
    $root = $env:SystemRoot
    $need = @(
        (Join-Path $root 'System32'),
        $root,
        (Join-Path $root 'System32\Wbem'),
        (Join-Path $root 'System32\WindowsPowerShell\v1.0')
    )
    $cur = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    if ([string]::IsNullOrEmpty($cur)) { $cur = '' }
    Add-Log ("当前机器 PATH：" + $cur)
    $add = @()
    foreach ($n in $need) {
        if ($cur -notlike ('*' + $n + '*')) { $add += $n }
    }
    if ($add.Count -eq 0) { Add-Log 'PATH 已完整，无需修改' 'ok'; return }
    $new = $cur.TrimEnd(';')
    if ($new.Length -gt 0) { $new = $new + ';' }
    $new = $new + ($add -join ';')
    [Environment]::SetEnvironmentVariable('Path', $new, 'Machine')
    Add-Log ("已补回：" + ($add -join ';')) 'ok'
}

function Invoke-RuntimeDotnet35 {
    Add-Log '正在启用 .NET Framework 3.5，可能需要几分钟…'
    $r = Invoke-Capture 'dism.exe' '/Online /Enable-Feature /FeatureName:NetFx3 /All /NoRestart' 1800000
    if ($r.text) { Add-Log $r.text 'info' }
    Add-Log ("DISM 返回码 " + $r.code + "（3010 表示需重启）") 'info'
}

function Invoke-RuntimeDism {
    Add-Log '正在用 DISM 修复组件存储，通常 5~20 分钟…'
    $r = Invoke-Capture 'dism.exe' '/Online /Cleanup-Image /RestoreHealth' 1800000
    if ($r.text) { Add-Log $r.text 'info' }
    Add-Log ("DISM 返回码 " + $r.code) 'info'
}

function Invoke-RuntimeSfc {
    Add-Log '正在扫描并修复系统文件（sfc /scannow）…'
    $r = Invoke-Capture 'sfc.exe' '/scannow' 1800000
    if ($r.text) { Add-Log $r.text 'info' }
    Add-Log ("SFC 返回码 " + $r.code) 'info'
}

function Invoke-RuntimeFix {
    $ids = @()
    if ($script:Args -and $script:Args.ids) { $ids = @($script:Args.ids) }
    if ($ids.Count -eq 0) { throw '没有要执行的修复项' }

    $names = @{
        regcom = '重新注册系统运行库组件'
        ngen = '重建 .NET 原生映像缓存'
        pathfix = '修复系统 PATH'
        dotnet35 = '启用 .NET Framework 3.5'
        dism = '修复组件存储（DISM）'
        sfc = '系统文件完整性修复（SFC）'
        vc2022 = '安装 VC++ 2015-2022 运行库'
        vc2013 = '安装 VC++ 2013 运行库'
        vc2012 = '安装 VC++ 2012 运行库'
        vc2010 = '安装 VC++ 2010 运行库'
        dx9 = '安装 DirectX 9 最终用户运行库'
        dotnet48 = '安装 .NET Framework 4.8'
        webview2 = '安装 WebView2 运行时'
    }

    $i = 0
    $total = $ids.Count
    foreach ($id in $ids) {
        $i++
        $label = $id
        if ($names.ContainsKey([string]$id)) { $label = $names[[string]$id] }
        Set-Stage ("执行：" + $label) ([int](($i - 1) * 100 / $total))
        Add-Log ("=== [" + $i + "/" + $total + "] " + $label + " ===") 'step'
        try {
            switch ([string]$id) {
                'regcom' { Invoke-RuntimeRegCom }
                'ngen' { Invoke-RuntimeNgen }
                'pathfix' { Invoke-RuntimePathFix }
                'dotnet35' { Invoke-RuntimeDotnet35 }
                'dism' { Invoke-RuntimeDism }
                'sfc' { Invoke-RuntimeSfc }
                'vc2022' { Install-RtVcPair 'VC++ 2015-2022' @($script:RtUrlVc2022x64, $script:RtUrlVc2022x86) @('vc_redist.x64.exe', 'vc_redist.x86.exe') @('/install', '/quiet', '/norestart') }
                'vc2013' { Install-RtVcPair 'VC++ 2013' @($script:RtUrlVc2013x64, $script:RtUrlVc2013x86) @('vcredist_2013_x64.exe', 'vcredist_2013_x86.exe') @('/quiet', '/norestart') }
                'vc2012' { Install-RtVcPair 'VC++ 2012' @($script:RtUrlVc2012x64, $script:RtUrlVc2012x86) @('vcredist_2012_x64.exe', 'vcredist_2012_x86.exe') @('/quiet', '/norestart') }
                'vc2010' { Install-RtVcPair 'VC++ 2010' @($script:RtUrlVc2010x64, $script:RtUrlVc2010x86) @('vcredist_2010_x64.exe', 'vcredist_2010_x86.exe') @('/quiet', '/norestart') }
                'dx9' { Install-RtDirectX }
                'dotnet48' {
                    $p = Get-RtDownload $script:RtUrlDotnet48 'ndp48_web.exe'
                    Install-RtPackage $p @('/quiet', '/norestart') '.NET Framework 4.8'
                }
                'webview2' {
                    $p = Get-RtDownload $script:RtUrlWebview2 'MicrosoftEdgeWebview2Setup.exe'
                    Install-RtPackage $p @('/silent', '/install') 'WebView2 运行时'
                }
                default { Add-Log ("未知修复项：" + $id) 'warn' }
            }
        } catch {
            Add-Log ("执行出错：" + $_.Exception.Message) 'error'
        }
    }
    Set-Stage '完成' 100
    Complete-Task ([pscustomobject]@{ count = $total })
}

# ── 修复方案一键执行（下载官方安装包 → 静默安装）──────

$script:RtUrlVc2022x64 = 'https://aka.ms/vs/17/release/vc_redist.x64.exe'
$script:RtUrlVc2022x86 = 'https://aka.ms/vs/17/release/vc_redist.x86.exe'
$script:RtUrlVc2013x64 = 'https://download.microsoft.com/download/2/E/6/2E61CFA4-993B-4DD4-91DA-3737CD5CD6E3/vcredist_x64.exe'
$script:RtUrlVc2013x86 = 'https://download.microsoft.com/download/2/E/6/2E61CFA4-993B-4DD4-91DA-3737CD5CD6E3/vcredist_x86.exe'
$script:RtUrlVc2012x64 = 'https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x64.exe'
$script:RtUrlVc2012x86 = 'https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x86.exe'
$script:RtUrlVc2010x64 = 'https://download.microsoft.com/download/E/E/0/EE05C9EF-A661-4D9E-BCE2-6961ECDF087F/vcredist_x64.exe'
$script:RtUrlVc2010x86 = 'https://download.microsoft.com/download/E/E/0/EE05C9EF-A661-4D9E-BCE2-6961ECDF087F/vcredist_x86.exe'
$script:RtUrlDx9 = 'https://download.microsoft.com/download/8/4/A/84A35BF1-DAFE-4AE8-82AF-AD2AE20B6B14/directx_Jun2010_redist.exe'
$script:RtUrlDotnet48 = 'https://go.microsoft.com/fwlink/?LinkId=2085155'
$script:RtUrlWebview2 = 'https://go.microsoft.com/fwlink/p/?LinkId=2124703'
$script:RtDownloadDir = Join-Path $script:ProjectDir 'data\web\downloads'

function Get-RtDownload([string]$url, [string]$name, [int64]$min = 100000) {
    if (-not (Test-Path -LiteralPath $script:RtDownloadDir)) {
        New-Item -ItemType Directory -Force -Path $script:RtDownloadDir | Out-Null
    }
    $dst = Join-Path $script:RtDownloadDir $name
    if ((Test-Path -LiteralPath $dst) -and ((Get-Item -LiteralPath $dst).Length -ge $min)) {
        Add-Log ("复用已下载：" + $dst)
        return $dst
    }
    if (Test-Path -LiteralPath $dst) { Remove-Item -LiteralPath $dst -Force }
    try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 } catch { }
    Add-Log ("下载 " + $url)
    try {
        $wc = New-Object System.Net.WebClient
        $wc.Headers.Add('User-Agent', 'Mozilla/5.0 OpsMaster')
        $wc.DownloadFile($url, $dst)
    } catch {
        Add-Log ("WebClient 下载失败：" + $_.Exception.Message + "，改用 Invoke-WebRequest 重试") 'warn'
        Invoke-WebRequest -Uri $url -OutFile $dst -UseBasicParsing
    }
    $len = (Get-Item -LiteralPath $dst).Length
    Add-Log ("已下载 " + $dst + "（" + [Math]::Round($len / 1MB, 2) + " MB）")
    if ($len -lt $min) { throw '安装包体积异常，下载可能失败' }
    return $dst
}

function Install-RtPackage([string]$path, [string[]]$arguments, [string]$label) {
    $r = Invoke-Capture $path ($arguments -join ' ') 1800000
    if ($r.code -eq 0 -or $r.code -eq 3010 -or $r.code -eq 1638) {
        Add-Log ($label + " 安装成功（返回码 " + $r.code + "）") 'ok'
        return $true
    }
    Add-Log ($label + " 安装返回码 " + $r.code + "（可重试或手动安装）") 'warn'
    if ($r.text) { Add-Log $r.text 'warn' }
    return $false
}

function Install-RtVcPair([string]$label, [string[]]$urls, [string[]]$files, [string[]]$arguments) {
    $i = 0
    foreach ($u in $urls) {
        $i++
        try {
            Add-Log ("▶ " + $label + "（" + $i + "/" + $urls.Count + "）") 'step'
            $p = Get-RtDownload $u $files[$i - 1]
            Install-RtPackage $p $arguments $label | Out-Null
        } catch {
            Add-Log ($label + " 下载/安装失败：" + $_.Exception.Message) 'error'
        }
    }
}

function Install-RtDirectX {
    try {
        $p = Get-RtDownload $script:RtUrlDx9 'directx_Jun2010_redist.exe' 1000000
        $tmp = Join-Path $script:RtDownloadDir 'dx_jun2010'
        if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
        Add-Log '正在解压 DirectX 安装包……'
        $r = Invoke-Capture $p ('/Q /T:"' + $tmp + '"') 900000
        Add-Log ("解压返回码 " + $r.code)
        $setup = Join-Path $tmp 'DXSETUP.exe'
        if (-not (Test-Path -LiteralPath $setup)) { Add-Log '没有找到 DXSETUP.exe，解压失败' 'error'; return }
        Install-RtPackage $setup @('/silent') 'DirectX 9' | Out-Null
    } catch {
        Add-Log ("DirectX 安装失败：" + $_.Exception.Message) 'error'
    }
}

function Invoke-RuntimePlan {
    $ids = @()
    if ($script:Args -and $script:Args.ids) { $ids = @($script:Args.ids) }
    if ($ids.Count -eq 0) { throw '没有要执行的修复方案' }
    $i = 0
    $total = $ids.Count
    foreach ($id in $ids) {
        $i++
        $label = [string]$id
        Set-Stage ("执行：" + $label) ([int](($i - 1) * 100 / $total))
        Add-Log ("=== [" + $i + "/" + $total + "] " + $label + " ===") 'step'
        try {
            switch ([string]$id) {
                'vc2022' { Install-RtVcPair 'VC++ 2015-2022' @($script:RtUrlVc2022x64, $script:RtUrlVc2022x86) @('vc_redist.x64.exe', 'vc_redist.x86.exe') @('/install', '/quiet', '/norestart') }
                'vc2013' { Install-RtVcPair 'VC++ 2013' @($script:RtUrlVc2013x64, $script:RtUrlVc2013x86) @('vcredist_2013_x64.exe', 'vcredist_2013_x86.exe') @('/quiet', '/norestart') }
                'vc2012' { Install-RtVcPair 'VC++ 2012' @($script:RtUrlVc2012x64, $script:RtUrlVc2012x86) @('vcredist_2012_x64.exe', 'vcredist_2012_x86.exe') @('/quiet', '/norestart') }
                'vc2010' { Install-RtVcPair 'VC++ 2010' @($script:RtUrlVc2010x64, $script:RtUrlVc2010x86) @('vcredist_2010_x64.exe', 'vcredist_2010_x86.exe') @('/quiet', '/norestart') }
                'dx9' { Install-RtDirectX }
                'dotnet48' {
                    $p = Get-RtDownload $script:RtUrlDotnet48 'ndp48_web.exe'
                    Install-RtPackage $p @('/quiet', '/norestart') '.NET Framework 4.8'
                }
                'webview2' {
                    $p = Get-RtDownload $script:RtUrlWebview2 'MicrosoftEdgeWebview2Setup.exe'
                    Install-RtPackage $p @('/silent', '/install') 'WebView2 运行时'
                }
                'regcom' { Invoke-RuntimeRegCom }
                'dotnet35' { Invoke-RuntimeDotnet35 }
                'dism' { Invoke-RuntimeDism }
                'sfc' { Invoke-RuntimeSfc }
                'ngen' { Invoke-RuntimeNgen }
                default { Add-Log ("未知方案项：" + $id) 'warn' }
            }
        } catch {
            Add-Log ("执行出错：" + $_.Exception.Message) 'error'
        }
    }
    Set-Stage '完成' 100
    Complete-Task ([pscustomobject]@{ count = $total })
}
