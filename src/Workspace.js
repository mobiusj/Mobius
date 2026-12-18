(() => {
  if (window !== window.top || location.hostname !== '127.0.0.1' || location.pathname !== '/') return;
  localStorage.setItem('magpie.navLayout', 'top');
  // Package names, repository paths and community attribution belong to the upstream catalog.
  const labels = value => value.replace(/\b(?:cockpit[ -]tools|cc[ -]switch|(?<![./@-])magpie(?![-/:]|\.\w|\s*(?:社区|社群|community\b)))\b/gi, name => {
    if (/^cc/i.test(name)) return '配置库';
    if (/^cockpit/i.test(name)) return '账号管理';
    return 'Mobius';
  });
  // Keep editable data, protocol examples and the user's own documents intact.
  const excluded = [
    'script,style,code,pre,textarea,input,[contenteditable],.markdown,.session-message,.message-body,.mobius-review,.mobius-owner,.ag-diff',
    'a[href],#view-plugins,.pm-card,.pm-detail,.pm-by,.pm-recs,.plugin-slot,.mk,.mk-card,.mk-sheet'
  ].join(',');
  // Keep the original options and their save handlers as the source of truth.
  function syncSwitch(box) {
    const on = box.querySelector('[data-seg="on"]');
    const off = box.querySelector('[data-seg="off"]');
    if (!on || !off) return;
    if (!box.classList.contains('mobius-switch')) {
      box.classList.add('mobius-switch');
      box.setAttribute('role','switch');
      const label = box.closest('.row, .pref, .field')?.querySelector('.name, label');
      box.setAttribute('aria-label', label?.textContent.trim() || box.title || '开关');
      const toggle = () => (on.classList.contains('on') ? off : on).click();
      box.addEventListener('click', event => { if (event.target === box) toggle(); });
      box.addEventListener('keydown', event => {
        if (event.key === ' ' || event.key === 'Enter') {
          event.preventDefault();
          if (!event.repeat) toggle();
        }
      });
    }
    const checked = on.classList.contains('on');
    const disabled = (checked ? off : on).disabled;
    box.setAttribute('aria-checked', String(checked));
    box.setAttribute('aria-disabled', String(disabled));
    box.tabIndex = disabled ? -1 : 0;
  }
  // Match the workspace's own hint slots. Keep editor contents, user names,
  // third-party descriptions, keyboard events and accessibility metadata intact.
  function simplifyHint(node, element) {
    if (node.nodeType === Node.TEXT_NODE) {
      const text = node.data;
      if (element.matches('.lib-sets .lib-cardhead > .note, .note.lib-reaches')) {
        return text.replace(/ · (?:Ctrl\+S|⌘S)$/, '');
      } else if (element.matches('p.lib-aside')) {
        return text.replace(/\s*[(（](?:Ctrl\+R|⌘R)[)）]/, '');
      } else if (element.matches('.fallback .mchips > .hint')) {
        return text.replace(/^回车添加 /, '添加 ').replace(/^回車新增 /, '新增 ')
          .replace(/^Enter adds /, 'Add ').replace(/^Enter fügt (.*) hinzu$/, '$1 hinzufügen').replace(/^Enter で /, '');
      }
    } else if (element.hasAttribute('title') && /^(?:Drag |拖动|拖動|按住拖|ドラッグ|Ziehen )/.test(element.title)) {
      const title = element.title.replace(/ · [^·]*Alt\+[^·]*/, '');
      if (title !== element.title) element.title = title.trimEnd();
    }
  }
  function adapt(node) {
    const text = node.nodeType === Node.TEXT_NODE;
    if (text && !/magpie|cc[ -]switch|cockpit[ -]tools|Ctrl\+|⌘|Enter |回[车車]/i.test(node.data)) return;
    const element = text ? node.parentElement : node;
    if (!element?.closest || element.closest(excluded)) return;
    const hint = simplifyHint(node, element);
    if (hint !== undefined && hint !== node.data) node.data = hint;
    if (node.nodeType === Node.TEXT_NODE) {
      if (/^\s*(?:https?:\/\/|[a-z]:\\|~\/|magpie\s+\w+\s+--)/i.test(node.data)) return;
      const next = labels(node.data);
      if (next !== node.data) node.data = next;
    } else {
      if (element.matches('.segs[data-kind="off|on"]')) syncSwitch(element);
      for (const attr of ['aria-label','title','placeholder']) {
        const value = element.getAttribute(attr);
        if (value && !value.includes('://') && labels(value) !== value) element.setAttribute(attr, labels(value));
      }
    }
  }
  function markIcon(box) {
    const name=box.closest(".mk-card")?.querySelector(".mk-title")?.textContent?.toLowerCase() || "";
    const icons={image:"▧",browser:"◎",search:"⌕",recognition:"◉",memory:"◈",sessions:"◷",settings:"⚙",mailbox:"✉",artifacts:"◇",github:"GH",playwright:"▶",context7:"C7"};
    box.dataset.placeholder=Object.entries(icons).find(([key])=>name.includes(key))?.[1] || name.charAt(0).toUpperCase() || "✦";
    const img=box.querySelector("img");
    if(img?.complete && img.naturalWidth)img.dataset.loaded="1";
  }
  function visit(node) {
    adapt(node);
    if (node.nodeType !== Node.ELEMENT_NODE || node.matches(excluded)) return;
    if(node.classList.contains("mk-icon"))markIcon(node);
    else node.querySelectorAll(".mk-icon").forEach(markIcon);
    const tree = document.createTreeWalker(node, NodeFilter.SHOW_ELEMENT | NodeFilter.SHOW_TEXT);
    while (tree.nextNode()) adapt(tree.currentNode);
  }
  window.mobiusOwner = (row,agent) => {
    const label = agent.mobiusPeer || (agent.wired ? 'Mobius' : '');
    if (!label) return;
    const badge=document.createElement('span');
    badge.className='mobius-owner';
    badge.textContent=label;
    queueMicrotask(()=>row.querySelector('.who')?.append(badge));
  };
  window.mobiusReview = async (path,body) => {
    const match=/^agents\/(connect|disconnect)\/(.+)$/.exec(path);
    if (!match && path!=='set') return;
    const action=match?.[1] || 'set';
    const agent=match?.[2] || body.agent;
    const previous=document.querySelector('.mobius-review');
    if (previous) throw new Error('请先完成当前配置预览');
    const dialog=document.createElement('dialog');
    dialog.className='mobius-review';
    const add=(root,tag,text,cls='')=>{
      const el=document.createElement(tag);
      el.className=cls;
      el.textContent=text;
      root.append(el);
      return el;
    };
    const title=add(dialog,'h3','正在读取配置…');
    const list=add(dialog,'section','');
    const foot=add(dialog,'div','','bottom');
    add(foot,'span','重启客户端后生效');
    const cancel=add(foot,'button','取消');
    const apply=add(foot,'button',action==='disconnect'?'断开并还原':action==='set'?'应用更改':'确认接入','apply');
    apply.disabled=true;
    cancel.onclick=()=>dialog.close();
    apply.onclick=()=>dialog.close('yes');
    const closed=new Promise(resolve=>dialog.onclose=()=>{dialog.remove();resolve(dialog.returnValue==='yes');});
    document.body.append(dialog);
    dialog.showModal();
    let plan;
    try {
      plan=await api('mobius/preview',{agent,action,field:body?.field,value:body?.value});
      title.textContent=action==='disconnect'?'断开 '+plan.name+' 和 Mobius？':action==='set'?'修改 '+plan.name+' 配置？':'将 '+plan.name+' 接入 Mobius？';
      if(plan.peer)add(list,'p','当前由 '+plan.peer+' 管理。确认后将切换客户端配置。');
      for(const change of plan.changes || []){
        const file=add(list,'details','');
        file.open=true;
        add(file,'summary',change.path+(change.created?'　新增':change.removed?'　删除':'　修改'));
        for(const line of change.lines || []){
          if(line.was)add(file,'pre','− '+line.was,'minus');
          add(file,'pre',(line.op==='-'?'− ':'+ ')+line.text,line.op==='-'?'minus':'plus');
        }
      }
      if(!plan.changes?.length)add(list,'p',(plan.file || plan.name)+' · '+(plan.changes?'没有检测到文件差异':'无法生成逐行预览，请确认后继续。'));
      add(list,'p','保留资源库中的 MCP、技能和子代理。');
      if(agent==='codex')add(list,'p','保留供应商表，以便打开历史会话。');
      apply.disabled=false;
    } catch(e){dialog.close();throw e;}
    if(!await closed)throw new Error('已取消');
    return plan.revision;
  };
  const system=matchMedia('(prefers-color-scheme: dark)');
  let desktopDark;
  let lastTheme;
  window.mobiusAppearance = (dark,reduce) => {
    desktopDark = dark;
    document.documentElement.toggleAttribute('data-mobius-still',reduce);
    theme();
  };
  function theme(){
    const root=document.documentElement;
    const dark=root.dataset.theme ? root.dataset.theme==='dark' : system.matches;
    const mode=dark?'dark':'light';
    root.dataset.mobiusTheme=(desktopDark ?? dark)?'dark':'light';
    if(lastTheme===mode)return;
    lastTheme=mode;
    window.chrome.webview.postMessage('theme:'+mode);
  }
  system.addEventListener('change',theme);
  let last;
  // This note is owned by the desktop adapter. Upstream copies it to the
  // title before the normal observer skips third-party marketplace cards.
  function cleanMarketHints() {
    for (const hint of document.querySelectorAll('#view-library .mk[data-market] > .row-head > .mk-note')) {
      if (hint.textContent === '按 Enter 搜索在线目录') hint.textContent = '搜索在线目录';
      if (hint.title === '按 Enter 搜索在线目录') hint.removeAttribute('title');
    }
  }
  function reflect() {
    if (typeof view === 'string' && view === 'library') cleanMarketHints();
    if (new URLSearchParams(location.search).get('mode') === 'panel') return;
    if (typeof view === 'string' && view !== last) {
      last = view;
      window.chrome.webview.postMessage(view);
    }
  }
  function subscriptionsOnly(enabled) {
    document.documentElement.classList.toggle('mobius-subscriptions', enabled);
    if (!enabled) return;
    if (!adding && editing === null && !importing && !importingApps) {
      document.querySelector('#addProvider')?.click();
    }
    const input = document.querySelector('#addSheet input.find');
    if (input?.value) {
      input.value = '';
      input.dispatchEvent(new Event('input',{bubbles:true}));
    }
    document.querySelector('#view-providers').scrollTop = 0;
  }
  let session;
  let navigation = 0;
  let refreshing = false;
  window.mobiusRefresh = () => {
    if (typeof load !== 'function') return false;
    if (refreshing) return true;
    refreshing = true;
    const request = navigation;
    const panel = document.getElementById('view-' + view);
    const offset = panel?.scrollTop;
    load(true).finally(() => {
      refreshing = false;
      if (request === navigation && panel && !panel.scrollTop) panel.scrollTop = offset;
    });
    return true;
  };
  window.mobiusNavigate = async (key, ticket) => {
    const request = ++navigation;
    if (typeof show !== 'function') return;
    if (key === 'plugins' && !session) {
      window.pluginTabTo?.('installed');
      if (view === key) void window.loadPlugins?.();
    }
    const subscriptions = key === 'subscriptions';
    if (subscriptions) key = 'providers';
    subscriptionsOnly(false);
    if (view !== key) {
      const switching = show(key);
      // A pending discard confirmation must be visible to the user.
      Promise.resolve(switching).then(reflect,()=>{if(request===navigation)window.chrome.webview.postMessage("load-failed");});
    }
    if (subscriptions && view === key) {
      if (!providers) await loadProviders();
      if (request !== navigation || view !== key || !providers) return;
      subscriptionsOnly(true);
    }
    if (request !== navigation) return;
    document.documentElement.dataset.mobiusReady = 'true';
    window.mobiusReady = ticket;
    window.chrome.webview.postMessage('ready:' + ticket + ':' + view);
    last = null;
    reflect();
  };
  window.mobiusPreset = preset => {
    if (!preset.Endpoint || preset.Official || preset.RequiresLogin || editing !== null) return false;
    if (!/^https:\/\/[^\s{}]+$/.test(preset.Endpoint) && !/^http:\/\/(localhost|127\.0\.0\.1)(:|\/)/.test(preset.Endpoint)) return false;
    const field = { openai: 'chat', anthropic: 'anthropic', responses: 'responses', gemini: 'gemini' }[preset.Protocol];
    if (!field || !document.querySelector('#addSheet [data-pick="custom"]')) return false;
    const sameName = providers.providers.filter(p => !p.preset && !p.account &&
      p.name.trim().toLowerCase() === preset.Name.trim().toLowerCase());
    if (sameName.length > 1) {
      statusErr(new Error('多个自定义供应商同名，请先区分名称再使用预设。'));
      return true;
    }
    const models = preset.Model ? [preset.Model] : [];
    const existing = sameName[0];
    if (existing) {
      const ticket = navigation;
      const prompt = '将更新所选协议的地址和模型，保留其他设置及已有凭据。请核对接收方，保存后生效。';
      confirmAction('替换同名自定义供应商？', prompt, '预览替换').then(accepted => {
        if (!accepted || ticket !== navigation || view !== 'providers' || editing !== null) return;
        const current = providers.providers.find(p => p.id === existing.id);
        if (!current || current.name !== existing.name || current.preset || current.account || current[field] !== existing[field]) {
          statusErr(new Error('供应商已变化，请重新选择预设。'));
          return;
        }
        reEdit(current.id);
        if (!draft || editing !== current.id) return;
        draft.api = preset.Protocol;
        draft[field] = preset.Endpoint;
        if (models.length) draft.chosen = models;
        renderProviders();
      });
      return true;
    }
    reEdit({custom:true});
    if (!draft || !editing?.custom) return false;
    draft.name = preset.Name;
    draft.id = slug(preset.Name);
    draft.api = preset.Protocol;
    draft[field] = preset.Endpoint;
    draft.extra = models;
    renderProviders();
    document.querySelector('#modal .editor')?.scrollIntoView({block:'nearest'});
    return true;
  };
  function installModelRefresh() {
    const addProvider = document.getElementById('addProvider');
    if (!addProvider) return;
    const button = document.createElement('button');
    button.className = 'text mobius-model-refresh';
    button.textContent = '刷新模型列表…';
    const feedback = document.createElement('span');
    feedback.className = 'note mobius-model-status';
    feedback.setAttribute('role','status');
    addProvider.after(button, feedback);
    const canRefresh = () => view === 'providers' && providers && editing === null && !adding && !importing && !importingApps;
    button.onclick = async () => {
      if (button.disabled) return;
      if (!canRefresh()) {
        feedback.textContent = '请等待加载并结束编辑后再刷新。';
        return;
      }
      button.disabled = true;
      const ticket = navigation;
      const dialog = document.createElement('dialog');
      dialog.className = 'mobius-review mobius-model-consent';
      dialog.innerHTML = '<h3>仅本次联网刷新模型列表？</h3>' +
        '<section>先读取 models.dev/api.json 的公开目录和价格。随后仅向下列来源发送模型列表 GET 请求，可能携带凭证、账号标识和自定义请求头。接口费用以供应商规定为准。<p></p>跳过决策接口、插件、订阅账号及无法确认的列表来源。仅查询列表，禁止推理探测和重定向。</section>' +
        '<div class="bottom"><button class="cancel" autofocus>取消</button><button class="apply">确认本次刷新</button></div>';
      let snapshot;
      try {
        snapshot = await api('mobius/catalog', {});
      } catch {
        feedback.textContent = '供应商读取失败，请重试。';
        button.disabled = false;
        return;
      }
      if (!canRefresh() || ticket !== navigation || !snapshot?.ticket || !Array.isArray(snapshot.recipients)) {
        button.disabled = false;
        return;
      }
      dialog.querySelector('p').textContent = '本次供应商 · ' + (snapshot.recipients.join('、') || '暂无');
      dialog.querySelector('.cancel').onclick = () => dialog.close();
      dialog.querySelector('.apply').onclick = () => dialog.close('yes');
      document.body.append(dialog);
      try {
        const closed = new Promise(resolve => dialog.onclose = resolve);
        dialog.showModal();
        await closed;
        if (dialog.returnValue !== 'yes') return;
        dialog.remove();
        if (!canRefresh() || ticket !== navigation) {
          feedback.textContent = '页面或供应商已变化，请重新核对。';
          return;
        }
        feedback.textContent = '正在刷新模型列表…';
        const updated = await api('sync', {ticket: snapshot.ticket});
        const refreshed = new Map(updated.rows.map(row => [row.id, row]));
        if (ticket === navigation && canRefresh() && refreshed.size) {
          providers.providers = providers.providers.map(row => refreshed.get(row.id) ?? row);
          renderProviders();
        }
        const count = snapshot.recipients.length;
        let message = '公开目录已刷新';
        if (count) message += '，供应商列表成功 ' + refreshed.size + '/' + count;
        if (updated.partial) message += '。' + updated.partial + ' 家供应商的部分密钥查询失败，已保留原列表';
        if (refreshed.size < count) message += '。请检查网络、密钥和列表地址后重试';
        feedback.textContent = message + '。';
      } catch (error) {
        feedback.textContent = error.changed ? '供应商已变化或确认已过期，请重新核对。' : '刷新失败，请检查网络后重试。';
      } finally {
        dialog.remove();
        button.disabled = false;
      }
    };
  }
  document.addEventListener('DOMContentLoaded', () => {
    // Only this view's directory requests share a lifetime. Local plugin changes stay available offline.
    const directory = /^plugins\/(agents|listings|github|npm|git|changes|market|search|page|counts|check|like)(\?|$)/;
    const localApi = window.api;
    window.api = async (path, body, heads, signal) => {
      if (!directory.test(path)) {
        try { return await localApi(path, body, heads, signal); }
        catch (error) {
          if (error.name === 'AbortError') throw error;
          if (path === 'plugins') {
            error.message = '读取插件失败，请刷新后重试。';
            if (view === 'plugins') statusErr(error);
          } else if (error.status >= 500 || /https?:|127[.]0[.]0[.]1|localhost|[a-z]:[\\/]|stack trace|exception|at .+:[0-9]+/i.test(error.message)) {
            error.message = '操作未完成，请核对本机设置后重试。';
          }
          throw error;
        }
      }
      if (!session || view !== 'plugins') throw new Error('请先允许本次访问在线插件目录。');
      const current = session.signal;
      const result = await localApi(path, body, heads, signal ? AbortSignal.any([signal,current]) : current);
      current.throwIfAborted();
      return result;
    };
    window.mobiusPluginAccess = enabled => {
      session?.abort();
      session = enabled && view === 'plugins' ? new AbortController() : undefined;
      if (view !== 'plugins') return;
      window.pluginTabTo?.(session ? 'discover' : 'installed');
      void window.loadPlugins?.();
    };
    installModelRefresh();
    theme();
    new MutationObserver(theme).observe(document.documentElement,{attributes:true,attributeFilter:['data-theme']});
    const style = document.createElement('style');
    style.textContent = `
      html:root[data-mobius-theme="light"] {
        color-scheme:light; --bg:#eef3fc; --card:#fcfdff; --card-2:#f4f6fd; --pill:#e8eefb;
        --fg:#14203c; --fg-2:#34466c; --muted:#475676; --line:#cdd8ec; --line-2:#dbe4f4;
        --accent:#304eb7; --accent-soft:#e1e8fc; --sel:#dce7ff; --seg-track:#dfe7f7; --mark:#213a88;
        --pill-hover:#d8e4ff; --ctl-fg:#354975; --action:#101f47; --on-action:white; --red:#b32859;
        --surface:linear-gradient(130deg,#fbfcffec,#eaf0fcdf 60%,#e4ebfbe6);
      }
      html:root[data-mobius-theme="dark"] {
        color-scheme:dark; --bg:#141e32; --card:#1e293f; --card-2:#253350; --pill:#2b395f;
        --fg:#eef2ff; --fg-2:#d2ddfa; --muted:#b7c4dd; --line:#405070; --line-2:#354362;
        --accent:#aac2ff; --accent-fg:#101f47; --accent-soft:#2b395f; --sel:#35466b; --seg-track:#121929; --mark:#c9d7ff;
        --pill-hover:#35466b; --ctl-fg:#cfdbf8; --action:#bed0ff; --on-action:#101f47; --red:#ff9bbb;
        --pop-bg:#1e293f; --surface:linear-gradient(130deg,#1a2641,#121929 70%,#192341);
      }
      html[data-mobius-theme="dark"] .mobius-review .plus {background:#153835;color:#a9efd5}
      html[data-mobius-theme="dark"] .mobius-review .minus {background:#432632;color:#ffb4bc}
      body .mk-icon {position:relative;isolation:isolate;background:var(--sel)!important;color:var(--accent)}
      body .mk-icon::before {content:'✦';display:grid;place-items:center;position:absolute;inset:0;font:bold 20px 'Segoe UI Symbol';z-index:-1}
      body .mk-card .mk-icon[data-placeholder]::before {content:attr(data-placeholder);z-index:0;pointer-events:none}
      body .mk-icon.mono::before, body .mk-icon:has(img[data-loaded])::before {content:none!important}
      body .mk-icon img {background:transparent}
      .mobius-discovery:not([hidden]) {display:flex;align-items:center;gap:6px;flex-wrap:wrap;padding:10px 12px;border:1px solid var(--line);border-radius:11px;background:var(--card)}
      .mobius-discovery [role=status] {flex:1 1 260px;line-height:1.6;color:var(--muted);overflow-wrap:anywhere}
      .mobius-discovery button {color:var(--accent);background:var(--pill)}
      .mobius-discovery .mobius-retry {color:white;background:#197ca8}
      .mobius-owner {display:block;font-size:11px;color:var(--accent);margin-top:3px}
      dialog.mobius-review {box-sizing:border-box;width:min(700px,96vw);max-height:90vh;background:var(--card);color:var(--fg);border:1px solid var(--line);border-radius:16px;padding:0;box-shadow:0 18px 52px #10293830}
      .mobius-review::backdrop {background:#12364942}
      .mobius-review h3,.mobius-review .bottom {padding:16px 22px;margin:0;border-bottom:1px solid var(--line)}
      .mobius-review section {padding:6px 22px;max-height:55vh;overflow:auto;font-size:13px;color:var(--muted)}
      .mobius-model-status {flex:1 1 270px;line-height:1.55;color:var(--muted);overflow-wrap:anywhere}
      .mobius-model-status:empty {display:none}
      .mobius-model-consent p {overflow-wrap:anywhere;line-height:1.6;color:var(--fg)}
      .mobius-review details {margin:10px 0;border:1px solid var(--line);border-radius:9px;overflow:hidden}
      .mobius-review summary,.mobius-review pre {padding:8px 12px;font:13px/1.45 Consolas,monospace;white-space:pre-wrap;overflow-wrap:anywhere;margin:0}
      .mobius-review summary {cursor:pointer;color:var(--fg);font-weight:600}
      .mobius-review .minus {background:#fff2f1;color:#a33138;text-decoration:line-through}
      .mobius-review .plus {background:#eafaf3;color:#116545}
      .mobius-review .bottom {display:flex;align-items:center;gap:8px;border-top:1px solid var(--line);flex-wrap:wrap}
      .mobius-review .bottom span {margin-right:auto;font-size:12px;color:var(--muted)}
      .mobius-review button {cursor:pointer;border-radius:7px;padding:7px 13px;background:var(--pill);color:var(--fg)}
      .mobius-review button.apply {background:#197ca8;color:white}
      .mobius-review button:disabled {opacity:.5}
      body,button,input,select,textarea {font-family:'Segoe UI','Microsoft YaHei UI',sans-serif}
      body .row-menu .rm-key, body .lib-mempickbar > .lib-pickn.none {display:none}
      body.web.window header.top, #side, #ptabs, #wincap, #setTab-about, #setPage-about, #navPagesRow, #birdRow {display:none!important}
      body.web.window {padding-left:0!important; --head-h:0px!important; --side-w:0px!important}
      .mobius-subscriptions #view-providers:has(#addSheet:not([hidden])) > :not(#addSheet),
      .mobius-subscriptions #addSheet > .row-head,
      .mobius-subscriptions #addSheet .tiles > .kind,
      .mobius-subscriptions #addSheet .tiles > .grid:not([data-subscriptions]),
      .mobius-subscriptions #addSheet .tiles > .kind-row,
      #updateProxyRow, #view-agents .profiles {display:none!important}
      .mobius-subscriptions #addSheet .grid[data-subscriptions] {gap:12px; margin:4px 0}
      .mobius-subscriptions #addSheet .grid[data-subscriptions] > button {
        background:var(--card);border:1px solid var(--line);border-radius:10px;padding:14px;
      }
      .mobius-subscriptions #addSheet .grid[data-subscriptions] > button:hover {background:var(--sel)}
      html:root[data-mobius-theme] {background:transparent!important;--faint:var(--muted);--find-gap:12px}
      body.web.window,body.panel {
        background:var(--surface)!important; color:var(--fg); border-radius:20px;
        clip-path:inset(0 round 20px); box-shadow:inset 0 0 0 1px color-mix(in srgb,var(--card) 70%,transparent);
      }
      body.web.window .view {padding-inline:18px; padding-block:12px 16px}
      body.web.window :is(.list,.card,.sheet,.set-page .group,.pm-card,.pm-hero,.pm-rank) {border-radius:16px}
      body.web.window :is(.modal .dialog,dialog,.mk-sheet,.pm-detail) {border-radius:20px;box-shadow:0 18px 48px #101f4733}
      body.web.window dialog::backdrop,body.web.window .modal {background:#101f4745;border-radius:20px;backdrop-filter:none}
      body.web.window :is(.pm-find,.segs:not(.mobius-switch),.pop,.mask-try-in) {border-radius:12px}
      body.web.window .pm-row {padding:12px 16px;min-height:54px}
      body.web.window .pm-row .name {font-size:14px}
      body.web.window .pm-none b {font-size:17px}
      body.web.window :is(.pm-none .pm-act,.msk-card button.primary) {border-radius:11px;min-height:34px;padding-inline:16px}
      body.web.window .lib-install input {text-overflow:ellipsis}
      body.web.window .view::-webkit-scrollbar-thumb {background:var(--line);border-radius:8px}
      body.web.window .pm-row.off :is(.who,.pm-logo) {opacity:1;color:var(--muted)}
      body.web.window :is(.msk-card,.msk-demo) {border-radius:18px}
      body.web.window .pm-find input {border:0!important;box-shadow:none!important}
      body.web.window .action-confirm button.text {min-width:70px;min-height:32px;border-radius:10px}
      html[data-mobius-still] *,html[data-mobius-still] *::before,html[data-mobius-still] *::after {
        animation-duration:.001ms!important;animation-iteration-count:1!important;transition-duration:0s!important;scroll-behavior:auto!important;
      }
      body.web.window button:is(.primary,.apply,.mobius-retry):not(.danger-fill) {background:var(--action);color:var(--on-action);border-radius:10px}
      body.web.window .action-confirm .text.danger-fill {background:#b32859;color:white;border-radius:10px}
      body.web.window :is(button,input,textarea,[tabindex]):focus-visible {outline:2px solid var(--accent);outline-offset:1px}
      body.web.window .list > .row:not(.selected):is(.pref,.agent,.provider,.stat) {
        min-height:38px; padding-block:5px;
      }
      body.web.window .view :is(button.text,button.pick,.seg button,.set-tab) {border-radius:7px}
      body.web.window .view .seg {border-radius:9px}
      body.web.window #setTabs {gap:4px; padding:4px; flex-wrap:wrap; height:auto}
      body.web.window #setTabs [role=tab] {min-height:32px;padding:5px 10px;font-size:13px;font-weight:500;line-height:20px;border-radius:8px}
      html:root[data-mobius-theme="light"] #setTabs [role=tab][aria-selected=true] {background:#dcecff;color:#194fa5;font-weight:600}
      body .segs.mobius-switch, body .lib-switch {
        box-sizing:border-box; position:relative; flex:0 0 44px; width:44px; height:24px; min-width:44px;
        cursor:pointer; padding:0; border:0; border-radius:12px; background:#a7b9cf;box-shadow:none;
      }
      body .segs.mobius-switch > *, body .segs.mobius-switch::before {display:none!important}
      body .segs.mobius-switch::after, body .lib-switch > i {
        content:'';position:absolute;left:3px;top:3px;width:18px;height:18px;border-radius:50%;
        background:#fff;pointer-events:none;transform:none;box-shadow:none;
      }
      body .segs.mobius-switch[aria-checked=true], body .lib-switch.on {background:#4471d5}
      body .segs.mobius-switch[aria-checked=true]::after, body .lib-switch.on > i {transform:translateX(20px)}
      body .mobius-switch:focus-visible,body .lib-switch:focus-visible {outline:2px solid var(--accent);outline-offset:2px}
      body .mobius-switch[aria-disabled=true] {opacity:.55;cursor:default}
      @media(prefers-reduced-motion:no-preference) {
        body .mobius-switch::after,body .lib-switch > i {transition:transform 110ms ease-out}
      }
      html:root[data-mobius-theme="light"] .view :is(.row.provider,.row.agent,.row.pref,.row.stat):hover:not(.selected) {background-color:#eaf3ff}
      html:root[data-mobius-theme="light"] .view :is(button.text,button.pick):hover:not(.primary,:disabled,.on,.danger) {
        background-color:#e4f2ff; color:#245daa;
      }
      html:root[data-mobius-theme="light"] .view :is(.seg button.on,.set-tab.on) {color:#194ec5}
      body.web.window .view :is(input[type=search],input.find) {border-radius:8px; min-height:29px}
      body.web.window #addSheet .tiles .grid {column-gap:9px;row-gap:5px}
      body.web.window #addSheet .tiles .grid > button.tile {border-radius:9px}
      body.web.window .view .row-head {margin-block:5px}
      html:root[data-mobius-theme="light"] .view :is(.list,.card,.sheet:not([hidden])) {
        background:linear-gradient(145deg,#fffffffa,#f6f8ffdf);
        border:1px solid #ffffffee;box-shadow:0 2px 6px #245eae0c;
      }
      html:root[data-mobius-theme="light"] .view :is(input[type=search],input.find,select,.seg) {
        border:1px solid #bcd6fa;box-shadow:inset 0 1px 0 #ffffffc9;
      }
      html:root[data-mobius-theme="light"] .view :is(input,textarea,select):focus-visible {
        outline:2px solid #2461d6;outline-offset:1px;
      }
      html:root[data-mobius-theme="light"] #addSheet .tiles .grid > button.tile {
        background:#eff6ffde;border:1px solid #fff; padding-inline:10px;
      }
      html:root[data-mobius-theme="light"] #addSheet .tiles .grid > button.tile:hover {background:#d9eaff; border-color:#83aff4}
      @media(min-width:540px) and (max-width:800px) {
        body.web.window #view-settings .row.pref > .who {flex:1 1 175px; min-width:0}
        body.web.window #view-settings .row.pref .segs {margin-left:auto}
      }
      @media(max-width:800px) {
        body.web.window .view {padding-inline:12px}
        .mobius-subscriptions #addSheet .grid[data-subscriptions] {grid-template-columns:repeat(2,minmax(0,1fr))}
      }
      body.web.window :focus-visible {outline-color:var(--accent)}
      body.panel {height:100vh}
      body.panel .view {padding:5px 7px 12px;overflow-y:auto}
      body.panel footer,body.panel #panelFoot,body.panel .profiles {display:none!important}
    `;
    document.head.append(style);
    document.title = 'Mobius';
    document.addEventListener('load',e=>{if(e.target.matches?.('.mk-icon img'))e.target.dataset.loaded='1';},true);
    visit(document.body);

    new MutationObserver(changes => {
      const added=new Set();
      for (const change of changes) {
        if (change.type === 'childList') change.addedNodes.forEach(node=>{if(node.isConnected)added.add(node);});
        else if (change.attributeName === 'aria-pressed' || change.attributeName === 'disabled') {
          const box = change.target.parentElement;
          if (box?.matches('.mobius-switch')) syncSwitch(box);
        } else adapt(change.target);
      }
      for (const node of added) {
        let ancestor=node.parentElement;
        while(ancestor && !added.has(ancestor))ancestor=ancestor.parentElement;
        if(!ancestor)visit(node);
      }
      reflect();
    }).observe(document.body, {childList:true,subtree:true,characterData:true,attributes:true,attributeFilter:['title','aria-label','placeholder','hidden','aria-pressed','disabled']});
    reflect();
  });
})();
