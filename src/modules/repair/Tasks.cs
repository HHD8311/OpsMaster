using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace WinSysRepair
{
    public enum RiskLevel
    {
        Safe,       // 安全，可放心执行
        Caution,    // 会重启 / 短暂断网 / 清理缓存
        Sensitive   // 影响面较大，会把组件恢复到默认状态
    }

    public class RepairTask
    {
        public string Group;
        public string Name;
        public string Detail;
        public RiskLevel Risk;
        public bool NeedReboot;
        public bool DefaultChecked;
        public Func<RepairContext, int> Run;

        public string RiskText
        {
            get
            {
                if (Risk == RiskLevel.Safe) return "安全";
                if (Risk == RiskLevel.Caution) return "注意";
                return "谨慎";
            }
        }

        public string Display
        {
            get
            {
                string s = Name;
                if (Risk != RiskLevel.Safe) s = s + "  [" + RiskText + "]";
                if (NeedReboot) s = s + "  (需重启)";
                return s;
            }
        }
    }

    public static class TaskCatalog
    {
        public const string G_SFC = "一、系统文件与组件存储";
        public const string G_DISK = "二、磁盘与文件系统";
        public const string G_NET = "三、网络与连接";
        public const string G_WU = "四、Windows 更新组件";
        public const string G_SVC = "五、系统服务与 WMI";
        public const string G_SHELL = "六、外壳 / 策略 / 时间 / 电源";
        public const string G_DIAG = "七、系统保护与诊断";
        public const string G_DESK = "八、桌面 / 快捷方式 / 图标";

        public static List<RepairTask> Build()
        {
            List<RepairTask> list = new List<RepairTask>();

            // ---------------- 一、系统文件与组件存储 ----------------
            list.Add(Make(G_SFC, "系统文件完整性扫描与修复 (SFC)",
                "运行 sfc /scannow，逐文件校验 %SystemRoot%\\System32 等受保护文件，发现损坏或版本错误时用组件存储中的正确副本替换。",
                RiskLevel.Safe, false, true, Sfc));

            list.Add(Make(G_SFC, "组件存储健康检查 (DISM CheckHealth)",
                "快速读取组件存储的标记位，判断映像是否存在需要修复的损坏，耗时短。",
                RiskLevel.Safe, false, true, DismCheckHealth));

            list.Add(Make(G_SFC, "组件存储深度扫描 (DISM ScanHealth)",
                "完整扫描 WinSxS 组件存储，比对哈希定位损坏的组件。耗时数分钟到数十分钟，本身不修改系统。",
                RiskLevel.Safe, false, true, DismScanHealth));

            list.Add(Make(G_SFC, "组件存储修复 (DISM RestoreHealth)",
                "从 Windows Update / 本地源下载正确的组件副本，修复被 SFC 无法解决的组件存储损坏。这是解决 SFC 报错、更新失败、0x800f081f 类问题的关键一步。",
                RiskLevel.Safe, false, true, DismRestoreHealth));

            list.Add(Make(G_SFC, "修复后复扫确认",
                "DISM 修复完成后再次运行 sfc /scannow，确认所有受保护文件均已恢复为正确版本。",
                RiskLevel.Safe, false, false, SfcRescan));

            // ---------------- 二、磁盘与文件系统 ----------------
            list.Add(Make(G_DISK, "系统盘在线错误扫描 (chkdsk /scan)",
                "在系统运行状态下只读扫描文件系统元数据与坏簇索引，不修改任何数据，可提前发现潜在磁盘错误。",
                RiskLevel.Safe, false, true, ChkdskScan));

            list.Add(Make(G_DISK, "标记系统盘，下次启动时完整检查",
                "设置卷脏位，使系统在下次重启时对系统盘执行 chkdsk /f 完整修复。开机检查阶段可能持续较长时间，请预留时间。",
                RiskLevel.Caution, true, false, ChkdskSchedule));

            list.Add(Make(G_DISK, "清理临时文件与更新残留",
                "递归清理 用户临时目录、Windows\\Temp、SoftwareDistribution\\Download 中的残留文件，并统计释放空间；被占用的文件会自动跳过。",
                RiskLevel.Safe, false, true, CleanTemp));

            // ---------------- 三、网络与连接 ----------------
            list.Add(Make(G_NET, "刷新 DNS 解析缓存",
                "执行 ipconfig /flushdns，清除被污染或过期的域名解析缓存，修复个别网站打不开、跳转异常。",
                RiskLevel.Safe, false, true, FlushDns));

            list.Add(Make(G_NET, "重置 Winsock 目录（修复上网异常）",
                "执行 netsh winsock reset，把 Winsock 分层协议目录还原为出厂状态。可解决被代理/VPN/恶意软件改写导致的浏览器无法联网。执行后需重启。",
                RiskLevel.Caution, true, true, WinsockReset));

            list.Add(Make(G_NET, "重置 TCP/IP 协议栈",
                "执行 netsh int ip reset，将 IPv4/IPv6 协议栈及路由相关注册表项重写为默认值。用于修复 IP 配置损坏、无法获取地址。执行后需重启。",
                RiskLevel.Caution, true, true, TcpipReset));

            list.Add(Make(G_NET, "重置 WinHTTP 代理设置",
                "执行 netsh winhttp reset proxy，清除系统级 HTTP 代理残留。用于修复更新、应用商店、部分软件无法联网（系统代理指向失效地址）。",
                RiskLevel.Safe, false, false, WinHttpReset));

            list.Add(Make(G_NET, "防火墙策略恢复默认",
                "执行 netsh advfirewall reset，删除全部自定义规则并恢复默认策略。会清除用户手工添加的放行规则。",
                RiskLevel.Sensitive, false, false, FirewallReset));

            list.Add(Make(G_NET, "备份并还原 hosts 文件",
                "先把现有 hosts 备份到 logs 目录，再写入 Windows 默认 hosts 内容，清除恶意劫持或错误解析记录。",
                RiskLevel.Sensitive, false, false, HostsReset));

            list.Add(Make(G_NET, "释放并重新获取 IP 地址",
                "执行 ipconfig /release 与 /renew，向 DHCP 重新申请地址。执行期间网络会短暂中断。",
                RiskLevel.Caution, false, false, IpRenew));

            // ---------------- 四、Windows 更新组件 ----------------
            list.Add(Make(G_WU, "重置 Windows 更新组件",
                "停止 wuauserv / bits / cryptsvc / msiserver，把 SoftwareDistribution 与 catroot2 重命名备份后重建，再恢复服务。用于修复更新卡住、下载失败、错误 0x80070002 / 0x8024402c 等。",
                RiskLevel.Sensitive, false, false, WuReset));

            list.Add(Make(G_WU, "重新注册系统组件库 (DLL)",
                "对 urlmon、mshtml、wuapi、crypt32 等系统组件执行 regsvr32 重新注册，修复 COM 组件缺失导致的安装失败、更新异常、界面空白。不存在的组件自动跳过。",
                RiskLevel.Caution, false, false, RegDlls));

            // ---------------- 五、系统服务与 WMI ----------------
            list.Add(Make(G_SVC, "检查并修复 WMI 存储库",
                "执行 winmgmt /verifyrepository 校验 WMI 存储库一致性，发现不一致时自动执行 /salvagerepository 重建。修复 systeminfo、任务管理器、安全中心、部分软件读不到硬件信息等问题。",
                RiskLevel.Caution, false, true, WmiRepair));

            list.Add(Make(G_SVC, "恢复关键服务启动类型并启动",
                "把更新、BITS、加密、安装、DNS 客户端、DHCP、共享、打印、音频、主题、时间、搜索等服务的启动类型恢复为系统默认值，并尝试启动未运行的服务。",
                RiskLevel.Safe, false, true, ServiceReset));

            // ---------------- 六、外壳 / 策略 / 时间 / 电源 ----------------
            list.Add(Make(G_SHELL, "重建图标与缩略图缓存",
                "结束并重启资源管理器，删除 IconCache.db 与 iconcache_*.db / thumbcache_*.db，修复图标变白、缩略图错乱。执行时桌面会闪一下。",
                RiskLevel.Caution, false, false, IconCache));

            list.Add(Make(G_SHELL, "强制刷新组策略",
                "执行 gpupdate /force，重新下发本机与域策略。用于修复被错误策略限制的功能（如禁用任务管理器、无法安装程序）。",
                RiskLevel.Safe, false, false, GpUpdate));

            list.Add(Make(G_SHELL, "重新同步系统时间",
                "启用 w32time，设置 time.windows.com 与 ntp.aliyun.com 为时间源并强制同步。修复时间偏差导致的证书报错、无法登录微软账户、更新失败。",
                RiskLevel.Safe, false, false, TimeSync));

            list.Add(Make(G_SHELL, "重置电源计划为默认",
                "执行 powercfg -restoredefaultschemes，恢复平衡/高性能/节能三个默认电源计划，修复电源设置被篡改导致的休眠/降频异常。",
                RiskLevel.Safe, false, false, PowerReset));

            // ---------------- 七、系统保护与诊断 ----------------
            list.Add(Make(G_DIAG, "创建系统还原点",
                "调用 Checkpoint-Computer 创建名为“系统修复工具自动还原点”的还原点。系统保护未开启时会尝试开启（可能失败，日志会说明原因）。建议修复前先执行。",
                RiskLevel.Safe, false, true, RestorePoint));

            list.Add(Make(G_DIAG, "采集系统诊断快照",
                "收集系统信息、磁盘容量、内存、最近安装的补丁、近 3 天系统级严重/错误事件，输出到日志并写入报告，便于定位问题根因。",
                RiskLevel.Safe, false, true, Diagnostics));

            list.Add(Make(G_DIAG, "导出错误事件清单 (CSV)",
                "把最近 7 天系统与应用日志中的错误/严重事件导出为 CSV 到 logs 目录，供进一步分析。",
                RiskLevel.Safe, false, false, ExportEvents));

            list.Add(Make(G_DIAG, "将本程序目录加入 Windows Defender 排除项（避免误报）",
                "调用 Add-MpPreference 把本程序所在目录与程序文件加入安全中心排除项，避免 SFC / DISM / netsh 等操作被误判为威胁。只影响本机安全扫描，不改变程序行为，也不会关闭整体防护。",
                RiskLevel.Safe, false, false, DefenderExclusionTask));

            // ---------------- 八、桌面 / 快捷方式 / 图标 ----------------
            list.Add(Make(G_DESK, "修复 desktop.ini（文件夹显示名与图标）",
                "检查 桌面、文档、图片、音乐、视频、下载 以及公共桌面/公共文档 下的 desktop.ini：缺失的按默认内容重建，缺少 [.ShellClassInfo] 节的补齐，属性被改坏的恢复 System + Hidden，并给文件夹补回 System 属性，让资源管理器重新按 desktop.ini 显示中文名称与图标。",
                RiskLevel.Safe, false, true, DesktopIni));

            list.Add(Make(G_DESK, "清理失效的快捷方式（移入备份，不直接删除）",
                "扫描 桌面、公共桌面、开始菜单（当前用户 / 所有用户）、任务栏固定项 下的 .lnk，解析其指向的目标；目标已不存在（软件卸载后残留、U 盘盘符变化）的快捷方式会被移动到 logs\\broken_shortcuts\\ 下按时间归档，需要时可以还原。",
                RiskLevel.Caution, false, false, BrokenShortcuts));

            list.Add(Make(G_DESK, "修复快捷方式图标丢失（重指图标 + 重建缓存）",
                "逐个检查快捷方式的图标来源：图标文件已不存在的，改回用目标程序自身图标；随后结束并重启资源管理器，清掉 IconCache.db 与 iconcache_*.db，修复白图标、空白图标、图标变成通用文件图标的问题。执行时桌面会闪一下。",
                RiskLevel.Caution, false, false, ShortcutIcons));

            return list;
        }

        private static RepairTask Make(string group, string name, string detail, RiskLevel risk,
            bool needReboot, bool defaultChecked, Func<RepairContext, int> run)
        {
            RepairTask t = new RepairTask();
            t.Group = group;
            t.Name = name;
            t.Detail = detail;
            t.Risk = risk;
            t.NeedReboot = needReboot;
            t.DefaultChecked = defaultChecked;
            t.Run = run;
            return t;
        }

        // ================= 八、桌面 / 快捷方式 / 图标 =================

        // 收集去重后的目录列表（不存在的后面会跳过）
        private static void AddDir(List<string> list, string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            string full;
            try { full = Path.GetFullPath(dir).TrimEnd('\\'); } catch { return; }
            if (full.Length == 0) return;
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], full, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(full);
        }

        private static List<string> ShellDirs()
        {
            List<string> dirs = new List<string>();
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            AddDir(dirs, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"));
            return dirs;
        }

        // 用 WScript.Shell 读 .lnk 的属性（避免引入 Interop 程序集）
        private static string LnkGet(string path, string prop)
        {
            object sh = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return "";
                sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { path });
                if (sc == null) return "";
                object v = sc.GetType().InvokeMember(prop, BindingFlags.GetProperty, null, sc, null);
                return v == null ? "" : v.ToString();
            }
            catch { return ""; }
        }

        private static bool LnkSet(string path, string prop, string value)
        {
            object sh = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return false;
                sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { path });
                if (sc == null) return false;
                sc.GetType().InvokeMember(prop, BindingFlags.SetProperty, null, sc, new object[] { value });
                sc.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                return true;
            }
            catch { return false; }
        }

        private static int DesktopIni(RepairContext ctx)
        {
            List<string> dirs = new List<string>();
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            AddDir(dirs, Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments));
            AddDir(dirs, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));

            int created = 0, patched = 0, attrFixed = 0, failed = 0;
            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                string ini = Path.Combine(dir, "desktop.ini");
                string name = new DirectoryInfo(dir).Name;
                if (string.IsNullOrEmpty(name)) continue;
                try
                {
                    bool needCreate = !File.Exists(ini);
                    if (needCreate)
                    {
                        File.WriteAllText(ini, "[.ShellClassInfo]\r\nLocalizedResourceName=" + name + "\r\n", Encoding.Unicode);
                        created++;
                    }
                    else
                    {
                        string text = "";
                        try { text = File.ReadAllText(ini); } catch { }
                        if (text.IndexOf("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            string backup = ini + ".bak";
                            try { if (!File.Exists(backup)) File.Copy(ini, backup, true); } catch { }
                            string tail = (text.Length == 0 || text.EndsWith("\n")) ? "" : "\r\n";
                            File.AppendAllText(ini, tail + "[.ShellClassInfo]\r\nLocalizedResourceName=" + name + "\r\n", Encoding.Unicode);
                            patched++;
                        }
                    }

                    FileAttributes want = FileAttributes.System | FileAttributes.Hidden;
                    FileAttributes now = File.GetAttributes(ini);
                    if ((now & want) != want)
                    {
                        File.SetAttributes(ini, now | want);
                        attrFixed++;
                    }

                    // 文件夹本身要有 System 属性，资源管理器才会读取 desktop.ini
                    FileAttributes da = File.GetAttributes(dir);
                    if ((da & FileAttributes.System) == 0)
                    {
                        File.SetAttributes(dir, da | FileAttributes.System);
                        attrFixed++;
                    }
                    ctx.Log("  " + dir + " -> desktop.ini 已就绪");
                }
                catch (Exception ex)
                {
                    failed++;
                    ctx.Warn("  " + dir + " 处理失败：" + ex.Message);
                }
            }
            ctx.Ok("desktop.ini 修复完成：新建 " + created + " 个，补写配置节 " + patched + " 个，恢复属性 " + attrFixed + " 处" +
                   (failed > 0 ? "，失败 " + failed + " 处" : "") + "。建议重启资源管理器或重新登录后查看效果。");
            return 0;
        }

        private static int BrokenShortcuts(RepairContext ctx)
        {
            List<string> dirs = ShellDirs();
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string backupDir = Path.Combine(Paths.LogDir, @"broken_shortcuts\" + stamp);
            int total = 0, moved = 0;

            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories); }
                catch { continue; }

                foreach (string lnk in files)
                {
                    total++;
                    string target = LnkGet(lnk, "TargetPath");
                    if (string.IsNullOrEmpty(target)) continue;                       // UWP / 特殊项，跳过
                    if (target.StartsWith("::") || target.StartsWith("{")) continue;

                    bool alive = false;
                    try { alive = File.Exists(target) || Directory.Exists(target); }
                    catch { }
                    if (alive) continue;

                    try
                    {
                        if (!Directory.Exists(backupDir)) Directory.CreateDirectory(backupDir);
                        string dst = Path.Combine(backupDir, Path.GetFileName(lnk));
                        int n = 2;
                        while (File.Exists(dst))
                        {
                            dst = Path.Combine(backupDir, Path.GetFileNameWithoutExtension(lnk) + "_" + n + ".lnk");
                            n++;
                        }
                        File.Move(lnk, dst);
                        moved++;
                        ctx.Log("  移出失效快捷方式：" + lnk + "（目标：" + target + "）");
                    }
                    catch (Exception ex)
                    {
                        ctx.Warn("  无法移动 " + lnk + "：" + ex.Message);
                    }
                }
            }

            if (moved == 0) ctx.Ok("共检查 " + total + " 个快捷方式，没有发现失效项。");
            else ctx.Ok("共检查 " + total + " 个快捷方式，移出失效项 " + moved + " 个；备份在 " + backupDir + "，需要时可还原。");
            return 0;
        }

        private static int ShortcutIcons(RepairContext ctx)
        {
            List<string> dirs = ShellDirs();
            int total = 0, fixedIcon = 0;

            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir, "*.lnk", SearchOption.AllDirectories); }
                catch { continue; }

                foreach (string lnk in files)
                {
                    total++;
                    string target = LnkGet(lnk, "TargetPath");
                    if (string.IsNullOrEmpty(target)) continue;

                    string icon = LnkGet(lnk, "IconLocation");
                    string iconPath = icon;
                    int comma = iconPath.LastIndexOf(',');
                    if (comma > 0) iconPath = iconPath.Substring(0, comma);
                    iconPath = Environment.ExpandEnvironmentVariables(iconPath.Trim().Trim('"'));
                    if (iconPath.Length == 0) continue;
                    try { if (File.Exists(iconPath)) continue; } catch { continue; }

                    bool targetAlive = false;
                    try { targetAlive = File.Exists(target) || Directory.Exists(target); }
                    catch { }
                    if (!targetAlive) continue;

                    if (LnkSet(lnk, "IconLocation", target + ",0"))
                    {
                        fixedIcon++;
                        ctx.Log("  图标重指：" + lnk + " -> " + target + ",0");
                    }
                }
            }

            ctx.Log("共检查 " + total + " 个快捷方式，重指图标 " + fixedIcon + " 个。");
            return IconCache(ctx);
        }

        // ================= 一、SFC / DISM =================

        private static int Sfc(RepairContext ctx)
        {
            ctx.Log("提示：SFC 需要较长时间（通常 5-20 分钟），期间请不要关闭窗口。");
            int rc = Proc.RunExe(ctx, "sfc.exe", "/scannow", 3600000);
            if (rc == 0) ctx.Ok("SFC 执行完成，若上方没有“无法修复”字样，说明受保护文件均正常。");
            else if (rc != -99) ctx.Warn("SFC 返回码 " + rc + "，请结合上方输出判断（部分环境返回非 0 但已完成扫描）。");
            return rc;
        }

        private static int SfcRescan(RepairContext ctx)
        {
            int rc = Proc.RunExe(ctx, "sfc.exe", "/scannow", 3600000);
            if (rc == 0) ctx.Ok("复扫完成。");
            return rc;
        }

        private static int DismCheckHealth(RepairContext ctx)
        {
            int rc = Proc.RunExe(ctx, "dism.exe", "/Online /Cleanup-Image /CheckHealth /NoRestart", 900000);
            if (rc == 0) ctx.Ok("组件存储健康状态检查完成。");
            return rc;
        }

        private static int DismScanHealth(RepairContext ctx)
        {
            ctx.Log("深度扫描会读取全部组件清单，耗时较长且进度条可能长时间不动，属正常现象。");
            int rc = Proc.RunExe(ctx, "dism.exe", "/Online /Cleanup-Image /ScanHealth /NoRestart", 5400000);
            if (rc == 0) ctx.Ok("组件存储扫描完成。");
            return rc;
        }

        private static int DismRestoreHealth(RepairContext ctx)
        {
            ctx.Log("正在从 Windows 更新源拉取正确的组件副本进行修复（若网络受限失败，可稍后重试或用安装镜像作源）。");
            int rc = Proc.RunExe(ctx, "dism.exe", "/Online /Cleanup-Image /RestoreHealth /NoRestart", 5400000);
            if (rc == 0) ctx.Ok("组件存储修复完成。");
            else if (rc != -99)
            {
                ctx.Warn("DISM 修复返回码 " + rc + "。常见原因：Windows 更新服务/网络受限、组件存储严重损坏。");
                ctx.Warn("可尝试：先执行“重置 Windows 更新组件”，再重新运行本项。");
            }
            return rc;
        }

        // ================= 二、磁盘 =================

        private static int ChkdskScan(RepairContext ctx)
        {
            int rc = Proc.RunCmd(ctx, "chkdsk " + Paths.SystemDrive + " /scan /perf", 3600000);
            if (rc == 0) ctx.Ok("文件系统在线扫描通过，未发现需要修复的错误。");
            return rc;
        }

        private static int ChkdskSchedule(RepairContext ctx)
        {
            ctx.Warn("该操作会让系统在下次开机时对 " + Paths.SystemDrive + " 执行完整检查，耗时可能从数十分钟到数小时。");
            int rc = Proc.RunCmd(ctx, "fsutil dirty set " + Paths.SystemDrive, 120000);
            if (rc == 0)
            {
                ctx.Ok("已设置卷脏位。请在本工具完成后手动重启，开机阶段将自动执行磁盘检查。");
            }
            else
            {
                ctx.Error("设置卷脏位失败，返回码 " + rc + "。");
            }
            return rc;
        }

        private static int CleanTemp(RepairContext ctx)
        {
            List<string> targets = new List<string>();
            targets.Add(Path.GetTempPath());
            targets.Add(Path.Combine(Paths.WindowsDir, "Temp"));
            targets.Add(Path.Combine(Paths.WindowsDir, @"SoftwareDistribution\Download"));
            targets.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"));

            long totalFreed = 0;
            int totalRemoved = 0;
            int totalFailed = 0;
            List<string> seen = new List<string>();
            foreach (string dir in targets)
            {
                string full;
                try { full = Path.GetFullPath(dir).TrimEnd('\\'); } catch { continue; }
                if (seen.Contains(full.ToLowerInvariant())) continue;
                seen.Add(full.ToLowerInvariant());
                if (!Directory.Exists(full)) continue;

                long freed;
                int removed;
                int failed;
                CleanDirectory(ctx, full, 2, out freed, out removed, out failed);
                totalFreed += freed;
                totalRemoved += removed;
                totalFailed += failed;
                ctx.Log("  " + full + " -> 删除 " + removed + " 个文件，释放 " + SysInfo.FormatSize(freed) +
                        (failed > 0 ? "，占用/无权限跳过 " + failed + " 个" : ""));
            }
            ctx.Ok("临时文件清理完成：共删除 " + totalRemoved + " 个文件，释放约 " + SysInfo.FormatSize(totalFreed) +
                   (totalFailed > 0 ? "（" + totalFailed + " 个文件正被占用已跳过）" : "") + "。");
            return 0;
        }

        private static void CleanDirectory(RepairContext ctx, string dir, int depth, out long freed, out int removed, out int failed)
        {
            freed = 0;
            removed = 0;
            failed = 0;
            string[] files;
            try { files = Directory.GetFiles(dir); }
            catch { failed++; return; }

            foreach (string f in files)
            {
                try
                {
                    FileInfo fi = new FileInfo(f);
                    long len = fi.Length;
                    if ((fi.Attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                        fi.Attributes = FileAttributes.Normal;
                    fi.Delete();
                    freed += len;
                    removed++;
                }
                catch { failed++; }
            }

            if (depth <= 0) return;

            string[] subs;
            try { subs = Directory.GetDirectories(dir); }
            catch { return; }

            foreach (string d in subs)
            {
                long f2;
                int r2;
                int e2;
                CleanDirectory(ctx, d, depth - 1, out f2, out r2, out e2);
                freed += f2;
                removed += r2;
                failed += e2;
                try
                {
                    if (Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d, true);
                }
                catch { }
            }
        }

        // ================= 三、网络 =================

        private static int FlushDns(RepairContext ctx)
        {
            int rc = Proc.RunExe(ctx, "ipconfig.exe", "/flushdns", 120000);
            if (rc == 0) ctx.Ok("DNS 缓存已清空。");
            return rc;
        }

        private static int WinsockReset(RepairContext ctx)
        {
            int rc = Proc.RunExe(ctx, "netsh.exe", "winsock reset", 180000);
            if (rc == 0) ctx.Ok("Winsock 目录已重置，重启后生效。");
            return rc;
        }

        private static int TcpipReset(RepairContext ctx)
        {
            int rc = Proc.RunExe(ctx, "netsh.exe", "int ip reset", 180000);
            if (rc == 0) ctx.Ok("TCP/IP 协议栈已重置，重启后生效。");
            return rc;
        }

        private static int WinHttpReset(RepairContext ctx)
        {
            int rc = Proc.RunExe(ctx, "netsh.exe", "winhttp reset proxy", 120000);
            if (rc == 0) ctx.Ok("系统级代理设置已恢复为“直接访问”。");
            return rc;
        }

        private static int FirewallReset(RepairContext ctx)
        {
            ctx.Warn("将删除全部自定义防火墙规则并恢复默认出站允许/入站阻止策略。");
            int rc = Proc.RunExe(ctx, "netsh.exe", "advfirewall reset", 180000);
            if (rc == 0) ctx.Ok("防火墙策略已恢复默认。若使用共享打印/远程桌面，需要重新放行。");
            return rc;
        }

        private static int HostsReset(RepairContext ctx)
        {
            string hosts = Path.Combine(Paths.WindowsDir, @"System32\drivers\etc\hosts");
            try
            {
                if (File.Exists(hosts))
                {
                    string bak = Path.Combine(Paths.LogDir, "hosts_backup_" + Paths.Timestamp() + ".txt");
                    File.Copy(hosts, bak, true);
                    ctx.Log("  原 hosts 已备份到: " + bak);
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# Copyright (c) 1993-2009 Microsoft Corp.");
                sb.AppendLine("#");
                sb.AppendLine("# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.");
                sb.AppendLine("#");
                sb.AppendLine("# localhost name resolution is handled within DNS itself.");
                sb.AppendLine("#\t127.0.0.1\tlocalhost");
                sb.AppendLine("#\t::1\tlocalhost");
                sb.AppendLine();
                File.WriteAllText(hosts, sb.ToString(), new ASCIIEncoding());
                ctx.Ok("hosts 文件已还原为 Windows 默认内容。");
                return 0;
            }
            catch (Exception ex)
            {
                ctx.Error("还原 hosts 失败: " + ex.Message);
                return 1;
            }
        }

        private static int IpRenew(RepairContext ctx)
        {
            ctx.Warn("网络连接将中断约 5-30 秒。");
            Proc.RunExe(ctx, "ipconfig.exe", "/release", 120000);
            int rc = Proc.RunExe(ctx, "ipconfig.exe", "/renew", 300000);
            Proc.RunExe(ctx, "ipconfig.exe", "/flushdns", 60000);
            if (rc == 0) ctx.Ok("已重新获取 IP 地址。");
            return rc;
        }

        // ================= 四、Windows 更新 =================

        private static int WuReset(RepairContext ctx)
        {
            string ts = Paths.Timestamp();
            string[] services = new string[] { "wuauserv", "bits", "cryptsvc", "msiserver" };
            foreach (string s in services)
            {
                ctx.Log("  停止服务 " + s);
                Proc.RunCmd(ctx, "net stop " + s + " /y", 120000);
            }

            string sd = Path.Combine(Paths.WindowsDir, "SoftwareDistribution");
            string cat = Path.Combine(Paths.WindowsDir, @"System32\catroot2");
            RenameDir(ctx, sd, sd + ".bak_" + ts);
            RenameDir(ctx, cat, cat + ".bak_" + ts);

            try { Directory.CreateDirectory(sd); } catch { }
            try { Directory.CreateDirectory(cat); } catch { }

            foreach (string s in services)
            {
                ctx.Log("  启动服务 " + s);
                Proc.RunCmd(ctx, "net start " + s, 120000);
            }
            ctx.Ok("Windows 更新组件已重置（旧数据保留在 .bak_" + ts + " 目录，可手动删除）。");
            Proc.RunCmd(ctx, "wuauclt /resetauthorization", 60000);
            return 0;
        }

        private static void RenameDir(RepairContext ctx, string src, string dst)
        {
            try
            {
                if (Directory.Exists(src))
                {
                    Directory.Move(src, dst);
                    ctx.Log("  已重命名 " + src + " -> " + Path.GetFileName(dst));
                }
            }
            catch (Exception ex)
            {
                ctx.Warn("  重命名失败（" + src + "）: " + ex.Message);
            }
        }

        private static int RegDlls(RepairContext ctx)
        {
            string[] names = new string[] {
                "atl.dll","urlmon.dll","mshtml.dll","shdocvw.dll","browseui.dll","jscript.dll",
                "vbscript.dll","scrrun.dll","msxml3.dll","msxml6.dll","actxprxy.dll","softpub.dll",
                "wintrust.dll","dssenh.dll","rsaenh.dll","gpkcsp.dll","sccbase.dll","slbcsp.dll",
                "cryptdlg.dll","oleaut32.dll","ole32.dll","shell32.dll","initpki.dll","wuapi.dll",
                "wuaueng.dll","wucltui.dll","wups.dll","wups2.dll","wuweb.dll","qmgr.dll","qmgrprcpc.dll",
                "w32time.dll","uploadmgr.dll","muweb.dll","wudriver.dll","winhttp.dll","wininet.dll"
            };

            string sys32 = Path.Combine(Paths.WindowsDir, "System32");
            string syswow = Path.Combine(Paths.WindowsDir, "SysWOW64");
            bool is64 = Environment.Is64BitOperatingSystem;
            int ok = 0;
            int skip = 0;
            int fail = 0;

            foreach (string n in names)
            {
                if (ctx.CancelRequested) return -99;
                string path = Path.Combine(sys32, n);
                if (!File.Exists(path)) { skip++; continue; }
                int rc = Proc.RunExe(ctx, "regsvr32.exe", "/s \"" + path + "\"", 120000);
                if (rc == 0) ok++; else { fail++; ctx.Warn("  注册失败: " + n + " (返回码 " + rc + ")"); }

                if (is64)
                {
                    string p32 = Path.Combine(syswow, n);
                    if (File.Exists(p32))
                    {
                        int rc2 = Proc.RunExe(ctx, "regsvr32.exe", "/s \"" + p32 + "\"", 120000);
                        if (rc2 == 0) ok++; else fail++;
                    }
                }
            }
            ctx.Ok("组件库注册完成：成功 " + ok + " 个，跳过（文件不存在）" + skip + " 个，失败 " + fail + " 个。");
            return 0;
        }

        // ================= 五、服务与 WMI =================

        private static int WmiRepair(RepairContext ctx)
        {
            ctx.Log("  正在校验 WMI 存储库一致性…");
            string outp = CaptureAndLog(ctx, "winmgmt /verifyrepository", 300000);
            string lower = outp.ToLowerInvariant();
            bool inconsistent = lower.IndexOf("不一致") >= 0 || lower.IndexOf("inconsistent") >= 0 ||
                                lower.IndexOf("bad") >= 0 || lower.IndexOf("无法") >= 0;

            if (inconsistent)
            {
                ctx.Warn("  检测到存储库不一致，开始重建（可能需要数分钟）…");
                Proc.RunCmd(ctx, "net stop winmgmt /y", 120000);
                int rc = Proc.RunCmd(ctx, "winmgmt /salvagerepository", 900000);
                if (rc != 0)
                {
                    ctx.Warn("  重建未成功，尝试强制重置存储库（会丢失自定义性能计数器，系统会自动重建）…");
                    Proc.RunCmd(ctx, "winmgmt /resetrepository", 900000);
                }
                Proc.RunCmd(ctx, "net start winmgmt", 120000);
                ctx.Ok("WMI 存储库已修复并重新启动。");
            }
            else
            {
                ctx.Ok("WMI 存储库一致，无需修复。");
            }
            return 0;
        }

        private static string CaptureAndLog(RepairContext ctx, string cmdline, int timeout)
        {
            ctx.Emit("> " + cmdline, LogLevel.Cmd);
            string text = Proc.Capture("cmd.exe", "/c " + cmdline, timeout);
            if (!string.IsNullOrEmpty(text))
            {
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                foreach (string l in lines)
                {
                    if (l.Trim().Length > 0) ctx.Emit("  " + l.TrimEnd(), LogLevel.Output);
                }
            }
            return text;
        }

        private static int ServiceReset(RepairContext ctx)
        {
            string[,] svcs = new string[,] {
                { "wuauserv", "demand" },
                { "bits", "demand" },
                { "cryptsvc", "demand" },
                { "msiserver", "demand" },
                { "Dnscache", "auto" },
                { "Dhcp", "auto" },
                { "LanmanWorkstation", "auto" },
                { "LanmanServer", "auto" },
                { "Spooler", "auto" },
                { "Winmgmt", "auto" },
                { "AudioSrv", "auto" },
                { "AudioEndpointBuilder", "auto" },
                { "Themes", "auto" },
                { "W32Time", "demand" },
                { "WSearch", "auto" },
                { "nsi", "auto" },
                { "NlaSvc", "auto" },
                { "netprofm", "demand" },
                { "EventLog", "auto" },
                { "Schedule", "auto" },
                { "DcomLaunch", "auto" },
                { "RpcSs", "auto" }
            };

            int configured = 0;
            for (int i = 0; i < svcs.GetLength(0); i++)
            {
                if (ctx.CancelRequested) return -99;
                string name = svcs[i, 0];
                string start = svcs[i, 1];
                int rc = Proc.RunCmd(ctx, "sc config " + name + " start= " + start, 60000);
                if (rc == 0) configured++;
                else ctx.Warn("  服务 " + name + " 启动类型设置失败（服务可能不存在）。");
            }

            string[] toStart = new string[] { "Dnscache", "Dhcp", "LanmanWorkstation", "LanmanServer",
                "Spooler", "Winmgmt", "AudioSrv", "AudioEndpointBuilder", "Themes", "W32Time", "WSearch" };
            foreach (string s in toStart)
            {
                if (ctx.CancelRequested) return -99;
                Proc.RunCmd(ctx, "net start " + s, 60000);
            }
            ctx.Ok("关键服务处理完成：已配置 " + configured + " 个服务，并尝试启动必要服务（已运行的服务会提示已启动，属正常）。");
            return 0;
        }

        // ================= 六、外壳等 =================

        private static int IconCache(RepairContext ctx)
        {
            ctx.Log("  正在结束资源管理器…");
            Proc.RunCmd(ctx, "taskkill /f /im explorer.exe", 60000);

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string explorerDir = Path.Combine(local, @"Microsoft\Windows\Explorer");
            int removed = 0;

            string db = Path.Combine(local, "IconCache.db");
            if (TryDelete(db)) removed++;
            if (Directory.Exists(explorerDir))
            {
                string[] patterns = new string[] { "iconcache*.db", "thumbcache*.db" };
                foreach (string pat in patterns)
                {
                    try
                    {
                        foreach (string f in Directory.GetFiles(explorerDir, pat))
                        {
                            if (TryDelete(f)) removed++;
                        }
                    }
                    catch { }
                }
            }
            ctx.Log("  已删除缓存文件 " + removed + " 个（占用的文件会自动跳过）。");

            try
            {
                Process.Start("explorer.exe");
                ctx.Ok("资源管理器已重启，图标与缩略图缓存将自动重建。");
            }
            catch (Exception ex)
            {
                ctx.Warn("  请手动启动资源管理器: " + ex.Message);
            }
            return 0;
        }

        private static bool TryDelete(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                return true;
            }
            catch { return false; }
        }

        private static int GpUpdate(RepairContext ctx)
        {
            int rc = Proc.RunExe(ctx, "gpupdate.exe", "/force", 1200000);
            if (rc == 0) ctx.Ok("组策略已强制刷新。");
            return rc;
        }

        private static int TimeSync(RepairContext ctx)
        {
            Proc.RunCmd(ctx, "sc config w32time start= demand", 60000);
            Proc.RunCmd(ctx, "net start w32time", 60000);
            Proc.RunCmd(ctx, "w32tm /config /manualpeerlist:\"time.windows.com,0x8 ntp.aliyun.com,0x8\" /syncfromflags:manual /reliable:no /update", 120000);
            Proc.RunCmd(ctx, "w32tm /resync /force", 180000);
            string outp = CaptureAndLog(ctx, "w32tm /query /status", 60000);
            if (outp.Length > 0) ctx.Ok("时间服务状态已输出（若显示“已同步/源: time.windows.com”即成功）。");
            return 0;
        }

        private static int PowerReset(RepairContext ctx)
        {
            int rc = Proc.RunExe(ctx, "powercfg.exe", "-restoredefaultschemes", 120000);
            if (rc == 0) ctx.Ok("电源计划已恢复为系统默认。");
            return rc;
        }

        // ================= 七、系统保护与诊断 =================

        private static int RestorePoint(RepairContext ctx)
        {
            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference = 'Continue'");
            ps.AppendLine("try {");
            ps.AppendLine("  $s = Get-CimInstance -Namespace root/default -ClassName SystemRestore -ErrorAction Stop");
            ps.AppendLine("} catch {}");
            ps.AppendLine("$desc = '系统修复工具自动还原点'");
            ps.AppendLine("try {");
            ps.AppendLine("  Checkpoint-Computer -Description $desc -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop");
            ps.AppendLine("  Write-Output 'OK: 还原点创建成功'");
            ps.AppendLine("} catch {");
            ps.AppendLine("  Write-Output ('ERR: ' + $_.Exception.Message)");
            ps.AppendLine("  try {");
            ps.AppendLine("    Enable-ComputerRestore -Drive '" + Paths.SystemDrive + "\\' -ErrorAction Stop");
            ps.AppendLine("    Checkpoint-Computer -Description $desc -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop");
            ps.AppendLine("    Write-Output 'OK: 已开启系统保护并创建还原点'");
            ps.AppendLine("  } catch {");
            ps.AppendLine("    Write-Output ('ERR2: ' + $_.Exception.Message)");
            ps.AppendLine("  }");
            ps.AppendLine("}");

            int rc = Proc.RunPowerShell(ctx, ps.ToString(), 900000);
            if (rc != 0) ctx.Warn("还原点创建未成功（系统保护可能被组策略禁用），请手动确认“系统属性-系统保护”。");
            return 0;
        }

        private static int Diagnostics(RepairContext ctx)
        {
            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
            ps.AppendLine("Write-Output '==== 操作系统 ===='");
            ps.AppendLine("Get-CimInstance Win32_OperatingSystem | Select-Object Caption,Version,BuildNumber,OSArchitecture,LastBootUpTime | Format-List | Out-String -Width 200");
            ps.AppendLine("Write-Output '==== 磁盘 ===='");
            ps.AppendLine("Get-CimInstance Win32_LogicalDisk -Filter \"DriveType=3\" | Select-Object DeviceID,VolumeName,FileSystem,@{n='总容量GB';e={[math]::Round($_.Size/1GB,2)}},@{n='可用GB';e={[math]::Round($_.FreeSpace/1GB,2)}} | Format-Table -AutoSize | Out-String -Width 200");
            ps.AppendLine("Write-Output '==== 内存 ===='");
            ps.AppendLine("Get-CimInstance Win32_PhysicalMemory | Select-Object BankLabel,@{n='容量GB';e={[math]::Round($_.Capacity/1GB,1)}},Speed,Manufacturer | Format-Table -AutoSize | Out-String -Width 200");
            ps.AppendLine("Write-Output '==== 最近安装的补丁 ===='");
            ps.AppendLine("Get-HotFix | Sort-Object InstalledOn -Descending | Select-Object -First 10 HotFixID,Description,InstalledOn | Format-Table -AutoSize | Out-String -Width 200");
            ps.AppendLine("Write-Output '==== 近 3 天系统严重/错误事件(前 20 条) ===='");
            ps.AppendLine("Get-WinEvent -FilterHashtable @{LogName='System';Level=1,2;StartTime=(Get-Date).AddDays(-3)} -MaxEvents 20 | Select-Object TimeCreated,Id,ProviderName,@{n='信息';e={($_.Message -split \"`n\")[0]}} | Format-Table -AutoSize | Out-String -Width 300");

            int rc = Proc.RunPowerShell(ctx, ps.ToString(), 900000);
            if (rc == 0) ctx.Ok("诊断快照已采集完成，内容见上方日志，最终会一并写入报告。");
            return 0;
        }

        private static int ExportEvents(RepairContext ctx)
        {
            string outFile = Path.Combine(Paths.LogDir, "错误事件_" + Paths.Timestamp() + ".csv");
            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
            ps.AppendLine("$rows = @()");
            ps.AppendLine("foreach ($log in @('System','Application')) {");
            ps.AppendLine("  $rows += Get-WinEvent -FilterHashtable @{LogName=$log;Level=1,2,3;StartTime=(Get-Date).AddDays(-7)} -MaxEvents 500 |");
            ps.AppendLine("    Select-Object @{n='日志';e={$log}},TimeCreated,Id,LevelDisplayName,ProviderName,@{n='概要';e={($_.Message -split \"`n\")[0]}}");
            ps.AppendLine("}");
            ps.AppendLine("$rows | Sort-Object TimeCreated -Descending | Export-Csv -Path '" + outFile.Replace("'", "''") + "' -NoTypeInformation -Encoding UTF8");
            ps.AppendLine("Write-Output ('已导出 ' + $rows.Count + ' 条事件到: " + outFile.Replace("'", "''") + "')");

            int rc = Proc.RunPowerShell(ctx, ps.ToString(), 600000);
            if (rc == 0) ctx.Ok("错误事件已导出到 logs 目录。");
            return rc;
        }

        /// <summary>把本程序目录与程序文件加入 Windows Defender 排除项（避免误报）</summary>
        private static int DefenderExclusionTask(RepairContext ctx)
        {
            string exe = DefenderExclusion.ExePath();
            string dir = DefenderExclusion.ExeDir();
            string proc = DefenderExclusion.ProcessName(exe);

            ctx.Log("  本程序目录: " + dir);
            ctx.Log("  本程序文件: " + exe);
            ctx.Log("  即将执行: Add-MpPreference -ExclusionPath / -ExclusionProcess");

            int exitCode = -1;
            string outp = Proc.RunPowerShellCommand(DefenderExclusion.Script(dir, proc), 300000, out exitCode);

            bool okPath = false;
            bool okProc = false;
            string reason = null;
            if (!string.IsNullOrEmpty(outp))
            {
                string[] lines = outp.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string l = lines[i].Trim();
                    if (l.Length == 0) continue;
                    ctx.Emit("  " + l, LogLevel.Output);
                    if (l.IndexOf("OK-PATH") >= 0) okPath = true;
                    else if (l.IndexOf("OK-PROC") >= 0) okProc = true;
                    else if (reason == null && l.IndexOf("ERR-") >= 0) reason = l;
                }
            }

            if (okPath && okProc)
            {
                ctx.Ok("已把本程序目录与程序文件加入排除项。如仍被拦截，请在 Windows 安全中心 → 病毒和威胁防护 → 排除项 中手动添加目录。");
                return 0;
            }

            if (reason == null)
            {
                if (string.IsNullOrEmpty(outp))
                    reason = "PowerShell 没有返回任何输出（退出码 " + exitCode + "），可能被执行策略或安全软件拦截。";
                else
                    reason = "命令退出码 " + exitCode + "，未得到明确结果，请结合上方输出判断。";
            }
            ctx.Warn("未能全部加入排除项：" + reason);
            ctx.Warn("常见原因：未以管理员身份运行、安全中心被第三方杀毒软件接管、组策略或“篡改防护”禁止修改排除项。");
            ctx.Warn("可手动添加：Windows 安全中心 → 病毒和威胁防护 → 管理设置 → 排除项 → 添加文件夹。");
            return 1;
        }
    }
}
