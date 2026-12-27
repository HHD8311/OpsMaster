# ============================================================
#  运维总管 OpsMaster v11.2（目录：运维总管）—— 一键编译脚本
#  十六模块：共享管家 + 智能问答 + 扫描搭档 + 打印雷达 + USB 值守 + 网络管家 + 日志哨兵 + 系统修复 + 驱动备份 + 注册表管理 + 目录管家 + 运行库医生 + 重装方案 + 服务医生 + 磁盘清理 + 电源管理
#  用法：双击同目录下的「编译.bat」，或在本目录执行 powershell -File build.ps1
#
#  源码全部在本工程内（2026-12-21 起不再保留任何上游程序）：
#    src\Shell.cs             外壳（图标栏 / 白色顶栏 / 卡片式首页）
#    src\Fusion.cs            外壳底座（调色板 / 弹窗 / 模块嵌入 / 自检）
#    src\LogView.cs           日志哨兵页
#    src\modules\<模块>\*.cs  九个模块的正式源码，可直接编辑
#    usb.ids                  USB 值守的型号库
#  改完任一处，双击「编译.bat」即可（或等 auto_build.ps1 守护自动重编）。
# ============================================================

param([switch]$NoKill)      # -NoKill：不结束正在运行的 运维总管.exe（自动更新守护 auto_build.ps1 用：它会先等程序自己关闭）

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = Join-Path $root 'src'
$out  = Join-Path $root '运维总管 OpsMaster v11.2.exe'

Write-Host '========================================' -ForegroundColor DarkCyan
Write-Host '  运维总管 OpsMaster v11.2 编译工具' -ForegroundColor Cyan
Write-Host '========================================' -ForegroundColor DarkCyan
Write-Host ''

# 1. 找系统自带的 C# 编译器（.NET Framework 4.x）
$cscList = @(
    'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
    'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
)
$csc = $cscList | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    Write-Host '  [错误] 没找到 csc.exe，本机可能未安装 .NET Framework 4.x' -ForegroundColor Red
    exit 1
}
Write-Host "  编译器：$csc" -ForegroundColor Gray

# 2. 收集源文件（全部在本工程 src 下，按模块目录全量收）
$files = @()
$files += (Join-Path $src 'Fusion.cs')
$files += (Join-Path $src 'Shell.cs')      # 外壳：图标栏 + 顶栏 + 卡片首页
$files += (Join-Path $src 'LogView.cs')     # 第六模块：日志哨兵页
$files += (Join-Path $src 'OpsTools.cs')
    $files += (Join-Path $src 'Ui2.cs')    # 公共运维工具：操作审计 / 任务中心 / 一键体检 / 配置包
$files += (Join-Path $src 'PsEngine.cs')   # 进程内 PowerShell 引擎（不启动 powershell.exe，避开杀软拦截）
$files += (Join-Path $src 'Update2.cs')    # 自动更新 + 关于窗口
foreach ($m in @('share', 'assistant', 'scan', 'printer', 'usb', 'host', 'repair', 'driver', 'registry', 'folder', 'runtime', 'reinstall', 'service', 'diskclean', 'power')) {
    $dir = Join-Path $src ('modules\' + $m)
    if (-not (Test-Path -LiteralPath $dir)) {
        Write-Host ("  [错误] 缺少模块目录：$dir") -ForegroundColor Red
        exit 1
    }
    $files += (Get-ChildItem -LiteralPath $dir -Filter *.cs | Sort-Object Name | ForEach-Object { $_.FullName })
}

foreach ($p in @('app.ico', 'app.manifest', 'modules\scan\engine.js')) {
    if (-not (Test-Path (Join-Path $src $p))) {
        Write-Host "  [错误] 缺少资源文件：$p" -ForegroundColor Red
        exit 1
    }
}

# 3. 结束正在运行的旧程序（否则 exe 被占用，编译会失败）
if (-not $NoKill) {
    Get-Process -Name '运维总管 OpsMaster v11.2','运维总管 OpsMaster v10.9','运维总管 OpsMaster v10.8','运维总管 OpsMaster v10.7','运维总管 OpsMaster v10.6','运维总管 OpsMaster v10.5','运维总管 OpsMaster v10.4','运维总管 OpsMaster v10.3','运维总管 OpsMaster v10.2','运维总管 OpsMaster v10.1','运维总管 OpsMaster v10.0','运维总管 OpsMaster v8.2','运维总管 OpsMaster v8.1','运维总管 OpsMaster v8.0','运维总管 OpsMaster v7.0','运维总管 v4.0','运维总管','SysKit v3.1','SysKit' -ErrorAction SilentlyContinue | ForEach-Object {
        try { $_.Kill(); $_.WaitForExit(2000) } catch { }
    }
}

Write-Host ('  源文件：{0} 个' -f $files.Count) -ForegroundColor Gray

# 2.5 进程内 PowerShell 引擎：引用系统自带的 System.Management.Automation.dll（PowerShell 3.0+，Win8 起标配）
$sma = $null
$smaCandidates = @(
    'C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Management.Automation\v4.0_3.0.0.0__31bf3856ad364e35\System.Management.Automation.dll',
    'C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Management.Automation\v4.0_*__31bf3856ad364e35\System.Management.Automation.dll',
    'C:\Windows\assembly\GAC_MSIL\System.Management.Automation\1.0.0.0__31bf3856ad364e35\System.Management.Automation.dll'
)
foreach ($c in $smaCandidates) {
    $hit = Get-Item -Path $c -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($hit) { $sma = $hit; break }
}
if (-not $sma) {
    Write-Host '  [错误] 没找到 System.Management.Automation.dll（Windows 自带的 PowerShell 引擎），无法编译' -ForegroundColor Red
    Write-Host '         本程序需要 Windows 8 及以上系统（自带 PowerShell 3.0+）' -ForegroundColor Red
    exit 1
}
Write-Host ("  PowerShell 引擎：" + $sma.FullName) -ForegroundColor Gray
Write-Host ''
Write-Host '  正在编译……' -ForegroundColor Yellow

$cargs = @(
    '/nologo',
    '/target:winexe',
    '/codepage:65001',
    '/optimize+',
    '/platform:anycpu',
    '/main:Fusion.Program',
    "/win32icon:$src\app.ico",
    "/win32manifest:$src\app.manifest",
    "/resource:$src\modules\scan\engine.js,engine.js",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.Management.dll',
    '/r:System.ServiceProcess.dll',
    '/r:System.Security.dll',
    '/r:System.Web.Extensions.dll',
    '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll',
    ("/r:" + $sma.FullName),
    "/out:$out"
) + $files

& $csc @cargs
if ($LASTEXITCODE -ne 0) {
    Write-Host ''
    Write-Host "  [失败] 编译未通过，错误码 $LASTEXITCODE" -ForegroundColor Red
    exit 1
}

$item = Get-Item -LiteralPath $out
Write-Host ''
Write-Host '  [成功] 已生成 运维总管 OpsMaster v11.2.exe' -ForegroundColor Green
Write-Host ("    路径：{0}" -f $item.FullName) -ForegroundColor Gray
Write-Host ("    大小：{0:N0} 字节" -f $item.Length) -ForegroundColor Gray
Write-Host ("    时间：{0:yyyy-MM-dd HH:mm:ss}" -f $item.LastWriteTime) -ForegroundColor Gray
Write-Host ''
# 4. 自动同步分发目录：EXE版（只放最新 exe）与 网页版\web（全量镜像），保证三处版本一致
try {
    $distExe = Join-Path $root 'EXE版'
    if (Test-Path -LiteralPath $distExe) {
        Get-ChildItem -LiteralPath $distExe -Filter '运维总管 OpsMaster v*.exe' -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -ne $item.Name } | Remove-Item -Force -ErrorAction SilentlyContinue
        Copy-Item -LiteralPath $out -Destination (Join-Path $distExe $item.Name) -Force
        $uid = Join-Path $root 'usb.ids'
        if (Test-Path -LiteralPath $uid) { Copy-Item -LiteralPath $uid -Destination $distExe -Force }
        Remove-Item -LiteralPath (Join-Path $distExe 'logs\运行标记.txt') -Force -ErrorAction SilentlyContinue
        Write-Host ("  已同步 EXE版：{0}" -f $item.Name) -ForegroundColor DarkGray
    }
    $distWeb = Join-Path $root '网页版\web'
    if (Test-Path -LiteralPath $distWeb) {
        robocopy (Join-Path $root 'web') $distWeb /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
        Write-Host '  已同步 网页版：网页版\web（镜像 web 全量）' -ForegroundColor DarkGray
    }
}
catch { Write-Host ('  [提示] 分发目录同步失败（不影响编译）：' + $_.Exception.Message) -ForegroundColor DarkYellow }
Write-Host ''
exit 0