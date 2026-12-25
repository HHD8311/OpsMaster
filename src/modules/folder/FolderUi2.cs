// ============================================================
//  目录管家（FolderSteward）—— 第 3~5 页
//  · 大文件与缓存：按阈值扫描大文件、识别并清理缓存目录
//  · 应用数据：微信 / QQ / 浏览器数据迁移（固定 Junction 兼容层）
//  · 其他用户 / Profile：其他用户目录（加载 NTUSER.DAT）、整份 Profile 迁移
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace FolderSteward
{
    public partial class MainForm
    {
        // 大文件与缓存
        private TextBox _txtScanRoot;
        private NumericUpDown _numMinMB;
        private ListView _lvBig;
        private ListView _lvCache;
        private List<FolderItem> _caches = new List<FolderItem>();
        private List<Cleaner.BigFile> _bigFiles = new List<Cleaner.BigFile>();
        private volatile bool _cancelBig;
        private volatile bool _scanningBig;

        // 应用数据
        private ListView _lvApps;
        private List<FolderItem> _apps = new List<FolderItem>();
        private volatile bool _scanningApps;
        private volatile bool _cancelApps;

        // 其他用户
        private ListView _lvUsers;
        private List<UserProfileItem> _users = new List<UserProfileItem>();
        private TextBox _userLog;

        // ==================== 第 3 页：大文件与缓存 ====================

        private void BuildScanPage(Panel host)
        {
            Panel top = NewCard();
            top.Dock = DockStyle.Top;
            top.Height = 62;
            top.Padding = new Padding(14, 8, 14, 8);
            host.Controls.Add(top);

            Label l1 = new Label();
            l1.Text = "扫描位置";
            l1.AutoSize = true;
            l1.Font = FBody;
            l1.ForeColor = Fusion.Pal.Sub;
            l1.BackColor = Fusion.Pal.Card;
            l1.Location = new Point(14, 20);
            top.Controls.Add(l1);

            _txtScanRoot = new TextBox();
            _txtScanRoot.BorderStyle = BorderStyle.None;
            _txtScanRoot.Font = FBody;
            _txtScanRoot.SetBounds(84, 17, 330, 22);
            _txtScanRoot.Text = FsCore.ProfileDir;
            top.Controls.Add(_txtScanRoot);

            Button browse = MakeButton("浏览…", 70, false);
            browse.SetBounds(422, 12, 70, 30);
            browse.Click += delegate
            {
                FolderBrowserDialog d = new FolderBrowserDialog();
                d.Description = "选择要扫描的目录";
                if (Directory.Exists(_txtScanRoot.Text)) d.SelectedPath = _txtScanRoot.Text;
                if (d.ShowDialog(this) == DialogResult.OK) _txtScanRoot.Text = d.SelectedPath;
            };
            top.Controls.Add(browse);

            Label l2 = new Label();
            l2.Text = "超过";
            l2.AutoSize = true;
            l2.Font = FBody;
            l2.ForeColor = Fusion.Pal.Sub;
            l2.BackColor = Fusion.Pal.Card;
            l2.Location = new Point(504, 20);
            top.Controls.Add(l2);

            _numMinMB = new NumericUpDown();
            _numMinMB.Minimum = 1;
            _numMinMB.Maximum = 100000;
            _numMinMB.Value = 100;
            _numMinMB.Font = FBody;
            _numMinMB.BorderStyle = BorderStyle.FixedSingle;
            _numMinMB.SetBounds(540, 15, 76, 24);
            top.Controls.Add(_numMinMB);

            Label l3 = new Label();
            l3.Text = "MB 的文件";
            l3.AutoSize = true;
            l3.Font = FBody;
            l3.ForeColor = Fusion.Pal.Sub;
            l3.BackColor = Fusion.Pal.Card;
            l3.Location = new Point(620, 20);
            top.Controls.Add(l3);

            Button scan = MakeButton("开始扫描", 92, true);
            scan.SetBounds(700, 12, 92, 30);
            scan.Click += delegate { ScanBigFiles(); };
            top.Controls.Add(scan);

            Button stop = MakeButton("停止", 62, false);
            stop.SetBounds(798, 12, 62, 30);
            stop.Click += delegate { _cancelBig = true; SetStatus("正在停止扫描…"); };
            top.Controls.Add(stop);

            Panel split = new Panel();
            split.Dock = DockStyle.Fill;
            split.BackColor = Fusion.Pal.Bg;
            split.Padding = new Padding(0, 10, 0, 0);
            host.Controls.Add(split);
            split.BringToFront();

            SplitContainer sc = new SplitContainer();
            sc.Dock = DockStyle.Fill;
            sc.Orientation = Orientation.Vertical;
            sc.BackColor = Fusion.Pal.Bg;
            sc.SplitterWidth = 8;
            sc.Panel1.BackColor = Fusion.Pal.Bg;
            sc.Panel2.BackColor = Fusion.Pal.Bg;
            split.Controls.Add(sc);

            // 左：大文件
            Panel leftCard = NewCard();
            leftCard.Dock = DockStyle.Fill;
            leftCard.Padding = new Padding(12, 8, 12, 10);
            sc.Panel1.Controls.Add(leftCard);

            Label lt = new Label();
            lt.Text = "大文件（按大小倒序，最多显示 300 个）";
            lt.Dock = DockStyle.Top;
            lt.Height = 26;
            lt.Font = FBodyBold;
            lt.ForeColor = Fusion.Pal.Text;
            lt.BackColor = Fusion.Pal.Card;
            leftCard.Controls.Add(lt);

            Panel lbar = new Panel();
            lbar.Dock = DockStyle.Bottom;
            lbar.Height = 34;
            lbar.BackColor = Fusion.Pal.Card;
            leftCard.Controls.Add(lbar);

            FlowLayoutPanel lf = new FlowLayoutPanel();
            lf.Dock = DockStyle.Fill;
            lf.FlowDirection = FlowDirection.LeftToRight;
            lf.WrapContents = false;
            lf.BackColor = Fusion.Pal.Card;
            lbar.Controls.Add(lf);
            FlowAdd(lf, "打开位置", false, delegate { OpenBigFile(false); });
            FlowAdd(lf, "移入回收站", false, delegate { OpenBigFile(true); });

            _lvBig = NewList(leftCard, false);
            _lvBig.Columns.Add("大小", 92, HorizontalAlignment.Right);
            _lvBig.Columns.Add("文件", 620);
            _lvBig.Columns.Add("修改时间", 130);

            // 右：缓存
            Panel rightCard = NewCard();
            rightCard.Dock = DockStyle.Fill;
            rightCard.Padding = new Padding(12, 8, 12, 10);
            sc.Panel2.Controls.Add(rightCard);

            Label rt = new Label();
            rt.Text = "缓存与临时目录";
            rt.Dock = DockStyle.Top;
            rt.Height = 26;
            rt.Font = FBodyBold;
            rt.ForeColor = Fusion.Pal.Text;
            rt.BackColor = Fusion.Pal.Card;
            rightCard.Controls.Add(rt);

            Panel rbar = new Panel();
            rbar.Dock = DockStyle.Bottom;
            rbar.Height = 34;
            rbar.BackColor = Fusion.Pal.Card;
            rightCard.Controls.Add(rbar);

            FlowLayoutPanel rf = new FlowLayoutPanel();
            rf.Dock = DockStyle.Fill;
            rf.FlowDirection = FlowDirection.LeftToRight;
            rf.WrapContents = false;
            rf.BackColor = Fusion.Pal.Card;
            rbar.Controls.Add(rf);
            FlowAdd(rf, "统计大小", false, delegate { SizeCaches(); });
            FlowAdd(rf, "清理所选", false, delegate { CleanSelectedCache(); });

            _lvCache = NewList(rightCard, true);
            _lvCache.Columns.Add("名称", 132);
            _lvCache.Columns.Add("大小", 80, HorizontalAlignment.Right);
            _lvCache.Columns.Add("路径", 520);

            LoadCaches();

            host.Resize += delegate
            {
                try { sc.SplitterDistance = Math.Max(320, sc.Width - 560); } catch { }
            };
            try { sc.SplitterDistance = Math.Max(320, sc.Width - 560); } catch { }
        }

        private void LoadCaches()
        {
            _caches = Cleaner.Caches();
            _lvCache.BeginUpdate();
            try
            {
                _lvCache.Items.Clear();
                foreach (FolderItem f in _caches)
                {
                    ListViewItem li = new ListViewItem(f.Name);
                    li.SubItems.Add(f.SizeText);
                    li.SubItems.Add(f.Path);
                    li.Tag = f;
                    _lvCache.Items.Add(li);
                }
            }
            finally { _lvCache.EndUpdate(); }
        }

        private void SizeCaches()
        {
            List<FolderItem> work = new List<FolderItem>(_caches);
            SetStatus("正在统计缓存大小…");
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            Fusion.Async2.Run(this, delegate
            {
                foreach (FolderItem f in work)
                {
                    int files, dirs;
                    f.Size = FsCore.DirSize(f.Path, null, null, out files, out dirs);
                    f.Files = files;
                    Ui(delegate { RefreshCacheRow(f); });
                }
            }, delegate
            {
                _bar.Visible = false;
                _bar.Style = ProgressBarStyle.Continuous;
                long total = 0;
                foreach (FolderItem f in _caches) if (f.Size > 0) total += f.Size;
                SetStatus("缓存合计 " + FsCore.Human(total) + " · 可勾选后清理");
            });
        }

        private void RefreshCacheRow(FolderItem f)
        {
            foreach (ListViewItem li in _lvCache.Items)
            {
                if (li.Tag == f)
                {
                    li.SubItems[1].Text = f.SizeText;
                    break;
                }
            }
        }

        private void CleanSelectedCache()
        {
            List<FolderItem> picked = new List<FolderItem>();
            foreach (ListViewItem li in _lvCache.Items)
                if (li.Checked)
                {
                    FolderItem f = li.Tag as FolderItem;
                    if (f != null) picked.Add(f);
                }
            if (picked.Count == 0) { SetStatus("请先勾选要清理的缓存目录"); return; }
            long sum = 0;
            foreach (FolderItem f in picked) if (f.Size > 0) sum += f.Size;
            string ask = "将清理 " + picked.Count + " 个缓存目录里的内容（保留目录本身）" +
                         (sum > 0 ? "，预计释放 " + FsCore.Human(sum) : "") +
                         "。\r\n\r\n正在运行的程序占用的文件会自动跳过。确定清理吗？";
            if (Fusion.Dlg.Show(this, ask, "清理缓存", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;

            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            SetStatus("正在清理缓存…");
            Fusion.Async2.Run(this, delegate
            {
                long freed = 0;
                foreach (FolderItem f in picked)
                    freed += Cleaner.Clean(f, delegate(string s) { SetStatus(s); });
                Ui(delegate
                {
                    _bar.Visible = false;
                    _bar.Style = ProgressBarStyle.Continuous;
                    SetStatus("缓存清理完成，释放 " + FsCore.Human(freed));
                    Fusion.Dlg.Show(this, "清理完成，释放 " + FsCore.Human(freed) + "。", "清理缓存",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    LoadCaches();
                });
            }, null);
        }

        private void ScanBigFiles()
        {
            if (_scanningBig) { SetStatus("正在扫描中…"); return; }
            string root = _txtScanRoot.Text.Trim();
            if (!Directory.Exists(root)) { SetStatus("扫描位置不存在：" + root); return; }
            long min = (long)_numMinMB.Value * 1024L * 1024L;
            _scanningBig = true;
            _cancelBig = false;
            _lvBig.Items.Clear();
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            SetStatus("正在扫描大文件…");
            Fusion.Async2.Run(this, delegate
            {
                List<Cleaner.BigFile> list = Cleaner.ScanBig(root, min, 300,
                    delegate { return _cancelBig; },
                    delegate(int n, string dir) { SetStatus("已扫描 " + n + " 个目录：" + ShortPath(dir)); });
                _bigFiles = list;
                Ui(delegate
                {
                    _scanningBig = false;
                    _bar.Visible = false;
                    _bar.Style = ProgressBarStyle.Continuous;
                    _lvBig.BeginUpdate();
                    try
                    {
                        _lvBig.Items.Clear();
                        foreach (Cleaner.BigFile b in _bigFiles)
                        {
                            ListViewItem li = new ListViewItem(FsCore.Human(b.Size));
                            li.SubItems.Add(b.Path);
                            li.SubItems.Add(b.Modified.ToString("yyyy-MM-dd HH:mm"));
                            li.Tag = b;
                            _lvBig.Items.Add(li);
                        }
                    }
                    finally { _lvBig.EndUpdate(); }
                    long sum = 0;
                    foreach (Cleaner.BigFile b in _bigFiles) sum += b.Size;
                    SetStatus("扫描完成：找到 " + _bigFiles.Count + " 个大文件，合计 " + FsCore.Human(sum));
                });
            }, null);
        }

        private void OpenBigFile(bool recycle)
        {
            if (_lvBig.SelectedItems.Count == 0) { SetStatus("请先选中一个文件"); return; }
            Cleaner.BigFile b = _lvBig.SelectedItems[0].Tag as Cleaner.BigFile;
            if (b == null) return;
            if (!File.Exists(b.Path)) { SetStatus("文件已不存在"); return; }
            if (!recycle)
            {
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + b.Path + "\""); }
                catch { }
                return;
            }
            string ask = "把下面的文件移入回收站吗？\r\n\r\n" + b.Path + "\r\n大小：" + FsCore.Human(b.Size) +
                         "\r\n\r\n可在回收站里还原。";
            if (Fusion.Dlg.Show(this, ask, "移入回收站", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;
            string err;
            if (Cleaner.Recycle(b.Path, out err))
            {
                Fusion.OpsAudit.Write("目录管家", "删除大文件", b.Path, true, FsCore.Human(b.Size));
                SetStatus("已移入回收站：" + b.Path);
                _lvBig.SelectedItems[0].Remove();
            }
            else
            {
                Fusion.OpsAudit.Write("目录管家", "删除大文件", b.Path, false, err);
                Fusion.Dlg.Show(this, "移入回收站失败：\r\n" + err, "删除失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string ShortPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            if (p.Length <= 60) return p;
            return p.Substring(0, 30) + "…" + p.Substring(p.Length - 28);
        }

        // ==================== 第 4 页：应用数据 ====================

        private void BuildAppPage(Panel host)
        {
            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 48;
            bar.BackColor = Fusion.Pal.Bg;
            host.Controls.Add(bar);

            FlowLayoutPanel flow = new FlowLayoutPanel();
            flow.Dock = DockStyle.Fill;
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = false;
            flow.BackColor = Fusion.Pal.Bg;
            flow.Padding = new Padding(0, 8, 0, 0);
            bar.Controls.Add(flow);
            FlowAdd(flow, "刷新检测", false, delegate { LoadApps(false); });
            FlowAdd(flow, "全盘扫描", false, delegate { LoadApps(true); });
            FlowAdd(flow, "统计大小", false, delegate { SizeApps(); });
            FlowAdd(flow, "打开目录", false, delegate
            {
                FolderItem f = SelectedApp();
                if (f != null && Directory.Exists(f.Path)) FsCore.Open(f.Path);
            });
            FlowAdd(flow, "删除所选", false, delegate { DeleteApps(); });
            FlowAdd(flow, "迁移所选到…", true, delegate { MigrateApps(); });

            Panel card = NewCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(12, 10, 12, 10);
            host.Controls.Add(card);
            card.BringToFront();

            _lvApps = NewList(card, true);
            _lvApps.Columns.Add("名称", 190);
            _lvApps.Columns.Add("路径", 520);
            _lvApps.Columns.Add("大小", 96, HorizontalAlignment.Right);
            _lvApps.Columns.Add("说明", 320);
            _lvApps.DoubleClick += delegate
            {
                FolderItem f = SelectedApp();
                if (f != null && Directory.Exists(f.Path)) FsCore.Open(f.Path);
            };

            Label tip = new Label();
            tip.Dock = DockStyle.Bottom;
            tip.Height = 46;
            tip.Text = "「全盘扫描」会遍历 AppData(Local/Roaming/LocalLow)、ProgramData 和文档，把所有应用数据目录列出来（不含大小）。\r\n" +
                       "迁移固定使用 Junction 兼容层；删除会连同目录本身一起清掉，请先退出对应程序，否则文件被占用删不干净。";
            tip.Font = FSmall;
            tip.ForeColor = Fusion.Pal.Sub;
            tip.BackColor = Fusion.Pal.Card;
            tip.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(tip);

            LoadApps(false);
        }

        private void LoadApps(bool deep)
        {
            if (deep)
            {
                if (_scanningApps) { SetStatus("正在扫描中，请稍候…"); return; }
                _scanningApps = true;
                _cancelApps = false;
                _bar.Style = ProgressBarStyle.Marquee;
                _bar.MarqueeAnimationSpeed = 26;
                _bar.Visible = true;
                SetStatus("正在全盘扫描应用数据目录…");
                Fusion.Async2.Run(this, delegate
                {
                    List<FolderItem> list = AppDataItems.Detect(true,
                        delegate(string s) { SetStatus(s); },
                        delegate { return _cancelApps; });
                    _apps = list;
                    Ui(delegate
                    {
                        _scanningApps = false;
                        _bar.Visible = false;
                        _bar.Style = ProgressBarStyle.Continuous;
                        FillAppList();
                        SetStatus("全盘扫描完成：共 " + _apps.Count + " 个应用数据目录（可勾选后统计大小 / 迁移 / 删除）");
                    });
                }, null);
                return;
            }

            _apps = AppDataItems.Detect(false, null, null);
            FillAppList();
            if (_apps.Count == 0) SetStatus("没有检测到已知应用数据目录，可点「全盘扫描」列出全部");
            else SetStatus("检测到 " + _apps.Count + " 个已知应用数据目录（可点「全盘扫描」列出全部）");
        }

        private void FillAppList()
        {
            _lvApps.BeginUpdate();
            try
            {
                _lvApps.Items.Clear();
                foreach (FolderItem f in _apps)
                {
                    string lt;
                    f.IsLink = FsCore.IsLink(f.Path, out lt);
                    f.LinkTarget = lt;
                    ListViewItem li = new ListViewItem(f.Name);
                    li.SubItems.Add(f.Path);
                    li.SubItems.Add(f.SizeText);
                    li.SubItems.Add(f.IsLink ? "Junction → " + lt : f.Note);
                    li.Tag = f;
                    _lvApps.Items.Add(li);
                }
            }
            finally { _lvApps.EndUpdate(); }
        }

        private FolderItem SelectedApp()
        {
            if (_lvApps.SelectedItems.Count == 0) return null;
            return _lvApps.SelectedItems[0].Tag as FolderItem;
        }

        private void SizeApps()
        {
            List<FolderItem> work = new List<FolderItem>(_apps);
            SetStatus("正在统计应用数据大小…");
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            Fusion.Async2.Run(this, delegate
            {
                foreach (FolderItem f in work)
                {
                    int files, dirs;
                    f.Size = FsCore.DirSize(f.Path, null, null, out files, out dirs);
                    f.Files = files;
                    Ui(delegate
                    {
                        foreach (ListViewItem li in _lvApps.Items)
                        {
                            if (li.Tag == f) { li.SubItems[2].Text = f.SizeText; break; }
                        }
                    });
                }
            }, delegate
            {
                _bar.Visible = false;
                _bar.Style = ProgressBarStyle.Continuous;
                long sum = 0;
                foreach (FolderItem f in _apps) if (f.Size > 0) sum += f.Size;
                SetStatus("应用数据合计 " + FsCore.Human(sum));
            });
        }

        private void MigrateApps()
        {
            List<FolderItem> picked = new List<FolderItem>();
            foreach (ListViewItem li in _lvApps.Items)
                if (li.Checked)
                {
                    FolderItem f = li.Tag as FolderItem;
                    if (f != null) picked.Add(f);
                }
            if (picked.Count == 0) { SetStatus("请先勾选要迁移的应用数据"); return; }
            foreach (FolderItem f in picked)
            {
                if (f.IsLink) { SetStatus(f.Name + " 已经是 Junction，无需迁移"); return; }
            }

            FolderBrowserDialog d = new FolderBrowserDialog();
            d.Description = "选择应用数据的新存放位置（建议另一个磁盘）";
            string suggest = SuggestTarget();
            if (Directory.Exists(suggest)) d.SelectedPath = suggest;
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string target = d.SelectedPath;

            string names = "";
            foreach (FolderItem f in picked) names += "· " + f.Name + "\r\n";
            string ask = "将把下列应用数据迁移到：\r\n" + target + "\r\n\r\n" + names +
                         "\r\n迁移方式：Junction 兼容层（原路径继续可用）。\r\n" +
                         "请确认相关程序已退出。确定继续吗？";
            if (Fusion.Dlg.Show(this, ask, "迁移应用数据", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;

            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            SetStatus("正在迁移应用数据…");
            string tid = Fusion.OpsTask.Begin("迁移应用数据：" + picked.Count + " 项");
            Fusion.Async2.Run(this, delegate
            {
                int ok = 0;
                string last = "";
                foreach (FolderItem f in picked)
                {
                    MigrateOptions o = new MigrateOptions();
                    o.TargetRoot = target;
                    o.Mode = MigrateMode.JunctionOnly;
                    o.Verify = true;
                    o.DeleteOld = true;
                    o.RestartExplorer = false;
                    MigrateResult r = FolderMover.Migrate(f, o, delegate(string s) { SetStatus(f.Name + "：" + s); }, null);
                    last = r.Message;
                    if (r.Ok) ok++;
                }
                Fusion.OpsTask.End(tid, ok == picked.Count, ok + " / " + picked.Count + " 成功");
                Ui(delegate
                {
                    _bar.Visible = false;
                    _bar.Style = ProgressBarStyle.Continuous;
                    SetStatus("应用数据迁移完成：" + ok + " / " + picked.Count);
                    Fusion.Dlg.Show(this, "完成 " + ok + " / " + picked.Count + " 项。\r\n\r\n" + last,
                        "迁移应用数据", MessageBoxButtons.OK,
                        ok == picked.Count ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    LoadApps(false);
                });
            }, null);
        }

        // 删除勾选的应用数据目录（回收站 / 永久删除）
        private void DeleteApps()
        {
            List<FolderItem> picked = new List<FolderItem>();
            foreach (ListViewItem li in _lvApps.Items)
                if (li.Checked)
                {
                    FolderItem f = li.Tag as FolderItem;
                    if (f != null) picked.Add(f);
                }
            if (picked.Count == 0) { SetStatus("请先勾选要删除的应用数据目录"); return; }

            string names = "";
            long sum = 0;
            foreach (FolderItem f in picked)
            {
                names += "· " + f.Name + "\r\n   " + f.Path + "\r\n";
                if (f.Size > 0) sum += f.Size;
            }
            string ask = "将删除下列应用数据目录（连目录本身一起删）：\r\n\r\n" + names +
                         (sum > 0 ? "\r\n合计约 " + FsCore.Human(sum) + "\r\n" : "") +
                         "\r\n【是】移入回收站（可还原，大目录较慢）" +
                         "\r\n【否】永久删除（不可恢复，速度快）" +
                         "\r\n【取消】先不删除" +
                         "\r\n\r\n删除后该程序的聊天记录 / 登录状态 / 本地设置都会丢失，请先退出对应程序。";
            DialogResult dr = Fusion.Dlg.Show(this, ask, "删除应用数据", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (dr == DialogResult.Cancel) return;
            bool recycle = dr == DialogResult.Yes;
            if (!recycle &&
                Fusion.Dlg.Show(this, "永久删除无法恢复。\r\n\r\n再次确认：立即删除这 " + picked.Count + " 个目录？",
                    "永久删除确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Error) != DialogResult.OK)
                return;

            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            SetStatus("正在删除应用数据…");
            string tid = Fusion.OpsTask.Begin("删除应用数据：" + picked.Count + " 项");
            Fusion.Async2.Run(this, delegate
            {
                int ok = 0;
                List<string> fails = new List<string>();
                foreach (FolderItem f in picked)
                {
                    SetStatus("正在删除 " + f.Name + "…");
                    string err;
                    if (AppDataItems.Delete(f, recycle, out err)) ok++;
                    else fails.Add(f.Name + "：" + err);
                }
                Fusion.OpsTask.End(tid, ok == picked.Count, ok + " / " + picked.Count + " 成功");
                Ui(delegate
                {
                    _bar.Visible = false;
                    _bar.Style = ProgressBarStyle.Continuous;
                    string msg = "已删除 " + ok + " / " + picked.Count + " 个应用数据目录" +
                                 (recycle ? "（可在回收站还原）" : "（已永久删除）");
                    if (fails.Count > 0) msg += "\r\n\r\n失败：" + string.Join("\r\n", fails.ToArray());
                    SetStatus("应用数据删除完成：" + ok + " / " + picked.Count);
                    Fusion.Dlg.Show(this, msg, "删除应用数据", MessageBoxButtons.OK,
                        fails.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                    LoadApps(false);
                });
            }, null);
        }

        // ==================== 第 5 页：其他用户 / Profile ====================

        private void BuildUserPage(Panel host)
        {
            Panel bar = new Panel();
            bar.Dock = DockStyle.Top;
            bar.Height = 48;
            bar.BackColor = Fusion.Pal.Bg;
            host.Controls.Add(bar);

            FlowLayoutPanel flow = new FlowLayoutPanel();
            flow.Dock = DockStyle.Fill;
            flow.FlowDirection = FlowDirection.LeftToRight;
            flow.WrapContents = false;
            flow.BackColor = Fusion.Pal.Bg;
            flow.Padding = new Padding(0, 8, 0, 0);
            bar.Controls.Add(flow);
            FlowAdd(flow, "刷新用户", false, delegate { LoadUsers(); });
            FlowAdd(flow, "统计大小", false, delegate { SizeUsers(); });
            FlowAdd(flow, "打开配置目录", false, delegate
            {
                UserProfileItem u = SelectedUser();
                if (u != null && Directory.Exists(u.ProfilePath)) FsCore.Open(u.ProfilePath);
            });
            FlowAdd(flow, "查看该用户的目录", false, delegate { ShowUserFolders(); });
            FlowAdd(flow, "删除配置目录", false, delegate { DeleteProfileFolder(); });
            FlowAdd(flow, "整份 Profile 迁移…", true, delegate { MigrateProfile(); });

            Panel logCard = NewCard();
            logCard.Dock = DockStyle.Bottom;
            logCard.Height = 152;
            logCard.Padding = new Padding(12, 8, 12, 10);
            host.Controls.Add(logCard);

            Label lt = new Label();
            lt.Text = "操作日志";
            lt.Dock = DockStyle.Top;
            lt.Height = 22;
            lt.Font = FBodyBold;
            lt.ForeColor = Fusion.Pal.Text;
            lt.BackColor = Fusion.Pal.Card;
            logCard.Controls.Add(lt);

            _userLog = new TextBox();
            _userLog.Multiline = true;
            _userLog.ReadOnly = true;
            _userLog.ScrollBars = ScrollBars.Vertical;
            _userLog.BorderStyle = BorderStyle.None;
            _userLog.Dock = DockStyle.Fill;
            _userLog.BackColor = Fusion.Pal.Card;
            _userLog.ForeColor = Fusion.Pal.Text;
            _userLog.Font = new Font("Consolas", 9F);
            logCard.Controls.Add(_userLog);
            _userLog.BringToFront();

            Panel card = NewCard();
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(12, 10, 12, 10);
            host.Controls.Add(card);
            card.BringToFront();

            _lvUsers = NewList(card, false);
            _lvUsers.Columns.Add("账户", 220);
            _lvUsers.Columns.Add("配置目录", 480);
            _lvUsers.Columns.Add("SID", 250);
            _lvUsers.Columns.Add("大小", 96, HorizontalAlignment.Right);
            _lvUsers.Columns.Add("状态", 130);

            Label tip = new Label();
            tip.Dock = DockStyle.Bottom;
            tip.Height = 44;
            tip.Text = "「删除配置目录」用于账号已在「用户管理」里删除后，把残留的 C:\\Users\\<账户> 目录也清掉；\r\n" +
                       "当前登录用户不能删除，该用户仍处于登录状态时请先注销。整份 Profile 迁移需另一管理员账户登录后操作。";
            tip.Font = FSmall;
            tip.ForeColor = Fusion.Pal.Sub;
            tip.BackColor = Fusion.Pal.Card;
            tip.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(tip);

            LoadUsers();
        }

        private void LoadUsers()
        {
            _users = Profiles.All();
            _lvUsers.BeginUpdate();
            try
            {
                _lvUsers.Items.Clear();
                foreach (UserProfileItem u in _users)
                {
                    ListViewItem li = new ListViewItem(u.Account);
                    li.SubItems.Add(u.ProfilePath);
                    li.SubItems.Add(u.Sid);
                    li.SubItems.Add(u.SizeText);
                    li.SubItems.Add(u.Current ? "当前登录用户" : (u.InUse ? "已登录（占用中）" : "未登录"));
                    li.Tag = u;
                    _lvUsers.Items.Add(li);
                }
            }
            finally { _lvUsers.EndUpdate(); }
            UserLog("已列出 " + _users.Count + " 个用户配置" + (FsCore.IsAdmin() ? "" : "（普通权限：无法读取其他用户注册表）"));
        }

        private UserProfileItem SelectedUser()
        {
            if (_lvUsers.SelectedItems.Count == 0) return null;
            return _lvUsers.SelectedItems[0].Tag as UserProfileItem;
        }

        private void SizeUsers()
        {
            List<UserProfileItem> work = new List<UserProfileItem>(_users);
            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            SetStatus("正在统计用户配置大小（可能较慢）…");
            Fusion.Async2.Run(this, delegate
            {
                foreach (UserProfileItem u in work)
                {
                    int f, d;
                    u.Size = FsCore.DirSize(u.ProfilePath, null, null, out f, out d);
                    Ui(delegate
                    {
                        foreach (ListViewItem li in _lvUsers.Items)
                        {
                            if (li.Tag == u) { li.SubItems[3].Text = u.SizeText; break; }
                        }
                        SetStatus(u.Account + "：" + u.SizeText);
                    });
                }
            }, delegate
            {
                _bar.Visible = false;
                _bar.Style = ProgressBarStyle.Continuous;
                SetStatus("用户配置大小统计完成");
            });
        }

        private void UserLog(string text)
        {
            if (_userLog == null) return;
            Ui(delegate
            {
                try
                {
                    _userLog.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + text + "\r\n");
                    _userLog.SelectionStart = _userLog.TextLength;
                    _userLog.ScrollToCaret();
                }
                catch { }
            });
        }

        private void ShowUserFolders()
        {
            UserProfileItem u = SelectedUser();
            if (u == null) { SetStatus("请先选中一个用户"); return; }
            using (UserFoldersForm f = new UserFoldersForm(u, this))
            {
                f.ShowDialog(this);
            }
            ReloadFolders(false);
        }

        private void MigrateProfile()
        {
            UserProfileItem u = SelectedUser();
            if (u == null) { SetStatus("请先选中一个用户"); return; }
            if (u.Current)
            {
                Fusion.Dlg.Show(this, "不能迁移当前正在登录用户的整份配置。\r\n\r\n" +
                    "请新建一个管理员账户（设置 → 账户 → 其他用户 → 添加账户 → 管理员），\r\n" +
                    "登录该账户后再迁移目标用户。", "目录管家", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (u.InUse)
            {
                Fusion.Dlg.Show(this, "该用户仍处于登录状态，配置单元 NTUSER.DAT 被占用。\r\n请先注销该用户再操作。",
                    "目录管家", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            FolderBrowserDialog d = new FolderBrowserDialog();
            d.Description = "选择整份用户配置的新位置（建议另一个磁盘，例如 D:\\Users）";
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string target = d.SelectedPath;

            string ask1 = "即将迁移整份用户配置：\r\n\r\n" + u.Account + "\r\n" + u.ProfilePath +
                          "\r\n\r\n迁移到：" + target + "\r\n\r\n" +
                          "操作会：1) 用 robocopy 复制全部文件（保留权限）；2) 修改注册表 ProfileImagePath；\r\n" +
                          "3) 原配置目录保留不删，便于回退。\r\n\r\n这是一项高风险操作，确定继续吗？";
            if (Fusion.Dlg.Show(this, ask1, "整份 Profile 迁移（第 1 次确认）",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;

            string ask2 = "再次确认：修改 ProfileImagePath 后，该用户下次登录会使用新位置。\r\n\r\n" +
                          "如果新位置权限或数据不完整，该用户可能无法正常登录。\r\n" +
                          "建议：迁移后先用该用户登录验证，确认无误再删除原目录。\r\n\r\n" +
                          "确认已经备份并且理解了风险？";
            if (Fusion.Dlg.Show(this, ask2, "整份 Profile 迁移（第 2 次确认）",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Error) != DialogResult.OK) return;

            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            SetStatus("正在迁移整份用户配置…");
            UserLog("开始迁移 " + u.Account + " → " + target);
            string tid = Fusion.OpsTask.Begin("迁移整份用户配置：" + u.Account);
            Fusion.Async2.Run(this, delegate
            {
                string err;
                bool ok = Profiles.MoveProfile(u, target, delegate(string s) { UserLog(s); },
                    delegate { return false; }, out err);
                Fusion.OpsTask.End(tid, ok, ok ? "完成" : err);
                Ui(delegate
                {
                    _bar.Visible = false;
                    _bar.Style = ProgressBarStyle.Continuous;
                    if (ok)
                    {
                        UserLog("迁移完成，重启后生效");
                        SetStatus("整份配置迁移完成");
                    }
                    else
                    {
                        UserLog("迁移失败：" + err);
                        SetStatus("迁移失败：" + err);
                        Fusion.Dlg.Show(this, err, "迁移失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    LoadUsers();
                });
            }, null);
        }

        // 删除选中用户的配置目录（账号已删除后的残留清理）
        private void DeleteProfileFolder()
        {
            UserProfileItem u = SelectedUser();
            if (u == null) { SetStatus("请先选中一个用户"); return; }
            if (u.Current)
            {
                Fusion.Dlg.Show(this, "不能删除当前正在登录用户的配置目录。\r\n\r\n" +
                    "请用另一个管理员账户登录后再删除。", "目录管家", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (u.InUse)
            {
                Fusion.Dlg.Show(this, "该用户仍处于登录状态（NTUSER.DAT 被占用）。\r\n\r\n" +
                    "请先在「用户管理」里删除该账户并注销 / 重启，再回来删除配置目录。",
                    "目录管家", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!FsCore.IsAdmin())
            {
                Fusion.Dlg.Show(this, "删除用户配置目录需要管理员权限。\r\n请右键程序选择「以管理员身份运行」。",
                    "目录管家", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!Directory.Exists(u.ProfilePath)) { SetStatus("配置目录已不存在：" + u.ProfilePath); return; }

            bool orphan = !Profiles.AccountExists(u.Sid);
            string ask = "将删除该用户的整份配置目录：\r\n\r\n" + u.Account + "\r\n" + u.ProfilePath +
                         (u.Size > 0 ? "\r\n（已统计 " + u.SizeText + "）" : "") +
                         (orphan ? "\r\n\r\n该账户在系统里已不存在（只剩配置残留），可一并清理注册表 ProfileList 项。" : "") +
                         "\r\n\r\n【是】移入回收站（可还原，大目录较慢）" +
                         "\r\n【否】永久删除（不可恢复，速度快）" +
                         "\r\n【取消】先不删除" +
                         "\r\n\r\n桌面 / 文档 / 下载 / 微信聊天记录等都在这个目录里，删除后无法找回。";
            DialogResult dr = Fusion.Dlg.Show(this, ask, "删除用户配置目录", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (dr == DialogResult.Cancel) return;
            bool recycle = dr == DialogResult.Yes;
            if (!recycle &&
                Fusion.Dlg.Show(this, "永久删除无法恢复。\r\n\r\n再次确认：立即删除 " + u.Account + " 的配置目录？",
                    "永久删除确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Error) != DialogResult.OK)
                return;

            _bar.Style = ProgressBarStyle.Marquee;
            _bar.MarqueeAnimationSpeed = 26;
            _bar.Visible = true;
            SetStatus("正在删除用户配置目录…");
            UserLog("开始删除 " + u.Account + " 的配置目录：" + u.ProfilePath);
            string tid = Fusion.OpsTask.Begin("删除用户配置目录：" + u.Account);
            Fusion.Async2.Run(this, delegate
            {
                string err;
                bool ok = Profiles.DeleteProfile(u, recycle, delegate(string s) { UserLog(s); }, out err);
                Fusion.OpsTask.End(tid, ok, ok ? "已删除" : err);
                Ui(delegate
                {
                    _bar.Visible = false;
                    _bar.Style = ProgressBarStyle.Continuous;
                    if (!ok)
                    {
                        UserLog("删除失败：" + err);
                        SetStatus("删除失败：" + err);
                        Fusion.Dlg.Show(this, err, "删除失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    UserLog("配置目录已删除");
                    SetStatus("配置目录已删除：" + u.ProfilePath);
                    if (orphan)
                    {
                        if (Fusion.Dlg.Show(this, "配置目录已删除。\r\n\r\n该账户在系统里已不存在，" +
                                "是否同时清理注册表残留（HKLM\\...\\ProfileList\\" + u.Sid + "）？",
                                "清理注册表残留", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                        {
                            string rerr;
                            if (Profiles.RemoveProfileListEntry(u.Sid, out rerr))
                                UserLog("已清理注册表残留：" + u.Sid);
                            else
                            {
                                UserLog("清理注册表残留失败：" + rerr);
                                Fusion.Dlg.Show(this, "清理注册表残留失败：\r\n" + rerr, "目录管家",
                                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        }
                    }
                    LoadUsers();
                });
            }, null);
        }
    }

    // ── 其他用户的用户目录（只读枚举 + Junction 迁移） ──
    internal class UserFoldersForm : Fusion.OpsForm
    {
        private UserProfileItem _user;
        private ListView _lv;
        private List<FolderItem> _items = new List<FolderItem>();
        private Label _tip;

        public UserFoldersForm(UserProfileItem u, IWin32Window owner)
            : base("用户目录 · " + u.Account,
                   "读取 " + u.ProfilePath + " 下的已知目录（临时加载 NTUSER.DAT，只读）；迁移固定使用 Junction 兼容层",
                   new Size(960, 560))
        {
            _user = u;

            Panel wrap = new Panel();
            wrap.Dock = DockStyle.Fill;
            wrap.Padding = new Padding(18, 8, 18, 0);
            wrap.BackColor = Fusion.Pal.Bg;

            _tip = new Label();
            _tip.Dock = DockStyle.Top;
            _tip.Height = 26;
            _tip.Font = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
            _tip.ForeColor = Fusion.Pal.Sub;
            _tip.BackColor = Fusion.Pal.Bg;
            _tip.Text = FsCore.IsAdmin() ? "正在读取…" : "需要管理员权限才能读取其他用户的注册表配置";
            wrap.Controls.Add(_tip);

            Panel card = MakeCard(new Padding(1));
            card.Dock = DockStyle.Fill;

            _lv = MakeList();
            _lv.CheckBoxes = true;
            _lv.Columns.Add("目录", 140);
            _lv.Columns.Add("当前位置", 420);
            _lv.Columns.Add("大小", 90, HorizontalAlignment.Right);
            _lv.Columns.Add("状态", 240);
            card.Controls.Add(_lv);
            wrap.Controls.Add(card);
            card.BringToFront();

            Panel foot = new Panel();
            foot.Dock = DockStyle.Bottom;
            foot.Height = 58;
            foot.BackColor = Fusion.Pal.Bg;

            Fusion.GButton bSize = MakeBtn("统计大小", false);
            bSize.SetBounds(18, 13, 96, 32);
            bSize.Click += delegate { SizeAll(); };

            Fusion.GButton bOpen = MakeBtn("打开目录", false);
            bOpen.SetBounds(122, 13, 96, 32);
            bOpen.Click += delegate
            {
                FolderItem f = Selected();
                if (f != null && Directory.Exists(f.Path)) FsCore.Open(f.Path);
            };

            Fusion.GButton bGo = MakeBtn("迁移所选（Junction）", true);
            bGo.Width = 168;
            bGo.SetBounds(226, 13, 168, 32);
            bGo.Click += delegate { Migrate(); };

            Fusion.GButton bClose = MakeBtn("关闭", false);
            bClose.SetBounds(ClientSize.Width - 110, 13, 92, 32);
            bClose.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            bClose.Click += delegate { Close(); };

            foot.Controls.Add(bSize);
            foot.Controls.Add(bOpen);
            foot.Controls.Add(bGo);
            foot.Controls.Add(bClose);

            Controls.Add(wrap);
            Controls.Add(foot);
            CancelButton = bClose;

            Shown += delegate { LoadItems(); };
        }

        private void LoadItems()
        {
            string err;
            _items = ShellFolders.ForProfile(_user.ProfilePath, "_OpsMasterTmp", out err);
            _lv.BeginUpdate();
            try
            {
                _lv.Items.Clear();
                foreach (FolderItem f in _items)
                {
                    string lt;
                    f.IsLink = FsCore.IsLink(f.Path, out lt);
                    f.LinkTarget = lt;
                    f.Exists = Directory.Exists(f.Path);
                    ListViewItem li = new ListViewItem(f.Name);
                    li.SubItems.Add(f.Path);
                    li.SubItems.Add(f.SizeText);
                    li.SubItems.Add(f.IsLink ? "Junction → " + lt : (f.Exists ? "本地目录" : "不存在"));
                    li.Tag = f;
                    li.Checked = false;
                    _lv.Items.Add(li);
                }
            }
            finally { _lv.EndUpdate(); }
            if (_items.Count == 0)
                _tip.Text = string.IsNullOrEmpty(err) ? "没有读到该用户的已知目录" : err;
            else
                _tip.Text = "共 " + _items.Count + " 个已知目录（迁移后原路径自动变为 Junction）";
        }

        private FolderItem Selected()
        {
            if (_lv.SelectedItems.Count == 0) return null;
            return _lv.SelectedItems[0].Tag as FolderItem;
        }

        private void SizeAll()
        {
            List<FolderItem> work = new List<FolderItem>(_items);
            _tip.Text = "正在统计大小…";
            Fusion.Async2.Run(this, delegate
            {
                foreach (FolderItem f in work)
                {
                    int files, dirs;
                    f.Size = FsCore.DirSize(f.Path, null, null, out files, out dirs);
                    f.Files = files;
                    BeginInvoke((MethodInvoker)delegate
                    {
                        foreach (ListViewItem li in _lv.Items)
                        {
                            if (li.Tag == f) { li.SubItems[2].Text = f.SizeText; break; }
                        }
                    });
                }
                BeginInvoke((MethodInvoker)delegate { _tip.Text = "大小统计完成"; });
            }, null);
        }

        private void Migrate()
        {
            List<FolderItem> picked = new List<FolderItem>();
            foreach (ListViewItem li in _lv.Items)
                if (li.Checked)
                {
                    FolderItem f = li.Tag as FolderItem;
                    if (f != null) picked.Add(f);
                }
            if (picked.Count == 0)
            {
                Fusion.Dlg.Show(this, "请先勾选要迁移的目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            FolderBrowserDialog d = new FolderBrowserDialog();
            d.Description = "选择 " + _user.Account + " 的目录新位置";
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string target = d.SelectedPath;

            string ask = "将把 " + picked.Count + " 个目录迁移到：\r\n" + target +
                         "\r\n\r\n方式：Junction 兼容层（不动该用户的注册表）。\r\n" +
                         "请确认该用户已注销，否则文件被占用会失败。\r\n\r\n确定继续吗？";
            if (Fusion.Dlg.Show(this, ask, "迁移其他用户目录", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
                return;

            int ok = 0;
            string last = "";
            foreach (FolderItem f in picked)
            {
                MigrateOptions o = new MigrateOptions();
                o.TargetRoot = target;
                o.Mode = MigrateMode.JunctionOnly;
                o.Verify = true;
                o.DeleteOld = true;
                o.RestartExplorer = false;
                MigrateResult r = FolderMover.Migrate(f, o, null, null);
                last = r.Message;
                if (r.Ok) ok++;
            }
            Fusion.Dlg.Show(this, "完成 " + ok + " / " + picked.Count + " 项。\r\n\r\n" + last,
                "迁移结果", MessageBoxButtons.OK,
                ok == picked.Count ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            LoadItems();
        }
    }
}
