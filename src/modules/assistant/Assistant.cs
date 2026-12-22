// ============================================================
//  智能问答（SmartAssist）—— v8.3 新增模块（放在首页第二位）
//  · 本地知识库：内置 45 条运维问答，覆盖 12 个模块与常见故障
//  · 会「变聪明」：用户可教它新问答、点赞/点踩调权、未答问题自动收集
//  · 会「干活」：回答下方可直接执行安全维护动作（重启打印服务 / 刷新 DNS / 清理临时文件…）
//  · 会「看现场」：问「体检 / 电脑状态」时实时读取磁盘、内存、打印机、服务状态再作答
//  编译器为 .NET Framework 4.0 自带 csc（C# 5），不要用 C# 6+ 语法
// ============================================================
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SmartAssist
{
    // ── 一条知识 ──
    public class KbEntry
    {
        public string Id = "";
        public string Title = "";
        public string Keywords = "";
        public string Answer = "";
        public string Module = "";      // 中文模块名（空 = 不关联模块）
        public int ModuleIdx = -1;      // exe 模块序号
        public string ModuleId = "";    // 网页版模块 id
        public string Action = "";      // 可执行动作 id（空 = 无）
        public int Good;
        public int Bad;
        public int Hits;
        public bool Learned;
    }

    // ── 一次问答结果 ──
    public class AskResult
    {
        public KbEntry Entry;
        public int Score;
        public bool IsCheckup;
        public List<KbEntry> Others = new List<KbEntry>();
        public bool Matched { get { return Entry != null; } }
    }

    // ── 可执行动作 ──
    public class AssistAction
    {
        public string Id = "";
        public string Name = "";
        public string Desc = "";
        public bool Admin;
        public string Confirm = "";
        public string Script = "";
        public int TimeoutMs = 120000;
    }

    public static class AssistantEngine
    {
        // ════════════════════════ 数据目录 ════════════════════════
        static string Root
        {
            get { return Path.Combine(Fusion.OpsEnv.DataDir, "assistant"); }
        }

        static string LearnedPath { get { return Path.Combine(Root, "learned.tsv"); } }
        static string FeedbackPath { get { return Path.Combine(Root, "feedback.tsv"); } }
        static string HistoryPath { get { return Path.Combine(Root, "history.tsv"); } }
        static string UnmatchedPath { get { return Path.Combine(Root, "unmatched.tsv"); } }

        static readonly object Gate = new object();
        static List<KbEntry> _all;
        static List<string> _hot;

        // ════════════════════════ 统计 ════════════════════════
        public static int BuiltinCount { get { return Builtin().Count; } }
        public static int LearnedCount { get { List<KbEntry> all = All(); int n = 0; foreach (KbEntry e in all) if (e.Learned) n++; return n; } }
        public static int TotalAsks;
        public static int MatchedAsks;

        public static int HitRate
        {
            get { return TotalAsks <= 0 ? 0 : (int)Math.Round(MatchedAsks * 100.0 / TotalAsks); }
        }

        public static List<KbEntry> All()
        {
            lock (Gate)
            {
                if (_all == null) Build();
                return _all;
            }
        }

        public static List<string> HotQuestions
        {
            get
            {
                if (_hot == null)
                {
                    _hot = new List<string>();
                    _hot.Add("打印机脱机打不出来怎么办");
                    _hot.Add("C 盘空间不足怎么清理");
                    _hot.Add("共享文件夹别人访问不了");
                    _hot.Add("上不了网 / 网页打不开");
                    _hot.Add("软件提示缺少 dll 或 0xc000007b");
                    _hot.Add("U 盘插上没反应 / 无法弹出");
                    _hot.Add("扫描仪扫描不到电脑");
                    _hot.Add("电脑体检一下，看看有什么问题");
                }
                return _hot;
            }
        }

        // ════════════════════════ 装载 ════════════════════════
        static void Build()
        {
            _all = new List<KbEntry>();
            _all.AddRange(Builtin());
            foreach (KbEntry e in LoadLearned()) _all.Add(e);
            LoadFeedback();
            LoadHistoryStats();
            LoadHits();
        }

        public static void Reload()
        {
            lock (Gate) { _all = null; }
        }

        // ════════════════════════ 提问 ════════════════════════
        public static AskResult Ask(string question)
        {
            AskResult r = new AskResult();
            string q = question == null ? "" : question.Trim();
            if (q.Length == 0) return r;

            // 现场体检类问题：交给 RunCheckup 实时读机器状态
            if (IsCheckupIntent(q))
            {
                r.IsCheckup = true;
                KbEntry e = new KbEntry();
                e.Id = "sys-checkup";
                e.Title = "系统快速体检";
                e.Keywords = "体检 状态 检查 健康 概况";
                e.Answer = "";
                r.Entry = e;
                r.Score = 99;
                TotalAsks++;
                MatchedAsks++;
                AppendHistory(true, 99, e.Id, q);
                return r;
            }

            string norm = Norm(q);
            List<KbEntry> all = All();
            KbEntry best = null;
            int bestScore = 0;
            List<KbEntry> scored = new List<KbEntry>();

            foreach (KbEntry e in all)
            {
                int s = ScoreOf(e, norm);
                if (s >= 4) scored.Add(e);
                if (s > bestScore) { bestScore = s; best = e; }
            }

            TotalAsks++;
            if (best != null && bestScore >= 8)
            {
                MatchedAsks++;
                best.Hits++;
                SaveHits();
                r.Entry = best;
                r.Score = bestScore;
                scored.Sort(delegate(KbEntry a, KbEntry b) { return ScoreOf(b, norm).CompareTo(ScoreOf(a, norm)); });
                foreach (KbEntry e in scored)
                {
                    if (e == best) continue;
                    if (r.Others.Count >= 3) break;
                    r.Others.Add(e);
                }
                AppendHistory(true, bestScore, best.Id, q);
            }
            else
            {
                RecordUnmatched(q);
                AppendHistory(false, bestScore, "", q);
            }
            return r;
        }

        static bool IsCheckupIntent(string q)
        {
            string s = Norm(q);
            if (s.IndexOf("体检") >= 0) return true;
            if (s.IndexOf("健康") >= 0 && s.IndexOf("检查") >= 0) return true;
            if (s.IndexOf("电脑") >= 0 && (s.IndexOf("怎么样") >= 0 || s.IndexOf("状态") >= 0)) return true;
            if (s.IndexOf("系统") >= 0 && (s.IndexOf("状态") >= 0 || s.IndexOf("概况") >= 0)) return true;
            return false;
        }

        // 只读匹配：给启动自检用，不写历史、不计入统计
        public static KbEntry MatchOnly(string question)
        {
            string norm = Norm(question == null ? "" : question);
            KbEntry best = null;
            int bestScore = 0;
            foreach (KbEntry e in All())
            {
                int s = ScoreOf(e, norm);
                if (s > bestScore) { bestScore = s; best = e; }
            }
            return bestScore >= 8 ? best : null;
        }

        // ════════════════════════ 实时体检 ════════════════════════
        public static string RunCheckup()
        {
            StringBuilder sb = new StringBuilder();
            List<string> tips = new List<string>();

            string os = Environment.OSVersion.VersionString;
            bool admin = Fusion.Sys.IsAdmin;
            sb.Append("系统：").Append(os).Append(Environment.Is64BitOperatingSystem ? "（64 位）" : "（32 位）").Append("\r\n");
            sb.Append("计算机：").Append(Environment.MachineName).Append(" · 当前用户：").Append(Environment.UserName)
              .Append(admin ? "（管理员）" : "（普通权限）").Append("\r\n");

            try
            {
                DriveInfo c = new DriveInfo("C");
                if (c.IsReady)
                {
                    double freePct = c.TotalFreeSpace * 100.0 / c.TotalSize;
                    sb.Append("C 盘：剩余 ").Append(Fusion.OpsEnv.SizeText(c.TotalFreeSpace)).Append(" / 共 ")
                      .Append(Fusion.OpsEnv.SizeText(c.TotalSize)).Append("（").Append(freePct.ToString("0")).Append("%）\r\n");
                    if (freePct < 10) tips.Add("C 盘快满了：建议用「目录管家」清理缓存 / 大文件，并把桌面、下载迁到其他盘。");
                    else if (freePct < 20) tips.Add("C 盘余量偏低：可以顺手清一下临时文件与微信 / QQ 缓存。");
                }
            }
            catch { }

            try
            {
                string script =
                    "$os=Get-WmiObject Win32_OperatingSystem -ErrorAction SilentlyContinue\r\n" +
                    "if($os){ 'mem=' + [int]($os.TotalVisibleMemorySize/1024); 'free=' + [int]($os.FreePhysicalMemory/1024); 'up=' + [int]((Get-Date)-$os.ConvertToDateTime($os.LastBootUpTime)).TotalHours }\r\n" +
                    "$n=@(Get-Printer -ErrorAction SilentlyContinue).Count; 'printers=' + $n\r\n" +
                    "$sp=Get-Service Spooler -ErrorAction SilentlyContinue; if($sp){ 'spooler=' + $sp.Status } else { 'spooler=' }\r\n";
                string err;
                int code;
                string outp = Fusion.Ps.Run(script, 12000, out err, out code);
                int mem = 0, free = 0, up = 0, printers = -1;
                string spooler = "";
                if (!string.IsNullOrEmpty(outp))
                {
                    foreach (string raw in outp.Replace("\r", "").Split('\n'))
                    {
                        string ln = raw.Trim();
                        int i = ln.IndexOf('=');
                        if (i <= 0) continue;
                        string k = ln.Substring(0, i).Trim();
                        string v = ln.Substring(i + 1).Trim();
                        if (k == "mem") int.TryParse(v, out mem);
                        else if (k == "free") int.TryParse(v, out free);
                        else if (k == "up") int.TryParse(v, out up);
                        else if (k == "printers") int.TryParse(v, out printers);
                        else if (k == "spooler") spooler = v;
                    }
                }
                if (mem > 0)
                {
                    sb.Append("内存：").Append((mem / 1024.0).ToString("0.0")).Append(" GB");
                    if (free > 0) sb.Append("，可用 ").Append((free / 1024.0).ToString("0.0")).Append(" GB");
                    sb.Append("；已开机 ").Append(up).Append(" 小时\r\n");
                    if (free > 0 && free * 100.0 / mem < 12) tips.Add("可用内存偏低：关掉不用的程序，或重启一次再干活。");
                    if (up > 24 * 7) tips.Add("已经开机 " + (up / 24) + " 天：建议重启一次，释放句柄与内存。");
                }
                if (printers >= 0) sb.Append("打印机：").Append(printers).Append(" 台\r\n");
                if (!string.IsNullOrEmpty(spooler))
                {
                    sb.Append("打印后台服务（Spooler）：").Append(spooler).Append("\r\n");
                    if (spooler.IndexOf("Running", StringComparison.OrdinalIgnoreCase) < 0)
                        tips.Add("打印后台服务没在运行：打印会全部失败，可直接执行「重启打印后台服务」。");
                }
            }
            catch { }

            if (!admin) tips.Add("当前不是管理员权限：修复类操作（重启服务、重置网络）会受限，建议右键以管理员身份运行。");
            if (tips.Count == 0) tips.Add("没有发现明显问题：磁盘、内存、打印服务状态都正常。");

            sb.Append("\r\n建议：\r\n");
            for (int i = 0; i < tips.Count; i++) sb.Append(i + 1).Append(") ").Append(tips[i]).Append("\r\n");
            return sb.ToString().TrimEnd();
        }

        // ════════════════════════ 反馈 / 教学 ════════════════════════
        public static void Feedback(string id, bool useful)
        {
            if (string.IsNullOrEmpty(id)) return;
            List<KbEntry> all = All();
            foreach (KbEntry e in all)
            {
                if (e.Id != id) continue;
                if (useful) e.Good++; else e.Bad++;
                break;
            }
            SaveFeedback();
        }

        public static KbEntry Teach(string question, string keywords, string answer, string module, int moduleIdx, string moduleId, string action)
        {
            if (string.IsNullOrEmpty(question) || string.IsNullOrEmpty(answer)) return null;
            KbEntry e = new KbEntry();
            e.Id = "u" + DateTime.Now.ToString("yyMMddHHmmssfff");
            e.Title = question.Trim();
            e.Keywords = string.IsNullOrEmpty(keywords) ? question : keywords;
            e.Answer = answer.Trim();
            e.Module = module == null ? "" : module;
            e.ModuleIdx = moduleIdx;
            e.ModuleId = moduleId == null ? "" : moduleId;
            e.Action = action == null ? "" : action;
            e.Learned = true;

            List<KbEntry> all = All();
            lock (Gate) { all.Add(e); }
            SaveLearned();
            RemoveUnmatched(question);
            return e;
        }

        public static bool DeleteLearned(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            bool ok = false;
            List<KbEntry> all = All();
            lock (Gate)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Id == id && all[i].Learned) { all.RemoveAt(i); ok = true; break; }
                }
            }
            if (ok) SaveLearned();
            return ok;
        }

        // ════════════════════════ 未答问题 ════════════════════════
        public class UnmatchedItem
        {
            public string Question = "";
            public int Count;
            public string Last = "";
        }

        public static List<UnmatchedItem> ReadUnmatched()
        {
            List<UnmatchedItem> list = new List<UnmatchedItem>();
            try
            {
                if (!File.Exists(UnmatchedPath)) return list;
                foreach (string ln in File.ReadAllLines(UnmatchedPath, Encoding.UTF8))
                {
                    if (string.IsNullOrEmpty(ln)) continue;
                    string[] p = ln.Split('\t');
                    if (p.Length < 3) continue;
                    UnmatchedItem it = new UnmatchedItem();
                    it.Question = p[0];
                    int n; int.TryParse(p[1], out n); it.Count = n;
                    it.Last = p[2];
                    list.Add(it);
                }
            }
            catch { }
            list.Sort(delegate(UnmatchedItem a, UnmatchedItem b)
            {
                if (a.Count != b.Count) return b.Count.CompareTo(a.Count);
                return string.Compare(b.Last, a.Last, StringComparison.Ordinal);
            });
            return list;
        }

        static void RecordUnmatched(string q)
        {
            try
            {
                Fusion.OpsEnv.Ensure(Root);
                List<UnmatchedItem> list = ReadUnmatched();
                bool found = false;
                string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                foreach (UnmatchedItem it in list)
                {
                    if (it.Question == q) { it.Count++; it.Last = now; found = true; break; }
                }
                if (!found)
                {
                    UnmatchedItem it = new UnmatchedItem();
                    it.Question = q; it.Count = 1; it.Last = now;
                    list.Add(it);
                }
                if (list.Count > 300) list.RemoveRange(300, list.Count - 300);
                StringBuilder sb = new StringBuilder();
                foreach (UnmatchedItem it in list)
                    sb.AppendLine(it.Question + "\t" + it.Count + "\t" + it.Last);
                File.WriteAllText(UnmatchedPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        static void RemoveUnmatched(string q)
        {
            try
            {
                List<UnmatchedItem> list = ReadUnmatched();
                StringBuilder sb = new StringBuilder();
                foreach (UnmatchedItem it in list)
                    if (it.Question != q) sb.AppendLine(it.Question + "\t" + it.Count + "\t" + it.Last);
                File.WriteAllText(UnmatchedPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        public static void ClearUnmatched()
        {
            try { if (File.Exists(UnmatchedPath)) File.Delete(UnmatchedPath); }
            catch { }
        }

        // ════════════════════════ 历史 / 反馈持久化 ════════════════════════
        static void AppendHistory(bool matched, int score, string id, string q)
        {
            try
            {
                Fusion.OpsEnv.Ensure(Root);
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + (matched ? "1" : "0") + "\t" +
                              score + "\t" + id + "\t" + (q == null ? "" : q.Replace("\t", " ").Replace("\r", " ").Replace("\n", " "));
                File.AppendAllText(HistoryPath, line + "\r\n", new UTF8Encoding(true));
            }
            catch { }
        }

        static void LoadHistoryStats()
        {
            TotalAsks = 0;
            MatchedAsks = 0;
            try
            {
                if (!File.Exists(HistoryPath)) return;
                foreach (string ln in File.ReadAllLines(HistoryPath, Encoding.UTF8))
                {
                    if (string.IsNullOrEmpty(ln)) continue;
                    string[] p = ln.Split('\t');
                    if (p.Length < 4) continue;
                    TotalAsks++;
                    if (p[1] == "1") MatchedAsks++;
                }
            }
            catch { }
        }

        static void LoadFeedback()
        {
            try
            {
                if (!File.Exists(FeedbackPath)) return;
                Dictionary<string, KbEntry> map = new Dictionary<string, KbEntry>();
                foreach (KbEntry e in _all) map[e.Id] = e;
                foreach (string ln in File.ReadAllLines(FeedbackPath, Encoding.UTF8))
                {
                    if (string.IsNullOrEmpty(ln)) continue;
                    string[] p = ln.Split('\t');
                    if (p.Length < 3) continue;
                    KbEntry e;
                    if (!map.TryGetValue(p[0], out e)) continue;
                    int n;
                    int.TryParse(p[1], out n); e.Good = n;
                    int.TryParse(p[2], out n); e.Bad = n;
                }
            }
            catch { }
        }

        static void SaveFeedback()
        {
            try
            {
                Fusion.OpsEnv.Ensure(Root);
                StringBuilder sb = new StringBuilder();
                foreach (KbEntry e in All())
                {
                    if (e.Good == 0 && e.Bad == 0) continue;
                    sb.AppendLine(e.Id + "\t" + e.Good + "\t" + e.Bad);
                }
                File.WriteAllText(FeedbackPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        static void LoadHits()
        {
            try
            {
                if (!File.Exists(HistoryPath)) return;
                Dictionary<string, KbEntry> map = new Dictionary<string, KbEntry>();
                foreach (KbEntry e in _all) map[e.Id] = e;
                foreach (string ln in File.ReadAllLines(HistoryPath, Encoding.UTF8))
                {
                    string[] p = ln.Split('\t');
                    if (p.Length < 4) continue;
                    KbEntry e;
                    if (map.TryGetValue(p[3], out e)) e.Hits++;
                }
            }
            catch { }
        }

        static void SaveHits() { }   // 命中数按需从历史文件重算，避免频繁写盘

        static List<KbEntry> LoadLearned()
        {
            List<KbEntry> list = new List<KbEntry>();
            try
            {
                if (!File.Exists(LearnedPath)) return list;
                foreach (string ln in File.ReadAllLines(LearnedPath, Encoding.UTF8))
                {
                    if (string.IsNullOrEmpty(ln)) continue;
                    string[] p = ln.Split('\t');
                    if (p.Length < 7) continue;
                    KbEntry e = new KbEntry();
                    e.Id = p[0];
                    e.Title = p[1];
                    e.Keywords = p[2];
                    e.Module = p[3];
                    e.Action = p[4];
                    e.Answer = Decode(p[5]);
                    e.Learned = true;
                    int n;
                    if (int.TryParse(p[6], out n)) e.ModuleIdx = n;
                    if (p.Length >= 8) e.ModuleId = p[7];
                    if (p.Length >= 9 && int.TryParse(p[8], out n)) e.Good = n;
                    if (p.Length >= 10 && int.TryParse(p[9], out n)) e.Bad = n;
                    if (e.Title.Length > 0) list.Add(e);
                }
            }
            catch { }
            return list;
        }

        static void SaveLearned()
        {
            try
            {
                Fusion.OpsEnv.Ensure(Root);
                StringBuilder sb = new StringBuilder();
                foreach (KbEntry e in All())
                {
                    if (!e.Learned) continue;
                    sb.AppendLine(e.Id + "\t" + Clean(e.Title) + "\t" + Clean(e.Keywords) + "\t" + Clean(e.Module) + "\t" +
                                  Clean(e.Action) + "\t" + Encode(e.Answer) + "\t" + e.ModuleIdx + "\t" + Clean(e.ModuleId) + "\t" +
                                  e.Good + "\t" + e.Bad);
                }
                File.WriteAllText(LearnedPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        static string Clean(string s) { return (s == null ? "" : s).Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim(); }

        static string Encode(string s)
        {
            try { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s == null ? "" : s)); }
            catch { return ""; }
        }

        static string Decode(string s)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }
            catch { return ""; }
        }

        // ════════════════════════ 匹配算法 ════════════════════════
        static readonly string[,] Syn = new string[,] {
            { "打不出来", "打印" }, { "打印不了", "打印" }, { "不能打印", "打印" }, { "打印失败", "打印" },
            { "无法打印", "打印" }, { "不打印", "打印" }, { "打印不出", "打印" },
            { "连不上", "连接" }, { "连接不上", "连接" }, { "链接不上", "连接" }, { "掉线", "断网" },
            { "上不了网", "上网" }, { "没网", "上网" }, { "断网", "上网" }, { "无法上网", "上网" },
            { "优盘", "u盘" }, { "usb设备", "usb" },
            { "卡死", "卡" }, { "卡住", "卡" }, { "卡顿", "卡" }, { "很卡", "卡" }, { "变慢", "慢" },
            { "蓝屏重启", "蓝屏" }, { "死机", "蓝屏" }, { "崩溃", "蓝屏" },
            { "系统盘", "c盘" }, { "满了", "空间" }, { "没空间", "空间" }, { "不足", "空间" },
            { "缺失", "缺少" }, { "丢失", "缺少" }, { "找不到", "缺少" }, { "没有找到", "缺少" },
            { "安装失败", "装不上" }, { "装不了", "装不上" }, { "安装不了", "装不上" },
            { "白图标", "图标" }, { "快捷方式失效", "快捷方式" },
            { "连不上网", "上网" }, { "网卡", "网络" }, { "无法访问", "访问不了" },
            { "没有权限", "权限" }, { "拒绝访问", "权限" }, { "打不开", "访问不了" },
            { "网页", "网站" }, { "上网慢", "慢" }
        };

        public static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.ToLower();
            StringBuilder sb = new StringBuilder();
            foreach (char ch in s)
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || (ch >= '\u4e00' && ch <= '\u9fff'))
                    sb.Append(ch);
            }
            string t = sb.ToString();
            for (int i = 0; i < Syn.GetLength(0); i++)
            {
                if (t.IndexOf(Syn[i, 0], StringComparison.Ordinal) >= 0)
                    t = t.Replace(Syn[i, 0], Syn[i, 1]);
            }
            return t;
        }

        static string[] SplitKeywords(string s)
        {
            if (string.IsNullOrEmpty(s)) return new string[0];
            return s.Split(new char[] { ' ', '\t', ',', '，', '、', ';', '；' }, StringSplitOptions.RemoveEmptyEntries);
        }

        static int ScoreOf(KbEntry e, string norm)
        {
            int s = 0;
            // 同义词归并后会有重复关键词（打印 / 无法打印 / 不打印 → 打印），去重避免同一含义重复加分
            HashSet<string> seen = new HashSet<string>();
            string[] kws = SplitKeywords(e.Keywords);
            foreach (string kw in kws)
            {
                string k = Norm(kw);
                if (k.Length == 0 || !seen.Add(k)) continue;
                if (norm.IndexOf(k, StringComparison.Ordinal) >= 0)
                {
                    s += 6 + Math.Min(8, k.Length);
                    if (string.Equals(norm, k, StringComparison.Ordinal)) s += 10;
                }
            }
            int ov = BigramOverlap(norm, Norm(e.Title));
            if (ov > 0) s += Math.Min(9, ov * 2);
            if (e.Good > 0 || e.Bad > 0)
            {
                int fb = e.Good - e.Bad;
                if (fb > 6) fb = 6;
                if (fb < -6) fb = -6;
                s += fb;
            }
            if (e.Learned) s += 3;
            return s < 0 ? 0 : s;
        }

        static int BigramOverlap(string a, string b)
        {
            if (a.Length < 2 || b.Length < 2) return 0;
            int n = 0;
            int start = 0;
            while (start + 2 <= b.Length)
            {
                string g = b.Substring(start, 2);
                if (g.IndexOf(' ') < 0 && a.IndexOf(g, StringComparison.Ordinal) >= 0) n++;
                start++;
                if (n >= 6) break;
            }
            return n;
        }

        // ════════════════════════ 动作表 ════════════════════════
        public static List<AssistAction> Actions()
        {
            List<AssistAction> list = new List<AssistAction>();

            AssistAction a1 = new AssistAction();
            a1.Id = "restart_spooler";
            a1.Name = "重启打印后台服务";
            a1.Desc = "清掉卡死的打印任务，恢复打印机响应";
            a1.Admin = true;
            a1.Confirm = "将重启 Print Spooler 服务，正在打印的任务会被清空。继续？";
            a1.Script = "$ErrorActionPreference='SilentlyContinue'\r\n" +
                        "Stop-Service Spooler -Force\r\n" +
                        "Get-Process spoolsv -ErrorAction SilentlyContinue | Stop-Process -Force\r\n" +
                        "Start-Sleep -Milliseconds 800\r\n" +
                        "Start-Service Spooler\r\n" +
                        "Start-Sleep -Milliseconds 500\r\n" +
                        "'Spooler 状态：' + (Get-Service Spooler).Status";
            a1.TimeoutMs = 60000;
            list.Add(a1);

            AssistAction a2 = new AssistAction();
            a2.Id = "clean_temp";
            a2.Name = "清理临时文件";
            a2.Desc = "清理当前用户临时目录（占用中的文件自动跳过）";
            a2.Admin = false;
            a2.Confirm = "将清理当前用户的临时文件（%TEMP%），正在使用的文件会自动跳过。继续？";
            a2.Script = "$ErrorActionPreference='SilentlyContinue'\r\n" +
                        "$t=$env:TEMP; $n=0; $sz=0\r\n" +
                        "Get-ChildItem -LiteralPath $t -Force -ErrorAction SilentlyContinue | ForEach-Object {\r\n" +
                        "  $p=$_.FullName\r\n" +
                        "  $s=0; if($_.PSIsContainer){ $s=(Get-ChildItem -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum } else { $s=$_.Length }\r\n" +
                        "  Remove-Item -LiteralPath $p -Recurse -Force -ErrorAction SilentlyContinue\r\n" +
                        "  if(-not (Test-Path -LiteralPath $p)){ $n++; $sz+=[double]$s }\r\n" +
                        "}\r\n" +
                        "'已清理 ' + $n + ' 项，释放 ' + [math]::Round($sz/1MB,1) + ' MB'";
            a2.TimeoutMs = 180000;
            list.Add(a2);

            AssistAction a3 = new AssistAction();
            a3.Id = "flush_dns";
            a3.Name = "刷新 DNS 缓存";
            a3.Desc = "解决能上 QQ 打不开网页、域名解析异常";
            a3.Admin = false;
            a3.Confirm = "将执行 ipconfig /flushdns 清空本机 DNS 缓存。继续？";
            a3.Script = "ipconfig /flushdns\r\n'DNS 缓存已刷新'";
            a3.TimeoutMs = 20000;
            list.Add(a3);

            AssistAction a4 = new AssistAction();
            a4.Id = "restart_explorer";
            a4.Name = "重启资源管理器";
            a4.Desc = "任务栏 / 桌面卡死、图标不刷新时用";
            a4.Admin = false;
            a4.Confirm = "将重启资源管理器，桌面和任务栏会闪一下。继续？";
            a4.Script = "Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue\r\n" +
                        "Start-Sleep -Seconds 2\r\n" +
                        "if(-not (Get-Process explorer -ErrorAction SilentlyContinue)){ Start-Process explorer.exe }\r\n" +
                        "'资源管理器已重启'";
            a4.TimeoutMs = 30000;
            list.Add(a4);

            AssistAction a5 = new AssistAction();
            a5.Id = "net_reset";
            a5.Name = "重置网络协议栈";
            a5.Desc = "重置 Winsock 与 IP，修复“连上但上不了网”";
            a5.Admin = true;
            a5.Confirm = "将重置 Winsock 与 TCP/IP 协议栈，需要重启电脑后完全生效。继续？";
            a5.Script = "netsh winsock reset\r\nnetsh int ip reset\r\nipconfig /flushdns\r\n'已重置，重启电脑后生效'";
            a5.TimeoutMs = 90000;
            list.Add(a5);

            AssistAction a6 = new AssistAction();
            a6.Id = "open_cleanmgr";
            a6.Name = "打开磁盘清理";
            a6.Desc = "调用系统磁盘清理工具，可清 Windows 更新缓存";
            a6.Admin = false;
            a6.Confirm = "";
            a6.Script = "Start-Process cleanmgr.exe -ArgumentList '/d C:'\r\n'已打开磁盘清理'";
            a6.TimeoutMs = 15000;
            list.Add(a6);

            AssistAction a7 = new AssistAction();
            a7.Id = "open_devmgr";
            a7.Name = "打开设备管理器";
            a7.Desc = "查看黄色感叹号的驱动问题";
            a7.Admin = false;
            a7.Confirm = "";
            a7.Script = "Start-Process devmgmt.msc\r\n'已打开设备管理器'";
            a7.TimeoutMs = 15000;
            list.Add(a7);

            return list;
        }

        public static AssistAction FindAction(string id)
        {
            foreach (AssistAction a in Actions())
                if (a.Id == id) return a;
            return null;
        }

        // ════════════════════════ 内置知识库 ════════════════════════
        static List<KbEntry> Builtin()
        {
            List<KbEntry> l = new List<KbEntry>();

            l.Add(Kb("prt-offline", "打印机脱机 / 打不出来", "打印 打印机 脱机 无法打印 不打印 队列 卡住 不响应",
                "1) 打开「打印雷达」，看本机打印机是不是显示“脱机 / 暂停”。\r\n2) 右键把它设为默认打印机，并在属性里取消「脱机使用打印机」。\r\n3) 队列里卡着旧任务的话，点下面的「重启打印后台服务」，任务会一起清掉。\r\n4) 网络打印机：确认打印机 IP 能 ping 通；USB 打印机换一个 USB 口再试。\r\n5) 还是不行：到「打印雷达」重新安装一次驱动。",
                "打印雷达", 3, "printer", "restart_spooler"));

            l.Add(Kb("prt-add", "添加网络打印机 / 找不到打印机", "添加 安装 网络打印机 共享打印机 搜索不到 找不到 添加打印机",
                "1) 先确认打印机已经开机并接在同一局域网，能 ping 到它的 IP。\r\n2) 打开「打印雷达」→「局域网发现」，扫描出设备后直接点安装。\r\n3) 只知道 IP 时，用「安装打印机（网络）」填 IP，程序会自动识别型号并匹配驱动。\r\n4) 共享打印机：在「共享管家」里找到那台共享打印机，双击连接。\r\n5) 驱动装不上时先看「运行库医生」，缺 VC++ / .NET 会导致驱动安装失败。",
                "打印雷达", 3, "printer", ""));

            l.Add(Kb("prt-driver", "打印机驱动装不上 / 型号识别不到", "驱动 打印 装不上 安装失败 型号 驱动包 inf 不匹配",
                "1) 「打印雷达」支持两种驱动来源：系统已安装的本机驱动、本地 INF 驱动包。\r\n2) 先试系统驱动库；没有对应型号时，把厂商驱动解压到本地文件夹，选「本地 INF 驱动包」加载。\r\n3) 打印机是 USB 的，用「添加 USB 打印机」窗口，勾选驱动来源后再装。\r\n4) 报“无法安装驱动 / 拒绝访问”：用管理员身份运行，或先到「运行库医生」补 VC++ 运行库。\r\n5) 装完仍不出现在列表里：到「日志哨兵」看 PrintService 相关错误。",
                "打印雷达", 3, "printer", ""));

            l.Add(Kb("prt-queue", "打印队列卡住 / 任务删不掉", "队列 卡住 删不掉 一直 正在打印 卡死 打印任务",
                "1) 打印任务删不掉一般是 Spooler 卡住，不是任务本身的问题。\r\n2) 直接点下面「重启打印后台服务」，会清空队列并恢复服务。\r\n3) 想手动清：停止 Print Spooler 服务 → 清空 C:\\Windows\\System32\\spool\\PRINTERS → 再启动服务。\r\n4) 反复卡住：换驱动（优先厂商原版驱动），或用「打印雷达」重装。",
                "打印雷达", 3, "printer", "restart_spooler"));

            l.Add(Kb("prt-usb", "USB 打印机识别不到 / 装不上", "usb 打印机 无法识别 添加 usb打印机 不识别",
                "1) 换一个 USB 口（优先主板后置口），换线排除线材问题。\r\n2) 打开「打印雷达」→「添加 USB 打印机」，选中设备后按向导装驱动。\r\n3) 设备管理器里出现黄色感叹号：先到「驱动备份」导出/还原驱动，或用厂商驱动包安装。\r\n4) 被禁用的情况：到「USB 值守」看端口策略与白名单。",
                "打印雷达", 3, "printer", ""));

            l.Add(Kb("shr-access", "共享文件夹别人访问不了", "共享 文件夹 访问不了 打不开 看不到 网上邻居 局域网",
                "1) 「共享管家」里看共享是否还在、共享名是否带 $（隐藏共享别人看不到）。\r\n2) 看「连接会话」有没有对方在连；权限里至少给「读取」。\r\n3) 对方用 \\\\本机IP\\共享名 直接访问，先确认能 ping 通。\r\n4) 防火墙要放行“文件和打印机共享”，网络类型设为“专用网络”。\r\n5) 提示凭据错误：在对方电脑上清掉旧的网络凭据再连。",
                "共享管家", 0, "share", ""));

            l.Add(Kb("shr-perm", "共享提示没有权限 / 拒绝访问", "权限 拒绝访问 没有权限 访问不了 共享 用户组",
                "1) 「共享管家」→ 共享属性 → 权限，确认对应账号有读取/更改权限。\r\n2) 共享权限和 NTFS 权限要同时放开：只开共享权限、NTFS 拒绝一样进不去。\r\n3) 账号问题：到「用户管理」把账号加入 Users 组，或直接用共享账号登录。\r\n4) 域环境确认电脑在域内、时间同步正常（差 5 分钟以上会认证失败）。",
                "共享管家", 0, "share", ""));

            l.Add(Kb("shr-printer", "共享打印机连不上", "共享打印机 连接 连不上 添加 共享 打印",
                "1) 在「共享管家」确认打印机仍处于共享状态。\r\n2) 对方用 \\\\本机IP 打开共享列表，双击打印机连接。\r\n3) 提示驱动不匹配：在对方电脑上先装同型号驱动，再连接。\r\n4) 本机睡眠/关机后共享会断，检查电源计划。\r\n5) 还是不行就到「打印雷达」用 IP 方式直连安装。",
                "共享管家", 0, "share", ""));

            l.Add(Kb("shr-map", "映射网络驱动器", "映射 网络驱动器 盘符 z盘 连接 断开 共享盘",
                "1) 「共享管家」→「映射驱动器」，填 \\\\服务器\\共享名 和盘符。\r\n2) 运行方式可选「当前用户」或「管理员」，按需要选；管理员映射的盘普通窗口可能看不到。\r\n3) 勾选“登录时重新连接”可开机自动挂载。\r\n4) 断不开/删不掉：先断开再删，或用 net use /delete 清理。",
                "共享管家", 0, "share", ""));

            l.Add(Kb("shr-user", "新建用户 / 改密码 / 加用户组", "用户 账户 密码 新建 重置 管理员 用户组 users",
                "1) 「共享管家」→「用户管理」，可新建用户、重置密码、启用/禁用账号。\r\n2) 新建用户默认加入 Users 组；需要管理权限再单独加到 Administrators。\r\n3) 也可新建用户组，再把用户分配进去。\r\n4) STC 账户创建/重置后程序会自动校验并补进 Users 组。\r\n5) 改完立即生效，不需要重启电脑。",
                "共享管家", 0, "share", ""));

            l.Add(Kb("scan-pc", "扫描仪扫描不到电脑 / 扫描到 PC 失败", "扫描 扫描仪 扫描到pc 扫描到电脑 smb ftp 文件夹",
                "1) 确认扫描仪和电脑在同一网段，能 ping 通扫描仪 IP。\r\n2) 打开「扫描搭档」，选设备 →「扫描到 PC」，按向导配置共享目录与账号。\r\n3) 扫描仪端要填对：电脑 IP、共享名、账号密码、SMB 版本。\r\n4) 共享目录权限要给到扫描仪用的账号（读取+写入）。\r\n5) 老设备只支持 SMB1 时，需要单独开启 SMB1 支持（有安全风险，尽量用新设备）。",
                "扫描搭档", 2, "scan", ""));

            l.Add(Kb("scan-reg", "扫描仪注册 / 一键配置", "扫描仪 注册 配置 设备 一键 扫描搭档",
                "1) 「扫描搭档」可以自动发现局域网扫描仪并注册到本机。\r\n2) 选中设备后点「一键配置」，程序会建共享目录、建账号、写设备配置。\r\n3) 配置完在扫描仪面板上选“扫描到 PC/文件夹”测试一次。\r\n4) 失败时看窗口里的日志，多数是账号密码或共享权限不对。",
                "扫描搭档", 2, "scan", ""));

            l.Add(Kb("usb-nodev", "U 盘 / USB 设备插上没反应", "usb u盘 无法识别 不识别 插入 没反应 读不出来",
                "1) 换 USB 口和线，优先主板后置口；换一台电脑试，排除 U 盘本身坏了。\r\n2) 打开「USB 值守」看端口设备列表，插入时有没有新设备出现。\r\n3) 设备管理器有黄色感叹号 → 驱动问题，到「驱动备份」还原或用厂商驱动。\r\n4) 完全没反应：可能被策略禁用，到「USB 值守」检查端口禁用与白名单。\r\n5) 能识别但不出盘符：到「磁盘管理」看是否需要分配盘符。",
                "USB 值守", 4, "usb", ""));

            l.Add(Kb("usb-eject", "U 盘无法安全弹出 / 被占用", "弹出 安全移除 占用 无法弹出 u盘",
                "1) 关掉正在读写 U 盘的程序（资源管理器窗口、播放器、同步工具）。\r\n2) 「USB 值守」里选设备点「安全移除」，程序会先释放占用再弹出。\r\n3) 还提示占用：注销当前用户再弹，或关机后拔。\r\n4) 千万不要直接拔，容易损坏分区表。",
                "USB 值守", 4, "usb", ""));

            l.Add(Kb("usb-block", "USB 存储被禁用 / 白名单", "禁用 usb 存储 权限 策略 白名单 只允许",
                "1) 「USB 值守」可以查看当前 USB 存储策略与白名单。\r\n2) 需要只允许指定 U 盘：把设备加入白名单，其余拒绝。\r\n3) 解除禁用后重新插拔设备生效。\r\n4) 域环境可能被组策略强制覆盖，需在域控上调整。",
                "USB 值守", 4, "usb", ""));

            l.Add(Kb("net-nonet", "上不了网 / 网页打不开", "上网 断网 网页打不开 没网 网络 连接 网站",
                "1) 先看右下角网络图标：红叉 = 网线/网卡问题，黄色感叹号 = 能连不能上网。\r\n2) 能上 QQ 打不开网页：点下面「刷新 DNS 缓存」，再换浏览器试。\r\n3) 「网络管家」里检查 IP、网关、DNS 是否正确（网关一般 192.168.x.1）。\r\n4) ping 网关通、ping 外网不通 → 路由器/上级网络问题。\r\n5) 都不行：点「重置网络协议栈」，重启电脑后再试。",
                "网络管家", 5, "net", "flush_dns"));

            l.Add(Kb("net-dns", "DNS 解析失败 / 域名打不开", "dns 解析 域名 打不开 网站 hosts 解析失败",
                "1) 先刷新 DNS 缓存（下面按钮直接执行）。\r\n2) 「网络管家」把 DNS 改成 223.5.5.5 / 119.29.29.29 再测。\r\n3) 检查 hosts 里有没有把域名指到错误 IP（「网络管家」→ hosts）。\r\n4) nslookup 域名 看解析结果是否符合预期。\r\n5) 只有个别网站打不开，多半是 hosts 或代理设置问题。",
                "网络管家", 5, "net", "flush_dns"));

            l.Add(Kb("net-hosts", "修改 hosts / 屏蔽网站", "hosts 修改 域名 解析 屏蔽 映射",
                "1) 「网络管家」→「hosts」可以直接编辑，保存前会自动备份。\r\n2) 格式：IP 在前、域名在后，一行一条，例如 192.168.1.10 nas.local。\r\n3) 改完执行 ipconfig /flushdns 立即生效。\r\n4) 想屏蔽某站：把它指到 0.0.0.0。\r\n5) 改坏了用「hosts 备份」一键还原。",
                "网络管家", 5, "net", "flush_dns"));

            l.Add(Kb("net-ip", "IP 地址冲突 / IP 设置", "ip 地址 冲突 dhcp 静态 网关 子网掩码 设置",
                "1) 「网络管家」→「IP 配置」查看当前 IP、网关、DNS。\r\n2) 冲突提示：改成自动获取（DHCP），或换一个没人用的静态 IP。\r\n3) 静态 IP 要同网段、网关正确、子网掩码一致。\r\n4) 改完禁用再启用网卡，或重启生效。\r\n5) 需要批量配置时用「网络管家」的配置导入导出。",
                "网络管家", 5, "net", ""));

            l.Add(Kb("net-wifi", "WiFi 连不上 / 信号差", "wifi 无线 信号 连不上 密码 热点 无线网络",
                "1) 「网络管家」→「无线网络」查看可用热点与信号强度。\r\n2) 忘记网络后重连，排除保存的旧密码问题。\r\n3) 只有本机连不上：更新无线网卡驱动（「驱动备份」可还原）。\r\n4) 信号弱：换 5G/2.4G 频段，避开干扰、缩短距离。\r\n5) 公司网络可能需要认证页面，先用浏览器打开任意 http 网站触发。",
                "网络管家", 5, "net", ""));

            l.Add(Kb("sys-bsod", "电脑蓝屏 / 自动重启", "蓝屏 死机 重启 崩溃 bsod 0x 自动重启",
                "1) 先别急着重装：打开「日志哨兵」，筛选“系统”日志里的 Critical / Error，找蓝屏前后的记录。\r\n2) 记下蓝屏代码（如 0x0000007B、0x000000D1），代码指向的通常是驱动或内存。\r\n3) 最近装过驱动/更新？回退驱动或卸载更新。\r\n4) 内存条接触不良：关机断电后重插内存，或跑一次内存诊断。\r\n5) 系统文件损坏：到「系统修复」跑 SFC / DISM。",
                "日志哨兵", 6, "log", ""));

            l.Add(Kb("sys-slow", "电脑卡顿 / 开机慢", "卡 慢 卡顿 开机 启动 性能 反应慢",
                "1) 先看任务管理器 CPU/内存/磁盘占用，找出占用最高的程序。\r\n2) 「目录管家」清理临时文件与缓存（下面按钮可直接清）。\r\n3) 关掉不必要的开机启动项（「系统修复」→ 启动项）。\r\n4) C 盘空间低于 15% 会明显变慢，先把桌面/下载迁走。\r\n5) 机械硬盘做系统盘的话，换 SSD 提升最明显。",
                "目录管家", 10, "folder", "clean_temp"));

            l.Add(Kb("sys-cdisk", "C 盘空间不足", "c盘 空间 不足 满了 磁盘 红色 容量",
                "1) 「目录管家」→「空间分析」看哪些目录最占地方。\r\n2) 先清缓存与临时文件（下面按钮直接清）。\r\n3) 「大文件」按大小排序，删掉不用的镜像/安装包。\r\n4) 桌面、文档、下载可整目录迁到 D 盘（自动建 Junction，程序无感）。\r\n5) 微信/QQ 聊天文件单独迁走，往往能腾出几十 GB。",
                "目录管家", 10, "folder", "clean_temp"));

            l.Add(Kb("rt-0xc000007b", "程序报 0xc000007b 无法启动", "0xc000007b 无法启动 应用程序 错误 缺少 运行库",
                "1) 0xc000007b 基本是位数不匹配：32 位程序加载了 64 位 DLL（或相反），或者 DirectX/VC++ 运行库损坏。\r\n2) 「运行库医生」→「缺失依赖诊断」，选中这个 exe，看缺哪些 DLL、程序是 32 位还是 64 位。\r\n3) 按提示装对应位数的 VC++ 运行库（x64 和 x86 都装最省事）。\r\n4) 还报错：装 DirectX 最终用户运行库，再重启。\r\n5) 程序目录里有同名旧 DLL 时，删掉旧的再启动。",
                "运行库医生", 11, "runtime", ""));

            l.Add(Kb("rt-dll", "提示找不到 xxx.dll", "dll 找不到 缺少 丢失 msvcp vcruntime vcruntime140 api-ms-win",
                "1) 先确认缺的是哪个 DLL，不同 DLL 对应不同运行库。\r\n2) msvcp140 / vcruntime140 / vcruntime140_1 → 装 VC++ 2015-2022（x64 + x86）。\r\n3) msvcp120 / msvcr120 → VC++ 2013；msvcp110 → VC++ 2012。\r\n4) api-ms-win-crt-*.dll → 通用 C 运行库，Win7/8 装 KB2999226，Win10 以上用 SFC/DISM 修。\r\n5) 「运行库医生」有官方下载入口和一键修复，按提示走即可。",
                "运行库医生", 11, "runtime", ""));

            l.Add(Kb("rt-dotnet", ".NET Framework 初始化错误", "net framework 初始化 错误 0x800 组件 损坏",
                "1) 「运行库医生」看 .NET 2.0/3.5/4.x 是否齐全。\r\n2) 用「一键修复」里的 DISM /RestoreHealth 修组件存储。\r\n3) 再装一次 .NET Framework 4.8（覆盖安装可修复）。\r\n4) 老软件要 .NET 3.5：在「运行库医生」→「一键修复」里启用 .NET 3.5。\r\n5) 仍失败：到「日志哨兵」看 .NET Runtime 错误详情。",
                "运行库医生", 11, "runtime", ""));

            l.Add(Kb("rt-directx", "缺少 d3dx9 / xinput1_3 等 DirectX 组件", "directx d3dx9 xinput 游戏 缺少 directx9",
                "1) 这是 DirectX 9 遗留组件，Win10/11 默认不再自带。\r\n2) 装「DirectX 最终用户运行库」（dxwebsetup / directx_Jun2010_redist）。\r\n3) 「运行库医生」的修复方案里有对应安装项，勾选后一键修复。\r\n4) 装完重启程序再测。\r\n5) 注意别从第三方站点下 DLL 直接丢进系统目录，容易引入病毒。",
                "运行库医生", 11, "runtime", ""));

            l.Add(Kb("rep-sfc", "系统文件损坏 / SFC 修复", "sfc 系统文件 损坏 修复 dism scannow",
                "1) 「系统修复」里有一键 SFC 扫描（sfc /scannow），耗时约 10-30 分钟。\r\n2) SFC 修不好时先跑 DISM /Online /Cleanup-Image /RestoreHealth，再跑 SFC。\r\n3) 修复期间不要断电，日志在 CBS.log。\r\n4) 反复损坏：检查硬盘健康（SMART）与内存。\r\n5) 修复完重启一次再验证。",
                "系统修复", 7, "repair", ""));

            l.Add(Kb("rep-update", "Windows 更新失败", "更新 update 失败 补丁 0x800 安装不上",
                "1) 先跑「系统修复」里的更新组件修复（重置 SoftwareDistribution / catroot2）。\r\n2) 确认 C 盘有足够空间（至少 8 GB）。\r\n3) 时间/时区不对也会导致更新失败。\r\n4) 公司网络走 WSUS 时，需联系管理员放行。\r\n5) 记录错误码，可在「日志哨兵」里搜到对应组件日志。",
                "系统修复", 7, "repair", ""));

            l.Add(Kb("rep-netreset", "网络重置 / 修复网络组件", "重置 网络 netsh winsock 修复 网络组件",
                "1) 「系统修复」里有网络重置项，等价于 netsh winsock reset + int ip reset。\r\n2) 也可以点下面「重置网络协议栈」直接执行。\r\n3) 执行后需要重启电脑才完全生效。\r\n4) 重置会清掉代理与自定义 DNS，记好原配置。\r\n5) 重置后仍不行，检查网卡驱动与路由器。",
                "系统修复", 7, "repair", "net_reset"));

            l.Add(Kb("rep-icon", "桌面图标 / 快捷方式异常", "图标 快捷方式 白图标 丢失 桌面 desktop.ini 箭头",
                "1) 白图标：先重启资源管理器（下面按钮可执行），再清图标缓存。\r\n2) 「系统修复」→「桌面/快捷方式/图标」有 desktop.ini 修复、失效快捷方式归档、图标丢失修复。\r\n3) 快捷方式打不开：右键属性看目标路径是否还存在。\r\n4) 桌面文件不见了：检查是否被「目录管家」迁到了其他盘（看迁移记录）。\r\n5) 图标缓存重建后需要重新登录才完全生效。",
                "系统修复", 7, "repair", "restart_explorer"));

            l.Add(Kb("drv-backup", "驱动备份 / 重装系统前导出驱动", "驱动 备份 还原 导出 重装系统 网卡 驱动包",
                "1) 重装系统前：打开「驱动备份」→ 导出全部驱动到 U 盘或 D 盘。\r\n2) 重装后：同一界面「还原安装」，按目录批量装回。\r\n3) 只备份关键驱动（网卡/存储/芯片组）也能救急。\r\n4) 导出的驱动可作为「打印雷达」的本地驱动包来源。\r\n5) 备份包建议保留两份，别只放 C 盘。",
                "驱动备份", 8, "driver", ""));

            l.Add(Kb("drv-yellow", "设备管理器黄色感叹号", "感叹号 设备 驱动 未安装 未知设备 黄色",
                "1) 先点下面「打开设备管理器」，看是哪个设备、错误代码是多少。\r\n2) 代码 28 = 没装驱动：右键更新驱动，或到「驱动备份」还原。\r\n3) 代码 10/43 = 设备启动失败：换口/换线/断电重插，再更新驱动。\r\n4) 未知设备可先装芯片组驱动，很多“未知设备”就消失了。\r\n5) 打印机/扫描仪类问题回「打印雷达」「扫描搭档」处理。",
                "驱动备份", 8, "driver", "open_devmgr"));

            l.Add(Kb("reg-backup", "注册表误删 / 备份还原", "注册表 误删 还原 备份 导入 导出 reg",
                "1) 「注册表管理」写操作前会自动备份，先看「备份」列表找到改动前的那一份。\r\n2) 选中备份点还原，程序会先再备份一次当前状态。\r\n3) 也可以导出 .reg 手动导入。\r\n4) 不确定的键不要直接删，先导出留底。\r\n5) 系统起不来时只能进 PE 用注册表编辑器恢复。",
                "注册表管理", 9, "registry", ""));

            l.Add(Kb("reg-startup", "开机启动项太多 / 自启动管理", "启动项 开机启动 自启 慢 msconfig run",
                "1) 「注册表管理」可查看 Run / RunOnce 下的自启动项。\r\n2) 不确定用途的先禁用而不是删除，观察几天没问题再删。\r\n3) 任务计划里的自启在「系统修复」里也能看。\r\n4) 安全软件、输入法、云盘客户端是常见“拖慢开机”的元凶。\r\n5) 改完重启验证开机时间。",
                "注册表管理", 9, "registry", ""));

            l.Add(Kb("fld-move", "把桌面 / 文档 / 下载搬到 D 盘", "桌面 文档 下载 搬到 迁移 d盘 目录 空间 用户目录",
                "1) 「目录管家」→「用户目录」，勾选要迁的目录（默认桌面/文档/下载）。\r\n2) 选目标位置（如 D:\\Users\\你的名字），方式选「改注册表 + 建链接」最稳。\r\n3) 程序会先统计大小、做空间预检，再复制、校验、改注册表、建 Junction。\r\n4) 迁移记录里可以一键回滚。\r\n5) 迁移前关掉正在使用这些目录的程序（微信、IDE 等）。",
                "目录管家", 10, "folder", ""));

            l.Add(Kb("fld-wechat", "微信 / QQ 文件太占空间", "微信 qq 文件 缓存 占空间 聊天记录 wechat tencent",
                "1) 「目录管家」→「应用数据」能看到微信/QQ/浏览器数据目录及占用大小。\r\n2) 微信文件可整体迁到 D 盘，程序仍按原路径访问（Junction）。\r\n3) 微信自带“存储空间管理”也能清聊天文件，两边结合最省事。\r\n4) 迁移前退出微信/QQ，否则文件占用会导致复制失败。\r\n5) 清缓存不会删聊天记录，删聊天文件才会。",
                "目录管家", 10, "folder", ""));

            l.Add(Kb("fld-clean", "清理垃圾 / 缓存 / 临时文件", "垃圾 清理 缓存 temp 临时 磁盘 空间",
                "1) 点下面「清理临时文件」先清当前用户临时目录。\r\n2) 「目录管家」→「缓存清理」可清浏览器缓存、缩略图、Windows 更新缓存等。\r\n3) 删除走回收站，误删可还原。\r\n4) 想更彻底用「打开磁盘清理」清系统更新残留。\r\n5) 清理前保存好正在编辑的文档。",
                "目录管家", 10, "folder", "clean_temp"));

            l.Add(Kb("log-view", "查看系统错误日志", "日志 错误 事件 查看 诊断 蓝屏记录 事件查看器",
                "1) 「日志哨兵」会采集系统/应用日志并按严重级别归类。\r\n2) 按时间倒序看 Critical / Error，蓝屏前后通常有驱动或硬件报错。\r\n3) 可按来源筛选（如 PrintService、Disk、WHEA）。\r\n4) 右侧会给常见错误的修复建议。\r\n5) 需要给同事/厂商看时，导出报告即可。",
                "日志哨兵", 6, "log", ""));

            l.Add(Kb("log-report", "生成日志报告 / 导出诊断", "日志 报告 导出 采集 分析 诊断报告",
                "1) 「日志哨兵」→「采集日志」，选时间范围后开始采集。\r\n2) 采集完点「导出报告」，会生成带错误摘要的 HTML/TXT。\r\n3) 报告可直接发给厂商或留档。\r\n4) 采集较慢时会在后台执行，界面不卡。\r\n5) 敏感信息（用户名/路径）导出前留意一下。",
                "日志哨兵", 6, "log", ""));

            l.Add(Kb("chk-checkup", "一键体检 / 全面检查", "体检 检查 全面 系统 健康 状态 一键",
                "1) 首页「运维工具」里的「一键体检」会检查 9 大模块的关键项（共 19 项）。\r\n2) 也可以直接在这里问“体检一下”，我会实时读取磁盘、内存、打印机、服务状态给结论。\r\n3) 体检发现问题时，按建议进对应模块处理。\r\n4) 体检报告可导出留档。\r\n5) 建议每月至少跑一次。",
                "", -1, "", ""));

            l.Add(Kb("adm-admin", "为什么有些操作需要管理员权限", "管理员 权限 提权 为什么 需要 权限不足",
                "1) 重启服务、重置网络、改系统目录、装驱动都属于系统级操作，普通权限会被拒绝。\r\n2) 程序会在需要时提示提权，确认后以管理员身份重新执行。\r\n3) 想省事：右键程序「以管理员身份运行」。\r\n4) 公司电脑若被策略限制，需要联系 IT 分配权限。\r\n5) 普通查询类功能不需要管理员。",
                "", -1, "", ""));

            l.Add(Kb("net-fw", "共享 / 打印被防火墙拦截", "防火墙 端口 445 共享 访问 被拦 拦截",
                "1) 控制面板 → Windows Defender 防火墙 → 允许应用通过防火墙，勾选“文件和打印机共享”。\r\n2) 网络类型设为“专用网络”，公用网络默认限制更严。\r\n3) 第三方安全软件（360/火绒）也有网络防护，先临时关闭测试。\r\n4) 只放行必要端口：445（SMB）、139、9100（打印）。\r\n5) 改完在对方电脑重新访问验证。",
                "网络管家", 5, "net", ""));

            l.Add(Kb("prt-scan", "一体机扫描 / 打印都不正常", "一体机 扫描 打印 不正常 扫描不到 多功能",
                "1) 先确认打印是否正常：不正常先按“打印机脱机/打不出来”处理。\r\n2) 扫描走「扫描搭档」，配置扫描到 PC 的共享目录。\r\n3) 一体机固件版本过旧也会导致 SMB 扫描失败，能升级就升级。\r\n4) 网络型一体机建议固定 IP，避免 DHCP 换地址后失效。\r\n5) 驱动尽量用厂商完整包，不要只用系统自带通用驱动。",
                "扫描搭档", 2, "scan", ""));

            l.Add(Kb("sys-restart", "什么时候该重启电脑", "重启 需要重启 生效 重启电脑",
                "1) 装完驱动、改完网络协议栈、系统更新后都建议重启一次。\r\n2) 内存占用高、句柄泄漏（开机超过 7 天）也建议重启。\r\n3) 重启前保存工作，本程序不会自动重启电脑。\r\n4) 只想重启资源管理器：用「重启资源管理器」动作即可。\r\n5) 频繁需要重启才能恢复正常，说明有软件在泄漏资源，查日志定位。",
                "", -1, "", ""));

            return l;
        }

        static KbEntry Kb(string id, string title, string keywords, string answer, string module, int moduleIdx, string moduleId, string action)
        {
            KbEntry e = new KbEntry();
            e.Id = id;
            e.Title = title;
            e.Keywords = keywords;
            e.Answer = answer;
            e.Module = module;
            e.ModuleIdx = moduleIdx;
            e.ModuleId = moduleId;
            e.Action = action;
            return e;
        }
    }
}
