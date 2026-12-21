using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  方案与模板页：多套 hosts 方案一键切换 + 内置模板库
    // ================================================================
    internal sealed class PageProfiles : PageBase
    {
        private Panel leftCard, rightWrap, rightCard;
        private ListBox lbProfiles;
        private Label lblDetail, lblLeftHint;
        private FlatButton btnApply, btnSaveAs, btnUpdate, btnImport, btnDelete;
        private FlowLayoutPanel flowTpl;
        private List<ProfileInfo> profiles = new List<ProfileInfo>();
        private List<HostsTemplate> templates = TemplateLib.All();
        

        public PageProfiles(AppState state) : base(state)
        {
            BuildLeft();
            BuildRight();
            // 先加 Fill 的右侧，再加 Left 的左侧卡片
            Controls.Add(rightWrap);
            Controls.Add(leftCard);

            ReloadProfiles(null);
            BuildTemplates();
            app.HostsSaved += delegate { ReloadProfiles(selectedName); };
        }

        private string selectedName
        {
            get { ProfileInfo p = SelectedProfile; return p != null ? p.Name : null; }
        }

        private ProfileInfo SelectedProfile
        {
            get
            {
                if (lbProfiles.SelectedIndex < 0 || lbProfiles.SelectedIndex >= profiles.Count) return null;
                return profiles[lbProfiles.SelectedIndex];
            }
        }

        // ---------------- 左侧：方案列表 ----------------
        private void BuildLeft()
        {
            leftCard = new Panel();
            leftCard.Dock = DockStyle.Left;
            leftCard.Width = 448;
            leftCard.BackColor = Theme.Card;
            Ui.Card(leftCard);

            Label title = new Label();
            title.Text = "我的方案";
            title.Font = Theme.FSection;
            title.ForeColor = Theme.TextMain;
            title.BackColor = Theme.Card;
            title.AutoSize = true;
            title.Location = new Point(18, 16);
            leftCard.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "把一套 hosts 存成方案，在公司 / 家里 / 开发环境之间一键切换";
            sub.Font = Theme.FSmall;
            sub.ForeColor = Theme.TextSub;
            sub.BackColor = Theme.Card;
            sub.AutoSize = false;
            sub.SetBounds(18, 42, 412, 20);
            leftCard.Controls.Add(sub);

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 128;
            bottom.BackColor = Theme.Card;
            bottom.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.LineSoft)) e.Graphics.DrawLine(p, 14, 0, bottom.Width - 14, 0);
            };

            lblDetail = new Label();
            lblDetail.Font = Theme.FSmall;
            lblDetail.ForeColor = Theme.TextSub;
            lblDetail.BackColor = Theme.Card;
            lblDetail.AutoSize = false;
            lblDetail.UseMnemonic = false;
            lblDetail.SetBounds(18, 8, 200, 34);
            lblDetail.AutoEllipsis = true;
            bottom.Controls.Add(lblDetail);

            btnApply = new FlatButton("应用此方案", ButtonKind.Primary, IconKind.Play, 124, 32);
            btnApply.Location = new Point(14, 48);
            btnApply.Click += delegate { ApplySelected(); };
            bottom.Controls.Add(btnApply);

            btnSaveAs = new FlatButton("保存当前为新方案", ButtonKind.Secondary, IconKind.Plus, 158, 32);
            btnSaveAs.Location = new Point(146, 48);
            btnSaveAs.Click += delegate { SaveAsNew(); };
            bottom.Controls.Add(btnSaveAs);

            btnUpdate = new FlatButton("覆盖所选", ButtonKind.Secondary, IconKind.Save, 110, 32);
            btnUpdate.Location = new Point(312, 48);
            btnUpdate.Click += delegate { UpdateSelected(); };
            bottom.Controls.Add(btnUpdate);

            btnImport = new FlatButton("从文件导入方案", ButtonKind.Secondary, IconKind.Import, 150, 32);
            btnImport.Location = new Point(14, 88);
            btnImport.Click += delegate { ImportProfile(); };
            bottom.Controls.Add(btnImport);

            btnDelete = new FlatButton("删除方案", ButtonKind.SoftDanger, IconKind.Trash, 116, 32);
            btnDelete.Location = new Point(172, 88);
            btnDelete.Click += delegate { DeleteSelected(); };
            bottom.Controls.Add(btnDelete);

            lblLeftHint = new Label();
            lblLeftHint.Text = "应用前会自动备份";
            lblLeftHint.Font = Theme.FSmall;
            lblLeftHint.ForeColor = Theme.TextMuted;
            lblLeftHint.BackColor = Theme.Card;
            lblLeftHint.AutoSize = false;
            lblLeftHint.SetBounds(280, 94, 100, 20);
            lblLeftHint.TextAlign = ContentAlignment.MiddleRight;
            bottom.Resize += delegate
            {
                lblLeftHint.Left = bottom.Width - 16 - lblLeftHint.Width;
                lblDetail.SetBounds(18, 6, Math.Max(120, bottom.Width - 36), 38);
            };
            bottom.Controls.Add(lblLeftHint);

            lbProfiles = new ListBox();
            lbProfiles.DrawMode = DrawMode.OwnerDrawFixed;
            lbProfiles.ItemHeight = 56;
            lbProfiles.BorderStyle = BorderStyle.None;
            lbProfiles.BackColor = Theme.Card;
            lbProfiles.ForeColor = Theme.TextMain;
            lbProfiles.Font = Theme.FBody;
            lbProfiles.IntegralHeight = false;
            lbProfiles.DrawItem += DrawProfileItem;
            lbProfiles.SelectedIndexChanged += delegate { UpdateButtons(); };
            lbProfiles.Resize += delegate { lbProfiles.Invalidate(); };

            leftCard.Controls.Add(lbProfiles);
            leftCard.Controls.Add(bottom);
            // 列表高度随卡片自适应（不遮挡底部按钮区）
            leftCard.Resize += delegate
            {
                lbProfiles.SetBounds(1, 70, leftCard.Width - 2, Math.Max(80, leftCard.Height - 70 - bottom.Height - 4));
            };
            lbProfiles.SetBounds(1, 70, leftCard.Width - 2, 300);
        }

        private void DrawProfileItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= profiles.Count) return;
            ProfileInfo p = profiles[e.Index];
            Graphics g = e.Graphics;
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color bg = sel ? Theme.PrimarySoft : Theme.Card;
            using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, e.Bounds);
            if (sel) using (SolidBrush b = new SolidBrush(Theme.Primary)) g.FillRectangle(b, e.Bounds.X, e.Bounds.Y, 3, e.Bounds.Height);
            using (Pen pen = new Pen(Theme.LineSoft)) g.DrawLine(pen, e.Bounds.X + 14, e.Bounds.Bottom - 1, e.Bounds.Right - 14, e.Bounds.Bottom - 1);

            int rightReserve = 132;
            TextRenderer.DrawText(g, p.Name, Theme.FBodyBold, new Rectangle(e.Bounds.X + 18, e.Bounds.Y + 8, e.Bounds.Width - 18 - rightReserve, 20),
                sel ? Theme.Primary : Theme.TextMain, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            string note = p.Builtin ? "内置模板 · 恢复默认时使用" : (string.IsNullOrEmpty(p.Note) ? "无说明" : p.Note);
            TextRenderer.DrawText(g, note, Theme.FSmall, new Rectangle(e.Bounds.X + 18, e.Bounds.Y + 30, e.Bounds.Width - 18 - rightReserve, 18),
                Theme.TextSub, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            string meta = p.EntryCount + " 条" + (p.Builtin ? "" : " · " + p.Updated.ToString("MM-dd HH:mm"));
            TextRenderer.DrawText(g, meta, Theme.FSmall, new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height),
                sel ? Theme.Primary : Theme.TextMuted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        private void UpdateButtons()
        {
            ProfileInfo p = SelectedProfile;
            bool has = p != null;
            btnApply.Enabled = has;
            btnUpdate.Enabled = has && !p.Builtin;
            btnDelete.Enabled = has && !p.Builtin;
            if (has)
            {
                if (p.Builtin) lblDetail.Text = "内置方案：Windows 原始 hosts 模板，用于「恢复默认」。";
                else lblDetail.Text = string.IsNullOrEmpty(p.Note) ? "说明：无" : "说明：" + p.Note;
            }
            else lblDetail.Text = "在上方选择一个方案，再点击「应用此方案」。";
        }

        private void ReloadProfiles(string selectName)
        {

            profiles.Clear();
            profiles.Add(app.Store.BuiltinProfile());
            profiles.AddRange(app.Store.ListProfiles());
            lbProfiles.BeginUpdate();
            lbProfiles.Items.Clear();
            foreach (ProfileInfo p in profiles) lbProfiles.Items.Add(p);
            lbProfiles.EndUpdate();
            int idx = -1;
            if (!string.IsNullOrEmpty(selectName))
            {
                for (int i = 0; i < profiles.Count; i++) if (profiles[i].Name == selectName && !profiles[i].Builtin) { idx = i; break; }
            }
            if (idx < 0) idx = 0;
            if (idx >= 0 && idx < lbProfiles.Items.Count) lbProfiles.SelectedIndex = idx;

            UpdateButtons();
        }

        private void ApplySelected()
        {
            ProfileInfo p = SelectedProfile;
            if (p == null) return;
            string content = p.Builtin ? app.Store.DefaultHostsText : app.Store.ReadProfileContent(p);
            HostsDocument d = HostsDocument.Parse(content);
            string extra = app.Dirty ? "\n\n注意：当前 hosts 列表里还有未保存的修改，应用方案会一并被覆盖（覆盖前会自动备份现有 hosts）。" : "";
            bool ok = ConfirmDialog.Show(this, "应用方案", "应用方案「" + p.Name + "」？",
                "将用这套方案覆盖系统 hosts（共 " + d.Entries.Count + " 条记录，其中启用 " + d.EnabledCount + " 条）。\n应用前会自动备份当前 hosts，应用后自动刷新 DNS 缓存。" + extra,
                "应用此方案", false);
            if (!ok) return;
            string err;
            if (app.WriteText(content, "应用方案：" + p.Name, out err))
            {
                StatusOk("已应用方案「" + p.Name + "」，共 " + d.Entries.Count + " 条记录");
                ReloadProfiles(p.Builtin ? null : p.Name);
            }
            else
            {
                ConfirmDialog.Alert(this, "应用方案失败", err, true);
                StatusErr("应用方案失败：" + err);
            }
        }

        private void SaveAsNew()
        {
            string name, note;
            if (!ProfileDialog.Show(this, "保存为新方案", "把当前 hosts 保存为新方案", "", "", "保存方案", out name, out note)) return;
            name = HostsStore.SanitizeFileName(name);
            if (name.Length == 0) { ConfirmDialog.Alert(this, "名称无效", "方案名称清理非法字符后为空，请换一个名称。", true); return; }
            ProfileInfo exist = null;
            foreach (ProfileInfo p in profiles) if (!p.Builtin && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) exist = p;
            if (exist != null)
            {
                bool overwrite = ConfirmDialog.Show(this, "方案已存在", "已存在同名方案「" + name + "」",
                    "是否用当前 hosts 覆盖这个方案？", "覆盖保存", true);
                if (!overwrite) return;
            }
            try
            {
                string content = app.SerializeCurrent();
                ProfileInfo saved = app.Store.SaveProfile(name, note, content);
                StatusOk("已保存方案「" + saved.Name + "」");
                ReloadProfiles(saved.Name);
            }
            catch (Exception ex)
            {
                ConfirmDialog.Alert(this, "保存方案失败", ex.Message, true);
            }
        }

        private void UpdateSelected()
        {
            ProfileInfo p = SelectedProfile;
            if (p == null) return;
            if (p.Builtin) { ConfirmDialog.Alert(this, "无法覆盖", "「Windows 默认 hosts」是内置方案，不能覆盖。", false); return; }
            bool ok = ConfirmDialog.Show(this, "覆盖方案", "用当前 hosts 覆盖方案「" + p.Name + "」？",
                "方案里的内容将被当前编辑区里的 hosts（" + app.Doc.Entries.Count + " 条记录）替换。", "覆盖方案", false);
            if (!ok) return;
            try
            {
                app.Store.SaveProfile(p.Name, p.Note, app.SerializeCurrent());
                StatusOk("已用当前 hosts 更新方案「" + p.Name + "」");
                ReloadProfiles(p.Name);
            }
            catch (Exception ex)
            {
                ConfirmDialog.Alert(this, "更新方案失败", ex.Message, true);
            }
        }

        private void ImportProfile()
        {
            using (OpenFileDialog fd = new OpenFileDialog())
            {
                fd.Title = "选择要导入为方案的 hosts 文件";
                fd.Filter = "hosts / 文本文件|*.hosts;*.txt;hosts;*.*|所有文件|*.*";
                if (fd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string text = HostsStore.DecodeHosts(File.ReadAllBytes(fd.FileName));
                    string initName = Path.GetFileNameWithoutExtension(fd.FileName);
                    if (initName.Length > 30) initName = initName.Substring(0, 30);
                    string name, note;
                    if (!ProfileDialog.Show(this, "导入方案", "把文件保存为方案", initName, "从 " + Path.GetFileName(fd.FileName) + " 导入", "导入", out name, out note)) return;
                    name = HostsStore.SanitizeFileName(name);
                    if (name.Length == 0) { ConfirmDialog.Alert(this, "名称无效", "方案名称不能为空。", true); return; }
                    ProfileInfo saved = app.Store.SaveProfile(name, note, text);
                    HostsDocument d = HostsDocument.Parse(text);
                    StatusOk("已导入方案「" + saved.Name + "」（" + d.Entries.Count + " 条记录），选择它并点「应用此方案」即可切换");
                    ReloadProfiles(saved.Name);
                }
                catch (Exception ex)
                {
                    ConfirmDialog.Alert(this, "导入失败", ex.Message, true);
                }
            }
        }

        private void DeleteSelected()
        {
            ProfileInfo p = SelectedProfile;
            if (p == null || p.Builtin) return;
            bool ok = ConfirmDialog.Show(this, "删除方案", "确定删除方案「" + p.Name + "」吗？",
                "方案文件将从 data\\profiles 目录中移除，不会影响当前系统 hosts。", "删除方案", true);
            if (!ok) return;
            app.Store.DeleteProfile(p);
            Status("已删除方案「" + p.Name + "」");
            ReloadProfiles(null);
        }

        // ---------------- 右侧：模板库 ----------------
        private void BuildRight()
        {
            rightWrap = new Panel();
            rightWrap.Dock = DockStyle.Fill;
            rightWrap.BackColor = Theme.Bg;
            rightWrap.Padding = new Padding(12, 0, 0, 0);

            rightCard = new Panel();
            rightCard.Dock = DockStyle.Fill;
            rightCard.BackColor = Theme.Card;
            Ui.Card(rightCard);

            Label title = new Label();
            title.Text = "模板库";
            title.Font = Theme.FSection;
            title.ForeColor = Theme.TextMain;
            title.BackColor = Theme.Card;
            title.AutoSize = true;
            title.Location = new Point(18, 16);
            rightCard.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "常用 hosts 模板，一键把条目追加到列表（不会自动保存，可先预览再决定）";
            sub.Font = Theme.FSmall;
            sub.ForeColor = Theme.TextSub;
            sub.BackColor = Theme.Card;
            sub.AutoSize = false;
            sub.SetBounds(18, 42, 480, 20);
            rightCard.Controls.Add(sub);

            flowTpl = new FlowLayoutPanel();
            flowTpl.FlowDirection = FlowDirection.TopDown;
            flowTpl.WrapContents = false;
            flowTpl.AutoScroll = true;
            flowTpl.BackColor = Theme.Card;
            flowTpl.Padding = new Padding(8, 0, 6, 8);
            flowTpl.SetBounds(10, 70, 400, 400);
            flowTpl.Resize += delegate { LayoutTemplateItems(); };
            rightCard.Controls.Add(flowTpl);

            // 用显式布局而不是 Anchor：卡片初始宽度还没确定，Anchor 会把列表撑得比卡片还宽
            rightCard.Resize += delegate
            {
                sub.Width = Math.Max(200, rightCard.Width - 36);
                flowTpl.SetBounds(8, 70, Math.Max(260, rightCard.Width - 16), Math.Max(60, rightCard.Height - 70 - 12));
                LayoutTemplateItems();
            };
            rightWrap.Controls.Add(rightCard);
        }

        private void BuildTemplates()
        {
            flowTpl.SuspendLayout();
            flowTpl.Controls.Clear();
            foreach (HostsTemplate t in templates)
            {
                HostsTemplate tpl = t;
                TemplateItem item = new TemplateItem(tpl);
                item.BtnImport.Click += delegate { ImportTemplate(tpl); };
                item.BtnPreview.Click += delegate { PreviewTemplate(tpl); };
                flowTpl.Controls.Add(item);
            }
            flowTpl.ResumeLayout();
            LayoutTemplateItems();
        }

        private void LayoutTemplateItems()
        {
            if (flowTpl == null) return;
            int w = flowTpl.ClientSize.Width - flowTpl.Padding.Horizontal - 2;
            if (w < 200) w = 200;
            foreach (Control c in flowTpl.Controls)
            {
                if (c.Width != w) c.Width = w;
            }
            flowTpl.Invalidate();
        }

        private void PreviewTemplate(HostsTemplate tpl)
        {
            List<string> lines = new List<string>();
            lines.Add("# 模板：" + tpl.Name + "   分类：" + tpl.Category + "   共 " + tpl.EntryCount + " 条记录");
            lines.Add("# " + tpl.Description);
            lines.Add("");
            lines.AddRange(tpl.Lines);
            TextViewDialog.Show(this, "模板预览", tpl.Name, tpl.Category + " · " + tpl.EntryCount + " 条记录 · 点击「导入到当前」可追加到 hosts 列表",
                string.Join("\r\n", lines.ToArray()));
        }

        private void ImportTemplate(HostsTemplate tpl)
        {
            int skipped = 0;
            HashSet<string> existKey = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (HostsEntry e in app.Doc.Entries) existKey.Add(e.Key);
            List<HostsEntry> toAdd = new List<HostsEntry>();
            foreach (string line in tpl.Lines)
            {
                HostsEntry parsed;
                if (!HostsDocument.TryParseMapping(line, true, out parsed)) continue;
                if (existKey.Contains(parsed.Key)) { skipped++; continue; }
                parsed.LineNo = -1;
                parsed.Enabled = true;
                parsed.Comment = "模板 · " + tpl.Name;
                toAdd.Add(parsed);
                existKey.Add(parsed.Key);
            }
            if (toAdd.Count == 0)
            {
                ConfirmDialog.Alert(this, "没有需要导入的条目", "模板里的 " + skipped + " 条记录已经全部存在于当前 hosts 列表中。", false);
                return;
            }
            for (int i = 0; i < toAdd.Count; i++)
            {
                app.Doc.AddEntry(toAdd[i], i == 0 ? ("模板导入 · " + tpl.Name + "（" + tpl.Category + "）") : null);
            }
            app.MarkDirty();
            string msg = "已导入模板「" + tpl.Name + "」：新增 " + toAdd.Count + " 条" + (skipped > 0 ? "，跳过已存在 " + skipped + " 条" : "");
            Status(msg + "。请到「条目管理」检查后点击「保存到 hosts」生效");
            ConfirmDialog.Alert(this, "模板已导入到列表", msg + "。\n\n这些条目目前只是加入到了编辑列表（尚未写入系统 hosts），请到「条目管理」页确认无误后点击「保存到 hosts」才会生效。", false);
        }

        public override void OnActivated()
        {
            if (lbProfiles.SelectedIndex < 0) ReloadProfiles(null);
        }

        // 模板卡片
        private sealed class TemplateItem : Panel
        {
            public HostsTemplate Tpl;
            public FlatButton BtnImport, BtnPreview;

            public TemplateItem(HostsTemplate t)
            {
                Tpl = t;
                Height = 114;
                BackColor = Theme.Card;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BtnImport = new FlatButton("导入到当前", ButtonKind.Secondary, IconKind.Plus, 106, 28);
                BtnImport.Font = Theme.FSmall;
                BtnImport.IconSize = 13;
                BtnPreview = new FlatButton("预览", ButtonKind.Ghost, IconKind.Document, 68, 28);
                BtnPreview.Font = Theme.FSmall;
                BtnPreview.IconSize = 13;
                Controls.Add(BtnImport);
                Controls.Add(BtnPreview);
                Resize += delegate { LayoutButtons(); };
                LayoutButtons();
            }

            private void LayoutButtons()
            {
                BtnImport.Location = new Point(Width - 12 - BtnImport.Width, Height - 12 - BtnImport.Height);
                BtnPreview.Location = new Point(BtnImport.Left - 4 - BtnPreview.Width, BtnImport.Top);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, ClientRectangle);
                using (Pen p = new Pen(Theme.Line)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);

                // 分类胶囊
                Size cs = TextRenderer.MeasureText(Tpl.Category, Theme.FSmallBold);
                RectangleF cap = new RectangleF(Width - cs.Width - 28, 12, cs.Width + 16, 20);
                Ui.Capsule(g, cap, Theme.PrimarySoft, Theme.PrimaryBorder, Tpl.Category, Theme.FSmallBold, Theme.Primary);

                // 标题
                TextRenderer.DrawText(g, Tpl.Name, Theme.FBodyBold, new Rectangle(14, 10, Width - cs.Width - 80, 24), Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                // 说明（最多两行，不压到下方按钮）
                TextRenderer.DrawText(g, Tpl.Description, Theme.FSmall, new Rectangle(14, 36, Width - 28, 44), Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                // 条目数（与按钮同一行，靠左）
                string cnt = Tpl.EntryCount + " 条记录";
                TextRenderer.DrawText(g, cnt, Theme.FSmall, new Rectangle(14, Height - 12 - 28, 140, 28), Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }
}
