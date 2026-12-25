/* 目录管家 FolderSteward · 用户目录迁移 / 空间分析 / 大文件与缓存 / 应用数据搬家
   —— 与 exe 的「目录管家」五个页面一一对应 */
(function () {
    const A = App;
    const esc = A.esc;

    const S = {
        known: [], drives: [], records: [], caches: [], apps: [], users: [], big: [], env: null,
        picked: {}, cachePicked: {}, appPicked: {}
    };
    let autoSizeStarted = false;

    function sizeText(n) {
        if (n === null || n === undefined || n < 0) return '未统计';
        return A.fmtBytes(n);
    }

    async function refresh() {
        const [k, d] = await Promise.all([A.api('/api/folder/known'), A.api('/api/folder/drives')]);
        S.known = k.items || [];
        S.env = k;
        S.drives = d.items || [];
        S.known.forEach(it => { if (!(it.key in S.picked)) S.picked[it.key] = !!it.defaultPick; });
    }

    /* ── 后台任务：日志写进 logbox，完成后 resolve ── */
    function watch(task, log, onState) {
        return new Promise(resolve => {
            A.watchTask(task.id, {
                onState(st) { if (onState) onState(st); },
                onLogs(logs, from) {
                    if (!log) return;
                    for (let i = from; i < logs.length; i++) log.add(logs[i].text, logs[i].level, logs[i].t);
                },
                onDone(st) { resolve(st); },
                onError(e) { resolve({ state: 'error', stage: e.message, logs: [] }); }
            });
        });
    }

    /* ── 统计大小 ── */
    async function sizeTargets(targets, onDone) {
        if (!targets.length) { A.toast('没有要统计的目录', 'info'); return; }
        try {
            const task = await A.api('/api/folder/size', { targets });
            A.toast('已开始统计 ' + targets.length + ' 项大小（可在任务中心查看）', 'info');
            const st = await watch(task, null);
            if (st.state === 'error') A.toast('统计失败：' + st.stage, 'err');
            if (onDone) onDone(st);
        } catch (e) { A.toast(e.message, 'err'); }
    }

    function targetsOf(items) {
        return items.map(it => ({ key: it.key, path: it.path }));
    }

    /* ════════════ 迁移向导 ════════════ */
    function wizard(ids) {
        const list = ids && ids.length ? S.known.filter(k => ids.indexOf(k.id) >= 0) : S.known.slice();
        if (!list.length) { A.toast('没有可迁移的目录', 'err'); return; }

        const body = A.h(`<div style="display:flex;flex-direction:column;gap:10px">
            <div>
                <div class="hint" style="margin-bottom:4px">要迁移的目录（本次 ${list.length} 项）</div>
                <div class="mono" style="font-size:12px;line-height:1.8;max-height:96px;overflow:auto">
                    ${list.map(it => `· ${esc(it.name)} → ${esc(it.path)}`).join('<br>')}
                </div>
            </div>
            <div>
                <div class="hint" style="margin-bottom:4px">目标位置</div>
                <div style="display:flex;gap:8px">
                    <input class="input" id="fTarget" placeholder="例如 D:\\用户目录" style="flex:1">
                    <button class="btn" id="fPickTarget">选择…</button>
                </div>
            </div>
            <div class="hint">迁移方式</div>
            <label class="check"><input type="radio" name="fMode" value="registry" checked> 改注册表重定向（推荐）</label>
            <label class="check"><input type="radio" name="fMode" value="junction"> 只建 Junction 兼容层（不动注册表）</label>
            <label class="check"><input type="radio" name="fMode" value="both"> 注册表 + Junction（最稳）</label>
            <label class="check"><input type="checkbox" id="fVerify" checked> 复制后校验文件数与字节数</label>
            <label class="check"><input type="checkbox" id="fRestart" checked> 完成后重启资源管理器（桌面会闪一下）</label>
            <div class="hint" style="line-height:1.8">迁移前请关闭正在使用该目录的程序（微信 / QQ / 浏览器 / 资源管理器窗口）。<br>
                文件被占用时旧目录可能删不干净，可重启后再点一次迁移。</div>
        </div>`);

        const logHost = A.h('<div style="height:150px;display:flex;flex-direction:column;margin-top:8px"></div>');
        body.appendChild(logHost);
        const log = A.logBox(logHost, { tall: true });

        let running = false;
        const m = A.modal({
            title: '迁移向导', sub: '复制 → 校验 → 改系统设置 → 写记录（可回滚）', icon: 'folder', width: 680,
            body: body,
            buttons: [
                { text: '关闭', onClick: c => { if (!running) c(); else A.toast('迁移进行中，请等待完成', 'warn'); } },
                {
                    text: '开始迁移', kind: 'primary', onClick: async (close, btn) => {
                        const target = (A.$('#fTarget', m.el).value || '').trim();
                        if (!target) { A.toast('请填写或选择目标位置', 'err'); return; }
                        const mode = (A.$('input[name=fMode]:checked', m.el) || {}).value || 'registry';
                        const verify = A.$('#fVerify', m.el).checked;
                        const restart = A.$('#fRestart', m.el).checked;
                        running = true;
                        btn.disabled = true;
                        log.clear();
                        let ok = 0;
                        for (let i = 0; i < list.length; i++) {
                            const it = list[i];
                            // 目标已有同名文件夹：先问「合并进去」还是「另建一份」
                            let merge = false;
                            try {
                                const chk = await A.api('/api/folder/checkdest', { target: target, name: it.name });
                                if (chk && chk.exists) {
                                    const yes = await A.confirm('目标已有同名文件夹',
                                        chk.dest + '\r\n（里面已有 ' + chk.count + ' 个文件 / 文件夹）\r\n\r\n' +
                                        '确定 = 合并进去：保留目标里已有的同名文件，只把缺少的补进来\r\n' +
                                        '取消 = 另建新文件夹（自动加 _1 后缀，两边互不影响）');
                                    if (yes) {
                                        merge = true;
                                        log.add(it.name + '：合并到已有目录 ' + chk.dest, 'warn');
                                    } else {
                                        const again = await A.confirm('另建新文件夹',
                                            '将在目标位置新建一个「' + it.name + '_1」并把数据复制过去。继续吗？');
                                        if (!again) {
                                            log.add(it.name + '：已跳过（目标已有同名文件夹）', 'warn');
                                            continue;
                                        }
                                    }
                                }
                            } catch (e) { }
                            log.add('（' + (i + 1) + '/' + list.length + '）开始迁移 ' + it.name + ' → ' + target, 'step');
                            try {
                                const task = await A.api('/api/folder/migrate', {
                                    id: it.id, target: target, mode: mode, verify: verify, restart: restart, merge: merge
                                });
                                const st = await watch(task, log, s => { });
                                if (st.state === 'done') {
                                    ok++;
                                    log.add(it.name + '：完成', 'ok');
                                } else {
                                    log.add(it.name + '：失败 — ' + (st.stage || '未知错误'), 'error');
                                }
                            } catch (e) {
                                log.add(it.name + '：' + e.message, 'error');
                            }
                        }
                        running = false;
                        btn.disabled = false;
                        A.toast('迁移完成：' + ok + ' / ' + list.length, ok === list.length ? 'ok' : 'warn');
                        await refresh();
                        A.refreshCurrent();
                    }
                }
            ],
            onClose: () => { }
        });

        A.$('#fPickTarget', m.el).addEventListener('click', async () => {
            const p = await A.pickPath({ mode: 'dir', title: '选择目标位置', start: 'D:\\' });
            if (p) A.$('#fTarget', m.el).value = p;
        });
    }

    /* ════════════ 页面 ════════════ */
    A.register({
        id: 'folder',
        name: '目录管家',
        en: 'FolderSteward · 用户目录迁移 / 空间分析 / 大文件与缓存',
        icon: 'folder',
        async render(host) {
            const p = A.page(host, {
                title: '目录管家',
                sub: 'FolderSteward · 用户目录迁移 / Junction 兼容层 / 大文件与缓存 / 应用数据搬家',
                actions: [
                    { text: '统计大小', icon: 'chart', onClick: () => sizeTargets(targetsOf(S.known), () => A.refreshCurrent()) },
                    { text: '刷新', icon: 'refresh', onClick: () => { A.refreshCurrent(); } },
                    { text: '迁移向导', icon: 'arrow', kind: 'primary', onClick: () => wizard([]) }
                ]
            });

            const kpiHost = A.h('<div></div>');
            const tabHost = A.h('<div></div>');
            const bodyHost = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
            p.body.appendChild(kpiHost);
            p.body.appendChild(tabHost);
            p.body.appendChild(bodyHost);

            try { await refresh(); }
            catch (e) { bodyHost.innerHTML = `<div class="card"><div class="hint">${esc(e.message)}</div></div>`; return; }

            // 进入空间总览后自动统计一次未知大小的目录（结果写入服务端缓存，下次直接显示）
            if (!autoSizeStarted) {
                const unknown = S.known.filter(it => it.exists && (it.size === null || it.size === undefined || it.size < 0));
                if (unknown.length) {
                    autoSizeStarted = true;
                    setTimeout(() => sizeTargets(targetsOf(unknown), () => A.refreshCurrent()).catch(() => { }), 350);
                }
            }

            function drawKpis() {
                kpiHost.innerHTML = '';
                let total = 0, known = 0, linked = 0;
                S.known.forEach(it => { if (it.size > 0) total += it.size; if (it.exists) known++; if (it.link) linked++; });
                let free = 0, totalDisk = 0;
                S.drives.forEach(d => { free += d.free || 0; totalDisk += d.total || 0; });
                A.kpis(kpiHost, [
                    { label: '用户目录', value: S.known.length, sub: '已存在 ' + known + ' 个', tone: 'accent' },
                    { label: '已统计占用', value: sizeText(total), sub: total > 0 ? '来自大小缓存' : '点右上「统计大小」', tone: total > 0 ? 'ok' : '' },
                    { label: 'Junction 兼容层', value: linked, sub: linked > 0 ? '这些目录已迁移并留了链接' : '尚未创建', tone: linked > 0 ? 'ok' : '' },
                    { label: '磁盘可用', value: sizeText(free), sub: S.drives.length + ' 个可用分区', tone: free > 0 ? '' : 'warn' }
                ]);
            }

            function paintOverview(h) {
                const wrap = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:10px"></div>');
                h.appendChild(wrap);

                const driveRow = A.h('<div class="card" style="padding:10px 14px"><div class="card-title" style="margin-bottom:8px">磁盘空间</div><div id="fDrives" style="display:flex;gap:10px;flex-wrap:wrap"></div></div>');
                wrap.appendChild(driveRow);
                const dh = A.$('#fDrives', driveRow);
                if (!S.drives.length) dh.innerHTML = '<span class="hint">没有读取到分区信息</span>';
                S.drives.forEach(d => {
                    const pct = d.total ? Math.round(d.used / d.total * 100) : 0;
                    const tone = pct > 90 ? 'var(--danger)' : (pct > 75 ? 'var(--warn)' : 'var(--primary)');
                    dh.insertAdjacentHTML('beforeend', `<div data-drive="${esc(d.name)}" title="点击打开 ${esc(d.name)}" style="width:190px;padding:8px 10px;border:1px solid var(--line);border-radius:9px;background:var(--card-2,#fff);cursor:pointer">
                        <div style="font-size:12px;font-weight:600">${esc(d.name)} <span class="hint">${esc(d.format || '')}</span></div>
                        <div class="hint" style="margin:2px 0 6px">${esc(sizeText(d.used))} / ${esc(sizeText(d.total))} · 可用 ${esc(sizeText(d.free))}</div>
                        <div style="height:5px;border-radius:3px;background:var(--line)"><div style="height:5px;border-radius:3px;width:${pct}%;background:${tone}"></div></div>
                    </div>`);
                });
                dh.addEventListener('click', e => {
                    const el = e.target.closest('[data-drive]');
                    if (!el) return;
                    A.api('/api/action/reveal', { path: el.dataset.drive }).catch(err => A.toast(err.message, 'err'));
                });

                const card = A.h(`<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column">
                    <div style="display:flex;align-items:center;gap:8px;padding:10px 14px;border-bottom:1px solid var(--line)">
                        <b style="font-size:12.5px">用户目录</b>
                        <span class="hint" id="fSelInfo"></span>
                        <div style="flex:1"></div>
                        <button class="btn sm" data-act="pick">勾选推荐项</button>
                        <button class="btn sm" data-act="size">统计所选</button>
                        <button class="btn sm" data-act="open">打开目录</button>
                        <button class="btn sm primary" data-act="migrate">迁移所选</button>
                    </div>
                    <div id="fKnownHost" style="flex:1;min-height:0"></div>
                </div>`);
                wrap.appendChild(card);

                const tableApi = A.table(A.$('#fKnownHost', card), {
                    id: 'folder.known', flex: true, rowKey: 'key',
                    empty: '没有读取到用户目录',
                    columns: [
                        {
                            key: 'sel', label: '', width: 44, sortable: false,
                            render: r => `<input type="checkbox" data-pick="${esc(r.key)}" ${S.picked[r.key] ? 'checked' : ''}>`
                        },
                        { key: 'name', label: '目录', width: 130 },
                        { key: 'path', label: '当前位置', width: 400 },
                        { key: 'size', label: '大小', width: 100, align: 'right', render: r => esc(sizeText(r.size)) },
                        { key: 'files', label: '文件数', width: 86, align: 'right', render: r => r.files >= 0 ? r.files : '-' },
                        {
                            key: 'state', label: '状态', width: 220, sortable: false, render: r => {
                                if (r.link) return `<span class="badge ok">Junction → ${esc(r.target)}</span>`;
                                if (!r.exists) return '<span class="badge err">不存在</span>';
                                return '<span class="badge line">本地目录</span>';
                            }
                        }
                    ]
                });
                tableApi.setRows(S.known);

                tableApi.el.addEventListener('change', e => {
                    const cb = e.target.closest('input[data-pick]');
                    if (!cb) return;
                    S.picked[cb.dataset.pick] = cb.checked;
                    updateSel();
                });
                tableApi.el.addEventListener('dblclick', e => {
                    const tr = e.target.closest('tr[data-i]');
                    if (!tr) return;
                    const row = tableApi.getRows()[Number(tr.dataset.i)];
                    if (row && row.exists) A.api('/api/action/reveal', { path: row.path }).catch(err => A.toast(err.message, 'err'));
                });

                function pickedKnown() {
                    return S.known.filter(k => S.picked[k.key]);
                }
                function updateSel() {
                    A.$('#fSelInfo', card).textContent = '已选 ' + pickedKnown().length + ' 项';
                }
                updateSel();

                A.$('[data-act=pick]', card).addEventListener('click', () => {
                    S.known.forEach(k => { S.picked[k.key] = !!k.defaultPick; });
                    tableApi.repaint();
                    updateSel();
                });
                A.$('[data-act=size]', card).addEventListener('click', () => {
                    const list = pickedKnown();
                    sizeTargets(targetsOf(list), () => A.refreshCurrent());
                });
                A.$('[data-act=open]', card).addEventListener('click', () => {
                    const row = tableApi.getSelected() || pickedKnown()[0];
                    if (!row) { A.toast('请先选中一个目录', 'info'); return; }
                    A.api('/api/action/reveal', { path: row.path }).catch(err => A.toast(err.message, 'err'));
                });
                A.$('[data-act=migrate]', card).addEventListener('click', () => {
                    const list = pickedKnown();
                    if (!list.length) { A.toast('请先勾选要迁移的目录', 'info'); return; }
                    wizard(list.map(k => k.id));
                });
            }

            function paintRecords(h) {
                const wrap = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:10px"></div>');
                h.appendChild(wrap);
                const card = A.h(`<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column">
                    <div style="display:flex;align-items:center;gap:8px;padding:10px 14px;border-bottom:1px solid var(--line)">
                        <b style="font-size:12.5px">迁移记录</b>
                        <span class="hint">回滚会把数据复制回原位置并还原注册表</span>
                        <div style="flex:1"></div>
                        <button class="btn sm" data-act="open">打开新位置</button>
                        <button class="btn sm" data-act="refresh">刷新</button>
                        <button class="btn sm" data-act="rollback">回滚所选</button>
                    </div>
                    <div id="fRecHost" style="flex:1;min-height:0"></div>
                </div>`);
                wrap.appendChild(card);

                const tableApi = A.table(A.$('#fRecHost', card), {
                    id: 'folder.records', flex: true, rowKey: 'time',
                    empty: '还没有迁移记录',
                    columns: [
                        { key: 'time', label: '时间', width: 150 },
                        { key: 'name', label: '目录', width: 130 },
                        { key: 'from', label: '原位置', width: 300 },
                        { key: 'to', label: '新位置', width: 300 },
                        { key: 'mode', label: '方式', width: 120, render: r => esc(r.mode + (r.junction ? ' +J' : '')) },
                        {
                            key: 'status', label: '状态', width: 90, render: r =>
                                r.status === '已回滚' ? '<span class="badge line">已回滚</span>' : '<span class="badge ok">已迁移</span>'
                        }
                    ]
                });

                async function load() {
                    try {
                        const r = await A.api('/api/folder/records');
                        S.records = r.items || [];
                        tableApi.setRows(S.records);
                    } catch (e) { A.toast(e.message, 'err'); }
                }
                load();

                A.$('[data-act=refresh]', card).addEventListener('click', load);
                A.$('[data-act=open]', card).addEventListener('click', () => {
                    const row = tableApi.getSelected();
                    if (!row) { A.toast('请先选中一条记录', 'info'); return; }
                    A.api('/api/action/reveal', { path: row.to }).catch(err => A.toast(err.message, 'err'));
                });
                A.$('[data-act=rollback]', card).addEventListener('click', async () => {
                    const row = tableApi.getSelected();
                    if (!row) { A.toast('请先选中一条记录', 'info'); return; }
                    if (row.status === '已回滚') { A.toast('该记录已经回滚过了', 'info'); return; }
                    const ok = await A.confirm('回滚确认',
                        '把「' + row.name + '」从 ' + row.to + ' 恢复回 ' + row.from +
                        '？\r\n回滚会复制数据、还原注册表并删除新位置。');
                    if (!ok) return;
                    const logHost = A.h('<div style="height:160px;display:flex;flex-direction:column"></div>');
                    const log = A.logBox(logHost, { tall: true });
                    const dlg = A.modal({
                        title: '正在回滚', sub: row.name + ' · 任务在后台继续，可切到其他模块', icon: 'refresh', width: 700, body: logHost, floating: true,
                        buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                    });
                    try {
                        const task = await A.api('/api/folder/rollback', { time: row.time, from: row.from, to: row.to });
                        const st = await watch(task, log);
                        A.toast(st.state === 'done' ? '回滚完成' : ('回滚失败：' + st.stage), st.state === 'done' ? 'ok' : 'err');
                    } catch (e) { A.toast(e.message, 'err'); }
                    load();
                });
            }

            function paintScan(h) {
                const wrap = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:10px"></div>');
                h.appendChild(wrap);

                const bar = A.h(`<div class="card" style="padding:10px 14px;display:flex;align-items:center;gap:8px;flex-wrap:wrap">
                    <span class="hint">扫描位置</span>
                    <input class="input" id="fScanPath" value="${esc((S.env && S.env.profile) || 'C:\\')}" style="width:300px">
                    <button class="btn sm" id="fScanPick">选择…</button>
                    <span class="hint">超过</span>
                    <input class="input" id="fMinMB" type="number" value="100" style="width:80px">
                    <span class="hint">MB 的文件</span>
                    <div style="flex:1"></div>
                    <button class="btn sm primary" id="fScanGo">开始扫描</button>
                </div>`);
                wrap.appendChild(bar);

                const bigCard = A.h(`<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column">
                    <div style="display:flex;align-items:center;gap:8px;padding:10px 14px;border-bottom:1px solid var(--line)">
                        <b style="font-size:12.5px">大文件</b><span class="hint" id="fBigInfo">按大小倒序，最多 300 个</span>
                        <div style="flex:1"></div>
                        <button class="btn sm" data-act="reveal">打开位置</button>
                        <button class="btn sm" data-act="del">移入回收站</button>
                    </div>
                    <div id="fBigHost" style="flex:1;min-height:0"></div>
                </div>`);
                wrap.appendChild(bigCard);

                const cacheCard = A.h(`<div class="card pad-0" style="height:228px;display:flex;flex-direction:column">
                    <div style="display:flex;align-items:center;gap:8px;padding:10px 14px;border-bottom:1px solid var(--line)">
                        <b style="font-size:12.5px">缓存与临时目录</b><span class="hint" id="fCacheInfo"></span>
                        <div style="flex:1"></div>
                        <button class="btn sm" data-act="csize">统计大小</button>
                        <button class="btn sm" data-act="cclean">清理所选</button>
                    </div>
                    <div id="fCacheHost" style="flex:1;min-height:0"></div>
                </div>`);
                wrap.appendChild(cacheCard);

                const bigApi = A.table(A.$('#fBigHost', bigCard), {
                    id: 'folder.big', flex: true, rowKey: 'path', empty: '还没有扫描结果',
                    columns: [
                        { key: 'size', label: '大小', width: 100, align: 'right', render: r => esc(A.fmtBytes(r.size)) },
                        { key: 'path', label: '文件', width: 620 },
                        { key: 'modified', label: '修改时间', width: 150, render: r => esc(A.fmtTime(r.modified)) }
                    ]
                });
                bigApi.setRows(S.big);

                const cacheApi = A.table(A.$('#fCacheHost', cacheCard), {
                    id: 'folder.cache', flex: true, rowKey: 'key', empty: '没有检测到缓存目录',
                    columns: [
                        {
                            key: 'sel', label: '', width: 44, sortable: false,
                            render: r => `<input type="checkbox" data-cpick="${esc(r.key)}" ${S.cachePicked[r.key] ? 'checked' : ''}>`
                        },
                        { key: 'name', label: '名称', width: 160 },
                        { key: 'size', label: '大小', width: 96, align: 'right', render: r => esc(sizeText(r.size)) },
                        { key: 'path', label: '路径', width: 520 }
                    ]
                });

                async function loadCache() {
                    try {
                        const r = await A.api('/api/folder/caches');
                        S.caches = r.items || [];
                        S.caches.forEach(c => { if (!(c.key in S.cachePicked)) S.cachePicked[c.key] = false; });
                        cacheApi.setRows(S.caches);
                        A.$('#fCacheInfo', cacheCard).textContent = '共 ' + S.caches.length + ' 项（清空内容，保留目录）';
                    } catch (e) { A.toast(e.message, 'err'); }
                }
                loadCache();

                cacheApi.el.addEventListener('change', e => {
                    const cb = e.target.closest('input[data-cpick]');
                    if (cb) S.cachePicked[cb.dataset.cpick] = cb.checked;
                });

                A.$('#fScanPick', bar).addEventListener('click', async () => {
                    const p2 = await A.pickPath({ mode: 'dir', title: '选择扫描目录', start: 'C:\\' });
                    if (p2) A.$('#fScanPath', bar).value = p2;
                });

                A.$('#fScanGo', bar).addEventListener('click', async () => {
                    const path = (A.$('#fScanPath', bar).value || '').trim();
                    const minMB = Number(A.$('#fMinMB', bar).value) || 100;
                    const logHost = A.h('<div style="height:140px;display:flex;flex-direction:column"></div>');
                    const log = A.logBox(logHost, { tall: true });
                    const dlg = A.modal({
                        title: '扫描大文件', sub: path + ' · ≥ ' + minMB + ' MB · 可切到其他模块', icon: 'search', width: 640, floating: true,
                        body: logHost, buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                    });
                    try {
                        const task = await A.api('/api/folder/scan', { path: path, minMB: minMB });
                        const st = await watch(task, log);
                        if (st.state === 'done' && st.result) {
                            S.big = st.result.items || [];
                            bigApi.setRows(S.big);
                            A.$('#fBigInfo', bigCard).textContent = '找到 ' + S.big.length + ' 个，合计 ' + A.fmtBytes(st.result.total || 0);
                            A.toast('扫描完成：' + S.big.length + ' 个大文件', 'ok');
                        } else {
                            A.toast('扫描失败：' + (st.stage || ''), 'err');
                        }
                        dlg.close && dlg.close();
                    } catch (e) { A.toast(e.message, 'err'); }
                });

                A.$('[data-act=reveal]', bigCard).addEventListener('click', () => {
                    const row = bigApi.getSelected();
                    if (!row) { A.toast('请先选中一个文件', 'info'); return; }
                    A.api('/api/action/reveal', { path: row.path }).catch(err => A.toast(err.message, 'err'));
                });
                A.$('[data-act=del]', bigCard).addEventListener('click', async () => {
                    const row = bigApi.getSelected();
                    if (!row) { A.toast('请先选中一个文件', 'info'); return; }
                    const ok = await A.confirm('移入回收站', row.path + '\r\n大小：' + A.fmtBytes(row.size) + '\r\n可在回收站还原。');
                    if (!ok) return;
                    try {
                        await A.api('/api/folder/recycle', { path: row.path });
                        A.toast('已移入回收站', 'ok');
                        S.big = S.big.filter(x => x.path !== row.path);
                        bigApi.setRows(S.big);
                    } catch (e) { A.toast(e.message, 'err'); }
                });
                A.$('[data-act=csize]', cacheCard).addEventListener('click', () => {
                    sizeTargets(targetsOf(S.caches), () => loadCache());
                });
                A.$('[data-act=cclean]', cacheCard).addEventListener('click', async () => {
                    const paths = S.caches.filter(c => S.cachePicked[c.key]).map(c => c.path);
                    if (!paths.length) { A.toast('请先勾选要清理的缓存目录', 'info'); return; }
                    const ok = await A.confirm('清理缓存', '将清理 ' + paths.length + ' 个缓存目录里的内容（保留目录本身），正在使用的文件会被跳过。');
                    if (!ok) return;
                    try {
                        const r = await A.api('/api/folder/clean', { paths: paths });
                        A.toast('清理完成，释放 ' + r.freedText, 'ok');
                        loadCache();
                    } catch (e) { A.toast(e.message, 'err'); }
                });
            }

            function paintApps(h) {
                const wrap = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:10px"></div>');
                h.appendChild(wrap);

                const card = A.h(`<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column">
                    <div style="display:flex;align-items:center;gap:8px;padding:10px 14px;border-bottom:1px solid var(--line);flex-wrap:wrap">
                        <b style="font-size:12.5px">应用数据</b>
                        <span class="hint" id="fAppInfo">内置常见程序清单；「全盘扫描」会把所有应用数据目录列出来</span>
                        <div style="flex:1"></div>
                        <button class="btn sm" data-act="deep">全盘扫描</button>
                        <button class="btn sm" data-act="size">统计大小</button>
                        <button class="btn sm" data-act="open">打开目录</button>
                        <button class="btn sm danger" data-act="del">删除所选</button>
                        <button class="btn sm primary" data-act="migrate">迁移所选</button>
                    </div>
                    <div id="fAppHost" style="flex:1;min-height:0"></div>
                </div>`);
                wrap.appendChild(card);

                const tableApi = A.table(A.$('#fAppHost', card), {
                    id: 'folder.apps', flex: true, rowKey: 'key', empty: '没有检测到应用数据目录',
                    columns: [
                        {
                            key: 'sel', label: '', width: 44, sortable: false,
                            render: r => `<input type="checkbox" data-apick="${esc(r.key)}" ${S.appPicked[r.key] ? 'checked' : ''}>`
                        },
                        { key: 'name', label: '名称', width: 190 },
                        { key: 'path', label: '路径', width: 420 },
                        { key: 'size', label: '大小', width: 96, align: 'right', render: r => esc(sizeText(r.size)) },
                        {
                            key: 'note', label: '说明 / 来源', width: 300, sortable: false, render: r => {
                                if (r.link) return `<span class="badge ok">Junction → ${esc(r.target)}</span>`;
                                return esc(r.note || '');
                            }
                        }
                    ]
                });

                async function load(deep) {
                    const info = A.$('#fAppInfo', card);
                    if (deep && info) info.textContent = '正在全盘扫描 AppData / ProgramData / 文档…';
                    try {
                        const r = await A.api('/api/folder/apps' + (deep ? '?deep=1' : ''));
                        S.apps = r.items || [];
                        S.apps.forEach(c => { if (!(c.key in S.appPicked)) S.appPicked[c.key] = false; });
                        tableApi.setRows(S.apps);
                        if (info) {
                            info.textContent = deep
                                ? '全盘扫描完成：共 ' + S.apps.length + ' 个应用数据目录'
                                : '已知 ' + S.apps.length + ' 项，点「全盘扫描」列出全部';
                        }
                    } catch (e) {
                        if (info) info.textContent = '检测失败：' + e.message;
                        A.toast(e.message, 'err');
                    }
                }
                load(false);

                tableApi.el.addEventListener('change', e => {
                    const cb = e.target.closest('input[data-apick]');
                    if (cb) S.appPicked[cb.dataset.apick] = cb.checked;
                });

                A.$('[data-act=deep]', card).addEventListener('click', () => load(true));
                A.$('[data-act=size]', card).addEventListener('click', () => sizeTargets(targetsOf(S.apps), () => load(false)));
                A.$('[data-act=open]', card).addEventListener('click', () => {
                    const row = tableApi.getSelected();
                    if (!row) { A.toast('请先选中一项', 'info'); return; }
                    A.api('/api/action/reveal', { path: row.path }).catch(err => A.toast(err.message, 'err'));
                });

                // 删除所选应用数据（回收站 / 永久删除）
                A.$('[data-act=del]', card).addEventListener('click', async () => {
                    const picked = S.apps.filter(a => S.appPicked[a.key]);
                    if (!picked.length) { A.toast('请先勾选要删除的应用数据目录', 'info'); return; }
                    const list = picked.map(x => '· ' + x.name + '<br><span class="mono" style="font-size:11.5px">' + esc(x.path) + '</span>').join('<br>');
                    const body = A.h(`<div style="font-size:12.8px;line-height:1.85">
                        <div style="margin-bottom:8px">将删除下列应用数据目录（连目录本身一起删）：</div>
                        <div class="mono" style="font-size:11.5px;max-height:150px;overflow:auto;margin-bottom:10px">${list}</div>
                        <label class="check"><input type="radio" name="fDelMode" value="recycle" checked> 移入回收站（可还原，大目录较慢）</label>
                        <label class="check"><input type="radio" name="fDelMode" value="permanent"> 永久删除（不可恢复，速度快）</label>
                        <div class="hint" style="margin-top:8px">删除后该程序的聊天记录 / 登录状态 / 本地设置都会丢失，请先退出对应程序。</div>
                    </div>`);
                    const mode = await new Promise(resolve => {
                        let result = null;
                        const dlg = A.modal({
                            title: '删除应用数据', sub: picked.length + ' 项', icon: 'trash', tone: 'err', width: 560,
                            body: body,
                            buttons: [
                                { text: '取消', onClick: c => c() },
                                {
                                    text: '删除', kind: 'danger', onClick: (c) => {
                                        const sel = A.$('input[name=fDelMode]:checked', dlg.el);
                                        result = sel ? sel.value : 'recycle';
                                        c();
                                    }
                                }
                            ],
                            onClose: () => resolve(result)
                        });
                    });
                    if (!mode) return;
                    const logHost = A.h('<div style="height:170px;display:flex;flex-direction:column"></div>');
                    const log = A.logBox(logHost, { tall: true });
                    A.modal({
                        title: '正在删除应用数据', sub: picked.length + ' 项 · ' + (mode === 'recycle' ? '回收站' : '永久删除') + ' · 可切到其他模块',
                        icon: 'trash', width: 700, body: logHost, floating: true,
                        buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                    });
                    try {
                        const task = await A.api('/api/folder/apps/delete', {
                            items: picked.map(x => ({ path: x.path, name: x.name })), mode: mode
                        });
                        const st = await watch(task, log);
                        if (st.state === 'done' && st.result) {
                            const r = st.result;
                            A.toast('已删除 ' + r.success + ' / ' + r.total + ' 项，释放 ' + (r.freedText || ''), r.failed ? 'warn' : 'ok');
                            if (r.fails && r.fails.length) log.add('未完成：' + r.fails.join('；'), 'error');
                        } else {
                            A.toast('删除失败：' + (st.stage || ''), 'err');
                        }
                        load(false);
                    } catch (e) { A.toast(e.message, 'err'); }
                });

                A.$('[data-act=migrate]', card).addEventListener('click', async () => {
                    const picked = S.apps.filter(a => S.appPicked[a.key]);
                    if (!picked.length) { A.toast('请先勾选要迁移的应用数据', 'info'); return; }
                    const target = await A.pickPath({ mode: 'dir', title: '选择应用数据新位置', start: 'D:\\' });
                    if (!target) return;
                    const names = picked.map(x => '· ' + x.name).join('\r\n');
                    const ok = await A.confirm('迁移应用数据', '把下列数据迁移到 ' + target + '：\r\n' + names +
                        '\r\n\r\n请确认相关程序已退出。迁移后原路径会自动变为 Junction。');
                    if (!ok) return;
                    const logHost = A.h('<div style="height:170px;display:flex;flex-direction:column"></div>');
                    const log = A.logBox(logHost, { tall: true });
                    const dlg = A.modal({
                        title: '正在迁移应用数据', sub: picked.length + ' 项 · 可切到其他模块', icon: 'folder', width: 700, body: logHost, floating: true,
                        buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                    });
                    let okCount = 0;
                    for (const it of picked) {
                        log.add('开始迁移 ' + it.name + ' → ' + target, 'step');
                        try {
                            const task = await A.api('/api/folder/migrate', {
                                path: it.path, name: it.name, target: target, mode: 'junction', verify: true, restart: false
                            });
                            const st = await watch(task, log);
                            if (st.state === 'done') okCount++;
                            else log.add(it.name + '：失败 — ' + (st.stage || ''), 'error');
                        } catch (e) { log.add(it.name + '：' + e.message, 'error'); }
                    }
                    A.toast('应用数据迁移完成：' + okCount + ' / ' + picked.length, okCount === picked.length ? 'ok' : 'warn');
                    load(false);
                });
            }

            function paintUsers(h) {
                const wrap = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:10px"></div>');
                h.appendChild(wrap);

                const card = A.h(`<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column">
                    <div style="display:flex;align-items:center;gap:8px;padding:10px 14px;border-bottom:1px solid var(--line)">
                        <b style="font-size:12.5px">其他用户 / Profile</b>
                        <span class="hint">其他用户目录需管理员权限（临时加载 NTUSER.DAT，只读）</span>
                        <div style="flex:1"></div>
                        <button class="btn sm" data-act="folders">查看该用户的目录</button>
                        <button class="btn sm danger" data-act="del">删除配置目录</button>
                        <button class="btn sm" data-act="refresh">刷新</button>
                        <button class="btn sm" data-act="profile">整份 Profile 迁移</button>
                    </div>
                    <div id="fUserHost" style="flex:1;min-height:0"></div>
                </div>`);
                wrap.appendChild(card);

                const tableApi = A.table(A.$('#fUserHost', card), {
                    id: 'folder.users', flex: true, rowKey: 'sid', empty: '没有读取到用户配置',
                    columns: [
                        { key: 'account', label: '账户', width: 240 },
                        { key: 'profile', label: '配置目录', width: 440 },
                        { key: 'sid', label: 'SID', width: 250 },
                        {
                            key: 'state', label: '状态', width: 150, sortable: false, render: r => {
                                if (r.current) return '<span class="badge info">当前登录用户</span>';
                                if (r.inUse) return '<span class="badge warn">已登录（占用中）</span>';
                                return '<span class="badge line">未登录</span>';
                            }
                        }
                    ]
                });

                async function load() {
                    try {
                        const r = await A.api('/api/folder/users');
                        S.users = r.items || [];
                        tableApi.setRows(S.users);
                    } catch (e) { A.toast(e.message, 'err'); }
                }
                load();

                A.$('[data-act=refresh]', card).addEventListener('click', load);

                // 删除配置目录（账号已删除后的残留清理）
                A.$('[data-act=del]', card).addEventListener('click', async () => {
                    const row = tableApi.getSelected();
                    if (!row) { A.toast('请先选中一个用户', 'info'); return; }
                    if (row.current) { A.toast('不能删除当前正在登录用户的配置目录，请用另一个管理员账户登录后操作', 'err'); return; }
                    if (row.inUse) { A.toast('该用户仍处于登录状态，请先在「用户管理」删除账户并注销 / 重启后再删除', 'err'); return; }
                    const body = A.h(`<div style="font-size:12.8px;line-height:1.85">
                        <div style="margin-bottom:8px">将删除该用户的整份配置目录：</div>
                        <div class="mono" style="font-size:11.5px;margin-bottom:10px">${esc(row.account)}<br>${esc(row.profile)}</div>
                        ${row.orphan ? '<div class="hint" style="margin-bottom:8px">该账户在系统里已不存在（只剩配置残留），删除后会一并清理注册表 ProfileList 项。</div>' : ''}
                        <label class="check"><input type="radio" name="fProfMode" value="recycle" checked> 移入回收站（可还原，大目录较慢）</label>
                        <label class="check"><input type="radio" name="fProfMode" value="permanent"> 永久删除（不可恢复，速度快）</label>
                        <div class="hint" style="margin-top:8px">桌面 / 文档 / 下载 / 微信聊天记录等都在这个目录里，删除后无法找回。</div>
                    </div>`);
                    const mode = await new Promise(resolve => {
                        let result = null;
                        const dlg = A.modal({
                            title: '删除用户配置目录', sub: row.account, icon: 'trash', tone: 'err', width: 580,
                            body: body,
                            buttons: [
                                { text: '取消', onClick: c => c() },
                                {
                                    text: '删除', kind: 'danger', onClick: (c) => {
                                        const sel = A.$('input[name=fProfMode]:checked', dlg.el);
                                        result = sel ? sel.value : 'recycle';
                                        c();
                                    }
                                }
                            ],
                            onClose: () => resolve(result)
                        });
                    });
                    if (!mode) return;
                    const logHost = A.h('<div style="height:180px;display:flex;flex-direction:column"></div>');
                    const log = A.logBox(logHost, { tall: true });
                    A.modal({
                        title: '正在删除用户配置目录', sub: row.account + ' · ' + (mode === 'recycle' ? '回收站' : '永久删除') + ' · 可切到其他模块',
                        icon: 'trash', width: 720, body: logHost, floating: true,
                        buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                    });
                    try {
                        const task = await A.api('/api/folder/profile/delete', {
                            sid: row.sid, profile: row.profile, mode: mode, removeReg: !!row.orphan
                        });
                        const st = await watch(task, log);
                        if (st.state === 'done') {
                            A.toast('配置目录已删除' + (mode === 'recycle' ? '（可在回收站还原）' : ''), 'ok');
                        } else {
                            A.toast('删除失败：' + (st.stage || ''), 'err');
                        }
                        load();
                    } catch (e) { A.toast(e.message, 'err'); }
                });

                A.$('[data-act=folders]', card).addEventListener('click', async () => {
                    const row = tableApi.getSelected();
                    if (!row) { A.toast('请先选中一个用户', 'info'); return; }
                    try {
                        const r = await A.api('/api/folder/users/folders', { profile: row.profile });
                        const items = r.items || [];
                        const body = A.h('<div style="height:420px;display:flex;flex-direction:column"></div>');
                        const t = A.table(body, {
                            id: 'folder.userfolders', flex: true, rowKey: 'id',
                            empty: '没有读到该用户的已知目录',
                            columns: [
                                { key: 'name', label: '目录', width: 140 },
                                { key: 'path', label: '当前位置', width: 420 },
                                { key: 'state', label: '状态', width: 220, sortable: false, render: x => {
                                    if (x.link) return `<span class="badge ok">Junction → ${esc(x.target)}</span>`;
                                    if (!x.exists) return '<span class="badge err">不存在</span>';
                                    return '<span class="badge line">本地目录</span>';
                                } }
                            ]
                        });
                        t.setRows(items);
                        A.modal({
                            title: '用户目录 · ' + row.account, sub: row.profile, icon: 'user', width: 880,
                            body: body, buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                        });
                    } catch (e) { A.toast(e.message, 'err'); }
                });

                A.$('[data-act=profile]', card).addEventListener('click', async () => {
                    const row = tableApi.getSelected();
                    if (!row) { A.toast('请先选中一个用户', 'info'); return; }
                    if (row.current) { A.toast('不能迁移当前登录用户的整份配置，请用另一个管理员账户登录后操作', 'err'); return; }
                    if (row.inUse) { A.toast('该用户仍处于登录状态，请先注销该用户', 'err'); return; }
                    const target = await A.pickPath({ mode: 'dir', title: '选择整份用户配置的新位置', start: 'D:\\' });
                    if (!target) return;
                    const ok1 = await A.confirm('整份 Profile 迁移（第 1 次确认）',
                        '用户：' + row.account + '\r\n原位置：' + row.profile + '\r\n新位置：' + target +
                        '\r\n\r\n会复制全部文件（保留权限）并修改 ProfileImagePath；原目录保留不删。');
                    if (!ok1) return;
                    const ok2 = await A.confirm('整份 Profile 迁移（第 2 次确认）',
                        '修改 ProfileImagePath 后，该用户下次登录会使用新位置。数据不完整会导致无法正常登录。\r\n确认已备份并理解风险？');
                    if (!ok2) return;
                    const logHost = A.h('<div style="height:170px;display:flex;flex-direction:column"></div>');
                    const log = A.logBox(logHost, { tall: true });
                    A.modal({
                        title: '正在迁移整份用户配置', sub: row.account + ' · 可切到其他模块', icon: 'user', width: 720, body: logHost, floating: true,
                        buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                    });
                    try {
                        const task = await A.api('/api/folder/profile/migrate', { sid: row.sid, profile: row.profile, target: target });
                        const st = await watch(task, log);
                        A.toast(st.state === 'done' ? '整份配置迁移完成（重启后生效）' : ('迁移失败：' + (st.stage || '')), st.state === 'done' ? 'ok' : 'err');
                        load();
                    } catch (e) { A.toast(e.message, 'err'); }
                });
            }

            const painters = { overview: paintOverview, records: paintRecords, scan: paintScan, apps: paintApps, users: paintUsers };
            let tab = 'overview';
            drawKpis();
            A.tabs(tabHost, [
                { key: 'overview', label: '空间总览' },
                { key: 'records', label: '迁移记录' },
                { key: 'scan', label: '大文件与缓存' },
                { key: 'apps', label: '应用数据' },
                { key: 'users', label: '其他用户 / Profile' }
            ], tab, k => {
                tab = k;
                bodyHost.innerHTML = '';
                painters[k](bodyHost);
            });
            painters.overview(bodyHost);
        }
    });
})();
