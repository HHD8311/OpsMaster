// 读取「Windows共享管理器」记下的账户密码
// 该软件把经手设置的密码存在程序目录：密码记录_<计算机名>.dat
// 每行格式：账户名 \t 密码（新版 DPAPI1:Base64(DPAPI)，旧版 Base64(逐字节异或 "share2026")，两种都能读）
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace ScanToPc
{
    internal class PwdEntry
    {
        public string User;
        public string Pass;
    }

    internal static class PwdBook
    {
        private const string Key = "share2026";
        private const string DpapiPrefix = "DPAPI1:";

        /// <summary>最近一次保存密码记录失败的原因（空串表示成功），供界面提示用</summary>
        public static string LastError = "";

        /// <summary>把账户密码记进「用户管理」的密码本（与共享管家同一个文件），失败原因记在 LastError</summary>
        public static void Set(string user, string password)
        {
            LastError = "";
            if (string.IsNullOrEmpty(user)) { LastError = "账户名为空"; return; }
            string dir;
            try { dir = Path.GetDirectoryName(Application.ExecutablePath); }
            catch (Exception ex) { LastError = ex.Message; return; }
            // 记录文件写不进去时，密码本的保存异常会被静默吞掉，所以先探一次写权限
            try
            {
                string probe = Path.Combine(dir, "~pwdb.tmp");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                string exist = RecordFile(dir);
                if (exist != null && File.Exists(exist))
                {
                    using (FileStream fs = new FileStream(exist, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
            }
            catch (Exception ex) { LastError = "程序目录不可写（" + ex.Message + "）"; return; }
            try
            {
                ShareManager.PasswordBook.Set(user, password == null ? "" : password);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return;
            }
            // 再读一遍确认真的落盘
            try
            {
                string rec = RecordFile(dir);
                if (rec == null || !File.Exists(rec)) { LastError = "程序目录下没有密码记录文件"; return; }
                foreach (PwdEntry e in Read(rec))
                {
                    if (!string.Equals(e.User, user, StringComparison.OrdinalIgnoreCase)) continue;
                    if (e.Pass != password) LastError = "密码记录未更新";
                    return;
                }
                LastError = "密码记录里没有该账户";
            }
            catch (Exception ex) { LastError = ex.Message; }
        }

        private static string Dec(string b64)
        {
            try
            {
                if (b64.StartsWith(DpapiPrefix, StringComparison.Ordinal))
                {
                    byte[] enc = Convert.FromBase64String(b64.Substring(DpapiPrefix.Length));
                    byte[] raw = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                    return Encoding.UTF8.GetString(raw);
                }
                byte[] b = Convert.FromBase64String(b64);
                for (int i = 0; i < b.Length; i++) b[i] = (byte)(b[i] ^ (byte)Key[i % Key.Length]);
                return Encoding.UTF8.GetString(b);
            }
            catch { return null; }
        }

        /// <summary>程序目录下的记录文件（新版带计算机名，其次旧版固定名）</summary>
        public static string RecordFile(string managerDir)
        {
            if (string.IsNullOrEmpty(managerDir)) return null;
            string newer = Path.Combine(managerDir, "密码记录_" + Environment.MachineName + ".dat");
            if (File.Exists(newer)) return newer;
            string legacy = Path.Combine(managerDir, "密码记录.dat");
            if (File.Exists(legacy)) return legacy;
            // 万一计算机名被改过，退回目录里任意一个 密码记录*.dat
            try
            {
                string[] fs = Directory.GetFiles(managerDir, "密码记录*.dat");
                if (fs.Length > 0)
                {
                    Array.Sort(fs, delegate(string a, string b) { return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a)); });
                    return fs[0];
                }
            }
            catch { }
            return newer;
        }

        /// <summary>按出现顺序读出所有记录（后出现的更新）</summary>
        public static List<PwdEntry> Read(string path)
        {
            List<PwdEntry> list = new List<PwdEntry>();
            try
            {
                if (!File.Exists(path)) return list;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    string u = line.Substring(0, tab).Trim();
                    if (u.Length == 0) continue;
                    string p = Dec(line.Substring(tab + 1).Trim());
                    if (p == null) continue;
                    PwdEntry e = new PwdEntry();
                    e.User = u; e.Pass = p;
                    list.Add(e);
                }
            }
            catch { }
            return list;
        }

        /// <summary>找与旧快照相比新增或改过密码的账户（取最后一个）</summary>
        public static PwdEntry Newest(string path, Dictionary<string, string> snap)
        {
            List<PwdEntry> all = Read(path);
            PwdEntry best = null;
            for (int i = 0; i < all.Count; i++)
            {
                PwdEntry e = all[i];
                if (snap != null && snap.ContainsKey(e.User) && snap[e.User] == e.Pass) continue;
                best = e;
            }
            return best;
        }

        public static Dictionary<string, string> Snapshot(string path)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (PwdEntry e in Read(path)) d[e.User] = e.Pass;
            return d;
        }
    }
}
