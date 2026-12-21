using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  原始文本页：直接编辑 hosts 全文（与条目列表双向同步）
    // ================================================================
    internal sealed class PageRaw : PageBase
    {
        private Panel toolbar, cardWrap, card;
        private TextBox tb;
        private FlatButton btnApply, btnFormat, btnSave, btnExport, btnReload;
        private Label lblState;
        private bool loading = false;
        private bool textDirty = false;

        public bool IsTextDirty { get { return textDirty; } }

        public PageRaw(AppState state) : base(state)
        {
            BuildToolbar();
            BuildEditor();
            Controls.Add(cardWrap);
            Controls.Add(toolbar);

            app.HostsSaved += delegate { if (!textDirty) LoadFromDoc(); };
        }

        private void BuildToolbar()
        {
            toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 102;
            toolbar.BackColor = Theme.Card;
            Ui.Card(toolbar);

            Label title = new Label();
            title.Text = "hosts 原始文本";
            title.Font = Theme.FSection;
            title.ForeColor = Theme.TextMain;
            title.BackColor = Theme.Card;
            title.AutoSize = true;
            title.Location = new Point(18, 12);
            toolbar.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "直接编辑 hosts 全文，适合从其他工具整段粘贴内容；改完先「应用到列表」同步到表格，或直接「保存到 hosts」。";
            sub.Font = Theme.FSmall;
            sub.ForeColor = Theme.TextSub;
            sub.BackColor = Theme.Card;
            sub.AutoSize = false;
            sub.UseMnemonic = false;
            sub.SetBounds(18, 37, 600, 18);
            sub.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            toolbar.Controls.Add(sub);

            lblState = new Label();
            lblState.Font = Theme.FSmallBold;
            lblState.BackColor = Theme.Card;
            lblState.AutoSize = false;
            lblState.TextAlign = ContentAlignment.MiddleRight;
            lblState.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            lblState.SetBounds(640, 14, 280, 20);
            toolbar.Controls.Add(lblState);
            toolbar.Resize += delegate { lblState.Left = toolbar.Width - 18 - lblState.Width; };

            btnApply = new FlatButton("应用到列表", ButtonKind.Secondary, IconKind.Check, 124, 32);
            btnApply.Location = new Point(14, 58);
            btnApply.Click += delegate { ApplyText(); };
            toolbar.Controls.Add(btnApply);

            btnFormat = new FlatButton("格式对齐", ButtonKind.Secondary, IconKind.List, 108, 32);
            btnFormat.Location = new Point(148, 58);
            btnFormat.Click += delegate { FormatText(); };
            toolbar.Controls.Add(btnFormat);

            btnSave = new FlatButton("保存到 hosts", ButtonKind.Primary, IconKind.Save, 142, 32);
            btnSave.Location = new Point(266, 58);
            btnSave.Click += delegate { SaveToHosts(); };
            toolbar.Controls.Add(btnSave);

            btnExport = new FlatButton("导出到文件", ButtonKind.Secondary, IconKind.Export, 124, 32);
            btnExport.Location = new Point(418, 58);
            btnExport.Click += delegate { ExportText(); };
            toolbar.Controls.Add(btnExport);

            btnReload = new FlatButton("从磁盘重载", ButtonKind.Secondary, IconKind.Refresh, 124, 32);
            btnReload.Location = new Point(552, 58);
            btnReload.Click += delegate { ReloadFromDisk(); };
            toolbar.Controls.Add(btnReload);
        }

        private void BuildEditor()
        {
            cardWrap = new Panel();
            cardWrap.Dock = DockStyle.Fill;
            cardWrap.BackColor = Theme.Bg;
            cardWrap.Padding = new Padding(0, 12, 0, 0);

            card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            card.Padding = new Padding(10, 8, 6, 8);
            Ui.Card(card);

            tb = new TextBox();
            tb.Multiline = true;
            tb.AcceptsReturn = true;
            tb.AcceptsTab = false;
            tb.WordWrap = false;
            tb.ScrollBars = ScrollBars.Both;
            tb.BorderStyle = BorderStyle.None;
            tb.Font = Theme.FMono;
            tb.BackColor = Theme.Card;
            tb.ForeColor = Theme.TextMain;
            tb.Dock = DockStyle.Fill;
            tb.MaxLength = 0;
            tb.TextChanged += delegate
            {
                if (loading) return;
                if (!textDirty) { textDirty = true; UpdateState(); }
            };
            card.Controls.Add(tb);
            cardWrap.Controls.Add(card);
        }

        private void UpdateState()
        {
            if (textDirty)
            {
                lblState.Text = "● 文本已修改，尚未应用到列表";
                lblState.ForeColor = Theme.Warn;
                btnApply.Kind = ButtonKind.SegmentOn;
                btnSave.Kind = ButtonKind.Success;
            }
            else
            {
                lblState.Text = "● 已与条目列表同步" + (app.Dirty ? "（存在未保存更改）" : "");
                lblState.ForeColor = app.Dirty ? Theme.Warn : Theme.Ok;
                btnApply.Kind = ButtonKind.Secondary;
                btnSave.Kind = ButtonKind.Primary;
            }
        }

        private void LoadFromDoc()
        {
            loading = true;
            tb.Text = app.SerializeCurrent();
            loading = false;
            textDirty = false;
            UpdateState();
        }

        public override void OnActivated()
        {
            if (!textDirty) LoadFromDoc();
        }

        public void DiscardTextDirty()
        {
            textDirty = false;
            UpdateState();
        }

        private static string NormalizeEol(string s)
        {
            if (s == null) return "";
            return s.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        // 把文本框内容解析并写入内存文档；总是成功（非条目行保留为注释）
        public bool ApplyText()
        {
            string text = tb.Text;
            if (text.Trim().Length == 0)
            {
                bool ok = ConfirmDialog.Show(this, "文本为空", "文本内容为空",
                    "当前文本框里没有任何内容，应用后 hosts 将变成空文件（系统仍会使用默认的 localhost 解析）。\n确定要应用这个空文本吗？", "仍然应用", true);
                if (!ok) return false;
            }
            HostsDocument d = HostsDocument.Parse(text);
            app.Doc = d;
            string ser = app.SerializeCurrent();
            app.Dirty = !string.Equals(NormalizeEol(ser).TrimEnd('\n'), NormalizeEol(app.SavedText).TrimEnd('\n'), StringComparison.Ordinal);
            textDirty = false;
            app.RaiseDoc();
            UpdateState();
            Status("已将原始文本应用到条目列表：共 " + d.Entries.Count + " 条记录" + (app.Dirty ? "（尚未写入磁盘，点击「保存到 hosts」生效）" : "（与磁盘内容一致）"));
            return true;
        }

        private void FormatText()
        {
            HostsDocument d = HostsDocument.Parse(tb.Text);
            string formatted = d.Serialize(true, app.NewLine);
            if (formatted != tb.Text)
            {
                loading = true;
                tb.Text = formatted;
                loading = false;
                textDirty = true;
            }
            UpdateState();
            Status(d.Entries.Count + " 条记录已按规范对齐（IP 对齐到第 20 列、压缩多余空格），点击「应用到列表」或「保存到 hosts」生效");
        }

        private void SaveToHosts()
        {
            if (!textDirty && !app.Dirty)
            {
                Status("原始文本与磁盘内容一致，没有需要保存的更改");
                return;
            }
            if (textDirty && !ApplyText()) return;
            MainForm mf = HostForm;
            if (mf == null) return;
            mf.PEntries.TrySave();
            if (!app.Dirty) { LoadFromDoc(); }
        }

        private void ExportText()
        {
            using (SaveFileDialog fd = new SaveFileDialog())
            {
                fd.Title = "导出 hosts 文本";
                fd.Filter = "hosts / 文本文件|*.hosts;*.txt|所有文件|*.*";
                fd.FileName = "hosts_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".txt";
                if (fd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string text = tb.Text;
                    File.WriteAllText(fd.FileName, text, new UTF8Encoding(false));
                    StatusOk("已导出当前文本到 " + fd.FileName);
                }
                catch (Exception ex)
                {
                    ConfirmDialog.Alert(this, "导出失败", ex.Message, true);
                }
            }
        }

        private void ReloadFromDisk()
        {
            if (textDirty || app.Dirty)
            {
                bool ok = ConfirmDialog.Show(this, "从磁盘重载", "放弃当前修改并重新载入？",
                    "将重新从磁盘读取 hosts，文本框里未应用的修改和编辑区未保存的更改都会丢失。", "放弃修改并重载", true);
                if (!ok) return;
            }
            try
            {
                app.LoadFromDisk();
                app.RefreshMeta();
                app.RaiseSaved();
                LoadFromDoc();
                Status("已从磁盘重新载入 hosts，共 " + app.Doc.Entries.Count + " 条记录");
            }
            catch (Exception ex)
            {
                ConfirmDialog.Alert(this, "重载失败", ex.Message, true);
            }
        }
    }
}
