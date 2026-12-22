using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace ShareManager
{
    static class UserNative
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct USER_INFO_1
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string name;
            [MarshalAs(UnmanagedType.LPWStr)] public string password;
            public uint password_age;
            public uint privilege;
            [MarshalAs(UnmanagedType.LPWStr)] public string home_dir;
            [MarshalAs(UnmanagedType.LPWStr)] public string comment;
            public uint flags;
            [MarshalAs(UnmanagedType.LPWStr)] public string script_path;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct USER_INFO_2
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string name;
            public IntPtr password;
            public uint password_age;
            public uint privilege;
            [MarshalAs(UnmanagedType.LPWStr)] public string home_dir;
            [MarshalAs(UnmanagedType.LPWStr)] public string comment;
            public uint flags;
            [MarshalAs(UnmanagedType.LPWStr)] public string script_path;
            public uint auth_flags;
            [MarshalAs(UnmanagedType.LPWStr)] public string full_name;
            [MarshalAs(UnmanagedType.LPWStr)] public string usr_comment;
            [MarshalAs(UnmanagedType.LPWStr)] public string parms;
            [MarshalAs(UnmanagedType.LPWStr)] public string workstations;
            public uint last_logon;
            public uint last_logoff;
            public uint acct_expires;
            public uint max_storage;
            public uint units_per_week;
            public IntPtr logon_hours;
            public uint bad_pw_count;
            public uint num_logons;
            [MarshalAs(UnmanagedType.LPWStr)] public string logon_server;
            public uint country_code;
            public uint code_page;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct USER_MODALS_INFO_0
        {
            public uint min_passwd_len;
            public uint max_passwd_age;
            public uint min_passwd_age;
            public uint force_logoff;
            public uint password_hist_len;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct USER_MODALS_INFO_3
        {
            public uint lockout_duration;
            public uint lockout_observation_window;
            public uint lockout_threshold;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserModalsGet(string server, int level, out IntPtr buf);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserModalsSet(string server, int level, IntPtr buf, out int parm_err);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserEnum(string server, int level, int filter, out IntPtr buf,
            int prefmaxlen, out int entriesread, out int totalentries, IntPtr resume);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserAdd(string server, int level, ref USER_INFO_1 buf, out int parm_err);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserDel(string server, string name);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetUserSetInfo(string server, string name, int level, IntPtr buf, out int parm_err);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupGetMembers(string server, string group, int level, out IntPtr buf,
            int prefmaxlen, out int entriesread, out int totalentries, IntPtr resume);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupAddMembers(string server, string group, int level, IntPtr buf, int total);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupDelMembers(string server, string group, int level, IntPtr buf, int total);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct LOCALGROUP_INFO_1
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string name;
            [MarshalAs(UnmanagedType.LPWStr)] public string comment;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupEnum(string server, int level, out IntPtr buf,
            int prefmaxlen, out int entriesread, out int totalentries, IntPtr resume);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupAdd(string server, int level, ref LOCALGROUP_INFO_1 buf, out int parm_err);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        public static extern int NetLocalGroupDel(string server, string group);

        [DllImport("netapi32.dll")]
        public static extern int NetApiBufferFree(IntPtr buf);
    }

    class UserAccount
    {
        public string Name = "";
        public string FullName = "";
        public string Comment = "";
        public uint Flags;
        public uint Privilege;
        public DateTime? LastLogon;
        public bool IsAdmin;

        public bool Disabled { get { return (Flags & UserService.UF_ACCOUNTDISABLE) != 0; } }
        public string StateText { get { return Disabled ? "已禁用" : "已启用"; } }
        public string RoleText { get { return IsAdmin ? "管理员" : "标准用户"; } }
    }

    static class UserService
    {
        public const uint UF_SCRIPT = 0x0001;
        public const uint UF_ACCOUNTDISABLE = 0x0002;
        public const uint UF_DONT_EXPIRE_PASSWD = 0x10000;
        const int FILTER_NORMAL_ACCOUNT = 0x0002;
        const int USER_PRIV_USER = 1;

        public static string ErrText(int code)
        {
            switch (code)
            {
                case 5: return "拒绝访问（需要管理员权限）";
                case 87: return "参数错误";
                case 2202: return "用户名无效（不能包含 \\ / : * ? \" < > | 等字符，且不能以点结尾）";
                case 2221: return "该用户不存在";
                case 2224: return "该用户名已存在，请换一个";
                case 2245: return "密码不符合系统密码策略（通常要求至少 8 位并包含字母和数字）";
                case 2246: return "密码过长";
                case 1355: return "本地组不存在";
                case 1378: return "该用户已在管理员组中";
                case 1379: return "该用户不在管理员组中";
                case 1722: return "RPC 服务器不可用（请检查 Server 服务）";
                default: return "操作失败，错误码 " + code;
            }
        }

        public static HashSet<string> GetAdmins()
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IntPtr buf;
            int read, total;
            int rc = UserNative.NetLocalGroupGetMembers(null, "Administrators", 3, out buf, -1, out read, out total, IntPtr.Zero);
            if (rc != 0) return set;
            try
            {
                for (int i = 0; i < read; i++)
                {
                    IntPtr p = Marshal.ReadIntPtr(buf, i * IntPtr.Size);
                    string dn = Marshal.PtrToStringUni(p);
                    if (string.IsNullOrEmpty(dn)) continue;
                    int idx = dn.LastIndexOf('\\');
                    set.Add(idx >= 0 ? dn.Substring(idx + 1) : dn);
                }
            }
            finally { UserNative.NetApiBufferFree(buf); }
            return set;
        }

        public static List<UserAccount> EnumUsers()
        {
            List<UserAccount> res = new List<UserAccount>();
            HashSet<string> admins = GetAdmins();
            IntPtr buf;
            int read, total;
            int rc = UserNative.NetUserEnum(null, 2, FILTER_NORMAL_ACCOUNT, out buf, -1, out read, out total, IntPtr.Zero);
            if (rc != 0) throw new Exception("枚举用户失败：" + ErrText(rc));
            try
            {
                int size = Marshal.SizeOf(typeof(UserNative.USER_INFO_2));
                IntPtr p = buf;
                for (int i = 0; i < read; i++)
                {
                    UserNative.USER_INFO_2 u = (UserNative.USER_INFO_2)Marshal.PtrToStructure(p, typeof(UserNative.USER_INFO_2));
                    UserAccount a = new UserAccount();
                    a.Name = u.name == null ? "" : u.name;
                    a.FullName = u.full_name == null ? "" : u.full_name;
                    a.Comment = u.comment == null ? "" : u.comment;
                    a.Flags = u.flags;
                    a.Privilege = u.privilege;
                    if (u.last_logon != 0 && u.last_logon != 0xFFFFFFFFu)
                        a.LastLogon = DateTime.SpecifyKind(new DateTime(1970, 1, 1), DateTimeKind.Utc).AddSeconds(u.last_logon).ToLocalTime();
                    a.IsAdmin = admins.Contains(a.Name);
                    res.Add(a);
                    p = new IntPtr(p.ToInt64() + size);
                }
            }
            finally { UserNative.NetApiBufferFree(buf); }
            return res;
        }

        public static void CreateUser(string name, string password, string fullName, string comment,
            bool isAdmin, bool disabled, bool pwdNeverExpire, bool pwdCantChange)
        {
            UserNative.USER_INFO_1 ui = new UserNative.USER_INFO_1();
            ui.name = name;
            ui.password = password;
            ui.privilege = USER_PRIV_USER;
            ui.home_dir = null;
            ui.comment = comment == null ? "" : comment;
            ui.flags = UF_SCRIPT;
            if (disabled) ui.flags |= UF_ACCOUNTDISABLE;
            if (pwdNeverExpire) ui.flags |= UF_DONT_EXPIRE_PASSWD;
            if (pwdCantChange) ui.flags |= UF_PASSWD_CANT_CHANGE;
            ui.script_path = null;

            int parm;
            int rc = UserNative.NetUserAdd(null, 1, ref ui, out parm);
            if (rc != 0) throw new Exception(ErrText(rc));

            if (!string.IsNullOrEmpty(fullName)) SetStringInfo(name, 1011, fullName);
            if (isAdmin) SetAdmin(name, true);
        }

        public static void DeleteUser(string name)
        {
            int rc = UserNative.NetUserDel(null, name);
            if (rc != 0) throw new Exception(ErrText(rc));
        }

        public static void SetPassword(string name, string pwd)
        {
            SetStringInfo(name, 1003, pwd);
        }

        public static void SetFullName(string name, string fullName)
        {
            SetStringInfo(name, 1011, fullName == null ? "" : fullName);
        }

        public static void SetComment(string name, string comment)
        {
            SetStringInfo(name, 1007, comment == null ? "" : comment);
        }

        public static void SetFlags(string name, uint flags)
        {
            IntPtr p = Marshal.AllocHGlobal(4);
            try
            {
                Marshal.WriteInt32(p, unchecked((int)flags));
                int parm;
                int rc = UserNative.NetUserSetInfo(null, name, 1008, p, out parm);
                if (rc != 0) throw new Exception(ErrText(rc));
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        public static uint FlagsWith(uint current, uint mask, bool on)
        {
            return on ? (current | mask) : (current & ~mask);
        }

        public static void SetAdmin(string name, bool isAdmin)
        {
            IntPtr s = Marshal.StringToHGlobalUni(Environment.MachineName + "\\" + name);
            IntPtr p = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(p, s);
                int rc = isAdmin
                    ? UserNative.NetLocalGroupAddMembers(null, "Administrators", 3, p, 1)
                    : UserNative.NetLocalGroupDelMembers(null, "Administrators", 3, p, 1);
                if (rc != 0 && rc != 1378 && rc != 1379) throw new Exception(ErrText(rc));
            }
            finally
            {
                Marshal.FreeHGlobal(p);
                Marshal.FreeHGlobal(s);
            }
        }

        // ── 本地用户组：枚举 / 新建 / 把用户加入组 ──
        public static List<string> ListGroups()
        {
            List<string> r = new List<string>();
            IntPtr buf = IntPtr.Zero;
            int read, total;
            int rc = UserNative.NetLocalGroupEnum(null, 1, out buf, -1, out read, out total, IntPtr.Zero);
            if (rc != 0) throw new Exception(ErrText(rc));
            try
            {
                IntPtr p = buf;
                int size = Marshal.SizeOf(typeof(UserNative.LOCALGROUP_INFO_1));
                for (int i = 0; i < read; i++)
                {
                    UserNative.LOCALGROUP_INFO_1 g = (UserNative.LOCALGROUP_INFO_1)Marshal.PtrToStructure(p, typeof(UserNative.LOCALGROUP_INFO_1));
                    if (!string.IsNullOrEmpty(g.name)) r.Add(g.name);
                    p = new IntPtr(p.ToInt64() + size);
                }
            }
            finally { UserNative.NetApiBufferFree(buf); }
            r.Sort(StringComparer.OrdinalIgnoreCase);
            return r;
        }

        public static void CreateGroup(string name, string comment)
        {
            UserNative.LOCALGROUP_INFO_1 g = new UserNative.LOCALGROUP_INFO_1();
            g.name = name;
            g.comment = comment == null ? "" : comment;
            int parm;
            int rc = UserNative.NetLocalGroupAdd(null, 1, ref g, out parm);
            if (rc != 0) throw new Exception(ErrText(rc));
        }

        public static void AddToGroup(string group, string userName)
        {
            if (string.IsNullOrEmpty(group) || string.IsNullOrEmpty(userName)) return;
            IntPtr s = Marshal.StringToHGlobalUni(Environment.MachineName + "\\" + userName);
            IntPtr p = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(p, s);
                int rc = UserNative.NetLocalGroupAddMembers(null, group, 3, p, 1);
                if (rc != 0 && rc != 1378 && rc != 1379) throw new Exception(ErrText(rc));
            }
            finally
            {
                Marshal.FreeHGlobal(p);
                Marshal.FreeHGlobal(s);
            }
        }

        // ── 用户组：组列表（含说明与成员数）/ 成员枚举 / 移出成员 / 删除组 ──
        public static List<string[]> ListGroupInfos()
        {
            List<string[]> r = new List<string[]>();
            IntPtr buf = IntPtr.Zero;
            int read, total;
            int rc = UserNative.NetLocalGroupEnum(null, 1, out buf, -1, out read, out total, IntPtr.Zero);
            if (rc != 0) throw new Exception(ErrText(rc));
            try
            {
                IntPtr p = buf;
                int size = Marshal.SizeOf(typeof(UserNative.LOCALGROUP_INFO_1));
                for (int i = 0; i < read; i++)
                {
                    UserNative.LOCALGROUP_INFO_1 g = (UserNative.LOCALGROUP_INFO_1)Marshal.PtrToStructure(p, typeof(UserNative.LOCALGROUP_INFO_1));
                    if (!string.IsNullOrEmpty(g.name))
                        r.Add(new string[] { g.name, g.comment == null ? "" : g.comment, "0" });
                    p = new IntPtr(p.ToInt64() + size);
                }
            }
            finally { UserNative.NetApiBufferFree(buf); }

            r.Sort(delegate(string[] a, string[] b) { return string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase); });
            for (int i = 0; i < r.Count; i++)
            {
                try { r[i][2] = ListGroupMembers(r[i][0]).Count.ToString(); }
                catch { r[i][2] = "?"; }
            }
            return r;
        }

        public static List<string> ListGroupMembers(string group)
        {
            List<string> r = new List<string>();
            if (string.IsNullOrEmpty(group)) return r;
            IntPtr buf = IntPtr.Zero;
            int read, total;
            int rc = UserNative.NetLocalGroupGetMembers(null, group, 3, out buf, -1, out read, out total, IntPtr.Zero);
            if (rc != 0)
            {
                if (rc == 1355 || rc == 2221) return r;
                throw new Exception(ErrText(rc));
            }
            try
            {
                for (int i = 0; i < read; i++)
                {
                    IntPtr p = Marshal.ReadIntPtr(buf, i * IntPtr.Size);
                    string dn = Marshal.PtrToStringUni(p);
                    if (string.IsNullOrEmpty(dn)) continue;
                    int idx = dn.LastIndexOf('\\');
                    r.Add(idx >= 0 ? dn.Substring(idx + 1) : dn);
                }
            }
            finally { UserNative.NetApiBufferFree(buf); }
            r.Sort(StringComparer.OrdinalIgnoreCase);
            return r;
        }

        public static void RemoveFromGroup(string group, string userName)
        {
            if (string.IsNullOrEmpty(group) || string.IsNullOrEmpty(userName)) return;
            IntPtr s = Marshal.StringToHGlobalUni(Environment.MachineName + "\\" + userName);
            IntPtr p = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(p, s);
                int rc = UserNative.NetLocalGroupDelMembers(null, group, 3, p, 1);
                if (rc != 0) throw new Exception(ErrText(rc));
            }
            finally
            {
                Marshal.FreeHGlobal(p);
                Marshal.FreeHGlobal(s);
            }
        }

        public static void DeleteGroup(string name)
        {
            int rc = UserNative.NetLocalGroupDel(null, name);
            if (rc != 0) throw new Exception(ErrText(rc));
        }

        static void SetStringInfo(string name, int level, string value)        {            IntPtr str = Marshal.StringToHGlobalUni(value == null ? "" : value);
            IntPtr p = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(p, str);
                int parm;
                int rc = UserNative.NetUserSetInfo(null, name, level, p, out parm);
                if (rc != 0) throw new Exception(ErrText(rc));
            }
            finally
            {
                Marshal.FreeHGlobal(p);
                Marshal.FreeHGlobal(str);
            }
        }

        public const uint PW_FOREVER = 0xFFFFFFFF;
        public const uint UF_PASSWD_CANT_CHANGE = 0x0040;

        public class PasswordPolicy
        {
            public uint MinLength;
            public uint MaxAgeDays;
            public uint MinAgeDays;
            public uint History;
            public uint ForceLogoff;
            public uint LockoutThreshold;
            public uint LockoutDurationMin;
            public uint LockoutWindowMin;
        }

        public static PasswordPolicy GetPasswordPolicy()
        {
            PasswordPolicy p = new PasswordPolicy();
            p.MaxAgeDays = PW_FOREVER;
            p.ForceLogoff = PW_FOREVER;
            p.LockoutDurationMin = PW_FOREVER;
            IntPtr buf;
            int rc = UserNative.NetUserModalsGet(null, 0, out buf);
            if (rc != 0) throw new Exception(ErrText(rc));
            UserNative.USER_MODALS_INFO_0 m = (UserNative.USER_MODALS_INFO_0)
                Marshal.PtrToStructure(buf, typeof(UserNative.USER_MODALS_INFO_0));
            UserNative.NetApiBufferFree(buf);
            p.MinLength = m.min_passwd_len;
            p.MaxAgeDays = m.max_passwd_age == PW_FOREVER ? PW_FOREVER : m.max_passwd_age / 86400;
            p.MinAgeDays = m.min_passwd_age / 86400;
            p.History = m.password_hist_len;
            p.ForceLogoff = m.force_logoff;

            rc = UserNative.NetUserModalsGet(null, 3, out buf);
            if (rc == 0)
            {
                UserNative.USER_MODALS_INFO_3 m3 = (UserNative.USER_MODALS_INFO_3)
                    Marshal.PtrToStructure(buf, typeof(UserNative.USER_MODALS_INFO_3));
                UserNative.NetApiBufferFree(buf);
                p.LockoutThreshold = m3.lockout_threshold;
                p.LockoutDurationMin = m3.lockout_duration == PW_FOREVER ? PW_FOREVER : m3.lockout_duration / 60;
                p.LockoutWindowMin = m3.lockout_observation_window / 60;
            }
            return p;
        }

        public static void SetPasswordPolicy(PasswordPolicy p)
        {
            UserNative.USER_MODALS_INFO_0 m = new UserNative.USER_MODALS_INFO_0();
            m.min_passwd_len = p.MinLength;
            m.max_passwd_age = p.MaxAgeDays >= PW_FOREVER ? PW_FOREVER : p.MaxAgeDays * 86400;
            m.min_passwd_age = p.MinAgeDays * 86400;
            m.force_logoff = p.ForceLogoff;
            m.password_hist_len = p.History;
            WriteModals(0, m, typeof(UserNative.USER_MODALS_INFO_0));

            UserNative.USER_MODALS_INFO_3 m3 = new UserNative.USER_MODALS_INFO_3();
            m3.lockout_threshold = p.LockoutThreshold;
            m3.lockout_duration = p.LockoutDurationMin >= PW_FOREVER ? PW_FOREVER : p.LockoutDurationMin * 60;
            m3.lockout_observation_window = p.LockoutWindowMin * 60;
            WriteModals(3, m3, typeof(UserNative.USER_MODALS_INFO_3));
        }

        static void WriteModals(int level, object value, Type t)
        {
            IntPtr buf = Marshal.AllocHGlobal(Marshal.SizeOf(t));
            try
            {
                Marshal.StructureToPtr(value, buf, false);
                int parm;
                int rc = UserNative.NetUserModalsSet(null, level, buf, out parm);
                if (rc != 0) throw new Exception(ErrText(rc));
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public static bool GetPasswordComplexity()
        {
            string inf = Path.Combine(Path.GetTempPath(), "dbshare_pwpol_" + Guid.NewGuid().ToString("N") + ".inf");
            try
            {
                int rc = RunExe("secedit.exe", "/export /cfg \"" + inf + "\" /areas SECURITYPOLICY");
                if (rc != 0 || !File.Exists(inf)) throw new Exception("读取安全策略失败（错误码 " + rc + "）");
                foreach (string line in File.ReadAllLines(inf))
                {
                    string t = line.Trim();
                    if (t.StartsWith("PasswordComplexity", StringComparison.OrdinalIgnoreCase))
                    {
                        int eq = t.IndexOf('=');
                        if (eq > 0) return t.Substring(eq + 1).Trim() == "1";
                    }
                }
                return false;
            }
            finally { try { if (File.Exists(inf)) File.Delete(inf); } catch { } }
        }

        public static void SetPasswordComplexity(bool on)
        {
            string tag = Guid.NewGuid().ToString("N");
            string inf = Path.Combine(Path.GetTempPath(), "dbshare_pwpol_" + tag + ".inf");
            string db = Path.Combine(Path.GetTempPath(), "dbshare_pwpol_" + tag + ".sdb");
            string log = db + ".log";
            try
            {
                int rc = RunExe("secedit.exe", "/export /cfg \"" + inf + "\" /areas SECURITYPOLICY");
                if (rc != 0 || !File.Exists(inf)) throw new Exception("读取安全策略失败（错误码 " + rc + "）");
                List<string> lines = new List<string>(File.ReadAllLines(inf));
                string newLine = "PasswordComplexity = " + (on ? "1" : "0");
                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Trim().StartsWith("PasswordComplexity", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = newLine;
                        found = true;
                    }
                }
                if (!found)
                {
                    int idx = -1;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        if (lines[i].Trim().Equals("[System Access]", StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                    }
                    if (idx < 0) throw new Exception("安全策略模板结构异常，未找到 [System Access] 段。");
                    lines.Insert(idx + 1, newLine);
                }
                File.WriteAllLines(inf, lines.ToArray(), new UnicodeEncoding(false, true));

                rc = RunExe("secedit.exe",
                    "/configure /db \"" + db + "\" /cfg \"" + inf + "\" /areas SECURITYPOLICY /log \"" + log + "\" /quiet");
                if (rc != 0) throw new Exception("应用密码复杂性策略失败（错误码 " + rc + "），可能需要管理员权限或被组策略强制覆盖。");
            }
            finally
            {
                try { if (File.Exists(inf)) File.Delete(inf); } catch { }
                try { if (File.Exists(db)) File.Delete(db); } catch { }
                try { if (File.Exists(log)) File.Delete(log); } catch { }
            }
        }

        public static void SetNextLogonChange(string name, bool on)
        {
            int rc = RunExe("net.exe", "user \"" + name + "\" /logonpasswordchg:" + (on ? "yes" : "no"));
            if (rc != 0) throw new Exception("设置“下次登录必须更改密码”失败（错误码 " + rc + "）");
        }

        public static int RunExe(string file, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(file, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                // 最多等 30 秒，超时就杀掉，避免 net user / net localgroup 卡住时界面假死
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); }
                    catch { }
                    return -1;
                }
                p.WaitForExit();
                return p.ExitCode;
            }
        }
    }

    class UserManagerForm : Form
    {
        ListView list;
        Label lblTip;
        List<UserAccount> users = new List<UserAccount>();
        bool busy;
        DateTime lastLoadAt = DateTime.MinValue;

        public UserManagerForm()
        {
            Text = "本地用户管理";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(940, 570);
            BackColor = Theme.Bg;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            BuildList();
            BuildFooter();
            BuildToolbar();
            BuildHeader();

            Load += delegate { LoadUsers(); };
            Activated += delegate
            {
                if ((DateTime.Now - lastLoadAt).TotalMilliseconds < 800) return;
                LoadUsers();
            };
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.F5) LoadUsers();
                else if (e.KeyCode == Keys.Delete) DeleteSelected();
                else if (e.KeyCode == Keys.Enter) EditSelected();
            };
        }

        void BuildHeader()
        {
            ShadowHost outerH = new ShadowHost();
            outerH.Dock = DockStyle.Top;
            outerH.Height = 98;
            outerH.Radius = 14;
            outerH.Padding = new Padding(14, 14, 14, 10);

            GradientPanel p = new GradientPanel();
            p.C1 = Color.FromArgb(255, 255, 255);
            p.C2 = Color.FromArgb(245, 247, 251);
            p.Radius = 14;
            p.Dock = DockStyle.Fill;

            Label t = new Label();
            t.Text = "本地用户管理";
            t.ForeColor = Theme.TextMain;
            t.Font = new Font("Microsoft YaHei", 13.5F, FontStyle.Bold);
            t.AutoSize = true;
            t.BackColor = Color.Transparent;
            t.Location = new Point(24, 14);

            Label st = new Label();
            st.Text = "管理 Windows 本机账户 —— 局域网访问共享时就用这些账户登录";
            st.ForeColor = Color.FromArgb(115, 122, 133);
            st.Font = new Font("Microsoft YaHei", 9F);
            st.AutoSize = true;
            st.BackColor = Color.Transparent;
            st.Location = new Point(26, 45);

            p.Controls.Add(t);
            p.Controls.Add(st);
            outerH.Controls.Add(p);
            Controls.Add(outerH);
        }

        void BuildToolbar()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Top;
            p.Height = 56;
            p.BackColor = Theme.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line))
                    e.Graphics.DrawLine(pen, 0, p.Height - 1, p.Width, p.Height - 1);
            };

            FlatButton bNew = new FlatButton();
            bNew.Text = "新建用户";
            bNew.SetBounds(18, 11, 92, 34);
            bNew.Fill = Fusion.Pal.Primary;
            bNew.Border = Fusion.Pal.Primary;
            bNew.TextColor = Color.White;
            bNew.Click += delegate { NewUser(); };

            FlatButton bPwd = new FlatButton();
            bPwd.Text = "重置密码";
            bPwd.SetBounds(120, 11, 92, 34);
            bPwd.Click += delegate { ResetPassword(); };

            FlatButton bToggle = new FlatButton();
            bToggle.Text = "启用 / 禁用";
            bToggle.SetBounds(222, 11, 104, 34);
            bToggle.Click += delegate { ToggleEnabled(); };

            FlatButton bDel = new FlatButton();
            bDel.Text = "删除";
            bDel.SetBounds(336, 11, 64, 34);
            bDel.Fill = Color.FromArgb(254, 242, 242);
            bDel.Border = Color.FromArgb(246, 196, 196);
            bDel.TextColor = Theme.Danger;
            bDel.Click += delegate { DeleteSelected(); };

            FlatButton bRef = new FlatButton();
            bRef.Text = "刷新";
            bRef.SetBounds(410, 11, 64, 34);
            bRef.Click += delegate { LoadUsers(); };

            FlatButton bPolicy = new FlatButton();
            bPolicy.Text = "密码策略";
            bPolicy.SetBounds(486, 11, 92, 34);
            bPolicy.Click += delegate
            {
                using (PasswordPolicyForm f = new PasswordPolicyForm())
                {
                    if (f.ShowDialog(this) == DialogResult.OK) LoadUsers();
                }
            };

            FlatButton bGroup = new FlatButton();
            bGroup.Text = "新建用户组";
            bGroup.SetBounds(586, 11, 104, 34);
            bGroup.Click += delegate { CreateGroupFlow(); };

            FlatButton bGroupMgr = new FlatButton();
            bGroupMgr.Text = "用户组管理";
            bGroupMgr.SetBounds(700, 11, 104, 34);
            bGroupMgr.Click += delegate
            {
                using (GroupManagerForm f = new GroupManagerForm())
                {
                    f.ShowDialog(this);
                }
                LoadUsers();
            };

            FlatButton bBook = new FlatButton();
            bBook.Text = "查看记录";
            bBook.SetBounds(814, 11, 92, 34);
            bBook.Click += delegate
            {
                using (PasswordBookForm f = new PasswordBookForm())
                {
                    f.ShowDialog(this);
                }
            };

            p.Controls.Add(bNew);
            p.Controls.Add(bPwd);
            p.Controls.Add(bToggle);
            p.Controls.Add(bDel);
            p.Controls.Add(bRef);
            p.Controls.Add(bPolicy);
            p.Controls.Add(bGroup);
            p.Controls.Add(bGroupMgr);
            p.Controls.Add(bBook);
            Controls.Add(p);
        }

        void BuildList()
        {
            ShadowHost outer = new ShadowHost();
            outer.Dock = DockStyle.Fill;
            outer.Padding = new Padding(18, 14, 18, 14);

            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            card.Padding = new Padding(1, 1, 18, 1);
            Ui.Card(card, 12);

            list = new ListView();
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Theme.Card;
            list.ForeColor = Theme.TextMain;
            list.Font = new Font("Microsoft YaHei", 9F);
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;

            ImageList il = new ImageList();
            il.ImageSize = new Size(1, 30);
            list.SmallImageList = il;

            list.Columns.Add("用户名", 140);
            list.Columns.Add("密码", 128);
            list.Columns.Add("全名", 110);
            list.Columns.Add("状态", 70);
            list.Columns.Add("类型", 90);
            list.Columns.Add("说明", 158);
            list.Columns.Add("上次登录", 130);

            list.DoubleClick += delegate { EditSelected(); };
            Ui.DarkList(list);
            Ui.RoundControl(list, 11);

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Font = new Font("Microsoft YaHei", 9F);
            menu.Items.Add("编辑用户", null, delegate { EditSelected(); });
            menu.Items.Add("重置密码", null, delegate { ResetPassword(); });
            menu.Items.Add("启用 / 禁用", null, delegate { ToggleEnabled(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("删除用户", null, delegate { DeleteSelected(); });
            list.ContextMenuStrip = menu;

            card.Controls.Add(list);
            outer.Controls.Add(card);
            Controls.Add(outer);
        }

        void BuildFooter()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Bottom;
            p.Height = 42;
            p.BackColor = Theme.Bg;
            p.Padding = new Padding(20, 0, 20, 0);

            lblTip = new Label();
            lblTip.Dock = DockStyle.Fill;
            lblTip.Text = "提示：账户密码需符合系统密码策略；修改密码/删除等操作需要管理员权限。";
            lblTip.ForeColor = Theme.TextSub;
            lblTip.TextAlign = ContentAlignment.MiddleLeft;
            lblTip.Font = new Font("Microsoft YaHei", 8.5F);
            p.Controls.Add(lblTip);
            Controls.Add(p);
        }

        UserAccount Selected()
        {
            if (list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as UserAccount;
        }

        void RunBusy(Action a)
        {
            if (busy) return;
            busy = true;
            Cursor = Cursors.WaitCursor;
            try { a(); }
            catch (Exception ex)
            {
                UiMsg.Show(ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                busy = false;
                Cursor = Cursors.Default;
            }
        }

        void LoadUsers()
        {
            RunBusy(delegate { RefreshUsersNow(); });
        }

        /// <summary>真正重新枚举并重绘列表。可以在 RunBusy 内部调用（不会再被 busy 拦掉）。</summary>
        internal void RefreshUsersNow()
        {
            lastLoadAt = DateTime.Now;
            users = UserService.EnumUsers();
            Populate();
        }

        void Populate()
        {
            string keep = null;
            UserAccount cur = Selected();
            if (cur != null) keep = cur.Name;

            list.BeginUpdate();
            list.Items.Clear();
            foreach (UserAccount u in users)
            {
                ListViewItem it = new ListViewItem(u.Name);
                string pwd = PasswordBook.Get(u.Name);
                it.SubItems.Add(string.IsNullOrEmpty(pwd) ? "— 未记录" : pwd);
                it.SubItems.Add(u.FullName);
                it.SubItems.Add(u.StateText);
                it.SubItems.Add(u.RoleText);
                it.SubItems.Add(u.Comment);
                it.SubItems.Add(u.LastLogon.HasValue ? u.LastLogon.Value.ToString("yyyy-MM-dd HH:mm") : "从未登录");
                it.Tag = u;
                if (u.Disabled) it.ForeColor = Color.FromArgb(160, 167, 178);
                list.Items.Add(it);
                if (keep != null && u.Name == keep) it.Selected = true;
            }
            list.EndUpdate();
            lblTip.Text = "共 " + users.Count + " 个本机账户。“密码”列显示本软件设置过并记录的密码（Windows 不保存明文，其他密码显示“未记录”）。";
        }

        void NewUser()
        {
            using (UserDialog d = new UserDialog(null))
            {
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    LoadUsers();
                }
            }
        }

        void EditSelected()
        {
            UserAccount u = Selected();
            if (u == null) return;
            using (UserDialog d = new UserDialog(u))
            {
                if (d.ShowDialog(this) == DialogResult.OK) LoadUsers();
            }
        }

        void ResetPassword()
        {
            UserAccount u = Selected();
            if (u == null) return;
            using (PasswordDialog d = new PasswordDialog(u.Name))
            {
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    LoadUsers();
                    UiMsg.Show("已重置账户“" + u.Name + "”的密码。\r\n新密码已记录在列表的“密码”列。",
                        "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        void ToggleEnabled()
        {
            UserAccount u = Selected();
            if (u == null) return;
            bool disable = !u.Disabled;
            if (disable && u.Name.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase))
            {
                UiMsg.Show("不能禁用当前登录的账户。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (UiMsg.Show((disable ? "禁用" : "启用") + "账户“" + u.Name + "”？", "确认",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            ApplyEnabled(u, disable);
        }

        internal void ApplyEnabled(UserAccount u, bool disable)
        {
            RunBusy(delegate
            {
                uint flags = UserService.FlagsWith(u.Flags, UserService.UF_ACCOUNTDISABLE, disable);
                UserService.SetFlags(u.Name, flags);
                RefreshUsersNow();
            });
        }

        void DeleteSelected()
        {
            UserAccount u = Selected();
            if (u == null) return;
            if (u.Name.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase))
            {
                UiMsg.Show("不能删除当前登录的账户。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (u.Name.Equals("Administrator", StringComparison.OrdinalIgnoreCase))
            {
                if (UiMsg.Show("Administrator 是系统内置管理员账户，删除后可能影响系统管理。\r\n确定继续吗？",
                    "高风险操作", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            if (UiMsg.Show("确定删除用户“" + u.Name + "”吗？\r\n\r\n该账户的个人文件不会被删除，但该用户将无法再登录。",
                "确认删除", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            RunBusy(delegate
            {
                UserService.DeleteUser(u.Name);
                PasswordBook.Remove(u.Name);
                Fusion.OpsAudit.Write("用户", "删除本地用户", u.Name, true, u.Comment);
                RefreshUsersNow();
            });
        }

        // 新建用户组：组名 + 说明，建好后可直接在新建用户时选择
        void CreateGroupFlow()
        {
            string name = Fusion.Dlg.Input(this, "新建用户组", "用户组名称（例如 ScanUsers）", "", false);
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;
            string comment = Fusion.Dlg.Input(this, "新建用户组", "说明（可留空）", "运维总管创建的用户组", false);
            if (comment == null) comment = "";
            try
            {
                UserService.CreateGroup(name, comment.Trim());
                UiMsg.Show("用户组“" + name + "”已创建。\r\n\r\n新建用户时可在「用户组」下拉里选择它。",
                    "创建成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                UiMsg.Show(ex.Message, "创建用户组失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    // ── 用户组管理：列出所有本地组、查看成员、移出成员、删除组 ──
    class GroupManagerForm : Fusion.OpsForm
    {
        ListView lvGroups, lvMembers;
        Label lblGroupTip, lblMemberTip;
        string currentGroup;

        public GroupManagerForm()
            : base("用户组管理", "查看本地用户组与成员；可移出成员、删除自建组（系统内置组不可删除）",
                   new Size(880, 580))
        {
            Panel body = new Panel();
            body.Dock = DockStyle.Fill;
            body.BackColor = Fusion.Pal.Bg;
            body.Padding = new Padding(18, 8, 18, 0);

            Panel left = MakeCard(new Padding(1, 1, 1, 1));
            left.Dock = DockStyle.Left;
            left.Width = 340;

            lvGroups = MakeList();
            lvGroups.Columns.Add("用户组", 150);
            lvGroups.Columns.Add("成员", 56);
            lvGroups.Columns.Add("说明", 128);
            lvGroups.SelectedIndexChanged += delegate { LoadMembers(); };
            left.Controls.Add(lvGroups);

            Panel gap = new Panel();
            gap.Dock = DockStyle.Left;
            gap.Width = 12;
            gap.BackColor = Fusion.Pal.Bg;

            Panel right = MakeCard(new Padding(1, 1, 1, 1));
            right.Dock = DockStyle.Fill;

            lvMembers = MakeList();
            lvMembers.Columns.Add("成员账户", 300);
            right.Controls.Add(lvMembers);

            lblMemberTip = new Label();
            lblMemberTip.Dock = DockStyle.Top;
            lblMemberTip.Height = 30;
            lblMemberTip.TextAlign = ContentAlignment.MiddleLeft;
            lblMemberTip.Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            lblMemberTip.ForeColor = Fusion.Pal.Sub;
            lblMemberTip.BackColor = Fusion.Pal.Card;
            lblMemberTip.Padding = new Padding(12, 0, 0, 0);
            lblMemberTip.Text = "选择左侧用户组查看成员";
            right.Controls.Add(lblMemberTip);

            body.Controls.Add(right);
            body.Controls.Add(gap);
            body.Controls.Add(left);

            Panel foot = new Panel();
            foot.Dock = DockStyle.Bottom;
            foot.Height = 58;
            foot.BackColor = Fusion.Pal.Bg;

            lblGroupTip = new Label();
            lblGroupTip.AutoSize = false;
            lblGroupTip.ForeColor = Fusion.Pal.Sub;
            lblGroupTip.BackColor = Color.Transparent;
            lblGroupTip.Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            lblGroupTip.TextAlign = ContentAlignment.MiddleLeft;
            lblGroupTip.SetBounds(18, 18, 320, 22);
            lblGroupTip.Text = "加载中…";

            Fusion.GButton bNew = MakeBtn("新建组", false);
            bNew.SetBounds(ClientSize.Width - 448, 13, 88, 32);
            bNew.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bNew.Click += delegate { CreateGroup(); };

            Fusion.GButton bDel = MakeBtn("删除组", false);
            bDel.Kind = 2;
            bDel.SetBounds(ClientSize.Width - 352, 13, 88, 32);
            bDel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bDel.Click += delegate { DeleteGroup(); };

            Fusion.GButton bOut = MakeBtn("移出成员", false);
            bOut.SetBounds(ClientSize.Width - 256, 13, 96, 32);
            bOut.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bOut.Click += delegate { RemoveMember(); };

            Fusion.GButton bClose = MakeBtn("关闭", false);
            bClose.SetBounds(ClientSize.Width - 148, 13, 84, 32);
            bClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bClose.Click += delegate { Close(); };

            foot.Controls.Add(lblGroupTip);
            foot.Controls.Add(bNew);
            foot.Controls.Add(bDel);
            foot.Controls.Add(bOut);
            foot.Controls.Add(bClose);

            Controls.Add(body);
            Controls.Add(foot);
            Load += delegate { LoadGroups(); };
        }

        void LoadGroups()
        {
            List<string[]> rows = new List<string[]>();
            try
            {
                foreach (string[] g in UserService.ListGroupInfos())
                    rows.Add(new string[] { g[0], g[2], g[1] });
            }
            catch (Exception ex)
            {
                Fusion.Dlg.Show(this, "读取用户组失败：\r\n" + ex.Message, "用户组管理",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            FillRows(lvGroups, rows);
            lblGroupTip.Text = "共 " + rows.Count + " 个本地用户组";
            if (lvGroups.Items.Count > 0 && lvGroups.SelectedItems.Count == 0)
                lvGroups.Items[0].Selected = true;
            LoadMembers();
        }

        void LoadMembers()
        {
            lvMembers.Items.Clear();
            currentGroup = null;
            if (lvGroups.SelectedItems.Count == 0)
            {
                lblMemberTip.Text = "选择左侧用户组查看成员";
                return;
            }
            currentGroup = lvGroups.SelectedItems[0].Text;
            List<string> ms = new List<string>();
            try { ms = UserService.ListGroupMembers(currentGroup); }
            catch (Exception ex) { lblMemberTip.Text = "读取成员失败：" + ex.Message; return; }
            foreach (string m in ms) lvMembers.Items.Add(new ListViewItem(m));
            lblMemberTip.Text = "用户组「" + currentGroup + "」共有 " + ms.Count + " 个成员（双击成员可移出）";
        }

        void CreateGroup()
        {
            string name = Fusion.Dlg.Input(this, "新建用户组", "用户组名称（例如 ScanUsers）", "", false);
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;
            string comment = Fusion.Dlg.Input(this, "新建用户组", "说明（可留空）", "运维总管创建的用户组", false);
            if (comment == null) comment = "";
            try
            {
                UserService.CreateGroup(name, comment.Trim());
                Fusion.OpsAudit.Write("用户组", "新建用户组", name, true, comment);
                LoadGroups();
            }
            catch (Exception ex)
            {
                Fusion.OpsAudit.Write("用户组", "新建用户组", name, false, ex.Message);
                Fusion.Dlg.Show(this, ex.Message, "创建失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void DeleteGroup()
        {
            if (currentGroup == null) { Fusion.Dlg.Show(this, "请先在左侧选择一个用户组。", "删除用户组", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (IsBuiltin(currentGroup))
            {
                Fusion.Dlg.Show(this, "「" + currentGroup + "」是 Windows 内置用户组，不能删除。", "删除用户组",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            int cnt = lvMembers.Items.Count;
            if (cnt > 0)
            {
                Fusion.Dlg.Show(this, "「" + currentGroup + "」里还有 " + cnt + " 个成员。\r\n\r\n请先把成员移出（或直接把用户删掉），再删除这个组。",
                    "删除用户组", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (Fusion.Dlg.Show(this, "确定删除用户组「" + currentGroup + "」吗？\r\n\r\n删除后不可恢复；若共享权限里引用过该组，需要重新分配权限。",
                "删除用户组", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                UserService.DeleteGroup(currentGroup);
                Fusion.OpsAudit.Write("用户组", "删除用户组", currentGroup, true, "");
                LoadGroups();
            }
            catch (Exception ex)
            {
                Fusion.OpsAudit.Write("用户组", "删除用户组", currentGroup, false, ex.Message);
                Fusion.Dlg.Show(this, ex.Message, "删除失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void RemoveMember()
        {
            if (currentGroup == null) return;
            if (lvMembers.SelectedItems.Count == 0)
            {
                Fusion.Dlg.Show(this, "请先在右侧选择要移出的成员。", "移出成员", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string member = lvMembers.SelectedItems[0].Text;
            if (Fusion.Dlg.Show(this, "把「" + member + "」从用户组「" + currentGroup + "」里移出吗？\r\n\r\n只移除组成员关系，不会删除该用户账户。",
                "移出成员", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                UserService.RemoveFromGroup(currentGroup, member);
                Fusion.OpsAudit.Write("用户组", "移出组成员", currentGroup + " ← " + member, true, "");
            }
            catch (Exception ex)
            {
                Fusion.OpsAudit.Write("用户组", "移出组成员", currentGroup + " ← " + member, false, ex.Message);
                Fusion.Dlg.Show(this, ex.Message, "移出失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            LoadGroups();
        }

        static bool IsBuiltin(string g)
        {
            string[] names = new string[] {
                "Administrators", "Users", "Guests", "Power Users", "Backup Operators",
                "Remote Desktop Users", "Network Configuration Operators", "Performance Monitor Users",
                "Performance Log Users", "Distributed COM Users", "IIS_IUSRS", "Cryptographic Operators",
                "Event Log Readers", "Certificate Service DCOM Access", "Replicator",
                "Remote Management Users", "System Managed Accounts Group", "Device Owners",
                "Storage Replica Administrators", "Hyper-V Administrators", "Access Control Assistance Operators"
            };
            foreach (string n in names)
                if (string.Equals(n, g, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    class UserDialog : Form
    {
        public UserAccount Editing;
        TextBox txtName, txtPwd, txtPwd2, txtFull, txtComment;
        CheckBox chkAdmin, chkDisabled, chkNoExpire, chkCannotChange, chkNextLogon, chkShowPwd;
        ComboBox cmbGroup;
        Label lblPwdHint;
        FlatButton btnOk;
        string originalPwd;

        bool IsCreate { get { return Editing == null; } }

        public UserDialog(UserAccount editing)
        {
            Editing = editing;
            bool create = IsCreate;

            Text = create ? "新建本机用户" : "编辑用户 · " + editing.Name;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(500, 572);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            int lx = 24, lw = 452;

            Label l1 = MkLabel("用户名（登录时使用）");
            l1.Location = new Point(lx, 16);
            txtName = MkText();
            txtName.SetBounds(lx, 38, lw, 27);
            if (!create) { txtName.ReadOnly = true; txtName.BackColor = Theme.CardAlt; }

            Label l2 = MkLabel(create ? "密码" : "密码（已显示记录的当前密码，留空表示不修改）");
            l2.Location = new Point(lx, 74);
            txtPwd = MkText();
            txtPwd.UseSystemPasswordChar = true;
            txtPwd.SetBounds(lx, 96, 336, 27);

            FlatButton btnGen = new FlatButton();
            btnGen.Text = "随机生成";
            btnGen.SetBounds(368, 96, 104, 27);
            btnGen.Click += delegate { GenPassword(); };

            Label l3 = MkLabel("确认密码");
            l3.Location = new Point(lx, 132);
            txtPwd2 = MkText();
            txtPwd2.UseSystemPasswordChar = true;
            txtPwd2.SetBounds(lx, 154, 336, 27);

            chkShowPwd = new Ui.DarkCheck();
            chkShowPwd.Text = "显示密码";
            chkShowPwd.AutoSize = true;
            chkShowPwd.Location = new Point(368, 158);
            chkShowPwd.CheckedChanged += delegate
            {
                txtPwd.UseSystemPasswordChar = !chkShowPwd.Checked;
                txtPwd2.UseSystemPasswordChar = !chkShowPwd.Checked;
            };

            Label l4 = MkLabel("全名（可选）");
            l4.Location = new Point(lx, 190);
            txtFull = MkText();
            txtFull.SetBounds(lx, 212, lw, 27);

            Label l5 = MkLabel("说明（可选）");
            l5.Location = new Point(lx, 248);
            txtComment = MkText();
            txtComment.SetBounds(lx, 270, lw, 27);

            chkAdmin = new Ui.DarkCheck();
            chkAdmin.Text = "管理员账户（可管理共享和用户）";
            chkAdmin.AutoSize = true;
            chkAdmin.Location = new Point(lx, 310);

            chkDisabled = new Ui.DarkCheck();
            chkDisabled.Text = "账户已禁用";
            chkDisabled.AutoSize = true;
            chkDisabled.Location = new Point(lx, 336);

            chkNoExpire = new Ui.DarkCheck();
            chkNoExpire.Text = "密码永不过期";
            chkNoExpire.AutoSize = true;
            chkNoExpire.Checked = true;
            chkNoExpire.Location = new Point(lx, 362);

            chkCannotChange = new Ui.DarkCheck();
            chkCannotChange.Text = "用户不能更改自己的密码（只能由管理员重置）";
            chkCannotChange.AutoSize = true;
            chkCannotChange.Location = new Point(lx, 388);

            chkNextLogon = new Ui.DarkCheck();
            chkNextLogon.Text = "下次登录时必须更改密码";
            chkNextLogon.AutoSize = true;
            chkNextLogon.Location = new Point(lx, 414);

            // 用户组：创建 / 保存时把账户加入所选组（默认 Users）
            Label lGroup = MkLabel("用户组（保存后自动加入该组）");
            lGroup.Location = new Point(lx, 440);
            cmbGroup = new ComboBox();
            cmbGroup.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbGroup.Font = new Font("Microsoft YaHei", 9.5F);
            cmbGroup.SetBounds(lx, 462, 220, 26);
            try
            {
                List<string> gs = UserService.ListGroups();
                foreach (string g in gs) cmbGroup.Items.Add(g);
                if (!cmbGroup.Items.Contains("Users")) cmbGroup.Items.Add("Users");
                cmbGroup.SelectedItem = "Users";
            }
            catch
            {
                cmbGroup.Items.Add("Users");
                cmbGroup.SelectedIndex = 0;
            }

            FlatButton btnNewGroup = new FlatButton();
            btnNewGroup.Text = "新建组…";
            btnNewGroup.SetBounds(256, 462, 100, 26);
            btnNewGroup.Click += delegate
            {
                string gn = Fusion.Dlg.Input(this, "新建用户组", "用户组名称", "", false);
                if (gn == null) return;
                gn = gn.Trim();
                if (gn.Length == 0) return;
                try
                {
                    UserService.CreateGroup(gn, "运维总管创建的用户组");
                    cmbGroup.Items.Add(gn);
                    cmbGroup.SelectedItem = gn;
                }
                catch (Exception ex)
                {
                    UiMsg.Show(ex.Message, "创建用户组失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            lblPwdHint = new Label();
            lblPwdHint.AutoSize = false;
            lblPwdHint.ForeColor = Theme.TextSub;
            lblPwdHint.Font = new Font("Microsoft YaHei", 8F);
            lblPwdHint.SetBounds(lx, 496, lw, 22);
            lblPwdHint.Text = "密码需满足系统密码策略；建议至少 8 位，含大小写字母和数字。";
            try
            {
                UserService.PasswordPolicy pp = UserService.GetPasswordPolicy();
                lblPwdHint.Text = "系统策略：至少 " + pp.MinLength + " 位"
                    + (pp.MaxAgeDays == UserService.PW_FOREVER ? "，密码永不过期" : "，每 " + pp.MaxAgeDays + " 天更换")
                    + "；此处设置的密码会记录在软件里，方便查看。";
            }
            catch { }

            Panel divider = new Panel();
            divider.BackColor = Theme.Line;
            divider.SetBounds(0, 524, ClientSize.Width, 1);

            btnOk = new FlatButton();
            btnOk.Text = create ? "创建用户" : "保存修改";
            btnOk.SetBounds(280, 532, 104, 32);
            btnOk.Fill = Fusion.Pal.Primary;
            btnOk.Border = Fusion.Pal.Primary;
            btnOk.TextColor = Color.White;
            btnOk.Click += delegate { DoSave(); };

            FlatButton btnCancel = new FlatButton();
            btnCancel.Text = "取消";
            btnCancel.SetBounds(392, 532, 84, 32);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(l1); Controls.Add(txtName);
            Controls.Add(l2); Controls.Add(txtPwd); Controls.Add(btnGen);
            Controls.Add(l3); Controls.Add(txtPwd2); Controls.Add(chkShowPwd);
            Controls.Add(l4); Controls.Add(txtFull);
            Controls.Add(l5); Controls.Add(txtComment);
            Controls.Add(chkAdmin); Controls.Add(chkDisabled); Controls.Add(chkNoExpire);
            Controls.Add(chkCannotChange); Controls.Add(chkNextLogon);
            Controls.Add(lGroup); Controls.Add(cmbGroup); Controls.Add(btnNewGroup);
            Controls.Add(lblPwdHint); Controls.Add(divider);
            Controls.Add(btnOk); Controls.Add(btnCancel);

            if (!create) LoadExisting();
        }

        Label MkLabel(string text)
        {            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = Theme.TextSub;
            l.Font = new Font("Microsoft YaHei", 8.5F);
            return l;
        }

        TextBox MkText()
        {
            TextBox t = new TextBox();
            t.BorderStyle = BorderStyle.FixedSingle;
            t.Font = new Font("Microsoft YaHei", 9.5F);
            return t;
        }

        void GenPassword()
        {
            string pwd = RandomPwd(8);
            txtPwd.Text = pwd;
            txtPwd2.Text = pwd;
            chkShowPwd.Checked = true;
            try { Clipboard.SetText(pwd); } catch { }
            lblPwdHint.Text = "已生成 8 位随机密码：" + pwd + "（已复制到剪贴板，保存后会自动记录）";
        }

        internal static string RandomPwd(int len)
        {
            const string lower = "abcdefghijkmnpqrstuvwxyz";
            const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
            const string digit = "23456789";
            string all = lower + upper + digit;
            Random r = new Random(Guid.NewGuid().GetHashCode());
            StringBuilder sb = new StringBuilder();
            sb.Append(lower[r.Next(lower.Length)]);
            sb.Append(upper[r.Next(upper.Length)]);
            sb.Append(digit[r.Next(digit.Length)]);
            while (sb.Length < len) sb.Append(all[r.Next(all.Length)]);
            char[] arr = sb.ToString().ToCharArray();
            for (int i = arr.Length - 1; i > 0; i--)
            {
                int j = r.Next(i + 1);
                char t = arr[i];
                arr[i] = arr[j];
                arr[j] = t;
            }
            return new string(arr);
        }

        void LoadExisting()
        {
            txtName.Text = Editing.Name;
            txtFull.Text = Editing.FullName;
            txtComment.Text = Editing.Comment;
            chkAdmin.Checked = Editing.IsAdmin;
            chkDisabled.Checked = Editing.Disabled;
            chkNoExpire.Checked = (Editing.Flags & UserService.UF_DONT_EXPIRE_PASSWD) != 0;
            chkCannotChange.Checked = (Editing.Flags & UserService.UF_PASSWD_CANT_CHANGE) != 0;
            chkNextLogon.Checked = false;

            string saved = PasswordBook.Get(Editing.Name);
            if (!string.IsNullOrEmpty(saved))
            {
                txtPwd.Text = saved;
                txtPwd2.Text = saved;
                originalPwd = saved;
            }
        }

        static readonly char[] BadChars = new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|', '[', ']', ';', ',', '+', '=', '@' };

        void DoSave()
        {
            string name = txtName.Text.Trim();
            string pwd = txtPwd.Text;
            string pwd2 = txtPwd2.Text;

            if (IsCreate)
            {
                if (name.Length == 0)
                {
                    UiMsg.Show("请填写用户名。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (name.IndexOfAny(BadChars) >= 0 || name.EndsWith("."))
                {
                    UiMsg.Show("用户名不能包含 \\ / : * ? \" < > | [ ] ; , + = @ 等字符，也不能以点结尾。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (name.Length > 20)
                {
                    UiMsg.Show("用户名最多 20 个字符。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (pwd.Length == 0)
                {
                    UiMsg.Show("请设置密码（系统通常不允许空密码账户）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (pwd != pwd2)
                {
                    UiMsg.Show("两次输入的密码不一致。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }
            else if (pwd.Length > 0 && pwd != pwd2)
            {
                UiMsg.Show("两次输入的密码不一致。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            btnOk.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                if (IsCreate)
                {
                    UserService.CreateUser(name, pwd, txtFull.Text.Trim(), txtComment.Text.Trim(),
                        chkAdmin.Checked, chkDisabled.Checked, chkNoExpire.Checked, chkCannotChange.Checked);
                    PasswordBook.Set(name, pwd);
                    if (chkNextLogon.Checked) UserService.SetNextLogonChange(name, true);
                    string grpErr1 = "";
                    if (cmbGroup.SelectedItem != null)
                    {
                        try { UserService.AddToGroup(cmbGroup.SelectedItem.ToString(), name); }
                        catch (Exception gex) { grpErr1 = "\r\n\r\n注意：加入用户组失败（" + gex.Message + "），可稍后在「用户组」里重试。"; }
                    }
                    string pwdHint = PasswordBook.LastSaveError.Length > 0
                        ? "\r\n\r\n注意：密码记录文件写入失败（" + PasswordBook.LastSaveError + "），密码没有保存到本机记录，请自行记好。"
                        : "";
                    UiMsg.Show("用户“" + name + "”已创建。\r\n\r\n密码已记录在软件的“密码”列里，方便随时查看；\r\n局域网访问共享时，用这个用户名和密码登录即可。" + pwdHint + grpErr1,
                        "创建成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    if (pwd.Length > 0 && pwd != originalPwd)
                    {
                        UserService.SetPassword(Editing.Name, pwd);
                        PasswordBook.Set(Editing.Name, pwd);
                    }
                    else if (pwd.Length > 0)
                    {
                        PasswordBook.Set(Editing.Name, pwd);
                    }
                    UserService.SetFullName(Editing.Name, txtFull.Text.Trim());
                    UserService.SetComment(Editing.Name, txtComment.Text.Trim());

                    uint flags = Editing.Flags;
                    flags = UserService.FlagsWith(flags, UserService.UF_ACCOUNTDISABLE, chkDisabled.Checked);
                    flags = UserService.FlagsWith(flags, UserService.UF_DONT_EXPIRE_PASSWD, chkNoExpire.Checked);
                    flags = UserService.FlagsWith(flags, UserService.UF_PASSWD_CANT_CHANGE, chkCannotChange.Checked);
                    if (flags != Editing.Flags) UserService.SetFlags(Editing.Name, flags);

                    if (chkNextLogon.Checked)
                    {
                        if (pwd.Length > 0)
                        {
                            DialogResult r = UiMsg.Show(
                                "你刚刚为该用户设置了新密码，同时又勾选了“下次登录时必须更改密码”。\r\n确定要继续吗？",
                                "请确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                            if (r != DialogResult.Yes) return;
                        }
                        UserService.SetNextLogonChange(Editing.Name, true);
                    }

                    if (chkAdmin.Checked != Editing.IsAdmin)
                    {
                        if (!chkAdmin.Checked && Editing.Name.Equals(Environment.UserName, StringComparison.OrdinalIgnoreCase))
                        {
                            UiMsg.Show("该账户是当前登录账户，取消其管理员身份可能导致你无法再管理本机，已跳过此项修改。",
                                "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        else
                        {
                            UserService.SetAdmin(Editing.Name, chkAdmin.Checked);
                        }
                    }
                    string pwdHint2 = (pwd.Length > 0 && PasswordBook.LastSaveError.Length > 0)
                        ? "\r\n\r\n注意：密码记录文件写入失败（" + PasswordBook.LastSaveError + "），密码没有保存到本机记录，请自行记好。"
                        : "";
                    string grpErr2 = "";
                    if (cmbGroup.SelectedItem != null)
                    {
                        try { UserService.AddToGroup(cmbGroup.SelectedItem.ToString(), Editing.Name); }
                        catch (Exception gex) { grpErr2 = "\r\n\r\n注意：加入用户组失败（" + gex.Message + "）。"; }
                    }
                    UiMsg.Show("用户“" + Editing.Name + "”的设置已保存。" + pwdHint2 + grpErr2, "保存成功",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                UiMsg.Show(ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                btnOk.Enabled = true;
            }
        }
    }

    class PasswordDialog : Form
    {
        public string UserName;
        TextBox txtPwd, txtPwd2;
        FlatButton btnOk;

        public PasswordDialog(string userName)
        {
            UserName = userName;
            Text = "重置密码 · " + userName;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(420, 224);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);

            Label t = new Label();
            t.Text = "为账户“" + userName + "”设置新密码";
            t.AutoSize = true;
            t.Font = new Font("Microsoft YaHei", 10F, FontStyle.Bold);
            t.ForeColor = Theme.TextMain;
            t.Location = new Point(24, 18);

            Label l1 = new Label();
            l1.Text = "新密码";
            l1.AutoSize = true;
            l1.ForeColor = Theme.TextSub;
            l1.Font = new Font("Microsoft YaHei", 8.5F);
            l1.Location = new Point(24, 54);

            txtPwd = new TextBox();
            txtPwd.UseSystemPasswordChar = true;
            txtPwd.BorderStyle = BorderStyle.FixedSingle;
            txtPwd.Font = new Font("Microsoft YaHei", 9.5F);
            txtPwd.SetBounds(24, 74, 372, 27);

            Label l2 = new Label();
            l2.Text = "确认新密码";
            l2.AutoSize = true;
            l2.ForeColor = Theme.TextSub;
            l2.Font = new Font("Microsoft YaHei", 8.5F);
            l2.Location = new Point(24, 110);

            txtPwd2 = new TextBox();
            txtPwd2.UseSystemPasswordChar = true;
            txtPwd2.BorderStyle = BorderStyle.FixedSingle;
            txtPwd2.Font = new Font("Microsoft YaHei", 9.5F);
            txtPwd2.SetBounds(24, 130, 372, 27);

            btnOk = new FlatButton();
            btnOk.Text = "确定修改";
            btnOk.SetBounds(200, 176, 100, 32);
            btnOk.Fill = Fusion.Pal.Primary;
            btnOk.Border = Fusion.Pal.Primary;
            btnOk.TextColor = Color.White;
            btnOk.Click += delegate
            {
                if (txtPwd.Text.Length == 0)
                {
                    UiMsg.Show("请输入新密码。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (txtPwd.Text != txtPwd2.Text)
                {
                    UiMsg.Show("两次输入的密码不一致。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try
                {
                    Cursor = Cursors.WaitCursor;
                    UserService.SetPassword(UserName, txtPwd.Text);
                    PasswordBook.Set(UserName, txtPwd.Text);
                    DialogResult = DialogResult.OK;
                    Close();
                }
                catch (Exception ex)
                {
                    UiMsg.Show(ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                finally { Cursor = Cursors.Default; }
            };

            FlatButton btnCancel = new FlatButton();
            btnCancel.Text = "取消";
            btnCancel.SetBounds(312, 176, 84, 32);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(t);
            Controls.Add(l1); Controls.Add(txtPwd);
            Controls.Add(l2); Controls.Add(txtPwd2);
            Controls.Add(btnOk); Controls.Add(btnCancel);
        }
    }

    class PasswordPolicyForm : Form
    {
        NumericUpDown numMinLen, numMaxAge, numMinAge, numHistory, numLockout, numLockDuration, numLockWindow;
        CheckBox chkNeverExpire, chkComplex;
        FlatButton btnSave;
        Label lblMsg;
        UserService.PasswordPolicy original;
        bool originalComplex;

        public PasswordPolicyForm()
        {
            Text = "密码策略 · 本机账户";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(600, 518);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = "本机密码策略";
            title.Font = new Font("Microsoft YaHei", 11.5F, FontStyle.Bold);
            title.ForeColor = Theme.TextMain;
            title.AutoSize = true;
            title.Location = new Point(26, 14);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "这些规则对这台电脑上的所有本机账户生效";
            sub.Font = new Font("Microsoft YaHei", 8F);
            sub.ForeColor = Theme.TextSub;
            sub.AutoSize = true;
            sub.Location = new Point(28, 40);
            Controls.Add(sub);

            MkLabel("密码最小长度", 60);
            numMinLen = MkNum(56, 0, 14, 80);
            MkUnit("位（0 = 不限制）", 300, 56);

            MkLabel("密码最长使用期限", 96);
            numMaxAge = MkNum(92, 1, 999, 80);
            MkUnit("天", 300, 92);
            chkNeverExpire = new Ui.DarkCheck();
            chkNeverExpire.Text = "永不过期";
            chkNeverExpire.AutoSize = true;
            chkNeverExpire.Location = new Point(336, 94);
            chkNeverExpire.CheckedChanged += delegate { numMaxAge.Enabled = !chkNeverExpire.Checked; };
            Controls.Add(chkNeverExpire);

            MkLabel("密码最短使用期限", 132);
            numMinAge = MkNum(128, 0, 998, 80);
            MkUnit("天（0 = 可立即修改）", 300, 128);

            MkLabel("强制密码历史记录", 168);
            numHistory = MkNum(164, 0, 24, 80);
            MkUnit("个（0 = 不记忆旧密码）", 300, 164);

            chkComplex = new Ui.DarkCheck();
            chkComplex.Text = "密码必须符合复杂性要求";
            chkComplex.AutoSize = true;
            chkComplex.Font = new Font("Microsoft YaHei", 9F, FontStyle.Bold);
            chkComplex.Location = new Point(28, 204);
            Controls.Add(chkComplex);

            Label complexTip = new Label();
            complexTip.Text = "至少 6 位，且包含大写字母、小写字母、数字、符号中的至少 3 类";
            complexTip.Font = new Font("Microsoft YaHei", 8F);
            complexTip.ForeColor = Theme.TextSub;
            complexTip.AutoSize = true;
            complexTip.Location = new Point(48, 228);
            Controls.Add(complexTip);

            Panel sep = new Panel();
            sep.BackColor = Theme.Line;
            sep.SetBounds(28, 256, 544, 1);
            Controls.Add(sep);

            Label g = new Label();
            g.Text = "账户锁定（防止别人反复猜测密码）";
            g.Font = new Font("Microsoft YaHei", 9F, FontStyle.Bold);
            g.ForeColor = Theme.TextMain;
            g.AutoSize = true;
            g.Location = new Point(28, 268);
            Controls.Add(g);

            MkLabel("锁定阈值", 302);
            numLockout = MkNum(298, 0, 999, 80);
            MkUnit("次错误密码（0 = 不锁定）", 300, 298);
            numLockout.ValueChanged += delegate
            {
                bool on = numLockout.Value > 0;
                numLockDuration.Enabled = on;
                numLockWindow.Enabled = on;
            };

            MkLabel("账户锁定时长", 338);
            numLockDuration = MkNum(334, 1, 99999, 80);
            MkUnit("分钟", 300, 334);

            MkLabel("重置锁定计数器", 374);
            numLockWindow = MkNum(370, 1, 99999, 80);
            MkUnit("分钟（须不小于锁定时长）", 300, 370);

            lblMsg = new Label();
            lblMsg.Font = new Font("Microsoft YaHei", 8F);
            lblMsg.ForeColor = Theme.TextSub;
            lblMsg.SetBounds(28, 412, 544, 40);
            lblMsg.Text = "修改后立即生效：之后新设置的密码必须符合新规则，已存在的密码不会被强制改动。\r\n提示：如果你自己也在用本机账户，请确保记得密码，避免被锁定。";
            Controls.Add(lblMsg);

            Panel divider = new Panel();
            divider.BackColor = Theme.Line;
            divider.SetBounds(0, 460, ClientSize.Width, 1);
            Controls.Add(divider);

            btnSave = new FlatButton();
            btnSave.Text = "保存策略";
            btnSave.SetBounds(376, 472, 104, 32);
            btnSave.Fill = Fusion.Pal.Primary;
            btnSave.Border = Fusion.Pal.Primary;
            btnSave.TextColor = Color.White;
            btnSave.Click += delegate { Save(); };
            Controls.Add(btnSave);

            FlatButton btnCancel = new FlatButton();
            btnCancel.Text = "取消";
            btnCancel.SetBounds(488, 472, 84, 32);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnCancel);

            AcceptButton = btnSave;
            CancelButton = btnCancel;

            Load += delegate { LoadData(); };
        }

        void MkLabel(string text, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = Theme.TextSub;
            l.Font = new Font("Microsoft YaHei", 8.5F);
            l.Location = new Point(28, y + 5);
            Controls.Add(l);
        }

        void MkUnit(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = Theme.TextMain;
            l.Font = new Font("Microsoft YaHei", 9F);
            l.Location = new Point(x, y + 5);
            Controls.Add(l);
        }

        NumericUpDown MkNum(int y, int min, int max, int width)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.SetBounds(210, y, width, 27);
            n.Font = new Font("Microsoft YaHei", 9.5F);
            n.TextAlign = HorizontalAlignment.Left;
            Controls.Add(n);
            return n;
        }

        static int Clamp(long v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return (int)v;
        }

        void LoadData()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                original = UserService.GetPasswordPolicy();
                originalComplex = UserService.GetPasswordComplexity();

                numMinLen.Value = Clamp(original.MinLength, 0, 14);
                chkNeverExpire.Checked = original.MaxAgeDays >= UserService.PW_FOREVER;
                numMaxAge.Value = chkNeverExpire.Checked ? 60 : Clamp(original.MaxAgeDays, 1, 999);
                numMaxAge.Enabled = !chkNeverExpire.Checked;
                numMinAge.Value = Clamp(original.MinAgeDays, 0, 998);
                numHistory.Value = Clamp(original.History, 0, 24);
                chkComplex.Checked = originalComplex;
                numLockout.Value = Clamp(original.LockoutThreshold, 0, 999);
                numLockDuration.Value = Clamp(original.LockoutDurationMin >= UserService.PW_FOREVER
                    ? 99999 : original.LockoutDurationMin, 1, 99999);
                numLockWindow.Value = Clamp(original.LockoutWindowMin, 1, 99999);
                bool lockOn = numLockout.Value > 0;
                numLockDuration.Enabled = lockOn;
                numLockWindow.Enabled = lockOn;
            }
            catch (Exception ex)
            {
                UiMsg.Show("读取密码策略失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { Cursor = Cursors.Default; }
        }

        void Save()
        {
            UserService.PasswordPolicy p = new UserService.PasswordPolicy();
            p.MinLength = (uint)numMinLen.Value;
            p.MaxAgeDays = chkNeverExpire.Checked ? UserService.PW_FOREVER : (uint)numMaxAge.Value;
            p.MinAgeDays = (uint)numMinAge.Value;
            p.History = (uint)numHistory.Value;
            p.ForceLogoff = original == null ? UserService.PW_FOREVER : original.ForceLogoff;
            p.LockoutThreshold = (uint)numLockout.Value;
            p.LockoutDurationMin = (uint)numLockDuration.Value;
            p.LockoutWindowMin = (uint)numLockWindow.Value;

            if (p.MaxAgeDays != UserService.PW_FOREVER && p.MinAgeDays > p.MaxAgeDays)
            {
                UiMsg.Show("“密码最短使用期限”不能大于“密码最长使用期限”。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (p.LockoutWindowMin < p.LockoutDurationMin)
            {
                UiMsg.Show("“重置锁定计数器”的分钟数不能小于“账户锁定时长”。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            btnSave.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                UserService.SetPasswordPolicy(p);
                if (original == null || chkComplex.Checked != originalComplex)
                {
                    lblMsg.Text = "正在应用密码复杂性策略，请稍候…";
                    Application.DoEvents();
                    UserService.SetPasswordComplexity(chkComplex.Checked);
                }
                UiMsg.Show("密码策略已保存并立即生效。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                UiMsg.Show(ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                Cursor = Cursors.Default;
                btnSave.Enabled = true;
            }
        }
    }

    /// <summary>
    /// 记录"由本软件设置过的账户密码"，方便管理员查看并告知局域网使用者。
    /// Windows 系统本身不保存明文密码，所以这里只记录本软件经手设置的密码。
    /// 文件做简单混淆存储，放在程序目录下，避免明文暴露。
    /// </summary>
    static class PasswordBook
    {
        static Dictionary<string, string> cache;
        static readonly string[] Key = new string[] { "s", "h", "a", "r", "e", "2", "0", "2", "6" };

        static string SafeMachineName()
        {
            string m = Environment.MachineName;
            if (string.IsNullOrEmpty(m)) m = "PC";
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder();
            foreach (char c in m)
                sb.Append(Array.IndexOf(bad, c) >= 0 ? '_' : c);
            return sb.ToString();
        }

        /// <summary>记录文件按计算机名区分，换电脑使用不会互相覆盖或串密码。</summary>
        static string FilePath
        {
            get
            {
                string name = "密码记录_" + SafeMachineName() + ".dat";
                try { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), name); }
                catch { return Path.Combine(Path.GetTempPath(), name); }
            }
        }

        /// <summary>旧版本用的固定文件名，首次运行时自动迁移。</summary>
        static string LegacyPath
        {
            get
            {
                try { return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "密码记录.dat"); }
                catch { return Path.Combine(Path.GetTempPath(), "密码记录.dat"); }
            }
        }

        // DPAPI 加密结果带该前缀，便于与旧版 XOR+Base64 数据区分
        const string DpapiPrefix = "DPAPI1:";

        static string Enc(string text)
        {
            byte[] b = Encoding.UTF8.GetBytes(text == null ? "" : text);
            byte[] p = ProtectedData.Protect(b, null, DataProtectionScope.CurrentUser);
            return DpapiPrefix + Convert.ToBase64String(p);
        }

        static string Dec(string text)
        {
            if (text == null) return "";
            if (text.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                // 新版：Windows DPAPI（当前用户），密钥由系统托管，文件被拷走也解不开
                try
                {
                    byte[] p = Convert.FromBase64String(text.Substring(DpapiPrefix.Length));
                    byte[] b = ProtectedData.Unprotect(p, null, DataProtectionScope.CurrentUser);
                    return Encoding.UTF8.GetString(b);
                }
                catch { return ""; }
            }
            // 旧版：固定密钥 XOR + Base64，保留这条分支以兼容历史 .dat 文件
            try
            {
                byte[] b = Convert.FromBase64String(text);
                for (int i = 0; i < b.Length; i++)
                    b[i] = (byte)(b[i] ^ (byte)Key[i % Key.Length][0]);
                return Encoding.UTF8.GetString(b);
            }
            catch { return ""; }
        }

        static Dictionary<string, string> All()
        {
            if (cache != null) return cache;
            cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bool fromLegacy = false;
            try
            {
                string src = FilePath;
                if (!File.Exists(src) && File.Exists(LegacyPath))
                {
                    src = LegacyPath;
                    fromLegacy = true;
                }
                if (File.Exists(src))
                {
                    foreach (string line in File.ReadAllLines(src, Encoding.UTF8))
                    {
                        int tab = line.IndexOf('\t');
                        if (tab <= 0) continue;
                        string name = line.Substring(0, tab).Trim();
                        if (name.Length == 0) continue;
                        cache[name] = Dec(line.Substring(tab + 1).Trim());
                    }
                }
            }
            catch { }

            if (fromLegacy)
            {
                // 把旧文件名迁移成“带计算机名”的新文件，删掉旧文件避免混淆
                Save();
                try { File.Delete(LegacyPath); }
                catch { }
            }
            return cache;
        }

        /// <summary>最近一次保存失败的原因（空串表示保存正常），供界面提示使用。</summary>
        public static string LastSaveError = "";

        static bool Save()
        {
            try
            {
                List<string> lines = new List<string>();
                foreach (KeyValuePair<string, string> kv in All())
                {
                    if (kv.Key.Length == 0) continue;
                    lines.Add(kv.Key + "\t" + Enc(kv.Value));
                }
                File.WriteAllLines(FilePath, lines.ToArray(), new UTF8Encoding(false));
                LastSaveError = "";
                return true;
            }
            catch (Exception ex)
            {
                // 写盘失败（目录只读、文件被占用等）时记下原因，不再静默“成功”
                LastSaveError = ex.Message;
                return false;
            }
        }

        public static string Get(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string v;
            return All().TryGetValue(name, out v) ? v : null;
        }

        public static void Set(string name, string pwd)
        {
            if (string.IsNullOrEmpty(name)) return;
            All()[name] = pwd == null ? "" : pwd;
            Save();
        }

        public static void Remove(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (All().Remove(name)) Save();
        }

        /// <summary>程序目录下所有“密码记录*.dat”文件（含旧版命名）。</summary>
        public static List<string> RecordFiles()
        {
            List<string> r = new List<string>();
            try
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return r;
                string[] fs = Directory.GetFiles(dir, "密码记录*.dat");
                Array.Sort(fs);
                r.AddRange(fs);
            }
            catch { }
            return r;
        }

        public static string MachineOf(string file)
        {
            string n = Path.GetFileNameWithoutExtension(file);
            const string prefix = "密码记录_";
            if (n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string m = n.Substring(prefix.Length);
                return m.Length == 0 ? "(未知计算机)" : m;
            }
            if (string.Equals(n, "密码记录", StringComparison.OrdinalIgnoreCase)) return "(旧版记录)";
            return n;
        }

        /// <summary>读取任意记录文件，不影响当前缓存。</summary>
        public static Dictionary<string, string> ReadFileStatic(string path)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    string name = line.Substring(0, tab).Trim();
                    if (name.Length == 0) continue;
                    d[name] = Dec(line.Substring(tab + 1).Trim());
                }
            }
            catch { }
            return d;
        }
    }

    /// <summary>
    /// 查看各台电脑留下的密码记录文件，方便客户忘记密码时查询并告知。
    /// </summary>
    class PasswordBookForm : Form
    {
        class Entry
        {
            public string Path;
            public string Title;
            public override string ToString() { return Title; }
        }

        ComboBox cboFile;
        ListView list;
        Label lblInfo;

        public PasswordBookForm()
        {
            Text = "查看密码记录";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(580, 470);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = "密码记录查看";
            title.Font = new Font("Microsoft YaHei", 11.5F, FontStyle.Bold);
            title.ForeColor = Theme.TextMain;
            title.AutoSize = true;
            title.Location = new Point(24, 14);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "选择一台电脑的记录文件，查看其中记录的账户和密码（用于客户忘了密码时查询）。";
            sub.Font = new Font("Microsoft YaHei", 8F);
            sub.ForeColor = Theme.TextSub;
            sub.AutoSize = true;
            sub.Location = new Point(26, 42);
            Controls.Add(sub);

            Label lf = new Label();
            lf.Text = "选择记录文件";
            lf.Font = new Font("Microsoft YaHei", 8.5F);
            lf.ForeColor = Theme.TextSub;
            lf.AutoSize = true;
            lf.Location = new Point(24, 76);
            Controls.Add(lf);

            cboFile = new ComboBox();
            cboFile.DropDownStyle = ComboBoxStyle.DropDownList;
            cboFile.SetBounds(24, 96, 410, 27);
            cboFile.Font = new Font("Microsoft YaHei", 9.5F);
            cboFile.SelectedIndexChanged += delegate { LoadSelected(); };
            Controls.Add(cboFile);

            FlatButton btnBrowse = new FlatButton();
            btnBrowse.Text = "浏览其他文件…";
            btnBrowse.SetBounds(444, 96, 112, 27);
            btnBrowse.Click += delegate { Browse(); };
            Controls.Add(btnBrowse);

            Panel box = new Panel();
            box.BackColor = Theme.Card;
            box.SetBounds(24, 136, 532, 250);
            Ui.Card(box, 11);
            Controls.Add(box);

            list = new ListView();
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Theme.Card;
            list.ForeColor = Theme.TextMain;
            list.Font = new Font("Microsoft YaHei", 9F);
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.SetBounds(1, 1, 530, 248);
            ImageList il = new ImageList();
            il.ImageSize = new Size(1, 30);
            list.SmallImageList = il;
            list.Columns.Add("账户", 180);
            list.Columns.Add("密码", 160);
            list.Columns.Add("备注", 180);
            list.DoubleClick += delegate { CopySelected(); };
            Ui.DarkList(list);
            Ui.RoundControl(list, 10);
            box.Controls.Add(list);

            lblInfo = new Label();
            lblInfo.Font = new Font("Microsoft YaHei", 8F);
            lblInfo.ForeColor = Theme.TextSub;
            lblInfo.SetBounds(24, 392, 532, 32);
            lblInfo.Text = "";
            Controls.Add(lblInfo);

            Panel divider = new Panel();
            divider.BackColor = Theme.Line;
            divider.SetBounds(0, 428, ClientSize.Width, 1);
            Controls.Add(divider);

            FlatButton btnCopy = new FlatButton();
            btnCopy.Text = "复制选中密码";
            btnCopy.SetBounds(24, 436, 120, 30);
            btnCopy.Click += delegate { CopySelected(); };
            Controls.Add(btnCopy);

            FlatButton btnClose = new FlatButton();
            btnClose.Text = "关闭";
            btnClose.SetBounds(472, 436, 84, 30);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            CancelButton = btnClose;
            Load += delegate { LoadFiles(); };
        }

        void LoadFiles()
        {
            cboFile.Items.Clear();
            List<string> files = PasswordBook.RecordFiles();
            foreach (string f in files)
            {
                Entry e = new Entry();
                e.Path = f;
                string m = PasswordBook.MachineOf(f);
                bool isMine = string.Equals(m, Environment.MachineName, StringComparison.OrdinalIgnoreCase);
                e.Title = m + (isMine ? "（本机）" : "");
                cboFile.Items.Add(e);
            }
            if (cboFile.Items.Count > 0)
            {
                cboFile.SelectedIndex = 0;
            }
            else
            {
                list.Items.Clear();
                lblInfo.Text = "程序目录下没有找到记录文件。如果是从客户电脑拷来的文件（如 密码记录_客户电脑名.dat），点「浏览其他文件…」选择它即可。";
            }
        }

        void Browse()
        {
            OpenFileDialog ofd = new OpenFileDialog();
            ofd.Filter = "密码记录文件 (*.dat)|*.dat|所有文件 (*.*)|*.*";
            ofd.Title = "选择密码记录文件";
            if (ofd.ShowDialog(this) != DialogResult.OK) return;

            Entry e = null;
            foreach (Entry it in cboFile.Items)
            {
                if (string.Equals(it.Path, ofd.FileName, StringComparison.OrdinalIgnoreCase)) { e = it; break; }
            }
            if (e == null)
            {
                e = new Entry();
                e.Path = ofd.FileName;
                e.Title = "外部文件：" + Path.GetFileName(ofd.FileName);
                cboFile.Items.Add(e);
            }
            cboFile.SelectedItem = e;
            LoadSelected();
        }

        void LoadSelected()
        {
            Entry e = cboFile.SelectedItem as Entry;
            if (e == null) return;
            Dictionary<string, string> d = PasswordBook.ReadFileStatic(e.Path);
            list.BeginUpdate();
            list.Items.Clear();
            foreach (KeyValuePair<string, string> kv in d)
            {
                ListViewItem it = new ListViewItem(kv.Key);
                it.SubItems.Add(string.IsNullOrEmpty(kv.Value) ? "（空）" : kv.Value);
                it.SubItems.Add("");
                list.Items.Add(it);
            }
            list.EndUpdate();
            lblInfo.Text = "共 " + d.Count + " 条记录 · 文件：" + Path.GetFileName(e.Path);
        }

        void CopySelected()
        {
            if (list.SelectedItems.Count == 0)
            {
                lblInfo.Text = "请先在列表里选中一行。";
                return;
            }
            string pwd = list.SelectedItems[0].SubItems[1].Text;
            try
            {
                Clipboard.SetText(pwd);
                lblInfo.Text = "已复制账户“" + list.SelectedItems[0].Text + "”的密码到剪贴板。";
            }
            catch { }
        }
    }
}

