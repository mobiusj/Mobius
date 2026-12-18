using Mobius;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static int PausePort(string folder)
    {
        using var settings=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,".config","mobius","settings.json")));
        return settings.RootElement.GetProperty("port").GetInt32();
    }

    static async Task GatewayPauseRun(string folder)
    {
        CreateDesktopSettings(folder);
        using(var other=new TcpListener(IPAddress.Loopback,PausePort(folder)))
        {
            other.Start();
            Check(await Finish(Launch(folder,true,"--gateway-pause","fallback"),90)==OwnerPassed && other.Server.IsBound,
                "foreign port remains with owner");
        }
        var dir=Directory.CreateDirectory(Path.Combine(folder,".claude"));
        var config=Path.Combine(dir.FullName,"settings.json");
        File.WriteAllText(config,JsonSerializer.Serialize(new{env=new{ANTHROPIC_BASE_URL=$"http://127.0.0.1:{PausePort(folder)}"}}));
        Check(await Finish(Launch(folder,true,"--gateway-pause","pause"),90)==OwnerPassed,"isolated gateway tray actions completed");
        var journal=Path.Combine(folder,"Mobius","Private","gateway-pause.dat");
        Check(File.Exists(journal) && !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(journal)).Contains("Claude"),"pause saved privately");
        var saved=File.ReadAllBytes(journal);
        using(var other=new TcpListener(IPAddress.Loopback,PausePort(folder)))
        {
            other.Start();
            Check(await Finish(Launch(folder,true,"--gateway-pause","taken"),90)==OwnerPassed &&
                other.Server.IsBound && File.ReadAllBytes(journal).SequenceEqual(saved),"occupied port and pending list preserved");
        }
        var owner=File.ReadAllText(config);
        string external=JsonSerializer.Serialize(new{env=new{ANTHROPIC_BASE_URL="http://127.0.0.1:3425"}});
        File.WriteAllText(config,external);
        Check(await Finish(Launch(folder,true,"--gateway-pause","conflict"),90)==OwnerPassed &&
            File.ReadAllText(config)==external && File.ReadAllBytes(journal).SequenceEqual(saved),"external owner and pending list preserved");
        File.WriteAllText(config,owner);
        Check(await Finish(Launch(folder,true,"--gateway-pause","locked"),90)==OwnerPassed &&
            File.ReadAllBytes(journal).SequenceEqual(saved),"locked journal kept for retry");
        Check(await Finish(Launch(folder,true,"--gateway-pause","resume"),90)==OwnerPassed && !File.Exists(journal),"desktop restart then explicit resume clears pending list");
    }

    static async Task ExerciseGatewayPause(Shell shell,string folder,string action)
    {
        using(var free=new TcpListener(IPAddress.Loopback,0))
        {
            free.Start();
            LocalNetwork.Port=((IPEndPoint)free.LocalEndpoint).Port;
        }
        LocalNetwork.Unified=false;
        var line=Path.Combine(folder,"pause.yaml");
        File.WriteAllText(line,"""
            mode: rule
            proxies:
              - {name: Static, type: direct}
            proxy-groups:
              - name: Lab
                type: select
                proxies: [REJECT, DIRECT]
            rules: ["MATCH,Lab"]
            """);
        try
        {
            await LocalNetwork.Start(line);
            using var clash=Clash.Connect();
            var before=(await clash.Read()).Groups.Single(g=>g.Name=="Lab").Current;
            await GatewayActions(shell,folder,action);
            Check((await clash.Read()).Groups.Single(g=>g.Name=="Lab").Current==before,"isolated Clash selection and process preserved");
        }
        finally { LocalNetwork.Stop(); }
    }

    static async Task GatewayActions(Shell shell,string folder,string action)
    {
        int port=PausePort(folder);
        async Task Until(Func<bool> seen,string message)
        {
            for(int i=0;i<350 && !seen();i++)await Task.Delay(50);
            Check(seen(),message);
        }
        var menu=shell.TrayMenu;
        Window? Popup()=>shell.OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.IsVisible);
        bool Shows(string text)=>Popup() is {} w && Find<TextBlock>(w).Any(t=>t.Text.Contains(text));
        void Press(string title)=>Find<Button>(Popup()!).Single(b=>b.Content as string==title)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if(action=="fallback")
        {
            await Until(()=>Find<TextBlock>(shell).Any(t=>t.Text.Contains("网关不可用")),"host detects unavailable listener");
            menu.Show(20,20);
            var fallback=menu.Items["gateway"]!;
            Check(fallback.Text=="管理网关" && fallback.Enabled,"management replaces unverified pause");
            fallback.PerformClick();
            menu.Close();
            await Until(()=>shell.page=="网关" && Popup()==null,"management opens without pause");
            return;
        }
        if(action!="pause")
        {
            await Until(()=>Find<TextBlock>(shell).Any(t=>t.Text.Contains("网关已暂停")),"pause visible after restart");
            using var paused=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler {UseProxy=false});
            if(action!="taken")Check((await paused.GetAsync($"http://127.0.0.1:{port}/v1/models")).StatusCode==HttpStatusCode.ServiceUnavailable,"restart keeps admission closed");
            menu.Show(20,20);
            var resume=menu.Items["gateway"]!;
            Check(resume.Text=="恢复网关…","resume replaces pause");
            resume.PerformClick();
            menu.Close();
            await Until(()=>Shows("待恢复") && Shows("Claude Code"),"pending client survives restart");
            if(action=="taken")
            {
                await Until(()=>Shows("占用") && Shows("恢复失败"),"occupied listener explains recovery failure");
                Check(Find<Button>(Popup()!).Any(b=>b.Content as string=="管理网关" && b.IsEnabled) &&
                    !Find<Button>(Popup()!).Any(b=>b.Content as string=="确认恢复" && b.IsEnabled),"management available without takeover");
                Press("关闭");
                return;
            }
            if(action=="locked")
            {
                HttpStatusCode? duringDelete=null;
                shell.RemovePause=path=> {
                    using var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                    using var response=paused.GetAsync($"http://127.0.0.1:{port}/v1/models").GetAwaiter().GetResult();
                    duringDelete=response.StatusCode;
                    File.Delete(path);
                };
                Press("确认恢复");
                await Until(()=>Shows("恢复失败"),"journal in use prevents resume");
                Check(duringDelete==HttpStatusCode.ServiceUnavailable &&
                    (await paused.GetAsync($"http://127.0.0.1:{port}/v1/models")).StatusCode==HttpStatusCode.ServiceUnavailable,
                    "admission stays closed during and after failed journal deletion");
                Press("关闭");
                return;
            }
            Press("确认恢复");
            Press("确认恢复");
            if(action=="conflict")
            {
                await Until(()=>Shows("恢复失败") && Shows("接管"),"ownership change refused");
                Check((await paused.GetAsync($"http://127.0.0.1:{port}/v1/models")).StatusCode==HttpStatusCode.ServiceUnavailable,"conflict keeps admission closed");
                Press("关闭");
                return;
            }
            await Until(()=>Shows("网关已恢复"),"resume after ownership checks");
            Check((await Gateway.GetUsage(port,"today")).Calls==0,"resumed listener answers");
            Press("关闭");
            return;
        }
        await Until(()=>Find<TextBlock>(shell).Any(t=>t.Text.Contains($"网关 127.0.0.1:{port}")),"desktop owns loopback gateway");
        shell.Width=1220;
        using var pending=new TcpClient();
        await pending.ConnectAsync(IPAddress.Loopback,port);
        await pending.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(
            $"POST /v1/messages HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Length: 2\r\nContent-Type: application/json\r\n\r\n{{"));

        menu.Show(20,20);
        var entry=menu.Items["gateway"]!;
        Check(entry.Text=="暂停网关…","desktop host offers verified pause");
        entry.PerformClick();
        menu.Close();

        await Until(()=>Shows("在途请求 1"),"preview counts a live request");
        Snapshot((FrameworkElement)Popup()!.Content,"pause-day");
        Check(Shows("Clash"),"preview includes network notice");
        Check(!Shows("未检测"),"preview found client");
        Check(Shows("Claude Code"),"preview includes affected client and network notice");
        Press("取消");
        await Until(()=>Popup()==null,"cancel closes preview");
        Check((await Gateway.GetUsage(port,"today")).Calls==0,"cancel keeps gateway available");
        async Task Drain()
        {
            menu.Show(20,20);
            entry.PerformClick();
            menu.Close();
            await Until(()=>Shows("在途请求 1"),"preview refreshed");
            Check(Find<Button>(Popup()!).Any(b=>b.Content as string=="排空并暂停" && b.IsEnabled),"can choose to drain");
            Press("排空并暂停");
            Press("排空并暂停");
            await Until(()=>Shows("正在排空") && Shows("在途请求 1"),"draining one request");
        }
        using var http=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler {UseProxy=false});
        async Task<bool> Refused()=> (await http.GetAsync($"http://127.0.0.1:{port}/v1/models")).StatusCode==HttpStatusCode.ServiceUnavailable;
        shell.Width=780;
        shell.SetTheme(true);
        await Drain();
        Snapshot((FrameworkElement)Popup()!.Content,"drain-night");
        Check(await Refused(),"new calls rejected during drain");
        Press("取消");
        await Until(()=>Popup()==null,"cancel drain");
        Check((await Gateway.GetUsage(port,"today")).Calls==0,"drain cancellation restores admission");
        await Drain();
        string config=Path.Combine(folder,".claude","settings.json");
        string before=File.ReadAllText(config);
        File.WriteAllText(config,"{}");
        await pending.GetStream().WriteAsync("}"u8.ToArray());
        var response=new byte[128];
        int read=await pending.GetStream().ReadAsync(response).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Check(read>0 && !System.Text.Encoding.ASCII.GetString(response).Contains("503"),"original request allowed to complete");
        await Until(()=>Shows("暂停失败"),"takeover while draining prevents stale pause");
        Check(File.ReadAllText(config)=="{}" && (await Gateway.GetUsage(port,"today")).Calls==0,"failure restores admission and leaves external edit");
        Press("关闭");
        File.WriteAllText(config,before);
        menu.Show(20,20);
        entry.PerformClick();
        menu.Close();
        await Until(()=>Shows("在途请求 0"),"retry after conflict");
        FileStream? blockedRead=null;
        shell.PausePublished=path=>blockedRead=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None);
        try
        {
            Press("排空并暂停");
            await Until(()=>Shows("暂停失败") || Shows("已暂停"),"pause journal readback failure reported");
            Check(blockedRead!=null && await Refused() && Shows("已暂停") && Shows("清单"),
                "published journal with failed readback keeps admission closed and explains recovery");
        }
        finally {blockedRead?.Dispose();shell.PausePublished=null;}
        Check(await Refused(),"paused gateway holds port and refuses new calls");
        Press("关闭");
    }
}
