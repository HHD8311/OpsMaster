/* USB 值守 USBSentry */
(function () {
    const A = App;

    A.register({
        id: 'usb',
        name: 'USB 值守',
        en: 'USBSentry · USB 端口监听与台账',
        icon: 'usb',
        async render(host) {
            const p = A.page(host, {
                title: 'USB 值守',
                sub: 'USBSentry · 端口监听、接入台账、白名单与安全移除',
                actions: [
                    { text: '刷新', icon: 'refresh', onClick: () => refresh(true) },
                    {
                        text: '自动刷新', icon: 'play', kind: 'primary', id: 'usbAuto',
                        onClick: function () { toggleAuto(this); }
                    },
                    { text: '证书占用诊断', icon: 'shield', onClick: () => certDiag() },
                    { text: '白名单管理', icon: 'trash', onClick: () => manageWhitelist() }
                ]
            });

            /* 白名单管理：清空白名单 / 清空历史（单条移除在设备行上操作） */
            async function manageWhitelist() {
                let wl = [], hist = [];
                try { wl = (await A.api('/api/usb/whitelist')).items || []; } catch (e) { }
                try { hist = (await A.api('/api/usb/history')).items || []; } catch (e) { }
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:10px">
                    <div class="kv">
                        <div class="k">白名单</div><div class="v"><b>${wl.length}</b> 条授权设备</div>
                        <div class="k">历史记录</div><div class="v"><b>${hist.length}</b> 条插拔记录</div>
                    </div>
                    <div class="hint">清空白名单后，所有 USB 存储设备都不再被检查（也不产生告警）；清空历史只影响统计与回溯。</div>
                    <div style="max-height:220px;overflow:auto;border:1px solid var(--line);border-radius:8px;padding:8px 10px">
                        ${wl.length ? wl.map(x => `<div style="display:flex;justify-content:space-between;padding:4px 0;border-bottom:1px solid var(--line)">
                            <span class="mono" style="font-size:12px">${A.esc(x.name || x.id)}</span>
                            <span class="hint">${A.esc(x.addedAt || '')}</span></div>`).join('') : '<div class="hint">白名单为空</div>'}
                    </div>
                </div>`);
                A.modal({
                    title: '白名单管理', sub: '移除单条授权请到设备列表操作', icon: 'shield', width: 640,
                    body: body,
                    buttons: [
                        {
                            text: '清空历史', onClick: async () => {
                                const ok = await A.confirm('清空历史记录', '将清空所有 USB 插拔历史（不影响白名单）。确定吗？', { okText: '清空', danger: true });
                                if (!ok) return;
                                try { await A.api('/api/usb/history/clear', {}); A.toast('历史记录已清空', 'ok'); } catch (e) { A.toast(e.message, 'err'); }
                            }
                        },
                        {
                            text: '清空白名单', kind: 'danger', onClick: async (close) => {
                                const ok = await A.confirm('清空白名单', '清空后所有 USB 存储设备都不再被检查（也不告警）。确定清空 ' + wl.length + ' 条授权吗？', { okText: '清空', danger: true });
                                if (!ok) return;
                                try {
                                    await A.api('/api/usb/whitelist/clear', {});
                                    A.toast('白名单已清空', 'ok');
                                    close();
                                    refresh(true);
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        },
                        { text: '关闭', kind: 'primary', onClick: c => c() }
                    ]
                });
            }

            const bannerHost = A.h('<div></div>');
            p.body.appendChild(bannerHost);
            const kpiHost = A.h('<div></div>');
            p.body.appendChild(kpiHost);
            const tabHost = A.h('<div></div>');
            p.body.appendChild(tabHost);
            const content = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:8px"></div>');
            p.body.appendChild(content);

            let items = [];
            let newIds = [];
            let tab = 'live';
            let auto = false;
            let seen = {};
            let tbl = null;
            let lastScan = '';

            A.tabs(tabHost, [
                { key: 'live', label: '当前设备' },
                { key: 'history', label: '接入台账' }
            ], tab, k => { tab = k; draw(); });

            function drawKpis() {
                kpiHost.innerHTML = '';
                const storage = items.filter(x => x.kind === '存储').length;
                const unknown = items.filter(x => !x.whitelisted).length;
                A.kpis(kpiHost, [
                    { label: '在线设备', value: items.length, sub: lastScan ? '最近扫描 ' + lastScan : '尚未扫描', tone: 'accent' },
                    { label: '存储设备', value: storage, sub: 'U 盘 / 移动硬盘', tone: storage ? 'warn' : '' },
                    { label: '未授权', value: unknown, sub: '不在白名单内', tone: unknown ? 'err' : 'ok' },
                    { label: '白名单', value: items.length - unknown >= 0 ? items.filter(x => x.whitelisted).length : 0, sub: '已信任设备' },
                    {
                        label: '本次新接入', value: newIds.length, sub: '最近 20 秒内识别', tone: newIds.length ? 'warn' : '',
                        onClick: () => {
                            if (!newIds.length) return;
                            A.toast('新接入设备：' + newIds.length + ' 个，已在表中高亮', 'info');
                        }
                    }
                ]);
            }

            function noteNew(list) {
                const fresh = [];
                list.forEach(x => { if (!seen[x.id]) fresh.push(x); });
                Object.keys(seen).forEach(k => { if (!list.find(x => x.id === k)) delete seen[k]; });
                list.forEach(x => { seen[x.id] = true; });
                if (fresh.length) {
                    bannerHost.innerHTML = `<div class="banner">${A.icon('usb', 15)} 检测到 ${fresh.length} 个新接入设备：<b>${A.esc(fresh.map(x => x.name).join('、'))}</b>${fresh.some(x => x.kind === '存储') ? ' —— 其中包含存储设备，请确认来源' : ''}</div>`;
                    setTimeout(() => { if (bannerHost.firstChild) bannerHost.innerHTML = ''; }, 15000);
                } else if (!bannerHost.firstChild) {
                    bannerHost.innerHTML = '';
                }
            }

            function drawToolbar() {
                const bar = A.h('<div class="toolbar"></div>');
                const b1 = A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`);
                b1.addEventListener('click', () => refresh(true));
                bar.appendChild(b1);

                const wl = A.h(`<button class="btn sm">${A.icon('shield', 13)}加入 / 移出白名单</button>`);
                wl.addEventListener('click', async () => {
                    const row = tbl && tbl.getSelected();
                    if (!row) { A.toast('请先选中一台设备', 'err'); return; }
                    const add = !row.whitelisted;
                    await A.api('/api/usb/whitelist', { id: row.id, name: row.name, add: add });
                    A.toast((add ? '已加入白名单：' : '已移出白名单：') + row.name, 'ok');
                    refresh();
                });
                bar.appendChild(wl);

                const ej = A.h(`<button class="btn sm danger">${A.icon('eject', 13)}安全移除</button>`);
                ej.addEventListener('click', async () => {
                    const row = tbl && tbl.getSelected();
                    if (!row) { A.toast('请先选中一台设备', 'err'); return; }
                    const ok = await A.confirm('安全移除设备', `移除 <b>${A.esc(row.name)}</b>？请先关闭占用该设备的程序，否则会被系统阻止。`, { okText: '安全移除', danger: true });
                    if (!ok) return;
                    try {
                        await A.api('/api/usb/eject', { id: row.ejectId || row.id, letter: row.ejectLetter || '' });
                        A.toast('设备已安全移除', 'ok');
                    } catch (e) {
                        A.toast(e.message, 'err');
                    }
                    refresh();
                });
                bar.appendChild(ej);

                const csv = A.h(`<button class="btn sm">${A.icon('download', 13)}导出台账</button>`);
                csv.addEventListener('click', async () => {
                    if (!items.length) { A.toast('没有可导出的设备', 'err'); return; }
                    const rows = items.map(r => ({
                        name: r.name, kind: r.kind,
                        vidpid: (r.id.match(/VID_[0-9A-F]{4}/i) || [''])[0] + ' ' + (r.id.match(/PID_[0-9A-F]{4}/i) || [''])[0],
                        serial: r.serial, drive: r.drive, sizeText: r.size ? A.fmtBytes(r.size) : '',
                        firstSeen: r.firstSeen || '', lastSeen: new Date().toISOString(),
                        status: r.status, whitelisted: r.whitelisted ? '是' : '否'
                    }));
                    const d = await A.api('/api/usb/export', { rows: rows });
                    A.downloadText(d.name, d.csv);
                });
                bar.appendChild(csv);

                const hist = A.h(`<button class="btn sm">${A.icon('list', 13)}台账记录</button>`);
                hist.addEventListener('click', () => { tab = 'history'; A.$$('.tab', tabHost).forEach((x, i) => x.classList.toggle('active', i === 1)); draw(); });
                bar.appendChild(hist);

                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">只告警不拦截；只有主动「安全移除」才会卸载设备。</div>`));
                return bar;
            }

            function draw() {
                content.innerHTML = '';
                if (tab === 'live') {
                    content.appendChild(drawToolbar());
                    const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                    content.appendChild(gridHost);
                    tbl = A.table(gridHost, {
                        id: 'usb.live', flex: true, rowKey: 'id',
                        empty: '当前没有检测到 USB 设备',
                        rowClass: r => (newIds.includes(r.id) ? 'new' : ''),
                        columns: [
                            {
                                key: 'name', label: '设备名称', width: 300, render: r =>
                                    `${newIds.includes(r.id) ? '<span class="usb-flag"></span>' : ''}<b>${A.esc(r.name)}</b>`
                            },
                            { key: 'kind', label: '类别', width: 90, render: r => `<span class="badge ${r.kind === '存储' ? 'warn' : 'line'}">${A.esc(r.kind)}</span>` },
                            {
                                key: 'vidpid', label: 'VID / PID', width: 140, className: 'mono', sort: r => r.id, render: r => {
                                    const v = (r.id.match(/VID_[0-9A-F]{4}/i) || [''])[0];
                                    const p = (r.id.match(/PID_[0-9A-F]{4}/i) || [''])[0];
                                    return A.esc((v + ' ' + p).trim() || '—');
                                }
                            },
                            { key: 'serial', label: '序列号', width: 160, className: 'mono', render: r => A.esc(r.serial || '—') },
                            { key: 'drive', label: '盘符', width: 70, render: r => A.esc(r.drive || '—') },
                            { key: 'size', label: '容量', width: 90, align: 'right', render: r => r.size ? A.fmtBytes(r.size) : '—' },
                            { key: 'firstSeen', label: '首次接入', width: 150, render: r => A.fmtTime(r.firstSeen) },
                            { key: 'status', label: '状态', width: 80, render: r => r.status === 'OK' ? '<span class="badge ok">正常</span>' : `<span class="badge warn">${A.esc(r.status)}</span>` },
                            {
                                key: 'whitelisted', label: '白名单', width: 80, render: r => r.whitelisted
                                    ? '<span class="badge ok">已信任</span>'
                                    : (r.kind === '存储' ? '<span class="badge err">未授权</span>' : '<span class="badge line">未登记</span>')
                            }
                        ],
                        onDblClick: row => deviceDetail(row)
                    });
                    tbl.setRows(items);
                } else {
                    drawHistory();
                }
            }

            async function drawHistory() {
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                const rf = A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新台账</button>`);
                bar.appendChild(rf);
                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">台账自动记录接入过的设备，最多保留 400 条</div>`));
                content.appendChild(bar);
                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                const h = A.table(gridHost, {
                    id: 'usb.history', flex: true, rowKey: 'id',
                    empty: '暂无台账记录',
                    columns: [
                        { key: 'name', label: '设备名称', width: 320, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'kind', label: '类别', width: 90 },
                        { key: 'serial', label: '序列号', width: 200, className: 'mono' },
                        { key: 'firstSeen', label: '首次接入', width: 160, render: r => A.fmtTime(r.firstSeen) },
                        { key: 'lastSeen', label: '最近接入', width: 160, render: r => A.fmtTime(r.lastSeen) }
                    ]
                });
                rf.addEventListener('click', () => drawHistory());
                try {
                    const d = await A.api('/api/usb/history');
                    h.setRows(d.items);
                } catch (e) {
                    A.toast(e.message, 'err');
                }
            }

            function deviceDetail(row) {
                A.modal({
                    title: row.name,
                    sub: row.kind + ' · ' + (row.pnpClass || ''),
                    icon: 'usb',
                    width: 620,
                    body: `<div class="kv">
                        <div class="k">设备实例</div><div class="v mono">${A.esc(row.id)}</div>
                        <div class="k">厂商</div><div class="v">${A.esc(row.manufacturer || '—')}</div>
                        <div class="k">驱动服务</div><div class="v">${A.esc(row.service || '—')}</div>
                        <div class="k">序列号</div><div class="v mono">${A.esc(row.serial || '—')}</div>
                        <div class="k">盘符</div><div class="v">${A.esc(row.drive || '—')}</div>
                        <div class="k">容量</div><div class="v">${row.size ? A.fmtBytes(row.size) : '—'}</div>
                        <div class="k">首次接入</div><div class="v">${A.fmtTime(row.firstSeen)}</div>
                        <div class="k">白名单</div><div class="v">${row.whitelisted ? '已信任' : '未登记'}</div>
                    </div>
                    <div class="hint" style="margin-top:10px">安全移除前请先关闭正在读写该设备的程序（资源管理器窗口、同步工具等）。</div>`,
                    buttons: [
                        {
                            text: row.whitelisted ? '移出白名单' : '加入白名单', kind: '', onClick: async (close) => {
                                await A.api('/api/usb/whitelist', { id: row.id, name: row.name, add: !row.whitelisted });
                                close(); refresh();
                            }
                        },
                        {
                            text: '安全移除', kind: 'danger', onClick: async (close) => {
                                await A.api('/api/usb/eject', { id: row.ejectId || row.id, letter: row.ejectLetter || '' });
                                A.toast('设备已安全移除', 'ok');
                                close(); refresh();
                            }
                        },
                        { text: '关闭', kind: 'primary', onClick: c => c() }
                    ]
                });
            }

            async function certDiag() {
                const m = A.modal({
                    title: '证书 / 读卡器占用诊断',
                    sub: 'U 盾、银行证书无法识别时先看这里',
                    icon: 'shield',
                    width: 640,
                    body: '<div class="empty"><span class="spinner"></span> 正在诊断…</div>',
                    buttons: [
                        { text: '重新诊断', kind: '', onClick: () => run() },
                        { text: '打开设备管理器', kind: '', onClick: () => A.api('/api/action/run', { action: 'devmgmt' }).catch(e => A.toast(e.message, 'err')) },
                        { text: '关闭', kind: 'primary', onClick: c => c() }
                    ]
                });
                async function run() {
                    const body = A.$('.dlg-body', m.el);
                    body.innerHTML = '<div class="empty"><span class="spinner"></span> 正在诊断…</div>';
                    try {
                        const d = await A.api('/api/usb/certdiag');
                        body.innerHTML = d.items.map(it => `<div style="display:flex;gap:9px;padding:8px 0;border-bottom:1px solid var(--line-soft)">
                            <span class="badge ${it.state === 'pass' ? 'ok' : it.state === 'warn' ? 'warn' : it.state === 'fail' ? 'err' : 'info'}">${it.state === 'pass' ? '正常' : it.state === 'warn' ? '注意' : it.state === 'fail' ? '异常' : '信息'}</span>
                            <div style="flex:1"><b style="font-size:12.3px">${A.esc(it.name)}</b><div class="hint">${A.esc(it.note)}</div></div>
                        </div>`).join('');
                    } catch (e) {
                        body.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                    }
                }
                await run();
            }

            async function refresh(showToast) {
                try {
                    const d = await A.api('/api/usb/list');
                    items = d.items || [];
                    newIds = d.newIds || [];
                    lastScan = d.scannedAt || '';
                    noteNew(items);
                    drawKpis();
                    if (tab === 'live' && tbl) {
                        tbl.setRows(items, true);
                    } else if (tab === 'live') {
                        draw();
                    }
                    if (showToast) A.toast('已刷新 USB 设备（' + items.length + ' 个）', 'ok');
                } catch (e) {
                    if (showToast) A.toast(e.message, 'err');
                }
            }

            function toggleAuto(btn) {
                auto = !auto;
                if (auto) {
                    btn.classList.remove('primary');
                    btn.innerHTML = A.icon('power', 14) + '停止自动刷新';
                    A.toast('已开启自动刷新（每 2 秒）', 'info');
                    A.setTimer(() => refresh(), 2000);
                } else {
                    btn.classList.add('primary');
                    btn.innerHTML = A.icon('play', 14) + '自动刷新';
                    A.clearTimers();
                    A.toast('已停止自动刷新', 'info');
                }
            }

            await refresh();
            draw();
        }
    });
})();
