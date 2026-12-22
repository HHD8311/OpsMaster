/* 共享管家 ShareKeeper */
(function () {
    const A = App;

    A.register({
        id: 'share',
        name: '共享管家',
        en: 'ShareKeeper · 共享 / 用户 / 驱动器 / 环境体检',
        icon: 'share',
        async render(host) {
            const p = A.page(host, {
                title: '共享管家',
                sub: 'ShareKeeper · Windows 共享、本地用户、映射驱动器与环境体检',
                actions: [
                    { text: '刷新', icon: 'refresh', onClick: () => reloadAll() },
                    { text: '新建共享', icon: 'plus', kind: 'primary', onClick: () => newShare() },
                    { text: '管理驱动器', icon: 'drive', onClick: () => openDriveManager() },
                    { text: '环境体检', icon: 'shield', onClick: () => openHealth() }
                ]
            });

            const kpiHost = A.h('<div></div>');
            p.body.appendChild(kpiHost);

            const tabHost = A.h('<div></div>');
            p.body.appendChild(tabHost);

            const content = A.h('<div style="display:flex;flex-direction:column;gap:10px;flex:1;min-height:0"></div>');
            p.body.appendChild(content);

            let tab = 'list';
            let shares = { items: [], total: 0, inUse: 0, folderCount: 0, printerCount: 0, sessions: 0 };
            let filterText = '';
            let onlyDisabled = false;
            let onlyInUse = false;
            let shareTable = null;

            A.tabs(tabHost, [
                { key: 'list', label: '共享列表' },
                { key: 'sessions', label: '会话' },
                { key: 'files', label: '打开文件' },
                { key: 'users', label: '本地用户' },
                { key: 'printers', label: '共享打印机' }
            ], tab, key => { tab = key; drawTab(); });

            async function loadShares() {
                try {
                    shares = await A.api('/api/share/list');
                    drawKpis();
                    if (tab === 'list') applyShareFilter();
                } catch (e) {
                    A.toast(e.message, 'err');
                }
            }

            function drawKpis() {
                kpiHost.innerHTML = '';
                A.kpis(kpiHost, [
                    {
                        label: '共享总数', value: shares.total, sub: '不含系统默认共享', tone: 'accent',
                        onClick: () => { filterText = ''; onlyDisabled = false; onlyInUse = false; drawToolbar(); applyShareFilter(); }
                    },
                    {
                        label: '正在使用', value: shares.inUse, sub: '有活动连接的共享',
                        onClick: () => { filterText = ''; onlyDisabled = false; onlyInUse = true; drawToolbar(); applyShareFilter(); }
                    },
                    {
                        label: '磁盘共享', value: shares.folderCount, sub: '文件夹共享',
                        onClick: () => { filterText = ''; onlyDisabled = false; onlyInUse = false; drawToolbar(); applyShareFilter(); }
                    },
                    {
                        label: '打印机共享', value: shares.printerCount, sub: '点击查看共享打印机',
                        onClick: () => { tab = 'printers'; A.$$('.tab', tabHost).forEach((x, i) => x.classList.toggle('active', i === 4)); drawTab(); }
                    },
                    {
                        label: '活动会话', value: shares.sessions, sub: '客户端连接数',
                        onClick: () => { tab = 'sessions'; A.$$('.tab', tabHost).forEach((x, i) => x.classList.toggle('active', i === 1)); drawTab(); }
                    },
                    { label: '停用共享', value: shares.disabledCount || 0, sub: '配置已保留，可恢复', onClick: () => { onlyDisabled = true; onlyInUse = false; drawToolbar(); applyShareFilter(); } }
                ]);
            }

            async function reloadAll() {
                await loadShares();
                if (tab !== 'list') drawTab();
                A.toast('共享信息已刷新', 'ok');
            }

            function drawTab() {
                content.innerHTML = '';
                if (tab === 'list') drawShareList();
                else if (tab === 'sessions') drawSessions();
                else if (tab === 'files') drawFiles();
                else if (tab === 'users') drawUsers();
                else if (tab === 'printers') drawPrinters();
            }

            /* ── 共享列表 ───────────────────────────── */
            let toolbarEl = null;
            function drawShareList() {
                content.innerHTML = '';
                toolbarEl = A.h('<div class="toolbar"></div>');
                content.appendChild(toolbarEl);
                drawToolbar();
                const gridHost = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
                content.appendChild(gridHost);
                shareTable = A.table(gridHost, {
                    id: 'share.list',
                    flex: true,
                    rowKey: 'name',
                    empty: '暂无共享。点击右上角「新建共享」创建。',
                    columns: [
                        { key: 'name', label: '共享名', width: 150, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'path', label: '本地路径', width: 280, render: r => `<span class="mono">${A.esc(r.path || '—')}</span>` },
                        { key: 'type', label: '类型', width: 84, render: r => `<span class="badge line">${A.esc(r.type)}</span>` },
                        { key: 'connections', label: '连接数', width: 70, align: 'right' },
                        { key: 'maxUsers', label: '连接上限', width: 78, align: 'right', render: r => r.maxUsers > 0 ? r.maxUsers : '不限' },
                        { key: 'description', label: '说明', width: 190, render: r => A.esc(r.description || '') },
                        {
                            key: 'state', label: '状态', width: 88, sortable: false, render: r => r.disabled
                                ? '<span class="badge warn">已停用</span>'
                                : (r.special ? '<span class="badge line">系统默认</span>' : '<span class="badge ok">共享中</span>')
                        }
                    ],
                    onDblClick: row => shareDetail(row)
                });
                applyShareFilter();
            }

            function drawToolbar() {
                if (!toolbarEl) return;
                toolbarEl.innerHTML = '';
                const input = A.h('<input class="input" style="width:220px" placeholder="筛选共享名或路径…">');
                input.value = filterText;
                input.addEventListener('input', () => { filterText = input.value.trim(); applyShareFilter(); });
                toolbarEl.appendChild(input);

                const lbl = A.h(`<label class="check"><input type="checkbox" ${onlyDisabled ? 'checked' : ''}> 只看已停用</label>`);
                A.$('input', lbl).addEventListener('change', e => { onlyDisabled = e.target.checked; onlyInUse = false; applyShareFilter(); });
                toolbarEl.appendChild(lbl);

                toolbarEl.appendChild(A.h('<div class="grow"></div>'));
                const b1 = A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`);
                b1.addEventListener('click', loadShares);
                toolbarEl.appendChild(b1);
                const b2 = A.h(`<button class="btn sm primary">${A.icon('plus', 13)}新建共享</button>`);
                b2.addEventListener('click', newShare);
                toolbarEl.appendChild(b2);
                const b3 = A.h(`<button class="btn sm">${A.icon('settings', 13)}操作选中共享</button>`);
                b3.addEventListener('click', () => {
                    const row = shareTable && shareTable.getSelected();
                    if (!row) { A.toast('请先单击选中一行', 'err'); return; }
                    shareDetail(row);
                });
                toolbarEl.appendChild(b3);
                const b4 = A.h(`<button class="btn sm danger">${A.icon('trash', 13)}批量删除</button>`);
                b4.addEventListener('click', batchDelete);
                toolbarEl.appendChild(b4);
            }

            /* 批量删除：勾选多条共享一次停止 */
            function batchDelete() {
                const items = (shares.items || []).filter(r => !r.special);
                if (!items.length) { A.toast('没有可批量删除的共享（系统默认共享除外）', 'err'); return; }
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:6px;max-height:380px;overflow:auto"></div>`);
                body.appendChild(A.h(`<div class="hint">勾选要停止的共享；只删除共享入口，不删除本地文件。正在被访问的共享删除后对方会立即断开。</div>`));
                items.forEach(r => {
                    const row = A.h(`<label class="check" style="display:flex;gap:8px;align-items:center;padding:6px 2px;border-bottom:1px solid var(--line)">
                        <input type="checkbox" data-name="${A.esc(r.name)}" ${r.connections > 0 ? '' : 'checked'}>
                        <span style="flex:1;min-width:0">
                            <b>${A.esc(r.name)}</b>
                            <span class="hint mono" style="margin-left:8px">${A.esc(r.path || '')}</span>
                        </span>
                        ${r.connections > 0 ? `<span class="badge warn">使用中 ${r.connections}</span>` : ''}
                    </label>`);
                    body.appendChild(row);
                });
                A.modal({
                    title: '批量删除共享', sub: '一次停止多个共享，删除前会列出影响', icon: 'trash', width: 720,
                    body: body,
                    buttons: [
                        { text: '取消', onClick: c => c() },
                        {
                            text: '删除选中', kind: 'danger', onClick: async (close, btn, dlg) => {
                                const names = A.$$('input[type=checkbox]', dlg).filter(x => x.checked).map(x => x.dataset.name);
                                if (!names.length) { A.toast('请至少勾选一个共享', 'err'); return; }
                                const ok = await A.confirm('批量删除共享',
                                    `将停止 <b>${names.length}</b> 个共享：<br>${names.map(n => A.esc(n)).join('、')}<br><br>只删除共享入口，本地文件保留。`,
                                    { okText: '删除', danger: true });
                                if (!ok) return;
                                try {
                                    const r = await A.api('/api/share/delete-batch', { names });
                                    A.toast('已停止 ' + r.count + ' 个共享' +
                                        (r.failed && r.failed.length ? '，' + r.failed.length + ' 个失败' : ''), 'ok');
                                    close();
                                    loadShares();
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        }
                    ]
                });
            }

            function applyShareFilter() {
                if (!shareTable) return;
                let rows = shares.items || [];
                if (onlyDisabled) rows = rows.filter(r => r.disabled);
                if (onlyInUse) rows = rows.filter(r => r.connections > 0);
                if (filterText) {
                    const q = filterText.toLowerCase();
                    rows = rows.filter(r => (r.name + ' ' + (r.path || '') + ' ' + (r.description || '')).toLowerCase().includes(q));
                }
                shareTable.setRows(rows);
            }

            function shareDetail(row) {
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:12px">
                    <div class="kv">
                        <div class="k">共享名</div><div class="v"><b>${A.esc(row.name)}</b></div>
                        <div class="k">本地路径</div><div class="v mono">${A.esc(row.path || '（打印机共享）')}</div>
                        <div class="k">类型</div><div class="v">${A.esc(row.type)}${row.special ? ' · 系统默认共享' : ''}</div>
                        <div class="k">活动连接</div><div class="v">${row.connections} 个</div>
                        <div class="k">连接上限</div><div class="v">${row.maxUsers > 0 ? row.maxUsers : '不限'}</div>
                        <div class="k">说明</div><div class="v">${A.esc(row.description || '—')}</div>
                    </div>
                    ${row.special ? '<div class="notice">系统默认共享（ADMIN$ / C$ / IPC$ 等）删除后重启可能自动重建，请谨慎操作。</div>' : ''}
                    <div class="hint">删除共享只移除共享入口，<b>不会删除本地文件</b>；停用会保留配置，可随时恢复。</div>
                </div>`);
                A.modal({
                    title: row.disabled ? '共享详情（已停用）' : '共享详情',
                    sub: '双击任意行也可打开此窗口',
                    icon: 'share',
                    width: 600,
                    body: body,
                    buttons: [
                        { text: '复制路径', kind: '', onClick: () => A.copyText(row.path ? '\\\\' + (A.state.env ? A.state.env.host : '') + '\\' + row.name : row.name) },
                        row.disabled
                            ? {
                                text: '恢复共享', kind: 'primary', onClick: async (close) => {
                                    await A.api('/api/share/resume', { name: row.name });
                                    A.toast('共享已恢复：' + row.name, 'ok');
                                    close();
                                    loadShares();
                                }
                            }
                            : {
                                text: '停用共享', kind: '', onClick: async (close) => {
                                    const ok = await A.confirm('停用共享', `将移除共享 <b>${A.esc(row.name)}</b>，并把路径、权限保存到本机，可随时恢复。本地文件不会删除。`, { okText: '停用' });
                                    if (!ok) return;
                                    await A.api('/api/share/stop', { name: row.name });
                                    A.toast('已停用：' + row.name, 'ok');
                                    close();
                                    loadShares();
                                }
                            },
                        {
                            text: '删除共享', kind: 'danger', onClick: async (close) => {
                                const ok = await A.confirm('删除共享', `确定删除共享 <b>${A.esc(row.name)}</b>？仅移除共享入口，本地文件保留。`, { okText: '删除', danger: true });
                                if (!ok) return;
                                await A.api('/api/share/delete', { name: row.name });
                                A.toast('已删除共享：' + row.name, 'ok');
                                close();
                                loadShares();
                            }
                        }
                    ]
                });
            }

            function newShare() {
                const body = A.h(`<div class="form-grid">
                    <label class="field"><span>共享名 *</span><input class="input" id="nsName" placeholder="例如 Scan"></label>
                    <label class="field"><span>最大连接数</span><input class="input" id="nsMax" type="number" value="0" placeholder="0 表示不限"></label>
                    <label class="field full"><span>本地文件夹 *</span>
                        <div style="display:flex;gap:8px">
                            <input class="input" id="nsPath" placeholder="D:\\共享资料" style="flex:1">
                            <button class="btn" id="nsBrowse">${A.icon('folder', 13)}选择</button>
                        </div>
                    </label>
                    <label class="field full"><span>说明</span><input class="input" id="nsDesc" placeholder="可选，客户端看到的备注"></label>
                    <label class="field"><span>授权账号</span><input class="input" id="nsUser" value="Everyone" placeholder="Everyone 或 计算机名\\用户名"></label>
                    <label class="field"><span>共享权限</span>
                        <select class="select" id="nsLevel">
                            <option value="change">更改（读写）</option>
                            <option value="read">读取</option>
                            <option value="full">完全控制</option>
                        </select>
                    </label>
                    <label class="check full"><input type="checkbox" id="nsNtfs" checked> 同步设置 NTFS 权限（推荐）</label>
                    <div class="notice full">安全限制：不允许直接共享磁盘根目录（如 D:\\），请选择其下的具体文件夹。</div>
                </div>`);
                const m = A.modal({
                    title: '新建共享',
                    sub: '默认同步 NTFS 权限，创建后立即生效',
                    icon: 'plus',
                    width: 600,
                    body: body,
                    buttons: [
                        { text: '取消', kind: '', onClick: close => close() },
                        {
                            text: '创建共享', kind: 'primary', onClick: async (close, btn) => {
                                const name = A.$('#nsName', body).value.trim();
                                const path = A.$('#nsPath', body).value.trim();
                                if (!name) throw new Error('请填写共享名');
                                if (!path) throw new Error('请选择本地文件夹');
                                const payload = {
                                    name: name, path: path, description: A.$('#nsDesc', body).value.trim(),
                                    maxUsers: Number(A.$('#nsMax', body).value) || 0,
                                    syncNtfs: A.$('#nsNtfs', body).checked,
                                    users: [{ name: A.$('#nsUser', body).value.trim() || 'Everyone', level: A.$('#nsLevel', body).value }]
                                };
                                await A.api('/api/share/create', payload);
                                A.toast('共享已创建：' + name, 'ok');
                                close();
                                loadShares();
                            }
                        }
                    ]
                });
                A.$('#nsBrowse', body).addEventListener('click', async () => {
                    const dir = await A.pickPath({ title: '选择要共享的文件夹', mode: 'dir' });
                    if (dir) A.$('#nsPath', body).value = dir;
                });
            }

            /* ── 会话 / 打开文件 ─────────────────────── */
            async function drawSessions() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取会话…</div>';
                let data;
                try { data = await A.api('/api/share/sessions'); }
                catch (e) { content.innerHTML = `<div class="notice err">${A.icon('alert', 16)}<div>${A.esc(e.message)}</div></div>`; return; }
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`)).addEventListener('click', drawSessions);
                const closeBtn = A.h(`<button class="btn sm danger">${A.icon('power', 13)}断开选中会话</button>`);
                bar.appendChild(closeBtn);
                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">共 ${data.items.length} 个客户端连接</div>`));
                content.appendChild(bar);
                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                const tbl = A.table(gridHost, {
                    id: 'share.sessions', flex: true, rowKey: 'id',
                    empty: '当前没有客户端连接',
                    columns: [
                        { key: 'client', label: '客户端', width: 200, render: r => `<b>${A.esc(r.client)}</b>` },
                        { key: 'user', label: '账户', width: 220 },
                        { key: 'share', label: '共享名', width: 150 },
                        { key: 'opens', label: '打开文件', width: 90, align: 'right' },
                        { key: 'seconds', label: '已连接', width: 110, render: r => A.fmtDuration(r.seconds) },
                        { key: 'dialekt', label: '协议', width: 90 }
                    ]
                });
                tbl.setRows(data.items);
                closeBtn.addEventListener('click', async () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('请先选中一个会话', 'err'); return; }
                    const ok = await A.confirm('断开客户端会话', `断开 <b>${A.esc(row.client)}</b>（${A.esc(row.user)}）？对方正在读写的文件可能中断。`, { okText: '断开', danger: true });
                    if (!ok) return;
                    await A.api('/api/share/session/close', { id: String(row.id) });
                    A.toast('会话已断开', 'ok');
                    drawSessions();
                });
            }

            async function drawFiles() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取打开文件…</div>';
                let data;
                try { data = await A.api('/api/share/openfiles'); }
                catch (e) { content.innerHTML = `<div class="notice err">${A.icon('alert', 16)}<div>${A.esc(e.message)}</div></div>`; return; }
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`)).addEventListener('click', drawFiles);
                const closeBtn = A.h(`<button class="btn sm danger">${A.icon('power', 13)}关闭选中句柄</button>`);
                bar.appendChild(closeBtn);
                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">共 ${data.items.length} 个被打开的文件</div>`));
                content.appendChild(bar);
                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                const tbl = A.table(gridHost, {
                    id: 'share.files', flex: true, rowKey: 'id',
                    empty: '当前没有客户端打开的文件',
                    columns: [
                        { key: 'path', label: '文件路径', width: 430, render: r => `<span class="mono">${A.esc(r.path)}</span>` },
                        { key: 'client', label: '客户端', width: 180 },
                        { key: 'user', label: '账户', width: 200 },
                        { key: 'seconds', label: '已打开', width: 110, render: r => A.fmtDuration(r.seconds) }
                    ]
                });
                tbl.setRows(data.items);
                closeBtn.addEventListener('click', async () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('请先选中一行', 'err'); return; }
                    const ok = await A.confirm('强制关闭文件句柄', `关闭 <span class="mono">${A.esc(row.path)}</span>？客户端未保存的数据可能丢失。`, { okText: '关闭句柄', danger: true });
                    if (!ok) return;
                    await A.api('/api/share/openfile/close', { id: String(row.id) });
                    A.toast('句柄已关闭', 'ok');
                    drawFiles();
                });
            }

            /* ── 本地用户 ───────────────────────────── */
            async function drawUsers() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取本地用户…</div>';
                let data;
                try { data = await A.api('/api/users'); }
                catch (e) { content.innerHTML = `<div class="notice err">${A.icon('alert', 16)}<div>${A.esc(e.message)}</div></div>`; return; }
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                const addBtn = A.h(`<button class="btn sm primary">${A.icon('plus', 13)}新建用户</button>`);
                addBtn.addEventListener('click', newUser);
                bar.append(addBtn);
                const grpBtn = A.h(`<button class="btn sm">${A.icon('plus', 13)}新建用户组</button>`);
                grpBtn.addEventListener('click', createGroup);
                bar.append(grpBtn);
                const grpMgrBtn = A.h(`<button class="btn sm">${A.icon('user', 13)}用户组管理</button>`);
                grpMgrBtn.addEventListener('click', manageGroups);
                bar.append(grpMgrBtn);
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`)).addEventListener('click', drawUsers);
                const pwdBtn = A.h(`<button class="btn sm">${A.icon('key', 13)}修改密码</button>`);
                bar.appendChild(pwdBtn);
                const toggleBtn = A.h(`<button class="btn sm">${A.icon('power', 13)}启用 / 停用</button>`);
                bar.appendChild(toggleBtn);
                const delBtn = A.h(`<button class="btn sm danger">${A.icon('trash', 13)}删除用户</button>`);
                bar.appendChild(delBtn);
                content.appendChild(bar);

                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                const tbl = A.table(gridHost, {
                    id: 'share.users', flex: true, rowKey: 'name',
                    columns: [
                        { key: 'name', label: '用户名', width: 150, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'fullName', label: '全名', width: 150 },
                        { key: 'description', label: '说明', width: 230 },
                        { key: 'enabled', label: '状态', width: 80, render: r => r.enabled ? '<span class="badge ok">已启用</span>' : '<span class="badge err">已停用</span>' },
                        { key: 'lastLogon', label: '最近登录', width: 150 },
                        { key: 'expires', label: '密码过期', width: 110 }
                    ],
                    onDblClick: row => userActions(row)
                });
                tbl.setRows(data.items);

                pwdBtn.addEventListener('click', () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('请先选中用户', 'err'); return; }
                    changePassword(row);
                });
                toggleBtn.addEventListener('click', async () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('请先选中用户', 'err'); return; }
                    await A.api('/api/users/state', { name: row.name, enabled: !row.enabled });
                    A.toast((row.enabled ? '已停用 ' : '已启用 ') + row.name, 'ok');
                    drawUsers();
                });
                delBtn.addEventListener('click', async () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('请先选中用户', 'err'); return; }
                    const ok = await A.confirm('删除本地用户', `删除用户 <b>${A.esc(row.name)}</b>？该用户的个人目录不会被删除。`, { okText: '删除', danger: true });
                    if (!ok) return;
                    await A.api('/api/users/delete', { name: row.name });
                    A.toast('已删除用户：' + row.name, 'ok');
                    drawUsers();
                });
            }

            function userActions(row) {
                A.modal({
                    title: '用户：' + row.name,
                    icon: 'user',
                    width: 480,
                    body: `<div class="kv">
                        <div class="k">用户名</div><div class="v">${A.esc(row.name)}</div>
                        <div class="k">全名</div><div class="v">${A.esc(row.fullName || '—')}</div>
                        <div class="k">说明</div><div class="v">${A.esc(row.description || '—')}</div>
                        <div class="k">状态</div><div class="v">${row.enabled ? '已启用' : '已停用'}</div>
                        <div class="k">最近登录</div><div class="v">${A.esc(row.lastLogon)}</div>
                        <div class="k">密码设置</div><div class="v">${A.esc(row.passwordSet || '—')}</div>
                    </div>`,
                    buttons: [
                        { text: '修改密码', kind: '', onClick: () => changePassword(row) },
                        { text: '加入用户组', kind: '', onClick: () => joinGroup(row) },
                        {
                            text: row.enabled ? '停用' : '启用', kind: '', onClick: async (close) => {
                                await A.api('/api/users/state', { name: row.name, enabled: !row.enabled });
                                close(); drawUsers();
                            }
                        },
                        { text: '关闭', kind: 'primary', onClick: close => close() }
                    ]
                });
            }

            function changePassword(row) {
                A.formDialog({
                    title: '修改密码：' + row.name,
                    icon: 'key',
                    fields: [
                        { name: 'pwd', label: '新密码', type: 'password', full: true, hint: '至少 4 位；修改后立即生效' },
                        { name: 'pwd2', label: '确认密码', type: 'password', full: true }
                    ],
                    okText: '保存',
                    async onSubmit(v) {
                        if (!v.pwd || v.pwd.length < 4) throw new Error('密码至少 4 位');
                        if (v.pwd !== v.pwd2) throw new Error('两次输入的密码不一致');
                        await A.api('/api/users/password', { name: row.name, password: v.pwd });
                        A.toast('密码已更新', 'ok');
                        drawUsers();
                    }
                });
            }

            async function newUser() {
                let names = [];
                try {
                    const g = await A.api('/api/groups');
                    names = (g.items || []).map(x => x.name);
                } catch (e) { names = []; }
                if (!names.includes('Users')) names.unshift('Users');
                A.formDialog({
                    title: '新建本地用户',
                    icon: 'user',
                    width: 560,
                    fields: [
                        { name: 'name', label: '用户名', value: '', placeholder: '例如 STC' },
                        { name: 'password', label: '密码', type: 'password', value: 'Aa123456' },
                        { name: 'fullName', label: '全名', value: '' },
                        { name: 'description', label: '说明', value: '' },
                        {
                            name: 'group', label: '用户组（创建后自动加入）', type: 'select', full: true,
                            value: 'Users', options: names.map(n => ({ value: n, label: n }))
                        }
                    ],
                    okText: '创建',
                    async onSubmit(v) {
                        if (!v.name) throw new Error('请填写用户名');
                        const r = await A.api('/api/users/create', v);
                        A.toast('用户已创建：' + v.name + (v.group ? '（已加入 ' + v.group + '）' : ''), 'ok');
                        if (r && r.groupError) A.toast('加入用户组失败：' + r.groupError, 'err');
                        drawUsers();
                    }
                });
            }

            function createGroup() {
                A.formDialog({
                    title: '新建本地用户组',
                    icon: 'user',
                    width: 520,
                    fields: [
                        { name: 'name', label: '用户组名称', value: '', placeholder: '例如 ScanUsers' },
                        { name: 'description', label: '说明（可选）', value: '运维总管创建的用户组', full: true }
                    ],
                    okText: '创建',
                    async onSubmit(v) {
                        if (!v.name) throw new Error('请填写用户组名称');
                        await A.api('/api/groups/create', v);
                        A.toast('用户组已创建：' + v.name, 'ok');
                        drawUsers();
                    }
                });
            }

            /* 用户组管理：看成员 / 移出成员 / 删除自建组 */
            function manageGroups() {
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:8px;height:400px">
                    <div style="display:flex;gap:8px;align-items:center">
                        <select class="select" id="grpSel" style="width:240px"></select>
                        <button class="btn sm" id="grpNew">${A.icon('plus', 13)}新建组</button>
                        <div style="flex:1"></div>
                        <span class="hint" id="grpInfo"></span>
                    </div>
                    <div style="flex:1;min-height:0;display:flex;flex-direction:column" id="grpMembers"></div>
                </div>`);

                const sel = A.$('#grpSel', body);
                const host = A.$('#grpMembers', body);
                let tbl = null;

                async function loadMembers() {
                    const group = sel.value;
                    if (!group) return;
                    try {
                        const r = await A.api('/api/groups/members?group=' + encodeURIComponent(group));
                        if (!tbl) {
                            tbl = A.table(host, {
                                id: 'share.groupmembers', flex: true, rowKey: 'name',
                                empty: '该用户组还没有成员',
                                columns: [
                                    { key: 'short', label: '成员', width: 180, render: x => `<b>${A.esc(x.short)}</b>` },
                                    { key: 'name', label: '完整名称', width: 280, render: x => `<span class="mono">${A.esc(x.name)}</span>` },
                                    { key: 'type', label: '类型', width: 110, render: x => `<span class="badge line">${A.esc(x.type || '')}</span>` },
                                    { key: 'source', label: '来源', width: 110, render: x => A.esc(x.source || '') }
                                ]
                            });
                        }
                        tbl.setRows(r.items || []);
                        A.$('#grpInfo', body).textContent = '组「' + group + '」共 ' + r.total + ' 个成员';
                    } catch (e) { A.toast(e.message, 'err'); }
                }

                async function loadGroups(keep) {
                    try {
                        const g = await A.api('/api/groups');
                        const items = g.items || [];
                        sel.innerHTML = items.map(x =>
                            `<option value="${A.esc(x.name)}">${A.esc(x.name)}（${x.members || 0}）</option>`).join('');
                        if (keep) {
                            const hit = items.find(x => x.name === keep);
                            if (hit) sel.value = keep;
                        }
                        tbl = null;
                        host.innerHTML = '';
                        await loadMembers();
                    } catch (e) { A.toast(e.message, 'err'); }
                }

                sel.addEventListener('change', () => { tbl = null; host.innerHTML = ''; loadMembers(); });
                A.$('#grpNew', body).addEventListener('click', () => { createGroup(); });

                loadGroups();

                A.modal({
                    title: '用户组管理', sub: '查看成员、移出成员、删除自建组（系统内置组不可删除）',
                    icon: 'user', width: 820,
                    body: body,
                    buttons: [
                        {
                            text: '移出成员', onClick: async () => {
                                const row = tbl && tbl.getSelected();
                                if (!row) { A.toast('请先选中右侧成员', 'err'); return; }
                                const group = sel.value;
                                const ok = await A.confirm('移出成员', `把 <b>${A.esc(row.short)}</b> 从「${A.esc(group)}」里移出吗？<br><br>只移除组成员关系，不会删除用户账户。`, { okText: '移出' });
                                if (!ok) return;
                                try {
                                    await A.api('/api/groups/remove-member', { group: group, member: row.name });
                                    A.toast('已移出：' + row.short, 'ok');
                                    loadGroups(group);
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        },
                        {
                            text: '删除组', kind: 'danger', onClick: async () => {
                                const group = sel.value;
                                if (!group) return;
                                const ok = await A.confirm('删除用户组', `确定删除用户组 <b>${A.esc(group)}</b>？<br><br>组内必须没有成员；删除后不可恢复，共享权限里引用过该组需要重新分配。`, { okText: '删除', danger: true });
                                if (!ok) return;
                                try {
                                    await A.api('/api/groups/delete', { group: group });
                                    A.toast('已删除用户组：' + group, 'ok');
                                    loadGroups();
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        },
                        { text: '关闭', kind: 'primary', onClick: c => c() }
                    ]
                });
            }

            async function joinGroup(row) {
                let names = [];
                try {
                    const g = await A.api('/api/groups');
                    names = (g.items || []).map(x => x.name);
                } catch (e) { names = []; }
                if (!names.length) { A.toast('读取用户组失败', 'err'); return; }
                A.formDialog({
                    title: '加入用户组：' + row.name,
                    icon: 'user',
                    width: 520,
                    fields: [
                        {
                            name: 'group', label: '选择用户组', type: 'select', full: true,
                            value: 'Users', options: names.map(n => ({ value: n, label: n }))
                        }
                    ],
                    okText: '加入',
                    async onSubmit(v) {
                        await A.api('/api/users/group', { name: row.name, group: v.group });
                        A.toast(row.name + ' 已加入 ' + v.group, 'ok');
                    }
                });
            }

            /* ── 共享打印机 ─────────────────────────── */
            async function drawPrinters() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取打印机…</div>';
                let data;
                try { data = await A.api('/api/share/printers'); }
                catch (e) { content.innerHTML = `<div class="notice err">${A.icon('alert', 16)}<div>${A.esc(e.message)}</div></div>`; return; }
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`)).addEventListener('click', drawPrinters);
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('external', 13)}打开打印机设置</button>`)).addEventListener('click', () => A.api('/api/action/run', { action: 'printers' }).catch(e => A.toast(e.message, 'err')));
                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">共 ${data.items.length} 台打印机，其中已共享 ${data.items.filter(x => x.shared).length} 台</div>`));
                content.appendChild(bar);
                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                const tbl = A.table(gridHost, {
                    id: 'share.printers', flex: true, rowKey: 'name',
                    columns: [
                        { key: 'name', label: '打印机', width: 250, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'shareName', label: '共享名', width: 160 },
                        { key: 'driver', label: '驱动', width: 240 },
                        { key: 'port', label: '端口', width: 160, className: 'mono' },
                        { key: 'status', label: '状态', width: 110 },
                        { key: 'shared', label: '共享', width: 90, render: r => r.shared ? '<span class="badge ok">已共享</span>' : '<span class="badge line">未共享</span>' }
                    ]
                });
                tbl.setRows(data.items);
            }

            /* ── 驱动器与凭证 ───────────────────────── */
            function openDriveManager() {
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:10px">
                    <div class="tabs">
                        <div class="tab active" data-k="d">已映射驱动器</div>
                        <div class="tab" data-k="c">Windows 凭证</div>
                    </div>
                    <div class="toolbar" id="dmBar"></div>
                    <div id="dmList" style="min-height:280px"></div>
                    <div class="hint">连接与凭证修改均立即生效，无需重启；断开映射不会删除服务器上的文件。</div>
                </div>`);
                const bar = A.$('#dmBar', body);
                const list = A.$('#dmList', body);
                let mode = 'd';
                let tbl = null;

                function drawBar() {
                    bar.innerHTML = '';
                    if (mode === 'd') {
                        const add = A.h(`<button class="btn sm primary">${A.icon('plus', 13)}连接新驱动器</button>`);
                        add.addEventListener('click', connectDrive);
                        bar.appendChild(add);
                        const disc = A.h(`<button class="btn sm danger">${A.icon('power', 13)}断开选中</button>`);
                        bar.appendChild(disc);
                        const rf = A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`);
                        rf.addEventListener('click', loadDrives);
                        bar.appendChild(rf);
                        const hd = A.h(`<button class="btn sm">${A.icon('folder', 13)}打开此电脑</button>`);
                        hd.addEventListener('click', () => A.api('/api/action/run', { action: 'explorer' }).catch(e => A.toast(e.message, 'err')));
                        bar.appendChild(hd);
                        disc.addEventListener('click', async () => {
                            const row = tbl && tbl.getSelected();
                            if (!row) { A.toast('请先选中一个驱动器', 'err'); return; }
                            const ok = await A.confirm('断开映射驱动器', `断开 <b>${A.esc(row.letter)}:</b> → <span class="mono">${A.esc(row.remote)}</span>？`, { okText: '断开', danger: true });
                            if (!ok) return;
                            await A.api('/api/drives/disconnect', { letter: row.letter, remote: row.remote });
                            A.toast('已断开 ' + row.letter + ':', 'ok');
                            loadDrives();
                        });
                    } else {
                        const add = A.h(`<button class="btn sm primary">${A.icon('plus', 13)}新增 / 修改凭证</button>`);
                        add.addEventListener('click', addCred);
                        bar.appendChild(add);
                        const del = A.h(`<button class="btn sm danger">${A.icon('trash', 13)}删除选中</button>`);
                        bar.appendChild(del);
                        const rf = A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`);
                        rf.addEventListener('click', loadCreds);
                        bar.appendChild(rf);
                        del.addEventListener('click', async () => {
                            const row = tbl && tbl.getSelected();
                            if (!row) { A.toast('请先选中一个凭证', 'err'); return; }
                            const ok = await A.confirm('删除 Windows 凭证', `删除目标 <span class="mono">${A.esc(row.target)}</span> 的凭证？`, { okText: '删除', danger: true });
                            if (!ok) return;
                            await A.api('/api/creds/delete', { target: row.target });
                            A.toast('凭证已删除', 'ok');
                            loadCreds();
                        });
                    }
                }

                function mountTable() {
                    list.innerHTML = '';
                    const host = A.h('<div></div>');
                    list.appendChild(host);
                    return host;
                }

                async function loadDrives() {
                    const host = mountTable();
                    host.innerHTML = '<div class="empty"><span class="spinner"></span> 读取中…</div>';
                    try {
                        const data = await A.api('/api/drives');
                        host.innerHTML = '';
                        tbl = A.table(host, {
                            id: 'share.drives', rowKey: 'letter', maxHeight: '300px',
                            empty: '还没有映射的驱动器，点击「连接新驱动器」创建',
                            columns: [
                                { key: 'letter', label: '盘符', width: 70, render: r => `<b>${A.esc(r.letter)}:</b>` },
                                { key: 'remote', label: '网络路径', width: 260, className: 'mono' },
                                { key: 'user', label: '已保存账号', width: 170 },
                                { key: 'status', label: '状态', width: 90, render: r => r.status === '已连接' ? '<span class="badge ok">已连接</span>' : '<span class="badge warn">未连接</span>' },
                                { key: 'persistent', label: '永久', width: 70, render: r => r.persistent ? '是' : '否' }
                            ]
                        });
                        tbl.setRows(data.items);
                    } catch (e) {
                        host.innerHTML = `<div class="notice err">${A.icon('alert', 16)}<div>${A.esc(e.message)}</div></div>`;
                    }
                }

                async function loadCreds() {
                    const host = mountTable();
                    host.innerHTML = '<div class="empty"><span class="spinner"></span> 读取中…</div>';
                    try {
                        const data = await A.api('/api/creds');
                        host.innerHTML = '';
                        tbl = A.table(host, {
                            id: 'share.creds', rowKey: 'target', maxHeight: '300px',
                            empty: '没有保存的 Windows 凭证',
                            columns: [
                                { key: 'target', label: '目标', width: 320, className: 'mono' },
                                { key: 'type', label: '类型', width: 140 },
                                { key: 'user', label: '用户名', width: 180 }
                            ]
                        });
                        tbl.setRows(data.items);
                    } catch (e) {
                        host.innerHTML = `<div class="notice err">${A.icon('alert', 16)}<div>${A.esc(e.message)}</div></div>`;
                    }
                }

                function connectDrive() {
                    const f = A.h(`<div class="form-grid">
                        <label class="field"><span>盘符 *</span><select class="select" id="cdLetter">
                            ${['D', 'E', 'F', 'G', 'H', 'I', 'J', 'K', 'L', 'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X', 'Y', 'Z'].map(x => `<option>${x}</option>`).join('')}
                        </select></label>
                        <label class="check" style="align-self:end"><input type="checkbox" id="cdP" checked> 永久映射（重启保留）</label>
                        <label class="field full"><span>网络路径 *</span><input class="input mono" id="cdUnc" placeholder="\\\\192.168.1.5\\share"></label>
                        <label class="field"><span>用户名</span><input class="input" id="cdUser" placeholder="可选，如 服务器\\账号"></label>
                        <label class="field"><span>密码</span><input class="input" type="password" id="cdPass" placeholder="可选"></label>
                        <label class="field full"><span>运行方式</span><select class="select" id="cdRun">
                            <option value="admin">管理员（服务进程，全部会话可见）</option>
                            <option value="user">当前用户（非提权，凭据保存在当前用户）</option>
                        </select></label>
                        <div class="notice full">管理员方式直接由本地服务连接；当前用户方式经资源管理器以非提权身份执行，适合凭据归当前用户、开机自动重连。填写用户名与密码会同时写入 Windows 凭证（cmdkey）。</div>
                    </div>`);
                    A.modal({
                        title: '连接网络驱动器',
                        icon: 'drive',
                        width: 560,
                        body: f,
                        buttons: [
                            { text: '取消', kind: '', onClick: c => c() },
                            {
                                text: '连接', kind: 'primary', onClick: async (close) => {
                                    const letter = A.$('#cdLetter', f).value;
                                    const unc = A.$('#cdUnc', f).value.trim();
                                    if (!unc) throw new Error('请填写网络路径');
                                    await A.api('/api/drives/connect', {
                                        letter: letter, remote: unc, user: A.$('#cdUser', f).value.trim(),
                                        password: A.$('#cdPass', f).value, persistent: A.$('#cdP', f).checked,
                                        runAs: A.$('#cdRun', f).value
                                    });
                                    A.toast('已连接 ' + letter + ': → ' + unc, 'ok');
                                    close();
                                    loadDrives();
                                }
                            }
                        ]
                    });
                }

                function addCred() {
                    A.formDialog({
                        title: '新增 / 修改 Windows 凭证',
                        icon: 'key',
                        width: 560,
                        fields: [
                            { name: 'target', label: '目标', full: true, placeholder: '\\\\192.168.1.5 或 Domain:target=NAS', hint: '服务器地址或域目标，cmdkey 写入后立即生效' },
                            { name: 'user', label: '用户名', value: '' },
                            { name: 'password', label: '密码', type: 'password', value: '' }
                        ],
                        okText: '保存',
                        async onSubmit(v) {
                            if (!v.target) throw new Error('请填写目标');
                            await A.api('/api/creds/add', v);
                            A.toast('凭证已保存', 'ok');
                            loadCreds();
                        }
                    });
                }

                A.$$('.tab', body).forEach(t => t.addEventListener('click', () => {
                    A.$$('.tab', body).forEach(x => x.classList.remove('active'));
                    t.classList.add('active');
                    mode = t.dataset.k;
                    drawBar();
                    if (mode === 'd') loadDrives(); else loadCreds();
                }));

                A.modal({
                    title: '管理驱动器',
                    sub: '已映射驱动器 · Windows 凭证（修改立即生效）',
                    icon: 'drive',
                    width: 780,
                    body: body,
                    buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                });
                drawBar();
                loadDrives();
            }

            /* ── 环境体检 ───────────────────────────── */
            async function openHealth() {
                const m = A.modal({
                    title: '共享环境体检',
                    sub: '检查与共享、互访相关的关键项',
                    icon: 'shield',
                    width: 640,
                    body: '<div class="empty"><span class="spinner"></span> 正在检查…</div>',
                    buttons: [
                        {
                            text: '重新检查', kind: '', onClick: async () => { await run(); }
                        },
                        { text: '关闭', kind: 'primary', onClick: c => c() }
                    ]
                });
                async function run() {
                    const body = A.$('.dlg-body', m.el);
                    body.innerHTML = '<div class="empty"><span class="spinner"></span> 正在检查…</div>';
                    try {
                        const data = await A.api('/api/share/health');
                        body.innerHTML = data.items.map(it => `<div style="display:flex;gap:9px;align-items:flex-start;padding:8px 0;border-bottom:1px solid var(--line-soft)">
                            <span class="badge ${it.state === 'pass' ? 'ok' : it.state === 'warn' ? 'warn' : 'err'}">${it.state === 'pass' ? '通过' : it.state === 'warn' ? '注意' : '异常'}</span>
                            <div style="flex:1"><b style="font-size:12.4px">${A.esc(it.name)}</b><div class="hint">${A.esc(it.note)}</div></div>
                        </div>`).join('');
                    } catch (e) {
                        body.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                    }
                }
                await run();
            }

            await loadShares();
            drawTab();
        }
    });
})();
