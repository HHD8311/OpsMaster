using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

namespace UsbPortMonitor
{
    // 运行环境信息（写进启动日志与自检报告，方便在不同 Windows 版本上排查）
    internal static class AppEnv
    {
        public static int DotNetRelease()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("Release");
                        if (v != null) return Convert.ToInt32(v);
                    }
                }
            }
            catch { }
            return 0;
        }

        public static string DotNetVersion()
        {
            int r = DotNetRelease();
            if (r >= 533320) return "4.8.1";
            if (r >= 528040) return "4.8";
            if (r >= 461808) return "4.7.2";
            if (r >= 461308) return "4.7.1";
            if (r >= 460798) return "4.7";
            if (r >= 394802) return "4.6.2";
            if (r >= 394254) return "4.6.1";
            if (r >= 393295) return "4.6";
            if (r >= 379893) return "4.5.2";
            if (r >= 378675) return "4.5.1";
            if (r >= 378389) return "4.5";
            try { return Environment.Version.ToString(); } catch { return "未知"; }
        }

        public static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static string OsCaption()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        string p = Convert.ToString(k.GetValue("ProductName"));
                        string b = Convert.ToString(k.GetValue("CurrentBuild"));
                        if (string.IsNullOrEmpty(b)) b = Convert.ToString(k.GetValue("CurrentBuildNumber"));
                        string sp = Convert.ToString(k.GetValue("CSDVersion"));
                        // Windows 11 的注册表 ProductName 仍写着 "Windows 10 ..."（微软为兼容性保留），按 Build 号纠正显示
                        int buildNo = 0;
                        int.TryParse(b, out buildNo);
                        if (buildNo >= 22000 && !string.IsNullOrEmpty(p) &&
                            p.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
                            p = "Windows 11" + p.Substring("Windows 10".Length);
                        if (!string.IsNullOrEmpty(p))
                            return p.Trim() + (string.IsNullOrEmpty(sp) ? "" : " " + sp.Trim()) + (string.IsNullOrEmpty(b) ? "" : " (Build " + b + ")");
                    }
                }
            }
            catch { }
            return Environment.OSVersion.VersionString;
        }

        public static string Describe()
        {
            return OsCaption() + " · " + (IntPtr.Size == 8 ? "64 位" : "32 位") + " · .NET " + DotNetVersion();
        }
    }

    // 界面统一字体：Microsoft YaHei UI（Windows 8 / 8.1 / 10 / 11 系统自带）
    internal static class UiFont
    {
        private const string familyName = "Microsoft YaHei UI";

        public static string Family { get { return familyName; } }

        public static Font Get(float size)
        {
            return Get(size, FontStyle.Regular);
        }

        public static Font Get(float size, FontStyle style)
        {
            try { return new Font(familyName, size, style); }
            catch { return new Font(SystemFonts.DefaultFont.FontFamily, size, style); }
        }
    }

    internal enum UiDialogKind { Info, Success, Question, Warning, Danger }

    // 统一风格的弹窗组件（替代系统 MessageBox），与主界面保持一致的字体、配色、按钮与留白
    internal static class UiKit
    {
        public static Color Primary { get { return Fusion.Pal.Primary; } }
        public static Color PrimaryHover { get { return Fusion.Pal.PrimaryDeep; } }
        public static Color BorderGray { get { return Fusion.Pal.Line; } }
        public static Color TextDark { get { return Fusion.Pal.Text; } }
        public static Color TextBody { get { return Fusion.Pal.Sub; } }
        public static Color TextMuted { get { return Fusion.Pal.Sub; } }
        public static Color Divider { get { return Fusion.Pal.LineSoft; } }
        public static Color HoverGray { get { return Fusion.Pal.Hover; } }

        public static Font BodyFont() { return UiFont.Get(9.5f); }
        public static Font HeadingFont() { return UiFont.Get(12.5f, FontStyle.Bold); }

        public static Color AccentOf(UiDialogKind kind)
        {
            switch (kind)
            {
                case UiDialogKind.Success: return Color.FromArgb(22, 163, 74);
                case UiDialogKind.Warning: return Color.FromArgb(217, 119, 6);
                case UiDialogKind.Danger: return Color.FromArgb(220, 38, 38);
                default: return Primary;
            }
        }

        public static string GlyphOf(UiDialogKind kind)
        {
            switch (kind)
            {
                case UiDialogKind.Success: return "✓";
                case UiDialogKind.Warning: return "!";
                case UiDialogKind.Danger: return "!";
                case UiDialogKind.Question: return "?";
                default: return "i";
            }
        }

        // 圆形图标徽标（按类型着色 + 白色符号）
        public static Panel MakeBadge(UiDialogKind kind, int size)
        {
            Color accent = AccentOf(kind);
            string glyph = GlyphOf(kind);
            Panel p = new Panel();
            p.Size = new Size(size, size);
            p.BackColor = Color.White;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (SolidBrush b = new SolidBrush(accent)) g.FillEllipse(b, 0, 0, size - 1, size - 1);
                using (Font gf = UiFont.Get(size * 0.42f, FontStyle.Bold))
                using (SolidBrush wb = new SolidBrush(Color.White))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(glyph, gf, wb, new RectangleF(0, 0, size, size), sf);
                }
            };
            return p;
        }

        // 统一按钮样式：主按钮（蓝底白字）/ 次按钮（白底灰边）
        public static Button MakeButton(string text, bool primary, int width)
        {
            Button b = new Button();
            b.Text = text;
            b.Size = new Size(width, 36);
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            b.Font = BodyFont();
            if (primary)
            {
                b.BackColor = Primary;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
                b.FlatAppearance.MouseOverBackColor = PrimaryHover;
                b.FlatAppearance.MouseDownBackColor = Fusion.Pal.PrimaryDeep;
            }
            else
            {
                b.BackColor = Color.White;
                b.ForeColor = TextBody;
                b.FlatAppearance.BorderSize = 1;
                b.FlatAppearance.BorderColor = BorderGray;
                b.FlatAppearance.MouseOverBackColor = HoverGray;
                b.FlatAppearance.MouseDownBackColor = Fusion.Pal.LineSoft;
            }
            return b;
        }

        public static Button MakeButtonAuto(string text, bool primary)
        {
            int w = TextRenderer.MeasureText(text, BodyFont()).Width + 44;
            if (w < 100) w = 100;
            return MakeButton(text, primary, w);
        }
    }

    // 消息 / 确认弹窗：顶部色条 + 圆形图标 + 粗体标题 + 正文 + 右下角主次按钮
    internal sealed class UiMessageForm : Form
    {
        public UiMessageForm(string title, string heading, string body, UiDialogKind kind,
            bool showCancel, string okText, string cancelText, int width)
        {
            Color accent = UiKit.AccentOf(kind);
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Color.White;
            Font = UiKit.BodyFont();
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            int W = width;
            int padX = 28;
            int badge = 46;
            int textX = padX + badge + 18;
            int textW = W - textX - 28;

            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 4;
            bar.BackColor = accent;

            Panel pBadge = UiKit.MakeBadge(kind, badge);
            pBadge.Location = new Point(padX, 24);

            Label lblHead = new Label();
            lblHead.AutoSize = true;
            lblHead.MaximumSize = new Size(textW, 0);
            lblHead.Font = UiKit.HeadingFont();
            lblHead.ForeColor = (kind == UiDialogKind.Danger) ? Color.FromArgb(185, 28, 28) : UiKit.TextDark;
            lblHead.UseMnemonic = false;
            lblHead.Text = heading ?? "";
            lblHead.Location = new Point(textX, 26);
            Controls.Add(lblHead);

            int bottom = lblHead.Bottom;
            if (!string.IsNullOrEmpty(body))
            {
                Label lblBody = new Label();
                lblBody.AutoSize = true;
                lblBody.MaximumSize = new Size(textW, 0);
                lblBody.Font = UiKit.BodyFont();
                lblBody.ForeColor = UiKit.TextBody;
                lblBody.UseMnemonic = false;
                lblBody.Text = body;
                lblBody.Location = new Point(textX, bottom + 10);
                Controls.Add(lblBody);
                bottom = lblBody.Bottom;
            }

            Controls.Add(pBadge);

            int dividerY = bottom + 24;
            Panel div = new Panel();
            div.Location = new Point(0, dividerY);
            div.Size = new Size(W, 1);
            div.BackColor = UiKit.Divider;
            Controls.Add(div);

            int btnY = dividerY + 18;
            Button ok = UiKit.MakeButtonAuto(string.IsNullOrEmpty(okText) ? "确定" : okText, true);
            ok.DialogResult = DialogResult.OK;
            ok.Location = new Point(W - padX - ok.Width, btnY);
            Controls.Add(ok);
            AcceptButton = ok;

            if (showCancel)
            {
                Button cancel = UiKit.MakeButtonAuto(string.IsNullOrEmpty(cancelText) ? "取消" : cancelText, false);
                cancel.DialogResult = DialogResult.Cancel;
                cancel.Location = new Point(ok.Left - 12 - cancel.Width, btnY);
                Controls.Add(cancel);
                CancelButton = cancel;
            }
            else
            {
                CancelButton = ok;
            }

            Controls.Add(bar);
            ClientSize = new Size(W, btnY + 36 + 20);
        }
    }

    internal static class UiDialog
    {
        public static DialogResult Show(IWin32Window owner, string title, string heading, string body,
            UiDialogKind kind, bool showCancel, string okText, string cancelText, int width)
        {
            using (UiMessageForm f = new UiMessageForm(title, heading, body, kind, showCancel, okText, cancelText, width))
                return f.ShowDialog(owner);
        }

        public static void Info(IWin32Window owner, string title, string heading, string body)
        {
            Show(owner, title, heading, body, UiDialogKind.Info, false, "知道了", null, 460);
        }

        public static void Success(IWin32Window owner, string title, string heading, string body)
        {
            Show(owner, title, heading, body, UiDialogKind.Success, false, "知道了", null, 460);
        }

        public static void Warn(IWin32Window owner, string title, string heading, string body)
        {
            Show(owner, title, heading, body, UiDialogKind.Warning, false, "知道了", null, 460);
        }

        public static bool Confirm(IWin32Window owner, string title, string heading, string body,
            UiDialogKind kind, string okText)
        {
            return Confirm(owner, title, heading, body, kind, okText, 480);
        }

        public static bool Confirm(IWin32Window owner, string title, string heading, string body,
            UiDialogKind kind, string okText, int width)
        {
            return Show(owner, title, heading, body, kind, true, string.IsNullOrEmpty(okText) ? "确定" : okText, "取消", width) == DialogResult.OK;
        }
    }
}
