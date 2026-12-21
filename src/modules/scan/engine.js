/* 多品牌网络扫描仪地址簿注册引擎（ES5，兼容 IE11）
   在设备网页里自动走：地址簿 → 新建 → 选 SMB/文件夹 → 填写 → 保存
   通过 window.__REG.report() 把过程回传给宿主程序。 */
window.__REG = (function () {
    var L = [], st = 0, t0 = 0, stepT = 0, cfg = null, finished = false, ok = false, bi = 0, typed = 0, comboN = 0, lastCombo = 0, dbgDone = 0, confirmN = 0, loginN = 0, lastLogin = 0, preN = 0, selN = 0;

    function log(s) { L.push(s); }
    function now() { return (new Date()).getTime(); }
    function n(s) { return (s || '').replace(/[\s\u3000]+/g, '').toLowerCase(); }

    function vis(el) {
        if (!el) return false;
        if (el.offsetWidth > 0 || el.offsetHeight > 0) return true;
        return false;
    }

    function docs() {
        var out = [document], i, j, ws, ds;
        try {
            ws = document.getElementsByTagName('iframe');
            for (i = 0; i < ws.length; i++) {
                try { if (ws[i].contentDocument) out.push(ws[i].contentDocument); } catch (e) { }
            }
            ws = document.getElementsByTagName('frame');
            for (i = 0; i < ws.length; i++) {
                try { if (ws[i].contentDocument) out.push(ws[i].contentDocument); } catch (e) { }
            }
            try {
                for (i = 0; i < window.frames.length; i++) {
                    try { if (window.frames[i].document) out.push(window.frames[i].document); } catch (e) { }
                }
            } catch (e) { }
        } catch (e) { }
        return out;
    }

    function allText() {
        var ds = docs(), s = '', i;
        for (i = 0; i < ds.length; i++) {
            try { if (ds[i].body) s += '\n' + ds[i].body.innerText; } catch (e) { }
        }
        return s;
    }

    /* 收集可点击元素：a、button、input[button/submit]、带 onclick 的 span/li */
    function clickables(d) {
        var out = [], i, a;
        try { a = d.getElementsByTagName('a'); for (i = 0; i < a.length; i++) out.push(a[i]); } catch (e) { }
        try { a = d.getElementsByTagName('button'); for (i = 0; i < a.length; i++) out.push(a[i]); } catch (e) { }
        try { a = d.getElementsByTagName('input'); for (i = 0; i < a.length; i++) { var ty = (a[i].type || '').toLowerCase(); if (ty === 'button' || ty === 'submit') out.push(a[i]); } } catch (e) { }
        return out;
    }

    function textOf(el) {
        var t = '';
        try { t = el.innerText || el.textContent || ''; } catch (e) { }
        if (!t) { try { t = el.value || ''; } catch (e2) { } }
        if (!t) { try { t = el.title || ''; } catch (e3) { } }
        if (!t) { try { t = el.getAttribute('alt') || ''; } catch (e4) { } }
        return t;
    }

    /* 按关键词点击：同文案取最短匹配，避免点到一大段文字 */
    function clickKw(kws) {
        var ds = docs(), best = null, bestLen = 1e9, bestTxt = '', i, j, k, els, t, tn;
        for (i = 0; i < ds.length; i++) {
            els = clickables(ds[i]);
            for (j = 0; j < els.length; j++) {
                t = textOf(els[j]);
                if (!t) continue;
                tn = n(t);
                if (tn.length > 40) continue;
                if (!vis(els[j])) continue;
                for (k = 0; k < kws.length; k++) {
                    if (tn.indexOf(n(kws[k])) >= 0) {
                        if (tn.length < bestLen) { bestLen = tn.length; best = els[j]; bestTxt = t; }
                    }
                }
            }
        }
        if (best) {
            try { best.click(); } catch (e) { return null; }
            return bestTxt;
        }
        return null;
    }

    function fieldCandidates(d) {
        var out = [], i, a;
        try {
            a = d.getElementsByTagName('input');
            for (i = 0; i < a.length; i++) {
                var ty = (a[i].type || 'text').toLowerCase();
                if (ty === 'text' || ty === 'password' || ty === '') out.push(a[i]);
            }
        } catch (e) { }
        try {
            a = d.getElementsByTagName('textarea');
            for (i = 0; i < a.length; i++) out.push(a[i]);
        } catch (e) { }
        return out;
    }

    function metaOf(el) {
        var s = '';
        try { s += ' ' + (el.id || '') + ' ' + (el.name || '') + ' '; } catch (e) { }
        try { s += ' ' + (el.getAttribute('placeholder') || '') + ' '; } catch (e) { }
        try { s += ' ' + (el.getAttribute('aria-label') || '') + ' '; } catch (e) { }
        try { s += ' ' + (el.title || '') + ' '; } catch (e) { }
        try { s += ' ' + (el.className || '') + ' '; } catch (e) { }
        return n(s);
    }

    /* 沿祖先找同一行的说明文字（label / td / th / 前面的兄弟） */
    function labelText(el) {
        var p = el, i, t = '';
        for (i = 0; i < 4 && p; i++) {
            try { p = p.parentNode; } catch (e) { break; }
            if (!p || !p.tagName) break;
            var tg = p.tagName.toUpperCase();
            if (tg === 'BODY' || tg === 'HTML' || tg === 'FORM' || tg === 'TABLE') break;
            try { t = p.innerText || ''; } catch (e2) { t = ''; }
            if (t && t.length < 200) return n(t);
        }
        return '';
    }

    function findField(kws, used) {
        var ds = docs(), i, j, els, m, l, k;
        /* 第一轮：id/name/placeholder 命中 */
        for (i = 0; i < ds.length; i++) {
            els = fieldCandidates(ds[i]);
            for (j = 0; j < els.length; j++) {
                if (!vis(els[j]) || used[els[j]] === 1) continue;
                m = metaOf(els[j]);
                for (k = 0; k < kws.length; k++) {
                    if (m.indexOf(n(kws[k])) >= 0) return els[j];
                }
            }
        }
        /* 第二轮：靠同一行的文字命中 */
        for (i = 0; i < ds.length; i++) {
            els = fieldCandidates(ds[i]);
            for (j = 0; j < els.length; j++) {
                if (!vis(els[j]) || used[els[j]] === 1) continue;
                l = labelText(els[j]);
                if (!l) continue;
                for (k = 0; k < kws.length; k++) {
                    if (l.indexOf(n(kws[k])) >= 0) return els[j];
                }
            }
        }
        return null;
    }

    function setVal(el, v) {
        try {
            var win = el.ownerDocument.parentWindow || el.ownerDocument.defaultView || window;
            var isArea = (el.tagName || '').toUpperCase() === 'TEXTAREA';
            var proto = isArea ? win.HTMLTextAreaElement.prototype : win.HTMLInputElement.prototype;
            var ds = Object.getOwnPropertyDescriptor(proto, 'value');
            if (ds && ds.set) ds.set.call(el, v); else el.value = v;
            var d = el.ownerDocument;
            var e1 = d.createEvent('HTMLEvents'); e1.initEvent('input', true, false); el.dispatchEvent(e1);
            var e2 = d.createEvent('HTMLEvents'); e2.initEvent('change', true, false); el.dispatchEvent(e2);
            try { if (win.jQuery) win.jQuery(el).trigger('input').trigger('change').trigger('keyup'); } catch (e3) { }
            try { el.blur(); } catch (e4) { }
            return true;
        } catch (e) { return false; }
    }

    /* 品牌点击路径偏好（按各家官方手册/Web 界面的真实层级，前面的优先，找不到就用通用词）
       备注：needsLogin=1 表示该品牌地址簿页面必须先登录管理员 */
    var P = {
        km: { book: ['目的地注册', '通讯簿'], add: ['新注册'], combo: ['电子邮件'], type: ['SMB'], submit: ['确定'], fields: { name: 'ID_COM_NAM', host: 'ID_SMB_HOS', path: 'ID_SMB_DIR', user: 'ID_SMB_LOG', pass: 'ID_SMB_PAS', main: 'ID_COM_WEL', hostchk: 'ID_SMB_C_HOS' } },
        ricoh: {
            book: ['设备管理', '地址簿'], add: ['添加用户'], pre: ['文件夹目的地', '文件夹目的地', '文件夹'],
            type: ['文件夹'], submit: ['确定', '保存'], needsLogin: 1
        },
        canon: {
            book: ['地址簿', '地址列表'], add: ['注册新接收方', '注册新目的地'],
            type: ['文件', 'file'], submit: ['确定', 'ok'], needsLogin: 1
        },
        kyocera: {
            book: ['地址簿', '机器地址簿'], add: ['添加'],
            type: ['smb', '文件夹', 'folder'], submit: ['提交', 'submit', '确定'], needsLogin: 1
        },
        xerox: {
            book: ['通讯簿', '计算机/服务器'], add: ['添加', '新增'],
            type: ['计算机(smb)', 'computer (smb)', 'smb'], submit: ['保存更改', '保存', '应用']
        },
        sharp: {
            book: ['地址簿'], add: ['添加', '追加'],
            type: ['网络文件夹', '共享文件夹', 'smb'], submit: ['注册', '保存'], needsLogin: 1
        },
        toshiba: {
            book: ['注册', '地址簿'], add: ['添加地址', '添加'],
            type: ['网络文件夹', 'smb', '文件夹'], submit: ['保存', '提交', '确定'], needsLogin: 1
        },
        brother: {
            book: ['扫描', 'ftp/网络'], add: ['profile', '配置文件', '编辑'],
            pre: ['网络'], type: ['网络', 'network'], submit: ['提交', 'submit']
        },
        hp: {
            book: ['扫描', '快速设置'], add: ['添加', '新增'],
            type: ['网络文件夹', 'network folder'], submit: ['下一步', '保存', '完成'], needsLogin: 1
        },
        epson: {
            book: ['扫描/复印', '联系人'], add: ['编辑', '添加'],
            type: ['网络文件夹(smb)', 'network folder (smb)', 'smb'], submit: ['应用', 'apply', '确定'], needsLogin: 1
        },
        generic: { book: [], add: [], type: [], submit: [] }
    };

    var GEN = {
        combo: ['类型', '地址类型', '电子邮件', 'FTP', '传送类型', 'communication'],
        book: ['地址簿', '通讯簿', '目的地注册', '联系人', 'addressbook', 'address book', 'destination', '扫描到文件夹'],
        add: ['新注册', '新建', '添加联系人', '添加', '新建收件人', 'new', 'add', 'register'],
        type: ['smb', '文件服务器', '网络文件夹', '文件夹', '共享文件夹', 'fileserver', 'folder'],
        submit: ['确定', '保存', '注册', '提交', '添加', 'ok', 'save', 'apply', 'submit', '下一步']
    };

    var F = {
        name: ['名称', '名字', '姓名', '联系人名称', '显示名', 'name', 'displayname', 'contact', 'com_nam', 'abbr'],
        host: ['主机地址', '主机名', '服务器名称', '服务器地址', '服务器', '主机', 'host', 'server', 'ipaddress', 'address', 'smb_hos', '_hos', 'hos_'],
        path: ['文件路径', '共享文件夹', '共享名', '文件夹路径', '文件夹', '目录', '路径', 'path', 'folder', 'share', 'directory', 'smb_dir', '_dir'],
        user: ['用户id', '用户名', '用户', '账号', '登录名', 'login', 'user', 'account', 'smb_log', 'uid'],
        pass: ['密码', 'password', 'passwd', 'pwd', 'smb_pas', '_pas']
    };

    function pick(kws, gen) {
        var out = [], i;
        for (i = 0; i < kws.length; i++) out.push(kws[i]);
        for (i = 0; i < gen.length; i++) out.push(gen[i]);
        return out;
    }

    function anyClickable(kws) {
        var ds = docs(), i, j, k, els, t, tn;
        for (i = 0; i < ds.length; i++) {
            els = clickables(ds[i]);
            for (j = 0; j < els.length; j++) {
                t = textOf(els[j]);
                if (!t) continue;
                tn = n(t);
                if (tn.length > 40) continue;
                if (!vis(els[j])) continue;
                for (k = 0; k < kws.length; k++) if (tn.indexOf(n(kws[k])) >= 0) return t;
            }
        }
        return null;
    }

    function byId(id) {
        var ds = docs(), i, el;
        for (i = 0; i < ds.length; i++) {
            try { el = ds[i].getElementById(id); } catch (e) { el = null; }
            if (el && vis(el)) return el;
        }
        return null;
    }

    function hostFieldOf(pr) {
        var fm = pr.fields || {};
        if (fm.host) return byId(fm.host);
        return findField(F.host, {});
    }

    function isIp(s) {
        return /^\d{1,3}(\.\d{1,3}){3}$/.test((s || '').replace(/\s+/g, ''));
    }

    /* 勾选框：柯美这类是自定义控件，input 被隐藏，真正可点的是外层 label */
    function clickChk(el) {
        if (!el || el.checked) return 1;
        var lb = el, i;
        for (i = 0; i < 3 && lb; i++) {
            lb = lb.parentNode;
            if (!lb || !lb.tagName) break;
            if (lb.tagName.toUpperCase() === 'LABEL') break;
        }
        try {
            if (lb && lb.click) lb.click(); else el.click();
        } catch (e) { }
        if (!el.checked) { try { el.click(); } catch (e2) { } }
        if (!el.checked) { try { el.checked = true; } catch (e3) { } }
        return 1;
    }

    function checkById(id) {
        var ds = docs(), i, el;
        for (i = 0; i < ds.length; i++) {
            try { el = ds[i].getElementById(id); } catch (e) { el = null; }
            if (el) return clickChk(el);
        }
        return 0;
    }

    /* 找勾选框：先按同一行/紧邻文字找；已勾中的跳过 */
    function checkBoxNear(kws) {
        var ds = docs(), i, j, k, els, el, t, ok, txt;
        for (i = 0; i < ds.length; i++) {
            els = ds[i].getElementsByTagName('input');
            for (j = 0; j < els.length; j++) {
                el = els[j];
                if ((el.type || '').toLowerCase() !== 'checkbox') continue;
                t = labelText(el);
                ok = 0;
                for (k = 0; k < kws.length; k++) if (t && t.indexOf(n(kws[k])) >= 0) { ok = 1; break; }
                if (!ok) {
                    txt = '';
                    try { txt = n(el.parentNode ? el.parentNode.innerText : ''); } catch (e) { txt = ''; }
                    for (k = 0; k < kws.length; k++) if (txt && txt.length < 120 && txt.indexOf(n(kws[k])) >= 0) { ok = 1; break; }
                }
                if (!ok) continue;
                return clickChk(el);
            }
        }
        return 0;
    }

    /* 下拉框：按选项文字选中（施乐的“服务器类型”、佳能的“类型”等都是 select） */
    function selectOpt(kws) {
        var ds = docs(), i, j, k, q, els, s, op, t, d, ev;
        for (i = 0; i < ds.length; i++) {
            try { els = ds[i].getElementsByTagName('select'); } catch (e) { continue; }
            for (j = 0; j < els.length; j++) {
                s = els[j];
                if (!s.options || !vis(s) && s.offsetWidth === 0) continue;
                for (k = 0; k < s.options.length; k++) {
                    op = s.options[k];
                    t = n((op.text || '') + ' ' + (op.value || ''));
                    for (q = 0; q < kws.length; q++) {
                        if (t.indexOf(n(kws[q])) >= 0) {
                            s.selectedIndex = k;
                            try {
                                d = s.ownerDocument;
                                ev = d.createEvent('HTMLEvents'); ev.initEvent('change', true, false); s.dispatchEvent(ev);
                                if (d.parentWindow && d.parentWindow.jQuery) d.parentWindow.jQuery(s).trigger('change');
                            } catch (e2) { }
                            return op.text || op.value;
                        }
                    }
                }
            }
        }
        return null;
    }

    /* 设备需要管理员登录时：页面出现密码框就填一次（第二遍换备用密码） */
    function hasPw() {
        var ds = docs(), i, j, els;
        for (i = 0; i < ds.length; i++) {
            try { els = ds[i].getElementsByTagName('input'); } catch (e) { continue; }
            for (j = 0; j < els.length; j++)
                if ((els[j].type || '').toLowerCase() === 'password' && vis(els[j])) return 1;
        }
        return 0;
    }

    function loginTry(pwd) {
        if (!pwd) return 0;
        var ds = docs(), i, j, els, el, pw = null, un = null;
        for (i = 0; i < ds.length; i++) {
            try { els = ds[i].getElementsByTagName('input'); } catch (e) { continue; }
            for (j = 0; j < els.length; j++) {
                el = els[j];
                if ((el.type || '').toLowerCase() !== 'password' || !vis(el)) continue;
                pw = el;
                un = findField(['用户名', '登录名', '账号', 'user', 'login', 'admin'], {});
                break;
            }
            if (pw) break;
        }
        if (!pw) return 0;
        if (un && un !== pw) setVal(un, cfg.devuser || 'admin');
        setVal(pw, pwd);
        var r = clickKw(['登录', '登陆', 'login', 'signin', 'sign in', '确定', 'ok']);
        log('⓪ 登录设备：' + (cfg.devuser || 'admin') + ' / ' + (pwd.length ? '****' : '(空密码)') + (r ? ' → ' + r : ''));
        return 1;
    }

    function dbgBtns(kw) {
        var ds = docs(), i, j, els, t, s = '', k = 0;
        for (i = 0; i < ds.length; i++) {
            els = clickables(ds[i]);
            for (j = 0; j < els.length; j++) {
                t = textOf(els[j]);
                if (!t || n(t).indexOf(n(kw)) < 0) continue;
                if (k++ > 7) return s + ' ...';
                s += '[d' + i + ' ' + els[j].tagName + ' id=' + (els[j].id || '-') + ' cls=' + (els[j].className || '-') + ' v=' + (vis(els[j]) ? 'Y' : 'N') + ' x=' + els[j].offsetLeft + ',' + els[j].offsetTop + ' t=' + (els[j].innerText || els[j].value || '') + '] ';
            }
        }
        return s;
    }

    function tick() {
        if (finished) return;
        if (now() - t0 > 150000) { log('总超时，停止。'); finished = true; return; }
        var pr = P[cfg.brand] || P.generic;
        var bookSeq = pr.book && pr.book.length ? pr.book : GEN.book;
        var addSeq = pr.add && pr.add.length ? pr.add : GEN.add;
        var typeSeq = pr.type && pr.type.length ? pr.type : GEN.type;
        var subSeq = pr.submit && pr.submit.length ? pr.submit : GEN.submit;
        var r;

        if (st === 0) { /* 一级菜单：按顺序点，找不到就跳过 */
            /* 0-a 需要管理员登录的品牌：先登录，登录框还在就换备用密码再试一次 */
            if (loginN < 2 && (pr.needsLogin || cfg.devpass) && (loginN === 0 || now() - lastLogin > 7000)) {
                if (hasPw()) {
                    var pwd = loginN === 0 ? (cfg.devpass || '') : (cfg.devpass2 || '');
                    if (loginN === 0 || pwd) {
                        lastLogin = now();
                        if (loginTry(pwd)) { loginN++; stepT = now(); return; }
                    }
                    loginN = 2;
                } else loginN = 2;
            }
            if (now() - stepT > 4000 && anyClickable(addSeq)) { log('→ 已到地址簿列表'); st = 1; stepT = now(); bi = 0; return; }
            if (bi < bookSeq.length) {
                r = clickKw([bookSeq[bi]]);
                if (r) { log('① 菜单：' + r); bi++; stepT = now(); return; }
                if (now() - stepT > 6000) { bi++; stepT = now(); if (bi >= bookSeq.length) { st = 1; bi = 0; } }
                return;
            }
            st = 1; bi = 0; stepT = now(); return;
        }
        if (st === 1) { /* 新建 */
            if (bi < addSeq.length) {
                r = clickKw([addSeq[bi]]);
                if (r) { log('② 新建：' + r); bi = 0; st = 2; stepT = now(); return; }
                if (now() - stepT > 7000) { bi++; stepT = now(); if (bi >= addSeq.length) { log('② 没找到“添加/新建”入口'); finished = true; } }
                return;
            }
            log('② 没找到“添加/新建”入口'); finished = true; return;
        }
        if (st === 2) { /* 选类型 → 等表单 */
            var hf = hostFieldOf(pr);
            if (hf) { log('③ 已进入表单'); st = 3; stepT = now(); return; }
            /* 0) 理光这类要先把“文件夹目的地”勾上、兄弟要选“网络” */
            if (pr.pre && !preN) {
                preN = 1;
                var pk = checkBoxNear(pr.pre);
                if (pk) { log('③ 勾选：' + pr.pre[0]); stepT = now(); return; }
            }
            /* 1) 先试着直接点类型（有的品牌类型就摆在页面上），只点一次 */
            if (!typed) {
                r = clickKw(pick(pr.type, GEN.type));
                if (r) { log('③ 选择类型：' + r); typed = 1; stepT = now(); return; }
                /* 1-b 类型是 <select> 下拉的（施乐、佳能、京瓷、爱普生） */
                if (!selN) {
                    selN = 1;
                    r = selectOpt(pick(pr.type, GEN.type));
                    if (r) { log('③ 下拉选择类型：' + r); typed = 1; stepT = now(); return; }
                }
            }
            /* 2) 类型是下拉的：先点开下拉框（如柯美的“电子邮件”） */
            if (!typed && now() - lastCombo > 2500 && comboN < 6) {
                lastCombo = now();
                r = clickKw(pick(pr.combo, GEN.combo));
                if (r) { log('③ 打开类型下拉：' + r); comboN++; return; }
            }
            /* 3) 已选过类型 → 点“确定”确认类型 */
            if (typed && now() - stepT > 1200) {
                if (!dbgDone) { dbgDone = 1; log('DBG ' + dbgBtns('确定')); }
                r = clickKw(['确定', '下一步', 'ok', 'next']);
                if (r) { log('③ 确认类型：' + r); stepT = now(); comboN = 0; return; }
            }
            if (now() - stepT > 40000) { log('③ 没能切到 SMB/文件夹 类型'); finished = true; return; }
            return;
        }
        if (st === 3) {
            var used = {};
            var fm = pr.fields || {};
            var fName = fm.name ? byId(fm.name) : findField(F.name, used); if (fName) used[fName] = 1;
            var fHost = fm.host ? byId(fm.host) : findField(F.host, used); if (fHost) used[fHost] = 1;
            var fPath = fm.path ? byId(fm.path) : findField(F.path, used); if (fPath) used[fPath] = 1;
            var fUser = fm.user ? byId(fm.user) : findField(F.user, used); if (fUser) used[fUser] = 1;
            var fPass = fm.pass ? byId(fm.pass) : findField(F.pass, used); if (fPass) used[fPass] = 1;

            if (fHost) {
                var done = [];
                if (fName) { setVal(fName, cfg.name); done.push('名称'); }
                setVal(fHost, cfg.host); done.push('主机');
                if (fPath) { setVal(fPath, cfg.path); done.push('路径'); }
                if (fUser) { setVal(fUser, cfg.user); done.push('用户'); }
                if (fPass) { setVal(fPass, cfg.pass); done.push('密码'); }

                /* 勾选框：主条目“主要”，以及填电脑名称时的“输入主机名称时，设置为ON” */
                var chk = [];
                var c1 = fm.main ? checkById(fm.main) : checkBoxNear(['主要', '主目的地', 'primary', 'main']);
                if (c1) chk.push('主要');
                if (!isIp(cfg.host)) {
                    var c2 = fm.hostchk ? checkById(fm.hostchk) : checkBoxNear(['主机名称', '主机名', 'hostname', 'host name']);
                    if (c2) chk.push('主机名称模式');
                }
                log('④ 已填写：' + done.join('、') + (fPath ? '' : '（未找到路径字段）') +
                    (chk.length ? '；已勾选：' + chk.join('、') : '') +
                    (isIp(cfg.host) ? '' : '；主机填的是电脑名称'));
                st = 4; stepT = now();
                return;
            }
            /* 还没到表单：佳能/京瓷这类要再选一次“协议 = Windows(SMB)”才有主机/文件夹输入框 */
            if (!selN && now() - stepT > 1200) {
                var sp = selectOpt(['windows(smb)', 'smb', '共享文件夹']);
                if (sp) { log('③ 协议选 ' + sp); selN = 1; stepT = now(); return; }
            }
            /* 还没到表单：可能是类型确认弹窗，点一下确认 */
            if (now() - stepT > 5000 && confirmN < 3) {
                confirmN++;
                r = clickKw(['确定', '下一步', 'ok', 'next']);
                if (r) { log('③ 确认：' + r); stepT = now(); return; }
            }
            if (now() - stepT > 20000) { log('④ 没找到“主机地址”输入框'); finished = true; return; }
            return;
        }
        if (st === 4) {
            if (now() - stepT < 900) return;
            r = clickKw(subSeq);
            if (r) { log('⑤ 提交：' + r); st = 5; stepT = now(); }
            else if (now() - stepT > 12000) { log('⑤ 没找到“确定/保存”按钮'); finished = true; return; }
            return;
        }
        if (st === 5) {
            if (now() - stepT < 1500) return;
            var t2 = allText();
            if (/完成|成功|已注册|已保存|registered|success|saved/i.test(t2)) {
                log('★ 注册成功（设备已回显成功信息）'); ok = true; finished = true; return;
            }
            if (/无输入|错误|失败|不能|无效|error|failed|invalid/i.test(t2)) {
                log('× 设备返回错误：请看网页上的红字提示'); finished = true; return;
            }
            if (now() - stepT > 12000) { log('？提交后没读到结果，请人工看一眼网页'); finished = true; return; }
            return;
        }
    }

    return {
        run: function (c) {
            cfg = c; L = []; st = 0; bi = 0; typed = 0; comboN = 0; lastCombo = 0; dbgDone = 0; confirmN = 0; loginN = 0; lastLogin = 0; preN = 0; selN = 0; finished = false; ok = false; t0 = now(); stepT = now();
            log('开始（品牌档：' + (c.brand || 'generic') + '）');
            setInterval(tick, 400);
            return 'started';
        },
        report: function () { return L.join('\n'); },
        done: function () { return finished ? (ok ? 'ok' : 'fail') : 'running'; }
    };
})();
'ready';








