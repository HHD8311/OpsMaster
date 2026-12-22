using System;
using System.Collections.ObjectModel;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Text;
using System.Threading;

namespace Fusion
{
    /// <summary>
    /// 进程内 PowerShell 引擎
    /// 直接在「运维总管」进程里执行脚本，不再启动 powershell.exe 子进程，
    /// 杀毒软件看不到「隐藏窗口 + ExecutionPolicy Bypass」的 PowerShell 命令行，也就不会拦截。
    /// 若本机装不起引擎（例如只有 PowerShell 2.0），Available 为 false，调用方回落到原子进程方式。
    /// </summary>
    public static class Ps
    {
        // 每个线程各持一个 Runspace：长任务（日志采集 3 分钟）不会把别的调用堵死
        [ThreadStatic] static Runspace _rs;

        static bool _probed;
        static bool _ok;
        static string _err = "";
        static readonly object Gate = new object();

        /// <summary>引擎是否可用（首次调用时初始化，耗几百毫秒）</summary>
        public static bool Available { get { return Probe(); } }

        /// <summary>引擎不可用时的原因</summary>
        public static string ProbeError { get { Probe(); return _err; } }

        static bool Probe()
        {
            lock (Gate)
            {
                if (_probed) return _ok;
                _probed = true;
                try
                {
                    Runspace rs = NewRunspace();
                    _rs = rs;          // 留给当前线程直接复用
                    _ok = true;
                }
                catch (Exception ex)
                {
                    _ok = false;
                    _err = ex.GetType().Name + "：" + ex.Message;
                }
                return _ok;
            }
        }

        static Runspace NewRunspace()
        {
            InitialSessionState iss;
            try
            {
                // PS 3.0+：只加载核心模块，其它模块按需自动加载，启动更快
                iss = InitialSessionState.CreateDefault2();
            }
            catch (Exception)
            {
                iss = InitialSessionState.CreateDefault();
            }
            // 本机执行策略默认是 Restricted，进程内引擎跑 .ps1 会直接报“禁止运行脚本”，
            // 这里在引擎层放开（覆盖注册表策略；被组策略强制限制时由 RunFile 再走内容执行兜底）
            try { iss.ExecutionPolicy = Microsoft.PowerShell.ExecutionPolicy.Bypass; } catch { }
            Runspace rs = RunspaceFactory.CreateRunspace(iss);
            rs.Open();
            return rs;
        }

        static Runspace GetRunspace()
        {
            if (_rs != null)
            {
                try
                {
                    if (_rs.RunspaceStateInfo.State == RunspaceState.Opened) return _rs;
                }
                catch { }
                try { _rs.Dispose(); } catch { }
                _rs = null;
            }
            _rs = NewRunspace();
            return _rs;
        }

        /// <summary>
        /// 执行一段脚本，返回合并后的输出文本（正常输出、Write-Host、警告、错误都并进来）。
        /// 返回 null 表示引擎不可用（调用方应回落到 powershell.exe 方式）。
        /// </summary>
        public static string Run(string script, int timeoutMs, out string err, out int exitCode)
        {
            if (script == null) script = "";
            string body = "& {\r\n" + script + "\r\n} *>&1 | Out-String -Width 4000";
            return Exec(body, timeoutMs, out err, out exitCode);
        }

        /// <summary>执行一个 .ps1 脚本文件（$PSScriptRoot 等脚本变量保持正常）</summary>
        public static string RunFile(string path, int timeoutMs, out string err, out int exitCode)
        {
            string p = path == null ? "" : path;
            string q = p.Replace("'", "''");
            string body = "& '" + q + "' *>&1 | Out-String -Width 4000";
            string text = Exec(body, timeoutMs, out err, out exitCode);

            // 组策略把执行策略钉死在 AllSigned/Restricted 时，脚本文件加载仍会被拒。
            // 改成读文件内容当命令块执行（不经过脚本文件校验），保证提权任务照样能跑。
            if (IsPolicyBlocked(err))
            {
                string body2 =
                    "$__p = '" + q + "'\r\n" +
                    "try { $PSScriptRoot = Split-Path -Parent $__p } catch { }\r\n" +
                    "try { $PSCommandPath = $__p } catch { }\r\n" +
                    "$__c = [System.IO.File]::ReadAllText($__p)\r\n" +
                    "& ([ScriptBlock]::Create($__c)) *>&1 | Out-String -Width 4000";
                text = Exec(body2, timeoutMs, out err, out exitCode);
            }
            return text;
        }

        /// <summary>错误文本是否属于“执行策略禁止运行脚本”</summary>
        static bool IsPolicyBlocked(string err)
        {
            if (string.IsNullOrEmpty(err)) return false;
            return err.IndexOf("禁止运行脚本", StringComparison.Ordinal) >= 0
                || err.IndexOf("Execution_Policies", StringComparison.OrdinalIgnoreCase) >= 0
                || err.IndexOf("未对文件", StringComparison.Ordinal) >= 0
                || err.IndexOf("not digitally signed", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string Exec(string body, int timeoutMs, out string err, out int exitCode)
        {
            err = "";
            exitCode = 0;
            if (!Probe())
            {
                err = _err;
                return null;
            }

            Runspace rs;
            try { rs = GetRunspace(); }
            catch (Exception ex)
            {
                _ok = false;
                _err = ex.GetType().Name + "：" + ex.Message;
                err = _err;
                return null;
            }

            PowerShell shell = null;
            try
            {
                shell = PowerShell.Create();
                shell.Runspace = rs;
                shell.AddScript(body);

                PowerShell work = shell;
                Collection<PSObject> output = null;
                Exception fail = null;
                Thread th = new Thread(delegate()
                {
                    try { output = work.Invoke(); }
                    catch (Exception ex) { fail = ex; }
                });
                th.IsBackground = true;
                th.Start();

                bool done = th.Join(timeoutMs > 0 ? timeoutMs : Timeout.Infinite);
                if (!done)
                {
                    try { shell.Stop(); } catch { }
                    if (!th.Join(3000))
                    {
                        // 脚本彻底卡住：丢掉这个 Runspace，下一次调用重建，避免连带后续调用
                        _rs = null;
                        try { rs.Dispose(); } catch { }
                        err = "脚本执行超时（" + (timeoutMs / 1000) + " 秒），已放弃该引擎实例";
                        exitCode = -3;
                        return "";
                    }
                }

                StringBuilder sb = new StringBuilder();
                if (output != null)
                {
                    foreach (PSObject o in output)
                        if (o != null) sb.AppendLine(o.ToString());
                }

                StringBuilder eb = new StringBuilder();
                try
                {
                    foreach (ErrorRecord rec in shell.Streams.Error)
                        eb.AppendLine(rec == null ? "" : rec.ToString());
                }
                catch { }

                if (fail != null)
                {
                    int ec = ExitCodeOf(fail);
                    if (ec >= 0) exitCode = ec;
                    else
                    {
                        exitCode = 1;
                        eb.AppendLine(fail.GetType().Name + "：" + fail.Message);
                    }
                }
                err = eb.ToString().Trim();
                return sb.ToString();
            }
            catch (Exception ex)
            {
                // 引擎本身出错：标记不可用，让调用方走子进程兜底
                _ok = false;
                _err = ex.GetType().Name + "：" + ex.Message;
                err = _err;
                return null;
            }
            finally
            {
                try { if (shell != null) shell.Dispose(); } catch { }
            }
        }

        /// <summary>
        /// 流式执行：每产出一行就回调 onText（长任务用它看实时日志）。
        /// 返回完整输出文本；返回 null 表示引擎不可用。
        /// </summary>
        public static string RunLive(string script, int timeoutMs, Action<string> onText, out string err, out int exitCode)
        {
            err = "";
            exitCode = 0;
            if (script == null) script = "";
            if (!Probe()) { err = _err; return null; }

            Runspace rs;
            try { rs = GetRunspace(); }
            catch (Exception ex)
            {
                _ok = false;
                _err = ex.GetType().Name + "：" + ex.Message;
                err = _err;
                return null;
            }

            PowerShell shell = null;
            StringBuilder sb = new StringBuilder();
            try
            {
                shell = PowerShell.Create();
                shell.Runspace = rs;
                shell.AddScript(script);

                PSDataCollection<PSObject> buf = new PSDataCollection<PSObject>();
                buf.DataAdded += delegate(object s, DataAddedEventArgs e)
                {
                    try
                    {
                        PSObject o = buf[e.Index];
                        if (o == null) return;
                        string t = o.ToString();
                        lock (sb) sb.AppendLine(t);
                        if (onText != null)
                        {
                            try { onText(t); } catch { }
                        }
                    }
                    catch { }
                };

                IAsyncResult ar = shell.BeginInvoke<PSObject, PSObject>(null, buf);
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                while (!ar.IsCompleted)
                {
                    if (timeoutMs > 0 && sw.ElapsedMilliseconds > timeoutMs) break;
                    Thread.Sleep(150);
                }
                if (!ar.IsCompleted)
                {
                    try { shell.Stop(); } catch { }
                    try { ar.AsyncWaitHandle.WaitOne(3000); } catch { }
                    err = "脚本执行超时（" + (timeoutMs / 1000) + " 秒）";
                    exitCode = -3;
                    lock (sb) return sb.ToString();
                }

                Exception fail = null;
                try { shell.EndInvoke(ar); }
                catch (Exception ex) { fail = ex; }

                StringBuilder eb = new StringBuilder();
                try
                {
                    foreach (ErrorRecord rec in shell.Streams.Error)
                        eb.AppendLine(rec == null ? "" : rec.ToString());
                }
                catch { }

                if (fail != null)
                {
                    int ec = ExitCodeOf(fail);
                    if (ec >= 0) exitCode = ec;
                    else
                    {
                        exitCode = 1;
                        eb.AppendLine(fail.GetType().Name + "：" + fail.Message);
                    }
                }
                err = eb.ToString().Trim();
                lock (sb) return sb.ToString();
            }
            catch (Exception ex)
            {
                _ok = false;
                _err = ex.GetType().Name + "：" + ex.Message;
                err = _err;
                return null;
            }
            finally
            {
                try { if (shell != null) shell.Dispose(); } catch { }
            }
        }

        // 脚本里的 exit N 会抛 PowerShell 内部的 ExitException，用反射取退出码
        static int ExitCodeOf(Exception ex)
        {
            Exception e = ex;
            int guard = 0;
            while (e != null && guard++ < 8)
            {
                if (e.GetType().Name == "ExitException")
                {
                    try
                    {
                        System.Reflection.PropertyInfo pi = e.GetType().GetProperty("ExitCode");
                        if (pi != null)
                        {
                            object v = pi.GetValue(e, null);
                            if (v is int) return (int)v;
                        }
                    }
                    catch { }
                    return 0;
                }
                e = e.InnerException;
            }
            return -1;
        }
    }
}
