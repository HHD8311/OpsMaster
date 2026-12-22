/* 系统修复 SysRepair */
(function () {
    const A = App;

    const PRESETS = [
        { key: 'daily', name: '日常体检', ids: ['sfc', 'dism-check', 'chkdsk-scan', 'clean-temp', 'flush-dns', 'service-reset', 'diagnostics'] },
        { key: 'net', name: '网络修复', ids: ['flush-dns', 'winsock', 'tcpip', 'winhttp', 'ip-renew'] },
        { key: 'update', name: '系统更新修复', ids: ['dism-restore', 'wu-reset', 'regdll', 'sfc'] },
        { key: 'crash', name: '蓝屏崩溃修复', ids: ['chkdsk-scan', 'chkdsk-schedule', 'diagnostics', 'restore-point'] },
        { key: 'deep', name: '深度修复（含需重启项）', ids: ['sfc', 'dism-restore', 'sfc-rescan', 'chkdsk-scan', 'wu-reset', 'wmi', 'service-reset', 'restore-point', 'diagnostics'] }
    ];

    A.register({
        id: 'repair',
        name: '系统修复',
        en: 'SysRepair · 系统文件 / 网络 / 更新 / 服务修复',
        icon: 'repair',
        async render(host) {
            const p = A.page(host, {
                title: '系统修复',
                sub: 'SysRepair · 只调用系统原生机制（SFC / DISM / chkdsk / netsh / sc / w32tm）',
                actions: [
                    { text: '加入安全中心排除项', icon: 'shield', onClick: () => addExclusion() },
                    { text: '修复记录', icon: 'log', onClick: () => A.tools && A.tools.audit('系统修复') },
                    { text: '仅看默认项', icon: 'check', onClick: () => selectDefaults() },
                    { text: '开始修复', icon: 'play', kind: 'primary', onClick: () => runRepair() }
                ]
            });

            const kpiHost = A.h('<div></div>');
            p.body.appendChild(kpiHost);

            const presetCard = A.h(`<div class="card" style="padding:10px 14px">
                <div class="card-title" style="margin-bottom:8px">预设方案 <span class="sub">按场景批量勾选修复项</span></div>
                <div class="preset-row" id="presetRow"></div>
            </div>`);
            p.body.appendChild(presetCard);

            const runHost = A.h('<div></div>');
            p.body.appendChild(runHost);

            const listWrap = A.h(`<div class="card pad-0" style="flex:1;min-height:0;display:flex;flex-direction:column">
                <div style="display:flex;align-items:center;gap:10px;padding:10px 14px;border-bottom:1px solid var(--line)">
                    <b style="font-size:12.5px">修复项目</b>
                    <span class="hint" id="selInfo">已选 0 项</span>
                    <div style="flex:1"></div>
                    <label class="check"><input type="checkbox" id="chkAll"> 全选</label>
                    <button class="btn sm" id="btnDefault">恢复默认勾选</button>
                </div>
                <div id="taskList" style="flex:1;min-height:0;overflow:auto;padding:8px 12px"></div>
            </div>`);
            p.body.appendChild(listWrap);

            let tasks = [];
            let selected = new Set();
            let running = false;
            const listEl = A.$('#taskList', listWrap);

            function drawKpis() {
                kpiHost.innerHTML = '';
                const restart = tasks.filter(t => t.restart && selected.has(t.id)).length;
                A.kpis(kpiHost, [
                    { label: '修复项总数', value: tasks.length, sub: new Set(tasks.map(t => t.group)).size + ' 组系统修复任务', tone: 'accent' },
                    { label: '已勾选', value: selected.size, sub: '本次将执行', tone: selected.size ? 'ok' : '' },
                    { label: '需重启', value: restart, sub: '完成后重启才生效', tone: restart ? 'warn' : '' },
                    { label: '执行状态', value: running ? '进行中' : '待执行', sub: running ? '请勿关闭服务' : '点击右上角开始', tone: running ? 'warn' : '' }
                ]);
            }

            function drawPresets() {
                const row = A.$('#presetRow', presetCard);
                row.innerHTML = '';
                PRESETS.forEach(ps => {
                    const b = A.h(`<button class="btn sm">${A.esc(ps.name)}</button>`);
                    b.addEventListener('click', () => {
                        selected = new Set(ps.ids.filter(id => tasks.some(t => t.id === id)));
                        paintList();
                        drawKpis();
                        A.toast('已应用预设：' + ps.name + '（' + selected.size + ' 项）', 'info');
                    });
                    row.appendChild(b);
                });
            }

            function paintList() {
                const groups = {};
                tasks.forEach(t => { (groups[t.group] = groups[t.group] || []).push(t); });
                listEl.innerHTML = Object.keys(groups).map(g => `
                    <div class="group-title">${A.esc(g)}</div>
                    ${groups[g].map(t => `<label class="task-item ${selected.has(t.id) ? 'on' : ''}" data-id="${t.id}" style="margin-bottom:6px;cursor:pointer">
                        <input type="checkbox" ${selected.has(t.id) ? 'checked' : ''} data-cb="${t.id}">
                        <div>
                            <div class="ti-name">${A.esc(t.name)}</div>
                            <div class="ti-detail">${A.esc(t.detail)}</div>
                        </div>
                        <div class="ti-badges">
                            <span class="badge ${t.risk === 'safe' ? 'ok' : t.risk === 'caution' ? 'warn' : 'err'}">${A.esc(t.riskText)}</span>
                            ${t.restart ? '<span class="badge info">需重启</span>' : ''}
                        </div>
                    </label>`).join('')}
                `).join('');
                A.$$('[data-cb]', listEl).forEach(cb => cb.addEventListener('change', () => {
                    const id = cb.dataset.cb;
                    if (cb.checked) selected.add(id); else selected.delete(id);
                    const item = cb.closest('.task-item');
                    if (item) item.classList.toggle('on', cb.checked);
                    updateSelInfo();
                    drawKpis();
                }));
                updateSelInfo();
            }

            function updateSelInfo() {
                const info = A.$('#selInfo', listWrap);
                if (info) info.textContent = '已选 ' + selected.size + ' 项';
            }

            function selectDefaults() {
                selected = new Set(tasks.filter(t => t.defaultOn).map(t => t.id));
                paintList(); drawKpis();
                A.toast('已恢复默认勾选（' + selected.size + ' 项）', 'info');
            }

            function addExclusion() {
                A.confirm('加入安全中心排除项', '将把本程序目录加入 Windows Defender 排除项，避免 SFC / DISM / netsh 操作被误判。不会关闭整体防护。', { okText: '加入' }).then(async ok => {
                    if (!ok) return;
                    try {
                        const d = await A.api('/api/repair/exclusion', {});
                        A.modal({
                            title: '排除项已处理', icon: 'shield', width: 520,
                            body: `<div class="hint">${d.result.map(x => '· ' + A.esc(x)).join('<br>')}</div>`,
                            buttons: [{ text: '好的', kind: 'primary', onClick: c => c() }]
                        });
                    } catch (e) { A.toast(e.message, 'err'); }
                });
            }

            async function runRepair() {
                if (running) { A.toast('已有修复任务正在执行', 'err'); return; }
                const ids = Array.from(selected);
                if (!ids.length) { A.toast('请至少勾选一项修复任务', 'err'); return; }
                const restart = tasks.filter(t => ids.includes(t.id) && t.restart).length;
                const ok = await A.confirm('开始系统修复',
                    `将依次执行 <b>${ids.length}</b> 项修复${restart ? `，其中 <b>${restart}</b> 项需要重启后生效` : ''}。<br><br>
                     <span class="hint">修复过程只调用系统原生命令，不删除个人文件；SFC / DISM 可能持续十几分钟，期间请勿关闭本地服务。</span>`,
                    { okText: '开始执行' });
                if (!ok) return;

                running = true;
                drawKpis();
                runHost.innerHTML = '';
                const card = A.h(`<div class="card" style="padding:10px 14px">
                    <div class="task-head" style="margin-bottom:7px">
                        <b id="rpStage">正在创建修复任务…</b>
                        <span id="rpPct" class="hint">0%</span>
                    </div>
                    <div class="progress"><i id="rpBar" style="width:2%"></i></div>
                </div>`);
                runHost.appendChild(card);
                const lb = A.logBox(runHost, { tall: true });

                try {
                    const task = await A.api('/api/repair/run', { ids: ids });
                    A.watchTask(task.id, {
                        onState(st) {
                            const s = A.$('#rpStage', card), pct = A.$('#rpPct', card), bar = A.$('#rpBar', card);
                            if (s) s.textContent = st.stage || '';
                            if (pct) pct.textContent = (st.progress || 0) + '%';
                            if (bar) bar.style.width = (st.progress || 0) + '%';
                        },
                        onLogs(logs) { lb.setLogs(logs); },
                        onDone(st) {
                            running = false;
                            drawKpis();
                            if (st.state === 'error') {
                                A.toast('修复任务异常结束', 'err');
                                return;
                            }
                            const r = st.result || {};
                            A.modal({
                                title: '系统修复完成',
                                sub: r.message || '',
                                icon: r.fail > 0 ? 'alert' : 'check',
                                tone: r.fail > 0 ? 'warn' : 'ok',
                                width: 680,
                                body: `<table class="grid" style="table-layout:auto">
                                    <thead><tr><th>修复项</th><th>结果</th><th>说明</th><th>耗时</th></tr></thead>
                                    <tbody>${(r.items || []).map(it => `<tr>
                                        <td>${A.esc(it.name)}</td>
                                        <td>${it.ok ? '<span class="badge ok">成功</span>' : '<span class="badge warn">未成功</span>'}</td>
                                        <td>${A.esc(it.message || '')}${it.restart ? ' <span class="badge info">需重启</span>' : ''}</td>
                                        <td>${it.seconds || 0} 秒</td>
                                    </tr>`).join('')}</tbody>
                                </table>
                                ${r.needRestart ? '<div class="notice" style="margin-top:10px">部分修复项需要重启系统后才生效，请安排时间重启。</div>' : ''}`,
                                buttons: [
                                    {
                                        text: '打开修复日志', kind: '', onClick: async () => {
                                            await A.api('/api/action/reveal', { path: A.state.env ? A.state.env.dataDir : '' }).catch(() => { });
                                        }
                                    },
                                    { text: '完成', kind: 'primary', onClick: c => c() }
                                ]
                            });
                        },
                        onError(e) { running = false; drawKpis(); A.toast(e.message, 'err'); }
                    });
                } catch (e) {
                    running = false;
                    drawKpis();
                    A.toast(e.message, 'err');
                }
            }

            A.$('#btnDefault', listWrap).addEventListener('click', selectDefaults);
            A.$('#chkAll', listWrap).addEventListener('change', e => {
                if (e.target.checked) selected = new Set(tasks.map(t => t.id));
                else selected = new Set();
                paintList(); drawKpis();
            });

            try {
                const d = await A.api('/api/repair/tasks');
                tasks = d.items;
                selected = new Set(tasks.filter(t => t.defaultOn).map(t => t.id));
            } catch (e) {
                p.body.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                return;
            }
            drawPresets();
            drawKpis();
            paintList();
        }
    });
})();
