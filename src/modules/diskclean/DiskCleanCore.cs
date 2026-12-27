// ============================================================
//  磁盘清理（DiskCleaner）—— 扫描 / 删除 / 回收站 / 服务控制 / DISM
//  v11.1：目录化清理清单（组 → 明细叶子），每个叶子标注软件来源与
//  文件分类（缓存文件 / 临时文件 / 日志文件 / 崩溃转储 / 更新安装包…）。
//  数据契约与网页版 Worker.DiskClean.ps1 完全一致（id 固定）。
//  编译器为 .NET Framework 4.x 自带 csc（C# 5），不要用 C# 6+ 语法。
//  禁用 WMI；固定盘信息用 DriveInfo；外部命令统一进程内执行并带超时。
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;

namespace DiskCleaner
{
    // ==================== 数据契约 ====================

    public enum CleanLevel
    {
        Safe,
        Warn,
        Danger
    }

    /// <summary>清理组（一级目录）：聚合多个明细叶子的大小与勾选状态。</summary>
    public class CleanItem
    {
        public string Id = "";
        public string Name = "";
        public string Path = "";
        public long Size;
        public int Files;
        public CleanLevel Level;
        public string Explain = "";
        public bool NeedAdmin;
        public string Kind = "";
        public List<CleanChild> Children = new List<CleanChild>();
    }

    /// <summary>明细叶子（二级目录）：具体软件 / 文件类型 / 目标路径。</summary>
    public class CleanChild
    {
        public string Id = "";
        public string Name = "";
        public string Software = "";
        public string Ftype = "";
        public string Path = "";
        public string Note = "";
        public long Size;
        public int Files;
        public CleanLevel Level;
        public bool NeedAdmin;
        public bool Available = true;
    }

    public class CleanResult
    {
        public long FreedBytes;
        public int DeletedFiles;
        public int Failed;
        public List<string> Details = new List<string>();
    }

    // ==================== 目录定义 ====================

    internal enum DcSrc
    {
        Dirs,       // Paths 全部为目录：清空内容、保留根目录
        WildDirs,   // Paths 含 * 通配：展开后按目录清空
        RootFiles,  // 仅删除目录根下文件（Prefetch）
        Glob,       // Paths[0] 目录 + Patterns 文件名通配
        Files,      // Paths 为具体文件
        Tree,       // 整棵目录删除（Windows.old / 升级临时目录）
        Discover,   // Roots 深度内按 Names 精确发现目录后清空
        Chromium,   // 浏览器：Roots 下各 Profile 的缓存子目录
        Special     // recycle / shadow / hiberfil / dism
    }

    internal class CleanLeafDef
    {
        public string Id;
        public string Group;
        public string Name;
        public string Software;
        public string Ftype;
        public string Note;
        public CleanLevel Level;
        public bool Admin;
        public DcSrc Src;
        public string[] Paths = new string[0];
        public string[] Patterns = new string[0];
        public string[] Names = new string[0];
        public string[] Roots = new string[0];
        public int Depth;
        public string Special = "";
        public bool StopService;
    }

    internal class CleanGroupDef
    {
        public string Id;
        public string Name;
        public string Kind = "";
        public string Explain = "";
    }

    internal class Target
    {
        public string Path;
        public DcSrc Mode;
    }

    // ==================== 扫描 ====================

    public static class DiskCleanScanner
    {
        public const string IdTempUser = "temp-user";
        public const string IdTempWindows = "temp-windows";
        public const string IdThumbnails = "thumbnails";
        public const string IdDxcache = "dxcache";
        public const string IdWer = "wer";
        public const string IdDelivery = "delivery";
        public const string IdRecycle = "recycle";
        public const string IdBrowserCache = "browser-cache";
        public const string IdUpdateCache = "update-cache";
        public const string IdPrefetch = "prefetch";
        public const string IdDumps = "dumps";
        public const string IdLogsOld = "logs-old";
        public const string IdWindowsOld = "windows-old";
        public const string IdShadow = "shadow";
        public const string IdHiberfil = "hiberfil";
        public const string IdDism = "dism";

        // ---------- 目录（组 + 叶子）----------

        static List<CleanGroupDef> BuildGroups()
        {
            List<CleanGroupDef> g = new List<CleanGroupDef>();
            g.Add(G(IdTempUser, "用户临时文件", "dir",
                "当前登录用户的临时文件目录（%TEMP%，通常位于 AppData\\Local\\Temp）。安装程序、解压软件、浏览器等运行时产生的临时文件都会堆在这里，是最常见的“空间杀手”。删除后不影响已安装软件和个人文档；正在运行的程序占用的文件会自动跳过。这些文件可由系统或软件随时重新生成，无需恢复。建议定期清理。"));
            g.Add(G(IdTempWindows, "Windows 临时文件", "dir",
                "Windows 系统临时目录（C:\\Windows\\Temp），存放系统级安装、更新与运行过程中产生的临时文件。删除只影响临时数据，不影响系统功能；被系统服务占用的文件会自动跳过。普通权限下部分受保护文件会跳过，以管理员身份运行可清理得更彻底。"));
            g.Add(G(IdThumbnails, "缩略图与图标缓存", "cache",
                "资源管理器的缩略图与图标缓存（thumbcache_*.db、IconCache.db）。浏览图片/文档文件夹时 Windows 会缓存缩略图以加快打开速度。删除后系统会在下次浏览时自动重建，首次打开图片较多的文件夹可能稍慢。不会删除任何图片、文档本身。"));
            g.Add(G(IdDxcache, "DirectX 着色器缓存", "cache",
                "DirectX 着色器缓存（%LOCALAPPDATA%\\D3DSCache）。游戏和 3D 应用首次运行时编译的着色器缓存于此，删除后游戏下次启动会重新编译，可能短暂加载变慢，但不影响存档与设置。"));
            g.Add(G(IdWer, "Windows 错误报告", "wer",
                "Windows 错误报告（WER）队列与归档、用户崩溃转储（CrashDumps）：程序崩溃时收集的故障报告与转储，分布在 ProgramData 与当前用户目录。删除不影响系统运行；若近期正在排查软件崩溃，建议先保留。"));
            g.Add(G(IdDelivery, "传递优化缓存", "update",
                "传递优化（Delivery Optimization）下载缓存：Windows 更新与 Microsoft Store 下载的安装包分片。清理不影响已安装的更新和应用，需要时会重新下载（完整统计需要管理员权限）。"));
            g.Add(G(IdRecycle, "回收站", "recycle",
                "所有固定盘回收站中已删除的文件（各盘 $Recycle.Bin）。清空后文件将无法从回收站还原，执行前请确认没有误删的重要文件。"));
            g.Add(G(IdBrowserCache, "浏览器缓存", "browser",
                "Edge、Chrome、QQ浏览器、360浏览器、Firefox、Brave 等浏览器各配置文件下的网页缓存（Cache / CacheData / Code Cache / GPUCache / cache2 等）。仅清理缓存子目录，不触碰收藏夹、密码、Cookie、浏览历史与登录状态。清理后首次访问网站稍慢，缓存会自动重建。建议关闭浏览器后清理。"));
            g.Add(G("inet-cache", "Windows 网络缓存（INetCache）", "cache",
                "Windows / IE / WinINet 的网络临时缓存（%LOCALAPPDATA%\\Microsoft\\Windows\\INetCache），包括网页、媒体、Cookie 数据库之外的缓存资源。删除不影响登录状态（Cookie 单独存放且不在清理范围）。"));
            g.Add(G("store-apps", "商店应用临时数据", "dir",
                "Microsoft Store 应用的 TempState 与 AC\\Temp 临时目录（%LOCALAPPDATA%\\Packages\\*）。应用运行产生的临时状态文件，占用中的会跳过；不影响应用本身、账号与已保存数据。"));
            g.Add(G("wechat", "微信缓存（聊天软件）", "wechat",
                "微信（含 4.0 xwechat_files 与旧版 WeChat Files）账号目录下的 cache、temp 等缓存/临时目录。只清理缓存与临时文件，不触碰聊天记录、接收的文件、图片视频原文件与表情收藏；被占用文件自动跳过。清理后图片/视频缩略图会按需重新加载。"));
            g.Add(G("qq", "QQ / TIM 缓存与日志", "qq",
                "QQ NT（Documents\\Tencent Files）账号目录下的 log、log-cache、wmpf\\cache 等日志与小程序运行缓存。不触碰聊天记录、接收文件（File）、照片墙等用户数据。"));
            g.Add(G("wxwork", "企业微信缓存", "wechat",
                "企业微信（WXWork）目录下的 Cache / Temp / Log 等缓存与日志。只清缓存与日志，不触碰文档、聊天文件。"));
            g.Add(G("dingtalk", "钉钉缓存与日志", "dingtalk",
                "钉钉（DingTalk）目录下的 Cache / Temp / Log 缓存、临时文件与运行日志。不触碰聊天记录与接收文件。"));
            g.Add(G("editors", "VS Code / Cursor 编辑器缓存", "dev",
                "VS Code、Cursor、VSCodium 的 Cache、CachedData、Code Cache、GPUCache 与 logs 目录。删除后编辑器首次启动会重建缓存，不影响设置、插件与工程文件。"));
            g.Add(G("teams", "Microsoft Teams 缓存", "cache",
                "经典版 Microsoft Teams 的 Cache、Code Cache、GPUCache、blob_storage、logs、tmp 等缓存与日志。删除后登录状态可能需要重新加载（部分版本需重新登录），聊天数据在云端不受影响。"));
            g.Add(G("slack", "Slack 缓存", "cache",
                "Slack 的 Cache、Code Cache、GPUCache 与 logs 目录。删除后首次启动重新加载，不影响工作区数据。"));
            g.Add(G("discord", "Discord 缓存", "cache",
                "Discord 的 Cache、Code Cache、GPUCache 与 logs 目录。删除后资源重新下载，不影响账号与聊天记录。"));
            g.Add(G("dev-npm", "npm 包缓存", "dev",
                "npm 全局下载缓存（%LOCALAPPDATA%\\npm-cache）。清理后执行 npm install 时会重新下载包，不影响已安装的 node_modules 与项目代码。"));
            g.Add(G("dev-pip", "pip 包缓存", "dev",
                "Python pip 下载缓存（%LOCALAPPDATA%\\pip\\Cache）。清理后安装包需重新下载，不影响已安装的 Python 环境。"));
            g.Add(G("dev-yarn", "Yarn 包缓存", "dev",
                "Yarn 包缓存（%LOCALAPPDATA%\\Yarn\\Cache）。清理后安装依赖时重新下载，不影响项目 node_modules。"));
            g.Add(G("dev-nuget", "NuGet 包缓存", "dev",
                "NuGet 缓存：v3-cache 为 HTTP 下载缓存（可安全清理）；.nuget\\packages 为全局依赖包（谨慎：离线构建会失效，需要时自动还原）。"));
            g.Add(G("dev-maven", "Maven 本地依赖仓库", "dev",
                "Maven 本地仓库（%USERPROFILE%\\.m2\\repository），存放构建依赖的 jar/pom。清理后下次构建会重新下载依赖，网络不佳时可能较慢；不会删除项目源码。"));
            g.Add(G("dev-gradle", "Gradle 缓存", "dev",
                "Gradle 缓存（%USERPROFILE%\\.gradle\\caches），包括依赖包与构建缓存。清理后首次构建重新下载，不影响项目源码。"));
            g.Add(G("jetbrains", "JetBrains IDE 缓存与日志", "dev",
                "IntelliJ IDEA / PyCharm / WebStorm 等 JetBrains IDE 的 caches、tmp、log 目录（%LOCALAPPDATA%\\JetBrains）。清理后 IDE 首次打开项目会重建索引，大项目重建可能耗时；不影响工程与设置。"));
            g.Add(G("music-cache", "音乐软件缓存", "cache",
                "网易云音乐、QQ音乐等的播放缓存目录。缓存为加密的在线播放数据，清理后需重新联网加载；不影响下载目录中已保存的歌曲（本项不扫描下载目录）。"));
            g.Add(G("office-filecache", "Office 文件缓存", "data",
                "Office 上传中心文件缓存（OfficeFileCache），其中可能包含尚未同步到云的临时副本。清理前请确认所有文档已同步，否则可能丢失未上传的更改，故列为谨慎项。"));
            g.Add(G(IdUpdateCache, "Windows 更新下载缓存", "update",
                "Windows 更新下载缓存（C:\\Windows\\SoftwareDistribution\\Download），已下载的更新安装包。清理时先停止 Windows Update 服务（wuauserv），完成后自动重启，不删除已安装更新。需要管理员权限，建议更新完成并重启后执行。"));
            g.Add(G(IdPrefetch, "预读取文件 Prefetch", "system",
                "预读取目录 C:\\Windows\\Prefetch，记录程序启动轨迹以加速启动。清理后短期内首次启动软件可能略慢，系统会重新生成；需要管理员权限。"));
            g.Add(G(IdDumps, "内存转储（蓝屏日志）", "dump",
                "系统崩溃转储：C:\\MEMORY.DMP、C:\\Windows\\Minidump 与用户目录 CrashDumps。仅在蓝屏或异常时生成，删除不影响系统运行；若近期需要排查蓝屏请保留。需要管理员权限。"));
            g.Add(G(IdLogsOld, "旧系统日志（CBS / DISM / Setup）", "logs",
                "Windows 组件服务旧日志：C:\\Windows\\Logs\\CBS、DISM、Setup 与 WindowsUpdate.log。删除仅丢失历史排障日志，正在写入的文件会跳过；需要管理员权限。系统稳定、无需回溯安装日志时可清理。"));
            g.Add(G(IdWindowsOld, "Windows.old 旧系统", "windowsold",
                "系统升级或大版本更新后保留的旧 Windows 副本（常达十几 GB），用于约 10 天内回退旧版本。删除后无法卸载更新或回退，不可恢复。需要管理员权限。建议确认新系统稳定后再清理。"));
            g.Add(G("upgrade-temp", "Windows 升级临时文件", "windowsold",
                "系统升级过程中在系统盘根目录留下的隐藏临时目录（$WINDOWS.~BT、$WINDOWS.~WS），包含安装介质与回退文件。升级完成并确认系统正常后可清理；删除后无法回退到升级前版本，不可恢复。需要管理员权限。"));
            g.Add(G(IdShadow, "系统还原点 / 卷影副本", "shadow",
                "卷影副本与系统还原点（vssadmin 枚举/删除）。删除后无法使用系统还原、“以前的版本”恢复，不可恢复。需要管理员权限，本操作删除全部卷影副本。"));
            g.Add(G(IdHiberfil, "休眠文件 hiberfil.sys", "hiberfil",
                "休眠文件 C:\\hiberfil.sys（与物理内存相当）。本项通过 powercfg /hibernate off 关闭休眠由系统移除文件；关闭后休眠与快速启动不可用，可在电源管理模块重新开启。需要管理员权限。"));
            g.Add(G(IdDism, "组件存储清理（DISM）", "dism",
                "WinSxS 组件存储清理（非目录项，扫描不计算大小）。执行 DISM StartComponentCleanup，清理被取代的系统组件，耗时数分钟到数十分钟；清理后已安装更新将无法卸载，结果不可恢复。需要管理员权限。"));
            return g;
        }

        static CleanGroupDef G(string id, string name, string kind, string explain)
        {
            CleanGroupDef d = new CleanGroupDef();
            d.Id = id; d.Name = name; d.Kind = kind; d.Explain = explain;
            return d;
        }

        // ---------- 明细叶子（id 固定，与网页版一致）----------

        static List<CleanLeafDef> BuildLeaves()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string sysDrive = Path.GetPathRoot(win);
            if (string.IsNullOrEmpty(sysDrive)) sysDrive = "C:\\";
            string docs = Path.Combine(userProfile, "Documents");

            List<CleanLeafDef> l = new List<CleanLeafDef>();

            // ① 用户临时
            l.Add(D("temp-user", IdTempUser, "用户临时目录 %TEMP% / %TMP%", "Windows", "临时文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.GetTempPath() },
                "软件安装与运行时的一次性中转文件，占用中的会跳过。"));
            string tmp2 = Environment.GetEnvironmentVariable("TMP");
            if (!string.IsNullOrEmpty(tmp2) && !string.Equals(tmp2, Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
            {
                // 同组第二路径在同一叶子内无法多路径？Paths 支持多个，故追加到第一条
                l[l.Count - 1].Paths = new string[] { Path.GetTempPath(), tmp2 };
            }

            // ② Windows 临时
            l.Add(D("temp-windows", IdTempWindows, "Windows 临时目录 C:\\Windows\\Temp", "Windows", "临时文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(win, "Temp") },
                "系统级临时文件，普通权限下受保护文件会跳过。"));

            // ③ 缩略图
            l.Add(Glob("thumbnails", IdThumbnails, "缩略图 / 图标缓存数据库", "Windows", "缓存文件",
                CleanLevel.Safe, false, Path.Combine(localApp, @"Microsoft\Windows\Explorer"),
                new string[] { "thumbcache_*.db", "iconcache*.db" },
                "thumbcache_*.db 与 IconCache.db，系统会自动重建。"));
            l.Add(Files("thumbnails-icon", IdThumbnails, "用户目录 IconCache.db", "Windows", "缓存文件",
                CleanLevel.Safe, false, new string[] { Path.Combine(localApp, "IconCache.db") }, "图标缓存主文件。"));

            // ④ DX 着色器
            l.Add(D("dxcache", IdDxcache, "DirectX 着色器缓存 D3DSCache", "Windows / 游戏", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(localApp, "D3DSCache") },
                "游戏着色器缓存，删除后首次启动重新编译。"));

            // ⑤ WER
            l.Add(D("wer-system", IdWer, "系统错误报告（ProgramData\\WER）", "Windows", "报告文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(programData, @"Microsoft\Windows\WER") },
                "系统级崩溃报告队列与归档。"));
            l.Add(D("wer-user", IdWer, "用户错误报告（AppData\\WER）", "Windows", "报告文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(localApp, @"Microsoft\Windows\WER") },
                "当前用户的崩溃报告。"));

            // ⑥ 传递优化
            l.Add(D("delivery", IdDelivery, "传递优化下载缓存", "Windows Update", "更新安装包",
                CleanLevel.Safe, false, DcSrc.Dirs,
                new string[] { Path.Combine(win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache") },
                "更新与商店下载分片，需要管理员权限完整统计。"));

            // ⑦ 回收站（特殊）
            l.Add(Special(IdRecycle, IdRecycle, "各固定盘回收站（$Recycle.Bin）", "Windows", "回收站",
                CleanLevel.Safe, false, "recycle", "清空所有盘回收站，不可恢复，请先检查。"));

            // ⑧ 浏览器（按软件拆分）
            AddBrowserLeaves(l, localApp);

            // ⑨ INetCache
            l.Add(D("inet-cache", "inet-cache", "IE / WinINet 网络缓存 INetCache", "Windows", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs,
                new string[] { Path.Combine(localApp, @"Microsoft\Windows\INetCache") },
                "网页与媒体临时缓存，不影响 Cookie 与登录状态。"));

            // ⑩ 商店应用临时数据
            l.Add(Discover("store-tempstate", "store-apps", "商店应用 TempState 临时状态", "Microsoft Store 应用", "临时文件",
                CleanLevel.Safe, false, new string[] { Path.Combine(localApp, "Packages") },
                new string[] { "TempState" }, 2,
                "各商店应用的 TempState 目录（Packages\\*\\TempState）。"));
            l.Add(Wild("store-ac-temp", "store-apps", "商店应用 AC\\Temp 临时目录", "Microsoft Store 应用", "临时文件",
                CleanLevel.Safe, false, new string[] { Path.Combine(localApp, @"Packages\*\AC\Temp") },
                "应用访问令牌目录下的临时文件。"));

            // ⑪ 微信
            l.Add(Discover("wechat-cache", "wechat", "微信 cache 缓存目录", "微信", "缓存文件",
                CleanLevel.Safe, false,
                new string[] { Path.Combine(docs, "xwechat_files"), Path.Combine(docs, "WeChat Files") },
                new string[] { "cache", "Cache" }, 5,
                "微信账号目录下的 cache 缓存（4.0 与旧版均覆盖）；不含聊天文件。"));
            l.Add(Discover("wechat-temp", "wechat", "微信 temp 临时目录", "微信", "临时文件",
                CleanLevel.Safe, false,
                new string[] { Path.Combine(docs, "xwechat_files"), Path.Combine(docs, "WeChat Files") },
                new string[] { "temp", "Temp" }, 5,
                "微信运行临时文件（含表情/收藏的临时缓存）。"));
            l.Add(Discover("wechat-log", "wechat", "微信日志目录", "微信", "日志文件",
                CleanLevel.Safe, false,
                new string[] { Path.Combine(docs, "xwechat_files"), Path.Combine(docs, "WeChat Files") },
                new string[] { "log", "logs", "Log", "Logs" }, 5,
                "微信运行日志，不影响聊天记录。"));

            // ⑫ QQ
            l.Add(Discover("qq-log", "qq", "QQ NT 日志（log / log-cache）", "QQ / TIM", "日志文件",
                CleanLevel.Safe, false,
                new string[] { Path.Combine(docs, "Tencent Files") },
                new string[] { "log", "logs", "log-cache", "Log", "Logs" }, 5,
                "QQ NT 运行日志与日志缓存（nt_data\\log 等）。"));
            l.Add(Discover("qq-cache", "qq", "QQ 小程序/运行缓存（wmpf\\cache 等）", "QQ / TIM", "缓存文件",
                CleanLevel.Safe, false,
                new string[] { Path.Combine(docs, "Tencent Files") },
                new string[] { "cache", "Cache" }, 5,
                "QQ 小程序运行框架缓存；不触碰 File 接收文件与 PhotoWall。"));

            // ⑬ 企业微信
            l.Add(Discover("wxwork-cache", "wxwork", "企业微信 Cache / Temp / Log", "企业微信", "缓存文件",
                CleanLevel.Safe, false, new string[] { Path.Combine(docs, "WXWork") },
                new string[] { "Cache", "cache", "Temp", "temp", "Log", "log" }, 5,
                "企业微信缓存、临时文件与日志。"));

            // ⑭ 钉钉
            l.Add(Discover("dingtalk-cache", "dingtalk", "钉钉 Cache / Temp / Log", "钉钉", "缓存文件",
                CleanLevel.Safe, false,
                new string[] { Path.Combine(docs, "DingTalk"), Path.Combine(appData, "DingTalk"), Path.Combine(localApp, "DingTalk") },
                new string[] { "Cache", "cache", "Temp", "temp", "Log", "log" }, 5,
                "钉钉缓存、临时文件与日志。"));

            // ⑮ 编辑器
            AddEditorLeaves(l, appData);

            // ⑯ Teams
            string teams = Path.Combine(appData, @"Microsoft\Teams");
            l.Add(D("teams-cache", "teams", "Teams 缓存（Cache/Code Cache/GPUCache/blob_storage）", "Microsoft Teams", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs,
                new string[] {
                    Path.Combine(teams, "Cache"), Path.Combine(teams, "Code Cache"),
                    Path.Combine(teams, "GPUCache"), Path.Combine(teams, "blob_storage")
                }, "经典版 Teams 网页缓存。"));
            l.Add(D("teams-log", "teams", "Teams 日志与临时目录（logs/tmp）", "Microsoft Teams", "日志文件",
                CleanLevel.Safe, false, DcSrc.Dirs,
                new string[] { Path.Combine(teams, "logs"), Path.Combine(teams, "tmp") },
                "Teams 运行日志与临时文件。"));

            // ⑰ Slack
            string slack = Path.Combine(appData, "Slack");
            l.Add(D("slack-cache", "slack", "Slack 缓存（Cache/Code Cache/GPUCache）", "Slack", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs,
                new string[] {
                    Path.Combine(slack, "Cache"), Path.Combine(slack, "Code Cache"), Path.Combine(slack, "GPUCache")
                }, "Slack 资源缓存。"));
            l.Add(D("slack-log", "slack", "Slack 日志（logs）", "Slack", "日志文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(slack, "logs") },
                "Slack 运行日志。"));

            // ⑱ Discord
            string discord = Path.Combine(appData, "discord");
            l.Add(D("discord-cache", "discord", "Discord 缓存（Cache/Code Cache/GPUCache）", "Discord", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs,
                new string[] {
                    Path.Combine(discord, "Cache"), Path.Combine(discord, "Code Cache"), Path.Combine(discord, "GPUCache")
                }, "Discord 资源缓存。"));
            l.Add(D("discord-log", "discord", "Discord 日志（logs）", "Discord", "日志文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(discord, "logs") },
                "Discord 运行日志。"));

            // ⑲ npm
            l.Add(D("dev-npm", "dev-npm", "npm-cache 下载缓存", "npm", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(localApp, "npm-cache") },
                "npm 包下载缓存，可安全清理。"));
            // ⑳ pip
            l.Add(D("dev-pip", "dev-pip", "pip Cache 下载缓存", "Python pip", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(localApp, @"pip\Cache") },
                "pip 安装包缓存。"));
            // ㉑ yarn
            l.Add(D("dev-yarn", "dev-yarn", "Yarn Cache 包缓存", "Yarn", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(localApp, @"Yarn\Cache") },
                "Yarn 包缓存。"));
            // ㉒ nuget
            l.Add(D("nuget-v3", "dev-nuget", "NuGet HTTP 缓存（v3-cache）", "NuGet", "缓存文件",
                CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(localApp, @"NuGet\v3-cache") },
                "NuGet HTTP 下载缓存，可安全清理。"));
            l.Add(D("nuget-packages", "dev-nuget", "全局依赖包 .nuget\\packages", "NuGet", "数据文件",
                CleanLevel.Warn, false, DcSrc.Dirs, new string[] { Path.Combine(userProfile, @".nuget\packages") },
                "全局 NuGet 包；离线构建会失效，需要时自动还原，故列为谨慎。"));
            // ㉓ maven
            l.Add(D("dev-maven", "dev-maven", "Maven 本地仓库 .m2\\repository", "Maven", "数据文件",
                CleanLevel.Warn, false, DcSrc.Dirs, new string[] { Path.Combine(userProfile, @".m2\repository") },
                "构建依赖仓库，清理后重新下载。"));
            // ㉔ gradle
            l.Add(D("dev-gradle", "dev-gradle", "Gradle caches 构建缓存", "Gradle", "缓存文件",
                CleanLevel.Warn, false, DcSrc.Dirs, new string[] { Path.Combine(userProfile, @".gradle\caches") },
                "依赖与构建缓存，清理后首次构建较慢。"));
            // ㉕ jetbrains
            l.Add(Discover("jetbrains-cache", "jetbrains", "IDE caches / tmp 缓存", "JetBrains IDE", "缓存文件",
                CleanLevel.Safe, false, new string[] { Path.Combine(localApp, "JetBrains") },
                new string[] { "caches", "tmp" }, 2,
                "各版本 IDE 的 caches/tmp，重建索引需要时间。"));
            l.Add(Discover("jetbrains-log", "jetbrains", "IDE log 日志", "JetBrains IDE", "日志文件",
                CleanLevel.Safe, false, new string[] { Path.Combine(localApp, "JetBrains") },
                new string[] { "log", "logs" }, 2,
                "IDE 运行日志。"));
            // ㉖ 音乐
            l.Add(Discover("music-cache", "music-cache", "音乐播放缓存（网易云/QQ音乐）", "音乐软件", "缓存文件",
                CleanLevel.Warn, false,
                new string[] { Path.Combine(localApp, @"NetEase\CloudMusic"), Path.Combine(localApp, @"Tencent\QQMusic") },
                new string[] { "Cache", "cache" }, 3,
                "在线播放缓存，清理后需重新联网加载；不影响下载歌曲。"));
            // ㉗ Office
            l.Add(D("office-filecache", "office-filecache", "Office 上传中心文件缓存", "Microsoft Office", "数据文件",
                CleanLevel.Warn, false, DcSrc.Dirs,
                new string[] { Path.Combine(localApp, @"Microsoft\Office\16.0\OfficeFileCache") },
                "可能含未同步文档副本，确认同步后再清理。"));

            // ㉘ 更新缓存（谨慎/管理员/停服务）
            CleanLeafDef uc = D(IdUpdateCache, IdUpdateCache, "SoftwareDistribution\\Download 更新安装包", "Windows Update", "更新安装包",
                CleanLevel.Warn, true, DcSrc.Dirs,
                new string[] { Path.Combine(win, @"SoftwareDistribution\Download") },
                "清理时自动停止并重启 wuauserv。");
            uc.StopService = true;
            l.Add(uc);

            // ㉙ Prefetch
            l.Add(RootFiles(IdPrefetch, IdPrefetch, "Prefetch 预读取文件", "Windows", "系统文件",
                CleanLevel.Warn, true, Path.Combine(win, "Prefetch"),
                "仅删除目录根下的 .pf 文件，子目录保留。"));

            // ㉚ 转储
            l.Add(Files("dumps-mem", IdDumps, "完整内存转储 MEMORY.DMP", "Windows", "崩溃转储",
                CleanLevel.Warn, true, new string[] { Path.Combine(sysDrive, "MEMORY.DMP") }, "蓝屏完整内核转储，常达数 GB。"));
            l.Add(D("dumps-mini", IdDumps, "小型转储 Minidump", "Windows", "崩溃转储",
                CleanLevel.Warn, true, DcSrc.Dirs, new string[] { Path.Combine(win, "Minidump") },
                "蓝屏小型转储文件。"));
            l.Add(D("dumps-user", IdDumps, "用户崩溃转储 CrashDumps", "应用程序", "崩溃转储",
                CleanLevel.Warn, false, DcSrc.Dirs, new string[] { Path.Combine(localApp, "CrashDumps") },
                "应用程序崩溃转储（.dmp）。"));

            // ㉛ 旧日志
            l.Add(D("logs-cbs", IdLogsOld, "CBS 组件服务日志", "Windows", "日志文件",
                CleanLevel.Warn, true, DcSrc.Dirs, new string[] { Path.Combine(win, @"Logs\CBS") },
                "组件更新与修复日志。"));
            l.Add(D("logs-dism", IdLogsOld, "DISM 日志", "Windows", "日志文件",
                CleanLevel.Warn, true, DcSrc.Dirs, new string[] { Path.Combine(win, @"Logs\DISM") },
                "DISM 操作日志。"));
            l.Add(D("logs-setup", IdLogsOld, "Setup 安装日志", "Windows", "日志文件",
                CleanLevel.Warn, true, DcSrc.Dirs, new string[] { Path.Combine(win, @"Logs\Setup") },
                "系统安装/升级日志。"));
            l.Add(Files("logs-windowsupdate", IdLogsOld, "WindowsUpdate.log", "Windows", "日志文件",
                CleanLevel.Warn, true, new string[] { Path.Combine(win, "WindowsUpdate.log") },
                "Windows Update 客户端日志。"));

            // ㉜ Windows.old
            l.Add(Tree(IdWindowsOld, IdWindowsOld, "旧系统目录 Windows.old", "Windows", "旧系统文件",
                CleanLevel.Danger, true, new string[] { Path.Combine(sysDrive, "Windows.old") },
                "整目录删除，不可恢复；建议用 cleanmgr 的“以前的 Windows 安装”。"));
            // ㉝ 升级临时目录
            l.Add(Tree("upgrade-bt", "upgrade-temp", "$WINDOWS.~BT 升级临时目录", "Windows", "升级临时文件",
                CleanLevel.Danger, true, new string[] { Path.Combine(sysDrive, "$WINDOWS.~BT") },
                "升级安装介质与回退文件。"));
            l.Add(Tree("upgrade-ws", "upgrade-temp", "$WINDOWS.~WS 升级临时目录", "Windows", "升级临时文件",
                CleanLevel.Danger, true, new string[] { Path.Combine(sysDrive, "$WINDOWS.~WS") },
                "升级工作目录。"));

            // ㉞ 卷影副本（特殊）
            l.Add(Special(IdShadow, IdShadow, "全部卷影副本 / 系统还原点", "Windows", "系统还原",
                CleanLevel.Danger, true, "shadow", "vssadmin delete shadows /all，删除全部还原点。"));
            // ㉟ 休眠
            l.Add(Special(IdHiberfil, IdHiberfil, "休眠文件（powercfg /hibernate off）", "Windows", "休眠文件",
                CleanLevel.Danger, true, "hiberfil", "关闭休眠由系统移除 hiberfil.sys。"));
            // ㊱ DISM
            l.Add(Special(IdDism, IdDism, "DISM 组件存储清理", "Windows", "系统组件",
                CleanLevel.Warn, true, "dism", "StartComponentCleanup，耗时较长。"));

            return l;
        }

        static void AddBrowserLeaves(List<CleanLeafDef> l, string localApp)
        {
            string[][] browsers = new string[][] {
                new string[] { "Edge", Path.Combine(localApp, @"Microsoft\Edge\User Data") },
                new string[] { "Chrome", Path.Combine(localApp, @"Google\Chrome\User Data") },
                new string[] { "QQ浏览器", Path.Combine(localApp, @"Tencent\QQBrowser\User Data") },
                new string[] { "360浏览器", Path.Combine(localApp, @"360Chrome\Chrome\User Data") },
                new string[] { "360极速浏览器X", Path.Combine(localApp, @"360ChromeX\Chrome\User Data") },
                new string[] { "Brave", Path.Combine(localApp, @"BraveSoftware\Brave-Browser\User Data") }
            };
            foreach (string[] b in browsers)
            {
                CleanLeafDef d = new CleanLeafDef();
                d.Id = "browser-" + BrowserId(b[0]);
                d.Group = IdBrowserCache;
                d.Name = b[0] + " 缓存（Cache / Code Cache / GPUCache 等）";
                d.Software = b[0];
                d.Ftype = "缓存文件";
                d.Level = CleanLevel.Safe;
                d.Src = DcSrc.Chromium;
                d.Paths = new string[] { b[1] };
                d.Note = "仅清理各 Profile 下的 Cache、CacheData、Code Cache、GPUCache；不触碰书签、密码、Cookie。";
                l.Add(d);
            }
            // Firefox（cache2 / startupCache / shader-cache）
            string ffProfiles = Path.Combine(localApp, @"Mozilla\Firefox\Profiles");
            l.Add(Wild("browser-firefox", IdBrowserCache, "Firefox 缓存（cache2 / startupCache / shader-cache）",
                "Firefox", "缓存文件", CleanLevel.Safe, false,
                new string[] {
                    Path.Combine(ffProfiles, @"*\cache2"),
                    Path.Combine(ffProfiles, @"*\startupCache"),
                    Path.Combine(ffProfiles, @"*\shader-cache")
                },
                "Firefox 磁盘缓存与着色器缓存，不影响书签与登录。"));
        }

        static string BrowserId(string name)
        {
            if (name == "Edge") return "edge";
            if (name == "Chrome") return "chrome";
            if (name == "QQ浏览器") return "qq";
            if (name == "360浏览器") return "360";
            if (name == "360极速浏览器X") return "360x";
            if (name == "Brave") return "brave";
            return "x";
        }

        static void AddEditorLeaves(List<CleanLeafDef> l, string appData)
        {
            string[][] editors = new string[][] {
                new string[] { "VS Code", "Code", "vscode" },
                new string[] { "Cursor", "Cursor", "cursor" },
                new string[] { "VSCodium", "VSCodium", "vscodium" }
            };
            foreach (string[] e in editors)
            {
                string root = Path.Combine(appData, e[1]);
                l.Add(D("editor-" + e[2] + "-cache", "editors",
                    e[0] + " 缓存（Cache/CachedData/Code Cache/GPUCache）", e[0], "缓存文件",
                    CleanLevel.Safe, false, DcSrc.Dirs,
                    new string[] {
                        Path.Combine(root, "Cache"), Path.Combine(root, "CachedData"),
                        Path.Combine(root, "Code Cache"), Path.Combine(root, "GPUCache")
                    }, "编辑器网页/编译缓存，自动重建。"));
                l.Add(D("editor-" + e[2] + "-log", "editors",
                    e[0] + " 日志（logs）", e[0], "日志文件",
                    CleanLevel.Safe, false, DcSrc.Dirs, new string[] { Path.Combine(root, "logs") },
                    "编辑器运行日志。"));
            }
        }

        // ---------- 构造小工具 ----------

        static CleanLeafDef Base(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, DcSrc src)
        {
            CleanLeafDef d = new CleanLeafDef();
            d.Id = id; d.Group = group; d.Name = name; d.Software = sw; d.Ftype = type;
            d.Level = level; d.Admin = admin; d.Src = src;
            return d;
        }

        static CleanLeafDef D(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, DcSrc src, string[] paths, string note)
        {
            CleanLeafDef d = Base(id, group, name, sw, type, level, admin, src);
            d.Paths = paths; d.Note = note;
            return d;
        }

        static CleanLeafDef Glob(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, string dir, string[] patterns, string note)
        {
            CleanLeafDef d = Base(id, group, name, sw, type, level, admin, DcSrc.Glob);
            d.Paths = new string[] { dir }; d.Patterns = patterns; d.Note = note;
            return d;
        }

        static CleanLeafDef Files(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, string[] paths, string note)
        {
            CleanLeafDef d = Base(id, group, name, sw, type, level, admin, DcSrc.Files);
            d.Paths = paths; d.Note = note;
            return d;
        }

        static CleanLeafDef RootFiles(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, string dir, string note)
        {
            CleanLeafDef d = Base(id, group, name, sw, type, level, admin, DcSrc.RootFiles);
            d.Paths = new string[] { dir }; d.Note = note;
            return d;
        }

        static CleanLeafDef Tree(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, string[] paths, string note)
        {
            CleanLeafDef d = Base(id, group, name, sw, type, level, admin, DcSrc.Tree);
            d.Paths = paths; d.Note = note;
            return d;
        }

        static CleanLeafDef Wild(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, string[] paths, string note)
        {
            CleanLeafDef d = Base(id, group, name, sw, type, level, admin, DcSrc.WildDirs);
            d.Paths = paths; d.Note = note;
            return d;
        }

        static CleanLeafDef Discover(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, string[] roots, string[] names, int depth, string note)
        {
            CleanLeafDef d = Base(id, group, name, sw, type, level, admin, DcSrc.Discover);
            d.Roots = roots; d.Names = names; d.Depth = depth; d.Note = note;
            return d;
        }

        static CleanLeafDef Special(string id, string group, string name, string sw, string type,
            CleanLevel level, bool admin, string special, string note)
        {
            CleanLeafDef d = Base(id, group, name, sw, type, level, admin, DcSrc.Special);
            d.Special = special; d.Note = note;
            return d;
        }

        // ---------- 目标解析 ----------

        internal static List<Target> ResolveTargets(CleanLeafDef def)
        {
            List<Target> targets = new List<Target>();
            switch (def.Src)
            {
                case DcSrc.Dirs:
                    AddExistingDirs(def.Paths, targets, DcSrc.Dirs);
                    break;
                case DcSrc.WildDirs:
                    foreach (string p in def.Paths)
                    {
                        string dir = Path.GetDirectoryName(p);
                        string leaf = Path.GetFileName(p);
                        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(leaf) || !Directory.Exists(dir))
                        {
                            if (Directory.Exists(p)) targets.Add(new Target { Path = p, Mode = DcSrc.Dirs });
                            continue;
                        }
                        string[] hits = new string[0];
                        try { hits = Directory.GetDirectories(dir, leaf); }
                        catch { continue; }
                        foreach (string h in hits)
                            targets.Add(new Target { Path = h, Mode = DcSrc.Dirs });
                    }
                    break;
                case DcSrc.RootFiles:
                    AddExistingDirs(def.Paths, targets, DcSrc.RootFiles);
                    break;
                case DcSrc.Glob:
                    if (def.Paths.Length > 0 && Directory.Exists(def.Paths[0]))
                    {
                        foreach (string pat in def.Patterns)
                        {
                            string[] fs = new string[0];
                            try { fs = Directory.GetFiles(def.Paths[0], pat); }
                            catch { continue; }
                            foreach (string f in fs) targets.Add(new Target { Path = f, Mode = DcSrc.Files });
                        }
                    }
                    break;
                case DcSrc.Files:
                    foreach (string p in def.Paths)
                        if (File.Exists(p)) targets.Add(new Target { Path = p, Mode = DcSrc.Files });
                    break;
                case DcSrc.Tree:
                    AddExistingDirs(def.Paths, targets, DcSrc.Tree);
                    break;
                case DcSrc.Discover:
                    foreach (string root in def.Roots)
                    {
                        if (!Directory.Exists(root)) continue;
                        List<string> found = new List<string>();
                        DiscoverDirs(root, def.Names, def.Depth, 0, found);
                        foreach (string d in found)
                            targets.Add(new Target { Path = d, Mode = DcSrc.Dirs });
                    }
                    break;
                case DcSrc.Chromium:
                    foreach (string root in def.Paths)
                    {
                        if (!Directory.Exists(root)) continue;
                        string[] profiles = new string[0];
                        try { profiles = Directory.GetDirectories(root); }
                        catch { continue; }
                        foreach (string prof in profiles)
                        {
                            string pn = Path.GetFileName(prof);
                            if (pn != "Default" && !pn.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)) continue;
                            foreach (string cn in new string[] { "Cache", "CacheData", "Code Cache", "GPUCache" })
                            {
                                string cp = Path.Combine(prof, cn);
                                if (Directory.Exists(cp)) targets.Add(new Target { Path = cp, Mode = DcSrc.Dirs });
                            }
                        }
                    }
                    break;
                case DcSrc.Special:
                    targets.Add(new Target { Path = "", Mode = DcSrc.Special });
                    break;
            }
            // 同一路径去重（TEMP/TMP 可能相同，避免重复统计/删除）
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            List<Target> uniq = new List<Target>();
            foreach (Target t in targets)
            {
                string key = t.Path == null ? "" : t.Path.TrimEnd('\\');
                if (seen.ContainsKey(key)) continue;
                seen[key] = true;
                uniq.Add(t);
            }
            return uniq;
        }

        static void AddExistingDirs(string[] paths, List<Target> targets, DcSrc mode)
        {
            if (paths == null) return;
            foreach (string p in paths)
                if (!string.IsNullOrEmpty(p) && Directory.Exists(p))
                    targets.Add(new Target { Path = p, Mode = mode });
        }

        /// <summary>深度受限的目录名发现；命中后不再向下递归（避免进入缓存巨树）。</summary>
        static void DiscoverDirs(string dir, string[] names, int maxDepth, int depth, List<string> output)
        {
            if (depth > maxDepth) return;
            string[] sub = new string[0];
            try { sub = Directory.GetDirectories(dir); }
            catch { return; }
            foreach (string d in sub)
            {
                string name = "";
                try { name = Path.GetFileName(d); }
                catch { continue; }
                try
                {
                    if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch { continue; }
                bool match = false;
                foreach (string n in names)
                {
                    if (string.Equals(name, n, StringComparison.OrdinalIgnoreCase)) { match = true; break; }
                }
                if (match)
                {
                    output.Add(d);
                }
                else if (depth + 1 < maxDepth)
                {
                    DiscoverDirs(d, names, maxDepth, depth + 1, output);
                }
            }
        }

        // ---------- 扫描入口 ----------

        public static List<CleanItem> Scan()
        {
            List<CleanGroupDef> groups = BuildGroups();
            List<CleanLeafDef> leaves = BuildLeaves();
            Dictionary<string, CleanLeafDef> leafMap = new Dictionary<string, CleanLeafDef>(StringComparer.Ordinal);

            List<CleanItem> list = new List<CleanItem>();
            Dictionary<string, CleanItem> groupMap = new Dictionary<string, CleanItem>(StringComparer.Ordinal);

            foreach (CleanGroupDef g in groups)
            {
                CleanItem it = new CleanItem();
                it.Id = g.Id;
                it.Name = g.Name;
                it.Explain = g.Explain;
                it.Kind = g.Kind;
                list.Add(it);
                groupMap[g.Id] = it;
            }

            // 特殊项：卷影副本数量 / 休眠文件存在性需要额外探测
            int shadowCount = CountShadows();

            foreach (CleanLeafDef def in leaves)
            {
                leafMap[def.Id] = def;
                CleanItem parent = groupMap[def.Group];
                CleanChild ch = new CleanChild();
                ch.Id = def.Id;
                ch.Name = def.Name;
                ch.Software = def.Software;
                ch.Ftype = def.Ftype;
                ch.Note = def.Note;
                ch.Level = def.Level;
                ch.NeedAdmin = def.Admin;

                List<Target> targets = ResolveTargets(def);
                long size = 0;
                int files = 0;
                List<string> pathText = new List<string>();
                bool available = true;

                if (def.Src == DcSrc.Special)
                {
                    switch (def.Special)
                    {
                        case "shadow":
                            files = shadowCount;
                            ch.Path = "通过 vssadmin 枚举全部卷影副本";
                            ch.Note = shadowCount > 0
                                ? "检测到 " + shadowCount + " 个卷影副本（占用由系统管理）"
                                : "未检测到卷影副本或无权限枚举";
                            available = shadowCount > 0;
                            break;
                        case "hiberfil":
                            string hiber = Path.Combine(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\", "hiberfil.sys");
                            AddFileStat(ch, hiber);
                            ch.Path = hiber;
                            available = ch.Files > 0;
                            break;
                        case "recycle":
                            AddRecycleStat(ch);
                            ch.Path = "所有固定盘的 \\$Recycle.Bin";
                            break;
                        case "dism":
                            ch.Path = "Dism.exe /Online /Cleanup-Image /StartComponentCleanup";
                            available = true;
                            break;
                    }
                }
                else
                {
                    foreach (Target t in targets)
                    {
                        long s = 0;
                        int f = 0;
                        if (t.Mode == DcSrc.Files)
                        {
                            FileInfo fi = null;
                            try { fi = new FileInfo(t.Path); } catch { }
                            if (fi != null && fi.Exists) { s = fi.Length; f = 1; }
                            if (pathText.Count < 6) pathText.Add(t.Path);
                        }
                        else
                        {
                            StatTarget(t.Path, t.Mode, ref s, ref f);
                            if (pathText.Count < 6) pathText.Add(t.Path);
                        }
                        size += s;
                        files += f;
                    }
                    ch.Path = string.Join("；", pathText.ToArray());
                    if (targets.Count == 0) available = false;
                }

                ch.Size = size;
                ch.Files = files;
                ch.Available = available;
                parent.Children.Add(ch);
                parent.Size += size;
                parent.Files += files;
                if (def.Level > parent.Level) parent.Level = def.Level;
                if (def.Admin) parent.NeedAdmin = true;
            }

            // 组路径汇总（前 3 个叶子路径，避免超长）
            foreach (CleanItem it in list)
            {
                if (it.Children.Count == 0) continue;
                List<string> ps = new List<string>();
                foreach (CleanChild ch in it.Children)
                {
                    if (string.IsNullOrEmpty(ch.Path)) continue;
                    string[] parts = ch.Path.Split(new char[] { '；' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string p in parts)
                    {
                        if (ps.Count >= 3) break;
                        if (!ps.Contains(p)) ps.Add(p);
                    }
                    if (ps.Count >= 3) break;
                }
                it.Path = string.Join("；", ps.ToArray());
                if (it.Id == IdShadow) it.Path = "通过 vssadmin 枚举全部卷影副本";
                if (it.Id == IdDism) it.Path = "WinSxS 组件存储：执行时由 DISM 分析可清理量";
            }

            return list;
        }

        static void StatTarget(string path, DcSrc mode, ref long size, ref int files)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            if (mode == DcSrc.RootFiles)
            {
                string[] fs = new string[0];
                try { fs = Directory.GetFiles(path); }
                catch { return; }
                foreach (string f in fs)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        size += fi.Length; files++;
                    }
                    catch { }
                }
                return;
            }
            StatDir(path, ref size, ref files);
        }

        static void StatDir(string path, ref long size, ref int files)
        {
            Stack<string> dirs = new Stack<string>();
            dirs.Push(path);
            while (dirs.Count > 0)
            {
                string cur = dirs.Pop();
                string[] sub = new string[0];
                try { sub = Directory.GetDirectories(cur); }
                catch { continue; }
                foreach (string d in sub)
                {
                    try
                    {
                        if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                        dirs.Push(d);
                    }
                    catch { }
                }
                string[] fs = new string[0];
                try { fs = Directory.GetFiles(cur); }
                catch { continue; }
                foreach (string f in fs)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        size += fi.Length;
                        files++;
                    }
                    catch { }
                }
            }
        }

        static void AddFileStat(CleanChild item, string file)
        {
            try
            {
                if (File.Exists(file))
                {
                    FileInfo fi = new FileInfo(file);
                    item.Size += fi.Length;
                    item.Files += 1;
                }
            }
            catch { }
        }

        static void AddRecycleStat(CleanChild item)
        {
            DriveInfo[] drives;
            try { drives = DriveInfo.GetDrives(); }
            catch { return; }
            foreach (DriveInfo d in drives)
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string bin = Path.Combine(d.Name, "$Recycle.Bin");
                    if (!Directory.Exists(bin)) continue;
                    long size = 0;
                    int files = 0;
                    StatDir(bin, ref size, ref files);
                    item.Size += size;
                    item.Files += files;
                }
                catch { }
            }
        }

        static int CountShadows()
        {
            string output = "";
            try { DiskProc.RunCapture("vssadmin.exe", "list shadows", 15000, out output); }
            catch { return 0; }
            if (string.IsNullOrEmpty(output)) return 0;
            MatchCollection mc = Regex.Matches(output, @"\{[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}");
            return mc.Count;
        }

        // 供执行器使用的目录表（避免重新 BuildGroups 时环境差异）
        internal static List<CleanLeafDef> LeafCatalog()
        {
            return BuildLeaves();
        }
    }

    // ==================== 清理执行 ====================

    public static class DiskCleanRunner
    {
        static Dictionary<string, CleanLeafDef> _leafCache;

        static Dictionary<string, CleanLeafDef> LeafMap()
        {
            if (_leafCache == null)
            {
                _leafCache = new Dictionary<string, CleanLeafDef>(StringComparer.Ordinal);
                foreach (CleanLeafDef d in DiskCleanScanner.LeafCatalog()) _leafCache[d.Id] = d;
            }
            return _leafCache;
        }

        static Dictionary<string, List<string>> GroupLeaves()
        {
            Dictionary<string, List<string>> map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (CleanLeafDef d in DiskCleanScanner.LeafCatalog())
            {
                List<string> ids;
                if (!map.TryGetValue(d.Group, out ids)) { ids = new List<string>(); map[d.Group] = ids; }
                ids.Add(d.Id);
            }
            return map;
        }

        public static CleanResult Run(IList<string> ids, bool runDism, Action<string, string> log, Func<bool> cancel)
        {
            CleanResult r = new CleanResult();
            if (log == null) log = delegate(string id, string msg) { };
            if (cancel == null) cancel = delegate() { return false; };

            Dictionary<string, long> before = SnapFreeSpace();

            bool dismWanted = runDism;

            // 组 id 展开为叶子 id（去重、保序）
            List<string> leafIds = new List<string>();
            if (ids != null)
            {
                Dictionary<string, List<string>> gl = GroupLeaves();
                HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string raw in ids)
                {
                    if (string.IsNullOrEmpty(raw)) continue;
                    if (raw == DiskCleanScanner.IdDism) dismWanted = true;
                    List<string> kids;
                    if (gl.TryGetValue(raw, out kids))
                    {
                        foreach (string k in kids)
                            if (seen.Add(k)) leafIds.Add(k);
                    }
                    else if (LeafMap().ContainsKey(raw))
                    {
                        if (seen.Add(raw)) leafIds.Add(raw);
                    }
                }
            }

            foreach (string id in leafIds)
            {
                if (cancel())
                {
                    log(id, "已收到取消请求，当前项目结束后停止后续清理。");
                    r.Details.Add("用户取消：后续项目未执行");
                    break;
                }
                CleanLeafDef def;
                if (!LeafMap().TryGetValue(id, out def))
                {
                    log(id, "未知清理项，已跳过：" + id);
                    continue;
                }
                if (def.Special == "dism") { dismWanted = true; continue; }
                try
                {
                    RunLeaf(def, log, cancel, r);
                }
                catch (Exception ex)
                {
                    r.Failed++;
                    log(id, "项目执行异常：" + ex.Message);
                    r.Details.Add(id + " 异常：" + ex.Message);
                }
            }

            if (dismWanted && !cancel())
            {
                try { RunDism(log, r); }
                catch (Exception ex)
                {
                    r.Failed++;
                    log(DiskCleanScanner.IdDism, "DISM 执行异常：" + ex.Message);
                }
            }

            Dictionary<string, long> after = SnapFreeSpace();
            long freed = 0;
            foreach (KeyValuePair<string, long> kv in after)
            {
                long b;
                if (before.TryGetValue(kv.Key, out b))
                {
                    long delta = kv.Value - b;
                    if (delta > 0) freed += delta;
                }
            }
            r.FreedBytes = freed;
            log("__summary", "清理完成，各盘可用空间差值合计释放 " + Human(freed) +
                             "；删除文件 " + r.DeletedFiles + " 个，失败/跳过 " + r.Failed + " 项。");
            return r;
        }

        static void RunLeaf(CleanLeafDef def, Action<string, string> log, Func<bool> cancel, CleanResult r)
        {
            // 特殊项
            if (def.Src == DcSrc.Special)
            {
                switch (def.Special)
                {
                    case "recycle": EmptyRecycleBin(log, r); return;
                    case "shadow": DeleteShadows(log, r); return;
                    case "hiberfil":
                        if (PowerKit.PowerCore.SetHibernate(false, delegate(string m) { log(def.Id, m); }))
                            log(def.Id, "休眠已关闭，hiberfil.sys 将由系统自动移除。");
                        else
                            log(def.Id, "关闭休眠失败（可能需要管理员权限），未删除休眠文件。");
                        return;
                }
            }

            List<Target> targets = DiskCleanScanner.ResolveTargets(def);
            bool serviceStopped = false;
            ServiceController sc = null;
            if (def.StopService)
            {
                try
                {
                    sc = new ServiceController("wuauserv");
                    sc.Refresh();
                    if (sc.Status == ServiceControllerStatus.Running)
                    {
                        log(def.Id, "正在停止 Windows Update 服务（wuauserv）……");
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                        serviceStopped = true;
                    }
                }
                catch (Exception ex)
                {
                    log(def.Id, "停止 wuauserv 失败：" + ShortErr(ex.Message) + "（仍尝试清理）");
                }
            }

            try
            {
                foreach (Target t in targets)
                {
                    if (cancel()) break;
                    switch (t.Mode)
                    {
                        case DcSrc.Files:
                            DeleteOneFile(t.Path, def.Id, log, r);
                            break;
                        case DcSrc.RootFiles:
                            ClearRootFiles(t.Path, def.Id, log, cancel, r);
                            break;
                        case DcSrc.Tree:
                            DeleteTree(t.Path, def.Id, log, r);
                            break;
                        default:
                            ClearDirContents(t.Path, def.Id, log, cancel, r);
                            break;
                    }
                }
                log(def.Id, def.Name + " 处理完成。");
            }
            finally
            {
                if (def.StopService && serviceStopped && sc != null)
                {
                    try
                    {
                        sc.Refresh();
                        if (sc.Status != ServiceControllerStatus.Running)
                        {
                            log(def.Id, "正在重新启动 wuauserv ……");
                            sc.Start();
                            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                        }
                    }
                    catch (Exception ex)
                    {
                        log(def.Id, "wuauserv 未能自动恢复，请手动启动：" + ShortErr(ex.Message));
                    }
                    finally { try { sc.Close(); } catch { } }
                }
            }
        }

        // 解析器在 Scanner 类内，直接公开调用

        // ---------------- 目录 / 文件删除 ----------------

        static void ClearDirContents(string dir, string id, Action<string, string> log,
                                     Func<bool> cancel, CleanResult r)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            List<string> allDirs = new List<string>();
            Stack<string> stack = new Stack<string>();
            stack.Push(dir);
            bool aborted = false;
            while (stack.Count > 0)
            {
                if (cancel()) { aborted = true; break; }
                string cur = stack.Pop();
                string[] sub = new string[0];
                try { sub = Directory.GetDirectories(cur); }
                catch { }
                foreach (string d in sub)
                {
                    try
                    {
                        if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(d);
                        allDirs.Add(d);
                    }
                    catch { }
                }
                string[] fs = new string[0];
                try { fs = Directory.GetFiles(cur); }
                catch { }
                foreach (string f in fs)
                {
                    if (cancel()) { aborted = true; break; }
                    DeleteOneFile(f, id, log, r);
                }
                if (aborted) break;
            }
            allDirs.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            foreach (string d in allDirs)
            {
                try { if (Directory.Exists(d)) Directory.Delete(d, false); }
                catch { }
            }
            if (aborted) log(id, "目录清理被取消：" + dir);
        }

        static void ClearRootFiles(string dir, string id, Action<string, string> log,
                                   Func<bool> cancel, CleanResult r)
        {
            if (!Directory.Exists(dir)) return;
            string[] fs = new string[0];
            try { fs = Directory.GetFiles(dir); }
            catch { return; }
            foreach (string f in fs)
            {
                if (cancel()) break;
                DeleteOneFile(f, id, log, r);
            }
        }

        static void DeleteTree(string dir, string id, Action<string, string> log, CleanResult r)
        {
            if (!Directory.Exists(dir)) { log(id, "目录不存在，无需处理。"); return; }
            log(id, "正在删除整棵目录（文件较多时可能需要数分钟）……");
            try
            {
                Directory.Delete(dir, true);
                r.Details.Add(dir + " 已删除");
                return;
            }
            catch (Exception ex)
            {
                log(id, "直接删除失败：" + ShortErr(ex.Message) + "，尝试 robocopy 镜像清空……");
            }
            // 兜底：robocopy 空目录镜像（对超长路径/占用较少时有效）
            string empty = Path.Combine(Path.GetTempPath(), "opsdc_empty_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(empty);
                string output = "";
                int code = DiskProc.RunCapture("robocopy.exe",
                    "\"" + empty + "\" \"" + dir + "\" /MIR /MT:32 /R:1 /W:1 /NFL /NDL /NP /NJH /NJS",
                    900000, out output);
                log(id, "robocopy 返回码 " + code + "（0-7 为正常）。");
                try { Directory.Delete(empty, false); } catch { }
            }
            catch (Exception ex)
            {
                r.Failed++;
                log(id, "robocopy 兜底失败：" + ShortErr(ex.Message));
            }
            if (Directory.Exists(dir))
            {
                try { Directory.Delete(dir, true); } catch { }
                if (Directory.Exists(dir))
                {
                    r.Failed++;
                    log(id, "目录未能完全删除（可能被占用或需要管理员权限）。");
                }
            }
        }

        static void DeleteOneFile(string f, string id, Action<string, string> log, CleanResult r)
        {
            try
            {
                try { File.SetAttributes(f, FileAttributes.Normal); }
                catch { }
                File.Delete(f);
                r.DeletedFiles++;
            }
            catch (Exception ex)
            {
                r.Failed++;
                if (r.Failed <= 30)
                    log(id, "跳过（被占用或无权限）：" + Path.GetFileName(f) + " —— " + ShortErr(ex.Message));
            }
        }

        // ---------------- 回收站 ----------------

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        const uint SHERB_NOCONFIRMATION = 0x00000001;
        const uint SHERB_NOPROGRESSUI = 0x00000002;
        const uint SHERB_NOSOUND = 0x00000004;

        static void EmptyRecycleBin(Action<string, string> log, CleanResult r)
        {
            int hr = SHEmptyRecycleBin(IntPtr.Zero, null,
                SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
            if (hr == 0)
            {
                r.Details.Add("回收站已清空");
                log(DiskCleanScanner.IdRecycle, "回收站已清空。");
            }
            else
            {
                r.Failed++;
                log(DiskCleanScanner.IdRecycle, "回收站返回错误码 0x" + hr.ToString("X8") +
                    "，部分盘可能因权限不足未清空（可手动右键回收站→清空回收站）。");
            }
        }

        // ---------------- 卷影副本 ----------------

        static void DeleteShadows(Action<string, string> log, CleanResult r)
        {
            string output;
            int code = DiskProc.RunCapture("vssadmin.exe", "delete shadows /all /quiet", 120000, out output);
            if (code == 0)
            {
                r.Details.Add("卷影副本已删除");
                log(DiskCleanScanner.IdShadow, "全部卷影副本已删除。");
            }
            else
            {
                r.Failed++;
                log(DiskCleanScanner.IdShadow, "vssadmin 删除失败（退出码 " + code + "），需要管理员权限；输出：" +
                    Compact(output, 200));
            }
        }

        // ---------------- DISM ----------------

        static void RunDism(Action<string, string> log, CleanResult r)
        {
            log(DiskCleanScanner.IdDism, "开始 DISM 组件存储清理（StartComponentCleanup），可能耗时较长，请耐心等待……");
            int code = DiskProc.RunLive("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup",
                1800000,
                delegate(string line) { log(DiskCleanScanner.IdDism, line); });
            if (code == 0)
            {
                r.Details.Add("DISM 组件清理完成");
                log(DiskCleanScanner.IdDism, "DISM 组件存储清理完成。");
            }
            else
            {
                r.Failed++;
                log(DiskCleanScanner.IdDism, "DISM 退出码 " + code + "（非 0 通常表示需要管理员权限或组件存储已被清理）。");
            }
        }

        // ---------------- 空间差值 ----------------

        static Dictionary<string, long> SnapFreeSpace()
        {
            Dictionary<string, long> d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (DriveInfo dr in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (dr.DriveType == DriveType.Fixed && dr.IsReady)
                            d[dr.Name] = dr.AvailableFreeSpace;
                    }
                    catch { }
                }
            }
            catch { }
            return d;
        }

        public static string Human(long bytes)
        {
            if (bytes < 0) return "-";
            if (bytes < 1024) return bytes + " B";
            double v = bytes;
            string[] u = new string[] { "KB", "MB", "GB", "TB" };
            int i = -1;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(v >= 100 ? "0" : "0.0") + " " + u[i];
        }

        static string ShortErr(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 120 ? s.Substring(0, 120) + "…" : s;
        }

        static string Compact(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }
    }

    // ==================== 进程执行公共 ====================

    internal static class DiskProc
    {
        public static int RunCapture(string file, string args, int timeoutMs, out string output)
        {
            StringBuilder sb = new StringBuilder();
            int code = Run(file, args, timeoutMs, null, sb);
            output = sb.ToString();
            return code;
        }

        public static int RunLive(string file, string args, int timeoutMs, Action<string> line)
        {
            return Run(file, args, timeoutMs, line, null);
        }

        static int Run(string file, string args, int timeoutMs, Action<string> line, StringBuilder capture)
        {
            Process p = null;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                try { psi.StandardOutputEncoding = Encoding.GetEncoding(936); } catch { }
                try { psi.StandardErrorEncoding = Encoding.GetEncoding(936); } catch { }

                p = new Process();
                p.StartInfo = psi;
                p.EnableRaisingEvents = true;
                if (line != null || capture != null)
                {
                    p.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        if (capture != null) lock (capture) { capture.AppendLine(e.Data); }
                        if (line != null) { try { line(e.Data); } catch { } }
                    };
                    p.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data == null) return;
                        if (capture != null) lock (capture) { capture.AppendLine(e.Data); }
                        if (line != null) { try { line(e.Data); } catch { } }
                    };
                }
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    if (capture != null) lock (capture) { capture.AppendLine("（命令超时，已终止）"); }
                    return -1;
                }
                return p.ExitCode;
            }
            catch (Exception ex)
            {
                if (capture != null) capture.AppendLine("执行失败：" + ex.Message);
                return -1;
            }
            finally
            {
                if (p != null) p.Dispose();
            }
        }
    }
}
