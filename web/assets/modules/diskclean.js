/* ═══════════════════════════════════════════════════════════
   磁盘清理 DiskClean（v11.1）
   清理组 → 明细叶子（按软件 / 文件类型：缓存·临时·日志·转储…）
   三级联动勾选 · 等级选择 · 后台清理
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
.dc-gtitle{font-size:12.5px;font-weight:700;color:var(--text);margin:2px 0 8px;display:flex;align-items:center;gap:8px}
.dc-gtitle .cnt{font-size:11px;font-weight:400;color:var(--sub)}
.dc-group{border:1px solid var(--line);border-left-width:3px;border-radius:9px;background:var(--card);margin-bottom:9px;overflow:hidden}
.dc-group.lv-safe{border-left-color:var(--ok)}
.dc-group.lv-warn{border-left-color:var(--warn)}
.dc-group.lv-danger{border-left-color:var(--err)}
.dc-group.off{opacity:.6}
.dc-ghead{display:flex;align-items:flex-start;gap:10px;padding:11px 13px;cursor:pointer;user-select:none}
.dc-ghead:hover{background:var(--hover-bg)}
.dc-ghead input{margin-top:2px;width:15px;height:15px;flex:0 0 auto;accent-color:var(--primary-d)}
.dc-chev{flex:0 0 auto;color:var(--sub);font-size:11px;margin-top:4px;transition:transform .15s}
.dc-group.open .dc-chev{transform:rotate(90deg)}
.dc-gmain{flex:1;min-width:0}
.dc-line1{display:flex;align-items:center;gap:8px;flex-wrap:wrap}
.dc-name{font-size:12.8px;font-weight:700;color:var(--text)}
.dc-size{font-size:12px;font-weight:700;color:var(--primary-d);margin-left:auto}
.dc-meta{font-size:11px;color:var(--sub);margin-top:3px}
.dc-gpath{font-size:10.5px;color:var(--sub);margin-top:4px;word-break:break-all;line-height:1.5}
.dc-explain{margin-top:7px;padding:8px 10px;border-radius:7px;background:var(--soft-bg);border:1px solid var(--line-soft);font-size:11.8px;line-height:1.85;color:var(--ink-2)}
.dc-leaves{border-top:1px dashed var(--line);background:var(--soft-bg)}
.dc-leaf{display:grid;grid-template-columns:26px 1fr auto;gap:10px;align-items:start;padding:9px 14px 9px 20px;border-bottom:1px solid var(--line-soft)}
.dc-leaf:last-child{border-bottom:0}
.dc-leaf:hover{background:var(--hover-bg)}
.dc-leaf input{margin-top:2px;width:14px;height:14px;accent-color:var(--primary-d)}
.dc-lmain{min-width:0}
.dc-l1{display:flex;align-items:center;gap:6px;flex-wrap:wrap}
.dc-lname{font-size:12.3px;color:var(--text);font-weight:600}
.dc-lpath{font-size:10.5px;color:var(--sub);margin-top:3px;word-break:break-all;line-height:1.5}
.dc-lright{text-align:right;white-space:nowrap;padding-top:1px}
.dc-lsize{font-size:11.5px;font-weight:700;color:var(--primary-d)}
.dc-lfiles{font-size:10.5px;color:var(--sub);margin-top:2px}
.dc-tag{display:inline-block;font-size:10px;line-height:16px;padding:0 6px;border-radius:4px;border:1px solid var(--line);color:var(--ink-2);background:var(--card)}
.dc-tag.sw{color:var(--primary-d);border-color:var(--primary-l)}
.dc-tag.t-cache{color:#1f7a52;border-color:#9fd8c0;background:rgba(31,122,82,.08)}
.dc-tag.t-log{color:#7a5a1f;border-color:#e0c98f;background:rgba(180,140,40,.1)}
.dc-tag.t-dump{color:#a23b2e;border-color:#e3a39a;background:rgba(190,70,50,.08)}
.dc-tag.t-data{color:#8a4a86;border-color:#d6a6d2;background:rgba(150,80,150,.08)}
.dc-tag.t-temp{color:#355f9c;border-color:#a9c4e6;background:rgba(60,110,180,.08)}
.dc-tag.t-update{color:#7a5a1f;border-color:#e0c98f;background:rgba(180,140,40,.1)}
.dc-more{border:0;background:none;color:var(--primary-d);font-size:11px;cursor:pointer;padding:0 2px;white-space:nowrap}
.dc-more:hover{text-decoration:underline}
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
.dc-legend{display:flex;gap:6px;flex-wrap:wrap;margin-top:8px}
@media (max-width:760px){
  .dc-size{margin-left:0;width:100%}
  .dc-runbar{bottom:0;border-radius:0;border-left:0;border-right:0}
  .dc-leaf{grid-template-columns:24px 1fr}
  .dc-lright{grid-column:2;text-align:left}
}
`;
        document.head.appendChild(st);
    }

    const TYPE_CLASS = {
        '缓存文件': 't-cache', '临时文件': 't-temp', '日志文件': 't-log',
        '崩溃转储': 't-dump', '报告文件': 't-dump', '数据文件': 't-data',
        '更新安装包': 't-update', '升级临时文件': 't-update', '旧系统文件': 't-data',
        '系统文件': 't-data', '系统还原': 't-data', '休眠文件': 't-data',
        '系统组件': 't-data', '回收站': 't-data'
    };

    A.register({
        id: 'diskclean',
        name: '磁盘清理',
        en: 'DiskClean · 二级明细：按软件 / 文件类型展开清理',
        icon: 'trash',

        async render(host) {
            const p = A.page(host, {
                title: '磁盘清理',
                sub: '展开清理组查看明细：按软件与文件类型（缓存 / 临时 / 日志 / 转储 / 数据…）逐项勾选；不触碰文档、桌面、下载等个人文件',
                actions: [
                    { text: '系统磁盘清理 cleanmgr', icon: 'external', onClick: openCleanmgr }
                ]
            });

            const state = {
                items: [],
                disks: [],
                admin: false,
                selected: new Set(),   // 叶子 id
                expanded: new Set(),   // 展开的组 id
                scanning: false,
                running: false
            };
            const leafById = new Map();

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
                    <button class="btn sm" id="dcExpand">展开全部</button>
                    <button class="btn sm" id="dcCollapse">收起全部</button>
                </div>
                <div class="dc-legend" id="dcLegend"></div>
                <div class="dc-toolbar" style="margin-top:10px">
                    <label class="check" style="margin:0">
                        <input type="checkbox" id="dcDismQuick">
                        <span>同时执行 <b>DISM 系统组件清理</b>（耗时较长、大小无法预估，可在下方「组件存储」组单独勾选）</span>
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
            const $expand = A.$('#dcExpand', toolCard);
            const $collapse = A.$('#dcCollapse', toolCard);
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

            function fmtSize(n) { return A.fmtBytes(n || 0); }

            function allLeaves() {
                const out = [];
                state.items.forEach(g => (g.children || []).forEach(c => out.push(c)));
                return out;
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

            function renderLegend() {
                const types = ['缓存文件', '临时文件', '日志文件', '崩溃转储', '数据文件', '更新安装包', '回收站'];
                const box = A.$('#dcLegend', toolCard);
                box.innerHTML = types.map(t =>
                    `<span class="dc-tag ${TYPE_CLASS[t] || ''}">${t}</span>`).join('') +
                    '<span style="font-size:11px;color:var(--sub);margin-left:4px">每个明细均标注软件来源与文件分类，可展开查看实际路径。</span>';
            }

            const GROUPS = [
                { level: 'safe', title: '安全项（可直接清理）', cls: 'ok' },
                { level: 'warn', title: '谨慎项（建议了解影响后选择）', cls: 'warn' },
                { level: 'danger', title: '高风险项（默认不勾选，勾选需确认）', cls: 'danger' }
            ];

            /* ── 组卡片 ── */
            function renderGroup(g) {
                const lvText = g.level === 'safe' ? '安全' : g.level === 'warn' ? '谨慎' : '高风险';
                const badgeCls = g.level === 'safe' ? 'ok' : g.level === 'warn' ? 'warn' : 'err';
                const open = state.expanded.has(g.id);
                const leaves = g.children || [];
                const el = A.h(`<div class="dc-group lv-${g.level}${open ? ' open' : ''}" data-gid="${A.esc(g.id)}">
                    <div class="dc-ghead">
                        <span class="dc-chev">▶</span>
                        <input type="checkbox" class="dc-gcb">
                        <div class="dc-gmain">
                            <div class="dc-line1">
                                <span class="dc-name">${A.esc(g.name)}</span>
                                <span class="badge ${badgeCls}">${lvText}</span>
                                ${g.needAdmin ? '<span class="badge line">需管理员</span>' : ''}
                                <button type="button" class="dc-more" data-more>说明</button>
                                <span class="dc-size">${g.size > 0 ? fmtSize(g.size) : '—'}</span>
                            </div>
                            <div class="dc-meta">${leaves.length} 个明细 · ${g.files > 0 ? g.files.toLocaleString() + ' 个文件' : '未统计到文件'}</div>
                            <div class="dc-gpath mono">${A.esc(g.path || '')}</div>
                            <div class="dc-explain" hidden>${A.esc(g.explain || '')}</div>
                        </div>
                    </div>
                    <div class="dc-leaves" ${open ? '' : 'hidden'}>
                        ${leaves.map(c => renderLeafHtml(c)).join('')}
                    </div>
                </div>`);

                const head = A.$('.dc-ghead', el);
                const leavesBox = A.$('.dc-leaves', el);
                const chev = A.$('.dc-chev', el);
                const gcb = A.$('.dc-gcb', el);
                const more = A.$('[data-more]', el);
                const explain = A.$('.dc-explain', el);

                function toggleOpen(force) {
                    const willOpen = typeof force === 'boolean' ? force : !el.classList.contains('open');
                    el.classList.toggle('open', willOpen);
                    leavesBox.hidden = !willOpen;
                    if (willOpen) state.expanded.add(g.id); else state.expanded.delete(g.id);
                }
                head.addEventListener('click', ev => {
                    if (ev.target.tagName === 'INPUT' || ev.target.tagName === 'BUTTON') return;
                    toggleOpen();
                });
                chev.addEventListener('click', ev => { ev.stopPropagation(); toggleOpen(); });
                more.addEventListener('click', ev => {
                    ev.preventDefault(); ev.stopPropagation();
                    explain.hidden = !explain.hidden;
                    more.textContent = explain.hidden ? '说明' : '收起';
                });

                // 组复选框：勾选全部可用叶子
                gcb.addEventListener('click', async ev => {
                    ev.preventDefault();
                    const want = !gcb.checked;
                    const dangerLeaves = leaves.filter(c => c.level === 'danger' && c.available !== false);
                    if (want && dangerLeaves.length) {
                        const yes = await A.confirm('确认选择高风险明细',
                            '<b style="color:var(--err-text)">' + A.esc(g.name) + '</b> 中包含 ' + dangerLeaves.length +
                            ' 个高风险项：<br>' + dangerLeaves.map(d => '· ' + A.esc(d.name)).join('<br>') +
                            '<br><br>这些操作可能删除旧系统、还原点或休眠文件，且不可恢复。确认全部选择吗？',
                            { danger: true, okText: '仍然选择' });
                        if (!yes) { syncGroupCb(el, g); return; }
                    }
                    leaves.forEach(c => {
                        if (c.available === false) return;
                        if (want) state.selected.add(c.id); else state.selected.delete(c.id);
                    });
                    syncLeafInputs(el, g);
                    syncGroupCb(el, g);
                    updateSummary();
                });

                // 叶子勾选
                A.$$('.dc-leaf input[type=checkbox]', el).forEach(cb => {
                    cb.addEventListener('change', async () => {
                        const id = cb.dataset.lid;
                        const c = leafById.get(id);
                        if (cb.checked && c && c.level === 'danger') {
                            const yes = await A.confirm('确认选择高风险项',
                                '<b style="color:var(--err-text)">' + A.esc(c.name) + '</b><br><br>' +
                                A.esc(c.note || '') + '<br><br>该操作可能影响系统还原或回退能力，确认要加入清理清单吗？',
                                { danger: true, okText: '仍然选择' });
                            if (!yes) {
                                cb.checked = false;
                                state.selected.delete(id);
                                syncGroupCb(el, g);
                                updateSummary();
                                return;
                            }
                        }
                        if (cb.checked) state.selected.add(id); else state.selected.delete(id);
                        syncGroupCb(el, g);
                        updateSummary();
                    });
                });

                syncGroupCb(el, g);
                return el;
            }

            function renderLeafHtml(c) {
                const checked = state.selected.has(c.id);
                const disabled = c.available === false;
                const tc = TYPE_CLASS[c.ftype] || '';
                return `<label class="dc-leaf${disabled ? ' off' : ''}">
                    <input type="checkbox" data-lid="${A.esc(c.id)}" ${checked ? 'checked' : ''} ${disabled ? 'disabled' : ''}>
                    <div class="dc-lmain">
                        <div class="dc-l1">
                            <span class="dc-tag sw">${A.esc(c.software || '系统')}</span>
                            <span class="dc-tag ${tc}">${A.esc(c.ftype || '其他')}</span>
                            <span class="dc-lname">${A.esc(c.name)}</span>
                            ${c.needAdmin ? '<span class="badge line">需管理员</span>' : ''}
                            ${disabled ? '<span class="badge err">当前不可用</span>' : ''}
                        </div>
                        <div class="dc-lpath mono">${A.esc(c.path || '')}</div>
                    </div>
                    <div class="dc-lright">
                        <div class="dc-lsize">${c.size > 0 ? fmtSize(c.size) : '—'}</div>
                        <div class="dc-lfiles">${c.files > 0 ? c.files.toLocaleString() + ' 个文件' : (disabled ? '不存在/无权限' : '未统计到')}</div>
                    </div>
                </label>`;
            }

            function syncLeafInputs(groupEl, g) {
                A.$$('.dc-leaf input[type=checkbox]', groupEl).forEach(cb => {
                    cb.checked = state.selected.has(cb.dataset.lid);
                });
            }

            function syncGroupCb(groupEl, g) {
                const gcb = A.$('.dc-gcb', groupEl);
                if (!gcb) return;
                const avail = (g.children || []).filter(c => c.available !== false);
                const on = avail.filter(c => state.selected.has(c.id)).length;
                gcb.checked = on === avail.length && avail.length > 0;
                gcb.indeterminate = on > 0 && on < avail.length;
            }

            function renderGroups() {
                groupsHost.innerHTML = '';
                leafById.clear();
                allLeaves().forEach(c => leafById.set(c.id, c));
                if (!state.items.length) {
                    groupsHost.innerHTML = '<div class="card"><div class="empty">点击「扫描垃圾」获取可清理项</div></div>';
                    return;
                }
                GROUPS.forEach(gr => {
                    const rows = state.items.filter(it => it.level === gr.level);
                    if (!rows.length) return;
                    const card = A.h(`<div class="card" style="margin-bottom:12px">
                        <div class="dc-gtitle"><span class="badge ${gr.cls}">${gr.level === 'safe' ? '安全' : gr.level === 'warn' ? '谨慎' : '高风险'}</span>${gr.title}<span class="cnt">${rows.length} 个清理组</span></div>
                    </div>`);
                    rows.forEach(g => card.appendChild(renderGroup(g)));
                    groupsHost.appendChild(card);
                });
                updateSummary();
                syncDismQuick();
            }

            function selectByLevel(mode) {
                state.selected.clear();
                allLeaves().forEach(c => {
                    if (c.available === false) return;
                    if (mode === 'safe') { if (c.level === 'safe') state.selected.add(c.id); }
                    else if (mode === 'safe-warn') { if (c.level === 'safe' || c.level === 'warn') state.selected.add(c.id); }
                    else { state.selected.add(c.id); }
                });
                renderGroups();
            }

            async function selectAll() {
                const danger = allLeaves().filter(c => c.level === 'danger' && c.available !== false);
                if (danger.length) {
                    const yes = await A.confirm('全部选择包含高风险项',
                        '将同时选择以下高风险明细（涉及 ' + danger.length + ' 项）：<br>' +
                        danger.slice(0, 12).map(d => '· [' + A.esc(d.software) + '] ' + A.esc(d.name)).join('<br>') +
                        (danger.length > 12 ? '<br>…等 ' + danger.length + ' 项' : '') +
                        '<br><br>这些操作可能删除旧系统、还原点或休眠文件，且不可恢复。确认全部选择吗？',
                        { danger: true, okText: '全部选择' });
                    if (!yes) { selectByLevel('safe-warn'); return; }
                }
                allLeaves().forEach(c => { if (c.available !== false) state.selected.add(c.id); });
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
            $expand.addEventListener('click', () => {
                state.items.forEach(g => state.expanded.add(g.id));
                renderGroups();
            });
            $collapse.addEventListener('click', () => {
                state.expanded.clear();
                renderGroups();
            });
            $dismQuick.addEventListener('change', () => {
                if ($dismQuick.checked) state.selected.add('dism');
                else state.selected.delete('dism');
                renderGroups();
            });

            function syncDismQuick() {
                $dismQuick.checked = state.selected.has('dism');
            }

            function updateSummary() {
                const ids = Array.from(state.selected);
                let total = 0;
                ids.forEach(id => { const c = leafById.get(id); if (c) total += (c.size || 0); });
                if (!ids.length) {
                    $summary.innerHTML = '未选择清理项';
                    $start.disabled = true;
                    return;
                }
                const dangerN = ids.filter(id => { const c = leafById.get(id); return c && c.level === 'danger'; }).length;
                const dism = ids.includes('dism');
                $summary.innerHTML = '已选 <b>' + ids.length + '</b> 个明细项，扫描约 <b>' + fmtSize(total) + '</b>' +
                    (dangerN ? ' <span class="badge err">含 ' + dangerN + ' 个高风险项</span>' : '') +
                    (dism ? ' <span class="badge warn">DISM 大小执行时分析</span>' : '');
                $start.disabled = state.running;
            }

            /* ── 扫描 ── */
            async function scan() {
                if (state.scanning) return;
                state.scanning = true;
                $scan.disabled = true;
                $scan.querySelector('span').textContent = '扫描中…';
                groupsHost.innerHTML = '<div class="card"><div class="empty"><span class="spinner"></span> 正在统计各目录大小（含软件缓存目录发现），大目录可能需要数秒…</div></div>';
                try {
                    const data = await A.api('/api/diskclean/scan');
                    state.items = data.items || [];
                    state.disks = data.disks || [];
                    state.admin = !!data.admin;
                    state.selected.clear();
                    state.expanded.clear();
                    allLeaves().forEach(c => {
                        if (c.level === 'safe' && c.available !== false) state.selected.add(c.id);
                    });
                    // 默认展开前两个安全组，其余收起，避免首屏过长
                    state.items.filter(g => g.level === 'safe').slice(0, 2).forEach(g => state.expanded.add(g.id));
                    renderDisks();
                    adminNotice();
                    renderLegend();
                    renderGroups();
                    const leafCount = allLeaves().length;
                    A.toast('扫描完成：' + state.items.length + ' 组 / ' + leafCount + ' 个明细', 'ok');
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
                if (!ids.length) { A.toast('请先勾选清理明细项', 'err'); return; }
                let total = 0;
                ids.forEach(id => { const c = leafById.get(id); if (c) total += (c.size || 0); });
                const groupsTouched = new Set();
                const rows = ids.map(id => {
                    const c = leafById.get(id);
                    if (c) groupsTouched.add(c.software || '');
                    const lv = c ? c.level : 'warn';
                    const color = lv === 'danger' ? 'var(--err-text)' : lv === 'warn' ? 'var(--warn-text)' : 'var(--ok-text)';
                    return '<div style="color:' + color + '">· ' + A.esc(c ? (c.software + ' · ' + c.name) : id) +
                        (c && c.size > 0 ? '（约 ' + fmtSize(c.size) + '）' : '') + '</div>';
                }).join('');
                const yes = await A.confirm('确认开始清理',
                    '本次将清理 <b>' + ids.length + '</b> 个明细项' +
                    '，扫描合计约 <b>' + fmtSize(total) + '</b>：<br><br><div style="max-height:220px;overflow:auto">' + rows + '</div>' +
                    '<br><br>被占用或无权限的文件会自动跳过并记录；此操作不可撤销。' +
                    (ids.includes('update-cache') ? '<br>更新缓存清理期间会临时停止并重启 Windows Update 服务。' : '') +
                    (ids.includes('dism') ? '<br><b style="color:var(--warn-text)">DISM 组件清理可能耗时十几分钟以上。</b>' : ''),
                    { danger: ids.some(id => { const c = leafById.get(id); return c && c.level === 'danger'; }), okText: '开始清理' });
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
                const yes = await A.confirm('取消清理任务', '将在当前明细处理结束后停止后续清理，已删除的文件无法恢复。确认取消？');
                if (!yes) return;
                try {
                    await A.api('/api/diskclean/cancel', {});
                    A.toast('已请求取消', 'info');
                } catch (e) { A.toast(e.message, 'err'); }
            });

            function showResult(r) {
                const details = (r.details || []).map(d => {
                    const c = leafById.get(d.id);
                    return '<div style="margin:3px 0"><span class="badge ' + (d.ok ? 'ok' : 'err') + '">' +
                        (d.ok ? '成功' : '异常') + '</span> ' + A.esc(c ? (c.software + ' · ' + c.name) : d.id) +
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
                    buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                });
            }

            async function openCleanmgr() {
                try {
                    await A.api('/api/diskclean/cleanmgr', {});
                    A.toast('已打开系统磁盘清理（cleanmgr）');
                } catch (e) { A.toast(e.message, 'err'); }
            }

            renderDisks();
            renderLegend();
            renderGroups();
        }
    });
})();
