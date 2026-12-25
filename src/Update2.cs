// ============================================================
//  自动更新（v9.0 新增，v10.0 沿用）
//  · 从 GitHub Releases 读取最新版本号，与当前 OpsEnv.Ver 比较
//  · 有新版：可一键下载 → 退出程序 → 替换 exe → 自动重启
//  · 启动时静默检查（每天最多一次），也可在「关于」或托盘菜单手动检查
// ============================================================
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Fusion
{
    internal static class Updater
    {
        public const string RepoName = "HHD8311/OpsMaster";
        public const string ApiUrl = "https://api.github.com/repos/HHD8311/OpsMaster/releases/latest";
        public const string PageUrl = "https://github.com/HHD8311/OpsMaster/releases/latest";

        static string _tag = "";
        static string _notes = "";
        static string _asset = "";

        public static string LatestVersion { get { return _tag; } }

        // ── 启动时静默检查：同一天只查一次 ──
        public static void AutoCheck(Form owner)
        {
            try
            {
                Log("启动检查：auto_update=" + OpsSettings.Flag("auto_update", true) + " last=" + OpsSettings.Get("last_update_check", ""));
                if (!OpsSettings.Flag("auto_update", true)) return;
                string last = OpsSettings.Get("last_update_check", "");
                if (last == DateTime.Now.ToString("yyyy-MM-dd")) return;
                OpsSettings.Set("last_update_check", DateTime.Now.ToString("yyyy-MM-dd"));
                Log("已记录本次检查日期，开始请求 GitHub");
            }
            catch (Exception ex) { Log("启动检查异常：" + ex.Message); return; }
            Check(owner, true);
        }

        static void Log(string s)
        {
            try
            {
                OpsEnv.Ensure(OpsEnv.LogDir);
                File.AppendAllText(Path.Combine(OpsEnv.LogDir, "检查更新.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + "\r\n", new UTF8Encoding(true));
            }
            catch { }
        }

        // ── 手动 / 静默检查 ──
        public static void Check(Form owner, bool silent)
        {
            Thread t = new Thread(delegate()
            {
                string err = null;
                bool newer = false;
                try { newer = Fetch(); Log("检查完成：最新 " + _tag + "，当前 " + OpsEnv.Ver + "，有更新=" + newer); }
                catch (Exception ex) { err = ex.Message; Log("检查失败：" + err); }

                try
                {
                    if (owner == null || owner.IsDisposed) return;
                    owner.BeginInvoke((MethodInvoker)delegate
                    {
                        if (err != null)
                        {
                            if (!silent) Dlg.Show(owner, "检查更新失败：\r\n" + err + "\r\n\r\n可以手动打开：" + PageUrl,
                                "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            return;
                        }
                        if (newer) Prompt(owner);
                        else if (!silent)
                            Dlg.Show(owner, "已经是最新版本：" + OpsEnv.Ver + "\r\n\r\n仓库：" + PageUrl,
                                "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    });
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        // 返回是否有更新；解析失败抛异常
        static bool Fetch()
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(ApiUrl);
            req.UserAgent = "OpsMaster-Updater";
            req.Accept = "application/vnd.github+json";
            req.Timeout = 12000;
            req.ReadWriteTimeout = 12000;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                string json = sr.ReadToEnd();
                Match mt = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
                if (!mt.Success) throw new Exception("未读取到版本号（可能仓库暂无 Release）");
                _tag = mt.Groups[1].Value.Trim();
                Match mb = Regex.Match(json, "\"body\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                _notes = mb.Success ? Unescape(mb.Groups[1].Value) : "";
                if (_notes.Length > 260) _notes = _notes.Substring(0, 260) + "…";
                Match ma = Regex.Match(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+?\\.exe)\"");
                _asset = ma.Success ? ma.Groups[1].Value : "";
            }
            return Compare(_tag, OpsEnv.Ver) > 0;
        }

        static string Unescape(string s)
        {
            s = s.Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\t", " ").Replace("\\\"", "\"");
            return s.Replace("\\\\", "\\");
        }

        // "v9.0" / "9.0" → 数字数组，逐段比较
        static int Compare(string a, string b)
        {
            int[] x = ParseVer(a), y = ParseVer(b);
            int n = Math.Max(x.Length, y.Length);
            for (int i = 0; i < n; i++)
            {
                int xi = i < x.Length ? x[i] : 0;
                int yi = i < y.Length ? y[i] : 0;
                if (xi != yi) return xi > yi ? 1 : -1;
            }
            return 0;
        }

        static int[] ParseVer(string s)
        {
            if (s == null) return new int[0];
            MatchCollection ms = Regex.Matches(s, "\\d+");
            int[] r = new int[ms.Count];
            for (int i = 0; i < ms.Count; i++) int.TryParse(ms[i].Value, out r[i]);
            return r;
        }

        static void Prompt(Form owner)
        {
            string msg = "发现新版本 " + _tag + "（当前 " + OpsEnv.Ver + "）\r\n";
            if (_notes.Length > 0) msg += "\r\n更新内容：\r\n" + _notes + "\r\n";
            msg += "\r\n是否现在下载并自动更新？\r\n（下载完成后程序会自动退出、替换文件并重新启动）";
            if (string.IsNullOrEmpty(_asset))
            {
                if (Dlg.Show(owner, msg + "\r\n\r\n该版本未提供 exe 附件，将打开发布页手动下载。", "发现新版本",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Information) == DialogResult.OK)
                    OpenPage();
                return;
            }
            if (Dlg.Show(owner, msg, "发现新版本", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return;
            DownloadAndApply(owner);
        }

        public static void DownloadAndApply(Form owner)
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "OpsMasterUpdate");
                OpsEnv.Ensure(dir);
                string file = Path.Combine(dir, "OpsMaster-" + _tag + ".exe");
                string url = _asset;
                string zip = "";

                if (url.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    Download(url, file);
                }
                else
                {
                    zip = Path.Combine(dir, "update.zip");
                    Download(url, zip);
                }

                string exe = Application.ExecutablePath;
                string script = Path.Combine(dir, "apply_update.cmd");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine("ping 127.0.0.1 -n 4 >nul");
                if (zip.Length > 0)
                {
                    sb.AppendLine("powershell -NoProfile -Command \"Expand-Archive -LiteralPath '" + zip + "' -DestinationPath '" + dir + "\\x' -Force\"");
                    sb.AppendLine("for /r \"" + dir + "\\x\" %%f in (*.exe) do copy /y \"%%f\" \"" + exe + "\" >nul");
                }
                else
                {
                    sb.AppendLine("copy /y \"" + file + "\" \"" + exe + "\" >nul");
                }
                sb.AppendLine("start \"\" \"" + exe + "\"");
                sb.AppendLine("del /f /q \"" + script + "\" >nul");
                File.WriteAllText(script, sb.ToString(), Encoding.Default);

                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", "/c \"" + script + "\"");
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.CreateNoWindow = true;
                Process.Start(psi);

                Dlg.Show(owner, "更新文件已下载。\r\n程序将退出，约 3 秒后自动替换并重新启动。", "自动更新",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                Application.Exit();
            }
            catch (Exception ex)
            {
                Dlg.Show(owner, "下载或更新失败：" + ex.Message + "\r\n\r\n可手动打开发布页下载：" + PageUrl,
                    "自动更新", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        static void Download(string url, string file)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            using (WebClient wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "OpsMaster-Updater");
                wc.DownloadFile(url, file);
            }
            if (!File.Exists(file) || new FileInfo(file).Length < 100000)
                throw new Exception("下载的文件不完整");
        }

        public static void OpenPage()
        {
            try { Process.Start(PageUrl); } catch { }
        }
    }

    // ── 关于窗口（含检查更新）──
    internal class AboutForm : Form
    {
        public AboutForm()
        {
            Text = "关于 运维总管";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = Pal.Card;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            ClientSize = new Size(520, 316);

            Label title = new Label
            {
                Text = "运维总管 OpsMaster  " + OpsEnv.Ver,
                Font = Pal.FontUI(14F, FontStyle.Bold),
                ForeColor = Pal.Text,
                AutoSize = true,
                Location = new Point(24, 20)
            };
            Controls.Add(title);

            Label sub = new Label
            {
                Text = "十四合一桌面运维工具箱\r\n网络与共享｜设备与外设｜系统维护｜数据与备份｜智能服务\r\n共享管家 · 智能问答（可联网）· 扫描搭档 · 打印雷达 · USB 值守 · 网络管家\r\n日志哨兵 · 系统修复 · 驱动备份 · 注册表管理 · 目录管家 · 运行库医生\r\n重装方案 · 服务医生（服务起不来时先看这里）\r\n\r\n快捷键：Ctrl+1~9 切换模块，Ctrl+0 / Esc 回首页，Ctrl+T 切换主题\r\n数据目录：" + OpsEnv.DataDir,
                AutoSize = false,
                Size = new Size(472, 152),
                Location = new Point(24, 56),
                ForeColor = Pal.Sub,
                BackColor = Pal.Card
            };
            Controls.Add(sub);

            LinkLabel link = new LinkLabel
            {
                Text = "github.com/" + Updater.RepoName,
                AutoSize = true,
                LinkColor = Pal.PrimaryDeep,
                ActiveLinkColor = Pal.Primary,
                Location = new Point(24, 220)
            };
            link.LinkClicked += delegate { Updater.OpenPage(); };
            Controls.Add(link);
            link.BringToFront();

            Button check = MakeButton("检查更新", true);
            check.SetBounds(24, 258, 116, 34);
            check.Click += delegate { Updater.Check(this, false); };
            Controls.Add(check);

            Button page = MakeButton("打开发布页", false);
            page.SetBounds(150, 258, 116, 34);
            page.Click += delegate { Updater.OpenPage(); };
            Controls.Add(page);

            Button ok = MakeButton("关闭", false);
            ok.SetBounds(384, 258, 112, 34);
            ok.Click += delegate { Close(); };
            Controls.Add(ok);
            AcceptButton = ok;
            CancelButton = ok;
        }

        static Button MakeButton(string text, bool primary)
        {
            Button b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Pal.Primary : Pal.Card,
                ForeColor = primary ? Color.White : Pal.Text,
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderColor = primary ? Pal.Primary : Pal.Line;
            return b;
        }
    }
}
