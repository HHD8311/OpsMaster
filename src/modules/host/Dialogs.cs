using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  对话框基类与通用构件
    // ================================================================
    internal static class Dlg
    {
        public static Form Shell(string title, int w, int h, bool resizable)
        {
            Form f = new Form();
            f.Text = title;
            f.ClientSize = new Size(w, h);
            f.FormBorderStyle = resizable ? FormBorderStyle.Sizable : FormBorderStyle.FixedDialog;
            f.StartPosition = FormStartPosition.CenterParent;
            f.ShowInTaskbar = false;
            f.MaximizeBox = false;
            f.MinimizeBox = false;
            f.BackColor = Theme.Card;
            f.ForeColor = Theme.TextMain;
            f.Font = Theme.FBody;
            f.AutoScaleMode = AutoScaleMode.None;
            f.KeyPreview = true;
            try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            return f;
        }

        public static Panel Footer(Form f)
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Bottom;
            p.Height = 58;
            p.BackColor = Theme.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line)) e.Graphics.DrawLine(pen, 0, 0, p.Width, 0);
            };
            f.Controls.Add(p);
            return p;
        }

        public static Label Heading(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.F(12.5F, FontStyle.Bold);
            l.ForeColor = Theme.TextMain;
            l.BackColor = Theme.Card;
            l.AutoSize = true;
            l.Location = new Point(x, y);
            return l;
        }

        public static Label Text(string text, int x, int y, int w, int h, Color color, Font font)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font ?? Theme.FBody;
            l.ForeColor = color;
            l.BackColor = Theme.Card;
            l.AutoSize = false;
            l.UseMnemonic = false;
            l.SetBounds(x, y, w, h);
            return l;
        }
    }

    // ================================================================
    //  确认对话框
    // ================================================================
    internal sealed class ConfirmDialog : Form
    {
        private bool accepted;

        public static bool Show(IWin32Window owner, string title, string heading, string message, string okText, bool danger)
        {
            using (ConfirmDialog d = new ConfirmDialog(title, heading, message, okText, danger, true))
            {
                d.ShowDialog(owner);
                return d.accepted;
            }
        }

        public static void Alert(IWin32Window owner, string heading, string message, bool danger)
        {
            using (ConfirmDialog d = new ConfirmDialog(danger ? "操作失败" : "提示", heading, message, "知道了", danger, false))
                d.ShowDialog(owner);
        }

        private readonly Rectangle badgeRect;
        private readonly bool isDanger;
        private readonly bool isConfirm;

        private ConfirmDialog(string title, string heading, string message, string okText, bool danger, bool showCancel)
        {
            isDanger = danger;
            isConfirm = showCancel;
            Text = title;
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

            // ---- 自适应尺寸：按正文换行后的实际高度撑开窗口，长消息不被截断 ----
            const int padX = 28;
            const int badgeSize = 44;
            int W = 492;
            int textX = padX + badgeSize + 16;
            int textW = W - textX - padX;
            string msgText = string.IsNullOrEmpty(message) ? "" : message;
            Font headFont = Theme.F(12.5F, FontStyle.Bold);
            Size hs = TextRenderer.MeasureText(string.IsNullOrEmpty(heading) ? " " : heading, headFont, new Size(textW, 800),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            Size ms = TextRenderer.MeasureText(msgText.Length == 0 ? " " : msgText, Theme.FBody, new Size(textW, 2400),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int headH = Math.Max(26, hs.Height + 2);
            int badgeTop = 24;
            int headTop = badgeTop + Math.Max(0, (badgeSize - headH) / 2);
            int msgTop = badgeTop + Math.Max(badgeSize, headH) + 16;
            int msgH = Math.Max(22, ms.Height + 4);
            const int footerH = 64;
            int H = msgTop + msgH + 26 + footerH;
            ClientSize = new Size(W, H);
            badgeRect = new Rectangle(padX, badgeTop, badgeSize, badgeSize);
            Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Color fill = isDanger ? Theme.DangerSoft : Theme.PrimarySoft;
                Color border = isDanger ? Theme.DangerBorder : Theme.PrimaryBorder;
                Color ic = isDanger ? Theme.Danger : Theme.Primary;
                RectangleF rf = new RectangleF(badgeRect.X + 0.5f, badgeRect.Y + 0.5f, badgeRect.Width - 1f, badgeRect.Height - 1f);
                Ui.FillRound(g, rf, 10f, fill);
                Ui.DrawRound(g, rf, 10f, border, 1f);
                IconKind kind = isDanger ? IconKind.Warning : (isConfirm ? IconKind.Question : IconKind.Info);
                IconDraw.Draw(g, kind, new RectangleF(badgeRect.X + 11, badgeRect.Y + 11, 22, 22), ic, 1.8f);
            };

            Label h = Dlg.Text(heading, textX, headTop, textW, headH, Theme.TextMain, headFont);
            h.AutoEllipsis = false;
            Controls.Add(h);
            Label m = Dlg.Text(msgText, textX, msgTop, textW, msgH, Theme.TextSub, Theme.FBody);
            Controls.Add(m);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Bottom;
            footer.Height = footerH;
            footer.BackColor = Theme.Card;
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line)) e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            Controls.Add(footer);

            FlatButton cancel = new FlatButton("取消", ButtonKind.Secondary, IconKind.None, 96, 36);
            cancel.Location = new Point(W - 96 - padX, 14);
            cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            FlatButton ok = new FlatButton(okText, danger ? ButtonKind.Danger : ButtonKind.Primary, IconKind.None,
                Math.Max(108, TextRenderer.MeasureText(okText, Theme.FBody).Width + 48), 36);
            ok.Location = new Point(W - 96 - padX - 10 - ok.Width, 14);
            ok.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ok.Click += delegate { accepted = true; DialogResult = DialogResult.OK; Close(); };
            if (!showCancel)
            {
                cancel.Visible = false;
                ok.Location = new Point(W - ok.Width - padX, 14);
            }
            footer.Controls.Add(cancel);
            footer.Controls.Add(ok);
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }
    // ================================================================
    //  单输入框对话框（返回 null 表示取消）
    // ================================================================
    internal sealed class PromptDialog : Form
    {
        private InputShell input;
        public string Value = null;

        public static string Show(IWin32Window owner, string title, string heading, string label, string initial, string placeholder, string okText, string hint)
        {
            using (PromptDialog d = new PromptDialog(title, heading, label, initial, placeholder, okText, hint))
            {
                d.ShowDialog(owner);
                return d.Value;
            }
        }

        private PromptDialog(string title, string heading, string label, string initial, string placeholder, string okText, string hint)
        {
            Text = title;
            int h = string.IsNullOrEmpty(hint) ? 224 : 252;
            ClientSize = new Size(470, h);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.Card;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel footer = Dlg.Footer(this);
            Controls.Add(Dlg.Heading(heading, 26, 22));
            if (!string.IsNullOrEmpty(label))
                Controls.Add(Dlg.Text(label, 26, 62, 418, 20, Theme.TextSub, Theme.FSmallBold));
            input = InputShell.Single(placeholder, 418, 36);
            input.Location = new Point(26, 84);
            input.Value = initial ?? "";
            Controls.Add(input);
            if (!string.IsNullOrEmpty(hint))
                Controls.Add(Dlg.Text(hint, 26, 128, 418, 20, Theme.TextMuted, Theme.FSmall));

            FlatButton cancel = new FlatButton("取消", ButtonKind.Secondary, IconKind.None, 92, 34);
            cancel.Location = new Point(footer.Width - 92 - 24, 12);
            cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            FlatButton ok = new FlatButton(okText, ButtonKind.Primary, IconKind.None, 96, 34);
            ok.Location = new Point(footer.Width - 92 - 24 - 8 - 96, 12);
            ok.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ok.Click += delegate { Value = input.Value.Trim(); DialogResult = DialogResult.OK; Close(); };
            footer.Controls.Add(cancel);
            footer.Controls.Add(ok);
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += delegate { input.Inner.Focus(); input.Inner.SelectAll(); };
        }
    }

    // ================================================================
    //  方案信息对话框：名称 + 说明
    // ================================================================
    internal sealed class ProfileDialog : Form
    {
        private InputShell nameBox, noteBox;
        public string ProfileName, ProfileNote;

        public static bool Show(IWin32Window owner, string title, string heading, string initialName, string initialNote, string okText, out string name, out string note)
        {
            name = note = null;
            using (ProfileDialog d = new ProfileDialog(title, heading, initialName, initialNote, okText))
            {
                d.ShowDialog(owner);
                if (d.DialogResult == DialogResult.OK)
                {
                    name = d.ProfileName; note = d.ProfileNote;
                    return true;
                }
                return false;
            }
        }

        private ProfileDialog(string title, string heading, string initialName, string initialNote, string okText)
        {
            Text = title;
            ClientSize = new Size(480, 336);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.Card;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel footer = Dlg.Footer(this);
            Controls.Add(Dlg.Heading(heading, 26, 22));
            Controls.Add(Dlg.Text("方案名称", 26, 64, 428, 20, Theme.TextSub, Theme.FSmallBold));
            nameBox = InputShell.Single("例如：公司办公 / 家里 / 开发环境", 428, 36);
            nameBox.Location = new Point(26, 86);
            nameBox.Value = initialName ?? "";
            Controls.Add(nameBox);
            Controls.Add(Dlg.Text("说明（可选）", 26, 134, 428, 20, Theme.TextSub, Theme.FSmallBold));
            noteBox = InputShell.Single("记录这套 hosts 的用途，便于以后识别", 428, 36);
            noteBox.Location = new Point(26, 156);
            noteBox.Value = initialNote ?? "";
            Controls.Add(noteBox);
            Controls.Add(Dlg.Text("方案保存的是 hosts 的完整快照，应用方案会覆盖当前 hosts（应用前自动备份）。", 26, 204, 428, 20, Theme.TextMuted, Theme.FSmall));

            FlatButton cancel = new FlatButton("取消", ButtonKind.Secondary, IconKind.None, 92, 34);
            cancel.Location = new Point(footer.Width - 92 - 24, 12);
            cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            FlatButton ok = new FlatButton(okText, ButtonKind.Primary, IconKind.None, 100, 34);
            ok.Location = new Point(footer.Width - 92 - 24 - 8 - 100, 12);
            ok.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ok.Click += delegate
            {
                string n = nameBox.Value.Trim();
                if (n.Length == 0) { nameBox.Inner.Focus(); return; }
                if (n.Length > 40) n = n.Substring(0, 40);
                ProfileName = n; ProfileNote = noteBox.Value.Trim();
                DialogResult = DialogResult.OK; Close();
            };
            footer.Controls.Add(cancel);
            footer.Controls.Add(ok);
            AcceptButton = ok;
            CancelButton = cancel;
            Shown += delegate { nameBox.Inner.Focus(); nameBox.Inner.SelectAll(); };
        }
    }

    // ================================================================
    //  新增 / 编辑 hosts 条目对话框
    // ================================================================
    internal sealed class EntryDialog : Form
    {
        private InputShell ipBox, hostsBox, noteBox;
        private ToggleSwitch enableSw;
        private Label errLabel;
        public HostsEntry Result;
        private readonly HostsEntry src;

        public static HostsEntry Show(IWin32Window owner, HostsEntry src)
        {
            using (EntryDialog d = new EntryDialog(src))
            {
                d.ShowDialog(owner);
                return d.DialogResult == DialogResult.OK ? d.Result : null;
            }
        }

        private EntryDialog(HostsEntry src)
        {
            this.src = src;
            bool isEdit = src != null;
            Text = isEdit ? "编辑 hosts 条目" : "新增 hosts 条目";
            ClientSize = new Size(560, 540);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Theme.Card;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel footer = Dlg.Footer(this);

            Controls.Add(Dlg.Heading(isEdit ? "编辑 hosts 条目" : "新增 hosts 条目", 26, 20));
            Controls.Add(Dlg.Text("hosts 语法：IP 地址  域名1 域名2 …  # 行内备注", 26, 50, 500, 20, Theme.TextSub, Theme.FSmall));

            Controls.Add(Dlg.Text("IP 地址", 26, 86, 200, 20, Theme.TextSub, Theme.FSmallBold));
            ipBox = InputShell.Single("例如 127.0.0.1 或 0.0.0.0", 350, 36);
            ipBox.Location = new Point(26, 108);
            Controls.Add(ipBox);

            FlatButton pReset = new FlatButton("常用 IP", ButtonKind.Secondary, IconKind.ChevronRight, 112, 36);
            pReset.Location = new Point(384, 108);
            pReset.Click += delegate { ShowIpMenu(pReset); };
            Controls.Add(pReset);

            Controls.Add(Dlg.Text("域名（可填写多个）", 26, 160, 260, 20, Theme.TextSub, Theme.FSmallBold));
            hostsBox = InputShell.Multi("每行一个域名，例如 api.dev.local", 470, 112);
            hostsBox.Location = new Point(26, 182);
            Controls.Add(hostsBox);
            Controls.Add(Dlg.Text("支持用换行、空格、逗号或分号分隔多个域名；hosts 不支持 * 通配符。", 26, 300, 508, 20, Theme.TextMuted, Theme.FSmall));

            Controls.Add(Dlg.Text("备注（可选）", 26, 330, 260, 20, Theme.TextSub, Theme.FSmallBold));
            noteBox = InputShell.Single("例如：公司内网 OA / 本机调试用", 470, 36);
            noteBox.Location = new Point(26, 352);
            Controls.Add(noteBox);

            enableSw = new ToggleSwitch();
            enableSw.Location = new Point(26, 408);
            enableSw.Checked = isEdit ? src.Enabled : true;
            Controls.Add(enableSw);
            Controls.Add(Dlg.Text("启用此条目（关闭后以 # 注释保存，不生效）", 78, 408, 400, 22, Theme.TextMain, Theme.FBody));

            errLabel = Dlg.Text("", 26, 440, 508, 22, Theme.Danger, Theme.FSmall);
            Controls.Add(errLabel);

            FlatButton cancel = new FlatButton("取消", ButtonKind.Secondary, IconKind.None, 92, 34);
            cancel.Location = new Point(footer.Width - 92 - 24, 12);
            cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            FlatButton ok = new FlatButton(isEdit ? "保存修改" : "添加条目", ButtonKind.Primary, IconKind.None, 108, 34);
            ok.Location = new Point(footer.Width - 92 - 24 - 8 - 108, 12);
            ok.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            ok.Click += delegate { TryAccept(); };
            footer.Controls.Add(cancel);
            footer.Controls.Add(ok);
            AcceptButton = ok;
            CancelButton = cancel;

            if (isEdit)
            {
                ipBox.Value = src.IP;
                hostsBox.Value = string.Join("\r\n", src.Hosts.ToArray());
                noteBox.Value = src.Comment;
            }
            Shown += delegate { ipBox.Inner.Focus(); ipBox.Inner.SelectAll(); };
        }

        private void ShowIpMenu(Control anchor)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            string[][] items = new string[][] {
                new string[] { "127.0.0.1　本机回环（开发调试）", "127.0.0.1" },
                new string[] { "0.0.0.0　黑洞地址（屏蔽域名）", "0.0.0.0" },
                new string[] { "::1　IPv6 本机回环", "::1" },
                new string[] { "::　IPv6 黑洞地址", "::" },
                new string[] { "192.168.1.10　局域网示例", "192.168.1.10" }
            };
            foreach (string[] it in items)
            {
                string ip = it[1];
                ToolStripMenuItem mi = new ToolStripMenuItem(it[0]);
                mi.Click += delegate { ipBox.Value = ip; ipBox.Inner.Focus(); ipBox.Inner.SelectionStart = ipBox.Inner.TextLength; };
                m.Items.Add(mi);
            }
            Ui.StyleMenu(m);
            m.Show(anchor, new Point(0, anchor.Height + 2));
        }

        private void TryAccept()
        {
            string ip = ipBox.Value.Trim();
            if (ip.Length == 0) { SetError("请填写 IP 地址。"); ipBox.Inner.Focus(); return; }
            if (!HostsDocument.IsValidIP(ip))
            {
                SetError(ip.IndexOf(':') >= 0 ? "IPv6 地址格式不正确，示例：::1 或 fe80::1。" : "IPv4 地址格式不正确，应为 0-255 的四段数字，例如 127.0.0.1。");
                ipBox.Inner.Focus(); ipBox.Inner.SelectAll(); return;
            }
            List<string> hosts = HostsDocument.SplitHostTokens(hostsBox.Value);
            if (hosts.Count == 0) { SetError("请至少填写一个域名。"); hostsBox.Inner.Focus(); return; }
            foreach (string h0 in hosts)
            {
                string h = h0;
                if (h.IndexOf('*') >= 0)
                {
                    SetError("域名「" + h + "」包含通配符 *，hosts 文件不支持通配符，请写出具体域名。");
                    hostsBox.Inner.Focus(); return;
                }
                if (!HostsDocument.IsValidHostName(h))
                {
                    SetError("域名「" + h + "」格式不正确（只能包含字母、数字、连字符、下划线和点，且不能以点或连字符开头结尾）。");
                    hostsBox.Inner.Focus(); return;
                }
            }
            HostsEntry e = new HostsEntry();
            e.Enabled = enableSw.Checked;
            e.IP = ip;
            e.Hosts = hosts;
            e.Comment = noteBox.Value.Trim();
            e.LineNo = src != null ? src.LineNo : -1;
            Result = e;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void SetError(string msg)
        {
            errLabel.Text = msg;
        }
    }

    // ================================================================
    //  纯文本查看对话框（查看备份内容 / 模板内容）
    // ================================================================
    internal sealed class TextViewDialog : Form
    {
        public static void Show(IWin32Window owner, string title, string heading, string subtitle, string content)
        {
            using (TextViewDialog d = new TextViewDialog(title, heading, subtitle, content))
                d.ShowDialog(owner);
        }

        private TextViewDialog(string title, string heading, string subtitle, string content)
        {
            Text = title;
            ClientSize = new Size(820, 600);
            MinimumSize = new Size(560, 400);
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = true;
            MinimizeBox = false;
            BackColor = Theme.Card;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel footer = Dlg.Footer(this);
            Controls.Add(Dlg.Heading(heading, 24, 18));
            Controls.Add(Dlg.Text(subtitle, 24, 48, 760, 20, Theme.TextSub, Theme.FSmall));

            RichTextBox rtb = new RichTextBox();
            rtb.BorderStyle = BorderStyle.FixedSingle;
            rtb.BackColor = Theme.CardAlt;
            rtb.ForeColor = Theme.TextMain;
            rtb.Font = Theme.FMono;
            rtb.ReadOnly = true;
            rtb.WordWrap = false;
            rtb.DetectUrls = false;
            rtb.Location = new Point(24, 78);
            rtb.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            rtb.Size = new Size(ClientSize.Width - 48, ClientSize.Height - 78 - 58 - 16);
            rtb.Text = content ?? "";
            Controls.Add(rtb);

            FlatButton close = new FlatButton("关闭", ButtonKind.Secondary, IconKind.None, 92, 34);
            close.Location = new Point(footer.Width - 92 - 24, 12);
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            close.DialogResult = DialogResult.OK;
            footer.Controls.Add(close);
            AcceptButton = close;
            CancelButton = close;
        }
    }

    // ================================================================
    //  差异对比对话框（当前 hosts  vs  备份 / 方案）
    // ================================================================
    internal sealed class DiffDialog : Form
    {
        public static void Show(IWin32Window owner, string title, string leftTitle, string leftText, string rightTitle, string rightText)
        {
            using (DiffDialog d = new DiffDialog(title, leftTitle, leftText, rightTitle, rightText))
                d.ShowDialog(owner);
        }

        private DiffDialog(string title, string leftTitle, string leftText, string rightTitle, string rightText)
        {
            Text = title;
            ClientSize = new Size(980, 650);
            MinimumSize = new Size(640, 420);
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MaximizeBox = true;
            MinimizeBox = false;
            BackColor = Theme.Card;
            Font = Theme.FBody;
            ForeColor = Theme.TextMain;
            AutoScaleMode = AutoScaleMode.None;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel footer = Dlg.Footer(this);
            Controls.Add(Dlg.Heading(title, 24, 16));
            Label sub = Dlg.Text("红底 “−” 行：仅在【" + leftTitle + "】中；绿底 “+” 行：仅在【" + rightTitle + "】中。", 24, 48, 900, 20, Theme.TextSub, Theme.FSmall);
            Controls.Add(sub);

            RichTextBox rtb = new RichTextBox();
            rtb.BorderStyle = BorderStyle.FixedSingle;
            rtb.BackColor = Theme.Card;
            rtb.ForeColor = Theme.TextMain;
            rtb.Font = Theme.FMono;
            rtb.ReadOnly = true;
            rtb.WordWrap = false;
            rtb.DetectUrls = false;
            rtb.Location = new Point(24, 78);
            rtb.Size = new Size(ClientSize.Width - 48, ClientSize.Height - 78 - 58 - 16);
            rtb.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(rtb);

            string[] a = SplitLines(leftText);
            string[] b = SplitLines(rightText);
            List<string[]> ops = ComputeDiff(a, b);
            int added = 0, removed = 0, same = 0;
            rtb.SuspendLayout();
            foreach (string[] op in ops)
            {
                string tag = op[0], line = op[1];
                string prefix = tag == "+" ? "+ " : (tag == "-" ? "- " : "  ");
                string shown = prefix + line;
                int start = rtb.TextLength;
                rtb.AppendText(shown + "\n");
                rtb.Select(start, shown.Length);
                int count = shown.Length + 1;
                if (tag == "+") { rtb.SelectionBackColor = Theme.OkSoft; rtb.SelectionColor = Color.FromArgb(17, 122, 56); added++; }
                else if (tag == "-") { rtb.SelectionBackColor = Theme.DangerSoft; rtb.SelectionColor = Color.FromArgb(180, 40, 36); removed++; }
                else { rtb.SelectionBackColor = Theme.Card; rtb.SelectionColor = Theme.TextSub; same++; }
                rtb.Select(start + count - 1, 1);
                rtb.SelectionBackColor = Theme.Card;
            }
            rtb.Select(0, 0);
            rtb.ResumeLayout();
            sub.Text = "红底 “−” 行：仅在【" + leftTitle + "】中（" + removed + " 行）；绿底 “+” 行：仅在【" + rightTitle + "】中（" + added + " 行）；其余 " + same + " 行相同。";

            FlatButton close = new FlatButton("关闭", ButtonKind.Secondary, IconKind.None, 92, 34);
            close.Location = new Point(footer.Width - 92 - 24, 12);
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            close.DialogResult = DialogResult.OK;
            footer.Controls.Add(close);
            AcceptButton = close;
            CancelButton = close;
        }

        private static string[] SplitLines(string text)
        {
            if (text == null) return new string[0];
            string t = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (t.EndsWith("\n")) t = t.Substring(0, t.Length - 1);
            if (t.Length == 0) return new string[0];
            return t.Split('\n');
        }

        // 简单 LCS 行差异：返回 [标记, 行文本] 列表
        private static List<string[]> ComputeDiff(string[] a, string[] b)
        {
            List<string[]> ops = new List<string[]>();
            int n = a.Length, m = b.Length;
            if ((long)n * m > 6000000L)
            {
                foreach (string l in a) ops.Add(new string[] { "-", l });
                foreach (string l in b) ops.Add(new string[] { "+", l });
                return ops;
            }
            int[,] dp = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    dp[i, j] = a[i].TrimEnd() == b[j].TrimEnd() ? dp[i + 1, j + 1] + 1 : Math.Max(dp[i + 1, j], dp[i, j + 1]);
            int x = 0, y = 0;
            while (x < n && y < m)
            {
                if (a[x].TrimEnd() == b[y].TrimEnd()) { ops.Add(new string[] { " ", a[x] }); x++; y++; }
                else if (dp[x + 1, y] >= dp[x, y + 1]) { ops.Add(new string[] { "-", a[x] }); x++; }
                else { ops.Add(new string[] { "+", b[y] }); y++; }
            }
            while (x < n) { ops.Add(new string[] { "-", a[x] }); x++; }
            while (y < m) { ops.Add(new string[] { "+", b[y] }); y++; }
            return ops;
        }
    }
}
