// ============================================================
//  目录管家（FolderSteward）—— 底层能力
//  · 用户目录枚举（读 User Shell Folders，支持其他用户加载 NTUSER.DAT）
//  · 目录大小统计 / 复制校验 / Junction 兼容层 / 注册表重定向
//  · 迁移记录与回滚、大文件与缓存扫描、应用数据（微信QQ浏览器）、整份 Profile
//  说明：编译器为 .NET Framework 4.0 自带 csc（C# 5），不使用字符串内插 / ?. / nameof
// ============================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace FolderSteward
{
    // ── 目录条目 ──
    public class FolderItem
    {
        public string Id = "";          // 注册表值名（其他用户 / 应用数据可为空）
        public string Name = "";        // 中文名
        public string Path = "";        // 当前绝对路径
        public string Raw = "";         // 注册表原始值（可能含 %USERPROFILE%）
        public string Kind = "用户目录"; // 用户目录 / 应用数据 / 缓存
        public string Note = "";
        public long Size = -1;          // -1 = 未统计
        public int Files = -1;
        public int Dirs = -1;
        public bool Exists;
        public bool IsLink;
        public string LinkTarget = "";
        public bool DefaultPick;        // 空间总览里默认勾选
        public string Owner = "";       // 其他用户的账户名

        public string SizeText { get { return Size < 0 ? "未统计" : FsCore.Human(Size); } }

        public string StateText
        {
            get
            {
                if (IsLink) return "Junction → " + LinkTarget;
                if (!Exists) return "不存在";
                return "本地目录";
            }
        }
    }

    // ── 文件系统底层 ──
    public static class FsCore
    {
        public static string Human(long n)
        {
            if (n < 0) return "-";
            if (n < 1024) return n + " B";
            double v = n;
            string[] u = new string[] { "KB", "MB", "GB", "TB", "PB" };
            int i = -1;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(v >= 100 ? "0" : "0.0") + " " + u[i];
        }

        public static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static string ProfileDir
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); }
        }

        public static long FreeSpace(string dir)
        {
            try
            {
                string root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(dir));
                DriveInfo d = new DriveInfo(root);
                return d.AvailableFreeSpace;
            }
            catch { return -1; }
        }

        // 是否重解析点（Junction / 符号链接）
        public static bool IsLink(string path, out string target)
        {
            target = "";
            try
            {
                if (!Directory.Exists(path)) return false;
                FileAttributes a = File.GetAttributes(path);
                if ((a & FileAttributes.ReparsePoint) == 0) return false;
                target = Junction.Target(path);
                return true;
            }
            catch { return false; }
        }

        // 目录大小（跳过重解析点，权限异常忽略）
        public static long DirSize(string path, Func<bool> cancel, Action<long, int> progress,
                                   out int files, out int dirs)
        {
            long total = 0;
            int fc = 0, dc = 0;
            files = 0; dirs = 0;
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) return 0;

            Stack<string> stack = new Stack<string>();
            stack.Push(path);
            int ticks = 0;
            while (stack.Count > 0)
            {
                if (cancel != null && cancel()) break;
                string cur = stack.Pop();
                dc++;
                try
                {
                    foreach (string f in Directory.GetFiles(cur))
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(f);
                            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            total += fi.Length;
                            fc++;
                        }
                        catch { }
                    }
                }
                catch { }
                try
                {
                    foreach (string d in Directory.GetDirectories(cur))
                    {
                        try
                        {
                            if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                            stack.Push(d);
                        }
                        catch { }
                    }
                }
                catch { }

                ticks++;
                if (progress != null && (ticks % 24) == 0) progress(total, fc);
            }
            files = fc;
            dirs = dc;
            return total;
        }

        // ── 复制计划项（多线程复制用） ──
        private class CopyTask
        {
            public string Src;
            public string Dst;
            public long Len;
        }

        // 复制整棵目录（多线程并发复制，参考 FastCopy；保留时间戳），返回是否成功
        public static bool CopyTree(string src, string dst, Func<bool> cancel,
                                    Action<long, long, int> progress,
                                    out string err, out int files, out long bytes,
                                    bool skipExisting = false)
        {
            err = ""; files = 0; bytes = 0;
            if (!Directory.Exists(src)) { err = "源目录不存在：" + src; return false; }
            try { Directory.CreateDirectory(dst); }
            catch (Exception ex) { err = "创建目标目录失败：" + ex.Message; return false; }

            // ① 枚举源目录（跳过 Junction），同时建好目标子目录
            List<CopyTask> plan = new List<CopyTask>();
            long total = 0;
            Stack<string> stack = new Stack<string>();
            stack.Push(src);
            while (stack.Count > 0)
            {
                if (cancel != null && cancel()) { err = "已取消（目标目录保留，可手工删除）"; return false; }
                string cur = stack.Pop();
                string rel = cur.Substring(src.Length).TrimStart('\\');
                string target = rel.Length == 0 ? dst : System.IO.Path.Combine(dst, rel);
                try { Directory.CreateDirectory(target); } catch { }

                string[] fs = new string[0];
                try { fs = Directory.GetFiles(cur); } catch { }
                foreach (string f in fs)
                {
                    try
                    {
                        if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0) continue;
                        string tf = System.IO.Path.Combine(target, System.IO.Path.GetFileName(f));
                        // 合并到已有文件夹时：同名文件保留目标里那份，不覆盖
                        if (skipExisting && File.Exists(tf)) continue;
                        CopyTask t = new CopyTask();
                        t.Src = f;
                        t.Dst = tf;
                        try { t.Len = new FileInfo(f).Length; } catch { t.Len = 0; }
                        total += t.Len;
                        plan.Add(t);
                    }
                    catch { }
                }

                string[] ds = new string[0];
                try { ds = Directory.GetDirectories(cur); } catch { }
                foreach (string d in ds)
                {
                    try
                    {
                        if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(d);
                    }
                    catch { }
                }
            }

            if (plan.Count == 0)
            {
                if (progress != null) progress(0, 0, 0);
                return true;
            }

            // ② 多线程并发复制：同时开 2~8 个流，SSD / 大量小文件提速明显
            long done = 0;
            int copied = 0;
            int failed = 0;
            object gate = new object();
            DateTime last = DateTime.Now;
            List<string> errors = new List<string>();
            System.Threading.CancellationTokenSource cts = new System.Threading.CancellationTokenSource();
            System.Threading.Tasks.ParallelOptions po = new System.Threading.Tasks.ParallelOptions();
            po.MaxDegreeOfParallelism = Math.Max(2, Math.Min(8, Environment.ProcessorCount));
            po.CancellationToken = cts.Token;
            try
            {
                System.Threading.Tasks.Parallel.ForEach<CopyTask>(plan, po,
                    delegate(CopyTask t)
                    {
                        if (cancel != null && cancel()) { cts.Cancel(); return; }
                        try
                        {
                            File.Copy(t.Src, t.Dst, true);
                            try
                            {
                                File.SetCreationTime(t.Dst, File.GetCreationTime(t.Src));
                                File.SetLastWriteTime(t.Dst, File.GetLastWriteTime(t.Src));
                                File.SetAttributes(t.Dst, File.GetAttributes(t.Src) & ~FileAttributes.ReadOnly);
                            }
                            catch { }
                            System.Threading.Interlocked.Add(ref done, t.Len);
                            System.Threading.Interlocked.Increment(ref copied);
                            if (progress != null)
                            {
                                lock (gate)
                                {
                                    if ((DateTime.Now - last).TotalMilliseconds >= 400)
                                    {
                                        last = DateTime.Now;
                                        progress(done, total, copied);
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            System.Threading.Interlocked.Increment(ref failed);
                            lock (errors)
                            {
                                if (errors.Count < 40) errors.Add(System.IO.Path.GetFileName(t.Src) + "：" + ex.Message);
                            }
                        }
                    });
            }
            catch (OperationCanceledException) { }

            files = copied;
            bytes = done;
            if (cancel != null && cancel())
            {
                err = "已取消（已复制 " + Human(done) + "，目标目录保留，可手工删除）";
                return false;
            }
            try { Directory.SetLastWriteTime(dst, Directory.GetLastWriteTime(src)); } catch { }
            if (failed > 0)
            {
                string detail;
                lock (errors) { detail = string.Join("；", errors.ToArray()); }
                err = "有 " + failed + " 个文件复制失败：" + detail;
                return false;
            }
            if (progress != null) progress(done, total, files);
            return true;
        }

        // 删除整棵目录（多线程并发删除，参考 FastCopy；清只读属性，尽量删干净）
        public static bool DeleteTree(string path, out string err)
        {
            err = "";
            if (!Directory.Exists(path)) return true;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(path, false);   // 只删链接本身
                    return true;
                }
            }
            catch { }

            List<string> files = new List<string>();
            List<string> dirs = new List<string>();
            Stack<string> stack = new Stack<string>();
            stack.Push(path);
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                try
                {
                    foreach (string f in Directory.GetFiles(cur))
                    {
                        try { files.Add(f); } catch { }
                    }
                }
                catch { }
                try
                {
                    foreach (string d in Directory.GetDirectories(cur))
                    {
                        try
                        {
                            if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0)
                            {
                                Directory.Delete(d, false);   // 只删链接本身
                                continue;
                            }
                            dirs.Add(d);
                            stack.Push(d);
                        }
                        catch { }
                    }
                }
                catch { }
            }

            int failed = 0;
            try
            {
                System.Threading.Tasks.ParallelOptions po = new System.Threading.Tasks.ParallelOptions();
                po.MaxDegreeOfParallelism = Math.Max(2, Math.Min(8, Environment.ProcessorCount));
                System.Threading.Tasks.Parallel.ForEach<string>(files, po,
                    delegate(string f)
                    {
                        try
                        {
                            FileAttributes at = File.GetAttributes(f);
                            if ((at & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, at & ~FileAttributes.ReadOnly);
                            File.Delete(f);
                        }
                        catch { System.Threading.Interlocked.Increment(ref failed); }
                    });
            }
            catch { failed++; }

            // 目录按深度由深到浅删除
            dirs.Sort(delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
            foreach (string d in dirs)
            {
                try { Directory.Delete(d, false); }
                catch { failed++; }
            }
            try { Directory.Delete(path, false); }
            catch { failed++; }

            if (failed > 0) err = "部分文件被占用，未能删除";
            return !Directory.Exists(path);
        }

        // 目标根下取一个不冲突的子目录名
        public static string UniqueDest(string targetRoot, string folderName)
        {
            string name = folderName.Trim('\\');
            if (name.Length == 0) name = "目录";
            string dst = System.IO.Path.Combine(targetRoot, name);
            int i = 1;
            while (Directory.Exists(dst))
            {
                dst = System.IO.Path.Combine(targetRoot, name + "_" + i);
                i++;
            }
            return dst;
        }

        public static bool SameVolume(string a, string b)
        {
            try
            {
                string ra = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(a));
                string rb = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(b));
                return string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // 通知系统：环境变量 / Shell 设置已变更
        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam,
            uint flags, uint timeout, out IntPtr result);

        public static void Broadcast()
        {
            IntPtr r;
            try { SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "Environment", 0x0002, 3000, out r); }
            catch { }
            try { SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "Policy", 0x0002, 3000, out r); }
            catch { }
        }

        public static bool RestartExplorer(out string err)
        {
            err = "";
            try
            {
                foreach (Process p in Process.GetProcessesByName("explorer"))
                {
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
                }
                System.Threading.Thread.Sleep(600);
                Process.Start("explorer.exe");
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }

        public static void Open(string path)
        {
            try { Process.Start("explorer.exe", "\"" + path + "\""); } catch { }
        }
    }

    // ── Junction（目录联接） ──
    public static class Junction
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sa,
            uint disposition, uint flags, IntPtr tmpl);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(IntPtr h, uint code, IntPtr inBuf, int inSize,
            IntPtr outBuf, int outSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr h);

        const uint GENERIC_READ = 0x80000000;
        const uint FILE_SHARE_ALL = 0x7;
        const uint OPEN_EXISTING = 3;
        const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        const uint FSCTL_GET_REPARSE_POINT = 0x000900A8;

        // 读 Junction / 符号链接的指向（失败返回空串）
        public static string Target(string path)
        {
            IntPtr h = IntPtr.Zero;
            IntPtr buf = IntPtr.Zero;
            try
            {
                h = CreateFileW(path, GENERIC_READ, FILE_SHARE_ALL, IntPtr.Zero, OPEN_EXISTING,
                    FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
                if (h == (IntPtr)(-1)) return "";
                int cap = 16 * 1024;
                buf = Marshal.AllocHGlobal(cap);
                int ret;
                if (!DeviceIoControl(h, FSCTL_GET_REPARSE_POINT, IntPtr.Zero, 0, buf, cap, out ret, IntPtr.Zero))
                    return "";
                if (ret < 16) return "";

                int tag = Marshal.ReadInt32(buf, 0);
                if (tag != unchecked((int)0xA0000003)) return "";   // 只处理 mount point(Junction)
                int subOff = Marshal.ReadInt16(buf, 8);
                int subLen = Marshal.ReadInt16(buf, 10);
                if (subLen <= 0) return "";
                byte[] bytes = new byte[subLen];
                Marshal.Copy(new IntPtr(buf.ToInt64() + 16 + subOff), bytes, 0, subLen);
                string s = Encoding.Unicode.GetString(bytes);
                if (s.StartsWith(@"\??\")) s = s.Substring(4);
                if (s.StartsWith(@"\\?\")) s = s.Substring(4);
                return s.TrimEnd('\\');
            }
            catch { return ""; }
            finally
            {
                if (buf != IntPtr.Zero) { try { Marshal.FreeHGlobal(buf); } catch { } }
                if (h != IntPtr.Zero && h != (IntPtr)(-1)) { try { CloseHandle(h); } catch { } }
            }
        }

        // 创建 Junction（mklink /J 不需要管理员权限）
        public static bool Create(string link, string target, out string err)
        {
            err = "";
            if (Directory.Exists(link) || File.Exists(link))
            {
                err = "原位置仍存在目录或文件，无法创建兼容层：" + link;
                return false;
            }
            try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(link.TrimEnd('\\'))); }
            catch { }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe",
                    "/c mklink /J \"" + link + "\" \"" + target + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.GetEncoding(936);
                psi.StandardErrorEncoding = Encoding.GetEncoding(936);
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit(20000);
                    if (p.ExitCode != 0)
                    {
                        err = (o + " " + e).Trim();
                        if (err.Length == 0) err = "mklink 返回码 " + p.ExitCode;
                        return false;
                    }
                }
                return Directory.Exists(link);
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }

        public static bool Remove(string link, out string err)
        {
            err = "";
            try
            {
                string t;
                if (!FsCore.IsLink(link, out t)) { err = "该位置不是链接：" + link; return false; }
                Directory.Delete(link, false);
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }
    }

    // ── 已知文件夹（User Shell Folders） ──
    public static class ShellFolders
    {
        public const string USF = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
        public const string SF = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders";

        // 值名 / 中文名 / 默认相对路径 / 是否默认勾选
        static readonly string[][] Defs = new string[][] {
            new string[] { "Desktop", "桌面", "Desktop", "1" },
            new string[] { "Personal", "文档", "Documents", "1" },
            new string[] { "{374DE290-123F-4565-9164-39C4925E467B}", "下载", "Downloads", "1" },
            new string[] { "My Pictures", "图片", "Pictures", "0" },
            new string[] { "My Music", "音乐", "Music", "0" },
            new string[] { "My Video", "视频", "Videos", "0" },
            new string[] { "Favorites", "收藏夹", "Favorites", "0" },
            new string[] { "{4C5C32FF-BB9D-43b0-B5B4-2D72E54EAAA4}", "保存的游戏", "Saved Games", "0" },
            new string[] { "AppData", "AppData (Roaming)", "AppData\\Roaming", "0" },
            new string[] { "Local AppData", "AppData (Local)", "AppData\\Local", "0" }
        };

        public static List<FolderItem> Current()
        {
            List<FolderItem> list = new List<FolderItem>();
            String profile = FsCore.ProfileDir;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(USF))
            {
                foreach (string[] d in Defs)
                {
                    string raw = k == null ? "" : Read(k, d[0]);
                    FolderItem it = Make(d, Resolve(raw, profile, d[2]));
                    it.Raw = raw.Length > 0 ? raw : it.Path;
                    list.Add(it);
                }
            }
            return list;
        }

        static FolderItem Make(string[] d, string path)
        {
            FolderItem it = new FolderItem();
            it.Id = d[0];
            it.Name = d[1];
            it.Path = path;
            it.Raw = path;
            it.DefaultPick = d[3] == "1";
            it.Kind = "用户目录";
            return it;
        }

        static string Read(RegistryKey k, string id)
        {
            object v = k.GetValue(id, null);
            return v == null ? "" : v.ToString();
        }

        static string Normalize(string raw, string profile)
        {
            return Resolve(raw, profile, "");
        }

        // 把注册表原始值解析成绝对路径（空值退回 profile\<默认子目录>）
        static string Resolve(string raw, string profile, string rel)
        {
            string p = raw;
            if (string.IsNullOrEmpty(p))
                p = string.IsNullOrEmpty(rel) ? profile : System.IO.Path.Combine(profile, rel);
            try { p = Environment.ExpandEnvironmentVariables(p); } catch { }
            if (p.IndexOf(':') < 0 && !p.StartsWith("\\\\"))
                p = System.IO.Path.Combine(profile, p);
            return p.TrimEnd('\\');
        }

        // 写回注册表（User Shell Folders + Shell Folders 都写，兼容老程序）
        public static bool Write(string id, string path, out string err)
        {
            err = "";
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(USF))
                {
                    if (k == null) { err = "无法打开 User Shell Folders"; return false; }
                    k.SetValue(id, path, RegistryValueKind.ExpandString);
                }
                try
                {
                    using (RegistryKey k2 = Registry.CurrentUser.OpenSubKey(SF, true))
                    {
                        if (k2 != null) k2.SetValue(id, path, RegistryValueKind.String);
                    }
                }
                catch { }
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }

        public static string ReadValueName(string id)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(USF))
            {
                if (k == null) return "";
                object v = k.GetValue(id, null);
                return v == null ? "" : v.ToString();
            }
        }

        // 其他用户：临时加载 NTUSER.DAT 后读取（需要管理员）
        public static List<FolderItem> ForProfile(string profilePath, string tmpKey, out string err)
        {
            err = "";
            List<FolderItem> list = new List<FolderItem>();
            string dat = System.IO.Path.Combine(profilePath, "NTUSER.DAT");
            if (!File.Exists(dat)) { err = "找不到 NTUSER.DAT"; return list; }
            if (!LoadHive(dat, tmpKey, out err)) return list;
            try
            {
                using (RegistryKey k = Registry.Users.OpenSubKey(tmpKey + "\\" + USF))
                {
                    if (k == null) { err = "该用户没有 User Shell Folders"; return list; }
                    foreach (string[] d in Defs)
                    {
                        string raw = Read(k, d[0]);
                        if (raw.Length == 0) continue;
                        // %USERPROFILE% 要换成"那个用户"的配置目录，不能按当前用户展开
                        string p = raw.Replace("%USERPROFILE%", profilePath);
                        try { p = Environment.ExpandEnvironmentVariables(p); } catch { }
                        FolderItem it = Make(d, p.TrimEnd('\\'));
                        it.Raw = raw;
                        it.Owner = System.IO.Path.GetFileName(profilePath.TrimEnd('\\'));
                        list.Add(it);
                    }
                }
            }
            finally { UnloadHive(tmpKey); }
            return list;
        }

        public static bool LoadHive(string datPath, string tmpKey, out string err)
        {
            err = "";
            try
            {
                if (!FsCore.IsAdmin()) { err = "需要管理员权限才能读取其他用户的注册表配置"; return false; }
                ProcessStartInfo psi = new ProcessStartInfo("reg.exe",
                    "load HKU\\" + tmpKey + " \"" + datPath + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.GetEncoding(936);
                psi.StandardErrorEncoding = Encoding.GetEncoding(936);
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit(15000);
                    if (p.ExitCode != 0)
                    {
                        err = o.Trim();
                        if (err.Length == 0) err = "该用户已登录，配置单元被占用";
                        return false;
                    }
                }
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }

        public static void UnloadHive(string tmpKey)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("reg.exe", "unload HKU\\" + tmpKey);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi)) { p.WaitForExit(8000); }
            }
            catch { }
        }
    }

    // ── 迁移选项 / 结果 / 记录 ──
    public enum MigrateMode { Registry = 0, JunctionOnly = 1, Both = 2 }

    public class MigrateOptions
    {
        public string TargetRoot = "";
        // 目标位置已有同名文件夹时：显式指定合并到它，而不是另建 xxx_1
        public string DestPath = "";
        // 合并模式：同名文件保留目标已有的，只把目标缺少的补进来
        public bool SkipExisting;
        public MigrateMode Mode = MigrateMode.Registry;
        public bool Verify = true;
        public bool DeleteOld = true;
        public bool RestartExplorer = true;
    }

    public class MigrateResult
    {
        public bool Ok;
        public string Message = "";
        public string To = "";
        public long Bytes;
        public int Files;
        public bool Junction;
    }

    public class MigrateRecord
    {
        public string Id = "";
        public string Name = "";
        public string From = "";
        public string To = "";
        public string RawOld = "";
        public string Mode = "";
        public bool HasJunction;
        public string Status = "已迁移";
        public DateTime Time = DateTime.Now;
    }

    // ── 迁移主流程 ──
    public static class FolderMover
    {
        public static string RecordFile
        {
            get { return System.IO.Path.Combine(Fusion.OpsEnv.DataDir, "文件夹迁移记录.tsv"); }
        }

        public static MigrateResult Migrate(FolderItem it, MigrateOptions o, Action<string> log, Func<bool> cancel)
        {
            MigrateResult r = new MigrateResult();
            if (it == null) { r.Message = "没有可迁移的目录"; return r; }
            string log_ = "";
            Action<string> L = delegate(string s) { log_ = s; if (log != null) log(s); };

            if (string.IsNullOrEmpty(o.TargetRoot)) { r.Message = "请选择目标位置"; return r; }
            if (!Directory.Exists(it.Path)) { r.Message = "源目录不存在：" + it.Path; return r; }
            string lt;
            if (FsCore.IsLink(it.Path, out lt)) { r.Message = "该目录已经是 Junction（→ " + lt + "），无需迁移"; return r; }
            if (!Directory.Exists(o.TargetRoot)) { r.Message = "目标位置不可用：" + o.TargetRoot; return r; }
            if (string.Equals(it.Path.TrimEnd('\\'), o.TargetRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                || o.TargetRoot.TrimEnd('\\').StartsWith(it.Path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            {
                r.Message = "目标位置不能是源目录本身或其子目录";
                return r;
            }

            // 1) 统计大小 + 空间预检
            L("正在统计 " + it.Name + " 的大小…");
            int fc, dc;
            long size = FsCore.DirSize(it.Path, cancel, null, out fc, out dc);
            if (cancel != null && cancel()) { r.Message = "已取消"; return r; }
            long free = FsCore.FreeSpace(o.TargetRoot);
            if (free >= 0 && size + 64L * 1024 * 1024 > free)
            {
                r.Message = "目标磁盘空间不足：需要 " + FsCore.Human(size) + "，可用 " + FsCore.Human(free);
                return r;
            }
            L("共 " + FsCore.Human(size) + " / " + fc + " 个文件，目标可用 " + FsCore.Human(free));

            // 2) 复制
            string dst = string.IsNullOrEmpty(o.DestPath)
                ? FsCore.UniqueDest(o.TargetRoot, System.IO.Path.GetFileName(it.Path.TrimEnd('\\')))
                : o.DestPath;
            L("开始复制到 " + dst + (o.SkipExisting ? "（合并模式：同名文件保留目标已有）" : "") + " …");
            string err;
            int cfiles = 0;
            long cbytes = 0;
            DateTime t0 = DateTime.Now;
            bool copied = FsCore.CopyTree(it.Path, dst, cancel,
                delegate(long done, long total, int n) { L("已复制 " + FsCore.Human(done) + "（" + n + " 个文件）"); },
                out err, out cfiles, out cbytes, o.SkipExisting);
            if (!copied) { r.Message = "复制失败：" + err; return r; }
            L("复制完成：" + FsCore.Human(cbytes) + " / " + cfiles + " 个文件，用时 " +
              (int)(DateTime.Now - t0).TotalSeconds + " 秒");

            // 3) 校验
            if (o.Verify)
            {
                L("正在校验目标目录…");
                int vf, vd;
                long vsize = FsCore.DirSize(dst, cancel, null, out vf, out vd);
                if (vf != cfiles || vsize != cbytes)
                {
                    r.Message = "校验不一致：源 " + cfiles + " 个 / " + FsCore.Human(cbytes) +
                                "，目标 " + vf + " 个 / " + FsCore.Human(vsize) + "。未做任何改动，可手工删除目标目录";
                    return r;
                }
                L("校验通过（文件数 / 字节数一致）");
            }

            // 4) 注册表重定向
            if (o.Mode == MigrateMode.Registry || o.Mode == MigrateMode.Both)
            {
                if (string.IsNullOrEmpty(it.Id))
                {
                    L("该目录没有对应的注册表项，改为只做 Junction 兼容层");
                }
                else
                {
                    string rerr;
                    if (!ShellFolders.Write(it.Id, dst, out rerr))
                    {
                        r.Message = "写入注册表失败：" + rerr + "（文件已复制到 " + dst + "，可就地手工处理）";
                        return r;
                    }
                    L("已写入注册表：" + it.Id + " → " + dst);                }
            }

            // 5) 旧目录处理 / Junction
            bool junction = false;
            if (o.Mode == MigrateMode.JunctionOnly || o.Mode == MigrateMode.Both)
            {
                L("清理原位置并创建 Junction 兼容层…");
                string derr;
                FsCore.DeleteTree(it.Path, out derr);
                if (Directory.Exists(it.Path))
                {
                    L("原位置仍有文件被占用，Junction 兼容层未创建（数据已在新位置，重启后可重试）");
                }
                else
                {
                    string jerr;
                    if (Junction.Create(it.Path, dst, out jerr))
                    {
                        junction = true;
                        L("已创建 Junction：" + it.Path + " → " + dst);
                    }
                    else
                    {
                        L("创建 Junction 失败：" + jerr + "（数据已在新位置）");
                    }
                }
            }
            else if (o.DeleteOld)
            {
                L("清理原位置…");
                string derr;
                if (!FsCore.DeleteTree(it.Path, out derr)) L("原位置部分文件被占用，未能全部删除（不影响已迁移的数据）");
            }

            // 6) 记录 + 广播 + 审计
            MigrateRecord rec = new MigrateRecord();
            rec.Id = it.Id;
            rec.Name = it.Name;
            rec.From = it.Path;
            rec.To = dst;
            rec.RawOld = it.Raw;
            rec.Mode = o.Mode == MigrateMode.Registry ? "注册表" : (o.Mode == MigrateMode.JunctionOnly ? "Junction" : "注册表+Junction");
            rec.HasJunction = junction;
            rec.Status = "已迁移";
            rec.Time = DateTime.Now;
            SaveRecord(rec);

            FsCore.Broadcast();
            if (o.RestartExplorer)
            {
                L("正在重启资源管理器…");
                string xerr;
                if (!FsCore.RestartExplorer(out xerr)) L("重启资源管理器失败：" + xerr + "（注销后生效）");
            }

            Fusion.OpsAudit.Write("目录管家", "迁移用户目录", it.Name + " → " + dst, true,
                rec.Mode + (junction ? "，含 Junction" : "") + "，" + FsCore.Human(cbytes));

            r.Ok = true;
            r.To = dst;
            r.Bytes = cbytes;
            r.Files = cfiles;
            r.Junction = junction;
            r.Message = "迁移完成：" + it.Name + " → " + dst + "（" + FsCore.Human(cbytes) + "，" + cfiles + " 个文件）" +
                        (junction ? "，已建 Junction" : "");
            return r;
        }

        // ── 回滚 ──
        public static MigrateResult Rollback(MigrateRecord rec, Action<string> log, Func<bool> cancel)
        {
            MigrateResult r = new MigrateResult();
            if (rec == null) { r.Message = "记录不存在"; return r; }
            if (!Directory.Exists(rec.To)) { r.Message = "新位置已不存在：" + rec.To; return r; }
            Action<string> L = delegate(string s) { if (log != null) log(s); };

            // 1) 先去掉 Junction，避免把数据写回链接里
            if (rec.HasJunction)
            {
                string t;
                if (FsCore.IsLink(rec.From, out t))
                {
                    L("删除 Junction：" + rec.From);
                    string jerr;
                    if (!Junction.Remove(rec.From, out jerr)) { r.Message = "删除 Junction 失败：" + jerr; return r; }
                }
            }

            // 2) 复制回原位置
            L("正在把数据复制回 " + rec.From + " …");
            string err;
            int files = 0;
            long bytes = 0;
            bool ok = FsCore.CopyTree(rec.To, rec.From, cancel,
                delegate(long done, long total, int n) { L("已还原 " + FsCore.Human(done)); },
                out err, out files, out bytes);
            if (!ok) { r.Message = "还原复制失败：" + err; return r; }

            // 3) 还原注册表
            if (!string.IsNullOrEmpty(rec.Id) && !string.IsNullOrEmpty(rec.RawOld))
            {
                string rerr;
                if (!ShellFolders.Write(rec.Id, rec.RawOld, out rerr))
                {
                    r.Message = "数据已复制回原位置，但注册表还原失败：" + rerr;
                    return r;
                }
                L("注册表已还原：" + rec.Id + " → " + rec.RawOld);
            }

            // 4) 清理新位置
            string derr2;
            if (!FsCore.DeleteTree(rec.To, out derr2)) L("新位置部分文件被占用，未能删除：" + rec.To);

            rec.Status = "已回滚";
            UpdateRecord(rec);
            FsCore.Broadcast();
            FsCore.RestartExplorer(out err);
            Fusion.OpsAudit.Write("目录管家", "回滚用户目录", rec.Name + " ← " + rec.To, true, FsCore.Human(bytes));

            r.Ok = true;
            r.To = rec.To;
            r.Bytes = bytes;
            r.Files = files;
            r.Message = "已回滚：" + rec.Name + " 恢复到 " + rec.From;
            return r;
        }

        // ── 记录读写（TSV，简单可靠） ──
        public static List<MigrateRecord> LoadRecords()
        {
            List<MigrateRecord> list = new List<MigrateRecord>();
            try
            {
                if (!File.Exists(RecordFile)) return list;
                foreach (string line in File.ReadAllLines(RecordFile, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] p = line.Split('\t');
                    if (p.Length < 9) continue;
                    MigrateRecord r = new MigrateRecord();
                    DateTime t;
                    DateTime.TryParse(p[0], out t);
                    r.Time = t;
                    r.Id = p[1];
                    r.Name = p[2];
                    r.From = p[3];
                    r.To = p[4];
                    r.RawOld = p[5];
                    r.Mode = p[6];
                    r.HasJunction = p[7] == "1";
                    r.Status = p[8];
                    list.Add(r);
                }
            }
            catch { }
            return list;
        }

        static string Line(MigrateRecord r)
        {
            return r.Time.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + r.Id + "\t" + r.Name + "\t" + r.From + "\t" +
                   r.To + "\t" + r.RawOld + "\t" + r.Mode + "\t" + (r.HasJunction ? "1" : "0") + "\t" + r.Status;
        }

        static void SaveRecord(MigrateRecord r)
        {
            try
            {
                Fusion.OpsEnv.Ensure(Fusion.OpsEnv.DataDir);
                File.AppendAllText(RecordFile, Line(r) + "\r\n", new UTF8Encoding(true));
            }
            catch { }
        }

        static void UpdateRecord(MigrateRecord rec)
        {
            try
            {
                List<MigrateRecord> all = LoadRecords();
                StringBuilder sb = new StringBuilder();
                bool done = false;
                foreach (MigrateRecord r in all)
                {
                    if (!done && r.Time == rec.Time && r.From == rec.From && r.To == rec.To)
                    {
                        sb.AppendLine(Line(rec));
                        done = true;
                    }
                    else sb.AppendLine(Line(r));
                }
                if (!done) sb.AppendLine(Line(rec));
                File.WriteAllText(RecordFile, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }
    }

    // ── 应用数据（内置常见程序清单 + 全盘扫描） ──
    public static class AppDataItems
    {
        // 名称 / 位置标记（D=文档 L=本机AppData R=漫游AppData W=LocalLow P=ProgramData U=用户目录）/ 相对路径 / 说明
        static readonly string[][] Catalog = new string[][] {
            new string[] { "微信文件（4.x）", "D", "xwechat_files", "聊天与传输文件（迁移后请用 Junction 兼容层）" },
            new string[] { "微信文件（3.x）", "D", "WeChat Files", "聊天与传输文件（迁移后请用 Junction 兼容层）" },
            new string[] { "QQ 文件", "D", "Tencent Files", "聊天与传输文件（迁移后请用 Junction 兼容层）" },
            new string[] { "企业微信文件", "D", "WXWork", "聊天与传输文件" },
            new string[] { "钉钉文件", "D", "DingTalk", "聊天与传输文件" },
            new string[] { "飞书文件", "D", "Feishu", "聊天与传输文件" },
            new string[] { "WPS 云文档", "D", "WPS Cloud Files", "云端文档本地缓存" },
            new string[] { "微信配置", "R", @"Tencent\WeChat", "程序配置与登录状态" },
            new string[] { "QQ 配置", "R", @"Tencent\QQ", "程序配置与登录状态" },
            new string[] { "TIM 配置", "R", @"Tencent\TIM", "程序配置与登录状态" },
            new string[] { "企业微信配置", "R", @"Tencent\WXWork", "程序配置与登录状态" },
            new string[] { "腾讯会议", "R", @"Tencent\WeMeet", "程序配置与缓存" },
            new string[] { "QQ 音乐", "R", @"Tencent\QQMusic", "程序配置与缓存" },
            new string[] { "QQ 浏览器", "R", @"Tencent\QQBrowser", "浏览器配置" },
            new string[] { "WeGame", "R", @"Tencent\WeGame", "游戏平台配置" },
            new string[] { "钉钉配置", "R", "DingTalk", "程序配置与登录状态" },
            new string[] { "飞书配置", "R", "Feishu", "程序配置与登录状态" },
            new string[] { "豆包", "R", "Doubao", "程序配置与登录状态" },
            new string[] { "千牛（阿里旺旺）", "R", "AliWorkbench", "程序配置与聊天记录" },
            new string[] { "WPS Office 配置", "R", "kingsoft", "程序配置与模板" },
            new string[] { "网易云音乐", "R", @"NetEase\CloudMusic", "程序配置与缓存" },
            new string[] { "迅雷", "R", "Thunder Network", "下载任务与配置" },
            new string[] { "百度网盘", "R", @"baidu\BaiduYunGuanjia", "程序配置与缓存" },
            new string[] { "阿里云盘", "R", "aDrive", "程序配置与缓存" },
            new string[] { "坚果云", "R", "Nutstore", "同步配置与缓存" },
            new string[] { "向日葵", "R", "Oray", "远程控制配置" },
            new string[] { "ToDesk", "R", "ToDesk", "远程控制配置" },
            new string[] { "AnyDesk", "R", "AnyDesk", "远程控制配置" },
            new string[] { "TeamViewer", "R", "TeamViewer", "远程控制配置" },
            new string[] { "剪映", "R", "JianyingPro", "草稿与缓存" },
            new string[] { "Adobe 系列", "R", "Adobe", "Creative Cloud 与插件配置" },
            new string[] { "Autodesk 系列", "R", "Autodesk", "CAD 系列配置" },
            new string[] { "Office 配置", "R", @"Microsoft\Office", "Office 模板与最近使用记录" },
            new string[] { "Firefox 配置", "R", @"Mozilla\Firefox\Profiles", "浏览器配置" },
            new string[] { "VS Code 配置", "R", "Code", "编辑器配置与插件" },
            new string[] { "JetBrains 配置", "R", "JetBrains", "IDE 配置" },
            new string[] { "Notion", "R", "Notion", "笔记缓存" },
            new string[] { "Obsidian", "R", "obsidian", "笔记库缓存" },
            new string[] { "印象笔记", "R", "Evernote", "笔记缓存" },
            new string[] { "有道云笔记", "R", "YNote", "笔记缓存" },
            new string[] { "Steam", "R", "Steam", "游戏平台配置" },
            new string[] { "Slack", "R", "Slack", "聊天缓存" },
            new string[] { "Discord", "R", "discord", "聊天缓存" },
            new string[] { "微信开发者工具", "R", "微信开发者工具", "小程序缓存" },
            new string[] { "WhatsApp", "R", "WhatsApp", "聊天缓存" },
            new string[] { "微信本机数据", "L", @"Tencent\WeChat", "程序数据（建议关闭程序后处理）" },
            new string[] { "QQ 本机数据", "L", @"Tencent\QQ", "程序数据（建议关闭程序后处理）" },
            new string[] { "企业微信本机数据", "L", @"Tencent\WXWork", "程序数据（建议关闭程序后处理）" },
            new string[] { "腾讯会议本机数据", "L", @"Tencent\WeMeet", "程序数据与缓存" },
            new string[] { "腾讯电脑管家", "L", @"Tencent\QQPCMgr", "程序数据与日志" },
            new string[] { "QQ 音乐本机数据", "L", @"Tencent\QQMusic", "缓存与下载" },
            new string[] { "钉钉本机数据", "L", "DingTalk", "程序数据与缓存" },
            new string[] { "飞书本机数据", "L", "Feishu", "程序数据与缓存" },
            new string[] { "豆包本机数据", "L", "Doubao", "程序数据与缓存" },
            new string[] { "千牛（阿里旺旺）本机数据", "L", "AliWorkbench", "程序数据与聊天文件" },
            new string[] { "WPS Office 本机数据", "L", "Kingsoft", "程序数据与缓存" },
            new string[] { "Chrome 用户数据", "L", @"Google\Chrome\User Data", "浏览器配置与缓存" },
            new string[] { "Edge 用户数据", "L", @"Microsoft\Edge\User Data", "浏览器配置与缓存" },
            new string[] { "360 安全浏览器", "L", "360Chrome", "浏览器配置与缓存" },
            new string[] { "搜狗浏览器", "L", "SogouExplorer", "浏览器配置与缓存" },
            new string[] { "搜狗输入法", "L", "SogouInput", "词库与配置" },
            new string[] { "百度输入法", "L", @"Baidu\BaiduPinyin", "词库与配置" },
            new string[] { "网易云音乐本机数据", "L", @"NetEase\CloudMusic", "缓存与下载" },
            new string[] { "酷狗音乐", "L", "KuGou", "缓存与下载" },
            new string[] { "迅雷本机数据", "L", "Thunder Network", "缓存与下载" },
            new string[] { "百度网盘本机数据", "L", @"baidu\BaiduNetdisk", "缓存与下载" },
            new string[] { "阿里云盘本机数据", "L", "aDrive", "缓存与下载" },
            new string[] { "夸克网盘", "L", "Quark", "缓存与下载" },
            new string[] { "剪映本机数据", "L", "JianyingPro", "草稿缓存与素材" },
            new string[] { "CapCut", "L", "CapCut", "草稿缓存与素材" },
            new string[] { "爱奇艺", "L", "iQIYI", "缓存与下载" },
            new string[] { "优酷", "L", "Youku", "缓存与下载" },
            new string[] { "哔哩哔哩", "L", "bilibili", "缓存与下载" },
            new string[] { "Steam 本机数据", "L", "Steam", "客户端缓存与创意工坊" },
            new string[] { "Epic 客户端", "L", "EpicGamesLauncher", "客户端缓存" },
            new string[] { "向日葵本机数据", "L", @"Oray\SunLogin", "远程控制日志与缓存" },
            new string[] { "ToDesk 本机数据", "L", "ToDesk", "远程控制日志与缓存" },
            new string[] { "AnyDesk 本机数据", "L", "AnyDesk", "远程控制日志与缓存" },
            new string[] { "Adobe 本机数据", "L", "Adobe", "缓存与预览文件" },
            new string[] { "Autodesk 本机数据", "L", "Autodesk", "缓存与材质库" },
            new string[] { "微信开发者工具本机数据", "L", "微信开发者工具", "小程序缓存" },
            new string[] { "PowerToys", "L", @"Microsoft\PowerToys", "工具配置" },
            new string[] { "Windows 终端", "L", @"Microsoft\Windows Terminal", "终端配置与日志" },
            new string[] { "向日葵服务端", "P", "Oray", "服务端配置与日志" },
            new string[] { "ToDesk 服务端", "P", "ToDesk", "服务端配置与日志" },
            new string[] { "AnyDesk 服务端", "P", "AnyDesk", "服务端配置与日志" },
            new string[] { "TeamViewer 服务端", "P", "TeamViewer", "服务端配置与日志" },
            new string[] { "火绒安全", "P", "Huorong", "日志与隔离区" },
            new string[] { "NVIDIA 缓存", "P", "NVIDIA Corporation", "着色器缓存与日志" }
        };

        // 全盘扫描时跳过的系统目录（相对根目录，小写比较）
        static readonly string[] DeepSkip = new string[] {
            "temp", "packages", "publishers", "connecteddevicesplatform", "comms", "virtualstore",
            "d3dscache", "crashdumps", "application data", "history", "iconcache", "placeholder tile logofolder",
            @"microsoft\windows", @"microsoft\windowsapps", @"microsoft\cryptneturlcache", @"microsoft\inetcache",
            @"microsoft\device metadata", @"microsoft\windows\start menu", @"microsoft\windows\themes"
        };

        public static string RootOf(string flag)
        {
            switch (flag)
            {
                case "D": return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                case "L": return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                case "R": return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                case "W": return System.IO.Path.Combine(FsCore.ProfileDir, "AppData", "LocalLow");
                case "P": return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                default: return FsCore.ProfileDir;
            }
        }

        static string RootLabel(string flag)
        {
            switch (flag)
            {
                case "D": return "Documents";
                case "L": return "AppData\\Local";
                case "R": return "AppData\\Roaming";
                case "W": return "AppData\\LocalLow";
                case "P": return "ProgramData";
                default: return "用户目录";
            }
        }

        // deep=false：只列举内置清单里真实存在的目录
        // deep=true ：再扫描 AppData(Local/Roaming/LocalLow)、ProgramData 下各级应用数据目录
        public static List<FolderItem> Detect(bool deep, Action<string> progress, Func<bool> cancel)
        {
            List<FolderItem> list = new List<FolderItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string[] d in Catalog)
            {
                if (cancel != null && cancel()) return list;
                string root = RootOf(d[1]);
                if (string.IsNullOrEmpty(root)) continue;
                string path = System.IO.Path.Combine(root, d[2]).TrimEnd('\\');
                if (!Directory.Exists(path)) continue;
                FolderItem it = new FolderItem();
                it.Name = d[0];
                it.Path = path;
                it.Kind = "应用数据";
                it.Note = d[3];
                it.Exists = true;
                list.Add(it);
                seen.Add(path);
            }

            // 微信自定义保存路径（注册表 FileSavePath）
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Tencent\WeChat"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("FileSavePath", null);
                        string p = v == null ? "" : v.ToString();
                        if (!string.IsNullOrEmpty(p) && p.Length > 2)
                        {
                            p = Environment.ExpandEnvironmentVariables(p).TrimEnd('\\');
                            if (Directory.Exists(p) && !seen.Contains(p))
                            {
                                FolderItem it = new FolderItem();
                                it.Name = "微信（自定义保存路径）";
                                it.Path = p;
                                it.Kind = "应用数据";
                                it.Note = "来自 HKCU\\Software\\Tencent\\WeChat\\FileSavePath";
                                it.Exists = true;
                                list.Add(it);
                                seen.Add(p);
                            }
                        }
                    }
                }
            }
            catch { }

            if (deep) ScanDeep(list, seen, progress, cancel);
            return list;
        }

        // 兼容旧调用（不扫描全盘）
        public static List<FolderItem> Detect()
        {
            return Detect(false, null, null);
        }

        static void ScanDeep(List<FolderItem> list, HashSet<string> seen, Action<string> progress, Func<bool> cancel)
        {
            // 内置清单里已有的路径，不再重复列举它的上级目录
            List<string> known = new List<string>(seen);

            string[] flags = new string[] { "L", "R", "W", "P" };
            foreach (string flag in flags)
            {
                string root = RootOf(flag);
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;

                string[] lv1 = new string[0];
                try { lv1 = Directory.GetDirectories(root); } catch { }
                foreach (string d1 in lv1)
                {
                    if (cancel != null && cancel()) return;
                    string n1 = System.IO.Path.GetFileName(d1);
                    if (IsSkipped(n1)) continue;
                    if (progress != null) progress("扫描 " + RootLabel(flag) + "\\" + n1);
                    AddItem(list, seen, n1, d1, "全盘扫描 · " + RootLabel(flag));

                    // Local / Roaming 再下一层（厂商\程序）
                    if (flag != "L" && flag != "R") continue;
                    string[] lv2 = new string[0];
                    try { lv2 = Directory.GetDirectories(d1); } catch { }
                    foreach (string d2 in lv2)
                    {
                        if (cancel != null && cancel()) return;
                        string n2 = System.IO.Path.GetFileName(d2);
                        string rel = n1 + "\\" + n2;
                        if (IsSkipped(rel)) continue;
                        if (IsParentOfKnown(d2, known)) continue;
                        if (IsUnderKnown(d2, known)) continue;
                        AddItem(list, seen, n1 + "\\" + n2, d2, "全盘扫描 · " + RootLabel(flag) + "\\" + n1);
                    }
                    if (list.Count > 900) return;
                }
            }
            if (progress != null) progress("扫描完成");
        }

        static bool IsSkipped(string rel)
        {
            string low = rel.ToLowerInvariant();
            foreach (string s in DeepSkip) if (low == s) return true;
            return false;
        }

        static bool IsParentOfKnown(string dir, List<string> known)
        {
            string p = dir.TrimEnd('\\') + "\\";
            foreach (string k in known)
                if (k.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // 候选目录位于某个已识别目录内部（如 Local\Adobe 已识别，则 Adobe\Acrobat 不再重复列）
        static bool IsUnderKnown(string dir, List<string> known)
        {
            string p = dir.TrimEnd('\\');
            foreach (string k in known)
                if (p.Length > k.Length && p.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static void AddItem(List<FolderItem> list, HashSet<string> seen, string name, string path, string note)
        {
            string p = path.TrimEnd('\\');
            if (seen.Contains(p)) return;
            try { if (Directory.GetFileSystemEntries(p).Length == 0) return; } catch { return; }
            FolderItem it = new FolderItem();
            it.Name = name;
            it.Path = p;
            it.Kind = "应用数据";
            it.Note = note;
            it.Exists = true;
            list.Add(it);
            seen.Add(p);
        }

        // 删除前的安全校验：不允许删盘符根、用户目录根本身、系统目录
        public static bool IsSafeDeleteTarget(string path)
        {
            string full;
            try { full = System.IO.Path.GetFullPath(path).TrimEnd('\\'); } catch { return false; }
            if (full.Length < 4) return false;
            string root;
            try { root = System.IO.Path.GetPathRoot(full); } catch { return false; }
            if (string.IsNullOrEmpty(root) || root.Length < 2) return false;
            if (string.Equals(full, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;

            string[] banned = new string[] {
                FsCore.ProfileDir,
                RootOf("D"), RootOf("L"), RootOf("R"), RootOf("W"), RootOf("P"),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                System.IO.Path.Combine(System.IO.Path.GetPathRoot(FsCore.ProfileDir), "Users"),
                System.IO.Path.Combine(System.IO.Path.GetPathRoot(FsCore.ProfileDir), "Windows")
            };
            foreach (string b in banned)
            {
                if (string.IsNullOrEmpty(b)) continue;
                if (string.Equals(full.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        // 删除一个应用数据目录：Junction 先拆链接，再删真正数据所在目录
        public static bool Delete(FolderItem it, bool recycle, out string err)
        {
            err = "";
            if (it == null) { err = "没有选择要删除的目录"; return false; }
            string path = (it.Path ?? "").TrimEnd('\\');
            if (!Directory.Exists(path)) { err = "目录不存在：" + path; return false; }
            if (!IsSafeDeleteTarget(path)) { err = "出于安全考虑，不允许删除该位置：" + path; return false; }

            int f, d;
            long size = FsCore.DirSize(path, null, null, out f, out d);

            string target;
            bool isLink = FsCore.IsLink(path, out target);
            if (isLink)
            {
                try { Directory.Delete(path, false); }
                catch (Exception ex) { err = "删除 Junction 失败：" + ex.Message; return false; }
                path = target;
                if (string.IsNullOrEmpty(path) || !Directory.Exists(path) || !IsSafeDeleteTarget(path))
                {
                    Fusion.OpsAudit.Write("目录管家", "删除应用数据", it.Name, true, "仅移除了 Junction 链接");
                    return true;
                }
            }

            if (recycle)
            {
                if (!Cleaner.Recycle(path, out err)) return false;
            }
            else
            {
                if (!FsCore.DeleteTree(path, out err)) { if (err.Length == 0) err = "部分文件被占用，未能删除"; return false; }
            }
            Fusion.OpsAudit.Write("目录管家", "删除应用数据", it.Name + " · " + path, true,
                (isLink ? "Junction + " : "") + (recycle ? "移入回收站 " : "永久删除 ") + FsCore.Human(size));
            return true;
        }
    }

    // ── 缓存 / 大文件扫描 ──
    public static class Cleaner
    {
        public static List<FolderItem> Caches()
        {
            List<FolderItem> list = new List<FolderItem>();
            string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string ra = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

            Add(list, "用户临时目录", Environment.GetEnvironmentVariable("TEMP"));
            Add(list, "本地临时目录", System.IO.Path.Combine(la, "Temp"));
            Add(list, "Chrome 缓存", System.IO.Path.Combine(la, @"Google\Chrome\User Data\Default\Cache"));
            Add(list, "Chrome 代码缓存", System.IO.Path.Combine(la, @"Google\Chrome\User Data\Default\Code Cache"));
            Add(list, "Edge 缓存", System.IO.Path.Combine(la, @"Microsoft\Edge\User Data\Default\Cache"));
            Add(list, "Edge 代码缓存", System.IO.Path.Combine(la, @"Microsoft\Edge\User Data\Default\Code Cache"));
            Add(list, "Firefox 缓存", System.IO.Path.Combine(la, @"Mozilla\Firefox\Profiles"));
            Add(list, "缩略图缓存", System.IO.Path.Combine(la, @"Microsoft\Windows\Explorer"));
            Add(list, "微信缓存", System.IO.Path.Combine(ra, @"Tencent\WeChat"));
            Add(list, "Windows 更新缓存", System.IO.Path.Combine(win, @"SoftwareDistribution\Download"));
            Add(list, "系统临时目录", System.IO.Path.Combine(win, "Temp"));
            return list;
        }

        static void Add(List<FolderItem> list, string name, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (!Directory.Exists(path)) return;
            FolderItem it = new FolderItem();
            it.Name = name;
            it.Path = path;
            it.Kind = "缓存";
            it.Exists = true;
            list.Add(it);
        }

        // 清理缓存：只删目录里的内容，保留目录本身
        public static long Clean(FolderItem it, Action<string> log)
        {
            if (it == null || !Directory.Exists(it.Path)) return 0;
            long before = 0;
            int f, d;
            before = FsCore.DirSize(it.Path, null, null, out f, out d);
            int okFiles = 0, failFiles = 0;
            try
            {
                foreach (string dir in Directory.GetDirectories(it.Path))
                {
                    try
                    {
                        string t;
                        if (FsCore.IsLink(dir, out t)) { try { Directory.Delete(dir, false); } catch { } continue; }
                        string err;
                        if (FsCore.DeleteTree(dir, out err)) okFiles++;
                        else failFiles++;
                    }
                    catch { failFiles++; }
                }
            }
            catch { }
            try
            {
                foreach (string fp in Directory.GetFiles(it.Path))
                {
                    try
                    {
                        File.SetAttributes(fp, FileAttributes.Normal);
                        File.Delete(fp);
                        okFiles++;
                    }
                    catch { failFiles++; }
                }
            }
            catch { }

            int f2, d2;
            long after = FsCore.DirSize(it.Path, null, null, out f2, out d2);
            long freed = Math.Max(0, before - after);
            if (log != null) log("已清理 " + it.Name + "：" + FsCore.Human(freed) +
                                  (failFiles > 0 ? "（" + failFiles + " 项被占用跳过）" : ""));
            Fusion.OpsAudit.Write("目录管家", "清理缓存", it.Name + " · " + it.Path, true, "释放 " + FsCore.Human(freed));
            return freed;
        }

        public class BigFile
        {
            public string Path = "";
            public long Size;
            public DateTime Modified;
        }

        // 大文件扫描
        public static List<BigFile> ScanBig(string root, long minBytes, int max,
                                            Func<bool> cancel, Action<int, string> progress)
        {
            List<BigFile> list = new List<BigFile>();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return list;
            Stack<string> stack = new Stack<string>();
            stack.Push(root);
            int visited = 0;
            while (stack.Count > 0)
            {
                if (cancel != null && cancel()) break;
                string cur = stack.Pop();
                visited++;
                if (progress != null && (visited % 40) == 0) progress(visited, cur);
                string[] fs = new string[0];
                try { fs = Directory.GetFiles(cur); } catch { }
                foreach (string f in fs)
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if (fi.Length < minBytes) continue;
                        BigFile b = new BigFile();
                        b.Path = fi.FullName;
                        b.Size = fi.Length;
                        b.Modified = fi.LastWriteTime;
                        list.Add(b);
                    }
                    catch { }
                }
                string[] ds = new string[0];
                try { ds = Directory.GetDirectories(cur); } catch { }
                foreach (string d in ds)
                {
                    try
                    {
                        if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(d);
                    }
                    catch { }
                }
            }
            list.Sort(delegate(BigFile a, BigFile b) { return b.Size.CompareTo(a.Size); });
            if (list.Count > max) list.RemoveRange(max, list.Count - max);
            return list;
        }

        // 删除单个大文件（进回收站）
        public static bool Recycle(string path, out string err)
        {
            err = "";
            try
            {
                SHFILEOPSTRUCT fo = new SHFILEOPSTRUCT();
                fo.wFunc = 3;   // FO_DELETE
                fo.pFrom = path + "\0\0";
                fo.fFlags = 0x0040 | 0x0010 | 0x0004;   // ALLOWUNDO | NOCONFIRMATION | SILENT
                int r = SHFileOperation(ref fo);
                if (r != 0) { err = "回收站操作返回码 " + r; return false; }
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
    }

    // ── 其他用户 / 整份 Profile ──
    public class UserProfileItem
    {
        public string Account = "";
        public string Sid = "";
        public string ProfilePath = "";
        public bool Current;
        public bool InUse;
        public long Size = -1;
        public string SizeText { get { return Size < 0 ? "未统计" : FsCore.Human(Size); } }
    }

    public static class Profiles
    {
        public static List<UserProfileItem> All()
        {
            List<UserProfileItem> list = new List<UserProfileItem>();
            string me = WindowsIdentity.GetCurrent().User == null ? "" : WindowsIdentity.GetCurrent().User.Value;
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
                {
                    if (k == null) return list;
                    foreach (string sid in k.GetSubKeyNames())
                    {
                        if (sid.Length < 20) continue;   // 跳过 S-1-5-18 等系统账户
                        using (RegistryKey s = k.OpenSubKey(sid))
                        {
                            if (s == null) continue;
                            object pv = s.GetValue("ProfileImagePath", null);
                            string path = pv == null ? "" : Environment.ExpandEnvironmentVariables(pv.ToString());
                            if (string.IsNullOrEmpty(path)) continue;
                            UserProfileItem u = new UserProfileItem();
                            u.Sid = sid;
                            u.ProfilePath = path;
                            u.Current = string.Equals(sid, me, StringComparison.OrdinalIgnoreCase);
                            u.Account = AccountOf(path);
                            u.InUse = IsInUse(path);
                            list.Add(u);
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        // 账户名直接取配置目录的末级名称（不调 SID→NTAccount 转换：域环境会卡住几十秒）
        static string AccountOf(string profilePath)
        {
            try
            {
                string name = System.IO.Path.GetFileName(profilePath.TrimEnd('\\'));
                if (!string.IsNullOrEmpty(name)) return name;
            }
            catch { }
            return profilePath;
        }

        // NTUSER.DAT 是否被占用（= 该用户已登录）
        static bool IsInUse(string profilePath)
        {
            try
            {
                string dat = System.IO.Path.Combine(profilePath, "NTUSER.DAT");
                if (!File.Exists(dat)) return true;
                using (FileStream fs = new FileStream(dat, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                return false;
            }
            catch { return true; }
        }

        public static long Size(UserProfileItem u, Func<bool> cancel)
        {
            int f, d;
            return FsCore.DirSize(u.ProfilePath, cancel, null, out f, out d);
        }

        // 整份 Profile 迁移：robocopy 复制（保留 ACL） + 改 ProfileImagePath
        public static bool MoveProfile(UserProfileItem u, string targetRoot, Action<string> log,
                                       Func<bool> cancel, out string err)
        {
            err = "";
            Action<string> L = delegate(string s) { if (log != null) log(s); };
            if (u == null) { err = "没有选择用户"; return false; }
            if (u.Current) { err = "不能迁移当前正在登录用户的整份配置，请用另一个管理员账户登录后操作"; return false; }
            if (u.InUse) { err = "该用户仍处于登录状态（NTUSER.DAT 被占用），请先注销该用户"; return false; }
            if (!Directory.Exists(u.ProfilePath)) { err = "配置目录不存在：" + u.ProfilePath; return false; }
            if (!FsCore.IsAdmin()) { err = "需要管理员权限"; return false; }

            string dst = FsCore.UniqueDest(targetRoot, System.IO.Path.GetFileName(u.ProfilePath.TrimEnd('\\')));
            long free = FsCore.FreeSpace(targetRoot);
            L("准备把 " + u.ProfilePath + " 迁移到 " + dst);
            L("目标可用空间：" + FsCore.Human(free));

            // robocopy 保留 ACL / 时间戳，跳过 Junction
            string args = "\"" + u.ProfilePath + "\" \"" + dst + "\" /E /COPYALL /DCOPY:T /XJ /R:1 /W:1 /NFL /NDL /NP";
            L("正在复制（robocopy /COPYALL，大配置可能较久）…");
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("robocopy.exe", args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.GetEncoding(936);
                psi.StandardErrorEncoding = Encoding.GetEncoding(936);
                using (Process p = Process.Start(psi))
                {
                    string line;
                    while ((line = p.StandardOutput.ReadLine()) != null)
                    {
                        if (cancel != null && cancel()) { try { p.Kill(); } catch { } err = "已取消"; return false; }
                        if (line.Trim().Length > 0) L("  " + line.Trim());
                    }
                    p.WaitForExit();
                    // robocopy 0-7 都算成功
                    if (p.ExitCode > 7) { err = "robocopy 失败（返回码 " + p.ExitCode + "）"; return false; }
                }
            }
            catch (Exception ex) { err = "复制失败：" + ex.Message; return false; }

            L("复制完成，正在修改 ProfileImagePath…");
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\" + u.Sid, true))
                {
                    if (k == null) { err = "无法打开 ProfileList 项"; return false; }
                    k.SetValue("ProfileImagePath", dst, RegistryValueKind.ExpandString);
                }
            }
            catch (Exception ex) { err = "写入注册表失败：" + ex.Message; return false; }

            Fusion.OpsAudit.Write("目录管家", "迁移整份用户配置", u.Account + " → " + dst, true, "原位置保留：" + u.ProfilePath);
            L("已修改 ProfileImagePath，重启或该用户下次登录后生效");
            L("原配置目录保留在 " + u.ProfilePath + "，确认无问题后可手工删除");
            return true;
        }

        // 该 SID 在系统里还能解析到账户吗（解析不到 = 账户已删除，只剩配置目录残留）
        public static bool AccountExists(string sid)
        {
            try
            {
                SecurityIdentifier s = new SecurityIdentifier(sid);
                NTAccount acct = s.Translate(typeof(NTAccount)) as NTAccount;
                return acct != null && !string.IsNullOrEmpty(acct.Value);
            }
            catch { return false; }
        }

        // 删除配置目录本身（用户账号已删除后的残留清理）
        public static bool DeleteProfile(UserProfileItem u, bool recycle, Action<string> log, out string err)
        {
            err = "";
            Action<string> L = delegate(string s) { if (log != null) log(s); };
            if (u == null) { err = "没有选择用户"; return false; }
            if (u.Current) { err = "不能删除当前正在登录用户的配置目录"; return false; }
            if (!FsCore.IsAdmin()) { err = "需要管理员权限才能删除用户配置目录"; return false; }

            string path = (u.ProfilePath ?? "").TrimEnd('\\');
            if (!Directory.Exists(path)) { err = "配置目录不存在：" + path; return false; }
            if (IsInUse(path)) { err = "该用户仍处于登录状态（NTUSER.DAT 被占用），请先注销或重启后再删除"; return false; }
            if (!AppDataItems.IsSafeDeleteTarget(path)) { err = "出于安全考虑，不允许删除该位置：" + path; return false; }

            int f, d;
            long size = FsCore.DirSize(path, null, null, out f, out d);
            L("准备删除 " + u.Account + " 的配置目录：" + path + "（" + FsCore.Human(size) + " / " + f + " 个文件）");

            if (recycle)
            {
                if (!Cleaner.Recycle(path, out err)) return false;
            }
            else
            {
                if (!FsCore.DeleteTree(path, out err))
                {
                    if (err.Length == 0) err = "部分文件被占用，未能删除";
                    return false;
                }
            }
            L("已删除：" + path);
            Fusion.OpsAudit.Write("目录管家", "删除用户配置目录", u.Account + " · " + path, true,
                (recycle ? "移入回收站 " : "永久删除 ") + FsCore.Human(size));
            return true;
        }

        // 清理注册表残留：HKLM\...\ProfileList\<SID>
        public static bool RemoveProfileListEntry(string sid, out string err)
        {
            err = "";
            if (string.IsNullOrEmpty(sid) || !sid.StartsWith("S-1-5-", StringComparison.OrdinalIgnoreCase))
            {
                err = "SID 不合法";
                return false;
            }
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList", true))
                {
                    if (k == null) { err = "无法打开 ProfileList"; return false; }
                    k.DeleteSubKeyTree(sid, false);
                }
                Fusion.OpsAudit.Write("目录管家", "清理配置注册表残留", sid, true, "已删除 ProfileList 项");
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }
    }
}
