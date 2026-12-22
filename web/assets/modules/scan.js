/* 扫描搭档 ScanMate */
(function () {
    const A = App;

    A.register({
        id: 'scan',
        name: '扫描搭档',
        en: 'ScanMate · 扫描到 PC 一键配置',
        icon: 'scan',
        async render(host) {
            const p = A.page(host, {
                title: '扫描搭档',
                sub: 'ScanMate · 复印机 / 扫描仪「扫描到 PC」一键配置',
                actions: [
                    { text: '刷新状态', icon: 'refresh', onClick: () => loadState() },
                    { text: '打开扫描文件夹', icon: 'folder', onClick: () => A.api('/api/action/reveal', { path: state.folder }).catch(e => A.toast(e.message, 'err')) },
                    { text: '卸载配置', icon: 'trash', onClick: () => uninstall() }
                ]
            });

            let state = { folder: 'D:\\扫描文件夹', user: 'STC', share: 'Scan', rules: [], localIp: '', host: '' };

            /* 一键卸载：删共享 / 删账号 / 清防火墙，可选删扫描文件夹 */
            async function uninstall() {
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:10px;font-size:12.6px;line-height:1.8">
                    <div>将卸载本机的「扫描到 PC」配置：</div>
                    <ul style="margin:0;padding-left:18px;color:var(--sub)">
                        <li>删除共享 <b>\\\\${A.esc(state.host || '')}\\${A.esc(state.share)}</b></li>
                        <li>删除扫描账号 <b>${A.esc(state.user)}</b></li>
                        <li>清理本程序添加的防火墙放行规则</li>
                    </ul>
                    <label class="check"><input type="checkbox" id="delFolder"> 同时删除扫描文件夹 <span class="mono">${A.esc(state.folder)}</span>（含已扫描文件，不可恢复）</label>
                    <div class="hint">不勾选则只删配置，扫描件全部保留。</div>
                </div>`);
                A.modal({
                    title: '卸载扫描配置', sub: '删除共享 / 扫描账号 / 防火墙规则', icon: 'trash', width: 600, tone: 'warn',
                    body: body,
                    buttons: [
                        { text: '取消', onClick: c => c() },
                        {
                            text: '开始卸载', kind: 'danger', onClick: async (close, btn, dlg) => {
                                const delFolder = A.$('#delFolder', dlg).checked;
                                try {
                                    const r = await A.api('/api/scan/uninstall', { share: state.share, deleteFolder: delFolder });
                                    close();
                                    A.toast(r.ok ? '扫描配置已卸载' : '卸载完成，部分项目失败', r.ok ? 'ok' : 'err');
                                    A.modal({
                                        title: r.ok ? '卸载完成' : '卸载完成（有失败项）',
                                        icon: r.ok ? 'check' : 'alert', width: 560,
                                        body: `<div style="line-height:1.9;font-size:12.6px">${(r.steps || []).map(s => '· ' + A.esc(s)).join('<br>')}</div>`,
                                        buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                                    });
                                    loadState();
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        }
                    ]
                });
            }

            const statusHost = A.h('<div></div>');
            p.body.appendChild(statusHost);

            const cols = A.h('<div class="grid-2"></div>');
            p.body.appendChild(cols);

            const formCard = A.h(`<div class="card">
                <div class="card-title">一键配置 <span class="sub">建用户 + 建共享 + NTFS 授权 + 防火墙放行</span></div>
                <div class="form-grid">
                    <label class="field full"><span>扫描落地目录</span><input class="input mono" id="scFolder"></label>
                    <label class="field"><span>共享名</span><input class="input" id="scShare" value="Scan"></label>
                    <label class="field"><span>本机账号</span><input class="input" id="scUser" value="STC"></label>
                    <label class="field"><span>密码</span><input class="input" id="scPass" type="password" value="Aa123456"></label>
                    <label class="field"><span>全名</span><input class="input" id="scFull" value="ScanToPc"></label>
                    <label class="check full"><input type="checkbox" id="scFw" checked> 同时放行防火墙 445 / 137 / 138 / 139 入站</label>
                </div>
                <div class="btn-row" style="margin-top:12px">
                    <button class="btn primary" id="scApply">${A.icon('play', 14)}执行一键配置</button>
                    <button class="btn" id="scBrowse">${A.icon('folder', 14)}选择目录</button>
                    <button class="btn" id="scCopy">${A.icon('copy', 14)}复制共享参数</button>
                </div>
                <div class="hint" style="margin-top:10px">幂等操作：重复执行只会补齐权限并重置密码，不会破坏已有数据。</div>
            </div>`);
            cols.appendChild(formCard);

            const devCard = A.h(`<div class="card">
                <div class="card-title">设备注册辅助 <span class="sub">核对设备与本机的网络可达性</span></div>
                <div style="display:flex;gap:8px">
                    <input class="input mono" id="dvIp" placeholder="复印机 IP，例如 192.168.1.50" style="flex:1">
                    <button class="btn primary" id="dvCheck">${A.icon('search', 14)}检测</button>
                </div>
                <div id="dvResult" style="margin-top:10px">
                    <div class="hint">填写复印机 IP 后检测端口与网页标题，确认为同一网段后再到设备网页添加通讯簿。</div>
                </div>
                <div class="hint" style="margin-top:10px">
                    通讯簿注册需在设备网页操作：柯尼卡美能达为 <span class="mono">http://设备IP/wcd/index.html</span>；
                    填写内容使用下方「复制共享参数」得到的 UNC 路径、账号与密码。
                </div>
            </div>`);
            cols.appendChild(devCard);

            const stepsCard = A.h(`<div class="card pad-0" style="margin-top:0">
                <div style="padding:10px 14px 8px" class="card-title">配置结果</div>
            </div>`);
            const stepHost = A.h('<div style="padding:0 14px 12px"></div>');
            stepsCard.appendChild(stepHost);
            p.body.appendChild(stepsCard);

            const pwdCard = A.h(`<div class="card">
                <div class="card-title">密码本</div>
                <div id="pwdInfo" class="hint">尚未记录，执行一次一键配置后自动保存。</div>
            </div>`);
            p.body.appendChild(pwdCard);

            A.$('#scBrowse', formCard).addEventListener('click', async () => {
                const dir = await A.pickPath({ title: '选择扫描文件落地目录', mode: 'dir' });
                if (dir) A.$('#scFolder', formCard).value = dir;
            });

            A.$('#scApply', formCard).addEventListener('click', async function () {
                const btn = this;
                btn.disabled = true;
                btn.innerHTML = '<span class="spinner"></span> 正在配置…';
                stepHost.innerHTML = '';
                try {
                    const data = await A.api('/api/scan/apply', {
                        folder: A.$('#scFolder', formCard).value.trim(),
                        share: A.$('#scShare', formCard).value.trim(),
                        user: A.$('#scUser', formCard).value.trim(),
                        password: A.$('#scPass', formCard).value,
                        fullName: A.$('#scFull', formCard).value.trim(),
                        firewall: A.$('#scFw', formCard).checked
                    });
                    stepHost.innerHTML = data.steps.map(s => `<div style="display:flex;gap:8px;padding:6px 0;border-bottom:1px solid var(--line-soft)">
                        <span class="badge ${s.state === 'ok' ? 'ok' : s.state === 'fail' ? 'err' : 'warn'}">${s.state === 'ok' ? '完成' : s.state === 'fail' ? '失败' : '注意'}</span>
                        <div style="flex:1"><b style="font-size:12.3px">${A.esc(s.text)}</b>${s.detail ? `<div class="hint">${A.esc(s.detail)}</div>` : ''}</div>
                    </div>`).join('');
                    A.toast('扫描到 PC 配置完成', 'ok');
                    await loadState();
                } catch (e) {
                    A.toast(e.message, 'err');
                    stepHost.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                } finally {
                    btn.disabled = false;
                    btn.innerHTML = A.icon('play', 14) + '执行一键配置';
                }
            });

            A.$('#scCopy', formCard).addEventListener('click', () => {
                const text = [
                    '服务器：' + state.host,
                    'IP：' + state.localIp,
                    '共享：\\\\' + state.host + '\\' + A.$('#scShare', formCard).value.trim(),
                    '账号：' + A.$('#scUser', formCard).value.trim(),
                    '密码：' + A.$('#scPass', formCard).value,
                    '目录：' + A.$('#scFolder', formCard).value.trim()
                ].join('\r\n');
                A.copyText(text);
            });

            A.$('#dvCheck', devCard).addEventListener('click', async function () {
                const ip = A.$('#dvIp', devCard).value.trim();
                if (!ip) { A.toast('请填写设备 IP', 'err'); return; }
                const out = A.$('#dvResult', devCard);
                out.innerHTML = '<div class="empty"><span class="spinner"></span> 正在检测…</div>';
                try {
                    const d = await A.api('/api/scan/device/check', { ip: ip });
                    const ports = d.ports.map(x => `<span class="badge ${x.open ? 'ok' : 'line'}">${x.port} ${x.open ? '开放' : '关闭'}</span>`).join(' ');
                    out.innerHTML = `<div style="display:flex;flex-direction:column;gap:8px">
                        <div>${d.reachable ? '<span class="badge ok">设备可达</span>' : '<span class="badge err">未发现开放端口</span>'}
                             ${d.sameSubnet ? '<span class="badge teal">同网段</span>' : '<span class="badge warn">跨网段，需固定 IP</span>'}</div>
                        <div style="display:flex;gap:6px;flex-wrap:wrap">${ports}</div>
                        ${d.title ? `<div class="hint">网页标题：<b>${A.esc(d.title)}</b></div>` : ''}
                        <div class="hint">注册时主机名建议填：<b>${A.esc(d.recommendHost)}</b>（跨网段用本机 IP，同网段可用计算机名）</div>
                        <div class="btn-row">
                            <button class="btn sm" id="dvOpen">${A.icon('external', 13)}打开设备网页</button>
                            <button class="btn sm" id="dvCopy">${A.icon('copy', 13)}复制注册参数</button>
                        </div>
                    </div>`;
                    A.$('#dvOpen', out).addEventListener('click', () => window.open(d.webUrl, '_blank'));
                    A.$('#dvCopy', out).addEventListener('click', () => {
                        A.copyText([
                            '设备：' + ip,
                            '本机主机名：' + state.host,
                            '本机 IP：' + state.localIp,
                            '通讯簿名称：ScanToPc',
                            '共享路径：\\\\' + state.host + '\\' + state.share,
                            '账号：' + state.user,
                            '密码：' + A.$('#scPass', formCard).value
                        ].join('\r\n'));
                    });
                } catch (e) {
                    out.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                }
            });

            function drawStatus() {
                statusHost.innerHTML = '';
                const userOk = !!(state.userInfo && state.userInfo.enabled);
                const shareOk = !!(state.shareInfo);
                const folderOk = !!state.folderExists;
                const fwOk = (state.rules || []).every(r => r.enabled);
                A.kpis(statusHost, [
                    { label: '本机身份', value: state.host || '-', sub: state.localIp || '', tone: 'accent' },
                    { label: '扫描账号', value: userOk ? '已就绪' : '未配置', sub: state.user, tone: userOk ? 'ok' : 'warn', onClick: () => A.goto('share') },
                    { label: '共享', value: shareOk ? '已共享' : '未共享', sub: state.shareInfo ? state.shareInfo.path : '\\' + state.share, tone: shareOk ? 'ok' : 'warn' },
                    { label: '扫描目录', value: folderOk ? '存在' : '缺失', sub: state.folder, tone: folderOk ? 'ok' : 'err' },
                    { label: '防火墙规则', value: fwOk ? '已放行' : '未完整', sub: '445 / 137 / 138 / 139', tone: fwOk ? 'ok' : 'warn' }
                ]);
                A.$('#scFolder', formCard).value = state.folder;
                A.$('#scUser', formCard).value = state.user;
                A.$('#scShare', formCard).value = state.share;
                if (state.password) {
                    A.$('#scPass', formCard).value = state.password;
                    A.$('#pwdInfo', pwdCard).innerHTML = `账号 <b>${A.esc(state.user)}</b> · 密码 <b>${A.esc(state.password)}</b><br>保存时间 ${A.esc(state.passwordAt || '')} · 文件 data\\web\\scan_password.json`;
                } else {
                    A.$('#pwdInfo', pwdCard).innerHTML = '尚未记录，执行一次一键配置后自动保存。';
                }
            }

            async function loadState() {
                try {
                    state = await A.api('/api/scan/state');
                    drawStatus();
                } catch (e) {
                    A.toast(e.message, 'err');
                }
            }

            await loadState();
        }
    });
})();
