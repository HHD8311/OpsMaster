// 运维总管 OpsMaster —— 公共运维工具
//   ① 操作审计：高风险操作统一写 logs\操作审计.log，并提供查看 / 筛选 / 导出 / 清空
//   ② 任务中心：长任务统一登记（进行中 / 历史 / 耗时），首页可随时打开查看
//   ③ 一键体检：串行检查共享、打印、USB、网络、日志、驱动备份、磁盘并生成 HTML 报告
//   ④ 配置导入导出：把收藏、IP 台账、USB 白名单、hosts 方案打包成 .opsconfig
//   ⑤ 通用勾选清单：各模块「批量删除 / 清理」共用的选择对话框
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Fusion
{
    // ── 运行目录 / 数据目录 ──
    internal static class OpsEnv
    {
        public static string ExeDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
        public static string DataDir { get { return Path.Combine(ExeDir, "data"); } }
        public static string LogDir { get { return Path.Combine(ExeDir, "logs"); } }
        public const string Ver = "v10.9";

        public static void Ensure(string dir)
        {
            try { if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch { }
        }

        public static string SizeText(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            if (bytes < 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024).ToString("0.0") + " MB";
            return (bytes / 1024.0 / 1024 / 1024).ToString("0.00") + " GB";
        }

        // 目录体积（递归，忽略异常）
        public static long DirSize(string dir)
        {
            long n = 0;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { n += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
            return n;
        }

        public static void OpenInShell(string path)
        {
            try
            {
                if (Directory.Exists(path)) Process.Start("explorer.exe", "\"" + path + "\"");
                else if (File.Exists(path)) Process.Start(path);
            }
            catch { }
        }

        // 安全的删除目录（先校验不是根目录 / 系统目录）
        public static bool SafeDeleteDir(string dir, out string err)
        {
            err = null;
            try
            {
                if (string.IsNullOrEmpty(dir) || dir.Trim().Length <= 3) { err = "路径无效"; return false; }
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (full.Length <= 3) { err = "拒绝删除根目录"; return false; }
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
                if (string.Equals(full, win, StringComparison.OrdinalIgnoreCase)) { err = "拒绝删除系统目录"; return false; }
                if (Directory.Exists(full)) Directory.Delete(full, true);
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }
    }

    // ════════════════════════ ① 操作审计 ════════════════════════
    internal class AuditRec
    {
        public DateTime Time = DateTime.Now;
        public string Cat = "";
        public string Action = "";
        public string Target = "";
        public string Result = "";
        public string Detail = "";
    }

    internal static class OpsAudit
    {
        public static string LogPath { get { return Path.Combine(OpsEnv.LogDir, "操作审计.log"); } }

        static string Clean(string s)
        {
            if (s == null) return "";
            return s.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        public static void Write(string cat, string action, string target, bool ok, string detail)
        {
            try
            {
                OpsEnv.Ensure(OpsEnv.LogDir);
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + Clean(cat) + "\t" +
                              Clean(action) + "\t" + Clean(target) + "\t" + (ok ? "成功" : "失败") + "\t" + Clean(detail);
                File.AppendAllText(LogPath, line + "\r\n", new UTF8Encoding(true));
                TrimIfBig();
            }
            catch { }
        }

        // 日志超过 2MB 时只保留最近 3000 行，避免无限膨胀
        static void TrimIfBig()
        {
            try
            {
                FileInfo fi = new FileInfo(LogPath);
                if (!fi.Exists || fi.Length < 2 * 1024 * 1024) return;
                string[] lines = File.ReadAllLines(LogPath, Encoding.UTF8);
                int from = Math.Max(0, lines.Length - 3000);
                StringBuilder sb = new StringBuilder();
                for (int i = from; i < lines.Length; i++) sb.AppendLine(lines[i]);
                File.WriteAllText(LogPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        public static List<AuditRec> Read()
        {
            List<AuditRec> list = new List<AuditRec>();
            try
            {
                if (!File.Exists(LogPath)) return list;
                foreach (string raw in File.ReadAllLines(LogPath, Encoding.UTF8))
                {
                    string s = raw;
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    string[] p = s.Split('\t');
                    if (p.Length < 6) continue;
                    AuditRec r = new AuditRec();
                    DateTime t;
                    if (DateTime.TryParse(p[0], out t)) r.Time = t;
                    r.Cat = p[1]; r.Action = p[2]; r.Target = p[3]; r.Result = p[4]; r.Detail = p[5];
                    list.Add(r);
                }
            }
            catch { }
            list.Reverse();   // 新的在前
            return list;
        }

        public static void Clear()
        {
            try { if (File.Exists(LogPath)) File.Delete(LogPath); }
            catch { }
        }

        public static string ExportCsv()
        {
            string dir = Path.Combine(OpsEnv.LogDir, "导出");
            OpsEnv.Ensure(dir);
            string file = Path.Combine(dir, "操作审计_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("时间,大类,操作,对象,结果,详情");
            // Read() 是倒序的，导出时再翻回正序
            List<AuditRec> list = Read();
            list.Reverse();
            foreach (AuditRec r in list)
            {
                sb.AppendLine(Csv(r.Time.ToString("yyyy-MM-dd HH:mm:ss")) + "," + Csv(r.Cat) + "," + Csv(r.Action) + "," +
                              Csv(r.Target) + "," + Csv(r.Result) + "," + Csv(r.Detail));
            }
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            return file;
        }

        static string Csv(string s)
        {
            if (s == null) return "";
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }

    // ════════════════════════ ② 任务中心 ════════════════════════
    internal class TaskRec
    {
        public string Name = "";
        public string Status = "";
        public DateTime Start = DateTime.Now;
        public double Seconds;
        public string Note = "";
        public bool Running;
    }

    internal static class OpsTask
    {
        public static string LogPath { get { return Path.Combine(OpsEnv.LogDir, "任务中心.log"); } }

        class Live
        {
            public TaskRec Rec;
        }

        static readonly Dictionary<string, Live> running = new Dictionary<string, Live>();
        static readonly object sync = new object();

        public static string Begin(string name)
        {
            string id = Guid.NewGuid().ToString("N");
            TaskRec r = new TaskRec();
            r.Name = name;
            r.Status = "进行中";
            r.Start = DateTime.Now;
            r.Running = true;
            lock (sync) running[id] = new Live { Rec = r };
            return id;
        }

        public static void Update(string id, string note)
        {
            lock (sync)
            {
                Live l;
                if (running.TryGetValue(id, out l)) l.Rec.Note = note == null ? "" : note;
            }
        }

        public static void End(string id, bool ok, string note)
        {
            TaskRec r = null;
            lock (sync)
            {
                Live l;
                if (running.TryGetValue(id, out l))
                {
                    r = l.Rec;
                    running.Remove(id);
                }
            }
            if (r == null) return;
            r.Running = false;
            r.Status = ok ? "成功" : "失败";
            r.Seconds = Math.Max(0, (DateTime.Now - r.Start).TotalSeconds);
            if (note != null && note.Length > 0) r.Note = note;
            try
            {
                OpsEnv.Ensure(OpsEnv.LogDir);
                string line = r.Start.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + r.Name + "\t" + r.Status + "\t" +
                              r.Seconds.ToString("0.0") + "\t" + (r.Note == null ? "" : r.Note.Replace("\t", " ").Replace("\r", " ").Replace("\n", " "));
                File.AppendAllText(LogPath, line + "\r\n", new UTF8Encoding(true));
            }
            catch { }
        }

        public static List<TaskRec> Snapshot()
        {
            List<TaskRec> list = new List<TaskRec>();
            lock (sync)
            {
                foreach (Live l in running.Values) list.Add(l.Rec);
            }
            return list;
        }

        public static List<TaskRec> History(int max)
        {
            List<TaskRec> list = new List<TaskRec>();
            try
            {
                if (!File.Exists(LogPath)) return list;
                string[] lines = File.ReadAllLines(LogPath, Encoding.UTF8);
                for (int i = lines.Length - 1; i >= 0 && list.Count < max; i--)
                {
                    string[] p = lines[i].Split('\t');
                    if (p.Length < 5) continue;
                    TaskRec r = new TaskRec();
                    DateTime t;
                    if (DateTime.TryParse(p[0], out t)) r.Start = t;
                    r.Name = p[1];
                    r.Status = p[2];
                    double sec;
                    if (double.TryParse(p[3], out sec)) r.Seconds = sec;
                    r.Note = p[4];
                    r.Running = false;
                    list.Add(r);
                }
            }
            catch { }
            return list;
        }

        public static void ClearHistory()
        {
            try { if (File.Exists(LogPath)) File.Delete(LogPath); } catch { }
        }
    }

    // ════════════════════════ 公共界面底座 ════════════════════════
    internal class OpsForm : Form
    {
        protected Label lblTitle, lblSub;
        protected Panel pnlHead;

        public OpsForm(string title, string sub, Size size)
        {
            Text = title;
            ClientSize = size;
            MinimumSize = size;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Pal.Bg;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            pnlHead = new Panel();
            pnlHead.Dock = DockStyle.Top;
            pnlHead.Height = 66;
            pnlHead.BackColor = Pal.Bg;
            pnlHead.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Pal.Line))
                    e.Graphics.DrawLine(pen, 0, pnlHead.Height - 1, pnlHead.Width, pnlHead.Height - 1);
            };
            lblTitle = new Label();
            lblTitle.Text = title;
            lblTitle.AutoSize = true;
            lblTitle.Font = Pal.FontUI(14F, FontStyle.Bold);
            lblTitle.ForeColor = Pal.Text;
            lblTitle.BackColor = Color.Transparent;
            lblTitle.Location = new Point(22, 10);
            lblSub = new Label();
            lblSub.Text = sub;
            lblSub.AutoSize = true;
            lblSub.Font = Pal.FontUI(9F, FontStyle.Regular);
            lblSub.ForeColor = Pal.Sub;
            lblSub.BackColor = Color.Transparent;
            lblSub.Location = new Point(24, 40);
            pnlHead.Controls.Add(lblTitle);
            pnlHead.Controls.Add(lblSub);
            Controls.Add(pnlHead);
        }

        protected Panel MakeCard(Padding pad)
        {
            Panel p = new Panel();
            p.BackColor = Pal.Card;
            p.Padding = pad;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                Panel self = (Panel)s;
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, self.Width - 1, self.Height - 1);
                if (r.Width < 8 || r.Height < 8) return;
                using (GraphicsPath gp = Round(r, 10))
                {
                    using (SolidBrush b = new SolidBrush(Pal.Card)) e.Graphics.FillPath(b, gp);
                    using (Pen pen = new Pen(Pal.Line)) e.Graphics.DrawPath(pen, gp);
                }
            };
            return p;
        }

        protected static GraphicsPath Round(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = rad * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected static ListView MakeList()
        {
            ListView lv = new ListView();
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.BorderStyle = BorderStyle.None;
            lv.BackColor = Pal.Card;
            lv.ForeColor = Pal.Text;
            lv.Font = new Font("Microsoft YaHei", 9F);
            lv.Dock = DockStyle.Fill;
            lv.GridLines = false;
            return lv;
        }

        protected static GButton MakeBtn(string text, bool primary)
        {
            GButton b = new GButton(text);
            b.Kind = primary ? 1 : 0;
            b.Height = 32;
            b.Width = 92;
            return b;
        }

        protected static void FillRows(ListView lv, List<string[]> rows)
        {
            lv.BeginUpdate();
            string keep = lv.SelectedItems.Count > 0 ? lv.SelectedItems[0].Text : null;
            lv.Items.Clear();
            foreach (string[] cols in rows)
            {
                ListViewItem it = new ListViewItem(cols[0]);
                for (int i = 1; i < cols.Length; i++) it.SubItems.Add(cols[i]);
                lv.Items.Add(it);
                if (keep != null && cols[0] == keep) it.Selected = true;
            }
            lv.EndUpdate();
        }
    }

    // ════════════ 操作审计 / 修复记录 查看器 ════════════
    internal class AuditForm : OpsForm
    {
        ListView lv;
        TextBox txt;
        ComboBox cboCat;
        Label lblCount;
        List<AuditRec> all = new List<AuditRec>();
        string fixedCat;

        public AuditForm(string catFilter)
            : base(string.IsNullOrEmpty(catFilter) ? "操作审计" : (catFilter + "记录"),
                   string.IsNullOrEmpty(catFilter)
                       ? "高风险操作留痕（删除共享 / 用户组 / 驱动 / 注册表 / 修复执行），可筛选、导出与清空"
                       : "按时间倒序记录该模块每次执行的项目、结果与耗时；高风险操作统一留痕",
                   new Size(1000, 640))
        {
            fixedCat = catFilter;

            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 50;
            bar.BackColor = Pal.Bg;
            bar.Padding = new Padding(18, 8, 18, 0);

            txt = new TextBox();
            txt.SetBounds(0, 8, 260, 28);
            txt.BorderStyle = BorderStyle.FixedSingle;
            txt.Font = Pal.FontUI(9.5F, FontStyle.Regular);
            txt.TextChanged += delegate { Apply(); };

            cboCat = new ComboBox();
            cboCat.DropDownStyle = ComboBoxStyle.DropDownList;
            cboCat.SetBounds(270, 8, 150, 28);
            cboCat.Font = Pal.FontUI(9.5F, FontStyle.Regular);
            cboCat.Visible = string.IsNullOrEmpty(fixedCat);
            cboCat.SelectedIndexChanged += delegate { Apply(); };

            lblCount = new Label();
            lblCount.AutoSize = false;
            lblCount.TextAlign = ContentAlignment.MiddleRight;
            lblCount.ForeColor = Pal.Sub;
            lblCount.BackColor = Color.Transparent;
            lblCount.Font = Pal.FontUI(9F, FontStyle.Regular);
            lblCount.SetBounds(600, 11, 380, 22);
            lblCount.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            bar.Controls.Add(txt);
            bar.Controls.Add(cboCat);
            bar.Controls.Add(lblCount);
            bar.Resize += delegate { lblCount.Left = Math.Max(420, bar.Width - 398); };

            Panel card = MakeCard(new Padding(1, 1, 1, 1));
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(18);

            Panel wrap = new Panel();
            wrap.Dock = DockStyle.Fill;
            wrap.Padding = new Padding(18, 8, 18, 0);
            wrap.BackColor = Pal.Bg;
            card.Dock = DockStyle.Fill;
            wrap.Controls.Add(card);

            lv = MakeList();
            lv.Columns.Add("时间", 140);
            lv.Columns.Add("大类", 86);
            lv.Columns.Add("操作", 150);
            lv.Columns.Add("对象", 240);
            lv.Columns.Add("结果", 56);
            lv.Columns.Add("详情", 380);
            card.Controls.Add(lv);

            Panel foot = new Panel();
            foot.Dock = DockStyle.Bottom;
            foot.Height = 58;
            foot.BackColor = Pal.Bg;

            GButton bExp = MakeBtn("导出 CSV", false);
            bExp.SetBounds(18, 13, 100, 32);
            bExp.Click += delegate
            {
                try
                {
                    string f = OpsAudit.ExportCsv();
                    Dlg.Show(this, "已导出到：\r\n" + f, "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    OpsEnv.OpenInShell(Path.GetDirectoryName(f));
                }
                catch (Exception ex) { Dlg.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };

            GButton bClear = MakeBtn("清空记录", false);
            bClear.SetBounds(126, 13, 100, 32);
            bClear.Kind = 2;
            bClear.Click += delegate
            {
                if (Dlg.Show(this, "确定清空全部审计记录吗？\r\n\r\n文件：" + OpsAudit.LogPath + "\r\n清空后不可恢复。",
                    "清空审计记录", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                OpsAudit.Clear();
                LoadData();
            };

            GButton bClose = MakeBtn("关闭", false);
            bClose.SetBounds(234, 13, 84, 32);
            bClose.Click += delegate { Close(); };

            GButton bOpen = MakeBtn("打开文件夹", false);
            bOpen.SetBounds(326, 13, 108, 32);
            bOpen.Click += delegate { OpsEnv.OpenInShell(OpsEnv.LogDir); };

            foot.Controls.Add(bExp);
            foot.Controls.Add(bClear);
            foot.Controls.Add(bOpen);
            foot.Controls.Add(bClose);

            Controls.Add(wrap);
            Controls.Add(foot);
            Controls.Add(bar);
            base.Load += delegate { LoadData(); };
        }

        void LoadData()
        {
            all = OpsAudit.Read();
            if (!string.IsNullOrEmpty(fixedCat))
            {
                List<AuditRec> keep = new List<AuditRec>();
                foreach (AuditRec r in all)
                    if (r.Cat == fixedCat) keep.Add(r);
                all = keep;
            }
            else
            {
                cboCat.Items.Clear();
                cboCat.Items.Add("全部分类");
                List<string> cats = new List<string>();
                foreach (AuditRec r in all)
                    if (!cats.Contains(r.Cat)) cats.Add(r.Cat);
                foreach (string c in cats) cboCat.Items.Add(c);
                cboCat.SelectedIndex = 0;
            }
            Apply();
        }

        void Apply()
        {
            string q = txt.Text.Trim();
            string cat = (cboCat.Visible && cboCat.SelectedIndex > 0) ? cboCat.SelectedItem.ToString() : null;
            List<string[]> rows = new List<string[]>();
            foreach (AuditRec r in all)
            {
                if (cat != null && r.Cat != cat) continue;
                if (q.Length > 0)
                {
                    string blob = (r.Action + " " + r.Target + " " + r.Detail + " " + r.Cat + " " + r.Result).ToLower();
                    if (blob.IndexOf(q.ToLower(), StringComparison.Ordinal) < 0) continue;
                }
                rows.Add(new string[] {
                    r.Time.ToString("MM-dd HH:mm:ss"), r.Cat, r.Action, r.Target, r.Result, r.Detail });
            }
            FillRows(lv, rows);
            lblCount.Text = "共 " + rows.Count + " 条记录";
        }
    }

    // ════════════ 任务中心 ════════════
    internal class TaskCenterForm : OpsForm
    {
        ListView lv;
        Label lblTip;
        Timer timer;

        public TaskCenterForm()
            : base("任务中心", "长任务统一登记：采集日志 / 驱动导出与还原 / 一键体检 / 批量清理都会记录在这里",
                   new Size(920, 600))
        {
            Panel wrap = new Panel();
            wrap.Dock = DockStyle.Fill;
            wrap.Padding = new Padding(18, 8, 18, 0);
            wrap.BackColor = Pal.Bg;

            Panel card = MakeCard(new Padding(1, 1, 1, 1));
            card.Dock = DockStyle.Fill;

            lv = MakeList();
            lv.Columns.Add("开始时间", 140);
            lv.Columns.Add("任务", 220);
            lv.Columns.Add("状态", 72);
            lv.Columns.Add("耗时", 80);
            lv.Columns.Add("说明", 380);
            card.Controls.Add(lv);
            wrap.Controls.Add(card);

            Panel foot = new Panel();
            foot.Dock = DockStyle.Bottom;
            foot.Height = 58;
            foot.BackColor = Pal.Bg;

            lblTip = new Label();
            lblTip.AutoSize = false;
            lblTip.ForeColor = Pal.Sub;
            lblTip.BackColor = Color.Transparent;
            lblTip.Font = Pal.FontUI(9F, FontStyle.Regular);
            lblTip.TextAlign = ContentAlignment.MiddleLeft;
            lblTip.SetBounds(18, 18, 460, 22);

            GButton bClear = MakeBtn("清空历史", false);
            bClear.SetBounds(ClientSize.Width - 300, 13, 100, 32);
            bClear.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bClear.Kind = 2;
            bClear.Click += delegate
            {
                if (Dlg.Show(this, "确定清空任务历史吗？（不影响正在进行的任务）", "清空任务历史",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                OpsTask.ClearHistory();
                Refresh2();
            };

            GButton bClose = MakeBtn("关闭", false);
            bClose.SetBounds(ClientSize.Width - 192, 13, 84, 32);
            bClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bClose.Click += delegate { Close(); };

            GButton bOpen = MakeBtn("任务日志", false);
            bOpen.SetBounds(ClientSize.Width - 100, 13, 84, 32);
            bOpen.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bOpen.Click += delegate { OpsEnv.OpenInShell(OpsTask.LogPath); };

            foot.Controls.Add(lblTip);
            foot.Controls.Add(bClear);
            foot.Controls.Add(bOpen);
            foot.Controls.Add(bClose);

            Controls.Add(wrap);
            Controls.Add(foot);

            timer = new Timer();
            timer.Interval = 1000;
            timer.Tick += delegate { Refresh2(); };
            Load += delegate { Refresh2(); timer.Start(); };
            FormClosed += delegate { timer.Stop(); };
        }

        void Refresh2()
        {
            List<TaskRec> show = new List<TaskRec>();
            List<TaskRec> live = OpsTask.Snapshot();
            show.AddRange(live);
            show.AddRange(OpsTask.History(200));

            List<string[]> rows = new List<string[]>();
            foreach (TaskRec r in show)
            {
                string cost = r.Running ? "进行中…" : (r.Seconds < 60
                    ? r.Seconds.ToString("0.0") + " 秒"
                    : (r.Seconds / 60).ToString("0.0") + " 分");
                rows.Add(new string[] {
                    r.Start.ToString("MM-dd HH:mm:ss"), r.Name, r.Status, cost, r.Note == null ? "" : r.Note });
            }
            FillRows(lv, rows);
            lblTip.Text = "进行中 " + live.Count + " 个 · 历史 " + (show.Count - live.Count) + " 条";
        }
    }

    // ════════════ 通用勾选清单（批量删除 / 清理共用）════════════
    internal class OpsPickForm : OpsForm
    {
        ListView lv;
        public List<int> CheckedIndexes = new List<int>();

        public OpsPickForm(string title, string sub, string okText,
                           string[] headers, int[] widths, List<string[]> rows)
            : base(title, sub, new Size(880, 560))
        {
            Panel wrap = new Panel();
            wrap.Dock = DockStyle.Fill;
            wrap.Padding = new Padding(18, 8, 18, 0);
            wrap.BackColor = Pal.Bg;

            Panel card = MakeCard(new Padding(1, 1, 1, 1));
            card.Dock = DockStyle.Fill;

            lv = MakeList();
            lv.CheckBoxes = true;
            for (int i = 0; i < headers.Length; i++)
                lv.Columns.Add(headers[i], i < widths.Length ? widths[i] : 120);
            foreach (string[] cols in rows)
            {
                ListViewItem it = new ListViewItem(cols[0]);
                for (int i = 1; i < cols.Length; i++) it.SubItems.Add(cols[i]);
                it.Checked = true;
                lv.Items.Add(it);
            }
            card.Controls.Add(lv);
            wrap.Controls.Add(card);

            Panel foot = new Panel();
            foot.Dock = DockStyle.Bottom;
            foot.Height = 58;
            foot.BackColor = Pal.Bg;

            GButton bAll = MakeBtn("全选", false);
            bAll.SetBounds(18, 13, 76, 32);
            bAll.Click += delegate { foreach (ListViewItem it in lv.Items) it.Checked = true; };

            GButton bNone = MakeBtn("全不选", false);
            bNone.SetBounds(102, 13, 76, 32);
            bNone.Click += delegate { foreach (ListViewItem it in lv.Items) it.Checked = false; };

            GButton bOk = MakeBtn(okText, true);
            bOk.SetBounds(ClientSize.Width - 220, 13, 120, 32);
            bOk.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bOk.Click += delegate
            {
                CheckedIndexes.Clear();
                for (int i = 0; i < lv.Items.Count; i++)
                    if (lv.Items[i].Checked) CheckedIndexes.Add(i);
                if (CheckedIndexes.Count == 0)
                {
                    Dlg.Show(this, "请至少勾选一项。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                DialogResult = DialogResult.OK;
                Close();
            };

            GButton bCancel = MakeBtn("取消", false);
            bCancel.SetBounds(ClientSize.Width - 92, 13, 76, 32);
            bCancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            foot.Controls.Add(bAll);
            foot.Controls.Add(bNone);
            foot.Controls.Add(bOk);
            foot.Controls.Add(bCancel);

            Controls.Add(wrap);
            Controls.Add(foot);
            AcceptButton = bOk;
            CancelButton = bCancel;
        }
    }

    // ════════════ 配置导入导出入口 ════════════
    internal class ConfigHubForm : OpsForm
    {
        public ConfigHubForm()
            : base("配置导入导出", "把收藏模块 / IP 台账 / USB 白名单 / hosts 方案 打包成一个 .opsconfig，便于多台机器统一部署",
                   new Size(620, 296))
        {
            Label tip = new Label();
            tip.AutoSize = false;
            tip.ForeColor = Pal.Sub;
            tip.BackColor = Color.Transparent;
            tip.Font = Pal.FontUI(9F, FontStyle.Regular);
            tip.Text = "导出：把本机 data 目录下的配置打包成一个文件。\r\n" +
                       "导入：覆盖到本机 data 目录，覆盖前会自动备份旧配置到 logs\\配置备份\\。\r\n" +
                       "包含：收藏模块、IP 台账、USB 白名单与端口绑定、USB 历史、hosts 方案（profiles）。";
            tip.SetBounds(24, 14, 570, 80);

            GButton bExp = MakeBtn("导出配置包…", true);
            bExp.SetBounds(24, 108, 168, 38);
            bExp.Click += delegate { ConfigBundle.Export(this); };

            GButton bImp = MakeBtn("导入配置包…", false);
            bImp.SetBounds(204, 108, 168, 38);
            bImp.Click += delegate { ConfigBundle.Import(this); };

            GButton bDir = MakeBtn("打开数据目录", false);
            bDir.SetBounds(384, 108, 128, 38);
            bDir.Click += delegate { OpsEnv.OpenInShell(OpsEnv.DataDir); };

            GButton bClose = MakeBtn("关闭", false);
            bClose.SetBounds(ClientSize.Width - 108, ClientSize.Height - 58, 84, 34);
            bClose.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            bClose.Click += delegate { Close(); };

            Controls.Add(tip);
            Controls.Add(bExp);
            Controls.Add(bImp);
            Controls.Add(bDir);
            Controls.Add(bClose);
        }
    }

    // ════════════ ③ 一键体检 ════════════
    internal static class Checkup
    {
        class Item
        {
            public string Group = "";
            public string Name = "";
            public string Value = "";
            public int Level;          // 0 正常 / 1 注意 / 2 异常
            public string Tip = "";
        }

        static string Svc(string name)
        {
            try
            {
                using (ServiceController sc = new ServiceController(name))
                    return sc.Status.ToString();
            }
            catch { return "未知"; }
        }

        static bool IsRunning(string name)
        {
            return Svc(name).IndexOf("Running", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // v6.8：体检改为后台执行，检查期间界面不假死（B22）
        // v10.9：等待窗改为非模态——体检/修复进行中可以直接切到其他模块继续操作，不再锁住主界面
        static volatile bool _running;

        public static void Run(IWin32Window owner)
        {
            if (_running)
            {
                Dlg.Show(owner, "已有一次一键体检正在进行，请等它结束后再试。\r\n\r\n" +
                    "体检不会锁界面，期间可以正常切换到其他模块操作。", "一键体检",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Form f = owner as Form;
            _running = true;
            List<Item> items = null;
            string err = null;
            BusyForm busy = new BusyForm("一键体检", "正在后台检查共享、打印、网络、日志、驱动与磁盘…\r\n此窗口不再锁定界面，可以切到其他模块继续操作。");
            Async2.Run(busy, delegate
            {
                try { items = Collect(); } catch (Exception ex) { err = ex.Message; }
            }, delegate
            {
                _running = false;
                try { busy.Close(); } catch { }
                if (f != null && f.IsDisposed) return;
                if (err != null)
                {
                    Dlg.Show(owner, "体检过程中出错：\r\n" + err, "一键体检", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                Finish(owner, items);
            });
            try
            {
                if (f != null && !f.IsDisposed) busy.Show(f);
                else busy.Show();
            }
            catch { }
        }

        static List<Item> Collect()
        {
            List<Item> items = new List<Item>();
            try
            {
                // 1 权限
                Item a = new Item();
                a.Group = "运行环境";
                a.Name = "管理员权限";
                a.Value = Sys.IsAdmin ? "已提权" : "普通权限";
                a.Level = Sys.IsAdmin ? 0 : 1;
                a.Tip = Sys.IsAdmin ? "删除共享、用户组、驱动等操作可正常执行。" : "部分删除 / 修复操作会弹 UAC 或被拒绝，建议以管理员身份运行。";
                items.Add(a);

                // 2 共享服务
                Item s = new Item();
                s.Group = "共享";
                s.Name = "Server 共享服务（LanmanServer）";
                string srvState = Svc("LanmanServer");      // v10.6：只查一次，避免同一服务重复查询拖慢体检
                bool srvUp = srvState.IndexOf("Running", StringComparison.OrdinalIgnoreCase) >= 0;
                s.Value = srvState;
                s.Level = srvUp ? 0 : 2;
                s.Tip = srvUp ? "共享功能可用。" : "共享服务未运行，局域网无法访问本机共享。";
                items.Add(s);

                // 3 共享数量
                int total = 0, inUse = 0;
                string shareErr = null;
                try
                {
                    List<ShareManager.ShareInfo> shares = ShareManager.ShareService.EnumShares();
                    foreach (ShareManager.ShareInfo sh in shares)
                    {
                        if (sh.Name.Length == 0) continue;
                        if (sh.Name.EndsWith("$")) continue;
                        total++;
                        if (sh.CurrentUses > 0) inUse++;
                    }
                }
                catch (Exception ex) { shareErr = ex.Message; }
                Item s2 = new Item();
                s2.Group = "共享";
                s2.Name = "共享文件夹";
                s2.Value = shareErr == null ? (total + " 个（正在使用 " + inUse + " 个）") : "读取失败";
                s2.Level = shareErr != null ? 2 : 0;
                s2.Tip = shareErr != null ? shareErr : (total == 0 ? "本机还没有共享，可在「共享管家」里新建。" : "共享列表可正常枚举。");
                items.Add(s2);

                // 4 打印后台
                Item p = new Item();
                p.Group = "打印";
                p.Name = "打印后台服务（Spooler）";
                string spoolState = Svc("Spooler");
                bool spoolUp = spoolState.IndexOf("Running", StringComparison.OrdinalIgnoreCase) >= 0;
                p.Value = spoolState;
                p.Level = spoolUp ? 0 : 2;
                p.Tip = spoolUp ? "打印功能可用。" : "打印服务未运行，打印与共享打印机都会失败。";
                items.Add(p);

                // 5 打印机数量
                int printers = 0;
                try { printers = System.Drawing.Printing.PrinterSettings.InstalledPrinters.Count; } catch { }
                Item p2 = new Item();
                p2.Group = "打印";
                p2.Name = "已安装打印机";
                p2.Value = printers + " 台";
                p2.Level = printers > 0 ? 0 : 1;
                p2.Tip = printers > 0 ? "驱动与队列正常。" : "没有检测到打印机，可在「打印雷达」里添加。";
                items.Add(p2);

                // 6 USB 白名单
                int wl = 0, hist = 0;
                try
                {
                    string f = Path.Combine(OpsEnv.DataDir, "whitelist.txt");
                    if (File.Exists(f))
                        foreach (string line in File.ReadAllLines(f))
                            if (line.Trim().Length > 0 && !line.TrimStart().StartsWith("#")) wl++;
                    string hf = Path.Combine(OpsEnv.DataDir, "history.csv");
                    if (File.Exists(hf))
                    {
                        string[] hl = File.ReadAllLines(hf);
                        hist = Math.Max(0, hl.Length - 1);
                    }
                }
                catch { }
                Item u = new Item();
                u.Group = "USB";
                u.Name = "USB 白名单";
                u.Value = wl + " 条（历史记录 " + hist + " 条）";
                u.Level = wl > 0 ? 0 : 1;
                u.Tip = wl > 0 ? "插入未登记设备会产生告警。" : "白名单为空时不产生告警，建议把常用 U 盘加入白名单。";
                items.Add(u);

                // 7 网络连通
                Item n = new Item();
                n.Group = "网络";
                n.Name = "默认网关连通性";
                string gw = Gateway();
                if (gw == null)
                {
                    n.Value = "未找到默认网关";
                    n.Level = 2;
                    n.Tip = "本机没有默认网关，检查网线 / 无线连接。";
                }
                else
                {
                    bool ok = Ping(gw);
                    n.Value = gw + (ok ? " 可达" : " 不通");
                    n.Level = ok ? 0 : 2;
                    n.Tip = ok ? "内网出口正常。" : "网关不通，可能是网线、IP 配置或交换机问题。";
                }
                items.Add(n);

                // 8 DNS 解析
                Item d = new Item();
                d.Group = "网络";
                d.Name = "DNS 解析（localhost）";
                bool dnsOk = false;
                try { System.Net.IPHostEntry he = System.Net.Dns.GetHostEntry("localhost"); dnsOk = he != null; } catch { }
                d.Value = dnsOk ? "正常" : "失败";
                d.Level = dnsOk ? 0 : 1;
                d.Tip = dnsOk ? "域名解析服务可用。" : "DNS 解析异常，访问网页可能失败。";
                items.Add(d);

                // 9 日志健康
                Item l = new Item();
                l.Group = "日志";
                l.Name = "日志哨兵采集数据";
                string latest = Path.Combine(OpsEnv.DataDir, "latest.js");
                int errCnt = 0;
                bool hasLog = File.Exists(latest);
                if (hasLog)
                {
                    try
                    {
                        string txt2 = File.ReadAllText(latest);
                        errCnt = Regex.Matches(txt2, "\"(严重|错误)\"").Count;
                    }
                    catch { }
                }
                l.Value = hasLog ? ("已采集 · 严重/错误 " + errCnt + " 条") : "尚未采集";
                l.Level = !hasLog ? 1 : (errCnt > 30 ? 2 : (errCnt > 5 ? 1 : 0));
                l.Tip = !hasLog ? "还没有采集系统日志，可到「日志哨兵」点「采集并分析」。"
                    : (errCnt > 30 ? "错误事件偏多，建议打开完整报告按问题分组排查。" : "日志量正常。");
                items.Add(l);

                // 10 驱动备份
                int pkgs = 0;
                long pkSize = 0;
                foreach (string dir in DriverRoots())
                {
                    try
                    {
                        foreach (string sub in Directory.GetDirectories(dir, "驱动备份_*"))
                        {
                            pkgs++;
                            pkSize += OpsEnv.DirSize(sub);
                        }
                    }
                    catch { }
                    try
                    {
                        foreach (string z in Directory.GetFiles(dir, "驱动备份_*.zip"))
                        {
                            pkgs++;
                            try { pkSize += new FileInfo(z).Length; } catch { }
                        }
                    }
                    catch { }
                }
                Item dv = new Item();
                dv.Group = "驱动";
                dv.Name = "驱动备份包";
                dv.Value = pkgs + " 个（" + OpsEnv.SizeText(pkSize) + "）";
                dv.Level = pkgs > 0 ? 0 : 1;
                dv.Tip = pkgs > 0 ? "已留有驱动备份，可用于重装后恢复。" : "还没有驱动备份，建议在「驱动备份」里导出一次。";
                items.Add(dv);

                // 11 磁盘空间
                foreach (DriveInfo di in DriveInfo.GetDrives())
                {
                    if (!di.IsReady) continue;
                    if (di.DriveType != DriveType.Fixed) continue;
                    Item di2 = new Item();
                    di2.Group = "磁盘";
                    di2.Name = di.Name.TrimEnd('\\') + " 剩余空间";
                    double freePct = di.TotalSize == 0 ? 0 : di.AvailableFreeSpace * 100.0 / di.TotalSize;
                    di2.Value = OpsEnv.SizeText(di.AvailableFreeSpace) + " / " + OpsEnv.SizeText(di.TotalSize) +
                                "（" + freePct.ToString("0") + "%）";
                    di2.Level = freePct < 8 ? 2 : (freePct < 18 ? 1 : 0);
                    di2.Tip = freePct < 8 ? "剩余空间过小，系统更新与驱动安装可能失败。"
                        : (freePct < 18 ? "空间偏紧，建议清理临时文件与旧备份。" : "空间充足。");
                    items.Add(di2);
                }

                // 12 注册表备份
                int regCnt = 0;
                try
                {
                    string rb = Path.Combine(OpsEnv.DataDir, "regbackup");
                    if (Directory.Exists(rb)) regCnt = Directory.GetFiles(rb, "*.reg").Length;
                }
                catch { }
                Item rg = new Item();
                rg.Group = "注册表";
                rg.Name = "注册表自动备份";
                rg.Value = regCnt + " 个 .reg";
                rg.Level = 0;
                rg.Tip = regCnt == 0 ? "还没有备份；首次修改注册表时会自动备份。" : "修改前会自动备份，可随时回滚。";
                items.Add(rg);
            }
            catch (Exception ex)
            {
                throw new Exception(ex.Message, ex);
            }
            return items;
        }

        static void Finish(IWin32Window owner, List<Item> items)
        {
            string id = OpsTask.Begin("一键体检");
            int score = 100;
            foreach (Item it in items)
            {
                if (it.Level == 2) score -= 12;
                else if (it.Level == 1) score -= 5;
            }
            if (score < 0) score = 0;

            string file = null;
            try { file = WriteHtml(items, score); } catch (Exception ex) { Debug.WriteLine(ex.Message); }

            OpsTask.End(id, true, "得分 " + score + " 分" + (file == null ? "" : "，报告已生成"));
            OpsAudit.Write("体检", "一键体检", Environment.MachineName, true, "得分 " + score + " 分" + (file == null ? "" : "，报告 " + Path.GetFileName(file)));

            // v10.6：报告不再在弹窗之前同步拉起浏览器（冷启动浏览器要好几秒，体检看起来“很慢”），
            //        先给结论，再后台打开报告。
            string toOpen = file;
            if (toOpen != null)
            {
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try { System.Threading.Thread.Sleep(120); OpsEnv.OpenInShell(toOpen); }
                    catch { }
                });
            }

            int bad = 0, warn = 0;
            foreach (Item it in items)
            {
                if (it.Level == 2) bad++;
                else if (it.Level == 1) warn++;
            }
            Dlg.Show(owner, "体检完成，健康评分 " + score + " 分。\r\n\r\n异常 " + bad + " 项 · 注意 " + warn + " 项 · 共检查 " + items.Count + " 项"
                + (file == null ? "" : "\r\n\r\n报告已生成，随后会自动在浏览器中打开：\r\n" + file),
                "一键体检", MessageBoxButtons.OK,
                bad > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        static IEnumerable<string> DriverRoots()
        {
            yield return Path.Combine(OpsEnv.DataDir, "driverbackup");
            yield return OpsEnv.ExeDir;
        }

        static string Gateway()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (GatewayIPAddressInformation g in ni.GetIPProperties().GatewayAddresses)
                    {
                        if (g.Address == null) continue;
                        string s = g.Address.ToString();
                        if (s == "0.0.0.0") continue;
                        return s;
                    }
                }
            }
            catch { }
            return null;
        }

        static bool Ping(string host)
        {
            try
            {
                using (System.Net.NetworkInformation.Ping p = new System.Net.NetworkInformation.Ping())
                {
                    PingReply r = p.Send(host, 700);
                    return r != null && r.Status == IPStatus.Success;
                }
            }
            catch { return false; }
        }

        static string H(string s)
        {
            if (s == null) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        static string WriteHtml(List<Item> items, int score)
        {
            OpsEnv.Ensure(OpsEnv.DataDir);
            string file = Path.Combine(OpsEnv.DataDir, "体检报告_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".html");

            int bad = 0, warn = 0, ok = 0;
            foreach (Item it in items)
            {
                if (it.Level == 2) bad++;
                else if (it.Level == 1) warn++;
                else ok++;
            }
            string tone = score >= 85 ? "#169670" : (score >= 65 ? "#C68320" : "#D34B4B");

            StringBuilder sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">");
            sb.Append("<title>运维总管 · 一键体检报告</title><style>");
            sb.Append("body{margin:0;background:#F5F6F8;color:#181A20;font:14px/1.7 'Microsoft YaHei',sans-serif}");
            sb.Append(".wrap{max-width:980px;margin:0 auto;padding:28px 22px 50px}");
            sb.Append(".hero{background:#fff;border:1px solid #E5E7EC;border-radius:14px;padding:22px 24px;display:flex;align-items:center;gap:24px}");
            sb.Append(".score{font-size:46px;font-weight:700;color:").Append(tone).Append(";line-height:1}");
            sb.Append(".score small{font-size:14px;color:#80848E;font-weight:400}");
            sb.Append(".meta{color:#80848E;font-size:12.5px}");
            sb.Append(".kpis{display:flex;gap:12px;margin:16px 0 4px}");
            sb.Append(".kpi{flex:1;background:#fff;border:1px solid #E5E7EC;border-radius:12px;padding:14px 16px}");
            sb.Append(".kpi b{display:block;font-size:22px;margin-top:2px}");
            sb.Append("h2{font-size:15px;margin:26px 0 10px}");
            sb.Append(".card{background:#fff;border:1px solid #E5E7EC;border-radius:12px;overflow:hidden}");
            sb.Append("table{width:100%;border-collapse:collapse}");
            sb.Append("th,td{text-align:left;padding:10px 14px;border-bottom:1px solid #F0F1F4;font-size:13px;vertical-align:top}");
            sb.Append("th{background:#F7F8FA;color:#80848E;font-weight:600}");
            sb.Append("tr:last-child td{border-bottom:none}");
            sb.Append(".dot{display:inline-block;width:8px;height:8px;border-radius:50%;margin-right:7px}");
            sb.Append(".g{background:#169670}.y{background:#C68320}.r{background:#D34B4B}");
            sb.Append(".tip{color:#80848E}");
            sb.Append(".foot{margin-top:22px;color:#9AA0AA;font-size:12px;text-align:center}");
            sb.Append("@media print{body{background:#fff}.card,.hero,.kpi{break-inside:avoid}}");
            sb.Append("</style></head><body><div class=\"wrap\">");

            sb.Append("<div class=\"hero\"><div><div class=\"score\">").Append(score).Append("<small> / 100</small></div>");
            sb.Append("<div class=\"meta\">健康评分</div></div><div style=\"flex:1\">");
            sb.Append("<div style=\"font-size:19px;font-weight:700\">运维总管 · 一键体检报告</div>");
            sb.Append("<div class=\"meta\">").Append(H(Environment.MachineName)).Append(" · ")
              .Append(H(Environment.UserName)).Append(" · ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
              .Append(" · OpsMaster ").Append(OpsEnv.Ver).Append("</div></div></div>");

            sb.Append("<div class=\"kpis\">");
            sb.Append("<div class=\"kpi\"><span class=\"meta\">正常</span><b style=\"color:#169670\">").Append(ok).Append("</b></div>");
            sb.Append("<div class=\"kpi\"><span class=\"meta\">注意</span><b style=\"color:#C68320\">").Append(warn).Append("</b></div>");
            sb.Append("<div class=\"kpi\"><span class=\"meta\">异常</span><b style=\"color:#D34B4B\">").Append(bad).Append("</b></div>");
            sb.Append("<div class=\"kpi\"><span class=\"meta\">检查项</span><b>").Append(items.Count).Append("</b></div>");
            sb.Append("</div>");

            string lastGroup = null;
            for (int i = 0; i < items.Count; i++)
            {
                Item it = items[i];
                if (it.Group != lastGroup)
                {
                    if (lastGroup != null) sb.Append("</table></div>");
                    sb.Append("<h2>").Append(H(it.Group)).Append("</h2><div class=\"card\"><table>");
                    sb.Append("<thead><tr><th style=\"width:34%\">检查项</th><th style=\"width:24%\">结果</th><th>说明与建议</th></tr></thead><tbody>");
                    lastGroup = it.Group;
                }
                string cls = it.Level == 2 ? "r" : (it.Level == 1 ? "y" : "g");
                sb.Append("<tr><td><span class=\"dot ").Append(cls).Append("\"></span>").Append(H(it.Name)).Append("</td>");
                sb.Append("<td>").Append(H(it.Value)).Append("</td>");
                sb.Append("<td class=\"tip\">").Append(H(it.Tip)).Append("</td></tr>");
            }
            if (lastGroup != null) sb.Append("</tbody></table></div>");

            sb.Append("<div class=\"foot\">本报告由 运维总管 OpsMaster 生成 · 仅用于本机自检参考</div>");
            sb.Append("</div></body></html>");

            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            return file;
        }
    }

    // ════════════ ④ 配置导入导出（.opsconfig）════════════
    internal static class ConfigBundle
    {
        static readonly string[] Files = new string[] {
            @"data\收藏模块.txt",
            @"data\ipbook.tsv",
            @"data\whitelist.txt",
            @"data\port-bindings.txt",
            @"data\history.csv",
            @"data\settings.ini"
        };

        static readonly string[] Dirs = new string[] { @"data\profiles" };

        public static void Export(IWin32Window owner)
        {
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "导出配置包（收藏 / IP 台账 / USB 白名单 / hosts 方案）";
                dlg.Filter = "运维总管配置包 (*.opsconfig)|*.opsconfig";
                dlg.FileName = "OpsMaster配置_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyyMMdd") + ".opsconfig";
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;

                string id = OpsTask.Begin("导出配置包");
                try
                {
                    List<string> added = new List<string>();
                    using (FileStream fs = new FileStream(dlg.FileName, FileMode.Create))
                    using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Create))
                    {
                        foreach (string rel in Files)
                        {
                            string src = Path.Combine(OpsEnv.ExeDir, rel);
                            if (!File.Exists(src)) continue;
                            ZipArchiveEntry e = za.CreateEntry(rel.Replace('\\', '/'));
                            using (Stream os2 = e.Open())
                            using (FileStream ins = File.OpenRead(src))
                                ins.CopyTo(os2);
                            added.Add(rel);
                        }
                        foreach (string relDir in Dirs)
                        {
                            string dir = Path.Combine(OpsEnv.ExeDir, relDir);
                            if (!Directory.Exists(dir)) continue;
                            foreach (string f in Directory.GetFiles(dir))
                            {
                                string rel = relDir + "\\" + Path.GetFileName(f);
                                ZipArchiveEntry e = za.CreateEntry(rel.Replace('\\', '/'));
                                using (Stream os2 = e.Open())
                                using (FileStream ins = File.OpenRead(f))
                                    ins.CopyTo(os2);
                                added.Add(rel);
                            }
                        }
                        ZipArchiveEntry m = za.CreateEntry("opsconfig.txt");
                        using (StreamWriter w = new StreamWriter(m.Open(), new UTF8Encoding(true)))
                        {
                            w.WriteLine("运维总管 OpsMaster 配置包");
                            w.WriteLine("版本：" + OpsEnv.Ver);
                            w.WriteLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                            w.WriteLine("机器：" + Environment.MachineName);
                            w.WriteLine("文件：");
                            foreach (string s in added) w.WriteLine("  " + s);
                        }
                    }
                    OpsTask.End(id, true, "已导出 " + (added.Count + 1) + " 个文件");
                    OpsAudit.Write("配置", "导出配置包", Path.GetFileName(dlg.FileName), true, "文件 " + added.Count + " 个");
                    Dlg.Show(owner, "配置包已导出：\r\n" + dlg.FileName + "\r\n\r\n包含 " + added.Count + " 个配置文件。",
                        "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    OpsTask.End(id, false, ex.Message);
                    OpsAudit.Write("配置", "导出配置包", dlg.FileName, false, ex.Message);
                    Dlg.Show(owner, "导出失败：\r\n" + ex.Message, "导出配置包", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        public static void Import(IWin32Window owner)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "导入配置包（会先备份当前配置）";
                dlg.Filter = "运维总管配置包 (*.opsconfig)|*.opsconfig|所有文件 (*.*)|*.*";
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;

                if (Dlg.Show(owner, "将把配置包里的文件覆盖到本机 data 目录：\r\n\r\n" + dlg.FileName +
                    "\r\n\r\n覆盖前会自动备份当前配置到 logs\\配置备份\\。是否继续？",
                    "导入配置", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                string id = OpsTask.Begin("导入配置包");
                try
                {
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    string bak = Path.Combine(OpsEnv.LogDir, "配置备份", stamp);
                    OpsEnv.Ensure(bak);
                    int n = 0;
                    using (FileStream fs = new FileStream(dlg.FileName, FileMode.Open, FileAccess.Read))
                    using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Read))
                    {
                        foreach (ZipArchiveEntry e in za.Entries)
                        {
                            if (e.FullName.EndsWith("/")) continue;
                            string rel = e.FullName.Replace('/', '\\');
                            if (rel.StartsWith("\\") || rel.Contains("..") || Path.IsPathRooted(rel)) continue;
                            if (rel == "opsconfig.txt") continue;
                            if (rel.IndexOf("data\\", StringComparison.OrdinalIgnoreCase) != 0) continue;
                            string dst = Path.Combine(OpsEnv.ExeDir, rel);
                            OpsEnv.Ensure(Path.GetDirectoryName(dst));
                            if (File.Exists(dst))
                            {
                                string b = Path.Combine(bak, Path.GetFileName(dst));
                                try { File.Copy(dst, b, true); } catch { }
                            }
                            using (Stream ins = e.Open())
                            using (FileStream os2 = new FileStream(dst, FileMode.Create))
                                ins.CopyTo(os2);
                            n++;
                        }
                    }
                    OpsTask.End(id, true, "已导入 " + n + " 个文件，备份在 " + bak);
                    OpsAudit.Write("配置", "导入配置包", Path.GetFileName(dlg.FileName), true, "文件 " + n + " 个，备份 " + stamp);
                    Dlg.Show(owner, "已导入 " + n + " 个配置文件。\r\n\r\n原配置已备份到：\r\n" + bak +
                        "\r\n\r\n部分配置（如 hosts 方案）需重新进入模块才会生效。",
                        "导入完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    OpsTask.End(id, false, ex.Message);
                    OpsAudit.Write("配置", "导入配置包", dlg.FileName, false, ex.Message);
                    Dlg.Show(owner, "导入失败：\r\n" + ex.Message, "导入配置包", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }
}
