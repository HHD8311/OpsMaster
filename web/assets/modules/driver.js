/* 驱动备份 DriverVault */
(function () {
    const A = App;

    A.register({
        id: 'driver',
        name: '驱动备份',
        en: 'DriverVault · 第三方驱动导出与恢复',
        icon: 'driver',
        async render(host) {
            const p = A.page(host, {
                title: '驱动备份',
                sub: 'DriverVault · pnputil 枚举 / 导出备份 / 导入恢复（不碰系统自带驱动）',
                actions: [
                    { text: '刷新列表', icon: 'refresh', onClick: () => loadDrivers(true) },
                    { text: '导出驱动', icon: 'download', kind: 'primary', onClick: () => exportDriver() },
                    { text: '导入驱动', icon: 'upload', onClick: () => importDriver() },
                    { text: '备份包管理', icon: 'trash', onClick: () => manageBackups() }
                ]
            });

            /* 备份包管理：列出 驱动备份_* 文件夹 / ZIP，勾选删除 */
            async function manageBackups() {
                let d;
                try { d = await A.api('/api/driver/backups-full'); } catch (e) { A.toast(e.message, 'err'); return; }
                const items = d.items || [];
                if (!items.length) { A.toast('还没有驱动备份包', 'err'); return; }
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:8px">
                    <div class="hint">共 ${items.length} 个备份包；删除后不可恢复，建议确认对应驱动已装好或另有备份。</div>
                    <div id="pkgList" style="max-height:360px;overflow:auto;border:1px solid var(--line);border-radius:8px;padding:8px 10px"></div>
                </div>`);
                const list = A.$('#pkgList', body);
                items.forEach(f => {
                    list.appendChild(A.h(`<label class="check" style="display:flex;gap:8px;align-items:center;padding:5px 0;border-bottom:1px solid var(--line)">
                        <input type="checkbox" data-name="${A.esc(f.name)}">
                        <span class="mono" style="flex:1;min-width:0;font-size:12px">${A.esc(f.name)}</span>
                        <span class="badge line">${A.esc(f.kind)}</span>
                        <span class="hint">${A.fmtBytes(f.size)}</span>
                        <span class="hint">${A.esc(f.time)}</span>
                    </label>`));
                });
                A.modal({
                    title: '备份包管理', sub: '删除旧备份释放磁盘空间', icon: 'trash', width: 780, tone: 'warn',
                    body: body,
                    buttons: [
                        { text: '取消', onClick: c => c() },
                        {
                            text: '删除选中', kind: 'danger', onClick: async (close, btn, dlg) => {
                                const names = A.$$('input[type=checkbox]', dlg).filter(x => x.checked).map(x => x.dataset.name);
                                if (!names.length) { A.toast('请至少勾选一个备份包', 'err'); return; }
                                const ok = await A.confirm('删除驱动备份包', `确定删除 ${names.length} 个备份包吗？删除后不可恢复。`, { okText: '删除', danger: true });
                                if (!ok) return;
                                try {
                                    const r = await A.api('/api/driver/backup/delete', { names });
                                    A.toast('已删除 ' + r.deleted + ' 个备份包' +
                                        (r.failed && r.failed.length ? '，' + r.failed.length + ' 个失败' : ''), 'ok');
                                    close();
                                    loadDrivers(true);
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        }
                    ]
                });
            }

            const kpiHost = A.h('<div></div>');
            p.body.appendChild(kpiHost);
            const taskHost = A.h('<div></div>');
            p.body.appendChild(taskHost);
            const tableHost = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:8px"></div>');
            p.body.appendChild(tableHost);

            let drivers = [];
            let backups = [];

            function drawKpis() {
                kpiHost.innerHTML = '';
                A.kpis(kpiHost, [
                    { label: '第三方驱动', value: drivers.length, sub: 'pnputil /enum-drivers', tone: 'accent' },
                    { label: '备份记录', value: backups.length, sub: '本工程目录下的备份文件夹', tone: backups.length ? 'ok' : '' },
                    { label: '当前系统', value: (A.state.env && A.state.env.host) || '-', sub: (A.state.env && A.state.env.os) || '' },
                    {
                        label: '日志目录', value: 'data\\web', sub: '命令行日志与任务记录',
                        onClick: () => A.api('/api/action/reveal', { path: (A.state.env || {}).dataDir || '' }).catch(e => A.toast(e.message, 'err'))
                    }
                ]);
            }

            function drawTable() {
                tableHost.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`)).addEventListener('click', () => loadDrivers(true));
                const input = A.h('<input class="input" placeholder="筛选发布名称 / 厂商 / 类别" style="width:260px">');
                bar.appendChild(input);
                const info = A.h('<div class="hint" style="margin-left:auto"></div>');
                bar.appendChild(info);
                tableHost.appendChild(bar);

                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                tableHost.appendChild(gridHost);
                const tbl = A.table(gridHost, {
                    id: 'driver.list', flex: true, rowKey: 'published',
                    empty: '没有读取到第三方驱动',
                    columns: [
                        { key: 'published', label: '发布名称', width: 260, className: 'mono', render: r => `<b>${A.esc(r.published)}</b>` },
                        { key: 'original', label: '原始 INF', width: 260, className: 'mono' },
                        { key: 'provider', label: '提供程序', width: 240 },
                        { key: 'class', label: '类别', width: 160 },
                        { key: 'version', label: '版本', width: 130, className: 'mono', sort: r => String(r.version || '').split('.').reduce((a, b) => a * 1000 + Number(b || 0), 0) },
                        { key: 'signer', label: '签名者', width: 220 }
                    ],
                    onDblClick: row => {
                        A.modal({
                            title: row.published,
                            sub: row.original,
                            icon: 'driver',
                            width: 620,
                            body: `<div class="kv">
                                <div class="k">发布名称</div><div class="v mono">${A.esc(row.published)}</div>
                                <div class="k">原始名称</div><div class="v mono">${A.esc(row.original)}</div>
                                <div class="k">提供程序</div><div class="v">${A.esc(row.provider || '—')}</div>
                                <div class="k">类别</div><div class="v">${A.esc(row.class || '—')}</div>
                                <div class="k">版本</div><div class="v mono">${A.esc(row.version || '—')}</div>
                                <div class="k">签名者</div><div class="v">${A.esc(row.signer || '—')}</div>
                            </div>`,
                            buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                        });
                    }
                });
                tbl.setRows(drivers);
                input.addEventListener('input', () => {
                    const q = input.value.trim().toLowerCase();
                    const rows = q ? drivers.filter(d => (d.published + ' ' + d.original + ' ' + d.provider + ' ' + d.class).toLowerCase().includes(q)) : drivers;
                    tbl.setRows(rows);
                    info.textContent = '显示 ' + rows.length + ' / ' + drivers.length + ' 个驱动';
                });
                info.textContent = '共 ' + drivers.length + ' 个驱动';

                const bk = A.h(`<div class="card" style="padding:10px 14px">
                    <div class="card-title" style="margin-bottom:6px">已有备份 <span class="sub">本工程目录下的「驱动备份_计算机名_时间」</span></div>
                    <div id="bkList" class="hint">${backups.length ? backups.map(b => `<div style="display:flex;gap:10px;align-items:center;padding:3px 0">
                        <span style="flex:1"><b>${A.esc(b.name)}</b> · ${b.count} 个驱动包</span>
                        <span>${A.esc(b.time)}</span>
                        <button class="btn sm" data-open="${A.esc(b.path)}">打开</button>
                        <button class="btn sm" data-imp="${A.esc(b.path)}">导入</button>
                    </div>`).join('') : '暂无备份记录'}</div>
                </div>`);
                tableHost.appendChild(bk);
                A.$$('[data-open]', bk).forEach(b => b.addEventListener('click', () => A.api('/api/action/reveal', { path: b.dataset.open }).catch(e => A.toast(e.message, 'err'))));
                A.$$('[data-imp]', bk).forEach(b => b.addEventListener('click', () => startImport(b.dataset.imp)));
            }

            async function loadDrivers(showToast) {
                if (showToast) A.toast('正在枚举驱动…', 'info');
                try {
                    const d = await A.api('/api/driver/list');
                    drivers = d.items;
                    try { backups = (await A.api('/api/driver/backups')).items; } catch (e) { backups = []; }
                    drawKpis();
                    drawTable();
                    if (showToast) A.toast('已读取 ' + drivers.length + ' 个第三方驱动', 'ok');
                } catch (e) {
                    A.toast(e.message, 'err');
                }
            }

            function exportDriver() {
                const def = A.h(`<div class="form-grid">
                    <label class="field full"><span>导出目录（留空则自动创建「驱动备份_计算机名_时间」）</span>
                        <div style="display:flex;gap:8px">
                            <input class="input mono" id="exPath" placeholder="留空 = 工程目录下自动新建" style="flex:1">
                            <button class="btn" id="exBrowse">${A.icon('folder', 13)}选择</button>
                        </div>
                    </label>
                    <label class="check full"><input type="checkbox" id="exZip"> 同时打包为 ZIP（备份包较大时耗时更久）</label>
                    <div class="notice full">导出使用 pnputil /export-driver，导出数为 0 时自动改用 DISM 兜底；只导出第三方驱动，不动系统自带驱动。</div>
                </div>`);
                const m = A.modal({
                    title: '导出第三方驱动',
                    sub: '生成备份目录与「备份清单.txt」',
                    icon: 'download',
                    width: 600,
                    body: def,
                    buttons: [
                        { text: '取消', kind: '', onClick: c => c() },
                        {
                            text: '开始导出', kind: 'primary', onClick: async (close) => {
                                const path = A.$('#exPath', def).value.trim();
                                const zip = A.$('#exZip', def).checked;
                                close();
                                await startExport(path, zip);
                            }
                        }
                    ]
                });
                A.$('#exBrowse', def).addEventListener('click', async () => {
                    const dir = await A.pickPath({ title: '选择导出目标目录', mode: 'dir' });
                    if (dir) A.$('#exPath', def).value = dir;
                });
            }

            async function startExport(path, zip) {
                taskHost.innerHTML = '';
                const card = A.h(`<div class="card" style="padding:10px 14px">
                    <div class="task-head" style="margin-bottom:7px"><b id="dvStage">正在创建导出任务…</b><span id="dvPct" class="hint">0%</span></div>
                    <div class="progress"><i id="dvBar" style="width:2%"></i></div>
                </div>`);
                taskHost.appendChild(card);
                const lb = A.logBox(taskHost, { tall: true });
                try {
                    const task = await A.api('/api/driver/export', { path: path, zip: zip });
                    A.watchTask(task.id, {
                        onState(st) {
                            const s = A.$('#dvStage', card), pct = A.$('#dvPct', card), bar = A.$('#dvBar', card);
                            if (s) s.textContent = st.stage || '';
                            if (pct) pct.textContent = (st.progress || 0) + '%';
                            if (bar) bar.style.width = (st.progress || 0) + '%';
                        },
                        onLogs(logs) { lb.setLogs(logs); },
                        onDone(st) {
                            if (st.state === 'error') { A.toast('导出失败', 'err'); return; }
                            const r = st.result || {};
                            A.toast('导出完成：' + r.count + ' 个驱动包', 'ok');
                            A.modal({
                                title: '驱动备份完成',
                                icon: 'check',
                                width: 640,
                                body: `<div class="kv">
                                    <div class="k">备份目录</div><div class="v mono">${A.esc(r.folder)}</div>
                                    <div class="k">驱动数量</div><div class="v">${r.count} 个</div>
                                    <div class="k">备份清单</div><div class="v mono">${A.esc(r.manifest || '')}</div>
                                    ${r.zip ? `<div class="k">ZIP 包</div><div class="v mono">${A.esc(r.zip)}</div>` : ''}
                                </div>`,
                                buttons: [
                                    { text: '打开目录', kind: '', onClick: async () => { await A.api('/api/action/reveal', { path: r.folder }); } },
                                    { text: '完成', kind: 'primary', onClick: c => c() }
                                ]
                            });
                            loadDrivers();
                        },
                        onError(e) { A.toast(e.message, 'err'); }
                    });
                } catch (e) { A.toast(e.message, 'err'); }
            }

            async function importDriver() {
                const path = await A.pickPath({ title: '选择驱动文件夹 / .zip / .inf（进入文件夹后点「选择此文件夹」）', mode: 'all' });
                if (!path) return;
                await startImport(path);
            }

            async function startImport(path) {
                const ok = await A.confirm('导入驱动', `从 <span class="mono">${A.esc(path)}</span> 导入驱动？<br><br><span class="hint">ZIP 会自动解压到临时目录并递归查找 INF，逐个 pnputil /add-driver /install。</span>`, { okText: '开始导入' });
                if (!ok) return;
                taskHost.innerHTML = '';
                const card = A.h(`<div class="card" style="padding:10px 14px">
                    <div class="task-head" style="margin-bottom:7px"><b id="dvStage">正在创建导入任务…</b><span id="dvPct" class="hint">0%</span></div>
                    <div class="progress"><i id="dvBar" style="width:2%"></i></div>
                </div>`);
                taskHost.appendChild(card);
                const lb = A.logBox(taskHost, { tall: true });
                try {
                    const task = await A.api('/api/driver/import', { path: path });
                    A.watchTask(task.id, {
                        onState(st) {
                            const s = A.$('#dvStage', card), pct = A.$('#dvPct', card), bar = A.$('#dvBar', card);
                            if (s) s.textContent = st.stage || '';
                            if (pct) pct.textContent = (st.progress || 0) + '%';
                            if (bar) bar.style.width = (st.progress || 0) + '%';
                        },
                        onLogs(logs) { lb.setLogs(logs); },
                        onDone(st) {
                            if (st.state === 'error') { A.toast('导入失败', 'err'); return; }
                            const r = st.result || {};
                            A.toast(`导入完成：成功 ${r.success || 0}，失败 ${r.failed || 0}`, (r.failed ? 'info' : 'ok'));
                            loadDrivers();
                        },
                        onError(e) { A.toast(e.message, 'err'); }
                    });
                } catch (e) { A.toast(e.message, 'err'); }
            }

            // 先渲染骨架，再异步读列表
            drawKpis();
            drawTable();
            await loadDrivers();
        }
    });
})();
