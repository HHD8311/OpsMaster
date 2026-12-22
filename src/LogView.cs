using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.IO;
using System.Management;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Fusion
{
    // ── 第六个模块：日志哨兵 LogSentry ──
    //    2026-12 起彻底自包含，不再依赖上游「系统日志读取」目录里的
    //    collect-system-log.ps1 / parse-evtx.ps1 / 日志哨兵.html：
    //      采集：内嵌 PowerShell 脚本（-EncodedCommand 传参，不落地任何 .ps1）调 Get-WinEvent
    //            读最近 N 天的 System / Application 日志 → 写 data\latest.js
    //      解析：System.Diagnostics.Eventing.Reader 直接读用户选的 .evtx → data\analysis_*.txt
    //      报告：本页内置生成 data\日志哨兵.html（深色看板，无外链）
    //    数据目录固定为 exe 同目录的 data\（不存在自动创建；可用 data\logview_dir.txt 指向别处）。
    internal sealed class LogPage : Form
    {
        // 与「共享管家」页对齐：页面左右留白 18，卡片间距 12，卡片圆角 10
        const int Pad = 18;
        const int Gap = 12;
        const int CardRadius = 10;

        internal static int StartTab;   // --logtab N：自检时直接切到第 N 个分段（1~4）

        string dataDir;
        Dictionary<string, object> data;
        bool busy;

        ComboBox cboDays, cboLv;
        Button btnCollect, btnParse, btnRefresh, btnOpenData, btnBrowser, btnClean;
        Label lblTitle, lblSub, lblChip, lblDataInfo, lblStatus, lblScore, lblLv;
        readonly Label[] kpiName = new Label[4];
        readonly Label[] kpiValue = new Label[4];
        readonly Panel[] kpiCard = new Panel[4];
        readonly Button[] tab = new Button[4];
        Panel pnlHeader, pnlBar, pnlBody, pnlDetail, pnlStatus;
        DataGridView gvEvents, gvGroups, gvCats, gvInfo;
        TextBox txtDetail;
        Button btnAdvice;
        int activeTab;

        // 事件明细：allEvents 是全量，viewEvents 是「级别筛选 + 排序」后的显示列表
        readonly List<Dictionary<string, object>> allEvents = new List<Dictionary<string, object>>();
        readonly List<Dictionary<string, object>> viewEvents = new List<Dictionary<string, object>>();
        int evSortCol = -1;
        bool evSortAsc = true;

        public LogPage()
        {
            Text = "日志哨兵";
            BackColor = Pal.Bg;
            DoubleBuffered = true;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            InitDataDir();
            BuildUi();
            LayoutAll();
            LoadData();
        }

        // ─────────── 界面搭建 ───────────
        void BuildUi()
        {
            // 页头：与其他模块一致的「砂米底 + 15F 粗体标题 + 9F 副标题」横带，高 74
            pnlHeader = new Panel();
            pnlHeader.BackColor = Pal.Bg;
            pnlHeader.Paint += delegate(object s, PaintEventArgs e)
            {
                Panel self = (Panel)s;
                using (Pen pen = new Pen(Pal.Line))
                    e.Graphics.DrawLine(pen, 0, self.Height - 1, self.Width, self.Height - 1);
            };

            lblTitle = new Label();
            lblTitle.Text = "日志哨兵";
            lblTitle.AutoSize = true;
            lblTitle.Font = Pal.FontUI(15F, FontStyle.Bold);
            lblTitle.ForeColor = Pal.Text;
            lblTitle.BackColor = Color.Transparent;
            pnlHeader.Controls.Add(lblTitle);

            lblSub = new Label();
            lblSub.AutoSize = false;
            lblSub.AutoEllipsis = true;
            lblSub.TextAlign = ContentAlignment.MiddleLeft;
            lblSub.Font = Pal.FontUI(9F, FontStyle.Regular);
            lblSub.ForeColor = Pal.Sub;
            lblSub.BackColor = Color.Transparent;
            lblSub.Text = "LogSentry   ·   系统日志与蓝屏诊断台 · 系统/应用日志 · 蓝屏 · 硬件错误 · 驱动异常";
            pnlHeader.Controls.Add(lblSub);

            lblChip = new Label();
            lblChip.AutoSize = false;
            lblChip.TextAlign = ContentAlignment.MiddleCenter;
            lblChip.Font = Pal.FontUI(9F, FontStyle.Bold);
            lblChip.ForeColor = Pal.PrimaryDeep;
            lblChip.BackColor = Pal.Sel;   // 状态胶囊：淡金底 + 深金色字
            pnlHeader.Controls.Add(lblChip);

            lblScore = new Label();
            lblScore.AutoSize = false;
            lblScore.AutoEllipsis = true;
            lblScore.TextAlign = ContentAlignment.MiddleLeft;
            lblScore.Font = Pal.FontUI(8.5F, FontStyle.Regular);
            lblScore.ForeColor = Pal.Sub;
            lblScore.BackColor = Color.Transparent;
            lblScore.Visible = false;
            pnlHeader.Controls.Add(lblScore);

            // 工具栏
            pnlBar = Card();
            cboDays = new ComboBox();
            cboDays.DropDownStyle = ComboBoxStyle.DropDownList;
            cboDays.FlatStyle = FlatStyle.Flat;
            cboDays.Font = Pal.FontUI(9F, FontStyle.Regular);
            cboDays.BackColor = Pal.Card;   // 输入框：白底 + 1px 浅边
            cboDays.ForeColor = Pal.Text;
            cboDays.Items.AddRange(new object[] { "最近 1 天", "最近 3 天", "最近 7 天", "最近 30 天" });
            cboDays.SelectedIndex = 2;
            pnlBar.Controls.Add(cboDays);

            btnCollect = Btn("采集并分析", true);
            btnCollect.Click += delegate { Collect(); };
            pnlBar.Controls.Add(btnCollect);

            btnParse = Btn("解析 EVTX 文件…", false);
            btnParse.Click += delegate { ParseEvtx(); };
            pnlBar.Controls.Add(btnParse);

            btnRefresh = Btn("刷新", false);
            btnRefresh.Click += delegate { LoadData(); };
            pnlBar.Controls.Add(btnRefresh);

            btnOpenData = Btn("数据目录", false);
            btnOpenData.Click += delegate { OpenDataDir(); };
            pnlBar.Controls.Add(btnOpenData);

            btnBrowser = Btn("浏览器打开完整报告", false);
            btnBrowser.Click += delegate { OpenInBrowser(); };
            pnlBar.Controls.Add(btnBrowser);

            btnClean = Btn("清理数据", false);
            btnClean.ForeColor = Pal.DangerText;
            btnClean.Click += delegate { CleanData(); };
            pnlBar.Controls.Add(btnClean);

            lblDataInfo = new Label();
            lblDataInfo.AutoSize = false;
            lblDataInfo.TextAlign = ContentAlignment.MiddleRight;
            lblDataInfo.Font = Pal.FontUI(8.5F, FontStyle.Regular);
            lblDataInfo.ForeColor = Pal.Sub;
            lblDataInfo.BackColor = Color.Transparent;
            pnlBar.Controls.Add(lblDataInfo);

            // KPI 四张卡片（可点击跳转）
            string[] names = new string[] { "事件总数", "严重 / 错误", "警告", "健康评分" };
            for (int i = 0; i < 4; i++)
                BuildKpiCard(i, names[i]);

            // 分段标签
            string[] tabs = new string[] { "事件明细", "问题分组", "分类统计", "系统信息" };
            for (int i = 0; i < 4; i++)
            {
                Button b = new Button();
                b.Text = tabs[i];
                b.FlatStyle = FlatStyle.Flat;
                b.FlatAppearance.BorderSize = 1;       // 片段标签按「次按钮」样式：白底 + 1px 浅边
                b.FlatAppearance.BorderColor = Pal.Line;
                b.BackColor = Pal.Card;
                b.UseVisualStyleBackColor = false;
                b.Font = Pal.FontUI(9.5F, FontStyle.Regular);
                b.Cursor = Cursors.Hand;
                b.Tag = i;
                b.Click += delegate(object s, EventArgs e) { SwitchTab((int)((Button)s).Tag); };
                tab[i] = b;
            }

            // 事件级别筛选（放在分段标签右侧，KPI 点击时会联动）
            lblLv = new Label();
            lblLv.AutoSize = false;
            lblLv.Text = "级别筛选";
            lblLv.TextAlign = ContentAlignment.MiddleRight;
            lblLv.Font = Pal.FontUI(8.5F, FontStyle.Regular);
            lblLv.ForeColor = Pal.Sub;
            lblLv.BackColor = Color.Transparent;

            cboLv = new ComboBox();
            cboLv.DropDownStyle = ComboBoxStyle.DropDownList;
            cboLv.FlatStyle = FlatStyle.Flat;
            cboLv.Font = Pal.FontUI(9F, FontStyle.Regular);
            cboLv.BackColor = Pal.Card;   // 输入框：白底 + 1px 浅边
            cboLv.ForeColor = Pal.Text;
            cboLv.Items.AddRange(new object[] { "全部级别", "严重 · 错误", "仅警告" });
            cboLv.SelectedIndex = 0;
            cboLv.SelectedIndexChanged += delegate { ApplyEventFilter(); };

            // 表格
            gvEvents = MakeGrid();
            gvEvents.Columns.Add(Col("时间", 15));
            gvEvents.Columns.Add(Col("级别", 6));
            gvEvents.Columns.Add(Col("来源", 20));
            gvEvents.Columns.Add(Col("事件 ID", 7));
            gvEvents.Columns.Add(Col("类别", 13));
            gvEvents.Columns.Add(Col("摘要", 39));
            for (int i = 0; i < gvEvents.Columns.Count; i++)
                gvEvents.Columns[i].SortMode = DataGridViewColumnSortMode.Programmatic;
            gvEvents.CellFormatting += GridFormat;
            gvEvents.SelectionChanged += delegate { ShowEventDetail(); };
            gvEvents.ColumnHeaderMouseClick += delegate(object s, DataGridViewCellMouseEventArgs e) { SortEventsBy(e.ColumnIndex); };
            // 双击任意一行 → 「问题诊断与修复建议」；Enter 键效果相同（便于键盘 / 触屏操作）
            gvEvents.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex >= 0) OpenAdviceAt(e.RowIndex);
            };
            gvEvents.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                e.Handled = true;
                e.SuppressKeyPress = true;
                OpenAdviceForSelected();
            };

            gvGroups = MakeGrid();
            gvGroups.Columns.Add(Col("次数", 6));
            gvGroups.Columns.Add(Col("级别", 6));
            gvGroups.Columns.Add(Col("来源", 20));
            gvGroups.Columns.Add(Col("事件 ID", 7));
            gvGroups.Columns.Add(Col("类别", 13));
            gvGroups.Columns.Add(Col("首次", 14));
            gvGroups.Columns.Add(Col("最近", 14));
            gvGroups.Columns.Add(Col("建议", 20));
            gvGroups.CellFormatting += GridFormat;
            gvGroups.SelectionChanged += delegate { ShowGroupDetail(); };

            gvCats = MakeGrid();
            gvCats.Columns.Add(Col("分类", 22));
            gvCats.Columns.Add(Col("条数", 8));
            gvCats.Columns.Add(Col("级别", 8));
            gvCats.Columns.Add(Col("处理建议", 62));

            gvInfo = MakeGrid();
            gvInfo.Columns.Add(Col("项目", 22));
            gvInfo.Columns.Add(Col("值", 78));

            pnlBody = Card();
            pnlBody.Padding = new Padding(1);
            pnlBody.Controls.Add(gvEvents);
            pnlBody.Controls.Add(gvGroups);
            pnlBody.Controls.Add(gvCats);
            pnlBody.Controls.Add(gvInfo);

            pnlDetail = Card();
            txtDetail = new TextBox();
            txtDetail.Multiline = true;
            txtDetail.ReadOnly = true;
            txtDetail.BorderStyle = BorderStyle.None;
            txtDetail.BackColor = Pal.Card;
            txtDetail.ForeColor = Pal.Text;
            txtDetail.Font = Pal.FontUI(9F, FontStyle.Regular);
            txtDetail.ScrollBars = ScrollBars.Vertical;
            pnlDetail.Controls.Add(txtDetail);

            btnAdvice = Btn("诊断与修复建议", true);
            btnAdvice.Click += delegate { OpenAdviceForSelected(); };
            pnlDetail.Controls.Add(btnAdvice);

            pnlStatus = new Panel();
            pnlStatus.BackColor = Pal.Bg;
            lblStatus = new Label();
            lblStatus.AutoSize = false;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.Font = Pal.FontUI(8.5F, FontStyle.Regular);
            lblStatus.ForeColor = Pal.Sub;
            lblStatus.BackColor = Color.Transparent;
            pnlStatus.Controls.Add(lblStatus);

            Controls.Add(pnlHeader);
            Controls.Add(pnlBar);
            for (int i = 0; i < 4; i++) Controls.Add(kpiCard[i]);
            for (int i = 0; i < 4; i++) Controls.Add(tab[i]);
            Controls.Add(lblLv);
            Controls.Add(cboLv);
            Controls.Add(pnlBody);
            Controls.Add(pnlDetail);
            Controls.Add(pnlStatus);

            SwitchTab(StartTab < 0 || StartTab > 3 ? 0 : StartTab);
            Resize += delegate { LayoutAll(); };
        }

        // KPI 卡片：整卡 + 文字标签都能点，鼠标移上去变手型并高亮边框/底色
        void BuildKpiCard(int i, string name)
        {
            Panel c = Card();
            c.Cursor = Cursors.Hand;
            Label n = new Label();
            n.Text = name;
            n.AutoSize = false;
            n.TextAlign = ContentAlignment.MiddleLeft;
            n.Font = Pal.FontUI(9F, FontStyle.Regular);
            n.ForeColor = Pal.Sub;
            n.BackColor = Color.Transparent;
            n.Cursor = Cursors.Hand;
            c.Controls.Add(n);
            Label v = new Label();
            v.Text = "—";
            v.AutoSize = false;
            v.TextAlign = ContentAlignment.MiddleRight;
            v.Font = Pal.FontUI(18F, FontStyle.Bold);
            v.ForeColor = Pal.Text;
            v.BackColor = Color.Transparent;
            v.Cursor = Cursors.Hand;
            c.Controls.Add(v);

            int idx = i;
            EventHandler click = delegate { KpiClick(idx); };
            EventHandler enter = delegate { KpiHover(c); };
            EventHandler leave = delegate { KpiHover(c); };
            c.Click += click;
            c.MouseEnter += enter;
            c.MouseLeave += leave;
            n.Click += click;
            n.MouseEnter += enter;
            n.MouseLeave += leave;
            v.Click += click;
            v.MouseEnter += enter;
            v.MouseLeave += leave;

            kpiName[i] = n;
            kpiValue[i] = v;
            kpiCard[i] = c;
        }

        void KpiHover(Panel c)
        {
            bool inside = c.RectangleToScreen(c.ClientRectangle).Contains(Cursor.Position);
            bool cur = c.Tag is bool && (bool)c.Tag;
            if (cur == inside) return;
            c.Tag = inside;
            c.BackColor = inside ? Pal.Hover : Pal.Card;
            c.Invalidate();
        }

        void KpiClick(int i)
        {
            if (i == 3)
            {
                SwitchTab(2);
                lblStatus.Text = "健康评分按严重 / 错误 / 警告的加权占比折算（0~100，越高越健康），明细见「分类统计」。";
                return;
            }
            SwitchTab(0);
            if (cboLv != null)
            {
                int want = i == 0 ? 0 : (i == 1 ? 1 : 2);
                if (cboLv.SelectedIndex != want) cboLv.SelectedIndex = want;
                else ApplyEventFilter();
            }
            if (i == 0) lblStatus.Text = "已跳到「事件明细」并清空级别筛选，共 " + viewEvents.Count + " 条；点列头可切换排序。";
            else if (i == 1) lblStatus.Text = "已跳到「事件明细」，只显示严重 / 错误级别，共 " + viewEvents.Count + " 条。";
            else lblStatus.Text = "已跳到「事件明细」，只显示警告级别，共 " + viewEvents.Count + " 条。";
        }

        // 白卡片：圆角 10 + 1px 浅边；Tag 为 true 时描边换成主色（KPI 悬停高亮）
        static Panel Card()
        {
            Panel p = new Panel();
            p.BackColor = Pal.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                Panel self = (Panel)s;
                bool hot = self.Tag is bool && (bool)self.Tag;
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (System.Drawing.Drawing2D.GraphicsPath gp = RoundRect(new Rectangle(0, 0, self.Width - 1, self.Height - 1), CardRadius))
                {
                    using (SolidBrush b = new SolidBrush(self.BackColor)) e.Graphics.FillPath(b, gp);
                    using (Pen pen = new Pen(hot ? Pal.Primary : Pal.Line))
                        e.Graphics.DrawPath(pen, gp);
                }
            };
            p.Resize += delegate { SetRoundRegion(p, CardRadius); };
            SetRoundRegion(p, CardRadius);
            return p;
        }

        // 圆角矩形路径：卡片描边与圆角裁剪共用
        static System.Drawing.Drawing2D.GraphicsPath RoundRect(Rectangle r, int radius)
        {
            System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath();
            if (r.Width <= 0 || r.Height <= 0)
            {
                p.AddRectangle(new Rectangle(r.X, r.Y, 1, 1));
                return p;
            }
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // 圆角裁剪：避免子控件（表格 / 文本框）的直角盖住卡片圆角
        static void SetRoundRegion(Control c, int radius)
        {
            if (c.Width <= 0 || c.Height <= 0) return;
            using (System.Drawing.Drawing2D.GraphicsPath p = RoundRect(new Rectangle(0, 0, c.Width, c.Height), radius))
            {
                Region old = c.Region;
                c.Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        static Button Btn(string text, bool primary)
        {
            Button b = new Button();
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = Pal.Line;
            b.BackColor = primary ? Pal.Primary : Pal.Card;
            b.ForeColor = primary ? Color.White : Pal.Text;
            b.Font = Pal.FontUI(9F, FontStyle.Regular);
            b.Cursor = Cursors.Hand;
            b.UseVisualStyleBackColor = false;
            return b;
        }

        static DataGridViewTextBoxColumn Col(string name, float weight)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = name;
            c.FillWeight = weight;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            return c;
        }

        static DataGridView MakeGrid()
        {
            DataGridView gv = new DataGridView();
            gv.AllowUserToAddRows = false;
            gv.AllowUserToDeleteRows = false;
            gv.AllowUserToResizeRows = false;
            gv.ReadOnly = true;
            gv.RowHeadersVisible = false;
            gv.BorderStyle = BorderStyle.None;
            gv.BackgroundColor = Pal.Card;
            gv.GridColor = Pal.LineSoft;
            gv.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;   // 只留行分隔线，去掉 3D 竖线
            gv.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            gv.EnableHeadersVisualStyles = false;
            gv.ColumnHeadersHeight = 38;
            gv.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            gv.ColumnHeadersDefaultCellStyle.BackColor = Pal.CardAlt;
            gv.ColumnHeadersDefaultCellStyle.ForeColor = Pal.Sub;
            gv.ColumnHeadersDefaultCellStyle.SelectionBackColor = Pal.CardAlt;
            gv.ColumnHeadersDefaultCellStyle.SelectionForeColor = Pal.Sub;
            gv.ColumnHeadersDefaultCellStyle.Font = Pal.FontUI(9F, FontStyle.Bold);
            gv.DefaultCellStyle.BackColor = Pal.Card;
            gv.DefaultCellStyle.ForeColor = Pal.Text;
            gv.DefaultCellStyle.SelectionBackColor = Pal.Sel;
            gv.DefaultCellStyle.SelectionForeColor = Pal.Text;
            gv.DefaultCellStyle.Font = Pal.FontUI(9F, FontStyle.Regular);
            gv.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
            // 斑马纹：奇数行用 RowAlt（须在建行之前设置才会生效）
            gv.AlternatingRowsDefaultCellStyle.BackColor = Pal.RowAlt;
            gv.AlternatingRowsDefaultCellStyle.ForeColor = Pal.Text;
            gv.AlternatingRowsDefaultCellStyle.SelectionBackColor = Pal.Sel;
            gv.AlternatingRowsDefaultCellStyle.SelectionForeColor = Pal.Text;
            gv.RowTemplate.Height = 32;
            gv.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            gv.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            gv.MultiSelect = false;
            gv.Dock = DockStyle.Fill;
            gv.Visible = false;
            return gv;
        }

        void GridFormat(object sender, DataGridViewCellFormattingEventArgs e)
        {
            DataGridView gv = (DataGridView)sender;
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (gv.Columns[e.ColumnIndex].HeaderText != "级别") return;
            string lv = e.Value == null ? "" : e.Value.ToString();
            if (lv == "严重" || lv == "错误") e.CellStyle.ForeColor = Pal.Danger;
            else if (lv == "警告") e.CellStyle.ForeColor = Pal.Warn;
            else e.CellStyle.ForeColor = Pal.Sub;
        }

        // ─────────── 布局 ───────────
        void LayoutAll()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w < 600 || h < 400) return;
            int x = Pad, cw = w - Pad * 2;
            int y = Pad;

            // 页头横带（高 74：标题 + 一行说明 + 右侧健康徽标）
            pnlHeader.SetBounds(x, y, cw, 74);
            lblTitle.Location = new Point(20, 12);
            lblSub.SetBounds(20, 44, cw - 226, 20);
            lblChip.SetBounds(cw - 188, 20, 168, 34);
            y += 74 + Gap;

            // 工具栏：一行放完
            pnlBar.SetBounds(x, y, cw, 46);
            int bx = 12;
            cboDays.SetBounds(bx, 9, 104, 26); bx += 104 + 8;
            btnCollect.SetBounds(bx, 8, 112, 30); bx += 112 + 8;
            btnParse.SetBounds(bx, 8, 120, 30); bx += 120 + 8;
            btnRefresh.SetBounds(bx, 8, 56, 30); bx += 56 + 8;
            btnOpenData.SetBounds(bx, 8, 76, 30); bx += 76 + 8;
            btnBrowser.SetBounds(bx, 8, 136, 30); bx += 136 + 8;
            btnClean.SetBounds(bx, 8, 88, 30);
            lblDataInfo.SetBounds(cw - 220, 12, 208, 20);
            y += 46 + Gap;

            // KPI 指标卡：四张独立白圆角卡片，卡片间距 12（与共享管家的统计卡一致）
            int kg = Gap;
            int kw = (cw - kg * 3) / 4;
            for (int i = 0; i < 4; i++)
            {
                Panel c = kpiCard[i];
                c.SetBounds(x + i * (kw + kg), y, kw, 54);
                kpiName[i].SetBounds(16, 6, kw - 32, 18);
                kpiValue[i].SetBounds(16, 22, kw - 32, 26);
            }
            y += 54 + Gap;

            int tw = 0;
            for (int i = 0; i < 4; i++)
            {
                Size sz = TextRenderer.MeasureText(tab[i].Text, tab[i].Font);
                tab[i].SetBounds(x + tw, y, sz.Width + 32, 32);
                tw += sz.Width + 32 + 4;
            }
            cboLv.SetBounds(x + cw - 144, y + 3, 144, 26);
            lblLv.SetBounds(x + cw - 144 - 70, y + 7, 64, 20);
            y += 32 + 8;

            // 表格区吃掉全部剩余高度，详情框收到 92
            int statusH = 20;
            int detailH = 92;
            int bodyH = h - y - detailH - Gap - statusH - Pad;
            if (bodyH < 140) bodyH = 140;
            pnlBody.SetBounds(x, y, cw, bodyH);
            foreach (Control c in pnlBody.Controls) c.SetBounds(1, 1, cw - 2, bodyH - 2);
            y += bodyH + Gap;

            pnlDetail.SetBounds(x, y, cw, detailH);
            // 详情卡右侧固定一个「诊断与修复建议」按钮，文本框让出它的宽度
            btnAdvice.SetBounds(cw - 14 - 132, (detailH - 30) / 2, 132, 30);
            txtDetail.SetBounds(14, 8, cw - 28 - 144, detailH - 16);
            y += detailH + 4;

            pnlStatus.SetBounds(x, y, cw, statusH);
            lblStatus.SetBounds(2, 0, cw - 4, statusH);

            for (int i = 0; i < 4; i++) StyleTab(i);
        }

        void StyleTab(int i)
        {
            bool on = (i == activeTab);
            tab[i].BackColor = on ? Pal.Sel : Pal.Card;          // 白卡片 / 选中淡金底
            tab[i].FlatAppearance.BorderSize = 1;
            tab[i].FlatAppearance.BorderColor = Pal.Line;        // 1px 浅灰边
            tab[i].ForeColor = on ? Pal.PrimaryDeep : Pal.Sub;
            tab[i].Font = Pal.FontUI(9.5F, on ? FontStyle.Bold : FontStyle.Regular);
            tab[i].Invalidate();
        }

        void SwitchTab(int idx)
        {
            activeTab = idx;
            gvEvents.Visible = idx == 0;
            gvGroups.Visible = idx == 1;
            gvCats.Visible = idx == 2;
            gvInfo.Visible = idx == 3;
            if (btnAdvice != null) btnAdvice.Visible = idx == 0;
            for (int i = 0; i < 4; i++) StyleTab(i);
            RefreshDetail();
        }

        // 详情框内容跟随当前分段：表格页显示选中行，说明页显示该页的说明文字
        // 把「主要问题」浓缩成一行附在说明后面，页头就不必单独占一行
        string ScoreTail()
        {
            List<string> tips = lblScore == null ? null : (lblScore.Tag as List<string>);
            if (tips == null || tips.Count == 0) return "";
            string s = string.Join("　", tips.ToArray());
            if (s.Length > 60) s = s.Substring(0, 60) + "…";
            return "　|　主要问题：" + s;
        }

        void RefreshDetail()
        {
            int idx = activeTab;
            if (idx == 0) ShowEventDetail();
            else if (idx == 1) ShowGroupDetail();
            else if (idx == 3) txtDetail.Text = "系统信息在本机实时读取：操作系统与版本取自注册表 CurrentVersion，启动时间 / CPU / 内存 / 主板 / BIOS 取自 WMI（拿不到的字段留空）。";
            else txtDetail.Text = "分类统计按内置规则归类（蓝屏崩溃 / 磁盘 / 硬件 / 驱动 / 网络 / 服务 / 更新 / 应用 / 其他），处理建议为内置排查指引。";
        }

        // ─────────── 数据目录（默认 exe\data，可被 data\logview_dir.txt 覆盖）───────────
        void InitDataDir()
        {
            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            string def = Path.Combine(exeDir, "data");
            string cfg = Path.Combine(def, "logview_dir.txt");
            string dir = "";
            if (File.Exists(cfg))
            {
                try { dir = File.ReadAllText(cfg, Encoding.UTF8).Trim(); }
                catch { dir = ""; }
            }
            if (dir.Length == 0 || !Directory.Exists(dir)) dir = def;
            try { Directory.CreateDirectory(dir); }
            catch
            {
                // exe 所在目录不可写时退回临时目录，保证开箱可用
                dir = Path.Combine(Path.GetTempPath(), "OpsMaster-data");
                try { Directory.CreateDirectory(dir); } catch { }
            }
            dataDir = dir;
        }

        string LatestPath() { return Path.Combine(dataDir, "latest.js"); }

        // ─────────── 数据加载 ───────────
        void LoadData()
        {
            string latest = LatestPath();
            if (!File.Exists(latest))
            {
                ClearAll();
                lblStatus.Text = "点【采集并分析】即开始采集本机系统/应用日志（结果写入 " + latest + "）。";
                lblSub.Text = "LogSentry   ·   系统日志与蓝屏诊断台 · 数据目录：" + dataDir;
                return;
            }
            try
            {
                string raw = File.ReadAllText(latest, Encoding.UTF8);
                int i = raw.IndexOf('{');
                if (i < 0) throw new Exception("数据文件格式不对");
                string json = raw.Substring(i).TrimEnd().TrimEnd(';');
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 64 * 1024 * 1024;
                data = ser.Deserialize<Dictionary<string, object>>(json);
                Bind();
                lblStatus.Text = "数据文件：" + latest + "   ·   采集时间 " + File.GetLastWriteTime(latest).ToString("yyyy-MM-dd HH:mm:ss");
                lblDataInfo.Text = "数据更新：" + File.GetLastWriteTime(latest).ToString("MM-dd HH:mm:ss");
            }
            catch (Exception ex)
            {
                ClearAll();
                lblStatus.Text = "读取数据失败：" + ex.Message + "（可重新点【采集并分析】生成新数据）";
            }
        }

        void ClearAll()
        {
            for (int i = 0; i < 4; i++) kpiValue[i].Text = "—";
            allEvents.Clear();
            viewEvents.Clear();
            gvEvents.Rows.Clear();
            gvGroups.Rows.Clear();
            gvCats.Rows.Clear();
            gvInfo.Rows.Clear();
            txtDetail.Text = "";
            lblChip.Text = "无数据";
            lblChip.ForeColor = Pal.PrimaryDeep;
            lblScore.Text = "";
            lblDataInfo.Text = "";
        }

        static Dictionary<string, object> Dict(object o) { return LogJson.Dict(o); }
        static object[] Arr(object o) { return LogJson.Arr(o); }
        static string Str(object d, string key) { return LogJson.Str(d, key); }
        static int Int(object d, string key) { return LogJson.Int(d, key); }

        void Bind()
        {
            Dictionary<string, object> counts = Dict(data.ContainsKey("counts") ? data["counts"] : null);
            Dictionary<string, object> health = Dict(data.ContainsKey("health") ? data["health"] : null);
            Dictionary<string, object> meta = Dict(data.ContainsKey("meta") ? data["meta"] : null);

            int total = counts != null ? Int(counts, "total") : 0;
            int crit = counts != null ? Int(counts, "critical") : 0;
            int err = counts != null ? Int(counts, "error") : 0;
            int warn = counts != null ? Int(counts, "warning") : 0;
            int noise = counts != null ? Int(counts, "noise") : 0;

            kpiValue[0].Text = total.ToString();
            kpiValue[1].Text = (crit + err).ToString();
            kpiValue[1].ForeColor = (crit + err) > 0 ? Pal.Danger : Pal.Text;
            kpiValue[2].Text = warn.ToString();
            kpiValue[2].ForeColor = warn > 0 ? Pal.Warn : Pal.Text;
            string score = health != null ? Str(health, "score") : "";
            string level = health != null ? Str(health, "level") : "";
            kpiValue[3].Text = score.Length > 0 ? score : "—";
            kpiValue[3].ForeColor = Pal.Primary;

            lblChip.Text = level.Length > 0 ? ("健康 " + score + " · " + level) : "已采集";
            lblChip.ForeColor = HealthColor(score);
            if (health != null)
            {
                List<string> tips = new List<string>();
                object[] findings = Arr(health.ContainsKey("findings") ? health["findings"] : null);
                if (findings != null)
                    foreach (object f in findings)
                    {
                        string t = Str(f, "title");
                        if (t.Length > 0) tips.Add(t);
                    }
                lblScore.Text = tips.Count > 0 ? ("主要问题：" + string.Join("　", tips.ToArray())) : "未发现明显问题";
                lblScore.Tag = tips;
            }

            if (meta != null)
                lblSub.Text = "LogSentry   ·   系统日志与蓝屏诊断台 · " + Str(meta, "os") + " · 采集于 " + Str(meta, "generatedAt") + ScoreTail();

            // 事件明细（先全量入内存，再由级别筛选 + 排序决定显示）
            allEvents.Clear();
            object[] events = Arr(data.ContainsKey("events") ? data["events"] : null);
            if (events != null)
                foreach (object e in events)
                {
                    Dictionary<string, object> m = e as Dictionary<string, object>;
                    if (m != null) allEvents.Add(m);
                }
            ApplyEventFilter();
            lblStatus.Text = "共 " + allEvents.Count + " 条事件（最近 " + (meta != null ? Str(meta, "days") : "?") +
                             " 天），当前显示 " + viewEvents.Count + " 条；噪音 " + noise + " 条已单列。点列头可排序。";

            // 问题分组
            gvGroups.Rows.Clear();
            object[] groups = Arr(data.ContainsKey("groups") ? data["groups"] : null);
            if (groups != null)
                foreach (object g in groups)
                    gvGroups.Rows.Add(
                        Str(g, "count"), Str(g, "lvName"),
                        Str(g, "pc").Length > 0 ? Str(g, "pc") : Str(g, "p"),
                        Str(g, "id"), Str(g, "catName"),
                        Str(g, "first"), Str(g, "last"), Str(g, "advice"));

            // 分类统计
            gvCats.Rows.Clear();
            object[] cats = Arr(data.ContainsKey("categories") ? data["categories"] : null);
            if (cats != null)
                foreach (object c in cats)
                    gvCats.Rows.Add(Str(c, "name"), Str(c, "count"), LevelName(Str(c, "level")), Str(c, "advice"));

            // 系统信息
            gvInfo.Rows.Clear();
            if (meta != null)
            {
                string[,] map = new string[,] {
                    {"计算机名","computer"},{"当前用户","user"},{"操作系统","os"},{"版本 / 内部版本","version"},
                    {"安装日期","installDate"},{"上次启动","bootTime"},{"已运行","uptime"},
                    {"CPU","cpu"},{"核心 / 线程","cores"},{"内存","ramGB"},{"内存条","ramSlots"},
                    {"显卡","gpu"},{"主板","board"},{"BIOS","bios"},{"页面文件","pageFile"},{"转储设置","dumpEnabled"}
                };
                gvInfo.Rows.Add("采集时间", Str(meta, "generatedAt"));
                gvInfo.Rows.Add("统计范围", "最近 " + Str(meta, "days") + " 天");
                for (int i = 0; i < map.GetLength(0); i++)
                {
                    string v = Str(meta, map[i, 1]);
                    if (map[i, 1] == "ramGB" && v.Length > 0) v = v + " GB";
                    if (map[i, 1] == "cores") v = Str(meta, "cores") + " 核 / " + Str(meta, "threads") + " 线程";
                    if (v.Length > 0) gvInfo.Rows.Add(map[i, 0], v);
                }
            }
            gvInfo.Rows.Add("数据文件", LatestPath());
            gvInfo.Rows.Add("健康评分", score + "（" + level + "）");
            RefreshDetail();
        }

        Color HealthColor(string score)
        {
            int v;
            if (!int.TryParse(score, out v)) return Pal.PrimaryDeep;
            if (v >= 75) return Pal.PrimaryDeep;   // 胶囊默认字色：深金色（淡金底上更协调）
            if (v >= 60) return Pal.Warn;
            return Pal.Danger;
        }

        static string LevelName(string lv)
        {
            if (lv == "critical") return "严重";
            if (lv == "error") return "错误";
            if (lv == "warn" || lv == "warning") return "警告";
            if (lv == "info") return "提示";
            return lv;
        }

        // ─────────── 事件明细：筛选 + 排序 ───────────
        void ApplyEventFilter()
        {
            viewEvents.Clear();
            int mode = cboLv == null ? 0 : cboLv.SelectedIndex;
            for (int i = 0; i < allEvents.Count; i++)
            {
                Dictionary<string, object> e = allEvents[i];
                string lv = Str(e, "lv");
                if (mode == 1 && lv != "critical" && lv != "error") continue;
                if (mode == 2 && lv != "warn" && lv != "warning") continue;
                viewEvents.Add(e);
            }
            SortEventList();
            FillEventGrid();
        }

        void SortEventsBy(int col)
        {
            if (col < 0) return;
            if (evSortCol == col) evSortAsc = !evSortAsc;
            else { evSortCol = col; evSortAsc = true; }
            SortEventList();
            FillEventGrid();
        }

        void SortEventList()
        {
            if (evSortCol < 0) return;
            int col = evSortCol;
            viewEvents.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                int r = CompareEvent(a, b, col);
                return evSortAsc ? r : -r;
            });
        }

        static int CompareEvent(Dictionary<string, object> a, Dictionary<string, object> b, int col)
        {
            if (col == 3) return Int(a, "id").CompareTo(Int(b, "id"));   // 事件 ID 按数字比
            return string.Compare(EventCell(a, col), EventCell(b, col), StringComparison.OrdinalIgnoreCase);
        }

        static string EventCell(Dictionary<string, object> e, int col)
        {
            switch (col)
            {
                case 0: return Str(e, "t");
                case 1: return Str(e, "lvName");
                case 2: { string pc = Str(e, "pc"); return pc.Length > 0 ? pc : Str(e, "p"); }
                case 3: return Str(e, "id");
                case 4: return Str(e, "catName");
                default: return Str(e, "msg");
            }
        }

        void FillEventGrid()
        {
            gvEvents.SuspendLayout();
            gvEvents.Rows.Clear();
            for (int i = 0; i < viewEvents.Count; i++)
            {
                Dictionary<string, object> e = viewEvents[i];
                string msg = Str(e, "msg");
                if (msg.Length > 120) msg = msg.Substring(0, 120) + "…";
                gvEvents.Rows.Add(Str(e, "t"), Str(e, "lvName"), EventCell(e, 2), Str(e, "id"), Str(e, "catName"), msg);
            }
            for (int i = 0; i < gvEvents.Columns.Count; i++)
            {
                // 列头箭头提示当前排序列与方向
                if (i == evSortCol)
                    gvEvents.Columns[i].HeaderCell.SortGlyphDirection = evSortAsc ? SortOrder.Ascending : SortOrder.Descending;
                else
                    gvEvents.Columns[i].HeaderCell.SortGlyphDirection = SortOrder.None;
            }
            gvEvents.ResumeLayout();
        }

        void ShowEventDetail()
        {
            if (gvEvents.SelectedRows.Count == 0) { txtDetail.Text = "选中上方任意一条事件，这里显示完整消息（双击任意一条查看诊断与修复建议）。"; return; }
            int i = gvEvents.SelectedRows[0].Index;
            if (i < 0 || i >= viewEvents.Count) return;
            Dictionary<string, object> e = viewEvents[i];
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("【" + Str(e, "lvName") + "】" + Str(e, "t") + "　来源：" + Str(e, "pc") + "（" + Str(e, "p") + "）　事件 ID：" + Str(e, "id") + "　日志：" + Str(e, "log") + "　类别：" + Str(e, "catName"));
            sb.AppendLine();
            sb.AppendLine(Str(e, "msg"));
            txtDetail.Text = sb.ToString();
            txtDetail.SelectionStart = 0;
            txtDetail.ScrollToCaret();
        }

        // ─────────── 诊断与修复建议 ───────────
        // 行索引 → viewEvents 索引：FillEventGrid 与 viewEvents 同序，排序/筛选后依然一一对应
        LogItem EventAtRow(int row)
        {
            if (row < 0 || row >= viewEvents.Count) return null;
            Dictionary<string, object> e = viewEvents[row];
            LogItem it = new LogItem();
            it.T = Str(e, "t");
            it.Lv = Str(e, "lv");
            it.P = Str(e, "p");
            it.Log = Str(e, "log");
            it.Msg = Str(e, "msg");
            it.Id = Int(e, "id");
            it.Cat = Str(e, "catName");
            if (it.Cat.Length == 0) it.Cat = LogSentinel.Classify(it.P, it.Id, it.Log, it.Msg);
            return it;
        }

        void OpenAdviceAt(int row)
        {
            LogItem it = EventAtRow(row);
            if (it == null) return;
            Form owner = FindForm();
            using (AdviceForm f = new AdviceForm(it))
            {
                if (owner != null) f.ShowDialog(owner);
                else f.ShowDialog();
            }
        }

        void OpenAdviceForSelected()
        {
            if (gvEvents.SelectedRows.Count == 0)
            {
                lblStatus.Text = "先在「事件明细」里选中一条事件，再点「诊断与修复建议」（或直接双击该行）。";
                return;
            }
            OpenAdviceAt(gvEvents.SelectedRows[0].Index);
        }

        void ShowGroupDetail()
        {
            if (gvGroups.SelectedRows.Count == 0) { txtDetail.Text = "同一个来源 + 事件 ID 的事件会被归为一组；选中一组查看样本与处理建议。"; return; }
            int i = gvGroups.SelectedRows[0].Index;
            object[] groups = Arr(data != null && data.ContainsKey("groups") ? data["groups"] : null);
            if (groups == null || i < 0 || i >= groups.Length) return;
            Dictionary<string, object> g = groups[i] as Dictionary<string, object>;
            if (g == null) return;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("【" + Str(g, "lvName") + "】" + Str(g, "pc") + "（" + Str(g, "p") + "）事件 ID " + Str(g, "id") +
                          "　共 " + Str(g, "count") + " 次　" + Str(g, "first") + " ~ " + Str(g, "last"));
            sb.AppendLine("类别：" + Str(g, "catName"));
            sb.AppendLine();
            sb.AppendLine("处理建议：" + Str(g, "advice"));
            sb.AppendLine();
            sb.AppendLine("样本：" + Str(g, "sample"));
            txtDetail.Text = sb.ToString();
            txtDetail.SelectionStart = 0;
            txtDetail.ScrollToCaret();
        }

        // ─────────── 动作 ───────────
        void SetBusy(bool b, string msg)
        {
            busy = b;
            btnCollect.Enabled = !b;
            btnParse.Enabled = !b;
            btnRefresh.Enabled = !b;
            btnOpenData.Enabled = !b;
            btnBrowser.Enabled = !b;
            cboDays.Enabled = !b;
            if (cboLv != null) cboLv.Enabled = !b;
            if (!b)
            {
                btnCollect.Text = "采集并分析";
                btnParse.Text = "解析 EVTX 文件…";
            }
            if (msg != null) lblStatus.Text = msg;
        }

        int DaysFromCombo()
        {
            switch (cboDays.SelectedIndex) { case 0: return 1; case 1: return 3; case 2: return 7; case 3: return 30; }
            return 7;
        }

        // 仅供自检：命令行直接跑一次采集（不弹界面），用于验证采集链路是否通
        internal static bool CollectOnce(int days, out string msg, out int count)
        {
            count = 0;
            msg = null;
            string dir = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "data");
            int cnt = 0;
            string err = null;
            List<LogItem> list = LogSentinel.Query(days, out cnt, out err);
            if (err != null) { msg = err; return false; }
            try { LogSentinel.WriteLatest(list, days, dir); }
            catch (Exception ex) { msg = ex.Message; return false; }
            count = cnt;
            msg = "已采集 " + cnt + " 条事件，写入 " + Path.Combine(dir, "latest.js");
            return true;
        }

        void Collect()
        {
            if (busy) return;
            int days = DaysFromCombo();
            string dir = dataDir;
            SetBusy(true, "正在采集最近 " + days + " 天的系统 / 应用日志（约 5~20 秒，请稍候）…");
            btnCollect.Text = "采集中…";
            string taskId = OpsTask.Begin("采集系统日志（最近 " + days + " 天）");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null;
                int cnt = 0;
                try
                {
                    List<LogItem> list = LogSentinel.Query(days, out cnt, out err);
                    if (err == null)
                    {
                        try { LogSentinel.WriteLatest(list, days, dir); }
                        catch (Exception ex) { err = "写入数据文件失败：" + ex.Message; }
                    }
                }
                catch (Exception ex) { err = ex.Message; }
                OpsTask.End(taskId, err == null, err == null ? ("采集 " + cnt + " 条事件") : FirstLine(err));
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        SetBusy(false, null);
                        if (err == null)
                        {
                            LoadData();
                            lblStatus.Text = "采集完成：共 " + cnt + " 条事件（最近 " + days + " 天），已写入 " + LatestPath();
                        }
                        else
                        {
                            lblStatus.Text = "采集失败：" + FirstLine(err);
                            Dlg.Show(this, err, "采集失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    });
                }
                catch { }
            });
        }

        static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int i = s.IndexOf('\n');
            string line = i < 0 ? s : s.Substring(0, i);
            line = line.Trim();
            if (line.Length > 200) line = line.Substring(0, 200) + "…";
            return line;
        }

        void ParseEvtx()
        {
            if (busy) return;
            string file;
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = @"选择要解析的 .evtx 文件（一般在 C:\Windows\System32\winevt\Logs）";
                ofd.Filter = "事件日志 (*.evtx)|*.evtx|所有文件 (*.*)|*.*";
                try { ofd.InitialDirectory = @"C:\Windows\System32\winevt\Logs"; }
                catch { }
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                file = ofd.FileName;
            }
            string target = file;
            string dir = dataDir;
            SetBusy(true, "正在解析 " + Path.GetFileName(target) + " …（大文件可能需要十几秒）");
            btnParse.Text = "解析中…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = null;
                string outFile = null;
                int total = 0;
                try { outFile = LogSentinel.ParseEvtx(target, dir, out total, out err); }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        SetBusy(false, null);
                        if (err == null && outFile != null)
                        {
                            lblStatus.Text = "解析完成：共 " + total + " 条记录，摘要已写入 " + outFile;
                            try { Process.Start(outFile); }
                            catch (Exception ex2) { Dlg.Show(this, "摘要已生成但打开失败：\r\n" + outFile + "\r\n\r\n" + ex2.Message, "解析 EVTX", MessageBoxButtons.OK, MessageBoxIcon.Information); }
                        }
                        else
                        {
                            lblStatus.Text = "解析失败：" + FirstLine(err);
                            Dlg.Show(this, err, "解析 EVTX", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    });
                }
                catch { }
            });
        }

        void OpenDataDir()
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                Process.Start("explorer.exe", "\"" + dataDir + "\"");
                lblStatus.Text = "数据目录：" + dataDir + "（latest.js 为采集数据，analysis_*.txt 为 EVTX 解析摘要，日志哨兵.html 为完整报告）";
            }
            catch (Exception ex)
            {
                Dlg.Show(this, "打开数据目录失败：" + ex.Message + "\r\n\r\n" + dataDir, "数据目录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // 清理采集数据：可选删除 latest.js / 历史报告 / EVTX 摘要 / 导出 CSV，并显示占用空间
        void CleanData()
        {
            List<string> files = new List<string>();
            try
            {
                if (Directory.Exists(dataDir))
                {
                    foreach (string f in Directory.GetFiles(dataDir))
                    {
                        string name = Path.GetFileName(f);
                        string ext = Path.GetExtension(f).ToLower();
                        if (name == "latest.js" || name == "日志哨兵.html" || name == "logsentry_report.html"
                            || (name.StartsWith("analysis_") && ext == ".txt")
                            || ext == ".csv")
                            files.Add(f);
                    }
                }
            }
            catch (Exception ex)
            {
                Dlg.Show(this, "读取数据目录失败：" + ex.Message, "清理日志数据", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (files.Count == 0)
            {
                Dlg.Show(this, "数据目录里没有可清理的采集数据。\r\n\r\n" + dataDir, "清理日志数据",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            files.Sort(delegate(string a, string b) { return File.GetLastWriteTime(b).CompareTo(File.GetLastWriteTime(a)); });

            long total = 0;
            List<string[]> rows = new List<string[]>();
            foreach (string f in files)
            {
                long len = 0;
                try { len = new FileInfo(f).Length; } catch { }
                total += len;
                string kind = Path.GetFileName(f) == "latest.js" ? "采集数据"
                    : (Path.GetExtension(f).ToLower() == ".html" ? "HTML 报告"
                        : (Path.GetExtension(f).ToLower() == ".csv" ? "导出 CSV" : "EVTX 摘要"));
                rows.Add(new string[] {
                    Path.GetFileName(f), kind, OpsEnv.SizeText(len),
                    File.GetLastWriteTime(f).ToString("yyyy-MM-dd HH:mm") });
            }

            List<int> pick;
            using (OpsPickForm f = new OpsPickForm("清理日志数据",
                "共 " + files.Count + " 个文件，合计 " + OpsEnv.SizeText(total) + "；取消勾选要保留的文件后点「删除选中」",
                "删除选中",
                new string[] { "文件", "类型", "大小", "修改时间" },
                new int[] { 260, 110, 96, 140 }, rows))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                pick = f.CheckedIndexes;
            }

            int okn = 0;
            List<string> fails = new List<string>();
            foreach (int i in pick)
            {
                try
                {
                    File.Delete(files[i]);
                    okn++;
                    OpsAudit.Write("日志", "清理日志数据", Path.GetFileName(files[i]), true, "");
                }
                catch (Exception ex) { fails.Add(Path.GetFileName(files[i]) + "（" + ex.Message + "）"); }
            }

            string msg = "已删除 " + okn + " 个文件，释放约 " + OpsEnv.SizeText(total) + "。";
            if (fails.Count > 0) msg += "\r\n\r\n以下文件未能删除：\r\n· " + string.Join("\r\n· ", fails.ToArray());
            Dlg.Show(this, msg, "清理完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadData();
            lblStatus.Text = "已清理日志数据：" + okn + " 个文件";
        }

        void OpenInBrowser()
        {
            if (data == null)
            {
                Dlg.Show(this, "还没有采集数据：先点【采集并分析】，再打开完整报告。", "打开报告", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                string html = Path.Combine(dataDir, "日志哨兵.html");
                string text = LogSentinel.BuildHtml(data);
                File.WriteAllText(html, text, new UTF8Encoding(true));
                Process.Start(html);
                lblStatus.Text = "已生成并用默认浏览器打开：" + html;
            }
            catch (Exception ex)
            {
                Dlg.Show(this, "生成 / 打开报告失败：" + ex.Message, "打开报告", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    // ── 一条采集到的事件 ──
    //    public 是为了让 AdviceForm / LogAdvice 的公开签名能直接引用（同一程序集内使用）
    public sealed class LogItem
    {
        internal string T = "";
        internal string Lv = "error";
        internal string P = "";
        internal string Log = "System";
        internal string Msg = "";
        internal string Cat = "其他";
        internal int Id;

        internal string LvName { get { return LogSentinel.LvNameOf(Lv); } }
    }

    // ── JavaScriptSerializer 取值小工具（数组可能是 object[] / ArrayList 等）──
    internal static class LogJson
    {
        internal static Dictionary<string, object> Dict(object o) { return o as Dictionary<string, object>; }

        internal static object[] Arr(object o)
        {
            if (o == null) return null;
            object[] a = o as object[];
            if (a != null) return a;
            if (o is string) return null;
            System.Collections.IEnumerable en = o as System.Collections.IEnumerable;
            if (en == null) return null;
            List<object> l = new List<object>();
            foreach (object x in en) l.Add(x);
            return l.ToArray();
        }

        internal static string Str(object d, string key)
        {
            Dictionary<string, object> m = d as Dictionary<string, object>;
            if (m == null || !m.ContainsKey(key) || m[key] == null) return "";
            return Convert.ToString(m[key]);
        }

        internal static int Int(object d, string key)
        {
            int v;
            if (int.TryParse(Str(d, key), out v)) return v;
            return 0;
        }
    }

    // ── 内置采集 / 解析 / 报告生成（不依赖任何外部脚本与目录）──
    internal static class LogSentinel
    {
        internal const int MaxEvents = 1500;        // 一次采集最多保留多少条
        internal const int MaxScanRecords = 50000;  // 解析 evtx 最多扫描多少条
        internal const int DetailRecords = 200;     // 解析报告里保留的明细条数

        internal static string LvNameOf(string lv)
        {
            if (lv == "critical") return "严重";
            if (lv == "error") return "错误";
            if (lv == "warn" || lv == "warning") return "警告";
            if (lv == "info") return "提示";
            return lv;
        }

        static int LvRank(string lv)
        {
            if (lv == "critical") return 3;
            if (lv == "error") return 2;
            if (lv == "warn" || lv == "warning") return 1;
            return 0;
        }

        static string NormalizeLv(string lv)
        {
            string s = (lv == null ? "" : lv).Trim().ToLowerInvariant();
            if (s == "critical") return "critical";
            if (s == "error") return "error";
            if (s == "warn" || s == "warning") return "warn";
            return "warn";
        }

        // ═══════════ 一、采集（内嵌 PowerShell + Get-WinEvent）═══════════
        internal static List<LogItem> Query(int days, out int count, out string err)
        {
            count = 0;
            err = null;
            List<LogItem> list = new List<LogItem>();
            string outFile = Path.Combine(Path.GetTempPath(), "opsmaster-log-" + Guid.NewGuid().ToString("N") + ".json");
            string errFile = outFile + ".err";
            string script = BuildScript(days, MaxEvents, outFile, errFile);
            string so, se;
            int code;
            string runErr = RunPs(script, out so, out se, out code);
            if (runErr != null) { err = runErr; return list; }

            string raw = "";
            try { if (File.Exists(outFile)) raw = File.ReadAllText(outFile, Encoding.UTF8); }
            catch (Exception ex) { err = "读取采集结果失败：" + ex.Message; }
            try { if (File.Exists(outFile)) File.Delete(outFile); } catch { }

            // 读取失败原因走独立文件（UTF-8），避免依赖控制台代码页
            List<string> psErr = ReadLines(errFile);
            try { if (File.Exists(errFile)) File.Delete(errFile); } catch { }
            if (err != null) return list;

            if (raw.Trim().Length == 0)
            {
                err = PsNoData(so, se, code);
                return list;
            }

            string parseErr;
            list = ParseItems(raw, out parseErr);
            if (parseErr != null) { err = parseErr; return list; }

            // 时间倒序（字符串 yyyy-MM-dd HH:mm:ss 可直接比较），只留最近 MaxEvents 条
            list.Sort(delegate(LogItem a, LogItem b) { return string.Compare(b.T, a.T, StringComparison.Ordinal); });
            if (list.Count > MaxEvents) list.RemoveRange(MaxEvents, list.Count - MaxEvents);
            count = list.Count;
            if (count == 0) err = PsEmpty(psErr);
            return list;
        }

        static List<LogItem> ParseItems(string raw, out string err)
        {
            err = null;
            List<LogItem> list = new List<LogItem>();
            string text = raw == null ? "" : raw.Trim();
            if (text.Length == 0 || text == "null") return list;

            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 64 * 1024 * 1024;
            List<object> nodes = new List<object>();
            try
            {
                if (text[0] == '[')
                {
                    object[] a = LogJson.Arr(ser.Deserialize<object>(text));
                    if (a != null) nodes.AddRange(a);
                }
                else if (text[0] == '{')
                {
                    // PS 5.1 对单元素数组会退化成对象；逐行输出时按行兜底
                    string[] lines = text.Split(new char[] { '\n' });
                    int cnt = 0;
                    foreach (string ln in lines) if (ln.Trim().Length > 0) cnt++;
                    if (cnt > 1)
                    {
                        foreach (string ln in lines)
                        {
                            string l2 = ln.Trim().TrimEnd(',');
                            if (l2.Length == 0 || l2[0] != '{') continue;
                            object p = ser.Deserialize<object>(l2);
                            if (p != null) nodes.Add(p);
                        }
                    }
                    else
                    {
                        nodes.Add(ser.Deserialize<object>(text));
                    }
                }
                else
                {
                    err = "采集结果不是有效的 JSON 文本。";
                    return list;
                }
            }
            catch (Exception ex)
            {
                err = "解析采集结果失败：" + ex.Message;
                return list;
            }

            foreach (object o in nodes)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null) continue;
                LogItem it = new LogItem();
                it.T = LogJson.Str(d, "t");
                it.Lv = NormalizeLv(LogJson.Str(d, "lv"));
                it.P = LogJson.Str(d, "p");
                it.Log = LogJson.Str(d, "log");
                it.Msg = LogJson.Str(d, "msg");
                int id;
                if (int.TryParse(LogJson.Str(d, "id"), out id)) it.Id = id;
                it.Cat = Classify(it.P, it.Id, it.Log, it.Msg);
                list.Add(it);
            }
            return list;
        }

        // 内嵌脚本：只用 Get-WinEvent，结果写临时 JSON（UTF-8），stdout 只回报条数
        static string BuildScript(int days, int max, string outFile, string errFile)
        {
            StringBuilder s = new StringBuilder();
            s.Append("$ErrorActionPreference = 'SilentlyContinue'\r\n");
            s.Append("$ProgressPreference = 'SilentlyContinue'\r\n");
            s.Append("$since = (Get-Date).AddDays(-").Append(days).Append(")\r\n");
            s.Append("$max = ").Append(max).Append("\r\n");
            s.Append("$list = New-Object System.Collections.ArrayList\r\n");
            s.Append("$errs = New-Object System.Collections.ArrayList\r\n");
            s.Append("foreach ($ln in @('System','Application')) {\r\n");
            s.Append("  $ev = @()\r\n");
            s.Append("  try { $ev = @(Get-WinEvent -FilterHashtable @{ LogName = $ln; Level = @(1,2,3); StartTime = $since } -MaxEvents $max -ErrorAction Stop) }\r\n");
            s.Append("  catch { [void]$errs.Add($ln + '：' + $_.Exception.Message) }\r\n");
            s.Append("  foreach ($e in $ev) {\r\n");
            s.Append("    $t = ''\r\n");
            s.Append("    try { if ($null -ne $e.TimeCreated) { $t = $e.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss') } } catch { }\r\n");
            s.Append("    $lv = 'warn'\r\n");
            s.Append("    $lvName = '警告'\r\n");
            s.Append("    try { $n = [int]$e.Level; if ($n -eq 1) { $lv = 'critical'; $lvName = '严重' } elseif ($n -eq 2) { $lv = 'error'; $lvName = '错误' } else { $lv = 'warn'; $lvName = '警告' } } catch { }\r\n");
            s.Append("    $p = ''\r\n");
            s.Append("    try { $p = [string]$e.ProviderName } catch { }\r\n");
            s.Append("    $id = 0\r\n");
            s.Append("    try { $id = [int]$e.Id } catch { }\r\n");
            s.Append("    $msg = ''\r\n");
            s.Append("    try { $msg = [string]$e.Message } catch { }\r\n");
            s.Append("    if ($null -eq $msg) { $msg = '' }\r\n");
            s.Append("    $msg = ($msg -replace '\\s+', ' ').Trim()\r\n");
            s.Append("    if ($msg.Length -gt 500) { $msg = $msg.Substring(0,500) }\r\n");
            s.Append("    [void]$list.Add([pscustomobject]@{ t = $t; lv = $lv; lvName = $lvName; p = $p; id = $id; log = $ln; msg = $msg })\r\n");
            s.Append("  }\r\n");
            s.Append("}\r\n");
            s.Append("$json = '[]'\r\n");
            s.Append("if ($list.Count -eq 1) { $json = '[' + (ConvertTo-Json -InputObject $list[0] -Depth 5 -Compress) + ']' }\r\n");
            s.Append("elseif ($list.Count -gt 1) { $json = ConvertTo-Json -InputObject $list.ToArray() -Depth 5 -Compress }\r\n");
            s.Append("[void][System.IO.File]::WriteAllText('").Append(outFile.Replace("'", "''")).Append("', $json, (New-Object System.Text.UTF8Encoding($false)))\r\n");
            s.Append("[void][System.IO.File]::WriteAllText('").Append(errFile.Replace("'", "''")).Append("', ($errs -join \"`r`n\"), (New-Object System.Text.UTF8Encoding($false)))\r\n");
            s.Append("Write-Output ('COUNT=' + $list.Count)\r\n");
            return s.ToString();
        }

        // 进程内执行（不启动 powershell.exe，避免被杀毒软件拦截）；引擎不可用时回落到子进程
        static string RunPs(string script, out string stdout, out string stderr, out int exitCode)
        {
            string err;
            int code;
            string outp = Ps.Run(script, 180000, out err, out code);
            if (outp == null) return RunPsProc(script, out stdout, out stderr, out exitCode);
            stdout = outp;
            stderr = err == null ? "" : err;
            exitCode = code;
            return null;
        }

        // 兜底：powershell.exe -NoProfile -ExecutionPolicy Bypass -EncodedCommand Base64(UTF16LE)
        static string RunPsProc(string script, out string stdout, out string stderr, out int exitCode)
        {
            stdout = "";
            stderr = "";
            exitCode = -1;
            try
            {
                string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                StringBuilder o = new StringBuilder();
                StringBuilder e = new StringBuilder();
                using (Process p = Process.Start(psi))
                {
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs a) { if (a.Data != null) { lock (o) o.AppendLine(a.Data); } };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs a) { if (a.Data != null) { lock (e) e.AppendLine(a.Data); } };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(180000))
                    {
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(5000); } catch { }
                        return "采集超时：PowerShell 3 分钟内没有返回。可先改用「最近 1 天」再试，或检查系统日志服务（EventLog）是否正常。";
                    }
                    p.WaitForExit();   // 等异步读取把缓冲读完
                    exitCode = p.ExitCode;
                }
                stdout = o.ToString();
                stderr = e.ToString();
                return null;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return "找不到 powershell.exe：本机可能没有 Windows PowerShell，无法采集事件日志。";
            }
            catch (Exception ex)
            {
                return "调用 PowerShell 失败：" + ex.Message;
            }
        }

        static string PsNoData(string so, string se, int code)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("采集失败：PowerShell 没有返回数据（退出码 ").Append(code).Append("）。");
            string detail = FirstUseful(se);
            if (detail.Length == 0) detail = FirstUseful(so);
            if (detail.Length > 0) sb.Append("\r\n\r\n").Append(detail);
            sb.Append("\r\n\r\n建议：右键本程序「以管理员身份运行」后重试（读取 System 日志通常需要管理员权限），或先把统计范围改成「最近 1 天」。");
            return sb.ToString();
        }

        static string PsEmpty(List<string> psErr)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("最近这段时间没有采集到「严重 / 错误 / 警告」级别的系统或应用日志。");
            if (psErr.Count > 0)
            {
                sb.Append("\r\n\r\n读取时出现以下问题：\r\n");
                foreach (string s in psErr) sb.Append("· ").Append(s).Append("\r\n");
                sb.Append("\r\n提示：System 日志通常需要管理员权限才能读取，右键本程序「以管理员身份运行」可读到全部日志；Application 日志一般无需权限。");
            }
            return sb.ToString();
        }

        static string FirstUseful(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] lines = s.Split(new char[] { '\r', '\n' });
            foreach (string line in lines)
            {
                string l = line.Trim();
                if (l.Length == 0) continue;
                if (l.Length > 400) l = l.Substring(0, 400) + "…";
                return l;
            }
            return "";
        }

        static List<string> ReadLines(string path)
        {
            List<string> list = new List<string>();
            try
            {
                if (!File.Exists(path)) return list;
                string[] lines = File.ReadAllText(path, Encoding.UTF8).Split(new char[] { '\r', '\n' });
                foreach (string line in lines)
                {
                    string l = line.Trim();
                    if (l.Length > 0) list.Add(l);
                }
            }
            catch { }
            return list;
        }

        // ═══════════ 二、补全结构并写 data\latest.js ═══════════
        internal static string WriteLatest(List<LogItem> evts, int days, string dataDir)
        {
            Dictionary<string, object> payload = BuildPayload(evts, days);
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 64 * 1024 * 1024;
            string json = ser.Serialize(payload);
            if (!Directory.Exists(dataDir)) Directory.CreateDirectory(dataDir);
            string path = Path.Combine(dataDir, "latest.js");
            File.WriteAllText(path, "window.LOGDATA = " + json + ";", new UTF8Encoding(true));
            return path;
        }

        internal static Dictionary<string, object> BuildPayload(List<LogItem> evts, int days)
        {
            int crit = 0, errc = 0, warn = 0;
            foreach (LogItem it in evts)
            {
                if (it.Lv == "critical") crit++;
                else if (it.Lv == "error") errc++;
                else if (it.Lv == "warn") warn++;
            }
            int total = evts.Count;

            Dictionary<string, object> root = new Dictionary<string, object>();
            Dictionary<string, object> counts = new Dictionary<string, object>();
            counts["total"] = total;
            counts["critical"] = crit;
            counts["error"] = errc;
            counts["warning"] = warn;
            counts["noise"] = 0;
            root["counts"] = counts;

            // 分组聚合：同一 ProviderName + EventId 算一组
            Dictionary<string, GroupAgg> gmap = new Dictionary<string, GroupAgg>();
            Dictionary<string, CatAgg> cmap = new Dictionary<string, CatAgg>();
            foreach (LogItem it in evts)
            {
                string key = it.P + "#" + it.Id;
                GroupAgg g;
                if (!gmap.TryGetValue(key, out g))
                {
                    g = new GroupAgg();
                    g.P = it.P;
                    g.Id = it.Id;
                    g.Cat = it.Cat;
                    g.First = it.T;
                    g.Last = it.T;
                    g.Sample = it.Msg;
                    g.Lv = it.Lv;
                    gmap[key] = g;
                }
                g.Count++;
                if (it.T.Length > 0)
                {
                    if (g.First.Length == 0 || string.Compare(it.T, g.First, StringComparison.Ordinal) < 0) g.First = it.T;
                    if (g.Last.Length == 0 || string.Compare(it.T, g.Last, StringComparison.Ordinal) > 0) g.Last = it.T;
                }
                if (LvRank(it.Lv) > LvRank(g.Lv)) g.Lv = it.Lv;
                if (g.Sample.Length == 0) g.Sample = it.Msg;

                CatAgg c;
                if (!cmap.TryGetValue(it.Cat, out c))
                {
                    c = new CatAgg();
                    c.Name = it.Cat;
                    c.Lv = it.Lv;
                    cmap[it.Cat] = c;
                }
                c.Count++;
                if (LvRank(it.Lv) > LvRank(c.Lv)) c.Lv = it.Lv;
            }

            List<GroupAgg> gs = new List<GroupAgg>(gmap.Values);
            gs.Sort(delegate(GroupAgg a, GroupAgg b)
            {
                int r = b.Count.CompareTo(a.Count);
                if (r != 0) return r;
                return string.Compare(b.Last, a.Last, StringComparison.Ordinal);
            });
            List<object> groups = new List<object>();
            int gn = gs.Count > 60 ? 60 : gs.Count;
            for (int i = 0; i < gn; i++)
            {
                GroupAgg g = gs[i];
                Dictionary<string, object> m = new Dictionary<string, object>();
                m["count"] = g.Count;
                m["lvName"] = LvNameOf(g.Lv);
                m["pc"] = Environment.MachineName;
                m["p"] = g.P;
                m["id"] = g.Id;
                m["catName"] = g.Cat;
                m["first"] = g.First;
                m["last"] = g.Last;
                m["advice"] = AdviceOf(g.Cat);
                m["sample"] = Cut(g.Sample, 300);
                groups.Add(m);
            }
            root["groups"] = groups.ToArray();

            List<CatAgg> cs = new List<CatAgg>(cmap.Values);
            cs.Sort(delegate(CatAgg a, CatAgg b) { return b.Count.CompareTo(a.Count); });
            List<object> cats = new List<object>();
            foreach (CatAgg c in cs)
            {
                Dictionary<string, object> m = new Dictionary<string, object>();
                m["name"] = c.Name;
                m["count"] = c.Count;
                m["level"] = c.Lv;
                m["advice"] = AdviceOf(c.Name);
                cats.Add(m);
            }
            root["categories"] = cats.ToArray();

            // 健康评分：扣分制（严重 8 / 错误 3 / 警告 0.5），再按占比收敛到 0~100
            double weighted = crit * 8.0 + errc * 3.0 + warn * 0.5;
            int score = 100;
            if (total > 0)
            {
                double ratio = weighted / (total * 8.0);
                if (ratio > 1.0) ratio = 1.0;
                score = (int)Math.Round(100.0 - ratio * 100.0);
                if (score < 0) score = 0;
                if (score > 100) score = 100;
            }
            string level = score >= 90 ? "优秀" : score >= 75 ? "良好" : score >= 60 ? "一般" : score >= 40 ? "较差" : "危险";
            Dictionary<string, object> health = new Dictionary<string, object>();
            health["score"] = score;
            health["level"] = level;
            List<object> findings = new List<object>();
            int fn = 0;
            foreach (GroupAgg g in gs)
            {
                if (fn >= 3) break;
                Dictionary<string, object> f = new Dictionary<string, object>();
                f["title"] = LvNameOf(g.Lv) + " " + g.P + "（ID " + g.Id + "）×" + g.Count;
                findings.Add(f);
                fn++;
            }
            health["findings"] = findings.ToArray();
            root["health"] = health;

            root["meta"] = BuildMeta(days);

            List<object> list = new List<object>();
            foreach (LogItem it in evts)
            {
                Dictionary<string, object> m = new Dictionary<string, object>();
                m["t"] = it.T;
                m["lv"] = it.Lv;
                m["lvName"] = it.LvName;
                m["p"] = it.P;
                m["id"] = it.Id;
                m["log"] = it.Log;
                m["msg"] = it.Msg;
                m["pc"] = Environment.MachineName;
                m["catName"] = it.Cat;
                list.Add(m);
            }
            root["events"] = list.ToArray();
            return root;
        }

        sealed class GroupAgg
        {
            internal string P = "";
            internal string Lv = "warn";
            internal string Cat = "其他";
            internal string First = "";
            internal string Last = "";
            internal string Sample = "";
            internal int Id;
            internal int Count;
        }

        sealed class CatAgg
        {
            internal string Name = "";
            internal string Lv = "warn";
            internal int Count;
        }

        static string Cut(string s, int n)
        {
            if (s == null) return "";
            if (s.Length <= n) return s;
            return s.Substring(0, n) + "…";
        }

        // ═══════════ 三、分类规则与建议 ═══════════
        internal static string Classify(string p, int id, string log, string msg)
        {
            string pr = (p == null ? "" : p).ToLowerInvariant();
            string ms = (msg == null ? "" : msg).ToLowerInvariant();

            // 蓝屏 / 崩溃
            if (pr.IndexOf("bugcheck") >= 0) return "蓝屏/崩溃";
            if (pr == "kernel-power" && id == 41) return "蓝屏/崩溃";
            if (pr.IndexOf("windows error reporting") >= 0) return "蓝屏/崩溃";
            if (pr.IndexOf("application error") >= 0 || pr.IndexOf("application hang") >= 0) return "蓝屏/崩溃";
            if (ms.IndexOf("bugcheck") >= 0 || ms.IndexOf("蓝屏") >= 0) return "蓝屏/崩溃";

            // 磁盘
            string[] disk = new string[] { "disk", "storahci", "storport", "stornvme", "ntfs", "volmgr", "volsnap", "partmgr", "iastor", "atapi", "chkdsk" };
            if (HasAny(pr, disk)) return "磁盘";

            // 硬件
            if (pr.IndexOf("whea") >= 0 || pr.IndexOf("kernel-processor-power") >= 0 ||
                pr.IndexOf("machine check") >= 0 || pr.IndexOf("hardware error") >= 0) return "硬件";

            // 驱动
            string[] drv = new string[] { "driverframeworks", "kernel-pnp", "pnp", "umdf", "wudf", "driver" };
            if (HasAny(pr, drv)) return "驱动";

            // 网络
            string[] net = new string[] { "dhcp", "tcpip", "dns", "ndis", "netbt", "lanman", "http", "wlan", "network" };
            if (HasAny(pr, net)) return "网络";

            // 服务
            if (pr.IndexOf("service control manager") >= 0 || pr.IndexOf("services") >= 0) return "服务";

            // 更新
            if (pr.IndexOf("windowsupdateclient") >= 0 || pr.IndexOf("windowsupdate") >= 0 ||
                pr.IndexOf("update orchestrator") >= 0 || pr.IndexOf("wuau") >= 0) return "更新";

            // 应用（Application 日志里其余来源）
            if (log != null && log.Equals("Application", StringComparison.OrdinalIgnoreCase)) return "应用";

            return "其他";
        }

        static bool HasAny(string s, string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
                if (s.IndexOf(keys[i]) >= 0) return true;
            return false;
        }

        internal static string AdviceOf(string cat)
        {
            if (cat == "蓝屏/崩溃") return "先记录蓝屏代码与最近的驱动、硬件改动，运行内存诊断与 sfc /scannow，关闭超频后再观察。";
            if (cat == "磁盘") return "检查硬盘 SMART 与坏道（chkdsk /r），同时关注数据线、电源供电与存储驱动版本。";
            if (cat == "硬件") return "WHEA / 处理器电源类记录属于硬件报错，重点排查内存、CPU 温度、电源供电与主板 BIOS。";
            if (cat == "驱动") return "更新或回退相关设备驱动，在设备管理器确认没有黄色感叹号设备。";
            if (cat == "网络") return "检查网卡驱动、DHCP 地址租约与 DNS 设置，必要时重置网络（netsh int ip reset）。";
            if (cat == "服务") return "确认对应服务没被禁用或反复崩溃，检查依赖服务与登录账户权限。";
            if (cat == "更新") return "检查 Windows Update 相关服务（wuauserv / BITS），清理更新缓存后重新检测更新。";
            if (cat == "应用") return "确认该软件的版本与运行库是否完整，必要时重装，同时查看软件自身日志。";
            return "记录出现频率与时间点，若伴随卡顿或蓝屏，再结合系统信息与硬件检测一起排查。";
        }

        // ═══════════ 四、meta（注册表 + WMI，取不到留空）═══════════
        internal static Dictionary<string, object> BuildMeta(int days)
        {
            Dictionary<string, object> m = new Dictionary<string, object>();
            m["computer"] = Environment.MachineName;
            m["user"] = Environment.UserName;

            string prod = RegStr(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName");
            string disp = RegStr(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion");
            string build = RegStr(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuild");
            string os = prod.Length > 0 ? prod : Environment.OSVersion.VersionString;
            m["os"] = os;

            string ver = Environment.OSVersion.Version.ToString();
            if (disp.Length > 0) ver = disp + "（系统版本 " + ver + "）";
            if (build.Length > 0) ver = ver + "  内部版本 " + build;
            m["version"] = ver;

            // 安装日期（注册表 InstallDate 为 Unix 秒）
            string inst = RegStr(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "InstallDate");
            long secs;
            if (long.TryParse(inst, out secs) && secs > 0)
            {
                try { m["installDate"] = new DateTime(1970, 1, 1).AddSeconds(secs).ToLocalTime().ToString("yyyy-MM-dd"); }
                catch { m["installDate"] = ""; }
            }
            else m["installDate"] = "";

            // 上次启动 / 运行时长
            DateTime boot = DateTime.MinValue;
            string lb = WmiStr("SELECT LastBootUpTime FROM Win32_OperatingSystem", "LastBootUpTime");
            if (lb.Length > 0)
            {
                try { boot = ManagementDateTimeConverter.ToDateTime(lb); }
                catch { boot = DateTime.MinValue; }
            }
            if (boot == DateTime.MinValue)
            {
                // WMI 不可用时退回 GetTickCount（Environment.TickCount，单位毫秒）
                int tick = Environment.TickCount;
                if (tick < 0) tick = int.MaxValue;
                try { boot = DateTime.Now.AddMilliseconds(-tick); }
                catch { boot = DateTime.MinValue; }
            }
            if (boot != DateTime.MinValue)
            {
                m["bootTime"] = boot.ToString("yyyy-MM-dd HH:mm:ss");
                m["uptime"] = UptimeText(DateTime.Now - boot);
            }
            else { m["bootTime"] = ""; m["uptime"] = ""; }

            m["cpu"] = WmiStr("SELECT Name FROM Win32_Processor", "Name");
            m["cores"] = WmiStr("SELECT NumberOfCores FROM Win32_Processor", "NumberOfCores");
            m["threads"] = WmiStr("SELECT NumberOfLogicalProcessors FROM Win32_Processor", "NumberOfLogicalProcessors");

            int slots;
            double gb;
            WmiMemory(out slots, out gb);
            m["ramGB"] = gb > 0 ? Math.Round(gb, 1).ToString("0.#") : "";
            m["ramSlots"] = slots > 0 ? slots + " 条" : "";

            m["gpu"] = WmiList("SELECT Name FROM Win32_VideoController", "Name", 2);
            m["board"] = Join2(WmiStr("SELECT Manufacturer FROM Win32_BaseBoard", "Manufacturer"),
                               WmiStr("SELECT Product FROM Win32_BaseBoard", "Product"), " ");
            m["bios"] = WmiStr("SELECT SMBIOSBIOSVersion FROM Win32_BIOS", "SMBIOSBIOSVersion");
            if (((string)m["bios"]).Length == 0) m["bios"] = WmiStr("SELECT Name FROM Win32_BIOS", "Name");
            m["pageFile"] = PageFileText();
            m["dumpEnabled"] = DumpText();
            m["generatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            m["days"] = days;
            return m;
        }

        static string Join2(string a, string b, string sep)
        {
            if (a.Length == 0) return b;
            if (b.Length == 0) return a;
            return a + sep + b;
        }

        static string UptimeText(TimeSpan span)
        {
            if (span.TotalSeconds < 0) return "";
            int d = span.Days, h = span.Hours, mi = span.Minutes;
            if (d > 0) return d + " 天 " + h + " 小时 " + mi + " 分";
            if (h > 0) return h + " 小时 " + mi + " 分";
            return mi + " 分钟";
        }

        static string RegStr(string sub, string name)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(sub))
                {
                    if (k == null) return "";
                    object v = k.GetValue(name);
                    if (v == null) return "";
                    return Convert.ToString(v).Trim();
                }
            }
            catch { }
            return "";
        }

        static string WmiStr(string query, string prop)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(query))
                {
                    try { s.Options.Timeout = TimeSpan.FromSeconds(5); }
                    catch { }
                    foreach (ManagementObject mo in s.Get())
                    {
                        object v = mo[prop];
                        if (v != null)
                        {
                            string r = Convert.ToString(v).Trim();
                            if (r.Length > 0) return r;
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        static string WmiList(string query, string prop, int max)
        {
            StringBuilder sb = new StringBuilder();
            int n = 0;
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(query))
                {
                    try { s.Options.Timeout = TimeSpan.FromSeconds(5); }
                    catch { }
                    foreach (ManagementObject mo in s.Get())
                    {
                        object v = mo[prop];
                        if (v == null) continue;
                        string r = Convert.ToString(v).Trim();
                        if (r.Length == 0) continue;
                        if (sb.Length > 0) sb.Append(" / ");
                        sb.Append(r);
                        n++;
                        if (n >= max) break;
                    }
                }
            }
            catch { }
            return sb.ToString();
        }

        static void WmiMemory(out int slots, out double gb)
        {
            slots = 0;
            gb = 0;
            double sum = 0;
            int n = 0;
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Capacity FROM Win32_PhysicalMemory"))
                {
                    try { s.Options.Timeout = TimeSpan.FromSeconds(5); }
                    catch { }
                    foreach (ManagementObject mo in s.Get())
                    {
                        object cap = mo["Capacity"];
                        if (cap != null)
                        {
                            try { sum += Convert.ToDouble(cap); }
                            catch { }
                        }
                        n++;
                    }
                }
                slots = n;
                gb = sum / 1024.0 / 1024.0 / 1024.0;
            }
            catch { }
            if (gb <= 0)
            {
                string ts = WmiStr("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", "TotalPhysicalMemory");
                double v;
                if (double.TryParse(ts, out v)) gb = v / 1024.0 / 1024.0 / 1024.0;
            }
        }

        static string PageFileText()
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, AllocatedBaseSize FROM Win32_PageFileUsage"))
                {
                    try { s.Options.Timeout = TimeSpan.FromSeconds(5); }
                    catch { }
                    foreach (ManagementObject mo in s.Get())
                    {
                        string name = Convert.ToString(mo["Name"] == null ? "" : mo["Name"]).Trim();
                        string size = Convert.ToString(mo["AllocatedBaseSize"] == null ? "" : mo["AllocatedBaseSize"]).Trim();
                        if (name.Length == 0) continue;
                        if (sb.Length > 0) sb.Append(" / ");
                        sb.Append(name);
                        if (size.Length > 0) sb.Append(" ").Append(size).Append(" MB");
                    }
                }
            }
            catch { }
            if (sb.Length > 0) return sb.ToString();
            string auto = RegStr(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles");
            return auto.Replace("\r\n", " / ").Replace("\n", " / ");
        }

        static string DumpText()
        {
            string v = RegStr(@"SYSTEM\CurrentControlSet\Control\CrashControl", "CrashDumpEnabled");
            if (v.Length == 0) return "";
            if (v == "0") return "已关闭（不写转储）";
            if (v == "1") return "完整内存转储";
            if (v == "2") return "内核内存转储";
            if (v == "3") return "小内存转储（256KB）";
            if (v == "7") return "自动内存转储";
            return "已启用（类型 " + v + "）";
        }

        // ═══════════ 五、EVTX 解析（EventLogReader）═══════════
        internal static string ParseEvtx(string file, string dataDir, out int total, out string err)
        {
            total = 0;
            err = null;
            Dictionary<string, int> byProv = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> byId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> byLv = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            List<string> detail = new List<string>();
            Queue<EventRecord> keep = new Queue<EventRecord>();
            StringBuilder note = new StringBuilder();
            int scanned = 0;
            bool truncated = false;

            try
            {
                EventLogQuery q = new EventLogQuery(file, PathType.FilePath);
                using (EventLogReader reader = new EventLogReader(q))
                {
                    while (true)
                    {
                        EventRecord rec;
                        try { rec = reader.ReadEvent(); }
                        catch (Exception ex)
                        {
                            note.Append("读取中断：").Append(ex.Message).Append("\r\n");
                            break;
                        }
                        if (rec == null) break;
                        scanned++;

                        string prov = RecProv(rec);
                        int rid = RecId(rec);
                        Bump(byProv, prov);
                        Bump(byId, prov + " · ID " + rid);
                        Bump(byLv, EvtxLevel(rec.Level));

                        keep.Enqueue(rec);
                        while (keep.Count > DetailRecords)
                        {
                            EventRecord old = keep.Dequeue();
                            try { old.Dispose(); }
                            catch { }
                        }
                        if (scanned >= MaxScanRecords) { truncated = true; break; }
                    }

                    // 明细在 reader 未释放前读消息文本
                    foreach (EventRecord rec in keep)
                    {
                        try
                        {
                            string msg = "";
                            try { msg = rec.FormatDescription(); }
                            catch { msg = "(无法读取消息文本：本机缺少该事件的消息资源 DLL)"; }
                            if (string.IsNullOrEmpty(msg)) msg = "(无消息文本)";
                            msg = msg.Replace("\r\n", " ").Replace("\n", " ").Trim();
                            if (msg.Length > 600) msg = msg.Substring(0, 600) + "…";

                            StringBuilder one = new StringBuilder();
                            one.Append("[").Append(RecTime(rec)).Append("] ").Append(EvtxLevel(rec.Level)).Append("  ")
                               .Append(RecProv(rec)).Append("（ID ").Append(RecId(rec)).Append("）");
                            string lg = RecLog(rec);
                            if (lg.Length > 0) one.Append("　日志：").Append(lg);
                            one.Append("\r\n    ").Append(msg);
                            detail.Add(one.ToString());
                        }
                        catch { }
                        finally
                        {
                            try { rec.Dispose(); }
                            catch { }
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                err = "权限不足：读取该 .evtx 需要管理员权限。\r\n\r\n请右键本程序「以管理员身份运行」，或先把文件复制到有权限的目录再解析。";
                return null;
            }
            catch (IOException ex)
            {
                err = "读取失败（文件可能正被事件日志服务占用，或磁盘出错）：\r\n" + ex.Message + "\r\n\r\n可先把 %SystemRoot%\\System32\\winevt\\Logs 下的 .evtx 复制到其它目录再解析。";
                return null;
            }
            catch (EventLogException ex)
            {
                err = "不是有效的事件日志文件，或文件已损坏：\r\n" + ex.Message;
                return null;
            }
            catch (Exception ex)
            {
                err = "解析失败：" + ex.Message;
                return null;
            }

            total = scanned;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("================ 日志哨兵 · EVTX 解析报告 ================");
            sb.AppendLine("文件：" + file);
            sb.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("记录总数：" + scanned + (truncated ? "（已达上限 " + MaxScanRecords + " 条，之后的记录未统计）" : ""));
            sb.AppendLine();
            if (note.Length > 0) { sb.AppendLine("【读取提示】"); sb.AppendLine(note.ToString().Trim()); sb.AppendLine(); }

            sb.AppendLine("【级别分布】");
            List<KeyValuePair<string, int>> lvs = TopPairs(byLv, 10);
            if (lvs.Count == 0) sb.AppendLine("  （无记录）");
            foreach (KeyValuePair<string, int> kv in lvs) sb.AppendLine("  " + kv.Key + "：" + kv.Value);
            sb.AppendLine();

            sb.AppendLine("---------------- 按来源统计（Top 20） ----------------");
            foreach (KeyValuePair<string, int> kv in TopPairs(byProv, 20))
                sb.AppendLine(Pad(kv.Value, 8) + "  " + kv.Key);
            sb.AppendLine();

            sb.AppendLine("---------------- 按来源 + 事件 ID 统计（Top 20） ----------------");
            foreach (KeyValuePair<string, int> kv in TopPairs(byId, 20))
                sb.AppendLine(Pad(kv.Value, 8) + "  " + kv.Key);
            sb.AppendLine();

            sb.AppendLine("---------------- 最近 " + detail.Count + " 条明细（新 → 旧） ----------------");
            for (int i = detail.Count - 1; i >= 0; i--)
            {
                sb.AppendLine(detail[i]);
                sb.AppendLine();
            }

            string outFile = Path.Combine(dataDir, "analysis_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
            try
            {
                if (!Directory.Exists(dataDir)) Directory.CreateDirectory(dataDir);
                File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                err = "写入解析报告失败：" + ex.Message + "\r\n\r\n目标：" + outFile;
                return null;
            }
            return outFile;
        }

        static string RecProv(EventRecord rec)
        {
            try
            {
                string s = rec.ProviderName;
                return string.IsNullOrEmpty(s) ? "(未知来源)" : s;
            }
            catch { }
            return "(未知来源)";
        }

        static int RecId(EventRecord rec)
        {
            try { return rec.Id; }
            catch { }
            return 0;
        }

        static string RecLog(EventRecord rec)
        {
            try
            {
                string s = rec.LogName;
                return s == null ? "" : s;
            }
            catch { }
            return "";
        }

        static string RecTime(EventRecord rec)
        {
            try
            {
                if (rec.TimeCreated.HasValue) return rec.TimeCreated.Value.ToString("yyyy-MM-dd HH:mm:ss");
            }
            catch { }
            return "(无时间)";
        }

        static string EvtxLevel(Nullable<byte> lv)
        {
            if (!lv.HasValue) return "其他";
            int v = lv.Value;
            if (v == 1) return "严重";
            if (v == 2) return "错误";
            if (v == 3) return "警告";
            if (v == 4) return "信息";
            if (v == 5) return "详细";
            return "其他";
        }

        static void Bump(Dictionary<string, int> d, string k)
        {
            int v;
            if (d.TryGetValue(k, out v)) d[k] = v + 1;
            else d[k] = 1;
        }

        static List<KeyValuePair<string, int>> TopPairs(Dictionary<string, int> d, int n)
        {
            List<KeyValuePair<string, int>> list = new List<KeyValuePair<string, int>>(d);
            list.Sort(delegate(KeyValuePair<string, int> a, KeyValuePair<string, int> b)
            {
                int r = b.Value.CompareTo(a.Value);
                if (r != 0) return r;
                return string.Compare(a.Key, b.Key, StringComparison.Ordinal);
            });
            if (list.Count > n) list.RemoveRange(n, list.Count - n);
            return list;
        }

        static string Pad(int v, int width)
        {
            string s = v.ToString();
            while (s.Length < width) s = " " + s;
            return s;
        }

        // ═══════════ 六、内置深色看板报告 data\日志哨兵.html ═══════════
        internal static string BuildHtml(Dictionary<string, object> data)
        {
            Dictionary<string, object> counts = LogJson.Dict(data.ContainsKey("counts") ? data["counts"] : null);
            Dictionary<string, object> health = LogJson.Dict(data.ContainsKey("health") ? data["health"] : null);
            Dictionary<string, object> meta = LogJson.Dict(data.ContainsKey("meta") ? data["meta"] : null);

            int total = counts != null ? LogJson.Int(counts, "total") : 0;
            int crit = counts != null ? LogJson.Int(counts, "critical") : 0;
            int errc = counts != null ? LogJson.Int(counts, "error") : 0;
            int warn = counts != null ? LogJson.Int(counts, "warning") : 0;
            string score = health != null ? LogJson.Str(health, "score") : "";
            string level = health != null ? LogJson.Str(health, "level") : "";

            int sc;
            string scoreCls = "ok";
            if (int.TryParse(score, out sc))
            {
                if (sc < 40) scoreCls = "crit";
                else if (sc < 75) scoreCls = "warn";
            }

            StringBuilder h = new StringBuilder();
            h.Append("<!DOCTYPE html>\r\n<html lang='zh-CN'>\r\n<head>\r\n<meta charset='utf-8'>\r\n");
            h.Append("<meta name='viewport' content='width=device-width, initial-scale=1'>\r\n");
            h.Append("<title>日志哨兵 · 系统日志完整报告</title>\r\n<style>\r\n");
            h.Append(":root{--bg:#0e1216;--card:#161d23;--head:#1b242b;--line:#25313a;--text:#e7eef3;--sub:#9db0bd;--ok:#35b49b;--danger:#e0605f;--warn:#d9a13c;}\r\n");
            h.Append("*{box-sizing:border-box}\r\n");
            h.Append("body{margin:0;background:var(--bg);color:var(--text);font:14px/1.65 'Microsoft YaHei UI','Segoe UI',Arial,sans-serif}\r\n");
            h.Append(".wrap{max-width:1260px;margin:0 auto;padding:28px 22px 60px}\r\n");
            h.Append("h1{font-size:23px;margin:0 0 8px;letter-spacing:.5px}\r\n");
            h.Append(".sub{color:var(--sub);font-size:13px}\r\n");
            h.Append(".kpis{display:grid;grid-template-columns:repeat(4,1fr);gap:14px;margin:22px 0 8px}\r\n");
            h.Append(".kpi{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:16px 18px}\r\n");
            h.Append(".kpi .n{color:var(--sub);font-size:12.5px}\r\n");
            h.Append(".kpi .v{font-size:29px;font-weight:700;margin-top:4px}\r\n");
            h.Append("h2{font-size:16px;margin:26px 0 10px;padding-left:10px;border-left:3px solid var(--ok)}\r\n");
            h.Append("table{width:100%;border-collapse:collapse;background:var(--card);border:1px solid var(--line);border-radius:10px;overflow:hidden}\r\n");
            h.Append("th,td{padding:8px 10px;text-align:left;font-size:13px;border-bottom:1px solid var(--line);vertical-align:top}\r\n");
            h.Append("th{background:var(--head);color:var(--sub);font-weight:600;white-space:nowrap}\r\n");
            h.Append("tr:last-child td{border-bottom:none}\r\n");
            h.Append("td.num{text-align:right;white-space:nowrap}\r\n");
            h.Append(".crit{color:var(--danger)}.warn{color:var(--warn)}.ok{color:var(--ok)}\r\n");
            h.Append("footer{margin-top:34px;color:var(--sub);font-size:12px;text-align:center}\r\n");
            h.Append(".bar{display:flex;gap:10px;align-items:center;flex-wrap:wrap;margin:12px 0}\r\n");
            h.Append("select,input{background:var(--card);border:1px solid var(--line);color:var(--text);border-radius:7px;padding:6px 9px;font:inherit;font-size:13px;outline:none}\r\n");
            h.Append("select:focus,input:focus{border-color:var(--ok)}\r\n");
            h.Append("input{width:240px}\r\n");
            h.Append(".chk{display:flex;align-items:center;gap:6px;color:var(--sub);font-size:13px;cursor:pointer;user-select:none}\r\n");
            h.Append(".chk input{width:auto}\r\n");
            h.Append(".catrow{display:flex;gap:10px;align-items:flex-start;background:var(--card);border:1px solid var(--line);border-radius:9px;padding:9px 12px;margin-bottom:8px;cursor:pointer}\r\n");
            h.Append(".catrow:hover{border-color:var(--ok)}\r\n");
            h.Append(".catrow.on{border-color:var(--ok);background:#17231f}\r\n");
            h.Append(".catrow .n{min-width:36px;text-align:right;font-weight:700;color:var(--ok);font-family:Consolas,monospace}\r\n");
            h.Append(".catrow .tt{flex:1;font-size:13px}\r\n");
            h.Append(".catrow .tt em{display:block;color:var(--sub);font-style:normal;font-size:12px;margin-top:2px}\r\n");
            h.Append("tbody tr{cursor:pointer}\r\n");
            h.Append("tbody tr:hover{background:#1a242b}\r\n");
            h.Append("tbody tr.sel{background:#1d2b33}\r\n");
            h.Append(".hint{color:var(--sub);font-size:12px}\r\n");
            h.Append(".mask{position:fixed;inset:0;background:rgba(0,0,0,.55);opacity:0;pointer-events:none;transition:opacity .16s;z-index:40}\r\n");
            h.Append(".mask.on{opacity:1;pointer-events:auto}\r\n");
            h.Append(".drawer{position:fixed;top:0;right:0;bottom:0;width:480px;max-width:94vw;background:#131b21;border-left:1px solid var(--line);transform:translateX(102%);transition:transform .2s ease;z-index:50;display:flex;flex-direction:column;box-shadow:-16px 0 40px rgba(0,0,0,.5)}\r\n");
            h.Append(".drawer.on{transform:none}\r\n");
            h.Append(".dhead{padding:16px;border-bottom:1px solid var(--line)}\r\n");
            h.Append(".dhead .t{font-size:15px;font-weight:700;line-height:1.45}\r\n");
            h.Append(".dbody{flex:1;overflow:auto;padding:16px}\r\n");
            h.Append(".dfoot{padding:12px 16px;border-top:1px solid var(--line);display:flex;flex-wrap:wrap;gap:8px}\r\n");
            h.Append(".kv{display:grid;grid-template-columns:56px 1fr;gap:5px 10px;font-size:13px;margin-bottom:14px}\r\n");
            h.Append(".kv .k{color:var(--sub)}.kv .v{word-break:break-all}\r\n");
            h.Append(".cause{background:var(--card);border:1px solid var(--line);border-radius:8px;padding:10px 12px;font-size:13px}\r\n");
            h.Append("ol.steps{margin:0;padding-left:20px;font-size:13px}\r\n");
            h.Append("ol.steps li{margin-bottom:5px}\r\n");
            h.Append("pre.raw{background:#0e1216;border:1px solid var(--line);border-radius:8px;padding:10px;white-space:pre-wrap;word-break:break-word;font:12px/1.6 Consolas,monospace;max-height:220px;overflow:auto;margin:0}\r\n");
            h.Append(".btn{background:#1b2831;border:1px solid var(--line);color:var(--text);border-radius:7px;padding:6px 11px;font:inherit;font-size:13px;cursor:pointer}\r\n");
            h.Append(".btn:hover{border-color:var(--ok)}\r\n");
            h.Append(".btn.primary{background:var(--ok);border-color:var(--ok);color:#06231d;font-weight:600}\r\n");
            h.Append(".toast{position:fixed;left:50%;bottom:26px;transform:translateX(-50%);background:#1b2831;border:1px solid var(--ok);color:var(--text);padding:8px 16px;border-radius:8px;opacity:0;transition:opacity .16s;z-index:60;pointer-events:none;font-size:13px}\r\n");
            h.Append(".toast.on{opacity:1}\r\n");
            h.Append("@media print{.bar,.mask,.drawer,.toast{display:none}tbody tr{cursor:default}}\r\n");
            h.Append("</style>\r\n</head>\r\n<body>\r\n<div class='wrap'>\r\n");

            h.Append("<h1>日志哨兵 LogSentry · 系统日志完整报告</h1>\r\n<div class='sub'>");
            h.Append(Esc(meta != null ? LogJson.Str(meta, "computer") : ""));
            h.Append("　|　").Append(Esc(meta != null ? LogJson.Str(meta, "os") : ""));
            h.Append("　|　统计范围 最近 ").Append(Esc(meta != null ? LogJson.Str(meta, "days") : "")).Append(" 天");
            h.Append("　|　采集于 ").Append(Esc(meta != null ? LogJson.Str(meta, "generatedAt") : ""));
            h.Append("</div>\r\n");

            h.Append("<div class='kpis'>\r\n");
            h.Append("<div class='kpi'><div class='n'>事件总数</div><div class='v'>").Append(total).Append("</div></div>\r\n");
            h.Append("<div class='kpi'><div class='n'>严重 / 错误</div><div class='v ").Append(crit + errc > 0 ? "crit" : "").Append("'>").Append(crit + errc).Append("</div></div>\r\n");
            h.Append("<div class='kpi'><div class='n'>警告</div><div class='v ").Append(warn > 0 ? "warn" : "").Append("'>").Append(warn).Append("</div></div>\r\n");
            h.Append("<div class='kpi'><div class='n'>健康评分</div><div class='v ").Append(scoreCls).Append("'>").Append(Esc(score.Length > 0 ? score : "—")).Append("</div><div class='sub'>").Append(Esc(level)).Append("</div></div>\r\n");
            h.Append("</div>\r\n");

            // 系统信息
            if (meta != null)
            {
                h.Append("<h2>系统信息</h2>\r\n<table><tbody>\r\n");
                string[,] map = new string[,] {
                    {"计算机名","computer"},{"当前用户","user"},{"操作系统","os"},{"版本 / 内部版本","version"},
                    {"安装日期","installDate"},{"上次启动","bootTime"},{"已运行","uptime"},
                    {"CPU","cpu"},{"核心 / 线程","cores"},{"内存 (GB)","ramGB"},{"内存条","ramSlots"},
                    {"显卡","gpu"},{"主板","board"},{"BIOS","bios"},{"页面文件","pageFile"},{"转储设置","dumpEnabled"}
                };
                for (int i = 0; i < map.GetLength(0); i++)
                {
                    string v = LogJson.Str(meta, map[i, 1]);
                    if (map[i, 1] == "cores") v = LogJson.Str(meta, "cores") + " 核 / " + LogJson.Str(meta, "threads") + " 线程";
                    if (v.Length == 0) continue;
                    h.Append("<tr><th style='width:180px'>").Append(Esc(map[i, 0])).Append("</th><td>").Append(Esc(v)).Append("</td></tr>\r\n");
                }
                h.Append("</tbody></table>\r\n");
            }

            // 分类统计
            h.Append("<h2>分类统计</h2>\r\n");
            AppendHeads(h, new string[] { "分类", "条数", "级别", "处理建议" });
            object[] cats = LogJson.Arr(data.ContainsKey("categories") ? data["categories"] : null);
            if (cats == null || cats.Length == 0) AppendEmpty(h, 4);
            else
                foreach (object o in cats)
                {
                    h.Append("<tr><td>").Append(Esc(LogJson.Str(o, "name"))).Append("</td>");
                    h.Append("<td class='num'>").Append(Esc(LogJson.Str(o, "count"))).Append("</td>");
                    h.Append("<td class='").Append(LvCls(LevelCn(LogJson.Str(o, "level")))).Append("'>").Append(Esc(LevelCn(LogJson.Str(o, "level")))).Append("</td>");
                    h.Append("<td>").Append(Esc(LogJson.Str(o, "advice"))).Append("</td></tr>\r\n");
                }
            h.Append("</tbody></table>\r\n");

            // Top 20 分组
            h.Append("<h2>Top 20 问题分组（来源 + 事件 ID）</h2>\r\n");
            AppendHeads(h, new string[] { "次数", "级别", "来源", "事件 ID", "类别", "首次", "最近", "处理建议" });
            object[] groups = LogJson.Arr(data.ContainsKey("groups") ? data["groups"] : null);
            if (groups == null || groups.Length == 0) AppendEmpty(h, 8);
            else
            {
                int gn = groups.Length > 20 ? 20 : groups.Length;
                for (int i = 0; i < gn; i++)
                {
                    object g = groups[i];
                    string lv = LogJson.Str(g, "lvName");
                    h.Append("<tr><td class='num'>").Append(Esc(LogJson.Str(g, "count"))).Append("</td>");
                    h.Append("<td class='").Append(LvCls(lv)).Append("'>").Append(Esc(lv)).Append("</td>");
                    h.Append("<td>").Append(Esc(LogJson.Str(g, "p"))).Append("</td>");
                    h.Append("<td class='num'>").Append(Esc(LogJson.Str(g, "id"))).Append("</td>");
                    h.Append("<td>").Append(Esc(LogJson.Str(g, "catName"))).Append("</td>");
                    h.Append("<td>").Append(Esc(LogJson.Str(g, "first"))).Append("</td>");
                    h.Append("<td>").Append(Esc(LogJson.Str(g, "last"))).Append("</td>");
                    h.Append("<td>").Append(Esc(LogJson.Str(g, "advice"))).Append("</td></tr>\r\n");
                }
            }
            h.Append("</tbody></table>\r\n");

            // ── 事件 + 诊断建议（双击行查看详情与解决方案）──
            object[] evs = LogJson.Arr(data.ContainsKey("events") ? data["events"] : null);
            List<LogItem> list = new List<LogItem>();
            if (evs != null)
            {
                int en = evs.Length > 200 ? 200 : evs.Length;
                for (int i = 0; i < en; i++)
                {
                    object e = evs[i];
                    LogItem it = new LogItem();
                    it.T = LogJson.Str(e, "t");
                    it.P = LogJson.Str(e, "p");
                    it.Id = LogJson.Int(e, "id");
                    it.Msg = LogJson.Str(e, "msg");
                    it.Cat = LogJson.Str(e, "catName");
                    it.Log = LogJson.Str(e, "log");
                    string lv0 = LogJson.Str(e, "lv");
                    it.Lv = lv0.Length > 0 ? lv0 : "error";
                    list.Add(it);
                }
            }

            List<LogAdvice.Advice> advs = new List<LogAdvice.Advice>();
            List<bool> advMatched = new List<bool>();
            Dictionary<string, int> advMap = new Dictionary<string, int>();
            int[] aidOf = new int[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                LogAdvice.Advice a = LogAdvice.For(list[i]);
                string t = a.Title == null ? "" : a.Title;
                int idx;
                if (!advMap.TryGetValue(t, out idx))
                {
                    idx = advs.Count;
                    advMap[t] = idx;
                    advs.Add(a);
                    advMatched.Add(!t.StartsWith("通用排查"));
                }
                aidOf[i] = idx;
            }

            List<string> catTitle = new List<string>();
            List<int> catCnt = new List<int>();
            List<string> catLv = new List<string>();
            for (int i = 0; i < advs.Count; i++)
            {
                catTitle.Add(advs[i].Title == null ? "" : advs[i].Title);
                catCnt.Add(0);
                catLv.Add("");
            }
            for (int i = 0; i < list.Count; i++)
            {
                int a = aidOf[i];
                catCnt[a] = catCnt[a] + 1;
                if (LvRank(list[i].LvName) > LvRank(catLv[a])) catLv[a] = list[i].LvName;
            }
            List<int> order = new List<int>();
            for (int i = 0; i < advs.Count; i++) order.Add(i);
            order.Sort(delegate(int x, int y)
            {
                int c = advMatched[y].CompareTo(advMatched[x]);
                if (c != 0) return c;
                return catCnt[y].CompareTo(catCnt[x]);
            });

            int hitCount = 0;
            for (int i = 0; i < advs.Count; i++) if (advMatched[i]) hitCount++;

            // 诊断分析
            h.Append("<h2>诊断分析（按内置知识库归类）</h2>\r\n");
            h.Append("<div class='sub' style='margin-bottom:10px'>命中 ").Append(hitCount).Append(" 类问题；点击任一类别可筛选下方事件，双击事件行查看完整诊断与解决方案。</div>\r\n");
            h.Append("<div id='catbox'>\r\n");
            h.Append("<div class='catrow' data-cat=''><div class='n'>").Append(list.Count).Append("</div><div class='tt'>全部事件<em>不做归类，显示最近 200 条</em></div></div>\r\n");
            foreach (int i in order)
            {
                h.Append("<div class='catrow' data-cat=\"").Append(Esc(catTitle[i])).Append("\"><div class='n'>").Append(catCnt[i]).Append("</div><div class='tt'>");
                h.Append(Esc(catTitle[i]));
                h.Append("<em>").Append(advMatched[i] ? "最高级别：" + Esc(catLv[i]) : "未命中知识库 · 通用排查").Append("</em></div></div>\r\n");
            }
            h.Append("</div>\r\n");

            // 最近 200 条事件（可筛选 + 双击详情）
            h.Append("<h2>最近 200 条事件（新 → 旧，双击查看诊断）</h2>\r\n");
            h.Append("<div class='bar'>\r\n");
            h.Append("<select id='fLv'><option value=''>全部级别</option><option value='严重'>仅严重</option><option value='错误'>仅错误</option><option value='警告'>仅警告</option></select>\r\n");
            h.Append("<label class='chk'><input type='checkbox' id='fHit'> 只看命中知识库</label>\r\n");
            h.Append("<input id='fTxt' placeholder='搜索来源、事件 ID、消息…'>\r\n");
            h.Append("<span class='hint' id='cnt'></span>\r\n");
            h.Append("</div>\r\n");
            h.Append("<table><thead><tr><th>时间</th><th>级别</th><th>来源</th><th>事件 ID</th><th>类别</th><th>诊断</th><th>摘要</th></tr></thead><tbody id='evs'>\r\n");
            for (int i = 0; i < list.Count; i++)
            {
                LogItem it = list[i];
                string msg = it.Msg == null ? "" : it.Msg;
                if (msg.Length > 300) msg = msg.Substring(0, 300) + "…";
                string diag = catTitle[aidOf[i]];
                if (!advMatched[aidOf[i]]) diag = "通用排查建议";
                if (diag.Length > 22) diag = diag.Substring(0, 22) + "…";
                h.Append("<tr data-i='").Append(i).Append("'><td>").Append(Esc(it.T)).Append("</td>");
                h.Append("<td class='").Append(LvCls(it.LvName)).Append("'>").Append(Esc(it.LvName)).Append("</td>");
                h.Append("<td>").Append(Esc(it.P)).Append("</td>");
                h.Append("<td class='num'>").Append(it.Id).Append("</td>");
                h.Append("<td>").Append(Esc(it.Cat)).Append("</td>");
                h.Append("<td>").Append(Esc(diag)).Append("</td>");
                h.Append("<td>").Append(Esc(msg)).Append("</td></tr>\r\n");
            }
            h.Append("</tbody></table>\r\n");

            // 内嵌数据 + 交互（筛选 / 双击抽屉 / 复制诊断与命令）
            StringBuilder js = new StringBuilder();
            js.Append("<script>\r\nvar DATA={items:[");
            for (int i = 0; i < list.Count; i++)
            {
                LogItem it = list[i];
                if (i > 0) js.Append(",");
                js.Append("{t:").Append(J(it.T)).Append(",lv:").Append(J(it.LvName)).Append(",p:").Append(J(it.P))
                    .Append(",id:").Append(it.Id).Append(",cat:").Append(J(it.Cat)).Append(",log:").Append(J(it.Log))
                    .Append(",msg:").Append(J(it.Msg)).Append(",aid:").Append(aidOf[i]).Append("}");
            }
            js.Append("],advs:[");
            for (int i = 0; i < advs.Count; i++)
            {
                LogAdvice.Advice a = advs[i];
                if (i > 0) js.Append(",");
                js.Append("{title:").Append(J(a.Title)).Append(",cause:").Append(J(a.Cause))
                    .Append(",matched:").Append(advMatched[i] ? "true" : "false").Append(",steps:[");
                for (int s = 0; s < a.Steps.Count; s++)
                {
                    if (s > 0) js.Append(",");
                    js.Append(J(a.Steps[s]));
                }
                js.Append("],cmds:[");
                for (int s = 0; s < a.Actions.Count; s++)
                {
                    if (s > 0) js.Append(",");
                    LogAdvice.FixAction fa = a.Actions[s];
                    string cmd = fa.File + (string.IsNullOrEmpty(fa.Args) ? "" : " " + fa.Args);
                    js.Append(J(cmd));
                }
                js.Append("]}");
            }
            js.Append("],cats:[");
            for (int i = 0; i < advs.Count; i++)
            {
                if (i > 0) js.Append(",");
                js.Append("{title:").Append(J(catTitle[i])).Append(",count:").Append(catCnt[i])
                    .Append(",lv:").Append(J(catLv[i])).Append(",matched:").Append(advMatched[i] ? "true" : "false").Append("}");
            }
            js.Append("]};\r\n");
            js.Append("(function(){\r\n");
            js.Append("var items=DATA.items,advs=DATA.advs,fLv='',fHit=false,fTxt='',fCat='',sel=-1,shown=[];\r\n");
            js.Append("function $(id){return document.getElementById(id);}\r\n");
            js.Append("function esc(s){return String(s==null?'':s).replace(/[&<>\"']/g,function(c){return {'&':'&amp;','<':'&lt;','>':'&gt;','\"':'&quot;',\"'\":'&#39;'}[c];});}\r\n");
            js.Append("function cls(lv){return (lv==='严重'||lv==='错误')?'crit':(lv==='警告'?'warn':'ok');}\r\n");
            js.Append("function pass(r){if(fLv&&r.lv!==fLv)return false;if(fHit&&!advs[r.aid].matched)return false;if(fCat&&advs[r.aid].title!==fCat)return false;if(fTxt){var s=(r.p+' '+r.id+' '+r.msg).toLowerCase();if(s.indexOf(fTxt)<0)return false;}return true;}\r\n");
            js.Append("function draw(){var tb=$('evs'),html=[];shown=[];\r\n");
            js.Append("for(var i=0;i<items.length;i++){var r=items[i];if(!pass(r))continue;shown.push(i);var a=advs[r.aid],d=a.matched?a.title:'通用排查建议';if(d.length>22)d=d.slice(0,22)+'…';var one=String(r.msg||'').split('\\n')[0];if(one.length>120)one=one.slice(0,120)+'…';\r\n");
            js.Append("html.push('<tr data-i=\"'+i+'\"'+(i===sel?' class=\"sel\"':'')+'><td>'+esc(r.t)+'</td><td class=\"'+cls(r.lv)+'\">'+esc(r.lv)+'</td><td>'+esc(r.p)+'</td><td class=\"num\">'+esc(r.id)+'</td><td>'+esc(r.cat)+'</td><td>'+esc(d)+'</td><td>'+esc(one)+'</td></tr>');}\r\n");
            js.Append("tb.innerHTML=html.length?html.join(''):'<tr><td colspan=\"7\" class=\"sub\">当前筛选条件下没有事件</td></tr>';\r\n");
            js.Append("$('cnt').textContent='显示 '+shown.length+' / '+items.length+' 条';}\r\n");
            js.Append("var mask=$('mask'),drawer=$('drawer'),toastEl=$('toast'),tt=null;\r\n");
            js.Append("function toast(m){toastEl.textContent=m;toastEl.className='toast on';clearTimeout(tt);tt=setTimeout(function(){toastEl.className='toast';},2400);}\r\n");
            js.Append("function closeD(){drawer.className='drawer';mask.className='mask';}\r\n");
            js.Append("function copy(t){var ta=document.createElement('textarea');ta.value=t;document.body.appendChild(ta);ta.select();try{document.execCommand('copy');toast('已复制');}catch(e){toast('复制失败，请手动选择');}document.body.removeChild(ta);}\r\n");
            js.Append("function openD(i){var r=items[i];if(!r)return;sel=i;draw();var a=advs[r.aid]||{};drawer.setAttribute('data-i',i);\r\n");
            js.Append("var btns=(a.cmds||[]).map(function(c,k){return '<button class=\"btn\" data-cmd=\"'+k+'\">复制命令 '+(k+1)+'</button>';}).join('');\r\n");
            js.Append("drawer.innerHTML='<div class=\"dhead\"><div class=\"t\">'+esc(a.title||'通用排查建议')+'</div><div class=\"hint\" style=\"margin-top:6px\">'+(a.matched?'命中内置诊断知识库':'未命中内置知识库 · 通用排查')+'</div></div>'\r\n");
            js.Append("+'<div class=\"dbody\"><div class=\"kv\"><div class=\"k\">时间</div><div class=\"v\">'+esc(r.t)+'</div><div class=\"k\">级别</div><div class=\"v\">'+esc(r.lv)+'</div><div class=\"k\">来源</div><div class=\"v\">'+esc(r.p)+'</div><div class=\"k\">事件 ID</div><div class=\"v\">'+esc(r.id)+'</div><div class=\"k\">类别</div><div class=\"v\">'+esc(r.cat)+'</div></div>'\r\n");
            js.Append("+'<div class=\"sub\" style=\"margin-bottom:5px\">可能原因</div><div class=\"cause\">'+esc(a.cause||'')+'</div>'\r\n");
            js.Append("+'<div class=\"sub\" style=\"margin:14px 0 5px\">处理步骤（按顺序）</div><ol class=\"steps\">'+(a.steps||[]).map(function(s){return '<li>'+esc(s)+'</li>';}).join('')+'</ol>'\r\n");
            js.Append("+'<div class=\"sub\" style=\"margin:14px 0 5px\">原始事件消息</div><pre class=\"raw\">'+esc(r.msg||'（无消息内容）')+'</pre></div>'\r\n");
            js.Append("+'<div class=\"dfoot\"><button class=\"btn primary\" data-cmd=\"c\">复制诊断信息</button>'+btns+'<button class=\"btn\" data-cmd=\"x\">关闭</button></div>';\r\n");
            js.Append("drawer.className='drawer on';mask.className='mask on';}\r\n");
            js.Append("drawer.addEventListener('click',function(e){var b=e.target.closest('[data-cmd]');if(!b)return;var k=b.getAttribute('data-cmd'),i=Number(drawer.getAttribute('data-i')),r=items[i],a=advs[r.aid]||{};\r\n");
            js.Append("if(k==='x'){closeD();return;}\r\n");
            js.Append("if(k==='c'){var L=['问题：'+(a.title||''),'时间：'+r.t+'  级别：'+r.lv+'  来源：'+r.p+'  事件ID：'+r.id,'可能原因：'+(a.cause||''),'处理步骤：'];var st=a.steps||[];for(var s=0;s<st.length;s++)L.push((s+1)+'. '+st[s]);L.push('原始消息：');L.push(r.msg||'');copy(L.join('\\r\\n'));return;}\r\n");
            js.Append("var cmds=a.cmds||[];if(cmds[k])copy(cmds[k]);});\r\n");
            js.Append("document.getElementById('evs').addEventListener('dblclick',function(e){var tr=e.target.closest('tr[data-i]');if(tr)openD(Number(tr.getAttribute('data-i')));});\r\n");
            js.Append("document.getElementById('evs').addEventListener('click',function(e){var tr=e.target.closest('tr[data-i]');if(!tr)return;var i=Number(tr.getAttribute('data-i'));sel=i;var all=document.querySelectorAll('#evs tr');for(var n=0;n<all.length;n++)all[n].className='';tr.className='sel';});\r\n");
            js.Append("$('fLv').addEventListener('change',function(e){fLv=e.target.value;draw();});\r\n");
            js.Append("$('fHit').addEventListener('change',function(e){fHit=e.target.checked;draw();});\r\n");
            js.Append("$('fTxt').addEventListener('input',function(e){fTxt=e.target.value.trim().toLowerCase();draw();});\r\n");
            js.Append("$('catbox').addEventListener('click',function(e){var n=e.target.closest('.catrow');if(!n)return;fCat=n.getAttribute('data-cat')||'';var all=document.querySelectorAll('.catrow');for(var i=0;i<all.length;i++)all[i].className='catrow'+(all[i]===n?' on':'');draw();window.scrollTo(0,document.getElementById('evs').getBoundingClientRect().top+window.pageYOffset-160);});\r\n");
            js.Append("mask.addEventListener('click',closeD);document.addEventListener('keydown',function(e){if(e.key==='Escape')closeD();});\r\n");
            js.Append("draw();\r\n})();\r\n</script>\r\n");
            h.Append("<div class='mask' id='mask'></div><aside class='drawer' id='drawer'></aside><div class='toast' id='toast'></div>\r\n");
            h.Append(js.ToString());

            h.Append("<footer>由「运维总管 · 日志哨兵」内置生成　").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append("　·　本页不依赖任何外部资源</footer>\r\n");
            h.Append("</div>\r\n</body>\r\n</html>\r\n");
            return h.ToString();
        }

        static void AppendHeads(StringBuilder h, string[] heads)
        {
            h.Append("<table><thead><tr>");
            for (int i = 0; i < heads.Length; i++) h.Append("<th>").Append(Esc(heads[i])).Append("</th>");
            h.Append("</tr></thead><tbody>\r\n");
        }

        static void AppendEmpty(StringBuilder h, int cols)
        {
            h.Append("<tr><td colspan='").Append(cols).Append("' class='sub'>本次采集没有该类数据</td></tr>\r\n");
        }

        static string LvCls(string lvName)
        {
            if (lvName == "严重" || lvName == "错误") return "crit";
            if (lvName == "警告") return "warn";
            return "ok";
        }

        static string LevelCn(string lv)
        {
            if (lv == "critical") return "严重";
            if (lv == "error") return "错误";
            if (lv == "warn" || lv == "warning") return "警告";
            return lv;
        }

        static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");
        }

        // 生成 JSON 字符串字面量（含引号），并防止 </script> 提前闭合
        static string J(string s)
        {
            if (s == null) return "\"\"";
            StringBuilder b = new StringBuilder("\"");
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4"));
                        else b.Append(c);
                        break;
                }
            }
            b.Append("\"");
            return b.ToString().Replace("</", "<\\/");
        }
    }

    // ═══════════ 「问题诊断与修复建议」知识库 ═══════════
    //   把一条原始事件翻译成：中文问题标题 / 可能原因 / 可执行步骤 / 一键动作
    //   匹配依据 = Provider 名（允许带 Microsoft-Windows- 前缀）+ 事件 ID + 消息关键字
    //   消息可能是中文 / 英文混排，统一用 IndexOf(..., OrdinalIgnoreCase) 做包含判断
    public static class LogAdvice
    {
        // 一条诊断建议
        public class Advice
        {
            public string Title = "";
            public string Cause = "";
            public List<string> Steps = new List<string>();
            public List<FixAction> Actions = new List<FixAction>();
        }

        // 一键动作：Text 按钮文字，Admin 是否需要 UAC 提权，File + Args 要启动的命令
        public class FixAction
        {
            public string Text = "";
            public bool Admin;
            public string File = "";
            public string Args = "";
        }

        static bool Has(string hay, string key)
        {
            return !string.IsNullOrEmpty(hay) && hay.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool HasAny(string hay, string[] keys)
        {
            for (int i = 0; i < keys.Length; i++) if (Has(hay, keys[i])) return true;
            return false;
        }

        static bool IdIs(int id, int[] set)
        {
            for (int i = 0; i < set.Length; i++) if (set[i] == id) return true;
            return false;
        }

        static Advice Make(string title, string cause, string[] steps, FixAction[] actions)
        {
            Advice a = new Advice();
            a.Title = title;
            a.Cause = cause;
            if (steps != null) a.Steps.AddRange(steps);
            if (actions != null) a.Actions.AddRange(actions);
            return a;
        }

        static FixAction Act(string text, bool admin, string file, string args)
        {
            FixAction f = new FixAction();
            f.Text = text;
            f.Admin = admin;
            f.File = file;
            f.Args = args;
            return f;
        }

        // ── 主入口：按 Provider / 事件 ID / 消息关键字依次匹配 ──
        public static Advice For(LogItem e)
        {
            if (e == null) return Generic("", 0);
            string p = e.P == null ? "" : e.P;
            string m = e.Msg == null ? "" : e.Msg;
            int id = e.Id;

            // ① 并行配置错误（SideBySide 59 / 33）
            if (Has(p, "sidebyside") || Has(m, "并行配置") || Has(m, "激活上下文") || Has(m, "side-by-side") || Has(m, "dependent assembly"))
                return SideBySide();

            // ② Windows 更新安装失败（WindowsUpdateClient 20 / 16）
            if ((Has(p, "windowsupdate") || Has(p, "update orchestrator") || Has(p, "wuau")) &&
                (id == 20 || id == 16 || Has(m, "失败") || Has(m, "failed") || Has(m, "错误")))
                return UpdateFail();

            // ③ 应用崩溃（.NET Runtime 1026 / Application Error 1000）
            if (Has(p, ".net runtime") || Has(p, "netruntime") || id == 1026 || (Has(p, "application error") && id == 1000))
                return AppCrash();

            // ④ 应用无响应（Application Hang 1002）
            if (Has(p, "application hang") || (id == 1002 && Has(m, "响应")))
                return AppHang();

            // ⑤ 蓝屏 / 意外断电（Kernel-Power 41 / 6008 / BugCheck 1001）
            if ((Has(p, "kernel-power") && id == 41) || (Has(p, "bugcheck") && id == 1001) || id == 6008 ||
                Has(m, "bugcheck") || Has(m, "蓝屏"))
                return Crash();

            // ⑥ 服务启动失败 / 意外终止（服务控制管理器 7000/7009/7011/7031/7034）
            if (IdIs(id, new int[] { 7000, 7001, 7009, 7011, 7023, 7024, 7031, 7034, 7043 }) &&
                (Has(p, "service control manager") || Has(p, "services") || Has(p, "scm")))
                return ServiceFail();

            // ⑦ 磁盘 I/O 错误（disk / Ntfs / volmgr 51/98/55/129）
            if (HasAny(p, new string[] { "disk", "ntfs", "volmgr", "volsnap", "storahci", "stornvme", "storport", "partmgr", "chkdsk" }) &&
                (IdIs(id, new int[] { 7, 9, 11, 51, 52, 55, 98, 129, 137, 140, 161 }) || Has(m, "坏道") || Has(m, "i/o")))
                return DiskFail();

            // ⑧ 存储空间 / 卷（153/157，或消息里直接写着空间不足）
            if (IdIs(id, new int[] { 153, 157 }) || Has(m, "空间不足") || Has(m, "磁盘空间") || Has(m, "disk full"))
                return LowSpace();

            // ⑨ 网络（Dhcp / Tcpip / DNS 1001/4227/1014/4087）
            if (HasAny(p, new string[] { "dhcp", "tcpip", "dns", "dnscache", "netbt", "ndis", "wlan" }) &&
                (IdIs(id, new int[] { 1001, 1003, 1014, 4087, 4227 }) || Has(m, "地址租约") || Has(m, "地址冲突") || Has(m, "解析")))
                return NetFail();

            // ⑩ 打印（PrintService / Print 372/808/4909）
            if ((Has(p, "printservice") || Has(p, "print") || Has(p, "spooler")) &&
                (IdIs(id, new int[] { 372, 4909, 808, 824, 842 }) || Has(m, "打印")))
                return PrintFail();

            // ⑪ 时间服务（129/134/50）
            if ((Has(p, "time-service") || Has(p, "w32time") || Has(p, "time service")) &&
                (IdIs(id, new int[] { 36, 37, 38, 50, 129, 134 }) || Has(m, "时间")))
                return TimeFail();

            // ⑫ DCOM 10016
            if (id == 10016 && (Has(p, "distributedcom") || Has(p, "dcom")))
                return Dcom();

            return Generic(p, id);
        }

        // ── ① 并行配置错误 ──
        static Advice SideBySide()
        {
            string cause = "系统启动该程序时找不到它声明的「并行程序集」：最常见是没有安装对应版本的 Microsoft Visual C++ 运行库" +
                           "（x86 与 x64 要分别装），其次是程序自带的 *.manifest 或私有 DLL 被删除、被安全软件隔离，或升级后程序路径变了。";
            string[] steps = new string[]
            {
                "记下消息里被引用的程序完整路径（例如 C:\\Program Files\\...\\xxx.exe），确认这是哪个软件、最近有没有升级或搬动位置。",
                "打开「控制面板 → 程序和功能」，检查是否装了对应年份的 Microsoft Visual C++ 运行库；32 位（x86）与 64 位（x64）两个都要装，缺哪个补哪个，装完重启。",
                "若是刚安装 / 刚升级的软件报错，直接卸载后重新安装该软件 —— 安装包会自带它需要的运行库。",
                "开始菜单搜索「命令提示符」→ 右键「以管理员身份运行」→ 输入 sfc /scannow 回车，扫描到 100% 后重启。",
                "仍然报错时点下方两个「下载 VC++ 运行库」按钮补齐 x64 / x86，或用「系统修复」模块跑一次 SFC / DISM 预设。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("下载 VC++ 运行库 x64", false, "https://aka.ms/vs/17/release/vc_redist.x64.exe", ""),
                Act("下载 VC++ 运行库 x86", false, "https://aka.ms/vs/17/release/vc_redist.x86.exe", ""),
                Act("运行 sfc /scannow", true, "cmd.exe", "/c sfc /scannow & echo. & pause"),
                Act("打开程序和功能", false, "appwiz.cpl", "")
            };
            return Make("并行配置错误（SideBySide 59/33）：程序缺少 VC++ 运行库或清单损坏", cause, steps, acts);
        }

        // ── ② Windows 更新安装失败 ──
        static Advice UpdateFail()
        {
            string cause = "更新包下载不完整（SoftwareDistribution 缓存损坏）、系统组件存储 WinSxS 有损坏、" +
                           "Windows Update / BITS / Cryptographic 服务被停用，或 C 盘剩余空间不足，都会让更新反复安装失败。";
            string[] steps = new string[]
            {
                "先看 C 盘剩余空间，至少留 10 GB；点「打开 Windows 更新」页面上方的「临时文件」清理后再试。",
                "以管理员身份运行 DISM /Online /Cleanup-Image /RestoreHealth 修复系统映像（约 5~20 分钟，中途别关窗口）。",
                "清理更新缓存：net stop wuauserv → 删除 C:\\Windows\\SoftwareDistribution\\Download 里的内容 → net start wuauserv（下面按钮一键完成）。",
                "打开「设置 → 系统 → 疑难解答 → 其他疑难解答」，运行「Windows 更新」疑难解答。",
                "回到 Windows 更新页面点「检查更新」；仍失败就记下 KB 号，去 Microsoft 更新目录下载离线补丁手动安装。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("修复系统映像（DISM）", true, "cmd.exe", "/c DISM /Online /Cleanup-Image /RestoreHealth & echo. & pause"),
                Act("清空更新缓存并重启服务", true, "cmd.exe",
                    "/c net stop wuauserv & net stop bits & rd /s /q %windir%\\SoftwareDistribution\\Download & net start bits & net start wuauserv & echo. & pause"),
                Act("运行更新疑难解答", true, "msdt.exe", "/id WindowsUpdateDiagnostic"),
                Act("打开 Windows 更新", false, "ms-settings:windowsupdate", "")
            };
            return Make("Windows 更新安装失败（WindowsUpdateClient 20/16）", cause, steps, acts);
        }

        // ── ③ 应用崩溃（.NET Runtime 1026 / Application Error 1000）──
        static Advice AppCrash()
        {
            string cause = "消息里的「异常类型」和「出错模块（faulting module）」是关键：1026 多为该程序自身未处理的 .NET 异常，" +
                           "或缺少对应版本的 .NET 运行库；1000 若出错模块是第三方 DLL（输入法、插件、安全软件注入），问题就出在那个组件而不是系统。";
            string[] steps = new string[]
            {
                "记下消息中的「应用程序名 / 模块名 / 异常代码」，这三个词决定了排查方向。",
                "该程序若是 .NET 程序（安装目录里有 .dll.config 或 *.runtimeconfig.json），安装对应版本的 .NET 桌面运行时后重启电脑。",
                "到「程序和功能」把该程序修复或升级到最新版；仍然崩溃就彻底卸载后重装。",
                "关闭该程序的第三方插件 / 加载项（Office 加载项、CAD 插件、浏览器扩展、输入法）后再复现。",
                "出错模块是显卡或安全软件的 DLL 时，更新显卡驱动、临时退出安全软件验证。",
                "程序自带日志（一般在 %APPDATA%\\程序名\\logs）最后几行通常直接写着原因，可整理后反馈给厂商。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("打开程序和功能", false, "appwiz.cpl", ""),
                Act("下载 .NET 桌面运行时", false, "https://dotnet.microsoft.com/zh-cn/download/dotnet", ""),
                Act("运行 sfc /scannow", true, "cmd.exe", "/c sfc /scannow & echo. & pause")
            };
            return Make("应用程序崩溃（.NET Runtime 1026 / Application Error 1000）", cause, steps, acts);
        }

        // ── ④ 应用无响应 ──
        static Advice AppHang()
        {
            string cause = "该程序在界面上长时间不响应，被系统判定为挂起：程序自身死锁、第三方插件冲突、" +
                           "等待磁盘或网络共享超时、运行库版本不匹配都会触发。";
            string[] steps = new string[]
            {
                "打开任务管理器结束该程序的残留进程（残留进程会让下次启动继续卡）。",
                "到「程序和功能」修复或升级该程序 —— 老版本在新系统上常见这个问题。",
                "禁用第三方插件 / 宏 / 加载项后再复现，确认是不是插件引起的。",
                "若程序会打开网络共享或数据库，先在资源管理器里打开该路径，确认不是卡在等网络超时。",
                "反复出现就卸载重装，并检查安全软件的实时扫描是否拖慢了它的安装目录。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("打开任务管理器", false, "taskmgr.exe", ""),
                Act("打开程序和功能", false, "appwiz.cpl", ""),
                Act("下载 .NET 桌面运行时", false, "https://dotnet.microsoft.com/zh-cn/download/dotnet", "")
            };
            return Make("应用程序无响应（Application Hang 1002）", cause, steps, acts);
        }

        // ── ⑤ 蓝屏 / 意外断电 ──
        static Advice Crash()
        {
            string cause = "Kernel-Power 41 表示系统没走正常关机流程就掉电或死机（电源、内存、过热、驱动都可能）；" +
                           "6008 记录上次关机是意外的；BugCheck 1001 存的是蓝屏错误码（如 0x0000007E）。三条常一起出现，重点查供电与内存。";
            string[] steps = new string[]
            {
                "记下 BugCheck 1001 消息里的错误码与可疑驱动名 —— 0x0000009F 多为电源管理，0x0000007E/0x00000050 多家内存与驱动。",
                "开始菜单搜索「Windows 内存诊断」→「立即重启并检查问题」，检测结果在重启后的通知里。",
                "以管理员身份运行 chkdsk C: /f /r，同意下次重启时执行（耗时较长，别中途断电）。",
                "在设备管理器更新或回滚显卡、芯片组驱动；关闭超频 / XMP 后再观察是否复现。",
                "「控制面板 → 电源选项 → 选择电源按钮的功能」里取消勾选「启用快速启动」，再关机测试。",
                "打开「系统修复」模块跑一次「蓝屏 / 崩溃」预设，一次性完成转储设置、崩溃检查与驱动核对。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("内存诊断（重启后检测）", true, "mdsched.exe", ""),
                Act("检查磁盘 chkdsk C: /f /r", true, "cmd.exe", "/c chkdsk C: /f /r & echo. & pause"),
                Act("打开电源选项", false, "powercfg.cpl", ""),
                Act("查看蓝屏转储设置", true, "SystemPropertiesAdvanced.exe", "")
            };
            return Make("非正常关机 / 蓝屏（Kernel-Power 41 · 6008 · BugCheck 1001）", cause, steps, acts);
        }

        // ── ⑥ 服务启动失败 / 意外终止 ──
        static Advice ServiceFail()
        {
            string cause = "7000、7009 是服务没能启动或启动超时（可执行路径不对、依赖服务没起来、登录账户密码过期）；" +
                           "7011 是服务等待响应超时；7031、7034 表示服务自身崩溃退出，多半是该服务对应的程序或驱动有问题。";
            string[] steps = new string[]
            {
                "消息里会写明服务名：打开「服务」管理器找到它，核对「可执行文件路径」指向的文件是否还存在。",
                "右键「属性 → 依存关系」，确认它依赖的服务都已启动、启动类型不是「禁用」。",
                "以管理员身份开命令提示符执行 net start \"服务名\"，按返回码判断：5=权限不足、1067=进程异常退出、1069=账户密码错。",
                "1069 就在服务属性「登录」页重新输入正确的账户与密码；5 则给该账户补上「作为服务登录」权限。",
                "服务程序本身损坏时修复或重装对应软件，最后跑一次 sfc /scannow 修系统文件。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("打开服务管理器", false, "services.msc", ""),
                Act("运行 sfc /scannow", true, "cmd.exe", "/c sfc /scannow & echo. & pause"),
                Act("修复系统映像（DISM）", true, "cmd.exe", "/c DISM /Online /Cleanup-Image /RestoreHealth & echo. & pause")
            };
            return Make("服务启动失败 / 意外终止（服务控制管理器 7000/7009/7011/7031/7034）", cause, steps, acts);
        }

        // ── ⑦ 磁盘 I/O 错误 ──
        static Advice DiskFail()
        {
            string cause = "51 表示磁盘 I/O 请求失败（坏道、数据线接触不良、SSD 掉盘），55、98 是 NTFS 文件系统结构损坏，" +
                           "129 是磁盘被重置（多为硬件或线材问题）。数据安全优先于修复。";
            string[] steps = new string[]
            {
                "先把这块盘上的重要资料复制到别的盘或移动硬盘 —— 硬件故障只会越来越重。",
                "以管理员身份运行 chkdsk C: /f /r，同意下次重启时执行（可能几十分钟，中途别断电）。",
                "点「查看磁盘健康（SMART）」：重映射扇区、待映射扇区不为 0 就要准备换盘。",
                "台式机重新插拔 SATA 数据线与电源线、换一个主板接口；笔记本 SSD 检查是否插紧。",
                "SSD 到厂商官网更新固件，并把主板存储驱动 / BIOS 升到较新版本。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("检查磁盘 chkdsk C: /f /r", true, "cmd.exe", "/c chkdsk C: /f /r & echo. & pause"),
                Act("查看磁盘健康（SMART）", false, "powershell.exe",
                    "-NoProfile -Command \"Get-PhysicalDisk | Format-Table FriendlyName,MediaType,HealthStatus,OperationalStatus; Read-Host '按回车关闭'\""),
                Act("打开磁盘管理", true, "diskmgmt.msc", ""),
                Act("备份：打开资源管理器", false, "explorer.exe", "")
            };
            return Make("磁盘 I/O 错误（Disk / Ntfs / volmgr 51/98/55/129）", cause, steps, acts);
        }

        // ── ⑧ 存储空间 / 卷 ──
        static Advice LowSpace()
        {
            string cause = "系统卷剩余空间低于阈值：卷影副本（系统还原点）、更新缓存或临时文件把盘写满，" +
                           "也可能是卷本身处于「需要修复」状态。空间不足会让更新、打印、备份一起失败。";
            string[] steps = new string[]
            {
                "打开「此电脑」看各分区剩余空间，C 盘建议保留 15% 或 20 GB 以上。",
                "点「打开存储设置」→「临时文件」，勾选临时文件、下载、以前的 Windows 安装后清理。",
                "收一收占地方的：系统保护（还原点）占用上限、「Windows.old」、休眠文件（管理员执行 powercfg /h off）。",
                "磁盘管理里确认卷状态，显示「需要修复」时以管理员身份运行 chkdsk C: /f。",
                "长期不够用就扩容或加盘，把个人数据与软件缓存目录迁到其他分区。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("打开存储设置", false, "ms-settings:storagesense", ""),
                Act("磁盘清理（cleanmgr）", true, "cleanmgr.exe", "/d C:"),
                Act("打开磁盘管理", true, "diskmgmt.msc", ""),
                Act("检查磁盘 chkdsk C: /f", true, "cmd.exe", "/c chkdsk C: /f & echo. & pause")
            };
            return Make("磁盘空间不足 / 卷异常（153/157）", cause, steps, acts);
        }

        // ── ⑨ 网络（DHCP / TCP/IP / DNS）──
        static Advice NetFail()
        {
            string cause = "1014（名称解析超时）说明本机向 DNS 查询没有回应，多为 DNS 地址不可达或网络丢包；" +
                           "Dhcp 1001 表示拿不到或冲突了 IP；Tcpip 4227 / 4087 常是地址重复、端口耗尽，多见于路由器 DHCP 地址池太小或网卡驱动异常。";
            string[] steps = new string[]
            {
                "先确认链路正常（网口灯、路由器指示灯），点「打开网络连接」看适配器是否已连接。",
                "管理员命令提示符执行 ipconfig /release，再 ipconfig /renew 重新获取地址。",
                "执行 ipconfig /flushdns 清缓存，并把网卡 DNS 改成 223.5.5.5 / 119.29.29.29 再试。",
                "进路由器后台把 DHCP 地址池调大（不少于在线设备数），或给本机设一个固定地址排除冲突。",
                "最后重置网络：netsh winsock reset 与 netsh int ip reset，然后重启电脑。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("释放并续订 IP", true, "cmd.exe", "/c ipconfig /release & ipconfig /renew & echo. & pause"),
                Act("刷新 DNS 并重置 Winsock", true, "cmd.exe",
                    "/c ipconfig /flushdns & netsh winsock reset & netsh int ip reset & echo. & pause"),
                Act("打开网络连接", false, "ncpa.cpl", "")
            };
            return Make("网络地址 / DNS 异常（DHCP · TCP/IP · DNS 1001/4227/1014/4087）", cause, steps, acts);
        }

        // ── ⑩ 打印后台处理程序 ──
        static Advice PrintFail()
        {
            string cause = "372 是打印作业被后台处理程序放弃（队列里卡了坏作业、驱动不匹配），" +
                           "808、4909 多为打印处理器或驱动加载失败。清空队列 + 用厂商原厂驱动重装通常能一次解决。";
            string[] steps = new string[]
            {
                "先一键重启打印服务并清空 C:\\Windows\\System32\\spool\\PRINTERS 队列（点下方第一个按钮）。",
                "到「设置 → 蓝牙和其他设备 → 打印机和扫描仪」取消卡住的作业，再打印测试页。",
                "驱动不匹配就删除该打印机，到厂商官网下载对应型号与系统位数的驱动重装，不要用通用 PCL 将就。",
                "网络打印机确认 IP 没变（打印机面板可打印配置页），必要时设成固定 IP 并按 IP 重建端口。",
                "仍然异常时用「打印雷达」模块做一次驱动体检与端口核对。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("重启打印服务并清空队列", true, "cmd.exe",
                    "/c net stop spooler & del /q %windir%\\System32\\spool\\PRINTERS\\*.* & net start spooler & echo. & pause"),
                Act("打开打印机设置", false, "ms-settings:printers", ""),
                Act("打开服务管理器", false, "services.msc", "")
            };
            return Make("打印后台处理程序异常（PrintService 372/808/4909）", cause, steps, acts);
        }

        // ── ⑪ 时间同步 ──
        static Advice TimeFail()
        {
            string cause = "129、134 表示时间服务找不到可用时间源或与源偏差过大（时区被改、主板电池没电、UDP 123 被防火墙或代理拦截）；" +
                           "50 是时间服务被异常停止。时间不准会连带 HTTPS 证书报错、域登录失败。";
            string[] steps = new string[]
            {
                "先核对「日期和时间」里的时区（中国是 UTC+08:00），时区错也会报这个事件。",
                "打开「服务」管理器，确认 Windows Time（w32time）启动类型是「自动」且已启动。",
                "管理员命令提示符执行 w32tm /resync 立即同步；提示「计算机未重新同步」说明时间源不可达。",
                "换国内时间源：w32tm /config /manualpeerlist:\"ntp.aliyun.com,ntp1.aliyun.com\" /syncfromflags:manual /reliable:yes /update，再重启 w32time 服务。",
                "仍不同步就检查防火墙是否放行出站 UDP 123；台式机顺便换一颗主板 CR2032 电池（关机后时间归零就是它）。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("立即同步时间", true, "cmd.exe", "/c net start w32time & w32tm /resync & echo. & pause"),
                Act("换时间源并重新同步", true, "cmd.exe",
                    "/c w32tm /config /manualpeerlist:\"ntp.aliyun.com,ntp1.aliyun.com\" /syncfromflags:manual /reliable:yes /update & net stop w32time & net start w32time & w32tm /resync & echo. & pause"),
                Act("打开日期和时间", false, "timedate.cpl", "")
            };
            return Make("系统时间同步失败（Time-Service 129/134/50）", cause, steps, acts);
        }

        // ── ⑫ DCOM 10016 ──
        static Advice Dcom()
        {
            string cause = "某进程调用了没有对该账户开放「本地启动 / 本地激活」权限的 COM 组件。" +
                           "Windows 自带组件（RuntimeBroker、ShellServiceHost 等）经常报这条，只要相关功能正常，属于已知噪音，可以不管。";
            string[] steps = new string[]
            {
                "先判断有没有实际故障：打印、蓝牙、商店应用等功能正常时，这条日志可以直接忽略。",
                "只有功能异常才处理：消息里会给出 CLSID / APPID 与账户名，复制到注册表搜索即可定位组件。",
                "运行 dcomcnfg 打开「组件服务 → 计算机 → 我的电脑 → DCOM 配置」，按 APPID 找到该组件。",
                "右键「属性 → 安全 → 启动和激活权限」，把消息里的账户加进去并勾选「本地启动」「本地激活」。",
                "改系统组件权限有风险，动之前先在注册表里导出备份；不确定就保持原样。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("打开组件服务（dcomcnfg）", false, "dcomcnfg.exe", ""),
                Act("打开注册表编辑器", true, "regedit.exe", "")
            };
            return Make("DCOM 组件权限不足（DistributedCOM 10016，多半无害）", cause, steps, acts);
        }

        // ── 兜底：通用排查 ──
        static Advice Generic(string prov, int id)
        {
            string who = string.IsNullOrEmpty(prov) ? "" : prov + " · ";
            string cause = "这条事件不在内置知识库的常见故障清单里。绝大多数「错误 / 警告」是某个程序或驱动的一次性失败，" +
                           "需要结合事件属性（任务类别、进程、用户）与出现频率判断；级别为「提示」的事件一般可以直接忽略。";
            string[] steps = new string[]
            {
                "双击该事件查看完整消息，记下「来源」「事件 ID」以及消息里的程序名 / 路径。",
                "点「复制诊断信息」，把来源 + 事件 ID 一起搜索，或到微软 Learn 的 Windows 错误码文档里查含义。",
                "打开「事件查看器」在对应日志上按该事件 ID 筛选，看同一时间点还有哪些事件，往往能串出因果。",
                "用「系统修复」模块跑一次 SFC / DISM 预设，先排除系统文件损坏。",
                "回顾最近 3 天新装的软件、驱动或系统更新，必要时卸载回退再观察是否复现。"
            };
            FixAction[] acts = new FixAction[]
            {
                Act("运行 sfc /scannow", true, "cmd.exe", "/c sfc /scannow & echo. & pause"),
                Act("修复系统映像（DISM）", true, "cmd.exe", "/c DISM /Online /Cleanup-Image /RestoreHealth & echo. & pause"),
                Act("打开程序和功能", false, "appwiz.cpl", ""),
                Act("打开系统信息（msinfo32）", false, "msinfo32.exe", "")
            };
            string title = id > 0 ? "通用排查：" + who + "事件 ID " + id : "通用排查：这条事件的诊断建议";
            return Make(title, cause, steps, acts);
        }
    }

    // ═══════════ 「问题诊断与修复建议」弹窗 ═══════════
    //   双击日志行 / 按 Enter / 点「诊断与修复建议」按钮都会打开它
    public class AdviceForm : Form
    {
        readonly LogItem item;
        readonly LogAdvice.Advice advice;
        readonly List<GButton> fixBtn = new List<GButton>();

        Label lblTitle, lblMeta, hdrCause, hdrSteps, hdrMsg, lblCauseText, lblStepText;
        Panel pnlCause, pnlSteps, pnlMsg, pnlBottom, pnlStepScroll;
        TextBox txtMsg;
        GButton btnCopy, btnEvtx;

        public AdviceForm(LogItem item)
        {
            this.item = item == null ? DemoItem() : item;
            advice = LogAdvice.For(this.item);
            Text = "问题诊断与修复建议";
            BackColor = Pal.Bg;
            Font = Pal.FontUI(9F, FontStyle.Regular);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(860, 620);
            BuildUi();
            LayoutAll();
            try { ActiveControl = btnCopy; } catch { }   // 别让只读消息框抢焦点（否则文字会被整段选中变蓝）
            txtMsg.TabStop = false;
            Shown += delegate
            {
                try { txtMsg.SelectionStart = 0; txtMsg.SelectionLength = 0; btnCopy.Focus(); } catch { }
            };
        }

        // 外壳自检用：一条 SideBySide 59 的示例事件（公开、无参数）
        public static LogItem DemoItem()
        {
            LogItem it = new LogItem();
            it.T = DateTime.Now.AddMinutes(-6).ToString("yyyy-MM-dd HH:mm:ss");
            it.Lv = "error";
            it.P = "SideBySide";
            it.Log = "Application";
            it.Id = 59;
            it.Cat = "应用";
            it.Msg = "\"C:\\Program Files\\Office6\\wps.exe\" 的激活上下文生成失败。找不到依赖项或找不到组件。\r\n" +
                     "依赖项 Microsoft.VC90.CRT,processorArchitecture=\"x86\",publicKeyToken=\"1fc8b3b9a1e18e3b\",type=\"win32\",version=\"9.0.21022.8\"。\r\n" +
                     "（示例事件，仅用于「问题诊断与修复建议」弹窗的界面自检）";
            return it;
        }

        void BuildUi()
        {
            lblTitle = new Label();
            lblTitle.AutoSize = false;
            lblTitle.AutoEllipsis = true;
            lblTitle.TextAlign = ContentAlignment.MiddleLeft;
            lblTitle.Font = Pal.FontUI(15F, FontStyle.Bold);
            lblTitle.ForeColor = Pal.Text;
            lblTitle.BackColor = Color.Transparent;
            lblTitle.Text = advice.Title;
            Controls.Add(lblTitle);

            lblMeta = new Label();
            lblMeta.AutoSize = false;
            lblMeta.AutoEllipsis = true;
            lblMeta.TextAlign = ContentAlignment.MiddleLeft;
            lblMeta.Font = Pal.FontUI(8.5F, FontStyle.Regular);
            lblMeta.ForeColor = Pal.Sub;
            lblMeta.BackColor = Color.Transparent;
            lblMeta.Text = MetaLine();
            Controls.Add(lblMeta);

            pnlCause = Section("可能原因", out hdrCause);
            lblCauseText = Body();
            lblCauseText.Text = advice.Cause;
            pnlCause.Controls.Add(lblCauseText);
            Controls.Add(pnlCause);

            pnlSteps = Section("处理步骤（按顺序做，每一步都有对应入口）", out hdrSteps);
            pnlStepScroll = new Panel();
            pnlStepScroll.BackColor = Pal.Card;
            pnlStepScroll.AutoScroll = true;
            pnlSteps.Controls.Add(pnlStepScroll);
            lblStepText = Body();
            lblStepText.Text = StepsText();
            pnlStepScroll.Controls.Add(lblStepText);
            Controls.Add(pnlSteps);

            pnlMsg = Section("原始事件消息（供核对，最多显示 1200 字）", out hdrMsg);
            txtMsg = new TextBox();
            txtMsg.Multiline = true;
            txtMsg.ReadOnly = true;
            txtMsg.BorderStyle = BorderStyle.None;
            txtMsg.BackColor = Pal.CardAlt;
            txtMsg.ForeColor = Pal.Sub;
            txtMsg.Font = Pal.FontUI(8.75F, FontStyle.Regular);
            txtMsg.ScrollBars = ScrollBars.Vertical;
            txtMsg.Text = Cut(MsgText(), 1200);
            pnlMsg.Controls.Add(txtMsg);
            Controls.Add(pnlMsg);

            pnlBottom = new Panel();
            pnlBottom.BackColor = Pal.Bg;
            Controls.Add(pnlBottom);

            btnCopy = new GButton("复制诊断信息");
            btnCopy.Kind = 0;
            btnCopy.Click += delegate { CopyAll(); };
            pnlBottom.Controls.Add(btnCopy);

            btnEvtx = new GButton("打开事件查看器");
            btnEvtx.Kind = 0;
            btnEvtx.Click += delegate { OpenEvtx(); };
            pnlBottom.Controls.Add(btnEvtx);

            int n = advice.Actions.Count > 4 ? 4 : advice.Actions.Count;
            for (int i = 0; i < n; i++)
            {
                LogAdvice.FixAction a = advice.Actions[i];
                GButton b = new GButton(a.Text);
                b.Kind = 1;
                b.Tag = a;
                b.Click += delegate(object s, EventArgs e)
                {
                    Control c = s as Control;
                    if (c != null && c.Tag is LogAdvice.FixAction) RunFix((LogAdvice.FixAction)c.Tag);
                };
                pnlBottom.Controls.Add(b);
                fixBtn.Add(b);
            }
        }

        // 白卡片 + 小标题
        Panel Section(string title, out Label hdr)
        {
            Panel p = new Panel();
            p.BackColor = Pal.Card;
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                Panel self = (Panel)s;
                using (Pen pen = new Pen(Pal.Line))
                    e.Graphics.DrawRectangle(pen, 0, 0, self.Width - 1, self.Height - 1);
            };
            hdr = new Label();
            hdr.AutoSize = false;
            hdr.TextAlign = ContentAlignment.MiddleLeft;
            hdr.Font = Pal.FontUI(9.5F, FontStyle.Bold);
            hdr.ForeColor = Pal.Primary;
            hdr.BackColor = Color.Transparent;
            hdr.Text = title;
            p.Controls.Add(hdr);
            return p;
        }

        static Label Body()
        {
            Label l = new Label();
            l.AutoSize = false;
            l.TextAlign = ContentAlignment.TopLeft;
            l.Font = Pal.FontUI(9F, FontStyle.Regular);
            l.ForeColor = Pal.Text;
            l.BackColor = Color.Transparent;
            return l;
        }

        static string Cut(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length <= n) return s;
            return s.Substring(0, n) + "…（已截断，完整内容可点「复制诊断信息」获取）";
        }

        static string Dash(string s) { return string.IsNullOrEmpty(s) ? "—" : s; }

        string MsgText() { return item.Msg == null ? "" : item.Msg; }

        string MetaLine()
        {
            return Dash(item.T) + "　·　" + Dash(item.LvName) + "　·　" + Dash(item.P) + "（来源）　·　事件 ID " +
                   item.Id + "　·　日志 " + Dash(item.Log);
        }

        string StepsText()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < advice.Steps.Count; i++)
            {
                sb.Append(i + 1).Append(". ").Append(advice.Steps[i]);
                if (i < advice.Steps.Count - 1) sb.Append("\r\n\r\n");
            }
            return sb.ToString();
        }

        static int Measure(string s, int width, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Size sz = TextRenderer.MeasureText(s, f, new Size(Math.Max(40, width), 20000),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding);
            return sz.Height + 6;
        }

        void LayoutAll()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            int px = 18, gap = 10;
            int iw = w - px * 2;
            int y = 14;
            lblTitle.SetBounds(px, y, iw, 28);
            y += 30;
            lblMeta.SetBounds(px, y, iw, 18);
            y += 24;

            int bottomH = 96;   // 底部按钮最多两行，避免长文案被截断
            int innerW = iw - 28;
            Font body = Pal.FontUI(9F, FontStyle.Regular);
            int causeH = Measure(advice.Cause, innerW, body) + 40;
            if (causeH < 80) causeH = 80;
            if (causeH > 132) causeH = 132;
            int msgH = 116;
            int avail = h - bottomH - 12 - y - gap * 2;
            int stepsH = avail - causeH - msgH;
            if (stepsH < 120) { causeH = 80; stepsH = avail - causeH - msgH; }
            if (stepsH < 80) stepsH = 80;

            pnlCause.SetBounds(px, y, iw, causeH);
            hdrCause.SetBounds(14, 7, innerW, 20);
            lblCauseText.SetBounds(14, 28, innerW, causeH - 36);
            y += causeH + gap;

            pnlSteps.SetBounds(px, y, iw, stepsH);
            hdrSteps.SetBounds(14, 7, innerW, 20);
            pnlStepScroll.SetBounds(14, 28, innerW, stepsH - 36);
            int sh = Measure(StepsText(), innerW - 24, body);
            lblStepText.SetBounds(0, 0, innerW - 24, Math.Max(sh, 10));
            y += stepsH + gap;

            pnlMsg.SetBounds(px, y, iw, msgH);
            hdrMsg.SetBounds(14, 7, innerW, 20);
            txtMsg.SetBounds(14, 28, innerW, msgH - 36);

            pnlBottom.SetBounds(0, h - bottomH, w, bottomH);
            LayoutButtons();
        }

        void LayoutButtons()
        {
            List<GButton> all = new List<GButton>();
            all.Add(btnCopy);
            all.Add(btnEvtx);
            for (int i = 0; i < fixBtn.Count; i++) all.Add(fixBtn[i]);

            int padX = 18, gapB = 8, bh = 32, rowH = 40;
            int w = pnlBottom.Width - padX * 2;
            int perRow = all.Count > 3 ? 3 : Math.Max(1, all.Count);
            int rows = (all.Count + perRow - 1) / perRow;
            int by = Math.Max(8, (pnlBottom.Height - (rows * rowH - (rowH - bh))) / 2);
            for (int r = 0; r < rows; r++)
            {
                int start = r * perRow;
                int cnt = Math.Min(perRow, all.Count - start);
                int cw = (w - gapB * (cnt - 1)) / cnt;
                for (int i = 0; i < cnt; i++)
                    all[start + i].SetBounds(padX + i * (cw + gapB), by + r * rowH, cw, bh);
            }
        }

        // ── 复制诊断信息 ──
        string CopyText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("【问题】" + advice.Title);
            sb.AppendLine("【事件】" + MetaLine());
            sb.AppendLine();
            sb.AppendLine("【可能原因】");
            sb.AppendLine(advice.Cause);
            sb.AppendLine();
            sb.AppendLine("【处理步骤】");
            for (int i = 0; i < advice.Steps.Count; i++)
                sb.AppendLine("  " + (i + 1) + ". " + advice.Steps[i]);
            if (advice.Actions.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("【一键动作】");
                for (int i = 0; i < advice.Actions.Count; i++)
                    sb.AppendLine("  - " + advice.Actions[i].Text + (advice.Actions[i].Admin ? "（需管理员）" : ""));
            }
            sb.AppendLine();
            sb.AppendLine("【原始消息】");
            sb.AppendLine(MsgText());
            return sb.ToString();
        }

        void CopyAll()
        {
            try
            {
                Clipboard.SetText(CopyText());
                Dlg.Show(this, "已复制：问题标题、可能原因、处理步骤、一键动作与原始消息都在剪贴板里，可直接粘贴到工单或聊天窗口。",
                    "已复制", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Dlg.Show(this, "复制失败：" + ex.Message, "复制诊断信息", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void OpenEvtx()
        {
            try { Process.Start("eventvwr.msc"); }
            catch (Exception ex)
            {
                Dlg.Show(this, "打开事件查看器失败：" + ex.Message + "\r\n\r\n可手动按 Win+R 输入 eventvwr.msc 打开。",
                    "打开事件查看器", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ── 一键动作：先确认，再按需提权执行；UAC 被取消时提示"已取消" ──
        void RunFix(LogAdvice.FixAction a)
        {
            if (a == null || string.IsNullOrEmpty(a.File)) return;
            string ask = "将执行：" + a.Text + "\r\n\r\n" + a.File + (string.IsNullOrEmpty(a.Args) ? "" : " " + a.Args) + "\r\n\r\n";
            ask += a.Admin ? "该操作需要管理员权限，会弹出 UAC 授权窗口，请点「是」继续。" : "该操作不需要管理员权限。";
            if (Dlg.Show(this, ask, "确认执行", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(a.File, a.Args == null ? "" : a.Args);
                psi.UseShellExecute = true;
                if (a.Admin) psi.Verb = "runas";
                Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223)
                    Dlg.Show(this, "已取消：没有授权管理员权限，该操作未执行。", "已取消", MessageBoxButtons.OK, MessageBoxIcon.Information);
                else
                    Dlg.Show(this, "无法启动该动作：" + ex.Message + "\r\n\r\n可手动执行：" + a.File + " " + a.Args,
                        "执行失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                Dlg.Show(this, "执行失败：" + ex.Message, "执行失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
