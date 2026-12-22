using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Reflection;


namespace UsbPortMonitor
{
    // ================================================================
    //  软件名称与版本（改版本号只需改这里）
    // ================================================================
    internal static class AppInfo
    {
        public const string NameCn = "USB 值守";
        public const string NameEn = "USBSentry";
        public const string Version = "v1.0.0";
        public const string Title = NameCn;   // 融合改造：版本号由外壳统一显示，模块标题不再带版本
    }
    internal sealed class UsbDevice
    {
        public string InstanceId = "";
        public string Name = "";
        public string Description = "";
        public string Manufacturer = "";
        public string ClassName = "";
        public string Vid = "";
        public string Pid = "";
        public string Serial = "";
        public string Status = "";
        public string Service = "";
        public string Location = "";
        public DateTime? AddedAt = null;
    }

    // ================================================================
    //  厂商 / 型号库（解析 usb.ids）
    // ================================================================
    internal sealed class UsbDb
    {
        private readonly Dictionary<string, string> vendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> products = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> BuiltinVendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "046D", "Logitech 罗技" }, { "0951", "Kingston 金士顿" }, { "0781", "SanDisk 闪迪" },
            { "0DD8", "Netac 朗科" }, { "045E", "Microsoft 微软" }, { "8087", "Intel 英特尔" },
            { "0A5C", "Broadcom 博通" }, { "0BDA", "Realtek 瑞昱" }, { "1A86", "WCH 沁恒(CH340)" },
            { "0403", "FTDI" }, { "05E3", "Genesys Logic" }, { "1A40", "Terminus 创惟" },
            { "04E8", "Samsung 三星" }, { "0930", "Toshiba 东芝" }, { "0BC2", "Seagate 希捷" },
            { "1058", "Western Digital 西数" }, { "03F0", "HP 惠普" }, { "413C", "Dell 戴尔" },
            { "17EF", "Lenovo 联想" }, { "054C", "Sony 索尼" }, { "04A9", "Canon 佳能" },
            { "04B8", "Epson 爱普生" }, { "152D", "JMicron" }, { "174C", "ASMedia 祥硕" },
            { "05AC", "Apple 苹果" }, { "18D1", "Google 谷歌" }, { "04CA", "Lite-On" },
            { "0B05", "ASUS 华硕" }, { "1BCF", "Sunplus 凌阳" }, { "258A", "SINO WEALTH 中颖" },
            { "30FA", "Areson" }, { "06CB", "Synaptics" }, { "0461", "Primax" }
        };

        public int VendorCount { get { return vendors.Count; } }

        public static UsbDb Load(params string[] paths)
        {
            UsbDb db = new UsbDb();
            foreach (var kv in BuiltinVendors) db.vendors[kv.Key] = kv.Value;
            foreach (string p in paths)
            {
                try
                {
                    if (!string.IsNullOrEmpty(p) && File.Exists(p)) { db.ParseFile(p); break; }
                }
                catch { }
            }
            return db;
        }

        private void ParseFile(string path)
        {
            string currentVid = null;
            using (StreamReader sr = new StreamReader(path, Encoding.UTF8, true))
            {
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (line.Length < 6) continue;
                    if (line.StartsWith("#")) continue;
                    if (line[0] == '\t')
                    {
                        if (currentVid == null) continue;
                        string code = line.Substring(1, 4);
                        if (!IsHex(code)) continue;
                        string name = line.Length > 6 ? line.Substring(6).Trim() : "";
                        if (name.Length > 0) products[currentVid + ":" + code] = name;
                    }
                    else
                    {
                        string code = line.Substring(0, 4);
                        if (!IsHex(code)) { currentVid = null; continue; }
                        string name = line.Length > 6 ? line.Substring(6).Trim() : "";
                        currentVid = code;
                        if (name.Length > 0) vendors[code] = name;
                    }
                }
            }
        }

        private static bool IsHex(string s)
        {
            foreach (char c in s)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            return true;
        }

        public string Vendor(string vid)
        {
            if (string.IsNullOrEmpty(vid)) return "";
            string v;
            return vendors.TryGetValue(vid, out v) ? v : "";
        }

        public string Product(string vid, string pid)
        {
            if (string.IsNullOrEmpty(vid) || string.IsNullOrEmpty(pid)) return "";
            string v;
            return products.TryGetValue(vid + ":" + pid, out v) ? v : "";
        }
    }

    // ================================================================
    //  配置存储：白名单 / 端口绑定
    // ================================================================
    internal sealed class ConfigStore
    {
        public readonly string DataDir;
        public readonly string WhitelistFile;
        public readonly string BindingsFile;
        public readonly string HistoryFile;

        public readonly List<string> Whitelist = new List<string>();
        public readonly Dictionary<string, string> Bindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public ConfigStore(string exeDir)
        {
            DataDir = Path.Combine(exeDir, "data");
            WhitelistFile = Path.Combine(DataDir, "whitelist.txt");
            BindingsFile = Path.Combine(DataDir, "port-bindings.txt");
            HistoryFile = Path.Combine(DataDir, "history.csv");
            Directory.CreateDirectory(DataDir);
            EnsureTemplates();
            LoadWhitelist();
            LoadBindings();
        }

        private void EnsureTemplates()
        {
            if (!File.Exists(WhitelistFile))
                File.WriteAllText(WhitelistFile,
                    "# USB 设备白名单（每行一条，以 # 开头为注释）\r\n" +
                    "# 型号级：VID:PID            例如 0951:1666\r\n" +
                    "# 单支级：VID:PID:序列号      例如 0951:1666:60A44C123456\r\n" +
                    "# 白名单为空时不产生告警\r\n", new UTF8Encoding(true));
            if (!File.Exists(BindingsFile))
                File.WriteAllText(BindingsFile,
                    "# 端口绑定（每行一条，格式：端口=VID:PID）\r\n" +
                    "# 端口取自程序中的“端口位置”列，例如：\r\n" +
                    "# Port_#0016.Hub_#0002=346D:5678\r\n", new UTF8Encoding(true));
            if (!File.Exists(HistoryFile))
                File.WriteAllText(HistoryFile,
                    "# 时间,动作,设备名称,制造商,VID,PID,序列号,类别,端口,主机\\用户,备注\r\n", new UTF8Encoding(true));
        }

        public static string Key(string vid, string pid) { return (vid + ":" + pid).ToUpperInvariant(); }
        public static string Key(string vid, string pid, string sn)
        {
            string k = Key(vid, pid);
            if (!string.IsNullOrEmpty(sn)) k += ":" + sn.ToUpperInvariant();
            return k;
        }

        private void LoadWhitelist()
        {
            Whitelist.Clear();
            try
            {
                if (!File.Exists(WhitelistFile)) return;
                foreach (string raw in File.ReadAllLines(WhitelistFile, Encoding.UTF8))
                {
                    string s = raw.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    Whitelist.Add(s.ToUpperInvariant());
                }
            }
            catch { }
        }

        private void LoadBindings()
        {
            Bindings.Clear();
            try
            {
                if (!File.Exists(BindingsFile)) return;
                foreach (string raw in File.ReadAllLines(BindingsFile, Encoding.UTF8))
                {
                    string s = raw.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    int i = s.IndexOf('=');
                    if (i <= 0 || i >= s.Length - 1) continue;
                    Bindings[s.Substring(0, i).Trim()] = s.Substring(i + 1).Trim().ToUpperInvariant();
                }
            }
            catch { }
        }

        public void SaveWhitelist()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# USB 设备白名单（每行一条，以 # 开头为注释）");
            sb.AppendLine("# 型号级：VID:PID            例如 0951:1666");
            sb.AppendLine("# 单支级：VID:PID:序列号      例如 0951:1666:60A44C123456");
            foreach (string s in Whitelist) sb.AppendLine(s);
            File.WriteAllText(WhitelistFile, sb.ToString(), new UTF8Encoding(true));
        }

        public void SaveBindings()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 端口绑定（每行一条，格式：端口=VID:PID）");
            foreach (var kv in Bindings) sb.AppendLine(kv.Key + "=" + kv.Value);
            File.WriteAllText(BindingsFile, sb.ToString(), new UTF8Encoding(true));
        }

        public bool IsWhitelisted(UsbDevice d)
        {
            if (Whitelist.Count == 0) return true;
            string byModel = Key(d.Vid, d.Pid);
            string bySerial = Key(d.Vid, d.Pid, d.Serial);
            foreach (string e in Whitelist)
            {
                if (string.Equals(e, byModel, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrEmpty(d.Serial) && string.Equals(e, bySerial, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public bool HasWhitelist { get { return Whitelist.Count > 0; } }

        public bool BindingViolation(UsbDevice d, out string expected)
        {
            expected = null;
            if (string.IsNullOrEmpty(d.Location)) return false;
            string exp;
            if (!Bindings.TryGetValue(d.Location, out exp)) return false;
            expected = exp;
            return !string.Equals(exp, Key(d.Vid, d.Pid), StringComparison.OrdinalIgnoreCase);
        }
    }

    // ================================================================
    //  历史台账
    // ================================================================
    internal sealed class HistoryStore
    {
        private readonly string file;
        private readonly Dictionary<string, Stat> stats = new Dictionary<string, Stat>(StringComparer.OrdinalIgnoreCase);

        internal sealed class Stat
        {
            public int Count;
            public DateTime First;
            public DateTime Last;
            public string Name = "";
            public readonly HashSet<string> Ports = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public HistoryStore(string path)
        {
            file = path;
            try
            {
                if (File.Exists(file))
                {
                    foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                    {
                        string[] f = SplitCsv(line);
                        if (f.Length < 9) continue;
                        if (f[1] != "接入" && f[1] != "未授权") continue;
                        DateTime t;
                        if (!DateTime.TryParse(f[0], out t)) continue;
                        string key = (f[4] + ":" + f[5]).ToUpperInvariant();
                        Stat st;
                        if (!stats.TryGetValue(key, out st))
                        {
                            st = new Stat();
                            st.First = t;
                            st.Name = f[2];
                            stats[key] = st;
                        }
                        st.Count++;
                        st.Last = t;
                        if (st.First > t) st.First = t;
                        // 台账列序：0 时间 / 1 动作 / 2 名称 / 3 制造商 / 4 VID / 5 PID / 6 序列号 / 7 类别 / 8 端口 / 9 主机\用户 / 10 备注
                        if (f.Length > 8 && f[8].Length > 0) st.Ports.Add(f[8]);
                    }
                }
            }
            catch { }
        }

        public Stat Get(UsbDevice d)
        {
            Stat st;
            return stats.TryGetValue((d.Vid + ":" + d.Pid).ToUpperInvariant(), out st) ? st : null;
        }

        public IEnumerable<KeyValuePair<string, Stat>> All { get { return stats; } }

        public void Append(UsbDevice d, string action, string extra)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(Csv(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))).Append(',');
                sb.Append(Csv(action)).Append(',');
                sb.Append(Csv(d.Name)).Append(',');
                sb.Append(Csv(d.Manufacturer)).Append(',');
                sb.Append(Csv(d.Vid)).Append(',');
                sb.Append(Csv(d.Pid)).Append(',');
                sb.Append(Csv(d.Serial)).Append(',');
                sb.Append(Csv(d.ClassName)).Append(',');
                sb.Append(Csv(d.Location)).Append(',');
                sb.Append(Csv(Environment.MachineName + "\\" + Environment.UserName)).Append(',');
                sb.Append(Csv(extra));
                File.AppendAllText(file, sb.ToString() + "\r\n", new UTF8Encoding(true));
            }
            catch { }

            if (action == "接入" || action == "未授权")
            {
                string key = (d.Vid + ":" + d.Pid).ToUpperInvariant();
                Stat st;
                if (!stats.TryGetValue(key, out st))
                {
                    st = new Stat();
                    st.First = DateTime.Now;
                    st.Name = d.Name;
                    stats[key] = st;
                }
                st.Count++;
                st.Last = DateTime.Now;
                if (!string.IsNullOrEmpty(d.Location)) st.Ports.Add(d.Location);
            }
        }

        public static string Csv(string s)
        {
            if (s == null) return "";
            if (s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        public static string[] SplitCsv(string line)
        {
            List<string> res = new List<string>();
            StringBuilder cur = new StringBuilder();
            bool inQuote = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuote)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                        else inQuote = false;
                    }
                    else cur.Append(c);
                }
                else
                {
                    if (c == '"') inQuote = true;
                    else if (c == ',') { res.Add(cur.ToString()); cur.Length = 0; }
                    else cur.Append(c);
                }
            }
            res.Add(cur.ToString());
            return res.ToArray();
        }
    }

    internal static class Program
    {
        // 单实例互斥体：必须保存在静态字段，否则可能被 GC 回收导致互斥失效
        private static Mutex singleInstanceMutex;

        [STAThread]
        internal static void Main(string[] args)   // 融合改造：供 Fusion.Program 在 --eject / --certdiag 时调用
        {
            bool diag = false;
            bool selfcheck = false;
            string ejectId = null;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] == null ? "" : args[i].Trim();
                    if (a.Equals("--certdiag", StringComparison.OrdinalIgnoreCase)) diag = true;
                    else if (a.Equals("--selfcheck", StringComparison.OrdinalIgnoreCase)) selfcheck = true;
                    else if (a.Equals("--eject", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        ejectId = args[i + 1];
                        i++;
                    }
                }
            }

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // 未处理异常兜底：不弹 .NET 崩溃框，改为中文提示，程序不直接消失
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    ShowRuntimeError(e == null ? null : e.Exception);
                };

                // 管理员子进程：执行安全移除并显示结果。
                // 它是提权重启的独立进程，必须放在单实例判断之前直接执行，否则会被互斥体挡掉。
                if (!string.IsNullOrEmpty(ejectId))
                {
                    string ejectMsg;
                    bool ejectOk = UsbEject.EjectByInstanceId(ejectId, out ejectMsg);
                    if (ejectOk) UiDialog.Success(null, "移除设备", "设备已安全移除", ejectMsg);
                    else UiDialog.Warn(null, "移除设备失败", "移除失败", ejectMsg);
                    Environment.ExitCode = ejectOk ? 0 : 1;
                    return;
                }

                // 单实例检查只对正常 GUI 启动和 --selfcheck 生效；
                // --certdiag 是专项诊断入口，直接执行，同样不受互斥限制。
                if (!diag && !EnsureSingleInstance()) return;

                // 运行环境自检（--selfcheck）：生成报告并弹窗提示，用于在 Windows 8 / 8.1 / 10 / 11 上快速确认运行环境
                if (selfcheck)
                {
                    try { SelfCheck.Run(); } catch { }
                    return;
                }

                MainForm form = new MainForm();
                if (diag)
                {
                    form.Shown += delegate
                    {
                        CertDiagForm f = new CertDiagForm();
                        f.Show(form);
                    };
                }
                Application.Run(form);
            }
            catch (Exception ex)
            {
                try
                {
                    Fusion.Dlg.Show("程序启动失败：" + (ex == null ? "" : ex.Message), AppInfo.Title,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                catch { }
                Environment.ExitCode = 1;
            }
        }

        // 单实例判断：已经有一个 USB 值守在运行时提示并返回 false
        private static bool EnsureSingleInstance()
        {
            try
            {
                bool created;
                singleInstanceMutex = new Mutex(true, @"Global\UsbSentinel_SingleInstance", out created);
                if (!created)
                {
                    Fusion.Dlg.Show("USB 值守已在运行，请勿重复启动。", AppInfo.Title,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }
                return true;
            }
            catch
            {
                // 拿不到互斥体（权限等原因）时不阻止启动
                return true;
            }
        }

        // UI 线程未处理异常的提示
        private static void ShowRuntimeError(Exception ex)
        {
            try
            {
                string msg = ex == null ? "" : ex.Message;
                Fusion.Dlg.Show("程序运行出现异常：" + msg + "\r\n如果反复出现，请重启程序。", AppInfo.Title,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch { }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly object devicesLock = new object();
        private Dictionary<string, UsbDevice> devices =
            new Dictionary<string, UsbDevice>(StringComparer.OrdinalIgnoreCase);
        private List<UsbDevice> currentList = new List<UsbDevice>();

        private readonly AutoResetEvent wake = new AutoResetEvent(false);
        private volatile bool running = true;
        private volatile bool paused = false;
        // 初始为 true：保证“第一次扫描”一定是建立基线（不产生接入/告警）。
        // 否则在启动较慢时，后台线程可能在 OnShown 之前就完成首次扫描，把现有设备全部误报为“新接入”。
        private volatile bool baselineReset = true;
        private Thread worker;
        private ManagementEventWatcher watcher;

        private readonly object eventLock = new object();
        private readonly Dictionary<string, DateTime> recentlyLogged =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private const int ScanIntervalMs = 1000;
        private const int HighlightSeconds = 15;
        private const int UnstableWindowSec = 60;   // 连接不稳统计窗口
        private const int UnstableThreshold = 3;    // 窗口内接入次数达到该值 → 连接不稳

        // 链路信息缓存（速率 / 标称取电），按设备实例 ID
        private readonly ConcurrentDictionary<string, UsbLinkInfo> linkCache =
            new ConcurrentDictionary<string, UsbLinkInfo>(StringComparer.OrdinalIgnoreCase);
        // 频繁插拔检测：记录每个设备每次接入的时间
        private readonly object addLock = new object();
        private readonly Dictionary<string, List<DateTime>> addTimes =
            new Dictionary<string, List<DateTime>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> lastAddRecorded =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> unstableNotified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool lastHadUnstable = false;

        private string exeDir;
        private ConfigStore cfg;
        private HistoryStore history;
        private UsbDb db;

        private DataGridView grid;
        private RichTextBox rtb;
        private RichTextBox detail;
        private Label banner;
        private Button btnToggle, btnRefresh, btnClearLog, btnExportLog, btnLogDir, btnDataDir, btnCertDiag;
        private Button btnWlAdd, btnWlRemove, btnBind, btnUnbind, btnEject, btnLedger, btnWlMgr;
        private SplitContainer split;
        private ToolStripStatusLabel lblState, lblCount, lblLogPath;
        private System.Windows.Forms.Timer uiTimer, bannerTimer;
        private Font gridBoldFont;
        private bool lastHadRecent = false;
        private UsbDevice selected = null;
        private int sortCol = -1;        // 排序列号，-1 表示保持枚举顺序
        private bool sortAsc = true;

        private static readonly Color CGreen = Color.FromArgb(22, 163, 74);
        private static readonly Color CRed = Color.FromArgb(220, 38, 38);
        private static readonly Color CAmber = Color.FromArgb(180, 83, 9);
        private static readonly Color CGray = Color.FromArgb(107, 114, 128);
        private static readonly Color CDim = Color.FromArgb(156, 163, 175);

        public MainForm()
        {
            exeDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            cfg = new ConfigStore(exeDir);
            history = new HistoryStore(cfg.HistoryFile);
            db = UsbDb.Load(Path.Combine(exeDir, "usb.ids"), Path.Combine(cfg.DataDir, "usb.ids"));

            BuildUi();
            BindEvents();
            StartWorker();
        }

        // ============================================================
        //  界面
        // ============================================================
        private void BuildUi()
        {
            Text = AppInfo.Title;
            ClientSize = new Size(1260, 800);
            MinimumSize = new Size(1080, 680);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Fusion.Pal.Bg;
            Font = UiFont.Get(9.5f);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Icon appIcon = null;
            try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); Icon = appIcon; } catch { }

            Font fontTitle = UiFont.Get(15f, FontStyle.Bold);
            Font fontHead = UiFont.Get(9f, FontStyle.Bold);   // 表头统一 9F 粗体

            // ── 页头：小号琥珀图标块（28px）+ 15F 粗体标题 + 9F 灰副标题（与共享管家同一规格）──
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 66;
            top.BackColor = Fusion.Pal.Bg;

            Panel icLogo = MakeHeadIcon(28);
            icLogo.Location = new Point(18, 18);
            top.Controls.Add(icLogo);

            Label lblTitle = new Label();
            lblTitle.Text = AppInfo.NameCn;
            lblTitle.Font = fontTitle;
            lblTitle.ForeColor = Fusion.Pal.Text;
            lblTitle.BackColor = Fusion.Pal.Bg;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(56, 9);

            Label lblSub = new Label();
            lblSub.Text = AppInfo.NameEn + "   ·   USB 端口设备监听与守护 · 设备识别 · 白名单与端口管理 · 台账留痕";
            lblSub.ForeColor = Fusion.Pal.Sub;
            lblSub.Font = UiFont.Get(9f);
            lblSub.BackColor = Fusion.Pal.Bg;
            lblSub.AutoSize = false;
            lblSub.AutoEllipsis = true;
            lblSub.SetBounds(58, 37, 700, 20);

            top.Controls.Add(lblTitle);
            top.Controls.Add(lblSub);
            top.Resize += delegate { lblSub.Width = Math.Max(220, top.Width - 78); };

            // ── 上下分栏：上半（工具条 / 设备表格 / 设备详情），下半（实时事件日志）──
            split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            split.SplitterWidth = 8;
            split.BackColor = Fusion.Pal.Bg;
            split.Panel1MinSize = 300;
            split.Panel2MinSize = 130;
            split.Panel1.Padding = new Padding(18, 12, 18, 6);
            split.Panel2.Padding = new Padding(18, 0, 18, 12);

            // ① 工具条卡片：整行按钮收进一张白卡片
            Panel toolCard = new Panel();
            toolCard.Dock = DockStyle.Top;
            toolCard.Height = 50;
            MakeCard(toolCard);

            FlowLayoutPanel bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Fill;
            bar.WrapContents = false;
            bar.BackColor = Fusion.Pal.Card;
            bar.Padding = new Padding(10, 9, 6, 9);

            btnToggle = MakeButton("暂停监听", 100, true);
            btnRefresh = MakeButton("刷新设备", 84, false);
            btnClearLog = MakeButton("清空日志", 84, false);
            btnExportLog = MakeButton("导出日志", 84, false);
            btnLogDir = MakeButton("日志目录", 84, false);
            btnDataDir = MakeButton("数据目录", 84, false);
            btnCertDiag = MakeButton("证书诊断", 92, false);
            bar.Controls.AddRange(new Control[] { btnToggle, btnRefresh, btnClearLog, btnExportLog, btnLogDir, btnDataDir, btnCertDiag });
            toolCard.Controls.Add(bar);

            // ② 设备表格卡片：表格 Dock=Fill 贴满卡片（只留 1px 内边距给描边）
            Panel tableWrap = new Panel();
            tableWrap.Dock = DockStyle.Fill;
            tableWrap.BackColor = Fusion.Pal.Bg;
            tableWrap.Padding = new Padding(0, 12, 0, 12);

            Panel tableCard = new Panel();
            tableCard.Dock = DockStyle.Fill;
            tableCard.BackColor = Fusion.Pal.Card;
            tableCard.Padding = new Padding(1, 1, 1, 1);
            MakeCard(tableCard);

            banner = new Label();
            banner.Dock = DockStyle.Top;
            banner.Height = 30;
            banner.Visible = false;
            banner.AutoEllipsis = true;
            banner.BackColor = Color.FromArgb(254, 226, 226);
            banner.ForeColor = Color.FromArgb(185, 28, 28);
            banner.TextAlign = ContentAlignment.MiddleLeft;
            banner.Padding = new Padding(12, 0, 0, 0);
            banner.Font = UiFont.Get(9.5f, FontStyle.Bold);

            grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.ReadOnly = true;
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            grid.AllowUserToResizeColumns = true;   // 列宽可拖动（表头分隔线可直接调）
            grid.BackgroundColor = Fusion.Pal.Card;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;   // 只留行分隔线
            grid.GridColor = Fusion.Pal.LineSoft;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeight = 38;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.RowTemplate.Height = 30;
            grid.Font = UiFont.Get(9f);
            grid.ShowCellToolTips = true;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Fusion.Pal.CardAlt;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Fusion.Pal.Sub;
            grid.ColumnHeadersDefaultCellStyle.Font = fontHead;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(5, 0, 5, 0);
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Fusion.Pal.CardAlt;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Fusion.Pal.Sub;
            grid.DefaultCellStyle.BackColor = Fusion.Pal.Card;
            grid.DefaultCellStyle.ForeColor = Fusion.Pal.Text;
            grid.DefaultCellStyle.SelectionBackColor = Fusion.Pal.Sel;
            grid.DefaultCellStyle.SelectionForeColor = Fusion.Pal.Text;
            grid.DefaultCellStyle.Padding = new Padding(5, 0, 5, 0);
            try
            {
                var dp = typeof(DataGridView).GetProperty("DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (dp != null) dp.SetValue(grid, true, null);
            }
            catch { }

            AddCol("设备名称", 22);
            AddCol("设备性质", 11);
            AddCol("型号 / 描述", 17);
            AddCol("制造商", 10);
            AddCol("类别", 6);
            AddCol("VID", 4.5f);
            AddCol("PID", 4.5f);
            AddCol("端口位置", 13);
            AddCol("速率 / 取电", 11);
            AddCol("状态", 4.5f);
            AddCol("标记", 9);
            AddCol("接入时间", 6);

            gridBoldFont = UiFont.Get(9f, FontStyle.Bold);

            // 表格卡片底部：设备操作行
            FlowLayoutPanel ops = new FlowLayoutPanel();
            ops.Dock = DockStyle.Bottom;
            ops.Height = 46;
            ops.WrapContents = false;
            ops.BackColor = Fusion.Pal.Card;
            ops.Padding = new Padding(9, 8, 0, 8);

            btnWlAdd = MakeSmall("加入白名单", 90);
            btnWlRemove = MakeSmall("移出白名单", 90);
            btnBind = MakeSmall("绑定到该端口", 100);
            btnUnbind = MakeSmall("解除端口绑定", 100);
            btnEject = MakeSmall("移除设备", 80);
            btnEject.ForeColor = Fusion.Pal.Danger;                       // 危险按钮统一 #D34B4B
            btnEject.FlatAppearance.BorderColor = Fusion.Pal.DangerLine;
            btnLedger = MakeSmall("导出台账 CSV", 100);
            btnWlMgr = MakeSmall("白名单管理", 100);
            ops.Controls.AddRange(new Control[] { btnWlAdd, btnWlRemove, btnBind, btnUnbind, btnEject, btnWlMgr, btnLedger });

            // ③ 设备详情卡片
            Panel detailCard = new Panel();
            detailCard.Dock = DockStyle.Bottom;
            detailCard.Height = 132;
            detailCard.BackColor = Fusion.Pal.Card;
            detailCard.Padding = new Padding(1, 1, 1, 1);
            MakeCard(detailCard);

            Label capDetail = new Label();
            capDetail.Text = "设备详情";
            capDetail.Dock = DockStyle.Top;
            capDetail.Height = 24;
            capDetail.ForeColor = Fusion.Pal.Sub;
            capDetail.BackColor = Fusion.Pal.Card;
            capDetail.Font = UiFont.Get(8.5f, FontStyle.Bold);
            capDetail.TextAlign = ContentAlignment.MiddleLeft;
            capDetail.Padding = new Padding(12, 0, 0, 0);

            Panel detailBody = new Panel();
            detailBody.Dock = DockStyle.Fill;
            detailBody.BackColor = Fusion.Pal.Card;
            detailBody.Padding = new Padding(12, 0, 8, 8);

            detail = new RichTextBox();
            detail.Dock = DockStyle.Fill;
            detail.ReadOnly = true;
            detail.BorderStyle = BorderStyle.None;
            detail.BackColor = Fusion.Pal.Card;
            detail.ForeColor = Fusion.Pal.Text;
            detail.Font = UiFont.Get(9f);
            detail.Text = "在上方列表中选择一行，这里会显示设备的完整信息（含设备性质、速率/取电、白名单、端口绑定与连接稳定性）。";
            detailBody.Controls.Add(detail);
            detailCard.Controls.Add(detailBody);
            detailCard.Controls.Add(capDetail);

            // ④ 实时事件日志卡片
            Panel logCard = new Panel();
            logCard.Dock = DockStyle.Fill;
            logCard.BackColor = Fusion.Pal.Card;
            logCard.Padding = new Padding(1, 1, 1, 1);
            MakeCard(logCard);

            Label capLog = new Label();
            capLog.Text = "实时事件日志（接入 / 移除 / 告警）";
            capLog.Dock = DockStyle.Top;
            capLog.Height = 24;
            capLog.ForeColor = Fusion.Pal.Sub;
            capLog.BackColor = Fusion.Pal.Card;
            capLog.Font = UiFont.Get(8.5f, FontStyle.Bold);
            capLog.TextAlign = ContentAlignment.MiddleLeft;
            capLog.Padding = new Padding(12, 0, 0, 0);

            Panel logBody = new Panel();
            logBody.Dock = DockStyle.Fill;
            logBody.BackColor = Fusion.Pal.Card;
            logBody.Padding = new Padding(12, 0, 8, 8);

            rtb = new RichTextBox();
            rtb.Dock = DockStyle.Fill;
            rtb.ReadOnly = true;
            rtb.BackColor = Fusion.Pal.Card;
            rtb.BorderStyle = BorderStyle.None;
            rtb.Font = UiFont.Get(9.5f);
            rtb.ForeColor = Color.FromArgb(31, 41, 55);
            rtb.HideSelection = false;
            rtb.DetectUrls = false;
            rtb.WordWrap = true;
            logBody.Controls.Add(rtb);
            logCard.Controls.Add(logBody);
            logCard.Controls.Add(capLog);

            // Dock 顺序：先加 Fill，再依次加 Bottom / Top（后加的先占边）
            tableCard.Controls.Add(grid);
            tableCard.Controls.Add(banner);
            tableCard.Controls.Add(ops);
            tableWrap.Controls.Add(tableCard);

            split.Panel1.Controls.Add(tableWrap);
            split.Panel1.Controls.Add(detailCard);
            split.Panel1.Controls.Add(toolCard);
            split.Panel2.Controls.Add(logCard);

            StatusStrip status = new StatusStrip();
            status.BackColor = Fusion.Pal.Card;
            status.SizingGrip = false;
            status.Padding = new Padding(8, 0, 8, 0);
            status.Font = UiFont.Get(9f);

            lblState = new ToolStripStatusLabel();
            lblState.Text = "● 待启动";
            lblState.ForeColor = CDim;
            lblState.AutoSize = true;

            lblCount = new ToolStripStatusLabel();
            lblCount.Text = "已连接 USB 设备: 0";
            lblCount.Spring = true;
            lblCount.TextAlign = ContentAlignment.MiddleCenter;
            lblCount.ForeColor = Color.FromArgb(75, 85, 99);

            lblLogPath = new ToolStripStatusLabel();
            lblLogPath.Text = "";
            lblLogPath.ForeColor = CGray;
            lblLogPath.AutoSize = true;

            status.Items.AddRange(new ToolStripItem[] { lblState, lblCount, lblLogPath });

            Controls.Add(split);
            Controls.Add(top);
            Controls.Add(status);

            try { split.SplitterDistance = 540; } catch { }
        }

        // 统一卡片：白色底 + 1px 浅灰描边（与其它模块的卡片同一规格）
        private static void MakeCard(Panel p)
        {
            p.BackColor = Fusion.Pal.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (SolidBrush b = new SolidBrush(p.BackColor))
                    e.Graphics.FillRectangle(b, 0, 0, p.Width, p.Height);
                using (Pen pen = new Pen(Fusion.Pal.Line, 1f))
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
        }

        // 页头图标块：琥珀色小方块（默认 28px）+ USB 图形，替代原来的应用图标
        private static Panel MakeHeadIcon(int size)
        {
            Panel p = new Panel();
            p.Size = new Size(size, size);
            p.BackColor = Fusion.Pal.Bg;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
                int d = 16;
                using (System.Drawing.Drawing2D.GraphicsPath gp = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    gp.AddArc(r.X, r.Y, d, d, 180, 90);
                    gp.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                    gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                    gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                    gp.CloseFigure();
                    using (SolidBrush b = new SolidBrush(Fusion.Pal.Sel)) g.FillPath(b, gp);
                    using (Pen pen = new Pen(Fusion.Pal.InfoLine, 1f)) g.DrawPath(pen, gp);
                }
                float cx = p.Width / 2f;
                float top = 7f;
                float bottom = p.Height - 7f;
                using (Pen pen = new Pen(Fusion.Pal.Primary, 1.6f))
                {
                    pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                    pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                    g.DrawLine(pen, cx, top + 4f, cx, bottom - 2f);        // 主干
                    g.DrawLine(pen, cx, top + 10f, cx - 4.5f, top + 6f);   // 左分支
                    g.DrawLine(pen, cx, top + 13f, cx + 4.5f, top + 9f);   // 右分支
                }
                using (SolidBrush b = new SolidBrush(Fusion.Pal.Primary))
                {
                    g.FillEllipse(b, cx - 2.5f, top - 1f, 5f, 5f);         // 顶部圆点
                    g.FillRectangle(b, cx - 7f, top + 3.5f, 4.5f, 4.5f);   // 左端方块
                    g.FillPolygon(b, new PointF[] {                        // 底部箭头
                        new PointF(cx - 3.5f, bottom - 4f), new PointF(cx + 3.5f, bottom - 4f),
                        new PointF(cx, bottom + 1.5f) });
                }
            };
            return p;
        }

        private Button MakeSmall(string text, int width)
        {
            Button b = MakeButton(text, width, false);
            b.Height = 30;
            b.Font = UiFont.Get(9f);
            b.Margin = new Padding(0, 0, 10, 0);
            return b;
        }

        private static Button MakeButton(string text, int width, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(width, 32);
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            b.Margin = new Padding(0, 0, 10, 0);
            b.Font = UiFont.Get(9f);
            if (primary)
            {
                // 主按钮：琥珀底白字
                b.BackColor = Fusion.Pal.Primary;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = Fusion.Pal.PrimaryDeep;
            }
            else
            {
                // 次按钮：白底 + 1px 浅边
                b.BackColor = Fusion.Pal.Card;
                b.ForeColor = Fusion.Pal.Text;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = Fusion.Pal.Line;
                b.FlatAppearance.MouseOverBackColor = Fusion.Pal.Hover;
            }
            return b;
        }

        private void AddCol(string header, float weight)
        {
            DataGridViewTextBoxColumn col = new DataGridViewTextBoxColumn();
            col.HeaderText = header;
            col.FillWeight = weight;
            col.MinimumWidth = 40;
            col.SortMode = DataGridViewColumnSortMode.Programmatic;   // 自己排：数字列按数值、其余按自然序
            col.Resizable = DataGridViewTriState.True;
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            grid.Columns.Add(col);
        }

        private void ApplyColumnWidths()
        {
            if (grid == null || grid.Columns.Count == 0) return;
            int total = grid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2;
            if (total <= 200) return;
            // 先保证每列的最小可读宽度（按内容实测），富余宽度再按比例分；
            // 窗口太窄时总宽会超出，DataGridView 自动出横向滚动条，绝不把内容硬截断
            double[] ratios = { 0.155, 0.06, 0.14, 0.085, 0.082, 0.04, 0.04, 0.115, 0.085, 0.038, 0.05, 0.11 };
            int[] min = { 116, 72, 118, 84, 80, 46, 46, 108, 88, 42, 50, 102 };
            int need = 0;
            for (int i = 0; i < min.Length; i++) need += min[i];
            int extra = total - need;
            if (extra < 0) extra = 0;
            for (int i = 0; i < grid.Columns.Count && i < min.Length; i++)
            {
                grid.Columns[i].MinimumWidth = Math.Min(min[i], 42);
                int w = min[i] + (int)(extra * ratios[i]);
                grid.Columns[i].Width = w;
            }
        }

        // ============================================================
        //  事件绑定
        // ============================================================
        private void BindEvents()
        {
            btnToggle.Click += delegate { SetMonitoring(paused); };
            btnRefresh.Click += delegate { ResyncBaseline(true); };
            btnClearLog.Click += delegate
            {
                rtb.Clear();
                AppendLog("日志显示已清空（历史记录仍保存在日志文件中）", CGray);
            };
            btnExportLog.Click += delegate { ExportLog(); };
            btnLogDir.Click += delegate { OpenFolder(Path.Combine(exeDir, "logs")); };
            btnDataDir.Click += delegate { OpenFolder(cfg.DataDir); };
            btnCertDiag.Click += delegate
            {
                CertDiagForm f = new CertDiagForm();
                f.Show(this);
                AppendLog("已打开证书占用诊断窗口", CGray);
            };

            btnWlAdd.Click += delegate { AddWhitelist(); };
            btnWlRemove.Click += delegate { RemoveWhitelist(); };
            btnWlMgr.Click += delegate { ManageWhitelist(); };
            btnBind.Click += delegate { BindPort(); };
            btnUnbind.Click += delegate { UnbindPort(); };
            btnEject.Click += delegate { EjectSelected(); };
            btnLedger.Click += delegate { ExportLedger(); };

            grid.SelectionChanged += delegate { UpdateDetailFromSelection(); };

            // 点击列头排序：同一列再点一次切换升/降序，排完刷新详情，保证选中行与下方信息一致
            grid.ColumnHeaderMouseClick += delegate(object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.ColumnIndex < 0 || e.ColumnIndex >= grid.Columns.Count) return;
                if (sortCol == e.ColumnIndex) sortAsc = !sortAsc;
                else { sortCol = e.ColumnIndex; sortAsc = true; }
                UpdateSortGlyphs();
                SortDevices();
            };

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 1000;
            uiTimer.Tick += delegate { RefreshHighlight(); };
            uiTimer.Start();

            bannerTimer = new System.Windows.Forms.Timer();
            bannerTimer.Interval = 8000;
            bannerTimer.Tick += delegate { banner.Visible = false; bannerTimer.Stop(); };

            this.Resize += delegate { ApplyColumnWidths(); };
        }

        private void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex) { AppendLog("打开目录失败: " + ex.Message, CRed); }
        }

        // ============================================================
        //  枚举与构建
        // ============================================================
        private const uint DIGCF_PRESENT = 0x02;
        private const uint DIGCF_ALLCLASSES = 0x04;
        private const uint SPDRP_DEVICEDESC = 0x00;
        private const uint SPDRP_SERVICE = 0x04;
        private const uint SPDRP_CLASS = 0x07;
        private const uint SPDRP_MFG = 0x0B;
        private const uint SPDRP_FRIENDLYNAME = 0x0C;
        private const uint SPDRP_LOCATION_INFORMATION = 0x0D;

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
            uint property, out uint propertyRegDataType, byte[] propertyBuffer, uint propertyBufferSize, out uint requiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID(uint dnDevInst, StringBuilder buffer, int bufferLen, int flags);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_DevNode_Status(out uint status, out uint problemNumber, uint dnDevInst, int flags);

        private static string GetDevProp(IntPtr set, ref SP_DEVINFO_DATA data, uint prop)
        {
            try
            {
                uint type = 0, size = 0;
                SetupDiGetDeviceRegistryProperty(set, ref data, prop, out type, null, 0, out size);
                if (size == 0) return "";
                byte[] buf = new byte[size];
                if (!SetupDiGetDeviceRegistryProperty(set, ref data, prop, out type, buf, size, out size)) return "";
                if (type == 1)
                    return Encoding.Unicode.GetString(buf).TrimEnd('\0', ' ').Trim();
                if (type == 7)
                {
                    string s = Encoding.Unicode.GetString(buf);
                    int z = s.IndexOf('\0');
                    if (z >= 0) s = s.Substring(0, z);
                    return s.Trim();
                }
                return "";
            }
            catch { return ""; }
        }

        internal static Dictionary<string, UsbDevice> ScanDevices()
        {
            Dictionary<string, UsbDevice> map = new Dictionary<string, UsbDevice>(StringComparer.OrdinalIgnoreCase);
            IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, "USB", IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return map;
            try
            {
                int cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                SP_DEVINFO_DATA data = new SP_DEVINFO_DATA();
                data.cbSize = (uint)cbSize;
                uint index = 0;
                while (SetupDiEnumDeviceInfo(set, index, ref data))
                {
                    index++;
                    data.cbSize = (uint)cbSize;
                    try
                    {
                        StringBuilder sb = new StringBuilder(1024);
                        if (CM_Get_Device_ID(data.DevInst, sb, 1024, 0) != 0) continue;
                        string id = sb.ToString();
                        if (id.Length == 0) continue;
                        if (id.IndexOf("USB\\", StringComparison.OrdinalIgnoreCase) != 0) continue;

                        UsbDevice dev = new UsbDevice();
                        dev.InstanceId = id;
                        dev.ClassName = GetDevProp(set, ref data, SPDRP_CLASS);
                        dev.Service = GetDevProp(set, ref data, SPDRP_SERVICE);

                        string friendly = GetDevProp(set, ref data, SPDRP_FRIENDLYNAME);
                        string desc = GetDevProp(set, ref data, SPDRP_DEVICEDESC);
                        string mfg = CleanManufacturer(GetDevProp(set, ref data, SPDRP_MFG));
                        string busName = ReadBusReportedName(id);

                        dev.Name = FirstNonEmpty(busName, friendly, desc, "(未识别设备)");
                        dev.Description = SameText(desc, dev.Name) ? "" : desc;
                        dev.Manufacturer = SameText(mfg, dev.Name) ? "" : mfg;

                        string vid, pid;
                        ExtractVidPid(id, out vid, out pid);
                        dev.Vid = vid;
                        dev.Pid = pid;
                        dev.Serial = ExtractSerial(id);

                        string location = GetDevProp(set, ref data, SPDRP_LOCATION_INFORMATION);
                        if (location.IndexOf("Port_#", StringComparison.OrdinalIgnoreCase) >= 0)
                            dev.Location = location;
                        else
                            dev.Location = ReadPortLocation(id);

                        uint status = 0, problem = 0;
                        if (CM_Get_DevNode_Status(out status, out problem, data.DevInst, 0) == 0)
                            dev.Status = problem == 0 ? "OK" : ("异常(" + problem + ")");
                        else
                            dev.Status = "";

                        map[id] = dev;
                    }
                    catch { }
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
            return map;
        }

        private static UsbDevice BuildDevice(ManagementBaseObject item)
        {
            if (item == null) return null;
            string id = SafeString(item["PNPDeviceID"]);
            if (id.Length == 0) return null;
            if (id.IndexOf("USB\\", StringComparison.OrdinalIgnoreCase) != 0) return null;

            UsbDevice dev = new UsbDevice();
            dev.InstanceId = id;
            dev.ClassName = SafeString(item["PNPClass"]);
            dev.Status = SafeString(item["Status"]);
            dev.Service = SafeString(item["Service"]);

            string wmiName = SafeString(item["Name"]);
            string wmiDesc = SafeString(item["Description"]);
            string wmiMfg = SafeString(item["Manufacturer"]);

            string friendly = ReadEnumValue(id, "FriendlyName");
            string regDesc = ParseLocalized(ReadEnumValue(id, "DeviceDesc"));
            string regMfg = ParseLocalized(ReadEnumValue(id, "Mfg"));
            string busName = ReadBusReportedName(id);

            dev.Name = FirstNonEmpty(busName, friendly, wmiName, regDesc, wmiDesc, "(未识别设备)");
            string desc = FirstNonEmpty(regDesc, wmiDesc);
            if (SameText(desc, dev.Name)) desc = "";
            dev.Description = desc;

            string mfg = CleanManufacturer(FirstNonEmpty(regMfg, wmiMfg));
            if (SameText(mfg, dev.Name)) mfg = "";
            dev.Manufacturer = mfg;

            string vid, pid;
            ExtractVidPid(id, out vid, out pid);
            dev.Vid = vid;
            dev.Pid = pid;
            dev.Serial = ExtractSerial(id);
            dev.Location = ReadPortLocation(id);
            return dev;
        }

        private static string ExtractSerial(string id)
        {
            int p = id.LastIndexOf('\\');
            if (p < 0 || p >= id.Length - 1) return "";
            string last = id.Substring(p + 1);
            if (last.Length < 6) return "";
            if (last.IndexOf('&') >= 0) return "";
            return last;
        }

        private static string ExtractVidPid(string id, out string vid, out string pid)
        {
            vid = "";
            pid = "";
            int vi = id.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
            int pi = id.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
            if (vi >= 0 && vi + 8 <= id.Length) vid = id.Substring(vi + 4, 4).ToUpperInvariant();
            if (pi >= 0 && pi + 8 <= id.Length) pid = id.Substring(pi + 4, 4).ToUpperInvariant();
            return id;
        }

        private static string ReadBusReportedName(string instanceId)
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\" + instanceId +
                    @"\Properties\{540b947e-8b40-45bc-a8a2-6a0b894cbda2}\0004"))
                {
                    if (key == null) return "";
                    object v = key.GetValue("");
                    if (v == null) return "";
                    byte[] bytes = v as byte[];
                    if (bytes != null && bytes.Length > 0)
                    {
                        string s = Encoding.Unicode.GetString(bytes);
                        s = s.Replace("\0", "").Trim();
                        return s;
                    }
                    return v.ToString().Trim();
                }
            }
            catch { return ""; }
        }

        private static string CleanManufacturer(string mfg)
        {
            if (string.IsNullOrEmpty(mfg)) return "";
            string s = mfg.Trim();
            if (s.StartsWith("(") || s.StartsWith("（")) return "";
            if (s.IndexOf("standard", StringComparison.OrdinalIgnoreCase) >= 0) return "";
            if (s.IndexOf("标准", StringComparison.Ordinal) >= 0) return "";
            return s;
        }

        private static string ReadEnumValue(string instanceId, string valueName)
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\" + instanceId))
                {
                    if (key == null) return "";
                    object v = key.GetValue(valueName);
                    return v == null ? "" : v.ToString();
                }
            }
            catch { return ""; }
        }

        private static string ReadPortLocation(string instanceId)
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Enum\" + instanceId))
                {
                    if (key == null) return "";
                    object v = key.GetValue("LocationInformation");
                    if (v == null) return "";
                    string s = v.ToString();
                    if (s.IndexOf("Port_#", StringComparison.OrdinalIgnoreCase) >= 0) return s;
                    return "";
                }
            }
            catch { return ""; }
        }

        private static string ParseLocalized(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.StartsWith("@"))
            {
                int i = s.LastIndexOf(';');
                if (i >= 0 && i < s.Length - 1) return s.Substring(i + 1).Trim();
                return "";
            }
            return s;
        }

        private static string SafeString(object o)
        {
            if (o == null) return "";
            string s = o.ToString();
            return s == null ? "" : s.Trim();
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (string v in values)
            {
                if (!string.IsNullOrEmpty(v) && v.Trim().Length > 0) return v.Trim();
            }
            return "";
        }

        private static bool SameText(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            string x = a.Replace(" ", "").Trim().ToLowerInvariant();
            string y = b.Replace(" ", "").Trim().ToLowerInvariant();
            return x == y;
        }

        // ============================================================
        //  监控线程
        // ============================================================
        private void StartWorker()
        {
            worker = new Thread(WorkerLoop);
            worker.IsBackground = true;
            worker.Start();

            try
            {
                WqlEventQuery query = new WqlEventQuery(
                    "SELECT * FROM __InstanceOperationEvent WITHIN 1 WHERE TargetInstance ISA 'Win32_PnPEntity'");
                watcher = new ManagementEventWatcher(query);
                watcher.EventArrived += OnDeviceEvent;
                watcher.Start();
            }
            catch { }
        }

        private void WorkerLoop()
        {
            while (running)
            {
                wake.WaitOne(ScanIntervalMs);
                if (!running) break;
                if (paused) continue;
                while (wake.WaitOne(0)) { }
                DoScan();
            }
        }

        private void OnDeviceEvent(object sender, EventArrivedEventArgs args)
        {
            if (!running || paused) return;
            try
            {
                if (args.NewEvent == null) return;
                ManagementPath classPath = null;
                try { classPath = args.NewEvent.ClassPath; } catch { }
                if (classPath == null) return;

                string cls = classPath.ClassName;
                bool? isAdd = null;
                if (cls.IndexOf("Creation", StringComparison.OrdinalIgnoreCase) >= 0) isAdd = true;
                else if (cls.IndexOf("Deletion", StringComparison.OrdinalIgnoreCase) >= 0) isAdd = false;
                if (isAdd == null) return;

                // 启动基线尚未建立完成时，WMI 会把已有设备（含根集线器）当作“接入”事件上报。
                // 这里对“创建”类事件直接忽略（不写日志、不计数、不告警）；“移除”类事件照常处理。
                if (isAdd.Value && baselineReset)
                {
                    wake.Set();
                    return;
                }

                ManagementBaseObject target = args.NewEvent["TargetInstance"] as ManagementBaseObject;
                UsbDevice dev = BuildDevice(target);
                if (dev == null) return;

                bool add = isAdd.Value;
                string key = (add ? "A:" : "R:") + dev.InstanceId;
                lock (eventLock)
                {
                    DateTime last;
                    if (recentlyLogged.TryGetValue(key, out last) && (DateTime.Now - last).TotalSeconds < 3)
                    {
                        wake.Set();
                        return;
                    }
                    recentlyLogged[key] = DateTime.Now;
                }
                PostUi(delegate { LogDeviceEvent(dev, add); });
                // WMI 事件能捕捉到定时扫描漏掉的快速重连，这里也作为“接入”计数来源
                if (add)
                {
                    PostUi(delegate { CheckUnstableAfterAdd(dev); });
                    PostUi(delegate { HighlightAddedFromEvent(dev); });
                    // v6.8：托盘气泡提醒（窗口最小化到托盘时也能知道有设备接入）
                    try
                    {
                        string nm = dev.Name == null ? "USB 设备" : dev.Name;
                        Fusion.Tray2.Tip("有 USB 设备接入", nm);
                    }
                    catch { }
                }
            }
            catch { }
            wake.Set();
        }

        private void DoScan()
        {
            Dictionary<string, UsbDevice> snap;
            try { snap = ScanDevices(); }
            catch (Exception ex)
            {
                PostUi(delegate
                {
                    SetState("● 查询异常", CRed);
                    AppendLog("查询 USB 设备失败: " + ex.Message, CRed);
                });
                return;
            }

            UpdateLinkCache(snap);

            List<UsbDevice> added = new List<UsbDevice>();
            List<UsbDevice> removed = new List<UsbDevice>();
            List<UsbDevice> current;
            bool isBaseline = baselineReset;

            lock (devicesLock)
            {
                if (isBaseline)
                {
                    foreach (UsbDevice d in snap.Values) d.AddedAt = null;
                    devices = snap;
                    baselineReset = false;
                }
                else
                {
                    foreach (KeyValuePair<string, UsbDevice> kv in snap)
                    {
                        UsbDevice old;
                        if (devices.TryGetValue(kv.Key, out old)) kv.Value.AddedAt = old.AddedAt;
                        else { kv.Value.AddedAt = DateTime.Now; added.Add(kv.Value); }
                    }
                    foreach (KeyValuePair<string, UsbDevice> kv in devices)
                    {
                        if (!snap.ContainsKey(kv.Key)) removed.Add(kv.Value);
                    }
                    devices = snap;
                }
                current = devices.Values
                    .OrderBy(d => d.ClassName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            PostUi(delegate { ApplyScanResult(current, added, removed, isBaseline); });
        }

        private void PostUi(Action action)
        {
            if (!running) return;
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(action);
            }
            catch { }
        }

        private void ApplyScanResult(List<UsbDevice> current, List<UsbDevice> added, List<UsbDevice> removed, bool isBaseline)
        {
            currentList = current;

            if (isBaseline)
            {
                RenderGrid(current);
                UpdateCount();
                if (selected != null) UpdateDetail(selected);
                return;
            }

            foreach (UsbDevice d in removed)
            {
                if (!WasRecentlyLogged(false, d.InstanceId))
                {
                    MarkLogged(false, d.InstanceId);
                    LogDeviceEvent(d, false);
                }
            }

            bool alarm = false;
            foreach (UsbDevice d in added)
            {
                if (!WasRecentlyLogged(true, d.InstanceId))
                {
                    MarkLogged(true, d.InstanceId);
                    LogDeviceEvent(d, true);
                }
                if (IsStorage(d) && cfg.HasWhitelist && !cfg.IsWhitelisted(d))
                {
                    alarm = true;
                    ShowBanner("⚠ 未授权存储设备接入：" + DeviceClassifier.NatureOf(d, db) + " · " + d.Name +
                               "（VID_" + d.Vid + "/PID_" + d.Pid +
                               (string.IsNullOrEmpty(d.Location) ? "" : "，端口 " + d.Location) + "）",
                               Color.FromArgb(254, 226, 226), Color.FromArgb(185, 28, 28));
                }

                // 频繁插拔检测：同一设备 1 分钟内接入 ≥3 次 → 连接不稳
                CheckUnstableAfterAdd(d);

                // 链路提示：供电超限 / 降速
                if (!IsChildInterface(d))
                {
                    UsbLinkInfo li = GetLink(d);
                    if (li != null && li.Valid)
                    {
                        if (li.OverPower)
                            AppendLog("供电超限  " + FormatDevice(d) + "  （标称取电 " + li.MaxPowerMa + "mA 超过端口上限 " + li.LimitMa + "mA，可能无法稳定工作）", CRed);
                        else if (li.Downgraded)
                            AppendLog("降速提示  " + FormatDevice(d) + "  （设备支持 USB 3.0，当前仅 " + li.SpeedText + "；若插在 USB 3.0 口请检查线材或接口接触）", CAmber);
                    }
                }
            }

            if (!alarm && added.Count > 0)
            {
                StringBuilder nb = new StringBuilder("● 新接入：");
                List<string> items = new List<string>();
                foreach (UsbDevice d in added)
                {
                    string item = DeviceClassifier.NatureOf(d, db) + " · " + d.Name;
                    if (!items.Contains(item)) items.Add(item);
                }
                int shown = Math.Min(items.Count, 3);
                for (int i = 0; i < shown; i++)
                {
                    if (i > 0) nb.Append("；");
                    nb.Append(items[i]);
                }
                if (items.Count > 3) nb.Append(" 等 ").Append(items.Count).Append(" 个设备");
                ShowBanner(nb.ToString(), Color.FromArgb(220, 252, 231), Color.FromArgb(21, 128, 61));
            }

            if (added.Count > 0 || removed.Count > 0) RenderGrid(current);
            else if (current.Count != grid.Rows.Count) RenderGrid(current);

            UpdateCount();
            if (added.Count > 0 || removed.Count > 0) SetState("● 监听中", CGreen);
            if (selected != null) UpdateDetail(selected);
            if (alarm) { try { SystemSounds.Exclamation.Play(); } catch { } }
        }

        private bool WasRecentlyLogged(bool isAdd, string instanceId)
        {
            string key = (isAdd ? "A:" : "R:") + instanceId;
            lock (eventLock)
            {
                DateTime t;
                if (recentlyLogged.TryGetValue(key, out t))
                    return (DateTime.Now - t).TotalSeconds < 3;
            }
            return false;
        }

        private void MarkLogged(bool isAdd, string instanceId)
        {
            string key = (isAdd ? "A:" : "R:") + instanceId;
            lock (eventLock) { recentlyLogged[key] = DateTime.Now; }
        }

        private void UpdateCount()
        {
            lblCount.Text = "已连接 USB 设备: " + currentList.Count;
        }

        private void ResyncBaseline(bool logIt)
        {
            if (paused) { baselineReset = false; return; }
            baselineReset = true;
            wake.Set();
            if (logIt) AppendLog("已重新扫描设备清单", CGray);
        }

        private void SetMonitoring(bool start)
        {
            paused = !start;
            if (start)
            {
                SetState("● 监听中", CGreen);
                btnToggle.Text = "暂停监听";
                baselineReset = true;
                wake.Set();
                AppendLog("运行环境：" + AppEnv.Describe(), CGray);
                AppendLog("监听已启动，等待 USB 设备插拔…", CGray);
                if (!cfg.HasWhitelist)
                    AppendLog("提示：白名单为空，未启用授权检查。可选中设备后点【加入白名单】。", CAmber);
            }
            else
            {
                SetState("● 已暂停", CDim);
                btnToggle.Text = "继续监听";
                AppendLog("监听已暂停", CGray);
            }
        }

        // ============================================================
        //  渲染
        // ============================================================
        private bool IsStorage(UsbDevice d)
        {
            return DeviceClassifier.IsStorage(d);
        }

        private static bool IsChildInterface(UsbDevice d)
        {
            return d != null && (d.InstanceId.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 d.InstanceId.IndexOf("&COL", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // 为新出现的设备填充链路信息（速率/标称取电）；失败也缓存为无效，避免每秒重试
        private void UpdateLinkCache(Dictionary<string, UsbDevice> snap)
        {
            foreach (UsbDevice d in snap.Values)
            {
                if (IsChildInterface(d)) continue;
                if (linkCache.ContainsKey(d.InstanceId)) continue;
                UsbLinkInfo li = null;
                try { li = UsbLinkQuery.Query(d.InstanceId, d.Location, d.Vid, d.Pid); }
                catch { }
                linkCache[d.InstanceId] = li == null ? new UsbLinkInfo() : li;
            }
            foreach (string k in new List<string>(linkCache.Keys))
            {
                if (!snap.ContainsKey(k)) { UsbLinkInfo tmp; linkCache.TryRemove(k, out tmp); }
            }
        }

        private UsbLinkInfo GetLink(UsbDevice d)
        {
            if (d == null) return null;
            UsbLinkInfo li;
            if (linkCache.TryGetValue(d.InstanceId, out li)) return (li != null && li.Valid) ? li : null;
            // 复合设备的子接口沿用上级整台设备的链路信息
            if (IsChildInterface(d))
            {
                string top = UsbLinkQuery.TopInstanceId(d.InstanceId);
                if (top != null && linkCache.TryGetValue(top, out li)) return (li != null && li.Valid) ? li : null;
            }
            return null;
        }

        // 记录一次“接入”信号（定时扫描与 WMI 事件都会调用，1.5 秒内的重复信号只算一次）
        // 返回该设备在时间窗口内的接入次数；重复信号返回 -1
        private int RecordAdd(string instanceId)
        {
            lock (addLock)
            {
                DateTime now = DateTime.Now;
                DateTime last;
                if (lastAddRecorded.TryGetValue(instanceId, out last) && (now - last).TotalSeconds < 1.5) return -1;
                lastAddRecorded[instanceId] = now;
                List<DateTime> lst;
                if (!addTimes.TryGetValue(instanceId, out lst)) { lst = new List<DateTime>(); addTimes[instanceId] = lst; }
                DateTime cutoff = now.AddSeconds(-UnstableWindowSec);
                lst.RemoveAll(delegate(DateTime t) { return t < cutoff; });
                lst.Add(now);
                return lst.Count;
            }
        }

        // 接入后调用（UI 线程）：次数达到阈值则提示“连接不稳”
        private void CheckUnstableAfterAdd(UsbDevice d)
        {
            if (d == null || string.IsNullOrEmpty(d.InstanceId)) return;
            int n = RecordAdd(d.InstanceId);
            if (n >= UnstableThreshold && !unstableNotified.Contains(d.InstanceId))
            {
                unstableNotified.Add(d.InstanceId);
                AppendLog("⚠ 连接不稳  " + FormatDevice(d) + "  （1 分钟内接入 " + n + " 次，可能是供电不足、线材或接口接触不良，建议换口或换线）", CAmber);
            }
        }

        // WMI 事件报告“接入”时（快速重连可能被定时扫描漏掉）：同样点亮“新接入”高亮与横幅
        private void HighlightAddedFromEvent(UsbDevice evDev)
        {
            if (evDev == null || string.IsNullOrEmpty(evDev.InstanceId)) return;
            UsbDevice cur = null;
            lock (devicesLock)
            {
                UsbDevice found;
                if (devices.TryGetValue(evDev.InstanceId, out found)) cur = found;
            }
            if (cur == null) return;   // 设备尚未被扫描收录，交给定时扫描处理

            cur.AddedAt = DateTime.Now;
            RenderGrid(currentList);
            string nature = DeviceClassifier.NatureOf(cur, db);
            if (IsStorage(cur) && cfg.HasWhitelist && !cfg.IsWhitelisted(cur))
            {
                ShowBanner("⚠ 未授权存储设备接入：" + nature + " · " + cur.Name +
                           "（VID_" + cur.Vid + "/PID_" + cur.Pid +
                           (string.IsNullOrEmpty(cur.Location) ? "" : "，端口 " + cur.Location) + "）",
                           Color.FromArgb(254, 226, 226), Color.FromArgb(185, 28, 28));
                try { SystemSounds.Exclamation.Play(); } catch { }
            }
            else
            {
                ShowBanner("● 新接入：" + nature + " · " + cur.Name,
                           Color.FromArgb(220, 252, 231), Color.FromArgb(21, 128, 61));
            }
            if (selected != null) UpdateDetail(selected);
        }

        private int RecentAddCount(string instanceId)
        {
            lock (addLock)
            {
                List<DateTime> list;
                if (!addTimes.TryGetValue(instanceId, out list)) return 0;
                DateTime cutoff = DateTime.Now.AddSeconds(-UnstableWindowSec);
                list.RemoveAll(delegate(DateTime t) { return t < cutoff; });
                return list.Count;
            }
        }

        private bool IsUnstable(UsbDevice d)
        {
            return d != null && RecentAddCount(d.InstanceId) >= UnstableThreshold;
        }

        // 每秒调用：清理过期的插拔记录与“已提醒”标记
        private void PruneUnstable()
        {
            lock (addLock)
            {
                if (addTimes.Count > 0)
                {
                    DateTime cutoff = DateTime.Now.AddSeconds(-UnstableWindowSec);
                    List<string> expired = new List<string>();
                    foreach (KeyValuePair<string, List<DateTime>> kv in addTimes)
                    {
                        kv.Value.RemoveAll(delegate(DateTime t) { return t < cutoff; });
                        if (kv.Value.Count == 0) expired.Add(kv.Key);
                    }
                    foreach (string k in expired) addTimes.Remove(k);
                }
                if (lastAddRecorded.Count > 0)
                {
                    DateTime keep = DateTime.Now.AddSeconds(-UnstableWindowSec);
                    List<string> stale = new List<string>();
                    foreach (KeyValuePair<string, DateTime> kv in lastAddRecorded)
                        if (kv.Value < keep) stale.Add(kv.Key);
                    foreach (string k in stale) lastAddRecorded.Remove(k);
                }
            }
            if (unstableNotified.Count == 0) return;
            List<string> clear = new List<string>();
            foreach (string id in unstableNotified)
                if (RecentAddCount(id) < UnstableThreshold) clear.Add(id);
            foreach (string id in clear) unstableNotified.Remove(id);
        }

        private string MarkOf(UsbDevice d)
        {
            if (IsStorage(d) && cfg.HasWhitelist && !cfg.IsWhitelisted(d)) return "未授权";
            string exp;
            if (cfg.BindingViolation(d, out exp)) return "端口异常";
            if (IsUnstable(d)) return "连接不稳";
            UsbLinkInfo li = GetLink(d);
            if (li != null && li.OverPower) return "供电超限";
            return "";
        }

        private void RenderGrid(List<UsbDevice> list)
        {
            string selId = null;
            if (grid.CurrentRow != null && grid.CurrentRow.Tag is UsbDevice)
                selId = ((UsbDevice)grid.CurrentRow.Tag).InstanceId;

            // 列表按当前列头排序规则排好再填表，自动刷新后顺序也不会丢
            if (sortCol >= 0 && list != null) list.Sort(new UsbRowComparer(this, sortCol, sortAsc));

            grid.SuspendLayout();
            grid.Rows.Clear();
            DateTime now = DateTime.Now;
            foreach (UsbDevice d in list)
            {
                bool recent = d.AddedAt.HasValue && (now - d.AddedAt.Value).TotalSeconds < HighlightSeconds;
                string timeText = d.AddedAt.HasValue ? d.AddedAt.Value.ToString("HH:mm:ss") : "—";
                string mark = MarkOf(d);
                string markText = mark.Length > 0 ? mark : (recent ? "新接入" : "");
                string nature = DeviceClassifier.NatureOf(d, db);
                UsbLinkInfo li = GetLink(d);
                string linkText = li != null ? li.ColumnText() : "—";

                string model = db.Product(d.Vid, d.Pid);
                if (string.IsNullOrEmpty(model)) model = d.Description;
                else if (!string.IsNullOrEmpty(d.Description) && !SameText(model, d.Description))
                    model = model + "（" + d.Description + "）";

                int idx = grid.Rows.Add(d.Name, nature, model, d.Manufacturer, d.ClassName,
                                        d.Vid, d.Pid, d.Location, linkText, d.Status, markText, timeText);
                DataGridViewRow row = grid.Rows[idx];
                row.Tag = d;
                if (idx % 2 == 1) row.DefaultCellStyle.BackColor = Fusion.Pal.RowAlt;   // 斑马纹
                row.Cells[1].Style.ForeColor = DeviceClassifier.NatureColor(nature);
                row.Cells[5].Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                row.Cells[6].Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
                row.Cells[9].Style.Alignment = DataGridViewContentAlignment.MiddleCenter;    // 状态
                row.Cells[10].Style.Alignment = DataGridViewContentAlignment.MiddleCenter;   // 标记
                row.Cells[11].Style.Alignment = DataGridViewContentAlignment.MiddleCenter;   // 接入时间

                if (!string.IsNullOrEmpty(d.Status) && d.Status != "OK")
                    row.Cells[9].Style.ForeColor = CRed;
                if (li != null && li.OverPower)
                    row.Cells[8].Style.ForeColor = CRed;   // 速率 / 取电列标红

                if (mark == "未授权")
                {
                    row.Cells[10].Style.ForeColor = CRed;
                    row.Cells[10].Style.Font = gridBoldFont;
                    row.DefaultCellStyle.BackColor = Color.FromArgb(254, 242, 242);
                    row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(254, 226, 226);
                }
                else if (mark == "端口异常")
                {
                    row.Cells[10].Style.ForeColor = CAmber;
                    row.Cells[10].Style.Font = gridBoldFont;
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 251, 235);
                    row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(254, 243, 199);
                }
                else if (mark == "连接不稳")
                {
                    row.Cells[10].Style.ForeColor = Color.FromArgb(194, 65, 12);
                    row.Cells[10].Style.Font = gridBoldFont;
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 237, 213);
                    row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(254, 215, 170);
                }
                else if (mark == "供电超限")
                {
                    row.Cells[10].Style.ForeColor = CRed;
                    row.Cells[10].Style.Font = gridBoldFont;
                    row.DefaultCellStyle.BackColor = Color.FromArgb(254, 242, 242);
                    row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(254, 226, 226);
                }
                else if (recent)
                {
                    // 新接入：整行绿色高亮 + 标记列“新接入” + 接入时间加粗
                    row.Cells[10].Style.ForeColor = Color.FromArgb(21, 128, 61);
                    row.Cells[10].Style.Font = gridBoldFont;
                    row.Cells[11].Style.ForeColor = Color.FromArgb(21, 128, 61);
                    row.Cells[11].Style.Font = gridBoldFont;
                    row.DefaultCellStyle.BackColor = Color.FromArgb(209, 250, 229);
                    row.DefaultCellStyle.SelectionBackColor = Color.FromArgb(167, 243, 208);
                }

                row.Cells[0].ToolTipText = BuildTooltip(d);
            }
            if (selId != null)
            {
                for (int i = 0; i < grid.Rows.Count; i++)
                {
                    UsbDevice rd = grid.Rows[i].Tag as UsbDevice;
                    if (rd == null || rd.InstanceId != selId) continue;
                    grid.Rows[i].Selected = true;
                    try { grid.CurrentCell = grid.Rows[i].Cells[0]; } catch { }
                    break;
                }
            }
            else
            {
                grid.ClearSelection();
            }
            grid.ResumeLayout();
        }

        // 表头排序箭头：只有当前排序列显示 ▲ / ▼
        private void UpdateSortGlyphs()
        {
            if (grid == null) return;
            for (int i = 0; i < grid.Columns.Count; i++)
            {
                grid.Columns[i].HeaderCell.SortGlyphDirection = (i == sortCol)
                    ? (sortAsc ? SortOrder.Ascending : SortOrder.Descending)
                    : SortOrder.None;
            }
        }

        // 按当前排序列重排设备列表并重画；选中行按实例 ID 选回，详情跟着刷新
        private void SortDevices()
        {
            if (sortCol < 0) return;
            RenderGrid(currentList);
            UpdateDetailFromSelection();
        }

        // 排序用的显示文本：与表格里看到的列一一对应
        private string SortTextOf(UsbDevice d, int col)
        {
            if (d == null) return "";
            switch (col)
            {
                case 0: return d.Name;
                case 1: return DeviceClassifier.NatureOf(d, db);
                case 2:
                    string model = db.Product(d.Vid, d.Pid);
                    if (string.IsNullOrEmpty(model)) model = d.Description;
                    return model;
                case 3: return d.Manufacturer;
                case 4: return d.ClassName;
                case 5: return d.Vid;
                case 6: return d.Pid;
                case 7: return d.Location;
                case 8:
                    UsbLinkInfo li = GetLink(d);
                    return li != null ? li.ColumnText() : "";
                case 9: return d.Status;
                case 10: return MarkOf(d);
            }
            return "";
        }

        // 自然序比较：数字段按数值比（10 > 9），其余按忽略大小写的文本比
        private static int NaturalCompare(string a, string b)
        {
            if (a == null) a = "";
            if (b == null) b = "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                bool da = char.IsDigit(a[i]);
                bool dbb = char.IsDigit(b[j]);
                if (da && dbb)
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string na = a.Substring(si, i - si).TrimStart('0');
                    string nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length < nb.Length ? -1 : 1;
                    int c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c < 0 ? -1 : 1;
                }
                else
                {
                    char ca = char.ToUpperInvariant(a[i]);
                    char cb = char.ToUpperInvariant(b[j]);
                    if (ca != cb) return ca < cb ? -1 : 1;
                    i++;
                    j++;
                }
            }
            if (i < a.Length) return 1;
            if (j < b.Length) return -1;
            return 0;
        }

        // 设备行比较器：普通列走自然序，接入时间按时间比
        private sealed class UsbRowComparer : IComparer<UsbDevice>
        {
            private readonly MainForm owner;
            private readonly int col;
            private readonly bool asc;

            public UsbRowComparer(MainForm form, int column, bool ascending)
            {
                owner = form;
                col = column;
                asc = ascending;
            }

            public int Compare(UsbDevice x, UsbDevice y)
            {
                int r;
                if (col == 11)
                {
                    DateTime ta = x != null && x.AddedAt.HasValue ? x.AddedAt.Value : DateTime.MinValue;
                    DateTime tb = y != null && y.AddedAt.HasValue ? y.AddedAt.Value : DateTime.MinValue;
                    r = ta.CompareTo(tb);
                }
                else
                {
                    r = NaturalCompare(owner.SortTextOf(x, col), owner.SortTextOf(y, col));
                    if (r == 0) r = NaturalCompare(x == null ? "" : x.Name, y == null ? "" : y.Name);
                }
                return asc ? r : -r;
            }
        }

        private void RefreshHighlight()
        {
            PruneUnstable();
            if (currentList.Count == 0) return;
            DateTime now = DateTime.Now;
            bool hasRecent = false;
            bool hasUnstable = false;
            foreach (UsbDevice d in currentList)
            {
                if (!hasRecent && d.AddedAt.HasValue && (now - d.AddedAt.Value).TotalSeconds < HighlightSeconds) hasRecent = true;
                if (!hasUnstable && IsUnstable(d)) hasUnstable = true;
                if (hasRecent && hasUnstable) break;
            }
            if (hasRecent || hasUnstable) RenderGrid(currentList);
            else if (lastHadRecent || lastHadUnstable) RenderGrid(currentList);
            lastHadRecent = hasRecent;
            lastHadUnstable = hasUnstable;
        }

        private string BuildTooltip(UsbDevice d)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("设备名称：" + d.Name);
            sb.AppendLine("设备性质：" + DeviceClassifier.NatureOf(d, db));
            if (!string.IsNullOrEmpty(d.Description)) sb.AppendLine("设备描述：" + d.Description);
            if (!string.IsNullOrEmpty(d.Manufacturer)) sb.AppendLine("制造商：" + d.Manufacturer);
            if (!string.IsNullOrEmpty(d.Vid)) sb.AppendLine("硬件 ID：VID_" + d.Vid + " / PID_" + d.Pid);
            if (!string.IsNullOrEmpty(d.Serial)) sb.AppendLine("序列号：" + d.Serial);
            if (!string.IsNullOrEmpty(d.Service)) sb.AppendLine("驱动服务：" + d.Service);
            if (!string.IsNullOrEmpty(d.Location)) sb.AppendLine("端口位置：" + d.Location);
            UsbLinkInfo li = GetLink(d);
            if (li != null && li.Valid)
            {
                sb.AppendLine("连接速率：" + li.SpeedText);
                if (li.MaxPowerMa >= 0)
                    sb.AppendLine("标称取电：" + li.MaxPowerMa + "mA（端口上限 " + li.LimitMa + "mA" + (li.OverPower ? "，供电超限" : "") + "）");
            }
            sb.Append("实例 ID：" + d.InstanceId);
            return sb.ToString();
        }

        private string FormatDevice(UsbDevice d)
        {
            List<string> parts = new List<string>();
            string title = d.Name;
            if (!string.IsNullOrEmpty(d.Manufacturer) &&
                d.Name.IndexOf(d.Manufacturer, StringComparison.OrdinalIgnoreCase) < 0)
            {
                title = d.Manufacturer + " " + d.Name;
            }
            parts.Add(title);
            parts.Add("性质 " + DeviceClassifier.NatureOf(d, db));
            if (!string.IsNullOrEmpty(d.ClassName)) parts.Add("类别 " + d.ClassName);
            if (!string.IsNullOrEmpty(d.Vid)) parts.Add("VID_" + d.Vid + "/PID_" + d.Pid);
            if (!string.IsNullOrEmpty(d.Location)) parts.Add(d.Location);
            return string.Join("  |  ", parts.ToArray());
        }

        private void LogDeviceEvent(UsbDevice d, bool add)
        {
            bool unauthorized = add && IsStorage(d) && cfg.HasWhitelist && !cfg.IsWhitelisted(d);
            string exp;
            bool bindBad = cfg.BindingViolation(d, out exp);
            string text = FormatDevice(d);
            if (unauthorized)
            {
                AppendLog("未授权  " + text + "  （不在白名单，建议核查）", CRed);
                history.Append(d, "未授权", "不在白名单");
            }
            else if (add && bindBad)
            {
                AppendLog("接入  " + text + "  【端口绑定异常，该口应为 " + exp + "】", CAmber);
                history.Append(d, "接入", "端口绑定异常");
            }
            else
            {
                AppendLog((add ? "接入  " : "移除  ") + text, add ? CGreen : CRed);
                history.Append(d, add ? "接入" : "移除", "");
            }
        }

        // ============================================================
        //  详情面板
        // ============================================================
        private void UpdateDetailFromSelection()
        {
            if (grid.CurrentRow != null && grid.CurrentRow.Tag is UsbDevice)
            {
                selected = (UsbDevice)grid.CurrentRow.Tag;
                UpdateDetail(selected);
            }
        }

        private void UpdateDetail(UsbDevice d)
        {
            if (d == null) return;
            StringBuilder sb = new StringBuilder();

            sb.Append("设备：").Append(d.Name);

            string vendorName = db.Vendor(d.Vid);
            string modelName = db.Product(d.Vid, d.Pid);
            if (!string.IsNullOrEmpty(vendorName))
                sb.Append("    厂商库：").Append(vendorName);
            if (!string.IsNullOrEmpty(modelName)) sb.Append(" / ").Append(modelName);
            sb.Append("\r\n");

            sb.Append("VID/PID：").Append(d.Vid).Append(':').Append(d.Pid);
            sb.Append("    序列号：").Append(string.IsNullOrEmpty(d.Serial) ? "—" : d.Serial);
            sb.Append("    端口：").Append(string.IsNullOrEmpty(d.Location) ? "—" : d.Location).Append("\r\n");

            sb.Append("设备性质：").Append(DeviceClassifier.NatureOf(d, db));
            sb.Append("    类别：").Append(d.ClassName).Append("    状态：").Append(d.Status);
            sb.Append("    驱动：").Append(d.Service).Append("\r\n");

            UsbLinkInfo li = GetLink(d);
            if (li != null && li.Valid)
            {
                sb.Append("连接速率：").Append(li.SpeedText);
                if (li.MaxPowerMa >= 0)
                {
                    sb.Append("    标称取电：").Append(li.MaxPowerMa).Append("mA（端口上限 ").Append(li.LimitMa).Append("mA，")
                      .Append(li.OverPower ? "⚠ 供电超限）" : "正常）");
                }
                else sb.Append("    标称取电：—（设备未返回配置描述符）");
                sb.Append("\r\n");
                if (li.Downgraded)
                    sb.Append("提示：该设备支持 USB 3.0，但当前只运行在 ").Append(li.SpeedText).Append("；若插在 USB 3.0 口，请检查线材或接口接触。\r\n");
            }
            else
            {
                sb.Append("连接速率 / 取电：—（未读取到该端口的链路信息）\r\n");
            }

            bool certDev = CertDiagHelper.IsCertDevice(d.ClassName, d.Service, d.Name, d.Description, d.Manufacturer, db.Vendor(d.Vid));
            if (certDev)
            {
                sb.Append("证书设备：是（").Append(CertDiagHelper.QuickState())
                  .Append("）    点顶部【证书诊断】可查占用进程").Append("\r\n");
            }

            bool storage = IsStorage(d);
            string wlState = !storage ? "不适用（非存储设备）"
                : (cfg.IsWhitelisted(d) ? "已登记" : (cfg.HasWhitelist ? "未登记（告警）" : "白名单为空，未启用检查"));
            string bindState = "未绑定";
            string exp;
            if (!string.IsNullOrEmpty(d.Location) && cfg.Bindings.TryGetValue(d.Location, out exp))
                bindState = cfg.BindingViolation(d, out exp) ? "绑定不符（应为 " + exp + "）" : "已绑定且匹配";
            HistoryStore.Stat st = history.Get(d);
            string histText = st == null ? "首次接入" : ("累计接入 " + st.Count + " 次，首次 " + st.First.ToString("yyyy-MM-dd HH:mm"));
            sb.Append("白名单：").Append(wlState).Append("    ").Append(bindState).Append("    ").Append(histText);
            int recentAdds = RecentAddCount(d.InstanceId);
            sb.Append("    连接稳定：").Append(recentAdds >= UnstableThreshold ? ("不稳（1 分钟内接入 " + recentAdds + " 次）") : "正常");

            detail.Text = sb.ToString();
            selected = d;
        }

        // ============================================================
        //  管理操作
        // ============================================================
        private void AddWhitelist()
        {
            UsbDevice d = selected;
            if (d == null) { AppendLog("请先在列表中选择一个设备", CAmber); return; }
            if (string.IsNullOrEmpty(d.Vid)) { AppendLog("该设备没有 VID/PID，无法加入白名单", CAmber); return; }

            bool strict = false;
            using (WhitelistDialog dlg = new WhitelistDialog(d))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                strict = dlg.Strict && !string.IsNullOrEmpty(d.Serial);
            }

            string entry = strict ? ConfigStore.Key(d.Vid, d.Pid, d.Serial) : ConfigStore.Key(d.Vid, d.Pid);
            if (!cfg.Whitelist.Any(x => string.Equals(x, entry, StringComparison.OrdinalIgnoreCase)))
            {
                cfg.Whitelist.Add(entry);
                cfg.SaveWhitelist();
            }
            RenderGrid(currentList);
            UpdateDetail(d);
            AppendLog("已加入白名单：" + entry + (strict ? "（仅此一支，按序列号）" : "（该型号全部设备）"), CGray);
        }

        private void RemoveWhitelist()
        {
            UsbDevice d = selected;
            if (d == null) { AppendLog("请先在列表中选择一个设备", CAmber); return; }
            string byModel = ConfigStore.Key(d.Vid, d.Pid);
            string bySerial = ConfigStore.Key(d.Vid, d.Pid, d.Serial);
            int removed = cfg.Whitelist.RemoveAll(x =>
                string.Equals(x, byModel, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(d.Serial) && string.Equals(x, bySerial, StringComparison.OrdinalIgnoreCase)));
            if (removed > 0)
            {
                cfg.SaveWhitelist();
                RenderGrid(currentList);
                UpdateDetail(d);
                AppendLog("已移出白名单：" + d.Vid + ":" + d.Pid, CGray);
            }
            else AppendLog("该设备不在白名单中", CAmber);
        }

        private void ManageWhitelist()
        {
            using (WhitelistManagerForm f = new WhitelistManagerForm(cfg))
            {
                f.ShowDialog(this);
            }
            RenderGrid(currentList);
            if (selected != null) UpdateDetail(selected);
            AppendLog("白名单已更新：当前 " + cfg.Whitelist.Count + " 条", CGray);
        }

        private void BindPort()
        {
            UsbDevice d = selected;
            if (d == null) { AppendLog("请先在列表中选择一个设备", CAmber); return; }
            if (string.IsNullOrEmpty(d.Location)) { AppendLog("该设备没有端口位置信息，无法绑定", CAmber); return; }
            string key = ConfigStore.Key(d.Vid, d.Pid);
            cfg.Bindings[d.Location] = key;
            cfg.SaveBindings();
            RenderGrid(currentList);
            UpdateDetail(d);
            AppendLog("已绑定端口 " + d.Location + " → " + key, CGray);
        }

        private void UnbindPort()
        {
            UsbDevice d = selected;
            if (d == null) { AppendLog("请先在列表中选择一个设备", CAmber); return; }
            if (string.IsNullOrEmpty(d.Location)) { AppendLog("该设备没有端口位置信息", CAmber); return; }
            if (cfg.Bindings.Remove(d.Location))
            {
                cfg.SaveBindings();
                RenderGrid(currentList);
                UpdateDetail(d);
                AppendLog("已解除端口绑定：" + d.Location, CGray);
            }
            else AppendLog("该端口没有绑定记录", CAmber);
        }

        private void EjectSelected()
        {
            UsbDevice d = selected;
            if (d == null) { AppendLog("请先在列表中选择一个设备", CAmber); return; }
            if (string.IsNullOrEmpty(d.InstanceId)) return;

            if (d.InstanceId.IndexOf("ROOT_HUB", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                AppendLog("系统根集线器不可移除", CAmber);
                UiDialog.Warn(this, "移除设备", "无法移除", "系统根集线器属于系统关键设备，不能移除。");
                return;
            }

            string nature = DeviceClassifier.NatureOf(d, db);
            bool isChildInterface = d.InstanceId.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    d.InstanceId.IndexOf("&COL", StringComparison.OrdinalIgnoreCase) >= 0;

            StringBuilder tip = new StringBuilder();
            tip.AppendLine("设备：" + d.Name);
            tip.AppendLine("设备性质：" + nature);
            tip.AppendLine("VID/PID：" + (d.Vid.Length > 0 ? "VID_" + d.Vid + " / PID_" + d.Pid : "无"));
            if (isChildInterface)
                tip.AppendLine("说明：所选接口属于复合设备，会连同它的上级整台设备一起移除。");
            if (nature == "集线器")
                tip.AppendLine("警告：这是 USB 集线器，移除后接在它上面的所有设备都会一并断开。");
            tip.AppendLine();
            tip.Append("效果等同于在系统托盘点“安全删除硬件并弹出媒体”，移除后需要重新插拔才能再次使用。");
            if (IsStorage(d))
                tip.Append("\r\n移动存储设备请先保存并关闭其中的文件，否则可能提示被占用。");

            UiDialogKind confirmKind = nature == "集线器" ? UiDialogKind.Warning : UiDialogKind.Question;
            if (!UiDialog.Confirm(this, "移除设备", "确定移除所选设备吗？", tip.ToString(), confirmKind, "确定移除", 520))
                return;

            string msg;
            bool denied;
            bool ok = UsbEject.TryEject(d.InstanceId, out msg, out denied);
            if (ok)
            {
                AppendLog("已安全移除设备：" + nature + " · " + d.Name, CGray);
                return;
            }
            if (denied)
            {
                bool cancelled;
                bool ok2 = UsbEject.RunElevated(d.InstanceId, out cancelled);
                if (cancelled) AppendLog("已取消移除（需要管理员权限），设备未被移除", CAmber);
                else if (ok2) AppendLog("已以管理员权限移除设备：" + d.Name, CGray);
                else AppendLog("移除失败：管理员进程未能移除该设备", CAmber);
                return;
            }
            AppendLog("移除失败：" + msg, CAmber);

            // 移动存储设备被占用导致失败时：查出占用进程，供用户结束并重试
            if (IsStorage(d))
            {
                AppendLog("正在查找占用「" + d.Name + "」的进程…", CGray);
                Cursor prevCursor = Cursor;
                Cursor = Cursors.WaitCursor;
                List<OccupantInfo> occupants = null;
                try { occupants = VolumeOccupant.Find(d.InstanceId); }
                catch { }
                Cursor = prevCursor;
                if (occupants != null && occupants.Count > 0)
                {
                    using (OccupantForm f = new OccupantForm(d, msg, occupants))
                    {
                        if (f.ShowDialog(this) == DialogResult.Retry)
                        {
                            string msg2;
                            bool denied2;
                            if (UsbEject.TryEject(d.InstanceId, out msg2, out denied2))
                            {
                                AppendLog("已安全移除设备：" + nature + " · " + d.Name, CGray);
                                return;
                            }
                            AppendLog("重试移除仍失败：" + msg2, CAmber);
                            UiDialog.Warn(this, "移除失败", "重试移除仍然失败",
                                msg2 + "\r\n\r\n请手动关闭所有打开该磁盘的窗口和程序后再试。");
                        }
                    }
                    return;
                }
            }

            UiDialog.Warn(this, "移除失败", "移除设备失败",
                msg + "\r\n\r\n如果提示被占用，请关闭正在使用该设备的程序后再试。");
        }

        private void ExportLedger()
        {
            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Filter = "CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*";
            dlg.FileName = "USB设备台账_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv";
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# USB 设备台账  导出时间 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  主机 " + Environment.MachineName);
                sb.AppendLine("# 一、当前已连接设备");
                sb.AppendLine("设备名称,设备性质,速率,标称取电(mA),厂商(库),型号(库),VID,PID,序列号,类别,端口,授权状态,状态,接入时间");
                foreach (UsbDevice d in currentList)
                {
                    string wl = !IsStorage(d) ? "不适用" : (cfg.IsWhitelisted(d) ? "已登记" : (cfg.HasWhitelist ? "未登记" : "未启用"));
                    UsbLinkInfo li = GetLink(d);
                    string spd = li != null ? li.SpeedText : "";
                    string pwr = li != null && li.MaxPowerMa >= 0 ? li.MaxPowerMa.ToString() : "";
                    sb.Append(string.Join(",", new string[] {
                        HistoryStore.Csv(d.Name), HistoryStore.Csv(DeviceClassifier.NatureOf(d, db)),
                        HistoryStore.Csv(spd), HistoryStore.Csv(pwr),
                        HistoryStore.Csv(db.Vendor(d.Vid)), HistoryStore.Csv(db.Product(d.Vid, d.Pid)),
                        HistoryStore.Csv(d.Vid), HistoryStore.Csv(d.Pid), HistoryStore.Csv(d.Serial),
                        HistoryStore.Csv(d.ClassName), HistoryStore.Csv(d.Location), HistoryStore.Csv(wl),
                        HistoryStore.Csv(d.Status),
                        HistoryStore.Csv(d.AddedAt.HasValue ? d.AddedAt.Value.ToString("yyyy-MM-dd HH:mm:ss") : "")
                    })).AppendLine();
                }

                sb.AppendLine();
                sb.AppendLine("# 二、历史统计（按 VID:PID 聚合，来自 history.csv）");
                sb.AppendLine("设备名称,VID,PID,接入次数,首次出现,最后出现,出现端口");
                foreach (var kv in history.All.OrderByDescending(x => x.Value.Last))
                {
                    string[] kp = kv.Key.Split(':');
                    string vid = kp.Length > 0 ? kp[0] : "";
                    string pid = kp.Length > 1 ? kp[1] : "";
                    sb.Append(string.Join(",", new string[] {
                        HistoryStore.Csv(kv.Value.Name), HistoryStore.Csv(vid), HistoryStore.Csv(pid),
                        kv.Value.Count.ToString(), kv.Value.First.ToString("yyyy-MM-dd HH:mm:ss"),
                        kv.Value.Last.ToString("yyyy-MM-dd HH:mm:ss"),
                        HistoryStore.Csv(string.Join(" / ", kv.Value.Ports.ToArray()))
                    })).AppendLine();
                }

                File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                AppendLog("台账已导出：" + dlg.FileName, CGray);
            }
            catch (Exception ex) { AppendLog("导出失败: " + ex.Message, CRed); }
            finally { dlg.Dispose(); }
        }

        // ============================================================
        //  日志
        // ============================================================
        private void AppendLog(string text, Color color)
        {
            string t = DateTime.Now.ToString("HH:mm:ss");
            if (rtb.TextLength > 300000) rtb.Clear();
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionLength = 0;
            rtb.SelectionColor = CDim;
            rtb.AppendText("[" + t + "]  ");
            rtb.SelectionColor = color;
            rtb.AppendText(text + "\r\n");
            rtb.SelectionColor = rtb.ForeColor;
            rtb.SelectionStart = rtb.TextLength;
            rtb.ScrollToCaret();

            try
            {
                string file = CurrentLogFile();
                File.AppendAllText(file,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + "\r\n",
                    new UTF8Encoding(true));
                lblLogPath.Text = "日志: " + file;
            }
            catch { }
        }

        private void SetState(string text, Color color)
        {
            lblState.Text = text;
            lblState.ForeColor = color;
        }

        private void ShowBanner(string text, Color backColor, Color foreColor)
        {
            banner.BackColor = backColor;
            banner.ForeColor = foreColor;
            banner.Text = "  " + text;
            banner.Visible = true;
            bannerTimer.Stop();
            bannerTimer.Start();
        }

        private static string LogDir
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs"); }
        }

        private static string CurrentLogFile()
        {
            Directory.CreateDirectory(LogDir);
            return Path.Combine(LogDir, "USB事件_" + DateTime.Now.ToString("yyyyMMdd") + ".log");
        }

        private void ExportLog()
        {
            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*";
            dlg.FileName = "USB事件日志_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                try
                {
                    File.WriteAllText(dlg.FileName, rtb.Text, new UTF8Encoding(true));
                    AppendLog("日志已导出到 " + dlg.FileName, CGray);
                }
                catch (Exception ex) { AppendLog("导出失败: " + ex.Message, CRed); }
            }
            dlg.Dispose();
        }

        // ============================================================
        //  生命周期
        // ============================================================
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyColumnWidths();
            BeginInvoke(new Action(ApplyColumnWidths));
            SetMonitoring(true);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            running = false;
            try { if (watcher != null) { watcher.Stop(); watcher.Dispose(); } }
            catch { }
            try { wake.Set(); }
            catch { }
            if (!paused) AppendLog("监听程序退出", CGray);
            base.OnFormClosing(e);
        }
    }

    // ================================================================
    //  加入白名单对话框
    // ================================================================
    internal sealed class WhitelistDialog : Form
    {
        public bool Strict { get; private set; }

        public WhitelistDialog(UsbDevice dev)
        {
            Text = "加入白名单";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = UiKit.BodyFont();
            BackColor = Color.White;
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            int W = 560, padX = 28;

            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 4;
            bar.BackColor = UiKit.Primary;

            Panel badge = UiKit.MakeBadge(UiDialogKind.Question, 42);
            badge.Location = new Point(padX, 24);

            Label head = new Label();
            head.Text = "加入白名单";
            head.Font = UiFont.Get(13f, FontStyle.Bold);
            head.ForeColor = UiKit.TextDark;
            head.AutoSize = true;
            head.Location = new Point(padX + badge.Width + 14, 28);
            Controls.Add(head);

            Label info = new Label();
            info.Text = "设备：" + dev.Name + "\r\nVID/PID：" + dev.Vid + ":" + dev.Pid +
                        "\r\n序列号：" + (string.IsNullOrEmpty(dev.Serial) ? "未读取到（无法按单支登记）" : dev.Serial);
            info.AutoSize = true;
            info.MaximumSize = new Size(W - padX * 2, 0);
            info.ForeColor = Color.FromArgb(75, 85, 99);
            info.Location = new Point(padX, badge.Bottom + 18);
            Controls.Add(info);
            Controls.Add(badge);

            RadioButton rbModel = new RadioButton();
            rbModel.Text = "允许该型号的所有设备（VID:PID）";
            rbModel.AutoSize = true;
            rbModel.Checked = true;
            rbModel.Location = new Point(padX, info.Bottom + 24);
            Controls.Add(rbModel);

            RadioButton rbStrict = new RadioButton();
            rbStrict.Text = "仅允许这一支（VID:PID:序列号）";
            rbStrict.AutoSize = true;
            rbStrict.Enabled = !string.IsNullOrEmpty(dev.Serial);
            rbStrict.Location = new Point(padX, rbModel.Bottom + 14);
            Controls.Add(rbStrict);

            Label hint = new Label();
            hint.Text = "白名单非空后，未登记的存储设备插入会红色告警。";
            hint.AutoSize = true;
            hint.MaximumSize = new Size(W - padX * 2, 0);
            hint.ForeColor = Color.FromArgb(156, 163, 175);
            hint.Location = new Point(padX, rbStrict.Bottom + 22);
            Controls.Add(hint);

            int dividerY = hint.Bottom + 24;
            Panel div = new Panel();
            div.Location = new Point(0, dividerY);
            div.Size = new Size(W, 1);
            div.BackColor = UiKit.Divider;
            Controls.Add(div);

            int btnY = dividerY + 18;
            Button ok = UiKit.MakeButton("确定", true, 104);
            ok.DialogResult = DialogResult.OK;
            ok.Location = new Point(W - padX - ok.Width, btnY);

            Button cancel = UiKit.MakeButton("取消", false, 104);
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(ok.Left - 12 - cancel.Width, btnY);

            Controls.Add(ok);
            Controls.Add(cancel);
            Controls.Add(bar);

            ClientSize = new Size(W, btnY + 36 + 20);
            AcceptButton = ok;
            CancelButton = cancel;

            ok.Click += delegate { Strict = rbStrict.Checked; };
        }
    }

    // ================================================================
    //  白名单管理：移除单条 / 清空白名单 / 清空 USB 历史
    // ================================================================
    internal sealed class WhitelistManagerForm : Fusion.OpsForm
    {
        private ConfigStore cfg;
        private ListView lv;
        private Label lblInfo;
        private List<string> entries = new List<string>();

        public WhitelistManagerForm(ConfigStore store)
            : base("白名单管理", "移除单条授权 / 清空白名单 / 清空 USB 历史记录",
                   new Size(760, 540))
        {
            cfg = store;

            Panel wrap = new Panel();
            wrap.Dock = DockStyle.Fill;
            wrap.Padding = new Padding(18, 8, 18, 0);
            wrap.BackColor = Fusion.Pal.Bg;

            Panel card = MakeCard(new Padding(1, 1, 1, 1));
            card.Dock = DockStyle.Fill;

            lv = MakeList();
            lv.MultiSelect = true;
            lv.Columns.Add("白名单条目", 300);
            lv.Columns.Add("类型", 120);
            lv.Columns.Add("说明", 220);
            card.Controls.Add(lv);

            lblInfo = new Label();
            lblInfo.Dock = DockStyle.Top;
            lblInfo.Height = 32;
            lblInfo.TextAlign = ContentAlignment.MiddleLeft;
            lblInfo.Padding = new Padding(12, 0, 0, 0);
            lblInfo.Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            lblInfo.ForeColor = Fusion.Pal.Sub;
            lblInfo.BackColor = Fusion.Pal.Card;
            card.Controls.Add(lblInfo);

            wrap.Controls.Add(card);

            Panel foot = new Panel();
            foot.Dock = DockStyle.Bottom;
            foot.Height = 58;
            foot.BackColor = Fusion.Pal.Bg;

            Fusion.GButton bDel = MakeBtn("移除选中", false);
            bDel.SetBounds(18, 13, 100, 32);
            bDel.Click += delegate { RemoveSelected(); };

            Fusion.GButton bClear = MakeBtn("清空白名单", false);
            bClear.Kind = 2;
            bClear.SetBounds(126, 13, 108, 32);
            bClear.Click += delegate
            {
                if (cfg.Whitelist.Count == 0) { Fusion.Dlg.Show(this, "白名单已经是空的。", "提示"); return; }
                if (Fusion.Dlg.Show(this, "清空白名单后，所有 USB 存储设备都不再被检查（也不会告警）。\r\n确定清空 " + cfg.Whitelist.Count + " 条记录吗？",
                    "清空白名单", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                cfg.Whitelist.Clear();
                cfg.SaveWhitelist();
                Fusion.OpsAudit.Write("USB", "清空白名单", cfg.WhitelistFile, true, "清空全部条目");
                Load2();
            };

            Fusion.GButton bHist = MakeBtn("清空历史记录", false);
            bHist.Kind = 2;
            bHist.SetBounds(242, 13, 124, 32);
            bHist.Click += delegate
            {
                if (Fusion.Dlg.Show(this, "确定清空 USB 历史记录（data\\history.csv）吗？\r\n\r\n历史用于统计插拔次数与未授权告警，清空后不可恢复。",
                    "清空历史记录", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                try
                {
                    File.WriteAllText(cfg.HistoryFile,
                        "# 时间,动作,设备名称,制造商,VID,PID,序列号,类别,端口,主机\\用户,备注\r\n",
                        new UTF8Encoding(true));
                    Fusion.OpsAudit.Write("USB", "清空历史记录", cfg.HistoryFile, true, "");
                    Load2();
                }
                catch (Exception ex)
                {
                    Fusion.Dlg.Show(this, "清空失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            Fusion.GButton bFile = MakeBtn("打开数据目录", false);
            bFile.SetBounds(374, 13, 108, 32);
            bFile.Click += delegate { Fusion.OpsEnv.OpenInShell(cfg.DataDir); };

            Fusion.GButton bClose = MakeBtn("关闭", false);
            bClose.SetBounds(ClientSize.Width - 102, 13, 84, 32);
            bClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bClose.Click += delegate { Close(); };

            foot.Controls.Add(bDel);
            foot.Controls.Add(bClear);
            foot.Controls.Add(bHist);
            foot.Controls.Add(bFile);
            foot.Controls.Add(bClose);

            Controls.Add(wrap);
            Controls.Add(foot);
            Load += delegate { Load2(); };
        }

        private void Load2()
        {
            entries = new List<string>(cfg.Whitelist);
            List<string[]> rows = new List<string[]>();
            foreach (string e in entries)
            {
                int n = e.Split(':').Length;
                rows.Add(new string[] { e, n >= 3 ? "单支设备（按序列号）" : "型号（同型号全部）", n >= 3 ? "只授权这一支 U 盘" : "该型号的所有设备都放行" });
            }
            FillRows(lv, rows);

            long hsize = 0;
            int hcount = 0;
            try
            {
                if (File.Exists(cfg.HistoryFile))
                {
                    FileInfo fi = new FileInfo(cfg.HistoryFile);
                    hsize = fi.Length;
                    string[] lines = File.ReadAllLines(cfg.HistoryFile);
                    hcount = Math.Max(0, lines.Length - 1);
                }
            }
            catch { }
            lblInfo.Text = "白名单 " + entries.Count + " 条 · 历史记录 " + hcount + " 条（" +
                           Fusion.OpsEnv.SizeText(hsize) + "）" + (entries.Count == 0 ? " · 白名单为空时不产生告警" : "");
        }

        private void RemoveSelected()
        {
            if (lv.SelectedItems.Count == 0)
            {
                Fusion.Dlg.Show(this, "请先在列表里选择要移除的条目（可按住 Ctrl 多选）。", "移除选中",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<string> del = new List<string>();
            foreach (ListViewItem it in lv.SelectedItems) del.Add(it.Text);
            if (Fusion.Dlg.Show(this, "确定移除以下 " + del.Count + " 条白名单？\r\n\r\n· " + string.Join("\r\n· ", del.ToArray()),
                "移除白名单", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            foreach (string d in del)
            {
                cfg.Whitelist.RemoveAll(x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase));
                Fusion.OpsAudit.Write("USB", "移除白名单条目", d, true, "");
            }
            cfg.SaveWhitelist();
            Load2();
        }
    }
}
