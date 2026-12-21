using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ShareManager
{
    class NetProfile
    {
        public string Name = "";
        public string Interface = "";
        public string Category = "";
        public string IpV4 = "";

        public string CategoryText
        {
            get
            {
                if (Category.Equals("Private", StringComparison.OrdinalIgnoreCase)) return "专用网络";
                if (Category.Equals("Public", StringComparison.OrdinalIgnoreCase)) return "公用网络";
                if (Category.Equals("DomainAuthenticated", StringComparison.OrdinalIgnoreCase)) return "域网络";
                return Category;
            }
        }

        public string ConnectText
        {
            get
            {
                if (IpV4.Equals("Internet", StringComparison.OrdinalIgnoreCase)) return "已连接";
                if (IpV4.Equals("LocalNetwork", StringComparison.OrdinalIgnoreCase)) return "仅本地网络";
                if (IpV4.Equals("NoTraffic", StringComparison.OrdinalIgnoreCase)) return "无流量";
                if (IpV4.Equals("Disconnected", StringComparison.OrdinalIgnoreCase)) return "未连接";
                return IpV4;
            }
        }

        public bool IsDomain { get { return Category.Equals("DomainAuthenticated", StringComparison.OrdinalIgnoreCase); } }
    }

    static class NetworkService
    {
        static string Esc(string s) { return (s == null ? "" : s).Replace("'", "''"); }

        public static List<NetProfile> GetProfiles()
        {
            List<NetProfile> list = new List<NetProfile>();
            string outp = ShareService.RunPS(
                "Get-NetConnectionProfile -ErrorAction SilentlyContinue | ForEach-Object { $_.Name + '|' + $_.InterfaceAlias + '|' + $_.NetworkCategory + '|' + $_.IPv4Connectivity }\r\n");
            foreach (string raw in outp.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.IndexOf('|') < 0) continue;
                string[] p = line.Split('|');
                NetProfile n = new NetProfile();
                n.Name = p[0].Trim();
                n.Interface = p.Length > 1 ? p[1].Trim() : "";
                n.Category = p.Length > 2 ? p[2].Trim() : "";
                n.IpV4 = p.Length > 3 ? p[3].Trim() : "";
                if (n.Name.Length > 0) list.Add(n);
            }
            return list;
        }

        // category: Private / Public
        public static string SetCategory(string profileName, string category)
        {
            return ShareService.RunPS(
                "try { Set-NetConnectionProfile -Name '" + Esc(profileName) + "' -NetworkCategory " + category +
                " -ErrorAction Stop; 'OK' } catch { 'FAIL:' + $_.Exception.Message }\r\n").Trim();
        }
    }

    // 头部右侧半透明胶囊按钮
    class PillButton : Control
    {
        bool hover;

        public PillButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei", 9F);
            ForeColor = Theme.Primary;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = hover ? Theme.SoftFill : Theme.Card;
            using (GraphicsPath gp = FlatButton.RoundRect(r, 0))
            {
                using (SolidBrush b = new SolidBrush(fill)) e.Graphics.FillPath(b, gp);
                using (Pen pen = new Pen(Theme.Accent)) e.Graphics.DrawPath(pen, gp);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, r, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    class NetworkForm : Form
    {
        ListView list;
        Label lblMsg;
        List<NetProfile> profiles = new List<NetProfile>();
        bool busy;

        public NetworkForm()
        {
            Text = "网络类型";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(800, 486);
            BackColor = Theme.Bg;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            BuildList();
            BuildButtons();
            BuildHeader();

            Load += delegate { LoadProfiles(); };
        }

        void BuildHeader()
        {
            ShadowHost outerH = new ShadowHost();
            outerH.Dock = DockStyle.Top;
            outerH.Height = 98;
            outerH.Radius = 14;
            outerH.Padding = new Padding(14, 14, 14, 10);

            GradientPanel p = new GradientPanel();
            p.C1 = Color.FromArgb(255, 255, 255);
            p.C2 = Color.FromArgb(245, 247, 251);
            p.Radius = 14;
            p.Dock = DockStyle.Fill;

            Label t = new Label();
            t.Text = "网络类型";
            t.ForeColor = Theme.TextMain;
            t.Font = new Font("Microsoft YaHei", 13.5F, FontStyle.Bold);
            t.AutoSize = true;
            t.BackColor = Color.Transparent;
            t.Location = new Point(24, 14);

            Label st = new Label();
            st.Text = "专用网络允许其他电脑发现和访问本机共享；公用网络会限制发现，共享可能无法访问";
            st.ForeColor = Theme.TextSub;
            st.Font = new Font("Microsoft YaHei", 9F);
            st.AutoSize = true;
            st.BackColor = Color.Transparent;
            st.Location = new Point(26, 45);

            p.Controls.Add(t);
            p.Controls.Add(st);
            outerH.Controls.Add(p);
            Controls.Add(outerH);
        }

        void BuildButtons()
        {
            Panel p = new Panel();
            p.Dock = DockStyle.Bottom;
            p.Height = 66;
            p.BackColor = Theme.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Theme.Line))
                    e.Graphics.DrawLine(pen, 0, 0, p.Width, 0);
            };

            FlatButton bPrivate = new FlatButton();
            bPrivate.Text = "设为专用网络";
            bPrivate.SetBounds(18, 16, 118, 34);
            bPrivate.Fill = Theme.Primary;
            bPrivate.Border = Theme.Primary;
            bPrivate.TextColor = Color.White;
            bPrivate.Click += delegate { ApplyCategory("Private", "专用网络"); };

            FlatButton bPublic = new FlatButton();
            bPublic.Text = "设为公用网络";
            bPublic.SetBounds(146, 16, 118, 34);
            bPublic.Click += delegate { ApplyCategory("Public", "公用网络"); };

            FlatButton bRef = new FlatButton();
            bRef.Text = "刷新";
            bRef.SetBounds(274, 16, 64, 34);
            bRef.Click += delegate { LoadProfiles(); };

            lblMsg = new Label();
            lblMsg.AutoSize = false;
            lblMsg.SetBounds(350, 16, 330, 34);
            lblMsg.TextAlign = ContentAlignment.MiddleLeft;
            lblMsg.ForeColor = Theme.TextSub;
            lblMsg.Font = new Font("Microsoft YaHei", 9F);
            lblMsg.Text = "";

            FlatButton bClose = new FlatButton();
            bClose.Text = "关闭";
            bClose.SetBounds(800 - 84 - 18, 16, 84, 34);
            bClose.Click += delegate { Close(); };

            p.Controls.Add(bPrivate);
            p.Controls.Add(bPublic);
            p.Controls.Add(bRef);
            p.Controls.Add(lblMsg);
            p.Controls.Add(bClose);
            Controls.Add(p);
        }

        void BuildList()
        {
            ShadowHost outer = new ShadowHost();
            outer.Dock = DockStyle.Fill;
            outer.Padding = new Padding(18, 14, 18, 16);

            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.BackColor = Theme.Card;
            card.Padding = new Padding(1, 1, 18, 1);
            Ui.Card(card, 12);

            list = new ListView();
            list.Dock = DockStyle.Fill;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Theme.Card;
            list.ForeColor = Theme.TextMain;
            list.Font = new Font("Microsoft YaHei", 9F);
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;

            ImageList il = new ImageList();
            il.ImageSize = new Size(1, 30);
            list.SmallImageList = il;

            list.Columns.Add("网络名称", 210);
            list.Columns.Add("网卡", 180);
            list.Columns.Add("网络类型", 120);
            list.Columns.Add("连接状态", 110);
            list.Columns.Add("说明", 140);
            Ui.DarkList(list);

            list.DoubleClick += delegate(object s, EventArgs e)
            {
                NetProfile np = Selected();
                if (np == null) return;
                if (np.IsDomain)
                {
                    UiMsg.Show("该网络是域网络，类型由域控制器统一管理，无法手动修改。", "提示",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (np.Category.Equals("Private", StringComparison.OrdinalIgnoreCase))
                    ApplyCategory("Public", "公用网络");
                else
                    ApplyCategory("Private", "专用网络");
            };

            card.Controls.Add(list);
            Ui.RoundControl(list, 11);
            outer.Controls.Add(card);
            Controls.Add(outer);
        }

        NetProfile Selected()
        {
            if (list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as NetProfile;
        }

        void RunBusy(Action a)
        {
            if (busy) return;
            busy = true;
            Cursor = Cursors.WaitCursor;
            try { a(); }
            catch (Exception ex)
            {
                lblMsg.Text = "出错：" + ex.Message;
                UiMsg.Show(ex.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                busy = false;
                Cursor = Cursors.Default;
            }
        }

        void LoadProfiles()
        {
            RunBusy(delegate
            {
                profiles = NetworkService.GetProfiles();
                Populate();
            });
        }

        void Populate()
        {
            string keep = null;
            NetProfile cur = Selected();
            if (cur != null) keep = cur.Name;

            list.BeginUpdate();
            list.Items.Clear();
            foreach (NetProfile np in profiles)
            {
                ListViewItem it = new ListViewItem(np.Name);
                it.SubItems.Add(np.Interface);
                it.SubItems.Add(np.CategoryText);
                it.SubItems.Add(np.ConnectText);
                it.SubItems.Add(np.IsDomain ? "由域策略管理" : (np.Category.Equals("Private", StringComparison.OrdinalIgnoreCase) ? "允许发现与共享" : "限制发现，共享可能被阻止"));
                it.Tag = np;

                if (np.Category.Equals("Private", StringComparison.OrdinalIgnoreCase))
                    it.SubItems[2].ForeColor = Theme.Ok;
                else if (np.Category.Equals("Public", StringComparison.OrdinalIgnoreCase))
                    it.SubItems[2].ForeColor = Color.FromArgb(217, 119, 6);
                else
                    it.SubItems[2].ForeColor = Theme.TextSub;

                list.Items.Add(it);
                if (keep != null && np.Name == keep) it.Selected = true;
            }
            if (list.Items.Count > 0 && list.SelectedItems.Count == 0) list.Items[0].Selected = true;
            list.EndUpdate();
            lblMsg.Text = profiles.Count == 0 ? "未检测到网络连接。" : "共 " + profiles.Count + " 个网络连接；双击一行可快速切换专用 / 公用。";
        }

        void ApplyCategory(string category, string label)
        {
            if (category.Length == 0) return;
            NetProfile np = Selected();
            if (np == null)
            {
                lblMsg.Text = "请先选择一个网络连接。";
                return;
            }
            if (np.IsDomain)
            {
                UiMsg.Show("该网络是域网络，类型由域控制器统一管理，无法手动修改。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (np.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            {
                lblMsg.Text = "“" + np.Name + "”已经是" + label + "。";
                return;
            }
            if (UiMsg.Show("把网络“" + np.Name + "”设置为" + label + "？\r\n\r\n" +
                (category == "Private" ? "专用网络下，同一局域网的电脑可以发现并访问本机共享。" :
                 "公用网络下，系统会限制网络发现，其他电脑可能无法访问本机共享。"),
                "确认修改", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            RunBusy(delegate
            {
                string r = NetworkService.SetCategory(np.Name, category);
                if (r.StartsWith("FAIL:", StringComparison.OrdinalIgnoreCase))
                {
                    string msg = r.Substring(5).Trim();
                    lblMsg.Text = "修改失败：" + msg;
                    UiMsg.Show("修改失败：\r\n" + msg + "\r\n\r\n提示：修改网络类型需要管理员权限；如果你的网络被组策略或安全软件锁定，需要联系管理员。",
                        "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                {
                    lblMsg.Text = "已将“" + np.Name + "”设置为" + label + "。";
                }
                profiles = NetworkService.GetProfiles();
                Populate();
            });
        }
    }
}
