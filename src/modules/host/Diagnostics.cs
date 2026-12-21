using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace NetPilot
{
    internal sealed class DnsResult
    {
        public bool Ok;
        public string Error = "";
        public List<string> Addresses = new List<string>();
        public List<string> Cnames = new List<string>();
        public int ElapsedMs;

        public string AddressText
        {
            get { return Addresses.Count == 0 ? "" : string.Join(", ", Addresses.ToArray()); }
        }
    }

    internal sealed class DiagRow
    {
        public string Domain = "";
        public string HostsIP = "";
        public string SystemResult = "";
        public string PublicResult = "";
        public string TcpResult = "";
        public string Verdict = "";    // 生效 / 未命中 / 解析失败 / 仅 DNS 解析 / 检测中…
        public int VerdictKind;        // 0 生效, 1 未命中, 2 失败, 3 中性
        public bool SysOk;
        public bool PubOk;
        public int LatencyMs = -1;
    }

    // ================================================================
    //  DNS 工具：系统解析、UDP 直查公共 DNS、TCP 连通性、刷新缓存
    // ================================================================
    internal static class Diagnostics
    {
        // ---------- 系统解析（走 Windows 解析器，hosts 会在这里生效） ----------
        public static DnsResult ResolveSystem(string domain)
        {
            DnsResult r = new DnsResult();
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                IPAddress[] addrs = Dns.GetHostAddresses(domain);
                sw.Stop();
                r.ElapsedMs = (int)sw.ElapsedMilliseconds;
                List<string> v4 = new List<string>(), v6 = new List<string>();
                foreach (IPAddress a in addrs)
                {
                    if (a.AddressFamily == AddressFamily.InterNetwork) v4.Add(a.ToString());
                    else if (a.AddressFamily == AddressFamily.InterNetworkV6) v6.Add(a.ToString());
                }
                r.Addresses.AddRange(v4);
                r.Addresses.AddRange(v6);
                r.Ok = r.Addresses.Count > 0;
                if (!r.Ok) r.Error = "无解析结果";
            }
            catch (SocketException ex)
            {
                sw.Stop();
                r.ElapsedMs = (int)sw.ElapsedMilliseconds;
                r.Ok = false;
                r.Error = "解析失败(" + ex.SocketErrorCode + ")";
            }
            catch (Exception ex)
            {
                sw.Stop();
                r.Ok = false;
                r.Error = "解析失败：" + ex.Message;
            }
            return r;
        }

        // ---------- UDP 直查指定 DNS 服务器（默认只查 A 记录） ----------
        public static DnsResult QueryA(string domain, string dnsServer, int timeoutMs)
        {
            DnsResult r = new DnsResult();
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                byte[] q = BuildQuery(domain, 1);
                using (UdpClient udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = timeoutMs;
                    udp.Client.SendTimeout = timeoutMs;
                    udp.Send(q, q.Length, dnsServer, 53);
                    IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    byte[] resp = udp.Receive(ref ep);
                    sw.Stop();
                    r.ElapsedMs = (int)sw.ElapsedMilliseconds;
                    ParseResponse(resp, q, r);
                }
            }
            catch (SocketException ex)
            {
                sw.Stop();
                r.ElapsedMs = (int)sw.ElapsedMilliseconds;
                r.Ok = false;
                r.Error = ex.SocketErrorCode == SocketError.TimedOut ? "公共 DNS 超时" : ("公共 DNS 查询失败(" + ex.SocketErrorCode + ")");
            }
            catch (Exception ex)
            {
                sw.Stop();
                r.Ok = false;
                r.Error = "公共 DNS 查询失败：" + ex.Message;
            }
            return r;
        }

        private static byte[] BuildQuery(string domain, int qtype)
        {
            List<byte> buf = new List<byte>(64);
            ushort id = (ushort)(new Random(Guid.NewGuid().GetHashCode()).Next(1, 65535));
            buf.Add((byte)(id >> 8)); buf.Add((byte)(id & 0xFF));
            buf.Add(0x01); buf.Add(0x00);       // 标准查询，期望递归
            buf.Add(0x00); buf.Add(0x01);       // QDCOUNT = 1
            buf.Add(0x00); buf.Add(0x00);       // ANCOUNT
            buf.Add(0x00); buf.Add(0x00);       // NSCOUNT
            buf.Add(0x00); buf.Add(0x00);       // ARCOUNT
            string[] labels = domain.TrimEnd('.').Split('.');
            foreach (string lb in labels)
            {
                byte[] b = Encoding.ASCII.GetBytes(lb);
                if (b.Length > 63) throw new ArgumentException("域名标签过长");
                buf.Add((byte)b.Length);
                buf.AddRange(b);
            }
            buf.Add(0);
            buf.Add((byte)(qtype >> 8)); buf.Add((byte)(qtype & 0xFF));
            buf.Add(0x00); buf.Add(0x01);       // QCLASS = IN
            return buf.ToArray();
        }

        private static int SkipName(byte[] buf, int pos)
        {
            int guard = 0;
            while (pos < buf.Length && guard++ < 128)
            {
                byte len = buf[pos];
                if (len == 0) return pos + 1;
                if ((len & 0xC0) == 0xC0) return pos + 2;   // 压缩指针占 2 字节
                pos += 1 + len;
            }
            return pos;
        }

        private static string ReadName(byte[] buf, int pos, out int next)
        {
            List<string> parts = new List<string>();
            int guard = 0;
            int p = pos;
            bool jumped = false;
            next = pos;
            while (p < buf.Length && guard++ < 128)
            {
                byte len = buf[p];
                if (len == 0) { if (!jumped) next = p + 1; break; }
                if ((len & 0xC0) == 0xC0)
                {
                    int ptr = ((len & 0x3F) << 8) | buf[p + 1];
                    if (!jumped) { next = p + 2; jumped = true; }
                    p = ptr;
                    continue;
                }
                if (p + 1 + len > buf.Length) break;
                parts.Add(Encoding.ASCII.GetString(buf, p + 1, len));
                p += 1 + len;
                if (!jumped) next = p;
            }
            return string.Join(".", parts.ToArray());
        }

        private static void ParseResponse(byte[] resp, byte[] query, DnsResult r)
        {
            if (resp == null || resp.Length < 12) { r.Error = "响应过短"; r.Ok = false; return; }
            if (resp[0] != query[0] || resp[1] != query[1]) { r.Error = "响应 ID 不匹配"; r.Ok = false; return; }
            int flags = (resp[2] << 8) | resp[3];
            int rcode = flags & 0x0F;
            if (rcode == 3) { r.Error = "域名不存在(NXDOMAIN)"; r.Ok = false; return; }
            if (rcode != 0) { r.Error = "DNS 返回错误码 " + rcode; r.Ok = false; return; }
            int qd = (resp[4] << 8) | resp[5];
            int an = (resp[6] << 8) | resp[7];
            int pos = 12;
            for (int i = 0; i < qd; i++)
            {
                int n;
                ReadName(resp, pos, out n);
                pos = n + 4;
            }
            for (int i = 0; i < an; i++)
            {
                if (pos >= resp.Length) break;
                int n;
                string name = ReadName(resp, pos, out n);
                pos = n;
                if (pos + 10 > resp.Length) break;
                int type = (resp[pos] << 8) | resp[pos + 1];
                int rdlen = (resp[pos + 8] << 8) | resp[pos + 9];
                int rdata = pos + 10;
                if (rdata + rdlen > resp.Length) break;
                if (type == 1 && rdlen == 4)
                {
                    string ip = resp[rdata] + "." + resp[rdata + 1] + "." + resp[rdata + 2] + "." + resp[rdata + 3];
                    if (!r.Addresses.Contains(ip)) r.Addresses.Add(ip);
                }
                else if (type == 5)
                {
                    int cn;
                    string cname = ReadName(resp, rdata, out cn);
                    if (!r.Cnames.Contains(cname)) r.Cnames.Add(cname);
                }
                pos = rdata + rdlen;
            }
            r.Ok = r.Addresses.Count > 0;
            if (!r.Ok && r.Cnames.Count > 0) r.Error = "仅返回别名(CNAME)";
            else if (!r.Ok) r.Error = "无 A 记录";
        }

        // ---------- TCP 连通性 ----------
        public static bool TestTcp(string ip, int port, int timeoutMs, out int ms)
        {
            ms = -1;
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(IPAddress.Parse(ip), port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                    c.EndConnect(ar);
                    sw.Stop();
                    ms = (int)sw.ElapsedMilliseconds;
                    return true;
                }
            }
            catch
            {
                sw.Stop();
                return false;
            }
        }

        // ---------- 同时探测 443 / 80（取先连上的一个） ----------
        public static string ProbeHttp(string ip, out int ms)
        {
            ms = -1;
            if (string.IsNullOrEmpty(ip)) return "—";
            if (ip == "0.0.0.0" || ip == "::") return "黑洞地址(0.0.0.0)";
            int m443, m80;
            if (TestTcp(ip, 443, 1200, out m443)) { ms = m443; return "443 通 · " + m443 + "ms"; }
            if (TestTcp(ip, 80, 1200, out m80)) { ms = m80; return "80 通 · " + m80 + "ms"; }
            return "不可达";
        }

        // ---------- 刷新 DNS 缓存 ----------
        public static bool FlushDns(out string detail)
        {
            detail = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("ipconfig", "/flushdns");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = false;   // 输出无需使用，不重定向以免 ReadToEnd 阻塞
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    // 先等退出，超时才可能真正触发（原先 ReadToEnd 在前会导致永久阻塞）
                    if (!p.WaitForExit(5000))
                    {
                        try { p.Kill(); } catch { }
                        detail = "ipconfig 执行超时";
                        return false;
                    }
                    string err = p.StandardError.ReadToEnd();
                    if (p.ExitCode == 0)
                    {
                        detail = "DNS 解析缓存已刷新";
                        return true;
                    }
                    detail = "ipconfig 返回错误码 " + p.ExitCode + (err.Length > 0 ? "：" + err.Trim() : "");
                    return false;
                }
            }
            catch (Exception ex)
            {
                detail = "刷新 DNS 失败：" + ex.Message;
                return false;
            }
        }
    }
}
