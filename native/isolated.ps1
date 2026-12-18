$replace[(Join-Path $Source 'internal/library/mobius_workspace.go')]=Join-Path $PSScriptRoot 'workspace.go'
$replace[(Join-Path $Source 'mobius_assignment_test.go')]=Join-Path $PSScriptRoot '../tests/assignment_test.go'
$replace[(Join-Path $Source 'mobius_catalog_test.go')]=Join-Path $PSScriptRoot '../tests/catalog_test.go'
# Overlay the pinned upstream files. Stop the build if a contract changes.
function Edit-EngineFile([string]$relative,[hashtable]$changes) {
    $path=Join-Path $Source "internal/$relative"
    $text=[IO.File]::ReadAllText($path).Replace("`r",'')
    foreach($pair in $changes.GetEnumerator()) {
        $key=$pair.Key.Replace("`r",'')
        if(!$text.Contains($key)){ throw "Upstream changed in $relative at $key" }
        $text=$text.Replace($key,$pair.Value)
    }
    $target=Join-Path $build ($relative.Replace('/','-'))
    [IO.File]::WriteAllText($target,$text)
    $replace[$path]=$target
}
$replace[(Join-Path $Source 'internal/groupshare/mobius_gallery.go')]=Join-Path $PSScriptRoot 'gallery.go'
$replace[(Join-Path $Source 'internal/gateway/mobius_evidence.go')]=Join-Path $PSScriptRoot 'evidence.go'
$replace[(Join-Path $Source 'internal/gateway/mobius_admission.go')]=Join-Path $PSScriptRoot 'admission.go'
Edit-EngineFile 'gateway/oneport.go' @{
    's.front = socketEntry(s.dumpFirst(lanGuard(s.Handler())))'='s.front = mobiusAdmission(socketEntry(s.dumpFirst(lanGuard(s.Handler()))))'
}
$replace[(Join-Path $Source 'internal/gateway/mobius_evidence_test.go')]=Join-Path $PSScriptRoot '../tests/evidence_test.go'
$replace[(Join-Path $Source 'internal/gateway/mobius_loopback_test.go')]=Join-Path $PSScriptRoot '../tests/loopback_test.go'
# Propagate directory cancellation to the underlying requests and discard late cache writes.
Edit-EngineFile 'plugin/market.go' @{
    'context.WithoutCancel(ctx)'='ctx'
    'if marketList != nil && !marketAt.IsZero() {
		defer marketMu.Unlock()
		return marketList, marketErr
	}'=''
    'if err == nil {
		marketList, marketAt, marketErr'='if ctx.Err()!=nil { return }
    if err == nil {
        marketList, marketAt, marketErr'
    'if err != nil && !errors.Is(err, errNotFound) {'='if bg.Err()!=nil { return }
                if err != nil && !errors.Is(err, errNotFound) {'
    'said := hit && !e.missingStale(time.Hour)'=''
    'hold := !said || age == 0 || wait'='hold := true'
}
Edit-EngineFile 'plugin/github.go' @{
    'bg := context.WithoutCancel(ctx)'='bg := ctx'
    'if read {
				readMu.Lock()'='if read && bg.Err()==nil {
                readMu.Lock()'
    'if l, whole, missing, err := askListOrGitHub(ctx, last); err == nil {'='l, whole, missing, err := askListOrGitHub(ctx, last)
    if ctx.Err()!=nil {return last,ctx.Err()}
    if err == nil {'
}
Edit-EngineFile 'plugin/changes.go' @{
    'context.WithoutCancel(ctx)'='ctx'
    'if err == nil {
		changesAll = all'='if ctx.Err()!=nil {changesReading=nil;changesMu.Unlock();close(done);return}
    if err == nil {
        changesAll = all'
}
Edit-EngineFile 'plugin/dist.go' @{
    'context.WithoutCancel(ctx)'='ctx'
    'idx, err := readDistIndex(c)'='idx, err := readDistIndex(c)
    if ctx.Err()!=nil {err=ctx.Err()}'
}
Edit-EngineFile 'gateway/gateway.go' @{
    # Even a disabled npm entry causes a registry lookup, independently of the desktop preference.
    # Keep the explicitly invoked plugin update handlers and local change watcher.
    'bg.Go("plugin.KeepUpdated", func() { plugin.KeepUpdated(ctx) })'=''
    'bg.Go("plugin.KeepBunUpdated", func() { plugin.KeepBunUpdated(ctx) })'=''
    # Keep the selected listener only. Explicit LAN sharing uses the primary listener.
    'bg.Go("serveWSL", func() { s.serveWSL(ctx, srv) })'=''
    'capture.live = liveBegin(inflightOf(r.Context()), call.Model, from)'=@'
replyEvidence := projectCall(r, call, metadata, body)
    var evidenceTrace projectTrace
    var evidenceTarget provider.Provider
    var evidenceQueue int64
    var evidenceTries int
    if replyEvidence != nil {
        defer func(){replyEvidence.finish(call,evidenceTarget,evidenceQueue,evidenceTries,evidenceTrace)}()
    }
    capture.live = liveBegin(inflightOf(r.Context()), call.Model, from)
'@
    'inLane += inOwn'=@'
inLane += inOwn
                if replyEvidence != nil && inLane > 0 {
                    released := time.Now()
                    evidenceTrace.add("queue",call.Time,released.Add(-inLane),released,"",0)
                }
'@
    'ended = time.Now()
		try := Try{ID: c.rest'=@'
ended = time.Now()
        if replyEvidence != nil {
            evidenceTrace.attempt(call,c.p,began,ended,&nt)
        }
        try := Try{ID: c.rest
'@
    'call.Masked = s.trace.maskedOf(tr)'=@'
call.Masked = s.trace.maskedOf(tr)
    evidenceTarget, evidenceQueue, evidenceTries = lastTried, queuedMs, tries
'@
    'log.Printf("%s %s → %s (%s→%s) %d %dms %s", c.Model, c.Provider, c.Provider, c.From, c.To, c.Status, c.Millis, c.Error)'='log.Printf("gateway status %d after %d ms",c.Status,c.Millis)'
    '} else if line, ok := failedCallLine(c, time.Now()); ok {'='} else if _, ok := failedCallLine(c, time.Now()); ok {'
    'log.Print(line)'='log.Printf("gateway failure %d after %d ms",c.Status,c.Millis)'
}
Edit-EngineFile 'gui/groups_share.go' @{
    'u = map[string]groupshare.Update{}'='fail(rw,err);return true'
    'case "community":'=@'
case "gallery-clear":
        writeJSON(rw, groupshare.ClearPublicPage(b.Sort))
    case "gallery-cache":
        writeJSON(rw, groupshare.ReadPublicPage(b.Sort))
    case "community":
'@
    'writeJSON(rw, g)'=@'
reply := groupshare.CachedGallery{Gallery:g}
        if b.Page == 0 && b.Q == "" && ctx.Err() == nil {
            reply.At = groupshare.SavePublicPage(b.Sort,g)
        }
        writeJSON(rw, reply)
'@
}
Edit-EngineFile 'groupshare/groupshare.go' @{
    'mine, from, liked := Shared(), Sources(), Liked()'=@'
return localGallery(g), nil
}
func localGallery(g Gallery) Gallery {
    mine, from, liked := Shared(), Sources(), Liked()
'@
    'return g, nil'='return g'
    'import ('='import ("sync/atomic"'
    'func ask(ctx context.Context,'='var MobiusPort atomic.Int32
func ask(ctx context.Context,'
    'context.WithTimeout(ctx, 20*time.Second)'='context.WithTimeout(ctx, 6*time.Second)'
    'res, err := http.DefaultClient.Do(req)'=@'
client:=http.DefaultClient
    if port:=MobiusPort.Load();port>0 && method==http.MethodGet && token=="" {
        tr:=&http.Transport{Proxy:http.ProxyURL(&url.URL{Scheme:"http",Host:fmt.Sprintf("127.0.0.1:%d",port)})}
        defer tr.CloseIdleConnections()
        client=&http.Client{Transport:tr}
    }
    res, err := client.Do(req)
'@
}
Edit-EngineFile 'gui/assets/plugins/routing/client.js' @{
    'queueMicrotask(askUpdates);'=''
    'gal.title = t("Group gallery");'='gal.title = "在线发现";'
    'galSec.append(galHead, galBody);'=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'gallery.js'))
    'const r = await api("groups/community", ask);'='const r = await mobiusDiscover(ask);'
    'gComm.err = e.message;'='gComm.err = e.name === "TimeoutError" ? "在线发现超时（6 秒）" : "在线目录暂时不可用";'
    'galSec.classList.toggle("open", !!galShown);'='galSec.classList.toggle("open", !!galShown); mobiusFeedback();'
    'open() { return window.routingGalleryOpen?.(); },'='open() { return window.routingGalleryOpen?.(); }, leave() { window.mobiusStopDiscovery?.(); },'
    '{ name: groups.links?.[g.id] ? "Shared…"'=@'
{ name: "复制为文本", literal: true, icon: COPY_ICON, tip: "本地复制路由组文本", run: () => copyAsText(g, null) },
      { name: groups.links?.[g.id] ? "Shared…"
'@
    'galQ.oninput = () => { clearTimeout(galTimer);'='galQ.oninput = () => { window.mobiusStopDiscovery(); gComm.q = galQ.value.trim(); gComm.list = null; gComm.more = false; gComm.err = ""; cachedAt = 0; renderGallery();'
    'gComm.busy = ask;'='clearTimeout(galTimer); gComm.busy = ask;'
    'if (gComm.err && !gComm.list) parts.push(none(t("Couldn''t reach usemagpie.ai: {error}", { error: gComm.err })));'='if (gComm.err && !gComm.list) parts.push(none("可返回我的路由组继续编辑，或刷新在线发现。"));'
    'let gUpdates = null, gUpdatesAsked = false;'='let gUpdates = null;'
    'if (gUpdatesAsked || !groups || !Object.keys(groups.from || {}).length) return;'='if (!groups || !Object.keys(groups.from || {}).length) return 0;'
    'gUpdatesAsked = true;'=''
    'try { gUpdates = (await api("groups/updates", {})).updates || {}; } catch { return; }'='gUpdates = (await api("groups/updates", {})).updates || {};'
    'if (Object.keys(gUpdates).length) renderGroups();'='renderGroups(); return Object.keys(gUpdates).length;'
}
# Display cached exchange rates or the upstream offline estimate without a background request.
Edit-EngineFile 'fx/fx.go' @{
    'recent := !failed.IsZero() && time.Since(failed) < retryAfter'='recent := true'
    'if r.Stale() && refreshing.TryLock() {'='if false && r.Stale() && refreshing.TryLock() {'
}
# Browse the shipped catalogs offline. Only submit a nonempty search on Enter.
Edit-EngineFile 'library/market.go' @{
    'for _, e := range popularSkills() {'='var popularList []skillsShEntry
    if q == "" {
        if err := json.Unmarshal(skillsSnapshot(), &popularList); err != nil { return nil, err }
    } else { popularList = popularSkills() }
    for _, e := range popularList {'
}
Edit-EngineFile 'library/pimarket.go' @{
    'for _, p := range popularPi() {'='var popularList []piListed
    if q == "" {
        if err := json.Unmarshal(piSnapshot(), &popularList); err != nil { return nil, err }
    } else { popularList = popularPi() }
    for _, p := range popularList {'
}
Edit-EngineFile 'library/market_claude.go' @{
    'list, err := claudeMarketList()'='if strings.TrimSpace(q) == "" { return parseClaudeMarket(claudeSnapshot()) }
    list, err := claudeMarketList()'
}
Edit-EngineFile 'gui/assets/plugins/library/client.js' @{
    'if (!m.items && !m.loading) queueMicrotask(() => fetchMarket(kind));'='queueMicrotask(() => { if (!m.items && !m.loading && box.isConnected) fetchMarket(kind, ""); });'
    'async function fetchMarket(kind) {'='async function fetchMarket(kind, query = market[kind].submitted || "") {
    market[kind].submitted = query;'
    'encodeURIComponent(m.q.trim())'='encodeURIComponent(query)'
    'const users = kind === "mcp" ? askServerUsers() : null;'='const users = null; // No plugin directory requests from the library.'
    'm.timer = setTimeout(() => fetchMarket(kind), 320);'='if (!q && m.submitted) fetchMarket(kind, "");'
    'else if (e.key === "Enter") { clearTimeout(m.timer); fetchMarket(kind); }'='else if (e.key === "Enter" && !e.isComposing) { clearTimeout(m.timer); fetchMarket(kind, inp.value.trim()); }'
    'await fetchMarket("mcp");'='await fetchMarket("mcp", "");'
    'm.items = r.items || [];'='m.items = r.items || [];
      if (!query) for (const x of m.items) x.localPick = true;'
    'const fallback = () => { box.replaceChildren(el("span", "mk-mono", (name || "?").replace(/^[^a-z0-9]+/i, "").charAt(0).toUpperCase() || "?")); box.classList.add("mono"); };'='const fallback = () => {
      const kind = box.closest("[data-market]")?.dataset.market || tab;
      const path = {skills: GLYPH.skills, mcp: "M5 2v4m6-4v4M3 6h10v1a5 5 0 0 1-10 0zM8 12v2", pi: GLYPH.cmd, plugins: GLYPH.hook, claude: GLYPH.hook}[kind];
      box.replaceChildren(svg(path || GLYPH.web, 22, 1.4));
      box.classList.add("mono");
    };'
    'img.src = own ? "api/library/mcp-icon/" + encodeURIComponent(url.slice(4))'='const local = window.mobiusProjectIcon?.(url);
    if (!local && url.startsWith("https:") && !window.mobiusDirectoryIcons) {
      fallback(); return box;
    }
    if (!local && url.startsWith("https:")) {
      fallback();
      img.style.position = "absolute";
      img.style.opacity = "0";
      img.onload = () => {
        box.classList.remove("mono");
        box.querySelector("svg")?.remove();
        img.style.removeProperty("position");
        img.style.removeProperty("opacity");
      };
    }
    img.src = local || (own ? "api/library/mcp-icon/" + encodeURIComponent(url.slice(4))'
    ': "api/library/icon?u=" + encodeURIComponent(url);'=': "api/library/icon?u=" + encodeURIComponent(url));
    if (local?.endsWith(".svg")) box.classList.add("svg");'
    'if (own || img.dataset.again) return fallback();'='if (local || own || img.dataset.again) return fallback();'
    'if (!name) box.querySelector("img").onerror'='if (!name && box.querySelector("img")) box.querySelector("img").onerror'
    'async function describeSkills() {'='async function describeSkills() {
    if (!market.skills.submitted) return;'
    'x.description ? "" : " wait"'='x.description || x.localPick ? "" : " wait"'
    'const own = x.featured ? t(x.description || "") : "";'='const own = x.featured ? t(x.description || "") : "";
    if (x.localPick && cls.startsWith("mk-desc")) {
      p.textContent = own || x.description || x.skillId || "";
      if (title) p.title = p.textContent;
      return p;
    }'
    'const q = m.q.trim();
    box.classList.toggle("loading", m.loading);'='const q = m.submitted || "";
    box.classList.toggle("loading", m.loading);'
    'note.textContent = q && m.items ?'='note.textContent = !q ? "内置推荐" : m.items ?'
    'find.append(glyph(GLYPH.search, "lib-mini"), inp, el("span", "mk-spin"));'='find.append(glyph(GLYPH.search, "lib-mini"), inp, el("span", "mk-spin"),
      button("在线搜索", "text mobius-search", () => fetchMarket(kind, inp.value.trim())));'
}
Edit-EngineFile 'appdir/appdir.go' @{
    'func Portable() string {'='func Portable() string { return "" }; func upstreamPortable() string {'
    'func Config() string {'='func Config() string { return filepath.Join(mustHome(), ".config", "mobius") }; func upstreamConfig() string {'
    'func Redirected() string {'='func Redirected() string { return "" }; func upstreamRedirected() string {'
    '"magpie"'='"mobius"'
}
Edit-EngineFile 'settings/settings.go' @{
    'const DefaultPort = 3425'='const DefaultPort = 13426'
    'func CheckPort(p int) error {'='func CheckPort(p int) error { if p == 3425 { return fmt.Errorf("3425 为 Magpie 保留，请选择其他端口") }'
}
# Keep the bundled models and local catalog. Automatic background fetches
# run even with an empty workspace, before any consent to contact models.dev.
$backend=[IO.File]::ReadAllText((Join-Path $Source 'internal/gui/backend.go')).Replace("`r",'')
$refresh=[regex]::Match($backend,'(?s)if catalog\.Source\(\) == "" \{.*?go catalog\.KeepFresh\(\)')
if (!$refresh.Success) { throw 'Upstream catalog warm-up changed' }
Edit-EngineFile 'gui/backend.go' @{
    $refresh.Value='// Mobius uses the bundled catalog.'
    'gateway.TellOwner()'='// This instance only manages its own gateway.'
    'codexrelay.Leave()'=''
    '"github.com/yetone/magpie/internal/codexrelay"'=''
    'if !otherServes(o) {'='if o.Running {'
}
Edit-EngineFile 'gui/gateway_takeover.go' @{
    'orResume(takeOverGateway)'='orResume(restartGateway)'
}
Edit-EngineFile 'agent/route.go' @{'const magpieID = "magpie"'='const magpieID = "mobius"'}
foreach($file in 'codex.go','codex_profile.go','codex_other_homes.go','connectinfo.go') {
    $changes=@{'magpie-models.json'='mobius-models.json'}
    if ($file -in 'codex.go','codex_other_homes.go','connectinfo.go') { $changes['magpie-desktop-models.json']='mobius-desktop-models.json' }
    if ($file -eq 'codex.go') {
        $changes['return strings.HasPrefix(u, "http://"+host+":") && strings.HasSuffix(strings.TrimSuffix(u, "/"), gateway.CodexPath)']='return strings.TrimSuffix(u, "/") == "http://"+host+":"+gateway.Port()+gateway.CodexPath'
        $changes['Sync: func() error {']='Sync: func() error { if !routed() || get("model_provider")=="magpie" { return nil }'
        $changes['at.key("codex.provider"): get("model_provider"),']='at.key("mobius.base"):get("openai_base_url"), at.key("codex.provider"): get("model_provider"),'
        $changes['if u := get("openai_base_url"); u == "" || viaBase() {']='if u := get("openai_base_url"); u == "" || viaBase() || strings.HasSuffix(u,gateway.CodexPath) {'
        $changes['if err := rememberCodexRelay(at, base); err != nil {']='if old:=stashShared()[at.key("mobius.base")]; old!="" && old!=base { if err:=edit.SetTOMLTop(path,edit.KV{Path:"openai_base_url", Value:old});err!=nil{return err} }; forget(at.key("mobius.base")); if err := rememberCodexRelay(at, base); err != nil {'
        $changes['case now != "" && !isMagpie(now):']='case get("model_provider")=="magpie" && was!="": err=edit.SetTOMLTop(path, edit.KV{Path:"model",Value:was}); case now != "" && !isMagpie(now):'
    }
    Edit-EngineFile "agent/$file" $changes
}
Edit-EngineFile 'agent/applied.go' @{
    'func (a *Agent) Wired() bool {'='func (a *Agent) Wired() bool { if a.MobiusPeer()!="" { return false }'
}
Edit-EngineFile 'agent/sync.go' @{
    'if a.Sync != nil && !a.handWired()'='if a.Sync != nil && a.MobiusPeer()=="" && !a.handWired()'
}
$replace[(Join-Path $Source 'internal/agent/mobius_preview.go')]=Join-Path $PSScriptRoot 'preview.go'
Edit-EngineFile 'agent/preview.go' @{
    'return a.Disconnect()'='return mobiusDryApply(a)'
    'func DisconnectPreview(a *Agent, exe string) ([]FileChange, error) {'=@'
func DisconnectPreview(a *Agent, exe string) ([]FileChange, error) {
    return mobiusPreview(a,exe,MobiusChange{Action:"disconnect"})
}
func mobiusPreview(a *Agent, exe string, change MobiusChange) ([]FileChange, error) {
'@
    'if err := copyTop(cfg, filepath.Join(tmp, cfgRel), nil, true);'='if err := copyTop(cfg, filepath.Join(tmp, cfgRel), nil, false);'
    'cmd.Env = env'='payload,_:=json.Marshal(change); cmd.Env=append(env, "MOBIUS_PREVIEW="+string(payload))'
    '"magpie-preview-"'='"mobius-preview-"'
    '"magpie-preview-*"'='"mobius-preview-*"'
}
$replace[(Join-Path $Source 'internal/gui/mobius_catalog.go')]=Join-Path $PSScriptRoot 'catalog.go'
$replace[(Join-Path $Source 'internal/catalog/mobius_scope.go')]=Join-Path $PSScriptRoot 'catalog_scope.go'
Edit-EngineFile 'catalog/catalog.go' @{
    'http.DefaultClient.Do(req)'='MobiusRequest(req)'
    'labsChanged, _ := syncLabs(ctx)'='labsChanged, v2Changed := false, false
    if !MobiusReviewed(ctx) {
        labsChanged, _ = syncLabs(ctx)'
    'v2Changed, _ := syncV2(ctx)'='v2Changed, _ = syncV2(ctx)
    }'
}
foreach ($file in 'live.go','gemini_list.go') {
    Edit-EngineFile "catalog/$file" @{'http.DefaultClient.Do(req)'='MobiusRequest(req)'}
}
Edit-EngineFile 'catalog/public.go' @{
    'func PublicDrawers(ctx context.Context, base string) []Model {'='func PublicDrawers(ctx context.Context, base string) []Model {
    if MobiusReviewed(ctx) { return nil }'
}
Edit-EngineFile 'provider/models.go' @{
    # The desktop reviews ordinary list endpoints only. Reuse both the
    # single-key and merged list readers, deferring cache writes until the
    # GUI has rechecked the review. Fetch would also change model picks.
    'if keys := p.KeysOn(); len(keys) > 1 {'=@'
return p.listForKeys(ctx, catalog.SaveLiveSides)
}

type listSaver func(string, string, []catalog.Model, map[string][]catalog.Model) error

func (p Provider) MobiusList(ctx context.Context, save listSaver) error {
    _, err := p.listForKeys(p.Via(ctx), save)
    return err
}

func (p Provider) listForKeys(ctx context.Context, save listSaver) ([]catalog.Model, error) {
    if keys := p.KeysOn(); len(keys) > 1 {
'@
    'p.fetchPerKey(ctx, p.KeysOn())'='p.fetchPerKey(ctx, p.KeysOn(), catalog.SaveLiveSides)'
    'p.fetchPerKey(ctx, keys)'='p.fetchPerKey(ctx, keys, save)'
    'func (p Provider) fetchPerKey(ctx context.Context, keys []KeyAccount)'='func (p Provider) fetchPerKey(ctx context.Context, keys []KeyAccount, save listSaver)'
    'catalog.SaveLiveSides(p.ID, l.base, l.models, l.sides)'='save(p.ID, l.base, l.models, l.sides)'
    'catalog.SaveLiveSides(p.ID, base, out, sides)'='save(p.ID, base, out, sides)'
    # The provider has one cache timestamp for all keys. For a reviewed
    # refresh, only commit the list if every key actually returned one.
    'var lastErr error'='var lastErr error
    answeredKeys := 0'
    'l, err = q.fetchOne(ctx)'='l, err = q.fetchOne(ctx)
            if err == nil { answeredKeys++ }'
    @'
if len(out) == 0 {
		return nil, lastErr
'@ = @'
if catalog.MobiusReviewed(ctx) && answeredKeys < len(keys) {
        if answeredKeys == 0 { return nil, lastErr }
        return nil, catalog.ErrPartialList
    }
    if len(out) == 0 {
        return nil, lastErr
'@
    # Ordinary list fallback can probe chat with a POST. Also suppress
    # client-version, per-model windows, and public image supplements.
    'base = p.fixV1(ctx, base, u)'='if !catalog.MobiusReviewed(ctx) { base = p.fixV1(ctx, base, u) }'
    'if codexAt != "" {'='if codexAt != "" && !catalog.MobiusReviewed(ctx) {'
    'out = p.withOllamaWindows(ctx, base, out)'='if !catalog.MobiusReviewed(ctx) { out = p.withOllamaWindows(ctx, base, out) }'
}
Edit-EngineFile 'gui/api.go' @{
    'mux.HandleFunc("POST /api/sync", func(rw http.ResponseWriter, r *http.Request) {'=@'
var review catalogReview
    mux.HandleFunc("POST /api/mobius/catalog", review.preview)
    mux.HandleFunc("POST /api/sync", func(rw http.ResponseWriter, r *http.Request) {
        approved, ok := review.consume(r)
        if !ok { catalogConflict(rw); return }
        defer pausePluginListing()()
        if _, current, err := catalogRecipients(); err != nil || approved != current {
            catalogConflict(rw)
            return
        }
'@
    'if err := catalog.Sync(ctx); err != nil {'='if err := catalog.Sync(catalog.MobiusScope(ctx, []string{"https://models.dev/api.json"})); err != nil {'
    @'
provider.RefreshLists(ctx)
		writeJSON(rw, state())
'@ = @'
recipients, current, err := catalogRecipients()
        if err != nil || current != approved || ctx.Err() != nil {
            catalogConflict(rw)
            return
        }
        rows, partial, ok := refreshCatalogLists(ctx, recipients, approved)
        if !ok { catalogConflict(rw); return }
        writeJSON(rw, map[string]any{"rows": rows, "partial": partial})
'@
    'type agentJSON struct {'='type agentJSON struct { MobiusPeer string `json:"mobiusPeer,omitempty"`'
    'aj.Wired = a.Wired()'='aj.MobiusPeer=a.MobiusPeer(); aj.Wired = a.Wired()'
    'mux.HandleFunc("POST /api/set",'=@'
mux.HandleFunc("POST /api/mobius/preview",func(rw http.ResponseWriter,r *http.Request){
        var in agent.MobiusChange
        if err:=json.NewDecoder(r.Body).Decode(&in);err!=nil {fail(rw,err);return}
        plan,err:=agent.MobiusPlan(in)
        if err!=nil {fail(rw,err);return}
        writeJSON(rw,plan)
    })
    mux.HandleFunc("POST /api/set",
'@
    'if err := a.Pick(f.Key, strings.TrimSpace(in.Value)); err != nil {'='if err:=a.MobiusConfirm(r.Header.Get("X-Mobius-Review"),"set",f.Key,in.Value); err!=nil {fail(rw,err);return}; if err := a.Pick(f.Key, strings.TrimSpace(in.Value)); err != nil {'
    'linked = agent.LinkedOf(a)'='if err:=a.MobiusConfirm(r.Header.Get("X-Mobius-Review"),act,"","");err!=nil{fail(rw,err);return}; linked = agent.LinkedOf(a)'
}
