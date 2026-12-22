// ════════════════════════════════════════════════════════════════════════
//  运维总管 OpsMaster v6.8 · 体验与工程增强（改进清单第三批 / 第四批）
//    ① OpsSettings ：轻量设置存储（data\设置.json，key=value 行文本）
//    ② Theme2      ：深色 / 浅色主题切换（整体重建界面，立即生效并记住选择）
//    ③ UiState     ：表格列宽与排序状态按模块记忆（data\界面状态.txt）
//    ④ Crash       ：崩溃日志 logs\crash_时间.txt + 下次启动提示上次异常退出
//    ⑤ Tray2       ：托盘常驻（最小化到托盘、右键菜单、气泡提醒）
//    ⑥ ShortcutForm：F1 快捷键面板
//    ⑦ Async2      ：把可能阻塞的 net / pnputil 调用放到后台，避免界面假死
// ════════════════════════════════════════════════════════════════════════
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Fusion
{
    // ── ① 轻量设置存储 ────────────────────────────────────────────
    internal static class OpsSettings
    {
        static Dictionary<string, string> cache;

        public static string FilePath
        {
            get { return Path.Combine(OpsEnv.DataDir, "设置.json"); }
        }

        static Dictionary<string, string> Load()
        {
            if (cache != null) return cache;
            cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                {
                    foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        string s = line == null ? "" : line.Trim();
                        if (s.Length == 0 || s.StartsWith("#")) continue;
                        int i = s.IndexOf('=');
                        if (i <= 0) continue;
                        cache[s.Substring(0, i).Trim()] = s.Substring(i + 1).Trim();
                    }
                }
            }
            catch { }
            return cache;
        }

        public static string Get(string key, string def)
        {
            string v;
            if (Load().TryGetValue(key, out v) && v != null && v.Length > 0) return v;
            return def;
        }

        public static bool Flag(string key, bool def)
        {
            string v = Get(key, def ? "1" : "0");
            return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "yes", StringComparison.OrdinalIgnoreCase)
                || string.Equals(v, "on", StringComparison.OrdinalIgnoreCase);
        }

        public static void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            Dictionary<string, string> d = Load();
            d[key] = value == null ? "" : value.Trim();
            Save();
        }

        public static void SetFlag(string key, bool value)
        {
            Set(key, value ? "1" : "0");
        }

        static void Save()
        {
            try
            {
                OpsEnv.Ensure(OpsEnv.DataDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 运维总管 OpsMaster 设置（可直接编辑，改完重启程序生效）");
                foreach (KeyValuePair<string, string> kv in cache)
                    sb.AppendLine(kv.Key + "=" + kv.Value);
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }
    }

    // ── ② 主题切换 ────────────────────────────────────────────────
    internal static class Theme2
    {
        // 请求重启界面（由 Program.Main 的消息循环消费）
        public static bool RestartRequested;
        public static int RestartPage = -1;

        public static bool Dark { get { return Pal.IsDark; } }

        // 启动时套用保存的主题
        public static void Init()
        {
            Pal.Apply(OpsSettings.Flag("dark", false));
        }

        // 切换主题：写设置 → 关闭当前主窗体 → 主循环用新主题重建（立即生效，无需重启进程）
        public static void Toggle(Form owner, int page)
        {
            bool next = !Pal.IsDark;
            OpsSettings.SetFlag("dark", next);
            Pal.Apply(next);            // v9.0 修复：必须立即套用新调色板，否则重建出来还是旧主题（点了没反应）
            RestartPage = page;
            RestartRequested = true;
            if (owner != null) owner.Close();
        }
    }

    // ── ③ 表格列宽 / 排序记忆 ─────────────────────────────────────
    internal static class UiState
    {
        class Rec
        {
            public int[] Widths;
            public int SortCol = -1;
            public bool SortAsc = true;
        }

        static Dictionary<string, Rec> cache;
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListView, object> done =
            new System.Runtime.CompilerServices.ConditionalWeakTable<ListView, object>();
        static readonly Dictionary<ListView, System.Windows.Forms.Timer> pending =
            new Dictionary<ListView, System.Windows.Forms.Timer>();

        public static string FilePath
        {
            get { return Path.Combine(OpsEnv.DataDir, "界面状态.txt"); }
        }

        // 行格式：键 \t 列宽(逗号分隔) \t 排序列 \t 升序(1/0)
        static Dictionary<string, Rec> Load()
        {
            if (cache != null) return cache;
            cache = new Dictionary<string, Rec>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(FilePath)) return cache;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string s = line == null ? "" : line.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    string[] f = s.Split('\t');
                    if (f.Length < 2) continue;
                    Rec r = new Rec();
                    string[] ws = f[1].Split(',');
                    int[] arr = new int[ws.Length];
                    for (int i = 0; i < ws.Length; i++)
                    {
                        int w;
                        if (!int.TryParse(ws[i], out w)) w = 0;
                        arr[i] = w;
                    }
                    r.Widths = arr;
                    if (f.Length > 2)
                    {
                        int c;
                        if (int.TryParse(f[2], out c)) r.SortCol = c;
                    }
                    if (f.Length > 3) r.SortAsc = f[3] != "0";
                    cache[s.Substring(0, s.IndexOf('\t'))] = r;
                }
            }
            catch { }
            return cache;
        }

        static void Save()
        {
            try
            {
                OpsEnv.Ensure(OpsEnv.DataDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 运维总管 OpsMaster · 界面状态（列宽 / 排序，删除本文件即可恢复默认）");
                foreach (KeyValuePair<string, Rec> kv in cache)
                {
                    Rec r = kv.Value;
                    if (r == null || r.Widths == null) continue;
                    sb.Append(kv.Key).Append('\t');
                    for (int i = 0; i < r.Widths.Length; i++)
                    {
                        if (i > 0) sb.Append(',');
                        sb.Append(r.Widths[i]);
                    }
                    sb.Append('\t').Append(r.SortCol).Append('\t').Append(r.SortAsc ? "1" : "0").AppendLine();
                }
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        // 列表的唯一键：窗体类型 + 各列表头文本（同一窗体里多个列表也能区分）
        static string KeyOf(Form f, ListView lv)
        {
            string owner = f == null ? "全局" : f.GetType().Name;
            StringBuilder sb = new StringBuilder();
            sb.Append(owner).Append('#');
            for (int i = 0; i < lv.Columns.Count; i++)
            {
                if (i > 0) sb.Append('|');
                sb.Append(lv.Columns[i].Text);
            }
            return sb.ToString();
        }

        // 扫描窗体里所有列表（含多级容器），恢复并挂钩
        public static void Attach(Form f)
        {
            if (f == null || f.IsDisposed) return;
            foreach (Control c in f.Controls) Walk(f, c);
        }

        static void Walk(Form f, Control c)
        {
            ListView lv = c as ListView;
            if (lv != null) AttachOne(f, lv);
            if (c.Controls.Count > 0) foreach (Control k in c.Controls) Walk(f, k);
        }

        static void AttachOne(Form f, ListView lv)
        {
            object o;
            if (done.TryGetValue(lv, out o)) return;
            if (lv.Columns.Count == 0) return;
            done.Add(lv, null);

            string key = KeyOf(f, lv);
            Rec r;
            if (Load().TryGetValue(key, out r) && r != null && r.Widths != null && r.Widths.Length == lv.Columns.Count)
            {
                bool any = false;
                for (int i = 0; i < r.Widths.Length; i++) if (r.Widths[i] >= 40) any = true;
                if (any)
                {
                    try
                    {
                        lv.BeginUpdate();
                        for (int i = 0; i < r.Widths.Length; i++)
                            if (r.Widths[i] >= 40) lv.Columns[i].Width = r.Widths[i];
                        lv.EndUpdate();
                    }
                    catch { try { lv.EndUpdate(); } catch { } }
                }
                if (r.SortCol >= 0 && r.SortCol < lv.Columns.Count) ScheduleSort(lv, r.SortCol, r.SortAsc);
            }

            lv.ColumnWidthChanged += delegate
            {
                Rec rec = R(key);
                int[] ws = new int[lv.Columns.Count];
                for (int i = 0; i < lv.Columns.Count; i++) ws[i] = lv.Columns[i].Width;
                rec.Widths = ws;
                Save();
            };

            lv.ColumnClick += delegate(object s, ColumnClickEventArgs e)
            {
                Rec rec = R(key);
                if (rec.SortCol == e.Column) rec.SortAsc = !rec.SortAsc;
                else { rec.SortCol = e.Column; rec.SortAsc = true; }
                if (rec.Widths == null)
                {
                    int[] ws = new int[lv.Columns.Count];
                    for (int i = 0; i < lv.Columns.Count; i++) ws[i] = lv.Columns[i].Width;
                    rec.Widths = ws;
                }
                Save();
            };
        }

        static Rec R(string key)
        {
            Rec r;
            if (!Load().TryGetValue(key, out r) || r == null) { r = new Rec(); cache[key] = r; }
            return r;
        }

        // 数据是加载完才排序的：等列表有行以后再把保存的排序列「按」回来
        static void ScheduleSort(ListView lv, int col, bool asc)
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 700;
            int ticks = 0;
            pending[lv] = t;
            t.Tick += delegate
            {
                ticks++;
                bool ok = false;
                try
                {
                    if (lv.IsDisposed) { t.Stop(); t.Dispose(); return; }
                    if (lv.Items.Count > 0)
                    {
                        ok = true;
                        FireColumnClick(lv, col);
                        if (!asc) FireColumnClick(lv, col);
                    }
                }
                catch { }
                if (ok || ticks >= 8)
                {
                    t.Stop();
                    t.Dispose();
                    try { pending.Remove(lv); } catch { }
                }
            };
            t.Start();
        }

        // 触发模块自己挂的 ColumnClick（各模块的排序逻辑都写在那里）
        static void FireColumnClick(ListView lv, int col)
        {
            FieldInfo fk = typeof(ListView).GetField("EVENT_COLUMNCLICK",
                BindingFlags.NonPublic | BindingFlags.Static);
            if (fk == null) return;
            object key = fk.GetValue(null);
            PropertyInfo pe = typeof(Component).GetProperty("Events",
                BindingFlags.NonPublic | BindingFlags.Instance);
            if (pe == null) return;
            EventHandlerList list = pe.GetValue(lv, null) as EventHandlerList;
            if (list == null) return;
            ColumnClickEventHandler h = list[key] as ColumnClickEventHandler;
            if (h != null) h(lv, new ColumnClickEventArgs(col));
        }
    }

    // ── ④ 崩溃日志 ────────────────────────────────────────────────
    internal static class Crash
    {
        public static string Dir { get { return OpsEnv.LogDir; } }

        static string MarkPath { get { return Path.Combine(Dir, ".running"); } }

        public static void Write(Exception ex, string source)
        {
            try
            {
                OpsEnv.Ensure(Dir);
                string path = Path.Combine(Dir, "crash_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("运维总管 OpsMaster " + OpsEnv.Ver + " 异常记录");
                sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "（" + source + "）");
                sb.AppendLine("程序：" + Application.ExecutablePath);
                sb.AppendLine("系统：" + Environment.OSVersion.VersionString + " · " +
                              (IntPtr.Size == 8 ? "64 位" : "32 位") + " · .NET " + Environment.Version);
                sb.AppendLine("用户：" + Environment.UserName + "@" + Environment.MachineName);
                sb.AppendLine();
                sb.AppendLine(ex == null ? "（无异常对象）" : ex.ToString());
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        public static void PromptPrevious(Form owner, string lastFile)
        {
            try
            {
                string msg = "检测到上次程序是异常退出的。\r\n\r\n" +
                             (string.IsNullOrEmpty(lastFile) ? "" : "异常记录：" + Path.GetFileName(lastFile) + "\r\n") +
                             "是否打开 logs 目录查看崩溃日志？";
                DialogResult r = MessageBox.Show(owner, msg, "运维总管 · 上次异常退出",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r == DialogResult.Yes) OpsEnv.OpenInShell(Dir);
            }
            catch { }
        }
    }

    // ── ⑤ 托盘常驻 ────────────────────────────────────────────────
    internal static class Tray2
    {
        static NotifyIcon ni;
        static Form main;
        public static bool ExitRequested;

        public static bool Enabled
        {
            get { return OpsSettings.Flag("tray", true); }
        }

        public static void Init(Form f)
        {
            if (f == null) return;
            main = f;                   // v9.0：主题切换会重建主窗体，托盘菜单要跟着指向新窗口
            if (ni != null) return;
            try
            {
                ni = new NotifyIcon();
                ni.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                ni.Text = "运维总管 OpsMaster " + OpsEnv.Ver;
                ni.Visible = true;

                ContextMenuStrip m = new ContextMenuStrip();
                m.Font = Pal.FontUI(9F, FontStyle.Regular);
                m.Items.Add("打开主界面", null, delegate { Restore(); });
                m.Items.Add("任务中心", null, delegate { Restore(); OpenForm(new TaskCenterForm()); });
                m.Items.Add("操作审计", null, delegate { Restore(); OpenForm(new AuditForm(null)); });
                m.Items.Add("一键体检", null, delegate { Restore(); Checkup.Run(main); });
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("检查更新", null, delegate { Updater.Check(main, false); });
                m.Items.Add("关于", null, delegate { using (AboutForm af = new AboutForm()) af.ShowDialog(main); });
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add("退出", null, delegate
                {
                    ExitRequested = true;
                    try { if (ni != null) { ni.Visible = false; ni.Dispose(); ni = null; } } catch { }
                    try { if (main != null) main.Close(); } catch { }
                    Application.Exit();
                });
                ni.ContextMenuStrip = m;
                ni.DoubleClick += delegate { Restore(); };

                f.Resize += delegate
                {
                    if (f.WindowState == FormWindowState.Minimized && Enabled) Minimize();
                };
            }
            catch { }
        }

        static void OpenForm(Form f)
        {
            try
            {
                using (f) f.ShowDialog(main);
            }
            catch { }
        }

        static void Minimize()
        {
            if (main == null) return;
            try
            {
                main.Hide();
                main.ShowInTaskbar = false;
                if (!OpsSettings.Flag("tray_hinted", false))
                {
                    OpsSettings.SetFlag("tray_hinted", true);
                    Tip("运维总管已最小化到托盘", "双击托盘图标可恢复窗口；右键菜单可直接体检 / 查看任务。");
                }
            }
            catch { }
        }

        public static void Restore()
        {
            if (main == null) return;
            try
            {
                main.ShowInTaskbar = true;
                main.Show();
                if (main.WindowState == FormWindowState.Minimized) main.WindowState = FormWindowState.Normal;
                main.Activate();
                main.BringToFront();
            }
            catch { }
        }

        // 气泡提醒（USB 值守插入设备、共享会话变化等会调用）
        public static void Tip(string title, string text)
        {
            try
            {
                if (ni == null || !ni.Visible) return;
                ni.BalloonTipTitle = title == null ? "运维总管" : title;
                ni.BalloonTipText = text == null ? "" : text;
                ni.BalloonTipIcon = ToolTipIcon.Info;
                ni.ShowBalloonTip(4000);
            }
            catch { }
        }

        public static void Dispose()
        {
            try { if (ni != null) { ni.Visible = false; ni.Dispose(); ni = null; } } catch { }
        }
    }

    // ── ⑥ 快捷键面板（F1） ────────────────────────────────────────
    internal sealed class ShortcutForm : OpsForm
    {
        static readonly string[][] Rows = new string[][] {
            new string[] { "Ctrl + 1 ~ 9", "切换到第 1~9 个模块" },
            new string[] { "Ctrl + 0", "回到首页" },
            new string[] { "Esc", "关闭弹窗 / 从模块页回首页" },
            new string[] { "Ctrl + F", "定位到顶栏搜索框" },
            new string[] { "Ctrl + R", "刷新当前页（重新读取数据）" },
            new string[] { "F1", "打开本快捷键面板" },
            new string[] { "Ctrl + T", "切换深色 / 浅色主题" },
            new string[] { "Home", "回到首页顶部" }
        };

        public ShortcutForm() : base("快捷键", "OpsMaster · 常用键盘操作", new Size(560, 470))
        {
            Panel card = MakeCard(new Padding(16));
            card.SetBounds(18, 18, ClientSize.Width - 36, ClientSize.Height - 96);
            Controls.Add(card);

            ListView lv = MakeList();
            lv.Columns.Add("快捷键", 150);
            lv.Columns.Add("作用", 320);
            foreach (string[] r in Rows)
                lv.Items.Add(new ListViewItem(new string[] { r[0], r[1] }));
            card.Controls.Add(lv);

            GButton ok = MakeBtn("关闭", true);
            ok.SetBounds(ClientSize.Width - 110, ClientSize.Height - 62, 92, 34);
            ok.Click += delegate { Close(); };
            Controls.Add(ok);
            AcceptButton = ok;
        }
    }

    // ── ⑦ 后台执行（避免 UI 线程卡在 net / pnputil 上） ───────────
    // 等待提示窗体：长任务（一键体检等）在后台跑，界面只显示这个轻量遮罩
    internal sealed class BusyForm : Form
    {
        public BusyForm(string title, string text)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(420, 132);
            BackColor = Pal.Card;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            ShowInTaskbar = false;
            ControlBox = false;
            MaximizeBox = false;
            MinimizeBox = false;

            Label lb = new Label();
            lb.Text = text;
            lb.AutoSize = false;
            lb.BackColor = Color.Transparent;
            lb.ForeColor = Pal.Text;
            lb.Font = Pal.FontUI(9.5F, FontStyle.Regular);
            lb.SetBounds(26, 26, 368, 46);
            Controls.Add(lb);

            ProgressBar pb = new ProgressBar();
            pb.Style = ProgressBarStyle.Marquee;
            pb.MarqueeAnimationSpeed = 26;
            pb.SetBounds(26, 84, 368, 10);
            Controls.Add(pb);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Application.DoEvents();
        }
    }

    internal static class Async2
    {
        public static void Run(Control ui, Action work, Action done)
        {
            if (ui != null) { try { ui.Cursor = Cursors.WaitCursor; } catch { } }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { if (work != null) work(); }
                catch { }
                if (ui == null) return;
                try
                {
                    ui.BeginInvoke((MethodInvoker)delegate
                    {
                        try { ui.Cursor = Cursors.Default; } catch { }
                        try { if (done != null) done(); } catch { }
                    });
                }
                catch { }
            });
        }
    }
}
