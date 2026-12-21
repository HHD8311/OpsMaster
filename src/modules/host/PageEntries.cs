using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  条目管理页：表格查看 / 搜索 / 筛选 / 增删改 / 启用禁用 / 保存
    // ================================================================
    internal sealed class PageEntries : PageBase
    {
        private const int COL_CHECK = 0, COL_IP = 1, COL_HOSTS = 2, COL_COMMENT = 3, COL_LINE = 4, COL_STATUS = 5;

        private BufferedGrid grid;
        private InputShell searchBox;
        private FlatButton btnFilterAll, btnFilterOn, btnFilterOff, btnFilterConflict;
        private FlatButton btnAdd, btnEdit, btnToggle, btnDelete, btnImport, btnRefresh, btnFlush, btnUndo, btnSave;
        private Label lblDirty, lblInfo, lblEmpty;
        private Panel toolbar, card, cardWrap;
        private ContextMenuStrip rowMenu;
        private HostsEntry ctxEntry;

        private List<HostsEntry> view = new List<HostsEntry>();
        private Dictionary<HostsEntry, string> conflicts = new Dictionary<HostsEntry, string>();
        private HostsEntry selectedEntry;
        private int filter = 0;      // 0 全部 1 启用 2 禁用 3 冲突
        private int hoverRow = -1;
        private bool suppressSelection;

        public PageEntries(AppState state) : base(state)
        {
            BuildToolbar();
            BuildCard();
            // 先加 Fill 的卡片容器，再加 Top 的工具条（后加的先吸附到顶部）
            Controls.Add(cardWrap);
            Controls.Add(toolbar);

            app.HostsSaved += delegate { RefreshView(); };
            RefreshView();
        }

        // ---------------- 工具条 ----------------
        private void BuildToolbar()
        {
            toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 96;
            toolbar.BackColor = Theme.Card;
            Ui.Card(toolbar);
            toolbar.Resize += delegate { LayoutToolbar(); };

            searchBox = InputShell.Single("搜索 IP / 域名 / 备注…", 236, 32);
            searchBox.Location = new Point(14, 11);
            searchBox.Inner.TextChanged += delegate { RefreshView(); };
            toolbar.Controls.Add(searchBox);

            btnFilterAll = MakeFilter("全部", 254, 60);
            btnFilterOn = MakeFilter("已启用", 314, 72);
            btnFilterOff = MakeFilter("已禁用", 386, 72);
            btnFilterConflict = MakeFilter("冲突", 458, 60);

            btnSave = new FlatButton("保存到 hosts", ButtonKind.Success, IconKind.Save, 142, 32);
            btnSave.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnSave.Click += delegate { TrySave(); };
            toolbar.Controls.Add(btnSave);

            btnUndo = new FlatButton("撤销更改", ButtonKind.Secondary, IconKind.Undo, 108, 32);
            btnUndo.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnUndo.Click += delegate { UndoChanges(); };
            toolbar.Controls.Add(btnUndo);

            btnFlush = new FlatButton("刷新 DNS 缓存", ButtonKind.Secondary, IconKind.Bolt, 136, 32);
            btnFlush.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnFlush.Click += delegate { FlushDnsOnly(); };
            toolbar.Controls.Add(btnFlush);

            lblDirty = new Label();
            lblDirty.Text = "● 有未保存的更改";
            lblDirty.Font = Theme.FSmallBold;
            lblDirty.ForeColor = Theme.Warn;
            lblDirty.BackColor = Theme.Card;
            lblDirty.AutoSize = true;
            lblDirty.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            toolbar.Controls.Add(lblDirty);

            // 第二行按钮
            btnAdd = new FlatButton("新增条目", ButtonKind.Primary, IconKind.Plus, 124, 32);
            btnAdd.Location = new Point(14, 53);
            btnAdd.Click += delegate { AddEntry(); };
            toolbar.Controls.Add(btnAdd);

            btnEdit = new FlatButton("编辑", ButtonKind.Secondary, IconKind.Pencil, 88, 32);
            btnEdit.Location = new Point(148, 53);
            btnEdit.Click += delegate { EditSelected(); };
            toolbar.Controls.Add(btnEdit);

            btnToggle = new FlatButton("启用 / 禁用", ButtonKind.Secondary, IconKind.Check, 124, 32);
            btnToggle.Location = new Point(246, 53);
            btnToggle.Click += delegate { ToggleSelected(); };
            toolbar.Controls.Add(btnToggle);

            btnDelete = new FlatButton("删除", ButtonKind.SoftDanger, IconKind.Trash, 88, 32);
            btnDelete.Location = new Point(380, 53);
            btnDelete.Click += delegate { DeleteSelected(); };
            toolbar.Controls.Add(btnDelete);

            btnImport = new FlatButton("导入文件", ButtonKind.Secondary, IconKind.Import, 108, 32);
            btnImport.Location = new Point(478, 53);
            btnImport.Click += delegate { ImportFile(); };
            toolbar.Controls.Add(btnImport);

            btnRefresh = new FlatButton("重新载入", ButtonKind.Secondary, IconKind.Refresh, 108, 32);
            btnRefresh.Location = new Point(596, 53);
            btnRefresh.Click += delegate { ReloadFromDisk(true); };
            toolbar.Controls.Add(btnRefresh);

            lblInfo = new Label();
            lblInfo.Font = Theme.FSmall;
            lblInfo.ForeColor = Theme.TextSub;
            lblInfo.BackColor = Theme.Card;
            lblInfo.AutoSize = false;
            lblInfo.TextAlign = ContentAlignment.MiddleRight;
            lblInfo.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            toolbar.Controls.Add(lblInfo);

            LayoutToolbar();
        }

        private FlatButton MakeFilter(string text, int x, int w)
        {
            FlatButton b = new FlatButton(text, ButtonKind.Secondary, IconKind.None, w, 32);
            b.Location = new Point(x, 11);
            b.Click += delegate
            {
                filter = b == btnFilterAll ? 0 : (b == btnFilterOn ? 1 : (b == btnFilterOff ? 2 : 3));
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
            SetFilterKind(btnFilterOff, filter == 2);
            SetFilterKind(btnFilterConflict, filter == 3);
        }

        private void SetFilterKind(FlatButton b, bool on)
        {
            b.Kind = on ? ButtonKind.SegmentOn : ButtonKind.Secondary;
            b.fontBold = on;
        }

        private void LayoutToolbar()
        {
            int right = toolbar.Width - 14;
            btnSave.Location = new Point(right - btnSave.Width, 11);
            btnUndo.Location = new Point(btnSave.Left - 10 - btnUndo.Width, 11);
            btnFlush.Location = new Point(btnUndo.Left - 10 - btnFlush.Width, 11);
            lblDirty.Location = new Point(btnFlush.Left - 10 - lblDirty.PreferredWidth, 19);
            if (lblDirty.Left < 540) lblDirty.Visible = false; else lblDirty.Visible = app.Dirty;
            lblInfo.SetBounds(Math.Max(660, btnFlush.Left - 280), 56, 260, 26);
            lblInfo.Left = toolbar.Width - 14 - lblInfo.Width;
        }

        // ---------------- 表格卡片 ----------------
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

            DataGridViewTextBoxColumn c0 = new DataGridViewTextBoxColumn();
            c0.HeaderText = "启用"; c0.Width = 58; c0.SortMode = DataGridViewColumnSortMode.NotSortable;
            DataGridViewTextBoxColumn c1 = new DataGridViewTextBoxColumn();
            c1.HeaderText = "IP 地址"; c1.Width = 158; c1.SortMode = DataGridViewColumnSortMode.NotSortable;
            DataGridViewTextBoxColumn c2 = new DataGridViewTextBoxColumn();
            // 不用 Fill：Fill 列无法拖动调宽，改成可拖动的固定初始宽度（不够宽时出横向滚动条）
            c2.HeaderText = "域名（hosts 名称）"; c2.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            c2.Width = 300;
            c2.MinimumWidth = 120; c2.SortMode = DataGridViewColumnSortMode.NotSortable;
            DataGridViewTextBoxColumn c3 = new DataGridViewTextBoxColumn();
            c3.HeaderText = "备注"; c3.Width = 250; c3.SortMode = DataGridViewColumnSortMode.NotSortable;
            DataGridViewTextBoxColumn c4 = new DataGridViewTextBoxColumn();
            c4.HeaderText = "行号"; c4.Width = 66; c4.SortMode = DataGridViewColumnSortMode.NotSortable;
            c4.Visible = false;   // 视觉精简：行号列不显示（数据仍保留，列序号不变）
            DataGridViewTextBoxColumn c5 = new DataGridViewTextBoxColumn();
            c5.HeaderText = "状态"; c5.Width = 86; c5.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.AddRange(new DataGridViewColumn[] { c0, c1, c2, c3, c4, c5 });

            grid.CellPainting += Grid_CellPainting;
            grid.CellClick += Grid_CellClick;
            grid.CellDoubleClick += Grid_CellDoubleClick;
            grid.CellMouseEnter += delegate(object s, DataGridViewCellEventArgs e)
            {
                int nr = e.RowIndex >= 0 ? e.RowIndex : -1;
                if (nr != hoverRow)
                {
                    int old = hoverRow;
                    hoverRow = nr;
                    if (old >= 0 && old < grid.Rows.Count) grid.InvalidateRow(old);
                    if (nr >= 0 && nr < grid.Rows.Count) grid.InvalidateRow(nr);
                    SyncGridCursor(e.ColumnIndex);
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
                    ctxEntry = grid.Rows[e.RowIndex].Tag as HostsEntry;
                    rowMenu.Show(Cursor.Position);
                }
            };
            grid.SelectionChanged += delegate
            {
                if (suppressSelection) return;
                // 只有「当前行且确实处于选中状态」才算当前条目：
                // 单击/程序切换 CurrentCell 时 SelectionChanged 可能先于 CurrentRow 更新触发，
                // 此时旧的 CurrentRow 已不在选中集合里，应退回到 SelectedRows 取真正选中的那一行。
                HostsEntry cur = null;
                if (grid.CurrentRow != null && grid.CurrentRow.Selected) cur = grid.CurrentRow.Tag as HostsEntry;
                if (cur == null && grid.SelectedRows.Count > 0) cur = grid.SelectedRows[0].Tag as HostsEntry;
                selectedEntry = cur;
                UpdateToolbarState();
            };
            grid.KeyDown += Grid_KeyDown;
            grid.CellToolTipTextNeeded += delegate(object s, DataGridViewCellToolTipTextNeededEventArgs e)
            {
                if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && e.RowIndex < grid.Rows.Count)
                {
                    HostsEntry en = grid.Rows[e.RowIndex].Tag as HostsEntry;
                    if (en == null) return;
                    if (e.ColumnIndex == COL_IP) e.ToolTipText = en.IP;
                    else if (e.ColumnIndex == COL_HOSTS) e.ToolTipText = string.Join("\n", en.Hosts.ToArray());
                    else if (e.ColumnIndex == COL_COMMENT) e.ToolTipText = en.Comment;
                    else if (e.ColumnIndex == COL_STATUS) e.ToolTipText = "双击编辑 · 右键更多操作";
                }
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

        private void SyncGridCursor(int col)
        {
            grid.Cursor = col == COL_CHECK ? Cursors.Hand : Cursors.Default;
        }

        private void BuildRowMenu()
        {
            rowMenu = new ContextMenuStrip();
            rowMenu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (ctxEntry == null) { e.Cancel = true; return; }
                rowMenu.Items.Clear();
                HostsEntry en = ctxEntry;
                rowMenu.Items.Add(Item("编辑条目…", IconKind.Pencil, delegate { EditEntry(en); }));
                rowMenu.Items.Add(Item(en.Enabled ? "禁用此条目" : "启用此条目", IconKind.Check, delegate { SetEntryEnabled(en, !en.Enabled); }));
                rowMenu.Items.Add(new ToolStripSeparator());
                rowMenu.Items.Add(Item("复制 IP 地址", IconKind.None, delegate { CopyText(en.IP, "IP 地址"); }));
                rowMenu.Items.Add(Item("复制域名", IconKind.None, delegate { CopyText(string.Join(", ", en.Hosts.ToArray()), "域名"); }));
                rowMenu.Items.Add(Item("复制整行（hosts 格式）", IconKind.None, delegate { CopyText(HostsDocument.FormatEntry(en, app.Settings.NormalizeOnSave), "整行内容"); }));
                rowMenu.Items.Add(new ToolStripSeparator());
                rowMenu.Items.Add(Item("诊断此域名", IconKind.Pulse, delegate
                {
                    MainForm mf = HostForm;
                    if (mf == null) return;
                    string[] doms = new string[en.Hosts.Count];
                    for (int i = 0; i < en.Hosts.Count; i++) doms[i] = en.Hosts[i];
                    mf.Navigate(3);
                    mf.PDiag.SetDomainsAndRun(doms);
                }));
                rowMenu.Items.Add(new ToolStripSeparator());
                rowMenu.Items.Add(Item("删除条目", IconKind.Trash, delegate { DeleteEntry(en); }));
                Ui.StyleMenu(rowMenu);
            };
        }

        private ToolStripMenuItem Item(string text, IconKind icon, EventHandler onClick)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Click += onClick;
            return mi;
        }

        private void CopyText(string text, string what)
        {
            try
            {
                Clipboard.SetText(text ?? "");
                StatusOk("已复制" + what + "到剪贴板");
            }
            catch { StatusErr("复制失败：剪贴板不可用"); }
        }

        // ---------------- 自绘表格 ----------------
        private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) { GridStyle.PaintHeader(grid, e); return; }
            if (e.ColumnIndex < 0) { e.Handled = true; return; }
            DataGridViewRow row = grid.Rows[e.RowIndex];
            HostsEntry en = row.Tag as HostsEntry;
            if (en == null) { e.Handled = true; return; }
            Graphics g = e.Graphics;
            Rectangle b = e.CellBounds;
            bool sel = row.Selected;
            Color bg = sel ? Theme.RowSel : ((e.RowIndex % 2 == 1) ? Theme.CardAlt : Theme.Card);
            if (e.RowIndex == hoverRow && !sel) bg = Theme.Hover;
            using (SolidBrush br = new SolidBrush(bg)) g.FillRectangle(br, b);
            using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
            if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, b.Left, b.Top, 3, b.Height - 1);

            string status = StatusOf(en);
            Color fore = en.Enabled ? Theme.TextMain : Theme.TextMuted;

            switch (e.ColumnIndex)
            {
                case COL_CHECK:
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        float size = 17f;
                        float x = b.X + 16f, y = b.Y + (b.Height - size) / 2f;
                        RectangleF box = new RectangleF(x, y, size, size);
                        if (en.Enabled)
                        {
                            Ui.FillRound(g, box, 3.5f, Theme.Primary);
                            using (Pen p = new Pen(Color.White, 2f))
                            {
                                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                                g.DrawLines(p, new PointF[] {
                                    new PointF(x + 4.2f, y + 8.8f), new PointF(x + 7.4f, y + 12f), new PointF(x + 12.8f, y + 5.2f) });
                            }
                        }
                        else
                        {
                            Ui.FillRound(g, box, 3.5f, Color.White);
                            Ui.DrawRound(g, box, 3.5f, e.RowIndex == hoverRow ? Theme.Primary : Color.FromArgb(190, 199, 211), 1.2f);
                        }
                        break;
                    }
                case COL_IP:
                    {
                        TextRenderer.DrawText(g, en.IP, Theme.FMono, new Rectangle(b.X + 8, b.Y, b.Width - 12, b.Height), fore,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        break;
                    }
                case COL_HOSTS:
                    {
                        string txt = string.Join(", ", en.Hosts.ToArray());
                        TextRenderer.DrawText(g, txt, Theme.FBody, new Rectangle(b.X + 8, b.Y, b.Width - 12, b.Height), fore,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        break;
                    }
                case COL_COMMENT:
                    {
                        bool empty = string.IsNullOrEmpty(en.Comment);
                        TextRenderer.DrawText(g, empty ? "—" : en.Comment, Theme.FBody, new Rectangle(b.X + 8, b.Y, b.Width - 12, b.Height),
                            empty ? Theme.TextMuted : Theme.TextSub,
                            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        break;
                    }
                case COL_LINE:
                    {
                        if (en.LineNo > 0)
                            TextRenderer.DrawText(g, "L" + en.LineNo, Theme.FSmall, new Rectangle(b.X + 8, b.Y, b.Width - 10, b.Height), Theme.TextMuted,
                                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        else
                            TextRenderer.DrawText(g, "新增", Theme.FSmallBold, new Rectangle(b.X + 8, b.Y, b.Width - 10, b.Height), Theme.Primary,
                                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        break;
                    }
                case COL_STATUS:
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        Color fill = Theme.OkSoft, border = Theme.OkBorder, tf = Theme.Ok;
                        if (status == "冲突") { fill = Theme.WarnSoft; border = Theme.WarnBorder; tf = Theme.Warn; }
                        else if (status == "重复") { fill = Theme.PurpleSoft; border = Theme.PurpleBorder; tf = Theme.Purple; }
                        else if (status == "禁用") { fill = Color.FromArgb(241, 243, 245); border = Color.FromArgb(225, 229, 234); tf = Theme.TextSub; }
                        Size ts = TextRenderer.MeasureText(status, Theme.FSmallBold);
                        RectangleF cap = new RectangleF(b.X + 10, b.Y + (b.Height - 20) / 2f + 0.5f, ts.Width + 18, 20);
                        Ui.Capsule(g, cap, fill, border, status, Theme.FSmallBold, tf);
                        break;
                    }
            }
            e.Handled = true;
        }

        private string StatusOf(HostsEntry en)
        {
            string c;
            if (conflicts.TryGetValue(en, out c)) return c;
            return en.Enabled ? "启用" : "禁用";
        }

        // ---------------- 视图刷新 ----------------
        public void RefreshView()
        {
            if (grid == null) return;
            conflicts = HostsDocument.FindConflicts(app.Doc.Entries);
            string q = searchBox != null ? searchBox.Value.Trim() : "";
            List<HostsEntry> all = app.Doc.Entries;
            view.Clear();
            foreach (HostsEntry e in all)
            {
                if (filter == 1 && !e.Enabled) continue;
                if (filter == 2 && e.Enabled) continue;
                if (filter == 3 && !conflicts.ContainsKey(e)) continue;
                if (filter == 0 && !app.Settings.ShowDisabled && !e.Enabled) continue;
                if (q.Length > 0)
                {
                    bool hit = e.IP.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                               e.Comment.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit)
                    {
                        foreach (string h in e.Hosts) if (h.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) { hit = true; break; }
                    }
                    if (!hit) continue;
                }
                view.Add(e);
            }

            HostsEntry keep = selectedEntry;
            suppressSelection = true;
            grid.SuspendLayout();
            grid.Rows.Clear();
            foreach (HostsEntry e in view)
            {
                int i = grid.Rows.Add();
                DataGridViewRow r = grid.Rows[i];
                r.Tag = e;
                r.Cells[COL_CHECK].Value = "";
                r.Cells[COL_IP].Value = e.IP;
                r.Cells[COL_HOSTS].Value = e.HostsText;
                r.Cells[COL_COMMENT].Value = e.Comment;
                r.Cells[COL_LINE].Value = e.LineNo > 0 ? "L" + e.LineNo : "新增";
                r.Cells[COL_STATUS].Value = StatusOf(e);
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
            if (!found) selectedEntry = null;
            grid.ResumeLayout();
            suppressSelection = false;

            // 空状态
            if (view.Count == 0)
            {
                if (all.Count == 0) lblEmpty.Text = "hosts 里还没有任何记录\n点击左上角「新增条目」，或到「方案与模板」里一键导入常用模板。";
                else if (q.Length > 0) lblEmpty.Text = "没有找到匹配「" + q + "」的条目\n换个关键词试试，或清空搜索框。";
                else if (filter == 3) lblEmpty.Text = "没有发现域名冲突，hosts 映射关系一致。";
                else lblEmpty.Text = "当前筛选条件下没有可显示的条目。";
                lblEmpty.Visible = true;
                lblEmpty.BringToFront();
            }
            else lblEmpty.Visible = false;

            UpdateToolbarState();
        }

        private void UpdateToolbarState()
        {
            bool dirty = app.Dirty;
            if (dirty)
            {
                btnSave.Kind = ButtonKind.Success;
                btnSave.Enabled = true;
                btnSave.Text = "保存到 hosts";
                btnSave.Icon = IconKind.Save;
            }
            else
            {
                btnSave.Kind = ButtonKind.Secondary;
                btnSave.Enabled = false;
                btnSave.Text = "已保存";
                btnSave.Icon = IconKind.Check;
            }
            btnUndo.Enabled = dirty;
            lblDirty.Visible = dirty;
            LayoutToolbar();

            bool hasSel = selectedEntry != null;
            btnEdit.Enabled = hasSel;
            btnToggle.Enabled = hasSel;
            btnDelete.Enabled = hasSel;
            btnToggle.Text = (hasSel && !selectedEntry.Enabled) ? "启用条目" : "禁用条目";

            int total = app.Doc.Entries.Count;
            lblInfo.Text = "显示 " + view.Count + " / " + total + " 条";
            if (hasSel)
            {
                string first = selectedEntry.Hosts.Count > 0 ? selectedEntry.Hosts[0] : "";
                lblInfo.Text += "  ·  已选 " + selectedEntry.IP + " " + first;
            }
        }

        // ---------------- 交互 ----------------
        private void Grid_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            if (e.ColumnIndex == COL_CHECK)
            {
                HostsEntry en = grid.Rows[e.RowIndex].Tag as HostsEntry;
                if (en != null) SetEntryEnabled(en, !en.Enabled);
            }
        }

        private void Grid_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex == COL_CHECK) return;
            HostsEntry en = grid.Rows[e.RowIndex].Tag as HostsEntry;
            if (en != null) EditEntry(en);
        }

        private void Grid_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete) { DeleteSelected(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { EditSelected(); e.Handled = true; }
            else if (e.KeyCode == Keys.Space) { ToggleSelected(); e.Handled = true; }
        }

        private void AddEntry()
        {
            HostsEntry e = EntryDialog.Show(this, null);
            if (e == null) return;
            app.Doc.AddEntry(e, null);
            selectedEntry = e;
            app.MarkDirty();
            EnsureVisible(e);
            Status("已添加条目 " + e.IP + " " + e.HostsText + "，记得点击「保存到 hosts」生效");
        }

        private void EditSelected()
        {
            if (selectedEntry != null) EditEntry(selectedEntry);
        }

        private void EditEntry(HostsEntry target)
        {
            HostsEntry result = EntryDialog.Show(this, target);
            if (result == null) return;
            foreach (HostsLine l in app.Doc.Lines)
            {
                if (l.Kind == LineKind.Entry && ReferenceEquals(l.Entry, target)) { l.Entry = result; break; }
            }
            selectedEntry = result;
            app.MarkDirty();
            EnsureVisible(result);
            Status("已修改条目 " + result.IP + " " + result.HostsText + "，记得点击「保存到 hosts」生效");
        }

        private void ToggleSelected()
        {
            if (selectedEntry != null) SetEntryEnabled(selectedEntry, !selectedEntry.Enabled);
        }

        private void SetEntryEnabled(HostsEntry en, bool enabled)
        {
            if (en.Enabled == enabled) return;
            en.Enabled = enabled;
            selectedEntry = en;
            app.MarkDirty();
            Status((enabled ? "已启用条目 " : "已禁用条目 ") + en.IP + " " + en.HostsText + "，保存后生效");
        }

        private void DeleteSelected()
        {
            if (selectedEntry != null) DeleteEntry(selectedEntry);
        }

        private void DeleteEntry(HostsEntry en)
        {
            string name = en.IP + "  " + string.Join(", ", en.Hosts.ToArray());
            if (name.Length > 60) name = name.Substring(0, 60) + "…";
            bool ok = ConfirmDialog.Show(this, "删除条目", "确定删除这条记录吗？",
                "将删除：" + name + "\n删除后需要点击「保存到 hosts」才会真正写入（保存前会自动备份）。", "删除条目", true);
            if (!ok) return;
            app.Doc.RemoveEntry(en);
            if (ReferenceEquals(selectedEntry, en)) selectedEntry = null;
            app.MarkDirty();
            Status("已删除条目 " + en.IP + " " + en.HostsText + "（尚未写入 hosts）");
        }

        private void ImportFile()
        {
            using (OpenFileDialog fd = new OpenFileDialog())
            {
                fd.Title = "导入 hosts 文件（追加其中的有效条目到当前列表）";
                fd.Filter = "hosts / 文本文件|*.hosts;*.txt;hosts;*.*|所有文件|*.*";
                fd.CheckFileExists = true;
                if (fd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    byte[] bytes = File.ReadAllBytes(fd.FileName);
                    string text = HostsStore.DecodeHosts(bytes);
                    HostsDocument imported = HostsDocument.Parse(text);
                    HashSet<string> existingKey = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    HashSet<string> existingHost = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (HostsEntry e in app.Doc.Entries)
                    {
                        existingKey.Add(e.IP + "|" + string.Join(" ", e.Hosts.ToArray()));
                        foreach (string h in e.Hosts) existingHost.Add(h);
                    }
                    List<HostsEntry> toAdd = new List<HostsEntry>();
                    int skippedDup = 0, skippedDisabled = 0;
                    foreach (HostsEntry e in imported.Entries)
                    {
                        if (!e.Enabled) { skippedDisabled++; continue; }
                        string k = e.IP + "|" + string.Join(" ", e.Hosts.ToArray());
                        if (existingKey.Contains(k)) { skippedDup++; continue; }
                        // 同一域名已映射到其它 IP：仍导入，交给冲突检测提示
                        HostsEntry c = e.Clone();
                        c.LineNo = -1;
                        c.Enabled = true;
                        toAdd.Add(c);
                        existingKey.Add(k);
                    }
                    if (toAdd.Count == 0)
                    {
                        ConfirmDialog.Alert(this, "没有可导入的新条目",
                            "文件中没有可新增的有效条目（重复 " + skippedDup + " 条被跳过；被注释的 " + skippedDisabled + " 条不导入）。", false);
                        return;
                    }
                    foreach (HostsEntry e in toAdd) app.Doc.AddEntry(e, null);
                    // 加一条分组注释
                    HostsLine note = new HostsLine();
                    note.Kind = LineKind.Comment;
                    note.Raw = "# 以下 " + toAdd.Count + " 条由文件导入：" + Path.GetFileName(fd.FileName);
                    int firstIdx = app.Doc.Lines.Count - toAdd.Count;
                    if (firstIdx >= 0 && firstIdx <= app.Doc.Lines.Count) app.Doc.Lines.Insert(firstIdx, note);
                    selectedEntry = toAdd[toAdd.Count - 1];
                    app.MarkDirty();
                    EnsureVisible(selectedEntry);
                    Status("已导入 " + toAdd.Count + " 条（跳过重复 " + skippedDup + " 条），点击「保存到 hosts」生效");
                }
                catch (Exception ex)
                {
                    ConfirmDialog.Alert(this, "导入失败", "读取文件出错：" + ex.Message, true);
                }
            }
        }

        private void EnsureVisible(HostsEntry e)
        {
            RefreshView();
            int idx = view.IndexOf(e);
            if (idx >= 0 && idx < grid.Rows.Count)
            {
                grid.ClearSelection();
                grid.Rows[idx].Selected = true;
                grid.CurrentCell = grid.Rows[idx].Cells[COL_IP];
                grid.FirstDisplayedScrollingRowIndex = Math.Max(0, idx - 3);
            }
        }

        public void ReloadFromDisk(bool confirm)
        {
            if (app.Dirty && confirm)
            {
                bool ok = ConfirmDialog.Show(this, "重新载入 hosts", "放弃未保存的更改？",
                    "将重新从磁盘读取 hosts 文件，当前未保存的修改会丢失。", "放弃更改并载入", true);
                if (!ok) return;
            }
            try
            {
                app.LoadFromDisk();
                app.RefreshMeta();
                selectedEntry = null;
                app.RaiseSaved();
                RefreshView();
                Status("已从磁盘重新载入 hosts，共 " + app.Doc.Entries.Count + " 条记录");
            }
            catch (Exception ex)
            {
                ConfirmDialog.Alert(this, "读取失败", "读取 hosts 文件失败：" + ex.Message, true);
            }
        }

        private void UndoChanges()
        {
            if (!app.Dirty) return;
            bool ok = ConfirmDialog.Show(this, "撤销更改", "撤销所有未保存的更改？",
                "hosts 列表将恢复为磁盘上最后一次保存的内容。", "撤销更改", true);
            if (!ok) return;
            app.LoadFromDisk();
            app.RefreshMeta();
            selectedEntry = null;
            app.RaiseSaved();
            RefreshView();
            Status("已撤销未保存的更改，恢复为磁盘上的 hosts");
        }

        private void FlushDnsOnly()
        {
            string detail;
            bool ok = Diagnostics.FlushDns(out detail);
            if (ok) { app.Store.Log("刷新DNS", detail); StatusOk(detail); }
            else { StatusErr(detail); ConfirmDialog.Alert(this, "刷新失败", detail, true); }
        }

        public void TrySave()
        {
            if (!app.Dirty)
            {
                Status("当前没有需要保存的更改");
                return;
            }
            if (!app.IsAdmin)
            {
                ConfirmDialog.Alert(this, "需要管理员权限", "当前是普通权限运行，无法写入系统 hosts 文件。\n请关闭本窗口后，右键程序选择「以管理员身份运行」。", true);
                return;
            }
            if (app.HostsReadOnly)
            {
                bool ok = ConfirmDialog.Show(this, "hosts 只读", "hosts 文件当前是只读状态",
                    "只读属性会阻止写入。是否解除 hosts 文件的只读属性并继续保存？", "解除只读并保存", false);
                if (!ok) return;
                try { app.Store.ClearReadOnly(); app.RefreshMeta(); }
                catch (Exception ex)
                {
                    ConfirmDialog.Alert(this, "解除只读失败", ex.Message, true);
                    return;
                }
            }
            string err;
            if (app.SaveCurrent(out err))
            {
                string[] parts = new string[]
                {
                    "已保存到 hosts（" + app.Doc.Entries.Count + " 条记录）",
                    app.Settings.AutoBackup ? "已自动备份" : "未开启自动备份",
                    app.Settings.FlushDnsAfterSave ? "DNS 缓存已刷新" : "未刷新 DNS 缓存"
                };
                StatusOk(string.Join(" · ", parts));
                RefreshView();
                app.Store.Log("界面", "保存成功");
            }
            else
            {
                StatusErr("保存失败：" + err);
                ConfirmDialog.Alert(this, "保存失败", err, true);
            }
        }
    }
}
