using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace NetPilot
{
    internal sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
    }

    // ================================================================
    //  IP 管理页：本机网卡信息 + 内网 IP 台账 + 在线检测 / 端口探测 / ARP / 联动 hosts
    // ================================================================
    internal sealed class PageIp : PageBase
    {
        private const int COL_STATE = 0, COL_IP = 1, COL_NAME = 2, COL_KIND = 3, COL_USE = 4, COL_MAC = 5, COL_HOSTS = 6;

        private IpBook book = new IpBook();
        private List<IpRecord> view = new List<IpRecord>();
        private Dictionary<IpRecord, string> dupFlags = new Dictionary<IpRecord, string>();
        private Dictionary<string, List<string>> hostsMap = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private IpRecord selectedRec;

        private Panel netWrap, toolbar, cardWrap, card;
        private DoubleBufferedPanel netCard;
        private FlatButton btnCopyIp, btnRefreshNet, btnArpList, btnArpImport;
        private InputShell searchBox;
        private FlatButton btnFilterAll, btnFilterOn, btnFilterOffline, btnFilterUnknown, btnFilterConflict;
        private FlatButton btnAdd, btnEdit, btnDelete, btnCheckOne, btnCheckAll, btnFromHosts, btnToHosts;
        private Label lblEmpty;
        private BufferedGrid grid;
        private ContextMenuStrip rowMenu;
        private IpRecord ctxRec;
        private int filter = 0;      // 0 全部 1 在线 2 离线 3 未检测 4 冲突
        private int hoverRow = -1;
        private bool suppressSelection;
        private bool checking = false;
        private int checkRemaining = 0;
        private List<AdapterInfo> adapters = new List<AdapterInfo>();

        private string BookPath { get { return Path.Combine(app.Store.DataDir, "ipbook.tsv"); } }

        // 供「网络配置」页的网段扫描等外部功能共享同一份台账（内存对象）
        public IpBook Book { get { return book; } }

        // 外部（如网段扫描对话框）已修改 book.Items 并保存后调用：落盘并刷新视图
        public void SaveAndRefreshFromExternal()
        {
            SaveBook();
            RefreshView();
        }

        public PageIp(AppState state) : base(state)
        {
            book = IpBook.Load(BookPath);
            BuildNetCard();
            BuildToolbar();
            BuildCard();

            // 先加 Fill 的表格卡片，再依次加 Top 的工具条、本机网络卡片（后加的先吸附到顶部）
            Controls.Add(cardWrap);
            Controls.Add(toolbar);
            Controls.Add(netWrap);

            app.HostsSaved += delegate { RefreshView(); };
            app.DocumentChanged += delegate { RefreshView(); };

            ReloadAdapters();
            RefreshView();
        }

        public override void OnActivated()
        {
            ReloadAdapters();
            RefreshView();
        }

        // ============================================================
        //  本机网络卡片
        // ============================================================
        private void BuildNetCard()
        {
            netWrap = new Panel();
            netWrap.Dock = DockStyle.Top;
            netWrap.BackColor = Theme.Bg;
            netWrap.Height = 44 + 48 + 12;

            netCard = new DoubleBufferedPanel();
            netCard.Dock = DockStyle.Fill;
            netCard.BackColor = Theme.Card;
            Ui.Card(netCard);
            netCard.Paint += PaintNetCard;

            btnRefreshNet = new FlatButton("刷新", ButtonKind.Secondary, IconKind.Refresh, 82, 28);
            btnRefreshNet.Font = Theme.FSmall;
            btnRefreshNet.IconSize = 13;
            btnRefreshNet.Click += delegate { ReloadAdapters(); RefreshView(); Status("已刷新本机网络信息"); };
            netCard.Controls.Add(btnRefreshNet);

            btnCopyIp = new FlatButton("复制本机 IP", ButtonKind.Secondary, IconKind.Document, 124, 28);
            btnCopyIp.Font = Theme.FSmall;
            btnCopyIp.IconSize = 13;
            btnCopyIp.Click += delegate { CopyPrimaryIp(); };
            netCard.Controls.Add(btnCopyIp);

            netCard.Resize += delegate
            {
                btnRefreshNet.Location = new Point(netCard.Width - 14 - btnRefreshNet.Width, 10);
                btnCopyIp.Location = new Point(btnRefreshNet.Left - 10 - btnCopyIp.Width, 10);
                netCard.Invalidate();
            };
            netWrap.Controls.Add(netCard);
        }

        private void ReloadAdapters()
        {
            adapters = NetInfo.GetAdapters();
            LayoutNetCard();
        }

        private void LayoutNetCard()
        {
            int rows = Math.Max(1, adapters.Count);
            netWrap.Height = 44 + rows * 48 + 10;
            netCard.Invalidate();
        }

        private void CopyPrimaryIp()
        {
            string ip = NetInfo.PrimaryIPv4(adapters);
            if (ip.Length == 0) { StatusErr("没有找到已连接的 IPv4 网卡"); return; }
            try
            {
                Clipboard.SetText(ip);
                StatusOk("已复制本机 IP：" + ip);
            }
            catch { StatusErr("复制失败：剪贴板不可用"); }
        }

        private void PaintNetCard(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int W = netCard.Width, H = netCard.Height;
            if (W < 100 || btnCopyIp == null) return;

            TextRenderer.DrawText(g, "本机网络", Theme.FSection, new Rectangle(16, 10, 120, 26), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            Size titleSize = TextRenderer.MeasureText("本机网络", Theme.FSection);

            // 右侧统计（台账数量 / 在线 / 离线 / 未检测）
            int on, off, unk;
            CountStates(out on, out off, out unk);
            string stats = "台账 " + book.Items.Count + " 台  ·  在线 " + on + "  ·  离线 " + off + "  ·  未检测 " + unk;
            Size statsSize = TextRenderer.MeasureText(stats, Theme.FSmall);
            int statsRight = btnCopyIp.Left - 18;
            Rectangle statsRect = new Rectangle(statsRight - statsSize.Width - 4, 10, statsSize.Width + 4, 26);
            TextRenderer.DrawText(g, stats, Theme.FSmall, statsRect, unk > 0 && on == 0 ? Theme.TextSub : Theme.TextSub,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // 副标题（空间足够时才画）
            string sub = "已连接的活动网卡（IPv4）";
            int subX = 16 + titleSize.Width + 4;
            if (subX + 150 < statsRect.Left - 10)
            {
                TextRenderer.DrawText(g, sub, Theme.FSmall, new Rectangle(subX, 10, statsRect.Left - subX - 8, 26), Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            int y = 42;
            if (adapters.Count == 0)
            {
                using (Pen p = new Pen(Theme.LineSoft)) g.DrawLine(p, 16, y, W - 16, y);
                TextRenderer.DrawText(g, "未发现已连接的 IPv4 网卡（请检查网线 / Wi-Fi 或点击右上角「刷新」）", Theme.FBody,
                    new Rectangle(16, y + 4, W - 32, 40), Theme.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            string primaryIp = NetInfo.PrimaryIPv4(adapters);
            for (int i = 0; i < adapters.Count; i++)
            {
                AdapterInfo a = adapters[i];
                if (y + 48 > H) break;
                using (Pen p = new Pen(Theme.LineSoft)) g.DrawLine(p, 16, y, W - 16, y);

                // 状态圆点
                using (SolidBrush db = new SolidBrush(Theme.Ok)) g.FillEllipse(db, 18, y + 17, 7, 7);

                // 第一行：网卡名 · IPv4 · [默认出口]
                int x = 32;
                Size ns = TextRenderer.MeasureText(a.Name, Theme.FBodyBold);
                TextRenderer.DrawText(g, a.Name, Theme.FBodyBold, new Rectangle(x, y + 6, Math.Min(ns.Width + 6, 220), 23), Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                x += Math.Min(ns.Width + 2, 200) + 12;

                string ipText = "IPv4  " + a.IPv4;
                Size isz = TextRenderer.MeasureText(ipText, Theme.FMonoBold);
                TextRenderer.DrawText(g, ipText, Theme.FMonoBold, new Rectangle(x, y + 6, isz.Width + 6, 23), Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x += isz.Width + 10;

                if (a.IPv4 == primaryIp)
                {
                    Size cs = TextRenderer.MeasureText("默认出口", Theme.FSmallBold);
                    RectangleF cap = new RectangleF(x, y + 9f, cs.Width + 6, 19);
                    Ui.Capsule(g, cap, Theme.PrimarySoft, Theme.PrimaryBorder, "默认出口", Theme.FSmallBold, Theme.Primary);
                    x += (int)cap.Width + 8;
                }
                if (!string.IsNullOrEmpty(a.Gateway) && x + 100 < W - 16)
                {
                    string gwText = "网关 " + a.Gateway;
                    TextRenderer.DrawText(g, gwText, Theme.FSmall, new Rectangle(x, y + 6, W - 16 - x, 23), Theme.TextSub,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }

                // 第二行：掩码 / MAC / DNS
                string l2 = "掩码 " + Dash(a.Mask) + "      MAC " + Dash(a.Mac) + "      DNS " + Dash(a.Dns);
                TextRenderer.DrawText(g, l2, Theme.FSmall, new Rectangle(32, y + 28, W - 32 - 16, 19), Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                y += 48;
            }
        }

        private static string Dash(string s)
        {
            return string.IsNullOrEmpty(s) ? "—" : s;
        }

        private void CountStates(out int on, out int off, out int unk)
        {
            on = off = unk = 0;
            foreach (IpRecord r in book.Items)
            {
                if (r.Online == 1) on++;
                else if (r.Online == 0) off++;
                else unk++;
            }
        }

        // ============================================================
        //  工具条
        // ============================================================
        private void BuildToolbar()
        {
            toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 96;
            toolbar.BackColor = Theme.Card;
            Ui.Card(toolbar);
            toolbar.Resize += delegate { LayoutToolbar(); };

            searchBox = InputShell.Single("搜索 IP / 名称 / MAC / 用途 / 域名…", 236, 32);
            searchBox.Location = new Point(14, 11);
            searchBox.Inner.TextChanged += delegate { RefreshView(); };
            toolbar.Controls.Add(searchBox);

            btnFilterAll = MakeFilter("全部", 254, 60, 0);
            btnFilterOn = MakeFilter("在线", 314, 60, 1);
            btnFilterOffline = MakeFilter("离线", 374, 60, 2);
            btnFilterUnknown = MakeFilter("未检测", 434, 72, 3);
            btnFilterConflict = MakeFilter("冲突", 506, 60, 4);

            btnArpList = new FlatButton("ARP 邻居表", ButtonKind.Ghost, IconKind.Search, 116, 32);
            btnArpList.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnArpList.Click += delegate { ShowArpTable(); };
            toolbar.Controls.Add(btnArpList);

            btnArpImport = new FlatButton("ARP 收录", ButtonKind.Secondary, IconKind.Wifi, 106, 32);
            btnArpImport.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnArpImport.Click += delegate { ImportFromArp(); };
            toolbar.Controls.Add(btnArpImport);

            // 第二行按钮
            btnAdd = new FlatButton("新增 IP", ButtonKind.Primary, IconKind.Plus, 112, 32);
            btnAdd.Location = new Point(14, 53);
            btnAdd.Click += delegate { AddRecord(); };
            toolbar.Controls.Add(btnAdd);

            btnEdit = new FlatButton("编辑", ButtonKind.Secondary, IconKind.Pencil, 86, 32);
            btnEdit.Location = new Point(136, 53);
            btnEdit.Click += delegate { EditSelected(); };
            toolbar.Controls.Add(btnEdit);

            btnDelete = new FlatButton("删除", ButtonKind.SoftDanger, IconKind.Trash, 84, 32);
            btnDelete.Location = new Point(232, 53);
            btnDelete.Click += delegate { DeleteSelected(); };
            toolbar.Controls.Add(btnDelete);

            btnCheckOne = new FlatButton("检测在线", ButtonKind.Secondary, IconKind.Pulse, 104, 32);
            btnCheckOne.Location = new Point(326, 53);
            btnCheckOne.Click += delegate { CheckSelected(); };
            toolbar.Controls.Add(btnCheckOne);

            btnCheckAll = new FlatButton("检测全部", ButtonKind.Secondary, IconKind.Pulse, 108, 32);
            btnCheckAll.Location = new Point(440, 53);
            btnCheckAll.Click += delegate { CheckAll(); };
            toolbar.Controls.Add(btnCheckAll);

            btnFromHosts = new FlatButton("从 hosts 收录", ButtonKind.Secondary, IconKind.Import, 138, 32);
            btnFromHosts.Location = new Point(558, 53);
            btnFromHosts.Click += delegate { ImportFromHosts(); };
            toolbar.Controls.Add(btnFromHosts);

            btnToHosts = new FlatButton("写入 hosts", ButtonKind.Secondary, IconKind.Export, 124, 32);
            btnToHosts.Location = new Point(706, 53);
            btnToHosts.Click += delegate { WriteToHosts(); };
            toolbar.Controls.Add(btnToHosts);

            LayoutToolbar();
        }

        private FlatButton MakeFilter(string text, int x, int w, int idx)
        {
            FlatButton b = new FlatButton(text, ButtonKind.Secondary, IconKind.None, w, 32);
            b.Location = new Point(x, 11);
            b.Click += delegate
            {
                filter = idx;
                UpdateFilterButtons();
                RefreshView();
            };
            toolbar.Controls.Add(b);
            return b;
        }

        private void UpdateFilterButtons()
        {
            SetFilterKind(btnFilterAll, filter == 0);
            SetFilterKind(btnFilterOn, filter == 1);
            SetFilterKind(btnFilterOffline, filter == 2);
            SetFilterKind(btnFilterUnknown, filter == 3);
            SetFilterKind(btnFilterConflict, filter == 4);
        }

        private static void SetFilterKind(FlatButton b, bool on)
        {
            b.Kind = on ? ButtonKind.SegmentOn : ButtonKind.Secondary;
            b.fontBold = on;
            b.Invalidate();
        }

        private void LayoutToolbar()
        {
            int right = toolbar.Width - 14;
            btnArpImport.Location = new Point(right - btnArpImport.Width, 11);
            btnArpList.Location = new Point(btnArpImport.Left - 10 - btnArpList.Width, 11);
        }

        // ============================================================
        //  台账表格
        // ============================================================
        private void BuildCard()
        {
            cardWrap = new Panel();
            cardWrap.Dock = DockStyle.Fill;
            cardWrap.BackColor = Theme.Bg;
            cardWrap.Padding = new Padding(0, 12, 0, 0);

            card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            Ui.Card(card);

            grid = new BufferedGrid();
            GridStyle.Apply(grid);
            grid.Dock = DockStyle.Fill;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;

            AddCol("状态", 76, DataGridViewAutoSizeColumnMode.None, 60);
            AddCol("IP 地址", 122, DataGridViewAutoSizeColumnMode.None, 100);
            AddCol("设备名称", 150, DataGridViewAutoSizeColumnMode.Fill, 110);
            AddCol("类别", 88, DataGridViewAutoSizeColumnMode.None, 76);
            AddCol("用途 / 位置", 150, DataGridViewAutoSizeColumnMode.Fill, 110);
            AddCol("MAC 地址", 140, DataGridViewAutoSizeColumnMode.None, 120);
            AddCol("hosts 绑定域名", 170, DataGridViewAutoSizeColumnMode.Fill, 130);

            grid.CellPainting += Grid_CellPainting;
            grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0) return;
                IpRecord r = grid.Rows[e.RowIndex].Tag as IpRecord;
                if (r != null) EditRecord(r);
            };
            grid.CellMouseEnter += delegate(object s, DataGridViewCellEventArgs e)
            {
                int nr = e.RowIndex >= 0 ? e.RowIndex : -1;
                if (nr != hoverRow)
                {
                    int old = hoverRow;
                    hoverRow = nr;
                    if (old >= 0 && old < grid.Rows.Count) grid.InvalidateRow(old);
                    if (nr >= 0 && nr < grid.Rows.Count) grid.InvalidateRow(nr);
                }
            };
            grid.MouseLeave += delegate
            {
                int old = hoverRow;
                hoverRow = -1;
                if (old >= 0 && old < grid.Rows.Count) grid.InvalidateRow(old);
            };
            grid.CellMouseDown += delegate(object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
                {
                    if (!grid.Rows[e.RowIndex].Selected)
                    {
                        grid.ClearSelection();
                        grid.Rows[e.RowIndex].Selected = true;
                        grid.CurrentCell = grid.Rows[e.RowIndex].Cells[Math.Max(1, e.ColumnIndex)];
                    }
                    ctxRec = grid.Rows[e.RowIndex].Tag as IpRecord;
                    rowMenu.Show(Cursor.Position);
                }
            };
            grid.SelectionChanged += delegate
            {
                if (suppressSelection) return;
                IpRecord cur = null;
                if (grid.CurrentRow != null && grid.CurrentRow.Selected) cur = grid.CurrentRow.Tag as IpRecord;
                if (cur == null && grid.SelectedRows.Count > 0) cur = grid.SelectedRows[0].Tag as IpRecord;
                selectedRec = cur;
                UpdateToolbarState();
            };
            grid.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Delete) { DeleteSelected(); e.Handled = true; }
                else if (e.KeyCode == Keys.Enter) { EditSelected(); e.Handled = true; }
            };
            grid.CellToolTipTextNeeded += delegate(object s, DataGridViewCellToolTipTextNeededEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.RowIndex >= grid.Rows.Count) return;
                IpRecord r = grid.Rows[e.RowIndex].Tag as IpRecord;
                if (r == null) return;
                if (e.ColumnIndex == COL_STATE)
                {
                    string tip = "";
                    if (dupFlags.ContainsKey(r)) tip = dupFlags[r] + "\r\n";
                    else if (dupFlags.ContainsKey(r)) tip = dupFlags[r];
                    if (r.Online == 1) tip += "在线 · 延迟 " + r.LatencyMs + "ms" + (r.OpenPorts.Length > 0 ? " · 开放端口 " + r.OpenPorts : " · 未发现常用端口开放") + " · 检测于 " + r.CheckedAt.ToString("HH:mm:ss");
                    else if (r.Online == 0) tip += "离线 / 无响应 · 检测于 " + r.CheckedAt.ToString("HH:mm:ss");
                    else if (r.Online == 2) tip += "正在检测…";
                    else tip += "尚未检测：点击「检测在线」会 Ping 并探测常用端口（22/80/443/445/3389/9100/515/631/8080）";
                    e.ToolTipText = tip;
                }
                else if (e.ColumnIndex == COL_HOSTS)
                {
                    List<string> doms;
                    if (hostsMap.TryGetValue(r.IP, out doms) && doms.Count > 0) e.ToolTipText = "hosts 中已启用：" + string.Join(", ", doms.ToArray());
                    else if (r.Domains.Length > 0) e.ToolTipText = "台账中配置：" + r.Domains + "（尚未写入 hosts 或条目未启用）";
                    else e.ToolTipText = "可在编辑记录时填写「绑定域名」，再点「写入 hosts」";
                }
                else if (e.ColumnIndex == COL_NAME) e.ToolTipText = r.Name;
                else if (e.ColumnIndex == COL_USE) e.ToolTipText = r.Use;
                else if (e.ColumnIndex == COL_MAC) e.ToolTipText = r.Mac;
                else if (e.ColumnIndex == COL_IP) e.ToolTipText = r.Note.Length > 0 ? r.Note : r.IP;
            };

            card.Resize += delegate
            {
                if (lblEmpty != null) { lblEmpty.Bounds = new Rectangle(0, 36, card.Width, card.Height - 36); lblEmpty.BringToFront(); }
            };
            card.Controls.Add(grid);

            lblEmpty = new Label();
            lblEmpty.AutoSize = false;
            lblEmpty.TextAlign = ContentAlignment.MiddleCenter;
            lblEmpty.ForeColor = Theme.TextMuted;
            lblEmpty.BackColor = Theme.Card;
            lblEmpty.Font = Theme.FBody;
            lblEmpty.Visible = false;
            lblEmpty.Bounds = new Rectangle(0, 36, 800, 400);
            card.Controls.Add(lblEmpty);
            lblEmpty.BringToFront();

            BuildRowMenu();
            cardWrap.Controls.Add(card);
            UpdateFilterButtons();
        }

        private void AddCol(string header, int width, DataGridViewAutoSizeColumnMode mode, int minWidth)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = header; c.Width = width; c.AutoSizeMode = mode; c.MinimumWidth = minWidth;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(c);
        }

        private void BuildRowMenu()
        {
            rowMenu = new ContextMenuStrip();
            rowMenu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (ctxRec == null) { e.Cancel = true; return; }
                rowMenu.Items.Clear();
                IpRecord r = ctxRec;
                rowMenu.Items.Add(Item("编辑记录…", IconKind.Pencil, delegate { EditRecord(r); }));
                rowMenu.Items.Add(Item("检测在线", IconKind.Pulse, delegate { CheckOnlines(new List<IpRecord>(new IpRecord[] { r })); }));
                rowMenu.Items.Add(new ToolStripSeparator());
                rowMenu.Items.Add(Item("复制 IP 地址", IconKind.None, delegate { CopyText(r.IP, "IP 地址"); }));
                rowMenu.Items.Add(Item("复制 MAC 地址", IconKind.None, delegate { CopyText(r.Mac, "MAC 地址"); }));
                rowMenu.Items.Add(Item("复制整行", IconKind.None, delegate { CopyText(FormatLine(r), "整行内容"); }));
                rowMenu.Items.Add(new ToolStripSeparator());
                rowMenu.Items.Add(Item("写入 hosts 条目", IconKind.Export, delegate { WriteToHosts(r); }));
                rowMenu.Items.Add(new ToolStripSeparator());
                rowMenu.Items.Add(Item("删除记录", IconKind.Trash, delegate { DeleteRecord(r); }));
                Ui.StyleMenu(rowMenu);
            };
        }

        private static ToolStripMenuItem Item(string text, IconKind icon, EventHandler onClick)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Click += onClick;
            return mi;
        }

        private static string FormatLine(IpRecord r)
        {
            return r.IP + "\t" + r.Name + "\t" + r.Mac + "\t" + r.Kind + "\t" + r.Use + "\t" + r.Domains + "\t" + r.Note;
        }

        private void CopyText(string text, string what)
        {
            if (string.IsNullOrEmpty(text)) { StatusErr("没有可复制的" + what); return; }
            try
            {
                Clipboard.SetText(text);
                StatusOk("已复制" + what + "到剪贴板：" + text);
            }
            catch { StatusErr("复制失败：剪贴板不可用"); }
        }

        // ---------------- 自绘 ----------------
        private static void KindColors(string kind, out Color fill, out Color border, out Color fore)
        {
            switch (kind)
            {
                case "服务器":
                    fill = Theme.PrimarySoft; border = Theme.PrimaryBorder; fore = Theme.Primary; break;
                case "NAS":
                    fill = Theme.PurpleSoft; border = Theme.PurpleBorder; fore = Theme.Purple; break;
                case "打印机":
                    fill = Theme.OkSoft; border = Theme.OkBorder; fore = Theme.Ok; break;
                case "网络设备":
                    fill = Theme.WarnSoft; border = Theme.WarnBorder; fore = Theme.Warn; break;
                default:
                    fill = Color.FromArgb(241, 243, 245); border = Color.FromArgb(225, 229, 234); fore = Theme.TextSub; break;
            }
        }

        private static void DrawCap(Graphics g, Rectangle b, string text, Color fill, Color border, Color fore)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Size ts = TextRenderer.MeasureText(text, Theme.FSmallBold);
            float w = Math.Min(b.Width - 14, ts.Width + 14);
            if (w < 30) w = b.Width - 14;
            RectangleF cap = new RectangleF(b.X + 9, b.Y + (b.Height - 20) / 2f + 0.5f, w, 20);
            Ui.Capsule(g, cap, fill, border, text, Theme.FSmallBold, fore);
        }

        private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) { GridStyle.PaintHeader(grid, e); return; }
            if (e.ColumnIndex < 0) { e.Handled = true; return; }
            DataGridViewRow row = grid.Rows[e.RowIndex];
            IpRecord r = row.Tag as IpRecord;
            if (r == null) { e.Handled = true; return; }
            Graphics g = e.Graphics;
            Rectangle b = e.CellBounds;
            bool sel = row.Selected;
            Color bg = sel ? Theme.RowSel : ((e.RowIndex % 2 == 1) ? Theme.CardAlt : Theme.Card);
            if (e.RowIndex == hoverRow && !sel) bg = Theme.Hover;
            using (SolidBrush br = new SolidBrush(bg)) g.FillRectangle(br, b);
            using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
            if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, b.Left, b.Top, 3, b.Height - 1);

            Rectangle tr = new Rectangle(b.X + 8, b.Y, b.Width - 12, b.Height);
            switch (e.ColumnIndex)
            {
                case COL_STATE:
                    {
                        if (dupFlags.ContainsKey(r)) DrawCap(g, b, "冲突", Theme.WarnSoft, Theme.WarnBorder, Theme.Warn);
                        else if (r.Online == 1) DrawCap(g, b, "在线", Theme.OkSoft, Theme.OkBorder, Theme.Ok);
                        else if (r.Online == 0) DrawCap(g, b, "离线", Theme.DangerSoft, Theme.DangerBorder, Theme.Danger);
                        else if (r.Online == 2) DrawCap(g, b, "检测中", Theme.PrimarySoft, Theme.PrimaryBorder, Theme.Primary);
                        else DrawCap(g, b, "未检测", Color.FromArgb(241, 243, 245), Color.FromArgb(225, 229, 234), Theme.TextSub);
                        break;
                    }
                case COL_IP:
                    TextRenderer.DrawText(g, r.IP, Theme.FMono, tr, Theme.TextMain, Flags());
                    break;
                case COL_NAME:
                    if (r.Name.Length == 0) TextRenderer.DrawText(g, "—", Theme.FBody, tr, Theme.TextMuted, Flags());
                    else TextRenderer.DrawText(g, r.Name, Theme.FBody, tr, Theme.TextMain, Flags());
                    break;
                case COL_KIND:
                    {
                        Color fill, border, fore;
                        string k = IpUtil.KindOrDefault(r.Kind);
                        KindColors(k, out fill, out border, out fore);
                        DrawCap(g, b, k, fill, border, fore);
                        break;
                    }
                case COL_USE:
                    if (r.Use.Length == 0) TextRenderer.DrawText(g, "—", Theme.FBody, tr, Theme.TextMuted, Flags());
                    else TextRenderer.DrawText(g, r.Use, Theme.FBody, tr, Theme.TextSub, Flags());
                    break;
                case COL_MAC:
                    if (r.Mac.Length == 0) TextRenderer.DrawText(g, "—", Theme.FBody, tr, Theme.TextMuted, Flags());
                    else TextRenderer.DrawText(g, r.Mac, Theme.FSmall, tr, Theme.TextSub,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    break;
                case COL_HOSTS:
                    {
                        List<string> doms;
                        if (hostsMap.TryGetValue(r.IP, out doms) && doms.Count > 0)
                            TextRenderer.DrawText(g, string.Join(", ", doms.ToArray()), Theme.FBody, tr, Theme.TextMain, Flags());
                        else if (r.Domains.Length > 0)
                            TextRenderer.DrawText(g, "待写入：" + r.Domains, Theme.FBody, tr, Theme.Warn, Flags());
                        else
                            TextRenderer.DrawText(g, "—", Theme.FBody, tr, Theme.TextMuted, Flags());
                        break;
                    }
            }
            e.Handled = true;
        }

        private static TextFormatFlags Flags()
        {
            return TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        }

        // ============================================================
        //  数据刷新
        // ============================================================
        public void RefreshView()
        {
            if (grid == null) return;

            // 台账内重复 IP → 冲突标记
            dupFlags.Clear();
            Dictionary<string, int> dups = book.DuplicateIPs();
            if (dups.Count > 0)
            {
                foreach (IpRecord r in book.Items)
                {
                    int n;
                    if (dups.TryGetValue(r.IP, out n)) dupFlags[r] = "台账中存在 " + n + " 条相同 IP 的记录";
                }
            }

            // hosts 已启用条目按 IP 聚合并域名
            hostsMap.Clear();
            foreach (HostsEntry e in app.Doc.Entries)
            {
                if (!e.Enabled) continue;
                List<string> l;
                if (!hostsMap.TryGetValue(e.IP, out l)) { l = new List<string>(); hostsMap[e.IP] = l; }
                foreach (string h in e.Hosts)
                {
                    bool exists = false;
                    foreach (string x in l) if (string.Equals(x, h, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                    if (!exists) l.Add(h);
                }
            }

            string q = searchBox != null ? searchBox.Value.Trim() : "";
            view.Clear();
            foreach (IpRecord r in book.Items)
            {
                if (filter == 1 && r.Online != 1) continue;
                if (filter == 2 && r.Online != 0) continue;
                if (filter == 3 && r.Online != -1) continue;
                if (filter == 4 && !dupFlags.ContainsKey(r)) continue;
                if (q.Length > 0)
                {
                    bool hit = Contains(r.IP, q) || Contains(r.Name, q) || Contains(r.Mac, q) || Contains(r.Kind, q) ||
                               Contains(r.Use, q) || Contains(r.Domains, q) || Contains(r.Note, q);
                    if (!hit) continue;
                }
                view.Add(r);
            }

            IpRecord keep = selectedRec;
            suppressSelection = true;
            grid.SuspendLayout();
            grid.Rows.Clear();
            foreach (IpRecord r in view)
            {
                int i = grid.Rows.Add();
                DataGridViewRow row = grid.Rows[i];
                row.Tag = r;
                row.Cells[COL_STATE].Value = "";
                row.Cells[COL_IP].Value = r.IP;
                row.Cells[COL_NAME].Value = r.Name;
                row.Cells[COL_KIND].Value = r.Kind;
                row.Cells[COL_USE].Value = r.Use;
                row.Cells[COL_MAC].Value = r.Mac;
                row.Cells[COL_HOSTS].Value = r.Domains;
            }
            grid.ClearSelection();
            bool found = false;
            if (keep != null)
            {
                int idx = view.IndexOf(keep);
                if (idx >= 0)
                {
                    grid.Rows[idx].Selected = true;
                    grid.CurrentCell = grid.Rows[idx].Cells[COL_IP];
                    found = true;
                }
            }
            if (!found) selectedRec = null;
            grid.ResumeLayout();
            suppressSelection = false;

            if (view.Count == 0)
            {
                if (book.Items.Count == 0) lblEmpty.Text = "IP 台账还是空的\n点击「新增 IP」登记内网设备，或点「从 hosts 收录」把 hosts 里已使用的内网 IP 一键加入台账。\n登记后可检测在线状态、记录 MAC 与用途，带域名的设备还能一键写入 hosts。";
                else if (q.Length > 0) lblEmpty.Text = "没有找到匹配「" + q + "」的 IP 记录\n换个关键词试试，或清空搜索框。";
                else if (filter == 4) lblEmpty.Text = "没有发现重复的 IP 记录，台账很干净。";
                else if (filter == 1) lblEmpty.Text = "当前没有在线的记录\n选中记录点「检测在线」，或点「检测全部」批量检测。";
                else lblEmpty.Text = "当前筛选条件下没有可显示的记录。";
                lblEmpty.Visible = true;
                lblEmpty.BringToFront();
            }
            else lblEmpty.Visible = false;

            UpdateToolbarState();
            if (netCard != null) netCard.Invalidate();
        }

        private static bool Contains(string s, string q)
        {
            return s != null && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void UpdateToolbarState()
        {
            bool has = selectedRec != null;
            btnEdit.Enabled = has;
            btnDelete.Enabled = has;
            btnToHosts.Enabled = has;
            btnCheckOne.Enabled = has && !checking;
            btnCheckAll.Enabled = !checking && book.Items.Count > 0;
            btnCheckOne.Text = checking ? "检测中…" : "检测在线";
            btnCheckAll.Text = checking ? "检测中…" : "检测全部";
        }

        private void InvalidateRowOf(IpRecord rec)
        {
            if (grid == null) return;
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                if (ReferenceEquals(grid.Rows[i].Tag, rec)) { grid.InvalidateRow(i); break; }
            }
        }

        private void EnsureVisible(IpRecord rec)
        {
            RefreshView();
            int idx = view.IndexOf(rec);
            if (idx >= 0 && idx < grid.Rows.Count)
            {
                suppressSelection = true;
                grid.ClearSelection();
                grid.Rows[idx].Selected = true;
                grid.CurrentCell = grid.Rows[idx].Cells[COL_IP];
                suppressSelection = false;
                selectedRec = rec;
                grid.FirstDisplayedScrollingRowIndex = Math.Max(0, idx - 3);
                UpdateToolbarState();
            }
        }

        // ============================================================
        //  增 / 改 / 删
        // ============================================================
        private void SaveBook()
        {
            book.Save(BookPath);
        }

        private void AddRecord()
        {
            IpRecord rec = IpRecordDialog.Show(this, null, book);
            if (rec == null) return;
            book.Items.Add(rec);
            SaveBook();
            app.Store.Log("IP台账", "新增 " + rec.IP + (rec.Name.Length > 0 ? " " + rec.Name : ""));
            selectedRec = rec;
            RefreshView();
            EnsureVisible(rec);
            StatusOk("已登记 IP " + rec.IP + (rec.Name.Length > 0 ? "（" + rec.Name + "）" : "") + "，共 " + book.Items.Count + " 台");
        }

        private void EditSelected()
        {
            if (selectedRec != null) EditRecord(selectedRec);
        }

        private void EditRecord(IpRecord target)
        {
            string oldIp = target.IP;
            IpRecord result = IpRecordDialog.Show(this, target, book);
            if (result == null) return;
            if (result.IP != oldIp)
            {
                result.Online = -1; result.LatencyMs = -1; result.OpenPorts = ""; result.CheckedAt = DateTime.MinValue;
            }
            SaveBook();
            app.Store.Log("IP台账", "编辑 " + result.IP + (result.Name.Length > 0 ? " " + result.Name : ""));
            selectedRec = result;
            RefreshView();
            EnsureVisible(result);
            StatusOk("已保存 IP 记录 " + result.IP + (result.Name.Length > 0 ? "（" + result.Name + "）" : ""));
        }

        private void DeleteSelected()
        {
            if (selectedRec != null) DeleteRecord(selectedRec);
        }

        private void DeleteRecord(IpRecord rec)
        {
            bool ok = ConfirmDialog.Show(this, "删除 IP 记录", "确定删除这条 IP 记录吗？",
                "将删除台账记录：" + rec.IP + (rec.Name.Length > 0 ? "（" + rec.Name + "）" : "") + "\n只删除台账里的登记信息，不会影响系统 hosts 与设备本身。",
                "删除记录", true);
            if (!ok) return;
            book.Items.Remove(rec);
            if (ReferenceEquals(selectedRec, rec)) selectedRec = null;
            SaveBook();
            app.Store.Log("IP台账", "删除 " + rec.IP);
            RefreshView();
            Status("已删除 IP 记录 " + rec.IP);
        }

        // ============================================================
        //  在线检测（Ping + 常用端口，后台线程池并发）
        // ============================================================
        private void CheckSelected()
        {
            if (selectedRec == null) return;
            CheckOnlines(new List<IpRecord>(new IpRecord[] { selectedRec }));
        }

        private void CheckAll()
        {
            if (book.Items.Count == 0) return;
            CheckOnlines(new List<IpRecord>(book.Items));
        }

        private void CheckOnlines(List<IpRecord> targets)
        {
            if (checking || targets == null || targets.Count == 0) return;
            checking = true;
            checkRemaining = targets.Count;
            foreach (IpRecord r in targets)
            {
                r.Online = 2;
                r.LatencyMs = -1;
                r.OpenPorts = "";
                r.CheckedAt = DateTime.MinValue;
                InvalidateRowOf(r);
            }
            UpdateToolbarState();
            if (netCard != null) netCard.Invalidate();
            Status("正在检测 " + targets.Count + " 台设备（Ping + 常用端口探测）…");
            foreach (IpRecord r in targets)
            {
                ThreadPool.QueueUserWorkItem(new WaitCallback(CheckWorker), r);
            }
        }

        private void CheckWorker(object state)
        {
            IpRecord rec = (IpRecord)state;
            int online = 0, ms = -1;
            string ports = "";
            try
            {
                DateTime t0 = DateTime.Now;
                bool ok = NetInfo.PingHost(rec.IP, 650, out ms);
                List<int> open;
                if (ok)
                {
                    open = NetInfo.ProbePorts(rec.IP, IpUtil.CommonPorts, 160);
                }
                else
                {
                    // ICMP 被防火墙拦截时，用端口探测兜底
                    open = NetInfo.ProbePorts(rec.IP, IpUtil.FallbackPorts, 180);
                    if (open.Count > 0)
                    {
                        ok = true;
                        ms = (int)(DateTime.Now - t0).TotalMilliseconds;
                    }
                }
                online = ok ? 1 : 0;
                if (!ok) ms = -1;
                ports = IpUtil.JoinInts(open);
            }
            catch { online = 0; ms = -1; ports = ""; }
            rec.Online = online;
            rec.LatencyMs = ms;
            rec.OpenPorts = ports;
            rec.CheckedAt = DateTime.Now;
            try
            {
                if (IsHandleCreated && !IsDisposed)
                    BeginInvoke(new Action(delegate { OnCheckRowDone(rec); }));
            }
            catch { }
        }

        private void OnCheckRowDone(IpRecord rec)
        {
            if (IsDisposed) return;
            InvalidateRowOf(rec);
            int left = Interlocked.Decrement(ref checkRemaining);
            if (left <= 0)
            {
                checking = false;
                UpdateToolbarState();
                RefreshView();
                int on, off, unk;
                CountStates(out on, out off, out unk);
                StatusOk("IP 检测完成：在线 " + on + " 台 · 离线 " + off + " 台 · 未检测 " + unk + " 台");
                app.Store.Log("IP检测", "在线 " + on + "，离线 " + off + "，未检测 " + unk);
            }
            else
            {
                Status("正在检测… 还剩 " + left + " 台");
                if (netCard != null) netCard.Invalidate();
            }
        }

        // ============================================================
        //  hosts 联动 / ARP
        // ============================================================
        private void ImportFromHosts()
        {
            int skipped;
            List<IpRecord> added = IpBook.FromHosts(app.Doc.Entries, book, out skipped);
            if (added.Count == 0)
            {
                ConfirmDialog.Alert(this, "没有可收录的 IP",
                    "hosts 里没有新的可收录 IP（0.0.0.0、127.x 等特殊地址与被注释的条目不会收录）。\n当前 hosts 已启用的内网 IP 可能都已经登记在台账里了。", false);
                return;
            }
            SaveBook();
            app.Store.Log("IP台账", "从 hosts 收录 " + added.Count + " 个 IP");
            selectedRec = added[0];
            RefreshView();
            EnsureVisible(added[0]);
            string names = "";
            for (int i = 0; i < added.Count && i < 4; i++)
            {
                if (i > 0) names += "、";
                names += added[i].IP + (added[i].Domains.Length > 0 ? "（" + added[i].Domains + "）" : "");
            }
            if (added.Count > 4) names += " 等";
            StatusOk("已从 hosts 收录 " + added.Count + " 个 IP" + (skipped > 0 ? "，跳过已登记 " + skipped + " 个" : ""));
            ConfirmDialog.Alert(this, "已从 hosts 收录 " + added.Count + " 个 IP",
                "新增：" + names + "\n\n同一 IP 的多个域名已合并为一条记录的「绑定域名」；可在台账里继续补充设备名称、MAC、类别与用途。" + (skipped > 0 ? "\n另有 " + skipped + " 个 IP 已在台账中，已自动跳过。" : ""), false);
        }

        private void ShowArpTable()
        {
            List<ArpEntry> arp = NetInfo.GetArpTable();
            List<string> lines = new List<string>();
            lines.Add(Pad("接口（本机）", 18) + Pad("IP 地址", 18) + Pad("MAC 地址", 20) + "类型");
            lines.Add("--------------------------------------------------------------------");
            foreach (ArpEntry a in arp)
            {
                lines.Add(Pad(a.Iface.Length > 0 ? a.Iface : "-", 18) + Pad(a.IP, 18) + Pad(a.Mac, 20) + a.Type);
            }
            if (arp.Count == 0) lines.Add("（ARP 缓存为空：先访问局域网设备或点「检测在线」后再查看）");
            TextViewDialog.Show(this, "ARP 邻居表", "ARP 邻居表（本机局域网缓存）",
                "共 " + arp.Count + " 条 · 数据来自 arp -a · 内网设备可用「ARP 收录」加入台账", string.Join("\r\n", lines.ToArray()));
        }

        private static string Pad(string s, int width)
        {
            if (s == null) s = "";
            if (s.Length >= width) return s.Substring(0, width - 1) + " ";
            return s.PadRight(width);
        }

        private void ImportFromArp()
        {
            List<ArpEntry> arp = NetInfo.GetArpTable();
            if (arp.Count == 0)
            {
                ConfirmDialog.Alert(this, "ARP 缓存为空", "本机 ARP 邻居表里没有记录。\n先「检测在线」或访问一下局域网设备，再回来点「ARP 收录」。", false);
                return;
            }
            int added = 0, macFilled = 0;
            foreach (ArpEntry a in arp)
            {
                if (!HostsDocument.IsValidIPv4(a.IP) || !IpUtil.IsPrivateIPv4(a.IP)) continue;
                if (!IpUtil.IsUnicastMac(a.Mac)) continue;
                IpRecord exist = book.FindByIp(a.IP);
                if (exist != null)
                {
                    if (exist.Mac.Length == 0 && a.Mac.Length > 0) { exist.Mac = a.Mac; macFilled++; }
                    continue;
                }
                IpRecord r = new IpRecord();
                r.IP = a.IP;
                r.Mac = a.Mac;
                r.Kind = "其他";
                r.Note = "ARP 发现";
                book.Items.Add(r);
                added++;
            }
            if (added == 0 && macFilled == 0)
            {
                ConfirmDialog.Alert(this, "没有新的 ARP 设备", "ARP 表里的内网设备都已经在台账中（共 " + arp.Count + " 条 ARP 记录）。", false);
                return;
            }
            SaveBook();
            app.Store.Log("IP台账", "ARP 收录 " + added + " 台，补充 MAC " + macFilled + " 条");
            RefreshView();
            StatusOk("ARP 收录完成：新增 " + added + " 台" + (macFilled > 0 ? "，补充 MAC " + macFilled + " 条" : ""));
            ConfirmDialog.Alert(this, "ARP 收录完成",
                "新增设备 " + added + " 台" + (macFilled > 0 ? "，为已有记录补充 MAC " + macFilled + " 条" : "") + "。\n\n新增设备可在台账中双击编辑，补充设备名称、类别与用途；填写了绑定域名的还可以一键「写入 hosts」。", false);
        }

        private void WriteToHosts()
        {
            if (selectedRec != null) WriteToHosts(selectedRec);
        }

        private void WriteToHosts(IpRecord rec)
        {
            List<string> doms = HostsDocument.SplitHostTokens(rec.Domains);
            if (doms.Count == 0)
            {
                ConfirmDialog.Alert(this, "还没有填写绑定域名",
                    "请先「编辑」这条记录，在「绑定域名」里填写要映射到 " + rec.IP + " 的域名（多个用逗号或空格分隔）。\n例如 nas.local files.local。", false);
                return;
            }
            foreach (HostsEntry e in app.Doc.Entries)
            {
                if (!e.Enabled || e.IP != rec.IP || e.Hosts.Count != doms.Count) continue;
                bool same = true;
                foreach (string h in doms) if (!e.Hosts.Contains(h)) { same = false; break; }
                if (same)
                {
                    ConfirmDialog.Alert(this, "hosts 里已存在相同条目",
                        e.IP + "  " + e.HostsText + "\n\n无需重复写入；如需调整请到「条目管理」编辑。", false);
                    return;
                }
            }
            HostsEntry ne = new HostsEntry();
            ne.Enabled = true;
            ne.IP = rec.IP;
            ne.Hosts = doms;
            ne.LineNo = -1;
            string cmt = rec.Name.Length > 0 ? rec.Name : "IP 台账";
            if (rec.Use.Length > 0) cmt += " · " + rec.Use;
            if (cmt.Length > 40) cmt = cmt.Substring(0, 40);
            ne.Comment = cmt;
            app.Doc.AddEntry(ne, "来自 IP 台账 · " + rec.IP);
            app.MarkDirty();
            RefreshView();
            string dtext = string.Join(", ", doms.ToArray());
            StatusOk("已把 " + rec.IP + " " + dtext + " 加入 hosts 编辑列表（尚未保存）");
            ConfirmDialog.Alert(this, "已加入 hosts 编辑列表",
                "新增 1 条：" + rec.IP + "  " + dtext + "\n\n目前只是加入编辑草稿（尚未写入系统 hosts），请到「条目管理」检查后点击「保存到 hosts」才会生效。", false);
        }

        // 供界面预览截图使用：对本机回环记录执行一次在线检测
        public void ShotPrepare()
        {
            ReloadAdapters();
            RefreshView();
            foreach (IpRecord r in book.Items)
            {
                if (r.IP == "127.0.0.1")
                {
                    CheckOnlines(new List<IpRecord>(new IpRecord[] { r }));
                    break;
                }
            }
        }
    }

    // ================================================================
    //  新增 / 编辑 IP 记录对话框
    // ================================================================
    internal sealed class IpRecordDialog : Form
    {
        private InputShell ipBox, macBox, nameBox, useBox, domainsBox, noteBox;
        private FlatButton[] kindBtns;
        private Label errLabel;
        private string kind = "其他";
        private readonly IpBook book;
        private readonly IpRecord editing;
        private readonly bool isEdit;
        public IpRecord Result = null;

        public static IpRecord Show(IWin32Window owner, IpRecord src, IpBook book)
        {
            using (IpRecordDialog d = new IpRecordDialog(src, book))
            {
                d.ShowDialog(owner);
                return d.Result;
            }
        }

        private IpRecordDialog(IpRecord src, IpBook book)
        {
            this.book = book;
            this.editing = src;
            this.isEdit = src != null;
            Text = isEdit ? "编辑 IP 记录" : "新增 IP 记录";
            ClientSize = new Size(600, 584);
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

            Controls.Add(Dlg.Heading(isEdit ? "编辑 IP 记录" : "新增 IP 记录", 26, 20));
            Controls.Add(Dlg.Text("登记内网设备的 IP / MAC / 用途；填写「绑定域名」后可一键写入 hosts", 26, 50, 548, 20, Theme.TextSub, Theme.FSmall));

            // 第一行：IP + MAC
            Controls.Add(Dlg.Text("IP 地址（IPv4）", 26, 88, 240, 20, Theme.TextSub, Theme.FSmallBold));
            ipBox = InputShell.Single("例如 192.168.1.10", 236, 36);
            ipBox.Location = new Point(26, 110);
            Controls.Add(ipBox);

            Controls.Add(Dlg.Text("MAC 地址（可选）", 282, 88, 240, 20, Theme.TextSub, Theme.FSmallBold));
            macBox = InputShell.Single("例如 00-15-5D-01-02-03", 292, 36);
            macBox.Location = new Point(282, 110);
            Controls.Add(macBox);
            Controls.Add(Dlg.Text("支持 : 或 - 分隔，留空表示未登记", 282, 148, 292, 18, Theme.TextMuted, Theme.FSmall));

            // 类别分段按钮
            Controls.Add(Dlg.Text("类别", 26, 162, 120, 20, Theme.TextSub, Theme.FSmallBold));
            string[] kinds = IpUtil.Kinds;
            int[] widths = new int[] { 80, 68, 80, 96, 68, 68 };
            kindBtns = new FlatButton[kinds.Length];
            int kx = 26;
            for (int i = 0; i < kinds.Length; i++)
            {
                string k = kinds[i];
                FlatButton b = new FlatButton(k, ButtonKind.Secondary, IconKind.None, widths[i], 32);
                b.Location = new Point(kx, 184);
                b.Click += delegate { SelectKind(k); };
                Controls.Add(b);
                kindBtns[i] = b;
                kx += widths[i] + 6;
            }

            // 设备名称 + 用途
            Controls.Add(Dlg.Text("设备名称", 26, 236, 260, 20, Theme.TextSub, Theme.FSmallBold));
            nameBox = InputShell.Single("例如 群晖 DS920+ / HP M427fdw", 270, 36);
            nameBox.Location = new Point(26, 258);
            Controls.Add(nameBox);

            Controls.Add(Dlg.Text("用途 / 位置", 312, 236, 260, 20, Theme.TextSub, Theme.FSmallBold));
            useBox = InputShell.Single("例如 文件服务器 · 2 楼机房", 262, 36);
            useBox.Location = new Point(312, 258);
            Controls.Add(useBox);

            // 绑定域名
            Controls.Add(Dlg.Text("绑定域名（可选，多个用逗号或空格分隔）", 26, 310, 400, 20, Theme.TextSub, Theme.FSmallBold));
            domainsBox = InputShell.Single("例如 nas.local files.local（写入 hosts 时映射到上面的 IP）", 548, 36);
            domainsBox.Location = new Point(26, 332);
            Controls.Add(domainsBox);

            // 备注
            Controls.Add(Dlg.Text("备注（可选）", 26, 384, 260, 20, Theme.TextSub, Theme.FSmallBold));
            noteBox = InputShell.Single("例如 2026-01 入库 / 负责人：张工", 548, 36);
            noteBox.Location = new Point(26, 406);
            Controls.Add(noteBox);
            Controls.Add(Dlg.Text("IP 台账只保存在本机 data\\ipbook.tsv；域名要写进 hosts 还需到「条目管理」点「保存到 hosts」。", 26, 450, 548, 20, Theme.TextMuted, Theme.FSmall));

            errLabel = Dlg.Text("", 26, 478, 548, 22, Theme.Danger, Theme.FSmall);
            Controls.Add(errLabel);

            FlatButton cancel = new FlatButton("取消", ButtonKind.Secondary, IconKind.None, 92, 34);
            cancel.Location = new Point(footer.Width - 92 - 24, 12);
            cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            FlatButton ok = new FlatButton(isEdit ? "保存修改" : "添加记录", ButtonKind.Primary, IconKind.None, 108, 34);
            ok.Location = new Point(footer.Width - 92 - 24 - 8 - 108, 12);
            ok.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ok.Click += delegate { TryAccept(); };
            footer.Controls.Add(cancel);
            footer.Controls.Add(ok);
            AcceptButton = ok;
            CancelButton = cancel;

            if (isEdit)
            {
                ipBox.Value = src.IP;
                macBox.Value = src.Mac;
                nameBox.Value = src.Name;
                useBox.Value = src.Use;
                domainsBox.Value = src.Domains;
                noteBox.Value = src.Note;
                SelectKind(IpUtil.KindOrDefault(src.Kind));
            }
            else
            {
                SelectKind("其他");
            }
            Shown += delegate { ipBox.Inner.Focus(); ipBox.Inner.SelectAll(); };
        }

        private void SelectKind(string k)
        {
            kind = k;
            for (int i = 0; i < kindBtns.Length; i++)
            {
                bool on = (string)kindBtns[i].Tag == k || kindBtns[i].Text == k;
                kindBtns[i].Kind = on ? ButtonKind.SegmentOn : ButtonKind.Secondary;
                kindBtns[i].fontBold = on;
                kindBtns[i].Invalidate();
            }
        }

        private void TryAccept()
        {
            string ip = ipBox.Value.Trim();
            if (ip.Length == 0) { SetError("请填写 IP 地址。"); ipBox.Inner.Focus(); return; }
            if (!HostsDocument.IsValidIPv4(ip))
            {
                SetError(ip.IndexOf(':') >= 0 ? "IP 台账目前只支持 IPv4 地址（例如 192.168.1.10）；IPv6 请直接在 hosts 条目里使用。" : "IPv4 地址格式不正确，应为 0-255 的四段数字，例如 192.168.1.10。");
                ipBox.Inner.Focus(); ipBox.Inner.SelectAll(); return;
            }
            foreach (IpRecord r in book.Items)
            {
                if (ReferenceEquals(r, editing)) continue;
                if (r.IP == ip)
                {
                    SetError("台账里已经有 IP 为 " + ip + " 的记录（同一 IP 只能登记一条），请直接编辑原有记录。");
                    ipBox.Inner.Focus(); ipBox.Inner.SelectAll(); return;
                }
            }
            string mac = IpUtil.NormalizeMac(macBox.Value);
            if (mac.Length > 0 && !IpUtil.IsValidMac(mac))
            {
                SetError("MAC 地址格式不正确，应为 6 组两位十六进制，例如 00-15-5D-01-02-03。");
                macBox.Inner.Focus(); macBox.Inner.SelectAll(); return;
            }
            List<string> doms = HostsDocument.SplitHostTokens(domainsBox.Value);
            foreach (string d0 in doms)
            {
                string d = d0;
                if (d.IndexOf('*') >= 0 || !HostsDocument.IsValidHostName(d))
                {
                    SetError("域名「" + d + "」格式不正确（hosts 不支持通配符 *，多个域名用逗号或空格分隔）。");
                    domainsBox.Inner.Focus(); return;
                }
            }
            IpRecord r2 = editing != null ? editing : new IpRecord();
            r2.IP = ip;
            r2.Name = Clip(nameBox.Value.Trim(), 40);
            r2.Mac = mac;
            r2.Kind = IpUtil.KindOrDefault(kind);
            r2.Use = Clip(useBox.Value.Trim(), 60);
            r2.Domains = string.Join(", ", doms.ToArray());
            r2.Note = Clip(noteBox.Value.Trim(), 120);
            Result = r2;
            DialogResult = DialogResult.OK;
            Close();
        }

        private static string Clip(string s, int max)
        {
            if (s == null) return "";
            return s.Length > max ? s.Substring(0, max) : s;
        }

        private void SetError(string msg)
        {
            errLabel.Text = msg;
        }
    }
}
