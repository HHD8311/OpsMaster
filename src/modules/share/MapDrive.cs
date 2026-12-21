using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ShareManager
{
    static class MapService
    {
        public static string[] CommonDrives()
        {
            List<string> l = new List<string>();
            for (char c = 'Z'; c >= 'P'; c--) l.Add(c.ToString() + ":");
            return l.ToArray();
        }

        public static bool IsDriveUsed(string drive)
        {
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (string.Equals(d.Name, drive + "\\", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        static string Q(string s)
        {
            return "\"" + (s == null ? "" : s.Replace("\"", "")) + "\"";
        }

        // 交给 net.exe 的参数：结尾连续的 '\' 数量翻倍，否则 "D:\" 会把后面的引号吃掉
        static string QArg(string s)
        {
            string v = (s == null ? "" : s).Replace("\"", "");
            int n = 0;
            for (int i = v.Length - 1; i >= 0 && v[i] == '\\'; i--) n++;
            if (n > 0) v = v + new string('\\', n);
            return "\"" + v + "\"";
        }

        /// <summary>bat 里 % 会被展开，需要写成 %%</summary>
        static string BatEscape(string s)
        {
            return s == null ? "" : s.Replace("%", "%%");
        }

        public static string BuildNetUse(string drive, string unc, string user, string pwd, bool persistent)
        {
            return "use " + drive + " " + QArg(unc) + " " + QArg(pwd) + " /user:" + QArg(user)
                + " /persistent:" + (persistent ? "yes" : "no");
        }

        /// <summary>立即映射到本机。成功返回空字符串，失败返回错误信息。</summary>
        public static string MapNow(string drive, string unc, string user, string pwd, bool persistent)
        {
            Run("use " + drive + " /delete /y");
            string outp;
            int rc = Run(BuildNetUse(drive, unc, user, pwd, persistent), out outp);
            if (rc == 0) return "";
            return string.IsNullOrEmpty(outp) ? ("错误码 " + rc) : outp.Trim();
        }

        public static int Unmap(string drive)
        {
            return Run("use " + drive + " /delete /y");
        }

        static int Run(string args)
        {
            string o;
            return Run(args, out o);
        }

        static int Run(string args, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo("net.exe", args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.Default;
            psi.StandardErrorEncoding = Encoding.Default;
            StringBuilder so = new StringBuilder();
            StringBuilder se = new StringBuilder();
            using (Process p = Process.Start(psi))
            {
                // 异步收输出 + 最多等 30 秒，避免 net.exe 卡住时界面假死
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) so.AppendLine(e.Data);
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data != null) se.AppendLine(e.Data);
                };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); }
                    catch { }
                    output = "net 命令执行超时（30 秒），已终止。请检查网络是否通畅、对方电脑是否开机。";
                    return -1;
                }
                p.WaitForExit();
                output = (so.ToString() + "\r\n" + se.ToString()).Trim();
                return p.ExitCode;
            }
        }

        public static void WriteBat(string path, string drive, string unc, string user, string pwd,
            bool persistent, bool withPwd)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("@echo off");
            sb.AppendLine("chcp 936 >nul");
            sb.AppendLine("title 映射网络驱动器 " + BatEscape(drive) + " 到 " + BatEscape(unc));
            sb.AppendLine("echo 正在连接 " + BatEscape(unc) + " ...");
            sb.AppendLine("echo.");
            sb.AppendLine("net use " + BatEscape(drive) + " /delete /y >nul 2>&1");
            string pwdPart = withPwd ? Q(BatEscape(pwd)) : "*";
            sb.AppendLine("net use " + BatEscape(drive) + " " + Q(BatEscape(unc)) + " " + pwdPart
                + " /user:" + Q(BatEscape(user)) + " /persistent:" + (persistent ? "yes" : "no"));
            sb.AppendLine("if errorlevel 1 goto fail");
            sb.AppendLine("echo.");
            sb.AppendLine("echo 映射成功！打开“此电脑”即可看到 " + BatEscape(drive) + " 盘。");
            sb.AppendLine("timeout /t 3 >nul");
            sb.AppendLine("exit /b 0");
            sb.AppendLine(":fail");
            sb.AppendLine("echo.");
            sb.AppendLine("echo 映射失败，请检查：");
            sb.AppendLine("echo   1^) 两台电脑是否在同一局域网、共享电脑是否开机");
            sb.AppendLine("echo   2^) 共享是否已开启、用户名和密码是否正确");
            sb.AppendLine("echo   3^) 该账户是否已被禁用或锁定");
            sb.AppendLine("echo   4^) 对方的防火墙/网络类型是否允许共享");
            sb.AppendLine("pause");
            sb.AppendLine("exit /b 1");
            File.WriteAllText(path, sb.ToString(), Encoding.GetEncoding(936));
        }
    }

    class MapDriveForm : Form
    {
        ComboBox cboShare, cboDrive, cboUser;
        TextBox txtPwd;
        CheckBox chkShowPwd, chkBatPwd, chkPersistent;
        Label lblMsg;
        FlatButton btnMap;

        public MapDriveForm() : this("")
        {
        }

        public MapDriveForm(string presetShare)
        {
            Text = "映射网络驱动器";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(620, 432);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = "映射网络驱动器";
            title.Font = new Font("Microsoft YaHei", 11.5F, FontStyle.Bold);
            title.ForeColor = Theme.TextMain;
            title.AutoSize = true;
            title.Location = new Point(24, 14);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "把共享文件夹变成对方电脑上的一个盘符；也可以生成 .bat 文件发给其他人一键连接。";
            sub.Font = new Font("Microsoft YaHei", 8F);
            sub.ForeColor = Theme.TextSub;
            sub.AutoSize = true;
            sub.Location = new Point(26, 42);
            Controls.Add(sub);

            Panel l1 = new Panel();
            l1.BackColor = Theme.Line;
            l1.SetBounds(0, 68, ClientSize.Width, 1);
            Controls.Add(l1);

            MkLabel("共享路径（可手动填写其他电脑的 \\\\计算机名\\共享名）", 80);
            cboShare = new ComboBox();
            cboShare.DropDownStyle = ComboBoxStyle.DropDown;
            cboShare.SetBounds(24, 100, 570, 27);
            cboShare.Font = new Font("Microsoft YaHei", 9.5F);
            Controls.Add(cboShare);

            MkLabel("驱动器盘符", 140);
            cboDrive = new ComboBox();
            cboDrive.DropDownStyle = ComboBoxStyle.DropDownList;
            cboDrive.SetBounds(24, 160, 150, 27);
            cboDrive.Font = new Font("Microsoft YaHei", 9.5F);
            Controls.Add(cboDrive);

            Label driveTip = new Label();
            driveTip.Text = "标有“已占用”的盘符请先断开或换一个";
            driveTip.Font = new Font("Microsoft YaHei", 8F);
            driveTip.ForeColor = Theme.TextSub;
            driveTip.AutoSize = true;
            driveTip.Location = new Point(184, 165);
            Controls.Add(driveTip);

            MkLabel("用户名", 200);
            cboUser = new ComboBox();
            cboUser.DropDownStyle = ComboBoxStyle.DropDown;
            cboUser.SetBounds(24, 220, 270, 27);
            cboUser.Font = new Font("Microsoft YaHei", 9.5F);
            cboUser.SelectedIndexChanged += delegate { FillPwd(); };
            cboUser.Leave += delegate { FillPwd(); };
            Controls.Add(cboUser);

            MkLabel("密码", 324, 200);
            txtPwd = new TextBox();
            txtPwd.UseSystemPasswordChar = true;
            txtPwd.BorderStyle = BorderStyle.FixedSingle;
            txtPwd.Font = new Font("Microsoft YaHei", 9.5F);
            txtPwd.SetBounds(324, 220, 200, 27);
            Controls.Add(txtPwd);

            chkShowPwd = new Ui.DarkCheck();
            chkShowPwd.Text = "显示";
            chkShowPwd.AutoSize = true;
            chkShowPwd.Location = new Point(534, 224);
            chkShowPwd.CheckedChanged += delegate { txtPwd.UseSystemPasswordChar = !chkShowPwd.Checked; };
            Controls.Add(chkShowPwd);

            Label userTip = new Label();
            userTip.Text = "选择用户会自动带出软件里记录的密码；格式：" + Environment.MachineName + "\\用户名";
            userTip.Font = new Font("Microsoft YaHei", 8F);
            userTip.ForeColor = Theme.TextSub;
            userTip.AutoSize = true;
            userTip.Location = new Point(24, 252);
            Controls.Add(userTip);

            chkBatPwd = new Ui.DarkCheck();
            chkBatPwd.Text = "生成的 bat 文件中写入密码（不勾选则运行时手动输入，更安全）";
            chkBatPwd.AutoSize = true;
            chkBatPwd.Checked = true;
            chkBatPwd.Location = new Point(24, 280);
            Controls.Add(chkBatPwd);

            chkPersistent = new Ui.DarkCheck();
            chkPersistent.Text = "重启后自动重新连接（持久映射）";
            chkPersistent.AutoSize = true;
            chkPersistent.Location = new Point(24, 306);
            Controls.Add(chkPersistent);

            Panel l2 = new Panel();
            l2.BackColor = Theme.Line;
            l2.SetBounds(0, 336, ClientSize.Width, 1);
            Controls.Add(l2);

            lblMsg = new Label();
            lblMsg.Font = new Font("Microsoft YaHei", 8.5F);
            lblMsg.ForeColor = Theme.TextSub;
            lblMsg.SetBounds(24, 346, 570, 30);
            lblMsg.Text = "提示：生成的 bat 文件里含有明码密码时，请只发给你信任的人。";
            Controls.Add(lblMsg);

            btnMap = new FlatButton();
            btnMap.Text = "立即映射到本机";
            btnMap.SetBounds(24, 384, 150, 34);
            btnMap.Fill = Theme.Primary;
            btnMap.Border = Theme.Primary;
            btnMap.TextColor = Color.White;
            btnMap.Click += delegate { DoMap(); };
            Controls.Add(btnMap);

            FlatButton btnBat = new FlatButton();
            btnBat.Text = "生成 BAT 文件";
            btnBat.SetBounds(182, 384, 132, 34);
            btnBat.Click += delegate { DoBat(); };
            Controls.Add(btnBat);

            FlatButton btnUnmap = new FlatButton();
            btnUnmap.Text = "断开该盘符";
            btnUnmap.SetBounds(322, 384, 116, 34);
            btnUnmap.Click += delegate { DoUnmap(); };
            Controls.Add(btnUnmap);

            FlatButton btnClose = new FlatButton();
            btnClose.Text = "关闭";
            btnClose.SetBounds(446, 384, 84, 34);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);

            CancelButton = btnClose;
            string preset = presetShare;
            Load += delegate
            {
                LoadData();
                if (!string.IsNullOrEmpty(preset)) cboShare.Text = preset;
            };
        }

        void MkLabel(string text, int y)
        {
            MkLabel(text, 24, y);
        }

        void MkLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = Theme.TextSub;
            l.Font = new Font("Microsoft YaHei", 8.5F);
            l.Location = new Point(x, y + 5);
            Controls.Add(l);
        }

        void LoadData()
        {
            // 共享列表
            cboShare.Items.Clear();
            try
            {
                foreach (ShareInfo s in ShareService.EnumShares())
                {
                    if (s.IsSpecial || !s.IsDisk) continue;
                    cboShare.Items.Add("\\\\" + Environment.MachineName + "\\" + s.Name);
                }
            }
            catch { }
            if (cboShare.Items.Count == 0)
                cboShare.Items.Add("\\\\" + Environment.MachineName + "\\共享名");
            cboShare.SelectedIndex = 0;

            // 盘符
            cboDrive.Items.Clear();
            int pick = 0, idx = 0;
            foreach (string d in MapService.CommonDrives())
            {
                bool used = MapService.IsDriveUsed(d);
                cboDrive.Items.Add(d + (used ? "（已占用）" : ""));
                if (!used && pick == 0) pick = idx;
                idx++;
            }
            cboDrive.SelectedIndex = pick;

            // 用户
            cboUser.Items.Clear();
            try
            {
                foreach (UserAccount u in UserService.EnumUsers())
                {
                    if (u.Disabled) continue;
                    cboUser.Items.Add(u.Name);
                }
            }
            catch { }
            cboUser.Text = Environment.UserName;
            FillPwd();
        }

        void FillPwd()
        {
            string name = cboUser.Text.Trim();
            if (name.IndexOf('\\') >= 0) name = name.Substring(name.LastIndexOf('\\') + 1);
            string pwd = PasswordBook.Get(name);
            if (pwd != null) txtPwd.Text = pwd;
        }

        string Drive()
        {
            string d = cboDrive.Text;
            int p = d.IndexOf('（');
            if (p > 0) d = d.Substring(0, p);
            return d.Trim();
        }

        string Unc()
        {
            return cboShare.Text.Trim();
        }

        string User()
        {
            string u = cboUser.Text.Trim();
            if (u.Length == 0) return "";
            if (u.IndexOf('\\') < 0) u = Environment.MachineName + "\\" + u;
            return u;
        }

        bool Check()
        {
            if (Unc().Length == 0)
            {
                UiMsg.Show("请选择或填写共享路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            if (Drive().Length == 0)
            {
                UiMsg.Show("请选择驱动器盘符。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            if (User().Length == 0)
            {
                UiMsg.Show("请选择或填写用户名。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }
            return true;
        }

        void DoMap()
        {
            if (!Check()) return;
            string drive = Drive();
            if (MapService.IsDriveUsed(drive))
            {
                if (UiMsg.Show("盘符 " + drive + " 已经被占用。\r\n是否先断开它再重新映射？", "确认",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            btnMap.Enabled = false;
            Cursor = Cursors.WaitCursor;
            lblMsg.ForeColor = Theme.TextSub;
            lblMsg.Text = "正在连接 " + Unc() + " …";
            try
            {
                string err = MapService.MapNow(drive, Unc(), User(), txtPwd.Text, chkPersistent.Checked);
                if (err.Length == 0)
                {
                    lblMsg.ForeColor = Color.FromArgb(22, 163, 74);
                    lblMsg.Text = "映射成功：" + Unc() + " → " + drive + "（打开“此电脑”即可看到）";
                }
                else
                {
                    lblMsg.ForeColor = Theme.Danger;
                    string tip = err.Replace("\r\n", " ").Replace("\n", " ");
                    if (tip.IndexOf("71") >= 0 || tip.IndexOf("连接数") >= 0)
                        tip += " ｜ 若是映射本机自己的共享，Windows 对同机连接数量有限制，请用生成的 bat 在另一台电脑上测试。";
                    lblMsg.Text = "映射失败：" + tip;
                }
            }
            finally
            {
                Cursor = Cursors.Default;
                btnMap.Enabled = true;
            }
        }

        void DoUnmap()
        {
            string drive = Drive();
            if (UiMsg.Show("断开盘符 " + drive + " 吗？", "确认",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int rc = MapService.Unmap(drive);
            if (rc == 0)
            {
                lblMsg.ForeColor = Color.FromArgb(22, 163, 74);
                lblMsg.Text = "已断开 " + drive + "。";
            }
            else
            {
                lblMsg.ForeColor = Theme.Danger;
                lblMsg.Text = "断开失败（错误码 " + rc + "），该盘符可能本来就没有映射。";
            }
        }

        void DoBat()
        {
            if (!Check()) return;
            string shareName = Unc().Substring(Unc().LastIndexOf('\\') + 1);
            SaveFileDialog sfd = new SaveFileDialog();
            sfd.Filter = "批处理文件 (*.bat)|*.bat";
            sfd.FileName = "映射驱动器_" + Drive().Replace(":", "") + "_" + shareName + ".bat";
            sfd.Title = "保存 bat 文件";
            sfd.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (sfd.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                MapService.WriteBat(sfd.FileName, Drive(), Unc(), User(), txtPwd.Text,
                    chkPersistent.Checked, chkBatPwd.Checked);
                lblMsg.ForeColor = Color.FromArgb(22, 163, 74);
                lblMsg.Text = "已生成：" + sfd.FileName;
                if (UiMsg.Show("bat 文件已生成：\r\n" + sfd.FileName + "\r\n\r\n是否打开所在文件夹？",
                    "完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    try { Process.Start("explorer.exe", "/select,\"" + sfd.FileName + "\""); }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                UiMsg.Show(ex.Message, "生成失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
