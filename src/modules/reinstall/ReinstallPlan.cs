// ============================================================
//  重装方案（ReinstallPlan）—— v10.0 新增模块
//  重装前备份方案 / 重装后还原方案 / 一键备份 / 备份记录
//  风格：统一 Fusion.Pal 调色板（浅灰底 + 白卡片 + 琥珀主色）
//  说明：编译器为 .NET Framework 4.0 自带 csc（C# 5），不使用字符串内插、?.、nameof
// ============================================================
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using GButton = Fusion.GButton;

namespace ReinstallPlan
{
    public class MainForm : Form
    {
        // 截图自检入口：--retab N（1~5），0/默认=备份方案
        public static int StartTab = 0;

        private const string PageTitle = "重装方案";
        private const string PageSub = "ReinstallPlan   ·   重装前该备份什么 · 重装后按什么顺序还原 · 一键备份与一键还原";
        private const string CheckFile = "重装方案_勾选.txt";

        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FBodyBold = Fusion.Pal.FontUI(9F, FontStyle.Bold);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
        private static readonly Font FTitle = Fusion.Pal.FontUI(15F, FontStyle.Bold);

        // ── 数据 ──
        private class PlanItem
        {
            public string Id;
            public string Phase;
            public string Title;
            public string How;
            public string Tip;
            public bool Must;
            public bool Done;
        }

        // FR-1：备份大类下的二级子项（id 与网页版完全一致）
        private class SubItem
        {
            public string Key;
            public string Name;
            public string Desc;
        }

        private class BackupOption
        {
            public string Key;
            public string Name;
            public string Desc;
            public bool Must;
            public List<SubItem> Subs = new List<SubItem>();
        }

        // FR-2：还原检测的文件级叶子（Group 为大类，LeafId 为 组:文件名）
        private class RestoreOption
        {
            public string Group;
            public string LeafId;
            public string Name;
            public string Desc;
            public string FilePath;
            public bool Available;
            public bool DefaultOn;
        }

        private readonly List<PlanItem> _pre = new List<PlanItem>();
        private readonly List<PlanItem> _post = new List<PlanItem>();
        private readonly List<BackupOption> _options = new List<BackupOption>();
        private readonly HashSet<string> _checked = new HashSet<string>();
        private readonly Dictionary<string, HashSet<string>> _subSel = new Dictionary<string, HashSet<string>>();
        private readonly string _dataDir;
        private readonly string _checkPath;
        private readonly string _subPath;

        // ── 控件 ──
        private Panel _content;
        private GButton[] _tabs;
        private Label _status;
        private Label _progress;
        private TextBox _dirBox;
        private TextBox _log;
        private Panel _optHost;
        private readonly List<CheckBox> _optChecks = new List<CheckBox>();
        private readonly List<Label> _optNameLabels = new List<Label>();
        private readonly List<Label> _optCountLabels = new List<Label>();
        private GButton _btnStart;
        private GButton _btnCancel;
        private ListView _history;
        private int _tab;
        private int _busy;
        private volatile int _cancelBackup;
        private volatile string _currentBackupDir;

        // 一键还原
        private TextBox _rDirBox;
        private TreeView _rTree;
        private TextBox _rLog;
        private Label _rHint;
        private GButton _rStart;
        private GButton _rCancel;
        private bool _treeSync;
        private volatile int _cancelRestore;
        private int _rBusy;

        public MainForm()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            _dataDir = Path.Combine(Path.Combine(exeDir, "data"), "重装方案");
            _checkPath = Path.Combine(_dataDir, CheckFile);
            _subPath = Path.Combine(_dataDir, "备份子项.json");
            try { if (!Directory.Exists(_dataDir)) Directory.CreateDirectory(_dataDir); } catch { }

            BuildPlan();
            LoadSubs();
            LoadChecks();
            InitUi();
            int start = StartTab;
            if (start < 0 || start > 4) start = 0;
            ShowTab(start);
        }

        // ==================== 方案数据 ====================
        private void BuildPlan()
        {
            // ── 重装前 ──
            AddPhase(_pre, "提前 3 天 · 规划与清点",
                new string[] { "p01", "确认重装原因与目标版本", "记录故障现象、要保留的功能；确认装 Win10 还是 Win11、专业版还是家庭版、64 位。", "别在重装当天才决定版本，驱动和软件兼容性都要提前对。", "1" },
                new string[] { "p02", "清点磁盘与分区结构", "记录系统盘容量、分区数量、剩余空间、是否有第二块硬盘、BitLocker 是否开启。", "多硬盘机器一定要记住哪块是系统盘，避免装错盘。", "1" },
                new string[] { "p03", "导出本机驱动包", "到「驱动备份」导出全部驱动，或在本模块「一键备份」勾选驱动，存到移动硬盘。", "老机器网卡驱动最容易缺，没有网卡驱动就上不了网。", "1" },
                new string[] { "p04", "记录系统激活方式", "执行 slmgr /dli 记录激活类型；品牌机记下主板 OEM 数字许可证；记 Office 账号。", "数字许可证绑定主板，重装同版本会自动激活；零售密钥要留好。", "1" },
                new string[] { "p05", "导出已安装软件清单", "「一键备份」会导出软件清单 CSV（名称/版本/发布者），也可用 winget list 留档。", "行业软件、加密软件要单独确认安装包和授权。", "1" },
                new string[] { "p06", "记录网络配置", "记录 IP/掩码/网关/DNS、WiFi 名称与密码、hosts 内容、代理设置、映射驱动器。", "公司固定 IP 机器漏记就上不了网。", "1" },
                new string[] { "p07", "记录共享与打印机配置", "记录共享目录与权限、共享名、打印机名称/IP/驱动型号、扫描仪配置。", "「共享管家」「打印雷达」里可以直接看到这些信息。", "0" },
                new string[] { "p08", "备份用户资料", "复制桌面、文档、图片、下载、收藏夹、微信/QQ 接收文件到移动硬盘。", "微信/QQ 默认存在文档目录，最容易漏。", "1" },
                new string[] { "p09", "备份浏览器与软件配置", "导出浏览器书签、密码管理器数据；记录常用软件登录账号（不要明文存密码）。", "只导配置，不要把密码明文写在纸上或 txt 里。", "0" },
                new string[] { "p10", "备份计划任务与服务清单", "记录自建计划任务、随系统启动的服务、开机启动项。", "业务机上的定时备份任务漏了很难补。", "0" },
                new string[] { "p11", "记录主机名 / 域 / 工作组", "记录计算机名、是否加域、域账号、工作组名称。", "加域机器重装后要重新加域，需域管理员配合。", "1" },
                new string[] { "p12", "准备安装介质与空间", "准备系统镜像 U 盘（≥8G）、移动硬盘容量 ≥ 已用空间 1.5 倍、网卡与存储驱动。", "目标盘数据会被清空，备份盘不要和系统盘是同一块物理盘。", "1" },
                new string[] { "p13", "关闭或挂起 BitLocker", "控制面板 → BitLocker → 关闭或挂起保护，并保存恢复密钥。", "不关闭直接重装会锁盘，数据取不出来。", "1" },
                new string[] { "p14", "确认加密狗 / 授权绑定", "行业软件、财务软件的加密狗序列号、绑定机器码、授权服务器地址要提前记录。", "换系统后机器码变化可能需要厂商重新授权。", "0" },
                new string[] { "p15", "约定停机时间并通知使用者", "选在下班或周末，提前通知使用者停止写入数据。", "重装期间的数据写入会丢失，先停手再动手。", "0" });

            AddPhase(_pre, "重装前 1 天 · 数据与账号",
                new string[] { "p21", "做一次增量备份", "把桌面、下载、文档里新增的文件再复制一遍，核对文件数量与大小。", "备份完随机打开几个文件确认能打开，未损坏。", "1" },
                new string[] { "p22", "退出所有账号与同步盘", "退出微信、QQ、网盘、邮箱客户端，避免备份到一半还在写文件。", "同步盘退出前确认云端已同步完成。", "1" },
                new string[] { "p23", "导出邮件与通讯录", "Outlook / Foxmail 导出 pst 或邮件目录，企业邮箱确认服务端已保留。", "IMAP 邮箱服务端有副本的可跳过。", "0" },
                new string[] { "p24", "导出证书与加密密钥", "个人证书、代码签名证书、SSH 密钥、VPN 证书导出并记密码。", "开发机与运维机必做。", "0" },
                new string[] { "p25", "记录软件授权与序列号", "把常用软件的序列号、授权邮箱整理到一处，随备份盘一起保存。", "与本机绑定激活的软件要记录解绑方式。", "0" },
                new string[] { "p26", "清点外设与接口", "记录 USB 外设、串口设备、多屏接线、打印机 IP。", "工控机 / 收银机务必拍照记录接线。", "0" },
                new string[] { "p27", "准备驱动与安装包离线副本", "网卡、芯片组、显卡、打印机驱动和常用安装包放到备份盘。", "新系统可能没有网卡驱动，离线包是保底手段。", "1" });

            AddPhase(_pre, "重装当天 · 最后确认",
                new string[] { "p31", "核对备份可读", "在另一台电脑或 PE 下打开备份盘，确认目录结构和关键文件都在。", "备份没验证过等于没备份。", "1" },
                new string[] { "p32", "记录当前系统信息", "主机名、系统版本、补丁号、IP、MAC、已装驱动版本，截图保存。", "本模块「一键备份」会自动生成系统信息.txt。", "0" },
                new string[] { "p33", "拔掉多余 U 盘与外设", "只保留键盘、鼠标和安装 U 盘，避免装错盘或识别混乱。", "移动硬盘在装完后拔掉，别留在机器上。", "1" },
                new string[] { "p34", "确认引导模式与分区格式", "进 BIOS 确认 UEFI/Legacy、Secure Boot、SATA 模式（AHCI/RAID）。", "RAID 模式重装后可能识别不到硬盘，需先加载驱动。", "1" },
                new string[] { "p35", "拍照记录机箱与硬盘顺序", "多硬盘机器记录数据线顺序与非系统盘内容。", "避免格式化错盘。", "0" });

            // ── 重装后 ──
            AddPhase(_post, "第 1 步 · 系统与驱动",
                new string[] { "r01", "装系统并完成初始设置", "按原版本安装，分区建议：系统盘 ≥120G，其余做数据盘。", "加域机器先建本地账号，装完驱动再加域。", "1" },
                new string[] { "r02", "先装网卡与芯片组驱动", "用备份的驱动包或厂商驱动安装，确保能上网。", "网卡没驱动时可用手机 USB 共享网络临时联网。", "1" },
                new string[] { "r03", "用「驱动备份」还原全部驱动", "驱动备份 → 导入驱动包（含 zip），装完重启。", "装完重启，设备管理器不应有黄色感叹号。", "1" },
                new string[] { "r04", "安装系统更新与运行库", "Windows Update 打完补丁；装 VC++ 运行库、.NET、DirectX。", "「运行库医生」可以体检并补装缺失运行库。", "1" },
                new string[] { "r05", "设置计算机名与电源计划", "改回原计算机名；台式机设高性能，笔记本按需；关闭休眠按需。", "计算机名影响共享访问路径，尽量与原来一致。", "0" });

            AddPhase(_post, "第 2 步 · 软件与账号",
                new string[] { "r11", "按软件清单恢复软件", "对照备份的软件清单 CSV 逐个安装，优先办公、行业软件、驱动工具。", "行业软件注意版本与授权，先装加密狗驱动再装软件。", "1" },
                new string[] { "r12", "恢复浏览器与书签", "导入书签、密码库、扩展；重新登录常用账号。", "密码建议走密码管理器，不要存明文。", "0" },
                new string[] { "r13", "恢复办公与协作客户端", "Office、邮箱、企业微信/钉钉、输入法、PDF 工具。", "Office 需重新激活或登录账号。", "0" },
                new string[] { "r14", "恢复开发 / 运维工具", "按需装 Git、SSH 客户端、远程工具、终端、编辑器，导入 SSH 密钥。", "密钥文件权限要收紧，避免被其他用户读取。", "0" });

            AddPhase(_post, "第 3 步 · 网络 / 共享 / 打印",
                new string[] { "r21", "恢复 IP / DNS / hosts", "静态 IP 机器按记录填回；hosts 覆盖回原文件；刷新 DNS。", "改完用 ping 与 nslookup 验证。", "1" },
                new string[] { "r22", "重新加入域 / 工作组", "加域机器用域管理员账号加域并重启；工作组机器设同名工作组。", "加域后域账号首次登录需要网络连通。", "0" },
                new string[] { "r23", "重建用户与用户组", "「共享管家」→ 用户管理，新建用户默认加入 Users 组。", "共享权限依赖账号，先建账号再配共享。", "0" },
                new string[] { "r24", "恢复共享文件夹", "「共享管家」按记录重建共享与权限（共享权限 + NTFS 权限同时给）。", "共享名尽量与原来一致，避免别人快捷方式失效。", "1" },
                new string[] { "r25", "恢复打印机与扫描仪", "「打印雷达」按 IP 或共享方式重装打印机；扫描仪按「扫描搭档」重新配置扫描到 PC。", "打印机 IP 变了要先在打印机面板改回或重新发现。", "1" },
                new string[] { "r26", "恢复映射驱动器", "「共享管家」→ 映射驱动器，勾选登录时重新连接。", "注意选择以当前用户还是管理员身份映射。", "0" });

            AddPhase(_post, "第 4 步 · 数据回迁与验证",
                new string[] { "r31", "回迁用户资料", "桌面、文档、图片、下载、收藏夹按原路径放回；确认微信/QQ 文件目录。", "回迁后再核对文件数量与大小。", "1" },
                new string[] { "r32", "恢复计划任务与启动项", "按记录重建计划任务、服务、开机启动项。", "业务机定时任务要现场跑一次验证。", "0" },
                new string[] { "r33", "验证常用业务软件", "逐个打开关键软件，登录、打印、导出各测一次。", "财务/收银类软件要完整走一遍业务流程。", "1" },
                new string[] { "r34", "恢复安全软件与策略", "装回杀毒/EDR，更新病毒库；恢复本地安全策略与 USB 管控。", "公司统一管控的终端需重新注册。", "0" },
                new string[] { "r35", "跑「一键体检」", "本机首页 → 一键体检；再到「智能问答」问一句“体检一下”。", "共享、打印、USB、网络、日志五项都要通过。", "1" });

            AddPhase(_post, "第 5 步 · 激活与收尾",
                new string[] { "r41", "激活系统与 Office", "设置 → 激活确认已激活；品牌机数字许可证联网自动激活。", "未激活先查版本是否与原来一致（家庭版/专业版）。", "1" },
                new string[] { "r42", "检查设备管理器与事件日志", "确认无黄色感叹号；事件查看器无重复的关键错误。", "有未知设备先用驱动备份还原，再查硬件 ID。", "1" },
                new string[] { "r43", "做一次系统基线备份", "用「驱动备份」再导出一次新系统驱动，记录本次安装的软件版本。", "下次重装可以直接用新基线。", "0" },
                new string[] { "r44", "保留本次备份 7 天", "确认新系统稳定运行一周后再删除旧备份。", "一周内发现问题还能从备份里取回数据。", "1" },
                new string[] { "r45", "交接与使用说明", "把新系统账号、共享路径、打印机名称告知使用者。", "记录本次重装的问题与处理，方便下次复用。", "0" });

            _options.Add(Opt("system", "系统信息", "系统版本 / 主机名 / 硬件概要 / 补丁", true));
            _options.Add(Opt("drivers", "驱动包", "pnputil 导出全部第三方驱动（最慢，建议勾选）", true));
            _options.Add(Opt("software", "软件清单", "已安装软件 CSV（名称 / 版本 / 发布者）", true));
            _options.Add(Opt("network", "网络配置", "IP / DNS / 路由 / WiFi / hosts / 代理", true));
            _options.Add(Opt("registry", "注册表关键项", "自启动项、环境变量等关键分支导出", false));
            _options.Add(Opt("users", "用户资料清单", "桌面/文档/图片/下载 文件清单与占用", true));
            _options.Add(Opt("activation", "激活信息", "slmgr 激活状态与 OEM 密钥信息", true));
            _options.Add(Opt("shares", "共享与权限", "共享列表、权限、连接会话", false));
            _options.Add(Opt("printers", "打印机清单", "打印机、端口、驱动型号", false));
            _options.Add(Opt("tasks", "计划任务与服务", "计划任务、自启服务、启动项", false));

            FillSubs();
        }

        // FR-1：各分类的二级子项（id 与网页版一致，共 36 项）
        private void FillSubs()
        {
            AddSubs("system", new string[][] {
                new string[] { "os", "系统版本", "操作系统版本、Service Pack、系统目录与位数" },
                new string[] { "host", "主机与域", "计算机名、当前用户、域 / 工作组信息" },
                new string[] { "hardware", "硬件概要", "CPU、内存、主板与 BIOS 概要" },
                new string[] { "disk", "磁盘分区", "各逻辑磁盘容量、可用空间与文件系统" },
                new string[] { "hotfix", "补丁列表", "已安装更新 HotFix 清单（CSV）" }
            });
            AddSubs("drivers", new string[][] {
                new string[] { "thirdparty", "第三方驱动包", "pnputil 导出全部第三方驱动（最慢，建议勾选）" },
                new string[] { "log", "导出日志", "驱动导出过程的命令输出日志" }
            });
            AddSubs("software", new string[][] {
                new string[] { "csv", "已安装软件 CSV", "名称 / 版本 / 发布者 / 安装日期 / 位置" },
                new string[] { "winget", "winget 清单", "winget list 导出的软件清单" }
            });
            AddSubs("network", new string[][] {
                new string[] { "ipconfig", "接口与路由", "ipconfig /all、路由表、netsh 接口配置、ARP 表" },
                new string[] { "wifi", "WiFi 配置", "导出无线配置 XML（含密钥，注意保管）" },
                new string[] { "hosts", "hosts 文件", "复制系统 hosts 到备份目录" },
                new string[] { "drives", "映射驱动器", "net use 当前映射驱动器列表" },
                new string[] { "proxy", "代理设置", "读取注册表代理开关与服务器地址" }
            });
            AddSubs("registry", new string[][] {
                new string[] { "run-hklm", "HKLM 启动项", "HKLM 本机 Run 键" },
                new string[] { "run-wow64", "HKLM 启动项(WOW64)", "32 位兼容分支 Run 键" },
                new string[] { "run-hkcu", "HKCU 启动项", "当前用户 Run 键" },
                new string[] { "env-hklm", "系统环境变量", "HKLM Session Manager\\Environment" },
                new string[] { "env-hkcu", "用户环境变量", "HKCU\\Environment" }
            });
            AddSubs("users", new string[][] {
                new string[] { "desktop", "桌面", "各用户桌面文件数与占用（兼容 OneDrive 重定向）" },
                new string[] { "documents", "文档", "文档目录统计，含微信 / QQ 数据位置提示" },
                new string[] { "pictures", "图片", "图片文件夹文件数与占用" },
                new string[] { "downloads", "下载", "下载文件夹文件数与占用" },
                new string[] { "favorites", "收藏夹", "收藏夹文件数与占用" }
            });
            AddSubs("activation", new string[][] {
                new string[] { "dli", "激活状态", "slmgr /dli 简要授权状态" },
                new string[] { "dlv", "激活详情", "slmgr /dlv 详细授权信息" },
                new string[] { "oem", "OEM 密钥", "读取主板 OA3xOriginalProductKey" }
            });
            AddSubs("shares", new string[][] {
                new string[] { "list", "共享列表", "Get-SmbShare 共享名 / 路径 / 说明" },
                new string[] { "perm", "共享权限", "每个共享的访问权限（Get-SmbShareAccess）" },
                new string[] { "sessions", "连接会话", "当前 SMB 连接会话（Get-SmbSession）" }
            });
            AddSubs("printers", new string[][] {
                new string[] { "printers", "打印机清单", "打印机名称 / 驱动 / 端口" },
                new string[] { "ports", "打印机端口", "TCP/IP 端口地址与端口号" },
                new string[] { "drivers", "打印机驱动", "已安装打印机驱动型号与 INF 路径" }
            });
            AddSubs("tasks", new string[][] {
                new string[] { "tasks", "计划任务", "schtasks 导出完整任务清单（CSV）" },
                new string[] { "services", "自启服务", "系统服务状态与启动类型" },
                new string[] { "startup", "启动项", "注册表 Run 与启动文件夹" }
            });
        }

        private void AddSubs(string group, string[][] rows)
        {
            BackupOption o = FindOption(group);
            if (o == null) return;
            for (int i = 0; i < rows.Length; i++)
            {
                SubItem s = new SubItem();
                s.Key = rows[i][0];
                s.Name = rows[i][1];
                s.Desc = rows[i][2];
                o.Subs.Add(s);
            }
        }

        private BackupOption FindOption(string key)
        {
            for (int i = 0; i < _options.Count; i++)
                if (_options[i].Key == key) return _options[i];
            return null;
        }

        private static HashSet<string> AllSubIds(BackupOption o)
        {
            HashSet<string> set = new HashSet<string>();
            for (int i = 0; i < o.Subs.Count; i++) set.Add(o.Subs[i].Key);
            return set;
        }

        private static bool SubExists(BackupOption o, string id)
        {
            for (int i = 0; i < o.Subs.Count; i++) if (o.Subs[i].Key == id) return true;
            return false;
        }

        // 按子项定义顺序返回当前勾选的 id；缺失时按全选处理
        private List<string> SelectedSubIds(BackupOption o)
        {
            HashSet<string> set;
            if (!_subSel.TryGetValue(o.Key, out set) || set == null) return AllSubIdsOrdered(o);
            List<string> list = new List<string>();
            for (int i = 0; i < o.Subs.Count; i++)
                if (set.Contains(o.Subs[i].Key)) list.Add(o.Subs[i].Key);
            if (list.Count == 0) return AllSubIdsOrdered(o);
            return list;
        }

        private static List<string> AllSubIdsOrdered(BackupOption o)
        {
            List<string> list = new List<string>();
            for (int i = 0; i < o.Subs.Count; i++) list.Add(o.Subs[i].Key);
            return list;
        }

        // ==================== 备份子项持久化（data\重装方案\备份子项.json） ====================
        private void LoadSubs()
        {
            for (int i = 0; i < _options.Count; i++)
                _subSel[_options[i].Key] = AllSubIds(_options[i]);
            try
            {
                if (!File.Exists(_subPath)) return;
                string json = File.ReadAllText(_subPath, Encoding.UTF8);
                if (json == null || json.Trim().Length == 0) return;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, List<string>> saved = ser.Deserialize<Dictionary<string, List<string>>>(json);
                if (saved == null) return;
                for (int i = 0; i < _options.Count; i++)
                {
                    BackupOption o = _options[i];
                    List<string> ids;
                    if (!saved.TryGetValue(o.Key, out ids) || ids == null) continue;
                    HashSet<string> set = new HashSet<string>();
                    for (int j = 0; j < ids.Count; j++)
                        if (!string.IsNullOrEmpty(ids[j]) && SubExists(o, ids[j])) set.Add(ids[j]);
                    if (set.Count > 0) _subSel[o.Key] = set;
                }
            }
            catch { /* 读取失败按全选 */ }
        }

        private void SaveSubs()
        {
            try
            {
                Dictionary<string, List<string>> data = new Dictionary<string, List<string>>();
                for (int i = 0; i < _options.Count; i++)
                {
                    BackupOption o = _options[i];
                    data[o.Key] = SelectedSubIds(o);
                }
                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = ser.Serialize(data);
                File.WriteAllText(_subPath, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static BackupOption Opt(string key, string name, string desc, bool must)
        {
            BackupOption o = new BackupOption();
            o.Key = key; o.Name = name; o.Desc = desc; o.Must = must;
            return o;
        }

        private void AddPhase(List<PlanItem> list, string phase, params string[][] rows)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                string[] r = rows[i];
                PlanItem it = new PlanItem();
                it.Id = r[0]; it.Phase = phase; it.Title = r[1]; it.How = r[2]; it.Tip = r[3];
                it.Must = r[4] == "1";
                list.Add(it);
            }
        }

        private void LoadChecks()
        {
            try
            {
                if (!File.Exists(_checkPath)) return;
                string[] lines = File.ReadAllLines(_checkPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string s = lines[i].Trim();
                    if (s.Length > 0) _checked.Add(s);
                }
                ApplyChecks();
            }
            catch { }
        }

        private void ApplyChecks()
        {
            for (int i = 0; i < _pre.Count; i++) _pre[i].Done = _checked.Contains(_pre[i].Id);
            for (int i = 0; i < _post.Count; i++) _post[i].Done = _checked.Contains(_post[i].Id);
        }

        private void SaveChecks()
        {
            try
            {
                List<string> ids = new List<string>();
                for (int i = 0; i < _pre.Count; i++) if (_pre[i].Done) ids.Add(_pre[i].Id);
                for (int i = 0; i < _post.Count; i++) if (_post[i].Done) ids.Add(_post[i].Id);
                File.WriteAllLines(_checkPath, ids.ToArray(), new UTF8Encoding(true));
            }
            catch { }
        }

        // ==================== 界面 ====================
        private void InitUi()
        {
            Text = PageTitle;
            BackColor = Fusion.Pal.Bg;
            Font = FBody;
            AutoScaleMode = AutoScaleMode.None;
            Padding = new Padding(0);

            BuildHeader();
            BuildStatus();

            _content = new Panel();
            _content.Dock = DockStyle.Fill;
            _content.BackColor = Fusion.Pal.Bg;
            // 上边距 44：内容区与页签栏同级停靠时会被页签栏盖住顶部 44px，
            // 之前各页的标题 / 提示文字就藏在这段里，这里留出空间避免遮挡
            _content.Padding = new Padding(18, 44, 18, 8);
            _content.AutoScroll = false;
            Controls.Add(_content);
            _content.BringToFront();

            BuildTabs();
        }

        private void BuildHeader()
        {
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 74;
            header.BackColor = Fusion.Pal.Bg;
            Controls.Add(header);

            Label title = new Label();
            title.Text = PageTitle;
            title.AutoSize = true;
            title.Font = FTitle;
            title.ForeColor = Fusion.Pal.Text;
            title.BackColor = Color.Transparent;
            title.Location = new Point(22, 12);
            header.Controls.Add(title);

            Label sub = new Label();
            sub.Text = PageSub;
            sub.AutoSize = true;
            sub.Font = FBody;
            sub.ForeColor = Fusion.Pal.Sub;
            sub.BackColor = Color.Transparent;
            sub.Location = new Point(24, 44);
            header.Controls.Add(sub);

            // 右上按钮用右侧停靠的流式布局，避免窗口宽度未确定时按钮跑到可视区外被挡住
            FlowLayoutPanel right = new FlowLayoutPanel();
            right.Dock = DockStyle.Right;
            right.Width = 218;
            right.FlowDirection = FlowDirection.LeftToRight;
            right.WrapContents = false;
            right.BackColor = Fusion.Pal.Bg;
            right.Padding = new Padding(0, 20, 16, 0);
            header.Controls.Add(right);

            GButton export = new GButton("导出方案");
            export.Size = new Size(86, 32);
            export.Margin = new Padding(0, 0, 8, 0);
            export.Click += delegate { ExportPlan(); };
            right.Controls.Add(export);

            GButton open = new GButton("数据目录");
            open.Size = new Size(86, 32);
            open.Margin = new Padding(0, 0, 0, 0);
            open.Click += delegate { OpenFolder(_dataDir); };
            right.Controls.Add(open);
        }

        private void BuildStatus()
        {
            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 34;
            bar.BackColor = Fusion.Pal.Card;
            bar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line))
                    e.Graphics.DrawLine(p, 0, 0, bar.Width, 0);
            };
            Controls.Add(bar);

            _status = new Label();
            _status.Dock = DockStyle.Fill;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Padding = new Padding(18, 0, 18, 0);
            _status.Font = FSmall;
            _status.ForeColor = Fusion.Pal.Sub;
            _status.BackColor = Fusion.Pal.Card;
            _status.Text = "就绪 · 勾选状态自动保存到 data\\重装方案";
            bar.Controls.Add(_status);
        }

        private void BuildTabs()
        {
            Panel host = new Panel();
            host.Dock = DockStyle.Top;
            host.Height = 44;
            host.BackColor = Fusion.Pal.Bg;
            Controls.Add(host);
            host.BringToFront();

            string[] names = new string[] { "备份方案", "还原方案", "一键备份", "一键还原", "备份记录" };
            _tabs = new GButton[names.Length];
            int x = 18;
            for (int i = 0; i < names.Length; i++)
            {
                GButton b = new GButton(names[i]);
                b.SetBounds(x, 6, 96, 32);
                b.Kind = 0;
                int idx = i;
                b.Click += delegate { ShowTab(idx); };
                host.Controls.Add(b);
                _tabs[i] = b;
                x += 100;
            }
        }

        private void ShowTab(int idx)
        {
            _tab = idx;
            for (int i = 0; i < _tabs.Length; i++) _tabs[i].Kind = (i == idx) ? 1 : 0;
            _content.SuspendLayout();
            _content.Controls.Clear();
            if (idx == 0) BuildPlanPage(_pre, "重装前：备份方案", "按时间顺序做：提前 3 天清点、前一天补数据、当天最后确认。勾选一项就少一个踩坑点。");
            else if (idx == 1) BuildPlanPage(_post, "重装后：还原方案", "装完系统按顺序做：先驱动能上网，再软件、网络、账号共享、资料回迁，最后激活与体检。");
            else if (idx == 2) BuildBackupPage();
            else if (idx == 3) BuildRestorePage();
            else BuildHistoryPage();
            _content.ResumeLayout();
        }

        // ---- 备份 / 还原清单 ----
        private void BuildPlanPage(List<PlanItem> list, string title, string intro)
        {
            Panel head = new Panel();
            head.BackColor = Fusion.Pal.Bg;
            _content.Controls.Add(head);

            Label t = new Label();
            t.Text = title;
            t.AutoSize = true;
            t.Font = FBodyBold;
            t.ForeColor = Fusion.Pal.Text;
            t.Location = new Point(2, 4);
            head.Controls.Add(t);

            Label i2 = new Label();
            i2.Text = intro;
            i2.AutoSize = true;
            i2.Font = FSmall;
            i2.ForeColor = Fusion.Pal.Sub;
            i2.Location = new Point(2, 28);
            head.Controls.Add(i2);

            _progress = new Label();
            _progress.AutoSize = true;
            _progress.Font = FBodyBold;
            _progress.ForeColor = Fusion.Pal.PrimaryDeep;
            _progress.Location = new Point(2, 44);
            head.Controls.Add(_progress);

            Panel card = NewCard();
            card.Padding = new Padding(2);
            _content.Controls.Add(card);

            FlowLayoutPanel flow = new FlowLayoutPanel();
            flow.Dock = DockStyle.Fill;
            flow.FlowDirection = FlowDirection.TopDown;
            flow.WrapContents = false;
            flow.AutoScroll = true;
            flow.BackColor = Fusion.Pal.Card;
            flow.Padding = new Padding(12, 8, 12, 8);
            card.Controls.Add(flow);

            int[] lastW = new int[] { -1 };
            flow.Resize += delegate(object s, EventArgs e)
            {
                int w = flow.ClientSize.Width;
                if (Math.Abs(w - lastW[0]) < 12) return;
                lastW[0] = w;
                FillPlanFlow(flow, list);
            };
            FillPlanFlow(flow, list);

            EventHandler layout = delegate(object s, EventArgs e)
            {
                Rectangle dr = _content.DisplayRectangle;
                head.SetBounds(dr.X, dr.Y, dr.Width, 62);
                card.SetBounds(dr.X, dr.Y + 62, dr.Width, Math.Max(80, dr.Height - 62));
            };
            _content.Resize += layout;
            layout(null, EventArgs.Empty);
            UpdateProgress(list);
        }

        // 清单渲染：阶段小标题 + 每项一行（可勾选、自动换行）
        private void FillPlanFlow(FlowLayoutPanel flow, List<PlanItem> list)
        {
            flow.SuspendLayout();
            flow.Controls.Clear();

            int w = flow.ClientSize.Width - flow.Padding.Horizontal - 6;
            if (w < 240) w = 240;
            string phase = "";
            int phaseDone = 0, phaseTotal = 0;

            for (int i = 0; i < list.Count; i++)
            {
                PlanItem it = list[i];
                if (it.Phase != phase)
                {
                    if (phase.Length > 0) flow.Controls.Add(MakePhaseHeader(phase, phaseDone, phaseTotal, w));
                    phase = it.Phase;
                    phaseDone = 0; phaseTotal = 0;
                }
                phaseTotal++;
                if (it.Done) phaseDone++;
                flow.Controls.Add(MakePlanRow(it, w));
            }
            if (phase.Length > 0) flow.Controls.Add(MakePhaseHeader(phase, phaseDone, phaseTotal, w));

            flow.ResumeLayout();
            flow.PerformLayout();
        }

        private Control MakePhaseHeader(string phase, int done, int total, int w)
        {
            Panel p = new Panel();
            p.Width = w;
            p.Height = 34;
            p.Margin = new Padding(0, 10, 0, 2);
            p.BackColor = Fusion.Pal.CardAlt;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Fusion.Pal.Line))
                    e.Graphics.DrawLine(pen, 0, p.Height - 1, p.Width, p.Height - 1);
            };

            Label l = new Label();
            l.Text = phase;
            l.AutoSize = false;
            l.SetBounds(10, 6, Math.Max(80, w - 120), 22);
            l.Font = FBodyBold;
            l.ForeColor = Fusion.Pal.Text;
            l.BackColor = Color.Transparent;
            p.Controls.Add(l);

            Label c = new Label();
            c.Text = done + " / " + total;
            c.AutoSize = false;
            c.SetBounds(Math.Max(20, w - 100), 6, 86, 22);
            c.TextAlign = ContentAlignment.MiddleRight;
            c.Font = FBodyBold;
            c.ForeColor = Fusion.Pal.PrimaryDeep;
            c.BackColor = Color.Transparent;
            p.Controls.Add(c);
            return p;
        }

        private Control MakePlanRow(PlanItem it, int w)
        {
            int textW = Math.Max(160, w - 62);
            int howH = TextRenderer.MeasureText(it.How, FBody, new Size(textW, 2000),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 4;
            string tip = it.Tip.Length > 0 ? "提醒：" + it.Tip : "";
            int tipH = 0;
            if (tip.Length > 0)
                tipH = TextRenderer.MeasureText(tip, FSmall, new Size(textW - 8, 2000),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 6;

            Panel row = new Panel();
            row.Width = w;
            row.Height = 12 + 20 + howH + (tipH > 0 ? tipH + 6 : 0) + 8;
            row.Margin = new Padding(0, 0, 0, 0);
            row.BackColor = Fusion.Pal.Card;
            row.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Fusion.Pal.LineSoft))
                    e.Graphics.DrawLine(pen, 8, row.Height - 1, row.Width - 8, row.Height - 1);
            };

            CheckBox cb = new CheckBox();
            cb.AutoSize = false;
            cb.SetBounds(12, 12, 16, 16);
            cb.Checked = it.Done;
            cb.BackColor = Color.Transparent;
            row.Controls.Add(cb);

            Label title = new Label();
            title.AutoSize = false;
            title.SetBounds(36, 9, textW, 20);
            title.Text = (it.Must ? "【必做】" : "") + it.Title + "   ·   " + it.Id;
            title.Font = FBodyBold;
            title.ForeColor = it.Done ? Fusion.Pal.Sub : Fusion.Pal.Text;
            title.BackColor = Color.Transparent;
            row.Controls.Add(title);

            Label how = new Label();
            how.AutoSize = false;
            how.SetBounds(36, 29, textW, howH + tipH);
            how.Text = it.How + (tip.Length > 0 ? "\r\n" + tip : "");
            how.Font = FBody;
            how.ForeColor = Fusion.Pal.Sub;
            how.BackColor = Color.Transparent;
            row.Controls.Add(how);

            cb.CheckedChanged += delegate
            {
                it.Done = cb.Checked;
                if (cb.Checked) _checked.Add(it.Id); else _checked.Remove(it.Id);
                title.ForeColor = cb.Checked ? Fusion.Pal.Sub : Fusion.Pal.Text;
                SaveChecks();
                UpdateProgress(_tab == 1 ? _post : _pre);
            };
            row.Click += delegate { cb.Checked = !cb.Checked; };
            title.Click += delegate { cb.Checked = !cb.Checked; };
            how.Click += delegate { cb.Checked = !cb.Checked; };
            return row;
        }

        private void UpdateProgress(List<PlanItem> list)
        {
            if (_progress == null) return;
            int done = 0;
            for (int i = 0; i < list.Count; i++) if (list[i].Done) done++;
            _progress.Text = "已勾选 " + done + " / " + list.Count + " 项";
            _status.Text = "勾选状态已自动保存 · " + _dataDir;
        }

        // ---- 一键备份 ----
        private void BuildBackupPage()
        {
            Panel optsCard = NewCard();
            _content.Controls.Add(optsCard);

            Label t = new Label();
            t.Text = "备份内容";
            t.AutoSize = true;
            t.Font = FBodyBold;
            t.ForeColor = Fusion.Pal.Text;
            t.Location = new Point(14, 10);
            optsCard.Controls.Add(t);

            Label h = new Label();
            h.Text = "默认勾选建议必做项；驱动包最慢，但还原时最省事";
            h.AutoSize = true;
            h.Font = FSmall;
            h.ForeColor = Fusion.Pal.Sub;
            h.Location = new Point(14, 32);
            optsCard.Controls.Add(h);

            // 大类行（复选框 + 名称说明 + 已选子项计数 + 明细按钮），可纵向滚动
            _optHost = new Panel();
            _optHost.SetBounds(12, 56, 760, 188);
            _optHost.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _optHost.BorderStyle = BorderStyle.None;
            _optHost.BackColor = Fusion.Pal.Card;
            _optHost.AutoScroll = true;
            optsCard.Controls.Add(_optHost);
            BuildOptionRows();
            _optHost.Resize += delegate { LayoutOptionRows(); };

            _btnStart = new GButton("开始备份");
            _btnStart.Kind = 1;
            _btnStart.SetBounds(14, 250, 112, 30);
            _btnStart.Click += delegate { StartBackup(); };
            optsCard.Controls.Add(_btnStart);

            _btnCancel = new GButton("取消备份");
            _btnCancel.SetBounds(134, 250, 96, 30);
            _btnCancel.Enabled = false;
            _btnCancel.Click += delegate { CancelBackup(); };
            optsCard.Controls.Add(_btnCancel);

            Label dl = new Label();
            dl.Text = "备份到";
            dl.AutoSize = true;
            dl.Font = FBody;
            dl.ForeColor = Fusion.Pal.Sub;
            dl.SetBounds(246, 254, 50, 24);
            optsCard.Controls.Add(dl);

            _dirBox = new TextBox();
            _dirBox.SetBounds(300, 252, 320, 26);
            _dirBox.BorderStyle = BorderStyle.FixedSingle;
            _dirBox.BackColor = Fusion.Pal.Card;
            _dirBox.ForeColor = Fusion.Pal.Text;
            _dirBox.Font = FBody;
            _dirBox.Text = DefaultBackupDir();
            optsCard.Controls.Add(_dirBox);

            GButton pick = new GButton("自定义位置…");
            pick.SetBounds(700, 250, 116, 30);
            pick.Click += delegate { PickDir(); };
            optsCard.Controls.Add(pick);

            GButton open = new GButton("打开");
            open.SetBounds(824, 250, 72, 30);
            open.Click += delegate { OpenFolder(_dirBox.Text.Trim()); };
            optsCard.Controls.Add(open);

            // 按钮与输入框按卡片实际宽度重新排布，窗口缩小时也不会互相遮挡
            EventHandler rowLayout = delegate
            {
                int w = optsCard.ClientSize.Width;
                if (w < 460) return;
                open.Left = w - open.Width - 16;
                pick.Left = open.Left - pick.Width - 8;
                _dirBox.Left = 300;
                _dirBox.Width = Math.Max(120, pick.Left - 10 - _dirBox.Left);
                if (_optHost != null) _optHost.Width = Math.Max(320, w - 26);
            };
            optsCard.Resize += rowLayout;
            rowLayout(null, EventArgs.Empty);

            Panel logCard = NewCard();
            logCard.Padding = new Padding(12);
            _content.Controls.Add(logCard);

            _log = new TextBox();
            _log.Dock = DockStyle.Fill;
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.BorderStyle = BorderStyle.None;
            _log.BackColor = Fusion.Pal.Card;
            _log.ForeColor = Fusion.Pal.Text;
            _log.Font = Fusion.Pal.FontUI(8.5F, FontStyle.Regular);
            _log.Text = "选择目录后点「开始备份」。备份全部在本机完成，不上传任何数据。";
            logCard.Controls.Add(_log);
            EventHandler layout = delegate(object s, EventArgs e)
            {
                Rectangle dr = _content.DisplayRectangle;
                optsCard.SetBounds(dr.X, dr.Y, dr.Width, 292);
                logCard.SetBounds(dr.X, dr.Y + 302, dr.Width, Math.Max(90, dr.Height - 302));
            };
            _content.Resize += layout;
            layout(null, EventArgs.Empty);
            _status.Text = "默认备份位置：" + BackupBaseDir() + "（可点「自定义位置…」更改）";
        }

        // 上次选择的备份根目录（持久化，默认 data\重装方案）
        private string BackupBaseDir()
        {
            try
            {
                string f = Path.Combine(_dataDir, "备份位置.txt");
                if (File.Exists(f))
                {
                    string s = File.ReadAllText(f, Encoding.UTF8).Trim();
                    if (s.Length > 2 && Path.IsPathRooted(s)) return s;
                }
            }
            catch { }
            return _dataDir;
        }

        private void SaveBackupBase(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir)) return;
                Fusion.OpsEnv.Ensure(_dataDir);
                File.WriteAllText(Path.Combine(_dataDir, "备份位置.txt"), dir, new UTF8Encoding(true));
            }
            catch { }
        }

        private string DefaultBackupDir()
        {
            return Path.Combine(BackupBaseDir(), "重装备份_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        }

        private void PickDir()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "选择自定义存放位置（建议选移动硬盘，可另建子目录）";
                d.ShowNewFolderButton = true;
                try
                {
                    string cur = _dirBox.Text.Trim();
                    if (Directory.Exists(cur)) d.SelectedPath = cur;
                    else if (Directory.Exists(Path.GetDirectoryName(cur))) d.SelectedPath = Path.GetDirectoryName(cur);
                }
                catch { }
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    // 选中的位置作为存放根目录，本次仍按 重装备份_计算机_时间 建子目录，避免覆盖旧备份
                    SaveBackupBase(d.SelectedPath);
                    _dirBox.Text = Path.Combine(d.SelectedPath,
                        "重装备份_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                    _status.Text = "自定义存放位置：" + d.SelectedPath;
                }
            }
        }

        // 构建大类行（每次进入「一键备份」页重建）
        private void BuildOptionRows()
        {
            _optHost.Controls.Clear();
            _optChecks.Clear();
            _optNameLabels.Clear();
            _optCountLabels.Clear();
            int w = _optHost.ClientSize.Width;
            if (w < 240) w = 736;
            for (int i = 0; i < _options.Count; i++)
            {
                BackupOption o = _options[i];
                Panel row = new Panel();
                row.Location = new Point(0, i * 32);
                row.Width = w;
                row.Height = 32;
                row.BackColor = Fusion.Pal.Card;
                row.Tag = i;
                row.Paint += delegate(object s, PaintEventArgs e)
                {
                    using (Pen pen = new Pen(Fusion.Pal.LineSoft))
                        e.Graphics.DrawLine(pen, 8, row.Height - 1, row.Width - 8, row.Height - 1);
                };

                CheckBox cb = new CheckBox();
                cb.AutoSize = false;
                cb.SetBounds(10, 7, 16, 16);
                cb.Checked = o.Must;
                cb.BackColor = Color.Transparent;
                cb.ForeColor = Fusion.Pal.Text;
                cb.Tag = i;
                row.Controls.Add(cb);
                _optChecks.Add(cb);

                Label name = new Label();
                name.AutoSize = false;
                name.SetBounds(34, 7, 360, 20);
                name.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                name.Text = o.Name + "   —   " + o.Desc;
                name.Font = FBody;
                name.ForeColor = Fusion.Pal.Text;
                name.BackColor = Color.Transparent;
                name.AutoEllipsis = true;
                name.Tag = i;
                row.Controls.Add(name);
                _optNameLabels.Add(name);

                Label cnt = new Label();
                cnt.AutoSize = false;
                cnt.SetBounds(w - 186, 8, 104, 20);
                cnt.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                cnt.TextAlign = ContentAlignment.MiddleRight;
                cnt.Font = FSmall;
                cnt.ForeColor = Fusion.Pal.Sub;
                cnt.BackColor = Color.Transparent;
                cnt.Tag = i;
                row.Controls.Add(cnt);
                _optCountLabels.Add(cnt);

                GButton detail = new GButton("明细");
                detail.SetBounds(w - 74, 3, 62, 25);
                detail.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                detail.Font = FSmall;
                detail.Tag = i;
                int idx = i;
                detail.Click += delegate { OpenSubDialog(idx); };
                row.Controls.Add(detail);

                // 点行文字等同勾选大类；明细按钮不触发行勾选
                EventHandler toggle = delegate { cb.Checked = !cb.Checked; };
                row.Click += toggle;
                name.Click += toggle;
                cnt.Click += toggle;

                _optHost.Controls.Add(row);
                UpdateOptionCount(i);
            }
        }

        private void LayoutOptionRows()
        {
            int w = _optHost.ClientSize.Width;
            if (w < 120) return;
            for (int i = 0; i < _optHost.Controls.Count; i++)
            {
                Panel row = _optHost.Controls[i] as Panel;
                if (row == null) continue;
                row.Width = w;
                if (i < _optNameLabels.Count)
                {
                    int nw = row.Width - 230; // 右侧计数 104 + 明细按钮 62 + 间距
                    if (nw < 120) nw = 120;
                    _optNameLabels[i].Width = nw;
                }
            }
        }

        private void UpdateOptionCount(int i)
        {
            if (i < 0 || i >= _options.Count || i >= _optCountLabels.Count) return;
            BackupOption o = _options[i];
            int n = SelectedSubIds(o).Count;
            Label lb = _optCountLabels[i];
            lb.Text = "（" + n + "/" + o.Subs.Count + " 项）";
            lb.ForeColor = (n == o.Subs.Count) ? Fusion.Pal.Sub : Fusion.Pal.PrimaryDeep;
        }

        private void OpenSubDialog(int index)
        {
            BackupOption o = _options[index];
            using (SubItemDialog dlg = new SubItemDialog(o, _subSel.ContainsKey(o.Key) ? _subSel[o.Key] : AllSubIds(o)))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _subSel[o.Key] = new HashSet<string>(dlg.Selected);
                    SaveSubs();
                    UpdateOptionCount(index);
                    _status.Text = "已保存「" + o.Name + "」明细选择（data\\重装方案\\备份子项.json）";
                }
            }
        }

        private List<string> SelectedOptions()
        {
            List<string> list = new List<string>();
            for (int i = 0; i < _options.Count && i < _optChecks.Count; i++)
                if (_optChecks[i].Checked) list.Add(_options[i].Key);
            return list;
        }

        private void StartBackup()
        {
            if (_busy == 1) { Fusion.Dlg.Show(this, "备份正在进行中，请等待当前任务结束。", PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            List<string> items = SelectedOptions();
            if (items.Count == 0) { Fusion.Dlg.Show(this, "至少勾选一项备份内容。", PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            string dir = _dirBox.Text.Trim();
            if (dir.Length == 0) { Fusion.Dlg.Show(this, "请先选择备份目录。", PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!Fusion.Sys.IsAdmin)
            {
                if (Fusion.Dlg.Show(this, "当前不是管理员权限，驱动导出、激活信息等可能失败。\r\n\r\n建议关闭程序后右键「以管理员身份运行」。\r\n仍然继续吗？",
                    PageTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            // 大类 + 每类子项（缺省全选）
            Dictionary<string, List<string>> subs = new Dictionary<string, List<string>>();
            StringBuilder subLog = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                BackupOption o = FindOption(items[i]);
                if (o == null) continue;
                List<string> ids = SelectedSubIds(o);
                subs[o.Key] = ids;
                List<string> names = new List<string>();
                for (int j = 0; j < o.Subs.Count; j++)
                    if (ids.Contains(o.Subs[j].Key)) names.Add(o.Subs[j].Name);
                subLog.Append(o.Name).Append("(").Append(string.Join("、", names.ToArray())).Append(")  ");
            }

            _busy = 1;
            _cancelBackup = 0;
            _currentBackupDir = dir;
            _btnStart.Enabled = false;
            _btnCancel.Enabled = true;
            _log.Text = "";
            LogLine("备份目录：" + dir);
            LogLine("勾选项目：" + string.Join("、", items.ToArray()));
            LogLine("备份子项：" + subLog.ToString().Trim());
            string[] arr = items.ToArray();
            Dictionary<string, List<string>> subParam = subs;
            Fusion.Async2.Run(this, delegate { BackupWorker(dir, arr, subParam); }, delegate
            {
                _busy = 0;
                _btnStart.Enabled = true;
                _btnCancel.Enabled = false;
                string del = _currentBackupDir;
                _currentBackupDir = null;
                if (_cancelBackup != 0)
                {
                    _cancelBackup = 0;
                    if (!string.IsNullOrEmpty(del))
                    {
                        LogLine("已取消，正在删除已备份的目录：" + del);
                        _status.Text = "正在删除已备份的目录…";
                        string target = del;
                        Fusion.Async2.Run(this, delegate { DeleteBackupDir(target); }, delegate
                        {
                            bool gone = !Directory.Exists(target);
                            _status.Text = gone ? "已取消，已删除本次备份目录：" + target
                                                : "已取消，但目录未完全删除（被占用）：" + target;
                            LogLine(_status.Text);
                        });
                    }
                }
                else
                {
                    _status.Text = "备份结束 · " + dir;
                }
            });
        }

        private void CancelBackup()
        {
            if (_busy != 1) return;
            string dir = _currentBackupDir == null ? "" : _currentBackupDir;
            string msg = "取消备份并删除已经备份的目录？\r\n\r\n当前步骤结束后立即停止，随后删除：\r\n" + dir +
                         "\r\n（本次已生成的文件会一起删除）";
            if (Fusion.Dlg.Show(this, msg, PageTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            _cancelBackup = 1;
            _btnCancel.Enabled = false;
            LogLine("已请求取消：当前步骤结束后停止，并删除已备份的目录");
            _status.Text = "正在取消备份…";
        }

        private static void DeleteBackupDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                }
            }
            catch { }
            try { Directory.Delete(dir, true); } catch { }
        }

        private void LogLine(string s)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (_log == null || _log.IsDisposed) return;
                    _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + "\r\n");
                });
            }
            catch { }
        }

        // ---- 一键还原（v10.7 新增） ----
        private void BuildRestorePage()
        {
            Panel card = NewCard();
            _content.Controls.Add(card);

            Label t = new Label();
            t.Text = "还原内容";
            t.AutoSize = true;
            t.Font = FBodyBold;
            t.ForeColor = Fusion.Pal.Text;
            t.Location = new Point(14, 10);
            card.Controls.Add(t);

            _rHint = new Label();
            _rHint.Text = "先选「一键备份」生成的目录，点「检测」识别可自动还原的内容";
            _rHint.AutoSize = true;
            _rHint.Font = FSmall;
            _rHint.ForeColor = Fusion.Pal.Sub;
            _rHint.Location = new Point(14, 32);
            card.Controls.Add(_rHint);

            // FR-2：分类分组 + 文件叶子的带复选框树（自动纵向滚动）
            _rTree = new TreeView();
            _rTree.SetBounds(12, 54, 760, 128);
            _rTree.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _rTree.BorderStyle = BorderStyle.None;
            _rTree.BackColor = Fusion.Pal.Card;
            _rTree.ForeColor = Fusion.Pal.Text;
            _rTree.Font = FBody;
            _rTree.CheckBoxes = true;
            _rTree.ShowLines = false;
            _rTree.HideSelection = false;
            _rTree.ShowPlusMinus = true;
            _rTree.ItemHeight = 22;
            _rTree.AfterCheck += RTreeAfterCheck;
            card.Controls.Add(_rTree);

            Label dl = new Label();
            dl.Text = "备份目录";
            dl.AutoSize = true;
            dl.Font = FBody;
            dl.ForeColor = Fusion.Pal.Sub;
            dl.SetBounds(14, 194, 60, 24);
            card.Controls.Add(dl);

            _rDirBox = new TextBox();
            _rDirBox.SetBounds(78, 192, 320, 26);
            _rDirBox.BorderStyle = BorderStyle.FixedSingle;
            _rDirBox.BackColor = Fusion.Pal.Card;
            _rDirBox.ForeColor = Fusion.Pal.Text;
            _rDirBox.Font = FBody;
            _rDirBox.Text = LatestBackupDir();
            card.Controls.Add(_rDirBox);

            GButton pick = new GButton("选择目录…");
            pick.SetBounds(700, 190, 116, 30);
            pick.Click += delegate { PickRestoreDir(); };
            card.Controls.Add(pick);

            GButton scan = new GButton("检测");
            scan.SetBounds(628, 190, 64, 30);
            scan.Click += delegate { ScanRestore(); };
            card.Controls.Add(scan);

            GButton open = new GButton("打开");
            open.SetBounds(824, 190, 72, 30);
            open.Click += delegate { OpenFolder(_rDirBox.Text.Trim()); };
            card.Controls.Add(open);

            _rStart = new GButton("开始还原");
            _rStart.Kind = 1;
            _rStart.SetBounds(14, 228, 112, 30);
            _rStart.Click += delegate { StartRestore(); };
            card.Controls.Add(_rStart);

            _rCancel = new GButton("取消还原");
            _rCancel.SetBounds(134, 228, 96, 30);
            _rCancel.Enabled = false;
            _rCancel.Click += delegate { CancelRestore(); };
            card.Controls.Add(_rCancel);

            Label tip = new Label();
            tip.Text = "还原前会自动把当前 hosts / 网卡配置 / 注册表关键项导出到回滚目录，出问题可以取回";
            tip.AutoSize = true;
            tip.Font = FSmall;
            tip.ForeColor = Fusion.Pal.Sub;
            tip.SetBounds(242, 234, 620, 20);
            card.Controls.Add(tip);

            EventHandler rowLayout = delegate
            {
                int w = card.ClientSize.Width;
                if (w < 460) return;
                open.Left = w - open.Width - 16;
                pick.Left = open.Left - pick.Width - 8;
                scan.Left = pick.Left - scan.Width - 8;
                _rDirBox.Width = Math.Max(120, scan.Left - 10 - _rDirBox.Left);
                if (_rTree != null) _rTree.Width = Math.Max(320, w - 26);
            };
            card.Resize += rowLayout;
            rowLayout(null, EventArgs.Empty);

            Panel logCard = NewCard();
            logCard.Padding = new Padding(12);
            _content.Controls.Add(logCard);

            _rLog = new TextBox();
            _rLog.Dock = DockStyle.Fill;
            _rLog.Multiline = true;
            _rLog.ReadOnly = true;
            _rLog.ScrollBars = ScrollBars.Vertical;
            _rLog.BorderStyle = BorderStyle.None;
            _rLog.BackColor = Fusion.Pal.Card;
            _rLog.ForeColor = Fusion.Pal.Text;
            _rLog.Font = Fusion.Pal.FontUI(8.5F, FontStyle.Regular);
            _rLog.Text = "选择备份目录后点「检测」，勾选要还原的内容，再点「开始还原」。";
            logCard.Controls.Add(_rLog);

            EventHandler layout = delegate(object s, EventArgs e)
            {
                Rectangle dr = _content.DisplayRectangle;
                card.SetBounds(dr.X, dr.Y, dr.Width, 272);
                logCard.SetBounds(dr.X, dr.Y + 282, dr.Width, Math.Max(90, dr.Height - 282));
            };
            _content.Resize += layout;
            layout(null, EventArgs.Empty);

            _status.Text = "还原顺序：驱动 → 网络与 hosts → 注册表 → 手工恢复软件与共享";
            ScanRestore(true);
        }

        private string LatestBackupDir()
        {
            try
            {
                List<string> roots = new List<string>();
                roots.Add(_dataDir);
                string custom = BackupBaseDir();
                if (!string.Equals(custom.TrimEnd('\\'), _dataDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) roots.Add(custom);
                string best = "";
                DateTime bestT = DateTime.MinValue;
                for (int r = 0; r < roots.Count; r++)
                {
                    if (!Directory.Exists(roots[r])) continue;
                    DirectoryInfo[] ds = new DirectoryInfo(roots[r]).GetDirectories("重装备份_*");
                    for (int i = 0; i < ds.Length; i++)
                    {
                        if (ds[i].LastWriteTime > bestT) { bestT = ds[i].LastWriteTime; best = ds[i].FullName; }
                    }
                }
                return best;
            }
            catch { return ""; }
        }

        private void PickRestoreDir()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "选择要还原的备份目录（「一键备份」生成的 重装备份_计算机_时间 目录）";
                d.ShowNewFolderButton = false;
                try
                {
                    string cur = _rDirBox.Text.Trim();
                    if (Directory.Exists(cur)) d.SelectedPath = cur;
                    else if (Directory.Exists(BackupBaseDir())) d.SelectedPath = BackupBaseDir();
                }
                catch { }
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    _rDirBox.Text = d.SelectedPath;
                    ScanRestore();
                }
            }
        }

        private static int CountFiles(string dir, string pattern)
        {
            try
            {
                if (!Directory.Exists(dir)) return 0;
                return Directory.GetFiles(dir, pattern, SearchOption.AllDirectories).Length;
            }
            catch { return 0; }
        }

        private static RestoreOption RLeaf(string group, string leafId, string name, string desc, string filePath, bool available, bool defaultOn)
        {
            RestoreOption o = new RestoreOption();
            o.Group = group;
            o.LeafId = leafId;
            o.Name = name;
            o.Desc = desc;
            o.FilePath = filePath;
            o.Available = available;
            o.DefaultOn = defaultOn;
            return o;
        }

        private static string RestoreGroupName(string group)
        {
            if (group == "drivers") return "驱动包";
            if (group == "hosts") return "hosts 文件";
            if (group == "wifi") return "WiFi 配置";
            if (group == "registry") return "注册表关键项";
            if (group == "network") return "网络接口配置";
            return group;
        }

        private static string RegBranchDesc(string fileName)
        {
            string n = fileName.ToLowerInvariant();
            if (n.StartsWith("hklm_run_wow64")) return "HKLM 32 位兼容分支（WOW64）启动项";
            if (n.StartsWith("hklm_run")) return "HKLM 本机启动项";
            if (n.StartsWith("hkcu_run")) return "HKCU 当前用户启动项";
            if (n.StartsWith("hklm_") && n.Contains("环境变量")) return "HKLM 系统环境变量";
            if (n.StartsWith("hkcu_") && n.Contains("环境变量")) return "HKCU 用户环境变量";
            return "注册表导出文件";
        }

        // FR-2：扫描备份目录，返回文件级叶子（检测 UI 与还原执行共用，保证一致）
        private static List<RestoreOption> BuildRestoreLeaves(string dir)
        {
            List<RestoreOption> leaves = new List<RestoreOption>();

            // drivers：02_驱动包 下每个子目录一个叶子（desc 含 INF 数）
            string d2 = Path.Combine(dir, "02_驱动包");
            bool driverFound = false;
            if (Directory.Exists(d2))
            {
                string[] subs = Directory.GetDirectories(d2);
                Array.Sort(subs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < subs.Length; i++)
                {
                    string folder = subs[i];
                    int inf = CountFiles(folder, "*.inf");
                    if (inf > 0) driverFound = true;
                    leaves.Add(RLeaf("drivers", "drivers:" + Path.GetFileName(folder), Path.GetFileName(folder),
                        inf > 0 ? (inf + " 个 INF 驱动，安装时对该目录执行 pnputil /add-driver /subdirs /install")
                                : "该目录未找到 INF 文件",
                        folder, inf > 0, true));
                }
            }
            if (!driverFound)
                leaves.Add(RLeaf("drivers", "drivers:__none__", "（未检测到驱动目录）",
                    "未找到 02_驱动包 下含 INF 的驱动子目录", d2, false, true));

            // hosts：hosts.txt 单项
            string hosts = Path.Combine(Path.Combine(dir, "04_网络配置"), "hosts.txt");
            bool hasHosts = File.Exists(hosts);
            leaves.Add(RLeaf("hosts", "hosts", "hosts.txt",
                hasHosts ? "覆盖回系统 hosts（原文件先导出到回滚目录）" : "未找到 04_网络配置\\hosts.txt",
                hosts, hasHosts, true));

            // wifi：WiFi配置 下每个 xml 一个叶子
            string wdir = Path.Combine(Path.Combine(dir, "04_网络配置"), "WiFi配置");
            string[] xmls = new string[0];
            if (Directory.Exists(wdir))
            {
                xmls = Directory.GetFiles(wdir, "*.xml");
                if (xmls.Length == 0) xmls = Directory.GetFiles(wdir, "*.xml", SearchOption.AllDirectories);
                Array.Sort(xmls, StringComparer.OrdinalIgnoreCase);
            }
            if (xmls.Length > 0)
            {
                for (int i = 0; i < xmls.Length; i++)
                    leaves.Add(RLeaf("wifi", "wifi:" + Path.GetFileName(xmls[i]), Path.GetFileName(xmls[i]),
                        "WiFi 配置 XML，导入到所有用户（user=all）", xmls[i], true, true));
            }
            else
            {
                leaves.Add(RLeaf("wifi", "wifi:__none__", "（未检测到 WiFi 配置）",
                    "未找到 WiFi配置 目录下的 *.xml", wdir, false, true));
            }

            // registry：05_注册表 下每个 .reg 一个叶子
            string rdir = Path.Combine(dir, "05_注册表");
            string[] regs = new string[0];
            if (Directory.Exists(rdir))
            {
                regs = Directory.GetFiles(rdir, "*.reg");
                if (regs.Length == 0) regs = Directory.GetFiles(rdir, "*.reg", SearchOption.AllDirectories);
                Array.Sort(regs, StringComparer.OrdinalIgnoreCase);
            }
            if (regs.Length > 0)
            {
                for (int i = 0; i < regs.Length; i++)
                {
                    string fn = Path.GetFileName(regs[i]);
                    leaves.Add(RLeaf("registry", "registry:" + fn, fn, RegBranchDesc(fn), regs[i], true, true));
                }
            }
            else
            {
                leaves.Add(RLeaf("registry", "registry:__none__", "（未检测到 .reg 文件）",
                    "未找到 05_注册表 下的 .reg 文件", rdir, false, true));
            }

            // network：netsh 接口配置单项，默认不勾
            string dump = Path.Combine(Path.Combine(dir, "04_网络配置"), "netsh接口配置.txt");
            bool hasDump = File.Exists(dump);
            leaves.Add(RLeaf("network", "network", "netsh接口配置.txt",
                hasDump ? "导入 netsh 接口配置（会覆盖当前 IP / DNS）" : "未找到 netsh接口配置.txt",
                dump, hasDump, false));

            return leaves;
        }

        private static readonly string[] RestoreGroupOrder = new string[] { "drivers", "hosts", "wifi", "registry", "network" };

        private static string GroupText(string group, int total, int avail, int on)
        {
            string name = RestoreGroupName(group);
            if (avail == 0) return name + "（未检测到可用内容）";
            if (on == 0) return name + "（" + total + " 项 · 未选）";
            if (on >= avail) return name + "（" + avail + " 项可用 / 共 " + total + " 项）";
            return name + "（已选 " + on + "/" + avail + " 项 · 部分）";
        }

        // 扫描备份目录，识别可以自动还原的内容
        private void ScanRestore()
        {
            ScanRestore(false);
        }

        private void ScanRestore(bool silent)
        {
            if (_rTree == null || _rDirBox == null) return;
            string dir = _rDirBox.Text.Trim();
            _treeSync = true;
            _rTree.BeginUpdate();
            _rTree.Nodes.Clear();
            if (dir.Length == 0 || !Directory.Exists(dir))
            {
                _rTree.EndUpdate();
                _treeSync = false;
                _rHint.Text = "还没有选择有效的备份目录，点「选择目录…」选一个「重装备份_*」目录";
                return;
            }

            List<RestoreOption> leaves = BuildRestoreLeaves(dir);
            int availTotal = 0;
            for (int g = 0; g < RestoreGroupOrder.Length; g++)
            {
                string group = RestoreGroupOrder[g];
                List<RestoreOption> groupLeaves = new List<RestoreOption>();
                for (int i = 0; i < leaves.Count; i++)
                    if (leaves[i].Group == group) groupLeaves.Add(leaves[i]);

                int avail = 0, on = 0;
                for (int i = 0; i < groupLeaves.Count; i++)
                {
                    if (groupLeaves[i].Available)
                    {
                        avail++;
                        if (groupLeaves[i].DefaultOn) on++;
                    }
                }
                availTotal += avail;

                TreeNode gn = new TreeNode(GroupText(group, groupLeaves.Count, avail, on));
                gn.Tag = group;
                for (int i = 0; i < groupLeaves.Count; i++)
                {
                    RestoreOption o = groupLeaves[i];
                    TreeNode ln = new TreeNode(o.Name + "   —   " + o.Desc);
                    ln.Tag = o;
                    if (!o.Available) ln.ForeColor = Fusion.Pal.Sub;
                    ln.Checked = o.Available && o.DefaultOn;
                    gn.Nodes.Add(ln);
                }
                gn.Checked = avail > 0 && on == avail;
                gn.Expand();
                _rTree.Nodes.Add(gn);
            }
            _rTree.EndUpdate();
            _treeSync = false;

            if (availTotal > 0)
            {
                _rHint.Text = "已检测到 " + availTotal + " 个可还原文件/目录（按分组勾选，组节点可全选）";
                if (!silent) _status.Text = "检测完成 · " + dir;
            }
            else
            {
                _rHint.Text = "该目录没有检测到可自动还原的内容，请确认选的是「一键备份」生成的目录";
                if (!silent) _status.Text = "未检测到可还原内容 · " + dir;
            }
        }

        // 组节点 / 叶子联动（_treeSync 防止递归事件）
        private void RTreeAfterCheck(object sender, TreeViewEventArgs e)
        {
            if (_treeSync) return;
            TreeNode node = e.Node;
            RestoreOption leaf = node.Tag as RestoreOption;
            if (leaf != null)
            {
                if (!leaf.Available && node.Checked)
                {
                    _treeSync = true;
                    node.Checked = false;
                    _treeSync = false;
                    return;
                }
                RefreshGroupState(node.Parent);
                return;
            }
            string group = node.Tag as string;
            if (group != null)
            {
                _treeSync = true;
                try
                {
                    for (int i = 0; i < node.Nodes.Count; i++)
                    {
                        RestoreOption o = node.Nodes[i].Tag as RestoreOption;
                        if (o != null && o.Available) node.Nodes[i].Checked = node.Checked;
                    }
                }
                finally { _treeSync = false; }
                RefreshGroupState(node);
            }
        }

        private void RefreshGroupState(TreeNode groupNode)
        {
            if (groupNode == null) return;
            int total = groupNode.Nodes.Count;
            int avail = 0, on = 0;
            for (int i = 0; i < total; i++)
            {
                RestoreOption o = groupNode.Nodes[i].Tag as RestoreOption;
                if (o == null || !o.Available) continue;
                avail++;
                if (groupNode.Nodes[i].Checked) on++;
            }
            string group = groupNode.Tag as string;
            _treeSync = true;
            try { groupNode.Checked = avail > 0 && on == avail; }
            finally { _treeSync = false; }
            if (group != null) groupNode.Text = GroupText(group, total, avail, on);
        }

        private void StartRestore()
        {
            if (_rBusy == 1) { Fusion.Dlg.Show(this, "还原正在进行中，请等待当前任务结束。", PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string dir = _rDirBox == null ? "" : _rDirBox.Text.Trim();
            if (dir.Length == 0 || !Directory.Exists(dir))
            {
                Fusion.Dlg.Show(this, "请先选择有效的备份目录，并点「检测」。", PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            List<string> leafIds = new List<string>();
            List<string> names = new List<string>();
            if (_rTree != null)
            {
                for (int g = 0; g < _rTree.Nodes.Count; g++)
                {
                    TreeNode gn = _rTree.Nodes[g];
                    for (int i = 0; i < gn.Nodes.Count; i++)
                    {
                        TreeNode ln = gn.Nodes[i];
                        RestoreOption o = ln.Tag as RestoreOption;
                        if (o != null && o.Available && ln.Checked)
                        {
                            leafIds.Add(o.LeafId);
                            names.Add(RestoreGroupName(o.Group) + " · " + o.Name);
                        }
                    }
                }
            }
            if (leafIds.Count == 0)
            {
                Fusion.Dlg.Show(this, "至少勾选一个文件级还原项（不可用的项目会置灰并显示原因，先点「检测」）。", PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!Fusion.Sys.IsAdmin)
            {
                if (Fusion.Dlg.Show(this, "当前不是管理员权限，驱动安装、hosts 覆盖、注册表导入都会失败。\r\n\r\n建议关闭程序后右键「以管理员身份运行」。\r\n仍然继续吗？",
                    PageTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            string msg = "即将把以下 " + leafIds.Count + " 项写入当前系统：\r\n\r\n" +
                string.Join("\r\n", names.ToArray()) +
                "\r\n\r\n来源备份：" + dir +
                "\r\n\r\n还原前会自动把当前 hosts / 网卡配置 / 注册表关键项导出到回滚目录，可手工回滚。\r\n\r\n确定开始还原吗？";
            if (Fusion.Dlg.Show(this, msg, PageTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            _rBusy = 1;
            _cancelRestore = 0;
            _rStart.Enabled = false;
            _rCancel.Enabled = true;
            _rLog.Text = "";
            LogRestore("备份目录：" + dir);
            LogRestore("还原叶子：" + string.Join("、", names.ToArray()));
            string[] arr = leafIds.ToArray();
            Fusion.Async2.Run(this, delegate { RestoreWorker(dir, arr); }, delegate
            {
                _rBusy = 0;
                _rStart.Enabled = true;
                _rCancel.Enabled = false;
            });
        }

        private void CancelRestore()
        {
            if (_rBusy != 1) return;
            if (Fusion.Dlg.Show(this, "取消还原？\r\n\r\n当前项目执行完就停止，已经还原的内容需要到回滚目录手工恢复。",
                PageTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            _cancelRestore = 1;
            _rCancel.Enabled = false;
            LogRestore("已请求取消：当前项目结束后停止");
            _status.Text = "正在取消还原…";
        }

        private void LogRestore(string s)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (_rLog == null || _rLog.IsDisposed) return;
                    _rLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + "\r\n");
                });
            }
            catch { }
        }

        // 还原前快照：把当前 hosts / 网卡配置 / 注册表关键项导出，便于回滚
        private void ExportRollback(string dir)
        {
            EnsureDir(dir);
            string nd = Path.Combine(dir, "网络配置");
            string rd = Path.Combine(dir, "注册表");
            EnsureDir(nd);
            EnsureDir(rd);
            try
            {
                string hosts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers\\etc\\hosts");
                if (File.Exists(hosts)) File.Copy(hosts, Path.Combine(nd, "hosts.txt"), true);
            }
            catch { }
            WriteText(Path.Combine(nd, "netsh接口配置.txt"), RunTool("cmd.exe", "/c netsh -c interface dump", 60000));
            WriteText(Path.Combine(nd, "ipconfig_all.txt"), RunTool("ipconfig.exe", "/all", 60000));
            RegExport("HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", Path.Combine(rd, "HKLM_Run.reg"));
            RegExport("HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Run", Path.Combine(rd, "HKLM_Run_WOW64.reg"));
            RegExport("HKCU\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", Path.Combine(rd, "HKCU_Run.reg"));
            RegExport("HKLM\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Environment", Path.Combine(rd, "HKLM_环境变量.reg"));
            RegExport("HKCU\\Environment", Path.Combine(rd, "HKCU_环境变量.reg"));
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 还原前回滚快照");
            sb.AppendLine("");
            sb.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("本目录是执行「一键还原」之前自动导出的当前系统状态，用于回滚。");
            sb.AppendLine("");
            sb.AppendLine("## 回滚 hosts");
            sb.AppendLine("把 网络配置\\hosts.txt 覆盖回 C:\\Windows\\System32\\drivers\\etc\\hosts");
            sb.AppendLine("");
            sb.AppendLine("## 回滚网络");
            sb.AppendLine("netsh -f \"" + Path.Combine(nd, "netsh接口配置.txt") + "\"");
            sb.AppendLine("（或按 网络配置\\ipconfig_all.txt 手工填回 IP / DNS）");
            sb.AppendLine("");
            sb.AppendLine("## 回滚注册表");
            sb.AppendLine("双击 注册表 目录下对应的 .reg 文件导入，或执行：");
            sb.AppendLine("reg import \"注册表\\HKLM_Run.reg\"");
            WriteText(Path.Combine(dir, "回滚说明.md"), sb.ToString());
        }

        // items 为叶子 id（drivers:<目录> / wifi:<文件> / registry:<文件> / hosts / network）；
        // 兼容旧的大类 id（drivers/hosts/wifi/registry/network）：匹配该组全部可用叶子
        private void RestoreWorker(string dir, string[] items)
        {
            List<string> ok = new List<string>();
            List<string> bad = new List<string>();
            try
            {
                string rollback = Path.Combine(_dataDir, "还原回滚_" + Environment.MachineName + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                LogRestore("▶ 导出还原前快照（可回滚）");
                ExportRollback(rollback);
                LogRestore("  回滚目录：" + rollback);

                // 解析本次选中的叶子（检测扫描与执行共用 BuildRestoreLeaves）
                HashSet<string> reqIds = new HashSet<string>();
                HashSet<string> reqGroups = new HashSet<string>();
                for (int i = 0; i < items.Length; i++)
                {
                    string id = items[i];
                    if (id == "drivers" || id == "hosts" || id == "wifi" || id == "registry" || id == "network")
                        reqGroups.Add(id);
                    else
                        reqIds.Add(id);
                }
                List<RestoreOption> all = BuildRestoreLeaves(dir);
                List<RestoreOption> targets = new List<RestoreOption>();
                for (int i = 0; i < all.Count; i++)
                {
                    RestoreOption o = all[i];
                    if (!o.Available) continue;
                    if (reqIds.Contains(o.LeafId) || reqGroups.Contains(o.Group)) targets.Add(o);
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    if (_cancelRestore != 0) { LogRestore("已取消，停止后续还原项目"); break; }
                    RestoreOption o = targets[i];
                    string label = RestoreGroupName(o.Group) + " · " + o.Name;
                    string outp;
                    int code;
                    try
                    {
                        if (o.Group == "drivers")
                        {
                            LogRestore("▶ 安装驱动目录：" + o.Name + "（pnputil，可能较慢）");
                            string pat = Path.Combine(o.FilePath, "*.inf");
                            code = RunToolCode("pnputil.exe", "/add-driver \"" + pat + "\" /subdirs /install", 1800000, out outp);
                            if (code == 0) { ok.Add(label); LogRestore("  完成：" + o.Name); }
                            else { bad.Add(label + "：" + FirstLine(outp)); LogRestore("  返回 " + code + "：" + FirstLine(outp)); }
                        }
                        else if (o.Group == "hosts")
                        {
                            LogRestore("▶ 还原 hosts");
                            string dst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers\\etc\\hosts");
                            File.Copy(o.FilePath, dst, true);
                            ok.Add(label);
                            LogRestore("  已覆盖 " + dst);
                        }
                        else if (o.Group == "wifi")
                        {
                            LogRestore("▶ 导入 WiFi 配置：" + o.Name);
                            code = RunToolCode("netsh.exe", "wlan add profile filename=\"" + o.FilePath + "\" user=all", 60000, out outp);
                            if (code == 0) { ok.Add(label); LogRestore("  已导入 " + o.Name); }
                            else { bad.Add(label + "：" + FirstLine(outp)); LogRestore("  失败：" + FirstLine(outp)); }
                        }
                        else if (o.Group == "registry")
                        {
                            LogRestore("▶ 导入注册表文件：" + o.Name);
                            code = RunToolCode("reg.exe", "import \"" + o.FilePath + "\"", 60000, out outp);
                            if (code == 0) { ok.Add(label); LogRestore("  已导入 " + o.Name); }
                            else { bad.Add(label + "：" + FirstLine(outp)); LogRestore("  失败：" + FirstLine(outp)); }
                        }
                        else if (o.Group == "network")
                        {
                            LogRestore("▶ 导入网络接口配置（netsh）");
                            code = RunToolCode("netsh.exe", "-f \"" + o.FilePath + "\"", 120000, out outp);
                            if (code == 0) { ok.Add(label); LogRestore("  已导入接口配置"); }
                            else { bad.Add(label + "：" + FirstLine(outp)); LogRestore("  失败：" + FirstLine(outp)); }
                        }
                    }
                    catch (Exception ex)
                    {
                        bad.Add(label + "：" + ex.Message);
                        LogRestore("  失败：" + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                bad.Add("还原异常：" + ex.Message);
                LogRestore("还原失败：" + ex.Message);
            }

            string line = _cancelRestore != 0
                ? ("已取消：成功 " + ok.Count + " 项，失败 " + bad.Count + " 项")
                : ("还原结束：成功 " + ok.Count + " 项，失败 " + bad.Count + " 项");
            LogRestore(line);
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    _status.Text = line;
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine(line);
                    if (ok.Count > 0) sb.AppendLine("\r\n已完成：" + string.Join("、", ok.ToArray()));
                    if (bad.Count > 0) sb.AppendLine("\r\n需处理：\r\n" + string.Join("\r\n", bad.ToArray()));
                    sb.AppendLine("\r\n提示：驱动安装完建议重启一次；软件、共享、打印机请按「还原方案」继续手工恢复。");
                    Fusion.Dlg.Show(this, sb.ToString(), PageTitle, MessageBoxButtons.OK, bad.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                });
            }
            catch { }
            _cancelRestore = 0;
        }

        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "无输出";
            string[] lines = s.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.Length > 0) return t.Length > 200 ? t.Substring(0, 200) : t;
            }
            return "无输出";
        }

        // ---- 备份记录 ----
        private void BuildHistoryPage()
        {
            Panel card = NewCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(2);
            _content.Controls.Add(card);

            _history = new ListView();
            _history.Dock = DockStyle.Fill;
            _history.BorderStyle = BorderStyle.None;
            _history.BackColor = Fusion.Pal.Card;
            _history.ForeColor = Fusion.Pal.Text;
            _history.Font = FBody;
            _history.View = View.Details;
            _history.FullRowSelect = true;
            _history.HideSelection = false;
            _history.Columns.Add("备份目录", 280);
            _history.Columns.Add("生成时间", 140);
            _history.Columns.Add("完整路径", 460);
            _history.DoubleClick += delegate { OpenSelectedHistory(); };
            card.Controls.Add(_history);

            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 40;
            bar.BackColor = Fusion.Pal.Card;
            card.Controls.Add(bar);

            GButton refresh = new GButton("刷新");
            refresh.SetBounds(10, 6, 76, 28);
            refresh.Click += delegate { LoadHistory(); };
            bar.Controls.Add(refresh);

            GButton open = new GButton("打开选中目录");
            open.SetBounds(92, 6, 118, 28);
            open.Click += delegate { OpenSelectedHistory(); };
            bar.Controls.Add(open);

            Label tip = new Label();
            tip.Text = "列出默认位置与自定义位置下生成的备份目录（双击打开）";
            tip.AutoSize = true;
            tip.Font = FSmall;
            tip.ForeColor = Fusion.Pal.Sub;
            tip.SetBounds(222, 12, 420, 20);
            bar.Controls.Add(tip);

            LoadHistory();
        }

        private void LoadHistory()
        {
            if (_history == null) return;
            _history.Items.Clear();
            try
            {
                List<DirectoryInfo> dirs = new List<DirectoryInfo>();
                List<string> roots = new List<string>();
                roots.Add(_dataDir);
                string custom = BackupBaseDir();
                if (!string.Equals(custom.TrimEnd('\\'), _dataDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    roots.Add(custom);
                foreach (string root in roots)
                {
                    if (!Directory.Exists(root)) continue;
                    try { dirs.AddRange(new DirectoryInfo(root).GetDirectories("重装备份_*")); }
                    catch { }
                }
                dirs.Sort(delegate(DirectoryInfo a, DirectoryInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
                for (int i = 0; i < dirs.Count; i++)
                {
                    ListViewItem it = new ListViewItem(dirs[i].Name);
                    it.SubItems.Add(dirs[i].LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
                    it.SubItems.Add(dirs[i].FullName);
                    it.Tag = dirs[i].FullName;
                    _history.Items.Add(it);
                }
            }
            catch { }
            if (_history.Items.Count == 0)
            {
                ListViewItem it = new ListViewItem("（还没有备份记录）");
                it.SubItems.Add("-");
                it.SubItems.Add("去「一键备份」跑一次");
                _history.Items.Add(it);
            }
        }

        private void OpenSelectedHistory()
        {
            if (_history == null || _history.SelectedItems.Count == 0) return;
            object p = _history.SelectedItems[0].Tag;
            if (p == null) return;
            OpenFolder(p.ToString());
        }

        private void OpenFolder(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                Fusion.Dlg.Show(this, "打开目录失败：" + ex.Message, PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ==================== 备份执行 ====================
        // 旧签名兼容：无子项参数时按各大类全部子项执行
        private void BackupWorker(string dir, string[] items)
        {
            BackupWorker(dir, items, null);
        }

        private void BackupWorker(string dir, string[] items, Dictionary<string, List<string>> subs)
        {
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string d1 = Path.Combine(dir, "01_系统信息");
                string d2 = Path.Combine(dir, "02_驱动包");
                string d3 = Path.Combine(dir, "03_软件清单");
                string d4 = Path.Combine(dir, "04_网络配置");
                string d5 = Path.Combine(dir, "05_注册表");
                string d6 = Path.Combine(dir, "06_用户资料清单");
                string d7 = Path.Combine(dir, "07_激活信息");
                string d8 = Path.Combine(dir, "08_共享与打印");
                string d9 = Path.Combine(dir, "09_计划任务与服务");
                // 目录按需创建：未选子项不产生空目录占位

                List<string> summary = new List<string>();
                List<string> failed = new List<string>();

                // 子项是否执行：subs 缺省 / 该组缺失 / 空列表时按全选（兼容旧请求）
                System.Func<string, string, bool> subOn = delegate(string group, string sub)
                {
                    if (subs == null) return true;
                    List<string> list;
                    if (!subs.TryGetValue(group, out list) || list == null || list.Count == 0) return true;
                    return list.Contains(sub);
                };

                // 单个子项落盘的统一封装：成功计入 okNames，异常计入 failed
                System.Action<List<string>, List<string>, string, string, string, Func<string>> backupOne =
                    delegate(List<string> okNames, List<string> failedList, string group, string subName, string file, Func<string> build)
                    {
                        try
                        {
                            WriteText(file, build());
                            okNames.Add(subName);
                            LogLine("  已生成 " + Path.GetFileName(file));
                        }
                        catch (Exception ex)
                        {
                            failedList.Add(group + " - " + subName + "：" + ex.Message);
                            LogLine("  " + subName + " 失败：" + ex.Message);
                        }
                    };

                System.Func<string, int> subTotal = delegate(string group)
                {
                    BackupOption oo = FindOption(group);
                    return oo == null ? 0 : oo.Subs.Count;
                };

                for (int i = 0; i < items.Length; i++)
                {
                    if (_cancelBackup != 0)
                    {
                        LogLine("已取消，停止后续备份项目");
                        break;
                    }
                    string k = items[i];
                    if (k == "system")
                    {
                        LogLine("▶ 采集系统信息");
                        List<string> okNames = new List<string>();
                        if (subOn(k, "os"))
                            backupOne(okNames, failed, "系统信息", "系统版本", Path.Combine(d1, "系统版本.txt"), BuildSysVersion);
                        if (subOn(k, "host"))
                            backupOne(okNames, failed, "系统信息", "主机与域", Path.Combine(d1, "主机与域.txt"), BuildHostInfo);
                        if (subOn(k, "hardware"))
                            backupOne(okNames, failed, "系统信息", "硬件概要", Path.Combine(d1, "硬件概要.txt"), BuildHardwareInfo);
                        if (subOn(k, "disk"))
                            backupOne(okNames, failed, "系统信息", "磁盘分区", Path.Combine(d1, "磁盘分区.txt"), BuildDiskInfo);
                        if (subOn(k, "hotfix"))
                            backupOne(okNames, failed, "系统信息", "补丁列表", Path.Combine(d1, "补丁列表.csv"), BuildHotfixCsv);
                        if (okNames.Count > 0)
                            summary.Add("系统信息：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项）");
                    }
                    else if (k == "drivers")
                    {
                        List<string> okNames = new List<string>();
                        bool wantThird = subOn(k, "thirdparty");
                        bool wantLog = subOn(k, "log");
                        string outp = null;
                        if (wantThird)
                        {
                            LogLine("▶ 导出第三方驱动包（pnputil，可能较慢）");
                            EnsureDir(d2);
                            outp = RunTool("pnputil.exe", "/export-driver * \"" + d2 + "\"", 1200000);
                            int n = Directory.Exists(d2) ? Directory.GetDirectories(d2).Length : 0;
                            if (n == 0)
                            {
                                LogLine("  pnputil 未导出，尝试 DISM 兜底");
                                RunTool("dism.exe", "/online /export-driver /destination:\"" + d2 + "\"", 1800000);
                                n = Directory.Exists(d2) ? Directory.GetDirectories(d2).Length : 0;
                            }
                            if (n > 0) { okNames.Add("第三方驱动包（" + n + " 个目录）"); LogLine("  已导出 " + n + " 个驱动目录"); }
                            else { failed.Add("驱动包 - 第三方驱动包：未导出任何驱动（可能需要管理员权限）"); LogLine("  未导出任何驱动"); }
                        }
                        if (wantLog)
                        {
                            // 未导出驱动时，用 enum-drivers 输出作为清单日志
                            if (string.IsNullOrEmpty(outp))
                            {
                                LogLine("▶ 导出驱动日志（pnputil /enum-drivers）");
                                outp = RunTool("pnputil.exe", "/enum-drivers", 120000);
                            }
                            backupOne(okNames, failed, "驱动包", "导出日志", Path.Combine(d2, "导出日志.txt"), delegate { return outp; });
                        }
                        if (okNames.Count > 0)
                            summary.Add("驱动包：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项）");
                    }
                    else if (k == "software")
                    {
                        LogLine("▶ 导出软件清单");
                        List<string> okNames = new List<string>();
                        if (subOn(k, "csv"))
                        {
                            backupOne(okNames, failed, "软件清单", "已安装软件 CSV", Path.Combine(d3, "已安装软件.csv"), delegate
                            {
                                List<string[]> rows = ReadSoftware();
                                StringBuilder sb = new StringBuilder();
                                sb.AppendLine("名称,版本,发布者,安装日期,安装位置");
                                for (int j = 0; j < rows.Count; j++)
                                    sb.AppendLine(Csv(rows[j]));
                                LogLine("  已导出 " + rows.Count + " 个软件");
                                return sb.ToString();
                            });
                        }
                        if (subOn(k, "winget"))
                        {
                            backupOne(okNames, failed, "软件清单", "winget 清单", Path.Combine(d3, "winget清单.txt"), delegate
                            {
                                string outp = RunTool("winget.exe", "list --accept-source-agreements", 120000);
                                return "# winget list 导出时间 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n" + outp;
                            });
                        }
                        if (okNames.Count > 0)
                            summary.Add("软件清单：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项）");
                    }
                    else if (k == "network")
                    {
                        LogLine("▶ 导出网络配置");
                        List<string> okNames = new List<string>();
                        if (subOn(k, "ipconfig"))
                        {
                            try
                            {
                                WriteText(Path.Combine(d4, "ipconfig_all.txt"), RunTool("ipconfig.exe", "/all", 60000));
                                WriteText(Path.Combine(d4, "路由表.txt"), RunTool("cmd.exe", "/c route print", 60000));
                                WriteText(Path.Combine(d4, "netsh接口配置.txt"), RunTool("cmd.exe", "/c netsh -c interface dump", 60000));
                                WriteText(Path.Combine(d4, "ARP表.txt"), RunTool("cmd.exe", "/c arp -a", 30000));
                                okNames.Add("接口与路由");
                                LogLine("  已生成 ipconfig_all / 路由表 / netsh接口配置 / ARP表");
                            }
                            catch (Exception ex) { failed.Add("网络配置 - 接口与路由：" + ex.Message); LogLine("  失败：" + ex.Message); }
                        }
                        if (subOn(k, "wifi"))
                        {
                            try
                            {
                                string wdir = Path.Combine(d4, "WiFi配置");
                                EnsureDir(wdir);
                                string wout = RunTool("cmd.exe", "/c netsh wlan export profile folder=\"" + wdir + "\" key=clear", 120000);
                                WriteText(Path.Combine(d4, "WiFi导出.txt"), wout);
                                okNames.Add("WiFi 配置");
                                LogLine("  已导出 WiFi 配置到 WiFi配置 目录");
                            }
                            catch (Exception ex) { failed.Add("网络配置 - WiFi：" + ex.Message); LogLine("  失败：" + ex.Message); }
                        }
                        if (subOn(k, "hosts"))
                        {
                            try
                            {
                                string hosts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers\\etc\\hosts");
                                if (File.Exists(hosts)) File.Copy(hosts, Path.Combine(d4, "hosts.txt"), true);
                                else WriteText(Path.Combine(d4, "hosts.txt"), "# 未找到系统 hosts 文件\r\n");
                                okNames.Add("hosts");
                                LogLine("  已复制 hosts");
                            }
                            catch (Exception ex) { failed.Add("网络配置 - hosts：" + ex.Message); LogLine("  失败：" + ex.Message); }
                        }
                        if (subOn(k, "drives"))
                            backupOne(okNames, failed, "网络配置", "映射驱动器", Path.Combine(d4, "映射驱动器.txt"),
                                delegate { return RunTool("cmd.exe", "/c net use", 30000); });
                        if (subOn(k, "proxy"))
                            backupOne(okNames, failed, "网络配置", "代理设置", Path.Combine(d4, "代理设置.txt"), BuildProxyText);
                        if (okNames.Count > 0)
                            summary.Add("网络配置：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项）");
                    }
                    else if (k == "registry")
                    {
                        LogLine("▶ 导出注册表关键项");
                        EnsureDir(d5);
                        List<string> okNames = new List<string>();
                        // id / 显示名 / 注册表键 / 文件名
                        string[][] regDefs = new string[][] {
                            new string[] { "run-hklm", "HKLM 启动项", "HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", "HKLM_Run.reg" },
                            new string[] { "run-wow64", "HKLM 启动项(WOW64)", "HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Run", "HKLM_Run_WOW64.reg" },
                            new string[] { "run-hkcu", "HKCU 启动项", "HKCU\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", "HKCU_Run.reg" },
                            new string[] { "env-hklm", "系统环境变量", "HKLM\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Environment", "HKLM_环境变量.reg" },
                            new string[] { "env-hkcu", "用户环境变量", "HKCU\\Environment", "HKCU_环境变量.reg" }
                        };
                        for (int r = 0; r < regDefs.Length; r++)
                        {
                            if (!subOn(k, regDefs[r][0])) continue;
                            string file = Path.Combine(d5, regDefs[r][3]);
                            if (RegExport(regDefs[r][2], file))
                            {
                                okNames.Add(regDefs[r][1]);
                                LogLine("  已导出 " + regDefs[r][3]);
                            }
                            else
                            {
                                failed.Add("注册表 - " + regDefs[r][1] + "：导出失败");
                                LogLine("  " + regDefs[r][3] + " 导出失败");
                            }
                        }
                        if (okNames.Count > 0)
                            summary.Add("注册表：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 个分支）");
                    }
                    else if (k == "users")
                    {
                        LogLine("▶ 统计用户资料");
                        List<string> okNames = new List<string>();
                        string[][] userDefs = new string[][] {
                            new string[] { "desktop", "桌面", "桌面.txt" },
                            new string[] { "documents", "文档", "文档.txt" },
                            new string[] { "pictures", "图片", "图片.txt" },
                            new string[] { "downloads", "下载", "下载.txt" },
                            new string[] { "favorites", "收藏夹", "收藏夹.txt" }
                        };
                        for (int u = 0; u < userDefs.Length; u++)
                        {
                            if (!subOn(k, userDefs[u][0])) continue;
                            string subName = userDefs[u][1];
                            string file = Path.Combine(d6, userDefs[u][2]);
                            backupOne(okNames, failed, "用户资料", subName, file,
                                delegate { return BuildUserFolderText(userDefs[u][0], subName); });
                        }
                        if (okNames.Count > 0)
                            summary.Add("用户资料：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项，仅统计需手工复制）");
                    }
                    else if (k == "activation")
                    {
                        LogLine("▶ 采集激活信息");
                        List<string> okNames = new List<string>();
                        if (subOn(k, "dli"))
                            backupOne(okNames, failed, "激活信息", "激活状态", Path.Combine(d7, "Windows激活状态.txt"),
                                delegate { return RunTool("cmd.exe", "/c cscript //nologo %windir%\\system32\\slmgr.vbs /dli", 60000); });
                        if (subOn(k, "dlv"))
                            backupOne(okNames, failed, "激活信息", "激活详情", Path.Combine(d7, "Windows激活详情.txt"),
                                delegate { return RunTool("cmd.exe", "/c cscript //nologo %windir%\\system32\\slmgr.vbs /dlv", 60000); });
                        if (subOn(k, "oem"))
                            backupOne(okNames, failed, "激活信息", "OEM 密钥", Path.Combine(d7, "OEM密钥.txt"), BuildOemKeyText);
                        if (okNames.Count > 0)
                            summary.Add("激活信息：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项）");
                    }
                    else if (k == "shares")
                    {
                        LogLine("▶ 导出共享与权限");
                        List<string> okNames = new List<string>();
                        if (subOn(k, "list"))
                            backupOne(okNames, failed, "共享与权限", "共享列表", Path.Combine(d8, "共享清单.txt"), BuildShareList);
                        if (subOn(k, "perm"))
                            backupOne(okNames, failed, "共享与权限", "共享权限", Path.Combine(d8, "共享权限.txt"), BuildSharePerm);
                        if (subOn(k, "sessions"))
                            backupOne(okNames, failed, "共享与权限", "连接会话", Path.Combine(d8, "连接会话.txt"), BuildShareSessions);
                        if (okNames.Count > 0)
                            summary.Add("共享与权限：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项）");
                    }
                    else if (k == "printers")
                    {
                        LogLine("▶ 导出打印机清单");
                        List<string> okNames = new List<string>();
                        if (subOn(k, "printers"))
                            backupOne(okNames, failed, "打印机清单", "打印机清单", Path.Combine(d8, "打印机清单.txt"), BuildPrinterList);
                        if (subOn(k, "ports"))
                            backupOne(okNames, failed, "打印机清单", "打印机端口", Path.Combine(d8, "打印机端口.txt"), BuildPrinterPorts);
                        if (subOn(k, "drivers"))
                            backupOne(okNames, failed, "打印机清单", "打印机驱动", Path.Combine(d8, "打印机驱动.txt"), BuildPrinterDrivers);
                        if (okNames.Count > 0)
                            summary.Add("打印机清单：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项）");
                    }
                    else if (k == "tasks")
                    {
                        LogLine("▶ 导出计划任务与服务");
                        List<string> okNames = new List<string>();
                        if (subOn(k, "tasks"))
                            backupOne(okNames, failed, "计划任务与服务", "计划任务", Path.Combine(d9, "计划任务.csv"),
                                delegate { return RunTool("schtasks.exe", "/query /fo CSV /v", 120000); });
                        if (subOn(k, "services"))
                            backupOne(okNames, failed, "计划任务与服务", "自启服务", Path.Combine(d9, "自启服务.txt"),
                                delegate { return RunTool("cmd.exe", "/c sc query type= service state= all", 60000); });
                        if (subOn(k, "startup"))
                            backupOne(okNames, failed, "计划任务与服务", "启动项", Path.Combine(d9, "启动项.txt"), BuildStartupText);
                        if (okNames.Count > 0)
                            summary.Add("计划任务与服务：" + string.Join("、", okNames.ToArray()) + "（" + okNames.Count + "/" + subTotal(k) + " 项）");
                    }
                }

                if (_cancelBackup != 0)
                {
                    LogLine("备份已取消，等待删除本次已备份的目录…");
                    return;
                }

                LogLine("▶ 生成备份清单与还原说明");
                WriteText(Path.Combine(dir, "重装备份清单.md"), BuildManifest(dir, summary, failed));
                WriteText(Path.Combine(dir, "还原说明.md"), BuildRestoreDoc(dir));

                LogLine("备份完成：" + dir);
                int files = 0;
                try { files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length; } catch { }
                LogLine("文件数：" + files);

                try
                {
                    string summaryText = string.Join("\r\n", summary.ToArray());
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed)
                        {
                            string msg = "备份完成。\r\n\r\n目录：" + dir + "\r\n文件数：" + files +
                                (summary.Count > 0 ? "\r\n\r\n已按子项备份：\r\n" + summaryText : "") +
                                (failed.Count > 0 ? "\r\n\r\n需人工处理：" + failed.Count + " 项（见清单）" : "");
                            Fusion.Dlg.Show(this, msg,
                                PageTitle, MessageBoxButtons.OK, failed.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                        }
                    });
                }
                catch { }
            }
            catch (Exception ex)
            {
                LogLine("备份失败：" + ex.Message);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed) Fusion.Dlg.Show(this, "备份失败：\r\n" + ex.Message, PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                }
                catch { }
            }
        }

        // ---- 采集辅助 ----
        private static void EnsureDir(string d)
        {
            try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); } catch { }
        }

        private static void WriteText(string path, string text)
        {
            try
            {
                string d = Path.GetDirectoryName(path);
                EnsureDir(d);
                File.WriteAllText(path, text == null ? "" : text, new UTF8Encoding(true));
            }
            catch { }
        }

        private static string Csv(string[] cells)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < cells.Length; i++)
            {
                string c = cells[i] == null ? "" : cells[i].Replace("\"", "\"\"");
                if (c.IndexOf(',') >= 0 || c.IndexOf('"') >= 0 || c.IndexOf('\n') >= 0) c = "\"" + c + "\"";
                if (i > 0) sb.Append(",");
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string RunTool(string file, string args, int timeoutMs)
        {
            string outp;
            RunToolCode(file, args, timeoutMs, out outp);
            return outp;
        }

        // 带退出码的版本：还原时需要判断命令是否真的成功
        private static int RunToolCode(string file, string args, int timeoutMs, out string output)
        {
            output = "";
            try
            {
                System.Diagnostics.ProcessStartInfo si = new System.Diagnostics.ProcessStartInfo(file, args);
                si.UseShellExecute = false;
                si.CreateNoWindow = true;
                si.RedirectStandardOutput = true;
                si.RedirectStandardError = true;
                try { si.StandardOutputEncoding = Encoding.GetEncoding(936); si.StandardErrorEncoding = Encoding.GetEncoding(936); }
                catch { }
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(si))
                {
                    string so = p.StandardOutput.ReadToEnd();
                    string se = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        output = so + "\r\n（命令超时，已终止）" + se;
                        return -1;
                    }
                    output = (so + (se.Length > 0 ? "\r\n" + se : "")).Trim();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = "执行失败：" + ex.Message;
                return -1;
            }
        }

        private static bool RegExport(string key, string file)
        {
            try
            {
                RunTool("reg.exe", "export \"" + key + "\" \"" + file + "\" /y", 60000);
                return File.Exists(file);
            }
            catch { return false; }
        }

        // 01_系统信息 · 系统版本.txt
        private static string BuildSysVersion()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("系统版本");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("操作系统：" + Environment.OSVersion.VersionString);
            sb.AppendLine("ServicePack：" + Environment.OSVersion.ServicePack);
            sb.AppendLine("系统目录：" + Environment.SystemDirectory);
            sb.AppendLine("64 位系统：" + Environment.Is64BitOperatingSystem);
            sb.AppendLine("处理器数：" + Environment.ProcessorCount);
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        sb.AppendLine("产品名称：" + Str(k.GetValue("ProductName")));
                        sb.AppendLine("版本号：" + Str(k.GetValue("CurrentVersion")) + "  Build " + Str(k.GetValue("CurrentBuild")) + "." + Str(k.GetValue("UBR")));
                        sb.AppendLine("显示版本：" + Str(k.GetValue("DisplayVersion")));
                        sb.AppendLine("安装日期：" + Str(k.GetValue("InstallDate")));
                    }
                }
            }
            catch { }
            return sb.ToString();
        }

        // 01_系统信息 · 主机与域.txt
        private static string BuildHostInfo()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("主机与域");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("计算机名：" + Environment.MachineName);
            sb.AppendLine("当前用户：" + Environment.UserDomainName + "\\" + Environment.UserName);
            sb.AppendLine("域 / 工作组：" + Environment.UserDomainName);
            try
            {
                sb.AppendLine("完整计算机名：" + System.Net.Dns.GetHostName());
            }
            catch { }
            try
            {
                sb.AppendLine("工作组（wmic）：");
                sb.AppendLine(RunTool("wmic.exe", "computersystem get Name,Domain,Workgroup,PartOfDomain /format:list", 60000));
            }
            catch { }
            return sb.ToString();
        }

        // 01_系统信息 · 硬件概要.txt
        private static string BuildHardwareInfo()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("硬件概要");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                {
                    if (k != null)
                        sb.AppendLine("CPU：" + Str(k.GetValue("ProcessorNameString")).Trim());
                }
            }
            catch { }
            try
            {
                using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                {
                    foreach (System.Management.ManagementObject o in s.Get())
                    {
                        double mem = Convert.ToDouble(o["TotalPhysicalMemory"]) / 1073741824.0;
                        sb.AppendLine("内存（物理）：" + mem.ToString("0.0") + " GB");
                    }
                }
            }
            catch { }
            sb.AppendLine("");
            sb.AppendLine("主板 / BIOS：");
            sb.AppendLine(RunTool("wmic.exe", "bios get Manufacturer,Name,SerialNumber,ReleaseDate /format:list", 60000));
            sb.AppendLine("主板型号：");
            sb.AppendLine(RunTool("wmic.exe", "baseboard get Manufacturer,Product,SerialNumber /format:list", 60000));
            return sb.ToString();
        }

        // 01_系统信息 · 磁盘分区.txt
        private static string BuildDiskInfo()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("磁盘分区");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            try
            {
                DriveInfo[] ds = DriveInfo.GetDrives();
                for (int i = 0; i < ds.Length; i++)
                {
                    DriveInfo d = ds[i];
                    if (!d.IsReady) continue;
                    sb.AppendLine("  " + d.Name + "  " + d.DriveFormat + "  可用 " + GB(d.AvailableFreeSpace) + " / 总计 " + GB(d.TotalSize));
                }
            }
            catch { }
            sb.AppendLine("");
            sb.AppendLine("物理磁盘（wmic）：");
            sb.AppendLine(RunTool("wmic.exe", "diskdrive get Model,Size,InterfaceType /format:list", 60000));
            return sb.ToString();
        }

        // 01_系统信息 · 补丁列表.csv
        private static string BuildHotfixCsv()
        {
            string hf = RunTool("wmic.exe", "qfe get HotFixID,InstalledOn /format:csv", 120000);
            if (string.IsNullOrEmpty(hf)) hf = "Node,HotFixID,InstalledOn";
            return hf;
        }

        private static string GB(long bytes)
        {
            return ((double)bytes / 1073741824.0).ToString("0.0") + " GB";
        }

        private static List<string[]> ReadSoftware()
        {
            List<string[]> rows = new List<string[]>();
            HashSet<string> seen = new HashSet<string>();
            string[] roots = new string[] {
                "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall",
                "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall"
            };
            for (int r = 0; r < roots.Length; r++)
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(roots[r]))
                {
                    if (k == null) continue;
                    string[] subs = k.GetSubKeyNames();
                    for (int i = 0; i < subs.Length; i++)
                    {
                        try
                        {
                            using (RegistryKey sk = k.OpenSubKey(subs[i]))
                            {
                                if (sk == null) continue;
                                object nm = sk.GetValue("DisplayName");
                                if (nm == null || nm.ToString().Trim().Length == 0) continue;
                                string name = nm.ToString().Trim();
                                if (seen.Contains(name)) continue;
                                seen.Add(name);
                                rows.Add(new string[] {
                                    name,
                                    Str(sk.GetValue("DisplayVersion")),
                                    Str(sk.GetValue("Publisher")),
                                    Str(sk.GetValue("InstallDate")),
                                    Str(sk.GetValue("InstallLocation"))
                                });
                            }
                        }
                        catch { }
                    }
                }
            }
            rows.Sort(delegate(string[] a, string[] b) { return string.Compare(a[0], b[0], StringComparison.CurrentCulture); });
            return rows;
        }

        private static string Str(object o)
        {
            return o == null ? "" : o.ToString();
        }

        // 06_用户资料清单：按子项（桌面/文档/图片/下载/收藏夹）分别统计
        // 兼容 OneDrive 重定向：当前用户优先读注册表 User Shell Folders
        private static string BuildUserFolderText(string sub, string displayName)
        {
            string regName;
            string fallbackName;
            Environment.SpecialFolder sf;
            switch (sub)
            {
                case "desktop": regName = "Desktop"; fallbackName = "Desktop"; sf = Environment.SpecialFolder.Desktop; break;
                case "documents": regName = "Personal"; fallbackName = "Documents"; sf = Environment.SpecialFolder.MyDocuments; break;
                case "pictures": regName = "My Pictures"; fallbackName = "Pictures"; sf = Environment.SpecialFolder.MyPictures; break;
                case "downloads": regName = "{374DE290-123F-4565-9164-39C4925E467B}"; fallbackName = "Downloads"; sf = Environment.SpecialFolder.UserProfile; break;
                default: regName = "Favorites"; fallbackName = "Favorites"; sf = Environment.SpecialFolder.Favorites; break;
            }

            string currentProfile = "";
            try { currentProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } catch { }
            string resolved = ResolveUserShellFolder(regName, sf, fallbackName);

            string[] roots = new string[0];
            try
            {
                string users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "Users");
                if (Directory.Exists(users)) roots = Directory.GetDirectories(users);
            }
            catch { }
            if (roots.Length == 0 && currentProfile.Length > 0) roots = new string[] { currentProfile };

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(displayName + "（只统计，不复制文件；请手工复制到移动硬盘）");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            for (int i = 0; i < roots.Length; i++)
            {
                string name = Path.GetFileName(roots[i]);
                if (name.Equals("Public", StringComparison.OrdinalIgnoreCase) || name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Default User", StringComparison.OrdinalIgnoreCase) || name.StartsWith("All Users", StringComparison.OrdinalIgnoreCase)) continue;

                bool isCurrent = string.Equals(roots[i].TrimEnd('\\'), currentProfile.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                string p = isCurrent ? resolved : Path.Combine(roots[i], fallbackName);
                sb.AppendLine("");
                sb.AppendLine("用户：" + name + "   （" + p + "）");
                if (!Directory.Exists(p))
                {
                    sb.AppendLine("  目录不存在或无法访问");
                    continue;
                }
                long size = 0;
                int count = 0;
                CountFolder(p, out count, out size);
                sb.AppendLine("  " + displayName + "：" + count.ToString().PadLeft(6) + " 个文件   " + SizeText(size));

                if (sub == "documents")
                {
                    string[] biz = new string[] {
                        Path.Combine(p, "WeChat Files"),
                        Path.Combine(p, "Tencent Files"),
                        Path.Combine(p, "WXWork")
                    };
                    for (int b = 0; b < biz.Length; b++)
                        if (Directory.Exists(biz[b])) sb.AppendLine("  业务数据：" + biz[b] + "   ← 记得单独备份");
                }
            }
            sb.AppendLine("");
            sb.AppendLine("提醒：" + displayName + " 建议整体复制；OneDrive 重定向目录会在上方显示真实路径。");
            return sb.ToString();
        }

        private static string ResolveUserShellFolder(string regName, Environment.SpecialFolder sf, string fallbackName)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue(regName);
                        if (v != null)
                        {
                            string p = Environment.ExpandEnvironmentVariables(v.ToString().Trim());
                            if (p.Length > 0) return p;
                        }
                    }
                }
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Shell Folders"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue(regName);
                        if (v != null)
                        {
                            string p = Environment.ExpandEnvironmentVariables(v.ToString().Trim());
                            if (p.Length > 0) return p;
                        }
                    }
                }
            }
            catch { }
            try
            {
                if (sf == Environment.SpecialFolder.UserProfile)
                    return Path.Combine(Environment.GetFolderPath(sf), fallbackName);
                string p = Environment.GetFolderPath(sf);
                if (!string.IsNullOrEmpty(p)) return p;
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), fallbackName);
        }

        private static void CountFolder(string p, out int count, out long size)
        {
            count = 0;
            size = 0;
            try
            {
                string[] fs = Directory.GetFiles(p, "*", SearchOption.AllDirectories);
                count = fs.Length;
                for (int x = 0; x < fs.Length; x++)
                {
                    try { size += new FileInfo(fs[x]).Length; } catch { }
                }
            }
            catch { }
        }

        private static string Pad(string s, int n)
        {
            if (s.Length >= n) return s;
            return s + new string(' ', n - s.Length);
        }

        private static string SizeText(long b)
        {
            if (b >= 1073741824L) return ((double)b / 1073741824.0).ToString("0.0") + " GB";
            if (b >= 1048576L) return ((double)b / 1048576.0).ToString("0.0") + " MB";
            if (b >= 1024L) return ((double)b / 1024.0).ToString("0") + " KB";
            return b + " B";
        }

        // 08_共享与打印 · 共享清单.txt
        private static string BuildShareList()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("共享列表");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-SmbShare | ForEach-Object { $_.Name + '  ->  ' + $_.Path + '  ' + $_.Description }\"", 60000));
            return sb.ToString();
        }

        // 08_共享与打印 · 共享权限.txt
        private static string BuildSharePerm()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("共享权限");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-SmbShare | ForEach-Object { $n=$_.Name; Get-SmbShareAccess -Name $n | ForEach-Object { $n + '  ' + $_.AccountName + ' = ' + $_.AccessRight } }\"", 90000));
            return sb.ToString();
        }

        // 08_共享与打印 · 连接会话.txt
        private static string BuildShareSessions()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("连接会话（SMB）");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-SmbSession | Select-Object ClientComputerName,ClientUserName,NumOpens,Dialect | Format-Table -AutoSize | Out-String -Width 200\"", 60000));
            return sb.ToString();
        }

        // 08_共享与打印 · 打印机清单.txt
        private static string BuildPrinterList()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("打印机清单");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-Printer | Select-Object Name,DriverName,PortName,Shared,ShareName | Format-Table -AutoSize | Out-String -Width 200\"", 90000));
            return sb.ToString();
        }

        // 08_共享与打印 · 打印机端口.txt
        private static string BuildPrinterPorts()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("打印机端口");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-PrinterPort | Select-Object Name,PrinterHostAddress,PortNumber | Format-Table -AutoSize | Out-String -Width 200\"", 60000));
            return sb.ToString();
        }

        // 08_共享与打印 · 打印机驱动.txt
        private static string BuildPrinterDrivers()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("打印机驱动");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-PrinterDriver | Select-Object Name,PrinterEnvironment,InfPath | Format-Table -AutoSize | Out-String -Width 200\"", 60000));
            return sb.ToString();
        }

        // 04_网络配置 · 代理设置.txt（读注册表 ProxyEnable / ProxyServer）
        private static string BuildProxyText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("代理设置");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
            {
                if (k == null)
                {
                    sb.AppendLine("未找到 Internet Settings 注册表项");
                }
                else
                {
                    object enable = k.GetValue("ProxyEnable");
                    sb.AppendLine("ProxyEnable：" + (enable == null ? "（未设置）" : enable.ToString()));
                    sb.AppendLine("ProxyServer：" + Str(k.GetValue("ProxyServer")));
                    sb.AppendLine("ProxyOverride：" + Str(k.GetValue("ProxyOverride")));
                    sb.AppendLine("AutoConfigURL：" + Str(k.GetValue("AutoConfigURL")));
                    sb.AppendLine("AutoDetect：" + Str(k.GetValue("MigrateProxy")));
                }
            }
            return sb.ToString();
        }

        // 07_激活信息 · OEM密钥.txt
        private static string BuildOemKeyText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("OEM 密钥（OA3xOriginalProductKey）");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string key = "";
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("OA3xOriginalProductKey");
                        if (v != null) key = v.ToString().Trim();
                    }
                }
            }
            catch (Exception ex) { sb.AppendLine("读取失败：" + ex.Message); }
            if (key.Length > 0) sb.AppendLine(key);
            else sb.AppendLine("未读取到 OEM 密钥（品牌机可能未写入 OA3 键，或为数字许可证绑定主板；需要管理员权限）");
            return sb.ToString();
        }

        // 09_计划任务与服务 · 启动项.txt（注册表 Run + 启动文件夹）
        private static string BuildStartupText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("启动项清单");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            string[][] runKeys = new string[][] {
                new string[] { "HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", "HKLM 本机 Run" },
                new string[] { "HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Run", "HKLM WOW64 Run" },
                new string[] { "HKCU\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", "HKCU 当前用户 Run" }
            };
            for (int i = 0; i < runKeys.Length; i++)
            {
                sb.AppendLine("");
                sb.AppendLine("【" + runKeys[i][1] + "】");
                try
                {
                    RegistryKey root = runKeys[i][0].StartsWith("HKCU") ? Registry.CurrentUser : Registry.LocalMachine;
                    string sub = runKeys[i][0].Substring(runKeys[i][0].IndexOf('\\') + 1);
                    using (RegistryKey k = root.OpenSubKey(sub))
                    {
                        if (k == null) { sb.AppendLine("  （键不存在）"); continue; }
                        string[] names = k.GetValueNames();
                        for (int n = 0; n < names.Length; n++)
                            sb.AppendLine("  " + names[n] + " = " + Str(k.GetValue(names[n])));
                    }
                }
                catch (Exception ex) { sb.AppendLine("  读取失败：" + ex.Message); }
            }
            string[] startupDirs = new string[] {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
                Environment.GetFolderPath(Environment.SpecialFolder.Startup)
            };
            for (int i = 0; i < startupDirs.Length; i++)
            {
                sb.AppendLine("");
                sb.AppendLine("【启动文件夹】" + startupDirs[i]);
                try
                {
                    if (!Directory.Exists(startupDirs[i])) { sb.AppendLine("  （目录不存在）"); continue; }
                    string[] files = Directory.GetFiles(startupDirs[i]);
                    if (files.Length == 0) sb.AppendLine("  （空）");
                    for (int f = 0; f < files.Length; f++) sb.AppendLine("  " + Path.GetFileName(files[f]));
                }
                catch (Exception ex) { sb.AppendLine("  读取失败：" + ex.Message); }
            }
            return sb.ToString();
        }

        private string BuildManifest(string dir, List<string> summary, List<string> failed)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 重装系统 备份清单");
            sb.AppendLine("");
            sb.AppendLine("- 备份时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("- 计算机：" + Environment.MachineName + " · 用户：" + Environment.UserName);
            sb.AppendLine("- 备份目录：" + dir);
            sb.AppendLine("");
            sb.AppendLine("## 已备份内容");
            for (int i = 0; i < summary.Count; i++) sb.AppendLine("- " + summary[i]);
            if (failed.Count > 0)
            {
                sb.AppendLine("");
                sb.AppendLine("## 未完成 / 需人工处理");
                for (int i = 0; i < failed.Count; i++) sb.AppendLine("- " + failed[i]);
            }
            sb.AppendLine("");
            sb.AppendLine("## 重装前最后检查");
            sb.AppendLine("- [ ] 用户资料已复制到移动硬盘，并随机打开验证");
            sb.AppendLine("- [ ] BitLocker 已关闭或已保存恢复密钥");
            sb.AppendLine("- [ ] 已确认系统版本 / 位数 / 分区方案");
            sb.AppendLine("- [ ] 已记录 IP / DNS / 计算机名 / 是否加域");
            sb.AppendLine("");
            sb.AppendLine("## 还原顺序");
            sb.AppendLine("1. 装系统 → 2. 网卡/芯片组驱动 → 3. 其余驱动（02_驱动包） → 4. 运行库与更新");
            sb.AppendLine("5. 按 03_软件清单 恢复软件 → 6. 网络与 hosts → 7. 账号/共享/打印机");
            sb.AppendLine("8. 用户资料回迁 → 9. 激活 → 10. 一键体检");
            return sb.ToString();
        }

        private string BuildRestoreDoc(string dir)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# 重装后还原说明");
            sb.AppendLine("");
            sb.AppendLine("本文件对应备份：" + dir);
            sb.AppendLine("");
            sb.AppendLine("## 一、还原驱动");
            sb.AppendLine("```");
            sb.AppendLine("pnputil /add-driver \"" + Path.Combine(dir, "02_驱动包") + "\\*\\*.inf\" /subdirs /install");
            sb.AppendLine("```");
            sb.AppendLine("也可以在「驱动备份」模块里选择 02_驱动包 整个目录导入。");
            sb.AppendLine("");
            sb.AppendLine("## 二、还原网络");
            sb.AppendLine("- 静态 IP：按 04_网络配置\\ipconfig_all.txt 手工填回。");
            sb.AppendLine("- WiFi：netsh wlan add profile filename=\"04_网络配置\\WiFi配置\\xxx.xml\" user=all");
            sb.AppendLine("- hosts：把 04_网络配置\\hosts.txt 覆盖回 C:\\Windows\\System32\\drivers\\etc\\hosts");
            sb.AppendLine("- 映射驱动器：按 04_网络配置\\映射驱动器.txt 用 net use 重建。");
            sb.AppendLine("");
            sb.AppendLine("## 三、还原软件");
            sb.AppendLine("- 打开 03_软件清单\\已安装软件.csv，按名称与版本逐个安装。");
            sb.AppendLine("");
            sb.AppendLine("## 四、还原共享与打印");
            sb.AppendLine("- 「共享管家」按 08_共享与打印\\共享清单.txt 重建共享与权限。");
            sb.AppendLine("- 「打印雷达」按 打印机清单.txt 重新安装打印机。");
            sb.AppendLine("");
            sb.AppendLine("## 五、用户资料");
            sb.AppendLine("- 按 06_用户资料清单\\用户资料清单.txt 把桌面/文档/图片/下载/收藏夹放回原路径。");
            sb.AppendLine("");
            sb.AppendLine("## 六、激活");
            sb.AppendLine("- 品牌机：装同版本系统联网自动激活（数字许可证绑定主板）。");
            sb.AppendLine("- 零售密钥：按 07_激活信息 里的信息重新输入。");
            return sb.ToString();
        }

        // ==================== 导出方案 ====================
        private void ExportPlan()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 重装系统 备份 / 还原方案");
                sb.AppendLine("");
                sb.AppendLine("- 生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("- 计算机：" + Environment.MachineName + " · 用户：" + Environment.UserName);
                sb.AppendLine("- 系统：" + Environment.OSVersion.VersionString);
                sb.AppendLine("");
                AppendPlan(sb, "一、重装前：备份方案", _pre);
                AppendPlan(sb, "二、重装后：还原方案", _post);
                sb.AppendLine("## 三、一键备份内容对照");
                for (int i = 0; i < _options.Count; i++)
                    sb.AppendLine("- " + _options[i].Name + "：" + _options[i].Desc + ("" + (_options[i].Must ? "（建议必做）" : "（按需）")));
                sb.AppendLine("");
                sb.AppendLine("## 四、还原顺序口诀");
                sb.AppendLine("1. 系统 → 2. 网卡/芯片组驱动 → 3. 其余驱动 → 4. 运行库与更新 → 5. 软件 → 6. 网络/域");
                sb.AppendLine("7. 账号与共享 → 8. 打印机/扫描 → 9. 资料回迁 → 10. 激活与体检");
                string path = Path.Combine(_dataDir, "重装方案_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".md");
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                _status.Text = "方案已导出：" + path;
                if (Fusion.Dlg.Show(this, "方案已导出：\r\n" + path + "\r\n\r\n要现在打开吗？", PageTitle,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    try { System.Diagnostics.Process.Start("notepad.exe", "\"" + path + "\""); } catch { }
                }
            }
            catch (Exception ex)
            {
                Fusion.Dlg.Show(this, "导出失败：" + ex.Message, PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void AppendPlan(StringBuilder sb, string title, List<PlanItem> list)
        {
            sb.AppendLine("## " + title);
            string phase = "";
            for (int i = 0; i < list.Count; i++)
            {
                PlanItem it = list[i];
                if (it.Phase != phase)
                {
                    phase = it.Phase;
                    sb.AppendLine("");
                    sb.AppendLine("### " + phase);
                }
                sb.AppendLine("- " + (it.Done ? "[x]" : "[ ]") + " " + it.Title + (it.Must ? "（必做）" : "") + "  [" + it.Id + "]");
                sb.AppendLine("  - 做法：" + it.How);
                if (it.Tip.Length > 0) sb.AppendLine("  - 提醒：" + it.Tip);
            }
            sb.AppendLine("");
        }

        // ==================== 备份二级明细弹窗 ====================
        private class SubItemDialog : Form
        {
            public List<string> Selected = new List<string>();
            private readonly BackupOption _opt;
            private readonly CheckedListBox _list;

            public SubItemDialog(BackupOption o, HashSet<string> selected)
            {
                _opt = o;
                Text = "明细设置 · " + o.Name;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.CenterParent;
                BackColor = Fusion.Pal.Bg;
                Font = Fusion.Pal.FontUI(9F, FontStyle.Regular);
                AutoScaleMode = AutoScaleMode.None;
                ClientSize = new Size(480, 478);

                Label title = new Label();
                title.Text = "明细设置 · " + o.Name;
                title.SetBounds(16, 14, 448, 22);
                title.Font = Fusion.Pal.FontUI(12F, FontStyle.Bold);
                title.ForeColor = Fusion.Pal.Text;
                title.BackColor = Color.Transparent;
                Controls.Add(title);

                Label intro = new Label();
                intro.Text = "勾选本大类需要备份的具体内容；未勾选的内容不会生成对应文件。至少保留 1 项，可随时回来修改。";
                intro.SetBounds(16, 40, 448, 34);
                intro.Font = FSmall;
                intro.ForeColor = Fusion.Pal.Sub;
                intro.BackColor = Color.Transparent;
                Controls.Add(intro);

                Panel host = new Panel();
                host.SetBounds(16, 80, 448, 336);
                host.BackColor = Fusion.Pal.Card;
                host.Paint += delegate(object s, PaintEventArgs e)
                {
                    using (Pen pen = new Pen(Fusion.Pal.Line))
                        e.Graphics.DrawRectangle(pen, 0, 0, host.Width - 1, host.Height - 1);
                };
                Controls.Add(host);

                _list = new CheckedListBox();
                _list.SetBounds(1, 1, 446, 334);
                _list.BorderStyle = BorderStyle.None;
                _list.BackColor = Fusion.Pal.Card;
                _list.ForeColor = Fusion.Pal.Text;
                _list.Font = FBody;
                _list.CheckOnClick = true;
                _list.IntegralHeight = false;
                for (int i = 0; i < o.Subs.Count; i++)
                {
                    SubItem sub = o.Subs[i];
                    _list.Items.Add(sub.Name + " — " + sub.Desc, selected != null && selected.Contains(sub.Key));
                }
                host.Controls.Add(_list);

                int by = 428;
                GButton all = new GButton("全选");
                all.SetBounds(16, by, 64, 30);
                all.Click += delegate { SetAll(true); };
                Controls.Add(all);

                GButton none = new GButton("全不选");
                none.SetBounds(88, by, 76, 30);
                none.Click += delegate { SetAll(false); };
                Controls.Add(none);

                GButton def = new GButton("恢复默认");
                def.SetBounds(172, by, 88, 30);
                def.Click += delegate { SetAll(true); };
                Controls.Add(def);

                GButton cancel = new GButton("取消");
                cancel.SetBounds(296, by, 76, 30);
                cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
                Controls.Add(cancel);

                GButton ok = new GButton("确定");
                ok.Kind = 1;
                ok.SetBounds(384, by, 80, 30);
                ok.Click += delegate
                {
                    int n = 0;
                    for (int i = 0; i < _list.Items.Count; i++)
                        if (_list.GetItemChecked(i)) n++;
                    if (n == 0)
                    {
                        Fusion.Dlg.Show(this, "至少保留 1 个子项才能确定；如需关闭本大类，请在主列表取消该大类勾选。",
                            "明细设置 · " + _opt.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    Selected.Clear();
                    for (int i = 0; i < _list.Items.Count && i < _opt.Subs.Count; i++)
                        if (_list.GetItemChecked(i)) Selected.Add(_opt.Subs[i].Key);
                    DialogResult = DialogResult.OK;
                    Close();
                };
                Controls.Add(ok);

                CancelButton = cancel;
                AcceptButton = ok;

                try { Fusion.Chrome.Attach(this, true); } catch { }
            }

            private void SetAll(bool on)
            {
                for (int i = 0; i < _list.Items.Count; i++)
                    _list.SetItemChecked(i, on);
            }
        }

        // ==================== 表格样式 ====================
        private static void StyleGrid(DataGridView g)
        {
            g.BorderStyle = BorderStyle.None;
            g.BackgroundColor = Fusion.Pal.Card;
            g.EnableHeadersVisualStyles = false;
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.AllowUserToResizeRows = false;
            g.AllowUserToResizeColumns = true;
            g.RowHeadersVisible = false;
            g.MultiSelect = false;
            g.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            g.ReadOnly = true;
            g.AutoGenerateColumns = false;
            g.GridColor = Fusion.Pal.LineSoft;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = 32;
            g.RowTemplate.Height = 30;
            g.ColumnHeadersDefaultCellStyle.BackColor = Fusion.Pal.CardAlt;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Fusion.Pal.Sub;
            g.ColumnHeadersDefaultCellStyle.Font = FBodyBold;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Fusion.Pal.CardAlt;
            g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Fusion.Pal.Sub;
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(10, 0, 0, 0);
            g.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            g.DefaultCellStyle.BackColor = Fusion.Pal.Card;
            g.DefaultCellStyle.ForeColor = Fusion.Pal.Text;
            g.DefaultCellStyle.Font = FBody;
            g.DefaultCellStyle.SelectionBackColor = Fusion.Pal.Sel;
            g.DefaultCellStyle.SelectionForeColor = Fusion.Pal.Text;
            g.DefaultCellStyle.Padding = new Padding(10, 4, 6, 4);
            g.ScrollBars = ScrollBars.Vertical;
            g.ShowCellToolTips = true;
        }

        // 白卡片：暖白底 + 1px 描边 + 10px 圆角
        private Panel NewCard()
        {
            Panel p = new Panel();
            p.BackColor = Fusion.Pal.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, p.Width - 1, p.Height - 1);
                if (r.Width <= 2 || r.Height <= 2) return;
                using (GraphicsPath path = Fusion.Gfx.Round(r, 10))
                using (Pen pen = new Pen(Fusion.Pal.Line, 1f))
                    e.Graphics.DrawPath(pen, path);
            };
            p.Resize += delegate
            {
                if (p.Width <= 4 || p.Height <= 4) return;
                p.Invalidate();
            };
            return p;
        }
    }
}
