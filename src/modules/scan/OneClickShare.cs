// 一键创建共享文件夹（v3.0）
// 一次完成：① 建本地用户 STC / 密码 Aa123456（已存在则重置密码 + 同步全名/说明）→ 启用 + 密码永不过期
//          ② 通信可达：Server 服务 + 防火墙放行 SMB 445/139、NetBIOS 137/138（所有配置档、任意来源 IP → 跨网段也能通）
//          ③ 本机文件夹用中文「扫描文件夹」（D:\扫描文件夹），共享名仍是 Scan（\\电脑名\Scan → D:\扫描文件夹）
//             旧共享若指向 D:\Scan，会自动把旧文件夹改名/搬过去再把共享指过来
//          ④ STC 完全控制：共享权限（NetShareSetInfo 502）+ NTFS 文件夹权限（icacls）
//          ⑤ 把密码记入「用户管理」的密码记录（PasswordBook），弹窗里可直接看到
// 全部用 netapi32 / advapi32 / icacls / netsh（Windows 8 / 8.1 / 10 / 11 均可用，不依赖 PowerShell cmdlet）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Windows.Forms;

namespace ScanToPc
{
    internal static class OneClickShare
    {
        public const string Account = "STC";
        public const string Password = "Aa123456";
        public const string AccountFullName = "ScanToPc";          // 全名
        public const string AccountComment = "复印机扫描用户";      // 说明（详细描述）
        public const string DefaultShare = "Scan";                  // 共享名：\\电脑名\Scan
        public const string DefaultFolderName = "扫描文件夹";        // 本机文件夹：D:\扫描文件夹（中文名）
        public const uint FULL_MASK = 0x1F01FF;

        internal class Result
        {
            public bool Ok;
            public string Title = "";
            public string Text = "";
            public string Summary = "";
            public string Share = "";
            public string Folder = "";
            public string User = Account;
            public string Pass = Password;
            public List<string> Steps = new List<string>();
        }

        /* ---------------- netapi32 / advapi32 ---------------- */

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHARE_INFO_2
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string netname;
            public uint type;
            [MarshalAs(UnmanagedType.LPWStr)] public string remark;
            public uint permissions;
            public uint max_uses;
            public uint current_uses;
            [MarshalAs(UnmanagedType.LPWStr)] public string path;
            [MarshalAs(UnmanagedType.LPWStr)] public string passwd;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHARE_INFO_502
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string netname;
            public uint type;
            [MarshalAs(UnmanagedType.LPWStr)] public string remark;
            public uint permissions;
            public uint max_uses;
            public uint current_uses;
            [MarshalAs(UnmanagedType.LPWStr)] public string path;
            [MarshalAs(UnmanagedType.LPWStr)] public string passwd;
            public uint reserved;
            public IntPtr security_descriptor;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetShareAdd(string server, int level, IntPtr buf, out int parm_err);
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetShareGetInfo(string server, string netname, int level, out IntPtr buf);
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetShareSetInfo(string server, string netname, int level, IntPtr buf, out int parm_err);
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetShareEnum(string server, int level, out IntPtr buf, int prefmaxlen, out int entriesread, out int totalentries, IntPtr resume);
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetShareDel(string server, string netname, int reserved);
        [DllImport("netapi32.dll")]
        static extern int NetApiBufferFree(IntPtr buf);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, int rev, out IntPtr sd, out uint len);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool ConvertSecurityDescriptorToStringSecurityDescriptor(IntPtr sd, int rev, uint info, out IntPtr str, out uint len);
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr h);

        /* ---------------- 对外入口 ---------------- */

        /// <summary>一键建共享。shareName 为空时用默认 "Scan"。失败不抛异常，返回 Ok=false + 说明。</summary>
        public static Result Run(string shareName)
        {
            Result r = new Result();
            if (string.IsNullOrEmpty(shareName) || shareName.Trim().Length == 0) shareName = DefaultShare;
            shareName = shareName.Trim();
            r.Share = shareName;
            try
            {
                // ① 账号：STC / Aa123456，启用 + 密码永不过期
                EnsureAccount(r);

                // ② 通信可达：Server 服务 + 防火墙放行 SMB（所有网络类型、任意来源 IP → 跨网段也能通）
                EnsureReachability(r);

                // ③ 文件夹（中文「扫描文件夹」）与共享（Scan）
                string folder = EnsureFolderAndShare(shareName, r);
                r.Folder = folder;

                // ④ 权限：NTFS + 共享
                ApplyNtfs(folder, Account, r);
                ApplyShareAcl(shareName, Account, r);

                // ⑤ 密码记录：写进「用户管理」的密码本，弹窗密码列直接显示
                try
                {
                    PwdBook.Set(Account, Password);
                    if (PwdBook.LastError.Length > 0)
                        r.Steps.Add("密码记录写入失败：" + PwdBook.LastError + "（程序目录可能不可写）");
                    else
                        r.Steps.Add("密码记录已写入「本地用户管理」的密码本（密码列将显示 " + Password + "）。");
                }
                catch (Exception ex)
                {
                    r.Steps.Add("密码记录写入失败：" + ex.Message + "（程序目录可能不可写）");
                }

                r.Ok = true;
                r.Title = "一键建共享完成";
                r.Summary = "已建好共享 \\\\" + Environment.MachineName + "\\" + shareName + "（" + folder + "）与账号 " + Account;
                r.Text =
                    "共享文件夹已就绪：\r\n\r\n" +
                    "　　共享地址：\\\\" + Environment.MachineName + "\\" + shareName + "\r\n" +
                    "　　本机文件夹：" + folder + "\r\n" +
                    "　　账号：" + Account + "（全名 " + AccountFullName + "，说明：" + AccountComment + "）\r\n" +
                    "　　密码：" + Password + "（密码永不过期）\r\n" +
                    "　　权限：" + Account + " 完全控制（共享权限 + 文件夹 NTFS 权限）\r\n\r\n" +
                    "账号和密码已自动填回主界面，并记入「用户管理」的密码列。\r\n" +
                    "现在可以直接点「一键注册到设备」写地址簿了。";
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Title = "一键建共享失败";
                r.Summary = ex.Message;
                r.Text = "一键建共享没有完成：\r\n\r\n" + ex.Message + "\r\n\r\n已完成的步骤见下方「操作日志」。\r\n（本程序需要以管理员身份运行）";
            }
            return r;
        }

        /* ---------------- 一键卸载：删共享 / 删 STC / 可选删文件夹 ---------------- */

        /// <summary>卸载扫描配置：删除 Scan 共享、删除 STC 账号、清理防火墙规则，可选一并删除「扫描文件夹」。</summary>
        public static Result Remove(string shareName, bool deleteFolder)
        {
            Result r = new Result();
            if (string.IsNullOrEmpty(shareName) || shareName.Trim().Length == 0) shareName = DefaultShare;
            shareName = shareName.Trim();
            r.Share = shareName;
            r.User = Account;

            string folder = SharePathOf(shareName);
            if (string.IsNullOrEmpty(folder))
            {
                string root = Directory.Exists("D:\\") ? "D:\\" : Path.GetPathRoot(Application.StartupPath);
                folder = Path.Combine(root, DefaultFolderName).TrimEnd('\\');
            }
            r.Folder = folder;

            bool ok = true;
            string outp;

            // ① 删除共享
            int rc = NetShareDel(null, shareName, 0);
            if (rc == 0) r.Steps.Add("已删除共享 \\\\" + Environment.MachineName + "\\" + shareName);
            else if (rc == 2310 || rc == 2318) r.Steps.Add("共享不存在，跳过");
            else { ok = false; r.Steps.Add("！删除共享失败：" + ShareErrText(rc)); }

            // ② 清理防火墙规则
            string[] rules = new string[] { "ScanMate-SMB-445", "ScanMate-SMB-139", "ScanMate-NetBIOS-137", "ScanMate-NetBIOS-138" };
            foreach (string n in rules)
                RunQuiet("netsh.exe", "advfirewall firewall delete rule name=\"" + n + "\"", out outp);
            r.Steps.Add("已清理扫描用的防火墙放行规则");

            // ③ 删除 STC 账号
            bool exists = false;
            try
            {
                foreach (ShareManager.UserAccount a in ShareManager.UserService.EnumUsers())
                    if (string.Equals(a.Name, Account, StringComparison.OrdinalIgnoreCase)) { exists = true; break; }
            }
            catch (Exception ex) { r.Steps.Add("！读取本地用户失败：" + ex.Message); ok = false; }
            if (exists)
            {
                try
                {
                    ShareManager.UserService.DeleteUser(Account);
                    try { ShareManager.PasswordBook.Remove(Account); } catch { }
                    r.Steps.Add("已删除扫描账号 " + Account);
                }
                catch (Exception ex) { ok = false; r.Steps.Add("！删除账号 " + Account + " 失败：" + ex.Message); }
            }
            else r.Steps.Add("账号 " + Account + " 不存在，跳过");

            // ④ 可选删除文件夹
            if (deleteFolder)
            {
                if (Directory.Exists(folder))
                {
                    try
                    {
                        Directory.Delete(folder, true);
                        r.Steps.Add("已删除文件夹 " + folder + "（含其中扫描件）");
                    }
                    catch (Exception ex) { ok = false; r.Steps.Add("！删除文件夹失败（可能被占用）：" + ex.Message); }
                }
                else r.Steps.Add("文件夹 " + folder + " 不存在，跳过");
            }
            else if (Directory.Exists(folder)) r.Steps.Add("已保留文件夹 " + folder + "（扫描件不删除）");

            r.Ok = ok;
            r.Title = ok ? "扫描配置已卸载" : "卸载完成，但有失败项";
            r.Summary = ok ? "共享、账号与防火墙规则已清理" : "部分项目未能清理，请查看操作日志";
            r.Text = "卸载结果：\r\n\r\n" + string.Join("\r\n", r.Steps.ToArray());
            return r;
        }

        /* ---------------- ① 账号 ---------------- */

        static void EnsureAccount(Result r)
        {
            ShareManager.UserAccount found = null;
            foreach (ShareManager.UserAccount a in ShareManager.UserService.EnumUsers())
            {
                if (string.Equals(a.Name, Account, StringComparison.OrdinalIgnoreCase)) { found = a; break; }
            }

            if (found == null)
            {
                ShareManager.UserService.CreateUser(Account, Password, AccountFullName, AccountComment, false, false, true, false);
                r.Steps.Add("已创建本地用户 " + Account + "（全名 " + AccountFullName + "，说明 " + AccountComment + "，密码 " + Password + "，密码永不过期）。");
            }
            else
            {
                ShareManager.UserService.SetPassword(Account, Password);
                uint f = found.Flags;
                f &= ~ShareManager.UserService.UF_ACCOUNTDISABLE;      // 启用
                f |= ShareManager.UserService.UF_DONT_EXPIRE_PASSWD;    // 密码永不过期
                ShareManager.UserService.SetFlags(Account, f);
                r.Steps.Add("本地用户 " + Account + " 已存在：已把密码重置为 " + Password + "，并设为启用 + 密码永不过期。");
                // 全名 / 说明也同步成统一值（老版本建的 STC 账号一并补齐）
                bool synced = true;
                try
                {
                    ShareManager.UserService.SetFullName(Account, AccountFullName);
                    ShareManager.UserService.SetComment(Account, AccountComment);
                }
                catch { synced = false; }
                if (synced) r.Steps.Add("已同步 " + Account + " 的全名「" + AccountFullName + "」、说明「" + AccountComment + "」。");
                else r.Steps.Add("！同步全名/说明失败（不影响扫描），可到「用户管理」里手动改。");
            }

            // 复核：账号存在、已启用、密码永不过期
            ShareManager.UserAccount chk = null;
            foreach (ShareManager.UserAccount a in ShareManager.UserService.EnumUsers())
            {
                if (string.Equals(a.Name, Account, StringComparison.OrdinalIgnoreCase)) { chk = a; break; }
            }
            if (chk == null) throw new Exception("创建账号后没有查到用户 " + Account + "。");
            if (chk.Disabled) throw new Exception("账号 " + Account + " 仍处于停用状态，请检查系统账号策略。");
            if ((chk.Flags & ShareManager.UserService.UF_DONT_EXPIRE_PASSWD) == 0)
                throw new Exception("账号 " + Account + " 没能设为「密码永不过期」。");
            r.Steps.Add("已确认账号 " + Account + "：已启用、密码永不过期。");
        }

        /* ---------------- ② 通信可达：Server 服务 + 防火墙（跨网段也能连进来） ---------------- */

        static void EnsureReachability(Result r)
        {
            // Server（LanmanServer）服务必须在跑，SMB 445 才有监听
            try
            {
                using (ServiceController sc = new ServiceController("LanmanServer"))
                {
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(12));
                        r.Steps.Add("已启动 Server（LanmanServer）服务。");
                    }
                    else r.Steps.Add("Server（LanmanServer）服务运行中。");
                }
            }
            catch (Exception ex)
            {
                r.Steps.Add("！确认 Server 服务失败：" + ex.Message + "（SMB 共享需要该服务在运行）");
            }

            // 防火墙：显式放行 SMB 445 / 139 和 NetBIOS 137 / 138 —— 所有配置档（域/专用/公用）+ 任意来源 IP。
            // 系统自带的“文件和打印机共享(SMB-In)”在专用/公用网络默认只允许“本地子网”，设备跟电脑不在同一网段就会被它挡掉。
            bool a = AddFwRule("ScanMate-SMB-445", "TCP", "445");
            bool b = AddFwRule("ScanMate-SMB-139", "TCP", "139");
            bool c = AddFwRule("ScanMate-NetBIOS-137", "UDP", "137");
            bool d = AddFwRule("ScanMate-NetBIOS-138", "UDP", "138");
            if (a && b)
                r.Steps.Add("防火墙：已放行 SMB 445 / 139（所有网络类型、任意来源 IP → 跨网段也能连）。");
            else
                r.Steps.Add("！防火墙规则没写成功（TCP 445/139）：跨网段时可能连不上，请手动在防火墙里放行 445 端口。");
            if (c && d) r.Steps.Add("防火墙：已放行 NetBIOS 137 / 138（同网段用电脑名称访问更稳）。");

            // 复核 445 是否真的在监听（Server 服务在跑就会监听）
            string outp;
            RunQuiet("netstat.exe", "-ano", out outp);
            if (outp != null && outp.IndexOf(":445 ", StringComparison.Ordinal) >= 0)
                r.Steps.Add("已确认本机 SMB 端口 445 正在监听。");
            else
                r.Steps.Add("！没查到 445 端口监听，请检查 Server 服务是否正常、445 是否被别的程序占用。");
        }

        static bool AddFwRule(string name, string proto, string port)
        {
            string outp;
            RunQuiet("netsh.exe", "advfirewall firewall delete rule name=\"" + name + "\"", out outp);
            int rc = RunQuiet("netsh.exe",
                "advfirewall firewall add rule name=\"" + name + "\" dir=in action=allow protocol=" + proto +
                " localport=" + port + " remoteip=any localip=any profile=any enable=yes", out outp);
            return rc == 0;
        }

        static int RunQuiet(string file, string args, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit(30000);
                    output = (o + "\r\n" + e).Trim();
                    return p.HasExited ? p.ExitCode : -1;
                }
            }
            catch (Exception ex) { output = ex.Message; return -1; }
        }

        /* ---------------- ③ 文件夹（扫描文件夹）与共享（Scan） ---------------- */

        static string EnsureFolderAndShare(string shareName, Result r)
        {
            // 本机文件夹固定用中文名「扫描文件夹」（D:\扫描文件夹，没 D 盘就放程序所在盘），共享名仍是 Scan：
            // 设备那边填 \\电脑名\Scan，实际落到 D:\扫描文件夹
            string root = Directory.Exists("D:\\") ? "D:\\" : Path.GetPathRoot(Application.StartupPath);
            string folder = Path.Combine(root, DefaultFolderName).TrimEnd('\\');
            string existing = SharePathOf(shareName);

            if (!string.IsNullOrEmpty(existing))
            {
                string ex = existing.TrimEnd('\\');
                if (string.Equals(ex, folder, StringComparison.OrdinalIgnoreCase))
                {
                    r.Steps.Add("共享 \"" + shareName + "\" 已存在（指向 " + folder + "），不重复创建，直接补权限。");
                    return folder;
                }

                // 旧共享（例如早期指向 D:\Scan）：把旧文件夹改名为「扫描文件夹」，再让共享指过去
                r.Steps.Add("共享 \"" + shareName + "\" 原来指向 " + ex + "，改为指向 " + folder + "。");
                if (Directory.Exists(ex))
                {
                    if (!Directory.Exists(folder))
                    {
                        try
                        {
                            Directory.Move(ex, folder);
                            r.Steps.Add("已把旧文件夹 " + ex + " 改名为 " + folder + "（里面的文件原样保留）。");
                        }
                        catch
                        {
                            try { Directory.CreateDirectory(folder); } catch { }
                            int n = MoveChildren(ex, folder);
                            if (n > 0) r.Steps.Add("已把旧文件夹 " + ex + " 里的 " + n + " 个文件复制到 " + folder + "（旧文件夹保留不动）。");
                            else r.Steps.Add("旧文件夹 " + ex + " 没有可搬的文件，已新建 " + folder + "。");
                        }
                    }
                    else
                    {
                        int n = MoveChildren(ex, folder);
                        if (n > 0) r.Steps.Add("已把旧文件夹 " + ex + " 里的 " + n + " 个文件复制到 " + folder + "（旧文件夹保留不动）。");
                    }
                }
                else if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                    r.Steps.Add("已创建文件夹 " + folder);
                }

                int del = NetShareDel(null, shareName, 0);
                if (del != 0 && del != 2318 && del != 2116) throw new Exception("删除旧共享 \"" + shareName + "\" 失败：" + ShareErrText(del));
                int rc = CreateShareNative(shareName, folder);
                if (rc == 2118) { System.Threading.Thread.Sleep(500); rc = CreateShareNative(shareName, folder); }
                if (rc != 0) throw new Exception("创建共享 \"" + shareName + "\" 失败：" + ShareErrText(rc));
                r.Steps.Add("已创建共享 \\\\" + Environment.MachineName + "\\" + shareName + " → " + folder);
                return folder;
            }

            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
                r.Steps.Add("已创建文件夹 " + folder);
            }
            else
            {
                r.Steps.Add("文件夹 " + folder + " 已存在，直接使用。");
            }

            int rc2 = CreateShareNative(shareName, folder);
            if (rc2 != 0) throw new Exception("创建共享 \"" + shareName + "\" 失败：" + ShareErrText(rc2));
            r.Steps.Add("已创建共享 \\\\" + Environment.MachineName + "\\" + shareName + " → " + folder);
            return folder;
        }

        /// <summary>把 src 下的文件/子目录复制到 dst（目标已存在同名文件则跳过），返回复制过去的文件数</summary>
        static int MoveChildren(string src, string dst)
        {
            int n = 0;
            try
            {
                foreach (string f in Directory.GetFiles(src))
                {
                    string to = Path.Combine(dst, Path.GetFileName(f));
                    try { if (!File.Exists(to)) { File.Copy(f, to, false); n++; } } catch { }
                }
                foreach (string d in Directory.GetDirectories(src))
                {
                    string sub = Path.Combine(dst, Path.GetFileName(d));
                    try { if (!Directory.Exists(sub)) Directory.CreateDirectory(sub); } catch { }
                    n += MoveChildren(d, sub);
                }
            }
            catch { }
            return n;
        }

        static string SharePathOf(string shareName)
        {
            IntPtr buf;
            int read, total;
            int rc = NetShareEnum(null, 2, out buf, -1, out read, out total, IntPtr.Zero);
            if (rc != 0) throw new Exception("读取本机共享列表失败：" + ShareErrText(rc));
            try
            {
                int size = Marshal.SizeOf(typeof(SHARE_INFO_2));
                IntPtr p = buf;
                for (int i = 0; i < read; i++)
                {
                    SHARE_INFO_2 si = (SHARE_INFO_2)Marshal.PtrToStructure(p, typeof(SHARE_INFO_2));
                    if (string.Equals(si.netname, shareName, StringComparison.OrdinalIgnoreCase))
                        return si.path == null ? "" : si.path;
                    p = new IntPtr(p.ToInt64() + size);
                }
            }
            finally { NetApiBufferFree(buf); }
            return null;
        }

        static int CreateShareNative(string name, string path)
        {
            SHARE_INFO_2 si = new SHARE_INFO_2();
            si.netname = name;
            si.type = 0;
            si.remark = "扫描到本机";
            si.permissions = 0xFFFFFFFF;
            si.max_uses = 0xFFFFFFFF;
            si.current_uses = 0;
            si.path = path;
            si.passwd = null;

            int size = Marshal.SizeOf(typeof(SHARE_INFO_2));
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(si, p, false);
                int parm;
                return NetShareAdd(null, 2, p, out parm);
            }
            finally
            {
                try { Marshal.DestroyStructure(p, typeof(SHARE_INFO_2)); } catch { }
                Marshal.FreeHGlobal(p);
            }
        }

        static string ShareErrText(int code)
        {
            switch (code)
            {
                case 5: return "拒绝访问（需要管理员权限）";
                case 87: return "参数错误";
                case 2118: return "该共享名已存在";
                case 2116: return "该共享名不存在";
                case 2318: return "指定的共享不存在";
                case 53: return "找不到网络路径";
                case 1722: return "RPC 服务器不可用（请检查 Server 服务是否运行）";
                default: return "错误码 " + code;
            }
        }

        /* ---------------- ③ 权限 ---------------- */

        static string AccountSid(string name)
        {
            try
            {
                SecurityIdentifier si = (SecurityIdentifier)new NTAccount(name).Translate(typeof(SecurityIdentifier));
                if (si != null) return si.Value;
            }
            catch { }
            try
            {
                SecurityIdentifier si = (SecurityIdentifier)new NTAccount(Environment.MachineName, name).Translate(typeof(SecurityIdentifier));
                if (si != null) return si.Value;
            }
            catch { }
            return null;
        }

        /// <summary>路径加引号：结尾反斜杠加倍，避免 icacls 把它和后面的引号当成转义吃掉</summary>
        static string Q(string path)
        {
            string p = path == null ? "" : path.Trim();
            if (p.EndsWith("\\")) p += "\\";
            return "\"" + p + "\"";
        }

        /// <summary>NTFS：给账户授“完全控制”，继承给子文件夹与文件；已在里面的文件也一并补上（/T）</summary>
        static void ApplyNtfs(string folder, string account, Result r)
        {
            string args = Q(folder) + " /grant:r \"" + account + ":(OI)(CI)F\" /T /C /Q";
            ProcessStartInfo psi = new ProcessStartInfo("icacls.exe", args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                p.OutputDataReceived += delegate { };
                p.ErrorDataReceived += delegate { };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                if (p.ExitCode != 0)
                    throw new Exception("设置文件夹 NTFS 权限失败（icacls 返回 " + p.ExitCode + "），请确认账户 " + account + " 存在。");
            }
            r.Steps.Add("NTFS 文件夹权限：已授予 " + account + " 完全控制（含子文件夹和文件继承）。");
        }

        /// <summary>共享权限：清掉原权限，只授 STC 完全控制 + Administrators 完全控制（netapi32 502）</summary>
        static void ApplyShareAcl(string shareName, string account, Result r)
        {
            string sid = AccountSid(account);
            if (sid == null) throw new Exception("找不到本地账户 " + account + " 的安全标识（SID）。");

            IntPtr buf = IntPtr.Zero;
            int rc = NetShareGetInfo(null, shareName, 502, out buf);
            if (rc != 0 || buf == IntPtr.Zero) throw new Exception("读不到共享 \"" + shareName + "\" 的信息：" + ShareErrText(rc));
            try
            {
                SHARE_INFO_502 si = (SHARE_INFO_502)Marshal.PtrToStructure(buf, typeof(SHARE_INFO_502));
                string sddl = "D:(A;;0x" + FULL_MASK.ToString("X") + ";;;" + sid + ")(A;;0x" + FULL_MASK.ToString("X") + ";;;S-1-5-32-544)";
                IntPtr sd = IntPtr.Zero;
                uint len = 0;
                if (!ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out sd, out len) || sd == IntPtr.Zero)
                    throw new Exception("构造共享权限失败（" + Marshal.GetLastWin32Error() + "）。");
                try
                {
                    si.security_descriptor = sd;
                    int size = Marshal.SizeOf(typeof(SHARE_INFO_502));
                    IntPtr p = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.StructureToPtr(si, p, false);
                        int parm;
                        int sr = NetShareSetInfo(null, shareName, 502, p, out parm);
                        if (sr != 0) throw new Exception("写入共享权限失败：" + ShareErrText(sr));
                    }
                    finally
                    {
                        try { Marshal.DestroyStructure(p, typeof(SHARE_INFO_502)); } catch { }
                        Marshal.FreeHGlobal(p);
                    }
                }
                finally { LocalFree(sd); }
            }
            finally
            {
                try { NetApiBufferFree(buf); } catch { }
            }

            // 复核：再读一次共享 SDDL，确认 STC 的 SID 在完全控制 ACE 里
            string back = ReadShareSddl(shareName);
            if (back == null || back.IndexOf(sid, StringComparison.OrdinalIgnoreCase) < 0)
                throw new Exception("共享权限写入后复核没找到 " + account + " 的授权，请重试或检查共享管理器。");
            r.Steps.Add("共享权限：已授予 " + account + " 完全控制（Administrators 保留完全控制）。");
        }

        static string ReadShareSddl(string shareName)
        {
            IntPtr buf = IntPtr.Zero;
            if (NetShareGetInfo(null, shareName, 502, out buf) != 0 || buf == IntPtr.Zero) return null;
            try
            {
                SHARE_INFO_502 si = (SHARE_INFO_502)Marshal.PtrToStructure(buf, typeof(SHARE_INFO_502));
                if (si.security_descriptor == IntPtr.Zero) return null;
                IntPtr str;
                uint len;
                if (!ConvertSecurityDescriptorToStringSecurityDescriptor(si.security_descriptor, 1, 4, out str, out len) || str == IntPtr.Zero)
                    return null;
                try { return Marshal.PtrToStringUni(str); }
                finally { LocalFree(str); }
            }
            catch { return null; }
            finally { try { NetApiBufferFree(buf); } catch { } }
        }
    }
}
