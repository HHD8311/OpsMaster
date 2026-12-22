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
            const actions = init.actions || [];
            const modules = init.modules || [];
            const stats = () => init.stats || {};

            const p = A.page(host, {
                title: '智能问答',
                sub: '回答来自本机知识库（不联网）· 答不上来就教它 · 答案里可直接执行安全维护动作',
                actions: [
                    { text: '清空对话', icon: 'refresh', onClick: () => clearChat() },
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
                    <div class="asst-composer">
                        <textarea placeholder="有问题，尽管问……（Enter 发送，Shift+Enter 换行）" rows="2"></textarea>
                        <button class="asst-send" data-send title="发送">${A.icon('arrow', 16)}</button>
                    </div>
                    <div class="asst-composer-hint">内容来自本地知识库 · 不联网 · Enter 发送，Shift+Enter 换行</div>
                </div>`);
                view.appendChild(wrap);
                chatEl = A.$('.asst-chat', wrap);
                heroEl = null;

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
                    <div class="asst-hero-sub">本机知识库问答，不联网；答不上来就教我，下次就会了</div>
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

            async function ask(q) {
                if (!q) return;
                if (heroEl) { heroEl.remove(); heroEl = null; }
                addBubble(true, '我', q, '', []);
                try {
                    const r = await A.api('/api/assistant/ask', { q: q });
                    paintStats(r.stats);
                    if (r.matched) showAnswer(r);
                    else showUnknown(q);
                } catch (e) {
                    addBubble(false, '出错了', e.message || String(e), '', []);
                }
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

            function showUnknown(q) {
                const body = '这句我还没学会。可以试试：\n1) 换个说法，例如“打印机脱机”“共享打不开”“C 盘满了”“缺少 dll”“蓝屏”；\n2) 点下面「教它」，把正确做法写一遍，我立刻记住并在下次优先回答；\n3) 也可以直接问“体检一下”，我读一遍机器现状再给建议。';
                addBubble(false, '这个问题我还不会', body, '已记入「待学习」', [
                    {
                        text: '教它这个问题', kind: 'primary', icon: 'plus',
                        onClick: () => { showTab('teach'); prefillTeach(q); }
                    },
                    { text: '顺便体检', icon: 'shield', onClick: () => ask('体检一下') }
                ]);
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

            showTab('chat');
        }
    });
})();
