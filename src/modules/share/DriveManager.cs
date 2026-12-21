using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ShareManager
{
    // ============================================================
    //  管理驱动器（共享管家工具栏入口）
    //  · 列出本机已映射的网络驱动器（注册表 HKCU\Network + WNetGetConnection 实时状态）
    //  · 连接 / 断开 / 重连，改完立即生效（WNetAddConnection2 / WNetCancelConnection2）
    //  · 管理 Windows 凭证（cmdkey /add /delete，改完立即生效，不需要重启）
    // ============================================================
    static class DriveApi
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NETRESOURCE
        {
            public int dwScope, dwType, dwDisplayType, dwUsage;
            public string lpLocalName, lpRemoteName, lpComment, lpProvider;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetAddConnection2(ref NETRESOURCE nr, string password, string user, int flags);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetCancelConnection2(string name, int flags, bool force);

        public static string RemoteOf(string drive)
        {
            try
            {
                StringBuilder sb = new StringBuilder(520);
                int len = sb.Capacity;
                int rc = WNetGetConnection(drive, sb, ref len);
                return rc == 0 ? sb.ToString() : null;
            }
            catch { return null; }
        }

        /// <summary>立即连接（persistent=true 时写入注册表，重启后仍在）。成功返回空字符串。</summary>
        public static string Connect(string drive, string unc, string user, string pwd, bool persistent)
        {
            NETRESOURCE nr = new NETRESOURCE();
            nr.dwType = 1;                    // RESOURCETYPE_DISK
            nr.lpLocalName = drive;
            nr.lpRemoteName = unc;
            int rc = WNetAddConnection2(ref nr, string.IsNullOrEmpty(pwd) ? null : pwd,
                string.IsNullOrEmpty(user) ? null : user, persistent ? 0 : 4);
            if (rc == 0) return "";
            return ErrorText(rc);
        }

        /// <summary>立即断开。</summary>
        public static string Disconnect(string drive)
        {
            int rc = WNetCancelConnection2(drive, 0, true);
            if (rc == 0) return "";
            return ErrorText(rc);
        }

        public static string ErrorText(int code)
        {
            switch (code)
            {
                case 5: return "拒绝访问（权限不足，账号可能被禁用）";
                case 53: return "找不到网络路径（对方电脑是否开机 / 共享是否开启）";
                case 67: return "找不到网络名（共享名写错或共享已删除）";
                case 86: return "密码不正确";
                case 1219: return "同一服务器存在冲突的连接，请先断开旧的映射";
                case 1326: return "用户名或密码不正确";
                case 1327: return "该账号不允许空密码或账号被限制";
                case 1200: return "网络名无效";
                case 1201: return "连接已断开（需要重新连接）";
                case 1202: return "设备已被其他连接占用";
                case 1203: return "没有可用的网络连接";
                case 2250: return "网络连接不存在";
                default: return "错误码 " + code;
            }
        }

        /// <summary>读注册表里保存的永久映射（含已断开的）。</summary>
        public static List<string[]> SavedDrives()
        {
            List<string[]> list = new List<string[]>();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey("Network"))
                {
                    if (k == null) return list;
                    foreach (string name in k.GetSubKeyNames())
                    {
                        if (name.Length != 1) continue;
                        using (RegistryKey s = k.OpenSubKey(name))
                        {
                            string remote = s.GetValue("RemotePath") as string;
                            string user = s.GetValue("UserName") as string;
                            list.Add(new string[] { name.ToUpper() + ":", remote == null ? "" : remote, user == null ? "" : user });
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        public static int RunCmd(string args, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo("cmdkey.exe", args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.Default;
            psi.StandardErrorEncoding = Encoding.Default;
            StringBuilder sb = new StringBuilder();
            try
            {
                using (Process p = Process.Start(psi))
                {
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) sb.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } output = "命令超时"; return -1; }
                    p.WaitForExit();
                    output = sb.ToString().Trim();
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { output = ex.Message; return -1; }
        }
    }

    // Windows 凭证枚举（只读，用于列表；增删改用 cmdkey，保证立即生效）
    static class CredList
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CREDENTIAL
        {
            public int Flags;
            public int Type;
            public string TargetName;
            public string Comment;
            public long LastWritten;
            public int CredentialBlobSize;
            public IntPtr CredentialBlob;
            public int Persist;
            public int AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredEnumerate(string filter, int flags, out int count, out IntPtr creds);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool CredFree(IntPtr creds);

        public static string TypeText(int t)
        {
            switch (t)
            {
                case 1: return "普通凭证";
                case 2: return "域密码";
                case 3: return "域证书";
                case 4: return "域密码（可见）";
                case 5: return "普通证书";
                default: return "类型 " + t;
            }
        }

        public static List<string[]> All()
        {
            List<string[]> list = new List<string[]>();
            IntPtr p = IntPtr.Zero;
            int count = 0;
            try
            {
                if (!CredEnumerate(null, 0, out count, out p)) return list;
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = Marshal.ReadIntPtr(p, i * IntPtr.Size);
                    CREDENTIAL c = (CREDENTIAL)Marshal.PtrToStructure(item, typeof(CREDENTIAL));
                    list.Add(new string[] { c.TargetName == null ? "" : c.TargetName,
                        c.UserName == null ? "" : c.UserName, TypeText(c.Type) });
                }
            }
            catch { }
            finally
            {
                if (p != IntPtr.Zero) { try { CredFree(p); } catch { } }
            }
            list.Sort(delegate(string[] a, string[] b) { return string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase); });
            return list;
        }
    }

    class DriveManagerForm : Form
    {
        ListView lvDrives, lvCreds;
        Label lblTip;
        List<string[]> saved = new List<string[]>();

        public DriveManagerForm()
        {
            Text = "管理驱动器";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(780, 620);
            BackColor = Fusion.Pal.Bg;
            Font = new Font("Microsoft YaHei", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            BuildUi();
            RefreshAll();
        }

        // 以管理员身份重新拉起本程序（UAC 提权），并直接打开指定窗口
        void LaunchElevated(string arg)
        {
            try
            {
                if (Fusion.Sys.IsAdmin)
                {
                    // 已经是管理员，直接在本进程里打开，不必再提权
                    if (arg == "--mapdrive")
                    {
                        using (MapDriveForm f = new MapDriveForm()) f.ShowDialog(this);
                        RefreshAll();
                    }
                    return;
                }
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, arg);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                Fusion.Dlg.Show(this, "以管理员身份启动失败：" + ex.Message +
                    "\r\n（如果在 UAC 提示里点了“否”，可以忽略这条消息）",
                    "映射驱动器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void BuildUi()
        {
            // ── 底部：提示 + 关闭 ──
            Panel bottom = new Panel();
            bottom.SetBounds(0, 558, 780, 62);
            bottom.BackColor = Fusion.Pal.Bg;

            lblTip = new Label();
            lblTip.AutoSize = false;
            lblTip.SetBounds(22, 16, 468, 22);
            lblTip.ForeColor = Fusion.Pal.Sub;
            lblTip.Font = new Font("Microsoft YaHei", 8.5F);
            lblTip.Text = "连接/断开走 WNet，凭证走 cmdkey，改完立即生效；需要提权时可用「以管理员身份运行」。";
            bottom.Controls.Add(lblTip);

            Fusion.GButton btnClose = new Fusion.GButton("关闭");
            btnClose.SetBounds(676, 12, 84, 32);
            btnClose.Click += delegate { Close(); };
            bottom.Controls.Add(btnClose);

            // 运行方式：非管理员 / 管理员（管理员方式会以 runas 重新拉起本程序）
            Fusion.GButton btnElev = new Fusion.GButton("以管理员身份运行…");
            btnElev.SetBounds(500, 12, 166, 32);
            btnElev.Click += delegate { LaunchElevated("--drivemanager"); };
            bottom.Controls.Add(btnElev);

            Controls.Add(bottom);

            // ── 凭证操作条 ──
            Panel credOps = new Panel();
            credOps.SetBounds(0, 512, 780, 46);
            credOps.BackColor = Fusion.Pal.Bg;

            Fusion.GButton cAdd = new Fusion.GButton("新增凭证…");
            cAdd.Kind = 1;
            cAdd.SetBounds(22, 6, 108, 32);
            cAdd.Click += delegate { AddOrEditCred(null); };

            Fusion.GButton cEdit = new Fusion.GButton("修改凭证…");
            cEdit.SetBounds(140, 6, 100, 32);
            cEdit.Click += delegate
            {
                string[] row = Selected(lvCreds);
                if (row == null) { Fusion.Dlg.Show(this, "请先在下面选中一条凭证。", "管理驱动器"); return; }
                AddOrEditCred(row);
            };

            Fusion.GButton cDel = new Fusion.GButton("删除凭证");
            cDel.Kind = 2;
            cDel.SetBounds(250, 6, 92, 32);
            cDel.Click += delegate { DeleteCred(); };

            Fusion.GButton cRef = new Fusion.GButton("刷新");
            cRef.SetBounds(352, 6, 72, 32);
            cRef.Click += delegate { RefreshAll(); };

            credOps.Controls.Add(cAdd);
            credOps.Controls.Add(cEdit);
            credOps.Controls.Add(cDel);
            credOps.Controls.Add(cRef);
            Controls.Add(credOps);

            // ── 凭证列表 ──
            Panel credCard = new Panel();
            credCard.SetBounds(0, 344, 780, 168);
            credCard.Padding = new Padding(22, 6, 22, 6);
            credCard.BackColor = Fusion.Pal.Bg;
            lvCreds = MakeList();
            lvCreds.Columns.Add("目标（服务器 / 共享 / Domain:target=…）", 330);
            lvCreds.Columns.Add("用户名", 190);
            lvCreds.Columns.Add("类型", 120);
            lvCreds.DoubleClick += delegate
            {
                string[] row = Selected(lvCreds);
                if (row != null) AddOrEditCred(row);
            };
            credCard.Controls.Add(lvCreds);
            Controls.Add(credCard);

            Panel credCap = new Panel();
            credCap.SetBounds(0, 316, 780, 28);
            credCap.BackColor = Fusion.Pal.Bg;
            Label lc = new Label();
            lc.AutoSize = true;
            lc.Location = new Point(22, 6);
            lc.Text = "Windows 凭证（访问共享时自动使用）";
            lc.Font = new Font("Microsoft YaHei", 9F, FontStyle.Bold);
            lc.ForeColor = Fusion.Pal.Text;
            credCap.Controls.Add(lc);
            Controls.Add(credCap);

            // ── 驱动器操作条 ──
            Panel driveOps = new Panel();
            driveOps.SetBounds(0, 270, 780, 46);
            driveOps.BackColor = Fusion.Pal.Bg;

            Fusion.GButton dConn = new Fusion.GButton("连接新驱动器…");
            dConn.Kind = 1;
            dConn.SetBounds(22, 6, 128, 32);
            dConn.Click += delegate
            {
                // 先选运行方式：管理员（提权重新拉起 --mapdrive）/ 当前用户（本窗口内直接映射）
                DialogResult mode = Fusion.Dlg.Show(this,
                    "请选择这次的运行方式：\r\n\r\n【是】管理员身份：以管理员权限重新打开映射向导，适合访问需要提权的网络位置。\r\n【否】当前用户身份：直接在本窗口映射，凭据保存在当前用户下，开机重连更稳。",
                    "映射驱动器 · 选择运行方式", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (mode == DialogResult.Cancel) return;
                if (mode == DialogResult.Yes)
                {
                    LaunchElevated("--mapdrive");
                    return;
                }
                using (MapDriveForm f = new MapDriveForm())
                {
                    f.ShowDialog(this);
                }
                RefreshAll();
            };

            Fusion.GButton dOpen = new Fusion.GButton("打开");
            dOpen.SetBounds(160, 6, 64, 32);
            dOpen.Click += delegate { OpenSelected(); };

            Fusion.GButton dRe = new Fusion.GButton("重新连接");
            dRe.SetBounds(232, 6, 92, 32);
            dRe.Click += delegate { Reconnect(); };

            Fusion.GButton dDisc = new Fusion.GButton("断开");
            dDisc.Kind = 2;
            dDisc.SetBounds(332, 6, 72, 32);
            dDisc.Click += delegate { DisconnectSelected(); };

            driveOps.Controls.Add(dConn);
            driveOps.Controls.Add(dOpen);
            driveOps.Controls.Add(dRe);
            driveOps.Controls.Add(dDisc);
            Controls.Add(driveOps);

            // ── 驱动器列表 ──
            Panel driveCard = new Panel();
            driveCard.SetBounds(0, 102, 780, 168);
            driveCard.Padding = new Padding(22, 6, 22, 6);
            driveCard.BackColor = Fusion.Pal.Bg;
            lvDrives = MakeList();
            lvDrives.Columns.Add("盘符", 70);
            lvDrives.Columns.Add("网络路径", 300);
            lvDrives.Columns.Add("已保存的账号", 180);
            lvDrives.Columns.Add("状态", 110);
            lvDrives.DoubleClick += delegate { OpenSelected(); };
            driveCard.Controls.Add(lvDrives);
            Controls.Add(driveCard);

            Panel driveCap = new Panel();
            driveCap.SetBounds(0, 74, 780, 28);
            driveCap.BackColor = Fusion.Pal.Bg;
            Label ld = new Label();
            ld.AutoSize = true;
            ld.Location = new Point(22, 6);
            ld.Text = "已映射的网络驱动器";
            ld.Font = new Font("Microsoft YaHei", 9F, FontStyle.Bold);
            ld.ForeColor = Fusion.Pal.Text;
            driveCap.Controls.Add(ld);
            Controls.Add(driveCap);

            // ── 顶部标题 ──
            Panel head = new Panel();
            head.SetBounds(0, 0, 780, 74);
            head.BackColor = Fusion.Pal.Bg;

            Label t = new Label();
            t.Text = "管理驱动器";
            t.Font = new Font("Microsoft YaHei", 15F, FontStyle.Bold);
            t.ForeColor = Fusion.Pal.Text;
            t.AutoSize = true;
            t.Location = new Point(22, 12);

            Label st = new Label();
            st.Text = "DriveKeeper   ·   已映射的网络驱动器 · 连接/断开 · Windows 凭证增删改（立即生效）";
            st.Font = new Font("Microsoft YaHei", 9F);
            st.ForeColor = Fusion.Pal.Sub;
            st.AutoSize = true;
            st.Location = new Point(24, 44);

            head.Controls.Add(t);
            head.Controls.Add(st);
            Controls.Add(head);
        }

        ListView MakeList()
        {
            ListView lv = new ListView();
            lv.Dock = DockStyle.Fill;
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.MultiSelect = false;
            lv.HideSelection = false;
            lv.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lv.BorderStyle = BorderStyle.FixedSingle;
            lv.BackColor = Fusion.Pal.Card;
            lv.ForeColor = Fusion.Pal.Text;
            lv.Font = new Font("Microsoft YaHei", 9F);
            lv.GridLines = false;
            return lv;
        }

        static string[] Selected(ListView lv)
        {
            if (lv == null || lv.SelectedItems.Count == 0) return null;
            ListViewItem it = lv.SelectedItems[0];
            string[] row = new string[it.SubItems.Count];
            for (int i = 0; i < it.SubItems.Count; i++) row[i] = it.SubItems[i].Text;
            return row;
        }

        void RefreshAll()
        {
            saved = DriveApi.SavedDrives();

            lvDrives.BeginUpdate();
            lvDrives.Items.Clear();
            for (char c = 'A'; c <= 'Z'; c++)
            {
                string drive = c + ":";
                string remote = DriveApi.RemoteOf(drive);
                string[] reg = null;
                for (int i = 0; i < saved.Count; i++)
                    if (string.Equals(saved[i][0], drive, StringComparison.OrdinalIgnoreCase)) { reg = saved[i]; break; }

                if (remote == null && reg == null) continue;
                string path = remote != null ? remote : (reg[1] == null ? "" : reg[1]);
                string user = reg != null && reg[2].Length > 0 ? reg[2] : "使用当前登录账号";
                ListViewItem it = new ListViewItem(drive);
                it.SubItems.Add(path);
                it.SubItems.Add(user);
                it.SubItems.Add(remote != null ? "已连接" : "未连接（可重连）");
                it.ForeColor = remote != null ? Fusion.Pal.Text : Fusion.Pal.Sub;
                it.Tag = path;
                lvDrives.Items.Add(it);
            }
            lvDrives.EndUpdate();

            lvCreds.BeginUpdate();
            lvCreds.Items.Clear();
            foreach (string[] c in CredList.All())
            {
                ListViewItem it = new ListViewItem(c[0]);
                it.SubItems.Add(c[1]);
                it.SubItems.Add(c[2]);
                lvCreds.Items.Add(it);
            }
            lvCreds.EndUpdate();

            lblTip.Text = "驱动器 " + lvDrives.Items.Count + " 个（其中已连接 " + CountConnected() +
                " 个）    ·    凭证 " + lvCreds.Items.Count + " 条    ·    修改后立即生效，无需重启";
        }

        int CountConnected()
        {
            int n = 0;
            for (int i = 0; i < lvDrives.Items.Count; i++)
                if (lvDrives.Items[i].SubItems[3].Text == "已连接") n++;
            return n;
        }

        void OpenSelected()
        {
            string[] row = Selected(lvDrives);
            if (row == null) { Fusion.Dlg.Show(this, "请先选中一个驱动器。", "管理驱动器"); return; }
            if (row[3] != "已连接")
            {
                Fusion.Dlg.Show(this, "该驱动器当前未连接，请先点「重新连接」。", "管理驱动器");
                return;
            }
            try { Process.Start("explorer.exe", row[0] + "\\"); }
            catch (Exception ex) { Fusion.Dlg.Show(this, "打开失败：" + ex.Message, "管理驱动器"); }
        }

        void Reconnect()
        {
            string[] row = Selected(lvDrives);
            if (row == null) { Fusion.Dlg.Show(this, "请先选中一个驱动器。", "管理驱动器"); return; }
            string drive = row[0], path = row[1];
            if (path.Length == 0) { Fusion.Dlg.Show(this, "该驱动器没有记录网络路径，请先断开再重新连接。", "管理驱动器"); return; }
            string err = DriveApi.Connect(drive, path, null, null, true);
            if (err.Length > 0)
            {
                Fusion.Dlg.Show(this, "重新连接失败：" + err +
                    "\r\n\r\n如果提示用户名或密码不正确，请到下方「Windows 凭证」里新增或修改该服务器的凭证，然后重试。",
                    "管理驱动器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            RefreshAll();
        }

        void DisconnectSelected()
        {
            string[] row = Selected(lvDrives);
            if (row == null) { Fusion.Dlg.Show(this, "请先选中一个驱动器。", "管理驱动器"); return; }
            if (Fusion.Dlg.Show(this, "确定要断开 " + row[0] + "（" + row[1] + "）吗？\r\n\r\n断开后该盘符立即从「此电脑」消失。",
                "断开驱动器", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            string err = DriveApi.Disconnect(row[0]);
            if (err.Length > 0)
                Fusion.Dlg.Show(this, "断开失败：" + err, "管理驱动器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshAll();
        }

        void AddOrEditCred(string[] row)
        {
            using (CredForm f = new CredForm(row))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                string target = f.Target, user = f.User, pwd = f.Pwd;
                string outp;
                // 修改：先删掉旧目标再写新的，立刻生效
                if (!string.Equals(target, f.OldTarget, StringComparison.OrdinalIgnoreCase) && f.OldTarget.Length > 0)
                    DriveApi.RunCmd("/delete:" + Quote(f.OldTarget), out outp);
                int rc = DriveApi.RunCmd("/add:" + Quote(target) + " /user:" + Quote(user) + " /pass:" + Quote(pwd), out outp);
                if (rc != 0)
                    Fusion.Dlg.Show(this, "保存凭证失败：\r\n" + (outp.Length > 0 ? outp : "错误码 " + rc),
                        "管理驱动器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                RefreshAll();
            }
        }

        void DeleteCred()
        {
            string[] row = Selected(lvCreds);
            if (row == null) { Fusion.Dlg.Show(this, "请先在下面选中一条凭证。", "管理驱动器"); return; }
            if (Fusion.Dlg.Show(this, "确定要删除这条凭证吗？\r\n\r\n目标：" + row[0] + "\r\n用户名：" + row[1],
                "删除凭证", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            string outp;
            int rc = DriveApi.RunCmd("/delete:" + Quote(row[0]), out outp);
            if (rc != 0)
                Fusion.Dlg.Show(this, "删除失败：\r\n" + (outp.Length > 0 ? outp : "错误码 " + rc),
                    "管理驱动器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshAll();
        }

        static string Quote(string s)
        {
            return "\"" + (s == null ? "" : s.Replace("\"", "")) + "\"";
        }
    }

    // 凭证编辑框：目标 / 用户名 / 密码
    class CredForm : Form
    {
        public string Target, User, Pwd, OldTarget = "";
        TextBox txtTarget, txtUser, txtPwd;

        public CredForm(string[] row)
        {
            Text = row == null ? "新增凭证" : "修改凭证";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 300);
            BackColor = Fusion.Pal.Bg;
            Font = new Font("Microsoft YaHei", 9F);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = row == null ? "新增 Windows 凭证" : "修改 Windows 凭证";
            title.Font = new Font("Microsoft YaHei", 13F, FontStyle.Bold);
            title.ForeColor = Fusion.Pal.Text;
            title.AutoSize = true;
            title.Location = new Point(22, 16);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "保存后立即生效。目标可以是 \\\\服务器 或 Domain:target=服务器（访问共享时自动套用）。";
            sub.Font = new Font("Microsoft YaHei", 8F);
            sub.ForeColor = Fusion.Pal.Sub;
            sub.AutoSize = true;
            sub.Location = new Point(24, 46);
            Controls.Add(sub);

            Lbl("目标（服务器 / 共享）", 76);
            txtTarget = Box(98);
            Lbl("用户名（SERVER\\用户 或 用户）", 136);
            txtUser = Box(158);
            Lbl("密码", 196);
            txtPwd = Box(218, true);

            if (row != null)
            {
                txtTarget.Text = row[0];
                txtUser.Text = row[1];
                OldTarget = row[0];
            }

            Fusion.GButton ok = new Fusion.GButton("保存并生效");
            ok.Kind = 1;
            ok.SetBounds(330, 252, 120, 32);
            ok.Click += delegate { Accept(); };
            Controls.Add(ok);

            Fusion.GButton cancel = new Fusion.GButton("取消");
            cancel.SetBounds(458, 252, 80, 32);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(cancel);

            AcceptButton = null;
        }

        void Lbl(string text, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = Fusion.Pal.Sub;
            l.Font = new Font("Microsoft YaHei", 8.5F);
            l.Location = new Point(24, y);
            Controls.Add(l);
        }

        TextBox Box(int y, bool pwd = false)
        {
            TextBox t = new TextBox();
            t.SetBounds(24, y, 512, 26);
            t.Font = new Font("Microsoft YaHei", 9.5F);
            t.BorderStyle = BorderStyle.FixedSingle;
            if (pwd) t.UseSystemPasswordChar = true;
            Controls.Add(t);
            return t;
        }

        void Accept()
        {
            string target = txtTarget.Text.Trim();
            string user = txtUser.Text.Trim();
            if (target.Length == 0) { Fusion.Dlg.Show(this, "请填写目标（服务器名或共享路径）。", "凭证"); return; }
            if (user.Length == 0) { Fusion.Dlg.Show(this, "请填写用户名。", "凭证"); return; }
            // cmdkey 的 Domain 凭证写法：target=xxx → Domain:target=xxx
            if (target.IndexOf('\\') < 0 && target.IndexOf(':') < 0) target = "Domain:target=" + target;
            Target = target;
            User = user;
            Pwd = txtPwd.Text;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
