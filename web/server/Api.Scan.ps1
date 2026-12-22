# ═══════════════════════════════════════════════════════════
#  扫描搭档 ScanMate · 接口
#  扫描到 PC 一键配置 / 本机用户 / 设备连通性
# ═══════════════════════════════════════════════════════════

$script:ScanPwdFile = 'scan_password.json'

function Test-Subnet([string]$a, [string]$b) {
    try {
        $ia = [Net.IPAddress]::Parse($a).GetAddressBytes()
        $ib = [Net.IPAddress]::Parse($b).GetAddressBytes()
        return ($ia[0] -eq $ib[0] -and $ia[1] -eq $ib[1] -and $ia[2] -eq $ib[2])
    } catch { return $false }
}

function Get-FirewallRuleState([string]$displayName) {
    try {
        $r = Get-NetFirewallRule -DisplayName $displayName -ErrorAction Stop
        return ($r.Enabled -eq 'True')
    } catch { return $false }
}

Register-Route 'GET' '/api/scan/state' {
    param($ctx)
    $folder = 'D:\扫描文件夹'
    $userName = 'STC'
    $shareName = 'Scan'

    $pw = Read-DataJson $script:ScanPwdFile $null
    if ($pw -and $pw.folder) { $folder = $pw.folder }
    if ($pw -and $pw.user) { $userName = $pw.user }
    if ($pw -and $pw.share) { $shareName = $pw.share }

    $userInfo = $null
    try {
        $u = Get-LocalUser -Name $userName -ErrorAction Stop
        $userInfo = [pscustomobject]@{ name = $u.Name; enabled = [bool]$u.Enabled; fullName = $u.FullName; description = $u.Description }
    } catch { }

    $shareInfo = $null
    try {
        $s = Get-SmbShare -Name $shareName -ErrorAction Stop
        $shareInfo = [pscustomobject]@{ name = $s.Name; path = $s.Path; description = $s.Description }
    } catch { }

    $rules = @()
    foreach ($n in @('扫描到PC-SMB445', '扫描到PC-NetBIOS137', '扫描到PC-NetBIOS138', '扫描到PC-NetBIOS139')) {
        $rules += [pscustomobject]@{ name = $n; enabled = (Get-FirewallRuleState $n) }
    }

    return OkJson ([pscustomobject]@{
            host        = $env:COMPUTERNAME
            localIp     = (Get-LocalIPv4)
            folder      = $folder
            folderExists = (Test-Path -LiteralPath $folder -PathType Container)
            user        = $userName
            userInfo    = $userInfo
            share       = $shareName
            shareInfo   = $shareInfo
            rules       = @($rules)
            password    = $(if ($pw) { $pw.password } else { '' })
            passwordAt  = $(if ($pw) { $pw.savedAt } else { '' })
        })
}

Register-Route 'POST' '/api/scan/apply' {
    param($ctx)
    $folder = ([string](B $ctx 'folder' 'D:\扫描文件夹')).Trim()
    $shareName = ([string](B $ctx 'share' 'Scan')).Trim()
    $userName = ([string](B $ctx 'user' 'STC')).Trim()
    $password = [string](B $ctx 'password' 'Aa123456')
    $fullName = [string](B $ctx 'fullName' 'ScanToPc')
    $fw = [bool](B $ctx 'firewall' $true)

    if ([string]::IsNullOrWhiteSpace($folder)) { throw '扫描目录不能为空' }
    if ([string]::IsNullOrWhiteSpace($shareName)) { throw '共享名不能为空' }
    if ($userName -notmatch '^[A-Za-z0-9._-]{1,20}$') { throw '用户名只能包含字母数字和 . _ -' }

    $steps = New-Object System.Collections.ArrayList
    function Step([string]$text, [string]$state, [string]$detail = '') {
        [void]$steps.Add([pscustomobject]@{ text = $text; state = $state; detail = $detail })
    }

    # 1. 目录
    try {
        if (-not (Test-Path -LiteralPath $folder -PathType Container)) { New-Item -ItemType Directory -Force -Path $folder | Out-Null }
        Step "扫描目录 $folder" 'ok' '已就绪'
    } catch {
        Step "扫描目录 $folder" 'fail' $_.Exception.Message
        throw "创建扫描目录失败：$($_.Exception.Message)"
    }

    # 2. 本机用户
    $sec = ConvertTo-SecureString $password -AsPlainText -Force
    $existUser = Get-LocalUser -Name $userName -ErrorAction SilentlyContinue
    try {
        if ($null -eq $existUser) {
            New-LocalUser -Name $userName -Password $sec -FullName $fullName -Description '复印机扫描用户' -PasswordNeverExpires -AccountNeverExpires -ErrorAction Stop | Out-Null
            Step "创建本机用户 $userName" 'ok' '新建成功'
        } else {
            Set-LocalUser -Name $userName -Password $sec -ErrorAction Stop
            if (-not $existUser.Enabled) { Enable-LocalUser -Name $userName -ErrorAction SilentlyContinue }
            Set-LocalUser -Name $userName -PasswordNeverExpires $true -ErrorAction SilentlyContinue
            Step "本机用户 $userName" 'ok' '已存在，密码已重置并启用'
        }
    } catch {
        Step "本机用户 $userName" 'fail' $_.Exception.Message
        throw "配置本机用户失败：$($_.Exception.Message)"
    }

    # 2.1 确保账户归属 Users 组（新建或已存在都补一次）
    try {
        $inUsers = $false
        try {
            $pat = '\\' + [regex]::Escape($userName) + '$'
            $inUsers = [bool](@(Get-LocalGroupMember -Group 'Users' -ErrorAction Stop | Where-Object { $_.Name -match $pat }).Count)
        } catch { $inUsers = $false }
        if (-not $inUsers) {
            Add-LocalGroupMember -Group 'Users' -Member $userName -ErrorAction Stop | Out-Null
            Step '用户组 Users' 'ok' "已将 $userName 加入 Users 组"
        } else {
            Step '用户组 Users' 'ok' "$userName 已在 Users 组中"
        }
    } catch {
        Step '用户组 Users' 'warn' $_.Exception.Message
    }

    # 3. 共享
    try {
        $s = Get-SmbShare -Name $shareName -ErrorAction SilentlyContinue
        if ($null -eq $s) {
            New-SmbShare -Name $shareName -Path $folder -Description '复印机扫描落地区' -FullAccess "$env:COMPUTERNAME\$userName", 'Administrators' -ErrorAction Stop | Out-Null
            Step "创建共享 $shareName" 'ok' "$folder"
        } elseif ($s.Path -ne $folder) {
            Step "共享 $shareName" 'warn' "已存在但路径为 $($s.Path)，未改动"
        } else {
            Grant-SmbShareAccess -Name $shareName -AccountName "$env:COMPUTERNAME\$userName" -AccessRight Full -Force -ErrorAction SilentlyContinue | Out-Null
            Step "共享 $shareName" 'ok' '已存在，已补授权'
        }
    } catch {
        Step "创建共享 $shareName" 'fail' $_.Exception.Message
    }

    # 4. NTFS 权限
    try {
        $r = Invoke-Native 'icacls.exe' "`"$folder`" /grant `"${userName}:(OI)(CI)F`"" 60000
        if ($r.code -eq 0) { Step 'NTFS 权限' 'ok' "$userName 完全控制" }
        else { Step 'NTFS 权限' 'warn' (ConvertTo-PlainText ($r.out + ' ' + $r.err)) }
    } catch { Step 'NTFS 权限' 'warn' $_.Exception.Message }

    # 5. 防火墙
    if ($fw) {
        $defs = @(
            @{ n = '扫描到PC-SMB445'; proto = 'TCP'; port = 445 },
            @{ n = '扫描到PC-NetBIOS139'; proto = 'TCP'; port = 139 },
            @{ n = '扫描到PC-NetBIOS137'; proto = 'UDP'; port = 137 },
            @{ n = '扫描到PC-NetBIOS138'; proto = 'UDP'; port = 138 }
        )
        foreach ($d in $defs) {
            try {
                $ex = Get-NetFirewallRule -DisplayName $d.n -ErrorAction SilentlyContinue
                if ($null -eq $ex) {
                    New-NetFirewallRule -DisplayName $d.n -Direction Inbound -Protocol $d.proto -LocalPort $d.port -Action Allow -Profile Any -ErrorAction Stop | Out-Null
                    Step "防火墙 $($d.proto) $($d.port)" 'ok' '已新建入站规则'
                } else {
                    Enable-NetFirewallRule -DisplayName $d.n -ErrorAction SilentlyContinue
                    Step "防火墙 $($d.proto) $($d.port)" 'ok' '规则已存在'
                }
            } catch {
                Step "防火墙 $($d.proto) $($d.port)" 'warn' $_.Exception.Message
            }
        }
    }

    # 6. 密码本
    try {
        Write-DataJson $script:ScanPwdFile ([pscustomobject]@{
                user = $userName; password = $password; folder = $folder; share = $shareName
                savedAt = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'); host = $env:COMPUTERNAME
            })
        Step '密码本' 'ok' '已记录到 data\web\scan_password.json'
    } catch { Step '密码本' 'warn' $_.Exception.Message }

    Write-SrvLog "扫描到PC一键配置完成：$userName @ $folder"
    return OkJson ([pscustomobject]@{
            steps = @($steps)
            host = $env:COMPUTERNAME
            localIp = (Get-LocalIPv4)
            user = $userName
            share = $shareName
            folder = $folder
            unc = "\\$env:COMPUTERNAME\$shareName"
        })
}

Register-Route 'POST' '/api/scan/device/check' {
    param($ctx)
    $ip = ([string](B $ctx 'ip' '')).Trim()
    if ($ip -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { throw '请输入正确的设备 IP' }

    $ports = @()
    foreach ($p in @(80, 443, 445, 9100, 161)) {
        $ok = $false
        try {
            $c = New-Object Net.Sockets.TcpClient
            $ar = $c.BeginConnect($ip, $p, $null, $null)
            $ok = $ar.AsyncWaitHandle.WaitOne(600, $false)
            if ($ok) { try { $c.EndConnect($ar) } catch { $ok = $false } }
            $c.Close()
        } catch { $ok = $false }
        $ports += [pscustomobject]@{ port = $p; open = $ok }
    }

    $title = ''
    if (($ports | Where-Object { $_.port -eq 80 -and $_.open })) {
        try {
            $wc = New-Object Net.WebClient
            $wc.Headers.Add('User-Agent', 'Mozilla/5.0 OpsMaster')
            $html = $wc.DownloadString("http://$ip/")
            if ($html -match '<title[^>]*>([^<]{1,120})</title>') { $title = $matches[1].Trim() }
        } catch { }
    }

    $localIp = Get-LocalIPv4
    $same = Test-Subnet $localIp $ip
    $hostValue = $env:COMPUTERNAME
    if (-not $same) { $hostValue = $localIp }

    return OkJson ([pscustomobject]@{
            ip = $ip; ports = @($ports); title = $title
            localIp = $localIp; sameSubnet = $same
            recommendHost = $hostValue
            webUrl = "http://$ip/"
            reachable = [bool](@($ports | Where-Object { $_.open }).Count -gt 0)
        })
}

Register-Route 'GET' '/api/scan/passwords' {
    param($ctx)
    $pw = Read-DataJson $script:ScanPwdFile $null
    return OkJson ([pscustomobject]@{ item = $pw })
}
