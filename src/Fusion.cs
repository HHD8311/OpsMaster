// ============================================================
//  运维总管 OpsMaster v11.2  十六个模块：共享管家 / 智能问答 / 扫描搭档 / 打印雷达 / USB 值守 / 网络管家 / 日志哨兵 / 系统修复 / 驱动备份 / 注册表管理 / 目录管家 / 运行库医生 / 重装方案 / 服务医生 / 磁盘清理 / 电源管理
//  UI：工具箱风格（对照图一 / 图二）
//      · 左侧导航（v10.0 改为三级菜单：一级分类 → 二级模块 → 模块内页签），浅灰底 + 右侧发丝线
//      · 顶部白色工具栏（当前位置 / 搜索框 / 窗口按钮）
//      · 内容区纯浅灰底，首页是「大标题 + 分段胶囊 + 按分类分段的模块卡片网格」，模块页沿用白卡片
//      · 强调色：琥珀金黄 #E8A33D，卡片白底 + 1px 浅灰边 + 10px 小圆角 + 极淡阴影
// ============================================================
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// 版本资源：让 exe 的「属性 → 详细信息」里也显示 10.7（文件名同样是 运维总管 OpsMaster v10.7.exe）
[assembly: AssemblyTitle("运维总管 OpsMaster")]
[assembly: AssemblyProduct("运维总管 OpsMaster")]
[assembly: AssemblyDescription("OpsMaster 十六合一运维工具箱：共享管家 · 智能问答 · 扫描搭档 · 打印雷达 · USB 值守 · 网络管家 · 日志哨兵 · 系统修复 · 驱动备份 · 注册表管理 · 目录管家 · 运行库医生 · 重装方案 · 服务医生 · 磁盘清理 · 电源管理")]
[assembly: AssemblyCompany("运维总管")]
[assembly: AssemblyVersion("11.2.0.0")]
[assembly: AssemblyFileVersion("11.2.0.0")]
[assembly: AssemblyInformationalVersion("11.2")]

namespace Fusion
{
    // ── 统一调色板（十个模块都引用这里）──
    //    取色思路（对照图一 / 图二）：浅灰白底 + 纯白卡片 + 琥珀金黄强调 + 近黑文字
    public static class Pal
    {
        // v6.8：调色板改为可切换（浅色 / 深色）。切换时整体重建界面，所有自绘代码都读这里的字段。
        public static bool IsDark = false;

        // 底色 / 卡片
        public static Color Bg;
        public static Color BgDeep;
        public static Color Card;
        public static Color Card2;
        public static Color CardAlt;
        public static Color Input;
        // 线条
        public static Color Line;
        public static Color LineSoft;
        // 文字
        public static Color Text;
        public static Color Sub;
        // 主色（琥珀金黄，唯一的强调色）
        public static Color Primary;
        public static Color PrimaryDeep;
        public static Color PrimaryLight;
        public static Color Violet;
        public static Color Accent;
        public static Color Sel;
        public static Color Hover;
        // 模块色（统一成同一枚琥珀，不按模块分色）
        public static Color Mod1;
        public static Color Mod2;
        public static Color Mod3;
        // 状态色
        public static Color Ok;
        public static Color Warn;
        public static Color Danger;
        public static Color DangerSoft;
        public static Color DangerLine;
        public static Color DangerText;
        // 派生（各模块沿用同一组名字）
        public static Color Btn;
        public static Color Header;
        public static Color RowAlt;
        public static Color RowSel;
        public static Color Dark;
        public static Color DarkText;
        public static Color Lime;
        // 信息条（模块顶部淡金横幅）
        public static Color Info;
        public static Color InfoLine;
        // 外壳：左侧图标栏 / 顶部工具栏 / 卡片描边
        public static Color Rail;
        public static Color RailHover;
        public static Color Star;
        // 兼容旧名字（仍被个别模块引用）
        public static Color SideText;
        public static Color SideSub;

        static Pal() { ApplyLight(); }

        public static void ApplyLight()
        {
            IsDark = false;
            Bg = Color.FromArgb(245, 246, 248);        // #F5F6F8 页面浅灰底
            BgDeep = Color.FromArgb(237, 239, 243);
            Card = Color.FromArgb(255, 255, 255);      // 纯白卡片
            Card2 = Color.FromArgb(252, 252, 253);
            CardAlt = Color.FromArgb(247, 248, 250);   // 表头 / 斑马纹
            Input = Color.FromArgb(255, 255, 255);
            Line = Color.FromArgb(229, 231, 236);      // #E5E7EC
            LineSoft = Color.FromArgb(240, 241, 244);
            Text = Color.FromArgb(24, 26, 32);         // #181A20
            Sub = Color.FromArgb(128, 132, 142);       // #80848E
            Primary = Color.FromArgb(232, 163, 61);    // #E8A33D
            PrimaryDeep = Color.FromArgb(198, 131, 32);
            PrimaryLight = Color.FromArgb(243, 190, 105);
            Violet = Color.FromArgb(232, 163, 61);
            Accent = Color.FromArgb(232, 163, 61);
            Sel = Color.FromArgb(253, 244, 228);       // #FDF4E4 选中淡金
            Hover = Color.FromArgb(246, 247, 249);
            Mod1 = Color.FromArgb(232, 163, 61);
            Mod2 = Color.FromArgb(232, 163, 61);
            Mod3 = Color.FromArgb(232, 163, 61);
            Ok = Color.FromArgb(22, 150, 110);
            Warn = Color.FromArgb(211, 138, 26);
            Danger = Color.FromArgb(211, 75, 75);
            DangerSoft = Color.FromArgb(253, 243, 243);
            DangerLine = Color.FromArgb(240, 205, 205);
            DangerText = Color.FromArgb(178, 52, 52);
            Btn = Color.FromArgb(255, 255, 255);
            Header = Color.FromArgb(250, 250, 251);
            RowAlt = Color.FromArgb(250, 251, 252);
            RowSel = Color.FromArgb(253, 244, 228);
            Dark = Color.FromArgb(247, 248, 250);
            DarkText = Color.FromArgb(90, 94, 104);
            Lime = Color.FromArgb(232, 163, 61);
            Info = Color.FromArgb(252, 248, 240);
            InfoLine = Color.FromArgb(240, 228, 206);
            Rail = Color.FromArgb(246, 247, 249);
            RailHover = Color.FromArgb(236, 238, 242);
            Star = Color.FromArgb(240, 176, 60);
            SideText = Color.FromArgb(40, 44, 52);
            SideSub = Color.FromArgb(128, 132, 142);
        }

        // 深色调色板：底色压暗、文字提亮，琥珀金主色保持品牌一致
        public static void ApplyDark()
        {
            IsDark = true;
            Bg = Color.FromArgb(22, 24, 29);           // #16181D 页面底
            BgDeep = Color.FromArgb(17, 19, 24);
            Card = Color.FromArgb(30, 33, 40);         // #1E2128 卡片
            Card2 = Color.FromArgb(36, 39, 47);
            CardAlt = Color.FromArgb(36, 39, 47);
            Input = Color.FromArgb(35, 38, 46);
            Line = Color.FromArgb(46, 50, 59);         // #2E323B
            LineSoft = Color.FromArgb(38, 42, 50);
            Text = Color.FromArgb(232, 234, 240);      // #E8EAF0
            Sub = Color.FromArgb(154, 160, 172);       // #9AA0AC
            Primary = Color.FromArgb(232, 163, 61);    // 主色不变
            PrimaryDeep = Color.FromArgb(240, 183, 91);
            PrimaryLight = Color.FromArgb(246, 200, 125);
            Violet = Color.FromArgb(232, 163, 61);
            Accent = Color.FromArgb(232, 163, 61);
            Sel = Color.FromArgb(58, 50, 38);          // 选中淡金（深底版）
            Hover = Color.FromArgb(42, 46, 55);
            Mod1 = Color.FromArgb(232, 163, 61);
            Mod2 = Color.FromArgb(232, 163, 61);
            Mod3 = Color.FromArgb(232, 163, 61);
            Ok = Color.FromArgb(63, 191, 143);
            Warn = Color.FromArgb(224, 169, 74);
            Danger = Color.FromArgb(228, 112, 112);
            DangerSoft = Color.FromArgb(58, 38, 38);
            DangerLine = Color.FromArgb(90, 54, 54);
            DangerText = Color.FromArgb(240, 138, 138);
            Btn = Color.FromArgb(38, 42, 51);
            Header = Color.FromArgb(36, 40, 48);
            RowAlt = Color.FromArgb(34, 37, 44);
            RowSel = Color.FromArgb(58, 50, 38);
            Dark = Color.FromArgb(36, 39, 47);
            DarkText = Color.FromArgb(185, 191, 203);
            Lime = Color.FromArgb(232, 163, 61);
            Info = Color.FromArgb(38, 35, 32);
            InfoLine = Color.FromArgb(59, 52, 39);
            Rail = Color.FromArgb(26, 29, 35);
            RailHover = Color.FromArgb(38, 42, 50);
            Star = Color.FromArgb(240, 176, 60);
            SideText = Color.FromArgb(221, 225, 233);
            SideSub = Color.FromArgb(154, 160, 172);
        }

        public static void Apply(bool dark)
        {
            if (dark) ApplyDark(); else ApplyLight();
        }

        // 模块图标色（卡片 / 图标栏用的彩色小图标，对照图一的彩色图标）
        public static readonly Color[] ModColors = new Color[] {
            Color.FromArgb(59, 130, 246),   // 0 共享管家  蓝
            Color.FromArgb(124, 168, 45),   // 1 智能问答  橄榄绿
            Color.FromArgb(139, 92, 246),   // 2 扫描搭档  紫
            Color.FromArgb(240, 158, 45),   // 3 打印雷达  橙
            Color.FromArgb(16, 168, 132),   // 4 USB 值守  绿
            Color.FromArgb(14, 145, 216),   // 5 网络管家  天蓝
            Color.FromArgb(226, 86, 86),    // 6 日志哨兵  红
            Color.FromArgb(99, 102, 241),   // 7 系统修复  靛
            Color.FromArgb(20, 165, 160),   // 8 驱动备份  青
            Color.FromArgb(219, 76, 152),   // 9 注册表    玫红
            Color.FromArgb(217, 137, 66),   // 10 目录管家 琥珀棕
            Color.FromArgb(120, 113, 210),  // 11 运行库医生 紫罗兰
            Color.FromArgb(79, 124, 255)    // 12 重装方案  钢蓝
        };

        public static Font FontUI(float size, FontStyle st)
        {
            return new Font("Microsoft YaHei UI", size, st);
        }
    }

    // ── 绘图基础 ──
    static class Gfx
    {
        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (r.Width <= 0 || r.Height <= 0)
            {
                p.AddRectangle(new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height)));
                return p;
            }
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d < 2) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Glow(Graphics g, Rectangle r, Color c)
        {
            if (r.Width < 8 || r.Height < 8) return;
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(r);
                using (PathGradientBrush pb = new PathGradientBrush(gp))
                {
                    pb.CenterColor = c;
                    pb.SurroundColors = new Color[] { Color.FromArgb(0, c) };
                    g.FillPath(pb, gp);
                }
            }
        }

        public static int Lum(Color c) { return (int)(0.299 * c.R + 0.587 * c.G + 0.114 * c.B); }

        // 柔和落影（在矩形内侧往下叠几层，不越界）
        public static void Shadow(Graphics g, Rectangle r, int radius, int depth, int alpha)
        {
            for (int i = depth; i >= 1; i--)
            {
                Rectangle rs = new Rectangle(r.X + i, r.Y + i + 1, r.Width - i * 2, r.Height - i * 2);
                if (rs.Width <= 6 || rs.Height <= 6) continue;
                using (GraphicsPath p = Round(rs, Math.Max(2, radius - i)))
                using (Pen pen = new Pen(Color.FromArgb(Math.Max(2, alpha - i * 2), 18, 58, 50), 2.2f))
                    g.DrawPath(pen, p);
            }
        }

        // 浮起感落影：从外圈向内叠加，越靠近物体越深（毛玻璃卡片的「阴影层次」）
        public static void Drop(Graphics g, Rectangle r, int radius, int depth, int alpha)
        {
            for (int i = depth; i >= 1; i--)
            {
                Rectangle rs = new Rectangle(r.X - i, r.Y - i + Math.Max(1, i / 2), r.Width + i * 2, r.Height + i * 2);
                if (rs.Width <= 4 || rs.Height <= 4) continue;
                int a = (int)(alpha * (1.0 - (double)i / (depth + 1)));
                if (a <= 0) continue;
                using (GraphicsPath p = Round(rs, radius + i))
                using (Pen pen = new Pen(Color.FromArgb(a, 20, 56, 48), 2f))
                    g.DrawPath(pen, p);
            }
        }
    }

    // ── 壁纸底座 + 毛玻璃模糊底 ──
    //    青绿渐变壁纸（柔光团 + 砂砾颗粒）只渲染一次；
    //    再降采样→放大得到一张「模糊壁纸」，所有毛玻璃面板都从这张图上取底，
    //    这样既真实又便宜（每块玻璃只需一次 DrawImage），不会拖慢界面。
    static class Wall
    {
        static Bitmap full;
        static Bitmap blur;
        static Size cached;
        static Bitmap noise;
        static readonly Random rnd = new Random(20261216);

        public static Bitmap Blur { get { return blur; } }
        public static int W { get { return blur == null ? 0 : blur.Width; } }
        public static int H { get { return blur == null ? 0 : blur.Height; } }

        static Bitmap Noise()
        {
            if (noise != null) return noise;
            Bitmap bmp = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
            for (int y = 0; y < 96; y++)
                for (int x = 0; x < 96; x++)
                {
                    int a = rnd.Next(0, 12);
                    if (a == 0) continue;
                    bmp.SetPixel(x, y, Color.FromArgb(a, 44, 72, 62));
                }
            noise = bmp;
            return noise;
        }

        public static void Prepare(Size s)
        {
            if (s.Width < 60 || s.Height < 60) return;
            if (cached == s && full != null && blur != null) return;
            try
            {
                Bitmap bmp = new Bitmap(s.Width, s.Height, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Rectangle r = new Rectangle(0, 0, s.Width, s.Height);
                    using (LinearGradientBrush lb = new LinearGradientBrush(r,
                        Color.FromArgb(204, 237, 221), Color.FromArgb(72, 140, 121), 56f))
                        g.FillRectangle(lb, r);

                    // 四角压暗做暗角，中间亮：玻璃才有体积（整体亮度比深色版高一档，浅色侧栏才干净）
                    Gfx.Glow(g, new Rectangle(-r.Width / 3, -r.Height / 3, r.Width, r.Height),
                        Color.FromArgb(74, 8, 44, 36));
                    Gfx.Glow(g, new Rectangle(r.Width * 2 / 3, -r.Height / 3, r.Width, r.Height),
                        Color.FromArgb(68, 8, 44, 36));
                    Gfx.Glow(g, new Rectangle(-r.Width / 3, r.Height * 2 / 3, r.Width, r.Height),
                        Color.FromArgb(76, 6, 36, 30));

                    // 侧栏后面补一层薄荷亮光：浅色玻璃侧栏压在亮底上才有「透亮」感
                    Gfx.Glow(g, new Rectangle(-s.Width / 8, -s.Height / 5, s.Width / 3, s.Height),
                        Color.FromArgb(120, 236, 252, 242));
                    // 顶栏后面一条亮带（顶栏是白玻璃、深字，需要亮底）
                    Gfx.Glow(g, new Rectangle(s.Width / 5, -s.Height / 8, s.Width / 2, s.Height / 5),
                        Color.FromArgb(150, 250, 247, 234));
                    // 中部薄荷光 + 右下深青，让玻璃上的明暗有方向
                    Gfx.Glow(g, new Rectangle(s.Width / 3, s.Height / 4, s.Width / 2, s.Height / 2),
                        Color.FromArgb(95, 120, 220, 190));
                    Gfx.Glow(g, new Rectangle(s.Width / 2, s.Height / 2, s.Width, s.Height),
                        Color.FromArgb(92, 12, 58, 47));

                    // 散景光点：模糊后会变成一颗颗柔光斑，这是毛玻璃「真实感」的来源
                    int[,] bokeh = new int[,] {
                        {  5, 16,  88 }, { 11, 33,  62 }, {  3, 60, 108 }, {  9, 79,  76 },
                        { 44,  5,  74 }, { 78, 13,  92 }, { 62, 88,  84 } };
                    for (int i = 0; i < bokeh.GetLength(0); i++)
                    {
                        int cx = s.Width * bokeh[i, 0] / 100;
                        int cy = s.Height * bokeh[i, 1] / 100;
                        int rad = bokeh[i, 2];
                        Color c = (i % 3 == 0)
                            ? Color.FromArgb(195, 252, 254, 246)      // 暖白
                            : (i % 3 == 1 ? Color.FromArgb(165, 176, 240, 214)   // 薄荷
                                          : Color.FromArgb(84, 40, 148, 126)); // 青绿
                        Gfx.Glow(g, new Rectangle(cx - rad, cy - rad, rad * 2, rad * 2), c);
                    }

                    // 一条斜向柔光带，给大块纯色区域一点走向
                    try
                    {
                        using (LinearGradientBrush streak = new LinearGradientBrush(
                            new Rectangle(-s.Width / 2, 0, s.Width * 2, s.Height),
                            Color.FromArgb(0, 255, 255, 255), Color.FromArgb(30, 255, 255, 255), 24f))
                        {
                            ColorBlend cb = new ColorBlend(3);
                            cb.Colors = new Color[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(34, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) };
                            cb.Positions = new float[] { 0f, 0.45f, 1f };
                            streak.InterpolationColors = cb;
                            g.FillRectangle(streak, r);
                        }
                    }
                    catch { }

                    // 砂砾颗粒：只压暗不点白，极淡一层（过重会显得脏）
                    using (TextureBrush tb = new TextureBrush(Noise()))
                        g.FillRectangle(tb, r);
                }
                full = bmp;
                blur = Blurred(bmp, 16);
                cached = s;
            }
            catch
            {
                // 极端分辨率/内存不足时退回纯色底，界面依旧可用
                try
                {
                    full = new Bitmap(Math.Max(60, s.Width), Math.Max(60, s.Height));
                    using (Graphics g = Graphics.FromImage(full)) g.Clear(Pal.Bg);
                    blur = full;
                    cached = s;
                }
                catch { }
            }
        }

        // 两级降采样 + 提亮去对比：单级缩放会有块状色带，看起来「廉价」；
        // 两级再叠一层雾化矩阵，才是磨砂玻璃那种奶油般的虚化。
        static Bitmap Blurred(Bitmap src, int factor)
        {
            int w1 = Math.Max(2, src.Width / 5), h1 = Math.Max(2, src.Height / 5);
            int w2 = Math.Max(1, src.Width / factor), h2 = Math.Max(1, src.Height / factor);
            using (Bitmap s1 = new Bitmap(w1, h1))
            {
                using (Graphics g = Graphics.FromImage(s1))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.DrawImage(src, new Rectangle(0, 0, w1, h1));
                }
                using (Bitmap s2 = new Bitmap(w2, h2))
                {
                    using (Graphics g = Graphics.FromImage(s2))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(s1, new Rectangle(0, 0, w2, h2));
                    }
                    Bitmap dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(dst))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.DrawImage(s2, new Rectangle(0, 0, src.Width, src.Height));
                    }
                    // 雾化：压一点对比、提一点亮，模拟玻璃内部的散射（必须画到新图，不能自绘）
                    Bitmap haze = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
                    using (Graphics g = Graphics.FromImage(haze))
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        ColorMatrix cm = new ColorMatrix(new float[][]
                        {
                            new float[] { 0.94f, 0, 0, 0, 0 },
                            new float[] { 0, 0.95f, 0, 0, 0 },
                            new float[] { 0, 0, 0.95f, 0, 0 },
                            new float[] { 0, 0, 0, 1, 0 },
                            new float[] { 0.05f, 0.06f, 0.05f, 0, 1 }
                        });
                        ia.SetColorMatrix(cm);
                        g.DrawImage(dst, new Rectangle(0, 0, dst.Width, dst.Height),
                            0, 0, dst.Width, dst.Height, GraphicsUnit.Pixel, ia);
                    }
                    dst.Dispose();
                    return haze;
                }
            }
        }

        // 整窗壁纸
        public static void Paint(Graphics g, Rectangle r)
        {
            if (r.Width < 40 || r.Height < 40) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Prepare(new Size(r.Width, r.Height));
            if (full != null) g.DrawImage(full, r, 0, 0, full.Width, full.Height, GraphicsUnit.Pixel);
        }

        // 面板取底：按面板在窗口中的位置对齐同一张模糊壁纸（origin = 面板左上角）
        public static void PaintBlur(Graphics g, Rectangle r, Point origin)
        {
            if (blur == null) { Prepare(new Size(Math.Max(60, r.Width), Math.Max(60, r.Height))); }
            if (blur != null)
            {
                g.DrawImage(blur, new Rectangle(r.X - origin.X, r.Y - origin.Y, blur.Width, blur.Height));
                return;
            }
            using (SolidBrush b = new SolidBrush(Pal.Bg)) g.FillRectangle(b, r);
        }

        public static void PaintBlur(Graphics g, Point origin)
        {
            if (blur != null) g.DrawImage(blur, new Rectangle(-origin.X, -origin.Y, blur.Width, blur.Height));
        }

        // 砂砾纹理叠加（毛玻璃表面再补一层颗粒，摸起来有手感）
        public static void Grain(Graphics g, Rectangle r, int alpha)
        {
            if (alpha <= 0 || r.Width < 8 || r.Height < 8) return;
            Region old = g.Clip;
            try
            {
                g.SetClip(r, CombineMode.Intersect);
                ColorMatrix cm = new ColorMatrix();
                cm.Matrix33 = alpha / 255f;
                using (ImageAttributes ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    g.DrawImage(Noise(), r, 0, 0, Noise().Width, Noise().Height, GraphicsUnit.Pixel, ia);
                }
            }
            catch { }
            g.Clip = old;
        }
    }

    // ── 浅色液态玻璃画法 ──
    static class Glass
    {
        // 毛玻璃面：模糊壁纸打底 + 竖向渐变染色 + 雾面散射 + 斜向高光 + 白玻璃亮边。
        // alphaTop/alphaBottom 拉开差值，玻璃才有「上薄下厚」的真实感；
        // origin = 该面板在窗口客户区里的左上角（用来对齐同一张模糊壁纸）。
        public static void Frost(Graphics g, Rectangle r, int radius, Color tint, int alphaTop, int alphaBottom,
                                 Point origin, int spec, int sheen)
        {
            Frost(g, r, radius, tint, alphaTop, alphaBottom, origin, spec, sheen, 12);
        }

        public static void Frost(Graphics g, Rectangle r, int radius, Color tint, int alphaTop, int alphaBottom,
                                 Point origin, int spec, int sheen, int hazeAlpha)
        {
            if (r.Width < 8 || r.Height < 8) return;
            using (GraphicsPath p = Gfx.Round(r, radius))
            {
                Region old = g.Clip;
                g.SetClip(p, CombineMode.Intersect);

                if (Wall.Blur != null)
                    g.DrawImage(Wall.Blur, new Rectangle(-origin.X, -origin.Y, Wall.W, Wall.H));
                else
                    using (SolidBrush sb = new SolidBrush(Pal.BgDeep)) g.FillRectangle(sb, r);

                // 竖向染色：顶部更透、底部更实
                using (LinearGradientBrush lb = new LinearGradientBrush(
                    new Rectangle(r.X, r.Y - 1, Math.Max(2, r.Width), Math.Max(3, r.Height + 2)),
                    Color.FromArgb(alphaTop, tint), Color.FromArgb(alphaBottom, tint), 90f))
                    g.FillRectangle(lb, r);

                // 雾面散射：极淡一层白，去掉「贴图感」（深色玻璃要更少，否则发灰）
                if (hazeAlpha > 0)
                    using (SolidBrush haze = new SolidBrush(Color.FromArgb(hazeAlpha, 255, 255, 255)))
                        g.FillRectangle(haze, r);

                if (spec > 0)
                {
                    Rectangle top = new Rectangle(r.X, r.Y, r.Width, Math.Max(4, r.Height * 2 / 5));
                    using (LinearGradientBrush lg = new LinearGradientBrush(top,
                        Color.FromArgb(spec, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                        g.FillRectangle(lg, top);
                }

                if (sheen > 0)
                {
                    // 斜向镜面反光：只扫左上角一条，越靠右下越淡
                    // 注意：ColorBlend 的首尾位置必须严格是 0 和 1，否则 GDI+ 会抛异常、整块面板画不出来
                    try
                    {
                        using (LinearGradientBrush sg = new LinearGradientBrush(
                            new Rectangle(r.X - r.Width / 2, r.Y, r.Width * 2, r.Height),
                            Color.FromArgb(sheen, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 30f))
                        {
                            ColorBlend cb = new ColorBlend(3);
                            cb.Colors = new Color[] {
                                Color.FromArgb(sheen, 255, 255, 255),
                                Color.FromArgb(sheen / 3, 255, 255, 255),
                                Color.FromArgb(0, 255, 255, 255) };
                            cb.Positions = new float[] { 0f, 0.35f, 1f };
                            sg.InterpolationColors = cb;
                            g.FillRectangle(sg, r);
                        }
                    }
                    catch { }
                }
                g.Clip = old;
            }

            // 顶缘镜面高光（只画上半圈，模拟光从左上打过来）
            Region oldClip = g.Clip;
            try
            {
                g.SetClip(new Rectangle(r.X - 2, r.Y - 2, r.Width + 4, r.Height / 2 + 2), CombineMode.Intersect);
                using (GraphicsPath p = Gfx.Round(r, radius))
                using (Pen pen = new Pen(Color.FromArgb(168, 255, 255, 255), 1.25f))
                    g.DrawPath(pen, p);
            }
            catch { }
            g.Clip = oldClip;

            // 外圈发丝线：上白下暗，玻璃才有厚度
            using (GraphicsPath p = Gfx.Round(r, radius))
            {
                using (Pen pen = new Pen(Color.FromArgb(78, 255, 255, 255), 1f)) g.DrawPath(pen, p);
                using (GraphicsPath p2 = Gfx.Round(new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), Math.Max(1, radius - 1)))
                using (Pen pen2 = new Pen(Color.FromArgb(30, 20, 60, 52), 1f))
                    g.DrawPath(pen2, p2);
            }
        }

        // 玻璃片的冷灰发丝线 + 白色内亮边
        public static void Rim(Graphics g, Rectangle r, int radius, int alpha)
        {
            using (GraphicsPath p = Gfx.Round(r, radius))
            using (Pen pen = new Pen(Color.FromArgb(alpha, 255, 255, 255), 1f))
                g.DrawPath(pen, p);
        }

        // 奶油砂色台面（八模块嵌在这块板上）
        public static void Plate(Graphics g, Rectangle r, int radius)
        {
            if (r.Width < 12 || r.Height < 12) return;
            // 两层落影：外圈大而淡、内圈小而实，台面才像「浮」在壁纸上
            Gfx.Drop(g, r, Math.Max(2, radius - 6), 10, 26);
            Gfx.Drop(g, r, Math.Max(2, radius - 8), 4, 22);
            using (GraphicsPath p = Gfx.Round(r, radius))
            {
                // alpha 249 / 244：奶油台面留一点透明，壁纸的青绿只从边缘透一丝
                using (LinearGradientBrush lg = new LinearGradientBrush(r,
                    Color.FromArgb(249, 252, 249, 240), Color.FromArgb(244, 243, 237, 223), 90f))
                    g.FillPath(lg, p);
                using (Pen pen = new Pen(Color.FromArgb(206, 226, 219, 202), 1f)) g.DrawPath(pen, p);
                using (GraphicsPath p2 = Gfx.Round(new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), Math.Max(1, radius - 1)))
                using (Pen pen = new Pen(Color.FromArgb(200, 255, 255, 255), 1f))
                    g.DrawPath(pen, p2);
            }
            Wall.Grain(g, r, 12);
        }

        // 兼容旧调用：默认画一块浅色毛玻璃
        public static void Panel(Graphics g, Rectangle r, int radius, int alphaTop, int alphaBottom, int rim, int spec)
        {
            Frost(g, r, radius, Color.FromArgb(255, 255, 255), 96, 74, Point.Empty, 64, 18);
        }

        // 小胶囊（悬停底、窗口按钮悬停）
        public static void Chip(Graphics g, Rectangle r, int radius, int alpha, int rim)
        {
            if (r.Width < 4 || r.Height < 4) return;
            using (GraphicsPath p = Gfx.Round(r, radius))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(Math.Max(20, alpha), 255, 255, 255)))
                g.FillPath(b, p);
        }

        // 按钮：kind 0 普通 / 1 主按钮 / 2 危险；state 0 常态 1 悬停 2 按下
        public static void Button(Graphics g, Rectangle r, int radius, int kind, int state, bool enabled)
        {
            Rectangle rr = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            if (rr.Width < 4 || rr.Height < 4) return;

            if (!enabled)
            {
                using (GraphicsPath p = Gfx.Round(rr, radius))
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(247, 248, 250))) g.FillPath(b, p);
                    using (Pen pen = new Pen(Color.FromArgb(238, 240, 244), 1f)) g.DrawPath(pen, p);
                }
                return;
            }

            if (kind == 1 || kind == 2)
            {
                // 渐变强调按钮（琥珀金 / 暖红），按下整体压暗、悬停提亮
                Color c1, c2;
                if (kind == 1)
                {
                    c1 = state == 2 ? Color.FromArgb(206, 140, 44) : (state == 1 ? Color.FromArgb(240, 176, 74) : Pal.Primary);
                    c2 = state == 2 ? Color.FromArgb(226, 158, 58) : (state == 1 ? Color.FromArgb(248, 202, 126) : Pal.PrimaryLight);
                }
                else
                {
                    c1 = state == 2 ? Color.FromArgb(168, 52, 52) : (state == 1 ? Color.FromArgb(214, 88, 88) : Pal.Danger);
                    c2 = state == 2 ? Color.FromArgb(196, 74, 74) : (state == 1 ? Color.FromArgb(232, 120, 118) : Color.FromArgb(216, 105, 100));
                }
                using (GraphicsPath p = Gfx.Round(rr, radius))
                {
                    using (LinearGradientBrush lb = new LinearGradientBrush(
                        new Rectangle(rr.X, rr.Y - 1, Math.Max(2, rr.Width), Math.Max(3, rr.Height + 2)), c2, c1, 90f))
                        g.FillPath(lb, p);
                    using (GraphicsPath hl = Gfx.Round(new Rectangle(rr.X + 1, rr.Y + 1, Math.Max(2, rr.Width - 2), Math.Max(2, rr.Height / 2)), Math.Max(1, radius - 2)))
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
                        g.FillPath(hb, hl);
                }
                return;
            }

            Color fill = state == 2 ? Pal.LineSoft : (state == 1 ? Pal.CardAlt : Pal.Card);
            using (GraphicsPath p = Gfx.Round(rr, radius))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(state == 0 ? Pal.Line : Color.FromArgb(240, 214, 170), 1f)) g.DrawPath(pen, p);
            }
        }
    }

    // ══════════════════════════════════════════════════════════════
    //  二级窗口外壳：把系统的灰白方框 / 黑标题栏换成同一套玻璃
    // ══════════════════════════════════════════════════════════════
    static class Chrome
    {
        public const int BarH = 46;
        public static Color Edge { get { return Pal.Line; } }
        static readonly System.Collections.Generic.HashSet<IntPtr> done = new System.Collections.Generic.HashSet<IntPtr>();

        // 程序启动时挂上：任何后来弹出来的窗口都会被自动套壳
        static Timer hookTimer;
        public static void AutoHook()
        {
            Application.Idle += delegate { Sweep(); };
            // 模态弹窗里 Idle 不一定会触发，补一个轻量定时器兜底，
            // 保证 MessageBox / 确认框 / 自定义对话框都能被套上统一外壳
            if (hookTimer == null)
            {
                hookTimer = new Timer();
                hookTimer.Interval = 220;
                hookTimer.Tick += delegate { try { Sweep(); } catch { } };
                hookTimer.Start();
            }
        }

        static void Sweep()
        {
            FormCollection fs = Application.OpenForms;
            for (int i = 0; i < fs.Count; i++)
            {
                Form f = fs[i];
                try
                {
                    if (f == null || f.IsDisposed || !f.Visible) continue;
                    IntPtr h = f.Handle;
                    if (done.Contains(h)) continue;
                    done.Add(h);
                    // v6.8：顺手恢复该窗口里所有表格的列宽 / 排序（按模块记忆）
                    try { UiState.Attach(f); } catch { }
                    if (!f.TopLevel || f is FusionShell) continue;
                    if (f.FormBorderStyle == FormBorderStyle.None) continue;
                    Attach(f);
                }
                catch { }
            }
        }

        public static void Attach(Form f) { Attach(f, false); }

        // forceTitle：窗体里已经有同名大标题时也要在标题条上写字
        public static void Attach(Form f, bool forceTitle)
        {
            if (f == null || f.IsDisposed) return;
            if (f.FormBorderStyle == FormBorderStyle.None) return;

            Size cs = f.ClientSize;
            Padding pad = f.Padding;
            Color back = f.BackColor;
            // 弹窗（固定大小 / 不进任务栏 / 模态）与主窗口区别对待：
            // 标题条更矮，并且一律显示窗体自己的标题，而不是退化成「运维总管」
            bool isDialog = f.FormBorderStyle == FormBorderStyle.FixedDialog || !f.ShowInTaskbar;
            int barH = isDialog ? 40 : BarH;
            bool ownTitle = !forceTitle && HasLabel(f, f.Text);

            f.SuspendLayout();

            Control[] kids = new Control[f.Controls.Count];
            f.Controls.CopyTo(kids, 0);
            f.Controls.Clear();

            Panel body = new Panel();
            body.BackColor = back;
            body.Padding = pad;
            body.Bounds = new Rectangle(0, 0, Math.Max(1, cs.Width), Math.Max(1, cs.Height));
            body.Controls.AddRange(kids);

            GlassBar bar = new GlassBar(f, ownTitle ? "" : f.Text);

            f.BackColor = Edge;
            f.Padding = new Padding(1);
            f.FormBorderStyle = FormBorderStyle.None;
            f.Controls.Add(body);
            f.Controls.Add(bar);
            body.Dock = DockStyle.Fill;
            bar.Dock = DockStyle.Top;
            bar.Height = barH;

            f.ClientSize = new Size(cs.Width + 2, cs.Height + barH + 2);
            f.Resize += delegate { Shape(f); };
            Shape(f);
            f.ResumeLayout(true);

            // 输入框高亮必须在控件被搬进 body 之后再套，否则描边会画在旧容器上
            Skin.Apply(f);
        }

        static bool HasLabel(Control root, string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (Control c in root.Controls)
            {
                Label lb = c as Label;
                if (lb != null && lb.Visible && lb.Text != null && lb.Text.Trim() == text.Trim()) return true;
                if (c.Controls.Count > 0 && HasLabel(c, text)) return true;
            }
            return false;
        }

        // 把与窗口标题同名的那个大标题隐藏（仅在弹窗套壳时用）
        static void HideDupTitle(Control root, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (Control c in root.Controls)
            {
                Label lb = c as Label;
                if (lb != null && lb.Visible && lb.Text != null && lb.Text.Trim() == text.Trim())
                {
                    lb.Visible = false;
                    return;
                }
                if (c.Controls.Count > 0) HideDupTitle(c, text);
            }
        }

        public static void Shape(Form f)
        {
            try
            {
                if (f.WindowState == FormWindowState.Maximized) { f.Region = null; return; }
                using (GraphicsPath p = Gfx.Round(new Rectangle(0, 0, f.Width, f.Height), 10))
                    f.Region = new Region(p);
            }
            catch { }
        }
    }

    // 玻璃标题条：标题 + 左侧蓝条 + 关闭钮，可拖动
    class GlassBar : Panel
    {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        static readonly Font BarFont = Pal.FontUI(10.5F, FontStyle.Bold);
        static readonly Font MarkFont = Pal.FontUI(9F, FontStyle.Regular);

        Form owner;
        public string Title = "";
        bool hot;

        public GlassBar(Form f, string title)
        {
            owner = f;
            Title = title ?? "";
            BackColor = Pal.Card;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        Rectangle CloseRect { get { return new Rectangle(Width - 42, (Height - 28) / 2, 30, 28); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Pal.Card);

            Rectangle r = new Rectangle(0, 0, Width, Height);
            Color barBg = Pal.IsDark ? Color.FromArgb(30, 33, 40) : Color.FromArgb(250, 251, 252);
            using (SolidBrush sb = new SolidBrush(barBg))
                g.FillRectangle(sb, r);

            using (Pen p = new Pen(Chrome.Edge))
                g.DrawLine(p, 0, Height - 1, Width, Height - 1);

            if (Title.Length > 0)
            {
                using (SolidBrush b = new SolidBrush(Pal.Primary))
                    g.FillRectangle(b, 18, (Height - 15) / 2, 3, 15);
                TextRenderer.DrawText(g, Title, BarFont,
                    new Rectangle(30, 0, Math.Max(10, Width - 84), Height), Pal.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                // 窗体自己带大标题时，标题条只放一条低调的应用标识
                using (SolidBrush b = new SolidBrush(Color.FromArgb(120, Pal.Primary)))
                    g.FillRectangle(b, 18, (Height - 13) / 2, 3, 13);
                TextRenderer.DrawText(g, "运维总管 OpsMaster", MarkFont,
                    new Rectangle(30, 0, Math.Max(10, Width - 84), Height), Pal.Sub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            Rectangle cr = CloseRect;
            if (hot)
            {
                using (GraphicsPath p = Gfx.Round(cr, 9))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(226, 58, 58)))
                    g.FillPath(b, p);
            }
            Color xc = hot ? Color.White : Pal.Sub;
            using (Pen pen = new Pen(xc, 1.6f))
            {
                int cx = cr.X + cr.Width / 2, cy = cr.Y + cr.Height / 2;
                g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool h = CloseRect.Contains(e.Location);
            Cursor = h ? Cursors.Hand : Cursors.Default;
            if (h != hot) { hot = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hot) { hot = false; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (CloseRect.Contains(e.Location)) { if (owner != null) owner.Close(); return; }
            if (owner != null)
            {
                ReleaseCapture();
                SendMessage(owner.Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
            }
        }
    }

    // 玻璃按钮（继承 Button 以获得 AcceptButton / DialogResult 支持，外观全自绘）
    class GButton : Button
    {
        public int Kind = 0;   // 0 普通 / 1 主按钮 / 2 危险
        bool hot, down;

        public GButton(string text)
        {
            Text = text;
            AutoSize = false;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Font = Pal.FontUI(9.5F, FontStyle.Regular);
            Height = 34;
            Cursor = Cursors.Hand;
            TabStop = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Pal.Card);
            Rectangle r = new Rectangle(0, 0, Width, Height);
            Glass.Button(g, r, 9, Kind, down ? 2 : (hot ? 1 : 0), Enabled);
            Color fc = Kind == 0 ? (Enabled ? Pal.Text : Pal.Sub) : Color.White;
            TextRenderer.DrawText(g, Text, Font, r, fc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
    }

    // 白色圆角卡片（包住原生列表控件，去掉系统方角边框）
    class SoftCard : Panel
    {
        public SoftCard()
        {
            BackColor = Pal.Card;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Pal.Bg);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            if (r.Width < 8 || r.Height < 8) return;
            using (GraphicsPath p = Gfx.Round(r, 10))
            {
                using (SolidBrush b = new SolidBrush(Pal.Card))
                    g.FillPath(b, p);
                using (Pen pen = new Pen(Chrome.Edge))
                    g.DrawPath(pen, p);
            }
        }
    }

    // 圆形图标（信息 / 警告 / 错误 / 询问）
    class GIconBadge : Control
    {
        MessageBoxIcon kind;
        static readonly Font Glyph = Pal.FontUI(11F, FontStyle.Bold);

        public GIconBadge(MessageBoxIcon k)
        {
            kind = k;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Pal.Card);

            bool warn = kind == MessageBoxIcon.Warning || kind == MessageBoxIcon.Exclamation;
            bool err = kind == MessageBoxIcon.Error || kind == MessageBoxIcon.Hand || kind == MessageBoxIcon.Stop;
            Color c = warn ? Color.FromArgb(196, 132, 20) : (err ? Color.FromArgb(206, 60, 60) : Pal.Primary);
            string glyph = warn ? "!" : (err ? "×" : (kind == MessageBoxIcon.Question ? "?" : "i"));

            using (SolidBrush b = new SolidBrush(Color.FromArgb(38, c)))
                g.FillEllipse(b, 0, 0, Width - 1, Height - 1);
            using (Pen p = new Pen(Color.FromArgb(110, c), 1.2f))
                g.DrawEllipse(p, 0.6f, 0.6f, Width - 2.2f, Height - 2.2f);
            using (SolidBrush b = new SolidBrush(c))
                g.FillEllipse(b, 0.6f, 0.6f, Width - 2.2f, Height - 2.2f);

            TextRenderer.DrawText(g, glyph, Glyph, new Rectangle(0, 0, Width, Height), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    // ── 统一弹窗（替代系统 MessageBox / FolderBrowserDialog）──
    static class Dlg
    {
        public static DialogResult Show(string text)
        { return Show(null, text, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(string text, string caption)
        { return Show(null, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons)
        { return Show(null, text, caption, buttons, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        { return Show(null, text, caption, buttons, icon, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def)
        { return Show(null, text, caption, buttons, icon, def); }

        public static DialogResult Show(IWin32Window owner, string text)
        { return Show(owner, text, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string caption)
        { return Show(owner, text, caption, MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons)
        { return Show(owner, text, caption, buttons, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        { return Show(owner, text, caption, buttons, icon, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string caption,
                                        MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def)
        {
            using (MsgForm f = new MsgForm(text, caption, buttons, icon, def))
            {
                try
                {
                    if (owner != null) f.ShowDialog(owner);
                    else f.ShowDialog();
                }
                catch { }
                return f.Result;
            }
        }

        // 选择文件夹（替代 FolderBrowserDialog），取消返回 null
        public static string PickFolder(IWin32Window owner, string description, string initial)
        {
            using (FolderPickerForm f = new FolderPickerForm(description, initial))
            {
                DialogResult r;
                try { r = owner != null ? f.ShowDialog(owner) : f.ShowDialog(); }
                catch { return null; }
                return r == DialogResult.OK ? f.SelectedPath : null;
            }
        }

        // 单行输入（替代 InputBox），取消返回 null
        public static string Input(IWin32Window owner, string caption, string label, string value, bool password)
        {
            using (InputForm f = new InputForm(caption, label, value, password))
            {
                DialogResult r;
                try { r = owner != null ? f.ShowDialog(owner) : f.ShowDialog(); }
                catch { return null; }
                return r == DialogResult.OK ? f.Value : null;
            }
        }
    }

    class MsgForm : Form
    {
        public DialogResult Result = DialogResult.OK;
        int btnTop, btnX;
        GButton primaryBtn;

        public MsgForm(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def)
        {
            Text = string.IsNullOrEmpty(caption) ? "提示" : caption;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Pal.Card;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            if (text == null) text = "";

            const int L = 24, T = 22, R = 24;
            Font ft = Pal.FontUI(9.5F, FontStyle.Regular);
            TextFormatFlags flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

            int maxW = 452;
            Size probe = TextRenderer.MeasureText(text, ft, new Size(maxW, 3000), flags);
            int tw = Math.Max(90, Math.Min(maxW, probe.Width));
            Size real = TextRenderer.MeasureText(text, ft, new Size(tw + 2, 3000), flags);
            int textH = Math.Max(20, real.Height + 4);

            bool hasIcon = icon != MessageBoxIcon.None;
            int iconW = hasIcon ? 46 : 0;

            if (hasIcon)
            {
                GIconBadge badge = new GIconBadge(icon);
                badge.SetBounds(L, T + 1, 30, 30);
                Controls.Add(badge);
            }

            Label lbl = new Label();
            lbl.AutoSize = false;
            lbl.Font = ft;
            lbl.ForeColor = Pal.Text;
            lbl.BackColor = Color.Transparent;
            lbl.UseMnemonic = false;
            lbl.Text = text;
            lbl.SetBounds(L + iconW, T, tw + 2, textH);
            Controls.Add(lbl);

            btnTop = T + textH + 20;
            int w = Math.Max(400, L + iconW + tw + R);
            btnX = w - R;

            GButton cancel = null, no = null;
            switch (buttons)
            {
                case MessageBoxButtons.OKCancel:
                    primaryBtn = AddBtn("确定", DialogResult.OK, 1);
                    cancel = AddBtn("取消", DialogResult.Cancel, 0);
                    break;
                case MessageBoxButtons.YesNoCancel:
                    primaryBtn = AddBtn("是", DialogResult.Yes, 1);
                    no = AddBtn("否", DialogResult.No, 0);
                    cancel = AddBtn("取消", DialogResult.Cancel, 0);
                    break;
                case MessageBoxButtons.YesNo:
                    primaryBtn = AddBtn("是", DialogResult.Yes, 1);
                    no = AddBtn("否", DialogResult.No, 0);
                    break;
                default:
                    primaryBtn = AddBtn("确定", DialogResult.OK, 1);
                    break;
            }

            ClientSize = new Size(w, btnTop + 34 + 18);

            if (def == MessageBoxDefaultButton.Button2 && no != null) AcceptButton = no;
            else if (def == MessageBoxDefaultButton.Button3 && cancel != null) AcceptButton = cancel;
            else AcceptButton = primaryBtn;
            if (cancel != null) CancelButton = cancel;
            else if (no != null) CancelButton = no;

            Chrome.Attach(this, true);
            ActiveControl = primaryBtn;
        }

        GButton AddBtn(string txt, DialogResult res, int kind)
        {
            GButton b = new GButton(txt);
            b.Kind = kind;
            b.SetBounds(btnX - 96, btnTop, 96, 34);
            btnX -= 96 + 10;
            b.DialogResult = res;
            b.Click += delegate { Result = res; };
            Controls.Add(b);
            return b;
        }
    }

    // 统一风格的文件选择器（树形列表 + 上一级 + 新建文件夹）
    class FolderPickerForm : Form
    {
        const string Drives = "::drives";

        public string SelectedPath = "";
        TextBox txtPath;
        ListView lv;
        GButton ok;
        string current = "";

        public FolderPickerForm(string desc, string initial)
        {
            Text = "选择文件夹";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(620, 486);
            BackColor = Pal.Bg;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;

            Label lb = new Label();
            lb.AutoSize = false;
            lb.SetBounds(22, 16, 570, 20);
            lb.Text = string.IsNullOrEmpty(desc) ? "选择文件夹" : desc;
            lb.ForeColor = Pal.Sub;
            Controls.Add(lb);

            Label tag = new Label();
            tag.AutoSize = false;
            tag.SetBounds(22, 50, 42, 20);
            tag.Text = "位置";
            tag.ForeColor = Pal.Sub;
            Controls.Add(tag);

            txtPath = new TextBox();
            txtPath.SetBounds(66, 46, 440, 26);
            txtPath.BorderStyle = BorderStyle.FixedSingle;
            txtPath.BackColor = Pal.Card;
            txtPath.ForeColor = Pal.Text;
            txtPath.Font = Pal.FontUI(9F, FontStyle.Regular);
            txtPath.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Navigate(txtPath.Text); }
            };
            Controls.Add(txtPath);

            GButton up = new GButton("上一级");
            up.SetBounds(514, 44, 84, 30);
            up.Click += delegate { GoUp(); };
            Controls.Add(up);

            SoftCard listCard = new SoftCard();
            listCard.SetBounds(22, 84, 576, 322);
            Controls.Add(listCard);

            lv = new ListView();
            lv.SetBounds(7, 7, 560, 306);
            lv.View = View.Details;
            lv.HeaderStyle = ColumnHeaderStyle.None;
            lv.FullRowSelect = true;
            lv.MultiSelect = false;
            lv.HideSelection = false;
            lv.BorderStyle = BorderStyle.None;
            lv.BackColor = Pal.Card;
            lv.ForeColor = Pal.Text;
            lv.Font = Pal.FontUI(9.5F, FontStyle.Regular);
            lv.Columns.Add("名称", 540, HorizontalAlignment.Left);
            lv.DoubleClick += delegate { OpenItem(); };
            lv.Resize += delegate { if (lv.Columns.Count > 0) lv.Columns[0].Width = Math.Max(80, lv.ClientSize.Width - 6); };
            listCard.Controls.Add(lv);

            GButton mk = new GButton("新建文件夹");
            mk.SetBounds(22, 420, 112, 34);
            mk.Click += delegate { NewFolder(); };
            Controls.Add(mk);

            GButton cancel = new GButton("取消");
            cancel.SetBounds(404, 420, 88, 34);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            ok = new GButton("确定");
            ok.Kind = 1;
            ok.SetBounds(504, 420, 92, 34);
            ok.Click += delegate
            {
                if (current == Drives) { Dlg.Show(this, "请先进入一个具体文件夹，再点确定。", "提示"); return; }
                SelectedPath = current;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(ok);

            AcceptButton = ok;
            CancelButton = cancel;

            Chrome.Attach(this, true);

            string start = initial;
            if (string.IsNullOrEmpty(start) || !System.IO.Directory.Exists(start))
                start = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Navigate(start);
        }

        void Navigate(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) path = Drives;
                path = path.Trim().Trim('"');
                if (path == Drives) { FillDrives(); return; }

                if (path.Length > 2) path = path.TrimEnd('\\');
                while (path.Length > 2 && !System.IO.Directory.Exists(path))
                {
                    string p = System.IO.Path.GetDirectoryName(path);
                    if (string.IsNullOrEmpty(p) || p == path) break;
                    path = p;
                }
                if (!System.IO.Directory.Exists(path)) { FillDrives(); return; }

                current = path;
                txtPath.Text = path;
                ok.Enabled = true;

                string[] dirs;
                try { dirs = System.IO.Directory.GetDirectories(path); }
                catch { dirs = new string[0]; }
                Array.Sort(dirs, StringComparer.CurrentCultureIgnoreCase);

                lv.BeginUpdate();
                lv.Items.Clear();
                ListViewItem upItem = new ListViewItem("..");
                upItem.ForeColor = Pal.Sub;
                upItem.Tag = "..";
                lv.Items.Add(upItem);
                foreach (string d in dirs)
                {
                    ListViewItem it = new ListViewItem("📁  " + System.IO.Path.GetFileName(d));
                    it.Tag = d;
                    lv.Items.Add(it);
                }
                lv.EndUpdate();
            }
            catch { }
        }

        void FillDrives()
        {
            current = Drives;
            txtPath.Text = "此电脑";
            ok.Enabled = false;
            lv.BeginUpdate();
            lv.Items.Clear();
            try
            {
                foreach (string d in System.IO.Directory.GetLogicalDrives())
                {
                    ListViewItem it = new ListViewItem("💽  " + d.TrimEnd('\\'));
                    it.Tag = d;
                    lv.Items.Add(it);
                }
            }
            catch { }
            lv.EndUpdate();
        }

        void GoUp()
        {
            if (current == Drives) return;
            try
            {
                string root = System.IO.Path.GetPathRoot(current);
                if (!string.IsNullOrEmpty(root) && current.TrimEnd('\\').Length <= root.TrimEnd('\\').Length)
                {
                    Navigate(Drives);
                    return;
                }
                string parent = System.IO.Path.GetDirectoryName(current);
                Navigate(string.IsNullOrEmpty(parent) ? Drives : parent);
            }
            catch { Navigate(Drives); }
        }

        void OpenItem()
        {
            if (lv.SelectedItems.Count == 0) return;
            string tag = lv.SelectedItems[0].Tag as string;
            if (tag == null) return;
            if (tag == "..") { GoUp(); return; }
            Navigate(tag);
        }

        void NewFolder()
        {
            if (current == Drives) { Dlg.Show(this, "请先进入一个具体文件夹。", "提示"); return; }
            string name = Dlg.Input(this, "新建文件夹", "文件夹名称", "新建文件夹", false);
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;
            try
            {
                string p = System.IO.Path.Combine(current, name);
                if (!System.IO.Directory.Exists(p)) System.IO.Directory.CreateDirectory(p);
                Navigate(current);
                foreach (ListViewItem it in lv.Items)
                {
                    if (string.Equals(it.Tag as string, p, StringComparison.OrdinalIgnoreCase))
                    {
                        it.Selected = true;
                        it.EnsureVisible();
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Dlg.Show(this, "新建文件夹失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    class InputForm : Form
    {
        public string Value { get { return txt.Text; } }
        TextBox txt;

        public InputForm(string caption, string label, string value, bool password)
        {
            Text = string.IsNullOrEmpty(caption) ? "请输入" : caption;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(430, 150);
            BackColor = Pal.Bg;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;

            Label lb = new Label();
            lb.AutoSize = false;
            lb.SetBounds(24, 18, 382, 20);
            lb.Text = label ?? "";
            lb.ForeColor = Pal.Sub;
            Controls.Add(lb);

            txt = new TextBox();
            txt.SetBounds(24, 46, 382, 26);
            txt.BorderStyle = BorderStyle.FixedSingle;
            txt.BackColor = Pal.Card;
            txt.ForeColor = Pal.Text;
            txt.Font = Pal.FontUI(10F, FontStyle.Regular);
            txt.Text = value ?? "";
            if (password) txt.UseSystemPasswordChar = true;
            Controls.Add(txt);

            GButton cancel = new GButton("取消");
            cancel.SetBounds(224, 92, 86, 34);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            GButton okBtn = new GButton("确定");
            okBtn.Kind = 1;
            okBtn.SetBounds(320, 92, 86, 34);
            okBtn.DialogResult = DialogResult.OK;
            Controls.Add(okBtn);

            AcceptButton = okBtn;
            CancelButton = cancel;

            Chrome.Attach(this, true);
            ActiveControl = txt;
            txt.SelectAll();
        }
    }

    // ── 主窗口 ──
    class FusionShell : Form
    {
        const int RailW = 236;      // 左侧导航（一级分类 + 二级模块）
        const int TopH = 44;        // 顶部白色工具栏
        const int Edge = 6;         // 边缘拖拽热区

        IconRail rail;
        PageHost host;
        TopBar top;
        HomePage home;
        Form[] mods = new Form[16];
        int current = -2;           // -1 = 首页

        static readonly string[] Names = { "共享管家", "智能问答", "扫描搭档", "打印雷达", "USB 值守", "网络管家", "日志哨兵", "系统修复", "驱动备份", "注册表管理", "目录管家", "运行库医生", "重装方案", "服务医生", "磁盘清理", "电源管理" };

        // 一级分类（三级菜单：分类 → 模块 → 模块内页签）
        public static readonly string[] GroupNames = { "网络与共享", "设备与外设", "系统维护", "数据与备份", "智能服务" };
        public static readonly int[][] GroupMods = new int[][] {
            new int[] { 0, 5 },
            new int[] { 2, 3, 4 },
            new int[] { 7, 6, 11, 13, 14, 15 },
            new int[] { 8, 10, 9, 12 },
            new int[] { 1 }
        };

        public static int GroupOf(int mod)
        {
            for (int g = 0; g < GroupMods.Length; g++)
                for (int i = 0; i < GroupMods[g].Length; i++)
                    if (GroupMods[g][i] == mod) return g;
            return -1;
        }

        static readonly string[] Descs = {
            "文件夹与打印机共享、访问权限、连接会话",
            "本地知识库问答 · 教它就会更聪明 · 答不上来联网检索或走大模型",
            "扫描到 PC · 设备注册 · 一键配置",
            "局域网打印机发现 · 型号识别 · 驱动安装",
            "USB 端口设备监控 · 安全移除 · 证书诊断",
            "hosts / IP / DNS / 无线网络配置",
            "系统与应用程序日志采集 · 故障修复建议",
            "SFC · DISM · netsh 等一键系统修复",
            "驱动导出、归档与还原安装",
            "注册表浏览、搜索、编辑与导入导出",
            "用户目录迁移 · 空间分析 · 大文件与缓存清理",
            "运行库体检 · DLL 缺失诊断 · 一键修复",
            "重装前备份方案 · 重装后还原方案 · 一键备份",
            "服务启动失败诊断 · 依赖与日志排查 · 一键修复",
            "系统盘扫描 · 按影响等级标注 · 安全清理缓存与垃圾",
            "电源计划 · 睡眠休眠 · 超时与合盖 · 电池健康"
        };

        static readonly string[] Tags = {
            "share keeper folder 共享 文件夹 权限 会话",
            "assistant smart qa 问答 提问 助手 知识库 学习 排查 故障",
            "scan mate 扫描 设备 注册 配置",
            "print scout 打印机 驱动 局域网",
            "usb sentry U盘 端口 安全移除 证书",
            "net pilot hosts ip dns 网络 无线",
            "log sentry 日志 事件 诊断",
            "sys repair 修复 sfc dism 网络 更新 蓝屏",
            "driver vault 驱动 备份 还原",
            "reg master 注册表 表项 键值",
            "folder steward 目录 迁移 桌面 文档 下载 junction 磁盘 缓存 微信 qq",
            "runtime medic dll 运行库 net framework vc++ directx 0xc000007b 依赖",
            "reinstall backup 重装 系统 备份 还原 迁移 驱动 激活 方案",
            "service medic 服务 启动 失败 1053 1067 1068 1069 1075 禁用 依赖 端口 事件日志 共享 server spooler",
            "disk clean 磁盘清理 系统盘 垃圾 临时文件 缓存 回收站 更新缓存 windows.old 释放空间 清理",
            "power 电源 睡眠 休眠 关机 重启 高性能 节能 平衡 卓越性能 合盖 快速启动 电池 battery powercfg"
        };

        public FusionShell() : this(-1) { }

        public FusionShell(int startPage)
        {
            Text = "运维总管 OpsMaster v11.2 —— 网络与共享 · 设备与外设 · 系统维护 · 数据与备份 · 智能服务";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;

            // 窗口按当前屏幕工作区自适应：分辨率偏小或系统放大倍率较高时也不会超出屏幕
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int winW = Math.Min(1440, Math.Max(640, wa.Width - 40));
            int winH = Math.Min(900, Math.Max(480, wa.Height - 40));
            ClientSize = new Size(winW, winH);
            // 允许用户自由拖拽缩放：最小尺寸放宽到 1024×640（各模块自带滚动/自适应），
            // 小屏笔记本（1366×768）也能完整显示；最大化由 WM_GETMINMAXINFO 限定在工作区。
            MinimumSize = new Size(1024, 640);
            BackColor = Pal.Bg;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            host = new PageHost();
            host.Padding = new Padding(0);

            string dataDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "data");
            home = new HomePage();
            home.Init(Names, Descs, Tags, System.IO.Path.Combine(dataDir, "收藏模块.txt"), GroupNames, GroupMods);
            home.OpenModule = delegate(int i) { Select(i); };
            home.QuickAction = delegate(int i)
            {
                if (i == 0) Checkup.Run(this, delegate(string mod) { if (mod == "diskclean") GotoPage(14); else if (mod == "power") GotoPage(15); });
                else if (i == 1) { using (TaskCenterForm f = new TaskCenterForm()) f.ShowDialog(this); }
                else if (i == 2) { using (AuditForm f = new AuditForm(null)) f.ShowDialog(this); }
                else { using (ConfigHubForm f = new ConfigHubForm()) f.ShowDialog(this); }
            };
            home.Dock = DockStyle.Fill;
            host.Controls.Add(home);

            rail = new IconRail();
            rail.Items = Names;
            rail.Ver = "v11.2";
            rail.SetGroups(GroupNames, GroupMods);
            rail.SelectedIndex = -1;
            rail.SelectedIndexChanged += delegate { Select(rail.SelectedIndex); };
            rail.HoverChanged += delegate { top.Hint = rail.HoverTip; top.Invalidate(); };
            rail.SettingsRequested += delegate { ShowAbout(); };

            top = new TopBar(this);
            top.Crumb = "首页";
            top.ThemeRequested += delegate { Theme2.Toggle(this, current); };
            top.SearchTextChanged += delegate
            {
                string q = top.SearchText;
                home.SetFilter(q);
                if (q.Length > 0 && current != -1) Select(-1);
            };

            Controls.Add(host);
            Controls.Add(rail);
            Controls.Add(top);

            LayoutChrome();
            Resize += delegate { LayoutChrome(); ApplyCorner(); };
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F1) { ShowShortcuts(); e.Handled = true; return; }
                if (e.Control && e.KeyCode == Keys.F) { top.FocusSearch(); e.Handled = true; return; }
                if (e.Control && e.KeyCode == Keys.R) { RefreshCurrent(); e.Handled = true; return; }
                if (e.Control && e.KeyCode == Keys.T) { Theme2.Toggle(this, current); e.Handled = true; return; }
                if (e.Control && e.KeyCode == Keys.D0) Select(-1);
                else if (e.KeyCode == Keys.Escape && current != -1) Select(-1);
                else if (e.Control && e.KeyCode == Keys.D1) Select(0);
                else if (e.Control && e.KeyCode == Keys.D2) Select(1);
                else if (e.Control && e.KeyCode == Keys.D3) Select(2);
                else if (e.Control && e.KeyCode == Keys.D4) Select(3);
                else if (e.Control && e.KeyCode == Keys.D5) Select(4);
                else if (e.Control && e.KeyCode == Keys.D6) Select(5);
                else if (e.Control && e.KeyCode == Keys.D7) Select(6);
                else if (e.Control && e.KeyCode == Keys.D8) Select(7);
                else if (e.Control && e.KeyCode == Keys.D9) Select(8);
            };

            Shown += delegate
            {
                Select(Math.Max(-1, Math.Min(Names.Length - 1, startPage)));
                Tray2.Init(this);
                if (Program.PrevCrash)
                {
                    Program.PrevCrash = false;
                    Crash.PromptPrevious(this, null);
                }
                Updater.AutoCheck(this);   // v9.0：启动时静默检查更新（每天一次）
            };
        }

        // F1：快捷键面板
        public void ShowShortcuts()
        {
            using (ShortcutForm f = new ShortcutForm()) f.ShowDialog(this);
        }

        // Ctrl+R：刷新当前页（模块页销毁重建；首页只重绘）
        public void RefreshCurrent()
        {
            if (current < 0) { home.Invalidate(); return; }
            int idx = current;
            try
            {
                if (mods[idx] != null) { mods[idx].Dispose(); mods[idx] = null; }
            }
            catch { }
            current = -2;
            Select(idx);
        }

        // 供托盘菜单调用：切到指定模块
        public void GotoPage(int idx)
        {
            Select(idx);
        }

        void ShowAbout()
        {
            using (AboutForm f = new AboutForm()) f.ShowDialog(this);
        }

        void LayoutChrome()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            rail.SetBounds(0, 0, RailW, h);
            top.SetBounds(RailW, 0, Math.Max(140, w - RailW), TopH);
            host.SetBounds(RailW, TopH, Math.Max(140, w - RailW), Math.Max(80, h - TopH));

            for (int i = 0; i < mods.Length; i++) RoundModule(mods[i]);
        }

        void RoundModule(Form f)
        {
            if (f == null) return;
            // 新外壳是直角内容区，模块不再需要圆角裁剪
            try { f.Region = null; } catch { }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Pal.Bg);
        }

        // 窗体最外一圈：1px 浅灰发丝线（配合圆角 Region）
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            if (r.Width < 20 || r.Height < 20) return;
            int rad = WindowState == FormWindowState.Maximized ? 2 : 12;
            using (GraphicsPath p = Gfx.Round(r, rad))
            using (Pen pen = new Pen(Pal.Line, 1.2f))
                g.DrawPath(pen, p);
        }

        void ApplyCorner()
        {
            try
            {
                if (WindowState == FormWindowState.Maximized) { Region = null; return; }
                using (GraphicsPath p = Gfx.Round(new Rectangle(0, 0, Width, Height), 12))
                    Region = new Region(p);
            }
            catch { }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;
                // 无边框窗口仍保留系统可调大小边框：WM_NCHITTEST 缩放由系统在最外圈处理，
                // 不再依赖被 rail/top/host 子控件遮挡的 6px 自绘热区；同时启用最大化框与 Aero Snap。
                cp.Style |= 0x00040000; // WS_THICKFRAME
                cp.Style |= 0x00010000; // WS_MAXIMIZEBOX
                return cp;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        struct MINMAXINFO
        {
            public PT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            const int WM_GETMINMAXINFO = 0x24;

            if (m.Msg == WM_GETMINMAXINFO)
            {
                base.WndProc(ref m);
                MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(MINMAXINFO));
                Screen sc = Screen.FromHandle(Handle);
                mmi.ptMaxPosition.x = sc.WorkingArea.X;
                mmi.ptMaxPosition.y = sc.WorkingArea.Y;
                mmi.ptMaxSize.x = sc.WorkingArea.Width;
                mmi.ptMaxSize.y = sc.WorkingArea.Height;
                Marshal.StructureToPtr(mmi, m.LParam, true);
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
                bool l = p.X < Edge, r = p.X >= ClientSize.Width - Edge;
                bool t = p.Y < Edge, b = p.Y >= ClientSize.Height - Edge;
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

        void Select(int idx)
        {
            if (idx < -1 || idx >= mods.Length) return;

            // 首页（卡片网格）
            if (idx == -1)
            {
                for (int i = 0; i < mods.Length; i++)
                    if (mods[i] != null) mods[i].Visible = false;
                home.Visible = true;
                home.BringToFront();
                home.Invalidate();
                current = -1;
                top.Crumb = "首页";
                if (rail.SelectedIndex != -1) { rail.SelectedIndex = -1; rail.Invalidate(); }
                return;
            }

            if (idx == current && mods[idx] != null && mods[idx].Visible) return;

            if (mods[idx] == null)
            {
                try { mods[idx] = CreateModule(idx); }
                catch (Exception ex)
                {
                    try
                    {
                        string lg = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "logs");
                        if (!System.IO.Directory.Exists(lg)) System.IO.Directory.CreateDirectory(lg);
                        System.IO.File.AppendAllText(System.IO.Path.Combine(lg, "模块载入错误.log"),
                            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  模块 " + idx + "  " + Names[idx] + "\r\n" + ex + "\r\n\r\n",
                            new System.Text.UTF8Encoding(true));
                    }
                    catch { }
                    Dlg.Show(this, "该模块载入失败：\r\n" + ex.Message, "运维总管",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }
            for (int i = 0; i < mods.Length; i++)
                if (mods[i] != null) mods[i].Visible = (i == idx);

            home.Visible = false;
            // 只在模块第一次挂上来时做一次装扮：切换回已建好的模块不再重复遍历控件树（切换更快）
            bool firstShow = (mods[idx].Parent != host);
            host.Controls.Add(mods[idx]);
            mods[idx].BringToFront();
            if (firstShow)
            {
                RoundModule(mods[idx]);
                Hover.Apply(mods[idx]);
                Skin.Apply(mods[idx]);       // 输入框统一高亮（淡金底 + 琥珀描边）
            }
            current = idx;
            int gidx = GroupOf(idx);
            top.Crumb = (gidx >= 0 ? GroupNames[gidx] + " · " : "") + Names[idx];
            top.Invalidate();
            if (rail.SelectedIndex != idx) { rail.SelectedIndex = idx; rail.Invalidate(); }        }

        Form CreateModule(int idx)
        {
            Form f;
            if (idx == 0)
            {
                ShareManager.MainForm sf = new ShareManager.MainForm();
                HideChrome(sf);
                Retitle(sf, "Windows 共享管理器", "共享管家");
                f = sf;
            }
            else if (idx == 1)
            {
                // 智能问答：本地知识库 + 可教模式 + 一键执行维护动作（v8.3 新增，v9.0 改千问风格，首页第二位）
                f = new SmartAssist.MainForm();
            }
            else if (idx == 2)
            {
                ScanToPc.MainForm cf = new ScanToPc.MainForm();
                f = cf;
            }
            else if (idx == 3)
            {
                PrinterFinder.MainForm pf = new PrinterFinder.MainForm();
                HideChrome(pf);
                PatchBanner(pf);
                f = pf;
            }
            else if (idx == 4)
            {
                // USB 端口设备监听：自带顶部标题条 + 操作按钮，保留它自己的头部
                UsbPortMonitor.MainForm uf = new UsbPortMonitor.MainForm();
                f = uf;
            }
            else if (idx == 5)
            {
                // 网络管家（NetPilot）：标题栏 / 左侧子导航 / 状态栏都是它自己的，原样嵌入
                string appDir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                NetPilot.HostsStore hs = new NetPilot.HostsStore(appDir, null);
                f = new NetPilot.MainForm(hs);
            }
            else if (idx == 6)
            {
                // 日志哨兵：融合自 ..\系统日志读取（采集脚本 + 原生表格，不依赖 IE 内核）
                f = new LogPage();
            }
            else if (idx == 7)
            {
                // 系统修复：融合自 ..\系统修复（SFC / DISM / netsh 等 26 项原生修复）
                WinSysRepair.MainForm rf = new WinSysRepair.MainForm();
                Retitle(rf, "Windows 系统修复工具", "系统修复");
                f = rf;
            }
            else if (idx == 8)
            {
                // 驱动备份：融合自 ..\驱动备份（pnputil / DISM 导出与导入恢复）
                f = new DriverBackupApp.MainForm();
            }
            else if (idx == 9)
            {
                // 注册表管理：RegMaster（浏览 / 搜索 / 编辑 / 导入导出，写前自动备份）
                f = new RegMaster.MainForm();
            }
            else if (idx == 10)
            {
                // 目录管家：FolderSteward（用户目录迁移 / 空间分析 / 大文件与缓存 / 应用数据）
                f = new FolderSteward.MainForm();
            }
            else if (idx == 11)
            {
                // 运行库医生：RuntimeMedic（运行库体检 / DLL 缺失诊断 / 一键修复）
                f = new RuntimeDoctor.MainForm();
            }
            else if (idx == 12)
            {
                // 重装方案：重装前备份方案 / 重装后还原方案 / 一键备份（v10.0 新增）
                f = new ReinstallPlan.MainForm();
            }
            else if (idx == 14)
            {
                // 磁盘清理：系统盘缓存/垃圾扫描、影响等级标注与分级清理（v11.0 新增）
                f = new DiskCleaner.MainForm();
            }
            else if (idx == 15)
            {
                // 电源管理：电源计划 / 睡眠休眠 / 超时合盖 / 电池（v11.0 新增）
                f = new PowerKit.MainForm();
            }
            else
            {
                // 服务医生：ServiceMedic（服务启动失败诊断 / 一键修复 / 错误码对照，v10.9 新增）
                f = new ServiceDoctor.MainForm();
            }

            f.TopLevel = false;
            f.FormBorderStyle = FormBorderStyle.None;
            f.AutoScaleMode = AutoScaleMode.None;
            f.MinimumSize = Size.Empty;
            f.MaximumSize = Size.Empty;
            f.Dock = DockStyle.Fill;
            f.BackColor = Pal.Bg;
            f.Resize += delegate { RoundModule(f); };
            return f;
        }

        static void HideChrome(Form f)
        {
            foreach (Control c in f.Controls)
            {
                string n = c.GetType().Name;
                bool isTitle = (n == "GlassTitleBar");
                bool isChrome = (n == "BufferedPanel" && c.Dock == DockStyle.Top);   // 各模块自带的系统标题条（ChromeForm 的 _bar）
                if (isTitle || isChrome) c.Visible = false;
            }
        }

        static void Retitle(Control root, string from, string to)
        {
            if (root is Label && ((Label)root).Text == from) ((Label)root).Text = to;
            foreach (Control c in root.Controls) Retitle(c, from, to);
        }

        static void PatchBanner(Form f) { PatchBannerInto(f); }

        static void PatchBannerInto(Control root)
        {
            foreach (Control c in root.Controls)
            {
                if (c is PrinterFinder.BannerPanel)
                {
                    PrinterFinder.BannerPanel bp = (PrinterFinder.BannerPanel)c;
                    bp.Title = "打印雷达";
                    bp.Subtitle = "PrintScout   ·   局域网打印机发现 · 型号识别 · 驱动定位与一键安装";
                }
                if (c.Controls.Count > 0) PatchBannerInto(c);
            }
        }
    }

    // ── 弹窗自检：把各类弹窗依次显示 → 自身 PrintWindow 截图 → 关闭 ──
    //    仅用于 UI 核对（运维总管 OpsMaster v9.0.exe --dlgshot <目录>），不参与正常使用流程
    static class DlgShot
    {
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

        public static void Run(string dir)
        {
            try { if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir); }
            catch { return; }

            // 打印雷达的两个安装窗口：先拍（后面几个选择器类窗口会弹模态阻塞）
            Shot(dir, "10_安装打印机", delegate
            {
                PrinterFinder.PrinterEntry demo = new PrinterFinder.PrinterEntry();
                demo.Ip = "192.168.1.50";
                demo.Host = "HP-LaserJet-M404";
                demo.Model = "HP LaserJet Pro M404dn";
                return new PrinterFinder.InstallForm(demo);
            }, 2200);
            Shot(dir, "11_添加USB打印机", delegate
            {
                return new PrinterFinder.UsbInstallForm();
            }, 2200);
            Shot(dir, "01_信息提示", delegate
            {
                return new MsgForm("已成功加入白名单。当前共 12 台设备在监听列表中。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1);
            });
            Shot(dir, "02_危险确认", delegate
            {
                return new MsgForm("确定要删除选中的 3 个共享吗？\r\n删除后该目录会立即从局域网下线，且无法恢复。", "删除确认",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            });
            Shot(dir, "03_单行输入", delegate
            {
                return new InputForm("重命名共享", "共享名", "Scan", false);
            });
            Shot(dir, "04_选择文件夹", delegate
            {
                return new FolderPickerForm("选择要共享的文件夹", "D:\\Scan");
            });
            Shot(dir, "05_USB弹窗", delegate
            {
                return new UsbPortMonitor.UiMessageForm("USB 值守", "移除设备",
                    "确定要移除「SanDisk Ultra USB 3.0」吗？移除后需要重新插拔才能识别。",
                    UsbPortMonitor.UiDialogKind.Warning, true, "移除设备", "取消", 460);
            });
            Shot(dir, "06_共享弹窗", delegate
            {
                return new ShareManager.MsgForm("共享已创建，局域网内其他电脑可通过 \\\\CHINAMI-L63EKG8\\Scan 访问。",
                    "共享管家", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            Shot(dir, "07_网络管家确认", delegate
            {
                return MakeHostDialog("禁用条目", "确定要禁用选中的 3 条 hosts 记录吗？禁用后立即生效。", true);
            });
            Shot(dir, "08_管理驱动器", delegate
            {
                return new ShareManager.DriveManagerForm();
            });
            Shot(dir, "09_日志修复建议", delegate
            {
                return new AdviceForm(AdviceForm.DemoItem());
            });
        }

        // 网络管家的确认框构造函数是 private，这里用反射造一个用于截图
        static Form MakeHostDialog(string title, string message, bool showCancel)
        {
            Type t = System.Reflection.Assembly.GetExecutingAssembly().GetType("NetPilot.ConfirmDialog");
            if (t == null) return null;
            System.Reflection.ConstructorInfo ci = t.GetConstructor(
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                null,
                new Type[] { typeof(string), typeof(string), typeof(string), typeof(string), typeof(bool), typeof(bool) },
                null);
            if (ci == null) return null;
            return (Form)ci.Invoke(new object[] { title, title, message, "确定", false, showCancel });
        }

        static void Shot(string dir, string name, Func<Form> make)
        {
            Shot(dir, name, make, 500);
        }

        static void Shot(string dir, string name, Func<Form> make, int waitMs)
        {
            Form f = null;
            try { f = make(); } catch { f = null; }
            if (f == null) return;
            try
            {
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(160, 120);
                f.ShowInTaskbar = false;
                f.Show();
                Pump(waitMs);
                string path = System.IO.Path.Combine(dir, name + ".png");
                Save(f, path);
                f.Close();
                Pump(250);
            }
            catch { }
            finally
            {
                try { if (f != null && !f.IsDisposed) f.Dispose(); } catch { }
            }
        }

        static void Pump(int ms)
        {
            DateTime end = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(30); }
        }

        static void Save(Form f, string path)
        {
            RECT r;
            if (!GetWindowRect(f.Handle, out r)) return;
            int w = Math.Max(1, r.R - r.L), h = Math.Max(1, r.B - r.T);
            using (Bitmap bmp = new Bitmap(w, h))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    PrintWindow(f.Handle, hdc, 2);
                    g.ReleaseHdc(hdc);
                }
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }

    // ── 兼容性自检：在任意一台 Windows 上跑一遍，输出系统/运行库/各模块依赖是否可用 ──
    //    用法：运维总管 OpsMaster v9.0.exe --compat <报告文件> [--silent]
    static class Compat
    {
        static System.Text.StringBuilder sb;
        static int pass, fail, skip;

        public static void Run(string outPath)
        {
            sb = new System.Text.StringBuilder();
            pass = fail = skip = 0;

            Line("运维总管 OpsMaster v11.2  兼容性自检报告");
            Line("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Line(new string('=', 64));

            Line("[系统环境]");
            Probe("操作系统", delegate
            {
                OperatingSystem os = Environment.OSVersion;
                string bits = Environment.Is64BitOperatingSystem ? "64 位" : "32 位";
                string sp = os.ServicePack ?? "";
                string edition = "";
                try
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    {
                        if (k != null)
                        {
                            object p = k.GetValue("ProductName");
                            if (p != null) edition = p.ToString();
                            object b = k.GetValue("CurrentBuild");
                            if (b != null) edition += " (Build " + b.ToString() + ")";
                        }
                    }
                }
                catch { }
                return os.VersionString + "  " + bits + "  " + sp + (edition.Length > 0 ? "  " + edition : "");
            });
            Probe(".NET 运行库", delegate
            {
                string rel = "";
                try
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                        @"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                    {
                        if (k != null) { object r = k.GetValue("Release"); if (r != null) rel = "  Release=" + r.ToString(); }
                    }
                }
                catch { }
                return "CLR " + Environment.Version + rel;
            });
            Probe("管理员权限", delegate
            {
                System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal p = new System.Security.Principal.WindowsPrincipal(id);
                bool admin = p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                return admin ? "已提权（共享/打印/HOSTS 模块可正常工作）" : "未提权（部分功能会提示需要管理员）";
            });
            Probe("中文字体（微软雅黑 / Segoe UI）", delegate
            {
                bool yahei = false, segoe = false;
                using (System.Drawing.Text.InstalledFontCollection fc = new System.Drawing.Text.InstalledFontCollection())
                {
                    foreach (System.Drawing.FontFamily ff in fc.Families)
                    {
                        string n = ff.Name;
                        if (n.IndexOf("Microsoft YaHei") >= 0) yahei = true;
                        if (n.IndexOf("Segoe UI") >= 0) segoe = true;
                    }
                }
                if (!yahei) throw new Exception("缺少微软雅黑，界面文字会变成宋体");
                return "微软雅黑 " + (yahei ? "有" : "无") + "，Segoe UI " + (segoe ? "有" : "无");
            });

            Line("");
            Line("[模块依赖]");
            Probe("本地知识库（智能问答）", delegate
            {
                int n = SmartAssist.AssistantEngine.BuiltinCount;
                SmartAssist.KbEntry hit = SmartAssist.AssistantEngine.MatchOnly("打印机脱机了怎么办");
                if (hit == null) throw new Exception("知识库加载了 " + n + " 条，但匹配自检未命中");
                return "内置 " + n + " 条，匹配自检命中「" + hit.Title + "」";
            });
            Probe("WMI 服务（Win32_Share）", delegate
            {
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_Share"))
                    return "共享 " + s.Get().Count + " 项";
            });
            Probe("WMI 服务（Win32_Printer）", delegate
            {
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_Printer"))
                    return "打印机 " + s.Get().Count + " 台";
            });
            Probe("WMI 服务（Win32_PnPEntity / USB）", delegate
            {
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher("SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB%'"))
                    return "USB 设备 " + s.Get().Count + " 个";
            });
            Probe("HOSTS 文件可读写", delegate
            {
                string p = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                    @"drivers\etc\hosts");
                if (!System.IO.File.Exists(p)) throw new Exception("找不到 hosts 文件：" + p);
                int n = 0;
                using (System.IO.StreamReader r = new System.IO.StreamReader(p, System.Text.Encoding.Default))
                    while (r.ReadLine() != null) n++;
                return "共 " + n + " 行  " + p;
            });
            Probe("PowerShell（脚本通道）", delegate
            {
                string outp = RunPS("$PSVersionTable.PSVersion.ToString()");
                if (outp.Trim().Length == 0) throw new Exception("PowerShell 调用无返回");
                return "PowerShell " + outp.Trim().Split('\n')[0].Trim();
            });
            Probe("SmbShare 模块（共享管理依赖）", delegate
            {
                string outp = RunPS("if (Get-Command Get-SmbShare -ErrorAction SilentlyContinue) { 'yes' } else { 'no' }").Trim();
                if (outp.StartsWith("yes")) return "可用";
                throw new Exception("本机缺少 SmbShare 模块，共享管家无法读取/设置共享权限");
            });
            Probe("PrintManagement 模块（打印机管理依赖）", delegate
            {
                string outp = RunPS("if (Get-Command Get-Printer -ErrorAction SilentlyContinue) { 'yes' } else { 'no' }").Trim();
                if (outp.StartsWith("yes")) return "可用";
                throw new Exception("本机缺少 PrintManagement 模块，打印雷达无法读取打印队列");
            });
            Probe("netsh wlan（Wi-Fi 管理）", delegate
            {
                string outp = Run("netsh", "wlan show interfaces");
                if (outp.IndexOf("无线", StringComparison.Ordinal) >= 0 ||
                    outp.IndexOf("Wireless", StringComparison.OrdinalIgnoreCase) >= 0) return "可用";
                skip++;
                return "本机无无线网卡或服务未启动（不影响其他模块）";
            });
            Probe("系统日志读取（第六模块，内置采集）", delegate
            {
                string exeDir = System.IO.Path.GetDirectoryName(Application.ExecutablePath);
                string dataDir = System.IO.Path.Combine(exeDir, "data");
                try { if (!System.IO.Directory.Exists(dataDir)) System.IO.Directory.CreateDirectory(dataDir); }
                catch { throw new Exception("数据目录无法创建：" + dataDir); }
                bool ps = Fusion.Ps.Available;
                return ps
                    ? "内置采集可用（进程内 PowerShell 引擎，不启动 powershell.exe），数据目录 " + dataDir
                    : "内置 PowerShell 引擎不可用（" + Fusion.Ps.ProbeError + "），采集会改用 powershell.exe";
            });
            Probe("pnputil 驱动枚举（驱动备份依赖）", delegate
            {
                string outp = Run("pnputil.exe", "/enum-drivers");
                int n = 0, idx = 0;
                while ((idx = outp.IndexOf(".inf", idx, StringComparison.OrdinalIgnoreCase)) >= 0) { n++; idx += 4; }
                if (n <= 0) throw new Exception("pnputil 没有返回任何 .inf 驱动包，驱动备份无法列出/导出驱动");
                return "可枚举驱动包 " + n + " 个";
            });
            Probe("DISM 组件存储服务（系统修复依赖）", delegate
            {
                string exe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Dism.exe");
                if (!System.IO.File.Exists(exe)) throw new Exception("找不到 Dism.exe：" + exe);
                string outp = Run("dism.exe", "/?");
                if (outp.Trim().Length == 0) throw new Exception("DISM 无法执行（可能被策略禁用或无权限）");
                return "可用  " + exe;
            });
            Probe("SFC 系统文件检查器（系统修复依赖）", delegate
            {
                string exe = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "sfc.exe");
                if (!System.IO.File.Exists(exe)) throw new Exception("找不到 sfc.exe：" + exe);
                return "可用  " + exe;
            });
            Probe("系统服务（LanmanServer / Spooler / PlugPlay）", delegate
            {
                string[] names = new string[] { "LanmanServer", "Spooler", "PlugPlay" };
                System.Text.StringBuilder b = new System.Text.StringBuilder();
                foreach (string n in names)
                {
                    string st = "未安装";
                    try
                    {
                        using (System.ServiceProcess.ServiceController sc = new System.ServiceProcess.ServiceController(n))
                            st = sc.Status.ToString();
                    }
                    catch { }
                    if (b.Length > 0) b.Append("，");
                    b.Append(n).Append("=").Append(st);
                }
                return b.ToString();
            });

            Line("");
            Line(new string('=', 64));
            Line("结果：PASS " + pass + " 项，FAIL " + fail + " 项，SKIP/NOTE " + skip + " 项");
            Line(fail == 0
                ? "结论：本机满足 运维总管 运行条件，十四个模块的依赖全部就绪。"
                : "结论：存在 " + fail + " 项不满足，请对照上面的 FAIL 行处理（多为 WMI 服务被禁用、缺 .NET 或权限不足）。");

            try
            {
                System.IO.File.WriteAllText(outPath, sb.ToString(), new System.Text.UTF8Encoding(true));
            }
            catch { }

            string brief = "兼容性自检完成：PASS " + pass + "，FAIL " + fail + "，SKIP " + skip +
                           "\r\n\r\n报告已保存到：\r\n" + outPath;
            if (silentMode) return;
            try
            {
                Dlg.Show(brief, "运维总管 兼容性自检",
                    MessageBoxButtons.OK, fail == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch { }
        }

        static void Line(string s) { sb.AppendLine(s); }

        // 只写报告、不弹窗（自动化批量巡检时用）
        public static void RunSilent(string outPath)
        {
            silentMode = true;
            try { Run(outPath); } catch { }
        }

        static bool silentMode;

        static void Probe(string name, Func<string> f)
        {
            try
            {
                string detail = f();
                pass++;
                sb.AppendLine("  [PASS] " + name + "：" + detail);
            }
            catch (Exception ex)
            {
                string msg = ex.Message == null ? ex.GetType().Name : ex.Message;
                if (msg.Length > 200) msg = msg.Substring(0, 200);
                fail++;
                sb.AppendLine("  [FAIL] " + name + "：" + msg);
            }
        }

        static string RunPS(string script)
        {
            // 优先在进程内执行（不产生 powershell.exe 进程，避免被杀软拦截）
            string err;
            int code;
            string outp = Ps.Run(script, 15000, out err, out code);
            if (outp != null) return outp;
            return Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" +
                script.Replace("\"", "\\\"") + "\"");
        }

        static string Run(string exe, string args)
        {
            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = System.Text.Encoding.UTF8;
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit(15000);
                return o;
            }
        }
    }

    static class Program
    {
        public static bool PrevCrash;   // v6.8：上次是否异常退出（运行标记残留）

        [STAThread]
        static void Main(string[] args)
        {
            // USB 模块的安全移除会以管理员身份重新拉起本程序：运维总管 OpsMaster v9.0.exe --eject "<实例ID>"
            // 这个子进程只做移除并弹结果框，不进主界面；--certdiag 则直接进 USB 模块做证书诊断。
            int page = -1;  // --page N：启动时直接进第 N 个模块（1~16），0 = 首页卡片（截图自检用）
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] == null ? "" : args[i].Trim();
                    if (a.Equals("--page", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int n;
                        if (int.TryParse((args[i + 1] ?? "").Trim(), out n) && n >= 0 && n <= 16) page = n - 1;
                    }
                    // --assisttab N / --assistask "<问题>"：智能问答的截图自检入口（--page 2 配合使用）
                    if (a.Equals("--assisttab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int n;
                        if (int.TryParse((args[i + 1] ?? "").Trim(), out n) && n >= 0 && n <= 3) SmartAssist.MainForm.StartTab = n;
                    }
                    if (a.Equals("--assistask", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        SmartAssist.MainForm.StartAsk = (args[i + 1] ?? "").Trim();
                    }
                    // --logtab N：配合 --page 6，启动时直接切到日志分段的第 N 个（1~4），用于截图自检
                    if (a.Equals("--logtab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int n;
                        if (int.TryParse((args[i + 1] ?? "").Trim(), out n) && n >= 1 && n <= 4) LogPage.StartTab = n - 1;
                    }
                    // --svcpage N / --svcdiag <服务名>：配合 --page 14，服务医生的截图自检入口
                    if (a.Equals("--svcpage", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int n;
                        if (int.TryParse((args[i + 1] ?? "").Trim(), out n) && n >= 0 && n <= 2) ServiceDoctor.MainForm.StartPage = n;
                    }
                    if (a.Equals("--svcdiag", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        ServiceDoctor.MainForm.StartDiag = (args[i + 1] ?? "").Trim();
                    }
                    // --foldertab N（1~5）：配合 --page 11，目录管家的子页截图自检入口
                    if (a.Equals("--foldertab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int n;
                        if (int.TryParse((args[i + 1] ?? "").Trim(), out n) && n >= 1 && n <= 5)
                            FolderSteward.MainForm.StartTab = n - 1;
                    }
                    // --retab N（1~5）：配合 --page 13，重装方案的页签截图自检入口（1 备份方案 … 5 备份记录）
                    if (a.Equals("--retab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int n;
                        if (int.TryParse((args[i + 1] ?? "").Trim(), out n) && n >= 1 && n <= 5)
                            ReinstallPlan.MainForm.StartTab = n - 1;
                    }
                    // --ps-run <脚本.ps1>：脚本宿主。打印雷达的驱动安装等以管理员身份运行这里，
                    // 由本程序在进程内跑脚本，不再启动 powershell.exe（避免被杀毒软件拦截）
                    if (a.Equals("--ps-run", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        string scriptPath = (args[i + 1] ?? "").Trim();
                        string psErr;
                        int psCode;
                        Ps.RunFile(scriptPath, 1800000, out psErr, out psCode);
                        try
                        {
                            string lg = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "logs");
                            System.IO.Directory.CreateDirectory(lg);
                            System.IO.File.AppendAllText(System.IO.Path.Combine(lg, "脚本宿主.log"),
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + scriptPath + "  退出码 " + psCode +
                                (string.IsNullOrEmpty(psErr) ? "" : "  错误：" + psErr) + Environment.NewLine,
                                new System.Text.UTF8Encoding(true));
                        }
                        catch { }
                        Environment.Exit(psCode < 0 ? 1 : psCode);
                        return;
                    }
                    // --compat <报告文件>：在任意 Windows 上跑一遍兼容性自检
                    if (a.Equals("--compat", StringComparison.OrdinalIgnoreCase))
                    {
                        string rp = (i + 1 < args.Length && args[i + 1] != null && args[i + 1].Trim().Length > 0)
                            ? args[i + 1].Trim()
                            : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "兼容性自检.txt");
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        if (args.Length > i + 2 && (args[i + 2] ?? "").Trim().Equals("--silent", StringComparison.OrdinalIgnoreCase))
                            Compat.RunSilent(rp);
                        else
                            Compat.Run(rp);
                        return;
                    }
                    // --logcollect N：命令行直接采一次系统日志（自检用，不弹界面）
                    if (a.Equals("--logcollect", StringComparison.OrdinalIgnoreCase))
                    {
                        int days = 7;
                        if (i + 1 < args.Length) int.TryParse((args[i + 1] ?? "").Trim(), out days);
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        string msg;
                        int cnt;
                        bool ok = LogPage.CollectOnce(days, out msg, out cnt);
                        try
                        {
                            string lg = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "logs");
                            System.IO.Directory.CreateDirectory(lg);
                            System.IO.File.WriteAllText(System.IO.Path.Combine(lg, "日志采集自检.txt"),
                                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + (ok ? "OK" : "FAIL") + "  " + msg,
                                new System.Text.UTF8Encoding(true));
                        }
                        catch { }
                        return;
                    }
                    // --dlgshot <目录>：把各类弹窗依次弹出来自截图后关闭，用于核对弹窗 UI
                    if (a.Equals("--dlgshot", StringComparison.OrdinalIgnoreCase))
                    {
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        Chrome.AutoHook();
                        DlgShot.Run(i + 1 < args.Length ? args[i + 1] : ".");
                        return;
                    }
                    if (a.Equals("--eject", StringComparison.OrdinalIgnoreCase) ||
                        a.Equals("--certdiag", StringComparison.OrdinalIgnoreCase) ||
                        a.Equals("--selfcheck", StringComparison.OrdinalIgnoreCase))
                    {
                        UsbPortMonitor.Program.Main(args);
                        return;
                    }
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // --drivemanager / --mapdrive：以管理员身份重新拉起后直接打开对应窗口
            // （「管理驱动器」里的「选择运行方式」用这两个入口）
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] == null ? "" : args[i].Trim();
                    if (a.Equals("--drivemanager", StringComparison.OrdinalIgnoreCase))
                    {
                        Application.Run(new ShareManager.DriveManagerForm());
                        return;
                    }
                    if (a.Equals("--mapdrive", StringComparison.OrdinalIgnoreCase))
                    {
                        Application.Run(new ShareManager.MapDriveForm());
                        return;
                    }
                }
            }

            // 系统版本兜底：本程序只支持 Windows 8 及以上（Win7 已不再支持，相关分支已剔除）
            try
            {
                Version v = Environment.OSVersion.Version;
                if (v.Major < 6 || (v.Major == 6 && v.Minor < 2))
                {
                    Dlg.Show("本程序需要 Windows 8 或更高版本（Windows 7 已不再支持）。\r\n当前系统：" + Environment.OSVersion.VersionString,
                        "无法启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            catch { }

            Chrome.AutoHook();          // 二级窗口统一套玻璃外壳
            // v6.8：崩溃日志 + 上次异常退出提示（运行标记写在 logs\运行标记.txt，正常退出时删除）
            string markPath = System.IO.Path.Combine(OpsEnv.LogDir, "运行标记.txt");
            try
            {
                OpsEnv.Ensure(OpsEnv.LogDir);
                if (System.IO.File.Exists(markPath)) Program.PrevCrash = true;
                System.IO.File.WriteAllText(markPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            catch { }
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
                {
                    Crash.Write(e.Exception, "界面线程");
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    Crash.Write(e.ExceptionObject as Exception, "后台线程");
                };
                Application.ApplicationExit += delegate
                {
                    try { if (System.IO.File.Exists(markPath)) System.IO.File.Delete(markPath); } catch { }
                };
            }
            catch { }
            Theme2.Init();              // v6.8：套用上次保存的深色 / 浅色主题

            // --dark / --light：临时覆盖主题（截图自检、命令行调试用，不写设置）
            bool checkupShot = false;
            int checkupTab = 0;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] == null ? "" : args[i].Trim();
                    if (a.Equals("--dark", StringComparison.OrdinalIgnoreCase)) Pal.Apply(true);
                    else if (a.Equals("--light", StringComparison.OrdinalIgnoreCase)) Pal.Apply(false);
                    else if (a.Equals("--checkup", StringComparison.OrdinalIgnoreCase)) checkupShot = true;
                    else if (a.Equals("--checktab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        int n;
                        if (int.TryParse((args[i + 1] ?? "").Trim(), out n) && n >= 1 && n <= 2) checkupTab = n;
                    }
                }
            }

            // 消息循环：切换主题时重建整个界面（保留当前模块），不需要重启进程
            while (true)
            {
                FusionShell shell = new FusionShell(page);
                if (checkupShot)
                {
                    bool fired = false;
                    shell.Shown += delegate
                    {
                        if (fired) return;
                        fired = true;
                        try
                        {
                            CheckupForm.StartTab = checkupTab;
                            Checkup.Run(shell, null);
                        }
                        catch { }
                    };
                }
                Application.Run(shell);
                if (!Theme2.RestartRequested) break;
                Theme2.RestartRequested = false;
                page = Theme2.RestartPage;
            }
            Tray2.Dispose();
        }
    }
}
