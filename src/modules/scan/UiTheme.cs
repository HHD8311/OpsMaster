// 浅色蓝白主题（与「融合程序 / Windows共享管理器」同一套配色，直角无圆角）
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ScanToPc
{
    internal static class Th
    {
        public static Color Bg { get { return Fusion.Pal.Bg; } }      // #F3F7FE 整窗底（淡蓝）
        public static Color BgDeep { get { return Fusion.Pal.Card; } }  // 日志区底色
        public static Color Card { get { return Fusion.Pal.Card; } }    // 纯白卡片
        public static Color Card2 { get { return Fusion.Pal.Card2; } }
        public static Color Line { get { return Fusion.Pal.Line; } }    // #E1E9F7 描边
        public static Color LineSoft { get { return Fusion.Pal.LineSoft; } }
        public static Color TextMain { get { return Fusion.Pal.Text; } }   // #161920
        public static Color TextSub { get { return Fusion.Pal.Sub; } } // #6B7280
        public static Color LogText { get { return Fusion.Pal.DarkText; } }    // #3C424E 日志文字
        public static Color Primary { get { return Fusion.Pal.Primary; } }  // #2F6BFF 主蓝
        public static Color PrimaryDeep { get { return Fusion.Pal.PrimaryDeep; } }
        public static Color Input { get { return Fusion.Pal.Input; } }
        public static Color Hover { get { return Fusion.Pal.Hover; } }   // #EDF2FF
        public static Color Accent { get { return Fusion.Pal.Accent; } }
        public static Color Ok { get { return Fusion.Pal.Ok; } }
        public static Color Warn { get { return Fusion.Pal.Warn; } }
        public static Color Danger { get { return Fusion.Pal.Danger; } }

        /// <summary>圆角路径；radius=0 时就是直角矩形</summary>
        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0 || d > r.Width || d > r.Height) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Rectangle r, int radius, Color fill, Color border)
        {
            using (GraphicsPath gp = Round(r, radius))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, gp);
                if (border.A > 0)
                    using (Pen pen = new Pen(border)) g.DrawPath(pen, gp);
            }
        }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb(a.A,
                (int)(a.R * (1 - t) + b.R * t),
                (int)(a.G * (1 - t) + b.G * t),
                (int)(a.B * (1 - t) + b.B * t));
        }
    }

    /// <summary>白卡片（圆角 10，带左上角标题）</summary>
    internal class CardPanel : Panel
    {
        public int Radius = 10;
        public Color Fill = Th.Card;
        public Color Border = Th.Line;
        public string Title = "";
        public string TitleHint = "";
        public int PadX = 20;
        public Action<Graphics> ExtraPaint;

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Th.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Fill);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath gp = Th.Round(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(Fill)) e.Graphics.FillPath(b, gp);
                using (Pen pen = new Pen(Border)) e.Graphics.DrawPath(pen, gp);
            }
            if (Title.Length > 0)
            {
                using (Font f = new Font("Microsoft YaHei", 10.5F, FontStyle.Bold))
                using (SolidBrush b = new SolidBrush(Th.TextMain))
                    e.Graphics.DrawString(Title, f, b, PadX, 14);
                if (TitleHint.Length > 0)
                {
                    Size sz = TextRenderer.MeasureText(Title, new Font("Microsoft YaHei", 10.5F, FontStyle.Bold));
                    using (Font f2 = new Font("Microsoft YaHei", 8.5F))
                    using (SolidBrush b2 = new SolidBrush(Th.TextSub))
                        e.Graphics.DrawString(TitleHint, f2, b2, PadX + sz.Width + 10, 19);
                }
            }
            if (ExtraPaint != null) ExtraPaint(e.Graphics);
        }
    }

    /// <summary>扁平按钮（圆角 8）</summary>
    internal class FlatBtn : Button
    {
        public Color Fill = Th.Card;
        public Color Border = Th.Line;
        public Color TextColor = Th.TextMain;
        public int Radius = 8;
        public bool LeftAlign = false;
        public bool HasArrow = false;
        bool hover, down;

        public FlatBtn(string text)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei", 9.5F);
            Height = 34;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Th.Bg);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Fill, border = Border, txt = TextColor;
            if (!Enabled) { fill = Th.Card2; border = Th.LineSoft; txt = Th.TextSub; }
            else if (down) fill = Th.Mix(fill, Color.Black, 0.11);
            else if (hover) fill = Th.Mix(fill, Color.Black, 0.05);
            using (GraphicsPath gp = Th.Round(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(fill)) e.Graphics.FillPath(b, gp);
                if (border.A > 0) using (Pen pen = new Pen(border)) e.Graphics.DrawPath(pen, gp);
            }
            if (LeftAlign)
            {
                Rectangle tr = new Rectangle(r.X + 12, r.Y, r.Width - 34, r.Height);
                TextRenderer.DrawText(e.Graphics, Text, Font, tr, txt,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (HasArrow)
                {
                    using (SolidBrush b = new SolidBrush(Th.TextSub))
                    using (Font fa = new Font("Microsoft YaHei", 9F))
                        e.Graphics.DrawString("▾", fa, b, Width - 22, (Height - 18) / 2);
                }
            }
            else
            {
                TextRenderer.DrawText(e.Graphics, Text, Font, r, txt,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>浅色下拉菜单配色</summary>
    internal class MenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Th.Card; } }
        public override Color MenuBorder { get { return Th.Line; } }
        public override Color MenuItemBorder { get { return Th.Hover; } }
        public override Color MenuItemSelected { get { return Th.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Th.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Th.Hover; } }
        public override Color ImageMarginGradientBegin { get { return Th.Card; } }
        public override Color ImageMarginGradientMiddle { get { return Th.Card; } }
        public override Color ImageMarginGradientEnd { get { return Th.Card; } }
        public override Color SeparatorDark { get { return Th.Line; } }
        public override Color SeparatorLight { get { return Th.Card; } }
    }

    /// <summary>直角输入框：外壳自绘，内嵌无边框 TextBox</summary>
    internal class InputBox : Panel
    {
        public TextBox Box;
        bool focus;

        public InputBox(string text, int width, int height)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Th.Card;
            Width = width; Height = height;
            Box = new TextBox();
            Box.Text = text;
            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = Th.Input;
            Box.ForeColor = Th.TextMain;
            Box.Font = new Font("Microsoft YaHei", 10F);
            Box.Enter += delegate { focus = true; Invalidate(); };
            Box.Leave += delegate { focus = false; Invalidate(); };
            Controls.Add(Box);
            LayoutBox();
        }

        public new string Text
        {
            get { return Box.Text; }
            set { Box.Text = value; }
        }

        public bool Password
        {
            set { Box.UseSystemPasswordChar = value; }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBox();
        }

        private void LayoutBox()
        {
            if (Box == null) return;
            int x = 11;
            Box.SetBounds(x, Math.Max(2, (Height - Box.PreferredHeight) / 2 + 1), Width - x * 2, Box.PreferredHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Th.Card);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(Th.Input)) e.Graphics.FillRectangle(b, r);
            using (Pen pen = new Pen(focus ? Th.Accent : Th.Line))
                e.Graphics.DrawRectangle(pen, r);
        }
    }

    /// <summary>右侧信息标签（直角白底描边，参考共享管理器右上角的“本机 IP”块）</summary>
    internal class PillLabel : Control
    {
        public PillLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Th.Card;
            ForeColor = Th.TextSub;
            Font = new Font("Microsoft YaHei", 9F);
            Height = 30;
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Th.Card);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(Th.Card)) e.Graphics.FillRectangle(b, r);
            using (Pen pen = new Pen(Th.Line)) e.Graphics.DrawRectangle(pen, r);
            TextRenderer.DrawText(e.Graphics, Text, Font, r, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
