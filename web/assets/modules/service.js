/* 服务医生 ServiceMedic（v10.8 新增）
   服务体检 / 服务诊断 / 故障对照：服务起不来（1053 / 1067 / 1068 / 1069 / 1075）时逐项排查并一键修复 */
(function () {
    const A = App;

    const GUIDE = [
        ['1053', '服务没有及时响应启动或控制请求', '服务进程 30 秒内没进入运行状态：初始化卡住、磁盘 IO 慢、依赖的数据库/网络挂载没就绪、死锁', '先看事件日志 7009/7011；加大服务启动超时（ServicesPipeTimeout）；把依赖服务改成先启动'],
        ['1067', '进程意外终止', '服务程序启动后立刻退出：缺 DLL、配置文件损坏、端口被占、权限不足', '用「运行库医生」诊断该 exe 的缺失依赖；查应用程序日志里的崩溃模块；必要时重装程序'],
        ['1068', '依赖服务或组无法启动', '依赖链上有被禁用、缺失或起不来的服务/驱动', '本模块诊断后点「启用依赖并启动」；依赖不存在时用 SFC / DISM 修复或重装组件'],
        ['1069', '由于登录失败而无法启动服务', '服务用的自定义账户密码已改/已过期，或账户被禁用', '改回 LocalSystem（本模块一键修复），或在 services.msc 里重设账户密码'],
        ['1075', '依赖服务不存在或已被标记为删除', '注册表残留但 SCM 里没有该项；精简系统/卸载不彻底', '重启一次让系统清理；仍不行就重装提供该服务的程序'],
        ['1079', '服务账户与同一进程中的其他服务不同', '共享进程（svchost）里的服务身份必须一致', '把该服务的登录身份改成与同组服务一致（一般是 LocalSystem 或 NetworkService）'],
        ['1058', '服务无法启动（已禁用或没有启用的设备）', '启动类型为「已禁用」，或被组策略/安全软件强制禁用', '本模块「改为自动并启动」；再检查组策略与安全软件的启动项管理'],
        ['5', '拒绝访问', '当前不是管理员；或服务的 ACL 被改过', '以管理员身份运行本程序；仍失败时用 sc sdshow 检查服务权限'],
        ['2', '系统找不到指定的文件', 'ImagePath 指向的 exe/dll 不存在或路径没加引号', '本模块会直接指出缺哪个文件；路径含空格的用「自动补引号」'],
        ['3', '系统找不到指定的路径', '程序目录被移动/删除，或盘符变了', '恢复原路径或重装程序；盘符变化时同步修正 ImagePath'],
        ['7000', '服务启动失败（事件日志）', '文件找不到：被删、被杀软隔离、路径写错', '看事件里给出的具体文件；用 SFC / DISM 或重装'],
        ['7001', '依赖服务启动失败（事件日志）', '依赖服务没起来', '本模块「启动依赖链」后重试'],
        ['7009', '等待服务连接超时', '服务 30 秒内没连上 SCM：初始化太慢或卡死', '延长 ServicesPipeTimeout；排查数据库/磁盘/网络挂载'],
        ['7023', '服务终止并返回错误码', '服务内部错误退出', '按错误码查程序文档；查应用程序日志的崩溃记录'],
        ['7031 / 7034', '服务意外终止', '程序崩溃（内存、依赖库、配置数据损坏）', '升级/重装程序；用「运行库医生」体检依赖；查 WER 报告'],
        ['7038', '服务无法用当前配置的密码登录', '账户密码已改/已过期/被锁定', '改回 LocalSystem 或重设密码（错误 1069 的兄弟）'],
        ['7045', '系统安装了新服务', '有新服务被安装，可能是正常软件更新，也可能是可疑程序', '核对服务对应的可执行文件与签名，不认识的先禁用再查'],
        ['445 端口', 'Server 服务正常但共享访问不了', '防火墙拦截、网卡未勾选「Microsoft 网络的文件和打印机共享」、SMB 驱动异常、SMB1 被移除', '放行 445/TCP；勾选网卡共享组件；本模块「修复 SMB 依赖」；老设备需启用 SMB1'],
        ['1077 / 1084', '服务从未启动过 / 恢复操作中被禁用', '服务被标记为需恢复，或启动被安全软件中断', '先手动启动一次；检查第三方安全软件的「服务保护」']
    ];

    const SERVER_STEPS = [
        ['① 看依赖', 'Server 服务（LanmanServer）依赖 SamSS 与 Srv2 / Srvnet 驱动，任一被禁用或缺失都会返回 1058 / 1068'],
        ['② 看端口', 'Server 正常运行时 445 端口应处于 LISTENING；端口被别的程序占用会导致启动失败'],
        ['③ 看网卡', '网卡属性里必须勾选「Microsoft 网络的文件和打印机共享」，否则服务在跑但共享不可用'],
        ['④ 看防火墙', '入站规则放行「文件和打印机共享（SMB-In）」的 445/TCP，或临时关闭防火墙验证'],
        ['⑤ 看功能', '「启用或关闭 Windows 功能」中 SMB1 / SMB Direct 被裁掉时，老设备访问会失败（新设备不受影响）'],
        ['⑥ 看安全软件', '部分安全软件的「网络防护 / 端口保护」会拦 445，先临时退出验证']
    ];

    A.register({
        id: 'service',
        name: '服务医生',
        en: 'ServiceMedic · 服务启动失败诊断 / 依赖与日志排查 / 一键修复',
        icon: 'service',
        async render(host) {
            const p = A.page(host, {
                title: '服务医生',
                sub: 'ServiceMedic · 服务起不来时先查这里：启动类型 / 依赖链 / 可执行文件 / 登录身份 / 端口 / 事件日志',
                actions: [
                    { text: '重新扫描', icon: 'refresh', onClick: () => loadList(true) },
                    { text: '服务管理器', icon: 'external', onClick: () => openMsc() },
                    { text: '修复记录', icon: 'log', onClick: () => A.tools && A.tools.audit('服务医生') }
                ]
            });

            const tabHost = A.h('<div></div>');
            p.body.appendChild(tabHost);
            const view = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:10px"></div>');
            p.body.appendChild(view);

            let tab = 'check';
            A.tabs(tabHost, [
                { key: 'check', label: '服务体检' },
                { key: 'diag', label: '服务诊断' },
                { key: 'guide', label: '故障对照' }
            ], tab, k => { tab = k; draw(); });

            /* ── 状态 ── */
            let data = null;
            let loading = false;
            let filter = 'abnormal';
            let q = '';
            let selName = '';
            let diag = null;
            let diagName = '';
            let diagBusy = false;
            let fixBusy = false;
            let diagLog = null;
            let gridRef = null;

            const FIX_TITLES = {
                setauto: '把启动类型改回自动并启动',
                startdeps: '按顺序启动依赖链',
                enabledeps: '启用被禁用的依赖（驱动恢复为系统启动）',
                quote: '给可执行文件路径补引号',
                fixaccount: '把登录身份改回 LocalSystem',
                smbdeps: '恢复 SMB 相关依赖（Server 服务）'
            };

            function levelClass(level) {
                return level === 0 ? 'ok' : (level === 1 ? 'info' : (level === 2 ? 'warn' : 'err'));
            }

            function stateBadge(r) {
                const cls = r.stateRaw === 'Running' ? 'ok' : (r.abnormal || r.start === 4 || r.stateRaw === 'Missing' ? 'err' : 'warn');
                return `<span class="badge ${cls}">${A.esc(r.state)}</span>`;
            }

            /* ── 服务列表 ── */
            async function loadList(force) {
                if (loading) return;
                loading = true;
                if (tab === 'check' && !data) draw();
                try {
                    data = await A.api('/api/service/list' + (force ? '?refresh=1' : ''));
                    if (force) A.toast('已重新扫描：异常 ' + data.abnormal + ' 个', data.abnormal ? 'warn' : 'ok');
                } catch (e) {
                    data = null;
                    A.toast(e.message || String(e), 'err');
                } finally {
                    loading = false;
                    if (tab === 'check') draw();
                    if (tab === 'diag') paintDiagNames();
                }
            }

            function filteredRows() {
                if (!data) return [];
                const kw = (q || '').toLowerCase();
                return (data.items || []).filter(r => {
                    if (filter === 'abnormal' && !r.abnormal) return false;
                    if (filter === 'disabled' && r.start !== 4) return false;
                    if (filter === 'running' && r.stateRaw !== 'Running') return false;
                    if (filter === 'driver' && !r.isDriver) return false;
                    if (!kw) return true;
                    return (r.name + ' ' + r.display + ' ' + (r.typeText || '')).toLowerCase().indexOf(kw) >= 0;
                });
            }

            function drawCheck() {
                view.innerHTML = '';
                const kpi = A.h('<div></div>');
                view.appendChild(kpi);
                const d = data;
                A.kpis(kpi, [
                    { label: '服务 / 驱动', value: d ? (d.services + ' / ' + d.drivers) : '-', sub: '来自注册表 + 服务控制器', tone: 'accent' },
                    { label: '运行中', value: d ? d.running : '-', sub: '当前正常', tone: d && d.running ? 'ok' : '' },
                    { label: '异常（自动未运行）', value: d ? d.abnormal : '-', sub: '优先诊断这几个', tone: d && d.abnormal ? 'err' : '' },
                    { label: '已禁用', value: d ? d.disabled : '-', sub: '常见「起不来」原因', tone: d && d.disabled ? 'warn' : '' }
                ]);

                const bar = A.h(`<div class="card" style="padding:10px 14px;display:flex;align-items:center;gap:10px;flex-wrap:wrap">
                    <select class="select" id="svcFilter" style="width:168px">
                        <option value="abnormal">只看异常</option>
                        <option value="all">全部服务</option>
                        <option value="disabled">已禁用</option>
                        <option value="running">正在运行</option>
                        <option value="driver">仅驱动程序</option>
                    </select>
                    <input class="input" id="svcQ" style="flex:1;min-width:200px" placeholder="搜服务名 / 显示名，例如 LanmanServer、Spooler、print">
                    <span class="hint" id="svcSel">未选中服务</span>
                    <button class="btn sm" id="svcDiagBtn">${A.icon('search', 13)}诊断选中</button>
                    <button class="btn sm" id="svcBatch">${A.icon('shield', 13)}体检全部异常</button>
                    <button class="btn sm" id="svcExport">${A.icon('download', 13)}导出报告</button>
                </div>`);
                view.appendChild(bar);

                const sel = A.$('#svcFilter', bar);
                sel.value = filter;
                sel.addEventListener('change', () => { filter = sel.value; draw(); });

                const qi = A.$('#svcQ', bar);
                qi.value = q;
                qi.addEventListener('input', () => {
                    q = qi.value.trim();
                    if (gridRef) gridRef.setRows(filteredRows(), true);
                });

                const diagBtn = A.$('#svcDiagBtn', bar);
                diagBtn.disabled = !selName;
                diagBtn.addEventListener('click', () => {
                    if (!selName) { A.toast('先在表格里点一行选中服务', 'err'); return; }
                    openDiag(selName);
                });
                A.$('#svcBatch', bar).addEventListener('click', () => batchDiag());
                A.$('#svcExport', bar).addEventListener('click', () => exportReport());
                A.$('#svcSel', bar).textContent = selName ? ('已选：' + selName) : '未选中服务';

                const card = A.h('<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
                view.appendChild(card);
                if (!data) {
                    card.innerHTML = '<div class="empty">' + (loading ? '<span class="spinner"></span> 正在读取本机服务…' : '还没读到服务信息') + '</div>';
                    return;
                }

                const grid = A.table(card, {
                    id: 'service-list',
                    flex: true,
                    rowKey: 'name',
                    empty: '当前筛选下没有服务',
                    onSelect(row) {
                        selName = row.name;
                        const tip = A.$('#svcSel', bar);
                        if (tip) tip.textContent = '已选：' + row.display + '（' + row.name + '）';
                        const b = A.$('#svcDiagBtn', bar);
                        if (b) b.disabled = false;
                    },
                    onDblClick(row) { openDiag(row.name); },
                    columns: [
                        { key: 'name', label: '服务名', width: 190, render: r => `<span class="mono" style="font-size:11.8px">${A.esc(r.name)}</span>` },
                        { key: 'display', label: '显示名', width: 250, render: r => `${A.esc(r.display)}${r.abnormal ? ' <span class="badge err">异常</span>' : ''}` },
                        { key: 'state', label: '状态', width: 96, align: 'center', render: r => stateBadge(r) },
                        { key: 'startText', label: '启动类型', width: 100, render: r => r.start === 4 ? `<span class="badge err">${A.esc(r.startText)}</span>` : A.esc(r.startText) },
                        { key: 'account', label: '登录身份', width: 160, render: r => `<span style="color:var(--sub);font-size:11.8px">${A.esc(r.account)}</span>` },
                        { key: 'typeText', label: '类型', width: 116, render: r => `<span style="color:var(--sub);font-size:11.8px">${A.esc(r.typeText)}</span>` },
                        { key: 'deps', label: '依赖', width: 200, render: r => `<span style="color:var(--sub);font-size:11.5px;white-space:normal;word-break:break-word">${A.esc((r.deps || []).join('、'))}</span>` }
                    ]
                });
                gridRef = grid;
                grid.setRows(filteredRows(), true);
                if (selName) grid.select(selName);
            }

            /* ── 诊断 ── */
            function openDiag(name) {
                diagName = name;
                tab = 'diag';
                if (A.state.tabs && A.state.tabs.set) { A.state.tabs.set('diag'); return; }
                draw();
            }

            function paintDiagNames() {
                const dl = A.$('#svcNames', view);
                if (!dl || !data) return;
                dl.innerHTML = (data.items || []).filter(r => !r.isDriver)
                    .map(r => `<option value="${A.esc(r.name)}">${A.esc(r.display)}</option>`).join('');
            }

            function drawDiag() {
                view.innerHTML = '';
                const bar = A.h(`<div class="card" style="padding:10px 14px;display:flex;align-items:center;gap:10px;flex-wrap:wrap">
                    <b style="font-size:12.5px">服务名</b>
                    <input class="input mono" id="svcName" list="svcNames" style="flex:1;min-width:240px" placeholder="输入或选择服务名，如 LanmanServer / Spooler / wuauserv" value="${A.esc(diagName)}">
                    <datalist id="svcNames"></datalist>
                    <button class="btn sm primary" id="svcRun">${A.icon('search', 13)}开始诊断</button>
                    <button class="btn sm" id="svcFixAll" ${diag && (diag.items || []).some(f => f.fixId) ? '' : 'disabled'}>${A.icon('play', 13)}一键修复可修项</button>
                    <button class="btn sm" id="svcCopy">${A.icon('copy', 13)}复制报告</button>
                </div>`);
                view.appendChild(bar);
                paintDiagNames();

                const nameInput = A.$('#svcName', bar);
                nameInput.addEventListener('keydown', e => { if (e.key === 'Enter') runDiag(nameInput.value); });
                A.$('#svcRun', bar).addEventListener('click', () => runDiag(nameInput.value));
                A.$('#svcFixAll', bar).addEventListener('click', () => fixAll());
                A.$('#svcCopy', bar).addEventListener('click', () => copyReport());

                const tip = A.h(`<div class="hint">诊断会检查：启动类型、依赖链（含驱动）、可执行文件与 ServiceDll、登录身份、端口占用、${'Server / SMB 专项'}、最近 7 天系统事件日志。双击诊断结果里的「修复」按钮可直接执行该项修复。</div>`);
                view.appendChild(tip);

                const summary = A.h('<div></div>');
                view.appendChild(summary);
                if (diag) {
                    const tone = diag.errors > 0 ? 'err' : (diag.warns > 0 ? 'warn' : 'ok');
                    const cls = tone === 'err' ? 'notice err' : (tone === 'warn' ? 'notice warn' : 'notice');
                    summary.innerHTML = `<div class="${cls}">${A.icon(tone === 'ok' ? 'check' : 'alert', 15)}<div>
                        <b>${A.esc(diag.display || diag.name)}</b>（${A.esc(diag.name)} · ${A.esc(diag.state || '')} · ${A.esc(diag.startText || '')}）
                        <br>${A.esc(diag.summary || '')}</div></div>`;
                }

                const listCard = A.h('<div class="card pad-0" style="flex:1;min-height:0;overflow:auto;padding:10px 12px;display:flex;flex-direction:column;gap:8px"></div>');
                view.appendChild(listCard);
                if (!diag) {
                    listCard.innerHTML = '<div class="empty">' + (diagBusy ? '<span class="spinner"></span> 正在诊断…' : '输入服务名后点「开始诊断」；也可以回「服务体检」双击某个异常服务') + '</div>';
                } else {
                    listCard.innerHTML = (diag.items || []).map((f, i) => {
                        const tone = f.level === 0 ? 'var(--ok, #16a34a)' : (f.level === 1 ? 'var(--primary)' : (f.level === 2 ? 'var(--warn, #d97706)' : 'var(--err, #dc2626)'));
                        return `<div style="border-left:3px solid ${tone};background:var(--card);border-radius:8px;padding:8px 12px;border:1px solid var(--line);border-left-width:3px">
                            <div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap">
                                <span class="badge ${levelClass(f.level)}">${A.esc(f.levelText)}</span>
                                <b style="font-size:12.5px;word-break:break-word">${A.esc(f.title)}</b>
                                <div style="flex:1"></div>
                                ${f.fixId ? `<button class="btn sm" data-fix="${A.esc(f.fixId)}" data-i="${i}">${A.esc(f.fixText || '一键修复')}</button>` : ''}
                            </div>
                            <div style="font-size:12px;line-height:1.85;color:var(--sub);white-space:pre-wrap;word-break:break-word;margin-top:6px">${A.esc(f.detail)}</div>
                        </div>`;
                    }).join('');
                    A.$$('[data-fix]', listCard).forEach(btn => {
                        btn.addEventListener('click', () => {
                            const f = diag.items[Number(btn.dataset.i)];
                            if (f) fixOne(f);
                        });
                    });
                }

                const logCard = A.h('<div class="card pad-0" style="height:150px;display:flex;flex-direction:column;min-height:120px"></div>');
                view.appendChild(logCard);
                diagLog = A.logBox(logCard, { tall: true });
                diagLog.el.style.flex = '1';
                diagLog.el.style.height = '100%';
                if (diag) {
                    diagLog.add('诊断完成：' + (diag.summary || ''), diag.errors ? 'error' : (diag.warns ? 'warn' : 'ok'));
                    if ((diag.items || []).some(f => f.fixId)) diagLog.add('提示：点上方条目右侧按钮或「一键修复可修项」即可执行修复，修复后会自动复诊。', 'info');
                    else diagLog.add('本次诊断没有可自动执行的修复项，按条目里的说明手动处理即可。', 'info');
                } else {
                    diagLog.add('修复过程会显示在这里（启动服务 / 改启动类型 / 启动依赖 / 补引号 / 改回 LocalSystem / SMB 依赖修复）。', 'info');
                }
            }

            async function runDiag(name) {
                name = (name || '').trim();
                if (!name) { A.toast('请先输入或选择服务名', 'err'); return; }
                if (diagBusy) { A.toast('诊断正在进行，请稍候', 'err'); return; }
                diagBusy = true;
                diagName = name;
                diag = null;
                if (diagLog) diagLog.add('正在诊断 ' + name + ' …', 'step');
                draw();
                try {
                    diag = await A.api('/api/service/diag?name=' + encodeURIComponent(name));
                    A.toast('诊断完成：' + diag.summary, diag.errors ? 'err' : (diag.warns ? 'warn' : 'ok'));
                } catch (e) {
                    A.toast(e.message || String(e), 'err');
                } finally {
                    diagBusy = false;
                    if (tab === 'diag') draw();
                }
            }

            async function fixOne(f) {
                if (fixBusy) { A.toast('修复正在执行，请等当前任务结束', 'err'); return; }
                if (f.danger) {
                    const ok = await A.confirm('确认执行：' + (f.fixText || FIX_TITLES[f.fixId] || '一键修复'),
                        `${A.esc(f.detail)}<br><br><span class="hint">该操作会修改系统服务配置，执行前请确认理解其含义。</span>`,
                        { okText: '确认执行' });
                    if (!ok) return;
                }
                fixBusy = true;
                if (diagLog) diagLog.add('—— ' + (f.fixText || f.fixId) + ' ——', 'step');
                try {
                    const r = await A.api('/api/service/fix', { name: diagName, fixId: f.fixId });
                    if (diagLog) (r.log || []).forEach(l => diagLog.add(l, /^✘/.test(l) ? 'error' : (/^✔/.test(l) ? 'ok' : 'info')));
                    A.toast(r.ok ? '修复完成，正在复诊' : '修复未完全成功，请看日志', r.ok ? 'ok' : 'warn');
                } catch (e) {
                    if (diagLog) diagLog.add('修复失败：' + (e.message || String(e)), 'error');
                    A.toast(e.message || String(e), 'err');
                } finally {
                    fixBusy = false;
                    await loadList(true);
                    await runDiag(diagName);
                }
            }

            async function fixAll() {
                if (!diag) { A.toast('请先诊断', 'err'); return; }
                const picks = (diag.items || []).filter(f => f.fixId);
                if (!picks.length) { A.toast('本次诊断没有可自动执行的修复项', 'info'); return; }
                const danger = picks.some(f => f.danger);
                const rows = picks.map(f => '· ' + (f.fixText || f.fixId) + '（' + f.title + '）').join('<br>');
                const ok = await A.confirm('按顺序执行 ' + picks.length + ' 项修复',
                    `${rows}<br><br><span class="hint">${danger ? '其中包含修改服务/驱动启动类型或登录身份的动作，请确认含义后再继续。' : '修复只改动本机服务配置，不会删除数据。'}</span>`,
                    { okText: '开始修复' });
                if (!ok) return;
                if (fixBusy) { A.toast('修复正在执行，请稍候', 'err'); return; }
                fixBusy = true;
                if (diagLog) diagLog.add('—— 一键修复 ' + picks.length + ' 项 ——', 'step');
                try {
                    for (const f of picks) {
                        if (diagLog) diagLog.add('· ' + (f.fixText || f.fixId) + '：' + f.title, 'step');
                        const r = await A.api('/api/service/fix', { name: diagName, fixId: f.fixId });
                        if (diagLog) (r.log || []).forEach(l => diagLog.add(l, /^✘/.test(l) ? 'error' : (/^✔/.test(l) ? 'ok' : 'info')));
                    }
                    A.toast('修复流程结束，正在复诊', 'ok');
                } catch (e) {
                    if (diagLog) diagLog.add('修复失败：' + (e.message || String(e)), 'error');
                    A.toast(e.message || String(e), 'err');
                } finally {
                    fixBusy = false;
                    await loadList(true);
                    await runDiag(diagName);
                }
            }

            function copyReport() {
                if (!diag) { A.toast('请先诊断', 'err'); return; }
                const lines = [];
                lines.push('【服务医生】' + diag.name + '（' + diag.display + '）');
                lines.push('状态：' + (diag.state || '-') + ' · ' + (diag.startText || '-') + ' · 登录身份：' + (diag.account || '-'));
                lines.push(diag.summary || '');
                lines.push('--------------------------------------------');
                (diag.items || []).forEach(f => {
                    lines.push('[' + f.levelText + '] ' + f.title + (f.fixId ? '（可修复：' + f.fixText + '）' : ''));
                    lines.push('    ' + String(f.detail || '').replace(/\r?\n/g, '\n    '));
                });
                A.copyText(lines.join('\n'));
            }

            /* ── 批量体检异常服务 ── */
            async function batchDiag() {
                if (!data) { A.toast('还没读到服务列表', 'err'); return; }
                const list = (data.items || []).filter(r => r.abnormal).slice(0, 12);
                if (!list.length) { A.toast('没有「自动启动但未运行」的服务', 'ok'); return; }
                const m = A.modal({
                    title: '体检全部异常服务',
                    sub: '共 ' + list.length + ' 个服务将逐个诊断（最多 12 个）· 可切到其他模块',
                    icon: 'shield', width: 700, floating: true,
                    body: `<div class="hint" id="baHint">正在诊断：${A.esc(list[0].name)} …</div>
                        <div class="progress" style="margin-top:10px"><i id="baBar" style="width:2%"></i></div>
                        <div id="baList" style="margin-top:12px;max-height:340px;overflow:auto;display:flex;flex-direction:column;gap:6px"></div>`,
                    buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                });
                const listEl = A.$('#baList', m.el);
                const hint = A.$('#baHint', m.el);
                const barEl = A.$('#baBar', m.el);
                let done = 0;
                for (const r of list) {
                    hint.textContent = '正在诊断：' + r.display + '（' + r.name + '）';
                    let row = null;
                    try {
                        const d = await A.api('/api/service/diag?name=' + encodeURIComponent(r.name));
                        const cls = d.errors ? 'err' : (d.warns ? 'warn' : 'ok');
                        row = `<div style="display:flex;align-items:center;gap:8px;flex-wrap:wrap;border:1px solid var(--line);border-radius:8px;padding:7px 10px">
                            <span class="badge ${cls}">${d.errors ? '错误 ' + d.errors : (d.warns ? '警告 ' + d.warns : '正常')}</span>
                            <b style="font-size:12px">${A.esc(r.display)}</b>
                            <span class="hint mono" style="font-size:11px">${A.esc(r.name)}</span>
                            <div style="flex:1"></div>
                            <button class="btn sm" data-open="${A.esc(r.name)}">去诊断</button>
                        </div>`;
                    } catch (e) {
                        row = `<div style="border:1px solid var(--line);border-radius:8px;padding:7px 10px">
                            <b style="font-size:12px">${A.esc(r.display)}</b> <span class="badge warn">诊断失败</span>
                            <div class="hint" style="margin-top:4px">${A.esc(e.message || String(e))}</div></div>`;
                    }
                    listEl.insertAdjacentHTML('beforeend', row);
                    const btn = listEl.querySelector('[data-open="' + r.name.replace(/"/g, '\\"') + '"]');
                    if (btn) btn.addEventListener('click', () => { m.close(); openDiag(r.name); });
                    done++;
                    barEl.style.width = Math.round(done * 100 / list.length) + '%';
                }
                hint.textContent = '诊断完成：' + list.length + ' 个服务，点「去诊断」查看逐项结论与一键修复。';
                if (tab === 'check') draw();
            }

            /* ── 导出报告 ── */
            function exportReport() {
                if (!data) { A.toast('还没读到服务列表', 'err'); return; }
                const lines = [];
                lines.push('运维总管 OpsMaster · 服务医生 体检报告');
                lines.push('生成时间：' + new Date().toLocaleString('zh-CN'));
                lines.push('统计：服务 ' + data.services + ' 个，驱动 ' + data.drivers + ' 个；运行中 ' + data.running + '，异常 ' + data.abnormal + '，已禁用 ' + data.disabled);
                lines.push('------------------------------------------------------------');
                lines.push(pad('服务名', 30) + pad('状态', 10) + pad('启动', 12) + pad('登录身份', 26) + '显示名');
                lines.push('------------------------------------------------------------');
                (data.items || []).filter(r => !r.isDriver).forEach(r => {
                    lines.push(pad(r.name, 30) + pad(r.state, 10) + pad(r.startText, 12) + pad(r.account, 26) + r.display);
                });
                if (diag) {
                    lines.push('');
                    lines.push('============================================================');
                    lines.push('诊断对象：' + diag.name + '（' + diag.display + '）');
                    lines.push(diag.summary || '');
                    lines.push('------------------------------------------------------------');
                    (diag.items || []).forEach(f => {
                        lines.push('[' + f.levelText + '] ' + f.title + (f.fixId ? '（可修复：' + f.fixText + '）' : ''));
                        lines.push('    ' + String(f.detail || '').replace(/\r?\n/g, '\n    '));
                    });
                }
                const d = new Date();
                const stamp = d.getFullYear() + String(d.getMonth() + 1).padStart(2, '0') + String(d.getDate()).padStart(2, '0') + '_' +
                    String(d.getHours()).padStart(2, '0') + String(d.getMinutes()).padStart(2, '0');
                A.downloadText('服务体检_' + stamp + '.txt', lines.join('\r\n'), 'text/plain;charset=utf-8');
                A.toast('报告已导出', 'ok');
            }

            function pad(s, n) {
                let t = String(s === null || s === undefined ? '' : s);
                let w = 0;
                for (const ch of t) w += ch.charCodeAt(0) > 127 ? 2 : 1;
                while (w < n) { t += ' '; w++; }
                return t;
            }

            function openMsc() {
                A.api('/api/action/run', { action: 'services' })
                    .then(() => A.toast('已打开服务管理器', 'ok'))
                    .catch(e => A.toast(e.message, 'err'));
            }

            /* ── 故障对照 ── */
            function drawGuide() {
                view.innerHTML = '';
                const card = A.h('<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
                view.appendChild(card);
                const grid = A.table(card, {
                    id: 'service-guide',
                    flex: true,
                    columns: [
                        { key: 'code', label: '错误码 / 现象', width: 130, render: r => `<b style="font-size:12.5px">${A.esc(r.code)}</b>` },
                        { key: 'situation', label: '说明', width: 280, render: r => `<span style="font-size:12px">${A.esc(r.situation)}</span>` },
                        { key: 'cause', label: '常见原因', width: 320, render: r => `<span style="color:var(--sub);font-size:11.8px;white-space:normal;word-break:break-word">${A.esc(r.cause)}</span>` },
                        { key: 'fix', label: '处理办法', width: 380, render: r => `<span style="color:var(--sub);font-size:11.8px;white-space:normal;word-break:break-word">${A.esc(r.fix)}</span>` }
                    ]
                });
                grid.setRows(GUIDE.map(g => ({ code: g[0], situation: g[1], cause: g[2], fix: g[3] })));

                const sec = A.h(`<div class="card" style="padding:10px 14px">
                    <div class="card-title" style="margin-bottom:8px">专章：Server 服务（共享）起不来 / 共享访问不了 <span class="sub">6 步排查</span></div>
                    <div style="display:flex;flex-direction:column;gap:6px"></div>
                </div>`);
                const box = A.$('div[style*="flex-direction:column"]', sec);
                SERVER_STEPS.forEach(s => {
                    box.insertAdjacentHTML('beforeend',
                        `<div style="display:flex;gap:10px;font-size:12px;line-height:1.8">
                            <b style="min-width:72px;color:var(--primary-d)">${A.esc(s[0])}</b>
                            <span style="color:var(--sub);flex:1;white-space:normal;word-break:break-word">${A.esc(s[1])}</span>
                        </div>`);
                });
                view.appendChild(sec);
            }

            function draw() {
                if (tab === 'check') drawCheck();
                else if (tab === 'diag') drawDiag();
                else drawGuide();
            }

            draw();
            await loadList(false);
        }
    });
})();
