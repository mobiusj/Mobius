using Mobius;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows.Controls;

partial class Checks
{
    static async Task ConsentProcess(string folder,bool idle)
    {
        using var proxy = new TcpListener(IPAddress.Loopback, 0);
        proxy.Start();
        var endpoint = (IPEndPoint)proxy.LocalEndpoint;
        using (var control = new TcpClient())
        {
            control.Connect(endpoint);
            using var hit = await proxy.AcceptTcpClientAsync();
            Check(hit.Connected, "isolated proxy observes a positive control");
        }
        CreateDesktopSettings(folder);
        if(idle)
        {
            var config=Path.Combine(folder,".config","mobius","plugins.json");
            File.WriteAllText(config,"""{"plugins":[{"spec":"mobius-offline-fixture","off":true,"autoUpdate":"off"}]}""");
            var runtime=Directory.CreateDirectory(Path.Combine(folder,".cache","mobius","bun","1.4.2"));
            File.WriteAllBytes(Path.Combine(runtime.FullName,"magpie-bun.exe"),[]);
        }
        var child = Launch(folder, false, "--consent-workspace", endpoint.Port.ToString());
        var outcome = await Finish(child,idle?160:70);
        Check(!proxy.Pending(), "desktop, native workspace and browser sent no requests to the controlled external proxy");
        Check(outcome == 0, "embedded consent flow complete");
    }

    static async Task PluginConsent(Shell home)
    {
        home.UpdateLayout();
        void NoBanner() => Check(!Find<Button>(home).Any(b=>b.IsVisible && b.Content is "本次允许" or "一直允许" or "撤回访问"),
            "plugin page has no consent banner");
        void Toggle(bool expected)
        {
            foreach(var label in new[]{"设置","外部访问"})
            {
                Find<Button>(home).First(b=>b.IsVisible && (b.Content as string==label || System.Windows.Automation.AutomationProperties.GetName(b)==label))
                    .RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                home.UpdateLayout();
            }
            var control=Find<CheckBox>(home).Single(x=>x.IsVisible && System.Windows.Automation.AutomationProperties.GetName(x)=="一直允许在线插件目录");
            Check(control.IsChecked==expected,"settings reflect the saved directory permission");
            control.RaiseEvent(new System.Windows.RoutedEventArgs(CheckBox.ClickEvent));
        }
        NoBanner();
        var web=home.ManagerBrowser!;
        Check(await web.ExecuteScriptAsync("!!document.querySelector('#view-plugins [data-sub=installed].on')")=="true",
            "installed plugin management remains available without directory permission");
        var core=web.CoreWebView2;
        int count=0;
        core.WebResourceRequested+=(_,args)=> {
            if(args.Response!=null || new Uri(args.Request.Uri).AbsolutePath is not
                ("/api/plugins/agents" or "/api/plugins/listings" or "/api/plugins/github" or "/api/plugins/counts" or "/api/plugins/npm"))return;
            count++;
            var body=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{}"));
            args.Response=core.Environment.CreateWebResourceResponse(body,200,"OK","Content-Type: application/json");
        };
        Toggle(false);
        await home.NavigateManager("plugins");
        for(int i=0; i<100 && count==0; i++)await Task.Delay(30);
        Check(count>0,"saved permission permits isolated directory responses");
        await home.NavigateManager("agents");
        await home.NavigateManager("plugins");
        await Task.Delay(400);
        NoBanner();
        Check(await web.ExecuteScriptAsync("!!document.querySelector('#view-plugins [data-seg=discover].on')")=="true",
            "saved permission opens discovery after navigation");
        Toggle(true);
        var before=count;
        await home.NavigateManager("plugins");
        await web.ExecuteScriptAsync("void window.loadPlugins()");
        await Task.Delay(350);
        NoBanner();
        Check(before==count && await web.ExecuteScriptAsync("!!document.querySelector('#view-plugins [data-sub=installed].on')")=="true",
            "revocation survives reopening the plugin directory");
    }

    static async Task LibraryDiscovery(Shell home)
    {
        var web=home.ManagerBrowser!;
        var searches=0;
        web.CoreWebView2.WebResourceRequested+=(_,args)=> {
            var url=new Uri(args.Request.Uri);
            if(url.AbsolutePath!="/api/library/market/skills" || url.Query!="?q=fixture")return;
            searches++;
            var body=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""{"items":[]}"""));
            args.Response=web.CoreWebView2.Environment.CreateWebResourceResponse(body,200,"OK","Content-Type: application/json");
        };
        async Task Cards(string kind)
        {
            var query=$"document.querySelectorAll('#view-library .mk[data-market={kind}] .mk-card:not(.mk-skel)').length > 5";
            for(int i=0;i<120 && await web.ExecuteScriptAsync(query)!="true";i++)await Task.Delay(40);
            Check(await web.ExecuteScriptAsync(query)=="true","offline recommendations visible for "+kind);
        }
        foreach(var kind in new[]{"mcp","skills"})
        {
            await web.ExecuteScriptAsync($"document.querySelector('#view-library [data-seg={kind}]')?.click()");
            await Cards(kind);
            await web.ExecuteScriptAsync("document.querySelector('.mk[data-market]')?.scrollIntoView()");
            const string icons="document.querySelectorAll('.mk[data-market] .mk-card .mk-icon img[src*=apple-touch-icon]').length>0 && [...document.querySelectorAll('.mk[data-market] .mk-card .mk-icon')].every(e=>!e.textContent.trim() && e.querySelector('img,svg')) && document.querySelector('.mk[data-market] .mk-card .mk-icon img')?.naturalWidth>0";
            for(int i=0;i<80 && await web.ExecuteScriptAsync(icons)!="true";i++)await Task.Delay(40);
            Check(await web.ExecuteScriptAsync(icons)=="true","Magpie artwork and graphical fallbacks for "+kind);
        }
        foreach(var kind in new[]{"pi","claude"})
        {
            await web.ExecuteScriptAsync($"window.pickCount=0;void api('library/market/{kind}?q=').then(r=>window.pickCount=r.items.length)");
            for(int i=0;i<100 && await web.ExecuteScriptAsync("window.pickCount>5")!="true";i++)await Task.Delay(30);
            Check(await web.ExecuteScriptAsync("window.pickCount>5")=="true","offline catalog available for "+kind);
        }
        await web.ExecuteScriptAsync("window.inputPick=document.querySelector('[data-lib=market-skills]');inputPick.value='fixture';inputPick.oninput()");
        await Task.Delay(450);
        Check(searches==0,"typing a draft does not contact the directory");
        await web.ExecuteScriptAsync("document.querySelector('.mk[data-market=skills] .mobius-search').click()");
        for(int i=0;i<100 && await web.ExecuteScriptAsync("!!document.querySelector('.mk[data-market=skills] .mk-msg')")!="true";i++)await Task.Delay(30);
        Check(searches==1,"explicit search submits the query once");
        await web.ExecuteScriptAsync("inputPick.value='';inputPick.oninput()");
        await Cards("skills");
    }

    static async Task ConsentWorkspace(string folder, Shell home, Func<Shell> reopen)
    {
        Desk.Save(Path.Combine(folder,"Mobius","Private","plugin-directory.dat"),false);
        home.StartUpdates(TimeSpan.FromMilliseconds(160));
        await home.StartWorkspace();
        var link = await home.StartGateway();
        Check(link.Host == "127.0.0.1", "native manager remains on loopback");
        if(File.Exists(Path.Combine(folder,".config","mobius","plugins.json")))
        {
            Check(Gateway.Port()>0,"isolated gateway running before idle observation");
            await Task.Delay(TimeSpan.FromSeconds(126));
            Check(Gateway.Port()>0,"gateway remains running beyond both plugin and runtime refresh deadlines");
            home.Close();
            return;
        }
        home.page = "用量";
        home.Render();
        home.UpdateLayout();
        Check(Find<TextBlock>(home).Any(t => t.IsVisible && t.Text == "趋势"), "local usage view opens offline");
        await home.NavigateManager("plugins");
        await Task.Delay(500);
        Check(await home.ManagerBrowser!.ExecuteScriptAsync("!!document.querySelector('#view-plugins [data-sub=installed].on')")=="true",
            "cold plugin navigation defaults to installed items");
        await home.NavigateManager("agents");
        foreach (var key in new[] { "usage", "library", "providers", "groups", "sessions", "artifacts", "routing", "gateway", "masking", "plugins", "subscriptions", "settings" })
        {
            await home.NavigateManager(key);
            await Task.Delay(380);
            if(key=="plugins")await PluginConsent(home);
            if(key=="library")await LibraryDiscovery(home);
            var selected = key=="subscriptions" ? "providers" : key;
            Check(await home.ManagerBrowser!.ExecuteScriptAsync("view==='"+selected+"'")=="true", "local view opens "+key);
        }
        var web = home.ManagerBrowser!;
        Check(await web.ExecuteScriptAsync("view==='settings'") == "true", "isolated browser loads native workspace preferences");
        using var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        var port = ((IPEndPoint)target.LocalEndpoint).Port;
        await web.ExecuteScriptAsync($"window.finishedProbe=false;window.testImage=new Image();testImage.onerror=testImage.onload=()=>window.finishedProbe=true;testImage.src='http://127.0.0.1:{port}/mock.png'");
        for (int i=0; i<50 && !target.Pending() && await web.ExecuteScriptAsync("window.finishedProbe")!="true"; i++)await Task.Delay(30);
        Check(!target.Pending() && await web.ExecuteScriptAsync("window.finishedProbe")=="true", "browser cannot load unauthorized cross-origin images");
        await Task.Delay(800);
        home.Close();
    }
}
