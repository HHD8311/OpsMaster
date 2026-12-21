using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  无线与蓝牙 页面
    //  · Wi-Fi：网卡状态卡片（含 Wi-Fi 开关）、附近网络扫描 / 连接 / 断开 / 忘记、
    //          已保存网络与密码查看（netsh wlan）
    //  · 蓝牙：适配器卡片（含蓝牙开关）、已配对 / 已记住设备列表、打开系统蓝牙设置
    //  · 所有写操作（连接 / 断开 / 忘记 / 开关无线电）都先经用户确认再执行
    // ================================================================
    internal sealed class PageWireless : PageBase
    {
        private int subTab = 0; // 0 = Wi-Fi，1 = 蓝牙

        private FlatButton segWifi, segBt;
        private Label lblTopInfo;
        private Panel bodyWifi, bodyBt;

        // ---------------- Wi-Fi 控件与状态 ----------------
        private DoubleBufferedPanel wifiCard;
        private Panel wifiBar;
        private ToggleSwitch tglWifi;
        private Label lblWifiToggle;
        private FlatButton btnWifiRefresh, btnWifiConnect, btnWifiDisconnect, btnWifiForget, btnWifiSaved, btnWifiSettings;
        private Label lblWifiInfo;
        private BufferedGrid wifiGrid;

        private List<WifiInterfaceInfo> wifiIfaces = new List<WifiInterfaceInfo>();
        private WifiInterfaceInfo wifiCur;
        private List<WifiNetwork> wifiNets = new List<WifiNetwork>();
        private List<string> wifiProfiles = new List<string>();
        private string wifiIfaceName = "";
        private string wifiScanMsg = "";
        private string wifiNoAdapterMsg = "";
        private bool wifiScanErr = false;
        private bool wifiLoading = false;
        private bool wifiSuppress = false;
        private int wifiGen = 0;

        // ---------------- 蓝牙控件与状态 ----------------
        private DoubleBufferedPanel btCard;
        private Panel btBar;
        private ToggleSwitch tglBt;
        private Label lblBtToggle;
        private FlatButton btnBtRefresh, btnBtCopy, btnBtSettings;
        private Label lblBtInfo;
        private BufferedGrid btGrid;

        private BtSnapshot btSnap;
        private bool btLoading = false;
        private bool btSuppress = false;
        private int btGen = 0;

        public PageWireless(AppState state) : base(state)
        {
            Size = new Size(900, 600);
            BuildTop();
            BuildWifi();
            BuildBt();
            Controls.Add(bodyWifi);
            Controls.Add(bodyBt);
            Controls.Add(lblTopInfo);
            Controls.Add(segBt);
            Controls.Add(segWifi);
            ApplyTab();
            LayoutBody();
        }

        public override void OnActivated()
        {
            if (subTab == 0) { if (!wifiLoading) RefreshWifiAsync(true); }
            else { if (!btLoading) RefreshBtAsync(); }
        }

        public void ShotPrepare(int tab)
        {
            SwitchTab(tab);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBody();
        }

        private void LayoutBody()
        {
            if (bodyWifi == null || bodyBt == null || lblTopInfo == null) return;
            int w = Math.Max(100, Width);
            int h = Math.Max(100, Height - 44);
            bodyWifi.SetBounds(0, 44, w, h);
            bodyBt.SetBounds(0, 44, w, h);
            lblTopInfo.SetBounds(Math.Max(0, w - 360), 8, 352, 22);
        }

        // ============================================================
        //  顶部分段切换
        // ============================================================
        private void BuildTop()
        {
            segWifi = new FlatButton("Wi-Fi 无线网络", ButtonKind.SegmentOn, IconKind.Wifi, 158, 34);
            segWifi.Location = new Point(0, 0);
            segWifi.Click += delegate { SwitchTab(0); };
            segBt = new FlatButton("蓝牙设备", ButtonKind.Secondary, IconKind.Bluetooth, 132, 34);
            segBt.Location = new Point(166, 0);
            segBt.Click += delegate { SwitchTab(1); };

            lblTopInfo = new Label();
            lblTopInfo.AutoSize = false;
            lblTopInfo.UseMnemonic = false;
            lblTopInfo.Font = Theme.FSmall;
            lblTopInfo.ForeColor = Theme.TextMuted;
            lblTopInfo.BackColor = Theme.Bg;
            lblTopInfo.TextAlign = ContentAlignment.MiddleRight;
            lblTopInfo.Text = "Wi-Fi 管理 · 蓝牙管理";
        }

        private void SwitchTab(int idx)
        {
            if (idx != 0 && idx != 1) idx = 0;
            bool changed = idx != subTab;
            subTab = idx;
            ApplyTab();
            if (!changed) return;
            if (subTab == 0) { if (!wifiLoading) RefreshWifiAsync(true); }
            else { if (!btLoading) RefreshBtAsync(); }
        }

        private void ApplyTab()
        {
            segWifi.SetKind(subTab == 0 ? ButtonKind.SegmentOn : ButtonKind.Secondary);
            segBt.SetKind(subTab == 1 ? ButtonKind.SegmentOn : ButtonKind.Secondary);
            bodyWifi.Visible = subTab == 0;
            bodyBt.Visible = subTab == 1;
            if (subTab == 0) bodyWifi.BringToFront(); else bodyBt.BringToFront();
        }

        internal static string OneLine(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Replace("\r", " ").Replace("\n", " ").Trim();
            while (t.IndexOf("  ") >= 0) t = t.Replace("  ", " ");
            if (t.Length > max) t = t.Substring(0, max) + "…";
            return t;
        }

        // ============================================================
        //  Wi-Fi 面板
        // ============================================================
        private void BuildWifi()
        {
            bodyWifi = new Panel();
            bodyWifi.BackColor = Theme.Bg;

            wifiCard = new DoubleBufferedPanel();
            wifiCard.Dock = DockStyle.Top;
            wifiCard.Height = 112;
            wifiCard.BackColor = Theme.Card;
            Ui.Card(wifiCard);
            wifiCard.Paint += PaintWifiCard;
            wifiCard.Resize += delegate
            {
                int w = wifiCard.Width;
                lblWifiToggle.SetBounds(Math.Max(0, w - 70 - 100), 10, 96, 28);
                tglWifi.SetBounds(Math.Max(0, w - 70), 13, 42, 22);
                wifiCard.Invalidate();
            };

            lblWifiToggle = new Label();
            lblWifiToggle.AutoSize = false;
            lblWifiToggle.UseMnemonic = false;
            lblWifiToggle.Text = "Wi-Fi 开关";
            lblWifiToggle.Font = Theme.FSmallBold;
            lblWifiToggle.ForeColor = Theme.TextSub;
            lblWifiToggle.BackColor = Theme.Card;
            lblWifiToggle.TextAlign = ContentAlignment.MiddleRight;
            wifiCard.Controls.Add(lblWifiToggle);

            tglWifi = new ToggleSwitch();
            tglWifi.BackColor = Theme.Card;
            tglWifi.CheckedChanged += delegate { if (wifiSuppress) return; OnWifiToggle(); };
            wifiCard.Controls.Add(tglWifi);

            // 工具条
            wifiBar = new Panel();
            wifiBar.Dock = DockStyle.Top;
            wifiBar.Height = 50;
            wifiBar.BackColor = Theme.Bg;

            btnWifiRefresh = new FlatButton("刷新", ButtonKind.Secondary, IconKind.Refresh, 96, 32);
            btnWifiRefresh.Location = new Point(0, 9);
            btnWifiRefresh.Click += delegate { RefreshWifiAsync(true); };
            wifiBar.Controls.Add(btnWifiRefresh);

            btnWifiConnect = new FlatButton("连接", ButtonKind.Primary, IconKind.Play, 94, 32);
            btnWifiConnect.Location = new Point(106, 9);
            btnWifiConnect.Click += delegate { OnWifiConnect(); };
            wifiBar.Controls.Add(btnWifiConnect);

            btnWifiDisconnect = new FlatButton("断开连接", ButtonKind.Secondary, IconKind.Close, 116, 32);
            btnWifiDisconnect.Location = new Point(210, 9);
            btnWifiDisconnect.Click += delegate { OnWifiDisconnect(); };
            wifiBar.Controls.Add(btnWifiDisconnect);

            btnWifiForget = new FlatButton("忘记此网络", ButtonKind.SoftDanger, IconKind.Trash, 128, 32);
            btnWifiForget.Location = new Point(336, 9);
            btnWifiForget.Click += delegate { OnWifiForget(); };
            wifiBar.Controls.Add(btnWifiForget);

            btnWifiSaved = new FlatButton("已保存的网络", ButtonKind.Secondary, IconKind.Lock, 144, 32);
            btnWifiSaved.Location = new Point(474, 9);
            btnWifiSaved.Click += delegate { OnWifiSaved(); };
            wifiBar.Controls.Add(btnWifiSaved);

            btnWifiSettings = new FlatButton("打开系统 Wi-Fi 设置", ButtonKind.Link, IconKind.Gear, 168, 32);
            btnWifiSettings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnWifiSettings.Click += delegate { OpenWindowsSettings("ms-settings:network-wifi"); };
            wifiBar.Controls.Add(btnWifiSettings);
            wifiBar.Resize += delegate
            {
                btnWifiSettings.Location = new Point(Math.Max(0, wifiBar.Width - btnWifiSettings.Width), 9);
            };

            lblWifiInfo = new Label();
            lblWifiInfo.Dock = DockStyle.Top;
            lblWifiInfo.Height = 26;
            lblWifiInfo.AutoSize = false;
            lblWifiInfo.UseMnemonic = false;
            lblWifiInfo.Font = Theme.FSmall;
            lblWifiInfo.ForeColor = Theme.TextSub;
            lblWifiInfo.BackColor = Theme.Bg;
            lblWifiInfo.TextAlign = ContentAlignment.MiddleLeft;
            lblWifiInfo.AutoEllipsis = true;
            lblWifiInfo.Text = "尚未读取无线网卡状态";
            lblWifiInfo.Padding = new Padding(2, 0, 0, 0);

            wifiGrid = new BufferedGrid();
            GridStyle.Apply(wifiGrid);
            wifiGrid.Dock = DockStyle.Fill;
            wifiGrid.RowTemplate.Height = 36;
            wifiGrid.MultiSelect = false;
            wifiGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            AddGridCol(wifiGrid, "状态", 100, DataGridViewAutoSizeColumnMode.None, 90);
            AddGridCol(wifiGrid, "SSID", 200, DataGridViewAutoSizeColumnMode.Fill, 150);
            AddGridCol(wifiGrid, "信号", 86, DataGridViewAutoSizeColumnMode.None, 70);
            AddGridCol(wifiGrid, "频段", 90, DataGridViewAutoSizeColumnMode.None, 80);
            AddGridCol(wifiGrid, "信道", 70, DataGridViewAutoSizeColumnMode.None, 56);
            AddGridCol(wifiGrid, "安全类型", 190, DataGridViewAutoSizeColumnMode.None, 140);
            wifiGrid.CellPainting += WifiGrid_CellPainting;
            wifiGrid.SelectionChanged += delegate { UpdateWifiButtons(); };
            wifiGrid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) OnWifiConnect(); };
            wifiGrid.CellToolTipTextNeeded += delegate(object s, DataGridViewCellToolTipTextNeededEventArgs e)
            {
                if (e.RowIndex < 0 || e.RowIndex >= wifiGrid.Rows.Count) return;
                WifiNetwork n = wifiGrid.Rows[e.RowIndex].Tag as WifiNetwork;
                if (n == null) return;
                e.ToolTipText = "SSID：" + n.Ssid + "\n安全：" + n.SecurityText + (n.Cipher.Length > 0 ? " / " + n.Cipher : "")
                    + "\n信号：" + n.SignalText + "（" + n.SignalLevel + "） · 频段：" + n.BandText + " · 信道：" + n.ChannelText
                    + "\n热点数量（BSSID）：" + n.BssidCount + (wifiProfiles.Contains(n.Ssid) ? "\n已在本机保存配置（可直接连接）" : "\n尚未保存配置（连接时需输入密码）");
            };

            // 停靠顺序：先 Fill 的表格，再依次加 Top 控件（后加的在最上方）
            bodyWifi.Controls.Add(wifiGrid);
            bodyWifi.Controls.Add(lblWifiInfo);
            bodyWifi.Controls.Add(wifiBar);
            bodyWifi.Controls.Add(wifiCard);
        }

        private static void AddGridCol(DataGridView g, string header, int width, DataGridViewAutoSizeColumnMode mode, int minWidth)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = header;
            c.Width = width;
            c.AutoSizeMode = mode;
            c.MinimumWidth = minWidth;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            g.Columns.Add(c);
        }

        private void PaintWifiCard(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = wifiCard.ClientRectangle;
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, r);
            int rightLimit = Math.Max(120, r.Width - 190);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            IconDraw.Draw(g, IconKind.Wifi, new RectangleF(20, 15, 16, 16), Theme.Primary, 1.6f);
            if (wifiCur == null)
            {
                TextRenderer.DrawText(g, "未检测到无线网卡", Theme.FBodyBold, new Rectangle(44, 11, rightLimit - 44, 24), Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, wifiLoading && wifiIfaces.Count == 0 ? "正在读取无线网卡信息…" : (wifiNoAdapterMsg.Length > 0 ? OneLine(wifiNoAdapterMsg, 90) : "本机没有安装 Wi-Fi 无线网卡，或无线网卡已在设备管理器中被禁用。"),
                    Theme.FSmall, new Rectangle(20, 42, r.Width - 40, 20), Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, "没有无线网卡时，下面的附近网络列表为空属正常现象；仍可使用「网络配置」页管理有线网卡。",
                    Theme.FSmall, new Rectangle(20, 68, r.Width - 40, 20), Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }

            WifiInterfaceInfo w = wifiCur;
            Size ts = TextRenderer.MeasureText(w.Name, Theme.FBodyBold);
            int nameW = Math.Min(rightLimit - 48, ts.Width + 4);
            TextRenderer.DrawText(g, w.Name, Theme.FBodyBold, new Rectangle(44, 11, nameW, 24), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // 状态胶囊
            string capText; Color capFill, capBorder, capFore;
            if (w.Connected) { capText = "已连接"; capFill = Theme.OkSoft; capBorder = Theme.OkBorder; capFore = Theme.Ok; }
            else if (w.StateText == "未连接") { capText = "未连接"; capFill = Color.FromArgb(241, 243, 245); capBorder = Color.FromArgb(225, 229, 234); capFore = Theme.TextSub; }
            else { capText = w.StateText; capFill = Theme.WarnSoft; capBorder = Theme.WarnBorder; capFore = Theme.Warn; }
            int capX = 44 + nameW + 8;
            int capW = TextRenderer.MeasureText(capText, Theme.FSmallBold).Width + 18;
            if (capX + capW < rightLimit + 120)
                Ui.Capsule(g, new RectangleF(capX, 14.5f, capW, 20), capFill, capBorder, capText, Theme.FSmallBold, capFore);

            string line2 = (w.Description.Length > 0 ? w.Description : "无线网卡")
                + (w.RadioType.Length > 0 ? " · " + w.RadioType : "")
                + (w.Mac.Length > 0 ? " · MAC " + w.Mac : "");
            TextRenderer.DrawText(g, line2, Theme.FSmall, new Rectangle(20, 38, rightLimit, 18), Theme.TextSub,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string line3;
            if (w.Connected)
            {
                line3 = "SSID：" + w.Ssid
                    + " · 信号 " + (w.Signal >= 0 ? w.Signal + "%" : "—")
                    + (w.BandText.Length > 0 ? " · " + w.BandText : "")
                    + (w.Channel > 0 ? " / 信道 " + w.Channel : "")
                    + (w.RxRate.Length > 0 ? " · 速率 " + w.RxRate + " Mbps" : "")
                    + (w.Authentication.Length > 0 ? " · " + w.Authentication : "");
            }
            else
            {
                line3 = "当前未连接 Wi-Fi" + (w.Profile.Length > 0 ? " · 上次使用的配置：" + w.Profile : "");
            }
            TextRenderer.DrawText(g, line3, Theme.FSmall, new Rectangle(20, 60, r.Width - 40, 18), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string line4 = "无线电：" + w.RadioText
                + (!w.RadioHwOn && w.RadioStatusKnown ? "（请打开笔记本/键盘上的飞行模式或硬件无线开关）"
                   : (!w.RadioSwOn && w.RadioStatusKnown ? "（打开右上角「Wi-Fi 开关」即可开启）" : ""));
            TextRenderer.DrawText(g, line4, Theme.FSmall, new Rectangle(20, 82, rightLimit, 18),
                w.RadioStatusKnown && (!w.RadioHwOn || !w.RadioSwOn) ? Theme.Warn : Theme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private WifiNetwork SelectedWifi
        {
            get
            {
                if (wifiGrid.CurrentRow == null) return null;
                if (!wifiGrid.CurrentRow.Selected && wifiGrid.SelectedRows.Count == 0) return null;
                return wifiGrid.CurrentRow.Tag as WifiNetwork;
            }
        }

        private void UpdateWifiButtons()
        {
            bool busy = wifiLoading;
            WifiNetwork sel = SelectedWifi;
            bool radioKnown = wifiCur != null && wifiCur.RadioStatusKnown;
            bool radioOn = radioKnown && wifiCur.RadioHwOn && wifiCur.RadioSwOn;

            wifiSuppress = true;
            tglWifi.Checked = radioOn;
            tglWifi.Enabled = radioKnown && wifiCur.RadioHwOn && !busy;
            wifiSuppress = false;

            btnWifiRefresh.Enabled = !busy;
            btnWifiConnect.Enabled = !busy && wifiCur != null && sel != null && radioOn;
            btnWifiDisconnect.Enabled = !busy && wifiCur != null && wifiCur.Connected;
            btnWifiForget.Enabled = !busy && wifiCur != null && sel != null && wifiProfiles.Contains(sel.Ssid);
            btnWifiSaved.Enabled = !busy && wifiCur != null;
            btnWifiSettings.Enabled = true;
            wifiGrid.Enabled = !busy;
        }

        private void SetWifiBusy(bool busy)
        {
            wifiLoading = busy;
            UpdateWifiButtons();
        }

        private void RefreshWifiAsync(bool scan)
        {
            int gen = ++wifiGen;
            wifiLoading = true;
            UpdateWifiButtons();
            lblWifiInfo.ForeColor = Theme.TextSub;
            lblWifiInfo.Text = scan ? "正在读取无线网卡并扫描附近 Wi-Fi（约 1~3 秒）…" : "正在读取无线网卡状态…";
            Status("正在读取无线网络信息…");
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                string raw;
                List<WifiInterfaceInfo> ifs = WirelessCore.GetInterfaces(out raw);
                WifiInterfaceInfo cur = ifs.Count > 0 ? ifs[0] : null;
                string err = "";
                List<WifiNetwork> nets = new List<WifiNetwork>();
                List<string> profs = new List<string>();
                if (cur != null)
                {
                    string po;
                    profs = WirelessCore.GetProfileNames(out po);
                    nets = WirelessCore.ScanNetworks(out err);
                    if (cur.RadioStatusKnown && !cur.RadioHwOn) err = "无线网卡硬件开关已关闭：请先打开笔记本/键盘上的无线开关或关闭飞行模式。";
                    else if (cur.RadioStatusKnown && !cur.RadioSwOn) err = "Wi-Fi 开关已关闭：打开右上角的「Wi-Fi 开关」后会重新扫描附近网络。";
                }
                else
                {
                    err = raw;
                }
                PostWifi(gen, delegate
                {
                    wifiIfaces = ifs;
                    wifiCur = cur;
                    wifiIfaceName = cur != null ? cur.Name : "";
                    wifiNets = nets;
                    wifiProfiles = profs;
                    wifiScanMsg = err;
                    wifiNoAdapterMsg = cur == null ? NetConfig.CleanOutput(err) : "";
                    wifiScanErr = false;
                    wifiLoading = false;
                    UpdateWifiUi(true, true, false);
                    if (cur == null) Status("未检测到无线网卡");
                    else if (err.Length > 0) Status(err);
                    else StatusOk("已扫描到 " + nets.Count + " 个无线网络");
                });
            });
        }

        private void UpdateWifiUi(bool rebuildGrid, bool updateInfo, bool fromAction)
        {
            UpdateWifiButtons();
            if (wifiCard != null) wifiCard.Invalidate();
            if (lblTopInfo != null)
            {
                string s = "无线网卡 " + (wifiCur != null ? "1 块（" + wifiCur.Name + "）" : "未检测到");
                if (btSnap != null) s += "  ·  蓝牙 " + (btSnap.Bluetooth.Present ? "1 个" : "未检测到");
                lblTopInfo.Text = s;
            }
            if (updateInfo)
            {
                if (wifiCur == null)
                {
                    lblWifiInfo.Text = "未检测到无线网卡：" + OneLine(wifiNoAdapterMsg, 80);
                    lblWifiInfo.ForeColor = Theme.Warn;
                }
                else if (wifiScanMsg.Length > 0)
                {
                    lblWifiInfo.Text = wifiScanMsg;
                    lblWifiInfo.ForeColor = wifiScanErr ? Theme.Danger : Theme.Warn;
                }
                else
                {
                    lblWifiInfo.Text = "共发现 " + wifiNets.Count + " 个无线网络（已保存配置 " + wifiProfiles.Count + " 个）· 更新于 " + DateTime.Now.ToString("HH:mm:ss") + " · 选中后点「连接」或双击该行";
                    lblWifiInfo.ForeColor = Theme.TextSub;
                }
            }
            if (rebuildGrid)
            {
                wifiGrid.SuspendLayout();
                wifiGrid.Rows.Clear();
                wifiGrid.ClearSelection();
                int connectedRow = -1;
                for (int i = 0; i < wifiNets.Count; i++)
                {
                    WifiNetwork n = wifiNets[i];
                    string sec = n.SecurityText + (n.Cipher.Length > 0 ? " / " + n.Cipher : "");
                    int idx = wifiGrid.Rows.Add(new object[] { "", n.Ssid, n.SignalText, n.BandText, n.ChannelText, sec });
                    wifiGrid.Rows[idx].Tag = n;
                    if (wifiCur != null && wifiCur.Connected && string.Equals(n.Ssid, wifiCur.Ssid, StringComparison.OrdinalIgnoreCase)) connectedRow = idx;
                }
                wifiGrid.ResumeLayout();
                if (connectedRow >= 0)
                {
                    wifiGrid.ClearSelection();
                    wifiGrid.Rows[connectedRow].Selected = true;
                    wifiGrid.CurrentCell = wifiGrid.Rows[connectedRow].Cells[1];
                }
                else if (wifiGrid.Rows.Count > 0)
                {
                    wifiGrid.ClearSelection();
                    wifiGrid.Rows[0].Selected = true;
                    wifiGrid.CurrentCell = wifiGrid.Rows[0].Cells[1];
                }
                wifiGrid.Invalidate();
            }
        }

        private void PostWifi(int gen, Action act)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (IsDisposed || gen != wifiGen) return;
                    act();
                }));
            }
            catch { }
        }

        private void WifiGrid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) { GridStyle.PaintHeader(wifiGrid, e); return; }
            if (e.ColumnIndex < 0) { e.Handled = true; return; }
            DataGridViewRow row = wifiGrid.Rows[e.RowIndex];
            WifiNetwork n = row.Tag as WifiNetwork;
            if (n == null) { e.Handled = true; return; }
            Graphics g = e.Graphics;
            Rectangle b = e.CellBounds;
            bool sel = row.Selected;
            Color bg = sel ? Theme.RowSel : Theme.Card;
            using (SolidBrush br = new SolidBrush(bg)) g.FillRectangle(br, b);
            using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
            if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, b.Left, b.Top, 3, b.Height - 1);
            Rectangle tr = new Rectangle(b.X + 10, b.Y, b.Width - 14, b.Height);
            TextFormatFlags tf = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

            bool connected = wifiCur != null && wifiCur.Connected && string.Equals(n.Ssid, wifiCur.Ssid, StringComparison.OrdinalIgnoreCase);
            bool saved = wifiProfiles.Contains(n.Ssid);

            switch (e.ColumnIndex)
            {
                case 0:
                    if (connected) DrawPill(g, b, "已连接", Theme.OkSoft, Theme.OkBorder, Theme.Ok);
                    else if (saved) DrawPill(g, b, "已保存", Theme.PrimarySoft, Theme.PrimaryBorder, Theme.Primary);
                    else DrawPill(g, b, "未保存", Color.FromArgb(241, 243, 245), Color.FromArgb(225, 229, 234), Theme.TextSub);
                    break;
                case 1:
                    TextRenderer.DrawText(g, n.Ssid, connected ? Theme.FBodyBold : Theme.FBody, tr, sel ? Theme.Primary : Theme.TextMain, tf);
                    break;
                case 2:
                    Color sc = Theme.TextSub;
                    if (n.Signal >= 75) sc = Theme.Ok;
                    else if (n.Signal >= 50) sc = Theme.Primary;
                    else if (n.Signal >= 25) sc = Theme.Warn;
                    else if (n.Signal >= 0) sc = Theme.Danger;
                    TextRenderer.DrawText(g, n.SignalText, Theme.FBodyBold, tr, sc, tf);
                    break;
                case 3:
                    TextRenderer.DrawText(g, n.BandText, Theme.FBody, tr, Theme.TextMain, tf);
                    break;
                case 4:
                    TextRenderer.DrawText(g, n.ChannelText, Theme.FBody, tr, Theme.TextMain, tf);
                    break;
                case 5:
                    TextRenderer.DrawText(g, n.SecurityText + (n.Cipher.Length > 0 ? " / " + n.Cipher : ""), Theme.FSmall, tr, Theme.TextSub, tf);
                    break;
            }
            e.Handled = true;
        }

        private static void DrawPill(Graphics g, Rectangle b, string text, Color fill, Color border, Color fore)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Size ts = TextRenderer.MeasureText(text, Theme.FSmallBold);
            float w = Math.Min(b.Width - 16, ts.Width + 18);
            if (w < 36) w = b.Width - 16;
            Ui.Capsule(g, new RectangleF(b.X + 10, b.Y + (b.Height - 20) / 2f + 0.5f, w, 20), fill, border, text, Theme.FSmallBold, fore);
        }

        // ---------------- Wi-Fi 写操作 ----------------
        private void OnWifiToggle()
        {
            if (wifiLoading || wifiSuppress) return;
            if (wifiCur == null || !wifiCur.RadioStatusKnown) { UpdateWifiButtons(); return; }
            bool target = tglWifi.Checked;
            if (!target && wifiCur.Connected)
            {
                bool ok = ConfirmDialog.Show(this, "关闭 Wi-Fi 开关", "关闭 Wi-Fi 开关？",
                    "关闭无线电后，无线网卡 \"" + wifiCur.Name + "\" 将断开当前的 Wi-Fi 连接（" + wifiCur.Ssid + "）。\n稍后可在本页右上角重新打开。",
                    "关闭 Wi-Fi", true);
                if (!ok) { UpdateWifiButtons(); return; }
            }
            int gen = ++wifiGen;
            bool on = target;
            wifiLoading = true;
            UpdateWifiButtons();
            lblWifiInfo.ForeColor = Theme.TextSub;
            lblWifiInfo.Text = on ? "正在打开 Wi-Fi 开关…" : "正在关闭 Wi-Fi 开关…";
            Status(lblWifiInfo.Text);
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                string stMsg;
                bool ok = WirelessCore.SetRadio("WiFi", on, out stMsg);
                if (ok) Thread.Sleep(2200);
                string raw;
                List<WifiInterfaceInfo> ifs = WirelessCore.GetInterfaces(out raw);
                WifiInterfaceInfo cur = ifs.Count > 0 ? ifs[0] : null;
                string err = "";
                List<WifiNetwork> nets = new List<WifiNetwork>();
                List<string> profs = new List<string>();
                if (cur != null)
                {
                    string po;
                    profs = WirelessCore.GetProfileNames(out po);
                    if (on) nets = WirelessCore.ScanNetworks(out err);
                    else err = "Wi-Fi 开关已关闭：打开右上角的「Wi-Fi 开关」后会重新扫描附近网络。";
                }
                PostWifi(gen, delegate
                {
                    wifiIfaces = ifs; wifiCur = cur; wifiIfaceName = cur != null ? cur.Name : "";
                    wifiNets = nets; wifiProfiles = profs; wifiScanMsg = err; wifiScanErr = false;
                    wifiLoading = false;
                    UpdateWifiUi(true, true, true);
                    if (ok)
                    {
                        bool nowOn = cur != null && cur.RadioStatusKnown && cur.RadioHwOn && cur.RadioSwOn;
                        if (on) { app.Store.Log("无线", "打开 Wi-Fi 开关"); if (nowOn) StatusOk("Wi-Fi 开关已打开"); else { StatusErr("Wi-Fi 开关未能打开：" + stMsg); } }
                        else { app.Store.Log("无线", "关闭 Wi-Fi 开关"); if (!nowOn) Status("Wi-Fi 开关已关闭"); else { StatusErr("Wi-Fi 开关未能关闭：" + stMsg); } }
                    }
                    else
                    {
                        StatusErr("切换 Wi-Fi 开关失败：" + stMsg);
                        ConfirmDialog.Alert(this, "切换 Wi-Fi 开关失败", "系统拒绝了本次切换：" + stMsg + "\n（部分无线网卡驱动不支持通过系统 API 开关无线电，请使用笔记本上的硬件开关/飞行模式。）", true);
                    }
                });
            });
        }

        private void OnWifiConnect()
        {
            if (wifiLoading) return;
            WifiNetwork n = SelectedWifi;
            if (n == null) { Status("请先在列表中选中一个无线网络"); return; }
            if (wifiCur == null) return;
            if (wifiCur.RadioStatusKnown && (!wifiCur.RadioHwOn || !wifiCur.RadioSwOn)) { StatusErr("Wi-Fi 开关未打开，请先打开右上角的 Wi-Fi 开关"); return; }

            bool saved = wifiProfiles.Contains(n.Ssid);
            string ssid = n.Ssid;
            string xml = null;
            if (saved)
            {
                bool ok = ConfirmDialog.Show(this, "连接 Wi-Fi", "连接到 \"" + ssid + "\"？",
                    "将使用本机已保存的配置连接该网络。\n无线网卡：" + wifiCur.Name + (wifiCur.Connected ? "\n当前已连接：" + wifiCur.Ssid + "（连接后将切换）" : ""),
                    "立即连接", false);
                if (!ok) return;
            }
            else
            {
                string a = (n.Auth ?? "").ToLowerInvariant();
                bool isOpen = a.Length == 0 || a.IndexOf("open") >= 0 || a.IndexOf("开放") >= 0 || a.IndexOf("none") >= 0;
                string pwd = "";
                if (!isOpen)
                {
                    if (a.IndexOf("enterprise") >= 0 || a.IndexOf("企业") >= 0 || a.IndexOf("wpa3") >= 0)
                    {
                        string dummy;
                        WirelessCore.BuildWifiXml(ssid, n.Auth, n.Cipher, "", out dummy);
                        ConfirmDialog.Alert(this, "该网络需要手动连接", (dummy.Length > 0 ? dummy : "该网络安全类型暂不支持一键连接。") + "\n\n网络：" + ssid + "（" + n.SecurityText + "）", false);
                        return;
                    }
                    pwd = WifiPasswordDialog.Show(this, ssid, n.SecurityText);
                    if (pwd == null) return;
                }
                string err;
                xml = WirelessCore.BuildWifiXml(ssid, n.Auth, n.Cipher, pwd, out err);
                if (xml == null)
                {
                    ConfirmDialog.Alert(this, "无法创建连接配置", err + "\n\n网络：" + ssid, true);
                    return;
                }
                bool ok = ConfirmDialog.Show(this, "连接 Wi-Fi", "连接到 \"" + ssid + "\"？",
                    "该网络尚未保存配置。将创建新的无线配置" + (isOpen ? "（开放网络，无密码）" : "（密码将保存到本机系统 Wi-Fi 配置）") + "，然后连接该网络。\n无线网卡：" + wifiCur.Name,
                    "连接并保存", false);
                if (!ok) return;
            }
            DoConnect(n, saved, xml);
        }

        private void DoConnect(WifiNetwork n, bool saved, string xml)
        {
            int gen = ++wifiGen;
            string ssid = n.Ssid;
            wifiLoading = true;
            UpdateWifiButtons();
            lblWifiInfo.ForeColor = Theme.TextSub;
            lblWifiInfo.Text = "正在连接 \"" + ssid + "\"…";
            Status("正在连接 Wi-Fi：" + ssid);
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                bool ok = true;
                string outMsg = "";
                if (!saved)
                {
                    if (!WirelessCore.AddProfileFromXml(xml, wifiIfaceName, out outMsg)) ok = false;
                }
                if (ok)
                {
                    string cout;
                    if (!WirelessCore.Connect(wifiIfaceName, ssid, out cout)) { ok = false; outMsg = cout; }
                    else outMsg = cout;
                }
                bool connected = false;
                if (ok)
                {
                    for (int i = 0; i < 7; i++)
                    {
                        Thread.Sleep(900);
                        string raw;
                        List<WifiInterfaceInfo> ifs = WirelessCore.GetInterfaces(out raw);
                        WifiInterfaceInfo c = ifs.Count > 0 ? ifs[0] : null;
                        if (c != null && c.Connected && string.Equals(c.Ssid, ssid, StringComparison.OrdinalIgnoreCase)) { connected = true; break; }
                    }
                }
                // 回读最终状态
                string raw2;
                List<WifiInterfaceInfo> ifs2 = WirelessCore.GetInterfaces(out raw2);
                WifiInterfaceInfo cur2 = ifs2.Count > 0 ? ifs2[0] : null;
                string err = "";
                List<WifiNetwork> nets = new List<WifiNetwork>();
                List<string> profs = new List<string>();
                if (cur2 != null)
                {
                    string po;
                    profs = WirelessCore.GetProfileNames(out po);
                    nets = WirelessCore.ScanNetworks(out err);
                }
                PostWifi(gen, delegate
                {
                    wifiIfaces = ifs2; wifiCur = cur2; wifiIfaceName = cur2 != null ? cur2.Name : "";
                    wifiNets = nets; wifiProfiles = profs; wifiScanMsg = err; wifiScanErr = false;
                    wifiLoading = false;
                    UpdateWifiUi(true, true, true);
                    if (connected)
                    {
                        app.Store.Log("无线", "连接 Wi-Fi：" + ssid);
                        StatusOk("已连接到 Wi-Fi：" + ssid);
                    }
                    else
                    {
                        StatusErr("连接 Wi-Fi 失败：" + ssid);
                        ConfirmDialog.Alert(this, "尚未连接成功", "连接 \"" + ssid + "\" 未能成功。\n\n系统返回：\n" + OneLine(NetConfig.CleanOutput(outMsg), 300)
                            + "\n\n可尝试：关闭再打开右上角 Wi-Fi 开关、靠近路由器，或点击「打开系统 Wi-Fi 设置」在系统列表里连接。", true);
                    }
                });
            });
        }

        private void OnWifiDisconnect()
        {
            if (wifiLoading || wifiCur == null || !wifiCur.Connected) return;
            string ssid = wifiCur.Ssid;
            bool ok = ConfirmDialog.Show(this, "断开 Wi-Fi", "断开当前的 Wi-Fi 连接？",
                "将断开无线网卡 \"" + wifiCur.Name + "\" 当前的连接（" + ssid + "）。\n已保存的 Wi-Fi 配置不会被删除，之后可以随时重新连接。",
                "断开连接", false);
            if (!ok) return;
            int gen = ++wifiGen;
            wifiLoading = true;
            UpdateWifiButtons();
            lblWifiInfo.ForeColor = Theme.TextSub;
            lblWifiInfo.Text = "正在断开 \"" + ssid + "\"…";
            Status("正在断开 Wi-Fi：" + ssid);
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                string outMsg;
                bool dok = WirelessCore.Disconnect(wifiIfaceName, out outMsg);
                Thread.Sleep(1200);
                string raw;
                List<WifiInterfaceInfo> ifs = WirelessCore.GetInterfaces(out raw);
                WifiInterfaceInfo cur = ifs.Count > 0 ? ifs[0] : null;
                string err = "";
                List<WifiNetwork> nets = new List<WifiNetwork>();
                List<string> profs = new List<string>();
                if (cur != null)
                {
                    string po;
                    profs = WirelessCore.GetProfileNames(out po);
                    nets = WirelessCore.ScanNetworks(out err);
                }
                PostWifi(gen, delegate
                {
                    wifiIfaces = ifs; wifiCur = cur; wifiIfaceName = cur != null ? cur.Name : "";
                    wifiNets = nets; wifiProfiles = profs; wifiScanMsg = err; wifiScanErr = false;
                    wifiLoading = false;
                    UpdateWifiUi(true, true, true);
                    if (dok || (cur != null && !cur.Connected))
                    {
                        app.Store.Log("无线", "断开 Wi-Fi：" + ssid);
                        StatusOk("已断开 Wi-Fi：" + ssid);
                    }
                    else
                    {
                        StatusErr("断开 Wi-Fi 失败：" + OneLine(outMsg, 80));
                    }
                });
            });
        }

        private void OnWifiForget()
        {
            if (wifiLoading) return;
            WifiNetwork n = SelectedWifi;
            if (n == null) return;
            string ssid = n.Ssid;
            if (!wifiProfiles.Contains(ssid)) { Status("该网络尚未保存配置，无需忘记"); return; }
            bool ok = ConfirmDialog.Show(this, "忘记网络", "忘记网络 \"" + ssid + "\"？",
                "将删除该网络在本机保存的 Wi-Fi 配置（包含已保存的密码）。\n此操作不可撤销" + (wifiCur != null && wifiCur.Connected && string.Equals(wifiCur.Ssid, ssid, StringComparison.OrdinalIgnoreCase) ? "；当前正在使用该网络，删除后也会断开连接" : "") + "。",
                "忘记此网络", true);
            if (!ok) return;
            int gen = ++wifiGen;
            wifiLoading = true;
            UpdateWifiButtons();
            lblWifiInfo.ForeColor = Theme.TextSub;
            lblWifiInfo.Text = "正在删除 \"" + ssid + "\" 的配置…";
            Status("正在删除 Wi-Fi 配置：" + ssid);
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                string outMsg;
                bool dok = WirelessCore.DeleteProfile(wifiIfaceName, ssid, out outMsg);
                Thread.Sleep(400);
                string raw;
                List<WifiInterfaceInfo> ifs = WirelessCore.GetInterfaces(out raw);
                WifiInterfaceInfo cur = ifs.Count > 0 ? ifs[0] : null;
                string err = "";
                List<WifiNetwork> nets = new List<WifiNetwork>();
                List<string> profs = new List<string>();
                if (cur != null)
                {
                    string po;
                    profs = WirelessCore.GetProfileNames(out po);
                    nets = WirelessCore.ScanNetworks(out err);
                }
                PostWifi(gen, delegate
                {
                    wifiIfaces = ifs; wifiCur = cur; wifiIfaceName = cur != null ? cur.Name : "";
                    wifiNets = nets; wifiProfiles = profs; wifiScanMsg = err; wifiScanErr = false;
                    wifiLoading = false;
                    UpdateWifiUi(true, true, true);
                    if (!profs.Contains(ssid))
                    {
                        app.Store.Log("无线", "忘记 Wi-Fi 网络：" + ssid);
                        StatusOk("已忘记网络：" + ssid);
                    }
                    else
                    {
                        StatusErr("删除 Wi-Fi 配置失败：" + OneLine(outMsg, 80));
                        ConfirmDialog.Alert(this, "删除 Wi-Fi 配置失败", "删除 \"" + ssid + "\" 的配置失败：\n" + OneLine(outMsg, 300), true);
                    }
                });
            });
        }

        private void OnWifiSaved()
        {
            if (wifiCur == null) return;
            using (WifiProfilesDialog d = new WifiProfilesDialog(wifiIfaceName))
            {
                d.ShowDialog(this);
                if (d.Changed && !wifiLoading) RefreshWifiAsync(true);
            }
        }

        // ============================================================
        //  蓝牙面板
        // ============================================================
        private void BuildBt()
        {
            bodyBt = new Panel();
            bodyBt.BackColor = Theme.Bg;

            btCard = new DoubleBufferedPanel();
            btCard.Dock = DockStyle.Top;
            btCard.Height = 112;
            btCard.BackColor = Theme.Card;
            Ui.Card(btCard);
            btCard.Paint += PaintBtCard;
            btCard.Resize += delegate
            {
                int w = btCard.Width;
                lblBtToggle.SetBounds(Math.Max(0, w - 70 - 100), 10, 96, 28);
                tglBt.SetBounds(Math.Max(0, w - 70), 13, 42, 22);
                btCard.Invalidate();
            };

            lblBtToggle = new Label();
            lblBtToggle.AutoSize = false;
            lblBtToggle.UseMnemonic = false;
            lblBtToggle.Text = "蓝牙开关";
            lblBtToggle.Font = Theme.FSmallBold;
            lblBtToggle.ForeColor = Theme.TextSub;
            lblBtToggle.BackColor = Theme.Card;
            lblBtToggle.TextAlign = ContentAlignment.MiddleRight;
            btCard.Controls.Add(lblBtToggle);

            tglBt = new ToggleSwitch();
            tglBt.BackColor = Theme.Card;
            tglBt.CheckedChanged += delegate { if (btSuppress) return; OnBtToggle(); };
            btCard.Controls.Add(tglBt);

            btBar = new Panel();
            btBar.Dock = DockStyle.Top;
            btBar.Height = 50;
            btBar.BackColor = Theme.Bg;

            btnBtRefresh = new FlatButton("刷新设备", ButtonKind.Secondary, IconKind.Refresh, 112, 32);
            btnBtRefresh.Location = new Point(0, 9);
            btnBtRefresh.Click += delegate { RefreshBtAsync(); };
            btBar.Controls.Add(btnBtRefresh);

            btnBtCopy = new FlatButton("复制设备地址", ButtonKind.Secondary, IconKind.Document, 144, 32);
            btnBtCopy.Location = new Point(122, 9);
            btnBtCopy.Click += delegate { OnCopyBtAddress(); };
            btBar.Controls.Add(btnBtCopy);

            btnBtSettings = new FlatButton("打开系统蓝牙设置", ButtonKind.Link, IconKind.Gear, 168, 32);
            btnBtSettings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnBtSettings.Click += delegate { OpenWindowsSettings("ms-settings:bluetooth"); };
            btBar.Controls.Add(btnBtSettings);
            btBar.Resize += delegate
            {
                btnBtSettings.Location = new Point(Math.Max(0, btBar.Width - btnBtSettings.Width), 9);
            };

            lblBtInfo = new Label();
            lblBtInfo.Dock = DockStyle.Top;
            lblBtInfo.Height = 26;
            lblBtInfo.AutoSize = false;
            lblBtInfo.UseMnemonic = false;
            lblBtInfo.Font = Theme.FSmall;
            lblBtInfo.ForeColor = Theme.TextSub;
            lblBtInfo.BackColor = Theme.Bg;
            lblBtInfo.TextAlign = ContentAlignment.MiddleLeft;
            lblBtInfo.AutoEllipsis = true;
            lblBtInfo.Text = "尚未读取蓝牙状态";
            lblBtInfo.Padding = new Padding(2, 0, 0, 0);

            btGrid = new BufferedGrid();
            GridStyle.Apply(btGrid);
            btGrid.Dock = DockStyle.Fill;
            btGrid.RowTemplate.Height = 36;
            btGrid.MultiSelect = false;
            btGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            AddGridCol(btGrid, "状态", 100, DataGridViewAutoSizeColumnMode.None, 90);
            AddGridCol(btGrid, "设备名称", 240, DataGridViewAutoSizeColumnMode.Fill, 170);
            AddGridCol(btGrid, "蓝牙地址", 180, DataGridViewAutoSizeColumnMode.None, 160);
            AddGridCol(btGrid, "配对状态", 110, DataGridViewAutoSizeColumnMode.None, 96);
            btGrid.CellPainting += BtGrid_CellPainting;
            btGrid.SelectionChanged += delegate { UpdateBtButtons(); };
            btGrid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) OnCopyBtAddress(); };
            btGrid.CellToolTipTextNeeded += delegate(object s, DataGridViewCellToolTipTextNeededEventArgs e)
            {
                if (e.RowIndex < 0 || e.RowIndex >= btGrid.Rows.Count) return;
                BtDeviceInfo d = btGrid.Rows[e.RowIndex].Tag as BtDeviceInfo;
                if (d == null) return;
                e.ToolTipText = "设备：" + d.Name + "\n蓝牙地址：" + d.Address + "\n系统连接状态：" + (d.RawStatus.Length > 0 ? d.RawStatus : "未知")
                    + "\n配对：" + (d.Paired ? "已配对" : "未配对（仅在系统中被记住）") + "\n双击可复制蓝牙地址";
            };

            bodyBt.Controls.Add(btGrid);
            bodyBt.Controls.Add(lblBtInfo);
            bodyBt.Controls.Add(btBar);
            bodyBt.Controls.Add(btCard);
        }

        private void PaintBtCard(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = btCard.ClientRectangle;
            using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, r);
            int rightLimit = Math.Max(160, r.Width - 190);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            IconDraw.Draw(g, IconKind.Bluetooth, new RectangleF(20, 15, 16, 16), Theme.Primary, 1.6f);
            if (btSnap == null)
            {
                TextRenderer.DrawText(g, "蓝牙适配器", Theme.FBodyBold, new Rectangle(44, 11, 300, 24), Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, btLoading ? "正在读取蓝牙状态与设备列表（约 2~4 秒）…" : "点击右上角「蓝牙开关」或「刷新设备」开始读取",
                    Theme.FSmall, new Rectangle(20, 42, r.Width - 40, 20), Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }
            BtSnapshot s = btSnap;
            if (!s.Supported)
            {
                TextRenderer.DrawText(g, "蓝牙管理", Theme.FBodyBold, new Rectangle(44, 11, 300, 24), Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                Ui.Capsule(g, new RectangleF(140, 14.5f, 86, 20), Theme.WarnSoft, Theme.WarnBorder, "系统不支持", Theme.FSmallBold, Theme.Warn);
                TextRenderer.DrawText(g, "当前系统无法读取蓝牙无线电（需要 Windows 10 / 11）。", Theme.FSmall, new Rectangle(20, 42, r.Width - 40, 20), Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, OneLine(s.Error, 120), Theme.FSmall, new Rectangle(20, 68, r.Width - 40, 20), Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                return;
            }

            BtRadioInfo bt = s.Bluetooth;
            string title = bt.Present ? (bt.Name.Length > 0 ? bt.Name : "蓝牙适配器") : "未检测到蓝牙适配器";
            Size tsz = TextRenderer.MeasureText(title, Theme.FBodyBold);
            int titleW = Math.Min(200, tsz.Width + 4);
            TextRenderer.DrawText(g, title, Theme.FBodyBold, new Rectangle(44, 11, titleW, 24), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string capText; Color capFill, capBorder, capFore;
            if (!bt.Present) { capText = "未检测到"; capFill = Color.FromArgb(241, 243, 245); capBorder = Color.FromArgb(225, 229, 234); capFore = Theme.TextSub; }
            else if (bt.State == "On") { capText = "已开启"; capFill = Theme.OkSoft; capBorder = Theme.OkBorder; capFore = Theme.Ok; }
            else if (bt.State == "Off") { capText = "已关闭"; capFill = Color.FromArgb(241, 243, 245); capBorder = Color.FromArgb(225, 229, 234); capFore = Theme.TextSub; }
            else { capText = bt.StateText; capFill = Theme.WarnSoft; capBorder = Theme.WarnBorder; capFore = Theme.Warn; }
            int capW = TextRenderer.MeasureText(capText, Theme.FSmallBold).Width + 18;
            Ui.Capsule(g, new RectangleF(44 + titleW + 8, 14.5f, capW, 20), capFill, capBorder, capText, Theme.FSmallBold, capFore);

            int connected = 0, paired = 0;
            foreach (BtDeviceInfo d in s.Devices) { if (d.Connected) connected++; if (d.Paired) paired++; }
            string line2 = (s.AdapterAddress.Length > 0 ? "本机蓝牙地址：" + s.AdapterAddress + "  ·  " : "")
                + (bt.Present ? "设备 " + s.Devices.Count + " 台（已连接 " + connected + " · 已配对 " + paired + "）" : "请确认蓝牙模块已启用且驱动正常");
            TextRenderer.DrawText(g, line2, Theme.FSmall, new Rectangle(20, 38, rightLimit, 18), Theme.TextSub,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string line3;
            if (!bt.Present) line3 = "关闭蓝牙开关：将断开所有已连接的蓝牙设备（耳机、键鼠等）。";
            else if (bt.State == "Off") line3 = "蓝牙已关闭：打开右上角「蓝牙开关」后可查看已配对 / 已记住的设备。";
            else if (bt.State == "Disabled") line3 = "蓝牙被系统或硬件开关禁用：请检查飞行模式、硬件开关或设备管理器。";
            else line3 = "打开右上角「蓝牙开关」可快速开关蓝牙；配对/连接新设备请使用系统蓝牙设置。";
            TextRenderer.DrawText(g, line3, Theme.FSmall, new Rectangle(20, 60, r.Width - 40, 18), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string line4 = s.Error.Length > 0 ? "提示：" + OneLine(s.Error, 110) : "设备列表来自 Windows 蓝牙 API（已配对与系统记住的设备）· 更新于 " + DateTime.Now.ToString("HH:mm:ss");
            TextRenderer.DrawText(g, line4, Theme.FSmall, new Rectangle(20, 82, rightLimit, 18), s.Error.Length > 0 ? Theme.Warn : Theme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private BtDeviceInfo SelectedBt
        {
            get
            {
                if (btGrid.CurrentRow == null) return null;
                if (!btGrid.CurrentRow.Selected && btGrid.SelectedRows.Count == 0) return null;
                return btGrid.CurrentRow.Tag as BtDeviceInfo;
            }
        }

        private void UpdateBtButtons()
        {
            bool busy = btLoading;
            BtSnapshot s = btSnap;
            bool supported = s == null || s.Supported;
            bool present = s != null && s.Supported && s.Bluetooth.Present;
            btSuppress = true;
            tglBt.Checked = present && s.Bluetooth.State == "On";
            tglBt.Enabled = present && s.Bluetooth.State != "Disabled" && !busy;
            btSuppress = false;

            btnBtRefresh.Enabled = !busy;
            btnBtCopy.Enabled = !busy && SelectedBt != null;
            btnBtSettings.Enabled = true;
            btGrid.Enabled = !busy;
        }

        private void RefreshBtAsync()
        {
            int gen = ++btGen;
            btLoading = true;
            UpdateBtButtons();
            lblBtInfo.ForeColor = Theme.TextSub;
            lblBtInfo.Text = "正在读取蓝牙适配器与设备列表（约 2~4 秒）…";
            Status("正在读取蓝牙状态…");
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                BtSnapshot snap = WirelessCore.GetRadioAndBtSnapshot();
                PostBt(gen, delegate
                {
                    btSnap = snap;
                    btLoading = false;
                    ApplyBtSnapshot(true);
                    if (!snap.Supported) Status("当前系统不支持蓝牙管理");
                    else if (!snap.Bluetooth.Present) Status("未检测到蓝牙适配器");
                    else if (snap.Bluetooth.State == "Off") Status("蓝牙已关闭");
                    else if (snap.Bluetooth.State == "Disabled") Status("蓝牙已被系统或硬件开关禁用");
                    else StatusOk("已读取蓝牙设备：" + snap.Devices.Count + " 台");
                });
            });
        }

        private void ApplyBtSnapshot(bool rebuildGrid)
        {
            UpdateBtButtons();
            if (btCard != null) btCard.Invalidate();
            BtSnapshot s = btSnap;
            if (s == null) return;
            if (!s.Supported)
            {
                lblBtInfo.Text = "当前系统不支持蓝牙管理（需要 Windows 10 / 11）：" + OneLine(s.Error, 70);
                lblBtInfo.ForeColor = Theme.Warn;
            }
            else if (!s.Bluetooth.Present)
            {
                lblBtInfo.Text = "未检测到蓝牙硬件：请确认蓝牙模块已启用、驱动正常" + (s.Error.Length > 0 ? "（" + OneLine(s.Error, 50) + "）" : "");
                lblBtInfo.ForeColor = Theme.Warn;
            }
            else if (s.Bluetooth.State == "Off")
            {
                lblBtInfo.Text = "蓝牙已关闭：打开右上角「蓝牙开关」后可查看已配对 / 已记住的设备";
                lblBtInfo.ForeColor = Theme.Warn;
            }
            else if (s.Bluetooth.State == "Disabled")
            {
                lblBtInfo.Text = "蓝牙被系统或硬件开关禁用：请检查飞行模式、硬件开关或设备管理器";
                lblBtInfo.ForeColor = Theme.Warn;
            }
            else
            {
                int conn = 0;
                foreach (BtDeviceInfo d in s.Devices) if (d.Connected) conn++;
                lblBtInfo.Text = "共 " + s.Devices.Count + " 台蓝牙设备（已连接 " + conn + " 台）· 更新于 " + DateTime.Now.ToString("HH:mm:ss")
                    + (s.Error.Length > 0 ? " · " + OneLine(s.Error, 40) : "") + " · 双击某一行可复制地址";
                lblBtInfo.ForeColor = s.Error.Length > 0 ? Theme.Warn : Theme.TextSub;
            }
            if (rebuildGrid)
            {
                List<BtDeviceInfo> devs = new List<BtDeviceInfo>(s.Devices);
                devs.Sort(delegate(BtDeviceInfo a, BtDeviceInfo b)
                {
                    int ka = a.Connected ? 0 : (a.Paired ? 1 : 2);
                    int kb = b.Connected ? 0 : (b.Paired ? 1 : 2);
                    if (ka != kb) return ka.CompareTo(kb);
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
                btGrid.SuspendLayout();
                btGrid.Rows.Clear();
                btGrid.ClearSelection();
                foreach (BtDeviceInfo d in devs)
                {
                    int idx = btGrid.Rows.Add(new object[] { "", d.Name, d.Address, d.Paired ? "已配对" : "未配对" });
                    btGrid.Rows[idx].Tag = d;
                }
                btGrid.ResumeLayout();
                if (btGrid.Rows.Count > 0)
                {
                    btGrid.ClearSelection();
                    btGrid.Rows[0].Selected = true;
                    btGrid.CurrentCell = btGrid.Rows[0].Cells[1];
                }
                btGrid.Invalidate();
            }
            if (lblTopInfo != null)
            {
                string t = "无线网卡 " + (wifiCur != null ? "1 块（" + wifiCur.Name + "）" : "未检测到");
                if (s.Supported) t += "  ·  蓝牙 " + (s.Bluetooth.Present ? "1 个（" + s.Bluetooth.StateText + "）" : "未检测到");
                lblTopInfo.Text = t;
            }
        }

        private void PostBt(int gen, Action act)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (IsDisposed || gen != btGen) return;
                    act();
                }));
            }
            catch { }
        }

        private void BtGrid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) { GridStyle.PaintHeader(btGrid, e); return; }
            if (e.ColumnIndex < 0) { e.Handled = true; return; }
            DataGridViewRow row = btGrid.Rows[e.RowIndex];
            BtDeviceInfo d = row.Tag as BtDeviceInfo;
            if (d == null) { e.Handled = true; return; }
            Graphics g = e.Graphics;
            Rectangle b = e.CellBounds;
            bool sel = row.Selected;
            Color bg = sel ? Theme.RowSel : Theme.Card;
            using (SolidBrush br = new SolidBrush(bg)) g.FillRectangle(br, b);
            using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
            if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, b.Left, b.Top, 3, b.Height - 1);
            Rectangle tr = new Rectangle(b.X + 10, b.Y, b.Width - 14, b.Height);
            TextFormatFlags tf = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

            switch (e.ColumnIndex)
            {
                case 0:
                    if (d.Connected) DrawPill(g, b, "已连接", Theme.OkSoft, Theme.OkBorder, Theme.Ok);
                    else if (d.Paired) DrawPill(g, b, "已配对", Theme.PrimarySoft, Theme.PrimaryBorder, Theme.Primary);
                    else DrawPill(g, b, "已记住", Color.FromArgb(241, 243, 245), Color.FromArgb(225, 229, 234), Theme.TextSub);
                    break;
                case 1:
                    TextRenderer.DrawText(g, d.Name.Length > 0 ? d.Name : "（未命名设备）", d.Connected ? Theme.FBodyBold : Theme.FBody, tr, sel ? Theme.Primary : Theme.TextMain, tf);
                    break;
                case 2:
                    TextRenderer.DrawText(g, d.Address.Length > 0 ? d.Address : "—", Theme.FMono, tr, Theme.TextMain, tf);
                    break;
                case 3:
                    TextRenderer.DrawText(g, d.Paired ? "已配对" : "未配对", Theme.FSmall, tr, d.Paired ? Theme.TextSub : Theme.TextMuted, tf);
                    break;
            }
            e.Handled = true;
        }

        private void OnBtToggle()
        {
            if (btLoading || btSuppress) return;
            BtSnapshot s = btSnap;
            if (s == null || !s.Supported || !s.Bluetooth.Present) { UpdateBtButtons(); return; }
            bool target = tglBt.Checked;
            if (!target)
            {
                int conn = 0;
                foreach (BtDeviceInfo d in s.Devices) if (d.Connected) conn++;
                bool ok = ConfirmDialog.Show(this, "关闭蓝牙开关", "关闭蓝牙开关？",
                    "关闭蓝牙后，将断开所有已连接的蓝牙设备" + (conn > 0 ? "（当前已连接 " + conn + " 台）" : "") + "，例如蓝牙耳机、鼠标、键盘。\n稍后可在本页右上角重新打开。",
                    "关闭蓝牙", true);
                if (!ok) { UpdateBtButtons(); return; }
            }
            int gen = ++btGen;
            bool on = target;
            btLoading = true;
            UpdateBtButtons();
            lblBtInfo.ForeColor = Theme.TextSub;
            lblBtInfo.Text = on ? "正在打开蓝牙开关…" : "正在关闭蓝牙开关…";
            Status(lblBtInfo.Text);
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                string stMsg;
                bool ok = WirelessCore.SetRadio("Bluetooth", on, out stMsg);
                if (ok) Thread.Sleep(1600);
                BtSnapshot snap = WirelessCore.GetRadioAndBtSnapshot();
                PostBt(gen, delegate
                {
                    btSnap = snap;
                    btLoading = false;
                    ApplyBtSnapshot(true);
                    if (ok)
                    {
                        app.Store.Log("蓝牙", on ? "打开蓝牙开关" : "关闭蓝牙开关");
                        if (on) StatusOk("蓝牙开关已打开"); else Status("蓝牙开关已关闭");
                    }
                    else
                    {
                        StatusErr("切换蓝牙开关失败：" + stMsg);
                        ConfirmDialog.Alert(this, "切换蓝牙开关失败", "系统拒绝了本次切换：" + stMsg + "\n（可点击「打开系统蓝牙设置」在系统设置里切换，或检查硬件开关/飞行模式。）", true);
                    }
                });
            });
        }

        private void OnCopyBtAddress()
        {
            BtDeviceInfo d = SelectedBt;
            if (d == null || d.Address.Length == 0) return;
            try { Clipboard.SetText(d.Address); } catch { }
            StatusOk("已复制蓝牙地址：" + d.Address + "（" + d.Name + "）");
        }

        private void OpenWindowsSettings(string uri)
        {
            try
            {
                Process.Start(uri);
            }
            catch (Exception ex)
            {
                ConfirmDialog.Alert(this, "无法打开系统设置", "无法打开系统设置窗口：" + ex.Message, true);
            }
        }
    }

    // ================================================================
    //  已保存的 Wi-Fi 网络 对话框（查看密码 / 复制密码 / 删除配置）
    // ================================================================
    internal sealed class WifiProfilesDialog : Form
    {
        private string iface;
        private BufferedGrid grid;
        private FlatButton btnShowKey, btnCopyKey, btnDelete, btnClose;
        private Label lblInfo;
        private List<WifiProfileInfo> items = new List<WifiProfileInfo>();
        private bool keyVisible = false;
        public bool Changed = false;

        public WifiProfilesDialog(string ifaceName)
        {
            iface = ifaceName ?? "";
            Text = "已保存的 Wi-Fi 网络";
            ClientSize = new Size(640, 470);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.Card;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel footer = Dlg.Footer(this);
            Controls.Add(Dlg.Heading("已保存的 Wi-Fi 网络", 26, 18));
            lblInfo = Dlg.Text("共 0 个配置", 26, 48, 588, 20, Theme.TextSub, Theme.FSmall);
            Controls.Add(lblInfo);

            grid = new BufferedGrid();
            GridStyle.Apply(grid);
            grid.Location = new Point(26, 78);
            grid.Size = new Size(588, 314);
            grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            grid.RowTemplate.Height = 36;
            DataGridViewTextBoxColumn c0 = new DataGridViewTextBoxColumn();
            c0.HeaderText = "网络名称（SSID）"; c0.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; c0.Width = 260; c0.MinimumWidth = 120;
            c0.SortMode = DataGridViewColumnSortMode.NotSortable;
            DataGridViewTextBoxColumn c1 = new DataGridViewTextBoxColumn();
            c1.HeaderText = "安全类型"; c1.Width = 150; c1.SortMode = DataGridViewColumnSortMode.NotSortable;
            DataGridViewTextBoxColumn c2 = new DataGridViewTextBoxColumn();
            c2.HeaderText = "密码"; c2.Width = 190; c2.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(c0); grid.Columns.Add(c1); grid.Columns.Add(c2);
            grid.SelectionChanged += delegate { UpdateButtons(); };
            grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) OnShowKey(); };
            Controls.Add(grid);

            btnShowKey = new FlatButton("显示密码", ButtonKind.Secondary, IconKind.Lock, 112, 34);
            btnShowKey.Location = new Point(26, 12);
            btnShowKey.Click += delegate { OnShowKey(); };
            footer.Controls.Add(btnShowKey);

            btnCopyKey = new FlatButton("复制密码", ButtonKind.Secondary, IconKind.Document, 112, 34);
            btnCopyKey.Location = new Point(146, 12);
            btnCopyKey.Click += delegate { OnCopyKey(); };
            footer.Controls.Add(btnCopyKey);

            btnDelete = new FlatButton("删除配置", ButtonKind.SoftDanger, IconKind.Trash, 116, 34);
            btnDelete.Location = new Point(266, 12);
            btnDelete.Click += delegate { OnDelete(); };
            footer.Controls.Add(btnDelete);

            btnClose = new FlatButton("关闭", ButtonKind.Secondary, IconKind.None, 88, 34);
            btnClose.Location = new Point(footer.Width - 88 - 24, 12);
            btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnClose.DialogResult = DialogResult.Cancel;
            footer.Controls.Add(btnClose);
            CancelButton = btnClose;

            Reload();
            UpdateButtons();
        }

        private void Reload()
        {
            string raw;
            List<string> names = WirelessCore.GetProfileNames(out raw);
            items.Clear();
            grid.Rows.Clear();
            grid.ClearSelection();
            foreach (string n in names)
            {
                WifiProfileInfo p = new WifiProfileInfo();
                p.Name = n;
                p.Authentication = "—";
                items.Add(p);
                int idx = grid.Rows.Add(new object[] { p.Name, "—", "••••••••" });
                grid.Rows[idx].Tag = p;
            }
            if (items.Count == 0)
                lblInfo.Text = "本机还没有保存任何 Wi-Fi 配置" + (raw.Length > 0 && raw.IndexOf("not", StringComparison.OrdinalIgnoreCase) < 0 && raw.IndexOf("没有", StringComparison.Ordinal) < 0 ? "（" + PageWireless.OneLine(NetConfig.CleanOutput(raw), 60) + "）" : "");
            else
                lblInfo.Text = "共 " + items.Count + " 个配置 · 选中后点「显示密码」查看明文（默认遮蔽），或点「删除配置」忘记该网络";
            if (grid.Rows.Count > 0)
            {
                grid.ClearSelection();
                grid.Rows[0].Selected = true;
                grid.CurrentCell = grid.Rows[0].Cells[0];
            }
            UpdateButtons();
        }

        private WifiProfileInfo Selected
        {
            get
            {
                if (grid.CurrentRow == null) return null;
                return grid.CurrentRow.Tag as WifiProfileInfo;
            }
        }

        private void UpdateButtons()
        {
            WifiProfileInfo p = Selected;
            btnShowKey.Enabled = p != null;
            btnShowKey.Text = keyVisible ? "隐藏密码" : "显示密码";
            btnCopyKey.Enabled = p != null;
            btnDelete.Enabled = p != null;
        }

        private bool EnsureLoaded(WifiProfileInfo p)
        {
            if (p == null) return false;
            if (!p.KeyLoaded)
            {
                WifiProfileInfo d = WirelessCore.GetProfileDetail(p.Name);
                p.Authentication = d.Authentication.Length > 0 ? d.Authentication : "—";
                p.Key = d.Key;
                p.KeyLoaded = true;
            }
            return true;
        }

        private void RefreshRow(WifiProfileInfo p)
        {
            foreach (DataGridViewRow r in grid.Rows)
            {
                if (r.Tag == p)
                {
                    r.Cells[1].Value = p.Authentication.Length > 0 ? p.Authentication : "—";
                    if (!keyVisible) r.Cells[2].Value = "••••••••";
                    else if (p.Key.Length > 0) r.Cells[2].Value = p.Key;
                    else
                    {
                        bool open = p.Authentication.IndexOf("open", StringComparison.OrdinalIgnoreCase) >= 0 || p.Authentication.IndexOf("开放", StringComparison.Ordinal) >= 0;
                        r.Cells[2].Value = open ? "（开放网络，无密码）" : "（未保存密钥 / 由系统管理）";
                    }
                    break;
                }
            }
        }

        private void OnShowKey()
        {
            WifiProfileInfo p = Selected;
            if (p == null) return;
            EnsureLoaded(p);
            keyVisible = !keyVisible;
            foreach (WifiProfileInfo it in items) RefreshRow(it);
            lblInfo.Text = keyVisible ? "已显示明文密码（仅在本机窗口中查看，请勿泄露给他人）" : "密码已遮蔽";
            UpdateButtons();
            grid.Invalidate();
        }

        private void OnCopyKey()
        {
            WifiProfileInfo p = Selected;
            if (p == null) return;
            EnsureLoaded(p);
            if (p.Key.Length == 0)
            {
                lblInfo.Text = "该网络没有可复制的密码（开放网络，或密钥由系统/证书管理）";
                return;
            }
            try { Clipboard.SetText(p.Key); } catch { }
            lblInfo.Text = "已复制 \"" + p.Name + "\" 的密码到剪贴板";
        }

        private void OnDelete()
        {
            WifiProfileInfo p = Selected;
            if (p == null) return;
            bool ok = ConfirmDialog.Show(this, "删除 Wi-Fi 配置", "删除 \"" + p.Name + "\" 的配置？",
                "将删除本机保存的该网络配置和密码，之后连接该网络需要重新输入密码。\n此操作不可撤销。", "删除配置", true);
            if (!ok) return;
            string outMsg;
            bool dok = WirelessCore.DeleteProfile(iface, p.Name, out outMsg);
            string raw;
            List<string> after = WirelessCore.GetProfileNames(out raw);
            if (after.Contains(p.Name))
            {
                ConfirmDialog.Alert(this, "删除失败", "删除 \"" + p.Name + "\" 的配置失败：\n" + PageWireless.OneLine(outMsg, 300), true);
                return;
            }
            Changed = true;
            Reload();
            lblInfo.Text = "已删除 \"" + p.Name + "\" 的配置（正在同步到主界面…）";
        }
    }

    // ================================================================
    //  输入 Wi-Fi 密码对话框
    // ================================================================
    internal sealed class WifiPasswordDialog : Form
    {
        private InputShell input;
        private ToggleSwitch swShow;
        public string Value = null;

        public static string Show(IWin32Window owner, string ssid, string auth)
        {
            using (WifiPasswordDialog d = new WifiPasswordDialog(ssid, auth))
            {
                d.ShowDialog(owner);
                return d.DialogResult == DialogResult.OK ? d.Value : null;
            }
        }

        private WifiPasswordDialog(string ssid, string auth)
        {
            Text = "输入 Wi-Fi 密码";
            ClientSize = new Size(470, 252);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.Card;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel footer = Dlg.Footer(this);
            Controls.Add(Dlg.Heading("连接到 \"" + ssid + "\"", 26, 18));
            Controls.Add(Dlg.Text("请输入该 Wi-Fi 的密码（" + (auth.Length > 0 ? auth : "WPA/WPA2") + "，8~63 位）", 26, 58, 418, 20, Theme.TextSub, Theme.FSmallBold));
            input = InputShell.Single("请输入 Wi-Fi 密码", 418, 36);
            input.Location = new Point(26, 82);
            input.Inner.UseSystemPasswordChar = true;
            Controls.Add(input);

            swShow = new ToggleSwitch();
            swShow.Location = new Point(26, 132);
            swShow.BackColor = Theme.Card;
            swShow.CheckedChanged += delegate { input.Inner.UseSystemPasswordChar = !swShow.Checked; };
            Controls.Add(swShow);
            Label lblShow = Dlg.Text("显示密码", 76, 132, 100, 22, Theme.TextSub, Theme.FSmall);
            Controls.Add(lblShow);
            Controls.Add(Dlg.Text("密码只用于生成本机 WLAN 配置，不会上传，也不会写入操作日志。", 26, 162, 418, 20, Theme.TextMuted, Theme.FSmall));

            FlatButton cancel = new FlatButton("取消", ButtonKind.Secondary, IconKind.None, 92, 34);
            cancel.Location = new Point(footer.Width - 92 - 24, 12);
            cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            FlatButton ok = new FlatButton("连接", ButtonKind.Primary, IconKind.Play, 96, 34);
            ok.Location = new Point(footer.Width - 92 - 24 - 8 - 96, 12);
            ok.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ok.Click += delegate
            {
                string v = input.Value;
                if (v.Length == 0) { input.Focus(); input.Inner.Focus(); return; }
                Value = v;
                DialogResult = DialogResult.OK;
                Close();
            };
            footer.Controls.Add(cancel);
            footer.Controls.Add(ok);
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += delegate { input.Inner.Focus(); };
        }
    }
}
