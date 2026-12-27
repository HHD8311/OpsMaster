/* ═══════════════════════════════════════════════════════════
   磁盘清理 DiskClean（v11.0 新增）
   扫描系统盘缓存与垃圾 · 等级标注与解释 · 按等级选择 · 后台清理
   ═══════════════════════════════════════════════════════════ */
(function () {
    const A = App;
    const STYLE_ID = 'dc-style';

    if (!document.getElementById(STYLE_ID)) {
        const st = document.createElement('style');
        st.id = STYLE_ID;
        st.textContent = `
.dc-disks{display:grid;grid-template-columns:repeat(auto-fit,minmax(230px,1fr));gap:10px}
.dc-disk{border:1px solid var(--line);border-radius:9px;padding:10px 12px;background:var(--soft-bg)}
.dc-disk .dc-dk-top{display:flex;align-items:baseline;justify-content:space-between;gap:8px;margin-bottom:7px}
.dc-disk .dc-dk-name{font-weight:700;font-size:12.5px;color:var(--text)}
.dc-disk .dc-dk-free{font-size:11px;color:var(--sub)}
.dc-disk .dc-bar{height:7px;border-radius:4px;background:var(--line-soft);overflow:hidden}
.dc-disk .dc-bar i{display:block;height:100%;border-radius:4px;background:linear-gradient(90deg,var(--primary-l),var(--primary))}
.dc-disk .dc-bar i.low{background:linear-gradient(90deg,#f08a6b,var(--err))}
.dc-toolbar{display:flex;align-items:center;gap:8px;flex-wrap:wrap}
.dc-seg{display:inline-flex;border:1px solid var(--line);border-radius:8px;overflow:hidden}
.dc-seg button{height:28px;padding:0 12px;border:0;background:var(--card);color:var(--ink-2);font-size:12px;cursor:pointer;border-right:1px solid var(--line)}
.dc-seg button:last-child{border-right:0}
.dc-seg button:hover{background:var(--hover-bg)}
.dc-seg button.active{background:var(--sel);color:var(--primary-d);font-weight:700}
.dc-gtitle{font-size:12.5px;font-weight:700;color:var(--text);margin:2px 0 2px;display:flex;align-items:center;gap:8px}
.dc-gtitle .cnt{font-size:11px;font-weight:400;color:var(--sub)}
.dc-list{display:flex;flex-direction:column;gap:8px}
.dc-item{display:flex;align-items:flex-start;gap:10px;padding:11px 13px;border:1px solid var(--line);border-left-width:3px;border-radius:9px;background:var(--card);cursor:pointer}
.dc-item:hover{border-color:var(--card-hover-line)}
.dc-item.lv-safe{border-left-color:var(--ok)}
.dc-item.lv-warn{border-left-color:var(--warn)}
.dc-item.lv-danger{border-left-color:var(--err)}
.dc-item.off{opacity:.55}
.dc-item input{margin-top:2px;width:15px;height:15px;flex:0 0 auto;accent-color:var(--primary-d)}
.dc-main{flex:1;min-width:0}
.dc-line1{display:flex;align-items:center;gap:8px;flex-wrap:wrap}
.dc-name{font-size:12.8px;font-weight:700;color:var(--text)}
.dc-size{font-size:12px;font-weight:700;color:var(--primary-d);margin-left:auto}
.dc-meta{font-size:11px;color:var(--sub);margin-top:3px}
.dc-path{font-size:10.5px;color:var(--sub);margin-top:4px;word-break:break-all;line-height:1.5}
.dc-explain{margin-top:7px;padding:8px 10px;border-radius:7px;background:var(--soft-bg);border:1px solid var(--line-soft);font-size:11.8px;line-height:1.85;color:var(--ink-2)}
.dc-more{border:0;background:none;color:var(--primary-d);font-size:11px;cursor:pointer;padding:0 2px;white-space:nowrap}
.dc-more:hover{text-decoration:underline}
.dc-tags{display:inline-flex;gap:5px;flex-wrap:wrap}
.dc-runbar{position:sticky;bottom:8px;z-index:5;display:flex;align-items:center;gap:12px;flex-wrap:wrap;
  background:var(--card);border:1px solid var(--card-hover-line);border-radius:11px;padding:11px 15px;
  box-shadow:0 8px 26px rgba(20,26,40,.14)}
.dc-runinfo{flex:1;min-width:200px;font-size:12.5px;color:var(--ink-2);line-height:1.7}
.dc-runinfo b{color:var(--primary-d);font-size:14px}
.dc-prog{height:7px;border-radius:4px;background:var(--line-soft);overflow:hidden;margin:10px 0 8px}
.dc-prog i{display:block;height:100%;width:0;background:linear-gradient(90deg,var(--primary-l),var(--primary));transition:width .25s}
.dc-runstate{font-size:11.5px;color:var(--sub);margin-bottom:6px}
.dc-dism-card{border-style:dashed;border-color:var(--warn-line)}
.dc-admin{font-size:11.5px;color:var(--warn-text);background:var(--warn-bg);border:1px solid var(--warn-line);border-radius:8px;padding:7px 11px;line-height:1.7}
@media (max-width:760px){
  .dc-size{margin-left:0;width:100%}
  .dc-runbar{bottom:0;border-radius:0;border-left:0;border-right:0}
  .dc-item{padding:10px}
}
`;
        document.head.appendChild(st);
    }

    A.register({
        id: 'diskclean',
        name: '磁盘清理',
        en: 'DiskClean · 扫描系统盘缓存与垃圾 / 分级解释 / 安全清理',
        icon: 'trash',

        async render(host) {
            const p = A.page(host, {
                title: '磁盘清理',
                sub: '扫描系统盘缓存与垃圾，按影响等级选择后清理；不会触碰文档、桌面、下载等个人文件',
                actions: [
                    { text: '系统磁盘清理 cleanmgr', icon: 'external', onClick: openCleanmgr }
                ]
            });

            const state = {
                items: [],
                disks: [],
                admin: false,
                selected: new Set(),
                scanning: false,
                running: false
            };

            /* ── 磁盘总览 ── */
            const diskCard = A.h(`<div class="card">
                <div class="card-title">磁盘总览<span class="sub">固定磁盘的容量与剩余空间</span></div>
                <div class="dc-disks" id="dcDisks"><div class="empty" style="grid-column:1/-1">尚未扫描，点击下方「扫描垃圾」</div></div>
            </div>`);
            p.body.appendChild(diskCard);

            /* ── 工具条 ── */
            const toolCard = A.h(`<div class="card">
                <div class="dc-toolbar">
                    <button class="btn primary" id="dcScan">${A.icon('refresh', 14)}<span>扫描垃圾</span></button>
                    <span class="dc-seg" id="dcLevel">
                        <button data-level="safe">仅安全项（推荐）</button>
                        <button data-level="safe-warn">安全 + 谨慎</button>
                        <button data-level="all">全部（含高风险）</button>
                    </span>
                    <button class="btn sm" id="dcAll">全选</button>
                    <button class="btn sm" id="dcClear">清空</button>
                </div>
                <div class="dc-toolbar" style="margin-top:10px">
                    <label class="check" style="margin:0">
                        <input type="checkbox" id="dcDismQuick">
                        <span>同时执行 <b>DISM 系统组件清理</b>（耗时较长、大小无法预估，可在下方单独查看）</span>
                    </label>
                </div>
                <div id="dcAdmin" style="margin-top:10px"></div>
            </div>`);
            p.body.appendChild(toolCard);

            /* ── 扫描结果 ── */
            const groupsHost = A.h('<div id="dcGroups"></div>');
            p.body.appendChild(groupsHost);

            /* ── 执行区 ── */
            const runCard = A.h(`<div class="dc-runbar" id="dcRunbar">
                <div class="dc-runinfo" id="dcSummary">尚未扫描</div>
                <button class="btn primary" id="dcStart" disabled>开始清理</button>
                <button class="btn" id="dcCancel" disabled>取消任务</button>
            </div>`);
            p.body.appendChild(runCard);

            const logCard = A.h(`<div class="card" id="dcLogCard" hidden>
                <div class="card-title">执行日志<span class="sub" id="dcLogState">等待开始</span></div>
                <div class="dc-prog"><i id="dcBar"></i></div>
                <div class="logbox" id="dcLog" style="max-height:320px"></div>
            </div>`);
            p.body.appendChild(logCard);

            const $scan = A.$('#dcScan', toolCard);
            const $all = A.$('#dcAll', toolCard);
            const $clear = A.$('#dcClear', toolCard);
            const $dismQuick = A.$('#dcDismQuick', toolCard);
            const $admin = A.$('#dcAdmin', toolCard);
            const $summary = A.$('#dcSummary', runCard);
            const $start = A.$('#dcStart', runCard);
            const $cancel = A.$('#dcCancel', runCard);
            const $logCard = A.$('#dcLogCard', logCard);
            const $log = A.$('#dcLog', logCard);
            const $bar = A.$('#dcBar', logCard);
            const $logState = A.$('#dcLogState', logCard);

            let watcher = null;

            function itemById(id) {
                return state.items.find(x => x.id === id);
            }

            function fmtSize(n) {
                return A.fmtBytes(n || 0);
            }

            /* ── 磁盘卡片 ── */
            function renderDisks() {
                const box = A.$('#dcDisks', diskCard);
                if (!state.disks.length) {
                    box.innerHTML = '<div class="empty" style="grid-column:1/-1">未检测到固定磁盘</div>';
                    return;
                }
                box.innerHTML = state.disks.map(d => {
                    const low = d.freePct < 12;
                    return `<div class="dc-disk">
                        <div class="dc-dk-top">
                            <span class="dc-dk-name">${A.esc(d.name)}${d.label ? ' · ' + A.esc(d.label) : ''}</span>
                            <span class="dc-dk-free">剩余 ${fmtSize(d.free)} / ${fmtSize(d.total)}（${d.freePct}%）</span>
                        </div>
                        <div class="dc-bar"><i class="${low ? 'low' : ''}" style="width:${d.usedPct}%"></i></div>
                    </div>`;
                }).join('');
            }

            function adminNotice() {
                if (state.admin) { $admin.innerHTML = ''; return; }
                $admin.innerHTML = '<div class="dc-admin">当前为<b>普通权限</b>：Windows 更新缓存、Prefetch、内存转储、系统日志、还原点等项目可能无法完整扫描或删除；建议以管理员身份启动网页版后重新扫描。</div>';
            }

            /* ── 结果分组渲染 ── */
            const GROUPS = [
                { level: 'safe', title: '安全项（可直接清理）', cls: 'ok' },
                { level: 'warn', title: '谨慎项（建议了解影响后选择）', cls: 'warn' },
                { level: 'danger', title: '高风险项（默认不勾选，勾选需确认）', cls: 'danger' }
            ];

            function renderGroups() {
                groupsHost.innerHTML = '';
                if (!state.items.length) {
                    groupsHost.innerHTML = '<div class="card"><div class="empty">点击「扫描垃圾」获取可清理项</div></div>';
                    return;
                }
                GROUPS.forEach(g => {
                    const rows = state.items.filter(it => it.level === g.level && it.kind !== 'dism');
                    if (!rows.length) return;
                    const card = A.h(`<div class="card" style="margin-bottom:12px">
                        <div class="dc-gtitle"><span class="badge ${g.cls}">${g.level === 'safe' ? '安全' : g.level === 'warn' ? '谨慎' : '高风险'}</span>${g.title}<span class="cnt">${rows.length} 项</span></div>
                        <div class="dc-list" data-group="${g.level}"></div>
                    </div>`);
                    const list = A.$('.dc-list', card);
                    rows.forEach(it => list.appendChild(renderItem(it)));
                    groupsHost.appendChild(card);
                });

                // DISM 独立动作卡
                const dism = itemById('dism');
                if (dism) groupsHost.appendChild(renderDismCard(dism));

                bindChecks();
                updateSummary();
                syncDismQuick();
            }

            function renderItem(it) {
                const checked = state.selected.has(it.id);
                const disabled = it.available === false;
                const lvText = it.level === 'safe' ? '安全' : it.level === 'warn' ? '谨慎' : '高风险';
                const badgeCls = it.level === 'safe' ? 'ok' : it.level === 'warn' ? 'warn' : 'err';
                const el = A.h(`<label class="dc-item lv-${it.level}${disabled ? ' off' : ''}" data-id="${A.esc(it.id)}">
                    <input type="checkbox" ${checked ? 'checked' : ''} ${disabled ? 'disabled' : ''}>
                    <div class="dc-main">
                        <div class="dc-line1">
                            <span class="dc-name">${A.esc(it.name)}</span>
                            <span class="badge ${badgeCls}">${lvText}</span>
                            ${it.needAdmin ? '<span class="badge line">需管理员</span>' : ''}
                            ${it.available === false ? '<span class="badge err">当前不可用</span>' : ''}
                            <button type="button" class="dc-more" data-more>说明</button>
                            <span class="dc-size">${it.size > 0 ? fmtSize(it.size) : '—'}</span>
                        </div>
                        <div class="dc-meta">${it.files > 0 ? '约 ' + it.files.toLocaleString() + ' 个文件' : '未统计到文件'}${disabled ? ' · 需管理员权限或本机不存在' : ''}</div>
                        <div class="dc-path mono">${A.esc(it.path || '')}</div>
                        <div class="dc-explain" hidden>${A.esc(it.explain || '')}</div>
                    </div>
                </label>`);
                const more = A.$('[data-more]', el);
                more.addEventListener('click', ev => {
                    ev.preventDefault();
                    ev.stopPropagation();
                    const box = A.$('.dc-explain', el);
                    box.hidden = !box.hidden;
                    more.textContent = box.hidden ? '说明' : '收起';
                });
                return el;
            }

            function renderDismCard(it) {
                const checked = state.selected.has('dism');
                const card = A.h(`<div class="card dc-dism-card" style="margin-bottom:12px">
                    <div class="dc-gtitle"><span class="badge warn">系统动作</span>系统组件清理（DISM）<span class="cnt">独立动作 · 耗时较长</span></div>
                    <label class="dc-item lv-warn" style="margin-top:8px;cursor:pointer" data-id="dism">
                        <input type="checkbox" ${checked ? 'checked' : ''}>
                        <div class="dc-main">
                            <div class="dc-line1">
                                <span class="dc-name">${A.esc(it.name)}</span>
                                <span class="badge warn">谨慎</span>
                                <button type="button" class="dc-more" data-more>说明</button>
                            </div>
                            <div class="dc-path mono">${A.esc(it.path || '')}</div>
                            <div class="dc-explain" hidden>${A.esc(it.explain || '')}</div>
                        </div>
                    </label>
                </div>`);
                const label = A.$('label.dc-item', card);
                const more = A.$('[data-more]', card);
                more.addEventListener('click', ev => {
                    ev.preventDefault();
                    ev.stopPropagation();
                    const box = A.$('.dc-explain', card);
                    box.hidden = !box.hidden;
                    more.textContent = box.hidden ? '说明' : '收起';
                });
                label.addEventListener('change', () => {
                    if (label.querySelector('input').checked) state.selected.add('dism');
                    else state.selected.delete('dism');
                    syncDismQuick();
                    updateSummary();
                });
                return card;
            }

            function bindChecks() {
                A.$$('.dc-item[data-id]', groupsHost).forEach(row => {
                    if (row.dataset.id === 'dism') return;
                    const cb = row.querySelector('input[type=checkbox]');
                    if (!cb || cb.disabled) return;
                    cb.addEventListener('change', async () => {
                        const id = row.dataset.id;
                        const it = itemById(id);
                        if (cb.checked && it && it.level === 'danger') {
                            const yes = await A.confirm('确认选择高风险项',
                                '<b style="color:var(--err-text)">' + A.esc(it.name) + '</b><br><br>' +
                                A.esc(it.explain || '') + '<br><br>该操作可能影响系统还原或回退能力，确认要加入清理清单吗？',
                                { danger: true, okText: '仍然选择' });
                            if (!yes) {
                                cb.checked = false;
                                state.selected.delete(id);
                                updateSummary();
                                return;
                            }
                        }
                        if (cb.checked) state.selected.add(id);
                        else state.selected.delete(id);
                        updateSummary();
                    });
                });
            }

            function syncDismQuick() {
                $dismQuick.checked = state.selected.has('dism');
            }

            /* ── 等级选择 ── */
            function selectByLevel(mode) {
                const keepDism = state.selected.has('dism'); // DISM 是独立动作，等级选择不影响它
                state.selected.clear();
                const include = it => {
                    if (it.kind === 'dism' || it.available === false) return false;
                    if (mode === 'safe') return it.level === 'safe';
                    if (mode === 'safe-warn') return it.level === 'safe' || it.level === 'warn';
                    return true;
                };
                state.items.forEach(it => { if (include(it)) state.selected.add(it.id); });
                if (keepDism) state.selected.add('dism');
                syncDismQuick();
                renderGroups();
            }

            async function selectAll() {
                const danger = state.items.filter(it => it.level === 'danger' && it.available !== false);
                if (danger.length) {
                    const yes = await A.confirm('全部选择包含高风险项',
                        '将同时选择以下高风险项目：<br>' + danger.map(d => '· ' + A.esc(d.name)).join('<br>') +
                        '<br><br>这些操作可能删除旧系统、还原点或休眠文件，且不可恢复。确认全部选择吗？',
                        { danger: true, okText: '全部选择' });
                    if (!yes) {
                        selectByLevel('safe-warn');
                        return;
                    }
                }
                state.items.forEach(it => {
                    if (it.kind !== 'dism' && it.available !== false) state.selected.add(it.id);
                });
                renderGroups();
            }

            function clearAll() {
                state.selected.clear();
                renderGroups();
            }

            A.$$('#dcLevel button', toolCard).forEach(btn => {
                btn.addEventListener('click', () => {
                    A.$$('#dcLevel button', toolCard).forEach(b => b.classList.remove('active'));
                    btn.classList.add('active');
                    selectByLevel(btn.dataset.level);
                });
            });
            $all.addEventListener('click', selectAll);
            $clear.addEventListener('click', clearAll);
            $dismQuick.addEventListener('change', () => {
                if ($dismQuick.checked) state.selected.add('dism');
                else state.selected.delete('dism');
                const dismRow = A.$('label.dc-item[data-id="dism"] input', groupsHost);
                if (dismRow) dismRow.checked = $dismQuick.checked;
                updateSummary();
            });

            /* ── 汇总 ── */
            function updateSummary() {
                const ids = Array.from(state.selected);
                const normal = ids.filter(id => id !== 'dism');
                let total = 0;
                normal.forEach(id => { const it = itemById(id); if (it) total += (it.size || 0); });
                const hasDism = state.selected.has('dism');
                if (!ids.length) {
                    $summary.innerHTML = '未选择清理项';
                    $start.disabled = true;
                    return;
                }
                const dangerN = normal.filter(id => { const it = itemById(id); return it && it.level === 'danger'; }).length;
                $summary.innerHTML = '已选 <b>' + ids.length + '</b> 项' +
                    (normal.length ? '，扫描约 <b>' + fmtSize(total) + '</b>' : '') +
                    (dangerN ? ' <span class="badge err">含 ' + dangerN + ' 个高风险项</span>' : '') +
                    (hasDism ? ' <span class="badge warn">DISM 大小执行时分析</span>' : '');
                $start.disabled = state.running;
            }

            /* ── 扫描 ── */
            async function scan() {
                if (state.scanning) return;
                state.scanning = true;
                $scan.disabled = true;
                $scan.querySelector('span').textContent = '扫描中…';
                groupsHost.innerHTML = '<div class="card"><div class="empty"><span class="spinner"></span> 正在统计各目录大小，大目录可能需要数秒…</div></div>';
                try {
                    const data = await A.api('/api/diskclean/scan');
                    state.items = data.items || [];
                    state.disks = data.disks || [];
                    state.admin = !!data.admin;
                    // 默认勾选：可用的安全项（不含 DISM）
                    state.selected.clear();
                    state.items.forEach(it => {
                        if (it.level === 'safe' && it.kind !== 'dism' && it.available !== false) state.selected.add(it.id);
                    });
                    renderDisks();
                    adminNotice();
                    renderGroups();
                    A.toast('扫描完成：' + state.items.length + ' 项', 'ok');
                } catch (e) {
                    groupsHost.innerHTML = '<div class="card"><div class="empty">扫描失败：' + A.esc(e.message) + '</div></div>';
                    A.toast(e.message, 'err');
                } finally {
                    state.scanning = false;
                    $scan.disabled = false;
                    $scan.querySelector('span').textContent = '重新扫描';
                }
            }
            $scan.addEventListener('click', scan);

            /* ── 清理执行 ── */
            $start.addEventListener('click', async () => {
                const ids = Array.from(state.selected);
                if (!ids.length) { A.toast('请先勾选清理项', 'err'); return; }
                const normal = ids.filter(id => id !== 'dism');
                let total = 0;
                normal.forEach(id => { const it = itemById(id); if (it) total += (it.size || 0); });
                const rows = ids.map(id => {
                    const it = itemById(id);
                    const lv = it ? it.level : 'warn';
                    const color = lv === 'danger' ? 'var(--err-text)' : lv === 'warn' ? 'var(--warn-text)' : 'var(--ok-text)';
                    return '<div style="color:' + color + '">· ' + A.esc(it ? it.name : id) +
                        (it && it.size > 0 ? '（约 ' + fmtSize(it.size) + '）' : '') + '</div>';
                }).join('');
                const yes = await A.confirm('确认开始清理',
                    '本次将清理以下 <b>' + ids.length + '</b> 项' +
                    (normal.length ? '，扫描合计约 <b>' + fmtSize(total) + '</b>' : '') + '：<br><br>' + rows +
                    '<br><br>被占用或无权限的文件会自动跳过并记录；此操作不可撤销。' +
                    (ids.includes('update-cache') ? '<br>更新缓存清理期间会临时停止并重启 Windows Update 服务。' : '') +
                    (ids.includes('dism') ? '<br><b style="color:var(--warn-text)">DISM 组件清理可能耗时十几分钟以上。</b>' : ''),
                    { danger: ids.some(id => { const it = itemById(id); return it && it.level === 'danger'; }), okText: '开始清理' });
                if (!yes) return;

                state.running = true;
                $start.disabled = true;
                $cancel.disabled = false;
                $logCard.hidden = false;
                $log.innerHTML = '';
                $bar.style.width = '0%';
                $logState.textContent = '创建任务…';
                logCard.scrollIntoView({ behavior: 'smooth', block: 'nearest' });

                try {
                    const t = await A.api('/api/diskclean/clean', {
                        items: ids,
                        runDism: ids.includes('dism'),
                        recycleBin: ids.includes('recycle'),
                        stopServices: true
                    });
                    A.toast('清理任务已开始：' + t.title);
                    if (watcher) watcher.stop();
                    watcher = A.watchTask(t.id, {
                        onState(st) {
                            $logState.textContent = (st.stage || st.state) + ' · ' + (st.progress || 0) + '%';
                            $bar.style.width = (st.progress || 0) + '%';
                        },
                        onLogs(logs) {
                            $log.innerHTML = logs.map(l =>
                                '<span class="ln ' + A.esc(l.level || 'info') + '"><span class="t">' + A.esc(l.t || '') + '</span><span class="tx">' + A.esc(l.text || '') + '</span></span>'
                            ).join('');
                            $log.scrollTop = $log.scrollHeight;
                        },
                        onDone(st) {
                            state.running = false;
                            $start.disabled = false;
                            $cancel.disabled = true;
                            if (st.state === 'error') {
                                $logState.textContent = '失败';
                                A.toast('清理失败：' + (st.stage || '详见日志'), 'err');
                                return;
                            }
                            $bar.style.width = '100%';
                            $logState.textContent = st.result && st.result.cancelled ? '已取消' : '已完成';
                            showResult(st.result || {});
                            scan();
                        },
                        onError(e) { $logState.textContent = '状态读取失败：' + e.message; }
                    });
                } catch (e) {
                    state.running = false;
                    $start.disabled = false;
                    $cancel.disabled = true;
                    $logState.textContent = '创建任务失败';
                    A.toast(e.message, 'err');
                }
            });

            $cancel.addEventListener('click', async () => {
                const yes = await A.confirm('取消清理任务', '将在当前项目处理结束后停止后续清理，已删除的文件无法恢复。确认取消？');
                if (!yes) return;
                try {
                    await A.api('/api/diskclean/cancel', {});
                    A.toast('已请求取消', 'info');
                } catch (e) { A.toast(e.message, 'err'); }
            });

            function showResult(r) {
                const details = (r.details || []).map(d => {
                    const it = itemById(d.id);
                    return '<div style="margin:3px 0"><span class="badge ' + (d.ok ? 'ok' : 'err') + '">' +
                        (d.ok ? '成功' : '异常') + '</span> ' + A.esc(it ? it.name : d.id) +
                        ' — ' + A.esc(d.message || '') + '</div>';
                }).join('');
                A.modal({
                    title: '清理完成',
                    sub: '实际释放空间以磁盘可用空间差值计算',
                    icon: 'check',
                    width: 600,
                    body: `<div style="font-size:12.8px;line-height:1.9">
                        <div style="display:flex;gap:18px;flex-wrap:wrap;margin-bottom:8px">
                            <div><div class="hint">释放空间</div><b style="font-size:20px;color:var(--ok-text)">${fmtSize(r.freedBytes)}</b></div>
                            <div><div class="hint">删除文件</div><b style="font-size:20px">${(r.deletedFiles || 0).toLocaleString()}</b></div>
                            <div><div class="hint">跳过(占用/权限)</div><b style="font-size:20px;color:var(--warn-text)">${(r.skipped || 0).toLocaleString()}</b></div>
                            <div><div class="hint">失败</div><b style="font-size:20px;color:${r.failed ? 'var(--err-text)' : 'var(--text)'}">${r.failed || 0}</b></div>
                        </div>
                        ${r.cancelled ? '<div class="notice warn" style="margin:8px 0">任务已按请求取消，部分项目未处理。</div>' : ''}
                        <div style="max-height:240px;overflow:auto;margin-top:6px">${details}</div>
                    </div>`,
                    buttons: [
                        { text: '关闭', kind: 'primary', onClick: c => c() }
                    ]
                });
            }

            /* ── cleanmgr ── */
            async function openCleanmgr() {
                try {
                    await A.api('/api/diskclean/cleanmgr', {});
                    A.toast('已打开系统磁盘清理（cleanmgr）');
                } catch (e) { A.toast(e.message, 'err'); }
            }

            // 初始渲染空态
            renderDisks();
            renderGroups();
        }
    });
})();
