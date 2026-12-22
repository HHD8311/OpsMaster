using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace WinSysRepair
{
    public enum LogLevel
    {
        Info,
        Ok,
        Warn,
        Error,
        Cmd,
        Output
    }

    public static class AppInfo
    {
        public const string Version = "1.0.0";
        public const string Title = "系统修复";
        public const string SubTitle = "SysRepair   ·   深度扫描并修复系统文件、组件存储、服务、网络与更新组件";
        public const string Author = "本地离线工具 · 全部修复调用 Windows 原生机制（SFC / DISM / netsh / chkdsk / WMI）";
    }

    public static class Paths
    {
        private static string _dataDir;
        private static readonly object _dataLock = new object();

        public static string ProgramDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory; }
        }

        /// <summary>数据目录：优先 %LocalAppData%，不可写时回退到临时目录</summary>
        public static string DataDir
        {
            get
            {
                lock (_dataLock)
                {
                    if (_dataDir != null) return _dataDir;
                    string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinSystemRepair");
                    if (EnsureWritable(d))
                    {
                        _dataDir = d;
                        return _dataDir;
                    }
                    string t = Path.Combine(Path.GetTempPath(), "WinSystemRepair");
                    try { Directory.CreateDirectory(t); } catch { }
                    _dataDir = t;
                    return _dataDir;
                }
            }
        }

        private static bool EnsureWritable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".write_probe");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        public static string LogDir
        {
            get
            {
                string d = Path.Combine(DataDir, "logs");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        public static string DesktopDir
        {
            get
            {
                string d = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrEmpty(d)) d = DataDir;
                return d;
            }
        }

        public static string SystemDrive
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("SystemDrive");
                if (string.IsNullOrEmpty(d)) d = "C:";
                return d;
            }
        }

        public static string WindowsDir
        {
            get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); }
        }

        public static string Timestamp()
        {
            return DateTime.Now.ToString("yyyyMMdd_HHmmss");
        }
    }

    public class TaskResult
    {
        public string Group;
        public string Name;
        public string Detail;
        public DateTime StartTime;
        public TimeSpan Duration;
        public int ExitCode;
        public string Status;          // 成功 / 失败 / 跳过 / 已取消
        public bool NeedReboot;
        public StringBuilder Body = new StringBuilder();

        public TaskResult()
        {
            Status = "未执行";
        }
    }

    /// <summary>修复上下文：日志、取消、进程控制</summary>
    public class RepairContext
    {
        private readonly object _lock = new object();
        private Process _current;

        public volatile bool CancelRequested;
        public Action<string, LogLevel> Sink;
        public StringBuilder RawLog = new StringBuilder();
        public string LogFile;
        public List<TaskResult> Results = new List<TaskResult>();
        public DateTime StartTime = DateTime.Now;
        public TaskResult Current;

        public RepairContext()
        {
            try
            {
                LogFile = Path.Combine(Paths.LogDir, "repair_" + Paths.Timestamp() + ".log");
            }
            catch { }
        }

        public void Emit(string msg, LogLevel level)
        {
            string line = msg;
            if (Current != null && level == LogLevel.Output)
            {
                try { Current.Body.AppendLine(msg); } catch { }
            }
            lock (_lock)
            {
                try { RawLog.AppendLine(line); } catch { }
            }
            WriteFileLine(line);
            Action<string, LogLevel> s = Sink;
            if (s != null)
            {
                try { s(line, level); } catch { }
            }
        }

        public void Log(string msg)
        {
            Emit(msg, LogLevel.Info);
        }

        public void Ok(string msg)
        {
            Emit(msg, LogLevel.Ok);
        }

        public void Warn(string msg)
        {
            Emit(msg, LogLevel.Warn);
        }

        public void Error(string msg)
        {
            Emit(msg, LogLevel.Error);
        }

        private void WriteFileLine(string line)
        {
            if (string.IsNullOrEmpty(LogFile)) return;
            try
            {
                File.AppendAllText(LogFile, line + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        public void SetCurrent(Process p)
        {
            lock (_lock) { _current = p; }
        }

        /// <summary>终止当前正在运行的外部命令（含子进程树）</summary>
        public void AbortCurrent()
        {
            CancelRequested = true;
            Process p = null;
            lock (_lock) { p = _current; }
            if (p != null)
            {
                Proc.KillTree(p);
            }
        }

        /// <summary>保存完整日志文本到 logs 目录</summary>
        public string SaveFullLog()
        {
            try
            {
                string path = Path.Combine(Paths.LogDir, "full_" + Paths.Timestamp() + ".txt");
                lock (_lock) { File.WriteAllText(path, RawLog.ToString(), new UTF8Encoding(true)); }
                return path;
            }
            catch { return null; }
        }
    }

    public static class Proc
    {
        public static Encoding ConsoleEncoding
        {
            get
            {
                try { return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
                catch { return Encoding.Default; }
            }
        }

        public static void KillTree(Process p)
        {
            try
            {
                if (p == null || p.HasExited) return;
                ProcessStartInfo psi = new ProcessStartInfo("taskkill.exe", "/PID " + p.Id + " /T /F");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process k = Process.Start(psi))
                {
                    try { k.WaitForExit(5000); } catch { }
                }
            }
            catch { }
            try { if (p != null && !p.HasExited) p.Kill(); } catch { }
        }

        /// <summary>通过 cmd.exe 执行一条命令行，实时回显输出。返回进程退出码。</summary>
        public static int RunCmd(RepairContext ctx, string commandLine, int timeoutMs)
        {
            return RunProcess(ctx, "cmd.exe", "/c " + commandLine, timeoutMs);
        }

        /// <summary>直接执行可执行文件。返回进程退出码。</summary>
        public static int RunExe(RepairContext ctx, string fileName, string arguments, int timeoutMs)
        {
            return RunProcess(ctx, fileName, arguments, timeoutMs);
        }

        private static int RunProcess(RepairContext ctx, string fileName, string arguments, int timeoutMs)
        {
            ctx.Emit("> " + fileName + " " + arguments, LogLevel.Cmd);

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = fileName;
            psi.Arguments = arguments;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = ConsoleEncoding;
            psi.StandardErrorEncoding = ConsoleEncoding;
            psi.WorkingDirectory = Environment.SystemDirectory;

            int exitCode = -1;
            Process p = new Process();
            p.StartInfo = psi;

            DataReceivedEventHandler handler = delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                string t = e.Data.TrimEnd();
                if (t.Length == 0) return;
                ctx.Emit("  " + t, LogLevel.Output);
            };
            p.OutputDataReceived += handler;
            p.ErrorDataReceived += handler;

            try
            {
                p.Start();
            }
            catch (Exception ex)
            {
                ctx.Emit("  无法启动命令: " + ex.Message, LogLevel.Error);
                try { p.Dispose(); } catch { }
                return -2;
            }

            ctx.SetCurrent(p);
            try
            {
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                if (timeoutMs > 0)
                {
                    if (!p.WaitForExit(timeoutMs))
                    {
                        ctx.Emit("  命令超时（" + (timeoutMs / 60000) + " 分钟），已终止", LogLevel.Warn);
                        KillTree(p);
                        try { p.WaitForExit(5000); } catch { }
                        timeoutMs = -3;
                    }
                }
                if (timeoutMs >= 0)
                {
                    p.WaitForExit();
                    try { exitCode = p.ExitCode; } catch { exitCode = -1; }
                }
                else
                {
                    exitCode = -3;
                }
            }
            catch (Exception ex)
            {
                ctx.Emit("  命令执行异常: " + ex.Message, LogLevel.Error);
                exitCode = -4;
            }
            finally
            {
                ctx.SetCurrent(null);
                try { p.Close(); p.Dispose(); } catch { }
            }

            if (ctx.CancelRequested) ctx.Emit("  已按用户要求终止", LogLevel.Warn);
            return ctx.CancelRequested ? -99 : exitCode;
        }

        /// <summary>执行 PowerShell 语句（不带窗口），返回退出码</summary>
        public static int RunPowerShell(RepairContext ctx, string script, int timeoutMs)
        {
            // 优先进程内执行：不启动 powershell.exe，避免被杀毒软件按隐藏窗口拦截
            string psErr;
            int psCode;
            string psOut = Fusion.Ps.RunLive(script, timeoutMs, delegate(string line)
            {
                string t = (line == null ? "" : line).TrimEnd();
                if (t.Length > 0) ctx.Emit("  " + t, LogLevel.Output);
            }, out psErr, out psCode);
            if (psOut != null)
            {
                if (!string.IsNullOrEmpty(psErr)) ctx.Emit("  " + psErr, LogLevel.Error);
                if (ctx.CancelRequested) ctx.Emit("  已按用户要求终止", LogLevel.Warn);
                return ctx.CancelRequested ? -99 : psCode;
            }

            string tmp = Path.Combine(Path.GetTempPath(), "wsr_" + Guid.NewGuid().ToString("N") + ".ps1");
            try
            {
                File.WriteAllText(tmp, script, new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                ctx.Error("  无法创建临时脚本: " + ex.Message);
                return -2;
            }
            try
            {
                return RunProcess(ctx, "powershell.exe",
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + tmp + "\"", timeoutMs);
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }

        /// <summary>只读取命令输出，不写入日志（用于内部判断）</summary>
        public static string Capture(string fileName, string arguments, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = ConsoleEncoding;
                psi.StandardErrorEncoding = ConsoleEncoding;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string er = p.StandardError.ReadToEnd();
                    if (timeoutMs > 0)
                    {
                        if (!p.WaitForExit(timeoutMs)) { KillTree(p); return o + er; }
                    }
                    p.WaitForExit();
                    return o + er;
                }
            }
            catch { return string.Empty; }
        }

        /// <summary>执行命令并收集合并输出与退出码（隐藏窗口，等待进程退出）</summary>
        public static string CaptureEx(string fileName, string arguments, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = fileName;
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = ConsoleEncoding;
                psi.StandardErrorEncoding = ConsoleEncoding;
                using (Process p = new Process())
                {
                    p.StartInfo = psi;
                    try { p.Start(); }
                    catch { return string.Empty; }

                    string o = p.StandardOutput.ReadToEnd();
                    string er = p.StandardError.ReadToEnd();
                    if (timeoutMs > 0 && !p.WaitForExit(timeoutMs))
                    {
                        KillTree(p);
                        exitCode = -3;
                        return o + er;
                    }
                    p.WaitForExit();
                    try { exitCode = p.ExitCode; } catch { exitCode = -1; }
                    return o + er;
                }
            }
            catch { return string.Empty; }
        }

        /// <summary>执行一条 PowerShell 语句（-Command，无窗口，等待退出），返回合并输出与退出码</summary>
        public static string RunPowerShellCommand(string script, int timeoutMs, out int exitCode)
        {
            // 优先进程内执行：不启动 powershell.exe，避免被杀毒软件拦截
            string psErr;
            int psCode;
            string psOut = Fusion.Ps.Run(script, timeoutMs, out psErr, out psCode);
            if (psOut != null)
            {
                exitCode = psCode;
                return psOut + (string.IsNullOrEmpty(psErr) ? "" : psErr);
            }
            return CaptureEx("powershell.exe",
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + script + "\"",
                timeoutMs, out exitCode);
        }
    }

    /// <summary>Windows 安全中心（Defender）排除项：把本程序目录与程序文件加入扫描排除</summary>
    public static class DefenderExclusion
    {
        /// <summary>本程序 exe 完整路径；取不到时回退为程序目录 + 默认文件名</summary>
        public static string ExePath()
        {
            try
            {
                string p = Process.GetCurrentProcess().MainModule.FileName;
                if (!string.IsNullOrEmpty(p)) return p;
            }
            catch { }
            return Path.Combine(Paths.ProgramDir, AppDomain.CurrentDomain.FriendlyName);
        }

        /// <summary>本程序所在目录（不带结尾反斜杠）</summary>
        public static string ExeDir()
        {
            try
            {
                string d = Path.GetDirectoryName(ExePath());
                if (!string.IsNullOrEmpty(d)) return d.TrimEnd('\\');
            }
            catch { }
            return Paths.ProgramDir.TrimEnd('\\');
        }

        public static string ProcessName(string exePath)
        {
            try
            {
                string n = Path.GetFileName(exePath);
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch { }
            return AppDomain.CurrentDomain.FriendlyName;
        }

        /// <summary>生成 Add-MpPreference 脚本：成功输出 OK-PATH / OK-PROC，失败输出 ERR-XXX: 原因</summary>
        public static string Script(string dir, string procName)
        {
            return "try { Add-MpPreference -ExclusionPath '" + PsSingle(dir) +
                   "' -ErrorAction Stop; Write-Output 'OK-PATH' } catch { Write-Output ('ERR-PATH: ' + $_.Exception.Message) }; " +
                   "try { Add-MpPreference -ExclusionProcess '" + PsSingle(procName) +
                   "' -ErrorAction Stop; Write-Output 'OK-PROC' } catch { Write-Output ('ERR-PROC: ' + $_.Exception.Message) }";
        }

        /// <summary>PowerShell 单引号字符串转义</summary>
        private static string PsSingle(string s)
        {
            if (s == null) return string.Empty;
            return s.Replace("'", "''");
        }
    }

    public static class SysInfo
    {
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

        public static string OSName()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        object o = k.GetValue("ProductName");
                        object b = k.GetValue("CurrentBuild");
                        object u = k.GetValue("UBR");
                        object dv = k.GetValue("DisplayVersion");
                        string name = o == null ? "Windows" : o.ToString();
                        string build = b == null ? "" : b.ToString();
                        if (u != null) build = build + "." + u.ToString();
                        string disp = dv == null ? "" : dv.ToString();
                        string s = name;
                        if (disp.Length > 0) s = s + " " + disp;
                        if (build.Length > 0) s = s + " (Build " + build + ")";
                        return s;
                    }
                }
            }
            catch { }
            return Environment.OSVersion.VersionString;
        }

        public static bool IsWin81OrLater()
        {
            try { return Environment.OSVersion.Version.Major > 6 || (Environment.OSVersion.Version.Major == 6 && Environment.OSVersion.Version.Minor >= 3); }
            catch { return true; }
        }

        public static string FreeSpaceText()
        {
            try
            {
                DriveInfo d = new DriveInfo(Paths.SystemDrive);
                return FormatSize(d.AvailableFreeSpace) + " 可用 / " + FormatSize(d.TotalSize);
            }
            catch { return "未知"; }
        }

        public static string FormatSize(long bytes)
        {
            string[] u = new string[] { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v = v / 1024; i++; }
            return v.ToString("0.##") + " " + u[i];
        }

        public static string Uptime()
        {
            try
            {
                TimeSpan t = TimeSpan.FromMilliseconds(Environment.TickCount);
                return ((int)t.TotalDays) + " 天 " + t.Hours + " 小时 " + t.Minutes + " 分";
            }
            catch { return "未知"; }
        }
    }
}
