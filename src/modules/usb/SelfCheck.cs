using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Text;
using System.Windows.Forms;

namespace UsbPortMonitor
{
    // 运行环境自检（命令行 --selfcheck）：
    // 在不同 Windows 版本（8 / 8.1 / 10 / 11）上快速确认程序依赖的接口、字体与窗口组件是否可用，
    // 结果写入程序目录下的「自检报告_<计算机名>.txt」，并弹窗给出汇总。
    internal static class SelfCheck
    {
        public static void Run()
        {
            StringBuilder sb = new StringBuilder();
            int pass = 0, warn = 0, fail = 0;

            sb.AppendLine("USB 值守（USBSentry）运行环境自检报告");
            sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("主机：" + Environment.MachineName + "    用户：" + Environment.UserName);
            sb.AppendLine("程序：" + Application.ExecutablePath);
            sb.AppendLine();

            // 1. 操作系统 / 运行库 / 权限
            int rel = AppEnv.DotNetRelease();
            sb.AppendLine("[信息] 操作系统：" + AppEnv.OsCaption());
            sb.AppendLine("[信息] 运行库：.NET Framework " + AppEnv.DotNetVersion() +
                          (rel > 0 ? "（Release " + rel + "）" : "") + " · " + (IntPtr.Size == 8 ? "64 位进程" : "32 位进程"));
            sb.AppendLine("[信息] 当前权限：" + (AppEnv.IsAdmin() ? "管理员" : "普通用户（移除被占用的设备时会弹 UAC 提权）"));
            if (rel == 0 || rel >= 378389) { pass++; sb.AppendLine("[通过] 运行库版本满足要求（.NET Framework 4.5 及以上）"); }
            else { warn++; sb.AppendLine("[注意] .NET Framework 低于 4.5，个别功能可能受限，建议升级到 4.8"); }

            // 2. 界面字体
            try
            {
                using (Font f = new Font("Microsoft YaHei UI", 9f))
                {
                    if (string.Equals(f.Name, "Microsoft YaHei UI", StringComparison.OrdinalIgnoreCase))
                    { pass++; sb.AppendLine("[通过] 界面字体：Microsoft YaHei UI（系统自带）"); }
                    else
                    { warn++; sb.AppendLine("[注意] 界面字体：系统缺少 Microsoft YaHei UI，实际使用 " + f.Name); }
                }
            }
            catch (Exception ex)
            {
                warn++;
                sb.AppendLine("[注意] 界面字体：Microsoft YaHei UI 不可用（" + ex.Message + "）");
            }

            // 3. 各类窗口 / 弹窗创建
            try
            {
                using (UiMessageForm f = new UiMessageForm("自检", "界面组件自检",
                    "用于验证弹窗、字体与按钮能否在本系统正常创建。", UiDialogKind.Info, true, "确定", "取消", 460)) { }

                UsbDevice dummy = new UsbDevice();
                dummy.Name = "自检虚拟设备";
                dummy.InstanceId = @"USB\VID_0000&PID_0000\SELFCHECK";
                dummy.Vid = "0000";
                dummy.Pid = "0000";
                dummy.Serial = "000000";

                using (WhitelistDialog w = new WhitelistDialog(dummy)) { }

                List<OccupantInfo> occ = new List<OccupantInfo>();
                OccupantInfo o = new OccupantInfo();
                o.Pid = 0;
                o.Name = "示例进程";
                o.ExePath = @"C:\Windows\System32\notepad.exe";
                o.Path = @"E:\文档\示例.docx";
                occ.Add(o);
                using (OccupantForm of = new OccupantForm(dummy, "无法移除：（STORAGE\\Volume\\自检）设备正在被占用。", occ)) { }

                using (CertDiagForm cf = new CertDiagForm()) { }

                pass++;
                sb.AppendLine("[通过] 窗口组件：统一风格弹窗、加入白名单、占用进程、证书诊断窗口均可正常创建");
            }
            catch (Exception ex)
            {
                fail++;
                sb.AppendLine("[失败] 窗口组件创建异常：" + ex.GetType().Name + "：" + ex.Message);
            }

            // 4. USB 设备枚举（SetupAPI）
            Dictionary<string, UsbDevice> devs = null;
            try
            {
                devs = MainForm.ScanDevices();
                pass++;
                sb.AppendLine("[通过] USB 设备枚举（SetupAPI）：共 " + devs.Count + " 个设备");
                int shown = 0;
                foreach (UsbDevice d in devs.Values)
                {
                    if (shown >= 3) break;
                    sb.AppendLine("        示例：" + d.Name + "  VID_" + d.Vid + "/PID_" + d.Pid +
                                  (string.IsNullOrEmpty(d.Location) ? "" : "  端口 " + d.Location) +
                                  (string.IsNullOrEmpty(d.ClassName) ? "" : "  类别 " + d.ClassName));
                    shown++;
                }
            }
            catch (Exception ex)
            {
                fail++;
                sb.AppendLine("[失败] 设备枚举异常：" + ex.GetType().Name + "：" + ex.Message);
            }

            // 5. WMI 查询（PNPClass 属性用于读取设备类别）
            bool wmiOk = false;
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                    "SELECT PNPClass, Name, Status, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB%'"))
                using (ManagementObjectCollection col = s.Get())
                {
                    int n = 0;
                    bool hasClass = false;
                    foreach (ManagementBaseObject mo in col)
                    {
                        using (ManagementObject m = (ManagementObject)mo)
                        {
                            n++;
                            string cls = m["PNPClass"] == null ? "" : Convert.ToString(m["PNPClass"]).Trim();
                            if (cls.Length > 0) hasClass = true;
                        }
                        if (n >= 30) break;
                    }
                    wmiOk = true;
                    if (hasClass)
                    {
                        pass++;
                        sb.AppendLine("[通过] WMI 查询：Win32_PnPEntity 正常（含 PNPClass 属性）");
                    }
                    else
                    {
                        warn++;
                        sb.AppendLine("[注意] WMI 查询：Win32_PnPEntity 正常，但 PNPClass 属性为空或不存在（设备类别列可能显示为空）");
                    }
                }
            }
            catch (Exception ex)
            {
                fail++;
                sb.AppendLine("[失败] WMI 查询异常：" + ex.GetType().Name + "：" + ex.Message);
            }

            // 6. WMI 事件订阅（实时插拔捕捉）
            if (wmiOk)
            {
                try
                {
                    WqlEventQuery q = new WqlEventQuery(
                        "SELECT * FROM __InstanceCreationEvent WITHIN 30 WHERE TargetInstance ISA 'Win32_PnPEntity'");
                    using (ManagementEventWatcher w = new ManagementEventWatcher(q))
                    {
                        w.Start();
                        w.Stop();
                    }
                    pass++;
                    sb.AppendLine("[通过] WMI 事件订阅（实时插拔捕捉）：可正常启动");
                }
                catch (Exception ex)
                {
                    warn++;
                    sb.AppendLine("[注意] WMI 事件订阅失败（插拔仍可由 1 秒快照差分识别）：" + ex.Message);
                }
            }

            // 7. 设备管理接口（cfgmgr32）与速率 / 取电查询
            try
            {
                UsbDevice firstTop = null;
                UsbDevice linkDev = null;
                if (devs != null)
                {
                    foreach (UsbDevice d in devs.Values)
                    {
                        if (d.InstanceId.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (d.InstanceId.IndexOf("&COL", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (firstTop == null) firstTop = d;
                        // 优先挑一个带 VID/PID 且有端口位置的真实外设（集线器/根集线器取不到速率与取电）
                        if (linkDev == null && !string.IsNullOrEmpty(d.Vid) && !string.IsNullOrEmpty(d.Pid) && !string.IsNullOrEmpty(d.Location))
                            linkDev = d;
                    }
                }
                if (linkDev == null) linkDev = firstTop;
                if (firstTop != null)
                {
                    string top = UsbEject.TopInstanceId(firstTop.InstanceId);
                    if (!string.IsNullOrEmpty(top)) { pass++; sb.AppendLine("[通过] 设备管理接口（cfgmgr32）：可定位设备节点，可用于安全移除设备"); }
                    else { warn++; sb.AppendLine("[注意] 设备管理接口：无法定位首个设备节点"); }

                    UsbLinkInfo li = null;
                    try { li = UsbLinkQuery.Query(linkDev.InstanceId, linkDev.Location, linkDev.Vid, linkDev.Pid); }
                    catch { }
                    if (li != null && li.Valid) { pass++; sb.AppendLine("[通过] 速率 / 取电查询：" + linkDev.Name + " → " + li.ColumnText()); }
                    else sb.AppendLine("[信息] 速率 / 取电查询：该设备未取到（界面显示 —，不影响使用；集线器或部分设备上可能不提供该数据）");
                }
                else sb.AppendLine("[信息] 设备管理接口：当前没有可测试的 USB 顶层设备");
            }
            catch (Exception ex)
            {
                fail++;
                sb.AppendLine("[失败] 设备管理接口异常：" + ex.GetType().Name + "：" + ex.Message);
            }

            // 8. 证书诊断接口（智能卡服务 / 读卡器）
            try
            {
                string st;
                bool running;
                string state = CertDiagHelper.ServiceState(out st, out running);
                string err;
                int readers = CertDiagHelper.ProbeReaders(out err).Count;
                pass++;
                sb.AppendLine("[通过] 证书诊断接口：智能卡服务" + state + "，读卡器 " + readers + " 个" +
                              (string.IsNullOrEmpty(err) ? "" : "（" + err + "）"));
            }
            catch (Exception ex)
            {
                warn++;
                sb.AppendLine("[注意] 证书诊断接口异常：" + ex.GetType().Name + "：" + ex.Message);
            }

            // 9. 程序目录可写（配置 / 日志保存位置）
            try
            {
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                string probe = Path.Combine(dir, ".selfcheck_" + Process.GetCurrentProcess().Id + ".tmp");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                pass++;
                sb.AppendLine("[通过] 程序目录可写：" + dir);
            }
            catch (Exception ex)
            {
                fail++;
                sb.AppendLine("[失败] 程序目录不可写（配置 / 日志无法保存，建议放到 D 盘或桌面等有写权限的目录）：" + ex.Message);
            }

            // 10. 十三模块只读接口（v6.8 新增，v8.3 扩充到十二个模块，v10.0 增加重装方案）
            ModuleChecks(sb, ref pass, ref warn, ref fail);

            sb.AppendLine();
            int total = pass + warn + fail;
            double rate = total == 0 ? 0 : (pass * 100.0 / total);
            sb.AppendLine("汇总：通过 " + pass + " 项，注意 " + warn + " 项，失败 " + fail + " 项；通过率 " +
                          rate.ToString("0.0") + "%");

            string reportPath = "";
            try
            {
                string baseDir = Path.GetDirectoryName(Application.ExecutablePath);
                reportPath = Path.Combine(baseDir, "自检报告_" + Environment.MachineName + ".txt");
                try { File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(true)); }
                catch
                {
                    reportPath = Path.Combine(Path.GetTempPath(), "USB值守_自检报告_" + Environment.MachineName + ".txt");
                    File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(true));
                }
            }
            catch { }

            string summary = "通过 " + pass + " 项，注意 " + warn + " 项，失败 " + fail + " 项。\r\n" +
                             (string.IsNullOrEmpty(reportPath) ? "" : "详细报告已保存到：\r\n" + reportPath);
            if (fail == 0) UiDialog.Success(null, "运行环境自检", "自检完成：未发现阻断问题", summary);
            else UiDialog.Warn(null, "运行环境自检", "自检完成：发现 " + fail + " 项失败", summary);
        }

        // 十三模块只读接口自检：只做枚举 / 读取，不改任何系统状态
        static void ModuleChecks(StringBuilder sb, ref int pass, ref int warn, ref int fail)
        {
            sb.AppendLine();
            sb.AppendLine("── 十三模块只读接口自检 ──");

            // 1 共享管家：枚举本机共享
            try
            {
                System.Collections.Generic.List<ShareManager.ShareInfo> ss = ShareManager.ShareService.EnumShares();
                pass++;
                sb.AppendLine("[通过] 共享管家：枚举共享成功，共 " + ss.Count + " 个");
            }
            catch (Exception ex) { fail++; sb.AppendLine("[失败] 共享管家：枚举共享异常（" + ex.Message + "）"); }

            // 2 智能问答：加载知识库 + 匹配自检（只读，不写历史）
            try
            {
                int kb = SmartAssist.AssistantEngine.All().Count;
                SmartAssist.KbEntry hit = SmartAssist.AssistantEngine.MatchOnly("打印机脱机了怎么办");
                if (hit != null) { pass++; sb.AppendLine("[通过] 智能问答：知识库 " + kb + " 条，匹配自检命中「" + hit.Title + "」"); }
                else { warn++; sb.AppendLine("[注意] 智能问答：知识库 " + kb + " 条，但匹配自检未命中"); }
            }
            catch (Exception ex) { fail++; sb.AppendLine("[失败] 智能问答：引擎加载异常（" + ex.Message + "）"); }

            // 3 扫描搭档：读取本机地址（配置扫描到 PC 时要用）
            try
            {
                System.Collections.Generic.List<string> ips = ScanToPc.Provisioner.LocalIps();
                pass++;
                sb.AppendLine("[通过] 扫描搭档：读取本机地址成功，共 " + ips.Count + " 个（" +
                              (ips.Count > 0 ? ips[0] : "—") + "）");
            }
            catch (Exception ex) { fail++; sb.AppendLine("[失败] 扫描搭档：读取本机地址异常（" + ex.Message + "）"); }

            // 4 打印雷达：枚举已安装打印机
            try
            {
                int n = System.Drawing.Printing.PrinterSettings.InstalledPrinters.Count;
                pass++;
                sb.AppendLine("[通过] 打印雷达：枚举打印机成功，共 " + n + " 台");
            }
            catch (Exception ex) { fail++; sb.AppendLine("[失败] 打印雷达：枚举打印机异常（" + ex.Message + "）"); }

            // 5 网络管家：读取 hosts
            try
            {
                string hosts = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
                int lines = 0;
                if (File.Exists(hosts)) lines = File.ReadAllLines(hosts).Length;
                pass++;
                sb.AppendLine("[通过] 网络管家：读取 hosts 成功（" + hosts + "，共 " + lines + " 行）");
            }
            catch (Exception ex) { warn++; sb.AppendLine("[注意] 网络管家：读取 hosts 失败（" + ex.Message + "）"); }

            // 6 日志哨兵：读取事件日志通道
            try
            {
                int n = System.Diagnostics.EventLog.GetEventLogs().Length;
                pass++;
                sb.AppendLine("[通过] 日志哨兵：读取事件日志通道成功，共 " + n + " 个");
            }
            catch (Exception ex) { warn++; sb.AppendLine("[注意] 日志哨兵：读取事件日志失败（" + ex.Message + "）"); }

            // 7 系统修复：sfc / dism 是否可用
            try
            {
                bool sfc = File.Exists(Path.Combine(Environment.SystemDirectory, "sfc.exe"));
                bool dism = File.Exists(Path.Combine(Environment.SystemDirectory, "Dism.exe"));
                if (sfc && dism) { pass++; sb.AppendLine("[通过] 系统修复：sfc.exe 与 Dism.exe 均可用"); }
                else { warn++; sb.AppendLine("[注意] 系统修复：缺少 " + (sfc ? "" : "sfc.exe ") + (dism ? "" : "Dism.exe")); }
            }
            catch (Exception ex) { warn++; sb.AppendLine("[注意] 系统修复：检查修复组件失败（" + ex.Message + "）"); }

            // 8 驱动备份：pnputil 与驱动目录
            try
            {
                bool pnp = File.Exists(Path.Combine(Environment.SystemDirectory, "pnputil.exe"));
                string dir = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "data\\driverbackup");
                int cnt = Directory.Exists(dir) ? Directory.GetDirectories(dir).Length : 0;
                if (pnp) { pass++; sb.AppendLine("[通过] 驱动备份：pnputil 可用，已有备份 " + cnt + " 份"); }
                else { warn++; sb.AppendLine("[注意] 驱动备份：系统缺少 pnputil.exe，驱动导出可能不可用"); }
            }
            catch (Exception ex) { warn++; sb.AppendLine("[注意] 驱动备份：检查异常（" + ex.Message + "）"); }

            // 9 注册表管理：读取根键（只读枚举）
            try
            {
                int n = Microsoft.Win32.Registry.LocalMachine.SubKeyCount;
                pass++;
                sb.AppendLine("[通过] 注册表管理：读取 HKLM 根键成功，共 " + n + " 个子键");
            }
            catch (Exception ex) { fail++; sb.AppendLine("[失败] 注册表管理：读取 HKLM 失败（" + ex.Message + "）"); }

            // 10 重装方案：备份数据目录可写（v10.0 新增）
            try
            {
                string reDir = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "data\\重装方案");
                if (!Directory.Exists(reDir)) Directory.CreateDirectory(reDir);
                string probe2 = Path.Combine(reDir, ".probe_" + Process.GetCurrentProcess().Id + ".tmp");
                File.WriteAllText(probe2, "ok");
                File.Delete(probe2);
                pass++;
                sb.AppendLine("[通过] 重装方案：备份数据目录可写（" + reDir + "）");
            }
            catch (Exception ex) { fail++; sb.AppendLine("[失败] 重装方案：数据目录不可写（" + ex.Message + "）"); }

            // 11 数据 / 日志目录可写（各模块都依赖）
            try
            {
                string logDir = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "logs");
                if (!Directory.Exists(logDir)) Directory.CreateDirectory(logDir);
                string probe = Path.Combine(logDir, ".probe_" + Process.GetCurrentProcess().Id + ".tmp");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                pass++;
                sb.AppendLine("[通过] 公共底座：logs 目录可写（" + logDir + "）");
            }
            catch (Exception ex) { fail++; sb.AppendLine("[失败] 公共底座：logs 目录不可写（" + ex.Message + "）"); }
        }
    }
}
