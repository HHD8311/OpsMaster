using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace NetPilot
{
    // ================================================================
    //  本机网卡配置（IP / 掩码 / 网关 / DNS / 启停状态）
    //  数据来源：WMI（Win32_NetworkAdapter + Win32_NetworkAdapterConfiguration）
    //           + 注册表 Tcpip\Parameters\Interfaces\{GUID}\NameServer 判断静态 DNS
    // ================================================================
    internal sealed class AdapterConfig
    {
        public int Index;
        public string Name = "";        // 连接名（netsh 使用的名称，如「以太网」「WLAN」）
        public string Desc = "";        // 网卡型号描述
        public string Mac = "";
        public string SettingId = "";   // 注册表 Interfaces\{GUID}
        public bool Enabled = true;     // NetEnabled
        public bool Connected = false;  // NetConnectionStatus == 2
        public int StatusCode = 0;
        public string IPv4 = "";
        public string Mask = "";
        public string Gateway = "";
        public bool IsDhcp = true;
        public bool IsDnsManual = false;
        public List<string> StaticDns = new List<string>();   // 手动配置的 DNS（NameServer）
        public List<string> Dns = new List<string>();         // 当前生效的 DNS（含 DHCP 下发的）

        public string DnsText { get { return Dns.Count == 0 ? "" : string.Join(", ", Dns.ToArray()); } }

        public string StatusText
        {
            get
            {
                if (!Enabled) return "已禁用";
                if (Connected) return "已连接";
                if (StatusCode == 7) return "网线未连接";
                return "未连接";
            }
        }
    }

    internal sealed class DnsPreset
    {
        public string Name = "", Ipa = "", Ipb = "", Note = "";
        public DnsPreset(string name, string a, string b, string note) { Name = name; Ipa = a; Ipb = b; Note = note; }
    }

    // 网络配置方案（类似 NetSetMan / Simple IP Config 的预设，可一键载入后应用）
    internal sealed class NetProfile
    {
        public string Name = "";
        public string Adapter = "";
        public string IpMode = "dhcp";   // dhcp | static
        public string Ip = "", Mask = "", Gateway = "";
        public string DnsMode = "auto";  // auto | manual
        public string Dns1 = "", Dns2 = "";
        public string Note = "";
    }

    internal static class NetConfig
    {
        public const string ModeDhcp = "dhcp";
        public const string ModeStatic = "static";
        public const string ModeAuto = "auto";
        public const string ModeManual = "manual";

        public static readonly DnsPreset[] DnsPresets = new DnsPreset[]
        {
            new DnsPreset("阿里 DNS", "223.5.5.5", "223.6.6.6", "阿里公共 DNS"),
            new DnsPreset("腾讯 DNS", "119.29.29.29", "182.254.116.116", "腾讯 DNSPod 公共 DNS"),
            new DnsPreset("114 DNS", "114.114.114.114", "114.114.115.115", "114 公共 DNS"),
            new DnsPreset("Google", "8.8.8.8", "8.8.4.4", "Google Public DNS"),
            new DnsPreset("Cloudflare", "1.1.1.1", "1.0.0.1", "Cloudflare 1.1.1.1"),
            new DnsPreset("Quad9", "9.9.9.9", "149.112.112.112", "Quad9 安全 DNS"),
            new DnsPreset("OpenDNS", "208.67.222.222", "208.67.220.220", "OpenDNS Home"),
            new DnsPreset("AdGuard", "94.140.14.14", "94.140.15.15", "AdGuard DNS（可拦截广告域名）"),
            new DnsPreset("广东电信 DNS", "202.96.128.86", "202.96.128.166", "中国电信 广东宽带 DNS（全省通用）"),
            new DnsPreset("广东联通 DNS", "210.21.196.6", "221.5.88.88", "中国联通 广东宽带 DNS"),
            new DnsPreset("广东移动 DNS", "211.136.20.203", "211.136.20.204", "中国移动 广东宽带 DNS")
        };

        // ============================================================
        //  枚举本机网卡（含已禁用 / 未连接的网卡）
        // ============================================================
        public static List<AdapterConfig> GetAdapterConfigs()
        {
            List<AdapterConfig> list = new List<AdapterConfig>();
            Dictionary<int, AdapterConfig> map = new Dictionary<int, AdapterConfig>();
            try
            {
                using (ManagementObjectSearcher s1 = new ManagementObjectSearcher(
                    "SELECT InterfaceIndex, NetConnectionID, Description, NetEnabled, NetConnectionStatus, MACAddress FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL"))
                {
                    try { s1.Options.Timeout = TimeSpan.FromSeconds(5); } catch { }
                    foreach (ManagementObject mo in s1.Get())
                    {
                        try
                        {
                            AdapterConfig a = new AdapterConfig();
                            a.Index = Convert.ToInt32(mo["InterfaceIndex"]);
                            a.Name = Convert.ToString(mo["NetConnectionID"] ?? "");
                            a.Desc = Convert.ToString(mo["Description"] ?? "");
                            object en = mo["NetEnabled"];
                            a.Enabled = en != null && Convert.ToBoolean(en);
                            object st = mo["NetConnectionStatus"];
                            a.StatusCode = st == null ? 0 : Convert.ToInt32(st);
                            a.Connected = a.Enabled && a.StatusCode == 2;
                            a.Mac = IpUtil.NormalizeMac(Convert.ToString(mo["MACAddress"] ?? ""));
                            if (a.Name.Length > 0) map[a.Index] = a;
                        }
                        catch { }
                    }
                }
                using (ManagementObjectSearcher s2 = new ManagementObjectSearcher(
                    "SELECT InterfaceIndex, IPAddress, IPSubnet, DefaultIPGateway, DNSServerSearchOrder, DHCPEnabled, IPEnabled, MACAddress, Description, SettingID FROM Win32_NetworkAdapterConfiguration"))
                {
                    try { s2.Options.Timeout = TimeSpan.FromSeconds(5); } catch { }
                    foreach (ManagementObject mo in s2.Get())
                    {
                        try
                        {
                            int idx = Convert.ToInt32(mo["InterfaceIndex"]);
                            AdapterConfig a;
                            if (!map.TryGetValue(idx, out a)) continue;
                            object dh = mo["DHCPEnabled"];
                            a.IsDhcp = dh == null || Convert.ToBoolean(dh);
                            if (a.Desc.Length == 0) a.Desc = Convert.ToString(mo["Description"] ?? "");
                            if (a.Mac.Length == 0) a.Mac = IpUtil.NormalizeMac(Convert.ToString(mo["MACAddress"] ?? ""));
                            a.SettingId = Convert.ToString(mo["SettingID"] ?? "");
                            string[] ips = mo["IPAddress"] as string[];
                            string[] masks = mo["IPSubnet"] as string[];
                            a.IPv4 = ""; a.Mask = "";
                            if (ips != null)
                            {
                                for (int i = 0; i < ips.Length; i++)
                                {
                                    if (ips[i] != null && HostsDocument.IsValidIPv4(ips[i]))
                                    {
                                        a.IPv4 = ips[i];
                                        if (masks != null && i < masks.Length && NormalizeMask(masks[i]).Length > 0) a.Mask = NormalizeMask(masks[i]);
                                        break;
                                    }
                                }
                            }
                            a.Gateway = "";
                            string[] gws = mo["DefaultIPGateway"] as string[];
                            if (gws != null)
                            {
                                foreach (string g in gws) if (g != null && HostsDocument.IsValidIPv4(g)) { a.Gateway = g; break; }
                            }
                            a.Dns.Clear();
                            string[] ds = mo["DNSServerSearchOrder"] as string[];
                            if (ds != null)
                            {
                                foreach (string d in ds)
                                {
                                    if (d != null && HostsDocument.IsValidIPv4(d) && !a.Dns.Contains(d)) a.Dns.Add(d);
                                }
                            }
                            // 通过注册表判断是否为「手动指定 DNS」并取出手动配置的服务器
                            a.StaticDns.Clear();
                            a.IsDnsManual = false;
                            if (a.SettingId.Length > 0)
                            {
                                try
                                {
                                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                                        @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + a.SettingId))
                                    {
                                        if (k != null)
                                        {
                                            string ns = Convert.ToString(k.GetValue("NameServer") ?? "");
                                            if (ns.Trim().Length > 0)
                                            {
                                                foreach (string part in ns.Split(new char[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                                                {
                                                    string s = part.Trim();
                                                    if (HostsDocument.IsValidIPv4(s) && !a.StaticDns.Contains(s)) a.StaticDns.Add(s);
                                                }
                                                if (a.StaticDns.Count > 0) a.IsDnsManual = true;
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }
                            if (a.IsDnsManual)
                            {
                                // 手动 DNS 时以注册表中的为准（顺序更可靠）
                                a.Dns = new List<string>(a.StaticDns);
                            }
                        }
                        catch { }
                    }
                }
                foreach (AdapterConfig a in map.Values) list.Add(a);
                list.Sort(delegate(AdapterConfig x, AdapterConfig y)
                {
                    int sx = SortKey(x), sy = SortKey(y);
                    if (sx != sy) return sx - sy;
                    return x.Index.CompareTo(y.Index);
                });
            }
            catch { list.Clear(); }

            // 兜底：WMI 不可用时退回 NetworkInterface 枚举（只能拿到已连接网卡）
            if (list.Count == 0)
            {
                try
                {
                    foreach (AdapterInfo ai in NetInfo.GetAdapters())
                    {
                        AdapterConfig a = new AdapterConfig();
                        a.Name = ai.Name; a.Desc = ai.Desc;
                        a.IPv4 = ai.IPv4; a.Mask = NormalizeMask(ai.Mask); a.Gateway = ai.Gateway; a.Mac = ai.Mac;
                        a.Enabled = true; a.Connected = true; a.StatusCode = 2; a.IsDhcp = true; a.IsDnsManual = false;
                        if (!string.IsNullOrEmpty(ai.Dns))
                        {
                            foreach (string d in ai.Dns.Split(new char[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                                if (HostsDocument.IsValidIPv4(d.Trim())) a.Dns.Add(d.Trim());
                        }
                        list.Add(a);
                    }
                }
                catch { }
            }
            return list;
        }

        private static int SortKey(AdapterConfig a)
        {
            if (a.Connected && a.IPv4.Length > 0 && a.Gateway.Length > 0) return 0;
            if (a.Connected && a.IPv4.Length > 0) return 1;
            if (a.Connected) return 2;
            if (a.Enabled) return 3;
            return 4;
        }

        // ============================================================
        //  地址 / 掩码 工具
        // ============================================================
        public static bool IsValidMask(string mask)
        {
            if (string.IsNullOrEmpty(mask) || !HostsDocument.IsValidIPv4(mask)) return false;
            uint v = IpToUint(mask);
            if (v == 0) return false;
            uint inv = ~v;
            return (inv & (inv + 1)) == 0;
        }

        public static int MaskToPrefix(string mask)
        {
            if (!IsValidMask(mask)) return -1;
            uint v = IpToUint(mask);
            int n = 0;
            while ((v & 0x80000000u) != 0) { n++; v <<= 1; }
            return n;
        }

        public static string PrefixToMask(int prefix)
        {
            if (prefix < 0 || prefix > 32) return "";
            uint v = prefix == 0 ? 0u : (0xFFFFFFFFu << (32 - prefix));
            return UintToIp(v);
        }

        // 把用户输入（"24" / "255.255.255.0" / "/24"）规范为点分掩码；非法返回 ""
        public static string NormalizeMask(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            string s = input.Trim().TrimStart('/');
            if (s.Length == 0) return "";
            int prefix;
            if (int.TryParse(s, out prefix) && s.IndexOf('.') < 0)
            {
                if (prefix >= 8 && prefix <= 32) return PrefixToMask(prefix);
                return "";
            }
            if (!HostsDocument.IsValidIPv4(s)) return "";
            if (!IsValidMask(s)) return "";
            return s;
        }

        public static uint IpToUint(string ip)
        {
            string[] p = ip.Split('.');
            return ((uint)int.Parse(p[0]) << 24) | ((uint)int.Parse(p[1]) << 16) | ((uint)int.Parse(p[2]) << 8) | (uint)int.Parse(p[3]);
        }

        public static string UintToIp(uint v)
        {
            return ((v >> 24) & 255) + "." + ((v >> 16) & 255) + "." + ((v >> 8) & 255) + "." + (v & 255);
        }

        // 校验静态 IP 表单；合法返回 null，否则返回中文错误说明
        public static string ValidateStatic(string ip, string maskInput, string gw)
        {
            ip = (ip ?? "").Trim();
            string mraw = (maskInput ?? "").Trim();
            gw = (gw ?? "").Trim();
            if (ip.Length == 0) return "请填写 IP 地址（例如 192.168.1.50）。";
            if (!HostsDocument.IsValidIPv4(ip))
                return ip.IndexOf(':') >= 0
                    ? "这里只配置 IPv4（IPv6 请到系统「网络适配器」高级设置里修改）。"
                    : "IPv4 地址格式不正确，应为 0-255 的四段数字（例如 192.168.1.50）。";
            string mask = NormalizeMask(mraw);
            if (mask.Length == 0)
                return mraw.Length == 0
                    ? "请填写子网掩码（如 255.255.255.0，也可以直接写前缀 24）。"
                    : "子网掩码格式不正确：应为 255.255.255.0 这类连续掩码，或直接写前缀长度 8~32（如 24）。";
            uint ipv = IpToUint(ip), maskv = IpToUint(mask);
            uint net = ipv & maskv, bc = net | (~maskv);
            int prefix = MaskToPrefix(mask);
            if (prefix <= 30)
            {
                if (ipv == net) return "IP 地址 " + ip + " 是网段 " + UintToIp(net) + " 的网络地址，不能分配给主机，请换一个主机地址。";
                if (ipv == bc) return "IP 地址 " + ip + " 是该网段的广播地址，不能分配给主机，请换一个主机地址。";
            }
            if (gw.Length > 0)
            {
                if (!HostsDocument.IsValidIPv4(gw)) return "默认网关格式不正确，应为 IPv4 地址（例如 192.168.1.1）；不需要网关时请留空。";
                if (gw == ip) return "默认网关不能和本机 IP 相同。";
                if (prefix <= 30 && (IpToUint(gw) & maskv) != net)
                    return "默认网关 " + gw + " 不在 IP " + ip + " / " + mask + " 所在网段（" + UintToIp(net) + "/" + prefix + "）内，请检查掩码或网关。";
                if (gw == UintToIp(net) && prefix <= 30) return "默认网关不能是网络地址 " + gw + "。";
                if (gw == UintToIp(bc) && prefix <= 30) return "默认网关不能是广播地址 " + gw + "。";
            }
            return null;
        }

        public static string ValidateDns(string dns1, string dns2)
        {
            dns1 = (dns1 ?? "").Trim();
            dns2 = (dns2 ?? "").Trim();
            if (dns1.Length == 0) return "请填写首选 DNS，或改选「自动获取（DHCP）」。";
            if (!HostsDocument.IsValidIPv4(dns1)) return "首选 DNS 格式不正确，应为 IPv4 地址（例如 223.5.5.5）。";
            if (dns2.Length > 0)
            {
                if (!HostsDocument.IsValidIPv4(dns2)) return "备用 DNS 格式不正确，应为 IPv4 地址（例如 223.6.6.6）；不需要备用可留空。";
                if (dns2 == dns1) return "备用 DNS 不能与首选 DNS 相同。";
            }
            return null;
        }

        // ============================================================
        //  网段计算（供网段扫描使用）
        // ============================================================
        // 返回主机 IP 列表（最多 254 个）；网段大于 /24 时只扫描本机 IP 所在的那个 /24
        public static List<string> BuildScanHosts(string ip, string maskInput, out string rangeText)
        {
            rangeText = "";
            List<string> hosts = new List<string>();
            if (!HostsDocument.IsValidIPv4(ip)) { rangeText = "网卡没有有效的 IPv4 地址"; return hosts; }
            string mask = NormalizeMask(maskInput);
            int origPrefix = mask.Length > 0 ? MaskToPrefix(mask) : -1;
            string note = "";
            if (origPrefix < 0) { origPrefix = 24; mask = "255.255.255.0"; note = "（网卡掩码未知，按 /24 处理）"; }
            else if (origPrefix < 24) { note = "（原网段 /" + origPrefix + " 过大，仅扫描本机所在的 /24）"; mask = "255.255.255.0"; }
            int prefix = MaskToPrefix(mask);
            if (prefix > 30) { rangeText = "掩码 /" + prefix + " 没有可扫描的主机地址"; return hosts; }
            uint ipv = IpToUint(ip), maskv = IpToUint(mask);
            uint net = ipv & maskv, bc = net | (~maskv);
            for (uint h = net + 1; h < bc && hosts.Count < 254; h++) hosts.Add(UintToIp(h));
            rangeText = UintToIp(net) + "/" + prefix + "（" + UintToIp(net + 1) + " ~ " + UintToIp(bc - 1) + "，共 " + hosts.Count + " 个地址）" + note;
            return hosts;
        }

        // ============================================================
        //  命令执行（netsh / ipconfig）
        // ============================================================
        [DllImport("kernel32.dll")]
        private static extern int GetOEMCP();

        private static Encoding ToolFallbackEncoding()
        {
            try { int cp = GetOEMCP(); if (cp > 0) return Encoding.GetEncoding(cp); } catch { }
            try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { }
            return Encoding.Default;
        }

        // 自动识别命令行工具输出编码：优先严格 UTF-8（Win10/11 开启“Beta: 使用 Unicode UTF-8”时
        // 系统 netsh/arp 输出为 UTF-8），否则回退到系统 OEM 代码页（简体中文系统为 GBK/936）。
        public static string DecodeToolBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            bool hasHigh = false;
            for (int i = 0; i < bytes.Length; i++) { if (bytes[i] >= 0x80) { hasHigh = true; break; } }
            if (!hasHigh) return Encoding.ASCII.GetString(bytes);
            try
            {
                UTF8Encoding strict = new UTF8Encoding(false, true);
                return strict.GetString(bytes);
            }
            catch { }
            try { return ToolFallbackEncoding().GetString(bytes); } catch { }
            return Encoding.Default.GetString(bytes);
        }

        private static byte[] ReadStreamAll(Stream s)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[4096];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                return ms.ToArray();
            }
        }

        public static bool RunTool(string exe, string args, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.Start();
                    byte[] outBuf = new byte[0];
                    byte[] errBuf = new byte[0];
                    Thread tOut = new Thread(delegate() { try { outBuf = ReadStreamAll(p.StandardOutput.BaseStream); } catch { } });
                    Thread tErr = new Thread(delegate() { try { errBuf = ReadStreamAll(p.StandardError.BaseStream); } catch { } });
                    tOut.IsBackground = true;
                    tErr.IsBackground = true;
                    tOut.Start();
                    tErr.Start();
                    bool exited = p.WaitForExit(timeoutMs);
                    if (!exited)
                    {
                        try { p.Kill(); } catch { }
                    }
                    try { p.WaitForExit(); } catch { }
                    try { tOut.Join(1500); } catch { }
                    try { tErr.Join(1500); } catch { }
                    string so = DecodeToolBytes(outBuf).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
                    string se = DecodeToolBytes(errBuf).Replace("\r\n", "\n").Replace('\r', '\n').Trim();
                    output = so;
                    if (se.Length > 0) output = (output.Length > 0 ? output + "\n" : "") + se;
                    if (!exited)
                    {
                        output = (output.Length > 0 ? output + "\n" : "") + "执行超时（" + timeoutMs + "ms）";
                        return false;
                    }
                    return p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
        }

        public static bool ApplyIPv4(string adapter, bool dhcp, string ip, string mask, string gw, out string output)
        {
            string q = "\"" + adapter + "\"";
            if (dhcp)
                return RunTool("netsh", "interface ipv4 set address name=" + q + " source=dhcp", 15000, out output);
            string args = "interface ipv4 set address name=" + q + " source=static address=" + ip + " mask=" + mask;
            if (!string.IsNullOrEmpty(gw)) args += " gateway=" + gw + " gwmetric=0";
            return RunTool("netsh", args, 15000, out output);
        }

        public static bool ApplyDns(string adapter, bool auto, string dns1, string dns2, out string output)
        {
            string q = "\"" + adapter + "\"";
            if (auto)
                return RunTool("netsh", "interface ipv4 set dnsservers name=" + q + " source=dhcp", 15000, out output);
            string o1 = "";
            bool ok1 = RunTool("netsh", "interface ipv4 set dnsservers name=" + q + " source=static address=" + dns1 + " register=primary", 15000, out o1);
            output = o1;
            if (!ok1) return false;
            if (!string.IsNullOrEmpty(dns2))
            {
                string o2 = "";
                bool ok2 = RunTool("netsh", "interface ipv4 add dnsservers name=" + q + " address=" + dns2 + " index=2", 15000, out o2);
                output = (o1.Length > 0 ? o1 + "\n" : "") + o2;
                if (!ok2) return false;
            }
            return true;
        }

        public static bool SetAdapterEnabled(string adapter, bool enable, out string output)
        {
            string q = "\"" + adapter + "\"";
            return RunTool("netsh", "interface set interface name=" + q + " admin=" + (enable ? "enabled" : "disabled"), 15000, out output);
        }

        public static bool RenewDhcp(string adapter, out string output)
        {
            string q = "\"" + adapter + "\"";
            string o1 = "", o2 = "";
            RunTool("ipconfig", "/release " + q, 12000, out o1);
            bool ok = RunTool("ipconfig", "/renew " + q, 25000, out o2);
            output = ((o1.Length > 0 ? o1 + "\n" : "") + o2).Trim();
            return ok;
        }

        public static string GetDnsCacheText()
        {
            string o;
            bool ok = RunTool("ipconfig", "/displaydns", 8000, out o);
            if (!ok && o.Length == 0) return "读取 DNS 缓存失败。";
            return o;
        }

        // 把网卡当前配置压成一行速记（可复制粘贴、记录到方案备注）
        public static string EncodeOneLine(AdapterConfig c)
        {
            if (c == null) return "";
            StringBuilder sb = new StringBuilder();
            if (c.IsDhcp) sb.Append("dhcp");
            else
            {
                int prefix = MaskToPrefix(NormalizeMask(c.Mask));
                if (prefix < 0) prefix = 24;
                sb.Append(c.IPv4.Length > 0 ? c.IPv4 : "0.0.0.0").Append("/").Append(prefix);
                if (c.Gateway.Length > 0) sb.Append(" gw ").Append(c.Gateway);
            }
            sb.Append(" dns ");
            if (c.Dns.Count == 0) sb.Append(c.IsDnsManual ? "manual" : "auto");
            else sb.Append(string.Join(", ", c.Dns.ToArray()));
            return sb.ToString();
        }

        public static string CleanOutput(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Replace("\r", "\n");
            List<string> parts = new List<string>();
            foreach (string line in t.Split('\n'))
            {
                string x = line.Trim();
                if (x.Length > 0 && !parts.Contains(x)) parts.Add(x);
            }
            string joined = string.Join(" / ", parts.ToArray());
            return joined.Length > 160 ? joined.Substring(0, 160) + "…" : joined;
        }
    }

    // ================================================================
    //  网络配置方案存储：data\netprofiles.tsv
    //    首行 #!HostPilot-NetProfiles|v=1
    //    每行 10 列（Tab 分隔）：
    //    名称 网卡 IP模式 IP 掩码 网关 DNS模式 DNS1 DNS2 备注
    // ================================================================
    internal sealed class NetProfileStore
    {
        public const string Header = "#!HostPilot-NetProfiles|v=1";
        public List<NetProfile> Items = new List<NetProfile>();

        public static NetProfileStore Load(string path)
        {
            NetProfileStore s = new NetProfileStore();
            try
            {
                if (!File.Exists(path)) return s;
                string text = HostsStore.DecodeHosts(File.ReadAllBytes(path));
                string norm = text.Replace("\r\n", "\n").Replace('\r', '\n');
                foreach (string raw in norm.Split('\n'))
                {
                    if (raw.Length == 0 || raw[0] == '#') continue;
                    string[] p = raw.Split('\t');
                    NetProfile pr = new NetProfile();
                    pr.Name = p.Length > 0 ? p[0].Trim() : "";
                    pr.Adapter = p.Length > 1 ? p[1].Trim() : "";
                    pr.IpMode = p.Length > 2 && p[2].Trim() == NetConfig.ModeStatic ? NetConfig.ModeStatic : NetConfig.ModeDhcp;
                    pr.Ip = p.Length > 3 ? p[3].Trim() : "";
                    pr.Mask = p.Length > 4 ? p[4].Trim() : "";
                    pr.Gateway = p.Length > 5 ? p[5].Trim() : "";
                    pr.DnsMode = p.Length > 6 && p[6].Trim() == NetConfig.ModeManual ? NetConfig.ModeManual : NetConfig.ModeAuto;
                    pr.Dns1 = p.Length > 7 ? p[7].Trim() : "";
                    pr.Dns2 = p.Length > 8 ? p[8].Trim() : "";
                    pr.Note = p.Length > 9 ? p[9].Trim() : "";
                    if (pr.Name.Length == 0) continue;
                    s.Items.Add(pr);
                }
            }
            catch { }
            return s;
        }

        public void Save(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.Append(Header).Append("\r\n");
                foreach (NetProfile p in Items)
                {
                    sb.Append(Clean(p.Name)).Append('\t')
                      .Append(Clean(p.Adapter)).Append('\t')
                      .Append(Clean(p.IpMode)).Append('\t')
                      .Append(Clean(p.Ip)).Append('\t')
                      .Append(Clean(p.Mask)).Append('\t')
                      .Append(Clean(p.Gateway)).Append('\t')
                      .Append(Clean(p.DnsMode)).Append('\t')
                      .Append(Clean(p.Dns1)).Append('\t')
                      .Append(Clean(p.Dns2)).Append('\t')
                      .Append(Clean(p.Note)).Append("\r\n");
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

        public NetProfile Find(string name)
        {
            foreach (NetProfile p in Items) if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }
    }
}
