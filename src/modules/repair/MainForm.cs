using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace WinSysRepair
{
    public class MainForm : Form
    {
        private List<RepairTask> _tasks;
        private List<RepairTask> _selected;

        private TreeView _tree;
        private RichTextBox _log;
        private FlatProgress _progress;
        private Label _status;
        private Label _detail;
        private Button _btnStart;
        private Button _btnStop;
        private Button _btnReport;
        private Button _btnOpenLog;
        private Button _btnHelp;
        private Button _btnAll;
        private Button _btnNone;
        private Button _btnRecommend;
        private Button _btnExclude;
        private List<Button> _presetButtons = new List<Button>();

        private Thread _worker;
        private volatile bool _running;
        private bool _suppressCheck;
        private RepairContext _ctx;

        private int _okCount;
        private int _failCount;
        private int _skipCount;
        private int _doneCount;
        private int _totalCount;

        // v10.6：改为实时读取调色板。原来用 static readonly，首次加载后即使切换深浅色也不会更新，
        //        导致深色模式下本页仍是浅色底 + 近白文字（白底白字看不见）。
        private static Color ClrBg { get { return Fusion.Pal.Bg; } }
        private static Color ClrHeader { get { return Fusion.Pal.Card; } }
        private static Color ClrPrimary { get { return Fusion.Pal.Primary; } }
        private static Color ClrDanger { get { return Fusion.Pal.Danger; } }
        private static Color ClrOk { get { return Fusion.Pal.Ok; } }
        private static Color ClrWarn { get { return Fusion.Pal.Warn; } }

        // 浅色 / 深色两套取色，避免深色下出现白底白字或过暗看不清
        private static Color Tone(Color light, Color dark) { return Fusion.Pal.IsDark ? dark : light; }

        // ---- 预设模式：按 Tasks.cs 中 RepairTask.Name 的标题关键字匹配 ----
        //      关键字越多越宽松；某个关键字当前没有对应修复项时，该预设只是少勾几项，不会报错。
        private static readonly string[] PresetDaily = new string[] {
            "系统文件完整性扫描",   // SFC
            "组件存储健康检查",     // DISM CheckHealth
            "系统盘在线错误扫描",   // chkdsk /scan（只读）
            "剩余空间",             // 若后续加入磁盘空间检查项会自动纳入
            "采集系统诊断快照"      // 只读诊断
        };

        private static readonly string[] PresetNetwork = new string[] {
            "刷新 DNS",
            "Winsock",
            "TCP/IP",
            "WinHTTP",
            "释放并重新获取 IP"
        };

        private static readonly string[] PresetUpdate = new string[] {
            "DISM RestoreHealth",
            "Windows 更新组件",
            "清理临时文件"
        };

        private static readonly string[] PresetCrash = new string[] {
            "系统文件完整性扫描",
            "DISM RestoreHealth",
            "内存转储",             // 若后续加入内存转储设置项会自动纳入
            "系统盘在线错误扫描"
        };

        public MainForm()
        {
            InitUi();
            LoadTasks();
        }

        // ==================== 界面 ====================

        private void InitUi()
        {
            Text = AppInfo.Title;
            Width = 1200;
            Height = 800;
            MinimumSize = new Size(1180, 720);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = ClrBg;
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // ---- 顶部标题栏 ----
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 84;
            header.BackColor = ClrBg;
            Controls.Add(header);

            Label title = new Label();
            title.Text = AppInfo.Title;
            title.ForeColor = Fusion.Pal.Text;
            title.Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
            title.AutoSize = true;
            title.Location = new Point(22, 12);
            header.Controls.Add(title);

            Label sub = new Label();
            sub.Text = AppInfo.SubTitle;
            sub.ForeColor = Fusion.Pal.Sub;
            sub.Font = new Font("Microsoft YaHei UI", 9F);
            sub.AutoSize = true;
            sub.Location = new Point(24, 44);
            header.Controls.Add(sub);

            Label env = new Label();
            env.Text = EnvironmentText();
            env.ForeColor = Fusion.Pal.Ok;
            env.Font = new Font("Microsoft YaHei UI", 8.5F);
            env.AutoSize = false;
            env.TextAlign = ContentAlignment.TopRight;
            env.Location = new Point(Width - 560, 2);
            env.Size = new Size(530, 62);
            env.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(env);

            // 安全中心排除项入口放在底部按钮行（页头右侧已被系统信息占用，避免文字重叠）

            // ---- 底部操作栏：左侧进度与状态，右侧两排右对齐按钮（自适应宽度，不裁切）----
            Panel bottomArea = new Panel();
            bottomArea.Dock = DockStyle.Bottom;
            bottomArea.Height = 108;
            bottomArea.BackColor = ClrBg;
            bottomArea.Padding = new Padding(18, 0, 18, 12);
            Controls.Add(bottomArea);

            Panel bottomCard = NewCard();
            bottomCard.Dock = DockStyle.Fill;
            bottomCard.Padding = new Padding(14, 10, 14, 10);
            bottomArea.Controls.Add(bottomCard);

            Panel info = new Panel();
            info.Dock = DockStyle.Fill;
            info.BackColor = Fusion.Pal.Card;
            info.Padding = new Padding(0, 8, 20, 0);

            _progress = new FlatProgress();
            _progress.Dock = DockStyle.Top;
            _progress.Height = 14;

            _status = new Label();
            _status.Text = "就绪：请勾选要执行的修复项后点击“开始修复”。";
            _status.Dock = DockStyle.Fill;
            _status.AutoEllipsis = true;
            _status.TextAlign = ContentAlignment.TopLeft;
            _status.Padding = new Padding(0, 8, 8, 0);
            _status.ForeColor = Fusion.Pal.Sub;
            // 先加 Fill、后加 Top：进度条在上，状态文字在下
            info.Controls.Add(_status);
            info.Controls.Add(_progress);

            Panel btnCol = new Panel();
            btnCol.Dock = DockStyle.Right;
            btnCol.Width = 452;
            btnCol.BackColor = Fusion.Pal.Card;

            // 第一排：主操作（右对齐，最右为「开始修复」）
            FlowLayoutPanel rowMain = NewButtonRow();
            rowMain.SetBounds(0, 0, 452, 34);
            btnCol.Controls.Add(rowMain);

            _btnStart = MakeButton("开始修复", ClrPrimary, Color.White, 0, 0, 120, 34);
            _btnStart.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            _btnStart.Margin = new Padding(8, 0, 0, 0);
            _btnStart.Click += delegate { StartRepair(); };
            rowMain.Controls.Add(_btnStart);

            _btnStop = MakeButton("停止", ClrDanger, Color.White, 0, 0, 88, 34);
            _btnStop.Margin = new Padding(8, 0, 0, 0);
            _btnStop.Enabled = false;
            _btnStop.Click += delegate { StopRepair(); };
            rowMain.Controls.Add(_btnStop);

            _btnReport = MakeButton("生成报告", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 108, 34);
            _btnReport.Margin = new Padding(8, 0, 0, 0);
            _btnReport.Click += delegate { GenerateReport(); };
            rowMain.Controls.Add(_btnReport);

            // 第二排：辅助入口（右对齐，最右为「日志目录」）
            FlowLayoutPanel rowSub = NewButtonRow();
            rowSub.SetBounds(0, 42, 452, 34);
            btnCol.Controls.Add(rowSub);

            _btnOpenLog = MakeButton("日志目录", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 96, 34);
            _btnOpenLog.Margin = new Padding(8, 0, 0, 0);
            _btnOpenLog.Click += delegate { OpenFolder(Paths.LogDir); };
            rowSub.Controls.Add(_btnOpenLog);

            _btnHelp = MakeButton("使用说明 / 修复指南", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 152, 34);
            _btnHelp.Margin = new Padding(8, 0, 0, 0);
            _btnHelp.Click += delegate { ShowHelp(); };
            rowSub.Controls.Add(_btnHelp);

            _btnExclude = MakeButton("加入安全中心排除项", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 150, 34);
            _btnExclude.Margin = new Padding(8, 0, 0, 0);
            _btnExclude.Click += delegate { ApplyDefenderExclusion(); };
            rowSub.Controls.Add(_btnExclude);

            Button btnHistory = MakeButton("修复记录", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 96, 34);
            btnHistory.Margin = new Padding(8, 0, 0, 0);
            btnHistory.Click += delegate
            {
                using (Fusion.AuditForm f = new Fusion.AuditForm("系统修复"))
                {
                    f.ShowDialog(this);
                }
            };
            rowSub.Controls.Add(btnHistory);

            bottomCard.Controls.Add(info);
            bottomCard.Controls.Add(btnCol);
            info.BringToFront();

            // ---- 主体：左「修复项目」卡片 + 右「执行日志」卡片，卡片间距 12、页面左右留白 18 ----
            Panel content = new Panel();
            content.Dock = DockStyle.Fill;
            content.BackColor = ClrBg;
            content.Padding = new Padding(18, 0, 18, 12);
            Controls.Add(content);
            content.BringToFront();   // Fill 容器放到最前，避免遮住页头与底部栏

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.BackColor = ClrBg;
            split.SplitterWidth = 12;
            split.FixedPanel = FixedPanel.Panel1;
            split.Panel1.BackColor = ClrBg;
            split.Panel2.BackColor = ClrBg;
            content.Controls.Add(split);

            // 左：任务树卡片
            Panel leftCard = NewCard();
            leftCard.Dock = DockStyle.Fill;
            leftCard.Padding = new Padding(12, 10, 12, 10);
            split.Panel1.Controls.Add(leftCard);

            Label lt = new Label();
            lt.Text = "修复项目（勾选后执行）";
            lt.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            lt.ForeColor = Fusion.Pal.Text;
            lt.BackColor = Fusion.Pal.Card;
            lt.Dock = DockStyle.Top;
            lt.Height = 26;

            FlowLayoutPanel tools = new FlowLayoutPanel();
            tools.Dock = DockStyle.Top;
            tools.AutoSize = true;
            tools.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tools.FlowDirection = FlowDirection.LeftToRight;
            tools.WrapContents = true;
            tools.BackColor = Fusion.Pal.Card;
            tools.Padding = new Padding(0, 2, 0, 2);
            leftCard.Controls.Add(tools);
            leftCard.Controls.Add(lt);   // 后加入者先停靠：标题保持在按钮排上方

            _btnRecommend = MakeButton("推荐项", ClrPrimary, Color.White, 0, 0, 82, 30);
            _btnRecommend.Font = new Font("Microsoft YaHei UI", 8.5F);
            _btnRecommend.Margin = new Padding(0, 0, 6, 6);
            _btnRecommend.Click += delegate { CheckRecommended(); };
            tools.Controls.Add(_btnRecommend);

            _btnAll = MakeButton("全选", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 62, 30);
            _btnAll.Font = new Font("Microsoft YaHei UI", 8.5F);
            _btnAll.Margin = new Padding(0, 0, 6, 6);
            _btnAll.Click += delegate { CheckAll(true); };
            tools.Controls.Add(_btnAll);

            _btnNone = MakeButton("清空", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 62, 30);
            _btnNone.Font = new Font("Microsoft YaHei UI", 8.5F);
            _btnNone.Margin = new Padding(0, 0, 6, 6);
            _btnNone.Click += delegate { CheckAll(false); };
            tools.Controls.Add(_btnNone);

            // ---- 预设模式：按标题关键字一键勾选成套修复项（放不下时自动换行）----
            AddPresetButton(tools, "日常体检", 74, PresetDaily);
            AddPresetButton(tools, "网络修复", 74, PresetNetwork);
            AddPresetButton(tools, "系统更新修复", 96, PresetUpdate);
            AddPresetButton(tools, "蓝屏崩溃修复", 96, PresetCrash);
            AddPresetButton(tools, "深度修复（含需重启项）", 164, null);

            _detail = new Label();
            _detail.Dock = DockStyle.Bottom;
            _detail.Height = 96;
            _detail.BackColor = Fusion.Pal.CardAlt;
            _detail.BorderStyle = BorderStyle.None;   // 融合改造：去掉黑边，随外壳走平铺说明框
            _detail.Padding = new Padding(8, 6, 8, 6);
            _detail.Font = new Font("Microsoft YaHei UI", 8.5F);
            _detail.ForeColor = Fusion.Pal.Sub;
            _detail.Text = "选中某一项可查看详细说明。\r\n\r\n建议：先点击“推荐项”，再点“开始修复”。";
            leftCard.Controls.Add(_detail);

            _tree = new TreeView();
            _tree.Dock = DockStyle.Fill;
            _tree.BorderStyle = BorderStyle.None;
            _tree.CheckBoxes = true;
            _tree.ShowLines = true;
            _tree.ShowPlusMinus = true;
            _tree.FullRowSelect = false;
            _tree.HideSelection = false;
            _tree.ItemHeight = 24;
            _tree.BackColor = Fusion.Pal.Card;
            _tree.ForeColor = Fusion.Pal.Text;
            _tree.LineColor = Fusion.Pal.Line;
            _tree.Font = new Font("Microsoft YaHei UI", 9F);
            _tree.AfterCheck += TreeAfterCheck;
            _tree.AfterSelect += delegate(object s, TreeViewEventArgs e)
            {
                if (e.Node == null) return;
                RepairTask t = e.Node.Tag as RepairTask;
                if (t != null)
                {
                    _detail.Text = "【" + t.Name + "】  " + t.RiskText +
                        (t.NeedReboot ? "  需重启" : "") + "\r\n" + t.Detail;
                }
                else
                {
                    _detail.Text = "【" + e.Node.Text + "】共 " + e.Node.Nodes.Count + " 项修复操作。";
                }
            };
            leftCard.Controls.Add(_tree);
            _tree.BringToFront();

            // 右：日志卡片
            Panel rightCard = NewCard();
            rightCard.Dock = DockStyle.Fill;
            rightCard.Padding = new Padding(12, 10, 12, 10);
            split.Panel2.Controls.Add(rightCard);

            Panel logHead = new Panel();
            logHead.Dock = DockStyle.Top;
            logHead.Height = 30;
            logHead.BackColor = Fusion.Pal.Card;
            rightCard.Controls.Add(logHead);

            Label llt = new Label();
            llt.Text = "执行日志（实时）";
            llt.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            llt.ForeColor = Fusion.Pal.Text;
            llt.Dock = DockStyle.Left;
            llt.Width = 200;
            llt.TextAlign = ContentAlignment.MiddleLeft;
            llt.BackColor = Fusion.Pal.Card;
            logHead.Controls.Add(llt);

            FlowLayoutPanel logBtns = NewButtonRow();
            logBtns.Dock = DockStyle.Right;
            logBtns.Width = 180;
            logHead.Controls.Add(logBtns);

            Button btnSave = MakeButton("保存日志", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 82, 28);
            btnSave.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnSave.Margin = new Padding(8, 0, 0, 0);
            btnSave.Click += delegate
            {
                if (_ctx != null)
                {
                    string p = _ctx.SaveFullLog();
                    if (p != null) Fusion.Dlg.Show(this, "日志已保存到：\r\n" + p, "保存成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            };
            logBtns.Controls.Add(btnSave);

            Button btnClear = MakeButton("清空显示", Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, 82, 28);
            btnClear.Font = new Font("Microsoft YaHei UI", 8.5F);
            btnClear.Margin = new Padding(8, 0, 0, 0);
            btnClear.Click += delegate { _log.Clear(); };
            logBtns.Controls.Add(btnClear);

            _log = new RichTextBox();
            _log.Dock = DockStyle.Fill;
            _log.ReadOnly = true;
            _log.BackColor = Fusion.Pal.Card;
            _log.ForeColor = Fusion.Pal.Text;
            _log.Font = new Font("Consolas", 9F);
            _log.BorderStyle = BorderStyle.None;
            _log.WordWrap = true;
            _log.HideSelection = false;
            rightCard.Controls.Add(_log);
            _log.BringToFront();

            split.SplitterDistance = 430;
        }

        /// <summary>白色圆角卡片（圆角 10 + 1px Pal.Line 描边，子控件按圆角区域裁剪）</summary>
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

        /// <summary>按钮排队容器：从右往左排布，宽度固定、不换行</summary>
        private FlowLayoutPanel NewButtonRow()
        {
            FlowLayoutPanel row = new FlowLayoutPanel();
            row.FlowDirection = FlowDirection.RightToLeft;
            row.WrapContents = false;
            row.AutoScroll = false;
            row.BackColor = Fusion.Pal.Card;
            return row;
        }

        private Button MakeButton(string text, Color back, Color fore, int x, int y, int w, int h)
        {
            Button b = new Button();
            b.Text = text;
            b.BackColor = back;
            b.ForeColor = fore;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Fusion.Pal.Line;
            bool neutral = (back == Fusion.Pal.Btn);
            b.FlatAppearance.BorderSize = neutral ? 1 : 0;
            b.FlatAppearance.MouseOverBackColor = neutral ? Fusion.Pal.Hover : back;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        /// <summary>创建预设模式按钮（白底 + 1px Pal.Line，高度 30，与「全选/清空」一致）</summary>
        private void AddPresetButton(FlowLayoutPanel host, string text, int width, string[] keywords)
        {
            Button b = MakeButton(text, Fusion.Pal.Btn, Fusion.Pal.Text, 0, 0, width, 30);
            b.Font = new Font("Microsoft YaHei UI", 8.5F);
            b.Margin = new Padding(0, 0, 6, 6);
            b.Click += delegate { ApplyPreset(text, keywords); };
            host.Controls.Add(b);
            _presetButtons.Add(b);
        }

        private string EnvironmentText()
        {
            string admin = SysInfo.IsAdmin() ? "管理员权限：已获取" : "管理员权限：未获取（部分功能会失败）";
            return SysInfo.OSName() + "\r\n" + admin + "\r\n系统盘 " + Paths.SystemDrive + " 空间：" + SysInfo.FreeSpaceText();
        }

        // ==================== 任务树 ====================

        private void LoadTasks()
        {
            _tasks = TaskCatalog.Build();
            _tree.BeginUpdate();
            _tree.Nodes.Clear();

            Dictionary<string, TreeNode> groups = new Dictionary<string, TreeNode>();
            foreach (RepairTask t in _tasks)
            {
                TreeNode g;
                if (!groups.ContainsKey(t.Group))
                {
                    g = new TreeNode(t.Group);
                    g.ForeColor = Fusion.Pal.Text;
                    g.NodeFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
                    _tree.Nodes.Add(g);
                    groups[t.Group] = g;
                }
                else
                {
                    g = groups[t.Group];
                }

                TreeNode n = new TreeNode(t.Display);
                n.Tag = t;
                n.Checked = t.DefaultChecked;
                if (t.Risk == RiskLevel.Sensitive) n.ForeColor = Fusion.Pal.DangerText;
                else if (t.Risk == RiskLevel.Caution) n.ForeColor = Tone(Color.FromArgb(150, 90, 10), Color.FromArgb(224, 169, 74));
                g.Nodes.Add(n);
            }

            foreach (TreeNode g in _tree.Nodes)
            {
                g.ExpandAll();
                g.Checked = AllChildrenChecked(g);
            }
            _tree.EndUpdate();
        }

        private bool AllChildrenChecked(TreeNode g)
        {
            foreach (TreeNode n in g.Nodes) if (!n.Checked) return false;
            return g.Nodes.Count > 0;
        }

        private void TreeAfterCheck(object sender, TreeViewEventArgs e)
        {
            if (_suppressCheck) return;
            _suppressCheck = true;
            try
            {
                if (e.Node.Tag == null)
                {
                    foreach (TreeNode n in e.Node.Nodes) n.Checked = e.Node.Checked;
                }
                else if (e.Node.Parent != null)
                {
                    e.Node.Parent.Checked = AllChildrenChecked(e.Node.Parent);
                }
            }
            finally
            {
                _suppressCheck = false;
            }
        }

        private void CheckAll(bool check)
        {
            _suppressCheck = true;
            try
            {
                foreach (TreeNode g in _tree.Nodes)
                {
                    g.Checked = check;
                    foreach (TreeNode n in g.Nodes) n.Checked = check;
                }
            }
            finally { _suppressCheck = false; }
        }

        private void CheckRecommended()
        {
            _suppressCheck = true;
            try
            {
                foreach (TreeNode g in _tree.Nodes)
                {
                    foreach (TreeNode n in g.Nodes)
                    {
                        RepairTask t = n.Tag as RepairTask;
                        if (t != null) n.Checked = t.DefaultChecked;
                    }
                    g.Checked = AllChildrenChecked(g);
                }
            }
            finally { _suppressCheck = false; }
        }

        /// <summary>载入预设模式：按标题关键字勾选修复项（keywords 为 null 表示全选）</summary>
        private void ApplyPreset(string presetName, string[] keywords)
        {
            if (_running) return;

            if (keywords == null)
            {
                CheckAll(true);
            }
            else
            {
                _suppressCheck = true;
                try
                {
                    foreach (TreeNode g in _tree.Nodes)
                    {
                        foreach (TreeNode n in g.Nodes)
                        {
                            RepairTask t = n.Tag as RepairTask;
                            n.Checked = t != null && MatchKeywords(t.Name, keywords);
                        }
                        g.Checked = AllChildrenChecked(g);
                    }
                }
                finally { _suppressCheck = false; }
            }

            List<RepairTask> sel = CollectChecked();
            int reboot = 0;
            for (int i = 0; i < sel.Count; i++) if (sel[i].NeedReboot) reboot++;

            string tip = "已载入「" + presetName + "」预设：勾选 " + sel.Count + " 项";
            if (reboot > 0) tip += "（其中 " + reboot + " 项需重启）";
            UpdateStatus(tip + "。", -1);
        }

        private static bool MatchKeywords(string name, string[] keywords)
        {
            if (string.IsNullOrEmpty(name) || keywords == null) return false;
            for (int i = 0; i < keywords.Length; i++)
            {
                string k = keywords[i];
                if (k == null || k.Length == 0) continue;
                if (name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private List<RepairTask> CollectChecked()
        {
            List<RepairTask> list = new List<RepairTask>();
            foreach (TreeNode g in _tree.Nodes)
            {
                foreach (TreeNode n in g.Nodes)
                {
                    if (!n.Checked) continue;
                    RepairTask t = n.Tag as RepairTask;
                    if (t != null) list.Add(t);
                }
            }
            return list;
        }

        // ==================== 执行 ====================

        private void StartRepair()
        {
            if (_running) return;

            _selected = CollectChecked();
            if (_selected.Count == 0)
            {
                Fusion.Dlg.Show(this, "请先勾选要执行的修复项（可点击“推荐项”快速选择）。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!SysInfo.IsAdmin())
            {
                Fusion.Dlg.Show(this, "当前没有管理员权限，大部分修复会失败。\r\n请右键 exe 选择“以管理员身份运行”。",
                    "权限不足", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            string msg = "即将执行 " + _selected.Count + " 项修复：\r\n\r\n";
            for (int i = 0; i < _selected.Count && i < 8; i++) msg += "· " + _selected[i].Name + "\r\n";
            if (_selected.Count > 8) msg += "·  … 其余 " + (_selected.Count - 8) + " 项\r\n";
            msg += "\r\n说明：\r\n" +
                   "· SFC / DISM 会持续较长时间，请勿关闭窗口或断电。\r\n" +
                   "· 标有“注意/谨慎”的项会重启、断网或重置默认配置。\r\n" +
                   "· 建议先执行“创建系统还原点”。\r\n\r\n是否继续？";

            if (Fusion.Dlg.Show(this, msg, "确认开始修复", MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Question) != DialogResult.OK) return;

            _ctx = new RepairContext();
            _ctx.Sink = AppendLogSafe;

            _okCount = 0;
            _failCount = 0;
            _skipCount = 0;
            _doneCount = 0;
            _totalCount = _selected.Count;

            _running = true;
            SetRunningUi(true);
            _log.Clear();
            _progress.Value = 0;

            LogInfo("==== " + AppInfo.Title + " 开始于 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====");
            LogInfo("系统：" + SysInfo.OSName() + "    系统盘：" + Paths.SystemDrive + "    可用空间：" + SysInfo.FreeSpaceText());
            LogInfo("日志文件：" + _ctx.LogFile);
            LogInfo("");

            _worker = new Thread(new ThreadStart(RunWorker));
            _worker.IsBackground = true;
            _worker.Start();
        }

        private void RunWorker()
        {
            foreach (RepairTask t in _selected)
            {
                if (_ctx.CancelRequested) break;

                TaskResult r = new TaskResult();
                r.Group = t.Group;
                r.Name = t.Name;
                r.Detail = t.Detail;
                r.NeedReboot = t.NeedReboot;
                r.StartTime = DateTime.Now;
                _ctx.Current = r;
                _ctx.Results.Add(r);

                UpdateStatus("正在执行 (" + (_doneCount + 1) + "/" + _totalCount + ")：" + t.Name, -1);
                LogInfo("");
                LogInfo("===== " + t.Name + " =====");
                if (t.Detail.Length > 0) LogInfo("  说明: " + t.Detail);

                int rc = -1;
                try
                {
                    rc = t.Run(_ctx);
                }
                catch (Exception ex)
                {
                    LogError("  执行异常: " + ex.Message);
                    rc = -1;
                }

                r.ExitCode = rc;
                r.Duration = DateTime.Now - r.StartTime;

                if (rc == 0)
                {
                    r.Status = "成功";
                    _okCount++;
                }
                else if (rc == -99 || _ctx.CancelRequested)
                {
                    r.Status = "已取消";
                    _skipCount++;
                }
                else
                {
                    r.Status = "失败";
                    _failCount++;
                }

                LogResultLine("----- " + r.Status + "（退出码 " + rc + "，耗时 " + FormatDuration(r.Duration) + "） -----", r.Status);
                // 修复记录：每项写一条审计（时间 / 项目 / 结果 / 耗时），可在「修复记录」里查看与清理
                Fusion.OpsAudit.Write("系统修复", "执行修复项", r.Name, rc == 0,
                    r.Status + " · 耗时 " + FormatDuration(r.Duration) + " · 退出码 " + rc);
                _ctx.Current = null;
                _doneCount++;
                UpdateStatus("已完成 (" + _doneCount + "/" + _totalCount + ")，当前：" + r.Name + " - " + r.Status,
                    (int)(_doneCount * 100.0 / _totalCount));
            }

            FinishRun();
        }

        private void FinishRun()
        {
            bool canceled = _ctx != null && _ctx.CancelRequested;

            int rebootCount = 0;
            List<string> rebootNames = new List<string>();
            if (_ctx != null)
            {
                foreach (TaskResult r in _ctx.Results)
                {
                    if (r.NeedReboot && r.Status == "成功")
                    {
                        rebootCount++;
                        rebootNames.Add(r.Name);
                    }
                }
            }

            string logPath = _ctx != null ? _ctx.SaveFullLog() : null;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("修复执行结束" + (canceled ? "（已被用户中止）" : "") + "。");
            sb.AppendLine();
            sb.AppendLine("成功 " + _okCount + " 项    失败 " + _failCount + " 项    取消 " + _skipCount + " 项");
            if (rebootCount > 0)
            {
                sb.AppendLine();
                sb.AppendLine("以下 " + rebootCount + " 项修改需要重启后完全生效：");
                for (int i = 0; i < rebootNames.Count; i++) sb.AppendLine("· " + rebootNames[i]);
            }
            if (_failCount > 0)
            {
                sb.AppendLine();
                sb.AppendLine("建议查看日志中失败项的输出；常见原因是系统组件严重损坏或网络受限。");
            }
            if (logPath != null)
            {
                sb.AppendLine();
                sb.AppendLine("完整日志：" + logPath);
            }
            sb.AppendLine();
            sb.AppendLine("是否现在生成 HTML 修复报告（含每项输出）？");

            UpdateStatus(canceled ? "已中止。" : "全部完成。可生成报告或重启系统。", 100);

            bool runOnUi = false;
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        _running = false;
                        SetRunningUi(false);
                        DialogResult dr = Fusion.Dlg.Show(this, sb.ToString(), "修复结果",
                            MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                        if (dr == DialogResult.Yes) GenerateReport();
                    }));
                    runOnUi = true;
                }
                catch { }
            }
            if (!runOnUi)
            {
                _running = false;
                SetRunningUi(false);
            }
        }

        private void StopRepair()
        {
            if (!_running || _ctx == null) return;
            if (Fusion.Dlg.Show(this, "确定要停止当前修复吗？正在运行的系统命令会被强制结束。\r\n" +
                    "注意：SFC/DISM 中途被强制结束一般不会损坏系统，但建议稍后重新完整执行一次。",
                    "确认停止", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            _ctx.CancelRequested = true;
            LogWarn("用户请求停止，正在结束当前命令…");
            UpdateStatus("正在停止…", -1);
            ThreadPool.QueueUserWorkItem(delegate { _ctx.AbortCurrent(); });
        }

        private void SetRunningUi(bool running)
        {
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<bool>(SetRunningUi), running); } catch { }
                return;
            }
            _btnStart.Enabled = !running;
            _btnStop.Enabled = running;
            _tree.Enabled = !running;
            _btnAll.Enabled = !running;
            _btnNone.Enabled = !running;
            _btnRecommend.Enabled = !running;
            _btnReport.Enabled = !running;
            _btnExclude.Enabled = !running;
            for (int i = 0; i < _presetButtons.Count; i++) _presetButtons[i].Enabled = !running;
        }

        // ==================== 日志输出 ====================

        private void AppendLogSafe(string line, LogLevel level)
        {
            if (IsDisposed) return;
            if (_log.InvokeRequired)
            {
                try { _log.BeginInvoke(new Action<string, LogLevel>(AppendLogSafe), line, level); }
                catch { }
                return;
            }
            Color c = Fusion.Pal.Text;
            if (level == LogLevel.Ok) c = Tone(Color.FromArgb(14, 116, 92), Color.FromArgb(79, 211, 163));
            else if (level == LogLevel.Warn) c = Tone(Color.FromArgb(172, 96, 12), Color.FromArgb(224, 174, 90));
            else if (level == LogLevel.Error) c = Fusion.Pal.DangerText;
            else if (level == LogLevel.Cmd) c = Tone(Color.FromArgb(28, 92, 152), Color.FromArgb(126, 176, 226));
            else if (level == LogLevel.Output) c = Fusion.Pal.Sub;

            try
            {
                if (_log.TextLength > 6000000) _log.Clear();
                _log.SelectionStart = _log.TextLength;
                _log.SelectionLength = 0;
                _log.SelectionColor = c;
                _log.AppendText(line + "\r\n");
                _log.SelectionStart = _log.TextLength;
                _log.ScrollToCaret();
            }
            catch { }
        }

        private void LogInfo(string s) { AppendLogSafe(s, LogLevel.Info); }
        private void LogWarn(string s) { AppendLogSafe(s, LogLevel.Warn); }
        private void LogError(string s) { AppendLogSafe(s, LogLevel.Error); }

        private void LogResultLine(string s, string status)
        {
            LogLevel lvl = LogLevel.Info;
            if (status == "成功") lvl = LogLevel.Ok;
            else if (status == "失败") lvl = LogLevel.Error;
            else if (status == "已取消") lvl = LogLevel.Warn;
            AppendLogSafe(s, lvl);
        }

        private void UpdateStatus(string text, int percent)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string, int>(UpdateStatus), text, percent); } catch { }
                return;
            }
            _status.Text = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + text;
            if (percent >= 0 && percent <= 100) _progress.Value = percent;
        }

        private static string FormatDuration(TimeSpan t)
        {
            if (t.TotalMinutes >= 1) return ((int)t.TotalMinutes) + " 分 " + t.Seconds + " 秒";
            return t.Seconds + " 秒";
        }

        // ==================== 报告 / 帮助 ====================

        private void GenerateReport()
        {
            List<TaskResult> results = _ctx != null ? _ctx.Results : new List<TaskResult>();
            if (results.Count == 0)
            {
                Fusion.Dlg.Show(this, "还没有执行任何修复，暂无可生成的报告。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                string path = RepairReport.Save(results, _ctx, SysInfo.OSName(), Paths.SystemDrive);
                if (Fusion.Dlg.Show(this, "报告已生成：\r\n" + path + "\r\n\r\n是否立即打开？", "生成成功",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                Fusion.Dlg.Show(this, "生成报告失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenFolder(string path)
        {
            try { Process.Start("explorer.exe", "\"" + path + "\""); }
            catch (Exception ex) { Fusion.Dlg.Show(this, ex.Message, "无法打开目录", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private void ShowHelp()
        {
            using (HelpForm f = new HelpForm())
            {
                f.ShowDialog(this);
            }
        }

        // ==================== 安全中心排除项 ====================

        /// <summary>把本程序目录与程序文件加入 Windows Defender 排除项（避免修复操作被误报）</summary>
        private void ApplyDefenderExclusion()
        {
            string exe = DefenderExclusion.ExePath();
            string dir = DefenderExclusion.ExeDir();
            string procName = DefenderExclusion.ProcessName(exe);

            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(procName))
            {
                Fusion.Dlg.Show(this, "无法确定本程序所在目录，操作已取消。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string msg =
                "将把以下位置加入 Windows 安全中心（Microsoft Defender）的排除项：\r\n\r\n" +
                "  · 目录：" + dir + "\r\n" +
                "  · 程序：" + procName + "\r\n\r\n" +
                "说明：\r\n" +
                "  · 只是让本机安全扫描跳过本程序及其所在目录，避免 SFC / DISM / netsh 等操作被误判为威胁。\r\n" +
                "  · 不会修改本程序的任何行为，也不会关闭整体病毒防护。\r\n" +
                "  · 仅影响本机；需要管理员权限，若被组策略或第三方安全软件接管可能失败。\r\n\r\n是否继续？";

            if (Fusion.Dlg.Show(this, msg, "加入安全中心排除项", MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Question) != DialogResult.OK) return;

            if (!SysInfo.IsAdmin())
            {
                Fusion.Dlg.Show(this, "需要管理员权限才能修改排除项。\r\n请关闭程序后右键 exe 选择“以管理员身份运行”，再重试。",
                    "权限不足", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            LogInfo("");
            LogInfo("===== 加入 Windows 安全中心排除项 =====");
            LogInfo("  目录: " + dir);
            LogInfo("  程序: " + procName);

            int exitCode = -1;
            string outp = string.Empty;
            Cursor prev = Cursor;
            Cursor = Cursors.WaitCursor;
            try
            {
                outp = Proc.RunPowerShellCommand(DefenderExclusion.Script(dir, procName), 180000, out exitCode);
            }
            finally { Cursor = prev; }

            bool okPath = false;
            bool okProc = false;
            string reason = null;
            if (!string.IsNullOrEmpty(outp))
            {
                string[] lines = outp.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string l = lines[i].Trim();
                    if (l.Length == 0) continue;
                    LogInfo("  " + l);
                    if (l.IndexOf("OK-PATH") >= 0) okPath = true;
                    else if (l.IndexOf("OK-PROC") >= 0) okProc = true;
                    else if (reason == null && l.IndexOf("ERR-") >= 0) reason = l;
                }
            }

            if (okPath && okProc)
            {
                UpdateStatus("已加入安全中心排除项（目录 + 程序），如仍被拦截请到 Windows 安全中心手动添加。", -1);
                LogInfo("  结果: 成功，目录与程序均已加入排除项。");
                Fusion.Dlg.Show(this,
                    "已加入排除项：\r\n\r\n  · 目录：" + dir + "\r\n  · 程序：" + procName + "\r\n\r\n" +
                    "如仍被拦截，请在 Windows 安全中心 → 病毒和威胁防护 → 排除项 中手动添加上述目录。",
                    "已加入排除项", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string detail = (okPath ? "  · 目录：已加入\r\n" : "  · 目录：未加入\r\n") +
                            (okProc ? "  · 程序：已加入\r\n" : "  · 程序：未加入\r\n");

            if (reason == null)
            {
                if (string.IsNullOrEmpty(outp))
                    reason = "PowerShell 没有返回任何输出（退出码 " + exitCode + "），可能被执行策略或安全软件拦截。";
                else
                    reason = "命令退出码 " + exitCode + "，未得到明确结果，请查看运行日志。";
            }

            LogWarn("  未能全部加入排除项：" + reason);
            UpdateStatus("加入排除项未完成，原因见日志。", -1);
            Fusion.Dlg.Show(this,
                "未能全部加入排除项。\r\n\r\n" + detail + "\r\n系统返回：" + reason + "\r\n\r\n" +
                "常见原因：\r\n" +
                "  · 未以管理员身份运行本程序；\r\n" +
                "  · Windows 安全中心已被第三方杀毒软件接管（需在该软件里添加信任目录）；\r\n" +
                "  · 组策略或“篡改防护”禁止修改排除项。\r\n\r\n" +
                "可手动添加：Windows 安全中心 → 病毒和威胁防护 → 管理设置 → 排除项 → 添加文件夹。",
                "加入排除项未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_running)
            {
                if (Fusion.Dlg.Show(this, "修复仍在进行中，确定要退出吗？\r\n退出会终止正在运行的命令。", "确认退出",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
                try { if (_ctx != null) _ctx.AbortCurrent(); } catch { }
            }
            base.OnFormClosing(e);
        }
    }

    // ==================== 报告生成 ====================

    public static class RepairReport
    {
        public static string Save(List<TaskResult> results, RepairContext ctx, string osName, string systemDrive)
        {
            string html = Build(results, ctx, osName, systemDrive);
            string path = Path.Combine(Paths.DesktopDir, "系统修复报告_" + Paths.Timestamp() + ".html");
            File.WriteAllText(path, html, new UTF8Encoding(true));
            return path;
        }

        public static string Build(List<TaskResult> results, RepairContext ctx, string osName, string systemDrive)
        {
            int ok = 0, fail = 0, skip = 0;
            StringBuilder rows = new StringBuilder();
            foreach (TaskResult r in results)
            {
                if (r.Status == "成功") ok++;
                else if (r.Status == "失败") fail++;
                else skip++;

                string color = r.Status == "成功" ? "#16803d" : (r.Status == "失败" ? "#b91c1c" : "#b45309");
                string body = string.IsNullOrEmpty(r.Body.ToString()) ? "（无输出）" : r.Body.ToString();

                rows.AppendLine("<div class='task'>");
                rows.AppendLine("  <div class='thead'>");
                rows.AppendLine("    <span class='name'>" + Esc(r.Name) + "</span>");
                rows.AppendLine("    <span class='badge' style='background:" + color + "'>" + Esc(r.Status) + "</span>");
                rows.AppendLine("    <span class='meta'>退出码 " + r.ExitCode + " · 耗时 " + Fmt(r.Duration) +
                                (r.NeedReboot ? " · 需重启" : "") + "</span>");
                rows.AppendLine("  </div>");
                rows.AppendLine("  <div class='grp'>" + Esc(r.Group) + " · " + Esc(r.Detail) + "</div>");
                rows.AppendLine("  <details>");
                rows.AppendLine("    <summary>展开命令输出（" + body.Split('\n').Length + " 行）</summary>");
                rows.AppendLine("    <pre>" + Esc(body) + "</pre>");
                rows.AppendLine("  </details>");
                rows.AppendLine("</div>");
            }

            string logPath = ctx != null && ctx.LogFile != null ? ctx.LogFile : "（未生成）";
            DateTime end = DateTime.Now;
            string dur = ctx != null ? Fmt(end - ctx.StartTime) : "-";

            StringBuilder h = new StringBuilder();
            h.AppendLine("<!DOCTYPE html><html lang='zh-CN'><head><meta charset='utf-8'>");
            h.AppendLine("<title>系统修复报告</title>");
            h.AppendLine("<style>");
            h.AppendLine("body{margin:0;background:#f1f5f9;font-family:'Microsoft YaHei',Arial,sans-serif;color:#1e293b}");
            h.AppendLine(".wrap{max-width:1000px;margin:0 auto;padding:28px}");
            h.AppendLine("h1{font-size:22px;margin:0 0 6px}");
            h.AppendLine(".sub{color:#64748b;font-size:13px;margin-bottom:18px}");
            h.AppendLine(".cards{display:flex;gap:12px;margin-bottom:20px;flex-wrap:wrap}");
            h.AppendLine(".card{background:#fff;border-radius:10px;padding:14px 18px;box-shadow:0 1px 3px rgba(0,0,0,.08);min-width:120px}");
            h.AppendLine(".card .k{font-size:12px;color:#64748b}.card .v{font-size:22px;font-weight:700;margin-top:4px}");
            h.AppendLine(".task{background:#fff;border-radius:10px;padding:14px 16px;margin-bottom:12px;box-shadow:0 1px 3px rgba(0,0,0,.06)}");
            h.AppendLine(".thead{display:flex;align-items:center;gap:10px;flex-wrap:wrap}");
            h.AppendLine(".name{font-weight:700;font-size:14px}");
            h.AppendLine(".badge{color:#fff;font-size:12px;padding:2px 9px;border-radius:10px}");
            h.AppendLine(".meta{color:#64748b;font-size:12px;margin-left:auto}");
            h.AppendLine(".grp{color:#64748b;font-size:12.5px;margin:8px 0 6px;line-height:1.6}");
            h.AppendLine("details summary{cursor:pointer;color:#2563eb;font-size:12.5px}");
            h.AppendLine("pre{background:#0f172a;color:#cbd5e1;padding:12px;border-radius:8px;font-size:12px;overflow:auto;max-height:420px;white-space:pre-wrap;line-height:1.5}");
            h.AppendLine(".foot{color:#94a3b8;font-size:12px;margin-top:18px;line-height:1.8}");
            h.AppendLine("</style></head><body><div class='wrap'>");
            h.AppendLine("<h1>Windows 系统修复报告</h1>");
            h.AppendLine("<div class='sub'>" + Esc(osName) + " · 系统盘 " + Esc(systemDrive) + " · 生成时间 " + end.ToString("yyyy-MM-dd HH:mm:ss") + " · 总耗时 " + dur + "</div>");
            h.AppendLine("<div class='cards'>");
            h.AppendLine("<div class='card'><div class='k'>执行项</div><div class='v'>" + results.Count + "</div></div>");
            h.AppendLine("<div class='card'><div class='k'>成功</div><div class='v' style='color:#16803d'>" + ok + "</div></div>");
            h.AppendLine("<div class='card'><div class='k'>失败</div><div class='v' style='color:#b91c1c'>" + fail + "</div></div>");
            h.AppendLine("<div class='card'><div class='k'>跳过/取消</div><div class='v' style='color:#b45309'>" + skip + "</div></div>");
            h.AppendLine("</div>");
            h.AppendLine(rows.ToString());
            h.AppendLine("<div class='foot'>本报告由 " + Esc(AppInfo.Title) + " 自动生成。<br>");
            h.AppendLine("完整文本日志：" + Esc(logPath) + "<br>");
            h.AppendLine("所有修复均调用 Windows 原生机制（SFC、DISM、chkdsk、netsh、sc、WMI），未使用第三方修复库。</div>");
            h.AppendLine("</div></body></html>");
            return h.ToString();
        }

        private static string Fmt(TimeSpan t)
        {
            if (t.TotalMinutes >= 1) return ((int)t.TotalMinutes) + " 分 " + t.Seconds + " 秒";
            return t.Seconds + " 秒";
        }

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }

    // ==================== 主题化进度条 ====================
    // 系统 ProgressBar 不受深浅色控制（深色页面上会留一条刺眼的白底），这里自绘一条轻量进度条

    public sealed class FlatProgress : Control
    {
        private int _value;

        public int Value
        {
            get { return _value; }
            set
            {
                int v = value < 0 ? 0 : (value > 100 ? 100 : value);
                if (v == _value) return;
                _value = v;
                Invalidate();
            }
        }

        public FlatProgress()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle track = new Rectangle(0, 0, Width - 1, Height - 1);
            if (track.Width < 4 || track.Height < 4) return;
            using (GraphicsPath p = Fusion.Gfx.Round(track, Height / 2))
            using (SolidBrush b = new SolidBrush(Fusion.Pal.CardAlt))
                g.FillPath(b, p);

            int w = (int)Math.Round((Width - 2) * _value / 100.0);
            if (w < 3) return;
            Rectangle done = new Rectangle(1, 1, w, Height - 2);
            using (GraphicsPath p = Fusion.Gfx.Round(done, (Height - 2) / 2))
            using (SolidBrush b = new SolidBrush(Fusion.Pal.Primary))
                g.FillPath(b, p);
        }
    }

    // ==================== 帮助窗口 ====================

    public class HelpForm : Form
    {
        public HelpForm()
        {
            Text = "使用说明 · 修复指南";
            Width = 860;
            Height = 660;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Fusion.Pal.Card;
            ForeColor = Fusion.Pal.Text;
            Font = new Font("Microsoft YaHei UI", 9F);
            MinimizeBox = false;

            RichTextBox rtb = new RichTextBox();
            rtb.Dock = DockStyle.Fill;
            rtb.ReadOnly = true;
            rtb.BorderStyle = BorderStyle.None;
            rtb.BackColor = Fusion.Pal.Card;
            rtb.ForeColor = Fusion.Pal.Text;
            rtb.Font = new Font("Microsoft YaHei UI", 9.5F);
            rtb.Text = HelpText;
            Controls.Add(rtb);

            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 52;
            bar.BackColor = Fusion.Pal.CardAlt;
            Controls.Add(bar);

            Button close = new Button();
            close.Text = "关闭";
            close.Size = new Size(96, 30);
            close.FlatStyle = FlatStyle.Flat;
            close.BackColor = Fusion.Pal.Btn;
            close.ForeColor = Fusion.Pal.Text;
            close.FlatAppearance.BorderColor = Fusion.Pal.Line;
            close.Location = new Point(740, 11);
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            close.Click += delegate { Close(); };
            bar.Controls.Add(close);
        }

        private const string HelpText =
@"【这个工具做什么】
它不是“一键优化/清理大师”，而是把 Windows 自带的深度修复能力集中到一处，按正确的先后顺序、
以管理员权限调用系统原生命令，并把全部输出实时显示、写入日志、汇总成报告。

【推荐修复顺序（最有效）】
1. 创建系统还原点        —— 出问题时可回退
2. 系统文件完整性扫描 SFC —— 先修被损坏的受保护文件
3. DISM CheckHealth / ScanHealth —— 判断组件存储是否损坏
4. DISM RestoreHealth    —— 修复组件存储（这是解决 SFC 修不掉、更新报错的关键）
5. 修复后复扫确认 SFC    —— 确认已全部修好
6. 清理临时文件 / 刷新 DNS / 重置 WinHTTP —— 常伴随的次要问题
7. 需要时再执行：重置 Winsock、重置 TCP/IP、重置更新组件、修复 WMI、恢复关键服务
8. 最后重启系统（Winsock、TCP/IP、磁盘检查等都需要重启才生效）

【常见问题 → 该勾哪些】
· 系统卡顿、报错“文件已损坏”、蓝屏后异常
    → SFC、DISM 三连、磁盘在线扫描
· Windows 更新一直失败 / 卡在 0%
    → 重置 Windows 更新组件、重新注册组件库、WinHTTP 代理重置、时间同步，再跑 DISM
· 浏览器/应用无法联网，但网络图标正常
    → 刷新 DNS、重置 Winsock、重置 TCP/IP、重置 WinHTTP 代理、还原 hosts（按需，尽量不要重置防火墙）
· 图标变白、缩略图错乱
    → 重建图标与缩略图缓存
· 任务管理器打不开、策略被限制
    → 强制刷新组策略（域环境需管理员在服务端排查）
· 系统时间不对导致证书/登录/更新报错
    → 重新同步系统时间
· 读不到硬件信息、安全中心打不开
    → 检查并修复 WMI 存储库

【风险说明】
· 标记“注意”的项：会重启、会短暂断网（释放 IP）、会删除图标缓存，属可恢复操作。
· 标记“谨慎”的项：会把组件恢复为出厂默认，会删除自定义防火墙规则、自定义 hosts 记录，
  Windows 更新缓存会被重命名备份（不会直接删除）。
· 本工具不会删除个人文档、不会格式化磁盘、不会修改引导分区。
· SFC/DISM 执行中请不要关闭窗口或强制断电；如中途停止，稍后完整重跑一次即可。

【执行环境】
· 必须以管理员身份运行（exe 已内置管理员清单，启动时会请求提权）。
· SFC/DISM 依赖系统组件与网络，RestoreHealth 需要能访问 Windows 更新源；
  若网络受限，可先勾选“重置 Windows 更新组件”后重试。
· 全程输出保存在：%LocalAppData%\WinSystemRepair\logs\ 下。
· 所有操作会汇总进 HTML 报告（默认生成到桌面）。

【为什么有效】
SFC 修的是“被替换/损坏的受保护文件”，DISM 修的是“用于修复文件的组件存储”，
两者顺序不能颠倒：先 DISM 修好源，再 SFC 用正确的源替换损坏文件；只跑 SFC 常因源本身损坏而无解。
网络类问题同理：先清缓存与代理，再重置协议栈，最后才重置防火墙，避免把正常配置一起清掉。";
    }
}
