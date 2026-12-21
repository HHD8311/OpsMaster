using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace UsbPortMonitor
{
    // ================================================================
    //  链路信息：连接速率 + 标称取电
    //  说明：Windows 无法读取 USB 口的实时电压/电流，这里用 USB 配置描述符
    //        里的“标称取电(bMaxPower)”和实际协商速率（集线器端口 IOCTL）
    //        作为供电 / 接触异常的判断依据。
    // ================================================================
    internal sealed class UsbLinkInfo
    {
        public bool Valid = false;
        public string SpeedShort = "";
        public string SpeedText = "";
        public int MaxPowerMa = -1;      // -1 = 未知（描述符读不到）
        public int LimitMa = 500;        // 当前端口供电上限（USB2 500mA / USB3 900mA）
        public bool OverPower = false;   // 标称取电 > 端口上限
        public bool Downgraded = false;  // 设备支持 USB 3.0，但当前没跑在 USB 3.0 速率

        public string ColumnText()
        {
            if (!Valid) return "—";
            string p = MaxPowerMa >= 0 ? MaxPowerMa + "mA" : "—";
            return SpeedShort + " · " + p;
        }
    }

    internal static class UsbLinkQuery
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, IntPtr Enumerator, IntPtr hwndParent, uint Flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);
        [DllImport("setupapi.dll")]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, IntPtr lpInBuffer, int nInBufferSize, IntPtr lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNode(out uint pdnDevInst, string pDeviceID, uint ulFlags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID(uint dnDevInst, StringBuilder buffer, uint bufferLen, uint ulFlags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags);

        // usbioctl.h: USB_GET_NODE_CONNECTION_INFORMATION_EX = 274, V2 = 279, DESCRIPTOR = 260
        private const uint IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX = 0x220448;
        private const uint IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION = 0x220410;
        private const uint IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2 = 0x22045C;
        private static readonly Guid GUID_DEVINTERFACE_USB_HUB = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");

        public static string ParentInstanceId(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            uint dn;
            if (CM_Locate_DevNode(out dn, instanceId, 0) != 0) return null;
            uint parent;
            if (CM_Get_Parent(out parent, dn, 0) != 0) return null;
            StringBuilder sb = new StringBuilder(1024);
            if (CM_Get_Device_ID(parent, sb, 1024, 0) != 0) return null;
            return sb.ToString();
        }

        // 复合设备的接口子节点（&MI_ / &COL）向上找到整台 USB 设备的实例 ID
        public static string TopInstanceId(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            string cur = instanceId;
            for (int guard = 0; guard < 6; guard++)
            {
                bool isChild = cur.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               cur.IndexOf("&COL", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isChild) return cur;
                string p = ParentInstanceId(cur);
                if (p == null) return cur;
                cur = p;
            }
            return cur;
        }

        private static int ParsePort(string location, string instanceId)
        {
            int port = 0;
            if (!string.IsNullOrEmpty(location))
            {
                Match m = Regex.Match(location, @"Port_#(\d+)", RegexOptions.IgnoreCase);
                if (m.Success && int.TryParse(m.Groups[1].Value, out port) && port > 0) return port;
            }
            if (!string.IsNullOrEmpty(instanceId))
            {
                int i = instanceId.LastIndexOf('&');
                if (i > 0 && i < instanceId.Length - 1 && int.TryParse(instanceId.Substring(i + 1), out port) && port > 0)
                    return port;
            }
            return 0;
        }

        private static Dictionary<string, string> HubPaths()
        {
            Dictionary<string, string> dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Guid hubGuid = GUID_DEVINTERFACE_USB_HUB;
            IntPtr set = SetupDiGetClassDevs(ref hubGuid, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
            if (set == new IntPtr(-1)) return dict;
            try
            {
                SP_DEVICE_INTERFACE_DATA ifd = new SP_DEVICE_INTERFACE_DATA();
                ifd.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hubGuid, i, ref ifd); i++)
                {
                    uint need;
                    SetupDiGetDeviceInterfaceDetail(set, ref ifd, IntPtr.Zero, 0, out need, IntPtr.Zero);
                    if (need == 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal((int)need);
                    try
                    {
                        Marshal.WriteInt32(buf, 0, IntPtr.Size == 8 ? 8 : 6);
                        uint got;
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref ifd, buf, need, out got, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4));
                        if (string.IsNullOrEmpty(path)) continue;
                        string id = path;
                        int cut = id.IndexOf("#{");
                        if (cut > 0) id = id.Substring(0, cut);
                        if (id.StartsWith(@"\\?\")) id = id.Substring(4);
                        id = id.Replace('#', '\\');
                        dict[id] = path;
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return dict;
        }

        // 查询一个顶层 USB 设备（非 &MI_ / &COL 子接口）的速率与标称取电；查不到返回 null
        public static UsbLinkInfo Query(string instanceId, string location, string vidHex, string pidHex)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            int port = ParsePort(location, instanceId);
            if (port <= 0) return null;
            string parent = ParentInstanceId(instanceId);
            if (parent == null) return null;

            Dictionary<string, string> hubs = HubPaths();
            string hubPath;
            if (!hubs.TryGetValue(parent, out hubPath)) return null;

            IntPtr h = CreateFile(hubPath, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == new IntPtr(-1)) h = CreateFile(hubPath, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == new IntPtr(-1)) return null;

            IntPtr mem = Marshal.AllocHGlobal(1024);
            IntPtr cbuf = IntPtr.Zero;
            IntPtr v2buf = IntPtr.Zero;
            try
            {
                for (int k = 0; k < 1024; k++) Marshal.WriteByte(mem, k, 0);
                Marshal.WriteInt32(mem, 0, port);
                int ret;
                if (!DeviceIoControl(h, IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX, mem, 1024, mem, 1024, out ret, IntPtr.Zero))
                    return null;
                // 1 字节对齐结构：ConnectionStatus 在偏移 31，1 = DeviceConnected
                if (Marshal.ReadByte(mem, 31) != 1) return null;

                int vid = Marshal.ReadInt16(mem, 12) & 0xFFFF;
                int pid = Marshal.ReadInt16(mem, 14) & 0xFFFF;
                int wantVid, wantPid;
                if (int.TryParse(vidHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out wantVid) &&
                    int.TryParse(pidHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out wantPid))
                {
                    if (wantVid != vid || wantPid != pid) return null;   // 端口号对不上设备，宁可不显示
                }
                int bcdUsb = Marshal.ReadInt16(mem, 6) & 0xFFFF;
                int exSpeed = Marshal.ReadByte(mem, 23);

                // 配置描述符：取 bMaxPower
                int maxPowerMa = -1;
                cbuf = Marshal.AllocHGlobal(512);
                for (int k = 0; k < 512; k++) Marshal.WriteByte(cbuf, k, 0);
                Marshal.WriteInt32(cbuf, 0, port);
                Marshal.WriteByte(cbuf, 4, 0x80);        // bmRequestType: device-to-host, standard, device
                Marshal.WriteByte(cbuf, 5, 6);           // bRequest: GET_DESCRIPTOR
                Marshal.WriteInt16(cbuf, 6, 0x0200);     // wValue: configuration descriptor
                Marshal.WriteInt16(cbuf, 8, 0);
                Marshal.WriteInt16(cbuf, 10, 255);       // wLength
                int cret;
                if (DeviceIoControl(h, IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION, cbuf, 512, cbuf, 512, out cret, IntPtr.Zero))
                {
                    int bMax = Marshal.ReadByte(cbuf, 12 + 8);
                    int units = bcdUsb >= 0x0300 ? 8 : 2;   // USB 3.x 以 8mA 为单位，USB 2.x 以 2mA 为单位
                    maxPowerMa = bMax * units;
                }

                // V2：取端口协议与 SuperSpeed 标志
                int protos = 0, flags = 0;
                v2buf = Marshal.AllocHGlobal(16);
                for (int k = 0; k < 16; k++) Marshal.WriteByte(v2buf, k, 0);
                Marshal.WriteInt32(v2buf, 0, port);
                Marshal.WriteInt32(v2buf, 4, 16);
                Marshal.WriteInt32(v2buf, 8, 7);          // Usb110 | Usb200 | Usb300
                int v2ret;
                if (DeviceIoControl(h, IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2, v2buf, 16, v2buf, 16, out v2ret, IntPtr.Zero) && v2ret >= 16)
                {
                    protos = Marshal.ReadInt32(v2buf, 8);
                    flags = Marshal.ReadInt32(v2buf, 12);
                }
                bool opSS = (flags & 1) != 0;      // 当前运行在 SuperSpeed 及以上
                bool capSS = (flags & 2) != 0;     // 设备具备 SuperSpeed 能力
                bool opSSP = (flags & 4) != 0;     // 当前运行在 SuperSpeedPlus(10Gbps)

                UsbLinkInfo li = new UsbLinkInfo();
                li.Valid = true;
                if (opSSP) { li.SpeedShort = "USB 3.2"; li.SpeedText = "USB 3.2 (10Gbps)"; }
                else if (opSS || exSpeed == 3) { li.SpeedShort = "USB 3.0"; li.SpeedText = "USB 3.0 (5Gbps)"; }
                else if (exSpeed == 2) { li.SpeedShort = "USB 2.0"; li.SpeedText = "USB 2.0 (480Mbps)"; }
                else if (exSpeed == 1) { li.SpeedShort = "USB 1.1"; li.SpeedText = "USB 1.1 (12Mbps)"; }
                else { li.SpeedShort = "USB 1.0"; li.SpeedText = "USB 1.0 (1.5Mbps)"; }
                li.MaxPowerMa = maxPowerMa;
                li.LimitMa = (protos & 4) != 0 ? 900 : 500;   // 端口支持 USB3 → 900mA，否则 500mA
                li.OverPower = maxPowerMa >= 0 && maxPowerMa > li.LimitMa;
                li.Downgraded = capSS && !(opSS || opSSP);
                return li;
            }
            catch { return null; }
            finally
            {
                if (cbuf != IntPtr.Zero) Marshal.FreeHGlobal(cbuf);
                if (v2buf != IntPtr.Zero) Marshal.FreeHGlobal(v2buf);
                Marshal.FreeHGlobal(mem);
                CloseHandle(h);
            }
        }
    }

    // ================================================================
    //  移除失败时：查找占用该磁盘设备的进程（系统句柄枚举）
    // ================================================================
    internal sealed class OccupantInfo
    {
        public int Pid;
        public string Name = "";
        public string ExePath = "";   // 程序所在路径
        public string Path = "";      // 被该进程打开的设备内文件/文件夹
    }

    internal static class VolumeOccupant
    {
        // 找出该 USB 设备（移动存储）对应的盘符，如 "F:\"、"G:\"
        public static List<string> DriveLettersFor(string instanceId)
        {
            List<string> letters = new List<string>();
            string top = UsbEject.TopInstanceId(instanceId);
            if (string.IsNullOrEmpty(top)) return letters;
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT * FROM Win32_DiskDrive WHERE InterfaceType='USB' OR PNPDeviceID LIKE 'USBSTOR%'"))
                {
                    foreach (ManagementBaseObject mo in searcher.Get())
                    {
                        using (ManagementObject disk = (ManagementObject)mo)
                        {
                            string pnp = Convert.ToString(disk["PNPDeviceID"]);
                            if (string.IsNullOrEmpty(pnp)) continue;
                            string parent = UsbEject.ParentInstanceId(pnp);
                            if (parent == null || !string.Equals(parent, top, StringComparison.OrdinalIgnoreCase)) continue;
                            foreach (ManagementBaseObject po in disk.GetRelated("Win32_DiskPartition"))
                            {
                                using (ManagementObject part = (ManagementObject)po)
                                {
                                    foreach (ManagementBaseObject lo in part.GetRelated("Win32_LogicalDisk"))
                                    {
                                        using (ManagementObject ld = (ManagementObject)lo)
                                        {
                                            string id = Convert.ToString(ld["DeviceID"]);
                                            if (!string.IsNullOrEmpty(id) && id.Length >= 2)
                                            {
                                                string root = id + "\\";
                                                if (!letters.Contains(root)) letters.Add(root);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return letters;
        }

        [DllImport("ntdll.dll")]
        private static extern int NtQueryObject(IntPtr h, int infoClass, IntPtr buf, int len, out int retLen);
        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int infoClass, IntPtr info, int len, out int retLen);
        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        private static extern bool DuplicateHandle(IntPtr hSrcProc, IntPtr hSrc, IntPtr hDstProc, out IntPtr hDup, uint access, bool inherit, uint options);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(IntPtr hFile, StringBuilder path, uint cch, uint flags);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")]
        private static extern uint GetFileType(IntPtr h);

        // 查询占用进程：枚举系统所有句柄，找到打开了该移动存储盘（盘符内任意文件或文件夹）的进程
        // 说明：Restart Manager 只对具体文件路径有效，对盘符根目录（如 "F:\"）返回空，因此这里改用句柄枚举
        public static List<OccupantInfo> Find(string instanceId)
        {
            List<OccupantInfo> list = new List<OccupantInfo>();
            List<string> roots = DriveLettersFor(instanceId);
            if (roots.Count == 0) return list;

            int self = Process.GetCurrentProcess().Id;
            IntPtr buf = IntPtr.Zero;
            IntPtr hProc = IntPtr.Zero;
            try
            {
                // SystemExtendedHandleInformation = 64
                int len = 32 * 1024 * 1024;
                int ret;
                int status = unchecked((int)0xC0000004);
                for (int grow = 0; grow < 3; grow++)
                {
                    buf = Marshal.AllocHGlobal(len);
                    status = NtQuerySystemInformation(64, buf, len, out ret);
                    if (status == 0) break;
                    Marshal.FreeHGlobal(buf);
                    buf = IntPtr.Zero;
                    len *= 2;
                }
                if (buf == IntPtr.Zero || status != 0) return list;

                long count = Marshal.ReadIntPtr(buf, 0).ToInt64();
                int ps = IntPtr.Size;
                int entrySize = ps == 8 ? 40 : 28;
                long baseOff = buf.ToInt64() + ps * 2;   // 跳过 NumberOfHandles + Reserved
                IntPtr cur = GetCurrentProcess();
                int lastPid = -1;
                HashSet<int> matched = new HashSet<int>();
                IntPtr tbuf = Marshal.AllocHGlobal(1024);
                try
                {
                for (long i = 0; i < count; i++)
                {
                    IntPtr p = new IntPtr(baseOff + i * entrySize);
                    int pid = Marshal.ReadIntPtr(p, ps).ToInt32();
                    if (pid <= 4 || pid == self || matched.Contains(pid)) continue;
                    long handleVal = Marshal.ReadIntPtr(p, ps * 2).ToInt64();

                    if (pid != lastPid)
                    {
                        if (hProc != IntPtr.Zero) { CloseHandle(hProc); hProc = IntPtr.Zero; }
                        hProc = OpenProcess(0x0040, false, pid);   // PROCESS_DUP_HANDLE
                        lastPid = pid;
                    }
                    if (hProc == IntPtr.Zero) continue;

                    IntPtr dup;
                    if (!DuplicateHandle(hProc, new IntPtr(handleVal), cur, out dup, 0, false, 2)) continue;
                    try
                    {
                        // 先判断对象类型：只处理文件/目录句柄，避免对管道等句柄查询路径时卡住
                        int tret;
                        if (NtQueryObject(dup, 2, tbuf, 1024, out tret) != 0) continue;
                        int nameLen = Marshal.ReadInt16(tbuf, 0) & 0xFFFF;
                        IntPtr namePtr = Marshal.ReadIntPtr(tbuf, ps == 8 ? 8 : 4);
                        if (nameLen <= 0 || namePtr == IntPtr.Zero) continue;
                        string typeName = Marshal.PtrToStringUni(namePtr, nameLen / 2);
                        if (typeName != "File") continue;
                        // 只处理磁盘文件/目录句柄（管道、控制台等设备句柄查询路径可能卡住）
                        if (GetFileType(dup) != 1) continue;

                        StringBuilder sb = new StringBuilder(1024);
                        uint n = GetFinalPathNameByHandleW(dup, sb, 1024, 0);
                        if (n > 0 && n < 1024)
                        {
                            string path = sb.ToString();
                            if (path.StartsWith(@"\\?\")) path = path.Substring(4);
                            foreach (string root in roots)
                            {
                                if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                                {
                                    matched.Add(pid);
                                    OccupantInfo oi = new OccupantInfo();
                                    oi.Pid = pid;
                                    oi.Path = path;
                                    try
                                    {
                                        using (Process pr = Process.GetProcessById(pid))
                                        {
                                            oi.Name = pr.ProcessName;
                                            try { string exe = pr.MainModule.FileName; if (!string.IsNullOrEmpty(exe)) oi.ExePath = exe; } catch { }
                                        }
                                    }
                                    catch { }
                                    if (string.IsNullOrEmpty(oi.Name)) oi.Name = "PID " + pid;
                                    list.Add(oi);
                                    break;
                                }
                            }
                        }
                    }
                    finally { CloseHandle(dup); }
                }
                }
                finally { Marshal.FreeHGlobal(tbuf); }
            }
            catch { }
            finally
            {
                if (hProc != IntPtr.Zero) CloseHandle(hProc);
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
            return list;
        }
    }

    // ================================================================
    //  占用进程窗口：结束选中进程并重试移除
    // ================================================================
    internal sealed class OccupantForm : Form
    {
        private readonly string instanceId;
        private readonly string deviceName;
        private ListView list;
        private Label lblInfo;
        private Button btnKillRetry, btnRefresh, btnClose;

        public OccupantForm(UsbDevice dev, string failMessage, List<OccupantInfo> occupants)
        {
            deviceName = dev.Name;
            instanceId = dev.InstanceId;

            Text = "移除失败 - 占用进程";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            Font = UiKit.BodyFont();
            BackColor = Color.White;
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // 精简系统返回的失败原因（去掉冗长的内部设备路径，改成易懂的说明）
            string shown = failMessage ?? "";
            if (shown.StartsWith("无法移除：")) shown = shown.Substring("无法移除：".Length);
            int cutAt = -1;
            int c1 = shown.IndexOf("（STORAGE\\", StringComparison.OrdinalIgnoreCase);
            int c2 = shown.IndexOf("（USBSTOR\\", StringComparison.OrdinalIgnoreCase);
            int c3 = shown.IndexOf("（USB\\", StringComparison.OrdinalIgnoreCase);
            if (c1 >= 0) cutAt = c1;
            if (c2 >= 0 && (cutAt < 0 || c2 < cutAt)) cutAt = c2;
            if (c3 >= 0 && (cutAt < 0 || c3 < cutAt)) cutAt = c3;
            if (cutAt >= 0) shown = shown.Substring(0, cutAt) + "（设备正在被占用）" + (shown.EndsWith("。") ? "。" : "");

            int W = 720, padX = 26;
            int textX = padX + 46 + 18;
            int textW = W - textX - padX;

            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 4;
            bar.BackColor = Color.FromArgb(220, 38, 38);

            Panel badge = UiKit.MakeBadge(UiDialogKind.Danger, 46);
            badge.Location = new Point(padX, 24);

            Label lblTitle = new Label();
            lblTitle.Text = "无法移除「" + dev.Name + "」";
            lblTitle.AutoSize = true;
            lblTitle.MaximumSize = new Size(textW, 0);
            lblTitle.ForeColor = Color.FromArgb(185, 28, 28);
            lblTitle.Font = UiFont.Get(13f, FontStyle.Bold);
            lblTitle.Location = new Point(textX, 22);
            Controls.Add(lblTitle);

            Label lblReason = new Label();
            lblReason.Text = shown;
            lblReason.AutoSize = true;
            lblReason.MaximumSize = new Size(textW, 0);
            lblReason.ForeColor = Color.FromArgb(185, 28, 28);
            lblReason.Location = new Point(textX, lblTitle.Bottom + 4);
            Controls.Add(lblReason);
            Controls.Add(badge);

            lblInfo = new Label();
            lblInfo.AutoSize = true;
            lblInfo.MaximumSize = new Size(W - padX * 2, 0);
            lblInfo.ForeColor = Color.FromArgb(55, 65, 81);
            lblInfo.Text = "以下程序正在占用该设备，勾选后结束它们，再重试移除：";
            lblInfo.Location = new Point(padX, Math.Max(lblReason.Bottom, badge.Bottom) + 20);
            Controls.Add(lblInfo);

            list = new ListView();
            list.Location = new Point(padX, lblInfo.Bottom + 10);
            list.Size = new Size(W - padX * 2, 246);
            list.View = View.Details;
            list.CheckBoxes = true;
            list.FullRowSelect = true;
            list.GridLines = true;
            list.BorderStyle = BorderStyle.FixedSingle;
            list.Font = UiKit.BodyFont();
            list.BackColor = Color.White;
            list.Columns.Add("进程名", 140);
            list.Columns.Add("PID", 62);
            list.Columns.Add("程序路径", 238);
            list.Columns.Add("占用的文件 / 文件夹", 226);
            // 用空图片列表把行高撑开一些，避免每行太紧凑
            list.SmallImageList = new ImageList();
            list.SmallImageList.ImageSize = new Size(1, 30);
            Controls.Add(list);

            Label lblWarn = new Label();
            lblWarn.AutoSize = true;
            lblWarn.MaximumSize = new Size(W - padX * 2, 0);
            lblWarn.ForeColor = Color.FromArgb(180, 83, 9);
            lblWarn.Text = "注意：结束进程可能导致该程序未保存的数据丢失，请确认后再操作。";
            lblWarn.Location = new Point(padX, list.Bottom + 14);
            Controls.Add(lblWarn);

            int btnY = lblWarn.Bottom + 18;
            btnKillRetry = UiKit.MakeButton("结束选中并重试移除", true, 188);
            btnRefresh = UiKit.MakeButton("刷新列表", false, 104);
            btnClose = UiKit.MakeButton("关闭", false, 104);
            btnKillRetry.Location = new Point(padX, btnY);
            btnClose.Location = new Point(W - padX - btnClose.Width, btnY);
            btnRefresh.Location = new Point(btnClose.Left - 12 - btnRefresh.Width, btnY);
            btnClose.DialogResult = DialogResult.Cancel;

            Controls.Add(btnKillRetry);
            Controls.Add(btnRefresh);
            Controls.Add(btnClose);
            Controls.Add(bar);

            ClientSize = new Size(W, btnY + 36 + 20);
            CancelButton = btnClose;

            btnKillRetry.Click += delegate { KillChecked(); };
            btnRefresh.Click += delegate { Reload(); };
            Fill(occupants);
        }

        private void Fill(List<OccupantInfo> occ)
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (OccupantInfo o in occ)
            {
                ListViewItem it = new ListViewItem(o.Name);
                it.SubItems.Add(o.Pid.ToString());
                it.SubItems.Add(o.ExePath);
                it.SubItems.Add(o.Path);
                it.Checked = true;
                it.Tag = o;
                list.Items.Add(it);
            }
            list.EndUpdate();
        }

        private void Reload()
        {
            List<OccupantInfo> occ = VolumeOccupant.Find(instanceId);
            Fill(occ);
            if (occ.Count == 0)
                lblInfo.Text = "占用进程已全部结束，点【结束选中并重试移除】即可再试一次。";
            else
                lblInfo.Text = "仍有 " + occ.Count + " 个程序占用该设备，勾选后结束它们再重试：";
        }

        private void KillChecked()
        {
            List<OccupantInfo> targets = new List<OccupantInfo>();
            foreach (ListViewItem it in list.CheckedItems)
            {
                OccupantInfo o = it.Tag as OccupantInfo;
                if (o != null) targets.Add(o);
            }
            if (targets.Count == 0)
            {
                UiDialog.Info(this, "移除设备", "未选择进程", "请先勾选要结束的进程。");
                return;
            }
            StringBuilder fail = new StringBuilder();
            foreach (OccupantInfo o in targets)
            {
                string msg;
                if (!CertDiagHelper.KillProcess(o.Pid, out msg))
                    fail.AppendLine(o.Name + " (PID " + o.Pid + ")：" + msg);
            }
            if (fail.Length > 0)
                UiDialog.Warn(this, "移除设备", "部分进程未能结束", fail.ToString().TrimEnd());
            DialogResult = DialogResult.Retry;
            Close();
        }
    }
}
