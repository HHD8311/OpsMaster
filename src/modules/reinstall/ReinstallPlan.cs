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
using System.Windows.Forms;
using Microsoft.Win32;
using GButton = Fusion.GButton;

namespace ReinstallPlan
{
    public class MainForm : Form
    {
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

        private class BackupOption
        {
            public string Key;
            public string Name;
            public string Desc;
            public bool Must;
        }

        private class RestoreOption
        {
            public string Key;
            public string Name;
            public string Desc;
            public bool Available;
            public bool DefaultOn;
        }

        private readonly List<PlanItem> _pre = new List<PlanItem>();
        private readonly List<PlanItem> _post = new List<PlanItem>();
        private readonly List<BackupOption> _options = new List<BackupOption>();
        private readonly HashSet<string> _checked = new HashSet<string>();
        private readonly string _dataDir;
        private readonly string _checkPath;

        // ── 控件 ──
        private Panel _content;
        private GButton[] _tabs;
        private Label _status;
        private Label _progress;
        private TextBox _dirBox;
        private TextBox _log;
        private CheckedListBox _optList;
        private GButton _btnStart;
        private GButton _btnCancel;
        private ListView _history;
        private int _tab;
        private int _busy;
        private volatile int _cancelBackup;
        private volatile string _currentBackupDir;

        // 一键还原
        private TextBox _rDirBox;
        private CheckedListBox _rList;
        private TextBox _rLog;
        private Label _rHint;
        private GButton _rStart;
        private GButton _rCancel;
        private readonly List<RestoreOption> _rOptions = new List<RestoreOption>();
        private volatile int _cancelRestore;
        private int _rBusy;

        public MainForm()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            _dataDir = Path.Combine(Path.Combine(exeDir, "data"), "重装方案");
            _checkPath = Path.Combine(_dataDir, CheckFile);
            try { if (!Directory.Exists(_dataDir)) Directory.CreateDirectory(_dataDir); } catch { }

            BuildPlan();
            LoadChecks();
            InitUi();
            ShowTab(0);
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

            _optList = new CheckedListBox();
            _optList.SetBounds(12, 56, 760, 188);
            _optList.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _optList.BorderStyle = BorderStyle.None;
            _optList.BackColor = Fusion.Pal.Card;
            _optList.ForeColor = Fusion.Pal.Text;
            _optList.Font = FBody;
            _optList.CheckOnClick = true;
            _optList.IntegralHeight = false;
            for (int i = 0; i < _options.Count; i++)
            {
                BackupOption o = _options[i];
                _optList.Items.Add(o.Name + "   —   " + o.Desc, o.Must);
            }
            optsCard.Controls.Add(_optList);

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
                if (_optList != null) _optList.Width = Math.Max(320, w - 26);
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

        private List<string> SelectedOptions()
        {
            List<string> list = new List<string>();
            if (_optList == null) return list;
            for (int i = 0; i < _optList.Items.Count && i < _options.Count; i++)
                if (_optList.GetItemChecked(i)) list.Add(_options[i].Key);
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
            _busy = 1;
            _cancelBackup = 0;
            _currentBackupDir = dir;
            _btnStart.Enabled = false;
            _btnCancel.Enabled = true;
            _log.Text = "";
            LogLine("备份目录：" + dir);
            LogLine("勾选项目：" + string.Join("、", items.ToArray()));
            string[] arr = items.ToArray();
            Fusion.Async2.Run(this, delegate { BackupWorker(dir, arr); }, delegate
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

            _rList = new CheckedListBox();
            _rList.SetBounds(12, 54, 760, 128);
            _rList.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            _rList.BorderStyle = BorderStyle.None;
            _rList.BackColor = Fusion.Pal.Card;
            _rList.ForeColor = Fusion.Pal.Text;
            _rList.Font = FBody;
            _rList.CheckOnClick = true;
            _rList.IntegralHeight = false;
            card.Controls.Add(_rList);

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
                if (_rList != null) _rList.Width = Math.Max(320, w - 26);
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

        private static RestoreOption ROpt(string key, string name, string desc, bool available, bool defaultOn)
        {
            RestoreOption o = new RestoreOption();
            o.Key = key; o.Name = name; o.Desc = desc; o.Available = available; o.DefaultOn = defaultOn;
            return o;
        }

        // 扫描备份目录，识别可以自动还原的内容
        private void ScanRestore()
        {
            ScanRestore(false);
        }

        private void ScanRestore(bool silent)
        {
            if (_rList == null || _rDirBox == null) return;
            string dir = _rDirBox.Text.Trim();
            if (dir.Length == 0 || !Directory.Exists(dir))
            {
                _rOptions.Clear();
                _rList.Items.Clear();
                _rHint.Text = "还没有选择有效的备份目录，点「选择目录…」选一个「重装备份_*」目录";
                return;
            }
            _rOptions.Clear();
            _rList.Items.Clear();

            string d2 = Path.Combine(dir, "02_驱动包");
            int inf = CountFiles(d2, "*.inf");
            _rOptions.Add(ROpt("drivers", "驱动包", inf > 0 ? (inf + " 个 INF 驱动，用 pnputil 批量安装") : "未找到 02_驱动包 下的 INF 文件", inf > 0, true));

            string hosts = Path.Combine(Path.Combine(dir, "04_网络配置"), "hosts.txt");
            bool hasHosts = File.Exists(hosts);
            _rOptions.Add(ROpt("hosts", "hosts 文件", hasHosts ? "覆盖回系统 hosts（原文件先导出到回滚目录）" : "未找到 04_网络配置\\hosts.txt", hasHosts, true));

            int wifi = CountFiles(Path.Combine(Path.Combine(dir, "04_网络配置"), "WiFi配置"), "*.xml");
            _rOptions.Add(ROpt("wifi", "WiFi 配置", wifi > 0 ? (wifi + " 个 WiFi 配置 XML，自动导入全部用户") : "未找到 WiFi 配置 XML", wifi > 0, true));

            int reg = CountFiles(Path.Combine(dir, "05_注册表"), "*.reg");
            _rOptions.Add(ROpt("registry", "注册表关键项", reg > 0 ? (reg + " 个 .reg（启动项 / 环境变量）") : "未找到 05_注册表 下的 .reg 文件", reg > 0, true));

            string dump = Path.Combine(Path.Combine(dir, "04_网络配置"), "netsh接口配置.txt");
            bool hasDump = File.Exists(dump);
            _rOptions.Add(ROpt("network", "网络接口配置", hasDump ? "导入 netsh 接口配置（会覆盖当前 IP / DNS）" : "未找到 netsh接口配置.txt", hasDump, false));

            int avail = 0;
            for (int i = 0; i < _rOptions.Count; i++)
            {
                RestoreOption o = _rOptions[i];
                _rList.Items.Add(o.Name + "   —   " + o.Desc, o.Available && o.DefaultOn);
                if (o.Available) avail++;
            }
            if (avail > 0)
            {
                _rHint.Text = "已检测到 " + avail + " 项可自动还原，勾选后点「开始还原」";
                if (!silent) _status.Text = "检测完成 · " + dir;
            }
            else
            {
                _rHint.Text = "该目录没有检测到可自动还原的内容，请确认选的是「一键备份」生成的目录";
                if (!silent) _status.Text = "未检测到可还原内容 · " + dir;
            }
        }

        private string RestoreNameOf(string key)
        {
            for (int i = 0; i < _rOptions.Count; i++) if (_rOptions[i].Key == key) return _rOptions[i].Name;
            return key;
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
            List<string> items = new List<string>();
            List<string> names = new List<string>();
            for (int i = 0; i < _rList.Items.Count && i < _rOptions.Count; i++)
            {
                if (_rList.GetItemChecked(i) && _rOptions[i].Available)
                {
                    items.Add(_rOptions[i].Key);
                    names.Add(_rOptions[i].Name);
                }
            }
            if (items.Count == 0)
            {
                Fusion.Dlg.Show(this, "至少勾选一项可还原内容（不可用的项目会显示原因，先点「检测」）。", PageTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!Fusion.Sys.IsAdmin)
            {
                if (Fusion.Dlg.Show(this, "当前不是管理员权限，驱动安装、hosts 覆盖、注册表导入都会失败。\r\n\r\n建议关闭程序后右键「以管理员身份运行」。\r\n仍然继续吗？",
                    PageTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            }
            string msg = "即将把以下内容写入当前系统：\r\n\r\n" + string.Join("、", names.ToArray()) +
                "\r\n\r\n来源备份：" + dir +
                "\r\n\r\n还原前会自动把当前 hosts / 网卡配置 / 注册表关键项导出到回滚目录，可手工回滚。\r\n\r\n确定开始还原吗？";
            if (Fusion.Dlg.Show(this, msg, PageTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            _rBusy = 1;
            _cancelRestore = 0;
            _rStart.Enabled = false;
            _rCancel.Enabled = true;
            _rLog.Text = "";
            LogRestore("备份目录：" + dir);
            LogRestore("还原项目：" + string.Join("、", names.ToArray()));
            string[] arr = items.ToArray();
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

                for (int i = 0; i < items.Length; i++)
                {
                    if (_cancelRestore != 0) { LogRestore("已取消，停止后续还原项目"); break; }
                    string k = items[i];
                    if (k == "drivers")
                    {
                        LogRestore("▶ 安装驱动包（pnputil /add-driver，可能较慢）");
                        string pat = Path.Combine(Path.Combine(dir, "02_驱动包"), "*.inf");
                        string outp;
                        int code = RunToolCode("pnputil.exe", "/add-driver \"" + pat + "\" /subdirs /install", 1800000, out outp);
                        if (code == 0) { ok.Add("驱动包"); LogRestore("  驱动安装完成"); }
                        else { bad.Add("驱动包：" + FirstLine(outp)); LogRestore("  驱动安装返回 " + code + "：" + FirstLine(outp)); }
                    }
                    else if (k == "hosts")
                    {
                        LogRestore("▶ 还原 hosts");
                        try
                        {
                            string src = Path.Combine(Path.Combine(dir, "04_网络配置"), "hosts.txt");
                            string dst = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers\\etc\\hosts");
                            File.Copy(src, dst, true);
                            ok.Add("hosts");
                            LogRestore("  已覆盖 " + dst);
                        }
                        catch (Exception ex) { bad.Add("hosts：" + ex.Message); LogRestore("  失败：" + ex.Message); }
                    }
                    else if (k == "wifi")
                    {
                        LogRestore("▶ 导入 WiFi 配置");
                        string wdir = Path.Combine(Path.Combine(dir, "04_网络配置"), "WiFi配置");
                        string[] xmls = CountFiles(wdir, "*.xml") > 0 ? Directory.GetFiles(wdir, "*.xml", SearchOption.AllDirectories) : new string[0];
                        int good = 0, fail = 0;
                        for (int x = 0; x < xmls.Length; x++)
                        {
                            if (_cancelRestore != 0) break;
                            string outp;
                            int code = RunToolCode("netsh.exe", "wlan add profile filename=\"" + xmls[x] + "\" user=all", 60000, out outp);
                            if (code == 0) good++;
                            else { fail++; LogRestore("  " + Path.GetFileName(xmls[x]) + " 导入失败：" + FirstLine(outp)); }
                        }
                        if (good > 0) ok.Add("WiFi " + good + " 个");
                        if (fail > 0) bad.Add("WiFi 失败 " + fail + " 个");
                        LogRestore("  已导入 " + good + " 个，失败 " + fail + " 个");
                    }
                    else if (k == "registry")
                    {
                        LogRestore("▶ 导入注册表关键项");
                        string rd = Path.Combine(dir, "05_注册表");
                        string[] regs = CountFiles(rd, "*.reg") > 0 ? Directory.GetFiles(rd, "*.reg", SearchOption.AllDirectories) : new string[0];
                        int good = 0, fail = 0;
                        for (int x = 0; x < regs.Length; x++)
                        {
                            if (_cancelRestore != 0) break;
                            string outp;
                            int code = RunToolCode("reg.exe", "import \"" + regs[x] + "\"", 60000, out outp);
                            if (code == 0) good++;
                            else { fail++; LogRestore("  " + Path.GetFileName(regs[x]) + " 导入失败：" + FirstLine(outp)); }
                        }
                        if (good > 0) ok.Add("注册表 " + good + " 项");
                        if (fail > 0) bad.Add("注册表失败 " + fail + " 项");
                        LogRestore("  已导入 " + good + " 个，失败 " + fail + " 个");
                    }
                    else if (k == "network")
                    {
                        LogRestore("▶ 导入网络接口配置（netsh）");
                        string dump = Path.Combine(Path.Combine(dir, "04_网络配置"), "netsh接口配置.txt");
                        string outp;
                        int code = RunToolCode("netsh.exe", "-f \"" + dump + "\"", 120000, out outp);
                        if (code == 0) { ok.Add("网络接口配置"); LogRestore("  已导入接口配置"); }
                        else { bad.Add("网络接口配置：" + FirstLine(outp)); LogRestore("  导入失败：" + FirstLine(outp)); }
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
        private void BackupWorker(string dir, string[] items)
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
                EnsureDir(d1); EnsureDir(d2); EnsureDir(d3); EnsureDir(d4); EnsureDir(d5);
                EnsureDir(d6); EnsureDir(d7); EnsureDir(d8); EnsureDir(d9);

                List<string> summary = new List<string>();
                List<string> failed = new List<string>();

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
                        try
                        {
                            WriteText(Path.Combine(d1, "系统信息.txt"), BuildSystemInfo());
                            summary.Add("系统信息：系统信息.txt");
                            LogLine("  已生成 系统信息.txt");
                        }
                        catch (Exception ex) { failed.Add("系统信息：" + ex.Message); LogLine("  失败：" + ex.Message); }
                    }
                    else if (k == "drivers")
                    {
                        LogLine("▶ 导出驱动包（pnputil，可能较慢）");
                        string outp = RunTool("pnputil.exe", "/export-driver * \"" + d2 + "\"", 1200000);
                        int n = Directory.Exists(d2) ? Directory.GetDirectories(d2).Length : 0;
                        if (n == 0)
                        {
                            LogLine("  pnputil 未导出，尝试 DISM 兜底");
                            RunTool("dism.exe", "/online /export-driver /destination:\"" + d2 + "\"", 1800000);
                            n = Directory.Exists(d2) ? Directory.GetDirectories(d2).Length : 0;
                        }
                        if (n > 0) { summary.Add("驱动包：" + n + " 个驱动目录"); LogLine("  已导出 " + n + " 个驱动目录"); }
                        else { failed.Add("驱动包：未导出任何驱动（可能需要管理员权限）"); LogLine("  未导出任何驱动"); }
                        if (!string.IsNullOrEmpty(outp)) WriteText(Path.Combine(d2, "导出日志.txt"), outp);
                    }
                    else if (k == "software")
                    {
                        LogLine("▶ 导出已安装软件清单");
                        try
                        {
                            List<string[]> rows = ReadSoftware();
                            StringBuilder sb = new StringBuilder();
                            sb.AppendLine("名称,版本,发布者,安装日期,安装位置");
                            for (int j = 0; j < rows.Count; j++)
                                sb.AppendLine(Csv(rows[j]));
                            WriteText(Path.Combine(d3, "已安装软件.csv"), sb.ToString());
                            summary.Add("软件清单：" + rows.Count + " 个已安装软件");
                            LogLine("  已导出 " + rows.Count + " 个软件");
                        }
                        catch (Exception ex) { failed.Add("软件清单：" + ex.Message); LogLine("  失败：" + ex.Message); }
                    }
                    else if (k == "network")
                    {
                        LogLine("▶ 导出网络配置");
                        WriteText(Path.Combine(d4, "ipconfig_all.txt"), RunTool("ipconfig.exe", "/all", 60000));
                        WriteText(Path.Combine(d4, "路由表.txt"), RunTool("cmd.exe", "/c route print", 60000));
                        WriteText(Path.Combine(d4, "netsh接口配置.txt"), RunTool("cmd.exe", "/c netsh -c interface dump", 60000));
                        WriteText(Path.Combine(d4, "映射驱动器.txt"), RunTool("cmd.exe", "/c net use", 30000));
                        WriteText(Path.Combine(d4, "ARP表.txt"), RunTool("cmd.exe", "/c arp -a", 30000));
                        string wdir = Path.Combine(d4, "WiFi配置");
                        EnsureDir(wdir);
                        WriteText(Path.Combine(d4, "WiFi导出.txt"), RunTool("cmd.exe", "/c netsh wlan export profile folder=\"" + wdir + "\" key=clear", 120000));
                        try
                        {
                            string hosts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers\\etc\\hosts");
                            if (File.Exists(hosts)) File.Copy(hosts, Path.Combine(d4, "hosts.txt"), true);
                        }
                        catch { }
                        summary.Add("网络配置：IP / 路由 / WiFi / hosts / 映射驱动器");
                        LogLine("  已导出网络配置");
                    }
                    else if (k == "registry")
                    {
                        LogLine("▶ 导出注册表关键项");
                        int okc = 0;
                        if (RegExport("HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", Path.Combine(d5, "HKLM_Run.reg"))) okc++;
                        if (RegExport("HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Run", Path.Combine(d5, "HKLM_Run_WOW64.reg"))) okc++;
                        if (RegExport("HKCU\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run", Path.Combine(d5, "HKCU_Run.reg"))) okc++;
                        if (RegExport("HKLM\\SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Environment", Path.Combine(d5, "HKLM_环境变量.reg"))) okc++;
                        if (RegExport("HKCU\\Environment", Path.Combine(d5, "HKCU_环境变量.reg"))) okc++;
                        summary.Add("注册表：导出 " + okc + " 个关键分支");
                        LogLine("  已导出 " + okc + " 个分支");
                    }
                    else if (k == "users")
                    {
                        LogLine("▶ 统计用户资料");
                        try
                        {
                            WriteText(Path.Combine(d6, "用户资料清单.txt"), BuildUserProfileText());
                            summary.Add("用户资料：各用户目录占用统计（需手工复制文件）");
                            LogLine("  已生成用户资料清单");
                        }
                        catch (Exception ex) { failed.Add("用户资料：" + ex.Message); LogLine("  失败：" + ex.Message); }
                    }
                    else if (k == "activation")
                    {
                        LogLine("▶ 采集激活信息");
                        string a1 = RunTool("cmd.exe", "/c cscript //nologo %windir%\\system32\\slmgr.vbs /dli", 60000);
                        string a2 = RunTool("cmd.exe", "/c cscript //nologo %windir%\\system32\\slmgr.vbs /dlv", 60000);
                        WriteText(Path.Combine(d7, "Windows激活状态.txt"), a1);
                        WriteText(Path.Combine(d7, "Windows激活详情.txt"), a2);
                        summary.Add("激活信息：激活状态 / 详情");
                        LogLine("  已导出激活信息");
                    }
                    else if (k == "shares")
                    {
                        LogLine("▶ 导出共享与权限");
                        try
                        {
                            WriteText(Path.Combine(d8, "共享清单.txt"), BuildShares());
                            summary.Add("共享：共享列表与路径");
                            LogLine("  已导出共享清单");
                        }
                        catch (Exception ex) { failed.Add("共享：" + ex.Message); LogLine("  失败：" + ex.Message); }
                    }
                    else if (k == "printers")
                    {
                        LogLine("▶ 导出打印机清单");
                        try
                        {
                            WriteText(Path.Combine(d8, "打印机清单.txt"), BuildPrinters());
                            summary.Add("打印机：清单与端口");
                            LogLine("  已导出打印机清单");
                        }
                        catch (Exception ex) { failed.Add("打印机：" + ex.Message); LogLine("  失败：" + ex.Message); }
                    }
                    else if (k == "tasks")
                    {
                        LogLine("▶ 导出计划任务与服务");
                        WriteText(Path.Combine(d9, "计划任务.csv"), RunTool("schtasks.exe", "/query /fo CSV /v", 120000));
                        WriteText(Path.Combine(d9, "自启服务.txt"), RunTool("cmd.exe", "/c sc query type= service state= all", 60000));
                        summary.Add("计划任务与服务：计划任务 / 自启服务");
                        LogLine("  已导出计划任务与服务");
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
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (!IsDisposed)
                        {
                            Fusion.Dlg.Show(this, "备份完成。\r\n\r\n目录：" + dir + "\r\n文件数：" + files +
                                (failed.Count > 0 ? "\r\n\r\n需人工处理：" + failed.Count + " 项（见清单）" : ""),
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

        private static string BuildSystemInfo()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("重装前系统信息");
            sb.AppendLine("============================================================");
            sb.AppendLine("采集时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("计算机名：" + Environment.MachineName);
            sb.AppendLine("当前用户：" + Environment.UserDomainName + "\\" + Environment.UserName);
            sb.AppendLine("操作系统：" + Environment.OSVersion.VersionString);
            sb.AppendLine("系统目录：" + Environment.SystemDirectory);
            sb.AppendLine("64 位系统：" + Environment.Is64BitOperatingSystem);
            sb.AppendLine("处理器数：" + Environment.ProcessorCount);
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
            sb.AppendLine("域/工作组：" + Environment.UserDomainName);
            sb.AppendLine("");
            sb.AppendLine("逻辑磁盘：");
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
            sb.AppendLine("已安装更新（最近 30 个）：");
            string hf = RunTool("wmic.exe", "qfe get HotFixID,InstalledOn /format:csv", 120000);
            sb.AppendLine(hf);
            sb.AppendLine("");
            sb.AppendLine("主板/BIOS：");
            sb.AppendLine(RunTool("wmic.exe", "bios get Manufacturer,Name,SerialNumber,ReleaseDate /format:list", 60000));
            return sb.ToString();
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

        private static string BuildUserProfileText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("用户资料清单（只统计，不复制文件；请手工复制到移动硬盘）");
            sb.AppendLine("======================================================================");
            string[] folders = new string[] { "Desktop", "Documents", "Pictures", "Downloads", "Favorites", "Videos", "Music" };
            string[] roots = new string[0];
            try
            {
                string users = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "Users");
                if (Directory.Exists(users)) roots = Directory.GetDirectories(users);
            }
            catch { }
            if (roots.Length == 0) roots = new string[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
            for (int i = 0; i < roots.Length; i++)
            {
                string name = Path.GetFileName(roots[i]);
                if (name.Equals("Public", StringComparison.OrdinalIgnoreCase) || name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Default User", StringComparison.OrdinalIgnoreCase) || name.StartsWith("All Users", StringComparison.OrdinalIgnoreCase)) continue;
                sb.AppendLine("");
                sb.AppendLine("用户：" + name + "   （" + roots[i] + "）");
                for (int f = 0; f < folders.Length; f++)
                {
                    string p = Path.Combine(roots[i], folders[f]);
                    if (!Directory.Exists(p)) continue;
                    long size = 0;
                    int count = 0;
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
                    sb.AppendLine("  " + Pad(folders[f], 12) + count.ToString().PadLeft(6) + " 个文件   " + SizeText(size));
                }
                string[] biz = new string[] {
                    Path.Combine(Path.Combine(roots[i], "Documents"), "WeChat Files"),
                    Path.Combine(Path.Combine(roots[i], "Documents"), "Tencent Files"),
                    Path.Combine(Path.Combine(roots[i], "Documents"), "WXWork")
                };
                for (int b = 0; b < biz.Length; b++)
                    if (Directory.Exists(biz[b])) sb.AppendLine("  业务数据：" + biz[b] + "   ← 记得单独备份");
            }
            sb.AppendLine("");
            sb.AppendLine("提醒：桌面 / 文档 / 图片 / 下载 / 收藏夹 建议整体复制；微信、QQ 接收文件默认在「文档」下。");
            return sb.ToString();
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

        private static string BuildShares()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("共享列表");
            sb.AppendLine("============================================================");
            string outp = RunTool("powershell.exe", "-NoProfile -Command \"Get-SmbShare | ForEach-Object { $_.Name + '  ->  ' + $_.Path + '  ' + $_.Description }\"", 60000);
            sb.AppendLine(outp);
            sb.AppendLine("");
            sb.AppendLine("共享权限：");
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-SmbShare | ForEach-Object { $n=$_.Name; Get-SmbShareAccess -Name $n | ForEach-Object { $n + '  ' + $_.AccountName + ' = ' + $_.AccessRight } }\"", 90000));
            return sb.ToString();
        }

        private static string BuildPrinters()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("打印机清单");
            sb.AppendLine("============================================================");
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-Printer | Select-Object Name,DriverName,PortName,Shared,ShareName | Format-Table -AutoSize | Out-String -Width 200\"", 90000));
            sb.AppendLine("");
            sb.AppendLine("打印机端口：");
            sb.AppendLine(RunTool("powershell.exe", "-NoProfile -Command \"Get-PrinterPort | Select-Object Name,PrinterHostAddress,PortNumber | Format-Table -AutoSize | Out-String -Width 200\"", 60000));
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
