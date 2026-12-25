/* 打印雷达 PrintScout */
(function () {
    const A = App;

    A.register({
        id: 'printer',
        name: '打印雷达',
        en: 'PrintScout · 局域网打印机发现与驱动',
        icon: 'printer',
        async render(host) {
            const p = A.page(host, {
                title: '打印雷达',
                sub: 'PrintScout · 网段发现、品牌识别、驱动安装与本机打印机管理',
                actions: [
                    { text: '驱动下载地址', icon: 'external', onClick: () => showVendors() },
                    { text: '安装驱动', icon: 'upload', onClick: () => installDriver() },
                    { text: '添加网络打印机', icon: 'plus', kind: 'primary', onClick: () => addPrinter() }
                ]
            });

            const kpiHost = A.h('<div></div>');
            p.body.appendChild(kpiHost);

            const scanCard = A.h(`<div class="card">
                <div class="card-title">网段扫描 <span class="sub">端口 9100 / 631 / 80 + SNMP 型号识别</span></div>
                <div class="toolbar">
                    <input class="input mono" id="scStart" style="width:150px" placeholder="起始 IP">
                    <span class="hint">—</span>
                    <input class="input mono" id="scEnd" style="width:150px" placeholder="结束 IP">
                    <select class="select" id="scTimeout">
                        <option value="300">超时 300ms（快）</option>
                        <option value="500" selected>超时 500ms（推荐）</option>
                        <option value="900">超时 900ms（慢网）</option>
                    </select>
                    <button class="btn primary" id="scRun">${A.icon('search', 14)}开始扫描</button>
                    <button class="btn" id="scLocal">${A.icon('monitor', 14)}用本机网段</button>
                    <div class="grow"></div>
                    <span class="hint" id="scHint">单次最多 1024 个地址，建议先扫 /24。</span>
                </div>
                <div id="scProgress" style="display:none;margin-top:10px">
                    <div class="task-head" style="margin-bottom:6px"><b id="scStage">准备中</b><span id="scPct">0%</span><div class="grow" style="flex:1"></div></div>
                    <div class="progress"><i id="scBar"></i></div>
                </div>
            </div>`);
            p.body.appendChild(scanCard);

            const tabHost = A.h('<div></div>');
            p.body.appendChild(tabHost);
            const content = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:8px"></div>');
            p.body.appendChild(content);

            let tab = 'found';
            let discovered = [];
            let localPrinters = [];
            let drivers = [];
            let lastScanInfo = '';
            let localTable = null;
            let foundTable = null;

            A.tabs(tabHost, [
                { key: 'found', label: '发现结果' },
                { key: 'local', label: '本机打印机' },
                { key: 'drivers', label: '已装驱动' }
            ], tab, k => { tab = k; draw(); });

            function drawKpis() {
                kpiHost.innerHTML = '';
                const shared = localPrinters.filter(x => x.shared).length;
                const jobs = localPrinters.reduce((s, x) => s + (x.jobs || 0), 0);
                A.kpis(kpiHost, [
                    { label: '本机打印机', value: localPrinters.length, sub: '含虚拟打印机', tone: 'accent', onClick: () => { tab = 'local'; setTab(1); draw(); } },
                    { label: '已共享', value: shared, sub: '可被局域网使用', tone: 'ok', onClick: () => { tab = 'local'; setTab(1); draw(); } },
                    { label: '队列任务', value: jobs, sub: '所有打印机待处理', tone: jobs > 0 ? 'warn' : '', onClick: () => { tab = 'local'; setTab(1); draw(); } },
                    { label: '本次发现', value: discovered.length, sub: lastScanInfo || '尚未扫描', onClick: () => { tab = 'found'; setTab(0); draw(); } },
                    { label: '已装驱动', value: drivers.length, sub: 'Get-PrinterDriver', onClick: () => { tab = 'drivers'; setTab(2); draw(); } }
                ]);
            }

            function setTab(idx) {
                A.$$('.tab', tabHost).forEach((x, i) => x.classList.toggle('active', i === idx));
            }

            function draw() {
                content.innerHTML = '';
                if (tab === 'found') drawFound();
                else if (tab === 'local') drawLocal();
                else drawDrivers();
            }

            function drawFound() {
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新本机列表</button>`)).addEventListener('click', loadLocal);
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('download', 13)}导出 CSV</button>`)).addEventListener('click', () => {
                    if (!discovered.length) { A.toast('没有可导出的结果', 'err'); return; }
                    const csv = ['IP,品牌,型号,开放端口,网页标题'].concat(discovered.map(r => [r.ip, r.brand, r.model, r.ports, r.title].map(x => '"' + String(x || '').replace(/"/g, '""') + '"').join(','))).join('\r\n');
                    A.downloadText('打印机发现_' + new Date().toISOString().slice(0, 10) + '.csv', csv);
                });
                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">双击一行可查看详情并添加为网络打印机</div>`));
                content.appendChild(bar);

                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                foundTable = A.table(gridHost, {
                    id: 'printer.found',
                    flex: true,
                    rowKey: 'ip',
                    empty: '还没有扫描结果。填写网段后点击「开始扫描」。',
                    columns: [
                        { key: 'ip', label: 'IP 地址', width: 140, className: 'mono', sort: r => r.ip.split('.').reduce((a, b) => a * 256 + Number(b), 0) },
                        { key: 'brand', label: '品牌', width: 150, render: r => `<b>${A.esc(r.brand)}</b>` },
                        { key: 'model', label: '型号 / 描述', width: 330 },
                        { key: 'ports', label: '开放端口', width: 130, className: 'mono' },
                        { key: 'title', label: '网页标题', width: 240 },
                        {
                            key: 'act', label: '操作', width: 120, sortable: false, render: r =>
                                `<button class="btn sm" data-open="${A.esc(r.ip)}">打开网页</button>`
                        }
                    ],
                    onDblClick: row => printerDetail(row)
                });
                foundTable.setRows(discovered);
                const tblEl = A.$('table', gridHost);
                if (tblEl) {
                    tblEl.addEventListener('click', e => {
                        const b = e.target.closest('[data-open]');
                        if (b) window.open('http://' + b.dataset.open + '/', '_blank');
                    });
                }
            }

            function printerDetail(row) {
                A.modal({
                    title: row.brand + ' · ' + row.ip,
                    sub: row.model,
                    icon: 'printer',
                    width: 560,
                    body: `<div class="kv">
                        <div class="k">IP 地址</div><div class="v mono">${A.esc(row.ip)}</div>
                        <div class="k">品牌</div><div class="v">${A.esc(row.brand)}</div>
                        <div class="k">型号描述</div><div class="v">${A.esc(row.model || '—')}</div>
                        <div class="k">开放端口</div><div class="v mono">${A.esc(row.ports)}</div>
                        <div class="k">网页标题</div><div class="v">${A.esc(row.title || '—')}</div>
                    </div>
                    <div class="hint" style="margin-top:10px">建议先用「打开网页」核对该设备确实是打印机，再添加为网络打印机。</div>`,
                    buttons: [
                        { text: '打开网页', kind: '', onClick: () => window.open('http://' + row.ip + '/', '_blank') },
                        { text: '添加为网络打印机', kind: 'primary', onClick: close => { close(); addPrinter(row.ip); } }
                    ]
                });
            }

            async function drawLocal() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取本机打印机…</div>';
                await loadLocal(true);
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`)).addEventListener('click', () => drawLocal());
                const defBtn = A.h(`<button class="btn sm">${A.icon('check', 13)}设为默认</button>`);
                bar.appendChild(defBtn);
                const clearBtn = A.h(`<button class="btn sm">${A.icon('trash', 13)}清空队列</button>`);
                bar.appendChild(clearBtn);
                const delBtn = A.h(`<button class="btn sm danger">${A.icon('trash', 13)}删除打印机</button>`);
                bar.appendChild(delBtn);
                const delDrvBtn = A.h(`<button class="btn sm danger">${A.icon('trash', 13)}删除并卸驱动</button>`);
                bar.appendChild(delDrvBtn);
                const drvCleanBtn = A.h(`<button class="btn sm">${A.icon('shield', 13)}清理孤立驱动</button>`);
                bar.appendChild(drvCleanBtn);
                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">双击查看打印队列</div>`));
                content.appendChild(bar);

                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                localTable = A.table(gridHost, {
                    id: 'printer.local', flex: true, rowKey: 'name',
                    columns: [
                        { key: 'name', label: '打印机名称', width: 260, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'driver', label: '驱动', width: 250 },
                        { key: 'port', label: '端口', width: 170, className: 'mono' },
                        { key: 'status', label: '状态', width: 110 },
                        { key: 'jobs', label: '队列', width: 70, align: 'right' },
                        { key: 'shared', label: '共享', width: 80, render: r => r.shared ? '<span class="badge ok">是</span>' : '<span class="badge line">否</span>' }
                    ],
                    onDblClick: row => showJobs(row)
                });
                localTable.setRows(localPrinters);

                defBtn.addEventListener('click', async () => {
                    const row = localTable.getSelected();
                    if (!row) { A.toast('请先选中一台打印机', 'err'); return; }
                    await A.api('/api/printer/default', { name: row.name });
                    A.toast('已设为默认：' + row.name, 'ok');
                });
                clearBtn.addEventListener('click', async () => {
                    const row = localTable.getSelected();
                    if (!row) { A.toast('请先选中一台打印机', 'err'); return; }
                    const ok = await A.confirm('清空打印队列', `清空 <b>${A.esc(row.name)}</b> 的所有待处理任务？`, { okText: '清空', danger: true });
                    if (!ok) return;
                    const d = await A.api('/api/printer/clear', { name: row.name });
                    A.toast('已清除 ' + d.cleared + ' 个任务', 'ok');
                    drawLocal();
                });
                delBtn.addEventListener('click', async () => {
                    const row = localTable.getSelected();
                    if (!row) { A.toast('请先选中一台打印机', 'err'); return; }
                    const ok = await A.confirm('删除打印机', `从本机删除 <b>${A.esc(row.name)}</b>？驱动不会被卸载。`, { okText: '删除', danger: true });
                    if (!ok) return;
                    await A.api('/api/printer/remove', { name: row.name });
                    A.toast('已删除：' + row.name, 'ok');
                    drawLocal();
                });

                delDrvBtn.addEventListener('click', async () => {
                    const row = localTable.getSelected();
                    if (!row) { A.toast('请先选中一台打印机', 'err'); return; }
                    const ok = await A.confirm('删除打印机并卸载驱动',
                        `删除 <b>${A.esc(row.name)}</b> 并卸载驱动 <b>${A.esc(row.driver || '')}</b>？<br><br>其他打印机若共用这个驱动会一起失效。`,
                        { okText: '删除并卸载', danger: true });
                    if (!ok) return;
                    try {
                        const d = await A.api('/api/printer/remove-with-driver', { name: row.name });
                        A.modal({
                            title: '处理结果', icon: 'check', width: 560,
                            body: `<div style="line-height:1.9;font-size:12.6px">${(d.steps || []).map(s => '· ' + A.esc(s)).join('<br>')}</div>`,
                            buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                        });
                        drawLocal();
                    } catch (e) { A.toast(e.message, 'err'); }
                });

                drvCleanBtn.addEventListener('click', async () => {
                    let d;
                    try { d = await A.api('/api/printer/orphan-drivers'); } catch (e) { A.toast(e.message, 'err'); return; }
                    const items = d.items || [];
                    if (!items.length) { A.toast('没有未被使用的打印机驱动', 'ok'); return; }
                    const body = A.h(`<div style="display:flex;flex-direction:column;gap:8px">
                        <div class="hint">以下驱动没有被任何打印机引用，可安全卸载；卸载后如需再用请重新安装。</div>
                        <div id="drvList" style="max-height:340px;overflow:auto;border:1px solid var(--line);border-radius:8px;padding:8px 10px"></div>
                    </div>`);
                    const list = A.$('#drvList', body);
                    items.forEach(f => {
                        list.appendChild(A.h(`<label class="check" style="display:flex;gap:8px;align-items:center;padding:5px 0;border-bottom:1px solid var(--line)">
                            <input type="checkbox" data-name="${A.esc(f.name)}">
                            <span style="flex:1;min-width:0;font-size:12.5px"><b>${A.esc(f.name)}</b>
                                <span class="hint">${A.esc(f.manufacturer || '')}</span></span>
                            <span class="badge line">${A.esc(f.version || '')}</span>
                        </label>`));
                    });
                    A.modal({
                        title: '清理孤立打印机驱动', sub: '只显示没有被打印机使用的第三方驱动', icon: 'trash', width: 720, tone: 'warn',
                        body: body,
                        buttons: [
                            { text: '取消', onClick: c => c() },
                            {
                                text: '卸载选中', kind: 'danger', onClick: async (close, btn, dlg) => {
                                    const names = A.$$('input[type=checkbox]', dlg).filter(x => x.checked).map(x => x.dataset.name);
                                    if (!names.length) { A.toast('请至少勾选一个驱动', 'err'); return; }
                                    const ok = await A.confirm('卸载打印机驱动', `确定卸载 ${names.length} 个驱动吗？`, { okText: '卸载', danger: true });
                                    if (!ok) return;
                                    try {
                                        const r = await A.api('/api/printer/driver/remove', { names });
                                        A.toast('已卸载 ' + r.removed + ' 个驱动' +
                                            (r.failed && r.failed.length ? '，' + r.failed.length + ' 个失败' : ''), 'ok');
                                        close();
                                        drawLocal();
                                    } catch (e) { A.toast(e.message, 'err'); }
                                }
                            }
                        ]
                    });
                });
            }

            async function showJobs(row) {
                const m = A.modal({
                    title: '打印队列：' + row.name,
                    icon: 'printer',
                    width: 700,
                    body: '<div class="empty"><span class="spinner"></span> 读取中…</div>',
                    buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                });
                try {
                    const d = await A.api('/api/printer/jobs?name=' + encodeURIComponent(row.name));
                    const body = A.$('.dlg-body', m.el);
                    if (!d.items.length) { body.innerHTML = '<div class="empty">队列为空</div>'; return; }
                    body.innerHTML = `<table class="grid" style="table-layout:auto"><thead><tr><th>文档</th><th>用户</th><th>状态</th><th>提交时间</th><th>大小</th></tr></thead><tbody>
                        ${d.items.map(j => `<tr><td>${A.esc(j.document)}</td><td>${A.esc(j.user)}</td><td>${A.esc(j.status)}</td><td>${A.esc(j.submitted)}</td><td>${A.fmtBytes(j.size)}</td></tr>`).join('')}
                    </tbody></table>`;
                } catch (e) {
                    A.$('.dlg-body', m.el).innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                }
            }

            async function drawDrivers() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取驱动列表…</div>';
                try { drivers = (await A.api('/api/printer/drivers')).items; } catch (e) { content.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`; return; }
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`)).addEventListener('click', drawDrivers);
                bar.appendChild(A.h(`<button class="btn sm primary">${A.icon('upload', 13)}从 INF 安装驱动</button>`)).addEventListener('click', installDriver);
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('plus', 13)}添加网络打印机</button>`)).addEventListener('click', () => addPrinter());
                content.appendChild(bar);
                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                A.table(gridHost, {
                    id: 'printer.drivers', flex: true, rowKey: 'name',
                    columns: [
                        { key: 'name', label: '驱动名称', width: 380, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'manufacturer', label: '厂商', width: 160 },
                        { key: 'version', label: '版本', width: 130, className: 'mono', sort: r => String(r.version || '').split('.').reduce((a, b) => a * 1000 + Number(b || 0), 0) },
                        { key: 'environment', label: '架构', width: 200 }
                    ]
                }).setRows(drivers);
            }

            async function installDriver() {
                const m = A.modal({
                    title: '安装打印机驱动',
                    sub: '支持厂商压缩包直接解压，无需手工解压',
                    icon: 'upload',
                    width: 620,
                    body: `<div class="hint">可选厂商 .zip / .cab / 自解压 .exe，或已解压的 .inf 文件；解压后自动按架构排出 INF。</div>
                        <div class="btn-row" style="margin-top:12px">
                            <button class="btn primary" id="drvPkg">${A.icon('folder', 13)}选择驱动压缩包</button>
                            <button class="btn" id="drvInf">${A.icon('upload', 13)}选择 .inf 文件</button>
                        </div>
                        <div id="drvOut" style="margin-top:10px"></div>`,
                    buttons: [{ text: '关闭', kind: '', onClick: c => c() }]
                });
                const out = A.$('#drvOut', m.el);

                A.$('#drvInf', m.el).addEventListener('click', async () => {
                    const p = await A.pickPath({ title: '选择驱动 INF 文件', mode: 'file' });
                    if (!p) return;
                    if (!/\.inf$/i.test(p)) { A.toast('请选择 .inf 文件', 'err'); return; }
                    runInstall(p);
                });

                A.$('#drvPkg', m.el).addEventListener('click', async () => {
                    const p = await A.pickPath({ title: '选择驱动压缩包（.zip / .cab / .exe）', mode: 'file' });
                    if (!p) return;
                    if (!/\.(zip|cab|exe)$/i.test(p)) { A.toast('仅支持 .zip / .cab / .exe', 'err'); return; }
                    out.innerHTML = '<div class="empty"><span class="spinner"></span> 正在解压驱动包，请稍候…</div>';
                    try {
                        const d = await A.api('/api/printer/extract', { path: p });
                        out.innerHTML = `<div class="notice teal">已解压 ${d.count} 个 INF（${A.esc(d.mode)}）</div>
                            <div class="hint mono" style="margin:6px 0;word-break:break-all">${A.esc(d.dir)}</div>
                            <div id="infList" style="max-height:280px;overflow:auto"></div>`;
                        const list = A.$('#infList', m.el);
                        d.items.forEach(it => {
                            const row = A.h(`<div style="display:flex;align-items:center;gap:8px;padding:6px 2px;border-bottom:1px solid var(--line-soft)">
                                <span style="flex:1;font-size:12.2px;word-break:break-all" class="mono">${A.esc(it.name)}</span>
                                <span class="badge line">${A.esc(it.arch)}</span>
                                <button class="btn sm">安装</button></div>`);
                            A.$('button', row).addEventListener('click', () => runInstall(it.path));
                            list.appendChild(row);
                        });
                    } catch (e) {
                        out.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                    }
                });

                async function runInstall(inf) {
                    const dlg = A.modal({
                        title: '安装打印机驱动',
                        sub: inf + ' · 可切到其他模块',
                        icon: 'upload',
                        width: 680,
                        floating: true,
                        body: '<div class="empty"><span class="spinner"></span> 正在调用 pnputil 安装，请稍候…（可切到其他模块继续操作）</div>',
                        buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                    });
                    try {
                        const d = await A.api('/api/printer/install', { inf: inf });
                        A.$('.dlg-body', dlg.el).innerHTML = `<div class="notice ${d.success ? 'teal' : 'err'}">返回码 ${d.code} · ${d.success ? '驱动安装成功' : '安装未成功，请查看下方输出'}</div>
                            <pre class="advice-raw" style="margin-top:8px;max-height:300px">${A.esc(d.output)}</pre>`;
                        if (d.success) A.toast('驱动安装完成', 'ok');
                    } catch (e) {
                        A.$('.dlg-body', dlg.el).innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                    }
                }
            }

            async function addPrinter(ip) {
                try { drivers = (await A.api('/api/printer/drivers')).items || []; } catch (e) { drivers = drivers || []; }

                const m = A.modal({
                    title: '添加网络打印机',
                    sub: '驱动可用本机已装的，也可现场从本地 INF / 驱动包安装',
                    icon: 'printer',
                    width: 660,
                    body: `<div class="form-grid">
                        <label class="field"><span>打印机 IP</span><input class="input mono" id="apIp" value="${A.esc(ip || '')}" placeholder="192.168.1.50"></label>
                        <label class="field"><span>打印机名称</span><input class="input" id="apName" value="${A.esc(ip ? '网络打印机 ' + ip : '')}" placeholder="留空则用 网络打印机 IP"></label>
                        <label class="field full"><span>驱动来源</span>
                            <select class="select" id="apSrc">
                                <option value="local">本机已装驱动（驱动库）</option>
                                <option value="pack">本地 INF / 驱动包（现场安装后自动选中）</option>
                            </select>
                        </label>
                        <label class="field full" id="apDrvField"><span>打印机驱动</span><select class="select" id="apDrv"></select></label>
                        <div class="field full" id="apPackField" style="display:none">
                            <span>本地驱动</span>
                            <div class="hint">支持 .inf，或厂商 .zip / .cab / 自解压 .exe（自动解压找 INF 并装进驱动库，装好后自动切回本机驱动）。</div>
                            <div class="btn-row" style="margin-top:8px">
                                <button class="btn sm" id="apPickInf">${A.icon('upload', 13)}选择 .inf</button>
                                <button class="btn sm" id="apPickPkg">${A.icon('folder', 13)}选择驱动包</button>
                            </div>
                            <div id="apOut" style="margin-top:8px"></div>
                        </div>
                    </div>`,
                    buttons: [
                        { text: '取消', kind: '', onClick: c => c() },
                        { text: '添加', kind: 'primary', onClick: onSubmit }
                    ]
                });

                const srcSel = A.$('#apSrc', m.el);
                const drvSel = A.$('#apDrv', m.el);
                const out = A.$('#apOut', m.el);

                function fillDrivers(keep) {
                    const list = drivers || [];
                    drvSel.innerHTML = list.length
                        ? list.map(d => `<option value="${A.esc(d.name)}">${A.esc(d.name)} · ${A.esc(d.manufacturer || '厂商未知')}</option>`).join('')
                        : '<option value="">（驱动库为空，请先在下面安装本地驱动）</option>';
                    if (keep && list.some(d => d.name === keep)) drvSel.value = keep;
                }
                fillDrivers();

                function syncSource() {
                    const pack = srcSel.value === 'pack';
                    A.$('#apDrvField', m.el).style.display = pack ? 'none' : '';
                    A.$('#apPackField', m.el).style.display = pack ? '' : 'none';
                }
                srcSel.addEventListener('change', syncSource);

                async function reloadDrivers(keep) {
                    try { drivers = (await A.api('/api/printer/drivers')).items || []; } catch (e) { }
                    fillDrivers(keep);
                }

                async function installLocal(inf) {
                    out.innerHTML = '<div class="empty"><span class="spinner"></span> 正在安装驱动，请稍候…</div>';
                    try {
                        const d = await A.api('/api/printer/install', { inf: inf });
                        const msg = d.success
                            ? ('驱动包装入完成' + (d.driver ? '，已注册驱动：' + d.driver : ''))
                            : ('安装未成功（返回码 ' + d.code + '）');
                        out.innerHTML = `<div class="notice ${d.success ? 'teal' : 'err'}">${A.esc(msg)}</div>
                            <pre class="advice-raw" style="margin-top:8px;max-height:180px">${A.esc(d.output || '')}</pre>`;
                        if (d.driver) {
                            await reloadDrivers(d.driver);
                            srcSel.value = 'local';
                            syncSource();
                            A.toast('驱动已就绪，已切到本机驱动并选中', 'ok');
                        }
                    } catch (e) {
                        out.innerHTML = `<div class="notice err">${A.esc(e.message || String(e))}</div>`;
                    }
                }

                A.$('#apPickInf', m.el).addEventListener('click', async () => {
                    const p = await A.pickPath({ title: '选择本地驱动 INF 文件', mode: 'file' });
                    if (!p) return;
                    if (!/\.inf$/i.test(p)) { A.toast('请选择 .inf 文件', 'err'); return; }
                    installLocal(p);
                });

                A.$('#apPickPkg', m.el).addEventListener('click', async () => {
                    const p = await A.pickPath({ title: '选择驱动包（.zip / .cab / .exe）', mode: 'file' });
                    if (!p) return;
                    if (!/\.(zip|cab|exe)$/i.test(p)) { A.toast('仅支持 .zip / .cab / .exe', 'err'); return; }
                    out.innerHTML = '<div class="empty"><span class="spinner"></span> 正在解压驱动包…</div>';
                    try {
                        const d = await A.api('/api/printer/extract', { path: p });
                        out.innerHTML = `<div class="notice teal">已找到 ${d.count} 个 INF，选一个安装</div>
                            <div id="apInfList" style="max-height:200px;overflow:auto;margin-top:6px"></div>`;
                        const list = A.$('#apInfList', m.el);
                        d.items.forEach(it => {
                            const row = A.h(`<div style="display:flex;align-items:center;gap:8px;padding:6px 0;border-bottom:1px solid var(--line-soft)">
                                <span style="flex:1;font-size:12px;word-break:break-all" class="mono">${A.esc(it.name)}</span>
                                <span class="badge line">${A.esc(it.arch)}</span>
                                <button class="btn sm primary">安装</button></div>`);
                            A.$('button', row).addEventListener('click', () => installLocal(it.path));
                            list.appendChild(row);
                        });
                    } catch (e) {
                        out.innerHTML = `<div class="notice err">${A.esc(e.message || String(e))}</div>`;
                    }
                });

                async function onSubmit(close) {
                    const ipv = A.$('#apIp', m.el).value.trim();
                    const nm = A.$('#apName', m.el).value.trim();
                    if (!/^\d{1,3}(\.\d{1,3}){3}$/.test(ipv)) { A.toast('打印机 IP 格式不正确', 'err'); return; }
                    if (srcSel.value === 'pack') { A.toast('请先装好本地驱动，装完会自动切到本机驱动再添加', 'err'); return; }
                    const drv = drvSel.value;
                    if (!drv) { A.toast('没有可用驱动，请先安装本地驱动', 'err'); return; }
                    try {
                        A.toast('正在创建打印队列，最长约 90 秒…');
                        await A.api('/api/printer/add', { ip: ipv, name: nm, driver: drv });
                        A.toast('打印机已添加：' + (nm || ('网络打印机 ' + ipv)), 'ok');
                        close();
                        drivers = [];
                        draw();
                    } catch (e) {
                        A.toast(e.message || String(e), 'err');
                    }
                }
            }

            async function showVendors() {
                let data;
                try { data = await A.api('/api/printer/vendors'); } catch (e) { A.toast(e.message, 'err'); return; }
                const m = A.modal({
                    title: '厂商驱动下载地址',
                    sub: '按型号与系统位数选择官方驱动包',
                    icon: 'external',
                    width: 560,
                    body: data.items.map(v => `<div style="display:flex;align-items:center;gap:10px;padding:8px 0;border-bottom:1px solid var(--line-soft)">
                        <span style="flex:1;font-size:12.5px"><b>${A.esc(v.brand)}</b></span>
                        <button class="btn sm" data-url="${A.esc(v.url)}">打开官网</button>
                    </div>`).join(''),
                    buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                });
                A.$$('[data-url]', m.el).forEach(b => b.addEventListener('click', () => window.open(b.dataset.url, '_blank')));
            }

            async function loadLocal(silent) {
                try {
                    localPrinters = (await A.api('/api/printer/local')).items;
                    drawKpis();
                } catch (e) {
                    if (!silent) A.toast(e.message, 'err');
                }
            }

            A.$('#scRun', scanCard).addEventListener('click', async () => {
                const start = A.$('#scStart', scanCard).value.trim();
                const end = A.$('#scEnd', scanCard).value.trim();
                if (!start || !end) { A.toast('请填写起止 IP', 'err'); return; }
                const progress = A.$('#scProgress', scanCard);
                progress.style.display = '';
                A.$('#scStage', scanCard).textContent = '正在创建任务…';
                A.$('#scBar', scanCard).style.width = '2%';
                try {
                    const task = await A.api('/api/printer/scan', { start: start, end: end, timeout: Number(A.$('#scTimeout', scanCard).value) });
                    A.watchTask(task.id, {
                        onState(st) {
                            A.$('#scStage', scanCard).textContent = st.stage || '';
                            A.$('#scPct', scanCard).textContent = (st.progress || 0) + '%';
                            A.$('#scBar', scanCard).style.width = (st.progress || 0) + '%';
                            if (st.result && st.result.items && st.result.items.length !== discovered.length) {
                                discovered = st.result.items;
                                if (tab === 'found') draw();
                                drawKpis();
                            }
                        },
                        onDone(st) {
                            discovered = (st.result && st.result.items) || [];
                            lastScanInfo = start + ' - ' + end + ' · 检查 ' + ((st.result && st.result.checked) || 0) + ' 个地址';
                            A.$('#scStage', scanCard).textContent = st.state === 'done' ? '扫描完成' : '扫描失败';
                            A.$('#scPct', scanCard).textContent = '100%';
                            A.$('#scBar', scanCard).style.width = '100%';
                            A.toast(`扫描完成，发现 ${discovered.length} 台打印机`, discovered.length ? 'ok' : 'info');
                            tab = 'found'; setTab(0); draw(); drawKpis();
                        },
                        onError(e) { A.toast(e.message, 'err'); }
                    });
                } catch (e) {
                    A.toast(e.message, 'err');
                }
            });

            A.$('#scLocal', scanCard).addEventListener('click', () => {
                const ip = A.state.env ? A.state.env.localIp : '';
                if (!ip) { A.toast('未获取到本机 IP', 'err'); return; }
                const seg = ip.split('.').slice(0, 3).join('.');
                A.$('#scStart', scanCard).value = seg + '.1';
                A.$('#scEnd', scanCard).value = seg + '.254';
            });

            await loadLocal();
            if (A.state.env && A.state.env.localIp) {
                const seg = A.state.env.localIp.split('.').slice(0, 3).join('.');
                A.$('#scStart', scanCard).value = seg + '.1';
                A.$('#scEnd', scanCard).value = seg + '.254';
            }
            draw();
        }
    });
})();
