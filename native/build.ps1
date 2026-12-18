param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
$build = [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot '../.build')).FullName
$out = [IO.Directory]::CreateDirectory((Join-Path $build 'engine')).FullName
$pending=Join-Path $out 'Mobius.Core.pending'
[IO.File]::WriteAllText($pending,'Rebuild with native/build.ps1 before compiling the desktop.')
$Source = (Resolve-Path $Source).Path
$pin = Get-Content -Raw "$PSScriptRoot/../pins/magpie.json" | ConvertFrom-Json
py "$PSScriptRoot/../tools/verify-magpie.py" $Source
if ($LASTEXITCODE) {throw 'Unverified Magpie source'}
$replace = @{}
$replace[(Join-Path $Source 'mobius.go')] = Join-Path $PSScriptRoot 'bridge.go'
$replace[(Join-Path $Source 'internal/library/mobius_transfer.go')] = Join-Path $PSScriptRoot 'transfer.go'
. "$PSScriptRoot/isolated.ps1"
# Mobius owns updates and lifetime. Keep the upstream tree intact.
$web = Join-Path $Source 'internal/gui/web.go'
$code = [IO.File]::ReadAllText($web)
$code = $code.Replace('updates.start()', '').Replace('news.start()', '')
$replace[$web] = Join-Path $build 'web.go'
[IO.File]::WriteAllText($replace[$web], $code)
# Reuse both loading paths with the actual application icon.
$app = Join-Path $Source 'internal/gui/assets/app.js'
$js = [IO.File]::ReadAllText($app)
$icon = [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '../src/Mobius.ico')))
$image = '<image id="bird" data-mobius="true" href="data:image/x-icon;base64,' + $icon + '" width="44" height="44"/>'
$svg = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 44 44">' + $image + '</svg>'
foreach ($name in 'magpie','favicon') {
    $asset = Join-Path $Source "internal/gui/assets/icons/$name.svg"
    $replace[$asset] = Join-Path $build "$name.svg"
    [IO.File]::WriteAllText($replace[$asset],$svg)
}
# Change the shared SVG symbol used by routing, gateway, plugins and the logo.
$index = Join-Path $Source 'internal/gui/assets/index.html'
$html = [IO.File]::ReadAllText($index)
if (!$html.Contains('<path id="bird"') -or !$html.Contains('<title>magpie</title>')) {throw 'Incompatible shell markup'}
$html = $html -replace '<path id="bird"[^>]+/>', $image
$html = $html.Replace('<span>magpie</span>','<span>Mobius</span>').Replace('content="magpie"','content="Mobius"')
$html = $html.Replace('<title>magpie</title>', @'
<title>Mobius</title>
<style id="mobius-first-paint">
  html {background:#f3fafd}
  header.top, #side, #ptabs, #wincap { display:none!important }
  body {padding-left:0!important; --head-h:0px!important; --side-w:0px!important}
  html:not([data-mobius-ready]) body { visibility:hidden!important }
  use[href="#bird"] {clip-path:none!important}
</style>
'@)
$replace[$index] = Join-Path $build 'index.html'
[IO.File]::WriteAllText($replace[$index],$html)
$js = $js.Replace('if (name === "generic") {', 'if (name === "magpie") { const mark = el("img"); mark.src="icons/magpie.svg"; mark.alt="Mobius"; e.append(mark); return e; } if (name === "generic") {')
$art = 'const BIRD = `<svg viewBox="0 0 44 44" data-mobius="true"><image href="data:image/x-icon;base64,' + $icon + '" width="44" height="44" y="7"/></svg>`;'
if (!$js.Contains('const BIRD =') -or !$js.Contains('if (partners.length)')) {throw 'Incompatible web resources'}
$js = $js -replace '(?m)^const BIRD = .+$', $art
$js = $js -replace '(?m)^    const partners = providers.presets.filter.+$', '    const partners = [];'
$js = $js.Replace('for (const x of subs) grid.append(subTile(x));','grid.dataset.subscriptions = "true"; for (const x of subs) grid.append(subTile(x));')
$js=$js.Replace('s.port || 3425','s.port || 13426')
# Avoid fetching marketplace suggestions on application start.
if (!$js.Contains('api("plugins/agents").then(')) { throw 'Upstream plugin suggestions changed' }
$js=$js.Replace('api("plugins/agents").then(', 'if (view === "plugins") api("plugins/agents").then(')
$js=$js.Replace('  const res = await fetch("api/" + path, {','  const review=await window.mobiusReview(path,body); const res = await fetch("api/" + path, {')
$js=$js.Replace('headers: had ?','headers: review ? { "Content-Type":"application/json", "X-Mobius-Review":review } : had ?')
$js=$js.Replace('row.dataset.id = a.id;', 'row.dataset.id = a.id; window.mobiusOwner(row,a);')
$js=$js.Replace('const askDisconnect = (a) => import("./agentdisconnect.js").then(() => askDisconnectNow(a), statusErr);', @'
const askDisconnect = async (a) => {
  if (a.native || (a.runs?.length && !a.along?.length)) {
    await import("./agentdisconnect.js");
    return askDisconnectNow(a);
  }
  try {
    state=await api("agents/disconnect/"+a.id,{});
    delete previews[a.id];
    if(agentExpanded===a.id)agentExpanded=null;
    renderAgents();
    saidOk(a.name+" 已断开并还原");
  } catch(err){statusErr(err);}
};
'@)
$js=$js.Replace('if (st.state === "done") return signedIn(st);','if (st.state === "done") {const completed=await signedIn(st);window.chrome.webview.postMessage("subscription-ready");return completed;}')
$replace[$app] = Join-Path $build 'app.js'
[IO.File]::WriteAllText($replace[$app], $js)
$overlay = Join-Path $build 'overlay.json'
@{Replace=$replace} | ConvertTo-Json | Set-Content $overlay -Encoding utf8NoBOM
$env:CGO_ENABLED = '1'
$env:CC = 'zig cc -target x86_64-windows-gnu'
$stage = [IO.Directory]::CreateDirectory((Join-Path $out ([guid]::NewGuid().ToString('N')))).FullName
Push-Location $Source
try {
    go build -mod=readonly -tags production -trimpath -buildvcs=false -overlay $overlay -buildmode=c-shared -ldflags "-s -w -X main.version=$($pin.tag)" -o (Join-Path $stage 'Mobius.Core.dll') .
    if ($LASTEXITCODE) {throw 'Core build failed'}
} finally {Pop-Location}
$header = [IO.File]::ReadAllLines("$stage/Mobius.Core.h")
foreach ($signature in @(
    'extern int MobiusResources(char* request, char* out, int capacity);'
    'extern int MobiusStart(char* out, int capacity);'
    'extern int MobiusPort(void);'
    'extern int MobiusPreview(char* id);'
    'extern int MobiusDesk(char* input, char* out, int capacity);'
    'extern void MobiusStop(void);'
)) {
    if ($header -cnotcontains $signature) {throw "Missing workspace export: $signature"}
}
[IO.File]::Move("$stage/Mobius.Core.h","$out/Mobius.Core.h",$true)
if ([IO.File]::Exists("$out/Mobius.Core.dll")) {
    [IO.File]::Replace("$stage/Mobius.Core.dll","$out/Mobius.Core.dll","$out/Mobius.Core.previous.dll")
} else {
    [IO.File]::Move("$stage/Mobius.Core.dll","$out/Mobius.Core.dll")
}
[IO.Directory]::Delete($stage)
[IO.File]::Delete($pending)
