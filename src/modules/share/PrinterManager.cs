using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace ShareManager
{
    // ───────────────────────── 共享打印机 ─────────────────────────

    class PrinterInfo
    {
        public string Name;
        public string Driver;
        public string Port;
        public bool Shared;
        public string ShareName;
        public string Status;
    }

    static class PrinterService
    {
        static string Q(string s) { return (s == null ? "" : s).Replace("'", "''"); }

        /// <summary>读取本机全部打印机（含是否已共享、共享名）—— 用 WMI，兼容 Windows 8/8.1/10/11</summary>
        public static List<PrinterInfo> List()
        {
            List<PrinterInfo> res = new List<PrinterInfo>();
            string outp = ShareService.RunPS(
                "Get-WmiObject -Class Win32_Printer | ForEach-Object { $_.Name + '|' + $_.DriverName + '|' + $_.PortName + '|' + $_.Shared + '|' + $_.ShareName + '|' + $_.PrinterStatus + '|' + $_.WorkOffline }\r\n");
            foreach (string raw in outp.Split('\n'))
            {
                string line = raw.Trim('\r', ' ', '\t');
                if (line.Length == 0) continue;
                string[] p = line.Split('|');
                if (p.Length < 6) continue;
                PrinterInfo it = new PrinterInfo();
                it.Name = p[0];
                it.Driver = p[1];
                it.Port = p[2];
                it.Shared = string.Equals(p[3], "True", StringComparison.OrdinalIgnoreCase);
                it.ShareName = p[4];
                bool offline = p.Length > 6 && string.Equals(p[6], "True", StringComparison.OrdinalIgnoreCase);
                it.Status = offline ? "脱机" : StatusText(p[5]);
                res.Add(it);
            }
            return res;
        }

        static string StatusText(string code)
        {
            switch ((code == null ? "" : code).Trim())
            {
                case "3": return "空闲";
                case "4": return "正在打印";
                case "5": return "预热中";
                case "6": return "已暂停";
                case "7": return "脱机";
                case "2": return "未知";
                case "": return "—";
                default: return code;
            }
        }

        public static string Share(string printer, string shareName)
        {
            string r = ShareService.RunPS(
                "try { $p=Get-WmiObject -Class Win32_Printer -Filter \"Name='" + Q(printer) + "'\";\r\n" +
                "if(-not $p){ 'ERR:找不到这台打印机' } else {\r\n" +
                "  $p.Shared=$true; $p.ShareName='" + Q(shareName) + "';\r\n" +
                "  $r=$p.Put(); if($r.ReturnValue -eq 0){ 'OK' } else { 'ERR:返回码 '+$r.ReturnValue } } }\r\n" +
                "catch { 'ERR:' + $_.Exception.Message }\r\n");
            return r.Trim();
        }

        public static string Unshare(string printer)
        {
            string r = ShareService.RunPS(
                "try { $p=Get-WmiObject -Class Win32_Printer -Filter \"Name='" + Q(printer) + "'\";\r\n" +
                "if(-not $p){ 'ERR:找不到这台打印机' } else {\r\n" +
                "  $p.Shared=$false;\r\n" +
                "  $r=$p.Put(); if($r.ReturnValue -eq 0){ 'OK' } else { 'ERR:返回码 '+$r.ReturnValue } } }\r\n" +
                "catch { 'ERR:' + $_.Exception.Message }\r\n");
            return r.Trim();
        }

        /// <summary>让本机连接对方共享出来的打印机（会触发驱动安装）</summary>
        public static void Connect(string unc)
        {
            ProcessStartInfo psi = new ProcessStartInfo("rundll32.exe",
                "printui.dll,PrintUIEntry /in /n \"" + unc + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = false;
            Process.Start(psi);
        }

        /// <summary>把打印机名整理成合法的共享名</summary>
        public static string SuggestShareName(string printer)
        {
            string s = Regex.Replace(printer == null ? "" : printer, @"[\\/:*?""<>|\s]+", "_");
            if (s.Length == 0) s = "Printer";
            if (s.Length > 40) s = s.Substring(0, 40);
            return s;
        }

        /// <summary>
        /// 修复连接共享打印机时的 709 / 0x0000011b（RPC 服务器不可用）等问题。
        /// 关闭打印服务的 RPC 隐私验证、放开点对点驱动安装限制、重启 Print Spooler。
        /// </summary>
        public static string FixRpc()
        {
            string script =
                "$o=New-Object System.Collections.ArrayList;\r\n" +
                "try {" +
                "  $bak=Join-Path $env:TEMP ('PrintReg_' + (Get-Date -Format yyyyMMdd_HHmmss) + '.reg');" +
                "  & reg.exe export 'HKLM\\SYSTEM\\CurrentControlSet\\Control\\Print' $bak /y | Out-Null;" +
                "  if(Test-Path $bak){ [void]$o.Add('OK|动手前已备份打印注册表: ' + $bak) } else { [void]$o.Add('WARN|注册表备份没成功，仍继续') }" +
                "} catch { [void]$o.Add('WARN|注册表备份出错，仍继续') }\r\n" +
                "try {" +
                "  New-Item -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Print' -Force | Out-Null;" +
                "  Set-ItemProperty -Path 'HKLM:\\SYSTEM\\CurrentControlSet\\Control\\Print' -Name 'RpcAuthnLevelPrivacyEnabled' -Value 0 -Type DWord -Force;" +
                "  [void]$o.Add('OK|已关闭打印服务的 RPC 隐私验证')" +
                "} catch { [void]$o.Add('ERR|RPC 设置失败: ' + $_.Exception.Message) }\r\n" +
                "try {" +
                "  $p='HKLM:\\SOFTWARE\\Policies\\Microsoft\\Windows NT\\Printers\\PointAndPrint';" +
                "  New-Item -Path $p -Force | Out-Null;" +
                "  Set-ItemProperty -Path $p -Name 'RestrictDriverInstallationToAdministrators' -Value 0 -Type DWord -Force;" +
                "  [void]$o.Add('OK|已允许账户安装点对点打印驱动')" +
                "} catch { [void]$o.Add('ERR|驱动策略设置失败: ' + $_.Exception.Message) }\r\n" +
                "try {" +
                "  Set-Service -Name Spooler -StartupType Automatic -ErrorAction Stop;" +
                "  Stop-Service -Name Spooler -Force -ErrorAction SilentlyContinue;" +
                "  Start-Sleep -Milliseconds 800;" +
                "  $ok=$false;" +
                "  for($i=1;$i -le 3;$i++){" +
                "    try { Start-Service -Name Spooler -ErrorAction Stop } catch {}" +
                "    Start-Sleep -Milliseconds 1800;" +
                "    if((Get-Service -Name Spooler).Status -eq 'Running'){ $ok=$true; break }" +
                "  };" +
                "  if($ok){ [void]$o.Add('OK|打印后台处理服务已重启') } else { [void]$o.Add('ERR|打印服务没能启动，请重启电脑后再试') }" +
                "} catch { [void]$o.Add('ERR|重启打印服务失败: ' + $_.Exception.Message) }\r\n" +
                "$o -join ([char]13 + [char]10)\r\n";
            return ShareService.RunPS(script).Trim();
        }

        /// <summary>
        /// 开启 LPD/LPR：装「LPD 打印服务」（别人能用 lpr 把文件打过来）
        /// 和「LPR 端口监视器」（本机能建 LPR 端口连出去），启动 LPDSVC、放行 515 端口。
        /// </summary>
        public static string EnableLpd()
        {
            string script =
                "$o=New-Object System.Collections.ArrayList;\r\n" +
                "$c1=@('Printing-Foundation-LPDPrintService','LPDPrintService');\r\n" +
                "$c2=@('Printing-Foundation-LPRPortMonitor','LPRPortMonitor');\r\n" +
                "function En($names,$ok,$bad){\r\n" +
                "  $codes=@();\r\n" +
                "  foreach($n in $names){\r\n" +
                "    & dism.exe /online /enable-feature /featurename:$n /all /norestart | Out-Null;\r\n" +
                "    $codes += $LASTEXITCODE;\r\n" +
                "    if($LASTEXITCODE -eq 0 -or $LASTEXITCODE -eq 3010){ [void]$o.Add('OK|'+$ok); return }\r\n" +
                "  };\r\n" +
                "  [void]$o.Add('ERR|'+$bad+'（dism 返回 '+($codes -join ',')+'）')\r\n" +
                "}\r\n" +
                "En $c1 'LPD 打印服务（服务端）已安装' 'LPD 打印服务安装失败';\r\n" +
                "En $c2 'LPR 端口监视器（客户端）已安装' 'LPR 端口监视器安装失败';\r\n" +
                "try {\r\n" +
                "  $s=Get-Service -Name LPDSVC -ErrorAction SilentlyContinue;\r\n" +
                "  if($s){\r\n" +
                "    try { Set-Service -Name LPDSVC -StartupType Automatic -ErrorAction SilentlyContinue } catch { };\r\n" +
                "    if($s.Status -ne 'Running'){ Start-Service -Name LPDSVC -ErrorAction Stop };\r\n" +
                "    [void]$o.Add('OK|LPD 服务（LPDSVC）已启动')\r\n" +
                "  } else { [void]$o.Add('WARN|还没看到 LPDSVC 服务，重启电脑后才会出现') }\r\n" +
                "} catch { [void]$o.Add('ERR|启动 LPDSVC 失败: ' + $_.Exception.Message) }\r\n" +
                "try {\r\n" +
                "  $fw=New-Object -ComObject HNetCfg.FwPolicy2;\r\n" +
                "  $exist=$false;\r\n" +
                "  foreach($r in $fw.Rules){ if($r.Name -eq 'LPD 打印服务 (TCP 515)'){ $exist=$true; break } }\r\n" +
                "  if($exist){ [void]$o.Add('OK|防火墙 515 端口规则已存在') }\r\n" +
                "  else {\r\n" +
                "    $nr=New-Object -ComObject HNetFwRule;\r\n" +
                "    $nr.Name='LPD 打印服务 (TCP 515)'; $nr.Protocol=6; $nr.LocalPorts='515';\r\n" +
                "    $nr.Direction=1; $nr.Action=1; $nr.Enabled=$true; $nr.Profiles=0x7FFFFFFF;\r\n" +
                "    $fw.Rules.Add($nr);\r\n" +
                "    [void]$o.Add('OK|防火墙已放行 515 端口')\r\n" +
                "  }\r\n" +
                "} catch { [void]$o.Add('ERR|防火墙规则失败: ' + $_.Exception.Message) }\r\n" +
                "$o -join ([char]13 + [char]10)\r\n";
            return ShareService.RunPS(script).Trim();
        }
    }

    /// <summary>自绘风格的简单输入框（WinForms 没有 InputBox）</summary>
    class PrinterAskForm : Form
    {
        TextBox box;
        string result;

        PrinterAskForm(string title, string label, string def)
        {
            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(440, 152);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);

            Label lb = new Label();
            lb.Text = label;
            lb.AutoSize = true;
            lb.Location = new Point(22, 18);
            lb.ForeColor = Theme.TextSub;

            box = new TextBox();
            box.SetBounds(22, 44, 396, 27);
            box.Text = def;
            box.BorderStyle = BorderStyle.FixedSingle;
            box.Font = new Font("Microsoft YaHei", 9.5F);

            FlatButton ok = new FlatButton();
            ok.Text = "确定";
            ok.SetBounds(258, 98, 76, 32);
            ok.Fill = Theme.Primary;
            ok.Border = Theme.Primary;
            ok.TextColor = Color.White;
            ok.Click += delegate { result = box.Text.Trim(); DialogResult = DialogResult.OK; };

            FlatButton no = new FlatButton();
            no.Text = "取消";
            no.SetBounds(342, 98, 76, 32);
            no.Click += delegate { DialogResult = DialogResult.Cancel; };

            Controls.Add(lb);
            Controls.Add(box);
            Controls.Add(ok);
            Controls.Add(no);
            AcceptButton = ok;
            CancelButton = no;
            Ui.AttachForm(this);
            Shown += delegate { box.Focus(); box.SelectAll(); };
        }

        public static string Ask(IWin32Window owner, string title, string label, string def)
        {
            using (PrinterAskForm f = new PrinterAskForm(title, label, def))
            {
                if (f.ShowDialog(owner) == DialogResult.OK) return f.result;
            }
            return null;
        }
    }

    class PrinterForm : Form
    {
        ListView list;
        FlatButton btnRefresh;
        FlatButton btnShare;
        FlatButton btnUnshare;
        FlatButton btnConnect;
        FlatButton btnLpd;
        FlatButton btnClose;
        Label lblStat;
        List<PrinterInfo> data = new List<PrinterInfo>();
        bool busy;

        public PrinterForm()
        {
            Text = "共享打印机";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(940, 524);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = "共享打印机";
            title.Font = new Font("Microsoft YaHei", 11.5F, FontStyle.Bold);
            title.ForeColor = Theme.TextMain;
            title.AutoSize = true;
            title.Location = new Point(24, 14);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "把本机打印机共享给局域网，或让本机连接别人已经共享的打印机。";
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
            btnRefresh.Text = "重新读取";
            btnRefresh.SetBounds(24, 80, 96, 32);
            btnRefresh.Click += delegate { RefreshList(true); };
            Controls.Add(btnRefresh);

            btnShare = new FlatButton();
            btnShare.Text = "共享选中";
            btnShare.SetBounds(130, 80, 96, 32);
            btnShare.Fill = Theme.Primary;
            btnShare.Border = Theme.Primary;
            btnShare.TextColor = Color.White;
            btnShare.Click += delegate { ShareSelected(); };
            Controls.Add(btnShare);

            btnUnshare = new FlatButton();
            btnUnshare.Text = "取消共享";
            btnUnshare.SetBounds(236, 80, 96, 32);
            btnUnshare.Click += delegate { UnshareSelected(); };
            Controls.Add(btnUnshare);

            btnConnect = new FlatButton();
            btnConnect.Text = "连接网络打印机…";
            btnConnect.SetBounds(342, 80, 132, 32);
            btnConnect.Click += delegate { ConnectNetwork(); };
            Controls.Add(btnConnect);

            FlatButton btnFix = new FlatButton();
            btnFix.Text = "修复 709 错误";
            btnFix.SetBounds(484, 80, 110, 32);
            btnFix.Click += delegate { FixRpcError(); };
            Controls.Add(btnFix);

            btnLpd = new FlatButton();
            btnLpd.Text = "开启 LPD/LPR";
            btnLpd.SetBounds(604, 80, 110, 32);
            btnLpd.Click += delegate { EnableLpd(); };
            Controls.Add(btnLpd);

            Label tip = new Label();
            tip.Text = "双击某行可复制它的共享路径";
            tip.Font = new Font("Microsoft YaHei", 8F);
            tip.ForeColor = Theme.TextSub;
            tip.AutoSize = true;
            tip.Location = new Point(726, 88);
            Controls.Add(tip);

            ShadowHost outer = new ShadowHost();
            outer.SetBounds(24, 122, 892, 336);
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
            list.Columns.Add("打印机名称", 262);
            list.Columns.Add("驱动", 156);
            list.Columns.Add("端口", 124);
            list.Columns.Add("状态", 76);
            list.Columns.Add("共享名", 136);
            list.OwnerDraw = true;
            list.DrawColumnHeader += delegate(object s, DrawListViewColumnHeaderEventArgs e)
            {
                Rectangle fill = new Rectangle(e.Bounds.X, e.Bounds.Y, e.Bounds.Width + 60, e.Bounds.Height);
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
                Color fg = sel ? Color.White : Theme.TextMain;
                if (!sel)
                {
                    int ca = e.SubItem.ForeColor.ToArgb();
                    if (ca != SystemColors.WindowText.ToArgb() && ca != Theme.TextMain.ToArgb()) fg = e.SubItem.ForeColor;
                }
                Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 14), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, e.SubItem.Text, list.Font, tr, fg,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            list.DoubleClick += delegate { CopyUnc(); };
            Ui.FitLast(list);
            Ui.RoundControl(list, 11);
            card.Controls.Add(list);
            outer.Controls.Add(card);
            Controls.Add(outer);

            card.Resize += delegate { AdjustColumns(); };

            lblStat = new Label();
            lblStat.Font = new Font("Microsoft YaHei", 8.5F);
            lblStat.ForeColor = Theme.TextSub;
            lblStat.SetBounds(24, 470, 720, 22);
            lblStat.Text = "正在读取打印机…";
            Controls.Add(lblStat);

            btnClose = new FlatButton();
            btnClose.Text = "关闭";
            btnClose.SetBounds(840, 466, 76, 32);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);
            CancelButton = btnClose;

            Shown += delegate { RefreshList(true); };
        }

        void SetBusy(bool b)
        {
            busy = b;
            btnRefresh.Enabled = !b;
            btnShare.Enabled = !b;
            btnUnshare.Enabled = !b;
            btnConnect.Enabled = !b;
            btnLpd.Enabled = !b;
            Cursor = b ? Cursors.WaitCursor : Cursors.Default;
        }

        void AdjustColumns()
        {
            if (list == null || list.Columns.Count < 5) return;
            int used = list.Columns[0].Width + list.Columns[1].Width + list.Columns[2].Width + list.Columns[3].Width;
            int rest = list.ClientSize.Width - used;
            if (rest < 100) rest = 100;
            list.Columns[4].Width = rest;
        }

        void RefreshList(bool verbose)
        {
            if (busy) return;
            SetBusy(true);
            if (verbose) lblStat.Text = "正在读取打印机…";
            Thread t = new Thread(delegate()
            {
                List<PrinterInfo> res = null;
                try { res = PrinterService.List(); }
                catch { }
                if (IsDisposed) return;
                try { BeginInvoke((MethodInvoker)delegate { Fill(res); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void Fill(List<PrinterInfo> res)
        {
            if (IsDisposed) return;
            SetBusy(false);
            data = res == null ? new List<PrinterInfo>() : res;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (PrinterInfo it in data)
                {
                    ListViewItem row = new ListViewItem(it.Name);
                    row.SubItems.Add(it.Driver);
                    row.SubItems.Add(it.Port);
                    row.SubItems.Add(it.Shared ? "已共享" : "未共享");
                    row.SubItems.Add(it.Shared ? it.ShareName : "—");
                    row.Tag = it;
                    row.UseItemStyleForSubItems = false;
                    if (it.Shared)
                    {
                        row.SubItems[3].ForeColor = Theme.Ok;
                        row.SubItems[4].ForeColor = Theme.TextMain;
                    }
                    else
                    {
                        row.SubItems[3].ForeColor = Theme.TextSub;
                        row.SubItems[4].ForeColor = Theme.TextSub;
                    }
                    list.Items.Add(row);
                }
            }
            finally { list.EndUpdate(); }
            AdjustColumns();
            int maxH = list.Parent == null ? 336 : list.Parent.ClientSize.Height - 2;
            list.Height = Math.Max(56, Math.Min(maxH, 27 + data.Count * 28 + 2));

            int shared = 0;
            foreach (PrinterInfo it in data) if (it.Shared) shared++;
            if (data.Count == 0)
                lblStat.Text = "没有读到打印机。若确实装了打印机，请确认以管理员身份运行。";
            else
                lblStat.Text = "共 " + data.Count + " 台打印机，已共享 " + shared + " 台";
        }

        PrinterInfo Selected()
        {
            if (list.SelectedItems.Count == 0)
            {
                UiMsg.Show(this, "请先在列表里选一台打印机。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return null;
            }
            return list.SelectedItems[0].Tag as PrinterInfo;
        }

        void ShareSelected()
        {
            if (busy) return;
            PrinterInfo it = Selected();
            if (it == null) return;
            if (it.Shared)
            {
                UiMsg.Show(this, "这台打印机已经在共享了，共享名：" + it.ShareName, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string def = PrinterService.SuggestShareName(it.Name);
            string name = PrinterAskForm.Ask(this, "共享打印机", "给这台打印机起一个共享名（局域网里别人看到的名字）：", def);
            if (name == null) return;
            if (name.Length == 0) name = def;
            if (Regex.IsMatch(name, @"[\\/:*?""<>|]"))
            {
                UiMsg.Show(this, "共享名里不能有 \\ / : * ? \" < > | 这些字符。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SetBusy(true);
            lblStat.Text = "正在共享：" + it.Name + "…";
            string printer = it.Name;
            string share = name;
            Thread t = new Thread(delegate()
            {
                string r = "";
                try { r = PrinterService.Share(printer, share); }
                catch (Exception ex) { r = "ERR:" + ex.Message; }
                if (IsDisposed) return;
                try { BeginInvoke((MethodInvoker)delegate { AfterShare(r, printer, share); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void AfterShare(string r, string printer, string share)
        {
            SetBusy(false);
            if (r.StartsWith("OK"))
            {
                string unc = "\\\\" + Environment.MachineName + "\\" + share;
                UiMsg.Show(this, "已共享。\r\n\r\n网络路径：\r\n" + unc + "\r\n\r\n（已复制到剪贴板，可以发给同事）",
                    "共享成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                try { Clipboard.SetText(unc); }
                catch { }
            }
            else
            {
                UiMsg.Show(this, "共享失败：\r\n" + r.Replace("ERR:", ""), "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            RefreshList(false);
        }

        void UnshareSelected()
        {
            if (busy) return;
            PrinterInfo it = Selected();
            if (it == null) return;
            if (!it.Shared)
            {
                UiMsg.Show(this, "这台打印机本来就没有共享。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (UiMsg.Show(this, "取消共享“" + it.Name + "”？\r\n（局域网里的人就看不到它了，本机打印不受影响）",
                "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            SetBusy(true);
            lblStat.Text = "正在取消共享：" + it.Name + "…";
            string printer = it.Name;
            Thread t = new Thread(delegate()
            {
                string r = "";
                try { r = PrinterService.Unshare(printer); }
                catch (Exception ex) { r = "ERR:" + ex.Message; }
                if (IsDisposed) return;
                try { BeginInvoke((MethodInvoker)delegate { AfterUnshare(r); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void AfterUnshare(string r)
        {
            SetBusy(false);
            if (r.StartsWith("OK"))
                UiMsg.Show(this, "已取消共享。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                UiMsg.Show(this, "操作失败：\r\n" + r.Replace("ERR:", ""), "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshList(false);
        }

        void ConnectNetwork()
        {
            string unc = PrinterAskForm.Ask(this, "连接网络打印机",
                "填对方电脑共享出来的打印机路径，格式：\\\\计算机名\\共享名", "\\\\" + Environment.MachineName + "\\");
            if (unc == null) return;
            unc = unc.Trim();
            if (unc.Length < 5 || !unc.StartsWith("\\\\") || unc.IndexOf('\\', 2) < 0)
            {
                UiMsg.Show(this, "路径要写成 \\\\计算机名\\共享名 的形式。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                PrinterService.Connect(unc);
                UiMsg.Show(this, "已发起连接：\r\n" + unc + "\r\n\r\n如果系统弹出“安装打印机驱动程序”的提示，请选择安装；\r\n装好后回到这个窗口点“重新读取”就能看到它。",
                    "已发起连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                UiMsg.Show(this, "连接失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void FixRpcError()
        {
            if (busy) return;
            string msg =
                "这个按钮用来解决连接共享打印机时出现的\r\n" +
                "  错误 709 / 0x0000011b（RPC 服务器不可用）\r\n\r\n" +
                "会做三件事：\r\n" +
                "  1) 关闭打印服务的 RPC 隐私验证\r\n" +
                "  2) 允许账户安装点对点打印驱动\r\n" +
                "  3) 重启打印后台处理服务（Print Spooler）\r\n\r\n" +
                "提醒：\r\n" +
                "  · 动手前会先把打印相关注册表备份到临时目录，出事能找回来；\r\n" +
                "  · 这会略微降低局域网打印的安全性，建议只在公司/家庭内网用；\r\n" +
                "  · 如果连的是别人的打印机，那台电脑上也要运行本程序、点一次这个按钮；\r\n" +
                "  · 重启打印服务时，正在打印的任务会被清掉。\r\n\r\n现在执行吗？";
            if (UiMsg.Show(this, msg, "修复打印机连接", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            SetBusy(true);
            lblStat.Text = "正在修复打印机连接问题…";
            Thread t = new Thread(delegate()
            {
                string r = "";
                try { r = PrinterService.FixRpc(); }
                catch (Exception ex) { r = "ERR|" + ex.Message; }
                if (IsDisposed) return;
                try { BeginInvoke((MethodInvoker)delegate { AfterFixRpc(r); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void AfterFixRpc(string r)
        {
            SetBusy(false);
            int ok = 0, bad = 0, warn = 0;
            string detail = "";
            foreach (string raw in r.Split('\n'))
            {
                string line = raw.Trim('\r', ' ', '\t');
                if (line.Length == 0) continue;
                if (line.StartsWith("OK|")) { ok++; detail += "✔ " + line.Substring(3) + "\r\n"; }
                else if (line.StartsWith("ERR|")) { bad++; detail += "✘ " + line.Substring(4) + "\r\n"; }
                else if (line.StartsWith("WARN|")) { warn++; detail += "! " + line.Substring(5) + "\r\n"; }
            }
            if (ok == 0 && bad == 0 && warn == 0)
            {
                UiMsg.Show(this, "修复没有返回结果，请确认以管理员身份运行本程序。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else if (bad == 0)
            {
                string tail = warn > 0 ? "\r\n" : "";
                UiMsg.Show(this, detail + tail + "修复完成。现在可以点「连接网络打印机…」再试一次。\r\n" +
                    "如果仍然报 709 / 0x0000011b，说明对方电脑上的打印服务也需要修，在那台电脑上运行本程序点同一个按钮。",
                    "修复成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                UiMsg.Show(this, detail + "\r\n有 " + bad + " 项没做成，通常是权限不足或打印服务被策略锁定。",
                    "修复结果", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            RefreshList(false);
        }

        void EnableLpd()
        {
            if (busy) return;
            string msg =
                "LPD/LPR 是老式但通用的打印协议，交换机、路由器、NAS、Linux、\r\n" +
                "老系统都用它发送打印任务。这一项默认在 Windows 里是关闭的。\r\n\r\n" +
                "点“是”会做四件事：\r\n" +
                "  1) 安装「LPD 打印服务」（把本机变成 LPD 打印服务器，监听 515 端口）\r\n" +
                "  2) 安装「LPR 端口监视器」（本机才能添加 LPR 端口连别的打印机）\r\n" +
                "  3) 启动 LPDSVC 服务并设为自动\r\n" +
                "  4) 在防火墙放行 TCP 515 入站\r\n\r\n" +
                "装完可能要重启电脑才完全生效。继续吗？";
            if (UiMsg.Show(this, msg, "开启 LPD/LPR 打印", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            SetBusy(true);
            lblStat.Text = "正在开启 LPD/LPR（可能要十几秒）…";
            Thread t = new Thread(delegate()
            {
                string r = "";
                try { r = PrinterService.EnableLpd(); }
                catch (Exception ex) { r = "ERR|" + ex.Message; }
                if (IsDisposed) return;
                try { BeginInvoke((MethodInvoker)delegate { AfterLpd(r); }); }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void AfterLpd(string r)
        {
            SetBusy(false);
            int ok = 0, bad = 0, warn = 0;
            string detail = "";
            foreach (string raw in r.Split('\n'))
            {
                string line = raw.Trim('\r', ' ', '\t');
                if (line.Length == 0) continue;
                if (line.StartsWith("OK|")) { ok++; detail += "✔ " + line.Substring(3) + "\r\n"; }
                else if (line.StartsWith("WARN|")) { warn++; detail += "！ " + line.Substring(5) + "\r\n"; }
                else if (line.StartsWith("ERR|")) { bad++; detail += "✘ " + line.Substring(4) + "\r\n"; }
            }
            if (ok == 0 && bad == 0 && warn == 0)
            {
                UiMsg.Show(this, "没有返回结果，请确认以管理员身份运行本程序。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string tail;
            if (bad > 0) tail = "\r\n有 " + bad + " 项没做成，通常是权限不足或系统组件缺失。";
            else if (warn > 0) tail = "\r\n基本就绪。" + (warn > 0 ? "重启电脑后 LPD 服务才会完全生效。" : "");
            else tail = "\r\n所有步骤都完成了。LPD 服务现在监听 515 端口。";
            tail += "\r\n\r\n对方（Linux / NAS / 交换机）添加打印机时这样填：\r\n" +
                "  队列名：打印机的共享名（在列表里能看到）\r\n" +
                "  地址：本机 IP 或 \\\\" + Environment.MachineName + "\r\n" +
                "  端口：515（LPD/LPR）\r\n" +
                "别忘了这台打印机自己要先在列表里点「共享选中」。";
            UiMsg.Show(this, detail + tail, bad > 0 ? "LPD 设置结果" : "LPD 已设置",
                MessageBoxButtons.OK, bad > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            RefreshList(false);
        }

        void CopyUnc()
        {
            PrinterInfo it = Selected();
            if (it == null) return;
            if (!it.Shared)
            {
                UiMsg.Show(this, "这台打印机还没有共享，先点“共享选中”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string unc = "\\\\" + Environment.MachineName + "\\" + it.ShareName;
            try
            {
                Clipboard.SetText(unc);
                lblStat.Text = "已复制：" + unc;
            }
            catch { }
        }
    }
}
