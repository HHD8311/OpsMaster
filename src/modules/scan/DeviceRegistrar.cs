// 单页面：多品牌网络扫描仪「扫描到本机」地址簿直连注册
// 内嵌 IE11 内核驱动设备网页，按品牌档自动走完 地址簿→新建→SMB→填写→保存
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScanToPc
{
    internal static class Esc
    {
        public static string Js(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '\\' || c == '"' || c == '\'') sb.Append('\\');
                if (c == '\r') continue;
                if (c == '\n') { sb.Append("\\n"); continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }

    internal class RegPanel : UserControl
    {
        private WebBrowser wb;
        private RichTextBox log;
        private SplitContainer split;
        private Timer poll;
        private Timer delay;
        private int shown;
        private bool autoStart, injected, running;
        private string ip = "", entry = "", share = "", user = "", pass = "", brand = "generic", hostVal = "", devPass = "", devUser = "", devPass2 = "";
        public event Action<string> Finished;
        public Action<string> LogHook;

        public RegPanel()
        {
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Th.Bg;
            Padding = new Padding(14, 2, 14, 14);

            log = new RichTextBox();
            log.Dock = DockStyle.Fill;
            log.ReadOnly = true;
            log.BackColor = Th.BgDeep;
            log.ForeColor = Th.LogText;
            log.BorderStyle = BorderStyle.None;
            log.Font = new Font("Consolas", 9.5F);
            log.ScrollBars = RichTextBoxScrollBars.Vertical;

            wb = new WebBrowser();
            wb.Dock = DockStyle.Fill;
            wb.ScriptErrorsSuppressed = true;
            wb.DocumentCompleted += OnDoc;
            try
            {
                wb.DocumentText = "<html><body style=\"margin:0;background:#ffffff;color:#6B7280;font-family:'Microsoft YaHei UI',sans-serif;font-size:13px;padding:28px;line-height:1.9\">" +
                    "这里会显示设备网页的自动操作画面。<br/>" +
                    "填好上方参数后点 <b style=\"color:#2F6BFF\">一键注册到设备</b>，程序会自动打开设备网页、进入地址簿、新建 SMB 目的地并提交。<br/>" +
                    "下方“操作日志”区域是每一步的执行记录。</body></html>";
            }
            catch { }

            CardPanel cWeb = new CardPanel();
            cWeb.Title = "设备网页";
            cWeb.TitleHint = "自动操作画面";
            cWeb.Dock = DockStyle.Fill;
            cWeb.Padding = new Padding(12, 44, 12, 12);
            cWeb.Controls.Add(wb);

            CardPanel cLog = new CardPanel();
            cLog.Title = "操作日志";
            cLog.Dock = DockStyle.Fill;
            cLog.Padding = new Padding(14, 40, 10, 10);
            cLog.Controls.Add(log);

            split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.Orientation = Orientation.Horizontal;
            split.FixedPanel = FixedPanel.Panel2;
            split.Panel2MinSize = 150;
            split.SplitterWidth = 12;
            split.BackColor = Th.Bg;
            split.Panel1.BackColor = Th.Bg;
            split.Panel2.BackColor = Th.Bg;
            split.Panel1.Controls.Add(cWeb);
            split.Panel2.Controls.Add(cLog);

            Controls.Add(split);

            poll = new Timer();
            poll.Interval = 1000;
            poll.Tick += delegate { OnPoll(); };

            delay = new Timer();
            delay.Interval = 1500;
            delay.Tick += delegate { delay.Stop(); Inject(); };

            Load += delegate { try { split.SplitterDistance = Math.Max(200, split.Height - 190); } catch { } };

            Log("准备就绪。");
            int ie = IeMajor();
            if (ie > 0 && ie < 11)
                Log("提示：本机 IE 内核为 " + ie + "，设备网页可能显示不全，建议把 IE 升级到 11。");
        }

        /// <summary>读本机 IE 内核大版本（Win8 自带 IE10，Win8.1/10/11 自带 IE11，不同版本要用不同的内核模式值）</summary>
        public static int IeMajor()
        {
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32))
                using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Internet Explorer"))
                {
                    if (k != null)
                    {
                        string v = k.GetValue("svcVersion") as string;
                        if (string.IsNullOrEmpty(v)) v = k.GetValue("Version") as string;
                        if (!string.IsNullOrEmpty(v))
                        {
                            int dot = v.IndexOf('.');
                            int n;
                            if (int.TryParse(dot > 0 ? v.Substring(0, dot) : v, out n)) return n;
                        }
                    }
                }
            }
            catch { }
            return 0;
        }

        /// <summary>按本机 IE 版本写入网页内核模式（IE11→11001，IE10→10001；Win8 起 IE 至少为 10）</summary>
        public static void ForceIe11()
        {
            try
            {
                int ie = IeMajor();
                int val = 0;
                if (ie >= 11) val = 11001;
                else if (ie == 10) val = 10001;
                if (val == 0) return;
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Internet Explorer\Main\FeatureControl\FEATURE_BROWSER_EMULATION"))
                {
                    k.SetValue(Process.GetCurrentProcess().ProcessName + ".exe", val, RegistryValueKind.DWord);
                }
            }
            catch { }
        }
        public void Log(string s)
        {
            log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + s + Environment.NewLine);
            if (LogHook != null) { try { LogHook(DateTime.Now.ToString("HH:mm:ss") + "  " + s); } catch { } }
            log.ScrollToCaret();
        }

        private string Url(string key)
        {
            if (key == "km") return "http://" + ip + "/wcd/index.html";
            return "http://" + ip + "/";
        }

        public void Open(string devIp, string key)
        {
            ip = devIp; brand = key;
            autoStart = false; injected = false; running = false; shown = 0;
            Log("打开设备网页: " + Url(key));
            wb.Navigate(Url(key));
        }

        public void Begin(string devIp, string name, string shareName, string userName, string pwd, string key, string host, string devPassword, string devAccount)
        {
            ip = devIp; entry = name; share = shareName; user = userName; pass = pwd; brand = key; hostVal = host;
            devPass = devPassword == null ? "" : devPassword;
            devUser = string.IsNullOrEmpty(devAccount) ? "admin" : devAccount;
            devPass2 = key == "canon" ? "1234567" : "";
            autoStart = true; injected = false; running = false; shown = 0;
            Log("开始注册：名称=" + name + "  主机=" + host + "  共享=" + shareName + "  账号=" + userName + "  品牌档=" + key);
            wb.Navigate(Url(key));
        }

        private void OnDoc(object sender, WebBrowserDocumentCompletedEventArgs e)
        {
            if (e.Url == null) return;
            string u = e.Url.ToString();
            if (u.IndexOf("about:blank") >= 0) return;
            if (!autoStart || injected) return;
            if (!u.Contains(ip)) return;
            injected = true;
            delay.Start();
        }

        private static string EngineJs()
        {
            try
            {
                Assembly a = Assembly.GetExecutingAssembly();
                using (Stream s = a.GetManifestResourceStream("engine.js"))
                {
                    if (s == null) return null;
                    using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                        return r.ReadToEnd();
                }
            }
            catch (Exception ex) { return "__ENGINE_ERR__" + ex.Message; }
        }

        private void Inject()
        {
            string js = EngineJs();
            if (string.IsNullOrEmpty(js) || js.StartsWith("__ENGINE_ERR__"))
            {
                Log("内置引擎缺失，无法自动填写。");
                return;
            }
            try
            {
                wb.Document.InvokeScript("eval", new object[] { js });
                string cfg = "{\"brand\":\"" + brand + "\",\"name\":\"" + Esc.Js(entry) +
                    "\",\"host\":\"" + Esc.Js(hostVal) +
                    "\",\"path\":\"" + Esc.Js(share) +
                    "\",\"user\":\"" + Esc.Js(user) +
                    "\",\"pass\":\"" + Esc.Js(pass) +
                    "\",\"devpass\":\"" + Esc.Js(devPass) +
                    "\",\"devuser\":\"" + Esc.Js(devUser) + "\",\"devpass2\":\"" + Esc.Js(devPass2) + "\"}";
                object r = wb.Document.InvokeScript("eval", new object[] { "window.__REG.run(" + cfg + ")" });
                Log("引擎已启动(" + (r == null ? "?" : r.ToString()) + ")，正在自动操作页面…");
                running = true;
                poll.Start();
            }
            catch (Exception ex)
            {
                Log("注入失败: " + ex.Message);
            }
        }

        public static string LocalIp()
        {
            // 先挑真正能用的内网地址（跳过 169.254.* 这类没连网的自动地址）
            try
            {
                System.Net.IPHostEntry h = System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName());
                string fallback = null;
                foreach (System.Net.IPAddress a in h.AddressList)
                {
                    if (a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
                        System.Net.IPAddress.IsLoopback(a)) continue;
                    string s = a.ToString();
                    if (s.StartsWith("169.254.")) { if (fallback == null) fallback = s; continue; }
                    return s;
                }
                if (fallback != null) return fallback;
            }
            catch { }
            try
            {
                foreach (System.Net.NetworkInformation.NetworkInterface ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    foreach (System.Net.NetworkInformation.UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        string s = ua.Address.ToString();
                        if (s.StartsWith("169.254.") || System.Net.IPAddress.IsLoopback(ua.Address)) continue;
                        return s;
                    }
                }
            }
            catch { }
            return "127.0.0.1";
        }

        private void OnPoll()
        {
            if (!running) return;
            string rep = "";
            string dn = "";
            try
            {
                object o = wb.Document.InvokeScript("eval", new object[] { "window.__REG?window.__REG.report():''" });
                rep = o == null ? "" : o.ToString();
                object d = wb.Document.InvokeScript("eval", new object[] { "window.__REG?window.__REG.done():'gone'" });
                dn = d == null ? "" : d.ToString();
            }
            catch
            {
                poll.Stop(); running = false;
                Log("与页面断开（可能跳转了），停止跟踪。");
                if (Finished != null) Finished("lost");
                return;
            }
            if (rep != null)
            {
                string[] lines = rep.Split('\n');
                for (int i = shown; i < lines.Length; i++)
                    if (lines[i].Trim().Length > 0) Log(lines[i]);
                shown = lines.Length;
            }
            if (dn == "ok" || dn == "fail")
            {
                poll.Stop();
                running = false;
                if (dn == "ok")
                {
                    Log("=== 完成。请到设备面板：扫描 → 地址簿，确认能看到该条目 ===");
                }
                else
                {
                    Log("=== 未完成。网页已停在上一步，可人工补点后重试 ===");
                }
                if (Finished != null) Finished(dn);
            }
        }
    }

    /// <summary>按屏幕工作区收敛窗口尺寸：小屏（如 1366×768 笔记本）上不再超出屏幕</summary>
    internal static class FormFit
    {
        public static Size Of(int w, int h)
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int maxW = wa.Width - 40;
            int maxH = wa.Height - 60;
            if (w > maxW) w = maxW;
            if (h > maxH) h = maxH;
            if (w < 1000) w = 1000;
            if (h < 640) h = 640;
            return new Size(w, h);
        }
    }

    internal class RegHostForm : Form
    {
        public RegPanel Panel;
        private string hostIp;
        public RegHostForm(string ip, string name, string share, string user, string pass, string brand, bool auto, string logFile, bool useName, string devPass, string devUser)
        {
            RegPanel.ForceIe11();
            bool cross; string lip;
            hostIp = HostPick.For(ip, useName, out cross, out lip);
            Text = "扫描搭档 — 地址簿直连注册";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Size win = FormFit.Of(1180, 860);
            Width = win.Width;
            Height = win.Height;
            MinimumSize = win;
            StartPosition = FormStartPosition.CenterScreen;
            Panel = new RegPanel();
            if (!string.IsNullOrEmpty(logFile)) Panel.LogHook = delegate(string s) { try { File.AppendAllText(logFile, s + Environment.NewLine, Encoding.UTF8); } catch { } };
            Panel.Dock = DockStyle.Fill;
            Controls.Add(Panel);
            if (auto)
            {
                Panel.Begin(ip, name, share, user, pass, brand, hostIp, devPass, devUser);
                Timer guard = new Timer();
                guard.Interval = 110000;
                guard.Tick += delegate { guard.Stop(); Close(); };
                guard.Start();
                Panel.Finished += delegate(string r)
                {
                    Timer t = new Timer();
                    t.Interval = 2500;
                    t.Tick += delegate { t.Stop(); Close(); };
                    t.Start();
                };
            }
            else Panel.Open(ip, brand);
        }
    }

    /// <summary>路由 / 网段判断：决定地址簿里“主机地址”填电脑名称还是本机 IP（保证跨网段也能连上）</summary>
    internal static class NetRoute
    {
        /// <summary>本机去往 targetIp 实际会走的那块网卡的 IPv4 地址（UDP connect 只是选路，不发任何包）</summary>
        public static string LocalIpFor(string targetIp)
        {
            try
            {
                System.Net.IPAddress t;
                if (!System.Net.IPAddress.TryParse(targetIp == null ? "" : targetIp.Trim(), out t)) return null;
                using (System.Net.Sockets.Socket s = new System.Net.Sockets.Socket(
                    System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp))
                {
                    s.Connect(new System.Net.IPEndPoint(t, 80));
                    System.Net.IPEndPoint ep = s.LocalEndPoint as System.Net.IPEndPoint;
                    if (ep != null && !System.Net.IPAddress.IsLoopback(ep.Address)) return ep.Address.ToString();
                }
            }
            catch { }
            return null;
        }

        /// <summary>本机该 IP 所在网卡的 IPv4 子网掩码（int 形式；找不到返回 -1）</summary>
        public static int MaskFor(string localIp)
        {
            try
            {
                System.Net.IPAddress ip;
                if (!System.Net.IPAddress.TryParse(localIp, out ip)) return -1;
                foreach (System.Net.NetworkInformation.NetworkInterface ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    foreach (System.Net.NetworkInformation.UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        if (!ua.Address.Equals(ip)) continue;
                        byte[] m = ua.IPv4Mask == null ? null : ua.IPv4Mask.GetAddressBytes();
                        if (m == null || m.Length != 4) continue;
                        return (m[0] << 24) | (m[1] << 16) | (m[2] << 8) | m[3];
                    }
                }
            }
            catch { }
            return -1;
        }

        static bool TryIp(string s, out uint v)
        {
            v = 0;
            System.Net.IPAddress a;
            if (!System.Net.IPAddress.TryParse(s == null ? "" : s.Trim(), out a)) return false;
            if (a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
            byte[] b = a.GetAddressBytes();
            v = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
            return true;
        }

        /// <summary>本机 IP 与对方 IP 是否在同一网段（按本机网卡掩码算；掩码拿不到按 /24；判断不了当同网段）</summary>
        public static bool SameSubnet(string localIp, string otherIp)
        {
            uint a, b;
            if (!TryIp(localIp, out a) || !TryIp(otherIp, out b)) return true;
            int mask = MaskFor(localIp);
            if (mask < 0) mask = unchecked((int)0xFFFFFF00);
            return (a & (uint)mask) == (b & (uint)mask);
        }
    }

    internal static class HostPick
    {
        /// <summary>
        /// 给设备填的“主机地址”：同网段 → 按勾选（电脑名称 / 本机 IP）；
        /// 不同网段 → 强制本机 IP（电脑名称靠 NetBIOS 广播解析，跨网段解析不到，只有 IP 一定能通）。
        /// </summary>
        public static string For(string devIp, bool wantName, out bool crossSubnet, out string localIp)
        {
            localIp = NetRoute.LocalIpFor(devIp);
            if (string.IsNullOrEmpty(localIp)) localIp = RegPanel.LocalIp();
            crossSubnet = !NetRoute.SameSubnet(localIp, devIp);
            if (crossSubnet) return localIp;
            return wantName ? Environment.MachineName : localIp;
        }
    }

    internal class MainForm : Form
    {
        private InputBox txtIp, txtName, txtShare, txtUser, txtPass, txtDevPass, txtDevUser;
        private FlatBtn btnBrand, btnPickIp;
        private ContextMenuStrip printerMenu;
        private ContextMenuStrip brandMenu;
        private string brandSel = "自动识别";
        private Label lblState, lblTip, lblDevNote;
        private CheckBox chkHostName;
        private RegPanel panel;
        private CardPanel header, card1, card2, card3;
        private const int M = 18;
        private const int CardY = 116;
        private const int CardH = 320;
        private const int Card1W = 318;
        private const int Card2W = 452;

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr h, string sub, string id);

        private static Label Lbl(string t, int x, int y)
        {
            Label l = new Label();
            l.Text = t; l.AutoSize = true;
            l.Location = new Point(x, y);
            l.ForeColor = Th.TextSub;
            l.BackColor = Color.Transparent;
            l.Font = new Font("Microsoft YaHei", 9F);
            return l;
        }

        private static Label Note(string t, int x, int y, int w, int h)
        {
            Label l = new Label();
            l.Text = t;
            l.AutoSize = false;
            l.Bounds = new Rectangle(x, y, w, h);
            l.ForeColor = Th.TextSub;
            l.BackColor = Color.Transparent;
            l.Font = new Font("Microsoft YaHei", 9F);
            return l;
        }

        public MainForm()
        {
            RegPanel.ForceIe11();
            AutoScaleMode = AutoScaleMode.None;
            Text = "扫描搭档";
            Size win = FormFit.Of(1220, 900);
            ClientSize = win;
            MinimumSize = win;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Th.Bg;
            Font = new Font("Microsoft YaHei", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = CardY + CardH + 54;
            top.BackColor = Th.Bg;

            /* ---------- 顶部标题卡 ---------- */
            header = new CardPanel();
            header.Radius = 0;
            header.Fill = Th.Bg;          // 统一页头：砂米底、无卡片框
            header.Border = Th.Bg;
            header.BackColor = Th.Bg;
            header.Bounds = new Rectangle(M, 12, ClientSize.Width - M * 2, 68);
            header.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            top.Controls.Add(header);

            Label title = new Label();
            title.Text = "扫描搭档";
            title.Font = new Font("Microsoft YaHei", 15F, FontStyle.Bold);
            title.AutoSize = true;
            title.Location = new Point(24, 8);
            title.BackColor = Color.Transparent;
            title.ForeColor = Th.TextMain;
            header.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "ScanMate   ·   扫描仪「扫描到本机」一键注册  ·  支持 柯美 / 理光 / 佳能 / 兄弟 / 京瓷 / 施乐 / 惠普 / 爱普生 / 夏普 / 东芝";
            sub.AutoSize = true;
            sub.Location = new Point(26, 38);
            sub.BackColor = Color.Transparent;
            sub.ForeColor = Th.TextSub;
            sub.Font = new Font("Microsoft YaHei", 9F);
            header.Controls.Add(sub);

            header.ExtraPaint = delegate(Graphics g)
            {
                string pt = "本机 IP  " + RegPanel.LocalIp() + "  ·  " + Environment.MachineName;
                Font pf = new Font("Microsoft YaHei", 9F);
                Size psz = TextRenderer.MeasureText(pt, pf);
                int pw = psz.Width + 44, ph = 36;
                Rectangle pr = new Rectangle(header.Width - pw - 24, (header.Height - ph) / 2, pw, ph);
                using (GraphicsPath gp = Th.Round(pr, 0))
                {
                    using (SolidBrush b = new SolidBrush(Th.Card)) g.FillPath(b, gp);
                    using (Pen pen = new Pen(Th.Line)) g.DrawPath(pen, gp);
                }
                TextRenderer.DrawText(g, pt, pf, pr, Th.TextSub,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            /* ---------- 卡片 ① 设备连接 ---------- */
            card1 = new CardPanel();
            card1.Title = "① 设备连接";
            card1.Bounds = new Rectangle(M, CardY, Card1W, CardH);
            top.Controls.Add(card1);

            card1.Controls.Add(Lbl("设备 IP", 20, 52));
            txtIp = new InputBox("", 196, 36);
            txtIp.Location = new Point(20, 74);
            card1.Controls.Add(txtIp);

            btnPickIp = new FlatBtn("选择 ▾");
            btnPickIp.Bounds = new Rectangle(224, 74, 74, 36);
            btnPickIp.Fill = Th.Card; btnPickIp.Border = Th.Line; btnPickIp.TextColor = Th.TextMain;
            btnPickIp.Font = new Font("Microsoft YaHei", 9.5F);
            btnPickIp.Click += delegate { ShowPrinterMenu(); };
            card1.Controls.Add(btnPickIp);

            card1.Controls.Add(Lbl("品牌", 20, 130));
            btnBrand = new FlatBtn("  自动识别");
            btnBrand.LeftAlign = true; btnBrand.HasArrow = true;
            btnBrand.Bounds = new Rectangle(20, 152, 160, 34);
            btnBrand.Fill = Th.Input; btnBrand.Border = Th.Line; btnBrand.TextColor = Th.TextMain;
            btnBrand.Font = new Font("Microsoft YaHei", 9.5F);
            btnBrand.Click += delegate { ShowBrandMenu(); };
            card1.Controls.Add(btnBrand);

            brandMenu = new ContextMenuStrip();
            brandMenu.BackColor = Th.Card;
            brandMenu.ForeColor = Th.TextMain;
            brandMenu.Font = new Font("Microsoft YaHei", 9.5F);
            brandMenu.ShowImageMargin = false;
            brandMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColorTable());
            brandMenu.ItemClicked += delegate(object s, ToolStripItemClickedEventArgs e)
            {
                SetBrand(e.ClickedItem.Text);
                ApplyDevDefault();
            };
            string[] brands = new string[] { "自动识别", "柯尼卡美能达", "理光", "佳能", "兄弟", "京瓷", "施乐", "惠普", "爱普生", "夏普", "东芝", "通用" };
            for (int i = 0; i < brands.Length; i++)
            {
                ToolStripMenuItem mi = new ToolStripMenuItem(brands[i]);
                mi.ForeColor = Th.TextMain;
                mi.Padding = new Padding(4, 3, 12, 3);
                brandMenu.Items.Add(mi);
            }
            FlatBtn bDetect = new FlatBtn("检测品牌");
            bDetect.Bounds = new Rectangle(190, 152, 108, 34);
            bDetect.Fill = Th.Card; bDetect.Border = Th.Line; bDetect.TextColor = Th.TextMain;
            bDetect.Font = new Font("Microsoft YaHei", 9.5F);
            bDetect.Click += delegate { Detect(); };
            card1.Controls.Add(bDetect);

            lblState = Note("品牌识别结果会显示在这里", 20, 204, 278, 76);
            card1.Controls.Add(lblState);

            /* ---------- 卡片 ② 扫描目的地 ---------- */
            card2 = new CardPanel();
            card2.Title = "② 扫描目的地";
            card2.TitleHint = "本机共享";
            card2.Bounds = new Rectangle(M + Card1W + 16, CardY, Card2W, CardH);
            top.Controls.Add(card2);

            card2.Controls.Add(Lbl("使用者名称", 20, 52));
            txtName = new InputBox("", 200, 36);
            txtName.Location = new Point(20, 74);
            card2.Controls.Add(txtName);

            card2.Controls.Add(Lbl("共享文件夹名", 232, 52));
            txtShare = new InputBox("Scan", 200, 36);
            txtShare.Location = new Point(232, 74);
            card2.Controls.Add(txtShare);

            card2.Controls.Add(Lbl("账号", 20, 132));
            txtUser = new InputBox("", 200, 36);
            txtUser.Location = new Point(20, 154);
            card2.Controls.Add(txtUser);

            card2.Controls.Add(Lbl("密码", 232, 132));
            txtPass = new InputBox("", 200, 36);
            txtPass.Password = true;
            txtPass.Location = new Point(232, 154);
            card2.Controls.Add(txtPass);

            FlatBtn bUser = new FlatBtn("用户管理");
            bUser.Bounds = new Rectangle(20, 212, 114, 34);
            bUser.Fill = Th.Card; bUser.Border = Th.Line; bUser.TextColor = Th.TextMain;
            bUser.Font = new Font("Microsoft YaHei", 9.5F);
            bUser.Click += delegate { OpenUserManager(); };
            card2.Controls.Add(bUser);

            FlatBtn bOneKey = new FlatBtn("一键建共享");
            bOneKey.Bounds = new Rectangle(146, 212, 150, 34);
            bOneKey.Fill = Th.Primary; bOneKey.Border = Th.Primary; bOneKey.TextColor = Th.TextMain;
            bOneKey.Font = new Font("Microsoft YaHei", 9.5F, FontStyle.Bold);
            bOneKey.Click += delegate { OneClickCreateShare(); };
            card2.Controls.Add(bOneKey);

            // 一键卸载：删除 Scan 共享 + STC 账号 + 防火墙规则，可选连扫描文件夹一起删
            FlatBtn bUninstall = new FlatBtn("卸载配置");
            bUninstall.Bounds = new Rectangle(306, 212, 120, 34);
            bUninstall.Fill = Th.Card; bUninstall.Border = Th.Line; bUninstall.TextColor = Th.Danger;
            bUninstall.Font = new Font("Microsoft YaHei", 9.5F);
            bUninstall.Click += delegate { UninstallFlow(); };
            card2.Controls.Add(bUninstall);

            card2.Controls.Add(Note("一键建：共享 Scan → 本机「扫描文件夹」＋ 账号 STC，建好自动回填", 20, 258, 412, 20));

            chkHostName = new CheckBox();
            chkHostName.Text = "主机地址填电脑名称（勾“输入主机名称时设置为ON”）";
            chkHostName.AutoSize = true;
            chkHostName.Checked = true;
            chkHostName.Location = new Point(20, 284);
            chkHostName.ForeColor = Th.TextMain;
            chkHostName.BackColor = Color.Transparent;
            chkHostName.Font = new Font("Microsoft YaHei", 9F);
            card2.Controls.Add(chkHostName);

            /* ---------- 卡片 ③ 设备管理员 ---------- */
            card3 = new CardPanel();
            card3.Title = "③ 设备管理员";
            card3.TitleHint = "可选，需权限的机型才填";
            card3.Bounds = new Rectangle(M + Card1W + Card2W + 32, CardY, 382, CardH);
            card3.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            top.Controls.Add(card3);

            card3.Controls.Add(Note("选品牌自动填入出厂默认值；改过密码请手填。", 20, 52, 330, 22));

            card3.Controls.Add(Lbl("账号", 20, 100));
            txtDevUser = new InputBox("admin", 150, 36);
            txtDevUser.Location = new Point(20, 122);
            card3.Controls.Add(txtDevUser);

            card3.Controls.Add(Lbl("密码", 186, 100));
            txtDevPass = new InputBox("", 150, 36);
            txtDevPass.Password = true;
            txtDevPass.Location = new Point(186, 122);
            card3.Controls.Add(txtDevPass);

            lblDevNote = Note("常用默认值\n理光  admin / 空密码　　佳能  administrator / 7654321\n施乐  11111 / x-admin　　京瓷  Admin / Admin\n东芝  Admin / 123456", 20, 178, 244, 150);
            card3.Controls.Add(lblDevNote);

            /* ---------- 操作按钮行 ---------- */
            FlatBtn bGo = new FlatBtn("一键注册到设备");
            bGo.Bounds = new Rectangle(M, CardY + CardH + 16, 190, 42);
            bGo.Fill = Th.Primary; bGo.Border = Th.Primary; bGo.TextColor = Th.TextMain;
            bGo.Font = new Font("Microsoft YaHei", 10.5F, FontStyle.Bold);
            bGo.Click += delegate { Go(); };
            top.Controls.Add(bGo);

            FlatBtn bOpen = new FlatBtn("打开设备网页");
            bOpen.Bounds = new Rectangle(M + 206, CardY + CardH + 19, 142, 36);
            bOpen.Click += delegate
            {
                string ipv = txtIp.Text.Trim();
                if (ipv.Length == 0) { UiMsg.Show(this, "请先填设备 IP。", "提示"); return; }
                // 品牌还是“自动识别”时直接按通用地址打开，别再等一次网络探测
                panel.Open(ipv, brandSel == "自动识别" ? "generic" : BrandKey());
            };
            top.Controls.Add(bOpen);

            FlatBtn bCopy = new FlatBtn("复制填写参数");
            bCopy.Bounds = new Rectangle(M + 362, CardY + CardH + 19, 142, 36);
            bCopy.Click += delegate
            {
                bool cross; string lip;
                string copyHost = HostPick.For(txtIp.Text.Trim(), chkHostName.Checked, out cross, out lip);
                string s = "名称: " + txtName.Text.Trim() + Environment.NewLine +
                           "主机地址: " + copyHost + Environment.NewLine +
                           "文件路径: " + txtShare.Text.Trim() + Environment.NewLine +
                           "用户ID: " + txtUser.Text.Trim() + Environment.NewLine +
                           "密码: " + txtPass.Text;
                try { Clipboard.SetText(s); lblTip.Text = "参数已复制到剪贴板"; }
                catch { UiMsg.Show(this, s, "参数"); }
            };
            top.Controls.Add(bCopy);

            lblTip = Note("需要管理员权限的机型：填好“设备管理员”后直接点“一键注册”，程序会自动登录一次再注册。", M + 524, CardY + CardH + 26, 640, 24);
            top.Controls.Add(lblTip);

            panel = new RegPanel();
            panel.Dock = DockStyle.Fill;

            Controls.Add(panel);
            Controls.Add(top);

            header.Resize += delegate { header.Invalidate(); };
            Action relayout = delegate
            {
                int cw = ClientSize.Width - M * 2;
                header.Width = cw;
                int w3 = cw - Card1W - Card2W - 32;
                card3.Width = Math.Max(260, w3);
                header.Invalidate();
            };
            this.Resize += delegate { relayout(); };
            this.Load += delegate { relayout(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int v = 0; DwmSetWindowAttribute(Handle, 20, ref v, 4); } catch { }
        }

        private void ShowPrinterMenu()
        {
            lblState.Text = "正在读取本机已安装打印机…";
            List<InstalledPrinter> list = InstalledPrinters.Load();
            if (printerMenu != null) { try { printerMenu.Dispose(); } catch { } }
            printerMenu = new ContextMenuStrip();
            printerMenu.BackColor = Th.Card;
            printerMenu.ForeColor = Th.TextMain;
            printerMenu.Font = new Font("Microsoft YaHei", 9.5F);
            printerMenu.ShowImageMargin = false;
            printerMenu.Renderer = new ToolStripProfessionalRenderer(new MenuColorTable());
            if (list.Count == 0)
            {
                ToolStripMenuItem none = new ToolStripMenuItem("未发现带 IP 的已安装打印机，请手动输入 IP");
                none.ForeColor = Th.TextSub;
                none.Enabled = false;
                printerMenu.Items.Add(none);
                lblState.Text = "未发现带 IP 的打印机，可直接手动输入 IP";
            }
            else
            {
                for (int i = 0; i < list.Count; i++)
                {
                    InstalledPrinter pr = list[i];
                    ToolStripMenuItem mi = new ToolStripMenuItem(pr.Name + "   —   " + pr.Ip + (pr.IsDefault ? "   （默认）" : ""));
                    mi.ForeColor = Th.TextMain;
                    mi.Padding = new Padding(4, 3, 12, 3);
                    mi.Tag = pr;
                    printerMenu.Items.Add(mi);
                }
                printerMenu.ItemClicked += delegate(object s, ToolStripItemClickedEventArgs e)
                {
                    InstalledPrinter pr = e.ClickedItem.Tag as InstalledPrinter;
                    if (pr == null) return;
                    txtIp.Text = pr.Ip;
                    lblState.Text = "已选打印机：" + pr.Name + "（" + pr.Ip + "）\r\n如品牌为自动识别，点“检测品牌”";
                };
                lblState.Text = "已读取 " + list.Count + " 台带 IP 的已安装打印机";
            }
            printerMenu.Show(btnPickIp, new Point(0, btnPickIp.Height + 2));
        }
        private void SetBrand(string s)
        {
            brandSel = s;
            btnBrand.Text = "  " + s;
            btnBrand.Invalidate();
        }

        private void ShowBrandMenu()
        {
            brandMenu.Show(btnBrand, new Point(0, btnBrand.Height + 2));
        }
        private string BrandKey()
        {
            string s = brandSel;
            if (s == "自动识别")
            {
                string ip = txtIp.Text.Trim();
                try
                {
                    BrandInfo b = BrandDetector.Detect(ip, delegate(string m) { });
                    s = b.Brand;
                    lblState.Text = "已识别：" + s;
                }
                catch { s = "通用"; }
            }
            return BrandKeyOf(s);
        }

        /// <summary>把“识别/选择到的品牌名”映射成内部品牌代号（不再回头看当前下拉选了什么）</summary>
        private static string BrandKeyOf(string s)
        {
            if (string.IsNullOrEmpty(s)) return "generic";
            if (s.StartsWith("柯尼卡")) return "km";
            if (s.StartsWith("理光")) return "ricoh";
            if (s.StartsWith("佳能")) return "canon";
            if (s.StartsWith("兄弟")) return "brother";
            if (s.StartsWith("京瓷")) return "kyocera";
            if (s.Contains("施乐") || s.Contains("Xerox")) return "xerox";
            if (s.StartsWith("惠普")) return "hp";
            if (s.StartsWith("爱普生")) return "epson";
            if (s.StartsWith("夏普")) return "sharp";
            if (s.StartsWith("东芝")) return "toshiba";
            return "generic";
        }

        /* 各品牌出厂/默认管理员账号（按用户提供与官方手册）：
           理光 admin / 空    佳能 administrator / 7654321（不行再试 1234567）
           施乐 11111 / x-admin   京瓷 Admin / Admin   东芝 Admin / 123456 */
        private void ApplyDevDefault()
        {
            string k = BrandKey();
            switch (k)
            {
                case "ricoh": txtDevUser.Text = "admin"; txtDevPass.Text = ""; break;
                case "canon": txtDevUser.Text = "administrator"; txtDevPass.Text = "7654321"; break;
                case "xerox": txtDevUser.Text = "11111"; txtDevPass.Text = "x-admin"; break;
                case "kyocera": txtDevUser.Text = "Admin"; txtDevPass.Text = "Admin"; break;
                case "toshiba": txtDevUser.Text = "Admin"; txtDevPass.Text = "123456"; break;
                default: break;
            }
        }

        private void Detect()
        {
            if (txtIp.Text.Trim().Length == 0) { UiMsg.Show(this, "请先填设备 IP。", "提示"); return; }
            lblState.Text = "正在检测品牌…";
            Application.DoEvents();
            BrandInfo b = BrandDetector.Detect(txtIp.Text.Trim(), delegate(string m) { });
            lblState.Text = "已识别：" + b.Brand + (b.MenuPath != null && b.MenuPath.Length > 0 ? "\r\n" + b.MenuPath : "");
            string k = BrandKeyOf(b.Brand);
            int idx = 0;
            switch (k)
            {
                case "km": idx = 1; break;
                case "ricoh": idx = 2; break;
                case "canon": idx = 3; break;
                case "brother": idx = 4; break;
                case "kyocera": idx = 5; break;
                case "xerox": idx = 6; break;
                case "hp": idx = 7; break;
                case "epson": idx = 8; break;
                case "sharp": idx = 9; break;
                case "toshiba": idx = 10; break;
                default: idx = 11; break;
            }
            string[] names = new string[] { "柯尼卡美能达", "理光", "佳能", "兄弟", "京瓷", "施乐", "惠普", "爱普生", "夏普", "东芝", "通用" };
            SetBrand(names[Math.Max(0, Math.Min(names.Length - 1, idx - 1))]);
            ApplyDevDefault();
        }

        /* ---------- 一键建共享：STC / Aa123456（永不过期）+ 共享文件夹 + 完全控制，一步到位 ---------- */

        private void OneClickCreateShare()
        {
            string shareName = txtShare.Text.Trim();
            if (shareName.Length == 0)
            {
                shareName = OneClickShare.DefaultShare;
                txtShare.Text = shareName;
            }
            char[] badChars = "\\/:*?\"<>|".ToCharArray();
            if (shareName.IndexOfAny(badChars) >= 0)
            {
                UiMsg.Show(this, "共享文件夹名不能包含 \\ / : * ? \" < > | 这些字符。", "提示");
                return;
            }

            lblState.Text = "正在一键创建共享和账号…";
            panel.Log("=== 一键建共享：共享=" + shareName + "，账号=" + OneClickShare.Account + " ===");
            Application.DoEvents();
            Cursor prev = Cursor;
            Cursor = Cursors.WaitCursor;
            OneClickShare.Result r;
            try { r = OneClickShare.Run(shareName); }
            finally { Cursor = prev; }

            for (int i = 0; i < r.Steps.Count; i++) panel.Log("  " + r.Steps[i]);
            if (r.Ok)
            {
                txtUser.Text = r.User;
                txtPass.Text = r.Pass;
                lblState.Text = "已建好共享 \\\\" + Environment.MachineName + "\\" + r.Share + " · 账号 " + r.User + "（密码已回填）";
                panel.Log("一键建共享完成：" + r.Summary);
                UiMsg.Show(this, r.Text, r.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                lblState.Text = "一键建共享失败：" + r.Summary;
                panel.Log("一键建共享失败：" + r.Summary);
                UiMsg.Show(this, r.Text, r.Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /* ---------- 卸载配置：删 Scan 共享 + STC 账号 + 防火墙规则，可选删扫描文件夹 ---------- */

        private void UninstallFlow()
        {
            string shareName = txtShare.Text.Trim();
            if (shareName.Length == 0) shareName = OneClickShare.DefaultShare;

            if (UiMsg.Show(this,
                "将卸载本机的扫描到 PC 配置：\r\n\r\n" +
                "· 删除共享 \\\\" + Environment.MachineName + "\\" + shareName + "\r\n" +
                "· 删除扫描账号 " + OneClickShare.Account + "\r\n" +
                "· 清理本程序添加的防火墙放行规则\r\n\r\n" +
                "不会删除扫描文件夹里的文件（下一步可选）。是否继续？",
                "卸载扫描配置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            bool delFolder = false;
            if (UiMsg.Show(this,
                "是否一并删除「扫描文件夹」？\r\n\r\n" +
                "选择「是」会把文件夹连同里面已扫描的文件一起删除（不可恢复）；\r\n" +
                "选择「否」只删配置，扫描件全部保留。",
                "是否删除扫描件", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                delFolder = true;

            lblState.Text = "正在卸载扫描配置…";
            panel.Log("=== 卸载扫描配置：共享=" + shareName + "，账号=" + OneClickShare.Account + "，删除文件夹=" + (delFolder ? "是" : "否") + " ===");
            Application.DoEvents();
            Cursor prev = Cursor;
            Cursor = Cursors.WaitCursor;
            OneClickShare.Result r;
            try { r = OneClickShare.Remove(shareName, delFolder); }
            finally { Cursor = prev; }

            for (int i = 0; i < r.Steps.Count; i++) panel.Log("  " + r.Steps[i]);
            Fusion.OpsAudit.Write("扫描", "卸载扫描配置", "\\\\" + Environment.MachineName + "\\" + shareName, r.Ok,
                delFolder ? "含删除扫描文件夹" : "保留扫描文件夹");
            lblState.Text = r.Ok ? "扫描配置已卸载" : "卸载完成，部分项目失败";
            UiMsg.Show(this, r.Text, r.Title, MessageBoxButtons.OK,
                r.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private void Go()
        {
            if (txtIp.Text.Trim().Length == 0) { UiMsg.Show(this, "请先填设备 IP。\n可以从已装打印机里「选择」，或手动输入。", "提示"); return; }
            if (txtShare.Text.Trim().Length == 0) { UiMsg.Show(this, "请先填共享文件夹名（默认 Scan）。", "提示"); return; }

            // 账号留空：自动取「用户管理」记下的最近一个账号，省得再手打
            if (txtUser.Text.Trim().Length == 0)
            {
                PwdEntry pe = LatestRecordedAccount();
                if (pe != null)
                {
                    txtUser.Text = pe.User;
                    txtPass.Text = pe.Pass;
                    panel.Log("账号为空，已自动取「用户管理」里最近的账号：" + pe.User);
                }
            }
            if (txtUser.Text.Trim().Length == 0)
            {
                DialogResult r = UiMsg.Show(this,
                    "还没有可用的账号。\n要现在打开「用户管理」建一个吗？建好后账号和密码会自动填回这里。",
                    "缺少账号", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes) OpenUserManager();
                return;
            }

            // 本机共享是否真的存在——不存在就提醒，免得设备写进去却扫不出文件
            string shareName = txtShare.Text.Trim();
            if (!ShareExists(shareName))
            {
                DialogResult r = UiMsg.Show(this,
                    "本机没有名为「" + shareName + "」的共享文件夹。\n" +
                    "地址簿照样能写进设备，但真正扫描时会因为找不到共享而失败。\n\n" +
                    "建议先点「一键建共享」自动建好这个共享和账号（也可用「用户管理」/共享管理器）。\n是否仍然继续写地址簿？",
                    "共享文件夹不存在", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) return;
            }

            // 使用者名称留空时，设备多数机型要求必须有名称，用账号代替
            string nm = txtName.Text.Trim();
            if (nm.Length == 0) { nm = txtUser.Text.Trim(); panel.Log("使用者名称为空，改用账号“" + nm + "”作为条目名称。"); }

            // 主机地址：同网段按勾选（电脑名称 / 本机 IP）；跨网段强制本机 IP，否则设备解析不到电脑名称就连不上
            string devIp = txtIp.Text.Trim();
            bool cross; string lip;
            string host = HostPick.For(devIp, chkHostName.Checked, out cross, out lip);
            if (cross)
                panel.Log("设备 " + devIp + " 与本机 " + lip + " 不在同一网段：主机地址自动改用本机 IP（电脑名称跨网段解析不到），保证设备能连过来。");
            else
                panel.Log("设备 " + devIp + " 与本机 " + lip + " 在同一网段：主机地址填 " + host + (chkHostName.Checked ? "（电脑名称）" : "（本机 IP）") + "。");

            lblState.Text = "正在确认品牌并开始注册…";
            Application.DoEvents();
            panel.Begin(devIp, nm, txtShare.Text.Trim(),
                txtUser.Text.Trim(), txtPass.Text, BrandKey(),
                host,
                txtDevPass.Text, txtDevUser.Text.Trim());
        }

        /// <summary>本机是否存在该名称的 SMB 共享（Win32_Share）</summary>
        private static bool ShareExists(string name)
        {
            try
            {
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_Share"))
                {
                    foreach (System.Management.ManagementObject mo in s.Get())
                    {
                        if (string.Equals(Convert.ToString(mo["Name"]), name, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            catch { return true; }   // 查不出来就不拦人
            return false;
        }

        /* ---------- 用户管理：直接弹出内嵌的「本地用户管理」窗口，关掉后自动回填账号密码 ---------- */

        private static readonly string ManagerName = "Windows共享管理器.exe";

        private string FindManager()
        {
            string[] cands = new string[] {
                Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), ManagerName),
                @"D:\豆包项目\Windows\共享文件夹\" + ManagerName,
                Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Application.ExecutablePath)), "共享文件夹", ManagerName),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ManagerName)
            };
            for (int i = 0; i < cands.Length; i++)
                if (File.Exists(cands[i])) return cands[i];
            return null;
        }

        /// <summary>取最近一条「用户管理」记下的账号：先看本程序目录，再看共享管理器目录，谁的记录文件更新用谁</summary>
        private PwdEntry LatestRecordedAccount()
        {
            string appDir = Path.GetDirectoryName(Application.ExecutablePath);
            string mgr = FindManager();
            string mgrDir = mgr != null ? Path.GetDirectoryName(mgr) : null;
            string[] dirs = new string[] { appDir, mgrDir };
            PwdEntry best = null;
            DateTime bestTime = DateTime.MinValue;
            for (int i = 0; i < dirs.Length; i++)
            {
                if (string.IsNullOrEmpty(dirs[i])) continue;
                string rec = PwdBook.RecordFile(dirs[i]);
                if (rec == null || !File.Exists(rec)) continue;
                List<PwdEntry> all = PwdBook.Read(rec);
                if (all.Count == 0) continue;
                DateTime tm = File.GetLastWriteTime(rec);
                if (best == null || tm > bestTime) { bestTime = tm; best = all[all.Count - 1]; }
            }
            return best;
        }

        private void OpenUserManager()
        {
            // 一步到位：点击按钮直接把「本地用户管理」窗口弹出来（不再先开整个共享管理器）
            lblState.Text = "用户管理已打开，建好账号后关闭即可自动回填…";
            try
            {
                using (ShareManager.UserManagerForm f = new ShareManager.UserManagerForm())
                {
                    f.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                UiMsg.Show(this, "打开用户管理失败: " + ex.Message, "提示");
                return;
            }

            PwdEntry e = LatestRecordedAccount();
            if (e != null)
            {
                txtUser.Text = e.User;
                txtPass.Text = e.Pass;
                lblState.Text = "已读取账号：" + e.User;
                panel.Log("已从「用户管理」读取到账号：" + e.User + "（密码已自动填入，长度 " + e.Pass.Length + "）");
            }
            else
            {
                lblState.Text = "用户管理已关闭，还没有记录到账号";
            }
        }
    }
}
