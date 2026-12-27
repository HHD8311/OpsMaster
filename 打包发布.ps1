# ============================================================
#  运维总管 —— 打包发布（生成 GitHub 上传用的目录 + zip）
#  用法：双击本文件，或在本目录执行 powershell -File 打包发布.ps1
#  产物：..\GitHub发布\OpsMaster-v6.0\   （目录，可直接拖到 GitHub 网页上传）
#        ..\GitHub发布\OpsMaster-v6.0.zip（同名压缩包，备用）
#  不进包：exe、logs、data、打印机驱动目录；文档只带 txt / md 与界面预览图。
#  版本号自动取自 src\Fusion.cs 的 AssemblyVersion，改版本后重新跑一次即可。
# ============================================================

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$pkgRoot = Join-Path (Split-Path -Parent $root) 'GitHub发布'

# 1. 取版本号（6.0.0.0 → 6.0）
$ver = '0.0'
$m = Select-String -LiteralPath (Join-Path $root 'src\Fusion.cs') -Pattern 'AssemblyVersion\("(\d+\.\d+)' |
     Select-Object -First 1
if ($m) { $ver = $m.Matches[0].Groups[1].Value }

$name = "OpsMaster-v$ver"
$outDir = Join-Path $pkgRoot $name
$zip = Join-Path $pkgRoot ($name + '.zip')

Write-Host '========================================' -ForegroundColor DarkCyan
Write-Host "  打包发布：$name" -ForegroundColor Cyan
Write-Host '========================================' -ForegroundColor DarkCyan

if (Test-Path -LiteralPath $outDir) { Remove-Item -LiteralPath $outDir -Recurse -Force }
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

# 2. 根目录下的脚本与说明
$rootFiles = @(
    'README.md', '.gitignore',
    'build.ps1', 'auto_build.ps1', 'stop_auto.ps1',
    '编译.bat', '启动自动更新.vbs', '关闭自动更新.bat',
    '打包发布.ps1', 'usb.ids'
)
foreach ($f in $rootFiles) {
    $p = Join-Path $root $f
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination (Join-Path $outDir $f) -Force }
}

# 3. src 全量（跳过 fusion_patches —— 那是历史补丁片段，不参与编译）
$srcDst = Join-Path $outDir 'src'
New-Item -ItemType Directory -Path $srcDst -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $root 'src') -Recurse -File |
    Where-Object { $_.FullName -notmatch '\\fusion_patches\\' } |
    ForEach-Object {
        $rel = $_.FullName.Substring((Join-Path $root 'src').Length + 1)
        $dst = Join-Path $srcDst $rel
        $d = Split-Path -Parent $dst
        if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Path $d -Force | Out-Null }
        Copy-Item -LiteralPath $_.FullName -Destination $dst -Force
    }

# 3.5 网页版全量（前端 + 本地服务源码，与 exe 共用同一套功能）
$webSrc = Join-Path $root 'web'
if (Test-Path -LiteralPath $webSrc) {
    $webDst = Join-Path $outDir 'web'
    New-Item -ItemType Directory -Path $webDst -Force | Out-Null
    Get-ChildItem -LiteralPath $webSrc -Recurse -File |
        ForEach-Object {
            $rel = $_.FullName.Substring($webSrc.Length + 1)
            $dst = Join-Path $webDst $rel
            $d = Split-Path -Parent $dst
            if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Path $d -Force | Out-Null }
            Copy-Item -LiteralPath $_.FullName -Destination $dst -Force
        }
}

# 4. 文档：备忘录 / 自检报告（只带当前版本）+ 界面预览图
$docDst = Join-Path $outDir '文档'
New-Item -ItemType Directory -Path $docDst -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $root '文档') -File |
    Where-Object { $_.Extension -eq '.txt' -and $_.Name -notmatch 'v5\.' } |
    ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $docDst $_.Name) -Force }

$shotSrc = Join-Path $root '文档\界面预览'
if (Test-Path -LiteralPath $shotSrc) {
    $shotDst = Join-Path $docDst '界面预览'
    New-Item -ItemType Directory -Path $shotDst -Force | Out-Null
    Get-ChildItem -LiteralPath $shotSrc -File |
        Where-Object { $_.Extension -match '^\.(png|jpg|jpeg|gif|webp)$' } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $shotDst $_.Name) -Force }
}

# 5. 打 zip
Compress-Archive -Path (Join-Path $outDir '*') -DestinationPath $zip -CompressionLevel Optimal

$files = Get-ChildItem -LiteralPath $outDir -Recurse -File
$size = ($files | Measure-Object Length -Sum).Sum
$zipSize = (Get-Item -LiteralPath $zip).Length

Write-Host ''
Write-Host ("  目录：{0}" -f $outDir) -ForegroundColor Green
Write-Host ("  压缩包：{0}" -f $zip) -ForegroundColor Green
Write-Host ("  文件数：{0} 个   合计 {1:N1} MB   压缩包 {2:N1} MB" -f $files.Count, ($size / 1MB), ($zipSize / 1MB)) -ForegroundColor Gray
Write-Host ''
Write-Host '  上传方式（无需在本机登录）：' -ForegroundColor Yellow
Write-Host '    1) 打开 https://github.com/new ，仓库名填 OpsMaster，选 Public，不勾 Initialize'
Write-Host '    2) 进入空仓库 → Add file → Upload files → 把上面「目录」里的内容整体拖进去'
Write-Host ('    3) 提交信息填 v' + $ver + ' 首次上传，点 Commit changes')
Write-Host '  以后每改一版：重跑本脚本，再按第 2 步把改动文件拖上去（提交信息带新版本号）。'
Write-Host ''
exit 0
