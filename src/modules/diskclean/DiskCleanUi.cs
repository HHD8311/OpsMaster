// ============================================================
//  磁盘清理（DiskCleaner）—— 界面（v11.1）
//  顶部磁盘总览 / 等级工具条 / TreeView 二级目录（清理组 → 明细叶子，
//  叶子标注软件来源与文件分类）/ 选中项说明条 /
//  底部选择汇总 + 开始清理 + 实时日志；后台 Task 执行。
//  配色全部取自 Fusion.Pal，深浅主题切换由外壳重建界面。
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DiskCleaner
{
    public class MainForm : Form
    {
        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FTitle = Fusion.Pal.FontUI(15F, FontStyle.Bold);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
        private static readonly Font FCard = Fusion.Pal.FontUI(9.5F, FontStyle.Bold);
        private static readonly Font FTree = Fusion.Pal.FontUI(9.25F, FontStyle.Regular);
        private static readonly Font FTreeBold = Fusion.Pal.FontUI(9.25F, FontStyle.Bold);
        private static readonly Font FLog = new Font("Consolas", 9F, FontStyle.Regular);

        private TableLayoutPanel _root;
        private FlowLayoutPanel _disks;
        private FlowLayoutPanel _toolbar;
        private Panel _listHost;
        private TreeView _tree;
        private Panel _infoBar;
        private Label _infoTitle, _infoDesc, _infoPath;
        private TextBox _log;
        private ProgressBar _prog;
        private Label _selInfo;
        private Button _btnScan, _btnSafe, _btnWarn, _btnAll, _btnSelectAll, _btnClear;
        private Button _btnDism, _btnCleanmgr, _btnStart, _btnCancel;
        private Button _btnExpand, _btnCollapse;

        private List<CleanItem> _items = new List<CleanItem>();
        private readonly Dictionary<string, CleanItem> _groupById = new Dictionary<string, CleanItem>(StringComparer.Ordinal);
        private readonly Dictionary<string, CleanChild> _childById = new Dictionary<string, CleanChild>(StringComparer.Ordinal);
        private bool _scanning;
        private bool _running;
        private volatile bool _cancel;
        private bool _syncing;
        private bool _disposed;

        public MainForm()
        {
            InitUi();
            Load += delegate(object s, EventArgs e) { DoScan(); };
        }

        // ==================== 骨架 ====================

        private void InitUi()
        {
            Text = "磁盘清理";
            BackColor = Fusion.Pal.Bg;
            Font = FBody;
            AutoScaleMode = AutoScaleMode.None;

            _root = new TableLayoutPanel();
            _root.Dock = DockStyle.Fill;
            _root.ColumnCount = 1;
            _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _root.RowCount = 5;
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58F));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96F));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
            _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 214F));
            Controls.Add(_root);

            BuildHeader();
            BuildDisks();
            BuildToolbar();
            BuildListHost();
            BuildBottom();
        }

        private void BuildHeader()
        {
            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg };
            _root.Controls.Add(header, 0, 0);

            Label title = new Label
            {
                Text = "磁盘清理",
                AutoSize = true,
                Font = FTitle,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                Location = new Point(18, 8)
            };
            header.Controls.Add(title);

            Label sub = new Label
            {
                Text = "DiskCleaner   ·   二级明细：按软件 / 文件类型（缓存·临时·日志·转储…）展开勾选 / 高风险单独确认",
                AutoSize = true,
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(20, 36)
            };
            header.Controls.Add(sub);

            Label admin = new Label
            {
                Text = Fusion.Sys.IsAdmin ? "管理员权限" : "普通权限（部分系统项会跳过）",
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = FSmall,
                ForeColor = Fusion.Sys.IsAdmin ? Fusion.Pal.Ok : Fusion.Pal.Warn,
                BackColor = Color.Transparent,
                Size = new Size(210, 20),
                Location = new Point(header.Width - 230, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            header.Controls.Add(admin);
        }

        private void BuildDisks()
        {
            Panel card = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Card, Margin = new Padding(12, 0, 12, 6) };
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line))
                    e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
            };
            _root.Controls.Add(card, 0, 1);

            _disks = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Fusion.Pal.Card,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(10, 8, 10, 8),
                AutoScroll = true
            };
            card.Controls.Add(_disks);
            RefreshDisks();
        }

        private void BuildToolbar()
        {
            // 自动换行工具条：窗口变窄时按钮折行，行高随内容增长（在 SizeChanged 中同步 TLP 行高）
            _toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Fusion.Pal.Bg,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoScroll = false,
                Padding = new Padding(0),
                Margin = new Padding(12, 0, 12, 0)
            };
            _root.Controls.Add(_toolbar, 0, 2);

            _btnScan = MkBtn("重新扫描", true, 88);
            _btnScan.Click += delegate { DoScan(); };

            _btnSafe = MkBtn("仅安全项", false, 104);
            _btnSafe.Click += delegate { ApplyLevel(CleanLevel.Safe); };

            _btnWarn = MkBtn("安全+谨慎", false, 100);
            _btnWarn.Click += delegate { ApplyLevel(CleanLevel.Warn); };

            _btnAll = MkBtn("全部(含高风险)", false, 122);
            _btnAll.Click += delegate { ApplyLevel(CleanLevel.Danger); };

            _btnSelectAll = MkBtn("全选", false, 56);
            _btnSelectAll.Click += delegate { SelectAll(); };

            _btnClear = MkBtn("清空", false, 56);
            _btnClear.Click += delegate { SetAllChecked(false); };

            _btnExpand = MkBtn("展开明细", false, 80);
            _btnExpand.Click += delegate { SetAllExpand(true); };

            _btnCollapse = MkBtn("收起明细", false, 80);
            _btnCollapse.Click += delegate { SetAllExpand(false); };

            _btnDism = MkBtn("DISM 组件清理", false, 128);
            _btnDism.Click += delegate { RunDismOnly(); };

            _btnCleanmgr = MkBtn("cleanmgr", false, 96);
            _btnCleanmgr.Click += delegate { OpenCleanmgr(); };

            Control[] toolbarButtons = new Control[] {
                _btnScan, _btnSafe, _btnWarn, _btnAll, _btnSelectAll, _btnClear,
                _btnExpand, _btnCollapse, _btnDism, _btnCleanmgr
            };
            foreach (Control c in toolbarButtons)
            {
                c.Margin = new Padding(0, 6, 8, 6);
                c.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                _toolbar.Controls.Add(c);
            }
            _toolbar.SizeChanged += delegate
            {
                // 窗体缩放布局进行中同步改行高会被本轮布局覆盖，延迟到布局完成后再应用
                if (_heightFitQueued) return;
                _heightFitQueued = true;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _heightFitQueued = false;
                        FitToolbarHeight();
                    });
                }
                catch { _heightFitQueued = false; }
            };
            FitToolbarHeight();
        }

        private bool _heightFitQueued;

        private bool _fittingToolbar;

        private void FitToolbarHeight()
        {
            if (_fittingToolbar || _root == null || _toolbar == null) return;
            _fittingToolbar = true;
            try
            {
                int avail = _toolbar.ClientSize.Width;
                if (avail <= 0) avail = 760;
                int rows = 1;
                int used = 0;
                const int gap = 8;
                foreach (Control c in _toolbar.Controls)
                {
                    int w = c.Width + c.Margin.Horizontal;
                    if (used > 0 && used + w > avail)
                    {
                        rows++;
                        used = w;
                    }
                    else
                    {
                        used += w;
                    }
                }
                int need = rows * 30 + (rows - 1) * 6 + 14;
                if (need < 46) need = 46;
                if (need > 150) need = 150;
                if (_root.RowStyles.Count > 2 && _root.RowStyles[2].Height != need)
                    _root.RowStyles[2].Height = need;
            }
            finally { _fittingToolbar = false; }
        }

        private void BuildListHost()
        {
            _listHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Fusion.Pal.Bg,
                Margin = new Padding(12, 0, 12, 0)
            };
            _root.Controls.Add(_listHost, 0, 3);

            // 说明条（底部）
            _infoBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 64,
                BackColor = Fusion.Pal.CardAlt,
                Padding = new Padding(10, 6, 10, 6)
            };
            _infoBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line))
                    e.Graphics.DrawRectangle(p, 0, 0, _infoBar.Width - 1, _infoBar.Height - 1);
            };
            _listHost.Controls.Add(_infoBar);

            _infoTitle = new Label
            {
                Text = "勾选上方明细；单击任一行可在此查看分类说明与实际路径。",
                Location = new Point(10, 4),
                Size = new Size(600, 18),
                Font = FCard,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft
            };
            _infoBar.Controls.Add(_infoTitle);
            _infoDesc = new Label
            {
                Text = "",
                Location = new Point(10, 22),
                Size = new Size(600, 22),
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent
            };
            _infoBar.Controls.Add(_infoDesc);
            _infoPath = new Label
            {
                Location = new Point(10, 46),
                Size = new Size(600, 16),
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                AutoEllipsis = true
            };
            _infoBar.Controls.Add(_infoPath);
            _infoBar.Resize += delegate
            {
                int w = _infoBar.Width - 20;
                _infoTitle.Width = w;
                _infoDesc.Width = w;
                _infoPath.Width = w;
            };

            // 目录树（填充剩余区域）
            Panel treeHost = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Card, Padding = new Padding(1) };
            _listHost.Controls.Add(treeHost);
            treeHost.BringToFront();

            _tree = new TreeView
            {
                Dock = DockStyle.Fill,
                CheckBoxes = true,
                ShowLines = true,
                ShowRootLines = true,
                HideSelection = false,
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                Font = FTree,
                ItemHeight = 22,
                Indent = 20,
                Scrollable = true
            };
            _tree.AfterCheck += TreeAfterCheck;
            _tree.AfterSelect += TreeAfterSelect;
            treeHost.Controls.Add(_tree);
        }

        private void BuildBottom()
        {
            Panel bottom = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Card, Margin = new Padding(12, 6, 12, 10) };
            bottom.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line))
                    e.Graphics.DrawRectangle(p, 0, 0, bottom.Width - 1, bottom.Height - 1);
            };
            _root.Controls.Add(bottom, 0, 4);

            Panel action = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Fusion.Pal.Card };
            bottom.Controls.Add(action);

            _selInfo = new Label
            {
                Text = "已选 0 项 · 约 0 B",
                AutoSize = false,
                Width = 250,
                Height = 20,
                Location = new Point(12, 14),
                ForeColor = Fusion.Pal.Text,
                Font = FBody,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft
            };
            action.Controls.Add(_selInfo);

            _btnStart = MkBtn("开始清理", true, 104);
            _btnStart.Location = new Point(268, 8);
            _btnStart.Enabled = false;
            _btnStart.Click += delegate { StartClean(false); };
            action.Controls.Add(_btnStart);

            _btnCancel = MkBtn("取消", false, 84);
            _btnCancel.Location = new Point(380, 8);
            _btnCancel.Enabled = false;
            _btnCancel.Click += delegate
            {
                _cancel = true;
                AppendLog("已请求取消：当前项目结束后停止后续清理。");
            };
            action.Controls.Add(_btnCancel);

            _prog = new ProgressBar
            {
                Location = new Point(478, 12),
                Size = new Size(220, 18),
                Style = ProgressBarStyle.Continuous,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Visible = false
            };
            action.Controls.Add(_prog);

            Label progHint = new Label
            {
                Text = "后台执行，可切换其他模块；日志实时输出。",
                AutoSize = true,
                ForeColor = Fusion.Pal.Sub,
                Font = FSmall,
                BackColor = Color.Transparent,
                Location = new Point(706, 15)
            };
            action.Controls.Add(progHint);
            action.Resize += delegate
            {
                progHint.Location = new Point(Math.Max(480, action.Width - progHint.Width - 14), 15);
            };

            Panel logHost = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Card, Padding = new Padding(8, 2, 8, 6) };
            bottom.Controls.Add(logHost);
            logHost.BringToFront();

            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Fusion.Pal.CardAlt,
                ForeColor = Fusion.Pal.Text,
                BorderStyle = BorderStyle.None,
                Font = FLog,
                Text = "等待扫描……"
            };
            logHost.Controls.Add(_log);
        }

        private Button MkBtn(string text, bool primary, int w)
        {
            Button b = new Button
            {
                Text = text,
                Width = w,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                Font = FBody,
                BackColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Card,
                ForeColor = primary ? Color.White : Fusion.Pal.Text,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = primary ? Fusion.Pal.PrimaryDeep : Fusion.Pal.Line;
            b.FlatAppearance.BorderSize = 1;
            return b;
        }

        // ==================== 磁盘总览 ====================

        private void RefreshDisks()
        {
            if (_disks == null) return;
            _disks.Controls.Clear();
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        DiskBar db = new DiskBar(d);
                        _disks.Controls.Add(db);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private class DiskBar : Control
        {
            private readonly DriveInfo _d;

            public DiskBar(DriveInfo d)
            {
                _d = d;
                Size = new Size(246, 74);
                BackColor = Fusion.Pal.Card;
                DoubleBuffered = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath gp = Fusion.Gfx.Round(r, 8))
                {
                    using (SolidBrush b = new SolidBrush(Fusion.Pal.Card))
                        g.FillPath(b, gp);
                    using (Pen p = new Pen(Fusion.Pal.Line))
                        g.DrawPath(p, gp);
                }

                long total = _d.TotalSize;
                long free = _d.AvailableFreeSpace;
                double usedPct = total > 0 ? (double)(total - free) / total : 0;
                Color barColor = usedPct >= 0.9 ? Fusion.Pal.Danger : (usedPct >= 0.8 ? Fusion.Pal.Warn : Fusion.Pal.Ok);

                string vol = "";
                try { vol = _d.VolumeLabel; } catch { }
                string head = _d.Name.TrimEnd('\\') + (string.IsNullOrEmpty(vol) ? "" : "  " + vol);
                TextRenderer.DrawText(g, head, FCard, new Rectangle(12, 8, Width - 24, 18),
                    Fusion.Pal.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

                string line = "剩余 " + DiskCleanRunner.Human(free) + " / 共 " + DiskCleanRunner.Human(total) +
                              "（" + (total > 0 ? (usedPct * 100).ToString("0.0") : "0") + "% 已用）";
                TextRenderer.DrawText(g, line, FSmall, new Rectangle(12, 28, Width - 24, 16),
                    Fusion.Pal.Sub, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

                Rectangle track = new Rectangle(12, 50, Width - 24, 10);
                using (GraphicsPath tp = Fusion.Gfx.Round(track, 5))
                using (SolidBrush tb = new SolidBrush(Fusion.Pal.LineSoft))
                    g.FillPath(tb, tp);
                int fillW = (int)Math.Max(4, Math.Round((track.Width - 2) * usedPct));
                Rectangle fill = new Rectangle(track.X + 1, track.Y + 1, fillW, track.Height - 2);
                using (GraphicsPath fp = Fusion.Gfx.Round(fill, 4))
                using (SolidBrush fb = new SolidBrush(barColor))
                    g.FillPath(fb, fp);
            }
        }

        // ==================== 扫描与目录树 ====================

        private void DoScan()
        {
            if (_scanning) return;
            _scanning = true;
            _btnScan.Enabled = false;
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            TreeNode wait = _tree.Nodes.Add("正在扫描可清理项目（目录较多时可能需要数秒）……");
            wait.ForeColor = Fusion.Pal.Sub;
            _tree.EndUpdate();
            _prog.Visible = true;
            _prog.Style = ProgressBarStyle.Marquee;
            _prog.MarqueeAnimationSpeed = 24;
            AppendLog("=== 开始扫描 ===");

            Task.Factory.StartNew(delegate
            {
                List<CleanItem> items = null;
                string err = null;
                try { items = DiskCleanScanner.Scan(); }
                catch (Exception ex) { err = ex.Message; }
                Ui(delegate
                {
                    _scanning = false;
                    _btnScan.Enabled = true;
                    _prog.Visible = false;
                    if (err != null)
                    {
                        _tree.Nodes.Clear();
                        TreeNode e = _tree.Nodes.Add("扫描失败：" + err);
                        e.ForeColor = Fusion.Pal.Danger;
                        AppendLog("扫描失败：" + err);
                        return;
                    }
                    BuildTree(items);
                    int leaves = 0;
                    foreach (CleanItem it in items) leaves += it.Children.Count;
                    AppendLog("扫描完成：" + items.Count + " 个清理组、" + leaves + " 个明细项；安全项已默认勾选。");
                });
            });
        }

        private void BuildTree(List<CleanItem> items)
        {
            _items = items;
            _groupById.Clear();
            _childById.Clear();
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            _syncing = true;
            foreach (CleanItem g in items)
            {
                _groupById[g.Id] = g;
                TreeNode gn = new TreeNode(GroupText(g))
                {
                    Tag = "g:" + g.Id,
                    ForeColor = LevelColor(g.Level),
                    NodeFont = FTreeBold
                };
                foreach (CleanChild ch in g.Children)
                {
                    _childById[ch.Id] = ch;
                    TreeNode cn = new TreeNode(ChildText(ch))
                    {
                        Tag = "l:" + ch.Id,
                        ForeColor = ch.Available ? Fusion.Pal.Text : Fusion.Pal.Sub,
                        Checked = ch.Level == CleanLevel.Safe && ch.Available
                    };
                    gn.Nodes.Add(cn);
                }
                _tree.Nodes.Add(gn);
                gn.Expand();
                UpdateGroupCheck(gn);
            }
            _syncing = false;
            _tree.EndUpdate();
            UpdateSelection();
            ShowInfo(null);
        }

        private static string GroupText(CleanItem g)
        {
            return g.Name + "　（" + g.Children.Count + " 项明细 · " +
                   DiskCleanRunner.Human(g.Size) + " · " + g.Files.ToString("N0") + " 个文件）";
        }

        private static string ChildText(CleanChild ch)
        {
            string size = ch.Size > 0 ? DiskCleanRunner.Human(ch.Size) : "—";
            string files = ch.Files > 0 ? ch.Files.ToString("N0") + " 个文件" : "未统计到文件";
            string sw = string.IsNullOrEmpty(ch.Software) ? "" : ch.Software + " · ";
            return sw + "[" + ch.Ftype + "] " + ch.Name + "　" + size + " · " + files;
        }

        private void SetAllExpand(bool expand)
        {
            foreach (TreeNode n in _tree.Nodes)
            {
                if (expand) n.Expand(); else n.Collapse();
            }
        }

        // ---------- 勾选联动 ----------

        private void TreeAfterCheck(object sender, TreeViewEventArgs e)
        {
            if (_syncing) return;
            bool isGroup = e.Node.Tag is string && ((string)e.Node.Tag).StartsWith("g:");
            if (isGroup)
            {
                CleanItem g = FindGroup(((string)e.Node.Tag).Substring(2));
                bool hasDanger = false;
                foreach (TreeNode cn in e.Node.Nodes)
                {
                    CleanChild ch = ChildOf(cn);
                    if (ch != null && ch.Level == CleanLevel.Danger) hasDanger = true;
                }
                if (e.Node.Checked && hasDanger)
                {
                    string text = "你勾选了组「" + g.Name + "」中的高风险明细。\r\n\r\n" +
                                  "高风险项删除后可能无法恢复（旧系统 / 还原点 / 休眠等）。\r\n确认勾选该组全部明细吗？";
                    DialogResult r = Fusion.Dlg.Show(this, text, "高风险操作确认",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes)
                    {
                        _syncing = true;
                        e.Node.Checked = false;
                        _syncing = false;
                        UpdateSelection();
                        return;
                    }
                }
                _syncing = true;
                foreach (TreeNode cn in e.Node.Nodes)
                {
                    CleanChild ch = ChildOf(cn);
                    if (ch == null) continue;
                    cn.Checked = e.Node.Checked && ch.Available;
                }
                _syncing = false;
            }
            else
            {
                CleanChild ch = FindChild(((string)e.Node.Tag).Substring(2));
                if (e.Node.Checked && ch != null && ch.Level == CleanLevel.Danger)
                {
                    DialogResult r = Fusion.Dlg.Show(this,
                        "你勾选了高风险明细「" + ch.Name + "」。\r\n\r\n" + ch.Note +
                        "\r\n\r\n删除/关闭后可能无法恢复，确认要勾选吗？",
                        "高风险操作确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                    if (r != DialogResult.Yes)
                    {
                        _syncing = true;
                        e.Node.Checked = false;
                        _syncing = false;
                    }
                }
            }
            UpdateGroupCheck(e.Node.Parent ?? e.Node);
            UpdateSelection();
        }

        private void UpdateGroupCheck(TreeNode groupNode)
        {
            if (groupNode == null) return;
            int total = groupNode.Nodes.Count;
            int on = 0;
            foreach (TreeNode cn in groupNode.Nodes) if (cn.Checked) on++;
            _syncing = true;
            groupNode.Checked = total > 0 && on == total;
            _syncing = false;
            CleanItem g = FindGroup(((string)groupNode.Tag).Substring(2));
            if (g != null) groupNode.Text = (on > 0 && on < total ? "◐ " : "") + GroupText(g);
        }

        private void TreeAfterSelect(object sender, TreeViewEventArgs e)
        {
            ShowInfo(e.Node);
        }

        private void ShowInfo(TreeNode node)
        {
            if (node == null)
            {
                _infoTitle.Text = "勾选上方明细；单击任一行可在此查看分类说明与实际路径。";
                _infoDesc.Text = "";
                _infoPath.Text = "";
                return;
            }
            string tag = node.Tag as string;
            if (tag == null) return;
            if (tag.StartsWith("g:"))
            {
                CleanItem g = FindGroup(tag.Substring(2));
                if (g == null) return;
                _infoTitle.Text = "【" + LevelText(g.Level) + "】" + g.Name +
                                  "（" + g.Children.Count + " 个明细）";
                _infoDesc.Text = g.Explain;
                _infoPath.Text = g.Path ?? "";
            }
            else
            {
                CleanChild ch = FindChild(tag.Substring(2));
                if (ch == null) return;
                _infoTitle.Text = "[" + ch.Ftype + "] " + ch.Software + " · " + ch.Name +
                                  (ch.NeedAdmin ? "（需管理员）" : "");
                _infoDesc.Text = ch.Note ?? "";
                _infoPath.Text = ch.Path ?? "";
            }
        }

        private CleanItem FindGroup(string id)
        {
            CleanItem g;
            return _groupById.TryGetValue(id, out g) ? g : null;
        }

        private CleanChild FindChild(string id)
        {
            CleanChild c;
            return _childById.TryGetValue(id, out c) ? c : null;
        }

        private CleanChild ChildOf(TreeNode n)
        {
            if (n == null || n.Tag == null) return null;
            string tag = n.Tag as string;
            if (tag == null || !tag.StartsWith("l:")) return null;
            return FindChild(tag.Substring(2));
        }

        // ---------- 等级选择 ----------

        private void ApplyLevel(CleanLevel max)
        {
            if (_items.Count == 0) { Fusion.Dlg.Show(this, "请先点击「重新扫描」。", "提示"); return; }
            if (max == CleanLevel.Danger)
            {
                if (!ConfirmDanger("一键选择全部项目",
                    "「全部（含高风险）」会勾选 Windows.old、升级临时目录、卷影副本、休眠文件等不可恢复项目。\r\n这些操作删除后无法还原，确认要全部勾选吗？"))
                {
                    SetLevelChecks(CleanLevel.Warn);
                    return;
                }
            }
            SetLevelChecks(max);
        }

        private void SelectAll()
        {
            if (_items.Count == 0) return;
            if (!ConfirmDanger("全选", "「全选」包含全部高风险项（Windows.old、卷影副本、休眠文件等），删除后不可恢复。\r\n确认全选吗？"))
            {
                SetLevelChecks(CleanLevel.Warn);
                return;
            }
            SetAllChecked(true);
        }

        private void SetLevelChecks(CleanLevel max)
        {
            _syncing = true;
            foreach (TreeNode gn in _tree.Nodes)
            {
                foreach (TreeNode cn in gn.Nodes)
                {
                    CleanChild ch = ChildOf(cn);
                    if (ch == null) continue;
                    cn.Checked = ch.Available && ch.Level <= max;
                }
                UpdateGroupCheck(gn);
            }
            _syncing = false;
            UpdateSelection();
        }

        private void SetAllChecked(bool v)
        {
            _syncing = true;
            foreach (TreeNode gn in _tree.Nodes)
            {
                foreach (TreeNode cn in gn.Nodes)
                {
                    CleanChild ch = ChildOf(cn);
                    if (ch == null) continue;
                    cn.Checked = v && ch.Available;
                }
                UpdateGroupCheck(gn);
            }
            _syncing = false;
            UpdateSelection();
        }

        private bool ConfirmDanger(string title, string text)
        {
            DialogResult r = Fusion.Dlg.Show(this, text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            return r == DialogResult.Yes;
        }

        private void UpdateSelection()
        {
            int n = 0;
            long sum = 0;
            bool adminWarn = false;
            foreach (KeyValuePair<string, CleanChild> kv in _childById)
            {
                CleanChild ch = kv.Value;
                if (!IsChildChecked(ch.Id)) continue;
                n++;
                sum += ch.Size;
                if (ch.NeedAdmin && !Fusion.Sys.IsAdmin) adminWarn = true;
            }
            string extra = adminWarn ? "　（含需管理员项，非提权将部分跳过）" : "";
            _selInfo.Text = "已选 " + n + " 项明细 · 约 " + DiskCleanRunner.Human(sum) + extra;
            _btnStart.Enabled = n > 0 && !_running;
        }

        private bool IsChildChecked(string id)
        {
            foreach (TreeNode gn in _tree.Nodes)
            {
                foreach (TreeNode cn in gn.Nodes)
                {
                    if (cn.Tag is string && (string)cn.Tag == "l:" + id) return cn.Checked;
                }
            }
            return false;
        }

        // ==================== 执行清理 ====================

        private void StartClean(bool dismOnly)
        {
            if (_running) return;
            List<string> ids = new List<string>();
            List<string> groupNames = new List<string>();
            long sum = 0;
            bool hasDanger = false;
            bool hasAdmin = false;
            foreach (TreeNode gn in _tree.Nodes)
            {
                int groupCount = 0;
                foreach (TreeNode cn in gn.Nodes)
                {
                    CleanChild ch = ChildOf(cn);
                    if (ch == null || !cn.Checked) continue;
                    ids.Add(ch.Id);
                    sum += ch.Size;
                    groupCount++;
                    if (ch.Level == CleanLevel.Danger) hasDanger = true;
                    if (ch.NeedAdmin && !Fusion.Sys.IsAdmin) hasAdmin = true;
                }
                if (groupCount > 0)
                {
                    CleanItem g = FindGroup(((string)gn.Tag).Substring(2));
                    groupNames.Add("· [" + LevelText(g.Level) + "] " + g.Name + "（" + groupCount + " 项明细）");
                }
            }
            if (ids.Count == 0 && !dismOnly)
            {
                Fusion.Dlg.Show(this, "请先勾选要清理的明细项（展开清理组后勾选）。", "提示");
                return;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("即将清理 ").Append(ids.Count).Append(" 个明细项（约 ")
              .Append(DiskCleanRunner.Human(sum)).Append("），涉及：\r\n\r\n");
            foreach (string line in groupNames) sb.Append(line).Append("\r\n");
            if (dismOnly) sb.Append("· [谨慎] 组件存储清理（DISM，耗时可能很长）\r\n");
            sb.Append("\r\n被占用的文件会自动跳过；清理期间请勿关闭程序。");
            if (hasDanger) sb.Append("\r\n其中包含高风险项，删除后不可恢复！");
            if (hasAdmin) sb.Append("\r\n当前不是管理员，需管理员的项目可能失败或部分跳过。");

            DialogResult dr = Fusion.Dlg.Show(this, sb.ToString(), "确认清理",
                MessageBoxButtons.YesNo, hasDanger ? MessageBoxIcon.Warning : MessageBoxIcon.Question);
            if (dr != DialogResult.Yes) return;

            RunRunner(ids, dismOnly);
        }

        private void RunDismOnly()
        {
            if (_running) return;
            DialogResult dr = Fusion.Dlg.Show(this,
                "将执行 DISM 组件存储清理（StartComponentCleanup）。\r\n\r\n" +
                "该操作可能需要数分钟到数十分钟，期间界面日志会实时输出；\r\n" +
                "清理后已安装的更新将无法卸载。需要管理员权限。\r\n\r\n确认执行吗？",
                "系统组件清理", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (dr != DialogResult.Yes) return;
            RunRunner(new List<string>(), true);
        }

        private void RunRunner(List<string> ids, bool runDism)
        {
            _running = true;
            _cancel = false;
            SetRunningUi(true);
            AppendLog("=== " + DateTime.Now.ToString("HH:mm:ss") + " 开始清理（" + ids.Count + " 项明细" +
                      (runDism ? "，含 DISM" : "") + "）===");

            Task.Factory.StartNew(delegate
            {
                CleanResult result = null;
                string err = null;
                try
                {
                    result = DiskCleanRunner.Run(ids, runDism,
                        delegate(string id, string msg)
                        {
                            string tag = id == "__summary" ? "" : "[" + IdName(id) + "] ";
                            Ui(delegate { AppendLog(tag + msg); });
                        },
                        delegate { return _cancel; });
                }
                catch (Exception ex) { err = ex.Message; }

                Ui(delegate
                {
                    _running = false;
                    SetRunningUi(false);
                    RefreshDisks();
                    if (err != null)
                    {
                        AppendLog("清理异常：" + err);
                        Fusion.Dlg.Show(this, "清理过程中出现异常：" + err, "磁盘清理",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        WriteAudit(false, 0, 0, 1, "异常：" + err);
                        return;
                    }
                    AppendLog("=== 完成：释放 " + DiskCleanRunner.Human(result.FreedBytes) +
                              "，删除文件 " + result.DeletedFiles + "，失败/跳过 " + result.Failed + " ===");
                    WriteAudit(result.Failed == 0, result.FreedBytes, result.DeletedFiles, result.Failed,
                        "释放 " + DiskCleanRunner.Human(result.FreedBytes) + "；删除文件 " +
                        result.DeletedFiles + "；失败/跳过 " + result.Failed);
                    string msg = "清理完成。\r\n\r\n" +
                                 "实际释放空间：" + DiskCleanRunner.Human(result.FreedBytes) + "\r\n" +
                                 "删除文件：" + result.DeletedFiles.ToString("N0") + " 个\r\n" +
                                 "失败/跳过：" + result.Failed + " 项（多为被占用或无权限）\r\n\r\n" +
                                 "磁盘容量条已刷新，详细过程见下方日志与 logs\\操作审计.log。";
                    Fusion.Dlg.Show(this, msg, "清理结果", MessageBoxButtons.OK,
                        result.Failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                });
            });
        }

        private void WriteAudit(bool ok, long freed, int files, int failed, string detail)
        {
            try
            {
                Fusion.OpsAudit.Write("磁盘清理", "清理", Environment.MachineName, ok,
                    detail + "；释放=" + DiskCleanRunner.Human(freed));
            }
            catch { }
        }

        private void SetRunningUi(bool running)
        {
            _btnStart.Enabled = !running && CountChecked() > 0;
            _btnCancel.Enabled = running;
            _btnScan.Enabled = !running;
            _btnDism.Enabled = !running;
            _prog.Visible = running;
            if (running)
            {
                _prog.Style = ProgressBarStyle.Marquee;
                _prog.MarqueeAnimationSpeed = 24;
            }
            else
            {
                _prog.Style = ProgressBarStyle.Continuous;
                _prog.Value = 0;
            }
            _tree.Enabled = !running;
        }

        private int CountChecked()
        {
            int n = 0;
            foreach (TreeNode gn in _tree.Nodes)
                foreach (TreeNode cn in gn.Nodes)
                    if (cn.Checked) n++;
            return n;
        }

        private void OpenCleanmgr()
        {
            try { System.Diagnostics.Process.Start("cleanmgr.exe"); }
            catch (Exception ex)
            {
                Fusion.Dlg.Show(this, "无法打开系统磁盘清理：" + ex.Message, "提示");
            }
        }

        private string IdName(string id)
        {
            CleanChild ch;
            if (_childById.TryGetValue(id, out ch)) return ch.Software + "·" + ch.Name;
            CleanItem g;
            if (_groupById.TryGetValue(id, out g)) return g.Name;
            return id;
        }

        private static Color LevelColor(CleanLevel l)
        {
            if (l == CleanLevel.Safe) return Fusion.Pal.Ok;
            if (l == CleanLevel.Warn) return Fusion.Pal.Warn;
            return Fusion.Pal.Danger;
        }

        private static string LevelText(CleanLevel l)
        {
            return l == CleanLevel.Safe ? "安全" : (l == CleanLevel.Warn ? "谨慎" : "高风险");
        }

        // ==================== 线程 / 日志 ====================

        private void Ui(MethodInvoker a)
        {
            if (_disposed || IsDisposed) return;
            try { BeginInvoke(a); }
            catch { }
        }

        private void AppendLog(string s)
        {
            if (_log == null || string.IsNullOrEmpty(s)) return;
            if (_log.InvokeRequired)
            {
                try { _log.BeginInvoke((MethodInvoker)delegate { AppendLog(s); }); }
                catch { }
                return;
            }
            string line = s.Replace("\r\n", "\n").TrimEnd('\n');
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + "\r\n");
            if (_log.TextLength > 200000) _log.Text = _log.Text.Substring(_log.TextLength - 150000);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        protected override void Dispose(bool disposing)
        {
            _disposed = true;
            base.Dispose(disposing);
        }
    }
}
