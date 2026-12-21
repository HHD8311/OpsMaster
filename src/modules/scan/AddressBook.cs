// 地址簿注入：识别设备品牌 -> 解析设备导出的 CSV 表头 -> 注入扫描目的地 -> 生成可回导的文件
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ScanToPc
{
    internal class BrandInfo
    {
        public string Ip = "";
        public string Brand = "未知";
        public string Server = "";
        public string Title = "";
        public string Url = "";
        public string MenuPath = "";
        public bool CsvSupported = true;
        public bool WebApiEnabled = false;
        public string AddressBookUrl = "";
        public string Note = "";
    }

    internal static class BrandDetector
    {
        public static BrandInfo Detect(string ip, Action<string> log)
        {
            BrandInfo b = new BrandInfo();
            b.Ip = ip;
            b.Url = "http://" + ip + "/";

            string body = null;
            string server = "";
            string[] cands = new string[] {
                "http://" + ip + "/", "https://" + ip + "/",
                "http://" + ip + ":8080/", "https://" + ip + ":8443/"
            };
            try { ServicePointManager.ServerCertificateValidationCallback = delegate { return true; }; }
            catch { }
            foreach (string url in cands)
            {
                body = TryGet(url, out server, log);
                if (!string.IsNullOrEmpty(body)) { b.Url = url; break; }
            }
            if (string.IsNullOrEmpty(body))
            {
                body = RawHttpGet(ip, 80, "/");
                if (string.IsNullOrEmpty(body)) body = RawHttpGet(ip, 80, "/wcd/index.html");
                if (!string.IsNullOrEmpty(body) && log != null)
                    log("HttpWebRequest 无响应，已改用底层 TCP 读取页面（长度 " + body.Length + "）");
            }
            if (string.IsNullOrEmpty(body)) body = "";
            Match m = Regex.Match(body, "<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            b.Title = m.Success ? Discovery.Clean(m.Groups[1].Value) : "";

            string probe = (server + " " + b.Title + " " + body).ToLowerInvariant();

            if (probe.Contains("web image monitor") || probe.Contains("ricoh"))
            {
                b.Brand = "理光 RICOH";
                b.Url = "http://" + ip + "/web/entry/zh/";
                b.MenuPath = "Web Image Monitor 登录 → [设备管理]/[设备] → [地址簿] → [维护] → [地址簿导入/导出]";
                b.Note = "理光导出的是多工作表 CSV，请用“全部”或含 SMB 列的表；导入时选“追加”而非“覆盖”。";
            }
            else if (probe.Contains("command center") || probe.Contains("kyocera") || probe.Contains("ecosys"))
            {
                b.Brand = "京瓷 KYOCERA";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "Command Center RX → [地址簿] → [机器地址簿] → 底部 [导入/导出] → 选择 CSV";
                b.Note = "京瓷的 CSV 首行是表头，列顺序必须与导出文件完全一致，不要手动增删列。";
            }
            else if (probe.Contains("bizhub") || probe.Contains("konica") || probe.Contains("minolta") ||
                     probe.Contains("web connection") || probe.Contains("/wcd/"))
            {
                b.Brand = "柯尼卡美能达";
                b.Url = "http://" + ip + "/wcd/index.html";
                b.AddressBookUrl = "http://" + ip + "/wcd/index.html?access=ABR_ABR";
                b.MenuPath = "Web Connection → [目的地注册] → [地址簿] → 新注册 → 扫描 → 文件(SMB)";
                b.Note = "柯美没有 CSV 批量导入；直连接口(WebAPI)默认关闭，返回 Webapi not supported。";
                b.CsvSupported = false;
                b.WebApiEnabled = ProbeWebApi(ip, log);
            }
            else if (probe.Contains("centreware") || probe.Contains("xerox") || probe.Contains("workcentre"))
            {
                b.Brand = "富士施乐 / Xerox";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "CentreWare Internet Services → [地址簿] → [导入] → 选 CSV 文件";
                b.Note = "施乐设备型号差异大，老机型可能需要先在 [通信簿] 里手工建一条再导出作模板。";
            }
            else if (probe.Contains("brother"))
            {
                b.Brand = "兄弟 Brother";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "Web Based Management → [地址簿] → [导出/导入] → 选择 CSV";
                b.Note = "兄弟部分机型地址簿导入限制在 100 条以内，且要求 UTF-8 编码。";
            }
            else if (probe.Contains("epson") || probe.Contains("web config"))
            {
                b.Brand = "爱普生 Epson";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "Web Config → [扫描] → [联系人] / [网络文件夹] → 导入 CSV";
                b.Note = "爱普生用“联系人 + 网络文件夹”两套概念，SMB 目的地注册在“网络文件夹”里。";
            }
            else if (probe.Contains("hp ") || probe.Contains("laserjet") || probe.Contains("officejet") || probe.Contains("embedded web server"))
            {
                b.Brand = "惠普 HP";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "HP 内嵌 Web 服务器 → [扫描] → [扫描到网络文件夹]（无 CSV 地址簿）";
                b.CsvSupported = false;
                b.Note = "惠普桌面机没有 CSV 地址簿导入，请直接在该页面新建“扫描到网络文件夹”，或在电脑侧用 WSD / eSCL 方式。";
            }
            else if (probe.Contains("canon") || probe.Contains("imagerunner") || probe.Contains("ir-adv") ||
                     probe.Contains("imageclass") || probe.Contains("i-sensys") || probe.Contains("remote ui"))
            {
                b.Brand = "佳能 Canon";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "远程用户界面 → [地址簿] → [新建收件人] → 类型选“文件服务器”(SMB)";
                b.Note = "佳能要先用“部门ID/系统管理员识别码”登录远程界面，才能在地址簿里新建收件人。";
            }
            else if (probe.Contains("sharp") || probe.Contains("mx-") || probe.Contains("remote operation") ||
                     probe.Contains("e-manual"))
            {
                b.Brand = "夏普 SHARP";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "设备网页 → [地址簿] → [添加] → 传送类型选“SMB/文件夹”";
                b.Note = "夏普部分机型地址簿入口在 [系统设置] → [地址簿]，需管理员身份。";
            }
            else if (probe.Contains("toshiba") || probe.Contains("topaccess") || probe.Contains("e-studio"))
            {
                b.Brand = "东芝 TOSHIBA";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "TopAccess → [注册] → [地址簿] → [添加] → 选“文件夹/SMB”";
                b.Note = "东芝 TopAccess 的新建入口在 [注册] 标签下，需要管理员登录。";
            }
            else
            {
                b.Brand = "未能识别品牌";
                b.Url = "http://" + ip + "/";
                b.MenuPath = "请在设备网页里找“地址簿 / 通讯簿 / Address Book”，通常带“导入/导出 CSV”";
                b.Note = "未识别不影响使用：导出 CSV 后本工具仍能按表头自动注入。";
            }

            if (log != null)
            {
                log("HTTP Server: " + (b.Server.Length > 0 ? b.Server : "(无)"));
                log("页面标题  : " + (b.Title.Length > 0 ? b.Title : "(无)"));
                log("判定品牌  : " + b.Brand);
            }
            return b;
        }

        // 探测柯美 WebAPI 是否启用（返回 not supported 即表示设备端未开启）
        private static bool ProbeWebApi(string ip, Action<string> log)
        {
            try
            {
                byte[] bb = Encoding.UTF8.GetBytes("{\"userName\":\"admin\",\"password\":\"\"}");
                using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                {
                    c.Connect(ip, 80);
                    c.ReceiveTimeout = 4000;
                    using (System.Net.Sockets.NetworkStream s = c.GetStream())
                    {
                        string h = "POST /wcd/api/v1/users/access_tokens HTTP/1.0\r\nHost: " + ip +
                                   "\r\nUser-Agent: ScanToPc\r\nContent-Type: application/json\r\nContent-Length: " +
                                   bb.Length + "\r\n\r\n";
                        byte[] hb = Encoding.ASCII.GetBytes(h);
                        s.Write(hb, 0, hb.Length);
                        s.Write(bb, 0, bb.Length);
                        s.Flush();
                        MemoryStream ms = new MemoryStream();
                        byte[] buf = new byte[8192];
                        while (true)
                        {
                            int n = 0;
                            try { n = s.Read(buf, 0, buf.Length); }
                            catch { break; }
                            if (n <= 0) break;
                            ms.Write(buf, 0, n);
                            if (ms.Length > 40000) break;
                        }
                        string t = Encoding.UTF8.GetString(ms.ToArray());
                        int idx = t.IndexOf("\r\n\r\n");
                        string body = idx > 0 ? t.Substring(idx + 4) : t;
                        bool unsupported = body.IndexOf("not supported", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (log != null)
                            log("WebAPI 状态: " + (unsupported ? "未启用（设备设置里关闭，返回 Webapi not supported）" : "已启用/需要认证"));
                        return !unsupported && t.IndexOf(" 200 ", StringComparison.Ordinal) > 0;
                    }
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("WebAPI 探测失败: " + ex.Message);
                return false;
            }
        }

        private static string RawHttpGet(string ip, int port, string path)
        {
            try
            {
                using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                {
                    c.Connect(ip, port);
                    c.ReceiveTimeout = 4000;
                    using (System.Net.Sockets.NetworkStream s = c.GetStream())
                    {
                        string req = "GET " + path + " HTTP/1.0\r\nHost: " + ip +
                                     "\r\nUser-Agent: Mozilla/5.0\r\n\r\n";
                        byte[] b = Encoding.ASCII.GetBytes(req);
                        s.Write(b, 0, b.Length);
                        s.Flush();
                        MemoryStream ms = new MemoryStream();
                        byte[] buf = new byte[8192];
                        while (true)
                        {
                            int n = 0;
                            try { n = s.Read(buf, 0, buf.Length); }
                            catch { break; }
                            if (n <= 0) break;
                            ms.Write(buf, 0, n);
                            if (ms.Length > 200000) break;
                        }
                        string text = Encoding.GetEncoding(936).GetString(ms.ToArray());
                        int idx = text.IndexOf("\r\n\r\n");
                        if (idx > 0) text = text.Substring(idx + 4);
                        return text;
                    }
                }
            }
            catch { return null; }
        }

        private static string TryGet(string url, out string server, Action<string> log)
        {
            server = "";
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = 3500;
                req.ReadWriteTimeout = 3500;
                req.UserAgent = "Mozilla/5.0 ScanToPc";
                req.Proxy = null;
                req.KeepAlive = false;
                req.AllowAutoRedirect = true;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    server = resp.Headers["Server"];
                    return ReadBody(resp);
                }
            }
            catch (WebException we)
            {
                HttpWebResponse r = we.Response as HttpWebResponse;
                if (r != null)
                {
                    try { server = r.Headers["Server"]; return ReadBody(r); }
                    catch { }
                }
                if (log != null) log(url + " → " + we.Message);
                return null;
            }
            catch (Exception ex)
            {
                if (log != null) log(url + " → " + ex.Message);
                return null;
            }
        }

        private static string ReadBody(HttpWebResponse resp)
        {
            using (Stream st = resp.GetResponseStream())
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int n;
                while ((n = st.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > 200000) break; }
                byte[] bytes = ms.ToArray();
                string cs = resp.CharacterSet;
                try { if (!string.IsNullOrEmpty(cs)) return Encoding.GetEncoding(cs).GetString(bytes); } catch { }
                try { return new UTF8Encoding(false, true).GetString(bytes); } catch { }
                return Encoding.GetEncoding(936).GetString(bytes);
            }
        }
    }

    // ------------------------------------------------------------------ CSV 处理
    internal static class AddressCsv
    {
        public enum Field { Ignore, Name, Host, Path, User, Password, Port, Protocol, Domain }

        // 分类表头：顺序很重要，password 必须在 user 之前
        public static Field Classify(string header)
        {
            string h = (header ?? "").ToLowerInvariant();
            h = h.Replace(" ", "").Replace("_", "").Replace("-", "").Replace("　", "");

            if (h.Contains("密码") || h.Contains("パスワード") || h.Contains("password")) return Field.Password;
            if (h.Contains("域名") || h.Contains("domain")) return Field.Domain;
            if (h.Contains("用户") || h.Contains("登录") || h.Contains("帳號") || h.Contains("账号") ||
                h.Contains("ユーザー") || h.Contains("user") || h.Contains("login") || h.Contains("account") ||
                h.Contains("アカウント"))
                return Field.User;
            if (h.Contains("协议") || h.Contains("プロトコル") || h.Contains("protocol")) return Field.Protocol;
            if (h.Contains("端口") || h.Contains("ポート") || h.Contains("port")) return Field.Port;
            if (h.Contains("路径") || h.Contains("文件夹") || h.Contains("フォルダ") || h.Contains("path") ||
                h.Contains("folder") || h.Contains("share") || h.Contains("共享名")) return Field.Path;
            if (h.Contains("主机") || h.Contains("服务器") || h.Contains("サーバ") || h.Contains("host") ||
                h.Contains("server")) return Field.Host;
            if (h.Contains("名称") || h.Contains("名前") || h.Contains("name") || h.Contains("昵称") ||
                h.Contains("display")) return Field.Name;
            return Field.Ignore;
        }

        public static char DetectDelimiter(string line)
        {
            int c = 0, s = 0, t = 0;
            foreach (char ch in line)
            {
                if (ch == ',') c++;
                else if (ch == ';') s++;
                else if (ch == '\t') t++;
            }
            if (s > c && s >= t) return ';';
            if (t > c && t > s) return '\t';
            return ',';
        }

        public static List<string[]> Parse(string text, char delim)
        {
            List<string[]> rows = new List<string[]>();
            List<string> cur = new List<string>();
            StringBuilder sb = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (quoted)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { sb.Append('"'); i++; }
                        else quoted = false;
                    }
                    else sb.Append(ch);
                }
                else
                {
                    if (ch == '"') quoted = true;
                    else if (ch == delim) { cur.Add(sb.ToString()); sb.Length = 0; }
                    else if (ch == '\r') { }
                    else if (ch == '\n')
                    {
                        cur.Add(sb.ToString()); sb.Length = 0;
                        rows.Add(cur.ToArray()); cur.Clear();
                    }
                    else sb.Append(ch);
                }
            }
            if (sb.Length > 0 || cur.Count > 0) { cur.Add(sb.ToString()); rows.Add(cur.ToArray()); }
            // 去掉全空行
            List<string[]> clean = new List<string[]>();
            foreach (string[] r in rows)
            {
                bool all = true;
                foreach (string x in r) if (!string.IsNullOrEmpty(x) && x.Trim().Length > 0) { all = false; break; }
                if (!all) clean.Add(r);
            }
            return clean;
        }

        public static string Encode(string s, char delim, Encoding enc)
        {
            bool needQuote = s.IndexOf(delim) >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0 || s.IndexOf('\r') >= 0;
            if (!needQuote) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        public class InjectResult
        {
            public string OutPath = "";
            public List<string> Filled = new List<string>();
            public List<string> Unmapped = new List<string>();
            public int ColumnCount;
            public string Error = "";
            public bool Ok { get { return Error.Length == 0; } }
        }

        public static InjectResult Inject(string srcFile, string entryName, string host, string sharePath,
                                          string user, string password, int port)
        {
            InjectResult res = new InjectResult();
            try
            {
                if (!File.Exists(srcFile)) { res.Error = "源 CSV 不存在"; return res; }
                byte[] raw = File.ReadAllBytes(srcFile);
                string text;
                Encoding srcEnc = new UTF8Encoding(false, true);
                try { text = new UTF8Encoding(false, true).GetString(raw); }
                catch { srcEnc = Encoding.GetEncoding(936); text = srcEnc.GetString(raw); }
                text = text.TrimStart('\uFEFF');

                char delim = ';';
                int nl = text.IndexOf('\n');
                string firstLine = nl > 0 ? text.Substring(0, nl) : text;
                delim = DetectDelimiter(firstLine);

                List<string[]> rows = Parse(text, delim);
                if (rows.Count == 0) { res.Error = "CSV 为空"; return res; }

                string[] header = rows[0];
                res.ColumnCount = header.Length;
                string[] row = new string[header.Length];
                for (int i = 0; i < row.Length; i++) row[i] = "";

                for (int i = 0; i < header.Length; i++)
                {
                    Field f = Classify(header[i]);
                    string val = "";
                    switch (f)
                    {
                        case Field.Name: val = entryName; break;
                        case Field.Host: val = host; break;
                        case Field.Path: val = sharePath; break;
                        case Field.User: val = user; break;
                        case Field.Password: val = password; break;
                        case Field.Port: val = port > 0 ? port.ToString() : ""; break;
                        case Field.Protocol: val = "SMB"; break;
                        case Field.Domain: val = Environment.MachineName; break;
                    }
                    if (f != Field.Ignore)
                    {
                        if (val.Length > 0)
                        {
                            row[i] = val;
                            res.Filled.Add(header[i].Trim() + " = " + val);
                        }
                        else res.Unmapped.Add(header[i].Trim());
                    }
                }

                StringBuilder sb = new StringBuilder();
                for (int r = 0; r < rows.Count; r++)
                {
                    string[] src = rows[r];
                    for (int i = 0; i < header.Length; i++)
                    {
                        string v = i < src.Length ? src[i] : "";
                        sb.Append(Encode(v, delim, srcEnc));
                        if (i < header.Length - 1) sb.Append(delim);
                    }
                    sb.Append("\r\n");
                }
                // 追加新条目
                for (int i = 0; i < row.Length; i++)
                {
                    sb.Append(Encode(row[i], delim, srcEnc));
                    if (i < row.Length - 1) sb.Append(delim);
                }
                sb.Append("\r\n");

                string dir = Path.GetDirectoryName(srcFile);
                string name = Path.GetFileNameWithoutExtension(srcFile);
                string outPath = Path.Combine(dir, name + "_已注入.csv");
                int n = 1;
                while (File.Exists(outPath))
                {
                    outPath = Path.Combine(dir, name + "_已注入(" + n + ").csv");
                    n++;
                }
                byte[] outBytes = srcEnc.GetBytes(sb.ToString());
                // 保持源编码；若源无 BOM 的 UTF-8，补 BOM 便于 Excel 查看
                if (srcEnc is UTF8Encoding)
                {
                    List<byte> withBom = new List<byte>();
                    withBom.Add(0xEF); withBom.Add(0xBB); withBom.Add(0xBF);
                    withBom.AddRange(outBytes);
                    outBytes = withBom.ToArray();
                }
                File.WriteAllBytes(outPath, outBytes);
                res.OutPath = outPath;
            }
            catch (Exception ex) { res.Error = ex.Message; }
            return res;
        }

        // 生成一个通用模板（设备没有导出功能时，手工在网页里建一条再导出更稳）
        public static string MakeTemplate(string dir, string brand)
        {
            string path = Path.Combine(dir, "地址簿模板_" + brand.Replace(" ", "_") + ".csv");
            string content = "名称,主机名,文件夹路径,登录用户,密码,协议,端口\r\n" +
                             "本机-扫描," + Environment.MachineName + ",ScanToPC,scanuser,Scan12345,SMB,445\r\n";
            File.WriteAllText(path, content, new UTF8Encoding(true));
            return path;
        }
    }
}
