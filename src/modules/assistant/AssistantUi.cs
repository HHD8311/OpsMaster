// ============================================================
//  智能问答（SmartAssist）—— 界面
//  左侧四个子页：问答 · 教它 · 知识库 · 待学习
//  问答页是对话式气泡：答案下面直接给「执行动作 / 打开模块 / 有用 / 没用」
//  编译器为 .NET Framework 4.0 自带 csc（C# 5），不要用 C# 6+ 语法
// ============================================================
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SmartAssist
{
    public class MainForm : Form
    {
        private const string PageTitle = "智能问答";
        private const string PageSub = "SmartAssist   ·   本地知识库问答 · 教它就会更聪明 · 答案可直接执行维护动作";

        private static readonly Font FBody = Fusion.Pal.FontUI(9F, FontStyle.Regular);
        private static readonly Font FMsg = Fusion.Pal.FontUI(10F, FontStyle.Regular);
        private static readonly Font FSmall = Fusion.Pal.FontUI(8.25F, FontStyle.Regular);
        private static readonly Font FHead = Fusion.Pal.FontUI(9.75F, FontStyle.Bold);

        // 与外壳的模块顺序保持一致（0 共享管家 … 11 运行库医生）
        private static readonly string[] ModNames = {
            "共享管家", "智能问答", "扫描搭档", "打印雷达", "USB 值守", "网络管家",
            "日志哨兵", "系统修复", "驱动备份", "注册表管理", "目录管家", "运行库医生" };
        private static readonly string[] ModIds = {
            "share", "assistant", "scan", "printer", "usb", "net",
            "log", "repair", "driver", "registry", "folder", "runtime" };

        private static readonly string[] NavText = { "问答", "教它", "知识库", "待学习" };

        private Panel _content;
        private Panel[] _pages;
        private NavItem[] _nav;
        private int _page = -1;
        private bool _laying;

        private Label _status;
        private Cap _capKb;
        private Cap _capRate;

        // 问答页（千问风格：居中对话列 + 建议卡片 + 大输入框）
        private Panel _chat;
        private TextBox _input;
        private Panel _inputCard;
        private CircleButton _btnSend;
        private readonly List<ChatBlock> _blocks = new List<ChatBlock>();
        private WelcomeBlock _welcome;

        // 教它页
        private TextBox _tQ;
        private TextBox _tKw;
        private TextBox _tA;
        private ComboBox _cMod;
        private ComboBox _cAct;

        // 知识库页
        private TextBox _kbSearch;
        private ListView _lvKb;
        private Button _btnKbDel;

        // 待学习页
        private ListView _lvUn;

        public MainForm()
        {
            InitUi();
            Welcome();
            ShowPage(StartTab);
            if (!string.IsNullOrEmpty(StartAsk)) Send(StartAsk);
            RefreshCaps();
        }

        // 截图 / 自检用：启动时直接切到第 N 个子页（0 问答 / 1 教它 / 2 知识库 / 3 待学习），并可自动问一句
        public static int StartTab;
        public static string StartAsk = "";

        // ==================== 骨架 ====================
        private void InitUi()
        {
            Text = PageTitle;
            BackColor = Fusion.Pal.Bg;
            Font = FBody;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;

            BuildHeader();

            Panel bar = new Panel { Dock = DockStyle.Bottom, Height = 38, BackColor = Fusion.Pal.Card };
            bar.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Fusion.Pal.Line)) e.Graphics.DrawLine(p, 0, 0, bar.Width, 0);
            };
            Controls.Add(bar);

            _status = new Label
            {
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(18, 0, 18, 0),
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Fusion.Pal.Card,
                Text = "就绪"
            };
            bar.Controls.Add(_status);

            Panel body = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Padding = new Padding(18, 0, 18, 12) };
            Controls.Add(body);
            body.BringToFront();

            Panel navHost = new Panel { Dock = DockStyle.Left, Width = 168, BackColor = Fusion.Pal.Bg };
            _content = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Padding = new Padding(10, 0, 0, 0) };
            body.Controls.Add(_content);
            body.Controls.Add(navHost);
            _content.BringToFront();

            BuildNav(navHost);

            _pages = new Panel[NavText.Length];
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i] = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Visible = false };
                _content.Controls.Add(_pages[i]);
            }
            BuildChatPage(_pages[0]);
            BuildTeachPage(_pages[1]);
            BuildKbPage(_pages[2]);
            BuildLearnPage(_pages[3]);

            ShowPage(0);
            try { Fusion.UiState.Attach(this); } catch { }
        }

        private void BuildHeader()
        {
            Panel header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = Fusion.Pal.Bg };
            Controls.Add(header);

            Label title = new Label
            {
                Text = PageTitle,
                AutoSize = true,
                Font = Fusion.Pal.FontUI(15F, FontStyle.Bold),
                ForeColor = Fusion.Pal.Text,
                BackColor = Color.Transparent,
                Location = new Point(22, 11)
            };
            header.Controls.Add(title);

            Label sub = new Label
            {
                Text = PageSub,
                AutoSize = true,
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(24, 43)
            };
            header.Controls.Add(sub);

            _capRate = new Cap("命中率 0%", Fusion.Pal.Sub);
            _capRate.SetBounds(header.Width - 130, 22, 112, 26);
            _capRate.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(_capRate);

            _capKb = new Cap("知识库 0 条", Fusion.Pal.Ok);
            _capKb.SetBounds(header.Width - 252, 22, 112, 26);
            _capKb.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            header.Controls.Add(_capKb);
        }

        private void BuildNav(Panel host)
        {
            _nav = new NavItem[NavText.Length];
            int y = 8;
            for (int i = 0; i < NavText.Length; i++)
            {
                NavItem it = new NavItem(NavText[i], i);
                it.SetBounds(0, y, 154, 38);
                it.Click += delegate(object s, EventArgs e) { ShowPage(((NavItem)s).Index); };
                host.Controls.Add(it);
                _nav[i] = it;
                y += 42;
            }
        }

        private void ShowPage(int idx)
        {
            if (idx < 0 || idx >= _pages.Length) return;
            _page = idx;
            for (int i = 0; i < _pages.Length; i++) _pages[i].Visible = (i == idx);
            for (int i = 0; i < _nav.Length; i++) _nav[i].Active = (i == idx);
            if (idx == 2) LoadKb();
            if (idx == 3) LoadUnmatched();
        }

        // ==================== 问答页（千问风格） ====================
        private void BuildChatPage(Panel page)
        {
            // 对话区（居中一列，最大 900）
            Panel chatHost = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, Padding = new Padding(0, 0, 0, 4) };
            page.Controls.Add(chatHost);
            _chat = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Bg, AutoScroll = true };
            _chat.Resize += delegate { LayoutChat(); };
            chatHost.Controls.Add(_chat);

            // 输入区：大圆角卡片 + 圆形发送按钮
            Panel inputHost = new Panel { Dock = DockStyle.Bottom, Height = 114, BackColor = Fusion.Pal.Bg };
            page.Controls.Add(inputHost);

            Label hint = new Label
            {
                AutoSize = false,
                Height = 18,
                Text = "本地知识库优先 · 答不上来联网（豆包 / 千问 / 免密钥检索） · Enter 发送，Shift+Enter 换行",
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                TextAlign = ContentAlignment.MiddleCenter
            };
            inputHost.Controls.Add(hint);

            _inputCard = new Panel { BackColor = Fusion.Pal.Card, Padding = new Padding(20, 14, 60, 12) };
            _inputCard.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, _inputCard.Width - 1, _inputCard.Height - 1);
                using (GraphicsPath p = Rounded(r, 16))
                using (SolidBrush b = new SolidBrush(Fusion.Pal.Card)) e.Graphics.FillPath(b, p);
                using (GraphicsPath p = Rounded(r, 16))
                using (Pen pen = new Pen(Fusion.Pal.Line)) e.Graphics.DrawPath(pen, p);
            };
            inputHost.Controls.Add(_inputCard);
            _inputCard.BringToFront();

            inputHost.Resize += delegate
            {
                int maxW = Math.Min(904, inputHost.ClientSize.Width - 8);
                int x = Math.Max(4, (inputHost.ClientSize.Width - maxW) / 2);
                int h = Math.Max(70, inputHost.ClientSize.Height - 24);
                _inputCard.SetBounds(x, 2, maxW, h);
                hint.SetBounds(x, h + 4, maxW, 18);
            };

            _input = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                BorderStyle = BorderStyle.None,
                Font = Fusion.Pal.FontUI(10.5F, FontStyle.Regular),
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                ScrollBars = ScrollBars.None,
                Tag = "plain"
            };
            _input.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && !e.Shift)
                {
                    e.SuppressKeyPress = true;
                    SendFromInput();
                }
            };
            _inputCard.Controls.Add(_input);

            _btnSend = new CircleButton();
            _btnSend.SetBounds(_inputCard.Width - 52, 14, 38, 38);
            _btnSend.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnSend.Click += delegate { SendFromInput(); };
            _inputCard.Controls.Add(_btnSend);

            // 顶部：模型胶囊 + 新对话
            Panel top = new Panel { Dock = DockStyle.Top, Height = 34, BackColor = Fusion.Pal.Bg };
            page.Controls.Add(top);

            Cap model = new Cap("本地知识库 " + (AssistantEngine.BuiltinCount + AssistantEngine.LearnedCount) + " 条 · " + AssistantOnline.ModelLabel,
                AssistantOnline.Enabled ? Fusion.Pal.Ok : Fusion.Pal.Sub);
            model.SetBounds(0, 3, 330, 24);
            top.Controls.Add(model);

            Button net = MakeButton("联网设置", false, 84);
            net.Height = 26;
            net.Click += delegate
            {
                using (OnlineSettingsForm f = new OnlineSettingsForm())
                {
                    f.ShowDialog(this);
                    model.Tone = AssistantOnline.Enabled ? Fusion.Pal.Ok : Fusion.Pal.Sub;
                    model.Text = "本地知识库 " + (AssistantEngine.BuiltinCount + AssistantEngine.LearnedCount) + " 条 · " + AssistantOnline.ModelLabel;
                    model.Invalidate();
                    RefreshCaps();
                    SetStatus("联网设置：" + AssistantOnline.ModelLabel);
                }
            };
            top.Controls.Add(net);

            Button nc = MakeButton("新对话", false, 78);
            nc.Height = 26;
            nc.Click += delegate { ClearChat(); };
            top.Controls.Add(nc);
            top.Resize += delegate
            {
                int cw = Math.Min(900, top.ClientSize.Width - 8);
                int cx = Math.Max(4, (top.ClientSize.Width - cw) / 2);
                model.Left = cx;
                nc.Left = cx + cw - nc.Width;
                net.Left = nc.Left - net.Width - 8;
            };
        }

        private void Welcome()
        {
            _chat.Controls.Clear();
            _blocks.Clear();
            _welcome = new WelcomeBlock();
            _welcome.Build(delegate(string q)
            {
                _input.Text = q;
                SendFromInput();
            });
            _chat.Controls.Add(_welcome);
            _blocks.Add(_welcome);
            LayoutChat();
            ScrollToEnd();
        }

        private void SendFromInput()
        {
            string q = (_input.Text == null ? "" : _input.Text.Trim());
            if (q.Length == 0) return;
            _input.Text = "";
            Send(q);
        }

        private void Send(string q)
        {
            DropWelcome();
            AddUser(q);

            AskResult r = AssistantEngine.Ask(q);
            if (r.IsCheckup)
            {
                Bubble b = AddAi("系统快速体检", "正在读取磁盘、内存、打印服务状态……", "现场数据 · 实时", new List<Control>());
                Fusion.Async2.Run(this, delegate
                {
                    string text = AssistantEngine.RunCheckup();
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            b.SetBody(text);
                            LayoutChat();
                            ScrollToEnd();
                            SetStatus("体检完成");
                        });
                    }
                    catch { }
                }, delegate { });
            }
            else if (r.Matched)
            {
                AddAnswerBubble(r);
            }
            else
            {
                if (AssistantOnline.Enabled)
                {
                    Bubble nb = AddAi("联网解答", "正在联网回答（" + AssistantOnline.ProviderLabel + "），请稍候……", AssistantOnline.ModelLabel, new List<Control>());
                    string qq = q;
                    Fusion.Async2.Run(this, delegate
                    {
                        string err;
                        string text = AssistantOnline.Ask(qq, out err);
                        try
                        {
                            BeginInvoke((MethodInvoker)delegate
                            {
                                if (text != null && text.Length > 0)
                                {
                                    nb.SetBody(text);
                                    nb.SetNote(AssistantOnline.LastLabel);
                                    SetStatus("联网回答完成");
                                }
                                else
                                {
                                    nb.SetBody("联网没有成功：" + err + "\r\n\r\n可以换个问法，或点顶部「联网设置」检查接口；也可以点「教它」把正确做法记下来。");
                                    nb.SetNote("联网失败");
                                    SetStatus("联网失败：" + err);
                                }
                                LayoutChat();
                                ScrollToEnd();
                            });
                        }
                        catch { }
                    }, delegate { });
                }
                else
                {
                    AddUnknownBubble(q);
                }
            }
            RefreshCaps();
        }

        private void DropWelcome()
        {
            if (_welcome == null) return;
            _chat.Controls.Remove(_welcome);
            _blocks.Remove(_welcome);
            _welcome = null;
        }

        private void AddAnswerBubble(AskResult r)
        {
            KbEntry e = r.Entry;
            List<Control> acts = new List<Control>();

            if (!string.IsNullOrEmpty(e.Action))
            {
                AssistAction a = AssistantEngine.FindAction(e.Action);
                if (a != null)
                {
                    Button run = MakeButton("执行：" + a.Name, true, 152);
                    run.Click += delegate { RunAction(a); };
                    acts.Add(run);
                }
            }
            if (e.ModuleIdx >= 1 && e.ModuleIdx < ModNames.Length)
            {
                int idx = e.ModuleIdx;
                Button go = MakeButton("打开" + ModNames[idx], false, 112);
                go.Click += delegate { GotoModule(idx); };
                acts.Add(go);
            }

            Button good = MakeButton("有用", false, 60);
            Button bad = MakeButton("没用", false, 60);
            acts.Add(good);
            acts.Add(bad);

            string note = (e.Learned ? "我教的" : "内置知识") + " · 匹配 " + r.Score + " 分";
            Bubble bubble = AddAi(e.Title, e.Answer, note, acts);

            good.Click += delegate
            {
                AssistantEngine.Feedback(e.Id, true);
                bubble.SetNote((e.Learned ? "我教的" : "内置知识") + " · 已记为有用");
                good.Enabled = false;
                bad.Enabled = false;
                SetStatus("已记录：这条回答有用");
            };
            bad.Click += delegate
            {
                AssistantEngine.Feedback(e.Id, false);
                bubble.SetNote((e.Learned ? "我教的" : "内置知识") + " · 已记为没用，可在「教它」里补一条更准的");
                good.Enabled = false;
                bad.Enabled = false;
                SetStatus("已记录：这条回答不够好");
            };

            if (r.Others != null && r.Others.Count > 0)
            {
                FlowLayoutPanel rel = new FlowLayoutPanel { WrapContents = false, AutoScroll = false, BackColor = Color.Transparent };
                Label lb = new Label
                {
                    Text = "相关：",
                    AutoSize = true,
                    Font = FSmall,
                    ForeColor = Fusion.Pal.Sub,
                    Margin = new Padding(0, 5, 2, 0)
                };
                rel.Controls.Add(lb);
                int n = 0;
                foreach (KbEntry o in r.Others)
                {
                    if (n++ >= 2) break;
                    KbEntry oo = o;
                    LinkLabel lk = new LinkLabel
                    {
                        Text = oo.Title,
                        AutoSize = true,
                        Font = FSmall,
                        LinkColor = Fusion.Pal.PrimaryDeep,
                        ActiveLinkColor = Fusion.Pal.Primary,
                        VisitedLinkColor = Fusion.Pal.PrimaryDeep,
                        BackColor = Color.Transparent,
                        Margin = new Padding(0, 4, 14, 0)
                    };
                    lk.LinkClicked += delegate
                    {
                        DropWelcome();
                        AddUser(oo.Title);
                        AddAnswerBubbleFor(oo);
                        RefreshCaps();
                    };
                    rel.Controls.Add(lk);
                }
                bubble.AttachExtra(rel);
            }
            LayoutChat();
            ScrollToEnd();
        }

        private void AddAnswerBubbleFor(KbEntry e)
        {
            AskResult r = new AskResult();
            r.Entry = e;
            r.Score = 0;
            AddAnswerBubble(r);
        }

        private void AddUnknownBubble(string q)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("这句我还没学会。可以试试：\r\n");
            sb.Append("1) 换个说法，例如“打印机脱机”“共享打不开”“C 盘满了”“缺少 dll”“蓝屏”；\r\n");
            sb.Append("2) 点下面「教它」，把正确做法写一遍，我立刻记住并在下次优先回答；\r\n");
            sb.Append("3) 也可以直接问“体检一下”，我读一遍机器现状再给建议。");
            List<Control> acts = new List<Control>();
            Button teach = MakeButton("教它这个问题", true, 132);
            teach.Click += delegate
            {
                ShowPage(1);
                _tQ.Text = q;
                _tKw.Text = "";
                _tA.Text = "";
                _tA.Focus();
                SetStatus("把正确做法写在「答案 / 处理步骤」里，保存后立即生效");
            };
            acts.Add(teach);
            Button check = MakeButton("顺便体检", false, 92);
            check.Click += delegate { Send("体检一下"); };
            acts.Add(check);
            AddAi("这个问题我还不会", sb.ToString(), "已记入「待学习」，共 " + AssistantEngine.ReadUnmatched().Count + " 个待学习问题", acts);
            LayoutChat();
            ScrollToEnd();
        }

        private void ClearChat()
        {
            Welcome();
            SetStatus("已开始新对话");
        }

        private Bubble AddAi(string head, string body, string note, List<Control> acts)
        {
            Bubble b = new Bubble(false);
            b.SetContent(head, body, note);
            b.RebuildFoot(acts);
            AddBlock(b);
            return b;
        }

        private void AddUser(string text)
        {
            Bubble b = new Bubble(true);
            b.SetContent("我", text, "");
            AddBlock(b);
        }

        private void AddBlock(ChatBlock b)
        {
            _chat.Controls.Add(b);
            _blocks.Add(b);
            LayoutChat();
            ScrollToEnd();
        }

        private void LayoutChat()
        {
            if (_chat == null || _laying) return;
            _laying = true;
            try
            {
                int avail = _chat.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8;
                if (avail < 360) avail = Math.Max(360, _chat.ClientSize.Width - 8);
                int colW = Math.Min(avail - 16, 900);
                int x = Math.Max(6, (_chat.ClientSize.Width - colW) / 2);
                int y = 12;
                if (_blocks.Count == 1 && _welcome != null)
                {
                    _welcome.ApplyWidth(colW);
                    int free = _chat.ClientSize.Height - _welcome.Height;
                    if (free > 40) y = Math.Max(12, free / 2 - 16);
                    _welcome.Location = new Point(x, y);
                    _chat.AutoScrollMinSize = new Size(0, y + _welcome.Height + 8);
                    return;
                }
                for (int i = 0; i < _blocks.Count; i++)
                {
                    ChatBlock b = _blocks[i];
                    b.ApplyWidth(colW);
                    b.Location = new Point(x, y);
                    y += b.Height + 18;
                }
                _chat.AutoScrollMinSize = new Size(0, y + 8);
            }
            finally { _laying = false; }
        }

        private void ScrollToEnd()
        {
            try
            {
                int max = _chat.VerticalScroll.Maximum - _chat.ClientSize.Height;
                if (max < 0) max = 0;
                _chat.AutoScrollPosition = new Point(0, max);
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChat();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            LayoutChat();
        }

        // ==================== 教它页 ====================
        private void BuildTeachPage(Panel page)
        {
            Panel card = new Panel { Dock = DockStyle.Fill, BackColor = Fusion.Pal.Card, Padding = new Padding(20, 16, 20, 16) };
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
                using (GraphicsPath p = Rounded(r, 12))
                using (Pen pen = new Pen(Fusion.Pal.Line)) e.Graphics.DrawPath(pen, p);
            };
            page.Controls.Add(card);

            int y = 6;
            Label tip = new Label
            {
                Text = "把正确做法教给我：保存后立即生效，下次有人问到同样的问题（或同样的关键词）就会优先回答。",
                AutoSize = false,
                Font = FBody,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(4, y),
                Size = new Size(760, 22)
            };
            card.Controls.Add(tip);
            y += 34;

            card.Controls.Add(FieldLabel("问题 / 说法（别人会怎么问）", 4, y));
            _tQ = FieldBox(4, y + 22, 760);
            _tQ.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            card.Controls.Add(_tQ);
            y += 62;

            card.Controls.Add(FieldLabel("关键词（空格分隔，越多越容易命中；可留空 = 直接用问题）", 4, y));
            _tKw = FieldBox(4, y + 22, 760);
            _tKw.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            card.Controls.Add(_tKw);
            y += 62;

            card.Controls.Add(FieldLabel("答案 / 处理步骤", 4, y));
            _tA = new TextBox
            {
                Multiline = true,
                BorderStyle = BorderStyle.None,
                Font = FBody,
                BackColor = Fusion.Pal.Input,
                ForeColor = Fusion.Pal.Text,
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(4, y + 22),
                Size = new Size(760, 150),
                Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right
            };
            card.Controls.Add(_tA);
            y += 186;

            card.Controls.Add(FieldLabel("关联模块（答案里会出现「打开模块」按钮）", 4, y));
            _cMod = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Font = FBody,
                BackColor = Fusion.Pal.Input,
                ForeColor = Fusion.Pal.Text,
                Location = new Point(4, y + 22),
                Width = 230
            };
            _cMod.Items.Add("不关联模块");
            for (int i = 0; i < ModNames.Length; i++) _cMod.Items.Add((i + 1) + " · " + ModNames[i]);
            _cMod.SelectedIndex = 0;
            card.Controls.Add(_cMod);

            card.Controls.Add(FieldLabel("可执行动作（答案里会出现「执行」按钮）", 330, y));
            _cAct = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Font = FBody,
                BackColor = Fusion.Pal.Input,
                ForeColor = Fusion.Pal.Text,
                Location = new Point(330, y + 22),
                Width = 250
            };
            _cAct.Items.Add("无");
            foreach (AssistAction a in AssistantEngine.Actions()) _cAct.Items.Add(a.Name);
            _cAct.SelectedIndex = 0;
            card.Controls.Add(_cAct);
            y += 64;

            Button save = MakeButton("保存并生效", true, 122);
            save.Location = new Point(4, y);
            save.Click += delegate { SaveTeach(); };
            card.Controls.Add(save);

            Button reset = MakeButton("清空", false, 76);
            reset.Location = new Point(136, y);
            reset.Click += delegate { _tQ.Text = ""; _tKw.Text = ""; _tA.Text = ""; _cMod.SelectedIndex = 0; _cAct.SelectedIndex = 0; };
            card.Controls.Add(reset);

            Label hint = new Label
            {
                Text = "提示：答案写成分步骤（1) 2) 3)）读起来最清楚；只教本机运维相关的做法，不要贴密码。",
                AutoSize = false,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(230, y + 6),
                Size = new Size(540, 20)
            };
            card.Controls.Add(hint);
        }

        private void SaveTeach()
        {
            string q = _tQ.Text == null ? "" : _tQ.Text.Trim();
            string a = _tA.Text == null ? "" : _tA.Text.Trim();
            if (q.Length < 2) { Fusion.Dlg.Show(this, "请先填写「问题 / 说法」。", "智能问答", MessageBoxButtons.OK, MessageBoxIcon.Warning); _tQ.Focus(); return; }
            if (a.Length < 4) { Fusion.Dlg.Show(this, "请把「答案 / 处理步骤」写完整。", "智能问答", MessageBoxButtons.OK, MessageBoxIcon.Warning); _tA.Focus(); return; }

            int mi = -1;
            string mn = "";
            string mid = "";
            int sel = _cMod.SelectedIndex;
            if (sel > 0)
            {
                mi = sel - 1;
                mn = ModNames[mi];
                mid = ModIds[mi];
            }
            string actId = "";
            int ai = _cAct.SelectedIndex;
            if (ai > 0)
            {
                List<AssistAction> list = AssistantEngine.Actions();
                if (ai - 1 < list.Count) actId = list[ai - 1].Id;
            }

            KbEntry e = AssistantEngine.Teach(q, _tKw.Text, a, mn, mi, mid, actId);
            if (e == null)
            {
                Fusion.Dlg.Show(this, "保存失败，请检查输入内容。", "智能问答", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            RefreshCaps();
            SetStatus("已学会：" + q + "（现在就能在问答页命中）");
            Fusion.Dlg.Show(this, "已记住这条问答，立即可用。\r\n\r\n问题：" + q + "\r\n关键词：" + e.Keywords +
                (mn.Length > 0 ? "\r\n关联模块：" + mn : "") + "\r\n\r\n下次问到同样说法（或含关键词）时会优先回答。",
                "教它 · 已生效", MessageBoxButtons.OK, MessageBoxIcon.Information);

            _tQ.Text = ""; _tKw.Text = ""; _tA.Text = "";
            _cMod.SelectedIndex = 0; _cAct.SelectedIndex = 0;
        }

        // ==================== 知识库页 ====================
        private void BuildKbPage(Panel page)
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Fusion.Pal.Bg };
            page.Controls.Add(top);

            _kbSearch = new TextBox
            {
                Font = FBody,
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Input,
                ForeColor = Fusion.Pal.Text,
                Location = new Point(2, 8),
                Width = 300,
                Height = 24
            };
            _kbSearch.TextChanged += delegate { LoadKb(); };
            top.Controls.Add(_kbSearch);

            Label sl = new Label
            {
                Text = "搜索标题 / 关键词",
                AutoSize = true,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(314, 11)
            };
            top.Controls.Add(sl);

            Button refresh = MakeButton("刷新", false, 76);
            refresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            refresh.Location = new Point(top.Width - 78, 6);
            refresh.Click += delegate { LoadKb(); };
            top.Controls.Add(refresh);

            _btnKbDel = MakeButton("删除选中（仅我教的）", false, 158);
            _btnKbDel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnKbDel.Location = new Point(top.Width - 244, 6);
            _btnKbDel.Click += delegate { DeleteSelectedKb(); };
            top.Controls.Add(_btnKbDel);

            Button export = MakeButton("导出知识库", false, 108);
            export.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            export.Location = new Point(top.Width - 360, 6);
            export.Click += delegate { ExportKb(); };
            top.Controls.Add(export);

            _lvKb = MakeList();
            _lvKb.Columns.Add("类型", 76);
            _lvKb.Columns.Add("标题", 300);
            _lvKb.Columns.Add("关键词", 300);
            _lvKb.Columns.Add("命中", 62, HorizontalAlignment.Right);
            _lvKb.Columns.Add("有用", 62, HorizontalAlignment.Right);
            _lvKb.Columns.Add("没用", 62, HorizontalAlignment.Right);
            _lvKb.Columns.Add("动作 / 模块", 190);
            _lvKb.DoubleClick += delegate { ShowKbDetail(); };
            page.Controls.Add(_lvKb);
            _lvKb.BringToFront();
        }

        private void LoadKb()
        {
            if (_lvKb == null) return;
            string q = NormalizeQuery(_kbSearch == null ? "" : _kbSearch.Text);
            _lvKb.BeginUpdate();
            try
            {
                _lvKb.Items.Clear();
                foreach (KbEntry e in AssistantEngine.All())
                {
                    if (q.Length > 0)
                    {
                        string blob = NormalizeQuery(e.Title + " " + e.Keywords);
                        if (blob.IndexOf(q, StringComparison.Ordinal) < 0) continue;
                    }
                    ListViewItem it = new ListViewItem(e.Learned ? "我教的" : "内置");
                    it.SubItems.Add(e.Title);
                    it.SubItems.Add(e.Keywords);
                    it.SubItems.Add(e.Hits.ToString());
                    it.SubItems.Add(e.Good.ToString());
                    it.SubItems.Add(e.Bad.ToString());
                    string tail = "";
                    if (!string.IsNullOrEmpty(e.Module)) tail = e.Module;
                    if (!string.IsNullOrEmpty(e.Action))
                    {
                        AssistAction a = AssistantEngine.FindAction(e.Action);
                        if (a != null) tail += (tail.Length > 0 ? " · " : "") + a.Name;
                    }
                    it.SubItems.Add(tail);
                    it.Tag = e;
                    if (e.Learned) it.ForeColor = Fusion.Pal.PrimaryDeep;
                    _lvKb.Items.Add(it);
                }
            }
            finally { _lvKb.EndUpdate(); }
            SetStatus("知识库：" + _lvKb.Items.Count + " 条（内置 " + AssistantEngine.BuiltinCount + " + 我教的 " + AssistantEngine.LearnedCount + "）");
        }

        private static string NormalizeQuery(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace(" ", "").Replace("\t", "").Trim();
        }

        private void ShowKbDetail()
        {
            if (_lvKb.SelectedItems.Count == 0) return;
            KbEntry e = _lvKb.SelectedItems[0].Tag as KbEntry;
            if (e == null) return;
            string tail = "";
            if (!string.IsNullOrEmpty(e.Module)) tail += "\r\n\r\n关联模块：" + e.Module;
            if (!string.IsNullOrEmpty(e.Action))
            {
                AssistAction a = AssistantEngine.FindAction(e.Action);
                if (a != null) tail += "\r\n可执行动作：" + a.Name;
            }
            Fusion.Dlg.Show(this, e.Title + "\r\n\r\n" + e.Answer + tail + "\r\n\r\n（" +
                (e.Learned ? "我教的" : "内置知识") + " · 命中 " + e.Hits + " 次 · 有用 " + e.Good + " / 没用 " + e.Bad + "）",
                "知识详情", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void DeleteSelectedKb()
        {
            if (_lvKb.SelectedItems.Count == 0) return;
            KbEntry e = _lvKb.SelectedItems[0].Tag as KbEntry;
            if (e == null) return;
            if (!e.Learned)
            {
                Fusion.Dlg.Show(this, "内置知识不能删除。如果这条答得不准，可以在「教它」里教一条更准的，之后会优先命中。",
                    "智能问答", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (Fusion.Dlg.Show(this, "确定删除这条自己教的知识吗？\r\n\r\n" + e.Title, "删除知识",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (AssistantEngine.DeleteLearned(e.Id))
            {
                LoadKb();
                RefreshCaps();
                SetStatus("已删除：" + e.Title);
            }
        }

        private void ExportKb()
        {
            try
            {
                string dir = Path.Combine(Fusion.OpsEnv.LogDir, "导出");
                Fusion.OpsEnv.Ensure(dir);
                string file = Path.Combine(dir, "问答知识库_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt");
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("运维总管 OpsMaster " + Fusion.OpsEnv.Ver + " · 智能问答知识库导出");
                sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("内置 " + AssistantEngine.BuiltinCount + " 条 · 我教的 " + AssistantEngine.LearnedCount +
                              " 条 · 累计提问 " + AssistantEngine.TotalAsks + " 次 · 命中率 " + AssistantEngine.HitRate + "%");
                sb.AppendLine(new string('=', 70));
                foreach (KbEntry e in AssistantEngine.All())
                {
                    sb.AppendLine("[" + (e.Learned ? "我教的" : "内置") + "] " + e.Title);
                    sb.AppendLine("关键词：" + e.Keywords);
                    if (!string.IsNullOrEmpty(e.Module)) sb.AppendLine("模块：" + e.Module);
                    if (!string.IsNullOrEmpty(e.Action))
                    {
                        AssistAction a = AssistantEngine.FindAction(e.Action);
                        sb.AppendLine("动作：" + (a == null ? e.Action : a.Name));
                    }
                    sb.AppendLine("命中：" + e.Hits + " · 有用 " + e.Good + " · 没用 " + e.Bad);
                    sb.AppendLine(e.Answer);
                    sb.AppendLine(new string('-', 70));
                }
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
                SetStatus("已导出：" + file);
                Fusion.Dlg.Show(this, "已导出知识库：\r\n" + file, "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Fusion.Dlg.Show(this, "导出失败：" + ex.Message, "智能问答", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ==================== 待学习页 ====================
        private void BuildLearnPage(Panel page)
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 44, BackColor = Fusion.Pal.Bg };
            page.Controls.Add(top);

            Label tip = new Label
            {
                Text = "这些是我答不上来的问题（按次数排序）。点「去教它」写下正确做法，我就学会了。",
                AutoSize = false,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(2, 11),
                Size = new Size(560, 20)
            };
            top.Controls.Add(tip);

            Button teach = MakeButton("去教它", true, 92);
            teach.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            teach.Location = new Point(top.Width - 94, 6);
            teach.Click += delegate { TeachSelected(); };
            top.Controls.Add(teach);

            Button del = MakeButton("删除选中", false, 92);
            del.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            del.Location = new Point(top.Width - 194, 6);
            del.Click += delegate { RemoveSelectedUnmatched(); };
            top.Controls.Add(del);

            Button clear = MakeButton("清空全部", false, 92);
            clear.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            clear.Location = new Point(top.Width - 294, 6);
            clear.Click += delegate
            {
                if (Fusion.Dlg.Show(this, "确定清空全部待学习问题？", "智能问答", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                AssistantEngine.ClearUnmatched();
                LoadUnmatched();
                SetStatus("待学习列表已清空");
            };
            top.Controls.Add(clear);

            Button refresh = MakeButton("刷新", false, 76);
            refresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            refresh.Location = new Point(top.Width - 378, 6);
            refresh.Click += delegate { LoadUnmatched(); };
            top.Controls.Add(refresh);

            _lvUn = MakeList();
            _lvUn.Columns.Add("问题", 560);
            _lvUn.Columns.Add("次数", 70, HorizontalAlignment.Right);
            _lvUn.Columns.Add("最近", 140);
            _lvUn.DoubleClick += delegate { TeachSelected(); };
            page.Controls.Add(_lvUn);
            _lvUn.BringToFront();
        }

        private void LoadUnmatched()
        {
            if (_lvUn == null) return;
            _lvUn.BeginUpdate();
            try
            {
                _lvUn.Items.Clear();
                foreach (AssistantEngine.UnmatchedItem it in AssistantEngine.ReadUnmatched())
                {
                    ListViewItem row = new ListViewItem(it.Question);
                    row.SubItems.Add(it.Count.ToString());
                    row.SubItems.Add(it.Last);
                    row.Tag = it;
                    _lvUn.Items.Add(row);
                }
            }
            finally { _lvUn.EndUpdate(); }
            SetStatus("待学习：" + _lvUn.Items.Count + " 个问题");
        }

        private void TeachSelected()
        {
            if (_lvUn.SelectedItems.Count == 0) return;
            AssistantEngine.UnmatchedItem it = _lvUn.SelectedItems[0].Tag as AssistantEngine.UnmatchedItem;
            if (it == null) return;
            ShowPage(1);
            _tQ.Text = it.Question;
            _tKw.Text = "";
            _tA.Text = "";
            _tA.Focus();
        }

        private void RemoveSelectedUnmatched()
        {
            if (_lvUn.SelectedItems.Count == 0) return;
            // 单条删除：重写文件时跳过选中的
            List<string> drop = new List<string>();
            foreach (ListViewItem row in _lvUn.SelectedItems)
            {
                AssistantEngine.UnmatchedItem it = row.Tag as AssistantEngine.UnmatchedItem;
                if (it != null) drop.Add(it.Question);
            }
            try
            {
                string p = Path.Combine(Fusion.OpsEnv.DataDir, "assistant", "unmatched.tsv");
                StringBuilder sb = new StringBuilder();
                foreach (AssistantEngine.UnmatchedItem it in AssistantEngine.ReadUnmatched())
                    if (!drop.Contains(it.Question)) sb.AppendLine(it.Question + "\t" + it.Count + "\t" + it.Last);
                File.WriteAllText(p, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
            LoadUnmatched();
        }

        // ==================== 通用 ====================
        private void RefreshCaps()
        {
            if (_capKb != null)
            {
                _capKb.Text = "知识库 " + (AssistantEngine.BuiltinCount + AssistantEngine.LearnedCount) + " 条";
                _capKb.Invalidate();
            }
            if (_capRate != null)
            {
                _capRate.Text = "命中率 " + AssistantEngine.HitRate + "%";
                _capRate.Invalidate();
            }
        }

        private void SetStatus(string s)
        {
            if (_status != null) _status.Text = s;
        }

        private void GotoModule(int idx)
        {
            try
            {
                Control c = this;
                while (c != null && !(c is Fusion.FusionShell)) c = c.Parent;
                Fusion.FusionShell shell = c as Fusion.FusionShell;
                if (shell == null) shell = this.TopLevelControl as Fusion.FusionShell;
                if (shell != null) shell.GotoPage(idx);
            }
            catch { }
        }

        private void RunAction(AssistAction a)
        {
            if (a == null) return;
            if (a.Admin && !Fusion.Sys.IsAdmin)
            {
                Fusion.Dlg.Show(this, "这个动作需要管理员权限：\r\n\r\n" + a.Name + "\r\n\r\n请关闭本程序，右键「以管理员身份运行」后再执行。",
                    "需要管理员权限", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!string.IsNullOrEmpty(a.Confirm))
            {
                if (Fusion.Dlg.Show(this, a.Confirm + "\r\n\r\n动作：" + a.Name + "\r\n说明：" + a.Desc,
                        "确认执行", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }

            SetStatus("正在执行：" + a.Name + " ……");
            string[] box = new string[3];
            Fusion.Async2.Run(this, delegate
            {
                string err;
                int code;
                string outp = Fusion.Ps.Run(a.Script, a.TimeoutMs, out err, out code);
                box[0] = outp;
                box[1] = err;
                box[2] = code.ToString();
            }, delegate
            {
                int code;
                int.TryParse(box[2], out code);
                string outp = box[0] == null ? "" : box[0].Trim();
                string err = box[1] == null ? "" : box[1].Trim();
                bool ok = code == 0 && err.Length == 0;
                string text = outp.Length > 0 ? outp : (err.Length > 0 ? err : "（无输出）");
                if (text.Length > 1600) text = text.Substring(0, 1600) + "\r\n……（输出过长已截断）";

                try
                {
                    Fusion.OpsAudit.Write("智能问答", "执行动作", a.Name, ok, (outp + " " + err).Trim());
                }
                catch { }

                SetStatus((ok ? "执行完成：" : "执行结束（有错误）：") + a.Name);
                Fusion.Dlg.Show(this, (ok ? "执行完成：" : "执行结束，返回信息：") + "\r\n" + a.Name + "\r\n\r\n" + text +
                    "\r\n\r\n（已写入操作审计：logs\\操作审计.log）",
                    "智能问答 · 执行结果", MessageBoxButtons.OK,
                    ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            });
        }

        private Button MakeButton(string text, bool primary, int w)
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
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderColor = primary ? Fusion.Pal.Primary : Fusion.Pal.Line;
            return b;
        }

        private Button MakeChip(string text)
        {
            Button b = new Button
            {
                Text = text,
                AutoSize = false,
                Width = 106 + Math.Min(110, text.Length * 7),
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                Font = FSmall,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                Margin = new Padding(0, 6, 8, 0),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderColor = Fusion.Pal.Line;
            return b;
        }

        private Label FieldLabel(string text, int x, int y)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Font = FSmall,
                ForeColor = Fusion.Pal.Sub,
                BackColor = Color.Transparent,
                Location = new Point(x, y)
            };
        }

        private TextBox FieldBox(int x, int y, int w)
        {
            return new TextBox
            {
                Font = FBody,
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Input,
                ForeColor = Fusion.Pal.Text,
                Location = new Point(x, y),
                Width = w,
                Height = 26
            };
        }

        private ListView MakeList()
        {
            ListView lv = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                MultiSelect = false,
                HideSelection = false,
                BorderStyle = BorderStyle.None,
                BackColor = Fusion.Pal.Card,
                ForeColor = Fusion.Pal.Text,
                Font = FBody,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                Padding = new Padding(0, 4, 0, 0)
            };
            return lv;
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (r.Width <= 0 || r.Height <= 0) { p.AddRectangle(new Rectangle(r.X, r.Y, Math.Max(1, r.Width), Math.Max(1, r.Height))); return p; }
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d < 2) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ==================== 子控件 ====================
        private class NavItem : Control
        {
            public int Index;
            bool hot;
            bool active;

            public bool Active
            {
                get { return active; }
                set { if (active != value) { active = value; Invalidate(); } }
            }

            public NavItem(string text, int index)
            {
                Text = text;
                Index = index;
                Font = FBody;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                MouseEnter += delegate { hot = true; Invalidate(); };
                MouseLeave += delegate { hot = false; Invalidate(); };
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Fusion.Pal.Bg);
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                if (active || hot)
                {
                    using (GraphicsPath p = Rounded(r, 9))
                    using (SolidBrush b = new SolidBrush(active ? Fusion.Pal.Card : Fusion.Pal.Hover))
                        g.FillPath(b, p);
                    if (active)
                    {
                        using (GraphicsPath p = Rounded(r, 9))
                        using (Pen pen = new Pen(Fusion.Pal.Line)) g.DrawPath(pen, p);
                        using (GraphicsPath bar = Rounded(new Rectangle(0, 9, 3, Height - 18), 2))
                        using (SolidBrush bb = new SolidBrush(Fusion.Pal.Primary))
                            g.FillPath(bb, bar);
                    }
                }
                Color fg = active ? Fusion.Pal.Text : Fusion.Pal.Sub;
                using (Font f = Fusion.Pal.FontUI(9.5F, active ? FontStyle.Bold : FontStyle.Regular))
                    TextRenderer.DrawText(g, Text, f, new Rectangle(20, 0, Width - 28, Height), fg,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        private class Cap : Control
        {
            public Cap(string text, Color tone)
            {
                Text = text;
                Tone = tone;
                Font = FSmall;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            public Color Tone;

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath p = Rounded(r, 13))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(26, Tone)))
                    g.FillPath(b, p);
                using (GraphicsPath p = Rounded(r, 13))
                using (Pen pen = new Pen(Color.FromArgb(140, Tone)))
                    g.DrawPath(pen, p);
                TextRenderer.DrawText(g, Text, Font, r, Tone,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        // ── 对话块基类（气泡 / 欢迎页）──
        private class ChatBlock : Panel
        {
            public virtual bool User { get { return false; } }
            public virtual void ApplyWidth(int w) { }
        }

        // ── 欢迎页：大标题 + 建议卡片（千问式首屏）──
        private class WelcomeBlock : ChatBlock
        {
            private Label _title;
            private Label _sub;
            private Label _note;
            private FlowLayoutPanel _flow;
            private readonly List<SugCard> _cards = new List<SugCard>();

            public void Build(Action<string> onAsk)
            {
                BackColor = Color.Transparent;

                _title = new Label
                {
                    AutoSize = false,
                    Text = "你好，我是运维问答助手",
                    Font = Fusion.Pal.FontUI(17F, FontStyle.Bold),
                    ForeColor = Fusion.Pal.Text,
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                _sub = new Label
                {
                    AutoSize = false,
                    Text = "常见故障走本机知识库（快、不联网）；其它问题可联网检索或让大模型给方案",
                    Font = FBody,
                    ForeColor = Fusion.Pal.Sub,
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                _flow = new FlowLayoutPanel { BackColor = Color.Transparent, WrapContents = true, AutoScroll = false };
                _note = new Label
                {
                    AutoSize = false,
                    Text = "已内置 " + AssistantEngine.BuiltinCount + " 条知识 · 已学会 " + AssistantEngine.LearnedCount + " 条 · 答得不准点「没用」，我会调整排序",
                    Font = FSmall,
                    ForeColor = Fusion.Pal.Sub,
                    BackColor = Color.Transparent,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                Controls.Add(_title);
                Controls.Add(_sub);
                Controls.Add(_flow);
                Controls.Add(_note);

                string[] shorts = { "打印机打不出来", "C 盘空间不足", "共享访问不了", "上不了网", "U 盘不识别", "扫描不到电脑", "缺少 dll 报错", "一键体检" };
                string[] descs = { "脱机 / 队列 / 驱动", "空间分析 / 缓存清理", "权限 / 映射 / 会话", "DNS / IP / hosts", "识别 / 弹出 / 白名单", "扫描到 PC / 设备注册", "0xc000007b / 运行库", "实时读机器状态" };
                int[] icons = { 2, Fusion.Icons.FolderMove, 0, 4, 3, 1, Fusion.Icons.Pill, 6 };
                List<string> hot = AssistantEngine.HotQuestions;
                for (int i = 0; i < shorts.Length; i++)
                {
                    string q = i < hot.Count ? hot[i] : shorts[i];
                    SugCard c = new SugCard(shorts[i], descs[i], icons[i]);
                    c.Click += delegate { onAsk(q); };
                    _flow.Controls.Add(c);
                    _cards.Add(c);
                }
            }

            public override void ApplyWidth(int w)
            {
                Width = w;
                int perRow = w >= 740 ? 4 : 2;
                int gap = 10;
                int cw = (w - perRow * gap) / perRow;
                foreach (SugCard c in _cards)
                {
                    c.Margin = new Padding(0, 0, gap, 10);
                    c.Size = new Size(cw, 66);
                }
                _title.SetBounds(0, 2, w, 38);
                _sub.SetBounds(0, 40, w, 22);
                int rows = (_cards.Count + perRow - 1) / perRow;
                _flow.SetBounds(0, 78, w + 4, rows * 76);
                int ny = 78 + rows * 76 + 4;
                _note.SetBounds(0, ny, w, 32);
                Height = ny + 40;
            }
        }

        // ── 建议卡片 ──
        private class SugCard : Control
        {
            private readonly string _title;
            private readonly string _desc;
            private readonly int _icon;
            private bool _hot;

            public SugCard(string title, string desc, int icon)
            {
                _title = title;
                _desc = desc;
                _icon = icon;
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                MouseEnter += delegate { _hot = true; Invalidate(); };
                MouseLeave += delegate { _hot = false; Invalidate(); };
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (GraphicsPath p = Rounded(r, 12))
                using (SolidBrush b = new SolidBrush(_hot ? Fusion.Pal.Hover : Fusion.Pal.Card))
                    g.FillPath(b, p);
                using (GraphicsPath p = Rounded(r, 12))
                using (Pen pen = new Pen(_hot ? Fusion.Pal.Primary : Fusion.Pal.Line))
                    g.DrawPath(pen, p);

                Color tint = Fusion.Pal.Primary;
                using (GraphicsPath p = Rounded(new Rectangle(12, 16, 32, 32), 10))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(_hot ? 46 : 26, tint)))
                    g.FillPath(b, p);
                Fusion.Icons.Draw(g, _icon, new Rectangle(20, 24, 16, 16), tint, 1.35f);

                using (Font tf = Fusion.Pal.FontUI(9.5F, FontStyle.Bold))
                    TextRenderer.DrawText(g, _title, tf, new Rectangle(54, 11, Width - 62, 18), Fusion.Pal.Text,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, _desc, FSmall, new Rectangle(54, 31, Width - 62, 18), Fusion.Pal.Sub,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        // ── 消息气泡：AI 透明排版 + 头像；用户右侧浅金气泡 ──
        private class Bubble : ChatBlock
        {
            private readonly bool _user;
            private readonly Avatar _avatar;
            private readonly Label _head;
            private readonly Label _note;
            private readonly Label _body;
            private readonly FlowLayoutPanel _foot;
            private FlowLayoutPanel _extra;
            private Rectangle _cardRect;

            public override bool User { get { return _user; } }

            public Bubble(bool user)
            {
                _user = user;
                BackColor = Color.Transparent;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

                _avatar = new Avatar();
                _avatar.Visible = !user;
                _head = new Label { AutoSize = false, Font = user ? FSmall : Fusion.Pal.FontUI(9F, FontStyle.Bold), BackColor = Color.Transparent, ForeColor = user ? Fusion.Pal.Sub : Fusion.Pal.PrimaryDeep };
                _body = new Label { AutoSize = false, Font = FMsg, BackColor = Color.Transparent, ForeColor = Fusion.Pal.Text };
                _note = new Label { AutoSize = false, Font = FSmall, BackColor = Color.Transparent, ForeColor = Fusion.Pal.Sub };
                _foot = new FlowLayoutPanel { BackColor = Color.Transparent, WrapContents = false, AutoScroll = false, Visible = false };

                Controls.Add(_avatar);
                Controls.Add(_head);
                Controls.Add(_body);
                Controls.Add(_note);
                Controls.Add(_foot);
            }

            public void SetContent(string head, string body, string note)
            {
                _head.Text = head;
                _body.Text = body;
                _note.Text = note;
                _note.Visible = !string.IsNullOrEmpty(note);
            }

            public void SetBody(string body) { _body.Text = body; }

            public void SetNote(string note)
            {
                _note.Text = note;
                _note.Visible = !string.IsNullOrEmpty(note);
            }

            public void RebuildFoot(List<Control> acts)
            {
                _foot.Controls.Clear();
                if (acts == null || acts.Count == 0) { _foot.Visible = false; return; }
                foreach (Control c in acts)
                {
                    c.Margin = new Padding(0, 2, 8, 2);
                    _foot.Controls.Add(c);
                }
                _foot.Visible = true;
            }

            public void AttachExtra(FlowLayoutPanel rel)
            {
                _extra = rel;
                Controls.Add(rel);
            }

            public override void ApplyWidth(int w)
            {
                Width = w;
                if (_user)
                {
                    int bodyW = Math.Min(w - 100, 640);
                    int cx = w - bodyW - 4;
                    _head.TextAlign = ContentAlignment.TopRight;
                    _head.SetBounds(cx, 2, bodyW, 18);
                    int bh = Measure(_body.Text, bodyW - 28);
                    _cardRect = new Rectangle(cx, 20, bodyW, bh + 26);
                    _body.SetBounds(cx + 14, 31, bodyW - 28, bh);
                    int y = 20 + bh + 26 + 8;
                    if (_foot.Visible) { _foot.SetBounds(cx + 6, y, bodyW - 12, 32); y += 38; }
                    Height = y + 6;
                    return;
                }

                int bx = 46;
                int bw = Math.Min(w - bx, 820);
                _avatar.SetBounds(0, 4, 32, 32);
                _head.SetBounds(bx, 2, bw, 18);
                int h = Measure(_body.Text, bw);
                _body.SetBounds(bx, 24, bw, h);
                int yy = 24 + h + 8;
                if (_note.Visible) { _note.SetBounds(bx, yy, bw, 16); yy += 20; }
                if (_extra != null) { _extra.SetBounds(bx, yy, bw, 24); yy += 30; }
                if (_foot.Visible) { _foot.SetBounds(bx - 4, yy, bw + 4, 32); yy += 40; }
                Height = yy + 6;
            }

            private static int Measure(string text, int width)
            {
                if (string.IsNullOrEmpty(text)) return 20;
                Size sz = TextRenderer.MeasureText(text, FMsg, new Size(Math.Max(60, width), int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
                return Math.Max(20, sz.Height + 4);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (!_user) return;
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath p = Rounded(_cardRect, 14))
                using (SolidBrush b = new SolidBrush(Fusion.Pal.Sel))
                    g.FillPath(b, p);
                using (GraphicsPath p = Rounded(_cardRect, 14))
                using (Pen pen = new Pen(Fusion.Pal.InfoLine))
                    g.DrawPath(pen, p);
            }
        }

        // ── 圆形头像（琥珀渐变 + 白色对话图标）──
        private class Avatar : Control
        {
            public Avatar()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
                         ControlStyles.SupportsTransparentBackColor, true);
                BackColor = Color.Transparent;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                using (LinearGradientBrush b = new LinearGradientBrush(r, Fusion.Pal.Primary, Fusion.Pal.PrimaryDeep, 45f))
                    g.FillEllipse(b, r);
                Fusion.Icons.Draw(g, Fusion.Icons.Chat, new Rectangle(8, 8, Width - 16, Height - 16), Color.White, 1.5f);
            }
        }

        // ── 圆形发送按钮 ──
        private class CircleButton : Control
        {
            private bool _hot;
            private bool _down;

            public CircleButton()
            {
                Cursor = Cursors.Hand;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                MouseEnter += delegate { _hot = true; Invalidate(); };
                MouseLeave += delegate { _hot = false; _down = false; Invalidate(); };
                MouseDown += delegate { _down = true; Invalidate(); };
                MouseUp += delegate { _down = false; Invalidate(); };
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
                Color c = (_hot || _down) ? Fusion.Pal.PrimaryDeep : Fusion.Pal.Primary;
                using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, r);
                using (Pen p = new Pen(Color.White, 2.2f))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    g.DrawLine(p, Width / 2f, Height - 12f, Width / 2f, 12f);
                    g.DrawLines(p, new PointF[] {
                        new PointF(Width / 2f - 6f, 18f),
                        new PointF(Width / 2f, 12f),
                        new PointF(Width / 2f + 6f, 18f)
                    });
                }
            }
        }
    }
}
