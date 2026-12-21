using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

namespace ShareManager
{
    class LanShare
    {
        public string Host = "";
        public string Name = "";
        public uint Type;
        public string Remark = "";

        public string Unc { get { return "\\\\" + Host + "\\" + Name; } }

        public string TypeText
        {
            get
            {
                uint t = Type & 0x0000FFFFu;
                bool special = (Type & 0x80000000u) != 0;
                if (t == 1) return "打印机";
                if (t == 3) return "IPC";
                if (t != 0) return "其他";
                if (!string.IsNullOrEmpty(Name) && Name.EndsWith("$")) return "隐藏";
                if (special) return "特殊";
                return "磁盘";
            }
        }
    }

    static class LanScan
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SERVER_INFO_101
        {
            public int platform_id;
            public IntPtr name;
            public int version_major;
            public int version_minor;
            public int type;
            public IntPtr comment;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHARE_INFO_1
        {
            public IntPtr netname;
            public uint type;
            public IntPtr remark;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetServerEnum(string servername, int level, out IntPtr bufptr, int prefmaxlen,
            out int entriesread, out int totalentries, int servertype, string domain, out IntPtr resume_handle);

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        static extern int NetShareEnum(string servername, int level, out IntPtr bufptr, int prefmaxlen,
            out int entriesread, out int totalentries, ref int resume_handle);

        [DllImport("netapi32.dll")]
        static extern int NetApiBufferFree(IntPtr buf);

        const int MAX_PREFERRED_LENGTH = -1;
        const int SV_TYPE_SERVER = 0x00000002;

        public static List<string> Servers(int timeoutMs)
        {
            List<string> result = new List<string>();
            Thread t = new Thread(delegate()
            {
                IntPtr buf = IntPtr.Zero;
                IntPtr resume = IntPtr.Zero;
                int read = 0, total = 0;
                try
                {
                    int rc = NetServerEnum(null, 101, out buf, MAX_PREFERRED_LENGTH, out read, out total,
                        SV_TYPE_SERVER, null, out resume);
                    if (rc == 0 || read > 0)
                    {
                        int size = Marshal.SizeOf(typeof(SERVER_INFO_101));
                        for (int i = 0; i < read; i++)
                        {
                            IntPtr p = new IntPtr(buf.ToInt64() + (long)i * size);
                            SERVER_INFO_101 info = (SERVER_INFO_101)Marshal.PtrToStructure(p, typeof(SERVER_INFO_101));
                            string name = Marshal.PtrToStringUni(info.name);
                            if (!string.IsNullOrEmpty(name)) result.Add(name);
                        }
                    }
                }
                catch { }
                finally
                {
                    if (buf != IntPtr.Zero) { try { NetApiBufferFree(buf); } catch { } }
                    if (resume != IntPtr.Zero) { try { NetApiBufferFree(resume); } catch { } }
                }
            });
            t.IsBackground = true;
            t.Start();
            t.Join(timeoutMs);
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        public static List<LanShare> Shares(string host, int timeoutMs)
        {
            List<LanShare> result = new List<LanShare>();
            Thread t = new Thread(delegate()
            {
                IntPtr buf = IntPtr.Zero;
                int resume = 0;
                int read = 0, total = 0;
                try
                {
                    int rc = NetShareEnum("\\\\" + host, 1, out buf, MAX_PREFERRED_LENGTH, out read, out total, ref resume);
                    if (rc == 0 || read > 0)
                    {
                        int size = Marshal.SizeOf(typeof(SHARE_INFO_1));
                        for (int i = 0; i < read; i++)
                        {
                            IntPtr p = new IntPtr(buf.ToInt64() + (long)i * size);
                            SHARE_INFO_1 info = (SHARE_INFO_1)Marshal.PtrToStructure(p, typeof(SHARE_INFO_1));
                            LanShare s = new LanShare();
                            s.Host = host;
                            s.Name = Marshal.PtrToStringUni(info.netname);
                            s.Type = info.type;
                            s.Remark = Marshal.PtrToStringUni(info.remark);
                            if (!string.IsNullOrEmpty(s.Name) && IsRealName(s.Name)) result.Add(s);
                        }
                    }
                }
                catch { }
                finally
                {
                    if (buf != IntPtr.Zero) { try { NetApiBufferFree(buf); } catch { } }
                }
            });
            t.IsBackground = true;
            t.Start();
            t.Join(timeoutMs);
            return result;
        }

        /// <summary>判断共享名是否是可显示的有效名称（部分打印机共享会返回空白或占位字符）</summary>
        static bool IsRealName(string name)
        {
            foreach (char ch in name)
            {
                if (ch == ' ' || ch == '\uFFFD' || ch == '\u25A1') continue;
                if (char.IsControl(ch)) continue;
                return true;
            }
            return false;
        }

        /// <summary>读取本机 ARP 表，得到同网段内最近通信过的 IPv4 地址</summary>
        public static List<string> ArpHosts()
        {
            List<string> result = new List<string>();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("arp.exe", "-a");
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;
                try { psi.StandardOutputEncoding = Encoding.GetEncoding(936); } catch { }
                Process pr = Process.Start(psi);
                string text = pr.StandardOutput.ReadToEnd();
                pr.WaitForExit(4000);

                MatchCollection ms = Regex.Matches(text,
                    @"(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})\s+([0-9a-fA-F]{2}[-:]){5}[0-9a-fA-F]{2}");
                foreach (Match m in ms)
                {
                    string ip = m.Groups[1].Value;
                    string[] parts = ip.Split('.');
                    int first = int.Parse(parts[0]);
                    if (first >= 224) continue;              // 组播、广播
                    if (ip.EndsWith(".255") || ip.EndsWith(".0")) continue;
                    if (text.IndexOf(ip + "      ff-ff-ff-ff-ff-ff") >= 0) continue;
                    bool dup = false;
                    foreach (string x in result) { if (x == ip) { dup = true; break; } }
                    if (!dup) result.Add(ip);
                }
            }
            catch { }
            return result;
        }

        /// <summary>探测目标主机 445 端口是否可达（局域网共享必要端口）</summary>
        public static bool Reachable(string host, int ms)
        {
            TcpClient c = null;
            try
            {
                c = new TcpClient();
                IAsyncResult ar = c.BeginConnect(host, 445, null, null);
                bool ok = ar.AsyncWaitHandle.WaitOne(ms, false);
                if (ok && c.Connected)
                {
                    try { c.EndConnect(ar); } catch { }
                    return true;
                }
                return false;
            }
            catch { return false; }
            finally { if (c != null) { try { c.Close(); } catch { } } }
        }

        /// <summary>本机各网卡所在网段的全部 IPv4 候选地址（排除本机、网络号、广播地址）</summary>
        public static List<string> LocalNetworkHosts()
        {
            List<string> result = new List<string>();
            try
            {
                System.Net.NetworkInformation.NetworkInterface[] nics =
                    System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
                foreach (System.Net.NetworkInformation.NetworkInterface nic in nics)
                {
                    if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    foreach (System.Net.NetworkInformation.UnicastIPAddressInformation ua
                        in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
                        byte[] ip = ua.Address.GetAddressBytes();
                        byte[] mask = ua.IPv4Mask.GetAddressBytes();
                        if (mask == null || mask.Length != 4) continue;

                        long ipNum = ToLong(ip);
                        long maskNum = ToLong(mask);
                        long net = ipNum & maskNum;
                        long bcast = net + (0xFFFFFFFFL - maskNum);
                        long count = bcast - net - 1;
                        if (count <= 0 || count > 1022) continue;   // 太小的网段或 /21 以上不要

                        for (long x = net + 1; x < bcast; x++)
                        {
                            if (x == ipNum) continue;
                            byte[] b = new byte[4];
                            b[0] = (byte)((x >> 24) & 0xFF);
                            b[1] = (byte)((x >> 16) & 0xFF);
                            b[2] = (byte)((x >> 8) & 0xFF);
                            b[3] = (byte)(x & 0xFF);
                            if (b[3] == 0 || b[3] == 255) continue;
                            result.Add(b[0] + "." + b[1] + "." + b[2] + "." + b[3]);
                        }
                    }
                }
            }
            catch { }
            return result;
        }

        static long ToLong(byte[] b)
        {
            return ((long)b[0] << 24) | ((long)b[1] << 16) | ((long)b[2] << 8) | b[3];
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NETRESOURCE
        {
            public int dwScope;
            public int dwType;
            public int dwDisplayType;
            public int dwUsage;
            public string lpLocalName;
            public string lpRemoteName;
            public string lpComment;
            public string lpProvider;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetAddConnection2(ref NETRESOURCE lpNetResource, string lpPassword,
            string lpUsername, int dwFlags);

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
        static extern int WNetCancelConnection2(string lpName, int dwFlags, bool fForce);

        /// <summary>用指定账户与目标主机建立 IPC 会话（访问需要认证的 NAS 时必须）</summary>
        public static bool Connect(string host, string user, string pass)
        {
            if (string.IsNullOrEmpty(user)) return true;
            try
            {
                Disconnect(host);
                NETRESOURCE nr = new NETRESOURCE();
                nr.dwType = 0x00000001;   // RESOURCETYPE_DISK
                nr.lpRemoteName = "\\\\" + host + "\\IPC$";
                int rc = WNetAddConnection2(ref nr, pass, user, 0);
                return rc == 0 || rc == 1219;   // 1219 = 已用其他凭据连接，沿用现有会话
            }
            catch { return false; }
        }

        public static void Disconnect(string host)
        {
            try { WNetCancelConnection2("\\\\" + host + "\\IPC$", 0, true); }
            catch { }
        }
    }

    class LanBrowserForm : Form
    {
        ListView list;
        FlatButton btnScan, btnStop, btnOpen, btnMap, btnCopy, btnClose;
        TextBox tbRange, tbUser, tbPass;
        CheckBox chkHide;
        Label lblStat;
        ImageList rows;
        volatile bool stopFlag;
        Thread worker;
        string scanRange = "", scanUser = "", scanPass = "";
        // 扫描到的全部共享（含隐藏的系统共享），勾选“隐藏系统共享”时只显示其中一部分
        List<LanShare> allShares = new List<LanShare>();

        public LanBrowserForm()
        {
            Text = "局域网共享搜索";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(920, 566);
            BackColor = Theme.Card;
            Font = new Font("Microsoft YaHei", 9F);
            Ui.AttachForm(this);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            Label title = new Label();
            title.Text = "局域网共享搜索";
            title.Font = new Font("Microsoft YaHei", 11.5F, FontStyle.Bold);
            title.ForeColor = Theme.TextMain;
            title.AutoSize = true;
            title.Location = new Point(24, 14);
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "扫描当前工作组/域内所有电脑，列出它们对外开放的共享文件夹，可直接打开或映射为网络驱动器。";
            sub.Font = new Font("Microsoft YaHei", 8F);
            sub.ForeColor = Theme.TextSub;
            sub.AutoSize = true;
            sub.Location = new Point(26, 42);
            Controls.Add(sub);

            btnScan = new FlatButton();
            btnScan.Text = "开始搜索";
            btnScan.SetBounds(24, 74, 104, 32);
            btnScan.Click += delegate { StartScan(); };
            Controls.Add(btnScan);

            btnStop = new FlatButton();
            btnStop.Text = "停止";
            btnStop.SetBounds(136, 74, 72, 32);
            btnStop.Enabled = false;
            btnStop.Click += delegate { stopFlag = true; lblStat.Text = "正在停止…"; };
            Controls.Add(btnStop);

            btnOpen = new FlatButton();
            btnOpen.Text = "打开共享";
            btnOpen.SetBounds(224, 74, 92, 32);
            btnOpen.Click += delegate { OpenSelected(); };
            Controls.Add(btnOpen);

            btnMap = new FlatButton();
            btnMap.Text = "映射为驱动器";
            btnMap.SetBounds(324, 74, 116, 32);
            btnMap.Click += delegate { MapSelected(); };
            Controls.Add(btnMap);

            btnCopy = new FlatButton();
            btnCopy.Text = "复制网络路径";
            btnCopy.SetBounds(448, 74, 116, 32);
            btnCopy.Click += delegate { CopySelected(); };
            Controls.Add(btnCopy);

            // 系统/管理共享（IPC$、ADMIN$、C$、print$ 等）平时用不上，默认折叠起来
            chkHide = new Ui.DarkCheck();
            chkHide.Text = "隐藏系统共享（IPC$、C$ 等）";
            chkHide.AutoSize = true;
            chkHide.Location = new Point(576, 82);
            chkHide.Checked = true;
            chkHide.CheckedChanged += delegate { RebuildList(); };
            Controls.Add(chkHide);

            Label hint = new Label();
            hint.Text = "提示：没有列出共享的电脑，通常是被对方防火墙或网络类型（公用网络）拦截；搜索只读取信息，不会向对方写入任何内容。";
            hint.Font = new Font("Microsoft YaHei", 8F);
            hint.ForeColor = Theme.TextSub;
            hint.AutoSize = false;
            hint.SetBounds(24, 470, 872, 18);
            Controls.Add(hint);

            // ── 第二行：扫描范围 / 账户 / 密码 ──
            Label lRange = new Label();
            lRange.Text = "扫描范围";
            lRange.AutoSize = true;
            lRange.ForeColor = Theme.TextMain;
            lRange.Location = new Point(24, 117);
            Controls.Add(lRange);

            tbRange = new TextBox();
            tbRange.SetBounds(90, 112, 172, 30);
            tbRange.Text = "";
            Controls.Add(tbRange);

            Label lUser = new Label();
            lUser.Text = "账户";
            lUser.AutoSize = true;
            lUser.ForeColor = Theme.TextMain;
            lUser.Location = new Point(276, 117);
            Controls.Add(lUser);

            tbUser = new TextBox();
            tbUser.SetBounds(318, 112, 140, 30);
            Controls.Add(tbUser);

            Label lPass = new Label();
            lPass.Text = "密码";
            lPass.AutoSize = true;
            lPass.ForeColor = Theme.TextMain;
            lPass.Location = new Point(472, 117);
            Controls.Add(lPass);

            tbPass = new TextBox();
            tbPass.SetBounds(514, 112, 120, 30);
            tbPass.UseSystemPasswordChar = true;
            Controls.Add(tbPass);

            Label lNote = new Label();
            lNote.Text = "留空＝自动扫描本机网段；访问 NAS 需填账户密码";
            lNote.Font = new Font("Microsoft YaHei", 8F);
            lNote.ForeColor = Theme.TextSub;
            lNote.AutoSize = true;
            lNote.Location = new Point(648, 121);
            Controls.Add(lNote);

            ShadowHost outer = new ShadowHost();
            outer.SetBounds(24, 152, 872, 312);
            outer.Padding = new Padding(10, 10, 10, 10);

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
            rows = new ImageList();
            rows.ImageSize = new Size(1, 30);
            list.SmallImageList = rows;
            list.Columns.Add("计算机", 140);
            list.Columns.Add("共享名", 170);
            list.Columns.Add("类型", 60);
            list.Columns.Add("网络路径", 300);
            list.Columns.Add("说明", 150);
            list.DoubleClick += delegate { if (Selected() != null) OpenSelected(); };
            Ui.DarkList(list);
            Ui.RoundControl(list, 11);
            card.Controls.Add(list);
            outer.Controls.Add(card);
            Controls.Add(outer);

            lblStat = new Label();
            lblStat.Font = new Font("Microsoft YaHei", 8.5F);
            lblStat.ForeColor = Theme.TextSub;
            lblStat.SetBounds(24, 494, 660, 22);
            lblStat.Text = "点「开始搜索」扫描局域网。";
            Controls.Add(lblStat);

            btnClose = new FlatButton();
            btnClose.Text = "关闭";
            btnClose.SetBounds(820, 512, 76, 32);
            btnClose.Click += delegate { stopFlag = true; Close(); };
            Controls.Add(btnClose);

            CancelButton = btnClose;
            FormClosing += delegate { stopFlag = true; };
        }

        void SetBusy(bool busy)
        {
            btnScan.Enabled = !busy;
            btnStop.Enabled = busy;
        }

        void Stat(string text)
        {
            if (lblStat.InvokeRequired) { lblStat.BeginInvoke((MethodInvoker)delegate { lblStat.Text = text; }); return; }
            lblStat.Text = text;
        }

        void AddRow(LanShare s)
        {
            if (list.InvokeRequired) { list.BeginInvoke((MethodInvoker)delegate { AddRow(s); }); return; }
            allShares.Add(s);
            if (ShowRow(s)) AppendRow(s);
        }

        /// <summary>共享名以 $ 结尾的是系统/管理共享（IPC$、ADMIN$、C$、print$…），默认不显示</summary>
        static bool IsSystemShare(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.EndsWith("$", StringComparison.Ordinal);
        }

        bool ShowRow(LanShare s)
        {
            if (chkHide == null || !chkHide.Checked) return true;
            return !IsSystemShare(s.Name);
        }

        void AppendRow(LanShare s)
        {
            ListViewItem it = new ListViewItem(s.Host);
            it.SubItems.Add(s.Name);
            it.SubItems.Add(s.TypeText);
            it.SubItems.Add(s.Unc);
            it.SubItems.Add(s.Remark == null ? "" : s.Remark);
            it.Tag = s;
            list.Items.Add(it);
        }

        /// <summary>勾选状态变化时按现有结果重排列表，不重新扫描</summary>
        void RebuildList()
        {
            if (list.InvokeRequired) { list.BeginInvoke((MethodInvoker)delegate { RebuildList(); }); return; }
            int keep = list.TopItem == null ? -1 : list.TopItem.Index;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                foreach (LanShare s in allShares)
                    if (ShowRow(s)) AppendRow(s);
            }
            finally { list.EndUpdate(); }
            if (keep > 0 && keep < list.Items.Count) list.EnsureVisible(keep);
            Stat(countText());
        }

        string countText()
        {
            int shown = list.Items.Count;
            int hidden = allShares.Count - shown;
            if (allShares.Count == 0) return "点「开始搜索」扫描局域网。";
            if (hidden > 0)
                return "共 " + allShares.Count + " 个共享，已隐藏 " + hidden + " 个系统共享（取消勾选右侧选项可查看）。";
            return "共 " + shown + " 个共享。";
        }

        void StartScan()
        {
            if (worker != null && worker.IsAlive) return;
            scanRange = tbRange.Text;
            scanUser = tbUser.Text.Trim();
            scanPass = tbPass.Text;
            stopFlag = false;
            allShares.Clear();
            list.Items.Clear();
            SetBusy(true);
            Stat("正在枚举局域网内的计算机…");
            worker = new Thread(ScanThread);
            worker.IsBackground = true;
            worker.Start();
        }

        void ScanThread()
        {
            string user = scanUser;
            string pass = scanPass;
            bool useCred = user.Length > 0;

            Stat("正在枚举局域网内的计算机…");
            List<string> hosts = LanScan.Servers(2500);
            if (stopFlag) { Done("已停止。"); return; }

            // 系统浏览器服务在 Win10 上常被禁用，ARP 表补充最近通信过的设备
            foreach (string h in LanScan.ArpHosts()) AddUnique(hosts, h);

            // NAS / Linux / 关闭了 NetBIOS 的设备不会出现在工作组里，必须主动探测 445 端口
            List<string> cand = ParseRange(scanRange);
            if (cand.Count == 0) cand = LanScan.LocalNetworkHosts();
            if (cand.Count > 0)
            {
                Stat("正在探测网段（" + cand.Count + " 个地址）…");
                object pGate = new object();
                Queue<string> pq = new Queue<string>(cand);
                int scannedIp = 0;
                List<Thread> pts = new List<Thread>();
                int pw = Math.Min(48, Math.Max(4, cand.Count));
                for (int i = 0; i < pw; i++)
                {
                    Thread t = new Thread(delegate()
                    {
                        while (!stopFlag)
                        {
                            string ip;
                            lock (pGate) { if (pq.Count == 0) return; ip = pq.Dequeue(); }
                            bool ok = LanScan.Reachable(ip, 700);
                            int s1, s2, hc;
                            lock (pGate)
                            {
                                scannedIp++;
                                if (ok) AddUnique(hosts, ip);
                                s1 = scannedIp; s2 = cand.Count; hc = hosts.Count;
                            }
                            if ((s1 & 7) == 0 || s1 == s2)
                                Stat("正在探测网段 " + s1 + "/" + s2 + "，已发现 " + hc + " 台设备…");
                        }
                    });
                    t.IsBackground = true;
                    pts.Add(t);
                    t.Start();
                }
                foreach (Thread t in pts) t.Join();
                if (stopFlag) { Done("已停止。"); return; }
            }

            if (hosts.Count == 0)
            {
                Done("没有发现局域网中的计算机：请确认本机已连接局域网，并且对方开启了文件共享。");
                return;
            }
            Stat("共 " + hosts.Count + " 个目标，正在读取共享…");

            int done = 0;
            int found = 0;
            object gate = new object();
            Queue<string> queue = new Queue<string>(hosts);
            int workers = Math.Min(10, hosts.Count);
            List<Thread> ts = new List<Thread>();

            for (int i = 0; i < workers; i++)
            {
                Thread t = new Thread(delegate()
                {
                    while (!stopFlag)
                    {
                        string host = null;
                        lock (gate)
                        {
                            if (queue.Count == 0) return;
                            host = queue.Dequeue();
                        }
                        if (useCred) LanScan.Connect(host, user, pass);
                        List<LanShare> shares = LanScan.Shares(host, 1800);
                        int snapDone, snapTotal, snapFound;
                        lock (gate)
                        {
                            done++;
                            found += shares.Count;
                            foreach (LanShare s in shares) AddRow(s);
                            snapDone = done;
                            snapTotal = hosts.Count;
                            snapFound = found;
                        }
                        Stat("已扫描 " + snapDone + "/" + snapTotal + " 台计算机，发现 " + snapFound + " 个共享…");
                    }
                });
                t.IsBackground = true;
                ts.Add(t);
                t.Start();
            }
            foreach (Thread t in ts) t.Join();
            string summary = "";
            try
            {
                if (InvokeRequired) summary = (string)Invoke((Func<string>)delegate { return countText(); });
                else summary = countText();
            }
            catch { }
            if (stopFlag) Done("已停止。" + summary);
            else Done("扫描完成：共 " + hosts.Count + " 台计算机，" + summary);
        }

        static bool AddUnique(List<string> list, string item)
        {
            if (string.IsNullOrEmpty(item)) return false;
            foreach (string x in list) { if (string.Equals(x, item, StringComparison.OrdinalIgnoreCase)) return false; }
            list.Add(item);
            return true;
        }

        static long IpToLong(string ip)
        {
            string[] p = ip.Split('.');
            if (p.Length != 4) return -1;
            long v = 0;
            for (int i = 0; i < 4; i++)
            {
                int n;
                if (!int.TryParse(p[i], out n) || n < 0 || n > 255) return -1;
                v = (v << 8) + n;
            }
            return v;
        }

        static string LongToIp(long v)
        {
            return ((v >> 24) & 0xFF) + "." + ((v >> 16) & 0xFF) + "." + ((v >> 8) & 0xFF) + "." + (v & 0xFF);
        }

        /// <summary>解析扫描范围：支持 192.168.0.1-254、192.168.0.*、192.168.0.0/24、单个 IP；空则自动</summary>
        static List<string> ParseRange(string text)
        {
            List<string> r = new List<string>();
            if (text == null) return r;
            text = text.Trim().Replace(" ", "");
            if (text.Length == 0 || text.IndexOf("自动") >= 0) return r;
            try
            {
                int slash = text.IndexOf('/');
                if (slash > 0)
                {
                    string ipPart = text.Substring(0, slash);
                    int bits = int.Parse(text.Substring(slash + 1));
                    if (bits < 16 || bits > 30) return r;
                    long ipNum = IpToLong(ipPart);
                    if (ipNum < 0) return r;
                    long mask = (0xFFFFFFFFL << (32 - bits)) & 0xFFFFFFFFL;
                    long net = ipNum & mask;
                    long bcast = net + (0xFFFFFFFFL - mask);
                    for (long x = net + 1; x < bcast; x++) r.Add(LongToIp(x));
                    return r;
                }

                int dash = text.IndexOf('-');
                if (dash > 0)
                {
                    string head = text.Substring(0, dash);
                    int dot = head.LastIndexOf('.');
                    if (dot <= 0) return r;
                    string prefix = head.Substring(0, dot + 1);
                    int from = int.Parse(head.Substring(dot + 1));
                    int to = int.Parse(text.Substring(dash + 1));
                    if (from < 1) from = 1;
                    if (to > 254) to = 254;
                    for (int i = from; i <= to; i++) r.Add(prefix + i);
                    return r;
                }

                if (text.EndsWith("*"))
                {
                    string prefix = text.Substring(0, text.Length - 1);
                    for (int i = 1; i <= 254; i++) r.Add(prefix + i);
                    return r;
                }

                if (IpToLong(text) > 0) r.Add(text);
            }
            catch { }
            return r;
        }

        void Done(string text)
        {
            Stat(text);
            if (btnScan.InvokeRequired) { btnScan.BeginInvoke((MethodInvoker)delegate { SetBusy(false); }); return; }
            SetBusy(false);
        }

        LanShare Selected()
        {
            if (list.SelectedItems.Count == 0) return null;
            return list.SelectedItems[0].Tag as LanShare;
        }

        void OpenSelected()
        {
            LanShare s = Selected();
            if (s == null) { UiMsg.Show(this, "请先在列表里选择一个共享。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            try { Process.Start("explorer.exe", s.Unc); }
            catch (Exception ex) { UiMsg.Show(this, "打开失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        void MapSelected()
        {
            LanShare s = Selected();
            if (s == null) { UiMsg.Show(this, "请先在列表里选择一个共享。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (s.TypeText != "磁盘") { UiMsg.Show(this, "只有磁盘类型的共享可以映射为驱动器。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            using (MapDriveForm f = new MapDriveForm(s.Unc))
            {
                f.ShowDialog(this);
            }
        }

        void CopySelected()
        {
            LanShare s = Selected();
            if (s == null) { UiMsg.Show(this, "请先在列表里选择一个共享。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            try { Clipboard.SetText(s.Unc); Stat("已复制：" + s.Unc); }
            catch { }
        }
    }
}
