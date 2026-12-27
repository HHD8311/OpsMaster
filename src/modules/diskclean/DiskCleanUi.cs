// ============================================================
//  磁盘清理（DiskCleaner）—— 界面
//  顶部磁盘总览 / 等级工具条 / 自绘卡片列表（可展开解释）/
//  底部选择汇总 + 开始清理 + 实时日志 + 进度；后台 Task 执行。
//  配色全部取自 Fusion.Pal，深浅主题切换由外壳重建界面。
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DiskCleaner
{
    public class MainForm : Form
    {
        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FTitle = Fusion.Pal.FontUI(15F, FontStyle.Bold);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
        private static readonly Font FCard = Fusion.Pal.FontUI(9.5F, FontStyle.Bold);
        private static readonly Font FPath = Fusion.Pal.FontUI(8.5F, FontStyle.Regular);
        private static readonly Font FLog = new Font("Consolas", 9F, FontStyle.Regular);

        private TableLayoutPanel _root;
        private FlowLayoutPanel _disks;
        private Panel _toolbar;
        private Panel _listHost;
        private TextBox _log;
        private ProgressBar _prog;
        private Label _selInfo;
        private Button _btnScan, _btnSafe, _btnWarn, _btnAll, _btnSelectAll, _btnClear;
        private Button _btnDism, _btnCleanmgr, _btnStart, _btnCancel;

        private readonly List<CleanCard> _cards = new List<CleanCard>();
        private List<CleanItem> _items = new List<CleanItem>();
        private bool _scanning;
        private bool _running;
        private volatile bool _cancel;
        private bool _suppressDanger;
        private bool _disposed;

        public MainForm()
        {
            InitUi();
            Load += delegate(object s, EventArgs e) { DoScan(); };
        }

        // ==================== 骨架 ====================

        private void InitUi()
        {
            Text = "磁盘清理";
            BackColor = Fusion.Pal.Bg;
            Font = FBody;
            AutoScaleMode = AutoScaleMode.None;

            _root = new TableLayoutPanel();
            _root.Dock = DockStyle.Fill;
            _root.ColumnCount = 1;
            _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _root.RowCount = 5;
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58F));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96F));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
            _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 214F));
            Controls.Add(_root);

            BuildHeader();
            BuildDisks();
            BuildToolbar();
            BuildListHost();
            BuildBottom();
        }

        private void BuildHeader()
        {
            Panel header = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg };
            _root.Controls.Add(header, 0, 0);

            Label title = new Label
            {
                Text = "磁盘清理",
                AutoSize = true,
                Font = FTitle,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                Location = new Point(18, 8)
            };
            header.Controls.Add(title);

            Label sub = new Label
            {
                Text = "DiskCleaner   ·   安全清理临时文件与缓存 / 高风险项单独确认 / 释放空间权威统计",
                AutoSize = true,
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(20, 36)
            };
            header.Controls.Add(sub);

            Label admin = new Label
            {
                Text = Fusion.Sys.IsAdmin ? "管理员权限" : "普通权限（部分系统项会跳过）",
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = FSmall,
                ForeColor = Fusion.Sys.IsAdmin ? Fusion.Pal.Ok : Fusion.Pal.Warn,
                BackColor = Color.Transparent,
                Size = new Size(210, 20),
                Location = new Point(header.Width - 230, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            header.Controls.Add(admin);
        }

        private void BuildDisks()
        {
            Panel card = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Card, Margin = new Padding(12, 0, 12, 6) };
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line))
                {
                    Rectangle r = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
                    e.Graphics.DrawRectangle(p, r);
                }
            };
            _root.Controls.Add(card, 0, 1);

            _disks = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Fusion.Pal.Card,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(10, 8, 10, 8),
                AutoScroll = true
            };
            card.Controls.Add(_disks);
            RefreshDisks();
        }

        private void BuildToolbar()
        {
            _toolbar = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Margin = new Padding(12, 0, 12, 0) };
            _root.Controls.Add(_toolbar, 0, 2);

            int x = 0;
            _btnScan = MkBtn("重新扫描", true, 96);
            _btnScan.Location = new Point(x, 8);
            _btnScan.Click += delegate { DoScan(); };
            x += 104;

            _btnSafe = MkBtn("仅安全项（推荐）", false, 132);
            _btnSafe.Location = new Point(x, 8);
            _btnSafe.Click += delegate { ApplyLevel(CleanLevel.Safe); };
            x += 140;

            _btnWarn = MkBtn("安全 + 谨慎", false, 116);
            _btnWarn.Location = new Point(x, 8);
            _btnWarn.Click += delegate { ApplyLevel(CleanLevel.Warn); };
            x += 124;

            _btnAll = MkBtn("全部（含高风险）", false, 132);
            _btnAll.Location = new Point(x, 8);
            _btnAll.Click += delegate { ApplyLevel(CleanLevel.Danger); };
            x += 140;

            _btnSelectAll = MkBtn("全选", false, 64);
            _btnSelectAll.Location = new Point(x, 8);
            _btnSelectAll.Click += delegate { SelectAll(); };
            x += 72;

            _btnClear = MkBtn("清空", false, 64);
            _btnClear.Location = new Point(x, 8);
            _btnClear.Click += delegate { SetAllChecked(false); };
            x += 72;

            _btnDism = MkBtn("系统组件清理(DISM)", false, 158);
            _btnDism.Location = new Point(x, 8);
            _btnDism.Click += delegate { RunDismOnly(); };
            x += 166;

            _btnCleanmgr = MkBtn("cleanmgr 系统清理", false, 142);
            _btnCleanmgr.Location = new Point(x, 8);
            _btnCleanmgr.Click += delegate { OpenCleanmgr(); };

            foreach (Control c in _toolbar.Controls) c.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        }

        private void BuildListHost()
        {
            _listHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Fusion.Pal.Bg,
                AutoScroll = true,
                Margin = new Padding(12, 0, 12, 0)
            };
            _root.Controls.Add(_listHost, 0, 3);
            _listHost.Resize += delegate { RelayoutCards(); };

            Label hint = new Label
            {
                Text = "点击卡片可展开详细说明；高风险项勾选时会二次确认。",
                AutoSize = true,
                ForeColor = Fusion.Pal.Sub,
                Font = FSmall,
                BackColor = Color.Transparent,
                Location = new Point(14, 8)
            };
            _listHost.Controls.Add(hint);
        }

        private void BuildBottom()
        {
            Panel bottom = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Card, Margin = new Padding(12, 6, 12, 10) };
            bottom.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line))
                    e.Graphics.DrawRectangle(p, 0, 0, bottom.Width - 1, bottom.Height - 1);
            };
            _root.Controls.Add(bottom, 0, 4);

            Panel action = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Fusion.Pal.Card };
            bottom.Controls.Add(action);

            _selInfo = new Label
            {
                Text = "已选 0 项 · 约 0 B",
                AutoSize = false,
                Width = 250,
                Height = 20,
                Location = new Point(12, 14),
                ForeColor = Fusion.Pal.Text,
                Font = FBody,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleLeft
            };
            action.Controls.Add(_selInfo);

            _btnStart = MkBtn("开始清理", true, 104);
            _btnStart.Location = new Point(268, 8);
            _btnStart.Enabled = false;
            _btnStart.Click += delegate { StartClean(false); };
            action.Controls.Add(_btnStart);

            _btnCancel = MkBtn("取消", false, 84);
            _btnCancel.Location = new Point(380, 8);
            _btnCancel.Enabled = false;
            _btnCancel.Click += delegate
            {
                _cancel = true;
                AppendLog("已请求取消：当前项目结束后停止后续清理。");
            };
            action.Controls.Add(_btnCancel);

            _prog = new ProgressBar
            {
                Location = new Point(478, 12),
                Size = new Size(220, 18),
                Style = ProgressBarStyle.Continuous,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Visible = false
            };
            action.Controls.Add(_prog);

            Label progHint = new Label
            {
                Text = "后台执行，可切换其他模块；日志实时输出。",
                AutoSize = true,
                ForeColor = Fusion.Pal.Sub,
                Font = FSmall,
                BackColor = Color.Transparent,
                Location = new Point(706, 15)
            };
            action.Controls.Add(progHint);

            Panel logHost = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Card, Padding = new Padding(8, 2, 8, 6) };
            bottom.Controls.Add(logHost);
            logHost.BringToFront();

            _log = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Fusion.Pal.CardAlt,
                ForeColor = Fusion.Pal.Text,
                BorderStyle = BorderStyle.None,
                Font = FLog,
                Text = "等待扫描……"
            };
            logHost.Controls.Add(_log);
        }

        private Button MkBtn(string text, bool primary, int w)
        {
            Button b = new Button
            {
                Text = text,
                Width = w,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                Font = FBody,
                BackColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Card,
                ForeColor = primary ? Color.White : Fusion.Pal.Text,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false
            };
            b.FlatAppearance.BorderColor = primary ? Fusion.Pal.PrimaryDeep : Fusion.Pal.Line;
            b.FlatAppearance.BorderSize = 1;
            return b;
        }

        // ==================== 磁盘总览 ====================

        private void RefreshDisks()
        {
            if (_disks == null) return;
            _disks.Controls.Clear();
            try
            {
                DriveInfo[] drives = DriveInfo.GetDrives();
                foreach (DriveInfo d in drives)
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        DiskBar db = new DiskBar(d);
                        _disks.Controls.Add(db);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private class DiskBar : Control
        {
            private readonly DriveInfo _d;

            public DiskBar(DriveInfo d)
            {
                _d = d;
                Size = new Size(246, 74);
                BackColor = Fusion.Pal.Card;
                DoubleBuffered = true;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath gp = Fusion.Gfx.Round(r, 8))
                {
                    using (SolidBrush b = new SolidBrush(Fusion.Pal.Card))
                        g.FillPath(b, gp);
                    using (Pen p = new Pen(Fusion.Pal.Line))
                        g.DrawPath(p, gp);
                }

                long total = _d.TotalSize;
                long free = _d.AvailableFreeSpace;
                double usedPct = total > 0 ? (double)(total - free) / total : 0;
                Color barColor = usedPct >= 0.9 ? Fusion.Pal.Danger : (usedPct >= 0.8 ? Fusion.Pal.Warn : Fusion.Pal.Ok);

                string vol = "";
                try { vol = _d.VolumeLabel; } catch { }
                string head = _d.Name.TrimEnd('\\') + (string.IsNullOrEmpty(vol) ? "" : "  " + vol);
                TextRenderer.DrawText(g, head, FCard, new Rectangle(12, 8, Width - 24, 18),
                    Fusion.Pal.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

                string line = "剩余 " + DiskCleanRunner.Human(free) + " / 共 " + DiskCleanRunner.Human(total) +
                              "（" + (total > 0 ? (usedPct * 100).ToString("0.0") : "0") + "% 已用）";
                TextRenderer.DrawText(g, line, FSmall, new Rectangle(12, 28, Width - 24, 16),
                    Fusion.Pal.Sub, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

                Rectangle track = new Rectangle(12, 50, Width - 24, 10);
                using (GraphicsPath tp = Fusion.Gfx.Round(track, 5))
                using (SolidBrush tb = new SolidBrush(Fusion.Pal.LineSoft))
                    g.FillPath(tb, tp);
                int fillW = (int)Math.Max(4, Math.Round((track.Width - 2) * usedPct));
                Rectangle fill = new Rectangle(track.X + 1, track.Y + 1, fillW, track.Height - 2);
                using (GraphicsPath fp = Fusion.Gfx.Round(fill, 4))
                using (SolidBrush fb = new SolidBrush(barColor))
                    g.FillPath(fb, fp);
            }
        }

        // ==================== 扫描与卡片 ====================

        private void DoScan()
        {
            if (_scanning) return;
            _scanning = true;
            _btnScan.Enabled = false;
            _listHost.Controls.Clear();
            _cards.Clear();
            Label wait = new Label
            {
                Text = "正在扫描可清理项目（目录较多时可能需要数秒）……",
                AutoSize = true,
                ForeColor = Fusion.Pal.Sub,
                Font = FBody,
                BackColor = Color.Transparent,
                Location = new Point(16, 18)
            };
            _listHost.Controls.Add(wait);
            _prog.Visible = true;
            _prog.Style = ProgressBarStyle.Marquee;
            _prog.MarqueeAnimationSpeed = 24;
            AppendLog("=== 开始扫描 ===");

            Task.Factory.StartNew(delegate
            {
                List<CleanItem> items = null;
                string err = null;
                try { items = DiskCleanScanner.Scan(); }
                catch (Exception ex) { err = ex.Message; }
                Ui(delegate
                {
                    _scanning = false;
                    _btnScan.Enabled = true;
                    _prog.Visible = false;
                    if (err != null)
                    {
                        _listHost.Controls.Clear();
                        Label e = new Label
                        {
                            Text = "扫描失败：" + err,
                            AutoSize = true,
                            ForeColor = Fusion.Pal.Danger,
                            Location = new Point(16, 18)
                        };
                        _listHost.Controls.Add(e);
                        AppendLog("扫描失败：" + err);
                        return;
                    }
                    BuildCards(items);
                    AppendLog("扫描完成，共 " + items.Count + " 项；安全项已默认勾选。");
                });
            });
        }

        private void BuildCards(List<CleanItem> items)
        {
            _items = items;
            _cards.Clear();
            _listHost.Controls.Clear();
            int idx = 0;
            foreach (CleanItem it in items)
            {
                CleanCard card = new CleanCard(it, idx);
                card.CheckedChanged += delegate(object s2, EventArgs e2) { OnCardCheck(card); };
                card.CardLayoutChanged += delegate { RelayoutCards(); };
                _listHost.Controls.Add(card);
                _cards.Add(card);
                idx++;
            }
            RelayoutCards();
            UpdateSelection();
        }

        private void RelayoutCards()
        {
            if (_listHost == null) return;
            int w = _listHost.ClientSize.Width - 24;
            if (w < 200) w = 200;
            int y = 10;
            foreach (CleanCard c in _cards)
            {
                c.Location = new Point(12, y);
                c.FitWidth(w);
                y += c.Height + 8;
            }
            _listHost.AutoScrollMinSize = new Size(0, y + 10);
        }

        private void OnCardCheck(CleanCard card)
        {
            if (!_suppressDanger && card.Chk.Checked && card.Item.Level == CleanLevel.Danger)
            {
                string text = "你勾选了高风险项「" + card.Item.Name + "」。\r\n\r\n" +
                              "该项删除/关闭后可能无法恢复：\r\n" + card.Item.Explain +
                              "\r\n\r\n确认要勾选此项吗？";
                DialogResult r = Fusion.Dlg.Show(this, text, "高风险操作确认",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes)
                {
                    _suppressDanger = true;
                    card.Chk.Checked = false;
                    _suppressDanger = false;
                }
            }
            UpdateSelection();
        }

        private void ApplyLevel(CleanLevel max)
        {
            if (_cards.Count == 0) { Fusion.Dlg.Show(this, "请先点击「重新扫描」。", "提示"); return; }
            bool allowDanger = max == CleanLevel.Danger;
            if (allowDanger && !ConfirmDanger("一键选择全部项目",
                "「全部（含高风险）」会勾选 Windows.old、卷影副本、休眠文件等不可恢复项目。\r\n这些操作删除后无法还原，确认要全部勾选吗？"))
            {
                // 用户拒绝高风险：退回到 安全 + 谨慎
                SetLevelChecks(CleanLevel.Warn);
                return;
            }
            SetLevelChecks(max);
        }

        private void SelectAll()
        {
            if (_cards.Count == 0) return;
            if (!ConfirmDanger("全选", "「全选」包含全部高风险项（Windows.old、卷影副本、休眠文件），删除后不可恢复。\r\n确认全选吗？"))
            {
                SetLevelChecks(CleanLevel.Warn);
                return;
            }
            SetAllChecked(true);
        }

        private void SetLevelChecks(CleanLevel max)
        {
            _suppressDanger = true;
            foreach (CleanCard c in _cards)
            {
                c.Chk.Checked = (c.Item.Level <= max);
            }
            _suppressDanger = false;
            UpdateSelection();
        }

        private void SetAllChecked(bool v)
        {
            _suppressDanger = true;
            foreach (CleanCard c in _cards) c.Chk.Checked = v;
            _suppressDanger = false;
            UpdateSelection();
        }

        private bool ConfirmDanger(string title, string text)
        {
            DialogResult r = Fusion.Dlg.Show(this, text, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            return r == DialogResult.Yes;
        }

        private void UpdateSelection()
        {
            int n = 0;
            long sum = 0;
            bool adminWarn = false;
            foreach (CleanCard c in _cards)
            {
                if (!c.Chk.Checked) continue;
                n++;
                sum += c.Item.Size;
                if (c.Item.NeedAdmin && !Fusion.Sys.IsAdmin) adminWarn = true;
            }
            string extra = adminWarn ? "　（含需管理员项，非提权将部分跳过）" : "";
            _selInfo.Text = "已选 " + n + " 项 · 约 " + DiskCleanRunner.Human(sum) + extra;
            _btnStart.Enabled = n > 0 && !_running;
        }

        // ==================== 执行清理 ====================

        private void StartClean(bool dismOnly)
        {
            if (_running) return;
            List<string> ids = new List<string>();
            List<CleanItem> picked = new List<CleanItem>();
            long sum = 0;
            foreach (CleanCard c in _cards)
            {
                if (c.Chk.Checked)
                {
                    ids.Add(c.Item.Id);
                    picked.Add(c.Item);
                    sum += c.Item.Size;
                }
            }
            if (ids.Count == 0 && !dismOnly)
            {
                Fusion.Dlg.Show(this, "请先勾选要清理的项目。", "提示");
                return;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append("即将清理以下 ").Append(ids.Count).Append(" 项（约 ")
              .Append(DiskCleanRunner.Human(sum)).Append("）：\r\n\r\n");
            bool hasDanger = false;
            bool hasAdmin = false;
            foreach (CleanItem it in picked)
            {
                sb.Append("· [").Append(LevelText(it.Level)).Append("] ").Append(it.Name).Append("\r\n");
                if (it.Level == CleanLevel.Danger) hasDanger = true;
                if (it.NeedAdmin && !Fusion.Sys.IsAdmin) hasAdmin = true;
            }
            if (dismOnly)
                sb.Append("· [谨慎] 组件存储清理（DISM，耗时可能很长）\r\n");
            sb.Append("\r\n被占用的文件会自动跳过；清理期间请勿关闭程序。");
            if (hasDanger) sb.Append("\r\n其中包含高风险项，删除后不可恢复！");
            if (hasAdmin) sb.Append("\r\n当前不是管理员，需管理员的项目可能失败或部分跳过。");

            DialogResult dr = Fusion.Dlg.Show(this, sb.ToString(), "确认清理",
                MessageBoxButtons.YesNo, hasDanger ? MessageBoxIcon.Warning : MessageBoxIcon.Question);
            if (dr != DialogResult.Yes) return;

            RunRunner(ids, dismOnly);
        }

        private void RunDismOnly()
        {
            if (_running) return;
            DialogResult dr = Fusion.Dlg.Show(this,
                "将执行 DISM 组件存储清理（StartComponentCleanup）。\r\n\r\n" +
                "该操作可能需要数分钟到数十分钟，期间界面日志会实时输出；\r\n" +
                "清理后已安装的更新将无法卸载。需要管理员权限。\r\n\r\n确认执行吗？",
                "系统组件清理", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (dr != DialogResult.Yes) return;
            RunRunner(new List<string>(), true);
        }

        private void RunRunner(List<string> ids, bool runDism)
        {
            _running = true;
            _cancel = false;
            SetRunningUi(true);
            AppendLog("=== " + DateTime.Now.ToString("HH:mm:ss") + " 开始清理（" + ids.Count + " 项" +
                      (runDism ? "，含 DISM" : "") + "）===");

            Task.Factory.StartNew(delegate
            {
                CleanResult result = null;
                string err = null;
                try
                {
                    result = DiskCleanRunner.Run(ids, runDism,
                        delegate(string id, string msg)
                        {
                            string tag = id == "__summary" ? "" : "[" + IdName(id) + "] ";
                            Ui(delegate { AppendLog(tag + msg); });
                        },
                        delegate { return _cancel; });
                }
                catch (Exception ex) { err = ex.Message; }

                Ui(delegate
                {
                    _running = false;
                    SetRunningUi(false);
                    RefreshDisks();
                    if (err != null)
                    {
                        AppendLog("清理异常：" + err);
                        Fusion.Dlg.Show(this, "清理过程中出现异常：" + err, "磁盘清理",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        WriteAudit(false, 0, 0, 1, "异常：" + err);
                        return;
                    }
                    AppendLog("=== 完成：释放 " + DiskCleanRunner.Human(result.FreedBytes) +
                              "，删除文件 " + result.DeletedFiles + "，失败/跳过 " + result.Failed + " ===");
                    WriteAudit(result.Failed == 0, result.FreedBytes, result.DeletedFiles, result.Failed,
                        "释放 " + DiskCleanRunner.Human(result.FreedBytes) + "；删除文件 " +
                        result.DeletedFiles + "；失败/跳过 " + result.Failed);
                    string msg = "清理完成。\r\n\r\n" +
                                 "实际释放空间：" + DiskCleanRunner.Human(result.FreedBytes) + "\r\n" +
                                 "删除文件：" + result.DeletedFiles.ToString("N0") + " 个\r\n" +
                                 "失败/跳过：" + result.Failed + " 项（多为被占用或无权限）\r\n\r\n" +
                                 "磁盘容量条已刷新，详细过程见下方日志与 logs\\操作审计.log。";
                    Fusion.Dlg.Show(this, msg, "清理结果", MessageBoxButtons.OK,
                        result.Failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                });
            });
        }

        private void WriteAudit(bool ok, long freed, int files, int failed, string detail)
        {
            try
            {
                Fusion.OpsAudit.Write("磁盘清理", "清理", Environment.MachineName, ok,
                    detail + "；释放=" + DiskCleanRunner.Human(freed));
            }
            catch { }
        }

        private void SetRunningUi(bool running)
        {
            _btnStart.Enabled = !running && CountChecked() > 0;
            _btnCancel.Enabled = running;
            _btnScan.Enabled = !running;
            _btnDism.Enabled = !running;
            _prog.Visible = running;
            if (running)
            {
                _prog.Style = ProgressBarStyle.Marquee;
                _prog.MarqueeAnimationSpeed = 24;
            }
            else
            {
                _prog.Style = ProgressBarStyle.Continuous;
                _prog.Value = 0;
            }
            foreach (CleanCard c in _cards) c.Chk.Enabled = !running;
        }

        private int CountChecked()
        {
            int n = 0;
            foreach (CleanCard c in _cards) if (c.Chk.Checked) n++;
            return n;
        }

        private void OpenCleanmgr()
        {
            try
            {
                Process.Start("cleanmgr.exe");
            }
            catch (Exception ex)
            {
                Fusion.Dlg.Show(this, "无法打开系统磁盘清理：" + ex.Message, "提示");
            }
        }

        private static string IdName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "系统";
            foreach (CleanItem it in AllKnownNames)
                if (it.Id == id) return it.Name;
            return id;
        }

        private static readonly CleanItem[] AllKnownNames = BuildNameMap();

        private static CleanItem[] BuildNameMap()
        {
            // 仅用于日志中的 id→中文名回显（扫描尚未完成时也可显示）
            return new CleanItem[]
            {
                new CleanItem { Id = DiskCleanScanner.IdTempUser, Name = "用户临时文件" },
                new CleanItem { Id = DiskCleanScanner.IdTempWindows, Name = "Windows 临时文件" },
                new CleanItem { Id = DiskCleanScanner.IdThumbnails, Name = "缩略图与图标缓存" },
                new CleanItem { Id = DiskCleanScanner.IdDxcache, Name = "DirectX 着色器缓存" },
                new CleanItem { Id = DiskCleanScanner.IdWer, Name = "Windows 错误报告" },
                new CleanItem { Id = DiskCleanScanner.IdDelivery, Name = "传递优化缓存" },
                new CleanItem { Id = DiskCleanScanner.IdBrowserCache, Name = "浏览器缓存" },
                new CleanItem { Id = DiskCleanScanner.IdRecycle, Name = "回收站" },
                new CleanItem { Id = DiskCleanScanner.IdUpdateCache, Name = "更新下载缓存" },
                new CleanItem { Id = DiskCleanScanner.IdPrefetch, Name = "Prefetch" },
                new CleanItem { Id = DiskCleanScanner.IdDumps, Name = "内存转储" },
                new CleanItem { Id = DiskCleanScanner.IdLogsOld, Name = "旧系统日志" },
                new CleanItem { Id = DiskCleanScanner.IdWindowsOld, Name = "Windows.old" },
                new CleanItem { Id = DiskCleanScanner.IdShadow, Name = "卷影副本" },
                new CleanItem { Id = DiskCleanScanner.IdHiberfil, Name = "休眠文件" },
                new CleanItem { Id = DiskCleanScanner.IdDism, Name = "DISM 组件清理" }
            };
        }

        private static string LevelText(CleanLevel l)
        {
            return l == CleanLevel.Safe ? "安全" : (l == CleanLevel.Warn ? "谨慎" : "高风险");
        }

        // ==================== 线程 / 日志 ====================

        private void Ui(MethodInvoker a)
        {
            if (_disposed || IsDisposed) return;
            try { BeginInvoke(a); }
            catch { }
        }

        private void AppendLog(string s)
        {
            if (_log == null || string.IsNullOrEmpty(s)) return;
            if (_log.InvokeRequired)
            {
                try { _log.BeginInvoke((MethodInvoker)delegate { AppendLog(s); }); }
                catch { }
                return;
            }
            string line = s.Replace("\r\n", "\n").TrimEnd('\n');
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + "\r\n");
            if (_log.TextLength > 200000) _log.Text = _log.Text.Substring(_log.TextLength - 150000);
            _log.SelectionStart = _log.TextLength;
            _log.ScrollToCaret();
        }

        protected override void Dispose(bool disposing)
        {
            _disposed = true;
            base.Dispose(disposing);
        }
    }

    // ==================== 清理卡片 ====================

    internal class CleanCard : Panel
    {
        public readonly CleanItem Item;
        public readonly CheckBox Chk;
        public event EventHandler CheckedChanged;
        public event EventHandler CardLayoutChanged;

        private readonly Label _name;
        private readonly Label _badge;
        private readonly Label _admin;
        private readonly Label _meta;
        private readonly Label _path;
        private readonly Label _explain;
        private bool _expanded;

        private static readonly Font FName = Fusion.Pal.FontUI(9.5F, FontStyle.Bold);
        private static readonly Font FMeta = Fusion.Pal.FontUI(8.5F, FontStyle.Regular);
        private static readonly Font FPath = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
        private static readonly Font FExplain = Fusion.Pal.FontUI(8.5F, FontStyle.Regular);

        public CleanCard(CleanItem item, int index)
        {
            Item = item;
            BackColor = Fusion.Pal.Card;
            Margin = new Padding(0);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            Chk = new CheckBox
            {
                Location = new Point(14, 12),
                Size = new Size(20, 20),
                Checked = item.Level == CleanLevel.Safe,
                BackColor = Color.Transparent,
                Cursor = Cursors.Hand
            };
            Chk.CheckedChanged += delegate(object s, EventArgs e)
            {
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            };
            Controls.Add(Chk);

            _name = new Label
            {
                Text = item.Name,
                AutoSize = true,
                Font = FName,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                Location = new Point(40, 9)
            };
            Controls.Add(_name);

            Color levelColor = LevelColor(item.Level);
            _badge = new Label
            {
                Text = LevelText(item.Level),
                Size = new Size(52, 19),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = FMeta,
                ForeColor = Color.White,
                BackColor = levelColor,
                Location = new Point(0, 10)
            };
            Controls.Add(_badge);

            _admin = new Label
            {
                Text = item.NeedAdmin ? "需管理员" : "",
                AutoSize = true,
                Font = FMeta,
                ForeColor = Fusion.Pal.DangerText,
                BackColor = Color.Transparent,
                Location = new Point(0, 11)
            };
            Controls.Add(_admin);

            _meta = new Label
            {
                Text = MetaText(item),
                AutoSize = true,
                Font = FMeta,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(40, 33)
            };
            Controls.Add(_meta);

            _path = new Label
            {
                Text = item.Path,
                AutoSize = false,
                Font = FPath,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(40, 51),
                Height = 16,
                Width = 400
            };
            Controls.Add(_path);

            _explain = new Label
            {
                Text = item.Explain,
                AutoSize = false,
                Visible = false,
                Font = FExplain,
                ForeColor = Fusion.Pal.Text,
                BackColor = Fusion.Pal.CardAlt,
                Location = new Point(40, 68),
                Height = 40,
                Width = 400,
                Padding = new Padding(8, 6, 8, 6)
            };
            Controls.Add(_explain);

            // 点击卡片空白/文字区展开解释（复选框除外）
            Click += delegate { Toggle(); };
            _name.Click += delegate { Toggle(); };
            _meta.Click += delegate { Toggle(); };
            _path.Click += delegate { Toggle(); };
            _badge.Click += delegate { Toggle(); };
        }

        public bool Expanded
        {
            get { return _expanded; }
        }

        public void Toggle()
        {
            _expanded = !_expanded;
            _explain.Visible = _expanded;
            FitWidth(Width);
            EventHandler h = CardLayoutChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        public void FitWidth(int w)
        {
            int contentW = w - 64;
            if (contentW < 120) contentW = 120;

            _name.MaximumSize = new Size(Math.Max(60, contentW - 150), 0);
            _name.AutoSize = true;
            _path.Width = contentW;

            // 右侧徽标 / 管理员标签靠右
            int right = w - 14;
            _badge.Location = new Point(right - _badge.Width, 10);
            int adminW = _admin.Text.Length > 0 ? TextRenderer.MeasureText(_admin.Text, FMeta).Width + 8 : 0;
            if (adminW > 0)
            {
                _admin.Location = new Point(_badge.Left - adminW - 6, 11);
                _admin.Width = adminW;
            }

            if (_expanded)
            {
                int ew = contentW - 16;
                Size es = TextRenderer.MeasureText(_explain.Text, FExplain,
                    new Size(ew, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                _explain.Width = ew;
                _explain.Height = Math.Max(40, es.Height + 16);
                Height = 68 + _explain.Height + 10;
            }
            else
            {
                Height = 72;
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath gp = Fusion.Gfx.Round(r, 8))
            {
                using (SolidBrush b = new SolidBrush(Fusion.Pal.Card))
                    g.FillPath(b, gp);
                using (Pen p = new Pen(Fusion.Pal.Line))
                    g.DrawPath(p, gp);
            }
            // 左侧等级色条
            Color c = LevelColor(Item.Level);
            using (SolidBrush b = new SolidBrush(c))
            using (GraphicsPath bar = Fusion.Gfx.Round(new Rectangle(0, 8, 4, Height - 16), 2))
                g.FillPath(b, bar);
        }

        private static Color LevelColor(CleanLevel l)
        {
            if (l == CleanLevel.Safe) return Fusion.Pal.Ok;
            if (l == CleanLevel.Warn) return Fusion.Pal.Warn;
            return Fusion.Pal.Danger;
        }

        private static string LevelText(CleanLevel l)
        {
            return l == CleanLevel.Safe ? "安全" : (l == CleanLevel.Warn ? "谨慎" : "高风险");
        }

        private static string MetaText(CleanItem it)
        {
            if (it.Kind == "组件存储") return "非目录项 · 执行时由 DISM 分析可清理量";
            if (it.Kind == "还原点")
                return it.Files > 0 ? ("检测到 " + it.Files + " 个卷影副本 · 占用由系统管理") : "未检测到卷影副本或无权限枚举";
            string size = it.Size > 0 ? DiskCleanRunner.Human(it.Size) : "0 B";
            return size + " · " + it.Files.ToString("N0") + " 个文件";
        }
    }
}
