/* ═══════════════════════════════════════════════════════════
   电源管理 Power（v11.0 新增）
   电源计划 / 睡眠能力 / 电源动作 / 超时与高级设置 / 电池健康
   ═══════════════════════════════════════════════════════════ */
(function () {
    const A = App;
    const STYLE_ID = 'pw-style';

    if (!document.getElementById(STYLE_ID)) {
        const st = document.createElement('style');
        st.id = STYLE_ID;
        st.textContent = `
.pw-grid{display:grid;grid-template-columns:1fr 1fr;gap:12px;align-items:start}
.pw-card h4{margin:0 0 10px;font-size:12.5px;color:var(--text);display:flex;align-items:center;gap:8px;flex-wrap:wrap}
.pw-cur{display:flex;align-items:center;gap:12px;flex-wrap:wrap;margin-bottom:12px}
.pw-cur .pw-name{font-size:17px;font-weight:700;color:var(--primary-d)}
.pw-cur .pw-guid{font-size:10.5px;color:var(--sub)}
.pw-plans{display:flex;gap:8px;flex-wrap:wrap}
.pw-plan{height:32px;padding:0 14px;border-radius:8px;border:1px solid var(--line);background:var(--card);color:var(--ink-2);font-size:12.5px;cursor:pointer;display:inline-flex;align-items:center;gap:6px}
.pw-plan:hover{border-color:var(--card-hover-line)}
.pw-plan.active{background:var(--sel);border-color:var(--field-line);color:var(--primary-d);font-weight:700}
.pw-schemes{margin-top:10px;display:flex;gap:7px;flex-wrap:wrap;align-items:center}
.pw-scheme{font-size:11.5px;padding:4px 10px;border-radius:999px;border:1px solid var(--line);background:var(--soft-bg);color:var(--ink-2);cursor:pointer}
.pw-scheme.active{background:var(--ok-bg);border-color:var(--ok-line);color:var(--ok-text)}
.pw-actions{display:grid;grid-template-columns:repeat(4,1fr);gap:9px}
.pw-act{display:flex;flex-direction:column;align-items:center;gap:7px;padding:14px 6px;border:1px solid var(--line);border-radius:10px;background:var(--soft-bg);cursor:pointer;color:var(--text);font-size:12px}
.pw-act:hover{border-color:var(--card-hover-line);background:var(--card-hover-bg)}
.pw-act.danger{color:var(--err-text)}
.pw-act.danger:hover{border-color:var(--err-line);background:var(--err-bg)}
.pw-act svg{width:20px;height:20px}
.pw-states{display:flex;flex-direction:column;gap:6px}
.pw-state{display:flex;align-items:center;gap:8px;font-size:12px;color:var(--ink-2);padding:6px 9px;border-radius:7px;background:var(--soft-bg);border:1px solid var(--line-soft)}
.pw-dot{width:8px;height:8px;border-radius:50%;flex:0 0 auto}
.pw-dot.ok{background:var(--ok)}
.pw-dot.no{background:var(--sub);opacity:.55}
.pw-form{display:grid;grid-template-columns:1fr 1fr;gap:10px 14px}
.pw-field{display:flex;flex-direction:column;gap:5px}
.pw-field > span{font-size:11.5px;color:var(--sub)}
.pw-field .input,.pw-field .select{height:32px}
.pw-checks{display:flex;gap:22px;flex-wrap:wrap;margin:12px 0 4px}
.pw-save-row{display:flex;align-items:center;gap:12px;margin-top:12px;flex-wrap:wrap}
.pw-results{margin-top:10px;display:flex;flex-direction:column;gap:4px;font-size:11.5px}
.pw-batt{display:flex;align-items:center;gap:18px;flex-wrap:wrap}
.pw-ring{width:96px;height:96px;border-radius:50%;display:flex;align-items:center;justify-content:center;flex-direction:column;
  background:conic-gradient(var(--ok) var(--pct,0%), var(--line-soft) 0);flex:0 0 auto}
.pw-ring i{width:74px;height:74px;border-radius:50%;background:var(--card);display:flex;flex-direction:column;align-items:center;justify-content:center;font-style:normal}
.pw-ring b{font-size:18px;color:var(--text)}
.pw-ring span{font-size:10px;color:var(--sub)}
.pw-batt-info{flex:1;min-width:220px;display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:8px}
.pw-kv{border:1px solid var(--line-soft);background:var(--soft-bg);border-radius:8px;padding:8px 11px}
.pw-kv .k{font-size:10.5px;color:var(--sub)}
.pw-kv .v{font-size:14px;font-weight:700;color:var(--text);margin-top:2px}
.pw-hint{font-size:11px;color:var(--sub);line-height:1.7}
.pw-unsupported{opacity:.6}
@media (max-width:980px){.pw-grid{grid-template-columns:1fr}}
@media (max-width:560px){.pw-actions{grid-template-columns:repeat(2,1fr)}.pw-form{grid-template-columns:1fr}}
`;
        document.head.appendChild(st);
    }

    const PLANS = [
        { key: 'balanced', name: '平衡', guid: '381b4222-f694-41f0-9685-ff5bb260df2e' },
        { key: 'high', name: '高性能', guid: '8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c' },
        { key: 'powerSaver', name: '节能', guid: 'a1841308-3541-4fab-bc81-f71556f20b4a' },
        { key: 'ultimate', name: '卓越性能', guid: 'e9a42b02-d5df-448d-aa00-03f14749eb61' }
    ];

    const LID_OPTS = [
        { v: 0, label: '不操作' }, { v: 1, label: '睡眠' }, { v: 2, label: '休眠' }, { v: 3, label: '关机' }
    ];
    const WIFI_OPTS = [
        { v: 0, label: '最高性能' }, { v: 1, label: '低节能' }, { v: 2, label: '中等节能' }, { v: 3, label: '最大节能' }
    ];
    const PCIE_OPTS = [
        { v: 0, label: '关闭节能' }, { v: 1, label: '中等节能' }, { v: 2, label: '最大节能' }
    ];

    A.register({
        id: 'power',
        name: '电源管理',
        en: 'Power Manager · 电源计划 / 睡眠休眠 / 超时与合盖 / 电池健康',
        icon: 'power',

        async render(host) {
            const p = A.page(host, {
                title: '电源管理',
                sub: '切换电源计划、执行睡眠/休眠/关机重启、调整超时与合盖动作、查看电池健康；设置立即生效',
                actions: [{ text: '刷新状态', icon: 'refresh', onClick: () => loadStatus(true) }]
            });

            const wrap = A.h('<div id="pwWrap" class="pw-grid"></div>');
            p.body.appendChild(wrap);

            const planCard = A.h(`<div class="card pw-card" style="grid-column:1/-1"><h4>当前电源计划 <span class="badge line" id="pwAdmin"></span></h4><div id="pwPlan"></div></div>`);
            const sleepCard = A.h(`<div class="card pw-card"><h4>睡眠能力与休眠</h4><div id="pwSleep"></div></div>`);
            const actionCard = A.h(`<div class="card pw-card"><h4>电源动作</h4><div class="pw-actions" id="pwActions"></div><div class="pw-hint" style="margin-top:9px">网页仅触发本机系统动作；关机/重启有 30 秒倒计时，可在本机运行 shutdown /a 取消。</div></div>`);
            const setCard = A.h(`<div class="card pw-card" style="grid-column:1/-1"><h4>电源设置（当前计划，立即生效）</h4><div id="pwFormHost"></div></div>`);
            const battCard = A.h(`<div class="card pw-card" style="grid-column:1/-1"><h4>电池状态</h4><div id="pwBattery"></div></div>`);
            wrap.appendChild(planCard);
            wrap.appendChild(sleepCard);
            wrap.appendChild(actionCard);
            wrap.appendChild(setCard);
            wrap.appendChild(battCard);

            const $plan = A.$('#pwPlan', planCard);
            const $admin = A.$('#pwAdmin', planCard);
            const $sleep = A.$('#pwSleep', sleepCard);
            const $actions = A.$('#pwActions', actionCard);
            const $formHost = A.$('#pwFormHost', setCard);
            const $battery = A.$('#pwBattery', battCard);

            let status = null;

            /* ── 计划 ── */
            function renderPlan() {
                if (!status) { $plan.innerHTML = '<div class="empty">状态加载中…</div>'; return; }
                const cur = status.activeScheme || { name: '未知', guid: '' };
                const curGuid = (cur.guid || '').toLowerCase();
                const isUltimate = /卓越|Ultimate/i.test(cur.name || '');
                const btns = PLANS.map(pl => {
                    const active = curGuid === pl.guid || (pl.key === 'ultimate' && isUltimate);
                    return `<button class="pw-plan${active ? ' active' : ''}" data-plan="${pl.key}">${A.esc(pl.name)}</button>`;
                }).join('');
                const schemes = (status.schemes || []).map(s =>
                    `<button class="pw-scheme${s.active ? ' active' : ''}" data-guid="${A.esc(s.guid)}">${A.esc(s.name)}${s.active ? ' · 当前' : ''}</button>`
                ).join('');
                $plan.innerHTML = `
                    <div class="pw-cur">
                        <span class="pw-name">${A.esc(cur.name || '未知计划')}</span>
                        <span class="pw-guid mono">${A.esc(cur.guid || '')}</span>
                    </div>
                    <div class="pw-plans">${btns}</div>
                    <div class="pw-schemes"><span class="pw-hint">全部方案：</span>${schemes}</div>`;
                A.$$('.pw-plan', $plan).forEach(b => b.addEventListener('click', () => switchPlan(b.dataset.plan)));
                A.$$('.pw-scheme', $plan).forEach(b => b.addEventListener('click', () => switchPlan(b.dataset.guid)));
                $admin.textContent = status.admin ? '管理员权限' : '普通权限（部分设置可能失败）';
                $admin.className = 'badge ' + (status.admin ? 'ok' : 'warn');
            }

            async function switchPlan(plan) {
                try {
                    const r = await A.api('/api/power/plan', { plan });
                    status = r.status;
                    renderAll();
                    A.toast('已切换电源计划：' + r.name, 'ok');
                } catch (e) { A.toast(e.message, 'err'); }
            }

            /* ── 睡眠能力 ── */
            function renderSleep() {
                if (!status) return;
                const states = status.sleepStates || [];
                const rows = states.length ? states.map(s => {
                    const ok = s.indexOf('可用') >= 0 && s.indexOf('不可用') < 0;
                    return `<div class="pw-state"><span class="pw-dot ${ok ? 'ok' : 'no'}"></span><span>${A.esc(s)}</span></div>`;
                }).join('') : '<div class="pw-hint">未解析到 powercfg /a 输出</div>';
                const hiber = status.hibernateEnabled
                    ? `<span class="badge ok">休眠已开启 · ${A.fmtBytes(status.hiberfilSize || 0)}</span>`
                    : '<span class="badge warn">休眠已关闭</span>';
                const fs = status.fastStartup ? '<span class="badge ok">快速启动开启</span>' : '<span class="badge line">快速启动关闭</span>';
                $sleep.innerHTML = `<div class="pw-states">${rows}</div>
                    <div class="pw-checks" style="margin-bottom:0">${hiber}${fs}</div>
                    <div class="pw-hint" style="margin-top:8px">休眠文件大小约为物理内存的一部分；关闭休眠会同时关闭快速启动。</div>`;
            }

            /* ── 动作 ── */
            function renderActions() {
                const acts = [
                    { key: 'sleep', name: '睡眠', icon: 'moon', danger: false },
                    { key: 'hibernate', name: '休眠', icon: 'clock', danger: false },
                    { key: 'shutdown', name: '关机', icon: 'power', danger: true },
                    { key: 'restart', name: '重启', icon: 'refresh', danger: true }
                ];
                $actions.innerHTML = acts.map(a =>
                    `<button class="pw-act${a.danger ? ' danger' : ''}" data-act="${a.key}">${A.icon(a.icon, 20)}<span>${a.name}</span></button>`
                ).join('');
                A.$$('.pw-act', $actions).forEach(b => b.addEventListener('click', () => doAction(b.dataset.act)));
            }

            async function doAction(action) {
                if (action === 'shutdown' || action === 'restart') {
                    const yes = await A.confirm(
                        action === 'shutdown' ? '确认关机？' : '确认重启？',
                        (action === 'shutdown'
                            ? '网页将触发<b>本机关机</b>，系统会在 <b>30 秒倒计时</b>后关闭所有程序。<br>如需取消，请立即在本机命令行执行 <span class="mono">shutdown /a</span>。'
                            : '网页将触发<b>本机重启</b>，系统会在 <b>30 秒倒计时</b>后重启。<br>如需取消，请立即在本机命令行执行 <span class="mono">shutdown /a</span>。') +
                        '<br><br>请先保存正在进行的工作。',
                        { danger: true, okText: action === 'shutdown' ? '确认关机' : '确认重启' }
                    );
                    if (!yes) return;
                }
                try {
                    const r = await A.api('/api/power/action', { action, confirm: true });
                    A.toast(r.message || '指令已下发', 'ok');
                    if (action === 'sleep' || action === 'hibernate') {
                        setTimeout(() => loadStatus(false).catch(() => {}), 2500);
                    }
                } catch (e) { A.toast(e.message, 'err'); }
            }

            /* ── 设置表单 ── */
            function numField(key, label, value, hint) {
                const disabled = value === null || value === undefined;
                return `<label class="pw-field">
                    <span>${label}</span>
                    <input class="input" type="number" min="0" step="1" data-k="${key}" value="${disabled ? '' : value}" ${disabled ? 'disabled placeholder="本机不支持"' : ''}>
                    <em class="pw-hint" style="font-style:normal">${hint}</em>
                </label>`;
            }

            function selectField(key, label, value, opts, hint) {
                const disabled = value === null || value === undefined;
                const options = opts.map(o =>
                    `<option value="${o.v}" ${!disabled && Number(value) === o.v ? 'selected' : ''}>${A.esc(o.label)}</option>`
                ).join('');
                return `<label class="pw-field">
                    <span>${label}</span>
                    <select class="select" data-k="${key}" ${disabled ? 'disabled' : ''}>
                        ${disabled ? '<option value="">本机不支持</option>' : ''}
                        ${options}
                    </select>
                    <em class="pw-hint" style="font-style:normal">${hint}</em>
                </label>`;
            }

            function renderForm() {
                if (!status) { $formHost.innerHTML = '<div class="empty">状态加载中…</div>'; return; }
                const s = status;
                $formHost.innerHTML = `
                    <div class="pw-form">
                        ${numField('monitorAc', '关闭显示器 · 接通电源（分钟）', s.monitorAc, '0 表示从不关闭')}
                        ${numField('monitorDc', '关闭显示器 · 电池（分钟）', s.monitorDc, '0 表示从不关闭')}
                        ${numField('sleepAc', '计算机睡眠 · 接通电源（分钟）', s.sleepAc, '0 表示从不睡眠')}
                        ${numField('sleepDc', '计算机睡眠 · 电池（分钟）', s.sleepDc, '0 表示从不睡眠')}
                        ${numField('diskAc', '关闭硬盘 · 接通电源（分钟）', s.diskAc, '0 表示从不关闭；SSD 影响较小')}
                        ${numField('diskDc', '关闭硬盘 · 电池（分钟）', s.diskDc, '0 表示从不关闭；SSD 影响较小')}
                        ${selectField('lidAc', '合盖动作 · 接通电源', s.lidAc, LID_OPTS, '笔记本合盖时；台式机通常不支持')}
                        ${selectField('lidDc', '合盖动作 · 电池', s.lidDc, LID_OPTS, '笔记本合盖时；台式机通常不支持')}
                        ${selectField('wireless', '无线适配器节能模式', s.wireless, WIFI_OPTS, '接通电源时的无线节能策略')}
                        ${selectField('pcie', 'PCIe 链接状态电源管理', s.pcie, PCIE_OPTS, 'ASPM 节能，部分机型不支持')}
                    </div>
                    <div class="pw-checks">
                        <label class="check"><input type="checkbox" data-k="hibernate" ${s.hibernateEnabled ? 'checked' : ''}> 启用休眠（hiberfil.sys）</label>
                        <label class="check"><input type="checkbox" data-k="fastStartup" ${s.fastStartup ? 'checked' : ''}> 启用快速启动</label>
                        <label class="check"><input type="checkbox" data-k="consoleLock" ${s.consoleLock ? 'checked' : ''}> 唤醒后需要密码（睡眠/休眠唤醒时登录）</label>
                    </div>
                    <div class="pw-save-row">
                        <button class="btn primary" id="pwSave">保存设置</button>
                        <span class="pw-hint">通过 powercfg 立即写入当前电源计划，无需重启；部分高级项需要管理员权限。</span>
                    </div>
                    <div class="pw-results" id="pwResults"></div>`;
                A.$('#pwSave', $formHost).addEventListener('click', saveSettings);
            }

            async function saveSettings() {
                const settings = {};
                A.$$('[data-k]', $formHost).forEach(el => {
                    const k = el.dataset.k;
                    if (el.type === 'checkbox') settings[k] = el.checked;
                    else if (el.tagName === 'SELECT') settings[k] = Number(el.value);
                    else {
                        if (el.value === '') return;
                        settings[k] = Math.max(0, Number(el.value) || 0);
                    }
                });
                if (!Object.keys(settings).length) { A.toast('没有可保存的设置', 'err'); return; }
                const btn = A.$('#pwSave', $formHost);
                btn.disabled = true;
                try {
                    const r = await A.api('/api/power/settings', { settings });
                    status = r.status || status;
                    renderAll();
                    const box = A.$('#pwResults', $formHost);
                    if (box && r.results) {
                        box.innerHTML = r.results.map(x =>
                            `<div class="pw-state"><span class="pw-dot ${x.ok ? 'ok' : 'no'}"></span><span>${A.esc(x.message || x.key)}</span></div>`
                        ).join('');
                    }
                    A.toast(r.ok ? '电源设置已保存并生效' : '部分设置未能保存，请看结果列表', r.ok ? 'ok' : 'warn');
                } catch (e) {
                    A.toast(e.message, 'err');
                } finally {
                    btn.disabled = false;
                }
            }

            /* ── 电池 ── */
            function renderBattery() {
                if (!status) return;
                const b = status.battery || { present: false };
                if (!b.present) {
                    $battery.innerHTML = `<div class="empty" style="padding:18px 6px">
                        ${A.icon('power', 22)}&nbsp; 未检测到电池（台式机、虚拟机或电池驱动不可用），电源计划与超时设置仍可正常使用。
                    </div>`;
                    return;
                }
                const pct = b.chargePercent === null || b.chargePercent === undefined ? 0 : Math.max(0, Math.min(100, b.chargePercent));
                const hp = b.healthPercent;
                const cap = (v) => v ? A.fmtBytes(v * 1000) : '—';
                $battery.innerHTML = `
                    <div class="pw-batt">
                        <div class="pw-ring" style="--pct:${pct}%">
                            <i><b>${b.chargePercent === null ? '—' : pct + '%'}</b><span>电量</span></i>
                        </div>
                        <div class="pw-batt-info">
                            <div class="pw-kv"><div class="k">状态</div><div class="v" style="font-size:13px">${A.esc(b.status || '未知')}</div></div>
                            <div class="pw-kv"><div class="k">电池型号</div><div class="v" style="font-size:13px">${A.esc(b.name || '—')}</div></div>
                            <div class="pw-kv"><div class="k">设计容量</div><div class="v">${cap(b.designCapacity)}</div></div>
                            <div class="pw-kv"><div class="k">满充容量</div><div class="v">${cap(b.fullChargedCapacity || b.mappedCapacity)}</div></div>
                            <div class="pw-kv"><div class="k">健康度</div><div class="v" style="color:${hp && hp < 70 ? 'var(--err-text)' : 'var(--ok-text)'}">${hp === null || hp === undefined ? '—' : hp + '%'}</div></div>
                        </div>
                    </div>
                    <div class="pw-hint" style="margin-top:10px">容量来自 root\\wmi 电池静态数据与满充容量（mWh）；健康度 = 满充容量 / 设计容量，低于 70% 通常建议更换电池。</div>`;
            }

            function renderAll() {
                renderPlan();
                renderSleep();
                renderForm();
                renderBattery();
            }

            async function loadStatus(silent) {
                try {
                    status = await A.api('/api/power/status');
                    renderAll();
                    if (!silent) A.toast('电源状态已刷新');
                } catch (e) {
                    $plan.innerHTML = '<div class="notice err">电源状态读取失败：' + A.esc(e.message) + '</div>';
                    if (!silent) A.toast(e.message, 'err');
                }
            }

            renderActions();
            loadStatus(true);
        }
    });
})();
