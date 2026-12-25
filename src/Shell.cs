// ============================================================
//  运维总管 OpsMaster v10.0 —— 外壳（工具箱风格，对照图一 / 图二）
//  · 左侧 236px 分组导航：首页 + 5 个一级分类（可折叠）+ 13 个模块 + 底部齿轮
//  · 顶部 44px 白色工具栏：应用标识 / 版本 / 面包屑 / 搜索框 / 窗口按钮
//  · 首页：浅金渐变标题块 + 「全部模块 / 收藏」分段胶囊 + 模块卡片网格
//  · 卡片：白底 + 1px 浅灰边 + 10px 小圆角 + 极淡阴影 + 右上角收藏星标
//  · 强调色：琥珀金黄 #E8A33D（Pal.Primary）
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;

namespace Fusion
{
    // ── 悬停反馈：可拖边界微微高亮、按钮微微放大（全局套在模块控件树上）──
    static class Hover
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> done =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

        // 递归套用（幂等，可重复调用）：容器新加的控件也会自动挂上
        public static void Apply(Control root)
        {
            if (root == null) return;
            Hook(root);
            for (int i = 0; i < root.Controls.Count; i++) Apply(root.Controls[i]);
        }

        static void Hook(Control c)
        {
            object o;
            if (done.TryGetValue(c, out o)) return;
            done.Add(c, null);
            c.ControlAdded += delegate(object s, ControlEventArgs e) { Apply(e.Control); };

            Button b = c as Button;
            if (b != null) { Zoom(b); return; }
            DataGridView g = c as DataGridView;
            if (g != null) { GridEdge(g); return; }
            ListView lv = c as ListView;
            if (lv != null) { ListEdge(lv); return; }
            SplitContainer sc = c as SplitContainer;
            if (sc != null) SplitEdge(sc);
        }

        // 按钮：悬停时四周各扩 1px（真正放大，不是只换颜色）
        static void Zoom(Button b)
        {
            if (b.Dock != DockStyle.None) return;
            if ((b.Anchor & (AnchorStyles.Right | AnchorStyles.Bottom)) != 0) return;
            Control p = b.Parent;
            if (p is FlowLayoutPanel || p is TableLayoutPanel) return;   // 流式布局里放大相邻按钮会跳
            Rectangle baseRect = Rectangle.Empty;
            b.MouseEnter += delegate
            {
                if (!baseRect.IsEmpty) return;
                baseRect = b.Bounds;
                b.Bounds = new Rectangle(b.Left - 1, b.Top - 1, b.Width + 2, b.Height + 2);
            };
            b.MouseLeave += delegate
            {
                if (baseRect.IsEmpty) return;
                b.Bounds = baseRect;
                baseRect = Rectangle.Empty;
            };
        }

        // 表头列宽边界：靠近时画一条 2px 琥珀竖线（DataGridView）
        static void GridEdge(DataGridView g)
        {
            int hi = -1;
            g.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.None) return;
                int x = -1;
                if (e.Y >= 0 && e.Y <= g.ColumnHeadersHeight + 2)
                {
                    for (int i = 0; i < g.Columns.Count; i++)
                    {
                        if (g.Columns[i].Resizable == DataGridViewTriState.False) continue;
                        Rectangle r = g.GetColumnDisplayRectangle(i, false);
                        if (r.Width <= 4) continue;
                        if (Math.Abs(e.X - (r.Right - 1)) <= 3) { x = r.Right - 1; break; }
                    }
                }
                if (x == hi) return;
                hi = x;
                g.Cursor = (x >= 0) ? Cursors.SizeWE : Cursors.Default;
                g.Invalidate(new Rectangle(0, 0, Math.Max(1, g.Width), g.ColumnHeadersHeight + 2));
            };
            g.MouseLeave += delegate
            {
                if (hi < 0) return;
                hi = -1;
                g.Cursor = Cursors.Default;
                g.Invalidate(new Rectangle(0, 0, Math.Max(1, g.Width), g.ColumnHeadersHeight + 2));
            };
            g.Paint += delegate(object s, PaintEventArgs e)
            {
                if (hi < 0 || g.ColumnHeadersHeight < 4) return;
                using (Pen p = new Pen(Color.FromArgb(210, Pal.Primary), 2f))
                    e.Graphics.DrawLine(p, hi + 0.5f, 3, hi + 0.5f, g.ColumnHeadersHeight - 3);
            };
        }

        // 表头列宽边界：ListView 版（共享管家等自绘表头的列表）
        static void ListEdge(ListView lv)
        {
            int hi = -1;
            int headH = 28;
            lv.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.None) return;
                int x = -1;
                int cx = 2;
                for (int i = 0; i < lv.Columns.Count; i++)
                {
                    cx += lv.Columns[i].Width;
                    if (e.Y <= headH && Math.Abs(e.X - (cx - 1)) <= 3) { x = cx - 1; break; }
                }
                if (x == hi) return;
                hi = x;
                lv.Cursor = (x >= 0) ? Cursors.SizeWE : Cursors.Default;
                lv.Invalidate(new Rectangle(0, 0, Math.Max(1, lv.Width), headH + 2));
            };
            lv.MouseLeave += delegate
            {
                if (hi < 0) return;
                hi = -1;
                lv.Cursor = Cursors.Default;
                lv.Invalidate(new Rectangle(0, 0, Math.Max(1, lv.Width), headH + 2));
            };
            lv.Paint += delegate(object s, PaintEventArgs e)
            {
                if (hi < 0) return;
                using (Pen p = new Pen(Color.FromArgb(210, Pal.Primary), 2f))
                    e.Graphics.DrawLine(p, hi + 0.5f, 3, hi + 0.5f, headH - 3);
            };
        }

        // 可拖分隔条：悬停时整条淡淡染琥珀色
        static void SplitEdge(SplitContainer sc)
        {
            bool hot = false;
            sc.MouseMove += delegate(object s, MouseEventArgs e)
            {
                bool inside = false;
                if (sc.Orientation == Orientation.Vertical)
                    inside = e.X >= sc.SplitterDistance - 2 && e.X <= sc.SplitterDistance + sc.SplitterWidth + 2;
                else
                    inside = e.Y >= sc.SplitterDistance - 2 && e.Y <= sc.SplitterDistance + sc.SplitterWidth + 2;
                if (inside == hot) return;
                hot = inside;
                sc.Invalidate();
            };
            sc.MouseLeave += delegate
            {
                if (!hot) return;
                hot = false;
                sc.Invalidate();
            };
            sc.Paint += delegate(object s, PaintEventArgs e)
            {
                if (!hot) return;
                Rectangle r = (sc.Orientation == Orientation.Vertical)
                    ? new Rectangle(sc.SplitterDistance, 0, sc.SplitterWidth, sc.Height)
                    : new Rectangle(0, sc.SplitterDistance, sc.Width, sc.SplitterWidth);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(70, Pal.Primary)))
                    e.Graphics.FillRectangle(b, r);
            };
        }
    }

    // ── 少量系统环境判断 ──
    static class Sys
    {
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
    }

    // ── 输入框高亮：全站文本框 / 下拉框统一淡金底 + 琥珀描边（聚焦更亮）──
    static class Skin
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> done =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

        // 输入框配色：浅色淡金底，深色下改为深棕底 + 更暗的琥珀描边
        public static Color FieldBg
        {
            get { return Pal.IsDark ? Color.FromArgb(38, 34, 26) : Color.FromArgb(255, 251, 243); }
        }

        public static Color FieldLine
        {
            get { return Pal.IsDark ? Color.FromArgb(128, 99, 52) : Color.FromArgb(231, 186, 118); }
        }

        public static void Apply(Control root)
        {
            if (root == null) return;
            for (int i = 0; i < root.Controls.Count; i++)
            {
                Control c = root.Controls[i];
                Field(c);
                FitCheckText(c);
                Apply(c);
            }
        }

        // v6.8：复选框在 125%/150% 缩放下文字被截断 —— 统一加省略号并把宽度撑到文字实际需要
        static void FitCheckText(Control c)
        {
            CheckBox cb = c as CheckBox;
            RadioButton rb = c as RadioButton;
            if (cb == null && rb == null) return;
            try
            {
                if (cb != null) cb.AutoEllipsis = true;
                else rb.AutoEllipsis = true;
                bool autoSize = (cb != null) ? cb.AutoSize : rb.AutoSize;
                if (!autoSize) return;
                Size need = (cb != null) ? cb.GetPreferredSize(Size.Empty)
                                         : rb.GetPreferredSize(Size.Empty);
                if (need.Width > c.Width)
                {
                    int maxW = c.Parent == null ? need.Width : Math.Max(need.Width, c.Parent.ClientSize.Width - c.Left - 8);
                    c.Width = Math.Max(need.Width + 6, Math.Min(need.Width + 6, maxW));
                }
            }
            catch { }
        }

        static void Field(Control c)
        {
            TextBox tb = c as TextBox;
            ComboBox cb = c as ComboBox;
            if (tb == null && cb == null) return;
            // Tag="plain"：模块自己画边框/背景的输入框（如智能问答的对话输入条），不再套统一高亮框
            if (c.Tag is string && ((string)c.Tag) == "plain") return;

            object o;
            if (done.TryGetValue(c, out o)) return;
            done.Add(c, null);

            try
            {
                c.BackColor = FieldBg;
                c.ForeColor = Pal.Text;
                if (cb != null) cb.FlatStyle = FlatStyle.Flat;
                if (tb != null) tb.BorderStyle = BorderStyle.None;
            }
            catch { }

            Control p = c.Parent;
            if (p == null) return;

            p.Paint += delegate(object s, PaintEventArgs e)
            {
                if (c.Width < 8 || c.Height < 6 || !c.Visible) return;
                Rectangle r = new Rectangle(c.Left - 3, c.Top - 3, c.Width + 6, c.Height + 6);
                using (GraphicsPath gp = Gfx.Round(r, 6))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(c.Focused ? 26 : 0, Pal.Primary)))
                    e.Graphics.FillPath(b, gp);
                using (GraphicsPath gp = Gfx.Round(r, 6))
                using (Pen pen = new Pen(c.Focused ? Pal.Primary : FieldLine, c.Focused ? 2f : 1.6f))
                    e.Graphics.DrawPath(pen, gp);
            };
            c.GotFocus += delegate { p.Invalidate(Rectangle.Inflate(c.Bounds, 8, 8)); };
            c.LostFocus += delegate { p.Invalidate(Rectangle.Inflate(c.Bounds, 8, 8)); };
        }
    }

    // ── 线性图标：18x18 设计网格，按目标尺寸等比缩放（任何大小线宽都一致）──
    static class Icons
    {
        public const int Folder = 0;    // 共享管家
        public const int Scan = 1;      // 扫描搭档
        public const int Printer = 2;   // 打印雷达
        public const int Usb = 3;       // USB 值守
        public const int Globe = 4;     // 网络管家
        public const int Log = 5;       // 日志哨兵
        public const int Gear = 6;      // 系统修复
        public const int Chip = 7;      // 驱动备份
        public const int Key = 8;       // 注册表管理
        public const int Home = 9;      // 首页
        public const int Setting = 10;  // 设置 / 关于
        public const int Search = 11;   // 搜索
        public const int Category = 12; // 四格（当前模块）
        public const int FolderMove = 13; // 文件夹 + 箭头（目录管家）
        public const int Pill = 14;       // 圆角方块 + 十字（运行库医生）
        public const int Chat = 15;       // 对话气泡（智能问答）
        public const int Wrench = 16;     // 齿轮 + 内环（服务医生）

        // 模块序号 → 图标（首页卡片 / 左侧栏共用）：0 共享管家，1 智能问答，2~9 顺延，10 目录管家，11 运行库医生，13 服务医生
        public static int ForModule(int idx)
        {
            if (idx == 0) return Folder;
            if (idx == 1) return Chat;
            if (idx >= 2 && idx <= 9) return idx - 1;
            if (idx == 10) return FolderMove;
            if (idx == 13) return Wrench;
            return Pill;
        }

        public static void Draw(Graphics g, int kind, Rectangle r, Color c, float width)
        {
            if (r.Width < 4 || r.Height < 4) return;
            float s = Math.Min(r.Width, r.Height) / 18f;
            GraphicsState st = g.Save();
            g.TranslateTransform(r.X + (r.Width - 18f * s) / 2f, r.Y + (r.Height - 18f * s) / 2f);
            g.ScaleTransform(s, s);
            using (Pen p = new Pen(c, width / s))
            {
                p.LineJoin = LineJoin.Round;
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                Body(g, p, kind, c);
            }
            g.Restore(st);
        }

        // 五角星（收藏标记；filled=false 只描边）
        public static void Star(Graphics g, Rectangle r, Color c, bool filled)
        {
            if (r.Width < 6 || r.Height < 6) return;
            PointF[] pts = new PointF[10];
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            float R = Math.Min(r.Width, r.Height) / 2f - 0.5f;
            float r2 = R * 0.44f;
            for (int i = 0; i < 10; i++)
            {
                double a = -Math.PI / 2 + i * Math.PI / 5;
                float rad = (i % 2 == 0) ? R : r2;
                pts[i] = new PointF((float)(cx + rad * Math.Cos(a)), (float)(cy + rad * Math.Sin(a)));
            }
            if (filled)
            {
                using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, pts);
            }
            else
            {
                using (Pen p = new Pen(Color.FromArgb(165, c), 1.15f))
                {
                    p.LineJoin = LineJoin.Round;
                    g.DrawPolygon(p, pts);
                }
            }
        }

        static void Body(Graphics g, Pen p, int kind, Color c)
        {
            switch (kind)
            {
                case 0: // 文件夹
                    {
                        using (GraphicsPath tab = new GraphicsPath())
                        {
                            tab.AddLine(2.5f, 5.6f, 6.2f, 5.6f);
                            tab.AddLine(6.2f, 5.6f, 8f, 7.4f);
                            tab.AddLine(8f, 7.4f, 15.5f, 7.4f);
                            g.DrawPath(p, tab);
                        }
                        using (GraphicsPath body = Gfx.Round(new Rectangle(2, 7, 14, 8), 2)) g.DrawPath(p, body);
                        break;
                    }
                case 1: // 扫描仪：盖板 + 出纸口 + 机身
                    {
                        using (GraphicsPath doc = Gfx.Round(new Rectangle(5, 2, 8, 7), 1)) g.DrawPath(p, doc);
                        using (GraphicsPath body = Gfx.Round(new Rectangle(2, 9, 14, 6), 2)) g.DrawPath(p, body);
                        g.DrawLine(p, 6f, 12.6f, 12f, 12.6f);
                        break;
                    }
                case 2: // 打印机：进纸 + 机身 + 出纸
                    {
                        using (GraphicsPath a = Gfx.Round(new Rectangle(5, 2, 8, 5), 1)) g.DrawPath(p, a);
                        using (GraphicsPath b = Gfx.Round(new Rectangle(2, 7, 14, 6), 2)) g.DrawPath(p, b);
                        using (GraphicsPath d = Gfx.Round(new Rectangle(5, 11, 8, 5), 1)) g.DrawPath(p, d);
                        using (SolidBrush sb = new SolidBrush(c)) g.FillEllipse(sb, 12.1f, 8.5f, 1.7f, 1.7f);
                        break;
                    }
                case 3: // USB 插头
                    {
                        using (GraphicsPath b = Gfx.Round(new Rectangle(5, 7, 8, 7), 2)) g.DrawPath(p, b);
                        g.DrawLine(p, 7f, 7f, 7f, 3.8f);
                        g.DrawLine(p, 11f, 7f, 11f, 3.8f);
                        g.DrawLine(p, 9f, 14f, 9f, 16.2f);
                        break;
                    }
                case 4: // 地球（网络）
                    {
                        g.DrawEllipse(p, 2.5f, 2.5f, 13f, 13f);
                        g.DrawLine(p, 2.6f, 9f, 15.4f, 9f);
                        g.DrawEllipse(p, 6.2f, 2.6f, 5.6f, 12.8f);
                        break;
                    }
                case 5: // 日志纸 + 放大镜
                    {
                        using (GraphicsPath b = Gfx.Round(new Rectangle(2, 2, 10, 13), 2)) g.DrawPath(p, b);
                        g.DrawLine(p, 4.6f, 5.6f, 9.4f, 5.6f);
                        g.DrawLine(p, 4.6f, 8.2f, 9.4f, 8.2f);
                        g.DrawLine(p, 4.6f, 10.8f, 7.4f, 10.8f);
                        g.DrawEllipse(p, 10.2f, 10.2f, 5.4f, 5.4f);
                        g.DrawLine(p, 14.4f, 14.4f, 16.4f, 16.4f);
                        break;
                    }
                case 6: // 齿轮（系统修复）
                case 10: // 齿轮（设置）
                    {
                        g.DrawEllipse(p, 5.4f, 5.4f, 7.2f, 7.2f);
                        g.DrawEllipse(p, 7.9f, 7.9f, 2.2f, 2.2f);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            float x1 = (float)(9 + 4.4 * Math.Cos(a)), y1 = (float)(9 + 4.4 * Math.Sin(a));
                            float x2 = (float)(9 + 6.6 * Math.Cos(a)), y2 = (float)(9 + 6.6 * Math.Sin(a));
                            g.DrawLine(p, x1, y1, x2, y2);
                        }
                        break;
                    }
                case 7: // 芯片（驱动）
                    {
                        using (GraphicsPath b = Gfx.Round(new Rectangle(5, 5, 8, 8), 1)) g.DrawPath(p, b);
                        g.DrawRectangle(p, 7.4f, 7.4f, 3.2f, 3.2f);
                        g.DrawLine(p, 2f, 7f, 5f, 7f); g.DrawLine(p, 2f, 11f, 5f, 11f);
                        g.DrawLine(p, 13f, 7f, 16f, 7f); g.DrawLine(p, 13f, 11f, 16f, 11f);
                        g.DrawLine(p, 7f, 2f, 7f, 5f); g.DrawLine(p, 11f, 2f, 11f, 5f);
                        g.DrawLine(p, 7f, 13f, 7f, 16f); g.DrawLine(p, 11f, 13f, 11f, 16f);
                        break;
                    }
                case 8: // 钥匙（注册表）
                    {
                        g.DrawEllipse(p, 2.4f, 6f, 6f, 6f);
                        g.DrawLine(p, 8.4f, 9f, 15.6f, 9f);
                        g.DrawLine(p, 12.4f, 9f, 12.4f, 12.2f);
                        g.DrawLine(p, 15.2f, 9f, 15.2f, 11.4f);
                        break;
                    }
                case 9: // 房子（首页）
                    {
                        using (GraphicsPath roof = new GraphicsPath())
                        {
                            roof.AddLine(2.6f, 8.4f, 9f, 2.8f);
                            roof.AddLine(9f, 2.8f, 15.4f, 8.4f);
                            g.DrawPath(p, roof);
                        }
                        g.DrawLine(p, 4.6f, 8.4f, 4.6f, 15.2f);
                        g.DrawLine(p, 13.4f, 8.4f, 13.4f, 15.2f);
                        g.DrawLine(p, 4.6f, 15.2f, 13.4f, 15.2f);
                        g.DrawLine(p, 7.6f, 15.2f, 7.6f, 11.2f);
                        g.DrawLine(p, 10.4f, 15.2f, 10.4f, 11.2f);
                        g.DrawLine(p, 7.6f, 11.2f, 10.4f, 11.2f);
                        break;
                    }
                case 11: // 放大镜
                    {
                        g.DrawEllipse(p, 3f, 3f, 9.4f, 9.4f);
                        g.DrawLine(p, 12.2f, 12.2f, 15.8f, 15.8f);
                        break;
                    }
                case 12: // 四格
                    {
                        using (GraphicsPath a = Gfx.Round(new Rectangle(2, 2, 6, 6), 1)) g.DrawPath(p, a);
                        using (GraphicsPath b = Gfx.Round(new Rectangle(10, 2, 6, 6), 1)) g.DrawPath(p, b);
                        using (GraphicsPath c2 = Gfx.Round(new Rectangle(2, 10, 6, 6), 1)) g.DrawPath(p, c2);
                        using (GraphicsPath d = Gfx.Round(new Rectangle(10, 10, 6, 6), 1)) g.DrawPath(p, d);
                        break;
                    }
                case 13: // 文件夹 + 迁移箭头（目录管家）
                    {
                        using (GraphicsPath tab = new GraphicsPath())
                        {
                            tab.AddLine(2.5f, 5.2f, 6.2f, 5.2f);
                            tab.AddLine(6.2f, 5.2f, 8f, 7f);
                            tab.AddLine(8f, 7f, 15.5f, 7f);
                            g.DrawPath(p, tab);
                        }
                        using (GraphicsPath body = Gfx.Round(new Rectangle(2, 7, 14, 9), 2)) g.DrawPath(p, body);
                        g.DrawLine(p, 5.6f, 11.6f, 11.8f, 11.6f);
                        g.DrawLine(p, 9.4f, 9.2f, 11.8f, 11.6f);
                        g.DrawLine(p, 9.4f, 14f, 11.8f, 11.6f);
                        break;
                    }
                case 14: // 圆角方块 + 十字（运行库医生）
                    {
                        using (GraphicsPath body = Gfx.Round(new Rectangle(2, 2, 14, 14), 4)) g.DrawPath(p, body);
                        g.DrawLine(p, 9f, 5.6f, 9f, 12.4f);
                        g.DrawLine(p, 5.6f, 9f, 12.4f, 9f);
                        break;
                    }
                case 15: // 对话气泡 + 三个点（智能问答）
                    {
                        using (GraphicsPath body = Gfx.Round(new Rectangle(2, 3, 14, 10), 3)) g.DrawPath(p, body);
                        using (GraphicsPath tail = new GraphicsPath())
                        {
                            tail.AddLine(6.2f, 13f, 6.2f, 16.2f);
                            tail.AddLine(6.2f, 16.2f, 9.6f, 13f);
                            g.DrawPath(p, tail);
                        }
                        g.DrawLine(p, 6f, 8f, 6.2f, 8f);
                        g.DrawLine(p, 9f, 8f, 9.2f, 8f);
                        g.DrawLine(p, 12f, 8f, 12.2f, 8f);
                        // 右上角小闪光：表示“会学习”
                        g.DrawLine(p, 14.6f, 1.6f, 14.6f, 3.4f);
                        g.DrawLine(p, 16.2f, 2.6f, 15.2f, 3.6f);
                        break;
                    }
                case 16: // 齿轮 + 内环（服务医生：系统服务）
                    {
                        g.DrawEllipse(p, 3.6f, 3.6f, 10.8f, 10.8f);
                        g.DrawEllipse(p, 7f, 7f, 4f, 4f);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            float x1 = 9f + (float)(5.4 * Math.Cos(a));
                            float y1 = 9f + (float)(5.4 * Math.Sin(a));
                            float x2 = 9f + (float)(7.2 * Math.Cos(a));
                            float y2 = 9f + (float)(7.2 * Math.Sin(a));
                            g.DrawLine(p, x1, y1, x2, y2);
                        }
                        break;
                    }
            }
        }
    }

    // ── 左侧极窄图标栏（图一的左栏）──
    // ── 左侧导航（v10.0）：一级分类 → 二级模块 → 模块内页签（三级）──
    class IconRail : Panel
    {
        public string[] Items = new string[0];
        public string[] Groups = new string[0];
        public int[][] GroupMods = new int[0][];
        public string Ver = "v10.8";
        public int SelectedIndex = -1;          // 模块序号，-1 = 首页
        public string HoverTip = "";            // 当前悬停项的提示（顶栏右侧显示，不弹系统气泡）

        public event EventHandler SelectedIndexChanged;
        public event EventHandler SettingsRequested;
        public event EventHandler HoverChanged;

        const int HeadH = 56;
        const int FootH = 46;
        const int RowH = 30;
        const int GroupH = 26;
        const int HomeH = 34;

        int hover = -2;
        int scroll = 0;
        bool[] folded = new bool[0];

        class Row
        {
            public int Kind;      // 0 首页 1 分组 2 模块 3 关于
            public int Index;     // 分组序号 / 模块序号
            public Rectangle Rect;
        }

        readonly System.Collections.Generic.List<Row> rows = new System.Collections.Generic.List<Row>();
        int contentH = 0;

        public IconRail()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Pal.Rail;
        }

        public void SetGroups(string[] groups, int[][] members)
        {
            Groups = groups;
            GroupMods = members;
            folded = new bool[groups.Length];
            BuildRows();
            Invalidate();
        }

        bool Folded(int g)
        {
            return g >= 0 && g < folded.Length && folded[g];
        }

        Rectangle ViewRect
        {
            get { return new Rectangle(0, HeadH, Width, Math.Max(20, Height - HeadH - FootH)); }
        }

        void BuildRows()
        {
            rows.Clear();
            int y = HeadH + 6 - scroll;
            Row home = new Row();
            home.Kind = 0;
            home.Index = -1;
            home.Rect = new Rectangle(9, y, Math.Max(40, Width - 18), HomeH);
            rows.Add(home);
            y += HomeH + 2;

            for (int g = 0; g < Groups.Length; g++)
            {
                Row gh = new Row();
                gh.Kind = 1;
                gh.Index = g;
                gh.Rect = new Rectangle(9, y, Math.Max(40, Width - 18), GroupH);
                rows.Add(gh);
                y += GroupH;
                if (Folded(g)) continue;
                if (g >= GroupMods.Length) continue;
                int[] mem = GroupMods[g];
                for (int i = 0; i < mem.Length; i++)
                {
                    int mi = mem[i];
                    if (mi < 0 || mi >= Items.Length) continue;
                    Row r = new Row();
                    r.Kind = 2;
                    r.Index = mi;
                    r.Rect = new Rectangle(13, y, Math.Max(40, Width - 22), RowH);
                    rows.Add(r);
                    y += RowH + 1;
                }
                y += 4;
            }

            Row gear = new Row();
            gear.Kind = 3;
            gear.Index = -99;
            gear.Rect = new Rectangle(9, Height - FootH + 4, Math.Max(40, Width - 18), 32);
            rows.Add(gear);

            contentH = y - (HeadH + 6 - scroll);
            int maxScroll = Math.Max(0, contentH - ViewRect.Height + 8);
            if (scroll > maxScroll) { scroll = maxScroll; }
            if (scroll < 0) scroll = 0;
        }

        int HitTest(Point p)
        {
            if (p.Y < HeadH || p.Y > Height - FootH + 40)
            {
                if (p.Y > Height - FootH + 40) return -2;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                if (r.Kind == 3) { if (r.Rect.Contains(p)) return -99; continue; }
                if (!r.Rect.Contains(p)) continue;
                if (r.Kind == 0) return -1;
                if (r.Kind == 1) return -200 - r.Index;
                return r.Index;
            }
            return -2;
        }

        string TipText(int idx)
        {
            if (idx == -1) return "首页（Ctrl+0）";
            if (idx == -99) return "关于 / 数据目录";
            if (idx <= -200) return "展开 / 收起 " + Groups[-200 - idx];
            if (idx >= 0 && idx < Items.Length) return Items[idx] + "（Ctrl+" + (idx + 1) + "）";
            return "";
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != hover)
            {
                hover = h;
                Cursor = (h == -2) ? Cursors.Default : Cursors.Hand;
                HoverTip = (h == -2) ? "" : TipText(h);
                if (HoverChanged != null) HoverChanged(this, EventArgs.Empty);
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hover != -2)
            {
                hover = -2;
                Cursor = Cursors.Default;
                HoverTip = "";
                if (HoverChanged != null) HoverChanged(this, EventArgs.Empty);
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h == -99)
            {
                if (SettingsRequested != null) SettingsRequested(this, EventArgs.Empty);
                return;
            }
            if (h <= -200)
            {
                int g = -200 - h;
                if (g >= 0 && g < folded.Length)
                {
                    folded[g] = !folded[g];
                    scroll = 0;
                    BuildRows();
                    Invalidate();
                }
                return;
            }
            if (h >= -1)
            {
                if (SelectedIndex != h)
                {
                    SelectedIndex = h;
                    Invalidate();
                    if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int maxScroll = Math.Max(0, contentH - ViewRect.Height + 8);
            if (maxScroll > 0)
            {
                scroll -= e.Delta / 120 * 36;
                if (scroll < 0) scroll = 0;
                if (scroll > maxScroll) scroll = maxScroll;
                BuildRows();
                Invalidate();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnResize(EventArgs e)
        {
            BuildRows();
            base.OnResize(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Pal.Rail);
            if (Width < 40 || Height < 100) return;
            BuildRows();

            // 右缘发丝线
            using (Pen p = new Pen(Pal.Line)) g.DrawLine(p, Width - 1, 0, Width - 1, Height);

            // 顶部品牌区
            Rectangle logo = new Rectangle(14, 14, 28, 28);
            using (GraphicsPath lp = Gfx.Round(logo, 8))
            using (LinearGradientBrush lb = new LinearGradientBrush(logo, Color.FromArgb(246, 183, 92), Color.FromArgb(224, 146, 44), 45f))
            {
                g.FillPath(lb, lp);
            }
            using (Font lf = Pal.FontUI(10F, FontStyle.Bold))
            using (SolidBrush wb = new SolidBrush(Color.White))
                TextRenderer.DrawText(g, "运", lf, logo, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (Font bf = Pal.FontUI(10F, FontStyle.Bold))
                TextRenderer.DrawText(g, "运维总管", bf, new Point(50, 13), Pal.Text);
            using (Font sf = Pal.FontUI(7.5F, FontStyle.Regular))
                TextRenderer.DrawText(g, "OpsMaster " + Ver, sf, new Point(51, 31), Pal.Sub);
            using (Pen p = new Pen(Pal.LineSoft))
                g.DrawLine(p, 12, HeadH - 1, Width - 12, HeadH - 1);

            // 滚动区域裁剪
            Rectangle view = ViewRect;
            Region oldClip = g.Clip;
            g.SetClip(view);
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                if (r.Kind == 0) DrawHome(g, r.Rect, hover == -1);
                else if (r.Kind == 1) DrawGroup(g, r.Rect, r.Index, hover == -200 - r.Index);
                else if (r.Kind == 2) DrawModule(g, r.Rect, r.Index, hover == r.Index);
            }
            g.Clip = oldClip;

            // 底部齿轮
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Kind == 3) DrawGear(g, rows[i].Rect, hover == -99);
            }
            using (Pen p = new Pen(Pal.LineSoft))
                g.DrawLine(p, 12, Height - FootH, Width - 12, Height - FootH);
        }

        void DrawHome(Graphics g, Rectangle r, bool hot)
        {
            bool sel = SelectedIndex == -1;
            FillItem(g, r, sel, hot);
            Color c = Pal.Primary;
            Icons.Draw(g, Icons.Home, new Rectangle(r.X + 11, r.Y + 8, 17, 17), c, 1.6f);
            using (Font f = Pal.FontUI(9F, FontStyle.Bold))
                TextRenderer.DrawText(g, "首页", f, new Point(r.X + 38, r.Y + 8), sel ? Pal.Text : Pal.Primary);
        }

        void DrawGroup(Graphics g, Rectangle r, int gi, bool hot)
        {
            if (hot)
            {
                using (GraphicsPath p = Gfx.Round(r, 7))
                using (SolidBrush b = new SolidBrush(Pal.RailHover))
                    g.FillPath(b, p);
            }
            Color gc = Pal.Sub;
            int mod0 = (gi < GroupMods.Length && GroupMods[gi].Length > 0) ? GroupMods[gi][0] : 0;
            Color dot = mod0 < Pal.ModColors.Length ? Pal.ModColors[mod0] : Pal.Primary;
            using (SolidBrush b = new SolidBrush(dot))
                g.FillEllipse(b, r.X + 12, r.Y + 11, 5, 5);
            using (Font f = Pal.FontUI(8.25F, FontStyle.Bold))
                TextRenderer.DrawText(g, Groups[gi], f, new Point(r.X + 24, r.Y + 5), gc);
            // 折叠箭头：展开时朝下，折叠时朝右
            int cx = r.Right - 17, cy = r.Y + 13;
            Point[] pts;
            if (Folded(gi)) pts = new Point[] { new Point(cx - 3, cy - 4), new Point(cx + 2, cy), new Point(cx - 3, cy + 4) };
            else pts = new Point[] { new Point(cx - 4, cy - 3), new Point(cx + 4, cy - 3), new Point(cx, cy + 2) };
            using (SolidBrush b = new SolidBrush(Color.FromArgb(150, Pal.Sub)))
                g.FillPolygon(b, pts);
        }

        void DrawModule(Graphics g, Rectangle r, int mi, bool hot)
        {
            bool sel = SelectedIndex == mi;
            FillItem(g, r, sel, hot);
            Color c = mi < Pal.ModColors.Length ? Pal.ModColors[mi] : Pal.Primary;
            int kind = Icons.ForModule(mi);
            Icons.Draw(g, kind, new Rectangle(r.X + 11, r.Y + 8, 14, 14), c, 1.5f);
            using (Font f = Pal.FontUI(9F, sel ? FontStyle.Bold : FontStyle.Regular))
                TextRenderer.DrawText(g, Items[mi], f, new Point(r.X + 34, r.Y + 6), sel ? Pal.Text : Color.FromArgb(72, 76, 84));
            if (sel)
            {
                using (GraphicsPath bar = Gfx.Round(new Rectangle(r.X - 9, r.Y + 8, 3, r.Height - 16), 2))
                using (SolidBrush bb = new SolidBrush(Pal.Primary))
                    g.FillPath(bb, bar);
            }
        }

        void DrawGear(Graphics g, Rectangle r, bool hot)
        {
            if (hot)
            {
                using (GraphicsPath p = Gfx.Round(r, 8))
                using (SolidBrush b = new SolidBrush(Pal.RailHover))
                    g.FillPath(b, p);
            }
            Icons.Draw(g, Icons.Setting, new Rectangle(r.X + 11, r.Y + 8, 15, 15), Color.FromArgb(126, 132, 142), 1.5f);
            using (Font f = Pal.FontUI(8.75F, FontStyle.Regular))
                TextRenderer.DrawText(g, "关于 / 数据目录", f, new Point(r.X + 34, r.Y + 8), Pal.Sub);
        }

        // 选中 = 白色圆角片 + 淡边；悬停 = 浅灰圆角片
        void FillItem(Graphics g, Rectangle r, bool sel, bool hot)
        {
            if (sel)
            {
                using (GraphicsPath p = Gfx.Round(r, 9))
                using (SolidBrush b = new SolidBrush(Pal.Card))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(r, 9))
                using (Pen pen = new Pen(Pal.Line))
                    g.DrawPath(pen, p);
            }
            else if (hot)
            {
                using (GraphicsPath p = Gfx.Round(r, 9))
                using (SolidBrush b = new SolidBrush(Pal.RailHover))
                    g.FillPath(b, p);
            }
        }
    }

    // ── 顶部白色工具栏（图一的顶栏）：标识 / 当前模块 / 搜索框 / 窗口按钮 ──
    class TopBar : Panel
    {
        Form owner;
        int hover = -1;
        public string Title = "运维总管";
        public string Ver = "v10.8";
        public string Crumb = "首页";
        public string Hint = "";
        public TextBox Search;
        bool placeholder = true;
        const string PH = "搜索模块…";

        public event EventHandler SearchTextChanged;
        public event EventHandler ThemeRequested;   // v6.8：顶栏深浅色切换
        bool themeHot;

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        public string SearchText
        {
            get { return placeholder ? "" : Search.Text.Trim(); }
        }

        public TopBar(Form f)
        {
            owner = f;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Pal.Card;

            Search = new TextBox();
            Search.BorderStyle = BorderStyle.None;
            Search.Font = Pal.FontUI(9F, FontStyle.Regular);
            Search.BackColor = Skin.FieldBg;
            Search.ForeColor = Pal.Sub;
            Search.Text = PH;
            Search.GotFocus += delegate
            {
                if (placeholder)
                {
                    placeholder = false;
                    Search.Text = "";
                    Search.ForeColor = Pal.Text;
                }
            };
            Search.LostFocus += delegate
            {
                if (Search.Text.Trim().Length == 0)
                {
                    placeholder = true;
                    Search.ForeColor = Pal.Sub;
                    Search.Text = PH;
                }
            };
            Search.TextChanged += delegate
            {
                if (placeholder) return;
                if (SearchTextChanged != null) SearchTextChanged(this, EventArgs.Empty);
            };
            Search.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) { ClearSearch(); e.Handled = true; }
            };
            Controls.Add(Search);
            Search.GotFocus += delegate { Invalidate(Rectangle.Inflate(SearchRect, 4, 4)); };
            Search.LostFocus += delegate { Invalidate(Rectangle.Inflate(SearchRect, 4, 4)); };
            Height = 44;
            LayoutSearch();
        }

        public void ClearSearch()
        {
            placeholder = true;
            Search.Text = PH;
            Search.ForeColor = Pal.Sub;
            if (SearchTextChanged != null) SearchTextChanged(this, EventArgs.Empty);
            owner.Focus();
        }

        Rectangle SearchRect
        {
            get { return new Rectangle(Math.Max(120, Width - 3 * 46 - 18 - 250 - 48), 8, 250, 28); }
        }

        // 主题切换按钮（搜索框左侧的小圆钮）
        Rectangle ThemeRect
        {
            get
            {
                Rectangle sr = SearchRect;
                return new Rectangle(sr.X - 40, 8, 32, 28);
            }
        }

        public void FocusSearch()
        {
            if (placeholder) { placeholder = false; Search.ForeColor = Pal.Text; Search.Text = ""; }
            Search.Focus();
            Search.SelectAll();
        }

        void LayoutSearch()
        {
            if (Search == null) return;
            Rectangle sr = SearchRect;
            Search.SetBounds(sr.X + 30, sr.Y + 7, sr.Width - 42, 16);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutSearch();
        }

        Rectangle BtnRect(int i) { return new Rectangle(Width - (3 - i) * 46, 0, 46, Height); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Pal.Card);
            if (Width < 120 || Height < 20) return;

            using (Pen p = new Pen(Pal.Line)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);

            // 应用标识：琥珀渐变圆角块 + 三道白杠
            Rectangle logo = new Rectangle(14, (Height - 26) / 2, 26, 26);
            using (GraphicsPath p = Gfx.Round(logo, 8))
            using (LinearGradientBrush lb = new LinearGradientBrush(
                new Rectangle(logo.X, logo.Y - 1, logo.Width, logo.Height + 2),
                Pal.PrimaryLight, Pal.PrimaryDeep, 90f))
                g.FillPath(lb, p);
            using (Pen p = new Pen(Color.FromArgb(245, 255, 255, 255), 1.7f))
            {
                g.DrawLine(p, logo.X + 7, logo.Y + 9, logo.X + 19, logo.Y + 9);
                g.DrawLine(p, logo.X + 7, logo.Y + 13, logo.X + 16, logo.Y + 13);
                g.DrawLine(p, logo.X + 7, logo.Y + 17, logo.X + 19, logo.Y + 17);
            }

            using (Font tf = Pal.FontUI(10.5F, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, Title, tf, new Rectangle(48, 0, 200, Height), Pal.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                int tw = TextRenderer.MeasureText(Title, tf, Size.Empty, TextFormatFlags.NoPrefix).Width;

                // 版本胶囊
                Rectangle pill = new Rectangle(48 + tw + 8, (Height - 17) / 2, 40, 17);
                using (GraphicsPath p = Gfx.Round(pill, 8))
                using (SolidBrush b = new SolidBrush(Pal.Sel))
                    g.FillPath(b, p);
                using (Font vf = Pal.FontUI(7.5F, FontStyle.Bold))
                    TextRenderer.DrawText(g, Ver, vf, pill, Pal.PrimaryDeep,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                // 当前模块胶囊（面包屑）
                using (Font cf = Pal.FontUI(8.5F, FontStyle.Regular))
                {
                    int cw = TextRenderer.MeasureText(Crumb, cf, Size.Empty, TextFormatFlags.NoPrefix).Width + 26;
                    Rectangle cr = new Rectangle(pill.Right + 14, (Height - 21) / 2, cw, 21);
                    using (GraphicsPath p = Gfx.Round(cr, 7))
                    using (SolidBrush b = new SolidBrush(Pal.Bg))
                        g.FillPath(b, p);
                    using (GraphicsPath p = Gfx.Round(cr, 7))
                    using (Pen pen = new Pen(Pal.Line))
                        g.DrawPath(pen, p);
                    Icons.Draw(g, Crumb == "首页" ? Icons.Home : Icons.Category, new Rectangle(cr.X + 7, cr.Y + 4, 13, 13), Pal.Sub, 1.3f);
                    TextRenderer.DrawText(g, Crumb, cf, new Rectangle(cr.X + 23, cr.Y, cr.Width - 27, cr.Height), Pal.Sub,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                    // 图标栏悬停提示：直接写在面包屑右侧，不再弹系统气泡遮挡页面
                    if (Hint.Length > 0)
                    {
                        using (Font hf = Pal.FontUI(8.5F, FontStyle.Regular))
                            TextRenderer.DrawText(g, Hint, hf,
                                new Rectangle(cr.Right + 10, 0, Math.Max(40, SearchRect.X - cr.Right - 20), Height),
                                Pal.PrimaryDeep,
                                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                    }
                }
            }

            // 搜索框（与全站输入框一致：淡金底 + 琥珀描边，聚焦更亮）
            Rectangle sr = SearchRect;
            using (GraphicsPath p = Gfx.Round(sr, 9))
            using (SolidBrush b = new SolidBrush(Skin.FieldBg))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(sr, 9))
            using (Pen pen = new Pen(Search.Focused ? Pal.Primary : Skin.FieldLine, Search.Focused ? 2f : 1.3f))
                g.DrawPath(pen, p);
            Icons.Draw(g, Icons.Search, new Rectangle(sr.X + 9, sr.Y + 6, 16, 16), Pal.Sub, 1.5f);

            DrawThemeBtn(g);

            for (int i = 0; i < 3; i++) DrawWinBtn(g, i);
        }

        // 深浅色切换按钮：浅色时显示月亮（点一下变深色），深色时显示太阳
        void DrawThemeBtn(Graphics g)
        {
            Rectangle r = ThemeRect;
            if (r.X < 60) return;
            using (GraphicsPath p = Gfx.Round(r, 9))
            using (SolidBrush b = new SolidBrush(themeHot ? Pal.Hover : Pal.CardAlt))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(r, 9))
            using (Pen pen = new Pen(Pal.Line))
                g.DrawPath(pen, p);

            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            using (SolidBrush b = new SolidBrush(Pal.Primary))
            {
                if (Pal.IsDark)
                {
                    // 太阳：圆盘 + 8 道光芒
                    g.FillEllipse(b, cx - 4.2f, cy - 4.2f, 8.4f, 8.4f);
                    using (Pen sp = new Pen(Pal.Primary, 1.4f))
                    {
                        for (int k = 0; k < 8; k++)
                        {
                            double a = Math.PI * k / 4.0;
                            float x1 = cx + (float)(6.2 * Math.Cos(a)), y1 = cy + (float)(6.2 * Math.Sin(a));
                            float x2 = cx + (float)(8.6 * Math.Cos(a)), y2 = cy + (float)(8.6 * Math.Sin(a));
                            g.DrawLine(sp, x1, y1, x2, y2);
                        }
                    }
                }
                else
                {
                    // 月亮：圆盘挖掉一块
                    g.FillEllipse(b, cx - 5f, cy - 5f, 10f, 10f);
                    using (SolidBrush cut = new SolidBrush(Pal.CardAlt))
                        g.FillEllipse(cut, cx - 1.2f, cy - 5.4f, 9f, 9f);
                }
            }
        }

        void DrawWinBtn(Graphics g, int i)
        {
            Rectangle r = BtnRect(i);
            bool hot = hover == i;
            if (hot)
            {
                using (SolidBrush b = new SolidBrush(i == 2 ? Color.FromArgb(232, 72, 77) : Pal.Hover))
                    g.FillRectangle(b, r);
            }
            Color fg = (hot && i == 2) ? Color.White : Pal.DarkText;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            using (Pen p = new Pen(fg, 1.2f))
            {
                if (i == 0) g.DrawLine(p, cx - 5f, cy, cx + 5f, cy);
                else if (i == 1)
                {
                    if (owner.WindowState == FormWindowState.Maximized)
                    {
                        g.DrawRectangle(p, cx - 4.5f, cy - 5f, 7.5f, 7.5f);
                        g.DrawLine(p, cx - 4.5f, cy + 2.5f, cx + 3f, cy + 2.5f);
                    }
                    else g.DrawRectangle(p, cx - 4.5f, cy - 4.5f, 9f, 9f);
                }
                else
                {
                    g.DrawLine(p, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f);
                    g.DrawLine(p, cx + 4.5f, cy - 4.5f, cx - 4.5f, cy + 4.5f);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = -1;
            for (int i = 0; i < 3; i++) if (BtnRect(i).Contains(e.Location)) h = i;
            bool th = ThemeRect.Contains(e.Location);
            if (h != hover || th != themeHot)
            {
                hover = h;
                themeHot = th;
                Cursor = th ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hover != -1 || themeHot)
            {
                hover = -1;
                themeHot = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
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
            if (ThemeRect.Contains(e.Location))
            {
                if (ThemeRequested != null) ThemeRequested(this, EventArgs.Empty);
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                ReleaseCapture();
                SendMessage(owner.Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
            }
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            Point pt = PointToClient(Cursor.Position);
            if (!SearchRect.Contains(pt) && !ThemeRect.Contains(pt)) Toggle();
            base.OnDoubleClick(e);
        }

        void Toggle()
        {
            owner.WindowState = owner.WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal : FormWindowState.Maximized;
            Invalidate();
        }
    }

    // ── 内容承载面板（模块窗体嵌在里面）──
    class PageHost : Panel
    {
        public PageHost()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Pal.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Pal.Bg);
        }
    }

    // ── 首页：标题块 + 分段胶囊 + 模块卡片网格（对照图一）──
    class HomePage : Panel
    {
        public string[] Titles = new string[0];
        public string[] Descs = new string[0];
        public string[] Tags = new string[0];
        public Action<int> OpenModule;
        public Action<int> QuickAction;      // 运维工具：0 一键体检 / 1 任务中心 / 2 操作审计 / 3 配置导入导出
        public string Filter = "";

        // 搜索去抖：连续输入时合并重排，避免每敲一个字都重算卡片 + 整页重绘
        System.Windows.Forms.Timer _filterTimer;
        // 记录上一次重排时的客户区尺寸：尺寸变了就先重排再画，避免卡片/文字用旧坐标
        int _layoutW = -1;
        int _layoutH = -1;
        // 本次绘制的滚动偏移（负值）。TextRenderer 走 GDI，不跟随 Graphics 的平移，
        // 滚动后必须手动补上这个偏移，否则卡片移动而文字留在原地或被裁掉。
        int _oy;

        void Txt(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags fl)
        {
            TextRenderer.DrawText(g, s, f, new Rectangle(r.X, r.Y + _oy, r.Width, r.Height), c, fl);
        }

        const int Pad = 22;
        const int Gap = 14;
        const int CardH = 104;
        const string FavName = "收藏模块.txt";

        // 首页底部「运维工具」四块快捷入口
        static readonly string[] QuickNames = { "一键体检", "任务中心", "操作审计", "配置导入导出" };
        static readonly string[] QuickDescs = {
            "共享 / 打印 / USB / 网络 / 日志 串行自检",
            "长任务进度与历史记录",
            "删除等高风险操作留痕与导出",
            "收藏 / 白名单 / hosts 方案打包"
        };
        static readonly int[] QuickIcons = { 6, 12, 5, 0 };

        string favFile;
        List<int> fav = new List<int>();
        bool favOnly;
        int hoverCard = -1, hoverStar = -1;
        int hoverSeg = -1;
        int hoverQuick = -1;

        public string[] Groups = new string[0];
        public int[][] GroupMods = new int[0][];
        Rectangle[] secRects = new Rectangle[0];
        string[] secTexts = new string[0];

        Rectangle heroRect, segAll, segFav;
        int[] shown = new int[0];
        Rectangle[] cards = new Rectangle[0];
        Rectangle[] quick = new Rectangle[0];
        int contentH;

        public HomePage()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Pal.Bg;
            AutoScroll = true;
            TabStop = false;
        }

        public void Init(string[] titles, string[] descs, string[] tags, string favFile, string[] groups, int[][] groupMods)
        {
            Titles = titles;
            Descs = descs;
            Tags = tags;
            Groups = groups;
            GroupMods = groupMods;
            this.favFile = favFile;
            LoadFav();
            Relayout();
        }

        void LoadFav()
        {
            try
            {
                if (favFile == null || !File.Exists(favFile)) return;
                string s = File.ReadAllText(favFile);
                string[] parts = s.Split(new char[] { ',', '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    int n;
                    if (int.TryParse(parts[i], out n) && n >= 0 && n < Titles.Length && !fav.Contains(n)) fav.Add(n);
                }
            }
            catch { }
        }

        void SaveFav()
        {
            try
            {
                if (favFile == null) return;
                string d = Path.GetDirectoryName(favFile);
                if (!string.IsNullOrEmpty(d) && !Directory.Exists(d)) Directory.CreateDirectory(d);
                List<string> parts = new List<string>();
                for (int i = 0; i < fav.Count; i++) parts.Add(fav[i].ToString());
                File.WriteAllText(favFile, string.Join(",", parts.ToArray()), new System.Text.UTF8Encoding(true));
            }
            catch { }
        }

        public void SetFilter(string s)
        {
            string f = (s == null) ? "" : s.Trim();
            if (f == Filter) return;
            Filter = f;
            if (_filterTimer == null)
            {
                _filterTimer = new System.Windows.Forms.Timer();
                _filterTimer.Interval = 130;
                _filterTimer.Tick += delegate
                {
                    _filterTimer.Stop();
                    Relayout();
                    Invalidate();
                };
            }
            _filterTimer.Stop();
            _filterTimer.Start();
        }

        public void SetFavoritesOnly(bool on)
        {
            if (favOnly == on) return;
            favOnly = on;
            Relayout();
            Invalidate();
        }

        // 依据当前过滤条件重算卡片矩形（内容坐标，不含滚动偏移）
        void Relayout()
        {
            int avail = ClientSize.Width - Pad * 2;
            if (avail < 200) avail = 200;
            Rebuild(avail);
            int need = contentH + Pad;
            bool needV = need > ClientSize.Height;
            if (needV)
            {
                avail -= SystemInformation.VerticalScrollBarWidth;
                Rebuild(avail);
                need = contentH + Pad;
            }
            AutoScrollMinSize = new Size(0, needV ? need : 0);
            _layoutW = ClientSize.Width;
            _layoutH = ClientSize.Height;
        }

        void Rebuild(int avail)
        {
            heroRect = new Rectangle(Pad, Pad, avail, 112);

            int segY = heroRect.Bottom + 18;
            segAll = new Rectangle(Pad + Math.Max(0, (avail - 232) / 2), segY, 112, 32);
            segFav = new Rectangle(segAll.Right + 8, segY, 112, 32);

            int secY = segAll.Bottom + 22;
            int cols = Math.Max(2, Math.Min(6, (avail + Gap) / (236 + Gap)));
            int cw = (avail - (cols - 1) * Gap) / cols;

            List<int> order = new List<int>();
            List<Rectangle> rects = new List<Rectangle>();
            List<Rectangle> secs = new List<Rectangle>();
            List<string> names = new List<string>();

            bool flat = favOnly || Filter.Length > 0 || Groups.Length == 0;
            int y = secY;

            if (flat)
            {
                for (int i = 0; i < Titles.Length; i++)
                {
                    if (favOnly && !fav.Contains(i)) continue;
                    if (Filter.Length > 0 && !Match(i)) continue;
                    order.Add(i);
                }
                if (order.Count > 0)
                {
                    names.Add((favOnly ? "收藏" : (Filter.Length > 0 ? "搜索结果" : "全部模块")) + " · " + order.Count + " 个模块");
                    secs.Add(new Rectangle(Pad + 2, y, avail - 4, 22));
                    y += 28;
                    for (int k = 0; k < order.Count; k++)
                    {
                        int r = k / cols, c = k % cols;
                        rects.Add(new Rectangle(Pad + c * (cw + Gap), y + r * (CardH + Gap), cw, CardH));
                    }
                    y += ((order.Count - 1) / cols) * (CardH + Gap) + CardH;
                }
            }
            else
            {
                for (int g = 0; g < Groups.Length && g < GroupMods.Length; g++)
                {
                    List<int> mem = new List<int>();
                    for (int i = 0; i < GroupMods[g].Length; i++)
                    {
                        int mi = GroupMods[g][i];
                        if (mi < 0 || mi >= Titles.Length) continue;
                        if (favOnly && !fav.Contains(mi)) continue;
                        if (Filter.Length > 0 && !Match(mi)) continue;
                        mem.Add(mi);
                    }
                    if (mem.Count == 0) continue;
                    names.Add(Groups[g] + " · " + mem.Count + " 个模块");
                    secs.Add(new Rectangle(Pad + 2, y, avail - 4, 22));
                    y += 28;
                    for (int k = 0; k < mem.Count; k++)
                    {
                        int r = k / cols, c = k % cols;
                        rects.Add(new Rectangle(Pad + c * (cw + Gap), y + r * (CardH + Gap), cw, CardH));
                        order.Add(mem[k]);
                    }
                    y += ((mem.Count - 1) / cols) * (CardH + Gap) + CardH + 10;
                }
            }

            shown = order.ToArray();
            cards = rects.ToArray();
            secRects = secs.ToArray();
            secTexts = names.ToArray();
            contentH = (shown.Length == 0) ? secY + 34 : y;

            // 运维工具：卡片网格下方一排四块快捷入口
            int qy = contentH + 26;
            int qw = (avail - Gap * 3) / 4;
            if (qw < 120) qw = 120;
            quick = new Rectangle[4];
            for (int i = 0; i < 4; i++)
                quick[i] = new Rectangle(Pad + i * (qw + Gap), qy, qw, 62);
            contentH = qy + 62;
        }

        bool Match(int i)
        {
            string f = Filter.ToLower();
            if (Titles[i].ToLower().Contains(f)) return true;
            if (i < Descs.Length && Descs[i].ToLower().Contains(f)) return true;
            if (i < Tags.Length && Tags[i].ToLower().Contains(f)) return true;
            return false;
        }

        Point ToContent(Point p)
        {
            return new Point(p.X, p.Y - AutoScrollPosition.Y);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Relayout();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point p = ToContent(e.Location);
            int hc = -1, hs = -1, hseg = -1;
            for (int k = 0; k < cards.Length; k++)
            {
                if (!cards[k].Contains(p)) continue;
                hc = shown[k];
                if (StarRect(cards[k]).Contains(p)) hs = shown[k];
            }
            if (segAll.Contains(p)) hseg = 0;
            else if (segFav.Contains(p)) hseg = 1;

            int hq = -1;
            for (int k = 0; k < quick.Length; k++)
                if (quick[k].Contains(p)) hq = k;

            if (hc != hoverCard || hs != hoverStar || hseg != hoverSeg || hq != hoverQuick)
            {
                hoverCard = hc;
                hoverStar = hs;
                hoverSeg = hseg;
                hoverQuick = hq;
                Cursor = (hc >= 0 || hseg >= 0 || hq >= 0) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hoverCard != -1 || hoverSeg != -1 || hoverQuick != -1)
            {
                hoverCard = -1;
                hoverStar = -1;
                hoverSeg = -1;
                hoverQuick = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Point p = ToContent(e.Location);
            if (e.Button == MouseButtons.Left)
            {
                if (segAll.Contains(p)) { SetFavoritesOnly(false); return; }
                if (segFav.Contains(p)) { SetFavoritesOnly(true); return; }

                for (int k = 0; k < quick.Length; k++)
                {
                    if (!quick[k].Contains(p)) continue;
                    if (QuickAction != null) QuickAction(k);
                    return;
                }

                for (int k = 0; k < cards.Length; k++)
                {
                    if (!cards[k].Contains(p)) continue;
                    if (StarRect(cards[k]).Contains(p)) { ToggleFav(shown[k]); return; }
                    if (OpenModule != null) OpenModule(shown[k]);
                    return;
                }
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int max = Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height);
            if (max <= 0) return;
            int cur = -AutoScrollPosition.Y;
            int next = cur - e.Delta;
            if (next < 0) next = 0;
            if (next > max) next = max;
            AutoScrollPosition = new Point(0, next);
            Invalidate();
        }

        void ToggleFav(int idx)
        {
            if (fav.Contains(idx)) fav.Remove(idx);
            else fav.Add(idx);
            SaveFav();
            Relayout();
            Invalidate();
        }

        static Rectangle StarRect(Rectangle card)
        {
            return new Rectangle(card.Right - 30, card.Y + 12, 18, 18);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Pal.Bg);
            if (Width < 160 || Height < 80) return;

            if (cards.Length == 0 && shown.Length == 0) Relayout();
            // 窗口尺寸与上次重排时不一致（最大化、托盘启动等）：先按当前尺寸重排，否则文字会画到旧坐标上
            else if (_layoutW != ClientSize.Width || _layoutH != ClientSize.Height) Relayout();

            g.TranslateTransform(0, AutoScrollPosition.Y);
            _oy = AutoScrollPosition.Y;

            DrawHero(g);
            DrawSegments(g);

            int secY = segAll.Bottom + 22;
            string headHint = "点击卡片进入模块 · 星标收藏 · Ctrl+1~9 快速切换";
            using (Font hf = Pal.FontUI(10F, FontStyle.Bold))
            using (Font sf = Pal.FontUI(8.25F, FontStyle.Regular))
            {
                for (int s = 0; s < secRects.Length; s++)
                {
                    Rectangle sr = secRects[s];
                    int hw = TextRenderer.MeasureText(g, secTexts[s], hf, Size.Empty, TextFormatFlags.NoPrefix).Width;
                    Txt(g, secTexts[s], hf, new Rectangle(sr.X, sr.Y, hw + 4, sr.Height), Pal.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                    int rightEnd = Math.Max(Pad, Width - Pad - 2);
                    int hintW = TextRenderer.MeasureText(g, headHint, sf, Size.Empty, TextFormatFlags.NoPrefix).Width;
                    int hintX = sr.X + hw + 16;
                    if (s == 0 && rightEnd - hintX >= hintW)
                        Txt(g, headHint, sf,
                            new Rectangle(hintX, sr.Y, rightEnd - hintX, sr.Height), Pal.Sub,
                            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }

            for (int k = 0; k < cards.Length; k++) DrawCard(g, cards[k], shown[k]);

            DrawQuicks(g);

            if (shown.Length == 0)
            {
                using (Font ef = Pal.FontUI(9.5F, FontStyle.Regular))
                    Txt(g, (favOnly ? "还没有收藏的模块，点卡片右上角的星标收藏。" : "没有匹配的模块，换个关键词试试。"),
                        ef, new Rectangle(Pad, secY + 40, Math.Max(60, Width - Pad * 2), 40), Pal.Sub,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
            }
            g.TranslateTransform(0, -AutoScrollPosition.Y);
        }

        void DrawHero(Graphics g)
        {
            Rectangle r = heroRect;
            if (r.Width < 100) return;
            using (GraphicsPath p = Gfx.Round(r, 14))
            {
                Color h1 = Pal.IsDark ? Color.FromArgb(43, 37, 28) : Color.FromArgb(253, 247, 235);
                Color h2 = Pal.IsDark ? Color.FromArgb(28, 36, 35) : Color.FromArgb(237, 246, 244);
                using (LinearGradientBrush lb = new LinearGradientBrush(r, h1, h2, 20f))
                    g.FillPath(lb, p);
                using (Pen pen = new Pen(Pal.Line)) g.DrawPath(pen, p);
            }
            Region old = g.Clip;
            try
            {
                using (GraphicsPath p = Gfx.Round(r, 14)) g.SetClip(p, CombineMode.Intersect);
                Gfx.Glow(g, new Rectangle(r.Right - 320, r.Y - 60, 380, 260), Color.FromArgb(58, 240, 176, 60));
                Gfx.Glow(g, new Rectangle(r.Right - 120, r.Bottom - 110, 260, 200), Color.FromArgb(46, 40, 170, 160));
            }
            catch { }
            g.Clip = old;

            using (Font tf = Pal.FontUI(21F, FontStyle.Bold))
                Txt(g, "运维总管", tf, new Rectangle(r.X + 26, r.Y + 20, 320, 38), Pal.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            using (Font sf = Pal.FontUI(9.5F, FontStyle.Regular))
                Txt(g, "OpsMaster · 十四合一桌面运维工具箱", sf,
                    new Rectangle(r.X + 27, r.Y + 60, 420, 20), Pal.Sub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            using (Font sf = Pal.FontUI(8.25F, FontStyle.Regular))
                Txt(g, "网络与共享 · 设备与外设 · 系统维护 · 数据与备份 · 智能服务　｜　共享管家 · 智能问答 · 扫描搭档 · 打印雷达 · USB 值守 · 网络管家 · 日志哨兵 · 系统修复 · 驱动备份 · 注册表管理 · 目录管家 · 运行库医生 · 重装方案 · 服务医生", sf,
                    new Rectangle(r.X + 27, r.Y + 82, Math.Max(80, r.Width - 300), 18), Pal.Sub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            // 右侧版本 / 权限胶囊（管理员权限用绿色高光渲染）
            bool admin = Sys.IsAdmin;
            string[] chips = new string[] { "v10.8", admin ? "管理员权限" : "普通权限" };
            int right = r.Right - 22;
            for (int i = chips.Length - 1; i >= 0; i--)
            {
                using (Font cf = Pal.FontUI(8.25F, FontStyle.Bold))
                {
                    int textW = TextRenderer.MeasureText(chips[i], cf, Size.Empty, TextFormatFlags.NoPrefix).Width;
                    bool green = (i == 1 && admin);
                    int dot = green ? 12 : 0;
                    Rectangle cr = new Rectangle(right - (textW + 22 + dot), r.Y + 22, textW + 22 + dot, 24);

                    if (green)
                    {
                        // 淡绿底 + 绿边 + 左上柔光，表示当前已是管理员
                        using (GraphicsPath p = Gfx.Round(cr, 12))
                        using (LinearGradientBrush lb = new LinearGradientBrush(
                            new Rectangle(cr.X, cr.Y - 1, cr.Width, cr.Height + 2),
                            Color.FromArgb(245, 255, 251), Color.FromArgb(222, 243, 233), 90f))
                            g.FillPath(lb, p);
                        using (GraphicsPath p = Gfx.Round(cr, 12))
                        using (Pen pen = new Pen(Color.FromArgb(150, 209, 181), 1f))
                            g.DrawPath(pen, p);
                        using (SolidBrush b = new SolidBrush(Pal.Ok))
                            g.FillEllipse(b, cr.X + 9, cr.Y + 9, 6, 6);
                        Txt(g, chips[i], cf, new Rectangle(cr.X + dot, cr.Y, cr.Width - dot, cr.Height),
                            Color.FromArgb(18, 132, 96),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                    else
                    {
                        using (GraphicsPath p = Gfx.Round(cr, 12))
                        using (SolidBrush b = new SolidBrush(Color.FromArgb(238, 255, 255, 255)))
                            g.FillPath(b, p);
                        using (GraphicsPath p = Gfx.Round(cr, 12))
                        using (Pen pen = new Pen(Color.FromArgb(232, 224, 208)))
                            g.DrawPath(pen, p);
                        Txt(g, chips[i], cf, cr, i == 0 ? Pal.PrimaryDeep : Color.FromArgb(96, 100, 110),
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                    right = cr.X - 8;
                }
            }
        }

        void DrawQuicks(Graphics g)
        {
            if (quick.Length < 4) return;

            int ty = quick[0].Y - 26;
            using (Font hf = Pal.FontUI(10F, FontStyle.Bold))
            using (Font sf = Pal.FontUI(8.25F, FontStyle.Regular))
            {
                Txt(g, "运维工具", hf, new Rectangle(Pad + 2, ty, 200, 22), Pal.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                // 同首页分节标题：右侧提示仅在剩余宽度足够时绘制，避免窄窗口下文字互相压盖
                int hw = TextRenderer.MeasureText(g, "运维工具", hf, Size.Empty, TextFormatFlags.NoPrefix).Width;
                int rightEnd = Math.Max(Pad, Width - Pad - 2);
                int hintX = Pad + 2 + hw + 16;
                string hint = "体检 · 任务 · 审计 · 配置包";
                int hintW = TextRenderer.MeasureText(g, hint, sf, Size.Empty, TextFormatFlags.NoPrefix).Width;
                if (rightEnd - hintX >= hintW)
                    Txt(g, hint, sf, new Rectangle(hintX, ty, rightEnd - hintX, 22), Pal.Sub,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            Color tint = Color.FromArgb(140, 146, 158);
            for (int i = 0; i < 4; i++)
            {
                Rectangle r = quick[i];
                bool hov = hoverQuick == i;

                using (GraphicsPath p = Gfx.Round(r, 10))
                using (SolidBrush b = new SolidBrush(hov ? Pal.Hover : Pal.Card))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(r, 10))
                using (Pen pen = new Pen(hov ? Color.FromArgb(170, Pal.Primary) : Pal.Line))
                    g.DrawPath(pen, p);

                Rectangle ib = new Rectangle(r.X + 13, r.Y + 15, 32, 32);
                using (GraphicsPath p = Gfx.Round(ib, 8))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(26, Pal.Primary)))
                    g.FillPath(b, p);
                Icons.Draw(g, QuickIcons[i], new Rectangle(ib.X + 6, ib.Y + 6, 20, 20),
                    hov ? Pal.PrimaryDeep : Pal.Primary, 1.5f);

                using (Font tf = Pal.FontUI(9.75F, FontStyle.Bold))
                    Txt(g, QuickNames[i], tf,
                        new Rectangle(r.X + 54, r.Y + 11, r.Width - 64, 20), Pal.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                using (Font df = Pal.FontUI(8F, FontStyle.Regular))
                    Txt(g, QuickDescs[i], df,
                        new Rectangle(r.X + 54, r.Y + 31, r.Width - 64, 20), tint,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }

        void DrawSegments(Graphics g)
        {
            DrawSeg(g, segAll, "全部模块", false, hoverSeg == 0);
            DrawSeg(g, segFav, "收藏", true, hoverSeg == 1);
        }

        void DrawSeg(Graphics g, Rectangle r, string text, bool star, bool hot)
        {
            bool on = favOnly == star;
            using (GraphicsPath p = Gfx.Round(r, 16))
            {
                if (on)
                {
                    using (LinearGradientBrush lb = new LinearGradientBrush(
                        new Rectangle(r.X, r.Y - 1, r.Width, r.Height + 2), Pal.PrimaryLight, Pal.Primary, 90f))
                        g.FillPath(lb, p);
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(hot ? Pal.Hover : Pal.Card))
                        g.FillPath(b, p);
                    using (Pen pen = new Pen(Pal.Line)) g.DrawPath(pen, p);
                }
            }
            Color fg = on ? Color.White : Pal.Text;
            if (star) Icons.Star(g, new Rectangle(r.X + 22, r.Y + 9, 14, 14), on ? Color.White : Pal.Sub, on);
            else Icons.Draw(g, Icons.Home, new Rectangle(r.X + 22, r.Y + 9, 14, 14), fg, 1.5f);
            using (Font f = Pal.FontUI(9F, FontStyle.Bold))
                Txt(g, text, f, new Rectangle(r.X + 40, r.Y, r.Width - 46, r.Height), fg,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        void DrawCard(Graphics g, Rectangle r, int idx)
        {
            bool hov = hoverCard == idx;
            Color tint = idx < Pal.ModColors.Length ? Pal.ModColors[idx] : Pal.Primary;

            // 极淡落影，让白卡片从浅灰底上浮起来
            for (int i = 3; i >= 1; i--)
            {
                Rectangle rs = new Rectangle(r.X, r.Bottom - 1, r.Width, i * 2);
                using (GraphicsPath p = Gfx.Round(rs, 8))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(9, 20, 26, 40)))
                    g.FillPath(b, p);
            }

            using (GraphicsPath p = Gfx.Round(r, 10))
            using (SolidBrush b = new SolidBrush(hov ? Pal.Hover : Pal.Card))
                g.FillPath(b, p);
            using (GraphicsPath p = Gfx.Round(r, 10))
            using (Pen pen = new Pen(hov ? Color.FromArgb(160, tint) : Pal.Line))
                g.DrawPath(pen, p);

            // 图标：彩色圆角小方块 + 线条图标
            Rectangle ib = new Rectangle(r.X + 15, r.Y + 15, 34, 34);
            using (GraphicsPath p = Gfx.Round(ib, 9))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(30, tint)))
                g.FillPath(b, p);
            Icons.Draw(g, Icons.ForModule(idx), new Rectangle(ib.X + 7, ib.Y + 7, 20, 20), tint, 1.55f);

            using (Font tf = Pal.FontUI(10F, FontStyle.Bold))
                Txt(g, Titles[idx], tf, new Rectangle(r.X + 58, r.Y + 14, r.Width - 92, 20), Pal.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            using (Font df = Pal.FontUI(8.25F, FontStyle.Regular))
                Txt(g, idx < Descs.Length ? Descs[idx] : "", df,
                    new Rectangle(r.X + 58, r.Y + 36, Math.Max(40, r.Width - 74), 38), Pal.Sub,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            // 收藏星标
            bool isFav = fav.Contains(idx);
            Rectangle sr = StarRect(r);
            if (isFav || hoverStar == idx)
                Icons.Star(g, sr, isFav ? Pal.Star : Pal.Sub, isFav);
            else
                Icons.Star(g, sr, Color.FromArgb(150, 132, 138, 148), false);
        }
    }
}