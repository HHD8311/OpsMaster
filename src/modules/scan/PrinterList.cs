// 读取“本机已安装打印机”列表（与 网络打印机搜索器.exe 的读取方式一致）
// Win32_Printer 的 PortName → Win32_TCPIPPrinterPort 的 HostAddress 得到 IP
using System;
using System.Collections.Generic;
using System.Management;

namespace ScanToPc
{
    internal class InstalledPrinter
    {
        public string Name = "";
        public string Ip = "";
        public string Port = "";
        public bool IsDefault;

        public override string ToString()
        {
            return Name.Length > 0 ? Name + "  —  " + Ip : Ip;
        }
    }

    internal static class InstalledPrinters
    {
        public static List<InstalledPrinter> Load()
        {
            List<InstalledPrinter> list = new List<InstalledPrinter>();
            Dictionary<string, string> hostOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT Name, HostAddress FROM Win32_TCPIPPrinterPort"))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        string n = Convert.ToString(mo["Name"]);
                        string h = Convert.ToString(mo["HostAddress"]);
                        if (!string.IsNullOrEmpty(n))
                            hostOf[n.Trim()] = h == null ? "" : h.Trim();
                    }
                }
            }
            catch { }

            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT Name, PortName, Default FROM Win32_Printer"))
                {
                    foreach (ManagementObject mo in s.Get())
                    {
                        InstalledPrinter p = new InstalledPrinter();
                        p.Name = Convert.ToString(mo["Name"]);
                        p.Port = Convert.ToString(mo["PortName"]);
                        object d = mo["Default"];
                        p.IsDefault = d != null && Convert.ToBoolean(d);

                        string h;
                        if (!string.IsNullOrEmpty(p.Port) && hostOf.TryGetValue(p.Port.Trim(), out h))
                            p.Ip = h == null ? "" : h;

                        // 端口名里带 IP 的（如 IP_192.168.0.253、WSD 里的地址）也兜底认一下
                        if (string.IsNullOrEmpty(p.Ip))
                        {
                            System.Text.RegularExpressions.Match mm = System.Text.RegularExpressions.Regex.Match(
                                (p.Port == null ? "" : p.Port) + " " + (p.Name == null ? "" : p.Name),
                                @"\b(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})\b");
                            if (mm.Success) p.Ip = mm.Groups[1].Value;
                        }

                        // 只要能看到 IP 的打印机（虚拟打印机端口如 PORTPROMPT: 没有 IP，不列入）
                        if (!string.IsNullOrEmpty(p.Name) && !string.IsNullOrEmpty(p.Ip))
                            list.Add(p);
                    }
                }
            }
            catch { }

            list.Sort(delegate(InstalledPrinter a, InstalledPrinter b)
            {
                if (a.IsDefault != b.IsDefault) return a.IsDefault ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }
    }
}
