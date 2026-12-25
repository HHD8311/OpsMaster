// ============================================================
//  服务医生（ServiceMedic）—— v10.8 新增模块
//  · 服务体检：本机全部服务 / 驱动的状态、启动类型、登录身份与依赖一览
//  · 服务诊断：针对「服务无法启动（1053 / 1067 / 1068 / 1069 / 1058 / 5 / 2 等）」
//    逐项排查——启动类型、依赖链、可执行文件、svchost 的 ServiceDll、
//    登录账户、端口占用、系统事件日志（Service Control Manager 7000/7001/7009…）
//  · 一键修复：把启动类型改回自动/手动、启动依赖、启用被禁用的依赖、修引号、
//    改回 LocalSystem、SMB（Server 服务）专项修复
//  · 故障对照：常见错误码 → 原因 → 处理步骤，含 Server / 共享服务专章
//  编译器为 .NET Framework 4.0 自带 csc（C# 5），不要用 C# 6+ 语法
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace ServiceDoctor
{
    // ==================== 服务条目 ====================

    internal class SvcInfo
    {
        public string Name = "";
        public string Display = "";
        public string State = "";        // 运行中 / 已停止 / 启动中 …
        public string StateRaw = "";     // Running / Stopped …
        public int StartRaw = -1;
        public bool Delayed;
        public int SvcType;
        public string ImagePath = "";
        public string Account = "";
        public string ServiceDll = "";
        public string Desc = "";
        public string[] Deps = new string[0];

        public bool IsDriver
        {
            get { return (SvcType & 0x0F) != 0; }
        }

        public bool Running
        {
            get { return StateRaw == "Running"; }
        }

        // 应当自动起来却没起来 —— 体检列表里标红的就是这类
        public bool Abnormal
        {
            get { return !IsDriver && StartRaw >= 0 && StartRaw <= 2 && StateRaw != "Running"; }
        }

        public string StartText
        {
            get
            {
                switch (StartRaw)
                {
                    case 0: return "引导启动";
                    case 1: return "系统启动";
                    case 2: return Delayed ? "自动（延迟）" : "自动";
                    case 3: return "手动";
                    case 4: return "已禁用";
                    default: return "未知";
                }
            }
        }

        public string TypeText
        {
            get
            {
                if (SvcType == 0) return "未知";
                if ((SvcType & 0x02) != 0) return "文件系统驱动";
                if ((SvcType & 0x01) != 0) return "内核驱动";
                if ((SvcType & 0x08) != 0) return "识别器驱动";
                if ((SvcType & 0x04) != 0) return "适配器驱动";
                if ((SvcType & 0x100) != 0) return "交互式服务";
                if ((SvcType & 0x20) != 0) return "共享进程服务";
                if ((SvcType & 0x10) != 0) return "独立进程服务";
                if ((SvcType & 0x200) != 0) return "打包服务";
                return "服务";
            }
        }

        public string AccountText
        {
            get
            {
                if (string.IsNullOrEmpty(Account)) return "LocalSystem";
                if (Account.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase)) return "LocalSystem";
                if (Account.Equals("NT AUTHORITY\\LocalService", StringComparison.OrdinalIgnoreCase)) return "LocalService";
                if (Account.Equals("NT AUTHORITY\\NetworkService", StringComparison.OrdinalIgnoreCase)) return "NetworkService";
                return Account;
            }
        }
    }

    // ==================== 诊断结论 ====================

    internal class Finding
    {
        public int Level;            // 0 正常 1 提示 2 警告 3 错误
        public string Title = "";
        public string Detail = "";
        public string FixId = "";    // 空 = 只能手动处理
        public string FixLabel = "";
        public bool Danger;          // 修复前要二次确认（改动较大）

        public string LevelText
        {
            get { return Level == 0 ? "正常" : (Level == 1 ? "提示" : (Level == 2 ? "警告" : "错误")); }
        }

        public string FixText
        {
            get { return string.IsNullOrEmpty(FixId) ? "" : (string.IsNullOrEmpty(FixLabel) ? "一键修复" : FixLabel); }
        }
    }

    internal class DiagResult
    {
        public string Name = "";
        public string Display = "";
        public List<Finding> Items = new List<Finding>();
        public int Errors;
        public int Warns;
        public string Summary = "";
    }

    // ==================== 扫描 ====================

    internal static class SvcCore
    {
        public const string SvcRegPath = @"SYSTEM\CurrentControlSet\Services";

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int SHLoadIndirectString(string source, StringBuilder outBuf, int cchOutBuf, IntPtr reserved);

        /// <summary>服务显示名常写成「@%SystemRoot%\system32\xxx.dll,-1001」的间接字符串，这里解析成人话</summary>
        public static string ResolveText(string s)
        {
            if (string.IsNullOrEmpty(s) || !s.StartsWith("@")) return s;
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int hr = SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero);
                if (hr == 0 && sb.Length > 0) return sb.ToString();
            }
            catch { }
            return s;
        }

        public static List<SvcInfo> Load()
        {
            List<SvcInfo> list = new List<SvcInfo>();
            RegistryKey root = null;
            try { root = Registry.LocalMachine.OpenSubKey(SvcRegPath); }
            catch { }
            if (root == null) return list;

            using (root)
            {
                string[] names = root.GetSubKeyNames();
                foreach (string name in names)
                {
                    RegistryKey sk = null;
                    try { sk = root.OpenSubKey(name); }
                    catch { }
                    if (sk == null) continue;
                    using (sk)
                    {
                        try
                        {
                            int type = ToInt(sk.GetValue("Type"));
                            if (type == 0) continue;
                            SvcInfo s = new SvcInfo();
                            s.Name = name;
                            s.SvcType = type;
                            s.StartRaw = ToInt(sk.GetValue("Start"));
                            s.Delayed = ToInt(sk.GetValue("DelayedAutoStart")) == 1;
                            s.ImagePath = ToStr(sk.GetValue("ImagePath"));
                            s.Account = ToStr(sk.GetValue("ObjectName"));
                            s.Display = ToStr(sk.GetValue("DisplayName"));
                            if (string.IsNullOrEmpty(s.Display)) s.Display = name;
                            else s.Display = ResolveText(s.Display);
                            s.Desc = ResolveText(ToStr(sk.GetValue("Description")));
                            object dep = sk.GetValue("DependOnService");
                            string[] deps = dep as string[];
                            if (deps != null) s.Deps = deps;
                            if (s.ImagePath.IndexOf("svchost", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                try
                                {
                                    using (RegistryKey pk = sk.OpenSubKey("Parameters"))
                                    {
                                        if (pk != null) s.ServiceDll = ToStr(pk.GetValue("ServiceDll"));
                                    }
                                }
                                catch { }
                            }
                            FillState(s);
                            list.Add(s);
                        }
                        catch { }
                    }
                }
            }
            list.Sort(delegate(SvcInfo a, SvcInfo b)
            {
                return string.Compare(a.Display, b.Display, StringComparison.CurrentCulture);
            });
            return list;
        }

        public static SvcInfo Find(List<SvcInfo> list, string name)
        {
            if (list == null || string.IsNullOrEmpty(name)) return null;
            foreach (SvcInfo s in list)
                if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        public static void FillState(SvcInfo s)
        {
            s.StateRaw = "Unknown";
            s.State = "未知";
            try
            {
                using (ServiceController sc = new ServiceController(s.Name))
                {
                    ServiceControllerStatus st = sc.Status;
                    s.StateRaw = st.ToString();
                    s.State = StateText(st);
                }
            }
            catch (InvalidOperationException)
            {
                // 服务不存在或已被标记删除（1075 的常见来源）
                s.State = "不存在/待删除";
                s.StateRaw = "Missing";
            }
            catch (Exception)
            {
                s.State = "读取失败";
                s.StateRaw = "Unknown";
            }
        }

        public static string StateText(ServiceControllerStatus st)
        {
            switch (st)
            {
                case ServiceControllerStatus.Running: return "运行中";
                case ServiceControllerStatus.Stopped: return "已停止";
                case ServiceControllerStatus.StartPending: return "启动中";
                case ServiceControllerStatus.StopPending: return "停止中";
                case ServiceControllerStatus.Paused: return "已暂停";
                case ServiceControllerStatus.PausePending: return "暂停中";
                case ServiceControllerStatus.ContinuePending: return "恢复中";
                default: return "未知";
            }
        }

        public static int ToInt(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToInt32(o); }
            catch { return 0; }
        }

        public static string ToStr(object o)
        {
            if (o == null) return "";
            string s = Convert.ToString(o);
            return s == null ? "" : s.Trim();
        }

        // ==================== 可执行文件解析 ====================

        /// <summary>把 ImagePath 里的环境变量、\SystemRoot\、\??\ 前缀与引号都处理掉，取真实文件路径</summary>
        public static string ExePath(string imagePath, out bool quoted, out bool hasSpaceNoQuote)
        {
            quoted = false;
            hasSpaceNoQuote = false;
            if (string.IsNullOrEmpty(imagePath)) return "";

            string raw = imagePath.Trim();
            if (raw.StartsWith("\""))
            {
                quoted = true;
                int end = raw.IndexOf('"', 1);
                raw = (end > 1) ? raw.Substring(1, end - 1) : raw.Trim('"');
                return ExpandPath(raw);
            }

            // 未加引号：先看整串是不是一个真实存在的路径（路径本身带空格时会命中）
            string whole = ExpandPath(raw);
            try
            {
                if (File.Exists(whole))
                {
                    hasSpaceNoQuote = whole.IndexOf(' ') > 0;
                    return whole;
                }
            }
            catch { }

            // 再按「svchost.exe -k netsvcs」「xxx.exe -service」这种带参数的写法切出可执行文件
            string head = raw;
            int exeIdx = raw.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0) head = raw.Substring(0, exeIdx + 4);
            else
            {
                int sp = raw.IndexOf(' ');
                if (sp > 0) head = raw.Substring(0, sp);
            }
            string path = ExpandPath(head);
            hasSpaceNoQuote = path.IndexOf(' ') > 0;
            return path;
        }

        public static string ExpandPath(string p)
        {
            string s = p;
            try { s = Environment.ExpandEnvironmentVariables(s); }
            catch { }
            if (s.StartsWith(@"\??\")) s = s.Substring(4);
            if (s.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
                s = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), s.Substring(12));
            else if (s.StartsWith(@"%SystemRoot%\", StringComparison.OrdinalIgnoreCase))
                s = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), s.Substring(13));
            else if (s.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase))
                s = Path.Combine(SystemDir(), s.Substring(9));
            else if (s.StartsWith(@"\System32\", StringComparison.OrdinalIgnoreCase))
                s = Path.Combine(SystemDir(), s.Substring(10));
            if (s.IndexOf(':') < 0 && !s.StartsWith(@"\\"))
                s = Path.Combine(SystemDir(), s);
            return s;
        }

        public static string SystemDir()
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.System);
        }

        // ==================== 诊断 ====================

        static readonly Dictionary<string, int[]> PortMap = BuildPortMap();

        static Dictionary<string, int[]> BuildPortMap()
        {
            Dictionary<string, int[]> m = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
            m["LanmanServer"] = new int[] { 445 };
            m["Dnscache"] = new int[] { 53 };
            m["W32Time"] = new int[] { 123 };
            m["WinRM"] = new int[] { 5985, 5986 };
            m["TermService"] = new int[] { 3389 };
            m["MSSQLSERVER"] = new int[] { 1433 };
            m["MSSQL$SQLEXPRESS"] = new int[] { 1433 };
            m["MySQL"] = new int[] { 3306 };
            m["W3SVC"] = new int[] { 80, 443 };
            m["FTPSVC"] = new int[] { 21 };
            m["SMTPSVC"] = new int[] { 25 };
            m["RpcSs"] = new int[] { 135 };
            m["LanmanWorkstation"] = new int[] { 445 };
            return m;
        }

        static readonly Dictionary<int, string> ScmHints = BuildScmHints();

        static Dictionary<int, string> BuildScmHints()
        {
            Dictionary<int, string> m = new Dictionary<int, string>();
            m[7000] = "服务因「系统找不到指定的文件」无法启动 —— 可执行文件被删/被杀软隔离，或 ImagePath 写错";
            m[7001] = "依赖服务无法启动 —— 先修依赖链（本模块「启用/启动依赖」）";
            m[7003] = "服务登录身份无效 —— 改回 LocalSystem 或重设账户密码";
            m[7005] = "服务账户权限不足";
            m[7009] = "等待服务连接超时（30 秒）—— 服务卡在初始化，常见于数据库/磁盘/网络挂载";
            m[7011] = "等待服务事务响应超时 —— 服务内部死锁或磁盘 IO 卡住";
            m[7023] = "服务终止并返回错误码 —— 看应用程序日志里对应进程的崩溃记录";
            m[7024] = "服务因特定于服务的错误终止 —— 多为程序自身配置/数据文件问题";
            m[7031] = "服务意外终止，系统将重新启动它 —— 程序崩溃，建议升级/重装";
            m[7034] = "服务意外终止（无重启计划）—— 同上，重点看进程崩溃日志";
            m[7038] = "服务无法使用当前配置的密码登录 —— 账户密码已改或已过期";
            m[7045] = "系统安装了新服务 —— 若时间点异常，需核查是否为第三方软件/可疑程序";
            m[7047] = "服务控制处理程序超时";
            return m;
        }

        // 已知服务的依赖兜底说明（被精简系统删掉依赖项时给出人话解释）
        static readonly Dictionary<string, string> DepNote = BuildDepNote();

        static Dictionary<string, string> BuildDepNote()
        {
            Dictionary<string, string> m = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            m["SamSS"] = "安全账户管理器（SamSS），被禁用/停止后 Server 等服务都起不来";
            m["Srv2"] = "SMB 2.x 服务器驱动（Srv2），共享服务 Server 的核心依赖";
            m["Srvnet"] = "SMB 网络驱动（Srvnet），与 Srv2 一起提供共享传输";
            m["Srv"] = "SMB 1.x 服务器驱动（Srv），被精简时常见缺失";
            m["MRxSmb"] = "SMB 客户端驱动";
            m["Rdbss"] = "网络微型重定向器（Rdbss）";
            m["Mup"] = "多 UNC 提供程序（Mup），访问 \\\\服务器\\共享 需要它";
            m["BFE"] = "基础筛选引擎（BFE），防火墙/安全软件依赖";
            m["RpcSs"] = "远程过程调用（RpcSs），绝大多数服务都依赖它";
            m["DcomLaunch"] = "DCOM 服务进程启动器（DcomLaunch）";
            m["PlugPlay"] = "即插即用（PlugPlay）";
            m["Winmgmt"] = "WMI 服务（Winmgmt）";
            return m;
        }

        /// <summary>对一个服务做完整诊断</summary>
        public static DiagResult Diagnose(List<SvcInfo> all, string name)
        {
            DiagResult r = new DiagResult();
            r.Name = name;
            SvcInfo s = Find(all, name);
            if (s == null)
            {
                r.Errors = 1;
                r.Summary = "没有找到名为 " + name + " 的服务（注册表项不存在）。";
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "服务不存在";
                f.Detail = "注册表 HKLM\\SYSTEM\\CurrentControlSet\\Services 下没有 " + name +
                           "。可能是服务已被卸载（1075），或名称写错。请确认服务名（sc query 或 services.msc 里的「服务名称」）。";
                r.Items.Add(f);
                return r;
            }

            r.Display = s.Display;

            // ① 状态 + 启动类型
            if (s.StartRaw == 4)
            {
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "启动类型被设为「已禁用」";
                f.Detail = "被禁用是最常见的「服务起不来」原因：优化工具、第三方安全软件、手动操作系统会把它改成禁用。" +
                           "改回自动（或手动）后即可尝试启动。";
                f.FixId = "setauto";
                f.FixLabel = "改为自动并启动";
                r.Items.Add(f);
            }
            else if (s.StartRaw == 3 && !s.Running)
            {
                Finding f = new Finding();
                f.Level = 1;
                f.Title = "手动启动，当前已停止";
                f.Detail = "手动类型的服务平时不运行是正常的；如果某个功能依赖它，可以启动并改成自动。";
                f.FixId = "start";
                f.FixLabel = "启动服务";
                r.Items.Add(f);
            }
            else if (s.StartRaw >= 0 && s.StartRaw <= 2 && !s.Running)
            {
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "设为自动启动，但当前没有运行";
                f.Detail = "服务应当随系统自动运行却停在「" + s.State + "」。多数情况下直接启动即可；" +
                           "如果启动后马上又停止，说明是程序内部问题（错误 1067/7023），请看下面的事件日志与依赖检查结果。";
                f.FixId = "start";
                f.FixLabel = "立即启动";
                r.Items.Add(f);
            }
            else if (s.Running)
            {
                Finding f = new Finding();
                f.Level = 0;
                f.Title = "服务正在运行";
                f.Detail = "当前状态正常（" + s.StartText + "）。如果功能仍然不可用，问题通常不在服务本身，" +
                           "而是端口/防火墙/权限（例如 Server 服务在跑但共享访问不了，多半是 445 被防火墙拦）。";
                r.Items.Add(f);
            }
            else if (s.StateRaw == "Missing")
            {
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "服务已标记删除（1075）";
                f.Detail = "注册表里有键、但服务控制管理器里查不到，通常是卸载残留。需要重启一次让系统清理标记，" +
                           "或重新安装提供该服务的程序。";
                r.Items.Add(f);
            }

            // ② 依赖链（递归）
            CheckDeps(all, s, r);

            // ③ 可执行文件 / ServiceDll
            CheckBinary(s, r);

            // ④ 登录身份
            CheckAccount(s, r);

            // ⑤ 端口占用
            CheckPort(s, r);

            // ⑥ Server 服务专项（SMB 共享）
            if (string.Equals(s.Name, "LanmanServer", StringComparison.OrdinalIgnoreCase))
                CheckSmbServer(all, s, r);

            // ⑦ 系统事件日志证据
            CheckEvents(s, r);

            foreach (Finding f in r.Items)
            {
                if (f.Level == 3) r.Errors++;
                else if (f.Level == 2) r.Warns++;
            }
            r.Items.Sort(delegate(Finding a, Finding b) { return b.Level.CompareTo(a.Level); });
            if (r.Errors == 0 && r.Warns == 0)
                r.Summary = "未发现会阻止启动的问题（依赖、文件、账户、日志均正常）。";
            else
                r.Summary = "发现 " + r.Errors + " 项错误、" + r.Warns + " 项警告。";
            return r;
        }

        static void CheckDeps(List<SvcInfo> all, SvcInfo s, DiagResult r)
        {
            List<string> chain = new List<string>();
            List<string> missing = new List<string>();
            List<string> disabled = new List<string>();
            List<string> stopped = new List<string>();
            WalkDeps(all, s, chain, missing, disabled, stopped, 0);

            if (missing.Count > 0)
            {
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "依赖项不存在：" + string.Join("、", missing.ToArray());
                f.Detail = "这些依赖在注册表里找不到，通常是系统被精简/优化工具删掉了组件，或依赖它的程序被卸载。" +
                           "这是 1068 / 1075 的典型来源，需要恢复该组件（SFC / DISM 或重装对应程序）。";
                r.Items.Add(f);
            }
            if (disabled.Count > 0)
            {
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "依赖被禁用：" + string.Join("、", disabled.ToArray());
                f.Detail = BuildDepDetail(disabled) + "依赖处于「已禁用」时，本身再正常的主服务也起不来（错误 1068 / 1058）。";
                f.FixId = "enabledeps";
                f.FixLabel = "启用依赖并启动";
                f.Danger = true;
                r.Items.Add(f);
            }
            if (stopped.Count > 0)
            {
                Finding f = new Finding();
                f.Level = 2;
                f.Title = "依赖未运行：" + string.Join("、", stopped.ToArray());
                f.Detail = "依赖服务已停止，主服务启动时会返回 1068 或一直卡在「启动中」。可以先手动启动依赖，也可以一键按顺序全部启动。";
                f.FixId = "startdeps";
                f.FixLabel = "启动依赖链";
                r.Items.Add(f);
            }
            if (missing.Count == 0 && disabled.Count == 0 && stopped.Count == 0 && chain.Count > 0)
            {
                Finding f = new Finding();
                f.Level = 0;
                f.Title = "依赖链正常";
                f.Detail = "共 " + chain.Count + " 级依赖均已就绪：" + string.Join(" → ", chain.ToArray());
                r.Items.Add(f);
            }
        }

        static string BuildDepDetail(List<string> deps)
        {
            StringBuilder sb = new StringBuilder();
            foreach (string d in deps)
            {
                if (DepNote.ContainsKey(d)) sb.Append("· ").Append(d).Append("：").Append(DepNote[d]).Append("  ");
            }
            return sb.ToString();
        }

        static void WalkDeps(List<SvcInfo> all, SvcInfo s, List<string> chain,
            List<string> missing, List<string> disabled, List<string> stopped, int depth)
        {
            if (s == null || depth > 6) return;
            foreach (string dn in s.Deps)
            {
                if (string.IsNullOrEmpty(dn) || chain.Contains(dn)) continue;
                SvcInfo d = Find(all, dn);
                chain.Add(dn);
                if (d == null)
                {
                    if (!missing.Contains(dn)) missing.Add(dn);
                    continue;
                }
                if (d.StartRaw == 4)
                {
                    if (!disabled.Contains(dn)) disabled.Add(dn);
                }
                else if (!d.Running)
                {
                    if (!stopped.Contains(dn)) stopped.Add(dn);
                }
                WalkDeps(all, d, chain, missing, disabled, stopped, depth + 1);
            }
        }

        static void CheckBinary(SvcInfo s, DiagResult r)
        {
            if (string.IsNullOrEmpty(s.ImagePath))
            {
                if (!s.IsDriver)
                {
                    Finding f = new Finding();
                    f.Level = 3;
                    f.Title = "缺少可执行文件路径（ImagePath）";
                    f.Detail = "注册表里没有 ImagePath，服务控制器无法启动它。多见于被清理软件改坏的残留项，建议卸载后重装对应程序。";
                    r.Items.Add(f);
                }
                return;
            }

            bool quoted;
            bool spaceNoQuote;
            string exe = ExePath(s.ImagePath, out quoted, out spaceNoQuote);

            if (spaceNoQuote)
            {
                Finding f = new Finding();
                f.Level = 2;
                f.Title = "可执行文件路径带空格但未加引号";
                f.Detail = "ImagePath = " + s.ImagePath + "。路径含空格又没引号时，系统会把前半截当程序、后半截当参数，导致「找不到文件」（错误 2 / 1053）。";
                f.FixId = "quote";
                f.FixLabel = "自动补引号";
                f.Danger = true;
                r.Items.Add(f);
            }

            bool exists = false;
            try { exists = File.Exists(exe); }
            catch { }
            if (!exists)
            {
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "可执行文件不存在";
                f.Detail = "找不到 " + exe + "。原因通常是：程序被卸载/被杀软隔离、盘符或路径被改动、系统文件被精简。\r\n" +
                           (s.IsDriver
                               ? "驱动文件缺失时先用「系统修复」跑 SFC + DISM 修复系统文件；仍缺则重装对应驱动。"
                               : "若属于 Windows 自带服务，用「系统修复」跑 SFC + DISM；若是第三方程序，请重新安装该程序。");
                r.Items.Add(f);
            }
            else if (!s.IsDriver)
            {
                Finding f = new Finding();
                f.Level = 0;
                f.Title = "可执行文件存在";
                f.Detail = exe;
                r.Items.Add(f);
            }

            if (!string.IsNullOrEmpty(s.ServiceDll))
            {
                string dll = Environment.ExpandEnvironmentVariables(s.ServiceDll);
                bool dllOk = false;
                try { dllOk = File.Exists(dll); }
                catch { }
                Finding f = new Finding();
                f.Level = dllOk ? 0 : 3;
                f.Title = dllOk ? "ServiceDll 存在" : "ServiceDll 缺失";
                f.Detail = (dllOk ? "svchost 加载的模块：" : "svchost 型服务加载的模块不存在：") + dll +
                           (dllOk ? "" : "。这会让服务在启动瞬间失败（错误 2 / 1053），用 SFC + DISM 修复，或重装对应组件。");
                r.Items.Add(f);
            }
        }

        static void CheckAccount(SvcInfo s, DiagResult r)
        {
            string acc = s.AccountText;
            bool builtin = acc.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase) ||
                           acc.Equals("LocalService", StringComparison.OrdinalIgnoreCase) ||
                           acc.Equals("NetworkService", StringComparison.OrdinalIgnoreCase);
            if (builtin) return;

            Finding f = new Finding();
            f.Level = 2;
            f.Title = "使用自定义登录账户：" + acc;
            f.Detail = "自定义账户一旦密码被改、账户被禁用或「作为服务登录」权限被收回，就会返回错误 1069 / 7038。" +
                       "如果这个服务不需要访问网络共享，改回 LocalSystem 最稳。";
            f.FixId = "fixaccount";
            f.FixLabel = "改回 LocalSystem";
            f.Danger = true;
            r.Items.Add(f);
        }

        static void CheckPort(SvcInfo s, DiagResult r)
        {
            int[] ports;
            if (!PortMap.TryGetValue(s.Name, out ports)) return;
            if (ports == null || ports.Length == 0) return;

            Dictionary<int, int> used = PortUsage();
            foreach (int port in ports)
            {
                int pid;
                if (!used.TryGetValue(port, out pid)) continue;
                string proc = ProcName(pid);
                if (s.Running) continue;   // 正在运行说明端口本来就是它自己占的
                Finding f = new Finding();
                f.Level = 2;
                f.Title = "端口 " + port + " 已被占用（PID " + pid + " " + proc + "）";
                f.Detail = "该服务没在运行，但端口已被别的进程占用，启动时会出现绑定失败（1053 / 1067）。" +
                           "请结束占用进程或改端口，再启动服务。";
                r.Items.Add(f);
            }
        }

        public static Dictionary<int, int> PortUsage()
        {
            Dictionary<int, int> map = new Dictionary<int, int>();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("netstat.exe", "-ano -p tcp");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi))
                {
                    string txt = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(5000);
                    foreach (string line in txt.Split('\n'))
                    {
                        string t = line.Trim();
                        if (!t.StartsWith("TCP", StringComparison.OrdinalIgnoreCase)) continue;
                        string[] parts = Regex.Split(t, "\\s+");
                        if (parts.Length < 5) continue;
                        if (!parts[3].StartsWith("LISTEN", StringComparison.OrdinalIgnoreCase)) continue;
                        string local = parts[1];
                        int idx = local.LastIndexOf(':');
                        if (idx <= 0) continue;
                        int port;
                        int pid;
                        if (!int.TryParse(local.Substring(idx + 1), out port)) continue;
                        if (!int.TryParse(parts[4], out pid)) continue;
                        if (!map.ContainsKey(port)) map[port] = pid;
                    }
                }
            }
            catch { }
            return map;
        }

        static string ProcName(int pid)
        {
            try
            {
                Process p = Process.GetProcessById(pid);
                return p.ProcessName;
            }
            catch { return "未知"; }
        }

        // Server 服务（SMB 共享）专项：依赖驱动被禁用 / 被精简是最常见的「共享突然不能用」
        static void CheckSmbServer(List<SvcInfo> all, SvcInfo s, DiagResult r)
        {
            string[] need = new string[] { "Srv2", "Srvnet", "SamSS" };
            List<string> bad = new List<string>();
            List<string> lost = new List<string>();
            foreach (string n in need)
            {
                SvcInfo d = Find(all, n);
                if (d == null) { lost.Add(n); continue; }
                if (d.StartRaw == 4 || (d.StartRaw == 3 && !d.Running && n != "SamSS")) bad.Add(n);
            }
            if (lost.Count > 0)
            {
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "SMB 依赖组件缺失：" + string.Join("、", lost.ToArray());
                f.Detail = "Server 服务依赖 " + string.Join("、", lost.ToArray()) + "，注册表里已经没有了。" +
                           "常见于「系统精简版」或卸载了 SMB 功能：在「启用或关闭 Windows 功能」里勾选" +
                           "「SMB 1.0/CIFS 文件共享支持」，再执行 DISM 修复。";
                r.Items.Add(f);
            }
            if (bad.Count > 0)
            {
                Finding f = new Finding();
                f.Level = 3;
                f.Title = "SMB 相关驱动/服务被禁用：" + string.Join("、", bad.ToArray());
                f.Detail = BuildDepDetail(bad) + "把它们恢复为系统/自动启动后，Server 服务才能正常监听 445 端口。";
                f.FixId = "smbdeps";
                f.FixLabel = "修复 SMB 依赖";
                f.Danger = true;
                r.Items.Add(f);
            }

            // 共享相关注册表开关：SMB1 已移除时给出说明（不影响 Server 本身，但会影响老设备访问）
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters"))
                {
                    if (k != null)
                    {
                        int smb1 = ToInt(k.GetValue("SMB1"));
                        if (smb1 == 0)
                        {
                            Finding f = new Finding();
                            f.Level = 1;
                            f.Title = "SMB1 协议已关闭（SMB1=0）";
                            f.Detail = "Win10/11 默认已移除 SMB1。老式扫描仪、复印机、XP/Win7 设备访问共享可能失败，但不会影响 Server 服务启动。";
                            r.Items.Add(f);
                        }
                    }
                }
            }
            catch { }

            if (s.Running)
            {
                Dictionary<int, int> used = PortUsage();
                int pid;
                if (!used.TryGetValue(445, out pid))
                {
                    Finding f = new Finding();
                    f.Level = 2;
                    f.Title = "Server 在运行，但 445 端口没有监听";
                    f.Detail = "共享访问会失败。检查：① 网卡属性里是否勾选「Microsoft 网络的文件和打印机共享」；" +
                               "② Srv2 / Srvnet 驱动是否正常；③ 是否有安全软件拦截了 SMB。";
                    r.Items.Add(f);
                }
                else
                {
                    Finding f = new Finding();
                    f.Level = 0;
                    f.Title = "445 端口正常监听（PID " + pid + "）";
                    f.Detail = "若客户端仍访问不了共享，重点排查防火墙放行与账号密码，而不是服务本身。";
                    r.Items.Add(f);
                }
            }
        }

        static void CheckEvents(SvcInfo s, DiagResult r)
        {
            List<string> lines = new List<string>();
            int worst = 0;
            try
            {
                string xpath = "*[System[Provider[@Name='Service Control Manager']]]";
                EventLogQuery q = new EventLogQuery("System", PathType.LogName, xpath);
                q.ReverseDirection = true;
                DateTime floor = DateTime.Now.AddDays(-7);
                using (EventLogReader reader = new EventLogReader(q))
                {
                    int guard = 0;
                    EventRecord rec;
                    while ((rec = reader.ReadEvent()) != null && guard < 400)
                    {
                        guard++;
                        using (rec)
                        {
                            DateTime? t = rec.TimeCreated;
                            if (t.HasValue && t.Value < floor) break;
                            string msg = "";
                            try { msg = rec.FormatDescription() ?? ""; }
                            catch { }
                            if (msg.Length == 0) continue;
                            bool hit = msg.IndexOf(s.Display, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                       msg.IndexOf(s.Name, StringComparison.OrdinalIgnoreCase) >= 0;
                            if (!hit) continue;
                            int id = rec.Id;
                            string hint;
                            ScmHints.TryGetValue(id, out hint);
                            string level = "错误";
                            try
                            {
                                if (rec.Level.HasValue && rec.Level.Value <= 3) level = "错误";
                                else level = "警告";
                            }
                            catch { }
                            lines.Add("[" + (t.HasValue ? t.Value.ToString("MM-dd HH:mm") : "-") + "] " + id + " " + level +
                                      (string.IsNullOrEmpty(hint) ? "" : "｜" + hint));
                            if (lines.Count >= 8) break;
                            if (level == "错误") worst = 3;
                            else if (worst < 2) worst = 2;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Finding f = new Finding();
                f.Level = 1;
                f.Title = "无法读取系统事件日志";
                f.Detail = ex.Message + "（普通权限下可能读不到部分日志，可用管理员身份再诊断一次）";
                r.Items.Add(f);
                return;
            }

            if (lines.Count == 0)
            {
                Finding f = new Finding();
                f.Level = 0;
                f.Title = "最近 7 天没有该服务的报错事件";
                f.Detail = "系统日志里没有出现这个服务的 Service Control Manager 错误，说明失败点可能在启动之前（依赖/文件/账户）。";
                r.Items.Add(f);
            }
            else
            {
                Finding f = new Finding();
                f.Level = s.Running ? Math.Min(worst, 2) : worst;
                f.Title = "系统日志里的失败记录（最近 7 天 " + lines.Count + " 条）";
                StringBuilder sb = new StringBuilder();
                foreach (string ln in lines) sb.AppendLine(ln);
                if (s.Running)
                    sb.Append("（该服务当前正在运行，以上为历史记录；若是 7001/7023 反复出现，说明失败根源还没排除）");
                else
                    sb.Append("（事件 ID 对照见「故障对照」页；带提示语的已直接写原因）");
                f.Detail = sb.ToString();
                r.Items.Add(f);
            }
        }

        // ==================== 修复 ====================

        public static bool Apply(List<SvcInfo> all, string name, string fixId, Action<string> log)
        {
            SvcInfo s = Find(all, name);
            if (s == null)
            {
                log("找不到服务：" + name);
                return false;
            }
            switch (fixId)
            {
                case "setauto":
                    return Sc(log, "config \"" + name + "\" start= auto", "启动类型改为自动") &&
                           StartService(s, log);
                case "setmanual":
                    return Sc(log, "config \"" + name + "\" start= demand", "启动类型改为手动");
                case "start":
                    return StartService(s, log);
                case "startdeps":
                    return StartDeps(all, s, log);
                case "enabledeps":
                    return EnableDeps(all, s, log);
                case "quote":
                    return FixQuote(s, log);
                case "fixaccount":
                    return Sc(log, "config \"" + name + "\" obj= LocalSystem", "登录身份改为 LocalSystem") &&
                           StartService(s, log);
                case "smbdeps":
                    return FixSmb(all, log);
                default:
                    log("未知的修复项：" + fixId);
                    return false;
            }
        }

        static bool Sc(Action<string> log, string args, string what)
        {
            try
            {
                string scExe = Path.Combine(SystemDir(), "sc.exe");
                ProcessStartInfo psi = new ProcessStartInfo(scExe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit(20000);
                    int code = p.ExitCode;
                    string txt = (o + " " + e).Trim().Replace("\r\n", " ").Replace("\n", " ");
                    if (txt.Length > 240) txt = txt.Substring(0, 240) + "…";
                    log((code == 0 ? "✔ " : "✘ ") + what + "（sc 退出码 " + code + "）" + (txt.Length > 0 ? "  " + txt : ""));
                    if (code != 0 && (txt.IndexOf("拒绝访问", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                      txt.IndexOf("Access is denied", StringComparison.OrdinalIgnoreCase) >= 0))
                        log("→ 权限不足：请用管理员身份运行「运维总管」后再试");
                    return code == 0;
                }
            }
            catch (Exception ex)
            {
                log("✘ " + what + " 失败：" + ex.Message);
                return false;
            }
        }

        public static bool StartService(SvcInfo s, Action<string> log)
        {
            try
            {
                using (ServiceController sc = new ServiceController(s.Name))
                {
                    if (sc.Status == ServiceControllerStatus.Running)
                    {
                        log("· " + s.Name + " 已经在运行");
                        return true;
                    }
                    log("· 正在启动 " + s.Name + " …");
                    sc.Start();
                    try { sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(25)); }
                    catch { }
                    sc.Refresh();
                    bool ok = sc.Status == ServiceControllerStatus.Running;
                    log(ok ? "✔ " + s.Name + " 已启动（" + StateText(sc.Status) + "）"
                           : "✘ " + s.Name + " 没能起来（当前 " + StateText(sc.Status) + "）");
                    if (!ok)
                        log("→ 启动失败时看诊断里的「依赖」「可执行文件」「事件日志」三项，通常能直接定位原因");
                    return ok;
                }
            }
            catch (InvalidOperationException ex)
            {
                log("✘ 启动 " + s.Name + " 失败：" + ex.Message);
                log("→ 若提示 1068，说明依赖没起来；若提示 1053，说明进程启动后没响应");
                return false;
            }
            catch (Exception ex)
            {
                log("✘ 启动 " + s.Name + " 失败：" + ex.Message);
                return false;
            }
        }

        static bool StartDeps(List<SvcInfo> all, SvcInfo s, Action<string> log)
        {
            List<string> chain = new List<string>();
            List<string> missing = new List<string>();
            List<string> disabled = new List<string>();
            List<string> stopped = new List<string>();
            WalkDeps(all, s, chain, missing, disabled, stopped, 0);
            bool ok = true;
            foreach (string dn in chain)
            {
                SvcInfo d = Find(all, dn);
                if (d == null) { log("· 依赖 " + dn + " 不存在，跳过（需重装/修复组件）"); ok = false; continue; }
                if (d.StartRaw == 4) { log("· 依赖 " + dn + " 已被禁用，先执行「启用依赖并启动」"); ok = false; continue; }
                if (!StartService(d, log)) ok = false;
            }
            if (ok) log("✔ 依赖链已全部启动，可再次点「立即启动」");
            return ok;
        }

        static bool EnableDeps(List<SvcInfo> all, SvcInfo s, Action<string> log)
        {
            List<string> chain = new List<string>();
            List<string> missing = new List<string>();
            List<string> disabled = new List<string>();
            List<string> stopped = new List<string>();
            WalkDeps(all, s, chain, missing, disabled, stopped, 0);
            bool ok = true;
            foreach (string dn in disabled)
            {
                SvcInfo d = Find(all, dn);
                if (d == null) continue;
                string mode = d.IsDriver ? "system" : "auto";
                log("· " + dn + " 是" + (d.IsDriver ? "驱动" : "服务") + "，恢复为 " + (mode == "system" ? "系统启动" : "自动") + " 启动类型");
                if (!Sc(log, "config \"" + dn + "\" start= " + mode, "恢复 " + dn + " 启动类型")) ok = false;
            }
            foreach (string dn in chain)
            {
                SvcInfo d = Find(all, dn);
                if (d == null || d.Running) continue;
                if (!StartService(d, log)) ok = false;
            }
            return ok && StartService(s, log);
        }

        static bool FixQuote(SvcInfo s, Action<string> log)
        {
            bool quoted;
            bool spaceNoQuote;
            string exe = ExePath(s.ImagePath, out quoted, out spaceNoQuote);
            if (string.IsNullOrEmpty(exe))
            {
                log("✘ 无法解析出真实路径，请手动到 services.msc 里改「可执行文件的路径」");
                return false;
            }
            string cmd = "config \"" + s.Name + "\" binpath= \"\\\"" + exe + "\\\"\"";
            bool ok = Sc(log, cmd, "补全可执行文件路径的引号");
            if (ok) log("→ 新路径：" + exe);
            return ok && StartService(s, log);
        }

        static bool FixSmb(List<SvcInfo> all, Action<string> log)
        {
            string[] need = new string[] { "Srv2", "Srvnet", "Srv", "mrxsmb", "mrxsmb20", "rdbss", "mup" };
            bool ok = true;
            foreach (string n in need)
            {
                SvcInfo d = Find(all, n);
                if (d == null)
                {
                    log("· " + n + " 不存在（若系统已移除 SMB 组件，需在「Windows 功能」中重新启用）");
                    continue;
                }
                if (d.StartRaw == 4)
                {
                    string mode = d.IsDriver ? "system" : "auto";
                    if (!Sc(log, "config \"" + n + "\" start= " + mode, "恢复 " + n + " 为 " + mode)) ok = false;
                }
            }
            SvcInfo sam = Find(all, "SamSS");
            if (sam != null && sam.StartRaw == 4)
                ok = Sc(log, "config \"SamSS\" start= auto", "恢复安全账户管理器 SamSS") && ok;
            if (sam != null && !sam.Running) StartService(sam, log);

            SvcInfo srv2 = Find(all, "Srv2");
            if (srv2 != null && !srv2.Running) StartService(srv2, log);
            SvcInfo srvnet = Find(all, "Srvnet");
            if (srvnet != null && !srvnet.Running) StartService(srvnet, log);

            SvcInfo server = Find(all, "LanmanServer");
            if (server != null)
            {
                if (server.StartRaw == 4) ok = Sc(log, "config \"LanmanServer\" start= auto", "恢复 Server 为自动") && ok;
                ok = StartService(server, log) && ok;
            }
            if (ok) log("✔ SMB 相关依赖已恢复；若开始菜单/网络里仍看不到共享，重启一次让驱动重新加载");
            return ok;
        }

        // ==================== 常见故障对照 ====================

        internal static readonly string[][] GuideRows = new string[][] {
            new string[] { "1053", "服务没有及时响应启动或控制请求", "服务进程 30 秒内没进入运行状态：初始化卡住、磁盘 IO 慢、依赖的数据库/网络挂载没就绪、死锁", "先看事件日志 7009/7011；加大服务启动超时（注册表 ServicesPipeTimeout）；把依赖服务改成先启动" },
            new string[] { "1067", "进程意外终止", "服务程序启动后立刻退出：缺 DLL、配置文件损坏、端口被占、权限不足", "用「运行库医生」诊断该 exe 的缺失依赖；查应用程序日志里的崩溃模块；必要时重装程序" },
            new string[] { "1068", "依赖服务或组无法启动", "依赖链上有被禁用、缺失或起不来的服务/驱动", "本模块诊断后点「启用依赖并启动」；依赖不存在时用 SFC / DISM 修复或重装组件" },
            new string[] { "1069", "由于登录失败而无法启动服务", "服务用的自定义账户密码已改/已过期，或账户被禁用", "改回 LocalSystem（本模块一键修复），或在 services.msc 里重设账户密码" },
            new string[] { "1075", "依赖服务不存在或已被标记为删除", "注册表残留但 SCM 里没有该项；精简系统/卸载不彻底", "重启一次让系统清理；仍不行就重装提供该服务的程序" },
            new string[] { "1079", "服务账户与同一进程中的其他服务不同", "共享进程（svchost）里的服务身份必须一致", "把该服务的登录身份改成与同组服务一致（一般是 LocalSystem 或 NetworkService）" },
            new string[] { "1058", "服务无法启动（已禁用或没有启用的设备）", "启动类型为「已禁用」，或被组策略/安全软件强制禁用", "本模块「改为自动并启动」；再检查组策略与安全软件的启动项管理" },
            new string[] { "5", "拒绝访问", "当前不是管理员；或服务的 ACL 被改过", "以管理员身份运行本程序；仍失败时用 sc sdshow 检查服务权限" },
            new string[] { "2", "系统找不到指定的文件", "ImagePath 指向的 exe/dll 不存在或路径没加引号", "本模块会直接指出缺哪个文件；路径含空格的用「自动补引号」" },
            new string[] { "3", "系统找不到指定的路径", "程序目录被移动/删除，或盘符变了", "恢复原路径或重装程序；盘符变化时同步修正 ImagePath" },
            new string[] { "7000", "服务启动失败（事件日志）", "文件找不到：被删、被杀软隔离、路径写错", "看事件里给出的具体文件；用 SFC / DISM 或重装" },
            new string[] { "7001", "依赖服务启动失败（事件日志）", "依赖服务没起来", "本模块「启动依赖链」后重试" },
            new string[] { "7009", "等待服务连接超时", "服务 30 秒内没连上 SCM：初始化太慢或卡死", "延长 ServicesPipeTimeout；排查数据库/磁盘/网络挂载" },
            new string[] { "7023", "服务终止并返回错误码", "服务内部错误退出", "按错误码查程序文档；查应用程序日志的崩溃记录" },
            new string[] { "7031 / 7034", "服务意外终止", "程序崩溃（内存、依赖库、配置数据损坏）", "升级/重装程序；用「运行库医生」体检依赖；查 WER 报告" },
            new string[] { "7038", "服务无法用当前配置的密码登录", "账户密码已改/已过期/被锁定", "改回 LocalSystem 或重设密码（错误 1069 的兄弟）" },
            new string[] { "7045", "系统安装了新服务", "有新服务被安装，可能是正常软件更新，也可能是可疑程序", "核对服务对应的可执行文件与签名，不认识的先禁用再查" },
            new string[] { "445 端口", "Server 服务正常但共享访问不了", "防火墙拦截、网卡未勾选「Microsoft 网络的文件和打印机共享」、SMB 驱动异常、SMB1 被移除", "放行 445/TCP；勾选网卡共享组件；本模块「修复 SMB 依赖」；老设备需启用 SMB1" },
            new string[] { "1077 / 1084", "服务从未启动过 / 恢复操作中被禁用", "服务被标记为需恢复，或启动被安全软件中断", "先手动启动一次；检查第三方安全软件的「服务保护」" }
        };

        internal static readonly string[][] ServerSteps = new string[][] {
            new string[] { "① 看依赖", "Server 服务（LanmanServer）依赖 SamSS 与 Srv2 / Srvnet 驱动；任一被禁用或缺失都会返回 1058 / 1068" },
            new string[] { "② 看端口", "Server 正常运行时 445 端口应处于 LISTENING；端口被别的程序占用会导致启动失败" },
            new string[] { "③ 看网卡", "网卡属性里必须勾选「Microsoft 网络的文件和打印机共享」，否则服务在跑但共享不可用" },
            new string[] { "④ 看防火墙", "入站规则放行「文件和打印机共享（SMB-In）」的 445/TCP，或临时关闭防火墙验证" },
            new string[] { "⑤ 看功能", "「启用或关闭 Windows 功能」中 SMB1/SMB Direct 被裁掉时，老设备访问会失败（新设备不受影响）" },
            new string[] { "⑥ 看安全软件", "部分安全软件的「网络防护/端口保护」会拦 445，先临时退出验证" }
        };
    }
}
