using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;


namespace ShareManager
{
    static class Theme
    {
        // ── 浅色配色（白底 + 浅灰分隔 + 品牌蓝）──
        public static Color Bg { get { return Fusion.Pal.Bg; } }      // #F5F6F8 整窗底
        public static Color Card { get { return Fusion.Pal.Card; } }    // #FFFFFF 卡片
        public static Color Line { get { return Fusion.Pal.Line; } }    // #E4E7EC 卡片描边
        public static Color TextMain { get { return Fusion.Pal.Text; } }   // #1D2129 主文字
        public static Color TextSub { get { return Fusion.Pal.Sub; } }// #737A85 次要文字
        public static Color Primary { get { return Fusion.Pal.Primary; } }  // #2B6BF0 主色
        public static Color Danger { get { return Fusion.Pal.Danger; } }
        public static Color Ok { get { return Fusion.Pal.Ok; } }
        public static Color Warn { get { return Fusion.Pal.Warn; } }

        // 浅色专用衍生色
        public static Color CardAlt { get { return Fusion.Pal.CardAlt; } } // 内嵌区块（比卡片略灰）
        public static Color Input { get { return Fusion.Pal.Input; } }   // 输入框底
        public static Color Hover { get { return Fusion.Pal.Hover; } }    // 悬停
        public static Color Accent { get { return Fusion.Pal.Accent; } }   // 亮一档的主色（焦点边/箭头）
        public static Color LineSoft { get { return Fusion.Pal.LineSoft; } } // 极淡分割线
        public static Color BgDeep { get { return Fusion.Pal.Card; } }   // 日志区/更深底
        public static Color SoftFill { get { return Fusion.Pal.Info; } }// 主色浅底（选中/主按钮浅版）
        public static Color DangerFill { get { return Fusion.Pal.DangerSoft; } }// 危险浅底
        public static Color DangerLine { get { return Fusion.Pal.DangerLine; } }// 危险浅边
    }

    // 系统版本信息（已移除 Windows 7 兼容分支；支持 Windows 8 / 8.1 / 10 / 11）

    static class Ui
    {
        public const int CardRadius = 0;
        public const int InputRadius = 0;

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            // 直角风格：所有半径统一归零
            radius = 0;
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (r.Width <= 0 || r.Height <= 0) { p.AddRectangle(new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height))); return p; }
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

        public static void SetRoundRegion(Control c, int radius)
        {
            if (c.Width <= 0 || c.Height <= 0) return;
            using (GraphicsPath p = Round(new Rectangle(0, 0, c.Width, c.Height), radius))
            {
                Region old = c.Region;
                c.Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        // 把普通 Panel 变成白色圆角卡片（画 1px 描边，圆角裁剪）
        public static void Card(Panel p, int radius)
        {
            Card(p, radius, Color.FromArgb(238, 240, 244));
        }

        public static void Card(Panel p, int radius, Color border)
        {
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
                using (GraphicsPath gp = Round(r, radius))
                {
                    using (SolidBrush b = new SolidBrush(p.BackColor)) e.Graphics.FillPath(b, gp);
                    using (Pen pen = new Pen(border)) e.Graphics.DrawPath(pen, gp);
                }
            };
            p.Resize += delegate { SetRoundRegion(p, radius); };
            SetRoundRegion(p, radius);
        }

        // 圆角裁剪任意控件（ListView / 面板 / 图片等）
        public static void RoundControl(Control c, int radius)
        {
            c.Resize += delegate { SetRoundRegion(c, radius); };
            SetRoundRegion(c, radius);
        }

        // 浮点版圆角路径：坐标可以落在半像素上，画出锐利、连续的 1px 线
        public static GraphicsPath RoundF(RectangleF r, float radius)
        {
            // 直角风格：所有半径统一归零
            radius = 0;
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (r.Width <= 0 || r.Height <= 0) { p.AddRectangle(r); return p; }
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

        // 实心圆角描边框：用“外圈路径 + 内圈路径奇偶填充”代替 1px Pen，
        // 这样边框是实色、边缘抗锯齿平滑，不会像 1px Pen 那样被摊成半透明显得发虚
        static void FillRing(Graphics g, int w, int h, Color c, int thickness, int radius)
        {
            if (w <= thickness * 2 + 2 || h <= thickness * 2 + 2) return;
            using (GraphicsPath gp = new GraphicsPath(System.Drawing.Drawing2D.FillMode.Alternate))
            {
                using (GraphicsPath o = RoundF(new RectangleF(0, 0, w, h), radius))
                using (GraphicsPath i = RoundF(new RectangleF(thickness, thickness, w - thickness * 2, h - thickness * 2),
                    Math.Max(1f, radius - thickness)))
                {
                    gp.AddPath(o, false);
                    gp.AddPath(i, false);
                }
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, gp);
            }
        }

        // 统一画输入框边框（外壳与自绘下拉按钮共用，保证接缝一致）
        public static void DrawInputBorder(Graphics g, int w, int h, bool hot, bool enabledLook, int radius)
        {
            if (w < 8 || h < 8) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (hot)
            {
                // 2px 实蓝圆角边，四条边一样厚、一样实，看起来才饱满
                FillRing(g, w, h, Theme.Accent, 2, radius);
            }
            else
            {
                Color line = enabledLook ? Color.FromArgb(214, 219, 226) : Theme.LineSoft;
                FillRing(g, w, h, line, 1, radius);
            }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        // 浅色标题栏（显式关掉沉浸式深色，避免跟随系统主题变黑）
        public static void DarkTitleBar(Form f)
        {
            Action apply = delegate
            {
                try
                {
                    int v = 0;
                    DwmSetWindowAttribute(f.Handle, 20, ref v, sizeof(int));
                    DwmSetWindowAttribute(f.Handle, 19, ref v, sizeof(int));
                }
                catch { }
            };
            if (f.IsHandleCreated) apply();
            else f.HandleCreated += delegate { apply(); };
        }

        // 恢复系统默认（浅色）滚动条
        public static void DarkScroll(Control c)
        {
            Action apply = delegate
            {
                try
                {
                    SetWindowTheme(c.Handle, "Explorer", null);
                    SendMessage(c.Handle, 0x031A /* WM_THEMECHANGED */, IntPtr.Zero, IntPtr.Zero);
                    c.Invalidate(true);
                }
                catch { }
            };
            if (c.IsHandleCreated) apply();
            else c.HandleCreated += delegate { apply(); };
        }

        // 一键把 ListView 变成深色（自绘表头 + 斑马纹行 + 深色选中）
        public static void DarkList(ListView list)
        {
            list.OwnerDraw = true;
            list.BackColor = Theme.Card;
            list.ForeColor = Theme.TextMain;
            Font bold = new Font("Microsoft YaHei", 9F, FontStyle.Bold);
            list.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                Rectangle fill = new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width + 40, e.Bounds.Height + 1);
                using (SolidBrush b = new SolidBrush(Theme.CardAlt)) e.Graphics.FillRectangle(b, fill);
                using (Pen pen = new Pen(Theme.LineSoft))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right + 40, e.Bounds.Bottom - 1);
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 14), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, bold, tr, Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            list.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { };
            list.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                bool sel = e.Item.Selected;
                Color bg = sel ? Theme.Primary : Theme.Card;
                if (!sel && e.ItemIndex % 2 == 1) bg = Theme.CardAlt;
                using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
                Color fg = sel ? Color.White : Theme.TextMain;
                if (!sel && e.SubItem.ForeColor.ToArgb() != SystemColors.WindowText.ToArgb() &&
                    e.SubItem.ForeColor.ToArgb() != Theme.TextMain.ToArgb())
                    fg = e.SubItem.ForeColor;
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 14), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, list.Font, tr, fg,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            DarkScroll(list);
            FitLast(list);
        }

        // 让最后一列吃满客户区，避免表头右端露出系统白底
        public static void FitLast(ListView list)
        {
            EventHandler fit = delegate
            {
                if (list.Columns.Count == 0) return;
                int used = 0;
                for (int i = 0; i < list.Columns.Count - 1; i++) used += list.Columns[i].Width;
                int rest = list.ClientSize.Width - used - 1;
                if (rest < 60) rest = 60;
                if (list.Columns[list.Columns.Count - 1].Width != rest)
                    list.Columns[list.Columns.Count - 1].Width = rest;
            };
            fit(list, EventArgs.Empty);
            list.SizeChanged += fit;
        }

        // 深色自绘复选框（系统 CheckBox 在深色底上是白方块）
        public class DarkCheck : CheckBox
        {
            public DarkCheck()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer, true);
                BackColor = Theme.Bg;
                ForeColor = Theme.TextMain;
                Font = new Font("Microsoft YaHei", 9F);
                Cursor = Cursors.Hand;
            }

            public override Size GetPreferredSize(Size proposedSize)
            {
                Size sz = base.GetPreferredSize(proposedSize);
                sz.Width += 6;
                return sz;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                using (SolidBrush bg = new SolidBrush(Parent != null ? Parent.BackColor : BackColor))
                    g.FillRectangle(bg, ClientRectangle);
                const int bs = 15;
                int th = TextRenderer.MeasureText(Text, Font).Height;
                int cy = (Height - bs) / 2;
                if (cy < 0) cy = 0;
                int ty = (Height - th) / 2;
                if (ty < 0) ty = 0;
                Rectangle box = new Rectangle(1, cy, bs, bs);
                using (SolidBrush b = new SolidBrush(Checked ? Theme.Primary : Theme.Input))
                    g.FillRectangle(b, box);
                using (Pen p = new Pen(Checked ? Theme.Accent : Theme.Line))
                    g.DrawRectangle(p, box.X, box.Y, bs - 1, bs - 1);
                if (Checked)
                {
                    using (Pen p = new Pen(Color.White, 2f))
                    {
                        g.DrawLine(p, box.X + 3, box.Y + 8, box.X + 6, box.Y + 11);
                        g.DrawLine(p, box.X + 6, box.Y + 11, box.X + 12, box.Y + 4);
                    }
                }
                Rectangle tr = new Rectangle(bs + 9, ty, Math.Max(0, Width - bs - 9), th);
                TextRenderer.DrawText(g, Text, Font, tr, Enabled ? ForeColor : Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }

        // ── 液态玻璃标题栏（自绘：玻璃渐变 + 高光边 + 最小化/最大化/关闭）──
        public class GlassTitleBar : Panel
        {
            Form owner;
            string caption;
            int hover = -1;
            Image icon;

            public GlassTitleBar(Form f, string text)
            {
                owner = f;
                caption = text;
                Height = 40;
                Dock = DockStyle.Top;
                BackColor = Theme.Bg;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                try { icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath).ToBitmap(); }
                catch { }
            }

            Rectangle BtnRect(int i)
            {
                int w = 44;
                return new Rectangle(Width - 10 - (3 - i) * w, 8, w - 4, Height - 16);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Rectangle rc = new Rectangle(0, 0, Width, Height);
                using (System.Drawing.Drawing2D.LinearGradientBrush b = new System.Drawing.Drawing2D.LinearGradientBrush(
                    rc, Color.FromArgb(255, 255, 255, 255), Color.FromArgb(255, 250, 251, 253),
                    System.Drawing.Drawing2D.LinearGradientMode.Vertical))
                    g.FillRectangle(b, rc);

                // 顶部一条极淡高光，底部 1px 分隔线
                using (Pen p = new Pen(Color.FromArgb(255, 255, 255, 255)))
                    g.DrawLine(p, 0, 0, Width, 0);
                using (Pen p = new Pen(Theme.Line))
                    g.DrawLine(p, 0, Height - 1, Width, Height - 1);

                if (icon != null) g.DrawImage(icon, new Rectangle(16, (Height - 20) / 2, 20, 20));

                using (Font bf = new Font("Microsoft YaHei", 9.5F, FontStyle.Bold))
                    TextRenderer.DrawText(g, caption, bf, new Rectangle(52, 0, Math.Max(20, Width - 230), Height),
                        Theme.TextMain,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                for (int i = 0; i < 3; i++) DrawBtn(g, i);
            }

            void DrawBtn(Graphics g, int i)
            {
                Rectangle r = BtnRect(i);
                bool hot = hover == i;
                if (hot)
                {
                    Color fill = i == 2 ? Color.FromArgb(232, 17, 35) : Theme.Hover;
                    using (SolidBrush b = new SolidBrush(fill))
                        g.FillRectangle(b, r);
                }
                Color fg = hot && i == 2 ? Color.White : Theme.TextSub;
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                using (Pen p = new Pen(fg, 1.3f))
                {
                    if (i == 0) g.DrawLine(p, cx - 5, cy, cx + 5, cy);
                    else if (i == 1)
                    {
                        if (owner.WindowState == FormWindowState.Maximized)
                        {
                            g.DrawRectangle(p, cx - 5, cy - 5, 8, 8);
                            g.DrawLine(p, cx - 5, cy + 3, cx + 3, cy + 3);
                        }
                        else g.DrawRectangle(p, cx - 5, cy - 5, 10, 10);
                    }
                    else
                    {
                        g.DrawLine(p, cx - 5, cy - 5, cx + 5, cy + 5);
                        g.DrawLine(p, cx + 5, cy - 5, cx - 5, cy + 5);
                    }
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                int h = -1;
                for (int i = 0; i < 3; i++) if (BtnRect(i).Contains(e.Location)) h = i;
                if (h != hover) { hover = h; Invalidate(); }
                base.OnMouseMove(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                if (hover != -1) { hover = -1; Invalidate(); }
                base.OnMouseLeave(e);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (!BtnRect(i).Contains(e.Location)) continue;
                    if (i == 0) owner.WindowState = FormWindowState.Minimized;
                    else if (i == 1) Toggle();
                    else owner.Close();
                    return;
                }
                if (e.Button == MouseButtons.Left)
                {
                    ReleaseCapture();
                    SendMessageApi(owner.Handle, 0xA1 /*WM_NCLBUTTONDOWN*/, (IntPtr)2 /*HTCAPTION*/, IntPtr.Zero);
                }
            }

            protected override void OnDoubleClick(EventArgs e)
            {
                Toggle();
                base.OnDoubleClick(e);
            }

            void Toggle()
            {
                owner.WindowState = owner.WindowState == FormWindowState.Maximized
                    ? FormWindowState.Normal : FormWindowState.Maximized;
                Invalidate();
            }
        }

        // ── 液态玻璃背景（深色 + 蓝紫柔光斑）──
        public class GlassBackdrop : Panel
        {
            public GlassBackdrop()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                Dock = DockStyle.Fill;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                Rectangle rc = new Rectangle(0, 0, Width, Height);
                using (System.Drawing.Drawing2D.LinearGradientBrush b = new System.Drawing.Drawing2D.LinearGradientBrush(
                    rc, Color.FromArgb(255, 20, 25, 44), Color.FromArgb(255, 8, 10, 17),
                    System.Drawing.Drawing2D.LinearGradientMode.ForwardDiagonal))
                    g.FillRectangle(b, rc);
                Blob(g, new Rectangle(-160, -180, 620, 520), Color.FromArgb(58, 88, 104, 190));
                Blob(g, new Rectangle(Width - 420, Height - 340, 620, 520), Color.FromArgb(44, 120, 90, 210));
            }

            void Blob(Graphics g, Rectangle r, Color c)
            {
                using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
                {
                    p.AddEllipse(r);
                    using (System.Drawing.Drawing2D.PathGradientBrush b =
                        new System.Drawing.Drawing2D.PathGradientBrush(p))
                    {
                        b.CenterColor = c;
                        b.SurroundColors = new Color[] { Color.FromArgb(0, c) };
                        g.FillPath(b, p);
                    }
                }
            }
        }

        // 直角风格：不再给窗口做系统圆角
        public static void RoundWindow(Form f)
        {
        }

        public static void RoundWindow(Form f, int preference)
        {
        }

        static void RoundFormRegion(Form f, int radius)
        {
            Action update = delegate
            {
                try
                {
                    if (f.WindowState == FormWindowState.Maximized)
                    {
                        f.Region = null;
                        return;
                    }
                    using (GraphicsPath p = Round(new Rectangle(0, 0, f.Width, f.Height), radius))
                    {
                        Region old = f.Region;
                        f.Region = new Region(p);
                        if (old != null) old.Dispose();
                    }
                }
                catch { }
            };
            if (f.IsHandleCreated) update();
            else f.HandleCreated += delegate { update(); };
            f.Resize += delegate { update(); };
        }

        // 统一美化：窗口圆角 + 输入框包裹圆角外框 + 输入框内边距
        public static void PolishForm(Form f)
        {
            RoundWindow(f);
            DarkTitleBar(f);
            WrapInputs(f);
        }

        // 在窗体 Load 时自动美化（此时布局尺寸已确定）
        public static void AttachForm(Form f)
        {
            f.Load += delegate
            {
                try
                {
                    if (f.BackColor == Theme.Card) f.BackColor = Theme.Bg;
                    RoundWindow(f);
                    DarkTitleBar(f);
                    WrapInputs(f);
                }
                catch { }
            };
        }

        public static void WrapInputs(Control root)
        {
            List<Control> list = new List<Control>();
            CollectTextInputs(root, list);
            foreach (Control c in list) WrapOne((TextBox)c);
            WrapNumerics(root);
            RoundChoosers(root);
            FixLabelGaps(root);
        }

        // 输入框变高后，若与上方说明文字贴得太近（<5px），把标签往上挪，避免“挤到一起”
        static void FixLabelGaps(Control root)
        {
            List<Control> shells = new List<Control>();
            CollectShells(root, shells);
            foreach (Control sh in shells)
            {
                Control parent = sh.Parent;
                if (parent == null) continue;
                Label best = null;
                int bestBottom = -1;
                foreach (Control k in parent.Controls)
                {
                    Label lb = k as Label;
                    if (lb == null || !lb.Visible) continue;
                    if (lb.Top >= sh.Top) continue;                    // 只在输入框上方的才是它的说明文字
                    if (lb.Left > sh.Right - 4 || lb.Right < sh.Left + 4) continue;
                    if (lb.Bottom > bestBottom) { bestBottom = lb.Bottom; best = lb; }
                }
                if (best == null) continue;
                int gap = sh.Top - best.Bottom;
                if (gap < 5)
                {
                    int shift = 5 - gap;
                    if (shift > best.Top) shift = best.Top;             // 不能挪出窗体上边
                    if (shift > 0) best.Top -= shift;
                }
            }
        }

        static void CollectShells(Control root, List<Control> list)
        {
            foreach (Control c in root.Controls)
            {
                if (c is InputShell || c is SpinnerShell) { list.Add(c); continue; }
                if (c.HasChildren) CollectShells(c, list);
            }
        }

        static void WrapNumerics(Control root)
        {
            List<Control> list = new List<Control>();
            CollectNumerics(root, list);
            foreach (Control c in list) WrapNumeric((NumericUpDown)c);
        }

        static void CollectNumerics(Control root, List<Control> list)
        {
            foreach (Control c in root.Controls)
            {
                NumericUpDown n = c as NumericUpDown;
                if (n != null) { list.Add(n); continue; }
                if (c.HasChildren) CollectNumerics(c, list);
            }
        }

        static void WrapNumeric(NumericUpDown n)
        {
            Control parent = n.Parent;
            if (parent == null) return;

            if (n.Font.Size < 9.5f) n.Font = new Font("Microsoft YaHei", 9.5F);

            SpinnerShell shell = new SpinnerShell();
            shell.Bounds = n.Bounds;
            shell.Anchor = n.Anchor;
            shell.Dock = n.Dock;
            int targetH = 30;
            if (shell.Height < targetH) shell.Height = targetH;

            n.Dock = DockStyle.None;
            n.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            n.BorderStyle = BorderStyle.None;
            n.BackColor = Theme.Input;

            parent.Controls.Add(shell);
            shell.Controls.Add(n);

            int top = (shell.Height - n.Height) / 2;
            if (top < 2) top = 2;
            n.Location = new Point(3, top);
            n.Width = Math.Max(10, shell.Width - 6);

            n.Enter += delegate
            {
                shell.SetFocus(true);
                // 取消进入时的“全选”，避免内部出现一条窄窄的蓝色高亮
                try
                {
                    n.BeginInvoke((MethodInvoker)delegate
                    {
                        try { n.Select(n.Text.Length, 0); }
                        catch { }
                    });
                }
                catch { }
            };
            n.Leave += delegate { shell.SetFocus(false); };
            n.EnabledChanged += delegate { shell.SetEnabledLook(n.Enabled); };
            if (!n.Enabled) shell.SetEnabledLook(false);
        }

        // 下拉框：放进自绘圆角外壳，去掉系统 3D 边框
        static void RoundChoosers(Control root)
        {
            List<Control> list = new List<Control>();
            CollectCombos(root, list);
            foreach (Control c in list) WrapCombo((ComboBox)c);
        }

        static void CollectCombos(Control root, List<Control> list)
        {
            foreach (Control c in root.Controls)
            {
                if (c is ComboBox) { list.Add(c); continue; }
                if (c.HasChildren) CollectCombos(c, list);
            }
        }

        /// <summary>把控件自身的绘制区域四边各裁掉 inset 像素，避免它压住外壳的边框</summary>
        static void InsetRegion(Control c, int inset)
        {
            Action apply = delegate
            {
                try
                {
                    if (c.Width <= inset * 2 + 2 || c.Height <= inset * 2 + 2) return;
                    Region old = c.Region;
                    c.Region = new Region(new Rectangle(inset, inset,
                        c.Width - inset * 2, c.Height - inset * 2));
                    if (old != null) old.Dispose();
                }
                catch { }
            };
            apply();
            c.SizeChanged += delegate { apply(); };
        }

        static void WrapCombo(ComboBox cb)
        {
            Control parent = cb.Parent;
            if (parent == null) return;
            if (cb.Height < 12) return;

            // 改为自绘：去掉焦点时系统画的“蓝色小条”，聚焦态由外壳统一表现
            cb.FlatStyle = FlatStyle.Flat;
            cb.BackColor = Theme.Input;
            cb.ForeColor = Theme.TextMain;
            cb.DrawMode = DrawMode.OwnerDrawFixed;
            cb.ItemHeight = Math.Max(22, cb.Font.Height + 4);
            cb.DrawItem += ComboDraw;

            InputShell shell = new InputShell();
            shell.Bounds = cb.Bounds;
            shell.Anchor = cb.Anchor;
            shell.Dock = cb.Dock;

            cb.Dock = DockStyle.None;
            cb.Anchor = AnchorStyles.Left | AnchorStyles.Right;

            if (shell.Height < 30) shell.Height = 30;

            parent.Controls.Add(shell);
            shell.Controls.Add(cb);

            int top = (shell.Height - cb.Height) / 2;
            if (top < 1) top = 1;
            // 纯下拉框（DropDownList）的文字是系统画的，落点比控件中心低约 2px，
            // 整体抬高一点，让框内上、下留白看起来一样，不再是“上松下紧”
            if (cb.DropDownStyle == ComboBoxStyle.DropDownList) top -= 2;
            if (top < 0) top = 0;
            cb.Location = new Point(4, top);
            cb.Width = Math.Max(20, shell.Width - 8);

            // 把下拉框自身的绘制区域往里裁 2px：它高度几乎等于外壳高度，白色背景会把
            // 外壳上下的 2px 蓝边压掉一半，看起来就像“上面粗下面细”
            InsetRegion(cb, 2);

            // 盖住 ComboBox 自带的灰色下拉按钮，换成自绘的白色圆角箭头
            // 注意：箭头面板要内缩 3px，别压住外壳的四条边框，否则右边和下边的边框会被白色盖掉，
            // 出现“蓝色高亮只有两边有”的怪样子
            ComboArrow arrow = new ComboArrow();
            arrow.SetBounds(shell.Width - 27, 3, 24, shell.Height - 6);
            arrow.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            arrow.EnabledLook = cb.Enabled;
            shell.Controls.Add(arrow);
            arrow.BringToFront();
            arrow.Click += delegate
            {
                if (!cb.Enabled) return;
                cb.Focus();
                cb.DroppedDown = true;
            };

            cb.Enter += delegate
            {
                shell.SetFocus(true);
                arrow.Hot = true;
                arrow.Invalidate();
                // 可编辑下拉框获得焦点时系统会全选文字，隐藏焦点提示后还会渲染成灰字，
                // 这里取消选中，只留光标，和普通输入框的聚焦效果保持一致
                if (cb.DropDownStyle == ComboBoxStyle.DropDown)
                {
                    try
                    {
                        cb.BeginInvoke((MethodInvoker)delegate
                        {
                            ClearComboSelection(cb);
                        });
                    }
                    catch { }
                }
            };
            cb.MouseDown += delegate
            {
                if (cb.DropDownStyle != ComboBoxStyle.DropDown) return;
                try
                {
                    cb.BeginInvoke((MethodInvoker)delegate { ClearComboSelection(cb); });
                }
                catch { }
            };
            cb.Leave += delegate { shell.SetFocus(false); arrow.Hot = false; arrow.Invalidate(); };
            cb.EnabledChanged += delegate
            {
                shell.SetEnabledLook(cb.Enabled);
                arrow.EnabledLook = cb.Enabled;
                arrow.Invalidate();
            };
            if (!cb.Enabled) shell.SetEnabledLook(false);

            // 关掉系统在聚焦时画的直角焦点框，只保留外壳的圆角蓝边
            HideFocusRect(cb);
            cb.Enter += delegate { HideFocusRect(cb); };
            cb.HandleCreated += delegate { HideFocusRect(cb); };
        }

        const int WM_CHANGEUISTATE = 0x0127;
        const int UIS_SET = 1;
        const int UISF_HIDEFOCUS = 1;
        const int EM_SETSEL = 0x00B1;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT32
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct COMBOBOXINFO
        {
            public int cbSize;
            public RECT32 rcItem;
            public RECT32 rcButton;
            public int stateButton;
            public IntPtr hwndCombo;
            public IntPtr hwndItem;
            public IntPtr hwndList;
        }

        [DllImport("user32.dll")]
        static extern bool GetComboBoxInfo(IntPtr hwnd, ref COMBOBOXINFO info);

        /// <summary>把下拉框内部编辑框的选区折叠到文本末尾（等同于“取消全选”）</summary>
        static void ClearComboSelection(ComboBox cb)
        {
            try
            {
                if (!cb.IsHandleCreated) return;
                COMBOBOXINFO info = new COMBOBOXINFO();
                info.cbSize = Marshal.SizeOf(typeof(COMBOBOXINFO));
                if (GetComboBoxInfo(cb.Handle, ref info) && info.hwndItem != IntPtr.Zero)
                {
                    int len = cb.Text.Length;
                    SendMessage(info.hwndItem, EM_SETSEL, (IntPtr)len, (IntPtr)len);
                }
                else
                {
                    cb.SelectionLength = 0;
                    cb.SelectionStart = cb.Text.Length;
                }
                cb.Invalidate();
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ReleaseCaptureApi();

        public static void ReleaseCapture() { try { ReleaseCaptureApi(); } catch { } }

        public static void SendMessageApi(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam)
        {
            try { SendMessage(hWnd, msg, wParam, lParam); } catch { }
        }

        // UISF_HIDEFOCUS：让控件在有焦点时不显示虚线/实线焦点矩形
        static void HideFocusRect(Control c)
        {
            try
            {
                if (!c.IsHandleCreated) return;
                IntPtr w = (IntPtr)(UIS_SET | (UISF_HIDEFOCUS << 16));
                SendMessage(c.Handle, WM_CHANGEUISTATE, w, IntPtr.Zero);
            }
            catch { }
        }

        static void ComboDraw(object sender, DrawItemEventArgs e)
        {
            ComboBox cb = (ComboBox)sender;
            bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
            bool sel = ((e.State & DrawItemState.Selected) != 0) && !edit;
            Color bg = sel ? Theme.Primary : Theme.Card;
            using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            if (e.Index < 0 || e.Index >= cb.Items.Count) return;
            string txt = cb.GetItemText(cb.Items[e.Index]);
            Color fg = sel ? Color.White : (cb.Enabled ? Theme.TextMain : Theme.TextSub);
            int ty = e.Bounds.Y + (edit ? 3 : 0);
            Rectangle tr = new Rectangle(e.Bounds.X + 4, ty, Math.Max(4, e.Bounds.Width - 26), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, txt, cb.Font, tr, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        static void CollectTextInputs(Control root, List<Control> list)
        {
            foreach (Control c in root.Controls)
            {
                if (c is RichTextBox) continue;
                if (c is NumericUpDown) continue;   // 数字框内部自带文本框，不能拆
                TextBox tb = c as TextBox;
                if (tb != null && tb.BorderStyle != BorderStyle.None)
                    list.Add(tb);
                if (c.HasChildren) CollectTextInputs(c, list);
            }
        }

        static void WrapOne(TextBox tb)
        {
            Control parent = tb.Parent;
            if (parent == null) return;

            InputShell shell = new InputShell();
            shell.Bounds = tb.Bounds;
            shell.Anchor = tb.Anchor;
            shell.Dock = tb.Dock;

            bool multiline = tb.Multiline;
            int h = tb.Height;
            Color bg = tb.BackColor;
            if (bg.ToArgb() == Color.White.ToArgb() || bg.ToArgb() == SystemColors.Window.ToArgb() ||
                bg.ToArgb() == SystemColors.Control.ToArgb())
                bg = Theme.Input;
            if (tb.ForeColor.ToArgb() == Color.Black.ToArgb() || tb.ForeColor.ToArgb() == SystemColors.WindowText.ToArgb())
                tb.ForeColor = Theme.TextMain;

            tb.Dock = DockStyle.None;
            tb.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = bg;
            shell.BackColor = bg;

            parent.Controls.Add(shell);
            shell.Controls.Add(tb);

            int padH = 9;
            if (!multiline && shell.Height < 30) shell.Height = 30;
            int top;
            if (multiline) top = 7;
            else top = (shell.Height - tb.PreferredHeight) / 2;
            if (top < 1) top = 1;
            tb.Location = new Point(padH, top);
            tb.Width = Math.Max(10, shell.Width - padH * 2);
            if (multiline) tb.Height = Math.Max(10, shell.Height - top * 2);

            tb.Enter += delegate { shell.SetFocus(true); };
            tb.Leave += delegate { shell.SetFocus(false); };
            tb.EnabledChanged += delegate { shell.SetEnabledLook(tb.Enabled); };
            if (!tb.Enabled) shell.SetEnabledLook(false);

            // 保持原来插入顺序：让 shell 排到 tb 原来所在的 z 序
            shell.BringToFront();
        }
    }

    // 盖住 ComboBox 自带的灰色下拉按钮：白底 + 与外壳一致的边框 + 细箭头
    class ComboArrow : Panel
    {
        public bool Hot;
        public bool EnabledLook = true;

        public ComboArrow()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Input;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // 底色与输入区一致：ComboBox 自身是深色底，若这里填渐变会在箭头处
            // 出现一块比输入区更浅的方块；边框交给外壳整体绘制，四条边才连续
            g.Clear(Theme.Input);

            int cx = Width / 2, cy = Height / 2;
            Color c = Hot ? Theme.Accent : Theme.TextSub;
            if (!EnabledLook) c = Theme.LineSoft;
            using (SolidBrush b = new SolidBrush(c))
            {
                Point[] pts = new Point[]
                {
                    new Point(cx - 4, cy - 3),
                    new Point(cx + 4, cy - 3),
                    new Point(cx, cy + 3)
                };
                g.FillPolygon(b, pts);
            }
        }
    }

    class InputShell : Panel
    {
        bool focus;
        bool enabledLook = true;

        public InputShell()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Input;
        }

        public void SetFocus(bool f)
        {
            if (focus != f) { focus = f; Invalidate(); }
        }

        public void SetEnabledLook(bool e)
        {
            if (enabledLook != e)
            {
                enabledLook = e;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(BackColor);
            int w = Math.Max(2, Width), h = Math.Max(2, Height);
            bool plain = (BackColor != Theme.Input);
            bool hot = focus && enabledLook;
            using (GraphicsPath gp = Ui.Round(new Rectangle(0, 0, w - 1, h - 1), Ui.InputRadius))
            {
                if (plain)
                {
                    using (SolidBrush b = new SolidBrush(BackColor)) e.Graphics.FillPath(b, gp);
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(Theme.Input)) e.Graphics.FillPath(b, gp);
                }
            }

            Ui.DrawInputBorder(e.Graphics, w, h, hot, enabledLook, Ui.InputRadius);
        }
    }

    class SpinnerShell : Panel
    {
        bool focus;
        bool enabledLook = true;

        public SpinnerShell()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Input;
        }

        public void SetFocus(bool f) { if (focus != f) { focus = f; Invalidate(); } }
        public void SetEnabledLook(bool e) { if (enabledLook != e) { enabledLook = e; Invalidate(); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent != null ? Parent.BackColor : BackColor);
            int w = Math.Max(2, Width), h = Math.Max(2, Height);
            bool hot = focus && enabledLook;
            using (GraphicsPath gp = Ui.Round(new Rectangle(0, 0, w - 1, h - 1), 7))
            {
                using (SolidBrush b = new SolidBrush(Theme.Input)) e.Graphics.FillPath(b, gp);
            }

            Color line;
            if (!enabledLook) line = Theme.LineSoft;
            else if (hot) line = Theme.Accent;
            else line = Theme.Line;

            if (hot)
            {
                using (Pen glow = new Pen(Color.FromArgb(70, 122, 138, 205)))
                using (GraphicsPath gg = Ui.Round(new Rectangle(0, 0, w - 1, h - 1), 7))
                    e.Graphics.DrawPath(glow, gg);

                using (GraphicsPath bp = Ui.Round(new Rectangle(1, 1, w - 3, h - 3), 6))
                using (Pen pen = new Pen(line))
                {
                    pen.Width = 1.5f;
                    e.Graphics.DrawPath(pen, bp);
                }
                return;
            }

            using (GraphicsPath bp = Ui.Round(new Rectangle(0, 0, w - 1, h - 1), 7))
            using (Pen pen = new Pen(line))
                e.Graphics.DrawPath(pen, bp);

            using (Pen sh = new Pen(Color.FromArgb(70, 0, 0, 0)))
                e.Graphics.DrawLine(sh, 4, 1, w - 5, 1);
            using (Pen hl = new Pen(Color.FromArgb(26, 255, 255, 255)))
                e.Graphics.DrawLine(hl, 4, h - 2, w - 5, h - 2);
        }
    }

    class ShareInfo
    {
        public string Name = "";
        public string Path = "";
        public string Remark = "";
        public uint Type;
        public uint CurrentUses;
        public uint MaxUses;
        public string PermText = "";
        public bool Disabled;                       // 本程序停用的共享（共享已移除，配置保留在本地记录中）
        public List<AclEntry> StoredAcl = new List<AclEntry>();

        public bool IsDisk { get { return (Type & 0x0000FFFF) == 0; } }
        public bool IsSpecial { get { return (Type & 0x80000000) != 0; } }

        public string TypeText
        {
            get
            {
                if (Disabled) return "已停用";
                uint t = Type & 0x0000FFFF;
                string s = t == 0 ? "磁盘" : (t == 1 ? "打印机" : (t == 2 ? "设备" : (t == 3 ? "IPC" : "其他")));
                if (IsSpecial) s = s + "·特殊";
                return s;
            }
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct SHARE_INFO_2
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string netname;
            public uint type;
            [MarshalAs(UnmanagedType.LPWStr)] public string remark;
            public uint permissions;
            public uint max_uses;
            public uint current_uses;
            [MarshalAs(UnmanagedType.LPWStr)] public string path;
            [MarshalAs(UnmanagedType.LPWStr)] public string passwd;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SHARE_INFO_1004 { public IntPtr remark; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SHARE_INFO_1006 { public uint max_uses; }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetShareEnum(string server, int level, out IntPtr buf, int prefmaxlen, out int entriesread, out int totalentries, IntPtr resume);

        [DllImport("netapi32.dll")]
        public static extern int NetApiBufferFree(IntPtr buf);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetShareAdd(string server, int level, IntPtr buf, out int parm_err);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetShareDel(string server, string netname, int reserved);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetShareSetInfo(string server, string netname, int level, IntPtr buf, out int parm_err);

        [StructLayout(LayoutKind.Sequential)]
        public struct SERVICE_STATUS
        {
            public uint dwServiceType;
            public uint dwCurrentState;
            public uint dwControlsAccepted;
            public uint dwWin32ExitCode;
            public uint dwServiceSpecificExitCode;
            public uint dwCheckPoint;
            public uint dwWaitHint;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr OpenSCManager(string machine, string db, uint access);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr OpenService(IntPtr scm, string name, uint access);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool QueryServiceStatus(IntPtr svc, ref SERVICE_STATUS st);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool CloseServiceHandle(IntPtr h);
    }

    class AclEntry
    {
        public string Account = "";
        public string Right = "";
    }

    static class ShareService
    {
        public static string ComputerName { get { return Environment.MachineName; } }

        // Server 服务（LanmanServer）停止时，NetShareEnum 会卡 40 秒才返回 1723；先快速判掉，给出能照着做的提示
        public static bool ServerServiceRunning()
        {
            const uint SC_MANAGER_CONNECT = 0x0001;
            const uint SERVICE_QUERY_STATUS = 0x0004;
            IntPtr scm = IntPtr.Zero;
            IntPtr svc = IntPtr.Zero;
            try
            {
                scm = Native.OpenSCManager(null, null, SC_MANAGER_CONNECT);
                if (scm == IntPtr.Zero) return true;
                svc = Native.OpenService(scm, "LanmanServer", SERVICE_QUERY_STATUS);
                if (svc == IntPtr.Zero) return false;
                Native.SERVICE_STATUS st = new Native.SERVICE_STATUS();
                if (!Native.QueryServiceStatus(svc, ref st)) return true;
                return st.dwCurrentState == 4;   // SERVICE_RUNNING
            }
            catch { return true; }
            finally
            {
                if (svc != IntPtr.Zero) Native.CloseServiceHandle(svc);
                if (scm != IntPtr.Zero) Native.CloseServiceHandle(scm);
            }
        }

        public const string ServerStoppedTip = "Windows 的「Server」服务（LanmanServer）没有运行，本机共享列表读不出来。\r\n" +
            "处理方法：Win+R 输入 services.msc → 找到 Server → 右键启动；能长期用的机器把启动类型改成「自动」。\r\n" +
            "提示：这个服务被停掉时，别人也访问不到这台电脑上的共享。";

        public static bool IsAdmin
        {
            get
            {
                try
                {
                    WindowsIdentity id = WindowsIdentity.GetCurrent();
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch { return false; }
            }
        }

        public static string ErrText(int code, int parm)
        {
            switch (code)
            {
                case 5: return "拒绝访问（需要管理员权限）";
                case 87: return "参数错误" + (parm > 0 ? "（字段 " + parm + "）" : "");
                case 2118: return "该共享名已存在，请换一个名称";
                case 2318: return "指定的共享不存在";
                case 2116: return "该共享名不存在";
                case 234: return "缓冲区不足";
                case 53: return "找不到网络路径";
                case 1722: return "RPC 服务器不可用（请检查 Server 服务是否运行）";
                default: return "操作失败，错误码 " + code;
            }
        }

        public static List<ShareInfo> EnumShares()
        {
            if (!ServerServiceRunning()) throw new Exception(ServerStoppedTip);
            List<ShareInfo> list = new List<ShareInfo>();
            IntPtr buf;
            int read, total;
            int rc = Native.NetShareEnum(null, 2, out buf, -1, out read, out total, IntPtr.Zero);
            if (rc != 0) throw new Exception("枚举共享失败：" + ErrText(rc, 0));
            try
            {
                int size = Marshal.SizeOf(typeof(Native.SHARE_INFO_2));
                IntPtr p = buf;
                for (int i = 0; i < read; i++)
                {
                    Native.SHARE_INFO_2 si = (Native.SHARE_INFO_2)Marshal.PtrToStructure(p, typeof(Native.SHARE_INFO_2));
                    ShareInfo s = new ShareInfo();
                    s.Name = si.netname == null ? "" : si.netname;
                    s.Path = si.path == null ? "" : si.path;
                    s.Remark = si.remark == null ? "" : si.remark;
                    s.Type = si.type;
                    s.CurrentUses = si.current_uses;
                    s.MaxUses = si.max_uses;
                    list.Add(s);
                    p = new IntPtr(p.ToInt64() + size);
                }
            }
            finally
            {
                Native.NetApiBufferFree(buf);
            }
            // 追加已停用的共享（共享本体已移除，配置保存在本地记录中，列表中仍可见以便重新启用）
            try
            {
                foreach (ShareInfo d in LoadDisabledShares())
                {
                    bool dup = false;
                    foreach (ShareInfo e in list)
                        if (e.Name.Equals(d.Name, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (dup) continue;
                    d.Disabled = true;
                    d.Type = 0;
                    d.CurrentUses = 0;
                    List<string> accs = new List<string>();
                    foreach (AclEntry ae in d.StoredAcl)
                        if (!accs.Contains(ae.Account)) accs.Add(ae.Account);
                    d.PermText = string.Join("，", accs.ToArray());
                    list.Add(d);
                }
            }
            catch { }
            return list;
        }

        static string DisabledStorePath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ShareKeeper");
                try { Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "disabled_shares.dat");
            }
        }

        static string B64(string v) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(v == null ? "" : v)); }

        static string UnB64(string v)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(v)); }
            catch { return ""; }
        }

        static List<ShareInfo> LoadDisabledShares()
        {
            List<ShareInfo> list = new List<ShareInfo>();
            string file = DisabledStorePath;
            if (!File.Exists(file)) return list;
            string[] lines;
            try { lines = File.ReadAllLines(file, Encoding.UTF8); }
            catch { return list; }
            ShareInfo cur = null;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line == "BEGIN") { cur = new ShareInfo(); continue; }
                if (line == "END") { if (cur != null && cur.Name.Length > 0) list.Add(cur); cur = null; continue; }
                if (cur == null || line.IndexOf('=') < 0) continue;
                int eq = line.IndexOf('=');
                string k = line.Substring(0, eq);
                string v = line.Substring(eq + 1);
                if (k == "NAME") cur.Name = UnB64(v);
                else if (k == "PATH") cur.Path = UnB64(v);
                else if (k == "DESC") cur.Remark = UnB64(v);
                else if (k == "MAX") { uint mv; uint.TryParse(v, out mv); cur.MaxUses = mv; }
                else if (k == "ACL")
                {
                    int bar = v.IndexOf('|');
                    if (bar > 0)
                    {
                        AclEntry e = new AclEntry();
                        e.Account = UnB64(v.Substring(0, bar));
                        e.Right = v.Substring(bar + 1);
                        if (e.Account.Length > 0) cur.StoredAcl.Add(e);
                    }
                }
            }
            return list;
        }

        static void SaveDisabledShares(List<ShareInfo> list)
        {
            StringBuilder sb = new StringBuilder();
            foreach (ShareInfo d in list)
            {
                sb.AppendLine("BEGIN");
                sb.AppendLine("NAME=" + B64(d.Name));
                sb.AppendLine("PATH=" + B64(d.Path));
                sb.AppendLine("DESC=" + B64(d.Remark));
                sb.AppendLine("MAX=" + d.MaxUses);
                foreach (AclEntry e in d.StoredAcl)
                    sb.AppendLine("ACL=" + B64(e.Account) + "|" + (e.Right == null ? "" : e.Right));
                sb.AppendLine("END");
            }
            File.WriteAllText(DisabledStorePath, sb.ToString(), new UTF8Encoding(false));
        }

        // 清空共享 ACL 后按记录逐个账户恢复各自的权限级别
        public static List<string> RestoreShareAcl(string name, List<AclEntry> acl)
        {
            List<string> fails = new List<string>();
            StringBuilder sc = new StringBuilder();
            sc.Append("$n='" + Esc(name) + "';\r\n");
            sc.Append("Get-SmbShareAccess -Name $n -ErrorAction SilentlyContinue | ForEach-Object { Revoke-SmbShareAccess -Name $n -AccountName $_.AccountName -Force -ErrorAction SilentlyContinue | Out-Null };\r\n");
            sc.Append("$fail=@();\r\n");
            foreach (AclEntry e in acl)
            {
                if (e.Account.Length == 0) continue;
                string right = e.Right;
                if (!right.Equals("Read", StringComparison.OrdinalIgnoreCase)
                    && !right.Equals("Change", StringComparison.OrdinalIgnoreCase)
                    && !right.Equals("Full", StringComparison.OrdinalIgnoreCase))
                    right = "Read";
                sc.Append("try { Grant-SmbShareAccess -Name $n -AccountName '" + Esc(e.Account) + "' -AccessRight " + right + " -Force -ErrorAction Stop | Out-Null } catch { $fail += '" + Esc(e.Account) + "' };\r\n");
            }
            sc.Append("try { Grant-SmbShareAccess -Name $n -AccountName 'Administrators' -AccessRight Full -Force -ErrorAction Stop | Out-Null } catch { };\r\n");
            sc.Append("if($fail.Count -gt 0){ 'FAIL:' + ($fail -join ',') } else { 'OK' }");
            string r = RunPS(sc.ToString()).Trim();
            if (r.StartsWith("FAIL:", StringComparison.OrdinalIgnoreCase))
            {
                string body = r.Substring(5).Trim();
                if (body.Length > 0) fails.AddRange(body.Split(','));
            }
            return fails;
        }

        public static void CreateShare(string path, string name, string remark, uint maxUses)
        {
            Native.SHARE_INFO_2 si = new Native.SHARE_INFO_2();
            si.netname = name;
            si.type = 0;
            si.remark = remark == null ? "" : remark;
            si.permissions = 0xFFFFFFFF;
            si.max_uses = maxUses;
            si.current_uses = 0;
            si.path = path;
            si.passwd = null;

            int size = Marshal.SizeOf(typeof(Native.SHARE_INFO_2));
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(si, p, false);
                int parm;
                int rc = Native.NetShareAdd(null, 2, p, out parm);
                if (rc != 0) throw new Exception(ErrText(rc, parm));
            }
            finally
            {
                try { Marshal.DestroyStructure(p, typeof(Native.SHARE_INFO_2)); }
                catch { }
                Marshal.FreeHGlobal(p);
            }
        }

        public static void DeleteShare(string name)
        {
            List<ShareInfo> recs = LoadDisabledShares();
            bool wasDisabled = false;
            foreach (ShareInfo d in recs)
                if (d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { wasDisabled = true; break; }
            if (!wasDisabled)
            {
                int rc = Native.NetShareDel(null, name, 0);
                if (rc != 0) throw new Exception(ErrText(rc, 0));
            }
            // 同时清掉对应的停用记录（如果存在）
            bool changed = false;
            for (int i = recs.Count - 1; i >= 0; i--)
                if (recs[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { recs.RemoveAt(i); changed = true; }
            if (changed) SaveDisabledShares(recs);
        }

        public static void SetInfo(string name, string remark, uint maxUses)
        {
            string path = "";
            uint type = 0;
            bool active = false;
            foreach (ShareInfo s in EnumShares())
            {
                if (!s.Disabled && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    path = s.Path;
                    type = s.Type;
                    active = true;
                    break;
                }
            }
            if (!active)
            {
                // 共享处于停用状态：说明和连接数只更新到本地停用记录里
                List<ShareInfo> recs = LoadDisabledShares();
                bool found = false;
                foreach (ShareInfo d in recs)
                    if (d.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        d.Remark = remark == null ? "" : remark;
                        d.MaxUses = maxUses;
                        found = true;
                    }
                if (found) { SaveDisabledShares(recs); return; }
            }

            Native.SHARE_INFO_2 si = new Native.SHARE_INFO_2();
            si.netname = name;
            si.type = type;
            si.remark = remark == null ? "" : remark;
            si.permissions = 0xFFFFFFFF;
            si.max_uses = maxUses;
            si.current_uses = 0;
            si.path = path;
            si.passwd = null;

            int size = Marshal.SizeOf(typeof(Native.SHARE_INFO_2));
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(si, p, false);
                int parm;
                int rc = Native.NetShareSetInfo(null, name, 2, p, out parm);
                if (rc != 0) throw new Exception(ErrText(rc, parm));
            }
            finally
            {
                try { Marshal.DestroyStructure(p, typeof(Native.SHARE_INFO_2)); }
                catch { }
                Marshal.FreeHGlobal(p);
            }
        }

        public static string RunPS(string script)
        {
            // 优先进程内执行：不启动 powershell.exe，避免被杀毒软件按隐藏窗口拦截
            string psErr;
            int psCode;
            string psOut = Fusion.Ps.Run(script, 120000, out psErr, out psCode);
            if (psOut != null)
            {
                if (psCode != 0 && !string.IsNullOrEmpty(psErr)) return psOut + "\r\n" + psErr;
                return psOut;
            }

            string prefix = "[Console]::OutputEncoding=[Text.Encoding]::UTF8;\r\n" +
                "$ProgressPreference='SilentlyContinue';\r\n$ErrorActionPreference='Continue';\r\n";
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(prefix + script));
            ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            StringBuilder sbOut = new StringBuilder();
            StringBuilder sbErr = new StringBuilder();
            object gate = new object();
            using (Process p = Process.Start(psi))
            {
                // 异步收输出：避免管道被写满时双方互等（界面假死）
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (gate) sbOut.AppendLine(e.Data);
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (gate) sbErr.AppendLine(e.Data);
                };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                bool exited = p.WaitForExit(120000);
                if (!exited)
                {
                    try { p.Kill(); }
                    catch { }
                    try { p.WaitForExit(3000); }
                    catch { }
                }
                else
                {
                    p.WaitForExit();   // 确保异步输出已经收完
                }
                string o, err;
                lock (gate)
                {
                    o = sbOut.ToString();
                    err = sbErr.ToString().Trim();
                }
                if (!exited) return o + "\r\n（命令执行超时，已终止）";
                // 非 0 退出时把 stderr 并入返回文本，界面上能看到失败原因
                if (p.ExitCode != 0 && err.Length > 0) return o + "\r\n" + err;
                return o;
            }
        }

        static string Esc(string s)
        {
            return (s == null ? "" : s).Replace("'", "''");
        }

        public static Dictionary<string, string> GetShareAclMap()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!ServerServiceRunning()) return map;
            string outp = RunPS(
                "foreach($s in Get-SmbShare){\r\n" +
                "  $n=$s.Name;\r\n" +
                "  try { Get-SmbShareAccess -Name $n -ErrorAction Stop | ForEach-Object { $_.Name + '|' + $_.AccountName + '|' + $_.AccessRight + '|' + $_.AccessControlType } } catch { }\r\n" +
                "}");
            Dictionary<string, List<string>> tmp = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string[] lines = outp.Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.IndexOf('|') < 0) continue;
                string[] parts = line.Split('|');
                if (parts.Length < 3) continue;
                string nm = parts[0].Trim();
                string acct = parts[1].Trim();
                string right = parts[2].Trim();
                string typ = parts.Length > 3 ? parts[3].Trim() : "Allow";
                string r = right == "Full" ? "完全控制" : (right == "Change" ? "更改" : (right == "Read" ? "读取" : right));
                if (typ == "Deny") r = "拒绝";
                string entry = acct + "·" + r;
                if (!tmp.ContainsKey(nm)) tmp[nm] = new List<string>();
                if (!tmp[nm].Contains(entry)) tmp[nm].Add(entry);
            }
            foreach (KeyValuePair<string, List<string>> kv in tmp)
                map[kv.Key] = string.Join("，", kv.Value.ToArray());
            return map;
        }

        public static List<AclEntry> GetShareAcl(string name)
        {
            List<AclEntry> list = new List<AclEntry>();
            if (string.IsNullOrEmpty(name)) return list;
            string outp = RunPS("try { Get-SmbShareAccess -Name '" + Esc(name) + "' -ErrorAction Stop | ForEach-Object { $_.AccountName + '|' + $_.AccessRight + '|' + $_.AccessControlType } } catch { }");
            foreach (string raw in outp.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.IndexOf('|') < 0) continue;
                string[] p = line.Split('|');
                if (p.Length < 3) continue;
                if (!p[2].Trim().Equals("Allow", StringComparison.OrdinalIgnoreCase)) continue;
                AclEntry e = new AclEntry();
                e.Account = p[0].Trim();
                e.Right = p[1].Trim();
                if (e.Account.Length > 0) list.Add(e);
            }
            return list;
        }

        // 多账户授权：撤销原有权限后，给每个账户授予同一级别；返回授权失败的账户列表
        public static List<string> ApplyShareAclMulti(string name, List<string> accounts, string right)
        {
            List<string> fails = new List<string>();
            StringBuilder arr = new StringBuilder();
            for (int i = 0; i < accounts.Count; i++)
            {
                if (i > 0) arr.Append(",");
                arr.Append("'").Append(Esc(accounts[i])).Append("'");
            }
            string script =
                "$n='" + Esc(name) + "'; $rights='" + right + "'; $accts=@(" + arr + ");\r\n" +
                "Get-SmbShareAccess -Name $n -ErrorAction SilentlyContinue | ForEach-Object { Revoke-SmbShareAccess -Name $n -AccountName $_.AccountName -Force -ErrorAction SilentlyContinue | Out-Null };\r\n" +
                "$fail=@();\r\n" +
                "foreach($a in $accts){ try { Grant-SmbShareAccess -Name $n -AccountName $a -AccessRight $rights -Force -ErrorAction Stop | Out-Null } catch { $fail += $a } };\r\n" +
                "try { Grant-SmbShareAccess -Name $n -AccountName 'Administrators' -AccessRight Full -Force -ErrorAction Stop | Out-Null } catch { };\r\n" +
                "if($fail.Count -gt 0){ 'FAIL:' + ($fail -join ',') } else { 'OK' }";
            string r = RunPS(script).Trim();
            if (r.StartsWith("FAIL:", StringComparison.OrdinalIgnoreCase))
            {
                string body = r.Substring(5).Trim();
                if (body.Length > 0) fails.AddRange(body.Split(','));
            }
            return fails;
        }

        // 清空共享 ACL 后授予单一账户
        public static void ApplyShareAcl(string name, string account, string right)
        {
            string script =
                "$n='" + Esc(name) + "'; $a='" + Esc(account) + "';\r\n" +
                "Get-SmbShareAccess -Name $n -ErrorAction SilentlyContinue | ForEach-Object { Revoke-SmbShareAccess -Name $n -AccountName $_.AccountName -Force -ErrorAction SilentlyContinue | Out-Null };\r\n" +
                "Grant-SmbShareAccess -Name $n -AccountName $a -AccessRight " + right + " -Force | Out-Null;\r\n" +
                "try { Grant-SmbShareAccess -Name $n -AccountName 'Administrators' -AccessRight Full -Force -ErrorAction Stop | Out-Null } catch { };\r\n" +
                "if($?){'OK'}else{'FAIL'}";
            string r = RunPS(script);
            if (r.IndexOf("FAIL", StringComparison.OrdinalIgnoreCase) >= 0 && r.IndexOf("OK", StringComparison.OrdinalIgnoreCase) < 0)
                throw new Exception("设置共享权限失败，请确认账户名“" + account + "”存在且格式正确");
        }

        // 拼命令行参数：结尾连续的 '\' 数量翻倍后再包引号。
        // 否则 "D:\" 会把自己后面的引号转义掉，icacls / net 拿到的参数就错位了。
        static string QuoteArg(string s)
        {
            string v = s == null ? "" : s;
            int n = 0;
            for (int i = v.Length - 1; i >= 0 && v[i] == '\\'; i--) n++;
            if (n > 0) v = v + new string('\\', n);
            return "\"" + v + "\"";
        }

        public static void ApplyNtfs(string path, string account, string right)
        {
            string lvl = right == "Full" ? "(OI)(CI)F" : (right == "Change" ? "(OI)(CI)M" : "(OI)(CI)R");
            string acct = account.Equals("Everyone", StringComparison.OrdinalIgnoreCase) ? "*S-1-1-0" : account;
            string args = QuoteArg(path) + " /grant " + QuoteArg(acct + ":" + lvl) + " /C /Q";
            ProcessStartInfo psi = new ProcessStartInfo("icacls.exe", args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                // 异步收输出，避免大目录时管道写满卡死；最多等 5 分钟
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(300000))
                {
                    try { p.Kill(); }
                    catch { }
                    throw new Exception("设置 NTFS 权限超时（目录过大或磁盘卡顿）");
                }
                p.WaitForExit();
                if (p.ExitCode != 0) throw new Exception("设置 NTFS 权限失败（icacls 返回 " + p.ExitCode + "），请检查账户名");
            }
        }

        public static void SetEnabled(string name, bool enable)
        {
            if (string.IsNullOrEmpty(name)) return;
            List<ShareInfo> recs = LoadDisabledShares();
            ShareInfo rec = null;
            foreach (ShareInfo d in recs)
                if (d.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { rec = d; break; }

            ShareInfo activeInfo = null;
            foreach (ShareInfo s in EnumShares())
                if (!s.Disabled && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { activeInfo = s; break; }

            if (!enable)
            {
                if (activeInfo == null) return;   // 已经停用或不存在
                // 记录当前的说明、连接数和共享权限，然后移除共享本体；文件夹和 NTFS 权限保持不动
                ShareInfo d = new ShareInfo();
                d.Name = activeInfo.Name;
                d.Path = activeInfo.Path;
                d.Remark = activeInfo.Remark;
                d.MaxUses = activeInfo.MaxUses;
                d.StoredAcl = GetShareAcl(activeInfo.Name);
                if (rec != null) recs.Remove(rec);
                recs.Add(d);
                SaveDisabledShares(recs);
                try
                {
                    int rc = Native.NetShareDel(null, activeInfo.Name, 0);
                    if (rc != 0) throw new Exception(ErrText(rc, 0));
                }
                catch
                {
                    recs.Remove(d);
                    SaveDisabledShares(recs);
                    throw;
                }
                return;
            }

            if (activeInfo != null)
            {
                // 已经是启用状态；顺手清掉可能残留的旧停用记录
                if (rec != null) { recs.Remove(rec); SaveDisabledShares(recs); }
                return;
            }
            if (rec == null) return;   // 既没有这个共享，也没有停用记录
            if (rec.Path.Length > 0 && !Directory.Exists(rec.Path))
                throw new Exception("无法重新启用“" + rec.Name + "”：共享的文件夹已不存在（" + rec.Path + "）");
            // 停用记录可能是旧版本留下的 C$ / D$（磁盘根目录），重新启用前必须拦住，
            // 否则等于把整个磁盘又共享出去
            if (FolderPickForm.IsRootPath(rec.Path))
                throw new Exception("无法重新启用“" + rec.Name + "”：该共享指向磁盘根目录，" + rec.Path + "，按规则不允许共享磁盘根目录，请改用手动共享某个文件夹。");
            CreateShare(rec.Path, rec.Name, rec.Remark, rec.MaxUses);
            recs.Remove(rec);
            SaveDisabledShares(recs);
            List<string> fails = RestoreShareAcl(rec.Name, rec.StoredAcl);
            if (fails.Count > 0)
                throw new Exception("共享已重新启用，但部分账户权限未能恢复：" + string.Join("，", fails.ToArray()) + "。请点「编辑」重新授权。");
        }
        public static void EnableAnonymous()
        {
            RunPS("try { Get-LocalUser -Name 'Guest' -ErrorAction Stop | Enable-LocalUser } catch { net user guest /active:yes | Out-Null }");
            RunPS("Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Lsa' -Name everyoneincludesanonymous -Value 1 -Type DWord -Force");
            RunPS("Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Lsa' -Name LimitBlankPasswordUse -Value 0 -Type DWord -Force");
        }

        public static string FixEnvironment()
        {
            string script =
                "Set-Service -Name LanmanServer -StartupType Automatic -ErrorAction SilentlyContinue;\r\n" +
                "Start-Service -Name LanmanServer -ErrorAction SilentlyContinue;\r\n" +
                "$fw=New-Object -ComObject HNetCfg.FwPolicy2;\r\n" +
                "foreach($r in $fw.Rules){ if($r.Grouping -eq '@FirewallAPI.dll,-28502' -or $r.Grouping -eq '@FirewallAPI.dll,-32752'){ try{ $r.Enabled=$true }catch{ } } }\r\n" +
                "$s=(Get-Service LanmanServer).Status;\r\n" +
                "$a=0; $b=0;\r\n" +
                "foreach($r in $fw.Rules){ if(-not $r.Enabled){ if($r.Grouping -eq '@FirewallAPI.dll,-28502'){ $a=$a+1 } elseif($r.Grouping -eq '@FirewallAPI.dll,-32752'){ $b=$b+1 } } }\r\n" +
                "$s.ToString() + '|' + $a + '|' + $b";
            return RunPS(script).Trim();
        }
    }

    class ShadowHost : Panel
    {
        public int Radius = 12;
        public int Blur = 5;
        public int OffsetY = 2;
        Control shadowTarget;

        public ShadowHost()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            base.OnControlAdded(e);
            if (shadowTarget == null)
            {
                shadowTarget = e.Control;
                shadowTarget.Resize += delegate { Invalidate(); };
                shadowTarget.LocationChanged += delegate { Invalidate(); };
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (shadowTarget == null || !shadowTarget.Visible) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = shadowTarget.Bounds;
            for (int i = Blur; i >= 0; i--)
            {
                double t = Blur == 0 ? 0 : (double)i / Blur;
                int alpha = (int)Math.Round(2.5 * (1 - t) * (1 - t));
                Rectangle rr = new Rectangle(r.X - i, r.Y - i + OffsetY, r.Width + i * 2, r.Height + i * 2);
                if (rr.Width <= 0 || rr.Height <= 0) continue;
                using (GraphicsPath p = Ui.Round(rr, Radius + i))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha + 8, 0, 0, 0)))
                    e.Graphics.FillPath(b, p);
            }
        }
    }

    class GradientPanel : Panel
    {
        public Color C1 = Color.FromArgb(255, 255, 255);
        public Color C2 = Color.FromArgb(245, 247, 251);
        public int Radius = 0;
        public GradientPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            int w = Math.Max(1, Width), h = Math.Max(1, Height);
            if (Radius <= 0)
            {
                using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(0, 0, w, h), C1, C2, 0f))
                    e.Graphics.FillRectangle(b, new Rectangle(0, 0, w, h));
                return;
            }
            e.Graphics.Clear(Parent != null ? Parent.BackColor : BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Ui.Round(new Rectangle(0, 0, w, h), Radius))
            using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(0, 0, w, h), C1, C2, 0f))
                e.Graphics.FillPath(b, p);
        }
    }

    class FlatButton : Button
    {
        public Color Fill = Theme.Card;
        public Color Border = Theme.Line;
        public Color TextColor = Theme.TextMain;
        public int Radius = 0;
        bool hover, down;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei", 9F);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb(a.A,
                (int)(a.R * (1 - t) + b.R * t),
                (int)(a.G * (1 - t) + b.G * t),
                (int)(a.B * (1 - t) + b.B * t));
        }

        // 浅色按钮压暗、深色按钮提亮
        static Color Tint(Color c, double t)
        {
            int lum = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
            return lum > 190 ? Mix(c, Color.Black, t) : Mix(c, Color.White, t);
        }

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Fill, border = Border, txt = TextColor;
            if (!Enabled)
            {
                fill = Theme.CardAlt;
                border = Theme.LineSoft;
                txt = Theme.TextSub;
            }
            else
            {
                if (down) fill = Tint(fill, 0.10);
                else if (hover) fill = Tint(fill, 0.05);
            }
            using (GraphicsPath gp = RoundRect(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(fill)) e.Graphics.FillPath(b, gp);
                if (border.A > 0)
                    using (Pen pen = new Pen(border)) e.Graphics.DrawPath(pen, gp);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, r, txt,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>指标卡横条：四张白卡 + 圆角图标块 + 大号细体数字（单色系风格）</summary>
    class StatStrip : Panel
    {
        public class Item
        {
            public string Label = "";
            public string Value = "-";
            public string Hint = "";
            public Color Tint = Color.FromArgb(237, 242, 255);
            public Color Accent = Fusion.Pal.Primary;
            public int Icon = 0;   // 0 文件夹 1 用户 2 磁盘 3 打印机
        }

        public List<Item> Items = new List<Item>();

        /// <summary>卡片被点击时触发，参数是该卡片的序号（0 共享总数 / 1 正在使用 / 2 磁盘共享 / 3 打印机共享）</summary>
        public event Action<int> ItemClick;

        int hot = -1;   // 鼠标悬停的卡片序号，-1 表示没有

        public StatStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Height = 94;
        }

        // 卡片矩形与 OnPaint 里完全一致，鼠标判定和绘制共用，避免位置对不上
        public Rectangle ItemRect(int i)
        {
            const int padX = 18, gap = 14;
            int n = Items.Count;
            if (n <= 0 || i < 0 || i >= n || Width < 200) return Rectangle.Empty;
            int w = (Width - padX * 2 - gap * (n - 1)) / n;
            int h = Height - 22;
            if (w < 80) return Rectangle.Empty;
            return new Rectangle(padX + i * (w + gap), 8, w, h);
        }

        int ItemAt(Point p)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                Rectangle r = ItemRect(i);
                if (!r.IsEmpty && r.Contains(p)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = ItemAt(e.Location);
            if (i == hot) return;
            hot = i;
            Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hot < 0) return;
            hot = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            int i = ItemAt(e.Location);
            if (i < 0) return;
            Action<int> h = ItemClick;
            if (h != null) h(i);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, ClientRectangle);
            if (Items.Count == 0 || Width < 200) return;

            for (int i = 0; i < Items.Count; i++)
            {
                Item it = Items[i];
                Rectangle r = ItemRect(i);
                if (r.IsEmpty) return;
                bool on = i == hot;

                using (GraphicsPath p = Ui.Round(r, 12))
                {
                    using (SolidBrush b = new SolidBrush(on ? Fusion.Pal.Sel : Theme.Card)) g.FillPath(b, p);
                    using (Pen pen = new Pen(on ? Fusion.Pal.PrimaryLight : Theme.Line)) g.DrawPath(pen, p);
                }

                Rectangle ic = new Rectangle(r.X + 16, r.Y + 14, 36, 36);
                using (GraphicsPath p = Ui.Round(ic, 10))
                using (SolidBrush b = new SolidBrush(it.Tint)) g.FillPath(b, p);
                DrawIcon(g, ic, it.Icon, it.Accent);

                int tx = ic.Right + 18;
                using (Font f = new Font("Microsoft YaHei", 9F))
                using (SolidBrush b = new SolidBrush(Theme.TextSub))
                    g.DrawString(it.Label, f, b, tx, r.Y + 10);

                using (Font f = new Font("Microsoft YaHei", 18F, FontStyle.Regular))
                using (SolidBrush b = new SolidBrush(Theme.TextMain))
                    g.DrawString(it.Value, f, b, tx - 2, r.Y + 26);

                if (it.Hint.Length > 0)
                    using (Font f = new Font("Microsoft YaHei", 8.25F))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(140, 152, 174)))
                        g.DrawString(it.Hint, f, b, tx, r.Y + 52);
            }
        }

        static void DrawIcon(Graphics g, Rectangle box, int kind, Color c)
        {
            float x = box.X + 12, y = box.Y + 12, s = 18;
            using (Pen pen = new Pen(c, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                if (kind == 0)
                {
                    // 文件夹
                    using (GraphicsPath p = new GraphicsPath())
                    {
                        p.AddLines(new PointF[] {
                            new PointF(x, y + s - 2), new PointF(x, y + 3),
                            new PointF(x + 6, y + 3), new PointF(x + 8, y + 6),
                            new PointF(x + s, y + 6), new PointF(x + s, y + s - 2) });
                        p.CloseFigure();
                        g.DrawPath(pen, p);
                    }
                }
                else if (kind == 1)
                {
                    // 用户
                    g.DrawEllipse(pen, x + 5, y + 1, 8, 8);
                    g.DrawArc(pen, x + 1, y + 10, 16, 12, 180, 180);
                }
                else if (kind == 2)
                {
                    // 磁盘
                    using (GraphicsPath p = new GraphicsPath())
                    {
                        p.AddLines(new PointF[] {
                            new PointF(x, y + 2), new PointF(x + s, y + 2),
                            new PointF(x + s, y + s - 2), new PointF(x, y + s - 2) });
                        p.CloseFigure();
                        g.DrawPath(pen, p);
                    }
                    using (SolidBrush b = new SolidBrush(c))
                    {
                        g.FillEllipse(b, x + 11, y + 11, 2.6f, 2.6f);
                        g.FillEllipse(b, x + 6, y + 11, 2.6f, 2.6f);
                    }
                }
                else
                {
                    // 打印机
                    g.DrawRectangle(pen, x + 3, y + 1, 12, 5);
                    using (GraphicsPath p = new GraphicsPath())
                    {
                        p.AddLines(new PointF[] {
                            new PointF(x, y + 6), new PointF(x + s, y + 6),
                            new PointF(x + s, y + 13), new PointF(x, y + 13) });
                        p.CloseFigure();
                        g.DrawPath(pen, p);
                    }
                    g.DrawRectangle(pen, x + 4, y + 11, 10, 6);
                }
            }
        }
    }

    class MainForm : Form
    {
        ListView list;
        RichTextBox log;
        CheckBox chkSys;
        PillButton netPill;
        StatStrip stats;
        Panel sysBar;
        Label sysBarText;
        FlatButton btnCleanSys;
        List<ShareInfo> shares = new List<ShareInfo>();
        bool busy;
        DateTime lastAutoRefresh = DateTime.MinValue;
        int filterKind;          // 0=全部 1=正在使用 2=磁盘共享（统计卡点击切换）
        int sortCol = -1;        // 排序列号，-1 表示保持枚举顺序
        bool sortAsc = true;

        public MainForm()
        {
            Text = "共享管家";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(1020, 700);
            MinimumSize = new Size(1000, 620);
            BackColor = Theme.Bg;
            Font = new Font("Microsoft YaHei", 9F);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            BuildList();
            BuildLog();
            BuildToolbar();
            BuildStats();
            BuildHeader();
            Controls.Add(new Ui.GlassTitleBar(this, "共享管家"));
            Ui.RoundWindow(this);
            Ui.DarkTitleBar(this);
            ApplyCorner();
            Resize += delegate { ApplyCorner(); };

            Load += delegate { lastAutoRefresh = DateTime.Now; LoadAll(true); RefreshNetPill(); };
            Activated += delegate
            {
                if ((DateTime.Now - lastAutoRefresh).TotalSeconds < 1.5) return;
                lastAutoRefresh = DateTime.Now;
                RefreshNetPill();
                LoadAll(false);
            };
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F5) LoadAll(true);
                else if (e.KeyCode == Keys.Delete) DeleteSelected();
                else if (e.KeyCode == Keys.Enter) EditSelected();
            };
        }

        void ApplyCorner()
        {
            try
            {
                if (WindowState == FormWindowState.Maximized) { Region = null; return; }
                using (GraphicsPath p = Ui.Round(new Rectangle(0, 0, Width, Height), 12))
                    Region = new Region(p);
            }
            catch { }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;   // CS_DROPSHADOW 给无边框窗口一点投影
                return cp;
            }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct MMPOINT { public int x; public int y; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct MINMAXINFO
        {
            public MMPOINT ptReserved;
            public MMPOINT ptMaxSize;
            public MMPOINT ptMaxPosition;
            public MMPOINT ptMinTrackSize;
            public MMPOINT ptMaxTrackSize;
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            const int WM_GETMINMAXINFO = 0x24;

            if (m.Msg == WM_GETMINMAXINFO)
            {
                base.WndProc(ref m);
                MINMAXINFO mmi = (MINMAXINFO)System.Runtime.InteropServices.Marshal.PtrToStructure(
                    m.LParam, typeof(MINMAXINFO));
                Screen sc = Screen.FromHandle(Handle);
                mmi.ptMaxPosition.x = sc.WorkingArea.X;
                mmi.ptMaxPosition.y = sc.WorkingArea.Y;
                mmi.ptMaxSize.x = sc.WorkingArea.Width;
                mmi.ptMaxSize.y = sc.WorkingArea.Height;
                System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, m.LParam, true);
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if (WindowState == FormWindowState.Maximized) return;
                int lp = m.LParam.ToInt32();
                int sx = (short)(lp & 0xFFFF);
                int sy = (short)((lp >> 16) & 0xFFFF);
                Point p = PointToClient(new Point(sx, sy));
                const int edge = 6;
                bool l = p.X < edge, r = p.X >= ClientSize.Width - edge;
                bool t = p.Y < edge, b = p.Y >= ClientSize.Height - edge;
                if (t && l) { m.Result = (IntPtr)13; return; }
                if (t && r) { m.Result = (IntPtr)14; return; }
                if (b && l) { m.Result = (IntPtr)16; return; }
                if (b && r) { m.Result = (IntPtr)17; return; }
                if (l) { m.Result = (IntPtr)10; return; }
                if (r) { m.Result = (IntPtr)11; return; }
                if (t) { m.Result = (IntPtr)12; return; }
                if (b) { m.Result = (IntPtr)15; return; }
                return;
            }

            base.WndProc(ref m);
        }

        void BuildStats()
        {
            stats = new StatStrip();
            stats.Dock = DockStyle.Top;

            stats.Items.Add(new StatStrip.Item
            {
                Label = "共享总数",
                Value = "0",
                Hint = "正在读取…",
                Tint = Color.FromArgb(237, 242, 255),
                Accent = Fusion.Pal.Primary,
                Icon = 0
            });
            stats.Items.Add(new StatStrip.Item
            {
                Label = "正在使用",
                Value = "0",
                Hint = "无连接",
                Tint = Color.FromArgb(234, 248, 242),
                Accent = Fusion.Pal.Ok,
                Icon = 1
            });
            stats.Items.Add(new StatStrip.Item
            {
                Label = "磁盘共享",
                Value = "0",
                Hint = "文件夹共享",
                Tint = Color.FromArgb(243, 240, 255),
                Accent = Color.FromArgb(122, 90, 248),
                Icon = 2
            });
            stats.Items.Add(new StatStrip.Item
            {
                Label = "打印机共享",
                Value = "0",
                Hint = "共享出来的打印机",
                Tint = Color.FromArgb(255, 244, 232),
                Accent = Color.FromArgb(217, 123, 16),
                Icon = 3
            });

            Controls.Add(stats);
            stats.ItemClick += delegate(int idx) { OnStatClick(idx); };
        }

        /// <summary>四张统计卡分别可点：总数=清除筛选，正在使用=只看有连接，磁盘共享=只看文件夹，打印机共享=打开打印机窗口</summary>
        void OnStatClick(int idx)
        {
            if (idx == 3)
            {
                AddLog("统计卡「打印机共享」→ 打开共享打印机窗口");
                OpenPrinters();
                return;
            }
            if (idx == 0) filterKind = 0;
            else if (idx == 1) filterKind = 1;
            else filterKind = 2;
            Populate();
            if (idx == 0)
                AddLog("统计卡「共享总数」→ 已清除筛选，列表显示全部共享（共 " + list.Items.Count + " 个" +
                    (chkSys != null && !chkSys.Checked ? "，系统隐藏共享需勾选「系统共享」" : "") + "）");
            else if (idx == 1)
                AddLog("统计卡「正在使用」→ 只显示当前有连接的共享（" + list.Items.Count + " 个），点「共享总数」恢复全部");
            else
                AddLog("统计卡「磁盘共享」→ 只显示类型为文件夹的共享（" + list.Items.Count + " 个），点「共享总数」恢复全部");
        }

        bool MatchFilter(ShareInfo s)
        {
            if (filterKind == 1) return s.CurrentUses > 0;
            if (filterKind == 2) return s.IsDisk;
            return true;
        }

        void UpdateStats()
        {
            if (stats == null) return;
            int total = 0, hidden = 0, uses = 0, active = 0, disk = 0, printer = 0;
            foreach (ShareInfo s in shares)
            {
                if (s.Name.Length == 0) continue;
                total++;
                if (s.Name.EndsWith("$")) hidden++;
                if (s.CurrentUses > 0) active++;
                uses += (int)s.CurrentUses;
                if (s.IsDisk) disk++;
                else if ((s.Type & 0x0000FFFF) == 1) printer++;
            }
            stats.Items[0].Value = total.ToString();
            stats.Items[0].Hint = hidden > 0 ? "含系统隐藏 " + hidden + " 个" : "全部可见";
            stats.Items[1].Value = uses.ToString();
            stats.Items[1].Hint = active > 0 ? active + " 个共享被占用" : "当前无连接";
            stats.Items[2].Value = disk.ToString();
            stats.Items[2].Hint = "文件夹共享";
            stats.Items[3].Value = printer.ToString();
            stats.Items[3].Hint = "共享出来的打印机";
            stats.Invalidate();
        }

        void BuildHeader()
        {
            // 统一页头（八模块同一规格）：高 74、砂米底、标题 15F 粗体、副标题 9F，右上角放状态胶囊
            Panel head = new Panel();
            head.Dock = DockStyle.Top;
            head.Height = 74;
            head.BackColor = Theme.Bg;

            Label t = new Label();
            t.Text = "共享管家";
            t.ForeColor = Theme.TextMain;
            t.Font = new Font("Microsoft YaHei", 15F, FontStyle.Bold);
            t.AutoSize = true;
            t.BackColor = Color.Transparent;
            t.Location = new Point(22, 12);

            Label st = new Label();
            st.ForeColor = Theme.TextSub;
            st.Font = new Font("Microsoft YaHei", 9F);
            st.AutoSize = true;
            st.BackColor = Color.Transparent;
            st.Location = new Point(24, 44);
            st.Text = "ShareKeeper    ·    \\\\" + Environment.MachineName + "    ·    " + Environment.UserName + "    ·    " +
                (ShareService.IsAdmin ? "管理员权限" : "普通权限，部分操作将失败");

            head.Controls.Add(t);
            head.Controls.Add(st);

            netPill = new PillButton();
            netPill.Text = "网络类型：检测中…";
            netPill.Size = new Size(150, 30);
            netPill.Location = new Point(1020 - 150 - 24, 22);
            netPill.Click += delegate { OpenNetwork(); };
            netPill.Cursor = Cursors.Hand;
            head.Resize += delegate { netPill.Left = head.Width - netPill.Width - 24; };
            head.Controls.Add(netPill);

            Controls.Add(head);
        }

        void OpenNetwork()
        {
            using (NetworkForm f = new NetworkForm())
            {
                f.ShowDialog(this);
            }
            RefreshNetPill();
            AddLog("已刷新网络类型信息");
        }

        void RefreshNetPill()
        {
            Task<List<NetProfile>> t = Task.Factory.StartNew(delegate { return NetworkService.GetProfiles(); });
            t.ContinueWith(delegate(Task<List<NetProfile>> task)
            {
                if (task.IsFaulted || IsDisposed) return;
                List<NetProfile> ps = task.Result;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        if (netPill.IsDisposed) return;
                        if (ps.Count == 0) netPill.Text = "网络类型：未连接";
                        else if (ps.Count == 1) netPill.Text = "网络类型：" + ps[0].CategoryText;
                        else netPill.Text = "网络类型：" + ps.Count + " 个连接";
                    });
                }
                catch { }
            });
        }

        FlatButton MakeBtn(string text, int w, bool primary)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.Width = w;
            b.Height = 34;
            if (primary)
            {
                b.Fill = Theme.Primary;
                b.Border = Theme.Primary;
                b.TextColor = Color.White;
            }
            return b;
        }

        void BuildToolbar()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Top;
            p.Height = 50;
            p.BackColor = Theme.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line))
                    e.Graphics.DrawLine(pen, 0, p.Height - 1, p.Width, p.Height - 1);
            };

            FlatButton bNew = MakeBtn("新建共享", 92, true);
            bNew.Location = new Point(18, 12);
            bNew.Click += delegate { NewShare(); };

            FlatButton bEdit = MakeBtn("编辑", 52, false);
            bEdit.Location = new Point(116, 12);
            bEdit.Click += delegate { EditSelected(); };

            FlatButton bDel = MakeBtn("删除", 52, false);
            bDel.Location = new Point(174, 12);
            bDel.Fill = Theme.DangerFill;
            bDel.Border = Theme.DangerLine;
            bDel.TextColor = Color.FromArgb(200, 42, 36);
            bDel.Click += delegate { DeleteSelected(); };

            // 批量删除：勾选多条共享一次删除（删除前统一列出影响）
            FlatButton bBatch = MakeBtn("批量删除", 84, false);
            bBatch.Location = new Point(872, 12);
            bBatch.Fill = Theme.DangerFill;
            bBatch.Border = Theme.DangerLine;
            bBatch.TextColor = Color.FromArgb(200, 42, 36);
            bBatch.Click += delegate { DeleteBatch(); };

            FlatButton bOpen = MakeBtn("打开", 52, false);
            bOpen.Location = new Point(232, 12);
            bOpen.Click += delegate { OpenSelected(); };

            FlatButton bRef = MakeBtn("刷新", 52, false);
            bRef.Location = new Point(290, 12);
            bRef.Click += delegate { LoadAll(true); };

            FlatButton bUsers = MakeBtn("用户管理", 80, false);
            bUsers.Location = new Point(348, 12);
            bUsers.Click += delegate { OpenUserManager(); };

            FlatButton bMap = MakeBtn("管理驱动器", 92, false);
            bMap.Location = new Point(434, 12);
            bMap.Click += delegate { OpenDriveManager(); };

            FlatButton bLan = MakeBtn("局域网共享", 84, false);
            bLan.Location = new Point(528, 12);
            bLan.Click += delegate { OpenLanBrowser(); };

            FlatButton bPri = MakeBtn("共享打印机", 84, false);
            bPri.Location = new Point(618, 12);
            bPri.Click += delegate { OpenPrinters(); };

            FlatButton bSess = MakeBtn("在线会话", 80, false);
            bSess.Location = new Point(708, 12);
            bSess.Click += delegate { OpenSessions(); };

            chkSys = new Ui.DarkCheck();
            chkSys.Text = "系统共享";
            chkSys.AutoSize = true;
            chkSys.ForeColor = Theme.TextSub;
            chkSys.Location = new Point(796, 20);
            chkSys.CheckedChanged += delegate { Populate(); };

            FlatButton bFix = MakeBtn("系统体检", 76, false);
            bFix.Location = new Point(920, 12);
            bFix.Click += delegate { OpenHealth(); };
            p.Resize += delegate
            {
                bFix.Left = p.Width - bFix.Width - 18;
                // 窄窗口下把批量删除收到「系统体检」左侧，避免与统计胶囊重叠
                int room = bFix.Left - 8 - bBatch.Width;
                bBatch.Left = Math.Max(872, Math.Min(bBatch.Left, room));
            };

            p.Controls.Add(bNew);
            p.Controls.Add(bEdit);
            p.Controls.Add(bDel);
            p.Controls.Add(bBatch);
            p.Controls.Add(bOpen);
            p.Controls.Add(bRef);
            p.Controls.Add(bUsers);
            p.Controls.Add(bMap);
            p.Controls.Add(bLan);
            p.Controls.Add(bPri);
            p.Controls.Add(bSess);
            p.Controls.Add(chkSys);
            p.Controls.Add(bFix);
            Controls.Add(p);
        }

        ImageList rowHeight;
        Label emptyTip;

        void BuildList()
        {
            ShadowHost outer = new ShadowHost();
            outer.Dock = DockStyle.Fill;
            outer.Padding = new Padding(18, 14, 18, 18);

            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            card.Padding = new Padding(1, 1, 1, 1);
            Ui.Card(card, 12);

            list = new ListView();
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = true;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Theme.Card;
            list.ForeColor = Theme.TextMain;
            list.Font = new Font("Microsoft YaHei", 9F);
            list.HeaderStyle = ColumnHeaderStyle.Clickable;
            list.OwnerDraw = true;
            list.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                Rectangle fill = new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width + 24, e.Bounds.Height);
                using (SolidBrush b = new SolidBrush(Theme.CardAlt))
                    e.Graphics.FillRectangle(b, fill);
                using (Pen pen = new Pen(Theme.LineSoft))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                // 当前排序列在表头后面补 ▲ / ▼
                string title = e.Header.Text;
                if (sortCol == e.ColumnIndex) title = title + (sortAsc ? " ▲" : " ▼");
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, title, new Font("Microsoft YaHei", 9F, FontStyle.Bold), tr,
                    sortCol == e.ColumnIndex ? Theme.Primary : Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            list.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { };
            list.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                bool sel = e.Item.Selected;
                Color bg = sel ? Theme.Primary : Theme.Card;
                if (!sel && e.ItemIndex % 2 == 1) bg = Theme.CardAlt;
                using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
                Color fg = sel ? Color.White : Theme.TextMain;
                if (!sel && e.SubItem.ForeColor.ToArgb() != SystemColors.WindowText.ToArgb() &&
                    e.SubItem.ForeColor.ToArgb() != Theme.TextMain.ToArgb())
                    fg = e.SubItem.ForeColor;
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 14), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, list.Font, tr, fg,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };

            rowHeight = new ImageList();
            rowHeight.ImageSize = new Size(1, 34);
            list.SmallImageList = rowHeight;

            list.Columns.Add("共享名", 160);
            list.Columns.Add("本地路径", 300);
            list.Columns.Add("共享权限", 210);
            list.Columns.Add("类型", 80);
            list.Columns.Add("连接", 70);
            list.Columns.Add("说明", 150);

            list.DoubleClick += delegate { EditSelected(); };
            // 点击列头排序：同一列再点一次切换升/降序，排序不影响筛选
            list.ColumnClick += delegate(object s, ColumnClickEventArgs e)
            {
                if (e.Column < 0 || e.Column >= list.Columns.Count) return;
                if (sortCol == e.Column) sortAsc = !sortAsc;
                else { sortCol = e.Column; sortAsc = true; }
                ApplySort();
                RedrawHeader();
                AddLog("列表已按「" + list.Columns[e.Column].Text + "」" + (sortAsc ? "升序 ▲" : "降序 ▼") +
                    "排列（共 " + list.Items.Count + " 行）");
            };
            Ui.FitLast(list);
            Ui.RoundControl(list, 11);
            Ui.DarkScroll(list);

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Font = new Font("Microsoft YaHei", 9F);
            menu.Items.Add("打开文件夹", null, delegate { OpenSelected(); });
            menu.Items.Add("编辑 / 权限", null, delegate { EditSelected(); });
            menu.Items.Add("复制网络路径", null, delegate { CopySelected(); });
            menu.Items.Add("复制本地路径", null, delegate { CopyLocalPath(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("删除共享", null, delegate { DeleteSelected(); });
            menu.Items.Add("一键清理系统默认共享…", null, delegate { CleanSystemShares(); });
            list.ContextMenuStrip = menu;

            // 系统默认共享提示条（勾选「系统共享」且存在 ADMIN$/C$/D$/IPC$/print$ 时显示）
            sysBar = new Panel();
            sysBar.Dock = DockStyle.Top;
            sysBar.Height = 48;
            sysBar.BackColor = Theme.SoftFill;
            sysBar.Visible = false;
            sysBar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line)) e.Graphics.DrawLine(pen, 0, sysBar.Height - 1, sysBar.Width, sysBar.Height - 1);
            };

            sysBarText = new Label();
            sysBarText.AutoSize = false;
            sysBarText.BackColor = Theme.SoftFill;
            sysBarText.ForeColor = Theme.TextMain;
            sysBarText.Font = new Font("Microsoft YaHei", 9F);
            sysBarText.TextAlign = ContentAlignment.MiddleLeft;
            sysBarText.Text = "检测到 Windows 系统默认共享";
            sysBarText.SetBounds(16, 0, sysBar.Width - 16 - 140 - 16, 48);

            btnCleanSys = MakeBtn("一键清理系统共享", 124, false);
            btnCleanSys.Fill = Theme.Card;
            btnCleanSys.Border = Theme.DangerLine;
            btnCleanSys.TextColor = Color.FromArgb(200, 42, 36);
            btnCleanSys.Location = new Point(sysBar.Width - btnCleanSys.Width - 14, 7);
            btnCleanSys.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnCleanSys.Click += delegate { CleanSystemShares(); };

            sysBar.Resize += delegate
            {
                sysBarText.Width = Math.Max(100, sysBar.Width - 16 - btnCleanSys.Width - 28);
                btnCleanSys.Left = sysBar.Width - btnCleanSys.Width - 14;
            };

            sysBar.Controls.Add(sysBarText);
            sysBar.Controls.Add(btnCleanSys);

            card.Controls.Add(list);
            card.Controls.Add(sysBar);

            emptyTip = new Label();
            emptyTip.Text = "暂无共享文件夹\r\n点击左上角「新建共享」开始";
            emptyTip.TextAlign = ContentAlignment.MiddleCenter;
            emptyTip.ForeColor = Theme.TextSub;
            emptyTip.Font = new Font("Microsoft YaHei", 10F);
            emptyTip.Size = new Size(420, 64);
            emptyTip.BackColor = Theme.Card;
            emptyTip.Visible = false;
            card.Controls.Add(emptyTip);
            emptyTip.BringToFront();   // 列表是 Dock.Fill，不置顶会被它挡住

            outer.Controls.Add(card);
            Controls.Add(outer);

            card.Resize += delegate
            {
                AdjustColumns(card);
                if (emptyTip != null)
                    emptyTip.Location = new Point(
                        Math.Max(0, (card.ClientSize.Width - emptyTip.Width) / 2),
                        Math.Max(0, (card.ClientSize.Height - emptyTip.Height) / 2 - 20));
            };
        }

        void AdjustColumns(Panel card)
        {
            if (list == null || list.Columns.Count < 6) return;
            int used = 160 + 300 + 210 + 80 + 70;
            int rest = card.ClientSize.Width - 20 - used;
            if (rest < 100) rest = 100;
            list.Columns[5].Width = rest;
        }

        void ApplySort()
        {
            if (list == null) return;
            if (sortCol < 0) { list.ListViewItemSorter = null; return; }
            list.ListViewItemSorter = new ShareRowComparer(sortCol, sortAsc);
            list.Sort();
        }

        // 表头是系统子窗口，只 Invalidate 不一定重绘，轻推一下列宽强制它重画（含 ▲/▼）
        void RedrawHeader()
        {
            try
            {
                if (list.Columns.Count > 0)
                {
                    int w = list.Columns[0].Width;
                    list.Columns[0].Width = w + 1;
                    list.Columns[0].Width = w;
                }
            }
            catch { }
            list.Refresh();
        }

        // 共享列表排序：连接列按数字，其余按文本（忽略大小写）
        class ShareRowComparer : System.Collections.IComparer
        {
            readonly int col;
            readonly bool asc;

            public ShareRowComparer(int column, bool ascending)
            {
                col = column;
                asc = ascending;
            }

            public int Compare(object x, object y)
            {
                ListViewItem a = x as ListViewItem;
                ListViewItem b = y as ListViewItem;
                if (a == null || b == null) return 0;
                int r;
                ShareInfo sa = a.Tag as ShareInfo;
                ShareInfo sb = b.Tag as ShareInfo;
                if (col == 4 && sa != null && sb != null)
                {
                    r = sa.CurrentUses.CompareTo(sb.CurrentUses);
                }
                else
                {
                    string ta = col < a.SubItems.Count ? a.SubItems[col].Text : "";
                    string tb = col < b.SubItems.Count ? b.SubItems[col].Text : "";
                    r = string.Compare(ta, tb, StringComparison.CurrentCultureIgnoreCase);
                }
                return asc ? r : -r;
            }
        }

        void BuildLog()
        {
            ShadowHost outer = new ShadowHost();
            outer.Dock = DockStyle.Bottom;
            outer.Height = 112;
            outer.Padding = new Padding(18, 6, 18, 18);

           Panel inner = new Panel();
            inner.Dock = DockStyle.Fill;
            inner.BackColor = Theme.BgDeep;
            inner.Padding = new Padding(14, 8, 10, 10);
            Ui.RoundControl(inner, 12);

            Label cap = new Label();
            cap.Text = "操作日志";
            cap.ForeColor = Theme.TextSub;
            cap.Font = new Font("Microsoft YaHei", 8.5F, FontStyle.Bold);
            cap.Dock = DockStyle.Top;
            cap.Height = 20;

            log = new RichTextBox();
            log.Dock = DockStyle.Fill;
            log.BorderStyle = BorderStyle.None;
            log.BackColor = Theme.BgDeep;
            log.ForeColor = Color.FromArgb(51, 58, 66);
            log.Font = new Font("Consolas", 9F);
            log.ReadOnly = true;
            log.ScrollBars = RichTextBoxScrollBars.Vertical;

            inner.Controls.Add(log);
            inner.Controls.Add(cap);
            outer.Controls.Add(inner);
            Controls.Add(outer);
        }

        void AddLog(string msg)
        {
            AddLog(msg, false);
        }

        void AddLog(string msg, bool err)
        {
            log.SelectionStart = log.TextLength;
            log.SelectionLength = 0;
            log.SelectionColor = Color.FromArgb(150, 158, 170);
            log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "   ");
            log.SelectionColor = err ? Color.FromArgb(200, 42, 36) : Color.FromArgb(51, 58, 66);
            log.AppendText(msg + "\n");
            log.ScrollToCaret();
        }

        ShareInfo SelectedShare()
        {
            if (list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as ShareInfo;
        }

        void RunBusy(Action a)
        {
            if (busy) return;
            busy = true;
            Cursor = Cursors.WaitCursor;
            try { a(); }
            catch (Exception ex)
            {
                AddLog(ex.Message, true);
                if (ex.Message.IndexOf("LanmanServer", StringComparison.Ordinal) < 0)
                    UiMsg.Show(ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                busy = false;
                Cursor = Cursors.Default;
            }
        }

        void LoadAll(bool notify)
        {
            RunBusy(delegate
            {
                shares = ShareService.EnumShares();
                Populate();
                if (notify)
                {
                    int shown = list.Items.Count;
                    string extra = shown < shares.Count ? "（另有 " + (shares.Count - shown) + " 个系统隐藏共享，勾选「系统共享」可查看）" : "";
                    AddLog("已加载 " + shown + " 个共享" + extra);
                }
                LoadAclAsync();
            });
        }

        void LoadAclAsync()
        {
            Task<Dictionary<string, string>> t = Task.Factory.StartNew(delegate { return ShareService.GetShareAclMap(); });
            t.ContinueWith(delegate(Task<Dictionary<string, string>> task)
            {
                if (task.IsFaulted || IsDisposed) return;
                Dictionary<string, string> map = task.Result;
                try
                {
                    BeginInvoke((Action)delegate { ApplyAcl(map); });
                }
                catch { }
            });
        }

        void ApplyAcl(Dictionary<string, string> map)
        {
            foreach (ListViewItem it in list.Items)
            {
                ShareInfo s = it.Tag as ShareInfo;
                if (s == null) continue;
                string v;
                if (map.TryGetValue(s.Name, out v)) it.SubItems[2].Text = v;
            }
        }

        void Populate()
        {
            string keep = null;
            ShareInfo cur = SelectedShare();
            if (cur != null) keep = cur.Name;

            list.BeginUpdate();
            list.Items.Clear();
            foreach (ShareInfo s in shares)
            {
                if (s.Name.Length == 0) continue;
                if (!chkSys.Checked && (s.Name.EndsWith("$"))) continue;
                if (!MatchFilter(s)) continue;
                ListViewItem it = new ListViewItem(s.Name);
                it.SubItems.Add(s.Path);
                it.SubItems.Add(s.PermText);
                it.SubItems.Add(s.TypeText);
                it.SubItems.Add(s.CurrentUses + " / " + (s.MaxUses == 0 || s.MaxUses == 4294967295u ? "∞" : s.MaxUses.ToString()));
                it.SubItems.Add(s.Remark);
                it.Tag = s;
                list.Items.Add(it);
                if (keep != null && s.Name == keep) it.Selected = true;
            }
            list.EndUpdate();
            ApplySort();
            if (emptyTip != null)
            {
                emptyTip.Text = filterKind == 1 ? "当前没有正在使用的共享\r\n点上方「共享总数」恢复全部"
                    : (filterKind == 2 ? "没有文件夹类型的共享\r\n点上方「共享总数」恢复全部"
                        : "暂无共享文件夹\r\n点击左上角「新建共享」开始");
                emptyTip.Visible = list.Items.Count == 0;
            }
            UpdateStats();

            if (sysBar != null)
            {
                int sysCount = 0;
                foreach (ShareInfo s in shares)
                    if (SysShare.IsDefaultSystemShare(s.Name)) sysCount++;
                bool showBar = chkSys.Checked && sysCount > 0;
                sysBar.Visible = showBar;
                if (showBar)
                    sysBarText.Text = "检测到 " + sysCount + " 个 Windows 系统默认共享（ADMIN$、C$、D$、IPC$、print$ 等），它们用于远程管理和打印机驱动分发";
            }
        }

        void CleanSystemShares()
        {
            List<ShareInfo> sys = new List<ShareInfo>();
            try { sys = SysShare.GetDefaultSystemShares(); }
            catch (Exception ex) { AddLog(ex.Message, true); return; }
            if (sys.Count == 0)
            {
                if (SysShare.IsAutoShareDisabled())
                {
                    DialogResult rr = UiMsg.Show("当前没有系统默认共享。\r\n\r\n之前已设置「重启后不自动重建系统共享」。是否恢复 Windows 默认行为（重启后自动重建 C$、D$、ADMIN$、IPC$、print$）？",
                        "恢复系统默认共享", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (rr == DialogResult.Yes)
                    {
                        try
                        {
                            SysShare.SetAutoShareDisabled(false);
                            AddLog("已恢复 Windows 默认行为：重启后自动重建系统共享");
                            UiMsg.Show("已恢复。重启电脑后 C$、D$、ADMIN$、IPC$、print$ 会重新出现。", "恢复成功",
                                MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        catch (Exception ex)
                        {
                            AddLog(ex.Message, true);
                            UiMsg.Show(ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                }
                else
                {
                    UiMsg.Show("当前没有系统默认共享（ADMIN$、C$、D$、IPC$、print$ 等），无需清理。", "提示",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                LoadAll(false);
                return;
            }
            bool noAuto;
            List<string> targets;
            using (SysShareCleanForm f = new SysShareCleanForm(sys))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                noAuto = f.DisableAutoShare;
                targets = f.SelectedNames;
            }
            if (targets == null || targets.Count == 0) return;
            RunBusy(delegate
            {
                List<string> removed = new List<string>();
                List<string> fails = new List<string>();
                foreach (string nm in targets)
                {
                    try
                    {
                        ShareService.DeleteShare(nm);
                        removed.Add(nm);
                        AddLog("已删除系统默认共享：" + nm);
                    }
                    catch (Exception ex)
                    {
                        fails.Add(nm + "（" + ex.Message + "）");
                        AddLog("删除 " + nm + " 失败：" + ex.Message, true);
                    }
                }
                bool regOk = false;
                if (noAuto)
                {
                    try
                    {
                        SysShare.SetAutoShareDisabled(true);
                        regOk = true;
                        AddLog("已禁止重启后自动重建系统共享（AutoShareWks / AutoShareServer = 0）");
                    }
                    catch (Exception ex)
                    {
                        fails.Add("写入注册表失败：" + ex.Message);
                        AddLog("写入注册表失败：" + ex.Message, true);
                    }
                }
                shares = ShareService.EnumShares();
                Populate();

                string msg = removed.Count > 0
                    ? "已删除 " + removed.Count + " 个系统默认共享：" + string.Join("、", removed.ToArray())
                    : "没有删除任何共享";
                if (fails.Count > 0) msg += "\r\n\r\n以下操作未成功：\r\n· " + string.Join("\r\n· ", fails.ToArray());
                if (regOk) msg += "\r\n\r\n已禁止重启后自动重建：C$、D$、ADMIN$ 重启后不会再出现。\r\nIPC$ 与 print$ 由系统服务维护，重启后可能会恢复。";
                else if (!noAuto) msg += "\r\n\r\n提示：未勾选“禁止自动重建”，重启电脑后 Windows 会自动重建这些共享。";
                if (noAuto && removed.Count < sys.Count)
                    msg += "\r\n\r\n注意：未勾选保留的共享没有删除；由于勾选了禁止自动重建，未删除的 C$、D$、ADMIN$ 在重启后也不会再自动出现。";
                UiMsg.Show(msg, "清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        void NewShare()
        {
            using (ShareDialog d = new ShareDialog(null))
            {
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    LoadAll(false);
                    AddLog("已创建共享：\\\\" + Environment.MachineName + "\\" + d.CreatedName);
                }
            }
        }

        void OpenUserManager()
        {
            using (UserManagerForm f = new UserManagerForm())
            {
                f.ShowDialog(this);
            }
            LoadAll(false);
        }

        void OpenDriveManager()
        {
            using (DriveManagerForm f = new DriveManagerForm())
            {
                f.ShowDialog(this);
            }
        }

        void OpenMapDrive()
        {
            using (MapDriveForm f = new MapDriveForm())
            {
                f.ShowDialog(this);
            }
        }

        void OpenLanBrowser()
        {
            using (LanBrowserForm f = new LanBrowserForm())
            {
                f.ShowDialog(this);
            }
        }

        void OpenSessions()
        {
            using (SessionForm f = new SessionForm())
            {
                f.ShowDialog(this);
            }
        }

        void OpenPrinters()
        {
            using (PrinterForm f = new PrinterForm())
            {
                f.ShowDialog(this);
            }
        }

        void OpenHealth()
        {
            using (HealthForm f = new HealthForm())
            {
                f.ShowDialog(this);
            }
        }

        // 未选中时给出明确提示，避免按钮点了像没反应
        ShareInfo RequireSelected(string action)
        {
            ShareInfo s = SelectedShare();
            if (s != null) return s;
            string extra = list.Items.Count == 0
                ? "\r\n\r\n当前列表是空的：本机还没有普通共享（C$、ADMIN$ 这类系统隐藏共享需要勾选「系统共享」才会显示）。"
                : "";
            Fusion.Dlg.Show("要" + action + "，请先在列表里选中一个共享。" + extra,
                "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        void EditSelected()
        {
            ShareInfo s = RequireSelected("编辑");
            if (s == null) return;
            using (ShareDialog d = new ShareDialog(s))
            {
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    LoadAll(false);
                    AddLog("已更新共享：" + s.Name);
                }
            }
        }

        void DeleteSelected()
        {
            ShareInfo s = RequireSelected("删除");
            if (s == null) return;
            DialogResult r = UiMsg.Show("确定要停止共享“" + s.Name + "”吗？\r\n\r\n只删除共享，不会删除本地文件和文件夹。",
                "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
            RunBusy(delegate
            {
                ShareService.DeleteShare(s.Name);
                AddLog("已删除共享：" + s.Name);
                Fusion.OpsAudit.Write("共享", "删除共享", s.Name, true, s.Path);
                shares = ShareService.EnumShares();
                Populate();
            });
        }

        // 批量删除：多选共享后一次停止，删除前列出影响（正在被访问 / 系统默认共享）
        void DeleteBatch()
        {
            List<ShareInfo> sel = new List<ShareInfo>();
            foreach (ListViewItem it in list.SelectedItems)
            {
                ShareInfo s = it.Tag as ShareInfo;
                if (s != null && s.Name.Length > 0) sel.Add(s);
            }
            if (sel.Count == 0)
            {
                Fusion.Dlg.Show("要批量删除，请先在列表里按住 Ctrl 或 Shift 多选几条共享，再点「批量删除」。",
                    "批量删除", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("即将停止以下 " + sel.Count + " 个共享：");
            sb.AppendLine();
            int inUse = 0, sys = 0;
            foreach (ShareInfo s in sel)
            {
                sb.Append("· ").Append(s.Name);
                if (s.Path.Length > 0) sb.Append("  →  ").Append(s.Path);
                if (s.CurrentUses > 0) { sb.Append("（正在被 ").Append(s.CurrentUses).Append(" 个会话访问）"); inUse++; }
                else if (s.IsSpecial || s.Name.EndsWith("$")) { sb.Append("（系统默认共享）"); sys++; }
                sb.AppendLine();
            }
            sb.AppendLine();
            sb.AppendLine("只删除共享，不会删除本地文件和文件夹。");
            if (inUse > 0) sb.AppendLine("\r\n注意：" + inUse + " 个共享正在被访问，删除后对方会立即断开。");
            if (sys > 0) sb.AppendLine("\r\n注意：" + sys + " 个是系统默认共享，删除可能影响远程管理与打印驱动分发，重启后通常会自动恢复。");

            if (UiMsg.Show(sb.ToString(), "批量删除共享", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            RunBusy(delegate
            {
                List<string> okNames = new List<string>();
                List<string> fails = new List<string>();
                foreach (ShareInfo s in sel)
                {
                    try
                    {
                        ShareService.DeleteShare(s.Name);
                        okNames.Add(s.Name);
                        AddLog("已删除共享：" + s.Name);
                        Fusion.OpsAudit.Write("共享", "批量删除共享", s.Name, true, s.Path);
                    }
                    catch (Exception ex)
                    {
                        fails.Add(s.Name + "（" + ex.Message + "）");
                        AddLog("删除 " + s.Name + " 失败：" + ex.Message, true);
                        Fusion.OpsAudit.Write("共享", "批量删除共享", s.Name, false, ex.Message);
                    }
                }
                shares = ShareService.EnumShares();
                Populate();

                string msg = "已停止 " + okNames.Count + " 个共享";
                if (okNames.Count > 0) msg += "：" + string.Join("、", okNames.ToArray());
                if (fails.Count > 0) msg += "\r\n\r\n以下未能删除：\r\n· " + string.Join("\r\n· ", fails.ToArray());
                UiMsg.Show(msg, "批量删除完成", MessageBoxButtons.OK,
                    fails.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            });
        }

        void OpenSelected()
        {
            ShareInfo s = RequireSelected("打开");
            if (s == null) return;
            try
            {
                if (s.IsDisk && s.Path.Length > 0)
                {
                    if (Directory.Exists(s.Path)) Process.Start("explorer.exe", "\"" + s.Path + "\"");
                    else UiMsg.Show("本地路径不存在：\r\n" + s.Path, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    Process.Start("explorer.exe", "\"\\\\" + Environment.MachineName + "\\" + s.Name + "\"");
                }
            }
            catch (Exception ex) { AddLog(ex.Message, true); }
        }

        void CopySelected()
        {
            ShareInfo s = RequireSelected("复制网络路径");
            if (s == null) return;
            string p = "\\\\" + Environment.MachineName + "\\" + s.Name;
            try
            {
                Clipboard.SetText(p);
                AddLog("已复制网络路径：" + p);
            }
            catch (Exception ex) { AddLog(ex.Message, true); }
        }

        void CopyLocalPath()
        {
            ShareInfo s = RequireSelected("复制本地路径");
            if (s == null) return;
            try
            {
                Clipboard.SetText(s.Path);
                AddLog("已复制本地路径：" + s.Path);
            }
            catch (Exception ex) { AddLog(ex.Message, true); }
        }

        void FixEnvOld()
        {
            RunBusy(delegate
            {
                AddLog("正在检查共享服务与防火墙…");
                string st = ShareService.FixEnvironment();
                string[] parts = st.Split('|');
                string svc = parts.Length > 0 ? parts[0].Trim() : "未知";
                string a = parts.Length > 1 ? parts[1].Trim() : "?";
                string b = parts.Length > 2 ? parts[2].Trim() : "?";
                bool rulesOk = a == "0" && b == "0";
                AddLog("Server 服务状态：" + svc, svc.IndexOf("Running", StringComparison.OrdinalIgnoreCase) < 0);
                AddLog("防火墙·文件和打印机共享：未启用规则 " + a + " 条；网络发现：未启用规则 " + b + " 条", !rulesOk);

                string ruleLine = rulesOk
                    ? "· 文件和打印机共享、网络发现规则已全部开启"
                    : "· 仍有规则未能开启（可能被组策略或安全软件限制）";
                UiMsg.Show("共享环境检查完成：\r\n\r\n· Server 服务状态：" + svc + "（已设为自动启动）\r\n" + ruleLine +
                    "\r\n\r\n若对方仍无法访问，请确认两台电脑在同一网络，并且当前网络类型为“专用网络”。",
                    "修复完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }
    }

    class ShareDialog : Form
    {
        public ShareInfo Editing;
        public string CreatedName;

        TextBox txtPath, txtName, txtDesc, txtAccounts;
        ComboBox cboRight;
        List<string> selectedAccounts = new List<string>();
        NumericUpDown numMax;
        CheckBox chkNTFS, chkAnon, chkEnable, chkApplyPerm;
        FlatButton btnOk;

        bool IsCreate { get { return Editing == null; } }

        public ShareDialog(ShareInfo editing)
        {
            Editing = editing;
            bool create = IsCreate;

            Text = create ? "新建共享文件夹" : "管理共享 · " + editing.Name;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(584, 516);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);

            int lx = 22, lw = 540;

            Label l1 = MakeLabel("要共享的文件夹");
            l1.Location = new Point(lx, 18);

            txtPath = MakeText();
            txtPath.SetBounds(lx, 40, create ? 424 : lw, 28);

            FlatButton browse = new FlatButton();
            browse.Text = "浏览…";
            browse.SetBounds(456, 39, 106, 30);
            browse.Click += delegate
            {
                using (FolderPickForm fp = new FolderPickForm(txtPath.Text))
                {
                    if (fp.ShowDialog(this) == DialogResult.OK)
                    {
                        txtPath.Text = fp.SelectedPath;
                        if (txtName.Text.Trim().Length == 0)
                        {
                            string nm = Path.GetFileName(fp.SelectedPath.TrimEnd('\\'));
                            txtName.Text = nm;
                        }
                    }
                }
            };
            if (!create) browse.Visible = false;

            Label l2 = MakeLabel("共享名称（网络访问时使用）");
            l2.Location = new Point(lx, 78);

            txtName = MakeText();
            txtName.SetBounds(lx, 100, lw, 28);
            if (!create) { txtName.ReadOnly = true; txtName.BackColor = Theme.CardAlt; }

            Label l3 = MakeLabel("说明（可选）");
            l3.Location = new Point(lx, 138);

            txtDesc = MakeText();
            txtDesc.SetBounds(lx, 160, lw, 28);

            Label l4 = MakeLabel("共享权限");
            l4.Location = new Point(lx, 198);

            txtAccounts = MakeText();
            txtAccounts.ReadOnly = true;
            txtAccounts.BackColor = Theme.CardAlt;
            txtAccounts.SetBounds(lx, 220, 282, 28);

            FlatButton btnPick = new FlatButton();
            btnPick.Text = "选择用户…";
            btnPick.SetBounds(310, 219, 104, 30);
            btnPick.Click += delegate { PickAccounts(); };

            cboRight = new ComboBox();
            cboRight.DropDownStyle = ComboBoxStyle.DropDownList;
            cboRight.SetBounds(422, 220, 118, 28);
            cboRight.Items.Add("读取");
            cboRight.Items.Add("更改");
            cboRight.Items.Add("完全控制");
            cboRight.SelectedIndex = 1;

            Label hint1 = new Label();
            hint1.Text = "可多选账户；所有人（Everyone）表示任何网络用户都能访问";
            hint1.AutoSize = true;
            hint1.ForeColor = Theme.TextSub;
            hint1.Font = new Font("Microsoft YaHei", 8F);
            hint1.Location = new Point(lx, 253);

            Label l5 = MakeLabel("最大同时连接数（0 = 不限制）");
            l5.Location = new Point(lx, 284);

            numMax = new NumericUpDown();
            numMax.SetBounds(lx, 306, 120, 28);
            numMax.Maximum = 100000;
            numMax.Value = 0;

            chkNTFS = new Ui.DarkCheck();
            chkNTFS.Text = "同时添加 NTFS 权限（推荐，否则远程可能提示无权限）";
            chkNTFS.AutoSize = true;
            chkNTFS.ForeColor = Theme.TextMain;
            chkNTFS.Location = new Point(lx, 348);
            chkNTFS.Checked = true;
            chkNTFS.Visible = create;

            chkAnon = new Ui.DarkCheck();
            chkAnon.Text = "允许匿名访问（无需账号密码，重启后生效）";
            chkAnon.AutoSize = true;
            chkAnon.ForeColor = Theme.TextMain;
            chkAnon.Location = new Point(lx, 376);
            chkAnon.Visible = create;

            chkApplyPerm = new Ui.DarkCheck();
            chkApplyPerm.Text = "重新应用共享权限（会覆盖该共享现有的权限设置）";
            chkApplyPerm.AutoSize = true;
            chkApplyPerm.ForeColor = Theme.TextMain;
            chkApplyPerm.Location = new Point(lx, 348);
            chkApplyPerm.Checked = true;
            chkApplyPerm.Visible = !create;

            chkEnable = new Ui.DarkCheck();
            chkEnable.Text = "启用该共享（取消勾选将停用，重新勾选可恢复）";
            chkEnable.AutoSize = true;
            chkEnable.ForeColor = Theme.TextMain;
            chkEnable.Location = new Point(lx, 374);
            chkEnable.Checked = !(editing != null && editing.Disabled);
            chkEnable.Visible = !create;

            Label tip = new Label();
            tip.AutoSize = true;
            tip.ForeColor = Theme.Primary;
            tip.Font = new Font("Microsoft YaHei", 8.5F);
            tip.Location = new Point(lx, 412);
            tip.Text = "共享后通过  \\\\" + Environment.MachineName + "\\共享名  访问（同一局域网内）";

            Panel divider = new Panel();
            divider.BackColor = Theme.Line;
            divider.SetBounds(0, 440, ClientSize.Width, 1);

            btnOk = new FlatButton();
            btnOk.Text = create ? "创建共享" : "保存设置";
            btnOk.SetBounds(368, 460, 100, 34);
            btnOk.Fill = Theme.Primary;
            btnOk.Border = Theme.Primary;
            btnOk.TextColor = Color.White;
            btnOk.Click += delegate { DoSave(); };

            FlatButton btnCancel = new FlatButton();
            btnCancel.Text = "取消";
            btnCancel.SetBounds(476, 460, 84, 34);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(l1); Controls.Add(txtPath); Controls.Add(browse);
            Controls.Add(l2); Controls.Add(txtName);
            Controls.Add(l3); Controls.Add(txtDesc);
            Controls.Add(l4); Controls.Add(txtAccounts); Controls.Add(btnPick); Controls.Add(cboRight); Controls.Add(hint1);
            Controls.Add(l5); Controls.Add(numMax);
            Controls.Add(chkNTFS); Controls.Add(chkAnon); Controls.Add(chkApplyPerm); Controls.Add(chkEnable);
            Controls.Add(tip); Controls.Add(divider);
            Controls.Add(btnOk); Controls.Add(btnCancel);

            if (!create) LoadExisting();
            else { selectedAccounts.Add("Everyone"); UpdateAccountsText(); }
        }

        Label MakeLabel(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = Theme.TextSub;
            l.Font = new Font("Microsoft YaHei", 8.5F);
            return l;
        }

        TextBox MakeText()
        {
            TextBox t = new TextBox();
            t.BorderStyle = BorderStyle.FixedSingle;
            t.Font = new Font("Microsoft YaHei", 9.5F);
            return t;
        }

        void LoadExisting()
        {
            txtPath.Text = Editing.Path;
            txtName.Text = Editing.Name;
            txtDesc.Text = Editing.Remark;
            numMax.Value = Math.Min(numMax.Maximum, Editing.MaxUses == 4294967295u ? 0 : Editing.MaxUses);

            List<AclEntry> acl = Editing.Disabled ? Editing.StoredAcl : ShareService.GetShareAcl(Editing.Name);
            selectedAccounts = new List<string>();
            string right = null;
            bool mixed = false;
            foreach (AclEntry e in acl)
            {
                if (IsSystemAdminAccount(e.Account)) continue;
                bool dup = false;
                foreach (string a in selectedAccounts)
                    if (a.Equals(e.Account, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (dup) continue;
                selectedAccounts.Add(e.Account);
                if (right == null) right = e.Right;
                else if (!right.Equals(e.Right, StringComparison.OrdinalIgnoreCase)) mixed = true;
            }
            if (selectedAccounts.Count == 0) selectedAccounts.Add("Everyone");
            if (right != null && !mixed)
            {
                if (right.Equals("Read", StringComparison.OrdinalIgnoreCase)) cboRight.SelectedIndex = 0;
                else if (right.Equals("Change", StringComparison.OrdinalIgnoreCase)) cboRight.SelectedIndex = 1;
                else if (right.Equals("Full", StringComparison.OrdinalIgnoreCase)) cboRight.SelectedIndex = 2;
            }
            UpdateAccountsText();
        }

        static bool IsSystemAdminAccount(string account)
        {
            if (account == null) return false;
            return account.Equals("BUILTIN\\Administrators", StringComparison.OrdinalIgnoreCase)
                || account.Equals("Administrators", StringComparison.OrdinalIgnoreCase)
                || account.EndsWith("\\Administrators", StringComparison.OrdinalIgnoreCase);
        }

        void PickAccounts()
        {
            using (AccountPickerForm f = new AccountPickerForm(selectedAccounts))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    selectedAccounts = f.SelectedAccounts;
                    UpdateAccountsText();
                }
            }
        }

        void UpdateAccountsText()
        {
            List<string> names = new List<string>();
            foreach (string a in selectedAccounts) names.Add(AccountPickerForm.Friendly(a));
            txtAccounts.Text = names.Count == 0 ? "" : string.Join("，", names.ToArray());
        }

        string RightCode()
        {
            return cboRight.SelectedIndex == 0 ? "Read" : (cboRight.SelectedIndex == 1 ? "Change" : "Full");
        }

        // 把用户输入的路径整理成标准形式："D:" → "D:\"，去掉末尾多余的 "\"，去掉首尾空格和引号
        static string NormalizeDir(string raw)
        {
            string p = (raw ?? "").Trim().Trim('"');
            if (p.Length == 0) return "";
            if (p.Length == 2 && p[1] == ':') p += "\\";
            try { p = Path.GetFullPath(p); } catch { return p; }
            if (p.Length > 3) p = p.TrimEnd('\\');
            return p;
        }

        void DoSave()
        {
            string path = IsCreate ? NormalizeDir(txtPath.Text) : txtPath.Text.Trim();
            string name = txtName.Text.Trim();

            if (IsCreate)
            {
                if (path.Length > 0) txtPath.Text = path;
                if (path.Length == 0 || !Directory.Exists(path))
                {
                    UiMsg.Show("请选择一个存在的文件夹。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (FolderPickForm.IsRootPath(path))
                {
                    UiMsg.Show("不能直接共享整个磁盘根目录（" + path + "）。\r\n\r\n请点「浏览…」进入磁盘，选择磁盘里的具体文件夹（例如 D:\\共享资料）。",
                        "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (name.Length == 0)
                {
                    UiMsg.Show("请填写共享名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                char[] bad = new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };
                if (name.IndexOfAny(bad) >= 0)
                {
                    UiMsg.Show("共享名称不能包含 \\ / : * ? \" < > | 等字符。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (name.Length > 80)
                {
                    UiMsg.Show("共享名称过长（最多 80 个字符）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }
            if (selectedAccounts.Count == 0)
            {
                UiMsg.Show("请点「选择用户…」选择可以访问该共享的账户。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            btnOk.Enabled = false;
            Cursor = Cursors.WaitCursor;
            List<string> notes = new List<string>();
            string right = RightCode();
            try
            {
                if (IsCreate)
                {
                    ShareService.CreateShare(path, name, txtDesc.Text.Trim(), (uint)numMax.Value);
                    CreatedName = name;
                    notes.Add("共享已创建");
                }
                else
                {
                    ShareService.SetInfo(name, txtDesc.Text.Trim(), (uint)numMax.Value);
                    notes.Add("说明与连接数已更新");
                    if (Editing.Disabled && chkEnable.Checked)
                    {
                        ShareService.SetEnabled(name, true);
                        notes.Add("共享已重新启用");
                    }
                }

                bool stayDisabled = !IsCreate && Editing.Disabled && !chkEnable.Checked;
                if (stayDisabled)
                    notes.Add("共享处于停用状态，权限未改动；重新勾选「启用该共享」后再应用新权限");
                if (IsCreate || (chkApplyPerm.Checked && !stayDisabled))
                {
                    try
                    {
                        List<string> fails = ShareService.ApplyShareAclMulti(name, selectedAccounts, right);
                        if (fails.Count > 0)
                            notes.Add("部分账户授权失败（名称可能无法识别）：" + string.Join("，", fails.ToArray()));
                        else
                            notes.Add("共享权限已授予：" + txtAccounts.Text + "（" + cboRight.Text + "）");
                    }
                    catch (Exception ex) { notes.Add("共享权限设置警告：" + ex.Message); }

                    string targetPath = IsCreate ? path : Editing.Path;
                    bool doNtfs = IsCreate ? chkNTFS.Checked : true;
                    if (doNtfs && targetPath.Length > 0 && Directory.Exists(targetPath))
                    {
                        List<string> nfails = new List<string>();
                        foreach (string acc in selectedAccounts)
                        {
                            try { ShareService.ApplyNtfs(targetPath, acc, right); }
                            catch { nfails.Add(AccountPickerForm.Friendly(acc)); }
                        }
                        notes.Add(nfails.Count == 0 ? "已同步 NTFS 权限" : "NTFS 权限同步失败：" + string.Join("，", nfails.ToArray()));
                    }
                }

                if (IsCreate && chkAnon.Checked)
                {
                    try
                    {
                        ShareService.EnableAnonymous();
                        ShareService.ApplyShareAcl(name, "Everyone", "Full");
                        ShareService.ApplyNtfs(path, "Everyone", "Full");
                        notes.Add("已开启匿名访问（需重启电脑或重新登录后完全生效）");
                    }
                    catch (Exception ex) { notes.Add("匿名访问设置警告：" + ex.Message); }
                }

                if (!IsCreate && !chkEnable.Checked)
                {
                    try
                    {
                        ShareService.SetEnabled(name, false);
                        notes.Add("共享已停用（配置已保留，重新勾选启用可恢复）");
                    }
                    catch (Exception ex) { notes.Add("停用共享失败：" + ex.Message); }
                }

                DialogResult = DialogResult.OK;
                string msg = string.Join("\r\n· ", notes.ToArray());
                UiMsg.Show("· " + msg + "\r\n\r\n网络访问路径：\\\\" + Environment.MachineName + "\\" + name,
                    IsCreate ? "创建成功" : "保存成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                Close();
            }
            catch (Exception ex)
            {
                UiMsg.Show(ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                btnOk.Enabled = true;
            }
            finally
            {
                Cursor = Cursors.Default;
                btnOk.Enabled = true;
            }
        }
    }

    class AccountPickItem
    {
        public string Account = "";
        public string Display = "";
        public override string ToString() { return Display; }
    }

    class AccountPickerForm : Form
    {
        public List<string> SelectedAccounts = new List<string>();
        CheckedListBox list;
        List<AccountPickItem> items = new List<AccountPickItem>();

        public static string Friendly(string account)
        {
            if (account == null) return "";
            string a = account.Trim();
            if (a.Equals("Everyone", StringComparison.OrdinalIgnoreCase)) return "所有人（Everyone）";
            if (a.Equals("Authenticated Users", StringComparison.OrdinalIgnoreCase)) return "已认证用户";
            if (a.Equals("Users", StringComparison.OrdinalIgnoreCase)) return "本机用户组（Users）";
            if (a.Equals("Administrators", StringComparison.OrdinalIgnoreCase) || a.EndsWith("\\Administrators", StringComparison.OrdinalIgnoreCase)) return "管理员组";
            if (a.Equals("Guest", StringComparison.OrdinalIgnoreCase)) return "访客（Guest）";
            return a;
        }

        public AccountPickerForm(List<string> preset)
        {
            Text = "选择账户";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(452, 492);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);

            Label tip = new Label();
            tip.Text = "勾选可以访问该共享的账户（可多选）";
            tip.AutoSize = true;
            tip.ForeColor = Theme.TextSub;
            tip.Location = new Point(20, 14);

            list = new CheckedListBox();
            list.SetBounds(20, 40, 412, 388);
            list.CheckOnClick = true;
            list.Font = new Font("Microsoft YaHei", 9F);
            list.BorderStyle = BorderStyle.FixedSingle;
            list.IntegralHeight = false;

            items.Add(NewItem("Everyone", "所有人（Everyone）     任何网络用户，无需账户"));
            items.Add(NewItem("Authenticated Users", "已认证用户     所有已登录的账户"));
            items.Add(NewItem("Users", "本机用户组（Users）     本机所有标准用户"));
            items.Add(NewItem("Administrators", "管理员组     本机所有管理员"));
            items.Add(NewItem("Guest", "访客（Guest）     无需密码的访客账户"));

            try
            {
                foreach (UserAccount u in UserService.EnumUsers())
                {
                    string disp = "本机账户 · " + u.Name;
                    if (!string.IsNullOrEmpty(u.FullName)) disp += "（" + u.FullName + "）";
                    if (u.IsAdmin) disp += "  管理员";
                    if (u.Disabled) disp += "  已禁用";
                    items.Add(NewItem(u.Name, disp));
                }
            }
            catch { }

            foreach (AccountPickItem it in items) list.Items.Add(it);

            int listH = Math.Min(388, items.Count * 21 + 8);
            list.Height = listH;
            int btnY = 40 + listH + 14;
            ClientSize = new Size(452, btnY + 32 + 18);

            if (preset != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    for (int j = 0; j < preset.Count; j++)
                    {
                        if (items[i].Account.Equals(preset[j], StringComparison.OrdinalIgnoreCase))
                        {
                            list.SetItemChecked(i, true);
                            break;
                        }
                    }
                }
            }

            FlatButton ok = new FlatButton();
            ok.Text = "确定";
            ok.SetBounds(238, btnY, 90, 32);
            ok.Fill = Theme.Primary;
            ok.Border = Theme.Primary;
            ok.TextColor = Color.White;
            ok.Click += delegate
            {
                SelectedAccounts = new List<string>();
                foreach (int i in list.CheckedIndices) SelectedAccounts.Add(items[i].Account);
                if (SelectedAccounts.Count == 0)
                {
                    UiMsg.Show("请至少选择一个账户。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                DialogResult = DialogResult.OK;
                Close();
            };

            FlatButton cancel = new FlatButton();
            cancel.Text = "取消";
            cancel.SetBounds(338, btnY, 84, 32);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            AcceptButton = ok;
            CancelButton = cancel;

            Controls.Add(tip);
            Controls.Add(list);
            Controls.Add(ok);
            Controls.Add(cancel);
        }

        static AccountPickItem NewItem(string account, string display)
        {
            AccountPickItem i = new AccountPickItem();
            i.Account = account;
            i.Display = display;
            return i;
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}




