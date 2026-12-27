// ============================================================
//  电源管理（PowerKit）—— 界面
//  当前计划卡 / 电源动作 / 睡眠能力与休眠文件 / 超时 / 合盖 /
//  高级项 / 电池健康；全部 powercfg 设置即时生效并刷新状态。
//  配色取自 Fusion.Pal，深浅主题切换由外壳重建界面。
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PowerKit
{
    public class MainForm : Form
    {
        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FTitle = Fusion.Pal.FontUI(15F, FontStyle.Bold);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
        private static readonly Font FCardTitle = Fusion.Pal.FontUI(10F, FontStyle.Bold);
        private static readonly Font FLog = new Font("Consolas", 9F, FontStyle.Regular);

        private Panel _scroll;
        private TableLayoutPanel _grid;
        private TextBox _log;

        private Label _planActive;
        private Label _planList;
        private readonly Button[] _planBtns = new Button[4];

        private Label _sleepStates;
        private Label _hiberInfo;
        private Label _fastInfo;

        private NumericUpDown _monAc, _monDc, _sleepAc, _sleepDc, _diskAc, _diskDc;
        private ComboBox _lidAc, _lidDc;
        private ComboBox _wirelessAc, _wirelessDc, _pcieAc, _pcieDc;
        private CheckBox _chkHibernate, _chkFast, _chkConsole;

        private Label _batPercent;
        private ProgressBar _batBar;
        private Label _batDetail;
        private Label _batNone;

        private bool _busy;
        private bool _disposed;
        private PowerStatus _status;

        public MainForm()
        {
            InitUi();
            Load += delegate(object s, EventArgs e) { LoadStatus(); };
        }

        // ==================== 骨架 ====================

        private void InitUi()
        {
            Text = "电源管理";
            BackColor = Fusion.Pal.Bg;
            Font = FBody;
            AutoScaleMode = AutoScaleMode.None;

            BuildHeader();

            _scroll = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Fusion.Pal.Bg,
                AutoScroll = true
            };
            Controls.Add(_scroll);
            _scroll.BringToFront();

            _grid = new TableLayoutPanel
            {
                AutoSize = false,
                ColumnCount = 2,
                BackColor = Fusion.Pal.Bg,
                Location = new Point(12, 10),
                Height = 1074
            };
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            // 固定行高：计划(跨列) / 动作+状态 / 超时+合盖 / 高级+电池 / 日志(跨列)
            int[] rowHeights = { 184, 224, 232, 284, 150 };
            _grid.RowCount = rowHeights.Length;
            foreach (int h in rowHeights) _grid.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
            _scroll.Controls.Add(_grid);
            _scroll.Resize += delegate { SyncGridWidth(); };

            BuildPlanCard();
            BuildActionCard();
            BuildStateCard();
            BuildTimeoutCard();
            BuildLidCard();
            BuildAdvancedCard();
            BuildBatteryCard();
            BuildLogCard();

            SyncGridWidth();
        }

        private void BuildHeader()
        {
            Panel header = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Fusion.Pal.Bg };
            Controls.Add(header);

            Label title = new Label
            {
                Text = "电源管理",
                AutoSize = true,
                Font = FTitle,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                Location = new Point(18, 8)
            };
            header.Controls.Add(title);

            Label sub = new Label
            {
                Text = "PowerKit   ·   电源计划 / 睡眠休眠关机重启 / 超时与合盖 / 快速启动 / 电池健康",
                AutoSize = true,
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(20, 36)
            };
            header.Controls.Add(sub);

            Label admin = new Label
            {
                Text = Fusion.Sys.IsAdmin ? "管理员权限" : "普通权限（部分设置需管理员）",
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

        private void SyncGridWidth()
        {
            int w = _scroll.ClientSize.Width - 24;
            if (w < 760) w = 760;
            _grid.Width = w;
        }

        private UiCard NewCard(string title, int row, bool span2)
        {
            UiCard card = new UiCard(title);
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(6, 6, 6, 6);
            _grid.Controls.Add(card, span2 ? 0 : (row % 2 == 0 ? 0 : 1), row);
            if (span2) _grid.SetColumnSpan(card, 2);
            return card;
        }

        private static Label MkLabel(string text, int x, int y, int w, int h, Color fore, Font font)
        {
            return new Label
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                AutoSize = false,
                ForeColor = fore,
                Font = font ?? FBody,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.TopLeft
            };
        }

        private Button MkButton(string text, bool primary, int w)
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
            return b;
        }

        private ComboBox MkCombo(int x, int y, int w, string[] items)
        {
            ComboBox cb = new ComboBox
            {
                Location = new Point(x, y),
                Size = new Size(w, 24),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = Fusion.Pal.Input,
                ForeColor = Fusion.Pal.Text,
                Font = FBody
            };
            cb.Items.AddRange(items);
            cb.SelectedIndex = 0;
            return cb;
        }

        private NumericUpDown MkNum(int x, int y, int w)
        {
            NumericUpDown n = new NumericUpDown
            {
                Location = new Point(x, y),
                Size = new Size(w, 24),
                Minimum = 0,
                Maximum = 9999,
                BackColor = Fusion.Pal.Input,
                ForeColor = Fusion.Pal.Text,
                Font = FBody
            };
            return n;
        }

        // ==================== 计划卡 ====================

        private void BuildPlanCard()
        {
            UiCard card = NewCard("当前电源计划", 0, true);

            _planActive = MkLabel("正在读取电源计划……", 16, 38, 940, 22, Fusion.Pal.Text,
                Fusion.Pal.FontUI(10.5F, FontStyle.Bold));
            card.Controls.Add(_planActive);

            _planList = MkLabel("", 16, 60, 940, 50, Fusion.Pal.Sub, FSmall);
            _planList.AutoSize = false;
            card.Controls.Add(_planList);

            string[] names = { "平衡", "节能", "高性能", "卓越性能" };
            string[] keys = { "balanced", "powerSaver", "high", "ultimate" };
            int x = 16;
            for (int i = 0; i < 4; i++)
            {
                Button b = MkButton(names[i], i == 0, 128);
                b.Location = new Point(x, 114);
                string key = keys[i];
                b.Click += delegate { SwitchPlan(key); };
                card.Controls.Add(b);
                _planBtns[i] = b;
                x += 138;
            }
            Label hint = MkLabel("卓越性能方案不存在时会自动用 powercfg duplicatescheme 创建；切换立即生效。",
                16, 146, 940, 18, Fusion.Pal.Sub, FSmall);
            card.Controls.Add(hint);
        }

        // ==================== 动作组 ====================

        private void BuildActionCard()
        {
            UiCard card = NewCard("电源动作", 1, false);

            string[] acts = { "睡眠", "休眠", "关机", "重启" };
            string[] kinds = { "sleep", "hibernate", "shutdown", "restart" };
            int[] xs = { 16, 156 };
            int[] ys = { 46, 86 };
            for (int i = 0; i < 4; i++)
            {
                Button b = MkButton(acts[i], i == 2, 128);
                b.Location = new Point(xs[i % 2], ys[i / 2]);
                string kind = kinds[i];
                b.Click += delegate { DoAction(kind); };
                card.Controls.Add(b);
            }
            Label hint = MkLabel("关机/重启将执行 30 秒倒计时，期间可运行 shutdown /a 取消；本确认框仅在点击后出现，取消对话框不产生任何动作。",
                16, 122, 520, 30, Fusion.Pal.Sub, FSmall);
            card.Controls.Add(hint);
        }

        // ==================== 睡眠能力 / 休眠 / 快速启动 ====================

        private void BuildStateCard()
        {
            UiCard card = NewCard("睡眠能力与休眠状态", 1, false);

            card.Controls.Add(MkLabel("睡眠状态（powercfg /a）", 16, 38, 300, 18, Fusion.Pal.Text, FBody));
            _sleepStates = MkLabel("读取中……", 16, 58, 460, 108, Fusion.Pal.Sub, FSmall);
            card.Controls.Add(_sleepStates);

            _hiberInfo = MkLabel("", 16, 168, 460, 18, Fusion.Pal.Text, FSmall);
            card.Controls.Add(_hiberInfo);
            _fastInfo = MkLabel("", 16, 188, 460, 18, Fusion.Pal.Text, FSmall);
            card.Controls.Add(_fastInfo);
        }

        // ==================== 超时设置 ====================

        private void BuildTimeoutCard()
        {
            UiCard card = NewCard("超时设置（分钟）", 2, false);

            card.Controls.Add(MkLabel("显示器关闭", 16, 42, 90, 22, Fusion.Pal.Text, FBody));
            card.Controls.Add(MkLabel("接通", 110, 44, 34, 18, Fusion.Pal.Sub, FSmall));
            _monAc = MkNum(146, 40, 70);
            card.Controls.Add(_monAc);
            card.Controls.Add(MkLabel("电池", 224, 44, 34, 18, Fusion.Pal.Sub, FSmall));
            _monDc = MkNum(260, 40, 70);
            card.Controls.Add(_monDc);

            card.Controls.Add(MkLabel("计算机睡眠", 16, 78, 90, 22, Fusion.Pal.Text, FBody));
            card.Controls.Add(MkLabel("接通", 110, 80, 34, 18, Fusion.Pal.Sub, FSmall));
            _sleepAc = MkNum(146, 76, 70);
            card.Controls.Add(_sleepAc);
            card.Controls.Add(MkLabel("电池", 224, 80, 34, 18, Fusion.Pal.Sub, FSmall));
            _sleepDc = MkNum(260, 76, 70);
            card.Controls.Add(_sleepDc);

            card.Controls.Add(MkLabel("关闭硬盘", 16, 114, 90, 22, Fusion.Pal.Text, FBody));
            card.Controls.Add(MkLabel("接通", 110, 116, 34, 18, Fusion.Pal.Sub, FSmall));
            _diskAc = MkNum(146, 112, 70);
            card.Controls.Add(_diskAc);
            card.Controls.Add(MkLabel("电池", 224, 116, 34, 18, Fusion.Pal.Sub, FSmall));
            _diskDc = MkNum(260, 112, 70);
            card.Controls.Add(_diskDc);

            card.Controls.Add(MkLabel("0 = 从不；保存后立即生效，无需重启。",
                16, 146, 400, 18, Fusion.Pal.Sub, FSmall));

            Button save = MkButton("保存超时与全部设置", true, 170);
            save.Location = new Point(16, 166);
            save.Click += delegate { SaveAll(); };
            card.Controls.Add(save);

            Label tip = MkLabel("超时通过 powercfg /change 写入当前计划（SCHEME_CURRENT）。",
                16, 198, 400, 18, Fusion.Pal.Sub, FSmall);
            card.Controls.Add(tip);
        }

        // ==================== 合盖动作 ====================

        private void BuildLidCard()
        {
            UiCard card = NewCard("合盖动作（笔记本）", 2, false);

            string[] lidItems = { "不采取任何操作", "睡眠", "休眠", "关机" };

            card.Controls.Add(MkLabel("接通电源", 16, 44, 80, 20, Fusion.Pal.Text, FBody));
            _lidAc = MkCombo(100, 40, 200, lidItems);
            card.Controls.Add(_lidAc);

            card.Controls.Add(MkLabel("使用电池", 16, 82, 80, 20, Fusion.Pal.Text, FBody));
            _lidDc = MkCombo(100, 78, 200, lidItems);
            card.Controls.Add(_lidDc);

            card.Controls.Add(MkLabel("台式机无合盖动作时该项不产生实际效果；保存后立即生效。",
                16, 118, 520, 32, Fusion.Pal.Sub, FSmall));

            Button save = MkButton("保存合盖设置", false, 140);
            save.Location = new Point(16, 142);
            save.Click += delegate { SaveAll(); };
            card.Controls.Add(save);
        }

        // ==================== 高级项 ====================

        private void BuildAdvancedCard()
        {
            UiCard card = NewCard("休眠 / 快速启动 / 节能", 3, false);

            _chkHibernate = new CheckBox
            {
                Text = "启用休眠（powercfg /hibernate on，会生成 hiberfil.sys）",
                Location = new Point(16, 40),
                AutoSize = true,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent
            };
            card.Controls.Add(_chkHibernate);

            _chkFast = new CheckBox
            {
                Text = "启用快速启动（依赖休眠；关闭休眠会同步影响）",
                Location = new Point(16, 68),
                AutoSize = true,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent
            };
            card.Controls.Add(_chkFast);

            _chkConsole = new CheckBox
            {
                Text = "唤醒后需要密码（睡眠/休眠唤醒时要求登录）",
                Location = new Point(16, 96),
                AutoSize = true,
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent
            };
            card.Controls.Add(_chkConsole);

            card.Controls.Add(MkLabel("无线适配器节能模式", 16, 126, 200, 18, Fusion.Pal.Text, FBody));
            string[] wirelessItems = { "最高性能", "低节能", "中等节能", "最大节能" };
            card.Controls.Add(MkLabel("接通", 16, 152, 40, 18, Fusion.Pal.Sub, FSmall));
            _wirelessAc = MkCombo(56, 148, 130, wirelessItems);
            card.Controls.Add(_wirelessAc);
            card.Controls.Add(MkLabel("电池", 198, 152, 34, 18, Fusion.Pal.Sub, FSmall));
            _wirelessDc = MkCombo(234, 148, 130, wirelessItems);
            card.Controls.Add(_wirelessDc);

            card.Controls.Add(MkLabel("PCIe 链接状态电源管理（ASPM）", 16, 182, 240, 18, Fusion.Pal.Text, FBody));
            string[] pcieItems = { "关闭", "中等节能", "最大节能" };
            card.Controls.Add(MkLabel("接通", 16, 208, 40, 18, Fusion.Pal.Sub, FSmall));
            _pcieAc = MkCombo(56, 204, 130, pcieItems);
            card.Controls.Add(_pcieAc);
            card.Controls.Add(MkLabel("电池", 198, 208, 34, 18, Fusion.Pal.Sub, FSmall));
            _pcieDc = MkCombo(234, 204, 130, pcieItems);
            card.Controls.Add(_pcieDc);

            Button save = MkButton("保存全部设置", true, 150);
            save.Location = new Point(16, 238);
            save.Click += delegate { SaveAll(); };
            card.Controls.Add(save);
        }

        // ==================== 电池 ====================

        private void BuildBatteryCard()
        {
            UiCard card = NewCard("电池状态", 3, false);

            _batPercent = MkLabel("--", 16, 40, 300, 28, Fusion.Pal.Text,
                Fusion.Pal.FontUI(20F, FontStyle.Bold));
            card.Controls.Add(_batPercent);

            _batBar = new ProgressBar
            {
                Location = new Point(16, 76),
                Size = new Size(360, 18),
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };
            card.Controls.Add(_batBar);

            _batDetail = MkLabel("读取中……", 16, 104, 400, 110, Fusion.Pal.Text, FBody);
            card.Controls.Add(_batDetail);

            _batNone = MkLabel("未检测到电池（台式机或无电池设备）。",
                16, 90, 400, 40, Fusion.Pal.Sub, FBody);
            _batNone.Visible = false;
            card.Controls.Add(_batNone);

            Label hint = MkLabel("容量单位 mWh；健康度 = 当前满充容量 / 设计容量。root\\wmi 查询 3 秒超时自动降级。",
                16, 214, 400, 30, Fusion.Pal.Sub, FSmall);
            card.Controls.Add(hint);
        }

        // ==================== 日志 ====================

        private void BuildLogCard()
        {
            UiCard card = NewCard("命令日志（操作同时写入 logs\\操作审计.log）", 4, true);
            _log = new TextBox
            {
                Location = new Point(12, 38),
                Size = new Size(card.Width - 24, 100),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Fusion.Pal.CardAlt,
                ForeColor = Fusion.Pal.Text,
                BorderStyle = BorderStyle.None,
                Font = FLog,
                Text = "就绪。"
            };
            _log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            card.Controls.Add(_log);
            card.Resize += delegate
            {
                _log.Width = card.ClientSize.Width - 24;
                _log.Height = card.ClientSize.Height - 48;
            };
        }

        // ==================== 状态回填 ====================

        private void LoadStatus()
        {
            if (_busy) return;
            SetBusy(true);
            AppendLog("正在读取电源状态……");
            Task.Factory.StartNew(delegate
            {
                PowerStatus st = null;
                string err = null;
                try { st = PowerCore.GetStatus(); }
                catch (Exception ex) { err = ex.Message; }
                Ui(delegate
                {
                    SetBusy(false);
                    if (err != null)
                    {
                        AppendLog("读取状态失败：" + err);
                        return;
                    }
                    _status = st;
                    FillStatus(st);
                });
            });
        }

        private void FillStatus(PowerStatus st)
        {
            _planActive.Text = "当前计划：" + (string.IsNullOrEmpty(st.ActiveName) ? "未知" : st.ActiveName) +
                               "　" + st.ActiveGuid;
            StringBuilder sb = new StringBuilder();
            foreach (string s in st.Schemes) sb.Append("· ").Append(s).Append("\r\n");
            _planList.Text = sb.ToString().TrimEnd();

            for (int i = 0; i < _planBtns.Length; i++)
            {
                bool active = false;
                if (st.ActiveGuid.Length > 0)
                {
                    string[] guids = {
                        "381b4222-f694-41f0-9685-ff5bb260df2e",
                        "a1841308-3541-4fab-bc81-f71556f20b4a",
                        "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c",
                        st.ActiveGuid
                    };
                    active = string.Equals(guids[i], st.ActiveGuid, StringComparison.OrdinalIgnoreCase);
                }
                Button b = _planBtns[i];
                b.BackColor = active ? Fusion.Pal.Primary : Fusion.Pal.Card;
                b.ForeColor = active ? Color.White : Fusion.Pal.Text;
            }

            if (st.SleepStates.Count == 0)
                _sleepStates.Text = "未获取到睡眠能力信息（powercfg /a 无输出或权限不足）。";
            else
                _sleepStates.Text = string.Join("\r\n", st.SleepStates.ToArray());

            _hiberInfo.Text = "休眠：" + (st.HibernateEnabled ? "已开启" : "已关闭") +
                              "；hiberfil.sys：" +
                              (st.HiberfilSize > 0 ? DiskCleaner.DiskCleanRunner.Human(st.HiberfilSize) : "不存在/不可读");
            _fastInfo.Text = "快速启动：" + (st.FastStartup ? "已开启" : "已关闭") +
                             (st.FastStartup && !st.HibernateEnabled ? "（休眠已关，实际可能不可用）" : "");

            if (_monAc != null)
            {
                _monAc.Value = ClampDec(st.MonitorAc);
                _monDc.Value = ClampDec(st.MonitorDc);
                _sleepAc.Value = ClampDec(st.SleepAc);
                _sleepDc.Value = ClampDec(st.SleepDc);
                _diskAc.Value = ClampDec(st.DiskAc);
                _diskDc.Value = ClampDec(st.DiskDc);
                _lidAc.SelectedIndex = ClampIndex(st.LidAc, 4);
                _lidDc.SelectedIndex = ClampIndex(st.LidDc, 4);
                _wirelessAc.SelectedIndex = ClampIndex(st.WirelessAc, 4);
                _wirelessDc.SelectedIndex = ClampIndex(st.WirelessDc, 4);
                _pcieAc.SelectedIndex = ClampIndex(st.PcieAc, 3);
                _pcieDc.SelectedIndex = ClampIndex(st.PcieDc, 3);
                _chkHibernate.Checked = st.HibernateEnabled;
                _chkFast.Checked = st.FastStartup;
                _chkConsole.Checked = st.ConsoleLock;
            }

            if (st.BatteryPresent)
            {
                _batNone.Visible = false;
                _batPercent.Visible = true;
                _batBar.Visible = true;
                _batDetail.Visible = true;
                _batPercent.Text = st.ChargePercent + "%";
                _batBar.Value = Math.Max(0, Math.Min(100, st.ChargePercent));
                string detail = "状态：" + st.BatteryStatus + "\r\n" +
                                "满充容量：" + FormatMwh(st.FullCapacity) + "\r\n" +
                                "设计容量：" + FormatMwh(st.DesignCapacity) + "\r\n" +
                                "电池健康度：" + (st.HealthPercent > 0 ? st.HealthPercent + "%" : "无法计算（缺少容量数据）");
                _batDetail.Text = detail;
                Color bc = st.ChargePercent <= 20 ? Fusion.Pal.Danger :
                           (st.ChargePercent <= 40 ? Fusion.Pal.Warn : Fusion.Pal.Ok);
                _batBar.ForeColor = bc;
                _batBar.BackColor = Fusion.Pal.LineSoft;
            }
            else
            {
                _batPercent.Visible = false;
                _batBar.Visible = false;
                _batDetail.Visible = false;
                _batNone.Visible = true;
            }
        }

        static decimal ClampDec(int v)
        {
            if (v < 0) return 0;
            if (v > 9999) return 9999;
            return v;
        }

        static int ClampIndex(int v, int count)
        {
            if (v < 0) return 0;
            if (v >= count) return count - 1;
            return v;
        }

        static string FormatMwh(long mwh)
        {
            if (mwh <= 0) return "不可用";
            if (mwh >= 1000) return (mwh / 1000.0).ToString("0.0") + " Wh（" + mwh + " mWh）";
            return mwh + " mWh";
        }

        // ==================== 操作 ====================

        private void SwitchPlan(string key)
        {
            if (_busy) return;
            SetBusy(true);
            Task.Factory.StartNew(delegate
            {
                try
                {
                    PowerCore.SetPlan(key, delegate(string m) { Ui(delegate { AppendLog(m); }); });
                }
                catch (Exception ex) { Ui(delegate { AppendLog("切换失败：" + ex.Message); }); }
                Ui(delegate
                {
                    SetBusy(false);
                    LoadStatus();
                });
            });
        }

        private void DoAction(string kind)
        {
            if (_busy) return;
            if (kind == "shutdown" || kind == "restart")
            {
                string act = kind == "shutdown" ? "关机" : "重启";
                DialogResult r = Fusion.Dlg.Show(this,
                    "确认要立即" + act + "吗？\r\n\r\n" +
                    "系统将在 30 秒后执行" + act + "（shutdown /" + (kind == "shutdown" ? "s" : "r") + " /t 30）。\r\n" +
                    "执行后如需取消，请立即在命令行运行：shutdown /a\r\n\r\n" +
                    "请先保存正在编辑的内容。点击「是」后才会真正下发命令。",
                    act + "确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes)
                {
                    AppendLog("已取消" + act + "操作，未执行任何命令。");
                    return;
                }
            }
            else if (kind == "hibernate")
            {
                DialogResult r = Fusion.Dlg.Show(this,
                    "确认进入休眠吗？\r\n将先确保休眠功能开启（powercfg /hibernate on），随后执行 shutdown /h。",
                    "休眠确认", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
            }

            SetBusy(true);
            Task.Factory.StartNew(delegate
            {
                try
                {
                    PowerCore.Action(kind, delegate(string m) { Ui(delegate { AppendLog(m); }); });
                }
                catch (Exception ex) { Ui(delegate { AppendLog("动作失败：" + ex.Message); }); }
                Ui(delegate
                {
                    SetBusy(false);
                    LoadStatus();
                });
            });
        }

        private void SaveAll()
        {
            if (_busy) return;
            PowerSettings s = new PowerSettings();
            s.MonitorAc = (int)_monAc.Value;
            s.MonitorDc = (int)_monDc.Value;
            s.SleepAc = (int)_sleepAc.Value;
            s.SleepDc = (int)_sleepDc.Value;
            s.DiskAc = (int)_diskAc.Value;
            s.DiskDc = (int)_diskDc.Value;
            s.LidAc = _lidAc.SelectedIndex;
            s.LidDc = _lidDc.SelectedIndex;
            s.WirelessAc = _wirelessAc.SelectedIndex;
            s.WirelessDc = _wirelessDc.SelectedIndex;
            s.PcieAc = _pcieAc.SelectedIndex;
            s.PcieDc = _pcieDc.SelectedIndex;
            s.ConsoleLock = _chkConsole.Checked;
            s.Hibernate = _chkHibernate.Checked;
            s.FastStartup = _chkFast.Checked;

            // 快速启动依赖休眠；若用户取消休眠勾选但勾选快速启动，给出提示
            if (s.FastStartup && !s.Hibernate)
            {
                DialogResult r = Fusion.Dlg.Show(this,
                    "快速启动依赖休眠功能。保存时将自动开启休眠（会生成 hiberfil.sys）。\r\n是否继续？",
                    "设置提示", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
                s.Hibernate = true;
                _chkHibernate.Checked = true;
            }

            SetBusy(true);
            AppendLog("=== 保存电源设置 ===");
            Task.Factory.StartNew(delegate
            {
                try
                {
                    PowerCore.SetSettings(s, delegate(string m) { Ui(delegate { AppendLog(m); }); });
                }
                catch (Exception ex) { Ui(delegate { AppendLog("保存失败：" + ex.Message); }); }
                Ui(delegate
                {
                    SetBusy(false);
                    AppendLog("设置已保存并立即生效。");
                    LoadStatus();
                });
            });
        }

        // ==================== 线程 / 通用 ====================

        private void SetBusy(bool busy)
        {
            _busy = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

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
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + "\r\n");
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

    // ==================== 卡片容器 ====================

    internal class UiCard : Panel
    {
        public UiCard(string title)
        {
            BackColor = Fusion.Pal.Card;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            Label t = new Label
            {
                Text = title,
                Location = new Point(14, 9),
                AutoSize = true,
                Font = Fusion.Pal.FontUI(10F, FontStyle.Bold),
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent
            };
            Controls.Add(t);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (Pen p = new Pen(Fusion.Pal.Line))
            {
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }
            using (SolidBrush b = new SolidBrush(Fusion.Pal.Primary))
            {
                g.FillRectangle(b, 14, 32, Width - 28, 1);
            }
        }
    }
}
