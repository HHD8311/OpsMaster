using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace NetPilot
{
    // ================================================================
    //  IP 台账：一条内网设备 / 地址登记记录
    // ================================================================
    internal sealed class IpRecord
    {
        public string IP = "";
        public string Name = "";        // 设备名称
        public string Mac = "";         // MAC 地址（可为空，形如 AA-BB-CC-DD-EE-FF）
        public string Kind = "";        // 类别：服务器 / NAS / 打印机 / 网络设备 / 终端 / 其他
        public string Use = "";         // 用途 / 位置
        public string Domains = "";     // 绑定域名（空格 / 逗号分隔）
        public string Note = "";        // 备注

        // 运行时状态（不写入台账文件）
        public int Online = -1;         // -1 未检测  0 离线  1 在线  2 检测中
        public int LatencyMs = -1;
        public string OpenPorts = "";
        public DateTime CheckedAt = DateTime.MinValue;

        public IpRecord Clone()
        {
            IpRecord r = new IpRecord();
            r.IP = IP; r.Name = Name; r.Mac = Mac; r.Kind = Kind; r.Use = Use; r.Domains = Domains; r.Note = Note;
            return r;
        }
    }

    // ================================================================
    //  IP / MAC 小工具
    // ================================================================
    internal static class IpUtil
    {
        public static readonly string[] Kinds = new string[] { "服务器", "NAS", "打印机", "网络设备", "终端", "其他" };

        // 在线检测时探测的常用端口（在线主机）
        public static readonly int[] CommonPorts = new int[] { 22, 80, 443, 445, 3389, 9100, 515, 631, 8080 };
        // ICMP 被拦截时的兜底探测端口（尽量短小快速）
        public static readonly int[] FallbackPorts = new int[] { 445, 80, 443, 22, 3389, 9100 };

        public static bool IsPrivateIPv4(string ip)
        {
            if (!HostsDocument.IsValidIPv4(ip)) return false;
            string[] p = ip.Split('.');
            int a = int.Parse(p[0]), b = int.Parse(p[1]);
            if (a == 10) return true;
            if (a == 172 && b >= 16 && b <= 31) return true;
            if (a == 192 && b == 168) return true;
            return false;
        }

        // 0.0.0.0、127.x 回环、224+ 组播/保留 等不适合进设备台账的特殊地址
        public static bool IsSpecialIPv4(string ip)
        {
            if (!HostsDocument.IsValidIPv4(ip)) return true;
            string[] p = ip.Split('.');
            int a = int.Parse(p[0]);
            if (ip == "0.0.0.0") return true;
            if (a == 127) return true;
            if (a >= 224) return true;
            return false;
        }

        // 统一为大写、短横线分隔的 MAC：AA-BB-CC-DD-EE-FF；无法识别时返回原值去空白后的结果
        public static string NormalizeMac(string mac)
        {
            if (mac == null) return "";
            string s = mac.Trim().Replace(':', '-').Replace('.', '-').Replace(' ', '-').ToUpperInvariant();
            string hex = s.Replace("-", "");
            if (hex.Length == 12)
            {
                bool allHex = true;
                foreach (char c in hex)
                {
                    bool h = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F');
                    if (!h) { allHex = false; break; }
                }
                if (allHex)
                {
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < 12; i += 2)
                    {
                        if (i > 0) sb.Append('-');
                        sb.Append(hex, i, 2);
                    }
                    return sb.ToString();
                }
            }
            return s;
        }

        public static bool IsValidMac(string mac)
        {
            if (string.IsNullOrEmpty(mac)) return false;
            return Regex.IsMatch(mac, "^[0-9A-F]{2}(-[0-9A-F]{2}){5}$");
        }

        // 合法且为单播 MAC（排除广播 FF-FF-FF-FF-FF-FF、全零、组播 01-00-5E 等）
        public static bool IsUnicastMac(string mac)
        {
            if (!IsValidMac(mac)) return false;
            if (mac == "FF-FF-FF-FF-FF-FF" || mac == "00-00-00-00-00-00") return false;
            int first = Convert.ToInt32(mac.Substring(0, 2), 16);
            if ((first & 1) == 1) return false;   // 多播/广播位
            return true;
        }

        public static string KindOrDefault(string k)
        {
            if (string.IsNullOrEmpty(k)) return "其他";
            foreach (string x in Kinds) if (x == k) return k;
            return "其他";
        }

        public static string JoinInts(List<int> list)
        {
            if (list == null || list.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append(list[i]);
            }
            return sb.ToString();
        }
    }

    // ================================================================
    //  本机网络信息：网卡 / ARP 表 / Ping / TCP 端口探测
    // ================================================================
    internal sealed class AdapterInfo
    {
        public string Name = "", Desc = "", IPv4 = "", Mask = "", Gateway = "", Mac = "", Dns = "";
    }

    internal sealed class ArpEntry
    {
        public string IP = "", Mac = "", Type = "", Iface = "";
    }

    internal static class NetInfo
    {
        public static List<AdapterInfo> GetAdapters()
        {
            List<AdapterInfo> list = new List<AdapterInfo>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    IPInterfaceProperties ip;
                    try { ip = ni.GetIPProperties(); } catch { continue; }
                    string v4 = "", mask = "", gw = "", dns = "";
                    try
                    {
                        foreach (UnicastIPAddressInformation ua in ip.UnicastAddresses)
                        {
                            if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                            if (IPAddress.IsLoopback(ua.Address)) continue;
                            v4 = ua.Address.ToString();
                            try { if (ua.IPv4Mask != null) mask = ua.IPv4Mask.ToString(); } catch { }
                            break;
                        }
                    }
                    catch { }
                    if (v4.Length == 0) continue;
                    try
                    {
                        foreach (GatewayIPAddressInformation g in ip.GatewayAddresses)
                        {
                            if (g.Address.AddressFamily == AddressFamily.InterNetwork) { gw = g.Address.ToString(); break; }
                        }
                    }
                    catch { }
                    try
                    {
                        List<string> dl = new List<string>();
                        foreach (IPAddress dnsIp in ip.DnsAddresses)
                        {
                            if (dnsIp.AddressFamily == AddressFamily.InterNetwork && !dl.Contains(dnsIp.ToString())) dl.Add(dnsIp.ToString());
                        }
                        dns = string.Join(", ", dl.ToArray());
                    }
                    catch { }
                    string mac = "";
                    try
                    {
                        byte[] bytes = ni.GetPhysicalAddress().GetAddressBytes();
                        if (bytes != null && bytes.Length == 6)
                        {
                            StringBuilder sb = new StringBuilder();
                            for (int i = 0; i < bytes.Length; i++)
                            {
                                if (i > 0) sb.Append('-');
                                sb.Append(bytes[i].ToString("X2"));
                            }
                            mac = sb.ToString();
                        }
                    }
                    catch { }
                    AdapterInfo a = new AdapterInfo();
                    a.Name = ni.Name;
                    a.Desc = ni.Description;
                    a.IPv4 = v4; a.Mask = mask; a.Gateway = gw; a.Mac = mac; a.Dns = dns;
                    list.Add(a);
                }
            }
            catch { }
            // 有默认网关的排前面（通常是正在上网的主网卡）
            list.Sort(delegate(AdapterInfo x, AdapterInfo y)
            {
                int gx = string.IsNullOrEmpty(x.Gateway) ? 1 : 0;
                int gy = string.IsNullOrEmpty(y.Gateway) ? 1 : 0;
                if (gx != gy) return gx - gy;
                return string.CompareOrdinal(x.Name, y.Name);
            });
            return list;
        }

        // 主 IP：优先有网关的网卡，否则第一块活动网卡；没有则返回 ""
        public static string PrimaryIPv4(List<AdapterInfo> list)
        {
            if (list == null || list.Count == 0) return "";
            foreach (AdapterInfo a in list) if (!string.IsNullOrEmpty(a.Gateway)) return a.IPv4;
            return list[0].IPv4;
        }

        // 读取本机 ARP 邻居表（解析 arp -a 输出）
        public static List<ArpEntry> GetArpTable()
        {
            List<ArpEntry> list = new List<ArpEntry>();
            try
            {
                string output = "";
                NetConfig.RunTool("arp.exe", "-a", 4000, out output);
                Regex reIface = new Regex(@"(\d{1,3}(?:\.\d{1,3}){3})", RegexOptions.Compiled);
                Regex reRow = new Regex(@"^\s*(\d{1,3}(?:\.\d{1,3}){3})\s+([0-9A-Fa-f]{2}(?:[-:][0-9A-Fa-f]{2}){5})\s+(\S+)", RegexOptions.Compiled);
                string iface = "";
                foreach (string raw in output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    Match m = reRow.Match(raw);
                    if (!m.Success)
                    {
                        if (raw.IndexOf('.') >= 0 && raw.IndexOf('-') >= 0)
                        {
                            Match mi = reIface.Match(raw);
                            if (mi.Success) iface = mi.Groups[1].Value;
                        }
                        continue;
                    }
                    ArpEntry e = new ArpEntry();
                    e.IP = m.Groups[1].Value;
                    e.Mac = IpUtil.NormalizeMac(m.Groups[2].Value);
                    e.Type = m.Groups[3].Value;
                    e.Iface = iface;
                    bool dup = false;
                    foreach (ArpEntry x in list) if (x.IP == e.IP && x.Mac == e.Mac && x.Iface == e.Iface) { dup = true; break; }
                    if (!dup) list.Add(e);
                }
            }
            catch { }
            return list;
        }

        public static bool PingHost(string ip, int timeoutMs, out int ms)
        {
            ms = -1;
            try
            {
                using (Ping p = new Ping())
                {
                    PingReply r = p.Send(ip, timeoutMs);
                    if (r != null && r.Status == IPStatus.Success)
                    {
                        ms = (int)r.RoundtripTime;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public static bool TcpProbe(string ip, int port, int timeoutMs)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(ip, port, null, null);
                    bool done = ar.AsyncWaitHandle.WaitOne(timeoutMs, false);
                    if (!done) return false;
                    try { c.EndConnect(ar); return true; }
                    catch { return false; }
                }
            }
            catch { return false; }
        }

        public static List<int> ProbePorts(string ip, int[] ports, int timeoutMs)
        {
            List<int> open = new List<int>();
            if (ports == null) return open;
            foreach (int port in ports)
            {
                if (TcpProbe(ip, port, timeoutMs)) open.Add(port);
            }
            return open;
        }
    }

    // ================================================================
    //  IP 台账存储：data\ipbook.tsv（制表符分隔，UTF-8）
    //    首行：#!HostPilot-IPBook|v=1
    //    每行：IP \t 设备名称 \t MAC \t 类别 \t 用途/位置 \t 绑定域名 \t 备注
    // ================================================================
    internal sealed class IpBook
    {
        public const string Header = "#!HostPilot-IPBook|v=1";
        public List<IpRecord> Items = new List<IpRecord>();

        public static IpBook Load(string path)
        {
            IpBook b = new IpBook();
            try
            {
                if (!File.Exists(path)) return b;
                string text = HostsStore.DecodeHosts(File.ReadAllBytes(path));
                string norm = text.Replace("\r\n", "\n").Replace('\r', '\n');
                foreach (string raw in norm.Split('\n'))
                {
                    string line = raw;
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] p = line.Split('\t');
                    IpRecord r = new IpRecord();
                    r.IP = p.Length > 0 ? p[0].Trim() : "";
                    r.Name = p.Length > 1 ? p[1].Trim() : "";
                    r.Mac = p.Length > 2 ? IpUtil.NormalizeMac(p[2]) : "";
                    r.Kind = IpUtil.KindOrDefault(p.Length > 3 ? p[3].Trim() : "");
                    r.Use = p.Length > 4 ? p[4].Trim() : "";
                    r.Domains = p.Length > 5 ? p[5].Trim() : "";
                    r.Note = p.Length > 6 ? p[6].Trim() : "";
                    if (!HostsDocument.IsValidIPv4(r.IP)) continue;
                    b.Items.Add(r);
                }
            }
            catch { }
            return b;
        }

        public void Save(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.Append(Header).Append("\r\n");
                foreach (IpRecord r in Items)
                {
                    sb.Append(Clean(r.IP)).Append('\t')
                      .Append(Clean(r.Name)).Append('\t')
                      .Append(Clean(r.Mac)).Append('\t')
                      .Append(Clean(r.Kind)).Append('\t')
                      .Append(Clean(r.Use)).Append('\t')
                      .Append(Clean(r.Domains)).Append('\t')
                      .Append(Clean(r.Note)).Append("\r\n");
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        private static string Clean(string s)
        {
            if (s == null) return "";
            return s.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        public IpRecord FindByIp(string ip)
        {
            foreach (IpRecord r in Items) if (string.Equals(r.IP, ip, StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }

        // 返回存在重复的 IP → 重复条数
        public Dictionary<string, int> DuplicateIPs()
        {
            Dictionary<string, int> cnt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (IpRecord r in Items)
            {
                int n;
                cnt.TryGetValue(r.IP, out n);
                cnt[r.IP] = n + 1;
            }
            Dictionary<string, int> dup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, int> kv in cnt) if (kv.Value > 1) dup[kv.Key] = kv.Value;
            return dup;
        }

        // 从 hosts 已启用条目里收录「普通 IPv4」：同一 IP 的多个域名合并成一条记录；已登记的 IP 跳过
        public static List<IpRecord> FromHosts(List<HostsEntry> entries, IpBook book, out int skipped)
        {
            skipped = 0;
            List<string> order = new List<string>();
            Dictionary<string, List<string>> map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (HostsEntry e in entries)
            {
                if (!e.Enabled) continue;
                if (!HostsDocument.IsValidIPv4(e.IP) || IpUtil.IsSpecialIPv4(e.IP)) continue;
                List<string> list;
                if (!map.TryGetValue(e.IP, out list)) { list = new List<string>(); map[e.IP] = list; order.Add(e.IP); }
                foreach (string h in e.Hosts)
                {
                    bool exists = false;
                    foreach (string x in list) if (string.Equals(x, h, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
                    if (!exists) list.Add(h);
                }
            }
            List<IpRecord> added = new List<IpRecord>();
            foreach (string ip in order)
            {
                if (book.FindByIp(ip) != null) { skipped++; continue; }
                IpRecord r = new IpRecord();
                r.IP = ip;
                r.Kind = "其他";
                r.Domains = string.Join(", ", map[ip].ToArray());
                r.Note = "从 hosts 收录";
                book.Items.Add(r);
                added.Add(r);
            }
            return added;
        }
    }
}
