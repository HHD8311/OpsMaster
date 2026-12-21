using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace UsbPortMonitor
{
    // ================================================================
    //  设备性质分类：移动存储设备 / 打印机 / 电子证书 / 摄像头 …
    // ================================================================
    internal static class DeviceClassifier
    {
        public static bool IsStorage(UsbDevice d)
        {
            if (d == null) return false;
            if (d.Service.IndexOf("USBSTOR", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (d.ClassName.Equals("DiskDrive", StringComparison.OrdinalIgnoreCase)) return true;
            string blob = ((d.Name == null ? "" : d.Name) + " " + (d.Description == null ? "" : d.Description)).ToLowerInvariant();
            string[] kw = { "大容量存储", "mass storage", "usb disk", "flash disk", "flash drive", "usb flash",
                            "u盘", "u 盘", "闪存盘", "移动硬盘", "外置硬盘", "portable hard disk", "external hard",
                            "存储设备", "removable", "card reader", "读卡器" };
            foreach (string k in kw)
                if (blob.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        public static string NatureOf(UsbDevice d, UsbDb db)
        {
            return NatureOf(d, db == null || d == null ? "" : db.Vendor(d.Vid));
        }

        public static string NatureOf(UsbDevice d, string vendorName)
        {
            if (d == null) return "USB 设备";
            string cls = d.ClassName == null ? "" : d.ClassName.Trim();
            string svc = d.Service == null ? "" : d.Service.ToLowerInvariant();
            string name = d.Name == null ? "" : d.Name.ToLowerInvariant();
            string desc = d.Description == null ? "" : d.Description.ToLowerInvariant();
            string blob = name + " " + desc;

            // 1. 电子证书：智能卡读卡器 / UKey / CCID 令牌 / 加密狗
            if (CertDiagHelper.IsCertDevice(d.ClassName, d.Service, d.Name, d.Description, d.Manufacturer, vendorName))
                return "电子证书";

            // 2. 集线器
            if (svc.IndexOf("usbhub") >= 0 || blob.IndexOf("集线器") >= 0 ||
                blob.IndexOf("usb hub") >= 0 || name.Contains("hub"))
                return "集线器";

            // 3. 移动存储设备
            if (IsStorage(d)) return "移动存储设备";

            // 4. 打印机
            if (cls.Equals("Printer", StringComparison.OrdinalIgnoreCase) || svc.IndexOf("usbprint") >= 0 ||
                blob.IndexOf("打印机") >= 0 || blob.IndexOf("printer") >= 0 || blob.IndexOf("打印支持") >= 0)
                return "打印机";

            // 5. 扫描仪（先于摄像头判断，二者都可能属于 Image 类）
            if (blob.IndexOf("扫描仪") >= 0 || blob.IndexOf("scanner") >= 0)
                return "扫描仪";

            // 6. 摄像头
            if (cls.Equals("Camera", StringComparison.OrdinalIgnoreCase) || cls.Equals("Image", StringComparison.OrdinalIgnoreCase) ||
                blob.IndexOf("摄像头") >= 0 || blob.IndexOf("camera") >= 0 || blob.IndexOf("webcam") >= 0 ||
                blob.IndexOf("视频设备") >= 0 || blob.IndexOf("video device") >= 0)
                return "摄像头";

            // 7. 键盘
            if (cls.Equals("Keyboard", StringComparison.OrdinalIgnoreCase) ||
                blob.IndexOf("键盘") >= 0 || blob.IndexOf("keyboard") >= 0)
                return "键盘";

            // 8. 鼠标 / 触控板
            if (cls.Equals("Mouse", StringComparison.OrdinalIgnoreCase) ||
                blob.IndexOf("鼠标") >= 0 || blob.IndexOf("mouse") >= 0 || blob.IndexOf("touchpad") >= 0 ||
                blob.IndexOf("触控板") >= 0 || blob.IndexOf("触摸板") >= 0 || blob.IndexOf("trackpad") >= 0)
                return "鼠标/触控板";

            // 9. 游戏设备
            if (blob.IndexOf("游戏") >= 0 || blob.IndexOf("gamepad") >= 0 || blob.IndexOf("game controller") >= 0 ||
                blob.IndexOf("joystick") >= 0 || blob.IndexOf("xbox") >= 0 || blob.IndexOf("手柄") >= 0)
                return "游戏设备";

            // 10. 音频设备
            if (cls.Equals("MEDIA", StringComparison.OrdinalIgnoreCase) || cls.Equals("Audio", StringComparison.OrdinalIgnoreCase) ||
                svc.IndexOf("usbaudio") >= 0 || blob.IndexOf("音频") >= 0 || blob.IndexOf("audio") >= 0 ||
                blob.IndexOf("耳机") >= 0 || blob.IndexOf("headset") >= 0 || blob.IndexOf("麦克风") >= 0 ||
                blob.IndexOf("microphone") >= 0 || blob.IndexOf("扬声器") >= 0 || blob.IndexOf("speaker") >= 0 ||
                blob.IndexOf("sound") >= 0)
                return "音频设备";

            // 11. 蓝牙
            if (cls.Equals("Bluetooth", StringComparison.OrdinalIgnoreCase) ||
                blob.IndexOf("蓝牙") >= 0 || blob.IndexOf("bluetooth") >= 0)
                return "蓝牙";

            // 12. 手机 / 便携设备
            if (blob.IndexOf("mtp") >= 0 || blob.IndexOf("android") >= 0 || blob.IndexOf("iphone") >= 0 ||
                blob.IndexOf("ipad") >= 0 || blob.IndexOf("apple mobile") >= 0 || blob.IndexOf("便携设备") >= 0 ||
                blob.IndexOf("portable device") >= 0 || blob.IndexOf("adb") >= 0 || blob.IndexOf("手机") >= 0)
                return "手机/便携设备";

            // 13. 网络设备
            if (cls.Equals("Net", StringComparison.OrdinalIgnoreCase) || svc.IndexOf("rndis") >= 0 ||
                svc.IndexOf("usb8023") >= 0 || svc.IndexOf("usbnet") >= 0 ||
                blob.IndexOf("网卡") >= 0 || blob.IndexOf("网络适配器") >= 0 || blob.IndexOf("ethernet") >= 0 ||
                blob.IndexOf("wi-fi") >= 0 || blob.IndexOf("wifi") >= 0 || blob.IndexOf("wlan") >= 0)
                return "网络设备";

            // 14. 串口设备
            if (cls.Equals("Ports", StringComparison.OrdinalIgnoreCase) || blob.IndexOf("串口") >= 0 ||
                blob.IndexOf("usb-serial") >= 0 || blob.IndexOf("usb serial") >= 0 || blob.IndexOf("ch340") >= 0 ||
                blob.IndexOf("cp210") >= 0 || blob.IndexOf("ft232") >= 0 || blob.IndexOf("pl2303") >= 0 ||
                svc.IndexOf("usbser") >= 0 || svc.IndexOf("serial") >= 0)
                return "串口设备";

            // 15. 指纹 / 安全设备
            if (cls.Equals("Biometric", StringComparison.OrdinalIgnoreCase) ||
                blob.IndexOf("指纹") >= 0 || blob.IndexOf("fingerprint") >= 0)
                return "指纹/安全设备";

            // 16. 复合设备
            if (blob.IndexOf("composite") >= 0 || blob.IndexOf("复合设备") >= 0)
                return "USB 复合设备";

            // 17. 通用 HID 输入设备
            if (cls.Equals("HIDClass", StringComparison.OrdinalIgnoreCase))
                return "输入设备";

            return "其他 USB 设备";
        }

        public static Color NatureColor(string nature)
        {
            switch (nature)
            {
                case "移动存储设备": return Color.FromArgb(126, 34, 206);   // 紫
                case "电子证书": return Fusion.Pal.Primary;       // 蓝
                case "打印机": return Color.FromArgb(15, 118, 110);         // 青
                case "摄像头": return Color.FromArgb(190, 24, 93);          // 玫红
                default: return Color.FromArgb(55, 65, 81);                 // 深灰
            }
        }
    }

    // ================================================================
    //  安全移除设备（CM_Request_Device_Eject）
    // ================================================================
    internal static class UsbEject
    {
        private const int CR_SUCCESS = 0;
        private const int CR_REMOVE_VETOED = 0x17;
        private const int CR_ACCESS_DENIED = 0x33;

        private enum PNP_VETO_TYPE
        {
            TypeUnknown = 0, LegacyDevice = 1, PendingClose = 2, WindowsApp = 3, WindowsService = 4,
            OutstandingOpen = 5, Device = 6, Driver = 7, IllegalDeviceRequest = 8, InsufficientPower = 9,
            NonDisableable = 10, LegacyDriver = 11, InsufficientRights = 12, AlreadyRemoved = 13
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNode(out uint pdnDevInst, string pDeviceID, uint ulFlags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID(uint dnDevInst, StringBuilder buffer, uint bufferLen, uint ulFlags);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_Parent(out uint pdnDevInst, uint dnDevInst, uint ulFlags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        // 注意：pszVetoName 用调用方清零的 byte[] 接收（512 个 WCHAR）。系统只写入名字本身、不保证补 \0，
        // 若用 StringBuilder 会读入缓冲区残留内容，在“移除失败”提示里显示乱码。
        private static extern int CM_Request_Device_Eject(uint dnDevInst, out PNP_VETO_TYPE pVetoType,
            byte[] pszVetoName, uint ulNameLength, uint ulFlags);

        public static string TopInstanceId(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return instanceId;
            uint dn;
            if (CM_Locate_DevNode(out dn, instanceId, 0) != CR_SUCCESS) return instanceId;
            uint cur = dn;
            string curId = instanceId;
            // 复合设备的接口子节点（&MI_ / &COL）不能单独移除，需要向上找到整台 USB 设备
            for (int guard = 0; guard < 6; guard++)
            {
                bool isChild = curId.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               curId.IndexOf("&COL", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isChild) break;
                uint parent;
                if (CM_Get_Parent(out parent, cur, 0) != CR_SUCCESS) break;
                StringBuilder idb = new StringBuilder(1024);
                if (CM_Get_Device_ID(parent, idb, 1024, 0) != CR_SUCCESS) break;
                cur = parent;
                curId = idb.ToString();
            }
            return curId;
        }

        public static string ParentInstanceId(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            uint dn;
            if (CM_Locate_DevNode(out dn, instanceId, 0) != CR_SUCCESS) return null;
            uint parent;
            if (CM_Get_Parent(out parent, dn, 0) != CR_SUCCESS) return null;
            StringBuilder idb = new StringBuilder(1024);
            if (CM_Get_Device_ID(parent, idb, 1024, 0) != CR_SUCCESS) return null;
            return idb.ToString();
        }

        public static bool TryEject(string instanceId, out string message, out bool accessDenied)
        {
            return EjectCore(instanceId, out message, out accessDenied);
        }

        public static bool EjectByInstanceId(string instanceId, out string message)
        {
            bool denied;
            return EjectCore(instanceId, out message, out denied);
        }

        private static bool EjectCore(string instanceId, out string message, out bool accessDenied)
        {
            message = "";
            accessDenied = false;
            if (string.IsNullOrEmpty(instanceId)) { message = "无效的设备实例 ID。"; return false; }

            uint devInst;
            int cr = CM_Locate_DevNode(out devInst, instanceId, 0);
            if (cr != CR_SUCCESS)
            {
                message = "找不到设备节点（错误码 0x" + cr.ToString("X") + "），设备可能已经断开。";
                return false;
            }

            // 复合设备的接口子节点（&MI_ / &COL）不能单独移除，需要向上找到整台 USB 设备
            string curId = TopInstanceId(instanceId);
            uint cur;
            if (CM_Locate_DevNode(out cur, curId, 0) != CR_SUCCESS) cur = devInst;

            if (curId.IndexOf("ROOT_HUB", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                message = "系统根集线器属于系统关键设备，不能移除。";
                return false;
            }

            PNP_VETO_TYPE veto;
            byte[] vetoBuf = new byte[1024];
            cr = CM_Request_Device_Eject(cur, out veto, vetoBuf, 512, 0);
            if (cr == CR_SUCCESS)
            {
                message = "已安全移除设备。";
                return true;
            }
            // 缓冲区里通常没有 '\0' 结尾，直接解码会把残留数据一起读出来（弹窗出现约 300 字乱码），
            // 必须按“像本程序文案的字符”逐个清理。
            string vetoNameText = CleanVetoName(Encoding.Unicode.GetString(vetoBuf));
            if (cr == CR_REMOVE_VETOED)
            {
                message = "无法移除：" + VetoText(veto, vetoNameText) + "。";
                return false;
            }
            if (cr == CR_ACCESS_DENIED)
            {
                accessDenied = true;
                message = "权限不足，需要以管理员身份执行移除。";
                return false;
            }
            message = "移除失败（错误码 0x" + cr.ToString("X") + "），该设备可能不支持热移除。";
            return false;
        }

        // veto 名称清理：缓冲区是 512 个 WCHAR 的原始内存，系统只写入名字本身、不保证以 '\0' 结尾，
        // 直接解码会把残留数据一并读出来。这里从第 0 个字符开始逐个保留，遇到下面情况立即截断：
        //   1) 控制字符（<0x20，制表符除外）；2) 孤立代理项（0xD800-0xDFFF）；
        //   3) 韩文 / 日文假名 / 西里尔等明显不属于本程序文案的字符。
        // 仅保留 ASCII 可见字符、CJK 统一表意文字、CJK 标点、全角字符和常用符号（·、—、… 等）。
        internal static string CleanVetoName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            StringBuilder sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                bool keep =
                    (c >= 0x20 && c <= 0x7E) ||        // ASCII 可见字符
                    (c >= 0x4E00 && c <= 0x9FFF) ||    // CJK 统一表意文字
                    (c >= 0x3000 && c <= 0x303F) ||    // CJK 标点
                    (c >= 0xFF00 && c <= 0xFFEF) ||    // 全角字符
                    (c >= 0x2000 && c <= 0x206F) ||    // 常用符号
                    c == '\t';                         // 制表符
                if (!keep) break;
                sb.Append(c);
            }
            return TruncateVeto(sb.ToString());
        }

        // 总长截到 120 个字符，超出部分用省略号代替
        private const int VetoNameMaxLength = 120;

        internal static string TruncateVeto(string s)
        {
            s = s == null ? "" : s.Trim();
            if (s.Length <= VetoNameMaxLength) return s;
            return s.Substring(0, VetoNameMaxLength) + "…";
        }

        private static string VetoText(PNP_VETO_TYPE t, string name)
        {
            string who = string.IsNullOrEmpty(name) ? "" : "（" + TruncateVeto(name) + "）";
            switch (t)
            {
                case PNP_VETO_TYPE.PendingClose: return "设备上有文件尚未关闭" + who;
                case PNP_VETO_TYPE.OutstandingOpen: return "有程序正在使用该设备" + who;
                case PNP_VETO_TYPE.WindowsApp: return "应用程序拒绝移除" + who;
                case PNP_VETO_TYPE.WindowsService: return "系统服务正在使用" + who;
                case PNP_VETO_TYPE.LegacyDriver: return "旧式驱动拒绝移除" + who;
                case PNP_VETO_TYPE.LegacyDevice: return "旧式设备拒绝移除" + who;
                case PNP_VETO_TYPE.InsufficientRights: return "权限不足";
                case PNP_VETO_TYPE.NonDisableable: return "设备不可移除";
                case PNP_VETO_TYPE.InsufficientPower: return "电源不足";
                case PNP_VETO_TYPE.AlreadyRemoved: return "设备已被移除";
                case PNP_VETO_TYPE.IllegalDeviceRequest: return "系统不允许热移除该设备（通常是系统关键设备或正被驱动占用）";
                case PNP_VETO_TYPE.Device: return "设备当前无法移除" + who;
                case PNP_VETO_TYPE.Driver: return "驱动程序拒绝移除" + who;
                default: return "设备当前无法移除" + who;
            }
        }

        // 以管理员身份重新启动本程序执行 --eject（弹 UAC）
        public static bool RunElevated(string instanceId, out bool cancelled)
        {
            cancelled = false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, "--eject \"" + instanceId + "\"");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Normal;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit(120000);
                    if (!p.HasExited) return false;
                    return p.ExitCode == 0;
                }
            }
            catch (Win32Exception ex)
            {
                cancelled = ex.NativeErrorCode == 1223;
                return false;
            }
            catch { return false; }
        }
    }
}
