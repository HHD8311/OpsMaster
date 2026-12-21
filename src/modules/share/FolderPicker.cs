using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace ShareManager
{
    class DriveItem
    {
        public string Root = "";
        public string Letter = "";
        public string Title = "";
        public string Sub = "";
        public bool Ready = true;
        public override string ToString() { return Root; }
    }

    // 自绘的文件夹选择器：左侧直接点磁盘，右侧浏览子文件夹
    class FolderPickForm : Form
    {
        public string SelectedPath = "";

        TextBox txtPath;
        FlatButton btnUp, btnNew, btnOk, btnCancel;
        ListBox lstDrives, lstFolders;
        Label lblHint;
        string current = "";
        bool syncDrive;

        Font fTitle = new Font("Microsoft YaHei", 9.5F, FontStyle.Bold);
        Font fSmall = new Font("Microsoft YaHei", 8F);
        Font fList = new Font("Microsoft YaHei", 9F);

        const int W = 700;
        const int ListTop = 68;
        const int ListH = 346;
        const int LeftW = 228;

        public FolderPickForm(string startPath)
        {
            Text = "选择要共享的文件夹";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(W, 480);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            KeyPreview = true;
            Ui.AttachForm(this);

            // ── 顶部：位置 + 上一级 ──
            Label lLoc = new Label();
            lLoc.Text = "位置";
            lLoc.AutoSize = true;
            lLoc.ForeColor = Theme.TextSub;
            lLoc.Font = new Font("Microsoft YaHei", 8.5F);
            lLoc.Location = new Point(22, 22);

            txtPath = new TextBox();
            txtPath.BorderStyle = BorderStyle.FixedSingle;
            txtPath.Font = new Font("Microsoft YaHei", 9.5F);
            txtPath.SetBounds(62, 15, 478, 28);
            txtPath.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    Navigate(txtPath.Text);
                }
            };

            btnUp = new FlatButton();
            btnUp.Text = "上一级";
            btnUp.SetBounds(W - 20 - 92, 14, 92, 30);
            btnUp.Click += delegate { GoUp(); };

            // ── 说明文字 ──
            Label lCap1 = new Label();
            lCap1.Text = "磁盘";
            lCap1.AutoSize = true;
            lCap1.ForeColor = Theme.TextSub;
            lCap1.Font = fSmall;
            lCap1.Location = new Point(22, 50);

            Label lCap2 = new Label();
            lCap2.Text = "子文件夹（双击进入，直接确定 = 选择当前文件夹）";
            lCap2.AutoSize = true;
            lCap2.ForeColor = Theme.TextSub;
            lCap2.Font = fSmall;
            lCap2.Location = new Point(LeftW + 36, 50);

            // ── 左侧：磁盘列表 ──
            lstDrives = new ListBox();
            lstDrives.BorderStyle = BorderStyle.None;
            lstDrives.DrawMode = DrawMode.OwnerDrawFixed;
            lstDrives.ItemHeight = 46;
            lstDrives.IntegralHeight = false;
            lstDrives.Font = fList;
            lstDrives.BackColor = Theme.Card;
            lstDrives.SelectedIndexChanged += delegate { OnDriveSelected(); };
            lstDrives.DrawItem += DrawDriveItem;

            Panel box1 = MakeBox(lstDrives);
            box1.SetBounds(20, ListTop, LeftW, ListH);

            // ── 右侧：子文件夹列表 ──
            lstFolders = new ListBox();
            lstFolders.BorderStyle = BorderStyle.None;
            lstFolders.DrawMode = DrawMode.OwnerDrawFixed;
            lstFolders.ItemHeight = 30;
            lstFolders.IntegralHeight = false;
            lstFolders.Sorted = true;
            lstFolders.Font = fList;
            lstFolders.BackColor = Theme.Card;
            lstFolders.DrawItem += DrawFolderItem;
            lstFolders.DoubleClick += delegate { EnterSelectedFolder(); };

            Panel box2 = MakeBox(lstFolders);
            box2.SetBounds(LeftW + 36, ListTop, W - 20 - (LeftW + 36), ListH);

            lblHint = new Label();
            lblHint.Dock = DockStyle.Fill;
            lblHint.TextAlign = ContentAlignment.MiddleCenter;
            lblHint.BackColor = Theme.Card;
            lblHint.ForeColor = Theme.TextSub;
            lblHint.Font = new Font("Microsoft YaHei", 9F);
            lblHint.Visible = false;
            lblHint.Text = "此文件夹下没有子文件夹";
            box2.Controls.Add(lblHint);

            // ── 底部按钮 ──
            btnNew = new FlatButton();
            btnNew.Text = "新建文件夹";
            btnNew.SetBounds(20, 428, 112, 34);
            btnNew.Click += delegate { NewFolder(); };

            btnOk = new FlatButton();
            btnOk.Text = "确定";
            btnOk.SetBounds(W - 20 - 100, 428, 100, 34);
            btnOk.Fill = Theme.Primary;
            btnOk.Border = Theme.Primary;
            btnOk.TextColor = Color.White;
            btnOk.Click += delegate
            {
                if (IsRootPath(current))
                {
                    UiMsg.Show(this, "不能直接共享整个磁盘根目录。\r\n\r\n请先在右侧双击某个文件夹进入（例如 D:\\共享资料），选好要共享的具体文件夹后再点「确定」。",
                        "请选择具体文件夹", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                SelectedPath = current;
                DialogResult = DialogResult.OK;
                Close();
            };

            btnCancel = new FlatButton();
            btnCancel.Text = "取消";
            btnCancel.SetBounds(W - 20 - 100 - 10 - 84, 428, 84, 34);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(lLoc);
            Controls.Add(txtPath);
            Controls.Add(btnUp);
            Controls.Add(lCap1);
            Controls.Add(lCap2);
            Controls.Add(box1);
            Controls.Add(box2);
            Controls.Add(btnNew);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);

            LoadDrives();

            // 初始路径：传进来的 → 依次往上找存在的父目录 → 用户目录 → 第一个可用磁盘
            string init = (startPath ?? "").Trim().Trim('"');
            string found = null;
            try
            {
                if (init.Length > 0)
                {
                    string p = init;
                    for (int i = 0; i < 12 && p.Length > 3; i++)
                    {
                        if (Directory.Exists(p)) { found = p; break; }
                        try { DirectoryInfo di = new DirectoryInfo(p); if (di.Parent == null) break; p = di.Parent.FullName; }
                        catch { break; }
                    }
                    if (found == null && Directory.Exists(p)) found = p;
                }
            }
            catch { found = null; }
            if (found == null)
            {
                try { found = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } catch { }
            }
            if (found == null || !Directory.Exists(found)) found = FirstReadyRoot();
            if (found != null) Navigate(found);
        }

        static string FirstReadyRoot()
        {
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try { if (d.DriveType == DriveType.Fixed && d.IsReady) return d.RootDirectory.FullName; }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        Panel MakeBox(Control inner)
        {
            Panel p = new Panel();
            p.BackColor = Theme.Card;
            p.Padding = new Padding(1);
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
            inner.Dock = DockStyle.Fill;
            p.Controls.Add(inner);
            return p;
        }

        // ─────────────── 磁盘列表 ───────────────

        void LoadDrives()
        {
            lstDrives.BeginUpdate();
            lstDrives.Items.Clear();
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    DriveItem it = new DriveItem();
                    try
                    {
                        it.Root = d.RootDirectory.FullName;
                        it.Letter = d.Name.TrimEnd('\\');
                        it.Ready = d.IsReady;
                        string type = "本地磁盘";
                        if (d.DriveType == DriveType.Removable) type = "可移动磁盘";
                        else if (d.DriveType == DriveType.Network) type = "网络驱动器";
                        else if (d.DriveType == DriveType.CDRom) type = "光驱";
                        else if (d.DriveType == DriveType.Ram) type = "内存盘";
                        string label = "";
                        if (it.Ready) { try { label = d.VolumeLabel; } catch { label = ""; } }
                        if (string.IsNullOrEmpty(label)) label = type;
                        it.Title = it.Letter + "  " + label;
                        if (it.Ready)
                            it.Sub = "可用 " + SizeText(d.AvailableFreeSpace) + " / " + SizeText(d.TotalSize);
                        else
                            it.Sub = d.DriveType == DriveType.CDRom ? "未就绪（请放入光盘）" : "未就绪";
                    }
                    catch
                    {
                        it.Ready = false;
                        it.Sub = "未就绪";
                    }
                    if (it.Root.Length > 0) lstDrives.Items.Add(it);
                }
            }
            catch { }
            lstDrives.EndUpdate();
        }

        static string SizeText(long bytes)
        {
            if (bytes <= 0) return "0 GB";
            double gb = bytes / 1073741824.0;
            if (gb >= 1) return gb.ToString("0.#") + " GB";
            double mb = bytes / 1048576.0;
            return mb.ToString("0") + " MB";
        }

        void DrawDriveItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstDrives.Items.Count) return;
            DriveItem d = (DriveItem)lstDrives.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Graphics g = e.Graphics;

            using (SolidBrush bg = new SolidBrush(sel ? Theme.SoftFill : Theme.Card)) g.FillRectangle(bg, e.Bounds);
            if (sel)
            {
                using (SolidBrush bar = new SolidBrush(Theme.Primary))
                    g.FillRectangle(bar, e.Bounds.X, e.Bounds.Y + 7, 3, e.Bounds.Height - 14);
            }

            Rectangle badge = new Rectangle(e.Bounds.X + 14, e.Bounds.Y + (e.Bounds.Height - 24) / 2, 40, 24);
            using (SolidBrush fb = new SolidBrush(sel ? Theme.Primary : Theme.CardAlt)) g.FillRectangle(fb, badge);
            using (Pen pen = new Pen(sel ? Theme.Primary : Theme.Line)) g.DrawRectangle(pen, badge.X, badge.Y, badge.Width - 1, badge.Height - 1);
            TextRenderer.DrawText(g, d.Letter, fTitle, badge, sel ? Color.White : (d.Ready ? Theme.TextMain : Theme.TextSub),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            int tx = badge.Right + 10;
            int tw = e.Bounds.Right - tx - 6;
            if (tw < 10) tw = 10;
            Rectangle r1 = new Rectangle(tx, e.Bounds.Y + 5, tw, 20);
            Rectangle r2 = new Rectangle(tx, e.Bounds.Y + 24, tw, 18);
            TextRenderer.DrawText(g, d.Title, fTitle, r1, sel ? Theme.Primary : (d.Ready ? Theme.TextMain : Theme.TextSub),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, d.Sub, fSmall, r2, sel ? Theme.TextMain : Theme.TextSub,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        void OnDriveSelected()
        {
            if (syncDrive) return;
            if (lstDrives.SelectedIndex < 0) return;
            DriveItem d = lstDrives.Items[lstDrives.SelectedIndex] as DriveItem;
            if (d == null) return;
            if (!d.Ready) { SyncDriveSelection(); return; }
            if (string.Equals(d.Root, current, StringComparison.OrdinalIgnoreCase)) return;
            Navigate(d.Root);
        }

        void SyncDriveSelection()
        {
            string root = null;
            try { root = Path.GetPathRoot(current); } catch { }
            syncDrive = true;
            try
            {
                if (root == null) { lstDrives.ClearSelected(); return; }
                int idx = -1;
                for (int i = 0; i < lstDrives.Items.Count; i++)
                {
                    DriveItem d = (DriveItem)lstDrives.Items[i];
                    if (string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                }
                if (idx >= 0) lstDrives.SelectedIndex = idx; else lstDrives.ClearSelected();
            }
            finally { syncDrive = false; }
        }

        // ─────────────── 子文件夹列表 ───────────────

        static void DrawFolderIcon(Graphics g, int x, int y, bool selected)
        {
            Color body = selected ? Color.FromArgb(196, 213, 250) : Color.FromArgb(222, 233, 253);
            Color tab = selected ? Color.FromArgb(160, 190, 248) : Color.FromArgb(198, 215, 250);
            Color edge = Color.FromArgb(96, 140, 232);
            using (SolidBrush b = new SolidBrush(tab)) g.FillRectangle(b, x, y, 9, 5);
            using (SolidBrush b = new SolidBrush(body)) g.FillRectangle(b, x, y + 4, 20, 13);
            using (Pen p = new Pen(edge))
            {
                g.DrawRectangle(p, x, y, 9, 5);
                g.DrawRectangle(p, x, y + 4, 20, 13);
            }
        }

        void DrawFolderItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= lstFolders.Items.Count) return;
            string name = lstFolders.Items[e.Index].ToString();
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Graphics g = e.Graphics;
            using (SolidBrush bg = new SolidBrush(sel ? Theme.SoftFill : Theme.Card)) g.FillRectangle(bg, e.Bounds);
            DrawFolderIcon(g, e.Bounds.X + 10, e.Bounds.Y + (e.Bounds.Height - 17) / 2, sel);
            Rectangle tr = new Rectangle(e.Bounds.X + 38, e.Bounds.Y, e.Bounds.Width - 44, e.Bounds.Height);
            TextRenderer.DrawText(g, name, fList, tr, sel ? Theme.Primary : Theme.TextMain,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }

        void EnterSelectedFolder()
        {
            if (lstFolders.SelectedItem == null) return;
            string name = lstFolders.SelectedItem.ToString();
            string p = Path.Combine(current, name);
            if (Directory.Exists(p)) Navigate(p);
        }

        void NewFolder()
        {
            if (current.Length == 0) return;
            string baseName = "新建文件夹";
            string name = baseName;
            int i = 2;
            while (Directory.Exists(Path.Combine(current, name)))
            {
                name = baseName + " (" + i + ")";
                i++;
            }
            try
            {
                Directory.CreateDirectory(Path.Combine(current, name));
                RefreshFolders();
                lstFolders.SelectedItem = name;
            }
            catch (Exception ex)
            {
                UiMsg.Show(this, "新建文件夹失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ─────────────── 导航 ───────────────

        static string Normalize(string raw)
        {
            string p = (raw ?? "").Trim().Trim('"');
            if (p.Length == 0) return "";
            if (p.Length == 2 && p[1] == ':') p += "\\";
            try { p = Path.GetFullPath(p); } catch { return ""; }
            if (p.Length > 3) p = p.TrimEnd('\\');
            return p;
        }

        // 磁盘根目录（C:\、D:\ 这类）不能直接作为共享文件夹
        public static bool IsRootPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return true;
            try
            {
                string root = Path.GetPathRoot(p);
                if (string.IsNullOrEmpty(root)) return true;
                return string.Equals(p.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            }
            catch { return true; }
        }

        void Navigate(string path)
        {
            string p = Normalize(path);
            if (p.Length == 0 || !Directory.Exists(p))
            {
                UiMsg.Show(this, "文件夹不存在或无法访问：\r\n" + (path ?? "").Trim(), "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                txtPath.Text = current;
                return;
            }
            current = p;
            txtPath.Text = current;
            SyncDriveSelection();
            RefreshFolders();
            UpdateUp();
        }

        void RefreshFolders()
        {
            lstFolders.BeginUpdate();
            lstFolders.Items.Clear();
            string err = null;
            try
            {
                foreach (string d in Directory.GetDirectories(current))
                {
                    try
                    {
                        FileAttributes a = File.GetAttributes(d);
                        if ((a & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    }
                    catch { continue; }
                    lstFolders.Items.Add(Path.GetFileName(d));
                }
            }
            catch (UnauthorizedAccessException) { err = "没有权限查看此文件夹的内容"; }
            catch (Exception) { err = "无法读取此文件夹的内容"; }
            lstFolders.EndUpdate();
            lstFolders.ClearSelected();

            if (lstFolders.Items.Count == 0)
            {
                lblHint.Text = err != null ? err : "此文件夹下没有子文件夹（点「确定」即可选择当前文件夹）";
                lblHint.Visible = true;
                lblHint.BringToFront();
            }
            else
            {
                lblHint.Visible = false;
            }
        }

        void UpdateUp()
        {
            bool can = false;
            try
            {
                DirectoryInfo di = new DirectoryInfo(current);
                can = di.Parent != null;
            }
            catch { can = false; }
            btnUp.Enabled = can;
        }

        void GoUp()
        {
            try
            {
                DirectoryInfo di = new DirectoryInfo(current);
                if (di.Parent != null) Navigate(di.Parent.FullName);
            }
            catch { }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Back && !txtPath.Focused)
            {
                e.Handled = true;
                GoUp();
            }
        }
    }
}
