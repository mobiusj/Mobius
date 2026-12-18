using Mobius;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static string CopyExercise(string folder,string name,params string[] files)
    {
        var root=Directory.CreateDirectory(Path.Combine(folder,name)).FullName;
        foreach(var file in files)
            File.Copy(Path.Combine("tests","acceptance",name,file),Path.Combine(root,file));
        return root;
    }

    static async Task Exercise(string root,string expected,int code,string? suite=null)
    {
        var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root,
            RedirectStandardOutput=true,RedirectStandardError=true,
            ArgumentList={"-NoProfile","-NonInteractive","-File","check.ps1"}
        };
        if(suite!=null)
        {
            info.ArgumentList.Add("-Suite");
            info.ArgumentList.Add(suite);
        }
        info.Environment.Clear();
        foreach(var name in new[]{"SystemRoot","WINDIR","PATH","PATHEXT"})info.Environment[name]=Environment.GetEnvironmentVariable(name);
        foreach(var name in new[]{"USERPROFILE","HOME","TEMP","TMP","LOCALAPPDATA","APPDATA"})info.Environment[name]=root;
        using var process=Process.Start(info)!;
        var output=process.StandardOutput.ReadToEndAsync();
        var error=process.StandardError.ReadToEndAsync();
        try {await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));}
        finally {if(!process.HasExited)process.Kill();}
        Check(process.ExitCode==code && (await output).Trim()==expected && (await error).Length==0,
            "local exercise returned "+expected);
    }

    static async Task AcceptanceFlow(string folder,Shell home,Func<Shell> openHome)
    {
        var sessions=Directory.CreateDirectory(Path.Combine(folder,"simulated-sessions")).FullName;
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",sessions);
        var notes=CopyExercise(folder,"notes","check.ps1","bulletin.md","quote.md");
        var checkout=CopyExercise(folder,"checkout","check.ps1","shipping.ps1");
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name));
        foreach(var name in new[]{"codex.exe","claude.exe","node.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),Path.Combine(bin,name));
        File.WriteAllText(Path.Combine(bin,"npx.cmd"),"exit /b 1");
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_PARALLEL_FIXTURE",folder);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","native");
        var config=Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName;
        var library=Path.Combine(config,"library.json");
        File.WriteAllText(library,"""
            {"mcp":[
              {"name":"reader","command":"one"},
              {"name":"Reader","command":"two"},
              {"name":"context7","command":"npx","args":["-y","@upstash/context7-mcp"],"agents":["codex"]}
            ]}
            """);
        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<200;i++)
            {
                home.UpdateLayout();
                if(done())return;
                await Task.Delay(25);
            }
            throw new Exception(reason);
        }
        async Task Click(string label)
        {
            await Wait(()=>Find<Button>(home).Any(b=>b.IsVisible && b.IsEnabled && b.Content as string==label),"missing action "+label);
            PressAction(home,label);
        }
        async Task<ProjectWorkspace> Add(string root,bool claude=false)
        {
            await Click("添加项目");
            if(claude)await Click("Claude Code");
            Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
            await Click("保存项目");
            await Wait(()=>Shows(root),"project missing");
            return home.CurrentProject!;
        }
        async Task Select(ProjectWorkspace project)
        {
            await Click("切换项目");
            await Click("选用");
            await Wait(()=>Shows(project.Root) && home.CurrentProject==project && Find<Button>(home).Any(b=>b.IsVisible && b.Content as string=="切换项目"),"wrong project");
        }
        string[] Reports(string name)
        {
            try{return File.ReadAllLines(Path.Combine(folder,name));}
            catch(IOException){return [];}
        }
        async Task<Process> Launch(ProjectWorkspace project,int count)
        {
            await Click("继续项目");
            await Wait(()=>Shows("首条请求待验证") && Reports(project.Client).Length==count,"launch missing");
            var record=Reports(project.Client).Last().Split(' ');
            Check(record[1]==ProjectReport(project.Root) && !Shows("任务已完成"),project.Client+" opened in own directory with a fresh task");
            return Process.GetProcessById(int.Parse(record[0]));
        }
        async Task Stop(Process owned)
        {
            await Click("停止项目");
            await Click("确认停止");
            await Wait(()=>owned.HasExited && (Shows("已停止") || Shows("已取消")),"owned client did not stop");
        }
        string Suite()=>Find<TextBox>(home).Single(t=>t.IsVisible && t.IsReadOnly && t.Text.Contains("junit_suite_name=")).Text.Split('=')[1].Split(' ')[0];
        try
        {
            var a=await Add(checkout);
            await Click("项目资源");
            await Wait(()=>Shows("同名异源冲突"),"conflicting sources not displayed");
            Find<TextBox>(home).Single(t=>t.Tag as string=="搜索项目资源").Text="reader";
            await Click("全部设为必需");
            Check(Shows("待变更 0 项") && Reports("codex").Length==0,"conflicting tools excluded from bulk assignment");
            await Click("返回项目");
            using var receiver=new Receiver();
            home.ProjectProbeReceiver=receiver;
            await Click("数据权限");
            await Click("测试连接");
            Check(Shows("请先允许") && receiver.Requests.Count==0,"denied consent blocks the network probe");
            foreach(var name in new[]{"主动测试","外部发送"})
            {
                await Click("允许"+name);
                await Click("确认允许");
            }
            using var delayed=new LateReply();
            home.ProjectProbeReceiver=delayed;
            await Click("测试连接");
            await Click("确认发送");
            Check(Shows("正在连接"),"simulated slow probe in flight");
            await Click("返回项目");
            await Click("任务要求");
            await Click("必需");
            await Click("测试由失败转通过");
            await Click("保存要求");
            using var codex=await Launch(a,1);
            delayed.Result.SetResult(new(System.Net.HttpStatusCode.OK));
            await home.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
            Check(Shows("首条请求待验证") && !Shows("HTTP 200"),"local launch available during slow probe, stale response ignored");
            var attempt=home.CurrentRequest(a)!.Attempt;
            var start=new SessionEvent(Guid.NewGuid(),attempt,Guid.NewGuid(),SessionSource.Native,SessionStage.Started,DateTimeOffset.UtcNow);
            home.PublishSessionEvent(start);
            var b=await Add(notes,true);
            using var claude=await Launch(b,1);
            await Exercise(notes,"FAIL bulletin quote",1);
            File.WriteAllText(Path.Combine(notes,"quote.md"),"The north pier reopens on 14 May at 09:30.");
            await Exercise(notes,"PASS bulletin quote",0);
            await Click("人工核对");
            await Click("已收到完整回复");
            await Click("验收任务");
            var pending=File.ReadAllBytes(index);
            await Click("取消");
            Check(Shows("任务待验收") && pending.SequenceEqual(File.ReadAllBytes(index)),"quote review cancellation preserves project");
            await Click("验收任务");
            var confirm=FastAction(home,"确认完成");
            await Click("确认完成");
            await Wait(()=>Shows("任务已完成") && Shows("本次用时"),"simulated quote review missing");
            var accepted=File.ReadAllBytes(index);
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var quote=home.Projects.Baseline(b)!;
            Check(accepted.SequenceEqual(File.ReadAllBytes(index)) && quote.Acceptance==SessionSource.Desktop &&
                !codex.HasExited && !claude.HasExited && home.Projects.Baseline(a)==null,
                "simulated manual review accepted once on Claude only");
            Console.WriteLine($"SIM notes {(quote.Accepted-home.CurrentRequest(b)!.Opened).TotalMilliseconds:F0} ms");
            await Select(a);
            Check(Shows("已关联本次请求") && !Shows("任务已完成"),"Codex still waiting after Claude success");
            var end=DateTimeOffset.UtcNow;
            home.PublishSessionEvent(new(Guid.NewGuid(),attempt,start.RequestId,SessionSource.Native,SessionStage.Returned,end,
                new(start.At,end,200,true,25,0,1,"probe@example.invalid","sk-fake-acceptance",false,Spans:[new("fixture_tool_arg",1,5)])));
            Check(Shows("等待 Context7 调用结果"),"model reply alone cannot satisfy tool requirement");
            home.PublishSessionEvent(new(Guid.NewGuid(),attempt,start.RequestId,SessionSource.Native,SessionStage.Tool,DateTimeOffset.UtcNow,
                ToolStarted:end,ToolName:"Context7"));
            await Click("核对测试报告");
            await Exercise(checkout,"FAIL shipping threshold",1,Suite());
            await Click("允许读取失败报告");
            await Wait(()=>Shows("已核实失败"),"shipping failure missing from task");
            File.WriteAllText(Path.Combine(checkout,"shipping.ps1"),"param([int]$subtotal)\nif ($subtotal -ge 5000) {0} else {600}\n");
            await Exercise(checkout,"PASS shipping threshold",0,Suite());
            await Click("允许读取复测报告");
            await Wait(()=>Shows("任务已完成") && Shows("本次用时"),"shipping fix missing");
            var fix=home.Projects.Baseline(a)!;
            Check(Shows("JUnit 报告") && fix.RequestId==start.RequestId && fix.ToolResult==SessionSource.Native &&
                home.Projects.Baseline(b)==quote,"shipping regression accepted on matching request only");
            Console.WriteLine($"SIM checkout {(fix.Accepted-home.CurrentRequest(a)!.Opened).TotalMilliseconds:F0} ms");

            var diagnostics=JsonSerializer.Serialize(new[]{home.Projects.Diagnostics(a),home.Projects.Diagnostics(b)});
            Check(!HasPrivateContent(diagnostics,folder),"stored diagnostics exclude raw inputs from both projects");
            await Click("数据权限");
            await Click("预览诊断");
            const string preview="Mobius · 项目诊断\n公开首页响应 0 次";
            Check(Shows(preview),"late probe excluded from reviewed diagnostic");
            await Click("保存摘要");
            Check(File.ReadAllText(Path.Combine(folder,"summary.txt"))==preview,"exported diagnostic matches the full preview");
            await Click("返回项目");
            await Stop(codex);
            Check(!claude.HasExited,"stopping Codex leaves Claude available");
            await Select(b);
            await Stop(claude);
            home.Close();
            home=openHome();
            await Wait(()=>Shows(notes) && Shows("上次成功"),"Claude project missing after restart");
            Check(Shows("人工验收") && !Shows("JUnit") && !Shows("Context7") && home.Projects.Baseline(b)==quote,
                "reopened notes retain only manual review");
            using var resumed=await Launch(b,2);
            var reports=Reports("reports");
            Check(reports.Length==2 && reports[0].StartsWith("--session-id ") && reports[1]==reports[0].Replace("--session-id","--resume"),
                "Claude resumed its original project session");
            await Select(a);
            Check(Shows("JUnit 报告") && Shows("上次 Context7 调用成功") && home.Projects.Baseline(a)==fix,
                "reopened checkout retains its own verified test and tool result");
            using var reopened=await Launch(a,2);
            var next=home.CurrentRequest(a)!.Attempt;
            Check(next.RunId!=attempt.RunId && !resumed.HasExited,"reopened projects run side by side");
            var crash=Path.Combine(folder,"crash-codex");
            File.WriteAllText(crash,"fail");
            await Wait(()=>reopened.HasExited && Shows("异常退出"),"missing crash recovery action");
            File.Delete(crash);
            using var retry=await Launch(a,3);
            Check(home.CurrentRequest(a)!.Attempt.RunId!=next.RunId && !resumed.HasExited &&
                home.Projects.Baseline(a)==fix && home.Projects.Baseline(b)==quote,
                "Codex crash and retry preserve both baselines and live Claude session");
            await Exercise(checkout,"PASS shipping threshold",0);
            await Exercise(notes,"PASS bulletin quote",0);
            await Stop(retry);
            await Select(b);
            await Stop(resumed);
        }
        finally
        {
            File.WriteAllText(Path.Combine(folder,"end"),"done");
            // Claude must see its own cwd for resume. Discard its isolated transcript after the run.
            if(Directory.GetParent(sessions)?.FullName==folder && Directory.Exists(sessions))Directory.Delete(sessions,true);
        }
        CheckAcceptanceEvidence(folder);
    }

    static bool HasPrivateContent(string value,string folder)
    {
        string[] sensitive=[folder,JsonSerializer.Serialize(folder)[1..^1],folder.Replace(@"\",@"\\"),
            "probe@example.invalid","sk-fake-acceptance","fixture_tool_arg","shipping_threshold","north pier"];
        return sensitive.Any(s=>value.Contains(s,StringComparison.OrdinalIgnoreCase));
    }

    static void CheckAcceptanceEvidence(string folder)
    {
        var files=Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories)
            .Where(f=>Path.GetExtension(f) is ".log" or ".txt" or ".dat" or ".jsonl" or "");
        Check(!files.Any(f=>HasPrivateContent(File.ReadAllText(f),folder)),"no raw paths, credentials, arguments or project text in evidence files");
    }
}
