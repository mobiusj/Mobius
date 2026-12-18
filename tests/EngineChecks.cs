using Mobius;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows.Controls;

partial class Checks
{
    static async Task EngineFlow(string folder,Shell home,Func<Shell> openHome)
    {
        using var blocked=new TcpListener(IPAddress.Loopback,0);
        blocked.Start();
        foreach(var name in new[]{"HTTP_PROXY","HTTPS_PROXY"})
            Environment.SetEnvironmentVariable(name,"http://"+blocked.LocalEndpoint);
        Environment.SetEnvironmentVariable("NO_PROXY","127.0.0.1,localhost");
        var config=Path.Combine(folder,".config","mobius");
        var peer=Directory.CreateDirectory(Path.Combine(folder,".config","magpie")).FullName;
        var other=Path.Combine(peer,"settings.json");
        const string untouched="""{"port":3425,"lang":"en"}""";
        File.WriteAllText(other,untouched);
        foreach(var name in new[]{"lab-routed","lab-direct"})
        {
            var skill=Directory.CreateDirectory(Path.Combine(config,"library","skills",name)).FullName;
            File.WriteAllText(Path.Combine(skill,"SKILL.md"),$"---\nname: {name}\ndescription: demo\n---\nDemo");
        }
        File.WriteAllText(Path.Combine(config,"library.json"),"""
            {"skillRouter":true,"skills":[{"name":"lab-routed","agents":["codex"]},
                {"name":"lab-direct","agents":["codex"],"router":"direct"}]}
            """);
        var project=Directory.CreateDirectory(Path.Combine(folder,"迁移项目")).FullName;
        var vault=Path.Combine(folder,"Mobius","Private");
        var original=new ProjectWorkspace(Guid.NewGuid(),project,"codex","迁移项目",ProjectDirectory.Inspect(project));
        Desk.Save(Path.Combine(vault,"projects.dat"),new {Version=1,Items=new[]{original}});
        var previous=new DeskState(new(){["codex.model"]="gpt-5"},[new("技能","lab-direct",["codex"])],["codex"],"3.0");
        Desk.Save(Path.Combine(vault,"scenes.dat"),new[]{new Scene("自动恢复点",project,DateTimeOffset.UtcNow,previous)});
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        InstallCodexFixture(bin,Path.Combine(folder,"launches"));
        var shared=Directory.CreateDirectory(Path.Combine(folder,".codex")).FullName;
        File.WriteAllText(Path.Combine(shared,"config.toml"),$"[projects.'{project}']\ntrust_level='trusted'\n");
        var local=Directory.CreateDirectory(Path.Combine(project,".codex")).FullName;
        var model=Path.Combine(local,"config.toml");
        File.WriteAllText(model,"model = 'gpt-4'\n");
        using var receiver=new TcpListener(IPAddress.Loopback,0);
        receiver.Start();
        var provider=new {id="fixture",name="fixture",key="loopback-only",responses="http://"+receiver.LocalEndpoint+"/v1",models=new[]{"gpt-5"}};
        File.WriteAllText(Path.Combine(config,"providers.json"),JsonSerializer.Serialize(new {providers=new[]{provider}}));
        Environment.SetEnvironmentVariable("MOBIUS_EVIDENCE_PORT",PausePort(folder).ToString());
        home.Close();
        home=openHome();
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> ready,string reason)
        {
            for(int i=0;i<240;i++)
            {
                home.UpdateLayout();
                if(ready())return;
                await Task.Delay(25);
            }
            throw new Exception(reason);
        }
        async Task Click(string name)
        {
            await Wait(()=>Find<Button>(home).Any(b=>b.IsVisible && b.IsEnabled && b.Content as string==name),"missing action "+name);
            PressAction(home,name);
        }
        await Wait(()=>Shows(project),"3.0 project missing from Home");
        await home.NavigateManager("providers");
        await home.NavigateManager("settings");
        PressAction(home,"关于 Mobius");
        Check(Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains("Magpie v0.1.6649")),
            "About identifies the running Magpie v0.1.6649 workspace");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{true,false})
        {
            home.Width=width;
            home.Height=820;
            home.SetTheme(dark);
            home.UpdateLayout();
            var version=Find<TextBlock>(home).Single(t=>t.IsVisible && t.Text.Contains("Magpie v0.1.6649"));
            CheckNoKeyHints(home,"about");
            var shortcut=Find<TextBlock>(home).Single(t=>t.IsVisible && t.Text=="查看常用操作");
            var label=new TextBlock {Text=shortcut.Text,FontFamily=shortcut.FontFamily,
                FontWeight=shortcut.FontWeight,FontSize=shortcut.FontSize};
            label.Measure(new System.Windows.Size(double.PositiveInfinity,double.PositiveInfinity));
            Check(shortcut.ActualWidth+1>=label.DesiredSize.Width,
                "About quick panel action fits without truncation");
            version.BringIntoView();
            await Task.Delay(150);
            Snapshot((System.Windows.FrameworkElement)home.Content,$"engine-{width}-{(dark?"dark":"light")}");
        }
        PressAction(home,"隐私模式");
        Check(!Shows("Magpie v0.1.6649") && !Shows(project),"privacy hides the open About surface");
        PressAction(home,"退出隐私模式");
        Check(Shows("Magpie v0.1.6649") && FastAction(home,"关于 Mobius").Focusable,
            "About is keyboard reachable and returns to the running version");
        await home.NavigateManager("library");
        var web=home.ManagerBrowser!;
        async Task Expect(string js,string message)
        {
            for(int i=0;i<120;i++)
            {
                if(await web.ExecuteScriptAsync(js)=="true") {Check(true,message);return;}
                await Task.Delay(50);
            }
            throw new Exception(message);
        }
        await Expect("window.bootPrefs?.version==='v0.1.6649'","management page served by Magpie v0.1.6649");
        await Expect("[...document.querySelectorAll('.lib-tabs .opt')].some(e=>/Skills|技能/.test(e.innerText) && (e.click(),true))","opened Skills tab");
        await Expect("!!document.querySelector('.lib-skillroute')","skill router filter available");
        await web.ExecuteScriptAsync("document.querySelector('.lib-skillroute').click()");
        await Expect("[...document.querySelectorAll('.lib-routemenu .pm-item')].some(e=>/Not through|不经过|不通过|不走/.test(e.innerText) && (e.click(),true))","selected direct skills");
        await Expect("document.body.innerText.includes('lab-direct') && !document.body.innerText.includes('lab-routed')","router filter shows only direct skills");
        PressAction(home,"项目");
        await Click("场景工作台");
        await Click("按项目预览");
        await Click("预览变更");
        await Wait(()=>Shows("gpt-4 → gpt-5"),"legacy model preview missing");
        await Click("确认应用并启动");
        using(var request=await receiver.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10)))
        {
            using var reader=new StreamReader(request.GetStream(),leaveOpen:true);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Check(await reader.ReadLineAsync(deadline.Token)=="POST /v1/responses HTTP/1.1" &&
                File.ReadAllText(model).Contains("gpt-5"),"model read back and Codex request reached the loopback provider");
            while(!string.IsNullOrEmpty(await reader.ReadLineAsync(deadline.Token))){}
            await request.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"demo\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"id\":\"resp_lab\",\"model\":\"gpt-5\",\"status\":\"completed\"}}\n\n"u8.ToArray());
        }
        await Wait(()=>Shows("首条请求成功") && Shows("gpt-5"),"loopback reply missing from the upgraded project");
        home.Close();
        home=openHome();
        await Click("恢复点");
        await Click("预览恢复");
        await Wait(()=>Shows("gpt-5 → gpt-4"),"recovery point missing after restart");
        await Click("确认恢复");
        await Wait(()=>Shows("恢复完成"),"restore failed");
        Check(File.ReadAllText(model)=="model = 'gpt-4'\n" && !receiver.Pending(),"restored original model after one attributed reply");
        var items=(await Task.Run(Desk.Read)).Items;
        Check(items.Length==2 && items.All(i=>i.Kind=="技能" && i.Agents.SequenceEqual(["codex"])) &&
            items.Select(i=>i.Name).Order().SequenceEqual(["lab-direct","lab-routed"]),
            "both legacy skills retain only the original Codex assignment");
        Check(File.ReadAllText(other)==untouched,"independent Magpie settings preserved");
        Check(!blocked.Pending(),"no automatic native requests to the external proxy");
    }
}
