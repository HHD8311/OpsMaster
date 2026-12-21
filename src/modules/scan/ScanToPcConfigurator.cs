// 界面与命令行入口
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ScanToPc
{
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int pid);

        [DllImport("kernel32.dll")]
        private static extern uint GetConsoleOutputCP();

        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                AttachConsole(-1);
                try
                {
                    uint cp = GetConsoleOutputCP();
                    if (cp != 0) Console.OutputEncoding = Encoding.GetEncoding((int)cp);
                }
                catch { }
                Environment.ExitCode = RunCli(args);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (!Provisioner.IsAdmin())
            {
                UiMsg.Show("本工具需要管理员权限才能创建共享和账号，请右键“以管理员身份运行”。",
                    "权限不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Application.Run(new MainForm());
        }

        private static int RunCli(string[] args)
        {
            Cfg c = new Cfg();
            string mode = "";
            bool deleteFolder = false;
            string logPath = null;
            string regIp = "", regName = "", regLog = "", regBrand = "generic", regDevPass = "", regDevUser = "";
            bool regAuto = false;
            bool regUseName = false;
            StringBuilder logBuf = new StringBuilder();

            foreach (string raw in args)
            {
                string a = raw.Trim();
                if (a.StartsWith("/") || a.StartsWith("-")) a = a.Substring(1);
                int ci = a.IndexOf(':');
                string key = (ci > 0 ? a.Substring(0, ci) : a).ToLowerInvariant();
                string val = ci > 0 ? a.Substring(ci + 1).Trim('"') : "";

                if (key == "install" || key == "uninstall" || key == "status" || key == "scan" || key == "help" || key == "?")
                    mode = key;
                else if (key == "detect") { mode = "detect"; c.Folder = val; }
                else if (key == "folder") c.Folder = val;
                else if (key == "share") c.Share = val;
                else if (key == "user") c.User = val;
                else if (key == "password" || key == "pwd") c.Password = val;
                else if (key == "log") logPath = val;
                else if (key == "reg") { mode = "reg"; regIp = val; }
                else if (key == "name") regName = val;
                else if (key == "brand") regBrand = val;
                else if (key == "reglog") regLog = val;
                else if (key == "devpass" || key == "adminpass") regDevPass = val;
                else if (key == "devuser" || key == "adminuser") regDevUser = val;
                else if (key == "auto") regAuto = true;
                else if (key == "usename") regUseName = true;
                else if (key == "no-firewall") c.DoFirewall = false;
                else if (key == "no-wsd") c.DoWsd = false;
                else if (key == "delete-folder") deleteFolder = true;
            }
            c.Normalize();

            Action<string> log = delegate(string s)
            {
                Console.WriteLine(s);
                logBuf.AppendLine(s);
            };

            if (mode == "help" || mode == "?" || mode.Length == 0)
            {
                Console.WriteLine("扫描到PC 配置器  v3.0");
                Console.WriteLine("用法:");
                Console.WriteLine("  ScanMate v3.0.exe                                 启动图形界面");
                Console.WriteLine("  ScanMate v3.0.exe /install [/folder:D:\\扫描件] [/share:ScanToPC] [/user:scanuser] [/password:Scan12345]");
                Console.WriteLine("                     [/no-firewall] [/no-wsd] [/log:路径]");
                Console.WriteLine("  ScanMate v3.0.exe /uninstall [/share:..] [/user:..] [/delete-folder]");
                Console.WriteLine("  ScanMate v3.0.exe /status [/log:路径]");
                Console.WriteLine("  ScanMate v3.0.exe /scan       发现网络扫描设备");
                Console.WriteLine("  ScanMate v3.0.exe /detect:192.168.1.50   识别设备品牌与地址簿菜单路径");
                Console.WriteLine("  ScanMate v3.0.exe /reg:192.168.0.253 /name:扫描到本机 [/share:ScanToPC] [/user:scanuser]");
                Console.WriteLine("                     [/password:Scan12345] [/devpass:设备管理员密码] [/auto] [/reglog:路径]   直接注册到设备地址簿");
                Environment.ExitCode = 0;
                return 0;
            }

            if (mode == "reg")
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                string nm = regName.Length > 0 ? regName : (Environment.MachineName + "-扫描");
                RegHostForm rf = new RegHostForm(regIp, nm, c.Share, c.User, c.Password, regBrand, regAuto, regLog, regUseName, regDevPass, regDevUser);
                // 无论是否 /auto 都记录结果：/reg 的退出码 = 0 表示注册成功，1 表示失败（脚本可据此判断）
                string result = "";
                rf.Panel.Finished += delegate(string res)
                {
                    result = res;
                    if (regLog.Length > 0)
                    {
                        try { File.AppendAllText(regLog, "result=" + res + Environment.NewLine, Encoding.UTF8); }
                        catch { }
                    }
                };
                Application.Run(rf);
                Environment.ExitCode = (result == "ok") ? 0 : 1;
                return Environment.ExitCode;
            }

            Console.WriteLine("=== 扫描到PC 配置器 CLI " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
            Provisioner p = new Provisioner(log);
            p.Cfg = c;
            int rc = 0;

            if (mode == "install")
            {
                bool ok = p.Install();
                rc = ok ? 0 : 1;
                Console.WriteLine("EXIT=" + rc + "  SHARE=" + c.FullSharePath + "  USER=" + c.User);
            }
            else if (mode == "uninstall")
            {
                p.Uninstall(deleteFolder);
                rc = 0;
            }
            else if (mode == "status")
            {
                foreach (string s in p.Status()) Console.WriteLine(s);
                rc = 0;
            }
            else if (mode == "detect")
            {
                BrandInfo b = BrandDetector.Detect(c.Folder, log);
                Console.WriteLine("品牌: " + b.Brand);
                Console.WriteLine("地址簿: " + b.MenuPath);
                if (!b.CsvSupported) Console.WriteLine("提示: 该品牌不支持 CSV 地址簿导入");
                if (b.Note.Length > 0) Console.WriteLine("注意: " + b.Note);
                rc = b.CsvSupported ? 0 : 2;
            }
            else if (mode == "scan")
            {
                List<NetDevice> list = Discovery.Find(delegate(string s) { Console.WriteLine("[i] " + s); });
                Console.WriteLine("");
                Console.WriteLine("IP\t\t名称\teSCL");
                foreach (NetDevice d in list)
                    Console.WriteLine(d.Ip + "\t" + d.Name + "\t" + (d.Escl ? "是" : "否") + "\t" + d.Proto);
                rc = 0;
            }

            if (!string.IsNullOrEmpty(logPath))
            {
                try { File.WriteAllText(logPath, logBuf.ToString(), new UTF8Encoding(true)); } catch { }
            }
            Environment.ExitCode = rc;
            return rc;
        }
    }
}





