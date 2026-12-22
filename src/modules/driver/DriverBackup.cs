using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DriverBackupApp
{
    internal static class AppInfo
    {
        public const string Name = "驱动备份";
        public const string Version = "1.0.0";
        public const string FullTitle = Name;   // 融合改造：窗口标题不带版本号
    }

    // 运行环境信息：用于标题栏状态与备份清单
    internal static class AppEnv
    {
        public static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static string OsCaption()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        string p = Convert.ToString(k.GetValue("ProductName"));
                        string b = Convert.ToString(k.GetValue("CurrentBuild"));
                        if (string.IsNullOrEmpty(b)) b = Convert.ToString(k.GetValue("CurrentBuildNumber"));
                        int buildNo = 0;
                        int.TryParse(b, out buildNo);
                        if (buildNo >= 22000 && !string.IsNullOrEmpty(p) &&
                            p.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
                            p = "Windows 11" + p.Substring("Windows 10".Length);
                        if (!string.IsNullOrEmpty(p))
                            return p.Trim() + (string.IsNullOrEmpty(b) ? "" : " (Build " + b + ")");
                    }
                }
            }
            catch { }
            return Environment.OSVersion.VersionString;
        }

        public static string Describe()
        {
            return OsCaption() + " · " + (IntPtr.Size == 8 ? "64 位" : "32 位");
        }
    }

    internal static class UiColors
    {
        public static Color Primary { get { return Fusion.Pal.Primary; } }
        public static Color PrimaryHover { get { return Fusion.Pal.PrimaryDeep; } }
        public static Color BorderGray { get { return Fusion.Pal.Line; } }
        public static Color TextDark { get { return Fusion.Pal.Text; } }
        public static Color TextBody { get { return Fusion.Pal.Text; } }
        public static Color TextMuted { get { return Fusion.Pal.Sub; } }
        public static Color Divider { get { return Fusion.Pal.Line; } }
        public static Color Canvas { get { return Fusion.Pal.Bg; } }
        public static Color Success { get { return Fusion.Pal.Ok; } }
        public static Color Danger { get { return Fusion.Pal.Danger; } }
    }

    internal static class UiFont
    {
        private const string FamilyName = "Microsoft YaHei UI";

        public static Font Get(float size)
        {
            return Get(size, FontStyle.Regular);
        }

        public static Font Get(float size, FontStyle style)
        {
            try { return new Font(FamilyName, size, style); }
            catch { return new Font(SystemFonts.DefaultFont.FontFamily, size, style); }
        }
    }

    internal sealed class DriverInfo
    {
        public string Published = "";
        public string Original = "";
        public string Provider = "";
        public string ClassName = "";
        public string Version = "";
    }

    /// <summary>驱动列表排序：版本列按版本号比较（1.2.10 &gt; 1.2.9），其余按自然序文本</summary>
    internal sealed class DriverRowComparer : System.Collections.IComparer
    {
        public int Column = 0;
        public bool Ascending = true;

        public int Compare(object x, object y)
        {
            ListViewItem a = x as ListViewItem;
            ListViewItem b = y as ListViewItem;
            if (a == null || b == null) return 0;
            string ta = Column < a.SubItems.Count ? a.SubItems[Column].Text : "";
            string tb = Column < b.SubItems.Count ? b.SubItems[Column].Text : "";
            int r = Column == 4 ? Version(ta, tb) : Text(ta, tb);
            return Ascending ? r : -r;
        }

        // 版本号：按 . 分段逐段比，段内数字按数值（1.2.10 > 1.2.9）
        public static int Version(string a, string b)
        {
            string[] x = a.Split('.');
            string[] y = b.Split('.');
            int n = Math.Max(x.Length, y.Length);
            for (int i = 0; i < n; i++)
            {
                int r = Text(i < x.Length ? x[i] : "0", i < y.Length ? y[i] : "0");
                if (r != 0) return r;
            }
            return 0;
        }

        // 自然序：连续数字段按数值比，其余按忽略大小写的文本比
        public static int Text(string a, string b)
        {
            if (a == null) a = "";
            if (b == null) b = "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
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
    }

    // 外部命令调用：统一按 GBK 解码输出，避免中文乱码
    internal static class Shell
    {
        [DllImport("kernel32.dll")]
        private static extern int GetOEMCP();

        private static Encoding _enc;

        // pnputil / dism 控制台输出使用系统 OEM 代码页（简体中文为 936），显式指定避免乱码与解析失败
        public static Encoding Enc
        {
            get
            {
                if (_enc == null)
                {
                    try { _enc = Encoding.GetEncoding(GetOEMCP()); }
                    catch { _enc = null; }
                    if (_enc == null)
                    {
                        try { _enc = Encoding.GetEncoding(936); }
                        catch { _enc = Encoding.Default; }
                    }
                }
                return _enc;
            }
        }

        public static int Run(string fileName, string arguments, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(fileName, arguments);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Enc;
            psi.StandardErrorEncoding = Enc;

            StringBuilder sb = new StringBuilder();
            using (Process p = new Process())
            {
                p.StartInfo = psi;
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) { lock (sb) sb.AppendLine(e.Data); }
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) { lock (sb) sb.AppendLine(e.Data); }
                };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                lock (sb) output = sb.ToString();
                return p.ExitCode;
            }
        }
    }

    // 驱动备份 / 恢复的核心逻辑
    internal static class DriverService
    {
        public static List<DriverInfo> List()
        {
            List<DriverInfo> list = new List<DriverInfo>();
            string outp;
            Shell.Run("pnputil.exe", "/enum-drivers", out outp);

            DriverInfo cur = null;
            string[] lines = outp.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    if (cur != null) { list.Add(cur); cur = null; }
                    continue;
                }
                int idx = line.IndexOf(':');
                int idxCn = line.IndexOf('：');
                if (idxCn >= 0 && (idx < 0 || idxCn < idx)) idx = idxCn;
                if (idx <= 0) continue;

                string key = line.Substring(0, idx).Trim();
                string val = line.Substring(idx + 1).Trim();

                if (IsKey(key, "Published Name", "发布名称", "已发布的名称", "已发布名称"))
                {
                    cur = new DriverInfo();
                    cur.Published = val;
                }
                else if (cur == null)
                {
                    continue;
                }
                else if (IsKey(key, "Original Name", "原始名称")) cur.Original = val;
                else if (IsKey(key, "Provider Name", "提供程序名称")) cur.Provider = val;
                else if (IsKey(key, "Class Name", "类名", "类名称")) cur.ClassName = val;
                else if (IsKey(key, "Driver Version", "驱动程序版本")) cur.Version = val;
            }
            if (cur != null) list.Add(cur);
            return list;
        }

        // 导出：返回生成的文件夹（勾选打包时返回 zip 路径）
        public static string Export(string parentDir, bool makeZip, Action<string> log)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string folderName = "驱动备份_" + SafeName(Environment.MachineName) + "_" + stamp;
            string target = Path.Combine(parentDir, folderName);
            Directory.CreateDirectory(target);
            log("备份目标：" + target);

            string outp;
            log("正在导出第三方驱动（pnputil /export-driver）…");
            int rc = Shell.Run("pnputil.exe", "/export-driver * \"" + target + "\"", out outp);
            AppendOutput(outp, log);
            int count = CountInf(target);

            if (count == 0)
            {
                log("pnputil 未导出任何驱动（退出码 " + rc + "），改用 DISM 方式重试…");
                rc = Shell.Run("dism.exe", "/online /export-driver /destination:\"" + target + "\"", out outp);
                AppendOutput(outp, log);
                count = CountInf(target);
            }

            if (count == 0)
                throw new Exception("未导出任何驱动包，请确认以管理员身份运行、且系统已安装第三方驱动。");

            WriteManifest(target, count, log);
            log("已导出 " + count + " 个驱动包到：" + target);

            if (!makeZip) return target;

            log("正在打包 ZIP…");
            string zip = target + ".zip";
            if (File.Exists(zip)) File.Delete(zip);
            ZipFile.CreateFromDirectory(target, zip, CompressionLevel.Optimal, false);
            log("压缩包已生成：" + zip);
            return zip;
        }

        // 导入：source 可以是备份文件夹、zip 包，或其中任意一个 .inf 文件
        public static void Restore(string source, Action<string> log, out int okCount, out int failCount)
        {
            okCount = 0;
            failCount = 0;

            string dir;
            if (Directory.Exists(source))
            {
                dir = source;
            }
            else if (File.Exists(source))
            {
                if (source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    string temp = Path.Combine(Path.GetTempPath(), "驱动恢复_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    log("正在解压备份包：" + source);
                    ZipFile.ExtractToDirectory(source, temp);
                    dir = temp;
                    log("已解压到临时目录：" + temp);
                }
                else
                {
                    dir = Path.GetDirectoryName(source);
                }
            }
            else
            {
                throw new Exception("路径不存在：" + source);
            }

            string[] infs = Directory.GetFiles(dir, "*.inf", SearchOption.AllDirectories);
            if (infs.Length == 0)
                throw new Exception("该位置没有找到 .inf 驱动文件，请选择驱动备份文件夹或备份包。");

            log("找到 " + infs.Length + " 个驱动包，开始逐个导入安装…");
            for (int i = 0; i < infs.Length; i++)
            {
                string inf = infs[i];
                string outp;
                int rc = Shell.Run("pnputil.exe", "/add-driver \"" + inf + "\" /install", out outp);
                bool ok = IsAddSuccess(outp, rc);
                if (ok) okCount++; else failCount++;

                log("[" + (i + 1) + "/" + infs.Length + "] " + Path.GetFileName(inf) + "  " + (ok ? "已安装" : "未安装"));
                if (!ok)
                {
                    string detail = outp.Trim();
                    if (detail.Length > 0) log("    " + detail.Replace("\r\n", "\n    "));
                }
            }
            log("导入结束：成功 " + okCount + " 个，未安装 " + failCount + " 个。");
        }

        private static bool IsKey(string key, params string[] names)
        {
            foreach (string n in names)
            {
                if (string.Equals(key, n, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static bool IsAddSuccess(string output, int exitCode)
        {
            if (exitCode != 0) return false;
            if (output.IndexOf("successfully added", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (output.IndexOf("已成功添加", StringComparison.Ordinal) >= 0) return true;
            if (output.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (output.IndexOf("未能", StringComparison.Ordinal) >= 0) return false;
            return true;
        }

        private static int CountInf(string dir)
        {
            try
            {
                return Directory.GetFiles(dir, "*.inf", SearchOption.AllDirectories).Length;
            }
            catch { return 0; }
        }

        private static void AppendOutput(string output, Action<string> log)
        {
            if (string.IsNullOrEmpty(output)) return;
            foreach (string line in output.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                if (line.Trim().Length > 0) log("    " + line.TrimEnd());
            }
        }

        private static void WriteManifest(string dir, int count, Action<string> log)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("驱动备份清单");
                sb.AppendLine("==============================");
                sb.AppendLine("备份时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("计算机名：" + Environment.MachineName);
                sb.AppendLine("操作系统：" + AppEnv.Describe());
                sb.AppendLine("驱动数量：" + count);
                sb.AppendLine("导出方式：pnputil /export-driver（失败时自动改用 DISM）");
                sb.AppendLine();
                sb.AppendLine("恢复方法：");
                sb.AppendLine("  1. 运行 驱动备份.exe，点“导入恢复”，选中本文件夹或备份包；");
                sb.AppendLine("  2. 或手动执行：pnputil /add-driver \"" + dir + "\\*.inf\" /subdirs /install");
                sb.AppendLine();
                sb.AppendLine("驱动列表：");
                List<DriverInfo> list = List();
                int n = 0;
                foreach (DriverInfo d in list)
                {
                    n++;
                    sb.AppendLine("  " + n.ToString().PadLeft(3) + ". " + d.Published + "  " + d.Original +
                                  "  " + d.Provider + "  " + d.ClassName + "  " + d.Version);
                }
                File.WriteAllText(Path.Combine(dir, "备份清单.txt"), sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                log("写入备份清单失败（不影响备份）：" + ex.Message);
            }
        }

        private static string SafeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "PC";
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }
    }

    internal sealed class MainForm : Form
    {
        private ListView _list;
        private RichTextBox _log;
        private Button _btnRefresh;
        private Button _btnExport;
        private Button _btnImport;
        private Button _btnOpen;
        private CheckBox _zipCheck;
        private Label _status;
        private Font _headFont;   // 表头自绘用粗体，缓存在字段里避免每次重绘新建 Font
        private ProgressBar _bar;
        private Label _countLabel;
        private string _lastFolder;
        private bool _busy;

        // 列头排序状态：-1 表示保持驱动枚举顺序
        private static readonly string[] BaseHeaders = { "发布名称", "原始名称", "提供程序", "类别", "版本" };
        private int _sortCol = -1;
        private bool _sortAsc = true;

        public MainForm()
        {
            BuildUi();
            Load += delegate
            {
                Log("程序启动：" + AppInfo.FullTitle + " · " + AppEnv.Describe());
                if (!AppEnv.IsAdmin())
                {
                    Log("警告：当前不是管理员权限，导出/导入驱动可能失败。");
                    Fusion.Dlg.Show(this, "当前未以管理员身份运行，导出和导入驱动需要管理员权限。\n请关闭后右键选择“以管理员身份运行”。",
                        AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                RefreshDrivers();
            };
        }

        private void BuildUi()
        {
            Text = AppInfo.FullTitle;
            Font = UiFont.Get(9f);
            _headFont = UiFont.Get(9f, FontStyle.Bold);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(980, 700);
            MinimumSize = new Size(820, 560);
            BackColor = UiColors.Canvas;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            // 顶部标题（统一页头）
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 74;
            header.BackColor = Fusion.Pal.Bg;
            header.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(UiColors.Divider))
                    e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };
            Controls.Add(header);

            Label title = new Label();
            title.Text = AppInfo.Name;   // 融合改造：版本号由外壳统一显示
            title.Font = UiFont.Get(15f, FontStyle.Bold);
            title.ForeColor = UiColors.TextDark;
            title.AutoSize = true;
            title.Location = new Point(20, 12);
            header.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "DriverVault   ·   第三方驱动导出备份与导入恢复 · " + AppEnv.Describe();
            sub.Font = UiFont.Get(9f);
            sub.ForeColor = UiColors.TextMuted;
            sub.AutoSize = true;
            sub.Location = new Point(20, 44);
            header.Controls.Add(sub);

            // 右侧状态胶囊：淡金底 + 深金色字（非管理员时改用危险色提示）
            Label admin = new Label();
            admin.Text = AppEnv.IsAdmin() ? "管理员权限" : "普通权限";
            admin.Font = UiFont.Get(9f, FontStyle.Bold);
            admin.ForeColor = AppEnv.IsAdmin() ? Fusion.Pal.PrimaryDeep : Fusion.Pal.Danger;
            admin.BackColor = Fusion.Pal.Sel;
            admin.AutoSize = false;
            admin.Size = new Size(96, 26);
            admin.TextAlign = ContentAlignment.MiddleCenter;
            admin.Location = new Point(ClientSize.Width - 116, 24);
            header.Controls.Add(admin);
            header.Resize += delegate { admin.Location = new Point(header.Width - admin.Width - 20, 24); };

            // 工具栏卡片：白底 + 圆角 10 + 1px 浅边，左右留白 18
            Panel barHost = new Panel();
            barHost.Dock = DockStyle.Top;
            barHost.Height = 12 + 56 + 12;
            barHost.BackColor = Fusion.Pal.Bg;
            barHost.Padding = new Padding(18, 12, 18, 12);
            Controls.Add(barHost);
            header.SendToBack(); // 停靠顺序按 z 序处理：标题区必须在最上方

            Panel bar = Card();
            bar.Dock = DockStyle.Fill;
            barHost.Controls.Add(bar);

            FlowLayoutPanel flow = new FlowLayoutPanel();
            flow.WrapContents = false;
            flow.AutoSize = false;
            flow.Location = new Point(10, 10);
            flow.Size = new Size(660, 36);
            bar.Controls.Add(flow);

            _btnRefresh = MakeButton("刷新驱动列表", false, 128);
            _btnExport = MakeButton("导出备份", true, 108);
            _btnImport = MakeButton("导入恢复", true, 108);
            _btnOpen = MakeButton("打开备份目录", false, 120);
            Button btnMgr = MakeButton("备份包管理", false, 120);
            _btnRefresh.Click += delegate { RefreshDrivers(); };
            _btnExport.Click += delegate { DoExport(); };
            _btnImport.Click += delegate { DoImport(); };
            _btnOpen.Click += delegate { OpenLast(); };
            btnMgr.Click += delegate { ManageBackups(); };
            flow.Controls.Add(_btnRefresh);
            flow.Controls.Add(_btnExport);
            flow.Controls.Add(_btnImport);
            flow.Controls.Add(_btnOpen);
            flow.Controls.Add(btnMgr);

            _zipCheck = new CheckBox();
            _zipCheck.Text = "导出后打包为 ZIP";
            _zipCheck.AutoSize = true;
            _zipCheck.ForeColor = UiColors.TextBody;
            _zipCheck.BackColor = Fusion.Pal.Card;
            _zipCheck.Font = UiFont.Get(9f);
            bar.Controls.Add(_zipCheck);
            // 贴卡片右内侧放置（不用 Anchor，卡片宽度布局完成后再定位更可靠）
            bar.Resize += delegate
            {
                _zipCheck.Location = new Point(Math.Max(0, bar.Width - _zipCheck.Width - 14),
                    Math.Max(0, (bar.Height - _zipCheck.Height) / 2));
            };

            // 主体：上「驱动表格卡片」、下「运行日志卡片」，卡片间距 12
            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            split.SplitterWidth = 12;
            split.BackColor = Fusion.Pal.Bg;          // 分隔条与页面底色一致，看起来就是卡片间距
            split.Panel1.BackColor = Fusion.Pal.Bg;
            split.Panel1.Padding = new Padding(18, 0, 18, 6);
            split.Panel2.BackColor = Fusion.Pal.Bg;
            split.Panel2.Padding = new Padding(18, 6, 18, 12);
            Controls.Add(split);
            split.BringToFront();

            // 驱动表格卡片（内边距 1px，表格贴满卡片）
            Panel cardList = Card();
            cardList.Dock = DockStyle.Fill;
            cardList.Padding = new Padding(1, 0, 1, 1);

            Label capList = new Label();
            capList.Text = "已安装的第三方驱动";
            capList.Font = UiFont.Get(9.5f, FontStyle.Bold);
            capList.ForeColor = UiColors.TextDark;
            capList.AutoSize = true;
            capList.BackColor = Color.Transparent;
            capList.Location = new Point(14, 12);

            _countLabel = new Label();
            _countLabel.Text = "";
            _countLabel.Font = UiFont.Get(9f);
            _countLabel.ForeColor = UiColors.TextMuted;
            _countLabel.AutoSize = true;
            _countLabel.BackColor = Color.Transparent;
            _countLabel.Location = new Point(166, 14);

            Panel capRow = new Panel();
            capRow.Dock = DockStyle.Top;
            capRow.Height = 40;
            capRow.Controls.Add(capList);
            capRow.Controls.Add(_countLabel);

            _list = new ListView();
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            _list.BorderStyle = BorderStyle.None;
            _list.Font = UiFont.Get(9f);
            _list.Dock = DockStyle.Fill;
            _list.Padding = new Padding(0);
            _list.BackColor = Fusion.Pal.Card;
            _list.ForeColor = Fusion.Pal.Text;
            _list.Columns.Add("发布名称", 110);
            _list.Columns.Add("原始名称", 230);
            _list.Columns.Add("提供程序", 190);
            _list.Columns.Add("类别", 170);
            _list.Columns.Add("版本", 200);
            // 列头排序：同一列再点一次切换升/降序
            _list.ColumnClick += delegate(object s, ColumnClickEventArgs e) { SortDrivers(e.Column); };
            split.Panel1.Controls.Add(cardList);
            cardList.Controls.Add(_list);
            cardList.Controls.Add(capRow);
            StyleList();

            // 运行日志卡片
            Panel cardLog = Card();
            cardLog.Dock = DockStyle.Fill;
            cardLog.Padding = new Padding(1, 0, 1, 1);

            Label capLog = new Label();
            capLog.Text = "运行日志";
            capLog.Font = UiFont.Get(9.5f, FontStyle.Bold);
            capLog.ForeColor = UiColors.TextDark;
            capLog.AutoSize = true;
            capLog.BackColor = Color.Transparent;
            capLog.Location = new Point(14, 12);

            Panel capRow2 = new Panel();
            capRow2.Dock = DockStyle.Top;
            capRow2.Height = 40;
            capRow2.Controls.Add(capLog);

            _log = new RichTextBox();
            _log.ReadOnly = true;
            _log.BorderStyle = BorderStyle.None;
            _log.BackColor = Fusion.Pal.Card;
            _log.ForeColor = UiColors.TextBody;
            _log.Font = UiFont.Get(9f);
            _log.Dock = DockStyle.Fill;
            _log.DetectUrls = false;
            split.Panel2.Controls.Add(cardLog);
            cardLog.Controls.Add(_log);
            cardLog.Controls.Add(capRow2);

            // 状态栏（页脚与页面底色一致，仅一条分隔线）
            Panel statusPanel = new Panel();
            statusPanel.Dock = DockStyle.Bottom;
            statusPanel.Height = 30;
            statusPanel.BackColor = Fusion.Pal.Bg;
            statusPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(UiColors.Divider))
                    e.Graphics.DrawLine(pen, 0, 0, statusPanel.Width, 0);
            };
            Controls.Add(statusPanel);

            _status = new Label();
            _status.Text = "就绪";
            _status.ForeColor = UiColors.TextMuted;
            _status.BackColor = Color.Transparent;
            _status.Font = UiFont.Get(9f);
            _status.AutoSize = true;
            _status.Location = new Point(20, 7);
            statusPanel.Controls.Add(_status);

            _bar = new ProgressBar();
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.Size = new Size(140, 8);
            _bar.Location = new Point(ClientSize.Width - 170, 11);
            _bar.Visible = false;
            statusPanel.Controls.Add(_bar);
            statusPanel.Resize += delegate
            {
                _bar.Location = new Point(Math.Max(0, statusPanel.Width - _bar.Width - 20), 11);
            };

            split.SplitterDistance = 330;
        }

        // 白圆角卡片：圆角 10 + 1px 浅边（与共享管家页一致）
        private static Panel Card()
        {
            Panel p = new Panel();
            p.BackColor = Fusion.Pal.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                Panel self = (Panel)s;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath gp = RoundRect(new Rectangle(0, 0, self.Width - 1, self.Height - 1), 10))
                {
                    using (SolidBrush b = new SolidBrush(self.BackColor)) e.Graphics.FillPath(b, gp);
                    using (Pen pen = new Pen(Fusion.Pal.Line)) e.Graphics.DrawPath(pen, gp);
                }
            };
            p.Resize += delegate { SetRoundRegion(p, 10); };
            SetRoundRegion(p, 10);
            return p;
        }

        // 圆角矩形路径：卡片描边与圆角裁剪共用
        private static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0)
            {
                p.AddRectangle(new Rectangle(r.X, r.Y, 1, 1));
                return p;
            }
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // 圆角裁剪：避免表格的直角盖住卡片圆角
        private static void SetRoundRegion(Control c, int radius)
        {
            if (c.Width <= 0 || c.Height <= 0) return;
            using (GraphicsPath p = RoundRect(new Rectangle(0, 0, c.Width, c.Height), radius))
            {
                Region old = c.Region;
                c.Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        // 表格外观：表头 CardAlt + 9F 粗体 Sub、行高 32、行分隔线 LineSoft、斑马纹 RowAlt、选中 Sel
        private void StyleList()
        {
            _list.OwnerDraw = true;
            _list.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                // 表头底色多铺 40px，避免最后一列表头右侧露出系统白底
                Rectangle fill = new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width + 40, e.Bounds.Height + 1);
                using (SolidBrush b = new SolidBrush(Fusion.Pal.CardAlt)) e.Graphics.FillRectangle(b, fill);
                using (Pen pen = new Pen(Fusion.Pal.LineSoft))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right + 40, e.Bounds.Bottom - 1);
                Rectangle tr = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 18), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, _headFont, tr, Fusion.Pal.Sub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            _list.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { };
            _list.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                bool sel = e.Item.Selected;
                Color bg = sel ? Fusion.Pal.Sel : (e.ItemIndex % 2 == 1 ? Fusion.Pal.RowAlt : Fusion.Pal.Card);
                using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
                using (Pen pen = new Pen(Fusion.Pal.LineSoft))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                Rectangle tr = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 18), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, _list.Font, tr, Fusion.Pal.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };

            // 用 1x32 的 SmallImageList 抬高行高（ListView 没有 RowHeight 属性）
            ImageList rows = new ImageList();
            rows.ImageSize = new Size(1, 32);
            _list.SmallImageList = rows;
            FitLastColumn();
        }

        // 最后一列吃满客户区，避免表头右侧留白
        private void FitLastColumn()
        {
            EventHandler fit = delegate
            {
                if (_list == null || _list.Columns.Count == 0) return;
                int used = 0;
                for (int i = 0; i < _list.Columns.Count - 1; i++) used += _list.Columns[i].Width;
                int rest = _list.ClientSize.Width - used - 1;
                if (rest < 60) rest = 60;
                if (_list.Columns[_list.Columns.Count - 1].Width != rest)
                    _list.Columns[_list.Columns.Count - 1].Width = rest;
            };
            fit(null, EventArgs.Empty);
            _list.SizeChanged += fit;
        }

        private Button MakeButton(string text, bool primary, int width)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(width, 36);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = primary ? UiColors.Primary : UiColors.BorderGray;
            b.BackColor = primary ? UiColors.Primary : Color.White;
            b.ForeColor = primary ? Color.White : UiColors.TextBody;
            b.Font = UiFont.Get(9f, primary ? FontStyle.Bold : FontStyle.Regular);
            b.Cursor = Cursors.Hand;
            b.Margin = new Padding(0, 0, 10, 0);
            b.UseVisualStyleBackColor = false;
            b.MouseEnter += delegate
            {
                if (!b.Enabled) return;
                b.BackColor = primary ? UiColors.PrimaryHover : Color.FromArgb(243, 244, 246);
            };
            b.MouseLeave += delegate
            {
                b.BackColor = primary ? UiColors.Primary : Color.White;
            };
            return b;
        }

        /// <summary>点击列头排序：同一列再点一次切换升/降序，表头文字后面补 ▲/▼</summary>
        private void SortDrivers(int col)
        {
            if (_list == null || col < 0 || col >= _list.Columns.Count) return;
            if (_sortCol == col) _sortAsc = !_sortAsc;
            else { _sortCol = col; _sortAsc = true; }

            DriverRowComparer cmp = new DriverRowComparer();
            cmp.Column = _sortCol;
            cmp.Ascending = _sortAsc;
            _list.BeginUpdate();
            _list.ListViewItemSorter = cmp;
            _list.Sort();
            _list.EndUpdate();
            UpdateHeaderArrows();
            Log("已按「" + BaseHeaders[_sortCol] + "」" + (_sortAsc ? "升序" : "降序") +
                "排列，共 " + _list.Items.Count + " 个驱动。");
        }

        private void UpdateHeaderArrows()
        {
            for (int i = 0; i < _list.Columns.Count && i < BaseHeaders.Length; i++)
                _list.Columns[i].Text = BaseHeaders[i] + (i == _sortCol ? (_sortAsc ? " ▲" : " ▼") : "");
        }

        private void Log(string message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(Log), message);
                return;
            }
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine;
            _log.AppendText(line);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        private void SetBusy(bool busy, string statusText)
        {
            if (InvokeRequired)
            {
                BeginInvoke((Action)delegate { SetBusy(busy, statusText); });
                return;
            }
            _busy = busy;
            _btnRefresh.Enabled = !busy;
            _btnExport.Enabled = !busy;
            _btnImport.Enabled = !busy;
            _btnOpen.Enabled = !busy;
            _bar.Visible = busy;
            _status.Text = statusText;
            Cursor = busy ? Cursors.AppStarting : Cursors.Default;
        }

        private void RefreshDrivers()
        {
            if (_busy) return;
            SetBusy(true, "正在读取已安装驱动…");
            Task.Factory.StartNew(delegate
            {
                try
                {
                    List<DriverInfo> drivers = DriverService.List();
                    BeginInvoke((Action)delegate
                    {
                        _list.BeginUpdate();
                        _list.Items.Clear();
                        foreach (DriverInfo d in drivers)
                        {
                            ListViewItem it = new ListViewItem(d.Published);
                            it.SubItems.Add(d.Original);
                            it.SubItems.Add(d.Provider);
                            it.SubItems.Add(d.ClassName);
                            it.SubItems.Add(d.Version);
                            _list.Items.Add(it);
                        }
                        _list.EndUpdate();
                        // 刷新后保持当前列头排序
                        if (_sortCol >= 0 && _list.ListViewItemSorter != null) _list.Sort();
                        _countLabel.Text = "共 " + drivers.Count + " 个";
                        SetBusy(false, "就绪");
                        Log("读取驱动列表完成：共 " + drivers.Count + " 个第三方驱动。");
                    });
                }
                catch (Exception ex)
                {
                    Log("读取驱动列表失败：" + ex.Message);
                    SetBusy(false, "就绪");
                }
            });
        }

        private void DoExport()
        {
            if (_busy) return;
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择备份保存位置（程序会在该位置自动新建一个带时间的备份文件夹）";
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string parent = dlg.SelectedPath;
                bool zip = _zipCheck.Checked;
                SetBusy(true, "正在导出驱动…");
                Log("开始导出驱动到：" + parent);
                string taskId = Fusion.OpsTask.Begin("导出驱动备份到 " + parent);

                Task.Factory.StartNew(delegate
                {
                    try
                    {
                        string result = DriverService.Export(parent, zip, Log);
                        _lastFolder = zip ? Path.GetDirectoryName(result) : result;
                        Fusion.OpsTask.End(taskId, true, result);
                        Fusion.OpsAudit.Write("驱动", "导出驱动备份", parent, true, result);
                        BeginInvoke((Action)delegate
                        {
                            SetBusy(false, "导出完成");
                            Fusion.Dlg.Show(this, "驱动备份完成。\n\n" + result, AppInfo.Name,
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                        });
                    }
                    catch (Exception ex)
                    {
                        Log("导出失败：" + ex.Message);
                        Fusion.OpsTask.End(taskId, false, ex.Message);
                        Fusion.OpsAudit.Write("驱动", "导出驱动备份", parent, false, ex.Message);
                        BeginInvoke((Action)delegate
                        {
                            SetBusy(false, "导出失败");
                            Fusion.Dlg.Show(this, "导出失败：\n" + ex.Message, AppInfo.Name,
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                        });
                    }
                });
            }
        }

        private void DoImport()
        {
            if (_busy) return;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择驱动备份包、.inf 文件，或直接粘贴备份文件夹路径";
                dlg.Filter = "驱动备份包 (*.zip)|*.zip|驱动信息文件 (*.inf)|*.inf|所有文件 (*.*)|*.*";
                dlg.CheckFileExists = false;
                dlg.ValidateNames = false;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string source = dlg.FileName;
                if (!Directory.Exists(source) && !File.Exists(source))
                {
                    Fusion.Dlg.Show(this, "路径不存在：\n" + source, AppInfo.Name,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                SetBusy(true, "正在导入驱动…");
                Log("开始导入驱动：" + source);
                string taskId = Fusion.OpsTask.Begin("导入驱动备份（" + Path.GetFileName(source) + "）");

                Task.Factory.StartNew(delegate
                {
                    try
                    {
                        int ok, fail;
                        DriverService.Restore(source, Log, out ok, out fail);
                        Fusion.OpsTask.End(taskId, fail == 0, "成功 " + ok + " 个，未安装 " + fail + " 个");
                        Fusion.OpsAudit.Write("驱动", "导入驱动备份", source, true, "成功 " + ok + "，未安装 " + fail);
                        BeginInvoke((Action)delegate
                        {
                            SetBusy(false, "导入完成");
                            Fusion.Dlg.Show(this, "驱动导入结束。\n\n成功安装：" + ok + " 个\n未安装：" + fail + " 个\n\n部分设备需重启后生效。",
                                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        });
                    }
                    catch (Exception ex)
                    {
                        Log("导入失败：" + ex.Message);
                        Fusion.OpsTask.End(taskId, false, ex.Message);
                        Fusion.OpsAudit.Write("驱动", "导入驱动备份", source, false, ex.Message);
                        BeginInvoke((Action)delegate
                        {
                            SetBusy(false, "导入失败");
                            Fusion.Dlg.Show(this, "导入失败：\n" + ex.Message, AppInfo.Name,
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                        });
                    }
                });
            }
        }

        // 备份包管理：列出本机与数据目录下的 驱动备份_* 文件夹 / ZIP，可勾选删除
        private void ManageBackups()
        {
            List<string> roots = new List<string>();
            roots.Add(Fusion.OpsEnv.ExeDir);
            roots.Add(Path.Combine(Fusion.OpsEnv.DataDir, "driverbackup"));
            if (!string.IsNullOrEmpty(_lastFolder) && Directory.Exists(_lastFolder))
            {
                roots.Add(_lastFolder);
                string parent = Path.GetDirectoryName(_lastFolder);
                if (!string.IsNullOrEmpty(parent)) roots.Add(parent);
            }

            List<string> packages = new List<string>();
            List<bool> isDir = new List<bool>();
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                try
                {
                    foreach (string d in Directory.GetDirectories(root, "驱动备份_*"))
                    {
                        if (roots.Contains(d)) continue;
                        if (packages.Contains(d)) continue;
                        packages.Add(d);
                        isDir.Add(true);
                    }
                }
                catch { }
                try
                {
                    foreach (string z in Directory.GetFiles(root, "驱动备份_*.zip"))
                    {
                        if (packages.Contains(z)) continue;
                        packages.Add(z);
                        isDir.Add(false);
                    }
                }
                catch { }
            }

            if (packages.Count == 0)
            {
                Fusion.Dlg.Show(this,
                    "没有找到可管理的驱动备份包。\r\n\r\n程序会在 data\\driverbackup、程序目录以及上次导出的位置查找「驱动备份_*」文件夹与 ZIP。",
                    "备份包管理", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            List<string[]> rows = new List<string[]>();
            long total = 0;
            for (int i = 0; i < packages.Count; i++)
            {
                long size = 0;
                DateTime time = DateTime.MinValue;
                try
                {
                    if (isDir[i]) { size = Fusion.OpsEnv.DirSize(packages[i]); time = Directory.GetLastWriteTime(packages[i]); }
                    else { size = new FileInfo(packages[i]).Length; time = File.GetLastWriteTime(packages[i]); }
                }
                catch { }
                total += size;
                rows.Add(new string[] {
                    Path.GetFileName(packages[i]),
                    isDir[i] ? "文件夹" : "ZIP 包",
                    Fusion.OpsEnv.SizeText(size),
                    time == DateTime.MinValue ? "" : time.ToString("yyyy-MM-dd HH:mm"),
                    Path.GetDirectoryName(packages[i])
                });
            }

            List<int> pick;
            using (Fusion.OpsPickForm f = new Fusion.OpsPickForm("备份包管理",
                "共 " + packages.Count + " 个备份包，合计 " + Fusion.OpsEnv.SizeText(total) + "；取消勾选要保留的备份后点「删除选中」",
                "删除选中",
                new string[] { "备份包", "类型", "大小", "时间", "所在目录" },
                new int[] { 240, 76, 90, 130, 240 }, rows))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                pick = f.CheckedIndexes;
            }

            if (Fusion.Dlg.Show(this, "确定删除选中的 " + pick.Count + " 个备份包吗？\r\n\r\n删除后不可恢复（建议先确认对应驱动已装好或另有备份）。",
                "删除备份包", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            int okn = 0;
            List<string> fails = new List<string>();
            foreach (int i in pick)
            {
                string target = packages[i];
                try
                {
                    if (isDir[i])
                    {
                        string err;
                        if (!Fusion.OpsEnv.SafeDeleteDir(target, out err)) throw new Exception(err);
                    }
                    else File.Delete(target);
                    okn++;
                    Fusion.OpsAudit.Write("驱动", "删除驱动备份包", Path.GetFileName(target), true, target);
                    Log("已删除备份包：" + target);
                }
                catch (Exception ex)
                {
                    fails.Add(Path.GetFileName(target) + "（" + ex.Message + "）");
                    Fusion.OpsAudit.Write("驱动", "删除驱动备份包", Path.GetFileName(target), false, ex.Message);
                }
            }

            string msg = "已删除 " + okn + " 个备份包。";
            if (fails.Count > 0) msg += "\r\n\r\n以下未能删除：\r\n· " + string.Join("\r\n· ", fails.ToArray());
            Fusion.Dlg.Show(this, msg, "备份包管理", MessageBoxButtons.OK,
                fails.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }


        private void OpenLast()
        {
            string target = _lastFolder;
            if (string.IsNullOrEmpty(target) || !Directory.Exists(target))
            {
                using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "选择要打开的备份文件夹";
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    target = dlg.SelectedPath;
                }
            }
            try { Process.Start("explorer.exe", "\"" + target + "\""); }
            catch (Exception ex) { Log("打开目录失败：" + ex.Message); }
        }
    }

    // 命令行模式：用于自动化与自检（驱动备份.exe list|export <目录> [--zip]|import <路径>）
    internal static class CommandLine
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        public static int Run(string[] args)
        {
            try { AttachConsole(-1); }
            catch { }

            StringBuilder buffer = new StringBuilder();
            Action<string> log = delegate(string m)
            {
                string line = DateTime.Now.ToString("HH:mm:ss") + "  " + m;
                buffer.AppendLine(line);
                try { Console.WriteLine(line); }
                catch { }
            };

            int code = 0;
            try
            {
                string cmd = args[0].ToLowerInvariant();
                if (cmd == "list")
                {
                    List<DriverInfo> list = DriverService.List();
                    log("共 " + list.Count + " 个第三方驱动：");
                    foreach (DriverInfo d in list)
                        log("  " + d.Published + "  " + d.Original + "  " + d.Provider + "  " + d.ClassName + "  " + d.Version);
                }
                else if (cmd == "export")
                {
                    if (args.Length < 2) throw new Exception("用法：驱动备份.exe export <保存目录> [--zip]");
                    bool zip = Array.IndexOf(args, "--zip") >= 0;
                    string result = DriverService.Export(args[1], zip, log);
                    log("导出结果：" + result);
                }
                else if (cmd == "import")
                {
                    if (args.Length < 2) throw new Exception("用法：驱动备份.exe import <备份文件夹或zip路径>");
                    int ok, fail;
                    DriverService.Restore(args[1], log, out ok, out fail);
                    log("导入结果：成功 " + ok + " 个，未安装 " + fail + " 个。");
                }
                else
                {
                    log("用法：");
                    log("  驱动备份.exe                    启动图形界面");
                    log("  驱动备份.exe list               列出第三方驱动");
                    log("  驱动备份.exe export <目录> [--zip]  导出备份");
                    log("  驱动备份.exe import <路径>      导入恢复");
                }
            }
            catch (Exception ex)
            {
                log("错误：" + ex.Message);
                code = 1;
            }

            try
            {
                string logFile = Path.Combine(Path.GetTempPath(), "驱动备份_命令行日志.txt");
                File.WriteAllText(logFile, buffer.ToString(), new UTF8Encoding(true));
                try { Console.WriteLine("日志文件：" + logFile); } catch { }
            }
            catch { }

            return code;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                Environment.ExitCode = CommandLine.Run(args);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
