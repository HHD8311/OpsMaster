// ============================================================
//  电源管理（PowerKit）—— powercfg 封装 / 休眠与快速启动 / 电池
//  中文系统 powercfg 输出为 GBK(936)，解析尽量按 GUID / 数字而非中文。
//  电池优先 root\wmi 查询（ManagementScope 3 秒超时 + 后台线程兜底），
//  失败一律按“无电池”降级，绝不卡住界面。
//  编译器为 .NET Framework 4.x 自带 csc（C# 5），不要用 C# 6+ 语法。
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace PowerKit
{
    // ==================== 状态与设置数据 ====================

    public class PowerStatus
    {
        public string ActiveGuid = "";
        public string ActiveName = "";
        public List<string> Schemes = new List<string>();
        public List<string> SleepStates = new List<string>();
        public bool HibernateEnabled;
        public long HiberfilSize;
        public bool FastStartup;
        public bool BatteryPresent;
        public int ChargePercent;
        public string BatteryStatus = "";
        public long DesignCapacity;
        public long FullCapacity;
        public int HealthPercent;

        // 当前超时 / 高级项（用于界面回填；分钟或索引值）
        public int MonitorAc = 10;
        public int MonitorDc = 5;
        public int SleepAc = 30;
        public int SleepDc = 15;
        public int DiskAc = 0;
        public int DiskDc = 0;
        public int LidAc = 1;
        public int LidDc = 1;
        public int WirelessAc = 2;
        public int WirelessDc = 2;
        public int PcieAc = 1;
        public int PcieDc = 1;
        public int ConsoleLockAc;
        public int ConsoleLockDc;
        public bool ConsoleLock;
    }

    public class PowerSettings
    {
        public int MonitorAc;      // 分钟，0 = 从不
        public int MonitorDc;
        public int SleepAc;
        public int SleepDc;
        public int LidAc;          // 0 不操作 1 睡眠 2 休眠 3 关机
        public int LidDc;
        public int DiskAc;         // 关闭硬盘（分钟，0=从不）
        public int DiskDc;
        public int WirelessAc;     // 0 最高性能 1 低节能 2 中等 3 最大节能
        public int WirelessDc;
        public int PcieAc;         // 0 关闭 1 中等 2 最大节能
        public int PcieDc;
        public bool ConsoleLock;   // 唤醒后需要密码
        public bool Hibernate;
        public bool FastStartup;
    }

    // ==================== 电源核心 ====================

    public static class PowerCore
    {
        // powercfg 别名 / 已知 GUID（按 GUID 解析，避免中文系统输出差异）
        const string GuidBalanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        const string GuidHigh = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        const string GuidSaver = "a1841308-3541-4fab-bc81-f71556f20b4a";
        const string GuidUltimateTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

        const string SubVideo = "7516b95f-f776-4464-8c53-06167f40cc99";
        const string SettingDisplayIdle = "3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e";
        const string SubSleep = "238c9fa8-0aad-41ed-83f4-97be242c8f20";
        const string SettingSleepIdle = "29f6c1db-86da-48c5-9fdb-f2b67b1f44da";
        const string SubDisk = "0012ee47-9041-4b5d-9b77-535fba8b1442";
        const string SettingDiskIdle = "6738e2c4-e8a5-4a42-b16a-e040e769756e";
        const string SubButtons = "4f971e89-eebd-4455-a8de-9e59040e7347";
        const string SettingLid = "5ca83367-6e45-459f-a27b-476b1d01c936";
        const string SubWireless = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1";
        const string SettingWireless = "12bbebe6-58d6-4636-95bb-3217ef867c1a";
        const string SubPcie = "ee12f906-d277-404b-b6da-e5fa1a576df5";
        const string SettingPcieAspm = "501a4d13-42af-4429-9fd1-a8218c268e20";
        // 唤醒需要密码：SUB_NONE / CONSOLELOCK（0=不需要 1=需要）
        const string SubNone = "fea3413e-7e05-4911-9a71-700331f1c294";
        const string SettingConsoleLock = "0e796bdb-100d-47d6-a2d5-f7d2daa51f51";

        const string PowerRegPath = @"SYSTEM\CurrentControlSet\Control\Power";
        const string SessionPowerPath = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";

        static readonly Regex GuidRx = new Regex(
            @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
            RegexOptions.Compiled);
        static readonly Regex HexRx = new Regex(@"0x[0-9a-fA-F]+", RegexOptions.Compiled);

        // ==================== 状态采集 ====================

        public static PowerStatus GetStatus()
        {
            PowerStatus st = new PowerStatus();

            string activeOut = RunCapture("powercfg.exe", "/getactivescheme", 15000);
            ParseActive(activeOut, st);

            string listOut = RunCapture("powercfg.exe", "/list", 15000);
            ParseSchemes(listOut, st);
            if (string.IsNullOrEmpty(st.ActiveGuid))
            {
                // 个别系统 /a 与 list 都能兜底，这里从带 * 行补一次
                ParseActive(listOut, st);
            }

            string aOut = RunCapture("powercfg.exe", "/a", 15000);
            ParseSleepStates(aOut, st.SleepStates);

            // 休眠状态：注册表优先，hiberfil.sys 存在兜底
            st.HibernateEnabled = ReadDword(PowerRegPath, "HibernateEnabled") == 1;
            string sysDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            if (string.IsNullOrEmpty(sysDrive)) sysDrive = "C:\\";
            string hiber = Path.Combine(sysDrive, "hiberfil.sys");
            try
            {
                if (File.Exists(hiber))
                {
                    FileInfo fi = new FileInfo(hiber);
                    st.HiberfilSize = fi.Length;
                    if (!st.HibernateEnabled) st.HibernateEnabled = true;
                }
            }
            catch { }

            // 快速启动
            int? fb = ReadDwordNullable(SessionPowerPath, "HiberbootEnabled");
            st.FastStartup = fb.HasValue ? fb.Value == 1 : true;

            // 超时 / 高级项（秒 → 分钟）
            int[] monitor = QueryIndex(SubVideo, SettingDisplayIdle);
            if (monitor != null)
            {
                st.MonitorAc = SecondsToMinutes(monitor[0]);
                st.MonitorDc = SecondsToMinutes(monitor[1]);
            }
            int[] sleep = QueryIndex(SubSleep, SettingSleepIdle);
            if (sleep != null)
            {
                st.SleepAc = SecondsToMinutes(sleep[0]);
                st.SleepDc = SecondsToMinutes(sleep[1]);
            }
            int[] lid = QueryIndex(SubButtons, SettingLid);
            if (lid != null) { st.LidAc = lid[0]; st.LidDc = lid[1]; }
            int[] disk = QueryIndex(SubDisk, SettingDiskIdle);
            if (disk != null) { st.DiskAc = SecondsToMinutes(disk[0]); st.DiskDc = SecondsToMinutes(disk[1]); }
            int[] wireless = QueryIndex(SubWireless, SettingWireless);
            if (wireless != null) { st.WirelessAc = wireless[0]; st.WirelessDc = wireless[1]; }
            int[] pcie = QueryIndex(SubPcie, SettingPcieAspm);
            if (pcie != null) { st.PcieAc = pcie[0]; st.PcieDc = pcie[1]; }
            // CONSOLELOCK 默认隐藏：先取消隐藏（需管理员，失败忽略；写入不受影响）
            try { RunCapture("powercfg.exe", "-attributes SUB_NONE CONSOLELOCK -ATTRIB_HIDE", 10000); } catch { }
            int[] lockIdx = QueryIndex(SubNone, SettingConsoleLock);
            if (lockIdx != null)
            {
                st.ConsoleLockAc = lockIdx[0];
                st.ConsoleLockDc = lockIdx[1];
                st.ConsoleLock = lockIdx[0] == 1 || lockIdx[1] == 1;
            }

            QueryBattery(st);
            return st;
        }

        static void ParseActive(string output, PowerStatus st)
        {
            if (string.IsNullOrEmpty(output)) return;
            Match m = GuidRx.Match(output);
            if (m.Success) st.ActiveGuid = m.Value;
            Match nm = Regex.Match(output, @"[（(]([^）)]+)[）)]");
            if (nm.Success) st.ActiveName = nm.Groups[1].Value.Trim();
        }

        static void ParseSchemes(string output, PowerStatus st)
        {
            if (string.IsNullOrEmpty(output)) return;
            string[] lines = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                Match gm = GuidRx.Match(line);
                if (!gm.Success) continue;
                string guid = gm.Value;
                string name = "";
                Match nm = Regex.Match(line, @"[（(]([^）)]+)[）)]");
                if (nm.Success) name = nm.Groups[1].Value.Trim();
                bool active = line.Contains("*");
                string disp = string.IsNullOrEmpty(name) ? guid : (name + "  " + guid);
                st.Schemes.Add(disp + (active ? "  *当前" : ""));
                if (active)
                {
                    st.ActiveGuid = guid;
                    if (string.IsNullOrEmpty(st.ActiveName)) st.ActiveName = name;
                }
            }
        }

        static void ParseSleepStates(string output, List<string> states)
        {
            if (string.IsNullOrEmpty(output)) return;
            bool available = false;
            string[] lines = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string low = line.ToLowerInvariant();

                // 注意：「此系统上没有以下睡眠状态」也包含「以下睡眠状态」，必须先判“没有/不可用”
                if (line.Contains("没有以下") || line.Contains("没有这些") ||
                    low.Contains("not available") || low.Contains("unavailable"))
                {
                    available = false;
                    continue;
                }
                if (line.Contains("有以下睡眠状态") || line.Contains("以下睡眠状态") ||
                    low.Contains("are available"))
                {
                    available = true;
                    continue;
                }
                // 说明性原因行，不是睡眠状态本身
                if (line.Contains("不支持") || line.Contains("尚未") || line.Contains("未启用") ||
                    line.Contains("固件") || line.Contains("需要") || line.Contains("启用休眠") ||
                    low.Contains("not been enabled") || low.Contains("has not been"))
                {
                    continue;
                }

                bool hit = line.Contains("S3") || line.Contains("S0") ||
                           line.Contains("休眠") || low.Contains("hibernate") ||
                           line.Contains("混合睡眠") || low.Contains("hybrid") ||
                           line.Contains("快速启动") || low.Contains("fast startup") ||
                           line.Contains("待机") || low.Contains("standby");
                if (!hit) continue;

                // 去掉行首缩进与说明后缀，保留能力名
                string clean = line;
                int idx = clean.IndexOf(':');
                if (idx >= 0) clean = clean.Substring(0, idx);
                idx = clean.IndexOf('：');
                if (idx >= 0) clean = clean.Substring(0, idx);
                clean = clean.Trim();
                if (clean.Length == 0 || clean.Length > 40) continue;

                string item = clean + (available ? "：可用" : "：不可用");
                if (!states.Contains(item)) states.Add(item);
                if (states.Count >= 12) break;
            }
        }

        static int[] QueryIndex(string subgroup, string setting)
        {
            string output = RunCapture("powercfg.exe",
                "/query SCHEME_CURRENT " + subgroup + " " + setting, 15000);
            if (string.IsNullOrEmpty(output)) return null;
            int ac = -1, dc = -1;
            string[] lines = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in lines)
            {
                string line = raw;
                bool isAc = line.Contains("当前交流") || line.IndexOf("Current AC", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isDc = line.Contains("当前直流") || line.IndexOf("Current DC", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isAc && !isDc) continue;
                Match hm = HexRx.Match(line);
                if (!hm.Success) continue;
                long v;
                if (!TryParseHex(hm.Value, out v)) continue;
                if (isAc) ac = (int)v;
                if (isDc) dc = (int)v;
            }
            if (ac < 0 && dc < 0) return null;
            if (ac < 0) ac = dc;
            if (dc < 0) dc = ac;
            return new int[] { ac, dc };
        }

        static bool TryParseHex(string s, out long v)
        {
            v = 0;
            try
            {
                string h = s.StartsWith("0x") || s.StartsWith("0X") ? s.Substring(2) : s;
                v = Convert.ToInt64(h, 16);
                return true;
            }
            catch { return false; }
        }

        static int SecondsToMinutes(int sec)
        {
            if (sec <= 0) return 0;
            return (sec + 30) / 60;
        }

        // ---------------- 电池（root\wmi，3 秒超时兜底） ----------------

        static void QueryBattery(PowerStatus st)
        {
            Exception err = null;
            Thread th = new Thread(delegate()
            {
                try
                {
                    ConnectionOptions co = new ConnectionOptions();
                    co.Timeout = TimeSpan.FromSeconds(3);
                    ManagementScope scope = new ManagementScope(@"\\.\root\wmi", co);
                    scope.Connect();

                    uint remaining = 0, full = 0, design = 0;
                    bool found = false;
                    bool charging = false, discharging = false, online = false;

                    using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope,
                        new ObjectQuery("SELECT * FROM BatteryStatus")))
                    using (ManagementObjectCollection col = searcher.Get())
                    {
                        foreach (ManagementObject mo in col)
                        {
                            try
                            {
                                found = true;
                                remaining = ToUInt(mo["RemainingCapacity"]);
                                charging = ToBool(mo["Charging"]);
                                discharging = ToBool(mo["Discharging"]);
                                online = ToBool(mo["PowerOnline"]);
                            }
                            finally { mo.Dispose(); }
                            break;
                        }
                    }

                    TryCapacity(scope, "BatteryFullChargedCapacity", "FullChargedCapacity", ref full);
                    TryCapacity(scope, "BatteryStaticData", "DesignedCapacity", ref design);

                    if (found)
                    {
                        // 部分台式机/虚拟机也会暴露全 0 的 BatteryStatus 实例，
                        // 没有容量或充放电状态时按“无电池”降级，避免显示 0% 误报。
                        bool meaningful = full > 0 || design > 0 || charging || discharging ||
                                          online || remaining > 0;
                        if (meaningful)
                        {
                            st.BatteryPresent = true;
                            st.FullCapacity = full;
                            st.DesignCapacity = design;
                            st.ChargePercent = full > 0 ? (int)Math.Max(0, Math.Min(100,
                                Math.Round(remaining * 100.0 / full))) : 0;
                            if (charging) st.BatteryStatus = "充电中";
                            else if (discharging) st.BatteryStatus = "放电中（使用电池）";
                            else if (online) st.BatteryStatus = "已接通电源（未充电/已充满）";
                            else st.BatteryStatus = "状态未知";
                            if (design > 0 && full > 0)
                                st.HealthPercent = (int)Math.Max(0, Math.Min(100,
                                    Math.Round(full * 100.0 / design)));
                            else st.HealthPercent = 0;
                        }
                    }
                }
                catch (Exception ex) { err = ex; }
            });
            th.IsBackground = true;
            try { th.Start(); } catch { err = null; }
            if (!th.Join(4000))
            {
                // WMI 超时：按无电池降级，绝不继续等待
                return;
            }
            if (err != null) st.BatteryPresent = false;
        }

        static void TryCapacity(ManagementScope scope, string table, string field, ref uint value)
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(scope,
                    new ObjectQuery("SELECT * FROM " + table)))
                using (ManagementObjectCollection col = searcher.Get())
                {
                    foreach (ManagementObject mo in col)
                    {
                        try { value = ToUInt(mo[field]); }
                        finally { mo.Dispose(); }
                        break;
                    }
                }
            }
            catch { }
        }

        static uint ToUInt(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToUInt32(o); }
            catch
            {
                try { return (uint)Convert.ToInt64(o); }
                catch { return 0; }
            }
        }

        static bool ToBool(object o)
        {
            if (o == null) return false;
            try { return Convert.ToBoolean(o); }
            catch { return false; }
        }

        // ==================== 计划切换 ====================

        public static void SetPlan(string aliasOrGuid)
        {
            SetPlan(aliasOrGuid, null);
        }

        public static void SetPlan(string aliasOrGuid, Action<string> log)
        {
            string target = (aliasOrGuid ?? "").Trim();
            string resolved = target;
            string display = target;

            if (target.Equals("high", StringComparison.OrdinalIgnoreCase))
            {
                resolved = GuidHigh;
                display = "高性能";
            }
            else if (target.Equals("balanced", StringComparison.OrdinalIgnoreCase))
            {
                resolved = GuidBalanced;
                display = "平衡";
            }
            else if (target.Equals("powerSaver", StringComparison.OrdinalIgnoreCase) ||
                     target.Equals("saver", StringComparison.OrdinalIgnoreCase))
            {
                resolved = GuidSaver;
                display = "节能";
            }
            else if (target.Equals("ultimate", StringComparison.OrdinalIgnoreCase))
            {
                resolved = EnsureUltimatePlan(log);
                display = "卓越性能";
            }
            else if (!GuidRx.IsMatch(target))
            {
                if (log != null) log("无法识别的电源计划标识：" + target);
                Audit("切换电源计划", target, false, "标识无法识别");
                return;
            }

            string output;
            int code = RunCapture("powercfg.exe", "/setactive " + resolved, 20000, out output);
            bool ok = code == 0;
            if (log != null)
                log((ok ? "✔ 已切换到「" + display + "」" : "✘ 切换失败（退出码 " + code + "）") +
                    (string.IsNullOrEmpty(output) ? "" : " " + Compact(output, 120)));
            Audit("切换电源计划", display, ok, ok ? "GUID=" + resolved : Compact(output, 200));
        }

        /// <summary>卓越性能方案默认不存在：先 duplicatescheme，再从 /list 找已存在的副本。</summary>
        static string EnsureUltimatePlan(Action<string> log)
        {
            string output;
            int code = RunCapture("powercfg.exe",
                "/duplicatescheme " + GuidUltimateTemplate, 30000, out output);
            Match m = GuidRx.Match(output ?? "");
            if (code == 0 && m.Success)
            {
                if (log != null) log("已创建卓越性能方案：" + m.Value);
                return m.Value;
            }

            // 已存在（重复创建会失败）：从 /list 按中英文名找
            string list = RunCapture("powercfg.exe", "/list", 15000);
            if (!string.IsNullOrEmpty(list))
            {
                string[] lines = list.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string line in lines)
                {
                    bool hit = line.Contains("卓越性能") ||
                               line.IndexOf("Ultimate Performance", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) continue;
                    Match gm = GuidRx.Match(line);
                    if (gm.Success)
                    {
                        if (log != null) log("使用已存在的卓越性能方案：" + gm.Value);
                        return gm.Value;
                    }
                }
            }
            if (log != null) log("未能创建或找到卓越性能方案（可能需要管理员权限）：" + Compact(output, 160));
            return GuidUltimateTemplate;
        }

        // ==================== 电源动作 ====================

        public static void Action(string kind)
        {
            Action(kind, null);
        }

        public static void Action(string kind, Action<string> log)
        {
            string k = (kind ?? "").Trim().ToLowerInvariant();
            string file = "powercfg.exe";
            string args = "";
            string actionName = "";
            int timeout = 20000;

            switch (k)
            {
                case "sleep":
                    args = "/standby";
                    actionName = "睡眠";
                    timeout = 15000;
                    break;
                case "hibernate":
                    // 先确保休眠可用，再触发休眠
                    SetHibernate(true, log);
                    file = "shutdown.exe";
                    args = "/h";
                    actionName = "休眠";
                    timeout = 15000;
                    break;
                case "shutdown":
                    file = "shutdown.exe";
                    args = "/s /t 30";
                    actionName = "关机（30 秒倒计时）";
                    timeout = 10000;
                    break;
                case "restart":
                    file = "shutdown.exe";
                    args = "/r /t 30";
                    actionName = "重启（30 秒倒计时）";
                    timeout = 10000;
                    break;
                default:
                    if (log != null) log("未知电源动作：" + kind);
                    return;
            }

            string output;
            int code = RunCapture(file, args, timeout, out output);
            bool ok = code == 0;
            if (log != null)
                log((ok ? "✔ 已执行：" + actionName : "✘ " + actionName + "失败（退出码 " + code + "）") +
                    (string.IsNullOrEmpty(output) ? "" : " " + Compact(output, 160)));
            Audit("电源动作", actionName, ok, args);
        }

        // ==================== 设置 ====================

        public static void SetSettings(PowerSettings s, Action<string> log)
        {
            if (s == null) return;
            int fails = 0;

            // ① 显示器 / 睡眠 / 硬盘超时（powercfg /change，单位分钟，0=从不）
            fails += RunCmd(log, "monitor-timeout-ac", s.MonitorAc) ? 0 : 1;
            fails += RunCmd(log, "monitor-timeout-dc", s.MonitorDc) ? 0 : 1;
            fails += RunCmd(log, "standby-timeout-ac", s.SleepAc) ? 0 : 1;
            fails += RunCmd(log, "standby-timeout-dc", s.SleepDc) ? 0 : 1;
            fails += RunCmd(log, "disk-timeout-ac", s.DiskAc) ? 0 : 1;
            fails += RunCmd(log, "disk-timeout-dc", s.DiskDc) ? 0 : 1;

            // ② 合盖动作（SUB_BUTTONS / LIDACTION）
            fails += SetIndex(log, SubButtons, SettingLid, s.LidAc, s.LidDc) ? 0 : 1;
            // ③ 无线节能
            fails += SetIndex(log, SubWireless, SettingWireless, s.WirelessAc, s.WirelessDc) ? 0 : 1;
            // ④ PCIe ASPM
            fails += SetIndex(log, SubPcie, SettingPcieAspm, s.PcieAc, s.PcieDc) ? 0 : 1;
            // ⑤ 唤醒后需要密码（CONSOLELOCK，AC/DC 同步）
            int lockVal = s.ConsoleLock ? 1 : 0;
            fails += SetIndex(log, SubNone, SettingConsoleLock, lockVal, lockVal) ? 0 : 1;

            // ⑤ 激活当前方案使设置立即生效
            string outp;
            int code = RunCapture("powercfg.exe", "/setactive SCHEME_CURRENT", 15000, out outp);
            if (code != 0) fails++;

            // ⑥ 休眠 / 快速启动（先休眠后快速启动）
            if (!SetHibernate(s.Hibernate, log)) fails++;
            if (!SetFastStartup(s.FastStartup, log)) fails++;

            Audit("修改电源设置", "超时/硬盘/合盖/无线/PCIe/唤醒密码/休眠/快速启动", fails == 0,
                "monitor=" + s.MonitorAc + "/" + s.MonitorDc +
                " sleep=" + s.SleepAc + "/" + s.SleepDc +
                " disk=" + s.DiskAc + "/" + s.DiskDc +
                " lid=" + s.LidAc + "/" + s.LidDc +
                " wireless=" + s.WirelessAc + "/" + s.WirelessDc +
                " pcie=" + s.PcieAc + "/" + s.PcieDc +
                " consoleLock=" + (s.ConsoleLock ? 1 : 0) +
                " hibernate=" + (s.Hibernate ? "on" : "off") +
                " fastStartup=" + (s.FastStartup ? "on" : "off") +
                (fails > 0 ? "；失败项=" + fails : ""));
        }

        static bool RunCmd(Action<string> log, string setting, int minutes)
        {
            string output;
            int code = RunCapture("powercfg.exe", "/change " + setting + " " + minutes, 15000, out output);
            if (log != null)
                log((code == 0 ? "✔ " : "✘ ") + setting + " = " + minutes + " 分钟" +
                    (code == 0 ? "" : "（退出码 " + code + " " + Compact(output, 100) + "）"));
            return code == 0;
        }

        static bool SetIndex(Action<string> log, string subgroup, string setting, int ac, int dc)
        {
            bool ok = true;
            string output;
            int c1 = RunCapture("powercfg.exe",
                "/setacvalueindex SCHEME_CURRENT " + subgroup + " " + setting + " " + ac, 15000, out output);
            int c2 = RunCapture("powercfg.exe",
                "/setdcvalueindex SCHEME_CURRENT " + subgroup + " " + setting + " " + dc, 15000, out output);
            ok = c1 == 0 && c2 == 0;
            if (log != null)
                log((ok ? "✔ " : "✘ ") + "高级电源项 " + setting + "（AC=" + ac + ", DC=" + dc + "）" +
                    (ok ? "" : "（需管理员权限）"));
            return ok;
        }

        public static bool SetHibernate(bool on)
        {
            return SetHibernate(on, null);
        }

        public static bool SetHibernate(bool on, Action<string> log)
        {
            string output;
            int code = RunCapture("powercfg.exe", "/hibernate " + (on ? "on" : "off"), 30000, out output);
            bool ok = code == 0;
            if (log != null)
                log((ok ? "✔ " : "✘ ") + "休眠已" + (on ? "开启" : "关闭") +
                    (ok ? (on ? "（hiberfil.sys 将创建）" : "（hiberfil.sys 将由系统移除）")
                        : "（退出码 " + code + "，需要管理员权限）"));
            Audit("休眠开关", on ? "开启休眠" : "关闭休眠", ok, Compact(output, 200));
            return ok;
        }

        public static bool SetFastStartup(bool on)
        {
            return SetFastStartup(on, null);
        }

        public static bool SetFastStartup(bool on, Action<string> log)
        {
            // 开启快速启动前先确保休眠开启（快速启动依赖休眠文件）
            if (on && !HibernateCurrentlyOn())
            {
                if (!SetHibernate(true, log))
                {
                    if (log != null) log("✘ 无法开启休眠，快速启动不能启用。");
                    Audit("快速启动", on ? "开启" : "关闭", false, "休眠未启用");
                    return false;
                }
            }
            try
            {
                using (RegistryKey key = Registry.LocalMachine.CreateSubKey(SessionPowerPath))
                {
                    key.SetValue("HiberbootEnabled", on ? 1 : 0, RegistryValueKind.DWord);
                }
                if (log != null) log((on ? "✔ 快速启动已开启" : "✔ 快速启动已关闭"));
                Audit("快速启动", on ? "开启" : "关闭", true, "HiberbootEnabled=" + (on ? 1 : 0));
                return true;
            }
            catch (Exception ex)
            {
                if (log != null) log("✘ 快速启动设置失败（需要管理员权限）：" + ex.Message);
                Audit("快速启动", on ? "开启" : "关闭", false, ex.Message);
                return false;
            }
        }

        static bool HibernateCurrentlyOn()
        {
            int? v = ReadDwordNullable(PowerRegPath, "HibernateEnabled");
            if (v.HasValue) return v.Value == 1;
            string sysDrive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            try { return File.Exists(Path.Combine(sysDrive ?? "C:\\", "hiberfil.sys")); }
            catch { return false; }
        }

        // ---------------- 注册表 / 进程 / 审计 ----------------

        static int ReadDword(string path, string name)
        {
            int? v = ReadDwordNullable(path, name);
            return v.HasValue ? v.Value : 0;
        }

        static int? ReadDwordNullable(string path, string name)
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path))
                {
                    if (key == null) return null;
                    object o = key.GetValue(name);
                    if (o == null) return null;
                    return Convert.ToInt32(o);
                }
            }
            catch { return null; }
        }

        static string RunCapture(string file, string args, int timeoutMs)
        {
            string output;
            RunCapture(file, args, timeoutMs, out output);
            return output;
        }

        public static int RunCapture(string file, string args, int timeoutMs, out string output)
        {
            StringBuilder sb = new StringBuilder();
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
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) lock (sb) { sb.AppendLine(e.Data); }
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) lock (sb) { sb.AppendLine(e.Data); }
                };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    lock (sb) { sb.AppendLine("（命令超时，已终止）"); }
                    output = sb.ToString();
                    return -1;
                }
                int code = p.ExitCode;
                output = sb.ToString();
                return code;
            }
            catch (Exception ex)
            {
                output = "执行失败：" + ex.Message;
                return -1;
            }
            finally
            {
                if (p != null) p.Dispose();
            }
        }

        static void Audit(string action, string target, bool ok, string detail)
        {
            try
            {
                Fusion.OpsAudit.Write("电源管理", action, Environment.MachineName, ok,
                    (target ?? "") + "｜" + (detail ?? ""));
            }
            catch { }
        }

        static string Compact(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            while (s.IndexOf("  ") >= 0) s = s.Replace("  ", " ");
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "…";
        }
    }
}
