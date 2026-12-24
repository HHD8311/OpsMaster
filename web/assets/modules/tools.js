/* 运维工具：一键体检 / 任务中心 / 操作审计 / 配置导入导出
   —— 与 exe 首页「运维工具」四块入口一一对应 */
(function () {
    const A = App;
    const esc = A.esc;

    /* ── 一键体检 ─────────────────────────────── */
    async function checkup() {
        const btn = { text: '开始体检', kind: 'primary' };
        const m = A.modal({
            title: '一键体检', sub: '共享 / 打印 / USB / 网络 / 日志 / 驱动 / 磁盘 串行自检',
            icon: 'shield', width: 560,
            body: `<div style="line-height:1.9;font-size:12.5px">
                体检会依次检查：管理员权限、共享服务、共享数量、打印服务、打印机数量、USB 白名单、
                默认网关连通性、日志采集情况、驱动备份、磁盘剩余空间。<br><br>
                <span class="hint">完成后会给出评分，可一键打开 HTML 报告，同时记入操作审计。</span>
                <div class="hint" id="checkupTip" style="margin-top:10px"></div></div>`,
            buttons: [
                { text: '关闭', onClick: c => c() },
                {
                    text: btn.text, kind: 'primary', onClick: async (close, b, dlg) => {
                        const tip = A.$('#checkupTip', dlg);
                        tip.textContent = '正在检查，请稍候…';
                        b.disabled = true;
                        try {
                            const r = await A.api('/api/checkup/run', {});
                            tip.textContent = '';
                            close();
                            A.toast('体检完成：' + r.score + ' 分（异常 ' + r.bad + ' 项 / 注意 ' + r.warn + ' 项）',
                                r.bad > 0 ? 'err' : 'ok');
                            // v10.6：报告不再用 window.open 异步弹窗（会被浏览器拦截，看起来像“体检失效”），
                            //        改为在结果窗口里点按钮打开（用户点击不会被拦）
                            const url = A.withKey('/api/checkup/report?name=' + encodeURIComponent(r.file));
                            const tone = r.score >= 85 ? 'var(--ok)' : (r.score >= 65 ? 'var(--warn)' : 'var(--err)');
                            A.modal({
                                title: '体检完成', sub: '共检查 ' + r.total + ' 项', icon: 'shield', width: 460,
                                body: `<div style="text-align:center;padding:6px 0 2px">
                                    <div style="font-size:40px;font-weight:700;line-height:1.1;color:${tone}">${r.score}<span style="font-size:14px;color:var(--sub);font-weight:400"> / 100</span></div>
                                    <div class="hint" style="margin-top:2px">健康评分</div>
                                    <div style="display:flex;gap:10px;margin-top:14px">
                                        <div style="flex:1;background:var(--card-2);border:1px solid var(--line);border-radius:10px;padding:10px 12px"><span class="hint">正常</span><b style="display:block;font-size:20px;color:var(--ok)">${r.good}</b></div>
                                        <div style="flex:1;background:var(--card-2);border:1px solid var(--line);border-radius:10px;padding:10px 12px"><span class="hint">注意</span><b style="display:block;font-size:20px;color:var(--warn)">${r.warn}</b></div>
                                        <div style="flex:1;background:var(--card-2);border:1px solid var(--line);border-radius:10px;padding:10px 12px"><span class="hint">异常</span><b style="display:block;font-size:20px;color:var(--err)">${r.bad}</b></div>
                                    </div>
                                    <div class="hint" style="margin-top:12px">报告已生成，点「打开体检报告」查看明细。</div></div>`,
                                buttons: [
                                    { text: '关闭', onClick: c => c() },
                                    { text: '打开体检报告', kind: 'primary', onClick: () => window.open(url, '_blank') }
                                ]
                            });
                        } catch (e) {
                            tip.textContent = '';
                            A.toast(e.message, 'err');
                        } finally { b.disabled = false; }
                    }
                }
            ]
        });
        return m;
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
