/* 网络管家 NetPilot */
(function () {
    const A = App;

    const DNS_PRESETS = [
        { name: '阿里 DNS', v: '223.5.5.5,223.6.6.6' },
        { name: '腾讯 DNS', v: '119.29.29.29,182.254.116.116' },
        { name: '广东电信', v: '202.96.128.86,202.96.128.166' },
        { name: '广东联通', v: '221.5.88.88,210.21.196.6' },
        { name: '广东移动', v: '211.136.192.6,211.136.20.20' },
        { name: '114 DNS', v: '114.114.114.114,114.114.115.115' },
        { name: '百度 DNS', v: '180.76.76.76' },
        { name: '谷歌 DNS', v: '8.8.8.8,8.8.4.4' }
    ];

    A.register({
        id: 'net',
        name: '网络管家',
        en: 'NetPilot · hosts / 网卡 / 无线 / 诊断',
        icon: 'net',
        async render(host) {
            const p = A.page(host, {
                title: '网络管家',
                sub: 'NetPilot · hosts 管理、IP / DNS、无线连接与网络诊断（需 Win10 / Win11）',
                actions: [
                    { text: '网络连接', icon: 'external', onClick: () => A.api('/api/action/run', { action: 'ncpa' }).catch(e => A.toast(e.message, 'err')) },
                    { text: '刷新', icon: 'refresh', onClick: () => reload() }
                ]
            });

            const kpiHost = A.h('<div></div>');
            p.body.appendChild(kpiHost);
            const tabHost = A.h('<div></div>');
            p.body.appendChild(tabHost);
            const content = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column;gap:10px"></div>');
            p.body.appendChild(content);

            let tab = 'adapter';
            let adapters = [];
            let hosts = null;
            let wifi = null;

            A.tabs(tabHost, [
                { key: 'adapter', label: '网络配置' },
                { key: 'hosts', label: 'hosts' },
                { key: 'wifi', label: '无线' },
                { key: 'diag', label: '诊断' },
                { key: 'book', label: 'IP 台账' }
            ], tab, k => { tab = k; draw(); });

            function drawKpis() {
                kpiHost.innerHTML = '';
                const up = adapters.filter(a => a.status === 'Up');
                const primary = up.find(a => a.gateway) || up[0] || {};
                A.kpis(kpiHost, [
                    { label: '本机 IP', value: primary.ip || (A.state.env || {}).localIp || '-', sub: primary.gateway ? '网关 ' + primary.gateway : '无默认网关', tone: 'accent' },
                    { label: '活动网卡', value: up.length, sub: '共 ' + adapters.length + ' 个适配器' },
                    { label: 'DNS', value: primary.dns ? primary.dns.split(',')[0] : '-', sub: primary.dns || '未配置' },
                    { label: 'hosts 条目', value: hosts ? hosts.entries.length : '-', sub: hosts ? '最后修改备份 ' + (hosts.backups[0] ? hosts.backups[0].time : '无') : '' }
                ]);
            }

            function draw() {
                content.innerHTML = '';
                if (tab === 'adapter') drawAdapter();
                else if (tab === 'hosts') drawHosts();
                else if (tab === 'wifi') drawWifi();
                else if (tab === 'diag') drawDiag();
                else drawBook();
            }

            /* ── 网卡 ───────────────────────────────── */
            async function drawAdapter() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取网卡…</div>';
                try { adapters = (await A.api('/api/net/adapters')).items; } catch (e) { content.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`; return; }
                drawKpis();
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('refresh', 13)}刷新</button>`)).addEventListener('click', drawAdapter);
                const ipBtn = A.h(`<button class="btn sm">${A.icon('settings', 13)}设置 IP</button>`);
                bar.appendChild(ipBtn);
                const dnsBtn = A.h(`<button class="btn sm">${A.icon('net', 13)}设置 DNS</button>`);
                bar.appendChild(dnsBtn);
                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">修改静态 IP / DNS 属现场操作，请确认不会断网后再执行</div>`));
                content.appendChild(bar);

                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                const tbl = A.table(gridHost, {
                    id: 'net.adapters', flex: true, rowKey: 'index',
                    columns: [
                        { key: 'name', label: '网卡', width: 160, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'description', label: '描述', width: 240 },
                        { key: 'status', label: '状态', width: 80, render: r => r.status === 'Up' ? '<span class="badge ok">已连接</span>' : `<span class="badge line">${A.esc(r.status)}</span>` },
                        { key: 'ip', label: 'IPv4', width: 150, className: 'mono', render: r => A.esc(r.ip || '—') },
                        { key: 'prefix', label: '掩码', width: 70, align: 'right', render: r => r.prefix ? '/' + r.prefix : '—' },
                        { key: 'gateway', label: '网关', width: 140, className: 'mono', render: r => A.esc(r.gateway || '—') },
                        { key: 'dns', label: 'DNS', width: 210, className: 'mono', render: r => A.esc(r.dns || '—') },
                        { key: 'dhcp', label: '方式', width: 80, render: r => `<span class="badge line">${A.esc(r.dhcp)}</span>` },
                        { key: 'speed', label: '速率', width: 90 }
                    ]
                });
                tbl.setRows(adapters);

                ipBtn.addEventListener('click', () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('请先选中网卡', 'err'); return; }
                    editIp(row);
                });
                dnsBtn.addEventListener('click', () => {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('请先选中网卡', 'err'); return; }
                    editDns(row);
                });
            }

            function editIp(row) {
                const body = A.h(`<div class="form-grid">
                    <div class="full hint">网卡：<b>${A.esc(row.name)}</b> · 当前 ${A.esc(row.ip || '无 IP')}（${A.esc(row.dhcp)}）</div>
                    <label class="field full"><span>获取方式</span>
                        <select class="select" id="ipMode">
                            <option value="dhcp">自动获取（DHCP）</option>
                            <option value="static">手动指定静态 IP</option>
                        </select>
                    </label>
                    <label class="field"><span>IP 地址</span><input class="input mono" id="ipAddr" value="${A.esc(row.ip)}"></label>
                    <label class="field"><span>子网掩码</span><input class="input mono" id="ipMask" value="255.255.255.0"></label>
                    <label class="field"><span>默认网关</span><input class="input mono" id="ipGw" value="${A.esc(row.gateway)}"></label>
                    <div class="notice full">切换为 DHCP 或修改静态 IP 会造成短暂断网；远程操作前请确认有其他接入方式。</div>
                </div>`);
                A.modal({
                    title: '设置 IP 地址',
                    icon: 'net',
                    width: 560,
                    body: body,
                    buttons: [
                        { text: '取消', kind: '', onClick: c => c() },
                        {
                            text: '应用', kind: 'primary', onClick: async (close) => {
                                const mode = A.$('#ipMode', body).value;
                                await A.api('/api/net/ip', {
                                    name: row.name, mode: mode,
                                    ip: A.$('#ipAddr', body).value.trim(),
                                    mask: A.$('#ipMask', body).value.trim(),
                                    gateway: A.$('#ipGw', body).value.trim()
                                });
                                A.toast('网络配置已应用', 'ok');
                                close(); drawAdapter();
                            }
                        }
                    ]
                });
            }

            function editDns(row) {
                const body = A.h(`<div class="form-grid">
                    <div class="full hint">网卡：<b>${A.esc(row.name)}</b> · 当前 DNS：${A.esc(row.dns || '未配置')}</div>
                    <label class="field full"><span>常用 DNS 预设</span>
                        <select class="select" id="dnsPreset">
                            <option value="">自定义 / 保留当前</option>
                            ${DNS_PRESETS.map(x => `<option value="${x.v}">${x.name} · ${x.v}</option>`).join('')}
                        </select>
                    </label>
                    <label class="field full"><span>DNS 服务器（多个用逗号分隔）</span>
                        <input class="input mono" id="dnsList" value="${A.esc(row.dns || '')}"></label>
                    <label class="check full"><input type="checkbox" id="dnsDhcp"> 改为自动获取（DHCP）</label>
                </div>`);
                A.$('#dnsPreset', body).addEventListener('change', e => {
                    if (e.target.value) A.$('#dnsList', body).value = e.target.value;
                });
                A.modal({
                    title: '设置 DNS',
                    icon: 'net',
                    width: 560,
                    body: body,
                    buttons: [
                        { text: '取消', kind: '', onClick: c => c() },
                        {
                            text: '应用', kind: 'primary', onClick: async (close) => {
                                if (A.$('#dnsDhcp', body).checked) {
                                    await A.api('/api/net/dns', { name: row.name, mode: 'dhcp' });
                                } else {
                                    const servers = A.$('#dnsList', body).value.split(/[,，\s]+/).filter(Boolean);
                                    if (!servers.length) throw new Error('请填写 DNS 地址');
                                    await A.api('/api/net/dns', { name: row.name, mode: 'static', servers: servers });
                                }
                                A.toast('DNS 已更新并刷新缓存', 'ok');
                                close(); drawAdapter();
                            }
                        }
                    ]
                });
            }

            /* ── hosts ──────────────────────────────── */
            async function drawHosts() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取 hosts…</div>';
                try { hosts = await A.api('/api/net/hosts'); } catch (e) { content.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`; return; }
                drawKpis();
                content.innerHTML = '';

                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm primary">${A.icon('save', 13)}保存 hosts</button>`)).addEventListener('click', saveHosts);
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('plus', 13)}新增条目</button>`)).addEventListener('click', addHost);
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('copy', 13)}备份当前</button>`)).addEventListener('click', async () => {
                    const d = await A.api('/api/net/hosts/backup', {});
                    A.toast('已备份：' + d.backup, 'ok');
                    drawHosts();
                });
                const reset = A.h(`<button class="btn sm danger">${A.icon('trash', 13)}还原默认</button>`);
                bar.appendChild(reset);
                bar.appendChild(A.h(`<div class="hint mono" style="margin-left:auto">${A.esc(hosts.path)}</div>`));
                content.appendChild(bar);

                reset.addEventListener('click', async () => {
                    const ok = await A.confirm('还原 hosts 为默认', '将把 hosts 恢复为 Windows 默认内容，当前文件会先自动备份。', { okText: '还原', danger: true });
                    if (!ok) return;
                    await A.api('/api/net/hosts/reset', {});
                    A.toast('hosts 已还原默认', 'ok');
                    drawHosts();
                });

                const split = A.h(`<div class="split" style="flex:1"></div>`);
                content.appendChild(split);

                const left = A.h(`<div style="display:flex;flex-direction:column;gap:8px;min-height:0">
                    <div class="card-title" style="margin:0">解析条目 <span class="sub">${hosts.entries.length} 条</span></div>
                </div>`);
                split.appendChild(left);
                const listHost = A.h('<div style="flex:1;min-height:0"></div>');
                left.appendChild(listHost);
                const etbl = A.table(listHost, {
                    id: 'net.hosts', flex: true, rowKey: 'line',
                    empty: 'hosts 中没有解析条目',
                    columns: [
                        { key: 'ip', label: 'IP', width: 130, className: 'mono' },
                        { key: 'names', label: '域名', width: 180 },
                        { key: 'comment', label: '备注', width: 130 }
                    ]
                });
                etbl.setRows(hosts.entries);

                const right = A.h(`<div style="display:flex;flex-direction:column;gap:8px;min-height:0">
                    <div class="card-title" style="margin:0">原始文本 <span class="sub">保存前自动备份</span></div>
                </div>`);
                split.appendChild(right);
                const ta = A.h(`<textarea class="textarea" style="flex:1;min-height:0;height:100%" spellcheck="false"></textarea>`);
                ta.value = hosts.raw;
                right.appendChild(ta);

                const bk = A.h(`<div class="card" style="padding:9px 12px"><div class="card-title" style="margin-bottom:6px">备份记录</div>
                    <div id="hostBk" class="hint">${(hosts.backups || []).length ? hosts.backups.map(b => `<div style="display:flex;gap:8px;align-items:center;padding:3px 0">
                        <span class="mono" style="flex:1">${A.esc(b.name)}</span><span>${A.esc(b.time)}</span>
                        <button class="btn sm" data-bk="${A.esc(b.name)}">恢复</button></div>`).join('') : '暂无备份'}</div></div>`);
                content.appendChild(bk);
                A.$$('[data-bk]', bk).forEach(b => b.addEventListener('click', async () => {
                    const ok = await A.confirm('恢复 hosts 备份', `用 <span class="mono">${A.esc(b.dataset.bk)}</span> 覆盖当前 hosts？当前文件也会先备份。`, { okText: '恢复' });
                    if (!ok) return;
                    await A.api('/api/net/hosts/restore', { file: b.dataset.bk });
                    A.toast('hosts 已恢复', 'ok');
                    drawHosts();
                }));

                async function saveHosts() {
                    const ok = await A.confirm('保存 hosts', '保存后会立即刷新 DNS 缓存，原文件自动备份到 data\\web。确认写入？', { okText: '保存' });
                    if (!ok) return;
                    try {
                        const d = await A.api('/api/net/hosts/save', { raw: ta.value });
                        A.toast('hosts 已保存，备份：' + d.backup, 'ok');
                        drawHosts();
                    } catch (e) { A.toast(e.message, 'err'); }
                }

                function addHost() {
                    A.formDialog({
                        title: '新增 hosts 条目',
                        icon: 'plus',
                        width: 520,
                        fields: [
                            { name: 'ip', label: 'IP 地址', value: '192.168.1.', mono: true },
                            { name: 'names', label: '域名', value: '' },
                            { name: 'comment', label: '备注', value: '', full: true }
                        ],
                        okText: '追加',
                        async onSubmit(v) {
                            if (!/^\d{1,3}(\.\d{1,3}){3}$/.test(v.ip)) throw new Error('IP 地址格式不正确');
                            if (!v.names) throw new Error('请填写域名');
                            const line = v.ip + '\t' + v.names + (v.comment ? '\t# ' + v.comment : '');
                            ta.value = ta.value.replace(/\s*$/, '') + '\r\n' + line + '\r\n';
                            A.toast('已追加到文本，记得点「保存 hosts」', 'info');
                        }
                    });
                }
            }

            /* ── 无线 ───────────────────────────────── */
            async function drawWifi() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取无线状态…</div>';
                try { wifi = await A.api('/api/net/wifi'); } catch (e) { content.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`; return; }
                content.innerHTML = '';
                if (!wifi.supported) {
                    content.innerHTML = `<div class="notice">${A.icon('wifi', 16)}<div>本机没有可用的无线网卡，或 WLAN 服务未运行。<br>可到「服务」中检查 WLAN AutoConfig（WlanSvc）。</div></div>`;
                    return;
                }
                const cur = wifi.iface || {};
                const top = A.h(`<div class="card">
                    <div class="card-title">当前无线连接 <span class="sub">${A.esc(cur.state || '')}</span></div>
                    <div class="kv">
                        <div class="k">SSID</div><div class="v"><b>${A.esc(cur.ssid || '未连接')}</b></div>
                        <div class="k">信号</div><div class="v">${A.esc(cur.signal || '—')}</div>
                        <div class="k">身份验证</div><div class="v">${A.esc(cur.auth || '—')}</div>
                        <div class="k">频段</div><div class="v">${A.esc(cur.radio || '—')}</div>
                        <div class="k">物理地址</div><div class="v mono">${A.esc(cur.mac || '—')}</div>
                    </div>
                    <div class="btn-row" style="margin-top:10px">
                        <button class="btn sm" id="wfScan">${A.icon('search', 13)}扫描附近网络</button>
                        <button class="btn sm" id="wfDisc">${A.icon('power', 13)}断开当前网络</button>
                    </div>
                </div>`);
                content.appendChild(top);

                const grid = A.h('<div class="grid-2" style="flex:1;min-height:0"></div>');
                content.appendChild(grid);
                const netCard = A.h(`<div class="card" style="display:flex;flex-direction:column;min-height:0">
                    <div class="card-title">附近网络 <span class="sub">双击连接</span></div>
                    <div id="wfList" style="flex:1;min-height:0"></div>
                </div>`);
                grid.appendChild(netCard);
                A.$('#wfList', netCard).innerHTML = '<div class="empty">点击「扫描附近网络」发现设备</div>';
                const profCard = A.h(`<div class="card" style="display:flex;flex-direction:column;min-height:0">
                    <div class="card-title">已保存的配置 <span class="sub">${(wifi.profiles || []).length} 个</span></div>
                    <div id="wfProf" style="flex:1;min-height:0;overflow:auto"></div>
                    <div id="btBox" style="border-top:1px solid var(--line-soft);margin-top:6px;padding-top:8px">
                        <div class="card-title" style="margin-bottom:6px">蓝牙 <span class="sub" id="btSub">读取中…</span></div>
                        <div id="btBody" class="hint">读取中…</div>
                    </div>
                </div>`);
                grid.appendChild(profCard);

                A.api('/api/net/bluetooth').then(bt => {
                    A.$('#btSub', profCard).textContent = '服务 ' + (bt.service || '—');
                    const host = A.$('#btBody', profCard);
                    const list = bt.devices || [];
                    if (!list.length) { host.innerHTML = '本机没有蓝牙硬件或未安装驱动'; return; }
                    host.innerHTML = list.slice(0, 4).map(d => `<div style="display:flex;align-items:center;gap:8px;padding:3px 0">
                        <span style="flex:1;font-size:12px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap">${A.esc(d.name)}</span>
                        <span class="badge ${d.status === 'OK' ? 'ok' : 'line'}">${A.esc(d.status)}</span></div>`).join('');
                }).catch(e => {
                    const host = A.$('#btBody', profCard);
                    if (host) host.textContent = e.message;
                });

                function renderNets(list) {
                    const host = A.$('#wfList', netCard);
                    host.innerHTML = '';
                    if (!list.length) { host.innerHTML = '<div class="empty">未扫描到网络</div>'; return; }
                    const t = A.table(host, {
                        id: 'net.wifi', rowKey: 'ssid', maxHeight: '100%',
                        columns: [
                            { key: 'ssid', label: 'SSID', width: 190, render: r => `<b>${A.esc(r.ssid || '（隐藏网络）')}</b>` },
                            { key: 'signal', label: '信号', width: 90 },
                            { key: 'auth', label: '认证', width: 130 },
                            {
                                key: 'act', label: '操作', width: 80, sortable: false, render: r =>
                                    `<button class="btn sm" data-ssid="${A.esc(r.ssid)}">连接</button>`
                            }
                        ],
                        onDblClick: r => connectWifi(r.ssid)
                    });
                    t.setRows(list);
                    A.$$('[data-ssid]', host).forEach(b => b.addEventListener('click', e => {
                        e.stopPropagation();
                        connectWifi(b.dataset.ssid);
                    }));
                }

                const profHost = A.$('#wfProf', profCard);
                if (!(wifi.profiles || []).length) profHost.innerHTML = '<div class="empty">没有已保存的无线配置</div>';
                else profHost.innerHTML = (wifi.profiles || []).map(x => `<div style="display:flex;align-items:center;gap:8px;padding:6px 2px;border-bottom:1px solid var(--line-soft)">
                    <span style="flex:1;font-size:12.3px">${A.esc(x.name)}</span>
                    <button class="btn sm" data-c="${A.esc(x.name)}">连接</button>
                </div>`).join('');
                A.$$('[data-c]', profHost).forEach(b => b.addEventListener('click', () => connectWifi(b.dataset.c)));

                A.$('#wfScan', top).addEventListener('click', async function () {
                    this.disabled = true;
                    this.innerHTML = '<span class="spinner"></span> 扫描中…';
                    try {
                        const d = await A.api('/api/net/wifi/scan');
                        renderNets(d.items);
                        A.toast('扫描完成，找到 ' + d.items.length + ' 个网络', 'ok');
                    } catch (e) { A.toast(e.message, 'err'); }
                    this.disabled = false;
                    this.innerHTML = A.icon('search', 13) + '扫描附近网络';
                });

                A.$('#wfDisc', top).addEventListener('click', async () => {
                    try {
                        await A.api('/api/net/wifi/disconnect', {});
                        A.toast('已断开无线连接', 'ok');
                        drawWifi();
                    } catch (e) { A.toast(e.message, 'err'); }
                });

                function connectWifi(ssid) {
                    const saved = (wifi.profiles || []).some(x => x.name === ssid);
                    A.formDialog({
                        title: '连接无线网络',
                        sub: ssid,
                        icon: 'wifi',
                        width: 480,
                        fields: saved
                            ? [{ name: 'pwd', label: '已保存该网络配置，直接连接', type: 'password', full: true, placeholder: '如需重新输入密码可填写', hint: '留空则使用已保存的配置' }]
                            : [{ name: 'pwd', label: '无线密码', type: 'password', full: true, hint: 'WPA2-PSK，至少 8 位' }],
                        okText: '连接',
                        async onSubmit(v) {
                            await A.api('/api/net/wifi/connect', { ssid: ssid, password: v.pwd || '' });
                            A.toast('正在连接 ' + ssid + '…', 'info');
                            setTimeout(drawWifi, 3500);
                        }
                    });
                }
            }

            /* ── 诊断 ───────────────────────────────── */
            async function drawDiag() {
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn primary">${A.icon('play', 13)}开始网络诊断</button>`)).addEventListener('click', runDiag);
                const pingInput = A.h('<input class="input mono" placeholder="目标 IP / 域名" style="width:180px">');
                bar.appendChild(pingInput);
                bar.appendChild(A.h(`<button class="btn">${A.icon('search', 13)}Ping</button>`)).addEventListener('click', async () => {
                    const target = pingInput.value.trim();
                    if (!target) { A.toast('请输入目标', 'err'); return; }
                    const out = A.$('#diagOut', content);
                    out.innerHTML = '<div class="empty"><span class="spinner"></span> 正在 Ping…</div>';
                    try {
                        const d = await A.api('/api/net/ping', { target: target, count: 4 });
                        out.innerHTML = `<pre class="advice-raw" style="max-height:100%">${A.esc(d.output)}</pre>`;
                    } catch (e) { out.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`; }
                });
                content.appendChild(bar);
                const resultHost = A.h('<div id="diagList" style="flex:1;min-height:0"></div>');
                content.appendChild(resultHost);
                const outHost = A.h('<div id="diagOut" style="min-height:120px"></div>');
                content.appendChild(outHost);
                await runDiag();

                async function runDiag() {
                    resultHost.innerHTML = '<div class="empty"><span class="spinner"></span> 正在诊断（网关 / 公网 / DNS / HTTP）…</div>';
                    try {
                        const d = await A.api('/api/net/diag');
                        resultHost.innerHTML = `<div class="card pad-0" style="padding:6px 14px">
                            ${d.items.map(it => `<div style="display:flex;gap:10px;align-items:center;padding:9px 0;border-bottom:1px solid var(--line-soft)">
                                <span class="badge ${it.state === 'pass' ? 'ok' : it.state === 'warn' ? 'warn' : it.state === 'fail' ? 'err' : 'info'}">${it.state === 'pass' ? '通过' : it.state === 'warn' ? '注意' : it.state === 'fail' ? '异常' : '信息'}</span>
                                <b style="width:90px;font-size:12.4px">${A.esc(it.name)}</b>
                                <span style="flex:1;font-size:12.2px;color:var(--text)" class="mono">${A.esc(it.detail)}</span>
                                <span class="hint mono">${it.ms ? it.ms + ' ms' : ''}</span>
                            </div>`).join('')}
                        </div>`;
                    } catch (e) {
                        resultHost.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                    }
                }
            }

            /* ── IP 台账 ────────────────────────────── */
            async function drawBook() {
                content.innerHTML = '<div class="empty"><span class="spinner"></span> 正在读取台账…</div>';
                let data;
                try { data = await A.api('/api/net/ipbook'); } catch (e) { content.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`; return; }
                content.innerHTML = '';
                const bar = A.h('<div class="toolbar"></div>');
                bar.appendChild(A.h(`<button class="btn sm primary">${A.icon('plus', 13)}新增记录</button>`)).addEventListener('click', add);
                bar.appendChild(A.h(`<button class="btn sm">${A.icon('save', 13)}保存</button>`)).addEventListener('click', save);
                bar.appendChild(A.h(`<button class="btn sm danger">${A.icon('trash', 13)}删除选中</button>`)).addEventListener('click', del);
                bar.appendChild(A.h(`<div class="hint" style="margin-left:auto">记录常用设备 IP、主机名与用途，保存在 data\\web\\ipbook.json</div>`));
                content.appendChild(bar);
                const gridHost = A.h('<div style="flex:1;min-height:0"></div>');
                content.appendChild(gridHost);
                let rows = data.items || [];
                const tbl = A.table(gridHost, {
                    id: 'net.ipbook', flex: true, rowKey: 'ip',
                    empty: '台账为空，点击「新增记录」添加',
                    columns: [
                        { key: 'name', label: '名称', width: 200, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'ip', label: 'IP 地址', width: 160, className: 'mono' },
                        { key: 'note', label: '备注', width: 420 }
                    ]
                });
                tbl.setRows(rows);

                function add() {
                    A.formDialog({
                        title: '新增 IP 记录',
                        icon: 'plus',
                        fields: [
                            { name: 'name', label: '名称', placeholder: '例如 路由器' },
                            { name: 'ip', label: 'IP', placeholder: '192.168.1.1', mono: true },
                            { name: 'note', label: '备注', full: true }
                        ],
                        okText: '添加',
                        async onSubmit(v) {
                            if (!v.name || !v.ip) throw new Error('名称与 IP 不能为空');
                            rows.push({ name: v.name, ip: v.ip, note: v.note });
                            tbl.setRows(rows);
                        }
                    });
                }
                async function save() {
                    await A.api('/api/net/ipbook', { items: rows });
                    A.toast('IP 台账已保存', 'ok');
                }
                async function del() {
                    const row = tbl.getSelected();
                    if (!row) { A.toast('请先选中一行', 'err'); return; }
                    rows = rows.filter(r => r !== row);
                    tbl.setRows(rows);
                    A.toast('已从列表移除，点「保存」生效', 'info');
                }
            }

            async function reload() {
                try {
                    await Promise.all([
                        A.api('/api/net/adapters').then(d => { adapters = d.items; }),
                        A.api('/api/net/hosts').then(d => { hosts = d; })
                    ]);
                    drawKpis();
                    draw();
                    A.toast('网络信息已刷新', 'ok');
                } catch (e) { A.toast(e.message, 'err'); }
            }

            try {
                const [a, hh] = await Promise.all([A.api('/api/net/adapters'), A.api('/api/net/hosts')]);
                adapters = a.items;
                hosts = hh;
            } catch (e) { }
            drawKpis();
            draw();
        }
    });
})();
