# ============================================================
#  运维总管 —— 关闭自动更新（由「关闭自动更新.bat」调用）
#    1) 结束后台的 auto_build.ps1 守护进程
#    2) 删除「启动」文件夹里的开机自启项
#  以后想重新开启：双击「启动自动更新.vbs」，并把「启动自动更新.vbs」再复制一份到
#  「启动」文件夹（shell:startup）即可。
# ============================================================

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$pidFile = Join-Path $root 'logs\.auto_build.pid'

# 1) 结束守护进程（先按 pid 文件，再兜底按命令行匹配）
if (Test-Path -LiteralPath $pidFile) {
    $idText = (Get-Content -LiteralPath $pidFile -ErrorAction SilentlyContinue | Select-Object -First 1)
    if ($idText) {
        $procId = 0
        if ([int]::TryParse($idText.Trim(), [ref]$procId)) {
            Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue
        }
    }
}
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object {
    $_.CommandLine -like '*auto_build.ps1*'
} | ForEach-Object {
    Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
}
Remove-Item -LiteralPath $pidFile -Force -ErrorAction SilentlyContinue

# 2) 移除开机自启项
$startup = [Environment]::GetFolderPath('Startup')
Get-ChildItem -LiteralPath $startup -Filter '*.vbs' -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -like '*自动更新*' } |
    ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }

Write-Host '已关闭自动更新：后台守护已停止，开机自启已移除。'
Write-Host '（想重新开启：双击「启动自动更新.vbs」，再把该文件复制一份到「启动」文件夹。）'