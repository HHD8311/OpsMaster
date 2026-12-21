using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  备份与还原页：自动/手动备份、差异对比、还原、恢复默认 hosts
    // ================================================================
    internal sealed class PageBackups : PageBase
    {
        private const int COL_TIME = 0, COL_NOTE = 1, COL_COUNT = 2, COL_SIZE = 3, COL_FILE = 4;

        private Panel toolbar, cardWrap, card;
        private FlatButton btnBackupNow, btnRestoreDefault, btnRestore, btnDiff, btnView, btnDelete, btnOpenDir;
        private Label lblInfo, lblEmpty;
        private BufferedGrid grid;
        private List<BackupInfo> backups = new List<BackupInfo>();
        private string selectedPath = null;

        public PageBackups(AppState state) : base(state)
        {
            BuildToolbar();
            BuildCard();
            Controls.Add(cardWrap);
            Controls.Add(toolbar);
            app.HostsSaved += delegate { ReloadList(); };
            ReloadList();
        }

        private void BuildToolbar()
        {
            toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 96;
            toolbar.BackColor = Theme.Card;
            Ui.Card(toolbar);
            toolbar.Resize += delegate { LayoutToolbar(); };

            btnBackupNow = new FlatButton("立即备份", ButtonKind.Primary, IconKind.Save, 122, 32);
            btnBackupNow.Location = new Point(14, 11);
            btnBackupNow.Click += delegate { BackupNow(); };
            toolbar.Controls.Add(btnBackupNow);

            btnRestoreDefault = new FlatButton("恢复 Windows 默认 hosts", ButtonKind.SoftDanger, IconKind.Restore, 212, 32);
            btnRestoreDefault.Location = new Point(146, 11);
            btnRestoreDefault.Click += delegate { RestoreDefault(); };
            toolbar.Controls.Add(btnRestoreDefault);

            lblInfo = new Label();
            lblInfo.Font = Theme.FSmall;
            lblInfo.ForeColor = Theme.TextSub;
            lblInfo.BackColor = Theme.Card;
            lblInfo.AutoSize = false;
            lblInfo.TextAlign = ContentAlignment.MiddleRight;
            lblInfo.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            lblInfo.SetBounds(600, 11, 300, 32);
            toolbar.Controls.Add(lblInfo);

            btnRestore = new FlatButton("还原所选", ButtonKind.Secondary, IconKind.Undo, 120, 32);
            btnRestore.Location = new Point(14, 53);
            btnRestore.Click += delegate { RestoreSelected(); };
            toolbar.Controls.Add(btnRestore);

            btnDiff = new FlatButton("与当前对比", ButtonKind.Secondary, IconKind.Document, 128, 32);
            btnDiff.Location = new Point(144, 53);
            btnDiff.Click += delegate { DiffSelected(); };
            toolbar.Controls.Add(btnDiff);

            btnView = new FlatButton("查看内容", ButtonKind.Secondary, IconKind.Search, 112, 32);
            btnView.Location = new Point(282, 53);
            btnView.Click += delegate { ViewSelected(); };
            toolbar.Controls.Add(btnView);

            btnDelete = new FlatButton("删除所选", ButtonKind.SoftDanger, IconKind.Trash, 112, 32);
            btnDelete.Location = new Point(404, 53);
            btnDelete.Click += delegate { DeleteSelected(); };
            toolbar.Controls.Add(btnDelete);

            btnOpenDir = new FlatButton("打开备份目录", ButtonKind.Ghost, IconKind.Folder, 136, 32);
            btnOpenDir.Location = new Point(526, 53);
            btnOpenDir.Click += delegate
            {
                try { Directory.CreateDirectory(app.Store.BackupDir); Process.Start("explorer.exe", "\"" + app.Store.BackupDir + "\""); } catch { }
            };
            toolbar.Controls.Add(btnOpenDir);

            LayoutToolbar();
        }

        private void LayoutToolbar()
        {
            lblInfo.Location = new Point(toolbar.Width - 14 - lblInfo.Width, 11);
        }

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

            AddCol("备份时间", 176, DataGridViewAutoSizeColumnMode.None, 160);
            AddCol("说明", 240, DataGridViewAutoSizeColumnMode.Fill, 150);
            AddCol("记录数", 132, DataGridViewAutoSizeColumnMode.None, 120);
            AddCol("大小", 86, DataGridViewAutoSizeColumnMode.None, 76);
            AddCol("备份文件名", 280, DataGridViewAutoSizeColumnMode.None, 200);

            grid.CellPainting += Grid_CellPainting;
            grid.SelectionChanged += delegate { UpdateButtons(); };
            grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) ViewSelected(); };
            grid.CellMouseDown += delegate(object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
                {
                    int hit = e.RowIndex;
                    // 右键也先选中该行
                    if (!grid.Rows[hit].Selected)
                    {
                        grid.ClearSelection();
                        grid.Rows[hit].Selected = true;
                        grid.CurrentCell = grid.Rows[hit].Cells[COL_NOTE];
                    }
                }
            };
            card.Controls.Add(grid);

            lblEmpty = new Label();
            lblEmpty.AutoSize = false;
            lblEmpty.TextAlign = ContentAlignment.MiddleCenter;
            lblEmpty.ForeColor = Theme.TextMuted;
            lblEmpty.BackColor = Theme.Card;
            lblEmpty.Font = Theme.FBody;
            lblEmpty.Text = "还没有备份。\n点击「立即备份」可手动创建；开启自动备份后，每次保存 hosts 前都会自动生成备份。\n还原或恢复默认之前同样会自动备份当前 hosts，随时可以反悔。";
            lblEmpty.Visible = false;
            card.Controls.Add(lblEmpty);
            lblEmpty.BringToFront();
            card.Resize += delegate { if (lblEmpty != null) lblEmpty.Bounds = new Rectangle(0, 36, card.Width, card.Height - 36); };
            lblEmpty.Bounds = new Rectangle(0, 36, 800, 400);
            cardWrap.Controls.Add(card);
        }

        private void AddCol(string header, int width, DataGridViewAutoSizeColumnMode mode, int minWidth)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = header; c.Width = width; c.AutoSizeMode = mode; c.MinimumWidth = minWidth;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(c);
        }

        private BackupInfo Selected
        {
            get
            {
                if (grid.CurrentRow == null) return null;
                return grid.CurrentRow.Tag as BackupInfo;
            }
        }

        public void ReloadList()
        {
            if (grid == null) return;
            backups = app.Store.ListBackups();
            grid.Rows.Clear();
            int selIdx = -1;
            long totalBytes = 0;
            for (int i = 0; i < backups.Count; i++)
            {
                BackupInfo b = backups[i];
                int r = grid.Rows.Add();
                grid.Rows[r].Tag = b;
                grid.Rows[r].Cells[COL_TIME].Value = b.Time.ToString("yyyy-MM-dd HH:mm:ss");
                grid.Rows[r].Cells[COL_NOTE].Value = b.Note;
                grid.Rows[r].Cells[COL_COUNT].Value = b.EntryCount + " 条（启用 " + b.EnabledCount + "）";
                grid.Rows[r].Cells[COL_SIZE].Value = FormatSize(b.Size);
                grid.Rows[r].Cells[COL_FILE].Value = Path.GetFileName(b.FilePath);
                totalBytes += b.Size;
                if (selectedPath != null && b.FilePath == selectedPath) selIdx = r;
            }
            if (selIdx >= 0)
            {
                grid.ClearSelection();
                grid.Rows[selIdx].Selected = true;
                grid.CurrentCell = grid.Rows[selIdx].Cells[COL_NOTE];
            }
            else if (grid.Rows.Count > 0 && grid.SelectedRows.Count == 0)
            {
                grid.Rows[0].Selected = true;
                grid.CurrentCell = grid.Rows[0].Cells[COL_NOTE];
            }
            lblEmpty.Visible = backups.Count == 0;
            if (backups.Count == 0) lblEmpty.BringToFront();
            lblInfo.Text = "共 " + backups.Count + " 份备份 · 合计 " + FormatSize(totalBytes) + " · 保留上限 " + (app.Settings.MaxBackups == 0 ? "不限" : app.Settings.MaxBackups + " 份");
            UpdateButtons();
        }

        private string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / 1024.0 / 1024.0).ToString("0.00") + " MB";
        }

        private void UpdateButtons()
        {
            bool has = Selected != null;
            btnRestore.Enabled = has;
            btnDiff.Enabled = has;
            btnView.Enabled = has;
            btnDelete.Enabled = has;
        }

        private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) { GridStyle.PaintHeader(grid, e); return; }
            if (e.ColumnIndex < 0) { e.Handled = true; return; }
            DataGridViewRow row = grid.Rows[e.RowIndex];
            BackupInfo b = row.Tag as BackupInfo;
            if (b == null) { e.Handled = true; return; }
            Graphics g = e.Graphics;
            Rectangle rc = e.CellBounds;
            bool sel = row.Selected;
            Color bg = sel ? Theme.RowSel : ((e.RowIndex % 2 == 1) ? Theme.CardAlt : Theme.Card);
            using (SolidBrush br = new SolidBrush(bg)) g.FillRectangle(br, rc);
            using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, rc.Left, rc.Bottom - 1, rc.Right, rc.Bottom - 1);
            if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, rc.Left, rc.Top, 3, rc.Height - 1);

            Color fore = Theme.TextMain, sub = Theme.TextSub;
            Font f = Theme.FBody;
            string text = "";
            switch (e.ColumnIndex)
            {
                case COL_TIME: text = b.Time.ToString("yyyy-MM-dd HH:mm:ss"); f = Theme.FMono; break;
                case COL_NOTE: text = b.Note; f = Theme.FBodyBold; break;
                case COL_COUNT: text = b.EntryCount + " 条（启用 " + b.EnabledCount + "）"; fore = Theme.TextSub; f = Theme.FSmall; break;
                case COL_SIZE: text = FormatSize(b.Size); fore = Theme.TextSub; break;
                case COL_FILE: text = Path.GetFileName(b.FilePath); fore = Theme.TextMuted; f = Theme.FSmall; break;
            }
            TextRenderer.DrawText(g, text, f, new Rectangle(rc.X + 8, rc.Y, rc.Width - 12, rc.Height), fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.Handled = true;
        }

        // ---------------- 操作 ----------------
        private void BackupNow()
        {
            string note = PromptDialog.Show(this, "立即备份", "立即备份当前 hosts", "备份说明（便于日后识别）", "手动备份", "例如：修改前 / 换配置前", "开始备份", "将把当前系统 hosts 原样复制到 data\\backups。");
            if (note == null) return;
            note = note.Trim();
            if (note.Length == 0) note = "手动备份";
            try
            {
                BackupInfo b = app.Store.CreateBackup(note);
                selectedPath = b.FilePath;
                ReloadList();
                StatusOk("已创建备份 " + Path.GetFileName(b.FilePath));
            }
            catch (Exception ex)
            {
                ConfirmDialog.Alert(this, "备份失败", ex.Message, true);
            }
        }

        private void RestoreDefault()
        {
            bool ok = ConfirmDialog.Show(this, "恢复默认 hosts", "恢复 Windows 默认 hosts？",
                "将把系统 hosts 恢复为 Windows 初始模板（只有注释说明，不包含任何自定义记录）。\n\n操作前会自动备份当前 hosts，之后可在本页随时还原回来。",
                "恢复默认 hosts", true);
            if (!ok) return;
            string err;
            if (app.WriteText(app.Store.DefaultHostsText, "恢复默认 hosts 前自动备份", out err))
            {
                selectedPath = null;
                ReloadList();
                StatusOk("已恢复 Windows 默认 hosts（修改前的 hosts 已自动备份）");
            }
            else
            {
                ConfirmDialog.Alert(this, "恢复失败", err, true);
                StatusErr("恢复默认失败：" + err);
            }
        }

        private void RestoreSelected()
        {
            BackupInfo b = Selected;
            if (b == null) return;
            bool ok = ConfirmDialog.Show(this, "还原备份", "还原备份「" + b.Time.ToString("yyyy-MM-dd HH:mm:ss") + "」？",
                "说明：" + b.Note + " · " + b.EntryCount + " 条记录。\n\n将用该备份内容覆盖当前系统 hosts；还原前会自动备份当前 hosts，之后仍可撤销。",
                "还原此备份", false);
            if (!ok) return;
            try
            {
                string content = app.Store.ReadBackupText(b);
                string err;
                if (app.WriteText(content, "还原备份前自动备份", out err))
                {
                    ReloadList();
                    StatusOk("已还原备份（" + b.Time.ToString("MM-dd HH:mm:ss") + " · " + b.Note + "）");
                }
                else
                {
                    ConfirmDialog.Alert(this, "还原失败", err, true);
                    StatusErr("还原失败：" + err);
                }
            }
            catch (Exception ex)
            {
                ConfirmDialog.Alert(this, "还原失败", ex.Message, true);
            }
        }

        private void DiffSelected()
        {
            BackupInfo b = Selected;
            if (b == null) return;
            string cur = app.SerializeCurrent();
            string bak;
            try { bak = app.Store.ReadBackupText(b); }
            catch (Exception ex) { ConfirmDialog.Alert(this, "读取备份失败", ex.Message, true); return; }
            DiffDialog.Show(this, "差异对比 · 当前 hosts ↔ 备份", "当前 hosts（编辑区）", cur,
                "备份 " + b.Time.ToString("MM-dd HH:mm:ss") + " · " + b.Note, bak);
        }

        private void ViewSelected()
        {
            BackupInfo b = Selected;
            if (b == null) return;
            string text;
            try { text = app.Store.ReadBackupText(b); }
            catch (Exception ex) { ConfirmDialog.Alert(this, "读取备份失败", ex.Message, true); return; }
            TextViewDialog.Show(this, "查看备份内容", b.Time.ToString("yyyy-MM-dd HH:mm:ss") + " 的备份",
                "说明：" + b.Note + " · " + b.EntryCount + " 条记录（启用 " + b.EnabledCount + "） · " + FormatSize(b.Size) + " · " + Path.GetFileName(b.FilePath), text);
        }

        private void DeleteSelected()
        {
            BackupInfo b = Selected;
            if (b == null) return;
            bool ok = ConfirmDialog.Show(this, "删除备份", "删除这份备份？",
                b.Time.ToString("yyyy-MM-dd HH:mm:ss") + " · " + b.Note + "\n删除后无法恢复。", "删除备份", true);
            if (!ok) return;
            app.Store.DeleteBackup(b);
            if (selectedPath == b.FilePath) selectedPath = null;
            ReloadList();
            Status("已删除备份 " + b.Time.ToString("MM-dd HH:mm:ss"));
        }

        public override void OnActivated()
        {
            ReloadList();
        }
    }
}
