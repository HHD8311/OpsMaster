// ============================================================
//  注册表管理（RegMaster）—— 底层操作
//  · RegItem    ：一条搜索结果
//  · Rg         ：注册表读写 / 备份 / 导出 / 导入 / 搜索（全部静态方法，异常内部消化）
//  · ValueEditForm：新建 / 修改值的自定义弹窗
//  说明：编译器为 .NET Framework 4.0 自带 csc（C# 5），不使用字符串内插、?.、nameof、out var。
// ============================================================
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RegMaster
{
    // ── 一条搜索结果 ──
    public sealed class RegItem
    {
        public string Kind;      // 键 / 值
        public string Path;      // 键的完整路径，或「键路径 + \ + 值名」
        public string KeyPath;   // 所属键
        public string Value;     // 值名（键结果为空）
        public string Preview;   // 匹配到的内容摘要
    }

    internal static class Rg
    {
        public const string BackupDirName = "regbackup";

        // reg.exe 统一用 OEM 代码页解码，避免中文路径乱码
        [DllImport("kernel32.dll")]
        private static extern int GetOEMCP();

        private static Encoding enc;
        public static Encoding Enc
        {
            get
            {
                if (enc == null)
                {
                    try { enc = Encoding.GetEncoding(GetOEMCP()); }
                    catch { enc = null; }
                    if (enc == null)
                    {
                        try { enc = Encoding.GetEncoding(936); }
                        catch { enc = Encoding.Default; }
                    }
                }
                return enc;
            }
        }

        // ── 管理员判断（未提权时 HKLM 写入会失败，只读仍可用）──
        public static bool IsAdmin()
        {
            try
            {
                using (System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent())
                    return new System.Security.Principal.WindowsPrincipal(id).IsInRole(
                        System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        // ── 五个根键（名称 / 英文缩写 / 用户可见名）──
        public static string[] RootKeys()
        {
            return new string[] { "HKEY_LOCAL_MACHINE", "HKEY_CURRENT_USER", "HKEY_CLASSES_ROOT", "HKEY_USERS", "HKEY_CURRENT_CONFIG" };
        }

        public static string RootShort(string full)
        {
            if (full == null) return "";
            if (full.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)) return "HKLM";
            if (full.StartsWith("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)) return "HKCU";
            if (full.StartsWith("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase)) return "HKCR";
            if (full.StartsWith("HKEY_USERS", StringComparison.OrdinalIgnoreCase)) return "HKU";
            if (full.StartsWith("HKEY_CURRENT_CONFIG", StringComparison.OrdinalIgnoreCase)) return "HKCC";
            return full;
        }

        public static string RootTip(string full)
        {
            if (full == "HKEY_LOCAL_MACHINE") return "本机设置（写操作需管理员）";
            if (full == "HKEY_CURRENT_USER") return "当前用户设置";
            if (full == "HKEY_CLASSES_ROOT") return "文件关联与 COM 注册";
            if (full == "HKEY_USERS") return "所有用户配置单元";
            if (full == "HKEY_CURRENT_CONFIG") return "当前硬件配置";
            return "";
        }

        // 根键名 → RegistryKey
        public static RegistryKey OpenRoot(string full)
        {
            if (full == null) return null;
            if (full.Equals("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)) return Registry.LocalMachine;
            if (full.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)) return Registry.CurrentUser;
            if (full.Equals("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase)) return Registry.ClassesRoot;
            if (full.Equals("HKEY_USERS", StringComparison.OrdinalIgnoreCase)) return Registry.Users;
            if (full.Equals("HKEY_CURRENT_CONFIG", StringComparison.OrdinalIgnoreCase)) return Registry.CurrentConfig;
            return null;
        }

        // 完整路径 → 缩写路径（reg.exe 认缩写形式）
        public static string ToShort(string full)
        {
            if (string.IsNullOrEmpty(full)) return "";
            string[] longNames = RootKeys();
            string[] shortNames = new string[] { "HKLM", "HKCU", "HKCR", "HKU", "HKCC" };
            for (int i = 0; i < longNames.Length; i++)
            {
                if (full.StartsWith(longNames[i], StringComparison.OrdinalIgnoreCase))
                    return shortNames[i] + full.Substring(longNames[i].Length);
            }
            return full;
        }

        // 缩写路径 → 完整路径（地址栏跳转用）
        public static string Normalize(string path)
        {
            if (path == null) return "";
            string p = path.Trim();
            if (p.Length == 0) return "";
            p = p.Replace('/', '\\');
            while (p.StartsWith("\\")) p = p.Substring(1);
            while (p.EndsWith("\\") && p.Length > 1) p = p.Substring(0, p.Length - 1);

            string[][] map = new string[][] {
                new string[] { "HKLM", "HKEY_LOCAL_MACHINE" },
                new string[] { "HKEY_LOCAL_MACHINE", "HKEY_LOCAL_MACHINE" },
                new string[] { "HKCU", "HKEY_CURRENT_USER" },
                new string[] { "HKEY_CURRENT_USER", "HKEY_CURRENT_USER" },
                new string[] { "HKCR", "HKEY_CLASSES_ROOT" },
                new string[] { "HKEY_CLASSES_ROOT", "HKEY_CLASSES_ROOT" },
                new string[] { "HKU", "HKEY_USERS" },
                new string[] { "HKEY_USERS", "HKEY_USERS" },
                new string[] { "HKCC", "HKEY_CURRENT_CONFIG" },
                new string[] { "HKEY_CURRENT_CONFIG", "HKEY_CURRENT_CONFIG" }
            };
            for (int i = 0; i < map.Length; i++)
            {
                string from = map[i][0], to = map[i][1];
                if (p.Equals(from, StringComparison.OrdinalIgnoreCase)) return to;
                if (p.StartsWith(from + "\\", StringComparison.OrdinalIgnoreCase)) return to + p.Substring(from.Length);
            }
            return p;
        }

        // 完整路径 → 可用的 RegistryKey（调用方负责释放；根键自身不释放由系统管理）
        public static RegistryKey OpenKey(string fullPath, bool writable)
        {
            string full = Normalize(fullPath);
            if (full.Length == 0) return null;
            int idx = full.IndexOf('\\');
            string rootName = idx < 0 ? full : full.Substring(0, idx);
            string rest = idx < 0 ? "" : full.Substring(idx + 1);
            RegistryKey root = OpenRoot(rootName);
            if (root == null) return null;
            if (rest.Length == 0) return root;
            try { return root.OpenSubKey(rest, writable); }
            catch { return null; }
        }

        // 拆出父路径
        public static string ParentOf(string fullPath)
        {
            string full = Normalize(fullPath);
            int idx = full.LastIndexOf('\\');
            if (idx <= 0) return full;
            return full.Substring(0, idx);
        }

        public static string LeafOf(string fullPath)
        {
            string full = Normalize(fullPath);
            int idx = full.LastIndexOf('\\');
            return idx < 0 ? full : full.Substring(idx + 1);
        }

        // ── exe 同目录 data\regbackup ──
        public static string BackupDir()
        {
            string dir = "";
            try { dir = Path.GetDirectoryName(Application.ExecutablePath); }
            catch { dir = null; }
            if (string.IsNullOrEmpty(dir)) dir = Environment.CurrentDirectory;
            return Path.Combine(Path.Combine(dir, "data"), BackupDirName);
        }

        public static string SafeFileName(string text)
        {
            if (string.IsNullOrEmpty(text)) text = "reg";
            char[] bad = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool ok = true;
                for (int j = 0; j < bad.Length; j++) { if (bad[j] == c || c == '\\' || c == '/') { ok = false; break; } }
                sb.Append(ok ? c : '_');
            }
            string s = sb.ToString();
            if (s.Length > 80) s = s.Substring(s.Length - 80);
            return s.Length == 0 ? "reg" : s;
        }

        // ── reg.exe 调用（带超时，输出按 OEM 代码页解码；不弹黑窗）──
        public static int RunReg(string args, int timeoutMs, out string output)
        {
            output = "";
            ProcessStartInfo psi = new ProcessStartInfo("reg.exe", args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Enc;
            psi.StandardErrorEncoding = Enc;

            StringBuilder sb = new StringBuilder();
            try
            {
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) { lock (sb) sb.AppendLine(e.Data); }
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) { lock (sb) sb.AppendLine(e.Data); }
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        lock (sb) output = sb.ToString() + "\r\n（reg.exe 超时，已终止）";
                        return -1;
                    }
                    p.WaitForExit();
                    lock (sb) output = sb.ToString();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = "调用 reg.exe 失败：" + ex.Message;
                return -2;
            }
        }

        // ── 备份单个键到 data\regbackup\，返回备份文件路径；失败返回 null 并回填原因 ──
        public static string Backup(string keyPath, out string reason)
        {
            reason = "";
            string full = Normalize(keyPath);
            if (full.Length == 0) { reason = "路径为空"; return null; }
            string dir = BackupDir();
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch (Exception ex) { reason = "备份目录创建失败：" + ex.Message; return null; }

            string name = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + SafeFileName(ToShort(full)) + ".reg";
            string file = Path.Combine(dir, name);
            string outp;
            int code = RunReg("export \"" + ToShort(full) + "\" \"" + file + "\" /y", 20000, out outp);
            if (code == 0 && File.Exists(file) && new FileInfo(file).Length > 0)
                return file;

            reason = "备份失败（退出码 " + code + "）";
            string[] lines = (outp ?? "").Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                if (ln.Length == 0) continue;
                reason = reason + "：" + ln;
                break;
            }
            return null;
        }

        // ── 导出到指定文件（已有同名文件时由 reg.exe /y 覆盖）──
        public static bool ExportTo(string keyPath, string file, out string error)
        {
            error = "";
            string outp;
            int code = RunReg("export \"" + ToShort(Normalize(keyPath)) + "\" \"" + file + "\" /y", 120000, out outp);
            if (code == 0 && File.Exists(file)) return true;
            error = "导出失败（退出码 " + code + "）：" + FirstLine(outp);
            return false;
        }

        // ── 导入 .reg（会写入注册表，调用方需先确认）──
        public static bool ImportFile(string file, bool silent, out string error, out string output)
        {
            error = "";
            string outp;
            int code = RunReg("import \"" + file + "\"" + (silent ? " /s" : ""), 300000, out outp);
            output = outp;
            if (code == 0) return true;
            error = "导入失败（退出码 " + code + "）：" + FirstLine(outp);
            return false;
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "无输出";
            string[] lines = text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Trim().Length > 0) return lines[i].Trim();
            return "无输出";
        }

        // ── 复制路径（无 CMD 窗口）──
        public static bool CopyText(string text)
        {
            try { Clipboard.SetText(text); return true; }
            catch { return TryCopyViaCmd(text); }
        }

        private static bool TryCopyViaCmd(string text)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "regmaster_copy_" + Environment.TickCount + ".txt");
            try
            {
                File.WriteAllText(tmp, text, Encoding.Default);
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c clip < \"" + tmp + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(4000)) { try { p.Kill(); } catch { } }
                    return true;
                }
            }
            catch { return false; }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        // ── 列子键（无权限时跳过继续）──
        public static List<string> SubKeys(string keyPath, out string error)
        {
            error = "";
            List<string> list = new List<string>();
            RegistryKey k = null;
            try
            {
                k = OpenKey(keyPath, false);
                if (k == null) { error = "无权访问或键不存在"; return list; }
                string[] names = k.GetSubKeyNames();
                if (names == null) return list;
                Array.Sort(names, StringComparer.OrdinalIgnoreCase);
                list.AddRange(names);
            }
            catch (Exception ex) { error = Explain(ex); }
            finally { SafeClose(k); }
            return list;
        }

        // ── 列的关闭（根键不能 Dispose）──
        public static void SafeClose(RegistryKey k)
        {
            if (k == null) return;
            try
            {
                string n = k.Name;
                bool isRoot = false;
                string[] roots = RootKeys();
                for (int i = 0; i < roots.Length; i++) if (n.Equals(roots[i], StringComparison.OrdinalIgnoreCase)) isRoot = true;
                if (!isRoot) k.Close();
            }
            catch { }
        }

        // ── 读取一个键下的所有值（类型 + 展示文本）──
        public static List<string[]> ReadValues(string keyPath, out string error)
        {
            error = "";
            List<string[]> rows = new List<string[]>();
            RegistryKey k = null;
            try
            {
                k = OpenKey(keyPath, false);
                if (k == null) { error = "无权访问或键不存在"; return rows; }
                string[] names = k.GetValueNames();
                for (int i = 0; i < names.Length; i++)
                {
                    string vn = names[i];
                    RegistryValueKind vk = RegistryValueKind.Unknown;
                    object vd = null;
                    try
                    {
                        vk = k.GetValueKind(vn);
                        vd = k.GetValue(vn, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    }
                    catch (Exception ex) { error = Explain(ex); }
                    rows.Add(new string[] { vn, TypeName(vk), DataText(vk, vd), ValueSearchText(vd) });
                }
            }
            catch (Exception ex) { error = Explain(ex); }
            finally { SafeClose(k); }
            return rows;
        }

        // ── 类型名 ──
        public static string TypeName(RegistryValueKind kind)
        {
            switch (kind)
            {
                case RegistryValueKind.String: return "REG_SZ";
                case RegistryValueKind.ExpandString: return "REG_EXPAND_SZ";
                case RegistryValueKind.MultiString: return "REG_MULTI_SZ";
                case RegistryValueKind.Binary: return "REG_BINARY";
                case RegistryValueKind.DWord: return "REG_DWORD";
                case RegistryValueKind.QWord: return "REG_QWORD";
                case RegistryValueKind.None: return "REG_NONE";
                default: return "未知类型";
            }
        }

        public static RegistryValueKind KindOf(string typeName)
        {
            switch (typeName)
            {
                case "REG_SZ": return RegistryValueKind.String;
                case "REG_EXPAND_SZ": return RegistryValueKind.ExpandString;
                case "REG_MULTI_SZ": return RegistryValueKind.MultiString;
                case "REG_BINARY": return RegistryValueKind.Binary;
                case "REG_DWORD": return RegistryValueKind.DWord;
                case "REG_QWORD": return RegistryValueKind.QWord;
                default: return RegistryValueKind.String;
            }
        }

        // ── 数据展示：DWORD 同时给十六进制与十进制；二进制给十六进制并截断；多字符串合成一行 ──
        public static string DataText(RegistryValueKind kind, object val)
        {
            if (val == null) return "(未设置)";
            try
            {
                if (kind == RegistryValueKind.DWord)
                {
                    uint u = Convert.ToUInt32(val, CultureInfo.InvariantCulture);
                    return "0x" + u.ToString("X8", CultureInfo.InvariantCulture) + "  (" + ((int)u).ToString(CultureInfo.InvariantCulture) + ")";
                }
                if (kind == RegistryValueKind.QWord)
                {
                    ulong u = Convert.ToUInt64(val, CultureInfo.InvariantCulture);
                    return "0x" + u.ToString("X16", CultureInfo.InvariantCulture) + "  (" + u.ToString(CultureInfo.InvariantCulture) + ")";
                }
                if (kind == RegistryValueKind.Binary)
                {
                    byte[] b = val as byte[];
                    if (b == null) return val.ToString();
                    StringBuilder sb = new StringBuilder();
                    int cap = b.Length > 64 ? 64 : b.Length;
                    for (int i = 0; i < cap; i++) sb.Append(b[i].ToString("X2", CultureInfo.InvariantCulture));
                    string s = sb.ToString();
                    if (b.Length > cap) s = s + " ...（共 " + b.Length + " 字节）";
                    return s;
                }
                if (kind == RegistryValueKind.MultiString)
                {
                    string[] arr = val as string[];
                    if (arr == null) return val.ToString();
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < arr.Length; i++)
                    {
                        if (i > 0) sb.Append(" ⏎ ");
                        sb.Append(arr[i]);
                    }
                    if (sb.Length == 0) return "(空)";
                    return sb.ToString();
                }
                return val.ToString();
            }
            catch { return ""; }
        }

        // 搜索用的原始文本（不截断）
        public static string ValueSearchText(object val)
        {
            if (val == null) return "";
            try
            {
                byte[] b = val as byte[];
                if (b != null)
                {
                    StringBuilder sb = new StringBuilder();
                    int cap = b.Length > 256 ? 256 : b.Length;
                    for (int i = 0; i < cap; i++) sb.Append(b[i].ToString("X2", CultureInfo.InvariantCulture));
                    return sb.ToString();
                }
                string[] arr = val as string[];
                if (arr != null) return string.Join(" ", arr);
                return val.ToString();
            }
            catch { return ""; }
        }

        // ── 写入值（调用方先备份 / 确认）──
        public static bool SetValue(string keyPath, string name, string typeName, string text, out string error)
        {
            error = "";
            RegistryKey k = null;
            try
            {
                k = OpenKey(keyPath, true);
                if (k == null) { error = "无法打开键（可能权限不足）"; return false; }
                RegistryValueKind kind = KindOf(typeName);
                object data = ParseData(kind, text);
                if (name == null) name = "";
                k.SetValue(name, data, kind);
                return true;
            }
            catch (Exception ex) { error = Explain(ex); return false; }
            finally { SafeClose(k); }
        }

        // 文本 → 具体数据；解析失败抛异常（界面给出中文原因）
        private static object ParseData(RegistryValueKind kind, string text)
        {
            if (text == null) text = "";
            switch (kind)
            {
                case RegistryValueKind.DWord:
                    {
                        string t = text.Trim();
                        uint v;
                        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!uint.TryParse(t.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                                throw new FormatException("REG_DWORD 十六进制格式不正确（例如 0x1F）");
                        }
                        else if (!uint.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                        {
                            throw new FormatException("REG_DWORD 需要十进制或 0x 开头的十六进制数字");
                        }
                        return unchecked((int)v);
                    }
                case RegistryValueKind.QWord:
                    {
                        string t = text.Trim();
                        ulong v;
                        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!ulong.TryParse(t.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                                throw new FormatException("REG_QWORD 十六进制格式不正确（例如 0x1A2B）");
                        }
                        else if (!ulong.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                        {
                            throw new FormatException("REG_QWORD 需要十进制或 0x 开头的十六进制数字");
                        }
                        return unchecked((long)v);
                    }
                case RegistryValueKind.Binary:
                    {
                        string t = text.Replace("\r", "").Replace("\n", "").Replace(" ", "").Replace(",", "").Replace("\t", "");
                        if (t.Length == 0) return new byte[0];
                        if (t.Length % 2 != 0) throw new FormatException("REG_BINARY 十六进制位数必须是偶数");
                        byte[] b = new byte[t.Length / 2];
                        for (int i = 0; i < b.Length; i++)
                        {
                            string pair = t.Substring(i * 2, 2);
                            b[i] = byte.Parse(pair, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        }
                        return b;
                    }
                case RegistryValueKind.MultiString:
                    {
                        string t = text.Replace("\r\n", "\n").Replace("\r", "\n");
                        if (t.Length == 0) return new string[] { "" };
                        return t.Split('\n');
                    }
                default:
                    return text;
            }
        }

        // ── 读取某个值的可编辑文本（供修改弹窗回填）──
        public static bool ReadRawText(string keyPath, string name, out string typeName, out string raw, out string error)
        {
            typeName = "REG_SZ";
            raw = "";
            error = "";
            RegistryKey k = null;
            try
            {
                k = OpenKey(keyPath, false);
                if (k == null) { error = "无权访问或键不存在"; return false; }
                RegistryValueKind kind = k.GetValueKind(name);
                object val = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                typeName = TypeName(kind);
                raw = RawText(kind, val);
                return true;
            }
            catch (Exception ex) { error = Explain(ex); return false; }
            finally { SafeClose(k); }
        }

        // 值 → 可编辑文本（DWORD/QWORD 十进制，二进制按 16 字节换行，多字符串按行）
        public static string RawText(RegistryValueKind kind, object val)
        {
            if (val == null) return "";
            try
            {
                if (kind == RegistryValueKind.DWord)
                    return Convert.ToUInt32(val, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                if (kind == RegistryValueKind.QWord)
                    return Convert.ToUInt64(val, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                if (kind == RegistryValueKind.Binary)
                {
                    byte[] b = val as byte[];
                    if (b == null) return "";
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < b.Length; i++)
                    {
                        if (i > 0 && i % 16 == 0) sb.Append("\r\n");
                        else if (i > 0) sb.Append(' ');
                        sb.Append(b[i].ToString("X2", CultureInfo.InvariantCulture));
                    }
                    return sb.ToString();
                }
                if (kind == RegistryValueKind.MultiString)
                {
                    string[] arr = val as string[];
                    if (arr == null) return "";
                    return string.Join("\r\n", arr);
                }
                return val.ToString();
            }
            catch { return ""; }
        }

        // ── 删除值 / 新建子键 / 删除子键 ──
        public static bool DeleteValue(string keyPath, string name, out string error)
        {
            error = "";
            RegistryKey k = null;
            try
            {
                k = OpenKey(keyPath, true);
                if (k == null) { error = "无法打开键（可能权限不足）"; return false; }
                if (name == null) name = "";
                k.DeleteValue(name, false);
                return true;
            }
            catch (Exception ex) { error = Explain(ex); return false; }
            finally { SafeClose(k); }
        }

        public static bool CreateSubKey(string parentPath, string subName, out string error)
        {
            error = "";
            RegistryKey k = null, created = null;
            try
            {
                string p = Normalize(parentPath);
                RegistryKey root = OpenRoot(RootOf(p));
                if (root == null) { error = "根键无法识别"; return false; }
                string rest = p.Substring(RootOf(p).Length).TrimStart('\\');
                k = rest.Length == 0 ? root : root.OpenSubKey(rest, true);
                if (k == null) { error = "无法打开父键（可能权限不足）"; return false; }
                created = k.CreateSubKey(subName);
                return created != null;
            }
            catch (Exception ex) { error = Explain(ex); return false; }
            finally
            {
                SafeClose(created);
                SafeClose(k);
            }
        }

        public static bool DeleteSubKey(string keyPath, out string error)
        {
            error = "";
            RegistryKey parentKey = null;
            try
            {
                string p = Normalize(keyPath);
                string parent = ParentOf(p);
                string leaf = LeafOf(p);
                if (parent.Equals(p, StringComparison.OrdinalIgnoreCase)) { error = "根键不允许删除"; return false; }
                parentKey = OpenKey(parent, true);
                if (parentKey == null) { error = "无法打开父键（可能权限不足）"; return false; }
                parentKey.DeleteSubKeyTree(leaf);
                return true;
            }
            catch (Exception ex) { error = Explain(ex); return false; }
            finally { SafeClose(parentKey); }
        }

        public static string RootOf(string fullPath)
        {
            string full = Normalize(fullPath);
            int idx = full.IndexOf('\\');
            return idx < 0 ? full : full.Substring(0, idx);
        }

        // ── 异常翻译成中文原因 ──
        public static string Explain(Exception ex)
        {
            if (ex == null) return "未知错误";
            if (ex is System.Security.SecurityException)
                return "权限不足：该键受系统保护，请以管理员身份运行后再试";
            if (ex is UnauthorizedAccessException)
                return "权限不足：无法写入该键（请以管理员身份运行）";
            if (ex is IOException)
                return "注册表读取/写入失败：" + ex.Message;
            if (ex is FormatException)
                return "数据格式不正确：" + ex.Message;
            return ex.Message;
        }

        // ── 数据格式校验（供弹窗即时提示）──
        public static bool ValidateData(string typeName, string text, out string error)
        {
            error = "";
            try { ParseData(KindOf(typeName), text); return true; }
            catch (Exception ex) { error = Explain(ex); return false; }
        }

        // ── 搜索取消标记（volatile 不能被 ref 传递，用类包一层）──
        public sealed class CancelFlag
        {
            private volatile bool flag;
            public bool IsSet { get { return flag; } }
            public void Set() { flag = true; }
            public void Reset() { flag = false; }
        }

        // ── 在根键下递归搜索子键名与值名/值数据 ──
        //    maxResults 限制结果条数，maxNodes 限制访问的键个数，maxDepth 限制深度，防止卡死。
        public static List<RegItem> Search(string rootPath, string keyword, int maxResults, int maxNodes, int maxDepth,
                                           CancelFlag cancel, out bool truncated, out int visited)
        {
            truncated = false;
            visited = 0;
            List<RegItem> hits = new List<RegItem>();
            string root = Normalize(rootPath);
            string kw = keyword == null ? "" : keyword.Trim();
            if (root.Length == 0 || kw.Length == 0) return hits;

            Stack<string[]> stack = new Stack<string[]>();
            stack.Push(new string[] { root, "0" });

            while (stack.Count > 0)
            {
                if (cancel != null && cancel.IsSet) { truncated = true; break; }
                if (visited >= maxNodes) { truncated = true; break; }

                string[] cur = stack.Pop();
                string path = cur[0];
                int depth = 0;
                int.TryParse(cur[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out depth);
                visited++;

                RegistryKey k = null;
                try
                {
                    if (depth > 0 && LeafOf(path).IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hits.Add(MakeItem("键", path, "", "键名匹配：" + LeafOf(path)));
                        if (hits.Count >= maxResults) { truncated = true; break; }
                    }

                    k = OpenKey(path, false);
                    if (k == null) continue;

                    string[] valueNames = k.GetValueNames();
                    for (int i = 0; i < valueNames.Length; i++)
                    {
                        if (cancel != null && cancel.IsSet) { truncated = true; break; }
                        string vn = valueNames[i];
                        object vd = null;
                        try
                        {
                            vd = k.GetValue(vn, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        }
                        catch { }
                        string body = ValueSearchText(vd);
                        string dispName = vn.Length == 0 ? "(默认)" : vn;
                        bool nameHit = vn.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
                        bool dataHit = body.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!nameHit && !dataHit) continue;
                        string preview = nameHit && !dataHit
                            ? "值名匹配：" + dispName
                            : dispName + " = " + Clip(body, 120);
                        hits.Add(MakeItem("值", path, vn, preview));
                        if (hits.Count >= maxResults) { truncated = true; break; }
                    }
                    if (truncated) break;

                    if (depth < maxDepth)
                    {
                        string[] subs = k.GetSubKeyNames();
                        if (subs != null)
                        {
                            // 排序后再压栈，出栈顺序更接近自然顺序
                            Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
                            for (int i = subs.Length - 1; i >= 0; i--)
                            {
                                if (subs[i] == null || subs[i].Length == 0) continue;
                                stack.Push(new string[] { path + "\\" + subs[i], (depth + 1).ToString(CultureInfo.InvariantCulture) });
                            }
                        }
                    }
                }
                catch { /* 单个键读失败不影响整体搜索 */ }
                finally { SafeClose(k); }
            }
            return hits;
        }

        private static RegItem MakeItem(string kind, string keyPath, string value, string preview)
        {
            RegItem it = new RegItem();
            it.Kind = kind;
            it.KeyPath = keyPath;
            it.Value = value;
            it.Preview = preview;
            it.Path = kind == "值"
                ? keyPath + "\\" + (value.Length == 0 ? "(默认)" : value)
                : keyPath;
            return it;
        }

        public static string Clip(string text, int max)
        {
            if (text == null) return "";
            string t = text.Replace("\r", " ").Replace("\n", " ");
            if (t.Length <= max) return t;
            return t.Substring(0, max) + " ...";
        }

    }

    // ============================================================
    //  新建 / 修改注册表值的自定义弹窗（名称 + 类型 + 数据）
    // ============================================================
    public class ValueEditForm : Form
    {
        public string ValueName = "";
        public string ValueType = "REG_SZ";
        public string ValueData = "";

        private TextBox nameBox;
        private ComboBox typeBox;
        private TextBox dataBox;
        private Label hint;
        private bool editing;

        public ValueEditForm(bool editing, string name, string type, string data)
        {
            this.editing = editing;
            ValueName = name == null ? "" : name;
            ValueType = string.IsNullOrEmpty(type) ? "REG_SZ" : type;
            ValueData = data == null ? "" : data;

            Text = editing ? "修改注册表值" : "新建注册表值";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Fusion.Pal.Card;
            Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size(560, 394);
            KeyPreview = true;

            Label capName = MakeLabel("名称", 22, 18);
            Controls.Add(capName);
            nameBox = new TextBox();
            nameBox.SetBounds(22, 40, 516, 26);
            nameBox.Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            nameBox.BackColor = Color.White;
            nameBox.ForeColor = Fusion.Pal.Text;
            nameBox.BorderStyle = BorderStyle.FixedSingle;
            nameBox.Text = ValueName;
            nameBox.ReadOnly = editing;   // 修改时不允许改名（改名等于新建一个值）
            Controls.Add(nameBox);

            Label capType = MakeLabel("类型", 22, 78);
            Controls.Add(capType);
            typeBox = new ComboBox();
            typeBox.SetBounds(22, 100, 516, 26);
            typeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            typeBox.FlatStyle = FlatStyle.Flat;
            typeBox.Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            typeBox.BackColor = Color.White;
            typeBox.ForeColor = Fusion.Pal.Text;
            typeBox.Items.AddRange(new object[] {
                "REG_SZ", "REG_EXPAND_SZ", "REG_MULTI_SZ", "REG_DWORD", "REG_QWORD", "REG_BINARY" });
            int ti = typeBox.Items.IndexOf(ValueType);
            typeBox.SelectedIndex = ti < 0 ? 0 : ti;
            typeBox.SelectedIndexChanged += delegate { UpdateHint(); };
            Controls.Add(typeBox);

            Label capData = MakeLabel("数据", 22, 138);
            Controls.Add(capData);
            dataBox = new TextBox();
            dataBox.SetBounds(22, 160, 516, 132);
            dataBox.Multiline = true;
            dataBox.AcceptsReturn = true;
            dataBox.ScrollBars = ScrollBars.Vertical;
            dataBox.WordWrap = true;
            dataBox.Font = new Font("Consolas", 9F, FontStyle.Regular);
            dataBox.BackColor = Color.White;
            dataBox.ForeColor = Fusion.Pal.Text;
            dataBox.BorderStyle = BorderStyle.FixedSingle;
            dataBox.Text = ValueData;
            Controls.Add(dataBox);

            hint = new Label();
            hint.SetBounds(22, 298, 516, 36);
            hint.AutoSize = false;
            hint.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            hint.ForeColor = Fusion.Pal.Sub;
            hint.BackColor = Color.Transparent;
            Controls.Add(hint);

            Button ok = MakeButton("确定", true);
            ok.SetBounds(352, 344, 88, 32);
            ok.Click += delegate { OnOk(); };
            Controls.Add(ok);

            Button cancel = MakeButton("取消", false);
            cancel.SetBounds(450, 344, 88, 32);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
            UpdateHint();
            ActiveControl = editing ? (Control)dataBox : nameBox;
        }

        private Label MakeLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Font = Fusion.Pal.FontUI(9F, FontStyle.Bold);
            l.ForeColor = Fusion.Pal.Text;
            l.BackColor = Color.Transparent;
            l.Location = new Point(x, y);
            return l;
        }

        private Button MakeButton(string text, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            if (primary)
            {
                b.BackColor = Fusion.Pal.Primary;
                b.ForeColor = Color.White;
                b.FlatAppearance.BorderSize = 0;
            }
            else
            {
                b.BackColor = Color.White;
                b.ForeColor = Fusion.Pal.Text;
                b.FlatAppearance.BorderColor = Fusion.Pal.Line;
                b.FlatAppearance.BorderSize = 1;
            }
            return b;
        }

        // 各类型的数据格式提示
        private void UpdateHint()
        {
            string t = typeBox.SelectedItem == null ? "REG_SZ" : typeBox.SelectedItem.ToString();
            if (t == "REG_DWORD") hint.Text = "支持十进制或 0x 开头的十六进制（32 位），例如 1 或 0x00000001";
            else if (t == "REG_QWORD") hint.Text = "支持十进制或 0x 开头的十六进制（64 位），例如 100 或 0x64";
            else if (t == "REG_BINARY") hint.Text = "十六进制字节，可空格分隔：01 0A FF 或 010AFF；长数据会自动截断显示";
            else if (t == "REG_MULTI_SZ") hint.Text = "多字符串：每行一个条目，写入时逐行保存";
            else if (t == "REG_EXPAND_SZ") hint.Text = "可展开字符串：支持 %SystemRoot% 这类环境变量";
            else hint.Text = "普通字符串；名称为空表示写入该键的「(默认)」值";
        }

        private void OnOk()
        {
            string nm = nameBox.Text;
            if (nm != null) nm = nm.Trim();
            string tp = typeBox.SelectedItem == null ? "REG_SZ" : typeBox.SelectedItem.ToString();
            string dt = dataBox.Text == null ? "" : dataBox.Text;

            if (!editing && nm.Length == 0)
            {
                // 空名称 = 写入默认值，这里做一次明确提示，避免误操作
                if (Fusion.Dlg.Show(this, "名称留空将写入该键的「(默认)」值，确定继续吗？", "确认写入默认值",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
            }

            string err;
            if (!Rg.ValidateData(tp, dt, out err))
            {
                hint.ForeColor = Fusion.Pal.Danger;
                hint.Text = err;
                dataBox.Focus();
                return;
            }

            ValueName = nm;
            ValueType = tp;
            ValueData = dt;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
