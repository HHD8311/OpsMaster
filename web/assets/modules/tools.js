/* 运维工具：一键体检 / 任务中心 / 操作审计 / 配置导入导出
   —— 与 exe 首页「运维工具」四块入口一一对应 */
(function () {
    const A = App;
    const esc = A.esc;

    /* ── 系统体检（v11.0 重构：资源体检 + 优化闭环）── */
    let __cuStyle = false;
    function cuInjectStyle() {
        if (__cuStyle) return;
        __cuStyle = true;
        const st = document.createElement('style');
        st.textContent = `
        .cu-root{font-size:12.8px;color:var(--text)}
        .cu-hero{display:flex;align-items:center;gap:18px;padding:14px 16px;border:1px solid var(--line);border-radius:12px;background:var(--card-2)}
        .cu-score{font-size:42px;font-weight:700;line-height:1}
        .cu-kpis{display:grid;grid-template-columns:repeat(4,1fr);gap:10px;margin:12px 0}
        .cu-kpi{border:1px solid var(--line);border-radius:10px;padding:10px 12px;background:var(--card)}
        .cu-kpi b{display:block;font-size:19px;margin:2px 0}
        .cu-bar{height:7px;border-radius:5px;background:var(--line);overflow:hidden;margin-top:6px}
        .cu-bar i{display:block;height:100%;border-radius:5px}
        .cu-sec{font-size:13.5px;font-weight:700;margin:16px 0 8px;display:flex;align-items:center;gap:8px}
        .cu-sec::before{content:'';width:3px;height:13px;border-radius:2px;background:var(--primary,#d99a2b)}
        .cu-find{border:1px solid var(--line);border-radius:10px;overflow:hidden;margin-bottom:8px}
        .cu-find table{width:100%;border-collapse:collapse}
        .cu-find td{padding:8px 12px;border-bottom:1px solid var(--line);vertical-align:top;font-size:12.5px}
        .cu-find tr:last-child td{border-bottom:0}
        .cu-dot{display:inline-block;width:8px;height:8px;border-radius:50%;margin-right:7px}
        .cu-dot.g{background:var(--ok)}.cu-dot.y{background:var(--warn)}.cu-dot.r{background:var(--err)}
        .cu-tip{color:var(--sub);font-size:12px}
        .cu-act{display:flex;gap:10px;align-items:flex-start;padding:10px 12px;border:1px solid var(--line);border-radius:10px;margin-bottom:8px;background:var(--card)}
        .cu-act input{margin-top:3px}
        .cu-act b{font-size:12.8px}.cu-act em{font-style:normal;display:block;color:var(--sub);font-size:12px;margin-top:2px;line-height:1.6}
        .cu-tag{flex:none;font-size:11px;padding:1px 8px;border-radius:99px;border:1px solid var(--line);color:var(--sub)}
        .cu-tag.admin{color:var(--warn);border-color:var(--warn)}
        .cu-adv{border:1px solid var(--line);border-radius:10px;padding:11px 13px;margin-bottom:8px;background:var(--card)}
        .cu-adv b{font-size:12.8px}.cu-adv .why{color:var(--sub);font-size:12px;margin:3px 0 6px}
        .cu-adv ol{margin:4px 0 8px;padding-left:18px;color:var(--text);font-size:12.3px;line-height:1.75}
        .cu-tops{display:grid;grid-template-columns:1fr 1fr;gap:10px}
        .cu-log{margin-top:10px;height:150px;overflow:auto;border:1px solid var(--line);border-radius:10px;background:var(--card-2);padding:8px 10px;font-size:12px}
        .cu-log .ln{display:block;line-height:1.7}.cu-log .ln .t{color:var(--sub);margin-right:8px}
        .cu-log .ok{color:var(--ok)}.cu-log .warn{color:var(--warn)}.cu-log .error{color:var(--err)}
        .cu-result{margin-top:10px;padding:9px 12px;border-radius:10px;background:var(--card-2);border:1px solid var(--line);font-size:12.5px;display:none}
        @media(max-width:760px){.cu-kpis{grid-template-columns:repeat(2,1fr)}.cu-tops{grid-template-columns:1fr}}
        `;
        document.head.appendChild(st);
    }

    function cuTone(level) { return level === 2 ? 'var(--err)' : (level === 1 ? 'var(--warn)' : 'var(--ok)'); }
    function cuBarPct(v, level) {
        const pct = Math.max(0, Math.min(100, Number(v) || 0));
        return `<div class="cu-bar"><i style="width:${pct}%;background:${cuTone(level)}"></i></div>`;
    }

    async function checkup() {
        cuInjectStyle();
        A.modal({
            title: '系统体检', sub: 'CPU · 内存 · 磁盘 · 显卡 · 网络 资源检查与优化', icon: 'shield', width: 560,
            body: `<div class="cu-root">
                <div style="line-height:1.9">体检将采集：操作系统与运行时长、CPU 占用、内存、各磁盘剩余空间、显卡、网络速率与网关延迟、占用最高的进程、自启项与电源计划。</div>
                <div style="line-height:1.9;margin-top:6px">完成后给出评分与 HTML 报告，并列出可一键执行的优化项；不适合自动执行的项目会给出详细步骤与操作入口。</div>
                <div class="hint" style="margin-top:10px">全程在本机完成，约需 3 秒；SFC / DISM 等长任务会单独确认并后台执行。</div>
            </div>`,
            buttons: [
                { text: '关闭', onClick: c => c() },
                {
                    text: '开始体检', kind: 'primary',
                    onClick: async (close, btn) => {
                        btn.disabled = true; btn.textContent = '正在体检…';
                        try {
                            const r = await A.api('/api/checkup/run', {});
                            close();
                            showCheckupResult(r);
                        } catch (e) {
                            A.toast(e.message, 'err');
                            btn.disabled = false; btn.textContent = '开始体检';
                        }
                    }
                }
            ]
        });
    }

    function showCheckupResult(r) {
        cuInjectStyle();
        const m = A.modal({
            title: '系统体检报告', sub: '共检查 ' + r.total + ' 项 · ' + r.at, icon: 'shield', width: 1000,
            body: '<div class="cu-root" data-cu-host></div>',
            buttons: [
                { text: '关闭', onClick: c => c() },
                { text: '重新体检', onClick: (close) => { close(); setTimeout(checkup, 80); } },
                { text: '打开 HTML 报告', kind: 'primary', onClick: () => window.open(A.withKey('/api/checkup/report?name=' + encodeURIComponent(r.file)), '_blank') }
            ]
        });
        const root = A.$('[data-cu-host]', m.el);
        const mm = r.metrics || {};
        const tone = r.score >= 85 ? 'var(--ok)' : (r.score >= 65 ? 'var(--warn)' : 'var(--err)');
        const sysDisk = (mm.disks || []).filter(d => d.isSystem)[0];
        const net0 = (mm.net || [])[0];
        const cpu = mm.cpu || {}, mem = mm.mem || {};
        const memLevel = mem.load >= 90 ? 2 : (mem.load >= 75 ? 1 : 0);
        const cpuLevel = cpu.usage >= 85 ? 2 : (cpu.usage >= 70 ? 1 : 0);
        const diskLevel = sysDisk ? (sysDisk.freePct < 8 ? 2 : (sysDisk.freePct < 15 ? 1 : 0)) : 0;
        const pingLevel = net0 && net0.pingMs !== null && net0.pingMs !== undefined ? (net0.pingMs >= 100 ? 2 : (net0.pingMs >= 80 ? 1 : 0)) : 0;

        let html = `<div class="cu-hero">
                <div class="cu-score" style="color:${tone}">${r.score}</div>
                <div><b style="font-size:14px">健康评分（满分 100）</b>
                <div class="cu-tip" style="margin-top:3px">正常 ${r.good} · 注意 ${r.warn} · 异常 ${r.bad} · 报告文件 ${A.esc(r.file)}</div></div>
            </div>
            <div class="cu-kpis">
                <div class="cu-kpi"><span class="cu-tip">CPU 占用</span><b>${cpu.usage >= 0 ? cpu.usage + '%' : '—'}</b>${cuBarPct(cpu.usage >= 0 ? cpu.usage : 0, cpuLevel)}</div>
                <div class="cu-kpi"><span class="cu-tip">内存占用</span><b>${mem.load || 0}%</b>${cuBarPct(mem.load || 0, memLevel)}</div>
                <div class="cu-kpi"><span class="cu-tip">系统盘剩余</span><b>${sysDisk ? sysDisk.freePct + '%' : '—'}</b>${cuBarPct(sysDisk ? sysDisk.freePct : 0, diskLevel)}</div>
                <div class="cu-kpi"><span class="cu-tip">网关延迟</span><b>${net0 && net0.pingMs !== null && net0.pingMs !== undefined ? net0.pingMs + ' ms' : '—'}</b>${cuBarPct(net0 && net0.pingMs != null ? Math.min(100, net0.pingMs) : 0, pingLevel)}</div>
            </div>`;

        // 指标明细按分组
        const groups = {};
        (r.findings || []).forEach(f => { (groups[f.group] = groups[f.group] || []).push(f); });
        Object.keys(groups).forEach(g => {
            html += `<div class="cu-sec">${A.esc(g)}</div><div class="cu-find"><table>`;
            groups[g].forEach(f => {
                const cls = f.level === 2 ? 'r' : (f.level === 1 ? 'y' : 'g');
                html += `<tr><td style="width:26%"><span class="cu-dot ${cls}"></span>${A.esc(f.name)}</td>
                        <td style="width:30%">${A.esc(f.value)}</td>
                        <td class="cu-tip">${A.esc(f.tip)}</td></tr>`;
            });
            html += `</table></div>`;
        });

        // TOP 进程
        const tm = mm.topMem || [], tc = mm.topCpu || [];
        if (tm.length || tc.length) {
            html += `<div class="cu-sec">高占用进程 TOP5</div><div class="cu-tops">`;
            const table = (rows, key, unit) => `<div class="cu-find"><table><thead><tr><th>进程</th><th>PID</th><th>${unit}</th></tr></thead><tbody>` +
                rows.map(p => `<tr><td>${A.esc(p.name)}</td><td>${p.pid}</td><td>${p[key]}</td></tr>`).join('') + `</tbody></table></div>`;
            html += table(tm, 'memMB', '内存 MB') + table(tc, 'cpuPct', 'CPU %');
            html += `</div>`;
        }

        // 可执行优化
        const acts = (r.actions || []).filter(a => a.available);
        html += `<div class="cu-sec">可一键执行的优化（勾选后点下方按钮）</div>`;
        if (!acts.length) html += `<div class="cu-tip">当前没有需要自动执行的优化项。</div>`;
        acts.forEach(a => {
            html += `<label class="cu-act"><input type="checkbox" value="${A.esc(a.id)}">
                <div style="flex:1"><b>${A.esc(a.title)}</b><em>${A.esc(a.desc)}</em></div>
                ${a.needAdmin ? '<span class="cu-tag admin">需管理员</span>' : '<span class="cu-tag">本机执行</span>'}</label>`;
        });
        html += `<div style="display:flex;gap:8px;align-items:center;margin:4px 0 0">
                <button class="btn sm" data-cu-all>全选</button>
                <button class="btn sm" data-cu-none>全不选</button>
                <div style="flex:1"></div>
                <button class="btn primary" data-cu-exec>执行所选优化</button></div>
            <div class="cu-log" data-cu-log><span class="cu-tip">勾选优化项后点「执行所选优化」，进度与结果显示在这里。</span></div>
            <div class="cu-result" data-cu-result></div>`;

        // 建议
        const adv = r.advice || [];
        if (adv.length) {
            html += `<div class="cu-sec">详细优化建议（需人工操作）</div>`;
            adv.forEach(a => {
                html += `<div class="cu-adv"><b>${A.esc(a.title)}</b><div class="why">${A.esc(a.why)}</div><ol>` +
                    (a.steps || []).map(s => `<li>${A.esc(s)}</li>`).join('') + `</ol>`;
                if (a.entry) {
                    html += `<button class="btn sm" data-entry="1" data-type="${A.esc(a.entry.type)}" data-key="${A.esc(a.entry.key || '')}" data-module="${A.esc(a.entry.module || '')}">`;
                    html += a.entry.type === 'goto' ? '前往对应模块' : '打开对应系统工具';
                    html += `</button>`;
                }
                html += `</div>`;
            });
        }
        root.innerHTML = html;

        const boxes = () => A.$$('.cu-act input', root);
        A.$('[data-cu-all]', root).addEventListener('click', () => boxes().forEach(x => x.checked = true));
        A.$('[data-cu-none]', root).addEventListener('click', () => boxes().forEach(x => x.checked = false));

        A.$$('[data-entry]', root).forEach(btn => {
            btn.addEventListener('click', async () => {
                const type = btn.dataset.type, key = btn.dataset.key, mod = btn.dataset.module;
                try {
                    if (type === 'goto') { m.close(); A.goto(mod); }
                    else { await A.api('/api/action/run', { action: key }); A.toast('已打开系统工具', 'ok'); }
                } catch (e) { A.toast(e.message, 'err'); }
            });
        });

        const execBtn = A.$('[data-cu-exec]', root);
        const logBox = A.$('[data-cu-log]', root);
        const resultBox = A.$('[data-cu-result]', root);
        execBtn.addEventListener('click', async () => {
            const ids = boxes().filter(x => x.checked).map(x => x.value);
            if (!ids.length) { A.toast('请勾选至少一个优化项', 'err'); return; }
            if (ids.some(x => x === 'sfc-dism' || x === 'trim' || x === 'hibernate-off')) {
                const ok = await A.confirm('执行确认', '所选项目包含耗时较长（TRIM / SFC / DISM）或影响较大（关闭休眠）的操作，确定继续吗？\r\n\r\n' + ids.map(id => (acts.find(a => a.id === id) || {}).title || id).join('、'));
                if (!ok) return;
            }
            execBtn.disabled = true;
            resultBox.style.display = 'none';
            logBox.innerHTML = '';
            try {
                const t = await A.api('/api/checkup/optimize', { actions: ids });
                A.watchTask(t.id, {
                    onState(st) {
                        execBtn.textContent = (st.stage || st.state) + ' · ' + (st.progress || 0) + '%';
                    },
                    onLogs(logs) {
                        logBox.innerHTML = logs.map(l => `<span class="ln ${A.esc(l.level || 'info')}"><span class="t">${A.esc(l.t || '')}</span>${A.esc(l.text || '')}</span>`).join('');
                        logBox.scrollTop = logBox.scrollHeight;
                    },
                    onDone(st) {
                        execBtn.disabled = false;
                        execBtn.textContent = '再次执行所选优化';
                        if (st.state === 'error') {
                            resultBox.style.display = 'block';
                            resultBox.style.color = 'var(--err)';
                            resultBox.textContent = '优化任务失败：' + (st.stage || '未知错误');
                            A.toast('优化失败：' + (st.stage || ''), 'err');
                            return;
                        }
                        const res = (st.result && st.result.results) || [];
                        const failed = res.filter(x => !x.ok);
                        resultBox.style.display = 'block';
                        resultBox.style.color = failed.length ? 'var(--warn)' : 'var(--ok)';
                        resultBox.innerHTML = res.map(x => `· <b>${A.esc(x.id)}</b>：${A.esc(x.detail || (x.ok ? '已完成' : '未成功'))}`).join('<br>');
                        A.toast(failed.length ? ('优化完成，' + failed.length + ' 项未成功，请看日志') : '所选优化已完成', failed.length ? 'err' : 'ok');
                    }
                });
            } catch (e) {
                execBtn.disabled = false;
                execBtn.textContent = '执行所选优化';
                A.toast(e.message, 'err');
            }
        });
    }


    /* ── 任务中心 ─────────────────────────────── */
    function taskCenter() {
        const body = A.h('<div style="display:flex;flex-direction:column;gap:8px;height:380px"></div>');
        const host = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
        body.appendChild(host);
        const info = A.h('<div class="hint"></div>');
        body.appendChild(info);

        let tableApi = null;
        let alive = true;

        async function load() {
            if (!alive) return;
            try {
                const r = await A.api('/api/task/list');
                const rows = (r.items || []).map(t => ({
                    title: t.title, kind: t.kind, state: t.state, progress: t.progress,
                    stage: t.stage, startedAt: t.startedAt, finishedAt: t.finishedAt
                }));
                if (!tableApi) {
                    tableApi = A.table(host, {
                        id: 'tools.tasks', flex: true, rowKey: 'startedAt',
                        empty: '还没有任务记录。执行日志采集、驱动导出、系统修复后会出现在这里。',
                        columns: [
                            { key: 'startedAt', label: '开始时间', width: 150, render: r2 => esc(A.fmtTime(r2.startedAt)) },
                            { key: 'title', label: '任务', width: 240 },
                            { key: 'kind', label: '类型', width: 110, render: r2 => `<span class="badge line">${esc(r2.kind || '')}</span>` },
                            {
                                key: 'state', label: '状态', width: 96, render: r2 => {
                                    const s = r2.state;
                                    const cls = s === 'success' ? 'ok' : (s === 'failed' || s === 'error' ? 'err' : (s === 'running' ? 'warn' : 'line'));
                                    const txt = s === 'success' ? '成功' : (s === 'failed' ? '失败' : (s === 'running' ? '进行中' : (s === 'queued' ? '排队中' : s)));
                                    return `<span class="badge ${cls}">${esc(txt)}</span>`;
                                }
                            },
                            { key: 'progress', label: '进度', width: 80, align: 'right', render: r2 => (r2.progress || 0) + '%' },
                            { key: 'stage', label: '当前阶段 / 结果', width: 240, render: r2 => esc(r2.stage || '') }
                        ]
                    });
                }
                tableApi.setRows(rows);
                info.textContent = '进行中 ' + (r.running || 0) + ' 个 · 共 ' + rows.length + ' 条记录（每 3 秒自动刷新）';
            } catch (e) {
                info.textContent = e.message;
            }
        }

        load();
        const timer = setInterval(load, 3000);

        const m = A.modal({
            title: '任务中心', sub: '日志采集 / 驱动导出与还原 / 系统修复等长任务的进度与历史',
            icon: 'list', width: 900,
            body: body,
            buttons: [
                {
                    text: '清空历史', onClick: async (close) => {
                        const ok = await A.confirm('清空任务历史', '只清理已结束的任务记录，正在跑的任务不受影响。');
                        if (!ok) return;
                        try {
                            const r = await A.api('/api/task/clear', {});
                            A.toast('已清理 ' + r.cleared + ' 条任务记录', 'ok');
                        } catch (e) { A.toast(e.message, 'err'); }
                    }
                },
                { text: '关闭', kind: 'primary', onClick: c => c() }
            ],
            onClose: () => { alive = false; clearInterval(timer); }
        });
        return m;
    }

    /* ── 操作审计（可选按模块过滤，系统修复即「修复记录」）── */
    function audit(cat) {
        const body = A.h('<div style="display:flex;flex-direction:column;gap:8px;height:420px"></div>');
        const bar = A.h(`<div style="display:flex;gap:8px;align-items:center">
            <input class="input" id="auditQ" placeholder="搜索操作 / 对象 / 详情…" style="width:240px">
            <select class="input" id="auditCat" style="width:150px"></select>
            <div class="grow" style="flex:1"></div>
            <span class="hint" id="auditCount"></span>
        </div>`);
        const host = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
        body.appendChild(bar);
        body.appendChild(host);

        let tableApi = null;
        const q = A.$('#auditQ', bar);
        const sel = A.$('#auditCat', bar);

        async function load() {
            try {
                const r = await A.api('/api/audit/list?cat=' + encodeURIComponent(sel.value === '__all' ? '' : sel.value) +
                    '&q=' + encodeURIComponent(q.value.trim()));
                if (!tableApi) {
                    tableApi = A.table(host, {
                        id: 'tools.audit', flex: true, rowKey: 'time',
                        empty: cat ? '还没有该模块的执行记录。' : '还没有审计记录。删除共享、用户组、驱动、注册表等操作会自动留痕。',
                        columns: [
                            { key: 'time', label: '时间', width: 150 },
                            { key: 'cat', label: '大类', width: 90, render: x => `<span class="badge line">${esc(x.cat)}</span>` },
                            { key: 'action', label: '操作', width: 160 },
                            { key: 'target', label: '对象', width: 220 },
                            {
                                key: 'result', label: '结果', width: 70, render: x => x.result === '成功'
                                    ? '<span class="badge ok">成功</span>' : '<span class="badge err">失败</span>'
                            },
                            { key: 'detail', label: '详情', width: 260, render: x => esc(x.detail || '') }
                        ]
                    });
                }
                tableApi.setRows(r.items || []);
                A.$('#auditCount', bar).textContent = '共 ' + r.total + ' 条';

                if (sel.options.length === 0) {
                    const cats = r.cats || [];
                    sel.innerHTML = `<option value="__all">全部分类</option>` + cats.map(c => `<option value="${esc(c)}">${esc(c)}</option>`).join('');
                    if (cat) sel.value = cat;
                }
            } catch (e) { A.toast(e.message, 'err'); }
        }

        sel.addEventListener('change', () => { tableApi = null; host.innerHTML = ''; load(); });
        let t = null;
        q.addEventListener('input', () => {
            if (t) clearTimeout(t);
            t = setTimeout(() => { tableApi = null; host.innerHTML = ''; load(); }, 260);
        });
        load();

        return A.modal({
            title: cat ? (cat + '记录') : '操作审计',
            sub: cat ? '每次执行的项目、结果与耗时，可导出交接' : '删除共享 / 用户组 / 驱动 / 注册表等高风险操作统一留痕',
            icon: 'log', width: 1000,
            body: body,
            buttons: [
                { text: '导出 CSV', onClick: () => { window.open(A.withKey('/api/audit/export'), '_blank'); } },
                {
                    text: '清空记录', onClick: async () => {
                        const ok = await A.confirm('清空审计记录', '清空后不可恢复，确定继续吗？');
                        if (!ok) return;
                        try {
                            await A.api('/api/audit/clear', {});
                            tableApi = null; host.innerHTML = ''; load();
                            A.toast('审计记录已清空', 'ok');
                        } catch (e) { A.toast(e.message, 'err'); }
                    }
                },
                { text: '关闭', kind: 'primary', onClick: c => c() }
            ]
        });
    }

    /* ── 配置导入导出 ─────────────────────────── */
    function configBundle() {
        const body = A.h('<div style="display:flex;flex-direction:column;gap:10px"></div>');
        const listHost = A.h('<div></div>');
        const tip = A.h('<div class="hint"></div>');
        body.appendChild(listHost);
        body.appendChild(tip);

        async function load() {
            try {
                const r = await A.api('/api/config/info');
                listHost.innerHTML = (r.items || []).map(i => `
                    <div style="display:flex;justify-content:space-between;padding:6px 2px;border-bottom:1px solid var(--line)">
                        <span class="mono" style="font-size:12px">${esc(i.name)}</span>
                        <span class="hint">${i.exists ? A.fmtBytes(i.size) : '不存在'}</span>
                    </div>`).join('') || '<div class="hint">没有可打包的配置</div>';
                tip.textContent = '项目根目录：' + (r.root || '');
            } catch (e) { tip.textContent = e.message; }
        }
        load();

        return A.modal({
            title: '配置导入导出', sub: '收藏 / IP 台账 / USB 白名单 / hosts 方案 打包成 .opsconfig',
            icon: 'save', width: 620,
            body: body,
            buttons: [
                {
                    text: '导出配置包', kind: 'primary', onClick: async () => {
                        try {
                            A.toast('正在打包…', 'ok');
                            window.open(A.withKey('/api/config/export'), '_blank');
                        } catch (e) { A.toast(e.message, 'err'); }
                    }
                },
                {
                    text: '导入配置包…', onClick: async (close) => {
                        try {
                            const p = await A.pickPath({ mode: 'file', title: '选择 .opsconfig 配置包', start: 'D:\\' });
                            if (!p) return;
                            const ok = await A.confirm('导入配置', '将用该配置包覆盖本机 data 下的配置文件，覆盖前会自动备份。是否继续？');
                            if (!ok) return;
                            const r = await A.api('/api/config/import', { path: p });
                            A.toast('已导入 ' + r.imported + ' 个文件，原配置备份在 ' + r.backup, 'ok');
                            load();
                        } catch (e) { A.toast(e.message, 'err'); }
                    }
                },
                { text: '关闭', kind: 'primary', onClick: c => c() }
            ]
        });
    }

    A.tools = { checkup: checkup, tasks: taskCenter, audit: audit, config: configBundle, configBundle: configBundle };
})();