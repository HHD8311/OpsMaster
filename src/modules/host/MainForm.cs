using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  页面基类
    // ================================================================
    internal class PageBase : UserControl
    {
        protected AppState app;
        public PageBase(AppState state)
        {
            app = state;
            Dock = DockStyle.Fill;
            BackColor = Theme.Bg;
            AutoScaleMode = AutoScaleMode.None;
            Font = Theme.FBody;
        }
        public virtual void OnActivated() { }
        protected MainForm HostForm { get { return FindForm() as MainForm; } }
        protected void Status(string msg) { MainForm m = HostForm; if (m != null) m.SetStatus(msg, Theme.TextSub); }
        protected void StatusOk(string msg) { MainForm m = HostForm; if (m != null) m.SetStatus(msg, Theme.Ok); }
        protected void StatusErr(string msg) { MainForm m = HostForm; if (m != null) m.SetStatus(msg, Theme.Danger); }
    }

    // ================================================================
    //  胶囊状态标签
    // ================================================================
    internal sealed class Chip : Control
    {
        public Color Fill = Theme.OkSoft, Border = Theme.OkBorder, Fore = Theme.Ok;
        public bool ShowDot = true;

        public Chip(string text, Color fill, Color border, Color fore)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text; Fill = fill; Border = border; Fore = fore;
            Font = Theme.FSmallBold;
            Height = 26;
            BackColor = Theme.Card;
            RecalcWidth();
        }

        public void Set(string text, Color fill, Color border, Color fore)
        {
            Text = text; Fill = fill; Border = border; Fore = fore;
            RecalcWidth();
            Invalidate();
        }

        private void RecalcWidth()
        {
            Size ts = TextRenderer.MeasureText(Text, Font);
            Width = ts.Width + (ShowDot ? 30 : 18);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush pb = new SolidBrush(Parent != null ? Parent.BackColor : Theme.Card)) g.FillRectangle(pb, ClientRectangle);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Ui.FillRound(g, r, r.Height / 2f, Fill);
            using (GraphicsPath gp = Ui.Round(r, r.Height / 2f))
            using (Pen p = new Pen(Border, 1f)) g.DrawPath(p, gp);
            int tx = 14;
            if (ShowDot)
            {
                using (SolidBrush db = new SolidBrush(Fore)) g.FillEllipse(db, 10, (Height - 6) / 2f, 6, 6);
                tx = 22;
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(tx, 0, Width - tx - 6, Height), Fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // ================================================================
    //  主窗口
    // ================================================================
    internal sealed class MainForm : Form
    {
        public readonly HostsStore Store;
        public readonly AppState App;

        private Panel header, navPanel, navCard, statusBar, contentHost, banner;

        private Label lblSub, lblStatus, lblStatusRight, lblVersion;
        private Chip chipAdmin, chipDirty, chipReadOnly;
        private Bitmap appIcon;
        private NavItem[] navs;
        private PageBase[] pages;
        private int currentIndex = -1;

        public PageEntries PEntries;
        public PageProfiles PProfiles;
        public PageRaw PRaw;
        public PageDiagnostics PDiag;
        public PageNet PNet;
        public PageWireless PWireless;
        public PageIp PIp;
        public PageBackups PBackups;
        public PageSettings PSettings;

        public int CurrentIndex { get { return currentIndex; } }

        public MainForm(HostsStore store)
        {
            Store = store;
            App = new AppState(store);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            try
            {
                using (Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                {
                    if (ic != null)
                    {
                        using (Icon big = new Icon(ic, new Size(64, 64))) appIcon = big.ToBitmap();
                    }
                }
            }
            catch { appIcon = null; }

            Text = "网络管家";
            ClientSize = new Size(1200, 780);
            MinimumSize = new Size(1060, 680);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Bg;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            DoubleBuffered = true;

            BuildHeader();
            BuildNav();
            BuildStatusBar();

            contentHost = new Panel();
            contentHost.Dock = DockStyle.Fill;
            contentHost.BackColor = Theme.Bg;
            contentHost.Padding = new Padding(18, 10, 18, 12);   // 页面左右留白 18

            // 注意 Dock 顺序：先加 Fill，再依次加 Left/Bottom/Top（后加的先占边）
            Controls.Add(contentHost);
            Controls.Add(navPanel);
            Controls.Add(statusBar);
            Controls.Add(header);

            PEntries = new PageEntries(App);
            PProfiles = new PageProfiles(App);
            PRaw = new PageRaw(App);
            PDiag = new PageDiagnostics(App);
            PNet = new PageNet(App);
            PWireless = new PageWireless(App);
            PIp = new PageIp(App);
            PBackups = new PageBackups(App);
            PSettings = new PageSettings(App);
            pages = new PageBase[] { PEntries, PProfiles, PRaw, PDiag, PNet, PWireless, PIp, PBackups, PSettings };
            foreach (PageBase p in pages) { p.Visible = false; contentHost.Controls.Add(p); }

            App.DocumentChanged += delegate { UpdateHeaderState(); UpdateStatusRight(); PEntries.RefreshView(); };
            App.HostsSaved += delegate { UpdateHeaderState(); UpdateStatusRight(); };
            App.SettingsChanged += delegate { UpdateHeaderState(); PEntries.RefreshView(); };

            Resize += delegate { LayoutHeaderChips(); };
            KeyDown += OnMainKeyDown;
            FormClosing += OnMainClosing;

            Navigate(0);
            UpdateHeaderState();
            UpdateStatusRight();
            SetStatus("就绪：已载入 hosts，共 " + App.Doc.Entries.Count + " 条记录", Theme.TextSub);
        }

        // ---------------- 顶部标题栏 ----------------
        private void BuildHeader()
        {
            header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 72;   // 统一页头高度（八模块一致）
            header.BackColor = Theme.Bg;
            header.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (appIcon != null) e.Graphics.DrawImage(appIcon, new Rectangle(20, 15, 34, 34));
                using (Pen p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
            };

            Label lblTitle = new Label();
            lblTitle.Text = "网络管家";
            lblTitle.Font = Theme.F(15F, FontStyle.Bold);
            lblTitle.ForeColor = Theme.TextMain;
            lblTitle.BackColor = Theme.Bg;
            lblTitle.AutoSize = true;
            lblTitle.Location = new Point(66, 10);
            header.Controls.Add(lblTitle);

            lblSub = new Label();
            lblSub.Font = Theme.F(9F, FontStyle.Regular);   // 副标题统一 9F 灰字
            lblSub.ForeColor = Theme.TextSub;
            lblSub.BackColor = Theme.Bg;
            lblSub.AutoSize = false;
            lblSub.UseMnemonic = false;
            lblSub.SetBounds(68, 40, 640, 20);
            header.Controls.Add(lblSub);

            chipAdmin = new Chip("管理员权限", Theme.OkSoft, Theme.OkBorder, Theme.Ok);
            chipDirty = new Chip("有未保存的更改", Theme.WarnSoft, Theme.WarnBorder, Theme.Warn);
            chipReadOnly = new Chip("hosts 只读", Theme.DangerSoft, Theme.DangerBorder, Theme.Danger);
            header.Controls.Add(chipAdmin);
            header.Controls.Add(chipDirty);
            header.Controls.Add(chipReadOnly);

            if (!Store.IsAdmin)
            {
                banner = new Panel();
                banner.Height = 44;
                banner.BackColor = Theme.WarnSoft;
                banner.Paint += delegate(object s, PaintEventArgs e)
                {
                    using (Pen p = new Pen(Theme.WarnBorder)) e.Graphics.DrawLine(p, 0, 0, banner.Width, 0);
                };
                Label bl = new Label();
                bl.Text = "当前未以管理员身份运行：可以查看 hosts，但保存修改需要管理员权限。";
                bl.Font = Theme.FBody;
                bl.ForeColor = Theme.Warn;
                bl.BackColor = Theme.WarnSoft;
                bl.AutoSize = true;
                bl.Location = new Point(24, 12);
                banner.Controls.Add(bl);
                FlatButton btn = new FlatButton("以管理员身份重启", ButtonKind.Primary, IconKind.Shield, 156, 30);
                btn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btn.Location = new Point(banner.Width - 176, 7);
                btn.Click += delegate { RestartAsAdmin(); };
                banner.Controls.Add(btn);
                banner.Visible = false;
                header.Controls.Add(banner);
            }
            LayoutHeaderChips();
        }

        private void LayoutHeaderChips()
        {
            int right = header.Width - 22;
            chipAdmin.Set(Store.IsAdmin ? "管理员权限" : "普通权限 · 只读", Store.IsAdmin ? Theme.OkSoft : Theme.WarnSoft,
                Store.IsAdmin ? Theme.OkBorder : Theme.WarnBorder, Store.IsAdmin ? Theme.Ok : Theme.Warn);
            chipAdmin.Location = new Point(right - chipAdmin.Width, 34);
            right -= chipAdmin.Width + 8;
            if (App.HostsReadOnly)
            {
                chipReadOnly.Visible = true;
                chipReadOnly.Location = new Point(right - chipReadOnly.Width, 34);
                right -= chipReadOnly.Width + 8;
            }
            else chipReadOnly.Visible = false;
            if (App.Dirty)
            {
                chipDirty.Visible = true;
                chipDirty.Location = new Point(right - chipDirty.Width, 34);
                right -= chipDirty.Width + 8;
            }
            else chipDirty.Visible = false;
            lblSub.Width = Math.Max(200, right - 82 - 12);

            if (banner != null)
            {
                banner.Location = new Point(0, 72);
                banner.Width = header.Width;
                banner.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                banner.Visible = true;
                if (header.Height != 72 + 44)
                {
                    header.Height = 72 + 44;
                    banner.BringToFront();
                }
            }
        }

        private void UpdateHeaderState()
        {
            int total = App.Doc.Entries.Count;
            int enabled = App.Doc.EnabledCount;
            string mod = App.HostsModified == DateTime.MinValue ? "未知" : App.HostsModified.ToString("yyyy-MM-dd HH:mm");
            lblSub.Text = string.Format("NetPilot   ·   hosts · 网卡IP/DNS · Wi-Fi/蓝牙 一站式管理  ·  {0} 条记录（{1} 条启用）  ·  hosts 修改于 {2}",
                total, enabled, mod);
            LayoutHeaderChips();
            header.Invalidate();
        }

        // ---------------- 左侧导航 ----------------
        private void BuildNav()
        {
            navPanel = new Panel();
            navPanel.Dock = DockStyle.Left;
            navPanel.Width = 176;                       // 18 页边距 + 150 卡片 + 8 与正文的间隙
            navPanel.BackColor = Theme.Bg;
            navPanel.Padding = new Padding(18, 10, 8, 12);

            // 子导航整块收进一张白卡片
            navCard = new Panel();
            navCard.Dock = DockStyle.Fill;
            navCard.BackColor = Theme.Card;
            navCard.Padding = new Padding(1, 1, 1, 1);
            Ui.Card(navCard);
            navPanel.Controls.Add(navCard);

            Label cap1 = NavCaption("HOSTS 管理", 16);
            Label cap2 = NavCaption("网络与设备", 182);
            Label cap3 = NavCaption("系统", 442);
            navCard.Controls.Add(cap1);
            navCard.Controls.Add(cap2);
            navCard.Controls.Add(cap3);

            navs = new NavItem[9];
            AddNav(0, "条目管理", IconKind.List, 38);
            AddNav(1, "方案与模板", IconKind.Layers, 38 + 46);
            AddNav(2, "原始文本", IconKind.Document, 38 + 46 * 2);
            AddNav(3, "诊断检测", IconKind.Pulse, 204);
            AddNav(4, "网络配置", IconKind.Wifi, 250);
            AddNav(5, "无线与蓝牙", IconKind.Bluetooth, 296);
            AddNav(6, "IP 管理", IconKind.Globe, 342);
            AddNav(7, "备份与还原", IconKind.Clock, 388);
            AddNav(8, "设置", IconKind.Gear, 464);

            lblVersion = new Label();
            lblVersion.Text = "NetPilot  ·  网络管家";
            lblVersion.Font = Theme.FSmall;
            lblVersion.ForeColor = Theme.TextMuted;
            lblVersion.AutoSize = true;
            lblVersion.BackColor = Theme.Card;
            lblVersion.Location = new Point(14, 8);
            navCard.Controls.Add(lblVersion);

            FlatButton openData = new FlatButton("打开数据目录", ButtonKind.Link, IconKind.Folder, 120, 26);
            openData.Font = Theme.FSmall;
            openData.IconSize = 13;
            openData.Location = new Point(8, 8);
            openData.Click += delegate
            {
                try { Process.Start("explorer.exe", "\"" + Store.DataDir + "\""); } catch { }
            };
            navCard.Controls.Add(openData);

            // 卡片尺寸变化时，导航项宽度跟着卡片走，底部两个元素始终贴底
            EventHandler layout = delegate
            {
                if (navs == null || lblVersion == null) return;   // 构建过程中的早期布局直接跳过
                int w = Math.Max(60, navCard.Width - 2);
                for (int i = 0; i < navs.Length; i++)
                    if (navs[i] != null) navs[i].SetBounds(1, navs[i].Top, w, navs[i].Height);
                openData.Location = new Point(1 + (w - openData.Width) / 2, Math.Max(0, navCard.Height - 62));
                lblVersion.Location = new Point(14, Math.Max(0, navCard.Height - 30));
            };
            navCard.Resize += layout;
            layout(null, EventArgs.Empty);
        }

        private Label NavCaption(string text, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.FSmallBold;
            l.ForeColor = Theme.TextMuted;
            l.BackColor = Theme.Card;
            l.AutoSize = true;
            l.Location = new Point(14, y);
            return l;
        }

        private void AddNav(int index, string text, IconKind icon, int y)
        {
            NavItem it = new NavItem(text, icon);
            it.SetBounds(1, y, 148, 42);
            it.SelectedChanged += delegate { Navigate(index); };
            navCard.Controls.Add(it);
            navs[index] = it;
        }

        // ---------------- 底部状态栏 ----------------
        private void BuildStatusBar()
        {
            statusBar = new Panel();
            statusBar.Dock = DockStyle.Bottom;
            statusBar.Height = 30;
            statusBar.BackColor = Theme.Card;
            statusBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, statusBar.Width, 0);
            };

            lblStatus = new Label();
            lblStatus.Font = Theme.FSmall;
            lblStatus.ForeColor = Theme.TextSub;
            lblStatus.BackColor = Theme.Card;
            lblStatus.AutoSize = false;
            lblStatus.UseMnemonic = false;
            lblStatus.SetBounds(32, 0, 600, 30);
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            statusBar.Controls.Add(lblStatus);

            lblStatusRight = new Label();
            lblStatusRight.Font = Theme.FSmall;
            lblStatusRight.ForeColor = Theme.TextMuted;
            lblStatusRight.BackColor = Theme.Card;
            lblStatusRight.AutoSize = false;
            lblStatusRight.TextAlign = ContentAlignment.MiddleRight;
            lblStatusRight.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            lblStatusRight.SetBounds(statusBar.Width - 540, 0, 520, 30);
            statusBar.Controls.Add(lblStatusRight);

            statusBar.Resize += delegate
            {
                lblStatus.Width = Math.Max(200, statusBar.Width - 560);
                lblStatusRight.Location = new Point(statusBar.Width - 540, 0);
            };
        }

        public void SetStatus(string msg, Color color)
        {
            lblStatus.Text = "●  " + msg;
            lblStatus.ForeColor = color.IsEmpty ? Theme.TextSub : color;
        }

        private void UpdateStatusRight()
        {
            int backups = 0;
            try { if (Directory.Exists(Store.BackupDir)) backups = Directory.GetFiles(Store.BackupDir, "hosts_*.bak").Length; } catch { }
            lblStatusRight.Text = "hosts 备份 " + backups + " 份 · 数据目录 " + Store.DataDir;
        }

        // ---------------- 页面切换 ----------------
        public void Navigate(int index)
        {
            if (index < 0 || index >= pages.Length) return;
            if (index == currentIndex) return;

            // 若正在离开原始文本页且有未应用的文本，先询问
            if (currentIndex >= 0)
            {
                PageRaw raw = pages[currentIndex] as PageRaw;
                if (raw != null && raw.IsTextDirty)
                {
                    int choice = RawLeaveDialog.Show(this);
                    if (choice == 0) { SyncNav(); return; }          // 取消
                    if (choice == 2)                                 // 应用并离开
                    {
                        if (!raw.ApplyText()) { SyncNav(); return; } // 解析失败则留在当前页
                    }
                    raw.DiscardTextDirty();
                }
                pages[currentIndex].Visible = false;
            }
            currentIndex = index;
            pages[index].Visible = true;
            pages[index].BringToFront();
            for (int i = 0; i < navs.Length; i++) SetNavSilently(navs[i], i == index);
            pages[index].OnActivated();
        }

        private void SetNavSilently(NavItem it, bool sel)
        {
            it.SetSelectedSilently(sel);
        }

        private void SyncNav()
        {
            for (int i = 0; i < navs.Length; i++) SetNavSilently(navs[i], i == currentIndex);
        }

        // ---------------- 全局按键 ----------------
        private void OnMainKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.S)
            {
                PEntries.TrySave();
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.F5)
            {
                PEntries.ReloadFromDisk(true);
                e.Handled = true;
            }
        }

        private void OnMainClosing(object sender, FormClosingEventArgs e)
        {
            bool rawDirty = PRaw.IsTextDirty;
            if (!App.Dirty && !rawDirty) return;
            string msg = App.Dirty
                ? "hosts 还有未保存的更改，退出后将丢弃这些修改。"
                : "“原始文本”里有尚未应用的改动，退出后将丢弃。";
            bool ok = ConfirmDialog.Show(this, "退出确认", "确定要退出吗？", msg + "\n\n如果还想保留修改，请先返回点击「保存到 hosts」。", "放弃更改并退出", true);
            if (!ok) e.Cancel = true;
        }

        private void RestartAsAdmin()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.Arguments = "";   // 融合改造：由外壳启动，不带 NetPilot 自己的调试参数
                Process.Start(psi);
                Close();
            }
            catch (Exception ex)
            {
                ConfirmDialog.Alert(this, "提权失败", "未能以管理员身份启动：" + ex.Message + "\n请右键程序图标，选择「以管理员身份运行」。", true);
            }
        }

        // ---------------- 供自动化/测试使用 ----------------
        public void ShowPage(int index)
        {
            Navigate(index);
        }
    }

    // ================================================================
    //  离开“原始文本”页时的三选一提示
    // ================================================================
    internal sealed class RawLeaveDialog : Form
    {
        private int choice = 0;   // 0 取消 dismiss 1 丢弃 2 应用
        private readonly Rectangle badgeRect;

        public static new int Show(IWin32Window owner)
        {
            using (RawLeaveDialog d = new RawLeaveDialog())
            {
                d.ShowDialog(owner);
                return d.choice;
            }
        }

        private RawLeaveDialog()
        {
            Text = "原始文本尚未应用";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.Card;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            const int padX = 28;
            const int badgeSize = 44;
            int W = 520;
            int textX = padX + badgeSize + 16;
            int textW = W - textX - padX;
            string heading = "原始文本尚未应用到条目列表";
            string message = "你在“原始文本”里修改了 hosts 内容，但还没有点「应用到列表」或「保存到 hosts」。\n离开此页前要如何处理这些文本？";
            Font headFont = Theme.F(12.5F, FontStyle.Bold);
            Size hs = TextRenderer.MeasureText(heading, headFont, new Size(textW, 800),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            Size ms = TextRenderer.MeasureText(message, Theme.FBody, new Size(textW, 1600),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int headH = Math.Max(26, hs.Height + 2);
            int badgeTop = 24;
            int headTop = badgeTop + Math.Max(0, (badgeSize - headH) / 2);
            int msgTop = badgeTop + Math.Max(badgeSize, headH) + 16;
            int msgH = Math.Max(22, ms.Height + 4);
            const int footerH = 64;
            ClientSize = new Size(W, msgTop + msgH + 26 + footerH);
            badgeRect = new Rectangle(padX, badgeTop, badgeSize, badgeSize);
            Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                RectangleF rf = new RectangleF(badgeRect.X + 0.5f, badgeRect.Y + 0.5f, badgeRect.Width - 1f, badgeRect.Height - 1f);
                Ui.FillRound(g, rf, 10f, Theme.WarnSoft);
                Ui.DrawRound(g, rf, 10f, Theme.WarnBorder, 1f);
                IconDraw.Draw(g, IconKind.Warning, new RectangleF(badgeRect.X + 11, badgeRect.Y + 11, 22, 22), Theme.Warn, 1.8f);
            };

            Controls.Add(Dlg.Text(heading, textX, headTop, textW, headH, Theme.TextMain, headFont));
            Controls.Add(Dlg.Text(message, textX, msgTop, textW, msgH, Theme.TextSub, Theme.FBody));

            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = footerH;
            footer.BackColor = Theme.Card;
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line)) e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            Controls.Add(footer);

            FlatButton apply = new FlatButton("应用并离开", ButtonKind.Primary, IconKind.Check, 136, 36);
            apply.Location = new Point(W - padX - 136, 14);
            apply.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            apply.Click += delegate { choice = 2; DialogResult = DialogResult.OK; Close(); };
            FlatButton discard = new FlatButton("丢弃并离开", ButtonKind.SoftDanger, IconKind.Trash, 128, 36);
            discard.Location = new Point(W - padX - 136 - 10 - 128, 14);
            discard.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            discard.Click += delegate { choice = 1; DialogResult = DialogResult.OK; Close(); };
            FlatButton cancel = new FlatButton("取消", ButtonKind.Secondary, IconKind.None, 88, 36);
            cancel.Location = new Point(W - padX - 136 - 10 - 128 - 10 - 88, 14);
            cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            footer.Controls.Add(cancel);
            footer.Controls.Add(discard);
            footer.Controls.Add(apply);
            CancelButton = cancel;
        }
    }
}
