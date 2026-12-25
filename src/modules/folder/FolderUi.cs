// ============================================================
//  目录管家（FolderSteward）—— 主界面
//  · 左侧子导航：空间总览 / 迁移向导 / 大文件与缓存 / 应用数据 / 其他用户与 Profile
//  · 空间总览：磁盘空间卡片 + 用户目录列表（默认勾选桌面 / 文档 / 下载）
//  · 迁移向导：目标位置 + 三种迁移方式（注册表 / Junction / 两者）+ 记录与回滚
//  说明：编译器为 .NET Framework 4.0 自带 csc（C# 5）
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace FolderSteward
{
    public partial class MainForm : Form
    {
        private const string PageTitle = "目录管家";
        private const string PageSub = "FolderSteward   ·   用户目录迁移 / 空间分析 / 大文件与缓存 / 应用数据搬家";

        // --foldertab N（1~5）：启动时直接切到第 N 个子页，截图自检用
        public static int StartTab = 0;

        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FBodyBold = Fusion.Pal.FontUI(9F, FontStyle.Bold);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);

        private static readonly string[] NavText = { "空间总览", "迁移向导", "大文件与缓存", "应用数据", "其他用户 / Profile" };

        // 公共
        private Panel _content;
        private Label _status;
        private ProgressBar _bar;
        private NavItem[] _navItems;
        private Panel[] _pages;
        private int _page = -1;

        // 空间总览
        private ListView _lvFolders;
        private Panel _driveHost;
        private List<FolderItem> _folders = new List<FolderItem>();
        private bool _filling;
        private volatile bool _cancelScan;
        private volatile bool _scanning;
        private bool _autoSized;
        private readonly Dictionary<string, long[]> _sizeCache = new Dictionary<string, long[]>(StringComparer.OrdinalIgnoreCase);

        // 迁移向导
        private ComboBox _cbFolder;
        private TextBox _txtTarget;
        private RadioButton _rbReg;
        private RadioButton _rbJun;
        private RadioButton _rbBoth;
        private CheckBox _ckVerify;
        private CheckBox _ckRestart;
        private TextBox _logBox;
        private ProgressBar _prog;
        private Button _btnStart;
        private ListView _lvRecords;
        private volatile bool _cancelMigrate;
        private volatile bool _migrating;
        private List<MigrateRecord> _records = new List<MigrateRecord>();

        public MainForm()
        {
            InitUi();
            LoadSizeCache();
            ReloadFolders(false);
            // 进入空间总览即自动统计一次目录大小（结果写入缓存，下次启动直接显示）
            Load += delegate
            {
                if (_autoSized) return;
                _autoSized = true;
                ReloadFolders(true);
            };
        }

        // ==================== 大小缓存 ====================

        private string SizeCacheFile
        {
            get { return Path.Combine(Fusion.OpsEnv.DataDir, "目录大小缓存.tsv"); }
        }

        private void LoadSizeCache()
        {
            try
            {
                if (!File.Exists(SizeCacheFile)) return;
                foreach (string line in File.ReadAllLines(SizeCacheFile, Encoding.UTF8))
                {
                    string[] p = line.Split('\t');
                    if (p.Length < 3) continue;
                    long size, files;
                    if (!long.TryParse(p[1], out size) || !long.TryParse(p[2], out files)) continue;
                    _sizeCache[p[0]] = new long[] { size, files };
                }
            }
            catch { }
        }

        private void SaveSizeCache()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                lock (_sizeCache)
                {
                    foreach (KeyValuePair<string, long[]> kv in _sizeCache)
                        sb.AppendLine(kv.Key + "\t" + kv.Value[0] + "\t" + kv.Value[1]);
                }
                Fusion.OpsEnv.Ensure(Fusion.OpsEnv.DataDir);
                File.WriteAllText(SizeCacheFile, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) { try { UpdateOverviewStatus(); } catch { } }
        }

        // ==================== 骨架 ====================

        private void InitUi()
        {
            Text = PageTitle;
            BackColor = Fusion.Pal.Bg;
            Font = FBody;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;

            BuildHeader();

            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 40;
            bar.BackColor = Fusion.Pal.Card;
            bar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line)) e.Graphics.DrawLine(p, 0, 0, bar.Width, 0);
            };
            Controls.Add(bar);

            _status = new Label();
            _status.Dock = DockStyle.Fill;
            _status.AutoEllipsis = true;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Padding = new Padding(18, 0, 18, 0);
            _status.Font = FBody;
            _status.ForeColor = Fusion.Pal.Sub;
            _status.BackColor = Fusion.Pal.Card;
            _status.Text = "就绪";
            bar.Controls.Add(_status);

            _bar = new ProgressBar();
            _bar.Dock = DockStyle.Fill;
            _bar.Style = ProgressBarStyle.Continuous;
            _bar.Visible = false;
            Panel barPad = new Panel();
            barPad.Dock = DockStyle.Right;
            barPad.Width = 218;
            barPad.BackColor = Fusion.Pal.Card;
            barPad.Padding = new Padding(0, 14, 18, 14);
            bar.Controls.Add(barPad);
            barPad.Controls.Add(_bar);

            Panel body = new Panel();
            body.Dock = DockStyle.Fill;
            body.BackColor = Fusion.Pal.Bg;
            body.Padding = new Padding(18, 0, 18, 12);
            Controls.Add(body);
            body.BringToFront();

            _content = new Panel();
            _content.Dock = DockStyle.Fill;
            _content.BackColor = Fusion.Pal.Bg;
            _content.Padding = new Padding(10, 0, 0, 0);

            Panel navHost = new Panel();
            navHost.Dock = DockStyle.Left;
            navHost.Width = 202;
            navHost.BackColor = Fusion.Pal.Bg;

            body.Controls.Add(_content);
            body.Controls.Add(navHost);
            _content.BringToFront();

            BuildNav(navHost);

            // 五个页面（一次建好，切换只改 Visible）
            _pages = new Panel[NavText.Length];
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i] = new Panel();
                _pages[i].Dock = DockStyle.Fill;
                _pages[i].BackColor = Fusion.Pal.Bg;
                _pages[i].Visible = false;
                _content.Controls.Add(_pages[i]);
            }
            BuildOverview(_pages[0]);
            BuildWizard(_pages[1]);
            BuildScanPage(_pages[2]);
            BuildAppPage(_pages[3]);
            BuildUserPage(_pages[4]);

            ShowPage(StartTab >= 0 && StartTab < _pages.Length ? StartTab : 0);
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F5) { ReloadFolders(false); e.Handled = true; }
            };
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

            Badge b1 = new Badge(FsCore.IsAdmin() ? "管理员权限" : "普通权限",
                FsCore.IsAdmin() ? Fusion.Pal.Ok : Fusion.Pal.Warn);
            b1.Width = 96;
            b1.Height = 26;
            b1.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(b1);

            Badge b2 = new Badge(Environment.UserName + " · 目录迁移", Fusion.Pal.Sub);
            b2.Width = 150;
            b2.Height = 26;
            b2.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(b2);

            header.Resize += delegate { LayoutBadges(header, b1, b2); };
            LayoutBadges(header, b1, b2);
        }

        private static void LayoutBadges(Panel header, Control b1, Control b2)
        {
            b1.Left = header.ClientSize.Width - b1.Width - 22;
            b1.Top = 22;
            b2.Left = b1.Left - b2.Width - 8;
            b2.Top = 22;
        }

        private void BuildNav(Panel host)
        {
            _navItems = new NavItem[NavText.Length];
            int y = 2;
            for (int i = 0; i < NavText.Length; i++)
            {
                NavItem it = new NavItem(NavText[i], i);
                it.SetBounds(0, y, host.Width - 8, 40);
                it.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                it.Click += delegate(object s, EventArgs e)
                {
                    NavItem n = (NavItem)s;
                    ShowPage(n.Index);
                };
                host.Controls.Add(it);
                _navItems[i] = it;
                y += 44;
            }

            Label tip = new Label();
            tip.Text = "迁移前请关闭正在使用该目录的程序；\r\n重要数据建议先另做备份。";
            tip.AutoSize = false;
            tip.Font = FSmall;
            tip.ForeColor = Fusion.Pal.Sub;
            tip.BackColor = Color.Transparent;
            tip.SetBounds(6, host.Height - 60, host.Width - 12, 48);
            tip.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            host.Controls.Add(tip);
        }

        private void ShowPage(int idx)        {
            if (idx < 0 || idx >= _pages.Length) return;
            _page = idx;
            for (int i = 0; i < _pages.Length; i++) _pages[i].Visible = (i == idx);
            for (int i = 0; i < _navItems.Length; i++) _navItems[i].Active = (i == idx);
            if (idx == 1) LoadRecords();
        }

        // ==================== 空间总览 ====================

        private void BuildOverview(Panel host)
        {
            Panel topCard = NewCard();
            topCard.Dock = DockStyle.Top;
            topCard.Height = 116;
            topCard.Padding = new Padding(14, 8, 14, 10);
            host.Controls.Add(topCard);

            Label t = new Label();
            t.Text = "磁盘空间";
            t.Dock = DockStyle.Top;
            t.Height = 24;
            t.Font = FBodyBold;
            t.ForeColor = Fusion.Pal.Text;
            t.BackColor = Fusion.Pal.Card;
            topCard.Controls.Add(t);

            _driveHost = new Panel();
            _driveHost.Dock = DockStyle.Fill;
            _driveHost.BackColor = Fusion.Pal.Card;
            _driveHost.AutoScroll = true;
            topCard.Controls.Add(_driveHost);
            _driveHost.BringToFront();
            BuildDrives();

            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 48;
            bar.BackColor = Fusion.Pal.Bg;
            host.Controls.Add(bar);

            FlowLayoutPanel flow = new FlowLayoutPanel();
            flow.Dock = DockStyle.Fill;
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = false;
            flow.BackColor = Fusion.Pal.Bg;
            flow.Padding = new Padding(0, 10, 0, 0);
            bar.Controls.Add(flow);

            FlowAdd(flow, "勾选推荐项", false, delegate { CheckDefaults(); });
            FlowAdd(flow, "全部取消", false, delegate { foreach (ListViewItem li in _lvFolders.Items) li.Checked = false; });
            FlowAdd(flow, "统计大小", false, delegate { ReloadFolders(true); });
            FlowAdd(flow, "打开目录", false, delegate { OpenSelectedFolder(); });
            FlowAdd(flow, "迁移所选…", true, delegate { GotoWizardWithChecked(); });

            Panel card = NewCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(12, 10, 12, 10);
            host.Controls.Add(card);
            card.BringToFront();

            _lvFolders = NewList(card, true);
            _lvFolders.Columns.Add("目录", 130);
            _lvFolders.Columns.Add("当前位置", 420);
            _lvFolders.Columns.Add("大小", 90, HorizontalAlignment.Right);
            _lvFolders.Columns.Add("文件数", 80, HorizontalAlignment.Right);
            _lvFolders.Columns.Add("状态", 240);
            _lvFolders.ItemChecked += delegate { UpdateOverviewStatus(); };
            _lvFolders.DoubleClick += delegate { OpenSelectedFolder(); };

            Label tip = new Label();
            tip.Dock = DockStyle.Bottom;
            tip.Height = 26;
            tip.Text = "双击打开目录；勾选后可批量迁移。点击磁盘卡片可直接打开该盘符。大小统计会遍历目录，进入页面自动统计一次并缓存。";
            tip.Font = FSmall;
            tip.ForeColor = Fusion.Pal.Sub;
            tip.BackColor = Fusion.Pal.Card;
            tip.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(tip);
        }

        private void BuildDrives()
        {
            _driveHost.Controls.Clear();
            try
            {
                DriveInfo[] ds = DriveInfo.GetDrives();
                int x = 0;
                foreach (DriveInfo d in ds)
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable && d.DriveType != DriveType.Network)
                        continue;
                    DriveCard c = new DriveCard(d);
                    c.SetBounds(x, 0, 196, 66);
                    c.Cursor = Cursors.Hand;
                    DriveInfo di = d;
                    c.Click += delegate
                    {
                        try { FsCore.Open(di.Name); }
                        catch { }
                    };
                    _driveHost.Controls.Add(c);
                    x += 204;
                }
            }
            catch { }
        }

        private void ReloadFolders(bool withSize)
        {
            if (_scanning) return;
            _folders = ShellFolders.Current();
            FillFolderList(withSize);
        }

        private void FillFolderList(bool withSize)
        {
            _filling = true;
            _lvFolders.BeginUpdate();
            try
            {
                _lvFolders.Items.Clear();
                foreach (FolderItem f in _folders)
                {
                    f.Exists = Directory.Exists(f.Path);
                    string lt;
                    f.IsLink = FsCore.IsLink(f.Path, out lt);
                    f.LinkTarget = lt;
                    // 上次统计过的大小直接显示，避免每次都要等扫描
                    if (f.Size < 0)
                    {
                        long[] c;
                        lock (_sizeCache)
                        {
                            _sizeCache.TryGetValue(f.Path, out c);
                        }
                        if (c != null)
                        {
                            f.Size = c[0];
                            f.Files = (int)c[1];
                        }
                    }

                    ListViewItem li = new ListViewItem(f.Name);
                    li.SubItems.Add(f.Path);
                    li.SubItems.Add(f.SizeText);
                    li.SubItems.Add(f.Files < 0 ? "-" : f.Files.ToString("N0"));
                    li.SubItems.Add(f.StateText);
                    li.Tag = f;
                    li.Checked = f.DefaultPick;
                    _lvFolders.Items.Add(li);
                }
            }
            finally { _lvFolders.EndUpdate(); _filling = false; }

            FillWizardCombo();
            if (withSize) ScanSizesAsync();
            else UpdateOverviewStatus();
        }

        private void FillWizardCombo()
        {
            if (_cbFolder == null) return;
            string keep = _cbFolder.SelectedItem as string;
            _cbFolder.Items.Clear();
            foreach (FolderItem f in _folders)
                _cbFolder.Items.Add(f.Name + "   ·   " + f.Path);
            if (_cbFolder.Items.Count > 0)
            {
                int sel = 0;
                if (keep != null) sel = Math.Max(0, _cbFolder.Items.IndexOf(keep));
                _cbFolder.SelectedIndex = sel;
            }
        }

        private void ScanSizesAsync()
        {
            if (_scanning) return;
            _scanning = true;
            _cancelScan = false;
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            SetStatus("正在统计各目录大小…");
            List<FolderItem> work = new List<FolderItem>(_folders);
            Fusion.Async2.Run(this, delegate
            {
                foreach (FolderItem f in work)
                {
                    if (_cancelScan) break;
                    if (!Directory.Exists(f.Path)) continue;
                    int files, dirs;
                    long size = FsCore.DirSize(f.Path, delegate { return _cancelScan; }, null, out files, out dirs);
                    f.Size = size; f.Files = files; f.Dirs = dirs;
                    lock (_sizeCache) { _sizeCache[f.Path] = new long[] { size, files }; }
                    SaveSizeCache();
                    Ui(delegate
                    {
                        foreach (ListViewItem li in _lvFolders.Items)
                        {
                            FolderItem tag = li.Tag as FolderItem;
                            if (tag == null || tag != f) continue;
                            li.SubItems[2].Text = f.SizeText;
                            li.SubItems[3].Text = f.Files < 0 ? "-" : f.Files.ToString("N0");
                            break;
                        }
                        SetStatus("已统计：" + f.Name + "  " + f.SizeText);
                    });
                }
            }, delegate
            {
                _scanning = false;
                _bar.Visible = false;
                _bar.Style = ProgressBarStyle.Continuous;
                UpdateOverviewStatus();
            });
        }

        private void UpdateOverviewStatus()
        {
            // 句柄未建好时 ListView 的 Checked 会抛空引用，列表填充中也先跳过
            if (_filling || _lvFolders == null || _folders == null || !IsHandleCreated) return;
            int checkedN = 0;
            long checkedSize = 0;
            foreach (ListViewItem li in _lvFolders.Items)
            {
                if (!li.Checked) continue;
                checkedN++;
                FolderItem f = li.Tag as FolderItem;
                if (f != null && f.Size > 0) checkedSize += f.Size;
            }
            long total = 0;
            foreach (FolderItem f in _folders) if (f.Size > 0) total += f.Size;
            if (!_scanning)
                SetStatus("共 " + _folders.Count + " 个用户目录 · 已统计合计 " + FsCore.Human(total) +
                          " · 已勾选 " + checkedN + " 项" +
                          (checkedSize > 0 ? "（" + FsCore.Human(checkedSize) + "）" : ""));
        }

        private void CheckDefaults()
        {
            foreach (ListViewItem li in _lvFolders.Items)
            {
                FolderItem f = li.Tag as FolderItem;
                li.Checked = f != null && f.DefaultPick;
            }
        }

        private FolderItem SelectedFolder()
        {
            if (_lvFolders.SelectedItems.Count == 0) return null;
            return _lvFolders.SelectedItems[0].Tag as FolderItem;
        }

        private void OpenSelectedFolder()
        {
            FolderItem f = SelectedFolder();
            if (f == null) { SetStatus("请先选中一个目录"); return; }
            if (!Directory.Exists(f.Path)) { SetStatus("目录不存在：" + f.Path); return; }
            FsCore.Open(f.Path);
        }

        private void GotoWizardWithChecked()
        {
            List<FolderItem> picked = new List<FolderItem>();
            foreach (ListViewItem li in _lvFolders.Items)
                if (li.Checked)
                {
                    FolderItem f = li.Tag as FolderItem;
                    if (f != null) picked.Add(f);
                }
            if (picked.Count == 0) { SetStatus("请先勾选要迁移的目录"); return; }
            ShowPage(1);
            string first = picked[0].Name + "   ·   " + picked[0].Path;
            int idx = _cbFolder.Items.IndexOf(first);
            if (idx >= 0) _cbFolder.SelectedIndex = idx;
            AppendLog("已从空间总览带入 " + picked.Count + " 个目录，向导一次处理一个（处理完可回来继续选下一个）");
        }

        // ==================== 迁移向导 ====================

        private void BuildWizard(Panel host)
        {
            Panel settings = NewCard();
            settings.Dock = DockStyle.Top;
            settings.Height = 272;
            settings.Padding = new Padding(16, 12, 16, 12);
            host.Controls.Add(settings);

            AddField(settings, "要迁移的目录", 0);
            _cbFolder = new ComboBox();
            _cbFolder.DropDownStyle = ComboBoxStyle.DropDownList;
            _cbFolder.SetBounds(116, 6, 560, 26);
            _cbFolder.Font = FBody;
            settings.Controls.Add(_cbFolder);

            AddField(settings, "目标位置", 44);
            _txtTarget = new TextBox();
            _txtTarget.BorderStyle = BorderStyle.None;
            _txtTarget.SetBounds(119, 50, 466, 22);
            _txtTarget.Font = FBody;
            _txtTarget.Text = SuggestTarget();
            settings.Controls.Add(_txtTarget);
            Button browse = MakeButton("浏览…", 88, false);
            browse.SetBounds(594, 40, 88, 30);
            browse.Click += delegate
            {
                FolderBrowserDialog d = new FolderBrowserDialog();
                d.Description = "选择迁移后的存放位置（建议另一个磁盘，例如 D:\\用户目录）";
                if (Directory.Exists(_txtTarget.Text)) d.SelectedPath = _txtTarget.Text;
                if (d.ShowDialog(this) == DialogResult.OK) _txtTarget.Text = d.SelectedPath;
            };
            settings.Controls.Add(browse);

            Label modeTip = new Label();
            modeTip.Text = "迁移方式";
            modeTip.AutoSize = true;
            modeTip.Font = FBody;
            modeTip.ForeColor = Fusion.Pal.Sub;
            modeTip.BackColor = Fusion.Pal.Card;
            modeTip.Location = new Point(16, 84);
            settings.Controls.Add(modeTip);

            _rbReg = new RadioButton();
            _rbReg.Text = "改注册表重定向（推荐）";
            _rbReg.AutoSize = true;
            _rbReg.Font = FBody;
            _rbReg.ForeColor = Fusion.Pal.Text;
            _rbReg.BackColor = Fusion.Pal.Card;
            _rbReg.Location = new Point(116, 82);
            _rbReg.Checked = true;
            settings.Controls.Add(_rbReg);

            _rbJun = new RadioButton();
            _rbJun.Text = "只建 Junction 兼容层（不动注册表）";
            _rbJun.AutoSize = true;
            _rbJun.Font = FBody;
            _rbJun.ForeColor = Fusion.Pal.Text;
            _rbJun.BackColor = Fusion.Pal.Card;
            _rbJun.Location = new Point(330, 82);
            settings.Controls.Add(_rbJun);

            _rbBoth = new RadioButton();
            _rbBoth.Text = "注册表 + Junction（最稳）";
            _rbBoth.AutoSize = true;
            _rbBoth.Font = FBody;
            _rbBoth.ForeColor = Fusion.Pal.Text;
            _rbBoth.BackColor = Fusion.Pal.Card;
            _rbBoth.Location = new Point(116, 108);
            settings.Controls.Add(_rbBoth);

            _ckVerify = new CheckBox();
            _ckVerify.Text = "复制后校验文件数与字节数";
            _ckVerify.AutoSize = true;
            _ckVerify.Checked = true;
            _ckVerify.Font = FBody;
            _ckVerify.ForeColor = Fusion.Pal.Text;
            _ckVerify.BackColor = Fusion.Pal.Card;
            _ckVerify.Location = new Point(330, 108);
            settings.Controls.Add(_ckVerify);

            _ckRestart = new CheckBox();
            _ckRestart.Text = "完成后重启资源管理器（桌面会闪一下）";
            _ckRestart.AutoSize = true;
            _ckRestart.Checked = true;
            _ckRestart.Font = FBody;
            _ckRestart.ForeColor = Fusion.Pal.Text;
            _ckRestart.BackColor = Fusion.Pal.Card;
            _ckRestart.Location = new Point(116, 134);
            settings.Controls.Add(_ckRestart);

            Label note = new Label();
            note.Text = "说明：改注册表后系统与 Office、微信等都会读写新位置；Junction 兼容层让硬编码 %USERPROFILE% 路径的老程序也能找到数据。\r\n" +
                        "迁移前请关闭正在使用该目录的程序（微信 / QQ / 浏览器 / 资源管理器窗口），文件被占用时旧目录可能删不干净。";
            note.AutoSize = false;
            note.Font = FSmall;
            note.ForeColor = Fusion.Pal.Sub;
            note.BackColor = Fusion.Pal.Card;
            note.SetBounds(16, 160, 760, 46);
            settings.Controls.Add(note);

            Button btnStart = MakeButton("开始迁移", 110, true);
            btnStart.SetBounds(16, 214, 110, 32);
            btnStart.Click += delegate { StartMigrate(); };
            _btnStart = btnStart;
            settings.Controls.Add(btnStart);

            Button btnOpen = MakeButton("打开目标位置", 110, false);
            btnOpen.SetBounds(134, 214, 110, 32);
            btnOpen.Click += delegate
            {
                if (Directory.Exists(_txtTarget.Text)) FsCore.Open(_txtTarget.Text);
                else SetStatus("目标位置还不存在");
            };
            settings.Controls.Add(btnOpen);

            Button btnRefresh = MakeButton("刷新目录列表", 110, false);
            btnRefresh.SetBounds(252, 214, 110, 32);
            btnRefresh.Click += delegate { ReloadFolders(false); };
            settings.Controls.Add(btnRefresh);

            Panel logCard = NewCard();
            logCard.Dock = DockStyle.Fill;
            logCard.Padding = new Padding(14, 10, 14, 10);
            host.Controls.Add(logCard);
            logCard.BringToFront();

            _prog = new ProgressBar();
            _prog.Dock = DockStyle.Top;
            _prog.Height = 8;
            _prog.Style = ProgressBarStyle.Marquee;
            _prog.MarqueeAnimationSpeed = 26;
            _prog.Visible = false;
            logCard.Controls.Add(_prog);

            _logBox = new TextBox();
            _logBox.Multiline = true;
            _logBox.ReadOnly = true;
            _logBox.ScrollBars = ScrollBars.Vertical;
            _logBox.BorderStyle = BorderStyle.None;
            _logBox.Dock = DockStyle.Fill;
            _logBox.BackColor = Fusion.Pal.Card;
            _logBox.ForeColor = Fusion.Pal.Text;
            _logBox.Font = new Font("Consolas", 9F);
            _logBox.Text = "就绪：选择目录 → 选目标位置 → 选迁移方式 → 开始迁移。\r\n";
            logCard.Controls.Add(_logBox);
            _logBox.BringToFront();

            Panel hist = NewCard();
            hist.Dock = DockStyle.Bottom;
            hist.Height = 196;
            hist.Padding = new Padding(12, 8, 12, 10);
            host.Controls.Add(hist);

            Label ht = new Label();
            ht.Text = "迁移记录（可回滚）";
            ht.Dock = DockStyle.Top;
            ht.Height = 24;
            ht.Font = FBodyBold;
            ht.ForeColor = Fusion.Pal.Text;
            ht.BackColor = Fusion.Pal.Card;
            hist.Controls.Add(ht);

            Panel hbar = new Panel();
            hbar.Dock = DockStyle.Bottom;
            hbar.Height = 36;
            hbar.BackColor = Fusion.Pal.Card;
            hist.Controls.Add(hbar);

            FlowLayoutPanel hf = new FlowLayoutPanel();
            hf.Dock = DockStyle.Fill;
            hf.FlowDirection = FlowDirection.LeftToRight;
            hf.WrapContents = false;
            hf.BackColor = Fusion.Pal.Card;
            hbar.Controls.Add(hf);
            FlowAdd(hf, "回滚所选", false, delegate { RollbackSelected(); });
            FlowAdd(hf, "打开新位置", false, delegate
            {
                MigrateRecord r = SelectedRecord();
                if (r != null && Directory.Exists(r.To)) FsCore.Open(r.To);
            });
            FlowAdd(hf, "刷新记录", false, delegate { LoadRecords(); });

            _lvRecords = NewList(hist, true);
            _lvRecords.Columns.Add("时间", 130);
            _lvRecords.Columns.Add("目录", 110);
            _lvRecords.Columns.Add("原位置", 260);
            _lvRecords.Columns.Add("新位置", 260);
            _lvRecords.Columns.Add("方式", 110);
            _lvRecords.Columns.Add("状态", 80);
        }

        private void AddField(Control parent, string text, int top)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Font = FBody;
            l.ForeColor = Fusion.Pal.Sub;
            l.BackColor = Fusion.Pal.Card;
            l.Location = new Point(16, top + 10);
            parent.Controls.Add(l);
        }

        private string SuggestTarget()
        {
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                    string root = d.RootDirectory.FullName;
                    if (string.Equals(root.Substring(0, 2), FsCore.ProfileDir.Substring(0, 2), StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (d.AvailableFreeSpace < 5L * 1024 * 1024 * 1024) continue;
                    return System.IO.Path.Combine(root, "用户目录");
                }
            }
            catch { }
            return System.IO.Path.Combine(FsCore.ProfileDir, "迁移目标");
        }

        private FolderItem WizardFolder()
        {
            int i = _cbFolder.SelectedIndex;
            if (i < 0 || i >= _folders.Count) return null;
            return _folders[i];
        }

        private void StartMigrate()
        {
            if (_migrating) { SetStatus("正在迁移中，请等待完成"); return; }
            FolderItem it = WizardFolder();
            if (it == null) { SetStatus("请选择要迁移的目录"); return; }
            string target = _txtTarget.Text.Trim();
            if (target.Length == 0) { SetStatus("请填写目标位置"); return; }
            if (!Directory.Exists(target))
            {
                if (Fusion.Dlg.Show(this, "目标位置还不存在：\r\n" + target + "\r\n\r\n要现在创建吗？",
                        "目录管家", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                try { Directory.CreateDirectory(target); }
                catch (Exception ex)
                {
                    Fusion.Dlg.Show(this, "创建目标目录失败：\r\n" + ex.Message, "目录管家",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            MigrateMode mode = MigrateMode.Registry;
            if (_rbJun.Checked) mode = MigrateMode.JunctionOnly;
            else if (_rbBoth.Checked) mode = MigrateMode.Both;

            // 目标位置已有同名文件夹：先问清楚是合并进去，还是另建一份（原来会静默加 _1 后缀）
            string destDir = System.IO.Path.Combine(target, System.IO.Path.GetFileName(it.Path.TrimEnd('\\')));
            string destPath = "";
            bool mergeMode = false;
            if (Directory.Exists(destDir))
            {
                int nfiles = 0;
                try { nfiles = Directory.GetFileSystemEntries(destDir).Length; } catch { }
                string q = "目标位置已经有同名文件夹：\r\n" + destDir +
                           (nfiles > 0 ? "\r\n（里面已有 " + nfiles + " 个文件 / 文件夹）" : "\r\n（目前是空文件夹）") +
                           "\r\n\r\n【是】合并进去：保留目标里已有的同名文件，只把缺少的补进来" +
                           "\r\n【否】另建一个新文件夹（自动加 _1 后缀，两边互不影响）" +
                           "\r\n【取消】先不迁移，回去改目标位置";
                DialogResult dr = Fusion.Dlg.Show(this, q, "目标已有同名文件夹",
                    MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (dr == DialogResult.Cancel) { SetStatus("已取消迁移"); return; }
                if (dr == DialogResult.Yes) { mergeMode = true; destPath = destDir; }
            }

            string ask = "即将迁移：" + it.Name + "\r\n" + it.Path + "\r\n\r\n迁移到：" +
                         (destPath.Length > 0 ? destPath : target + "\\" + System.IO.Path.GetFileName(it.Path.TrimEnd('\\'))) +
                         "\r\n方式：" +
                         (mode == MigrateMode.Registry ? "改注册表重定向" :
                          (mode == MigrateMode.JunctionOnly ? "只建 Junction 兼容层" : "注册表 + Junction")) +
                         (mergeMode ? "\r\n合并：是（同名文件保留目标已有的）" : "") +
                         "\r\n\r\n迁移会复制全部文件并校验，然后修改系统设置。确定继续吗？";
            if (it.Id == "AppData" || it.Id == "Local AppData")
                ask += "\r\n\r\n注意：AppData 被大量程序使用，迁移失败会影响软件运行，建议先备份。";
            if (Fusion.Dlg.Show(this, ask, "确认迁移", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;

            MigrateOptions o = new MigrateOptions();
            o.TargetRoot = target;
            o.DestPath = destPath;
            o.SkipExisting = mergeMode;
            o.Mode = mode;
            o.Verify = _ckVerify.Checked;
            o.DeleteOld = true;
            o.RestartExplorer = _ckRestart.Checked;

            _migrating = true;
            _cancelMigrate = false;
            _prog.Visible = true;
            _btnStart.Enabled = false;
            AppendLog("────────────────────────────────");
            AppendLog("开始迁移：" + it.Name + "  " + it.Path + " → " + target);
            SetStatus("正在迁移 " + it.Name + "…");

            string tid = Fusion.OpsTask.Begin("迁移用户目录：" + it.Name);
            Fusion.Async2.Run(this, delegate
            {
                MigrateResult r = FolderMover.Migrate(it, o, delegate(string s) { AppendLog(s); }, delegate { return _cancelMigrate; });
                Fusion.OpsTask.End(tid, r.Ok, r.Message);
                Ui(delegate
                {
                    _migrating = false;
                    _prog.Visible = false;
                    _btnStart.Enabled = true;
                    AppendLog((r.Ok ? "[完成] " : "[失败] ") + r.Message);
                    SetStatus(r.Message);
                    if (r.Ok)
                    {
                        Fusion.Dlg.Show(this, r.Message + "\r\n\r\n可到「迁移记录」里回滚。", "目录管家",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        Fusion.Dlg.Show(this, r.Message, "迁移失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    ReloadFolders(false);
                    LoadRecords();
                });
            }, null);
        }

        private void LoadRecords()
        {
            _records = FolderMover.LoadRecords();
            _lvRecords.BeginUpdate();
            try
            {
                _lvRecords.Items.Clear();
                for (int i = _records.Count - 1; i >= 0; i--)
                {
                    MigrateRecord r = _records[i];
                    ListViewItem li = new ListViewItem(r.Time.ToString("yyyy-MM-dd HH:mm"));
                    li.SubItems.Add(r.Name);
                    li.SubItems.Add(r.From);
                    li.SubItems.Add(r.To);
                    li.SubItems.Add(r.Mode + (r.HasJunction ? " +J" : ""));
                    li.SubItems.Add(r.Status);
                    li.Tag = r;
                    _lvRecords.Items.Add(li);
                }
            }
            finally { _lvRecords.EndUpdate(); }
        }

        private MigrateRecord SelectedRecord()
        {
            if (_lvRecords.SelectedItems.Count == 0) return null;
            return _lvRecords.SelectedItems[0].Tag as MigrateRecord;
        }

        private void RollbackSelected()
        {
            MigrateRecord rec = SelectedRecord();
            if (rec == null) { SetStatus("请先选中一条迁移记录"); return; }
            if (rec.Status == "已回滚") { SetStatus("该记录已经回滚过了"); return; }
            string ask = "要把「" + rec.Name + "」恢复回原位置吗？\r\n\r\n从：" + rec.To + "\r\n回：" + rec.From +
                         "\r\n\r\n回滚会把数据复制回原位置并还原注册表，然后删除新位置。确定继续吗？";
            if (Fusion.Dlg.Show(this, ask, "回滚确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;

            _migrating = true;
            _prog.Visible = true;
            _btnStart.Enabled = false;
            AppendLog("────────────────────────────────");
            AppendLog("开始回滚：" + rec.Name);
            SetStatus("正在回滚 " + rec.Name + "…");
            string tid = Fusion.OpsTask.Begin("回滚用户目录：" + rec.Name);
            Fusion.Async2.Run(this, delegate
            {
                MigrateResult r = FolderMover.Rollback(rec, delegate(string s) { AppendLog(s); }, delegate { return _cancelMigrate; });
                Fusion.OpsTask.End(tid, r.Ok, r.Message);
                Ui(delegate
                {
                    _migrating = false;
                    _prog.Visible = false;
                    _btnStart.Enabled = true;
                    AppendLog((r.Ok ? "[完成] " : "[失败] ") + r.Message);
                    SetStatus(r.Message);
                    Fusion.Dlg.Show(this, r.Message, "回滚结果", MessageBoxButtons.OK,
                        r.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
                    ReloadFolders(false);
                    LoadRecords();
                });
            }, null);
        }

        // ==================== 公共小件 ====================

        private void SetStatus(string text)
        {
            if (_status == null) return;
            _status.Text = text;
        }

        // 后台线程 → UI 线程
        private void Ui(Action a)
        {
            if (a == null || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) a(); });
            }
            catch { }
        }

        private void AppendLog(string text)
        {
            if (_logBox == null) return;
            Ui(delegate
            {
                try
                {
                    _logBox.AppendText(text + "\r\n");
                    _logBox.SelectionStart = _logBox.TextLength;
                    _logBox.ScrollToCaret();
                }
                catch { }
            });
        }

        private Panel NewCard()
        {
            Panel p = new Panel();
            p.BackColor = Fusion.Pal.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                Panel self = (Panel)s;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, self.Width - 1, self.Height - 1);
                if (r.Width < 8 || r.Height < 8) return;
                using (GraphicsPath gp = Round(r, 10))
                {
                    using (SolidBrush b = new SolidBrush(Fusion.Pal.Card)) e.Graphics.FillPath(b, gp);
                    using (Pen pen = new Pen(Fusion.Pal.Line)) e.Graphics.DrawPath(pen, gp);
                }
            };
            return p;
        }

        private ListView NewList(Control parent, bool check)
        {
            ListView lv = new ListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.GridLines = false;
            lv.HideSelection = false;
            lv.MultiSelect = false;
            lv.CheckBoxes = check;
            lv.BorderStyle = BorderStyle.None;
            lv.BackColor = Fusion.Pal.Card;
            lv.ForeColor = Fusion.Pal.Text;
            lv.Font = FBody;
            lv.OwnerDraw = false;
            parent.Controls.Add(lv);
            lv.BringToFront();
            return lv;
        }

        private Button MakeButton(string text, int width, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.Width = width;
            b.Height = 30;
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Card;
            b.ForeColor = primary ? Color.White : Fusion.Pal.Text;
            b.Font = primary ? FBodyBold : FBody;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            b.FlatAppearance.BorderColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Line;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.Margin = new Padding(0, 0, 6, 0);
            return b;
        }

        private void FlowAdd(FlowLayoutPanel host, string text, bool primary, EventHandler onClick)
        {
            int w = 82;
            if (text.Length > 6) w = 108;
            Button b = MakeButton(text, w, primary);
            b.Click += onClick;
            host.Controls.Add(b);
        }

        internal static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (r.Width <= 0 || r.Height <= 0)
            {
                p.AddRectangle(new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)));
                return p;
            }
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d < 2) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // ── 左侧子导航条目 ──
    internal class NavItem : Control
    {
        public int Index;
        private bool _hover;
        private bool _active;

        public bool Active
        {
            get { return _active; }
            set { _active = value; Invalidate(); }
        }

        public NavItem(string text, int index)
        {
            Text = text;
            Index = index;
            Font = Fusion.Pal.FontUI(9.5F, FontStyle.Regular);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color bg = _active ? Fusion.Pal.Sel : (_hover ? Fusion.Pal.Hover : Fusion.Pal.Bg);
            using (GraphicsPath gp = MainForm.Round(r, 8))
            using (SolidBrush b = new SolidBrush(bg))
                g.FillPath(b, gp);
            if (_active)
            {
                using (SolidBrush b = new SolidBrush(Fusion.Pal.Primary))
                    g.FillRectangle(b, new Rectangle(0, 10, 3, Height - 21));
            }
            Color fg = _active ? Fusion.Pal.Text : Fusion.Pal.Sub;
            using (SolidBrush b = new SolidBrush(fg))
            {
                StringFormat sf = new StringFormat();
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(Text, Font, b, new RectangleF(16, 0, Width - 24, Height), sf);
            }
        }
    }

    // ── 权限 / 身份胶囊 ──
    internal class Badge : Control
    {
        private Color _tone;

        public Badge(string text, Color tone)
        {
            Text = text;
            _tone = tone;
            Font = Fusion.Pal.FontUI(8.5F, FontStyle.Regular);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath gp = MainForm.Round(r, Height / 2))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(24, _tone)))
                g.FillPath(b, gp);
            using (GraphicsPath gp = MainForm.Round(r, Height / 2))
            using (Pen p = new Pen(Color.FromArgb(90, _tone)))
                g.DrawPath(p, gp);
            using (SolidBrush b = new SolidBrush(_tone))
            {
                StringFormat sf = new StringFormat();
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Center;
                g.DrawString(Text, Font, b, new RectangleF(0, 0, Width, Height), sf);
            }
        }
    }

    // ── 磁盘空间卡片 ──
    internal class DriveCard : Control
    {
        private DriveInfo _d;

        public DriveCard(DriveInfo d)
        {
            _d = d;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath gp = MainForm.Round(r, 8))
            using (SolidBrush b = new SolidBrush(Fusion.Pal.CardAlt))
                g.FillPath(b, gp);
            using (GraphicsPath gp = MainForm.Round(r, 8))
            using (Pen p = new Pen(Fusion.Pal.Line))
                g.DrawPath(p, gp);

            string name = _d.Name;
            try { name = _d.Name + "  " + _d.DriveFormat; } catch { }
            using (SolidBrush b = new SolidBrush(Fusion.Pal.Text))
                g.DrawString(name, Fusion.Pal.FontUI(9F, FontStyle.Bold), b, new PointF(10, 8));

            long total = 0, free = 0;
            try { total = _d.TotalSize; free = _d.AvailableFreeSpace; } catch { }
            long used = Math.Max(0, total - free);
            string txt = FsCore.Human(used) + " / " + FsCore.Human(total) + "，可用 " + FsCore.Human(free);
            using (SolidBrush b = new SolidBrush(Fusion.Pal.Sub))
                g.DrawString(txt, Fusion.Pal.FontUI(8F, FontStyle.Regular), b, new PointF(10, 26));

            Rectangle bar = new Rectangle(10, Height - 20, Width - 20, 6);
            using (GraphicsPath gp = MainForm.Round(bar, 3))
            using (SolidBrush b = new SolidBrush(Fusion.Pal.LineSoft))
                g.FillPath(b, gp);
            double pct = total > 0 ? (double)used / total : 0;
            int w = (int)Math.Round((bar.Width) * pct);
            if (w > 2)
            {
                Rectangle bar2 = new Rectangle(bar.X, bar.Y, w, bar.Height);
                Color c = pct > 0.9 ? Fusion.Pal.Danger : (pct > 0.75 ? Fusion.Pal.Warn : Fusion.Pal.Primary);
                using (GraphicsPath gp = MainForm.Round(bar2, 3))
                using (SolidBrush b = new SolidBrush(c))
                    g.FillPath(b, gp);
            }
        }
    }
}
