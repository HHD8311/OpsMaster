# ═══════════════════════════════════════════════════════════
#  目录管家 FolderSteward · 后台任务（由 Worker.ps1 加载）
#  kind：foldersize / foldermigrate / folderrollback / folderscan / folderprofile
# ═══════════════════════════════════════════════════════════

$script:FolderSizeCacheFile = Join-Path $script:DataDir 'folder_sizes.json'
$script:FolderRecordFile = Join-Path $script:DataDir 'folder_records.tsv'
$script:USFKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders'
$script:SFKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders'

function Format-WSize([double]$bytes) {
    if ($bytes -lt 1024) { return ([string][math]::Round($bytes)) + ' B' }
    if ($bytes -lt 1048576) { return ([math]::Round($bytes / 1024, 1)).ToString() + ' KB' }
    if ($bytes -lt 1073741824) { return ([math]::Round($bytes / 1048576, 1)).ToString() + ' MB' }
    return ([math]::Round($bytes / 1073741824, 2)).ToString() + ' GB'
}

function Get-TreeStat([string]$path) {
    $r = [pscustomobject]@{ size = [int64]0; files = 0 }
    if (-not (Test-Path -LiteralPath $path -PathType Container)) { return $r }
    try {
        $m = Get-ChildItem -LiteralPath $path -Recurse -File -Force -ErrorAction SilentlyContinue -Attributes !ReparsePoint |
             Measure-Object -Property Length -Sum
        $r.size = [int64]($m.Sum); $r.files = [int]$m.Count
    } catch { }
    return $r
}

# 快速删除整棵目录（robocopy 空目录镜像 + 多线程，参考 FastCopy；失败再退回 Remove-Item）
function Remove-TreeFast([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return }
    if (-not (Test-Path -LiteralPath $path)) { return }
    $empty = Join-Path $env:TEMP ('opsempty_' + [Guid]::NewGuid().ToString('N'))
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
    } catch { } finally {
        try { Remove-Item -LiteralPath $empty -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    }
    if (Test-Path -LiteralPath $path) {
        try { Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    }
}

function Add-WRecord($r) {
    try {
        $line = $r.time + "`t" + $r.id + "`t" + $r.name + "`t" + $r.from + "`t" + $r.to + "`t" + $r.raw + "`t" +
                $r.mode + "`t" + $(if ($r.junction) { '1' } else { '0' }) + "`t" + $r.status
        [IO.File]::AppendAllText($script:FolderRecordFile, $line + "`r`n", $script:Utf8)
    } catch { }
}

function Update-WRecord($r) {
    try {
        if (-not (Test-Path -LiteralPath $script:FolderRecordFile)) { Add-WRecord $r; return }
        $lines = @([IO.File]::ReadAllLines($script:FolderRecordFile, $script:Utf8))
        $out = New-Object System.Collections.ArrayList
        $done = $false
        foreach ($ln in $lines) {
            $p = $ln -split "`t"
            if (-not $done -and $p.Count -ge 9 -and $p[0] -eq $r.time -and $p[3] -eq $r.from -and $p[4] -eq $r.to) {
                [void]$out.Add($r.time + "`t" + $r.id + "`t" + $r.name + "`t" + $r.from + "`t" + $r.to + "`t" +
                               $r.raw + "`t" + $r.mode + "`t" + $(if ($r.junction) { '1' } else { '0' }) + "`t" + $r.status)
                $done = $true
            } elseif (-not [string]::IsNullOrWhiteSpace($ln)) {
                [void]$out.Add($ln)
            }
        }
        if (-not $done) { [void]$out.Add($r.time + "`t" + $r.id + "`t" + $r.name + "`t" + $r.from + "`t" + $r.to + "`t" + $r.raw + "`t" + $r.mode + "`t" + $(if ($r.junction) { '1' } else { '0' }) + "`t" + $r.status) }
        [IO.File]::WriteAllLines($script:FolderRecordFile, $out.ToArray(), $script:Utf8)
    } catch { }
}

# ── 统计目录大小 ────────────────────────────────────
function Invoke-FolderSize {
    $targets = @($script:Args.targets)
    $cache = @{}
    if (Test-Path -LiteralPath $script:FolderSizeCacheFile) {
        try {
            $o = [IO.File]::ReadAllText($script:FolderSizeCacheFile, $script:Utf8) | ConvertFrom-Json
            foreach ($p in $o.PSObject.Properties) { $cache[$p.Name] = $p.Value }
        } catch { }
    }
    $i = 0
    foreach ($t in $targets) {
        $i++
        $key = [string]$t.key
        $path = [string]$t.path
        Set-Stage ("统计 " + $path) ([int](5 + 90 * ($i - 1) / [Math]::Max($targets.Count, 1)))
        Add-Log ("▶ " + $path) 'step'
        $st = Get-TreeStat $path
        $cache[$key] = [pscustomobject]@{ size = $st.size; files = $st.files; at = (Get-Date).ToString('s') }
        Add-Log ("  " + (Format-WSize $st.size) + " / " + $st.files + " 个文件") 'ok'
        try {
            [IO.File]::WriteAllText($script:FolderSizeCacheFile, (ConvertTo-Json -InputObject $cache -Depth 6 -Compress), $script:Utf8)
        } catch { }
    }
    Complete-Task ([pscustomobject]@{ count = $targets.Count })
}

# ── 迁移用户目录 ────────────────────────────────────
function Invoke-FolderMigrate {
    $a = $script:Args
    $from = [string]$a.from
    $raw = [string]$a.raw
    $fid = [string]$a.id
    $name = [string]$a.name
    $target = [string]$a.target
    $mode = [string]$a.mode
    $verify = [bool]$a.verify
    $restart = [bool]$a.restart
    $merge = [bool]$a.merge

    Add-Log ("迁移 " + $name + "：" + $from + " → " + $target)
    if (-not (Test-Path -LiteralPath $from -PathType Container)) { throw "源目录不存在：$from" }
    if (-not (Test-Path -LiteralPath $target -PathType Container)) { New-Item -ItemType Directory -Force -Path $target | Out-Null }

    $leaf = Split-Path -Path $from.TrimEnd('\') -Leaf
    $dst = Join-Path $target $leaf
    if ($merge -and (Test-Path -LiteralPath $dst -PathType Container)) {
        Add-Log ("合并到已有目录：" + $dst + "（同名文件保留目标已有）")
    } else {
        $n = 1
        while (Test-Path -LiteralPath $dst) { $dst = Join-Path $target ($leaf + '_' + $n); $n++ }
        Add-Log ("目标目录：" + $dst)
    }

    Set-Stage '统计源目录' 3
    $st = Get-TreeStat $from
    Add-Log ("源目录 " + (Format-WSize $st.size) + " / " + $st.files + " 个文件")
    $free = [int64]0
    try { $free = (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($dst))).AvailableFreeSpace } catch { }
    Add-Log ("目标可用空间：" + (Format-WSize $free))
    if ($free -gt 0 -and ($st.size + 67108864) -gt $free) {
        throw ("目标磁盘空间不足：需要 " + (Format-WSize $st.size) + "，可用 " + (Format-WSize $free))
    }

    # 复制（robocopy：保留时间戳、跳过 Junction、可处理长路径）
    Set-Stage '复制文件' 8
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'robocopy.exe'
    $copyArgs = "`"$from`" `"$dst`" /E /COPY:DAT /DCOPY:T /XJ /R:1 /W:1 /MT:32 /NFL /NDL /NP /NJH /NJS"
    if ($merge) { $copyArgs += ' /XC /XN /XO' }   # 合并模式：已存在的同名文件一律保留目标那份
    $psi.Arguments = $copyArgs
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    while (-not $p.HasExited) {
        Start-Sleep -Milliseconds 900
        $cur = Get-TreeStat $dst
        $pct = 8 + [int](57 * $cur.size / [Math]::Max($st.size, 1))
        if ($pct -gt 65) { $pct = 65 }
        Set-Stage ("复制中 " + (Format-WSize $cur.size) + " / " + (Format-WSize $st.size)) $pct
    }
    $p.WaitForExit()
    $code = $p.ExitCode
    $errText = $p.StandardError.ReadToEnd()
    Add-Log ("robocopy 返回码 " + $code) $(if ($code -le 7) { 'ok' } else { 'warn' })
    if ($code -gt 7) { throw ("复制失败（robocopy " + $code + "）" + $errText) }
    $dstStat = Get-TreeStat $dst
    Add-Log ("复制完成：" + (Format-WSize $dstStat.size) + " / " + $dstStat.files + " 个文件")

    if ($verify) {
        Set-Stage '校验' 68
        if ($merge) {
            # 合并模式：目标里本来就有别的文件，同名文件也刻意保留，所以不做数量/字节的严格比对
            Add-Log ("合并模式：目标现有 " + $dstStat.files + " 个文件 / " + (Format-WSize $dstStat.size) + "，已跳过严格比对") 'warn'
        } elseif ($dstStat.files -ne $st.files -or $dstStat.size -ne $st.size) {
            throw ("校验不一致：源 " + $st.files + " 个/" + (Format-WSize $st.size) +
                   "，目标 " + $dstStat.files + " 个/" + (Format-WSize $dstStat.size) + "（未做任何改动）")
        } else {
            Add-Log '校验通过（文件数与字节数一致）' 'ok'
        }
    }

    # 注册表重定向
    if ($mode -eq 'registry' -or $mode -eq 'both') {
        if ([string]::IsNullOrWhiteSpace($fid)) {
            Add-Log '该目录没有对应注册表项，跳过注册表写入' 'warn'
        } else {
            Set-Stage '写入注册表' 75
            try {
                Set-ItemProperty -Path $script:USFKey -Name $fid -Value $dst -ErrorAction Stop
            } catch {
                New-ItemProperty -Path $script:USFKey -Name $fid -Value $dst -PropertyType ExpandString -Force -ErrorAction SilentlyContinue | Out-Null
            }
            try { Set-ItemProperty -Path $script:SFKey -Name $fid -Value $dst -ErrorAction SilentlyContinue } catch { }
            Add-Log ("已写入 User Shell Folders：" + $fid + " → " + $dst) 'ok'
        }
    }

    # 旧目录处理 / Junction
    $junction = $false
    if ($mode -eq 'junction' -or $mode -eq 'both') {
        Set-Stage '清理原位置' 82
        Remove-TreeFast $from
        if (-not (Test-Path -LiteralPath $from)) {
            Set-Stage '创建 Junction' 88
            $jr = Invoke-Capture 'cmd.exe' ("/c mklink /J `"$from`" `"$dst`"") 30000
            if ($jr.code -eq 0 -and (Test-Path -LiteralPath $from)) {
                $junction = $true
                Add-Log ("已创建 Junction：" + $from + " → " + $dst) 'ok'
            } else {
                Add-Log ("创建 Junction 失败：" + $jr.text) 'warn'
            }
        } else {
            Add-Log '原位置仍有文件被占用，未创建 Junction（数据已在新位置）' 'warn'
        }
    } else {
        Set-Stage '清理原位置' 85
        Remove-TreeFast $from
    }

    $rec = [pscustomobject]@{
        time = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        id = $fid; name = $name; from = $from; to = $dst; raw = $raw
        mode = $mode; junction = $junction; status = '已迁移'
    }
    Add-WRecord $rec
    Add-Log ("已写入迁移记录，可在迁移记录里回滚") 

    if ($restart) {
        Set-Stage '重启资源管理器' 94
        try {
            Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 800
            Start-Process 'explorer.exe'
            Add-Log '资源管理器已重启' 'ok'
        } catch { Add-Log ("重启资源管理器失败：" + $_.Exception.Message) 'warn' }
        Start-Sleep -Milliseconds 600
    }

    Complete-Task ([pscustomobject]@{
        name = $name; from = $from; to = $dst; size = $dstStat.size; files = $dstStat.files
        junction = $junction; mode = $mode
    })
}

# ── 回滚 ────────────────────────────────────────────
function Invoke-FolderRollback {
    $r = $script:Args
    $from = [string]$r.from; $to = [string]$r.to
    Add-Log ("回滚 " + $r.name + "：" + $to + " → " + $from)
    if (-not (Test-Path -LiteralPath $to -PathType Container)) { throw "新位置已不存在：$to" }

    Set-Stage '清理原位置' 5
    if ($r.junction) {
        $it = Get-Item -LiteralPath $from -Force -ErrorAction SilentlyContinue
        if ($it -and (($it.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)) {
            try { [IO.Directory]::Delete($from, $false); Add-Log '已删除 Junction' 'ok' } catch { Add-Log ('删除 Junction 失败：' + $_.Exception.Message) 'warn' }
        }
    }

    Set-Stage '复制回原位置' 10
    $srcStat = Get-TreeStat $to
    $psi2 = New-Object System.Diagnostics.ProcessStartInfo
    $psi2.FileName = 'robocopy.exe'
    $psi2.Arguments = "`"$to`" `"$from`" /E /COPY:DAT /DCOPY:T /XJ /R:1 /W:1 /MT:32 /NFL /NDL /NP /NJH /NJS"
    $psi2.UseShellExecute = $false
    $psi2.CreateNoWindow = $true
    $psi2.RedirectStandardOutput = $true
    $psi2.RedirectStandardError = $true
    $p2 = [System.Diagnostics.Process]::Start($psi2)
    while (-not $p2.HasExited) {
        Start-Sleep -Milliseconds 900
        $cur2 = Get-TreeStat $from
        $pct2 = 10 + [int](55 * $cur2.size / [Math]::Max($srcStat.size, 1))
        if ($pct2 -gt 65) { $pct2 = 65 }
        Set-Stage ("还原中 " + (Format-WSize $cur2.size) + " / " + (Format-WSize $srcStat.size)) $pct2
    }
    $p2.WaitForExit()
    $code2 = $p2.ExitCode
    $err2 = $p2.StandardError.ReadToEnd()
    Add-Log ("robocopy 返回码 " + $code2) $(if ($code2 -le 7) { 'ok' } else { 'warn' })
    if ($code2 -gt 7) { throw ("还原复制失败（robocopy " + $code2 + "）" + $err2) }

    # 复制后先核对，确认数据已经在原位置，才能删除新位置
    Set-Stage '核对还原结果' 68
    $backStat = Get-TreeStat $from
    if ($backStat.files -lt $srcStat.files -or $backStat.size -lt $srcStat.size) {
        throw ("还原不完整：源 " + $srcStat.files + " 个/" + (Format-WSize $srcStat.size) +
               "，原位置 " + $backStat.files + " 个/" + (Format-WSize $backStat.size) + "（新位置保留未删）")
    }
    Add-Log ("还原完成：" + (Format-WSize $backStat.size) + " / " + $backStat.files + " 个文件") 'ok'

    Set-Stage '还原注册表' 75
    if (-not [string]::IsNullOrWhiteSpace($r.id) -and -not [string]::IsNullOrWhiteSpace($r.raw)) {
        try {
            Set-ItemProperty -Path $script:USFKey -Name $r.id -Value $r.raw -ErrorAction Stop
            try { Set-ItemProperty -Path $script:SFKey -Name $r.id -Value $r.raw -ErrorAction SilentlyContinue } catch { }
            Add-Log ("注册表已还原：" + $r.id + " → " + $r.raw) 'ok'
        } catch { Add-Log ("还原注册表失败：" + $_.Exception.Message) 'warn' }
    }

    Set-Stage '删除新位置' 88
    Remove-TreeFast $to

    # 任务参数是 JSON 反序列化对象，直接赋新值可能不可写，这里重建一条记录再回写
    $rec2 = [pscustomobject]@{
        time = [string]$r.time; id = [string]$r.id; name = [string]$r.name
        from = [string]$r.from; to = [string]$r.to; raw = [string]$r.raw
        mode = [string]$r.mode; junction = [bool]$r.junction; status = '已回滚'
    }
    Update-WRecord $rec2

    Set-Stage '重启资源管理器' 95
    try {
        Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 800
        Start-Process 'explorer.exe'
    } catch { }

    Complete-Task ([pscustomobject]@{ name = $r.name; from = $from; to = $to })
}

# ── 大文件扫描 ──────────────────────────────────────
function Invoke-FolderScan {
    $path = [string]$script:Args.path
    $minMB = [int]$script:Args.minMB
    if ($minMB -lt 1) { $minMB = 1 }
    $min = [int64]$minMB * 1048576
    Add-Log ("扫描 " + $path + "（≥ " + $minMB + " MB）")
    Set-Stage '扫描中（目录较大时会久一点）' 10
    $list = @(Get-ChildItem -LiteralPath $path -Recurse -File -Force -ErrorAction SilentlyContinue -Attributes !ReparsePoint |
              Where-Object { $_.Length -ge $min } | Sort-Object Length -Descending | Select-Object -First 300)
    $items = @()
    $total = [int64]0
    foreach ($f in $list) {
        $total += $f.Length
        $items += [pscustomobject]@{ path = $f.FullName; size = $f.Length; modified = $f.LastWriteTime.ToString('s') }
    }
    Add-Log ("找到 " + $items.Count + " 个文件，合计 " + (Format-WSize $total)) 'ok'
    Set-Stage '完成' 95
    Complete-Task ([pscustomobject]@{ items = @($items); count = $items.Count; total = $total; path = $path })
}

# ── 应用数据 / 用户配置目录：删除 ────────────────────
# 删除前安全校验：不允许删盘符根、用户目录根本身、系统目录
function Test-WSafeDeletePath([string]$path) {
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

function Remove-DirByMode([string]$path, [string]$mode) {
    if ($mode -eq 'recycle') {
        try {
            Add-Type -AssemblyName Microsoft.VisualBasic
            [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($path, 'OnlyErrorDialogs', 'SendToRecycleBin')
        } catch {
            Add-Log ("移入回收站失败（" + $_.Exception.Message + "），改为直接删除") 'warn'
            Remove-TreeFast $path
        }
    } else {
        Remove-TreeFast $path
    }
}

function Invoke-FolderAppDelete {
    $items = @($script:Args.items)
    $mode = [string]$script:Args.mode
    if ($mode -ne 'recycle') { $mode = 'permanent' }
    Add-Log ("删除应用数据：" + $items.Count + " 项，方式=" + $mode)
    $ok = 0; $fails = @(); $freed = [int64]0; $i = 0
    foreach ($it in $items) {
        $i++
        $path = ([string]$it.path).TrimEnd('\')
        $name = [string]$it.name
        if ([string]::IsNullOrWhiteSpace($name)) { $name = Split-Path -Path $path -Leaf }
        Set-Stage ("删除 " + $name) ([int](5 + 90 * ($i - 1) / [Math]::Max($items.Count, 1)))
        Add-Log ("▶ " + $name + "：" + $path) 'step'
        if (-not (Test-Path -LiteralPath $path)) { Add-Log '目录已不存在，跳过' 'warn'; $ok++; continue }
        if (-not (Test-WSafeDeletePath $path)) { Add-Log '出于安全考虑，不允许删除该位置' 'error'; $fails += ($name + "：不允许删除"); continue }

        $size = (Get-TreeStat $path).size
        $isLink = $false
        try {
            $gi = Get-Item -LiteralPath $path -Force -ErrorAction Stop
            $isLink = (($gi.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0)
            if ($isLink) {
                $t = @($gi.Target)
                try { [IO.Directory]::Delete($path, $false) } catch { }
                if ($t.Count -gt 0 -and $t[0] -and (Test-Path -LiteralPath ([string]$t[0]) -PathType Container)) {
                    $real = ([string]$t[0]).TrimEnd('\')
                    Add-Log ("Junction 已拆，继续删除真实数据：" + $real) 'info'
                    if (Test-WSafeDeletePath $real) { $path = $real } else { $ok++; $freed += $size; continue }
                } else {
                    Add-Log '已移除 Junction 链接（数据目录不存在）' 'ok'
                    $ok++; $freed += $size; continue
                }
            }
        } catch { }

        Remove-DirByMode $path $mode
        if (Test-Path -LiteralPath $path) {
            Add-Log ("删除未完成（部分文件被占用）：" + $path) 'error'
            $fails += ($name + "：部分文件被占用")
        } else {
            $ok++
            $freed += $size
            Add-Log ("已删除，释放 " + (Format-WSize $size)) 'ok'
        }
    }
    Set-Stage '完成' 96
    Complete-Task ([pscustomobject]@{
        total = $items.Count; success = $ok; failed = @($fails).Count
        freed = $freed; freedText = (Format-WSize $freed); fails = @($fails); mode = $mode
    })
}

function Invoke-FolderProfileDelete {
    $sid = [string]$script:Args.sid
    $profile = ([string]$script:Args.profile).TrimEnd('\')
    $mode = [string]$script:Args.mode
    $removeReg = [bool]$script:Args.removeReg
    if ($mode -ne 'recycle') { $mode = 'permanent' }
    Add-Log ("删除用户配置目录：" + $profile + "，方式=" + $mode)
    if (-not (Test-Path -LiteralPath $profile -PathType Container)) { throw "配置目录不存在：$profile" }
    if (-not (Test-WSafeDeletePath $profile)) { throw '出于安全考虑，不允许删除该位置' }
    try {
        $fs = [IO.File]::Open((Join-Path $profile 'NTUSER.DAT'), 'Open', 'Read', 'None')
        $fs.Close()
    } catch { throw '该用户仍处于登录状态（NTUSER.DAT 被占用），请先注销该用户' }

    Set-Stage '统计目录大小' 8
    $size = (Get-TreeStat $profile).size
    Add-Log ("目录大小：" + (Format-WSize $size))

    Set-Stage '删除目录' 25
    Remove-DirByMode $profile $mode
    if (Test-Path -LiteralPath $profile) {
        throw '部分文件被占用，未能删除（注销该用户或重启后重试）'
    }
    Add-Log ("已删除配置目录，释放 " + (Format-WSize $size)) 'ok'

    if ($removeReg) {
        Set-Stage '清理注册表残留' 88
        $k = "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$sid"
        try {
            if (Test-Path $k) {
                Remove-Item -LiteralPath $k -Recurse -Force -ErrorAction Stop
                Add-Log ("已清理 ProfileList 残留：" + $sid) 'ok'
            }
        } catch {
            Add-Log ("清理注册表残留失败（不影响目录删除）：" + $_.Exception.Message) 'warn'
        }
    }

    Set-Stage '完成' 96
    Complete-Task ([pscustomobject]@{
        sid = $sid; profile = $profile; size = $size; sizeText = (Format-WSize $size)
        mode = $mode; removeReg = $removeReg
    })
}

# ── 整份 Profile 迁移 ────────────────────────────────
function Invoke-FolderProfile {
    $sid = [string]$script:Args.sid
    $profile = [string]$script:Args.profile
    $target = [string]$script:Args.target
    Add-Log ("整份用户配置迁移：" + $profile + " → " + $target)
    if (-not (Test-Path -LiteralPath $profile -PathType Container)) { throw "配置目录不存在：$profile" }

    $leaf = Split-Path -Path $profile.TrimEnd('\') -Leaf
    $dst = Join-Path $target $leaf
    $n = 1
    while (Test-Path -LiteralPath $dst) { $dst = Join-Path $target ($leaf + '_' + $n); $n++ }

    Set-Stage '复制用户配置（robocopy /COPYALL）' 8
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'robocopy.exe'
    $psi.Arguments = "`"$profile`" `"$dst`" /E /COPYALL /DCOPY:T /XJ /R:1 /W:1 /MT:32 /NFL /NDL /NP /NJH /NJS"
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $ticks = 0
    while (-not $p.HasExited) {
        Start-Sleep -Milliseconds 1500
        $ticks++
        $pct = 8 + $ticks
        if ($pct -gt 88) { $pct = 88 }
        Set-Stage ("复制中…（已 " + ($ticks * 2) + " 秒）") $pct
    }
    $p.WaitForExit()
    $code = $p.ExitCode
    $errText = $p.StandardError.ReadToEnd()
    Add-Log ("robocopy 返回码 " + $code) $(if ($code -le 7) { 'ok' } else { 'warn' })
    if ($code -gt 7) { throw ("复制失败（robocopy " + $code + "）" + $errText) }

    Set-Stage '修改 ProfileImagePath' 92
    $k = "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\$sid"
    if (-not (Test-Path $k)) { throw '注册表里找不到该用户的配置项' }
    Set-ItemProperty -Path $k -Name ProfileImagePath -Value $dst -ErrorAction Stop
    Add-Log ("ProfileImagePath → " + $dst) 'ok'
    Add-Log ("原配置目录保留：" + $profile + "（确认无误后可手工删除）")

    Complete-Task ([pscustomobject]@{ sid = $sid; from = $profile; to = $dst })
}
