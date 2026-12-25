// ============================================================
//  服务医生（ServiceMedic）—— 界面：服务体检 / 服务诊断 / 故障对照
//  诊断与修复逻辑在 ServiceCore.cs
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ServiceDoctor
{
    public class MainForm : Form
    {
        private const string PageTitle = "服务医生";
        private const string PageSub = "ServiceMedic   ·   服务启动失败诊断 / 一键修复 / 错误码对照";

        // 截图自检入口（--svcpage / --svcdiag，与 --assisttab / --logtab 同类，不影响正常使用）
        public static int StartPage;
        public static string StartDiag = "";

        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);

        private static readonly string[] NavText = { "服务体检", "服务诊断", "故障对照" };

        private Panel _content;
        private Label _status;
        private ProgressBar _bar;
        private NavItem[] _nav;
        private Panel[] _pages;
        private int _page = -1;

        // 体检页
        private ListView _lvSvc;
        private ComboBox _cbFilter;
        private Button _btnDiag;
        private List<SvcInfo> _all = new List<SvcInfo>();
        private volatile bool _scanning;

        // 诊断页
        private ComboBox _txtName;
        private ListView _lvDiag;
        private Label _lblDiag;
        private TextBox _txtDetail;
        private TextBox _log;
        private Button _btnFixAll;
        private DiagResult _last;

        public MainForm()
        {
            InitUi();
            Scan(false);
        }

        // ==================== 骨架 ====================

        private void InitUi()
        {
            Text = PageTitle;
            BackColor = Fusion.Pal.Bg;
            Font = FBody;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;

            BuildHeader();

            Panel bar = new Panel { Dock = DockStyle.Bottom, Height = 40, BackColor = Fusion.Pal.Card };
            bar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line)) e.Graphics.DrawLine(p, 0, 0, bar.Width, 0);
            };
            Controls.Add(bar);

            _status = new Label
            {
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(18, 0, 18, 0),
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Fusion.Pal.Card,
                Text = "就绪"
            };
            bar.Controls.Add(_status);

            Panel barPad = new Panel { Dock = DockStyle.Right, Width = 218, BackColor = Fusion.Pal.Card, Padding = new Padding(0, 14, 18, 14) };
            _bar = new ProgressBar { Dock = DockStyle.Fill, Style = ProgressBarStyle.Marquee, Visible = false };
            bar.Controls.Add(barPad);
            barPad.Controls.Add(_bar);

            Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Padding = new Padding(18, 0, 18, 12) };
            Controls.Add(body);
            body.BringToFront();

            Panel navHost = new Panel { Dock = DockStyle.Left, Width = 202, BackColor = Fusion.Pal.Bg };
            _content = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Padding = new Padding(10, 0, 0, 0) };
            body.Controls.Add(_content);
            body.Controls.Add(navHost);
            _content.BringToFront();

            BuildNav(navHost);

            _pages = new Panel[NavText.Length];
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i] = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Visible = false };
                _content.Controls.Add(_pages[i]);
            }
            BuildListPage(_pages[0]);
            BuildDiagPage(_pages[1]);
            BuildGuidePage(_pages[2]);

            ShowPage(StartPage < 0 || StartPage >= _pages.Length ? 0 : StartPage);
        }

        private void BuildHeader()
        {
            Panel header = new Panel { Dock = DockStyle.Top, Height = 74, BackColor = Fusion.Pal.Bg };
            Controls.Add(header);

            Label title = new Label
            {
                Text = PageTitle,
                AutoSize = true,
                Font = Fusion.Pal.FontUI(15F, FontStyle.Bold),
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                Location = new Point(22, 12)
            };
            header.Controls.Add(title);

            Label sub = new Label
            {
                Text = PageSub,
                AutoSize = true,
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(24, 44)
            };
            header.Controls.Add(sub);

            Label cap1 = new Label
            {
                Text = Fusion.Sys.IsAdmin ? "管理员权限" : "普通权限",
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = FSmall,
                ForeColor = Fusion.Sys.IsAdmin ? Fusion.Pal.Ok : Fusion.Pal.Warn,
                BackColor = Color.Transparent,
                Location = new Point(header.Width - 268, 28),
                Size = new Size(104, 20)
            };
            cap1.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(cap1);

            Label cap2 = new Label
            {
                Text = Environment.OSVersion.Version.Major + ".x · " + (Environment.Is64BitOperatingSystem ? "64 位" : "32 位"),
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleRight,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(header.Width - 168, 28),
                Size = new Size(150, 20)
            };
            cap2.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(cap2);
        }

        private void BuildNav(Panel host)
        {
            _nav = new NavItem[NavText.Length];
            int y = 8;
            for (int i = 0; i < NavText.Length; i++)
            {
                NavItem it = new NavItem(NavText[i], i);
                it.SetBounds(0, y, 186, 38);
                it.Click += delegate(object s, EventArgs e) { ShowPage(((NavItem)s).Index); };
                host.Controls.Add(it);
                _nav[i] = it;
                y += 42;
            }
        }

        private void ShowPage(int idx)
        {
            if (idx < 0 || idx >= _pages.Length) return;
            _page = idx;
            for (int i = 0; i < _pages.Length; i++) _pages[i].Visible = (i == idx);
            for (int i = 0; i < _nav.Length; i++) _nav[i].Active = (i == idx);
            if (idx == 0 && _all.Count == 0) Scan(false);
        }

        private Button Btn(string text, bool primary, int w)
        {
            Button b = new Button
            {
                Text = text,
                Width = w,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                Font = FBody,
                BackColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Card,
                ForeColor = primary ? Color.White : Fusion.Pal.Text
            };
            b.FlatAppearance.BorderColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Line;
            return b;
        }

        private ListView NewList(string[] cols, int[] widths)
        {
            ListView lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                MultiSelect = false,
                HideSelection = false,
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                Font = FBody,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                ShowItemToolTips = true
            };
            for (int i = 0; i < cols.Length; i++)
                lv.Columns.Add(cols[i], widths[i]);
            return lv;
        }

        // ==================== 页一：服务体检 ====================

        private void BuildListPage(Panel host)
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Fusion.Pal.Bg };
            Button bScan = Btn("重新扫描", true, 96);
            bScan.Location = new Point(0, 6);
            bScan.Click += delegate { Scan(true); };
            _btnDiag = Btn("诊断选中服务", false, 116);
            _btnDiag.Location = new Point(104, 6);
            _btnDiag.Enabled = false;
            _btnDiag.Click += delegate { DiagnoseSelected(); };
            Button bExp = Btn("导出报告", false, 96);
            bExp.Location = new Point(228, 6);
            bExp.Click += delegate { ExportReport(); };
            Button bMsc = Btn("服务管理器", false, 104);
            bMsc.Location = new Point(332, 6);
            bMsc.Click += delegate { OpenServicesMsc(); };

            _cbFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = FBody,
                Width = 178,
                Location = new Point(448, 10)
            };
            _cbFilter.Items.AddRange(new object[] { "全部服务", "异常（自动未运行）", "已禁用", "正在运行", "仅驱动程序" });
            _cbFilter.SelectedIndex = 1;
            _cbFilter.SelectedIndexChanged += delegate { FillList(); };

            top.Controls.Add(bScan);
            top.Controls.Add(_btnDiag);
            top.Controls.Add(bExp);
            top.Controls.Add(bMsc);
            top.Controls.Add(_cbFilter);

            host.Controls.Add(top);

            _lvSvc = NewList(new string[] { "服务名", "显示名", "状态", "启动类型", "登录身份", "类型", "依赖" },
                new int[] { 176, 240, 80, 100, 156, 110, 240 });
            _lvSvc.DoubleClick += delegate { DiagnoseSelected(); };
            _lvSvc.SelectedIndexChanged += delegate
            {
                _btnDiag.Enabled = _lvSvc.SelectedItems.Count > 0;
            };
            host.Controls.Add(_lvSvc);
            _lvSvc.BringToFront();
        }

        private void Scan(bool report)
        {
            if (_scanning) { if (report) _status.Text = "正在扫描，请稍候…"; return; }
            if (!report && _all.Count > 0) return;
            _scanning = true;
            if (report) _bar.Visible = true;
            _status.Text = "正在扫描本机服务与驱动…";
            Task.Factory.StartNew(delegate
            {
                List<SvcInfo> list = null;
                string err = null;
                try { list = SvcCore.Load(); }
                catch (Exception ex) { err = ex.Message; }
                Ui(delegate
                {
                    _scanning = false;
                    _bar.Visible = false;
                    if (err != null)
                    {
                        _status.Text = "扫描失败：" + err;
                        return;
                    }
                    _all = list;
                    FillList();
                    FillNameBox();
                    if (!string.IsNullOrEmpty(StartDiag))
                    {
                        string t = StartDiag;
                        StartDiag = "";
                        if (_txtName != null) _txtName.Text = t;
                        ShowPage(1);
                        RunDiagnose(t);
                    }
                });
            });
        }

        private void FillList()
        {
            if (_lvSvc == null) return;
            string f = _cbFilter != null && _cbFilter.SelectedIndex >= 0 ? Convert.ToString(_cbFilter.SelectedItem) : "全部服务";
            int shown = 0, abnormal = 0, off = 0, drivers = 0;
            _lvSvc.BeginUpdate();
            _lvSvc.Items.Clear();
            foreach (SvcInfo s in _all)
            {
                if (s.IsDriver) drivers++;
                if (s.StateRaw != "Running") off++;
                if (s.Abnormal) abnormal++;

                bool keep;
                if (f == "全部服务") keep = true;
                else if (f == "异常（自动未运行）") keep = s.Abnormal;
                else if (f == "已禁用") keep = s.StartRaw == 4;
                else if (f == "正在运行") keep = s.Running;
                else keep = s.IsDriver;
                if (!keep) continue;

                ListViewItem row = new ListViewItem(s.Name);
                row.SubItems.Add(s.Display);
                row.SubItems.Add(s.State);
                row.SubItems.Add(s.StartText);
                row.SubItems.Add(s.AccountText);
                row.SubItems.Add(s.TypeText);
                row.SubItems.Add(string.Join("、", s.Deps));
                row.Tag = s.Name;
                row.UseItemStyleForSubItems = false;
                row.SubItems[0].Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);

                Color stateColor = s.Running ? Fusion.Pal.Ok : (s.Abnormal || s.StartRaw == 4 ? Fusion.Pal.Danger : Fusion.Pal.Sub);
                row.SubItems[2].ForeColor = stateColor;
                if (s.StartRaw == 4) row.SubItems[3].ForeColor = Fusion.Pal.Danger;
                row.SubItems[4].ForeColor = Fusion.Pal.Sub;
                row.SubItems[5].ForeColor = Fusion.Pal.Sub;
                row.SubItems[6].ForeColor = Fusion.Pal.Sub;
                row.ToolTipText = s.Desc.Length > 0 ? s.Desc : (s.Display + "（" + s.Name + "）");
                _lvSvc.Items.Add(row);
                shown++;
            }
            _lvSvc.EndUpdate();

            string counts = "共 " + _all.Count + " 项（服务 " + (_all.Count - drivers) + " · 驱动 " + drivers +
                            "）｜ 运行中 " + (_all.Count - off) + " · 未运行 " + off + " · 异常 " + abnormal +
                            " ｜ 当前显示 " + shown;
            if (_all.Count == 0)
                _status.Text = "没有读到服务信息（注册表访问被拒绝？请用管理员身份运行）";
            else if (abnormal > 0)
                _status.Text = counts + "　—　选中异常服务后点「诊断选中服务」查看原因与修复方案";
            else
                _status.Text = counts + "　—　没有发现「自动启动但未运行」的服务";
        }

        private void FillNameBox()
        {
            if (_txtName == null) return;
            string keep = _txtName.Text;
            _txtName.BeginUpdate();
            _txtName.Items.Clear();
            foreach (SvcInfo s in _all)
                if (!s.IsDriver) _txtName.Items.Add(s.Name);
            _txtName.EndUpdate();
            if (keep.Length > 0) _txtName.Text = keep;
        }

        private void DiagnoseSelected()
        {
            if (_lvSvc.SelectedItems.Count == 0) return;
            string name = Convert.ToString(_lvSvc.SelectedItems[0].Tag);
            if (string.IsNullOrEmpty(name)) return;
            if (_txtName != null) _txtName.Text = name;
            ShowPage(1);
            RunDiagnose(name);
        }

        private void ExportReport()
        {
            if (_all.Count == 0) { Dlg("请先点「重新扫描」。", "提示"); return; }
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "文本文件|*.txt";
                d.FileName = "服务体检_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".txt";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("运维总管 OpsMaster · 服务医生 体检报告");
                sb.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("计算机：" + Environment.MachineName + "　系统：" + Environment.OSVersion.VersionString);
                sb.AppendLine("权限：" + (Fusion.Sys.IsAdmin ? "管理员" : "普通"));
                sb.AppendLine(new string('-', 96));
                sb.AppendLine(Pad("服务名", 30) + Pad("状态", 10) + Pad("启动", 12) + Pad("登录身份", 26) + "显示名");
                sb.AppendLine(new string('-', 96));
                foreach (SvcInfo s in _all)
                {
                    if (s.IsDriver) continue;
                    sb.AppendLine(Pad(s.Name, 30) + Pad(s.State, 10) + Pad(s.StartText, 12) + Pad(s.AccountText, 26) + s.Display);
                }
                if (_last != null)
                {
                    sb.AppendLine();
                    sb.AppendLine(new string('=', 96));
                    sb.AppendLine("诊断对象：" + _last.Name + "（" + _last.Display + "）");
                    sb.AppendLine(_last.Summary);
                    sb.AppendLine(new string('-', 96));
                    foreach (Finding f in _last.Items)
                        sb.AppendLine("[" + f.LevelText + "] " + f.Title + "\r\n    " + f.Detail.Replace("\r\n", "\r\n    ") +
                                      (string.IsNullOrEmpty(f.FixId) ? "" : "\r\n    可一键修复：" + f.FixText));
                }
                try
                {
                    File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true));
                    Dlg("报告已保存：\r\n" + d.FileName, "完成");
                    _status.Text = "报告已导出：" + d.FileName;
                }
                catch (Exception ex) { Dlg("保存失败：" + ex.Message, "出错"); }
            }
        }

        private static string Pad(string s, int n)
        {
            string t = s == null ? "" : s;
            int w = 0;
            foreach (char c in t) w += (c > 127 ? 2 : 1);
            if (w >= n) return t;
            return t + new string(' ', n - w);
        }

        // ==================== 页二：服务诊断 ====================

        private void BuildDiagPage(Panel host)
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Fusion.Pal.Bg };
            Label l1 = new Label
            {
                Text = "服务名",
                AutoSize = true,
                Font = FBody,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                Location = new Point(0, 12)
            };
            top.Controls.Add(l1);

            _txtName = new ComboBox
            {
                Location = new Point(60, 8),
                Width = 330,
                Font = FBody,
                DropDownStyle = ComboBoxStyle.DropDown
            };
            _txtName.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            _txtName.AutoCompleteSource = AutoCompleteSource.ListItems;
            top.Controls.Add(_txtName);

            Button bGo = Btn("开始诊断", true, 96);
            bGo.Location = new Point(400, 7);
            bGo.Click += delegate { RunDiagnose(_txtName.Text.Trim()); };
            top.Controls.Add(bGo);

            _btnFixAll = Btn("一键修复可修项", false, 128);
            _btnFixAll.Location = new Point(504, 7);
            _btnFixAll.Enabled = false;
            _btnFixAll.Click += delegate { FixAll(); };
            top.Controls.Add(_btnFixAll);

            Button bCopy = Btn("复制报告", false, 96);
            bCopy.Location = new Point(640, 7);
            bCopy.Click += delegate { CopyReport(); };
            top.Controls.Add(bCopy);

            Button bMsc = Btn("服务管理器", false, 104);
            bMsc.Location = new Point(744, 7);
            bMsc.Click += delegate { OpenServicesMsc(); };
            top.Controls.Add(bMsc);

            _lblDiag = new Label
            {
                AutoSize = false,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft,
                Location = new Point(2, 48),
                Size = new Size(host.Width - 20, 26),
                Text = "选择上面的服务后点「开始诊断」，也可以直接输入服务名（如 LanmanServer、Spooler、wuauserv）。"
            };
            _lblDiag.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            top.Controls.Add(_lblDiag);
            host.Controls.Add(top);

            // 选中行的完整说明（事件日志、依赖链这类内容较长，单独给一块可读区域）
            Panel detail = new Panel { Dock = DockStyle.Bottom, Height = 116, BackColor = Fusion.Pal.Bg, Padding = new Padding(0, 2, 0, 6) };
            host.Controls.Add(detail);
            _txtDetail = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                BorderStyle = BorderStyle.None,
                Font = FBody
            };
            Panel detailBox = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 6, 10, 6), BackColor = Fusion.Pal.Card };
            detailBox.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line)) e.Graphics.DrawRectangle(p, 0, 0, detailBox.Width - 1, detailBox.Height - 1);
            };
            detailBox.Controls.Add(_txtDetail);
            Label detailTip = new Label
            {
                Text = "详情（点选上方某一行，完整说明显示在这里）",
                Dock = DockStyle.Top,
                Height = 20,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Fusion.Pal.Bg,
                TextAlign = ContentAlignment.MiddleLeft
            };
            detail.Controls.Add(detailTip);
            detail.Controls.Add(detailBox);
            detailBox.BringToFront();

            Panel foot = new Panel { Dock = DockStyle.Bottom, Height = 132, BackColor = Fusion.Pal.Bg, Padding = new Padding(0, 6, 0, 0) };
            host.Controls.Add(foot);
            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = false,
                BackColor = Fusion.Pal.Dark,
                ForeColor = Fusion.Pal.DarkText,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9F)
            };
            Label logTip = new Label
            {
                Text = "修复过程",
                Dock = DockStyle.Top,
                Height = 20,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Fusion.Pal.Bg,
                TextAlign = ContentAlignment.MiddleLeft
            };
            foot.Controls.Add(logTip);
            foot.Controls.Add(_log);
            _log.BringToFront();

            _lvDiag = NewList(new string[] { "级别", "检查项", "诊断说明", "修复" },
                new int[] { 62, 220, 700, 132 });
            _lvDiag.DoubleClick += delegate { FixOne(); };
            _lvDiag.SelectedIndexChanged += delegate { ShowDiagDetail(); };
            _lvDiag.Resize += delegate
            {
                if (_lvDiag.Columns.Count < 4) return;
                int w = _lvDiag.ClientSize.Width - _lvDiag.Columns[0].Width - _lvDiag.Columns[1].Width -
                        _lvDiag.Columns[3].Width - 26;
                _lvDiag.Columns[2].Width = Math.Max(260, w);
            };
            host.Controls.Add(_lvDiag);
            _lvDiag.BringToFront();

            Shown += delegate
            {
                _log.BackColor = Fusion.Pal.Dark;
                _log.ForeColor = Fusion.Pal.DarkText;
                _txtDetail.BackColor = Fusion.Pal.Card;
                _txtDetail.ForeColor = Fusion.Pal.Text;
            };
        }

        private void ShowDiagDetail()
        {
            if (_txtDetail == null) return;
            if (_lvDiag.SelectedItems.Count == 0) { _txtDetail.Text = ""; return; }
            Finding f = _lvDiag.SelectedItems[0].Tag as Finding;
            if (f == null) { _txtDetail.Text = ""; return; }
            _txtDetail.Text = "【" + f.LevelText + "】" + f.Title + "\r\n" + f.Detail +
                              (string.IsNullOrEmpty(f.FixId) ? "\r\n（该项没有可自动执行的修复动作，按上面说明手动处理）"
                                                              : "\r\n可一键修复：" + f.FixText + "（双击本行或点上方按钮执行）");
            _txtDetail.SelectionStart = 0;
            _txtDetail.ScrollToCaret();
        }

        private void RunDiagnose(string name)
        {
            if (string.IsNullOrEmpty(name)) { Dlg("请先选择或输入服务名。", "提示"); return; }
            _status.Text = "正在诊断 " + name + " …";
            _bar.Visible = true;
            _btnFixAll.Enabled = false;
            _lvDiag.Items.Clear();
            AppendLog("=== " + DateTime.Now.ToString("HH:mm:ss") + " 开始诊断 " + name + " ===");
            Task.Factory.StartNew(delegate
            {
                DiagResult r = null;
                string err = null;
                try { r = SvcCore.Diagnose(_all, name); }
                catch (Exception ex) { err = ex.Message; }
                Ui(delegate
                {
                    _bar.Visible = false;
                    if (err != null)
                    {
                        _status.Text = "诊断失败：" + err;
                        AppendLog("诊断失败：" + err);
                        return;
                    }
                    ApplyDiag(r);
                });
            });
        }

        private void ApplyDiag(DiagResult r)
        {
            _last = r;
            _lvDiag.BeginUpdate();
            _lvDiag.Items.Clear();
            foreach (Finding f in r.Items)
            {
                ListViewItem row = new ListViewItem(f.LevelText);
                row.SubItems.Add(f.Title);
                row.SubItems.Add(f.Detail.Replace("\r\n", "；"));
                row.SubItems.Add(f.FixText);
                row.Tag = f;
                row.UseItemStyleForSubItems = false;
                Color c = f.Level == 0 ? Fusion.Pal.Ok : (f.Level == 1 ? Fusion.Pal.Info : (f.Level == 2 ? Fusion.Pal.Warn : Fusion.Pal.Danger));
                row.SubItems[0].ForeColor = c;
                row.SubItems[0].Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);
                row.SubItems[1].Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);
                row.SubItems[2].ForeColor = Fusion.Pal.Sub;
                row.SubItems[3].ForeColor = string.IsNullOrEmpty(f.FixId) ? Fusion.Pal.Sub : Fusion.Pal.PrimaryDeep;
                row.ToolTipText = f.Detail;
                _lvDiag.Items.Add(row);
            }
            _lvDiag.EndUpdate();

            if (_lvDiag.Items.Count > 0)
            {
                _lvDiag.Items[0].Selected = true;
                _lvDiag.Items[0].Focused = true;
            }
            ShowDiagDetail();

            _lblDiag.Text = "诊断对象：" + r.Name + "（" + r.Display + "）　" + r.Summary;
            _lblDiag.ForeColor = r.Errors > 0 ? Fusion.Pal.Danger : (r.Warns > 0 ? Fusion.Pal.Warn : Fusion.Pal.Ok);
            _btnFixAll.Enabled = HasFixable();
            _status.Text = r.Errors > 0
                ? ("诊断完成：发现 " + r.Errors + " 项错误，可点「一键修复可修项」或双击某一行单独修复")
                : (r.Warns > 0 ? "诊断完成：有警告项，可逐条处理" : "诊断完成：未发现会阻止启动的问题");
            AppendLog("诊断完成：" + r.Summary);
            try { Fusion.OpsAudit.Write("服务医生", "服务诊断", r.Name, r.Errors == 0, r.Summary); }
            catch { }
        }

        private bool HasFixable()
        {
            if (_last == null) return false;
            foreach (Finding f in _last.Items)
                if (!string.IsNullOrEmpty(f.FixId)) return true;
            return false;
        }

        private void FixOne()
        {
            if (_lvDiag.SelectedItems.Count == 0) return;
            Finding f = _lvDiag.SelectedItems[0].Tag as Finding;
            if (f == null || string.IsNullOrEmpty(f.FixId))
            {
                Dlg("这一项没有可自动执行的修复动作，请按「诊断说明」手动处理。", "提示");
                return;
            }
            if (f.Danger)
            {
                DialogResult r = Dlg2("「" + f.FixText + "」会修改系统服务配置：\r\n\r\n" + f.Detail +
                                      "\r\n\r\n确认继续吗？");
                if (r != DialogResult.Yes) return;
            }
            RunFix(f.FixId, f.Title);
        }

        private void FixAll()
        {
            if (_last == null) { Dlg("请先诊断。", "提示"); return; }
            List<Finding> picks = new List<Finding>();
            foreach (Finding f in _last.Items)
                if (!string.IsNullOrEmpty(f.FixId)) picks.Add(f);
            if (picks.Count == 0) { Dlg("本次诊断没有可自动执行的修复项。", "提示"); return; }

            StringBuilder sb = new StringBuilder();
            bool danger = false;
            foreach (Finding f in picks)
            {
                sb.Append("· ").Append(f.FixText).Append("（").Append(f.Title).Append("）\r\n");
                if (f.Danger) danger = true;
            }
            DialogResult r2 = Dlg2("将按顺序执行以下修复：\r\n\r\n" + sb +
                                   (danger ? "\r\n其中包含会修改服务/驱动启动类型或登录身份的动作，请确认含义后再继续。" : "") +
                                   "\r\n确定继续吗？");
            if (r2 != DialogResult.Yes) return;

            RunFixList(picks);
        }

        private void RunFix(string fixId, string title)
        {
            List<Finding> one = new List<Finding>();
            Finding f = new Finding();
            f.FixId = fixId;
            f.Title = title;
            one.Add(f);
            RunFixList(one);
        }

        private void RunFixList(List<Finding> picks)
        {
            if (_last == null) return;
            string name = _last.Name;
            Task.Factory.StartNew(delegate
            {
                bool allOk = true;
                foreach (Finding f in picks)
                {
                    Finding cur = f;
                    Ui(delegate { AppendLog("\r\n—— " + cur.FixText + " ——"); });
                    bool ok = false;
                    try
                    {
                        ok = SvcCore.Apply(_all, name, cur.FixId, delegate(string line)
                        {
                            Ui(delegate { AppendLog(line); });
                        });
                    }
                    catch (Exception ex)
                    {
                        Ui(delegate { AppendLog("执行出错：" + ex.GetType().Name + " " + ex.Message); });
                    }
                    if (!ok) allOk = false;
                    try { Fusion.OpsAudit.Write("服务医生", cur.FixText, name, ok, ok ? "已执行" : "未成功"); }
                    catch { }
                }
                Ui(delegate
                {
                    _status.Text = allOk ? "修复完成，正在复诊…" : "部分修复未成功，正在复诊并保留失败原因…";
                    RescanThenDiagnose(name);
                });
            });
        }

        /// <summary>修复后重新扫描服务列表，再对同一服务复诊（避免用到旧的运行状态）</summary>
        private void RescanThenDiagnose(string name)
        {
            if (_scanning) return;
            _scanning = true;
            _bar.Visible = true;
            Task.Factory.StartNew(delegate
            {
                List<SvcInfo> list = null;
                string err = null;
                try { list = SvcCore.Load(); }
                catch (Exception ex) { err = ex.Message; }
                Ui(delegate
                {
                    _scanning = false;
                    _bar.Visible = false;
                    if (err != null)
                    {
                        _status.Text = "重新扫描失败：" + err;
                        return;
                    }
                    _all = list;
                    FillList();
                    FillNameBox();
                    if (!string.IsNullOrEmpty(name))
                    {
                        if (_txtName != null) _txtName.Text = name;
                        RunDiagnose(name);
                    }
                });
            });
        }

        private void CopyReport()
        {
            if (_last == null) { Dlg("请先诊断。", "提示"); return; }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("【服务医生】" + _last.Name + "（" + _last.Display + "）");
            sb.AppendLine(_last.Summary);
            sb.AppendLine(new string('-', 60));
            foreach (Finding f in _last.Items)
                sb.AppendLine("[" + f.LevelText + "] " + f.Title + "\r\n   " + f.Detail.Replace("\r\n", "\r\n   "));
            try
            {
                Clipboard.SetText(sb.ToString());
                _status.Text = "诊断报告已复制到剪贴板";
            }
            catch (Exception ex) { Dlg("复制失败：" + ex.Message, "出错"); }
        }

        // ==================== 页三：故障对照 ====================

        private void BuildGuidePage(Panel host)
        {
            Label tip = new Label
            {
                Dock = DockStyle.Top,
                Height = 46,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Fusion.Pal.Card,
                Padding = new Padding(12, 6, 12, 6),
                Text = "服务起不来时先看错误码：错误码来自「服务」窗口的提示、事件查看器，或本模块诊断结果里的事件日志。"
            };
            host.Controls.Add(tip);

            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 208, BackColor = Fusion.Pal.Bg, Padding = new Padding(0, 8, 0, 0) };
            host.Controls.Add(bottom);

            Label t2 = new Label
            {
                Dock = DockStyle.Top,
                Height = 24,
                Text = "专章：Server 服务（共享）起不来 / 共享访问不了  6 步排查",
                Font = Fusion.Pal.FontUI(9.5F, FontStyle.Bold),
                ForeColor = Fusion.Pal.Text,
                BackColor = Fusion.Pal.Bg,
                TextAlign = ContentAlignment.MiddleLeft
            };
            bottom.Controls.Add(t2);

            ListView lv2 = NewList(new string[] { "步骤", "做法" }, new int[] { 110, 900 });
            lv2.Dock = DockStyle.Fill;
            foreach (string[] row in SvcCore.ServerSteps)
            {
                ListViewItem it = new ListViewItem(row[0]);
                it.SubItems.Add(row[1]);
                it.UseItemStyleForSubItems = false;
                it.SubItems[0].Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);
                it.SubItems[0].ForeColor = Fusion.Pal.PrimaryDeep;
                it.SubItems[1].ForeColor = Fusion.Pal.Sub;
                it.ToolTipText = row[0] + "：" + row[1];
                lv2.Items.Add(it);
            }
            lv2.Resize += delegate
            {
                if (lv2.Columns.Count < 2) return;
                lv2.Columns[1].Width = Math.Max(300, lv2.ClientSize.Width - lv2.Columns[0].Width - 26);
            };
            bottom.Controls.Add(lv2);
            lv2.BringToFront();

            ListView lv = NewList(new string[] { "错误码 / 现象", "说明", "常见原因", "处理办法" },
                new int[] { 150, 300, 380, 420 });
            lv.Resize += delegate
            {
                if (lv.Columns.Count < 4) return;
                int w = lv.ClientSize.Width - lv.Columns[0].Width - lv.Columns[1].Width - 26;
                lv.Columns[2].Width = Math.Max(160, (int)(w * 0.46));
                lv.Columns[3].Width = Math.Max(180, (int)(w * 0.54));
            };
            foreach (string[] row in SvcCore.GuideRows)
            {
                ListViewItem it = new ListViewItem(row[0]);
                it.SubItems.Add(row[1]);
                it.SubItems.Add(row[2]);
                it.SubItems.Add(row[3]);
                it.UseItemStyleForSubItems = false;
                it.SubItems[0].Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);
                it.SubItems[0].ForeColor = Fusion.Pal.Danger;
                it.SubItems[1].ForeColor = Fusion.Pal.Text;
                it.SubItems[2].ForeColor = Fusion.Pal.Sub;
                it.SubItems[3].ForeColor = Fusion.Pal.Sub;
                it.ToolTipText = row[0] + "\r\n说明：" + row[1] + "\r\n原因：" + row[2] + "\r\n处理：" + row[3];
                lv.Items.Add(it);
            }
            host.Controls.Add(lv);
            lv.BringToFront();
        }

        // ==================== 公共 ====================

        private void OpenServicesMsc()
        {
            try { Process.Start("services.msc"); }
            catch (Exception ex) { Dlg("打不开服务管理器：" + ex.Message, "出错"); }
        }

        private void Ui(MethodInvoker a)
        {
            try { if (!IsDisposed) BeginInvoke(a); }
            catch { }
        }

        private void AppendLog(string s)
        {
            if (_log == null || string.IsNullOrEmpty(s)) return;
            string line = s.Replace("\r\n", "\n").TrimEnd('\n');
            _log.AppendText(line + "\r\n");
            if (_log.TextLength > 200000) _log.Text = _log.Text.Substring(_log.TextLength - 150000);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        private void Dlg(string text, string title)
        {
            Fusion.Dlg.Show(this, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private DialogResult Dlg2(string text)
        {
            return Fusion.Dlg.Show(this, text, "请确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        }
    }

    // ==================== 左侧子导航 ====================

    internal class NavItem : Control
    {
        public int Index;
        private bool _hover;
        private bool _active;

        public bool Active
        {
            get { return _active; }
            set { _active = value; Invalidate(); }
        }

        public NavItem(string text, int index)
        {
            Text = text;
            Index = index;
            Font = Fusion.Pal.FontUI(9.5F, FontStyle.Regular);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color bg = _active ? Fusion.Pal.Sel : (_hover ? Fusion.Pal.Hover : Fusion.Pal.Bg);
            using (GraphicsPath gp = Fusion.Gfx.Round(r, 8))
            using (SolidBrush b = new SolidBrush(bg))
                g.FillPath(b, gp);
            if (_active)
            {
                using (SolidBrush b = new SolidBrush(Fusion.Pal.Primary))
                    g.FillRectangle(b, new Rectangle(0, 10, 3, Height - 21));
            }
            using (SolidBrush b = new SolidBrush(_active ? Fusion.Pal.Text : Fusion.Pal.Sub))
            {
                StringFormat sf = new StringFormat();
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(Text, Font, b, new RectangleF(16, 0, Width - 24, Height), sf);
            }
        }
    }
}
