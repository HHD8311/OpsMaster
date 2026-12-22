using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;


namespace NetPilot
{
    // ================================================================
    //  配色 / 字体（浅色极简风：白卡片 + 浅灰底 + 品牌蓝，直角边框）
    // ================================================================
    internal static class Theme
    {
        public static Color Bg { get { return Fusion.Pal.Bg; } }        // #F5F6F8 整窗底
        public static Color Card { get { return Fusion.Pal.Card; } }                        // 卡片 / 标题栏
        public static Color CardAlt { get { return Fusion.Pal.CardAlt; } }   // 内嵌浅底 / 斑马纹
        public static Color Line { get { return Fusion.Pal.Line; } }      // #E4E7EC 描边
        public static Color LineSoft { get { return Fusion.Pal.LineSoft; } }  // 极淡分割线
        public static Color LineInput { get { return Fusion.Pal.Line; } } // 输入框边
        public static Color TextMain { get { return Fusion.Pal.Text; } }     // #1D2129
        public static Color TextSub { get { return Fusion.Pal.Sub; } }   // #737A85
        public static Color TextMuted { get { return Fusion.Pal.Sub; } } // #9AA1AB
        public static Color Primary { get { return Fusion.Pal.Primary; } }    // #2B6BF0
        public static Color PrimaryHover { get { return Fusion.Pal.PrimaryDeep; } }
        public static Color PrimaryPress { get { return Fusion.Pal.PrimaryDeep; } }
        public static Color PrimarySoft { get { return Fusion.Pal.Sel; } } // 选中浅蓝底
        public static Color PrimaryBorder { get { return Fusion.Pal.Accent; } }
        public static Color Hover { get { return Fusion.Pal.Hover; } }
        public static Color Press { get { return Fusion.Pal.CardAlt; } }
        public static Color RowSel { get { return Fusion.Pal.RowSel; } }
        public static Color Danger { get { return Fusion.Pal.Danger; } }
        public static Color DangerHover { get { return Fusion.Pal.DangerText; } }
        public static Color DangerSoft { get { return Fusion.Pal.DangerSoft; } }
        public static Color DangerBorder { get { return Fusion.Pal.DangerLine; } }
        public static Color Ok { get { return Fusion.Pal.Ok; } }
        public static Color OkSoft { get { return Fusion.Pal.Info; } }
        public static Color OkBorder { get { return Fusion.Pal.InfoLine; } }
        public static Color Warn { get { return Fusion.Pal.Warn; } }
        public static Color WarnSoft { get { return Fusion.Pal.Info; } }
        public static Color WarnBorder { get { return Fusion.Pal.InfoLine; } }
        public static readonly Color Purple = Color.FromArgb(124, 92, 252);
        public static readonly Color PurpleSoft = Color.FromArgb(241, 238, 254);
        public static readonly Color PurpleBorder = Color.FromArgb(214, 204, 252);

        private static string uiFamily = "Microsoft YaHei UI";
        private static bool familyProbed = false;

        public static string Family
        {
            get
            {
                if (!familyProbed)
                {
                    familyProbed = true;
                    try
                    {
                        using (FontFamily ff = new FontFamily("Microsoft YaHei UI")) { }
                    }
                    catch { uiFamily = "Microsoft YaHei"; }
                }
                return uiFamily;
            }
        }

        public static Font F(float size, FontStyle style)
        {
            return new Font(Family, size, style);
        }

        public static readonly Font FBody = F(9F, FontStyle.Regular);
        public static readonly Font FBodyBold = F(9F, FontStyle.Bold);
        public static readonly Font FSmall = F(8.25F, FontStyle.Regular);
        public static readonly Font FSmallBold = F(8.25F, FontStyle.Bold);
        public static readonly Font FNav = F(9.5F, FontStyle.Regular);
        public static readonly Font FNavBold = F(9.5F, FontStyle.Bold);
        public static readonly Font FSection = F(10.5F, FontStyle.Bold);
        public static readonly Font FTitle = F(16F, FontStyle.Bold);
        public static readonly Font FMono = new Font("Consolas", 9.5F, FontStyle.Regular);
        public static readonly Font FMonoBold = new Font("Consolas", 9.5F, FontStyle.Bold);
    }

    internal enum IconKind
    {
        None, List, Layers, Document, Pulse, Clock, Gear,
        Plus, Pencil, Trash, Refresh, Undo, Save, Search, Bolt,
        Shield, Folder, Globe, ChevronRight, Close, Play,
        Import, Export, Info, Restore, Check, Lock, Wifi, Bluetooth, Warning, Question
    }

    // ================================================================
    //  矢量图标（GDI+ 线条 + 少量填充，支持任意尺寸）
    // ================================================================
    internal static class IconDraw
    {
        private static PointF P(RectangleF r, float nx, float ny)
        {
            return new PointF(r.X + r.Width * nx, r.Y + r.Height * ny);
        }

        public static void Draw(Graphics g, IconKind kind, RectangleF r, Color color, float weight)
        {
            if (kind == IconKind.None) return;
            GraphicsState old = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            try
            {
                using (Pen pen = new Pen(color, weight))
                using (SolidBrush br = new SolidBrush(color))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    switch (kind)
                    {
                        case IconKind.List:
                            for (int i = 0; i < 3; i++)
                            {
                                float y = 0.22f + i * 0.28f;
                                g.FillEllipse(br, r.X + r.Width * 0.06f - weight * 0.9f, r.Y + r.Height * y - weight * 0.9f, weight * 1.8f, weight * 1.8f);
                                g.DrawLine(pen, P(r, 0.30f, y), P(r, 0.94f, y));
                            }
                            break;
                        case IconKind.Layers:
                            g.DrawPolygon(pen, new PointF[] { P(r, 0.5f, 0.08f), P(r, 0.94f, 0.32f), P(r, 0.5f, 0.56f), P(r, 0.06f, 0.32f) });
                            g.DrawLines(pen, new PointF[] { P(r, 0.08f, 0.52f), P(r, 0.5f, 0.74f), P(r, 0.92f, 0.52f) });
                            g.DrawLines(pen, new PointF[] { P(r, 0.14f, 0.70f), P(r, 0.5f, 0.90f), P(r, 0.86f, 0.70f) });
                            break;
                        case IconKind.Document:
                            g.DrawLines(pen, new PointF[] { P(r, 0.20f, 0.08f), P(r, 0.66f, 0.08f), P(r, 0.86f, 0.28f), P(r, 0.86f, 0.92f), P(r, 0.20f, 0.92f), P(r, 0.20f, 0.08f) });
                            g.DrawLines(pen, new PointF[] { P(r, 0.64f, 0.08f), P(r, 0.64f, 0.30f), P(r, 0.86f, 0.30f) });
                            g.DrawLine(pen, P(r, 0.34f, 0.50f), P(r, 0.72f, 0.50f));
                            g.DrawLine(pen, P(r, 0.34f, 0.68f), P(r, 0.72f, 0.68f));
                            break;
                        case IconKind.Pulse:
                            g.DrawLines(pen, new PointF[] {
                                P(r, 0.04f, 0.55f), P(r, 0.26f, 0.55f), P(r, 0.38f, 0.20f), P(r, 0.55f, 0.84f),
                                P(r, 0.68f, 0.50f), P(r, 0.78f, 0.55f), P(r, 0.96f, 0.55f) });
                            break;
                        case IconKind.Clock:
                        case IconKind.Restore:
                            g.DrawEllipse(pen, r.X + r.Width * 0.08f, r.Y + r.Height * 0.08f, r.Width * 0.84f, r.Height * 0.84f);
                            g.DrawLine(pen, P(r, 0.5f, 0.28f), P(r, 0.5f, 0.52f));
                            g.DrawLine(pen, P(r, 0.5f, 0.52f), P(r, 0.70f, 0.62f));
                            break;
                        case IconKind.Gear:
                            g.DrawEllipse(pen, r.X + r.Width * 0.30f, r.Y + r.Height * 0.30f, r.Width * 0.40f, r.Height * 0.40f);
                            for (int i = 0; i < 8; i++)
                            {
                                double a = Math.PI / 4.0 * i;
                                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                                float rr1 = r.Width * 0.30f, rr2 = r.Width * 0.44f;
                                g.DrawLine(pen, cx + (float)Math.Cos(a) * rr1, cy + (float)Math.Sin(a) * rr1,
                                    cx + (float)Math.Cos(a) * rr2, cy + (float)Math.Sin(a) * rr2);
                            }
                            break;
                        case IconKind.Plus:
                            g.DrawLine(pen, P(r, 0.5f, 0.12f), P(r, 0.5f, 0.88f));
                            g.DrawLine(pen, P(r, 0.12f, 0.5f), P(r, 0.88f, 0.5f));
                            break;
                        case IconKind.Pencil:
                            g.DrawPolygon(pen, new PointF[] { P(r, 0.66f, 0.06f), P(r, 0.92f, 0.32f), P(r, 0.38f, 0.88f), P(r, 0.08f, 0.94f), P(r, 0.14f, 0.62f) });
                            g.DrawLine(pen, P(r, 0.58f, 0.16f), P(r, 0.82f, 0.42f));
                            break;
                        case IconKind.Trash:
                            g.DrawLine(pen, P(r, 0.10f, 0.22f), P(r, 0.90f, 0.22f));
                            g.DrawLines(pen, new PointF[] { P(r, 0.22f, 0.22f), P(r, 0.28f, 0.92f), P(r, 0.72f, 0.92f), P(r, 0.78f, 0.22f) });
                            g.DrawLines(pen, new PointF[] { P(r, 0.38f, 0.22f), P(r, 0.38f, 0.10f), P(r, 0.62f, 0.10f), P(r, 0.62f, 0.22f) });
                            g.DrawLine(pen, P(r, 0.42f, 0.42f), P(r, 0.44f, 0.76f));
                            g.DrawLine(pen, P(r, 0.58f, 0.42f), P(r, 0.56f, 0.76f));
                            break;
                        case IconKind.Refresh:
                            g.DrawArc(pen, r.X + r.Width * 0.10f, r.Y + r.Height * 0.10f, r.Width * 0.80f, r.Height * 0.80f, -50f, 300f);
                            g.DrawLines(pen, new PointF[] { P(r, 0.62f, 0.06f), P(r, 0.86f, 0.20f), P(r, 0.70f, 0.38f) });
                            break;
                        case IconKind.Undo:
                            g.DrawArc(pen, r.X + r.Width * 0.12f, r.Y + r.Height * 0.22f, r.Width * 0.78f, r.Height * 0.68f, 170f, -230f);
                            g.DrawLines(pen, new PointF[] { P(r, 0.06f, 0.42f), P(r, 0.18f, 0.68f), P(r, 0.42f, 0.58f) });
                            break;
                        case IconKind.Save:
                            g.DrawLines(pen, new PointF[] { P(r, 0.10f, 0.10f), P(r, 0.72f, 0.10f), P(r, 0.90f, 0.28f), P(r, 0.90f, 0.90f), P(r, 0.10f, 0.90f), P(r, 0.10f, 0.10f) });
                            g.DrawRectangle(pen, r.X + r.Width * 0.26f, r.Y + r.Height * 0.10f, r.Width * 0.36f, r.Height * 0.26f);
                            g.DrawRectangle(pen, r.X + r.Width * 0.26f, r.Y + r.Height * 0.56f, r.Width * 0.48f, r.Height * 0.34f);
                            break;
                        case IconKind.Search:
                            g.DrawEllipse(pen, r.X + r.Width * 0.10f, r.Y + r.Height * 0.10f, r.Width * 0.58f, r.Height * 0.58f);
                            g.DrawLine(pen, P(r, 0.62f, 0.62f), P(r, 0.92f, 0.92f));
                            break;
                        case IconKind.Bolt:
                            g.FillPolygon(br, new PointF[] { P(r, 0.58f, 0.04f), P(r, 0.18f, 0.56f), P(r, 0.46f, 0.56f), P(r, 0.38f, 0.96f), P(r, 0.84f, 0.42f), P(r, 0.54f, 0.42f) });
                            break;
                        case IconKind.Shield:
                            g.DrawLines(pen, new PointF[] { P(r, 0.50f, 0.06f), P(r, 0.88f, 0.20f), P(r, 0.88f, 0.52f), P(r, 0.50f, 0.94f), P(r, 0.12f, 0.52f), P(r, 0.12f, 0.20f), P(r, 0.50f, 0.06f) });
                            g.DrawLines(pen, new PointF[] { P(r, 0.32f, 0.50f), P(r, 0.46f, 0.64f), P(r, 0.70f, 0.36f) });
                            break;
                        case IconKind.Folder:
                            g.DrawLines(pen, new PointF[] { P(r, 0.08f, 0.20f), P(r, 0.40f, 0.20f), P(r, 0.50f, 0.32f), P(r, 0.92f, 0.32f), P(r, 0.92f, 0.86f), P(r, 0.08f, 0.86f), P(r, 0.08f, 0.20f) });
                            break;
                        case IconKind.Globe:
                            g.DrawEllipse(pen, r.X + r.Width * 0.08f, r.Y + r.Height * 0.08f, r.Width * 0.84f, r.Height * 0.84f);
                            g.DrawEllipse(pen, r.X + r.Width * 0.32f, r.Y + r.Height * 0.08f, r.Width * 0.36f, r.Height * 0.84f);
                            g.DrawLine(pen, P(r, 0.08f, 0.50f), P(r, 0.92f, 0.50f));
                            break;
                        case IconKind.ChevronRight:
                            g.DrawLines(pen, new PointF[] { P(r, 0.34f, 0.18f), P(r, 0.66f, 0.50f), P(r, 0.34f, 0.82f) });
                            break;
                        case IconKind.Close:
                            g.DrawLine(pen, P(r, 0.18f, 0.18f), P(r, 0.82f, 0.82f));
                            g.DrawLine(pen, P(r, 0.82f, 0.18f), P(r, 0.18f, 0.82f));
                            break;
                        case IconKind.Play:
                            g.FillPolygon(br, new PointF[] { P(r, 0.24f, 0.10f), P(r, 0.88f, 0.50f), P(r, 0.24f, 0.90f) });
                            break;
                        case IconKind.Import:
                            g.DrawLine(pen, P(r, 0.50f, 0.08f), P(r, 0.50f, 0.64f));
                            g.DrawLines(pen, new PointF[] { P(r, 0.28f, 0.44f), P(r, 0.50f, 0.66f), P(r, 0.72f, 0.44f) });
                            g.DrawLines(pen, new PointF[] { P(r, 0.10f, 0.66f), P(r, 0.10f, 0.90f), P(r, 0.90f, 0.90f), P(r, 0.90f, 0.66f) });
                            break;
                        case IconKind.Export:
                            g.DrawLine(pen, P(r, 0.50f, 0.66f), P(r, 0.50f, 0.08f));
                            g.DrawLines(pen, new PointF[] { P(r, 0.28f, 0.30f), P(r, 0.50f, 0.08f), P(r, 0.72f, 0.30f) });
                            g.DrawLines(pen, new PointF[] { P(r, 0.10f, 0.66f), P(r, 0.10f, 0.90f), P(r, 0.90f, 0.90f), P(r, 0.90f, 0.66f) });
                            break;
                        case IconKind.Info:
                            g.DrawEllipse(pen, r.X + r.Width * 0.08f, r.Y + r.Height * 0.08f, r.Width * 0.84f, r.Height * 0.84f);
                            g.FillEllipse(br, r.X + r.Width * 0.44f, r.Y + r.Height * 0.24f, weight * 1.9f, weight * 1.9f);
                            g.DrawLine(pen, P(r, 0.50f, 0.46f), P(r, 0.50f, 0.74f));
                            break;
                        case IconKind.Check:
                            g.DrawLines(pen, new PointF[] { P(r, 0.12f, 0.54f), P(r, 0.40f, 0.80f), P(r, 0.88f, 0.22f) });
                            break;
                        case IconKind.Lock:
                            g.DrawRectangle(pen, r.X + r.Width * 0.16f, r.Y + r.Height * 0.44f, r.Width * 0.68f, r.Height * 0.46f);
                            g.DrawArc(pen, r.X + r.Width * 0.28f, r.Y + r.Height * 0.08f, r.Width * 0.44f, r.Height * 0.62f, 180f, 180f);
                            break;
                        case IconKind.Wifi:
                            g.DrawArc(pen, r.X + r.Width * 0.04f, r.Y + r.Height * 0.14f, r.Width * 0.92f, r.Height * 0.92f, 215f, 110f);
                            g.DrawArc(pen, r.X + r.Width * 0.22f, r.Y + r.Height * 0.32f, r.Width * 0.56f, r.Height * 0.56f, 215f, 110f);
                            g.FillEllipse(br, r.X + r.Width * 0.42f, r.Y + r.Height * 0.66f, r.Width * 0.16f, r.Height * 0.16f);
                            break;
                        case IconKind.Warning:
                            g.DrawPolygon(pen, new PointF[] { P(r, 0.50f, 0.09f), P(r, 0.95f, 0.89f), P(r, 0.05f, 0.89f) });
                            g.DrawLine(pen, P(r, 0.50f, 0.38f), P(r, 0.50f, 0.60f));
                            g.FillEllipse(br, r.X + r.Width * 0.50f - weight * 1.05f, r.Y + r.Height * 0.72f - weight * 1.05f, weight * 2.1f, weight * 2.1f);
                            break;
                        case IconKind.Question:
                            g.DrawEllipse(pen, r.X + r.Width * 0.08f, r.Y + r.Height * 0.08f, r.Width * 0.84f, r.Height * 0.84f);
                            g.DrawArc(pen, r.X + r.Width * 0.31f, r.Y + r.Height * 0.19f, r.Width * 0.38f, r.Height * 0.36f, 180f, 190f);
                            g.DrawLine(pen, P(r, 0.69f, 0.37f), P(r, 0.50f, 0.55f));
                            g.FillEllipse(br, r.X + r.Width * 0.50f - weight * 1.05f, r.Y + r.Height * 0.72f - weight * 1.05f, weight * 2.1f, weight * 2.1f);
                            break;
                        case IconKind.Bluetooth:
                            g.DrawLine(pen, P(r, 0.50f, 0.08f), P(r, 0.50f, 0.92f));
                            g.DrawLines(pen, new PointF[] { P(r, 0.50f, 0.08f), P(r, 0.80f, 0.28f), P(r, 0.20f, 0.68f) });
                            g.DrawLines(pen, new PointF[] { P(r, 0.50f, 0.92f), P(r, 0.80f, 0.72f), P(r, 0.20f, 0.32f) });
                            break;
                    }
                }
            }
            finally
            {
                g.Restore(old);
            }
        }
    }

    // ================================================================
    //  绘制与布局辅助
    // ================================================================
    internal static class Ui
    {
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            radius = 0f;   // 融合改造：直角风格，半径归零
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (r.Width <= 0 || r.Height <= 0) { p.AddRectangle(new RectangleF(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height))); return p; }
            if (d <= 0) { p.AddRectangle(r); return p; }
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            using (GraphicsPath p = Round(r, radius))
            using (SolidBrush b = new SolidBrush(c))
                g.FillPath(b, p);
        }

        public static void DrawRound(Graphics g, RectangleF r, float radius, Color c, float w)
        {
            using (GraphicsPath p = Round(r, radius))
            using (Pen pen = new Pen(c, w))
                g.DrawPath(pen, p);
        }

        // 胶囊标签（可指定底/边/字色）
        public static void Capsule(Graphics g, RectangleF r, Color fill, Color border, string text, Font font, Color fore)
        {
            using (GraphicsPath p = Round(r, r.Height / 2f))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (border != Color.Empty)
                    using (Pen pen = new Pen(border, 1f)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, text, font, Rectangle.Round(r), fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        // 直角卡片：白底 + 1px 描边（画在 Panel 的 Paint 事件里）
        public static void Card(Panel p)
        {
            Card(p, Theme.Line);
        }

        public static void Card(Panel p, Color border)
        {
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.None;
                using (SolidBrush b = new SolidBrush(p.BackColor)) e.Graphics.FillRectangle(b, 0, 0, p.Width, p.Height);
                using (Pen pen = new Pen(border, 1f)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
        }

        // 让普通控件以父容器背景色重绘（用于透明感布局）
        public static void Transparent(Control c)
        {
            c.BackColor = Color.Transparent;
        }

        // 统一美化右键菜单
        public static void StyleMenu(ContextMenuStrip menu)
        {
            menu.Renderer = new MenuRenderer();
            menu.BackColor = Theme.Card;
            menu.ForeColor = Theme.TextMain;
            menu.Font = Theme.FBody;
            menu.ShowImageMargin = false;
            menu.Padding = new Padding(4, 5, 4, 5);
            foreach (ToolStripItem it in menu.Items)
            {
                it.ForeColor = Theme.TextMain;
                it.Padding = new Padding(6, 0, 12, 0);
            }
        }

        private class MenuRenderer : ToolStripProfessionalRenderer
        {
            public MenuRenderer() : base(new MenuColors()) { RoundedEdges = false; }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                bool hot = e.Item.Selected && e.Item.Enabled;
                using (SolidBrush b = new SolidBrush(hot ? Theme.PrimarySoft : Theme.Card))
                    e.Graphics.FillRectangle(b, new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height));
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? (e.Item.Selected ? Theme.Primary : Theme.TextMain) : Theme.TextMuted;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                using (Pen p = new Pen(Theme.LineSoft)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
            }
        }

        private class MenuColors : ProfessionalColorTable
        {
            public override Color MenuBorder { get { return Theme.Line; } }
            public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
        }

        // 创建分组标题
        public static Label SectionTitle(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.FSection;
            l.ForeColor = Theme.TextMain;
            l.AutoSize = true;
            l.BackColor = Color.Transparent;
            return l;
        }
    }

    // ================================================================
    //  扁平按钮：Primary / Secondary / Ghost / Danger / Success / Link
    // ================================================================
    internal enum ButtonKind { Primary, Secondary, Ghost, Danger, SoftDanger, Success, Link, SegmentOn }

    internal class FlatButton : Button
    {
        private bool hot, down;
        public ButtonKind Kind = ButtonKind.Secondary;
        public IconKind Icon = IconKind.None;
        public int IconSize = 15;
        public int Radius = 0;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = Theme.FBody;
            Height = 32;
            TabStop = true;
        }

        public FlatButton(string text, ButtonKind kind, IconKind icon, int w, int h)
            : this()
        {
            Text = text;
            Kind = kind;
            Icon = icon;
            Width = w; Height = h;
        }

        public void SetKind(ButtonKind k) { Kind = k; Invalidate(); }

        private bool boldFont;
        public bool fontBold
        {
            get { return boldFont; }
            set
            {
                if (boldFont == value) return;
                boldFont = value;
                Font = value ? Theme.FBodyBold : Theme.FBody;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { if (mevent.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { down = false; Invalidate(); base.OnMouseUp(mevent); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color parentBg = Parent != null ? Parent.BackColor : Theme.Card;
            using (SolidBrush pb = new SolidBrush(parentBg)) g.FillRectangle(pb, ClientRectangle);

            Color fill = Color.Transparent, border = Color.Empty, fore = Theme.TextMain;
            switch (Kind)
            {
                case ButtonKind.Primary:
                    fill = down ? Theme.PrimaryPress : (hot ? Theme.PrimaryHover : Theme.Primary);
                    fore = Color.White;
                    break;
                case ButtonKind.Secondary:
                    fill = down ? Theme.Press : (hot ? Theme.Hover : Theme.Card);
                    border = hot ? Theme.PrimaryBorder : Theme.Line;
                    fore = Theme.TextMain;
                    break;
                case ButtonKind.Ghost:
                    fill = down ? Theme.Press : (hot ? Theme.Hover : Color.Transparent);
                    fore = Theme.TextSub;
                    break;
                case ButtonKind.Danger:
                    fill = down ? Theme.DangerHover : (hot ? Color.FromArgb(232, 72, 66) : Theme.Danger);
                    fore = Color.White;
                    break;
                case ButtonKind.SoftDanger:
                    fill = down ? Color.FromArgb(252, 228, 228) : (hot ? Color.FromArgb(254, 236, 236) : Theme.DangerSoft);
                    border = Theme.DangerBorder;
                    fore = Theme.Danger;
                    break;
                case ButtonKind.Success:
                    fill = down ? Color.FromArgb(18, 138, 62) : (hot ? Color.FromArgb(20, 150, 68) : Theme.Ok);
                    fore = Color.White;
                    break;
                case ButtonKind.SegmentOn:
                    fill = Theme.PrimarySoft;
                    border = Theme.PrimaryBorder;
                    fore = Theme.Primary;
                    break;
                case ButtonKind.Link:
                    fill = Color.Transparent;
                    fore = hot ? Theme.PrimaryHover : Theme.Primary;
                    break;
            }
            if (!Enabled)
            {
                if (Kind == ButtonKind.Primary || Kind == ButtonKind.Danger || Kind == ButtonKind.Success)
                {
                    fill = Color.FromArgb(196, 203, 214); fore = Color.White; border = Color.Empty;
                }
                else
                {
                    fore = Theme.TextMuted; border = Kind == ButtonKind.Link ? Color.Empty : Theme.LineSoft;
                    fill = Color.Transparent;
                }
            }

            RectangleF rc = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            if (fill != Color.Transparent) Ui.FillRound(g, rc, Radius, fill);
            if (border != Color.Empty) Ui.DrawRound(g, rc, Radius, border, 1f);

            bool hasText = !string.IsNullOrEmpty(Text);
            bool hasIcon = Icon != IconKind.None;
            Size ts = hasText ? TextRenderer.MeasureText(Text, Font) : Size.Empty;
            int gap = hasText && hasIcon ? 10 : 0;
            int total = (hasIcon ? IconSize : 0) + gap + (hasText ? ts.Width : 0);
            float x = (Width - total) / 2f;
            if (x < 6f) x = 6f;
            if (hasIcon)
            {
                float iy = (Height - IconSize) / 2f;
                Color ic = Enabled ? (Kind == ButtonKind.Ghost || Kind == ButtonKind.Link || Kind == ButtonKind.Secondary ? fore : fore) : fore;
                IconDraw.Draw(g, Icon, new RectangleF(x, iy, IconSize, IconSize), ic, Math.Max(1.5f, IconSize * 0.10f));
                x += IconSize + gap;
            }
            if (hasText)
            {
                if (hasIcon)
                {
                    // 有图标：文字紧跟图标右侧（避免居中文字与图标重叠）
                    Rectangle tr = new Rectangle((int)Math.Round(x), 0, Math.Max(10, Width - (int)Math.Round(x) - 6), Height);
                    TextRenderer.DrawText(g, Text, Font, tr, fore,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
                else if (Kind == ButtonKind.Secondary || Kind == ButtonKind.Ghost || Kind == ButtonKind.SoftDanger)
                {
                    TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fore,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
                else
                {
                    TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), fore,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
            }
            if (Focused && ShowFocusCues && Kind != ButtonKind.Link)
            {
                // 键盘焦点提示：内侧画一圈柔和的圆角描边（替代系统虚线框，避免与图标/文字打架）
                Color fc = (Kind == ButtonKind.Primary || Kind == ButtonKind.Danger || Kind == ButtonKind.Success)
                    ? Color.FromArgb(150, Color.White) : Color.FromArgb(110, Theme.Primary);
                RectangleF fr = new RectangleF(2f, 2f, Width - 5f, Height - 5f);
                Ui.DrawRound(g, fr, Math.Max(0f, Radius - 2f), fc, 1.4f);
            }
        }
    }

    // ================================================================
    //  开关（Toggle Switch）
    // ================================================================
    internal class ToggleSwitch : Control
    {
        private bool isChecked;
        private bool hot;
        public event EventHandler CheckedChanged;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(42, 22);
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            TabStop = true;
        }

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            if (Enabled) Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Parent != null)
                using (SolidBrush pb = new SolidBrush(Parent.BackColor)) g.FillRectangle(pb, ClientRectangle);
            float h = Math.Min(22f, Height - 2f);
            float w = Math.Min(42f, Width - 2f);
            float x = 1f, y = (Height - h) / 2f;
            Color track = !Enabled ? Color.FromArgb(226, 230, 236)
                : (isChecked ? (hot ? Theme.PrimaryHover : Theme.Primary) : (hot ? Color.FromArgb(186, 195, 207) : Color.FromArgb(203, 210, 220)));
            Ui.FillRound(g, new RectangleF(x, y, w, h), h / 2f, track);
            float kd = h - 4f;
            float kx = isChecked ? x + w - kd - 2f : x + 2f;
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(30, 0, 0, 0)))
                g.FillEllipse(sb, kx, y + 3f, kd, kd);
            using (SolidBrush kb = new SolidBrush(Color.White))
                g.FillEllipse(kb, kx, y + 2f, kd, kd);
        }
    }

    // ================================================================
    //  左侧导航项
    // ================================================================
    internal class NavItem : Control
    {
        private bool hover;
        private bool selected;
        public IconKind Icon = IconKind.List;
        public string Badge = "";
        public event EventHandler SelectedChanged;

        public NavItem(string text, IconKind icon)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text;
            Icon = icon;
            Height = 44;
            Cursor = Cursors.Hand;
            Font = Theme.FNav;
            BackColor = Theme.Card;
        }

        public bool Selected
        {
            get { return selected; }
            set
            {
                if (selected == value) return;
                selected = value;
                Invalidate();
                if (selected && SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        // 静默设置选中状态（不触发 SelectedChanged，供页面切换同步用）
        public void SetSelectedSilently(bool v)
        {
            if (selected == v) return;
            selected = v;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e)
        {
            Selected = true;
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color bg = selected ? Theme.PrimarySoft : (hover ? Theme.Hover : Theme.Card);
            using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, ClientRectangle);
            if (selected)
            {
                using (SolidBrush b = new SolidBrush(Theme.Primary)) g.FillRectangle(b, 0, 0, 3, Height);
            }
            Color ic = selected ? Theme.Primary : Theme.TextSub;
            IconDraw.Draw(g, Icon, new RectangleF(12, (Height - 18) / 2f, 18, 18), ic, 1.6f);
            // 选中项：淡金底 + 左侧 3px 琥珀条 + 主文字粗体（粗体给足层级感，文字保持 Pal.Text）
            Color tc = Theme.TextMain;
            Font f = selected ? Theme.FNavBold : Theme.FNav;
            Rectangle tr = new Rectangle(40, 0, Width - 40 - 10, Height);
            TextRenderer.DrawText(g, Text, f, tr, tc, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (!string.IsNullOrEmpty(Badge))
            {
                Size bs = TextRenderer.MeasureText(Badge, Theme.FSmallBold);
                RectangleF br = new RectangleF(Width - bs.Width - 16, (Height - 18) / 2f, bs.Width + 8, 18);
                Ui.Capsule(g, br, selected ? Color.White : Theme.Hover, selected ? Theme.PrimaryBorder : Color.Empty, Badge, Theme.FSmallBold, selected ? Theme.Primary : Theme.TextSub);
            }
        }
    }

    // ================================================================
    //  输入框外壳（统一边框 + 占位提示 + 焦点高亮）
    // ================================================================
    internal class InputShell : Panel
    {
        public TextBox Inner;
        public string Placeholder = "";
        public bool Multiline = false;
        private readonly int padLeft, padTop;
        private bool hot;
        private bool showingPlaceholder;
        private bool suppress;

        public InputShell(string placeholder, int width, int height, bool multiline, int padLeft, int padTop)
        {
            this.Placeholder = placeholder;
            this.Multiline = multiline;
            this.padLeft = padLeft;
            this.padTop = padTop;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            Size = new Size(width, height);
            Inner = new TextBox();
            Inner.BorderStyle = BorderStyle.None;
            Inner.Font = Theme.FBody;
            Inner.BackColor = Theme.Card;
            Inner.ForeColor = Theme.TextMain;
            Inner.Multiline = multiline;
            if (multiline) { Inner.ScrollBars = ScrollBars.Vertical; Inner.AcceptsReturn = false; }
            Controls.Add(Inner);
            Inner.TextChanged += delegate { if (!suppress) { if (!showingPlaceholder) Invalidate(); } };
            Inner.GotFocus += delegate { HidePlaceholder(); Invalidate(); };
            Inner.LostFocus += delegate { ShowPlaceholderIfEmpty(); Invalidate(); };
            Inner.MouseEnter += delegate { hot = true; Invalidate(); };
            Inner.MouseLeave += delegate { hot = false; Invalidate(); };
            Click += delegate { Inner.Focus(); };
            LayoutInner();
            ShowPlaceholderIfEmpty();
        }

        public static InputShell Single(string placeholder, int width, int height)
        {
            return new InputShell(placeholder, width, height, false, 10, 0);
        }

        public static InputShell Multi(string placeholder, int width, int height)
        {
            return new InputShell(placeholder, width, height, true, 10, 8);
        }

        public string Value
        {
            get { return showingPlaceholder ? "" : Inner.Text; }
            set
            {
                suppress = true;
                showingPlaceholder = false;
                Inner.ForeColor = Enabled ? Theme.TextMain : Theme.TextMuted;
                Inner.Text = value ?? "";
                suppress = false;
                if (Inner.Text.Length == 0 && !Inner.Focused) ShowPlaceholderIfEmpty();
                Invalidate();
            }
        }

        private void ShowPlaceholderIfEmpty()
        {
            if (string.IsNullOrEmpty(Placeholder)) return;
            if (Inner.Focused) return;
            if (!showingPlaceholder && Inner.Text.Length > 0) return;
            suppress = true;
            // 必须先置位 showingPlaceholder 再写提示文字：写文字会同步触发 TextChanged，
            // 订阅方在回调里读 Value 时才能拿到空字符串而不是提示文字
            showingPlaceholder = true;
            Inner.ForeColor = Theme.TextMuted;
            Inner.Text = Placeholder;
            Inner.SelectionStart = 0;
            Inner.SelectionLength = 0;
            suppress = false;
        }

        private void HidePlaceholder()
        {
            if (!showingPlaceholder) return;
            suppress = true;
            showingPlaceholder = false;
            Inner.ForeColor = Theme.TextMain;
            Inner.Text = "";
            suppress = false;
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            LayoutInner();
        }

        private void LayoutInner()
        {
            if (Inner == null) return;
            int ih = Multiline ? Math.Max(10, Height - padTop * 2) : Inner.PreferredHeight;
            int iw = Math.Max(10, Width - padLeft * 2);
            int iy = Multiline ? padTop : (Height - ih) / 2;
            Inner.SetBounds(padLeft, iy, iw, ih);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            bool focused = Inner != null && Inner.Focused;
            using (SolidBrush b = new SolidBrush(Enabled ? Theme.Card : Theme.CardAlt)) g.FillRectangle(b, ClientRectangle);
            Color border = !Enabled ? Theme.LineSoft : (focused ? Theme.Primary : (hot ? Color.FromArgb(178, 190, 206) : Theme.LineInput));
            using (Pen p = new Pen(border, focused ? 1.6f : 1f))
                g.DrawRectangle(p, 0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        }
    }

    // ================================================================
    //  双缓冲 DataGridView（自绘用）
    // ================================================================
    internal class BufferedGrid : DataGridView
    {
        public BufferedGrid()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    internal static class GridStyle
    {
        public static void Apply(DataGridView g)
        {
            g.BorderStyle = BorderStyle.None;
            g.BackgroundColor = Theme.Card;
            g.EnableHeadersVisualStyles = false;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.AllowUserToResizeColumns = true;   // 表头分隔线可直接拖动调列宽
            g.RowHeadersVisible = false;
            g.MultiSelect = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.ReadOnly = true;
            g.AutoGenerateColumns = false;
            g.GridColor = Theme.LineSoft;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = 38;
            g.RowTemplate.Height = 30;
            g.ColumnHeadersDefaultCellStyle.BackColor = Theme.CardAlt;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TextSub;
            g.ColumnHeadersDefaultCellStyle.Font = Theme.FBodyBold;   // 表头 9F 粗体
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.CardAlt;
            g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Theme.TextSub;
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(10, 0, 0, 0);
            g.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            g.DefaultCellStyle.BackColor = Theme.Card;
            g.DefaultCellStyle.ForeColor = Theme.TextMain;
            g.DefaultCellStyle.Font = Theme.FBody;
            g.DefaultCellStyle.SelectionBackColor = Theme.RowSel;
            g.DefaultCellStyle.SelectionForeColor = Theme.TextMain;
            g.DefaultCellStyle.Padding = new Padding(10, 0, 6, 0);
            g.ScrollBars = ScrollBars.Both;   // 列调宽后超出可视区时给横向滚动条，不硬截断
            g.ShowCellToolTips = true;
            g.StandardTab = true;
        }

        // 自绘表头（扁平灰底 + 底部 1px 线）
        public static void PaintHeader(DataGridView g, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex != -1) return;
            using (SolidBrush b = new SolidBrush(Theme.CardAlt)) e.Graphics.FillRectangle(b, e.CellBounds);
            using (Pen p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);
            // 列头右缘的分隔线：提示这一列可以拖动调宽
            using (Pen p2 = new Pen(Theme.Line)) e.Graphics.DrawLine(p2, e.CellBounds.Right - 1, e.CellBounds.Top + 8, e.CellBounds.Right - 1, e.CellBounds.Bottom - 9);
            Rectangle tr = new Rectangle(e.CellBounds.X + 10, e.CellBounds.Y, e.CellBounds.Width - 14, e.CellBounds.Height);
            TextRenderer.DrawText(e.Graphics, e.FormattedValue != null ? e.FormattedValue.ToString() : "", Theme.FSmallBold, tr, Theme.TextSub,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.Handled = true;
        }
    }
}
