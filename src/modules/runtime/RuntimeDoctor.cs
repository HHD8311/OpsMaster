// ============================================================
//  运行库医生（RuntimeMedic）—— v8.1 新增模块；v8.2 增加「诊断出问题 → 修复方案 → 一键修复」
//  · 运行库体检：.NET / VC++ / DirectX / MSXML / WebView2 / 通用 DLL / COM 组件
//  · 一键修复：重新注册系统组件、.NET 缓存重建、启用 .NET 3.5、DISM、SFC、PATH 修复
//  · 缺失依赖诊断：解析 exe/dll 的 PE 导入表，逐个核对依赖能否找到，并给出该装哪个运行库
//  · 故障与下载：常见报错（0xc000007b / 找不到 xxx.dll 等）对照处理 + 官方下载入口
//  编译器为 .NET Framework 4.0 自带 csc（C# 5），不要用 C# 6+ 语法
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
using Microsoft.Win32;

namespace RuntimeDoctor
{
    public class MainForm : Form
    {
        private const string PageTitle = "运行库医生";
        private const string PageSub = "RuntimeMedic   ·   运行库体检 / DLL 缺失诊断 / 一键修复";

        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);

        private static readonly string[] NavText = { "运行库体检", "一键修复", "缺失依赖诊断", "故障与下载" };

        private Panel _content;
        private Label _status;
        private ProgressBar _bar;
        private NavItem[] _nav;
        private Panel[] _pages;
        private int _page = -1;

        // 体检页
        private ListView _lvRt;
        private Label _lblSum;
        private List<RtItem> _items = new List<RtItem>();

        // 修复页
        private CheckedListBox _chk;
        private TextBox _log;
        private Button _btnRun;
        private volatile bool _busy;
        private volatile bool _cancel;

        // 依赖诊断页
        private TextBox _txtFile;
        private ListView _lvDep;
        private Label _lblDep;
        private Panel _planPanel;
        private ListBox _lstPlan;
        private Label _planHint;
        private Button _btnPlanFix;
        private Button _btnPlanOpen;
        private List<PlanStep> _depPlan;

        // 体检页的修复方案入口
        private Button _btnCheckPlan;

        public MainForm()
        {
            InitUi();
            ScanRuntime(false);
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
            BuildCheckPage(_pages[0]);
            BuildRepairPage(_pages[1]);
            BuildDependPage(_pages[2]);
            BuildGuidePage(_pages[3]);

            ShowPage(0);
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

            Cap b1 = new Cap(Fusion.Sys.IsAdmin ? "管理员权限" : "普通权限",
                Fusion.Sys.IsAdmin ? Fusion.Pal.Ok : Fusion.Pal.Warn);
            b1.SetBounds(header.Width - 262, 24, 104, 26);
            b1.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(b1);

            Cap b2 = new Cap(Environment.OSVersion.Version.Major + ".x · " + (Environment.Is64BitOperatingSystem ? "64 位" : "32 位"), Fusion.Pal.Sub);
            b2.SetBounds(header.Width - 150, 24, 132, 26);
            b2.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(b2);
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
            if (idx == 0 && _items.Count == 0) ScanRuntime(false);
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

        // ==================== 页一：运行库体检 ====================

        private void BuildCheckPage(Panel host)
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Fusion.Pal.Bg };
            Button bScan = Btn("重新体检", true, 96);
            bScan.Location = new Point(0, 4);
            bScan.Click += delegate { ScanRuntime(true); };
            Button bExp = Btn("导出报告", false, 96);
            bExp.Location = new Point(104, 4);
            bExp.Click += delegate { ExportReport(); };
            _btnCheckPlan = Btn("修复方案", false, 96);
            _btnCheckPlan.Location = new Point(208, 4);
            _btnCheckPlan.Enabled = false;
            _btnCheckPlan.Click += delegate { OpenCheckPlan(); };
            _lblSum = new Label
            {
                AutoSize = true,
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(318, 11),
                Text = "尚未体检"
            };
            top.Controls.Add(bScan);
            top.Controls.Add(bExp);
            top.Controls.Add(_btnCheckPlan);
            top.Controls.Add(_lblSum);
            host.Controls.Add(top);

            _lvRt = NewList(new string[] { "组件 / 运行库", "版本或路径", "状态", "说明" },
                new int[] { 260, 340, 80, 420 });
            host.Controls.Add(_lvRt);
            _lvRt.BringToFront();
        }

        private ListView NewList(string[] cols, int[] widths)
        {
            ListView lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = false,
                MultiSelect = true,
                HideSelection = false,
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                Font = FBody,
                HeaderStyle = ColumnHeaderStyle.Nonclickable
            };
            for (int i = 0; i < cols.Length; i++)
                lv.Columns.Add(cols[i], widths[i]);
            lv.Resize += delegate
            {
                if (lv.Columns.Count < 4) return;
                int w = lv.ClientSize.Width - lv.Columns[0].Width - lv.Columns[2].Width - 24;
                lv.Columns[1].Width = Math.Max(160, (int)(w * 0.46));
                lv.Columns[3].Width = Math.Max(180, (int)(w * 0.54));
            };
            return lv;
        }

        private void ScanRuntime(bool report)
        {
            if (!report && _items.Count > 0) return;
            _status.Text = "正在检查本机运行库…";
            Task.Factory.StartNew(delegate
            {
                List<RtItem> list = RtProbe.Scan();
                try
                {
                    BeginInvoke((MethodInvoker)delegate { ApplyRuntime(list); });
                }
                catch { }
            });
        }

        private void ApplyRuntime(List<RtItem> list)
        {
            if (IsDisposed) return;
            _items = list ?? new List<RtItem>();
            _lvRt.BeginUpdate();
            _lvRt.Items.Clear();
            int ok = 0, warn = 0, bad = 0;
            foreach (RtItem it in _items)
            {
                ListViewItem row = new ListViewItem(it.Name);
                row.SubItems.Add(it.Version);
                row.SubItems.Add(it.Status);
                row.SubItems.Add(it.Note);
                row.UseItemStyleForSubItems = false;
                Color c = it.Level == 0 ? Fusion.Pal.Ok : (it.Level == 1 ? Fusion.Pal.Warn : Fusion.Pal.Danger);
                row.SubItems[2].ForeColor = c;
                row.SubItems[2].Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);
                row.SubItems[3].ForeColor = Fusion.Pal.Sub;
                if (it.Level == 0) ok++;
                else if (it.Level == 1) warn++;
                else bad++;
                _lvRt.Items.Add(row);
            }
            _lvRt.EndUpdate();
            _lblSum.Text = "共 " + _items.Count + " 项：正常 " + ok + " · 注意 " + warn + " · 缺失 " + bad;
            _lblSum.ForeColor = bad > 0 ? Fusion.Pal.Danger : (warn > 0 ? Fusion.Pal.Warn : Fusion.Pal.Ok);
            if (_btnCheckPlan != null) _btnCheckPlan.Enabled = (bad + warn) > 0;
            _status.Text = bad > 0 ? ("体检完成，有 " + bad + " 项缺失，点「修复方案」可一键处理") :
                                     (warn > 0 ? "体检完成，运行库基本齐全（有 " + warn + " 项需注意），点「修复方案」可处理" : "体检完成，运行库齐全");
        }

        /// <summary>体检页入口：按体检结果生成修复方案并弹出对话框</summary>
        private void OpenCheckPlan()
        {
            if (_items.Count == 0) { Dlg("请先点「重新体检」", "提示"); return; }
            List<PlanStep> plan = RtPlan.FromItems(_items);
            if (plan.Count == 0)
            {
                Dlg("本次体检没有需要修复的项（全部正常）。", "提示");
                return;
            }
            ShowPlan("体检结果 · 修复方案",
                "已根据体检结果自动生成修复方案，确认后点「一键修复」；带【手动】标记的项需到官方页面下载安装。",
                plan, delegate { ScanRuntime(true); });
        }

        /// <summary>打开修复方案对话框（v10.9：非模态，修复在跑时也能切到其他模块）</summary>
        private void ShowPlan(string title, string sub, List<PlanStep> plan, Action after)
        {
            if (RtFixDialog.Current != null && !RtFixDialog.Current.IsDisposed)
            {
                RtFixDialog.Current.Activate();
                return;
            }
            RtFixDialog d = new RtFixDialog(title, sub, plan, after);
            Form top = FindForm();
            if (top != null && !top.IsDisposed) d.Show(top); else d.Show();
        }

        private void ExportReport()
        {
            if (_items.Count == 0) { Dlg("请先点「重新体检」", "提示"); return; }
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "文本文件|*.txt";
                d.FileName = "运行库体检_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".txt";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("运维总管 OpsMaster · 运行库医生 体检报告");
                sb.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("计算机：" + Environment.MachineName + "　系统：" + Environment.OSVersion.VersionString);
                sb.AppendLine(new string('-', 78));
                foreach (RtItem it in _items)
                    sb.AppendLine(Pad(it.Name, 30) + " | " + Pad(it.Status, 4) + " | " + it.Version + " | " + it.Note);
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

        // ==================== 页二：一键修复 ====================

        private void BuildRepairPage(Panel host)
        {
            Label hint = new Label
            {
                Dock = DockStyle.Top,
                Height = 52,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Fusion.Pal.Card,
                Padding = new Padding(12, 8, 12, 8),
                Text = "勾选要执行的修复项后点「开始修复」。系统级修复需要管理员权限（程序会自动请求提权）；" +
                       "SFC / DISM 耗时较长，期间可以继续用其它模块，日志会实时刷新。"
            };
            host.Controls.Add(hint);

            Panel foot = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Fusion.Pal.Bg };
            _btnRun = Btn("开始修复", true, 110);
            _btnRun.Location = new Point(0, 8);
            _btnRun.Click += delegate { RunRepairs(); };
            Button bCancel = Btn("停止", false, 88);
            bCancel.Location = new Point(120, 8);
            bCancel.Click += delegate { _cancel = true; _status.Text = "正在停止…"; };
            Button bClear = Btn("清空日志", false, 96);
            bClear.Location = new Point(218, 8);
            bClear.Click += delegate { _log.Clear(); };
            foot.Controls.Add(_btnRun);
            foot.Controls.Add(bCancel);
            foot.Controls.Add(bClear);
            host.Controls.Add(foot);

            Panel mid = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Padding = new Padding(0, 0, 0, 8) };
            host.Controls.Add(mid);
            mid.BringToFront();

            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                BackColor = Fusion.Pal.Dark,
                ForeColor = Fusion.Pal.DarkText,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9F)
            };
            mid.Controls.Add(_log);

            Panel listHost = new Panel { Dock = DockStyle.Top, Height = 176, BackColor = Fusion.Pal.Card, Padding = new Padding(12, 6, 12, 6) };
            mid.Controls.Add(listHost);
            _chk = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                CheckOnClick = true,
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                Font = FBody,
                IntegralHeight = false
            };
            foreach (RepairTask t in RepairTask.All)
            {
                _chk.Items.Add(t, t.DefaultOn);
            }
            listHost.Controls.Add(_chk);

            // 只读 TextBox 在句柄创建后会回退成系统配色，这里在窗口显示后再上色一次
            Shown += delegate
            {
                _log.BackColor = Fusion.Pal.Dark;
                _log.ForeColor = Fusion.Pal.DarkText;
            };
        }

        private void RunRepairs()
        {
            if (_busy) { Dlg("修复正在执行，请等当前任务结束。", "提示"); return; }
            List<RepairTask> pick = new List<RepairTask>();
            foreach (object o in _chk.CheckedItems) pick.Add((RepairTask)o);
            if (pick.Count == 0) { Dlg("请先勾选要执行的修复项。", "提示"); return; }

            if (!Fusion.Sys.IsAdmin)
            {
                if (Dlg2("这些修复需要管理员权限，是否以管理员身份重新启动「运维总管」后再执行？\r\n\r\n选「否」将直接尝试（可能因权限不足失败）。") == DialogResult.Yes)
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                        psi.UseShellExecute = true;
                        psi.Verb = "runas";
                        Process.Start(psi);
                        Application.Exit();
                    }
                    catch (Exception ex) { Dlg("无法提权：" + ex.Message, "出错"); }
                    return;
                }
            }

            _busy = true;
            _cancel = false;
            _btnRun.Enabled = false;
            _bar.Visible = true;
            AppendLog("=== " + DateTime.Now.ToString("HH:mm:ss") + " 开始执行 " + pick.Count + " 项修复 ===");

            Task.Factory.StartNew(delegate
            {
                foreach (RepairTask t in pick)
                {
                    if (_cancel) { Ui(delegate { AppendLog("已停止。"); }); break; }
                    Ui(delegate { AppendLog("\r\n—— " + t.Name + " ——"); });
                    Ui(delegate { _status.Text = "正在执行：" + t.Name; });
                    bool ok = false;
                    try { ok = t.Run(delegate(string line) { Ui(delegate { AppendLog(line); }); }); }
                    catch (Exception ex) { Ui(delegate { AppendLog("执行出错：" + ex.GetType().Name + " " + ex.Message); }); }
                    try { Fusion.OpsAudit.Write("运行库医生", t.Name, "本机", ok, ok ? "已完成" : "未完全成功"); }
                    catch { }
                    Ui(delegate { AppendLog(ok ? "→ 完成" : "→ 未完全成功，见上方输出"); });
                }
                Ui(delegate
                {
                    _busy = false;
                    _btnRun.Enabled = true;
                    _bar.Visible = false;
                    _status.Text = "修复任务结束，可回到「运行库体检」复查";
                    ScanRuntime(true);
                });
            });
        }

        private void Ui(MethodInvoker a)
        {
            try { if (!IsDisposed) BeginInvoke(a); } catch { }
        }

        private void AppendLog(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            string line = s.Replace("\r\n", "\n").TrimEnd('\n');
            _log.AppendText(line + "\r\n");
            if (_log.TextLength > 400000) _log.Text = _log.Text.Substring(_log.TextLength - 300000);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        // ==================== 页三：缺失依赖诊断 ====================

        private void BuildDependPage(Panel host)
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Fusion.Pal.Bg };
            Label l1 = new Label { Text = "程序文件", AutoSize = true, ForeColor = Fusion.Pal.Text, BackColor = Color.Transparent, Location = new Point(0, 8) };
            _txtFile = new TextBox { Location = new Point(72, 5), Width = 520, BorderStyle = BorderStyle.FixedSingle };
            Button bPick = Btn("选择 exe / dll", false, 116);
            bPick.Location = new Point(600, 4);
            bPick.Click += delegate { PickFile(); };
            Button bGo = Btn("开始检测", true, 96);
            bGo.Location = new Point(722, 4);
            bGo.Click += delegate { ScanDepends(); };
            Label l2 = new Label
            {
                Text = "直接解析文件头里的导入表，逐个核对依赖是否真实存在；能看出缺的是 VC++ 运行库、.NET 还是 DirectX 组件。",
                AutoSize = true,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(0, 44)
            };
            top.Controls.Add(l1);
            top.Controls.Add(_txtFile);
            top.Controls.Add(bPick);
            top.Controls.Add(bGo);
            top.Controls.Add(l2);
            host.Controls.Add(top);

            Panel foot = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = Fusion.Pal.Card };
            _lblDep = new Label
            {
                Dock = DockStyle.Fill,
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 12, 0),
                Text = "选择文件后点「开始检测」"
            };
            foot.Controls.Add(_lblDep);
            host.Controls.Add(foot);

            // ── 修复方案（检测到缺失项后自动出现） ──
            _planPanel = new Panel { Dock = DockStyle.Bottom, Height = 226, BackColor = Fusion.Pal.Card, Visible = false, Padding = new Padding(14, 10, 14, 10) };
            Label pt = new Label
            {
                Text = "修复方案（根据缺失依赖自动生成）",
                AutoSize = true,
                Font = Fusion.Pal.FontUI(9.5F, FontStyle.Bold),
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                Location = new Point(0, 6)
            };
            _planHint = new Label
            {
                AutoSize = true,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(0, 30),
                Text = ""
            };
            _lstPlan = new ListBox
            {
                Location = new Point(0, 56),
                Size = new Size(240, 152),
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                Font = FBody,
                IntegralHeight = false,
                HorizontalScrollbar = true
            };
            _btnPlanFix = Btn("一键修复", true, 104);
            _btnPlanFix.SetBounds(_planPanel.Width - 118, 56, 104, 32);
            _btnPlanFix.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnPlanFix.Click += delegate { OpenDepPlan(true); };
            _btnPlanOpen = Btn("打开下载页", false, 104);
            _btnPlanOpen.SetBounds(_planPanel.Width - 118, 98, 104, 30);
            _btnPlanOpen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnPlanOpen.Visible = false;
            _btnPlanOpen.Click += delegate { OpenManualPages(_depPlan); };
            _planPanel.Resize += delegate
            {
                if (_lstPlan == null) return;
                _lstPlan.Width = Math.Max(220, _planPanel.ClientSize.Width - 152);
            };
            _planPanel.Controls.Add(pt);
            _planPanel.Controls.Add(_planHint);
            _planPanel.Controls.Add(_lstPlan);
            _planPanel.Controls.Add(_btnPlanFix);
            _planPanel.Controls.Add(_btnPlanOpen);
            host.Controls.Add(_planPanel);

            _lvDep = NewList(new string[] { "依赖 DLL", "状态", "实际位置", "建议运行库" }, new int[] { 250, 90, 420, 300 });
            host.Controls.Add(_lvDep);
            _lvDep.BringToFront();
        }

        /// <summary>依赖诊断页：把当前方案显示到方案面板</summary>
        private void RefreshDepPlan()
        {
            if (_planPanel == null) return;
            bool has = _depPlan != null && _depPlan.Count > 0;
            _planPanel.Visible = has;
            _lstPlan.Items.Clear();
            if (!has) return;
            int auto = 0, manual = 0;
            foreach (PlanStep s in _depPlan)
            {
                _lstPlan.Items.Add(s.Display);
                if (s.Manual) manual++; else auto++;
            }
            _lstPlan.Width = Math.Max(220, _planPanel.ClientSize.Width - 152);
            _planHint.Text = "共 " + _depPlan.Count + " 项方案：可自动执行 " + auto + " 项" +
                             (manual > 0 ? "，需手动下载安装 " + manual + " 项" : "") +
                             "。自动项会依次下载官方安装包并静默安装。";
            _btnPlanFix.Enabled = auto > 0;
            _btnPlanOpen.Visible = manual > 0;
        }

        /// <summary>打开依赖修复方案；autoStart=true 时对话框弹出即开始执行（v10.9：非模态）</summary>
        private void OpenDepPlan(bool autoStart)
        {
            if (_depPlan == null || _depPlan.Count == 0) { Dlg("没有可执行的修复方案，请先「开始检测」。", "提示"); return; }
            if (RtFixDialog.Current != null && !RtFixDialog.Current.IsDisposed)
            {
                RtFixDialog.Current.Activate();
                return;
            }
            RtFixDialog d = new RtFixDialog("缺失依赖 · 修复方案",
                "按缺失的 DLL 自动生成；自动项会从微软官方地址下载并静默安装，" +
                "手动项需点「打开下载页」到官方页面下载。",
                _depPlan, delegate { if (_txtFile.Text.Trim().Length > 0) ScanDepends(); });
            d.AutoStart = autoStart;
            Form top = FindForm();
            if (top != null && !top.IsDisposed) d.Show(top); else d.Show();
        }

        /// <summary>打开方案里手动项的官方下载页</summary>
        private void OpenManualPages(List<PlanStep> plan)
        {
            if (plan == null) return;
            int n = 0;
            foreach (PlanStep s in plan)
            {
                if (!s.Manual || string.IsNullOrEmpty(s.Url)) continue;
                try { Process.Start(s.Url); n++; }
                catch (Exception ex) { Dlg("无法打开浏览器：" + ex.Message, "提示"); return; }
            }
            if (n == 0) Dlg("当前方案里没有需要手动下载的项。", "提示");
            else _status.Text = "已打开 " + n + " 个官方下载页面";
        }

        private void PickFile()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "程序或库|*.exe;*.dll;*.ocx;*.cpl|所有文件|*.*";
                d.Title = "选择要检查依赖的程序或 DLL";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                _txtFile.Text = d.FileName;
                ScanDepends();
            }
        }

        private void ScanDepends()
        {
            string path = _txtFile.Text.Trim();
            if (path.Length == 0) { Dlg("请先选择要检查的 exe 或 dll 文件。", "提示"); return; }
            if (!File.Exists(path)) { Dlg("文件不存在：\r\n" + path, "提示"); return; }

            string arch, err;
            List<string> names = PeScan.Imports(path, out arch, out err);
            if (err != null)
            {
                Dlg("无法解析这个文件：\r\n" + err, "提示");
                return;
            }

            string baseDir = Path.GetDirectoryName(path);
            bool target32 = arch == "x86";
            _lvDep.BeginUpdate();
            _lvDep.Items.Clear();
            int miss = 0;
            foreach (string n in names)
            {
                string hit = Dep.Resolve(n, baseDir, target32);
                ListViewItem row = new ListViewItem(n);
                row.SubItems.Add(hit != null ? "正常" : "缺失");
                row.SubItems.Add(hit != null ? hit : "未找到");
                row.SubItems.Add(Dep.Hint(n));
                row.UseItemStyleForSubItems = false;
                row.SubItems[1].ForeColor = hit != null ? Fusion.Pal.Ok : Fusion.Pal.Danger;
                row.SubItems[1].Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);
                row.SubItems[2].ForeColor = Fusion.Pal.Sub;
                row.SubItems[3].ForeColor = Fusion.Pal.Sub;
                if (hit == null) miss++;
                _lvDep.Items.Add(row);
            }
            _lvDep.EndUpdate();

            string tip = names.Count + " 个依赖，缺失 " + miss + " 个（架构：" + arch + "）";
            if (miss > 0)
            {
                List<string> hints = new List<string>();
                List<string> missing = new List<string>();
                foreach (ListViewItem r in _lvDep.Items)
                {
                    if (r.SubItems[1].Text != "缺失") continue;
                    missing.Add(r.Text);
                    string hint = r.SubItems[3].Text;
                    if (hint.Length > 0 && !hints.Contains(hint)) hints.Add(hint);
                }
                if (hints.Count > 0) tip += "；建议安装：" + string.Join("、", hints.ToArray());
                _depPlan = RtPlan.FromDeps(missing, arch);
                if (_depPlan.Count > 0) tip += "；已生成修复方案，可点「一键修复」";
            }
            else
            {
                _depPlan = null;
            }
            RefreshDepPlan();
            _lblDep.Text = tip;
            _lblDep.ForeColor = miss > 0 ? Fusion.Pal.Danger : Fusion.Pal.Ok;
            _status.Text = tip;
        }

        // ==================== 页四：故障与下载 ====================

        private void BuildGuidePage(Panel host)
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Fusion.Pal.Bg };
            Label l = new Label
            {
                Text = "常见运行库报错对照表（左边症状 → 右边原因与处理）；下方按钮直接打开微软官方下载页。",
                AutoSize = true,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(0, 12)
            };
            top.Controls.Add(l);
            host.Controls.Add(top);

            Panel dl = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Fusion.Pal.Bg };
            AddLink(dl, "VC++ 2015-2022 x64", 0, "https://aka.ms/vs/17/release/vc_redist.x64.exe");
            AddLink(dl, "VC++ 2015-2022 x86", 152, "https://aka.ms/vs/17/release/vc_redist.x86.exe");
            AddLink(dl, ".NET Framework 4.8", 304, "https://go.microsoft.com/fwlink/?LinkId=2085155");
            AddLink(dl, "DirectX 修复", 456, "https://www.microsoft.com/download/details.aspx?id=35");
            AddLink(dl, "KB2999226 (UCRT)", 584, "https://support.microsoft.com/help/2999226");
            host.Controls.Add(dl);

            ListView lv = NewList(new string[] { "症状 / 报错", "常见原因", "处理办法" }, new int[] { 300, 300, 560 });
            foreach (string[] g in Guide.Rows) lv.Items.Add(new ListViewItem(g));
            host.Controls.Add(lv);
            lv.BringToFront();
        }

        private void AddLink(Panel host, string text, int x, string url)
        {
            Button b = Btn(text, false, 144);
            b.Location = new Point(x, 8);
            b.Click += delegate
            {
                try { Process.Start(url); }
                catch (Exception ex) { Dlg("无法打开浏览器：" + ex.Message, "提示"); }
            };
            host.Controls.Add(b);
        }

        // ==================== 小工具 ====================

        private void Dlg(string text, string title)
        {
            Fusion.Dlg.Show(this, text, title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private DialogResult Dlg2(string text)
        {
            return Fusion.Dlg.Show(this, text, "提示", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        }
    }

    // ==================== 数据与探测 ====================

    internal class RtItem
    {
        public string Name = "";
        public string Version = "";
        public string Status = "";
        public string Note = "";
        public int Level;      // 0 正常 / 1 注意 / 2 缺失
    }

    internal static class RtProbe
    {
        static readonly bool X64 = Environment.Is64BitOperatingSystem;
        static string Win { get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); } }
        static string Sys32 { get { return Path.Combine(Win, "System32"); } }
        static string SysWow { get { return Path.Combine(Win, "SysWOW64"); } }

        public static List<RtItem> Scan()
        {
            List<RtItem> l = new List<RtItem>();
            try
            {
                l.Add(Item("Windows 系统", Environment.OSVersion.VersionString + "（" + (X64 ? "64 位" : "32 位") + "）", 0, "正常", "运行库版本与系统位数相关"));
                NetFx(l);
                VCRedist(l);
                Others(l);
                CommonDll(l);
                ComComps(l);
            }
            catch (Exception ex)
            {
                l.Add(Item("体检失败", ex.GetType().Name, 2, "缺失", ex.Message));
            }
            return l;
        }

        static RtItem Item(string name, string ver, int level, string status, string note)
        {
            RtItem it = new RtItem { Name = name, Version = ver, Level = level, Note = note };
            it.Status = status;
            return it;
        }

        static void NetFx(List<RtItem> l)
        {
            // .NET 4.x
            object rel = Read(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full", "Release");
            int n = 0;
            if (rel != null) int.TryParse(Convert.ToString(rel), out n);
            if (n >= 533320) l.Add(Item(".NET Framework 4.8.1", "Release " + n, 0, "正常", "已安装"));
            else if (n >= 528040) l.Add(Item(".NET Framework 4.8", "Release " + n, 0, "正常", "已安装"));
            else if (n >= 461808) l.Add(Item(".NET Framework 4.7.2+", "Release " + n, 0, "正常", "已安装"));
            else if (n >= 394802) l.Add(Item(".NET Framework 4.6.2+", "Release " + n, 0, "正常", "较旧，建议升到 4.8"));
            else if (n > 0) l.Add(Item(".NET Framework 4.x", "Release " + n, 1, "注意", "版本偏低，部分程序可能要求 4.8"));
            else l.Add(Item(".NET Framework 4.x", "未检测到", 2, "缺失", "依赖 .NET 4 的程序会无法启动，可用 DISM 修复或装 4.8"));

            object v35 = Read(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v3.5", "Install");
            bool ok35 = v35 != null && Convert.ToString(v35) == "1";
            l.Add(ok35 ? Item(".NET Framework 3.5", "已启用", 0, "正常", "老版软件 / 部分打印驱动需要")
                       : Item(".NET Framework 3.5", "未启用", 1, "注意", "可在「一键修复」里用 DISM 启用"));

            object v20 = Read(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v2.0.50727", "Install");
            bool ok20 = v20 != null && Convert.ToString(v20) == "1";
            l.Add(ok20 ? Item(".NET Framework 2.0 / 3.0", "已安装", 0, "正常", "与 3.5 同一套组件")
                       : Item(".NET Framework 2.0 / 3.0", "未安装", 1, "注意", "极老的程序才需要，一般不用管"));
        }

        static void VCRedist(List<RtItem> l)
        {
            Dictionary<string, string> foundX64 = new Dictionary<string, string>();
            Dictionary<string, string> foundX86 = new Dictionary<string, string>();
            CollectVc(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", foundX64, foundX86);
            CollectVc(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", foundX64, foundX86);

            // 2015-2022 统一走 VS 运行库键，Uninstall 里可能只留一条
            string vc14x64 = ReadStr(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64", "Version");
            string vc14x86 = ReadStr(@"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\x86", "Version");
            if (vc14x64 != null && vc14x64.Length > 0 && !foundX64.ContainsKey("2015-2022")) foundX64["2015-2022"] = vc14x64;
            if (vc14x86 != null && vc14x86.Length > 0 && !foundX86.ContainsKey("2015-2022")) foundX86["2015-2022"] = vc14x86;

            string[] years = { "2015-2022", "2013", "2012", "2010", "2008", "2005" };
            foreach (string y in years)
            {
                string v64, v86;
                foundX64.TryGetValue(y, out v64);
                foundX86.TryGetValue(y, out v86);
                string ver = "";
                if (v64 != null) ver += "x64 ";
                if (v86 != null) ver += "x86 ";
                if (v64 != null && v64.Length > 0) ver += v64;
                int level; string status; string note;
                if (v64 != null && v86 != null) { level = 0; status = "正常"; note = "32 位 / 64 位程序都可用"; }
                else if (v64 != null) { level = 1; status = "注意"; note = "只装了 64 位，32 位程序会缺 DLL"; }
                else if (v86 != null) { level = 1; status = "注意"; note = "只装了 32 位，64 位程序会缺 DLL"; }
                else { level = (y == "2005" || y == "2008" || y == "2005") ? 1 : 2; status = level == 2 ? "缺失" : "注意"; note = "按需安装（老程序才用）"; }
                l.Add(Item("Visual C++ " + y + " 运行库", ver.Trim(), level, status, note));
            }
        }

        static void CollectVc(string root, Dictionary<string, string> x64, Dictionary<string, string> x86)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(root))
                {
                    if (k == null) return;
                    foreach (string sub in k.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey s = k.OpenSubKey(sub))
                            {
                                if (s == null) continue;
                                string name = Convert.ToString(s.GetValue("DisplayName"));
                                if (string.IsNullOrEmpty(name)) continue;
                                if (name.IndexOf("Visual C++", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                if (name.IndexOf("Redistributable", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                bool is64 = name.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0;
                                bool is86 = name.IndexOf("x86", StringComparison.OrdinalIgnoreCase) >= 0;
                                string ver = Convert.ToString(s.GetValue("DisplayVersion"));
                                string year = YearOf(name);
                                if (year.Length == 0) continue;
                                if (is64 || !is86) { if (!x64.ContainsKey(year)) x64[year] = ver == null ? "" : ver; }
                                if (is86) { if (!x86.ContainsKey(year)) x86[year] = ver == null ? "" : ver; }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        static string YearOf(string name)
        {
            if (name.IndexOf("2015") >= 0 || name.IndexOf("2017") >= 0 || name.IndexOf("2019") >= 0 || name.IndexOf("2022") >= 0) return "2015-2022";
            if (name.IndexOf("2013") >= 0) return "2013";
            if (name.IndexOf("2012") >= 0 || name.IndexOf("Update 4") >= 0) return "2012";
            if (name.IndexOf("2010") >= 0) return "2010";
            if (name.IndexOf("2008") >= 0) return "2008";
            if (name.IndexOf("2005") >= 0) return "2005";
            return "";
        }

        static void Others(List<RtItem> l)
        {
            // Win10 起 api-ms-win-crt-*.dll 是「API 集」，磁盘上不一定有实体文件，
            // 所以以 ucrtbase.dll 是否存在为准，避免误报缺失
            string ucrt = Path.Combine(Sys32, "ucrtbase.dll");
            string ucrtFwd = Path.Combine(Sys32, "api-ms-win-crt-runtime-l1-1-0.dll");
            bool okUcrt = File.Exists(ucrt) || File.Exists(ucrtFwd);
            l.Add(okUcrt ? Item("通用 C 运行库 (UCRT)", FileVersion(File.Exists(ucrt) ? ucrt : ucrtFwd), 0, "正常", "KB2999226 / Win10 起自带")
                         : Item("通用 C 运行库 (UCRT)", "未找到", 2, "缺失", "缺它会出现 api-ms-win-crt-*.dll 报错"));

            string dx11 = Path.Combine(Sys32, "d3d11.dll");
            string dxc = Path.Combine(Sys32, "d3dcompiler_47.dll");
            l.Add(File.Exists(dx11) && File.Exists(dxc)
                ? Item("DirectX 11 / 12 组件", FileVersion(dx11), 0, "正常", "系统自带")
                : Item("DirectX 11 / 12 组件", "不完整", 1, "注意", "部分游戏和图形软件需要，可用 DISM 修复"));

            string d3dx9 = Path.Combine(Sys32, "d3dx9_43.dll");
            l.Add(File.Exists(d3dx9) ? Item("DirectX 9 遗留组件", FileVersion(d3dx9), 0, "正常", "老游戏 / 老软件常用")
                                     : Item("DirectX 9 遗留组件", "未安装", 1, "注意", "只影响老游戏，按需装 DirectX 最终用户运行库"));

            string msxml6 = Path.Combine(Sys32, "msxml6.dll");
            l.Add(File.Exists(msxml6) ? Item("MSXML 6.0", FileVersion(msxml6), 0, "正常", "XML 解析组件")
                                      : Item("MSXML 6.0", "未找到", 2, "缺失", "部分业务系统 / 打印驱动会报错，可用系统修复重装"));

            string wv = ReadStr(@"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", "pv");
            if (wv == null || wv.Length == 0)
                wv = ReadStr(@"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", "pv");
            l.Add(wv != null && wv.Length > 0 ? Item("WebView2 运行时", wv, 0, "正常", "新版内置浏览器的程序需要")
                                             : Item("WebView2 运行时", "未安装", 1, "注意", "Office / 新版客户端类程序可能打不开，可装 Evergreen 运行时"));
        }

        static void CommonDll(List<RtItem> l)
        {
            string[,] common = new string[,] {
                { "msvcp140.dll", "VC++ 2015-2022" },
                { "vcruntime140.dll", "VC++ 2015-2022" },
                { "vcruntime140_1.dll", "VC++ 2015-2022" },
                { "msvcp120.dll", "VC++ 2013" },
                { "msvcr120.dll", "VC++ 2013" },
                { "mfc140u.dll", "VC++ 2015-2022（MFC）" }
            };
            for (int i = 0; i < common.GetLength(0); i++)
            {
                string n = common[i, 0];
                string p64 = Path.Combine(Sys32, n);
                string p86 = Path.Combine(SysWow, n);
                bool h64 = File.Exists(p64);
                bool h86 = File.Exists(p86);
                string ver = h64 ? FileVersion(p64) : (h86 ? FileVersion(p86) : "未找到");
                if (h64 && h86) l.Add(Item("运行库文件 " + n, ver, 0, "正常", "64 / 32 位都有，来源：" + common[i, 1]));
                else if (h64) l.Add(Item("运行库文件 " + n, ver, 1, "注意", "只有 64 位，32 位程序会提示找不到"));
                else if (h86) l.Add(Item("运行库文件 " + n, ver, 1, "注意", "只有 32 位，64 位程序会提示找不到"));
                else l.Add(Item("运行库文件 " + n, "未找到", 2, "缺失", "缺它会直接报「找不到 " + n + "」，需装 " + common[i, 1]));
            }
        }

        static void ComComps(List<RtItem> l)
        {
            string[,] com = new string[,] {
                { "scrrun.dll", "Windows Script Host（脚本运行）" },
                { "msado15.dll", "ADO 数据库访问组件" },
                { "mscomctl.ocx", "VB6 通用控件（老业务软件）" },
                { "comdlg32.ocx", "VB6 通用对话框控件" },
                { "msflxgrd.ocx", "VB6 表格控件" },
                { "mscomct2.ocx", "VB6 日期 / 树控件" }
            };
            for (int i = 0; i < com.GetLength(0); i++)
            {
                string n = com[i, 0];
                bool h = ComFileExists(n);
                l.Add(h ? Item("组件 " + n, "已存在", 0, "正常", com[i, 1])
                        : Item("组件 " + n, "未找到", 1, "注意", com[i, 1] + "；老软件报「部件未注册」时需手动注册"));
            }
        }

        /// <summary>COM 组件可能在 System32 / SysWOW64 / Common Files\System\ado 下，逐个找一遍</summary>
        static bool ComFileExists(string name)
        {
            if (File.Exists(Path.Combine(Sys32, name))) return true;
            if (File.Exists(Path.Combine(SysWow, name))) return true;
            foreach (string root in new string[] {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86) })
            {
                if (string.IsNullOrEmpty(root)) continue;
                if (File.Exists(Path.Combine(Path.Combine(root, "System"), name))) return true;
                if (File.Exists(Path.Combine(Path.Combine(Path.Combine(root, "System"), "ado"), name))) return true;
            }
            return false;
        }

        static string FileVersion(string path)
        {
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                if (v.FileVersion != null && v.FileVersion.Length > 0) return v.FileVersion;
                return "已存在";
            }
            catch { return "已存在"; }
        }

        static object Read(string key, string name)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(key))
                {
                    if (k == null) return null;
                    return k.GetValue(name);
                }
            }
            catch { return null; }
        }

        static string ReadStr(string key, string name)
        {
            object o = Read(key, name);
            return o == null ? null : Convert.ToString(o);
        }
    }

    // ==================== 修复任务 ====================

    internal class RepairTask
    {
        public string Id = "";
        public string Name = "";
        public string Script = "";
        public bool DefaultOn = true;
        public int TimeoutMs = 1800000;

        public override string ToString()
        {
            return Name;
        }

        public bool Run(Action<string> onLine)
        {
            string err;
            int code;
            string text = Fusion.Ps.RunLive(Script, TimeoutMs, onLine, out err, out code);
            if (text == null)
            {
                if (onLine != null) onLine("本机 PowerShell 引擎不可用：" + err);
                return false;
            }
            if (!string.IsNullOrEmpty(err) && onLine != null) onLine(err);
            return code == 0;
        }

        static readonly string[] RegList = new string[] {
            "scrrun.dll", "vbscript.dll", "jscript.dll", "msxml3.dll", "msxml6.dll",
            "oleaut32.dll", "olepro32.dll", "asycfilt.dll", "comcat.dll", "msado15.dll",
            "mscomctl.ocx", "mscomct2.ocx", "comdlg32.ocx", "msflxgrd.ocx", "tabctl32.ocx",
            "comct232.ocx", "comct332.ocx", "mswinsck.ocx"
        };

        // ── 官方下载地址（已核对可直连，2026-12） ──
        const string UrlVc2022x64 = "https://aka.ms/vs/17/release/vc_redist.x64.exe";
        const string UrlVc2022x86 = "https://aka.ms/vs/17/release/vc_redist.x86.exe";
        const string UrlVc2013x64 = "https://download.microsoft.com/download/2/E/6/2E61CFA4-993B-4DD4-91DA-3737CD5CD6E3/vcredist_x64.exe";
        const string UrlVc2013x86 = "https://download.microsoft.com/download/2/E/6/2E61CFA4-993B-4DD4-91DA-3737CD5CD6E3/vcredist_x86.exe";
        const string UrlVc2012x64 = "https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x64.exe";
        const string UrlVc2012x86 = "https://download.microsoft.com/download/1/6/B/16B06F60-3B20-4FF2-B699-5E9B7962F9AE/VSU_4/vcredist_x86.exe";
        const string UrlVc2010x64 = "https://download.microsoft.com/download/E/E/0/EE05C9EF-A661-4D9E-BCE2-6961ECDF087F/vcredist_x64.exe";
        const string UrlVc2010x86 = "https://download.microsoft.com/download/E/E/0/EE05C9EF-A661-4D9E-BCE2-6961ECDF087F/vcredist_x86.exe";
        const string UrlDx9 = "https://download.microsoft.com/download/8/4/A/84A35BF1-DAFE-4AE8-82AF-AD2AE20B6B14/directx_Jun2010_redist.exe";
        const string UrlDotnet48 = "https://go.microsoft.com/fwlink/?LinkId=2085155";
        const string UrlWebView2 = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";

        /// <summary>安装包统一下载到这里（data\downloads），重复修复时直接复用</summary>
        public static string DownloadDir { get { return Path.Combine(Fusion.OpsEnv.DataDir, "downloads"); } }

        static string DirPs { get { return "'" + DownloadDir.Replace("'", "''") + "'"; } }

        /// <summary>生成「下载官方安装包 → 静默安装 → 检查返回码」脚本</summary>
        public static string InstallScript(string label, string[] files, string[] urls, string argsPs)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Continue'");
            sb.AppendLine("try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 } catch { }");
            sb.AppendLine("$dir = " + DirPs);
            sb.AppendLine("if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }");
            sb.AppendLine("$fail = 0");
            for (int i = 0; i < files.Length; i++)
            {
                string f = files[i];
                string u = urls[i];
                sb.AppendLine("$dst = Join-Path $dir '" + f + "'");
                sb.AppendLine("if ((Test-Path -LiteralPath $dst) -and ((Get-Item -LiteralPath $dst).Length -lt 100000)) { Remove-Item -LiteralPath $dst -Force }");
                sb.AppendLine("if (Test-Path -LiteralPath $dst) {");
                sb.AppendLine("  Write-Output ('复用已下载：' + $dst)");
                sb.AppendLine("} else {");
                sb.AppendLine("  Write-Output ('正在下载 " + f + "……')");
                sb.AppendLine("  try {");
                sb.AppendLine("    $wc = New-Object System.Net.WebClient");
                sb.AppendLine("    $wc.Headers.Add('User-Agent', 'Mozilla/5.0 OpsMaster')");
                sb.AppendLine("    $wc.DownloadFile('" + u + "', $dst)");
                sb.AppendLine("  } catch {");
                sb.AppendLine("    Write-Output ('WebClient 下载失败：' + $_.Exception.Message + '，改用 Invoke-WebRequest 重试')");
                sb.AppendLine("    Invoke-WebRequest -Uri '" + u + "' -OutFile $dst -UseBasicParsing");
                sb.AppendLine("  }");
                sb.AppendLine("}");
                sb.AppendLine("$len = (Get-Item -LiteralPath $dst).Length");
                sb.AppendLine("Write-Output ('安装包：' + $dst + '（' + [Math]::Round($len / 1MB, 2) + ' MB）')");
                sb.AppendLine("if ($len -lt 100000) {");
                sb.AppendLine("  Write-Output '安装包体积异常，跳过这一项'");
                sb.AppendLine("  $fail++");
                sb.AppendLine("} else {");
                sb.AppendLine("  $p = Start-Process -FilePath $dst -ArgumentList " + argsPs + " -Wait -PassThru");
                sb.AppendLine("  Write-Output ('安装返回码：' + $p.ExitCode + '（0 / 3010 表示成功，1638 表示已装更新版本）')");
                sb.AppendLine("  if ($p.ExitCode -ne 0 -and $p.ExitCode -ne 3010 -and $p.ExitCode -ne 1638) { $fail++ }");
                sb.AppendLine("}");
            }
            sb.AppendLine("if ($fail -gt 0) { Write-Output ('" + label + "：有 ' + $fail + ' 个安装包未成功，可重试或手动安装'); exit 1 }");
            sb.AppendLine("Write-Output '" + label + " 安装完成'");
            sb.AppendLine("exit 0");
            return sb.ToString();
        }

        /// <summary>DirectX 最终用户运行库：先解压再跑 DXSETUP /silent</summary>
        public static string DirectXScript()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Continue'");
            sb.AppendLine("try { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 } catch { }");
            sb.AppendLine("$dir = " + DirPs);
            sb.AppendLine("if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }");
            sb.AppendLine("$dst = Join-Path $dir 'directx_Jun2010_redist.exe'");
            sb.AppendLine("if ((Test-Path -LiteralPath $dst) -and ((Get-Item -LiteralPath $dst).Length -lt 1000000)) { Remove-Item -LiteralPath $dst -Force }");
            sb.AppendLine("if (Test-Path -LiteralPath $dst) {");
            sb.AppendLine("  Write-Output ('复用已下载：' + $dst)");
            sb.AppendLine("} else {");
            sb.AppendLine("  Write-Output '正在下载 DirectX 最终用户运行库（约 96 MB）……'");
            sb.AppendLine("  try {");
            sb.AppendLine("    $wc = New-Object System.Net.WebClient");
            sb.AppendLine("    $wc.Headers.Add('User-Agent', 'Mozilla/5.0 OpsMaster')");
            sb.AppendLine("    $wc.DownloadFile('" + UrlDx9 + "', $dst)");
            sb.AppendLine("  } catch {");
            sb.AppendLine("    Write-Output ('WebClient 下载失败：' + $_.Exception.Message + '，改用 Invoke-WebRequest 重试')");
            sb.AppendLine("    Invoke-WebRequest -Uri '" + UrlDx9 + "' -OutFile $dst -UseBasicParsing");
            sb.AppendLine("  }");
            sb.AppendLine("}");
            sb.AppendLine("$len = (Get-Item -LiteralPath $dst).Length");
            sb.AppendLine("Write-Output ('安装包：' + $dst + '（' + [Math]::Round($len / 1MB, 2) + ' MB）')");
            sb.AppendLine("if ($len -lt 1000000) { Write-Output '安装包体积异常，下载可能失败'; exit 1 }");
            sb.AppendLine("$tmp = Join-Path $dir 'dx_jun2010'");
            sb.AppendLine("if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }");
            sb.AppendLine("Write-Output '正在解压 DirectX 安装包……'");
            sb.AppendLine("$p = Start-Process -FilePath $dst -ArgumentList ('/Q','/T:' + $tmp) -Wait -PassThru");
            sb.AppendLine("Write-Output ('解压返回码：' + $p.ExitCode)");
            sb.AppendLine("$setup = Join-Path $tmp 'DXSETUP.exe'");
            sb.AppendLine("if (-not (Test-Path -LiteralPath $setup)) { Write-Output '没有找到 DXSETUP.exe，解压失败'; exit 1 }");
            sb.AppendLine("$p2 = Start-Process -FilePath $setup -ArgumentList '/silent' -Wait -PassThru");
            sb.AppendLine("Write-Output ('DirectX 安装返回码：' + $p2.ExitCode + '（0 表示成功）')");
            sb.AppendLine("if ($p2.ExitCode -ne 0) { exit 1 }");
            sb.AppendLine("Write-Output 'DirectX 9 组件安装完成'");
            sb.AppendLine("exit 0");
            return sb.ToString();
        }

        // ── 修复任务清单（体检 / 依赖诊断 / 一键修复页共用） ──

        public static readonly RepairTask RegCom = new RepairTask
        {
            Id = "regcom",
            Name = "重新注册系统运行库组件（DLL / OCX）",
            Script =
                "$ErrorActionPreference = 'Continue'\r\n" +
                "$list = @('" + string.Join("','", RegList) + "')\r\n" +
                "$root = $env:SystemRoot\r\n" +
                "$n = 0\r\n" +
                "foreach ($f in $list) {\r\n" +
                "  foreach ($d in @((Join-Path $root 'System32'), (Join-Path $root 'SysWOW64'))) {\r\n" +
                "    $p = Join-Path $d $f\r\n" +
                "    if (-not (Test-Path -LiteralPath $p)) { continue }\r\n" +
                "    Write-Output ('注册 ' + $p)\r\n" +
                "    $null = & regsvr32.exe /s $p 2>&1\r\n" +
                "    if ($LASTEXITCODE -eq 0) { $n++ } else { Write-Output ('  未成功，返回码 ' + $LASTEXITCODE) }\r\n" +
                "  }\r\n" +
                "}\r\n" +
                "Write-Output ('共注册成功 ' + $n + ' 个组件')\r\n" +
                "exit 0"
        };

        public static readonly RepairTask Ngen = new RepairTask
        {
            Id = "ngen",
            Name = "重建 .NET Framework 4.x 原生映像缓存（ngen）",
            Script =
                "$ErrorActionPreference = 'Continue'\r\n" +
                "$ng = Join-Path $env:SystemRoot 'Microsoft.NET\\Framework64\\v4.0.30319\\ngen.exe'\r\n" +
                "if (-not (Test-Path -LiteralPath $ng)) { $ng = Join-Path $env:SystemRoot 'Microsoft.NET\\Framework\\v4.0.30319\\ngen.exe' }\r\n" +
                "if (-not (Test-Path -LiteralPath $ng)) { Write-Output '本机没有 .NET 4.x，跳过'; exit 1 }\r\n" +
                "Write-Output ('执行 ' + $ng + ' update')\r\n" +
                "& $ng update\r\n" +
                "exit 0"
        };

        public static readonly RepairTask Dotnet35 = new RepairTask
        {
            Id = "dotnet35",
            Name = "启用 .NET Framework 3.5（DISM）",
            DefaultOn = false,
            Script =
                "$ErrorActionPreference = 'Continue'\r\n" +
                "Write-Output '正在启用 .NET Framework 3.5，可能需要几分钟…'\r\n" +
                "& dism.exe /Online /Enable-Feature /FeatureName:NetFx3 /All /NoRestart\r\n" +
                "Write-Output ('DISM 返回码：' + $LASTEXITCODE + '（3010 表示需重启）')\r\n" +
                "exit 0"
        };

        public static readonly RepairTask Dism = new RepairTask
        {
            Id = "dism",
            Name = "修复组件存储（DISM /RestoreHealth）",
            DefaultOn = false,
            Script =
                "$ErrorActionPreference = 'Continue'\r\n" +
                "Write-Output '正在用 DISM 修复组件存储，通常 5~20 分钟…'\r\n" +
                "& dism.exe /Online /Cleanup-Image /RestoreHealth\r\n" +
                "Write-Output ('DISM 返回码：' + $LASTEXITCODE)\r\n" +
                "exit 0"
        };

        public static readonly RepairTask Sfc = new RepairTask
        {
            Id = "sfc",
            Name = "系统文件完整性修复（sfc /scannow）",
            DefaultOn = false,
            Script =
                "$ErrorActionPreference = 'Continue'\r\n" +
                "Write-Output '正在扫描并修复系统文件，请耐心等待…'\r\n" +
                "& sfc.exe /scannow\r\n" +
                "Write-Output ('SFC 返回码：' + $LASTEXITCODE)\r\n" +
                "exit 0"
        };

        public static readonly RepairTask PathFix = new RepairTask
        {
            Id = "pathfix",
            Name = "修复系统 PATH（补回 System32 / PowerShell 目录）",
            Script =
                "$ErrorActionPreference = 'Continue'\r\n" +
                "$root = $env:SystemRoot\r\n" +
                "$need = @((Join-Path $root 'System32'), $root, (Join-Path $root 'System32\\Wbem'), (Join-Path $root 'System32\\WindowsPowerShell\\v1.0'))\r\n" +
                "$cur = [Environment]::GetEnvironmentVariable('Path', 'Machine')\r\n" +
                "if ([string]::IsNullOrEmpty($cur)) { $cur = '' }\r\n" +
                "$add = @()\r\n" +
                "foreach ($n in $need) { if ($cur -notlike ('*' + $n + '*')) { $add += $n } }\r\n" +
                "if ($add.Count -eq 0) { Write-Output 'PATH 已完整，无需修改'; exit 0 }\r\n" +
                "$new = $cur.TrimEnd(';')\r\n" +
                "if ($new.Length -gt 0) { $new = $new + ';' }\r\n" +
                "$new = $new + ($add -join ';')\r\n" +
                "[Environment]::SetEnvironmentVariable('Path', $new, 'Machine')\r\n" +
                "Write-Output ('已补回：' + ($add -join ';'))\r\n" +
                "exit 0"
        };

        public static readonly RepairTask Vc2022 = new RepairTask
        {
            Id = "vc2022",
            Name = "安装 VC++ 2015-2022 运行库（x64 + x86）",
            DefaultOn = false,
            TimeoutMs = 1800000,
            Script = InstallScript("VC++ 2015-2022",
                new string[] { "vc_redist.x64.exe", "vc_redist.x86.exe" },
                new string[] { UrlVc2022x64, UrlVc2022x86 },
                "@('/install','/quiet','/norestart')")
        };

        public static readonly RepairTask Vc2013 = new RepairTask
        {
            Id = "vc2013",
            Name = "安装 VC++ 2013 运行库（x64 + x86）",
            DefaultOn = false,
            TimeoutMs = 1800000,
            Script = InstallScript("VC++ 2013",
                new string[] { "vcredist_2013_x64.exe", "vcredist_2013_x86.exe" },
                new string[] { UrlVc2013x64, UrlVc2013x86 },
                "@('/quiet','/norestart')")
        };

        public static readonly RepairTask Vc2012 = new RepairTask
        {
            Id = "vc2012",
            Name = "安装 VC++ 2012 运行库（x64 + x86）",
            DefaultOn = false,
            TimeoutMs = 1800000,
            Script = InstallScript("VC++ 2012",
                new string[] { "vcredist_2012_x64.exe", "vcredist_2012_x86.exe" },
                new string[] { UrlVc2012x64, UrlVc2012x86 },
                "@('/quiet','/norestart')")
        };

        public static readonly RepairTask Vc2010 = new RepairTask
        {
            Id = "vc2010",
            Name = "安装 VC++ 2010 运行库（x64 + x86）",
            DefaultOn = false,
            TimeoutMs = 1800000,
            Script = InstallScript("VC++ 2010",
                new string[] { "vcredist_2010_x64.exe", "vcredist_2010_x86.exe" },
                new string[] { UrlVc2010x64, UrlVc2010x86 },
                "@('/quiet','/norestart')")
        };

        public static readonly RepairTask Dx9 = new RepairTask
        {
            Id = "dx9",
            Name = "安装 DirectX 9 最终用户运行库",
            DefaultOn = false,
            TimeoutMs = 2400000,
            Script = DirectXScript()
        };

        public static readonly RepairTask Dotnet48 = new RepairTask
        {
            Id = "dotnet48",
            Name = "安装 .NET Framework 4.8",
            DefaultOn = false,
            TimeoutMs = 2400000,
            Script = InstallScript(".NET Framework 4.8",
                new string[] { "ndp48_web.exe" },
                new string[] { UrlDotnet48 },
                "@('/quiet','/norestart')")
        };

        public static readonly RepairTask WebView2 = new RepairTask
        {
            Id = "webview2",
            Name = "安装 WebView2 运行时",
            DefaultOn = false,
            TimeoutMs = 1800000,
            Script = InstallScript("WebView2 运行时",
                new string[] { "MicrosoftEdgeWebview2Setup.exe" },
                new string[] { UrlWebView2 },
                "@('/silent','/install')")
        };

        public static readonly RepairTask[] All = new RepairTask[] {
            RegCom, Ngen, Dotnet35, Dism, Sfc, PathFix,
            Vc2022, Vc2013, Vc2012, Vc2010, Dx9, Dotnet48, WebView2
        };
    }

    // ==================== 修复方案（诊断 → 方案 → 一键修复） ====================

    internal class PlanStep
    {
        public string Id = "";
        public string Name = "";
        public string Detail = "";
        public bool Manual;
        public string Url = "";
        public RepairTask Task;
        public bool On = true;

        /// <summary>列表里显示的一行文字（自动 / 手动 + 方案名 + 涉及项）</summary>
        public string Display
        {
            get
            {
                string s = (Manual ? "【手动】" : "【自动】") + Name;
                if (!string.IsNullOrEmpty(Detail)) s += "　—　" + Detail;
                return s;
            }
        }

        public override string ToString() { return Display; }
    }

    internal static class RtPlan
    {
        // 方案固定执行顺序（依赖少的先跑，耗时的 DISM / SFC 放后面）
        static readonly string[] FixedOrder = new string[] {
            "vc2022", "vc2013", "vc2012", "vc2010", "vc2008", "vc2005",
            "dx9", "dotnet48", "dotnet35", "webview2", "regcom", "dism", "sfc", "ngen", "vb6", "other"
        };

        /// <summary>缺失依赖 → 修复方案</summary>
        public static List<PlanStep> FromDeps(List<string> missing, string arch)
        {
            Dictionary<string, List<string>> groups = new Dictionary<string, List<string>>();
            if (missing != null)
            {
                foreach (string n in missing)
                {
                    string id = PlanIdOf(CatOf(n));
                    if (id.Length == 0) continue;
                    if (!groups.ContainsKey(id)) groups[id] = new List<string>();
                    if (!groups[id].Contains(n)) groups[id].Add(n);
                }
            }
            return Build(groups);
        }

        /// <summary>体检结果 → 修复方案</summary>
        public static List<PlanStep> FromItems(List<RtItem> items)
        {
            Dictionary<string, List<string>> groups = new Dictionary<string, List<string>>();
            Dictionary<string, bool> onlyWarn = new Dictionary<string, bool>();
            if (items != null)
            {
                foreach (RtItem it in items)
                {
                    if (it.Level < 1) continue;
                    string id = PlanIdOfItem(it);
                    if (id.Length == 0) continue;
                    if (!groups.ContainsKey(id)) { groups[id] = new List<string>(); onlyWarn[id] = true; }
                    if (!groups[id].Contains(it.Name)) groups[id].Add(it.Name);
                    if (it.Level >= 2) onlyWarn[id] = false;
                }
            }
            List<PlanStep> plan = Build(groups);
            // 只影响老软件/老游戏的项，默认不勾选（可在方案里手动勾上）
            foreach (PlanStep s in plan)
            {
                bool warnOnly;
                if (onlyWarn.TryGetValue(s.Id, out warnOnly) && warnOnly &&
                    (s.Id == "dx9" || s.Id == "vc2008" || s.Id == "vc2005"))
                    s.On = false;
            }
            return plan;
        }

        static List<PlanStep> Build(Dictionary<string, List<string>> groups)
        {
            List<PlanStep> plan = new List<PlanStep>();
            foreach (string id in FixedOrder)
            {
                List<string> names;
                if (!groups.TryGetValue(id, out names) || names.Count == 0) continue;
                PlanStep s = Make(id, names);
                if (s != null) plan.Add(s);
            }
            return plan;
        }

        static PlanStep Make(string id, List<string> names)
        {
            PlanStep s = new PlanStep();
            s.Id = id;
            s.Detail = DetailText(names);
            switch (id)
            {
                case "vc2022":
                    s.Name = "安装 VC++ 2015-2022 运行库（x64 + x86）";
                    s.Task = RepairTask.Vc2022;
                    break;
                case "vc2013":
                    s.Name = "安装 VC++ 2013 运行库（x64 + x86）";
                    s.Task = RepairTask.Vc2013;
                    break;
                case "vc2012":
                    s.Name = "安装 VC++ 2012 运行库（x64 + x86）";
                    s.Task = RepairTask.Vc2012;
                    break;
                case "vc2010":
                    s.Name = "安装 VC++ 2010 运行库（x64 + x86）";
                    s.Task = RepairTask.Vc2010;
                    break;
                case "vc2008":
                    s.Name = "安装 VC++ 2008 运行库";
                    s.Manual = true;
                    s.On = false;
                    s.Url = "https://www.microsoft.com/en-us/download/details.aspx?id=29";
                    break;
                case "vc2005":
                    s.Name = "安装 VC++ 2005 运行库";
                    s.Manual = true;
                    s.On = false;
                    s.Url = "https://www.microsoft.com/en-us/download/details.aspx?id=3387";
                    break;
                case "dx9":
                    s.Name = "安装 DirectX 9 最终用户运行库（含 d3dx9 / xinput）";
                    s.Task = RepairTask.Dx9;
                    break;
                case "dotnet48":
                    s.Name = "安装 .NET Framework 4.8";
                    s.Task = RepairTask.Dotnet48;
                    break;
                case "dotnet35":
                    s.Name = "启用 .NET Framework 3.5（DISM）";
                    s.Task = RepairTask.Dotnet35;
                    break;
                case "webview2":
                    s.Name = "安装 WebView2 运行时";
                    s.Task = RepairTask.WebView2;
                    break;
                case "regcom":
                    s.Name = "重新注册系统运行库组件（DLL / OCX / MSXML）";
                    s.Task = RepairTask.RegCom;
                    break;
                case "dism":
                    s.Name = "修复组件存储（DISM /RestoreHealth，约 5~20 分钟）";
                    s.Task = RepairTask.Dism;
                    break;
                case "sfc":
                    s.Name = "系统文件完整性修复（sfc /scannow）";
                    s.Task = RepairTask.Sfc;
                    break;
                case "ngen":
                    s.Name = "重建 .NET 原生映像缓存（ngen）";
                    s.Task = RepairTask.Ngen;
                    break;
                case "other":
                    s.Name = "补齐程序自带的同名 DLL（程序目录 / 杀软隔离）";
                    s.Manual = true;
                    s.On = false;
                    s.Detail = "未识别的依赖，需从安装目录补齐：" + DetailText(names).Replace("涉及：", "");
                    break;
                case "vb6":
                    s.Name = "补装 VB6 / 老业务组件（mscomctl、comdlg32 等）";
                    s.Manual = true;
                    s.On = false;
                    break;
                default:
                    return null;
            }
            return s;
        }

        static string DetailText(List<string> names)
        {
            if (names == null || names.Count == 0) return "";
            StringBuilder sb = new StringBuilder("涉及：");
            int n = Math.Min(3, names.Count);
            for (int i = 0; i < n; i++)
            {
                if (i > 0) sb.Append("、");
                sb.Append(names[i]);
            }
            if (names.Count > n) sb.Append(" 等 " + names.Count + " 项");
            return sb.ToString();
        }

        /// <summary>按 DLL 名归类</summary>
        static string CatOf(string dll)
        {
            string n = (dll ?? "").ToLower();
            if (n.StartsWith("api-ms-win-crt") || n == "ucrtbase.dll") return "ucrt";
            if (n.StartsWith("vcruntime140") || n.StartsWith("msvcp140") || n.StartsWith("concrt140") || n.StartsWith("mfc140")) return "vc2022";
            if (n.StartsWith("msvcp120") || n.StartsWith("msvcr120") || n.StartsWith("mfc120")) return "vc2013";
            if (n.StartsWith("msvcp110") || n.StartsWith("msvcr110") || n.StartsWith("mfc110")) return "vc2012";
            if (n.StartsWith("msvcp100") || n.StartsWith("msvcr100") || n.StartsWith("mfc100")) return "vc2010";
            if (n.StartsWith("msvcp90") || n.StartsWith("msvcr90") || n.StartsWith("mfc90")) return "vc2008";
            if (n.StartsWith("msvcp80") || n.StartsWith("msvcr80") || n.StartsWith("mfc80")) return "vc2005";
            if (n.StartsWith("d3dx9") || n == "d3d9.dll" || n.StartsWith("xinput1_3")) return "dx9";
            if (n.StartsWith("d3dcompiler") || n.StartsWith("d3d1") || n == "dxgi.dll") return "dx11";
            if (n == "mscoree.dll" || n.StartsWith("system.") || n == "mscorlib.dll") return "dotnet";
            if (n.StartsWith("msxml")) return "msxml";
            if (n == "webview2loader.dll") return "webview2";
            if (n == "scrrun.dll" || n == "msado15.dll" || n.IndexOf(".ocx") > 0 ||
                n == "vbscript.dll" || n == "jscript.dll") return "com";
            return "other";
        }

        /// <summary>归类 → 方案 id</summary>
        static string PlanIdOf(string cat)
        {
            switch (cat)
            {
                case "ucrt": return "dism";
                case "dx11": return "dism";
                case "dotnet": return "dotnet48";
                case "msxml": return "regcom";
                case "com": return "regcom";
                default: return cat;
            }
        }

        /// <summary>体检项 → 方案 id（找不到映射返回空串）</summary>
        static string PlanIdOfItem(RtItem it)
        {
            string n = it.Name == null ? "" : it.Name;
            if (n.IndexOf("Visual C++") >= 0)
            {
                if (n.IndexOf("2015-2022") >= 0) return "vc2022";
                if (n.IndexOf("2013") >= 0) return "vc2013";
                if (n.IndexOf("2012") >= 0) return "vc2012";
                if (n.IndexOf("2010") >= 0) return "vc2010";
                if (n.IndexOf("2008") >= 0) return "vc2008";
                if (n.IndexOf("2005") >= 0) return "vc2005";
                return "vc2022";
            }
            if (n.StartsWith("运行库文件 ")) return PlanIdOf(CatOf(n.Substring("运行库文件 ".Length)));
            if (n.IndexOf(".NET Framework 4") >= 0) return "dotnet48";
            if (n.IndexOf(".NET Framework 3.5") >= 0) return "dotnet35";
            if (n.IndexOf(".NET Framework 2.0") >= 0) return "dotnet35";
            if (n.IndexOf("通用 C 运行库") >= 0) return "dism";
            if (n.IndexOf("DirectX 9") >= 0) return "dx9";
            if (n.IndexOf("DirectX 11") >= 0) return "dism";
            if (n.IndexOf("MSXML") >= 0) return "regcom";
            if (n.IndexOf("WebView2") >= 0) return "webview2";
            if (n.StartsWith("组件 ")) return "vb6";
            return "";
        }
    }

    // ==================== 修复方案对话框（一键修复） ====================

    internal class RtFixDialog : Form
    {
        private readonly List<PlanStep> _steps;
        private readonly Action _after;
        private CheckedListBox _lst;
        private TextBox _log;
        private Button _btnRun;
        private Button _btnStop;
        private Label _sum;
        private ProgressBar _bar;
        private volatile bool _busy;
        private volatile bool _cancel;
        private bool _autoStart;

        /// <summary>当前打开的修复方案窗口（v10.9 非模态显示，避免重复弹窗）</summary>
        internal static RtFixDialog Current;

        /// <summary>true：窗口显示后立即开始执行（依赖诊断页的「一键修复」按钮）</summary>
        public bool AutoStart
        {
            get { return _autoStart; }
            set { _autoStart = value; }
        }

        public RtFixDialog(string title, string sub, List<PlanStep> plan, Action after)
        {
            _steps = plan ?? new List<PlanStep>();
            _after = after;

            Text = title;
            Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            BackColor = Fusion.Pal.Bg;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(860, 640);
            KeyPreview = true;
            Current = this;
            FormClosed += delegate { if (Current == this) Current = null; };
            FormClosing += delegate(object s, FormClosingEventArgs e)
            {
                if (!_busy || _cancel) return;
                DialogResult r = Fusion.Dlg.Show(this,
                    "修复仍在执行中。\r\n\r\n【是】关闭窗口，修复继续在后台运行（完成后不再提示）" +
                    "\r\n【否】停止修复后再关闭\r\n【取消】不关闭，继续查看进度",
                    "修复进行中", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) { e.Cancel = true; return; }
                if (r == DialogResult.No) _cancel = true;
            };

            int w = ClientSize.Width;
            int h = ClientSize.Height;

            Label head = new Label
            {
                Text = sub,
                Font = Fusion.Pal.FontUI(8.5F, FontStyle.Regular),
                ForeColor = Fusion.Pal.Sub,
                BackColor = Fusion.Pal.Card,
                Padding = new Padding(14, 10, 14, 8)
            };
            head.SetBounds(0, 0, w, 58);
            head.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(head);

            _sum = new Label
            {
                Text = "已生成 " + _steps.Count + " 项方案，勾选后点「一键修复」",
                Font = Fusion.Pal.FontUI(9F, FontStyle.Bold),
                ForeColor = Fusion.Pal.Text,
                BackColor = Fusion.Pal.Card,
                Padding = new Padding(14, 0, 14, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };
            _sum.SetBounds(0, 58, w, 28);
            _sum.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(_sum);

            _lst = new CheckedListBox
            {
                CheckOnClick = true,
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                Font = Fusion.Pal.FontUI(9F, FontStyle.Regular),
                IntegralHeight = false,
                HorizontalScrollbar = true
            };
            _lst.SetBounds(14, 94, w - 28, 160);
            _lst.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            foreach (PlanStep s in _steps)
                _lst.Items.Add(s, s.On && !s.Manual && s.Task != null);
            Controls.Add(_lst);

            Panel logHost = new Panel { BackColor = Fusion.Pal.Bg, Padding = new Padding(14, 8, 14, 8) };
            logHost.SetBounds(0, 258, w, h - 258 - 52);
            logHost.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                BackColor = Fusion.Pal.Dark,
                ForeColor = Fusion.Pal.DarkText,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9F)
            };
            logHost.Controls.Add(_log);
            Controls.Add(logHost);

            Panel foot = new Panel { BackColor = Fusion.Pal.Card };
            foot.SetBounds(0, h - 52, w, 52);
            foot.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            foot.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line)) e.Graphics.DrawLine(p, 0, 0, foot.Width, 0);
            };
            Controls.Add(foot);

            _btnRun = FootButton("一键修复", 110, true);
            _btnRun.Location = new Point(14, 10);
            _btnRun.Click += delegate { RunAll(); };
            foot.Controls.Add(_btnRun);

            _btnStop = FootButton("停止", 88, false);
            _btnStop.Location = new Point(134, 10);
            _btnStop.Enabled = false;
            _btnStop.Click += delegate { _cancel = true; _sum.Text = "正在停止……"; };
            foot.Controls.Add(_btnStop);

            Button bOpen = FootButton("打开下载页", 110, false);
            bOpen.Location = new Point(232, 10);
            bOpen.Click += delegate { OpenManual(); };
            foot.Controls.Add(bOpen);

            Button bClose = FootButton("关闭", 88, false);
            bClose.SetBounds(foot.Width - 102, 10, 88, 32);
            bClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bClose.Click += delegate { Close(); };
            foot.Controls.Add(bClose);

            _bar = new ProgressBar { Style = ProgressBarStyle.Marquee, Visible = false };
            _bar.SetBounds(foot.Width - 214, 18, 100, 16);
            _bar.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            foot.Controls.Add(_bar);

            Shown += delegate
            {
                _log.BackColor = Fusion.Pal.Dark;
                _log.ForeColor = Fusion.Pal.DarkText;
                AppendLog("方案已生成：" + _steps.Count + " 项。自动项会从微软官方地址下载安装包并静默安装，可随时点「停止」。");
                if (_autoStart) BeginInvoke((MethodInvoker)delegate { RunAll(); });
            };
        }

        private Button FootButton(string text, int width, bool primary)
        {
            Button b = new Button
            {
                Text = text,
                Width = width,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                Font = Fusion.Pal.FontUI(9F, primary ? FontStyle.Bold : FontStyle.Regular),
                BackColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Card,
                ForeColor = primary ? Color.White : Fusion.Pal.Text
            };
            b.FlatAppearance.BorderColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Line;
            return b;
        }

        private void RunAll()
        {
            if (_busy) return;
            List<PlanStep> pick = new List<PlanStep>();
            foreach (object o in _lst.CheckedItems)
            {
                PlanStep s = o as PlanStep;
                if (s != null && !s.Manual && s.Task != null) pick.Add(s);
            }
            if (pick.Count == 0)
            {
                Fusion.Dlg.Show(this, "没有勾选可自动执行的修复项。\r\n手动项请点「打开下载页」到官方页面下载安装。",
                    "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!Fusion.Sys.IsAdmin)
            {
                DialogResult r = Fusion.Dlg.Show(this,
                    "这些修复需要管理员权限。是否以管理员身份重新启动「运维总管」后再执行？\r\n\r\n选「否」将直接尝试（可能因权限不足失败）。",
                    "提示", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r == DialogResult.Yes)
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                        psi.UseShellExecute = true;
                        psi.Verb = "runas";
                        Process.Start(psi);
                        Application.Exit();
                    }
                    catch (Exception ex)
                    {
                        Fusion.Dlg.Show(this, "无法提权：" + ex.Message, "出错", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    return;
                }
            }

            _busy = true;
            _cancel = false;
            _btnRun.Enabled = false;
            _btnStop.Enabled = true;
            _bar.Visible = true;
            _sum.Text = "正在执行 " + pick.Count + " 项修复……";
            AppendLog("\r\n=== " + DateTime.Now.ToString("HH:mm:ss") + " 一键修复开始（共 " + pick.Count + " 项） ===");

            Task.Factory.StartNew(delegate
            {
                int ok = 0, fail = 0;
                foreach (PlanStep s in pick)
                {
                    if (_cancel) { Ui(delegate { AppendLog("已停止，剩余项未执行。"); }); break; }
                    Ui(delegate { AppendLog("\r\n—— " + s.Name + " ——"); });
                    Ui(delegate { _sum.Text = "正在执行：" + s.Name; });
                    bool done = false;
                    try { done = s.Task.Run(delegate(string line) { Ui(delegate { AppendLog(line); }); }); }
                    catch (Exception ex) { Ui(delegate { AppendLog("执行出错：" + ex.GetType().Name + " " + ex.Message); }); }
                    if (done) ok++; else fail++;
                    try { Fusion.OpsAudit.Write("运行库医生", s.Name, "本机", done, done ? "一键修复已完成" : "一键修复未完全成功"); }
                    catch { }
                }
                Ui(delegate
                {
                    _busy = false;
                    _btnRun.Enabled = true;
                    _btnStop.Enabled = false;
                    _bar.Visible = false;
                    AppendLog("\r\n=== 修复结束：成功 " + ok + " 项" + (fail > 0 ? "，未成功 " + fail + " 项（见上方输出）" : "") + " ===");
                    if (fail == 0) AppendLog("建议关闭本窗口后复查，确认缺失项已补齐。");
                    _sum.Text = "修复结束：成功 " + ok + " 项" + (fail > 0 ? "，未成功 " + fail + " 项" : "");
                    if (_after != null) { try { _after(); } catch { } }
                });
            });
        }

        private void OpenManual()
        {
            int n = 0;
            foreach (PlanStep s in _steps)
            {
                if (!s.Manual || string.IsNullOrEmpty(s.Url)) continue;
                try { Process.Start(s.Url); n++; }
                catch { }
            }
            if (n == 0)
                Fusion.Dlg.Show(this, "当前方案里没有需要手动下载的项。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                AppendLog("已打开 " + n + " 个官方下载页面（安装完成后回来复查）。");
        }

        private void Ui(MethodInvoker a)
        {
            try { if (!IsDisposed) BeginInvoke(a); } catch { }
        }

        private void AppendLog(string s)
        {
            if (string.IsNullOrEmpty(s) || _log == null || _log.IsDisposed) return;
            string line = s.Replace("\r\n", "\n").TrimEnd('\n');
            _log.AppendText(line + "\r\n");
            if (_log.TextLength > 300000) _log.Text = _log.Text.Substring(_log.TextLength - 200000);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }
    }

    // ==================== PE 导入表解析 ====================

    internal static class PeScan
    {
        public static List<string> Imports(string path, out string arch, out string err)
        {
            arch = "unknown";
            err = null;
            List<string> list = new List<string>();
            byte[] b;
            try { b = File.ReadAllBytes(path); }
            catch (Exception ex) { err = "读取失败：" + ex.Message; return list; }

            try
            {
                if (b.Length < 0x100) { err = "文件太小，不是有效的 PE 文件"; return list; }
                int pe = BitConverter.ToInt32(b, 0x3C);
                if (pe <= 0 || pe + 24 > b.Length) { err = "PE 头位置无效"; return list; }
                if (b[pe] != 'P' || b[pe + 1] != 'E' || b[pe + 2] != 0 || b[pe + 3] != 0) { err = "不是 PE 格式（可能是安装包外壳或已损坏）"; return list; }

                int machine = U16(b, pe + 4);
                int nsec = U16(b, pe + 6);
                int optSize = U16(b, pe + 20);
                int opt = pe + 24;
                int magic = U16(b, opt);
                bool is64 = magic == 0x20B;
                arch = machine == 0x8664 ? "x64" : (machine == 0x14C ? "x86" : (machine == 0xAA64 ? "ARM64" : "0x" + machine.ToString("X")));
                if (is64 && arch == "x86") arch = "x64";
                if (!is64 && arch == "x64") arch = "x86";

                uint sizeOfHeaders = U32(b, opt + 60);
                int dd = opt + (is64 ? 112 : 96);
                int importRva = (int)U32(b, dd + 8);
                if (importRva == 0) { err = "这个文件没有导入表（可能是 .NET 程序，依赖由 CLR 管理）"; return list; }

                int secStart = opt + optSize;
                int[] va = new int[nsec], vsz = new int[nsec], raw = new int[nsec], rsz = new int[nsec];
                for (int i = 0; i < nsec; i++)
                {
                    int o = secStart + i * 40;
                    if (o + 40 > b.Length) break;
                    vsz[i] = (int)U32(b, o + 8);
                    va[i] = (int)U32(b, o + 12);
                    rsz[i] = (int)U32(b, o + 16);
                    raw[i] = (int)U32(b, o + 20);
                }

                int desc = RvaToOff(importRva, va, vsz, raw, rsz, (int)sizeOfHeaders, b.Length);
                if (desc < 0) { err = "导入表偏移无效"; return list; }

                int guard = 0;
                while (guard++ < 512)
                {
                    if (desc + 20 > b.Length) break;
                    int nameRva = (int)U32(b, desc + 12);
                    if (nameRva == 0) break;
                    int nameOff = RvaToOff(nameRva, va, vsz, raw, rsz, (int)sizeOfHeaders, b.Length);
                    if (nameOff < 0) break;
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < 260 && nameOff + i < b.Length; i++)
                    {
                        byte c = b[nameOff + i];
                        if (c == 0) break;
                        sb.Append((char)c);
                    }
                    string nm = sb.ToString().Trim();
                    if (nm.Length > 0 && !list.Contains(nm)) list.Add(nm);
                    desc += 20;
                }
                if (list.Count == 0) err = "没有读到依赖项";
            }
            catch (Exception ex) { err = "解析出错：" + ex.Message; }
            return list;
        }

        static int RvaToOff(int rva, int[] va, int[] vsz, int[] raw, int[] rsz, int sizeOfHeaders, int fileLen)
        {
            if (rva <= 0) return -1;
            if (rva < sizeOfHeaders) return rva < fileLen ? rva : -1;
            for (int i = 0; i < va.Length; i++)
            {
                int size = vsz[i] > 0 ? vsz[i] : rsz[i];
                if (rva >= va[i] && rva < va[i] + size)
                {
                    int off = raw[i] + (rva - va[i]);
                    return (off >= 0 && off < fileLen) ? off : -1;
                }
            }
            return -1;
        }

        static int U16(byte[] b, int off)
        {
            if (off < 0 || off + 2 > b.Length) return 0;
            return b[off] | (b[off + 1] << 8);
        }

        static uint U32(byte[] b, int off)
        {
            if (off < 0 || off + 4 > b.Length) return 0;
            return (uint)(b[off] | (b[off + 1] << 8) | (b[off + 2] << 16) | (b[off + 3] << 24));
        }
    }

    // ==================== 依赖定位与建议 ====================

    internal static class Dep
    {
        public static string Resolve(string dll, string baseDir, bool target32)
        {
            // api-ms-win-* / ext-ms-win-* 是 Windows 的 API 集，由系统虚拟解析，磁盘上没有实体文件
            string low = (dll ?? "").ToLower();
            if (low.StartsWith("api-ms-win-") || low.StartsWith("ext-ms-win-")) return "（Windows API 集，系统自带）";

            List<string> dirs = new List<string>();
            if (!string.IsNullOrEmpty(baseDir)) dirs.Add(baseDir);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            bool x64os = Environment.Is64BitOperatingSystem;
            if (!target32 || !x64os) dirs.Add(Path.Combine(win, "System32"));
            if (x64os) dirs.Add(Path.Combine(win, "SysWOW64"));
            try
            {
                string[] p = (Environment.GetEnvironmentVariable("Path") ?? "").Split(';');
                foreach (string d in p)
                {
                    if (d != null && d.Trim().Length > 0 && !dirs.Contains(d.Trim())) dirs.Add(d.Trim());
                }
            }
            catch { }
            foreach (string d in dirs)
            {
                try
                {
                    string f = Path.Combine(d, dll);
                    if (File.Exists(f)) return f;
                }
                catch { }
            }
            return null;
        }

        public static string Hint(string dll)
        {
            string n = (dll ?? "").ToLower();
            if (n.StartsWith("api-ms-win-crt") || n == "ucrtbase.dll") return "通用 C 运行库（VC++ 2015+ / KB2999226）";
            if (n.StartsWith("vcruntime140") || n.StartsWith("msvcp140") || n.StartsWith("concrt140") || n.StartsWith("mfc140")) return "VC++ 2015-2022 运行库";
            if (n.StartsWith("msvcp120") || n.StartsWith("msvcr120") || n.StartsWith("mfc120")) return "VC++ 2013 运行库";
            if (n.StartsWith("msvcp110") || n.StartsWith("msvcr110") || n.StartsWith("mfc110")) return "VC++ 2012 运行库";
            if (n.StartsWith("msvcp100") || n.StartsWith("msvcr100") || n.StartsWith("mfc100")) return "VC++ 2010 运行库";
            if (n.StartsWith("msvcp90") || n.StartsWith("msvcr90") || n.StartsWith("mfc90")) return "VC++ 2008 运行库";
            if (n.StartsWith("msvcp80") || n.StartsWith("msvcr80") || n.StartsWith("mfc80")) return "VC++ 2005 运行库";
            if (n.StartsWith("d3dx9") || n == "d3d9.dll") return "DirectX 9 最终用户运行库";
            if (n.StartsWith("d3dcompiler") || n == "d3d11.dll" || n == "dxgi.dll") return "DirectX 组件（可用 DISM /SFC 修复）";
            if (n == "mscoree.dll" || n.StartsWith("system.") || n == "mscorlib.dll") return ".NET Framework";
            if (n == "msxml3.dll" || n == "msxml6.dll" || n.StartsWith("msxml")) return "MSXML 运行库";
            if (n == "scrrun.dll") return "Windows Script Host";
            if (n.IndexOf(".ocx") > 0) return "VB6 / 老业务组件（需手动注册）";
            if (n.StartsWith("python") || n.StartsWith("sqlite3")) return "随程序自带，检查是否被杀软隔离";
            return "";
        }
    }

    // ==================== 常见故障对照 ====================

    internal static class Guide
    {
        public static readonly string[][] Rows = new string[][] {
            new string[] { "应用程序无法正常启动 (0xc000007b)", "32 位程序加载了 64 位 DLL（或相反），或 DirectX 运行库损坏", "用「缺失依赖诊断」看程序位数；装对应位数的 VC++ 运行库后重启" },
            new string[] { "找不到 msvcp140.dll / vcruntime140.dll", "没装 VC++ 2015-2022 运行库", "装 vc_redist.x64 和 x86 各一遍（两个都装最省事）" },
            new string[] { "找不到 vcruntime140_1.dll", "只装了旧版 VC++ 运行库", "装最新 vc_redist（2015-2022）x64 / x86" },
            new string[] { "找不到 api-ms-win-crt-*.dll", "缺通用 C 运行库（UCRT）", "Win7/8 装 KB2999226；Win10 以上用 SFC / DISM 修复" },
            new string[] { "找不到 d3dx9_43.dll / xinput1_3.dll", "缺 DirectX 9 遗留组件", "装 DirectX 最终用户运行库（下方按钮）" },
            new string[] { "无法定位程序输入点 xxx 于动态链接库", "DLL 版本太旧，被程序自带的同名 DLL 抢先加载", "删掉程序目录里旧的同名 DLL，或装新版运行库" },
            new string[] { "应用程序的并行配置不正确", "缺 VC++ 运行库或 SxS 清单损坏", "装对应年份 VC++ 运行库；再跑一次 SFC /scannow" },
            new string[] { "NET Framework 初始化错误 / 0x8007000B", ".NET 组件损坏或版本被降级", "用 DISM /RestoreHealth，再装 .NET 4.8" },
            new string[] { "部件 'xxx.ocx' 或其依赖项未正确注册", "老软件依赖的 COM 组件未注册", "到「一键修复」执行「重新注册系统运行库组件」" },
            new string[] { "打开程序闪一下就没了（无报错）", "缺 DLL 导致静默退出", "用「缺失依赖诊断」选这个 exe，看缺失项" },
            new string[] { "打印机 / 扫描仪驱动装不上", "缺 VC++ 运行库或 .NET 3.5", "先跑「一键修复」再回到打印雷达重装驱动" },
            new string[] { "某些软件提示缺少 WebView2", "没装 WebView2 Evergreen 运行时", "装 Microsoft Edge WebView2 Runtime" }
        };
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

    // ── 顶部小胶囊（权限 / 系统） ──
    internal class Cap : Control
    {
        private Color _tone;

        public Cap(string text, Color tone)
        {
            Text = text;
            _tone = tone;
            Font = Fusion.Pal.FontUI(8.5F, FontStyle.Regular);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath gp = Fusion.Gfx.Round(r, Height / 2))
            using (SolidBrush b = new SolidBrush(Color.FromArgb(24, _tone)))
                g.FillPath(b, gp);
            using (GraphicsPath gp = Fusion.Gfx.Round(r, Height / 2))
            using (Pen p = new Pen(Color.FromArgb(90, _tone)))
                g.DrawPath(p, gp);
            using (SolidBrush b = new SolidBrush(_tone))
            {
                StringFormat sf = new StringFormat();
                sf.LineAlignment = StringAlignment.Center;
                sf.Alignment = StringAlignment.Center;
                g.DrawString(Text, Font, b, new RectangleF(0, 0, Width, Height), sf);
            }
        }
    }
}
