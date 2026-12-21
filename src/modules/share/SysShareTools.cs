using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ShareManager
{
    // 系统默认共享（ADMIN$、C$ / D$ 等盘符共享、IPC$、print$）的识别、清理与禁止重建
    static class SysShare
    {
        public const string AutoShareKey = @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters";

        public static bool IsDefaultSystemShare(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.Equals("ADMIN$", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.Equals("IPC$", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.Equals("print$", StringComparison.OrdinalIgnoreCase)) return true;
            if (name.Length == 2 && name[1] == '$' && ((name[0] >= 'A' && name[0] <= 'Z') || (name[0] >= 'a' && name[0] <= 'z'))) return true;
            return false;
        }

        public static List<ShareInfo> GetDefaultSystemShares()
        {
            List<ShareInfo> r = new List<ShareInfo>();
            foreach (ShareInfo s in ShareService.EnumShares())
                if (IsDefaultSystemShare(s.Name)) r.Add(s);
            return r;
        }

        // 说明每一类系统共享是干什么用的（用于对话框里逐条展示）
        public static string Explain(string name)
        {
            if (name.Equals("ADMIN$", StringComparison.OrdinalIgnoreCase)) return "远程管理（系统目录）";
            if (name.Equals("IPC$", StringComparison.OrdinalIgnoreCase)) return "远程 IPC（共享枚举、命名管道）";
            if (name.Equals("print$", StringComparison.OrdinalIgnoreCase)) return "共享打印机驱动";
            if (name.Length == 2 && name[1] == '$') return "磁盘根目录（默认共享）";
            return "系统自动创建的隐藏共享";
        }

        // 是否已禁止自动重建（注册表 AutoShareWks / AutoShareServer = 0）
        public static bool IsAutoShareDisabled()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(AutoShareKey, false))
                {
                    if (k == null) return false;
                    object v1 = k.GetValue("AutoShareWks");
                    object v2 = k.GetValue("AutoShareServer");
                    bool wks = (v1 is int) && (int)v1 == 0;
                    bool srv = (v2 is int) && (int)v2 == 0;
                    return wks || srv;
                }
            }
            catch { return false; }
        }

        public static void SetAutoShareDisabled(bool disabled)
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(AutoShareKey, true))
            {
                if (k == null) throw new Exception("无法打开注册表项（需要管理员权限）");
                if (disabled)
                {
                    k.SetValue("AutoShareWks", 0, RegistryValueKind.DWord);
                    k.SetValue("AutoShareServer", 0, RegistryValueKind.DWord);
                }
                else
                {
                    try { k.DeleteValue("AutoShareWks", false); } catch { }
                    try { k.DeleteValue("AutoShareServer", false); } catch { }
                }
            }
        }
    }

    class SysShareCleanForm : Form
    {
        public bool DisableAutoShare = true;
        public List<string> SelectedNames = new List<string>();
        Ui.DarkCheck chkNoAuto;
        CheckedListBox lst;

        class PickItem
        {
            public string Name = "";
            public string Display = "";
            public override string ToString() { return Display; }
        }

        public SysShareCleanForm(List<ShareInfo> sysShares)
        {
            Text = "清理系统默认共享";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);

            int lx = 24;
            int lw = 640 - lx * 2;

            Label l1 = new Label();
            l1.Text = "勾选要删除的系统默认共享（默认全选，不想删的取消勾选即可；只删共享，不删文件）：";
            l1.AutoSize = true;
            l1.ForeColor = Theme.TextSub;
            l1.Font = new Font("Microsoft YaHei", 8.5F);
            l1.Location = new Point(lx, 16);

            FlatButton btnNone = new FlatButton();
            btnNone.Text = "全不选";
            btnNone.Font = new Font("Microsoft YaHei", 8.5F);
            btnNone.SetBounds(640 - lx - 56, 9, 56, 26);

            FlatButton btnAll = new FlatButton();
            btnAll.Text = "全选";
            btnAll.Font = new Font("Microsoft YaHei", 8.5F);
            btnAll.SetBounds(640 - lx - 56 - 6 - 56, 9, 56, 26);

            int rows = Math.Min(6, sysShares.Count);
            lst = new CheckedListBox();
            lst.CheckOnClick = true;
            lst.BorderStyle = BorderStyle.FixedSingle;
            lst.IntegralHeight = false;
            lst.Font = new Font("Microsoft YaHei", 9F);
            lst.BackColor = Theme.Card;
            lst.ForeColor = Theme.TextMain;
            lst.SetBounds(lx, 42, lw, rows * 24 + 12);
            foreach (ShareInfo s in sysShares)
            {
                PickItem it = new PickItem();
                it.Name = s.Name;
                it.Display = s.Name + "    " + s.Path + "    ——  " + SysShare.Explain(s.Name);
                lst.Items.Add(it, true);
            }

            btnAll.Click += delegate
            {
                for (int i = 0; i < lst.Items.Count; i++) lst.SetItemChecked(i, true);
            };
            btnNone.Click += delegate
            {
                for (int i = 0; i < lst.Items.Count; i++) lst.SetItemChecked(i, false);
            };

            int y = lst.Bottom + 16;

            Label l2 = new Label();
            l2.Text = "删除后会有什么影响";
            l2.AutoSize = true;
            l2.ForeColor = Theme.TextMain;
            l2.Font = new Font("Microsoft YaHei", 9F, FontStyle.Bold);
            l2.Location = new Point(lx, y);

            Label impact = new Label();
            impact.AutoSize = false;
            impact.ForeColor = Theme.TextMain;
            impact.Font = new Font("Microsoft YaHei", 8.5F);
            impact.SetBounds(lx, y + 24, lw, 118);
            impact.Text =
                "· 远程管理失效：别的电脑用 \\\\本机\\C$、\\\\本机\\D$、\\\\本机\\ADMIN$ 访问会被拒绝；\r\n" +
                "   PsExec、远程注册表、远程服务管理等依赖这些共享的工具都用不了。\r\n" +
                "· IPC$：用于远程查看本机共享、远程管理通信，删除后远程枚举共享会失败。\r\n" +
                "· print$：存放共享打印机的驱动，删除后别的电脑连本机共享打印机时可能无法\r\n" +
                "   自动下载驱动，需要对方手动安装驱动。\r\n" +
                "· 不受影响：你手动创建的共享文件夹照常访问；本机文件、上网、打印都正常。";

            y = impact.Bottom + 8;

            chkNoAuto = new Ui.DarkCheck();
            chkNoAuto.Text = SysShare.IsAutoShareDisabled() ? "保持禁止重启后自动重建（当前已禁止）" : "同时禁止重启后自动重建（推荐，写入注册表 AutoShareWks = 0）";
            chkNoAuto.AutoSize = true;
            chkNoAuto.ForeColor = Theme.TextMain;
            chkNoAuto.Location = new Point(lx, y);
            chkNoAuto.Checked = true;
            y += 28;

            Label note = new Label();
            note.AutoSize = false;
            note.ForeColor = Theme.TextSub;
            note.Font = new Font("Microsoft YaHei", 8F);
            note.SetBounds(lx, y, lw, 48);
            note.Text = "说明：禁止自动重建只对 C$、D$、ADMIN$ 生效（重启后不会再出现）；IPC$ 和 print$ 由系统服务维护，\r\n" +
                "重启后可能会恢复。勾选了禁止重建时，没删掉的 C$、D$、ADMIN$ 重启后同样不会再自动出现。\r\n" +
                "以后想恢复：把共享清完后再点「一键清理系统共享」，按提示即可恢复 Windows 默认行为。";

            y = note.Bottom + 10;

            Panel divider = new Panel();
            divider.BackColor = Theme.Line;
            divider.SetBounds(0, y, 640, 1);
            y += 16;

            FlatButton btnCancel = new FlatButton();
            btnCancel.Text = "取消";
            btnCancel.SetBounds(640 - lx - 84, y, 84, 34);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            FlatButton btnOk = new FlatButton();
            btnOk.Text = "删除所选";
            btnOk.SetBounds(640 - lx - 84 - 10 - 104, y, 104, 34);
            btnOk.Fill = Theme.Danger;
            btnOk.Border = Theme.Danger;
            btnOk.TextColor = Color.White;
            btnOk.Click += delegate
            {
                List<string> sel = new List<string>();
                foreach (object o in lst.CheckedItems)
                {
                    PickItem it = o as PickItem;
                    if (it != null) sel.Add(it.Name);
                }
                if (sel.Count == 0)
                {
                    UiMsg.Show(this, "请至少勾选一个要删除的共享。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                SelectedNames = sel;
                DisableAutoShare = chkNoAuto.Checked;
                DialogResult = DialogResult.OK;
                Close();
            };

            AcceptButton = btnOk;
            CancelButton = btnCancel;
            ClientSize = new Size(640, y + 34 + 20);

            Controls.Add(l1);
            Controls.Add(btnAll);
            Controls.Add(btnNone);
            Controls.Add(lst);
            Controls.Add(l2);
            Controls.Add(impact);
            Controls.Add(chkNoAuto);
            Controls.Add(note);
            Controls.Add(divider);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
        }
    }
}
