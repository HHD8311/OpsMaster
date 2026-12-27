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
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Fusion
{
    // ── 运行目录 / 数据目录 ──
    internal static class OpsEnv
    {
        public static string ExeDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }
        public static string DataDir { get { return Path.Combine(ExeDir, "data"); } }
        public static string LogDir { get { return Path.Combine(ExeDir, "logs"); } }
        public const string Ver = "v11.0";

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

    // ════════════ ③ 系统体检（v11.0 重构：资源体检 + 优化闭环）════════════
    internal static class Checkup
    {
        internal class Item
        {
            public string Group = "";
            public string Name = "";
            public string Value = "";
            public int Level;       // 0 正常 / 1 注意 / 2 异常
            public string Tip = "";
        }

        internal class ActItem
        {
            public string Id, Title, Desc;
            public bool Available, NeedAdmin;
        }

        internal class Advice
        {
            public string Id, Title, Why, EntryType, EntryKey;
            public List<string> Steps = new List<string>();
        }

        internal class DiskInfo { public string Name; public long Total, Free; public int FreePct; public bool IsSystem; }
        internal class GpuInfo { public string Name, Driver; public int MemMB; public double? Util; }
        internal class NetInfo
        {
            public string Name, Ip, Gw, Dns;
            public int SpeedMbps; public long UpBps, DownBps; public int? Ping;
        }
        internal class ProcInfo { public string Name; public int Pid; public double MemMB, CpuPct; }
        internal class PhysDisk { public string Name, MediaType; public long SizeGB; }

        internal class Metrics
        {
            public bool Admin;
            public string Os = "", Uptime = "", BootTime = "";
            public string CpuName = ""; public int Cores; public double CpuUsage = -1;
            public long MemTotal, MemAvail; public int MemLoad; public long CommitTotal, CommitAvail;
            public List<DiskInfo> Disks = new List<DiskInfo>();
            public List<GpuInfo> Gpus = new List<GpuInfo>();
            public List<NetInfo> Nets = new List<NetInfo>();
            public List<ProcInfo> TopMem = new List<ProcInfo>(), TopCpu = new List<ProcInfo>();
            public int Startup;
            public List<PhysDisk> Physical = new List<PhysDisk>();
            public string PowerGuid = "", PowerName = "";
            public bool HibernateOn, FastOn;
            public bool ProxyOn; public string ProxyServer = "";
        }

        internal class Snapshot
        {
            public int Score, Bad, Warn, Good;
            public List<Item> Items = new List<Item>();
            public List<ActItem> Actions = new List<ActItem>();
            public List<Advice> Advice = new List<Advice>();
            public Metrics M = new Metrics();
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct FILETIME { public uint dwLow, dwHigh; }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

        static long Ft(FILETIME f) { return ((long)f.dwHigh << 32) | (long)f.dwLow; }

        static double CpuUsage(int sleepMs)
        {
            FILETIME i1, k1, u1, i2, k2, u2;
            if (!GetSystemTimes(out i1, out k1, out u1)) return -1;
            System.Threading.Thread.Sleep(sleepMs);
            if (!GetSystemTimes(out i2, out k2, out u2)) return -1;
            long idle = Ft(i2) - Ft(i1);
            long kern = Ft(k2) - Ft(k1);
            long user = Ft(u2) - Ft(u1);
            long total = kern + user;
            if (total <= 0) return 0;
            double busy = 100.0 * (total - idle) / total;
            if (busy < 0) busy = 0;
            if (busy > 100) busy = 100;
            return Math.Round(busy, 1);
        }

        static long[] MemStatus()
        {
            MEMORYSTATUSEX m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (!GlobalMemoryStatusEx(ref m)) return new long[] { 0, 0, 0, 0, 0 };
            return new long[] { (long)m.ullTotalPhys, (long)m.ullAvailPhys, (long)m.dwMemoryLoad, (long)m.ullTotalPageFile, (long)m.ullAvailPageFile };
        }

        static volatile bool _running;

        public static void Run(IWin32Window owner) { Run(owner, null); }

        public static void Run(IWin32Window owner, Action<string> openModule)
        {
            if (_running)
            {
                Dlg.Show(owner, "已有一次体检正在进行，请等它结束后再试。\r\n\r\n体检不会锁界面，期间可以正常切换到其他模块操作。", "系统体检", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Form f = owner as Form;
            _running = true;
            Snapshot snap = null;
            string err = null;
            BusyForm busy = new BusyForm("系统体检", "正在采集 CPU、内存、磁盘、显卡与网络指标…\r\n此窗口不锁定界面，可以切到其他模块继续操作。");
            Async2.Run(busy, delegate
            {
                try { snap = Collect(); }
                catch (Exception ex) { err = ex.Message; }
            }, delegate
            {
                _running = false;
                try { busy.Close(); } catch { }
                if (f != null && f.IsDisposed) return;
                if (err != null)
                {
                    Dlg.Show(owner, "体检过程中出错：\r\n" + err, "系统体检", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                Finish(f, snap, openModule);
            });
            try
            {
                if (f != null && !f.IsDisposed) busy.Show(f);
                else busy.Show();
            }
            catch { }
        }

        static void Add(List<Item> list, string group, string name, string value, int level, string tip)
        {
            list.Add(new Item { Group = group, Name = name, Value = value, Level = level, Tip = tip });
        }

        static Snapshot Collect()
        {
            Snapshot s = new Snapshot();
            List<Item> items = s.Items;
            Metrics m = s.M;
            int cores = Environment.ProcessorCount;
            m.Cores = cores;
            m.Admin = Fusion.Sys.IsAdmin;

            // 物理磁盘类型（CIM 初始化慢）：体检一开始就后台启动，末尾最多等 2.5 秒
            Process physProc = null;
            try
            {
                ProcessStartInfo ppsi = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"Get-PhysicalDisk | Select-Object FriendlyName,MediaType,Size | ConvertTo-Json -Compress\"");
                ppsi.UseShellExecute = false;
                ppsi.RedirectStandardOutput = true;
                ppsi.CreateNoWindow = true;
                physProc = Process.Start(ppsi);
            }
            catch { }

            // ── 系统 ──
            string osName = "Windows", displayVer = "", build = "", ubr = "";
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("ProductName");
                        if (v != null) osName = v.ToString();
                        displayVer = Convert.ToString(k.GetValue("DisplayVersion"));
                        build = Convert.ToString(k.GetValue("CurrentBuild"));
                        ubr = Convert.ToString(k.GetValue("UBR"));
                    }
                }
            }
            catch { }
            m.Os = osName + (string.IsNullOrEmpty(displayVer) ? "" : " " + displayVer) +
                   (string.IsNullOrEmpty(build) ? "" : "（内部版本 " + build + (string.IsNullOrEmpty(ubr) ? "" : "." + ubr) + "）");
            uint tick = 0;
            try { tick = (uint)Environment.TickCount; } catch { }
            long upSec = tick / 1000;
            TimeSpan ts = TimeSpan.FromSeconds(upSec);
            m.Uptime = ts.TotalDays >= 1 ? ((int)ts.TotalDays + " 天 " + ts.Hours + " 小时")
                : ts.TotalHours >= 1 ? (ts.Hours + " 小时 " + ts.Minutes + " 分钟")
                : (Math.Max(1, ts.Minutes) + " 分钟");
            m.BootTime = DateTime.Now.AddSeconds(-upSec).ToString("MM-dd HH:mm");
            Add(items, "系统", "操作系统", m.Os, 0, "建议保持 Windows Update 为最新，及时安装安全补丁。");
            Add(items, "系统", "开机运行时长", m.Uptime + "（上次开机 " + m.BootTime + "）", 0, "长时间不关机可在方便时重启一次。");
            Add(items, "系统", "管理员权限", m.Admin ? "已提权" : "普通权限", m.Admin ? 0 : 1,
                m.Admin ? "清理系统目录、电源高级设置等可正常执行。" : "部分清理/修复操作需要管理员权限，建议以管理员身份运行本程序。");

            // ── CPU ──
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (k != null) m.CpuName = Convert.ToString(k.GetValue("ProcessorNameString"));
                }
            }
            catch { }
            m.CpuUsage = CpuUsage(450);
            if (m.CpuUsage >= 0)
            {
                int lv = m.CpuUsage >= 85 ? 2 : (m.CpuUsage >= 70 ? 1 : 0);
                Add(items, "CPU", "处理器占用率", m.CpuUsage.ToString("0.0") + "%（" + cores + " 逻辑核心）", lv,
                    lv == 2 ? "CPU 持续高占用，可能有程序异常，请看下方 TOP 进程。"
                    : lv == 1 ? "CPU 占用偏高，可关闭暂时不用的程序后再观察。" : "CPU 负载正常。");
            }
            else
            {
                Add(items, "CPU", "处理器", m.CpuName + "（" + cores + " 逻辑核心）", 0, "占用率采集不可用。");
            }

            // ── 内存 ──
            long[] mem = MemStatus();
            m.MemTotal = mem[0]; m.MemAvail = mem[1]; m.MemLoad = (int)mem[2];
            m.CommitTotal = mem[3]; m.CommitAvail = mem[4];
            if (m.MemTotal > 0)
            {
                int lv = m.MemLoad >= 90 ? 2 : (m.MemLoad >= 75 ? 1 : 0);
                Add(items, "内存", "物理内存占用", m.MemLoad + "%（" + OpsEnv.SizeText(m.MemTotal - m.MemAvail) + " / " + OpsEnv.SizeText(m.MemTotal) + "）", lv,
                    lv == 2 ? "内存几乎占满，系统会频繁使用虚拟内存导致卡顿，建议关闭大内存程序或加装内存条。"
                    : lv == 1 ? "内存占用偏高，关闭部分不用的程序可改善流畅度。" : "内存充足。");
            }

            // ── 磁盘 ──
            string sysDrive = Environment.GetEnvironmentVariable("SystemDrive");
            if (string.IsNullOrEmpty(sysDrive)) sysDrive = "C:";
            sysDrive = sysDrive.TrimEnd('\\');
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                long total = d.TotalSize, free = d.AvailableFreeSpace;
                if (total <= 0) continue;
                int freePct = (int)Math.Round(free * 100.0 / total);
                bool isSys = d.Name.TrimEnd('\\').Equals(sysDrive, StringComparison.OrdinalIgnoreCase);
                m.Disks.Add(new DiskInfo { Name = d.Name.TrimEnd('\\'), Total = total, Free = free, FreePct = freePct, IsSystem = isSys });
                int lv = freePct < 8 ? 2 : (freePct < 15 ? 1 : 0);
                Add(items, "磁盘", d.Name.TrimEnd('\\') + " 剩余空间", OpsEnv.SizeText(free) + " / " + OpsEnv.SizeText(total) + "（剩 " + freePct + "%）", lv,
                    lv == 2 ? "剩余空间严重不足，更新、休眠文件与虚拟内存都可能失败，请立即清理。"
                    : lv == 1 ? "空间偏紧，建议用「磁盘清理」与「目录管家」清理缓存和大文件。" : "空间充足。");
            }

            // ── 显卡 ──
            try
            {
                using (Microsoft.Win32.RegistryKey baseK = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                {
                    if (baseK != null)
                    {
                        foreach (string sn in baseK.GetSubKeyNames())
                        {
                            using (Microsoft.Win32.RegistryKey k = baseK.OpenSubKey(sn))
                            {
                                if (k == null) continue;
                                string desc = Convert.ToString(k.GetValue("DriverDesc"));
                                if (string.IsNullOrEmpty(desc)) continue;
                                long memMB = 0;
                                object qm = k.GetValue("HardwareInformation.qwMemorySize");
                                if (qm is long) memMB = (long)qm / 1048576;
                                else if (qm is int) memMB = (int)qm / 1048576;
                                GpuInfo g = new GpuInfo { Name = desc, Driver = Convert.ToString(k.GetValue("DriverVersion")), MemMB = (int)memMB };
                                m.Gpus.Add(g);
                                bool basic = desc.IndexOf("Basic Render", StringComparison.OrdinalIgnoreCase) >= 0 || desc.IndexOf("基本显示", StringComparison.Ordinal) >= 0;
                                Add(items, "显卡", desc,
                                    (string.IsNullOrEmpty(g.Driver) ? "驱动版本未知" : "驱动 " + g.Driver) + (g.MemMB > 0 ? " · 显存约 " + g.MemMB + " MB" : ""),
                                    basic ? 1 : 0,
                                    basic ? "当前使用系统基本显示驱动，硬件加速受限，建议安装显卡厂商正式驱动。" : "显卡驱动信息正常；若有花屏/卡顿可检查驱动更新。");
                            }
                        }
                    }
                }
            }
            catch { }

            // ── 网络 ──
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    IPInterfaceProperties props = ni.GetIPProperties();
                    List<string> ips = new List<string>();
                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.")) continue;
                        ips.Add(ip);
                    }
                    if (ips.Count == 0) continue;
                    string gw = "";
                    foreach (GatewayIPAddressInformation g in props.GatewayAddresses)
                    {
                        if (g.Address != null && g.Address.ToString() != "0.0.0.0") { gw = g.Address.ToString(); break; }
                    }
                    List<string> dns = new List<string>();
                    foreach (System.Net.IPAddress d in props.DnsAddresses)
                        if (d.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) dns.Add(d.ToString());
                    IPv4InterfaceStatistics b1 = ni.GetIPv4Statistics();
                    System.Threading.Thread.Sleep(650);
                    IPv4InterfaceStatistics b2 = ni.GetIPv4Statistics();
                    long up = (long)((b2.BytesSent - b1.BytesSent) / 0.65);
                    long down = (long)((b2.BytesReceived - b1.BytesReceived) / 0.65);
                    int? ping = null;
                    if (!string.IsNullOrEmpty(gw))
                    {
                        try
                        {
                            using (System.Net.NetworkInformation.Ping p = new System.Net.NetworkInformation.Ping())
                            {
                                PingReply reply = p.Send(gw, 800);
                                if (reply != null && reply.Status == IPStatus.Success) ping = (int)reply.RoundtripTime;
                            }
                        }
                        catch { }
                    }
                    NetInfo n = new NetInfo
                    {
                        Name = ni.Name, Ip = string.Join(", ", ips.ToArray()), Gw = gw, Dns = string.Join(", ", dns.ToArray()),
                        SpeedMbps = (int)Math.Round(ni.Speed / 1000000.0), UpBps = up, DownBps = down, Ping = ping
                    };
                    m.Nets.Add(n);
                    int plv = 0; string tip = "网络连通正常。";
                    if (string.IsNullOrEmpty(gw)) { plv = 2; tip = "未获取默认网关，检查网线 / 无线连接与 IP 配置。"; }
                    else if (!ping.HasValue) { plv = 2; tip = "网关不通，可能是网线、路由器或 IP 配置问题。"; }
                    else if (ping.Value >= 100) { plv = 1; tip = "网关延迟偏高，可能存在网线质量、路由器负载或无线信号问题。"; }
                    Add(items, "网络", ni.Name + " 网关延迟", ping.HasValue ? ping.Value + " ms" : "不可达", plv, tip);
                    Add(items, "网络", ni.Name + " 链路速率", n.SpeedMbps + " Mbps · 下行 " + OpsEnv.SizeText(down) + "/s · 上行 " + OpsEnv.SizeText(up) + "/s", 0, "速率为网卡协商速率与实时流量；高峰拥塞时可改用有线。");
                }
            }
            catch { }
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
                {
                    if (k != null)
                    {
                        object en = k.GetValue("ProxyEnable");
                        if (en is int && (int)en == 1) { m.ProxyOn = true; m.ProxyServer = Convert.ToString(k.GetValue("ProxyServer")); }
                    }
                }
            }
            catch { }

            // ── 进程 TOP ──
            try
            {
                Dictionary<int, double> before = new Dictionary<int, double>();
                foreach (Process pr in Process.GetProcesses())
                {
                    try { before[pr.Id] = pr.TotalProcessorTime.TotalMilliseconds; } catch { }
                }
                System.Threading.Thread.Sleep(450);
                List<ProcInfo> all = new List<ProcInfo>();
                foreach (Process pr in Process.GetProcesses())
                {
                    try
                    {
                        ProcInfo p = new ProcInfo { Name = pr.ProcessName, Pid = pr.Id, MemMB = Math.Round(pr.WorkingSet64 / 1048576.0, 1) };
                        double dt = 0;
                        if (before.ContainsKey(pr.Id))
                        {
                            dt = pr.TotalProcessorTime.TotalMilliseconds - before[pr.Id];
                            if (dt > 0) p.CpuPct = Math.Round(dt / (450.0 * Math.Max(1, cores)) * 100, 1);
                        }
                        all.Add(p);
                    }
                    catch { }
                }
                List<ProcInfo> memTop = new List<ProcInfo>(all);
                memTop.Sort(delegate(ProcInfo a, ProcInfo b) { return b.MemMB.CompareTo(a.MemMB); });
                m.TopMem = memTop.GetRange(0, Math.Min(5, memTop.Count));
                List<ProcInfo> cpuTop = new List<ProcInfo>(all);
                cpuTop.Sort(delegate(ProcInfo a, ProcInfo b) { return b.CpuPct.CompareTo(a.CpuPct); });
                m.TopCpu = cpuTop.GetRange(0, Math.Min(5, cpuTop.Count));
                if (m.TopMem.Count > 0)
                    Add(items, "进程", "内存占用 TOP1", m.TopMem[0].Name + "（PID " + m.TopMem[0].Pid + "）· " + m.TopMem[0].MemMB + " MB", 0, "可在任务管理器中查看该程序是否必要。");
            }
            catch { }

            // ── 启动项 ──
            int startup = 0;
            string[] runKeys =
            {
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
                @"HKEY_CURRENT_USER\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"
            };
            foreach (string rk in runKeys)
            {
                try
                {
                    string hive = rk.StartsWith("HKEY_LOCAL_MACHINE") ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
                    string sub = rk.Substring(hive.Length + 1);
                    RegistryKey root = hive == "HKEY_LOCAL_MACHINE" ? Registry.LocalMachine : Registry.CurrentUser;
                    using (RegistryKey k = root.OpenSubKey(sub))
                    {
                        if (k != null) foreach (string vn in k.GetValueNames()) if (!vn.StartsWith("PS")) startup++;
                    }
                }
                catch { }
            }
            try
            {
                foreach (string sf in new string[] { Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) })
                {
                    if (!string.IsNullOrEmpty(sf) && Directory.Exists(sf)) startup += Directory.GetFiles(sf, "*.lnk").Length;
                }
            }
            catch { }
            m.Startup = startup;
            int slv = startup >= 25 ? 2 : (startup >= 15 ? 1 : 0);
            Add(items, "启动项", "开机自启条目", startup + " 项（注册表 Run + 启动文件夹）", slv,
                slv > 0 ? "自启项越多开机越慢；可在任务管理器「启动应用」中禁用不常用项，禁用而非删除，可随时恢复。" : "自启项数量正常。");

            // ── 物理磁盘类型（与其他采集并行，最多等 2.5 秒，失败不影响体检）──
            try
            {
                string po = "";
                if (physProc != null)
                {
                    try
                    {
                        if (!physProc.WaitForExit(2500)) { try { physProc.Kill(); } catch { } }
                        po = physProc.StandardOutput.ReadToEnd();
                    }
                    catch { }
                    finally { try { physProc.Close(); } catch { } }
                }
                if (!string.IsNullOrEmpty(po) && po.Trim().StartsWith("["))
                {
                    System.Web.Script.Serialization.JavaScriptSerializer js = new System.Web.Script.Serialization.JavaScriptSerializer();
                    List<Dictionary<string, object>> arr = js.Deserialize<List<Dictionary<string, object>>>(po);
                    if (arr != null) foreach (Dictionary<string, object> d in arr)
                    {
                        PhysDisk pd = new PhysDisk();
                        pd.Name = d.ContainsKey("FriendlyName") ? Convert.ToString(d["FriendlyName"]) : "";
                        pd.MediaType = d.ContainsKey("MediaType") ? Convert.ToString(d["MediaType"]) : "";
                        object sz = d.ContainsKey("Size") ? d["Size"] : 0;
                        try { pd.SizeGB = (long)Convert.ToInt64(sz) / 1073741824; } catch { }
                        m.Physical.Add(pd);
                    }
                }
            }
            catch { }
            bool hasHdd = false;
            foreach (PhysDisk p in m.Physical) if (p.MediaType.IndexOf("HDD", StringComparison.OrdinalIgnoreCase) >= 0) hasHdd = true;
            if (m.Physical.Count > 0)
                Add(items, "存储介质", "物理磁盘", string.Join("；", Array.ConvertAll(m.Physical.ToArray(), delegate(PhysDisk p) { return p.Name + "（" + p.MediaType + " " + p.SizeGB + "GB）"; })),
                    hasHdd ? 1 : 0, hasHdd ? "检测到机械硬盘（HDD），系统盘换成 SSD 是提升流畅度最明显的升级。" : "存储介质为 SSD/未知，无明显机械盘瓶颈。");

            // ── 电源 ──
            try
            {
                PowerKit.PowerStatus ps = PowerKit.PowerCore.GetStatus();
                m.PowerGuid = ps.ActiveGuid; m.PowerName = ps.ActiveName;
                m.HibernateOn = ps.HibernateEnabled; m.FastOn = ps.FastStartup;
            }
            catch { }
            Add(items, "电源", "当前电源计划", string.IsNullOrEmpty(m.PowerName) ? "未知" : m.PowerName, 0, "台式机可切换高性能；笔记本用平衡更省电，可在「电源管理」模块调整。");

            // ── 评分 ──
            int score = 100, bad = 0, warn = 0, good = 0;
            foreach (Item it in items)
            {
                if (it.Level == 2) { score -= 12; bad++; }
                else if (it.Level == 1) { score -= 5; warn++; }
                else good++;
            }
            if (score < 0) score = 0;
            s.Score = score; s.Bad = bad; s.Warn = warn; s.Good = good;

            // ── 可执行动作 ──
            const string highGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
            bool isHigh = (m.PowerGuid ?? "").ToLower() == highGuid || (m.PowerName ?? "").IndexOf("高性能", StringComparison.Ordinal) >= 0 || (m.PowerName ?? "").ToLower().Contains("high performance");
            s.Actions.Add(new ActItem { Id = "clean-safe", Title = "清理安全项垃圾", Desc = "临时文件、缩略图缓存、错误报告、浏览器缓存、回收站等（只清缓存，不碰文档）", Available = true, NeedAdmin = false });
            s.Actions.Add(new ActItem { Id = "recycle", Title = "清空回收站", Desc = "删除各盘回收站中的全部内容，执行前请确认没有待还原文件", Available = true, NeedAdmin = false });
            s.Actions.Add(new ActItem { Id = "flushdns", Title = "刷新 DNS 缓存", Desc = "解决网站解析异常、旧 IP 缓存导致的网络访问问题", Available = true, NeedAdmin = false });
            s.Actions.Add(new ActItem { Id = "power-high", Title = "切换到高性能电源计划", Desc = "提升 CPU 性能释放（笔记本会增加耗电与发热，可随时切回平衡）", Available = !isHigh, NeedAdmin = false });
            s.Actions.Add(new ActItem { Id = "faststartup-on", Title = "开启快速启动", Desc = "加快开机速度（保持休眠文件开启，双系统/需要完整关机时不建议）", Available = !m.FastOn, NeedAdmin = true });
            s.Actions.Add(new ActItem { Id = "hibernate-off", Title = "关闭休眠并释放休眠文件", Desc = "删除 hiberfil.sys（可达数 GB）；关闭后无法休眠、快速启动失效", Available = m.HibernateOn, NeedAdmin = true });
            s.Actions.Add(new ActItem { Id = "trim", Title = "SSD 执行 TRIM 优化", Desc = "对所有固定盘重新 TRIM，维持 SSD 写入性能（可能耗时数分钟）", Available = true, NeedAdmin = true });
            s.Actions.Add(new ActItem { Id = "sfc-dism", Title = "SFC + DISM 修复系统文件", Desc = "扫描并修复受损系统组件，耗时较长（10-30 分钟），完成后可能需要重启", Available = true, NeedAdmin = true });

            // ── 建议 ──
            if (m.MemLoad >= 75)
            {
                Advice a = new Advice { Id = "mem-high", Title = "内存占用偏高", Why = "当前占用 " + m.MemLoad + "%", EntryType = "action", EntryKey = "taskmgr" };
                if (m.TopMem.Count > 0) a.Why += "，占用最多：" + string.Join("、", Array.ConvertAll(m.TopMem.GetRange(0, Math.Min(3, m.TopMem.Count)).ToArray(), delegate(ProcInfo p) { return p.Name + "(" + p.MemMB + "MB)"; }));
                a.Steps.Add("在任务管理器「进程」页按内存排序，确认是否为必要程序。");
                a.Steps.Add("关闭暂时不用的浏览器标签、文档与后台程序后重新体检。");
                a.Steps.Add("若长期 >85% 且有多余内存插槽，加装内存条是最有效的升级。");
                s.Advice.Add(a);
            }
            if (m.CpuUsage >= 70)
            {
                Advice a = new Advice { Id = "cpu-high", Title = "CPU 占用偏高", Why = "采样占用 " + m.CpuUsage.ToString("0.0") + "%", EntryType = "action", EntryKey = "taskmgr" };
                if (m.TopCpu.Count > 0) a.Why += "，最高：" + string.Join("、", Array.ConvertAll(m.TopCpu.GetRange(0, Math.Min(3, m.TopCpu.Count)).ToArray(), delegate(ProcInfo p) { return p.Name + " " + p.CpuPct + "%"; }));
                a.Steps.Add("打开任务管理器「进程」页按 CPU 排序，定位异常高占用程序。");
                a.Steps.Add("若非必要程序，右键结束任务；系统进程持续高占用时建议重启后再观察。");
                a.Steps.Add("全盘杀毒、检查 Windows Update 后台更新；持续高占用可到「系统修复」执行 SFC/DISM。");
                s.Advice.Add(a);
            }
            DiskInfo sysDisk = null;
            foreach (DiskInfo d in m.Disks) if (d.IsSystem && d.FreePct < 15) { sysDisk = d; break; }
            if (sysDisk != null)
            {
                Advice a = new Advice { Id = "disk-low", Title = "系统盘空间不足", Why = "系统盘仅剩 " + sysDisk.FreePct + "%（" + OpsEnv.SizeText(sysDisk.Free) + "）", EntryType = "goto", EntryKey = "diskclean" };
                a.Steps.Add("先在「磁盘清理」勾选安全项与谨慎项，可清理更新缓存与转储文件。");
                a.Steps.Add("到「目录管家」做空间分析，清理大文件与微信/QQ 缓存（只清缓存，聊天记录不受影响）。");
                a.Steps.Add("把桌面、文档、下载中的大文件移到其他盘；系统盘建议至少保留 15% 空闲。");
                a.Steps.Add("如存在 Windows.old，确认不需要回退旧系统后可在磁盘清理中删除。");
                s.Advice.Add(a);
            }
            if (hasHdd)
            {
                Advice a = new Advice { Id = "hdd", Title = "检测到机械硬盘（HDD）", Why = "机械硬盘随机读写慢，是开机与程序启动卡顿的常见原因。", EntryType = "goto", EntryKey = "diskclean" };
                a.Steps.Add("关机后将系统迁移或重装到 SATA/NVMe SSD（容量建议 ≥256GB）。");
                a.Steps.Add("迁移可用磁盘克隆工具，或在 SSD 上重装系统后用「重装方案」还原数据与配置。");
                a.Steps.Add("机械盘可继续作为数据盘使用。");
                s.Advice.Add(a);
            }
            if (m.Startup >= 20)
            {
                Advice a = new Advice { Id = "startup-many", Title = "开机自启项过多", Why = "当前 " + m.Startup + " 个自启条目，会拉长开机时间并占用后台资源。", EntryType = "action", EntryKey = "taskmgrstartup" };
                a.Steps.Add("打开任务管理器「启动应用」页，按启动影响排序。");
                a.Steps.Add("对不需要开机运行的软件右键「禁用」（只是禁用，随时可重新启用，不会删除程序）。");
                a.Steps.Add("安全软件、显卡/声卡驱动相关项建议保留。");
                s.Advice.Add(a);
            }
            if (m.Nets.Count > 0 && m.Nets[0].Ping.HasValue && m.Nets[0].Ping.Value >= 80)
            {
                Advice a = new Advice { Id = "net-slow", Title = "网关延迟偏高", Why = "到默认网关延迟 " + m.Nets[0].Ping.Value + " ms。", EntryType = "action", EntryKey = "ncpa" };
                a.Steps.Add("有线网络：更换网线/路由器 LAN 口，检查网卡协商速率。");
                a.Steps.Add("无线网络：靠近路由器、切换 5GHz 频段或更换信道。");
                a.Steps.Add("重启路由器；若多台设备同时卡顿，检查是否有人在占用带宽下载。");
                a.Steps.Add("可在「网络管家」检查 DNS 与代理设置。");
                s.Advice.Add(a);
            }
            foreach (GpuInfo g in m.Gpus)
            {
                if (g.Name.IndexOf("Basic Render", StringComparison.OrdinalIgnoreCase) >= 0 || g.Name.IndexOf("基本显示", StringComparison.Ordinal) >= 0)
                {
                    Advice a = new Advice { Id = "gpu-basic", Title = "显卡使用基本显示驱动", Why = "未安装厂商正式驱动，硬件加速、多屏与游戏性能受限。", EntryType = "action", EntryKey = "devmgmt" };
                    a.Steps.Add("笔记本优先到品牌官网按机型下载显卡驱动。");
                    a.Steps.Add("台式机到 NVIDIA/AMD/Intel 官网按显卡型号下载最新 WHQL 驱动。");
                    a.Steps.Add("也可打开设备管理器确认显示适配器状态，安装后重启。");
                    s.Advice.Add(a);
                    break;
                }
            }
            return s;
        }

        static string H(string s)
        {
            if (s == null) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        static string WriteHtml(Snapshot s)
        {
            OpsEnv.Ensure(OpsEnv.DataDir);
            string file = Path.Combine(OpsEnv.DataDir, "体检报告_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".html");
            Metrics m = s.M;
            string tone = s.Score >= 85 ? "#169670" : (s.Score >= 65 ? "#C68320" : "#D34B4B");
            StringBuilder sb = new StringBuilder();
            sb.Append("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\"><title>运维总管 · 系统体检报告</title><style>");
            sb.Append("body{margin:0;background:#F5F6F8;color:#181A20;font:14px/1.7 'Microsoft YaHei',sans-serif}.wrap{max-width:1020px;margin:0 auto;padding:28px 22px 50px}");
            sb.Append(".hero{background:#fff;border:1px solid #E5E7EC;border-radius:14px;padding:22px 24px;display:flex;align-items:center;gap:24px}.score{font-size:46px;font-weight:700;color:").Append(tone).Append(";line-height:1}");
            sb.Append(".meta{color:#80848E;font-size:12.5px}.kpis{display:flex;gap:12px;margin:16px 0 4px}.kpi{flex:1;background:#fff;border:1px solid #E5E7EC;border-radius:12px;padding:14px 16px}.kpi b{display:block;font-size:22px;margin-top:2px}");
            sb.Append("h2{font-size:15px;margin:26px 0 10px}.card{background:#fff;border:1px solid #E5E7EC;border-radius:12px;overflow:hidden}");
            sb.Append("table{width:100%;border-collapse:collapse}th,td{text-align:left;padding:10px 14px;border-bottom:1px solid #F0F1F4;font-size:13px;vertical-align:top}th{background:#F7F8FA;color:#80848E;font-weight:600}");
            sb.Append(".dot{display:inline-block;width:8px;height:8px;border-radius:50%;margin-right:7px}.g{background:#169670}.y{background:#C68320}.r{background:#D34B4B}.tip{color:#80848E}");
            sb.Append(".bar{height:8px;border-radius:5px;background:#EEF0F4;overflow:hidden;margin-top:6px}.bar i{display:block;height:100%}");
            sb.Append(".act{padding:12px 14px;border-bottom:1px solid #F0F1F4}.act em{font-style:normal;color:#80848E;font-size:12px;display:block;margin-top:2px}.foot{margin-top:22px;color:#9AA0AA;font-size:12px;text-align:center}");
            sb.Append("</style></head><body><div class=\"wrap\">");
            sb.Append("<div class=\"hero\"><div><div class=\"score\">").Append(s.Score).Append("<span style=\"font-size:14px;color:#80848E;font-weight:400\"> / 100</span></div><div class=\"meta\">健康评分</div></div><div style=\"flex:1\">");
            sb.Append("<div style=\"font-size:19px;font-weight:700\">运维总管 · 系统体检报告</div><div class=\"meta\">").Append(H(m.Os)).Append(" · ").Append(H(Environment.MachineName)).Append(" · ").Append(H(Environment.UserName)).Append(" · ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(" · OpsMaster v11.0</div>");
            sb.Append("<div class=\"meta\" style=\"margin-top:4px\">开机 ").Append(H(m.Uptime)).Append("（上次开机 ").Append(H(m.BootTime)).Append("）</div></div></div>");
            sb.Append("<div class=\"kpis\">");
            Action<string, int, string> kpiBar = delegate(string label, int pct, string color)
            {
                sb.Append("<div class=\"kpi\"><span class=\"meta\">").Append(label).Append("</span><b>").Append(pct).Append("%</b><div class=\"bar\"><i style=\"width:").Append(Math.Max(0, Math.Min(100, pct))).Append("%;background:").Append(color).Append("\"></i></div></div>");
            };
            string cpuColor = m.CpuUsage >= 85 ? "#D34B4B" : (m.CpuUsage >= 70 ? "#C68320" : "#169670");
            string memColor = m.MemLoad >= 90 ? "#D34B4B" : (m.MemLoad >= 75 ? "#C68320" : "#169670");
            DiskInfo sd = null; foreach (DiskInfo d in m.Disks) if (d.IsSystem) { sd = d; break; }
            string diskColor = sd != null && sd.FreePct < 8 ? "#D34B4B" : (sd != null && sd.FreePct < 15 ? "#C68320" : "#169670");
            NetInfo n0 = m.Nets.Count > 0 ? m.Nets[0] : null;
            string pingColor = n0 != null && n0.Ping.HasValue && n0.Ping.Value >= 100 ? "#D34B4B" : (n0 != null && n0.Ping.HasValue && n0.Ping.Value >= 80 ? "#C68320" : "#169670");
            kpiBar("CPU 占用", (int)Math.Max(0, m.CpuUsage), cpuColor);
            kpiBar("内存占用", m.MemLoad, memColor);
            kpiBar("系统盘剩余", sd != null ? sd.FreePct : 0, diskColor);
            kpiBar("网关延迟（归一）", n0 != null && n0.Ping.HasValue ? Math.Min(100, n0.Ping.Value) : 0, pingColor);
            sb.Append("</div><div class=\"kpis\"><div class=\"kpi\"><span class=\"meta\">正常</span><b style=\"color:#169670\">").Append(s.Good).Append("</b></div><div class=\"kpi\"><span class=\"meta\">注意</span><b style=\"color:#C68320\">").Append(s.Warn).Append("</b></div><div class=\"kpi\"><span class=\"meta\">异常</span><b style=\"color:#D34B4B\">").Append(s.Bad).Append("</b></div><div class=\"kpi\"><span class=\"meta\">检查项</span><b>").Append(s.Items.Count).Append("</b></div></div>");

            string lastGroup = null;
            foreach (Item it in s.Items)
            {
                if (it.Group != lastGroup)
                {
                    if (lastGroup != null) sb.Append("</tbody></table></div>");
                    sb.Append("<h2>").Append(H(it.Group)).Append("</h2><div class=\"card\"><table><thead><tr><th style=\"width:30%\">检查项</th><th style=\"width:26%\">结果</th><th>说明与建议</th></tr></thead><tbody>");
                    lastGroup = it.Group;
                }
                string cls = it.Level == 2 ? "r" : (it.Level == 1 ? "y" : "g");
                sb.Append("<tr><td><span class=\"dot ").Append(cls).Append("\"></span>").Append(H(it.Name)).Append("</td><td>").Append(H(it.Value)).Append("</td><td class=\"tip\">").Append(H(it.Tip)).Append("</td></tr>");
            }
            if (lastGroup != null) sb.Append("</tbody></table></div>");

            if (m.TopMem.Count > 0)
            {
                sb.Append("<h2>内存占用 TOP5 进程</h2><div class=\"card\"><table><thead><tr><th>进程</th><th>PID</th><th>内存 MB</th></tr></thead><tbody>");
                foreach (ProcInfo p in m.TopMem) sb.Append("<tr><td>").Append(H(p.Name)).Append("</td><td>").Append(p.Pid).Append("</td><td>").Append(p.MemMB).Append("</td></tr>");
                sb.Append("</tbody></table></div>");
            }
            if (m.TopCpu.Count > 0)
            {
                sb.Append("<h2>CPU 占用 TOP5 进程</h2><div class=\"card\"><table><thead><tr><th>进程</th><th>PID</th><th>CPU %</th></tr></thead><tbody>");
                foreach (ProcInfo p in m.TopCpu) sb.Append("<tr><td>").Append(H(p.Name)).Append("</td><td>").Append(p.Pid).Append("</td><td>").Append(p.CpuPct).Append("</td></tr>");
                sb.Append("</tbody></table></div>");
            }
            sb.Append("<h2>可一键执行的优化</h2><div class=\"card\">");
            foreach (ActItem a in s.Actions) sb.Append("<div class=\"act\"><b>☐ ").Append(H(a.Title)).Append("</b><em>").Append(H(a.Desc)).Append("</em></div>");
            sb.Append("</div>");
            if (s.Advice.Count > 0)
            {
                sb.Append("<h2>详细优化建议（需人工操作）</h2><div class=\"card\">");
                foreach (Advice a in s.Advice)
                {
                    sb.Append("<div class=\"act\"><b>").Append(H(a.Title)).Append("</b><em>").Append(H(a.Why)).Append("</em><ol style=\"margin:6px 0 0 18px;padding:0;color:#606672;font-size:12.5px\">");
                    foreach (string stp in a.Steps) sb.Append("<li>").Append(H(stp)).Append("</li>");
                    sb.Append("</ol></div>");
                }
                sb.Append("</div>");
            }
            sb.Append("<div class=\"foot\">本报告由 运维总管 OpsMaster v11.0 生成 · 资源数据为采样时刻快照</div></div></body></html>");
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
            return file;
        }

        static void Finish(IWin32Window owner, Snapshot s, Action<string> openModule)
        {
            string id = OpsTask.Begin("系统体检");
            string file = null;
            try { file = WriteHtml(s); } catch (Exception ex) { Debug.WriteLine(ex.Message); }
            OpsTask.End(id, true, "得分 " + s.Score + " 分" + (file == null ? "" : "，报告已生成"));
            OpsAudit.Write("体检", "系统资源体检", Environment.MachineName, true, "得分 " + s.Score + "，异常 " + s.Bad + " / 注意 " + s.Warn);
            CheckupForm form = new CheckupForm(s, file, openModule);
            form.ShowDialog(owner as Form);
        }

        internal static int RunExe(string file, string args, int timeoutMs, Action<string> log)
        {
            string output;
            int code = PowerKit.PowerCore.RunCapture(file, args, timeoutMs, out output);
            if (!string.IsNullOrEmpty(output))
            {
                string[] lines = output.Replace("\r\n", "\n").Split('\n');
                foreach (string ln in lines)
                {
                    string t = ln.Trim();
                    if (t.Length > 0 && log != null) log(t.Length > 300 ? t.Substring(0, 300) + "…" : t);
                }
            }
            return code;
        }
    }

    // ── 体检结果与优化窗口 ──
    internal class CheckupForm : Form
    {
        readonly Checkup.Snapshot _s;
        readonly string _report;
        readonly Action<string> _openModule;
        ListView _lv;
        CheckedListBox _acts;
        TextBox _log;
        FlowLayoutPanel _adv;
        TabControl _tabs;
        Button _btnExec, _btnRerun, _btnReport;
        bool _busy;
        public static int StartTab = 0;   // 截图自检：--checktab 1 优化操作 / 2 详细建议

        public CheckupForm(Checkup.Snapshot s, string report, Action<string> openModule)
        {
            _s = s; _report = report; _openModule = openModule;
            Text = "系统体检 · OpsMaster v11.0";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(880, 600);
            ClientSize = new Size(1020, 720);
            BackColor = Fusion.Pal.Bg;
            Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            BuildUi();
            FillFindings();
            FillActions();
            FillAdvice();
            if (StartTab >= 0 && StartTab < _tabs.TabCount) _tabs.SelectedIndex = StartTab;
        }

        void BuildUi()
        {
            // 顶部评分卡
            Panel top = new Panel { Dock = DockStyle.Top, Height = 118, BackColor = Fusion.Pal.Card };
            Color tone = _s.Score >= 85 ? Fusion.Pal.Ok : (_s.Score >= 65 ? Fusion.Pal.Warn : Fusion.Pal.Danger);
            Label score = new Label { Text = _s.Score.ToString(), Font = Fusion.Pal.FontUI(30F, FontStyle.Bold), ForeColor = tone, AutoSize = true, Location = new Point(18, 14), BackColor = Fusion.Pal.Card };
            Label title = new Label { Text = "系统体检报告", Font = Fusion.Pal.FontUI(13F, FontStyle.Bold), ForeColor = Fusion.Pal.Text, AutoSize = true, Location = new Point(108, 20), BackColor = Fusion.Pal.Card };
            Label sub = new Label { Text = "正常 " + _s.Good + " · 注意 " + _s.Warn + " · 异常 " + _s.Bad + " · 共 " + _s.Items.Count + " 项 · " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"), ForeColor = Fusion.Pal.Sub, AutoSize = true, Location = new Point(108, 44), BackColor = Fusion.Pal.Card };
            top.Controls.Add(score); top.Controls.Add(title); top.Controls.Add(sub);
            Checkup.Metrics mm = _s.M;
            Checkup.DiskInfo sd = null; foreach (Checkup.DiskInfo d in mm.Disks) if (d.IsSystem) { sd = d; break; }
            Checkup.NetInfo n0 = mm.Nets.Count > 0 ? mm.Nets[0] : null;
            string[] kpiNames = { "CPU 占用", "内存占用", "系统盘剩余", "网关延迟" };
            string[] kpiVals =
            {
                mm.CpuUsage >= 0 ? mm.CpuUsage.ToString("0.0") + "%" : "—",
                mm.MemLoad + "%",
                sd != null ? sd.FreePct + "%" : "—",
                n0 != null && n0.Ping.HasValue ? n0.Ping.Value + " ms" : "—"
            };
            for (int i = 0; i < 4; i++)
            {
                int x = 18 + i * 245;
                Label l = new Label { Text = kpiNames[i] + "\n" + kpiVals[i], ForeColor = Fusion.Pal.Text, Location = new Point(x, 74), Size = new Size(230, 36), BackColor = Fusion.Pal.Card };
                top.Controls.Add(l);
            }

            // 底部按钮
            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 50, BackColor = Fusion.Pal.Card };
            _btnRerun = MkBtn("重新体检", 130);
            _btnReport = MkBtn("打开 HTML 报告", 150);
            Button btnClose = MkBtn("关闭", 90);
            _btnRerun.Click += delegate { Close(); Checkup.Run(Owner, _openModule); };
            _btnReport.Click += delegate { try { if (!string.IsNullOrEmpty(_report)) OpsEnv.OpenInShell(_report); } catch { } };
            btnClose.Click += delegate { Close(); };
            bottom.Controls.Add(_btnRerun); bottom.Controls.Add(_btnReport); bottom.Controls.Add(btnClose);
            bottom.Resize += delegate
            {
                int x = bottom.ClientSize.Width - 16;
                btnClose.Location = new Point(x - btnClose.Width, 10); x -= btnClose.Width + 8;
                _btnReport.Location = new Point(x - _btnReport.Width, 10); x -= _btnReport.Width + 8;
                _btnRerun.Location = new Point(x - _btnRerun.Width, 10);
            };

            TabControl tabs = new TabControl { Dock = DockStyle.Fill };
            _tabs = tabs;
            TabPage tp1 = new TabPage("检查明细");
            TabPage tp2 = new TabPage("优化操作");
            TabPage tp3 = new TabPage("详细建议");
            tabs.TabPages.Add(tp1); tabs.TabPages.Add(tp2); tabs.TabPages.Add(tp3);

            _lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = false, BackColor = Fusion.Pal.Card, ForeColor = Fusion.Pal.Text, BorderStyle = BorderStyle.None };
            _lv.Columns.Add("分类", 90); _lv.Columns.Add("检查项", 190); _lv.Columns.Add("结果", 230); _lv.Columns.Add("说明与建议", 420);
            tp1.Controls.Add(_lv);

            TableLayoutPanel tl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Fusion.Pal.Bg };
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 215F));
            tl.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));
            tl.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            tp2.Controls.Add(tl);
            _acts = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BackColor = Fusion.Pal.Card, ForeColor = Fusion.Pal.Text, BorderStyle = BorderStyle.FixedSingle };
            tl.Controls.Add(_acts, 0, 0);
            Panel bar = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg };
            Button all = MkBtn("全选", 80); Button none = MkBtn("全不选", 80);
            _btnExec = MkBtn("执行所选优化", 150);
            all.Location = new Point(10, 8); none.Location = new Point(98, 8); _btnExec.Location = new Point(186, 8);
            all.Click += delegate { for (int i = 0; i < _acts.Items.Count; i++) _acts.SetItemChecked(i, true); };
            none.Click += delegate { for (int i = 0; i < _acts.Items.Count; i++) _acts.SetItemChecked(i, false); };
            _btnExec.Click += delegate { ExecSelected(); };
            bar.Controls.Add(all); bar.Controls.Add(none); bar.Controls.Add(_btnExec);
            tl.Controls.Add(bar, 0, 1);
            _log = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, ReadOnly = true, BackColor = Fusion.Pal.Card2, ForeColor = Fusion.Pal.Text, BorderStyle = BorderStyle.None };
            tl.Controls.Add(_log, 0, 2);

            _adv = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Fusion.Pal.Bg, Padding = new Padding(12) };
            tp3.Controls.Add(_adv);

            Controls.Add(tabs);
            Controls.Add(bottom);
            Controls.Add(top);
        }

        Button MkBtn(string text, int w)
        {
            Button b = new Button { Text = text, Size = new Size(w, 30), FlatStyle = FlatStyle.Flat, BackColor = Fusion.Pal.Primary, ForeColor = Color.White, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        void FillFindings()
        {
            foreach (Checkup.Item it in _s.Items)
            {
                ListViewItem row = new ListViewItem(new[] { it.Group, it.Name, it.Value, it.Tip });
                if (it.Level == 2) row.ForeColor = Fusion.Pal.Danger;
                else if (it.Level == 1) row.ForeColor = Fusion.Pal.Warn;
                _lv.Items.Add(row);
            }
        }

        void FillActions()
        {
            foreach (Checkup.ActItem a in _s.Actions)
            {
                if (!a.Available) continue;
                _acts.Items.Add(a.Title + "  —  " + a.Desc + (a.NeedAdmin ? "（需管理员）" : ""), false);
            }
        }

        void FillAdvice()
        {
            _adv.Controls.Clear();
            if (_s.Advice.Count == 0)
            {
                Label empty = new Label { Text = "没有需要人工处理的建议项，系统状态良好。", ForeColor = Fusion.Pal.Sub, AutoSize = true, Padding = new Padding(4, 6, 4, 0) };
                _adv.Controls.Add(empty);
                return;
            }
            foreach (Checkup.Advice a in _s.Advice)
            {
                Panel card = new Panel { BackColor = Fusion.Pal.Card, Width = Math.Max(420, _adv.ClientSize.Width - 40), Margin = new Padding(0, 0, 0, 10), AutoSize = false };
                Label title = new Label { Text = a.Title, Font = Fusion.Pal.FontUI(10F, FontStyle.Bold), ForeColor = Fusion.Pal.Text, AutoSize = true, Location = new Point(12, 10), BackColor = Fusion.Pal.Card };
                Label why = new Label { Text = a.Why, ForeColor = Fusion.Pal.Sub, AutoSize = false, MaximumSize = new Size(card.Width - 24, 0), Location = new Point(12, 32), BackColor = Fusion.Pal.Card };
                why.AutoSize = true;
                int y = 32 + why.Height + 6;
                StringBuilder steps = new StringBuilder();
                foreach (string stp in a.Steps) steps.AppendLine("· " + stp);
                Label body = new Label { Text = steps.ToString(), ForeColor = Fusion.Pal.Text, AutoSize = false, MaximumSize = new Size(card.Width - 24, 0), Location = new Point(12, y), BackColor = Fusion.Pal.Card };
                body.AutoSize = true;
                y += body.Height + 8;
                Button go = new Button { Text = a.EntryType == "goto" ? "前往对应模块" : "打开系统工具", Size = new Size(130, 28), FlatStyle = FlatStyle.Flat, BackColor = Fusion.Pal.Primary, ForeColor = Color.White, Cursor = Cursors.Hand, Location = new Point(12, y) };
                go.FlatAppearance.BorderSize = 0;
                string et = a.EntryType, ek = a.EntryKey;
                go.Click += delegate
                {
                    try
                    {
                        if (et == "goto")
                        {
                            if (_openModule != null) { Close(); _openModule(ek); }
                            else Dlg.Show(this, "请在左侧「系统维护」分组中打开对应模块。", "详细建议", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            if (ek == "taskmgrstartup") Process.Start("taskmgr.exe", "/0 /startup");
                            else if (ek == "taskmgr") Process.Start("taskmgr.exe");
                            else if (ek == "devmgmt") Process.Start("devmgmt.msc");
                            else if (ek == "ncpa") Process.Start("ncpa.cpl");
                            else Process.Start(ek);
                        }
                    }
                    catch (Exception ex) { Dlg.Show(this, "打开失败：" + ex.Message, "详细建议", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                };
                card.Controls.Add(title); card.Controls.Add(why); card.Controls.Add(body); card.Controls.Add(go);
                card.Height = y + 40;
                _adv.Controls.Add(card);
            }
        }

        void LogUi(string text)
        {
            if (IsDisposed) return;
            try { BeginInvoke((MethodInvoker)delegate { _log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n"); _log.SelectionStart = _log.TextLength; _log.ScrollToCaret(); }); }
            catch { }
        }

        void ExecSelected()
        {
            if (_busy) return;
            List<string> ids = new List<string>();
            int idx = 0;
            foreach (Checkup.ActItem a in _s.Actions)
            {
                if (!a.Available) continue;
                if (idx < _acts.Items.Count && _acts.GetItemChecked(idx)) ids.Add(a.Id);
                idx++;
            }
            if (ids.Count == 0) { Dlg.Show(this, "请勾选至少一个优化项。", "系统体检", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (ids.Exists(delegate(string x) { return x == "sfc-dism" || x == "trim" || x == "hibernate-off"; }))
            {
                if (Dlg.Show(this, "所选项目包含耗时较长（TRIM / SFC / DISM）或影响较大（关闭休眠）的操作，确定继续吗？", "执行确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            _busy = true; _btnExec.Enabled = false; _log.Clear();
            LogUi("开始执行 " + ids.Count + " 项优化…");
            Fusion.Async2.Run(this, delegate
            {
                foreach (string id in ids)
                {
                    Checkup.ActItem a = _s.Actions.Find(delegate(Checkup.ActItem x) { return x.Id == id; });
                    LogUi("▶ " + (a != null ? a.Title : id));
                    try
                    {
                        switch (id)
                        {
                            case "clean-safe":
                                {
                                    List<DiskCleaner.CleanItem> scan = DiskCleaner.DiskCleanScanner.Scan();
                                    List<string> safe = new List<string>();
                                    foreach (DiskCleaner.CleanItem ci in scan)
                                        if (ci.Level == DiskCleaner.CleanLevel.Safe && ci.Kind != "dism") safe.Add(ci.Id);
                                    DiskCleaner.CleanResult r = DiskCleaner.DiskCleanRunner.Run(safe, false, delegate(string msg, string lv) { LogUi(msg); }, delegate() { return false; });
                                    LogUi("完成：释放 " + OpsEnv.SizeText(r.FreedBytes) + "，删除 " + r.DeletedFiles + " 个文件，失败 " + r.Failed);
                                    break;
                                }
                            case "recycle":
                                {
                                    DiskCleaner.CleanResult r = DiskCleaner.DiskCleanRunner.Run(new List<string> { "recycle" }, false, delegate(string msg, string lv) { LogUi(msg); }, delegate() { return false; });
                                    LogUi("回收站处理完成，释放 " + OpsEnv.SizeText(r.FreedBytes));
                                    break;
                                }
                            case "flushdns":
                                Checkup.RunExe("ipconfig.exe", "/flushdns", 30000, LogUi);
                                break;
                            case "power-high":
                                PowerKit.PowerCore.SetPlan("high", LogUi);
                                break;
                            case "hibernate-off":
                                PowerKit.PowerCore.SetHibernate(false, LogUi);
                                break;
                            case "faststartup-on":
                                PowerKit.PowerCore.SetFastStartup(true, LogUi);
                                break;
                            case "trim":
                                foreach (DriveInfo di in DriveInfo.GetDrives())
                                    if (di.IsReady && di.DriveType == DriveType.Fixed)
                                        Checkup.RunExe("defrag.exe", di.Name.TrimEnd('\\') + " /L", 1800000, LogUi);
                                break;
                            case "sfc-dism":
                                Checkup.RunExe("sfc.exe", "/scannow", 1800000, LogUi);
                                Checkup.RunExe("dism.exe", "/Online /Cleanup-Image /RestoreHealth", 1800000, LogUi);
                                break;
                        }
                    }
                    catch (Exception ex) { LogUi("失败：" + ex.Message); }
                }
            }, delegate
            {
                _busy = false; _btnExec.Enabled = true;
                LogUi("全部优化项执行完毕，可重新体检查看变化。");
                OpsAudit.Write("体检", "执行优化", Environment.MachineName, true, string.Join(",", ids.ToArray()));
            });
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