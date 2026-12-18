using Mobius;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static int ParallelClient(string folder,string[] args)
    {
        string client=Path.GetFileNameWithoutExtension(Environment.ProcessPath)!;
        string root=Directory.GetCurrentDirectory();
        if(args is ["app-server"] or ["auth",_])return AccountClient(folder);
        if(client=="codex" && args is ["--help"]){Console.WriteLine("  resume   Resume a previous interactive session");return 0;}
        if(client=="codex" && args is ["--version"]){Console.WriteLine("codex-cli 0.120.0");return 0;}
        if(client=="codex" && args is not ["external"])
            File.AppendAllLines(Path.Combine(folder,"commands"),[args switch {
                ["resume",var id]=>"resume "+ProjectReport(id),[]=>"new",_=>"unexpected"
            }]);
        if(client=="claude")
        {
            var result=ClaudeFixture(Path.Combine(folder,"reports"),args);
            if(result!=0 || args is ["--version" or "--help"])return result;
        }
        string name=args is ["external"]?"external":client;
        File.AppendAllLines(Path.Combine(folder,name),[Environment.ProcessId+" "+ProjectReport(root)]);
        if(args is ["resume",var session] && int.TryParse(Environment.GetEnvironmentVariable("MOBIUS_EVIDENCE_PORT"),out var port))
        {
            if(EvidenceClient(port).GetAwaiter().GetResult()!=0)return 3;
            if(EvidenceClient(port,session).GetAwaiter().GetResult()!=0)return 4;
        }
        for(int i=0;i<2400;i++)
        {
            if(File.Exists(Path.Combine(folder,"crash-"+name)))return 41;
            if(File.Exists(Path.Combine(folder,"close-"+name)))return 0;
            if(File.Exists(Path.Combine(folder,"end")))return 0;
            Thread.Sleep(25);
        }
        return 2;
    }

    static async Task ParallelFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string name)=>Find<Button>(home).FirstOrDefault(b=>b.IsVisible && b.IsEnabled && b.Content as string==name);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> ready,string reason)
        {
            for(int i=0;i<180;i++)
            {
                home.UpdateLayout();
                if(ready())return;
                await Task.Delay(25);
            }
            throw new Exception(reason);
        }
        static void Fire(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Click(string name)
        {
            await Wait(()=>Action(name)!=null,"missing action "+name);
            Fire(Action(name)!);
            home.UpdateLayout();
        }
        async Task<ProjectWorkspace> Open(string path,bool claude=false)
        {
            await Click("添加项目");
            if(claude)await Click("Claude Code");
            Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=path;
            await Click("保存项目");
            await Wait(()=>Shows(path),"missing project");
            await Click("继续项目");
            await Wait(()=>Shows("首条请求待验证"),"missing project launch");
            return home.CurrentProject!;
        }
        string[] Reports(string name)
        {
            try{return File.ReadAllLines(Path.Combine(folder,name));}
            catch(IOException){return [];}
        }
        async Task<Process> Running(string name,string path,int count=1)
        {
            await Wait(()=>Reports(name).Length==count,"missing client report: "+name);
            var report=Reports(name).Last().Split(' ');
            Check(report[1]==ProjectReport(path),name+" launched in own project");
            return Process.GetProcessById(int.Parse(report[0]));
        }
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name));
        foreach(var exe in new[]{"codex.exe","claude.exe"})File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),Path.Combine(bin,exe));
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_PARALLEL_FIXTURE",folder);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","native");
        home.LaunchLoginPage=_=>throw new Exception("external login blocked in tests");
        var first=Directory.CreateDirectory(Path.Combine(folder,"甲 & 开发")).FullName;
        var second=Directory.CreateDirectory(Path.Combine(folder,"乙 文档")).FullName;
        using var external=Process.Start(new ProcessStartInfo(Path.Combine(bin,"codex.exe")) {
            WorkingDirectory=first,UseShellExecute=false,CreateNoWindow=true,ArgumentList={"external"}
        })!;
        try
        {
            var a=await Open(first);
            using var codex=await Running("codex",first);
            var attempt=home.CurrentRequest(a)!.Attempt;
            var start=new SessionEvent(Guid.NewGuid(),attempt,Guid.NewGuid(),SessionSource.Native,SessionStage.Started,DateTimeOffset.UtcNow);
            home.PublishSessionEvent(start);
            var b=await Open(second,true);
            using var claude=await Running("claude",second);
            await Click("项目账号");
            await Click("官方授权");
            await Wait(()=>Shows("全局登录冲突") && Shows("Claude Code"),"shared login change allowed in live Claude project");
            Check(Reports("events").Length==0,"same-client login blocked before any external side effect");
            await Click("收起账号");
            await Click("人工核对");
            await Click("已收到完整回复");
            await Click("验收任务");
            await Click("确认完成");
            await Wait(()=>Shows("任务已完成"),"Claude result missing");
            var accepted=home.Projects.Baseline(b);
            await Click("切换项目");
            await Click("选用");
            await Wait(()=>Shows("已关联本次请求"),"wrong project after switch");
            await Click("继续项目");
            await Task.Delay(350);
            Check(Reports("codex").Length==1 && home.CurrentRequest(a)?.Attempt==attempt,"continue a live project reuses its launch");
            string index=Path.Combine(folder,"Mobius","Private","projects.dat");
            var bytes=File.ReadAllBytes(index);
            await Click("数据权限");
            await Click("删除项目");
            Check(Shows("停止项目") && Action("确认删除")==null && !codex.HasExited &&
                File.ReadAllBytes(index).SequenceEqual(bytes),"running project without tool copy blocks deletion before confirmation");
            await Click("返回项目");
            await Click("继续项目");
            Check(home.CurrentRequest(a)?.Attempt==attempt && Reports("codex").Length==1,"blocked deletion preserves one owned client and stop entry");
            await Click("停止项目");
            await Click("取消");
            Check(!codex.HasExited && File.ReadAllBytes(index).SequenceEqual(bytes),"cancel stop keeps client and project record");
            await Click("停止项目");
            var confirm=Action("确认停止")!;
            Fire(confirm);
            Fire(confirm);
            await Wait(()=>codex.HasExited && Shows("已取消"),"stop did not end only the owned client");
            var end=DateTimeOffset.UtcNow;
            home.PublishSessionEvent(new(Guid.NewGuid(),attempt,start.RequestId,SessionSource.Native,SessionStage.Returned,end,
                new(start.At,end,200,true,20,0,1,"OpenAI","gpt-5",false)));
            Check(!external.HasExited && !claude.HasExited && home.Projects.Diagnostics(a).LastRequest?.Cancelled==true &&
                home.Projects.Baseline(a)==null && accepted!=null && home.Projects.Baseline(b)==accepted,
                "stop isolates external peer and completed Claude project from cancelled Codex and late response");
            await Click("继续项目");
            using var reopened=await Running("codex",first,2);
            await Wait(()=>Shows("首条请求待验证"),"reopen did not begin a fresh request");
            Check(home.CurrentRequest(a)?.Attempt.RunId!=attempt.RunId && !claude.HasExited && !external.HasExited,
                "reopening creates an independent launch in the same project");
            File.WriteAllText(Path.Combine(folder,"crash-codex"),"fail");
            await Wait(()=>reopened.HasExited && Shows("异常退出") && Action("停止项目")==null,"process exit code did not reach project evidence");
            File.Delete(Path.Combine(folder,"crash-codex"));
            Check(home.Projects.Diagnostics(a).LastRequest?.Events.Last().Stage==SessionStage.Crashed && !external.HasExited,
                "abnormal exit is attributed to the reopened process");
            await Click("切换项目");
            await Click("选用");
            await Wait(()=>Shows("任务已完成"),"other project lost task");
            await Click("停止项目");
            await Click("确认停止");
            await Wait(()=>claude.HasExited && Shows("已停止"),"finished client cannot be stopped");
            await Click("继续项目");
            using var resumed=await Running("claude",second,2);
            var reports=Reports("reports");
            Check(reports.Length==2 && reports[1]==reports[0].Replace("--session-id","--resume") && home.Projects.Baseline(b)==accepted,
                "Claude resumes its own UUID after stop with prior acceptance intact");
            File.WriteAllText(Path.Combine(folder,"close-claude"),"close");
            await Wait(()=>resumed.HasExited && Shows("客户端已退出") && Action("停止项目")==null,"normal terminal close did not update live client state");
            File.Delete(Path.Combine(folder,"close-claude"));
            await Click("新建会话");
            await Click("确认新建");
            using var fresh=await Running("claude",second,3);
            await Wait(()=>Shows("首条请求待验证"),"new session failed");
            Check(home.Projects.Diagnostics(b).LastRequest?.Events.Last().Stage==SessionStage.Reset && !external.HasExited,
                "explicit new session records the reset of the prior unverified launch");
            await Click("切换项目");
            await Click("选用");
            await Wait(()=>Shows(first),"lost Codex project");
            await Click("项目账号");
            await Click("核对登录");
            await Wait(()=>Action("确认绑定")!=null,"different client blocked Codex identity check");
            Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text="模拟账号";
            await Click("确认绑定");
            await Wait(()=>Shows("期望账号 · 模拟账号"),"account binding failed");
            await Click("继续项目");
            using var active=await Running("codex",first,3);
            await Click("项目账号");
            await Click("核对登录");
            await Click("退出登录");
            await Click("确认退出");
            await Wait(()=>Shows("全局登录冲突"),"logout reached a running client's shared account");
            Check(!Reports("events").Contains("account/logout") && !external.HasExited && !fresh.HasExited,
                "identity checks work across clients but live shared logout is blocked");
            await Click("收起账号");
            await Click("停止项目");
            await Click("确认停止");
            await Wait(()=>active.HasExited && Shows("已停止"),"failed to stop bound Codex");
            var id=Guid.NewGuid().ToString("D");
            void FixtureThread(string cwd)=>File.WriteAllText(Path.Combine(folder,"thread.json"),
                JsonSerializer.Serialize(new{id,cwd,ephemeral=false,preview="fixture private thread",turns=Array.Empty<string>()}));
            FixtureThread(second);
            await Click("指定会话");
            void Enter(string value)=>Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=value;
            Enter("--last");
            await Click("确认关联");
            Check(Shows("UUID") && !Reports("events").Contains("thread/read"),"only an explicit session UUID can reach Codex");
            Enter(id);
            var original=File.ReadAllBytes(index);
            await Click("确认关联");
            using(var tray=home.BuildTrayMenu())
            {
                tray.Show(20,20);
                Check(Shows("正在核对项目目录") && !tray.Items["exit"]!.Enabled,"manual session check holds tray exit until the client has finished");
                tray.Close();
            }
            await Wait(()=>Shows("无法核对项目会话"),"Codex accepted different project directory");
            await Click("取消");
            Check(original.SequenceEqual(File.ReadAllBytes(index)) && Reports("commands").Length==3,"wrong project leaves launch count and bindings intact");
            FixtureThread(first);
            await Click("指定会话");
            Enter(id);
            await Click("确认关联");
            await Wait(()=>Shows("已关联本项目会话"),"Codex project session not bound");
            Check(!Shows(id) && !Shows("fixture private thread") && !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(index)).Contains(id),
                "Codex reference remains private");
            using var model=new TcpListener(IPAddress.Loopback,0);
            model.Start();
            using var reserved=new TcpListener(IPAddress.Loopback,0);
            reserved.Start();
            int port=((IPEndPoint)reserved.LocalEndpoint).Port;
            var config=Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName;
            File.WriteAllText(Path.Combine(config,"settings.json"),JsonSerializer.Serialize(new {port,hideRequestText=true}));
            var provider=new {id="fixture",name="fixture",key="dummy-local-only",responses="http://"+model.LocalEndpoint+"/v1",models=new[]{"gpt-5"}};
            File.WriteAllText(Path.Combine(config,"providers.json"),JsonSerializer.Serialize(new {providers=new[]{provider}}));
            reserved.Stop();
            await home.StartGateway();
            await Wait(()=>{try{return Gateway.Port()==port;}catch(IOException){return false;}},"isolated gateway did not start");
            Environment.SetEnvironmentVariable("MOBIUS_EVIDENCE_PORT",port.ToString());
            await Click("继续项目");
            using var restored=await Running("codex",first,4);
            Environment.SetEnvironmentVariable("MOBIUS_EVIDENCE_PORT",null);
            async Task Reply()
            {
                using var call=await model.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
                using var reader=new StreamReader(call.GetStream(),leaveOpen:true);
                using var timeout=new CancellationTokenSource(3000);
                while(!string.IsNullOrEmpty(await reader.ReadLineAsync(timeout.Token))){}
                await call.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\",\"model\":\"gpt-5\"}}\n\n"u8.ToArray());
            }
            await Reply();
            await Task.Delay(900);
            Check(!Shows("请求成功"),"another Codex thread in the same process cannot finish this request");
            await Reply();
            await Wait(()=>Shows("首条请求成功"),"matching resumed Codex request not attributed");
            Check(Reports("commands").Last()=="resume "+ProjectReport(id) && !external.HasExited && !fresh.HasExited,
                "Codex receives only resume and verified project session id");
            await Click("停止项目");
            await Click("确认停止");
            await Wait(()=>restored.HasExited && Shows("已停止"),"resumed client was not stopped");
            var stopped=home.CurrentRequest(a)!;
            var afterStop=File.ReadAllBytes(index);
            var later=DateTimeOffset.UtcNow;
            home.PublishSessionEvent(new(Guid.NewGuid(),stopped.Attempt,stopped.RequestId!.Value,SessionSource.Native,
                SessionStage.Tool,later,ToolStarted:stopped.Reply!.Finished,ToolName:"Context7"));
            Check(Action("验收任务")==null && stopped.Cancelled && stopped.Succeeded && afterStop.SequenceEqual(File.ReadAllBytes(index)),
                "stop after reply retains the response but blocks late tool events and task acceptance");
            await Click("隐藏项目");
            home.data.Time=DateTime.Now;
            await Click("切换项目");
            foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
            {
                home.Width=width;
                home.Height=780;
                home.SetTheme(dark);
                home.UpdateLayout();
                Check(!Shows(first) && !Shows(second) && Shows("运行中"),"private project switcher retains live client status");
                Snapshot((FrameworkElement)home.Content,$"parallel-{width}-{(dark?"dark":"light")}");
            }
            home.Close();
            home=openHome();
            FixtureThread(second);
            await Click("继续项目");
            await Wait(()=>Shows("无法核对项目会话") && Action("新建会话")!=null,"stale Codex thread not checked again on restart");
            var beforeNew=File.ReadAllBytes(index);
            await Click("新建会话");
            await Click("取消");
            Check(beforeNew.SequenceEqual(File.ReadAllBytes(index)) && Reports("commands").Length==4,"cancel new session preserves private reference");
            await Click("新建会话");
            await Click("确认新建");
            using var replacement=await Running("codex",first,5);
            Check(Reports("commands").Last()=="new" && !external.HasExited && !fresh.HasExited,
                "stale Codex thread replaced only on explicit new session");
        }
        finally
        {
            File.WriteAllText(Path.Combine(folder,"end"),"done");
            await external.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
        }
    }
}
