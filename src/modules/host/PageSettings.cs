using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  设置页：保存/备份/编码/诊断 DNS/数据目录
    // ================================================================
    internal sealed class PageSettings : PageBase
    {
        private Panel scroll;
        private List<SetCard> cards = new List<SetCard>();

        private ToggleSwitch swAutoBackup, swFlushDns, swNormalize, swShowDisabled;
        private FlatButton[] segMaxBackups, segEncoding, segEol, segDns;
        private Chip chipRo;
        private FlatButton btnClearRo;
        private InputShell customDnsBox;

        private bool initing = true;

        private static readonly int[] MaxBackupValues = new int[] { 10, 20, 50, 100, 0 };
        private static readonly string[] MaxBackupLabels = new string[] { "10 份", "20 份", "50 份", "100 份", "不限" };
        private static readonly string[] DnsValues = new string[] { "223.5.5.5", "119.29.29.29", "8.8.8.8", "1.1.1.1" };
        private static readonly string[] DnsLabels = new string[] { "阿里 223.5.5.5", "腾讯 119.29.29.29", "Google 8.8.8.8", "Cloudflare 1.1.1.1" };

        public PageSettings(AppState state) : base(state)
        {
            scroll = new Panel();
            scroll.Dock = DockStyle.Fill;
            scroll.BackColor = Theme.Bg;
            scroll.AutoScroll = true;
            scroll.Resize += delegate { LayoutCards(); };
            Controls.Add(scroll);

            BuildSaveCard();
            BuildFileCard();
            BuildDiagCard();
            BuildAboutCard();

            initing = false;
            LayoutCards();
            app.HostsSaved += delegate { RefreshRoState(); };
        }

        private void BuildSaveCard()
        {
            SetCard c = new SetCard("保存与备份", "控制写入 hosts 时的自动保护与格式处理，修改后立即生效");
            swAutoBackup = new ToggleSwitch();
            swAutoBackup.Checked = app.Settings.AutoBackup;
            swAutoBackup.CheckedChanged += delegate { if (initing) return; app.Settings.AutoBackup = swAutoBackup.Checked; Commit("保存前自动备份：" + OnOff(swAutoBackup.Checked)); };
            c.AddRow("保存前自动备份", "每次写入 hosts 之前，自动把原文件复制到 data\\backups（推荐开启）", swAutoBackup);

            swFlushDns = new ToggleSwitch();
            swFlushDns.Checked = app.Settings.FlushDnsAfterSave;
            swFlushDns.CheckedChanged += delegate { if (initing) return; app.Settings.FlushDnsAfterSave = swFlushDns.Checked; Commit("保存后自动刷新 DNS 缓存：" + OnOff(swFlushDns.Checked)); };
            c.AddRow("保存后自动刷新 DNS 缓存", "执行 ipconfig /flushdns，让新的 hosts 映射立即生效", swFlushDns);

            swNormalize = new ToggleSwitch();
            swNormalize.Checked = app.Settings.NormalizeOnSave;
            swNormalize.CheckedChanged += delegate { if (initing) return; app.Settings.NormalizeOnSave = swNormalize.Checked; Commit("保存时整理格式：" + OnOff(swNormalize.Checked)); };
            c.AddRow("保存时整理格式", "把 IP 对齐到第 20 列、压缩多余空格并统一换行符（关闭则尽量保留条目原样）", swNormalize);

            segMaxBackups = MakeSegGroup(MaxBackupLabels, new string[] { "10", "20", "50", "100", "0" }, new int[] { 64, 64, 64, 72, 64 }, delegate(object s, EventArgs e)
            {
                int v = int.Parse(((FlatButton)s).Tag.ToString());
                app.Settings.MaxBackups = v;
                SelectSeg(segMaxBackups, v.ToString());
                Commit("备份保留数量：" + (v == 0 ? "不限" : v + " 份"));
            });
            c.AddRow("备份保留数量", "超过数量时自动删除最旧的备份；0 / 不限 表示不清理", MakeSegHost(segMaxBackups));
            SelectSeg(segMaxBackups, app.Settings.MaxBackups.ToString());
            AddCard(c);
        }

        private void BuildFileCard()
        {
            SetCard c = new SetCard("hosts 文件与显示", "编码、换行符、只读属性与文件位置");
            swShowDisabled = new ToggleSwitch();
            swShowDisabled.Checked = app.Settings.ShowDisabled;
            swShowDisabled.CheckedChanged += delegate { if (initing) return; app.Settings.ShowDisabled = swShowDisabled.Checked; Commit("显示已禁用条目：" + OnOff(swShowDisabled.Checked)); };
            c.AddRow("在“全部”视图中显示已禁用条目", "关闭后“全部”只显示启用中的记录；被禁用的条目仍可在“已禁用”筛选中查看", swShowDisabled);

            segEncoding = MakeSegGroup(new string[] { "UTF-8（推荐）", "ANSI / GBK" }, new string[] { "utf-8", "ansi" }, new int[] { 132, 112 }, delegate(object s, EventArgs e)
            {
                string v = ((FlatButton)s).Tag.ToString();
                app.Settings.EncodingName = v;
                SelectSeg(segEncoding, v);
                Commit("保存编码：" + (v == "ansi" ? "ANSI / GBK" : "UTF-8"));
            });
            SelectSeg(segEncoding, app.Settings.EncodingName);
            c.AddRow("hosts 文件编码", "UTF-8 支持中文备注（推荐）；个别旧软件读取乱码时可切换为 ANSI（GBK）", MakeSegHost(segEncoding));

            segEol = MakeSegGroup(new string[] { "Windows（CRLF）", "Unix（LF）" }, new string[] { "crlf", "lf" }, new int[] { 142, 108 }, delegate(object s, EventArgs e)
            {
                string v = ((FlatButton)s).Tag.ToString();
                app.Settings.Eol = v;
                SelectSeg(segEol, v);
                Commit("换行符：" + (v == "lf" ? "Unix（LF）" : "Windows（CRLF）"));
            });
            SelectSeg(segEol, app.Settings.Eol);
            c.AddRow("保存时的换行符", "Windows 记事本习惯使用 CRLF；如 hosts 要给 Linux 侧工具读取可选 LF", MakeSegHost(segEol));

            Panel roPanel = new Panel();
            roPanel.BackColor = Theme.Card;
            roPanel.Size = new Size(270, 34);
            chipRo = new Chip("可写", Theme.OkSoft, Theme.OkBorder, Theme.Ok);
            chipRo.Location = new Point(0, 4);
            roPanel.Controls.Add(chipRo);
            btnClearRo = new FlatButton("解除只读锁定", ButtonKind.Secondary, IconKind.Lock, 128, 34);
            btnClearRo.Location = new Point(142, 0);
            btnClearRo.Click += delegate
            {
                try
                {
                    app.Store.ClearReadOnly();
                    app.RefreshMeta();
                    RefreshRoState();
                    app.RaiseSettings();
                    StatusOk("已解除 hosts 文件的只读属性，现在可以保存了");
                }
                catch (Exception ex)
                {
                    ConfirmDialog.Alert(this, "解除只读失败", ex.Message, true);
                }
            };
            roPanel.Controls.Add(btnClearRo);
            c.AddRow("hosts 文件属性", "若文件被设为只读，保存会被拒绝；解除只读锁定后即可正常写入", roPanel);
            RefreshRoState();

            Panel locPanel = new Panel();
            locPanel.BackColor = Theme.Card;
            locPanel.Size = new Size(280, 34);
            FlatButton btnOpenDir = new FlatButton("打开所在文件夹", ButtonKind.Secondary, IconKind.Folder, 132, 34);
            btnOpenDir.Location = new Point(0, 0);
            btnOpenDir.Click += delegate { OpenFolder(Path.GetDirectoryName(app.Store.HostsPath)); };
            FlatButton btnNotepad = new FlatButton("用记事本打开", ButtonKind.Secondary, IconKind.Document, 132, 34);
            btnNotepad.Location = new Point(140, 0);
            btnNotepad.Click += delegate
            {
                try { Process.Start("notepad.exe", "\"" + app.Store.HostsPath + "\""); } catch { }
            };
            locPanel.Controls.Add(btnOpenDir);
            locPanel.Controls.Add(btnNotepad);
            c.AddRow("hosts 文件位置", app.Store.HostsPath, locPanel);
            AddCard(c);
        }

        private void BuildDiagCard()
        {
            SetCard c = new SetCard("诊断检测", "“诊断检测”页会用公共 DNS 解析结果与系统解析结果做对比");
            segDns = MakeSegGroup(DnsLabels, DnsValues, new int[] { 124, 138, 118, 140 }, delegate(object s, EventArgs e)
            {
                string v = ((FlatButton)s).Tag.ToString();
                app.Settings.PublicDns = v;
                SelectSeg(segDns, v);
                Commit("公共 DNS 服务器：" + v);
            });
            SelectSeg(segDns, app.Settings.PublicDns);
            c.AddRow("公共 DNS 服务器", "默认使用阿里公共 DNS 223.5.5.5；点击即可切换，检测页会用它来对比解析结果", MakeSegHost(segDns));

            Panel custom = new Panel();
            custom.BackColor = Theme.Card;
            custom.Size = new Size(276, 36);
            customDnsBox = InputShell.Single("自定义 IP，如 114.114.114.114", 190, 36);
            customDnsBox.Location = new Point(0, 0);
            customDnsBox.Inner.KeyDown += delegate(object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; ApplyCustomDns(); } };
            custom.Controls.Add(customDnsBox);
            FlatButton btnApplyDns = new FlatButton("应用", ButtonKind.Secondary, IconKind.None, 72, 36);
            btnApplyDns.Location = new Point(200, 0);
            btnApplyDns.Click += delegate { ApplyCustomDns(); };
            custom.Controls.Add(btnApplyDns);
            c.AddRow("自定义公共 DNS", "如需使用内网 DNS 或其它公共 DNS（如 114.114.114.114），填入 IPv4 地址后点「应用」", custom);
            AddCard(c);
        }

        private void BuildAboutCard()
        {
            SetCard c = new SetCard("关于与数据", "NetPilot · 网络管家");
            Panel dataPanel = new Panel();
            dataPanel.BackColor = Theme.Card;
            dataPanel.Size = new Size(276, 34);
            FlatButton btnOpen = new FlatButton("打开数据目录", ButtonKind.Secondary, IconKind.Folder, 124, 34);
            btnOpen.Location = new Point(0, 0);
            btnOpen.Click += delegate { OpenFolder(app.Store.DataDir); };
            FlatButton btnLog = new FlatButton("查看今日日志", ButtonKind.Secondary, IconKind.Document, 124, 34);
            btnLog.Location = new Point(132, 0);
            btnLog.Click += delegate
            {
                string f = Path.Combine(app.Store.LogDir, "hosts_" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                if (!File.Exists(f)) { ConfirmDialog.Alert(this, "暂无日志", "今天还没有操作日志。", false); return; }
                try { Process.Start("notepad.exe", "\"" + f + "\""); } catch { }
            };
            dataPanel.Controls.Add(btnOpen);
            dataPanel.Controls.Add(btnLog);
            c.AddRow("数据目录（设置 / 备份 / 方案 / 日志）", app.Store.DataDir, dataPanel);

            Label aboutDesc = new Label();
            aboutDesc.Text = "hosts 是 Windows 的本地域名解析文件（C:\\Windows\\System32\\drivers\\etc\\hosts），优先级高于 DNS。\r\n本工具所有数据只保存在本机：每次写入前自动备份（可关闭），写入后回读校验，失败会给出原因。";
            aboutDesc.Font = Theme.FSmall;
            aboutDesc.ForeColor = Theme.TextSub;
            aboutDesc.BackColor = Theme.Card;
            aboutDesc.AutoSize = false;
            aboutDesc.UseMnemonic = false;
            c.AddCustomBlock("提示", aboutDesc, 78);
            AddCard(c);
        }

        // ---------------- 小工具 ----------------
        private static string OnOff(bool b) { return b ? "开启" : "关闭"; }

        private FlatButton[] MakeSegGroup(string[] labels, string[] values, int[] widths, EventHandler onClick)
        {
            FlatButton[] arr = new FlatButton[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                FlatButton b = new FlatButton(labels[i], ButtonKind.Secondary, IconKind.None, widths[i], 32);
                b.Tag = values[i];
                b.Click += onClick;
                arr[i] = b;
            }
            return arr;
        }

        private Panel MakeSegHost(FlatButton[] group)
        {
            Panel p = new Panel();
            p.BackColor = Theme.Card;
            int total = 0;
            foreach (FlatButton b in group) total += b.Width;
            total += 6 * (group.Length - 1);
            p.Size = new Size(total, 32);
            int x = 0;
            foreach (FlatButton b in group)
            {
                b.Location = new Point(x, 0);
                p.Controls.Add(b);
                x += b.Width + 6;
            }
            return p;
        }

        private void SelectSeg(FlatButton[] group, string value)
        {
            foreach (FlatButton b in group)
            {
                bool on = b.Tag != null && b.Tag.ToString() == value;
                b.Kind = on ? ButtonKind.SegmentOn : ButtonKind.Secondary;
            }
        }

        private void RefreshRoState()
        {
            if (chipRo == null) return;
            app.RefreshMeta();
            if (app.HostsReadOnly)
            {
                chipRo.Set("只读（禁止写入）", Theme.DangerSoft, Theme.DangerBorder, Theme.Danger);
                btnClearRo.Enabled = true;
                btnClearRo.Location = new Point(chipRo.Width + 8, 0);
            }
            else
            {
                chipRo.Set("可写", Theme.OkSoft, Theme.OkBorder, Theme.Ok);
                btnClearRo.Enabled = false;
                btnClearRo.Location = new Point(chipRo.Width + 8, 0);
            }
        }

        private void ApplyCustomDns()
        {
            string ip = customDnsBox.Value.Trim();
            if (!HostsDocument.IsValidIPv4(ip))
            {
                ConfirmDialog.Alert(this, "IP 格式不正确", "请填写合法的 IPv4 地址，例如 114.114.114.114。", false);
                customDnsBox.Inner.Focus();
                return;
            }
            app.Settings.PublicDns = ip;
            SelectSeg(segDns, ip);
            customDnsBox.Value = "";
            Commit("公共 DNS 服务器：" + ip);
        }

        private void Commit(string what)
        {
            app.SaveSettings();
            app.RaiseSettings();
            Status("设置已保存 · " + what);
        }

        private void OpenFolder(string path)
        {
            try { Directory.CreateDirectory(path); Process.Start("explorer.exe", "\"" + path + "\""); } catch { }
        }

        private void AddCard(SetCard c)
        {
            cards.Add(c);
            scroll.Controls.Add(c);
        }

        private void LayoutCards()
        {
            int w = Math.Max(640, scroll.ClientSize.Width - (scroll.VerticalScroll.Visible ? 18 : 2));
            int y = 0;
            foreach (SetCard c in cards)
            {
                c.SetBounds(0, y, w, c.PreferredHeight);
                y += c.PreferredHeight + 12;
            }
            scroll.AutoScrollMinSize = new Size(0, y + 8);
        }

        public override void OnActivated()
        {
            RefreshRoState();
            LayoutCards();
        }
    }

    // ================================================================
    //  设置卡片：标题 + 若干行（左侧标题/说明，右侧控件）
    // ================================================================
    internal sealed class SetCard : Panel
    {
        private sealed class RowDef
        {
            public Label Title, Desc;
            public Control Ctrl;
            public int Y;
            public int BlockHeight;   // 0 表示普通单行（60）
        }
        private const int RowH = 60;
        private const int HeaderH = 66;
        private readonly List<RowDef> rows = new List<RowDef>();
        private string cardTitle;
        private string cardSub;

        public SetCard(string title, string sub)
        {
            cardTitle = title; cardSub = sub;
            BackColor = Theme.Card;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Resize += delegate { LayoutRows(); };
            Paint += delegate(object s, PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillRectangle(b, ClientRectangle);
                using (Pen p = new Pen(Theme.Line)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
                TextRenderer.DrawText(g, cardTitle, Theme.FSection, new Rectangle(20, 12, Width - 40, 24), Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, cardSub, Theme.FSmall, new Rectangle(20, 36, Width - 40, 20), Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                using (Pen p = new Pen(Theme.LineSoft))
                {
                    foreach (RowDef r in rows)
                    {
                        if (r.Y == HeaderH) continue;
                        g.DrawLine(p, 18, r.Y, Width - 18, r.Y);
                    }
                }
            };
        }

        public int PreferredHeight { get { return HeaderH + 8 + rows.Count * RowH; } }

        public int CurrentY
        {
            get
            {
                int y = HeaderH + 8;
                foreach (RowDef r in rows) y += r.BlockHeight > 0 ? r.BlockHeight : RowH;
                return y;
            }
        }

        public void AddRow(string title, string desc, Control ctrl)
        {
            RowDef r = new RowDef();
            r.Y = CurrentY;
            r.Ctrl = ctrl;
            r.Title = MakeLabel(title, Theme.FBody, Theme.TextMain);
            r.Desc = MakeLabel(desc, Theme.FSmall, Theme.TextSub);
            rows.Add(r);
            Controls.Add(r.Title);
            Controls.Add(r.Desc);
            Controls.Add(ctrl);
            LayoutRow(r);
        }

        // 自定义块（左标题，右侧为多行标签或任意控件）
        public void AddCustomBlock(string title, Control content, int blockHeight)
        {
            RowDef r = new RowDef();
            r.Y = CurrentY;
            r.BlockHeight = blockHeight;
            r.Ctrl = content;
            r.Title = MakeLabel(title, Theme.FBody, Theme.TextMain);
            rows.Add(r);
            Controls.Add(r.Title);
            Controls.Add(content);
            LayoutBlock(r);
        }

        private Label MakeLabel(string text, Font f, Color c)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = f;
            l.ForeColor = c;
            l.BackColor = Theme.Card;
            l.AutoSize = false;
            l.UseMnemonic = false;
            l.AutoEllipsis = true;
            return l;
        }

        private void LayoutRow(RowDef r)
        {
            if (r.BlockHeight > 0) { LayoutBlock(r); return; }
            int ctrlW = r.Ctrl.Width;
            r.Ctrl.Left = Width - 22 - ctrlW;
            r.Ctrl.Top = r.Y + (RowH - r.Ctrl.Height) / 2;
            int textW = Math.Max(120, r.Ctrl.Left - 20 - 16);
            r.Title.SetBounds(20, r.Y + 9, textW, 20);
            r.Desc.SetBounds(20, r.Y + 30, textW, 18);
        }

        private void LayoutBlock(RowDef r)
        {
            int bh = r.BlockHeight > 0 ? r.BlockHeight : RowH;
            r.Title.SetBounds(20, r.Y + 10, 120, 20);
            r.Ctrl.SetBounds(20, r.Y + 32, Math.Max(100, Width - 40), bh - 36);
        }

        private void LayoutRows()
        {
            foreach (RowDef r in rows) LayoutRow(r);
            Invalidate();
        }
    }
}
