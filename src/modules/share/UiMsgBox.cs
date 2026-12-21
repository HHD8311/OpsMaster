using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ShareManager
{
    // 统一风格的消息框：替代系统 MessageBox，浅色直角风格 + 自绘图标 + 扁平按钮
    // 用法与 MessageBox.Show 完全一致（提示/警告/确认），返回 DialogResult
    static class UiMsg
    {
        public static DialogResult Show(string text)
        { return Core(null, text, "", MessageBoxButtons.OK, MessageBoxIcon.Information); }

        public static DialogResult Show(string text, string caption)
        { return Core(null, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Information); }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons)
        { return Core(null, text, caption, buttons, MessageBoxIcon.Information); }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        { return Core(null, text, caption, buttons, icon); }

        public static DialogResult Show(IWin32Window owner, string text)
        { return Core(owner, text, "", MessageBoxButtons.OK, MessageBoxIcon.Information); }

        public static DialogResult Show(IWin32Window owner, string text, string caption)
        { return Core(owner, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Information); }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons)
        { return Core(owner, text, caption, buttons, MessageBoxIcon.Information); }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        { return Core(owner, text, caption, buttons, icon); }

        static DialogResult Core(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            if (string.IsNullOrEmpty(caption)) caption = "提示";
            if (owner == null)
            {
                Form act = Form.ActiveForm;
                if (act != null && act.Visible) owner = act;
            }
            using (MsgForm f = new MsgForm(text ?? "", caption, buttons, icon))
            {
                if (owner != null)
                {
                    try { return f.ShowDialog(owner); }
                    catch { }
                }
                return f.ShowDialog();
            }
        }
    }

    class MsgForm : Form
    {
        string msgText;
        MessageBoxButtons buttons;
        MessageBoxIcon kind;

        public MsgForm(string text, string caption, MessageBoxButtons btn, MessageBoxIcon icon)
        {
            msgText = text ?? "";
            buttons = btn;
            kind = icon;

            Text = caption;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            Font = new Font("Microsoft YaHei", 9F);
            KeyPreview = true;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Build();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.C)
            {
                try { Clipboard.SetText(msgText); } catch { }
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Escape && CancelButton == null)
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            base.OnKeyDown(e);
        }

        void Build()
        {
            Font textFont = new Font("Microsoft YaHei", 9.5F);
            Font btnFont = new Font("Microsoft YaHei", 9F);
            const int padL = 24, padR = 24, padT = 24;
            const int iconSz = 44, gap = 16;
            const int minTextW = 300, maxTextW = 424;

            // 按最长一行决定宽度；超长自动换行，短消息保持最小宽度
            string norm = msgText.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] lines = norm.Split('\n');
            int widest = 0;
            foreach (string ln in lines)
            {
                string s2 = ln.Length == 0 ? " " : ln;
                int w = TextRenderer.MeasureText(s2, textFont, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                if (w > widest) widest = w;
            }
            int textW = widest;
            if (textW > maxTextW) textW = maxTextW;
            if (textW < minTextW) textW = minTextW;

            Size ms = TextRenderer.MeasureText(msgText.Length == 0 ? " " : msgText, textFont,
                new Size(textW, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
            int textH = ms.Height + 4;

            int iconTop = padT + 2;
            int textTop = padT;
            if (textH < iconSz) textTop = padT + (iconSz - textH) / 2 + 1;
            int bodyBottom = Math.Max(iconTop + iconSz, textTop + textH);

            int formW = padL + iconSz + gap + textW + padR;
            int divY = bodyBottom + 20;
            int btnTop = divY + 17;
            const int btnH = 34, btnW = 88;
            int formH = btnTop + btnH + 18;
            ClientSize = new Size(formW, formH);

            MsgIcon ic = new MsgIcon(kind);
            ic.SetBounds(padL, iconTop, iconSz, iconSz);

            Label lbl = new Label();
            lbl.Text = msgText;
            lbl.UseMnemonic = false;
            lbl.AutoSize = false;
            lbl.Font = textFont;
            lbl.ForeColor = Theme.TextMain;
            lbl.BackColor = Theme.Bg;
            lbl.SetBounds(padL + iconSz + gap, textTop, textW + 6, textH + 2);

            Panel div = new Panel();
            div.BackColor = Theme.Line;
            div.SetBounds(0, divY, formW, 1);

            // 按钮：主按钮在左（确定），次按钮在右（取消），与其它窗口右下角布局一致
            string primaryText = "确定";
            DialogResult primaryRes = DialogResult.OK;
            string secondText = null;
            DialogResult secondRes = DialogResult.Cancel;

            if (buttons == MessageBoxButtons.OKCancel)
            {
                primaryText = "确定"; primaryRes = DialogResult.OK;
                secondText = "取消"; secondRes = DialogResult.Cancel;
            }
            else if (buttons == MessageBoxButtons.YesNo)
            {
                primaryText = "确定"; primaryRes = DialogResult.Yes;
                secondText = "取消"; secondRes = DialogResult.No;
            }
            else if (buttons == MessageBoxButtons.YesNoCancel)
            {
                primaryText = "确定"; primaryRes = DialogResult.Yes;
                secondText = "取消"; secondRes = DialogResult.Cancel;
            }

            FlatButton bPrimary = new FlatButton();
            bPrimary.Text = primaryText;
            bPrimary.Font = btnFont;
            bPrimary.Fill = Theme.Primary;
            bPrimary.Border = Theme.Primary;
            bPrimary.TextColor = Color.White;
            bPrimary.DialogResult = primaryRes;
            bPrimary.Click += delegate { Close(); };

            FlatButton bSecond = null;
            if (secondText != null)
            {
                bSecond = new FlatButton();
                bSecond.Text = secondText;
                bSecond.Font = btnFont;
                bSecond.DialogResult = secondRes;
                bSecond.Click += delegate { Close(); };
            }

            if (bSecond != null)
            {
                bPrimary.SetBounds(formW - padR - btnW - 10 - btnW, btnTop, btnW, btnH);
                bSecond.SetBounds(formW - padR - btnW, btnTop, btnW, btnH);
            }
            else
            {
                bPrimary.SetBounds(formW - padR - btnW, btnTop, btnW, btnH);
            }

            AcceptButton = bPrimary;
            if (bSecond != null) CancelButton = bSecond;

            Controls.Add(ic);
            Controls.Add(lbl);
            Controls.Add(div);
            Controls.Add(bPrimary);
            if (bSecond != null) Controls.Add(bSecond);
        }
    }

    // 消息框左侧的圆形图标（蓝=i 提示/询问，橙=! 警告，红=× 错误）
    class MsgIcon : Control
    {
        MessageBoxIcon kind;

        public MsgIcon(MessageBoxIcon k)
        {
            kind = k;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);

            int s = Math.Min(Width, Height);
            RectangleF c = new RectangleF((Width - s) / 2f, (Height - s) / 2f, s, s);
            float cx = c.X + s / 2f, cy = c.Y + s / 2f;

            bool isWarn = kind == MessageBoxIcon.Warning || kind == MessageBoxIcon.Exclamation;
            bool isErr = kind == MessageBoxIcon.Error || kind == MessageBoxIcon.Stop || kind == MessageBoxIcon.Hand;
            bool isQ = kind == MessageBoxIcon.Question;

            Color soft, main;
            if (isWarn) { soft = Color.FromArgb(254, 245, 224); main = Color.FromArgb(212, 136, 6); }
            else if (isErr) { soft = Theme.DangerFill; main = Theme.Danger; }
            else { soft = Theme.SoftFill; main = Theme.Primary; }

            using (SolidBrush b = new SolidBrush(soft)) g.FillEllipse(b, c);

            if (isWarn)
            {
                using (Pen p = new Pen(main, 3.2f))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, cx, cy - 12f, cx, cy + 2f);
                }
                using (SolidBrush b = new SolidBrush(main))
                    g.FillEllipse(b, cx - 2.4f, cy + 7f, 4.8f, 4.8f);
            }
            else if (isErr)
            {
                using (Pen p = new Pen(main, 3.2f))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, cx - 8f, cy - 8f, cx + 8f, cy + 8f);
                    g.DrawLine(p, cx + 8f, cy - 8f, cx - 8f, cy + 8f);
                }
            }
            else if (isQ)
            {
                using (Font f = new Font("Segoe UI", 16F, FontStyle.Bold))
                using (SolidBrush b = new SolidBrush(main))
                {
                    StringFormat sf = new StringFormat();
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("?", f, b, new RectangleF(c.X, c.Y - 1.5f, s, s), sf);
                    sf.Dispose();
                }
            }
            else
            {
                using (SolidBrush b = new SolidBrush(main))
                    g.FillEllipse(b, cx - 2.4f, cy - 13f, 4.8f, 4.8f);
                using (Pen p = new Pen(main, 3.2f))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, cx, cy - 4f, cx, cy + 11f);
                }
            }
        }
    }
}
