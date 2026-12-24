/* 智能问答 SmartAssist（v8.3 新增，首页第二位）
   本地知识库问答 · 教它就会更聪明 · 答案可直接执行维护动作（与 exe 端同一套知识库） */
(function () {
    const A = App;

    A.register({
        id: 'assistant',
        name: '智能问答',
        en: 'SmartAssist · 本地知识库问答 / 教它更聪明 / 一键执行维护动作',
        icon: 'chat',
        async render(host) {
            let init = { stats: {}, hot: [], actions: [], modules: [] };
            try { init = await A.api('/api/assistant/init'); } catch (e) { }
            // 联网问答配置（v10.5：豆包 / 千问 / 自动）
            let online = {
                enabled: false, provider: 'auto', providerLabel: '自动', label: '',
                doubaoModel: '', qwenModel: '', hasDoubaoKey: false, hasQwenKey: false,
                custom: false, model: '', endpoint: '', hasKey: false
            };
            try { online = await A.api('/api/assistant/online/config'); } catch (e) { }
            let mode = 'auto';   // auto：本地优先、答不上来联网；online：直接联网
            const actions = init.actions || [];
            const modules = init.modules || [];
            const stats = () => init.stats || {};

            const p = A.page(host, {
                title: '智能问答',
                sub: '本地知识库 + 联网大模型：能聊天、能出排查方案、答不上来还能教它',
                actions: [
                    { text: '清空对话', icon: 'refresh', onClick: () => clearChat() },
                    { text: '联网设置', icon: 'settings', onClick: () => onlineSettings() },
                    { text: '去教它', icon: 'plus', kind: 'primary', onClick: () => showTab('teach') }
                ]
            });

            const statLine = A.h('<div class="asst-stats"></div>');
            p.body.appendChild(statLine);
            const tabHost = A.h('<div></div>');
            p.body.appendChild(tabHost);
            const view = A.h('<div class="asst-view"></div>');
            p.body.appendChild(view);

            let tab = 'chat';
            const tabbar = A.tabs(tabHost, [
                { key: 'chat', label: '问答' },
                { key: 'teach', label: '教它' },
                { key: 'kb', label: '知识库' },
                { key: 'learn', label: '待学习' }
            ], tab, k => showTab(k));

            function paintStats(s) {
                const st = s || stats();
                init.stats = st;
                statLine.innerHTML = `<span class="asst-pill ok">知识库 ${A.esc(st.builtin + st.learned)} 条</span>
                    <span class="asst-pill">我教的 ${A.esc(st.learned)} 条</span>
                    <span class="asst-pill">累计提问 ${A.esc(st.total)} 次</span>
                    <span class="asst-pill warn">命中率 ${A.esc(st.rate)}%</span>`;
            }
            paintStats();

            function showTab(k) {
                tab = k;
                A.$$('.tab', tabbar).forEach(x => x.classList.toggle('active', x.dataset.key === k));
                view.innerHTML = '';
                if (k === 'chat') drawChat();
                else if (k === 'teach') drawTeach();
                else if (k === 'kb') drawKb();
                else drawLearn();
            }

            /* ═══════════ ① 问答 ═══════════ */
            let chatEl = null;
            let heroEl = null;
            const history = [];

            function drawChat() {
                const wrap = A.h(`<div class="asst-wrap">
                    <div class="asst-chat" id="asstChat"></div>
                    <div class="asst-mode">
                        <button class="asst-mode-chip" data-mode="auto">智能（本地优先 · 答不上来联网）</button>
                        <button class="asst-mode-chip" data-mode="online">直接联网</button>
                        <span class="hint" data-model></span>
                    </div>
                    <div class="asst-composer">
                        <textarea placeholder="有问题，尽管问……（Enter 发送，Shift+Enter 换行）" rows="2"></textarea>
                        <button class="asst-send" data-send title="发送">${A.icon('arrow', 16)}</button>
                    </div>
                    <div class="asst-composer-hint">本地知识库可直接命中常见故障 · 联网大模型可聊通用问题并给方案 · Enter 发送，Shift+Enter 换行</div>
                </div>`);
                view.appendChild(wrap);
                chatEl = A.$('.asst-chat', wrap);
                heroEl = null;

                function paintMode() {
                    A.$$('.asst-mode-chip', wrap).forEach(b => b.classList.toggle('on', b.dataset.mode === mode));
                    const m = A.$('[data-model]', wrap);
                    if (!m) return;
                    if (!online.enabled) m.textContent = '联网已关闭（可在「联网设置」里打开）';
                    else m.textContent = (online.label || '自动 · 免密钥检索') + (mode === 'online' ? ' · 直接联网' : ' · 智能兜底');
                }
                A.$$('.asst-mode-chip', wrap).forEach(b => b.addEventListener('click', () => {
                    if (b.dataset.mode === 'online' && !online.enabled) {
                        A.toast('联网问答已关闭，先在「联网设置」里打开', 'err');
                        return;
                    }
                    mode = b.dataset.mode;
                    paintMode();
                }));
                paintMode();

                if (!history.length) addHero();
                else { history.forEach(m => renderMessage(m)); scrollChat(); }

                const ta = A.$('textarea', wrap);
                const send = A.$('[data-send]', wrap);
                send.addEventListener('click', () => { const v = ta.value.trim(); if (v) { ta.value = ''; ask(v); } });
                ta.addEventListener('keydown', e => {
                    if (e.key === 'Enter' && !e.shiftKey) {
                        e.preventDefault();
                        const v = ta.value.trim();
                        if (v) { ta.value = ''; ask(v); }
                    }
                });
            }

            function addHero() {
                const shorts = ['打印机打不出来', 'C 盘空间不足', '共享访问不了', '上不了网', 'U 盘不识别', '扫描不到电脑', '缺少 dll 报错', '一键体检'];
                const descs = ['脱机 / 队列 / 驱动', '空间分析 / 缓存清理', '权限 / 映射 / 会话', 'DNS / IP / hosts', '识别 / 弹出 / 白名单', '扫描到 PC / 设备注册', '0xc000007b / 运行库', '实时读机器状态'];
                const hero = A.h(`<div class="asst-hero">
                    <div class="asst-hero-title">你好，我是运维问答助手</div>
                    <div class="asst-hero-sub">常见故障走本机知识库（快、不联网）；其它问题可联网让大模型给方案</div>
                    <div class="asst-cards"></div>
                    <div class="asst-hero-note">已内置 ${stats().builtin} 条知识 · 已学会 ${stats().learned} 条 · 答得不准点「没用」，我会调整排序</div>
                </div>`);
                const cards = A.$('.asst-cards', hero);
                (init.hot || []).forEach((q, i) => {
                    const b = A.h(`<button class="asst-card"><b>${A.esc(shorts[i] || q)}</b><em>${A.esc(descs[i] || '')}</em></button>`);
                    b.addEventListener('click', () => ask(q));
                    cards.appendChild(b);
                });
                chatEl.appendChild(hero);
                heroEl = hero;
            }

            function clearChat() {
                history.length = 0;
                conv.length = 0;
                if (tab === 'chat') { view.innerHTML = ''; drawChat(); }
                A.toast('对话已清空');
            }

            function scrollChat() {
                try { chatEl.scrollTop = chatEl.scrollHeight; } catch (e) { }
            }

            function addBubble(user, head, body, note, acts, isHtml) {
                const m = { user, head, body, note, acts: acts || [], isHtml: !!isHtml };
                history.push(m);
                renderMessage(m);
                scrollChat();
                return m;
            }

            function renderMessage(m) {
                if (!chatEl) return;
                const inner = `<div class="asst-head">${A.esc(m.head)}</div>
                    ${m.note ? `<div class="asst-note">${A.esc(m.note)}</div>` : ''}
                    <div class="asst-body">${m.isHtml ? m.body : A.esc(m.body)}</div>
                    <div class="asst-acts"></div>`;
                const el = m.user
                    ? A.h(`<div class="asst-row user"><div class="asst-msg user">${inner}</div></div>`)
                    : A.h(`<div class="asst-row"><div class="asst-avatar">${A.icon('chat', 16)}</div><div class="asst-msg">${inner}</div></div>`);
                const acts = A.$('.asst-acts', el);
                (m.acts || []).forEach(a => {
                    const b = A.h(`<button class="btn sm${a.kind ? ' ' + a.kind : ''}">${a.icon ? A.icon(a.icon, 12) : ''}${A.esc(a.text)}</button>`);
                    b.addEventListener('click', () => { if (a.onClick) a.onClick(b); });
                    acts.appendChild(b);
                });
                if (!m.acts || !m.acts.length) acts.remove();
                chatEl.appendChild(el);
                return el;
            }

            function updateNote(m, note) {
                m.note = note;
                const idx = history.indexOf(m);
                if (idx < 0) return;
                if (tab === 'chat') {
                    const els = A.$$('.asst-msg', chatEl);
                    const el = els[idx];
                    if (el) {
                        const n = A.$('.asst-note', el);
                        if (n) n.textContent = note;
                        else {
                            const h = A.$('.asst-head', el);
                            const d = A.h(`<div class="asst-note">${A.esc(note)}</div>`);
                            h.insertAdjacentElement('afterend', d);
                        }
                    }
                }
            }

            // 对话上下文（只保留最近若干轮，避免越聊越慢）
            const conv = [];

            async function ask(q) {
                if (!q) return;
                if (heroEl) { heroEl.remove(); heroEl = null; }
                addBubble(true, '我', q, '', []);
                conv.push({ role: 'user', content: q });
                if (conv.length > 16) conv.splice(0, conv.length - 16);

                let local = null;
                try {
                    local = await A.api('/api/assistant/ask', { q: q });
                    paintStats(local.stats);
                } catch (e) { }

                const strong = !!(local && local.matched && (local.checkup || (local.score || 0) >= 8));
                if (mode !== 'online' && strong) {
                    showAnswer(local);
                    if (local.entry && local.entry.answer) conv.push({ role: 'assistant', content: local.entry.answer });
                    return;
                }

                if (online.enabled) {
                    A.toast('正在联网思考…');
                    try {
                        const r = await A.api('/api/assistant/online/ask', { q: q, history: conv.slice(0, conv.length - 1) });
                        if (r && r.ok && r.answer) {
                            conv.push({ role: 'assistant', content: r.answer });
                            addBubble(false, '联网回答', mdLite(r.answer),
                                '联网 · ' + (r.model || '联网检索') + ' · ' + ((r.ms || 0) / 1000).toFixed(1) + ' 秒', [
                                    { text: '复制回答', icon: 'copy', onClick: () => A.copyText(r.answer) },
                                    { text: '再问一次', icon: 'refresh', onClick: () => ask(q) }
                                ], true);
                            return;
                        }
                        const err = (r && r.error) || '联网没有返回结果';
                        if (local && local.matched) {
                            A.toast('联网失败：' + err + '（已用本地知识库回答）', 'err');
                            showAnswer(local);
                        } else {
                            showUnknown(q, err);
                        }
                        return;
                    } catch (e) {
                        if (local && local.matched) {
                            A.toast('联网失败：' + e.message + '（已用本地知识库回答）', 'err');
                            showAnswer(local);
                        } else {
                            showUnknown(q, e.message);
                        }
                        return;
                    }
                }

                if (local && local.matched) { showAnswer(local); return; }
                showUnknown(q, '');
            }

            function showAnswer(r) {
                const e = r.entry || {};
                let msgRef = null;
                const acts = [];
                const act = actions.find(a => a.id === e.action);
                if (act) {
                    acts.push({ text: '执行：' + act.name, kind: 'primary', icon: 'play', onClick: () => runAction(act) });
                }
                if (e.moduleId) {
                    const mod = modules.find(m => m.id === e.moduleId);
                    acts.push({ text: '打开' + (mod ? mod.name : '模块'), icon: 'external', onClick: () => A.goto(e.moduleId) });
                }
                acts.push({ text: '有用', icon: 'check', onClick: () => sendFeedback(e.id, true, msgRef) });
                acts.push({ text: '没用', icon: 'close', onClick: () => sendFeedback(e.id, false, msgRef) });

                const note = r.checkup ? '现场数据 · 实时读取'
                    : (e.learned ? '我教的' : '内置知识') + (r.score ? ' · 匹配 ' + r.score + ' 分' : '');
                const msg = addBubble(false, e.title || '回答', e.answer || '', note, acts);
                msgRef = msg;

                if (r.others && r.others.length) {
                    const rel = A.h(`<div class="asst-rel"><span>相关：</span></div>`);
                    r.others.forEach(o => {
                        const a = A.h(`<button class="asst-link">${A.esc(o.title)}</button>`);
                        a.addEventListener('click', () => ask(o.title));
                        rel.appendChild(a);
                    });
                    const el = A.$$('.asst-msg', chatEl)[history.indexOf(msg)];
                    if (el) el.appendChild(rel);
                    scrollChat();
                }
            }

            function sendFeedback(id, useful, msg) {
                A.api('/api/assistant/feedback', { id: id, useful: useful }).then(() => {
                    updateNote(msg, useful ? '已记为有用，下次优先回答' : '已记为没用：可在「教它」里补一条更准的');
                    A.toast(useful ? '已记录：这条回答有用' : '已记录：这条回答不够好');
                }).catch(e => A.toast(e.message, 'err'));
            }

            function showUnknown(q, err) {
                let body = '这句我还没学会。可以试试：\n1) 换个说法，例如“打印机脱机”“共享打不开”“C 盘满了”“缺少 dll”“蓝屏”；\n2) 点下面「教它」，把正确做法写一遍，我立刻记住并在下次优先回答；\n3) 也可以直接问“体检一下”，我读一遍机器现状再给建议。';
                if (err) body = '联网没有成功：' + err + '\n\n' + body;
                const acts = [
                    {
                        text: '教它这个问题', kind: 'primary', icon: 'plus',
                        onClick: () => { showTab('teach'); prefillTeach(q); }
                    },
                    { text: '顺便体检', icon: 'shield', onClick: () => ask('体检一下') }
                ];
                if (online.enabled) acts.unshift({ text: '重新联网回答', icon: 'refresh', onClick: () => ask(q) });
                if (!online.enabled) {
                    acts.unshift({ text: '打开联网设置', icon: 'settings', onClick: () => onlineSettings() });
                }
                addBubble(false, '这个问题我还不会', body, online.enabled ? '已记入「待学习」' : '联网未开启 · 已记入「待学习」', acts);
            }

            async function runAction(act) {
                if (act.confirm) {
                    const ok = await A.confirm('确认执行：' + act.name, act.confirm + '\n\n说明：' + (act.desc || ''));
                    if (!ok) return;
                }
                A.toast('正在执行：' + act.name + ' ……');
                try {
                    const r = await A.api('/api/assistant/action', { id: act.id });
                    A.modal({
                        title: '执行完成：' + act.name, sub: '结果已写入操作审计', icon: 'check', width: 560,
                        body: `<pre class="asst-pre">${A.esc(r.output || '（无输出）')}</pre>`,
                        buttons: [{ text: '知道了', kind: 'primary' }]
                    });
                } catch (e) {
                    A.modal({ title: '执行失败', sub: act.name, icon: 'alert', tone: 'err', width: 520, body: A.esc(e.message), buttons: [{ text: '知道了', kind: 'primary' }] });
                }
            }

            /* ═══════════ ② 教它 ═══════════ */
            let teachQ = null, teachKw = null, teachA = null, teachMod = null, teachAct = null;

            function drawTeach() {
                const modOpts = ['<option value="">不关联模块</option>'].concat(modules.map(m => `<option value="${A.esc(m.id)}">${A.esc(m.name)}</option>`)).join('');
                const actOpts = ['<option value="">无</option>'].concat(actions.map(a => `<option value="${A.esc(a.id)}">${A.esc(a.name)}</option>`)).join('');
                const card = A.h(`<div class="card asst-teach">
                    <div class="hint">把正确做法教给我：保存后立即生效，下次有人问到同样的问题（或同样的关键词）就会优先回答。</div>
                    <label class="asst-field"><span>问题 / 说法（别人会怎么问）</span><input data-q placeholder="例如：网线插上灯不亮"></label>
                    <label class="asst-field"><span>关键词（空格分隔，越多越容易命中；留空 = 直接用问题）</span><input data-kw placeholder="网线 灯 不亮 网卡"></label>
                    <label class="asst-field"><span>答案 / 处理步骤</span><textarea data-a rows="7" placeholder="1) 先换一根网线&#10;2) 换交换机口&#10;3) 看网卡驱动"></textarea></label>
                    <div class="asst-two">
                        <label class="asst-field"><span>关联模块（答案里出现「打开模块」按钮）</span><select data-mod>${modOpts}</select></label>
                        <label class="asst-field"><span>可执行动作（答案里出现「执行」按钮）</span><select data-act>${actOpts}</select></label>
                    </div>
                    <div class="btn-row">
                        <button class="btn primary" data-save>保存并生效</button>
                        <button class="btn" data-reset>清空</button>
                        <span class="hint">答案写成分步骤（1) 2) 3)）读起来最清楚；不要贴密码。</span>
                    </div>
                </div>`);
                view.appendChild(card);

                teachQ = A.$('[data-q]', card);
                teachKw = A.$('[data-kw]', card);
                teachA = A.$('[data-a]', card);
                teachMod = A.$('[data-mod]', card);
                teachAct = A.$('[data-act]', card);

                A.$('[data-reset]', card).addEventListener('click', () => {
                    teachQ.value = ''; teachKw.value = ''; teachA.value = '';
                    teachMod.value = ''; teachAct.value = '';
                });
                A.$('[data-save]', card).addEventListener('click', async ev => {
                    const btn = ev.currentTarget;
                    const q = teachQ.value.trim();
                    const ans = teachA.value.trim();
                    if (q.length < 2) { A.toast('请先填写「问题 / 说法」', 'err'); teachQ.focus(); return; }
                    if (ans.length < 4) { A.toast('请把「答案 / 处理步骤」写完整', 'err'); teachA.focus(); return; }
                    btn.disabled = true;
                    try {
                        const r = await A.api('/api/assistant/teach', {
                            question: q, keywords: teachKw.value.trim(), answer: ans,
                            moduleId: teachMod.value, action: teachAct.value
                        });
                        paintStats(r.stats);
                        A.toast('已学会：' + q + '（现在就能在问答页命中）');
                        teachQ.value = ''; teachKw.value = ''; teachA.value = '';
                        teachMod.value = ''; teachAct.value = '';
                        if (tab === 'kb') drawKb();
                    } catch (e) {
                        A.toast(e.message, 'err');
                    } finally {
                        btn.disabled = false;
                    }
                });
            }

            function prefillTeach(q) {
                if (teachQ) teachQ.value = q;
                if (teachKw) teachKw.value = '';
                if (teachA) { teachA.value = ''; teachA.focus(); }
            }

            /* ═══════════ ③ 知识库 ═══════════ */
            let kbTable = null, kbSearch = null;

            async function drawKb() {
                const top = A.h(`<div class="asst-top">
                    <input class="asst-search" placeholder="搜索标题 / 关键词">
                    <div style="flex:1"></div>
                    <button class="btn sm" data-export>导出知识库</button>
                    <button class="btn sm" data-del>删除选中（仅我教的）</button>
                    <button class="btn sm" data-refresh>刷新</button>
                </div>`);
                view.appendChild(top);
                const tableHost = A.h('<div class="asst-table"></div>');
                view.appendChild(tableHost);

                kbSearch = A.$('.asst-search', top);
                kbTable = A.table(tableHost, {
                    id: 'assistant.kb',
                    flex: true,
                    rowKey: 'id',
                    columns: [
                        { key: 'type', label: '类型', width: 78, sortable: false },
                        { key: 'title', label: '标题', width: 260 },
                        { key: 'keywords', label: '关键词', width: 240 },
                        { key: 'hits', label: '命中', width: 66, align: 'right' },
                        { key: 'good', label: '有用', width: 66, align: 'right' },
                        { key: 'bad', label: '没用', width: 66, align: 'right' },
                        { key: 'tail', label: '动作 / 模块', width: 180, sortable: false }
                    ],
                    empty: '知识库为空'
                });
                kbTable.el.classList.add('flex');

                let items = [];
                async function load() {
                    try {
                        const r = await A.api('/api/assistant/kb?q=' + encodeURIComponent(kbSearch.value.trim()));
                        items = r.items || [];
                        paintStats(r.stats);
                        kbTable.setRows(items.map(x => Object.assign({}, x, {
                            tail: [x.module, x.actionName].filter(Boolean).join(' · ')
                        })));
                    } catch (e) { A.toast(e.message, 'err'); }
                }
                load();
                let timer = null;
                kbSearch.addEventListener('input', () => {
                    clearTimeout(timer);
                    timer = setTimeout(load, 220);
                });
                A.$('[data-refresh]', top).addEventListener('click', load);
                A.$('[data-export]', top).addEventListener('click', () => {
                    const sb = ['运维总管 OpsMaster · 智能问答知识库导出', '内置 ' + stats().builtin + ' 条 · 我教的 ' + stats().learned + ' 条 · 命中率 ' + stats().rate + '%', '='.repeat(60)];
                    items.forEach(x => {
                        sb.push('[' + x.type + '] ' + x.title);
                        sb.push('关键词：' + x.keywords);
                        if (x.module) sb.push('模块：' + x.module);
                        if (x.actionName) sb.push('动作：' + x.actionName);
                        sb.push('命中：' + x.hits + ' · 有用 ' + x.good + ' · 没用 ' + x.bad);
                        sb.push(x.answer);
                        sb.push('-'.repeat(60));
                    });
                    A.downloadText('问答知识库_' + new Date().toISOString().slice(0, 10) + '.txt', sb.join('\n'));
                });
                A.$('[data-del]', top).addEventListener('click', async () => {
                    const row = kbTable.getSelected();
                    if (!row) { A.toast('先在表格里选中一条', 'err'); return; }
                    if (!row.learned) { A.toast('内置知识不能删除；可以在「教它」里教一条更准的', 'err'); return; }
                    const ok = await A.confirm('删除知识', '确定删除这条自己教的知识吗？\n\n' + row.title);
                    if (!ok) return;
                    try {
                        const r = await A.api('/api/assistant/kb/delete', { id: row.id });
                        paintStats(r.stats);
                        A.toast('已删除：' + row.title);
                        load();
                    } catch (e) { A.toast(e.message, 'err'); }
                });
                kbTable.el.addEventListener('dblclick', () => {
                    const row = kbTable.getSelected();
                    if (!row) return;
                    A.modal({
                        title: row.title, sub: row.type + (row.module ? ' · ' + row.module : '') + (row.actionName ? ' · ' + row.actionName : ''),
                        icon: 'info', width: 640,
                        body: `<pre class="asst-pre">${A.esc(row.answer)}</pre><div class="hint">关键词：${A.esc(row.keywords)} ｜ 命中 ${row.hits} 次 ｜ 有用 ${row.good} / 没用 ${row.bad}</div>`,
                        buttons: [{ text: '关闭', kind: 'primary' }]
                    });
                });
            }

            /* ═══════════ ④ 待学习 ═══════════ */
            async function drawLearn() {
                const top = A.h(`<div class="asst-top">
                    <span class="hint">这些是答不上来的问题（按次数排序）。选中后点「去教它」写下正确做法。</span>
                    <div style="flex:1"></div>
                    <button class="btn sm" data-teach>去教它</button>
                    <button class="btn sm" data-del>删除选中</button>
                    <button class="btn sm" data-clear>清空全部</button>
                    <button class="btn sm" data-refresh>刷新</button>
                </div>`);
                view.appendChild(top);
                const tableHost = A.h('<div class="asst-table"></div>');
                view.appendChild(tableHost);
                const tbl = A.table(tableHost, {
                    id: 'assistant.unmatched',
                    flex: true,
                    rowKey: 'question',
                    columns: [
                        { key: 'question', label: '问题', width: 480 },
                        { key: 'count', label: '次数', width: 80, align: 'right' },
                        { key: 'last', label: '最近', width: 150 }
                    ],
                    empty: '暂时没有待学习的问题：说明问过的都答上来了'
                });
                tbl.el.classList.add('flex');

                let rows = [];
                async function load() {
                    try {
                        const r = await A.api('/api/assistant/unmatched');
                        rows = r.items || [];
                        tbl.setRows(rows);
                    } catch (e) { A.toast(e.message, 'err'); }
                }
                load();
                A.$('[data-refresh]', top).addEventListener('click', load);
                A.$('[data-teach]', top).addEventListener('click', () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('先选中一个问题', 'err'); return; }
                    showTab('teach');
                    prefillTeach(row.question);
                });
                A.$('[data-del]', top).addEventListener('click', async () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('先选中一个问题', 'err'); return; }
                    try {
                        await A.api('/api/assistant/unmatched/delete', { question: row.question });
                        load();
                    } catch (e) { A.toast(e.message, 'err'); }
                });
                A.$('[data-clear]', top).addEventListener('click', async () => {
                    const ok = await A.confirm('清空待学习', '确定清空全部待学习问题？');
                    if (!ok) return;
                    try {
                        await A.api('/api/assistant/unmatched/delete', { all: true });
                        load();
                    } catch (e) { A.toast(e.message, 'err'); }
                });
            }

            /* ═══════════ ⑤ 联网设置 / 轻量 Markdown ═══════════ */
            function onlineSettings() {
                const provs = [
                    ['auto', '自动（推荐：先豆包，再千问，都不可用退回免密钥检索）'],
                    ['doubao', '豆包 · 火山方舟（对话免费模型）'],
                    ['qwen', '千问 · 阿里云百炼（对话免费模型）'],
                    ['custom', '自定义 OpenAI 兼容接口']
                ];
                const prov = online.provider || 'auto';
                const opts = provs.map(o => `<option value="${o[0]}"${prov === o[0] ? ' selected' : ''}>${A.esc(o[1])}</option>`).join('');
                const sec = t => `<div style="font-size:11px;font-weight:700;color:var(--sub);letter-spacing:.4px;margin-top:4px">${t}</div>`;
                const body = `<div style="display:flex;flex-direction:column;gap:10px">
                    <label class="check"><input type="checkbox" data-en ${online.enabled ? 'checked' : ''}> 启用联网问答（关掉后只查本地知识库）</label>
                    <label class="field"><span>对话提供方</span>
                        <select class="input" data-prov>${opts}</select></label>
                    ${sec('豆包 · 火山方舟（免费对话模型）')}
                    <label class="field"><span>豆包 API Key（火山方舟控制台获取）</span>
                        <input class="input mono" type="password" data-dkey placeholder="${online.hasDoubaoKey ? '已保存，留空表示不修改' : '未填写'}"></label>
                    <label class="field"><span>豆包模型名称</span>
                        <input class="input mono" data-dmodel value="${A.esc(online.doubaoModel || '')}" placeholder="doubao-seed-1-6-flash-250828"></label>
                    ${sec('千问 · 阿里云百炼（免费对话模型）')}
                    <label class="field"><span>千问 API Key（阿里云百炼控制台获取）</span>
                        <input class="input mono" type="password" data-qkey placeholder="${online.hasQwenKey ? '已保存，留空表示不修改' : '未填写'}"></label>
                    <label class="field"><span>千问模型名称</span>
                        <input class="input mono" data-qmodel value="${A.esc(online.qwenModel || '')}" placeholder="qwen-flash"></label>
                    ${sec('自定义接口（可选，OpenAI 兼容）')}
                    <label class="field"><span>接口地址</span>
                        <input class="input mono" data-ep value="${A.esc(online.custom ? online.endpoint : '')}" placeholder="https://api.deepseek.com/v1"></label>
                    <label class="field"><span>模型名称</span>
                        <input class="input mono" data-md value="${A.esc(online.custom ? (online.model || '') : '')}" placeholder="deepseek-chat / qwen-plus / gpt-4o-mini（留空用默认）"></label>
                    <label class="field"><span>接口密钥</span>
                        <input class="input mono" type="password" data-key placeholder="${online.hasKey ? '已保存，留空表示不修改' : '未填写'}"></label>
                    <div class="hint">默认「自动」：填了豆包密钥先走豆包，再走千问；两家都没配密钥时自动用内置「联网检索」（必应公开资料整理，免密钥）。密钥只保存在本机 data 目录，不上传。</div>
                    <div class="notice" data-test><div>点「测试」可以先验证当前选中的提供方能不能通。</div></div>
                </div>`;

                function collect(dlg) {
                    const payload = {
                        enabled: A.$('[data-en]', dlg).checked,
                        provider: A.$('[data-prov]', dlg).value,
                        doubaoModel: A.$('[data-dmodel]', dlg).value.trim(),
                        qwenModel: A.$('[data-qmodel]', dlg).value.trim(),
                        endpoint: A.$('[data-ep]', dlg).value.trim(),
                        model: A.$('[data-md]', dlg).value.trim()
                    };
                    const dk = A.$('[data-dkey]', dlg).value;
                    const qk = A.$('[data-qkey]', dlg).value;
                    const ck = A.$('[data-key]', dlg).value;
                    if (dk) payload.doubaoKey = dk;
                    if (qk) payload.qwenKey = qk;
                    if (ck) payload.key = ck;
                    return payload;
                }

                const m = A.modal({
                    title: '联网问答设置', sub: '豆包 / 千问免费对话模型，默认自动', icon: 'settings', width: 640,
                    body: body,
                    buttons: [
                        {
                            text: '恢复默认', onClick: async (close, btn) => {
                                try {
                                    const r = await A.api('/api/assistant/online/config', { reset: true, enabled: true, doubaoKey: '', qwenKey: '', key: '' });
                                    online = Object.assign(online, r);
                                    A.toast('已恢复默认：自动（免密钥检索兜底）');
                                    close();
                                    if (tab === 'chat') { view.innerHTML = ''; drawChat(); }
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        },
                        {
                            text: '测试', onClick: async (close, btn, dlg) => {
                                const box = A.$('[data-test]', dlg);
                                box.className = 'notice';
                                box.innerHTML = '<div>正在测试联网……</div>';
                                try {
                                    const r0 = await A.api('/api/assistant/online/config', collect(dlg));
                                    online = Object.assign(online, r0);
                                    const r = await A.api('/api/assistant/online/test', {});
                                    box.className = 'notice ' + (r.ok ? 'teal' : 'err');
                                    box.innerHTML = r.ok
                                        ? `<div><b>联网正常</b><br>模型 ${A.esc(r.model || '')} · ${A.esc(String(r.ms || 0))} 毫秒<br>返回示例：${A.esc((r.sample || '').slice(0, 120))}</div>`
                                        : `<div><b>联网失败</b><br>${A.esc(r.error || '未知错误')}</div>`;
                                } catch (e) {
                                    box.className = 'notice err';
                                    box.innerHTML = '<div><b>联网失败</b><br>' + A.esc(e.message) + '</div>';
                                }
                            }
                        },
                        {
                            text: '保存', kind: 'primary', onClick: async (close, btn, dlg) => {
                                try {
                                    const r = await A.api('/api/assistant/online/config', collect(dlg));
                                    online = Object.assign(online, r);
                                    A.toast(r.enabled ? '联网设置已保存并生效' : '已关闭联网，只查本地知识库');
                                    close();
                                    if (tab === 'chat') { view.innerHTML = ''; drawChat(); }
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        }
                    ]
                });
                return m;
            }

            function mdLite(text) {
                const codes = [];
                let s = String(text || '').replace(/\r\n/g, '\n');
                s = s.replace(/```[a-zA-Z]*\n?([\s\S]*?)```/g, (mm, c) => {
                    codes.push(c.replace(/\n$/, ''));
                    return '\u0001' + (codes.length - 1) + '\u0001';
                });
                s = A.esc(s);
                s = s.replace(/\*\*([^*\n]+)\*\*/g, '<b>$1</b>');
                s = s.replace(/`([^`\n]+)`/g, '<code>$1</code>');
                s = s.replace(/(https?:\/\/[^\s<>"']+)/g, '<a href="$1" target="_blank" rel="noreferrer">$1</a>');
                const lines = s.split('\n');
                const out = [];
                let list = null;
                const closeList = () => { if (list) { out.push('</' + list + '>'); list = null; } };
                lines.forEach(line => {
                    const t = line.trim();
                    if (!t) { closeList(); return; }
                    const ph = /^\u0001(\d+)\u0001$/.exec(t);
                    if (ph) {
                        closeList();
                        out.push('<pre>' + A.esc(codes[Number(ph[1])] || '') + '</pre>');
                        return;
                    }
                    if (/^#{1,4}\s+/.test(t)) { closeList(); out.push('<h4>' + t.replace(/^#{1,4}\s+/, '') + '</h4>'); return; }
                    const li = /^(?:[-*•]|\d+[.)、])\s+(.*)$/.exec(t);
                    if (li) {
                        const want = /^\d/.test(t) ? 'ol' : 'ul';
                        if (list !== want) { closeList(); list = want; out.push('<' + want + '>'); }
                        out.push('<li>' + li[1] + '</li>');
                        return;
                    }
                    closeList();
                    out.push('<p>' + t + '</p>');
                });
                closeList();
                return out.join('');
            }

            showTab('chat');
        }
    });
})();
