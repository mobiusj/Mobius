using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using Mobius;

// Real WPF + WebView + engine. Only the community site and clipboard are simulated.
internal static class GalleryChecks
{
    public static int Run(string folder)
    {
        using var site = new TcpListener(IPAddress.Loopback, 0);
        site.Start();
        Environment.SetEnvironmentVariable("MAGPIE_SHARE_SITE", "http://" + site.LocalEndpoint);
        using var egress = new TcpListener(IPAddress.Loopback, 0);
        egress.Start();
        Environment.SetEnvironmentVariable("MAGPIE_PARTNERS", "http://" + egress.LocalEndpoint);
        Environment.SetEnvironmentVariable("HTTP_PROXY", "http://" + egress.LocalEndpoint);
        Environment.SetEnvironmentVariable("HTTPS_PROXY", "http://" + egress.LocalEndpoint);
        Environment.SetEnvironmentVariable("NO_PROXY", "127.0.0.1,localhost");
        foreach (var key in new[] { "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME" })
            Environment.SetEnvironmentVariable(key, folder);
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "--disable-background-networking --host-resolver-rules=\"MAP * ~NOTFOUND, EXCLUDE 127.0.0.1\"");
        var config = Directory.CreateDirectory(Path.Combine(folder, ".config", "mobius")).FullName;
        File.WriteAllText(Path.Combine(config, "settings.json"), """{"lang":"zh","theme":"light"}""");
        File.WriteAllText(Path.Combine(config, "providers.json"), """
            {"providers":[{"id":"demo","name":"Demo","chat":"http://127.0.0.1:1/v1","key":"dummy-local-only","keys":[{"key":"dummy-local-second"}],"models":["x","y"]}],
             "groups":[{"id":"coast","name":"Coast","members":["demo/x","demo/y"]}]}
            """);
        File.WriteAllText(Path.Combine(config, "shared-groups.json"), """{"from":{"coast":{"id":"abc123456","version":1}}}""");
        var app = new App(startDesktop:false) { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var shell = new Shell(false) {
            PreviewData = true, IsolatedDirectory = folder, ShowActivated = false, ShowInTaskbar = false,
            Width = 780, Height = 670, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual
        };
        shell.Show();
        var passed = false;
        shell.Dispatcher.BeginInvoke(new Action(async () => {
            try
            {
                await CheckGallery(shell, site, config, egress).WaitAsync(TimeSpan.FromSeconds(60));
                Check(!egress.Pending(), "no automatic partner or model refresh requests");
                passed = true;
            }
            catch (Exception e) { Console.Error.WriteLine(e.GetType().Name + " " + e.Message); }
            finally { shell.Close(); app.Shutdown(passed ? 0 : 1); }
        }));
        app.Run();
        return passed ? 0 : 1;
    }

    static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
    }

    static async Task CheckGallery(Shell shell, TcpListener site, string config, TcpListener egress)
    {
        await shell.NavigateManager("groups");
        var web = shell.ManagerBrowser!;
        async Task Wait(string test, string description, int milliseconds = 4000)
        {
            var start = System.Diagnostics.Stopwatch.StartNew();
            while (await web.ExecuteScriptAsync(test) != "true")
            {
                if (start.ElapsedMilliseconds > milliseconds) throw new TimeoutException(description);
                await Task.Delay(40);
            }
            Console.WriteLine("PASS " + description);
        }
        await Wait("document.querySelector('.rt-group[data-id=coast]')?.innerText.includes('Coast')", "local routing group visible");
        await Task.Delay(450);
        Check(!site.Pending(), "no discovery or shared-id lookup on local page");

        async Task Click(string selector)
        {
            var target = JsonSerializer.Serialize(selector);
            await Wait($"!!document.querySelector({target})?.getClientRects().length", "available " + selector);
            await web.ExecuteScriptAsync($"document.querySelector({target}).click()");
        }
        await web.ExecuteScriptAsync("""
            const localFetch = window.fetch;
            window.fetch = (url, init) => {
                if (url !== 'api/copy') return localFetch(url, init);
                window.copiedRoute = JSON.parse(init.body).text;
                return Promise.resolve(new Response(''));
            };
            """);
        async Task Import(string id)
        {
            var text = JsonSerializer.Serialize(new { magpie="routing-group", version=1, group = new { id, name=id, members=new[] { "demo/x", "demo/y" } } });
            await Click(".rt-gimportbtn");
            await web.ExecuteScriptAsync($"document.querySelector('.rt-gimport-text').value={JsonSerializer.Serialize(text)}");
            await Click(".rt-gimport-go");
            await Wait("!!document.querySelector('.rt-gimport .acts > .rt-gimport-go:not(:disabled)') && !document.querySelector('.rt-gimport-text')", "local text preview");
            await Click(".rt-gimport .acts button:last-child");
            await Wait("!document.querySelector('.rt-gimport')", "cancel closes preview");
            var row = $".rt-group[data-id={id}]";
            Check(await web.ExecuteScriptAsync($"document.querySelector('{row}')===null") == "true", "preview cancelled without creating group");
            await Click(".rt-gimportbtn");
            await web.ExecuteScriptAsync($"document.querySelector('.rt-gimport-text').value={JsonSerializer.Serialize(text)}");
            await Click(".rt-gimport-go");
            await Wait("!document.querySelector('.rt-gimport-text') && !!document.querySelector('.rt-gimport-go:not(:disabled)')", "import enabled");
            await web.ExecuteScriptAsync("{const b=document.querySelector('.rt-gimport-go'); b.click(); b.click();}");
            await Wait("!!document.querySelector('.rt-gimport-done')", "import confirmed once");
            await Click(".rt-gimport .acts button");
            await Click(row);
            await Wait("!!document.querySelector('.rt-gedit input')", "local edit available");
            await web.ExecuteScriptAsync($$"""
                {const name=document.querySelector('.rt-gedit input'); name.value='{{id}} edited';
                 name.dispatchEvent(new Event('input',{bubbles:true}));
                 name.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter'}));}
                """);
            await Wait($"document.querySelector('{row}')?.innerText.includes('edited')", "edited name saved");
            await web.ExecuteScriptAsync($"document.querySelector('{row}').dispatchEvent(new MouseEvent('contextmenu',{{bubbles:true}}))");
            await Click(".row-menu [title=本地复制路由组文本]");
            await Wait($"window.copiedRoute && JSON.parse(copiedRoute).group.name==='{id} edited' && !copiedRoute.includes('dummy-local-only')", "local copy as text excludes test provider key");
            using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(config, "providers.json")));
            Check(saved.RootElement.GetProperty("groups").EnumerateArray().Count(g => g.GetProperty("name").GetString()!.StartsWith(id)) == 1,
                "one edited group read back");
        }
        await Import("local");

        async Task<TcpClient> Request(string query = "sort=top")
        {
            var client = await site.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(4));
            var input = new StreamReader(client.GetStream(), leaveOpen:true);
            string? line = await input.ReadLineAsync();
            Check(line == $"GET /api/groups?{query} HTTP/1.1", "expected discovery request");
            while (!string.IsNullOrEmpty(await input.ReadLineAsync())) { }
            return client;
        }
        await Click(".rt-togallery");
        using (var offline = await Request()) { }
        await Wait("document.querySelector('#view-gallery').innerText.includes('暂时不可用')", "offline notice");
        await Click(".mobius-retry");
        using var slow = await Request();
        var delay = System.Diagnostics.Stopwatch.StartNew();
        await Wait("document.querySelector('#view-gallery').innerText.includes('超时')", "six-second timeout", 7600);
        Check(delay.Elapsed.TotalSeconds is > 5 and < 7.6, "timeout bound");
        await Click(".mobius-retry");
        using var interrupted = await Request();
        await Click(".rt-gal-up");
        await Import("returning");

        async Task Respond(TcpClient client, string title)
        {
            using (client)
            {
                var payload = JsonSerializer.Serialize(new {
                    groups = new[] { new {
                        id="abc123456", title, members=new[] { "demo/x", "demo/y" }, uses=3,
                        account="simulated-account", token="simulated-token", imported="private-id", liked=true,
                        url="https://example.invalid/?access_token=simulated-token"
                    }}
                });
                var bytes = Encoding.UTF8.GetBytes(payload);
                var headers = $"HTTP/1.1 200 OK\r\nContent-Length: {bytes.Length}\r\nContent-Type: application/json\r\nConnection: close\r\n\r\n";
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(headers));
                await client.GetStream().WriteAsync(bytes);
            }
        }
        await Click(".rt-togallery");
        await Respond(await Request(), "Public");
        await Wait("document.querySelector('.rt-gal-card')?.innerText.includes('Public')", "online recovery");
        await Wait("document.querySelector('.mobius-discovery').innerText.includes('缓存')", "cache age visible");
        string CacheText() => string.Join("", Directory.GetFiles(config,"gallery-*.json").Select(File.ReadAllText));
        var stored = CacheText();
        Check(stored.Contains("Public") && !new[] { "simulated-", "private-id", "coast", "liked", "here", "mine", "imported" }.Any(stored.Contains), "public fields only");
        await Click(".rt-gal-up");
        var loaded = new TaskCompletionSource();
        web.NavigationCompleted += (_,_) => loaded.TrySetResult();
        web.Reload();
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await shell.NavigateManager("groups");
        await Click(".rt-togallery");
        using var updating = await Request();
        await Wait("document.querySelector('.rt-gal-card')?.innerText.includes('Public') && document.querySelector('.mobius-discovery').innerText.includes('缓存')", "public cache visible before response after restart");

        async Task Type(string query) => await web.ExecuteScriptAsync($$"""
            {const q=document.querySelector('.rt-gal-q'); q.value='{{query}}'; q.dispatchEvent(new Event('input',{bubbles:true}));}
            """);
        await Type("old");
        var old = await Request("q=old&sort=top");
        await Type("private-search");
        try { await Respond(old, "Outdated"); } catch (IOException) { }
        await Task.Delay(160);
        Check(await web.ExecuteScriptAsync("!document.querySelector('#view-gallery').innerText.includes('Outdated')") == "true", "superseded result ignored while typing");
        await Respond(await Request("q=private-search&sort=top"), "Personal");
        await Wait("document.querySelector('.rt-gal-card')?.innerText.includes('Personal')", "latest search wins");
        Check(stored == CacheText(), "private query and results never persisted");

        await web.ExecuteScriptAsync("{const now=Date.now; Date.now=()=>now()+25*3600*1000;}");
        await Type("");
        using (var stale = await Request()) { }
        await Wait("document.querySelector('.mobius-discovery').innerText.includes('已过期') && document.querySelector('.rt-gal-card')?.innerText.includes('Public')", "expired public result labelled on network failure");
        foreach (var width in new[] { 780, 1220 })
        foreach (var theme in new[] { "light", "dark" })
        {
            shell.Width = width;
            shell.UpdateLayout();
            await web.ExecuteScriptAsync($"document.documentElement.dataset.theme='{theme}'");
            await Task.Delay(180);
            await using var file = File.Create($".build/gallery-{theme}-{width}.png");
            await web.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, file);
        }
        await Click(".mobius-clear");
        await Wait("document.querySelector('.mobius-discovery').innerText.includes('已清除') && !document.querySelector('.rt-gal-card')", "expired results cleared");
        Check(CacheText()=="", "cache file removed");

        await Click(".mobius-retry");
        using var cancelled = await Request();
        await Click(".mobius-retry");
        await Wait("document.querySelector('.mobius-discovery').innerText.includes('已取消')", "manual cancel visible");
        await Click(".rt-gal-head .mk-sort");
        await Click(".proto-menu .pm-item:last-child");
        await Respond(await Request("sort=new"), "Newest");
        await Wait("document.querySelector('.rt-gal-card')?.innerText.includes('Newest')", "newest source sort shown");
        await Click(".rt-gal-head .mk-sort");
        await Click(".proto-menu .pm-item:first-of-type");
        using (var top = await Request()) { }
        await Wait("document.querySelector('.mobius-discovery').innerText.includes('暂无缓存') && !document.querySelector('.rt-gal-card')", "cache separated by sort");
        await Click(".mobius-check-imports");
        using (var check = await Request("ids=abc123456")) { }
        await Wait("document.querySelector('.mobius-discovery').innerText.includes('检查失败')", "explicit imported group update reports offline failure");
        await Click(".mobius-network");
        for (int i = 0; shell.page != "网络设置" && i < 50; ++i) await Task.Delay(50);
        Check(shell.page == "网络设置" && !web.IsVisible && !DiscoveryRoute.discoveryProxy, "network settings opened without enabling proxy");
        bool LoadError() => Checks.Find<System.Windows.Controls.TextBlock>(shell).Any(t => t.IsVisible && t.Text.Contains("页面加载失败"));
        const string failure = "window.chrome.webview.postMessage('load-failed')";
        await web.ExecuteScriptAsync(failure);
        await Task.Delay(180);
        Check(!LoadError() && shell.page == "网络设置", "late browser failure cannot overwrite the local view");
        await shell.NavigateManager("groups");
        await web.ExecuteScriptAsync(failure);
        for (int i = 0; i < 50 && !LoadError(); ++i) await Task.Delay(20);
        Check(LoadError(), "the active page still shows retry guidance");
        await shell.NavigateManager("providers");
        await Click(".mobius-model-refresh");
        await Wait("['models.dev','Demo','凭证'].every(v=>document.querySelector('.mobius-model-consent')?.innerText.includes(v))", "catalog and vendor scope shown");
        await Click(".mobius-model-consent .cancel");
        await Wait("!document.querySelector('.mobius-model-consent') && !document.querySelector('.mobius-model-refresh').disabled", "cancel closes consent");
        Check(!egress.Pending() && !site.Pending(), "cancel sends nothing to catalog, partners or community");
        await Click(".mobius-model-refresh");
        await Wait("!!document.querySelector('.mobius-model-consent[open]')", "confirmation captures initial recipients before external edit");
        var original=File.ReadAllText(Path.Combine(config,"providers.json"));
        File.WriteAllText(Path.Combine(config,"providers.json"),original.Replace("127.0.0.1:1/","127.0.0.1:2/"));
        await Click(".mobius-model-consent .apply");
        await Wait("document.querySelector('.mobius-model-status')?.innerText.includes('已变化')", "externally redirected provider invalidates consent");
        Check(!egress.Pending(), "stale confirmation sends nothing");
        File.WriteAllText(Path.Combine(config,"providers.json"),original);
        await Click(".mobius-model-refresh");
        await Click(".mobius-model-consent .apply");
        await Wait("document.querySelector('.mobius-model-status')?.innerText.includes('正在刷新') || document.querySelector('.mobius-model-status')?.innerText.includes('失败')", "explicit refresh submitted after scope recheck");
        using (var proxy = await egress.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(4)))
        {
            using var input = new StreamReader(proxy.GetStream(), leaveOpen:true);
            Check(await input.ReadLineAsync()=="CONNECT models.dev:443 HTTP/1.1", "one explicit refresh contacts only the catalog through loopback proxy");
        }
        await Wait("document.querySelector('.mobius-model-status')?.innerText.includes('失败') && !document.querySelector('.mobius-model-refresh').disabled", "catalog offline prompts retry");
        Check(!site.Pending(), "model refresh leaves community untouched");

        // The native suite verifies the list transport and row payload. Simulate
        // that local API response here and observe subsequent page requests.
        await web.ExecuteScriptAsync("""
            const beforeModelSync = window.fetch;
            window.modelFollowups = [];
            window.modelResult = {rows: [], partial: 0};
            window.fetch = (url, init) => {
                if (url === 'api/sync') {
                    const demo = providers.providers.find(p => p.id === 'demo');
                    window.modelSubmitted = true;
                    const retry = {rows:[{...demo, name:'Demo refreshed'}], partial:0};
                    return Promise.resolve(Response.json(window.modelResult ?? retry));
                }
                if (window.modelSubmitted && ['api/providers','api/upstream'].includes(url)) {
                    window.modelFollowups.push(url);
                    return Promise.reject(new Error('unexpected status reload'));
                }
                return beforeModelSync(url, init);
            };
            """);
        await Click(".mobius-model-refresh");
        await Wait("['GET','决策','插件','127.0.0.1:1'].every(v=>document.querySelector('.mobius-model-consent')?.innerText.includes(v))", "only reviewed GET lists and exclusions shown");
        await Click(".mobius-model-consent .apply");
        await Wait("['成功 0/1','重试'].every(v=>document.querySelector('.mobius-model-status')?.innerText.includes(v)) && !document.querySelector('.mobius-model-refresh').disabled", "all keys unavailable reports zero and offers retry");
        await web.ExecuteScriptAsync("window.modelResult = {rows: [], partial: 1}");
        await Click(".mobius-model-refresh");
        await Click(".mobius-model-consent .apply");
        await Wait("['成功 0/1','部分密钥','重试'].every(v=>document.querySelector('.mobius-model-status')?.innerText.includes(v)) && !document.querySelector('.mobius-model-refresh').disabled", "partial key failure explains incomplete list and offers retry");
        foreach (var width in new[] { 780, 1220 })
        {
            shell.Width = width;
            await Task.Delay(150);
            await Wait("document.querySelector('.mobius-model-status').getBoundingClientRect().right <= innerWidth", $"model feedback fits at {width}");
        }
        await web.ExecuteScriptAsync("window.modelResult = null");
        await Click(".mobius-model-refresh");
        await Click(".mobius-model-consent .apply");
        await Wait("document.querySelector('#providers')?.innerText.includes('Demo refreshed') && document.querySelector('.mobius-model-status')?.innerText.includes('成功 1/1') && !document.querySelector('.mobius-model-status').innerText.includes('重试')", "retry updates visible row and clears failure guidance");
        Check(await web.ExecuteScriptAsync("window.modelFollowups.length === 0") == "true", "no account or upstream reload after model refresh");
    }
}
