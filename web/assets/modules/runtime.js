/* 运行库医生 RuntimeMedic（v8.1 新增，v8.2 增加缺失诊断修复方案 + 一键修复） */
(function () {
    const A = App;

    const GUIDE = [
        ['应用程序无法正常启动 (0xc000007b)', '32 位程序加载了 64 位 DLL（或相反），或 DirectX 运行库损坏', '用「缺失依赖诊断」看程序位数，再装对应位数的 VC++ 运行库后重启'],
        ['找不到 msvcp140.dll / vcruntime140.dll', '没装 VC++ 2015-2022 运行库', '装 vc_redist.x64 和 x86 各一遍（两个都装最省事）'],
        ['找不到 vcruntime140_1.dll', '只装了旧版 VC++ 运行库', '装最新 vc_redist（2015-2022）x64 / x86'],
        ['找不到 api-ms-win-crt-*.dll', '缺通用 C 运行库（UCRT）', 'Win7/8 装 KB2999226；Win10 以上用 SFC / DISM 修复'],
        ['找不到 d3dx9_43.dll / xinput1_3.dll', '缺 DirectX 9 遗留组件', '装 DirectX 最终用户运行库'],
        ['无法定位程序输入点 xxx 于动态链接库', 'DLL 版本太旧，被程序目录里的同名旧 DLL 抢先加载', '删掉程序目录里旧的同名 DLL，或装新版运行库'],
        ['应用程序的并行配置不正确', '缺 VC++ 运行库或 SxS 清单损坏', '装对应年份 VC++ 运行库，再跑一次 sfc /scannow'],
        ['NET Framework 初始化错误 / 0x8007000B', '.NET 组件损坏或版本被降级', '用 DISM /RestoreHealth，再装 .NET 4.8'],
        ['部件 xxx.ocx 或其依赖项未正确注册', '老软件依赖的 COM 组件未注册', '到「一键修复」执行「重新注册系统运行库组件」'],
        ['打开程序闪一下就没了（无报错）', '缺 DLL 导致静默退出', '用「缺失依赖诊断」选这个 exe，看缺失项'],
        ['打印机 / 扫描仪驱动装不上', '缺 VC++ 运行库或 .NET 3.5', '先跑「一键修复」再回「打印雷达」重装驱动'],
        ['某些软件提示缺少 WebView2', '没装 WebView2 Evergreen 运行时', '装 Microsoft Edge WebView2 Runtime']
    ];

    const LINKS = [
        { text: 'VC++ 2015-2022 x64', url: 'https://aka.ms/vs/17/release/vc_redist.x64.exe' },
        { text: 'VC++ 2015-2022 x86', url: 'https://aka.ms/vs/17/release/vc_redist.x86.exe' },
        { text: '.NET Framework 4.8', url: 'https://go.microsoft.com/fwlink/?LinkId=2085155' },
        { text: 'DirectX 修复', url: 'https://www.microsoft.com/download/details.aspx?id=35' },
        { text: 'KB2999226 (UCRT)', url: 'https://support.microsoft.com/help/2999226' }
    ];

    A.register({
        id: 'runtime',
        name: '运行库医生',
        en: 'RuntimeMedic · 运行库体检 / DLL 缺失诊断 / 一键修复',
        icon: 'pill',
        async render(host) {
            const p = A.page(host, {
                title: '运行库医生',
                sub: 'RuntimeMedic · 体检 .NET / VC++ / DirectX / MSXML / WebView2，诊断 DLL 缺失并一键修复',
                actions: [
                    { text: '重新体检', icon: 'refresh', onClick: () => loadCheck() },
                    { text: '修复记录', icon: 'log', onClick: () => A.tools && A.tools.audit('运行库医生') }
                ]
            });

            const tabHost = A.h('<div></div>');
            p.body.appendChild(tabHost);
            const view = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:10px"></div>');
            p.body.appendChild(view);

            let tab = 'check';
            A.tabs(tabHost, [
                { key: 'check', label: '运行库体检' },
                { key: 'fix', label: '一键修复' },
                { key: 'deps', label: '缺失依赖诊断' },
                { key: 'guide', label: '故障与下载' }
            ], tab, k => { tab = k; draw(); });

            /* ── 体检 ── */
            let checkData = null;
            let checking = false;
            let planBusy = false;

            /* 修复方案卡片：诊断出问题后自动出现在体检 / 依赖诊断页 */
            function drawPlanCard(host, plan, onFinished) {
                if (!plan || !plan.length) return;
                const autoCount = plan.filter(s => s.kind !== 'manual').length;
                const card = A.h(`<div class="card" style="padding:12px 14px;display:flex;flex-direction:column;gap:8px">
                    <div style="display:flex;align-items:center;gap:10px;flex-wrap:wrap">
                        <b style="font-size:12.5px">${A.icon('shield', 14)} 修复方案</b>
                        <span class="hint">根据检测结果自动生成：共 ${plan.length} 项，可自动执行 ${autoCount} 项</span>
                        <div style="flex:1"></div>
                        <button class="btn sm" data-plan-links>${A.icon('external', 12)}打开官方下载页</button>
                        <button class="btn sm primary" data-plan-run>${A.icon('play', 12)}一键修复</button>
                    </div>
                    <div data-plan-list style="display:flex;flex-direction:column;gap:6px;max-height:140px;overflow:auto"></div>
                    <div data-plan-log style="display:none"></div>
                </div>`);
                host.appendChild(card);

                const list = A.$('[data-plan-list]', card);
                const checked = new Set(plan.filter(s => s.kind !== 'manual' && s.defaultOn).map(s => s.id));
                list.innerHTML = plan.map(s => `
                    <label class="task-item ${checked.has(s.id) ? 'on' : ''}" style="margin-bottom:0;cursor:${s.kind === 'manual' ? 'default' : 'pointer'}">
                        <input type="checkbox" data-cb="${A.esc(s.id)}" ${checked.has(s.id) ? 'checked' : ''} ${s.kind === 'manual' ? 'disabled' : ''}>
                        <div>
                            <div class="ti-name">${A.esc(s.name)}</div>
                            <div class="ti-detail">${A.esc(s.detail || '')}</div>
                        </div>
                        <div class="ti-badges">
                            <span class="badge ${s.kind === 'manual' ? 'warn' : 'ok'}">${s.kind === 'manual' ? '手动' : '自动'}</span>
                        </div>
                    </label>`).join('');
                A.$$('[data-cb]', list).forEach(cb => cb.addEventListener('change', () => {
                    if (cb.checked) checked.add(cb.dataset.cb); else checked.delete(cb.dataset.cb);
                    cb.closest('.task-item').classList.toggle('on', cb.checked);
                }));

                A.$('[data-plan-links]', card).addEventListener('click', () => {
                    const urls = plan.filter(s => s.kind === 'manual' && s.url).map(s => s.url);
                    if (!urls.length) { A.toast('当前方案没有需要手动下载的项', 'info'); return; }
                    urls.forEach(u => window.open(u, '_blank'));
                    A.toast('已打开 ' + urls.length + ' 个官方下载页面', 'ok');
                });

                const runBtn = A.$('[data-plan-run]', card);
                runBtn.addEventListener('click', async () => {
                    const ids = Array.from(checked);
                    if (!ids.length) { A.toast('没有勾选可自动执行的方案', 'err'); return; }
                    if (planBusy) { A.toast('修复任务正在执行中，请稍候', 'err'); return; }
                    planBusy = true;
                    runBtn.disabled = true;
                    const logHost = A.$('[data-plan-log]', card);
                    logHost.style.display = '';
                    const log = A.logBox(logHost);
                    log.el.style.maxHeight = '150px';
                    try {
                        const t = await A.api('/api/runtime/fixplan', { ids });
                        log.add('已创建后台任务：' + (t.title || t.id), 'step');
                        A.watchTask(t.id, {
                            onLogs(logs, from) {
                                for (let i = from; i < logs.length; i++) log.add(logs[i].text, logs[i].level, logs[i].t);
                            },
                            onDone(st) {
                                planBusy = false;
                                runBtn.disabled = false;
                                if (st.state === 'error') A.toast('修复失败：' + (st.stage || ''), 'err');
                                else A.toast('修复完成，正在刷新检测结果', 'ok');
                                if (onFinished) onFinished();
                            },
                            onError(e) { log.add('任务状态读取失败：' + e.message, 'error'); }
                        });
                        A.toast('已开始一键修复，共 ' + ids.length + ' 项', 'ok');
                    } catch (e) {
                        planBusy = false;
                        runBtn.disabled = false;
                        A.toast(e.message || String(e), 'err');
                    }
                });
            }

            async function loadCheck() {
                if (checking) return;
                checking = true;
                try {
                    checkData = await A.api('/api/runtime/check');
                    A.toast('体检完成：缺失 ' + checkData.missing + ' 项', checkData.missing ? 'err' : 'ok');
                } catch (e) {
                    A.toast(e.message || String(e), 'err');
                } finally {
                    checking = false;
                    if (tab === 'check') draw();
                }
            }

            function drawCheck() {
                view.innerHTML = '';
                const kpi = A.h('<div></div>');
                view.appendChild(kpi);
                const d = checkData;
                A.kpis(kpi, [
                    { label: '检查项', value: d ? d.total : '-', sub: '运行库 / 组件 / 常见 DLL', tone: 'accent' },
                    { label: '正常', value: d ? d.ok : '-', sub: '无需处理', tone: d && d.ok ? 'ok' : '' },
                    { label: '注意', value: d ? d.warn : '-', sub: '建议补齐位数或升级', tone: d && d.warn ? 'warn' : '' },
                    { label: '缺失', value: d ? d.missing : '-', sub: '缺了会直接报错', tone: d && d.missing ? 'err' : '' }
                ]);
                if (d && d.plan && d.plan.length) {
                    drawPlanCard(view, d.plan, () => { checkData = null; loadCheck(); });
                }
                const card = A.h('<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
                view.appendChild(card);
                if (!d) {
                    card.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取本机运行库…</div>';
                    loadCheck();
                    return;
                }
                const grid = A.table(card, {
                    id: 'runtime-check',
                    flex: true,
                    rowKey: 'name',
                    columns: [
                        { key: 'name', label: '组件 / 运行库', width: 240 },
                        { key: 'version', label: '版本或路径', width: 300, render: r => `<span class="mono" style="font-size:11.5px">${A.esc(r.version)}</span>` },
                        {
                            key: 'level', label: '状态', width: 84, align: 'center', render: r => {
                                const cls = r.level === 0 ? 'ok' : (r.level === 1 ? 'warn' : 'err');
                                return `<span class="badge ${cls}">${A.esc(r.status)}</span>`;
                            }
                        },
                        { key: 'note', label: '说明', width: 420, render: r => `<span style="color:var(--sub);font-size:12px">${A.esc(r.note)}</span>` }
                    ]
                });
                grid.setRows(d.items || []);
            }

            /* ── 一键修复 ── */
            let actions = null;
            let selected = new Set();
            let task = null;
            let log = null;

            async function loadActions() {
                if (actions) return;
                try {
                    const d = await A.api('/api/runtime/actions');
                    actions = d.items || [];
                    selected = new Set(actions.filter(a => a.defaultOn).map(a => a.id));
                } catch (e) {
                    actions = [];
                }
            }

            function drawFix() {
                view.innerHTML = '';
                const wrap = A.h(`<div class="card" style="flex:1;min-height:0;display:flex;flex-direction:column">
                    <div style="display:flex;align-items:center;gap:10px;padding:10px 14px;border-bottom:1px solid var(--line)">
                        <b style="font-size:12.5px">修复项目</b>
                        <span class="hint" id="rtSelInfo">已选 0 项</span>
                        <div style="flex:1"></div>
                        <button class="btn sm" id="rtReset">恢复默认勾选</button>
                        <button class="btn sm primary" id="rtRun">${A.icon('play', 13)}开始修复</button>
                    </div>
                    <div id="rtList" style="overflow:auto;padding:8px 12px;max-height:46%"></div>
                    <div id="rtLogHost" style="flex:1;min-height:0;padding:0 12px 12px;display:flex"></div>
                </div>`);
                view.appendChild(wrap);
                log = A.logBox(A.$('#rtLogHost', wrap), { tall: true });
                log.el.style.height = '100%';
                log.el.style.flex = '1';

                const listEl = A.$('#rtList', wrap);
                function paint() {
                    listEl.innerHTML = (actions || []).map(t => `
                        <label class="task-item ${selected.has(t.id) ? 'on' : ''}" data-id="${t.id}" style="margin-bottom:6px;cursor:pointer">
                            <input type="checkbox" ${selected.has(t.id) ? 'checked' : ''} data-cb="${t.id}">
                            <div>
                                <div class="ti-name">${A.esc(t.name)}</div>
                                <div class="ti-detail">${A.esc(t.detail)}</div>
                            </div>
                            <div class="ti-badges">
                                <span class="badge ${t.risk === 'safe' ? 'ok' : 'warn'}">${A.esc(t.riskText)}</span>
                            </div>
                        </label>`).join('');
                    A.$$('[data-cb]', listEl).forEach(cb => cb.addEventListener('change', () => {
                        if (cb.checked) selected.add(cb.dataset.cb); else selected.delete(cb.dataset.cb);
                        cb.closest('.task-item').classList.toggle('on', cb.checked);
                        info();
                    }));
                    info();
                }
                function info() {
                    const el = A.$('#rtSelInfo', wrap);
                    if (el) el.textContent = '已选 ' + selected.size + ' 项';
                }

                A.$('#rtReset', wrap).addEventListener('click', () => {
                    selected = new Set((actions || []).filter(a => a.defaultOn).map(a => a.id));
                    paint();
                });
                A.$('#rtRun', wrap).addEventListener('click', () => runFix());

                if (!actions) {
                    listEl.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取修复项…</div>';
                    loadActions().then(() => { if (tab === 'fix') draw(); });
                } else {
                    paint();
                }
            }

            async function runFix() {
                if (task) { A.toast('修复正在执行中，请稍候', 'err'); return; }
                if (selected.size === 0) { A.toast('请先勾选要执行的修复项', 'err'); return; }
                try {
                    const t = await A.api('/api/runtime/repair', { ids: Array.from(selected) });
                    task = t;
                    log.clear();
                    log.add('已创建后台任务：' + (t.title || t.id), 'step');
                    A.watchTask(t.id, {
                        onLogs(logs, from) {
                            for (let i = from; i < logs.length; i++) log.add(logs[i].text, logs[i].level, logs[i].t);
                        },
                        onDone(st) {
                            task = null;
                            if (st.state === 'error') A.toast('修复失败：' + (st.stage || ''), 'err');
                            else A.toast('修复任务完成', 'ok');
                            loadCheck();
                        },
                        onError(e) { log.add('任务状态读取失败：' + e.message, 'error'); }
                    });
                    A.toast('已开始修复，共 ' + selected.size + ' 项', 'ok');
                } catch (e) {
                    A.toast(e.message || String(e), 'err');
                }
            }

            /* ── 依赖诊断 ── */
            let depFile = '';
            let depData = null;

            function drawDeps() {
                view.innerHTML = '';
                const bar = A.h(`<div class="card" style="padding:10px 14px;display:flex;align-items:center;gap:10px;flex-wrap:wrap">
                    <b style="font-size:12.5px">程序文件</b>
                    <input class="input" id="rtPath" style="flex:1;min-width:260px" placeholder="选择要检查的程序或 DLL" value="${A.esc(depFile)}">
                    <button class="btn sm" id="rtPick">${A.icon('folder', 13)}选择文件</button>
                    <button class="btn sm primary" id="rtScan">${A.icon('search', 13)}开始检测</button>
                </div>`);
                view.appendChild(bar);
                const hint = A.h(`<div class="hint">直接解析文件头里的导入表，逐个核对依赖是否真实存在；发现缺失会自动生成修复方案，可一键下载安装对应运行库。</div>`);
                view.appendChild(hint);
                const card = A.h('<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
                view.appendChild(card);

                const input = A.$('#rtPath', bar);
                A.$('#rtPick', bar).addEventListener('click', async () => {
                    const f = await A.pickPath({ title: '选择要检查的 exe 或 dll', mode: 'file' });
                    if (!f) return;
                    input.value = f;
                    depFile = f;
                    scanDeps();
                });
                A.$('#rtScan', bar).addEventListener('click', () => { depFile = input.value.trim(); scanDeps(); });

                if (!depData) {
                    card.innerHTML = '<div class="empty">选择文件后点「开始检测」，不选文件也可以先看「故障与下载」</div>';
                    return;
                }
                const grid = A.table(card, {
                    id: 'runtime-deps',
                    flex: true,
                    rowKey: 'name',
                    columns: [
                        { key: 'name', label: '依赖 DLL', width: 240, render: r => `<span class="mono" style="font-size:12px">${A.esc(r.name)}</span>` },
                        {
                            key: 'status', label: '状态', width: 84, align: 'center', render: r =>
                                `<span class="badge ${r.status === '正常' ? 'ok' : 'err'}">${A.esc(r.status)}</span>`
                        },
                        { key: 'path', label: '实际位置', width: 380, render: r => `<span style="color:var(--sub);font-size:11.5px;word-break:break-all">${A.esc(r.path)}</span>` },
                        { key: 'hint', label: '建议运行库', width: 260, render: r => `<span style="color:var(--sub);font-size:12px">${A.esc(r.hint)}</span>` }
                    ]
                });
                grid.setRows(depData.items || []);
                if (depData.plan && depData.plan.length) {
                    drawPlanCard(view, depData.plan, () => scanDeps());
                }
            }

            async function scanDeps() {
                if (!depFile) { A.toast('请先选择要检查的文件', 'err'); return; }
                try {
                    A.toast('正在解析依赖…');
                    depData = await A.api('/api/runtime/deps', { path: depFile });
                    A.toast('共 ' + depData.total + ' 个依赖（' + depData.arch + '），缺失 ' + depData.missing + ' 个', depData.missing ? 'err' : 'ok');
                    if (tab === 'deps') draw();
                } catch (e) {
                    A.toast(e.message || String(e), 'err');
                }
            }

            /* ── 故障与下载 ── */
            function drawGuide() {
                view.innerHTML = '';
                const card = A.h('<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
                view.appendChild(card);
                const grid = A.table(card, {
                    id: 'runtime-guide',
                    flex: true,
                    columns: [
                        { key: 's', label: '症状 / 报错', width: 300, render: r => `<b style="font-size:12.5px">${A.esc(r.s)}</b>` },
                        { key: 'c', label: '常见原因', width: 320, render: r => `<span style="color:var(--sub);font-size:12px">${A.esc(r.c)}</span>` },
                        { key: 'f', label: '处理办法', width: 460, render: r => `<span style="font-size:12px">${A.esc(r.f)}</span>` }
                    ]
                });
                grid.setRows(GUIDE.map(g => ({ s: g[0], c: g[1], f: g[2] })));

                const dl = A.h('<div class="card" style="padding:10px 14px;display:flex;align-items:center;gap:8px;flex-wrap:wrap"><b style="font-size:12.5px">官方下载</b></div>');
                view.appendChild(dl);
                LINKS.forEach(l => {
                    const b = A.h(`<button class="btn sm">${A.esc(l.text)}</button>`);
                    b.addEventListener('click', () => window.open(l.url, '_blank'));
                    dl.appendChild(b);
                });
            }

            function draw() {
                if (tab === 'check') drawCheck();
                else if (tab === 'fix') drawFix();
                else if (tab === 'deps') drawDeps();
                else drawGuide();
            }

            draw();
            loadActions();
        }
    });
})();
