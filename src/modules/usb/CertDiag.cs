using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace UsbPortMonitor
{
    // ================================================================
    //  证书设备（智能卡 / UKey）占用诊断
    // ================================================================
    internal sealed class ReaderStatus
    {
        public string Name = "";
        public string State = "";
        public string Advise = "";
        public bool Occupied = false;
        public bool Usable = false;
        public int Code = 0;
        public Color Color = Color.FromArgb(55, 65, 81);
    }

    internal sealed class SuspectProc
    {
        public string Name = "";
        public int Pid = 0;
        public string Company = "";
        public string Modules = "";
        public string Path = "";
        public bool Strong = false;
        public DateTime? Started = null;
    }

    internal static class CertDiagHelper
    {
        private const uint SCARD_SCOPE_USER = 0;
        private const uint SCARD_SHARE_SHARED = 2;
        private const uint SCARD_SHARE_EXCLUSIVE = 1;
        private const uint SCARD_PROTOCOL_ANY = 3;
        private const uint SCARD_LEAVE_CARD = 0;

        private const int SCARD_S_SUCCESS = 0;
        private const int SCARD_E_INSUFFICIENT_BUFFER = unchecked((int)0x80100008);
        private const int SCARD_E_UNKNOWN_READER = unchecked((int)0x80100009);
        private const int SCARD_E_TIMEOUT = unchecked((int)0x8010000A);
        private const int SCARD_E_SHARING_VIOLATION = unchecked((int)0x8010000B);
        private const int SCARD_E_NO_SMARTCARD = unchecked((int)0x8010000C);
        private const int SCARD_E_NOT_READY = unchecked((int)0x80100010);
        private const int SCARD_E_READER_UNAVAILABLE = unchecked((int)0x80100017);
        private const int SCARD_E_NO_SERVICE = unchecked((int)0x8010001D);
        private const int SCARD_E_NO_READERS_AVAILABLE = unchecked((int)0x8010002E);
        private const int SCARD_W_REMOVED_CARD = unchecked((int)0x80100069);

        [DllImport("winscard.dll")]
        private static extern int SCardEstablishContext(uint dwScope, IntPtr pvReserved1, IntPtr pvReserved2, out IntPtr phContext);

        [DllImport("winscard.dll")]
        private static extern int SCardReleaseContext(IntPtr hContext);

        [DllImport("winscard.dll", CharSet = CharSet.Unicode)]
        private static extern int SCardListReaders(IntPtr hContext, string mszGroups, char[] mszReaders, ref uint pcchReaders);

        [DllImport("winscard.dll", CharSet = CharSet.Unicode)]
        private static extern int SCardConnect(IntPtr hContext, string szReader, uint dwShareMode,
            uint dwPreferredProtocols, out IntPtr phCard, out uint pdwActiveProtocol);

        [DllImport("winscard.dll")]
        private static extern int SCardDisconnect(IntPtr hCard, uint dwDisposition);

        // ---------- 服务状态 ----------
        public static string ServiceState(out string startType, out bool running)
        {
            startType = "";
            running = false;
            try
            {
                using (ServiceController sc = new ServiceController("SCardSvr"))
                {
                    running = sc.Status == ServiceControllerStatus.Running;
                    startType = sc.StartType.ToString();
                    return running ? "运行中" : "已停止";
                }
            }
            catch (Exception ex)
            {
                startType = "未知";
                return "无法读取（" + ex.Message + "）";
            }
        }

        public static bool RestartServiceUi()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe",
                    "/c sc stop SCardSvr & ping -n 3 127.0.0.1 >nul & sc start SCardSvr & ping -n 3 127.0.0.1 >nul");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Minimized;
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        // ---------- 读卡器 / 占用状态 ----------
        public static List<ReaderStatus> ProbeReaders(out string error)
        {
            error = "";
            List<ReaderStatus> result = new List<ReaderStatus>();
            IntPtr ctx;
            int rc = SCardEstablishContext(SCARD_SCOPE_USER, IntPtr.Zero, IntPtr.Zero, out ctx);
            if (rc == SCARD_E_NO_SERVICE)
            {
                error = "智能卡服务（SCardSvr）未运行，证书设备无法被任何软件访问。";
                return result;
            }
            if (rc != SCARD_S_SUCCESS)
            {
                error = "无法连接智能卡服务，错误码 0x" + rc.ToString("X8");
                return result;
            }

            try
            {
                List<string> readers = ListReaderNames(ctx, out error);
                foreach (string name in readers)
                {
                    ReaderStatus st = new ReaderStatus();
                    st.Name = name;
                    ProbeOne(ctx, name, st);
                    result.Add(st);
                }
            }
            finally
            {
                try { SCardReleaseContext(ctx); } catch { }
            }
            return result;
        }

        private static List<string> ListReaderNames(IntPtr ctx, out string error)
        {
            error = "";
            List<string> names = new List<string>();
            uint len = 0;
            int rc = SCardListReaders(ctx, null, null, ref len);
            if (rc == SCARD_E_NO_READERS_AVAILABLE) return names;
            if (rc == SCARD_S_SUCCESS && len == 0) return names;
            if (rc != SCARD_E_INSUFFICIENT_BUFFER && rc != SCARD_S_SUCCESS)
            {
                error = "枚举读卡器失败，错误码 0x" + rc.ToString("X8");
                return names;
            }
            if (len == 0) return names;
            char[] buf = new char[len];
            rc = SCardListReaders(ctx, null, buf, ref len);
            if (rc != SCARD_S_SUCCESS) return names;
            string all = new string(buf);
            foreach (string s in all.Split('\0'))
            {
                if (s.Trim().Length > 0) names.Add(s);
            }
            return names;
        }

        private static void ProbeOne(IntPtr ctx, string reader, ReaderStatus st)
        {
            IntPtr card;
            uint proto;
            int rc = SCardConnect(ctx, reader, SCARD_SHARE_EXCLUSIVE, SCARD_PROTOCOL_ANY, out card, out proto);
            st.Code = rc;

            if (rc == SCARD_S_SUCCESS)
            {
                try { SCardDisconnect(card, SCARD_LEAVE_CARD); } catch { }
                st.State = "可用（未被占用）";
                st.Advise = "证书软件可以正常连接该设备";
                st.Usable = true;
                st.Color = Color.FromArgb(22, 163, 74);
                return;
            }
            if (rc == SCARD_E_SHARING_VIOLATION)
            {
                int rc2 = SCardConnect(ctx, reader, SCARD_SHARE_SHARED, SCARD_PROTOCOL_ANY, out card, out proto);
                if (rc2 == SCARD_S_SUCCESS)
                {
                    try { SCardDisconnect(card, SCARD_LEAVE_CARD); } catch { }
                    st.State = "被占用（共享连接）";
                    st.Advise = "已有程序连接着该设备，可能抢占证书会话";
                    st.Occupied = true;
                    st.Color = Color.FromArgb(217, 119, 6);
                }
                else
                {
                    st.State = "被独占占用";
                    st.Advise = "某个程序以独占方式打开了该设备，其他软件无法使用";
                    st.Occupied = true;
                    st.Color = Color.FromArgb(220, 38, 38);
                }
                return;
            }
            if (rc == SCARD_E_NO_SMARTCARD)
            {
                st.State = "空闲（未检测到卡）";
                st.Advise = "读卡器正常，但没有插入卡/UKey，或该令牌不是标准 CCID";
                st.Usable = true;
                st.Color = Color.FromArgb(107, 114, 128);
                return;
            }
            if (rc == SCARD_W_REMOVED_CARD)
            {
                st.State = "卡已被拔出";
                st.Advise = "请重新插好 UKey 后再检测";
                st.Color = Color.FromArgb(107, 114, 128);
                return;
            }
            if (rc == SCARD_E_READER_UNAVAILABLE)
            {
                st.State = "读卡器忙 / 不可用";
                st.Advise = "驱动或中间件可能异常，可尝试重启智能卡服务";
                st.Occupied = true;
                st.Color = Color.FromArgb(217, 119, 6);
                return;
            }
            if (rc == SCARD_E_TIMEOUT || rc == SCARD_E_NOT_READY)
            {
                st.State = "超时无响应";
                st.Advise = "可能被占用或卡无响应，可拔插后重试";
                st.Occupied = true;
                st.Color = Color.FromArgb(217, 119, 6);
                return;
            }
            if (rc == SCARD_E_UNKNOWN_READER)
            {
                st.State = "读卡器已被移除";
                st.Advise = "设备已断开";
                st.Color = Color.FromArgb(107, 114, 128);
                return;
            }
            st.State = "未知状态";
            st.Advise = "错误码 0x" + rc.ToString("X8");
            st.Color = Color.FromArgb(107, 114, 128);
        }

        // ---------- 详情面板用的简短状态（3 秒缓存） ----------
        private static DateTime lastProbeAt = DateTime.MinValue;
        private static string lastProbeText = "";

        public static string QuickState()
        {
            if ((DateTime.Now - lastProbeAt).TotalSeconds < 3 && lastProbeText.Length > 0)
                return lastProbeText;
            lastProbeAt = DateTime.Now;

            try
            {
                string error;
                List<ReaderStatus> readers = ProbeReaders(out error);
                if (!string.IsNullOrEmpty(error)) { lastProbeText = error; return lastProbeText; }
                if (readers.Count == 0) { lastProbeText = "未检测到智能卡读卡器"; return lastProbeText; }
                ReaderStatus first = null;
                foreach (ReaderStatus r in readers) { if (r.Occupied) { first = r; break; } }
                if (first == null) first = readers[0];
                lastProbeText = ShortName(first.Name) + "：" + first.State;
                return lastProbeText;
            }
            catch (Exception ex)
            {
                lastProbeText = "检测失败：" + ex.Message;
                return lastProbeText;
            }
        }

        private static string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string s = name.Trim();
            if (s.Length > 36) s = s.Substring(0, 36) + "…";
            return s;
        }

        // ---------- 证书设备识别 ----------
        public static bool IsCertDevice(string className, string service, string name, string desc, string mfg, string vendorName)
        {
            if (!string.IsNullOrEmpty(className) &&
                className.Equals("SmartCardReader", StringComparison.OrdinalIgnoreCase)) return true;

            string svc = (service == null ? "" : service).ToLowerInvariant();
            if (svc.IndexOf("ccid", StringComparison.Ordinal) >= 0) return true;
            if (svc.IndexOf("scard", StringComparison.Ordinal) >= 0) return true;

            string blob = ((name == null ? "" : name) + " " + (desc == null ? "" : desc) + " " + svc).ToLowerInvariant();
            string[] kw = { "smart card", "smartcard", "智能卡", "ic card", "ic卡", "读卡器", "ccid",
                            "usb token", "usbtoken", "usbkey", "u-key", "ukey", "e-pass", "epass",
                            "加密锁", "加密狗", "pkcs#11", "certificate token" };
            foreach (string k in kw) { if (blob.IndexOf(k, StringComparison.Ordinal) >= 0) return true; }

            string vend = ((mfg == null ? "" : mfg) + " " + (vendorName == null ? "" : vendorName)).ToLowerInvariant();
            string[] vkw = { "feitian", "watchdata", "gemalto", "yubico", "thales", "safenet", "aladdin",
                             "rutoken", "athena", "scm microsystems", "giesecke", "actividentity",
                             "飞天诚信", "握奇", "中钞", "龙脉", "华大", "明华" };
            foreach (string k in vkw) { if (vend.IndexOf(k, StringComparison.Ordinal) >= 0) return true; }
            return false;
        }

        // ---------- 可疑占用进程扫描 ----------
        private static readonly string[] StrongModules = { "winscard.dll", "scarddlg.dll" };
        private static readonly string[] WeakModuleKeys = { "pkcs11", "epass", "ukey", "feitian", "watchdata",
            "gemalto", "safenet", "aladdin", "rutoken", "etoken", "smartcard", "scard", "ccid" };
        private static readonly string[] SkipProcs = { "svchost", "lsass", "csrss", "wininit", "services",
            "smss", "winlogon", "fontdrvhost", "dwm", "sihost", "usb值守", "usb端口设备监听器" };

        public static List<SuspectProc> ScanSuspects()
        {
            List<SuspectProc> list = new List<SuspectProc>();
            int selfId = Process.GetCurrentProcess().Id;
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return list; }

            foreach (Process p in all)
            {
                try
                {
                    if (p.Id == selfId) continue;
                    string pname = "";
                    try { pname = p.ProcessName; } catch { }
                    if (string.IsNullOrEmpty(pname)) continue;
                    bool skip = false;
                    foreach (string s in SkipProcs)
                        if (pname.Equals(s, StringComparison.OrdinalIgnoreCase)) { skip = true; break; }
                    if (skip) continue;

                    List<string> hits = new List<string>();
                    bool strong = false;
                    ProcessModuleCollection mods;
                    try { mods = p.Modules; } catch { continue; }
                    foreach (ProcessModule m in mods)
                    {
                        string file = "";
                        try { file = m.ModuleName; } catch { }
                        if (string.IsNullOrEmpty(file)) continue;
                        string low = file.ToLowerInvariant();
                        bool matched = false;
                        foreach (string s in StrongModules)
                        {
                            if (low == s) { strong = true; matched = true; break; }
                        }
                        if (!matched)
                        {
                            foreach (string k in WeakModuleKeys)
                            {
                                if (low.IndexOf(k, StringComparison.Ordinal) >= 0) { matched = true; break; }
                            }
                        }
                        if (matched && !hits.Any(h => string.Equals(h, file, StringComparison.OrdinalIgnoreCase)))
                        {
                            hits.Add(file);
                            if (hits.Count >= 4) break;
                        }
                    }
                    if (hits.Count == 0) continue;

                    SuspectProc sp = new SuspectProc();
                    sp.Name = pname;
                    sp.Pid = p.Id;
                    sp.Strong = strong;
                    sp.Modules = string.Join(" / ", hits.ToArray());
                    try
                    {
                        FileVersionInfo vi = p.MainModule == null ? null : p.MainModule.FileVersionInfo;
                        if (vi != null) sp.Company = vi.CompanyName;
                        sp.Path = p.MainModule == null ? "" : p.MainModule.FileName;
                    }
                    catch { }
                    try { sp.Started = p.StartTime; } catch { }
                    list.Add(sp);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            return list
                .OrderByDescending(x => x.Strong)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static bool KillProcess(int pid, out string message)
        {
            message = "";
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    p.Kill();
                    p.WaitForExit(3000);
                    message = "已结束进程 " + p.ProcessName + "（PID " + pid + "）";
                    return true;
                }
            }
            catch (Exception ex)
            {
                message = "结束失败：" + ex.Message + "（可能需要以管理员身份运行本程序）";
                return false;
            }
        }
    }

    // ================================================================
    //  证书占用诊断窗口
    // ================================================================
    internal sealed class CertDiagForm : Form
    {
        private Label lblConclusion;
        private Label lblService;
        private ToolStripStatusLabel lblTime;
        private Button btnRefresh, btnRestartSvc, btnCopy, btnKill, btnOpen;
        private DataGridView gridReaders, gridProcs;
        private Label lblProcHint;
        private volatile bool scanning = false;

        private static readonly Color CGreen = Color.FromArgb(22, 163, 74);
        private static readonly Color CRed = Color.FromArgb(220, 38, 38);
        private static readonly Color CAmber = Color.FromArgb(180, 83, 9);
        private static readonly Color CGray = Color.FromArgb(107, 114, 128);

        public CertDiagForm()
        {
            BuildUi();
            Shown += delegate { ScanAsync(); };
        }

        private void BuildUi()
        {
            Text = "证书占用诊断（智能卡 / UKey）";
            ClientSize = new Size(960, 690);
            MinimumSize = new Size(820, 560);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(243, 244, 246);
            Font = UiFont.Get(9f);
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Font fontTitle = UiFont.Get(12f, FontStyle.Bold);
            Font fontHead = UiFont.Get(9f, FontStyle.Bold);

            // 顶部：结论 + 操作
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = 132;
            top.BackColor = Color.White;

            Panel divider = new Panel();
            divider.Dock = DockStyle.Bottom;
            divider.Height = 1;
            divider.BackColor = Color.FromArgb(229, 231, 235);

            Label lblTitle = new Label();
            lblTitle.Text = "证书占用诊断";
            lblTitle.Font = fontTitle;
            lblTitle.ForeColor = Color.FromArgb(17, 24, 39);
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(20, 10);

            lblService = new Label();
            lblService.Text = "智能卡服务：检测中…";
            lblService.ForeColor = CGray;
            lblService.AutoSize = true;
            lblService.Location = new Point(150, 15);

            lblConclusion = new Label();
            lblConclusion.Text = "正在检测…";
            lblConclusion.Location = new Point(20, 42);
            lblConclusion.Size = new Size(540, 80);
            lblConclusion.ForeColor = Color.FromArgb(55, 65, 81);
            lblConclusion.Font = UiFont.Get(9f);

            FlowLayoutPanel bar = new FlowLayoutPanel();
            bar.Dock = DockStyle.Right;
            bar.Width = 384;
            bar.WrapContents = false;
            bar.BackColor = Color.White;
            bar.Padding = new Padding(0, 14, 14, 0);

            btnRefresh = MakeButton("重新检测", 96, true);
            btnRestartSvc = MakeButton("重启智能卡服务", 124, false);
            btnCopy = MakeButton("复制诊断报告", 124, false);
            bar.Controls.AddRange(new Control[] { btnRefresh, btnRestartSvc, btnCopy });

            top.Controls.Add(divider);
            top.Controls.Add(lblTitle);
            top.Controls.Add(lblService);
            top.Controls.Add(lblConclusion);
            top.Controls.Add(bar);

            // 读卡器
            GroupBox gb1 = new GroupBox();
            gb1.Text = "智能卡读卡器 / UKey";
            gb1.Dock = DockStyle.Top;
            gb1.Height = 168;
            gb1.BackColor = Color.White;
            gb1.ForeColor = Color.FromArgb(55, 65, 81);
            gb1.Font = fontHead;
            gb1.Padding = new Padding(10, 6, 10, 10);
            gb1.Margin = new Padding(14, 12, 14, 4);

            gridReaders = MakeGrid();
            gridReaders.Columns.Add(MakeCol("读卡器名称", 46));
            gridReaders.Columns.Add(MakeCol("当前状态", 20));
            gridReaders.Columns.Add(MakeCol("说明 / 建议", 34));
            gb1.Controls.Add(gridReaders);

            // 进程
            GroupBox gb2 = new GroupBox();
            gb2.Text = "可疑占用进程（加载了智能卡 / 证书中间件）";
            gb2.Dock = DockStyle.Fill;
            gb2.BackColor = Color.White;
            gb2.ForeColor = Color.FromArgb(55, 65, 81);
            gb2.Font = fontHead;
            gb2.Padding = new Padding(10, 6, 10, 10);
            gb2.Margin = new Padding(14, 8, 14, 4);

            gridProcs = MakeGrid();
            gridProcs.Columns.Add(MakeCol("进程名", 18));
            gridProcs.Columns.Add(MakeCol("PID", 7));
            gridProcs.Columns.Add(MakeCol("公司", 19));
            gridProcs.Columns.Add(MakeCol("加载的证书相关模块", 28));
            gridProcs.Columns.Add(MakeCol("程序路径", 28));

            FlowLayoutPanel ops = new FlowLayoutPanel();
            ops.Dock = DockStyle.Bottom;
            ops.Height = 46;
            ops.WrapContents = false;
            ops.BackColor = Color.White;
            ops.Padding = new Padding(0, 10, 0, 0);

            btnKill = MakeButton("结束选中进程", 116, false);
            btnOpen = MakeButton("打开文件位置", 108, false);
            btnKill.Enabled = false;
            btnOpen.Enabled = false;
            ops.Controls.AddRange(new Control[] { btnKill, btnOpen });

            lblProcHint = new Label();
            lblProcHint.Text = "提示：优先结束“加载了 winscard.dll”的进程；结束后点【重新检测】看占用是否解除。";
            lblProcHint.AutoSize = true;
            lblProcHint.ForeColor = CGray;
            lblProcHint.Margin = new Padding(8, 10, 0, 0);

            ops.Controls.Add(lblProcHint);

            gb2.Controls.Add(gridProcs);
            gb2.Controls.Add(ops);

            // 状态栏
            StatusStrip status = new StatusStrip();
            status.BackColor = Color.FromArgb(249, 250, 251);
            status.SizingGrip = false;
            status.Font = UiFont.Get(9f);
            lblTime = new ToolStripStatusLabel();
            lblTime.Text = "尚未检测";
            lblTime.ForeColor = CGray;
            status.Items.Add(lblTime);

            Controls.Add(gb2);
            Controls.Add(gb1);
            Controls.Add(top);
            Controls.Add(status);

            btnRefresh.Click += delegate { ScanAsync(); };
            btnRestartSvc.Click += delegate { RestartService(); };
            btnCopy.Click += delegate { CopyReport(); };
            btnKill.Click += delegate { KillSelected(); };
            btnOpen.Click += delegate { OpenSelected(); };
            gridProcs.SelectionChanged += delegate
            {
                bool has = gridProcs.CurrentRow != null && gridProcs.CurrentRow.Tag is SuspectProc;
                btnKill.Enabled = has;
                btnOpen.Enabled = has;
            };
            gridReaders.Resize += delegate { LayoutColumns(gridReaders); };
            gridProcs.Resize += delegate { LayoutColumns(gridProcs); };
            Resize += delegate { LayoutColumns(gridReaders); LayoutColumns(gridProcs); };
        }

        private static Button MakeButton(string text, int width, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(width, 32);
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            b.Margin = new Padding(0, 0, 8, 0);
            b.Font = UiFont.Get(9f);
            if (primary)
            {
                b.BackColor = Fusion.Pal.Primary;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = Fusion.Pal.PrimaryDeep;
            }
            else
            {
                b.BackColor = Color.White;
                b.ForeColor = Color.FromArgb(55, 65, 81);
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(243, 244, 246);
            }
            return b;
        }

        private static DataGridView MakeGrid()
        {
            DataGridView g = new DataGridView();
            g.Dock = DockStyle.Fill;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.ReadOnly = true;
            g.RowHeadersVisible = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.MultiSelect = false;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            g.BackgroundColor = Color.White;
            g.BorderStyle = BorderStyle.None;
            g.GridColor = Color.FromArgb(236, 238, 241);
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersHeight = 30;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.RowTemplate.Height = 28;
            g.Font = UiFont.Get(9f);
            g.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(249, 250, 251);
            g.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(75, 85, 99);
            g.ColumnHeadersDefaultCellStyle.Font = UiFont.Get(9f, FontStyle.Bold);
            g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(219, 234, 254);
            g.DefaultCellStyle.SelectionForeColor = Color.FromArgb(17, 24, 39);
            g.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
            try
            {
                var dp = typeof(DataGridView).GetProperty("DoubleBuffered",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (dp != null) dp.SetValue(g, true, null);
            }
            catch { }
            return g;
        }

        private static DataGridViewTextBoxColumn MakeCol(string header, float weight)
        {
            DataGridViewTextBoxColumn col = new DataGridViewTextBoxColumn();
            col.HeaderText = header;
            col.FillWeight = weight;
            col.MinimumWidth = 40;
            col.SortMode = DataGridViewColumnSortMode.NotSortable;
            col.Resizable = DataGridViewTriState.False;
            return col;
        }

        private static void LayoutColumns(DataGridView g)
        {
            if (g == null || g.Columns.Count == 0) return;
            int total = g.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2;
            if (total <= 150) return;
            float sum = 0;
            foreach (DataGridViewColumn c in g.Columns) sum += c.FillWeight;
            int used = 0;
            for (int i = 0; i < g.Columns.Count; i++)
            {
                int w;
                if (i == g.Columns.Count - 1) w = total - used;
                else w = (int)(total * (g.Columns[i].FillWeight / sum));
                if (w < 40) w = 40;
                g.Columns[i].Width = w;
                used += w;
            }
        }

        // ---------- 扫描 ----------
        private void ScanAsync()
        {
            if (scanning) return;
            scanning = true;
            btnRefresh.Enabled = false;
            btnRefresh.Text = "检测中…";
            lblTime.Text = "正在检测读卡器与进程…";

            Thread t = new Thread(delegate()
            {
                string startType;
                bool running;
                string svcText = CertDiagHelper.ServiceState(out startType, out running);
                string err;
                List<ReaderStatus> readers = null;
                try { readers = CertDiagHelper.ProbeReaders(out err); }
                catch (Exception ex) { err = ex.Message; readers = new List<ReaderStatus>(); }
                List<SuspectProc> procs = null;
                try { procs = CertDiagHelper.ScanSuspects(); }
                catch { procs = new List<SuspectProc>(); }

                try
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)delegate
                        {
                            ApplyResult(svcText, startType, running, readers, err, procs);
                            scanning = false;
                            btnRefresh.Enabled = true;
                            btnRefresh.Text = "重新检测";
                        });
                    }
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void ApplyResult(string svcText, string startType, bool running,
            List<ReaderStatus> readers, string err, List<SuspectProc> procs)
        {
            lblService.Text = "智能卡服务 SCardSvr：" + svcText + "（启动类型 " + startType + "）";
            lblService.ForeColor = running ? CGreen : CRed;

            gridReaders.Rows.Clear();
            foreach (ReaderStatus r in readers)
            {
                int i = gridReaders.Rows.Add(r.Name, r.State, r.Advise);
                gridReaders.Rows[i].Tag = r;
                gridReaders.Rows[i].Cells[1].Style.ForeColor = r.Color;
                if (r.Occupied)
                {
                    gridReaders.Rows[i].DefaultCellStyle.BackColor = Color.FromArgb(254, 242, 242);
                }
            }
            if (readers.Count == 0)
            {
                int i = gridReaders.Rows.Add("（未检测到智能卡读卡器 / UKey）", "—", "插好 UKey 或安装驱动后再点【重新检测】");
                gridReaders.Rows[i].DefaultCellStyle.ForeColor = Color.FromArgb(156, 163, 175);
            }
            gridReaders.CurrentCell = null;
            gridReaders.ClearSelection();

            gridProcs.Rows.Clear();
            foreach (SuspectProc p in procs)
            {
                int i = gridProcs.Rows.Add(p.Name, p.Pid.ToString(), p.Company, p.Modules, p.Path);
                gridProcs.Rows[i].Tag = p;
                if (p.Strong)
                {
                    gridProcs.Rows[i].Cells[3].Style.ForeColor = CRed;
                    gridProcs.Rows[i].DefaultCellStyle.BackColor = Color.FromArgb(255, 251, 235);
                }
                StringBuilder tip = new StringBuilder();
                tip.AppendLine("进程：" + p.Name + "（PID " + p.Pid + "）");
                if (!string.IsNullOrEmpty(p.Company)) tip.AppendLine("公司：" + p.Company);
                if (!string.IsNullOrEmpty(p.Path)) tip.AppendLine("路径：" + p.Path);
                if (p.Started.HasValue) tip.AppendLine("启动时间：" + p.Started.Value.ToString("yyyy-MM-dd HH:mm:ss"));
                tip.Append("命中模块：" + p.Modules);
                gridProcs.Rows[i].Cells[0].ToolTipText = tip.ToString();
                gridProcs.Rows[i].Cells[4].ToolTipText = p.Path;
            }
            gridProcs.ClearSelection();

            if (procs.Count == 0)
            {
                int i = gridProcs.Rows.Add("（未发现加载智能卡 / 证书中间件的进程）", "", "", "", "");
                gridProcs.Rows[i].DefaultCellStyle.ForeColor = Color.FromArgb(156, 163, 175);
            }
            gridProcs.CurrentCell = null;
            gridProcs.ClearSelection();

            // 结论
            string conclusion;
            Color color;
            StringBuilder sb = new StringBuilder();

            if (!running)
            {
                sb.Append("① 智能卡服务（SCardSvr）当前为「" + svcText + "」，启动类型「" + startType + "」。\r\n");
                sb.Append("   证书软件 / UKey 完全无法连接设备。请点右侧【重启智能卡服务】，");
                if (string.Equals(startType, "Disabled", StringComparison.OrdinalIgnoreCase))
                    sb.Append("并把启动类型改为「手动」或「自动」。");
                else
                    sb.Append("或到 services.msc 手动启动该服务。");
                conclusion = sb.ToString();
                color = CRed;
            }
            else if (!string.IsNullOrEmpty(err))
            {
                conclusion = "智能卡服务已运行，但枚举读卡器失败：" + err;
                color = CAmber;
            }
            else if (readers.Count == 0)
            {
                conclusion = "② 智能卡服务运行正常，但没有检测到任何智能卡读卡器 / UKey。\r\n" +
                             "   请确认 UKey 已插好、驱动已安装；若设备管理器里能看到但这里没有，可能是非标准 CCID 令牌（只能用厂商自带工具）。";
                color = CAmber;
            }
            else
            {
                List<ReaderStatus> occupied = readers.Where(r => r.Occupied).ToList();
                if (occupied.Count > 0)
                {
                    sb.Append("③ 检测到 " + occupied.Count + " 个读卡器被占用：");
                    foreach (ReaderStatus r in occupied) sb.Append(r.Name).Append("（").Append(r.State).Append("）  ");
                    sb.Append("\r\n");
                    List<SuspectProc> strong = procs.Where(p => p.Strong).ToList();
                    if (strong.Count > 0)
                    {
                        sb.Append("   最可能占用者（已加载 winscard.dll）：");
                        sb.Append(string.Join("、", strong.Select(p => p.Name + "(" + p.Pid + ")").ToArray()));
                        sb.Append("，可在下方结束它后点【重新检测】。");
                    }
                    else
                    {
                        sb.Append("   未找到明确占用者。可先【重启智能卡服务】强制释放会话，再重新插拔 UKey。");
                    }
                    conclusion = sb.ToString();
                    color = CRed;
                }
                else
                {
                    conclusion = "读卡器工作正常，当前没有被占用：" + readers[0].Name + "（" + readers[0].State + "）。\r\n" +
                                 "如果证书软件仍报错，问题多半在证书中间件或浏览器，而不是设备占用。";
                    color = CGreen;
                }
            }
            lblConclusion.Text = conclusion;
            lblConclusion.ForeColor = color;
            lblTime.Text = "上次检测：" + DateTime.Now.ToString("HH:mm:ss") +
                           "    读卡器 " + readers.Count + " 个，可疑进程 " + procs.Count + " 个" +
                           (procs.Count > 0 ? "（黄色行 = 加载了 winscard.dll，最可能占用）" : "");

            LayoutColumns(gridReaders);
            LayoutColumns(gridProcs);
        }

        // ---------- 操作 ----------
        private void RestartService()
        {
            if (!UiDialog.Confirm(this, "重启智能卡服务", "重启智能卡服务（SCardSvr）？",
                "将停止并重新启动智能卡服务（SCardSvr），需要管理员权限（会弹 UAC）。\r\n" +
                "这会断开所有正在使用证书的程序（网上银行、签章软件等），是否继续？",
                UiDialogKind.Warning, "继续重启")) return;

            if (!CertDiagHelper.RestartServiceUi())
            {
                UiDialog.Warn(this, "需要管理员权限", "无法启动提权进程",
                    "请手动运行：\r\nsc stop SCardSvr\r\nsc start SCardSvr");
                return;
            }
            lblTime.Text = "已发起服务重启，约 6 秒后自动重新检测…";
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 7000;
            t.Tick += delegate { t.Stop(); t.Dispose(); ScanAsync(); };
            t.Start();
        }

        private void KillSelected()
        {
            if (gridProcs.CurrentRow == null || !(gridProcs.CurrentRow.Tag is SuspectProc)) return;
            SuspectProc p = (SuspectProc)gridProcs.CurrentRow.Tag;
            string detail = p.Name + "（PID " + p.Pid + "）\r\n" +
                            (string.IsNullOrEmpty(p.Company) ? "" : "公司：" + p.Company + "\r\n") +
                            (string.IsNullOrEmpty(p.Path) ? "" : "路径：" + p.Path + "\r\n") +
                            "\r\n该进程未保存的数据可能丢失。如果它是你正在用的业务软件，建议先正常退出它。";
            if (!UiDialog.Confirm(this, "结束进程", "确定结束该进程？", detail, UiDialogKind.Danger, "结束进程", 500)) return;

            string result;
            bool ok = CertDiagHelper.KillProcess(p.Pid, out result);
            if (ok) UiDialog.Success(this, "已结束", "进程已结束", result);
            else UiDialog.Warn(this, "失败", "结束进程失败", result);
            if (ok) ScanAsync();
        }

        private void OpenSelected()
        {
            if (gridProcs.CurrentRow == null || !(gridProcs.CurrentRow.Tag is SuspectProc)) return;
            SuspectProc p = (SuspectProc)gridProcs.CurrentRow.Tag;
            try
            {
                if (string.IsNullOrEmpty(p.Path))
                {
                    UiDialog.Info(this, "无法定位", "读不到该进程的路径", "权限不足，请以管理员身份运行本程序。");
                    return;
                }
                Process.Start("explorer.exe", "/select,\"" + p.Path + "\"");
            }
            catch (Exception ex)
            {
                UiDialog.Warn(this, "错误", "打开失败", ex.Message);
            }
        }

        private void CopyReport()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== USB 证书占用诊断 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
            sb.AppendLine("主机：" + Environment.MachineName + "    用户：" + Environment.UserName);
            sb.AppendLine("智能卡服务：" + lblService.Text.Replace("智能卡服务 SCardSvr：", ""));
            sb.AppendLine("结论：" + lblConclusion.Text);
            sb.AppendLine();
            sb.AppendLine("--- 读卡器 ---");
            if (gridReaders.Rows.Count == 0) sb.AppendLine("（无）");
            foreach (DataGridViewRow r in gridReaders.Rows)
            {
                sb.AppendLine("  " + r.Cells[0].Value + "  |  " + r.Cells[1].Value + "  |  " + r.Cells[2].Value);
            }
            sb.AppendLine();
            sb.AppendLine("--- 可疑进程 ---");
            if (gridProcs.Rows.Count == 0) sb.AppendLine("（无）");
            foreach (DataGridViewRow r in gridProcs.Rows)
            {
                sb.AppendLine("  " + r.Cells[0].Value + " (PID " + r.Cells[1].Value + ")  公司=" + r.Cells[2].Value +
                              "  模块=" + r.Cells[3].Value + "  路径=" + r.Cells[4].Value);
            }
            try
            {
                Clipboard.SetText(sb.ToString());
                UiDialog.Success(this, "已复制", "诊断报告已复制", "可直接粘贴到聊天里。");
            }
            catch (Exception ex)
            {
                UiDialog.Warn(this, "错误", "复制失败", ex.Message);
            }
        }
    }
}
