using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace NetPilot
{
    // ================================================================
    //  诊断检测页：验证 hosts 是否生效 / 对比公共 DNS / 端口连通性
    // ================================================================
    internal sealed class PageDiagnostics : PageBase
    {
        private const int COL_DOMAIN = 0, COL_HOSTS = 1, COL_SYS = 2, COL_PUB = 3, COL_TCP = 4, COL_VERDICT = 5;

        private Panel toolbar, cardWrap, card;
        private InputShell domainBox;
        private FlatButton btnRun, btnFlush, btnFill;
        private ToggleSwitch swPub, swTcp;
        private Label lblPubDns, lblEmpty;
        private BufferedGrid grid;
        private List<DiagRow> rows = new List<DiagRow>();
        private bool running = false;

        public PageDiagnostics(AppState state) : base(state)
        {
            BuildToolbar();
            BuildCard();
            Controls.Add(cardWrap);
            Controls.Add(toolbar);
            app.SettingsChanged += delegate { UpdateHint(); };
        }

        private void BuildToolbar()
        {
            toolbar = new Panel();
            toolbar.Dock = DockStyle.Top;
            toolbar.Height = 96;
            toolbar.BackColor = Theme.Card;
            Ui.Card(toolbar);
            toolbar.Resize += delegate { LayoutToolbar(); };

            domainBox = InputShell.Single("输入要检测的域名，多个用空格或逗号分隔，例如 api.dev.local www.baidu.com", 400, 34);
            domainBox.Location = new Point(14, 11);
            domainBox.Inner.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Run(); }
            };
            toolbar.Controls.Add(domainBox);

            btnRun = new FlatButton("开始检测", ButtonKind.Primary, IconKind.Pulse, 122, 34);
            btnRun.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnRun.Click += delegate { Run(); };
            toolbar.Controls.Add(btnRun);

            btnFlush = new FlatButton("刷新 DNS 缓存", ButtonKind.Secondary, IconKind.Bolt, 138, 34);
            btnFlush.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnFlush.Click += delegate { FlushDns(); };
            toolbar.Controls.Add(btnFlush);

            btnFill = new FlatButton("填入 hosts 域名", ButtonKind.Secondary, IconKind.List, 152, 34);
            btnFill.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnFill.Click += delegate { FillFromHosts(true); };
            toolbar.Controls.Add(btnFill);

            swPub = new ToggleSwitch();
            swPub.Location = new Point(16, 61);
            swPub.Checked = true;
            toolbar.Controls.Add(swPub);
            Label l1 = MakeLabel("对比公共 DNS 解析结果", 62, 60, 180);
            toolbar.Controls.Add(l1);

            swTcp = new ToggleSwitch();
            swTcp.Location = new Point(250, 61);
            swTcp.Checked = true;
            toolbar.Controls.Add(swTcp);
            Label l2 = MakeLabel("检测 443 / 80 端口连通性", 296, 60, 200);
            toolbar.Controls.Add(l2);

            lblPubDns = new Label();
            lblPubDns.Font = Theme.FSmall;
            lblPubDns.ForeColor = Theme.TextMuted;
            lblPubDns.BackColor = Theme.Card;
            lblPubDns.AutoSize = false;
            lblPubDns.TextAlign = ContentAlignment.MiddleRight;
            lblPubDns.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            lblPubDns.SetBounds(520, 60, 400, 24);
            toolbar.Controls.Add(lblPubDns);

            UpdateHint();
        }

        private Label MakeLabel(string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.FBody;
            l.ForeColor = Theme.TextMain;
            l.BackColor = Theme.Card;
            l.AutoSize = false;
            l.UseMnemonic = false;
            l.SetBounds(x, y, w, 24);
            l.TextAlign = ContentAlignment.MiddleLeft;
            return l;
        }

        private void UpdateHint()
        {
            lblPubDns.Text = "用于对比的公共 DNS：" + app.Settings.PublicDns + "（可在设置页修改）";
            lblPubDns.Left = toolbar.Width - 14 - lblPubDns.Width;
        }

        private void LayoutToolbar()
        {
            int right = toolbar.Width - 14;
            btnRun.Location = new Point(right - btnRun.Width, 11);
            btnFlush.Location = new Point(btnRun.Left - 10 - btnFlush.Width, 11);
            btnFill.Location = new Point(btnFlush.Left - 10 - btnFill.Width, 11);
            domainBox.Width = Math.Max(200, btnFill.Left - 14 - 8 - 14);
            lblPubDns.Left = toolbar.Width - 14 - lblPubDns.Width;
        }

        private void BuildCard()
        {
            cardWrap = new Panel();
            cardWrap.Dock = DockStyle.Fill;
            cardWrap.BackColor = Theme.Bg;
            cardWrap.Padding = new Padding(0, 12, 0, 0);

            card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            Ui.Card(card);

            grid = new BufferedGrid();
            GridStyle.Apply(grid);
            grid.Dock = DockStyle.Fill;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;

            AddCol("域名", 206, DataGridViewAutoSizeColumnMode.None);
            AddCol("hosts 映射 IP", 132, DataGridViewAutoSizeColumnMode.None);
            AddCol("系统解析结果（hosts 生效后）", 220, DataGridViewAutoSizeColumnMode.Fill);
            AddCol("公共 DNS 解析", 178, DataGridViewAutoSizeColumnMode.None);
            AddCol("端口连通性 443 / 80", 166, DataGridViewAutoSizeColumnMode.None);
            AddCol("结论", 116, DataGridViewAutoSizeColumnMode.None);

            grid.CellPainting += Grid_CellPainting;
            grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.RowIndex >= rows.Count) return;
                try { Clipboard.SetText(rows[e.RowIndex].Domain); StatusOk("已复制域名 " + rows[e.RowIndex].Domain); } catch { }
            };
            card.Controls.Add(grid);

            lblEmpty = new Label();
            lblEmpty.AutoSize = false;
            lblEmpty.TextAlign = ContentAlignment.MiddleCenter;
            lblEmpty.ForeColor = Theme.TextMuted;
            lblEmpty.BackColor = Theme.Card;
            lblEmpty.Font = Theme.FBody;
            lblEmpty.Text = "还没有检测结果\n输入域名后点击「开始检测」，或点击「填入 hosts 域名」一键载入已启用的域名。\n\n检测原理：先用 Windows 解析器查一次（hosts 会在这里生效），再直连公共 DNS 查一次做对比。";
            lblEmpty.Visible = true;
            card.Controls.Add(lblEmpty);
            lblEmpty.BringToFront();
            card.Resize += delegate { if (lblEmpty != null) lblEmpty.Bounds = new Rectangle(0, 36, card.Width, card.Height - 36); };
            lblEmpty.Bounds = new Rectangle(0, 36, 800, 400);
            cardWrap.Controls.Add(card);
        }

        private void AddCol(string header, int width, DataGridViewAutoSizeColumnMode mode)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = header; c.Width = width; c.AutoSizeMode = mode; c.MinimumWidth = 100;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(c);
        }

        // ---------------- 自绘 ----------------
        private void Grid_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0) { GridStyle.PaintHeader(grid, e); return; }
            if (e.ColumnIndex < 0) { e.Handled = true; return; }
            if (e.RowIndex >= rows.Count) { e.Handled = true; return; }
            DiagRow r = rows[e.RowIndex];
            DataGridViewRow row = grid.Rows[e.RowIndex];
            Graphics g = e.Graphics;
            Rectangle b = e.CellBounds;
            bool sel = row.Selected;
            Color bg = sel ? Theme.RowSel : ((e.RowIndex % 2 == 1) ? Theme.CardAlt : Theme.Card);
            using (SolidBrush br = new SolidBrush(bg)) g.FillRectangle(br, b);
            using (Pen lp = new Pen(Theme.LineSoft)) g.DrawLine(lp, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
            if (sel) using (SolidBrush sb = new SolidBrush(Theme.Primary)) g.FillRectangle(sb, b.Left, b.Top, 3, b.Height - 1);

            Rectangle tr = new Rectangle(b.X + 8, b.Y, b.Width - 12, b.Height);
            switch (e.ColumnIndex)
            {
                case COL_DOMAIN:
                    TextRenderer.DrawText(g, r.Domain, Theme.FBodyBold, tr, Theme.TextMain, Flags());
                    break;
                case COL_HOSTS:
                    if (string.IsNullOrEmpty(r.HostsIP))
                        TextRenderer.DrawText(g, "未配置", Theme.FSmall, tr, Theme.TextMuted, Flags());
                    else
                        TextRenderer.DrawText(g, r.HostsIP, Theme.FMono, tr, Theme.TextMain, Flags());
                    break;
                case COL_SYS:
                    {
                        Color c = Theme.TextMain;
                        if (r.Verdict == "检测中…") c = Theme.TextMuted;
                        else if (!r.SysOk) c = Theme.Danger;
                        Font f = (r.SysOk && r.Verdict != "检测中…") ? Theme.FMono : Theme.FBody;
                        TextRenderer.DrawText(g, r.SystemResult, f, tr, c, Flags());
                        break;
                    }
                case COL_PUB:
                    {
                        Color c = Theme.TextSub;
                        if (r.PublicResult.StartsWith("公共 DNS 超时") || r.PublicResult.StartsWith("公共 DNS 查询失败") || r.PublicResult.StartsWith("DNS 返回") || r.PublicResult.StartsWith("响应")) c = Theme.Warn;
                        else if (string.IsNullOrEmpty(r.PublicResult) || r.PublicResult == "未检测" || r.PublicResult == "检测中…") c = Theme.TextMuted;
                        else if (r.PubOk) c = Theme.TextSub;
                        TextRenderer.DrawText(g, r.PublicResult, r.PubOk ? Theme.FMono : Theme.FBody, tr, c, Flags());
                        break;
                    }
                case COL_TCP:
                    {
                        Color c = Theme.TextSub;
                        string t = r.TcpResult;
                        if (t.EndsWith("ms") || t.Contains(" 通 ")) c = Theme.Ok;
                        else if (t == "不可达") c = Theme.Danger;
                        else if (t == "等待中…" || t == "未检测" || t == "—") c = Theme.TextMuted;
                        else if (t.StartsWith("黑洞")) c = Theme.Warn;
                        TextRenderer.DrawText(g, t, t.Contains("ms") || t.Contains(" 通 ") ? Theme.FMono : Theme.FBody, tr, c, Flags());
                        break;
                    }
                case COL_VERDICT:
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        Color fill, border, tf;
                        switch (r.VerdictKind)
                        {
                            case 0: fill = Theme.OkSoft; border = Theme.OkBorder; tf = Theme.Ok; break;
                            case 1: fill = Theme.WarnSoft; border = Theme.WarnBorder; tf = Theme.Warn; break;
                            case 2: fill = Theme.DangerSoft; border = Theme.DangerBorder; tf = Theme.Danger; break;
                            default: fill = Color.FromArgb(241, 243, 245); border = Color.FromArgb(225, 229, 234); tf = Theme.TextSub; break;
                        }
                        Size ts = TextRenderer.MeasureText(r.Verdict, Theme.FSmallBold);
                        float w = Math.Min(b.Width - 16, ts.Width + 18);
                        RectangleF cap = new RectangleF(b.X + 10, b.Y + (b.Height - 20) / 2f + 0.5f, w, 20);
                        Ui.Capsule(g, cap, fill, border, r.Verdict, Theme.FSmallBold, tf);
                        break;
                    }
            }
            e.Handled = true;
        }

        private static TextFormatFlags Flags()
        {
            return TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        }

        // ---------------- 数据 ----------------
        private void FillFromHosts(bool announce)
        {
            List<string> list = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (HostsEntry e in app.Doc.Entries)
            {
                if (!e.Enabled) continue;
                foreach (string h in e.Hosts) if (seen.Add(h)) list.Add(h);
            }
            if (list.Count == 0)
            {
                if (announce) ConfirmDialog.Alert(this, "没有可检测的域名", "当前 hosts 中没有已启用的条目。请先在「条目管理」添加并启用条目，或在输入框里手动填写域名。", false);
                return;
            }
            domainBox.Value = string.Join(" ", list.ToArray());
            if (announce) Status("已填入 " + list.Count + " 个来自 hosts 的域名，点击「开始检测」");
        }

        public void SetDomainsAndRun(string[] domains)
        {
            domainBox.Value = string.Join(" ", domains);
            Run();
        }

        // 供界面预览截图使用：填入指定域名并立即开始检测
        public void RunForShot(string domains)
        {
            domainBox.Value = domains ?? "";
            Run();
        }

        private void FlushDns()
        {
            string detail;
            if (Diagnostics.FlushDns(out detail)) { app.Store.Log("刷新DNS", detail); StatusOk(detail + "，重新检测可看到最新结果"); }
            else { StatusErr(detail); ConfirmDialog.Alert(this, "刷新失败", detail, true); }
        }

        private void Run()
        {
            if (running) return;
            List<string> rawTokens = HostsDocument.SplitHostTokens(domainBox.Value);
            List<string> domains = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int invalid = 0;
            foreach (string t in rawTokens)
            {
                if (!HostsDocument.IsValidHostName(t)) { invalid++; continue; }
                if (seen.Add(t)) domains.Add(t);
            }
            if (domains.Count == 0)
            {
                ConfirmDialog.Alert(this, "请输入域名", "请先在输入框里填写要检测的域名（多个用空格或逗号分隔），或点击「填入 hosts 域名」。", false);
                return;
            }
            // hosts 映射表（已启用条目，同一域名取第一条）
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (HostsEntry e in app.Doc.Entries)
            {
                if (!e.Enabled) continue;
                foreach (string h in e.Hosts) if (!map.ContainsKey(h)) map[h] = e.IP;
            }

            bool checkPub = swPub.Checked;
            bool checkTcp = swTcp.Checked;
            string pubDns = app.Settings.PublicDns;

            running = true;
            btnRun.Enabled = false;
            btnRun.Text = "检测中…";
            lblEmpty.Visible = false;

            rows = new List<DiagRow>();
            grid.Rows.Clear();
            foreach (string d in domains)
            {
                DiagRow r = new DiagRow();
                r.Domain = d;
                string ip;
                r.HostsIP = map.TryGetValue(d, out ip) ? ip : "";
                r.SystemResult = "检测中…";
                r.PublicResult = checkPub ? "检测中…" : "未检测";
                r.TcpResult = checkTcp ? "等待中…" : "未检测";
                r.Verdict = "检测中…";
                r.VerdictKind = 3;
                rows.Add(r);
                int i = grid.Rows.Add();
                grid.Rows[i].Tag = r;
                SyncRow(i);
            }
            Status("正在检测 " + domains.Count + " 个域名" + (invalid > 0 ? "（已忽略 " + invalid + " 个不合法输入）" : "") + "…");

            Thread th = new Thread(delegate()
            {
                try
                {
                    for (int i = 0; i < domains.Count; i++)
                    {
                        string domain = domains[i];
                        string hostsIP = rows[i].HostsIP;
                        DiagRow res = ComputeRow(domain, hostsIP, checkPub, checkTcp, pubDns);
                        int idx = i;
                        if (IsDisposed) return;
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                if (idx < rows.Count)
                                {
                                    rows[idx] = res;
                                    if (idx < grid.Rows.Count)
                                    {
                                        grid.Rows[idx].Tag = res;
                                        SyncRow(idx);
                                        grid.InvalidateRow(idx);
                                    }
                                }
                            });
                        }
                        catch { return; }
                        Thread.Sleep(20);
                    }
                    if (IsDisposed) return;
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            running = false;
                            btnRun.Enabled = true;
                            btnRun.Text = "开始检测";
                            int ok = 0, warn = 0, bad = 0, neu = 0;
                            foreach (DiagRow r in rows)
                            {
                                if (r.VerdictKind == 0) ok++;
                                else if (r.VerdictKind == 1) warn++;
                                else if (r.VerdictKind == 2) bad++;
                                else neu++;
                            }
                            string msg = "检测完成：共 " + rows.Count + " 个域名 · 生效 " + ok + " · 未命中 " + warn + " · 失败 " + bad + (neu > 0 ? " · 其它 " + neu : "");
                            Status(msg);
                            app.Store.Log("诊断", msg);
                        });
                    }
                    catch { }
                }
                catch
                {
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate { running = false; btnRun.Enabled = true; btnRun.Text = "开始检测"; StatusErr("检测过程出现异常，请重试"); });
                    }
                    catch { }
                }
            });
            th.IsBackground = true;
            th.Name = "NetPilot-Diag";
            th.Start();
        }

        private DiagRow ComputeRow(string domain, string hostsIP, bool checkPub, bool checkTcp, string pubDns)
        {
            DiagRow r = new DiagRow();
            r.Domain = domain;
            r.HostsIP = hostsIP;

            DnsResult sys = Diagnostics.ResolveSystem(domain);
            r.SysOk = sys.Ok;
            r.SystemResult = sys.Ok ? sys.AddressText : sys.Error;

            // 判定 hosts 是否生效
            if (!string.IsNullOrEmpty(hostsIP))
            {
                bool hit = false;
                foreach (string a in sys.Addresses)
                    if (string.Equals(NormalizeIp(a), NormalizeIp(hostsIP), StringComparison.OrdinalIgnoreCase)) { hit = true; break; }
                if (hit) { r.Verdict = "生效"; r.VerdictKind = 0; }
                else if (sys.Ok) { r.Verdict = "未命中"; r.VerdictKind = 1; }
                else { r.Verdict = "解析失败"; r.VerdictKind = 2; }
            }
            else
            {
                if (sys.Ok) { r.Verdict = "仅 DNS 解析"; r.VerdictKind = 3; }
                else { r.Verdict = "解析失败"; r.VerdictKind = 2; }
            }

            if (checkPub)
            {
                DnsResult pr = Diagnostics.QueryA(domain, pubDns, 2500);
                r.PubOk = pr.Ok;
                r.PublicResult = pr.Ok ? pr.AddressText : pr.Error;
            }
            else r.PublicResult = "未检测";

            if (checkTcp)
            {
                string target = "";
                if (!string.IsNullOrEmpty(hostsIP)) target = hostsIP;
                else
                {
                    foreach (string a in sys.Addresses) if (a.IndexOf(':') < 0) { target = a; break; }
                    if (target.Length == 0 && sys.Addresses.Count > 0) target = sys.Addresses[0];
                }
                if (string.IsNullOrEmpty(target)) r.TcpResult = "—";
                else
                {
                    int ms;
                    r.TcpResult = Diagnostics.ProbeHttp(target, out ms);
                    r.LatencyMs = ms;
                }
            }
            else r.TcpResult = "未检测";
            return r;
        }

        private static string NormalizeIp(string ip)
        {
            try { return IPAddressText(ip); } catch { return ip; }
        }

        private static string IPAddressText(string ip)
        {
            System.Net.IPAddress a;
            if (System.Net.IPAddress.TryParse(ip, out a)) return a.ToString();
            return ip;
        }

        private void SyncRow(int i)
        {
            if (i < 0 || i >= grid.Rows.Count || i >= rows.Count) return;
            DiagRow r = rows[i];
            DataGridViewRow row = grid.Rows[i];
            row.Cells[COL_DOMAIN].Value = r.Domain;
            row.Cells[COL_HOSTS].Value = string.IsNullOrEmpty(r.HostsIP) ? "未配置" : r.HostsIP;
            row.Cells[COL_SYS].Value = r.SystemResult;
            row.Cells[COL_PUB].Value = r.PublicResult;
            row.Cells[COL_TCP].Value = r.TcpResult;
            row.Cells[COL_VERDICT].Value = r.Verdict;
        }

        public override void OnActivated()
        {
            UpdateHint();
            if (string.IsNullOrEmpty(domainBox.Value.Trim()) && !running) FillFromHosts(false);
        }
    }
}
