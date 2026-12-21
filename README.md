# 运维总管 OpsMaster v6.3

[![GitHub](https://img.shields.io/badge/GitHub-HHD8311%2FOpsMaster-181A20?logo=github)](https://github.com/HHD8311/OpsMaster) [![Release](https://img.shields.io/badge/release-v6.3-E8A33D)](https://github.com/HHD8311/OpsMaster/releases/tag/v6.3)

仓库地址：https://github.com/HHD8311/OpsMaster ｜ 下载：[OpsMaster-v6.3.exe](https://github.com/HHD8311/OpsMaster/releases/download/v6.3/OpsMaster-v6.3.exe)

九合一 Windows 桌面运维工具箱：**单文件 exe、免安装、绿色、无第三方运行库**。
面向电脑桌面运维工程师，把日常现场最常用的九件事收进一个窗口。

![首页](文档/界面预览/首页.png)

## 九个模块

| 模块 | 英文名 | 主要能力 |
| --- | --- | --- |
| 共享管家 | ShareKeeper | 文件夹 / 打印机共享、访问权限、连接会话、驱动器与凭据管理 |
| 扫描搭档 | ScanMate | 扫描到 PC、设备注册、SMB 目的目录一键配置 |
| 打印雷达 | PrintScout | 局域网打印机发现、型号识别、驱动定位与一键安装 |
| USB 值守 | USBSentry | USB 设备实时监听、白名单、安全移除、证书诊断 |
| 网络管家 | NetPilot | hosts 模板管理、IP / DNS / 无线配置、诊断与备份还原 |
| 日志哨兵 | LogSentry | 系统与应用日志采集、KPI 看板、双击事件给出修复建议 |
| 系统修复 | SysRepair | SFC / DISM / netsh 等一键修复，含预设模式与安全中心排除项，新增 desktop.ini / 快捷方式 / 图标修复 |
| 驱动备份 | DriverVault | 驱动导出、归档、还原安装 |
| 注册表管理 | RegMaster | 注册表浏览、搜索、编辑、导入导出（写前自动备份） |

## 界面（v6.x 工具箱风格）

左侧极窄图标栏 + 顶部白色工具栏 + 卡片式首页，强调色琥珀金 `#E8A33D`。

| | |
| --- | --- |
| ![共享管家](文档/界面预览/共享管家.png) | ![日志哨兵](文档/界面预览/日志哨兵.png) |
| ![网络管家](文档/界面预览/网络管家.png) | ![注册表管理](文档/界面预览/注册表管理.png) |

## 运行要求

- Windows 8 / 8.1 / 10 / 11（32 位与 64 位共用同一个 exe）
- .NET Framework 4.x（Windows 自带，无需额外安装）
- 部分模块（共享、打印、hosts、注册表、修复）需要管理员权限

## 自己编译

源码全部在本仓库内，用系统自带 `csc.exe` 编译，不需要 Visual Studio：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

产物：`运维总管 OpsMaster v6.3.exe`。也可以双击 `编译.bat`；
`启动自动更新.vbs` 会在后台守护 `src` 下的源码，改完保存自动重编。

## 目录结构

```
运维总管\
  src\Shell.cs              外壳：图标栏 / 白色顶栏 / 卡片式首页 / 图标库
  src\Fusion.cs             外壳底座：调色板 / 弹窗 / 模块嵌入 / 自检
  src\LogView.cs            日志哨兵页
  src\modules\<模块>\*.cs   九个模块的源码
  src\app.ico, app.manifest 图标与清单（含 DPI 设置）
  web\                      网页版（HTML + 本地 PowerShell 服务，与 exe 并行）
    启动网页版.bat          启动本地服务并用 Edge 应用窗口打开
    停止网页版.bat          停止本地服务
    server\                 本地服务、九个模块接口与后台任务
    assets\                 前端外壳、样式与九个模块页面
  usb.ids                   USB 值守的型号库
  build.ps1                 一键编译脚本
  auto_build.ps1            改动自动重编守护
  文档\                     核心信息备忘录、兼容性自检、界面预览
```

## 版本规则

- 小增 / 小删功能：次版本号 +1（v6.0 → v6.1）
- 加 / 删模块、界面重构、底层机制更换：升主版本（v6.0 → v7.0.0）
- 改版本号时同步：exe 文件名、窗口标题、`AssemblyVersion` / `FileVersion`、
  `build.ps1` 的 `$out`、`auto_build.ps1` 的 `$exe`、`文档\核心信息备忘录_整合版.txt`、
  网页版 `assets\app.js` 的 `VERSION` 与 `server\Server.ps1` 的 `$script:Version`

## 版本历史

- **v6.3**（2026-12-22）系统修复新增「桌面 / 快捷方式 / 图标」三项（desktop.ini、失效快捷方式归档、图标丢失重指）；全站输入框统一淡金底琥珀描边；映射驱动器可选管理员 / 当前用户运行方式
- **v6.2**（2026-12-21）悬停反馈：表头列宽边界靠近时琥珀高亮、可拖分隔条染色、按钮悬停四周各扩 1px；首页权限胶囊在管理员下改绿色高光
- **v6.1**（2026-12-21）九个模块页统一成共享管家页视觉：白圆角卡片分块、表头 / 行高 / 斑马纹统一、主按钮琥珀色；修好系统修复页底部按钮被裁切、共享列表右侧留白、图标栏悬停气泡遮挡标题
- **v6.0**（2026-12-21）界面大改版：工具箱风格（极窄图标栏 + 白色工具栏 + 卡片式首页 + 收藏 + 模块搜索），调色板改琥珀金，新增 `src\Shell.cs`
- **v5.2** 日志哨兵事件双击给出「问题诊断与修复建议」
- **v5.1** 网络管家表格列宽可拖动
- **v5.0** 新增注册表管理；日志哨兵改为内置采集；共享统计卡跳转；系统修复预设模式；全模块表格排序
- **v4.1** 八模块统一 UI 规格；共享管家新增「管理驱动器」
