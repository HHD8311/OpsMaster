// ============================================================
//  注册表管理（RegMaster）—— 主界面
//  结构：页头（标题 / 副标题 / 权限胶囊）+ 左侧根键树 + 右侧地址栏 / 值表 / 搜索结果 + 底部状态栏
//  风格：统一 Fusion.Pal 调色板（砂米底 + 暖白卡片 + 青绿主色 + 1px 描边）
//  说明：编译器为 .NET Framework 4.0 自带 csc（C# 5），不使用字符串内插、?.、nameof、out var。
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RegMaster
{
    public class MainForm : Form
    {
        private const string PageTitle = "注册表管理";
        private const string PageSub = "RegMaster   ·   注册表浏览 / 搜索 / 编辑 / 导入导出（改前自动备份）";
        private const int MaxSearchResults = 300;
        private const int MaxSearchNodes = 4000;
        private const int MaxSearchDepth = 24;
        private const int SoftWaitMs = 180;      // 后台操作软等待上限（保证 UI 不卡过 200ms）

        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FBodyBold = Fusion.Pal.FontUI(9F, FontStyle.Bold);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);

        // ── 控件 ──
        private TextBox _addr;
        private TreeView _tree;
        private DataGridView _grid;
        private ListView _results;
        private TextBox _searchBox;
        private Label _status;
        private Label _scopeLabel;
        private Label _countLabel;
        private Button _btnSearch;
        private Button _btnStop;
        private PillLabel _pill;

        // ── 状态 ──
        private string _currentPath = "";
        private List<string[]> _rows = new List<string[]>();
        private readonly HashSet<TreeNode> _loadedNodes = new HashSet<TreeNode>();
        private bool _suppressTree;
        private bool _busy;
        private string _lastOp = "就绪";

        // 搜索
        private readonly List<RegItem> _hits = new List<RegItem>();
        private Rg.CancelFlag _searchFlag;
        private volatile bool _searching;
        private volatile bool _searchDone;
        private volatile bool _searchTruncated;
        private int _searchVisited;
        private System.Windows.Forms.Timer _searchTimer;

        public MainForm()
        {
            InitUi();
            BuildTree();
            Navigate("HKEY_CURRENT_USER\\Software");
        }

        // ==================== 界面 ====================

        private void InitUi()
        {
            Text = PageTitle;
            BackColor = Fusion.Pal.Bg;
            Font = FBody;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;

            BuildHeader();

            // ---- 底部状态栏 ----
            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 40;
            bar.BackColor = Fusion.Pal.Card;
            bar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line))
                    e.Graphics.DrawLine(p, 0, 0, bar.Width, 0);
            };
            Controls.Add(bar);

            _status = new Label();
            _status.Dock = DockStyle.Fill;
            _status.AutoSize = false;
            _status.AutoEllipsis = true;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Padding = new Padding(18, 0, 18, 0);
            _status.Font = FBody;
            _status.ForeColor = Fusion.Pal.Sub;
            _status.BackColor = Fusion.Pal.Card;
            _status.Text = "就绪";
            bar.Controls.Add(_status);

            // ---- 主体 ----
            Panel body = new Panel();
            body.Dock = DockStyle.Fill;
            body.BackColor = Fusion.Pal.Bg;
            body.Padding = new Padding(18, 0, 18, 12);
            Controls.Add(body);
            body.BringToFront();

            Panel rightRoot = new Panel();
            rightRoot.Dock = DockStyle.Fill;
            rightRoot.BackColor = Fusion.Pal.Bg;
            rightRoot.Padding = new Padding(12, 0, 0, 0);

            Panel leftHost = new Panel();
            leftHost.Dock = DockStyle.Left;
            leftHost.Width = 312;
            leftHost.BackColor = Fusion.Pal.Bg;

            body.Controls.Add(rightRoot);
            body.Controls.Add(leftHost);
            rightRoot.BringToFront();

            BuildLeft(leftHost);
            BuildRight(rightRoot);

            // 搜索轮询定时器（后台线程不碰界面控件）
            _searchTimer = new System.Windows.Forms.Timer();
            _searchTimer.Interval = 120;
            _searchTimer.Tick += delegate { PollSearch(); };

            KeyDown += MainKeyDown;
        }

        private void BuildHeader()
        {
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 74;
            header.BackColor = Fusion.Pal.Bg;
            Controls.Add(header);

            Label title = new Label();
            title.Text = PageTitle;
            title.AutoSize = true;
            title.Font = Fusion.Pal.FontUI(15F, FontStyle.Bold);
            title.ForeColor = Fusion.Pal.Text;
            title.BackColor = Color.Transparent;
            title.Location = new Point(22, 12);
            header.Controls.Add(title);

            Label sub = new Label();
            sub.Text = PageSub;
            sub.AutoSize = true;
            sub.Font = FBody;
            sub.ForeColor = Fusion.Pal.Sub;
            sub.BackColor = Color.Transparent;
            sub.Location = new Point(24, 44);
            header.Controls.Add(sub);

            bool admin = Rg.IsAdmin();
            _pill = new PillLabel(admin ? "管理员权限" : "普通权限");
            _pill.SetBounds(header.Width - 160, 22, 138, 26);
            _pill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(_pill);
            header.Resize += delegate
            {
                _pill.Left = header.ClientSize.Width - _pill.Width - 22;
            };
        }

        // ---- 左侧：根键树 ----
        private void BuildLeft(Panel host)
        {
            Panel card = NewCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(1);
            host.Controls.Add(card);

            // 停靠顺序说明：后加入的控件先停靠，所以提示行先加、标题后加，标题才会在最上方
            Label tip = new Label();
            tip.Text = "展开加载子键，单击切换当前键";
            tip.Dock = DockStyle.Top;
            tip.Height = 22;
            tip.TextAlign = ContentAlignment.MiddleLeft;
            tip.Padding = new Padding(12, 0, 0, 0);
            tip.Font = FSmall;
            tip.ForeColor = Fusion.Pal.Sub;
            tip.BackColor = Fusion.Pal.Card;
            card.Controls.Add(tip);

            Label title = new Label();
            title.Text = "注册表根键";
            title.Dock = DockStyle.Top;
            title.Height = 34;
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.Padding = new Padding(12, 0, 0, 0);
            title.Font = FBodyBold;
            title.ForeColor = Fusion.Pal.Text;
            title.BackColor = Fusion.Pal.Card;
            card.Controls.Add(title);

            _tree = new TreeView();
            _tree.Dock = DockStyle.Fill;
            _tree.BorderStyle = BorderStyle.None;
            _tree.BackColor = Fusion.Pal.Card;
            _tree.ForeColor = Fusion.Pal.Text;
            _tree.Font = FBody;
            _tree.ItemHeight = 28;
            _tree.Indent = 18;
            _tree.HideSelection = false;
            _tree.FullRowSelect = true;
            _tree.ShowLines = true;
            _tree.ShowPlusMinus = true;
            _tree.ShowRootLines = true;
            _tree.PathSeparator = "\\";
            _tree.BeforeExpand += TreeBeforeExpand;
            _tree.AfterSelect += TreeAfterSelect;
            card.Controls.Add(_tree);
            _tree.BringToFront();
        }

        // ---- 右侧：地址栏 + 值表 + 搜索结果 ----
        private void BuildRight(Panel host)
        {
            // ① 值表卡片（Fill）：表格贴满卡片，仅留 2px 内边距，右侧不留白
            Panel gridCard = NewCard();
            gridCard.Dock = DockStyle.Fill;
            gridCard.Padding = new Padding(2, 2, 2, 2);

            Panel gridHead = new Panel();
            gridHead.Dock = DockStyle.Top;
            gridHead.Height = 32;
            gridHead.BackColor = Fusion.Pal.Card;
            gridCard.Controls.Add(gridHead);

            Label gl = new Label();
            gl.Text = "当前键下的值";
            gl.Dock = DockStyle.Left;
            gl.Width = 180;
            gl.TextAlign = ContentAlignment.MiddleLeft;
            gl.Padding = new Padding(10, 0, 0, 0);
            gl.Font = FBodyBold;
            gl.ForeColor = Fusion.Pal.Text;
            gl.BackColor = Fusion.Pal.Card;
            gridHead.Controls.Add(gl);

            _countLabel = new Label();
            _countLabel.Dock = DockStyle.Right;
            _countLabel.Width = 220;
            _countLabel.TextAlign = ContentAlignment.MiddleRight;
            _countLabel.Padding = new Padding(0, 0, 10, 0);
            _countLabel.Font = FSmall;
            _countLabel.ForeColor = Fusion.Pal.Sub;
            _countLabel.BackColor = Fusion.Pal.Card;
            gridHead.Controls.Add(_countLabel);

            _grid = new DataGridView();
            _grid.Dock = DockStyle.Fill;
            StyleGrid(_grid);

            DataGridViewTextBoxColumn c1 = new DataGridViewTextBoxColumn();
            c1.HeaderText = "名称";
            c1.Name = "colName";
            c1.Width = 220;
            c1.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c1);

            DataGridViewTextBoxColumn c2 = new DataGridViewTextBoxColumn();
            c2.HeaderText = "类型";
            c2.Name = "colType";
            c2.Width = 150;
            c2.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c2);

            DataGridViewTextBoxColumn c3 = new DataGridViewTextBoxColumn();
            c3.HeaderText = "数据";
            c3.Name = "colData";
            c3.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            c3.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c3);

            _grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex >= 0) ModifyValue();
            };
            _grid.KeyDown += GridKeyDown;
            _grid.CellMouseEnter += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                try
                {
                    DataGridViewCell cell = _grid.Rows[e.RowIndex].Cells[e.ColumnIndex];
                    cell.ToolTipText = cell.Value == null ? "" : cell.Value.ToString();
                }
                catch { }
            };
            gridCard.Controls.Add(_grid);
            _grid.BringToFront();

            // ② 地址栏卡片（Top）
            Panel addrCard = NewCard();
            addrCard.Dock = DockStyle.Top;
            addrCard.Height = 134;
            addrCard.Padding = new Padding(12, 10, 12, 8);

            Panel addrRow = new Panel();
            addrRow.Dock = DockStyle.Top;
            addrRow.Height = 34;
            addrRow.BackColor = Fusion.Pal.Card;
            addrCard.Controls.Add(addrRow);

            Label al = new Label();
            al.Text = "地址";
            al.Dock = DockStyle.Left;
            al.Width = 40;
            al.TextAlign = ContentAlignment.MiddleLeft;
            al.Font = FBodyBold;
            al.ForeColor = Fusion.Pal.Sub;
            al.BackColor = Fusion.Pal.Card;
            addrRow.Controls.Add(al);

            FlowLayoutPanel addrBtns = NewButtonRow();
            addrBtns.Dock = DockStyle.Right;
            addrBtns.Width = 274;
            addrBtns.Padding = new Padding(0, 1, 0, 0);
            addrBtns.BackColor = Fusion.Pal.Card;
            addrRow.Controls.Add(addrBtns);

            Button btnGo = MakeButton("转到", 58, true);
            btnGo.Margin = new Padding(6, 0, 0, 0);
            btnGo.Click += delegate { GoAddress(); };
            addrBtns.Controls.Add(btnGo);          // 最右：主操作

            Button btnFav = MakeButton("收藏", 58, true);
            btnFav.Margin = new Padding(6, 0, 0, 0);
            btnFav.Click += delegate { ShowFavoritesMenu(btnFav); };
            addrBtns.Controls.Add(btnFav);

            Button btnRefresh = MakeButton("刷新", 58);
            btnRefresh.Margin = new Padding(6, 0, 0, 0);
            btnRefresh.Click += delegate { RefreshCurrent(); };
            addrBtns.Controls.Add(btnRefresh);

            Button btnUp = MakeButton("上一级", 68);
            btnUp.Margin = new Padding(6, 0, 0, 0);
            btnUp.Click += delegate { GoUp(); };
            addrBtns.Controls.Add(btnUp);

            RoundField addrField = new RoundField();
            addrField.Dock = DockStyle.Fill;
            addrRow.Controls.Add(addrField);
            addrField.BringToFront();   // Fill 放到最前，最后停靠才不会被按钮行挤压

            _addr = addrField.Inner;
            _addr.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    GoAddress();
                }
            };

            FlowLayoutPanel ops = new FlowLayoutPanel();
            ops.Dock = DockStyle.Top;
            ops.Height = 82;
            ops.BackColor = Fusion.Pal.Card;
            ops.WrapContents = true;
            ops.FlowDirection = FlowDirection.LeftToRight;
            ops.Padding = new Padding(0, 8, 0, 0);
            addrCard.Controls.Add(ops);
            ops.BringToFront();

            AddOp(ops, "新建值", delegate { NewValue(); });
            AddOp(ops, "修改值", delegate { ModifyValue(); });
            AddOp(ops, "删除值", delegate { DeleteValue(); });
            AddOp(ops, "新建子键", delegate { NewSubKey(); });
            AddOp(ops, "删除子键", delegate { DeleteSubKey(); });
            AddOp(ops, "复制路径", delegate { CopyPath(); });
            AddOp(ops, "备份整个键", delegate { BackupKey(); });
            AddOp(ops, "清理备份", delegate { CleanBackups(); });
            AddOp(ops, "导入 .reg", delegate { ImportReg(); });
            AddOp(ops, "导出 .reg", delegate { ExportReg(); });

            // ③ 搜索卡片（Bottom）：结果表贴满卡片（2px 内边距），行内控件用内边距留白
            Panel searchCard = NewCard();
            searchCard.Dock = DockStyle.Bottom;
            searchCard.Height = 198;
            searchCard.Padding = new Padding(2, 2, 2, 2);

            Panel srow = new Panel();
            srow.Dock = DockStyle.Top;
            srow.Height = 36;
            srow.Padding = new Padding(10, 0, 10, 0);
            srow.BackColor = Fusion.Pal.Card;
            searchCard.Controls.Add(srow);

            Label sl = new Label();
            sl.Text = "搜索";
            sl.Dock = DockStyle.Left;
            sl.Width = 40;
            sl.TextAlign = ContentAlignment.MiddleLeft;
            sl.Font = FBodyBold;
            sl.ForeColor = Fusion.Pal.Sub;
            sl.BackColor = Fusion.Pal.Card;
            srow.Controls.Add(sl);

            FlowLayoutPanel sBtns = NewButtonRow();
            sBtns.Dock = DockStyle.Right;
            sBtns.Width = 148;
            sBtns.Padding = new Padding(0, 1, 0, 0);
            sBtns.BackColor = Fusion.Pal.Card;
            srow.Controls.Add(sBtns);

            _btnSearch = MakeButton("搜索", 62, true);
            _btnSearch.Margin = new Padding(6, 0, 0, 0);
            _btnSearch.Click += delegate { StartSearch(); };
            sBtns.Controls.Add(_btnSearch);

            _btnStop = MakeButton("停止", 62);
            _btnStop.Margin = new Padding(6, 0, 0, 0);
            _btnStop.Enabled = false;
            _btnStop.Click += delegate
            {
                if (_searchFlag != null) _searchFlag.Set();
                SetStatus("已请求停止搜索……");
            };
            sBtns.Controls.Add(_btnStop);

            RoundField searchField = new RoundField();
            searchField.Dock = DockStyle.Fill;
            srow.Controls.Add(searchField);
            searchField.BringToFront();

            _searchBox = searchField.Inner;
            _searchBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; StartSearch(); }
            };

            _scopeLabel = new Label();
            _scopeLabel.Dock = DockStyle.Top;
            _scopeLabel.Height = 22;
            _scopeLabel.TextAlign = ContentAlignment.MiddleLeft;
            _scopeLabel.Padding = new Padding(48, 0, 10, 0);
            _scopeLabel.Font = FSmall;
            _scopeLabel.ForeColor = Fusion.Pal.Sub;
            _scopeLabel.BackColor = Fusion.Pal.Card;
            _scopeLabel.Text = "范围：当前根键 · 子键名 / 值名 / 值数据 · 最多 " + MaxSearchResults + " 条";
            searchCard.Controls.Add(_scopeLabel);
            _scopeLabel.BringToFront();

            _results = new ListView();
            _results.Dock = DockStyle.Fill;
            _results.View = View.Details;
            _results.FullRowSelect = true;
            _results.MultiSelect = false;
            _results.HideSelection = false;
            _results.GridLines = false;
            _results.BorderStyle = BorderStyle.None;
            _results.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _results.BackColor = Fusion.Pal.Card;
            _results.ForeColor = Fusion.Pal.Text;
            _results.Font = FSmall;
            _results.OwnerDraw = true;
            // 用 1px 高的占位图撑开行高（ListView 行高由 ImageList 决定）
            ImageList rowHeight = new ImageList();
            rowHeight.ImageSize = new Size(1, 28);
            rowHeight.ColorDepth = ColorDepth.Depth32Bit;
            _results.SmallImageList = rowHeight;
            _results.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                using (SolidBrush b = new SolidBrush(Fusion.Pal.CardAlt)) e.Graphics.FillRectangle(b, e.Bounds);
                using (Pen p = new Pen(Fusion.Pal.Line))
                    e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height - 1);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, FBodyBold, tr, Fusion.Pal.Sub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            _results.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { e.DrawDefault = false; };
            _results.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                bool sel = (e.ItemState & ListViewItemStates.Selected) != 0;
                using (SolidBrush b = new SolidBrush(sel ? Fusion.Pal.Sel : Fusion.Pal.Card))
                    e.Graphics.FillRectangle(b, e.Bounds);
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, FSmall, tr, Fusion.Pal.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                using (Pen p = new Pen(Fusion.Pal.LineSoft))
                    e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            };
            _results.Columns.Add("路径", 360, HorizontalAlignment.Left);
            _results.Columns.Add("匹配内容", 320, HorizontalAlignment.Left);
            _results.DoubleClick += delegate { JumpToHit(); };
            _results.Resize += delegate
            {
                if (_results.Columns.Count < 2) return;
                int w = _results.ClientSize.Width - _results.Columns[0].Width - 4;
                _results.Columns[1].Width = w < 120 ? 120 : w;
            };
            searchCard.Controls.Add(_results);
            _results.BringToFront();

            // 用 12px 间距容器包住中间的值表卡片（三块卡片之间保持 12px 间距）
            Panel fillHost = new Panel();
            fillHost.Dock = DockStyle.Fill;
            fillHost.BackColor = Fusion.Pal.Bg;
            fillHost.Padding = new Padding(0, 12, 0, 12);
            fillHost.Controls.Add(gridCard);

            // 停靠顺序：Fill 先加，Top / Bottom 后加，最后把 Fill 提回最前
            host.Controls.Add(fillHost);
            host.Controls.Add(addrCard);
            host.Controls.Add(searchCard);
            fillHost.BringToFront();
        }

        // 值表样式（与工程其它模块一致：暖白底 + 浅灰表头 + 淡青选中）
        private void StyleGrid(DataGridView g)
        {
            g.BorderStyle = BorderStyle.None;
            g.BackgroundColor = Fusion.Pal.Card;
            g.EnableHeadersVisualStyles = false;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.AllowUserToResizeColumns = true;
            g.RowHeadersVisible = false;
            g.MultiSelect = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.ReadOnly = true;
            g.AutoGenerateColumns = false;
            g.GridColor = Fusion.Pal.LineSoft;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = 32;
            g.RowTemplate.Height = 28;
            g.ColumnHeadersDefaultCellStyle.BackColor = Fusion.Pal.CardAlt;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Fusion.Pal.Sub;
            g.ColumnHeadersDefaultCellStyle.Font = FBodyBold;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Fusion.Pal.CardAlt;
            g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Fusion.Pal.Sub;
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(10, 0, 0, 0);
            g.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            g.DefaultCellStyle.BackColor = Fusion.Pal.Card;
            g.DefaultCellStyle.ForeColor = Fusion.Pal.Text;
            g.DefaultCellStyle.Font = FBody;
            g.DefaultCellStyle.SelectionBackColor = Fusion.Pal.Sel;
            g.DefaultCellStyle.SelectionForeColor = Fusion.Pal.Text;
            g.DefaultCellStyle.Padding = new Padding(10, 0, 6, 0);
            g.ScrollBars = ScrollBars.Vertical;
            g.ShowCellToolTips = true;
            g.StandardTab = true;
        }

        // 白卡片：暖白底 + 1px Pal.Line 描边 + 10px 圆角（按圆角区域裁剪子控件）
        private Panel NewCard()
        {
            Panel p = new Panel();
            p.BackColor = Fusion.Pal.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
                if (r.Width <= 2 || r.Height <= 2) return;
                using (GraphicsPath path = Fusion.Gfx.Round(r, 10))
                using (Pen pen = new Pen(Fusion.Pal.Line, 1f))
                    e.Graphics.DrawPath(pen, path);
            };
            p.Resize += delegate
            {
                if (p.Width <= 4 || p.Height <= 4) return;
                Region old = p.Region;
                p.Region = new Region(Fusion.Gfx.Round(new Rectangle(0, 0, p.Width, p.Height), 10));
                if (old != null) old.Dispose();
            };
            return p;
        }

        // 按钮排队容器：从右往左排布，不换行
        private FlowLayoutPanel NewButtonRow()
        {
            FlowLayoutPanel row = new FlowLayoutPanel();
            row.FlowDirection = FlowDirection.RightToLeft;
            row.WrapContents = false;
            row.AutoScroll = false;
            row.BackColor = Fusion.Pal.Card;
            return row;
        }

        private Button MakeButton(string text, int width)
        {
            return MakeButton(text, width, false);
        }

        // primary = true：琥珀色主操作按钮（白字、无描边）
        private Button MakeButton(string text, int width, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.Width = width;
            b.Height = 30;
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = primary ? Fusion.Pal.Primary : Color.White;
            b.ForeColor = primary ? Color.White : Fusion.Pal.Text;
            b.Font = primary ? FBodyBold : FBody;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Line;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.Margin = new Padding(0, 0, 6, 0);
            return b;
        }

        private void AddOp(FlowLayoutPanel host, string text, EventHandler onClick)
        {
            int w = 66;
            if (text == "备份整个键") w = 90;
            else if (text == "新建子键" || text == "删除子键" || text == "导入 .reg" || text == "导出 .reg") w = 80;
            else if (text == "复制路径") w = 76;
            Button b = MakeButton(text, w);
            b.Margin = new Padding(0, 0, 6, 6);
            b.Click += onClick;
            host.Controls.Add(b);
        }

        // ==================== 根键树（懒加载）====================

        private static readonly object PlaceholderTag = new object();

        private void BuildTree()
        {
            _suppressTree = true;
            _tree.BeginUpdate();
            try
            {
                _tree.Nodes.Clear();
                _loadedNodes.Clear();
                string[] roots = Rg.RootKeys();
                for (int i = 0; i < roots.Length; i++)
                {
                    TreeNode n = new TreeNode(Rg.RootShort(roots[i]) + "   " + roots[i]);
                    n.Tag = roots[i];
                    n.ToolTipText = roots[i] + "   " + Rg.RootTip(roots[i]);
                    AddPlaceholder(n);
                    _tree.Nodes.Add(n);
                }
            }
            catch { }
            finally
            {
                _tree.EndUpdate();
                _suppressTree = false;
            }
        }

        // 占位子节点：让节点显示展开箭头，真正展开时再读取
        private void AddPlaceholder(TreeNode node)
        {
            TreeNode ph = new TreeNode("读取中…");
            ph.Tag = PlaceholderTag;
            ph.ForeColor = Fusion.Pal.Sub;
            if (!_loadedNodes.Contains(node)) node.Nodes.Add(ph);
        }

        private void TreeBeforeExpand(object sender, TreeViewCancelEventArgs e)
        {
            if (e.Node == null) return;
            if (_loadedNodes.Contains(e.Node)) return;
            FillChildren(e.Node);
        }

        // 读取一级子键；无权限的读不到就跳过
        private void FillChildren(TreeNode node)
        {
            string path = node.Tag as string;
            if (string.IsNullOrEmpty(path)) return;
            string err;
            List<string> subs;
            try { subs = Rg.SubKeys(path, out err); }
            catch (Exception ex) { subs = new List<string>(); err = Rg.Explain(ex); }

            bool prev = _suppressTree;
            _suppressTree = true;
            try
            {
                node.Nodes.Clear();
                for (int i = 0; i < subs.Count; i++)
                {
                    TreeNode c = new TreeNode(subs[i]);
                    c.Tag = path + "\\" + subs[i];
                    c.ToolTipText = path + "\\" + subs[i];
                    AddPlaceholder(c);
                    node.Nodes.Add(c);
                }
                _loadedNodes.Add(node);
            }
            catch { }
            finally { _suppressTree = prev; }

            if (err != null && err.Length > 0) SetStatus("读取子键受限：" + err);
        }

        private void TreeAfterSelect(object sender, TreeViewEventArgs e)
        {
            if (_suppressTree || _busy) return;
            if (e.Node == null) return;
            string path = e.Node.Tag as string;
            if (string.IsNullOrEmpty(path)) return;
            if (string.Equals(path, _currentPath, StringComparison.OrdinalIgnoreCase)) return;
            Navigate(path);
        }

        // 展开并选中指定路径（尽量定位到对应节点）
        private void SyncTree(string full)
        {
            string rootFull = Rg.RootOf(full);
            TreeNode node = null;
            foreach (TreeNode n in _tree.Nodes)
            {
                string t = n.Tag as string;
                if (t != null && string.Equals(t, rootFull, StringComparison.OrdinalIgnoreCase)) { node = n; break; }
            }
            if (node == null) return;

            bool prev = _suppressTree;
            _suppressTree = true;
            try
            {
                if (!_loadedNodes.Contains(node)) FillChildren(node);
                node.Expand();
                string rest = full.Length > rootFull.Length ? full.Substring(rootFull.Length).TrimStart('\\') : "";
                TreeNode cur = node;
                if (rest.Length > 0)
                {
                    string[] parts = rest.Split('\\');
                    for (int i = 0; i < parts.Length; i++)
                    {
                        if (parts[i].Length == 0) continue;
                        if (!_loadedNodes.Contains(cur)) FillChildren(cur);
                        string want = (cur.Tag as string) + "\\" + parts[i];
                        TreeNode found = null;
                        foreach (TreeNode c in cur.Nodes)
                        {
                            string t = c.Tag as string;
                            if (t != null && string.Equals(t, want, StringComparison.OrdinalIgnoreCase)) { found = c; break; }
                        }
                        if (found == null) break;
                        cur = found;
                        if (!_loadedNodes.Contains(cur)) FillChildren(cur);
                        cur.Expand();
                    }
                }
                _tree.SelectedNode = cur;
                cur.EnsureVisible();
            }
            catch { }
            finally { _suppressTree = prev; }
        }

        // ==================== 导航 / 值表 ====================

        private void Navigate(string path)
        {
            if (_busy) return;
            string full = Rg.Normalize(path);
            if (full.Length == 0) { SetStatus("路径不能为空"); return; }

            RegistryKey probe = null;
            bool ok = false;
            try
            {
                probe = Rg.OpenKey(full, false);
                ok = probe != null;
            }
            catch { ok = false; }
            finally { Rg.SafeClose(probe); }

            if (!ok)
            {
                Fusion.Dlg.Show(this, "无法打开该键：\r\n" + full + "\r\n\r\n可能不存在，或当前权限不足。",
                    "打开失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                SetStatus("打开失败：" + Rg.ToShort(full));
                return;
            }

            _currentPath = full;
            _addr.Text = full;
            SyncTree(full);
            LoadValues();
            UpdateScopeText();
        }

        private void LoadValues()
        {
            if (_currentPath.Length == 0) return;
            List<string[]> rows;
            string err;
            try { rows = Rg.ReadValues(_currentPath, out err); }
            catch (Exception ex) { rows = new List<string[]>(); err = Rg.Explain(ex); }
            _rows = rows;

            _grid.SuspendLayout();
            try
            {
                _grid.Rows.Clear();
                for (int i = 0; i < rows.Count; i++)
                {
                    string[] r = rows[i];
                    int idx = _grid.Rows.Add();
                    string nm = r[0];
                    _grid.Rows[idx].Cells[0].Value = nm.Length == 0 ? "(默认)" : nm;
                    _grid.Rows[idx].Cells[1].Value = r[1];
                    _grid.Rows[idx].Cells[2].Value = r[2];
                }
            }
            catch { }
            finally { _grid.ResumeLayout(); }

            _countLabel.Text = "共 " + _rows.Count + " 个值";
            UpdateStatus();
            if (err != null && err.Length > 0) SetStatus("读取值受限：" + err);
        }

        private void SetStatus(string op)
        {
            _lastOp = op == null ? "" : op;
            UpdateStatus();
        }

        private void UpdateStatus()
        {
            string key = _currentPath.Length == 0 ? "（未打开）" : Rg.ToShort(_currentPath);
            _status.Text = "当前键：" + key + "    ·    值 " + _rows.Count + " 个    ·    " + _lastOp;
        }

        private void UpdateScopeText()
        {
            string root = Rg.RootOf(_currentPath);
            string admin = Rg.IsAdmin() ? "管理员" : "普通权限";
            _scopeLabel.Text = "范围：" + Rg.RootShort(root) + "（" + admin + "）· 子键名 / 值名 / 值数据 · 最多 " + MaxSearchResults + " 条";
        }

        private void GoAddress()
        {
            Navigate(_addr.Text);
        }

        private void GoUp()
        {
            string parent = Rg.ParentOf(_currentPath);
            if (string.Equals(parent, _currentPath, StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("已经在根键上，没有上一级");
                return;
            }
            Navigate(parent);
        }

        private void RefreshCurrent()
        {
            if (_currentPath.Length == 0) { SetStatus("请先选择一个键"); return; }
            LoadValues();
            SetStatus("已刷新");
        }

        // 选中值表中指定名称的行（空名称即「(默认)」）
        private void SelectValueRow(string valueName)
        {
            string want = string.IsNullOrEmpty(valueName) ? "(默认)" : valueName;
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                object v = _grid.Rows[i].Cells[0].Value;
                if (v != null && string.Equals(v.ToString(), want, StringComparison.Ordinal))
                {
                    _grid.ClearSelection();
                    _grid.Rows[i].Selected = true;
                    try { _grid.CurrentCell = _grid.Rows[i].Cells[0]; } catch { }
                    return;
                }
            }
        }

        // ==================== 通用：确认 / 后台执行 ====================

        private string _runError = "";

        private bool Guard()
        {
            if (_busy) { SetStatus("正在处理，请稍候…"); return false; }
            if (_currentPath.Length == 0) { SetStatus("请先选择一个键"); return false; }
            return true;
        }

        private bool Confirm(string text)
        {
            return Fusion.Dlg.Show(this, text, "确认操作", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void Warn(string caption, string text)
        {
            Fusion.Dlg.Show(this, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void Info(string caption, string text)
        {
            Fusion.Dlg.Show(this, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // 后台线程执行；软等待 softMs 后若仍未完成，继续等待但保持界面响应（期间操作被 _busy 拦住）
        private bool RunTimed(string tip, int softMs, ThreadStart work)
        {
            _runError = "";
            _busy = true;
            SetStatus(tip);
            try { Cursor = Cursors.WaitCursor; }
            catch { }

            bool[] done = new bool[1];
            Exception[] err = new Exception[1];
            Thread t = new Thread(delegate()
            {
                try { work(); }
                catch (Exception ex) { err[0] = ex; }
                finally { done[0] = true; }
            });
            t.IsBackground = true;
            t.Start();

            DateTime soft = DateTime.Now.AddMilliseconds(softMs);
            while (!done[0] && !IsDisposed && DateTime.Now < soft)
            {
                Application.DoEvents();
                Thread.Sleep(15);
            }
            if (!done[0]) SetStatus(tip + "（数据较多，请稍候…）");
            while (!done[0] && !IsDisposed)
            {
                Application.DoEvents();
                Thread.Sleep(20);
            }

            _busy = false;
            try { Cursor = Cursors.Default; }
            catch { }
            if (err[0] != null) { _runError = Rg.Explain(err[0]); return false; }
            return true;
        }

        // 写入前的自动备份（失败不阻止操作，只在状态栏提示）
        private string BackupBeforeWrite(string keyPath)
        {
            string file = null;
            string reason = "";
            RunTimed("正在备份注册表键…", SoftWaitMs, delegate
            {
                string why;
                file = Rg.Backup(keyPath, out why);
                reason = why == null ? "" : why;
            });
            if (file == null)
                SetStatus("备份失败（不阻止本次写入）：" + (reason.Length > 0 ? reason : _runError));
            else
                SetStatus("已备份：" + file);
            return file;
        }

        // ==================== 值操作 ====================

        private string SelectedValueName()
        {
            if (_grid.SelectedRows.Count == 0) return null;
            object v = _grid.SelectedRows[0].Cells[0].Value;
            string s = v == null ? "" : v.ToString();
            return s == "(默认)" ? "" : s;
        }

        private void NewValue()
        {
            if (!Guard()) return;
            using (ValueEditForm f = new ValueEditForm(false, "", "REG_SZ", ""))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                string dispName = f.ValueName.Length == 0 ? "(默认)" : f.ValueName;
                string ask = "将新建值 [" + dispName + "]（" + f.ValueType + "）：\r\n" + _currentPath +
                             "\r\n\r\n写入前会自动备份该键，确定继续吗？";
                if (!Confirm(ask)) return;

                BackupBeforeWrite(_currentPath);
                string err;
                bool ok = Rg.SetValue(_currentPath, f.ValueName, f.ValueType, f.ValueData, out err);
                LoadValues();
                if (ok)
                {
                    SetStatus("已新建值：" + dispName);
                    SelectValueRow(f.ValueName);
                }
                else
                {
                    SetStatus("新建值失败：" + err);
                    Warn("新建值失败", err);
                }
            }
        }

        private void ModifyValue()
        {
            if (!Guard()) return;
            string name = SelectedValueName();
            if (name == null) { SetStatus("请先在值表中选择一行"); return; }

            string type, raw, err;
            if (!Rg.ReadRawText(_currentPath, name, out type, out raw, out err))
            {
                SetStatus("读取值失败：" + err);
                Warn("读取值失败", err);
                return;
            }

            using (ValueEditForm f = new ValueEditForm(true, name, type, raw))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                string dispName = name.Length == 0 ? "(默认)" : name;
                string ask = "将修改值 [" + dispName + "]（" + f.ValueType + "）：\r\n" + _currentPath +
                             "\r\n\r\n修改前会自动备份该键，确定继续吗？";
                if (!Confirm(ask)) return;

                BackupBeforeWrite(_currentPath);
                bool ok = Rg.SetValue(_currentPath, name, f.ValueType, f.ValueData, out err);
                LoadValues();
                if (ok)
                {
                    SetStatus("已修改值：" + dispName);
                    SelectValueRow(name);
                }
                else
                {
                    SetStatus("修改值失败：" + err);
                    Warn("修改值失败", err);
                }
            }
        }

        private void DeleteValue()
        {
            if (!Guard()) return;
            string name = SelectedValueName();
            if (name == null) { SetStatus("请先在值表中选择一行"); return; }
            string dispName = name.Length == 0 ? "(默认)" : name;

            string ask = "将删除值 [" + dispName + "]：\r\n" + _currentPath +
                         "\r\n\r\n删除前会自动备份该键，删除后不可撤销，确定继续吗？";
            if (!Confirm(ask)) return;

            BackupBeforeWrite(_currentPath);
            string err;
            bool ok = Rg.DeleteValue(_currentPath, name, out err);
            LoadValues();
            if (ok) SetStatus("已删除值：" + dispName);
            else
            {
                SetStatus("删除值失败：" + err);
                Warn("删除值失败", err);
            }
        }

        private void NewSubKey()
        {
            if (!Guard()) return;
            string nm = Fusion.Dlg.Input(this, "新建子键",
                "在 " + Rg.ToShort(_currentPath) + " 下新建子键，请输入名称：", "", false);
            if (nm == null) return;
            nm = nm.Trim();
            if (nm.Length == 0) { SetStatus("子键名称不能为空"); return; }
            if (nm.IndexOf('\\') >= 0) { SetStatus("子键名称不能包含反斜杠"); return; }

            string ask = "将新建子键 [" + nm + "]：\r\n" + _currentPath +
                         "\r\n\r\n新建前会自动备份该键，确定继续吗？";
            if (!Confirm(ask)) return;

            BackupBeforeWrite(_currentPath);
            string err;
            bool ok = Rg.CreateSubKey(_currentPath, nm, out err);
            ReloadTreeNode(_currentPath);
            if (ok)
            {
                string target = _currentPath + "\\" + nm;
                SetStatus("已新建子键：" + Rg.ToShort(target));
                Navigate(target);
            }
            else
            {
                SetStatus("新建子键失败：" + err);
                Warn("新建子键失败", err);
            }
        }

        private void DeleteSubKey()
        {
            if (!Guard()) return;
            string key = _currentPath;
            if (string.Equals(key, Rg.RootOf(key), StringComparison.OrdinalIgnoreCase))
            {
                SetStatus("根键不允许删除");
                return;
            }

            string ask = "将删除整个子键（含其下所有子键与值）：\r\n" + key +
                         "\r\n\r\n删除前会自动备份该键，删除后不可撤销，确定继续吗？";
            if (!Confirm(ask)) return;

            BackupBeforeWrite(key);
            string err;
            bool ok = Rg.DeleteSubKey(key, out err);
            string parent = Rg.ParentOf(key);
            ReloadTreeNode(parent);
            if (ok)
            {
                Navigate(parent);
                SetStatus("已删除子键：" + Rg.ToShort(key));
                Fusion.OpsAudit.Write("注册表", "删除注册表键", Rg.ToShort(key), true, "已自动备份");
            }
            else
            {
                SetStatus("删除子键失败：" + err);
                Warn("删除子键失败", err);
                Fusion.OpsAudit.Write("注册表", "删除注册表键", Rg.ToShort(key), false, err);
            }
        }

        private void CopyPath()
        {
            if (_currentPath.Length == 0) { SetStatus("请先选择一个键"); return; }
            if (Rg.CopyText(_currentPath)) SetStatus("已复制路径：" + _currentPath);
            else SetStatus("复制失败：剪贴板被占用");
        }

        private void BackupKey()
        {
            if (!Guard()) return;
            string file = BackupBeforeWrite(_currentPath);
            if (file != null) Info("备份完成", "已导出该键到：\r\n" + file);
        }

        // 清理历史备份：列出 data\regbackup 下的 .reg，可勾选删除或清空
        private void CleanBackups()
        {
            string dir = Path.Combine(Fusion.OpsEnv.DataDir, "regbackup");
            List<string> files = new List<string>();
            try
            {
                if (Directory.Exists(dir))
                {
                    files.AddRange(Directory.GetFiles(dir, "*.reg"));
                }
            }
            catch (Exception ex)
            {
                Warn("读取备份目录失败", ex.Message);
                return;
            }

            if (files.Count == 0)
            {
                Info("没有历史备份", "data\\regbackup 下还没有备份文件。\r\n\r\n修改注册表前程序会自动把整个键导出到这里。");
                return;
            }

            files.Sort(delegate(string a, string b) { return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a)); });

            long total = 0;
            List<string[]> rows = new List<string[]>();
            foreach (string f in files)
            {
                long len = 0;
                try { len = new FileInfo(f).Length; } catch { }
                total += len;
                rows.Add(new string[] {
                    Path.GetFileName(f), Fusion.OpsEnv.SizeText(len),
                    File.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm") });
            }

            List<int> pick;
            using (Fusion.OpsPickForm f = new Fusion.OpsPickForm("清理注册表备份",
                "共 " + files.Count + " 个备份，合计 " + Fusion.OpsEnv.SizeText(total) + "；取消勾选要保留的备份后点「删除选中」",
                "删除选中",
                new string[] { "备份文件", "大小", "备份时间" },
                new int[] { 420, 90, 140 }, rows))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                pick = f.CheckedIndexes;
            }

            int okn = 0;
            List<string> fails = new List<string>();
            foreach (int i in pick)
            {
                try
                {
                    File.Delete(files[i]);
                    okn++;
                    Fusion.OpsAudit.Write("注册表", "删除注册表备份", Path.GetFileName(files[i]), true, "");
                }
                catch (Exception ex) { fails.Add(Path.GetFileName(files[i]) + "（" + ex.Message + "）"); }
            }
            string msg = "已删除 " + okn + " 个备份文件。";
            if (fails.Count > 0) msg += "\r\n\r\n未能删除：\r\n· " + string.Join("\r\n· ", fails.ToArray());
            Info("清理完成", msg);
            SetStatus("已清理注册表备份：" + okn + " 个");
        }

        // ==================== 导入 / 导出 ====================

        private void ImportReg()
        {
            if (!Guard()) return;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择要导入的注册表文件";
                ofd.Filter = "注册表文件 (*.reg)|*.reg|所有文件 (*.*)|*.*";
                ofd.CheckFileExists = true;
                ofd.Multiselect = false;
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                string ask = "将导入注册表文件：\r\n" + ofd.FileName +
                             "\r\n\r\n导入会直接修改注册表（当前键不受限制），确定继续吗？";
                if (!Confirm(ask)) return;

                string file = ofd.FileName;
                string outp = "";
                bool ok = RunTimed("正在导入注册表文件…", SoftWaitMs, delegate
                {
                    string err;
                    bool r = Rg.ImportFile(file, true, out err, out outp);
                    if (!r) throw new Exception(err);
                });
                LoadValues();
                if (ok) SetStatus("导入完成：" + Path.GetFileName(file));
                else
                {
                    SetStatus("导入失败：" + _runError);
                    Warn("导入失败", _runError + "\r\n\r\n" + Rg.Clip(outp, 600));
                }
            }
        }

        private void ExportReg()
        {
            if (!Guard()) return;
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = "导出注册表键";
                sfd.Filter = "注册表文件 (*.reg)|*.reg|所有文件 (*.*)|*.*";
                sfd.FileName = Rg.SafeFileName(Rg.ToShort(_currentPath)) + ".reg";
                sfd.OverwritePrompt = true;
                try
                {
                    string desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    if (!string.IsNullOrEmpty(desk)) sfd.InitialDirectory = desk;
                }
                catch { }
                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                string file = sfd.FileName;
                bool ok = RunTimed("正在导出注册表键…", SoftWaitMs, delegate
                {
                    string err;
                    if (!Rg.ExportTo(_currentPath, file, out err)) throw new Exception(err);
                });
                if (ok)
                {
                    SetStatus("已导出：" + file);
                    Info("导出完成", "已导出到：\r\n" + file);
                }
                else
                {
                    SetStatus("导出失败：" + _runError);
                    Warn("导出失败", _runError);
                }
            }
        }

        // ==================== 树的局部刷新 / 查找 ====================

        private TreeNode FindTreeNode(string full)
        {
            string rootFull = Rg.RootOf(full);
            TreeNode cur = null;
            foreach (TreeNode n in _tree.Nodes)
            {
                string t = n.Tag as string;
                if (t != null && string.Equals(t, rootFull, StringComparison.OrdinalIgnoreCase)) { cur = n; break; }
            }
            if (cur == null) return null;
            string rest = full.Length > rootFull.Length ? full.Substring(rootFull.Length).TrimStart('\\') : "";
            if (rest.Length == 0) return cur;

            bool prev = _suppressTree;
            _suppressTree = true;
            try
            {
                string[] parts = rest.Split('\\');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i].Length == 0) continue;
                    if (!_loadedNodes.Contains(cur)) FillChildren(cur);
                    string want = (cur.Tag as string) + "\\" + parts[i];
                    TreeNode found = null;
                    foreach (TreeNode c in cur.Nodes)
                    {
                        string t = c.Tag as string;
                        if (t != null && string.Equals(t, want, StringComparison.OrdinalIgnoreCase)) { found = c; break; }
                    }
                    if (found == null) return null;
                    cur = found;
                }
                return cur;
            }
            catch { return null; }
            finally { _suppressTree = prev; }
        }

        // 重新读取某个节点的子键（新建 / 删除子键后调用）
        private void ReloadTreeNode(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                TreeNode node = FindTreeNode(path);
                if (node == null) return;
                _loadedNodes.Remove(node);
                bool prev = _suppressTree;
                _suppressTree = true;
                try { FillChildren(node); }
                finally { _suppressTree = prev; }
                if (node.Nodes.Count > 0) node.Expand();
            }
            catch { }
        }

        // ==================== 搜索（异步 + 可取消）====================

        private void StartSearch()
        {
            if (_searching) { SetStatus("搜索进行中，可先点“停止”"); return; }
            string kw = _searchBox.Text == null ? "" : _searchBox.Text.Trim();
            if (kw.Length == 0) { SetStatus("请输入搜索关键字"); _searchBox.Focus(); return; }

            string root = _currentPath.Length > 0 ? Rg.RootOf(_currentPath) : "HKEY_CURRENT_USER";
            lock (_hits) { _hits.Clear(); }
            _results.Items.Clear();
            _searchFlag = new Rg.CancelFlag();
            _searchDone = false;
            _searchTruncated = false;
            _searchVisited = 0;
            _searching = true;
            _btnSearch.Enabled = false;
            _btnStop.Enabled = true;
            _scopeLabel.Text = "范围：" + Rg.RootShort(root) + " · 正在搜索…";
            SetStatus("正在搜索「" + kw + "」（范围 " + Rg.RootShort(root) + "）…");

            Rg.CancelFlag flag = _searchFlag;
            Thread t = new Thread(delegate()
            {
                List<RegItem> got = new List<RegItem>();
                bool trunc = false;
                int visited = 0;
                try
                {
                    got = Rg.Search(root, kw, MaxSearchResults, MaxSearchNodes, MaxSearchDepth, flag, out trunc, out visited);
                }
                catch { }
                lock (_hits)
                {
                    _hits.Clear();
                    _hits.AddRange(got);
                }
                _searchTruncated = trunc;
                _searchVisited = visited;
                _searchDone = true;
            });
            t.IsBackground = true;
            t.Start();
            _searchTimer.Start();
        }

        private void PollSearch()
        {
            if (_searchTimer == null || IsDisposed) return;
            if (!_searchDone) return;
            _searchTimer.Stop();
            _searching = false;
            _btnSearch.Enabled = true;
            _btnStop.Enabled = false;

            string root = _currentPath.Length > 0 ? Rg.RootOf(_currentPath) : "HKEY_CURRENT_USER";
            int count = 0;
            _results.BeginUpdate();
            try
            {
                _results.Items.Clear();
                List<RegItem> snapshot;
                lock (_hits) { snapshot = new List<RegItem>(_hits); }
                for (int i = 0; i < snapshot.Count; i++)
                {
                    RegItem it = snapshot[i];
                    ListViewItem li = new ListViewItem(it.Path);
                    li.SubItems.Add(it.Preview);
                    li.Tag = it;
                    _results.Items.Add(li);
                }
                count = snapshot.Count;
            }
            catch { }
            finally { _results.EndUpdate(); }

            bool cancelled = _searchFlag != null && _searchFlag.IsSet;
            string tail = cancelled ? "（已取消）" : (_searchTruncated ? "（已达上限）" : "");
            _scopeLabel.Text = "范围：" + Rg.RootShort(root) + " · 命中 " + count + " 条" + tail +
                               " · 扫描键 " + _searchVisited + " 个";
            SetStatus("搜索结束：命中 " + count + " 条" + tail + "，扫描键 " + _searchVisited + " 个");
        }

        private void JumpToHit()
        {
            if (_results.SelectedItems.Count == 0) return;
            RegItem it = _results.SelectedItems[0].Tag as RegItem;
            if (it == null) return;

            Navigate(it.KeyPath);
            if (it.Kind == "值")
            {
                SelectValueRow(it.Value);
                SetStatus("已定位到值：" + (it.Value.Length == 0 ? "(默认)" : it.Value) + "    ·    " + Rg.ToShort(it.KeyPath));
            }
            else
            {
                SetStatus("已定位到键：" + Rg.ToShort(it.KeyPath));
            }
        }

        // ==================== 快捷键 ====================

        private void MainKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.F)
            {
                _searchBox.Focus();
                _searchBox.SelectAll();
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.F5)
            {
                RefreshCurrent();
                e.SuppressKeyPress = true;
            }
        }

        private void GridKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete)
            {
                e.SuppressKeyPress = true;
                DeleteValue();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ModifyValue();
            }
        }

        // ==================== 收藏（data\regfav.txt）====================

        private string FavFile()
        {
            string dir = "";
            try { dir = Path.GetDirectoryName(Application.ExecutablePath); }
            catch { dir = null; }
            if (string.IsNullOrEmpty(dir)) dir = Environment.CurrentDirectory;
            return Path.Combine(Path.Combine(dir, "data"), "regfav.txt");
        }

        private List<string> LoadFavs()
        {
            List<string> list = new List<string>();
            try
            {
                string file = FavFile();
                if (!File.Exists(file)) return list;
                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string s = lines[i].Trim();
                    if (s.Length == 0) continue;
                    if (!list.Contains(s)) list.Add(s);
                    if (list.Count >= 40) break;
                }
            }
            catch { }
            return list;
        }

        private void SaveFavs(List<string> list)
        {
            try
            {
                string file = FavFile();
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllLines(file, list.ToArray(), Encoding.UTF8);
            }
            catch (Exception ex) { SetStatus("收藏保存失败：" + ex.Message); }
        }

        private void ToggleFavorite(bool remove)
        {
            List<string> favs = LoadFavs();
            if (remove)
            {
                for (int i = favs.Count - 1; i >= 0; i--)
                    if (string.Equals(favs[i], _currentPath, StringComparison.OrdinalIgnoreCase)) favs.RemoveAt(i);
                SaveFavs(favs);
                SetStatus("已取消收藏：" + Rg.ToShort(_currentPath));
            }
            else
            {
                bool exists = false;
                for (int i = 0; i < favs.Count; i++)
                    if (string.Equals(favs[i], _currentPath, StringComparison.OrdinalIgnoreCase)) exists = true;
                if (!exists) favs.Insert(0, _currentPath);
                if (favs.Count > 40) favs.RemoveRange(40, favs.Count - 40);
                SaveFavs(favs);
                SetStatus("已收藏：" + Rg.ToShort(_currentPath));
            }
        }

        private void ShowFavoritesMenu(Control anchor)
        {
            List<string> favs = LoadFavs();
            bool has = false;
            for (int i = 0; i < favs.Count; i++)
                if (string.Equals(favs[i], _currentPath, StringComparison.OrdinalIgnoreCase)) has = true;

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Font = FBody;
            menu.BackColor = Color.White;
            menu.ForeColor = Fusion.Pal.Text;
            menu.ShowImageMargin = false;

            ToolStripMenuItem toggle = new ToolStripMenuItem(has ? "★ 取消收藏当前键" : "☆ 收藏当前键");
            bool remove = has;
            toggle.Click += delegate { ToggleFavorite(remove); };
            menu.Items.Add(toggle);
            menu.Items.Add(new ToolStripSeparator());

            if (favs.Count == 0)
            {
                ToolStripMenuItem empty = new ToolStripMenuItem("（暂无收藏，可先收藏常用键）");
                empty.Enabled = false;
                menu.Items.Add(empty);
            }
            else
            {
                for (int i = 0; i < favs.Count; i++)
                {
                    string fav = favs[i];
                    ToolStripMenuItem it = new ToolStripMenuItem(Rg.ToShort(fav));
                    it.ToolTipText = fav;
                    it.Click += delegate { Navigate(fav); };
                    menu.Items.Add(it);
                }
                menu.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem clear = new ToolStripMenuItem("清空收藏");
                clear.Click += delegate
                {
                    SaveFavs(new List<string>());
                    SetStatus("已清空收藏");
                };
                menu.Items.Add(clear);
            }
            try { menu.Show(anchor, new Point(0, anchor.Height + 2)); }
            catch { }
        }

        // 关闭时终止后台搜索，避免定时器继续触碰已释放的控件
        protected override void Dispose(bool disposing)
        {
            try
            {
                if (_searchFlag != null) _searchFlag.Set();
                if (_searchTimer != null)
                {
                    _searchTimer.Stop();
                    _searchTimer.Dispose();
                    _searchTimer = null;
                }
            }
            catch { }
            base.Dispose(disposing);
        }
    }

    // ── 圆角输入框外壳：白底 + 1px Pal.Line，圆角 8，内嵌无边框 TextBox ──
    internal class RoundField : Panel
    {
        public TextBox Inner;
        private bool focus;

        public RoundField()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Fusion.Pal.Card;
            Height = 30;
            Inner = new TextBox();
            Inner.BorderStyle = BorderStyle.None;
            Inner.BackColor = Color.White;
            Inner.ForeColor = Fusion.Pal.Text;
            Inner.Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            Inner.Enter += delegate { focus = true; Invalidate(); };
            Inner.Leave += delegate { focus = false; Invalidate(); };
            Click += delegate { Inner.Focus(); };
            Controls.Add(Inner);
            LayoutInner();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutInner();
        }

        private void LayoutInner()
        {
            if (Inner == null) return;
            int pad = 12;
            int w = Width - pad * 2;
            if (w < 10) w = 10;
            Inner.SetBounds(pad, Math.Max(2, (Height - Inner.PreferredHeight) / 2), w, Inner.PreferredHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (r.Width <= 2 || r.Height <= 2) return;
            using (GraphicsPath path = Fusion.Gfx.Round(r, 8))
            {
                using (SolidBrush b = new SolidBrush(Color.White)) e.Graphics.FillPath(b, path);
                using (Pen pen = new Pen(focus ? Fusion.Pal.Primary : Fusion.Pal.Line, 1f))
                    e.Graphics.DrawPath(pen, path);
            }
        }
    }

    // ── 页头右侧状态胶囊：Pal.Sel 底 + Pal.PrimaryDeep 字 + 自绘圆角 ──
    internal class PillLabel : Control
    {
        private string caption;

        public PillLabel(string text)
        {
            caption = text == null ? "" : text;
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Font = Fusion.Pal.FontUI(8.5F, FontStyle.Regular);
            ForeColor = Fusion.Pal.PrimaryDeep;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (r.Width <= 2 || r.Height <= 2) return;
            using (GraphicsPath path = Fusion.Gfx.Round(r, r.Height / 2))
            {
                using (SolidBrush b = new SolidBrush(Fusion.Pal.Sel)) e.Graphics.FillPath(b, path);
                using (Pen pen = new Pen(Fusion.Pal.PrimaryLight, 1f)) e.Graphics.DrawPath(pen, path);
            }
            TextRenderer.DrawText(e.Graphics, caption, Font, r, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
