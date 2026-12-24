using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrinterFinder
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            try
            {
                ServicePointManager.Expect100Continue = false;
            }
            catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    // ============================ 建队列看护 ============================
    // Add-Printer 在部分驱动（尤其是 HP Universal 这类会联网探测设备的驱动）上会长时间不返回，
    // 脚本里直接调用会让「安装打印机」窗口一直停在第 3 步。这里改成：
    //   1) 先看注册表里队列是否已经存在（纯本地读取，不会阻塞）
    //   2) 交给子进程限时创建，超时就杀掉
    //   3) 无论子进程怎么结束，都以「打印后台实际有没有这个队列」判定成功与否
    //   4) 还不行再用 printui.dll 兜底一次
    internal static class QueueTool
    {
        // 直接拼进安装脚本里的 PowerShell 函数定义（脚本里已定义 $logDir 和 W）
        public const string PsHelper = @"
# ── 建队列看护：限时创建 + 以实际状态判定，避免 Add-Printer 无响应把界面挂死 ──
$dq = [char]34
$sq = [char]39
function Test-QueueReal([string]$n) {
    if ([string]::IsNullOrWhiteSpace($n)) { return $false }
    try { return (Test-Path -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers\' + $n)) } catch { return $false }
}
function New-QueueSafe([string]$qName, [string]$qDriver, [string]$qPort) {
    if (Test-QueueReal $qName) {
        W ('  队列已存在：' + $qName + '，无需重复创建')
        return $true
    }
    $psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $sub = Join-Path $logDir ('queue_' + [Guid]::NewGuid().ToString('N') + '.ps1')
    $tpl = @'
$ErrorActionPreference = 'Stop'
Add-Printer -Name '__Q__' -DriverName '__D__' -PortName '__P__'
exit 0
'@
    $q1 = [string]$qName
    $q2 = [string]$qDriver
    $q3 = [string]$qPort
    $q1 = $q1.Replace([string]$sq, [string]($sq + $sq))
    $q2 = $q2.Replace([string]$sq, [string]($sq + $sq))
    $q3 = $q3.Replace([string]$sq, [string]($sq + $sq))
    $code = $tpl.Replace('__Q__', $q1).Replace('__D__', $q2).Replace('__P__', $q3)
    try { [System.IO.File]::WriteAllText($sub, $code, (New-Object System.Text.UTF8Encoding($true))) }
    catch { W ('  写创建脚本失败：' + $_.Exception.Message); return $false }

    $outF = Join-Path $logDir 'queue_out.txt'
    $errF = Join-Path $logDir 'queue_err.txt'
    foreach ($f in @($outF, $errF)) { try { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue } } catch { } }
    try {
        $pr = Start-Process -FilePath $psExe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NonInteractive', '-File', $sub) -PassThru -WindowStyle Hidden -RedirectStandardOutput $outF -RedirectStandardError $errF
        W '  已交给打印后台服务创建队列（队列一出现就继续，最多等 90 秒）…'
        $deadline = (Get-Date).AddSeconds(90)
        while ((Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 600
            if (Test-QueueReal $qName) { break }
            try { if ($pr.HasExited) { break } } catch { }
        }
        if (Test-QueueReal $qName) {
            W '  队列已出现，创建完成'
            try { if (-not $pr.HasExited) { $pr.Kill() } } catch { }
            Start-Sleep -Milliseconds 400
        } else {
            W '  90 秒内没查到队列，结束后台创建进程（下一步改用 printui 方式）'
            try { $pr.Kill() } catch { }
        }
    } catch { W ('  启动后台创建进程失败：' + $_.Exception.Message) }

    if (Test-QueueReal $qName) {
        try { Remove-Item -LiteralPath $sub -Force -ErrorAction SilentlyContinue } catch { }
        return $true
    }

    foreach ($f in @($errF, $outF)) {
        try {
            if (Test-Path -LiteralPath $f) {
                $t = (Get-Content -LiteralPath $f -Raw -ErrorAction SilentlyContinue)
                if ($t -and $t.Trim().Length -gt 0) { W ('  ' + $t.Trim()) }
            }
        } catch { }
    }

    W '  改用 printui 方式再建一次…'
    $infPath = ''
    try { $dd = Get-PrinterDriver -Name $qDriver -ErrorAction SilentlyContinue; if ($dd) { $infPath = [string]$dd.InfPath } } catch { }
    if ([string]::IsNullOrWhiteSpace($infPath) -or -not (Test-Path -LiteralPath $infPath)) { $infPath = Join-Path $env:SystemRoot 'inf\ntprint.inf' }
    $argLine = 'printui.dll,PrintUIEntry /if /b ' + $dq + $qName + $dq + ' /f ' + $dq + $infPath + $dq + ' /r ' + $dq + $qPort + $dq + ' /m ' + $dq + $qDriver + $dq
    try {
        $p2 = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList $argLine -PassThru -WindowStyle Hidden
        $deadline2 = (Get-Date).AddSeconds(45)
        while ((Get-Date) -lt $deadline2) {
            Start-Sleep -Milliseconds 600
            if (Test-QueueReal $qName) { break }
            try { if ($p2.HasExited) { break } } catch { }
        }
        if (-not (Test-QueueReal $qName)) {
            W '  printui 45 秒内没建出队列'
            try { $p2.Kill() } catch { }
        }
        Start-Sleep -Milliseconds 500
    } catch { W ('  printui 方式失败：' + $_.Exception.Message) }
    try { Remove-Item -LiteralPath $sub -Force -ErrorAction SilentlyContinue } catch { }
    return (Test-QueueReal $qName)
}

";

        /// <summary>注册表里是否已有这台打印队列（纯本地读取，不会被打印后台卡住）</summary>
        public static bool Exists(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Print\Printers\" + name))
                    return k != null;
            }
            catch { return false; }
        }
    }

    // ============================ 数据模型 ============================

    public class BrandInfo
    {
        public string Name;         // 显示名：惠普 HP
        public string En;           // 英文名，用于检索：HP
        public string[] Keys;       // 识别关键字（含产品线）
        public string[] Strip;      // 从型号中剔除的厂商词
        public string Home;         // 官方驱动下载入口
        public string Domain;       // 官方站点域名，用于站内检索
    }

    public class DriverLink
    {
        public string Title;
        public string Url;
        public string Note;
        public override string ToString() { return Title; }
    }

    public class PrinterEntry
    {
        public string Ip = "";
        public string Host = "";
        public string HostSource = "";
        public List<int> Ports = new List<int>();
        public BrandInfo Brand;
        public string Model = "";
        public string RawInfo = "";
        public string Source = "";

        public string PortText
        {
            get
            {
                var s = new List<string>();
                foreach (int p in Ports) s.Add(p.ToString());
                return string.Join(",", s.ToArray());
            }
        }

        public string BrandText { get { return Brand == null ? "未知品牌" : Brand.Name; } }
        public string ModelText { get { return Model.Length == 0 ? "(未识别)" : Model; } }
    }

    // ============================ 品牌库 ============================

    public static class BrandDb
    {
        public static readonly BrandInfo[] All = new BrandInfo[]
        {
            new BrandInfo { Name="惠普 HP", En="HP",
                Keys=new[]{"hewlett","laserjet","officejet","deskjet","designjet","pagewide","hp"},
                Strip=new[]{"hewlett","packard","hp"},
                Home="https://support.hp.com/cn-zh/drivers/printers", Domain="support.hp.com" },

            new BrandInfo { Name="佳能 Canon", En="Canon",
                Keys=new[]{"canon","佳能","imagerunner","ir-adv","iradv","i-sensys","lbp","imageclass","maxify","pixma","imageprograf","selphy"},
                Strip=new[]{"canon","佳能"},
                Home="https://www.canon.com.cn/supports/download/", Domain="canon.com.cn" },

            new BrandInfo { Name="柯尼卡美能达 KONICA MINOLTA", En="KONICA MINOLTA",
                Keys=new[]{"konica","minolta","bizhub","magicolor","pagepro","ineo"},
                Strip=new[]{"konica","minolta"},
                Home="https://www.konicaminolta.com.cn/business/support/download/", Domain="konicaminolta.com.cn" },

            new BrandInfo { Name="富士胶片 FUJIFILM", En="FUJIFILM",
                Keys=new[]{"fujifilm","fuji","apeos","docucentre","docuprint"},
                Strip=new[]{"fujifilm","fuji","xerox","film"},
                Home="https://www.fujifilm.com/fbcn/support/download/", Domain="fujifilm.com" },

            new BrandInfo { Name="爱普生 Epson", En="EPSON",
                Keys=new[]{"epson","workforce","ecotank","stylus","expression","surecolor","wf-"},
                Strip=new[]{"epson","seiko"},
                Home="https://www.epson.com.cn/tech_support/", Domain="epson.com.cn" },

            new BrandInfo { Name="兄弟 Brother", En="Brother",
                Keys=new[]{"brother","hl-","dcp-","mfc-","ads-"},
                Strip=new[]{"brother"},
                Home="https://www.brother.cn/support", Domain="brother.cn" },

            new BrandInfo { Name="理光 RICOH", En="RICOH",
                Keys=new[]{"ricoh","aficio","imagio","web image monitor","pro c","mp c","im c","sg "},
                Strip=new[]{"ricoh","aficio","imagio","理光"},
                Home="https://www.ricoh.com.cn/support/", Domain="ricoh.com.cn" },

            new BrandInfo { Name="京瓷 KYOCERA", En="KYOCERA",
                Keys=new[]{"kyocera","ecosys","taskalfa","fs-"},
                Strip=new[]{"kyocera","document","solutions"},
                Home="https://www.kyoceradocumentsolutions.com.cn/support/", Domain="kyoceradocumentsolutions.com.cn" },

            new BrandInfo { Name="施乐 Xerox", En="Xerox",
                Keys=new[]{"xerox","versalink","workcentre","phaser","altalink"},
                Strip=new[]{"xerox"},
                Home="https://www.support.xerox.com/", Domain="support.xerox.com" },

            new BrandInfo { Name="利盟 Lexmark", En="Lexmark",
                Keys=new[]{"lexmark","optra"},
                Strip=new[]{"lexmark"},
                Home="https://support.lexmark.com/", Domain="support.lexmark.com" },

            new BrandInfo { Name="三星 Samsung", En="Samsung",
                Keys=new[]{"samsung","xpress","proxpress","multixpress","scx-","clx-","ml-"},
                Strip=new[]{"samsung"},
                Home="https://www.samsung.com/cn/support/", Domain="samsung.com" },

            new BrandInfo { Name="夏普 SHARP", En="SHARP",
                Keys=new[]{"sharp","mx-","ar-","bp-"},
                Strip=new[]{"sharp"},
                Home="https://www.sharp.cn/support/", Domain="sharp.cn" },

            new BrandInfo { Name="东芝 TOSHIBA", En="TOSHIBA",
                Keys=new[]{"toshiba","e-studio","estudio","topaccess"},
                Strip=new[]{"toshiba","tec"},
                Home="https://www.toshiba-tec.com.cn/", Domain="toshiba-tec.com.cn" },

            new BrandInfo { Name="奔图 Pantum", En="Pantum",
                Keys=new[]{"pantum","奔图"},
                Strip=new[]{"pantum","奔图"},
                Home="https://www.pantum.cn/support/download/", Domain="pantum.cn" },

            new BrandInfo { Name="联想 Lenovo", En="Lenovo",
                Keys=new[]{"lenovo"},
                Strip=new[]{"lenovo"},
                Home="https://support.lenovo.com.cn/", Domain="support.lenovo.com.cn" },

            new BrandInfo { Name="方正 Founder", En="Founder",
                Keys=new[]{"founder","方正"},
                Strip=new[]{"founder","方正"},
                Home="http://www.founder.com.cn/", Domain="founder.com.cn" },

            new BrandInfo { Name="OKI", En="OKI",
                Keys=new[]{"oki","okidata"},
                Strip=new[]{"oki","okidata"},
                Home="https://www.okidata.com.cn/", Domain="okidata.com.cn" },

            new BrandInfo { Name="得力 Deli", En="Deli",
                Keys=new[]{"deli","得力"},
                Strip=new[]{"deli","得力"},
                Home="https://www.deli.com.cn/", Domain="deli.com.cn" },

            new BrandInfo { Name="震旦 Aurora", En="Aurora",
                Keys=new[]{"aurora","震旦"},
                Strip=new[]{"aurora","震旦"},
                Home="https://www.aurora.com.cn/", Domain="aurora.com.cn" }
        };

        public static BrandInfo Match(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string low = text.ToLowerInvariant();
            BrandInfo best = null;
            int bestLen = 0;
            foreach (BrandInfo b in All)
            {
                foreach (string k in b.Keys)
                {
                    if (!ContainsWord(low, k.ToLowerInvariant())) continue;
                    if (k.Length > bestLen) { bestLen = k.Length; best = b; }
                }
            }
            return best;
        }

        /// <summary>按英文名取品牌（用于 sysObjectID 的厂商编号映射）</summary>
        public static BrandInfo ByEn(string en)
        {
            foreach (BrandInfo b in All)
                if (b.En == en) return b;
            return null;
        }

        private static bool ContainsWord(string lowText, string kw)
        {
            if (kw.Length == 0) return false;
            bool shortWord = kw.Length <= 4 && Regex.IsMatch(kw, "^[a-z]+$");
            if (!shortWord) return lowText.Contains(kw);
            // 短词要求前后不是字母，避免 "hp" 命中别的词
            return Regex.IsMatch(lowText, "(?<![a-z])" + Regex.Escape(kw) + "(?![a-z])");
        }
    }

    // ============================ 型号解析 ============================

    public static class ModelParser
    {
        private static readonly string[] Noise = new string[]
        {
            "printer", "printers", "multifunction", "multi-function", "mfp", "copier",
            "series", "network", "ethernet", "embedded", "web", "server", "rom",
            "none", "eeprom", "ver", "version", "jetdirect", "built-in", "builtin",
            "laser", "inkjet", "color", "colour", "mono", "duplex", "scanner", "fax",
            // 网页标题 / 页面文字里常跟着的界面词（如 "Canon iR-ADV C5535 III - Remote UI"）
            "remote", "ui", "home", "page", "top", "status", "information", "info",
            "guide", "support", "download", "downloads", "driver", "drivers", "manual",
            "manuals", "help", "online", "portal", "login", "admin", "settings", "device",
            "inc", "corp", "ltd", "co", "model", "name", "details", "overview", "copy", "scan", "print",
            // 理光 Web Image Monitor 界面词（如 "RICOH MP C3004 - Web Image Monitor"）
            "webimage", "image", "monitor",
            // 各品牌网页管理界面名：理光 Web Image Monitor / 东芝 TopAccess / 施乐 CentreWare / 京瓷 Command Center / 惠普 Web Jetadmin
            "topaccess", "centreware", "jetadmin", "command", "center", "services", "service", "internet", "webscan"
        };

        /// <summary>从 SNMP 原始描述里解析品牌与型号；解析不出返回空型号</summary>
        public static void Parse(string raw, out BrandInfo brand, out string model)
        {
            brand = null;
            model = "";
            if (string.IsNullOrEmpty(raw)) return;

            string s = raw.Trim();
            s = Regex.Replace(s, @"\s+", " ");
            // 佳能机型常带孤立的 "/P"（打印机型）之类后缀，去掉它，避免型号变成 "iR-ADV C5535 III P"
            s = Regex.Replace(s, @"\s*/\s*P(?![A-Za-z0-9])", " ");
            // 明显是网卡/固件描述，不是机型：直接不认作型号，由上层按「未知型号」处理
            if (Regex.IsMatch(s, "(?i)jetdirect|eeprom|ethernet multi|built-in|firmware|hp ethernet"))
            {
                brand = BrandDb.Match(s);
                model = "";
                return;
            }

            brand = BrandDb.Match(s);
            string work = s;

            // 去掉厂商词
            if (brand != null)
            {
                foreach (string w in brand.Strip)
                {
                    if (w.Length == 0) continue;
                    work = Regex.Replace(work, "(?i)(?<![a-z])" + Regex.Escape(w) + "(?![a-z])", " ");
                }
            }

            // 统一分隔符
            work = Regex.Replace(work, "[,;:_/\\\\|]+", " ");
            work = work.Replace("(", " ").Replace(")", " ").Replace("[", " ").Replace("]", " ");

            // 去掉通用噪声词（前后不能紧贴字母或数字，避免把 "FS-1025MFP" 这类型号后缀里的 MFP 误删）
            foreach (string n in Noise)
            {
                work = Regex.Replace(work, "(?i)(?<![a-z0-9])" + Regex.Escape(n) + "(?![a-z0-9])", " ");
            }

            work = Regex.Replace(work, @"\s+", " ").Trim(' ', '-', '.', '*');

            // 只留“看起来像型号”的部分：优先含数字的连续片段
            if (work.Length > 60) work = work.Substring(0, 60).Trim();

            if (Regex.IsMatch(work, @"\d") && work.Length >= 2)
                model = work;
            else if (work.Length >= 2 && brand != null && work.Length <= 30)
                model = work;
            else
                model = "";
        }
    }

    // ============================ 网络扫描 ============================

    public static class NetScan
    {
        public static List<string> GetScanHosts(out string segmentText)
        {
            var segments = new List<string>();
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                try
                {
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("127.") || ip.StartsWith("169.254.")) continue;
                        string seg = ip.Substring(0, ip.LastIndexOf('.'));
                        if (!segments.Contains(seg)) segments.Add(seg);
                    }
                }
                catch { }
            }

            var hosts = new List<string>();
            foreach (string seg in segments)
                for (int i = 1; i <= 254; i++)
                    hosts.Add(seg + "." + i);

            var sb = new List<string>();
            foreach (string seg in segments) sb.Add(seg + ".0/24");
            segmentText = sb.Count == 0 ? "未发现可用网段" : string.Join("  ", sb.ToArray());
            return hosts;
        }

        /// <summary>把一段文字解析成 1~4 段写法（192 / 192.168 / 192.168.1 / 192.168.1.20）的地址，缺的段补 0</summary>
        private static bool TryIpFlex(string text, out uint ip)
        {
            ip = 0;
            string t = text == null ? "" : text.Trim();
            while (t.Length > 0 && t.EndsWith(".")) t = t.Substring(0, t.Length - 1);
            string[] a = t.Split('.');
            if (a.Length < 1 || a.Length > 4) return false;
            uint v = 0;
            for (int i = 0; i < 4; i++)
            {
                int n = 0;
                if (i < a.Length)
                {
                    if (a[i].Length == 0 || !int.TryParse(a[i], out n)) return false;
                    if (n < 0 || n > 255) return false;
                }
                v = (v << 8) | (uint)n;
            }
            ip = v;
            return true;
        }

        /// <summary>必须是完整的四段地址</summary>
        private static bool TryIpExact(string text, out uint ip)
        {
            ip = 0;
            string t = text == null ? "" : text.Trim();
            string[] a = t.Split('.');
            if (a.Length != 4) return false;
            uint v = 0;
            for (int i = 0; i < 4; i++)
            {
                int n;
                if (a[i].Length == 0 || !int.TryParse(a[i], out n)) return false;
                if (n < 0 || n > 255) return false;
                v = (v << 8) | (uint)n;
            }
            ip = v;
            return true;
        }

        private static string IpText(uint v)
        {
            return ((v >> 24) & 0xFF).ToString() + "." + ((v >> 16) & 0xFF).ToString() + "." +
                   ((v >> 8) & 0xFF).ToString() + "." + (v & 0xFF).ToString();
        }

        private static void AddOne(List<string> hosts, uint v)
        {
            string ip = IpText(v);
            if (!hosts.Contains(ip)) hosts.Add(ip);
        }

        /// <summary>把 from~to 全部加进去；超过 1024 个地址视为范围过大</summary>
        private static bool AddHosts(List<string> hosts, uint from, uint to, out string err)
        {
            err = "";
            if (to < from) return true;
            long need = (long)to - (long)from + 1;
            if (need > 1024 || hosts.Count + need > 1024)
            {
                err = "扫描范围太大，单次最多 1024 个地址，请缩小范围（例如 192.168.1.0/24）";
                return false;
            }
            for (uint v = from; v <= to; v++)
            {
                AddOne(hosts, v);
                if (v == uint.MaxValue) break;
            }
            return true;
        }

        /// <summary>
        /// 解析用户在「扫描网段」框里填的范围。返回 null 表示按本机网卡自动探测（空串或非法输入）。
        /// 支持：192.168.1 / 192.168.1. / 192.168.1.0/24（掩码 8~30）/ 192.168.1.1-192.168.1.60，
        /// 以及用逗号或空格分隔的多个条目。程序自己写回过的“192.168.1.0/24    (共 254 个地址)”也能认。
        /// </summary>
        public static List<string> ParseHosts(string text, out string err)
        {
            err = "";
            if (text == null) return null;
            string s = text.Trim();
            if (s.Length == 0) return null;

            // 去掉程序自己追加的“(共 N 个地址)”备注
            int bk = s.IndexOf('(');
            if (bk < 0) bk = s.IndexOf('（');
            if (bk >= 0) s = s.Substring(0, bk).Trim();
            if (s.Length == 0) return null;

            List<string> hosts = new List<string>();
            string[] parts = Regex.Split(s, "[,;\uff0c\uff1b\\s]+");
            foreach (string raw in parts)
            {
                if (raw == null) continue;
                string item = raw.Trim();
                // “192.168.1.” 这种末尾带点的写法，按网段处理
                while (item.Length > 1 && item.EndsWith(".")) item = item.Substring(0, item.Length - 1);
                if (item.Length == 0) continue;

                int slash = item.IndexOf('/');
                int dash = item.IndexOf('-');
                uint a, b;

                if (slash >= 0)
                {
                    // CIDR：192.168.1.0/24
                    string head = item.Substring(0, slash).Trim();
                    string tail = item.Substring(slash + 1).Trim();
                    int mask;
                    if (!int.TryParse(tail, out mask) || mask < 8 || mask > 30)
                    {
                        err = "掩码只能写 8~30，例如 192.168.1.0/24";
                        return null;
                    }
                    if (!TryIpFlex(head, out a))
                    {
                        err = "网段写法看不懂：" + item;
                        return null;
                    }
                    uint size = (uint)1 << (32 - mask);
                    uint net = a & ~(size - 1);
                    if (!AddHosts(hosts, net + 1, net + size - 2, out err)) return null;
                    continue;
                }

                if (dash > 0)
                {
                    // 区间：192.168.1.1-192.168.1.60 或 192.168.1.1-60
                    string left = item.Substring(0, dash).Trim();
                    string right = item.Substring(dash + 1).Trim();
                    if (!TryIpExact(left, out a))
                    {
                        err = "区间起点要写完整地址，例如 192.168.1.1-192.168.1.60";
                        return null;
                    }
                    if (!TryIpExact(right, out b))
                    {
                        int n;
                        if (!int.TryParse(right, out n) || n < 0 || n > 255)
                        {
                            err = "区间终点要写完整地址或最后一段数字，例如 192.168.1.60 或 60";
                            return null;
                        }
                        b = (a & 0xFFFFFF00) | (uint)n;
                    }
                    if (b < a)
                    {
                        err = "区间终点比起点还小：" + item;
                        return null;
                    }
                    if (!AddHosts(hosts, a, b, out err)) return null;
                    continue;
                }

                int dots = item.Split('.').Length - 1;
                if (!TryIpFlex(item, out a) || dots < 1)
                {
                    err = "网段写法看不懂：" + item +
                          "，支持 192.168.1、192.168.1.0/24、192.168.1.1-192.168.1.60";
                    return null;
                }
                if (dots == 3)
                {
                    // 单个 IP
                    AddOne(hosts, a);
                    continue;
                }
                if (dots == 2)
                {
                    // 三段：当作一个 /24 网段，扫 .1-.254
                    uint net = a & 0xFFFFFF00;
                    if (!AddHosts(hosts, net + 1, net + 254, out err)) return null;
                    continue;
                }
                // 两段：/16 网段，通常会因为范围过大而报错
                uint net16 = a & 0xFFFF0000;
                if (!AddHosts(hosts, net16 + 1, net16 + 0xFFFE, out err)) return null;
            }

            if (hosts.Count == 0) return null;
            return hosts;
        }

        public static bool TcpOpen(string ip, int port, int timeoutMs)
        {
            Socket sock = null;
            try
            {
                sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                IAsyncResult ar = sock.BeginConnect(new IPEndPoint(IPAddress.Parse(ip), port), null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false)) return false;
                sock.EndConnect(ar);
                return true;
            }
            catch { return false; }
            finally { if (sock != null) { try { sock.Close(); } catch { } } }
        }

        /// <summary>同一台机器的多个端口并行探测，共享一个超时预算，比串行快 3 倍</summary>
        public static List<int> ProbePorts(string ip, int[] ports, int timeoutMs)
        {
            List<int> open = new List<int>();
            IPAddress addr;
            if (!IPAddress.TryParse(ip, out addr)) return open;

            Socket[] socks = new Socket[ports.Length];
            IAsyncResult[] ars = new IAsyncResult[ports.Length];
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();

            for (int i = 0; i < ports.Length; i++)
            {
                try
                {
                    socks[i] = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    ars[i] = socks[i].BeginConnect(new IPEndPoint(addr, ports[i]), null, null);
                }
                catch { socks[i] = null; ars[i] = null; }
            }

            for (int i = 0; i < ports.Length; i++)
            {
                if (ars[i] == null) continue;
                int remain = timeoutMs - (int)sw.ElapsedMilliseconds;
                if (remain < 0) remain = 0;
                try
                {
                    if (ars[i].AsyncWaitHandle.WaitOne(remain, false))
                    {
                        socks[i].EndConnect(ars[i]);
                        open.Add(ports[i]);
                    }
                }
                catch { }
                finally { try { if (socks[i] != null) socks[i].Close(); } catch { } }
            }
            return open;
        }

        /// <summary>反向解析主机名，失败或超时返回空串</summary>
        public static string ReverseDns(string ip, int timeoutMs)
        {
            try
            {
                IPAddress addr = IPAddress.Parse(ip);
                IAsyncResult ar = Dns.BeginGetHostEntry(addr, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false)) return "";
                IPHostEntry he = Dns.EndGetHostEntry(ar);
                if (he == null || string.IsNullOrEmpty(he.HostName)) return "";
                string name = he.HostName.Trim();
                if (name.Length == 0 || name == ip) return "";
                return name;
            }
            catch { return ""; }
        }
    }

    // ============================ SNMP ============================

    public static class Snmp
    {
        // 型号识别候选 OID（按优先级）
        public const string OidModelDesc = "1.3.6.1.2.1.25.3.2.1.3.1";   // hrDeviceDescr
        public const string OidSysDescr = "1.3.6.1.2.1.1.1.0";            // sysDescr
        public const string OidPrtName = "1.3.6.1.2.1.43.5.1.1.16.1";     // prtGeneralPrinterName
        public const string OidSysName = "1.3.6.1.2.1.1.5.0";             // sysName
        public const string OidSysObjectId = "1.3.6.1.2.1.1.2.0";         // sysObjectID（厂商编号，用于兜底认品牌）

        /// <summary>查询一个 OID：先发 SNMPv2c，设备没回应再发 SNMPv1（部分老机型只认 v1）。
        /// 返回 null = 没有任何回应；返回 "" = 设备有回应但没有这个值（noSuchObject / 错误码）；
        /// 其余为值文本（OID 类型返回点分文本）。</summary>
        public static string Get(string ip, string oid, int timeoutMs)
        {
            string r = Exchange(ip, oid, timeoutMs, 1);
            if (r != null) return r;
            return Exchange(ip, oid, timeoutMs, 0);
        }

        private static string Exchange(string ip, string oid, int timeoutMs, int version)
        {
            try
            {
                byte[] msg = BuildRequest(oid, version);
                using (UdpClient udp = new UdpClient())
                {
                    IPEndPoint ep = new IPEndPoint(IPAddress.Parse(ip), 161);
                    udp.Send(msg, msg.Length, ep);
                    IAsyncResult ar = udp.BeginReceive(null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs, false)) return null;
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] resp = udp.EndReceive(ar, ref remote);
                    return ParseResponse(resp);
                }
            }
            catch { return null; }
        }

        private static byte[] BuildRequest(string oid, int version)
        {
            byte[] oidTlv = Tlv(0x06, EncodeOid(oid));
            byte[] nullTlv = new byte[] { 0x05, 0x00 };
            byte[] varbind = Tlv(0x30, Concat(oidTlv, nullTlv));
            byte[] varbindList = Tlv(0x30, varbind);
            int reqId = (Environment.TickCount & 0x7FFF) + 1;

            byte[] pduBody = Concat(
                Tlv(0x02, IntBytes(reqId)),
                Tlv(0x02, IntBytes(0)),
                Tlv(0x02, IntBytes(0)),
                varbindList);
            byte[] pdu = Tlv(0xA0, pduBody);
            byte[] body = Concat(
                Tlv(0x02, IntBytes(version)),                            // 0 = SNMPv1，1 = SNMPv2c
                Tlv(0x04, Encoding.ASCII.GetBytes("public")),
                pdu);
            return Tlv(0x30, body);
        }

        private static string ParseResponse(byte[] buf)
        {
            try
            {
                int pos = 0;
                byte tag;
                byte[] outer = ReadTlv(buf, ref pos, out tag);      // 整个报文
                int p = 0;
                ReadTlv(outer, ref p, out tag);                      // version
                ReadTlv(outer, ref p, out tag);                      // community
                byte[] pdu = ReadTlv(outer, ref p, out tag);          // 0xA2 GetResponse

                int q = 0;
                ReadTlv(pdu, ref q, out tag);                        // request-id
                byte[] errStatus = ReadTlv(pdu, ref q, out tag);
                ReadTlv(pdu, ref q, out tag);                        // error-index
                byte[] vbList = ReadTlv(pdu, ref q, out tag);

                int r = 0;
                byte[] vb = ReadTlv(vbList, ref r, out tag);
                int s = 0;
                ReadTlv(vb, ref s, out tag);                         // oid
                byte valueTag;
                byte[] value = ReadTlv(vb, ref s, out valueTag);

                // 设备有回应但带错误码（例如 v1 的 noSuchName）：算“活着，但没这个值”，不能当成超时
                if (errStatus.Length > 0 && errStatus[errStatus.Length - 1] != 0) return "";
                if (valueTag == 0x80 || valueTag == 0x81 || valueTag == 0x82 || valueTag == 0x05) return "";  // noSuchObject / noSuchInstance / endOfMibView / NULL
                if (valueTag == 0x04) return DecodeText(value);
                if (valueTag == 0x02) return Convert.ToInt64(ToLong(value)).ToString();
                if (valueTag == 0x06) return DecodeOid(value);
                if (value.Length > 0 && value[0] >= 32) return DecodeText(value);
                return "";
            }
            catch { return ""; }
        }

        /// <summary>把 OID 原始字节解成点分文本（用于 sysObjectID）</summary>
        private static string DecodeOid(byte[] b)
        {
            if (b == null || b.Length < 2) return "";
            StringBuilder sb = new StringBuilder();
            sb.Append((int)(b[0] / 40)).Append('.').Append((int)(b[0] % 40));
            long v = 0;
            for (int i = 1; i < b.Length; i++)
            {
                v = (v << 7) | (uint)(b[i] & 0x7F);
                if ((b[i] & 0x80) == 0) { sb.Append('.').Append(v); v = 0; }
            }
            return sb.ToString();
        }

        /// <summary>按 sysObjectID 的厂商编号（1.3.6.1.4.1.X）判定品牌：描述里没写品牌时的兜底</summary>
        public static BrandInfo BrandFromObjectId(string oid)
        {
            if (string.IsNullOrEmpty(oid)) return null;
            string[] p = oid.Trim().Split('.');
            if (p.Length < 7) return null;
            if (p[0] != "1" || p[1] != "3" || p[2] != "6" || p[3] != "1" || p[4] != "4" || p[5] != "1") return null;
            int pen;
            if (!int.TryParse(p[6], out pen)) return null;
            switch (pen)
            {
                case 11: return BrandDb.ByEn("HP");
                case 200: return BrandDb.ByEn("OKI");
                case 236: return BrandDb.ByEn("Samsung");
                case 238: return BrandDb.ByEn("SHARP");
                case 253: return BrandDb.ByEn("Xerox");
                case 367: return BrandDb.ByEn("RICOH");
                case 641: return BrandDb.ByEn("Lexmark");
                case 1129: return BrandDb.ByEn("TOSHIBA");   // Toshiba TEC（e-STUDIO 等）
                case 1248: return BrandDb.ByEn("EPSON");
                case 1347: return BrandDb.ByEn("KYOCERA");
                case 1602: return BrandDb.ByEn("Canon");
                case 1832: return BrandDb.ByEn("KONICA MINOLTA");
                case 2435: return BrandDb.ByEn("Brother");
                case 5358: return BrandDb.ByEn("FUJIFILM");
            }
            return null;
        }

        private static long ToLong(byte[] b)
        {
            long v = 0;
            foreach (byte x in b) v = (v << 8) | x;
            return v;
        }

        private static string DecodeText(byte[] b)
        {
            if (b == null || b.Length == 0) return "";

            // 先按严格 UTF-8 解码：不少机器的中文型号就是 UTF-8，按单字节过滤会把汉字全丢掉
            try
            {
                string u = new UTF8Encoding(false, true).GetString(b);
                u = Regex.Replace(u, "[\u0000-\u001F\u007F]", " ");
                u = Regex.Replace(u, "[ \t]+", " ").Trim().Trim('\uFEFF');
                if (u.Length > 0) return u;
            }
            catch { }

            // 回退：当作 Latin-1 单字节文本，只留可打印字符
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b)
            {
                if (x >= 0x20 && x <= 0x7E) sb.Append((char)x);
                else if (x >= 0xA0) sb.Append((char)x);
                else sb.Append(' ');
            }
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        private static byte[] Tlv(byte tag, byte[] value)
        {
            MemoryStream ms = new MemoryStream();
            ms.WriteByte(tag);
            int len = value.Length;
            if (len < 0x80) ms.WriteByte((byte)len);
            else if (len <= 0xFF) { ms.WriteByte(0x81); ms.WriteByte((byte)len); }
            else { ms.WriteByte(0x82); ms.WriteByte((byte)(len >> 8)); ms.WriteByte((byte)(len & 0xFF)); }
            ms.Write(value, 0, value.Length);
            return ms.ToArray();
        }

        private static byte[] ReadTlv(byte[] buf, ref int pos, out byte tag)
        {
            tag = buf[pos++];
            int len = buf[pos++];
            if ((len & 0x80) != 0)
            {
                int n = len & 0x7F;
                len = 0;
                for (int i = 0; i < n; i++) len = (len << 8) | buf[pos++];
            }
            byte[] val = new byte[len];
            Array.Copy(buf, pos, val, 0, len);
            pos += len;
            return val;
        }

        private static byte[] IntBytes(int v)
        {
            if (v == 0) return new byte[] { 0 };
            List<byte> list = new List<byte>();
            int x = v;
            while (x > 0) { list.Insert(0, (byte)(x & 0xFF)); x >>= 8; }
            if ((list[0] & 0x80) != 0) list.Insert(0, 0);
            return list.ToArray();
        }

        private static byte[] EncodeOid(string oid)
        {
            string[] parts = oid.Split('.');
            List<byte> list = new List<byte>();
            list.Add((byte)(int.Parse(parts[0]) * 40 + int.Parse(parts[1])));
            for (int i = 2; i < parts.Length; i++)
            {
                long v = long.Parse(parts[i]);
                List<byte> tmp = new List<byte>();
                tmp.Add((byte)(v & 0x7F));
                v >>= 7;
                while (v > 0) { tmp.Insert(0, (byte)((v & 0x7F) | 0x80)); v >>= 7; }
                list.AddRange(tmp);
            }
            return list.ToArray();
        }

        private static byte[] Concat(params byte[][] parts)
        {
            int total = 0;
            foreach (byte[] p in parts) total += p.Length;
            byte[] r = new byte[total];
            int off = 0;
            foreach (byte[] p in parts)
            {
                Array.Copy(p, 0, r, off, p.Length);
                off += p.Length;
            }
            return r;
        }
    }

    // ============================ 辅助识别：IPP / HTTP / NetBIOS ============================

    /// <summary>IPP Get-Printer-Attributes（631 端口）。不少复印机把 SNMP 关了或改了团体名，
    /// 但 IPP / AirPrint 还开着，里面的 printer-make-and-model 就是完整机型名（如 "Canon iR-ADV C5535 III"）。</summary>
    public static class IppProbe
    {
        public static List<string> Query(string ip, int port, int timeoutMs)
        {
            string[] paths = new string[] { "/ipp/print", "/ipp", "/" };
            foreach (string path in paths)
            {
                List<string> hard = new List<string>();
                List<string> soft = new List<string>();
                QueryPath(ip, port, path, timeoutMs, hard, soft);
                // printer-make-and-model 这类“厂商机型”属性优先；没有时再退而用管理员起的队列名/位置名
                if (hard.Count > 0) return hard;
                if (soft.Count > 0) return soft;
            }
            return new List<string>();
        }

        private static void QueryPath(string ip, int port, string path, int timeoutMs, List<string> hard, List<string> soft)
        {
            try
            {
                string url = "http://" + ip + ":" + port + path;
                byte[] body = BuildRequest(url);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/ipp";
                req.Accept = "application/ipp";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.KeepAlive = false;
                req.Proxy = null;
                try { req.ServicePoint.Expect100Continue = false; } catch { }
                req.ContentLength = body.Length;
                using (Stream rs = req.GetRequestStream()) rs.Write(body, 0, body.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    byte[] buf = new byte[65536];
                    int total = 0, n;
                    while (total < buf.Length)
                    {
                        n = s.Read(buf, total, buf.Length - total);
                        if (n <= 0) break;
                        total += n;
                    }
                    if (total > 8) Parse(buf, total, hard, soft);
                }
            }
            catch { }
        }

        private static byte[] BuildRequest(string uri)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                ms.WriteByte(0x02); ms.WriteByte(0x00);                                        // IPP/2.0
                ms.WriteByte(0x00); ms.WriteByte(0x0B);                                        // Get-Printer-Attributes
                ms.WriteByte(0x00); ms.WriteByte(0x00); ms.WriteByte(0x00); ms.WriteByte(0x01); // request-id = 1
                ms.WriteByte(0x01);                                                            // operation-attributes-tag
                WriteAttr(ms, 0x47, "attributes-charset", "utf-8");
                WriteAttr(ms, 0x48, "attributes-natural-language", "en");
                WriteAttr(ms, 0x45, "printer-uri", uri);
                ms.WriteByte(0x03);                                                            // end-of-attributes-tag
                return ms.ToArray();
            }
        }

        private static void WriteAttr(MemoryStream ms, byte tag, string name, string val)
        {
            byte[] nb = Encoding.ASCII.GetBytes(name);
            byte[] vb = Encoding.UTF8.GetBytes(val);
            ms.WriteByte(tag);
            ms.WriteByte((byte)(nb.Length >> 8)); ms.WriteByte((byte)(nb.Length & 0xFF));
            ms.Write(nb, 0, nb.Length);
            ms.WriteByte((byte)(vb.Length >> 8)); ms.WriteByte((byte)(vb.Length & 0xFF));
            ms.Write(vb, 0, vb.Length);
        }

        private static void Parse(byte[] buf, int len, List<string> hard, List<string> soft)
        {
            if (len < 10) return;
            string[] hardNames = new string[] { "printer-make-and-model", "printer-model", "model", "product" };
            string[] softNames = new string[] { "printer-info", "printer-name", "printer-dns-sd-name" };
            int pos = 8;   // 跳过 version(2) + status(2) + request-id(4)
            while (pos < len)
            {
                byte tag = buf[pos++];
                if (tag == 0x03) break;
                if (tag <= 0x0F) continue;                       // 分组分隔符
                if (pos + 2 > len) break;
                int nameLen = (buf[pos] << 8) | buf[pos + 1]; pos += 2;
                if (nameLen <= 0 || pos + nameLen + 2 > len) break;
                string name = Encoding.ASCII.GetString(buf, pos, nameLen).ToLowerInvariant(); pos += nameLen;
                int valLen = (buf[pos] << 8) | buf[pos + 1]; pos += 2;
                if (pos + valLen > len) break;
                if (valLen > 0 && valLen < 256)
                {
                    string v = Encoding.UTF8.GetString(buf, pos, valLen).Trim();
                    if (v.Length > 0)
                    {
                        if (Array.IndexOf(hardNames, name) >= 0) hard.Add(v);
                        else if (Array.IndexOf(softNames, name) >= 0) soft.Add(v);
                    }
                }
                pos += valLen;
            }
        }
    }

    /// <summary>抓打印机网页（Remote UI）的标题和正文：很多机器的网页标题里就写着完整机型</summary>
    public static class HttpProbe
    {
        static HttpProbe()
        {
            try
            {
                // 有些机器会把 http 跳到 https 并带自签名证书；本程序只读取页面文字，这里放行证书校验
                System.Net.ServicePointManager.ServerCertificateValidationCallback = delegate { return true; };
            }
            catch { }
        }

        public static string Fetch(string ip, int port, int timeoutMs)
        {
            try
            {
                string url = "http://" + ip + (port == 80 ? "" : ":" + port) + "/";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.AllowAutoRedirect = true;
                req.MaximumAutomaticRedirections = 3;
                req.KeepAlive = false;
                req.Proxy = null;
                req.UserAgent = "Mozilla/5.0";
                req.Accept = "text/html,*/*";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                {
                    byte[] buf = new byte[65536];
                    int total = 0, n;
                    while (total < buf.Length)
                    {
                        n = s.Read(buf, total, buf.Length - total);
                        if (n <= 0) break;
                        total += n;
                    }
                    if (total == 0) return "";
                    Encoding enc = null;
                    try
                    {
                        string cs = resp.CharacterSet;
                        if (!string.IsNullOrEmpty(cs)) enc = Encoding.GetEncoding(cs.Trim().Trim('"'));
                    }
                    catch { }
                    if (enc == null)
                    {
                        string head = Encoding.ASCII.GetString(buf, 0, Math.Min(total, 2048));
                        Match cm = Regex.Match(head, "(?i)charset\\s*=\\s*[\"']?([A-Za-z0-9_\\-]+)");
                        if (cm.Success) { try { enc = Encoding.GetEncoding(cm.Groups[1].Value); } catch { } }
                    }
                    if (enc == null) enc = new UTF8Encoding(false, false);
                    return enc.GetString(buf, 0, total);
                }
            }
            catch { return ""; }
        }
    }

    /// <summary>NetBIOS 名字查询（UDP 137）：反向 DNS 拿不到主机名时兜底，不少复印机的 NetBIOS 名就带着型号</summary>
    public static class NbnsProbe
    {
        public static string GetName(string ip, int timeoutMs)
        {
            try
            {
                byte[] pkt = new byte[50];
                pkt[0] = (byte)(Environment.TickCount & 0xFF); pkt[1] = 0x42;
                pkt[2] = 0x00; pkt[3] = 0x00;          // flags：标准查询
                pkt[4] = 0x00; pkt[5] = 0x01;          // QDCOUNT = 1
                pkt[12] = 0x20;                        // 名字长度 32（NetBIOS 名 "*" 的编码）
                for (int i = 0; i < 32; i++) pkt[13 + i] = (byte)(i == 0 ? 'C' : (i == 1 ? 'K' : 0x20));
                pkt[45] = 0x00;                        // 名字结束
                pkt[46] = 0x00; pkt[47] = 0x21;        // QTYPE = NBSTAT
                pkt[48] = 0x00; pkt[49] = 0x01;        // QCLASS = IN
                using (UdpClient udp = new UdpClient())
                {
                    udp.Send(pkt, pkt.Length, new IPEndPoint(IPAddress.Parse(ip), 137));
                    udp.Client.ReceiveTimeout = timeoutMs;
                    IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                    byte[] resp = udp.Receive(ref remote);
                    return ParseName(resp);
                }
            }
            catch { }
            return "";
        }

        /// <summary>解析 NBSTAT 应答包，取第一个工作站名/文件服务器名（后缀 0x00 或 0x20）</summary>
        public static string ParseName(byte[] resp)
        {
            try
            {
                if (resp == null || resp.Length < 16) return "";
                int pos = 12;
                while (pos < resp.Length && resp[pos] != 0 && (resp[pos] & 0xC0) != 0xC0) pos += resp[pos] + 1;
                if (pos < resp.Length && resp[pos] == 0) pos++;
                else if (pos < resp.Length && (resp[pos] & 0xC0) == 0xC0) pos += 2;
                pos += 4;                              // QTYPE + QCLASS
                if (pos + 12 > resp.Length) return "";
                if ((resp[pos] & 0xC0) == 0xC0) pos += 2;   // 回答名（压缩指针）
                else { while (pos < resp.Length && resp[pos] != 0) pos += resp[pos] + 1; pos += 1; }
                pos += 8;                              // TYPE(2) + CLASS(2) + TTL(4)
                if (pos + 2 > resp.Length) return "";
                int rdlen = (resp[pos] << 8) | resp[pos + 1]; pos += 2;
                if (rdlen < 19 || pos + rdlen > resp.Length) return "";
                int num = resp[pos]; pos++;
                for (int i = 0; i < num && pos + 18 <= resp.Length; i++, pos += 18)
                {
                    int suf = resp[pos + 15];
                    if (suf != 0x00 && suf != 0x20) continue;   // 只取工作站名 / 文件服务器名
                    string nm = Encoding.ASCII.GetString(resp, pos, 15).Trim('\0', ' ').Trim();
                    if (nm.Length > 0) return nm;
                }
            }
            catch { }
            return "";
        }
    }

    // ============================ 设备识别 ============================

    public static class DeviceProbe
    {
        private static readonly int[] Ports = new int[] { 9100, 631, 515 };

        public static PrinterEntry Probe(string ip)
        {
            List<int> open = NetScan.ProbePorts(ip, Ports, 400);
            if (open.Count == 0) return null;

            PrinterEntry e = new PrinterEntry();
            e.Ip = ip;
            e.Ports = open;

            // 先问型号描述：顺带判断这台设备 SNMP 通不通，避免对上万条无关地址空等
            string descr = Snmp.Get(ip, Snmp.OidModelDesc, 800);
            bool snmpAlive = descr != null;

            int best = -1;
            if (snmpAlive)
            {
                if (descr.Length > 0)
                {
                    ScoreCandidate(e, descr, "SNMP(" + Snmp.OidModelDesc + ")", ref best);
                }

                if (best < 70)
                {
                    string sysDescr = Snmp.Get(ip, Snmp.OidSysDescr, 700);
                    if (!string.IsNullOrEmpty(sysDescr)) ScoreCandidate(e, sysDescr, "SNMP(" + Snmp.OidSysDescr + ")", ref best);
                }
                if (best < 70)
                {
                    string prtName = Snmp.Get(ip, Snmp.OidPrtName, 700);
                    if (!string.IsNullOrEmpty(prtName)) ScoreCandidate(e, prtName, "SNMP(" + Snmp.OidPrtName + ")", ref best);
                }
                // 描述里没写出厂商时，按 sysObjectID 的厂商编号（1.3.6.1.4.1.X）补品牌
                if (e.Brand == null)
                {
                    string objId = Snmp.Get(ip, Snmp.OidSysObjectId, 600);
                    BrandInfo byObj = Snmp.BrandFromObjectId(objId);
                    if (byObj != null)
                    {
                        e.Brand = byObj;
                        if (e.RawInfo.Length == 0) e.RawInfo = "sysObjectID " + objId;
                    }
                }
            }

            // 主机名：SNMP 通就读 sysName，否则直接反向解析
            string sysName = null;
            if (snmpAlive) sysName = Snmp.Get(ip, Snmp.OidSysName, 600);
            if (string.IsNullOrEmpty(sysName) || sysName.Trim().Length == 0)
            {
                sysName = NetScan.ReverseDns(ip, 1500);
                if (sysName.Length > 0) e.HostSource = "反向解析";
            }
            e.Host = string.IsNullOrEmpty(sysName) ? "" : sysName.Trim();
            if (e.Host.Length > 0 && e.HostSource.Length == 0) e.HostSource = "SNMP";

            // SNMP 没拿到型号（没开 SNMP / 只认 v1 / 该 OID 不实现 / 返回里没带机型）时，
            // 再试 IPP（631）和网页标题：佳能等复印机 SNMP 常被关掉或改了团体名，但 IPP / Remote UI 还开着
            if (e.Model.Length == 0)
            {
                ProbeWeb(e, ref best);
            }

            // 还没拿到主机名或型号时：发一个 NetBIOS 名字查询兜底（不少复印机的 NetBIOS 名就带着型号，如 IRADV-C5535）
            string nbName = "";
            if (e.Host.Length == 0 || e.Model.Length == 0)
            {
                nbName = NbnsProbe.GetName(ip, 500);
                if (nbName.Length > 0 && e.Host.Length == 0) { e.Host = nbName; e.HostSource = "NetBIOS"; }
            }

            // 型号还空着：看看主机名 / NetBIOS 名里是不是就带着品牌和型号
            if (e.Model.Length == 0)
            {
                foreach (string hn in new string[] { e.Host, nbName })
                {
                    if (string.IsNullOrEmpty(hn)) continue;
                    BrandInfo hb; string hm;
                    ModelParser.Parse(hn, out hb, out hm);
                    if (hb != null && hm.Length > 0) { ScoreCandidate(e, hn, "主机名", ref best); break; }
                    if (e.Brand == null)
                    {
                        BrandInfo hb2 = BrandDb.Match(hn);
                        if (hb2 != null) e.Brand = hb2;
                    }
                }
            }

            if (e.Model.Length == 0)
            {
                e.Source = snmpAlive ? "SNMP 无型号" : "SNMP 无响应";
            }
            return e;
        }

        /// <summary>SNMP 没拿到型号时的后备识别：IPP（631）→ 网页标题 → 网页正文里的产品名</summary>
        private static void ProbeWeb(PrinterEntry e, ref int best)
        {
            if (e.Ports.Contains(631))
            {
                List<string> ipp = IppProbe.Query(e.Ip, 631, 1200);
                foreach (string v in ipp)
                {
                    ScoreCandidate(e, v, "IPP(631)", ref best);
                    if (e.Model.Length > 0) return;
                }
            }

            string html = HttpProbe.Fetch(e.Ip, 80, 1200);
            if (html.Length == 0) return;

            // 1) 网页标题：常见格式 "Canon iR-ADV C5535 III - Remote UI"
            Match tm = Regex.Match(html, "(?is)<title[^>]*>(.*?)</title>");
            string title = "";
            if (tm.Success)
            {
                title = WebUtility.HtmlDecode(tm.Groups[1].Value);
                ScoreText(e, title, "HTTP(网页标题)", ref best);
                // 标题里只有产品线（如 "imageRUNNER ADVANCE"）没有具体型号数字时，继续往下找正文
                if (e.Model.Length > 0 && Regex.IsMatch(e.Model, @"\d")) return;
            }

            // 2) 去掉脚本/样式/标签后的正文，找带品牌或产品线字样、且确实带型号数字的片段
            string text = Regex.Replace(html, "(?is)<script.*?</script>|<style.*?</style>", " ");
            text = Regex.Replace(text, "(?s)<[^>]*>", " ");
            text = WebUtility.HtmlDecode(text);
            text = Regex.Replace(text, "\\s+", " ");
            MatchCollection mc = Regex.Matches(text,
                "(?i)(?:Canon\\s+)?(?:iR[\\s-]?ADV(?:ANCE)?|imageRUNNER(?:\\s+ADVANCE)?|imageCLASS|i-SENSYS|MAXIFY|PIXMA|imagePROGRAF|SELPHY|LBP[0-9][A-Za-z0-9]{2,8}|MF[0-9]{3,4}[A-Za-z]{0,4}|iR[\\s-]?[0-9]{3,4}[A-Za-z0-9]{0,4})[\\s]*[A-Za-z0-9][A-Za-z0-9\\-/ ]{0,22}");
            int seen = 0;
            foreach (Match mm in mc)
            {
                BrandInfo mb; string mmModel;
                ModelParser.Parse(mm.Value, out mb, out mmModel);
                if (mmModel.Length > 0 && Regex.IsMatch(mmModel, @"\d"))
                {
                    ScoreCandidate(e, mm.Value, "HTTP(网页内容)", ref best);
                    if (e.Model.Length > 0 && Regex.IsMatch(e.Model, @"\d")) return;
                }
                if (++seen >= 8) break;
            }

            // 2b) 理光：正文里的 "RICOH IM C3000" / "MP C3004ex" / "Aficio MP C3003" / "Pro C5200s" 等
            if (!(e.Model.Length > 0 && Regex.IsMatch(e.Model, @"\d")))
            {
                MatchCollection rm = Regex.Matches(text,
                    "(?i)(?<![A-Za-z0-9])(?:RICOH\\s+)?(?:Aficio\\s+)?(?:IM\\s?C?\\d{3,4}[A-Za-z]{0,3}|MP\\s?C?\\d{3,4}[A-Za-z]{0,3}|SP\\s?C?\\d{3,4}[A-Za-z]{0,3}|Pro\\s?C?\\d{4}[A-Za-z]{0,3}|M\\s?C\\d{3}[A-Za-z]{0,3})(?![A-Za-z0-9])");
                int seenR = 0;
                foreach (Match mm in rm)
                {
                    BrandInfo mb; string mmModel;
                    ModelParser.Parse(mm.Value, out mb, out mmModel);
                    if (mmModel.Length > 0 && Regex.IsMatch(mmModel, @"\d"))
                    {
                        ScoreCandidate(e, mm.Value, "HTTP(网页内容)", ref best);
                        if (e.Model.Length > 0 && Regex.IsMatch(e.Model, @"\d")) return;
                    }
                    if (++seenR >= 8) break;
                }
            }

            // 2c) 其他品牌（惠普/爱普生/兄弟/京瓷/施乐/利盟/三星/夏普/东芝/奔图/联想/方正/OKI/得力/震旦/富士胶片/柯美…）：
            //     按品牌关键词定位，取关键词后紧邻的几个词逐个尝试解析，要求型号里既有字母又有数字
            if (!(e.Model.Length > 0 && Regex.IsMatch(e.Model, @"\d")))
            {
                ScanBodyByBrandKeywords(e, text, ref best);
                if (e.Model.Length > 0 && Regex.IsMatch(e.Model, @"\d")) return;
            }

            // 3) 至少从标题里认出品牌
            if (e.Brand == null && title.Length > 0)
            {
                BrandInfo b = BrandDb.Match(title);
                if (b != null) e.Brand = b;
            }
        }

        /// <summary>网页正文通用扫描：按每个品牌的关键词找到位置，取后面最多 5 个词逐词加长交给 ModelParser，要求型号同时含字母和数字</summary>
        private static void ScanBodyByBrandKeywords(PrinterEntry e, string text, ref int best)
        {
            if (string.IsNullOrEmpty(text)) return;
            string low = text.ToLowerInvariant();
            foreach (BrandInfo b in BrandDb.All)
            {
                foreach (string k in b.Keys)
                {
                    string kk = k.ToLowerInvariant().Trim();
                    if (kk.Length == 0) continue;
                    int from = 0;
                    int hits = 0;
                    while (hits < 3 && from < low.Length)
                    {
                        int idx = low.IndexOf(kk, from, StringComparison.Ordinal);
                        if (idx < 0) break;
                        from = idx + kk.Length;
                        // 短关键词要求前面不是字母数字，避免命中别的单词
                        if (kk.Length <= 3 && Regex.IsMatch(kk, "^[a-z]+$"))
                        {
                            if (idx > 0 && char.IsLetterOrDigit(low[idx - 1])) continue;
                            int af = idx + kk.Length;
                            if (af < low.Length && char.IsLetter(low[af])) continue;
                        }
                        hits++;
                        // 候选片段：从关键词起，只取 ASCII 字母/数字/连字符/空格等型号常用字符，最长 45 字符
                        int end = idx;
                        while (end < text.Length && end - idx < 45)
                        {
                            char ch = text[end];
                            if (ch < 128 && (char.IsLetterOrDigit(ch) || ch == ' ' || ch == '-' || ch == '/' || ch == '.' || ch == '+' || ch == '_')) end++;
                            else break;
                        }
                        string cand = text.Substring(idx, end - idx);
                        string[] toks = cand.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        int maxTry = Math.Min(toks.Length, 5);
                        for (int n = 1; n <= maxTry; n++)
                        {
                            string raw = string.Join(" ", toks, 0, n).Trim('-', '.', '/', '+', '_', ' ');
                            if (raw.Length < 3) continue;
                            BrandInfo pb; string pm;
                            ModelParser.Parse(raw, out pb, out pm);
                            if (pb != null && pm.Length >= 3 && pm.Length <= 30 && Regex.IsMatch(pm, @"\d") && Regex.IsMatch(pm, "[A-Za-z]"))
                            {
                                ScoreCandidate(e, raw, "HTTP(网页内容)", ref best);
                                if (e.Model.Length > 0 && Regex.IsMatch(e.Model, @"\d")) return;
                                break;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>把一段文字按 " - " / "|" 等分隔拆开逐段打分（标题常是 "机型 - 说明" 的形式）</summary>
        private static void ScoreText(PrinterEntry e, string text, string source, ref int best)
        {
            if (string.IsNullOrEmpty(text)) return;
            text = Regex.Replace(text, "\\s+", " ").Trim();
            if (text.Length == 0) return;
            string[] parts = Regex.Split(text, "\\s+[-\u2013\u2014|:\u00B7]\\s+|\\s*[|\u00B7]\\s*");
            if (parts.Length <= 1) { ScoreCandidate(e, text, source, ref best); return; }
            foreach (string p in parts)
            {
                string seg = p.Trim();
                if (seg.Length > 0) ScoreCandidate(e, seg, source, ref best);
            }
        }

        private static void ScoreCandidate(PrinterEntry e, string raw, string source, ref int best)
        {
            if (string.IsNullOrEmpty(raw)) return;
            BrandInfo b;
            string m;
            ModelParser.Parse(raw, out b, out m);

            int score = 0;
            if (b != null) score += 40;
            if (m.Length > 0 && Regex.IsMatch(m, @"\d")) score += 34;
            if (m.Length >= 2 && m.Length <= 40) score += 8;
            if (raw.Length < 90) score += 4;

            if (score > best)
            {
                best = score;
                if (b != null) e.Brand = b;            // 这次只解析出型号（如网页标题没写厂商）时保留已有品牌
                if (m.Length > 0)
                {
                    e.Model = m;
                    e.RawInfo = raw;
                    e.Source = source;
                }
                else if (e.RawInfo.Length == 0)
                {
                    e.RawInfo = raw;
                }
            }
            else if (b != null && e.Brand == null)
            {
                e.Brand = b;                           // 分数不高但能确定品牌，补上
            }
        }
    }

    // ============================ 扫描调度 ============================

    /// <summary>
    /// 自建线程池扫描。不用 Parallel.ForEach 是因为它依赖 ThreadPool，
    /// 而 ThreadPool 扩容速度约每秒 1~2 个线程，128 并发要等半分钟才涨到位，
    /// 这就是原来扫一个 /24 要 30 秒的原因。
    /// </summary>
    public static class Scanner
    {
        public static List<PrinterEntry> Scan(List<string> hosts, int workerCount,
            Action<PrinterEntry> onFound, Action<int, int> onProgress, Func<bool> cancelled)
        {
            List<PrinterEntry> results = new List<PrinterEntry>();
            ConcurrentQueue<string> queue = new ConcurrentQueue<string>();
            foreach (string h in hosts) queue.Enqueue(h);

            int total = hosts.Count;
            int done = 0;
            object gate = new object();
            List<Thread> threads = new List<Thread>();

            int n = Math.Min(workerCount, Math.Max(4, hosts.Count));
            for (int i = 0; i < n; i++)
            {
                Thread t = new Thread(delegate()
                {
                    string ip;
                    while (!cancelled() && queue.TryDequeue(out ip))
                    {
                        try
                        {
                            PrinterEntry e = DeviceProbe.Probe(ip);
                            if (e != null)
                            {
                                lock (gate) results.Add(e);
                                if (onFound != null) onFound(e);
                            }
                        }
                        catch { }

                        int d = Interlocked.Increment(ref done);
                        if (onProgress != null && (d % 5 == 0 || d == total)) onProgress(d, total);
                    }
                });
                t.IsBackground = true;
                t.Name = "PrinterScan" + i;
                t.Start();
                threads.Add(t);
            }

            foreach (Thread t in threads) t.Join();
            return results;
        }
    }

    // ============================ 驱动地址 ============================

    public static class DriverResolver
    {
        public static List<DriverLink> Resolve(BrandInfo brand, string model)
        {
            List<DriverLink> list = new List<DriverLink>();
            string m = (model == null ? "" : model).Trim();

            if (brand != null)
            {
                // 1) 厂商官方驱动入口
                list.Add(new DriverLink
                {
                    Title = brand.Name + " 官方驱动下载",
                    Url = brand.Home,
                    Note = "厂商驱动下载中心，进入后输入型号下载"
                });

                // 2) 厂商官网站内检索该型号
                if (m.Length > 0)
                {
                    list.Add(new DriverLink
                    {
                        Title = "在 " + brand.Domain + " 站内搜索 " + m,
                        Url = "https://cn.bing.com/search?q=" + Uri.EscapeDataString("site:" + brand.Domain + " " + m + " 驱动"),
                        Note = "限定厂商官网，快速定位该型号的驱动页面"
                    });
                }
            }

            // 3) 全网搜索该型号
            if (m.Length > 0)
            {
                list.Add(new DriverLink
                {
                    Title = "全网搜索 " + m + " 打印驱动",
                    Url = "https://cn.bing.com/search?q=" + Uri.EscapeDataString(m + " 打印机 驱动 下载"),
                    Note = brand == null ? "品牌未识别，直接按型号检索" : "厂商站内搜不到时的兜底"
                });
            }
            return list;
        }
    }

    // ============================ 界面样式 ============================

    internal static class Ui
    {
        // 浅色扁平配色：浅灰蓝底 + 白卡片 + 主蓝操作色 + 浅红危险色
        public static Color Bg { get { return Fusion.Pal.Bg; } }      // 页面底色 #EEF1F5
        public static Color Card { get { return Fusion.Pal.Card; } }    // 卡片
        public static Color Card2 { get { return Fusion.Pal.Card2; } }   // 输入框 / 表头
        public static Color Btn { get { return Fusion.Pal.Btn; } }     // 普通按钮
        public static Color Border { get { return Fusion.Pal.Line; } }  // 描边 #DBE1E9
        public static Color Text { get { return Fusion.Pal.Text; } }       // 主文字 #2A2F36
        public static Color SubText { get { return Fusion.Pal.Sub; } }// 次要文字 #6B7785
        public static Color Primary { get { return Fusion.Pal.Primary; } }  // #2B6BE4 主蓝
        public static Color Accent { get { return Fusion.Pal.Accent; } }   // #F08A3C 橙
        public static Color Ok { get { return Fusion.Pal.Ok; } }        // #2E9E5B 绿
        public static Color Lime { get { return Fusion.Pal.Lime; } }     // #5AA9F0 浅蓝
        public static Color Danger { get { return Fusion.Pal.Danger; } }    // #D84A4A 危险红
        public static Color DangerBg { get { return Fusion.Pal.DangerSoft; } }
        public static Color RowAlt { get { return Fusion.Pal.RowAlt; } }
        public static Color RowSel { get { return Fusion.Pal.RowSel; } }  // #E8F1FD 选中行
        public static Color Header { get { return Fusion.Pal.Header; } }
        public static Color Dark { get { return Fusion.Pal.Dark; } }    // 日志区底
        public static Color DarkText { get { return Fusion.Pal.DarkText; } }

        // ---------- 字体：统一用 Microsoft YaHei UI（Win8 及以上系统自带） ----------
        public const string UiFamily = "Microsoft YaHei UI";

        public static Font F(float size) { return new Font(UiFamily, size); }
        public static Font F(float size, FontStyle style) { return new Font(UiFamily, size, style); }

        public static System.Drawing.Drawing2D.GraphicsPath Round(Rectangle r, int radius)
        {
            // 融合改造：直角风格，所有半径归零
            System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
            p.AddRectangle(r);
            return p;
        }

        public static Color Mix(Color a, Color b, float k)
        {
            if (k < 0) k = 0;
            if (k > 1) k = 1;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * k),
                (int)(a.G + (b.G - a.G) * k),
                (int)(a.B + (b.B - a.B) * k));
        }

        /// <summary>打开 Windows“设置 → 蓝牙和其他设备 → 打印机和扫描仪”（ms-settings:printers）</summary>
        public static void OpenPrinterSettings()
        {
            try { System.Diagnostics.Process.Start("ms-settings:printers"); }
            catch { }
        }

        /// <summary>把窗口标题栏刷成深色（Win10 1809+ 有效，失败静默）</summary>
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string subApp, string subId);

        public static void DarkTitle(Form f, bool dark)
        {
            try
            {
                int v = 0;   // 融合改造：始终浅色标题栏
                if (DwmSetWindowAttribute(f.Handle, 20, ref v, 4) != 0)
                    DwmSetWindowAttribute(f.Handle, 19, ref v, 4);
                // 触发边框重绘，让标题栏立刻变色
                SetWindowPos(f.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0027);
            }
            catch { }
        }

        /// <summary>把控件内的滚动条刷成暗色（Win10 1809+）</summary>
        public static void DarkScroll(Control c)
        {
            if (c == null) return;
            try
            {
                IntPtr h = c.Handle;
                if (h == IntPtr.Zero) return;
                SetWindowTheme(h, "Explorer", null);
            }
            catch { }
        }

        /// <summary>浅色主题下用系统默认滚动条皮肤</summary>
        public static void LightScroll(Control c)
        {
            if (c == null) return;
            try
            {
                IntPtr h = c.Handle;
                if (h == IntPtr.Zero) return;
                SetWindowTheme(h, "Explorer", null);
            }
            catch { }
        }
    }

    /// <summary>圆角自绘按钮：主按钮蓝灰渐变、普通按钮暗底描边、危险操作暖橙红字</summary>
    public class RoundButton : Button
    {
        public Color FillColor = Ui.Btn;
        public Color LineColor = Ui.Border;
        public Color TextColor = Ui.Text;
        public Color HoverFill = Color.Empty;      // 鼠标悬停时的填充（空则自动提亮）
        public Color HoverTextColor = Color.Empty; // 鼠标悬停时的文字色
        public Color BackingColor = Color.Empty;   // 圆角外要抹掉的底色（空=卡片色）
        public int Radius = 8;
        private bool _hover, _down;

        public RoundButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Cursor = Cursors.Hand;
            Font = Ui.F(9F);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackingColor.IsEmpty ? Ui.Card : BackingColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;

            bool white = FillColor.R > 244 && FillColor.G > 244 && FillColor.B > 244;
            Color fill = FillColor;
            if (!Enabled) fill = Color.FromArgb(236, 239, 244);
            else if (_down) fill = white ? Color.FromArgb(232, 236, 242) : Ui.Mix(FillColor, Color.Black, 0.16f);
            else if (_hover) fill = HoverFill.IsEmpty ? (white ? Ui.Card2 : Ui.Mix(FillColor, Color.Black, 0.07f)) : HoverFill;

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(fill)) g.FillRectangle(b, r);

            if (LineColor.A > 0)
            {
                Color lc = Enabled ? LineColor : Ui.Mix(LineColor, Color.White, 0.5f);
                using (Pen pen = new Pen(lc)) g.DrawRectangle(pen, r);
            }

            Color tc = Enabled ? TextColor : Color.FromArgb(160, 168, 178);
            if (Enabled && _hover && !HoverTextColor.IsEmpty) tc = HoverTextColor;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), tc,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>圆角深色卡片：细描边 + 顶部高光 + 一圈很淡的投影</summary>
    public class CardPanel : Panel
    {
        public int Radius = 14;
        public Color FillColor = Ui.Card;
        public Color LineColor = Ui.Border;
        public bool Shadow = true;
        /// <summary>玻璃光泽强度 0~100，越大越“亮面玻璃”</summary>
        public int Gloss = 100;

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            g.Clear(Parent == null ? Ui.Bg : Parent.BackColor);

            Rectangle box = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(FillColor)) g.FillRectangle(b, box);
            using (Pen pen = new Pen(LineColor)) g.DrawRectangle(pen, box);
        }
    }

    /// <summary>顶部蓝色渐变横幅：大标题 + 副标题 + 右侧半透明胶囊</summary>
    public class BannerPanel : Panel
    {
        public string Title = "";
        public string Subtitle = "";
        public string Pill = "";
        public Color From = Color.FromArgb(15, 40, 51);
        public Color To = Color.FromArgb(56, 92, 108);

        public BannerPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            // 统一页头：不再画白色横幅框，直接落在砂米色台面上（标题 15F / 副标题 9F）
            g.Clear(Parent == null ? Ui.Bg : Parent.BackColor);

            using (Font ft = Ui.F(15F, FontStyle.Bold))
            using (Font fs = Ui.F(9F))
            {
                Size ts = TextRenderer.MeasureText(g, Title, ft, new Size(0, 0), TextFormatFlags.NoPadding);
                Size ss = TextRenderer.MeasureText(g, Subtitle, fs, new Size(0, 0), TextFormatFlags.NoPadding);
                int gap = 10;
                int y0 = (Height - (ts.Height + gap + ss.Height)) / 2;
                if (y0 < 8) y0 = 8;

                TextRenderer.DrawText(g, Title, ft, new Point(22, y0), Ui.Text,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

                TextRenderer.DrawText(g, Subtitle, fs, new Point(24, y0 + ts.Height + gap), Ui.SubText,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }

            if (!string.IsNullOrEmpty(Pill))
            {
                using (Font fp = Ui.F(9F))
                {
                    Size sz = TextRenderer.MeasureText(g, Pill, fp);
                    Rectangle pr = new Rectangle(Width - sz.Width - 54, (Height - 30) / 2, sz.Width + 40, 30);
                    using (System.Drawing.Drawing2D.GraphicsPath gp = Ui.Round(pr, 15))
                    using (SolidBrush b2 = new SolidBrush(Fusion.Pal.Sel)) g.FillPath(b2, gp);
                    using (SolidBrush dot = new SolidBrush(Fusion.Pal.Primary))
                        g.FillEllipse(dot, pr.Left + 14, pr.Top + 12, 6, 6);
                    TextRenderer.DrawText(g, Pill, fp,
                        new Rectangle(pr.Left + 24, pr.Top, pr.Width - 32, pr.Height), Fusion.Pal.PrimaryDeep,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }

    /// <summary>把原生 ListView 画成“无网格、浅灰表头、斑马纹、淡蓝选中行”的卡片列表</summary>
    internal static class ListStyle
    {
        /// <summary>ListView → 它的“遮滚动条”计时器，避免每次 Apply 都新建一个不释放的定时器</summary>
        private static readonly Dictionary<ListView, System.Windows.Forms.Timer> Timers =
            new Dictionary<ListView, System.Windows.Forms.Timer>();

        // 排序状态：哪个列表按哪一列、升序还是降序（表头据此画 ▲/▼）
        private struct SortHint
        {
            public int Column;
            public bool Asc;
        }

        private static readonly Dictionary<ListView, SortHint> Sorts =
            new Dictionary<ListView, SortHint>();

        /// <summary>记录列表当前的排序列与方向，并强制重绘表头（系统表头只 Invalidate 不一定刷新）</summary>
        public static void SetSort(ListView lv, int column, bool ascending)
        {
            if (lv == null) return;
            SortHint h = new SortHint();
            h.Column = column;
            h.Asc = ascending;
            Sorts[lv] = h;
            try
            {
                if (lv.Columns.Count > 0)
                {
                    int w = lv.Columns[0].Width;
                    lv.Columns[0].Width = w + 1;
                    lv.Columns[0].Width = w;
                }
            }
            catch { }
            lv.Refresh();
        }

        public static void Apply(ListView lv)
        {
            lv.OwnerDraw = true;
            lv.BorderStyle = BorderStyle.None;
            lv.GridLines = false;
            lv.FullRowSelect = true;
            lv.HeaderStyle = ColumnHeaderStyle.Nonclickable;

            if (lv.SmallImageList == null)
            {
                ImageList il = new ImageList();
                il.ImageSize = new Size(1, 34);
                il.ColorDepth = ColorDepth.Depth32Bit;
                lv.SmallImageList = il;
            }

            lv.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                Graphics g = e.Graphics;
                using (SolidBrush b = new SolidBrush(Ui.Header))
                    g.FillRectangle(b, e.Bounds);
                // 当前排序列在表头上画 ▲ / ▼
                SortHint sh;
                bool sorted = Sorts.TryGetValue(lv, out sh) && sh.Column == e.ColumnIndex;
                string title = sorted ? e.Header.Text + (sh.Asc ? " ▲" : " ▼") : e.Header.Text;
                using (Font f = Ui.F(9F))
                    TextRenderer.DrawText(g, title, f,
                        new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height),
                        Ui.SubText,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                using (Pen p = new Pen(Ui.Border))
                    g.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            };

            lv.DrawItem += delegate(object s, DrawListViewItemEventArgs e)
            {
                e.DrawDefault = false;
            };

            lv.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                Graphics g = e.Graphics;
                bool sel = e.Item.Selected;
                Color back = sel ? Ui.RowSel : Ui.Card;
                using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, e.Bounds);

                Color fore = Ui.Text;
                if (e.Item.ForeColor.ToArgb() != Color.Black.ToArgb() &&
                    e.Item.ForeColor.ToArgb() != SystemColors.WindowText.ToArgb())
                    fore = e.Item.ForeColor;

                TextRenderer.DrawText(g, e.SubItem.Text, lv.Font,
                    new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height),
                    fore,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

                using (Pen p = new Pen(Ui.Border))
                {
                    g.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
                    g.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                }
            };

            // 系统滚动条在 Win10 上是浅色的，盖不住时就用一块卡片色的遮罩挡住（只在不需要滚动时遮）
            MaskScrollbar(lv);
        }

        /// <summary>不需要滚动时遮住 ListView 右侧的浅色滚动条槽</summary>
        private static void MaskScrollbar(ListView lv)
        {
            Panel mask = null;
            EventHandler sync = delegate
            {
                try
                {
                    if (lv.Parent == null) return;
                    if (mask == null || mask.Parent != lv.Parent)
                    {
                        if (mask != null && mask.Parent != null) mask.Parent.Controls.Remove(mask);
                        mask = new Panel { BackColor = Ui.Card, Visible = false, Width = 18 };
                        lv.Parent.Controls.Add(mask);
                    }
                    int rowH = 34, headerH = 28;
                    bool need = lv.Items.Count * rowH + headerH > lv.ClientSize.Height - 2;
                    if (need) { mask.Visible = false; return; }
                    Point p = lv.Parent.PointToClient(lv.PointToScreen(new Point(0, 0)));
                    mask.Bounds = new Rectangle(p.X + lv.Width - 18, p.Y, 18, lv.Height);
                    mask.BringToFront();
                    mask.Visible = true;
                }
                catch { }
            };

            lv.ParentChanged += delegate { sync(null, null); };
            lv.Resize += delegate { sync(null, null); };

            // 每个 ListView 只建一个计时器，重复 Apply 时复用；控件释放时停掉并销毁
            lock (Timers)
            {
                System.Windows.Forms.Timer t;
                if (Timers.TryGetValue(lv, out t)) return;
                t = new System.Windows.Forms.Timer();
                t.Interval = 300;
                t.Tick += delegate { sync(null, null); };
                Timers[lv] = t;
                lv.Disposed += delegate
                {
                    Sorts.Remove(lv);
                    System.Windows.Forms.Timer old = null;
                    lock (Timers)
                    {
                        if (Timers.TryGetValue(lv, out old)) Timers.Remove(lv);
                    }
                    if (old == null) return;
                    try { old.Stop(); old.Dispose(); }
                    catch { }
                };
                t.Start();
            }
        }
    }

    /// <summary>开了双缓冲的面板，用来给窗体背景画柔和光斑</summary>
    public class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            DoubleBuffered = true;
        }
    }

    /// <summary>无系统标题栏的暗色窗体：自绘细标题条 + 最小化/最大化/关闭 + 可拖动可缩放</summary>
    public class ChromeForm : Form
    {
        public Panel Body;
        private Panel _bar;
        private RoundButton _bMin, _bMax, _bClose;
        private bool _reparking;

        protected int ChromeHeight = 52;
        protected bool AllowMaximize = true;
        protected bool AllowMinimize = true;

        private const int WM_NCHITTEST = 0x0084;
        private const int WM_GETMINMAXINFO = 0x0024;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINTS { public int X, Y; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECTS { public int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINTS Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MONITORINFO { public int cbSize; public RECTS rcMonitor, rcWork; public int dwFlags; }

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);

        public ChromeForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            BackColor = Ui.Bg;
            Padding = new Padding(1);
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

            Body = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Ui.Bg };
            Body.Paint += delegate(object s, PaintEventArgs e) { PaintBackdrop(e.Graphics); };
            _bar = new BufferedPanel { Dock = DockStyle.Top, Height = ChromeHeight, BackColor = Color.White };
            _bar.Paint += delegate(object s, PaintEventArgs e) { PaintChrome(e.Graphics); };
            _bar.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                ReleaseCapture();
                SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            };
            _bar.MouseDoubleClick += delegate
            {
                if (AllowMaximize) ToggleMax();
            };

            _bMin = ChromeButton("—");
            _bMax = ChromeButton("□");
            _bClose = ChromeButton("×");   // U+00D7 乘号：Segoe UI 自带字形，任何系统都不会变成方块
            _bClose.HoverFill = Color.FromArgb(229, 72, 77);
            _bClose.HoverTextColor = Color.White;
            _bClose.Click += delegate { Close(); };
            _bMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            _bMax.Click += delegate { ToggleMax(); };
            if (!AllowMinimize) _bMin.Visible = false;
            if (!AllowMaximize) _bMax.Visible = false;

            _bar.Controls.Add(_bClose);
            _bar.Controls.Add(_bMax);
            _bar.Controls.Add(_bMin);
            _bar.Resize += delegate { LayoutChrome(); };

            Controls.Add(Body);
            Controls.Add(_bar);
        }

        private RoundButton ChromeButton(string text)
        {
            RoundButton b = new RoundButton
            {
                Text = text,
                Size = new Size(46, 30),
                FillColor = Color.White,
                BackingColor = Color.White,
                LineColor = Color.Empty,
                TextColor = Ui.SubText,
                Radius = 0,
                Font = new Font("Segoe UI", 9.5F)
            };
            return b;
        }

        /// <summary>浅色主题不需要背景柔光，保持干净的浅灰底</summary>
        private void PaintBackdrop(Graphics g)
        {
            g.Clear(Ui.Bg);
        }

        private void LayoutChrome()        {
            int right = _bar.ClientSize.Width - 8;
            _bClose.Left = right - _bClose.Width;
            _bMax.Left = _bClose.Left - _bMax.Width - 4;
            _bMin.Left = _bMax.Left - _bMin.Width - 4;
            int top = (_bar.Height - _bClose.Height) / 2;
            _bClose.Top = top; _bMax.Top = top; _bMin.Top = top;
        }

        private void PaintChrome(Graphics g)
        {
            int w = _bar.Width, h = _bar.Height;

            using (SolidBrush b = new SolidBrush(Color.White)) g.FillRectangle(b, 0, 0, w, h);
            using (Pen p = new Pen(Ui.Border)) g.DrawLine(p, 0, h - 1, w, h - 1);

            // 蓝色方块 logo + 白色打印机图标（放大一点，留出内边距，不挤在一起）
            int ls = 26;
            Rectangle lr = new Rectangle(16, (h - ls) / 2, ls, ls);
            using (SolidBrush b = new SolidBrush(Ui.Primary)) g.FillRectangle(b, lr);
            using (SolidBrush wb = new SolidBrush(Color.White))
            {
                g.FillRectangle(wb, lr.X + 8, lr.Y + 6, ls - 16, 5);    // 进纸
                g.FillRectangle(wb, lr.X + 5, lr.Y + 12, ls - 10, 8);   // 机身
                g.FillRectangle(wb, lr.X + 9, lr.Y + 18, ls - 18, 4);   // 出纸
            }

            string t = Text ?? "";
            string head = t, tail = "";
            int idx = t.IndexOf("  —  ", StringComparison.Ordinal);
            if (idx > 0) { head = t.Substring(0, idx); tail = t.Substring(idx + 5).Trim(); }

            int left = lr.Right + 14;
            int limit = (_bMin.Visible ? _bMin.Left : _bClose.Left) - 18;
            using (Font f = Ui.F(11F, FontStyle.Bold))
            {
                Size sz = TextRenderer.MeasureText(g, head, f, new Size(0, 0), TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, head, f, new Point(left, (h - sz.Height) / 2), Ui.Text,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                left += sz.Width + 18;
            }
            if (tail.Length > 0 && limit - left > 60)
            {
                using (Font f2 = Ui.F(9.25F))
                    TextRenderer.DrawText(g, tail, f2, new Rectangle(left, 0, limit - left, h), Ui.SubText,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        private void ToggleMax()
        {
            WindowState = WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        protected void SetChromeButtons(bool min, bool max)
        {
            _bMin.Visible = min;
            _bMax.Visible = max;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            using (Pen p = new Pen(Color.FromArgb(207, 214, 224), 1f))
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
            {
                int lp = m.LParam.ToInt32();
                int sx = (short)(lp & 0xFFFF);
                int sy = (short)((lp >> 16) & 0xFFFF);
                Point p = PointToClient(new Point(sx, sy));
                int e = 6;
                bool left = p.X <= e;
                bool right = p.X >= ClientSize.Width - e;
                bool top = p.Y <= e;
                bool bottom = p.Y >= ClientSize.Height - e;
                if (top && left) { m.Result = (IntPtr)13; return; }
                if (top && right) { m.Result = (IntPtr)14; return; }
                if (bottom && left) { m.Result = (IntPtr)16; return; }
                if (bottom && right) { m.Result = (IntPtr)17; return; }
                if (top) { m.Result = (IntPtr)12; return; }
                if (bottom) { m.Result = (IntPtr)15; return; }
                if (left) { m.Result = (IntPtr)10; return; }
                if (right) { m.Result = (IntPtr)11; return; }
            }
            else if (m.Msg == WM_GETMINMAXINFO)
            {
                // 最大化时不覆盖任务栏
                try
                {
                    MINMAXINFO mmi = (MINMAXINFO)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(MINMAXINFO));
                    IntPtr mon = MonitorFromWindow(Handle, 2);
                    MONITORINFO mi = new MONITORINFO();
                    mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(MONITORINFO));
                    if (GetMonitorInfo(mon, ref mi))
                    {
                        mmi.MaxPosition.X = mi.rcWork.Left - mi.rcMonitor.Left;
                        mmi.MaxPosition.Y = mi.rcWork.Top - mi.rcMonitor.Top;
                        mmi.MaxSize.X = mi.rcWork.Right - mi.rcWork.Left;
                        mmi.MaxSize.Y = mi.rcWork.Bottom - mi.rcWork.Top;
                        System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, m.LParam, false);
                    }
                }
                catch { }
            }
            base.WndProc(ref m);
        }
    }

    // ============================ 统一风格的提示 / 确认弹窗 ============================

    /// <summary>弹窗左侧图标：蓝圈 i / 橙三角 ! / 红圈 × / 蓝圈 ?（直角扁平风格，GDI+ 自绘）</summary>
    internal class MsgIconBox : Panel
    {
        private readonly MessageBoxIcon _icon;

        public MsgIconBox(MessageBoxIcon icon)
        {
            _icon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            string glyph = "i";
            Color fill = Ui.Primary;
            if (_icon == MessageBoxIcon.Warning) { glyph = "!"; fill = Color.FromArgb(240, 160, 32); }
            else if (_icon == MessageBoxIcon.Error) { glyph = "×"; fill = Ui.Danger; }
            else if (_icon == MessageBoxIcon.Question) { glyph = "?"; fill = Ui.Primary; }
            else if (_icon == MessageBoxIcon.Information) { glyph = "i"; fill = Ui.Primary; }

            if (_icon == MessageBoxIcon.Warning)
            {
                PointF[] pts = { new PointF(r.Width / 2f, 2f), new PointF(r.Width - 2f, r.Height - 3f), new PointF(2f, r.Height - 3f) };
                using (SolidBrush b = new SolidBrush(fill)) g.FillPolygon(b, pts);
            }
            else
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillEllipse(b, r);
            }

            using (Font f = new Font("Segoe UI", _icon == MessageBoxIcon.Warning ? 12.5F : 14F, FontStyle.Bold))
            using (SolidBrush wb = new SolidBrush(Color.White))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                RectangleF gr = new RectangleF(0, _icon == MessageBoxIcon.Warning ? 5 : 0, Width, Height);
                g.DrawString(glyph, f, wb, gr, sf);
            }
        }
    }

    /// <summary>自绘提示/确认弹窗：和主界面同一套直角白卡 + 自绘标题栏 + 品牌色按钮，替代系统 MessageBox</summary>
    public class MsgForm : ChromeForm
    {
        private readonly MessageBoxButtons _buttons;
        private readonly MessageBoxIcon _icon;
        private readonly DialogResult _resPrimary = DialogResult.OK;
        private readonly DialogResult _resAlt = DialogResult.Cancel;

        private const int PadL = 24, PadT = 22, PadR = 24, PadB = 18;
        private const int IconSize = 40, IconGap = 16, MaxTextW = 430, BtnW = 92, BtnH = 32, BtnGap = 10;

        public MsgForm(string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def)
        {
            _buttons = buttons;
            _icon = icon;
            AllowMaximize = false;
            AllowMinimize = false;
            SetChromeButtons(false, false);

            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            DoubleBuffered = true;
            Text = string.IsNullOrEmpty(title) ? "提示" : title;

            bool hasIcon = icon != MessageBoxIcon.None;
            bool two = (buttons == MessageBoxButtons.YesNo || buttons == MessageBoxButtons.OKCancel || buttons == MessageBoxButtons.YesNoCancel);

            Label lbl = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(MaxTextW, 0),
                Font = Ui.F(9.75F),
                ForeColor = Ui.Text,
                BackColor = Ui.Card,
                UseMnemonic = false,
                Text = text ?? ""
            };
            Size ts = lbl.PreferredSize;

            int btnRowW = two ? (BtnW * 2 + BtnGap) : BtnW;
            int contentW = PadL + (hasIcon ? IconSize + IconGap : 0) + ts.Width + PadR;
            int minW = PadL + btnRowW + PadR;
            if (contentW < minW) contentW = minW;
            if (contentW < 380) contentW = 380;

            int rowH = Math.Max(hasIcon ? IconSize : 0, ts.Height);
            int cardH = PadT + rowH + 18 + BtnH + PadB;

            Size = new Size(contentW + 2, ChromeHeight + cardH + 2);
            MinimumSize = Size;
            MaximumSize = Size;

            CardPanel card = new CardPanel
            {
                Dock = DockStyle.Fill,
                FillColor = Ui.Card,
                LineColor = Ui.Card,
                Shadow = false,
                Radius = 0,
                BackColor = Ui.Bg
            };
            Body.Controls.Add(card);

            int tx = PadL;
            if (hasIcon)
            {
                MsgIconBox ic = new MsgIconBox(icon)
                {
                    Location = new Point(PadL, PadT),
                    Size = new Size(IconSize, IconSize),
                    BackColor = Ui.Card
                };
                card.Controls.Add(ic);
                tx = PadL + IconSize + IconGap;
            }
            int ty = PadT + (hasIcon && ts.Height < IconSize ? (IconSize - ts.Height) / 2 : 0);
            lbl.Location = new Point(tx, ty);
            card.Controls.Add(lbl);

            int by = PadT + rowH + 18;
            RoundButton primary;
            RoundButton alt = null;
            if (buttons == MessageBoxButtons.YesNo || buttons == MessageBoxButtons.YesNoCancel)
            {
                _resPrimary = DialogResult.Yes; _resAlt = DialogResult.No;
                primary = MakeBtn("是"); alt = MakeBtn("否");
            }
            else if (buttons == MessageBoxButtons.OKCancel)
            {
                _resPrimary = DialogResult.OK; _resAlt = DialogResult.Cancel;
                primary = MakeBtn("确定"); alt = MakeBtn("取消");
            }
            else
            {
                _resPrimary = DialogResult.OK; _resAlt = DialogResult.OK;
                primary = MakeBtn("确定");
            }
            primary.DialogResult = _resPrimary;
            if (alt != null) alt.DialogResult = _resAlt;

            // 默认按钮（回车触发）用主蓝底突出：Button2 时让“否/取消”当默认，危险操作防误回车
            bool defAlt = (def == MessageBoxDefaultButton.Button2 || def == MessageBoxDefaultButton.Button3) && alt != null;
            RoundButton defBtn = defAlt ? alt : primary;
            RoundButton otherBtn = defAlt ? primary : alt;
            defBtn.FillColor = Ui.Primary; defBtn.LineColor = Ui.Primary; defBtn.TextColor = Color.White;
            if (otherBtn != null) { otherBtn.FillColor = Ui.Btn; otherBtn.LineColor = Ui.Border; otherBtn.TextColor = Ui.Text; }

            int x = contentW - PadR - BtnW;
            if (alt != null) { alt.Location = new Point(x, by); card.Controls.Add(alt); x -= BtnGap + BtnW; }
            primary.Location = new Point(x, by);
            card.Controls.Add(primary);

            AcceptButton = defBtn;
            CancelButton = alt != null ? alt : primary;
        }

        private RoundButton MakeBtn(string text)
        {
            return new RoundButton
            {
                Text = text,
                Size = new Size(BtnW, BtnH),
                Radius = 0,
                BackingColor = Ui.Card,
                Font = Ui.F(9.5F),
                FillColor = Ui.Btn,
                LineColor = Ui.Border,
                TextColor = Ui.Text
            };
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                if (_icon == MessageBoxIcon.Warning) System.Media.SystemSounds.Exclamation.Play();
                else if (_icon == MessageBoxIcon.Error) System.Media.SystemSounds.Hand.Play();
                else if (_icon == MessageBoxIcon.Question) System.Media.SystemSounds.Question.Play();
                else if (_icon == MessageBoxIcon.Information) System.Media.SystemSounds.Asterisk.Play();
            }
            catch { }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            bool yesNo = _buttons == MessageBoxButtons.YesNo || _buttons == MessageBoxButtons.YesNoCancel;
            if (yesNo && e.KeyCode == Keys.Y) { DialogResult = _resPrimary; Close(); e.Handled = true; return; }
            if (yesNo && e.KeyCode == Keys.N) { DialogResult = _resAlt; Close(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 右上角 ✕ 关闭确认框 = 否（避免被当成“是”）
            if (_buttons == MessageBoxButtons.YesNo || _buttons == MessageBoxButtons.YesNoCancel)
            {
                if (DialogResult == DialogResult.Cancel || DialogResult == DialogResult.None)
                    DialogResult = _resAlt;
            }
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            // 弹窗固定大小，不响应边缘缩放（都按客户区处理）
            if (m.Msg == 0x0084) { m.Result = (IntPtr)1; return; }
            base.WndProc(ref m);
        }
    }

    /// <summary>MessageBox.Show 的同形替代：全部走自绘 MsgForm，保证弹窗和主界面同一套风格</summary>
    internal static class Msg
    {
        public static DialogResult Show(string text)
        { return Show(null, text, "提示", MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text)
        { return Show(owner, text, "提示", MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string title)
        { return Show(owner, text, title, MessageBoxButtons.OK, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons)
        { return Show(owner, text, title, buttons, MessageBoxIcon.None, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        { return Show(owner, text, title, buttons, icon, MessageBoxDefaultButton.Button1); }

        public static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton def)
        {
            using (MsgForm f = new MsgForm(text, title, buttons, icon, def))
            {
                IWin32Window o = owner ?? Form.ActiveForm;
                if (o == null) f.StartPosition = FormStartPosition.CenterScreen;
                return f.ShowDialog(o);
            }
        }
    }

    // ============================ 主窗口 ============================

    /// <summary>结果列表排序：IP 按四段数字、端口按数字优先、其余按自然序文本</summary>
    internal sealed class PrinterRowComparer : System.Collections.IComparer
    {
        public int Column = 0;
        public bool Ascending = true;

        public int Compare(object x, object y)
        {
            ListViewItem a = x as ListViewItem;
            ListViewItem b = y as ListViewItem;
            if (a == null || b == null) return 0;
            int r = Column == 0 ? IpText(a.Text, b.Text) : Text(Sub(a, Column), Sub(b, Column));
            return Ascending ? r : -r;
        }

        private static string Sub(ListViewItem it, int i)
        {
            return i < it.SubItems.Count ? it.SubItems[i].Text : "";
        }

        // IP 地址：四段数字逐段比，解析不了就退回自然序
        private static int IpText(string a, string b)
        {
            string[] x = a.Split('.');
            string[] y = b.Split('.');
            if (x.Length == 4 && y.Length == 4)
            {
                int[] p = new int[4];
                int[] q = new int[4];
                bool ok = true;
                for (int i = 0; i < 4 && ok; i++)
                {
                    if (!int.TryParse(x[i], out p[i]) || !int.TryParse(y[i], out q[i])) ok = false;
                }
                if (ok)
                {
                    for (int i = 0; i < 4; i++)
                        if (p[i] != q[i]) return p[i] < q[i] ? -1 : 1;
                    return 0;
                }
            }
            return Text(a, b);
        }

        // 自然序：连续数字段按数值比（631 < 9100），其余按忽略大小写的文本比
        public static int Text(string a, string b)
        {
            if (a == null) a = "";
            if (b == null) b = "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string na = a.Substring(si, i - si).TrimStart('0');
                    string nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length < nb.Length ? -1 : 1;
                    int c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c < 0 ? -1 : 1;
                }
                else
                {
                    char ca = char.ToUpperInvariant(a[i]);
                    char cb = char.ToUpperInvariant(b[j]);
                    if (ca != cb) return ca < cb ? -1 : 1;
                    i++;
                    j++;
                }
            }
            if (i < a.Length) return 1;
            if (j < b.Length) return -1;
            return 0;
        }
    }

    public class MainForm : ChromeForm
    {
        private TextBox _txtSeg;
        private Button _btnScan, _btnStop, _btnInstall, _btnDriver, _btnCopy, _btnOpen, _btnExport;
        private ListView _lv;
        private ListView _lvLocal;
        private Label _lblLocal;
        private BannerPanel _banner;
        private ContextMenuStrip _menuMain;
        private ContextMenuStrip _menuLocal;
        private List<LocalPrinter> _local = new List<LocalPrinter>();
        private TextBox _txtInfo;
        private Panel _infoHost;
        private Label _lblStatus;
        private List<PrinterEntry> _results = new List<PrinterEntry>();
        private volatile bool _stop;
        private int _sortCol = -1;       // 结果列表排序列，-1 表示按扫描顺序（IP 升序）
        private bool _sortAsc = true;

        public MainForm()
        {
            Text = "打印雷达 — 局域网打印机发现与驱动安装";
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int winW = Math.Min(1400, wa.Width - 40);
            int winH = Math.Min(880, wa.Height - 40);
            if (winW < 1240) winW = 1240;
            if (winH < 640) winH = 640;
            Size = new Size(winW, winH);
            MinimumSize = new Size(1180, 700);
            StartPosition = FormStartPosition.CenterScreen;
            Font = Ui.F(9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            BackColor = Ui.Bg;

            // ---------- 顶部横幅（统一页头：高 72、砂米底、标题 15F） ----------
            Panel bannerHost = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Ui.Bg, Padding = new Padding(0, 0, 0, 0) };
            _banner = new BannerPanel
            {
                Dock = DockStyle.Fill,
                Title = "打印雷达",
                Subtitle = "PrintScout   ·   局域网打印机发现  ·  型号识别  ·  驱动定位与一键安装",
                Pill = "就绪"
            };
            bannerHost.Controls.Add(_banner);

            // ---------- 工具栏卡片 ----------
            Panel barHost = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Ui.Bg, Padding = new Padding(12, 10, 12, 0) };
            CardPanel bar = new CardPanel { Dock = DockStyle.Fill };
            barHost.Controls.Add(bar);

            Label lb1 = new Label { Text = "扫描网段", AutoSize = true, Location = new Point(20, 19), ForeColor = Ui.SubText, BackColor = Ui.Card };
            _txtSeg = new TextBox
            {
                Location = new Point(88, 15),
                Width = 288,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Ui.Card,
                ForeColor = Ui.Text
            };
            _txtSeg.Text = "正在获取本机网段...";

            _btnScan = MakeButton("开始扫描", 396, 12, 110, Ui.Primary, Color.White);
            _btnStop = MakeButton("停止", 516, 12, 66, Ui.Btn, Ui.Text);
            _btnStop.Enabled = false;

            _btnInstall = MakeButton("安装打印机", 592, 12, 110, Ui.Btn, Ui.Text);
            _btnDriver = MakeButton("驱动下载", 712, 12, 100, Ui.Btn, Ui.Text);
            _btnCopy = MakeButton("复制 IP", 822, 12, 86, Ui.Btn, Ui.Text);
            _btnOpen = MakeButton("打开设备网页", 918, 12, 118, Ui.Btn, Ui.Text);
            _btnExport = MakeButton("导出 CSV", 1046, 12, 94, Ui.Btn, Ui.Text);
            _btnInstall.Enabled = false;
            _btnDriver.Enabled = false;
            _btnCopy.Enabled = false;
            _btnOpen.Enabled = false;
            _btnExport.Enabled = false;

            _lblStatus = new Label { Text = "就绪", AutoSize = true, Location = new Point(22, 58), ForeColor = Ui.SubText, BackColor = Ui.Card };

            bar.Controls.AddRange(new Control[] { lb1, _txtSeg, _btnScan, _btnStop, _btnInstall, _btnDriver, _btnCopy, _btnOpen, _btnExport, _lblStatus });

            // 列表
            _lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                MultiSelect = false,
                HideSelection = false,
                BackColor = Ui.Card,
                ForeColor = Ui.Text
            };
            _lv.Columns.Add("IP 地址", 118);
            _lv.Columns.Add("主机名", 116);
            _lv.Columns.Add("开放端口", 118);
            _lv.Columns.Add("品牌", 200);
            _lv.Columns.Add("型号", 176);
            _lv.Columns.Add("本机已装", 156);
            _lv.Columns.Add("识别方式", 140);
            ListStyle.Apply(_lv);
            // 列头排序：同一列再点一次切换升/降序
            _lv.HeaderStyle = ColumnHeaderStyle.Clickable;
            _lv.ColumnClick += delegate(object s, ColumnClickEventArgs e) { SortResults(e.Column); };
            // 最后一列吃掉剩余宽度，避免右侧留白/型号被截断
            _lv.Resize += delegate
            {
                int w = _lv.ClientSize.Width;
                if (w < 700) return;
                int fixedW = 0;
                for (int i = 0; i < 6; i++) fixedW += _lv.Columns[i].Width;
                int last = w - fixedW - 4;
                _lv.Columns[6].Width = last < 140 ? 140 : last;
            };

            // 底部信息（深色日志卡片）
            _txtInfo = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                BackColor = Ui.Dark,
                ForeColor = Ui.DarkText,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9F)
            };
            CardPanel infoCard = new CardPanel
            {
                Dock = DockStyle.Fill,
                FillColor = Ui.Dark,
                LineColor = Ui.Border,
                Radius = 0,
                Shadow = false,
                Padding = new Padding(14, 6, 10, 6)
            };
            Label lbLog = new Label
            {
                Dock = DockStyle.Top,
                Height = 22,
                Text = "操作日志",
                Font = Ui.F(9F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Ui.Dark,
                Padding = new Padding(0, 2, 0, 0)
            };
            infoCard.Controls.Add(_txtInfo);
            infoCard.Controls.Add(lbLog);

            // 下方：本机已安装打印机
            Panel rightTop = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Ui.Card };
            Label lbLocal = new Label
            {
                Text = "本机已安装打印机",
                AutoSize = true,
                Location = new Point(2, 12),
                Font = Ui.F(10F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Ui.Card
            };
            RoundButton btnLocalRef = new RoundButton { Text = "刷新", Size = new Size(66, 30), Location = new Point(240, 6) };
            RoundButton btnLocalDel = new RoundButton
            {
                Text = "删除打印机",
                Size = new Size(100, 30),
                Location = new Point(150, 6),
                FillColor = Ui.DangerBg,
                TextColor = Ui.Danger,
                LineColor = Color.FromArgb(245, 205, 205)
            };
            RoundButton btnLocalExp = new RoundButton { Text = "导出驱动", Size = new Size(92, 30), Location = new Point(60, 6) };
            RoundButton btnLocalClear = new RoundButton { Text = "清除所有打印任务", Size = new Size(140, 30), Location = new Point(10, 6) };
            RoundButton btnLocalUsb = new RoundButton
            {
                Text = "添加 USB 打印机",
                Size = new Size(136, 30),
                Location = new Point(154, 6),
                FillColor = Ui.Primary,
                LineColor = Ui.Primary,
                TextColor = Color.White
            };
            btnLocalUsb.Click += delegate { ShowUsbAdd(); };
            rightTop.Controls.Add(lbLocal);
            rightTop.Controls.Add(btnLocalUsb);
            rightTop.Controls.Add(btnLocalRef);
            rightTop.Controls.Add(btnLocalDel);
            rightTop.Controls.Add(btnLocalExp);
            rightTop.Controls.Add(btnLocalClear);
            rightTop.Resize += delegate
            {
                int edge = rightTop.ClientSize.Width - 2;
                btnLocalRef.Left = edge - btnLocalRef.Width;
                btnLocalDel.Left = btnLocalRef.Left - 8 - btnLocalDel.Width;
                btnLocalExp.Left = btnLocalDel.Left - 6 - btnLocalExp.Width;
                btnLocalClear.Left = btnLocalExp.Left - 6 - btnLocalClear.Width;
            };

            _lvLocal = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                MultiSelect = false,
                HideSelection = false,
                BackColor = Ui.Card,
                ForeColor = Ui.Text
            };
            _lvLocal.Columns.Add("打印机名", 300);
            _lvLocal.Columns.Add("驱动", 340);
            _lvLocal.Columns.Add("地址", 240);
            _lvLocal.Columns.Add("状态", 80);
            ListStyle.Apply(_lvLocal);
            // 列宽跟着窗口宽度自适应，避免被截断
            _lvLocal.Resize += delegate
            {
                int w = _lvLocal.ClientSize.Width;
                if (w < 360) return;
                _lvLocal.Columns[0].Width = (int)(w * 0.30);
                _lvLocal.Columns[1].Width = (int)(w * 0.36);
                _lvLocal.Columns[2].Width = (int)(w * 0.26);
                _lvLocal.Columns[3].Width = Math.Max(60, w - _lvLocal.Columns[0].Width - _lvLocal.Columns[1].Width - _lvLocal.Columns[2].Width - 4);
            };

            _lblLocal = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                Text = "正在读取本机打印机...",
                ForeColor = Ui.SubText,
                BackColor = Ui.Card,
                Padding = new Padding(2, 6, 6, 0)
            };

            Panel right = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Card };
            right.Controls.Add(_lvLocal);
            right.Controls.Add(_lblLocal);
            right.Controls.Add(rightTop);

            CardPanel card2 = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 6, 14, 10) };
            card2.Controls.Add(right);

            // 上方：扫描结果卡片 + 详情卡片
            _infoHost = new Panel { Dock = DockStyle.Bottom, Height = 132, Padding = new Padding(0, 10, 0, 0), BackColor = Ui.Card };
            _infoHost.Controls.Add(infoCard);

            CardPanel card1 = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(14, 8, 14, 12) };
            card1.Controls.Add(_lv);
            card1.Controls.Add(_infoHost);

            SplitContainer split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 10,
                FixedPanel = FixedPanel.Panel2,
                BackColor = Ui.Bg
            };
            split.Panel1.BackColor = Ui.Bg;
            split.Panel2.BackColor = Ui.Bg;
            split.Panel1.Controls.Add(card1);
            split.Panel2.Controls.Add(card2);

            Panel mainHost = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Bg, Padding = new Padding(12, 10, 12, 12) };
            mainHost.Controls.Add(split);

            Body.Controls.Add(mainHost);
            Body.Controls.Add(barHost);
            Body.Controls.Add(bannerHost);

            Load += delegate
            {
                try
                {
                    Ui.LightScroll(_lv);
                    Ui.LightScroll(_lvLocal);
                    Ui.LightScroll(_txtInfo);
                    Ui.LightScroll(_txtSeg);
                }
                catch { }
                RefreshLocalAsync();
            };
            // 布局稳定后再定分割位置，避免 SplitterDistance 越界
            // 下方面板（本机已安装打印机）目标 250 高：标题行 48 + 列表（表头 26 + 4 行 x32）154 + 底部说明 28 + 内边距 20
            // 上方面板（扫描结果 + 操作日志）尽量给主表留 4 行，窗口不够高时压缩日志区
            Shown += delegate
            {
                try { LayoutSplit(split); }
                catch { }
                try { this.BeginInvoke((MethodInvoker)delegate {
                    try { LayoutSplit(split); } catch { } }); }
                catch { }
            };
            split.Resize += delegate { try { LayoutSplit(split); } catch { } };

            btnLocalRef.Click += delegate { RefreshLocalAsync(); };
            btnLocalDel.Click += delegate { DeleteLocalPrinter(); };
            btnLocalExp.Click += delegate { ExportLocalDriver(); };
            btnLocalClear.Click += delegate { ClearAllPrintJobs(); };
            _lvLocal.DoubleClick += delegate
            {
                LocalPrinter lp = SelectedLocal();
                if (lp == null) return;
                if (lp.HostAddress.Length == 0)
                {
                    Msg.Show(this, "「" + lp.Name + "」是本地/虚拟打印机，没有管理网页。\r\n\r\n" +
                        "只有端口指向 IP 的打印队列才能打开设备网页。", "提示");
                    return;
                }
                try { System.Diagnostics.Process.Start("http://" + lp.HostAddress + "/"); }
                catch (Exception ex) { Msg.Show(this, "打不开设备网页：" + ex.Message); }
            };

            _btnScan.Click += delegate { StartScan(); };
            _btnStop.Click += delegate { _stop = true; SetStatus("正在停止..."); };
            _btnInstall.Click += delegate { ShowInstall(); };
            _btnDriver.Click += delegate { ShowDrivers(); };
            _btnCopy.Click += delegate { CopyIp(); };
            _btnOpen.Click += delegate { OpenWeb(); };
            _btnExport.Click += delegate { ExportCsv(); };
            _lv.SelectedIndexChanged += delegate { ShowDetail(); };
            _lv.DoubleClick += delegate { OpenWeb(); };

            BuildMenus();

            string seg;
            NetScan.GetScanHosts(out seg);
            _txtSeg.Text = seg;
            // 网段框保持可编辑：可填 192.168.1 / 192.168.1.0/24 / 192.168.1.10-192.168.1.90，留空按本机网段扫描
            System.Windows.Forms.ToolTip segTip = new System.Windows.Forms.ToolTip();
            segTip.SetToolTip(_txtSeg, "可填写：192.168.1 、192.168.1.0/24 、192.168.1.10-192.168.1.90\r\n留空或填写无效时，自动扫描本机所在网段");
            _txtSeg.Enter += delegate { _txtSeg.SelectAll(); };
            Load += delegate
            {
                string s2;
                List<string> hosts = NetScan.GetScanHosts(out s2);
                // 只在用户没有改动过时填入本机网段，避免覆盖手工填写的网段
                if (_txtSeg.Text == s2 || _txtSeg.Text.Length == 0 || _txtSeg.Text.StartsWith("正在获取"))
                    _txtSeg.Text = s2;
                SetStatus("本机网段：" + s2 + "（共 " + hosts.Count + " 个地址，可在左侧框内修改）");
            };
        }

        /// <summary>按窗口高度分配上下两个面板：下方本机面板最多 250，其余留给上方扫描结果，日志区按剩余空间伸缩</summary>
        private bool _inSplitLayout;
        private void LayoutSplit(SplitContainer split)
        {
            if (_inSplitLayout) return;
            _inSplitLayout = true;
            try
            {
                int h = split.Height;
                if (h <= 0) return;
                int wantP2 = 250;
                int minP1 = 200;
                int p2 = h - minP1 - split.SplitterWidth;
                if (p2 > wantP2) p2 = wantP2;
                if (p2 < 100) p2 = Math.Max(60, h - minP1 - split.SplitterWidth);
                int d = h - p2 - split.SplitterWidth;
                if (d < 10) d = 10;
                try { split.SplitterDistance = d; } catch { }
                FitInfoHost(split);
            }
            finally { _inSplitLayout = false; }
        }

        private void FitInfoHost(SplitContainer split)
        {
            if (_infoHost == null) return;
            int avail = split.Panel1.Height - 20;   // card1 上下内边距 8 + 12
            int infoH = avail - 170;                 // 170 = 主表 表头 26 + 4 行 x32 + 横向滚动条 16
            if (infoH < 74) infoH = 74;
            if (infoH > 132) infoH = 132;
            if (_infoHost.Height != infoH) _infoHost.Height = infoH;
        }

        private Button MakeButton(string text, int x, int y, int w, Color back, Color fore)
        {
            RoundButton b = new RoundButton
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, 32),
                FillColor = back,
                TextColor = fore,
                LineColor = back == Ui.Btn ? Ui.Border : back
            };
            return b;
        }

        /// <summary>更新横幅右侧的胶囊状态</summary>
        private void UpdatePill()
        {
            if (_banner == null) return;
            int n = _lv == null ? 0 : _lv.Items.Count;
            _banner.Pill = n <= 0 ? "就绪" : ("已发现 " + n + " 台");
            _banner.Invalidate();
        }

        /// <summary>给两个列表装右键菜单，并把鼠标右键落在哪一行就选中哪一行</summary>
        private void BuildMenus()
        {
            // ---------- 扫描结果（上表） ----------
            _menuMain = new ContextMenuStrip();
            _menuMain.Items.Add(MenuItem("安装打印机…", delegate { ShowInstall(); }));
            _menuMain.Items.Add(MenuItem("查驱动下载地址…", delegate { ShowDrivers(); }));
            _menuMain.Items.Add(MenuItem("打开驱动包目录", delegate { OpenDriverFolder(); }));
            _menuMain.Items.Add(new ToolStripSeparator());
            _menuMain.Items.Add(MenuItem("复制 IP", delegate { CopyIp(); }));
            _menuMain.Items.Add(MenuItem("复制主机名", delegate { CopyHost(); }));
            _menuMain.Items.Add(MenuItem("复制型号", delegate { CopyModel(); }));
            _menuMain.Items.Add(new ToolStripSeparator());
            _menuMain.Items.Add(MenuItem("打开设备网页", delegate { OpenWeb(); }));
            _menuMain.Items.Add(MenuItem("导出 CSV", delegate { ExportCsv(); }));
            _lv.MouseDown += delegate(object s, MouseEventArgs me)
            {
                if (me.Button != MouseButtons.Right) return;
                ListViewItem it = _lv.GetItemAt(me.X, me.Y);
                if (it != null) { _lv.SelectedItems.Clear(); it.Selected = true; it.Focused = true; }
            };
            _lv.ContextMenuStrip = _menuMain;

            // ---------- 本机已安装打印机（下表） ----------
            _menuLocal = new ContextMenuStrip();
            _menuLocal.Items.Add(MenuItem("添加 USB 打印机…", delegate { ShowUsbAdd(); }));
            _menuLocal.Items.Add(new ToolStripSeparator());
            _menuLocal.Items.Add(MenuItem("查看打印机属性", delegate
            {
                LocalPrinter p = RequireLocal();
                if (p != null) ShowPrinterProps(p);
            }));
            _menuLocal.Items.Add(MenuItem("打印首选项…", delegate
            {
                LocalPrinter p = RequireLocal();
                if (p != null) ShowPrinterPrefs(p);
            }));
            _menuLocal.Items.Add(MenuItem("打开打印机网页", delegate
            {
                LocalPrinter p = RequireLocal();
                if (p == null) return;
                if (p.HostAddress.Length == 0)
                {
                    Msg.Show(this, "这台是本地/虚拟打印机，没有管理网页。\r\n只有 IP 队列才能打开网页。", "提示");
                    return;
                }
                try { System.Diagnostics.Process.Start("http://" + p.HostAddress + "/"); }
                catch (Exception ex) { Msg.Show(this, "无法打开：" + ex.Message); }
            }));
            _menuLocal.Items.Add(new ToolStripSeparator());
            _menuLocal.Items.Add(MenuItem("导出驱动", delegate { ExportLocalDriver(); }));
            _menuLocal.Items.Add(MenuItem("删除打印机…", delegate { DeleteLocalPrinter(); }));
            _menuLocal.Items.Add(MenuItem("删除打印机并卸载驱动…", delegate { DeleteLocalPrinterWithDriver(); }));
            _menuLocal.Items.Add(MenuItem("清理打印机驱动…", delegate { CleanPrinterDrivers(); }));
            _menuLocal.Items.Add(new ToolStripSeparator());
            _menuLocal.Items.Add(MenuItem("查看打印队列任务", delegate
            {
                LocalPrinter p = RequireLocal();
                if (p != null) ShowPrinterQueue(p);
            }));
            _menuLocal.Items.Add(MenuItem("清除所有打印任务…", delegate { ClearAllPrintJobs(); }));
            _menuLocal.Items.Add(new ToolStripSeparator());
            _menuLocal.Items.Add(MenuItem("打开系统打印机设置", delegate
            {
                Ui.OpenPrinterSettings();
            }));
            _lvLocal.MouseDown += delegate(object s, MouseEventArgs me)
            {
                if (me.Button != MouseButtons.Right) return;
                ListViewItem it = _lvLocal.GetItemAt(me.X, me.Y);
                if (it != null) { _lvLocal.SelectedItems.Clear(); it.Selected = true; it.Focused = true; }
            };
            _lvLocal.ContextMenuStrip = _menuLocal;
        }

        private static ToolStripMenuItem MenuItem(string text, EventHandler onClick)
        {
            ToolStripMenuItem mi = new ToolStripMenuItem(text);
            mi.Click += onClick;
            return mi;
        }

        private void OpenDriverFolder()
        {
            PrinterEntry e = RequireRow();
            if (e == null) return;
            string dir = InfTool.ResolveFolder(e);
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { Msg.Show(this, "打不开目录：" + ex.Message); }
        }

        private void CopyHost()
        {
            PrinterEntry e = RequireRow();
            if (e == null) return;
            if (e.Host.Length == 0) { SetStatus("这台设备没拿到主机名"); return; }
            try { Clipboard.SetText(e.Host); SetStatus("已复制主机名：" + e.Host); }
            catch { SetStatus("复制失败，请重试"); }
        }

        private void CopyModel()
        {
            PrinterEntry e = RequireRow();
            if (e == null) return;
            string m = e.ModelText;
            if (m.Length == 0) { SetStatus("这台设备没识别出型号"); return; }
            try { Clipboard.SetText(m); SetStatus("已复制型号：" + m); }
            catch { SetStatus("复制失败，请重试"); }
        }

        /// <summary>本机列表选中项，没选中就提示（避免点了没反应）</summary>
        private LocalPrinter RequireLocal()
        {
            LocalPrinter p = SelectedLocal();
            if (p == null)
            {
                SetStatus("请先在「本机已安装打印机」里选中一台");
                Msg.Show(this, "请先在下方「本机已安装打印机」列表里点选一台，再点这个功能。", "还没选中",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return p;
        }

        /// <summary>Windows 打印机属性对话框（printui.dll /p）</summary>
        private void ShowPrinterProps(LocalPrinter p)
        {
            try
            {
                System.Diagnostics.Process.Start("rundll32.exe",
                    "printui.dll,PrintUIEntry /p /n \"" + p.Name + "\"");
            }
            catch (Exception ex) { Msg.Show(this, "打不开属性对话框：" + ex.Message); }
        }

        /// <summary>打印首选项对话框（printui.dll /e）</summary>
        private void ShowPrinterPrefs(LocalPrinter p)
        {
            try
            {
                System.Diagnostics.Process.Start("rundll32.exe",
                    "printui.dll,PrintUIEntry /e /n \"" + p.Name + "\"");
            }
            catch (Exception ex) { Msg.Show(this, "打不开打印首选项：" + ex.Message); }
        }

        /// <summary>打开某台打印机的“查看正在打印什么”队列窗口</summary>
        private void ShowPrinterQueue(LocalPrinter p)
        {
            try
            {
                System.Diagnostics.Process.Start("rundll32.exe",
                    "printui.dll,PrintUIEntry /o /n \"" + p.Name + "\"");
            }
            catch (Exception ex) { Msg.Show(this, "打不开队列窗口：" + ex.Message); }
        }

        /// <summary>清空本机所有打印机的待打印任务</summary>
        private void ClearAllPrintJobs()
        {
            if (Msg.Show(this,
                    "会清空本机所有打印机的待打印任务（包括正在打印的作业）。\r\n\r\n" +
                    "如果有作业卡住删不掉，程序会重启一次打印服务（Print Spooler）来强制清空，\r\n" +
                    "重启期间正在打印的任务会中断。\r\n\r\n确定继续吗？",
                    "清除所有打印任务", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            string log = Path.Combine(Path.GetTempPath(), "printer_install", "cleanjobs.log");
            StringBuilder s = new StringBuilder();
            s.AppendLine("$ErrorActionPreference = 'Continue'");
            s.AppendLine("$logPath = " + Ps(log));
            s.AppendLine("function W([string]$s){ Add-Content -LiteralPath $logPath -Value $s -Encoding UTF8 }");
            s.AppendLine("try {");
            s.AppendLine("  [System.IO.File]::WriteAllText($logPath, '')");
            s.AppendLine("  $total = 0; $ok = 0; $fail = 0");
            s.AppendLine("  $jobs = @(Get-WmiObject -Class Win32_PrintJob -ErrorAction SilentlyContinue)");
            s.AppendLine("  W ('待打印作业 ' + $jobs.Count + ' 个，开始清理...')");
            s.AppendLine("  foreach ($j in $jobs) {");
            s.AppendLine("    $total++");
            s.AppendLine("    try {");
            s.AppendLine("      $j.Delete()");
            s.AppendLine("      $ok++");
            s.AppendLine("      W ('  已删除：' + $j.Name)");
            s.AppendLine("    } catch {");
            s.AppendLine("      $fail++");
            s.AppendLine("      W ('  删不掉：' + $j.Name + ' — ' + $_.Exception.Message)");
            s.AppendLine("    }");
            s.AppendLine("  }");
            s.AppendLine("  if ($total -eq 0) { W '所有打印机都没有待打印任务。' }");
            s.AppendLine("  if ($fail -gt 0) {");
            s.AppendLine("    W '还有删不掉的作业，正在重启打印服务强制清空...'");
            s.AppendLine("    try {");
            s.AppendLine("      Stop-Service -Name spooler -Force -ErrorAction Stop");
            s.AppendLine("      Start-Sleep -Milliseconds 800");
            s.AppendLine("      Remove-Item ($env:windir + '\\System32\\spool\\PRINTERS\\*') -Force -ErrorAction SilentlyContinue");
            s.AppendLine("      Start-Service -Name spooler -ErrorAction Stop");
            s.AppendLine("      W '打印服务已重启，队列已清空。'");
            s.AppendLine("    } catch { W ('重启打印服务失败：' + $_.Exception.Message) }");
            s.AppendLine("  }");
            s.AppendLine("  W ('合计处理 ' + $total + ' 个作业，成功删除 ' + $ok + ' 个。')");
            s.AppendLine("  W 'RESULT=OK'");
            s.AppendLine("} catch { W ('RESULT=FAIL:' + $_.Exception.Message) }");

            RunElevatedTask("清除所有打印任务", s.ToString(), "cleanjobs", delegate(bool ok, string text)
            {
                RefreshLocalAsync();
                if (!ok) return;
                int idx = text.IndexOf("合计处理", StringComparison.Ordinal);
                string summary = idx >= 0 ? text.Substring(idx).Trim() : "任务已清空。";
                Msg.Show(this, summary, "清除完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }


        private void SetStatus(string s)
        {
            if (InvokeRequired) { BeginInvoke((MethodInvoker)delegate { SetStatus(s); }); return; }
            _lblStatus.Text = s;
        }

        /// <summary>本机所有 IPv4 地址（用来从扫描范围里排除自己）</summary>
        internal static List<string> SelfIps()
        {
            List<string> list = new List<string>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                            list.Add(ua.Address.ToString());
                    }
                }
            }
            catch { }
            list.Add("127.0.0.1");
            return list;
        }

        private void StartScan()
        {
            string segText;
            string segErr;
            List<string> hosts = NetScan.ParseHosts(_txtSeg.Text, out segErr);
            bool manual = hosts != null && hosts.Count > 0;
            if (manual)
            {
                // 用用户自己填的范围
                segText = CleanSegText(_txtSeg.Text);
            }
            else
            {
                if (segErr != null && segErr.Length > 0)
                {
                    // 填错了就提示一下，然后按本机网段自动扫描，不卡住流程
                    Msg.Show(this, segErr, "扫描网段填写有误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                hosts = NetScan.GetScanHosts(out segText);
            }

            // 排除本机自己的 IP：本机打印服务也会占 515 端口，扫出来是噪音
            List<string> self = SelfIps();
            int removed = hosts.RemoveAll(delegate(string s) { return self.Contains(s); });

            // 不覆盖用户填写的网段，只在自动探测时回填本机网段（保持输入框可编辑）
            if (!manual) _txtSeg.Text = segText;

            _results.Clear();
            _lv.Items.Clear();
            _txtInfo.Clear();
            _stop = false;
            UpdatePill();

            RefreshLocalAsync();

            _btnScan.Enabled = false;
            _btnStop.Enabled = true;
            _btnExport.Enabled = false;
            _btnDriver.Enabled = false;
            SetStatus("正在扫描 " + hosts.Count + " 个地址的 9100 / 631 / 515 端口...");

            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

            Task.Factory.StartNew(delegate
            {
                List<PrinterEntry> found = Scanner.Scan(hosts, 128,
                    delegate(PrinterEntry e)
                    {
                        try { BeginInvoke((MethodInvoker)delegate { AddRow(e); }); }
                        catch { }
                    },
                    delegate(int d, int total)
                    {
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                SetStatus("扫描进度 " + d + " / " + total + "，已发现 " + _lv.Items.Count + " 台打印机");
                            });
                        }
                        catch { }
                    },
                    delegate { return _stop; });

                watch.Stop();

                BeginInvoke((MethodInvoker)delegate
                {
                    found.Sort(delegate (PrinterEntry a, PrinterEntry b) { return CompareIp(a.Ip, b.Ip); });
                    _results = found;
                    _lv.Items.Clear();
                    foreach (PrinterEntry e in found) AddRow(e);

                    _btnScan.Enabled = true;
                    _btnStop.Enabled = false;
                    _btnExport.Enabled = found.Count > 0;
                    RefreshLocalAsync();
                    if (_lv.Items.Count > 0)
                    {
                        _lv.Items[0].Selected = true;
                        _lv.Select();
                    }
                    SetStatus(_stop
                        ? "已停止，共发现 " + found.Count + " 台网络打印机（耗时 " + (watch.ElapsedMilliseconds / 1000.0).ToString("0.0") + " 秒）"
                        : "扫描完成，共发现 " + found.Count + " 台网络打印机（9100/631/515 端口开放，耗时 " + (watch.ElapsedMilliseconds / 1000.0).ToString("0.0") + " 秒）");
                    UpdatePill();

                    if (found.Count == 0 && !_stop)
                    {
                        Msg.Show(this,
                            "这台电脑所在的网段里，没有发现开放 9100 / 631 / 515 端口的设备。\r\n\r\n" +
                            "可以试试：\r\n" +
                            "· 确认打印机和电脑在同一网段（当前 " + segText + "）\r\n" +
                            "· 可直接在上方『扫描网段』框里填 192.168.1 或 192.168.1.0/24 后重新扫描\r\n" +
                            "· 打印机要在开机且联网状态，有些机器休眠时会关掉这些端口\r\n" +
                            "· 只支持 IP 打印机，走 WSD 的共享打印机扫不到",
                            "没扫到打印机", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                });
            });
        }

        /// <summary>去掉“扫描网段”框里程序追加的“(共 N 个地址)”后缀，只留用户填的网段</summary>
        private static string CleanSegText(string text)
        {
            string s = text == null ? "" : text.Trim();
            int bk = s.IndexOf('(');
            if (bk < 0) bk = s.IndexOf('（');
            if (bk >= 0) s = s.Substring(0, bk).Trim();
            return s;
        }

        private static int CompareIp(string a, string b)
        {
            string[] x = a.Split('.');
            string[] y = b.Split('.');
            for (int i = 0; i < 4; i++)
            {
                int n1 = int.Parse(x[i]);
                int n2 = int.Parse(y[i]);
                if (n1 != n2) return n1.CompareTo(n2);
            }
            return 0;
        }

        private void AddRow(PrinterEntry e)
        {
            ListViewItem it = new ListViewItem(e.Ip);
            it.SubItems.Add(e.Host);
            it.SubItems.Add(e.PortText);
            it.SubItems.Add(e.BrandText);
            it.SubItems.Add(e.ModelText);
            it.SubItems.Add(InstalledMark(e.Ip));
            it.SubItems.Add(e.Source);
            it.Tag = e;
            if (e.Model.Length == 0) it.ForeColor = Ui.Danger;
            _lv.Items.Add(it);
            // 已经按列头排过序时，新扫出来的一行也插到正确位置
            if (_sortCol >= 0 && _lv.ListViewItemSorter != null) _lv.Sort();
        }

        /// <summary>点击列头排序：同一列再点一次切换升/降序，表头显示 ▲/▼</summary>
        private void SortResults(int col)
        {
            if (_lv == null || col < 0 || col >= _lv.Columns.Count) return;
            if (_sortCol == col) _sortAsc = !_sortAsc;
            else { _sortCol = col; _sortAsc = true; }

            PrinterRowComparer cmp = new PrinterRowComparer();
            cmp.Column = _sortCol;
            cmp.Ascending = _sortAsc;
            _lv.BeginUpdate();
            _lv.ListViewItemSorter = cmp;
            _lv.Sort();
            _lv.EndUpdate();
            ListStyle.SetSort(_lv, _sortCol, _sortAsc);
            SetStatus("已按「" + _lv.Columns[_sortCol].Text + "」" + (_sortAsc ? "升序" : "降序") +
                "排列，共 " + _lv.Items.Count + " 台");
        }

        /// <summary>本机是否已经装过指向这个 IP 的打印队列</summary>
        private string InstalledMark(string ip)
        {
            List<LocalPrinter> hit = LocalPrinters.ForIp(_local, ip);
            if (hit.Count == 0) return "";
            if (hit.Count == 1) return "已装：" + hit[0].Name;
            return "已装 " + hit.Count + " 台（可能重复）";
        }

        /// <summary>后台读取本机打印机，读回来再刷界面（WMI 首次调用可能要几百毫秒）</summary>
        private void RefreshLocalAsync()
        {
            Task.Factory.StartNew(delegate
            {
                List<LocalPrinter> list;
                string err = null;
                try { list = LocalPrinters.Load(); }
                catch (Exception ex) { list = new List<LocalPrinter>(); err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        ApplyLocal(list);
                        if (err != null)
                        {
                            // 读不到时别让界面看起来像“空了”，要说清楚
                            if (_lblLocal != null)
                                _lblLocal.Text = "读取本机打印机失败：" + err;
                            SetStatus("读取本机打印机失败，可点「刷新」重试");
                        }
                    });
                }
                catch { }
            });
        }

        /// <summary>把读到的本机打印机填到右侧列表，并刷新主表的“本机已装”列</summary>
        private void ApplyLocal(List<LocalPrinter> list)
        {
            _local = list == null ? new List<LocalPrinter>() : list;

            if (_lvLocal != null)
            {
                // 刷新列表时记住当前选中项，重建后原样选回去（否则导出/清任务后刷新会把选中清掉，再点按钮就提示“还没选中”）
                string keepSel = null;
                try { if (_lvLocal.SelectedItems.Count > 0) keepSel = _lvLocal.SelectedItems[0].Text; } catch { }

                _lvLocal.BeginUpdate();
                _lvLocal.Items.Clear();
                ListViewItem restore = null;
                int netCount = 0;
                foreach (LocalPrinter p in _local)
                {
                    ListViewItem it = new ListViewItem(p.Name);
                    it.SubItems.Add(p.Driver);
                    it.SubItems.Add(p.AddrText);
                    it.SubItems.Add(p.IsDefault ? "默认" : (p.Offline ? "离线" : ""));
                    it.Tag = p;
                    if (p.HostAddress.Length > 0)
                    {
                        it.ForeColor = Ui.Ok;
                        netCount++;
                    }
                    _lvLocal.Items.Add(it);
                    if (keepSel != null && restore == null && p.Name == keepSel) restore = it;
                }
                _lvLocal.EndUpdate();
                try { _lvLocal.SelectedItems.Clear(); } catch { }
                if (restore != null)
                {
                    restore.Selected = true;
                    restore.Focused = true;
                    try { restore.EnsureVisible(); } catch { }
                }

                if (_lblLocal != null)
                    _lblLocal.Text = "本机 " + _local.Count + " 台 / IP 队列 " + netCount +
                        " 台（绿色）· 右键看属性/首选项，双击 IP 队列打开管理网页";
            }

            if (_lv != null)
            {
                foreach (ListViewItem it in _lv.Items)
                {
                    PrinterEntry e = it.Tag as PrinterEntry;
                    if (e == null || it.SubItems.Count < 6) continue;
                    it.SubItems[5].Text = InstalledMark(e.Ip);
                }
            }
        }

        private PrinterEntry Selected()
        {
            if (_lv.SelectedItems.Count == 0) return null;
            return _lv.SelectedItems[0].Tag as PrinterEntry;
        }

        private LocalPrinter SelectedLocal()
        {
            if (_lvLocal == null || _lvLocal.SelectedItems.Count == 0) return null;
            return _lvLocal.SelectedItems[0].Tag as LocalPrinter;
        }

        /// <summary>把字符串变成 PowerShell 单引号字面量</summary>
        internal static string Ps(string s)
        {
            return "'" + (s == null ? "" : s.Replace("'", "''")) + "'";
        }

        /// <summary>生成临时 ps1 + 日志，提权跑，跑完回调</summary>
        private void RunElevatedTask(string title, string script, string tagName, Action<bool, string> done)
        {
            string temp = Path.Combine(Path.GetTempPath(), "printer_install");
            string ps1 = Path.Combine(temp, tagName + ".ps1");
            string log = Path.Combine(temp, tagName + ".log");
            try
            {
                Directory.CreateDirectory(temp);
                try { if (File.Exists(log)) File.Delete(log); } catch { }
                File.WriteAllText(ps1, script, new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                Msg.Show(this, "无法写入临时脚本：" + ex.Message, "出错了");
                return;
            }

            using (OpsForm f = new OpsForm(title, ps1, log, done))
            {
                f.ShowDialog(this);
                if (done != null) done(f.Success, f.LogText);
            }
        }

        private void DeleteLocalPrinter()
        {
            LocalPrinter p = RequireLocal();
            if (p == null) return;

            string detail = "打印机：" + p.Name + "\r\n驱动：" + p.Driver + "\r\n端口：" + p.Port +
                (p.HostAddress.Length > 0 ? "   (" + p.HostAddress + ")" : "");
            string tip = "确定删除这台打印队列吗？\r\n\r\n" + detail +
                "\r\n\r\n· 队列会从 Windows 里移除\r\n· 如果这个端口上没有别的打印机了，端口会一起删掉\r\n· 驱动包本身不删，仍留在系统驱动库里\r\n\r\n需要管理员权限，会弹 UAC。";

            if (Msg.Show(this, tip, "删除打印机", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            string log = Path.Combine(Path.GetTempPath(), "printer_install", "uninstall.log");
            StringBuilder s = new StringBuilder();
            s.AppendLine("$ErrorActionPreference = 'Stop'");
            s.AppendLine("$logPath = " + Ps(log));
            s.AppendLine("function W([string]$s){ Add-Content -LiteralPath $logPath -Value $s -Encoding UTF8 }");
            s.AppendLine("try {");
            s.AppendLine("  [System.IO.File]::WriteAllText($logPath, '')");
            s.AppendLine("  W ('== 删除打印队列：' + " + Ps(p.Name) + ")");
            s.AppendLine("  $queue = " + Ps(p.Name));
            s.AppendLine("  $port = (Get-Printer -Name $queue -ErrorAction Stop).PortName");
            s.AppendLine("  W ('端口：' + $port)");
            s.AppendLine("  Remove-Printer -Name $queue -ErrorAction Stop");
            s.AppendLine("  W '打印队列已删除'");
            s.AppendLine("  $left = @(Get-WmiObject Win32_Printer -ErrorAction SilentlyContinue | Where-Object { $_.PortName -eq $port })");
            s.AppendLine("  if ($left.Count -gt 0) {");
            s.AppendLine("    W ('端口还被 ' + $left.Count + ' 台打印机使用，保留不删')");
            s.AppendLine("  } elseif ($port -match '^(COM|LPT)\\d+$' -or $port -match '^USB\\d+$' -or $port -like 'DOT4*' -or $port -eq 'PORTPROMPT:' -or $port -eq 'FILE:' -or $port -eq 'SHRFAX:' -or $port -like '*\\*') {");
            s.AppendLine("    W ('端口 ' + $port + ' 是系统/虚拟端口，保留')");
            s.AppendLine("  } else {");
            s.AppendLine("    $pt = Get-PrinterPort -Name $port -ErrorAction SilentlyContinue");
            s.AppendLine("    if ($null -eq $pt) { W '端口已不存在，跳过' }");
            s.AppendLine("    else { Remove-PrinterPort -Name $port -ErrorAction Stop; W ('端口已删除：' + $port) }");
            s.AppendLine("  }");
            s.AppendLine("  W 'RESULT=OK'");
            s.AppendLine("} catch { W ('RESULT=FAIL:' + $_.Exception.Message) }");

            RunElevatedTask("删除打印机 — " + p.Name, s.ToString(), "uninstall", delegate(bool ok, string text)
            {
                RefreshLocalAsync();
                if (ok)
                    Msg.Show(this, "已删除：" + p.Name + "\r\n\r\n端口 " + p.Port + " 的处理结果见日志。",
                        "删除完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        // ════════════════ 删除打印机 + 联动卸载驱动 / 清理孤立驱动 ════════════════

        /// <summary>删除打印队列并同时卸载它在系统驱动库里的驱动包（pnputil /delete-driver）。</summary>
        private void DeleteLocalPrinterWithDriver()
        {
            LocalPrinter p = RequireLocal();
            if (p == null) return;

            string tip = "删除打印队列并卸载驱动？\r\n\r\n打印机：" + p.Name + "\r\n驱动：" + p.Driver + "\r\n端口：" + p.Port +
                "\r\n\r\n· 队列与端口会被移除\r\n· 该驱动包也会从系统驱动库卸载（其他打印机若共用这个驱动会一起失效）\r\n" +
                "\r\n需要管理员权限，会弹 UAC。";
            if (Msg.Show(this, tip, "删除打印机并卸载驱动", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            string log = Path.Combine(Path.GetTempPath(), "printer_install", "uninstall_driver.log");
            StringBuilder s = new StringBuilder();
            s.AppendLine("$ErrorActionPreference = 'Continue'");
            s.AppendLine("$logPath = " + Ps(log));
            s.AppendLine("function W([string]$s){ Add-Content -LiteralPath $logPath -Value $s -Encoding UTF8 }");
            s.AppendLine("try {");
            s.AppendLine("  [System.IO.File]::WriteAllText($logPath, '')");
            s.AppendLine("  $queue = " + Ps(p.Name));
            s.AppendLine("  $q = Get-Printer -Name $queue -ErrorAction Stop");
            s.AppendLine("  $drvName = $q.DriverName");
            s.AppendLine("  $port = $q.PortName");
            s.AppendLine("  W ('打印队列：' + $queue)");
            s.AppendLine("  W ('驱动：' + $drvName + '　端口：' + $port)");
            s.AppendLine("  $inf = $null");
            s.AppendLine("  try { $d = Get-PrinterDriver -Name $drvName -ErrorAction Stop; $inf = $d.InfPath } catch { W ('读取驱动信息失败：' + $_.Exception.Message) }");
            s.AppendLine("  Remove-Printer -Name $queue -ErrorAction SilentlyContinue");
            s.AppendLine("  W '打印队列已删除'");
            s.AppendLine("  $left = @(Get-WmiObject Win32_Printer -ErrorAction SilentlyContinue | Where-Object { $_.PortName -eq $port })");
            s.AppendLine("  if ($left.Count -eq 0 -and -not ($port -match '^(COM|LPT)\\d+$' -or $port -match '^USB\\d+$' -or $port -like 'DOT4*' -or $port -eq 'PORTPROMPT:' -or $port -eq 'FILE:' -or $port -eq 'SHRFAX:' -or $port -like '*\\*')) {");
            s.AppendLine("    if (Get-PrinterPort -Name $port -ErrorAction SilentlyContinue) { Remove-PrinterPort -Name $port -ErrorAction SilentlyContinue; W ('端口已删除：' + $port) }");
            s.AppendLine("  }");
            s.AppendLine("  if (Get-PrinterDriver -Name $drvName -ErrorAction SilentlyContinue) {");
            s.AppendLine("    try { Remove-PrinterDriver -Name $drvName -ErrorAction Stop; W ('已移除驱动记录：' + $drvName) } catch { W ('驱动仍被引用，跳过移除记录：' + $_.Exception.Message) }");
            s.AppendLine("  }");
            s.AppendLine("  $base = $null");
            s.AppendLine("  if ($inf) { $base = [System.IO.Path]::GetFileName($inf); W ('驱动 INF：' + $inf) }");
            s.AppendLine("  $pub = $null; $orig = $null; $hit = $false");
            s.AppendLine("  $out = & pnputil.exe /enum-drivers 2>&1");
            s.AppendLine("  foreach ($ln in $out) {");
            s.AppendLine("    $t = [string]$ln");
            s.AppendLine("    if ($t -match '^(发布名称|Published Name)\\s*[:：]\\s*(\\S+)') { $pub = $matches[2] }");
            s.AppendLine("    elseif ($t -match '^(原始名称|Original Name)\\s*[:：]\\s*(\\S+)') {");
            s.AppendLine("      $orig = $matches[2]");
            s.AppendLine("      if ($base -and $orig -and ($orig -ieq $base) -and $pub) {");
            s.AppendLine("        W ('卸载驱动包：' + $pub + '（' + $orig + '）')");
            s.AppendLine("        & pnputil.exe /delete-driver $pub /uninstall /force 2>&1 | ForEach-Object { W ([string]$_) }");
            s.AppendLine("        $hit = $true");
            s.AppendLine("      }");
            s.AppendLine("    }");
            s.AppendLine("  }");
            s.AppendLine("  if (-not $hit) { W '驱动库里没有找到该驱动的 oem 包（可能是 Windows 内置驱动），已跳过卸载' }");
            s.AppendLine("  W 'RESULT=OK'");
            s.AppendLine("} catch { W ('RESULT=FAIL:' + $_.Exception.Message) }");

            RunElevatedTask("删除打印机并卸载驱动 — " + p.Name, s.ToString(), "uninstall", delegate(bool ok, string text)
            {
                RefreshLocalAsync();
                Fusion.OpsAudit.Write("打印", "删除打印机并卸载驱动", p.Name, ok, "驱动 " + p.Driver);
                if (ok)
                    Msg.Show(this, "已处理：" + p.Name + "\r\n\r\n驱动 " + p.Driver + " 的卸载结果见日志。",
                        "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        /// <summary>列出系统驱动库里的打印机类第三方驱动（oemNN.inf），勾选后批量卸载。</summary>
        private void CleanPrinterDrivers()
        {
            string outp = RunCapture("pnputil.exe", "/enum-drivers");
            List<string[]> rows = new List<string[]>();
            List<string> pubs = new List<string>();

            string pub = null, orig = null, provider = null, cls = null;
            foreach (string raw in outp.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                string t = raw.Trim();
                if (t.Length == 0)
                {
                    pub = null; orig = null; provider = null; cls = null;
                    continue;
                }
                int idx = t.IndexOf(':');
                if (idx <= 0 && t.IndexOf('：') > 0) idx = t.IndexOf('：');
                if (idx <= 0) continue;
                string key = t.Substring(0, idx).Trim();
                string val = t.Substring(idx + 1).Trim();
                if (key == "发布名称" || key == "Published Name") pub = val;
                else if (key == "原始名称" || key == "Original Name") orig = val;
                else if (key == "提供程序名称" || key == "Provider Name") provider = val;
                else if (key == "类名称" || key == "Class Name")
                {
                    cls = val;
                    bool isPrinter = cls.IndexOf("打印机", StringComparison.Ordinal) >= 0 ||
                                     cls.IndexOf("Printer", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isPrinter && pub != null)
                    {
                        pubs.Add(pub);
                        rows.Add(new string[] { pub, orig == null ? "" : orig, provider == null ? "" : provider, cls });
                    }
                }
            }

            if (rows.Count == 0)
            {
                Msg.Show(this, "驱动库里没有第三方打印机驱动包（全部是 Windows 内置驱动），无需清理。", "清理打印机驱动");
                return;
            }

            List<int> pick;
            using (Fusion.OpsPickForm f = new Fusion.OpsPickForm("清理打印机驱动",
                "系统驱动库里共有 " + rows.Count + " 个第三方打印机驱动包；卸载后对应机型的打印机需要重新安装驱动",
                "卸载选中",
                new string[] { "发布名称", "原始 INF", "提供程序", "类别" },
                new int[] { 120, 200, 220, 120 }, rows))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                pick = f.CheckedIndexes;
            }

            if (Msg.Show(this, "确定卸载选中的 " + pick.Count + " 个驱动包吗？\r\n\r\n卸载后正在使用这些驱动的打印机将无法打印，需要重新安装驱动。",
                "卸载打印机驱动", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

            string log2 = Path.Combine(Path.GetTempPath(), "printer_install", "clean_driver.log");
            StringBuilder s2 = new StringBuilder();
            s2.AppendLine("$ErrorActionPreference = 'Continue'");
            s2.AppendLine("$logPath = " + Ps(log2));
            s2.AppendLine("function W([string]$s){ Add-Content -LiteralPath $logPath -Value $s -Encoding UTF8 }");
            s2.AppendLine("[System.IO.File]::WriteAllText($logPath, '')");
            s2.AppendLine("$fail = 0");
            foreach (int i in pick)
            {
                s2.AppendLine("W ('== 卸载 ' + " + Ps(pubs[i]) + ")");
                s2.AppendLine("& pnputil.exe /delete-driver " + pubs[i] + " /uninstall /force 2>&1 | ForEach-Object { W ([string]$_) }");
                s2.AppendLine("if ($LASTEXITCODE -ne 0) { $fail++ }");
            }
            s2.AppendLine("if ($fail -eq 0) { W 'RESULT=OK' } else { W ('RESULT=FAIL:' + $fail + ' 个驱动未能卸载') }");

            RunElevatedTask("清理打印机驱动", s2.ToString(), "uninstall", delegate(bool ok, string text)
            {
                RefreshLocalAsync();
                Fusion.OpsAudit.Write("打印", "批量卸载打印机驱动", pick.Count + " 个", ok, "");
                if (ok) Msg.Show(this, "已卸载 " + pick.Count + " 个驱动包。\r\n\r\n若还有打印机依赖它们，请重新安装驱动。",
                    "清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        static string RunCapture(string file, string args)
        {
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(file, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                try { psi.StandardOutputEncoding = Encoding.GetEncoding(936); } catch { }
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit(30000);
                    return o + "\r\n" + e;
                }
            }
            catch (Exception ex) { return "读取失败：" + ex.Message; }
        }

        private void ExportLocalDriver()
        {
            LocalPrinter p = RequireLocal();
            if (p == null) return;

            string dir = InfTool.ModelFolder(p.Name, p.HostAddress);

            string log = Path.Combine(Path.GetTempPath(), "printer_install", "export.log");
            StringBuilder s = new StringBuilder();
            s.AppendLine("$ErrorActionPreference = 'Stop'");
            s.AppendLine("$logPath = " + Ps(log));
            s.AppendLine("function W([string]$s){ Add-Content -LiteralPath $logPath -Value $s -Encoding UTF8 }");
            s.AppendLine("try {");
            s.AppendLine("  [System.IO.File]::WriteAllText($logPath, '')");
            s.AppendLine("  $target = " + Ps(dir));
            s.AppendLine("  $queue = " + Ps(p.Name));
            s.AppendLine("  $p = Get-Printer -Name $queue -ErrorAction Stop");
            s.AppendLine("  $drvName = $p.DriverName");
            s.AppendLine("  W ('打印队列：' + $p.Name)");
            s.AppendLine("  W ('驱动名：' + $drvName)");
            s.AppendLine("  if (-not (Test-Path -LiteralPath $target)) { New-Item -ItemType Directory -Force -Path $target | Out-Null }");
            s.AppendLine("  $src = $null");
            s.AppendLine("  try {");
            s.AppendLine("    $d = Get-PrinterDriver -Name $drvName -ErrorAction Stop");
            s.AppendLine("    if ($d.InfPath -and (Test-Path -LiteralPath $d.InfPath)) { $src = Split-Path -Parent $d.InfPath; W ('驱动包目录：' + $src) }");
            s.AppendLine("  } catch { W ('读驱动注册信息失败：' + $_.Exception.Message) }");
            s.AppendLine("  if (-not $src) {");
            s.AppendLine("    W '注册表没给路径，改为扫描已安装驱动库...'");
            s.AppendLine("    $oems = @()");
            s.AppendLine("    $out = & pnputil.exe /enum-drivers 2>&1");
            s.AppendLine("    $cur = $null");
            s.AppendLine("    foreach ($line in $out) {");
            s.AppendLine("      $t = [string]$line");
            s.AppendLine("      if ($t -match '(发布名称|Published Name)\\s*:\\s*(\\S+\\.inf)') { $cur = $matches[2] }");
            s.AppendLine("      elseif ($t -match '(类名|Class Name)\\s*:\\s*Printer') { if ($cur) { $oems += $cur; $cur = $null } }");
            s.AppendLine("    }");
            s.AppendLine("    $repo = Join-Path $env:windir 'System32\\DriverStore\\FileRepository'");
            s.AppendLine("    foreach ($oem in $oems) {");
            s.AppendLine("      $infFull = Join-Path $env:windir ('INF\\' + $oem)");
            s.AppendLine("      if (-not (Test-Path -LiteralPath $infFull)) { continue }");
            s.AppendLine("      $txt = $null");
            s.AppendLine("      try { $txt = [System.IO.File]::ReadAllText($infFull) } catch { }");
            s.AppendLine("      if ($txt -and $txt.IndexOf($drvName, [StringComparison]::OrdinalIgnoreCase) -ge 0) {");
            s.AppendLine("        W ('驱动库里命中：' + $oem)");
            s.AppendLine("        $hit = Get-ChildItem -LiteralPath $repo -ErrorAction SilentlyContinue | Where-Object { $_.PSIsContainer -and $_.Name -like ($oem + '*') } | Select-Object -First 1");
            s.AppendLine("        if ($hit) { $src = $hit.FullName } else { $src = 'INFONLY:' + $infFull }");
            s.AppendLine("        break");
            s.AppendLine("      }");
            s.AppendLine("    }");
            s.AppendLine("  }");
            s.AppendLine("  if (-not $src) { throw '没找到本机驱动文件，可能是 Windows 内置驱动或 V4 驱动，请从厂商官网下载驱动包' }");
            s.AppendLine("  if ($src -like 'INFONLY:*') {");
            s.AppendLine("    $inf = $src.Substring(8)");
            s.AppendLine("    Copy-Item -LiteralPath $inf -Destination $target -Force");
            s.AppendLine("    W ('只找到系统里的 oem INF，已复制：' + (Split-Path -Leaf $inf))");
            s.AppendLine("  } else {");
            s.AppendLine("    Copy-Item -Path (Join-Path $src '*') -Destination $target -Recurse -Force -ErrorAction SilentlyContinue");
            s.AppendLine("  }");
            s.AppendLine("  $n = @(Get-ChildItem -LiteralPath $target -Recurse -ErrorAction SilentlyContinue | Where-Object { -not $_.PSIsContainer }).Count");
            s.AppendLine("  W ('已导出到：' + $target)");
            s.AppendLine("  W ('文件数：' + $n)");
            s.AppendLine("  if ($n -eq 0) { throw '复制后目录是空的，驱动文件可能受系统保护' }");
            s.AppendLine("  W 'RESULT=OK'");
            s.AppendLine("} catch { W ('RESULT=FAIL:' + $_.Exception.Message) }");

            RunElevatedTask("导出驱动 — " + p.Name, s.ToString(), "export", delegate(bool ok, string text)
            {
                RefreshLocalAsync();
                if (!ok) return;
                DialogResult r = Msg.Show(this,
                    "驱动已导出到：\r\n" + dir + "\r\n\r\n是否打开这个目录？",
                    "导出完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes)
                {
                    try { System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\""); } catch { }
                }
            });
        }

        private void ShowDetail()
        {
            PrinterEntry e = Selected();
            bool has = e != null;
            _btnDriver.Enabled = has;
            _btnInstall.Enabled = has;
            _btnCopy.Enabled = has;
            _btnOpen.Enabled = has;
            if (!has) { _txtInfo.Clear(); return; }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("IP: " + e.Ip + "    主机名: " + (e.Host.Length == 0 ? "(未获取)" : e.Host) +
                (e.Host.Length > 0 && e.HostSource.Length > 0 ? "  [" + e.HostSource + "]" : ""));
            sb.AppendLine("开放端口: " + e.PortText);
            sb.AppendLine("品牌: " + e.BrandText + "    型号: " + e.ModelText);
            sb.AppendLine("识别方式: " + e.Source);
            sb.AppendLine("SNMP 原始信息: " + (e.RawInfo.Length == 0 ? "(无)" : e.RawInfo));
            _txtInfo.Text = sb.ToString();
        }

        /// <summary>取选中行，没选中就明确提示，避免点了按钮毫无反应</summary>
        private PrinterEntry RequireRow()
        {
            PrinterEntry e = Selected();
            if (e == null)
            {
                SetStatus("请先在表格里点选一台打印机");
                Msg.Show(this, "请先在扫描结果里点选一台打印机（表格那一行），再点这个按钮。", "还没选中",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return e;
        }

        private void CopyIp()
        {
            PrinterEntry e = RequireRow();
            if (e == null) return;
            try { Clipboard.SetText(e.Ip); SetStatus("已复制 IP：" + e.Ip); }
            catch { SetStatus("复制失败，请重试"); }
        }

        private void OpenWeb()
        {
            PrinterEntry e = RequireRow();
            if (e == null) return;
            try { System.Diagnostics.Process.Start("http://" + e.Ip + "/"); }
            catch (Exception ex) { Msg.Show("无法打开：" + ex.Message); }
        }

        private void ShowDrivers()
        {
            PrinterEntry e = RequireRow();
            if (e == null) return;
            using (DriverForm f = new DriverForm(e)) f.ShowDialog(this);
        }

        private void ShowInstall()
        {
            PrinterEntry e = RequireRow();
            if (e == null) return;
            using (InstallForm f = new InstallForm(e)) f.ShowDialog(this);
        }

        /// <summary>添加 USB 打印机：打开 USB 设备检测与驱动安装窗口，关闭后刷新本机列表</summary>
        private void ShowUsbAdd()
        {
            using (UsbInstallForm f = new UsbInstallForm()) f.ShowDialog(this);
            RefreshLocalAsync();
        }

        private void ExportCsv()
        {
            if (_results.Count == 0)
            {
                SetStatus("还没有扫描结果");
                Msg.Show(this, "还没有可导出的结果，请先点「开始扫描」。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "CSV 文件|*.csv";
                dlg.FileName = "PrintScout_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".csv";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("IP,主机名,开放端口,品牌,型号,识别方式,SNMP原始信息");
                foreach (PrinterEntry e in _results)
                {
                    sb.AppendLine(string.Join(",", new string[]
                    {
                        Csv(e.Ip), Csv(e.Host), Csv(e.PortText), Csv(e.BrandText),
                        Csv(e.ModelText), Csv(e.Source), Csv(e.RawInfo)
                    }));
                }
                try
                {
                    File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                    SetStatus("已导出：" + dlg.FileName);
                }
                catch (Exception ex)
                {
                    SetStatus("导出失败");
                    Msg.Show(this, "写文件失败：" + ex.Message + "\r\n\r\n换个保存位置或文件名再试。", "导出 CSV");
                }
            }
        }

        private static string Csv(string s)
        {
            if (s == null) return "";
            if (s.IndexOfAny(new char[] { ',', '"', '\n', '\r' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }

    // ============================ 本机已装打印机 ============================

    public class LocalPrinter
    {
        public string Name = "";
        public string Driver = "";
        public string Port = "";
        public string HostAddress = "";
        public bool IsDefault;
        public bool Offline;

        /// <summary>有 IP 就显示 IP，否则显示端口名（虚拟打印机端口）</summary>
        public string AddrText
        {
            get { return HostAddress.Length > 0 ? HostAddress : Port; }
        }
    }

    public static class LocalPrinters
    {
        public static List<LocalPrinter> Load()
        {
            List<LocalPrinter> list = new List<LocalPrinter>();
            Dictionary<string, string> hostOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher("SELECT Name, HostAddress FROM Win32_TCPIPPrinterPort"))
                {
                    foreach (System.Management.ManagementObject mo in s.Get())
                    {
                        string n = Convert.ToString(mo["Name"]);
                        string h = Convert.ToString(mo["HostAddress"]);
                        if (!string.IsNullOrEmpty(n)) hostOf[n.Trim()] = h == null ? "" : h.Trim();
                    }
                }
            }
            catch { }

            try
            {
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher(
                        "SELECT Name, DriverName, PortName, Default, WorkOffline FROM Win32_Printer"))
                {
                    foreach (System.Management.ManagementObject mo in s.Get())
                    {
                        LocalPrinter p = new LocalPrinter();
                        p.Name = Convert.ToString(mo["Name"]);
                        p.Driver = Convert.ToString(mo["DriverName"]);
                        p.Port = Convert.ToString(mo["PortName"]);
                        object d = mo["Default"];
                        p.IsDefault = d != null && Convert.ToBoolean(d);
                        object o = mo["WorkOffline"];
                        p.Offline = o != null && Convert.ToBoolean(o);

                        string h;
                        if (!string.IsNullOrEmpty(p.Port) && hostOf.TryGetValue(p.Port.Trim(), out h))
                            p.HostAddress = h;

                        if (!string.IsNullOrEmpty(p.Name)) list.Add(p);
                    }
                }
            }
            catch { }

            return list;
        }

        public static List<LocalPrinter> ForIp(List<LocalPrinter> all, string ip)
        {
            List<LocalPrinter> r = new List<LocalPrinter>();
            if (all == null) return r;
            foreach (LocalPrinter p in all)
                if (p.HostAddress == ip) r.Add(p);
            return r;
        }
    }

    /// <summary>系统驱动库里已经安装好的打印机驱动（不依赖 INF 就能建队列）</summary>
    public class InstalledDriver
    {
        public string Name = "";
        public string Manufacturer = "";
        public string Platform = "";
        public string Ver = "";
        public string InfPath = "";

        public string Detail
        {
            get
            {
                string s = Manufacturer.Length > 0 ? Manufacturer : "厂商未知";
                if (Platform.Length > 0) s += "  ·  " + Platform;
                if (Ver.Length > 0) s += "  ·  V" + Ver;
                return s;
            }
        }

        public override string ToString()
        {
            return Name + "    " + Detail;
        }
    }

    public static class InstalledDrivers
    {
        /// <summary>枚举本机驱动库里已安装的打印机驱动（Win32_PrinterDriver，和 Get-PrinterDriver 同源）</summary>
        public static List<InstalledDriver> Load()
        {
            List<InstalledDriver> list = new List<InstalledDriver>();
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try
            {
                // 注意：Win32_PrinterDriver 没有 Manufacturer 属性，写进 SELECT 会被判为无效查询
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher(
                        "SELECT Name, DriverPath, SupportedPlatform, Version FROM Win32_PrinterDriver"))
                {
                    foreach (System.Management.ManagementObject mo in s.Get())
                    {
                        string full = Convert.ToString(mo["Name"]);
                        string name = BaseName(full);
                        if (name.Length == 0 || seen.ContainsKey(name)) continue;
                        seen[name] = true;

                        InstalledDriver d = new InstalledDriver();
                        d.Name = name;
                        d.Platform = (Convert.ToString(mo["SupportedPlatform"]) ?? "").Trim();
                        d.Ver = (Convert.ToString(mo["Version"]) ?? "").Trim();
                        d.InfPath = (Convert.ToString(mo["DriverPath"]) ?? "").Trim();
                        BrandInfo b = BrandDb.Match(name);
                        d.Manufacturer = b == null ? "" : b.Name;
                        list.Add(d);
                    }
                }
            }
            catch { }

            list.Sort(delegate(InstalledDriver a, InstalledDriver b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        /// <summary>Win32_PrinterDriver 里的 Name 形如 "HP LaserJet 1020,3,Windows x64"，取逗号前的驱动名</summary>
        public static string BaseName(string full)
        {
            if (string.IsNullOrEmpty(full)) return "";
            Match m = Regex.Match(full, @"^(.*?),\s*\d+\s*,[^,]*$");
            if (m.Success) return m.Groups[1].Value.Trim();
            return full.Trim();
        }

        /// <summary>按型号给驱动打个分，用于自动选中最像的那一个</summary>
        public static InstalledDriver Best(List<InstalledDriver> all, string model)
        {
            if (all == null || all.Count == 0) return null;
            BrandInfo target = BrandDb.Match(model);
            InstalledDriver best = all[0];
            int bestScore = int.MinValue;
            foreach (InstalledDriver d in all)
            {
                int s = InfTool.Score(d.Name, model);
                if (d.Platform.Length > 0 && d.Platform.IndexOf("x64", StringComparison.OrdinalIgnoreCase) >= 0) s += 20;
                if (target != null && target.En != null && target.En.Length > 0)
                {
                    BrandInfo b = BrandDb.Match(d.Name);
                    if (b != null && b.En == target.En) s += 60;
                }
                if (s > bestScore) { bestScore = s; best = d; }
            }
            return best;
        }
    }

    // ============================ INF 与安装 ============================

    public class InfInfo
    {
        public string Path = "";
        public string FileName = "";
        public string RelPath = "";
        public int ArchScore = 0;
        public List<string> Models = new List<string>();

        public override string ToString()
        {
            string tag = ArchScore >= 100 ? " [x64]" : (ArchScore <= -50 ? " [ARM64]" : "");
            return (RelPath.Length > 0 ? RelPath : FileName) + tag + "    (" + Models.Count + " 个型号)";
        }
    }

    public static class InfTool
    {
        /// <summary>exe 同级的驱动包根目录</summary>
        public static string DriverRoot
        {
            get { return Path.Combine(Application.StartupPath, "打印机驱动"); }
        }

        public static string SafeName(string model, string ip)
        {
            string name = (model == null ? "" : model).Trim();
            if (name.Length == 0) name = "未识别_" + ip;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim(' ', '.');
            if (name.Length == 0) name = "驱动包";
            if (name.Length > 60) name = name.Substring(0, 60);
            return name;
        }

        /// <summary>“品牌 + 型号”的目录名，主界面与安装窗口共用，保证一致</summary>
        public static string FolderFor(PrinterEntry e)
        {
            string name = (e.Model == null ? "" : e.Model).Trim();
            if (name.Length == 0) name = "未识别_" + e.Ip;
            if (e.Brand != null && !string.IsNullOrEmpty(e.Brand.En) && e.Model.Length > 0)
                name = e.Brand.En + " " + name;
            return Path.Combine(DriverRoot, SafeName(name, e.Ip));
        }

        public static string ModelFolder(string model, string ip)
        {
            return Path.Combine(DriverRoot, SafeName(model, ip));
        }

        /// <summary>
        /// 真正要用的驱动目录：兼容“有品牌前缀”和“只有型号”两种命名，
        /// 哪个存在（且含 INF）就用哪个
        /// </summary>
        public static string ResolveFolder(PrinterEntry e)
        {
            string withBrand = FolderFor(e);
            string plain = ModelFolder(e.Model, e.Ip);

            if (HasInf(plain)) return plain;
            if (HasInf(withBrand)) return withBrand;
            if (Directory.Exists(plain)) return plain;
            if (Directory.Exists(withBrand)) return withBrand;
            return withBrand;
        }

        public static bool HasInf(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            try { return Directory.GetFiles(dir, "*.inf", SearchOption.AllDirectories).Length > 0; }
            catch { return false; }
        }

        public static List<InfInfo> Scan(string dir, int maxFiles)
        {
            List<InfInfo> list = new List<InfInfo>();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return list;
            try
            {
                string[] files = Directory.GetFiles(dir, "*.inf", SearchOption.AllDirectories);
                foreach (string f in files)
                {
                    InfInfo info = new InfInfo();
                    info.Path = f;
                    info.FileName = Path.GetFileName(f);
                    info.RelPath = f.Substring(dir.Length).TrimStart('\\');
                    info.ArchScore = ArchOf(info.RelPath);
                    try { ParseModels(f, info.Models); } catch { }
                    list.Add(info);
                    if (list.Count >= maxFiles) break;
                }
            }
            catch { }

            // x64 优先、ARM64 最后；同架构下型号多的靠前
            list.Sort(delegate (InfInfo a, InfInfo b)
            {
                if (a.ArchScore != b.ArchScore) return b.ArchScore.CompareTo(a.ArchScore);
                return b.Models.Count.CompareTo(a.Models.Count);
            });
            return list;
        }

        private static int ArchOf(string rel)
        {
            string s = (rel == null ? "" : rel).ToLowerInvariant();
            if (s.IndexOf("arm64", StringComparison.Ordinal) >= 0) return -60;
            if (s.IndexOf("x64", StringComparison.Ordinal) >= 0) return 100;
            if (s.IndexOf("amd64", StringComparison.Ordinal) >= 0) return 100;
            if (s.IndexOf("x86", StringComparison.Ordinal) >= 0) return 20;
            return 0;
        }

        public static void ParseModels(string path, List<string> models)
        {
            string text = ReadText(path);
            if (text == null) return;

            string[] lines = text.Split(new string[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
            string section = "";
            HashSet<string> seen = new HashSet<string>();
            Regex rx = new Regex("^\\s*\"([^\"]{2,120})\"\\s*=");

            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith(";")) continue;
                if (line.StartsWith("["))
                {
                    section = line.Trim('[', ']', ' ', '\t');
                    continue;
                }
                if (section.Equals("Strings", StringComparison.OrdinalIgnoreCase)) continue;
                if (section.Equals("Manufacturer", StringComparison.OrdinalIgnoreCase)) continue;

                Match m = rx.Match(line);
                if (!m.Success) continue;
                string name = m.Groups[1].Value.Trim();
                if (name.Length < 2) continue;
                if (name.IndexOf('%') >= 0) continue;
                if (name.StartsWith(".")) continue;
                if (seen.Add(name)) models.Add(name);
            }
        }

        private static string ReadText(string path)
        {
            try
            {
                byte[] head = new byte[3];
                using (FileStream fs = File.OpenRead(path)) fs.Read(head, 0, 3);
                if (head[0] == 0xFF && head[1] == 0xFE) return File.ReadAllText(path, Encoding.Unicode);
                if (head[0] == 0xFE && head[1] == 0xFF) return File.ReadAllText(path, Encoding.BigEndianUnicode);
                if (head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return File.ReadAllText(path, Encoding.UTF8);
                return File.ReadAllText(path, Encoding.Default);
            }
            catch { return null; }
        }

        /// <summary>设备型号与 INF 型号名的匹配分，越高越像</summary>
        public static int Score(string infModel, string deviceModel)
        {
            if (string.IsNullOrEmpty(infModel) || string.IsNullOrEmpty(deviceModel)) return 0;
            string a = infModel.ToLowerInvariant();
            string b = deviceModel.ToLowerInvariant();
            int score = 0;
            if (a.Contains(b)) score += 100;

            foreach (string t in Regex.Split(deviceModel, "[^0-9A-Za-z]+"))
            {
                if (t.Length < 3) continue;
                if (a.Contains(t.ToLowerInvariant())) score += 12;
            }
            return score;
        }

        /// <summary>驱动目录不存在时自动建出来</summary>
        public static string EnsureFolder(string model, string ip)
        {
            string dir = ModelFolder(model, ip);
            try { Directory.CreateDirectory(dir); } catch { }
            return dir;
        }
    }

    // ============================ 驱动包（zip / exe / cab / inf） ============================

    /// <summary>
    /// 让「选驱动」这一步可以直接挑厂商给的压缩包：
    ///   .zip  → 解压到临时目录后找 INF
    ///   .exe  → 先判断是不是 ZIP 自解压包，是就把内嵌 ZIP 抠出来解压（不运行它）
    ///   .cab  → 用系统 expand.exe 展开
    ///   .inf  → 直接取所在目录
    /// 解压出来的目录都放在 %TEMP%\PrintScout_Driver 下，退出后可随时清掉。
    /// </summary>
    internal static class DriverPack
    {
        public static string TempRoot
        {
            get { return Path.Combine(Path.GetTempPath(), "PrintScout_Driver"); }
        }

        /// <summary>弹出选择：默认选驱动包文件，取消后改走「选已解压文件夹」的老路子</summary>
        public static bool Pick(IWin32Window owner, string current, out string dir, out string note)
        {
            dir = null;
            note = null;
            bool hadFile = false;
            using (OpenFileDialog fd = new OpenFileDialog())
            {
                fd.Title = "选择驱动包（.zip / .exe / .cab / .inf）—— 取消则改选已解压的文件夹";
                fd.Filter = "驱动包 (*.zip;*.exe;*.cab;*.inf)|*.zip;*.exe;*.cab;*.inf|" +
                            "压缩包 (*.zip;*.cab)|*.zip;*.cab|" +
                            "自解压/安装包 (*.exe)|*.exe|" +
                            "INF 文件 (*.inf)|*.inf|所有文件 (*.*)|*.*";
                try
                {
                    if (File.Exists(current)) fd.InitialDirectory = Path.GetDirectoryName(current);
                    else if (Directory.Exists(current)) fd.InitialDirectory = current;
                }
                catch { }

                DialogResult r = fd.ShowDialog(owner);
                if (r == DialogResult.OK)
                {
                    hadFile = true;
                    System.Windows.Forms.Cursor oldCursor = System.Windows.Forms.Cursor.Current;
                    try
                    {
                        System.Windows.Forms.Cursor.Current = Cursors.WaitCursor;
                        string msg;
                        dir = Prepare(fd.FileName, out msg);
                        if (msg != null) note = msg;
                    }
                    finally { System.Windows.Forms.Cursor.Current = oldCursor; }

                    if (dir == null)
                    {
                        if (note == null) note = "没能从这个文件里读出驱动。";
                        Msg.Show(owner, note, "读不出驱动");
                        return false;
                    }
                    return true;
                }
            }
            if (hadFile) return false;

            // 用户取消 → 说明可能想选文件夹
            string picked = Fusion.Dlg.PickFolder(owner, "选择已解压的驱动文件夹（里面要有 .inf 文件）", current);
            if (picked == null) return false;
            dir = picked;
            return true;
        }

        /// <summary>把用户选的路径统一变成「含 INF 的目录」；失败返回 null 并给出说明</summary>
        public static string Prepare(string path, out string note)
        {
            note = null;
            try
            {
                if (string.IsNullOrEmpty(path)) return null;
                path = path.Trim().Trim('"');
                if (Directory.Exists(path)) return path;
                if (!File.Exists(path)) { note = "路径不存在：" + path; return null; }

                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".inf") return Path.GetDirectoryName(path);

                string work;
                if (ext == ".zip") work = ExtractZip(path, out note);
                else if (ext == ".cab") work = ExpandCab(path, out note);
                else if (ext == ".exe") work = ExtractSfx(path, out note);
                else
                {
                    note = "不支持的驱动包类型：" + ext + "\r\n请选择 .zip / .exe / .cab / .inf，或解压后选文件夹。";
                    return null;
                }
                if (work == null) return null;

                int n = 0;
                try { n = Directory.GetFiles(work, "*.inf", SearchOption.AllDirectories).Length; }
                catch { }
                if (n == 0)
                    note = "驱动包已解压到临时目录，但里面没有 .inf 文件：\r\n" + work +
                           "\r\n（有些厂商包只是在线安装器，需要先运行它把驱动下载/解压出来）";
                return work;
            }
            catch (Exception ex)
            {
                note = "读取驱动包失败：" + ex.Message;
                return null;
            }
        }

        static string NewTempDir()
        {
            string d = Path.Combine(TempRoot,
                DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Guid.NewGuid().ToString("N").Substring(0, 4));
            Directory.CreateDirectory(d);
            return d;
        }

        /// <summary>解压 zip（手工逐项解，避免 .NET 对非 UTF-8 文件名的兼容问题）</summary>
        static string ExtractZip(string zip, out string note)
        {
            note = null;
            string dir = NewTempDir();
            try
            {
                using (System.IO.Compression.ZipArchive z = System.IO.Compression.ZipFile.OpenRead(zip))
                {
                    foreach (System.IO.Compression.ZipArchiveEntry e in z.Entries)
                    {
                        string rel = (e.FullName ?? "").Replace('/', '\\').TrimStart('\\');
                        if (rel.Length == 0) continue;
                        if (rel.IndexOf(':') >= 0 || rel.Contains("..")) continue;   // 防目录穿越
                        string target = Path.Combine(dir, rel);
                        if (e.Name.Length == 0)
                        {
                            Directory.CreateDirectory(target);
                            continue;
                        }
                        string parent = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                        using (Stream es = e.Open())
                        using (FileStream os = File.Create(target))
                            es.CopyTo(os);
                    }
                }
                return dir;
            }
            catch (Exception ex)
            {
                note = "解压 zip 失败：" + ex.Message;
                return null;
            }
        }

        /// <summary>用系统自带的 expand.exe 展开 cab</summary>
        static string ExpandCab(string cab, out string note)
        {
            note = null;
            string dir = NewTempDir();
            try
            {
                string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "expand.exe");
                if (!File.Exists(exe)) exe = "expand.exe";
                System.Diagnostics.ProcessStartInfo si = new System.Diagnostics.ProcessStartInfo(exe,
                    "-F:* \"" + cab + "\" \"" + dir + "\"");
                si.UseShellExecute = false;
                si.CreateNoWindow = true;
                si.RedirectStandardOutput = true;
                si.RedirectStandardError = true;
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(si))
                {
                    string outText = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit(60000);
                    if (p.ExitCode != 0)
                    {
                        note = "cab 解压失败（expand.exe 返回 " + p.ExitCode + "）：\r\n" + outText.Trim();
                        return null;
                    }
                }
                return dir;
            }
            catch (Exception ex)
            {
                note = "cab 解压失败：" + ex.Message;
                return null;
            }
        }

        /// <summary>自解压 exe：只在文件里找 ZIP 签名，抠出来解压，绝不运行这个 exe</summary>
        static string ExtractSfx(string exe, out string note)
        {
            note = null;
            try
            {
                using (FileStream fs = File.OpenRead(exe))
                {
                    int probe = (int)Math.Min(fs.Length, 32L * 1024 * 1024);
                    byte[] head = new byte[probe];
                    int read = 0;
                    while (read < probe)
                    {
                        int n = fs.Read(head, read, probe - read);
                        if (n <= 0) break;
                        read += n;
                    }

                    int idx = IndexOf(head, read, new byte[] { 0x50, 0x4B, 0x03, 0x04 });   // PK\3\4
                    if (idx < 0)
                    {
                        if (IndexOf(head, read, new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C }) >= 0)
                            note = "这是 7-Zip 自解压驱动包，程序不能直接解压里面的 INF。\r\n" +
                                   "请双击运行它，把驱动解压到一个文件夹，再用「选择」挑那个文件夹（或其中的 .inf）。";
                        else
                            note = "这个 exe 不是 ZIP 自解压包，不能直接读出 INF（程序不会去运行它）。\r\n" +
                                   "请双击运行它，把驱动解压/安装到一个文件夹，再用「选择」挑那个文件夹。";
                        return null;
                    }

                    // 把 ZIP 段连同尾部目录一起拷成临时 zip：包内偏移是相对 ZIP 起点，拷贝后即可正常读取
                    string tmpZip = Path.Combine(NewTempDir(), "pack.zip");
                    using (FileStream outFs = File.Create(tmpZip))
                    {
                        fs.Position = idx;
                        byte[] buf = new byte[81920];
                        int n;
                        while ((n = fs.Read(buf, 0, buf.Length)) > 0) outFs.Write(buf, 0, n);
                    }
                    return ExtractZip(tmpZip, out note);
                }
            }
            catch (Exception ex)
            {
                note = "读取自解压包失败：" + ex.Message;
                return null;
            }
        }

        static int IndexOf(byte[] data, int len, byte[] pat)
        {
            int last = len - pat.Length;
            for (int i = 0; i <= last; i++)
            {
                if (data[i] != pat[0]) continue;
                bool hit = true;
                for (int j = 1; j < pat.Length; j++)
                {
                    if (data[i + j] != pat[j]) { hit = false; break; }
                }
                if (hit) return i;
            }
            return -1;
        }
    }

    // ============================ USB 打印机 ============================

    public class UsbPrinter
    {
        public string Name = "";
        public string Description = "";
        public string Manufacturer = "";
        public string InstanceId = "";
        public string HardwareId = "";
        public string Status = "";
        public string Service = "";
        public string QueueName = "";
        public string PortName = "";
        public string PortHint = "";
        public int ErrorCode;
        public bool GenericBridge;

        public string StatusText
        {
            get
            {
                if (QueueName.Length > 0) return "已安装";
                string n = ((Name ?? "") + " " + (Description ?? "")).ToLowerInvariant();
                if (ErrorCode == 28 || n.Contains("未知") || n.Contains("unknown")) return "缺少驱动";
                if (ErrorCode != 0) return "状态异常(" + ErrorCode + ")";
                if (Status.Length > 0 && !Status.Equals("OK", StringComparison.OrdinalIgnoreCase)) return Status;
                return "已就绪";
            }
        }

        public string ShortId
        {
            get
            {
                string s = HardwareId ?? "";
                if (s.Length > 46) s = s.Substring(0, 46) + "…";
                return s;
            }
        }

        public override string ToString() { return Name; }
    }

    public static class UsbPrinters
    {
        /// <summary>枚举当前通过 USB 连接的打印设备（含驱动未装、显示为未知设备的机器）</summary>
        public static List<UsbPrinter> Load()
        {
            List<UsbPrinter> raw = new List<UsbPrinter>();
            List<LocalPrinter> queues = new List<LocalPrinter>();
            try { queues = LocalPrinters.Load(); } catch { }

            try
            {
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher(
                        "SELECT Name, Description, Manufacturer, Status, PNPClass, PNPDeviceID, Service, ConfigManagerErrorCode FROM Win32_PnPEntity"))
                {
                    foreach (System.Management.ManagementObject mo in s.Get())
                    {
                        string id = Convert.ToString(mo["PNPDeviceID"]);
                        if (string.IsNullOrEmpty(id)) continue;
                        string up = id.ToUpperInvariant();
                        bool isUsbPrint = up.StartsWith("USBPRINT\\");
                        bool isUsb = up.StartsWith("USB\\");
                        if (!isUsbPrint && !isUsb) continue;

                        string cls = Convert.ToString(mo["PNPClass"]) ?? "";
                        string svc = Convert.ToString(mo["Service"]) ?? "";
                        bool svcUsb = svc.Equals("usbprint", StringComparison.OrdinalIgnoreCase);
                        bool clsPrinter = cls.Equals("Printer", StringComparison.OrdinalIgnoreCase);
                        if (!(isUsbPrint || clsPrinter || svcUsb)) continue;

                        UsbPrinter p = new UsbPrinter();
                        string name = CleanText(Convert.ToString(mo["Name"]));
                        string desc = CleanText(Convert.ToString(mo["Description"]));
                        p.Name = name.Length > 0 ? name : (desc.Length > 0 ? desc : (isUsbPrint ? "USB 打印机" : "USB 打印设备"));
                        p.Description = desc;
                        p.Manufacturer = CleanText(Convert.ToString(mo["Manufacturer"]));
                        p.InstanceId = id;
                        p.Service = svc;
                        p.Status = Convert.ToString(mo["Status"]) ?? "";
                        try
                        {
                            object ec = mo["ConfigManagerErrorCode"];
                            p.ErrorCode = ec == null ? 0 : Convert.ToInt32(ec);
                        }
                        catch { p.ErrorCode = 0; }
                        p.GenericBridge = svcUsb && !isUsbPrint;
                        p.HardwareId = ExtractHwId(id);
                        // USBPRINT\...\7&xxxx&0&USB001 这种实例 ID 末尾就带着该设备对应的 USB 端口
                        Match pm = Regex.Match(id, "(?i)&(USB\\d+)$");
                        if (pm.Success) p.PortHint = pm.Groups[1].Value.ToUpperInvariant();
                        raw.Add(p);
                    }
                }
            }
            catch { }

            // 如果系统已经识别出真正的 USBPRINT 设备，就不再显示只负责桥接的“USB 打印支持”父设备
            bool hasChild = false;
            foreach (UsbPrinter p in raw)
                if (p.InstanceId.ToUpperInvariant().StartsWith("USBPRINT\\")) { hasChild = true; break; }

            List<UsbPrinter> list = new List<UsbPrinter>();
            foreach (UsbPrinter p in raw)
            {
                if (hasChild && p.GenericBridge) continue;

                LocalPrinter hit = null;
                foreach (LocalPrinter q in queues)
                {
                    if (!IsUsbPort(q.Port)) continue;
                    if (string.Equals(q.Name, p.Name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(q.Driver, p.Name, StringComparison.OrdinalIgnoreCase))
                    { hit = q; break; }
                }
                if (hit == null && p.Name.IndexOf("打印支持", StringComparison.Ordinal) < 0 && p.Name.IndexOf("Printing Support", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    string pn = p.Name.ToLowerInvariant();
                    if (pn.Length >= 3)
                    {
                        foreach (LocalPrinter q in queues)
                        {
                            if (!IsUsbPort(q.Port)) continue;
                            string qn = (q.Name ?? "").ToLowerInvariant();
                            if (qn.Length >= 3 && (qn.Contains(pn) || pn.Contains(qn))) { hit = q; break; }
                        }
                    }
                }
                if (hit != null) { p.QueueName = hit.Name; p.PortName = hit.Port; }
                list.Add(p);
            }
            return list;
        }

        private static string CleanText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Regex.Replace(s, "\\s+", " ").Trim();
        }

        private static string ExtractHwId(string id)
        {
            int bs = id.IndexOf('\\');
            int be = bs >= 0 ? id.IndexOf('\\', bs + 1) : -1;
            if (bs >= 0 && be > bs) return id.Substring(bs + 1, be - bs - 1);
            return id;
        }

        public static bool IsUsbPort(string port)
        {
            if (string.IsNullOrEmpty(port)) return false;
            string s = port.Trim().ToUpperInvariant();
            return Regex.IsMatch(s, @"^USB\d+") || s.StartsWith("DOT4");
        }

        /// <summary>从注册表读系统已有的 USB 打印机端口（USB001、USB002…）</summary>
        public static List<string> UsbPorts()
        {
            List<string> list = new List<string>();
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Ports"))
                {
                    if (k != null)
                    {
                        foreach (string n in k.GetValueNames())
                            if (Regex.IsMatch(n, @"^USB\d+$", RegexOptions.IgnoreCase)) list.Add(n);
                    }
                }
            }
            catch { }
            list.Sort(delegate(string a, string b)
            {
                return PortNumber(a).CompareTo(PortNumber(b));
            });
            return list;
        }

        private static int PortNumber(string port)
        {
            Match m = Regex.Match(port ?? "", @"(\d+)$");
            int n;
            return m.Success && int.TryParse(m.Groups[1].Value, out n) ? n : int.MaxValue;
        }

        /// <summary>按设备名在“打印机驱动”目录里找最像的驱动文件夹，找不到就返回驱动根目录</summary>
        public static string GuessDriverFolder(UsbPrinter d)
        {
            string root = InfTool.DriverRoot;
            if (d == null || !Directory.Exists(root)) return root;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); } catch { return root; }

            string name = (d.Name ?? "").ToLowerInvariant();
            string best = "";
            int bestScore = 0;
            foreach (string dir in dirs)
            {
                if (!InfTool.HasInf(dir)) continue;
                string nm = Path.GetFileName(dir);
                int sc = InfTool.Score(nm, d.Name);
                string a = nm.ToLowerInvariant();
                foreach (string tok in Regex.Split(name, "[^0-9a-z]+"))
                {
                    if (tok.Length < 2) continue;
                    if (a.Contains(tok)) sc += 8;
                }
                if (sc > bestScore) { bestScore = sc; best = dir; }
            }
            return bestScore >= 12 ? best : root;
        }

        /// <summary>默认打印队列名：直接用设备友好名称，去掉非法字符</summary>
        public static string DefaultQueueName(UsbPrinter d)
        {
            string s = d == null ? "" : (d.Name ?? "");
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, ' ');
            s = Regex.Replace(s, "\\s+", " ").Trim();
            if (s.Length == 0) s = "USB 打印机";
            if (s.Length > 60) s = s.Substring(0, 60).Trim();
            return s;
        }
    }

    /// <summary>“添加 USB 打印机”窗口：列出 USB 连接的打印设备，选驱动后一键安装</summary>
    public class UsbInstallForm : ChromeForm
    {
        private Panel _body;
        private ListView _lvDev;
        private Label _lblDevHint, _lblPort, _lblLocal, _lblLocalHint, _lblDir, _lblInfName, _lblModel;
        private RoundButton _btnRefreshDev, _btnBrowse, _btnOpenDir, _btnRescan, _btnInstall, _btnClose, _btnRefreshLocal;
        private TextBox _txtDir, _txtQueue, _txtLog;
        private ComboBox _cmbInf, _cmbDriver, _cmbLocal;
        private RadioButton _rbInstalled, _rbInf;
        private CheckBox _chkDefault, _chkTest;
        private List<UsbPrinter> _devs = new List<UsbPrinter>();
        private List<string> _ports = new List<string>();
        private List<InfInfo> _infs = new List<InfInfo>();
        private List<InstalledDriver> _localDrivers = new List<InstalledDriver>();
        private readonly List<Control> _infCtrls = new List<Control>();
        private readonly List<Control> _localCtrls = new List<Control>();
        private UsbPrinter _dev;
        private bool _loading;
        private bool _running;
        private System.Windows.Forms.Timer _timer;
        private System.Diagnostics.Stopwatch _watch;
        private System.Diagnostics.Process _proc;
        private string _logPath, _scriptPath;
        private long _logRead;
        private long _idleSince;     // 上次读到新日志的时间（卡顿看护）
        private int _stallStep;
        private long _exitTick;

        public UsbInstallForm()
        {
            Text = "添加 USB 打印机";
            Size = new Size(980, 820);
            MinimumSize = new Size(900, 720);
            StartPosition = FormStartPosition.CenterParent;
            Font = Ui.F(9F);
            BackColor = Ui.Bg;
            SetChromeButtons(true, false);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel topHost = new Panel { Dock = DockStyle.Top, Height = 78, Padding = new Padding(12, 8, 12, 0), BackColor = Ui.Bg };
            BannerPanel topBanner = new BannerPanel
            {
                Dock = DockStyle.Fill,
                Title = "添加 USB 打印机",
                Subtitle = "检测 USB 连接的打印机  ·  选择驱动  ·  一键安装"
            };
            topHost.Controls.Add(topBanner);

            Panel body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14) };
            body.BackColor = Ui.Card;
            body.Paint += delegate(object s, PaintEventArgs pe)
            {
                using (Pen p = new Pen(Ui.Border)) pe.Graphics.DrawRectangle(p, 0, 0, body.Width - 1, body.Height - 1);
            };
            _body = body;

            Label lbDev = new Label
            {
                Text = "USB 打印设备",
                AutoSize = true,
                Location = new Point(20, 16),
                Font = Ui.F(9.5F, FontStyle.Bold),
                ForeColor = Ui.Text,
                BackColor = Ui.Card
            };
            _btnRefreshDev = new RoundButton { Text = "刷新设备", Size = new Size(104, 30), Location = new Point(820, 10) };
            body.Controls.Add(lbDev);
            body.Controls.Add(_btnRefreshDev);

            _lvDev = new ListView
            {
                Location = new Point(20, 46),
                Size = new Size(900, 130),
                View = View.Details,
                MultiSelect = false,
                HideSelection = false,
                BackColor = Ui.Card,
                ForeColor = Ui.Text
            };
            _lvDev.Columns.Add("设备名称", 250);
            _lvDev.Columns.Add("状态", 100);
            _lvDev.Columns.Add("硬件标识", 210);
            _lvDev.Columns.Add("本机队列 / 厂商", 300);
            ListStyle.Apply(_lvDev);
            body.Controls.Add(_lvDev);

            _lblDevHint = new Label
            {
                AutoSize = false,
                Location = new Point(20, 184),
                Size = new Size(900, 22),
                Text = "正在检测 USB 打印机...",
                ForeColor = Ui.SubText,
                BackColor = Ui.Card,
                AutoEllipsis = true
            };
            body.Controls.Add(_lblDevHint);

            // ---------- 驱动来源 ----------
            body.Controls.Add(NewLabel("驱动来源", 20, 222));
            _rbInstalled = new RadioButton
            {
                Text = "本机已装驱动",
                Location = new Point(100, 219),
                AutoSize = true,
                ForeColor = Ui.Text,
                BackColor = Ui.Card
            };
            _rbInf = new RadioButton
            {
                Text = "本地 INF 驱动包",
                Location = new Point(222, 219),
                AutoSize = true,
                ForeColor = Ui.Text,
                BackColor = Ui.Card
            };
            body.Controls.Add(_rbInstalled);
            body.Controls.Add(_rbInf);

            // ---------- 方式一：本机驱动库 ----------
            _lblLocal = NewLabel("本机驱动", 20, 260);
            _cmbLocal = new ComboBox { Location = new Point(100, 256), Width = 600, DropDownStyle = ComboBoxStyle.DropDownList };
            _btnRefreshLocal = new RoundButton { Text = "刷新驱动库", Location = new Point(710, 254), Size = new Size(174, 28) };
            _lblLocalHint = new Label
            {
                AutoSize = false,
                Location = new Point(100, 294),
                Size = new Size(600, 34),
                Text = "用驱动库里已安装的打印机驱动，直接在该 USB 端口上建队列，不需要 INF。",
                ForeColor = Ui.SubText,
                BackColor = Ui.Card
            };
            body.Controls.Add(_lblLocal);
            body.Controls.Add(_cmbLocal);
            body.Controls.Add(_btnRefreshLocal);
            body.Controls.Add(_lblLocalHint);

            // ---------- 方式二：本地 INF 驱动包 ----------
            _lblDir = NewLabel("驱动目录", 20, 260);
            _txtDir = new TextBox { Location = new Point(100, 256), Width = 600, BackColor = Color.White, ForeColor = Ui.Text, BorderStyle = BorderStyle.FixedSingle };
            _btnBrowse = new RoundButton { Text = "选择...", Location = new Point(710, 254), Size = new Size(76, 28) };
            _btnOpenDir = new RoundButton { Text = "打开目录", Location = new Point(794, 254), Size = new Size(90, 28) };
            body.Controls.Add(_lblDir);
            body.Controls.Add(_txtDir);
            body.Controls.Add(_btnBrowse);
            body.Controls.Add(_btnOpenDir);

            _lblInfName = NewLabel("INF 文件", 20, 298);
            _cmbInf = new ComboBox { Location = new Point(100, 294), Width = 600, DropDownStyle = ComboBoxStyle.DropDownList };
            _btnRescan = new RoundButton { Text = "重新扫描", Location = new Point(710, 292), Size = new Size(174, 28) };
            body.Controls.Add(_lblInfName);
            body.Controls.Add(_cmbInf);
            body.Controls.Add(_btnRescan);

            _lblModel = NewLabel("驱动型号", 20, 336);
            _cmbDriver = new ComboBox { Location = new Point(100, 332), Width = 600, DropDownStyle = ComboBoxStyle.DropDown };
            body.Controls.Add(_lblModel);
            body.Controls.Add(_cmbDriver);

            _infCtrls.Add(_lblDir);
            _infCtrls.Add(_txtDir);
            _infCtrls.Add(_btnBrowse);
            _infCtrls.Add(_btnOpenDir);
            _infCtrls.Add(_lblInfName);
            _infCtrls.Add(_cmbInf);
            _infCtrls.Add(_btnRescan);
            _infCtrls.Add(_lblModel);
            _infCtrls.Add(_cmbDriver);

            _localCtrls.Add(_lblLocal);
            _localCtrls.Add(_cmbLocal);
            _localCtrls.Add(_btnRefreshLocal);
            _localCtrls.Add(_lblLocalHint);

            body.Controls.Add(NewLabel("打印机名", 20, 374));
            _txtQueue = new TextBox { Location = new Point(100, 370), Width = 600, BackColor = Color.White, ForeColor = Ui.Text, BorderStyle = BorderStyle.FixedSingle };
            body.Controls.Add(_txtQueue);

            body.Controls.Add(NewLabel("端口", 20, 412));
            _lblPort = new Label
            {
                AutoSize = true,
                Location = new Point(100, 412),
                ForeColor = Ui.SubText,
                BackColor = Ui.Card,
                Text = "安装时自动选择可用的 USB 端口"
            };
            body.Controls.Add(_lblPort);

            _chkDefault = new CheckBox { Text = "安装后设为默认打印机", Location = new Point(100, 442), AutoSize = true, ForeColor = Ui.Text, BackColor = Ui.Card };
            _chkTest = new CheckBox { Text = "安装后打印测试页", Location = new Point(280, 442), AutoSize = true, ForeColor = Ui.Text, BackColor = Ui.Card };
            body.Controls.Add(_chkDefault);
            body.Controls.Add(_chkTest);

            _txtLog = new TextBox
            {
                Location = new Point(20, 480),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                BackColor = Ui.Dark,
                ForeColor = Ui.DarkText,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9F)
            };
            body.Controls.Add(_txtLog);

            _btnInstall = new RoundButton
            {
                Text = "开始安装",
                Location = new Point(596, 700),
                Size = new Size(112, 34),
                FillColor = Ui.Primary,
                LineColor = Ui.Primary,
                TextColor = Color.White
            };
            _btnClose = new RoundButton { Text = "关闭", Location = new Point(716, 700), Size = new Size(90, 34) };
            body.Controls.Add(_btnInstall);
            body.Controls.Add(_btnClose);

            Body.Controls.Add(body);
            Body.Controls.Add(topHost);

            _btnRefreshDev.Click += delegate { RefreshDevices(); };
            _lvDev.SelectedIndexChanged += delegate { if (!_loading) OnDeviceChanged(); };
            _btnBrowse.Click += delegate { BrowseFolder(); };
            _btnOpenDir.Click += delegate { OpenFolder(); };
            _btnRescan.Click += delegate { Rescan(true); };
            _cmbInf.SelectedIndexChanged += delegate { OnInfChanged(); };
            _rbInstalled.CheckedChanged += delegate { SyncDriverSource(); };
            _rbInf.CheckedChanged += delegate { SyncDriverSource(); };
            _btnRefreshLocal.Click += delegate { ReloadInstalled(true); };
            _btnInstall.Click += delegate { StartInstall(); };
            _btnClose.Click += delegate { if (!_running || _stallStep >= 2) Close(); };

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 400;
            _timer.Tick += delegate { PumpLog(); };

            Shown += delegate
            {
                Ui.LightScroll(_lvDev);
                Ui.LightScroll(_txtLog);
                Ui.LightScroll(_txtDir);
                Ui.LightScroll(_txtQueue);
                RefreshDevices();
            };
            _rbInf.Checked = InfTool.HasInf(_txtDir.Text.Trim());
            _rbInstalled.Checked = !_rbInf.Checked;
            SyncDriverSource();
            ReflowSize();
            body.Resize += delegate { ReflowSize(); };
        }

        /// <summary>在「本机已装驱动」和「本地 INF 驱动包」两套输入之间切换</summary>
        private void SyncDriverSource()
        {
            bool local = _rbInstalled.Checked;
            foreach (Control c in _infCtrls) c.Visible = !local;
            foreach (Control c in _localCtrls) c.Visible = local;
            if (local && _localDrivers.Count == 0) ReloadInstalled(false);
        }

        /// <summary>后台读本机驱动库</summary>
        private void ReloadInstalled(bool report)
        {
            if (_running) return;
            string keep = _cmbLocal.SelectedItem == null ? "" : ((InstalledDriver)_cmbLocal.SelectedItem).Name;
            _btnRefreshLocal.Enabled = false;
            Task.Factory.StartNew(delegate
            {
                List<InstalledDriver> list;
                try { list = InstalledDrivers.Load(); }
                catch { list = new List<InstalledDriver>(); }
                try { BeginInvoke((MethodInvoker)delegate { ApplyInstalled(list, keep, report); }); }
                catch { }
            });
        }

        private void ApplyInstalled(List<InstalledDriver> list, string keep, bool report)
        {
            if (IsDisposed) return;
            _btnRefreshLocal.Enabled = true;
            _localDrivers = list ?? new List<InstalledDriver>();

            _cmbLocal.Items.Clear();
            foreach (InstalledDriver d in _localDrivers) _cmbLocal.Items.Add(d);

            if (_localDrivers.Count == 0)
            {
                _lblLocalHint.Text = "驱动库里没有读到已安装的打印机驱动，请切到「本地 INF 驱动包」安装。";
                if (report) Msg.Show(this, "本机驱动库里没有可用的打印机驱动。\r\n请切到「本地 INF 驱动包」方式安装驱动。", "提示");
                return;
            }

            _lblLocalHint.Text = "共 " + _localDrivers.Count + " 个已装驱动  ·  会用该驱动在 USB 端口上建队列，不需要 INF";

            int idx = -1;
            for (int i = 0; i < _localDrivers.Count; i++)
            {
                if (keep.Length > 0 && _localDrivers[i].Name.Equals(keep, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            }
            if (idx < 0)
            {
                InstalledDriver best = InstalledDrivers.Best(_localDrivers, _dev != null ? _dev.Name : "");
                if (best != null) idx = _localDrivers.IndexOf(best);
            }
            _cmbLocal.SelectedIndex = idx >= 0 ? idx : 0;
        }

        private void ReflowSize()
        {
            if (_txtLog == null || _txtLog.Parent == null || _body == null) return;
            int w = _body.ClientSize.Width;
            int fieldW = Math.Max(320, w - 20 - 100 - 178 - 10);
            _lvDev.Width = Math.Max(400, w - 40);
            if (_lvDev.Columns.Count >= 4)
            {
                int lastW = _lvDev.Width - 250 - 100 - 210 - 6;
                if (lastW < 160) lastW = 160;
                _lvDev.Columns[3].Width = lastW;
            }
            _lblDevHint.Width = Math.Max(400, w - 40);
            _btnRefreshDev.Left = w - 20 - _btnRefreshDev.Width;
            _txtDir.Width = fieldW;
            _cmbInf.Width = fieldW;
            _cmbDriver.Width = fieldW;
            _cmbLocal.Width = fieldW;
            _lblLocalHint.Width = fieldW;
            _txtQueue.Width = fieldW;
            _btnBrowse.Left = 100 + fieldW + 10;
            _btnOpenDir.Left = _btnBrowse.Right + 6;
            _btnRescan.Left = _btnBrowse.Left;
            _btnRescan.Width = _btnOpenDir.Right - _btnRescan.Left;
            _btnRefreshLocal.Left = _btnBrowse.Left;
            _btnRefreshLocal.Width = _btnOpenDir.Right - _btnRefreshLocal.Left;
            _btnClose.Left = w - 20 - _btnClose.Width;
            _btnInstall.Left = _btnClose.Left - 8 - _btnInstall.Width;
            _btnInstall.Top = _body.ClientSize.Height - 48;
            _btnClose.Top = _btnInstall.Top;
            _txtLog.Width = Math.Max(400, w - 40);
            _txtLog.Height = Math.Max(120, _btnInstall.Top - _txtLog.Top - 12);
        }

        private Label NewLabel(string text, int x, int y)
        {
            return new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = Ui.Text, BackColor = Ui.Card };
        }

        private UsbPrinter SelectedDevice()
        {
            if (_lvDev == null || _lvDev.SelectedItems.Count == 0) return null;
            return _lvDev.SelectedItems[0].Tag as UsbPrinter;
        }

        private void RefreshDevices()
        {
            if (_running) return;
            _btnRefreshDev.Enabled = false;
            _lblDevHint.Text = "正在检测 USB 打印机...";
            Task.Factory.StartNew(delegate
            {
                List<UsbPrinter> list;
                string err = null;
                try { list = UsbPrinters.Load(); }
                catch (Exception ex) { list = new List<UsbPrinter>(); err = ex.Message; }
                List<string> ports = UsbPrinters.UsbPorts();
                try
                {
                    BeginInvoke((MethodInvoker)delegate { ApplyDevices(list, ports, err); });
                }
                catch { }
            });
        }

        private void ApplyDevices(List<UsbPrinter> list, List<string> ports, string err)
        {
            if (IsDisposed) return;
            _btnRefreshDev.Enabled = true;
            _ports = ports ?? new List<string>();
            _devs = list ?? new List<UsbPrinter>();

            string keep = _dev != null ? _dev.InstanceId : null;
            _loading = true;
            try
            {
                _lvDev.BeginUpdate();
                _lvDev.Items.Clear();
                ListViewItem restore = null;
                foreach (UsbPrinter p in _devs)
                {
                    ListViewItem it = new ListViewItem(p.Name);
                    it.SubItems.Add(p.StatusText);
                    it.SubItems.Add(p.ShortId);
                    it.SubItems.Add(p.QueueName.Length > 0 ? ("已装：" + p.QueueName + " (" + p.PortName + ")") :
                        (p.Manufacturer.Length > 0 ? p.Manufacturer : p.Description));
                    it.Tag = p;
                    if (p.StatusText == "已安装") it.ForeColor = Ui.Ok;
                    else if (p.StatusText == "缺少驱动" || p.StatusText.StartsWith("状态异常")) it.ForeColor = Ui.Danger;
                    _lvDev.Items.Add(it);
                    if (keep != null && restore == null && p.InstanceId == keep) restore = it;
                }
                _lvDev.EndUpdate();
                try { _lvDev.SelectedItems.Clear(); } catch { }
                if (restore != null) { restore.Selected = true; restore.Focused = true; }
                else if (_lvDev.Items.Count > 0) { _lvDev.Items[0].Selected = true; _lvDev.Items[0].Focused = true; }
            }
            finally { _loading = false; }

            if (_devs.Count == 0)
            {
                _dev = null;
                _lblDevHint.Text = err != null ? ("检测 USB 设备出错：" + err) :
                    "没有检测到 USB 打印机：请确认打印机已开机，并用 USB 线直接插到这台电脑上，然后点“刷新设备”。";
                _btnInstall.Enabled = false;
                _txtLog.Text = "未检测到 USB 打印设备。\r\n\r\n排查建议：\r\n" +
                    "· USB 线要直接插到电脑的 USB 口（尽量别经过扩展坞/打印服务器）\r\n" +
                    "· 打印机开机后再插线，等 5~10 秒让 Windows 识别设备\r\n" +
                    "· 识别到设备后点右上角“刷新设备”";
                UpdatePortLabel();
            }
            else
            {
                _lblDevHint.Text = "共检测到 " + _devs.Count + " 台 USB 打印设备 · 选中一台并选好驱动后点“开始安装”";
                OnDeviceChanged();
            }
        }

        private void OnDeviceChanged()
        {
            UsbPrinter p = SelectedDevice();
            _dev = p;
            if (p == null)
            {
                _btnInstall.Enabled = false;
                return;
            }
            if (!_running) _btnInstall.Enabled = true;
            _txtDir.Text = UsbPrinters.GuessDriverFolder(p);
            _txtQueue.Text = UsbPrinters.DefaultQueueName(p);
            UpdatePortLabel();
            if (_rbInf.Checked)
            {
                Rescan(false);
            }
            else if (_localDrivers.Count > 0)
            {
                InstalledDriver best = InstalledDrivers.Best(_localDrivers, p.Name);
                if (best != null) _cmbLocal.SelectedItem = best;
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("已选择 USB 设备：" + p.Name);
            sb.AppendLine("  状态：" + p.StatusText + "    厂商：" + (p.Manufacturer.Length > 0 ? p.Manufacturer : "(未知)"));
            sb.AppendLine("  实例：" + p.InstanceId);
            if (p.QueueName.Length > 0) sb.AppendLine("  本机已装队列：" + p.QueueName + "（端口 " + p.PortName + "），如已装好可直接关闭本窗口。");
            sb.AppendLine();
            sb.Append(_txtLog.Text);
            _txtLog.Text = sb.ToString();
        }

        private void UpdatePortLabel()
        {
            if (_lblPort == null) return;
            if (_dev == null)
            {
                _lblPort.Text = "未选择设备";
                return;
            }
            if (_dev.QueueName.Length > 0 && _dev.PortName.Length > 0)
            {
                _lblPort.Text = "已安装在端口 " + _dev.PortName + "（如果重装，会在下面选择可用的 USB 端口）";
                return;
            }
            string hint = _dev.PortHint.Length > 0 ? ("设备对应端口 " + _dev.PortHint + " · ") : "";
            if (_ports == null || _ports.Count == 0)
                _lblPort.Text = hint + "当前系统还没有 USB 端口，安装时由系统自动识别分配（打印机需已开机并插好 USB 线）";
            else
                _lblPort.Text = hint + "安装时自动选择可用端口（当前系统 USB 端口：" + string.Join(" / ", _ports.ToArray()) + "）";
        }

        private void BrowseFolder()
        {
            // 可直接选厂商给的 .zip / .exe / .cab / .inf，也可以选已解压文件夹
            string dir, note;
            if (!DriverPack.Pick(this, _txtDir.Text, out dir, out note)) return;
            _txtDir.Text = dir;
            if (!string.IsNullOrEmpty(note)) _txtLog.AppendText("\r\n" + note + "\r\n");
            Rescan(true);
        }

        private void OpenFolder()
        {
            string dir = _txtDir.Text.Trim();
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { Msg.Show(this, "无法打开：" + ex.Message); }
        }

        private void Rescan(bool report)
        {
            if (_txtLog == null) return;
            string dir = _txtDir.Text.Trim();
            _infs = InfTool.Scan(dir, 200);

            _cmbInf.Items.Clear();
            foreach (InfInfo i in _infs) _cmbInf.Items.Add(i);

            string target = _dev != null ? _dev.Name : "";
            if (_infs.Count == 0)
            {
                _cmbDriver.Items.Clear();
                string setup = "";
                try
                {
                    string[] exes = Directory.GetFiles(dir, "Setup*.exe", SearchOption.AllDirectories);
                    int n = 0;
                    foreach (string s in exes)
                    {
                        if (n++ >= 3) break;
                        setup += "\r\n    " + s;
                    }
                }
                catch { }
                _txtLog.AppendText("\r\n在下面这个目录里没找到 .inf 文件：\r\n" + dir + "\r\n\r\n" +
                    "可以直接用「选择」挑厂商的 .zip / .exe 驱动包，程序会自己解压找 INF；\r\n" +
                    "也可以把解压后的驱动拷进这个目录，再点“重新扫描”。");
                if (setup.Length > 0)
                    _txtLog.AppendText("\r\n\r\n这个包里带的是厂商安装程序，也可以直接双击运行：" + setup);
                if (report)
                    Msg.Show(this, "该目录下没有 INF 文件：\r\n" + dir + "\r\n\r\n请直接选择厂商驱动包（.zip / .exe），或解压后的驱动文件夹（里面应有 .inf）。", "提示");
                return;
            }

            int bestIdx = 0;
            int bestScore = int.MinValue;
            for (int i = 0; i < _infs.Count; i++)
            {
                int s = 0;
                foreach (string m in _infs[i].Models) s = Math.Max(s, InfTool.Score(m, target));
                s += _infs[i].ArchScore * 2;
                if (s > bestScore) { bestScore = s; bestIdx = i; }
            }
            _cmbInf.SelectedIndex = bestIdx;
            _txtLog.AppendText("\r\n在 " + dir + " 找到 " + _infs.Count + " 个 INF 文件，已按设备型号自动匹配最合适的驱动。\r\n");
        }

        private void OnInfChanged()
        {
            InfInfo info = _cmbInf.SelectedItem as InfInfo;
            _cmbDriver.Items.Clear();
            if (info == null) return;
            foreach (string m in info.Models) _cmbDriver.Items.Add(m);

            string target = _dev != null ? _dev.Name : "";
            int bestIdx = -1;
            int bestScore = 0;
            for (int i = 0; i < info.Models.Count; i++)
            {
                int s = InfTool.Score(info.Models[i], target);
                if (s > bestScore) { bestScore = s; bestIdx = i; }
            }
            if (bestIdx >= 0) _cmbDriver.SelectedIndex = bestIdx;
            else if (info.Models.Count > 0) _cmbDriver.SelectedIndex = 0;
        }

        private void StartInstall()
        {
            if (_running) return;
            UsbPrinter dev = SelectedDevice();
            if (dev == null)
            {
                Msg.Show(this, "请先在上方「USB 打印设备」列表里点选一台打印机。\r\n如果列表是空的，请确认打印机已开机并插好 USB 线，再点“刷新设备”。", "提示");
                return;
            }
            bool local = _rbInstalled.Checked;
            InfInfo info = null;
            string driver;
            if (local)
            {
                InstalledDriver ld = _cmbLocal.SelectedItem as InstalledDriver;
                if (ld == null)
                {
                    Msg.Show(this, "请先选择本机已安装的打印机驱动。\r\n驱动库是空的就先点“刷新驱动库”，或切到「本地 INF 驱动包」安装驱动后再选。", "提示");
                    return;
                }
                driver = ld.Name;
            }
            else
            {
                info = _cmbInf.SelectedItem as InfInfo;
                if (info == null)
                {
                    Msg.Show(this, "请先选择 INF 文件。\r\n如果列表是空的，把厂商驱动包放到驱动目录后点“重新扫描”，也可以切到「本机已装驱动」直接复用已安装的驱动。", "提示");
                    return;
                }
                driver = _cmbDriver.Text.Trim();
                if (driver.Length == 0)
                {
                    Msg.Show(this, "请选择或填写驱动型号名。", "提示");
                    return;
                }
            }
            string queue = _txtQueue.Text.Trim();
            if (queue.Length == 0) queue = UsbPrinters.DefaultQueueName(dev);

            string temp = Path.Combine(Path.GetTempPath(), "printer_install");
            Directory.CreateDirectory(temp);
            _scriptPath = Path.Combine(temp, "usb_install.ps1");
            _logPath = Path.Combine(temp, "usb_install.log");

            string script = local
                ? BuildLocalScript(driver, queue, dev.Name, dev.InstanceId, dev.PortHint, _chkDefault.Checked, _chkTest.Checked)
                : BuildScript(info.Path, driver, queue, dev.Name, dev.InstanceId, dev.PortHint, _chkDefault.Checked, _chkTest.Checked);
            try { File.WriteAllText(_scriptPath, script, new UTF8Encoding(true)); }
            catch (Exception ex) { Msg.Show(this, "无法写入安装脚本：" + ex.Message); return; }

            try { if (File.Exists(_logPath)) File.Delete(_logPath); } catch { }
            _logRead = 0;
            _txtLog.Clear();
            AppendLog("正在请求管理员权限，请在弹窗中点【是】...\r\n");

            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(
                Application.ExecutablePath,
                "--ps-run \"" + _scriptPath + "\"");
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
            psi.WorkingDirectory = temp;

            try { _proc = System.Diagnostics.Process.Start(psi); }
            catch (System.ComponentModel.Win32Exception)
            {
                AppendLog("已取消提权，安装没有执行。\r\n");
                return;
            }
            catch (Exception ex)
            {
                Msg.Show(this, "无法启动安装进程：" + ex.Message);
                return;
            }

            _running = true;
            _btnInstall.Enabled = false;
            _btnClose.Enabled = false;
            _btnRefreshDev.Enabled = false;
            _watch = System.Diagnostics.Stopwatch.StartNew();
            _idleSince = Environment.TickCount;
            _stallStep = 0;
            _exitTick = 0;
            _timer.Start();
        }

        private void AppendLog(string text)
        {
            _txtLog.AppendText(text);
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.ScrollToCaret();
        }

        private void PumpLog()
        {
            if (_logPath == null) return;
            bool grew = false;
            try
            {
                if (File.Exists(_logPath))
                {
                    string all = File.ReadAllText(_logPath, Encoding.UTF8);
                    if (all.Length > _logRead)
                    {
                        string delta = all.Substring((int)Math.Min(_logRead, all.Length));
                        _logRead = all.Length;
                        AppendLog(delta);
                        grew = true;
                    }
                    if (all.IndexOf("RESULT=OK", StringComparison.Ordinal) >= 0) { Finish(true, all); return; }
                    if (all.IndexOf("RESULT=FAIL", StringComparison.Ordinal) >= 0) { Finish(false, all); return; }
                }
                else if (NoOutputTimeout())
                {
                    FinishNoOutput();
                    return;
                }
            }
            catch { }

            if (grew) { _idleSince = Environment.TickCount; _stallStep = 0; }
            WatchStall();
            WatchExit();
        }

        /// <summary>脚本长时间没新输出：给提示并放开【关闭】，不让窗口看起来像卡死</summary>
        private void WatchStall()
        {
            if (!_running || _watch == null) return;
            long idle = Environment.TickCount - _idleSince;
            if (_stallStep == 0 && idle > 20000)
            {
                _stallStep = 1;
                AppendLog("\r\n…打印后台仍在处理（部分驱动建队列时会联网探测设备，最长可能 1~2 分钟），请稍候…\r\n");
            }
            else if (_stallStep == 1 && idle > 45000)
            {
                _stallStep = 2;
                _btnClose.Enabled = true;
                AppendLog("…等待时间偏长，可以先点【关闭】；已建好的队列不会丢，稍后在“打印机和扫描仪”里看一眼即可。\r\n");
            }
            else if (_stallStep == 2 && idle > 240000)
            {
                _stallStep = 3;
                FinishUncertain();
            }
        }

        /// <summary>安装子进程已退出但没写结果：按队列实际状态判定</summary>
        private void WatchExit()
        {
            if (!_running || _proc == null) return;
            bool exited;
            try { exited = _proc.HasExited; } catch { return; }
            if (!exited) { _exitTick = 0; return; }
            if (_exitTick == 0) { _exitTick = Environment.TickCount; return; }
            if (Environment.TickCount - _exitTick < 1500) return;

            _timer.Stop();
            string log = "";
            try { if (File.Exists(_logPath)) log = File.ReadAllText(_logPath, Encoding.UTF8); } catch { }
            if (log.Length > _logRead)
            {
                AppendLog(log.Substring((int)_logRead));
                _logRead = log.Length;
            }
            if (log.IndexOf("RESULT=OK", StringComparison.Ordinal) >= 0) { Finish(true, log); return; }
            if (log.IndexOf("RESULT=FAIL", StringComparison.Ordinal) >= 0) { Finish(false, log); return; }
            FinishUncertain();
        }

        private void FinishUncertain()
        {
            if (!_running) return;
            _timer.Stop();
            _running = false;
            _btnInstall.Enabled = true;
            _btnClose.Enabled = true;
            _btnRefreshDev.Enabled = true;
            AppendLog("\r\n安装进程已结束，但没收到完成标记，正在核对打印机是否已创建…\r\n");

            string queue = _txtQueue.Text.Trim();
            Task.Factory.StartNew(delegate
            {
                bool ok = false;
                try { ok = QueueTool.Exists(queue); } catch { }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        if (ok)
                        {
                            AppendLog("已确认队列存在：" + queue + "  安装完成\r\n");
                            Msg.Show(this, "USB 打印机已创建！\r\n\r\n打印机名：" + queue +
                                "\r\n\r\n（脚本没回传完成标记，已按实际状态核对到队列存在，可直接使用）",
                                "安装完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            Msg.Show(this, "安装没有完成，打印后台也没有这台队列。\r\n\r\n常见原因：\r\n" +
                                "· 打印后台服务（Print Spooler）卡住：重启该服务后重试\r\n" +
                                "· 驱动与系统架构不符\r\n" +
                                "· 安全软件拦截了驱动注册\r\n\r\n详细过程见下方日志。",
                                "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    });
                }
                catch { }
            });
        }

        private bool NoOutputTimeout()
        {
            if (_watch == null) return false;
            if (_watch.ElapsedMilliseconds < 120000) return false;
            if (File.Exists(_logPath)) return false;
            try { if (_proc != null && !_proc.HasExited) return false; }
            catch { }
            return true;
        }

        private void FinishNoOutput()
        {
            _timer.Stop();
            if (_watch != null) _watch.Stop();
            _running = false;
            _btnInstall.Enabled = true;
            _btnClose.Enabled = true;
            _btnRefreshDev.Enabled = true;
            string tip = "未收到脚本输出，可能被安全软件拦截或未通过 UAC，请确认打印机连接后在管理员命令提示符下手动运行驱动安装";
            AppendLog("\r\n" + tip + "。\r\n");
            Msg.Show(this, tip + "。", "安装没有执行", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void Finish(bool ok, string log)
        {
            _timer.Stop();
            if (_watch != null) _watch.Stop();
            _running = false;
            _btnInstall.Enabled = true;
            _btnClose.Enabled = true;
            _btnRefreshDev.Enabled = true;

            if (ok)
            {
                string actual = _txtQueue.Text.Trim();
                int oi = log.IndexOf("RESULT=OK:", StringComparison.Ordinal);
                if (oi >= 0)
                {
                    string tail = log.Substring(oi + "RESULT=OK:".Length);
                    int nl = tail.IndexOfAny(new char[] { '\r', '\n' });
                    if (nl >= 0) tail = tail.Substring(0, nl);
                    tail = tail.Trim();
                    if (tail.Length > 0) actual = tail;
                }
                string sysName = "设置 → 蓝牙和其他设备 → 打印机和扫描仪";
                AppendLog("\r\n已完成。打印机应在“" + sysName + "”里出现。\r\n");
                DialogResult r = Msg.Show(this,
                    "安装成功！\r\n\r\n打印机名：" + actual +
                    "\r\n设备：" + (_dev != null ? _dev.Name : "") +
                    "\r\n\r\n是否现在打开“" + sysName + "”看看？",
                    "安装完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes) Ui.OpenPrinterSettings();
                RefreshDevices();
            }
            else
            {
                int idx = log.IndexOf("RESULT=FAIL", StringComparison.Ordinal);
                string reason = idx >= 0 ? log.Substring(idx) : "未知原因";
                Msg.Show(this,
                    "安装失败。\r\n\r\n" + reason + "\r\n\r\n详细过程见下方日志。常见原因：\r\n" +
                    "· INF 与系统架构不符（32 位驱动装到 64 位系统）\r\n" +
                    "· INF 里没有当前设备对应的型号段（可换一个 INF 或驱动型号再试）\r\n" +
                    "· USB 线没插好或打印机没开机，系统没有识别到设备\r\n" +
                    "· 该型号已装过同名驱动，需要先删除旧驱动",
                    "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static string Ps(string s)
        {
            return "'" + (s == null ? "" : s.Replace("'", "''")) + "'";
        }

        /// <summary>生成 USB 打印机安装脚本：先用 pnputil 把驱动绑定到 USB 设备（系统通常会自动建队列），没建出来再手动注册驱动并建队列</summary>
        public static string BuildScript(string inf, string driver, string queue, string deviceName, string instanceId, string preferPort, bool setDefault, bool testPage)
        {
            string t = @"
$ErrorActionPreference = 'Continue'
$logPath = @@LOG@@
$inf     = @@INF@@
$driver  = @@DRIVER@@
$queue   = @@QUEUE@@
$devName = @@DEVNAME@@
$devInst = @@DEVINST@@
$preferPort = @@PREFERPORT@@
$setDef  = @@SETDEF@@
$testPg  = @@TESTPG@@

$logDir = Split-Path -Parent $logPath
if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Force -Path $logDir | Out-Null }
[System.IO.File]::WriteAllText($logPath, '')
function W([string]$m) { Add-Content -LiteralPath $logPath -Value $m -Encoding UTF8 }
@@QHELPER@@

W ('=== 开始添加 USB 打印机 ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' ===')
W ('设备 : ' + $devName)
W ('实例 : ' + $devInst)
W ('INF  : ' + $inf)
W ('驱动 : ' + $driver)
W ('队列 : ' + $queue)
W ''

if (-not (Test-Path -LiteralPath $inf)) { W 'RESULT=FAIL:INF 文件不存在'; exit 1 }

W '[0/4] 检查是否已经装过同名 USB 队列...'
$existPort = ''
try { $existPort = [string](Get-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers\' + $queue) -Name Port -ErrorAction Stop).Port } catch { }
if ($existPort -match '^(USB\d+|DOT4)') {
    W ('队列已存在并在 USB 端口 ' + $existPort + ' 上：' + $queue + '，无需重复安装。')
    W ('RESULT=OK:' + $queue)
    exit 0
}

$before = @()
try {
    $before = @(Get-ChildItem -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers' -ErrorAction SilentlyContinue | ForEach-Object { $_.PSChildName })
} catch { W ('读取现有打印机列表失败：' + $_.Exception.Message) }

W '[1/4] 导入驱动包并绑定到 USB 设备（pnputil）...'
$pnOk = $false
try {
    $pn = & pnputil.exe /add-driver $inf /install 2>&1 | Out-String
    W $pn
    if ($LASTEXITCODE -eq 0 -or $LASTEXITCODE -eq 3010) { $pnOk = $true }
} catch { W ('pnputil /add-driver 失败: ' + $_.Exception.Message) }
if (-not $pnOk) {
    W '改用 pnputil -a -i 兼容模式再试一次...'
    try {
        $pn2 = & pnputil.exe -a $inf -i 2>&1 | Out-String
        W $pn2
        if ($LASTEXITCODE -eq 0 -or $LASTEXITCODE -eq 3010) { $pnOk = $true }
    } catch { W ('pnputil -a -i 失败: ' + $_.Exception.Message) }
}
if (-not $pnOk) {
    W '再试 pnputil -a 仅把驱动包加入驱动库...'
    try {
        $pn3 = & pnputil.exe -a $inf 2>&1 | Out-String
        W $pn3
        if ($LASTEXITCODE -eq 0 -or $LASTEXITCODE -eq 3010) { $pnOk = $true }
    } catch { W ('pnputil -a 失败: ' + $_.Exception.Message) }
}
if (-not $pnOk) { W 'pnputil 没有成功，继续尝试直接注册驱动并手动创建队列...' }

$created = ''
$tries = 1
if ($pnOk) { $tries = 15 }
for ($i = 0; $i -lt $tries -and -not $created; $i++) {
    Start-Sleep -Milliseconds 1000
    try {
        $now = @(Get-ChildItem -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers' -ErrorAction SilentlyContinue)
        foreach ($k in $now) {
            $nm = [string]$k.PSChildName
            if ($before -contains $nm) { continue }
            $pt = ''
            try { $pt = [string](Get-ItemProperty -LiteralPath $k.PSPath -Name Port -ErrorAction Stop).Port } catch { }
            if ($pt -match '^(USB\d+|DOT4)') { $created = $nm; break }
        }
    } catch { }
}

if ($created.Length -gt 0) {
    W ('[2/4] 系统已自动创建 USB 打印机队列：' + $created)
    if ($created -ne $queue -and $queue.Length -gt 0) {
        if (-not (Test-QueueReal $queue)) {
            try {
                Rename-Printer -Name $created -NewName $queue -ErrorAction Stop
                W ('已重命名为：' + $queue)
                $created = $queue
            } catch { W ('重命名失败，继续使用系统队列名：' + $_.Exception.Message) }
        } else {
            W ('目标名称已被其它队列占用，保留系统队列名：' + $created)
        }
    }
} else {
    W '[2/4] 系统没有自动创建队列，改为手动注册驱动并创建...'
    $regOk = $false
    if (Get-PrinterDriver -Name $driver -ErrorAction SilentlyContinue) { W '驱动已存在，跳过注册'; $regOk = $true }
    if (-not $regOk) {
        try { Add-PrinterDriver -Name $driver -InfPath $inf -ErrorAction Stop; W '驱动注册成功（方式一：指定 INF）'; $regOk = $true }
        catch { W ('方式一失败: ' + $_.Exception.Message) }
    }
    if (-not $regOk) {
        try { Add-PrinterDriver -Name $driver -ErrorAction Stop; W '驱动注册成功（方式二：按名称）'; $regOk = $true }
        catch { W ('方式二失败: ' + $_.Exception.Message) }
    }
    if (-not $regOk) { W 'RESULT=FAIL:驱动注册失败，见上面的报错'; exit 2 }

    W '[3/4] 查找可用的 USB 打印机端口...'
    $portName = ''
    $allPorts = @()
    try {
        $pk = Get-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Ports' -ErrorAction Stop
        $allPorts = @($pk.PSObject.Properties | Where-Object { $_.Name -match '^USB\d+$' } | ForEach-Object { $_.Name } | Sort-Object)
    } catch { }
    $used = @()
    try { $used = @(Get-Printer -ErrorAction SilentlyContinue | ForEach-Object { $_.PortName }) } catch { }
    $free = @($allPorts | Where-Object { $used -notcontains $_ })
    if ($preferPort.Length -gt 0 -and ($allPorts -contains $preferPort -or (Get-PrinterPort -Name $preferPort -ErrorAction SilentlyContinue))) { $portName = $preferPort }
    elseif ($free.Count -gt 0) { $portName = [string]$free[0] }
    elseif ($allPorts.Count -gt 0) { $portName = [string]$allPorts[0] }
    if ($portName.Length -eq 0) {
        try { Add-PrinterPort -Name 'USB001' -ErrorAction Stop; $portName = 'USB001'; W '已创建 USB001 端口' }
        catch { W ('创建 USB001 端口失败：' + $_.Exception.Message) }
    }
    if ($portName.Length -eq 0) {
        W 'RESULT=FAIL:没有找到可用的 USB 打印机端口（USB001 等）。请确认打印机已开机并插好 USB 线，等系统识别后再试'
        exit 3
    }
    W ('使用 USB 端口：' + $portName)

    W '[4/4] 创建打印机队列...'
    $okQueue = New-QueueSafe $queue $driver $portName
    if (-not $okQueue) {
        W 'RESULT=FAIL:创建打印机失败（打印后台没有返回，也没有查到该队列，详见上方日志）'
        exit 4
    }
    W ('打印机创建成功: ' + $queue + '  (端口 ' + $portName + ')')
    $created = $queue
}

if ($setDef -and $created.Length -gt 0) {
    try {
        $dp = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList ('printui.dll,PrintUIEntry /y /n ' + $dq + $created + $dq) -PassThru -WindowStyle Hidden
        if (-not $dp.WaitForExit(15000)) { try { $dp.Kill() } catch { } }
        W '已设为默认打印机'
    } catch { W ('设置默认打印机失败: ' + $_.Exception.Message) }
}

if ($testPg -and $created.Length -gt 0) {
    try {
        $tp = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList ('printui.dll,PrintUIEntry /k /n ' + $dq + $created + $dq) -PassThru -WindowStyle Hidden
        if (-not $tp.WaitForExit(20000)) { try { $tp.Kill() } catch { } }
        W '已发送测试页'
    } catch { W ('打印测试页失败: ' + $_.Exception.Message) }
}

W ''
W ('RESULT=OK:' + $created)
";
            return t.Replace("@@LOG@@", Ps(Path.Combine(Path.GetTempPath(), "printer_install", "usb_install.log")))
                    .Replace("@@QHELPER@@", QueueTool.PsHelper)
                    .Replace("@@INF@@", Ps(inf))
                    .Replace("@@DRIVER@@", Ps(driver))
                    .Replace("@@QUEUE@@", Ps(queue))
                    .Replace("@@DEVNAME@@", Ps(deviceName))
                    .Replace("@@DEVINST@@", Ps(instanceId))
                    .Replace("@@PREFERPORT@@", Ps(preferPort))
                    .Replace("@@SETDEF@@", setDefault ? "$true" : "$false")
                    .Replace("@@TESTPG@@", testPage ? "$true" : "$false");
        }

        /// <summary>
        /// 用本机驱动库里已安装的驱动在 USB 端口上建队列（不走 pnputil，也不需要 INF），
        /// 适合设备已连好、驱动也装过、只是缺打印队列的情况
        /// </summary>
        public static string BuildLocalScript(string driver, string queue, string deviceName, string instanceId, string preferPort, bool setDefault, bool testPage)
        {
            string t = @"
$ErrorActionPreference = 'Continue'
$logPath = @@LOG@@
$driver  = @@DRIVER@@
$queue   = @@QUEUE@@
$devName = @@DEVNAME@@
$devInst = @@DEVINST@@
$preferPort = @@PREFERPORT@@
$setDef  = @@SETDEF@@
$testPg  = @@TESTPG@@

$logDir = Split-Path -Parent $logPath
if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Force -Path $logDir | Out-Null }
[System.IO.File]::WriteAllText($logPath, '')
function W([string]$m) { Add-Content -LiteralPath $logPath -Value $m -Encoding UTF8 }
@@QHELPER@@

W ('=== 开始添加 USB 打印机（本机已装驱动）' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' ===')
W ('设备 : ' + $devName)
W ('实例 : ' + $devInst)
W ('驱动 : ' + $driver)
W ('队列 : ' + $queue)
W ''

$existPort = ''
try { $existPort = [string](Get-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Control\Print\Printers\' + $queue) -Name Port -ErrorAction Stop).Port } catch { }
if ($existPort -match '^(USB\d+|DOT4)') {
    W ('队列已存在并在 USB 端口 ' + $existPort + ' 上：' + $queue + '，无需重复安装。')
    W ('RESULT=OK:' + $queue)
    exit 0
}

W '[1/3] 检查本机驱动库...'
$d = $null
try { $d = Get-PrinterDriver -Name $driver -ErrorAction Stop } catch { }
if ($null -eq $d) {
    W 'RESULT=FAIL:本机驱动库里没有该驱动，请改用「本地 INF 驱动包」方式安装驱动后重试'
    exit 2
}
$driver = $d.Name
W ('使用本机驱动：' + $driver + '  厂商：' + $d.Manufacturer)

W '[2/3] 查找可用的 USB 打印机端口...'
$portName = ''
$allPorts = @()
try {
    $pk = Get-ItemProperty -Path 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Ports' -ErrorAction Stop
    $allPorts = @($pk.PSObject.Properties | Where-Object { $_.Name -match '^USB\d+$' } | ForEach-Object { $_.Name } | Sort-Object)
} catch { }
$used = @()
try { $used = @(Get-Printer -ErrorAction SilentlyContinue | ForEach-Object { $_.PortName }) } catch { }
$free = @($allPorts | Where-Object { $used -notcontains $_ })
if ($preferPort.Length -gt 0 -and ($allPorts -contains $preferPort -or (Get-PrinterPort -Name $preferPort -ErrorAction SilentlyContinue))) { $portName = $preferPort }
elseif ($free.Count -gt 0) { $portName = [string]$free[0] }
elseif ($allPorts.Count -gt 0) { $portName = [string]$allPorts[0] }
if ($portName.Length -eq 0) {
    try { Add-PrinterPort -Name 'USB001' -ErrorAction Stop; $portName = 'USB001'; W '已创建 USB001 端口' }
    catch { W ('创建 USB001 端口失败：' + $_.Exception.Message) }
}
if ($portName.Length -eq 0) {
    W 'RESULT=FAIL:没有找到可用的 USB 打印机端口（USB001 等）。请确认打印机已开机并插好 USB 线，等系统识别后再试'
    exit 3
}
W ('使用 USB 端口：' + $portName)

W '[3/3] 创建打印机队列...'
$okQueue = New-QueueSafe $queue $driver $portName
if (-not $okQueue) {
    W 'RESULT=FAIL:创建打印机失败（打印后台没有返回，也没有查到该队列，详见上方日志）'
    exit 4
}
W ('打印机创建成功: ' + $queue + '  (端口 ' + $portName + ')')

if ($setDef) {
    try {
        $dp = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList ('printui.dll,PrintUIEntry /y /n ' + $dq + $queue + $dq) -PassThru -WindowStyle Hidden
        if (-not $dp.WaitForExit(15000)) { try { $dp.Kill() } catch { } }
        W '已设为默认打印机'
    } catch { W ('设置默认打印机失败: ' + $_.Exception.Message) }
}

if ($testPg) {
    try {
        $tp = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList ('printui.dll,PrintUIEntry /k /n ' + $dq + $queue + $dq) -PassThru -WindowStyle Hidden
        if (-not $tp.WaitForExit(20000)) { try { $tp.Kill() } catch { } }
        W '已发送测试页'
    } catch { W ('打印测试页失败: ' + $_.Exception.Message) }
}

W ''
W ('RESULT=OK:' + $queue)
";
            return t.Replace("@@LOG@@", Ps(Path.Combine(Path.GetTempPath(), "printer_install", "usb_install.log")))
                    .Replace("@@QHELPER@@", QueueTool.PsHelper)
                    .Replace("@@DRIVER@@", Ps(driver))
                    .Replace("@@QUEUE@@", Ps(queue))
                    .Replace("@@DEVNAME@@", Ps(deviceName))
                    .Replace("@@DEVINST@@", Ps(instanceId))
                    .Replace("@@PREFERPORT@@", Ps(preferPort))
                    .Replace("@@SETDEF@@", setDefault ? "$true" : "$false")
                    .Replace("@@TESTPG@@", testPage ? "$true" : "$false");
        }
    }

    public class InstallForm : ChromeForm
    {
        private PrinterEntry _e;
        private TextBox _txtDir, _txtQueue, _txtLog;
        private ComboBox _cmbInf, _cmbDriver, _cmbLocal;
        private Label _lblPort, _lblLocal, _lblLocalHint, _lblDir, _lblInfName, _lblModel, _lblModelTip;
        private RadioButton _rbInstalled, _rbInf;
        private CheckBox _chkDefault, _chkTest;
        private Button _btnBrowse, _btnOpenDir, _btnRescan, _btnInstall, _btnClose;
        private RoundButton _btnRefreshLocal;
        private List<InfInfo> _infs = new List<InfInfo>();
        private List<InstalledDriver> _localDrivers = new List<InstalledDriver>();
        private readonly List<Control> _infCtrls = new List<Control>();
        private readonly List<Control> _localCtrls = new List<Control>();
        private System.Windows.Forms.Timer _timer;
        private System.Diagnostics.Stopwatch _watch;
        private System.Diagnostics.Process _proc;
        private string _logPath;
        private string _scriptPath;
        private bool _running;
        private long _logRead;
        private long _idleSince;     // 上次读到新日志的时间（卡顿看护）
        private int _stallStep;      // 0 正常 / 1 已提示缓慢 / 2 已放开关闭 / 3 已判定超时
        private long _exitTick;      // 子进程退出的时间

        public InstallForm(PrinterEntry e)
        {
            _e = e;
            Text = "安装打印机  —  " + e.Ip + "  " + e.ModelText;
            Size = new Size(960, 716);
            MinimumSize = new Size(960, 716);
            StartPosition = FormStartPosition.CenterParent;
            Font = Ui.F(9F);
            BackColor = Ui.Bg;
            SetChromeButtons(true, false);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel topHost = new Panel { Dock = DockStyle.Top, Height = 78, Padding = new Padding(12, 8, 12, 0), BackColor = Ui.Bg };
            BannerPanel topBanner = new BannerPanel
            {
                Dock = DockStyle.Fill,
                Title = "安装打印机",
                Subtitle = "目标设备：" + e.Ip + "    " + e.BrandText + "    " + e.ModelText
            };
            topHost.Controls.Add(topBanner);

            Panel body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14) };
            body.BackColor = Ui.Card;
            body.Paint += delegate(object s, PaintEventArgs pe)
            {
                using (Pen p = new Pen(Ui.Border)) pe.Graphics.DrawRectangle(p, 0, 0, body.Width - 1, body.Height - 1);
            };

            // ---------- 驱动来源 ----------
            body.Controls.Add(NewLabel("驱动来源", 0, 20));
            _rbInstalled = new RadioButton
            {
                Text = "本机已装驱动",
                Location = new Point(74, 17),
                AutoSize = true,
                ForeColor = Ui.Text,
                BackColor = Ui.Card
            };
            _rbInf = new RadioButton
            {
                Text = "本地 INF 驱动包",
                Location = new Point(196, 17),
                AutoSize = true,
                ForeColor = Ui.Text,
                BackColor = Ui.Card
            };
            body.Controls.Add(_rbInstalled);
            body.Controls.Add(_rbInf);

            // ---------- 方式一：直接用本机驱动库里的驱动 ----------
            _lblLocal = NewLabel("本机驱动", 0, 58);
            _cmbLocal = new ComboBox { Location = new Point(74, 54), Width = 620, DropDownStyle = ComboBoxStyle.DropDownList };
            _btnRefreshLocal = new RoundButton { Text = "刷新驱动库", Location = new Point(704, 52), Size = new Size(174, 28) };
            _lblLocalHint = new Label
            {
                Text = "使用系统驱动库里已安装的打印机驱动建队列，不需要再准备 INF；驱动库里没有的型号请改用右边的本地 INF 驱动包。",
                AutoSize = true,
                Location = new Point(74, 96),
                ForeColor = Ui.SubText,
                BackColor = Ui.Card
            };
            body.Controls.Add(_lblLocal);
            body.Controls.Add(_cmbLocal);
            body.Controls.Add(_btnRefreshLocal);
            body.Controls.Add(_lblLocalHint);

            // ---------- 方式二：本地 INF 驱动包 ----------
            _lblDir = NewLabel("驱动目录", 0, 58);
            _txtDir = new TextBox { Location = new Point(74, 54), Width = 620, BackColor = Color.White, ForeColor = Ui.Text, BorderStyle = BorderStyle.FixedSingle };
            _txtDir.Text = InfTool.ResolveFolder(e);
            _btnBrowse = new RoundButton { Text = "选择...", Location = new Point(704, 52), Size = new Size(76, 28) };
            _btnOpenDir = new RoundButton { Text = "打开目录", Location = new Point(788, 52), Size = new Size(90, 28) };
            body.Controls.Add(_lblDir);
            body.Controls.Add(_txtDir);
            body.Controls.Add(_btnBrowse);
            body.Controls.Add(_btnOpenDir);

            _lblInfName = NewLabel("INF 文件", 0, 96);
            _cmbInf = new ComboBox { Location = new Point(74, 92), Width = 620, DropDownStyle = ComboBoxStyle.DropDownList };
            _btnRescan = new RoundButton { Text = "重新扫描", Location = new Point(704, 90), Size = new Size(174, 28) };
            body.Controls.Add(_lblInfName);
            body.Controls.Add(_cmbInf);
            body.Controls.Add(_btnRescan);

            _lblModel = NewLabel("驱动型号", 0, 134);
            _cmbDriver = new ComboBox { Location = new Point(74, 130), Width = 620, DropDownStyle = ComboBoxStyle.DropDown };
            body.Controls.Add(_lblModel);
            body.Controls.Add(_cmbDriver);
            _lblModelTip = new Label
            {
                Text = "← 从 INF 解析出的型号名",
                AutoSize = true,
                Location = new Point(704, 134),
                ForeColor = Ui.SubText,
                BackColor = Ui.Card
            };
            body.Controls.Add(_lblModelTip);

            _infCtrls.Add(_lblDir);
            _infCtrls.Add(_txtDir);
            _infCtrls.Add(_btnBrowse);
            _infCtrls.Add(_btnOpenDir);
            _infCtrls.Add(_lblInfName);
            _infCtrls.Add(_cmbInf);
            _infCtrls.Add(_btnRescan);
            _infCtrls.Add(_lblModel);
            _infCtrls.Add(_cmbDriver);
            _infCtrls.Add(_lblModelTip);

            _localCtrls.Add(_lblLocal);
            _localCtrls.Add(_cmbLocal);
            _localCtrls.Add(_btnRefreshLocal);
            _localCtrls.Add(_lblLocalHint);

            body.Controls.Add(NewLabel("打印机名", 0, 172));
            _txtQueue = new TextBox { Location = new Point(74, 168), Width = 620, BackColor = Color.White, ForeColor = Ui.Text, BorderStyle = BorderStyle.FixedSingle };
            _txtQueue.Text = BuildQueueName(e);
            body.Controls.Add(_txtQueue);

            body.Controls.Add(NewLabel("端口", 0, 206));
            string portName = BuildPortName();
            _lblPort = new Label
            {
                Text = portName + "   →   实际连接地址 " + e.Ip + ":9100（端口名只是标签，换 IP 不受影响）",
                AutoSize = true,
                Location = new Point(74, 206),
                ForeColor = Ui.SubText
            };
            body.Controls.Add(_lblPort);

            _chkDefault = new CheckBox { Text = "安装后设为默认打印机", Location = new Point(74, 234), AutoSize = true, ForeColor = Ui.Text };
            _chkTest = new CheckBox { Text = "安装后打印测试页", Location = new Point(254, 234), AutoSize = true, ForeColor = Ui.Text };
            body.Controls.Add(_chkDefault);
            body.Controls.Add(_chkTest);

            _txtLog = new TextBox
            {
                Location = new Point(12, 266),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                BackColor = Ui.Dark,
                ForeColor = Ui.DarkText,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9F)
            };
            body.Controls.Add(_txtLog);

            _btnInstall = new RoundButton
            {
                Text = "开始安装",
                Location = new Point(596, 555),
                Size = new Size(110, 34),
                FillColor = Ui.Primary,
                LineColor = Ui.Primary,
                TextColor = Color.White
            };
            _btnClose = new RoundButton { Text = "关闭", Location = new Point(716, 555), Size = new Size(90, 34) };
            body.Controls.Add(_btnInstall);
            body.Controls.Add(_btnClose);

            Body.Controls.Add(body);
            Body.Controls.Add(topHost);

            _btnBrowse.Click += delegate { BrowseFolder(); };
            _btnOpenDir.Click += delegate { OpenFolder(); };
            _btnRescan.Click += delegate { Rescan(true); };
            _cmbInf.SelectedIndexChanged += delegate { OnInfChanged(); };
            _rbInstalled.CheckedChanged += delegate { SyncDriverSource(); };
            _rbInf.CheckedChanged += delegate { SyncDriverSource(); };
            _btnRefreshLocal.Click += delegate { ReloadInstalled(true); };
            _btnInstall.Click += delegate { StartInstall(); };
            _btnClose.Click += delegate { if (!_running || _stallStep >= 2) Close(); };

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 400;
            _timer.Tick += delegate { PumpLog(); };

            Shown += delegate { Ui.LightScroll(_txtLog); Ui.LightScroll(_txtDir); Ui.LightScroll(_txtQueue); };
            Rescan(false);
            // 驱动目录里本来就备好了 INF 就沿用老流程，否则默认走「本机已装驱动」
            _rbInf.Checked = InfTool.HasInf(_txtDir.Text.Trim());
            _rbInstalled.Checked = !_rbInf.Checked;
            SyncDriverSource();
            ReflowSize();
            body.Resize += delegate { ReflowSize(); };
        }

        /// <summary>在「本机已装驱动」和「本地 INF 驱动包」两套输入之间切换</summary>
        private void SyncDriverSource()
        {
            bool local = _rbInstalled.Checked;
            foreach (Control c in _infCtrls) c.Visible = !local;
            foreach (Control c in _localCtrls) c.Visible = local;
            if (local)
            {
                if (_localDrivers.Count == 0) ReloadInstalled(false);
                _txtLog.Text = "本机已装驱动方式：从系统驱动库里选一个已安装的打印机驱动，直接建队列，不需要 INF。\r\n" +
                               "驱动库里找不到对应型号时，切到「本地 INF 驱动包」再装。";
            }
            else
            {
                _txtLog.Text = "已找到 " + _infs.Count + " 个 INF 文件。";
            }
        }

        /// <summary>后台读本机驱动库（Win32_PrinterDriver 首次调用可能要几百毫秒）</summary>
        private void ReloadInstalled(bool report)
        {
            if (_running) return;
            string keep = _cmbLocal.SelectedItem == null ? "" : ((InstalledDriver)_cmbLocal.SelectedItem).Name;
            _btnRefreshLocal.Enabled = false;
            Task.Factory.StartNew(delegate
            {
                List<InstalledDriver> list;
                try { list = InstalledDrivers.Load(); }
                catch { list = new List<InstalledDriver>(); }
                try { BeginInvoke((MethodInvoker)delegate { ApplyInstalled(list, keep, report); }); }
                catch { }
            });
        }

        private void ApplyInstalled(List<InstalledDriver> list, string keep, bool report)
        {
            if (IsDisposed) return;
            _btnRefreshLocal.Enabled = true;
            _localDrivers = list ?? new List<InstalledDriver>();

            _cmbLocal.Items.Clear();
            foreach (InstalledDriver d in _localDrivers) _cmbLocal.Items.Add(d);

            if (_localDrivers.Count == 0)
            {
                _lblLocalHint.Text = "驱动库里没有读到已安装的打印机驱动，请切到「本地 INF 驱动包」安装。";
                if (report) Msg.Show(this, "本机驱动库里没有可用的打印机驱动。\r\n请切到「本地 INF 驱动包」方式安装驱动。", "提示");
                return;
            }

            _lblLocalHint.Text = "共 " + _localDrivers.Count + " 个已装驱动  ·  使用系统驱动库建队列，不需要再准备 INF";

            int idx = -1;
            for (int i = 0; i < _localDrivers.Count; i++)
            {
                if (keep.Length > 0 && _localDrivers[i].Name.Equals(keep, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
            }
            if (idx < 0)
            {
                InstalledDriver best = InstalledDrivers.Best(_localDrivers, _e.Model);
                if (best != null) idx = _localDrivers.IndexOf(best);
            }
            _cmbLocal.SelectedIndex = idx >= 0 ? idx : 0;
        }

        private void ReflowSize()
        {
            if (_txtLog == null || _txtLog.Parent == null) return;
            Control p = _txtLog.Parent;
            _btnInstall.Left = p.ClientSize.Width - 250;
            _btnClose.Left = p.ClientSize.Width - 130;
            _btnInstall.Top = p.ClientSize.Height - 44;
            _btnClose.Top = p.ClientSize.Height - 44;
            _txtLog.Width = Math.Max(400, p.ClientSize.Width - 34);
            _txtLog.Height = Math.Max(140, _btnInstall.Top - _txtLog.Top - 12);
        }

        private Label NewLabel(string text, int x, int y)
        {
            return new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = Ui.Text, BackColor = Ui.Card };
        }

        private static string BuildQueueName(PrinterEntry e)
        {
            // 打印机名只留型号，不加品牌
            string s = (e.Model == null ? "" : e.Model).Trim();
            if (s.Length == 0) s = "网络打印机 " + e.Ip;
            return s;
        }

        /// <summary>
        /// 端口名优先用主机名（好认），但端口里记的地址仍然是 IP，
        /// 所以换 DHCP 地址不影响；主机名为空或与已有端口冲突时退回 IP_&lt;ip&gt;
        /// </summary>
        private string BuildPortName()
        {
            string host = (_e.Host == null ? "" : _e.Host.Trim());
            string byHost = "";
            if (host.Length > 0 && host.Length <= 32)
            {
                bool ok = true;
                foreach (char c in host)
                {
                    if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) { ok = false; break; }
                }
                if (ok) byHost = host;
            }

            if (byHost.Length > 0 && !PortConflict(byHost, _e.Ip)) return byHost;
            return "IP_" + _e.Ip;
        }

        /// <summary>同名端口已存在且指向别的地址，就认为冲突</summary>
        private static bool PortConflict(string portName, string ip)
        {
            try
            {
                using (System.Management.ManagementObjectSearcher s =
                    new System.Management.ManagementObjectSearcher(
                        "SELECT Name, HostAddress FROM Win32_TCPIPPrinterPort WHERE Name='" + portName.Replace("'", "''") + "'"))
                {
                    foreach (System.Management.ManagementObject mo in s.Get())
                    {
                        string h = Convert.ToString(mo["HostAddress"]);
                        if (h != null && h.Trim().Length > 0 && h.Trim() != ip) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private void BrowseFolder()
        {
            // 可直接选厂商给的 .zip / .exe / .cab / .inf，也可以选已解压文件夹
            string dir, note;
            if (!DriverPack.Pick(this, _txtDir.Text, out dir, out note)) return;
            _txtDir.Text = dir;
            Rescan(true);
            if (!string.IsNullOrEmpty(note)) _txtLog.Text = _txtLog.Text + "\r\n\r\n" + note;
        }

        private void OpenFolder()
        {
            string dir = _txtDir.Text.Trim();
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
            }
            catch (Exception ex) { Msg.Show(this, "无法打开：" + ex.Message); }
        }

        private void Rescan(bool report)
        {
            string dir = _txtDir.Text.Trim();
            _infs = InfTool.Scan(dir, 200);

            _cmbInf.Items.Clear();
            foreach (InfInfo i in _infs) _cmbInf.Items.Add(i);

            if (_infs.Count == 0)
            {
                _cmbDriver.Items.Clear();

                string setup = "";
                try
                {
                    string[] exes = Directory.GetFiles(dir, "Setup*.exe", SearchOption.AllDirectories);
                    int n = 0;
                    foreach (string s in exes)
                    {
                        if (n++ >= 3) break;
                        setup += "\r\n    " + s;
                    }
                }
                catch { }

                _txtLog.Text = "在下面这个目录里没找到 .inf 文件：\r\n" + dir + "\r\n\r\n" +
                    "可以直接用「选择」挑厂商的 .zip / .exe 驱动包，程序会自己解压找 INF；\r\n" +
                    "也可以把解压后的驱动拷进这个目录，再点“重新扫描”。";
                if (setup.Length > 0)
                    _txtLog.Text += "\r\n\r\n这个包里带的是厂商安装程序，也可以直接双击运行：" + setup;

                if (report)
                    Msg.Show(this, "该目录下没有 INF 文件：\r\n" + dir, "提示");
                return;
            }

            // 优先选型号匹配度高、且架构对得上的 INF（x64 远优先于 ARM64）
            int bestIdx = 0;
            int bestScore = int.MinValue;
            for (int i = 0; i < _infs.Count; i++)
            {
                int s = 0;
                foreach (string m in _infs[i].Models) s = Math.Max(s, InfTool.Score(m, _e.Model));
                s += _infs[i].ArchScore * 2;
                if (s > bestScore) { bestScore = s; bestIdx = i; }
            }
            _cmbInf.SelectedIndex = bestIdx;

            if (_txtLog.Text.Length == 0 || report)
                _txtLog.Text = "已找到 " + _infs.Count + " 个 INF 文件。";
        }

        private void OnInfChanged()
        {
            InfInfo info = _cmbInf.SelectedItem as InfInfo;
            _cmbDriver.Items.Clear();
            if (info == null) return;

            foreach (string m in info.Models) _cmbDriver.Items.Add(m);

            int bestIdx = -1;
            int bestScore = 0;
            for (int i = 0; i < info.Models.Count; i++)
            {
                int s = InfTool.Score(info.Models[i], _e.Model);
                if (s > bestScore) { bestScore = s; bestIdx = i; }
            }
            if (bestIdx >= 0) _cmbDriver.SelectedIndex = bestIdx;
            else if (info.Models.Count > 0) _cmbDriver.SelectedIndex = 0;
        }

        private void StartInstall()
        {
            if (_running) return;

            bool local = _rbInstalled.Checked;
            string driver;
            InfInfo info = null;

            if (local)
            {
                InstalledDriver ld = _cmbLocal.SelectedItem as InstalledDriver;
                if (ld == null)
                {
                    Msg.Show(this, "请先选择本机已安装的打印机驱动。\r\n驱动库是空的就先点“刷新驱动库”，或切到「本地 INF 驱动包」安装驱动后再选。", "提示");
                    return;
                }
                driver = ld.Name;
            }
            else
            {
                info = _cmbInf.SelectedItem as InfInfo;
                if (info == null)
                {
                    Msg.Show(this, "请先选择 INF 文件。\r\n如果列表是空的，把驱动包放进目录后点“重新扫描”，也可以切到「本机已装驱动」直接复用已安装的驱动。", "提示");
                    return;
                }

                driver = _cmbDriver.Text.Trim();
                if (driver.Length == 0)
                {
                    Msg.Show(this, "请选择或填写驱动型号名。", "提示");
                    return;
                }
            }

            string queue = _txtQueue.Text.Trim();
            if (queue.Length == 0) queue = BuildQueueName(_e);

            string port = BuildPortName();

            string temp = Path.Combine(Path.GetTempPath(), "printer_install");
            Directory.CreateDirectory(temp);
            _scriptPath = Path.Combine(temp, "install.ps1");
            _logPath = Path.Combine(temp, "install.log");

            string script = local
                ? BuildLocalScript(driver, _e.Ip, port, queue, _chkDefault.Checked, _chkTest.Checked)
                : BuildScript(info.Path, driver, _e.Ip, port, queue, _chkDefault.Checked, _chkTest.Checked);
            try
            {
                File.WriteAllText(_scriptPath, script, new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                Msg.Show(this, "无法写入安装脚本：" + ex.Message);
                return;
            }

            try { if (File.Exists(_logPath)) File.Delete(_logPath); } catch { }
            _logRead = 0;
            _txtLog.Clear();
            AppendLog("正在请求管理员权限，请在弹窗中点【是】...\r\n");

            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(
                Application.ExecutablePath,
                "--ps-run \"" + _scriptPath + "\"");
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
            psi.WorkingDirectory = temp;

            try
            {
                _proc = System.Diagnostics.Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                AppendLog("已取消提权，安装没有执行。\r\n");
                return;
            }
            catch (Exception ex)
            {
                Msg.Show(this, "无法启动安装进程：" + ex.Message);
                return;
            }

            _running = true;
            _btnInstall.Enabled = false;
            _btnClose.Enabled = false;
            _watch = System.Diagnostics.Stopwatch.StartNew();
            _idleSince = Environment.TickCount;
            _stallStep = 0;
            _exitTick = 0;
            _timer.Start();
        }

        private void AppendLog(string text)
        {
            _txtLog.AppendText(text);
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.ScrollToCaret();
        }

        private void PumpLog()
        {
            if (_logPath == null) return;

            bool grew = false;
            try
            {
                if (File.Exists(_logPath))
                {
                    string all = File.ReadAllText(_logPath, Encoding.UTF8);
                    if (all.Length > _logRead)
                    {
                        string delta = all.Substring((int)Math.Min(_logRead, all.Length));
                        _logRead = all.Length;
                        AppendLog(delta);
                        grew = true;
                    }

                    if (all.IndexOf("RESULT=OK", StringComparison.Ordinal) >= 0)
                    {
                        Finish(true, all);
                        return;
                    }
                    if (all.IndexOf("RESULT=FAIL", StringComparison.Ordinal) >= 0)
                    {
                        Finish(false, all);
                        return;
                    }
                }
                else if (NoOutputTimeout())
                {
                    FinishNoOutput();
                    return;
                }
            }
            catch { }

            if (grew)
            {
                // 每读到新内容就重置“卡住”计时
                _idleSince = Environment.TickCount;
                _stallStep = 0;
            }
            WatchStall();
            WatchExit();
        }

        /// <summary>脚本长时间没有新输出时给出提示并放开【关闭】，避免界面看起来像卡死</summary>
        private void WatchStall()
        {
            if (!_running || _watch == null) return;
            long idle = Environment.TickCount - _idleSince;

            if (_stallStep == 0 && idle > 20000)
            {
                _stallStep = 1;
                AppendLog("\r\n…打印后台仍在处理（部分驱动建队列时会联网探测设备，最长可能 1~2 分钟），请稍候…\r\n");
            }
            else if (_stallStep == 1 && idle > 45000)
            {
                _stallStep = 2;
                _btnClose.Enabled = true;
                AppendLog("…等待时间偏长，可以先点【关闭】；已建好的队列不会丢，稍后在“打印机和扫描仪”里看一眼即可。\r\n");
            }
            else if (_stallStep == 2 && idle > 240000)
            {
                _stallStep = 3;
                FinishUncertain("");
            }
        }

        /// <summary>安装子进程已经退出但没写结果时，按打印队列实际状态判定成败</summary>
        private void WatchExit()
        {
            if (!_running || _proc == null) return;
            bool exited;
            try { exited = _proc.HasExited; } catch { return; }
            if (!exited) { _exitTick = 0; return; }
            if (_exitTick == 0) { _exitTick = Environment.TickCount; return; }
            if (Environment.TickCount - _exitTick < 1500) return;   // 给日志落盘留点时间

            _timer.Stop();
            string log = "";
            try { if (File.Exists(_logPath)) log = File.ReadAllText(_logPath, Encoding.UTF8); } catch { }
            if (log.Length > _logRead)
            {
                AppendLog(log.Substring((int)_logRead));
                _logRead = log.Length;
            }
            if (log.IndexOf("RESULT=OK", StringComparison.Ordinal) >= 0) { Finish(true, log); return; }
            if (log.IndexOf("RESULT=FAIL", StringComparison.Ordinal) >= 0) { Finish(false, log); return; }
            FinishUncertain(log);
        }

        /// <summary>没有完成标记：查一下注册表里到底有没有这台队列，有就算装上了</summary>
        private void FinishUncertain(string log)
        {
            if (!_running) return;
            _timer.Stop();
            _running = false;
            _btnInstall.Enabled = true;
            _btnClose.Enabled = true;
            AppendLog("\r\n安装进程已结束，但没收到完成标记，正在核对打印机是否已创建…\r\n");

            string queue = _txtQueue.Text.Trim();
            Task.Factory.StartNew(delegate
            {
                bool ok = false;
                try { ok = QueueTool.Exists(queue); } catch { }
                try { BeginInvoke((MethodInvoker)delegate { ShowUncertain(ok); }); } catch { }
            });
        }

        private void ShowUncertain(bool exists)
        {
            if (IsDisposed) return;
            if (exists)
            {
                string queue = _txtQueue.Text.Trim();
                AppendLog("已确认队列存在：" + queue + "  安装完成\r\n");
                string sysName = "设置 → 蓝牙和其他设备 → 打印机和扫描仪";
                if (Msg.Show(this,
                        "打印机已创建！\r\n\r\n打印机名：" + queue + "\r\nIP：" + _e.Ip +
                        "\r\n\r\n（脚本没回传完成标记，已按实际状态核对到队列存在，可直接使用）\r\n\r\n是否现在打开“" + sysName + "”看看？",
                        "安装完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    Ui.OpenPrinterSettings();
                }
            }
            else
            {
                Msg.Show(this,
                    "安装没有完成，打印后台也没有这台队列。\r\n\r\n常见原因：\r\n" +
                    "· 打印后台服务（Print Spooler）卡住：重启该服务后重试\r\n" +
                    "· 驱动与系统架构不符（32 位驱动装到 64 位系统）\r\n" +
                    "· 安全软件拦截了驱动注册\r\n\r\n详细过程见下方日志。",
                    "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>等太久还没见到日志文件，说明脚本根本没跑起来（被安全软件或 UAC 拦了）</summary>
        private bool NoOutputTimeout()
        {
            if (_watch == null) return false;
            if (_watch.ElapsedMilliseconds < 120000) return false;
            if (File.Exists(_logPath)) return false;
            try
            {
                // 子进程还活着就再等等；拿不到进程信息时按超时处理
                if (_proc != null && !_proc.HasExited) return false;
            }
            catch { }
            return true;
        }

        private void FinishNoOutput()
        {
            _timer.Stop();
            if (_watch != null) _watch.Stop();
            _running = false;
            _btnInstall.Enabled = true;
            _btnClose.Enabled = true;
            string tip = "未收到脚本输出，可能被安全软件拦截或未通过 UAC，请改用『打开驱动包目录』手动安装";
            AppendLog("\r\n" + tip + "。\r\n");
            Msg.Show(this, tip + "。", "安装没有执行", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void Finish(bool ok, string log)
        {
            _timer.Stop();
            if (_watch != null) _watch.Stop();
            _running = false;
            _btnInstall.Enabled = true;
            _btnClose.Enabled = true;

            if (ok)
            {
                string queue = OkQueueName(log, _txtQueue.Text.Trim());
                string sysName = "设置 → 蓝牙和其他设备 → 打印机和扫描仪";
                AppendLog("\r\n已完成。打印机应在“" + sysName + "”里出现。\r\n");
                DialogResult r = Msg.Show(this,
                    "安装成功！\r\n\r\n打印机名：" + queue + "\r\nIP：" + _e.Ip +
                    "\r\n\r\n是否现在打开“" + sysName + "”看看？",
                    "安装完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes)
                {
                    Ui.OpenPrinterSettings();
                }
            }
            else
            {
                int idx = log.IndexOf("RESULT=FAIL", StringComparison.Ordinal);
                string reason = idx >= 0 ? log.Substring(idx) : "未知原因";
                Msg.Show(this,
                    "安装失败。\r\n\r\n" + reason + "\r\n\r\n详细过程见下方日志。常见原因：\r\n" +
                    "· 打印后台服务（Print Spooler）卡住，可重启该服务后重试\r\n" +
                    "· INF 与系统架构不符（32 位驱动装到 64 位系统）\r\n" +
                    "· INF 里没有当前系统版本对应的型号段\r\n" +
                    "· 该型号已装过同名驱动，需要先删除旧驱动",
                    "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>从脚本回传的 RESULT=OK:队列名 里取真实队列名</summary>
        private static string OkQueueName(string log, string fallback)
        {
            if (string.IsNullOrEmpty(log)) return fallback;
            int i = log.LastIndexOf("RESULT=OK:", StringComparison.Ordinal);
            if (i < 0) return fallback;
            string s = log.Substring(i + 10).Trim();
            int nl = s.IndexOfAny(new char[] { '\r', '\n' });
            if (nl > 0) s = s.Substring(0, nl).Trim();
            return s.Length > 0 ? s : fallback;
        }

        private static string Ps(string s)
        {
            return "'" + (s == null ? "" : s.Replace("'", "''")) + "'";
        }

        /// <summary>生成安装脚本（参数以字面量注入，避开命令行转义问题）</summary>
        public static string BuildScript(string inf, string driver, string ip, string port, string queue, bool setDefault, bool testPage)
        {
            string t = @"
$ErrorActionPreference = 'Continue'
$logPath = @@LOG@@
$inf     = @@INF@@
$driver  = @@DRIVER@@
$ip      = @@IP@@
$port    = @@PORT@@
$queue   = @@QUEUE@@
$setDef  = @@SETDEF@@
$testPg  = @@TESTPG@@

$logDir = Split-Path -Parent $logPath
if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Force -Path $logDir | Out-Null }
[System.IO.File]::WriteAllText($logPath, '')
function W([string]$m) { Add-Content -LiteralPath $logPath -Value $m -Encoding UTF8 }
@@QHELPER@@

W ('=== 开始安装 ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' ===')
W ('INF  : ' + $inf)
W ('驱动 : ' + $driver)
W ('端口 : ' + $port)
W ('队列 : ' + $queue)
W ''

if (-not (Test-Path -LiteralPath $inf)) { W 'RESULT=FAIL:INF 文件不存在'; exit 1 }

W '[1/4] 用 pnputil 导入驱动包...'
$pnOk = $false
try {
    $pn = & pnputil.exe /add-driver $inf /install 2>&1 | Out-String
    W $pn
    if ($LASTEXITCODE -eq 0 -or $LASTEXITCODE -eq 3010) { $pnOk = $true }
} catch { W ('pnputil /add-driver 失败: ' + $_.Exception.Message) }
if (-not $pnOk) {
    # Win8 / 8.1 只认 -a，再试一次
    W '改用 pnputil -a 兼容模式再试一次...'
    try {
        $pn2 = & pnputil.exe -a $inf 2>&1 | Out-String
        W $pn2
        if ($LASTEXITCODE -eq 0 -or $LASTEXITCODE -eq 3010) { $pnOk = $true }
    } catch { W ('pnputil -a 失败: ' + $_.Exception.Message) }
}
if (-not $pnOk) { W 'pnputil 两种方式都没成功，继续尝试用 INF 直接注册驱动...' }

W '[2/4] 注册打印机驱动...'
$regOk = $false
if (Get-PrinterDriver -Name $driver -ErrorAction SilentlyContinue) {
    W '驱动已存在，跳过注册'
    $regOk = $true
}
if (-not $regOk) {
    try {
        Add-PrinterDriver -Name $driver -InfPath $inf -ErrorAction Stop
        W '驱动注册成功（方式一：指定 INF）'
        $regOk = $true
    } catch {
        W ('方式一失败: ' + $_.Exception.Message)
    }
}
if (-not $regOk) {
    try {
        Add-PrinterDriver -Name $driver -ErrorAction Stop
        W '驱动注册成功（方式二：按名称）'
        $regOk = $true
    } catch {
        W ('方式二失败: ' + $_.Exception.Message)
    }
}
if (-not $regOk) { W 'RESULT=FAIL:驱动注册失败，见上面的报错'; exit 2 }

W '[3/4] 创建 TCP/IP 端口...'
if (Get-PrinterPort -Name $port -ErrorAction SilentlyContinue) {
    W '端口已存在，直接复用'
} else {
    try {
        Add-PrinterPort -Name $port -PrinterHostAddress $ip -ErrorAction Stop
        W '端口创建成功'
    } catch {
        W ('RESULT=FAIL:创建端口失败: ' + $_.Exception.Message)
        exit 3
    }
}

W '[4/4] 创建打印机...'
$okQueue = New-QueueSafe $queue $driver $port
if (-not $okQueue) {
    W 'RESULT=FAIL:创建打印机失败（打印后台没有返回，也没有查到该队列，详见上方日志）'
    exit 4
}
W ('打印机创建成功: ' + $queue)

if ($setDef) {
    try {
        $dp = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList ('printui.dll,PrintUIEntry /y /n ' + $dq + $queue + $dq) -PassThru -WindowStyle Hidden
        if (-not $dp.WaitForExit(15000)) { try { $dp.Kill() } catch { } }
        W '已设为默认打印机'
    } catch { W ('设置默认打印机失败: ' + $_.Exception.Message) }
}

if ($testPg) {
    try {
        $tp = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList ('printui.dll,PrintUIEntry /k /n ' + $dq + $queue + $dq) -PassThru -WindowStyle Hidden
        if (-not $tp.WaitForExit(20000)) { try { $tp.Kill() } catch { } }
        W '已发送测试页'
    } catch { W ('打印测试页失败: ' + $_.Exception.Message) }
}

W ''
W ('RESULT=OK:' + $queue)
";
            return t.Replace("@@LOG@@", Ps(Path.Combine(Path.GetTempPath(), "printer_install", "install.log")))
                    .Replace("@@QHELPER@@", QueueTool.PsHelper)
                    .Replace("@@INF@@", Ps(inf))
                    .Replace("@@DRIVER@@", Ps(driver))
                    .Replace("@@IP@@", Ps(ip))
                    .Replace("@@PORT@@", Ps(port))
                    .Replace("@@QUEUE@@", Ps(queue))
                    .Replace("@@SETDEF@@", setDefault ? "$true" : "$false")
                    .Replace("@@TESTPG@@", testPage ? "$true" : "$false");
        }

        /// <summary>
        /// 用本机驱动库里已安装的驱动建网络打印队列（不走 pnputil，也不需要 INF），
        /// 适合驱动已经装好、只是缺一台 IP 队列的情况
        /// </summary>
        public static string BuildLocalScript(string driver, string ip, string port, string queue, bool setDefault, bool testPage)
        {
            string t = @"
$ErrorActionPreference = 'Continue'
$logPath = @@LOG@@
$driver  = @@DRIVER@@
$ip      = @@IP@@
$port    = @@PORT@@
$queue   = @@QUEUE@@
$setDef  = @@SETDEF@@
$testPg  = @@TESTPG@@

$logDir = Split-Path -Parent $logPath
if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Force -Path $logDir | Out-Null }
[System.IO.File]::WriteAllText($logPath, '')
function W([string]$m) { Add-Content -LiteralPath $logPath -Value $m -Encoding UTF8 }
@@QHELPER@@

W ('=== 开始安装（本机已装驱动）' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' ===')
W ('驱动 : ' + $driver)
W ('端口 : ' + $port)
W ('队列 : ' + $queue)
W ''

W '[1/3] 检查本机驱动库...'
$d = $null
try { $d = Get-PrinterDriver -Name $driver -ErrorAction Stop } catch { }
if (-not $d) {
    try { $d = @(Get-PrinterDriver -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $driver } | Select-Object -First 1) } catch { }
}
if ($null -eq $d) {
    W 'RESULT=FAIL:本机驱动库里没有该驱动，请改用「本地 INF 驱动包」方式安装驱动后重试'
    exit 2
}
$driver = $d.Name
W ('使用本机驱动：' + $driver + '  厂商：' + $d.Manufacturer)

W '[2/3] 创建 TCP/IP 端口...'
if (Get-PrinterPort -Name $port -ErrorAction SilentlyContinue) {
    W '端口已存在，直接复用'
} else {
    try {
        Add-PrinterPort -Name $port -PrinterHostAddress $ip -ErrorAction Stop
        W '端口创建成功'
    } catch {
        W ('RESULT=FAIL:创建端口失败: ' + $_.Exception.Message)
        exit 3
    }
}

W '[3/3] 创建打印机...'
$okQueue = New-QueueSafe $queue $driver $port
if (-not $okQueue) {
    W 'RESULT=FAIL:创建打印机失败（打印后台没有返回，也没有查到该队列，详见上方日志）'
    exit 4
}
W ('打印机创建成功: ' + $queue)

if ($setDef) {
    try {
        $dp = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList ('printui.dll,PrintUIEntry /y /n ' + $dq + $queue + $dq) -PassThru -WindowStyle Hidden
        if (-not $dp.WaitForExit(15000)) { try { $dp.Kill() } catch { } }
        W '已设为默认打印机'
    } catch { W ('设置默认打印机失败: ' + $_.Exception.Message) }
}

if ($testPg) {
    try {
        $tp = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\rundll32.exe') -ArgumentList ('printui.dll,PrintUIEntry /k /n ' + $dq + $queue + $dq) -PassThru -WindowStyle Hidden
        if (-not $tp.WaitForExit(20000)) { try { $tp.Kill() } catch { } }
        W '已发送测试页'
    } catch { W ('打印测试页失败: ' + $_.Exception.Message) }
}

W ''
W ('RESULT=OK:' + $queue)
";
            return t.Replace("@@LOG@@", Ps(Path.Combine(Path.GetTempPath(), "printer_install", "install.log")))
                    .Replace("@@QHELPER@@", QueueTool.PsHelper)
                    .Replace("@@DRIVER@@", Ps(driver))
                    .Replace("@@IP@@", Ps(ip))
                    .Replace("@@PORT@@", Ps(port))
                    .Replace("@@QUEUE@@", Ps(queue))
                    .Replace("@@SETDEF@@", setDefault ? "$true" : "$false")
                    .Replace("@@TESTPG@@", testPage ? "$true" : "$false");
        }
    }

    /// <summary>通用“提权跑脚本 + 实时回显日志”的小窗口，删除打印机和导出驱动共用</summary>
    public class OpsForm : ChromeForm
    {
        private readonly TextBox _txt;
        private readonly Button _btnClose;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly string _scriptPath;
        private readonly string _logPath;
        private readonly Action<bool, string> _done;
        private long _read;
        private bool _finished;
        private bool _started;
        private System.Diagnostics.Stopwatch _watch;
        private System.Diagnostics.Process _proc;
        public bool Success;
        public string LogText = "";

        public OpsForm(string title, string scriptPath, string logPath, Action<bool, string> done)
        {
            _scriptPath = scriptPath;
            _logPath = logPath;
            _done = done;

            Text = title;
            ClientSize = new Size(740, 476);
            MinimumSize = new Size(540, 356);
            StartPosition = FormStartPosition.CenterParent;
            Font = Ui.F(9F);
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Ui.Bg;
            SetChromeButtons(false, false);

            _txt = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Dock = DockStyle.Fill,
                BackColor = Ui.Dark,
                ForeColor = Ui.DarkText,
                Font = new Font("Consolas", 9F),
                BorderStyle = BorderStyle.None
            };
            Panel pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 6) };
            pad.BackColor = Ui.Dark;
            pad.Controls.Add(_txt);

            _btnClose = new RoundButton
            {
                Text = "关闭",
                Dock = DockStyle.Right,
                Width = 110,
                Enabled = false
            };
            _btnClose.Click += delegate { Close(); };
            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(12, 6, 12, 8), BackColor = Ui.Bg };
            bottom.Controls.Add(_btnClose);

            Body.Controls.Add(pad);
            Body.Controls.Add(bottom);

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 400;
            _timer.Tick += delegate { Pump(); };

            Shown += delegate
            {
                Ui.LightScroll(_txt);
                if (_started) return;
                _started = true;
                Launch();
            };

            FormClosing += delegate(object s, FormClosingEventArgs ev)
            {
                if (_finished || !_started) return;
                if (Msg.Show(this, "任务还在执行。关闭窗口不会中断它，确定关闭？", "提示",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    ev.Cancel = true;
            };
        }

        private void Append(string text)
        {
            _txt.AppendText(text);
            _txt.SelectionStart = _txt.TextLength;
            _txt.ScrollToCaret();
        }

        private void Launch()
        {
            Append("正在请求管理员权限，请在弹窗中点【是】...\r\n\r\n");

            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(
                Application.ExecutablePath,
                "--ps-run \"" + _scriptPath + "\"");
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
            try { psi.WorkingDirectory = Path.GetDirectoryName(_scriptPath); } catch { }

            try
            {
                _proc = System.Diagnostics.Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Append("已取消提权，任务没有执行。\r\n");
                Complete(false, "");
                return;
            }
            catch (Exception ex)
            {
                Append("无法启动进程：" + ex.Message + "\r\n");
                Complete(false, "");
                return;
            }

            _watch = System.Diagnostics.Stopwatch.StartNew();
            _timer.Start();
        }

        private void Pump()
        {
            try
            {
                if (File.Exists(_logPath))
                {
                    string all = File.ReadAllText(_logPath, Encoding.UTF8);
                    if (all.Length > _read)
                    {
                        Append(all.Substring((int)Math.Min(_read, all.Length)));
                        _read = all.Length;
                    }
                    if (all.IndexOf("RESULT=OK", StringComparison.Ordinal) >= 0) { Complete(true, all); return; }
                    if (all.IndexOf("RESULT=FAIL", StringComparison.Ordinal) >= 0) { Complete(false, all); return; }
                    return;
                }

                if (NoOutputTimeout())
                {
                    Append("\r\n未收到脚本输出，可能被安全软件拦截或未通过 UAC，请改用『打开驱动包目录』手动安装。\r\n");
                    Complete(false, "");
                    return;
                }

                // 提权子进程已经退出却始终没写出日志：脚本根本没跑起来，别让用户一直干等
                if (ExitedWithoutLog())
                {
                    Append("\r\n" + HostHint(_scriptPath));
                    Complete(false, "");
                }
            }
            catch { }
        }

        private long _goneAt;

        /// <summary>子进程已退出、日志仍不存在（留 1 秒给日志落盘）</summary>
        private bool ExitedWithoutLog()
        {
            if (_watch == null) return false;
            bool exited;
            try { exited = _proc == null || _proc.HasExited; }
            catch { exited = true; }
            if (!exited) { _goneAt = 0; return false; }
            if (_goneAt == 0) { _goneAt = _watch.ElapsedMilliseconds; return false; }
            return _watch.ElapsedMilliseconds - _goneAt > 1200;
        }

        /// <summary>从脚本宿主日志里取本次脚本的记录，把真实失败原因显示出来</summary>
        private static string HostHint(string scriptPath)
        {
            try
            {
                string dir = "";
                try { dir = Path.GetDirectoryName(Application.ExecutablePath) ?? ""; } catch { }
                string p = Path.Combine(Path.Combine(dir, "logs"), "脚本宿主.log");
                string leaf = "";
                try { leaf = Path.GetFileName(scriptPath ?? ""); } catch { }
                if (File.Exists(p))
                {
                    string[] lines = File.ReadAllLines(p, Encoding.UTF8);
                    for (int i = lines.Length - 1; i >= 0; i--)
                    {
                        string t = lines[i] == null ? "" : lines[i].Trim();
                        if (t.Length == 0) continue;
                        if (leaf.Length > 0 && t.IndexOf(leaf, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        return "脚本没有执行成功：" + t + "\r\n";
                    }
                }
            }
            catch { }
            return "未收到脚本输出，可能未通过 UAC 或被安全软件拦截，请重试一次。\r\n";
        }

        /// <summary>等太久还没见到日志文件，说明脚本根本没跑起来（被安全软件或 UAC 拦了）</summary>
        private bool NoOutputTimeout()
        {
            if (_watch == null) return false;
            if (_watch.ElapsedMilliseconds < 120000) return false;
            if (File.Exists(_logPath)) return false;
            try
            {
                // 子进程还活着就再等等；拿不到进程信息时按超时处理
                if (_proc != null && !_proc.HasExited) return false;
            }
            catch { }
            return true;
        }

        private void Complete(bool ok, string log)
        {
            if (_finished) return;
            _finished = true;
            _timer.Stop();
            if (_watch != null) _watch.Stop();
            _btnClose.Enabled = true;
            Success = ok;
            LogText = log;
            if (ok) Append("\r\n执行完毕。\r\n");
            else if (log.IndexOf("RESULT=FAIL", StringComparison.Ordinal) >= 0)
            {
                Append("\r\n出了问题，请把上面的日志发给开发看。\r\n");
            }
        }
    }

    public class DriverForm : ChromeForm
    {
        private PrinterEntry _e;
        private ListView _lv;
        private Button _btnOpen, _btnCopy, _btnFolder;
        private Label _lblTip;

        public DriverForm(PrinterEntry e)
        {
            _e = e;
            Text = "驱动下载地址  —  " + e.Ip + "  " + e.ModelText;
            Size = new Size(980, 636);
            MinimumSize = new Size(760, 496);
            StartPosition = FormStartPosition.CenterParent;
            Font = Ui.F(9F);
            BackColor = Ui.Bg;
            SetChromeButtons(true, false);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Panel topHost = new Panel { Dock = DockStyle.Top, Height = 78, Padding = new Padding(12, 8, 12, 0), BackColor = Ui.Bg };
            BannerPanel topBanner = new BannerPanel
            {
                Dock = DockStyle.Fill,
                Title = "驱动下载地址",
                Subtitle = "目标设备：" + e.Ip + "    " + e.BrandText + "    " + e.ModelText
            };
            topHost.Controls.Add(topBanner);
            _lblTip = new Label
            {
                Text = e.Model.Length == 0
                    ? "未识别到型号，只能用厂商官网入口按系列查找"
                    : "已按品牌与型号生成驱动入口：官方下载页 + 官网站内检索 + 全网检索",
                Dock = DockStyle.Bottom,
                Height = 26,
                Padding = new Padding(16, 6, 0, 0),
                BackColor = Ui.Bg,
                ForeColor = Ui.SubText
            };

            _lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true, BorderStyle = BorderStyle.None };
            _lv.Columns.Add("来源", 150);
            _lv.Columns.Add("地址 / 说明", 780);
            ListStyle.Apply(_lv);

            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, Padding = new Padding(12, 10, 12, 10), BackColor = Ui.Bg };
            _btnOpen = new RoundButton { Text = "打开选中链接", Location = new Point(12, 10), Size = new Size(130, 32), FillColor = Ui.Primary, LineColor = Ui.Primary, TextColor = Color.White };
            _btnCopy = new RoundButton { Text = "复制地址", Location = new Point(152, 10), Size = new Size(100, 32) };
            _btnFolder = new RoundButton { Text = "打开驱动包目录", Location = new Point(262, 10), Size = new Size(150, 32) };
            bottom.Controls.Add(_btnOpen);
            bottom.Controls.Add(_btnCopy);
            bottom.Controls.Add(_btnFolder);

            Body.Controls.Add(_lv);
            Body.Controls.Add(_lblTip);
            Body.Controls.Add(bottom);
            Body.Controls.Add(topHost);

            _btnOpen.Click += delegate { OpenSelected(); };
            _btnCopy.Click += delegate { CopySelected(); };
            _btnFolder.Click += delegate { OpenDriverFolder(); };
            _lv.DoubleClick += delegate { OpenSelected(); };

            Shown += delegate { Ui.LightScroll(_lv); };
            Fill(DriverResolver.Resolve(e.Brand, e.Model));
        }

        private void Fill(List<DriverLink> links)
        {
            _lv.Items.Clear();
            foreach (DriverLink d in links)
            {
                ListViewItem it = new ListViewItem(d.Title);
                it.SubItems.Add(d.Note + "    " + d.Url);
                it.Tag = d;
                _lv.Items.Add(it);
            }
        }

        private void OpenSelected()
        {
            if (_lv.SelectedItems.Count == 0) return;
            DriverLink d = _lv.SelectedItems[0].Tag as DriverLink;
            if (d == null) return;
            try { System.Diagnostics.Process.Start(d.Url); }
            catch (Exception ex) { Msg.Show(this, "无法打开：" + ex.Message); }
        }

        private void CopySelected()
        {
            if (_lv.SelectedItems.Count == 0) return;
            DriverLink d = _lv.SelectedItems[0].Tag as DriverLink;
            if (d == null) return;
            try { Clipboard.SetText(d.Url); _lblTip.Text = "已复制地址"; }
            catch { }
        }

        /// <summary>打开 exe 同级的“打印机驱动”目录，并按当前机型自动建子文件夹</summary>
        private void OpenDriverFolder()
        {
            string dir = InfTool.ResolveFolder(_e);
            try
            {
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
                _lblTip.Text = "已打开驱动包目录：" + dir;
            }
            catch (Exception ex)
            {
                Msg.Show(this, "无法打开目录：\r\n" + dir + "\r\n\r\n" + ex.Message, "提示");
            }
        }
    }
}







