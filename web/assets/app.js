/* ═══════════════════════════════════════════════════════════
   运维总管 OpsMaster · 网页版前端核心
   外壳 / 导航 / API / 表格 / 弹窗 / 文件选择
   ═══════════════════════════════════════════════════════════ */
const App = (function () {
    const modules = [];
    const state = { env: null, current: null, home: true, query: '', favOnly: false, fav: [], timers: [], clockTimer: null, theme: 'light', keyWarned: false };

    const VERSION = 'v9.0';

    // 模块卡片信息（与 exe 首页一致）
    const MOD_INFO = {
        share: { color: '#3b82f6', desc: '文件夹与打印机共享、访问权限、连接会话', tags: 'share keeper folder 共享 文件夹 权限 会话' },
        assistant: { color: '#7ca82d', desc: '本地知识库问答 · 教它就会更聪明 · 一键执行维护动作', tags: 'assistant smart qa 问答 提问 助手 知识库 学习 排查 故障' },
        scan: { color: '#8b5cf6', desc: '扫描到 PC · 设备注册 · 一键配置', tags: 'scan mate 扫描 设备 注册 配置' },
        printer: { color: '#f09e2d', desc: '局域网打印机发现 · 型号识别 · 驱动安装', tags: 'print scout 打印机 驱动 局域网' },
        usb: { color: '#10a884', desc: 'USB 端口设备监控 · 安全移除 · 证书诊断', tags: 'usb sentry U盘 端口 安全移除 证书' },
        net: { color: '#0e91d8', desc: 'hosts / IP / DNS / 无线网络配置', tags: 'net pilot hosts ip dns 网络 无线' },
        log: { color: '#e25656', desc: '系统与应用程序日志采集 · 故障修复建议', tags: 'log sentry 日志 事件 诊断' },
        repair: { color: '#6366f1', desc: 'SFC · DISM · netsh 等一键系统修复', tags: 'sys repair 修复 sfc dism 网络 更新 蓝屏' },
        driver: { color: '#14a5a0', desc: '驱动导出、归档与还原安装', tags: 'driver vault 驱动 备份 还原' },
        registry: { color: '#db4c98', desc: '注册表浏览、搜索、编辑与导入导出', tags: 'reg master 注册表 表项 键值' },
        folder: { color: '#d98942', desc: '用户目录迁移 · 空间分析 · 大文件与缓存清理', tags: 'folder steward 目录 迁移 桌面 文档 下载 junction 磁盘 缓存 微信 qq' },
        runtime: { color: '#7871d2', desc: '运行库体检 · DLL 缺失诊断 · 一键修复', tags: 'runtime medic dll 运行库 net framework vc++ directx 0xc000007b 依赖' }
    };

    const $ = (sel, root) => (root || document).querySelector(sel);
    const $$ = (sel, root) => Array.prototype.slice.call((root || document).querySelectorAll(sel));

    function esc(s) {
        if (s === null || s === undefined) return '';
        return String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
    }

    function h(html) {
        const t = document.createElement('template');
        t.innerHTML = html.trim();
        return t.content.firstElementChild;
    }

    /* ── 图标 ─────────────────────────────────────── */
    const ICONS = {
        share: '<circle cx="6" cy="12" r="2.4"/><circle cx="18" cy="6" r="2.4"/><circle cx="18" cy="18" r="2.4"/><path d="M8.3 10.9 15.7 7M8.3 13.1l7.4 3.9"/>',
        scan: '<rect x="4" y="3" width="16" height="18" rx="2"/><path d="M8 8h8M8 12h5"/><path d="M9 17h6"/>',
        printer: '<path d="M7 8V3h10v5"/><rect x="3" y="8" width="18" height="8" rx="2"/><rect x="7" y="14" width="10" height="7" rx="1"/>',
        usb: '<rect x="7" y="7" width="10" height="14" rx="2"/><path d="M10 3v4M14 3v4M10 12h4"/>',
        net: '<circle cx="12" cy="12" r="8.2"/><path d="M3.8 12h16.4M12 3.8c2.6 2.4 3.8 5.2 3.8 8.2s-1.2 5.8-3.8 8.2c-2.6-2.4-3.8-5.2-3.8-8.2S9.4 6.2 12 3.8z"/>',
        log: '<path d="M5 4h14v16H5z"/><path d="M8 8h8M8 12h8M8 16h5"/>',
        repair: '<path d="M14.7 6.3a3.8 3.8 0 0 0 5 5L21 10l-7-7-1.3 1.3z"/><path d="M13 11 4 20l1.5 1.5 9-9"/>',
        driver: '<rect x="6" y="6" width="12" height="12" rx="2"/><path d="M9 2v3M15 2v3M9 19v3M15 19v3M2 9h3M2 15h3M19 9h3M19 15h3"/>',
        registry: '<rect x="9" y="2.5" width="6" height="5" rx="1"/><rect x="2.5" y="16" width="6" height="5" rx="1"/><rect x="15.5" y="16" width="6" height="5" rx="1"/><path d="M12 7.5v4M5.5 16v-4.5h13V16"/>',
        folder: '<path d="M3 7.2A1.6 1.6 0 0 1 4.6 5.6h4.2l2 2h8.6A1.6 1.6 0 0 1 21 9.2v8.2a1.6 1.6 0 0 1-1.6 1.6H4.6A1.6 1.6 0 0 1 3 17.4z"/><path d="M7.5 13.4h8M13 10.9l2.6 2.5-2.6 2.5"/>',
        home: '<path d="M4 10.8 12 4l8 6.8V20a1 1 0 0 1-1 1h-4.5v-5.5h-5V21H5a1 1 0 0 1-1-1z"/>',
        refresh: '<path d="M20 11a8 8 0 1 0-2.3 5.7"/><path d="M20 4v7h-7"/>',
        plus: '<path d="M12 5v14M5 12h14"/>',
        search: '<circle cx="11" cy="11" r="6.5"/><path d="m16 16 4.5 4.5"/>',
        folder: '<path d="M3 6.5A1.5 1.5 0 0 1 4.5 5H9l2 2h8.5A1.5 1.5 0 0 1 21 8.5v9A1.5 1.5 0 0 1 19.5 19h-15A1.5 1.5 0 0 1 3 17.5z"/>',
        play: '<path d="M7 4.5 19 12 7 19.5z"/>',
        trash: '<path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13"/>',
        close: '<path d="m6 6 12 12M18 6 6 18"/>',
        copy: '<rect x="9" y="9" width="11" height="11" rx="2"/><path d="M5 15V5a1 1 0 0 1 1-1h9"/>',
        external: '<path d="M14 4h6v6M20 4l-8 8"/><path d="M18 14v5a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V7a1 1 0 0 1 1-1h5"/>',
        chevron: '<path d="m9 5 7 7-7 7"/>',
        info: '<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8h.01"/>',
        shield: '<path d="M12 3 5 6v5.5c0 4.3 2.9 7.6 7 9.5 4.1-1.9 7-5.2 7-9.5V6z"/><path d="m9 12 2 2 4-4"/>',
        power: '<path d="M12 3v8"/><path d="M6.5 6.5a8 8 0 1 0 11 0"/>',
        link: '<path d="M10 14a4 4 0 0 1 0-5.6l2.4-2.4a4 4 0 0 1 5.6 5.6L16.6 13"/><path d="M14 10a4 4 0 0 1 0 5.6l-2.4 2.4a4 4 0 0 1-5.6-5.6L7.4 11"/>',
        save: '<path d="M5 3h11l3 3v15H5z"/><path d="M8 3v6h7V3M8 14h8"/>',
        upload: '<path d="M12 16V4M7 9l5-5 5 5"/><path d="M4 20h16"/>',
        download: '<path d="M12 4v12M7 11l5 5 5-5"/><path d="M4 20h16"/>',
        eject: '<path d="M12 4 5 12h14z"/><path d="M5 17h14"/>',
        user: '<circle cx="12" cy="8" r="3.6"/><path d="M4.5 20c1-3.6 4-5.4 7.5-5.4s6.5 1.8 7.5 5.4"/>',
        key: '<circle cx="8" cy="14" r="4"/><path d="m11 11 9-9M17 3l3 3M14 6l3 3"/>',
        drive: '<rect x="3" y="6" width="18" height="7" rx="2"/><rect x="3" y="14" width="18" height="5" rx="1.5"/><path d="M7 9.5h.01M7 16.5h.01"/>',
        wifi: '<path d="M3.5 9a13 13 0 0 1 17 0M6.5 12.3a8.6 8.6 0 0 1 11 0M9.5 15.6a4 4 0 0 1 5 0"/><circle cx="12" cy="19" r="1"/>',
        clock: '<circle cx="12" cy="12" r="8.5"/><path d="M12 7.5V12l3 2"/>',
        monitor: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/>',
        check: '<path d="m5 12.5 4.5 4.5L19 7"/>',
        alert: '<path d="M12 4 3 20h18z"/><path d="M12 10v4M12 17h.01"/>',
        arrow: '<path d="M5 12h14M13 6l6 6-6 6"/>',
        settings: '<circle cx="12" cy="12" r="3"/><path d="M19 12a7 7 0 0 0-.1-1.2l2-1.6-2-3.4-2.4 1a7 7 0 0 0-2-1.2L14 3h-4l-.5 2.6a7 7 0 0 0-2 1.2l-2.4-1-2 3.4 2 1.6A7 7 0 0 0 5 12c0 .4 0 .8.1 1.2l-2 1.6 2 3.4 2.4-1a7 7 0 0 0 2 1.2L10 21h4l.5-2.6a7 7 0 0 0 2-1.2l2.4 1 2-3.4-2-1.6c.1-.4.1-.8.1-1.2z"/>',
        pill: '<rect x="3" y="3" width="18" height="18" rx="5"/><path d="M12 7.6v8.8M7.6 12h8.8"/>',
        chat: '<path d="M4 5.5h16v10H9.5L6 19v-3.5H4z"/><path d="M8 10h.01M12 10h.01M16 10h.01"/>',
        list: '<path d="M8 6h13M8 12h13M8 18h13M3 6h.01M3 12h.01M3 18h.01"/>',
        chart: '<path d="M4 20V10M10 20V4M16 20v-7M22 20H2"/>',
        sun: '<circle cx="12" cy="12" r="4.2"/><path d="M12 2.4v2.2M12 19.4v2.2M2.4 12h2.2M19.4 12h2.2M5.2 5.2l1.6 1.6M17.2 17.2l1.6 1.6M18.8 5.2l-1.6 1.6M6.8 17.2l-1.6 1.6"/>',
        moon: '<path d="M20 14.4A8.4 8.4 0 0 1 9.6 4 8.5 8.5 0 1 0 20 14.4z"/>'
    };

    function icon(name, size) {
        const p = ICONS[name] || ICONS.info;
        const s = size || 16;
        return `<svg viewBox="0 0 24 24" width="${s}" height="${s}" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round">${p}</svg>`;
    }

    /* ── 本机会话令牌 ─────────────────────────────── */
    // 服务端为 /api/* 启用了会话令牌：来源 query ?key= / Cookie ops_key
    function sessionKey() {
        try {
            const m = /[?&]key=([0-9a-zA-Z]+)/.exec(location.search || '');
            if (m) return m[1];
        } catch (e) { }
        try {
            const m2 = /(?:^|;\s*)ops_key=([^;]+)/.exec(document.cookie || '');
            if (m2) return decodeURIComponent(m2[1]);
        } catch (e) { }
        return '';
    }

    // 给本地接口/下载地址补上令牌（window.open、a[download] 等无法带请求头的场景）
    function withKey(url) {
        const k = sessionKey();
        if (!k || typeof url !== 'string') return url;
        if (/^https?:\/\//i.test(url) && url.indexOf('127.0.0.1') < 0 && url.indexOf('localhost') < 0) return url;
        if (/[?&]key=/.test(url)) return url;
        return url + (url.indexOf('?') >= 0 ? '&' : '?') + 'key=' + encodeURIComponent(k);
    }

    /* ── 主题（浅色 / 深色） ─────────────────────── */
    function currentTheme() {
        return document.documentElement.dataset.theme === 'dark' ? 'dark' : 'light';
    }

    function applyTheme(t) {
        const theme = t === 'dark' ? 'dark' : 'light';
        document.documentElement.dataset.theme = theme;
        state.theme = theme;
        try { localStorage.setItem('ops_theme', theme); } catch (e) { }
        const btn = $('#themeBtn');
        if (btn) {
            btn.innerHTML = icon(theme === 'dark' ? 'sun' : 'moon', 15);
            btn.title = theme === 'dark' ? '切换到浅色主题' : '切换到深色主题';
        }
        return theme;
    }

    function initTheme() {
        let t = 'light';
        try { t = localStorage.getItem('ops_theme') || 'light'; } catch (e) { t = 'light'; }
        applyTheme(t);
    }

    function toggleTheme() {
        const next = currentTheme() === 'dark' ? 'light' : 'dark';
        applyTheme(next);
        toast(next === 'dark' ? '已切换到深色主题' : '已切换到浅色主题', 'ok');
    }

    /* ── API ──────────────────────────────────────── */
    async function api(path, body, method) {
        const opt = { method: method || (body === undefined || body === null ? 'GET' : 'POST'), headers: {} };
        const key = sessionKey();
        if (key) opt.headers['X-Ops-Key'] = key;
        if (body !== undefined && body !== null) {
            opt.headers['Content-Type'] = 'application/json';
            opt.body = JSON.stringify(body);
        }
        let res;
        try {
            res = await fetch(withKey(path), opt);
        } catch (e) {
            throw new Error('无法连接本地服务，请确认「启动网页版.bat」正在运行');
        }
        let json;
        try { json = await res.json(); } catch (e) { throw new Error('服务返回异常（HTTP ' + res.status + '）'); }
        if (!json || json.ok !== true) {
            const err = new Error((json && json.error) || ('请求失败（HTTP ' + res.status + '）'));
            err.detail = json && json.detail;
            err.status = res.status;
            if (res.status === 401) {
                err.message = (json && json.error) || '会话令牌无效，请通过「启动网页版.exe」打开';
                if (!state.keyWarned) {
                    state.keyWarned = true;
                    toast(err.message + '（令牌：' + (sessionKey() || '无') + '）', 'err');
                }
            }
            throw err;
        }
        return json.data;
    }

    /* ── 提示 ─────────────────────────────────────── */
    function toast(msg, type) {
        const box = $('#toasts');
        const el = document.createElement('div');
        el.className = 'toast ' + (type || 'info');
        el.textContent = msg;
        box.appendChild(el);
        setTimeout(() => {
            el.style.transition = 'opacity .2s, transform .2s';
            el.style.opacity = '0';
            el.style.transform = 'translateY(6px)';
            setTimeout(() => el.remove(), 220);
        }, type === 'err' ? 4600 : 2800);
    }

    /* ── 弹窗 ─────────────────────────────────────── */
    function modal(opts) {
        const root = $('#modal-root');
        const overlay = h('<div class="overlay"></div>');
        const toneIcon = opts.tone === 'err' ? 'err' : (opts.tone === 'warn' ? 'warn' : 'ok');
        const dlg = h(`<div class="dialog" style="width:${opts.width || 520}px">
            <div class="dlg-head">
                <div class="dlg-icon ${toneIcon}">${icon(opts.icon || 'info', 17)}</div>
                <div style="min-width:0">
                    <div class="t">${esc(opts.title || '')}</div>
                    ${opts.sub ? `<div class="s">${esc(opts.sub)}</div>` : ''}
                </div>
                <button class="dlg-close" title="关闭">${icon('close', 15)}</button>
            </div>
            <div class="dlg-body"></div>
            <div class="dlg-foot"></div>
        </div>`);
        const body = $('.dlg-body', dlg);
        const foot = $('.dlg-foot', dlg);
        if (typeof opts.body === 'string') body.innerHTML = opts.body;
        else if (opts.body) body.appendChild(opts.body);

        let closed = false;
        function close() {
            if (closed) return;
            closed = true;
            overlay.remove();
            document.removeEventListener('keydown', onKey);
            if (opts.onClose) opts.onClose();
        }
        function onKey(e) {
            if (e.key === 'Escape') { e.stopPropagation(); close(); }
            if (e.key === 'Enter' && !e.shiftKey) {
                const tag = (document.activeElement && document.activeElement.tagName) || '';
                if (tag === 'TEXTAREA') return;
                const primary = $('.dlg-foot .btn.primary', dlg);
                if (primary && opts.enterOk !== false) { e.preventDefault(); primary.click(); }
            }
        }
        $('.dlg-close', dlg).addEventListener('click', close);
        overlay.addEventListener('mousedown', e => { if (e.target === overlay) close(); });
        document.addEventListener('keydown', onKey);

        (opts.buttons || []).forEach(b => {
            const btn = h(`<button class="btn ${b.kind || ''}">${esc(b.text)}</button>`);
            btn.addEventListener('click', async () => {
                if (!b.onClick) { close(); return; }
                try {
                    btn.disabled = true;
                    await b.onClick(close, btn, dlg);
                } catch (e) {
                    toast(e.message || String(e), 'err');
                } finally {
                    btn.disabled = false;
                }
            });
            foot.appendChild(btn);
        });

        overlay.appendChild(dlg);
        root.appendChild(overlay);
        setTimeout(() => {
            const focus = $('.dlg-body input, .dlg-body textarea, .dlg-body select', dlg);
            if (focus) focus.focus();
        }, 40);
        return { close, el: dlg, body, foot };
    }

    function confirmBox(title, message, opts) {
        opts = opts || {};
        return new Promise(resolve => {
            let result = false;
            const m = modal({
                title: title,
                sub: opts.sub || '',
                icon: opts.icon || 'alert',
                tone: opts.danger ? 'err' : 'warn',
                width: opts.width || 460,
                body: `<div style="font-size:12.8px;line-height:1.85;color:var(--text)">${message}</div>`,
                buttons: [
                    { text: opts.cancelText || '取消', kind: '', onClick: (close) => { result = false; close(); } },
                    {
                        text: opts.okText || '确定', kind: opts.danger ? 'danger' : 'primary', onClick: (close) => {
                            result = true;
                            if (opts.onOk) opts.onOk();
                            close();
                        }
                    }
                ],
                onClose: () => resolve(result)
            });
            return m;
        });
    }

    function formHTML(fields) {
        return `<div class="form-grid">${fields.map(f => {
            const cls = f.full || f.type === 'textarea' ? 'full' : '';
            const val = f.value !== undefined && f.value !== null ? esc(f.value) : '';
            let input = '';
            if (f.type === 'textarea') {
                input = `<textarea class="textarea" name="${esc(f.name)}" style="min-height:${f.rows ? f.rows * 20 : 100}px" placeholder="${esc(f.placeholder || '')}">${val}</textarea>`;
            } else if (f.type === 'select') {
                input = `<select class="select" name="${esc(f.name)}">${(f.options || []).map(o => `<option value="${esc(o.value)}" ${String(o.value) === String(f.value) ? 'selected' : ''}>${esc(o.label)}</option>`).join('')}</select>`;
            } else if (f.type === 'checkbox') {
                input = `<label class="check"><input type="checkbox" name="${esc(f.name)}" ${f.value ? 'checked' : ''}> ${esc(f.checkLabel || '')}</label>`;
            } else {
                input = `<input class="input ${f.mono ? 'mono' : ''}" type="${f.type || 'text'}" name="${esc(f.name)}" value="${val}" placeholder="${esc(f.placeholder || '')}" ${f.readonly ? 'readonly' : ''}>`;
            }
            return `<label class="field ${cls}"><span>${esc(f.label)}</span>${input}${f.hint ? `<em style="font-style:normal;font-size:11px;color:var(--sub)">${esc(f.hint)}</em>` : ''}</label>`;
        }).join('')}</div>`;
    }

    function readForm(root) {
        const values = {};
        $$('[name]', root).forEach(el => {
            if (el.type === 'checkbox') values[el.name] = el.checked;
            else values[el.name] = el.value;
        });
        return values;
    }

    function formDialog(opts) {
        return new Promise(resolve => {
            let done = false;
            const m = modal({
                title: opts.title,
                sub: opts.sub,
                icon: opts.icon || 'settings',
                width: opts.width || 560,
                body: formHTML(opts.fields || []),
                buttons: [
                    { text: '取消', kind: '', onClick: close => close() },
                    {
                        text: opts.okText || '确定', kind: 'primary', onClick: async (close, btn, dlg) => {
                            const values = readForm($('.dlg-body', dlg));
                            if (opts.onSubmit) {
                                await opts.onSubmit(values, dlg);
                            }
                            done = true;
                            close();
                        }
                    }
                ],
                onClose: () => resolve(done ? true : null)
            });
            return m;
        });
    }

    /* ── 数据表格 ─────────────────────────────────── */
    function table(host, opts) {
        opts = opts || {};
        const columns = (opts.columns || []).map(c => Object.assign({ sortable: true }, c));
        const storeKey = 'ops.grid.' + (opts.id || 'default');
        const sortStoreKey = storeKey + '.sort';
        const st = { rows: [], sortKey: opts.sortKey || null, dir: opts.sortDir || 1, widths: {}, sel: null };
        // 列宽：沿用旧结构 {列key: 宽度}，向后兼容
        try { st.widths = JSON.parse(localStorage.getItem(storeKey) || '{}') || {}; } catch (e) { st.widths = {}; }
        // 排序：单独一个 key，避免污染列宽 JSON
        try {
            const saved = JSON.parse(localStorage.getItem(sortStoreKey) || 'null');
            if (saved && typeof saved === 'object' && typeof saved.key === 'string' && columns.some(c => c.key === saved.key)) {
                st.sortKey = saved.key;
                st.dir = (saved.dir === -1 || saved.dir === '-1') ? -1 : 1;
            }
        } catch (e) { }

        const wrap = h(`<div class="grid-wrap${opts.flex ? ' flex' : ''}"></div>`);
        if (opts.maxHeight) wrap.style.maxHeight = opts.maxHeight;
        const tableEl = document.createElement('table');
        tableEl.className = 'grid' + (opts.compact ? ' compact' : '');
        wrap.appendChild(tableEl);
        host.appendChild(wrap);

        const keyOf = r => (opts.rowKey ? r[opts.rowKey] : null);

        function widthOf(c) {
            return Math.max(56, Number(st.widths[c.key]) || c.width || 120);
        }

        function sortRows(rows) {
            if (!st.sortKey) return rows.slice();
            const col = columns.find(c => c.key === st.sortKey);
            if (!col) return rows.slice();
            const arr = rows.slice();
            arr.sort((a, b) => {
                let va = col.sort ? col.sort(a) : a[col.key];
                let vb = col.sort ? col.sort(b) : b[col.key];
                if (va === null || va === undefined) va = '';
                if (vb === null || vb === undefined) vb = '';
                if (typeof va === 'number' && typeof vb === 'number') return (va - vb) * st.dir;
                const na = parseFloat(String(va).replace(/[^\d.-]/g, ''));
                const nb = parseFloat(String(vb).replace(/[^\d.-]/g, ''));
                const numeric = !isNaN(na) && !isNaN(nb) && String(va).trim() !== '' && String(vb).trim() !== '';
                if (numeric) return (na - nb) * st.dir;
                return String(va).localeCompare(String(vb), 'zh-CN') * st.dir;
            });
            return arr;
        }

        function paint() {
            const scrollTop = wrap.scrollTop, scrollLeft = wrap.scrollLeft;
            const rows = sortRows(st.rows);
            const cols = columns.map(c => `<col style="width:${widthOf(c)}px">`).join('');
            const heads = columns.map(c => {
                const active = st.sortKey === c.key;
                const arrow = active ? (st.dir > 0 ? '▲' : '▼') : '';
                return `<th data-key="${esc(c.key)}" class="${c.sortable === false ? '' : 'sortable'}${active ? ' sorted' : ''}" style="text-align:${c.align || 'left'}">
                    <span style="pointer-events:none">${esc(c.label)}<span class="arrow">${arrow}</span></span>
                    ${c.resizable === false ? '' : '<span class="rs" title="拖动调整列宽"></span>'}
                </th>`;
            }).join('');

            const bodyRows = rows.map((row, i) => {
                const key = keyOf(row);
                const selected = (key !== null && st.sel === key);
                const tds = columns.map(c => {
                    let content;
                    if (c.render) content = c.render(row, i);
                    else content = esc(row[c.key] === null || row[c.key] === undefined ? '' : row[c.key]);
                    const cls = [c.className || '', c.align === 'right' ? 'num' : '', c.align === 'center' ? 'center' : ''].join(' ');
                    return `<td class="${cls}" style="text-align:${c.align || 'left'}">${content}</td>`;
                }).join('');
                return `<tr data-i="${i}" data-key="${esc(key === null ? i : key)}" class="${selected ? 'sel' : ''}${opts.rowClass ? ' ' + opts.rowClass(row) : ''}">${tds}</tr>`;
            }).join('');

            tableEl.innerHTML = `<colgroup>${cols}</colgroup><thead><tr>${heads}</tr></thead>
                <tbody>${bodyRows || `<tr class="empty-row"><td colspan="${columns.length}">${esc(opts.empty || '暂无数据')}</td></tr>`}</tbody>`;
            wrap.scrollTop = scrollTop;
            wrap.scrollLeft = scrollLeft;
        }

        tableEl.addEventListener('click', e => {
            if (e.target.closest('.rs')) return;
            const th = e.target.closest('th[data-key]');
            if (th && !th.classList.contains('no-sort')) {
                const key = th.dataset.key;
                const col = columns.find(c => c.key === key);
                if (col && col.sortable !== false) {
                    if (st.sortKey === key) st.dir = -st.dir;
                    else { st.sortKey = key; st.dir = 1; }
                    try { localStorage.setItem(sortStoreKey, JSON.stringify({ key: st.sortKey, dir: st.dir })); } catch (err) { }
                    paint();
                    if (opts.onSort) opts.onSort(st.sortKey, st.dir);
                }
                return;
            }
            const tr = e.target.closest('tr[data-i]');
            if (tr) {
                const idx = Number(tr.dataset.i);
                const rows = sortRows(st.rows);
                const row = rows[idx];
                if (!row) return;
                st.sel = keyOf(row);
                $$('tbody tr', tableEl).forEach(x => x.classList.remove('sel'));
                tr.classList.add('sel');
                if (opts.onSelect) opts.onSelect(row, idx);
            }
        });

        tableEl.addEventListener('dblclick', e => {
            const tr = e.target.closest('tr[data-i]');
            if (!tr) return;
            const rows = sortRows(st.rows);
            const row = rows[Number(tr.dataset.i)];
            if (row && opts.onDblClick) opts.onDblClick(row);
        });

        tableEl.addEventListener('mousedown', e => {
            const rs = e.target.closest('.rs');
            if (!rs) return;
            e.preventDefault();
            e.stopPropagation();
            const th = rs.closest('th');
            const key = th.dataset.key;
            const col = columns.find(c => c.key === key);
            const startX = e.clientX;
            const startW = widthOf(col);
            th.classList.add('resizing');
            let moved = false;
            function onMove(ev) {
                moved = true;
                const w = Math.max(56, startW + (ev.clientX - startX));
                st.widths[key] = Math.round(w);
                const colEl = tableEl.querySelectorAll('colgroup col')[columns.indexOf(col)];
                if (colEl) colEl.style.width = st.widths[key] + 'px';
                th.style.width = st.widths[key] + 'px';
            }
            function onUp() {
                document.removeEventListener('mousemove', onMove);
                document.removeEventListener('mouseup', onUp);
                th.classList.remove('resizing');
                document.body.style.cursor = '';
                if (moved) {
                    try { localStorage.setItem(storeKey, JSON.stringify(st.widths)); } catch (err) { }
                }
            }
            document.body.style.cursor = 'col-resize';
            document.addEventListener('mousemove', onMove);
            document.addEventListener('mouseup', onUp);
        });

        paint();

        return {
            el: wrap,
            setRows(rows, keepSel) {
                st.rows = rows || [];
                if (!keepSel) st.sel = null;
                paint();
            },
            getRows() { return sortRows(st.rows); },
            getSelected() {
                if (st.sel === null) return null;
                return st.rows.find(r => keyOf(r) === st.sel) || null;
            },
            select(key) { st.sel = key; paint(); },
            clearSelection() { st.sel = null; paint(); },
            repaint: paint
        };
    }

    /* ── KPI 卡片 ─────────────────────────────────── */
    function kpis(host, items) {
        const grid = h('<div class="kpi-grid"></div>');
        items.forEach(it => {
            const el = h(`<div class="kpi ${it.tone || ''}">
                <div class="k">${esc(it.label)}</div>
                <div class="v">${it.value === null || it.value === undefined ? '-' : esc(it.value)}</div>
                <div class="s">${esc(it.sub || '')}</div>
            </div>`);
            if (it.onClick) el.addEventListener('click', it.onClick);
            grid.appendChild(el);
        });
        host.appendChild(grid);
        return grid;
    }

    /* ── 选项卡 ───────────────────────────────────── */
    function tabs(host, items, active, onChange) {
        const bar = h('<div class="tabs"></div>');
        items.forEach(it => {
            const el = h(`<div class="tab${it.key === active ? ' active' : ''}" data-key="${esc(it.key)}">${esc(it.label)}</div>`);
            el.addEventListener('click', () => {
                $$('.tab', bar).forEach(x => x.classList.remove('active'));
                el.classList.add('active');
                onChange(it.key);
            });
            bar.appendChild(el);
        });
        host.appendChild(bar);
        return bar;
    }

    /* ── 页面骨架 ─────────────────────────────────── */
    function page(host, opts) {
        const wrap = h(`<div class="page">
            <div class="page-head">
                <div style="min-width:0">
                    <div class="ph-title">${esc(opts.title)}</div>
                    <div class="ph-sub">${esc(opts.sub || '')}</div>
                </div>
                <div class="ph-actions"></div>
            </div>
            <div class="page-body${opts.flush ? ' flush' : ''}"></div>
        </div>`);
        host.appendChild(wrap);
        const actions = $('.ph-actions', wrap);
        (opts.actions || []).forEach(btn => {
            if (typeof btn === 'string') { actions.insertAdjacentHTML('beforeend', btn); return; }
            const el = h(`<button class="btn ${btn.kind || ''}">${btn.icon ? icon(btn.icon, 14) : ''}${esc(btn.text || '')}</button>`);
            if (btn.onClick) el.addEventListener('click', btn.onClick);
            if (btn.id) el.id = btn.id;
            actions.appendChild(el);
        });
        return { root: wrap, head: $('.page-head', wrap), actions, body: $('.page-body', wrap) };
    }

    /* ── 路径选择器 ───────────────────────────────── */
    function pickPath(opts) {
        opts = opts || {};
        const mode = opts.mode || 'dir';
        let current = opts.start || '';
        return new Promise(resolve => {
            let chosen = null;
            let sel = null;
            const isFileMode = mode === 'file';
            const body = h(`<div>
                <div style="display:flex;align-items:center;gap:8px;margin-bottom:8px">
                    <button class="btn sm" id="pickerUp" disabled>↑ 上一级</button>
                    <div class="crumbs" id="pickerPath" style="flex:1;min-width:0"></div>
                </div>
                <div class="fs-list" id="pickerList"></div>
                <div class="hint" id="pickerMeta" style="margin-top:8px">正在读取目录…</div>
            </div>`);
            const okBtn = {
                text: opts.okText || (isFileMode ? '选择此文件' : '选择此文件夹'),
                kind: 'primary',
                onClick: close => {
                    const target = sel || null;
                    if (target && (target.type === 'dir' || target.type === 'drive')) {
                        if (!isFileMode) { chosen = target.path; close(); return; }
                        load(target.path);
                        return;
                    }
                    if (target && target.type === 'file') { chosen = target.path; close(); return; }
                    if (isFileMode) { toast('请先单击选中一个文件', 'err'); return; }
                    if (!current) { toast('请先进入一个磁盘或文件夹', 'err'); return; }
                    chosen = current;
                    close();
                }
            };
            const m = modal({
                title: opts.title || '选择路径',
                icon: 'folder',
                width: 620,
                body: body,
                buttons: [
                    { text: '取消', kind: '', onClick: close => close() },
                    okBtn
                ],
                onClose: () => resolve(chosen)
            });
            const listEl = $('#pickerList', m.el);
            const pathEl = $('#pickerPath', m.el);
            const metaEl = $('#pickerMeta', m.el);
            const upBtn = $('#pickerUp', m.el);
            upBtn.addEventListener('click', () => { if (upBtn.dataset.parent !== undefined && !upBtn.disabled) load(upBtn.dataset.parent); });

            async function load(p) {
                sel = null;
                metaEl.textContent = '正在读取目录…';
                try {
                    const data = await api('/api/fs/list?path=' + encodeURIComponent(p) + '&mode=' + (isFileMode ? 'all' : 'dir'));
                    current = data.path;
                    upBtn.disabled = !current;
                    upBtn.dataset.parent = current ? (data.parent || '') : '';
                    pathEl.innerHTML = `<span class="c" data-p="">此电脑</span>` + (current ? `<span class="sep">/</span><span style="color:var(--text)">${esc(current)}</span>` : '');
                    $('.c', pathEl).addEventListener('click', () => load(''));
                    const dir = (t) => t === 'dir' || t === 'drive';
                    const items = (data.items || []).slice().sort((a, b) => (dir(a.type) === dir(b.type) ? a.name.localeCompare(b.name, 'zh-CN') : (dir(a.type) ? -1 : 1)));
                    const nDir = items.filter(it => dir(it.type)).length;
                    const nFile = items.length - nDir;
                    metaEl.textContent = (current ? `共 ${nDir} 个文件夹` + (isFileMode ? `、${nFile} 个文件` : '') : `共 ${nDir} 个磁盘`)
                        + ' · 双击文件夹进入' + (isFileMode ? '，双击文件选中' : '，点右下按钮确认当前目录');
                    listEl.innerHTML = items.length ? items.map(it => `<div class="fs-row" data-path="${esc(it.path)}" data-type="${esc(it.type)}">
                        <span class="ic" style="color:${dir(it.type) ? 'var(--primary-d)' : 'var(--sub)'}">${icon(dir(it.type) ? 'folder' : 'list', 15)}</span>
                        <span class="nm">${esc(it.name)}</span>
                        <span class="meta">${it.type === 'drive' ? '磁盘' : (it.type === 'dir' ? '文件夹' : fmtBytes(it.size))}</span>
                    </div>`).join('') : '<div class="empty">此目录为空</div>';
                    $$('.fs-row', listEl).forEach(row => {
                        row.addEventListener('click', () => {
                            $$('.fs-row', listEl).forEach(x => x.classList.remove('sel'));
                            row.classList.add('sel');
                            sel = { path: row.dataset.path, type: row.dataset.type, name: row.querySelector('.nm').textContent };
                        });
                        row.addEventListener('dblclick', () => {
                            if (dir(row.dataset.type)) load(row.dataset.path);
                            else if (isFileMode || mode === 'all') { chosen = row.dataset.path; m.close(); }
                        });
                    });
                } catch (e) {
                    listEl.innerHTML = `<div class="empty">${esc(e.message)}</div>`;
                    metaEl.textContent = '读取目录失败：' + e.message;
                }
            }
            load(current);
        });
    }

    /* ── 工具 ─────────────────────────────────────── */
    function fmtBytes(n) {
        if (n === null || n === undefined || isNaN(n)) return '-';
        n = Number(n);
        if (n < 1024) return n + ' B';
        if (n < 1048576) return (n / 1024).toFixed(1) + ' KB';
        if (n < 1073741824) return (n / 1048576).toFixed(1) + ' MB';
        return (n / 1073741824).toFixed(1) + ' GB';
    }

    function fmtDuration(sec) {
        if (!sec && sec !== 0) return '-';
        sec = Number(sec);
        if (sec < 60) return sec + ' 秒';
        if (sec < 3600) return Math.floor(sec / 60) + ' 分 ' + (sec % 60) + ' 秒';
        return Math.floor(sec / 3600) + ' 小时 ' + Math.floor((sec % 3600) / 60) + ' 分';
    }

    function downloadText(name, text, mime) {
        const blob = new Blob(['\ufeff' + text], { type: mime || 'text/csv;charset=utf-8' });
        const a = document.createElement('a');
        a.href = URL.createObjectURL(blob);
        a.download = name;
        document.body.appendChild(a);
        a.click();
        setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 500);
    }

    async function copyText(text) {
        try {
            await navigator.clipboard.writeText(text);
            toast('已复制到剪贴板', 'ok');
        } catch (e) {
            const ta = document.createElement('textarea');
            ta.value = text;
            document.body.appendChild(ta);
            ta.select();
            try { document.execCommand('copy'); toast('已复制到剪贴板', 'ok'); } catch (e2) { toast('复制失败，请手动选择', 'err'); }
            ta.remove();
        }
    }

    function logBox(host, opts) {
        const el = h(`<div class="logbox${opts && opts.tall ? ' tall' : ''}"></div>`);
        host.appendChild(el);
        return {
            el,
            clear() { el.innerHTML = ''; },
            add(text, level, time) {
                const ln = document.createElement('span');
                ln.className = 'ln ' + (level || 'info');
                ln.innerHTML = `<span class="t">${esc(time || new Date().toTimeString().slice(0, 8))}</span><span class="tx">${esc(text)}</span>`;
                el.appendChild(ln);
                el.scrollTop = el.scrollHeight;
            },
            setLogs(logs) {
                el.innerHTML = (logs || []).map(l => `<span class="ln ${esc(l.level || 'info')}"><span class="t">${esc(l.t || '')}</span><span class="tx">${esc(l.text || '')}</span></span>`).join('');
                el.scrollTop = el.scrollHeight;
            }
        };
    }

    /* ── 后台任务轮询 ─────────────────────────────── */
    function watchTask(taskId, handlers) {
        const hd = handlers || {};
        let stopped = false;
        let lastCount = 0;
        async function tick() {
            if (stopped) return;
            try {
                const st = await api('/api/task/status?id=' + encodeURIComponent(taskId));
                if (hd.onState) hd.onState(st);
                const logs = st.logs || [];
                if (hd.onLogs && logs.length !== lastCount) {
                    hd.onLogs(logs, lastCount);
                    lastCount = logs.length;
                }
                if (st.state === 'done' || st.state === 'error') {
                    stopped = true;
                    if (hd.onDone) hd.onDone(st);
                    return;
                }
            } catch (e) {
                if (!stopped && hd.onError) hd.onError(e);
            }
            if (!stopped) setTimeout(tick, 700);
        }
        tick();
        return { stop() { stopped = true; } };
    }

    function setTimer(fn, ms) {
        const id = setInterval(fn, ms);
        state.timers.push(id);
        return id;
    }

    function clearTimers() {
        state.timers.forEach(id => clearInterval(id));
        state.timers = [];
    }

    /* ── 收藏 / 搜索 ─────────────────────────────── */
    function loadFav() {
        try { state.fav = JSON.parse(localStorage.getItem('ops.fav') || '[]') || []; } catch (e) { state.fav = []; }
    }

    function saveFav() {
        try { localStorage.setItem('ops.fav', JSON.stringify(state.fav)); } catch (e) { }
    }

    function toggleFav(id, ev) {
        if (ev) { ev.stopPropagation(); ev.preventDefault(); }
        const i = state.fav.indexOf(id);
        if (i >= 0) state.fav.splice(i, 1); else state.fav.push(id);
        saveFav();
        renderHome();
    }

    /* ── 外壳渲染 ─────────────────────────────────── */
    function renderRail() {
        const rail = $('#rail');
        rail.innerHTML = `<button class="rail-item rail-home" id="railHome" title="首页（Ctrl+0）">${icon('home', 18)}</button>
            <div class="rail-sep"></div>
            <div class="rail-list" id="railList"></div>
            <div class="rail-sep"></div>
            <button class="rail-item rail-gear" id="railGear" title="关于 / 数据目录">${icon('settings', 18)}</button>`;
        const list = $('#railList');
        modules.forEach((m, i) => {
            const info = MOD_INFO[m.id] || {};
            const el = h(`<button class="rail-item" data-id="${m.id}" title="${esc(m.name)}（Ctrl+${i + 1}）" style="color:${info.color || '#e8a33d'}">${icon(m.icon, 18)}</button>`);
            el.addEventListener('click', () => goto(m.id));
            list.appendChild(el);
        });
        $('#railHome').addEventListener('click', home);
        $('#railGear').addEventListener('click', showAbout);
    }

    function markRail(id) {
        $$('.rail-item[data-id]').forEach(el => el.classList.toggle('active', el.dataset.id === id));
        const hb = $('#railHome');
        if (hb) hb.classList.toggle('active', !id);
    }

    function showAbout() {
        const env = state.env || {};
        modal({
            title: '关于 运维总管', sub: 'OpsMaster ' + VERSION, icon: 'info', width: 560,
            body: `<div style="line-height:1.95;font-size:12.5px">
                <b>十二合一桌面运维工具箱</b><br>
                共享管家 · 智能问答 · 扫描搭档 · 打印雷达 · USB 值守 ·<br>
                网络管家 · 日志哨兵 · 系统修复 · 驱动备份 · 注册表管理 ·<br>
                目录管家 · 运行库医生<br><br>
                <span class="hint">快捷键：Ctrl+1~9 切换模块，Ctrl+0 或 Esc 回首页<br>
                本机：${esc(env.host || '-')} · ${esc(env.localIp || '-')} · ${env.admin ? '管理员权限' : '普通权限'}<br>
                数据目录：运维总管\\data\\web（与 exe 的 data 并行）</span></div>`,
            buttons: [
                {
                    text: '检查更新', onClick: async c => {
                        c();
                        try {
                            const r = await api('/api/app/update/check');
                            if (r.error) {
                                modal({
                                    title: '检查更新失败', sub: '当前 ' + VERSION, icon: 'alert', tone: 'err', width: 520,
                                    body: `<div class="hint">${esc(r.error)}</div><div style="margin-top:8px"><a class="btn sm" href="https://github.com/HHD8311/OpsMaster/releases/latest" target="_blank">打开发布页</a></div>`,
                                    buttons: [{ text: '知道了', kind: 'primary' }]
                                });
                            } else if (r.newer) {
                                modal({
                                    title: '发现新版本 ' + r.latest, sub: '当前 ' + r.current, icon: 'alert', width: 560,
                                    body: `<pre class="asst-pre">${esc(r.notes || '（该版本未填写更新说明）')}</pre>`,
                                    buttons: [
                                        { text: '打开发布页下载', kind: 'primary', onClick: () => window.open(r.url, '_blank') },
                                        { text: '稍后', onClick: x => x() }
                                    ]
                                });
                            } else {
                                modal({
                                    title: '已是最新版本', sub: r.current, icon: 'check', width: 460,
                                    body: '<div class="hint">当前网页版已是最新（' + esc(r.latest || r.current) + '）。</div>',
                                    buttons: [{ text: '知道了', kind: 'primary' }]
                                });
                            }
                        } catch (e) { toast(e.message, 'err'); }
                    }
                },
                { text: '打开发布页', onClick: () => window.open('https://github.com/HHD8311/OpsMaster/releases/latest', '_blank') },
                { text: '知道了', kind: 'primary', onClick: c => c() }
            ]
        });
    }

    /* ── 快捷键 ───────────────────────────────────── */
    function showShortcuts() {
        const rows = [
            ['Ctrl + 1 ~ 9', '切换到左侧第 1~9 个模块'],
            ['Ctrl + 0', '回到首页'],
            ['Ctrl + F', '聚焦顶栏搜索框'],
            ['Ctrl + R', '刷新当前页（重新加载模块数据）'],
            ['Esc', '关闭最上层弹窗；无弹窗时回首页'],
            ['F1', '显示本快捷键说明']
        ];
        modal({
            title: '快捷键', sub: 'OpsMaster ' + VERSION, icon: 'key', width: 500,
            body: `<div class="kb-list">${rows.map(r => `<div class="kb-row">
                    <span class="kb-key">${esc(r[0])}</span>
                    <span class="kb-desc">${esc(r[1])}</span>
                </div>`).join('')}</div>
                <div class="hint" style="margin-top:10px">提示：${esc('顶栏右侧圆形按钮可在浅色 / 深色主题之间切换，选择会被记住。')}</div>`,
            buttons: [{ text: '知道了', kind: 'primary', onClick: c => c() }]
        });
    }

    function focusSearch() {
        const input = $('#qInput');
        if (input) {
            input.focus();
            try { input.select(); } catch (e) { }
        }
        return !!input;
    }

    function refreshCurrent() {
        clearTimers();
        if (state.current) {
            const name = state.current.name;
            goto(state.current.id);
            toast('已刷新：' + name, 'ok');
        } else {
            renderTopbar();
            renderHome();
            toast('首页已刷新', 'ok');
        }
        refreshEnv();
    }

    function renderTopbar() {
        const bar = $('#topbar');
        const cur = state.current;
        bar.innerHTML = `
            <span class="tb-logo"><i></i><i></i><i></i></span>
            <span class="tb-title">运维总管</span>
            <span class="ver-pill">${VERSION}</span>
            <span class="crumb">${icon(cur ? (cur.icon || 'home') : 'home', 13)}${esc(cur ? cur.name : '首页')}</span>
            <span class="tb-hint" id="tbHint"></span>
            <label class="tb-search" id="tbSearch">${icon('search', 15)}<input id="qInput" placeholder="搜索模块…" autocomplete="off"></label>
            <div class="tb-right"><button class="tb-icon-btn" id="themeBtn" type="button" title="切换主题"></button><span class="tb-clock" id="clockChip">${icon('clock', 13)} ${new Date().toTimeString().slice(0, 5)}</span></div>`;
        const themeBtn = $('#themeBtn');
        if (themeBtn) themeBtn.addEventListener('click', toggleTheme);
        applyTheme(currentTheme());
        const search = $('#tbSearch');
        const input = $('#qInput');
        input.value = state.query || '';
        input.addEventListener('focus', () => search.classList.add('focus'));
        input.addEventListener('blur', () => search.classList.remove('focus'));
        input.addEventListener('input', () => {
            state.query = input.value.trim();
            if (state.current) {
                home();
                const q = $('#qInput');
                if (q) { q.focus(); q.setSelectionRange(q.value.length, q.value.length); }
            } else {
                renderHome();
            }
        });
        input.addEventListener('keydown', e => {
            if (e.key === 'Escape') {
                input.value = '';
                state.query = '';
                renderHome();
                input.blur();
            }
        });
        $$('.rail-item').forEach(el => {
            el.addEventListener('mouseenter', () => { const t = $('#tbHint'); if (t) t.textContent = el.title || ''; });
            el.addEventListener('mouseleave', () => { const t = $('#tbHint'); if (t) t.textContent = ''; });
        });
    }

    function updateClock() {
        const el = $('#clockChip');
        if (el) el.innerHTML = `${icon('clock', 13)} ${new Date().toTimeString().slice(0, 5)}`;
    }

    async function refreshEnv() {
        try { state.env = await api('/api/env'); } catch (e) { }
        const chip = $('#heroAdmin');
        if (chip) {
            const admin = state.env && state.env.admin;
            chip.className = 'hchip ' + (admin ? 'admin' : 'plain');
            chip.innerHTML = admin ? '<span class="dot"></span>管理员权限' : '普通权限';
        }
    }

    function matchMod(m) {
        const q = (state.query || '').toLowerCase();
        if (!q) return true;
        const info = MOD_INFO[m.id] || {};
        return (m.name + ' ' + (m.en || '') + ' ' + (info.desc || '') + ' ' + (info.tags || '')).toLowerCase().indexOf(q) >= 0;
    }

    function renderHome() {
        clearTimers();
        const stage = $('#stage');
        const env = state.env || {};
        const list = modules.filter(m => matchMod(m) && (!state.favOnly || state.fav.indexOf(m.id) >= 0));
        stage.innerHTML = '';
        const wrap = h(`<div class="home">
            <section class="hero">
                <div class="hero-title">运维总管</div>
                <div class="hero-sub">OpsMaster · 十二合一桌面运维工具箱</div>
                <div class="hero-tags">共享管家 · 智能问答 · 扫描搭档 · 打印雷达 · USB 值守 · 网络管家 · 日志哨兵 · 系统修复 · 驱动备份 · 注册表管理 · 目录管家 · 运行库医生</div>
                <div class="hero-chips">
                    <span class="hchip ver">${VERSION}</span>
                    <span class="hchip ${env.admin ? 'admin' : 'plain'}" id="heroAdmin">${env.admin ? '<span class="dot"></span>管理员权限' : '普通权限'}</span>
                </div>
            </section>
            <div class="seg">
                <button class="seg-btn ${state.favOnly ? '' : 'on'}" data-fav="0">${icon('home', 14)}全部模块</button>
                <button class="seg-btn ${state.favOnly ? 'on' : ''}" data-fav="1">★ 收藏</button>
            </div>
            <div class="sec-head">
                <b>${state.favOnly ? '收藏' : '全部模块'} · ${list.length} 个模块</b>
                <span>点击卡片进入模块 · 星标收藏 · Ctrl+1~9 快速切换</span>
            </div>
            <div class="mod-grid" id="modGrid"></div>
            <div class="sec-head" style="margin-top:18px">
                <b>运维工具</b>
                <span>体检 · 任务 · 审计 · 配置包</span>
            </div>
            <div class="tool-grid" id="toolGrid">
                <button class="tool-card" data-tool="checkup">
                    <span class="ti">${icon('shield', 16)}</span>
                    <b>一键体检</b><em>共享 / 打印 / USB / 网络 / 日志 串行自检</em>
                </button>
                <button class="tool-card" data-tool="tasks">
                    <span class="ti">${icon('list', 16)}</span>
                    <b>任务中心</b><em>长任务进度与历史记录</em>
                </button>
                <button class="tool-card" data-tool="audit">
                    <span class="ti">${icon('log', 16)}</span>
                    <b>操作审计</b><em>删除等高风险操作留痕与导出</em>
                </button>
                <button class="tool-card" data-tool="config">
                    <span class="ti">${icon('save', 16)}</span>
                    <b>配置导入导出</b><em>收藏 / 白名单 / hosts 方案打包</em>
                </button>
            </div>
        </div>`);
        stage.appendChild(wrap);

        const grid = $('#modGrid', wrap);
        if (!list.length) {
            grid.innerHTML = `<div class="home-empty">${state.favOnly ? '还没有收藏的模块，点卡片右上角的星标收藏。' : '没有匹配的模块，换个关键词试试。'}</div>`;
        }
        list.forEach(m => {
            const info = MOD_INFO[m.id] || {};
            const fav = state.fav.indexOf(m.id) >= 0;
            const card = h(`<div class="mod-card" style="--mc:${info.color || '#e8a33d'}">
                <div class="mod-ico">${icon(m.icon, 19)}</div>
                <div class="mod-body">
                    <div class="mod-name">${esc(m.name)}</div>
                    <div class="mod-desc">${esc(info.desc || m.en || '')}</div>
                </div>
                <button class="mod-star ${fav ? 'on' : ''}" title="${fav ? '取消收藏' : '收藏'}">${fav ? '★' : '☆'}</button>
            </div>`);
            card.addEventListener('click', e => { if (e.target.closest('.mod-star')) return; goto(m.id); });
            $('.mod-star', card).addEventListener('click', e => toggleFav(m.id, e));
            grid.appendChild(card);
        });

        $$('.seg-btn', wrap).forEach(b => b.addEventListener('click', () => {
            state.favOnly = b.dataset.fav === '1';
            renderHome();
        }));

        $$('.tool-card', wrap).forEach(b => b.addEventListener('click', () => {
            const act = b.dataset.tool;
            if (!App.tools || !App.tools[act]) { toast('运维工具模块未加载', 'err'); return; }
            App.tools[act]();
        }));
    }

    function home() {
        clearTimers();
        state.current = null;
        state.home = true;
        markRail(null);
        renderTopbar();
        renderHome();
        try { localStorage.setItem('ops.lastModule', 'home'); } catch (e) { }
    }

    async function goto(id) {
        const mod = modules.find(m => m.id === id);
        if (!mod) return;
        clearTimers();
        state.current = mod;
        state.home = false;
        markRail(id);
        renderTopbar();
        try { localStorage.setItem('ops.lastModule', id); } catch (e) { }
        const stage = $('#stage');
        stage.innerHTML = '';
        const host = h('<div class="page"></div>');
        stage.appendChild(host);
        try {
            await mod.render(host);
        } catch (e) {
            host.innerHTML = '';
            const p = page(host, { title: mod.name, sub: mod.en });
            p.body.innerHTML = `<div class="notice err">${icon('alert', 16)}<div><b>页面加载失败</b><br>${esc(e.message)}</div></div>`;
        }
    }

    function register(m) {
        modules.push(m);
    }

    async function start() {
        initTheme();
        state.env = null;
        try { state.env = await api('/api/env'); } catch (e) { }
        loadFav();
        renderRail();
        renderTopbar();
        state.clockTimer = setInterval(updateClock, 20000);
        document.addEventListener('keydown', e => {
            // F1：快捷键说明
            if (e.key === 'F1') { e.preventDefault(); showShortcuts(); return; }
            if (e.ctrlKey && !e.shiftKey && !e.altKey) {
                const k = String(e.key || '').toLowerCase();
                if (k === 'f') { e.preventDefault(); focusSearch(); return; }
                if (k === 'r') { e.preventDefault(); refreshCurrent(); return; }
                if (e.key === '0') { e.preventDefault(); home(); return; }
                const n = Number(e.key);
                if (n >= 1 && n <= modules.length) {
                    e.preventDefault();
                    goto(modules[n - 1].id);
                }
            } else if (e.key === 'Escape' && !e.ctrlKey && !e.altKey) {
                const tag = (document.activeElement && document.activeElement.tagName) || '';
                if (!document.querySelector('.overlay') && state.current && tag !== 'INPUT' && tag !== 'TEXTAREA') home();
            }
        });
        home();
        setTimeout(refreshEnv, 1500);
        setInterval(() => { if (state.env) refreshEnv(); }, 60000);
    }

    function fmtTime(iso) {
        if (!iso) return '-';
        try {
            const d = new Date(iso);
            if (isNaN(d.getTime())) return String(iso);
            const p = n => String(n).padStart(2, '0');
            return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())} ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
        } catch (e) { return String(iso); }
    }

    return {
        state, modules, start, register, goto,
        api, toast, modal, confirm: confirmBox, formDialog, formHTML, readForm,
        table, kpis, tabs, page, pickPath, logBox, watchTask, setTimer, clearTimers,
        esc, icon, h, $, $$, fmtBytes, fmtDuration, fmtTime, downloadText, copyText,
        refreshEnv,
        withKey, sessionKey, applyTheme, toggleTheme, currentTheme, showShortcuts, refreshCurrent
    };
})();
