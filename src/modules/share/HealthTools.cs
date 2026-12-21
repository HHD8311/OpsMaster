using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ShareManager
{
    // ───────────────────────── 共享体检 ─────────────────────────

    class HealthItem
    {
        public string Key;      // 修复时用来定位
        public string Name;     // 检查项名称
        public string Value;    // 当前实际值
        public string Tip;      // 说明 / 建议
        public int Level;       // 0 正常，1 注意，2 异常
        public bool Fixable;    // 能否一键修复
    }

    static class HealthCheck
    {
        /// <summary>一次性把所有检查项采集回来，避免反复启动 PowerShell</summary>
        public static List<HealthItem> Scan()
        {
            string script =
                "$o=New-Object System.Collections.ArrayList;\r\n" +
                "function A($k,$v){[void]$o.Add($k+'='+$v)}\r\n" +
                "$srv=Get-Service LanmanServer -ErrorAction SilentlyContinue;\r\n" +
                "if($srv){A 'server' $srv.Status.ToString(); A 'startmode' $srv.StartType.ToString()}else{A 'server' 'NotFound'; A 'startmode' '?'}\r\n" +
                "$n=netstat -ano;\r\n" +
                "A 'p445' (($n | Select-String ':445 ' | Select-String 'LISTENING' | Measure-Object).Count);\r\n" +
                "A 'p139' (($n | Select-String ':139 ' | Select-String 'LISTENING' | Measure-Object).Count);\r\n" +
                "$a=0;$b=0;\r\n" +
                "try { $fw=New-Object -ComObject HNetCfg.FwPolicy2;\r\n" +
                "  foreach($r in $fw.Rules){ $g=$r.Grouping;\r\n" +
                "    if($g -eq '@FirewallAPI.dll,-28502'){ if(-not $r.Enabled){ $a=$a+1 } }\r\n" +
                "    elseif($g -eq '@FirewallAPI.dll,-32752'){ if(-not $r.Enabled){ $b=$b+1 } } } } catch { }\r\n" +
                "A 'fwshare' $a; A 'fwdisc' $b;\r\n" +
                "if(Get-Command Get-NetConnectionProfile -ErrorAction SilentlyContinue){\r\n" +
                "  $p=Get-NetConnectionProfile -ErrorAction SilentlyContinue;\r\n" +
                "  A 'prof' (($p | ForEach-Object { $_.NetworkCategory.ToString() }) -join ',');\r\n" +
                "  A 'profname' (($p | ForEach-Object { $_.Name }) -join ',');\r\n" +
                "} else {\r\n" +
                "  $c1=@(); $c2=@();\r\n" +
                "  Get-ChildItem 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\NetworkList\\Profiles' -ErrorAction SilentlyContinue | ForEach-Object {\r\n" +
                "    $q=Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue;\r\n" +
                "    if($q -and $q.ProfileName){ $c2=$c2+$q.ProfileName; if($q.Category -eq 1){$c1=$c1+'Private'}elseif($q.Category -eq 2){$c1=$c1+'DomainAuthenticated'}else{$c1=$c1+'Public'} } };\r\n" +
                "  A 'prof' ($c1 -join ','); A 'profname' ($c2 -join ',');\r\n" +
                "}\r\n" +
                "$r=(Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\LanmanServer\\Parameters' -Name RestrictNullSessAccess -ErrorAction SilentlyContinue).RestrictNullSessAccess;\r\n" +
                "if($r -eq $null){A 'nullsess' '?'}else{A 'nullsess' $r}\r\n" +
                "$l=(Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Lsa' -Name LimitBlankPasswordUse -ErrorAction SilentlyContinue).LimitBlankPasswordUse;\r\n" +
                "if($l -eq $null){A 'blankpwd' '?'}else{A 'blankpwd' $l}\r\n" +
                "$g=Get-WmiObject -Class Win32_UserAccount -Filter \"LocalAccount=True AND Name='Guest'\" -ErrorAction SilentlyContinue;\r\n" +
                "if($g){ if($g.Disabled){A 'guest' 'False'}else{A 'guest' 'True'} }else{A 'guest' '?'}\r\n" +
                "if(Get-Command Get-SmbServerConfiguration -ErrorAction SilentlyContinue){\r\n" +
                "  $c=Get-SmbServerConfiguration -ErrorAction SilentlyContinue;\r\n" +
                "  if($c){A 'smb1' $c.EnableSMB1Protocol; A 'smbsign' $c.RequireSecuritySignature; A 'smbv1ok' '1'}else{A 'smb1' '?'; A 'smbsign' '?'; A 'smbv1ok' '1'}\r\n" +
                "} else {\r\n" +
                "  $k='HKLM:\\SYSTEM\\CurrentControlSet\\Services\\LanmanServer\\Parameters';\r\n" +
                "  $v1=(Get-ItemProperty $k -Name SMB1 -ErrorAction SilentlyContinue).SMB1;\r\n" +
                "  if($v1 -eq $null){A 'smb1' 'True'}else{A 'smb1' ($v1 -eq 1)}\r\n" +
                "  $v2=(Get-ItemProperty $k -Name RequireSecuritySignature -ErrorAction SilentlyContinue).RequireSecuritySignature;\r\n" +
                "  if($v2 -eq $null){A 'smbsign' 'False'}else{A 'smbsign' ($v2 -eq 1)}\r\n" +
                "  A 'smbv1ok' '1'\r\n" +
                "}\r\n" +
                "A 'host' $env:COMPUTERNAME;\r\n" +
                "A 'admin' ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator);\r\n" +
                "$o -join \"`n\"";

            Dictionary<string, string> d = new Dictionary<string, string>();
            string raw = "";
            try { raw = ShareService.RunPS(script); }
            catch { }
            foreach (string line in raw.Split('\n'))
            {
                string s = line.Trim().TrimEnd('\r');
                int i = s.IndexOf('=');
                if (i <= 0) continue;
                string k = s.Substring(0, i).Trim();
                string v = s.Substring(i + 1).Trim();
                if (!d.ContainsKey(k)) d.Add(k, v);
            }

            List<HealthItem> items = new List<HealthItem>();
            bool admin = Get(d, "admin") == "True" || Get(d, "admin") == "1";
            string host = Get(d, "host");

            // 1. SMB 服务
            string srv = Get(d, "server");
            string mode = Get(d, "startmode");
            {
                HealthItem it = new HealthItem();
                it.Key = "server";
                it.Name = "文件共享服务";
                it.Fixable = true;
                if (srv == "Running")
                {
                    it.Level = 0;
                    it.Value = "运行中（" + (mode == "Auto" ? "自动启动" : mode) + "）";
                    it.Tip = "Server 服务正常，别人可以访问你的共享";
                }
                else if (srv == "NotFound")
                {
                    it.Level = 2;
                    it.Value = "未找到该服务";
                    it.Fixable = false;
                    it.Tip = "系统缺少 LanmanServer 服务，可能被精简版系统移除";
                }
                else
                {
                    it.Level = 2;
                    it.Value = srv + "（应为 Running）";
                    it.Tip = "服务没运行，所有人都连不上，点「一键修复」启动";
                }
                items.Add(it);
            }

            // 2. 445 端口
            string p445 = Get(d, "p445");
            {
                HealthItem it = new HealthItem();
                it.Key = "p445";
                it.Name = "445 端口（SMB 主通道）";
                it.Fixable = true;
                if (p445 == "0" || p445 == "")
                {
                    it.Level = 2;
                    it.Value = "未监听";
                    it.Tip = "没有 445 别人连不上共享；多数是服务没启动导致";
                }
                else
                {
                    it.Level = 0;
                    it.Value = "正在监听";
                    it.Tip = "局域网访问共享走的就是这个端口";
                }
                items.Add(it);
            }

            // 3. 139 端口
            string p139 = Get(d, "p139");
            {
                HealthItem it = new HealthItem();
                it.Key = "p139";
                it.Name = "139 端口（NetBIOS）";
                it.Fixable = false;
                if (p139 == "0" || p139 == "")
                {
                    it.Level = 1;
                    it.Value = "未监听";
                    it.Tip = "只影响很老的设备（XP/老打印机）；Win10 之间靠 445 就够";
                }
                else
                {
                    it.Level = 0;
                    it.Value = "正在监听";
                    it.Tip = "老设备也能连上";
                }
                items.Add(it);
            }

            // 4. 防火墙：文件和打印机共享
            string fwshare = Get(d, "fwshare");
            {
                HealthItem it = new HealthItem();
                it.Key = "fwshare";
                it.Name = "防火墙 · 文件和打印机共享";
                it.Fixable = true;
                int bad;
                int.TryParse(fwshare, out bad);
                if (bad > 0)
                {
                    it.Level = 2;
                    it.Value = "有 " + bad + " 条规则未启用";
                    it.Tip = "防火墙把共享挡在外面，这是“我能连别人、别人连不上我”的头号原因";
                }
                else
                {
                    it.Level = 0;
                    it.Value = "规则已全部启用";
                    it.Tip = "";
                }
                items.Add(it);
            }

            // 5. 防火墙：网络发现
            string fwdisc = Get(d, "fwdisc");
            {
                HealthItem it = new HealthItem();
                it.Key = "fwdisc";
                it.Name = "防火墙 · 网络发现";
                it.Fixable = true;
                int bad;
                int.TryParse(fwdisc, out bad);
                if (bad > 0)
                {
                    it.Level = 1;
                    it.Value = "有 " + bad + " 条规则未启用";
                    it.Tip = "不开网络发现，局域网里看不到你的电脑名（\\计算机名 直接访问不受影响）";
                }
                else
                {
                    it.Level = 0;
                    it.Value = "规则已全部启用";
                    it.Tip = "";
                }
                items.Add(it);
            }

            // 6. 网络类型
            string prof = Get(d, "prof");
            string profname = Get(d, "profname");
            {
                HealthItem it = new HealthItem();
                it.Key = "prof";
                it.Name = "网络类型";
                it.Fixable = true;
                if (prof == "" || prof == ",")
                {
                    it.Level = 1;
                    it.Value = "没有活动连接";
                    it.Tip = "没连网络时无法判断";
                }
                else if (prof.IndexOf("Public", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    it.Level = 2;
                    it.Value = "公用网络" + (profname.Length > 0 ? "（" + profname + "）" : "");
                    it.Tip = "公用网络下系统会关掉共享发现，改成“专用网络”才能正常互通";
                }
                else if (prof.IndexOf("Private", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    it.Level = 0;
                    it.Value = "专用网络" + (profname.Length > 0 ? "（" + profname + "）" : "");
                    it.Tip = "适合在家里或公司局域网使用";
                }
                else
                {
                    it.Level = 1;
                    it.Value = prof;
                    it.Tip = "域网络由域控管理，一般无需修改";
                }
                items.Add(it);
            }

            // 7. 密码保护共享
            string nullsess = Get(d, "nullsess");
            {
                HealthItem it = new HealthItem();
                it.Key = "nullsess";
                it.Name = "密码保护共享";
                it.Fixable = true;
                if (nullsess == "1")
                {
                    it.Level = 0;
                    it.Value = "已开启";
                    it.Tip = "访问共享需要账号密码，安全";
                }
                else if (nullsess == "0")
                {
                    it.Level = 1;
                    it.Value = "已关闭";
                    it.Tip = "关闭后任何人都能匿名读取共享，只在自己完全信任的网络里这样做";
                }
                else
                {
                    it.Level = 1;
                    it.Value = "未设置（默认按开启处理）";
                    it.Tip = "可以点「一键修复」显式写成开启";
                }
                items.Add(it);
            }

            // 8. 空密码限制
            string blankpwd = Get(d, "blankpwd");
            {
                HealthItem it = new HealthItem();
                it.Key = "blankpwd";
                it.Name = "空密码账户限制";
                it.Fixable = true;
                if (blankpwd == "1")
                {
                    it.Level = 0;
                    it.Value = "已限制（不允许空密码远程登录）";
                    it.Tip = "";
                }
                else if (blankpwd == "0")
                {
                    it.Level = 1;
                    it.Value = "未限制";
                    it.Tip = "空密码账户也能远程登录，建议限制";
                }
                else
                {
                    it.Level = 0;
                    it.Value = "默认";
                    it.Tip = "";
                }
                items.Add(it);
            }

            // 9. 来宾账户
            string guest = Get(d, "guest");
            {
                HealthItem it = new HealthItem();
                it.Key = "guest";
                it.Name = "Guest 来宾账户";
                it.Fixable = true;
                if (guest == "True")
                {
                    it.Level = 1;
                    it.Value = "已启用";
                    it.Tip = "启用后对方可以不带账号访问（也常被安全软件报警）";
                }
                else if (guest == "False")
                {
                    it.Level = 0;
                    it.Value = "已禁用";
                    it.Tip = "推荐状态";
                }
                else
                {
                    it.Level = 0;
                    it.Value = "未知";
                    it.Tip = "某些精简系统查不到该账户";
                }
                items.Add(it);
            }

            // 10. SMB1
            string smb1 = Get(d, "smb1");
            {
                HealthItem it = new HealthItem();
                it.Key = "smb1";
                it.Name = "SMB1 协议";
                it.Fixable = false;
                if (smb1 == "True")
                {
                    it.Level = 1;
                    it.Value = "已启用";
                    it.Tip = "有安全风险；只有连很老的设备（XP、老 NAS、老打印机）才需要开着";
                }
                else if (smb1 == "False")
                {
                    it.Level = 0;
                    it.Value = "已关闭";
                    it.Tip = "推荐状态，Win10 之间互通不需要 SMB1";
                }
                else
                {
                    it.Level = 0;
                    it.Value = "未知";
                    it.Tip = "";
                }
                items.Add(it);
            }

            // 11. SMB 签名
            string sign = Get(d, "smbsign");
            {
                HealthItem it = new HealthItem();
                it.Key = "smbsign";
                it.Name = "SMB 签名";
                it.Fixable = false;
                if (sign == "True")
                {
                    it.Level = 1;
                    it.Value = "强制要求";
                    it.Tip = "很安全，但部分老 NAS 不支持签名会连不上";
                }
                else
                {
                    it.Level = 0;
                    it.Value = "不强制";
                    it.Tip = "兼容性更好";
                }
                items.Add(it);
            }

            // 12. 权限
            {
                HealthItem it = new HealthItem();
                it.Key = "admin";
                it.Name = "管理员权限";
                it.Fixable = false;
                if (admin)
                {
                    it.Level = 0;
                    it.Value = "已以管理员运行";
                    it.Tip = "可以读取服务、防火墙等关键信息";
                }
                else
                {
                    it.Level = 2;
                    it.Value = "未提权";
                    it.Tip = "部分检查项读不到，请右键“以管理员身份运行”";
                }
                items.Add(it);
            }
            return items;
        }

        static string Get(Dictionary<string, string> d, string k)
        {
            string v;
            return d.TryGetValue(k, out v) ? v : "";
        }

        /// <summary>执行单项修复，返回给用户看的说明</summary>
        public static string Fix(string key)
        {
            string script = null;
            switch (key)
            {
                case "server":
                case "p445":
                    script = "Set-Service -Name LanmanServer -StartupType Automatic -ErrorAction SilentlyContinue;\r\n" +
                             "Start-Service -Name LanmanServer -ErrorAction SilentlyContinue;\r\n" +
                             "(Get-Service LanmanServer).Status.ToString()";
                    break;
                case "fwshare":
                    script = "$fw=New-Object -ComObject HNetCfg.FwPolicy2;\r\n" +
                             "foreach($r in $fw.Rules){ if($r.Grouping -eq '@FirewallAPI.dll,-28502'){ try{ $r.Enabled=$true }catch{ } } }\r\n" +
                             "$n=0; foreach($r in $fw.Rules){ if($r.Grouping -eq '@FirewallAPI.dll,-28502' -and -not $r.Enabled){ $n=$n+1 } }; $n";
                    break;
                case "fwdisc":
                    script = "$fw=New-Object -ComObject HNetCfg.FwPolicy2;\r\n" +
                             "foreach($r in $fw.Rules){ if($r.Grouping -eq '@FirewallAPI.dll,-32752'){ try{ $r.Enabled=$true }catch{ } } }\r\n" +
                             "$n=0; foreach($r in $fw.Rules){ if($r.Grouping -eq '@FirewallAPI.dll,-32752' -and -not $r.Enabled){ $n=$n+1 } }; $n";
                    break;
                case "prof":
                    script = "Get-NetConnectionProfile -ErrorAction SilentlyContinue | Where-Object { $_.NetworkCategory -eq 'Public' } | Set-NetConnectionProfile -NetworkCategory Private -ErrorAction SilentlyContinue;\r\n" +
                             "((Get-NetConnectionProfile -ErrorAction SilentlyContinue | ForEach-Object { $_.NetworkCategory.ToString() }) -join ',')";
                    break;
                case "nullsess":
                    script = "$p='HKLM:\\SYSTEM\\CurrentControlSet\\Services\\LanmanServer\\Parameters';\r\n" +
                             "New-Item -Path $p -Force | Out-Null;\r\n" +
                             "New-ItemProperty -Path $p -Name RestrictNullSessAccess -Value 1 -PropertyType DWord -Force | Out-Null;\r\n" +
                             "'ok'";
                    break;
                case "blankpwd":
                    script = "$p='HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Lsa';\r\n" +
                             "New-ItemProperty -Path $p -Name LimitBlankPasswordUse -Value 1 -PropertyType DWord -Force | Out-Null;\r\n" +
                             "'ok'";
                    break;
                case "guest":
                    script = "net user guest /active:no | Out-Null;\r\n" +
                             "'ok'";
                    break;
                default:
                    return "该项无法自动修复。";
            }
            string r = "";
            try { r = ShareService.RunPS(script).Trim(); }
            catch (Exception ex) { return "修复失败：" + ex.Message; }
            return r.Length == 0 ? "已执行修复命令。" : "执行结果：" + r.Replace("\r", "").Replace("\n", " ");
        }

        /// <summary>一键修复全部可修项，返回逐项结果</summary>
        public static List<string> FixAll()
        {
            List<string> log = new List<string>();
            string[] keys = new string[] { "server", "p445", "fwshare", "fwdisc", "prof", "nullsess", "blankpwd", "guest" };
            foreach (string k in keys)
                log.Add(k + " → " + Fix(k));
            return log;
        }
    }

    class HealthForm : Form
    {
        ListView list;
        Label lblStat;
        FlatButton btnScan, btnFixAll, btnClose;
        List<HealthItem> data = new List<HealthItem>();
        bool busy;

        public HealthForm()
        {
            Text = "共享环境体检";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(760, 590);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = "共享环境体检";
            title.Font = new Font("Microsoft YaHei", 11.5F, FontStyle.Bold);
            title.ForeColor = Theme.TextMain;
            title.AutoSize = true;
            title.Location = new Point(24, 14);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "逐项检查别人能不能连上你的共享：服务、端口、防火墙、网络类型、密码保护、SMB 协议。";
            sub.Font = new Font("Microsoft YaHei", 8F);
            sub.ForeColor = Theme.TextSub;
            sub.AutoSize = true;
            sub.Location = new Point(26, 42);
            Controls.Add(sub);

            Panel line = new Panel();
            line.BackColor = Theme.Line;
            line.SetBounds(0, 68, ClientSize.Width, 1);
            Controls.Add(line);

            btnScan = new FlatButton();
            btnScan.Text = "重新检查";
            btnScan.SetBounds(24, 80, 96, 32);
            btnScan.Click += delegate { RunScan(); };
            Controls.Add(btnScan);

            btnFixAll = new FlatButton();
            btnFixAll.Text = "一键修复";
            btnFixAll.SetBounds(130, 80, 96, 32);
            btnFixAll.Fill = Theme.Primary;
            btnFixAll.Border = Theme.Primary;
            btnFixAll.TextColor = Color.White;
            btnFixAll.Click += delegate { RunFixAll(); };
            Controls.Add(btnFixAll);

            Label tip = new Label();
            tip.Text = "修复会改动服务启动方式、防火墙规则和网络类型，均可在系统设置里改回来。";
            tip.Font = new Font("Microsoft YaHei", 8F);
            tip.ForeColor = Theme.TextSub;
            tip.AutoSize = true;
            tip.Location = new Point(238, 88);
            Controls.Add(tip);

            ShadowHost outer = new ShadowHost();
            outer.SetBounds(24, 122, 712, 402);
            outer.Padding = new Padding(10, 10, 10, 10);

            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            card.Padding = new Padding(1, 1, 18, 1);
            Ui.Card(card, 12);

            list = new ListView();
            list.Dock = DockStyle.Top;
            list.Height = 60;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Theme.Card;
            list.ForeColor = Theme.TextMain;
            list.Font = new Font("Microsoft YaHei", 9F);
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            ImageList rows = new ImageList();
            rows.ImageSize = new Size(1, 28);
            list.SmallImageList = rows;
            list.Columns.Add("检查项", 190);
            list.Columns.Add("状态", 72);
            list.Columns.Add("当前情况", 168);
            list.Columns.Add("说明", 236);
            // 整行自绘：状态列的圆点用 FillEllipse 画真彩色（ListView 会把 “●” 字符画成黑点）
            list.OwnerDraw = true;
            list.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                Rectangle fill = new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width + 24, e.Bounds.Height);
                using (SolidBrush b = new SolidBrush(Theme.CardAlt)) e.Graphics.FillRectangle(b, fill);
                using (Pen pen = new Pen(Theme.LineSoft))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, new Font("Microsoft YaHei", 9F, FontStyle.Bold), tr,
                    Theme.TextSub, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            list.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { DrawRow(e.Graphics, e.Item, e.Bounds, e.Item.Selected); };
            list.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e) { e.DrawDefault = false; };
            list.DoubleClick += delegate { FixSelected(); };
            Ui.FitLast(list);
            Ui.RoundControl(list, 11);
            card.Controls.Add(list);
            outer.Controls.Add(card);
            Controls.Add(outer);

            card.Resize += delegate { AdjustColumns(); };

            lblStat = new Label();
            lblStat.Font = new Font("Microsoft YaHei", 8.5F);
            lblStat.ForeColor = Theme.TextSub;
            lblStat.SetBounds(24, 538, 560, 22);
            lblStat.Text = "正在检查…";
            Controls.Add(lblStat);

            btnClose = new FlatButton();
            btnClose.Text = "关闭";
            btnClose.SetBounds(660, 534, 76, 32);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);
            CancelButton = btnClose;

            Shown += delegate { RunScan(); };
        }

        void SetBusy(bool b)
        {
            busy = b;
            btnScan.Enabled = !b;
            btnFixAll.Enabled = !b;
            Cursor = b ? Cursors.WaitCursor : Cursors.Default;
        }

        /// <summary>让“说明”列吃掉剩余宽度，避免出现横向滚动条</summary>
        void AdjustColumns()
        {
            if (list == null || list.Columns.Count < 4) return;
            int used = list.Columns[0].Width + list.Columns[1].Width + list.Columns[2].Width;
            int rest = list.ClientSize.Width - used;
            if (rest < 120) rest = 120;
            list.Columns[3].Width = rest;
        }

        /// <summary>整行自绘：状态列画真彩色圆点 + 同色文字，其余列按主题着色</summary>
        void DrawRow(Graphics g, ListViewItem item, Rectangle bounds, bool sel)
        {
            HealthItem hi = item.Tag as HealthItem;
            Color back = sel ? Theme.Primary : Theme.Card;
            using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, bounds);

            int x = bounds.Left;
            for (int i = 0; i < list.Columns.Count && i < item.SubItems.Count; i++)
            {
                int w = list.Columns[i].Width;
                Rectangle cell = new Rectangle(x, bounds.Top, w, bounds.Height);
                if (cell.Right > bounds.Right) cell.Width = Math.Max(0, bounds.Right - cell.Left);

                if (i == 1)
                {
                    int lv0 = hi == null ? 0 : hi.Level;
                    Color dot = LevelColor(lv0);
                    int d = 9;
                    int cx = cell.Left + 9;
                    int cy = cell.Top + (cell.Height - d) / 2;
                    using (SolidBrush sb = new SolidBrush(dot)) g.FillEllipse(sb, cx, cy, d, d);
                    Rectangle tr = new Rectangle(cx + d + 7, cell.Top, cell.Width - d - 16, cell.Height);
                    TextRenderer.DrawText(g, LevelWord(lv0), list.Font, tr,
                        sel ? Color.White : dot,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                else
                {
                    Color fore = Theme.TextMain;
                    if (i == 2 && hi != null && hi.Level == 2) fore = Theme.Danger;
                    if (sel) fore = Color.White;
                    Rectangle tr = new Rectangle(cell.Left + 6, cell.Top, Math.Max(0, cell.Width - 10), cell.Height);
                    TextRenderer.DrawText(g, item.SubItems[i].Text, list.Font, tr, fore,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                }
                x += w;
            }
        }

        void RunScan()
        {
            if (busy) return;
            SetBusy(true);
            lblStat.Text = "正在检查服务、端口、防火墙、网络类型…（约 2～5 秒）";
            list.Items.Clear();
            list.Height = 60;
            Thread t = new Thread(delegate()
            {
                List<HealthItem> res = null;
                try { res = HealthCheck.Scan(); }
                catch { }
                if (IsDisposed) return;
                try { BeginInvoke((MethodInvoker)delegate { Fill(res); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void Fill(List<HealthItem> res)
        {
            if (IsDisposed) return;
            SetBusy(false);
            data = res == null ? new List<HealthItem>() : res;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (HealthItem it in data)
                {
                    ListViewItem row = new ListViewItem(it.Name);
                    row.SubItems.Add(LevelText(it.Level));
                    row.SubItems.Add(it.Value);
                    row.SubItems.Add(it.Tip);
                    row.Tag = it;
                    row.UseItemStyleForSubItems = false;
                    Color c = LevelColor(it.Level);
                    row.SubItems[1].ForeColor = c;
                    if (it.Level == 2) row.SubItems[2].ForeColor = Theme.Danger;
                    list.Items.Add(row);
                }
            }
            finally { list.EndUpdate(); }
            AdjustColumns();
            int maxH = list.Parent == null ? 400 : list.Parent.ClientSize.Height - 2;
            list.Height = Math.Max(56, Math.Min(maxH, 27 + data.Count * 28 + 2));

            int bad = 0, warn = 0;
            foreach (HealthItem it in data)
            {
                if (it.Level == 2) bad++;
                else if (it.Level == 1) warn++;
            }
            if (data.Count == 0)
                lblStat.Text = "检查失败：读不到系统信息，请确认以管理员身份运行。";
            else if (bad == 0 && warn == 0)
                lblStat.Text = "体检完成：全部 " + data.Count + " 项正常，共享环境健康。";
            else
                lblStat.Text = "体检完成：" + bad + " 项异常、" + warn + " 项需注意（双击某行可单独修复）。";
        }

        static string LevelWord(int lv)
        {
            if (lv == 2) return "异常";
            if (lv == 1) return "注意";
            return "正常";
        }

        static string LevelText(int lv)
        {
            if (lv == 2) return "● 异常";
            if (lv == 1) return "● 注意";
            return "● 正常";
        }

        static Color LevelColor(int lv)
        {
            if (lv == 2) return Theme.Danger;                    // 异常：红
            if (lv == 1) return Theme.Warn;                      // 注意 / 警告：黄
            return Theme.Ok;                                     // 正常：绿
        }

        void FixSelected()
        {
            if (busy || list.SelectedItems.Count == 0) return;
            HealthItem it = list.SelectedItems[0].Tag as HealthItem;
            if (it == null) return;
            if (!it.Fixable) { UiMsg.Show(this, "“" + it.Name + "”没有自动修复项：" + it.Tip, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            SetBusy(true);
            lblStat.Text = "正在修复：" + it.Name + "…";
            string key = it.Key;
            Thread t = new Thread(delegate()
            {
                string msg = HealthCheck.Fix(key);
                try { BeginInvoke((MethodInvoker)delegate { AfterFix(msg); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void RunFixAll()
        {
            if (busy) return;
            if (UiMsg.Show(this, "将依次修复：文件共享服务、防火墙共享/发现规则、公用网络改为专用、密码保护共享、空密码限制、禁用 Guest。\r\n\r\n继续吗？",
                "一键修复", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            SetBusy(true);
            lblStat.Text = "正在一键修复，请稍候…";
            Thread t = new Thread(delegate()
            {
                string msg = "";
                try
                {
                    List<string> log = HealthCheck.FixAll();
                    StringBuilder sb = new StringBuilder();
                    foreach (string s in log) sb.AppendLine("· " + s);
                    msg = sb.ToString();
                }
                catch (Exception ex) { msg = "修复失败：" + ex.Message; }
                try { BeginInvoke((MethodInvoker)delegate { AfterFix(msg); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void AfterFix(string msg)
        {
            if (IsDisposed) return;
            SetBusy(false);
            UiMsg.Show(this, msg, "修复结果", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RunScan();
        }
    }

    // ───────────────────────── 在线会话监控 ─────────────────────────

    class NetSession
    {
        public string Host, User, Client, Idle;
        public int OpenFiles;
    }

    static class SessionService
    {
        public static List<NetSession> List()
        {
            List<NetSession> result = new List<NetSession>();
            string output = Run("net session");
            foreach (string raw in output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                Match m = Regex.Match(line,
                    @"^\\\\(?<host>\S+)\s+(?<user>\S+)\s+(?<client>.+?)\s+(?<files>\d+)\s+(?<idle>[\d:]+)\s*$");
                if (!m.Success) continue;
                NetSession s = new NetSession();
                s.Host = m.Groups["host"].Value;
                s.User = m.Groups["user"].Value;
                s.Client = m.Groups["client"].Value.Trim();
                int f;
                int.TryParse(m.Groups["files"].Value, out f);
                s.OpenFiles = f;
                s.Idle = m.Groups["idle"].Value;
                result.Add(s);
            }
            return result;
        }

        /// <summary>列出某个会话打开的文件</summary>
        public static List<string> Files(NetSession s)
        {
            List<string> files = new List<string>();
            string output = Run("net session \\\\" + s.Host + " /list");
            bool started = false;
            foreach (string raw in output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.IndexOf("-----") > 0) { started = true; continue; }
                if (!started) continue;
                string t = line.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("命令成功完成") || t.StartsWith("The command completed")) continue;
                files.Add(t);
            }
            return files;
        }

        public static string Disconnect(NetSession s)
        {
            string output = Run("net session \\\\" + s.Host + " /delete /y");
            string t = output.Trim();
            if (t.Length == 0) return "已断开 " + s.Host;
            return t;
        }

        static string Run(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c " + args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                try { psi.StandardOutputEncoding = Encoding.GetEncoding(936); } catch { }
                StringBuilder sb = new StringBuilder();
                using (Process p = Process.Start(psi))
                {
                    // 异步收输出 + 超时，避免 net session 卡住时界面假死
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) sb.AppendLine(e.Data);
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(120000))
                    {
                        try { p.Kill(); }
                        catch { }
                    }
                    else
                    {
                        p.WaitForExit();
                    }
                    return sb.ToString();
                }
            }
            catch { return ""; }
        }
    }

    class SessionForm : Form
    {
        ListView list;
        Label lblStat;
        FlatButton btnRefresh, btnKick, btnClose;
        CheckBox chkAuto;
        System.Windows.Forms.Timer timer;
        bool busy;

        public SessionForm()
        {
            Text = "在线会话监控";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(720, 440);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = "在线会话监控";
            title.Font = new Font("Microsoft YaHei", 11.5F, FontStyle.Bold);
            title.ForeColor = Theme.TextMain;
            title.AutoSize = true;
            title.Location = new Point(24, 14);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "谁正在连你的共享、打开了几个文件、空闲多久。双击一行可以看他打开了哪些文件。";
            sub.Font = new Font("Microsoft YaHei", 8F);
            sub.ForeColor = Theme.TextSub;
            sub.AutoSize = true;
            sub.Location = new Point(26, 42);
            Controls.Add(sub);

            Panel line = new Panel();
            line.BackColor = Theme.Line;
            line.SetBounds(0, 68, ClientSize.Width, 1);
            Controls.Add(line);

            btnRefresh = new FlatButton();
            btnRefresh.Text = "刷新";
            btnRefresh.SetBounds(24, 80, 76, 32);
            btnRefresh.Click += delegate { RefreshList(false); };
            Controls.Add(btnRefresh);

            btnKick = new FlatButton();
            btnKick.Text = "断开选中";
            btnKick.SetBounds(110, 80, 100, 32);
            btnKick.Fill = Color.FromArgb(254, 242, 242);
            btnKick.Border = Color.FromArgb(246, 196, 196);
            btnKick.TextColor = Theme.Danger;
            btnKick.Click += delegate { Kick(); };
            Controls.Add(btnKick);

            chkAuto = new Ui.DarkCheck();
            chkAuto.Text = "每 3 秒自动刷新";
            chkAuto.AutoSize = true;
            chkAuto.Location = new Point(226, 88);
            chkAuto.CheckedChanged += delegate
            {
                if (chkAuto.Checked) timer.Start();
                else timer.Stop();
            };
            Controls.Add(chkAuto);

            ShadowHost outer = new ShadowHost();
            outer.SetBounds(24, 122, 672, 236);
            outer.Padding = new Padding(10, 10, 10, 10);

            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            card.Padding = new Padding(1, 1, 18, 1);
            Ui.Card(card, 12);

            list = new ListView();
            list.Dock = DockStyle.Top;
            list.Height = 60;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Theme.Card;
            list.ForeColor = Theme.TextMain;
            list.Font = new Font("Microsoft YaHei", 9F);
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            ImageList rows = new ImageList();
            rows.ImageSize = new Size(1, 28);
            list.SmallImageList = rows;
            list.Columns.Add("计算机", 150);
            list.Columns.Add("登录账户", 140);
            list.Columns.Add("客户端系统", 190);
            list.Columns.Add("打开文件", 74);
            list.Columns.Add("空闲", 80);
            list.OwnerDraw = true;
            list.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                Rectangle fill = new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width + 24, e.Bounds.Height);
                using (SolidBrush b = new SolidBrush(Theme.CardAlt)) e.Graphics.FillRectangle(b, fill);
                using (Pen pen = new Pen(Theme.LineSoft))
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, new Font("Microsoft YaHei", 9F, FontStyle.Bold), tr,
                    Theme.TextSub, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            list.DrawItem += delegate(object s, DrawListViewItemEventArgs e) { };
            list.DrawSubItem += delegate(object s, DrawListViewSubItemEventArgs e)
            {
                bool sel = e.Item.Selected;
                Color bg = sel ? Theme.Primary : (e.ItemIndex % 2 == 1 ? Theme.CardAlt : Theme.Card);
                using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 14), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, list.Font, tr, sel ? Color.White : Theme.TextMain,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            list.DoubleClick += delegate { ShowFiles(); };
            Ui.FitLast(list);
            Ui.RoundControl(list, 11);
            card.Controls.Add(list);
            outer.Controls.Add(card);
            Controls.Add(outer);

            lblStat = new Label();
            lblStat.Font = new Font("Microsoft YaHei", 8.5F);
            lblStat.ForeColor = Theme.TextSub;
            lblStat.SetBounds(24, 372, 520, 22);
            lblStat.Text = "正在读取…";
            Controls.Add(lblStat);

            btnClose = new FlatButton();
            btnClose.Text = "关闭";
            btnClose.SetBounds(620, 366, 76, 32);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);
            CancelButton = btnClose;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 3000;
            timer.Tick += delegate { if (!busy && Visible) RefreshList(true); };

            Shown += delegate { RefreshList(false); };
            FormClosed += delegate { timer.Stop(); timer.Dispose(); };
        }

        void RefreshList(bool silent)
        {
            if (busy) return;
            busy = true;
            if (!silent) { btnRefresh.Enabled = false; lblStat.Text = "正在读取在线会话…"; }
            Thread t = new Thread(delegate()
            {
                List<NetSession> res = null;
                try { res = SessionService.List(); }
                catch { }
                try { BeginInvoke((MethodInvoker)delegate { Fill(res, silent); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void Fill(List<NetSession> res, bool silent)
        {
            if (IsDisposed) return;
            busy = false;
            btnRefresh.Enabled = true;
            string keepHost = "";
            if (list.SelectedItems.Count > 0)
            {
                NetSession cur = list.SelectedItems[0].Tag as NetSession;
                if (cur != null) keepHost = cur.Host;
            }
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                if (res != null)
                {
                    foreach (NetSession s in res)
                    {
                        ListViewItem row = new ListViewItem(s.Host);
                        row.SubItems.Add(s.User);
                        row.SubItems.Add(s.Client);
                        row.SubItems.Add(s.OpenFiles.ToString());
                        row.SubItems.Add(s.Idle);
                        row.Tag = s;
                        list.Items.Add(row);
                        if (keepHost.Length > 0 && s.Host == keepHost) row.Selected = true;
                    }
                }
            }
            finally { list.EndUpdate(); }

            int maxH = list.Parent == null ? 236 : list.Parent.ClientSize.Height - 2;
            list.Height = Math.Max(56, Math.Min(maxH, 27 + list.Items.Count * 28 + 2));

            int n = list.Items.Count;
            if (n == 0)
                lblStat.Text = "当前没有人连接你的共享。";
            else
                lblStat.Text = "共 " + n + " 个在线会话" + (silent ? "（自动刷新）" : "") + "。";
        }

        void Kick()
        {
            if (list.SelectedItems.Count == 0) { UiMsg.Show(this, "请先选择一个会话。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            NetSession s = list.SelectedItems[0].Tag as NetSession;
            if (s == null) return;
            if (UiMsg.Show(this, "断开 " + s.Host + " 的连接？对方正在进行的文件传输会中断。", "确认断开",
                MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            string msg = SessionService.Disconnect(s);
            lblStat.Text = msg;
            RefreshList(false);
        }

        void ShowFiles()
        {
            if (list.SelectedItems.Count == 0) return;
            NetSession s = list.SelectedItems[0].Tag as NetSession;
            if (s == null) return;
            Cursor = Cursors.WaitCursor;
            List<string> files = SessionService.Files(s);
            Cursor = Cursors.Default;
            if (files.Count == 0)
            {
                UiMsg.Show(this, s.Host + " 当前没有打开的文件（只是建立了会话）。", "打开的文件", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(s.Host + " 打开了 " + files.Count + " 个文件：");
            sb.AppendLine();
            int n = Math.Min(files.Count, 30);
            for (int i = 0; i < n; i++) sb.AppendLine(files[i]);
            if (files.Count > n) sb.AppendLine("…（还有 " + (files.Count - n) + " 个）");
            UiMsg.Show(this, sb.ToString(), "打开的文件", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
