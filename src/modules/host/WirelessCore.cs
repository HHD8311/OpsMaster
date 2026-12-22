using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace NetPilot
{
    // ================================================================
    //  Wi-Fi 信息模型
    // ================================================================
    internal sealed class WifiInterfaceInfo
    {
        public string Name = "";
        public string Description = "";
        public string Guid = "";
        public string Mac = "";
        public string State = "";
        public string Ssid = "";
        public string Bssid = "";
        public string Profile = "";
        public string RadioType = "";
        public string Authentication = "";
        public string Cipher = "";
        public int Signal = -1;
        public string RxRate = "";
        public string TxRate = "";
        public int Channel = -1;
        public bool RadioHwOn = false;
        public bool RadioSwOn = true;
        public bool RadioStatusKnown = false;

        // 文本包含判断（忽略大小写，空串安全）
        private static bool HasToken(string s, string token)
        {
            return s != null && s.Length > 0 && s.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // 是否被明确判定为“已断开”：中文系统的 netsh 状态为「已连接」「已断开连接」等
        private static bool StateIsDisconnected(string s)
        {
            return HasToken(s, "disconnect") || HasToken(s, "已断开") || HasToken(s, "已中断")
                || HasToken(s, "未连接") || HasToken(s, "断开");
        }

        private static bool StateIsConnected(string s)
        {
            return HasToken(s, "connected") || HasToken(s, "已连接") || HasToken(s, "已連線");
        }

        public bool Connected
        {
            get
            {
                string s = State == null ? "" : State.ToLowerInvariant();
                // 先否定后肯定，「已断开连接」不会因为含「连接」被误判为已连接
                if (StateIsDisconnected(s)) return false;
                return StateIsConnected(s);
            }
        }

        public string StateText
        {
            get
            {
                if (Connected) return "已连接";
                if (State == null || State.Length == 0) return "未知";
                if (StateIsDisconnected(State.ToLowerInvariant())) return "未连接";
                return State;
            }
        }

        public string RadioText
        {
            get
            {
                if (!RadioStatusKnown) return "未知";
                if (!RadioHwOn) return "硬件开关已关闭";
                if (!RadioSwOn) return "软件开关已关闭";
                return "无线电已开启";
            }
        }

        public string BandText
        {
            get { return WirelessCore.BandFromChannel(Channel, ""); }
        }
    }

    internal sealed class WifiProfileInfo
    {
        public string Name = "";
        public string Authentication = "";
        public string Key = "";
        public bool KeyLoaded = false;
    }

    internal sealed class WifiNetwork
    {
        public string Ssid = "";
        public string Auth = "";
        public string Cipher = "";
        public int Signal = -1;
        public int Channel = -1;
        public string Band = "";
        public string RadioType = "";
        public int BssidCount = 0;
        public List<string> Bssids = new List<string>();

        public string SignalText { get { return Signal >= 0 ? Signal + "%" : "—"; } }
        public string SignalLevel
        {
            get
            {
                if (Signal < 0) return "未知";
                if (Signal >= 75) return "强";
                if (Signal >= 50) return "良";
                if (Signal >= 25) return "弱";
                return "很弱";
            }
        }
        public string ChannelText { get { return Channel > 0 ? Channel.ToString() : "—"; } }
        public string BandText { get { return Band.Length > 0 ? Band : "—"; } }
        public string SecurityText { get { return Auth.Length > 0 ? Auth : "未知"; } }
    }

    // ================================================================
    //  蓝牙 / 无线电信息模型
    // ================================================================
    internal sealed class BtRadioInfo
    {
        public string Kind = "";        // WiFi / Bluetooth / ...
        public string Name = "";
        public string State = "Unknown"; // On / Off / Disabled / Unknown
        public bool Present = false;

        public bool IsOn { get { return State == "On"; } }
        public string StateText
        {
            get
            {
                if (!Present) return "未检测到";
                if (State == "On") return "已开启";
                if (State == "Off") return "已关闭";
                if (State == "Disabled") return "已禁用（系统/硬件开关）";
                return "未知";
            }
        }
    }

    internal sealed class BtDeviceInfo
    {
        public string Name = "";
        public string Address = "";
        public bool Connected = false;
        public bool Paired = false;
        public string RawStatus = "";

        public string StatusText
        {
            get
            {
                if (Connected) return "已连接";
                if (Paired) return "已配对";
                return "已记住";
            }
        }
    }

    internal sealed class BtSnapshot
    {
        public BtRadioInfo Wifi = new BtRadioInfo();
        public BtRadioInfo Bluetooth = new BtRadioInfo();
        public List<BtDeviceInfo> Devices = new List<BtDeviceInfo>();
        public string AdapterAddress = "";
        public string Error = "";
        public bool Supported = true;
    }

    // ================================================================
    //  无线（Wi-Fi）与蓝牙 管理核心
    //  · Wi-Fi：调用系统自带 netsh wlan（Windows 10 / 11 通用，中英文输出均可解析）
    //  · 蓝牙与无线电开关：通过 Windows 10+ 的 WinRT Radio / Bluetooth API（PowerShell 5.1 调用）
    // ================================================================
    internal static class WirelessCore
    {
        // ------------------------------------------------------------
        //  netsh 封装
        // ------------------------------------------------------------
        public static bool Netsh(string args, out string output)
        {
            return NetConfig.RunTool("netsh", args, 20000, out output);
        }

        private static string Quote(string s)
        {
            return "\"" + (s ?? "").Replace("\"", "") + "\"";
        }

        private static void SplitKv(string line, out string key, out string val)
        {
            int i = line.IndexOf(':');
            if (i < 0) { key = line.Trim(); val = ""; return; }
            key = line.Substring(0, i).Trim();
            val = line.Substring(i + 1).Trim();
        }

        private static bool KeyIs(string key, string a, string b)
        {
            return string.Equals(key, a, StringComparison.OrdinalIgnoreCase) || string.Equals(key, b, StringComparison.OrdinalIgnoreCase);
        }

        private static int ParsePercent(string s)
        {
            if (string.IsNullOrEmpty(s)) return -1;
            Match m = Regex.Match(s, @"(\d+)");
            if (!m.Success) return -1;
            int v;
            if (!int.TryParse(m.Groups[1].Value, out v)) return -1;
            return Math.Max(0, Math.Min(100, v));
        }

        private static int ParseIntSafe(string s)
        {
            if (string.IsNullOrEmpty(s)) return -1;
            Match m = Regex.Match(s, @"(\d+)");
            if (!m.Success) return -1;
            int v;
            return int.TryParse(m.Groups[1].Value, out v) ? v : -1;
        }

        // ------------------------------------------------------------
        //  1) 无线网卡状态（netsh wlan show interfaces）
        // ------------------------------------------------------------
        public static List<WifiInterfaceInfo> ParseInterfaces(string text)
        {
            List<WifiInterfaceInfo> list = new List<WifiInterfaceInfo>();
            if (string.IsNullOrEmpty(text)) return list;
            WifiInterfaceInfo cur = null;
            bool expectRadioCont = false;
            string[] lines = text.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) { continue; }
                if (line.IndexOf(':') < 0)
                {
                    // 续行：Radio status 的第二行（如 Software Off / 软件 关闭）
                    if (expectRadioCont && cur != null) ApplyRadioText(cur, line);
                    continue;
                }
                string key, val;
                SplitKv(line, out key, out val);
                if (key.Length == 0) continue;

                if (KeyIs(key, "Name", "名称"))
                {
                    cur = new WifiInterfaceInfo();
                    cur.Name = val;
                    list.Add(cur);
                    expectRadioCont = false;
                    continue;
                }
                if (cur == null) continue;

                if (KeyIs(key, "Description", "描述")) cur.Description = val;
                else if (KeyIs(key, "GUID", "GUID")) cur.Guid = val;
                else if (KeyIs(key, "Physical address", "物理地址")) cur.Mac = val.ToUpperInvariant();
                else if (KeyIs(key, "State", "状态")) cur.State = val;
                else if (KeyIs(key, "SSID", "SSID")) cur.Ssid = val;
                else if (KeyIs(key, "BSSID", "BSSID")) cur.Bssid = val.ToUpperInvariant();
                else if (KeyIs(key, "Profile", "配置文件")) cur.Profile = val;
                else if (KeyIs(key, "Radio type", "无线电类型")) cur.RadioType = val;
                else if (KeyIs(key, "Authentication", "身份验证")) cur.Authentication = val;
                else if (KeyIs(key, "Cipher", "密码")) cur.Cipher = val;
                else if (KeyIs(key, "Signal", "信号")) cur.Signal = ParsePercent(val);
                else if (KeyIs(key, "Receive rate (Mbps)", "接收速率") || key.IndexOf("Receive rate", StringComparison.OrdinalIgnoreCase) >= 0 || key.IndexOf("接收速率", StringComparison.Ordinal) >= 0) cur.RxRate = val;
                else if (KeyIs(key, "Transmit rate (Mbps)", "传输速率") || key.IndexOf("Transmit rate", StringComparison.OrdinalIgnoreCase) >= 0 || key.IndexOf("传输速率", StringComparison.Ordinal) >= 0) cur.TxRate = val;
                else if (KeyIs(key, "Channel", "信道")) cur.Channel = ParseIntSafe(val);
                else if (KeyIs(key, "Radio status", "无线电状态"))
                {
                    if (val.Length > 0) { ApplyRadioText(cur, val); expectRadioCont = true; }
                    else expectRadioCont = true;
                }
                else expectRadioCont = false;
            }
            return list;
        }

        private static bool ApplyRadioText(WifiInterfaceInfo cur, string text)
        {
            bool any = false;
            string t = text.ToLowerInvariant();
            // Hardware On / Hardware Off / 硬件 打开 / 硬件 关闭
            if (t.IndexOf("hardware", StringComparison.Ordinal) >= 0 || t.IndexOf("硬件", StringComparison.Ordinal) >= 0)
            {
                cur.RadioHwOn = t.IndexOf("on", StringComparison.Ordinal) >= 0 || t.IndexOf("打开", StringComparison.Ordinal) >= 0 || t.IndexOf("开", StringComparison.Ordinal) >= 0;
                any = true;
            }
            if (t.IndexOf("software", StringComparison.Ordinal) >= 0 || t.IndexOf("软件", StringComparison.Ordinal) >= 0)
            {
                cur.RadioSwOn = !(t.IndexOf("off", StringComparison.Ordinal) >= 0 || t.IndexOf("关闭", StringComparison.Ordinal) >= 0 || t.IndexOf("关", StringComparison.Ordinal) >= 0);
                any = true;
            }
            if (any) cur.RadioStatusKnown = true;
            return any;
        }

        public static List<WifiInterfaceInfo> GetInterfaces(out string rawOutput)
        {
            string o;
            Netsh("wlan show interfaces", out o);
            rawOutput = o ?? "";
            return ParseInterfaces(rawOutput);
        }

        // ------------------------------------------------------------
        //  2) 已保存的 Wi-Fi 配置（netsh wlan show profiles）
        // ------------------------------------------------------------
        public static List<string> ParseProfileNames(string text)
        {
            List<string> names = new List<string>();
            if (string.IsNullOrEmpty(text)) return names;
            string[] lines = text.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.IndexOf(':') < 0) continue;
                string key, val;
                SplitKv(line, out key, out val);
                bool isProfileKey = key.IndexOf("Profile", StringComparison.OrdinalIgnoreCase) >= 0 || key.IndexOf("配置文件", StringComparison.Ordinal) >= 0;
                if (!isProfileKey) continue;
                if (val.Length == 0 || val == "<None>" || val == "(None)" || val.IndexOf("None", StringComparison.OrdinalIgnoreCase) >= 0 && val.Length <= 8) continue;
                if (!names.Contains(val)) names.Add(val);
            }
            return names;
        }

        public static List<string> GetProfileNames(out string rawOutput)
        {
            string o;
            Netsh("wlan show profiles", out o);
            rawOutput = o ?? "";
            return ParseProfileNames(rawOutput);
        }

        // 读取单个配置的安全类型 / 密码（netsh wlan show profile name="X" key=clear）
        public static WifiProfileInfo ParseProfileDetail(string name, string text)
        {
            WifiProfileInfo info = new WifiProfileInfo();
            info.Name = name ?? "";
            info.KeyLoaded = true;
            if (string.IsNullOrEmpty(text)) return info;
            string[] lines = text.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.IndexOf(':') < 0) continue;
                string key, val;
                SplitKv(line, out key, out val);
                if (KeyIs(key, "Authentication", "身份验证")) info.Authentication = val;
                else if (KeyIs(key, "Key Content", "密钥内容")) info.Key = val;
            }
            return info;
        }

        public static WifiProfileInfo GetProfileDetail(string name)
        {
            string o;
            Netsh("wlan show profile name=" + Quote(name) + " key=clear", out o);
            return ParseProfileDetail(name, o);
        }

        // ------------------------------------------------------------
        //  3) 扫描附近网络（netsh wlan show networks mode=bssid）
        // ------------------------------------------------------------
        public static string BandFromChannel(int channel, string bandHint)
        {
            if (!string.IsNullOrEmpty(bandHint))
            {
                string h = bandHint.ToLowerInvariant();
                if (h.IndexOf("6") >= 0 && h.IndexOf("ghz") >= 0 && h.IndexOf("2.4") < 0) return "6 GHz";
                if (h.IndexOf("5") >= 0) return "5 GHz";
                if (h.IndexOf("2.4") >= 0) return "2.4 GHz";
            }
            if (channel <= 0) return "";
            if (channel <= 14) return "2.4 GHz";
            if (channel <= 196) return "5 GHz";
            return "6 GHz";
        }

        public static List<WifiNetwork> ParseNetworks(string text, out string error)
        {
            error = "";
            List<WifiNetwork> list = new List<WifiNetwork>();
            if (string.IsNullOrEmpty(text)) { error = "没有获取到扫描结果。"; return list; }
            WifiNetwork cur = null;
            WifiNetwork bssCurNet = null;
            int bssSignal = -1, bssChannel = -1;
            string bssBand = "", bssRadio = "";
            bool inBss = false;

            List<WifiNetwork> finals = new List<WifiNetwork>();
            string[] lines = text.Replace("\r", "").Split('\n');

            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                // SSID N : xxx
                Match ms = Regex.Match(line, @"^SSID\s+(\d+)\s*:(.*)$", RegexOptions.IgnoreCase);
                if (ms.Success)
                {
                    FlushBss(cur, ref bssSignal, ref bssChannel, ref bssBand, ref bssRadio, ref inBss);
                    string ssid = ms.Groups[2].Value.Trim();
                    cur = new WifiNetwork();
                    cur.Ssid = ssid;
                    list.Add(cur);
                    bssCurNet = cur;
                    continue;
                }
                if (cur == null) continue;
                if (line.StartsWith("BSSID", StringComparison.OrdinalIgnoreCase))
                {
                    FlushBss(cur, ref bssSignal, ref bssChannel, ref bssBand, ref bssRadio, ref inBss);
                    inBss = true;
                    bssSignal = -1; bssChannel = -1; bssBand = ""; bssRadio = "";
                    string bk, bv;
                    SplitKv(line, out bk, out bv);
                    if (bv.Length > 0 && !cur.Bssids.Contains(bv.ToUpperInvariant())) cur.Bssids.Add(bv.ToUpperInvariant());
                    cur.BssidCount = cur.Bssids.Count;
                    continue;
                }
                if (line.IndexOf(':') < 0) continue;
                string key, val;
                SplitKv(line, out key, out val);
                if (KeyIs(key, "Authentication", "身份验证")) cur.Auth = val;
                else if (KeyIs(key, "Encryption", "加密")) cur.Cipher = val;
                else if (inBss)
                {
                    if (KeyIs(key, "Signal", "信号")) bssSignal = ParsePercent(val);
                    else if (KeyIs(key, "Channel", "信道")) bssChannel = ParseIntSafe(val);
                    else if (KeyIs(key, "Band", "频带")) bssBand = val;
                    else if (KeyIs(key, "Radio type", "无线电类型")) bssRadio = val;
                }
            }
            FlushBss(cur, ref bssSignal, ref bssChannel, ref bssBand, ref bssRadio, ref inBss);

            foreach (WifiNetwork n in list)
            {
                if (n.Ssid.Length == 0) continue;      // 隐藏网络没有 SSID，不参与列表
                if (n.Signal < 0) n.Signal = 0;
                finals.Add(n);
            }
            finals.Sort(delegate(WifiNetwork a, WifiNetwork b)
            {
                if (a.Signal != b.Signal) return b.Signal.CompareTo(a.Signal);
                return string.Compare(a.Ssid, b.Ssid, StringComparison.OrdinalIgnoreCase);
            });
            if (finals.Count == 0)
            {
                string low = text.ToLowerInvariant();
                if (low.IndexOf("powered down") >= 0 || low.IndexOf("无线电") >= 0 && low.IndexOf("关闭") >= 0)
                    error = "无线网卡无线电已关闭（软件开关关闭）：请先打开右上角的「Wi-Fi 开关」。";
                else if (low.IndexOf("not running") >= 0 || low.IndexOf("未运行") >= 0)
                    error = "系统无线自动配置服务（WLAN AutoConfig）未运行，无法扫描。";
                else
                    error = "未扫描到附近的有效 Wi-Fi 信号（可能周围没有热点，或信号太弱）。";
            }
            return finals;
        }

        private static void FlushBss(WifiNetwork cur, ref int bssSignal, ref int bssChannel, ref string bssBand, ref string bssRadio, ref bool inBss)
        {
            if (cur == null || !inBss) { inBss = false; return; }
            if (bssSignal > cur.Signal)
            {
                cur.Signal = bssSignal;
                cur.Channel = bssChannel > 0 ? bssChannel : cur.Channel;
                cur.Band = BandFromChannel(cur.Channel, bssBand);
                cur.RadioType = bssRadio.Length > 0 ? bssRadio : cur.RadioType;
            }
            else if (cur.Channel <= 0 && bssChannel > 0)
            {
                cur.Channel = bssChannel;
                cur.Band = BandFromChannel(cur.Channel, bssBand);
            }
            inBss = false;
            bssSignal = -1; bssChannel = -1; bssBand = ""; bssRadio = "";
        }

        public static List<WifiNetwork> ScanNetworks(out string error)
        {
            string o;
            Netsh("wlan show networks mode=bssid", out o);
            return ParseNetworks(o ?? "", out error);
        }

        // ------------------------------------------------------------
        //  4) 连接 / 断开 / 忘记 / 导入配置
        // ------------------------------------------------------------
        public static string XmlEscape(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '&') sb.Append("&amp;");
                else if (c == '<') sb.Append("&lt;");
                else if (c == '>') sb.Append("&gt;");
                else if (c == '"') sb.Append("&quot;");
                else if (c == '\'') sb.Append("&apos;");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        // 根据安全类型生成 Windows WLANProfile XML；不支持的场景返回 null 并给出中文原因
        public static string BuildWifiXml(string ssid, string auth, string cipher, string password, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(ssid) || ssid.Trim().Length == 0) { error = "SSID 不能为空。"; return null; }
            string a = (auth ?? "").ToLowerInvariant();
            string c = (cipher ?? "").ToLowerInvariant();
            bool isOpen = a.Length == 0 || a.IndexOf("open") >= 0 || a.IndexOf("开放") >= 0 || a.IndexOf("none") >= 0;
            bool isWpa3 = a.IndexOf("wpa3") >= 0;
            bool isWpa2 = a.IndexOf("wpa2") >= 0;
            bool isEnterprise = a.IndexOf("enterprise") >= 0 || a.IndexOf("企业") >= 0 || a.IndexOf("802.1") >= 0 || a.IndexOf("eap") >= 0;
            bool isWep = c.IndexOf("wep") >= 0 || a.IndexOf("wep") >= 0;

            string authNode, encNode, keyBlock = "";
            if (isWep && !isOpen)
            {
                error = "该网络使用旧式 WEP 加密，不支持一键连接，请使用 Windows 系统 Wi-Fi 列表连接。";
                return null;
            }
            if (isOpen && isWep) { error = "该网络使用旧式 WEP 加密（安全类型显示为 Open / WEP），不支持一键连接，请使用 Windows 系统 Wi-Fi 列表连接。"; return null; }
            if (isOpen)
            {
                authNode = "open"; encNode = "none";
            }
            else
            {
                if (isEnterprise) { error = "该网络使用 802.1X 企业认证（需要账号/证书），暂不支持在本工具里直接连接，请使用 Windows 系统 Wi-Fi 列表连接一次。"; return null; }
                if (isWpa3 && !isWpa2) { error = "该网络为 WPA3 专属加密，暂不支持一键连接；请先使用 Windows 系统 Wi-Fi 列表连接一次（系统会保存配置，之后可在这里直接连接）。"; return null; }
                if (isWep) { error = "该网络使用旧式 WEP 加密，不支持一键连接，请使用 Windows 系统 Wi-Fi 列表连接。"; return null; }
                string pwd = password ?? "";
                bool hex64 = pwd.Length == 64 && Regex.IsMatch(pwd, @"^[0-9A-Fa-f]{64}$");
                if (!hex64 && (pwd.Length < 8 || pwd.Length > 63))
                {
                    error = "WPA/WPA2 密码长度应为 8~63 位（或 64 位十六进制密钥），当前 " + pwd.Length + " 位。";
                    return null;
                }
                authNode = "WPA2PSK";
                encNode = c.IndexOf("tkip") >= 0 ? "TKIP" : "AES";
                keyBlock = "        <sharedKey>\n          <keyType>passPhrase</keyType>\n          <protected>false</protected>\n          <keyMaterial>" + XmlEscape(pwd) + "</keyMaterial>\n        </sharedKey>\n";
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\"?>\n");
            sb.Append("<WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">\n");
            sb.Append("  <name>").Append(XmlEscape(ssid)).Append("</name>\n");
            sb.Append("  <SSIDConfig>\n    <SSID>\n      <name>").Append(XmlEscape(ssid)).Append("</name>\n    </SSID>\n  </SSIDConfig>\n");
            sb.Append("  <connectionType>ESS</connectionType>\n  <connectionMode>auto</connectionMode>\n");
            sb.Append("  <MSM>\n    <security>\n");
            sb.Append("      <authEncryption>\n        <authentication>").Append(authNode).Append("</authentication>\n        <encryption>").Append(encNode).Append("</encryption>\n        <useOneX>false</useOneX>\n      </authEncryption>\n");
            sb.Append(keyBlock);
            sb.Append("    </security>\n  </MSM>\n");
            sb.Append("</WLANProfile>\n");
            return sb.ToString();
        }

        public static bool Connect(string iface, string ssid, out string output)
        {
            return Netsh("wlan connect name=" + Quote(ssid) + " ssid=" + Quote(ssid) + (string.IsNullOrEmpty(iface) ? "" : " interface=" + Quote(iface)), out output);
        }

        public static bool Disconnect(string iface, out string output)
        {
            return Netsh("wlan disconnect" + (string.IsNullOrEmpty(iface) ? "" : " interface=" + Quote(iface)), out output);
        }

        public static bool DeleteProfile(string iface, string name, out string output)
        {
            return Netsh("wlan delete profile name=" + Quote(name) + (string.IsNullOrEmpty(iface) ? "" : " interface=" + Quote(iface)), out output);
        }

        // 写入临时 XML 并通过 netsh wlan add profile 导入
        public static bool AddProfileFromXml(string xml, string iface, out string output)
        {
            output = "";
            string tmp = Path.Combine(Path.GetTempPath(), "netpilot_wlan_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".xml");
            try
            {
                File.WriteAllText(tmp, xml, new UTF8Encoding(false));
                return Netsh("wlan add profile filename=" + Quote(tmp) + " user=all" + (string.IsNullOrEmpty(iface) ? "" : " interface=" + Quote(iface)), out output);
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        // ------------------------------------------------------------
        //  5) WinRT：无线电（Wi-Fi / 蓝牙）状态与蓝牙设备（PowerShell 5.1）
        // ------------------------------------------------------------
        private const string PsPrefix =
            "[Console]::OutputEncoding=[Text.Encoding]::UTF8\n" +
            "$ErrorActionPreference='Stop'\n" +
            "try {\n" +
            "$null = [Windows.Devices.Radios.Radio, Windows.Devices.Radios, ContentType=WindowsRuntime]\n";

        private static string BuildSnapshotScript()
        {
            return PsPrefix +
                "Add-Type -AssemblyName System.Runtime.WindowsRuntime\n" +
                "$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]\n" +
                "function Await($op, $type) { $t = $asTask.MakeGenericMethod($type).Invoke($null, @($op)); $t.Wait(-1) | Out-Null; $t.Result }\n" +
                "$radios = Await ([Windows.Devices.Radios.Radio]::GetRadiosAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]])\n" +
                "foreach ($r in $radios) { Write-Output (\"RADIO|\" + $r.Kind + \"|\" + $r.Name + \"|\" + $r.State) }\n" +
                "try {\n" +
                "  $null = [Windows.Devices.Bluetooth.BluetoothDevice, Windows.Devices.Bluetooth, ContentType=WindowsRuntime]\n" +
                "  $null = [Windows.Devices.Bluetooth.BluetoothAdapter, Windows.Devices.Bluetooth, ContentType=WindowsRuntime]\n" +
                "  $ad = Await ([Windows.Devices.Bluetooth.BluetoothAdapter]::GetDefaultAsync()) ([Windows.Devices.Bluetooth.BluetoothAdapter])\n" +
                "  if ($ad -ne $null) { Write-Output (\"BTADAPTER|\" + $ad.Name + \"|\" + $ad.BluetoothAddress) }\n" +
                "  $sel = [Windows.Devices.Bluetooth.BluetoothDevice]::GetDeviceSelector()\n" +
                "  $devs = Await ([Windows.Devices.Enumeration.DeviceInformation]::FindAllAsync($sel)) ([Windows.Devices.Enumeration.DeviceInformationCollection])\n" +
                "  foreach ($d in $devs) {\n" +
                "    $cs = 'Unknown'\n" +
                "    try { $bd = Await ([Windows.Devices.Bluetooth.BluetoothDevice]::FromIdAsync($d.Id)) ([Windows.Devices.Bluetooth.BluetoothDevice]); if ($bd -ne $null) { $cs = [string]$bd.ConnectionStatus } } catch { }\n" +
                "    Write-Output (\"BT|\" + $d.Name + \"|\" + $cs + \"|\" + $d.Pairing.IsPaired + \"|\" + $d.Id)\n" +
                "  }\n" +
                "} catch { Write-Output (\"BTWARN|\" + $_.Exception.Message) }\n" +
                "} catch { Write-Output (\"ERR|\" + $_.Exception.Message) }\n";
        }

        private static string BuildSetRadioScript(string kind, bool on)
        {
            return PsPrefix +
                "Add-Type -AssemblyName System.Runtime.WindowsRuntime\n" +
                "$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]\n" +
                "function Await($op, $type) { $t = $asTask.MakeGenericMethod($type).Invoke($null, @($op)); $t.Wait(-1) | Out-Null; $t.Result }\n" +
                "$radios = Await ([Windows.Devices.Radios.Radio]::GetRadiosAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]])\n" +
                "$target = $null\n" +
                "foreach ($r in $radios) { if ([string]$r.Kind -eq '" + kind + "') { $target = $r } }\n" +
                "if ($target -eq $null) { Write-Output 'SET|NotFound|Unknown'; exit }\n" +
                "$desired = [Windows.Devices.Radios.RadioState]::" + (on ? "On" : "Off") + "\n" +
                "$res = Await ($target.SetStateAsync($desired)) ([Windows.Devices.Radios.RadioAccessStatus])\n" +
                "Write-Output (\"SET|\" + $res + \"|\" + $target.State)\n" +
                "} catch { Write-Output (\"ERR|\" + $_.Exception.Message) }\n";
        }

        public static string FindPowerShell()
        {
            try
            {
                string win = Environment.GetEnvironmentVariable("SystemRoot");
                if (!string.IsNullOrEmpty(win))
                {
                    string p = Path.Combine(win, @"System32\WindowsPowerShell\v1.0\powershell.exe");
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return "powershell.exe";
        }

        // 运行 PowerShell 脚本（-EncodedCommand 避免引号/中文转义问题），输出按 UTF-8 读取
        public static bool RunPowerShell(string script, int timeoutMs, out string output)
        {
            output = "";
            // 优先进程内执行：不启动 powershell.exe，避免被杀毒软件按隐藏窗口拦截
            string psErr;
            int psCode;
            string psOut = Fusion.Ps.Run(script, timeoutMs <= 0 ? 30000 : timeoutMs, out psErr, out psCode);
            if (psOut != null)
            {
                string txt = psOut.Trim();
                if (txt.Length == 0 && !string.IsNullOrEmpty(psErr)) txt = psErr;
                output = txt;
                return psCode == 0;
            }

            StringBuilder sb = new StringBuilder();
            try
            {
                string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
                ProcessStartInfo psi = new ProcessStartInfo(FindPowerShell(),
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    bool exited = p.WaitForExit(timeoutMs);
                    if (!exited)
                    {
                        try { p.Kill(); } catch { }
                        lock (sb) output = sb.ToString().Trim();
                        return false;
                    }
                    try { p.WaitForExit(); } catch { }
                    lock (sb) output = sb.ToString().Trim();
                    return p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
        }

        public static string FormatBtAddress(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            int i = id.LastIndexOf('-');
            string tail = i >= 0 ? id.Substring(i + 1) : id;
            string hex = Regex.Replace(tail, @"[^0-9A-Fa-f]", "").ToUpperInvariant();
            if (hex.Length != 12) return tail.ToUpperInvariant();
            StringBuilder sb = new StringBuilder();
            for (int k = 0; k < 12; k += 2)
            {
                if (k > 0) sb.Append(':');
                sb.Append(hex.Substring(k, 2));
            }
            return sb.ToString();
        }

        public static string FormatAdapterAddressHex(string dec)
        {
            if (string.IsNullOrEmpty(dec)) return "";
            try
            {
                ulong v = ulong.Parse(dec.Trim());
                string hex = v.ToString("X12");
                StringBuilder sb = new StringBuilder();
                for (int k = 0; k < 12; k += 2)
                {
                    if (k > 0) sb.Append(':');
                    sb.Append(hex.Substring(k, 2));
                }
                return sb.ToString();
            }
            catch { return dec; }
        }

        public static string FormatAdapterAddressRaw(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return "";
            string h = hex.Trim().ToUpperInvariant();
            if (h.Length != 12) return h;
            StringBuilder sb = new StringBuilder();
            for (int k = 0; k < 12; k += 2)
            {
                if (k > 0) sb.Append(':');
                sb.Append(h.Substring(k, 2));
            }
            return sb.ToString();
        }

        public static BtSnapshot ParseSnapshotOutput(string text)
        {
            BtSnapshot snap = new BtSnapshot();
            if (string.IsNullOrEmpty(text)) { snap.Error = "没有获取到蓝牙 / 无线电信息。"; return snap; }
            string[] lines = text.Replace("\r", "").Split('\n');
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string[] p = line.Split(new char[] { '|' }, 5);
                if (p[0] == "RADIO" && p.Length >= 4)
                {
                    BtRadioInfo r = new BtRadioInfo();
                    r.Kind = p[1]; r.Name = p[2]; r.State = p[3]; r.Present = true;
                    if (r.Kind == "WiFi") snap.Wifi = r;
                    else if (r.Kind == "Bluetooth") snap.Bluetooth = r;
                }
                else if (p[0] == "BTADAPTER" && p.Length >= 3)
                {
                    snap.AdapterAddress = FormatAdapterAddressHex(p[2]);
                }
                else if (p[0] == "BT" && p.Length >= 5)
                {
                    BtDeviceInfo d = new BtDeviceInfo();
                    d.Name = p[1];
                    d.RawStatus = p[2];
                    d.Connected = string.Equals(p[2], "Connected", StringComparison.OrdinalIgnoreCase);
                    d.Paired = string.Equals(p[3], "True", StringComparison.OrdinalIgnoreCase);
                    d.Address = FormatBtAddress(p[4]);
                    snap.Devices.Add(d);
                }
                else if (p[0] == "ERR")
                {
                    snap.Error = p.Length >= 2 ? p[1] : "WinRT 调用失败";
                    snap.Supported = false;
                }
                else if (p[0] == "BTWARN")
                {
                    snap.Error = p.Length >= 2 ? p[1] : "蓝牙信息读取失败";
                }
            }
            return snap;
        }

        // 异步读取无线电 + 蓝牙设备快照（耗时约 1~3 秒，请在后台线程调用）
        public static BtSnapshot GetRadioAndBtSnapshot()
        {
            string o;
            bool ok = RunPowerShell(BuildSnapshotScript(), 25000, out o);
            BtSnapshot snap = ParseSnapshotOutput(o);
            if (!ok && snap.Error.Length == 0) snap.Error = NetConfig.CleanOutput(o);
            if (!ok) snap.Supported = false;
            return snap;
        }

        // 打开或关闭无线电（kind = "WiFi" / "Bluetooth"）；返回结果状态
        public static bool SetRadio(string kind, bool on, out string stateOrError)
        {
            string o;
            bool ok = RunPowerShell(BuildSetRadioScript(kind, on), 20000, out o);
            stateOrError = "";
            if (!string.IsNullOrEmpty(o))
            {
                string[] lines = o.Replace("\r", "").Split('\n');
                for (int i = lines.Length - 1; i >= 0; i--)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith("SET|"))
                    {
                        string[] p = line.Split('|');
                        if (p.Length >= 3)
                        {
                            stateOrError = p[1] == "Allowed" ? p[2] : ("被系统拒绝（" + p[1] + "）");
                            return p[1] == "Allowed";
                        }
                    }
                    if (line.StartsWith("ERR|")) { stateOrError = line.Substring(4); return false; }
                }
            }
            stateOrError = ok ? "未知结果" : NetConfig.CleanOutput(o);
            return false;
        }
    }
}
