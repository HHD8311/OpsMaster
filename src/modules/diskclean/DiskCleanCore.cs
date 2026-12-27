// ============================================================
//  磁盘清理（DiskCleaner）—— 扫描 / 删除 / 回收站 / 服务控制 / DISM
//  数据契约与网页版 diskclean 模块一致（id / 中文名 / 等级 / 解释）。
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
    }

    public class CleanResult
    {
        public long FreedBytes;
        public int DeletedFiles;
        public int Failed;
        public List<string> Details = new List<string>();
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

        public static List<CleanItem> Scan()
        {
            List<CleanItem> list = new List<CleanItem>();

            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string sysDrive = Path.GetPathRoot(win);
            if (string.IsNullOrEmpty(sysDrive)) sysDrive = "C:\\";

            // ① 用户临时文件 %TEMP%
            string tempUser = Path.GetTempPath();
            list.Add(Mk(IdTempUser, "用户临时文件", tempUser, CleanLevel.Safe, false, "临时目录",
                "当前登录用户的临时文件目录（%TEMP%，通常位于 AppData\\Local\\Temp）。安装程序、解压软件、浏览器等运行时产生的临时文件都会堆在这里，是最常见的“空间杀手”。删除后不影响已安装软件和个人文档；正在运行的程序占用的文件会自动跳过。这些文件可由系统或软件随时重新生成，无需恢复。建议定期清理。"));
            AddDirStat(list[list.Count - 1], tempUser);

            // ② Windows 临时文件
            string tempWin = Path.Combine(win, "Temp");
            list.Add(Mk(IdTempWindows, "Windows 临时文件", tempWin, CleanLevel.Safe, false, "系统目录",
                "Windows 系统临时目录（C:\\Windows\\Temp），存放系统级安装、更新与运行过程中产生的临时文件。删除只影响临时数据，不影响系统功能；被系统服务占用的文件会自动跳过。无需恢复。普通权限下部分受保护文件会跳过，以管理员身份运行可清理得更彻底。"));
            AddDirStat(list[list.Count - 1], tempWin);

            // ③ 缩略图与图标缓存
            string explorerDir = Path.Combine(localApp, @"Microsoft\Windows\Explorer");
            CleanItem thumb = Mk(IdThumbnails, "缩略图与图标缓存",
                Path.Combine(explorerDir, "thumbcache_*.db") + "；" + Path.Combine(explorerDir, "IconCache.db"),
                CleanLevel.Safe, false, "缓存文件",
                "资源管理器的缩略图与图标缓存（thumbcache_*.db、IconCache.db）。浏览图片/文档文件夹时，Windows 会把缩略图缓存起来以加快打开速度。删除后系统会在下次浏览文件夹时自动重建，首次打开图片较多的文件夹可能稍慢。不会删除任何图片、文档本身，无需恢复。");
            AddThumbStat(thumb, explorerDir);
            list.Add(thumb);

            // ④ DirectX 着色器缓存
            string d3d = Path.Combine(localApp, "D3DSCache");
            list.Add(Mk(IdDxcache, "DirectX 着色器缓存", d3d, CleanLevel.Safe, false, "缓存目录",
                "DirectX 着色器缓存（%LOCALAPPDATA%\\D3DSCache）。游戏和 3D 应用首次运行时编译的着色器会缓存于此，避免重复编译。删除后游戏下次启动会重新编译着色器，可能出现短暂加载变慢或卡顿，但不影响存档与设置。无需恢复。建议磁盘紧张或游戏出现花屏、卡顿异常时再清理。"));
            AddDirStat(list[list.Count - 1], d3d);

            // ⑤ Windows 错误报告
            string wer1 = Path.Combine(programData, @"Microsoft\Windows\WER");
            string wer2 = Path.Combine(localApp, @"Microsoft\Windows\WER");
            CleanItem wer = Mk(IdWer, "Windows 错误报告", wer1 + "；" + wer2, CleanLevel.Safe, false, "错误报告",
                "Windows 错误报告（WER）队列与归档：程序崩溃时收集的故障报告与转储，分布在 ProgramData 与当前用户目录下的 Microsoft\\Windows\\WER。删除不影响系统运行，但若近期正在排查软件崩溃问题，建议先保留。无需恢复。确认没有需要上报或分析的崩溃后可清理。");
            AddDirStat(wer, wer1);
            AddDirStat(wer, wer2);
            list.Add(wer);

            // ⑥ 传递优化缓存
            string delivery = Path.Combine(win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache");
            list.Add(Mk(IdDelivery, "传递优化缓存", delivery, CleanLevel.Safe, false, "更新缓存",
                "传递优化（Delivery Optimization）下载缓存：Windows 更新与 Microsoft Store 下载的安装包分片缓存。清理不会影响已安装的更新和应用，系统需要时会重新下载。无需恢复。更新安装完成后清理通常可释放较多空间（需要管理员权限访问该目录，非提权时可能统计为 0）。"));
            AddDirStat(list[list.Count - 1], delivery);

            // ⑦ Edge / Chrome 缓存（仅缓存子目录）
            List<string> browserDirs = CollectBrowserCacheDirs(localApp);
            CleanItem browser = Mk(IdBrowserCache, "Edge / Chrome 浏览器缓存",
                "Edge、Chrome 用户数据下的 Cache / CacheData / Code Cache / GPUCache",
                CleanLevel.Safe, false, "浏览器缓存",
                "Edge / Chrome 浏览器的网页缓存目录，仅统计 Cache、CacheData、Code Cache、GPUCache 子目录，包含网页图片、脚本等临时资源。本项不触碰收藏夹、密码、Cookie、浏览历史与登录状态。清理后首次访问网站会稍慢，缓存会自动重建，无需恢复。建议关闭浏览器后清理，占用中的文件会自动跳过。");
            foreach (string d in browserDirs) AddDirStat(browser, d);
            list.Add(browser);

            // ⑧ 回收站
            CleanItem recycle = Mk(IdRecycle, "回收站", "所有固定盘的 \\$Recycle.Bin", CleanLevel.Safe, false, "回收站",
                "所有固定盘回收站中已删除的文件（各盘 $Recycle.Bin）。清空后文件将无法从回收站还原，也无法通过普通方式恢复；执行前请确认回收站里没有误删的重要文件。建议先打开回收站检查，再执行清理。");
            AddRecycleStat(recycle);
            list.Add(recycle);

            // ⑨ Windows 更新下载缓存（谨慎 / 管理员）
            string sd = Path.Combine(win, @"SoftwareDistribution\Download");
            list.Add(Mk(IdUpdateCache, "Windows 更新下载缓存", sd, CleanLevel.Warn, true, "更新缓存",
                "Windows 更新下载缓存（C:\\Windows\\SoftwareDistribution\\Download），存放已下载的更新安装包与临时文件，更新安装完成后即可清理。清理时会先停止 Windows Update 服务（wuauserv），完成后自动重新启动，不会删除已安装的更新。需要管理员权限。建议在更新完成并重启电脑后执行。"));
            AddDirStat(list[list.Count - 1], sd);

            // ⑩ Prefetch（谨慎）
            string prefetch = Path.Combine(win, "Prefetch");
            list.Add(Mk(IdPrefetch, "预读取文件 Prefetch", prefetch, CleanLevel.Warn, true, "系统目录",
                "预读取目录 C:\\Windows\\Prefetch。Windows 在此记录程序启动轨迹以加速开机和软件启动。清理后系统会在后续运行中重新生成记录，短期内首次启动软件可能略慢，不影响功能与稳定性。需要管理员权限才能删除受保护文件。固态硬盘上收益有限，可酌情清理。"));
            AddDirStat(list[list.Count - 1], prefetch, true);

            // ⑪ 内存转储（谨慎 / 管理员）
            string memoryDmp = Path.Combine(sysDrive, "MEMORY.DMP");
            string minidump = Path.Combine(win, "Minidump");
            CleanItem dumps = Mk(IdDumps, "内存转储（蓝屏日志）", memoryDmp + "；" + minidump, CleanLevel.Warn, true, "故障转储",
                "系统崩溃内存转储：C:\\MEMORY.DMP（完整内核转储，常达数 GB）与 C:\\Windows\\Minidump 小型转储。它们只在蓝屏或异常重启时生成，删除不影响系统运行；但若近期需要排查蓝屏故障，请先保留或导出分析。需要管理员权限。确认没有待分析的崩溃问题后再清理。");
            AddFileStat(dumps, memoryDmp);
            AddDirStat(dumps, minidump);
            list.Add(dumps);

            // ⑫ 旧系统日志（谨慎）
            string logsCbs = Path.Combine(win, @"Logs\CBS");
            string logsDism = Path.Combine(win, @"Logs\DISM");
            CleanItem logs = Mk(IdLogsOld, "旧系统日志（CBS / DISM）", logsCbs + "；" + logsDism, CleanLevel.Warn, true, "系统日志",
                "Windows 组件服务旧日志：C:\\Windows\\Logs\\CBS、DISM 等。CBS/DISM 日志记录系统组件更新与修复过程，长期累积可能占用可观空间。删除旧日志不影响系统运行，正在写入的日志文件会被跳过。需要管理员权限。系统运行稳定时可清理；若正在执行系统修复，请勿清理。");
            AddDirStat(logs, logsCbs);
            AddDirStat(logs, logsDism);
            list.Add(logs);

            // ⑬ Windows.old（高风险）
            string oldWin = Path.Combine(sysDrive, "Windows.old");
            list.Add(Mk(IdWindowsOld, "Windows.old 旧系统", oldWin, CleanLevel.Danger, true, "旧系统副本",
                "系统升级或大版本更新后保留的旧 Windows 副本（通常十几 GB 以上），用于在升级后约 10 天内回退到旧版本。删除后将无法卸载更新或回退到上一版本系统，且不可恢复。建议确认新系统运行稳定、不再需要回退后再清理；也可使用系统自带“磁盘清理 → 清理系统文件 → 以前的 Windows 安装”。需要管理员权限。"));
            AddDirStat(list[list.Count - 1], oldWin);

            // ⑭ 卷影副本（高风险 / 管理员）
            CleanItem shadow = Mk(IdShadow, "系统还原点 / 卷影副本", "通过 vssadmin 枚举全部卷影副本", CleanLevel.Danger, true, "还原点",
                "卷影副本与系统还原点（通过 vssadmin 枚举与删除）。每个还原点都会占用磁盘空间；删除后将无法使用系统还原、“以前的版本”或文件历史恢复到之前状态，操作不可恢复。需要管理员权限；本操作会删除全部卷影副本。建议先确认系统当前稳定，可先在“系统保护”中保留最新还原点。");
            int shadowCount = CountShadows();
            shadow.Files = shadowCount;
            shadow.Size = 0;
            if (shadowCount > 0) shadow.Path = "检测到 " + shadowCount + " 个卷影副本（具体占用由系统管理）";
            list.Add(shadow);

            // ⑮ 休眠文件（高风险，联动电源模块）
            string hiber = Path.Combine(sysDrive, "hiberfil.sys");
            CleanItem hiberItem = Mk(IdHiberfil, "休眠文件 hiberfil.sys", hiber, CleanLevel.Danger, true, "休眠文件",
                "休眠文件 C:\\hiberfil.sys，大小通常与物理内存相当（数 GB），启用休眠或快速启动时由系统自动创建。本项不直接删除文件，而是执行 powercfg /hibernate off 关闭休眠（由电源管理模块 PowerCore 执行），系统随后自动移除该文件；关闭后休眠与快速启动将不可用，开机可能略慢，可随时在电源管理中重新开启。需要管理员权限。台式机或从不使用休眠的设备可关闭。");
            AddFileStat(hiberItem, hiber);
            list.Add(hiberItem);

            // ⑯ 组件存储清理 DISM（谨慎，非目录）
            list.Add(Mk(IdDism, "组件存储清理（DISM）", "WinSxS 组件存储：执行时由 DISM 分析可清理量", CleanLevel.Warn, true, "组件存储",
                "组件存储清理（WinSxS）：非目录项，扫描时不计算大小。执行 DISM /Online /Cleanup-Image /StartComponentCleanup 清理被取代的系统组件，通常耗时数分钟到数十分钟。清理后已安装的更新将无法卸载（不影响正常使用），结果不可恢复。需要管理员权限。建议系统更新安装完成并重启后执行，过程中不要关闭程序。"));

            return list;
        }

        static CleanItem Mk(string id, string name, string path, CleanLevel level, bool admin, string kind, string explain)
        {
            CleanItem it = new CleanItem();
            it.Id = id;
            it.Name = name;
            it.Path = path;
            it.Level = level;
            it.NeedAdmin = admin;
            it.Kind = kind;
            it.Explain = explain;
            return it;
        }

        // ---------------- 体积统计（后台线程可跑；无权限跳过；跳过重解析点） ----------------

        static void AddDirStat(CleanItem item, string path, bool rootFilesOnly = false)
        {
            if (item == null || string.IsNullOrEmpty(path) || !Directory.Exists(path)) return;
            long size = 0;
            int files = 0;
            StatDir(path, rootFilesOnly, ref size, ref files);
            item.Size += size;
            item.Files += files;
        }

        static void StatDir(string path, bool rootFilesOnly, ref long size, ref int files)
        {
            Stack<string> dirs = new Stack<string>();
            dirs.Push(path);
            while (dirs.Count > 0)
            {
                string cur = dirs.Pop();
                if (!rootFilesOnly)
                {
                    // 子目录压栈（跳过重解析点，避免循环/越界）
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

        static void AddFileStat(CleanItem item, string file)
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

        static void AddThumbStat(CleanItem item, string dir)
        {
            if (!Directory.Exists(dir)) return;
            string[] patterns = new string[] { "thumbcache_*.db", "iconcache*.db" };
            foreach (string pat in patterns)
            {
                string[] fs = new string[0];
                try { fs = Directory.GetFiles(dir, pat); }
                catch { continue; }
                foreach (string f in fs)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        item.Size += fi.Length;
                        item.Files++;
                    }
                    catch { }
                }
            }
        }

        public static List<string> CollectBrowserCacheDirs(string localApp)
        {
            List<string> result = new List<string>();
            string[] roots = new string[] {
                Path.Combine(localApp, @"Microsoft\Edge\User Data"),
                Path.Combine(localApp, @"Google\Chrome\User Data")
            };
            string[] cacheNames = new string[] { "Cache", "CacheData", "Code Cache", "GPUCache" };
            foreach (string root in roots)
            {
                if (!Directory.Exists(root)) continue;
                string[] profiles = new string[0];
                try { profiles = Directory.GetDirectories(root); }
                catch { continue; }
                foreach (string prof in profiles)
                {
                    foreach (string cn in cacheNames)
                    {
                        string p = Path.Combine(prof, cn);
                        if (Directory.Exists(p)) result.Add(p);
                    }
                }
            }
            return result;
        }

        static void AddRecycleStat(CleanItem item)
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
                    StatDir(bin, false, ref size, ref files);
                    item.Size += size;
                    item.Files += files;
                }
                catch { }
            }
        }

        static int CountShadows()
        {
            string output = "";
            try
            {
                DiskProc.RunCapture("vssadmin.exe", "list shadows", 15000, out output);
            }
            catch { return 0; }
            if (string.IsNullOrEmpty(output)) return 0;
            MatchCollection mc = Regex.Matches(output, @"\{[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}");
            return mc.Count;
        }
    }

    // ==================== 清理执行 ====================

    public static class DiskCleanRunner
    {
        public static CleanResult Run(IList<string> ids, bool runDism, Action<string, string> log, Func<bool> cancel)
        {
            CleanResult r = new CleanResult();
            if (log == null) log = delegate(string id, string msg) { };
            if (cancel == null) cancel = delegate() { return false; };

            Dictionary<string, long> before = SnapFreeSpace();

            bool dismWanted = runDism;
            if (ids != null)
            {
                foreach (string id in ids)
                {
                    if (id == DiskCleanScanner.IdDism) dismWanted = true;
                }
            }

            if (ids != null)
            {
                foreach (string id in ids)
                {
                    if (cancel())
                    {
                        log(id, "已收到取消请求，当前项目结束后停止后续清理。");
                        r.Details.Add("用户取消：后续项目未执行");
                        break;
                    }
                    if (id == DiskCleanScanner.IdDism) continue; // 统一由 dismWanted 处理
                    try
                    {
                        RunOne(id, log, cancel, r);
                    }
                    catch (Exception ex)
                    {
                        r.Failed++;
                        log(id, "项目执行异常：" + ex.Message);
                        r.Details.Add(id + " 异常：" + ex.Message);
                    }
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

        static void RunOne(string id, Action<string, string> log, Func<bool> cancel, CleanResult r)
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string sysDrive = Path.GetPathRoot(win);
            if (string.IsNullOrEmpty(sysDrive)) sysDrive = "C:\\";

            switch (id)
            {
                case DiskCleanScanner.IdTempUser:
                    ClearDirContents(Path.GetTempPath(), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdTempWindows:
                    ClearDirContents(Path.Combine(win, "Temp"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdThumbnails:
                    ClearThumbnails(Path.Combine(localApp, @"Microsoft\Windows\Explorer"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdDxcache:
                    ClearDirContents(Path.Combine(localApp, "D3DSCache"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdWer:
                    ClearDirContents(Path.Combine(programData, @"Microsoft\Windows\WER"), id, log, cancel, r);
                    ClearDirContents(Path.Combine(localApp, @"Microsoft\Windows\WER"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdDelivery:
                    ClearDirContents(Path.Combine(win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdBrowserCache:
                    List<string> dirs = DiskCleanScanner.CollectBrowserCacheDirs(localApp);
                    foreach (string d in dirs) ClearDirContents(d, id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdRecycle:
                    EmptyRecycleBin(log, r);
                    break;
                case DiskCleanScanner.IdUpdateCache:
                    ClearUpdateCache(Path.Combine(win, @"SoftwareDistribution\Download"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdPrefetch:
                    ClearRootFiles(Path.Combine(win, "Prefetch"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdDumps:
                    DeleteOneFile(Path.Combine(sysDrive, "MEMORY.DMP"), id, log, r);
                    ClearDirContents(Path.Combine(win, "Minidump"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdLogsOld:
                    ClearDirContents(Path.Combine(win, @"Logs\CBS"), id, log, cancel, r);
                    ClearDirContents(Path.Combine(win, @"Logs\DISM"), id, log, cancel, r);
                    break;
                case DiskCleanScanner.IdWindowsOld:
                    DeleteWindowsOld(Path.Combine(sysDrive, "Windows.old"), id, log, r);
                    break;
                case DiskCleanScanner.IdShadow:
                    DeleteShadows(log, r);
                    break;
                case DiskCleanScanner.IdHiberfil:
                    if (PowerKit.PowerCore.SetHibernate(false, delegate(string m) { log(id, m); }))
                        log(id, "休眠已关闭，hiberfil.sys 将由系统自动移除。");
                    else
                        log(id, "关闭休眠失败（可能需要管理员权限），未删除休眠文件。");
                    break;
                default:
                    log(id, "未知清理项，已跳过：" + id);
                    break;
            }
        }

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
            // 自底向上删除已清空的子目录（删不掉的保留，不计数为失败）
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

        static void ClearThumbnails(string dir, string id, Action<string, string> log,
                                    Func<bool> cancel, CleanResult r)
        {
            if (!Directory.Exists(dir)) return;
            string[] patterns = new string[] { "thumbcache_*.db", "iconcache*.db" };
            foreach (string pat in patterns)
            {
                string[] fs = new string[0];
                try { fs = Directory.GetFiles(dir, pat); }
                catch { continue; }
                foreach (string f in fs)
                {
                    if (cancel()) return;
                    DeleteOneFile(f, id, log, r);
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

        static void DeleteWindowsOld(string dir, string id, Action<string, string> log, CleanResult r)
        {
            if (!Directory.Exists(dir)) { log(id, "未发现 Windows.old"); return; }
            log(id, "正在删除 Windows.old（文件较多，可能需要数分钟）……");
            try
            {
                Directory.Delete(dir, true);
                r.Details.Add("Windows.old 已删除");
                log(id, "Windows.old 删除完成。");
            }
            catch (Exception ex)
            {
                r.Failed++;
                log(id, "直接删除失败：" + ShortErr(ex.Message));
                log(id, "建议改用系统自带工具：cleanmgr → 清理系统文件 → 勾选“以前的 Windows 安装”。");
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
                // 常见：0x80070005 拒绝访问（其他用户的回收站）、0x8000FFFF 部分失败
                r.Failed++;
                log(DiskCleanScanner.IdRecycle, "回收站清理返回错误码 0x" + hr.ToString("X8") +
                    "，部分盘的回收站可能因权限不足未清空（可手动右键回收站→清空回收站）。");
            }
        }

        // ---------------- Windows 更新缓存（停启 wuauserv） ----------------

        static void ClearUpdateCache(string dir, string id, Action<string, string> log,
                                     Func<bool> cancel, CleanResult r)
        {
            bool wasRunning = false;
            ServiceController sc = null;
            try
            {
                sc = new ServiceController("wuauserv");
                sc.Refresh();
                wasRunning = sc.Status == ServiceControllerStatus.Running;
                if (wasRunning)
                {
                    log(id, "正在停止 Windows Update 服务（wuauserv）……");
                    try
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                    }
                    catch (Exception ex)
                    {
                        log(id, "停止 wuauserv 失败：" + ShortErr(ex.Message) + "（仍尝试清理，占用文件将跳过）");
                    }
                }
                ClearDirContents(dir, id, log, cancel, r);
            }
            catch (Exception ex)
            {
                r.Failed++;
                log(id, "更新缓存清理失败：" + ShortErr(ex.Message) + "（需要管理员权限）");
            }
            finally
            {
                if (sc != null)
                {
                    try
                    {
                        // 仅当清理前服务确实在运行时才恢复，避免改变用户原有状态
                        if (wasRunning)
                        {
                            sc.Refresh();
                            if (sc.Status != ServiceControllerStatus.Running)
                            {
                                log(id, "正在重新启动 wuauserv ……");
                                sc.Start();
                                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        log(id, "wuauserv 未能自动恢复，请手动到服务管理器启动：" + ShortErr(ex.Message));
                    }
                    finally { sc.Close(); }
                }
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

        // ---------------- 空间差值（权威释放量） ----------------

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
