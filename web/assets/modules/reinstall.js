/* 重装方案 ReinstallPlan（v10.0 新增）
   重装前备份方案 · 重装后还原方案 · 一键备份 · 备份记录
   与服务端 Api.Reinstall.ps1 / Worker.Reinstall.ps1 配套 */
(function () {
    const A = App;

    A.register({
        id: 'reinstall',
        name: '重装方案',
        en: 'ReinstallPlan · 重装前备份 / 重装后还原 / 一键备份与清单',
        icon: 'reinstall',
        async render(host) {
            let init = { pre: [], post: [], options: [], history: [], defaultDir: '' };
            try { init = await A.api('/api/reinstall/init'); } catch (e) { A.toast(e.message, 'err'); }

            const p = A.page(host, {
                title: '重装方案',
                sub: '重装系统前该备份什么、重装后按什么顺序还原：清单可勾选、可一键备份、可导出方案',
                actions: [
                    { text: '导出方案', icon: 'download', onClick: () => exportPlan() },
                    { text: '一键备份', icon: 'play', kind: 'primary', onClick: () => showTab('backup') }
                ]
            });

            const bar = A.h('<div class="re-top"></div>');
            p.body.appendChild(bar);
            const tabHost = A.h('<div></div>');
            p.body.appendChild(tabHost);
            const view = A.h('<div class="re-view"></div>');
            p.body.appendChild(view);

            let tab = 'pre';
            const tabbar = A.tabs(tabHost, [
                { key: 'pre', label: '备份方案' },
                { key: 'post', label: '还原方案' },
                { key: 'backup', label: '一键备份' },
                { key: 'restore', label: '一键还原' },
                { key: 'history', label: '备份记录' }
            ], tab, k => showTab(k));

            function count(part) {
                let total = 0, done = 0;
                (init[part] || []).forEach(ph => (ph.items || []).forEach(it => { total++; if (it.done) done++; }));
                return { total, done, pct: total ? Math.round(done * 100 / total) : 0 };
            }

            function paintBar() {
                const a = count('pre'), b = count('post');
                bar.innerHTML = `<div class="re-score">
                        <div class="re-score-item">
                            <span class="rs-name">重装前备份</span>
                            <span class="rs-num">${a.done}/${a.total}</span>
                            <span class="rs-bar"><i style="width:${a.pct}%"></i></span>
                        </div>
                        <div class="re-score-item">
                            <span class="rs-name">重装后还原</span>
                            <span class="rs-num">${b.done}/${b.total}</span>
                            <span class="rs-bar"><i style="width:${b.pct}%"></i></span>
                        </div>
                        <button class="btn sm" data-reset>清空勾选</button>
                        <span class="hint">共 ${a.total + b.total} 项 · 勾选状态自动保存</span>
                    </div>`;
                A.$('[data-reset]', bar).addEventListener('click', async () => {
                    const ok = await A.confirm('清空勾选', '确定清空全部勾选记录？（只清状态，不删任何备份文件）');
                    if (!ok) return;
                    try {
                        await A.api('/api/reinstall/check/reset', { all: true });
                        (init.pre || []).concat(init.post || []).forEach(ph => (ph.items || []).forEach(it => { it.done = false; }));
                        paintBar();
                        showTab(tab);
                        A.toast('已清空勾选');
                    } catch (e) { A.toast(e.message, 'err'); }
                });
            }

            function showTab(k) {
                tab = k;
                A.$$('.tab', tabbar).forEach(x => x.classList.toggle('active', x.dataset.key === k));
                view.innerHTML = '';
                if (k === 'pre') drawPlan('pre');
                else if (k === 'post') drawPlan('post');
                else if (k === 'backup') drawBackup();
                else if (k === 'restore') drawRestore();
                else drawHistory();
            }

            /* ── ①② 备份 / 还原方案 ── */
            function drawPlan(part) {
                const intro = part === 'pre'
                    ? '按时间顺序做：提前 3 天清点、前一天补数据、当天最后确认。勾选一项就少一个踩坑点。'
                    : '装完系统按顺序做：先驱动能上网，再软件、网络、账号共享、资料回迁，最后激活与体检。';
                const wrap = A.h(`<div class="re-plan">
                    <div class="notice"><div><b>${part === 'pre' ? '重装前：备份方案' : '重装后：还原方案'}</b><br>${A.esc(intro)}</div></div>
                    <div class="re-phases"></div>
                </div>`);
                view.appendChild(wrap);
                const phases = A.$('.re-phases', wrap);
                (init[part] || []).forEach(ph => {
                    let total = 0, done = 0;
                    (ph.items || []).forEach(it => { total++; if (it.done) done++; });
                    const card = A.h(`<div class="card re-phase">
                        <div class="re-ph">
                            <div><b>${A.esc(ph.name)}</b><em>${A.esc(ph.sub || '')}</em></div>
                            <span class="re-ph-count">${done}/${total}</span>
                        </div>
                        <div class="re-items"></div>
                    </div>`);
                    const list = A.$('.re-items', card);
                    (ph.items || []).forEach(it => {
                        const row = A.h(`<label class="re-item${it.done ? ' done' : ''}">
                            <input type="checkbox" ${it.done ? 'checked' : ''}>
                            <div class="re-main">
                                <div class="re-t">${A.esc(it.title)}${it.must ? '<span class="re-must">必做</span>' : '<span class="re-opt">按需</span>'}<span class="re-id">${A.esc(it.id)}</span></div>
                                <div class="re-how">${A.esc(it.how)}</div>
                                ${it.tip ? `<div class="re-tip">${A.esc(it.tip)}</div>` : ''}
                            </div>
                        </label>`);
                        A.$('input', row).addEventListener('change', async ev => {
                            const on = ev.target.checked;
                            it.done = on;
                            row.classList.toggle('done', on);
                            const c = A.$('.re-ph-count', card);
                            const nums = (ph.items || []).filter(x => x.done).length;
                            c.textContent = nums + '/' + (ph.items || []).length;
                            paintBar();
                            try { await A.api('/api/reinstall/check', { id: it.id, done: on }); }
                            catch (e) { A.toast(e.message, 'err'); }
                        });
                        list.appendChild(row);
                    });
                    phases.appendChild(card);
                });
            }

            /* ── ③ 一键备份 ── */
            let dirInput = null, runLog = null, runBar = null, runState = null;
            let cancelBtn = null, cancelRequested = false, curRunDir = '';

            function drawBackup() {
                const opts = init.options || [];
                const wrap = A.h(`<div class="re-backup">
                    <div class="card re-bk-card">
                        <div class="re-bk-head">
                            <b>备份内容</b>
                            <span class="hint">默认勾选建议必做的项目；驱动包最慢，但还原时最省事</span>
                        </div>
                        <div class="re-opts">${opts.map(o => `<label class="re-opt-row">
                                <input type="checkbox" value="${A.esc(o.id)}" ${o.must ? 'checked' : ''}>
                                <div><b>${A.esc(o.name)}</b><em>${A.esc(o.desc)}</em></div>
                            </label>`).join('')}</div>
                        <div class="re-dir">
                            <span>备份到</span>
                            <input class="input mono" data-dir value="${A.esc(init.defaultDir || '')}" placeholder="默认：data\\web\\reinstall\\重装备份_计算机名_时间">
                            <button class="btn sm" data-pick>选择目录</button>
                            <button class="btn sm" data-open>打开目录</button>
                        </div>
                        <div class="btn-row">
                            <button class="btn primary" data-start>开始备份</button>
                            <button class="btn" data-cancel disabled>取消备份</button>
                            <span class="hint">取消会停止当前备份，并删除已经备份的目录。备份全部在本机完成，不上传任何数据。</span>
                        </div>
                    </div>
                    <div class="card re-run">
                        <div class="re-run-head">
                            <b>执行进度</b>
                            <span class="re-run-state" data-state>待开始</span>
                        </div>
                        <div class="re-progress"><i data-bar style="width:0%"></i></div>
                        <div class="re-log" data-log><span class="ln info"><span class="t">--:--</span><span class="tx">选择目录后点「开始备份」</span></span></div>
                    </div>
                </div>`);
                view.appendChild(wrap);
                dirInput = A.$('[data-dir]', wrap);
                runLog = A.$('[data-log]', wrap);
                runBar = A.$('[data-bar]', wrap);
                runState = A.$('[data-state]', wrap);
                cancelBtn = A.$('[data-cancel]', wrap);

                A.$('[data-pick]', wrap).addEventListener('click', async () => {
                    const d = await A.pickPath({ title: '选择备份目录', mode: 'dir', start: dirInput.value || '' });
                    if (d) dirInput.value = d;
                });
                A.$('[data-open]', wrap).addEventListener('click', async () => {
                    const d = dirInput.value.trim();
                    if (!d) { A.toast('先选择或填写备份目录', 'err'); return; }
                    try { await A.api('/api/action/reveal', { path: d }); }
                    catch (e) { A.toast(e.message, 'err'); }
                });

                A.$('[data-start]', wrap).addEventListener('click', async () => {
                    const items = A.$$('.re-opts input:checked', wrap).map(x => x.value);
                    if (!items.length) { A.toast('至少勾选一项备份内容', 'err'); return; }
                    const btn = A.$('[data-start]', wrap);
                    btn.disabled = true;
                    cancelRequested = false;
                    curRunDir = dirInput.value.trim();
                    cancelBtn.disabled = false;
                    runState.textContent = '正在创建任务…';
                    runLog.innerHTML = '';
                    runBar.style.width = '0%';
                    try {
                        const t = await A.api('/api/reinstall/backup', { dir: dirInput.value.trim(), items: items });
                        A.toast('备份任务已开始：' + t.title);
                        A.watchTask(t.id, {
                            onState(st) {
                                runState.textContent = (st.stage || st.state) + ' · ' + (st.progress || 0) + '%';
                                runBar.style.width = (st.progress || 0) + '%';
                            },
                            onLogs(logs) {
                                runLog.innerHTML = logs.map(l => `<span class="ln ${A.esc(l.level || 'info')}"><span class="t">${A.esc(l.t || '')}</span><span class="tx">${A.esc(l.text || '')}</span></span>`).join('');
                                runLog.scrollTop = runLog.scrollHeight;
                            },
                            onDone(st) {
                                btn.disabled = false;
                                cancelBtn.disabled = true;
                                if (st.state === 'error') {
                                    if (cancelRequested) {
                                        runState.textContent = '已取消';
                                        A.toast('已取消备份，本次备份目录已删除', 'info');
                                    } else {
                                        runState.textContent = '失败';
                                        A.toast('备份失败：' + (st.stage || ''), 'err');
                                    }
                                    cancelRequested = false;
                                    return;
                                }
                                cancelRequested = false;
                                runState.textContent = '已完成';
                                runBar.style.width = '100%';
                                const r = st.result || {};
                                init.history = [{ name: (r.folder || '').split('\\').pop(), path: r.folder, time: A.fmtTime(new Date().toISOString()) }].concat(init.history || []);
                                A.modal({
                                    title: '备份完成', sub: (r.files || 0) + ' 个文件 · ' + (r.sizeText || ''), icon: 'check', width: 620,
                                    body: `<div style="font-size:12.5px;line-height:1.9">
                                            <b>备份目录</b><br><span class="mono" style="word-break:break-all">${A.esc(r.folder || '')}</span>
                                            <div style="margin-top:10px"><b>已生成</b></div>
                                            <div class="hint">${(r.summary || []).map(x => '· ' + A.esc(x)).join('<br>')}</div>
                                            ${(r.failed && r.failed.length) ? `<div class="notice err" style="margin-top:10px"><div><b>需人工处理</b><br>${r.failed.map(x => A.esc(x)).join('<br>')}</div></div>` : ''}
                                        </div>`,
                                    buttons: [
                                        { text: '打开备份目录', kind: 'primary', onClick: () => A.api('/api/action/reveal', { path: r.folder }).catch(e => A.toast(e.message, 'err')) },
                                        { text: '关闭', onClick: c => c() }
                                    ]
                                });
                            },
                            onError(e) { runState.textContent = '状态读取失败：' + e.message; }
                        });
                    } catch (e) {
                        btn.disabled = false;
                        cancelBtn.disabled = true;
                        runState.textContent = '创建任务失败';
                        A.toast(e.message, 'err');
                    }
                });

                // 取消备份：通知后台停止，并在当前步骤结束后删除本次已备份的目录
                cancelBtn.addEventListener('click', async () => {
                    if (!cancelRequested) {
                        const yes = await A.confirm('取消备份',
                            '停止当前备份，并删除已经备份的目录？\r\n\r\n' + (curRunDir || '') + '\r\n（本次已生成的文件会一起删除）');
                        if (!yes) return;
                        cancelRequested = true;
                    }
                    try {
                        await A.api('/api/reinstall/cancel', { dir: curRunDir });
                        runState.textContent = '已请求取消，当前步骤结束后删除已备份目录…';
                        A.toast('已请求取消，稍后自动删除本次备份目录', 'info');
                    } catch (e) {
                        A.toast(e.message, 'err');
                    }
                });
            }

            /* ── ④ 一键还原（v10.7 新增） ── */
            let rDirInput = null, rOptsBox = null, rHint = null, rLog = null, rBar = null, rState = null;
            let rCancelBtn = null, rCancelRequested = false, rLastDir = '';

            function drawRestore() {
                const latest = rLastDir || ((init.history && init.history[0] && init.history[0].path) || '');
                const wrap = A.h(`<div class="re-backup">
                    <div class="card re-bk-card">
                        <div class="re-bk-head">
                            <b>还原内容</b>
                            <span class="hint" data-hint>先选「一键备份」生成的目录，点「检测」识别可自动还原的内容</span>
                        </div>
                        <div class="re-opts" data-opts><div class="hint" style="padding:8px 2px">尚未检测，选择备份目录后点「检测」</div></div>
                        <div class="re-dir">
                            <span>备份目录</span>
                            <input class="input mono" data-rdir value="${A.esc(latest)}" placeholder="选择 重装备份_计算机_时间 目录">
                            <button class="btn sm" data-rpick>选择目录</button>
                            <button class="btn sm" data-rscan>检测</button>
                            <button class="btn sm" data-ropen>打开目录</button>
                        </div>
                        <div class="btn-row">
                            <button class="btn primary" data-rstart>开始还原</button>
                            <button class="btn" data-rcancel disabled>取消还原</button>
                            <span class="hint">还原前会自动把当前 hosts / 网卡配置 / 注册表关键项导出到回滚目录，出问题可取回</span>
                        </div>
                    </div>
                    <div class="card re-run">
                        <div class="re-run-head">
                            <b>执行进度</b>
                            <span class="re-run-state" data-rstate>待开始</span>
                        </div>
                        <div class="re-progress"><i data-rbar style="width:0%"></i></div>
                        <div class="re-log" data-rlog><span class="ln info"><span class="t">--:--</span><span class="tx">选择备份目录后点「检测」，勾选要还原的内容，再点「开始还原」</span></span></div>
                    </div>
                </div>`);
                view.appendChild(wrap);
                rDirInput = A.$('[data-rdir]', wrap);
                rOptsBox = A.$('[data-opts]', wrap);
                rHint = A.$('[data-hint]', wrap);
                rLog = A.$('[data-rlog]', wrap);
                rBar = A.$('[data-rbar]', wrap);
                rState = A.$('[data-rstate]', wrap);
                rCancelBtn = A.$('[data-rcancel]', wrap);

                async function scan(silent) {
                    const dir = rDirInput.value.trim();
                    if (!dir) {
                        if (!silent) A.toast('先选择备份目录', 'err');
                        rOptsBox.innerHTML = '<div class="hint" style="padding:8px 2px">尚未检测，选择备份目录后点「检测」</div>';
                        return;
                    }
                    rLastDir = dir;
                    rOptsBox.innerHTML = '<div class="hint" style="padding:8px 2px">正在检测…</div>';
                    try {
                        const r = await A.api('/api/reinstall/restore/scan', { dir: dir });
                        rOptsBox.innerHTML = (r.items || []).map(o => `<label class="re-opt-row${o.available ? '' : ' off'}">
                                <input type="checkbox" value="${A.esc(o.id)}" ${o.on ? 'checked' : ''} ${o.available ? '' : 'disabled'}>
                                <div><b>${A.esc(o.name)}</b><em>${A.esc(o.desc)}</em></div>
                            </label>`).join('');
                        rHint.textContent = r.available > 0
                            ? `已检测到 ${r.available} 项可自动还原，勾选后点「开始还原」`
                            : '该目录没有检测到可自动还原的内容，请确认选的是「一键备份」生成的目录';
                    } catch (e) {
                        rOptsBox.innerHTML = '<div class="hint" style="padding:8px 2px">检测失败：' + A.esc(e.message) + '</div>';
                        if (!silent) A.toast(e.message, 'err');
                    }
                }

                A.$('[data-rpick]', wrap).addEventListener('click', async () => {
                    const d = await A.pickPath({ title: '选择备份目录', mode: 'dir', start: rDirInput.value || '' });
                    if (d) { rDirInput.value = d; scan(); }
                });
                A.$('[data-rscan]', wrap).addEventListener('click', () => scan(false));
                A.$('[data-ropen]', wrap).addEventListener('click', async () => {
                    const d = rDirInput.value.trim();
                    if (!d) { A.toast('先选择或填写备份目录', 'err'); return; }
                    try { await A.api('/api/action/reveal', { path: d }); }
                    catch (e) { A.toast(e.message, 'err'); }
                });

                A.$('[data-rstart]', wrap).addEventListener('click', async () => {
                    const dir = rDirInput.value.trim();
                    const items = A.$$('.re-opts input:checked', wrap).map(x => x.value);
                    if (!dir) { A.toast('先选择备份目录', 'err'); return; }
                    if (!items.length) { A.toast('至少勾选一项可还原内容（先点「检测」）', 'err'); return; }
                    const names = A.$$('.re-opts input:checked', wrap).map(x => A.$('b', x.parentElement).textContent);
                    const yes = await A.confirm('开始一键还原',
                        '即将把以下内容写入当前系统：\r\n\r\n' + names.join('、') + '\r\n\r\n来源备份：' + dir +
                        '\r\n\r\n还原前会自动把当前 hosts / 网卡配置 / 注册表关键项导出到回滚目录。\r\n\r\n确定开始还原吗？');
                    if (!yes) return;
                    const btn = A.$('[data-rstart]', wrap);
                    btn.disabled = true;
                    rCancelRequested = false;
                    rCancelBtn.disabled = false;
                    rState.textContent = '正在创建任务…';
                    rLog.innerHTML = '';
                    rBar.style.width = '0%';
                    try {
                        const t = await A.api('/api/reinstall/restore', { dir: dir, items: items });
                        A.toast('还原任务已开始：' + t.title);
                        A.watchTask(t.id, {
                            onState(st) {
                                rState.textContent = (st.stage || st.state) + ' · ' + (st.progress || 0) + '%';
                                rBar.style.width = (st.progress || 0) + '%';
                            },
                            onLogs(logs) {
                                rLog.innerHTML = logs.map(l => `<span class="ln ${A.esc(l.level || 'info')}"><span class="t">${A.esc(l.t || '')}</span><span class="tx">${A.esc(l.text || '')}</span></span>`).join('');
                                rLog.scrollTop = rLog.scrollHeight;
                            },
                            onDone(st) {
                                btn.disabled = false;
                                rCancelBtn.disabled = true;
                                if (st.state === 'error') {
                                    rState.textContent = '失败';
                                    A.toast('还原失败：' + (st.stage || ''), 'err');
                                    return;
                                }
                                rState.textContent = st.result && st.result.cancelled ? '已取消' : '已完成';
                                rBar.style.width = '100%';
                                const r = st.result || {};
                                A.modal({
                                    title: st.result && r.cancelled ? '已取消还原' : '还原完成',
                                    sub: '成功 ' + ((r.ok || []).length) + ' 项 · 失败 ' + ((r.failed || []).length) + ' 项',
                                    icon: (r.failed || []).length ? 'alert' : 'check', width: 640,
                                    body: `<div style="font-size:12.5px;line-height:1.9">
                                            ${(r.ok && r.ok.length) ? `<b>已完成</b><div class="hint">${r.ok.map(x => '· ' + A.esc(x)).join('<br>')}</div>` : ''}
                                            ${(r.failed && r.failed.length) ? `<div class="notice err" style="margin-top:10px"><div><b>需手工处理</b><br>${r.failed.map(x => A.esc(x)).join('<br>')}</div></div>` : ''}
                                            <div style="margin-top:10px"><b>回滚目录</b><br><span class="mono" style="word-break:break-all">${A.esc(r.rollback || '')}</span></div>
                                            <div class="hint" style="margin-top:8px">${A.esc(r.tips || '')}</div>
                                        </div>`,
                                    buttons: [
                                        { text: '打开回滚目录', onClick: () => A.api('/api/action/reveal', { path: r.rollback }).catch(e => A.toast(e.message, 'err')) },
                                        { text: '关闭', kind: 'primary', onClick: c => c() }
                                    ]
                                });
                            },
                            onError(e) { rState.textContent = '状态读取失败：' + e.message; }
                        });
                    } catch (e) {
                        btn.disabled = false;
                        rCancelBtn.disabled = true;
                        rState.textContent = '创建任务失败';
                        A.toast(e.message, 'err');
                    }
                });

                rCancelBtn.addEventListener('click', async () => {
                    if (!rCancelRequested) {
                        const yes = await A.confirm('取消还原', '当前项目执行完就停止；已经还原的内容需要到回滚目录手工恢复。确定取消吗？');
                        if (!yes) return;
                        rCancelRequested = true;
                    }
                    try {
                        await A.api('/api/reinstall/restore/cancel', {});
                        rState.textContent = '已请求取消，当前项目结束后停止…';
                        A.toast('已请求取消', 'info');
                    } catch (e) { A.toast(e.message, 'err'); }
                });

                scan(true);
            }

            /* ── ⑤ 备份记录 ── */
            function drawHistory() {
                const wrap = A.h(`<div class="re-history">
                    <div class="asst-top">
                        <span class="hint">这里列出本模块生成过的备份目录（默认在 data\\web\\reinstall 下）</span>
                        <div style="flex:1"></div>
                        <button class="btn sm" data-refresh>刷新</button>
                    </div>
                    <div data-table></div>
                </div>`);
                view.appendChild(wrap);
                const tbl = A.table(A.$('[data-table]', wrap), {
                    id: 'reinstall.history',
                    flex: true,
                    rowKey: 'path',
                    columns: [
                        { key: 'name', label: '备份目录', width: 300 },
                        { key: 'time', label: '生成时间', width: 150 },
                        { key: 'path', label: '完整路径', width: 420 }
                    ],
                    empty: '还没有备份记录，去「一键备份」跑一次'
                });
                tbl.el.classList.add('flex');
                const load = async () => {
                    try {
                        const r = await A.api('/api/reinstall/history');
                        init.history = r.items || [];
                        tbl.setRows(init.history);
                    } catch (e) { A.toast(e.message, 'err'); }
                };
                load();
                A.$('[data-refresh]', wrap).addEventListener('click', load);
                A.$('[data-table]', wrap).addEventListener('dblclick', async () => {
                    const row = tbl.getSelected();
                    if (!row) return;
                    try { await A.api('/api/action/reveal', { path: row.path }); }
                    catch (e) { A.toast(e.message, 'err'); }
                });
            }

            async function exportPlan() {
                try {
                    const r = await A.api('/api/reinstall/report');
                    A.downloadText(r.name || '重装方案.md', r.text || '', 'text/markdown;charset=utf-8');
                    A.toast('已导出方案：' + (r.name || '重装方案.md'));
                } catch (e) { A.toast(e.message, 'err'); }
            }

            paintBar();
            showTab('pre');
        }
    });
})();
