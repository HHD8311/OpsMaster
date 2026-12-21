// 扫描到PC 配置器  v1.0
// 用途：把任意品牌网络扫描仪/一体机的“扫描到PC/扫描到文件夹”在电脑侧一次配好
//       支持 SMB 扫描到文件夹、WSD 扫描到计算机、eSCL 主动拉取三种通用通路
// 编译：见上级目录 build.ps1（一键编译，直接调用系统 csc 并嵌入 engine.js 资源），
//       或双击「编译.bat」；单独手写 csc 命令容易漏文件/漏资源，不建议。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ScanToPc
{
    // ------------------------------------------------------------------ 基础
    internal static class Cmd
    {
        public static int Run(string file, string args, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                try
                {
                    psi.StandardOutputEncoding = Encoding.GetEncoding(936);
                    psi.StandardErrorEncoding = Encoding.GetEncoding(936);
                }
                catch { }
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit(60000);
                    output = (o + "\r\n" + e).Trim();
                    return p.HasExited ? p.ExitCode : -1;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }

        public static bool ContainsAny(string s, params string[] keys)
        {
            if (s == null) return false;
            foreach (string k in keys)
                if (s.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }
    }

    internal class Cfg
    {
        public string Folder = @"D:\扫描件";
        public string Share = "ScanToPC";
        public string User = "scanuser";
        public string Password = "Scan12345";
        public bool DoFirewall = true;
        public bool DoWsd = true;

        public string FullSharePath
        {
            get { return @"\\" + Environment.MachineName + @"\" + Share; }
        }

        public void Normalize()
        {
            if (string.IsNullOrEmpty(Folder)) Folder = @"D:\扫描件";
            Folder = Folder.TrimEnd('\\');
            if (string.IsNullOrEmpty(Share)) Share = "ScanToPC";
            if (string.IsNullOrEmpty(User)) User = "scanuser";
            if (string.IsNullOrEmpty(Password)) Password = "Scan12345";
        }
    }

    // ------------------------------------------------------------------ 配置引擎
    internal class Provisioner
    {
        private readonly Action<string> _log;
        public Cfg Cfg;
        public int FailCount;

        public Provisioner(Action<string> log) { _log = log; }

        private void L(string s) { if (_log != null) _log(s); }

        private void Ok(string s) { L("   [OK] " + s); }
        private void Bad(string s) { FailCount++; L("   [失败] " + s); }
        private void Info(string s) { L("   · " + s); }

        public bool Install()
        {
            Cfg.Normalize();
            FailCount = 0;
            int idx = 0;

            L("[步骤 " + (++idx) + "] 检查管理员权限");
            if (!IsAdmin()) { Bad("当前不是管理员权限，无法创建共享和账号"); return false; }
            Ok("管理员权限正常");

            L("[步骤 " + (++idx) + "] 创建接收目录 " + Cfg.Folder);
            try
            {
                if (!Directory.Exists(Cfg.Folder)) Directory.CreateDirectory(Cfg.Folder);
                Ok("目录就绪: " + Cfg.Folder);
            }
            catch (Exception ex) { Bad("创建目录失败: " + ex.Message); return false; }

            L("[步骤 " + (++idx) + "] 创建/更新扫描接收账号 " + Cfg.User);
            EnsureUser();

            L("[步骤 " + (++idx) + "] 授予目录访问权限");
            GrantFolder();

            L("[步骤 " + (++idx) + "] 创建 SMB 共享 " + Cfg.Share);
            EnsureShare();

            L("[步骤 " + (++idx) + "] 开放防火墙端口");
            if (Cfg.DoFirewall) AddFirewall(); else Info("已跳过（用户未勾选）");

            L("[步骤 " + (++idx) + "] 启用设备发现服务（WSD/SSDP）");
            if (Cfg.DoWsd) EnableDiscovery(); else Info("已跳过（用户未勾选）");

            L("[步骤 " + (++idx) + "] 访问自检（模拟扫描仪连接到本机共享）");
            SelfTest();

            L("[步骤 " + (++idx) + "] 生成配置卡");
            WriteCard();

            L("");
            if (FailCount == 0) L(">>> 配置完成，可以到扫描仪面板上填写共享路径了。");
            else L(">>> 配置结束，但有 " + FailCount + " 项失败，请查看上面的[失败]提示。");
            return FailCount == 0;
        }

        public static bool IsAdmin()
        {
            try
            {
                System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal p = new System.Security.Principal.WindowsPrincipal(id);
                return p.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private void EnsureUser()
        {
            string outp;
            int code = Cmd.Run("net", "user \"" + Cfg.User + "\"", out outp);
            bool exists = code == 0;
            if (!exists)
            {
                code = Cmd.Run("net", "user \"" + Cfg.User + "\" \"" + Cfg.Password + "\" /add /expires:never /comment:\"扫描接收账号\"", out outp);
                if (code != 0) { Bad("创建账号失败: " + outp); return; }
                Ok("账号已创建: " + Cfg.User);
            }
            else
            {
                code = Cmd.Run("net", "user \"" + Cfg.User + "\" \"" + Cfg.Password + "\"", out outp);
                if (code != 0) { Bad("更新账号密码失败: " + outp); return; }
                Cmd.Run("net", "user \"" + Cfg.User + "\" /expires:never", out outp);
                Ok("账号已存在，密码已同步为当前设置");
            }
            // 确保账号可用（未禁用、加入 Users 组）
            Cmd.Run("net", "user \"" + Cfg.User + "\" /active:yes", out outp);
            Cmd.Run("net", "localgroup Users \"" + Cfg.User + "\" /add", out outp);
            // 不允许该账号通过远程桌面登录（减小风险）
            Cmd.Run("net", "localgroup \"Remote Desktop Users\" \"" + Cfg.User + "\" /delete", out outp);
        }

        private void GrantFolder()
        {
            string outp;
            // 路径结尾反斜杠加倍，否则 icacls 会把它和后面的引号一起当成转义引号
            string dir = Cfg.Folder;
            if (dir != null && dir.EndsWith("\\")) dir += "\\";
            int code = Cmd.Run("icacls", "\"" + dir + "\" /grant:r \"" + Cfg.User + ":(OI)(CI)F\" /T /C /Q", out outp);
            if (code != 0) Bad("设置目录权限失败: " + outp);
            else Ok("已授予 " + Cfg.User + " 对目录的完全控制权限");
        }

        private void EnsureShare()
        {
            string outp;
            int code = Cmd.Run("net", "share \"" + Cfg.Share + "\"", out outp);
            if (code == 0)
            {
                // 已存在：检查指向路径是否一致
                if (outp.IndexOf(Cfg.Folder, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Ok("共享已存在且指向正确: " + Cfg.Share + " -> " + Cfg.Folder);
                    Cmd.Run("net", "share \"" + Cfg.Share + "\" /GRANT:\"" + Cfg.User + ",FULL\"", out outp);
                    return;
                }
                Cmd.Run("net", "share \"" + Cfg.Share + "\" /delete", out outp);
                Info("原共享指向不同路径，已重建");
            }

            code = Cmd.Run("net", "share \"" + Cfg.Share + "=" + Cfg.Folder + "\" /GRANT:\"" + Cfg.User + ",FULL\" /REMARK:\"扫描件接收\"", out outp);
            if (code != 0) Bad("创建共享失败: " + outp);
            else Ok("共享已创建: " + Cfg.FullSharePath);
        }

        private static readonly string[] RuleNames = new string[] {
            "ScanToPC-SMB-445", "ScanToPC-SMB-139", "ScanToPC-WSD-Discovery", "ScanToPC-WSD-Http"
        };

        private void AddFirewall()
        {
            AddRule(RuleNames[0], "TCP", "445");
            AddRule(RuleNames[1], "TCP", "139");
            AddRule(RuleNames[2], "UDP", "3702");
            AddRule(RuleNames[3], "TCP", "5357");
        }

        private void AddRule(string name, string proto, string port)
        {
            string outp;
            Cmd.Run("netsh", "advfirewall firewall delete rule name=\"" + name + "\"", out outp);
            int code = Cmd.Run("netsh", "advfirewall firewall add rule name=\"" + name +
                "\" dir=in action=allow protocol=" + proto + " localport=" + port + " profile=any", out outp);
            if (code != 0) Bad("防火墙规则 " + proto + "/" + port + " 添加失败: " + outp);
            else Ok("已放行 " + proto + " " + port);
        }

        private void EnableDiscovery()
        {
            string[] svcs = new string[] { "FDResPub", "fdPHost", "SSDPSRV", "upnphost", "lanmanserver" };
            foreach (string s in svcs)
            {
                string outp;
                Cmd.Run("sc", "config " + s + " start= auto", out outp);
                int code = Cmd.Run("sc", "start " + s, out outp);
                if (code != 0 && !Cmd.ContainsAny(outp, "已在运行", "已经启动", "RUNNING"))
                    Info("服务 " + s + " 启动返回: " + FirstLine(outp));
                else Ok("服务 " + s + " 已启用");
            }
        }

        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] lines = s.Split('\n');
            return lines[0].Trim();
        }

        private void SelfTest()
        {
            string outp;
            string unc = Cfg.FullSharePath;
            Cmd.Run("net", "use " + unc + " /delete /y", out outp);
            int code = Cmd.Run("cmd", "/c net use " + unc + " \"" + Cfg.Password + "\" /user:\"" +
                Environment.MachineName + "\\" + Cfg.User + "\"", out outp);
            if (code == 0)
            {
                Ok("认证通过：该账号可以访问 " + unc);
                try
                {
                    File.WriteAllText(Path.Combine(Cfg.Folder, "_连接测试_" + DateTime.Now.ToString("HHmmss") + ".txt"),
                        "扫描接收目录连接测试 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n", Encoding.UTF8);
                    Ok("写入测试通过");
                }
                catch (Exception ex) { Bad("写入测试失败: " + ex.Message); }
                Cmd.Run("net", "use " + unc + " /delete /y", out outp);
            }
            else
            {
                Bad("认证测试失败：" + FirstLine(outp));
                Info("常见原因：访问模式为“仅来宾”而非“经典”，或密码策略拒绝简单密码");
            }
        }

        public string BuildCard()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=========== 扫描到PC 配置卡 ===========");
            sb.AppendLine("生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("本机名称: " + Environment.MachineName);
            sb.AppendLine("");
            sb.AppendLine("【方式一】扫描到网络文件夹 / SMB（所有品牌通用，推荐）");
            sb.AppendLine("  路径      : " + Cfg.FullSharePath);
            sb.AppendLine("  登录用户  : " + Cfg.User);
            sb.AppendLine("  密码      : " + Cfg.Password);
            sb.AppendLine("  说明      : 扫描仪面板上的“扫描到文件夹/共享文件夹/SMB”都填这一套；");
            sb.AppendLine("              若提示路径格式不对，可试 \\\\" + Environment.MachineName + "\\" + Cfg.Share + " 或 " + Cfg.Folder);
            sb.AppendLine("");
            sb.AppendLine("【方式二】扫描到计算机 / WSD（惠普、佳能、爱普生、兄弟等桌面机常见）");
            sb.AppendLine("  设备面板选择“扫描到计算机”，列表中应能看到本机名称: " + Environment.MachineName);
            sb.AppendLine("  若看不到，先确认本机与设备在同一网段、本机“网络”里能发现该设备");
            sb.AppendLine("");
            sb.AppendLine("【方式三】本机主动拉取（支持 eSCL/AirScan 的机型）");
            sb.AppendLine("  在“网络设备”页选中设备，点击“从设备拉取扫描”即可，无需在设备上做任何设置");
            sb.AppendLine("");
            sb.AppendLine("本机 IP 列表:");
            foreach (string ip in LocalIps()) sb.AppendLine("  " + ip);
            sb.AppendLine("=======================================");
            return sb.ToString();
        }

        private void WriteCard()
        {
            try
            {
                string path = Path.Combine(Cfg.Folder, "扫描到PC_配置卡.txt");
                File.WriteAllText(path, BuildCard(), new UTF8Encoding(true));
                Ok("配置卡已保存: " + path);
            }
            catch (Exception ex) { Info("配置卡保存失败: " + ex.Message); }
        }

        public static List<string> LocalIps()
        {
            List<string> ips = new List<string>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork) ips.Add(ua.Address.ToString());
                }
            }
            catch { }
            return ips;
        }

        public void Uninstall(bool deleteFolder)
        {
            Cfg.Normalize();
            FailCount = 0;
            L("开始撤销配置…");
            string outp;

            foreach (string n in RuleNames)
            {
                Cmd.Run("netsh", "advfirewall firewall delete rule name=\"" + n + "\"", out outp);
            }
            Ok("防火墙规则已移除");

            if (Cmd.Run("net", "share \"" + Cfg.Share + "\"", out outp) == 0)
            {
                Cmd.Run("net", "share \"" + Cfg.Share + "\" /delete", out outp);
                Ok("共享已删除: " + Cfg.Share);
            }
            else Info("共享不存在，跳过");

            if (Cmd.Run("net", "user \"" + Cfg.User + "\"", out outp) == 0)
            {
                Cmd.Run("net", "user \"" + Cfg.User + "\" /delete", out outp);
                Ok("账号已删除: " + Cfg.User);
            }
            else Info("账号不存在，跳过");

            if (deleteFolder && Directory.Exists(Cfg.Folder))
            {
                try { Directory.Delete(Cfg.Folder, true); Ok("目录已删除: " + Cfg.Folder); }
                catch (Exception ex) { Bad("目录删除失败（可能被占用）: " + ex.Message); }
            }
            L("撤销完成。");
        }

        public List<string> Status()
        {
            Cfg.Normalize();
            List<string> r = new List<string>();
            string outp;

            r.Add((Directory.Exists(Cfg.Folder) ? "[√] " : "[×] ") + "接收目录: " + Cfg.Folder);
            bool userOk = Cmd.Run("net", "user \"" + Cfg.User + "\"", out outp) == 0;
            r.Add((userOk ? "[√] " : "[×] ") + "接收账号: " + Cfg.User);
            bool shareOk = Cmd.Run("net", "share \"" + Cfg.Share + "\"", out outp) == 0;
            r.Add((shareOk ? "[√] " : "[×] ") + "SMB 共享: " + Cfg.FullSharePath);

            bool fwOk = Cmd.Run("netsh", "advfirewall firewall show rule name=\"ScanToPC-SMB-445\"", out outp) == 0;
            r.Add((fwOk ? "[√] " : "[×] ") + "防火墙放行 445 端口");

            bool svcOk = false;
            try
            {
                using (ServiceControllerLite sc = new ServiceControllerLite("FDResPub")) svcOk = sc.IsRunning;
            }
            catch { }
            r.Add((svcOk ? "[√] " : "[×] ") + "设备发现服务 FDResPub");

            r.Add("[i] 本机名称: " + Environment.MachineName);
            r.Add("[i] 本机 IP: " + string.Join(", ", LocalIps().ToArray()));
            return r;
        }
    }

    // 轻量服务状态查询（避免额外引用 System.ServiceProcess）
    internal class ServiceControllerLite : IDisposable
    {
        private readonly ServiceControllerInner _inner;
        public ServiceControllerLite(string name) { _inner = new ServiceControllerInner(name); }
        public bool IsRunning { get { return _inner.IsRunning(); } }
        public void Dispose() { }
    }

    internal class ServiceControllerInner
    {
        private readonly string _name;
        public ServiceControllerInner(string name) { _name = name; }
        public bool IsRunning()
        {
            string outp;
            int code = Cmd.Run("sc", "query \"" + _name + "\"", out outp);
            return code == 0 && outp.IndexOf("RUNNING", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    // ------------------------------------------------------------------ 网络设备发现
    internal class NetDevice
    {
        public string Ip = "";
        public string Name = "";
        public string Proto = "";
        public bool Escl = false;
        public string Detail = "";
    }

    internal static class Discovery
    {
        public static List<NetDevice> Find(Action<string> log)
        {
            List<NetDevice> list = new List<NetDevice>();
            Dictionary<string, NetDevice> byIp = new Dictionary<string, NetDevice>();

            // WSD 组播
            try
            {
                string mid = "urn:uuid:" + Guid.NewGuid().ToString();
                string probe = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                    "<soap:Envelope xmlns:soap=\"http://www.w3.org/2003/05/soap-envelope\" " +
                    "xmlns:wsa=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" " +
                    "xmlns:wsd=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\" " +
                    "xmlns:wsdp=\"http://schemas.xmlsoap.org/ws/2006/02/devprof\">" +
                    "<soap:Header><wsa:To>urn:schemas-xmlsoap-org:ws:2005:04:discovery</wsa:To>" +
                    "<wsa:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</wsa:Action>" +
                    "<wsa:MessageID>" + mid + "</wsa:MessageID></soap:Header>" +
                    "<soap:Body><wsd:Probe><wsd:Types>wsdp:Device</wsd:Types></wsd:Probe></soap:Body></soap:Envelope>";

                using (UdpClient udp = new UdpClient())
                {
                    udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
                    udp.Client.ReceiveTimeout = 400;
                    byte[] d = Encoding.UTF8.GetBytes(probe);
                    udp.Send(d, d.Length, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 3702));
                    Stopwatch sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 2500)
                    {
                        try
                        {
                            IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                            byte[] buf = udp.Receive(ref ep);
                            string s = Encoding.UTF8.GetString(buf);
                            if (s.IndexOf("ProbeMatches", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            string types = Tag(s, "Types");
                            if (!Cmd.ContainsAny(types, "scan", "print")) continue;
                            NetDevice nd;
                            if (!byIp.TryGetValue(ep.Address.ToString(), out nd))
                            {
                                nd = new NetDevice();
                                nd.Ip = ep.Address.ToString();
                                nd.Name = Cmd.ContainsAny(types, "scan") ? "WSD 扫描设备" : "WSD 打印/扫描设备";
                                nd.Proto = "WSD";
                                nd.Detail = "服务类型: " + types;
                                byIp[nd.Ip] = nd;
                                list.Add(nd);
                            }
                        }
                        catch (SocketException) { }
                    }
                }
                if (log != null) log("WSD 组播发现完成，累计 " + list.Count + " 台");
            }
            catch (Exception ex) { if (log != null) log("WSD 发现异常: " + ex.Message); }

            // 网段探测
            List<string> hosts = LocalHosts();
            if (log != null) log("开始探测本网段 " + hosts.Count + " 个地址…");
            int idx = -1, done = 0, workers = Math.Min(64, Math.Max(8, hosts.Count));
            object gate = new object();
            List<string> cand = new List<string>();
            ManualResetEvent fin = new ManualResetEvent(false);
            int remain = workers;
            for (int w = 0; w < workers; w++)
            {
                Thread t = new Thread(delegate()
                {
                    while (true)
                    {
                        string ip;
                        lock (gate) { idx++; ip = idx < hosts.Count ? hosts[idx] : null; }
                        if (ip == null) break;
                        if (TcpOpen(ip, 80, 400) || TcpOpen(ip, 631, 300) || TcpOpen(ip, 9100, 300))
                            lock (gate) cand.Add(ip);
                        Interlocked.Increment(ref done);
                    }
                    if (Interlocked.Decrement(ref remain) == 0) fin.Set();
                });
                t.IsBackground = true; t.Start();
            }
            fin.WaitOne(60000);

            foreach (string ip in cand)
            {
                string caps = HttpGet("http://" + ip + "/eSCL/ScannerCapability", 1200);
                bool escl = caps != null && caps.IndexOf("ScannerCapability", StringComparison.OrdinalIgnoreCase) >= 0;
                string title = "";
                string html = HttpGet("http://" + ip + "/", 800);
                if (html != null)
                {
                    Match m = Regex.Match(html, "<title[^>]*>(.*?)</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                    if (m.Success) title = Clean(m.Groups[1].Value);
                }
                NetDevice nd;
                if (!byIp.TryGetValue(ip, out nd)) { nd = new NetDevice(); nd.Ip = ip; byIp[ip] = nd; list.Add(nd); }
                if (string.IsNullOrEmpty(nd.Name) || nd.Name == "WSD 扫描设备" || nd.Name == "WSD 打印/扫描设备")
                    nd.Name = title.Length > 0 ? title : (escl ? "网络扫描仪" : "网络设备");
                nd.Escl = escl;
                nd.Proto = string.IsNullOrEmpty(nd.Proto) ? "端口探测" : nd.Proto + "+eSCL";
                nd.Detail = "开放端口扫描完成；eSCL(AirScan): " + (escl ? "支持" : "不支持");
                if (!escl && title.Length == 0) nd.Detail += "；无网页界面";
            }
            if (log != null) log("网段探测完成，合计 " + list.Count + " 台设备");
            return list;
        }

        private static string Tag(string xml, string tag)
        {
            Match m = Regex.Match(xml, "<(?:[\\w\\-]+:)?" + tag + "[^>]*>(.*?)</(?:[\\w\\-]+:)?" + tag + ">",
                RegexOptions.Singleline | RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }

        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { s = WebUtility.HtmlDecode(s); } catch { }
            s = s.Replace('\u00A0', ' ');
            s = Regex.Replace(s, "<[^>]+>", "");
            return Regex.Replace(s, "\\s+", " ").Trim();
        }

        public static bool TcpOpen(string ip, int port, int timeoutMs)
        {
            Socket s = null;
            try
            {
                s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                IAsyncResult ar = s.BeginConnect(new IPEndPoint(IPAddress.Parse(ip), port), null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                s.EndConnect(ar);
                return true;
            }
            catch { return false; }
            finally { if (s != null) { try { s.Close(); } catch { } } }
        }

        public static string HttpGet(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "ScanToPc/1.0";
                req.KeepAlive = false;
                req.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    return ReadAll(resp);
            }
            catch (WebException we)
            {
                HttpWebResponse r = we.Response as HttpWebResponse;
                if (r != null) { try { return ReadAll(r); } catch { } }
                return null;
            }
            catch { return null; }
        }

        private static string ReadAll(HttpWebResponse resp)
        {
            using (Stream st = resp.GetResponseStream())
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int n;
                while ((n = st.Read(buf, 0, buf.Length)) > 0) { ms.Write(buf, 0, n); if (ms.Length > 120000) break; }
                byte[] b = ms.ToArray();
                string cs = resp.CharacterSet;
                string s = null;
                try { if (!string.IsNullOrEmpty(cs)) s = Encoding.GetEncoding(cs).GetString(b); } catch { }
                if (s == null) { try { s = new UTF8Encoding(false, true).GetString(b); } catch { s = Encoding.GetEncoding(936).GetString(b); } }
                return s;
            }
        }

        public static List<string> LocalHosts()
        {
            List<string> hosts = new List<string>();
            HashSet<string> seen = new HashSet<string>();
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    IPAddress mask = ua.IPv4Mask;
                    if (mask == null) continue;
                    uint ip = ToUint(ua.Address.GetAddressBytes());
                    uint mk = ToUint(mask.GetAddressBytes());
                    uint net = ip & mk;
                    uint bcast = net | (~mk);
                    if (bcast - net - 1 > 1022) { net = ip & 0xFFFFFF00u; bcast = net | 0xFFu; }
                    for (uint h = net + 1; h < bcast; h++)
                    {
                        if (h == ip) continue;
                        string s = UintToIp(h);
                        if (seen.Add(s)) hosts.Add(s);
                    }
                }
            }
            return hosts;
        }

        private static uint ToUint(byte[] b) { return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3]; }
        private static string UintToIp(uint v) { return ((v >> 24) & 255) + "." + ((v >> 16) & 255) + "." + ((v >> 8) & 255) + "." + (v & 255); }

        // eSCL 拉取扫描（实验）：POST 创建作业 -> GET 取图
        public static string PullScan(string ip, string outDir, Action<string> log)
        {
            try
            {
                string xml =
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                    "<scan:ScanSettings xmlns:scan=\"http://schemas.hp.com/imaging/escl/2011/05/03\" " +
                    "xmlns:pwg=\"http://www.pwg.org/schemas/2010/12/sm\">" +
                    "<pwg:Version>2.6</pwg:Version>" +
                    "<pwg:ScanRegions><pwg:ScanRegion><pwg:Height>3508</pwg:Height>" +
                    "<pwg:Width>2480</pwg:Width><pwg:XOffset>0</pwg:XOffset><pwg:YOffset>0</pwg:YOffset>" +
                    "</pwg:ScanRegion></pwg:ScanRegions>" +
                    "<pwg:InputSource>Platen</pwg:InputSource>" +
                    "<scan:DocumentFormatExt>image/jpeg</scan:DocumentFormatExt>" +
                    "<scan:XResolution>200</scan:XResolution>" +
                    "<scan:YResolution>200</scan:YResolution>" +
                    "<scan:ColorMode>RGB24</scan:ColorMode>" +
                    "<scan:CompressionFactor>25</scan:CompressionFactor>" +
                    "</scan:ScanSettings>";

                string jobUrl = null;
                byte[] body = Encoding.UTF8.GetBytes(xml);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + ip + "/eSCL/ScanJobs");
                req.Method = "POST";
                req.ContentType = "text/xml";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.Proxy = null;
                req.ContentLength = body.Length;
                using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    jobUrl = resp.Headers["Location"];
                }
                if (string.IsNullOrEmpty(jobUrl)) { if (log != null) log("设备未返回扫描作业地址"); return null; }
                jobUrl = jobUrl.TrimEnd('/');
                if (jobUrl.StartsWith("/")) jobUrl = "http://" + ip + jobUrl;

                HttpWebRequest g = (HttpWebRequest)WebRequest.Create(jobUrl + "/NextDocument");
                g.Timeout = 30000;
                g.ReadWriteTimeout = 30000;
                g.Proxy = null;
                using (HttpWebResponse resp = (HttpWebResponse)g.GetResponse())
                using (Stream st = resp.GetResponseStream())
                using (FileStream fs = new FileStream(outDir, FileMode.Create))
                {
                    byte[] buf = new byte[16384];
                    int n;
                    while ((n = st.Read(buf, 0, buf.Length)) > 0) fs.Write(buf, 0, n);
                }
                return outDir;
            }
            catch (Exception ex)
            {
                if (log != null) log("拉取扫描失败: " + ex.Message);
                return null;
            }
        }
    }
}
