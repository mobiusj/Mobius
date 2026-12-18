using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static async Task RepairFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string name)=>Find<Button>(home).FirstOrDefault(b=>b.IsVisible && b.IsEnabled && b.Content as string==name);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> ready,string reason)
        {
            for(int i=0;i<200;i++)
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
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),Path.Combine(bin,"codex.exe"));
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_PARALLEL_FIXTURE",folder);
        var root=Directory.CreateDirectory(Path.Combine(folder,"private-checkout")).FullName;
        var commands=Path.Combine(folder,"commands");
        home.LaunchLoginPage=_=>{};
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Wait(()=>Shows(root),"project not saved");
        await Click("项目账号");
        await Click("核对登录");
        await Wait(()=>Action("确认绑定")!=null,"missing identity");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text="模拟账号";
        await Click("确认绑定");
        await Wait(()=>Shows("期望账号 · 模拟账号"),"account not bound");
        var project=home.CurrentProject!;
        int LaunchCount()
        {
            try{return File.ReadAllLines(commands).Length;}
            catch(IOException){return 0;}
        }
        async Task Launch(int count)
        {
            await Click("继续项目");
            await Wait(()=>Shows("首条请求待验证") && LaunchCount()==count,"launch failed");
        }
        void Reply(int status,string service="OpenAI")
        {
            var attempt=home.CurrentRequest(project)!.Attempt;
            var start=new SessionEvent(Guid.NewGuid(),attempt,Guid.NewGuid(),SessionSource.Gateway,SessionStage.Started,DateTimeOffset.UtcNow);
            home.PublishSessionEvent(start);
            var end=start.At.AddMilliseconds(120);
            home.PublishSessionEvent(new(Guid.NewGuid(),attempt,start.RequestId,SessionSource.Gateway,SessionStage.Returned,end,
                new(start.At,end,status,status==200,0,0,1,service,"private-model",false,Spans:[new("try",1,119,service,status)])));
            home.UpdateLayout();
        }
        try
        {
            await Launch(1);
            Reply(200);
            await Click("验收任务");
            await Click("确认完成");
            var success=home.Projects.Baseline(project)!;
            await Click("停止项目");
            await Click("确认停止");
            await Wait(()=>Shows("已停止"),"first session did not stop");
            await Click("任务要求");
            await Click("测试由失败转通过");
            await Click("保存要求");
            await Launch(2);
            Reply(504);
            await Click("请求时间线");
            await Click("对比上次成功环境");
            Check(Shows("上次成功") && Shows("任务验收目标已变更") && Shows("供应商超时") && Shows("OpenAI") && Shows("工具") &&
                Action("复测供应商响应") is {Focusable:true},"bound timeout shows the baseline delta and one safe repair step");
            var test=Action("复测供应商响应")!;
            Fire(test);
            Fire(test);
            home.UpdateLayout();
            Check(Shows("等待") && (Shows("等待响应") || Shows("无法验证")) && home.CurrentRequest(project)?.Attempt.Number==2 && File.ReadAllLines(commands).Length==2,
                "retest follows one new attempt without replay");
            Reply(504);
            Check(Shows("仍失败") && Action("复测供应商响应")!=null && home.Projects.Baseline(project)==success,
                "failed recheck stays on the original issue with the same accepted baseline");
            await Click("复测供应商响应");
            Reply(200,"Anthropic");
            Check(Shows("无法验证") && !Shows("已修复"),"another service cannot prove the original response recovered");
            async Task Restart(int count)
            {
                await Click("返回时间线");
                await Click("返回项目");
                await Click("停止项目");
                await Click("确认停止");
                await Wait(()=>Shows("已停止"),"session did not stop");
                await Launch(count);
            }
            await Restart(3);
            Reply(504,"unknown@example.invalid");
            await Click("请求时间线");
            await Click("对比上次成功环境");
            Check(Shows("排查顺序") && Action("复测供应商响应")==null && !Shows("供应商超时"),
                "unknown upstream gives a checklist without speculative remediation");
            await Restart(4);
            Reply(504);
            await Click("请求时间线");
            await Click("对比上次成功环境");
            await Click("复测供应商响应");
            Reply(200);
            Check(Shows("已修复") && home.Projects.Baseline(project)==success,"the same service recovers without accepting the task");
            foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
            {
                home.Width=width;
                home.Height=780;
                home.SetTheme(dark);
                home.UpdateLayout();
                Snapshot((FrameworkElement)home.Content,$"repair-{width}-{(dark?"dark":"light")}");
            }
            var file=Path.Combine(folder,"summary.txt");
            await Click("预览诊断");
            await Click("取消");
            Check(!File.Exists(file) && Shows("已修复"),"cancel diagnostic keeps repair results without creating a file");
            await Click("预览诊断");
            string Text()=>Find<TextBlock>(home).Single(t=>t.IsVisible && t.Text.StartsWith("Mobius · 故障诊断")).Text;
            Check(Text().Contains("OpenAI") && Text().Contains("504") && Text().Contains("已修复"),"preview includes original status and result");
            var beforeRemoval=Action("保存摘要")!;
            await Click("移除供应商");
            Fire(beforeRemoval);
            Check(!File.Exists(file),"outdated preview cannot write removed fields");
            var safe=Text();
            Check(!new[]{"OpenAI","private-checkout","@","private-model","模拟账号",folder,project.Id.ToString()}.Any(safe.Contains),
                "field removal and allowlist exclude provider, identity, model and paths");
            var save=Action("保存摘要")!;
            Fire(save);
            Fire(save);
            await Wait(()=>Shows("已保存脱敏摘要"),"save failed");
            Check(File.ReadAllText(file)==safe,"saved diagnostic matches the whole preview");
            await Click("预览诊断");
            await Click("保存摘要");
            Check(Shows("文件已存在") && File.ReadAllText(file)==safe,"new export does not replace existing diagnostic");
            await Restart(5);
            Reply(401);
            await Click("请求时间线");
            await Click("对比上次成功环境");
            Check(Shows("访问被拒绝") && Shows("核对") && !Shows("授权失效") && Action("官方授权并复测")==null,
                "HTTP denial explains the evidence boundary before changing the login");
            await Click("返回时间线");
            await Click("返回项目");
            await Click("停止项目");
            await Click("确认停止");
            await Wait(()=>Shows("已停止"),"session did not stop");
            string expired=Path.Combine(folder,"signed-out");
            File.WriteAllText(expired,"expired");
            await Click("继续项目");
            await Wait(()=>Shows("当前未登录"),"expected authorization failure");
            await Click("对比上次成功环境");
            Check(Shows("授权失效") && Shows("共享登录") && Action("复测供应商响应")==null,"lost authorization shows only the account repair scope");
            await Click("复测登录");
            await Wait(()=>Shows("仍失败"),"signed out recheck should fail");
            home.LaunchLoginPage=_=>File.Delete(expired);
            await Click("官方授权并复测");
            await Wait(()=>Shows("已修复"),"authorization did not recheck original binding");
            Check(LaunchCount()==5 && home.Projects.Baseline(project)==success && File.ReadAllLines(Path.Combine(folder,"events")).Count(x=>x=="account/login/start")==1,
                "official repair only rechecks expected account without launching the client or accepting the task");
            await Click("返回项目");
            var library=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName,"library.json");
            File.WriteAllText(library,"""{"mcp":[{"name":"context7","command":"npx","args":["-y","@upstash/context7-mcp"],"agents":["codex"]}]}""");
            File.Copy(Path.Combine(bin,"codex.exe"),Path.Combine(bin,"node.exe"));
            await Click("任务要求");
            await Click("必需");
            await Click("保存要求");
            await Click("继续项目");
            await Wait(()=>Shows("缺少命令"),"missing dependency did not block launch");
            await Click("对比上次成功环境");
            Check(Shows("npx") && Shows("Context7 变为必需") && Action("官方授权并复测")==null,"tool requirement delta and original missing command");
            var events=File.ReadAllLines(Path.Combine(folder,"events"));
            await Click("复测依赖");
            await Wait(()=>Shows("仍失败"),"missing command passed");
            File.WriteAllText(Path.Combine(bin,"npx.cmd"),"fixture");
            await Click("复测依赖");
            await Wait(()=>Shows("已修复"),"restored command did not pass");
            Check(Shows("调用待验证") && File.ReadAllLines(Path.Combine(folder,"events")).SequenceEqual(events) && LaunchCount()==5 &&
                home.Projects.Baseline(project)==success,"dependency recheck reads only the original item and preserves accepted baseline");
        }
        finally {File.WriteAllText(Path.Combine(folder,"end"),"done");}
    }
}
