# ═══════════════════════════════════════════════════════════
#  注册表管理 RegMaster · 接口
#  浏览 / 值编辑 / 新建删除 / 搜索 / 导入导出（写前自动备份）
# ═══════════════════════════════════════════════════════════

$script:RegBackupDir = Join-Path $script:DataDir 'regbackup'
if (-not (Test-Path $script:RegBackupDir)) { New-Item -ItemType Directory -Force -Path $script:RegBackupDir | Out-Null }

# v10.6：PowerShell 默认只挂载 HKLM: / HKCU: 两个驱动器，HKCR: / HKU: / HKCC: 并不存在，
#        所以选这几个根键时 Test-Path 恒为 False，会误报「注册表项不存在」。这里补齐挂载。
foreach ($rd in @(@('HKCR', 'HKEY_CLASSES_ROOT'), @('HKU', 'HKEY_USERS'), @('HKCC', 'HKEY_CURRENT_CONFIG'))) {
    try {
        if (-not (Get-PSDrive -Name $rd[0] -ErrorAction SilentlyContinue)) {
            New-PSDrive -Name $rd[0] -PSProvider Registry -Root $rd[1] -Scope Global -ErrorAction Stop | Out-Null
        }
    } catch {
        Write-SrvLog "挂载注册表根键 $($rd[0]) 失败：$($_.Exception.Message)" 'WARN'
    }
}

function ConvertTo-ProviderPath([string]$p) {
    if ([string]::IsNullOrWhiteSpace($p)) { return 'HKLM:' }
    $t = $p.Trim()
    $t = $t -replace '^HKEY_LOCAL_MACHINE', 'HKLM' -replace '^HKEY_CURRENT_USER', 'HKCU' -replace '^HKEY_CLASSES_ROOT', 'HKCR' -replace '^HKEY_USERS', 'HKU' -replace '^HKEY_CURRENT_CONFIG', 'HKCC'
    $t = $t -replace '^(HKLM|HKCU|HKCR|HKU|HKCC):', '$1'
    if ($t -match '^(HKLM|HKCU|HKCR|HKU|HKCC)\\?(.*)$') {
        $rest = $matches[2].Trim('\')
        if ($rest -eq '') { return $matches[1] + ':' }          # 根键统一成 HKCU: 形式（带反斜杠在部分根键上 Test-Path 会失败）
        return $matches[1] + ':\' + $rest
    }
    throw "注册表路径不合法：$p（应以 HKLM / HKCU / HKCR / HKU / HKCC 开头）"
}

function ConvertTo-RegPath([string]$providerPath) {
    $t = $providerPath
    $t = $t -replace '^HKEY_LOCAL_MACHINE', 'HKLM' -replace '^HKEY_CURRENT_USER', 'HKCU' -replace '^HKEY_CLASSES_ROOT', 'HKCR' -replace '^HKEY_USERS', 'HKU' -replace '^HKEY_CURRENT_CONFIG', 'HKCC'
    return ($t -replace '^([A-Z]+):', '$1')
}

function Backup-RegKey([string]$providerPath, [string]$reason) {
    try {
        $regPath = ConvertTo-RegPath $providerPath
        $name = 'reg_' + (Get-Date -Format 'yyyyMMdd_HHmmss_fff') + '.reg'
        $file = Join-Path $script:RegBackupDir $name
        $r = Invoke-Native 'reg.exe' "export `"$regPath`" `"$file`" /y" 30000
        if ($r.code -ne 0) { Write-SrvLog "注册表备份失败 $regPath：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" 'WARN'; return $null }
        Write-SrvLog "注册表备份 $regPath -> $name（$reason）"
        return $name
    } catch {
        Write-SrvLog "注册表备份异常：$($_.Exception.Message)" 'WARN'
        return $null
    }
}

function ConvertFrom-RegValue($value, [string]$kind) {
    if ($null -eq $value) { return '' }
    if ($kind -eq 'Binary') {
        if ($value -is [byte[]]) { return (($value | ForEach-Object { $_.ToString('X2') }) -join ' ') }
        return [string]$value
    }
    if ($value -is [array]) { return ($value -join ' | ') }
    return [string]$value
}

Register-Route 'GET' '/api/reg/keys' {
    param($ctx)
    $raw = Q $ctx 'path' 'HKLM:\'
    $pp = ConvertTo-ProviderPath $raw
    if (-not (Test-Path -LiteralPath $pp)) { throw "注册表项不存在：$pp" }

    $subkeys = @()
    try {
        foreach ($k in (Get-ChildItem -LiteralPath $pp -ErrorAction SilentlyContinue)) {
            # path 统一成 HKxx:\Sub 形式，前端地址栏和“上一级/子项点击”都用它，避免出现 HKCU 这种不带冒号的写法
            $subkeys += [pscustomobject]@{ name = $k.PSChildName; path = (ConvertTo-ProviderPath $k.Name); hasChildren = $false }
        }
    } catch { }

    $values = @()
    try {
        $item = Get-Item -LiteralPath $pp -ErrorAction Stop
        foreach ($n in $item.GetValueNames()) {
            $kind = 'String'
            $v = $null
            try { $kind = $item.GetValueKind($n).ToString() } catch { }
            try { $v = $item.GetValue($n) } catch { }
            $values += [pscustomobject]@{
                name = $(if ($n -eq '') { '(默认)' } else { $n })
                rawName = $n
                type = $kind
                data = (ConvertFrom-RegValue $v $kind)
                size = $(if ($v -is [byte[]]) { $v.Length } else { ([string]$v).Length })
            }
        }
    } catch { }

    # 展示用路径：根键 HKCU:\ ；子项 HKCU:\Software
    $dispPath = $pp
    if ($pp -match '^[A-Z]+:$') { $dispPath = $pp + '\' }
    $parent = $null
    if ($dispPath -match '^([A-Z]+):\\(.+)$') {
        $rest = $matches[2].TrimEnd('\')
        if ($rest -eq '') { $parent = $null }
        elseif ($rest.Contains('\')) { $parent = $matches[1] + ':\' + $rest.Substring(0, $rest.LastIndexOf('\')) }
        else { $parent = $matches[1] + ':\' }
    }

    return OkJson ([pscustomobject]@{
            path = $dispPath; display = $pp; parent = $parent
            subkeys = @($subkeys); values = @($values)
            valueCount = @($values).Count; subkeyCount = @($subkeys).Count
        })
}

Register-Route 'GET' '/api/reg/roots' {
    param($ctx)
    $roots = @(
        [pscustomobject]@{ name = 'HKEY_LOCAL_MACHINE'; short = 'HKLM'; path = 'HKLM:\' },
        [pscustomobject]@{ name = 'HKEY_CURRENT_USER'; short = 'HKCU'; path = 'HKCU:\' },
        [pscustomobject]@{ name = 'HKEY_CLASSES_ROOT'; short = 'HKCR'; path = 'HKCR:\' },
        [pscustomobject]@{ name = 'HKEY_USERS'; short = 'HKU'; path = 'HKU:\' },
        [pscustomobject]@{ name = 'HKEY_CURRENT_CONFIG'; short = 'HKCC'; path = 'HKCC:\' }
    )
    return OkJson ([pscustomobject]@{ items = @($roots) })
}

Register-Route 'POST' '/api/reg/newkey' {
    param($ctx)
    $path = [string](B $ctx 'path' '')
    $name = ([string](B $ctx 'name' '')).Trim()
    if ([string]::IsNullOrWhiteSpace($name)) { throw '子项名称不能为空' }
    $pp = ConvertTo-ProviderPath $path
    $target = Join-Path $pp $name
    if (Test-Path -LiteralPath $target) { throw "子项已存在：$name" }
    $backup = Backup-RegKey $pp '新建子项'
    New-Item -Path $target -Force -ErrorAction Stop | Out-Null
    return OkJson ([pscustomobject]@{ path = (ConvertTo-ProviderPath $target); backup = $backup })
}

Register-Route 'POST' '/api/reg/setvalue' {
    param($ctx)
    $path = [string](B $ctx 'path' '')
    $name = [string](B $ctx 'name' '')
    $type = [string](B $ctx 'type' 'String')
    $data = [string](B $ctx 'data' '')
    $pp = ConvertTo-ProviderPath $path
    if (-not (Test-Path -LiteralPath $pp)) { throw "注册表项不存在：$path" }
    if ($name -eq '(默认)') { $name = '' }

    $map = @{ 'String' = 'String'; 'ExpandString' = 'ExpandString'; 'DWord' = 'DWord'; 'QWord' = 'QWord'; 'Binary' = 'Binary'; 'MultiString' = 'MultiString' }
    if (-not $map.ContainsKey($type)) { throw "不支持的值类型：$type" }

    $backup = Backup-RegKey $pp '写入值'
    $value = $null
    switch ($type) {
        'DWord' { $value = [uint32]$data }
        'QWord' { $value = [uint64]$data }
        'Binary' {
            $hex = ($data -replace '[^0-9A-Fa-f]', '')
            if ($hex.Length % 2 -ne 0) { throw '二进制数据必须是偶数个十六进制字符' }
            $bytes = New-Object byte[] ($hex.Length / 2)
            for ($i = 0; $i -lt $bytes.Length; $i++) { $bytes[$i] = [Convert]::ToByte($hex.Substring($i * 2, 2), 16) }
            $value = $bytes
        }
        'MultiString' { $value = @($data -split "`r?`n") }
        default { $value = $data }
    }
    New-ItemProperty -LiteralPath $pp -Name $name -Value $value -PropertyType $map[$type] -Force -ErrorAction Stop | Out-Null
    return OkJson ([pscustomobject]@{ path = (ConvertTo-ProviderPath $pp); name = $(if ($name -eq '') { '(默认)' } else { $name }); type = $type; backup = $backup })
}

Register-Route 'POST' '/api/reg/delvalue' {
    param($ctx)
    $path = [string](B $ctx 'path' '')
    $name = [string](B $ctx 'name' '')
    $pp = ConvertTo-ProviderPath $path
    if ($name -eq '(默认)') { $name = '' }
    $backup = Backup-RegKey $pp '删除值'
    if ($name -eq '') {
        Remove-ItemProperty -LiteralPath $pp -Name '(default)' -ErrorAction SilentlyContinue
        try { $k = Get-Item -LiteralPath $pp; $k.SetValue('', $null) } catch { }
    } else {
        Remove-ItemProperty -LiteralPath $pp -Name $name -ErrorAction Stop
    }
    return OkJson ([pscustomobject]@{ removed = $true; backup = $backup })
}

Register-Route 'POST' '/api/reg/delkey' {
    param($ctx)
    $path = [string](B $ctx 'path' '')
    $pp = ConvertTo-ProviderPath $path
    if ($pp -match '^[A-Z]+:\\?$') { throw '不允许删除根键' }
    if (-not (Test-Path -LiteralPath $pp)) { throw "注册表项不存在：$path" }
    $backup = Backup-RegKey $pp '删除子项'
    Remove-Item -LiteralPath $pp -Recurse -Force -ErrorAction Stop
    return OkJson ([pscustomobject]@{ removed = $true; path = (ConvertTo-ProviderPath $pp); backup = $backup })
}

Register-Route 'GET' '/api/reg/search' {
    param($ctx)
    $root = Q $ctx 'path' 'HKLM:\'
    $q = [string](Q $ctx 'q' '')
    $mode = [string](Q $ctx 'mode' 'name')
    if ([string]::IsNullOrWhiteSpace($q)) { throw '请输入搜索关键字' }
    $pp = ConvertTo-ProviderPath $root
    if (-not (Test-Path -LiteralPath $pp)) { throw "注册表项不存在：$root" }

    $results = @()
    $limit = 200
    $sw = [Diagnostics.Stopwatch]::StartNew()
    # 广度优先：先匹配当前层，保证常见目标能快速命中
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($pp)
    while ($queue.Count -gt 0) {
        if ($results.Count -ge $limit -or $sw.ElapsedMilliseconds -gt 6000) { break }
        $cur = $queue.Dequeue()
        try {
            $item = Get-Item -LiteralPath $cur -ErrorAction Stop
        } catch { continue }

        if ($mode -eq 'name' -or $mode -eq 'all') {
            if ($item.PSChildName -like "*$q*") {
                $results += [pscustomobject]@{ type = 'key'; path = (ConvertTo-ProviderPath $item.Name); name = $item.PSChildName; data = '' }
            }
        }
        if ($mode -eq 'value' -or $mode -eq 'data' -or $mode -eq 'all') {
            try {
                foreach ($n in $item.GetValueNames()) {
                    if ($results.Count -ge $limit) { break }
                    $val = ''
                    try { $val = ConvertFrom-RegValue $item.GetValue($n) $item.GetValueKind($n).ToString() } catch { }
                    if ($mode -eq 'value' -or $mode -eq 'all') {
                        if ($n -like "*$q*") { $results += [pscustomobject]@{ type = 'value'; path = (ConvertTo-ProviderPath $item.Name); name = $(if ($n -eq '') { '(默认)' } else { $n }); data = $val } }
                    } elseif ($mode -eq 'data' -and $val -like "*$q*") {
                        $results += [pscustomobject]@{ type = 'value'; path = (ConvertTo-ProviderPath $item.Name); name = $(if ($n -eq '') { '(默认)' } else { $n }); data = $val }
                    }
                }
            } catch { }
        }

        try {
            foreach ($k in (Get-ChildItem -LiteralPath $cur -ErrorAction SilentlyContinue)) { $queue.Enqueue($k.PSPath) }
        } catch { }
    }
    $sw.Stop()
    return OkJson ([pscustomobject]@{
            items = @($results); count = @($results).Count; limited = ($results.Count -ge $limit)
            elapsed = [int]$sw.ElapsedMilliseconds
        })
}

Register-Route 'GET' '/api/reg/backups' {
    param($ctx)
    $items = @()
    foreach ($f in (Get-ChildItem $script:RegBackupDir -Filter '*.reg' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 40)) {
        $items += [pscustomobject]@{ name = $f.Name; path = $f.FullName; size = $f.Length; time = $f.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss') }
    }
    return OkJson ([pscustomobject]@{ items = @($items); dir = $script:RegBackupDir })
}

Register-Route 'POST' '/api/reg/export' {
    param($ctx)
    $path = [string](B $ctx 'path' '')
    $pp = ConvertTo-ProviderPath $path
    if (-not (Test-Path -LiteralPath $pp)) { throw "注册表项不存在：$path" }
    $name = 'reg_' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.reg'
    $file = Join-Path $script:RegBackupDir $name
    $r = Invoke-Native 'reg.exe' "export `"$(ConvertTo-RegPath $pp)`" `"$file`" /y" 60000
    if ($r.code -ne 0) { throw "导出失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    return OkJson ([pscustomobject]@{ file = $file; name = $name })
}

Register-Route 'POST' '/api/reg/import' {
    param($ctx)
    $file = ([string](B $ctx 'file' '')).Trim()
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "文件不存在：$file" }
    if ([IO.Path]::GetExtension($file).ToLower() -ne '.reg') { throw '只支持 .reg 文件' }
    $r = Invoke-Native 'reg.exe' "import `"$file`"" 120000
    if ($r.code -ne 0) { throw "导入失败：$(ConvertTo-PlainText ($r.out + ' ' + $r.err))" }
    return OkJson ([pscustomobject]@{ imported = $true; file = $file; output = (ConvertTo-PlainText $r.out) })
}
