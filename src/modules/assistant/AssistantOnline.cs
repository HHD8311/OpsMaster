// ============================================================
//  智能问答 · 联网能力（v10.0）
//  · 免密钥通道：必应 RSS 检索 + 摘要整理（开箱可用）
//  · 可选大模型：OpenAI 兼容接口（DeepSeek / 通义 / Kimi / 本机 Ollama）
//  · 配置保存到 data\智能问答联网.ini，不上传任何密钥
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Xml;

namespace SmartAssist
{
    static class AssistantOnline
    {
        static bool loaded;
        static bool enabled = true;
        static string endpoint = "";
        static string key = "";
        static string model = "";

        static string CfgPath
        {
            get
            {
                string dir = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "data");
                try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); } catch { }
                return Path.Combine(dir, "智能问答联网.ini");
            }
        }

        static void Ensure()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
                if (!File.Exists(CfgPath)) return;
                string[] lines = File.ReadAllLines(CfgPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string s = lines[i];
                    int p = s.IndexOf('=');
                    if (p <= 0) continue;
                    string k = s.Substring(0, p).Trim();
                    string v = s.Substring(p + 1).Trim();
                    if (k == "enabled") enabled = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
                    else if (k == "endpoint") endpoint = v;
                    else if (k == "key") key = v;
                    else if (k == "model") model = v;
                }
            }
            catch { }
        }

        public static bool Enabled { get { Ensure(); return enabled; } }
        public static bool HasCustom { get { Ensure(); return endpoint.Length > 0; } }
        public static string ModelLabel
        {
            get
            {
                Ensure();
                if (!enabled) return "联网已关闭";
                if (endpoint.Length > 0) return "大模型 · " + (model.Length > 0 ? model : "自定义接口");
                return "联网检索 · 免密钥";
            }
        }

        public static void Save(bool on, string ep, string k, string md)
        {
            Ensure();
            enabled = on;
            endpoint = (ep == null) ? "" : ep.Trim().TrimEnd('/');
            if (k != null) key = k.Trim();
            model = (md == null) ? "" : md.Trim();
            loaded = true;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("enabled=" + (enabled ? "1" : "0"));
                sb.AppendLine("endpoint=" + endpoint);
                sb.AppendLine("key=" + key);
                sb.AppendLine("model=" + model);
                File.WriteAllText(CfgPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        public static string Ask(string q, out string err)
        {
            Ensure();
            err = "";
            if (endpoint.Length > 0)
            {
                string e1;
                string r = AskLlm(q, out e1);
                if (r != null && r.Length > 0) return r;
                string s = Search(q, out err);
                if (s != null && s.Length > 0)
                    return "大模型接口没有响应（" + e1 + "），已自动改用联网检索：\r\n\r\n" + s;
                err = e1 + " / " + err;
                return null;
            }
            return Search(q, out err);
        }

        // ── 免密钥：必应 RSS 检索 + 摘要 ──
        // 检索结果缓存：同一问题 30 分钟内直接给上次结果，不再等网络
        static readonly System.Collections.Generic.Dictionary<string, string> SearchCache =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly System.Collections.Generic.Dictionary<string, DateTime> SearchCacheAt =
            new System.Collections.Generic.Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        public static string Search(string q, out string err)
        {
            err = "";
            string ck = (q == null ? "" : q.Trim());
            lock (SearchCache)
            {
                string cached;
                DateTime at;
                if (SearchCache.TryGetValue(ck, out cached) && SearchCacheAt.TryGetValue(ck, out at)
                    && (DateTime.Now - at).TotalMinutes < 30)
                    return cached;
            }
            try
            {
                string url = "https://cn.bing.com/search?q=" + Uri.EscapeDataString(q + " 解决方法 步骤") + "&format=rss&count=10";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) OpsMaster/10.0";
                req.Timeout = 9000;
                req.ReadWriteTimeout = 9000;
                req.ServicePoint.ConnectionLimit = 8;
                string xml;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    xml = sr.ReadToEnd();

                XmlDocument doc = new XmlDocument();
                doc.LoadXml(xml);
                XmlNodeList items = doc.SelectNodes("//item");
                if (items == null || items.Count == 0) { err = "没有检索到结果"; return null; }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("【联网检索整理】");
                sb.AppendLine("问题：" + q);
                sb.AppendLine();

                // 关键词打分：过滤掉和问题无关的泛词结果
                List<string> words = BuildKeywords(q);
                List<SearchHit> hits = new List<SearchHit>();
                for (int i = 0; i < items.Count; i++)
                {
                    XmlNode it = items[i];
                    string title = NodeText(it, "title");
                    string desc = NodeText(it, "description");
                    string link = NodeText(it, "link");
                    if (title.Length == 0) continue;
                    desc = Regex.Replace(desc, "<[^>]+>", " ");
                    desc = HtmlDecode(desc);
                    desc = Regex.Replace(desc, "\\s+", " ").Trim();
                    string hay = (title + " " + desc).ToLower();
                    int score = 0;
                    for (int w = 0; w < words.Count; w++)
                        if (hay.IndexOf(words[w].ToLower(), StringComparison.Ordinal) >= 0) score++;
                    string[] boost = new string[] { "解决", "方法", "教程", "排查", "修复", "设置", "步骤" };
                    for (int b = 0; b < boost.Length; b++)
                        if (title.IndexOf(boost[b], StringComparison.Ordinal) >= 0) score += 2;
                    SearchHit hit = new SearchHit();
                    hit.Title = title; hit.Desc = desc; hit.Link = link; hit.Score = score;
                    hits.Add(hit);
                }
                hits.Sort(delegate(SearchHit a, SearchHit b) { return b.Score.CompareTo(a.Score); });
                int n = 0;
                for (int i = 0; i < hits.Count && n < 5; i++)
                {
                    SearchHit it = hits[i];
                    if (i >= 4 && it.Score == 0) break;
                    n++;
                    string desc = it.Desc;
                    if (desc.Length > 240) desc = desc.Substring(0, 240) + "…";
                    sb.AppendLine(n + ". " + it.Title);
                    if (desc.Length > 0) sb.AppendLine("   " + desc);
                    sb.AppendLine("   来源：" + it.Link);
                    sb.AppendLine();
                }
                if (n == 0)
                {
                    err = "没有检索到相关结果，换个说法再试";
                    return null;
                }
                sb.AppendLine("以上是联网检索到的公开资料摘要，按标题关键词逐条核对即可。");
                sb.AppendLine("想要连续对话式解答，可在「联网设置」里填自己的大模型接口（DeepSeek / 通义 / Kimi / 本机 Ollama 均可）。");
                string text = sb.ToString().Trim();
                lock (SearchCache)
                {
                    SearchCache[ck] = text;
                    SearchCacheAt[ck] = DateTime.Now;
                }
                return text;
            }
            catch (Exception ex)
            {
                // 网络抖一下：有旧结果就先给旧的，别让用户干等
                lock (SearchCache)
                {
                    string old;
                    if (SearchCache.TryGetValue(ck, out old) && old.Length > 0)
                        return "（网络较慢，以下是上次检索到的结果）\r\n\r\n" + old;
                }
                err = "联网检索失败：" + ex.Message;
                return null;
            }
        }

        class SearchHit
        {
            public string Title;
            public string Desc;
            public string Link;
            public int Score;
        }

        static readonly string[] StopWords = new string[] {
            "怎么", "如何", "什么", "为什", "可以", "一下", "解决", "方法", "步骤",
            "问题", "电脑", "请问", "我们", "我的", "办法", "出现", "提示", "显示"
        };

        static List<string> BuildKeywords(string q)
        {
            List<string> list = new List<string>();
            string raw = Regex.Replace(q, "[^\\u4e00-\\u9fa5A-Za-z0-9]+", " ");
            string[] segs = raw.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int s = 0; s < segs.Length; s++)
            {
                string seg = segs[s];
                if (Regex.IsMatch(seg, "^[A-Za-z0-9]+$"))
                {
                    if (seg.Length >= 3) list.Add(seg.ToLower());
                    continue;
                }
                if (seg.Length <= 4)
                {
                    if (Array.IndexOf(StopWords, seg) < 0 && list.IndexOf(seg) < 0) list.Add(seg);
                    continue;
                }
                for (int i = 0; i <= seg.Length - 2; i++)
                {
                    string w = seg.Substring(i, 2);
                    if (Array.IndexOf(StopWords, w) >= 0) continue;
                    if (list.IndexOf(w) < 0) list.Add(w);
                }
            }
            return list;
        }

        static string NodeText(XmlNode item, string name)
        {
            XmlNode n = item.SelectSingleNode(name);
            return n == null ? "" : n.InnerText.Trim();
        }

        static string HtmlDecode(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">")
                    .Replace("&quot;", "\"").Replace("&#39;", "'").Replace("&nbsp;", " ");
        }

        // ── 可选：OpenAI 兼容接口 ──
        public static string AskLlm(string q, out string err)
        {
            err = "";
            Ensure();
            if (endpoint.Length == 0) { err = "未配置大模型接口"; return null; }
            try
            {
                string url = endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
                    ? endpoint : endpoint + "/chat/completions";
                string sys = "你是「运维总管 OpsMaster」内置的 Windows 桌面运维助手。回答先用一句话给结论或最可能的原因，"
                    + "再给分步骤做法（1) 2) 3)），命令要完整可复制；涉及删除、格式化、改注册表、重装系统等风险操作先提醒备份；"
                    + "不确定时说明不确定点并给验证方法，不要编造菜单或命令。用简体中文，简洁。";
                sys += "\r\n本机环境：计算机名 " + Environment.MachineName + "，用户 " + Environment.UserName
                    + "，系统 " + Environment.OSVersion.VersionString + "。";

                Dictionary<string, object> body = new Dictionary<string, object>();
                body["model"] = model.Length > 0 ? model : "deepseek-chat";
                body["temperature"] = 0.4;
                body["max_tokens"] = 1200;
                List<object> msgs = new List<object>();
                msgs.Add(Msg("system", sys));
                msgs.Add(Msg("user", q));
                body["messages"] = msgs;

                JavaScriptSerializer js = new JavaScriptSerializer();
                string json = js.Serialize(body);

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Timeout = 90000;
                req.ReadWriteTimeout = 90000;
                if (key.Length > 0) req.Headers["Authorization"] = "Bearer " + key;
                byte[] data = Encoding.UTF8.GetBytes(json);
                req.ContentLength = data.Length;
                using (Stream rs = req.GetRequestStream()) rs.Write(data, 0, data.Length);

                string text;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    text = sr.ReadToEnd();

                Dictionary<string, object> obj = js.Deserialize<Dictionary<string, object>>(text);
                if (obj != null && obj.ContainsKey("choices"))
                {
                    object[] choices = obj["choices"] as object[];
                    if (choices != null && choices.Length > 0)
                    {
                        Dictionary<string, object> c0 = choices[0] as Dictionary<string, object>;
                        if (c0 != null && c0.ContainsKey("message"))
                        {
                            Dictionary<string, object> m0 = c0["message"] as Dictionary<string, object>;
                            if (m0 != null && m0.ContainsKey("content"))
                                return (m0["content"] == null ? "" : m0["content"].ToString()).Trim();
                        }
                    }
                }
                err = "接口没有返回有效内容";
                return null;
            }
            catch (WebException wex)
            {
                string detail = wex.Message;
                try
                {
                    if (wex.Response != null)
                        using (StreamReader sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                            detail += " " + sr.ReadToEnd();
                }
                catch { }
                if (detail.IndexOf("401") >= 0 || detail.IndexOf("403") >= 0)
                    detail = "接口拒绝访问（密钥无效或没有权限）：" + detail;
                err = detail;
                return null;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return null;
            }
        }

        static Dictionary<string, object> Msg(string role, string content)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["role"] = role;
            d["content"] = content;
            return d;
        }

        public static string Test()
        {
            Ensure();
            if (endpoint.Length > 0)
            {
                string err;
                string r = AskLlm("只回答四个字：联网正常", out err);
                return (r != null && r.Length > 0) ? "大模型连通：\r\n" + r : "大模型失败：" + err;
            }
            string e2;
            string s = Search("Windows 打印机脱机 解决方法", out e2);
            if (s == null) return "联网检索失败：" + e2;
            string[] lines = s.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Length && i < 6; i++) sb.AppendLine(lines[i]);
            return "联网检索正常：\r\n" + sb.ToString().Trim();
        }
    }

    // ── 联网设置窗口 ──
    class OnlineSettingsForm : Form
    {
        TextBox ep, ky, md;
        CheckBox on;
        Label result;
        bool ok;

        public OnlineSettingsForm()
        {
            Text = "联网问答设置";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Fusion.Pal.Bg;
            Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            ClientSize = new Size(580, 420);

            Label title = new Label();
            title.Text = "联网问答";
            title.Font = Fusion.Pal.FontUI(13F, FontStyle.Bold);
            title.ForeColor = Fusion.Pal.Text;
            title.AutoSize = true;
            title.Location = new Point(22, 18);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "不填接口时走内置「联网检索」：必应检索公开资料并整理，免密钥；填了自己的接口则走大模型对话。";
            sub.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            sub.ForeColor = Fusion.Pal.Sub;
            sub.AutoSize = false;
            sub.SetBounds(22, 46, 536, 38);
            Controls.Add(sub);

            on = new CheckBox();
            on.Text = "启用联网问答（关掉后只查本地知识库）";
            on.AutoSize = true;
            on.ForeColor = Fusion.Pal.Text;
            on.BackColor = Color.Transparent;
            on.Checked = AssistantOnline.Enabled;
            on.SetBounds(22, 90, 360, 24);
            Controls.Add(on);

            AddField("接口地址（OpenAI 兼容；留空 = 内置免密钥检索）", 126, out ep, "https://api.deepseek.com/v1");
            AddField("模型名称（留空用默认）", 186, out md, "deepseek-chat / qwen-plus / gpt-4o-mini");
            AddField("接口密钥（只保存在本机 data 目录）", 246, out ky, "sk-...");

            result = new Label();
            result.Text = "点「测试」可先验证联网是否能通。";
            result.ForeColor = Fusion.Pal.Sub;
            result.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            result.SetBounds(22, 306, 536, 60);
            Controls.Add(result);

            Button test = new Button();
            test.Text = "测试联网";
            test.SetBounds(22, 372, 96, 30);
            test.Click += delegate
            {
                result.ForeColor = Fusion.Pal.Sub;
                result.Text = "正在测试，请稍候……";
                test.Enabled = false;
                string cfgEp = ep.Text.Trim();
                if (cfgEp.Length > 0) AssistantOnline.Save(true, cfgEp, ky.Text, md.Text);
                Fusion.Async2.Run(this, delegate
                {
                    string r = AssistantOnline.Test();
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            result.Text = r;
                            result.ForeColor = r.StartsWith("联网检索正常") || r.StartsWith("大模型连通") ? Fusion.Pal.Ok : Fusion.Pal.Warn;
                            test.Enabled = true;
                        });
                    }
                    catch { }
                }, delegate { });
            };
            Controls.Add(test);

            Button save = new Button();
            save.Text = "保存";
            save.SetBounds(378, 372, 88, 30);
            save.Click += delegate
            {
                AssistantOnline.Save(on.Checked, ep.Text, ky.Text, md.Text);
                ok = true;
                Close();
            };
            Controls.Add(save);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(472, 372, 88, 30);
            cancel.Click += delegate { Close(); };
            Controls.Add(cancel);

            Fusion.Skin.Apply(this);
        }

        public bool Saved { get { return ok; } }

        void AddField(string label, int y, out TextBox box, string ph)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.ForeColor = Fusion.Pal.Sub;
            l.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            l.Location = new Point(22, y);
            Controls.Add(l);

            TextBox t = new TextBox();
            t.SetBounds(22, y + 20, 536, 26);
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Fusion.Pal.Card;
            t.ForeColor = Fusion.Pal.Text;
            Controls.Add(t);
            box = t;
        }
    }
}
