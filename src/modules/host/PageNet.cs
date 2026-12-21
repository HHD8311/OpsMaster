using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  「网络配置」页：选择本机网卡 → 查看/修改 IPv4（DHCP / 静态 IP·掩码·网关）
    //  与 DNS（自动 / 手动 / 预设）→ 应用前校验 + IP 占用检测 → netsh 应用 → 回读校验
    //  工具：网络方案（存/载/删）、DNS 测速、查看/清空 DNS 缓存、重新获取 IP、启停网卡、网段扫描
    //  说明：所有修改都只在用户点击「应用配置 / 启用 / 停用 / 重新获取」并确认后才执行
    // ================================================================
    internal sealed class PageNet : PageBase
    {
        private const int LeftW = 504;

        private NetProfileStore profiles = new NetProfileStore();
        private List<AdapterConfig> adapters = new List<AdapterConfig>();
        private int selectedIndex = -1;
        private string ipMode = NetConfig.ModeDhcp;
        private string dnsMode = NetConfig.ModeAuto;
        private List<Rectangle> chipRects = new List<Rectangle>();
        private int hoverChip = -1;
        private bool suppress;
        private bool busyOp;
        private string lastResult = "尚未应用任何更改";
        private Color lastResultColor = Theme.TextMuted;

        private Panel adapterWrap, toolbarWrap, configWrap;
        private DoubleBufferedPanel adapterCard;
        private Panel toolbar;
        private Panel configCard, leftPane, footer;
        private DoubleBufferedPanel summary;
        private FlatButton btnIpDhcp, btnIpStatic, btnDnsAuto, btnDnsManual;
        private FlatButton[] presetBtns;
        private FlatButton btnRefreshNet, btnSaveProfile, btnProfiles, btnCopyConfig, btnDnsBench, btnScan;
        private FlatButton btnShowDnsCache, btnFlushDns, btnRenew, btnToggleAdapter;
        private FlatButton btnApply, btnResetForm;
        private InputShell ipBox, maskBox, gwBox, dns1Box, dns2Box;
        private Label lblFooterMsg;

        private string ProfilesPath { get { return Path.Combine(app.Store.DataDir, "netprofiles.tsv"); } }

        private AdapterConfig Selected
        {
            get { return (selectedIndex >= 0 && selectedIndex < adapters.Count) ? adapters[selectedIndex] : null; }
        }

        private PageIp IpPage
        {
            get { MainForm mf = HostForm; return mf != null ? mf.PIp : null; }
        }

        public PageNet(AppState state) : base(state)
        {
            profiles = NetProfileStore.Load(ProfilesPath);
            BuildAdapterCard();
            BuildToolbar();
            BuildConfigCard();

            Controls.Add(configWrap);
            Controls.Add(toolbarWrap);
            Controls.Add(adapterWrap);

            LoadAdapters(true);
        }

        public override void OnActivated()
        {
            if (busyOp) return;
            LoadAdapters(false);
        }

        // ============================================================
        //  网卡选择卡片
        // ============================================================
        private void BuildAdapterCard()
        {
            adapterWrap = new Panel();
            adapterWrap.Dock = DockStyle.Top;
            adapterWrap.BackColor = Theme.Bg;
            adapterWrap.Height = 38 + 58 + 8;

            adapterCard = new DoubleBufferedPanel();
            adapterCard.Dock = DockStyle.Fill;
            adapterCard.BackColor = Theme.Card;
            Ui.Card(adapterCard);
            adapterCard.Paint += PaintAdapters;
            adapterCard.Resize += delegate { LayoutChips(); adapterCard.Invalidate(); };
            adapterCard.MouseMove += delegate(object s, MouseEventArgs e)
            {
                int i = ChipAt(e.Location);
                if (i != hoverChip) { hoverChip = i; adapterCard.Invalidate(); }
            };
            adapterCard.MouseLeave += delegate
            {
                if (hoverChip != -1) { hoverChip = -1; adapterCard.Invalidate(); }
            };
            adapterCard.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                int i = ChipAt(e.Location);
                if (i >= 0 && i != selectedIndex) SelectAdapter(i);
            };
            adapterWrap.Controls.Add(adapterCard);
        }

        private static string ChipLine2(AdapterConfig a)
        {
            if (!a.Enabled) return a.IPv4.Length > 0 ? a.IPv4 + " · 已禁用" : "已禁用";
            if (a.IPv4.Length > 0) return a.IPv4 + (a.IsDhcp ? " · 自动（DHCP）" : " · 静态 IP");
            return a.StatusText + " · 无 IPv4";
        }

        private void LayoutChips()
        {
            chipRects.Clear();
            int W = adapterCard.Width;
            if (W < 200) W = 900;
            int x = 16, y = 38, rows = 1;
            foreach (AdapterConfig a in adapters)
            {
                Size s1 = TextRenderer.MeasureText(a.Name, Theme.FBodyBold);
                Size s2 = TextRenderer.MeasureText(ChipLine2(a), Theme.FSmall);
                int w = Math.Max(s1.Width, s2.Width) + 56;
                if (w < 168) w = 168;
                if (w > 300) w = 300;
                if (x + w > W - 14 && x > 16) { x = 16; y += 58; rows++; }
                chipRects.Add(new Rectangle(x, y, w, 50));
                x += w + 10;
            }
            if (adapters.Count == 0) rows = 1;
            int want = 38 + rows * 58 + 8;
            if (adapterWrap.Height != want) adapterWrap.Height = want;
        }

        private int ChipAt(Point p)
        {
            for (int i = 0; i < chipRects.Count && i < adapters.Count; i++)
                if (chipRects[i].Contains(p)) return i;
            return -1;
        }

        private void PaintAdapters(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int W = adapterCard.Width;
            if (W < 100) return;

            TextRenderer.DrawText(g, "本机网卡", Theme.FSection, new Rectangle(16, 8, 120, 26), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            Size ts = TextRenderer.MeasureText("本机网卡", Theme.FSection);
            string sub = "点击选择要配置的网卡（含已禁用 / 未连接的网卡） · 共 " + adapters.Count + " 块";
            int subX = 16 + ts.Width + 8;
            TextRenderer.DrawText(g, sub, Theme.FSmall, new Rectangle(subX, 8, W - subX - 16, 26), Theme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (adapters.Count == 0)
            {
                TextRenderer.DrawText(g, "未发现可配置的网卡（请确认系统网络服务正常，或点击工具条的「刷新」）", Theme.FBody,
                    new Rectangle(16, 42, W - 32, 40), Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }
            for (int i = 0; i < adapters.Count && i < chipRects.Count; i++)
            {
                AdapterConfig a = adapters[i];
                Rectangle r = chipRects[i];
                bool sel = i == selectedIndex;
                bool hot = i == hoverChip;
                RectangleF rf = new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f);
                Ui.FillRound(g, rf, 8f, sel ? Theme.PrimarySoft : (hot ? Theme.Hover : Theme.CardAlt));
                Ui.DrawRound(g, rf, 8f, sel ? Theme.PrimaryBorder : (hot ? Theme.PrimaryBorder : Theme.Line), sel ? 1.6f : 1f);

                bool alive = a.Enabled && a.Connected && a.IPv4.Length > 0;
                Color dot = alive ? Theme.Ok : (a.Enabled ? Theme.Warn : Theme.TextMuted);
                if (alive) { using (SolidBrush hb = new SolidBrush(Color.FromArgb(56, Theme.Ok))) g.FillEllipse(hb, r.X + 11, r.Y + 12, 13, 13); }
                using (SolidBrush db = new SolidBrush(dot)) g.FillEllipse(db, r.X + 14, r.Y + 15, 7, 7);

                int tx = r.X + 30, tw = r.Width - 30 - (sel ? 26 : 14);
                TextRenderer.DrawText(g, a.Name, Theme.FBodyBold, new Rectangle(tx, r.Y + 6, tw, 21), sel ? Theme.Primary : Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, ChipLine2(a), Theme.FSmall, new Rectangle(tx, r.Y + 26, tw, 18), sel ? Theme.Primary : Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (sel) IconDraw.Draw(g, IconKind.Check, new RectangleF(r.Right - 24, r.Y + 9, 14, 14), Theme.Primary, 2f);
            }
        }

        // ============================================================
        //  工具条
        // ============================================================
        private void BuildToolbar()
        {
            toolbarWrap = new Panel();
            toolbarWrap.Dock = DockStyle.Top;
            toolbarWrap.BackColor = Theme.Bg;
            toolbarWrap.Height = 74 + 12;

            toolbar = new Panel();
            toolbar.Dock = DockStyle.Fill;
            toolbar.BackColor = Theme.Card;
            Ui.Card(toolbar);
            toolbar.Resize += delegate { LayoutToolbar(); };

            btnRefreshNet = new FlatButton("刷新", ButtonKind.Secondary, IconKind.Refresh, 82, 32);
            btnRefreshNet.Location = new Point(14, 7);
            btnRefreshNet.Click += delegate { OnRefresh(); };
            toolbar.Controls.Add(btnRefreshNet);

            btnSaveProfile = new FlatButton("存为方案", ButtonKind.Secondary, IconKind.Save, 108, 32);
            btnSaveProfile.Location = new Point(106, 7);
            btnSaveProfile.Click += delegate { OnSaveProfile(); };
            toolbar.Controls.Add(btnSaveProfile);

            btnProfiles = new FlatButton("方案管理", ButtonKind.Secondary, IconKind.Layers, 108, 32);
            btnProfiles.Location = new Point(224, 7);
            btnProfiles.Click += delegate { OnProfiles(); };
            toolbar.Controls.Add(btnProfiles);

            btnCopyConfig = new FlatButton("复制配置一行", ButtonKind.Secondary, IconKind.Document, 138, 32);
            btnCopyConfig.Location = new Point(342, 7);
            btnCopyConfig.Click += delegate { OnCopyConfig(); };
            toolbar.Controls.Add(btnCopyConfig);

            btnDnsBench = new FlatButton("DNS 测速", ButtonKind.Secondary, IconKind.Pulse, 110, 32);
            btnDnsBench.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnDnsBench.Click += delegate { OnDnsBench(); };
            toolbar.Controls.Add(btnDnsBench);

            btnScan = new FlatButton("网段扫描", ButtonKind.Secondary, IconKind.Search, 112, 32);
            btnScan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnScan.Click += delegate { OnScan(); };
            toolbar.Controls.Add(btnScan);

            btnShowDnsCache = new FlatButton("查看 DNS 缓存", ButtonKind.Ghost, IconKind.Document, 136, 32);
            btnShowDnsCache.Location = new Point(14, 45);
            btnShowDnsCache.Click += delegate { OnShowDnsCache(); };
            toolbar.Controls.Add(btnShowDnsCache);

            btnFlushDns = new FlatButton("清空 DNS 缓存", ButtonKind.Ghost, IconKind.Refresh, 136, 32);
            btnFlushDns.Location = new Point(160, 45);
            btnFlushDns.Click += delegate { OnFlushDns(); };
            toolbar.Controls.Add(btnFlushDns);

            btnRenew = new FlatButton("重新获取 IP（DHCP）", ButtonKind.Ghost, IconKind.Play, 196, 32);
            btnRenew.Location = new Point(306, 45);
            btnRenew.Click += delegate { OnRenew(); };
            toolbar.Controls.Add(btnRenew);

            btnToggleAdapter = new FlatButton("停用此网卡", ButtonKind.SoftDanger, IconKind.None, 128, 32);
            btnToggleAdapter.Location = new Point(512, 45);
            btnToggleAdapter.Click += delegate { OnToggleAdapter(); };
            toolbar.Controls.Add(btnToggleAdapter);

            toolbarWrap.Controls.Add(toolbar);
            LayoutToolbar();
        }

        private void LayoutToolbar()
        {
            if (toolbar.Width < 100) return;
            int right = toolbar.Width - 14;
            btnScan.Location = new Point(right - btnScan.Width, 7);
            btnDnsBench.Location = new Point(btnScan.Left - 10 - btnDnsBench.Width, 7);
        }

        // ============================================================
        //  配置卡片（左：表单，右：当前设置摘要，底：状态 + 应用按钮）
        // ============================================================
        private void BuildConfigCard()
        {
            configWrap = new Panel();
            configWrap.Dock = DockStyle.Fill;
            configWrap.BackColor = Theme.Bg;

            configCard = new Panel();
            configCard.Dock = DockStyle.Fill;
            configCard.BackColor = Theme.Card;
            Ui.Card(configCard);

            leftPane = new Panel();
            leftPane.BackColor = Theme.Card;
            leftPane.AutoScroll = true;

            Label heading = new Label();
            heading.Text = "IPv4 与 DNS 配置";
            heading.Font = Theme.FSection;
            heading.ForeColor = Theme.TextMain;
            heading.BackColor = Theme.Card;
            heading.AutoSize = true;
            heading.Location = new Point(20, 10);
            leftPane.Controls.Add(heading);

            leftPane.Controls.Add(Dlg.Text("IP 地址获取方式", 20, 42, 200, 18, Theme.TextSub, Theme.FSmallBold));
            btnIpDhcp = new FlatButton("自动获取（DHCP）", ButtonKind.Secondary, IconKind.None, 158, 30);
            btnIpDhcp.Location = new Point(20, 60);
            btnIpDhcp.Click += delegate { SetIpMode(NetConfig.ModeDhcp, true); };
            leftPane.Controls.Add(btnIpDhcp);
            btnIpStatic = new FlatButton("手动指定（静态 IP）", ButtonKind.Secondary, IconKind.None, 158, 30);
            btnIpStatic.Location = new Point(186, 60);
            btnIpStatic.Click += delegate { SetIpMode(NetConfig.ModeStatic, true); };
            leftPane.Controls.Add(btnIpStatic);

            leftPane.Controls.Add(Dlg.Text("IP 地址", 20, 98, 140, 16, Theme.TextSub, Theme.FSmall));
            leftPane.Controls.Add(Dlg.Text("子网掩码", 170, 98, 124, 16, Theme.TextSub, Theme.FSmall));
            leftPane.Controls.Add(Dlg.Text("默认网关（可留空）", 302, 98, 186, 16, Theme.TextSub, Theme.FSmall));
            ipBox = InputShell.Single("例如 192.168.1.50", 142, 32);
            ipBox.Location = new Point(20, 115);
            leftPane.Controls.Add(ipBox);
            maskBox = InputShell.Single("255.255.255.0", 124, 32);
            maskBox.Location = new Point(170, 115);
            leftPane.Controls.Add(maskBox);
            gwBox = InputShell.Single("例如 192.168.1.1", 186, 32);
            gwBox.Location = new Point(302, 115);
            leftPane.Controls.Add(gwBox);
            leftPane.Controls.Add(Dlg.Text("掩码可填 255.255.255.0，或直接写前缀 24；网关留空 = 不设默认网关。", 20, 150, 466, 16, Theme.TextMuted, Theme.FSmall));

            leftPane.Controls.Add(Dlg.Text("DNS 服务器设置", 20, 172, 200, 18, Theme.TextSub, Theme.FSmallBold));
            btnDnsAuto = new FlatButton("自动获取（DHCP）", ButtonKind.Secondary, IconKind.None, 158, 30);
            btnDnsAuto.Location = new Point(20, 190);
            btnDnsAuto.Click += delegate { SetDnsMode(NetConfig.ModeAuto); };
            leftPane.Controls.Add(btnDnsAuto);
            btnDnsManual = new FlatButton("手动指定 DNS", ButtonKind.Secondary, IconKind.None, 158, 30);
            btnDnsManual.Location = new Point(186, 190);
            btnDnsManual.Click += delegate { SetDnsMode(NetConfig.ModeManual); };
            leftPane.Controls.Add(btnDnsManual);

            leftPane.Controls.Add(Dlg.Text("首选 DNS", 20, 226, 180, 16, Theme.TextSub, Theme.FSmall));
            leftPane.Controls.Add(Dlg.Text("备用 DNS（可选）", 212, 226, 180, 16, Theme.TextSub, Theme.FSmall));
            dns1Box = InputShell.Single("例如 223.5.5.5", 180, 32);
            dns1Box.Location = new Point(20, 243);
            leftPane.Controls.Add(dns1Box);
            dns2Box = InputShell.Single("例如 223.6.6.6", 180, 32);
            dns2Box.Location = new Point(212, 243);
            leftPane.Controls.Add(dns2Box);

            leftPane.Controls.Add(Dlg.Text("快捷 DNS 预设（点击填入）", 20, 280, 300, 16, Theme.TextMuted, Theme.FSmall));
            string[] shortNames = new string[] { "阿里 DNS", "腾讯 DNS", "114 DNS", "Google", "Cloudflare", "Quad9", "OpenDNS", "AdGuard", "广东电信 DNS", "广东联通 DNS", "广东移动 DNS" };
            int[] widths = new int[] { 86, 86, 86, 86, 104, 76, 92, 88, 110, 110, 110 };
            int[] xs = new int[] { 20, 112, 204, 296, 20, 130, 212, 310, 20, 136, 252 };
            int[] ys = new int[] { 298, 298, 298, 298, 328, 328, 328, 328, 358, 358, 358 };
            ToolTip tip = new ToolTip();
            presetBtns = new FlatButton[NetConfig.DnsPresets.Length];
            for (int i = 0; i < NetConfig.DnsPresets.Length; i++)
            {
                DnsPreset p = NetConfig.DnsPresets[i];
                FlatButton b = new FlatButton(shortNames[i], ButtonKind.Secondary, IconKind.None, widths[i], 26);
                b.Font = Theme.FSmall;
                b.Location = new Point(xs[i], ys[i]);
                b.Click += delegate { OnPresetClick(p); };
                tip.SetToolTip(b, p.Name + "：" + p.Ipa + (p.Ipb.Length > 0 ? " / " + p.Ipb : "") + (p.Note.Length > 0 ? "\n" + p.Note : ""));
                leftPane.Controls.Add(b);
                presetBtns[i] = b;
            }

            // 底部：状态消息 + 操作按钮
            footer = new Panel();
            footer.BackColor = Theme.Card;
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, footer.Width, 0);
            };
            lblFooterMsg = new Label();
            lblFooterMsg.AutoSize = false;
            lblFooterMsg.UseMnemonic = false;
            lblFooterMsg.Font = Theme.FSmall;
            lblFooterMsg.ForeColor = Theme.TextSub;
            lblFooterMsg.BackColor = Theme.Card;
            lblFooterMsg.AutoEllipsis = true;
            lblFooterMsg.TextAlign = ContentAlignment.MiddleLeft;
            lblFooterMsg.Text = "尚未应用任何更改";
            footer.Controls.Add(lblFooterMsg);

            btnResetForm = new FlatButton("恢复为当前设置", ButtonKind.Ghost, IconKind.Undo, 160, 34);
            btnResetForm.Click += delegate { OnResetForm(); };
            footer.Controls.Add(btnResetForm);

            btnApply = new FlatButton("应用配置", ButtonKind.Primary, IconKind.Save, 116, 34);
            btnApply.Click += delegate { OnApply(); };
            footer.Controls.Add(btnApply);
            footer.Resize += delegate
            {
                btnApply.Location = new Point(footer.Width - 20 - btnApply.Width, 11);
                btnResetForm.Location = new Point(btnApply.Left - 8 - btnResetForm.Width, 11);
                lblFooterMsg.SetBounds(20, 5, Math.Max(100, btnResetForm.Left - 20 - 14), 46);
            };

            // 右侧：当前网卡设置摘要（自绘）
            summary = new DoubleBufferedPanel();
            summary.BackColor = Theme.Card;
            summary.Paint += PaintSummary;

            configCard.Controls.Add(leftPane);
            configCard.Controls.Add(summary);
            configCard.Controls.Add(footer);
            configCard.Resize += delegate
            {
                int W = configCard.Width, H = configCard.Height;
                if (W < 100) return;
                int footH = 56;
                footer.SetBounds(1, H - footH, W - 2, footH);
                leftPane.SetBounds(1, 0, LeftW - 1, Math.Max(60, H - footH));
                summary.SetBounds(LeftW + 10, 12, Math.Max(180, W - LeftW - 10 - 16), Math.Max(60, H - footH - 12 - 8));
                summary.Invalidate();
            };

            configWrap.Controls.Add(configCard);
        }

        private static string Dash(string s)
        {
            return string.IsNullOrEmpty(s) ? "—" : s;
        }

        private void PaintSummary(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int W = summary.Width, H = summary.Height;
            if (W < 80) return;
            int x = 12;
            TextRenderer.DrawText(g, "当前网卡设置", Theme.FSection, new Rectangle(x, 10, W - 24, 24), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            using (Pen p = new Pen(Theme.LineSoft)) g.DrawLine(p, x, 38, W - 12, 38);
            AdapterConfig c = Selected;
            if (c == null)
            {
                TextRenderer.DrawText(g, "未选择网卡", Theme.FBody, new Rectangle(x, 48, W - 24, 24), Theme.TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            // 网卡名 + 状态胶囊
            Size sts = TextRenderer.MeasureText(c.StatusText, Theme.FSmallBold);
            int capW = sts.Width + 16;
            TextRenderer.DrawText(g, c.Name, Theme.FBodyBold, new Rectangle(x, 46, Math.Max(40, W - 24 - capW - 8), 22), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            Color stFill = c.Connected ? Theme.OkSoft : (c.Enabled ? Theme.WarnSoft : Color.FromArgb(241, 243, 245));
            Color stBorder = c.Connected ? Theme.OkBorder : (c.Enabled ? Theme.WarnBorder : Color.FromArgb(225, 229, 234));
            Color stFore = c.Connected ? Theme.Ok : (c.Enabled ? Theme.Warn : Theme.TextSub);
            Ui.Capsule(g, new RectangleF(W - 12 - capW, 48f, capW, 19f), stFill, stBorder, c.StatusText, Theme.FSmallBold, stFore);

            int y = 76;
            DrawKV(g, x, ref y, W, "IPv4 地址", Dash(c.IPv4), true);
            DrawKV(g, x, ref y, W, "子网掩码", Dash(c.Mask), false);
            DrawKV(g, x, ref y, W, "默认网关", Dash(c.Gateway), false);
            DrawKV(g, x, ref y, W, "获取方式", c.IsDhcp ? "自动获取（DHCP）" : "静态 IP", false);
            DrawKV(g, x, ref y, W, "MAC 地址", Dash(c.Mac), false);
            string dnsText;
            if (c.IsDnsManual) dnsText = c.DnsText.Length > 0 ? c.DnsText + "（手动）" : "手动（未设置）";
            else dnsText = c.DnsText.Length > 0 ? c.DnsText + "（自动下发）" : "自动获取（DHCP）";
            DrawKV(g, x, ref y, W, "DNS 服务器", dnsText, false);

            using (Pen p = new Pen(Theme.LineSoft)) g.DrawLine(p, x, y + 4, W - 12, y + 4);
            y += 12;
            TextRenderer.DrawText(g, "配置速记（可复制给同事 / 记录到方案备注）", Theme.FSmall, new Rectangle(x, y, W - 24, 18), Theme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += 20;
            string one = NetConfig.EncodeOneLine(c);
            Rectangle box = new Rectangle(x, y, W - 24, 34);
            RectangleF bf = new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1f, box.Height - 1f);
            Ui.FillRound(g, bf, 6f, Theme.PrimarySoft);
            Ui.DrawRound(g, bf, 6f, Theme.PrimaryBorder, 1f);
            TextRenderer.DrawText(g, one, Theme.FMono, new Rectangle(box.X + 10, box.Y, box.Width - 16, box.Height), Theme.Primary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += 34 + 12;

            TextRenderer.DrawText(g, "最近操作", Theme.FSmall, new Rectangle(x, y, W - 24, 18), Theme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            y += 20;
            Rectangle resRect = new Rectangle(x, y, W - 24, Math.Max(18, H - y - 8));
            TextRenderer.DrawText(g, lastResult, Theme.FSmall, resRect, lastResultColor,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private static void DrawKV(Graphics g, int x, ref int y, int W, string k, string v, bool mono)
        {
            TextRenderer.DrawText(g, k, Theme.FSmall, new Rectangle(x, y, 82, 22), Theme.TextSub,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, v, mono ? Theme.FMonoBold : Theme.FBody, new Rectangle(x + 84, y, Math.Max(40, W - 12 - x - 84), 22), Theme.TextMain,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            y += 23;
        }

        // ============================================================
        //  载入 / 表单同步
        // ============================================================
        private void LoadAdapters(bool first)
        {
            string keep = null;
            if (!first)
            {
                AdapterConfig cur = Selected;
                if (cur != null) keep = cur.Name;
            }
            adapters = NetConfig.GetAdapterConfigs();
            int idx = -1;
            if (keep != null)
            {
                for (int i = 0; i < adapters.Count; i++)
                    if (adapters[i].Name == keep) { idx = i; break; }
            }
            if (idx < 0) idx = adapters.Count > 0 ? 0 : -1;
            selectedIndex = idx;
            hoverChip = -1;
            LayoutChips();
            adapterCard.Invalidate();
            LoadFormFromAdapter(false);
        }

        private void ReloadAdaptersOnly()
        {
            string keep = null;
            AdapterConfig cur = Selected;
            if (cur != null) keep = cur.Name;
            adapters = NetConfig.GetAdapterConfigs();
            int idx = -1;
            if (keep != null)
            {
                for (int i = 0; i < adapters.Count; i++)
                    if (adapters[i].Name == keep) { idx = i; break; }
            }
            if (idx < 0) idx = adapters.Count > 0 ? 0 : -1;
            selectedIndex = idx;
            LayoutChips();
            adapterCard.Invalidate();
            UpdateToggleBtn();
            summary.Invalidate();
        }

        private void SelectAdapter(int i)
        {
            if (i < 0 || i >= adapters.Count) return;
            selectedIndex = i;
            adapterCard.Invalidate();
            LoadFormFromAdapter(false);
        }

        private void LoadFormFromAdapter(bool keepMsg)
        {
            AdapterConfig c = Selected;
            suppress = true;
            if (c == null)
            {
                ipMode = NetConfig.ModeDhcp;
                dnsMode = NetConfig.ModeAuto;
                ipBox.Value = ""; maskBox.Value = ""; gwBox.Value = "";
                dns1Box.Value = ""; dns2Box.Value = "";
            }
            else
            {
                ipMode = c.IsDhcp ? NetConfig.ModeDhcp : NetConfig.ModeStatic;
                if (ipMode == NetConfig.ModeStatic)
                {
                    ipBox.Value = c.IPv4;
                    maskBox.Value = c.Mask;
                    gwBox.Value = c.Gateway;
                }
                else { ipBox.Value = ""; maskBox.Value = ""; gwBox.Value = ""; }
                dnsMode = c.IsDnsManual ? NetConfig.ModeManual : NetConfig.ModeAuto;
                if (dnsMode == NetConfig.ModeManual)
                {
                    dns1Box.Value = c.StaticDns.Count > 0 ? c.StaticDns[0] : (c.Dns.Count > 0 ? c.Dns[0] : "");
                    dns2Box.Value = c.StaticDns.Count > 1 ? c.StaticDns[1] : "";
                }
                else { dns1Box.Value = ""; dns2Box.Value = ""; }
            }
            suppress = false;
            ApplyModeToControls();
            UpdateToggleBtn();
            if (!keepMsg)
            {
                if (c == null) SetMsg("未发现可配置的网卡：请确认系统网络服务正常，或点击「刷新」。", Theme.Warn);
                else SetMsg("已载入网卡「" + c.Name + "」的当前设置（未做任何更改）。", Theme.TextSub);
            }
            summary.Invalidate();
        }

        private void ApplyModeToControls()
        {
            bool st = ipMode == NetConfig.ModeStatic;
            SetSeg(btnIpDhcp, !st);
            SetSeg(btnIpStatic, st);
            bool mn = dnsMode == NetConfig.ModeManual;
            SetSeg(btnDnsAuto, !mn);
            SetSeg(btnDnsManual, mn);
            SetInputEnabled(ipBox, st);
            SetInputEnabled(maskBox, st);
            SetInputEnabled(gwBox, st);
            SetInputEnabled(dns1Box, mn);
            SetInputEnabled(dns2Box, mn);
            bool has = Selected != null;
            if (btnApply != null) btnApply.Enabled = has && !busyOp;
            if (btnResetForm != null) btnResetForm.Enabled = has && !busyOp;
        }

        private static void SetSeg(FlatButton b, bool on)
        {
            b.Kind = on ? ButtonKind.SegmentOn : ButtonKind.Secondary;
            b.fontBold = on;
            b.Invalidate();
        }

        private static void SetInputEnabled(InputShell box, bool en)
        {
            if (box.Enabled == en) return;
            box.Enabled = en;
            box.Inner.Enabled = en;
            box.Inner.BackColor = en ? Theme.Card : Theme.CardAlt;
            box.Invalidate();
        }

        private void UpdateToggleBtn()
        {
            if (btnToggleAdapter == null) return;
            AdapterConfig c = Selected;
            if (c == null)
            {
                btnToggleAdapter.Text = "启用/停用网卡";
                btnToggleAdapter.Enabled = false;
                btnToggleAdapter.Kind = ButtonKind.Secondary;
                btnToggleAdapter.Invalidate();
                return;
            }
            btnToggleAdapter.Enabled = !busyOp;
            btnToggleAdapter.Text = c.Enabled ? "停用此网卡" : "启用此网卡";
            btnToggleAdapter.Kind = c.Enabled ? ButtonKind.SoftDanger : ButtonKind.Secondary;
            btnToggleAdapter.Invalidate();
        }

        private void SetMsg(string text, Color color)
        {
            if (lblFooterMsg == null) return;
            lblFooterMsg.Text = text ?? "";
            lblFooterMsg.ForeColor = color;
        }

        // ============================================================
        //  表单交互
        // ============================================================
        private void SetIpMode(string mode, bool prefill)
        {
            if (mode != NetConfig.ModeDhcp && mode != NetConfig.ModeStatic) return;
            bool changed = ipMode != mode;
            ipMode = mode;
            if (suppress) return;
            if (mode == NetConfig.ModeStatic && prefill)
            {
                AdapterConfig c = Selected;
                if (ipBox.Value.Trim().Length == 0 && maskBox.Value.Trim().Length == 0 && c != null)
                {
                    if (c.IPv4.Length > 0) ipBox.Value = c.IPv4;
                    maskBox.Value = c.Mask.Length > 0 ? c.Mask : "255.255.255.0";
                    if (c.Gateway.Length > 0) gwBox.Value = c.Gateway;
                    if (changed) SetMsg("已带入当前地址作为草稿：按需修改后点右下角「应用配置」才会写入网卡。", Theme.TextSub);
                }
            }
            ApplyModeToControls();
        }

        private void SetDnsMode(string mode)
        {
            dnsMode = mode == NetConfig.ModeManual ? NetConfig.ModeManual : NetConfig.ModeAuto;
            if (suppress) return;
            ApplyModeToControls();
        }

        private void OnPresetClick(DnsPreset p)
        {
            dnsMode = NetConfig.ModeManual;
            dns1Box.Value = p.Ipa;
            dns2Box.Value = p.Ipb;
            ApplyModeToControls();
            SetMsg("已填入「" + p.Name + "」：" + p.Ipa + (p.Ipb.Length > 0 ? " / " + p.Ipb : "") + "，点「应用配置」后生效。", Theme.Primary);
            Status("已填入 " + p.Name + " DNS：" + p.Ipa + (p.Ipb.Length > 0 ? " / " + p.Ipb : ""));
        }

        private void OnRefresh()
        {
            if (busyOp) return;
            LoadAdapters(false);
            Status("已刷新网卡信息");
        }

        private void OnResetForm()
        {
            if (busyOp) return;
            LoadFormFromAdapter(true);
            SetMsg("已恢复为网卡当前设置（未做任何更改）。", Theme.TextSub);
        }

        private void OnCopyConfig()
        {
            AdapterConfig c = Selected;
            if (c == null) { SetMsg("未选择网卡，无法复制配置。", Theme.Danger); return; }
            string line = NetConfig.EncodeOneLine(c);
            try
            {
                Clipboard.SetText(line);
                SetMsg("已复制配置速记：" + line, Theme.Primary);
                StatusOk("已复制当前网卡配置速记：" + line);
            }
            catch { SetMsg("复制失败：剪贴板不可用。", Theme.Danger); }
        }

        // ============================================================
        //  方案
        // ============================================================
        private void OnSaveProfile()
        {
            AdapterConfig c = Selected;
            if (c == null) { SetMsg("未选择网卡，无法保存方案。", Theme.Danger); return; }
            string ip = ipBox.Value.Trim();
            string maskRaw = maskBox.Value.Trim();
            string gw = gwBox.Value.Trim();
            string mask = "";
            if (ipMode == NetConfig.ModeStatic)
            {
                string err = NetConfig.ValidateStatic(ip, maskRaw, gw);
                if (err != null) { SetMsg("当前表单不合法，未保存：" + err, Theme.Danger); return; }
                mask = NetConfig.NormalizeMask(maskRaw);
            }
            string d1 = dns1Box.Value.Trim();
            string d2 = dns2Box.Value.Trim();
            if (dnsMode == NetConfig.ModeManual)
            {
                string derr = NetConfig.ValidateDns(d1, d2);
                if (derr != null) { SetMsg("当前表单不合法，未保存：" + derr, Theme.Danger); return; }
            }
            string initNote = "网卡 " + c.Name + " · " + (ipMode == NetConfig.ModeDhcp ? "自动获取 DHCP" : ip + "/" + NetConfig.MaskToPrefix(mask)) + " · DNS " + (dnsMode == NetConfig.ModeAuto ? "自动" : d1);
            string name, note;
            if (!ProfileDialog.Show(this, "存为网络方案", "把当前网卡与表单设置存为方案", "", initNote, "保存方案", out name, out note)) return;
            if (name == null || name.Trim().Length == 0) return;
            name = name.Trim();
            NetProfile pr = new NetProfile();
            pr.Name = name;
            pr.Adapter = c.Name;
            pr.IpMode = ipMode;
            pr.Ip = ipMode == NetConfig.ModeStatic ? ip : "";
            pr.Mask = mask;
            pr.Gateway = ipMode == NetConfig.ModeStatic ? gw : "";
            pr.DnsMode = dnsMode;
            pr.Dns1 = dnsMode == NetConfig.ModeManual ? d1 : "";
            pr.Dns2 = dnsMode == NetConfig.ModeManual ? d2 : "";
            pr.Note = string.IsNullOrEmpty(note) ? initNote : note;
            NetProfile old = profiles.Find(name);
            if (old != null)
            {
                if (!ConfirmDialog.Show(this, "覆盖网络方案", "已存在同名方案「" + name + "」", "覆盖保存会替换原方案内容（不会改动本机网卡配置），是否继续？", "覆盖保存", false)) return;
                profiles.Items.Remove(old);
            }
            profiles.Items.Add(pr);
            profiles.Save(ProfilesPath);
            try { app.Store.Log("网络方案", "保存方案「" + name + "」：" + c.Name + " · " + pr.IpMode + " · DNS " + pr.DnsMode); } catch { }
            string sum = (pr.IpMode == NetConfig.ModeStatic ? "静态 " + pr.Ip + "/" + NetConfig.MaskToPrefix(pr.Mask) + (pr.Gateway.Length > 0 ? " 网关 " + pr.Gateway : "") : "DHCP") + " · DNS " + (pr.DnsMode == NetConfig.ModeManual ? pr.Dns1 + (pr.Dns2.Length > 0 ? ", " + pr.Dns2 : "") : "自动");
            SetMsg("已保存网络方案「" + name + "」：网卡 " + c.Name + " · " + sum, Theme.Ok);
            StatusOk("已保存网络方案「" + name + "」");
        }

        private void OnProfiles()
        {
            profiles = NetProfileStore.Load(ProfilesPath);
            NetProfilesDialog.Show(this, this);
        }

        private void ApplyProfileToForm(NetProfile pr, out bool adapterMatched)
        {
            int idx = -1;
            for (int i = 0; i < adapters.Count; i++)
                if (adapters[i].Name == pr.Adapter) { idx = i; break; }
            adapterMatched = idx >= 0;
            if (idx >= 0) selectedIndex = idx;
            suppress = true;
            ipMode = pr.IpMode == NetConfig.ModeStatic ? NetConfig.ModeStatic : NetConfig.ModeDhcp;
            if (ipMode == NetConfig.ModeStatic) { ipBox.Value = pr.Ip; maskBox.Value = pr.Mask; gwBox.Value = pr.Gateway; }
            else { ipBox.Value = ""; maskBox.Value = ""; gwBox.Value = ""; }
            dnsMode = pr.DnsMode == NetConfig.ModeManual ? NetConfig.ModeManual : NetConfig.ModeAuto;
            if (dnsMode == NetConfig.ModeManual) { dns1Box.Value = pr.Dns1; dns2Box.Value = pr.Dns2; }
            else { dns1Box.Value = ""; dns2Box.Value = ""; }
            suppress = false;
            adapterCard.Invalidate();
            ApplyModeToControls();
            UpdateToggleBtn();
            summary.Invalidate();
        }

        private void LoadProfile(NetProfile pr)
        {
            bool matched;
            ApplyProfileToForm(pr, out matched);
            string where = Selected != null ? Selected.Name : "（无网卡）";
            string msg = "已载入方案「" + pr.Name + "」" + (matched ? "" : "（方案原网卡「" + pr.Adapter + "」当前不存在，将应用到选中的「" + where + "」）") + "，确认无误后点「应用配置」。";
            SetMsg(msg, matched ? Theme.Primary : Theme.Warn);
            Status("已载入网络方案「" + pr.Name + "」到表单");
            try { app.Store.Log("网络方案", "载入方案「" + pr.Name + "」到表单"); } catch { }
        }

        // ============================================================
        //  权限 / 忙状态
        // ============================================================
        private bool CheckAdmin()
        {
            if (app.Store.IsAdmin) return true;
            SetMsg("需要管理员权限才能修改网卡配置：请以管理员身份重新运行 NetPilot。", Theme.Danger);
            ConfirmDialog.Alert(this, "需要管理员权限", "修改本机 IP / DNS、启停网卡需要管理员权限。\n请关闭程序后右键 运维总管 OpsMaster.exe →「以管理员身份运行」，或点击窗口顶部提示条里的「以管理员身份重启」。", true);
            return false;
        }

        private void BeginBusy(string msg)
        {
            busyOp = true;
            btnApply.Enabled = false;
            btnRenew.Enabled = false;
            btnToggleAdapter.Enabled = false;
            btnRefreshNet.Enabled = false;
            SetMsg(msg, Theme.TextSub);
        }

        private void EndBusy()
        {
            busyOp = false;
            btnRenew.Enabled = true;
            btnRefreshNet.Enabled = true;
            ApplyModeToControls();
            UpdateToggleBtn();
        }

        // ============================================================
        //  应用配置
        // ============================================================
        private void OnApply()
        {
            if (busyOp) return;
            AdapterConfig c = Selected;
            if (c == null) { SetMsg("未发现可配置的网卡。", Theme.Danger); return; }
            if (!c.Enabled)
            {
                SetMsg("网卡「" + c.Name + "」已禁用：请先点「启用此网卡」，启用后再应用配置。", Theme.Danger);
                StatusErr("网卡「" + c.Name + "」已禁用，无法应用配置");
                return;
            }
            bool dhcp = ipMode == NetConfig.ModeDhcp;
            string ip = ipBox.Value.Trim();
            string maskRaw = maskBox.Value.Trim();
            string gw = gwBox.Value.Trim();
            string mask = "";
            if (!dhcp)
            {
                string err = NetConfig.ValidateStatic(ip, maskRaw, gw);
                if (err != null) { SetMsg(err, Theme.Danger); StatusErr(err); return; }
                mask = NetConfig.NormalizeMask(maskRaw);
            }
            bool dnsAuto = dnsMode == NetConfig.ModeAuto;
            string d1 = dns1Box.Value.Trim();
            string d2 = dns2Box.Value.Trim();
            if (!dnsAuto)
            {
                string derr = NetConfig.ValidateDns(d1, d2);
                if (derr != null) { SetMsg(derr, Theme.Danger); StatusErr(derr); return; }
            }
            if (!CheckAdmin()) return;

            // 应用前 IP 占用检测（静态 IP 且与当前地址不同）
            if (!dhcp && ip != c.IPv4)
            {
                int ms = 0;
                if (NetInfo.PingHost(ip, 380, out ms))
                {
                    bool go = ConfirmDialog.Show(this, "IP 地址可能已被占用", "检测到 " + ip + " 已有设备响应",
                        "应用前 Ping 检测发现 " + ip + " 当前在线（延迟 " + ms + " ms），可能已被局域网内其它设备使用。\n若强行把它设给本机，可能造成 IP 冲突、双方网络异常。仍然继续吗？",
                        "仍然应用", true);
                    if (!go)
                    {
                        SetMsg("已取消：IP " + ip + " 在局域网内已有响应，可能被占用。", Theme.Warn);
                        Status("已取消应用（IP 可能被占用）");
                        return;
                    }
                }
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("将把网卡「").Append(c.Name).Append("」设置为：\n");
            sb.Append(dhcp ? "  · IP：自动获取（DHCP）\n" : "  · IP：" + ip + "   掩码 " + mask + (gw.Length > 0 ? "   网关 " + gw : "（不设网关）") + "\n");
            sb.Append(dnsAuto ? "  · DNS：自动获取（DHCP）\n" : "  · DNS：" + d1 + (d2.Length > 0 ? " / " + d2 : "") + "\n");
            sb.Append("\n修改立即生效，该网卡的网络可能中断 1~3 秒；远程桌面 / 正在下载的任务请谨慎操作。确定应用吗？");
            if (!ConfirmDialog.Show(this, "应用网络配置", "确认应用到网卡「" + c.Name + "」？", sb.ToString(), "应用配置", false)) return;

            string adapter = c.Name;
            BeginBusy("正在应用配置到「" + adapter + "」…");
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                string o1 = "";
                bool okIp = NetConfig.ApplyIPv4(adapter, dhcp, ip, mask, gw, out o1);
                string o2 = "";
                bool okDns = false;
                if (okIp) okDns = NetConfig.ApplyDns(adapter, dnsAuto, d1, d2, out o2);
                try { string fd; Diagnostics.FlushDns(out fd); } catch { }
                Thread.Sleep(dhcp ? 1300 : 600);
                AdapterConfig after = null;
                try
                {
                    List<AdapterConfig> all = NetConfig.GetAdapterConfigs();
                    for (int i = 0; i < all.Count; i++)
                        if (all[i].Name == adapter) { after = all[i]; break; }
                }
                catch { }
                string report = BuildApplyReport(adapter, okIp, o1, okDns, o2, after);
                bool success = okIp && okDns;
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(delegate { FinishApply(success, report, adapter, dhcp, dnsAuto, ip, mask, gw, d1, d2); }));
                }
                catch { }
            });
        }

        private static string BuildApplyReport(string adapter, bool okIp, string o1, bool okDns, string o2, AdapterConfig after)
        {
            StringBuilder sb = new StringBuilder();
            string time = DateTime.Now.ToString("HH:mm:ss");
            if (!okIp)
            {
                sb.Append("✖ 设置 IP 失败（").Append(time).Append("）：").Append(NetConfig.CleanOutput(o1));
                return sb.ToString();
            }
            if (!okDns)
            {
                sb.Append("✖ IP 已设置，但 DNS 设置失败（").Append(time).Append("）：").Append(NetConfig.CleanOutput(o2));
                AppendReadback(sb, after);
                return sb.ToString();
            }
            sb.Append("✔ 已应用到「").Append(adapter).Append("」（").Append(time).Append("）\n");
            AppendReadback(sb, after);
            return sb.ToString();
        }

        private static void AppendReadback(StringBuilder sb, AdapterConfig after)
        {
            if (after == null) { sb.Append("回读：未能读取到该网卡的当前配置（请点「刷新」查看）。"); return; }
            string ipText = after.IPv4.Length > 0 ? after.IPv4 : "获取中…";
            string gwText = after.Gateway.Length > 0 ? after.Gateway : "—";
            string dnsText = after.IsDnsManual ? (after.DnsText.Length > 0 ? after.DnsText : "未设置") : (after.DnsText.Length > 0 ? after.DnsText + "（自动下发）" : "自动");
            sb.Append("回读：IP ").Append(ipText);
            if (after.Mask.Length > 0) sb.Append(" / ").Append(after.Mask);
            sb.Append(" · 网关 ").Append(gwText);
            sb.Append(" · DNS ").Append(dnsText);
        }

        private void FinishApply(bool success, string report, string adapter, bool dhcp, bool dnsAuto, string ip, string mask, string gw, string d1, string d2)
        {
            lastResult = report;
            lastResultColor = success ? Theme.Ok : Theme.Danger;
            if (success) LoadAdapters(false);
            else ReloadAdaptersOnly();
            EndBusy();
            summary.Invalidate();
            string desc = dhcp ? "DHCP" : ip + "/" + NetConfig.MaskToPrefix(mask) + (gw.Length > 0 ? " gw " + gw : "");
            desc += " · DNS " + (dnsAuto ? "auto" : d1 + (d2.Length > 0 ? ", " + d2 : ""));
            if (success)
            {
                SetMsg("✔ 已应用：" + adapter + " → " + desc + "（已回读校验，最近操作见右侧）", Theme.Ok);
                StatusOk("网络配置已应用：" + adapter + " → " + desc);
            }
            else
            {
                SetMsg("✖ 应用失败，详情见右侧「最近操作」。", Theme.Danger);
                StatusErr("应用网络配置失败：" + NetConfig.CleanOutput(report));
            }
            try { app.Store.Log("网络配置", (success ? "应用成功：" : "应用失败：") + adapter + " → " + desc + (success ? "" : " · " + NetConfig.CleanOutput(report))); } catch { }
        }

        // ============================================================
        //  重新获取 IP / 启停网卡
        // ============================================================
        private void OnRenew()
        {
            if (busyOp) return;
            AdapterConfig c = Selected;
            if (c == null) return;
            if (!c.Enabled || !c.Connected) { SetMsg("网卡「" + c.Name + "」未连接，无法重新获取 IP。", Theme.Danger); return; }
            if (!CheckAdmin()) return;
            if (!ConfirmDialog.Show(this, "重新获取 IP（DHCP）", "让网卡「" + c.Name + "」重新向 DHCP 服务器申请地址？",
                "将依次执行 ipconfig /release 与 /renew：先释放当前地址，再重新获取。\n期间该网卡会断网约 2~10 秒；如果这台电脑当前使用的是静态 IP，请不要执行此操作。", "释放并重新获取", false)) return;
            string adapter = c.Name;
            BeginBusy("正在释放并重新获取「" + adapter + "」的 IP 地址，请稍候…");
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                string o = "";
                bool ok = NetConfig.RenewDhcp(adapter, out o);
                string detail = NetConfig.CleanOutput(o);
                Thread.Sleep(400);
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(delegate { FinishRenew(adapter, ok, detail); }));
                }
                catch { }
            });
        }

        private void FinishRenew(string adapter, bool ok, string detail)
        {
            lastResultColor = ok ? Theme.Ok : Theme.Danger;
            lastResult = ok ? "✔ 已重新获取「" + adapter + "」的 IP（" + DateTime.Now.ToString("HH:mm:ss") + "）" : "✖ 重新获取 IP 失败（" + DateTime.Now.ToString("HH:mm:ss") + "）：" + detail;
            LoadAdapters(false);
            EndBusy();
            AdapterConfig c = null;
            foreach (AdapterConfig a in adapters) if (a.Name == adapter) c = a;
            summary.Invalidate();
            if (ok)
            {
                SetMsg("✔ 已重新获取「" + adapter + "」的 IP：" + (c != null && c.IPv4.Length > 0 ? c.IPv4 : "尚未拿到地址（可能稍后才分配）"), Theme.Ok);
                StatusOk("已重新获取「" + adapter + "」的 IP 地址");
            }
            else
            {
                SetMsg("✖ 重新获取 IP 失败：" + detail, Theme.Danger);
                StatusErr("重新获取 IP 失败：" + detail);
            }
            try { app.Store.Log("网络配置", (ok ? "重新获取 IP 成功：" : "重新获取 IP 失败：") + adapter + (c != null && c.IPv4.Length > 0 ? " · " + c.IPv4 : "")); } catch { }
        }

        private void OnToggleAdapter()
        {
            if (busyOp) return;
            AdapterConfig c = Selected;
            if (c == null) return;
            if (!CheckAdmin()) return;
            bool enable = !c.Enabled;
            string heading = enable ? "启用网卡「" + c.Name + "」？" : "停用网卡「" + c.Name + "」？";
            string message = enable
                ? "启用后会重新加载该网卡的驱动并尝试连接网络，通常需要几秒钟。"
                : "停用后该网卡会立即断开：通过它上网、远程桌面或共享的连接都会中断，直到重新启用。\n如果这是你唯一联网的网卡且无法本地操作，请不要停用它。";
            if (!ConfirmDialog.Show(this, enable ? "启用网卡" : "停用网卡", heading, message, enable ? "启用网卡" : "停用网卡", !enable)) return;
            string adapter = c.Name;
            BeginBusy((enable ? "正在启用「" : "正在停用「") + adapter + "」…");
            ThreadPool.QueueUserWorkItem(delegate(object st)
            {
                string o = "";
                bool ok = NetConfig.SetAdapterEnabled(adapter, enable, out o);
                string detail = NetConfig.CleanOutput(o);
                Thread.Sleep(1200);
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke(new Action(delegate { FinishToggle(adapter, enable, ok, detail); }));
                }
                catch { }
            });
        }

        private void FinishToggle(string adapter, bool enable, bool ok, string detail)
        {
            lastResultColor = ok ? Theme.Ok : Theme.Danger;
            lastResult = (ok ? "✔ 已" + (enable ? "启用" : "停用") + "网卡「" + adapter + "」（" : "✖ " + (enable ? "启用" : "停用") + "网卡「" + adapter + "」失败（") + DateTime.Now.ToString("HH:mm:ss") + "）" + (ok ? "" : "：" + detail);
            LoadAdapters(false);
            EndBusy();
            summary.Invalidate();
            if (ok)
            {
                SetMsg("✔ 已" + (enable ? "启用" : "停用") + "网卡「" + adapter + "」。", Theme.Ok);
                StatusOk("已" + (enable ? "启用" : "停用") + "网卡「" + adapter + "」");
            }
            else
            {
                SetMsg("✖ 操作失败：" + detail, Theme.Danger);
                StatusErr("网卡操作失败：" + detail);
            }
            try { app.Store.Log("网络配置", (ok ? "已" + (enable ? "启用" : "停用") : "操作失败：") + "网卡「" + adapter + "」"); } catch { }
        }

        // ============================================================
        //  DNS 缓存 / 测速 / 网段扫描
        // ============================================================
        private void OnShowDnsCache()
        {
            string text = NetConfig.GetDnsCacheText();
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (lines.Length > 520)
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 500; i++) sb.AppendLine(lines[i]);
                sb.Append("… 内容较长（共 ").Append(lines.Length).Append(" 行），仅显示前 500 行。");
                text = sb.ToString();
            }
            TextViewDialog.Show(this, "DNS 解析缓存", "本机 DNS 解析缓存（ipconfig /displaydns）", "只读查看 · 需要刷新解析结果时可点「清空 DNS 缓存」", text);
        }

        private void OnFlushDns()
        {
            string detail;
            bool ok = Diagnostics.FlushDns(out detail);
            if (ok)
            {
                SetMsg("已清空 DNS 解析缓存（ipconfig /flushdns）。", Theme.Ok);
                StatusOk("DNS 解析缓存已刷新");
                try { app.Store.Log("刷新DNS", "从网络配置页清空 DNS 解析缓存"); } catch { }
            }
            else
            {
                string d = NetConfig.CleanOutput(detail);
                SetMsg("清空 DNS 缓存失败：" + d, Theme.Danger);
                StatusErr("清空 DNS 缓存失败：" + d);
            }
        }

        private void OnDnsBench()
        {
            AdapterConfig c = Selected;
            List<DnsPreset> servers = new List<DnsPreset>();
            foreach (DnsPreset p in NetConfig.DnsPresets) servers.Add(p);
            if (c != null && c.Dns.Count > 0)
                servers.Insert(0, new DnsPreset("当前网卡 DNS", c.Dns[0], c.Dns.Count > 1 ? c.Dns[1] : "", "网卡「" + c.Name + "」当前生效的 DNS"));
            DnsBenchDialog.Show(this, servers, this);
        }

        private void ApplyDnsFromBench(string ip1, string ip2)
        {
            dnsMode = NetConfig.ModeManual;
            dns1Box.Value = ip1 ?? "";
            dns2Box.Value = ip2 ?? "";
            ApplyModeToControls();
            SetMsg("已填入测速选中的 DNS：" + ip1 + (string.IsNullOrEmpty(ip2) ? "" : " / " + ip2) + "，点「应用配置」后生效。", Theme.Primary);
            StatusOk("已填入 DNS：" + ip1 + (string.IsNullOrEmpty(ip2) ? "" : " / " + ip2));
        }

        private void OnScan()
        {
            AdapterConfig c = Selected;
            if (c == null) { SetMsg("未选择网卡，无法扫描。", Theme.Danger); return; }
            if (!c.Enabled || c.IPv4.Length == 0)
            {
                ConfirmDialog.Alert(this, "无法扫描", "网卡「" + c.Name + "」当前" + (c.Enabled ? "没有 IPv4 地址" : "已禁用") + "，无法确定要扫描的网段。\n请先让网卡连接并获取 IPv4 地址后再试。", false);
                return;
            }
            string rangeText;
            List<string> targets = NetConfig.BuildScanHosts(c.IPv4, c.Mask, out rangeText);
            if (targets.Count == 0)
            {
                ConfirmDialog.Alert(this, "无法扫描", "根据网卡「" + c.Name + "」的地址 " + c.IPv4 + " 无法计算扫描范围：" + rangeText, false);
                return;
            }
            PageIp ipPage = IpPage;
            if (ipPage == null) { SetMsg("IP 台账页面不可用，无法扫描。", Theme.Danger); return; }
            string adapterName = c.Name;
            SubnetScanDialog.Show(this, adapterName, targets, rangeText, ipPage.Book, Path.Combine(app.Store.DataDir, "ipbook.tsv"), delegate(int added, int skipped)
            {
                ipPage.SaveAndRefreshFromExternal();
                try { app.Store.Log("网段扫描", "网卡「" + adapterName + "」" + rangeText + " · 加入台账 " + added + " 台，跳过已登记 " + skipped + " 台"); } catch { }
                StatusOk("网段扫描：已加入 IP 台账 " + added + " 台" + (skipped > 0 ? "（跳过已登记 " + skipped + " 台）" : ""));
                SetMsg("网段扫描：已加入 IP 台账 " + added + " 台，可到「IP 管理」页查看并检测在线 / 写入 hosts。", Theme.Ok);
            });
        }

        // ================================================================
        //  方案管理对话框
        // ================================================================
        private sealed class NetProfilesDialog : Form
        {
            private readonly PageNet page;
            private ListBox lb;
            private FlatButton btnDelete, btnLoad, btnClose;

            public static void Show(IWin32Window owner, PageNet page)
            {
                using (NetProfilesDialog d = new NetProfilesDialog(page)) d.ShowDialog(owner);
            }

            private NetProfilesDialog(PageNet page)
            {
                this.page = page;
                Text = "网络配置方案";
                ClientSize = new Size(620, 480);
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
                Controls.Add(Dlg.Heading("网络配置方案", 26, 20));
                Controls.Add(Dlg.Text("把常用网络环境（如公司固定 IP、家里 DHCP）存成方案；载入表单确认后再点「应用配置」写入网卡。", 26, 48, 568, 20, Theme.TextSub, Theme.FSmall));

                lb = new ListBox();
                lb.Location = new Point(26, 82);
                lb.Size = new Size(568, 322);
                lb.DrawMode = DrawMode.OwnerDrawFixed;
                lb.ItemHeight = 58;
                lb.BorderStyle = BorderStyle.FixedSingle;
                lb.BackColor = Theme.Card;
                lb.ForeColor = Theme.TextMain;
                lb.Font = Theme.FBody;
                lb.IntegralHeight = false;
                lb.DrawItem += Lb_DrawItem;
                lb.SelectedIndexChanged += delegate { UpdateButtons(); };
                lb.DoubleClick += delegate { DoLoad(); };
                lb.Paint += delegate(object s, PaintEventArgs e)
                {
                    if (lb.Items.Count == 0)
                        TextRenderer.DrawText(e.Graphics, "还没有网络方案。\n在「网络配置」页填好 IP / DNS 后，点工具条的「存为方案」即可保存。", Theme.FBody,
                            new Rectangle(0, 96, lb.Width, 72), Theme.TextMuted,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                };
                Controls.Add(lb);
                Reload();

                btnDelete = new FlatButton("删除方案", ButtonKind.SoftDanger, IconKind.Trash, 108, 34);
                btnDelete.Location = new Point(26, 12);
                btnDelete.Click += delegate { DoDelete(); };
                footer.Controls.Add(btnDelete);

                btnClose = new FlatButton("关闭", ButtonKind.Secondary, IconKind.None, 88, 34);
                btnClose.Location = new Point(footer.Width - 88 - 24, 12);
                btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnClose.DialogResult = DialogResult.Cancel;
                footer.Controls.Add(btnClose);

                btnLoad = new FlatButton("载入到表单", ButtonKind.Primary, IconKind.Restore, 118, 34);
                btnLoad.Location = new Point(btnClose.Left - 8 - 118, 12);
                btnLoad.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnLoad.Click += delegate { DoLoad(); };
                footer.Controls.Add(btnLoad);

                CancelButton = btnClose;
                UpdateButtons();
            }

            private void Reload()
            {
                lb.Items.Clear();
                foreach (NetProfile p in page.profiles.Items) lb.Items.Add(p);
                UpdateButtons();
                lb.Invalidate();
            }

            private void UpdateButtons()
            {
                if (btnLoad == null || btnDelete == null) return;
                bool has = lb.SelectedItem != null;
                btnLoad.Enabled = has;
                btnDelete.Enabled = has;
            }

            private NetProfile Current { get { return lb.SelectedItem as NetProfile; } }

            private void Lb_DrawItem(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= lb.Items.Count) return;
                NetProfile p = lb.Items[e.Index] as NetProfile;
                if (p == null) return;
                Graphics g = e.Graphics;
                bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                Rectangle b = e.Bounds;
                using (SolidBrush br = new SolidBrush(sel ? Theme.RowSel : Theme.Card)) g.FillRectangle(br, b);
                using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
                if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, b.Left, b.Top, 3, b.Height - 1);
                TextRenderer.DrawText(g, p.Name, Theme.FBodyBold, new Rectangle(b.X + 14, b.Y + 6, b.Width - 24, 22), sel ? Theme.Primary : Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                string l2 = "网卡 " + (p.Adapter.Length > 0 ? p.Adapter : "未指定") + " · " +
                    (p.IpMode == NetConfig.ModeStatic ? "静态 " + p.Ip + "/" + NetConfig.MaskToPrefix(NetConfig.NormalizeMask(p.Mask)) + (p.Gateway.Length > 0 ? " 网关 " + p.Gateway : "") : "自动获取（DHCP）") +
                    " · DNS " + (p.DnsMode == NetConfig.ModeManual ? p.Dns1 + (p.Dns2.Length > 0 ? ", " + p.Dns2 : "") : "自动");
                TextRenderer.DrawText(g, l2, Theme.FSmall, new Rectangle(b.X + 14, b.Y + 29, b.Width - 24, 20), Theme.TextSub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            private void DoLoad()
            {
                NetProfile p = Current;
                if (p == null) return;
                page.LoadProfile(p);
                DialogResult = DialogResult.OK;
                Close();
            }

            private void DoDelete()
            {
                NetProfile p = Current;
                if (p == null) return;
                if (!ConfirmDialog.Show(this, "删除网络方案", "删除方案「" + p.Name + "」？", "删除后无法恢复（只删除方案，不会改动本机网卡当前配置）。", "删除", true)) return;
                page.profiles.Items.Remove(p);
                page.profiles.Save(page.ProfilesPath);
                try { page.app.Store.Log("网络方案", "删除方案「" + p.Name + "」"); } catch { }
                Reload();
                page.StatusOk("已删除网络方案「" + p.Name + "」");
            }
        }

        // ================================================================
        //  DNS 测速对话框
        // ================================================================
        private sealed class DnsBenchDialog : Form
        {
            private sealed class BenchRow
            {
                public string Name = "", Ipa = "", Ipb = "";
                public int AvgMs = -1;
                public int OkCount = 0, Total = 3;
                public bool Done = false;
                public string Error = "";
            }

            private const int Rounds = 3;
            private const string TestDomain = "www.baidu.com";

            private readonly List<BenchRow> rows = new List<BenchRow>();
            private readonly PageNet page;
            private BufferedGrid grid;
            private Label lblInfo;
            private FlatButton btnRerun, btnUse, btnClose;
            private int remaining = 0;
            private int gen = 0;

            public static void Show(IWin32Window owner, List<DnsPreset> servers, PageNet page)
            {
                using (DnsBenchDialog d = new DnsBenchDialog(servers, page)) d.ShowDialog(owner);
            }

            private DnsBenchDialog(List<DnsPreset> servers, PageNet page)
            {
                this.page = page;
                foreach (DnsPreset p in servers)
                {
                    BenchRow r = new BenchRow();
                    r.Name = p.Name; r.Ipa = p.Ipa; r.Ipb = (p.Ipb == p.Ipa) ? "" : p.Ipb; r.Total = Rounds;
                    rows.Add(r);
                }
                Text = "DNS 测速";
                ClientSize = new Size(680, 520);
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
                Controls.Add(Dlg.Heading("DNS 测速 · 谁响应最快？", 26, 18));
                lblInfo = Dlg.Text("准备测试…", 26, 48, 628, 20, Theme.TextSub, Theme.FSmall);
                Controls.Add(lblInfo);

                grid = new BufferedGrid();
                GridStyle.Apply(grid);
                grid.Location = new Point(26, 78);
                grid.Size = new Size(628, 366);
                grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
                grid.RowTemplate.Height = 36;
                AddCol("DNS 服务", 150, DataGridViewAutoSizeColumnMode.None, 100);
                AddCol("服务器地址", 160, DataGridViewAutoSizeColumnMode.None, 100);
                AddCol("平均延迟", 100, DataGridViewAutoSizeColumnMode.None, 80);
                AddCol("成功率", 90, DataGridViewAutoSizeColumnMode.None, 70);
                AddCol("评价", DataGridViewAutoSizeColumnMode.Fill, 60);
                grid.CellPainting += Grid_CellPainting;
                grid.SelectionChanged += delegate { UpdateUse(); };
                grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) DoUse(); };
                grid.CellToolTipTextNeeded += delegate(object s, DataGridViewCellToolTipTextNeededEventArgs e)
                {
                    if (e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count) return;
                    BenchRow r = grid.Rows[e.RowIndex].Tag as BenchRow;
                    if (r == null) return;
                    e.ToolTipText = "对 " + TestDomain + " 发送 " + Rounds + " 次 A 记录查询，取成功查询的平均耗时" + (r.Error.Length > 0 ? "\n最近一次失败原因：" + r.Error : "");
                };
                Controls.Add(grid);

                btnRerun = new FlatButton("重新测速", ButtonKind.Secondary, IconKind.Refresh, 106, 34);
                btnRerun.Location = new Point(26, 12);
                btnRerun.Click += delegate { StartBench(); };
                footer.Controls.Add(btnRerun);

                btnClose = new FlatButton("关闭", ButtonKind.Secondary, IconKind.None, 88, 34);
                btnClose.Location = new Point(footer.Width - 88 - 24, 12);
                btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnClose.DialogResult = DialogResult.Cancel;
                footer.Controls.Add(btnClose);

                btnUse = new FlatButton("填入 DNS 表单", ButtonKind.Primary, IconKind.Check, 128, 34);
                btnUse.Location = new Point(btnClose.Left - 8 - 128, 12);
                btnUse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnUse.Click += delegate { DoUse(); };
                footer.Controls.Add(btnUse);

                CancelButton = btnClose;
                UpdateUse();
                FormClosed += delegate { gen++; };
                Shown += delegate { StartBench(); };
            }

            private void AddCol(string header, int width, DataGridViewAutoSizeColumnMode mode, int minWidth)
            {
                DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
                c.HeaderText = header; c.Width = width; c.AutoSizeMode = mode; c.MinimumWidth = minWidth;
                c.SortMode = DataGridViewColumnSortMode.NotSortable;
                grid.Columns.Add(c);
            }

            private void AddCol(string header, DataGridViewAutoSizeColumnMode mode, int minWidth)
            {
                AddCol(header, minWidth, mode, minWidth);
            }

            private void StartBench()
            {
                gen++;
                int myGen = gen;
                foreach (BenchRow r in rows) { r.AvgMs = -1; r.OkCount = 0; r.Error = ""; r.Done = false; }
                remaining = rows.Count;
                btnRerun.Enabled = false;
                btnUse.Enabled = false;
                lblInfo.Text = "测速中：对每个 DNS 发送 " + Rounds + " 次 " + TestDomain + " 的 A 记录查询，请稍候…";
                grid.Rows.Clear();
                grid.ClearSelection();
                foreach (BenchRow r in rows)
                {
                    int idx = grid.Rows.Add(new object[] { r.Name, r.Ipa + (r.Ipb.Length > 0 ? " / " + r.Ipb : ""), "", "", "" });
                    grid.Rows[idx].Tag = r;
                }
                grid.Invalidate();
                foreach (BenchRow r in rows)
                {
                    BenchRow row = r;
                    ThreadPool.QueueUserWorkItem(delegate(object st)
                    {
                        int sum = 0, ok = 0;
                        string lastErr = "";
                        for (int k = 0; k < Rounds; k++)
                        {
                            if (gen != myGen) return;
                            DnsResult res = Diagnostics.QueryA(TestDomain, row.Ipa, 1500);
                            if (res.Ok) { ok++; sum += res.ElapsedMs; }
                            else lastErr = res.Error ?? "";
                        }
                        row.OkCount = ok;
                        row.Total = Rounds;
                        row.AvgMs = ok > 0 ? sum / ok : -1;
                        row.Error = ok > 0 ? "" : lastErr;
                        row.Done = true;
                        try
                        {
                            if (!IsDisposed && IsHandleCreated)
                                BeginInvoke(new Action(delegate
                                {
                                    if (gen != myGen) return;
                                    int idx = rows.IndexOf(row);
                                    if (idx >= 0 && idx < grid.Rows.Count) grid.InvalidateRow(idx);
                                    remaining--;
                                    if (remaining <= 0) FinishBench();
                                    else lblInfo.Text = "测速中：已完成 " + (rows.Count - remaining) + " / " + rows.Count + " 个 DNS…";
                                }));
                        }
                        catch { }
                    });
                }
            }

            private void FinishBench()
            {
                rows.Sort(delegate(BenchRow a, BenchRow b)
                {
                    int ka = a.AvgMs < 0 ? int.MaxValue : a.AvgMs;
                    int kb = b.AvgMs < 0 ? int.MaxValue : b.AvgMs;
                    if (ka != kb) return ka.CompareTo(kb);
                    return string.CompareOrdinal(a.Name, b.Name);
                });
                grid.Rows.Clear();
                grid.ClearSelection();
                foreach (BenchRow r in rows)
                {
                    int idx = grid.Rows.Add(new object[] { r.Name, r.Ipa + (r.Ipb.Length > 0 ? " / " + r.Ipb : ""), "", "", "" });
                    grid.Rows[idx].Tag = r;
                }
                btnRerun.Enabled = true;
                BenchRow best = null;
                foreach (BenchRow r in rows) if (r.AvgMs >= 0) { best = r; break; }
                if (best != null)
                    lblInfo.Text = "测速完成：最快 " + best.Name + "（" + best.Ipa + "）平均 " + best.AvgMs + " ms，成功率 " + best.OkCount + "/" + best.Total + "；选中后点「填入 DNS 表单」。";
                else
                    lblInfo.Text = "测速完成：所有服务器均无响应，请检查本机网络连接后再点「重新测速」。";
                if (grid.Rows.Count > 0) grid.Rows[0].Selected = true;
                UpdateUse();
            }

            private void DoUse()
            {
                if (grid.CurrentRow == null || !grid.CurrentRow.Selected) return;
                BenchRow r = grid.CurrentRow.Tag as BenchRow;
                if (r == null || !r.Done || r.AvgMs < 0) return;
                page.ApplyDnsFromBench(r.Ipa, r.Ipb);
                DialogResult = DialogResult.OK;
                Close();
            }

            private void UpdateUse()
            {
                BenchRow r = null;
                if (grid.CurrentRow != null && grid.CurrentRow.Selected) r = grid.CurrentRow.Tag as BenchRow;
                if (r == null && grid.SelectedRows.Count > 0) r = grid.SelectedRows[0].Tag as BenchRow;
                btnUse.Enabled = r != null && r.Done && r.AvgMs >= 0;
            }

            private static void Grade(int avg, out string text, out Color fill, out Color border, out Color fore)
            {
                if (avg < 0) { text = "无响应"; fill = Theme.DangerSoft; border = Theme.DangerBorder; fore = Theme.Danger; return; }
                if (avg <= 30) { text = "极快"; fill = Theme.OkSoft; border = Theme.OkBorder; fore = Theme.Ok; }
                else if (avg <= 80) { text = "快"; fill = Theme.PrimarySoft; border = Theme.PrimaryBorder; fore = Theme.Primary; }
                else if (avg <= 180) { text = "一般"; fill = Theme.WarnSoft; border = Theme.WarnBorder; fore = Theme.Warn; }
                else { text = "慢"; fill = Theme.DangerSoft; border = Theme.DangerBorder; fore = Theme.Danger; }
            }

            private static void DrawCap(Graphics g, Rectangle b, string text, Color fill, Color border, Color fore)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Size ts = TextRenderer.MeasureText(text, Theme.FSmallBold);
                float w = Math.Min(b.Width - 14, ts.Width + 16);
                if (w < 30) w = b.Width - 14;
                Ui.Capsule(g, new RectangleF(b.X + 10, b.Y + (b.Height - 20) / 2f + 0.5f, w, 20), fill, border, text, Theme.FSmallBold, fore);
            }

            private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
            {
                if (e.RowIndex < 0) { GridStyle.PaintHeader(grid, e); return; }
                if (e.ColumnIndex < 0) { e.Handled = true; return; }
                DataGridViewRow row = grid.Rows[e.RowIndex];
                BenchRow r = row.Tag as BenchRow;
                if (r == null) { e.Handled = true; return; }
                Graphics g = e.Graphics;
                Rectangle b = e.CellBounds;
                bool sel = row.Selected;
                Color bg = sel ? Theme.RowSel : ((e.RowIndex % 2 == 1) ? Theme.CardAlt : Theme.Card);
                using (SolidBrush br = new SolidBrush(bg)) g.FillRectangle(br, b);
                using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
                if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, b.Left, b.Top, 3, b.Height - 1);
                Rectangle tr = new Rectangle(b.X + 10, b.Y, b.Width - 14, b.Height);
                TextFormatFlags tf = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                switch (e.ColumnIndex)
                {
                    case 0:
                        TextRenderer.DrawText(g, r.Name, Theme.FBodyBold, tr, sel ? Theme.Primary : Theme.TextMain, tf);
                        break;
                    case 1:
                        TextRenderer.DrawText(g, r.Ipa + (r.Ipb.Length > 0 ? " / " + r.Ipb : ""), Theme.FMono, tr, Theme.TextMain, tf);
                        break;
                    case 2:
                        if (!r.Done) TextRenderer.DrawText(g, "测速中…", Theme.FBody, tr, Theme.TextMuted, tf);
                        else if (r.AvgMs < 0) TextRenderer.DrawText(g, "失败", Theme.FBody, tr, Theme.Danger, tf);
                        else
                        {
                            string gt; Color gf, gb, gfo;
                            Grade(r.AvgMs, out gt, out gf, out gb, out gfo);
                            TextRenderer.DrawText(g, r.AvgMs + " ms", Theme.FBodyBold, tr, gfo, tf);
                        }
                        break;
                    case 3:
                        if (!r.Done) TextRenderer.DrawText(g, "—", Theme.FBody, tr, Theme.TextMuted, tf);
                        else
                        {
                            Color c3 = r.OkCount >= r.Total ? Theme.Ok : (r.OkCount > 0 ? Theme.Warn : Theme.Danger);
                            TextRenderer.DrawText(g, r.OkCount + "/" + r.Total, Theme.FBody, tr, c3, tf);
                        }
                        break;
                    case 4:
                        if (!r.Done) DrawCap(g, b, "测速中", Color.FromArgb(241, 243, 245), Color.FromArgb(225, 229, 234), Theme.TextSub);
                        else
                        {
                            string gt; Color gf, gb, gfo;
                            Grade(r.AvgMs, out gt, out gf, out gb, out gfo);
                            DrawCap(g, b, gt, gf, gb, gfo);
                        }
                        break;
                }
                e.Handled = true;
            }
        }

        // ================================================================
        //  网段扫描对话框（并发 Ping + ARP 表补全 MAC + 一键加入 IP 台账）
        // ================================================================
        private sealed class SubnetScanDialog : Form
        {
            private const int COL_STATE = 0, COL_IP = 1, COL_MS = 2, COL_MAC = 3, COL_NOTE = 4;

            private sealed class ScanHost
            {
                public string IP = "";
                public string Mac = "";
                public int Ms = -1;
                public int Kind = 0;   // 0 = Ping 在线, 1 = 仅 ARP 缓存
            }

            private readonly List<string> targets;
            private readonly string rangeText;
            private readonly IpBook book;
            private readonly string bookPath;
            private readonly Action<int, int> onImported;

            private readonly List<ScanHost> found = new List<ScanHost>();
            private readonly Dictionary<string, ScanHost> byIp = new Dictionary<string, ScanHost>();
            private readonly object sync = new object();
            private int nextIndex = -1;
            private int workersDone = 0;
            private int workerCount = 0;
            private int gen = 0;
            private volatile bool closed = false;

            private BufferedGrid grid;
            private Label lblInfo;
            private FlatButton btnImport, btnRescan, btnClose;

            public static void Show(IWin32Window owner, string adapterName, List<string> targets, string rangeText, IpBook book, string bookPath, Action<int, int> onImported)
            {
                using (SubnetScanDialog d = new SubnetScanDialog(adapterName, targets, rangeText, book, bookPath, onImported))
                    d.ShowDialog(owner);
            }

            private SubnetScanDialog(string adapterName, List<string> targets, string rangeText, IpBook book, string bookPath, Action<int, int> onImported)
            {
                this.targets = targets;
                this.rangeText = rangeText;
                this.book = book;
                this.bookPath = bookPath;
                this.onImported = onImported;

                Text = "网段扫描";
                ClientSize = new Size(680, 528);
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
                Controls.Add(Dlg.Heading("网段扫描", 26, 18));
                Controls.Add(Dlg.Text("网卡「" + adapterName + "」所在网段：" + (rangeText.Length > 0 ? rangeText : "—"), 26, 48, 628, 20, Theme.TextSub, Theme.FSmall));
                lblInfo = Dlg.Text("准备扫描…", 26, 70, 628, 20, Theme.TextSub, Theme.FSmall);
                Controls.Add(lblInfo);

                grid = new BufferedGrid();
                GridStyle.Apply(grid);
                grid.Location = new Point(26, 100);
                grid.Size = new Size(628, 352);
                grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
                grid.RowTemplate.Height = 36;
                AddCol("状态", 96, DataGridViewAutoSizeColumnMode.None, 84);
                AddCol("IP 地址", 140, DataGridViewAutoSizeColumnMode.None, 120);
                AddCol("延迟", 84, DataGridViewAutoSizeColumnMode.None, 70);
                AddCol("MAC 地址", 154, DataGridViewAutoSizeColumnMode.None, 130);
                AddCol("备注", DataGridViewAutoSizeColumnMode.Fill, 100);
                grid.CellPainting += Grid_CellPainting;
                Controls.Add(grid);

                btnImport = new FlatButton("加入 IP 台账", ButtonKind.Primary, IconKind.Import, 190, 34);
                btnImport.Location = new Point(26, 12);
                btnImport.Enabled = false;
                btnImport.Click += delegate { DoImport(); };
                footer.Controls.Add(btnImport);

                btnClose = new FlatButton("关闭", ButtonKind.Secondary, IconKind.None, 88, 34);
                btnClose.Location = new Point(footer.Width - 88 - 24, 12);
                btnClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnClose.DialogResult = DialogResult.Cancel;
                footer.Controls.Add(btnClose);

                btnRescan = new FlatButton("重新扫描", ButtonKind.Secondary, IconKind.Refresh, 106, 34);
                btnRescan.Location = new Point(btnClose.Left - 8 - 106, 12);
                btnRescan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                btnRescan.Click += delegate { StartScan(); };
                footer.Controls.Add(btnRescan);

                CancelButton = btnClose;
                FormClosed += delegate { closed = true; gen++; };
                Shown += delegate { StartScan(); };
            }

            private void AddCol(string header, int width, DataGridViewAutoSizeColumnMode mode, int minWidth)
            {
                DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
                c.HeaderText = header; c.Width = width; c.AutoSizeMode = mode; c.MinimumWidth = minWidth;
                c.SortMode = DataGridViewColumnSortMode.NotSortable;
                grid.Columns.Add(c);
            }

            private void AddCol(string header, DataGridViewAutoSizeColumnMode mode, int minWidth)
            {
                AddCol(header, minWidth, mode, minWidth);
            }

            private void StartScan()
            {
                gen++;
                int myGen = gen;
                lock (sync) { found.Clear(); byIp.Clear(); }
                nextIndex = -1;
                workersDone = 0;
                grid.Rows.Clear();
                btnImport.Enabled = false;
                btnImport.Text = "加入 IP 台账";
                btnRescan.Enabled = false;
                lblInfo.Text = "正在扫描 " + rangeText + " …";
                workerCount = Math.Min(64, Math.Max(1, targets.Count));
                for (int i = 0; i < workerCount; i++)
                {
                    Thread t = new Thread(delegate()
                    {
                        while (!closed && gen == myGen)
                        {
                            int idx = Interlocked.Increment(ref nextIndex);
                            if (idx >= targets.Count) break;
                            string ip = targets[idx];
                            int ms = 0;
                            bool ok = NetInfo.PingHost(ip, 420, out ms);
                            if (ok)
                            {
                                ScanHost h = new ScanHost();
                                h.IP = ip; h.Ms = ms; h.Kind = 0;
                                bool added = false;
                                lock (sync)
                                {
                                    if (!byIp.ContainsKey(ip)) { byIp[ip] = h; found.Add(h); added = true; }
                                }
                                if (added)
                                {
                                    try
                                    {
                                        if (!closed && !IsDisposed && IsHandleCreated)
                                            BeginInvoke(new Action(delegate { if (gen == myGen && !closed) AddGridRow(h); }));
                                    }
                                    catch { }
                                }
                            }
                        }
                        if (Interlocked.Increment(ref workersDone) == workerCount && gen == myGen && !closed)
                        {
                            try
                            {
                                List<ArpEntry> arp = NetInfo.GetArpTable();
                                HashSet<string> targetSet = new HashSet<string>(targets);
                                lock (sync)
                                {
                                    foreach (ArpEntry a in arp)
                                    {
                                        if (a.IP == null || !targetSet.Contains(a.IP)) continue;
                                        if (!IpUtil.IsValidMac(a.Mac) || !IpUtil.IsUnicastMac(a.Mac)) continue;
                                        ScanHost exist;
                                        if (byIp.TryGetValue(a.IP, out exist)) { exist.Mac = a.Mac; continue; }
                                        ScanHost h = new ScanHost();
                                        h.IP = a.IP; h.Mac = a.Mac; h.Ms = -1; h.Kind = 1;
                                        byIp[a.IP] = h; found.Add(h);
                                    }
                                }
                            }
                            catch { }
                            try
                            {
                                if (!closed && !IsDisposed && IsHandleCreated)
                                    BeginInvoke(new Action(delegate { if (gen == myGen && !closed) FinishScan(); }));
                            }
                            catch { }
                        }
                    });
                    t.IsBackground = true;
                    t.Start();
                }
            }

            private void AddGridRow(ScanHost h)
            {
                int idx = grid.Rows.Add(new object[] { "", h.IP, h.Ms >= 0 ? h.Ms + " ms" : "—", h.Mac.Length > 0 ? h.Mac : "—", h.Kind == 0 ? "Ping 响应" : "ARP 缓存（可能在线）" });
                grid.Rows[idx].Tag = h;
                lblInfo.Text = "正在扫描 " + rangeText + " · 已发现 " + grid.Rows.Count + " 台…";
            }

            private void FinishScan()
            {
                List<ScanHost> sorted;
                lock (sync) sorted = new List<ScanHost>(found);
                sorted.Sort(delegate(ScanHost a, ScanHost b) { return NetConfig.IpToUint(a.IP).CompareTo(NetConfig.IpToUint(b.IP)); });
                grid.Rows.Clear();
                int pingCount = 0, arpCount = 0;
                foreach (ScanHost h in sorted)
                {
                    if (h.Kind == 0) pingCount++; else arpCount++;
                    string note = h.Kind == 0 ? ("Ping 响应" + (h.Mac.Length > 0 ? " · MAC 来自 ARP" : "")) : "ARP 缓存（可能在线）";
                    int idx = grid.Rows.Add(new object[] { "", h.IP, h.Ms >= 0 ? h.Ms + " ms" : "—", h.Mac.Length > 0 ? h.Mac : "—", note });
                    grid.Rows[idx].Tag = h;
                }
                lblInfo.Text = "扫描完成 " + rangeText + " · 发现在线 " + sorted.Count + " 台（Ping " + pingCount + " · ARP " + arpCount + "）";
                btnRescan.Enabled = true;
                UpdateImport();
            }

            private void UpdateImport()
            {
                int fresh = 0;
                lock (sync)
                {
                    foreach (ScanHost h in found) if (book.FindByIp(h.IP) == null) fresh++;
                }
                btnImport.Enabled = fresh > 0;
                btnImport.Text = fresh > 0 ? "加入 IP 台账（" + fresh + "）" : "没有可加入的新设备";
            }

            private void DoImport()
            {
                int added = 0, skipped = 0;
                List<ScanHost> snap;
                lock (sync) snap = new List<ScanHost>(found);
                foreach (ScanHost h in snap)
                {
                    if (book.FindByIp(h.IP) != null) { skipped++; continue; }
                    IpRecord r = new IpRecord();
                    r.IP = h.IP;
                    r.Mac = (h.Mac.Length > 0 && IpUtil.IsValidMac(h.Mac)) ? h.Mac : "";
                    r.Name = "";
                    r.Kind = "其他";
                    r.Use = "";
                    r.Domains = "";
                    r.Note = h.Kind == 0 ? "网段扫描发现（Ping 在线）" : "网段扫描发现（ARP 缓存）";
                    book.Items.Add(r);
                    added++;
                }
                if (added == 0)
                {
                    ConfirmDialog.Alert(this, "没有新设备", "扫描发现的设备都已经登记在 IP 台账里了，无需重复加入。", false);
                    return;
                }
                try { book.Save(bookPath); } catch { }
                try { if (onImported != null) onImported(added, skipped); } catch { }
                ConfirmDialog.Alert(this, "已加入 IP 台账", "已加入 " + added + " 台新设备" + (skipped > 0 ? "，跳过已登记 " + skipped + " 台" : "") + "。\n可到「IP 管理」页继续检测端口、补全名称或写入 hosts。", false);
                UpdateImport();
            }

            private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
            {
                if (e.RowIndex < 0) { GridStyle.PaintHeader(grid, e); return; }
                if (e.ColumnIndex < 0) { e.Handled = true; return; }
                DataGridViewRow row = grid.Rows[e.RowIndex];
                ScanHost h = row.Tag as ScanHost;
                if (h == null) { e.Handled = true; return; }
                Graphics g = e.Graphics;
                Rectangle b = e.CellBounds;
                bool sel = row.Selected;
                Color bg = sel ? Theme.RowSel : ((e.RowIndex % 2 == 1) ? Theme.CardAlt : Theme.Card);
                using (SolidBrush br = new SolidBrush(bg)) g.FillRectangle(br, b);
                using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
                if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, b.Left, b.Top, 3, b.Height - 1);
                Rectangle tr = new Rectangle(b.X + 10, b.Y, b.Width - 14, b.Height);
                TextFormatFlags tf = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                switch (e.ColumnIndex)
                {
                    case COL_STATE:
                        if (h.Kind == 0) DrawCap(g, b, "在线", Theme.OkSoft, Theme.OkBorder, Theme.Ok);
                        else DrawCap(g, b, "ARP 缓存", Theme.WarnSoft, Theme.WarnBorder, Theme.Warn);
                        break;
                    case COL_IP:
                        TextRenderer.DrawText(g, h.IP, Theme.FMonoBold, tr, Theme.TextMain, tf);
                        break;
                    case COL_MS:
                        if (h.Ms < 0) TextRenderer.DrawText(g, "—", Theme.FBody, tr, Theme.TextMuted, tf);
                        else
                        {
                            Color mc = h.Ms <= 40 ? Theme.Ok : (h.Ms <= 150 ? Theme.Primary : Theme.Warn);
                            TextRenderer.DrawText(g, h.Ms + " ms", Theme.FBody, tr, mc, tf);
                        }
                        break;
                    case COL_MAC:
                        TextRenderer.DrawText(g, h.Mac.Length > 0 ? h.Mac : "—", Theme.FMono, tr, h.Mac.Length > 0 ? Theme.TextMain : Theme.TextMuted, tf);
                        break;
                    case COL_NOTE:
                        TextRenderer.DrawText(g, e.FormattedValue != null ? e.FormattedValue.ToString() : "", Theme.FSmall, tr, Theme.TextSub, tf);
                        break;
                }
                e.Handled = true;
            }

            private static void DrawCap(Graphics g, Rectangle b, string text, Color fill, Color border, Color fore)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Size ts = TextRenderer.MeasureText(text, Theme.FSmallBold);
                float w = Math.Min(b.Width - 14, ts.Width + 16);
                if (w < 30) w = b.Width - 14;
                Ui.Capsule(g, new RectangleF(b.X + 10, b.Y + (b.Height - 20) / 2f + 0.5f, w, 20), fill, border, text, Theme.FSmallBold, fore);
            }
        }
    }
}
