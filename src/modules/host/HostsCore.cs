using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;

namespace NetPilot
{
    // ================================================================
    //  一条 hosts 记录：IP + 若干域名 + 行内注释 + 启用状态
    // ================================================================
    internal sealed class HostsEntry
    {
        public bool Enabled = true;
        public string IP = "";
        public List<string> Hosts = new List<string>();
        public string Comment = "";
        public int LineNo = -1;          // 来源行号（1 起始；新增条目为 -1）

        public string HostsText { get { return string.Join(" ", Hosts.ToArray()); } }

        public HostsEntry Clone()
        {
            HostsEntry e = new HostsEntry();
            e.Enabled = Enabled; e.IP = IP; e.Comment = Comment; e.LineNo = LineNo;
            e.Hosts = new List<string>(Hosts);
            return e;
        }

        public string Key { get { return (IP + "|" + HostsText).ToLowerInvariant(); } }
    }

    internal enum LineKind { Blank, Comment, Entry }

    internal sealed class HostsLine
    {
        public LineKind Kind = LineKind.Blank;
        public string Raw = "";
        public HostsEntry Entry;
    }

    // ================================================================
    //  hosts 文档模型：按行保留原始结构，条目可结构化编辑
    // ================================================================
    internal sealed class HostsDocument
    {
        public List<HostsLine> Lines = new List<HostsLine>();

        public List<HostsEntry> Entries
        {
            get
            {
                List<HostsEntry> list = new List<HostsEntry>();
                foreach (HostsLine l in Lines) if (l.Kind == LineKind.Entry && l.Entry != null) list.Add(l.Entry);
                return list;
            }
        }

        public int EnabledCount
        {
            get
            {
                int n = 0;
                foreach (HostsLine l in Lines) if (l.Kind == LineKind.Entry && l.Entry != null && l.Entry.Enabled) n++;
                return n;
            }
        }

        // ---------- 解析 ----------
        public static HostsDocument Parse(string text)
        {
            HostsDocument doc = new HostsDocument();
            if (text == null) text = "";
            string norm = text.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] arr = norm.Split('\n');
            int count = arr.Length;
            // 末尾换行产生的空元素不单独成行
            if (count > 0 && arr[count - 1].Length == 0) count--;
            for (int i = 0; i < count; i++)
            {
                string raw = arr[i];
                string t = raw.Trim();
                HostsLine line = new HostsLine();
                line.Raw = raw;
                if (t.Length == 0)
                {
                    line.Kind = LineKind.Blank;
                }
                else if (t[0] == '#')
                {
                    string inner = t.TrimStart('#').Trim();
                    HostsEntry e;
                    if (TryParseMapping(inner, false, out e))
                    {
                        e.LineNo = i + 1;
                        line.Kind = LineKind.Entry;
                        line.Entry = e;
                    }
                    else
                    {
                        line.Kind = LineKind.Comment;
                    }
                }
                else
                {
                    HostsEntry e;
                    if (TryParseMapping(t, true, out e))
                    {
                        e.LineNo = i + 1;
                        line.Kind = LineKind.Entry;
                        line.Entry = e;
                    }
                    else
                    {
                        line.Kind = LineKind.Comment;
                    }
                }
                doc.Lines.Add(line);
            }
            return doc;
        }

        // 解析 "IP host1 host2  # comment"；合法返回 true
        public static bool TryParseMapping(string s, bool enabled, out HostsEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(s)) return false;
            string body = s;
            string comment = "";
            int hash = s.IndexOf('#');
            if (hash >= 0)
            {
                body = s.Substring(0, hash);
                comment = s.Substring(hash + 1).Trim();
            }
            string[] tokens = body.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2) return false;
            if (!IsValidIP(tokens[0])) return false;
            // 至少一个域名 token 看起来像域名/主机名（避免把普通说明文字误判为条目）
            bool anyHost = false;
            for (int i = 1; i < tokens.Length; i++)
            {
                if (IsValidHostName(tokens[i])) { anyHost = true; break; }
            }
            if (!anyHost) return false;
            HostsEntry e = new HostsEntry();
            e.Enabled = enabled;
            e.IP = tokens[0];
            for (int i = 1; i < tokens.Length; i++) e.Hosts.Add(tokens[i]);
            e.Comment = comment;
            entry = e;
            return true;
        }

        // ---------- 序列化 ----------
        public string Serialize(bool normalize, string eol)
        {
            if (eol == null || eol.Length == 0) eol = "\r\n";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < Lines.Count; i++)
            {
                HostsLine l = Lines[i];
                string outLine;
                if (l.Kind == LineKind.Entry && l.Entry != null) outLine = FormatEntry(l.Entry, normalize);
                else if (l.Kind == LineKind.Comment) outLine = l.Raw ?? "";
                else outLine = "";
                sb.Append(outLine);
                sb.Append(eol);
            }
            return sb.ToString();
        }

        // 单行格式化：规范化时把域名列对齐到第 20 列（IPv6 长地址后留 1 个空格）
        public static string FormatEntry(HostsEntry e, bool normalize)
        {
            string prefix = e.Enabled ? "" : "# ";
            string hostsPart = string.Join(" ", e.Hosts.ToArray());
            string ip = e.IP ?? "";
            StringBuilder sb = new StringBuilder();
            sb.Append(prefix);
            sb.Append(ip);
            int pad = 1;
            if (normalize)
            {
                int target = 20;
                pad = target - (prefix.Length + ip.Length);
                if (pad < 1) pad = 1;
            }
            sb.Append(' ', pad);
            sb.Append(hostsPart);
            if (!string.IsNullOrEmpty(e.Comment))
            {
                sb.Append(normalize ? "   # " : "  # ");
                sb.Append(e.Comment);
            }
            return sb.ToString();
        }

        // ---------- 校验 ----------
        public static bool IsValidIPv4(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string[] parts = s.Split('.');
            if (parts.Length != 4) return false;
            for (int i = 0; i < 4; i++)
            {
                string p = parts[i];
                if (p.Length < 1 || p.Length > 3) return false;
                for (int k = 0; k < p.Length; k++) if (p[k] < '0' || p[k] > '9') return false;
                if (p.Length > 1 && p[0] == '0') return false;
                int v = int.Parse(p, CultureInfo.InvariantCulture);
                if (v < 0 || v > 255) return false;
            }
            return true;
        }

        public static bool IsValidIPv6(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf(':') < 0) return false;
            IPAddress addr;
            if (!IPAddress.TryParse(s, out addr)) return false;
            return addr.AddressFamily == AddressFamily.InterNetworkV6;
        }

        public static bool IsValidIP(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            s = s.Trim();
            if (s.IndexOf(':') >= 0) return IsValidIPv6(s);
            return IsValidIPv4(s);
        }

        public static bool IsValidHostName(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (s.Length > 253) return false;
            if (s[0] == '.' || s[s.Length - 1] == '.') return false;
            if (s[0] == '-' || s[s.Length - 1] == '-') return false;
            string[] labels = s.Split('.');
            for (int i = 0; i < labels.Length; i++)
            {
                string lb = labels[i];
                if (lb.Length < 1 || lb.Length > 63) return false;
                if (lb[0] == '-' || lb[lb.Length - 1] == '-') return false;
                for (int k = 0; k < lb.Length; k++)
                {
                    char c = lb[k];
                    bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                    if (!ok) return false;
                }
            }
            return true;
        }

        // 把用户输入（换行 / 空格 / 逗号 / 分号分隔）拆成域名列表（去重、保序、小写化判断）
        public static List<string> SplitHostTokens(string text)
        {
            List<string> res = new List<string>();
            if (string.IsNullOrEmpty(text)) return res;
            string sep = " \t\r\n,;，；、";
            string[] arr = text.Split(sep.ToCharArray(), StringSplitOptions.RemoveEmptyEntries);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in arr)
            {
                string s = raw.Trim();
                if (s.Length == 0) continue;
                if (seen.Add(s)) res.Add(s);
            }
            return res;
        }

        // ---------- 冲突检测 ----------
        // 对已启用条目：同一域名映射到不同 IP → "冲突"；同一域名出现多次且 IP 相同 → "重复"
        public static Dictionary<HostsEntry, string> FindConflicts(IEnumerable<HostsEntry> entries)
        {
            Dictionary<HostsEntry, string> result = new Dictionary<HostsEntry, string>();
            Dictionary<string, List<HostsEntry>> map = new Dictionary<string, List<HostsEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (HostsEntry e in entries)
            {
                if (!e.Enabled) continue;
                foreach (string h in e.Hosts)
                {
                    string k = h.ToLowerInvariant();
                    // localhost 允许同时出现 127.0.0.1 与 ::1（IPv4/IPv6 双栈回环），不算冲突
                    if (k == "localhost" || k == "localhost.localdomain" || k == "ip6-localhost" || k == "ip6-loopback") continue;
                    List<HostsEntry> lst;
                    if (!map.TryGetValue(k, out lst)) { lst = new List<HostsEntry>(); map[k] = lst; }
                    if (!lst.Contains(e)) lst.Add(e);
                }
            }
            foreach (KeyValuePair<string, List<HostsEntry>> kv in map)
            {
                if (kv.Value.Count < 2) continue;
                HashSet<string> ips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (HostsEntry e in kv.Value) ips.Add(e.IP);
                bool diff = ips.Count > 1;
                foreach (HostsEntry e in kv.Value)
                {
                    string cur;
                    result.TryGetValue(e, out cur);
                    if (cur == "冲突") continue;
                    result[e] = diff ? "冲突" : "重复";
                }
            }
            return result;
        }

        // ---------- 编辑操作 ----------
        public HostsLine AddEntry(HostsEntry e, string groupComment)
        {
            if (!string.IsNullOrEmpty(groupComment))
            {
                HostsLine cl = new HostsLine();
                cl.Kind = LineKind.Comment;
                cl.Raw = "# " + groupComment;
                Lines.Add(cl);
            }
            HostsLine nl = new HostsLine();
            nl.Kind = LineKind.Entry;
            nl.Entry = e;
            Lines.Add(nl);
            return nl;
        }

        public void RemoveEntry(HostsEntry e)
        {
            for (int i = Lines.Count - 1; i >= 0; i--)
            {
                if (Lines[i].Kind == LineKind.Entry && ReferenceEquals(Lines[i].Entry, e)) { Lines.RemoveAt(i); return; }
            }
        }
    }

    // ================================================================
    //  应用设置（data\settings.ini）
    // ================================================================
    internal sealed class AppSettings
    {
        public bool AutoBackup = true;
        public bool FlushDnsAfterSave = true;
        public bool NormalizeOnSave = true;
        public bool ShowDisabled = true;
        public int MaxBackups = 50;
        public string PublicDns = "223.5.5.5";
        public string EncodingName = "utf-8";   // utf-8 | ansi
        public string Eol = "crlf";             // crlf | lf

        public string NewLine { get { return Eol == "lf" ? "\n" : "\r\n"; } }

        public static AppSettings Load(string path)
        {
            AppSettings s = new AppSettings();
            try
            {
                if (!File.Exists(path)) return s;
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim();
                    string v = line.Substring(i + 1).Trim();
                    switch (k.ToLowerInvariant())
                    {
                        case "autobackup": s.AutoBackup = v == "1" || v.ToLowerInvariant() == "true"; break;
                        case "flushdnsaftersave": s.FlushDnsAfterSave = v == "1" || v.ToLowerInvariant() == "true"; break;
                        case "normalizeonsave": s.NormalizeOnSave = v == "1" || v.ToLowerInvariant() == "true"; break;
                        case "showdisabled": s.ShowDisabled = v == "1" || v.ToLowerInvariant() == "true"; break;
                        case "maxbackups": int mb; if (int.TryParse(v, out mb) && mb >= 0 && mb <= 999) s.MaxBackups = mb; break;
                        case "publicdns": if (HostsDocument.IsValidIP(v)) s.PublicDns = v; break;
                        case "encoding": s.EncodingName = v.ToLowerInvariant() == "ansi" ? "ansi" : "utf-8"; break;
                        case "eol": s.Eol = v.ToLowerInvariant() == "lf" ? "lf" : "crlf"; break;
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# NetPilot 设置文件（可手动编辑，逐项对应界面上的开关）");
            sb.AppendLine("autobackup=" + (AutoBackup ? "1" : "0"));
            sb.AppendLine("flushdnsaftersave=" + (FlushDnsAfterSave ? "1" : "0"));
            sb.AppendLine("normalizeonsave=" + (NormalizeOnSave ? "1" : "0"));
            sb.AppendLine("showdisabled=" + (ShowDisabled ? "1" : "0"));
            sb.AppendLine("maxbackups=" + MaxBackups);
            sb.AppendLine("publicdns=" + PublicDns);
            sb.AppendLine("encoding=" + EncodingName);
            sb.AppendLine("eol=" + Eol);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }

    // ================================================================
    //  备份信息 / 方案信息 / 模板
    // ================================================================
    internal sealed class BackupInfo
    {
        public string FilePath = "";
        public DateTime Time;
        public long Size;
        public string Note = "";
        public int EntryCount;
        public int EnabledCount;
    }

    internal sealed class ProfileInfo
    {
        public string Name = "";
        public string FilePath = "";
        public DateTime Updated;
        public string Note = "";
        public int EntryCount;
        public bool Builtin = false;
    }

    internal sealed class HostsTemplate
    {
        public string Name = "";
        public string Category = "";
        public string Description = "";
        public string[] Lines = new string[0];

        public int EntryCount
        {
            get
            {
                int n = 0;
                foreach (string l in Lines)
                {
                    HostsEntry e;
                    if (HostsDocument.TryParseMapping(l, true, out e)) n++;
                }
                return n;
            }
        }
    }

    internal static class TemplateLib
    {
        public static List<HostsTemplate> All()
        {
            List<HostsTemplate> list = new List<HostsTemplate>();

            list.Add(Make("屏蔽常见广告与统计",
                "网络净化",
                "把常见广告联盟、统计脚本域名指向 0.0.0.0（黑洞地址），减少网页与 App 里的广告请求。个别网站若依赖这些域名加载内容，把对应条目禁用即可。",
                new string[] {
                    "0.0.0.0 ad.doubleclick.net",
                    "0.0.0.0 doubleclick.net",
                    "0.0.0.0 securepubads.g.doubleclick.net",
                    "0.0.0.0 stats.g.doubleclick.net",
                    "0.0.0.0 googleads.g.doubleclick.net",
                    "0.0.0.0 pagead2.googlesyndication.com",
                    "0.0.0.0 tpc.googlesyndication.com",
                    "0.0.0.0 googleadservices.com",
                    "0.0.0.0 adservice.google.com",
                    "0.0.0.0 www.googletagservices.com",
                    "0.0.0.0 www.google-analytics.com",
                    "0.0.0.0 ads.yahoo.com",
                    "0.0.0.0 ad.adsrvr.org"
                }));

            list.Add(Make("屏蔽国内常见广告域名",
                "网络净化",
                "屏蔽腾讯广点通、字节穿山甲等国内常见广告投放与统计域名。适合减少 App 内开屏广告请求；若某应用出现图片/视频无法加载，可逐条禁用排查。",
                new string[] {
                    "0.0.0.0 gdt.qq.com",
                    "0.0.0.0 e.qq.com",
                    "0.0.0.0 mi.gdt.qq.com",
                    "0.0.0.0 v.gdt.qq.com",
                    "0.0.0.0 pgdt.gtimg.cn",
                    "0.0.0.0 ads.toutiao.com",
                    "0.0.0.0 pangolin-sdk-toutiao.com",
                    "0.0.0.0 log-api.pangolin-sdk-toutiao.com",
                    "0.0.0.0 open.e.kuaishou.com",
                    "0.0.0.0 ad.xiaomi.com"
                }));

            list.Add(Make("屏蔽 Windows 遥测上报",
                "系统隐私",
                "阻止 Windows 向微软发送诊断遥测与广告追踪数据。不会影响系统更新；部分预览体验、反馈中心功能可能受轻微影响。",
                new string[] {
                    "0.0.0.0 vortex.data.microsoft.com",
                    "0.0.0.0 vortex-win.data.microsoft.com",
                    "0.0.0.0 telemetry.microsoft.com",
                    "0.0.0.0 telemetry.dropbox.com",
                    "0.0.0.0 settings-win.data.microsoft.com",
                    "0.0.0.0 watson.telemetry.microsoft.com",
                    "0.0.0.0 choice.microsoft.com",
                    "0.0.0.0 m.adnxs.com",
                    "0.0.0.0 tsfe.trafficshaping.dsp.mp.microsoft.com",
                    "0.0.0.0 displaycatalog.mp.microsoft.com"
                }));

            list.Add(Make("本地开发常用映射",
                "开发调试",
                "给本机开发环境准备一组好记的域名（如 api.dev.local、admin.dev.local），全部指向 127.0.0.1。按项目需要改成自己的子域名即可。",
                new string[] {
                    "127.0.0.1 dev.local",
                    "127.0.0.1 api.dev.local",
                    "127.0.0.1 admin.dev.local",
                    "127.0.0.1 static.dev.local",
                    "127.0.0.1 upload.dev.local",
                    "127.0.0.1 ws.dev.local"
                }));

            list.Add(Make("局域网服务器命名",
                "内网映射",
                "给局域网里的 NAS、打印机、OA/ERP 等设备起可读的名字。示例 IP 为 192.168.1.x，导入后请改成你所在网段的真实地址。",
                new string[] {
                    "192.168.1.10 nas.local",
                    "192.168.1.10 files.local",
                    "192.168.1.20 printer.local",
                    "192.168.1.20 scanner.local",
                    "192.168.1.30 oa.local",
                    "192.168.1.31 erp.local"
                }));

            list.Add(Make("限制娱乐网站（家长控制）",
                "访问限制",
                "把短视频与网页小游戏站点指向 0.0.0.0，实现本机屏蔽。需要时逐条禁用即可恢复；不建议在办公主机上整组启用。",
                new string[] {
                    "0.0.0.0 www.douyin.com",
                    "0.0.0.0 douyin.com",
                    "0.0.0.0 www.kuaishou.com",
                    "0.0.0.0 www.4399.com",
                    "0.0.0.0 www.7k7k.com",
                    "0.0.0.0 www.7k7k.com.cn"
                }));

            return list;
        }

        private static HostsTemplate Make(string name, string category, string desc, string[] lines)
        {
            HostsTemplate t = new HostsTemplate();
            t.Name = name; t.Category = category; t.Description = desc; t.Lines = lines;
            return t;
        }
    }

    // ================================================================
    //  hosts 存储：读写 / 备份 / 方案 / 日志
    // ================================================================
    internal sealed class HostsStore
    {
        public readonly string AppDir;
        public readonly string DataDir;
        public readonly string BackupDir;
        public readonly string LogDir;
        public readonly string ProfileDir;
        public readonly string SettingsFile;
        public readonly string HostsPath;
        public readonly bool IsAdmin;
        public readonly string DefaultHostsText;

        public HostsStore(string appDir, string hostsOverride)
        {
            AppDir = appDir;
            if (!string.IsNullOrEmpty(hostsOverride)) HostsPath = hostsOverride;
            else HostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\drivers\etc\hosts");

            // 数据目录优先放在程序目录下；不可写时退回 %LocalAppData%\NetPilot
            string data = Path.Combine(appDir, "data");
            try
            {
                Directory.CreateDirectory(data);
                Directory.CreateDirectory(Path.Combine(data, "backups"));
                Directory.CreateDirectory(Path.Combine(data, "logs"));
                Directory.CreateDirectory(Path.Combine(data, "profiles"));
                string probe = Path.Combine(data, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch
            {
                data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetPilot");
                Directory.CreateDirectory(Path.Combine(data, "backups"));
                Directory.CreateDirectory(Path.Combine(data, "logs"));
                Directory.CreateDirectory(Path.Combine(data, "profiles"));
            }
            DataDir = data;
            BackupDir = Path.Combine(data, "backups");
            LogDir = Path.Combine(data, "logs");
            ProfileDir = Path.Combine(data, "profiles");
            SettingsFile = Path.Combine(data, "settings.ini");
            IsAdmin = CheckAdmin();
            DefaultHostsText = BuildDefaultHostsText();
        }

        public static bool CheckAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static string BuildDefaultHostsText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Copyright (c) 1993-2009 Microsoft Corp.");
            sb.AppendLine("#");
            sb.AppendLine("# This is a sample HOSTS file used by Microsoft TCP/IP for Windows.");
            sb.AppendLine("#");
            sb.AppendLine("# This file contains the mappings of IP addresses to host names. Each");
            sb.AppendLine("# entry should be kept on an individual line. The IP address should");
            sb.AppendLine("# be placed in the first column followed by the corresponding host name.");
            sb.AppendLine("# The IP address and the host name should be separated by at least one");
            sb.AppendLine("# space.");
            sb.AppendLine("#");
            sb.AppendLine("# Additionally, comments (such as these) may be inserted on individual");
            sb.AppendLine("# lines or following the machine name denoted by a '#' symbol.");
            sb.AppendLine("#");
            sb.AppendLine("# For example:");
            sb.AppendLine("#");
            sb.AppendLine("#      102.54.94.97     rhino.acme.com          # source server");
            sb.AppendLine("#       38.25.63.10     x.acme.com              # x client host");
            sb.AppendLine("");
            sb.AppendLine("# localhost name resolution is handled within DNS itself.");
            sb.AppendLine("#\t127.0.0.1       localhost");
            sb.AppendLine("#\t::1             localhost");
            return sb.ToString();
        }

        // ---------- 编码识别 ----------
        public static string DecodeHosts(byte[] bytes)
        {
            if (bytes == null) return "";
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            try
            {
                UTF8Encoding strict = new UTF8Encoding(false, true);
                return strict.GetString(bytes);
            }
            catch
            {
                return Encoding.Default.GetString(bytes);
            }
        }

        public static byte[] EncodeHosts(string text, string encodingName)
        {
            if (encodingName == "ansi") return Encoding.Default.GetBytes(text);
            return new UTF8Encoding(false).GetBytes(text);
        }

        // ---------- 读 hosts ----------
        public string ReadHostsText(out bool readOnlyAttr, out DateTime modified)
        {
            readOnlyAttr = false;
            modified = DateTime.MinValue;
            if (!File.Exists(HostsPath))
            {
                return DefaultHostsText;
            }
            FileAttributes attrs = File.GetAttributes(HostsPath);
            readOnlyAttr = (attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly;
            modified = File.GetLastWriteTime(HostsPath);
            byte[] bytes = File.ReadAllBytes(HostsPath);
            return DecodeHosts(bytes);
        }

        public void ClearReadOnly()
        {
            if (!File.Exists(HostsPath)) return;
            FileAttributes attrs = File.GetAttributes(HostsPath);
            if ((attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                File.SetAttributes(HostsPath, attrs & ~FileAttributes.ReadOnly);
        }

        // 写入 hosts（失败抛出带中文说明的异常）
        public void WriteHosts(string text, string encodingName)
        {
            if (!IsAdmin) throw new UnauthorizedAccessException("当前不是管理员身份运行，无法写入系统 hosts 文件。");
            if (!File.Exists(HostsPath)) throw new FileNotFoundException("找不到 hosts 文件：" + HostsPath);
            FileAttributes attrs = File.GetAttributes(HostsPath);
            if ((attrs & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                throw new IOException("hosts 文件带有“只读”属性，写入被拒绝。请到“设置”页解除只读锁定后重试。");
            byte[] bytes = EncodeHosts(text, encodingName);
            byte[] original = null;   // 写入前的原始内容，校验失败时用于回滚
            try
            {
                original = File.ReadAllBytes(HostsPath);
                WriteHostsBytesAtomic(bytes);
            }
            catch (UnauthorizedAccessException)
            {
                throw new IOException("没有写入 hosts 的权限（可能被安全软件拦截），请确认以管理员身份运行并检查杀毒软件。");
            }
            catch (IOException ex)
            {
                throw new IOException("写入 hosts 失败：" + ex.Message + "（可能被安全软件锁定，请重试或暂时关闭防护）");
            }
            // 回读校验
            byte[] back = File.ReadAllBytes(HostsPath);
            string backText = DecodeHosts(back);
            if (!string.Equals(backText, DecodeHosts(bytes), StringComparison.Ordinal))
            {
                // 内容已被改坏：先恢复原始内容，避免“提示失败但文件已被覆盖”
                if (original != null)
                {
                    try { WriteHostsBytesAtomic(original); } catch { }
                }
                throw new IOException("写入后回读内容不一致，hosts 可能被其他程序或安全软件改动，请重试。");
            }
        }

        // 原子写入 hosts：先写同目录临时文件，再整体替换，避免写一半截断原文件
        private void WriteHostsBytesAtomic(byte[] bytes)
        {
            string tmp = HostsPath + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, bytes);
                try
                {
                    // 同一分区内替换（tmp 与 hosts 同目录）
                    File.Replace(tmp, HostsPath, null);
                }
                catch (Exception)
                {
                    // 部分文件系统/安全软件不支持 Replace，退化为覆盖复制（tmp 由 finally 清理）
                    File.Copy(tmp, HostsPath, true);
                }
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        // ---------- 备份 ----------
        public BackupInfo CreateBackup(string note)
        {
            Directory.CreateDirectory(BackupDir);
            string srcText = DefaultHostsText;
            if (File.Exists(HostsPath)) srcText = DecodeHosts(File.ReadAllBytes(HostsPath));
            DateTime now = DateTime.Now;
            string safeNote = SanitizeFileName(string.IsNullOrEmpty(note) ? "手动备份" : note);
            if (safeNote.Length > 24) safeNote = safeNote.Substring(0, 24);
            string name = string.Format("hosts_{0:yyyyMMdd_HHmmss_fff}__{1}.bak", now, safeNote);
            string path = Path.Combine(BackupDir, name);
            File.WriteAllText(path, srcText, new UTF8Encoding(false));
            BackupInfo info = MakeBackupInfo(path, srcText);
            info.Time = now;
            info.Note = note;
            EnforceRetention();
            Log("备份", "创建备份 " + name);
            return info;
        }

        public List<BackupInfo> ListBackups()
        {
            List<BackupInfo> list = new List<BackupInfo>();
            try
            {
                if (!Directory.Exists(BackupDir)) return list;
                foreach (string f in Directory.GetFiles(BackupDir, "hosts_*.bak"))
                {
                    try
                    {
                        string text = DecodeHosts(File.ReadAllBytes(f));
                        BackupInfo b = MakeBackupInfo(f, text);
                        list.Add(b);
                    }
                    catch { }
                }
            }
            catch { }
            list.Sort(delegate(BackupInfo a, BackupInfo b) { return b.Time.CompareTo(a.Time); });
            return list;
        }

        private BackupInfo MakeBackupInfo(string path, string text)
        {
            BackupInfo b = new BackupInfo();
            b.FilePath = path;
            FileInfo fi = new FileInfo(path);
            b.Size = fi.Length;
            b.Time = fi.LastWriteTime;
            HostsDocument d = HostsDocument.Parse(text);
            b.EntryCount = d.Entries.Count;
            b.EnabledCount = d.EnabledCount;
            string fn = Path.GetFileNameWithoutExtension(path);
            // 格式 hosts_yyyyMMdd_HHmmss_fff__备注
            try
            {
                string[] seg = fn.Split(new string[] { "__" }, 2, StringSplitOptions.None);
                if (seg.Length == 2) b.Note = seg[1];
                string ts = seg[0].Substring("hosts_".Length);
                DateTime t;
                if (DateTime.TryParseExact(ts, "yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out t))
                { b.Time = t; b.Note = seg.Length == 2 ? seg[1] : ""; }
            }
            catch { b.Note = "备份"; }
            if (string.IsNullOrEmpty(b.Note)) b.Note = "备份";
            return b;
        }

        private void EnforceRetention()
        {
            try
            {
                AppSettings s = AppSettings.Load(SettingsFile);
                if (s.MaxBackups <= 0) return;
                List<BackupInfo> list = ListBackups();
                for (int i = s.MaxBackups; i < list.Count; i++)
                {
                    try { File.Delete(list[i].FilePath); } catch { }
                }
            }
            catch { }
        }

        public void DeleteBackup(BackupInfo b)
        {
            if (b == null) return;
            try { File.Delete(b.FilePath); Log("备份", "删除备份 " + Path.GetFileName(b.FilePath)); } catch { }
        }

        public string ReadBackupText(BackupInfo b)
        {
            return DecodeHosts(File.ReadAllBytes(b.FilePath));
        }

        public static string SanitizeFileName(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char c in s)
            {
                bool ok = true;
                foreach (char b in bad) if (c == b) { ok = false; break; }
                if (c == ' ' || c == '\\' || c == '/' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|') ok = false;
                sb.Append(ok ? c : '_');
            }
            return sb.ToString().Trim();
        }

        // ---------- 方案 ----------
        public List<ProfileInfo> ListProfiles()
        {
            List<ProfileInfo> list = new List<ProfileInfo>();
            if (Directory.Exists(ProfileDir))
            {
                foreach (string f in Directory.GetFiles(ProfileDir, "*.hosts"))
                {
                    try { list.Add(ReadProfileInfo(f)); } catch { }
                }
            }
            list.Sort(delegate(ProfileInfo a, ProfileInfo b) { return b.Updated.CompareTo(a.Updated); });
            return list;
        }

        private ProfileInfo ReadProfileInfo(string path)
        {
            ProfileInfo p = new ProfileInfo();
            p.FilePath = path;
            p.Name = Path.GetFileNameWithoutExtension(path);
            string text = DecodeHosts(File.ReadAllBytes(path));
            string firstLine = "";
            int nl = text.IndexOf('\n');
            if (nl >= 0) { firstLine = text.Substring(0, nl).Trim(); text = text.Substring(nl + 1); }
            p.Updated = File.GetLastWriteTime(path);
            p.Note = "";
            if (firstLine.StartsWith("#!HostPilot-Profile"))
            {
                // #!HostPilot-Profile|updated=...|note=...
                string rest = firstLine.Substring("#!HostPilot-Profile".Length).TrimStart('|');
                string[] kv = rest.Split('|');
                foreach (string item in kv)
                {
                    int eq = item.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = item.Substring(0, eq).Trim();
                    string v = item.Substring(eq + 1).Trim();
                    if (k == "note") p.Note = v;
                    else if (k == "updated")
                    {
                        DateTime t;
                        if (DateTime.TryParseExact(v, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) p.Updated = t;
                    }
                }
            }
            HostsDocument d = HostsDocument.Parse(StripProfileHeader(text));
            p.EntryCount = d.Entries.Count;
            return p;
        }

        public string StripProfileHeader(string text)
        {
            string t = text.Replace("\r\n", "\n");
            if (t.StartsWith("#!HostPilot-Profile"))
            {
                int nl = t.IndexOf('\n');
                return nl >= 0 ? t.Substring(nl + 1) : "";
            }
            return text;
        }

        public string ReadProfileContent(ProfileInfo p)
        {
            return StripProfileHeader(DecodeHosts(File.ReadAllBytes(p.FilePath)));
        }

        public ProfileInfo SaveProfile(string name, string note, string hostsContent)
        {
            name = SanitizeFileName(name);
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("方案名称不能为空");
            Directory.CreateDirectory(ProfileDir);
            string path = Path.Combine(ProfileDir, name + ".hosts");
            string header = "#!HostPilot-Profile|updated=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "|note=" + (note ?? "").Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
            string content = header + "\r\n" + hostsContent;
            File.WriteAllText(path, content, new UTF8Encoding(false));
            Log("方案", "保存方案「" + name + "」");
            return ReadProfileInfo(path);
        }

        public void DeleteProfile(ProfileInfo p)
        {
            try { File.Delete(p.FilePath); Log("方案", "删除方案「" + p.Name + "」"); } catch { }
        }

        public ProfileInfo BuiltinProfile()
        {
            ProfileInfo p = new ProfileInfo();
            p.Name = "Windows 默认 hosts";
            p.Note = "系统原始模板，恢复默认时使用";
            p.Builtin = true;
            p.Updated = DateTime.MinValue;
            HostsDocument d = HostsDocument.Parse(DefaultHostsText);
            p.EntryCount = d.Entries.Count;
            return p;
        }

        // ---------- 日志 ----------
        public void Log(string action, string detail)
        {
            try
            {
                Directory.CreateDirectory(LogDir);
                string f = Path.Combine(LogDir, "hosts_" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                string line = string.Format("[{0:HH:mm:ss}] {1} | {2}{3}", DateTime.Now, action, detail, Environment.NewLine);
                File.AppendAllText(f, line, new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
