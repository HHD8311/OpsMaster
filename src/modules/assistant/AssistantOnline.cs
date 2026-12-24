// ============================================================
//  智能问答 · 联网能力（v10.5）
//  · 免密钥通道：必应 RSS 检索 + 摘要整理（开箱可用）
//  · 大模型：豆包（火山方舟）/ 千问（阿里云百炼）/ 自定义 OpenAI 兼容接口
//  · 默认「自动」：先豆包、再千问，都不可用才退回免密钥检索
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
        // 对话提供方：auto（默认）/ doubao / qwen / custom
        const string DoubaoUrl = "https://ark.cn-beijing.volces.com/api/v3/chat/completions";
        const string QwenUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions";
        const string DoubaoDefaultModel = "doubao-seed-1-6-flash-250828";
        const string QwenDefaultModel = "qwen-flash";

        static bool loaded;
        static bool enabled = true;
        static string provider = "auto";
        static string endpoint = "";      // 自定义接口（保留旧配置）
        static string key = "";
        static string model = "";
        static string doubaoKey = "";
        static string doubaoModel = DoubaoDefaultModel;
        static string qwenKey = "";
        static string qwenModel = QwenDefaultModel;
        static string lastLabel = "";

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
                    else if (k == "provider") provider = v;
                    else if (k == "endpoint") endpoint = v;
                    else if (k == "key") key = v;
                    else if (k == "model") model = v;
                    else if (k == "doubao_key") doubaoKey = v;
                    else if (k == "doubao_model") { if (v.Length > 0) doubaoModel = v; }
                    else if (k == "qwen_key") qwenKey = v;
                    else if (k == "qwen_model") { if (v.Length > 0) qwenModel = v; }
                }
                if (provider != "doubao" && provider != "qwen" && provider != "custom") provider = "auto";
            }
            catch { }
        }

        public static bool Enabled { get { Ensure(); return enabled; } }
        public static bool HasCustom { get { Ensure(); return endpoint.Length > 0; } }
        public static string Provider { get { Ensure(); return provider; } }
        public static string DoubaoKey { get { Ensure(); return doubaoKey; } }
        public static string DoubaoModel { get { Ensure(); return doubaoModel; } }
        public static string QwenKey { get { Ensure(); return qwenKey; } }
        public static string QwenModel { get { Ensure(); return qwenModel; } }
        public static string CustomEndpoint { get { Ensure(); return endpoint; } }
        public static string CustomModel { get { Ensure(); return model; } }

        // 本次回答实际用的是哪家（界面气泡右下角显示）
        public static string LastLabel { get { return lastLabel.Length > 0 ? lastLabel : ModelLabel; } }

        public static string ProviderLabel
        {
            get
            {
                Ensure();
                if (provider == "doubao") return "豆包";
                if (provider == "qwen") return "千问";
                if (provider == "custom") return "自定义接口";
                return "自动";
            }
        }

        // 顶栏胶囊用的短标签（宽度有限，只显示提供方，具体模型在设置里看）
        public static string ModelLabel
        {
            get
            {
                Ensure();
                if (!enabled) return "联网已关闭";
                bool d = doubaoKey.Length > 0;
                bool q = qwenKey.Length > 0;
                bool c = endpoint.Length > 0;
                if (provider == "doubao") return d ? "豆包 · 免费模型" : "豆包 · 未填密钥";
                if (provider == "qwen") return q ? "千问 · 免费模型" : "千问 · 未填密钥";
                if (provider == "custom") return c ? "自定义接口" : "自定义 · 未配置";
                string s = "";
                if (d) s += "豆包";
                if (q) s += (s.Length > 0 ? " → " : "") + "千问";
                if (c) s += (s.Length > 0 ? " → " : "") + "自定义";
                if (s.Length == 0) return "自动 · 免密钥检索";
                return "自动 · " + s;
            }
        }

        public static void Save(bool on, string prov, string dKey, string dModel, string qKey, string qModel,
                                string ep, string k, string md)
        {
            Ensure();
            enabled = on;
            provider = (prov == null) ? "auto" : prov.Trim();
            if (provider != "doubao" && provider != "qwen" && provider != "custom") provider = "auto";
            endpoint = (ep == null) ? "" : ep.Trim().TrimEnd('/');
            if (k != null) key = k.Trim();
            model = (md == null) ? "" : md.Trim();
            if (dKey != null) doubaoKey = dKey.Trim();
            if (qKey != null) qwenKey = qKey.Trim();
            doubaoModel = (dModel == null || dModel.Trim().Length == 0) ? DoubaoDefaultModel : dModel.Trim();
            qwenModel = (qModel == null || qModel.Trim().Length == 0) ? QwenDefaultModel : qModel.Trim();
            loaded = true;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("enabled=" + (enabled ? "1" : "0"));
                sb.AppendLine("provider=" + provider);
                sb.AppendLine("doubao_key=" + doubaoKey);
                sb.AppendLine("doubao_model=" + doubaoModel);
                sb.AppendLine("qwen_key=" + qwenKey);
                sb.AppendLine("qwen_model=" + qwenModel);
                sb.AppendLine("endpoint=" + endpoint);
                sb.AppendLine("key=" + key);
                sb.AppendLine("model=" + model);
                File.WriteAllText(CfgPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        // 一个可用的对话通道
        class Cand
        {
            public string Name;
            public string Url;
            public string Key;
            public string Model;
        }

        // 按当前选择拼出要尝试的通道（没填密钥的跳过）
        static List<Cand> BuildCands()
        {
            List<Cand> list = new List<Cand>();
            bool wantDoubao = (provider == "doubao" || provider == "auto");
            bool wantQwen = (provider == "qwen" || provider == "auto");
            bool wantCustom = (provider == "custom" || provider == "auto");
            if (wantDoubao && doubaoKey.Length > 0)
            {
                Cand c = new Cand();
                c.Name = "豆包"; c.Url = DoubaoUrl; c.Key = doubaoKey;
                c.Model = doubaoModel.Length > 0 ? doubaoModel : DoubaoDefaultModel;
                list.Add(c);
            }
            if (wantQwen && qwenKey.Length > 0)
            {
                Cand c = new Cand();
                c.Name = "千问"; c.Url = QwenUrl; c.Key = qwenKey;
                c.Model = qwenModel.Length > 0 ? qwenModel : QwenDefaultModel;
                list.Add(c);
            }
            if (wantCustom && endpoint.Length > 0)
            {
                Cand c = new Cand();
                c.Name = "自定义接口"; c.Url = endpoint; c.Key = key; c.Model = model;
                list.Add(c);
            }
            return list;
        }

        public static string Ask(string q, out string err)
        {
            Ensure();
            err = "";
            List<Cand> list = BuildCands();
            StringBuilder errs = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                Cand c = list[i];
                string e1;
                string r = AskLlmCore(c.Url, c.Key, c.Model, q, out e1);
                if (r != null && r.Length > 0)
                {
                    lastLabel = c.Name + " · " + (c.Model.Length > 0 ? c.Model : "默认模型");
                    return r;
                }
                if (errs.Length > 0) errs.Append("；");
                errs.Append(c.Name + "：" + e1);
            }

            string s = Search(q, out err);
            if (s != null && s.Length > 0)
            {
                lastLabel = "联网检索 · 免密钥";
                if (list.Count > 0)
                    return "大模型接口没有响应（" + errs.ToString() + "），已自动改用联网检索：\r\n\r\n" + s;
                return s;
            }
            if (list.Count == 0)
            {
                if (provider == "doubao") err = "豆包还没填密钥：点「联网设置」填火山方舟的 API Key";
                else if (provider == "qwen") err = "千问还没填密钥：点「联网设置」填阿里云百炼的 API Key";
                else if (provider == "custom") err = "自定义接口还没填地址";
            }
            else err = errs.ToString() + " / " + err;
            return null;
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

        // ── 大模型通道：OpenAI 兼容接口（豆包 / 千问 / 自定义） ──
        public static string AskLlm(string q, out string err)
        {
            Ensure();
            List<Cand> list = BuildCands();
            if (list.Count == 0) { err = "未配置大模型接口"; return null; }
            Cand c = list[0];
            string r = AskLlmCore(c.Url, c.Key, c.Model, q, out err);
            if (r != null && r.Length > 0) lastLabel = c.Name + " · " + c.Model;
            return r;
        }

        static string AskLlmCore(string ep, string apiKey, string md, string q, out string err)
        {
            err = "";
            try
            {
                string url = ep.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
                    ? ep : ep + "/chat/completions";
                string sys = "你是「运维总管 OpsMaster」内置的 Windows 桌面运维助手。回答先用一句话给结论或最可能的原因，"
                    + "再给分步骤做法（1) 2) 3)），命令要完整可复制；涉及删除、格式化、改注册表、重装系统等风险操作先提醒备份；"
                    + "不确定时说明不确定点并给验证方法，不要编造菜单或命令。用简体中文，简洁。";
                sys += "\r\n本机环境：计算机名 " + Environment.MachineName + "，用户 " + Environment.UserName
                    + "，系统 " + Environment.OSVersion.VersionString + "。";

                Dictionary<string, object> body = new Dictionary<string, object>();
                body["model"] = md.Length > 0 ? md : "gpt-4o-mini";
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
                if (apiKey.Length > 0) req.Headers["Authorization"] = "Bearer " + apiKey;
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
                int code = 0;
                string body = "";
                try
                {
                    HttpWebResponse hr = wex.Response as HttpWebResponse;
                    if (hr != null)
                    {
                        code = (int)hr.StatusCode;
                        using (StreamReader sr = new StreamReader(hr.GetResponseStream(), Encoding.UTF8))
                            body = sr.ReadToEnd();
                    }
                }
                catch { }
                err = FriendlyError(code, body, md, wex.Message);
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

        // 把大模型接口的错误翻译成用户能看懂的一句话
        static string FriendlyError(int code, string body, string model, string fallback)
        {
            string b = (body == null) ? "" : body;
            if (b.IndexOf("ModelNotOpen", StringComparison.OrdinalIgnoreCase) >= 0)
                return "账号还没开通模型「" + model + "」：到火山方舟控制台 → 模型广场 → 开通服务（有免费额度），开通后再试";
            if (b.IndexOf("InvalidEndpointOrModel", StringComparison.OrdinalIgnoreCase) >= 0
                || b.IndexOf("model_not_found", StringComparison.OrdinalIgnoreCase) >= 0)
                return "模型名「" + model + "」不存在或未开通：检查「模型名称」是否写错";
            if (code == 401 || code == 403)
                return "密钥无效或没有权限（HTTP " + code + "）：确认 API Key 复制完整、没有多余空格";
            if (code == 429)
                return "请求太频繁或免费额度已用完（HTTP 429）：等一会儿再试";
            if (code >= 500)
                return "服务端暂时异常（HTTP " + code + "）：稍后再试";
            Match mm = Regex.Match(b, "\"message\"\\s*:\\s*\"([^\"]{0,200})\"");
            if (mm.Success)
                return "接口返回 " + code + "：" + HtmlDecode(mm.Groups[1].Value);
            if (code > 0) return "接口返回 HTTP " + code + "（" + fallback + "）";
            return fallback;
        }

        public static string Test()
        {
            Ensure();
            List<Cand> list = BuildCands();
            if (list.Count > 0)
            {
                Cand c = list[0];
                string err;
                string r = AskLlmCore(c.Url, c.Key, c.Model, "只回答四个字：联网正常", out err);
                if (r != null && r.Length > 0)
                    return c.Name + "（" + c.Model + "）连通：\r\n" + r;
                return c.Name + " 失败：" + err;
            }
            if (provider == "doubao" || provider == "qwen" || provider == "custom")
            {
                if (provider == "doubao") return "豆包失败：还没填 API Key，点「联网设置」填入火山方舟密钥";
                if (provider == "qwen") return "千问失败：还没填 API Key，点「联网设置」填入阿里云百炼密钥";
                return "自定义接口失败：还没填接口地址";
            }
            string e2;
            string s = Search("Windows 打印机脱机 解决方法", out e2);
            if (s == null) return "联网检索失败：" + e2;
            string[] lines = s.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Length && i < 6; i++) sb.AppendLine(lines[i]);
            return "联网检索正常（豆包 / 千问未填密钥）：\r\n" + sb.ToString().Trim();
        }
    }

    // ── 联网设置窗口（v10.5：豆包 / 千问 / 自动） ──
    class OnlineSettingsForm : Form
    {
        ComboBox prov;
        TextBox dKey, dModel, qKey, qModel, ep, md, ky;
        CheckBox on;
        Label result;
        bool ok;

        static readonly string[] ProvText = {
            "自动（推荐：先豆包，再千问，都不可用退回免密钥检索）",
            "豆包 · 火山方舟（对话免费模型）",
            "千问 · 阿里云百炼（对话免费模型）",
            "自定义 OpenAI 兼容接口"
        };
        static readonly string[] ProvValue = { "auto", "doubao", "qwen", "custom" };

        public OnlineSettingsForm()
        {
            Text = "联网问答设置";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Fusion.Pal.Bg;
            Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            ClientSize = new Size(660, 566);

            Label title = new Label();
            title.Text = "联网问答";
            title.Font = Fusion.Pal.FontUI(13F, FontStyle.Bold);
            title.ForeColor = Fusion.Pal.Text;
            title.AutoSize = true;
            title.Location = new Point(22, 16);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "本地知识库答不上来时，交给豆包或千问的免费对话模型回答；两家都没配密钥时自动用内置「联网检索」（免密钥）。";
            sub.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            sub.ForeColor = Fusion.Pal.Sub;
            sub.AutoSize = false;
            sub.SetBounds(22, 44, 616, 34);
            Controls.Add(sub);

            on = new CheckBox();
            on.Text = "启用联网问答（关掉后只查本地知识库）";
            on.AutoSize = true;
            on.ForeColor = Fusion.Pal.Text;
            on.BackColor = Color.Transparent;
            on.Checked = AssistantOnline.Enabled;
            on.SetBounds(22, 82, 400, 24);
            Controls.Add(on);

            Label pl = new Label();
            pl.Text = "对话提供方";
            pl.AutoSize = true;
            pl.ForeColor = Fusion.Pal.Sub;
            pl.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            pl.Location = new Point(22, 119);
            Controls.Add(pl);

            prov = new ComboBox();
            prov.DropDownStyle = ComboBoxStyle.DropDownList;
            prov.SetBounds(112, 112, 526, 26);
            prov.Items.AddRange(ProvText);
            prov.SelectedIndex = ProviderIndex(AssistantOnline.Provider);
            Controls.Add(prov);

            AddSection("豆包 · 火山方舟（免费对话模型）", 150);
            AddRow("API Key", 172, out dKey, true);
            dKey.Text = AssistantOnline.DoubaoKey;
            AddRow("模型名称", 204, out dModel, false);
            dModel.Text = AssistantOnline.DoubaoModel;

            AddSection("千问 · 阿里云百炼（免费对话模型）", 244);
            AddRow("API Key", 266, out qKey, true);
            qKey.Text = AssistantOnline.QwenKey;
            AddRow("模型名称", 298, out qModel, false);
            qModel.Text = AssistantOnline.QwenModel;

            AddSection("自定义接口（可选，OpenAI 兼容）", 338);
            AddRow("接口地址", 360, out ep, false);
            ep.Text = AssistantOnline.CustomEndpoint;
            AddRow("模型名称", 392, out md, false);
            md.Text = AssistantOnline.CustomModel;
            AddRow("接口密钥", 424, out ky, true);

            result = new Label();
            result.Text = "密钥只保存在本机 data 目录；点「测试」可先验证选中的提供方能不能通。";
            result.ForeColor = Fusion.Pal.Sub;
            result.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            result.SetBounds(22, 462, 616, 46);
            Controls.Add(result);

            Button test = MakeBtn("测试联网", false);
            test.SetBounds(22, 516, 96, 30);
            test.Click += delegate
            {
                result.ForeColor = Fusion.Pal.Sub;
                result.Text = "正在测试，请稍候……";
                test.Enabled = false;
                SaveToConfig();
                Fusion.Async2.Run(this, delegate
                {
                    string r = AssistantOnline.Test();
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            result.Text = r;
                            result.ForeColor = (r.IndexOf("连通") >= 0 || r.IndexOf("正常") >= 0) ? Fusion.Pal.Ok : Fusion.Pal.Warn;
                            test.Enabled = true;
                        });
                    }
                    catch { }
                }, delegate { });
            };
            Controls.Add(test);

            Button save = MakeBtn("保存", true);
            save.SetBounds(458, 516, 88, 30);
            save.Click += delegate
            {
                SaveToConfig();
                ok = true;
                Close();
            };
            Controls.Add(save);

            Button cancel = MakeBtn("取消", false);
            cancel.SetBounds(552, 516, 88, 30);
            cancel.Click += delegate { Close(); };
            Controls.Add(cancel);

            Fusion.Skin.Apply(this);
        }

        public bool Saved { get { return ok; } }

        // 与对话页顶部按钮同一套外观（浅色/深色都清晰）
        static Button MakeBtn(string text, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            b.BackColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Card;
            b.ForeColor = primary ? Color.White : Fusion.Pal.Text;
            b.FlatAppearance.BorderColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Line;
            b.Cursor = Cursors.Hand;
            return b;
        }

        static int ProviderIndex(string v)
        {
            for (int i = 0; i < ProvValue.Length; i++) if (ProvValue[i] == v) return i;
            return 0;
        }

        void SaveToConfig()
        {
            int i = prov.SelectedIndex;
            if (i < 0 || i >= ProvValue.Length) i = 0;
            AssistantOnline.Save(on.Checked, ProvValue[i], dKey.Text, dModel.Text, qKey.Text, qModel.Text,
                ep.Text, ky.Text, md.Text);
        }

        void AddSection(string text, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = Fusion.Pal.Accent;
            l.Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);
            l.Location = new Point(22, y);
            Controls.Add(l);
        }

        void AddRow(string label, int y, out TextBox box, bool secret)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = false;
            l.SetBounds(38, y + 4, 68, 20);
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.ForeColor = Fusion.Pal.Sub;
            l.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            Controls.Add(l);

            TextBox t = new TextBox();
            t.SetBounds(112, y, 526, 26);
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Fusion.Pal.Card;
            t.ForeColor = Fusion.Pal.Text;
            if (secret) t.PasswordChar = '●';
            Controls.Add(t);
            box = t;
        }
    }
}
