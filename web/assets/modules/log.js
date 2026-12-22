/* 日志哨兵 LogSentry */
(function () {
    const A = App;

    /* ── 诊断知识库（按 Provider / 事件ID / 消息关键字匹配）── */
    const KB = [
        {
            test: (p, id, m) => /sidebyside/i.test(p) || /并行配置|激活上下文|side-by-side|dependent assembly/i.test(m),
            title: '并行配置错误（SideBySide 59/33）：缺少 VC++ 运行库或清单损坏',
            cause: '系统启动该程序时找不到它声明的「并行程序集」：最常见是没有安装对应版本的 Microsoft Visual C++ 运行库（x86 与 x64 要分别装），其次是程序自带的 manifest 或私有 DLL 被删除、被安全软件隔离。',
            steps: [
                '记下消息里的程序完整路径，确认是哪个软件、最近有没有升级或搬动位置。',
                '打开「程序和功能」，检查对应年份的 VC++ 运行库，x86 与 x64 都要装，装完重启。',
                '若是刚安装/升级的软件报错，卸载后重新安装，安装包会自带所需运行库。',
                '管理员运行 sfc /scannow，扫到 100% 后重启。',
                '仍报错时用下方按钮补齐 VC++ 运行库，或在「系统修复」跑一次 SFC + DISM。'
            ],
            actions: ['vcx64', 'vcx86', 'sfc', 'appwiz']
        },
        {
            test: (p, id, m) => (/windowsupdate|update orchestrator|wuau/i.test(p) && (id === 20 || id === 16 || /失败|failed|错误/i.test(m))),
            title: 'Windows 更新安装失败（WindowsUpdateClient 20/16）',
            cause: '更新包下载不完整（SoftwareDistribution 缓存损坏）、组件存储 WinSxS 有损坏、更新/BITS/加密服务被停用，或 C 盘空间不足，都会让更新反复失败。',
            steps: [
                '先看 C 盘剩余空间，至少留 10 GB，清理临时文件后再试。',
                '管理员运行 DISM /Online /Cleanup-Image /RestoreHealth 修复系统映像（5~20 分钟）。',
                '清理更新缓存：停 wuauserv → 删除 SoftwareDistribution\\Download → 启动服务（下方按钮一键完成）。',
                '设置 → 系统 → 疑难解答 → 其他疑难解答，运行「Windows 更新」疑难解答。',
                '仍失败就记下 KB 号，到 Microsoft 更新目录下载离线补丁手动安装。'
            ],
            actions: ['dism', 'wureset', 'wupdate', 'storage']
        },
        {
            test: (p, id, m) => /\.net runtime|netruntime/i.test(p) || id === 1026 || (/application error/i.test(p) && id === 1000),
            title: '应用程序崩溃（.NET Runtime 1026 / Application Error 1000）',
            cause: '消息里的「异常类型」与「出错模块」是关键：1026 多为程序自身未处理的 .NET 异常或缺少对应 .NET 运行库；1000 若出错模块是第三方 DLL（输入法、插件、安全软件注入），问题出在那个组件。',
            steps: [
                '记下「应用程序名 / 模块名 / 异常代码」，这三个词决定排查方向。',
                '若为 .NET 程序，安装对应版本的 .NET 桌面运行时后重启。',
                '到「程序和功能」修复或升级该程序；仍崩溃就彻底卸载重装。',
                '关闭该程序的第三方插件/加载项后再复现。',
                '出错模块是显卡或安全软件 DLL 时，更新显卡驱动、临时退出安全软件验证。'
            ],
            actions: ['appwiz', 'dotnet', 'sfc']
        },
        {
            test: (p, id, m) => /application hang/i.test(p) || (id === 1002 && /响应/i.test(m)),
            title: '应用程序无响应（Application Hang 1002）',
            cause: '程序长时间不响应被系统判定挂起：自身死锁、第三方插件冲突、等待磁盘或网络共享超时、运行库版本不匹配都会触发。',
            steps: [
                '打开任务管理器结束该程序残留进程。',
                '到「程序和功能」修复或升级该程序。',
                '禁用第三方插件/宏/加载项后再复现。',
                '若程序会打开网络共享或数据库，先确认不是卡在等网络超时。',
                '反复出现就卸载重装，并检查安全软件实时扫描是否拖慢了安装目录。'
            ],
            actions: ['taskmgr', 'appwiz', 'dotnet']
        },
        {
            test: (p, id, m) => (/kernel-power/i.test(p) && id === 41) || (/bugcheck/i.test(p) && id === 1001) || id === 6008 || /bugcheck|蓝屏/i.test(m),
            title: '非正常关机 / 蓝屏（Kernel-Power 41 · 6008 · BugCheck 1001）',
            cause: 'Kernel-Power 41 表示系统没走正常关机流程就掉电或死机（电源、内存、过热、驱动都可能）；6008 记录上次关机是意外的；BugCheck 1001 存的是蓝屏错误码。三条常一起出现，重点查供电与内存。',
            steps: [
                '记下 BugCheck 1001 的错误码与可疑驱动名：0x9F 多为电源管理，0x7E/0x50 多家内存与驱动。',
                '运行「Windows 内存诊断」→「立即重启并检查问题」。',
                '管理员运行 chkdsk C: /f /r，同意下次重启执行。',
                '在设备管理器更新或回滚显卡、芯片组驱动；关闭超频/XMP 观察。',
                '取消「启用快速启动」，再关机测试。'
            ],
            actions: ['mdsched', 'chkdsk', 'powercfg', 'sysprops']
        },
        {
            test: (p, id, m) => (p || '').toLowerCase().includes('service control manager') && [7000, 7001, 7009, 7011, 7023, 7024, 7031, 7034, 7043].includes(id),
            title: '服务启动失败 / 意外终止（服务控制管理器 7000/7009/7011/7031/7034）',
            cause: '7000/7009 是服务没能启动或启动超时（路径不对、依赖服务没起来、登录账户密码过期）；7011 是等待响应超时；7031/7034 表示服务自身崩溃退出。',
            steps: [
                '打开「服务」找到该服务，核对「可执行文件路径」指向的文件是否存在。',
                '查看「依存关系」，确认依赖服务已启动、启动类型不是「禁用」。',
                '管理员执行 net start "服务名"，按返回码判断：5=权限不足、1067=进程异常退出、1069=账户密码错。',
                '1069 在服务属性「登录」页重新输入账户与密码；5 需补「作为服务登录」权限。',
                '服务程序损坏时修复或重装对应软件，最后跑一次 SFC。'
            ],
            actions: ['services', 'sfc', 'dism']
        },
        {
            test: (p, id, m) => /disk|ntfs|volmgr|volsnap|storahci|stornvme|storport|partmgr|chkdsk/i.test(p) && ([7, 9, 11, 51, 52, 55, 98, 129, 137, 140, 161].includes(id) || /坏道|i\/o/i.test(m)),
            title: '磁盘 I/O 错误（Disk / Ntfs / volmgr 51/98/55/129）',
            cause: '51 表示磁盘 I/O 请求失败（坏道、数据线接触不良、SSD 掉盘），55、98 是 NTFS 结构损坏，129 是磁盘被重置（多为硬件或线材问题）。数据安全优先于修复。',
            steps: [
                '先把这块盘上的重要资料复制到别的盘或移动硬盘。',
                '管理员运行 chkdsk C: /f /r，同意下次重启执行。',
                '用 SMART 工具看重映射/待映射扇区是否不为 0，不为 0 就要准备换盘。',
                '台式机重插 SATA 数据线与电源线、换主板接口；笔记本 SSD 检查是否插紧。',
                'SSD 到厂商官网更新固件，主板存储驱动/BIOS 升到较新版本。'
            ],
            actions: ['chkdsk', 'diskmgmt', 'explorer', 'devmgmt']
        },
        {
            test: (p, id, m) => [153, 157].includes(id) || /空间不足|磁盘空间|disk full/i.test(m),
            title: '磁盘空间不足 / 卷异常（153/157）',
            cause: '系统卷剩余空间低于阈值：卷影副本、更新缓存或临时文件把盘写满，也可能卷本身处于「需要修复」状态。空间不足会让更新、打印、备份一起失败。',
            steps: [
                '打开「此电脑」看各分区剩余空间，C 盘建议保留 15% 或 20 GB 以上。',
                '存储设置 → 临时文件，勾选临时文件、下载、以前的 Windows 安装后清理。',
                '收一收占地方的：系统保护上限、Windows.old、休眠文件（powercfg /h off）。',
                '磁盘管理里确认卷状态，「需要修复」时运行 chkdsk C: /f。',
                '长期不够用就扩容或加盘，把数据与缓存目录迁到其他分区。'
            ],
            actions: ['storage', 'cleanmgr', 'diskmgmt', 'chkdsk']
        },
        {
            test: (p, id, m) => /dhcp|tcpip|dns|dnscache|netbt|ndis|wlan/i.test(p) && ([1001, 1003, 1014, 4087, 4227].includes(id) || /地址租约|地址冲突|解析/i.test(m)),
            title: '网络地址 / DNS 异常（DHCP · TCP/IP · DNS 1001/4227/1014/4087）',
            cause: '1014（名称解析超时）说明本机向 DNS 查询没有回应，多为 DNS 地址不可达或网络丢包；Dhcp 1001 表示拿不到或冲突了 IP；Tcpip 4227/4087 常是地址重复、端口耗尽。',
            steps: [
                '确认链路正常（网口灯、路由器指示灯），打开网络连接看适配器是否已连接。',
                '执行 ipconfig /release 再 /renew 重新获取地址。',
                '执行 ipconfig /flushdns，并把 DNS 改为 223.5.5.5 / 119.29.29.29 再试。',
                '路由器后台把 DHCP 地址池调大，或给本机设固定地址排除冲突。',
                '最后重置网络：netsh winsock reset 与 netsh int ip reset，然后重启。'
            ],
            actions: ['ippconfig', 'flushdns', 'winsock', 'ncpa']
        },
        {
            test: (p, id, m) => /printservice|print|spooler/i.test(p) && ([372, 4909, 808, 824, 842].includes(id) || /打印/i.test(m)),
            title: '打印后台处理程序异常（PrintService 372/808/4909）',
            cause: '372 是打印作业被后台处理程序放弃（队列卡了坏作业、驱动不匹配），808、4909 多为打印处理器或驱动加载失败。清空队列并用原厂驱动重装通常能解决。',
            steps: [
                '一键重启打印服务并清空 spool\\PRINTERS 队列。',
                '到「打印机和扫描仪」取消卡住的作业，再打印测试页。',
                '驱动不匹配就删除该打印机，到厂商官网下载对应型号与位数的驱动重装。',
                '网络打印机确认 IP 没变，必要时设固定 IP 并按 IP 重建端口。',
                '仍异常时用「打印雷达」做一次驱动体检与端口核对。'
            ],
            actions: ['spooler', 'printers', 'services']
        },
        {
            test: (p, id, m) => /time-service|w32time|time service/i.test(p) && ([36, 37, 38, 50, 129, 134].includes(id) || /时间/i.test(m)),
            title: '系统时间同步失败（Time-Service 129/134/50）',
            cause: '129、134 表示时间服务找不到可用时间源或与源偏差过大（时区被改、主板电池没电、UDP 123 被拦截）；50 是时间服务被异常停止。时间不准会连带 HTTPS 证书报错、域登录失败。',
            steps: [
                '先核对「日期和时间」里的时区（中国为 UTC+08:00）。',
                '确认 Windows Time（w32time）启动类型为「自动」且已启动。',
                '执行 w32tm /resync 立即同步。',
                '换国内时间源 ntp.aliyun.com，再重启 w32time 服务。',
                '仍不同步就检查防火墙是否放行出站 UDP 123；台式机换 CR2032 电池。'
            ],
            actions: ['w32tm', 'timedate']
        },
        {
            test: (p, id, m) => id === 10016 && /distributedcom|dcom/i.test(p),
            title: 'DCOM 组件权限不足（DistributedCOM 10016，多半无害）',
            cause: '某进程调用了没有对该账户开放「本地启动/本地激活」权限的 COM 组件。Windows 自带组件经常报这条，只要相关功能正常，属于已知噪音。',
            steps: [
                '先判断有没有实际故障：打印、蓝牙、商店应用正常时可以直接忽略。',
                '只有功能异常才处理：消息里会给出 CLSID/APPID 与账户名。',
                '运行 dcomcnfg 打开「组件服务 → 计算机 → 我的电脑 → DCOM 配置」。',
                '按 APPID 找到组件，在「安全 → 启动和激活权限」加入该账户并勾选本地启动/激活。',
                '改系统组件权限有风险，动之前先导出注册表备份。'
            ],
            actions: ['dcomcnfg', 'regedit']
        }
    ];

    function adviceFor(item) {
        const p = item.provider || '';
        const m = item.msg || '';
        const id = Number(item.id) || 0;
        for (const k of KB) {
            try { if (k.test(p, id, m)) return k; } catch (e) { }
        }
        return {
            title: '通用排查建议（未命中内置知识库）',
            cause: '这条事件不在内置常见故障清单里。绝大多数「错误 / 警告」是某个程序或驱动的一次性失败，先确认现象是否复现，再决定是否深入处理。',
            steps: [
                '记录事件发生时间，回想当时在做什么（安装、更新、插拔设备、断网）。',
                '同一来源、同一事件 ID 偶发一两次通常可以忽略；连续大量出现才需要处理。',
                '管理员运行 sfc /scannow 与 DISM /Online /Cleanup-Image /RestoreHealth 做一次系统体检。',
                '把消息里的程序名或驱动名复制出来搜索，确认是否有已知问题与新版修复。',
                '仍无法判断时，导出事件清单连同现象一并反馈给厂商或运维。'
            ],
            actions: ['eventvwr', 'sfc', 'dism']
        };
    }

    const ACTION_LABEL = {
        eventvwr: '打开事件查看器', appwiz: '程序和功能', services: '服务管理器', taskmgr: '任务管理器',
        devmgmt: '设备管理器', diskmgmt: '磁盘管理', ncpa: '网络连接', powercfg: '电源选项',
        timedate: '日期和时间', dcomcnfg: '组件服务', printers: '打印机设置', wupdate: 'Windows 更新',
        storage: '存储设置', mdsched: '内存诊断', cleanmgr: '磁盘清理', regedit: '注册表编辑器',
        sysprops: '系统属性', explorer: '资源管理器', vcx64: '下载 VC++ x64', vcx86: '下载 VC++ x86',
        dotnet: '下载 .NET 运行时', sfc: '运行 sfc /scannow', dism: '修复系统映像（DISM）',
        chkdsk: '检查磁盘 chkdsk', flushdns: '刷新 DNS', winsock: '重置 Winsock',
        spooler: '重启打印服务', w32tm: '立即同步时间', wureset: '清空更新缓存', ippconfig: '释放并续订 IP'
    };

    A.register({
        id: 'log',
        name: '日志哨兵',
        en: 'LogSentry · 系统日志采集与诊断',
        icon: 'log',
        async render(host) {
            const p = A.page(host, {
                title: '日志哨兵',
                sub: 'LogSentry · 采集系统与应用日志，双击事件查看「问题诊断与修复建议」',
                actions: [
                    {
                        text: '采集并分析', icon: 'play', kind: 'primary', id: 'btnCollect',
                        onClick: () => collect(7)
                    },
                    { text: '解析 EVTX', icon: 'folder', onClick: () => parseEvtx() },
                    { text: '完整报告', icon: 'external', onClick: () => openReport() },
                    { text: '导出 CSV', icon: 'download', onClick: () => exportCsv() },
                    { text: '清理数据', icon: 'trash', onClick: () => cleanData() }
                ]
            });

            /* 清理采集数据：列出 latest.js / 历史报告 / CSV / 体检报告，勾选删除 */
            async function cleanData() {
                let d;
                try { d = await A.api('/api/log/data-files'); } catch (e) { A.toast(e.message, 'err'); return; }
                const items = d.items || [];
                if (!items.length) { A.toast('数据目录里没有可清理的采集数据', 'err'); return; }
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:8px">
                    <div class="hint">共 ${items.length} 个文件，合计 ${A.fmtBytes(d.total || 0)}；取消勾选要保留的文件后点「删除选中」。</div>
                    <div id="cleanList" style="max-height:360px;overflow:auto;border:1px solid var(--line);border-radius:8px;padding:8px 10px"></div>
                </div>`);
                const list = A.$('#cleanList', body);
                items.forEach(f => {
                    const row = A.h(`<label class="check" style="display:flex;gap:8px;align-items:center;padding:5px 0;border-bottom:1px solid var(--line)">
                        <input type="checkbox" data-name="${A.esc(f.name)}" checked>
                        <span class="mono" style="flex:1;min-width:0;font-size:12px">${A.esc(f.name)}</span>
                        <span class="hint">${A.fmtBytes(f.size)}</span>
                        <span class="hint">${A.esc(f.time)}</span>
                    </label>`);
                    list.appendChild(row);
                });
                A.modal({
                    title: '清理日志数据', sub: '删除前请确认报告已导出或不再需要', icon: 'trash', width: 760, tone: 'warn',
                    body: body,
                    buttons: [
                        { text: '取消', onClick: c => c() },
                        {
                            text: '删除选中', kind: 'danger', onClick: async (close, btn, dlg) => {
                                const names = A.$$('input[type=checkbox]', dlg).filter(x => x.checked).map(x => x.dataset.name);
                                if (!names.length) { A.toast('请至少勾选一个文件', 'err'); return; }
                                const ok = await A.confirm('清理日志数据', `将删除 ${names.length} 个文件，删除后不可恢复。`, { okText: '删除', danger: true });
                                if (!ok) return;
                                try {
                                    const r = await A.api('/api/log/clean', { names });
                                    A.toast('已删除 ' + r.deleted + ' 个文件' +
                                        (r.failed && r.failed.length ? '，' + r.failed.length + ' 个失败' : ''), 'ok');
                                    close();
                                    loadLatest();
                                } catch (e) { A.toast(e.message, 'err'); }
                            }
                        }
                    ]
                });
            }

            const kpiHost = A.h('<div></div>');
            p.body.appendChild(kpiHost);
            const taskHost = A.h('<div></div>');
            p.body.appendChild(taskHost);
            const toolbar = A.h('<div class="toolbar"></div>');
            p.body.appendChild(toolbar);
            const gridHost = A.h('<div style="flex:1;min-height:0;display:flex;flex-direction:column"></div>');
            p.body.appendChild(gridHost);

            let analysis = null;
            let filterLevel = 'all';
            let hideNoise = false;
            let searchText = '';
            let tbl = null;

            function drawKpis() {
                kpiHost.innerHTML = '';
                if (!analysis || !analysis.exists) {
                    kpiHost.innerHTML = `<div class="notice teal">${A.icon('info', 16)}<div>还没有分析结果。点击右上角「采集并分析」，用内置 Get-WinEvent 采集最近 1/3/7/30 天的系统与应用程序日志。</div></div>`;
                    return;
                }
                const c = analysis.counts;
                A.kpis(kpiHost, [
                    { label: '事件总数', value: c.total, sub: '窗口 ' + analysis.windowDays + ' 天 · ' + analysis.generatedAt, tone: 'accent', onClick: () => { filterLevel = 'all'; drawToolbar(); apply(); } },
                    { label: '严重', value: c.critical, sub: 'Level 1', tone: c.critical ? 'err' : 'ok', onClick: () => { filterLevel = 'critical'; drawToolbar(); apply(); } },
                    { label: '错误', value: c.error, sub: 'Level 2', tone: c.error ? 'warn' : 'ok', onClick: () => { filterLevel = 'error'; drawToolbar(); apply(); } },
                    { label: '警告', value: c.warn, sub: 'Level 3', tone: '', onClick: () => { filterLevel = 'warn'; drawToolbar(); apply(); } },
                    {
                        label: '健康评分', value: analysis.health.score, sub: analysis.health.grade + ' · 无害告警 ' + (analysis.counts.noise || 0),
                        tone: analysis.health.score >= 90 ? 'ok' : analysis.health.score >= 60 ? 'warn' : 'err',
                        onClick: () => { hideNoise = true; drawToolbar(); apply(); }
                    }
                ]);
            }

            function drawToolbar() {
                toolbar.innerHTML = '';
                const sel = A.h(`<select class="select" style="width:130px">
                    <option value="all">全部级别</option>
                    <option value="critical">仅严重</option>
                    <option value="error">仅错误</option>
                    <option value="warn">仅警告</option>
                </select>`);
                sel.value = filterLevel;
                sel.addEventListener('change', () => { filterLevel = sel.value; apply(); });
                toolbar.appendChild(sel);

                const sw = A.h(`<label class="check"><input type="checkbox" ${hideNoise ? 'checked' : ''}> 隐藏无害告警（DCOM 10016 / CAPI2）</label>`);
                A.$('input', sw).addEventListener('change', e => { hideNoise = e.target.checked; apply(); });
                toolbar.appendChild(sw);

                const input = A.h('<input class="input" placeholder="搜索来源、事件ID、消息…" style="width:260px">');
                input.value = searchText;
                input.addEventListener('input', () => { searchText = input.value.trim(); apply(); });
                toolbar.appendChild(input);

                toolbar.appendChild(A.h('<div class="grow"></div>'));
                [1, 3, 7, 30].forEach(d => {
                    const b = A.h(`<button class="btn sm">最近 ${d} 天</button>`);
                    b.addEventListener('click', () => collect(d));
                    toolbar.appendChild(b);
                });
                const dlg = A.h(`<button class="btn sm primary">${A.icon('alert', 13)}诊断与修复建议</button>`);
                dlg.addEventListener('click', () => {
                    const row = tbl && tbl.getSelected();
                    if (!row) { A.toast('请先选中一条事件（也可直接双击）', 'err'); return; }
                    showAdvice(row);
                });
                toolbar.appendChild(dlg);
            }

            function filtered() {
                if (!analysis || !analysis.items) return [];
                let rows = analysis.items;
                if (filterLevel !== 'all') rows = rows.filter(r => r.level === filterLevel);
                if (hideNoise) rows = rows.filter(r => !r.noise);
                if (searchText) {
                    const q = searchText.toLowerCase();
                    rows = rows.filter(r => (String(r.provider) + ' ' + r.id + ' ' + r.msg).toLowerCase().includes(q));
                }
                return rows;
            }

            function apply() {
                if (!tbl) return;
                tbl.setRows(filtered());
            }

            function drawTable() {
                gridHost.innerHTML = '';
                tbl = A.table(gridHost, {
                    id: 'log.events',
                    flex: true,
                    rowKey: '__k',
                    maxHeight: '100%',
                    empty: analysis && analysis.exists ? '当前筛选条件下没有事件' : '还没有采集结果',
                    rowClass: r => (r.level === 'critical' ? '' : ''),
                    columns: [
                        { key: 't', label: '时间', width: 160, className: 'mono' },
                        {
                            key: 'level', label: '级别', width: 76, sort: r => ({ critical: 3, error: 2, warn: 1 }[r.level] || 0),
                            render: r => `<span class="badge ${r.level === 'critical' ? 'err' : r.level === 'error' ? 'warn' : 'line'}">${A.esc(r.levelText)}</span>`
                        },
                        { key: 'provider', label: '来源', width: 240 },
                        { key: 'id', label: '事件 ID', width: 80, align: 'right' },
                        { key: 'log', label: '日志', width: 90 },
                        {
                            key: 'msg', label: '消息', width: 520, render: r => {
                                const one = String(r.msg || '').split('\n')[0];
                                return (r.noise ? '<span class="badge line" style="margin-right:5px">噪音</span>' : '') + A.esc(one.length > 90 ? one.slice(0, 90) + '…' : one);
                            }
                        }
                    ],
                    onDblClick: row => showAdvice(row)
                });
                apply();
            }

            function showAdvice(item) {
                const adv = adviceFor(item);
                const actions = (adv.actions || []).slice(0, 4);
                const body = A.h(`<div style="display:flex;flex-direction:column;gap:12px">
                    <div class="kv">
                        <div class="k">时间</div><div class="v">${A.esc(item.t)}</div>
                        <div class="k">级别</div><div class="v">${A.esc(item.levelText)}</div>
                        <div class="k">来源</div><div class="v">${A.esc(item.provider)}</div>
                        <div class="k">事件 ID</div><div class="v">${A.esc(item.id)}</div>
                        <div class="k">日志</div><div class="v">${A.esc(item.log)}</div>
                    </div>
                    <div>
                        <div class="card-title" style="margin-bottom:6px">可能原因</div>
                        <div class="advice-cause">${A.esc(adv.cause)}</div>
                    </div>
                    <div>
                        <div class="card-title" style="margin-bottom:6px">处理步骤（按顺序）</div>
                        <ol class="steps">${adv.steps.map(s => `<li>${A.esc(s)}</li>`).join('')}</ol>
                    </div>
                    <div>
                        <div class="card-title" style="margin-bottom:6px">原始事件消息</div>
                        <div class="advice-raw">${A.esc(item.msg || '（无消息内容）')}</div>
                    </div>
                </div>`);
                const buttons = [
                    {
                        text: '复制诊断信息', kind: '', onClick: () => {
                            A.copyText([
                                '问题：' + adv.title,
                                '时间：' + item.t + '  级别：' + item.levelText + '  来源：' + item.provider + '  事件ID：' + item.id,
                                '可能原因：' + adv.cause,
                                '处理步骤：',
                                ...adv.steps.map((s, i) => (i + 1) + '. ' + s),
                                '原始消息：', item.msg || ''
                            ].join('\r\n'));
                        }
                    },
                    {
                        text: '打开事件查看器', kind: '', onClick: async () => {
                            await A.api('/api/action/run', { action: 'eventvwr' });
                            A.toast('已打开事件查看器', 'ok');
                        }
                    }
                ];
                actions.forEach((key, idx) => {
                    buttons.push({
                        text: ACTION_LABEL[key] || key, kind: idx === 0 ? 'primary' : '', onClick: async () => {
                            await A.api('/api/action/run', { action: key });
                            A.toast('已执行：' + (ACTION_LABEL[key] || key), 'ok');
                        }
                    });
                });
                A.modal({
                    title: adv.title,
                    sub: '问题诊断与修复建议',
                    icon: item.level === 'critical' || item.level === 'error' ? 'alert' : 'info',
                    tone: item.level === 'critical' || item.level === 'error' ? 'warn' : 'ok',
                    width: 860,
                    body: body,
                    buttons: buttons
                });
            }

            async function collect(days) {
                const btn = A.$('#btnCollect');
                if (btn) { btn.disabled = true; }
                taskHost.innerHTML = '';
                const card = A.h(`<div class="card" style="padding:10px 14px">
                    <div class="task-head" style="margin-bottom:7px"><b id="tkStage">正在创建采集任务…</b><span id="tkPct" class="hint">0%</span></div>
                    <div class="progress"><i id="tkBar" style="width:2%"></i></div>
                </div>`);
                taskHost.appendChild(card);
                const logHost = A.h('<div style="margin-top:8px"></div>');
                taskHost.appendChild(logHost);
                const lb = A.logBox(logHost, {});
                try {
                    const task = await A.api('/api/log/collect', { days: days, max: 2000 });
                    A.watchTask(task.id, {
                        onState(st) {
                            const s = A.$('#tkStage', card), pct = A.$('#tkPct', card), bar = A.$('#tkBar', card);
                            if (s) s.textContent = st.stage || '';
                            if (pct) pct.textContent = (st.progress || 0) + '%';
                            if (bar) bar.style.width = (st.progress || 0) + '%';
                        },
                        onLogs(logs) { lb.setLogs(logs); },
                        onDone(st) {
                            if (st.state === 'error') { A.toast('采集失败：' + st.stage, 'err'); }
                            else {
                                A.toast(`采集完成：${st.result.total} 条事件，健康评分 ${st.result.score}`, 'ok');
                                loadLatest();
                            }
                            if (btn) btn.disabled = false;
                            setTimeout(() => { taskHost.innerHTML = ''; }, 4000);
                        },
                        onError(e) { A.toast(e.message, 'err'); if (btn) btn.disabled = false; }
                    });
                } catch (e) {
                    A.toast(e.message, 'err');
                    taskHost.innerHTML = '';
                    if (btn) btn.disabled = false;
                }
            }

            async function parseEvtx() {
                const file = await A.pickPath({ title: '选择 .evtx 文件', mode: 'file', start: 'C:\\Windows\\System32\\winevt\\Logs' });
                if (!file) return;
                if (!/\.evtx$/i.test(file)) { A.toast('请选择 .evtx 文件', 'err'); return; }
                taskHost.innerHTML = '';
                const card = A.h(`<div class="card" style="padding:10px 14px">
                    <div class="task-head" style="margin-bottom:7px"><b id="tkStage">正在解析 EVTX…</b><span id="tkPct" class="hint">0%</span></div>
                    <div class="progress"><i id="tkBar" style="width:2%"></i></div>
                </div>`);
                taskHost.appendChild(card);
                const lb = A.logBox(A.h('<div style="margin-top:8px"></div>'), {});
                taskHost.appendChild(lb.el.parentElement);
                try {
                    const task = await A.api('/api/log/evtx', { path: file });
                    A.watchTask(task.id, {
                        onState(st) {
                            const s = A.$('#tkStage', card), pct = A.$('#tkPct', card), bar = A.$('#tkBar', card);
                            if (s) s.textContent = st.stage || '';
                            if (pct) pct.textContent = (st.progress || 0) + '%';
                            if (bar) bar.style.width = (st.progress || 0) + '%';
                        },
                        onLogs(logs) { lb.setLogs(logs); },
                        onDone(st) {
                            if (st.state === 'error') A.toast('解析失败', 'err');
                            else { A.toast('EVTX 解析完成：' + st.result.total + ' 条', 'ok'); loadLatest(); }
                            setTimeout(() => { taskHost.innerHTML = ''; }, 5000);
                        },
                        onError(e) { A.toast(e.message, 'err'); }
                    });
                } catch (e) { A.toast(e.message, 'err'); }
            }

            async function openReport() {
                try {
                    const d = await A.api('/api/log/report', {});
                    window.open(A.withKey(d.url), '_blank');
                } catch (e) { A.toast(e.message, 'err'); }
            }

            async function exportCsv() {
                const rows = filtered();
                if (!rows.length) { A.toast('没有可导出的事件', 'err'); return; }
                try {
                    const d = await A.api('/api/log/export', { items: rows.slice(0, 3000) });
                    A.modal({
                        title: '导出完成',
                        icon: 'download',
                        width: 560,
                        body: `<div class="hint">已导出 <b>${d.count}</b> 条事件到：</div>
                            <div class="advice-raw" style="max-height:80px;margin-top:8px">${A.esc(d.file)}</div>`,
                        buttons: [
                            { text: '打开所在文件夹', kind: '', onClick: async () => { await A.api('/api/action/reveal', { path: d.file }); } },
                            { text: '关闭', kind: 'primary', onClick: c => c() }
                        ]
                    });
                } catch (e) { A.toast(e.message, 'err'); }
            }

            async function loadLatest() {
                try {
                    analysis = await A.api('/api/log/latest');
                    if (analysis && analysis.items) {
                        analysis.items = analysis.items.map((r, i) => Object.assign({}, r, { __k: i + '|' + r.t + '|' + r.id }));
                    }
                    drawKpis();
                    drawToolbar();
                    drawTable();
                } catch (e) {
                    A.toast(e.message, 'err');
                }
            }

            await loadLatest();
        }
    });
})();
