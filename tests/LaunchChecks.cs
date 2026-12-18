using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static string[] ReadLaunchLog(string path)
    {
        try
        {
            // The client may append its next launch while Home polls this file.
            using var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
            using var reader=new StreamReader(input);
            var lines=new List<string>();
            while(reader.ReadLine() is {} line)lines.Add(line);
            return lines.ToArray();
        }
        catch(IOException){return [];}
    }

    static async Task LaunchFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string label)=>Find<Button>(home).FirstOrDefault(b=>b.Content as string==label && b.IsVisible && b.IsEnabled);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<250;i++)
            {
                home.UpdateLayout();
                if(done())return;
                await Task.Delay(20);
            }
            throw new Exception(reason);
        }
        static void Fire(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Click(string label)
        {
            await Wait(()=>Action(label)!=null,"missing action: "+label);
            Fire(Action(label)!);
            home.UpdateLayout();
        }
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        var root=Directory.CreateDirectory(Path.Combine(folder,"checkout")).FullName;
        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        var report=Path.Combine(folder,"launches");
        InstallCodexFixture(bin,report);
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Click("继续项目");
        await Wait(()=>Shows("首条请求待验证") && ReadLaunchLog(report).Length==1,"missing initial launch");
        Check(Action("验收任务")==null,"opening the client cannot finish the task");
        await Click("人工核对");
        await Click("已收到完整回复");
        Check(Shows("任务待验收") && Action("验收任务") is {Focusable:true},"a reply opens separate task acceptance");
        var pending=File.ReadAllBytes(index);
        await Click("验收任务");
        await Click("取消");
        Check(Shows("任务待验收") && pending.SequenceEqual(File.ReadAllBytes(index)),"cancel leaves task and encrypted project untouched");
        await Click("验收任务");
        var accept=Action("确认完成")!;
        Fire(accept);
        await Wait(()=>Shows("任务已完成"),"task confirmation failed");
        var saved=File.ReadAllBytes(index);
        Fire(accept);
        Check(!Shows("任务待验收") && Shows("人工验收") && Shows("成功基线") && saved.SequenceEqual(File.ReadAllBytes(index)) &&
            !saved.SequenceEqual(pending),"explicit acceptance saves one private baseline, replay ignored");
        home.Close();
        home=openHome();
        Check(Shows("人工验收") && Shows("上次成功") && Shows("无变化"),"Home restores the last successful environment");
        await Click("继续项目");
        await Wait(()=>Shows("首条请求待验证") && ReadLaunchLog(report).Length==2,"next-day launch unavailable");
        Check(ReadLaunchLog(report).SequenceEqual([ProjectReport(root),ProjectReport(root)]) && !Shows("任务已完成"),
            "one click opens the previous directory and begins a distinct task");
        await Click("停止核对");
        await Click("任务要求");
        var beforeEdit=File.ReadAllBytes(index);
        await Click("必需");
        await Click("取消");
        Check(beforeEdit.SequenceEqual(File.ReadAllBytes(index)),"cancelling requirement preview preserves project");
        await Click("任务要求");
        await Click("可选");
        await Click("保存要求");
        home.Close();
        home=openHome();
        await Click("查看 1 项变化");
        Check(Shows("Context7 变为可选"),"Home compares the saved task requirement to the last successful run");
        await Click("继续项目");
        await Click("取消");
        Check(File.ReadAllLines(report).Length==2,"cancel before degraded launch opens no process");
        await Click("继续项目");
        await Click("跳过可选工具");
        await Wait(()=>Shows("首条请求待验证") && ReadLaunchLog(report).Length==3,"explicit degraded launch failed");
        await Click("人工核对");
        await Click("已收到完整回复");
        await Click("验收任务");
        await Click("确认完成");
        home.Close();
        home=openHome();
        Check(Shows("已跳过可选 Context7"),"a skipped optional dependency remains visible on the next visit");
        await Click("任务要求");
        await Click("必需");
        await Click("保存要求");
        var lab=Directory.CreateDirectory(Path.Combine(folder,"login")).FullName;
        Environment.SetEnvironmentVariable("MOBIUS_ACCOUNT_FIXTURE",lab);
        home.LaunchLoginPage=_=>{};
        await Click("项目账号");
        await Click("核对登录");
        await Wait(()=>Action("确认绑定")!=null,"simulated identity unavailable");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text="甲";
        await Click("确认绑定");
        await Wait(()=>Shows("期望账号 · 甲"),"setup login failed");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","pause-account");
        await Click("继续项目");
        await Wait(()=>File.Exists(Path.Combine(lab,"account-started")),"delayed launch login missing");
        await Wait(()=>File.Exists(Path.Combine(bin,"help-started")) && Shows("Context7 依赖待核对") && Action("取消授权")!=null,
            "local capability and missing tool feedback blocked by slow account check");
        await Click("取消授权");
        await Wait(()=>Shows("已取消授权") && Action("收起账号")!=null,"delayed launch login not cancelled");
        Check(!File.Exists(Path.Combine(lab,"started")) && ReadLaunchLog(report).Length==3 && Action("修复依赖")==null,
            "parallel preflight cancellation cannot start a client or authorize tool repair");
        await Click("收起账号");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE",null);
        var expired=Path.Combine(lab,"signed-out");
        File.WriteAllText(expired,"expired");
        await Click("继续项目");
        await Wait(()=>Shows("请重新授权"),"expected login was not checked first");
        Check(Action("修复依赖")==null && !File.Exists(Path.Combine(lab,"started")),"expired login blocks tool repair and launch");
        File.Delete(expired);
        var library=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName,"library.json");
        File.WriteAllText(library,"""{"mcp":[{"name":"context7","command":"npx","args":["-y","@upstash/context7-mcp"],"agents":["codex"]}]}""");
        File.Copy(Path.Combine(bin,"codex.exe"),Path.Combine(bin,"node.exe"));
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(bin,"node_modules","npm","bin")).FullName,"npm-cli.js"),"fixture");
        var events=Path.Combine(bin,"events");
        File.WriteAllText(events,"");
        await Click("官方授权");
        await Wait(()=>Shows("缺少命令") && Action("修复依赖")!=null,"return from authorization did not resume required dependency check");
        Check(Action("跳过可选工具")==null && File.ReadAllLines(events).Length==0,"required tool cannot be bypassed or started without consent");
        var project=home.CurrentProject!;
        await Click("修复依赖");
        Check(Shows("请先允许"),"blocked repair explains missing project permissions");
        await Click("数据权限");
        foreach(var label in new[]{"允许安装依赖","允许启动新工具","允许外部发送"})
        {
            await Click(label);
            await Click("确认允许");
        }
        await Click("返回项目");
        await Wait(()=>Shows("缺少命令") && Action("修复依赖")!=null,"grants did not return to original blocker");
        await Click("修复依赖");
        await Click("确认修复依赖");
        await Click("启动验证会话");
        await Click("确认启动");
        await Click("刷新工具清单");
        await Click("携工具继续项目");
        await Click("确认继续");
        await Wait(()=>Shows("首条请求待验证") && ReadLaunchLog(events).LastOrDefault()=="continue-"+ProjectReport(root),"tool-assisted launch did not return to original project");
        var current=home.CurrentRequest(project)!;
        var now=DateTimeOffset.UtcNow;
        var request=Guid.NewGuid();
        var reply=new GatewayObservation.Reply(now,now.AddSeconds(1),200,true,50,0,1,"OpenAI","gpt-5",false);
        home.PublishSessionEvent(new(Guid.NewGuid(),current.Attempt,request,SessionSource.Native,SessionStage.Started,now));
        home.PublishSessionEvent(new(Guid.NewGuid(),current.Attempt,request,SessionSource.Native,SessionStage.Returned,now.AddSeconds(1),reply));
        Check(Shows("首条请求成功") && Shows("任务待验收") && Shows("等待 Context7 调用结果") && Action("验收任务")==null,
            "inventory and model success cannot substitute for the required tool result");
        var finished=now.AddSeconds(2);
        var tool=new SessionEvent(Guid.NewGuid(),current.Attempt,request,SessionSource.Native,SessionStage.Tool,finished,ToolStarted:now.AddSeconds(1));
        home.PublishSessionEvent(tool);
        Check(Action("验收任务")==null,"anonymous tool timing cannot complete a Context7 requirement");
        var result=tool with {Id=Guid.NewGuid(),ToolName="Context7"};
        home.PublishSessionEvent(result with {Source=SessionSource.ActiveTest});
        home.PublishSessionEvent(result with {Attempt=current.Attempt with {Number=2}});
        home.PublishSessionEvent(result with {RequestId=Guid.NewGuid()});
        home.PublishSessionEvent(result with {Id=Guid.NewGuid(),ToolName="other@example.invalid"});
        Check(Action("验收任务")==null && !System.Text.Json.JsonSerializer.Serialize(home.Projects.Diagnostics(project)).Contains("other@"),
            "probe, wrong attempt, unrelated request and other tool excluded and redacted");
        home.PublishSessionEvent(result with {Id=Guid.NewGuid(),ToolFailed=true});
        Check(Shows("Context7 调用失败") && Action("验收任务")==null && Action("核对工具结果")==null,"a known failure blocks manual override");
        home.PublishSessionEvent(result with {At=finished.AddSeconds(1)});
        await Click("验收任务");
        var stale=Action("确认完成")!;
        home.PublishSessionEvent(result with {Id=Guid.NewGuid(),ToolFailed=true,At=finished.AddSeconds(2)});
        Fire(stale);
        Check(Shows("任务待验收") && Shows("Context7 调用失败") && !Shows("任务已完成"),"late failure invalidates an open review");
        var retry=result with {Id=Guid.NewGuid(),At=finished.AddSeconds(3)};
        home.PublishSessionEvent(retry);
        Check(Shows("Context7 调用成功") && Shows("任务待验收"),"matching retried result still needs goal confirmation");
        Check(Shows("项目环境") && Shows("本次任务") && Shows("首条请求成功"),"Home separates environment and this task before confirmation");
        Check(!Shows("实际加载待验证"),"confirmed result clears stale launch status");
        await Click("隐藏项目");
        home.data.Time=DateTime.Now;
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=800;
            home.SetTheme(dark);
            home.Render();
            home.UpdateLayout();
            Check(!Shows(root) && !Shows("甲") && Action("验收任务") is {Focusable:true},"private acceptance action available by keyboard");
            Snapshot((FrameworkElement)home.Content,$"launch-{width}-{(dark?"dark":"light")}");
        }
        await Click("显示项目");
        await Click("验收任务");
        var beforeFailure=File.ReadAllBytes(index);
        using(var locked=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))await Click("确认完成");
        Check(Shows("基线保存失败") && Shows("任务待验收") && beforeFailure.SequenceEqual(File.ReadAllBytes(index)),
            "locked baseline keeps previous success and allows retry");
        await Click("验收任务");
        await Click("确认完成");
        var accepted=File.ReadAllBytes(index);
        home.PublishSessionEvent(retry);
        Check(Shows("任务已完成") && !Shows("任务待验收") && accepted.SequenceEqual(File.ReadAllBytes(index)),"duplicate tool result does not rewrite accepted task");
        home.Close();
        home=openHome();
        Check(Shows("Context7 调用成功") && Shows("人工验收") && !Shows("已跳过可选 Context7"),"only the confirmed task replaces the previous baseline");
        await Click("继续项目");
        await Wait(()=>Action("确认继续")!=null && Shows("Upstash"),"known private copy was not offered directly after restart");
        var beforeCancel=File.ReadAllLines(events);
        await Click("取消");
        Check(beforeCancel.SequenceEqual(File.ReadAllLines(events)),"cancelling the instance-only tool preview never opens a new client");
        await Click("继续项目");
        await Click("确认继续");
        await Wait(()=>Shows("首条请求待验证") && ReadLaunchLog(events).Length==beforeCancel.Length+1,"private copy was not reused once");
        await Click("人工核对");
        await Click("已收到完整回复");
        await Click("核对工具结果");
        await Click("取消");
        Check(Action("验收任务")==null,"manual reply does not confirm a tool call");
        await Click("核对工具结果");
        await Click("已核实调用成功");
        Check(Shows("人工核对工具") && Shows("任务待验收"),"manual tool result still requires separate task confirmation");
        await Click("验收任务");
        await Click("确认完成");
        home.Close();
        home=openHome();
        Check(Shows("人工核对工具") && !Shows("客户端结果"),"manual tool source survives restart");
        await Click("验证工具");
        await Click("移除专用副本");
        await Click("确认移除");
        await Wait(()=>Shows("已移除专用副本"),"simulated copy was not removed");
        await Click("返回项目");
        await Click("查看 1 项变化");
        Check(Shows("Context7 专用副本已变更"),"changed installation shown as a difference from successful environment");
        await Click("任务要求");
        await Click("测试由失败转通过");
        await Click("保存要求");
        File.WriteAllText(Path.Combine(bin,"npx.cmd"),"fixture");
        File.Move(events,Path.Combine(bin,"tool-log"));
        await Click("继续项目");
        await Wait(()=>Shows("首条请求待验证"),"no automatic acceptance launch");
        var launched=home.CurrentRequest(project)!;
        var began=DateTimeOffset.UtcNow;
        var message=Guid.NewGuid();
        var target=Guid.NewGuid();
        var assertion=new TaskAssertion(Guid.NewGuid(),launched.Attempt,message,SessionSource.Native,target,began.AddMilliseconds(10),false);
        home.PublishSessionEvent(new(Guid.NewGuid(),launched.Attempt,message,SessionSource.Native,SessionStage.Started,began));
        home.PublishTaskAssertion(assertion);
        home.PublishTaskAssertion(assertion with {Id=Guid.NewGuid(),Passed=true,At=began.AddMilliseconds(20)});
        Check(!Shows("任务已完成"),"early assertions cannot establish response success");
        var end=began.AddMilliseconds(30);
        home.PublishSessionEvent(new(Guid.NewGuid(),launched.Attempt,message,SessionSource.Native,SessionStage.Returned,end,reply with {Started=began,Finished=end}));
        var green=assertion with {Id=Guid.NewGuid(),Passed=true,At=end.AddMilliseconds(50)};
        home.PublishTaskAssertion(green);
        Check(Shows("任务待验收") && !Shows("任务已完成"),"automated check requires the matching tool first");
        home.PublishSessionEvent(tool with {Id=Guid.NewGuid(),ToolName="Context7",Attempt=launched.Attempt,RequestId=message,ToolStarted=end,At=end.AddMilliseconds(20)});
        var red=assertion with {Id=Guid.NewGuid(),At=end.AddMilliseconds(30)};
        home.PublishTaskAssertion(red);
        home.PublishTaskAssertion(green with {Attempt=green.Attempt with {RunId=Guid.NewGuid()}});
        home.PublishTaskAssertion(green with {RequestId=Guid.NewGuid()});
        home.PublishTaskAssertion(green with {Source=SessionSource.ActiveTest});
        home.PublishTaskAssertion(green with {Target=Guid.NewGuid()});
        home.PublishTaskAssertion(green with {At=end});
        home.PublishTaskAssertion(green with {Id=red.Id});
        Check(Shows("测试仍未通过") && !Shows("任务已完成"),"wrong run, request, source, target, chronology and duplicate ID cannot pass the test");
        home.PublishTaskAssertion(green with {Id=assertion.Id});
        Check(!Shows("任务已完成"),"a superseded failure ID cannot be redelivered as a success");
        await Click("添加项目");
        var draft=Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly);
        draft.Text="pending";
        draft.CaretIndex=4;
        var receipts=new List<ProjectBaseline>();
        home.TaskAccepted+=(owner,receipt)=>{if(owner==project)receipts.Add(receipt);};
        home.PublishTaskAssertion(green with {Id=Guid.NewGuid()});
        Check(Find<TextBox>(home).Any(t=>t.IsVisible && t.Text=="pending" && t.CaretIndex==4),
            "automatic acceptance preserves an unrelated project edit and caret");
        await Click("取消");
        Check(Shows("任务已完成") && Shows("自动验收") && Shows("测试由失败转通过"),"verified test transition establishes automatic acceptance");
        var auto=File.ReadAllBytes(index);
        home.PublishTaskAssertion(green with {Id=Guid.NewGuid()});
        home.Close();
        home=openHome();
        Check(receipts.Count==1 && receipts.Single()==home.Projects.Baseline(project) && receipts[0].Attempt==launched.Attempt &&
            receipts[0].Acceptance==SessionSource.Native && receipts[0].RequestId==message,"downstream consumers receive exactly the durable automatic receipt");
        Check(Shows("自动验收") && !Shows("人工验收") && auto.SequenceEqual(File.ReadAllBytes(index)),"automatic source survives restart without repeat writes");
    }
}
