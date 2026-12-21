// 统一风格弹窗（浅色蓝白 + 直角，替代系统灰底 MessageBox）：提示 / 警告 / 确认 / 完成
// 用法与 MessageBox.Show 相同，返回 DialogResult：
//   UiMsg.Show(this, "请先填设备 IP。", "提示");
//   DialogResult r = UiMsg.Show(this, "是否继续？", "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScanToPc
{
    internal static class UiMsg
    {
        public static DialogResult Show(string text) { return Show(null, text, "提示", MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window owner, string text) { return Show(owner, text, "提示", MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string title) { return Show(null, text, title, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window owner, string text, string title) { return Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string title, MessageBoxButtons buttons) { return Show(null, text, title, buttons, MessageBoxIcon.None); }
        public static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons) { return Show(owner, text, title, buttons, MessageBoxIcon.None); }
        public static DialogResult Show(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon) { return Show(null, text, title, buttons, icon); }
        public static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            using (MsgDialog f = new MsgDialog(text, title, buttons, icon))
            {
                if (owner != null) return f.ShowDialog(owner);
                return f.ShowDialog();
            }
        }
    }

    internal class MsgDialog : Form
    {
        private readonly string _title, _text, _glyph;
        private readonly Color _accent;
        private readonly MessageBoxButtons _buttons;
        private readonly Font _titleFont = new Font("Microsoft YaHei", 11F, FontStyle.Bold);
        private readonly Font _bodyFont = new Font("Microsoft YaHei", 10F);
        private readonly Font _glyphFont = new Font("Microsoft YaHei", 13F, FontStyle.Bold);
        private readonly Font _btnFont = new Font("Microsoft YaHei", 9.5F);
        private readonly Font _btnFontB = new Font("Microsoft YaHei", 9.5F, FontStyle.Bold);
        private const int Pad = 24, HeaderH = 56, IconBox = 32, BtnW = 112, BtnH = 38, BtnGap = 10;
        private int _msgTop, _msgH;
        private DialogResult _cancelResult = DialogResult.Cancel;
        private FlatBtn _primary;

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public MsgDialog(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            _text = string.IsNullOrEmpty(text) ? "" : text;
            _title = string.IsNullOrEmpty(title) ? "提示" : title;
            _buttons = buttons;
            switch (icon)
            {
                case MessageBoxIcon.Warning: _accent = Th.Warn; _glyph = "!"; break;
                case MessageBoxIcon.Error: _accent = Th.Danger; _glyph = "×"; break;
                case MessageBoxIcon.Question: _accent = Th.Primary; _glyph = "?"; break;
                default: _accent = Th.Primary; _glyph = "i"; break;
            }

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Th.Card;
            Font = _bodyFont;
            KeyPreview = true;

            /* ---------- 量尺寸：宽 420~560，随文字自适应，长文自动换行 ---------- */
            int lineW = 0;
            foreach (string para in _text.Split('\n'))
            {
                string p = para.TrimEnd('\r');
                if (p.Length == 0) continue;
                Size s = TextRenderer.MeasureText(p, _bodyFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                if (s.Width > lineW) lineW = s.Width;
            }
            int titleW = TextRenderer.MeasureText(_title, _titleFont, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding).Width;
            int W = Math.Max(420, Math.Min(560, Math.Max(lineW + Pad * 2, titleW + Pad + IconBox + 14 + 56)));
            int textMaxW = W - Pad * 2;
            Size block = TextRenderer.MeasureText(_text, _bodyFont, new Size(textMaxW, 10000), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            _msgTop = HeaderH + 18;
            _msgH = Math.Max(24, block.Height);
            int H = _msgTop + _msgH + 22 + BtnH + Pad;
            ClientSize = new Size(W, H);

            /* ---------- 右上角关闭 ✕ ---------- */
            FlatBtn bClose = new FlatBtn("✕");
            bClose.Bounds = new Rectangle(W - Pad - 30 + 4, 13, 30, 30);
            bClose.Fill = Th.Card; bClose.Border = Color.FromArgb(0, 0, 0, 0); bClose.TextColor = Th.TextSub;
            bClose.Font = new Font("Microsoft YaHei", 10F);
            bClose.Click += delegate
            {
                DialogResult = _cancelResult;
                Close();
            };
            Controls.Add(bClose);

            /* ---------- 底部按钮（从右往左摆，主按钮在最右） ---------- */
            int right = W - Pad;
            int by = H - Pad - BtnH;
            FlatBtn cancelBtn = null;
            switch (_buttons)
            {
                case MessageBoxButtons.OKCancel:
                    cancelBtn = AddButton("取消", DialogResult.Cancel, false, ref right, by);
                    AddButton("确定", DialogResult.OK, true, ref right, by);
                    _cancelResult = DialogResult.Cancel;
                    break;
                case MessageBoxButtons.YesNo:
                    cancelBtn = AddButton("否", DialogResult.No, false, ref right, by);
                    AddButton("是", DialogResult.Yes, true, ref right, by);
                    _cancelResult = DialogResult.No;
                    break;
                case MessageBoxButtons.YesNoCancel:
                    cancelBtn = AddButton("取消", DialogResult.Cancel, false, ref right, by);
                    AddButton("否", DialogResult.No, false, ref right, by);
                    AddButton("是", DialogResult.Yes, true, ref right, by);
                    _cancelResult = DialogResult.Cancel;
                    break;
                case MessageBoxButtons.RetryCancel:
                    cancelBtn = AddButton("取消", DialogResult.Cancel, false, ref right, by);
                    AddButton("重试", DialogResult.Retry, true, ref right, by);
                    _cancelResult = DialogResult.Cancel;
                    break;
                case MessageBoxButtons.AbortRetryIgnore:
                    cancelBtn = AddButton("忽略", DialogResult.Ignore, false, ref right, by);
                    AddButton("重试", DialogResult.Retry, false, ref right, by);
                    AddButton("中止", DialogResult.Abort, true, ref right, by);
                    _cancelResult = DialogResult.Abort;
                    break;
                default:
                    AddButton("确定", DialogResult.OK, true, ref right, by);
                    _cancelResult = DialogResult.OK;
                    break;
            }
            if (cancelBtn != null) CancelButton = cancelBtn;
            if (_primary != null) AcceptButton = _primary;
        }

        private FlatBtn AddButton(string text, DialogResult result, bool primary, ref int right, int by)
        {
            FlatBtn b = new FlatBtn(text);
            b.Bounds = new Rectangle(right - BtnW, by, BtnW, BtnH);
            if (primary)
            {
                b.Fill = Th.Primary; b.Border = Th.Primary; b.TextColor = Th.TextMain;
                b.Font = _btnFontB;
                AcceptButton = b;
                _primary = b;
            }
            else
            {
                b.Fill = Th.Card; b.Border = Th.Line; b.TextColor = Th.TextMain;
                b.Font = _btnFont;
            }
            b.DialogResult = result;
            Controls.Add(b);
            right -= BtnW + BtnGap;
            return b;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;   // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            if (Owner != null && Owner.Width > 0) area = Owner.Bounds;
            int x = area.X + (area.Width - Width) / 2;
            int y = area.Y + (area.Height - Height) / 2;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            if (x < wa.X) x = wa.X;
            if (x + Width > wa.Right) x = wa.Right - Width;
            if (y < wa.Y) y = wa.Y;
            if (y + Height > wa.Bottom) y = wa.Bottom - Height;
            Location = new Point(x, y);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_primary != null) ActiveControl = _primary;   // 初始焦点落在主按钮上：Enter=主按钮
        }

        // 键盘：Esc = 取消项，Enter = 主按钮（不依赖焦点在哪个按钮上）
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                DialogResult = _cancelResult;
                Close();
                return true;
            }
            if (keyData == Keys.Enter && _primary != null)
            {
                _primary.PerformClick();
                return true;
            }
            return base.ProcessDialogKey(keyData);
        }

        // 点右上 ✕ 或按 Alt+F4 走这里：按弹窗自己的“取消项”返回（YesNo→否，OK→确定），
        // 而不是 .NET 模态窗默认的 Cancel。
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0010)
            {
                if (DialogResult == DialogResult.None) DialogResult = _cancelResult;
                if (Modal)
                {
                    Hide();          // 隐藏后 ShowDialog 的模态循环退出，返回上面设定的 DialogResult
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (DialogResult == DialogResult.None) DialogResult = _cancelResult;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(Handle, 0x00A1, (IntPtr)2, IntPtr.Zero);   // WM_NCLBUTTONDOWN + HTCAPTION → 拖动窗口
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None;
            g.Clear(Th.Card);

            // 头部：图标方块 + 标题
            Rectangle ib = new Rectangle(Pad, 12, IconBox, IconBox);
            using (SolidBrush b = new SolidBrush(Th.Mix(_accent, Color.White, 0.86))) g.FillRectangle(b, ib);
            TextRenderer.DrawText(g, _glyph, _glyphFont, ib, _accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            Rectangle tr = new Rectangle(Pad + IconBox + 14, 0, Width - (Pad + IconBox + 14) - 56, HeaderH);
            TextRenderer.DrawText(g, _title, _titleFont, tr, Th.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // 头部分隔线
            using (Pen pen = new Pen(Th.Line)) g.DrawLine(pen, 0, HeaderH, Width, HeaderH);

            // 正文
            Rectangle mr = new Rectangle(Pad, _msgTop, Width - Pad * 2, _msgH + 6);
            TextRenderer.DrawText(g, _text, _bodyFont, mr, Th.TextMain, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

            // 外框（直角）
            using (Pen pen = new Pen(Th.Line)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }
}
