/* 注册表管理 RegMaster */
(function () {
    const A = App;

    const ROOTS = [
        { short: 'HKLM', name: 'HKEY_LOCAL_MACHINE', path: 'HKLM:\\' },
        { short: 'HKCU', name: 'HKEY_CURRENT_USER', path: 'HKCU:\\' },
        { short: 'HKCR', name: 'HKEY_CLASSES_ROOT', path: 'HKCR:\\' },
        { short: 'HKU', name: 'HKEY_USERS', path: 'HKU:\\' },
        { short: 'HKCC', name: 'HKEY_CURRENT_CONFIG', path: 'HKCC:\\' }
    ];

    const TYPES = ['String', 'ExpandString', 'DWord', 'QWord', 'Binary', 'MultiString'];

    A.register({
        id: 'registry',
        name: '注册表管理',
        en: 'RegMaster · 键值浏览与安全编辑',
        icon: 'registry',
        async render(host) {
            const p = A.page(host, {
                title: '注册表管理',
                sub: 'RegMaster · 浏览 / 编辑 / 搜索 / 导入导出，写入前自动 reg export 备份',
                actions: [
                    { text: '刷新', icon: 'refresh', onClick: () => load(currentPath) },
                    { text: '新建子项', icon: 'plus', onClick: () => newKey() },
                    { text: '新建值', icon: 'plus', kind: 'primary', onClick: () => editValue(null) },
                    { text: '搜索', icon: 'search', onClick: () => openSearch() },
                    { text: '导入 / 导出', icon: 'upload', onClick: () => importExport() },
                    { text: '清理备份', icon: 'trash', onClick: () => cleanBackups() }
                ]
            });

            /* 清理注册表备份：列出 data\regbackup\*.reg，勾选删除 */
            async function cleanBackups() {
                let d;
                try { d = await A.api('/api/registry/backups'); } catch (e) { A.toast(e.message, 'err'); return; }
                const items = d.items || [];
                if (!items.length) {
                    A.toast('还没有注册表备份', 'err');
                    return;
                }
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:8px">
                    <div class="hint">修改注册表前会自动备份整个键；这里可以删除过期备份。目录：<span class="mono">${A.esc(d.dir || '')}</span></div>
                    <div id="regList" style="max-height:360px;overflow:auto;border:1px solid var(--line);border-radius:8px;padding:8px 10px"></div>
                </div>`);
                const list = A.$('#regList', body);
                items.forEach(f => {
                    list.appendChild(A.h(`<label class="check" style="display:flex;gap:8px;align-items:center;padding:5px 0;border-bottom:1px solid var(--line)">
                        <input type="checkbox" data-name="${A.esc(f.name)}">
                        <span class="mono" style="flex:1;min-width:0;font-size:12px">${A.esc(f.name)}</span>
                        <span class="hint">${A.fmtBytes(f.size)}</span>
                        <span class="hint">${A.esc(f.time)}</span>
                    </label>`));
                });
                A.modal({
                    title: '清理注册表备份', sub: '删除旧备份，保留最近需要的回滚点', icon: 'trash', width: 760, tone: 'warn',
                    body: body,
                    buttons: [
                        { text: '取消', onClick: c => c() },
                        {
                            text: '删除选中', kind: 'danger', onClick: async (close, btn, dlg) => {
                                const names = A.$$('input[type=checkbox]', dlg).filter(x => x.checked).map(x => x.dataset.name);
                                if (!names.length) { A.toast('请至少勾选一个备份', 'err'); return; }
                                const ok = await A.confirm('删除注册表备份', `确定删除 ${names.length} 个备份文件吗？删除后对应回滚点失效。`, { okText: '删除', danger: true });
                                if (!ok) return;
                                try {
                                    const r = await A.api('/api/registry/backup/delete', { names });
                                    A.toast('已删除 ' + r.deleted + ' 个备份', 'ok');
                                    close();
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        }
                    ]
                });
            }

            const pathBar = A.h(`<div class="card" style="padding:8px 12px;display:flex;align-items:center;gap:8px;flex-wrap:wrap">
                <span class="hint">地址</span>
                <input class="input mono" id="regPath" style="flex:1;min-width:260px" value="HKCU:\\Software">
                <button class="btn sm" id="regGo">${A.icon('arrow', 13)}转到</button>
                <button class="btn sm" id="regUp">上一级</button>
                <button class="btn sm" id="regRoots">根键</button>
            </div>`);
            p.body.appendChild(pathBar);

            const split = A.h('<div class="split" style="flex:1;min-height:0"></div>');
            p.body.appendChild(split);

            const left = A.h(`<div style="display:flex;flex-direction:column;gap:8px;min-height:0">
                <div class="card-title" style="margin:0">子项 <span class="sub" id="skCount"></span></div>
                <div class="tree" id="skList" style="flex:1"></div>
            </div>`);
            split.appendChild(left);

            const right = A.h(`<div style="display:flex;flex-direction:column;gap:8px;min-height:0">
                <div style="display:flex;align-items:center;gap:8px">
                    <div class="card-title" style="margin:0">值 <span class="sub" id="vlCount"></span></div>
                    <div style="flex:1"></div>
                    <button class="btn sm" id="valAdd">${A.icon('plus', 13)}新建值</button>
                    <button class="btn sm" id="valEdit">${A.icon('settings', 13)}修改</button>
                    <button class="btn sm danger" id="valDel">${A.icon('trash', 13)}删除</button>
                </div>
                <div id="valHost" style="flex:1;min-height:0;display:flex;flex-direction:column"></div>
                <div class="hint" id="regInfo"></div>
            </div>`);
            split.appendChild(right);

            let currentPath = 'HKCU:\\Software';
            let data = null;
            let valTable = null;

            A.$('#regGo', pathBar).addEventListener('click', () => {
                const v = A.$('#regPath', pathBar).value.trim();
                if (v) load(v);
            });
            A.$('#regPath', pathBar).addEventListener('keydown', e => { if (e.key === 'Enter') A.$('#regGo', pathBar).click(); });
            A.$('#regUp', pathBar).addEventListener('click', () => {
                if (data && data.parent) load(data.parent);
                else A.toast('已经是根键', 'info');
            });
            A.$('#regRoots', pathBar).addEventListener('click', () => {
                const rm = A.modal({
                    title: '选择根键', icon: 'registry', width: 460,
                    body: ROOTS.map(r => `<div style="padding:6px 0;border-bottom:1px solid var(--line-soft)">
                        <button class="btn sm" data-root="${A.esc(r.path)}" style="width:100%;justify-content:flex-start">
                            <b>${A.esc(r.short)}</b> <span class="hint">${A.esc(r.name)}</span>
                        </button></div>`).join(''),
                    buttons: [{ text: '关闭', kind: '', onClick: c => c() }]
                });
                A.$$('[data-root]', rm.el).forEach(b => b.addEventListener('click', () => {
                    rm.close();
                    load(b.dataset.root);
                }));
            });
            A.$('#valAdd', right).addEventListener('click', () => editValue(null));
            A.$('#valEdit', right).addEventListener('click', () => {
                const row = valTable && valTable.getSelected();
                if (!row) { A.toast('请先选中一个值', 'err'); return; }
                editValue(row);
            });
            A.$('#valDel', right).addEventListener('click', () => {
                const row = valTable && valTable.getSelected();
                if (!row) { A.toast('请先选中一个值', 'err'); return; }
                delValue(row);
            });

            async function load(path) {
                A.$('#regPath', pathBar).value = path;
                A.$('#skList', left).innerHTML = '<div class="empty"><span class="spinner"></span></div>';
                try {
                    data = await A.api('/api/reg/keys?path=' + encodeURIComponent(path));
                } catch (e) {
                    // v10.6：读取失败时把计数和右侧列表一起清空，避免出现「子项 12 个 + 报错」这种前后矛盾的显示
                    A.$('#skCount', left).textContent = '—';
                    A.$('#vlCount', right).textContent = '—';
                    A.$('#valHost', right).innerHTML = '<div class="empty">路径无效，未读取到内容</div>';
                    A.$('#regInfo', right).textContent = '当前项：' + path + '（读取失败）';
                    data = null;
                    A.$('#skList', left).innerHTML = `<div class="notice err" style="margin:6px">${A.esc(e.message)}</div>`;
                    return;
                }
                currentPath = data.path;
                A.$('#regPath', pathBar).value = data.path;
                A.$('#skCount', left).textContent = data.subkeys.length + ' 个';
                A.$('#vlCount', right).textContent = data.values.length + ' 个';
                A.$('#regInfo', right).textContent = '当前项：' + data.path + (data.parent ? ' · 父项：' + data.parent : ' · 根键');
                drawSubkeys();
                drawValues();
            }

            function drawSubkeys() {
                const list = A.$('#skList', left);
                list.innerHTML = '';
                if (!data.subkeys.length) {
                    list.innerHTML = '<div class="empty">没有子项</div>';
                    return;
                }
                const filter = A.h('<input class="input sm" placeholder="筛选子项…" style="width:100%;margin-bottom:6px">');
                list.appendChild(filter);
                const box = A.h('<div></div>');
                list.appendChild(box);
                function paint(q) {
                    // v10.6：HKCR 这类根键有五千多个子项，全部塞进 DOM 会让页面卡住，这里只渲染前 500 个
                    const MAX = 500;
                    const all = data.subkeys.filter(s => !q || s.name.toLowerCase().includes(q.toLowerCase()));
                    const part = all.slice(0, MAX);
                    box.innerHTML = (part.map(s =>
                        `<div class="tree-item" data-p="${A.esc(s.path)}"><span class="ic">${A.icon('folder', 13)}</span><span style="flex:1;overflow:hidden;text-overflow:ellipsis">${A.esc(s.name)}</span>${A.icon('chevron', 12)}</div>`
                    ).join('') || '<div class="empty">没有匹配的子项</div>')
                        + (all.length > MAX ? `<div class="hint" style="padding:6px 2px">共 ${all.length} 个子项，仅显示前 ${MAX} 个，可用上方输入框筛选</div>` : '');
                    A.$$('.tree-item', box).forEach(it => it.addEventListener('click', () => load(it.dataset.p)));
                }
                filter.addEventListener('input', () => paint(filter.value.trim()));
                paint('');
            }

            function drawValues() {
                const host = A.$('#valHost', right);
                host.innerHTML = '';
                valTable = A.table(host, {
                    id: 'reg.values', flex: true, rowKey: 'rawName',
                    empty: '此项没有值',
                    columns: [
                        { key: 'name', label: '名称', width: 220, render: r => `<b>${A.esc(r.name)}</b>` },
                        { key: 'type', label: '类型', width: 120, render: r => `<span class="badge line">${A.esc(r.type)}</span>` },
                        { key: 'data', label: '数据', width: 420, render: r => `<span class="mono">${A.esc(r.data)}</span>` },
                        { key: 'size', label: '长度', width: 80, align: 'right' }
                    ],
                    onDblClick: row => editValue(row)
                });
                valTable.setRows(data.values);
            }

            function editValue(row) {
                const isNew = !row;
                const body = A.h(`<div class="form-grid">
                    <label class="field"><span>值名称</span>
                        <input class="input mono" id="rvName" value="${isNew ? '' : A.esc(row.rawName)}" ${isNew ? '' : 'readonly'} placeholder="留空表示默认值">
                    </label>
                    <label class="field"><span>类型</span>
                        <select class="select" id="rvType">
                            ${TYPES.map(t => `<option value="${t}" ${!isNew && row.type === t ? 'selected' : ''}>${t}</option>`).join('')}
                        </select>
                    </label>
                    <label class="field full"><span>数据</span>
                        <textarea class="textarea" id="rvData" style="min-height:90px">${isNew ? '' : A.esc(row.data)}</textarea>
                        <em style="font-style:normal;font-size:11px;color:var(--sub)">DWord/QWord 填十进制；Binary 填十六进制（如 01 00 FF）；MultiString 每行一个</em>
                    </label>
                    <div class="notice full">写入前会自动执行 reg export 备份到 data\\web\\regbackup。</div>
                </div>`);
                A.modal({
                    title: isNew ? '新建注册表值' : '修改注册表值',
                    sub: currentPath,
                    icon: 'settings',
                    width: 620,
                    body: body,
                    buttons: [
                        { text: '取消', kind: '', onClick: c => c() },
                        {
                            text: '写入', kind: 'primary', onClick: async (close) => {
                                const name = A.$('#rvName', body).value.trim();
                                const type = A.$('#rvType', body).value;
                                const val = A.$('#rvData', body).value;
                                await A.api('/api/reg/setvalue', { path: currentPath, name: name, type: type, data: val });
                                A.toast('已写入：' + (name || '(默认)'), 'ok');
                                close();
                                load(currentPath);
                            }
                        }
                    ]
                });
            }

            function delValue(row) {
                A.confirm('删除注册表值', `删除值 <b>${A.esc(row.name)}</b>（${A.esc(row.type)}）？<br><br><span class="hint">删除前会自动导出备份，可从「导入/导出」中恢复。</span>`, { okText: '删除', danger: true }).then(async ok => {
                    if (!ok) return;
                    try {
                        await A.api('/api/reg/delvalue', { path: currentPath, name: row.rawName });
                        A.toast('值已删除', 'ok');
                        load(currentPath);
                    } catch (e) { A.toast(e.message, 'err'); }
                });
            }

            function newKey() {
                A.formDialog({
                    title: '新建子项',
                    sub: currentPath,
                    icon: 'plus',
                    width: 480,
                    fields: [{ name: 'name', label: '子项名称', full: true }],
                    okText: '创建',
                    async onSubmit(v) {
                        if (!v.name) throw new Error('请填写子项名称');
                        await A.api('/api/reg/newkey', { path: currentPath, name: v.name });
                        A.toast('子项已创建', 'ok');
                        load(currentPath);
                    }
                });
            }

            function openSearch() {
                const body = A.h(`<div class="form-grid">
                    <label class="field full"><span>搜索范围</span><input class="input mono" id="srRoot" value="${A.esc(currentPath)}"></label>
                    <label class="field"><span>关键字</span><input class="input" id="srQ" placeholder="例如 记录、AutoRun"></label>
                    <label class="field"><span>匹配方式</span>
                        <select class="select" id="srMode">
                            <option value="name">子项名</option>
                            <option value="value">值名称</option>
                            <option value="data">值数据</option>
                            <option value="all">全部</option>
                        </select>
                    </label>
                    <div class="hint full">最多返回 200 条，单次最长 6 秒；按名称搜索更快。</div>
                </div>
                <div id="srResult" style="margin-top:10px"></div>`);
                const m = A.modal({
                    title: '搜索注册表',
                    icon: 'search',
                    width: 780,
                    body: body,
                    buttons: [
                        { text: '关闭', kind: '', onClick: c => c() },
                        {
                            text: '开始搜索', kind: 'primary', onClick: async () => {
                                const q = A.$('#srQ', body).value.trim();
                                if (!q) throw new Error('请输入关键字');
                                const res = A.$('#srResult', body);
                                res.innerHTML = '<div class="empty"><span class="spinner"></span> 正在搜索…</div>';
                                try {
                                    const d = await A.api('/api/reg/search?path=' + encodeURIComponent(A.$('#srRoot', body).value.trim()) + '&q=' + encodeURIComponent(q) + '&mode=' + A.$('#srMode', body).value);
                                    if (!d.items.length) { res.innerHTML = '<div class="empty">没有匹配结果</div>'; return; }
                                    res.innerHTML = `<div class="hint" style="margin-bottom:6px">共 ${d.count} 条${d.limited ? '（已截断到 300 条）' : ''}，耗时 ${d.elapsed} ms；双击定位</div>
                                        <div class="grid-wrap" style="max-height:340px"><table class="grid" style="table-layout:auto"><thead><tr><th>类型</th><th>位置</th><th>名称</th><th>数据</th></tr></thead><tbody>
                                        ${d.items.map((it, i) => `<tr data-i="${i}" style="cursor:pointer"><td>${it.type === 'key' ? '子项' : '值'}</td><td class="mono">${A.esc(it.path)}</td><td>${A.esc(it.name)}</td><td class="mono">${A.esc(it.data)}</td></tr>`).join('')}
                                        </tbody></table></div>`;
                                    A.$$('#srResult tbody tr', body).forEach(tr => tr.addEventListener('dblclick', () => {
                                        const it = d.items[Number(tr.dataset.i)];
                                        m.close();
                                        load(it.path);
                                    }));
                                } catch (e) {
                                    res.innerHTML = `<div class="notice err">${A.esc(e.message)}</div>`;
                                }
                            }
                        }
                    ]
                });
            }

            function importExport() {
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:10px">
                    <div class="card" style="padding:10px 12px">
                        <div class="card-title">导出当前项</div>
                        <div class="hint">把 <span class="mono">${A.esc(currentPath)}</span> 导出为 .reg 到 data\\web\\regbackup。</div>
                        <div class="btn-row" style="margin-top:8px">
                            <button class="btn sm primary" id="rxExport">${A.icon('download', 13)}导出 .reg</button>
                            <button class="btn sm" id="rxBackup">${A.icon('folder', 13)}打开备份目录</button>
                        </div>
                    </div>
                    <div class="card" style="padding:10px 12px">
                        <div class="card-title">导入 .reg 文件</div>
                        <div class="hint">导入会合并写入注册表，请确认来源可信；建议先导出当前项备份。</div>
                        <div class="btn-row" style="margin-top:8px">
                            <button class="btn sm" id="rxImport">${A.icon('upload', 13)}选择 .reg 并导入</button>
                        </div>
                    </div>
                    <div class="card" style="padding:10px 12px">
                        <div class="card-title">最近备份</div>
                        <div id="rxList" class="hint">读取中…</div>
                    </div>
                </div>`);
                const m = A.modal({
                    title: '注册表导入 / 导出',
                    icon: 'registry',
                    width: 640,
                    body: body,
                    buttons: [{ text: '关闭', kind: 'primary', onClick: c => c() }]
                });
                A.$('#rxExport', body).addEventListener('click', async () => {
                    try {
                        const d = await A.api('/api/reg/export', { path: currentPath });
                        A.toast('已导出：' + d.name, 'ok');
                        loadBackups();
                    } catch (e) { A.toast(e.message, 'err'); }
                });
                A.$('#rxBackup', body).addEventListener('click', async () => {
                    try { await A.api('/api/action/reveal', { path: (A.state.env || {}).dataDir + '\\regbackup' }); } catch (e) { A.toast(e.message, 'err'); }
                });
                A.$('#rxImport', body).addEventListener('click', async () => {
                    const file = await A.pickPath({ title: '选择 .reg 文件', mode: 'file' });
                    if (!file) return;
                    if (!/\.reg$/i.test(file)) { A.toast('请选择 .reg 文件', 'err'); return; }
                    const ok = await A.confirm('导入注册表', `把 <span class="mono">${A.esc(file)}</span> 合并写入注册表？此操作会修改系统配置。`, { okText: '确认导入', danger: true });
                    if (!ok) return;
                    try {
                        await A.api('/api/reg/import', { file: file });
                        A.toast('导入完成', 'ok');
                        load(currentPath);
                    } catch (e) { A.toast(e.message, 'err'); }
                });
                async function loadBackups() {
                    try {
                        const d = await A.api('/api/reg/backups');
                        const host = A.$('#rxList', body);
                        host.innerHTML = d.items.length ? d.items.slice(0, 12).map(b => `<div style="display:flex;gap:8px;align-items:center;padding:3px 0">
                            <span class="mono" style="flex:1">${A.esc(b.name)}</span><span>${A.esc(b.time)}</span>
                            <button class="btn sm" data-rb="${A.esc(b.path)}">恢复</button></div>`).join('') : '还没有备份文件';
                        A.$$('[data-rb]', host).forEach(b => b.addEventListener('click', async () => {
                            const ok = await A.confirm('恢复注册表备份', `导入 <span class="mono">${A.esc(b.dataset.rb)}</span>？`, { okText: '恢复', danger: true });
                            if (!ok) return;
                            try {
                                await A.api('/api/reg/import', { file: b.dataset.rb });
                                A.toast('已恢复备份', 'ok');
                                load(currentPath);
                            } catch (e) { A.toast(e.message, 'err'); }
                        }));
                    } catch (e) {
                        A.$('#rxList', body).innerHTML = `<span class="hint">${A.esc(e.message)}</span>`;
                    }
                }
                loadBackups();
            }

            await load(currentPath);
        }
    });
})();
