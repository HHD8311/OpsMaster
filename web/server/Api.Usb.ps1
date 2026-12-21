# ═══════════════════════════════════════════════════════════
#  USB 值守 USBSentry · 接口
#  设备台账 / 新设备识别 / 白名单 / 安全移除 / 证书诊断
# ═══════════════════════════════════════════════════════════

$script:UsbHistoryFile = 'usb_history.json'
$script:UsbWhitelistFile = 'usb_whitelist.json'

if (-not ('OpsUsb' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class OpsUsb {
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Locate_DevNodeW(out uint pdnDevInst, string pDeviceID, uint ulFlags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    public static extern int CM_Request_Device_EjectW(uint dnDevInst, out int pVetoType, StringBuilder pszVetoName, uint ulNameLength, uint ulFlags);
    [DllImport("cfgmgr32.dll")]
    public static extern int CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags);
}
"@ -ErrorAction SilentlyContinue
}

function Get-UsbKind([string]$pnpClass, [string]$service, [string]$name) {
    $c = "$pnpClass $service $name".ToLower()
    if ($c -match 'diskdrive|usbstor|storage|mass storage|u盘|移动硬盘') { return '存储' }
    if ($c -match 'keyboard|mouse|hid|input|键|鼠标') { return '输入' }
    if ($c -match 'printer|print|打印') { return '打印' }
    if ($c -match 'image|scanner|camera|扫描|摄像') { return '影像' }
    if ($c -match 'net|wlan|modem|蓝牙|bluetooth') { return '通信' }
    if ($c -match 'smartcard|smart card|读卡') { return '读卡器' }
    if ($c -match 'audio|sound|音频') { return '音频' }
    return '其他'
}

function Get-UsbDiskRows {
    $rows = @()
    try {
        $disks = Get-CimInstance Win32_DiskDrive -ErrorAction Stop | Where-Object { $_.InterfaceType -eq 'USB' }
    } catch { return $rows }
    foreach ($d in $disks) {
        $letters = @()
        try {
            foreach ($p in (Get-CimAssociatedInstance -InputObject $d -ResultClassName Win32_DiskPartition -ErrorAction SilentlyContinue)) {
                foreach ($l in (Get-CimAssociatedInstance -InputObject $p -ResultClassName Win32_LogicalDisk -ErrorAction SilentlyContinue)) {
                    $letters += ($l.DeviceID + ' ')
                }
            }
        } catch { }
        $rows += [pscustomobject]@{
            id           = $d.PNPDeviceID
            name         = $d.Model
            kind         = '存储'
            pnpClass     = 'DiskDrive'
            manufacturer = $d.Manufacturer
            status       = $d.Status
            service      = 'disk'
            serial       = (ConvertTo-PlainText $d.SerialNumber)
            drive        = (ConvertTo-PlainText ($letters -join ''))
            size         = $d.Size
            ejectId      = $d.PNPDeviceID
            ejectLetter  = (ConvertTo-PlainText ($letters -join ''))
        }
    }
    return $rows
}

Register-Route 'GET' '/api/usb/list' {
    param($ctx)
    $white = @(Read-DataJson $script:UsbWhitelistFile @())
    $whiteMap = @{}
    foreach ($w in $white) { $whiteMap[[string]$w.id] = $true }

    $items = @()
    try {
        $entities = Get-CimInstance Win32_PnPEntity -ErrorAction Stop |
            Where-Object { $_.DeviceID -like 'USB\*' -or $_.DeviceID -like 'USBSTOR\*' }
        foreach ($e in $entities) {
            if ($e.DeviceID -like 'USBSTOR\*') { continue }
            if ($e.PNPClass -in @('DiskDrive', 'Volume', 'SCSIAdapter')) { continue }
            $bits = @()
            if ($e.DeviceID -match 'VID_([0-9A-Fa-f]{4})') { $bits += ('VID:' + $matches[1].ToUpper()) }
            if ($e.DeviceID -match 'PID_([0-9A-Fa-f]{4})') { $bits += ('PID:' + $matches[1].ToUpper()) }
            $serial = ''
            $segs = $e.DeviceID.Split('\')
            if ($segs.Count -ge 3) { $serial = $segs[$segs.Count - 1] }
            $items += [pscustomobject]@{
                id           = $e.DeviceID
                name         = $e.Name
                kind         = (Get-UsbKind $e.PNPClass $e.Service $e.Name)
                pnpClass     = $e.PNPClass
                manufacturer = $e.Manufacturer
                status       = $e.Status
                service      = $e.Service
                serial       = $serial
                drive        = ''
                size         = 0
                ejectId      = $e.DeviceID
                ejectLetter  = ''
            }
        }
    } catch {
        throw "枚举 USB 设备失败：$($_.Exception.Message)"
    }
    $items += Get-UsbDiskRows

    # 台账：记录首次/最近接入
    $hadHistory = Test-Path (Join-Path $script:DataDir $script:UsbHistoryFile)
    $hist = @(Read-DataJson $script:UsbHistoryFile @())
    $histMap = @{}
    foreach ($h in $hist) { $histMap[[string]$h.id] = $h }
    $now = Get-Date
    $newIds = @()
    $updated = @()
    foreach ($it in $items) {
        $key = [string]$it.id
        if ($histMap.ContainsKey($key)) {
            $h = $histMap[$key]
            $h.lastSeen = $now.ToString('s')
            $h.name = $it.name
            $h.kind = $it.kind
            $firstSeen = $null
            try { $firstSeen = [datetime]::Parse($h.firstSeen) } catch { }
            $isNew = $false
            if ($hadHistory -and $firstSeen -and ($now - $firstSeen).TotalSeconds -le 20) { $isNew = $true; $newIds += $key }
            $it | Add-Member -NotePropertyName firstSeen -NotePropertyValue $h.firstSeen -Force
            $it | Add-Member -NotePropertyName isNew -NotePropertyValue $isNew -Force
            $updated += $h
        } else {
            $rec = [pscustomobject]@{ id = $key; name = $it.name; kind = $it.kind; serial = $it.serial; firstSeen = $now.ToString('s'); lastSeen = $now.ToString('s') }
            $updated += $rec
            $histMap[$key] = $rec
            if ($hadHistory) { $newIds += $key }
            $it | Add-Member -NotePropertyName firstSeen -NotePropertyValue $rec.firstSeen -Force
            $it | Add-Member -NotePropertyName isNew -NotePropertyValue $true -Force
        }
        $it | Add-Member -NotePropertyName whitelisted -NotePropertyValue ($whiteMap.ContainsKey($key)) -Force
    }
    # 只保留最近 400 条台账
    $newHist = @($updated | Sort-Object { [string]$_.lastSeen } -Descending | Select-Object -First 400)
    try { Write-DataJson $script:UsbHistoryFile $newHist } catch { }

    return OkJson ([pscustomobject]@{
            items   = @($items)
            newIds  = @($newIds)
            total   = @($items).Count
            storage = @($items | Where-Object { $_.kind -eq '存储' }).Count
            unknown = @($items | Where-Object { -not $_.whitelisted }).Count
            scannedAt = $now.ToString('HH:mm:ss')
        })
}

Register-Route 'GET' '/api/usb/history' {
    param($ctx)
    $hist = @(Read-DataJson $script:UsbHistoryFile @())
    return OkJson ([pscustomobject]@{ items = @($hist | Sort-Object { [string]$_.lastSeen } -Descending) })
}

Register-Route 'GET' '/api/usb/whitelist' {
    param($ctx)
    return OkJson ([pscustomobject]@{ items = @(Read-DataJson $script:UsbWhitelistFile @()) })
}

Register-Route 'POST' '/api/usb/whitelist' {
    param($ctx)
    $id = [string](B $ctx 'id' '')
    $name = [string](B $ctx 'name' '')
    $add = [bool](B $ctx 'add' $true)
    if ([string]::IsNullOrWhiteSpace($id)) { throw '缺少设备标识' }
    $list = @(Read-DataJson $script:UsbWhitelistFile @())
    if ($add) {
        if (-not ($list | Where-Object { $_.id -eq $id })) {
            $list += [pscustomobject]@{ id = $id; name = $name; addedAt = (Get-Date).ToString('s') }
        }
    } else {
        $list = @($list | Where-Object { $_.id -ne $id })
    }
    Write-DataJson $script:UsbWhitelistFile @($list)
    return OkJson ([pscustomobject]@{ id = $id; whitelisted = $add; total = @($list).Count })
}

Register-Route 'POST' '/api/usb/eject' {
    param($ctx)
    $id = [string](B $ctx 'id' '')
    $letter = ([string](B $ctx 'letter' '')).Trim().TrimEnd(':').ToUpper()
    if ([string]::IsNullOrWhiteSpace($id) -and [string]::IsNullOrWhiteSpace($letter)) { throw '缺少设备标识' }

    $vetoText = ''
    if ($letter) {
        try {
            $shell = New-Object -ComObject Shell.Application
            $item = $shell.Namespace(17).ParseName("${letter}:")
            if ($null -eq $item) { throw "盘符 ${letter}: 不存在" }
            $item.InvokeVerb('Eject')
            Start-Sleep -Milliseconds 800
            if (-not (Test-Path "${letter}:\")) {
                return OkJson ([pscustomobject]@{ ejected = $true; method = 'shell'; letter = $letter })
            }
        } catch { }
    }

    if ($id) {
        $dn = [uint32]0
        $cr = [OpsUsb]::CM_Locate_DevNodeW([ref]$dn, $id, 0)
        if ($cr -ne 0) { throw "定位设备失败（错误码 $cr），请确认设备仍在线" }
        $veto = 0
        $sb = New-Object Text.StringBuilder 512
        $cr2 = [OpsUsb]::CM_Request_Device_EjectW($dn, [ref]$veto, $sb, 512, 0)
        if ($cr2 -ne 0) {
            $vt = switch ($veto) {
                0 { '无' } 1 { '未知' } 2 { '正在使用' } 3 { '驱动程序' } 4 { '需要重启' }
                5 { '页面文件占用' } 6 { '卷被锁定' } 7 { '挂载数据库' } 8 { '查询移除失败' }
                default { "代码 $veto" }
            }
            $why = $sb.ToString()
            throw "安全移除被阻止：占用类型 $vt $why。请关闭占用该设备的程序后重试，或使用「占用诊断」查看进程。"
        }
        return OkJson ([pscustomobject]@{ ejected = $true; method = 'cfgmgr'; id = $id })
    }
    throw '安全移除未完成：请先关闭占用该设备的程序'
}

Register-Route 'POST' '/api/usb/export' {
    param($ctx)
    $rows = @(B $ctx 'rows' @())
    $sb = New-Object Text.StringBuilder
    [void]$sb.AppendLine('设备名称,类别,VID/PID,序列号,盘符,容量,首次接入,最近接入,状态,白名单')
    foreach ($r in $rows) {
        $line = @(
            $r.name, $r.kind, ($r.vidpid), $r.serial, $r.drive, $r.sizeText, $r.firstSeen, $r.lastSeen, $r.status, $r.whitelisted
        ) -join ','
        [void]$sb.AppendLine($line)
    }
    return OkJson ([pscustomobject]@{ csv = $sb.ToString(); name = "USB台账_$env:COMPUTERNAME_$(Get-Date -Format 'yyyyMMdd_HHmmss').csv" })
}

Register-Route 'GET' '/api/usb/certdiag' {
    param($ctx)
    $items = @()
    $svc = Get-Service SCardSvr -ErrorAction SilentlyContinue
    $items += [pscustomobject]@{
        name = '智能卡服务 SCardSvr'
        state = $(if ($svc -and $svc.Status -eq 'Running') { 'pass' } else { 'warn' })
        note = $(if ($svc) { "$($svc.Status) / 启动类型 $($svc.StartType)" } else { '服务不存在' })
    }
    $prop = Get-Service CertPropSvc -ErrorAction SilentlyContinue
    $items += [pscustomobject]@{
        name = '证书传播服务 CertPropSvc'
        state = $(if ($prop -and $prop.Status -eq 'Running') { 'pass' } else { 'warn' })
        note = $(if ($prop) { "$($prop.Status)" } else { '服务不存在' })
    }
    $readers = @()
    try {
        $readers = @(Get-PnpDevice -Class SmartCardReader -ErrorAction SilentlyContinue)
    } catch { }
    $items += [pscustomobject]@{
        name = '读卡器设备'
        state = $(if ($readers.Count -gt 0) { 'pass' } else { 'warn' })
        note = $(if ($readers.Count -gt 0) { (($readers | ForEach-Object { $_.FriendlyName }) -join ' / ') } else { '未检测到读卡器' })
    }
    $blocked = @()
    try {
        foreach ($p in (Get-PnpDevice -Class SmartCardReader -ErrorAction SilentlyContinue)) {
            if ($p.Status -ne 'OK') { $blocked += "$($p.FriendlyName)（$($p.Status)）" }
        }
    } catch { }
    $items += [pscustomobject]@{
        name = '读卡器状态'
        state = $(if ($blocked.Count -eq 0) { 'pass' } else { 'fail' })
        note = $(if ($blocked.Count -eq 0) { '全部正常' } else { $blocked -join '；' })
    }
    $procs = @()
    foreach ($p in (Get-Process -ErrorAction SilentlyContinue)) {
        if ($p.ProcessName -match 'scard|cert|etoken|safenet|watchdata|feitian|epass|bank|key') {
            $procs += "$($p.ProcessName)($($p.Id))"
        }
    }
    $items += [pscustomobject]@{
        name = '证书相关进程'
        state = 'info'
        note = $(if ($procs.Count -gt 0) { ($procs -join ' / ') } else { '无' })
    }
    return OkJson ([pscustomobject]@{ items = @($items) })
}
