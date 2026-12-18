using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static async Task RankFlow(string folder,Shell home,Func<Shell> openHome)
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
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",report);
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll","MobiusChecks.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name.EndsWith(".exe")?"codex.exe":name));
        static string[] ReadLog(string path)
        {
            try {return File.ReadAllLines(path);}
            catch(IOException){return [];}
        }
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Click("继续项目");
        await Wait(()=>Shows("首条请求待验证") && ReadLog(report).Length==1,"missing initial launch");
        var project=home.CurrentProject!;
        void Respond(string model,int status=200)
        {
            var attempt=home.CurrentRequest(project)!.Attempt;
            var request=Guid.NewGuid();
            var start=DateTimeOffset.UtcNow;
            var end=start.AddMilliseconds(250);
            var reply=new GatewayObservation.Reply(start,end,status,status==200,50,0,1,"OpenAI",model,false);
            home.PublishSessionEvent(new(Guid.NewGuid(),attempt,request,SessionSource.Native,SessionStage.Started,start));
            var result=new SessionEvent(Guid.NewGuid(),attempt,request,SessionSource.Native,SessionStage.Returned,end,reply);
            home.PublishSessionEvent(result);
            home.PublishSessionEvent(result);
        }
        Respond("gpt-5");
        Check(Action("个人模型榜") is {Focusable:true},"Home exposes keyboard-accessible model ranking");
        await Click("个人模型榜");
        Check(Shows("暂无") && Action("分类评分")==null,"an unaccepted response cannot count as a successful task");
        await Click("返回项目");
        await Click("验收任务");
        await Click("确认完成");
        await Click("个人模型榜");
        Check(Shows("gpt-5") && Shows("待分类") && Shows("人工验收"),"accepted task awaits explicit type");
        await Click("分类评分");
        ComboBox Picker(string name)=>Find<ComboBox>(home).Single(b=>b.ToolTip as string==name);
        Picker("任务类型").SelectedItem="编程";
        Picker("个人评分").SelectedItem="4 分";
        await Click("保存评价");
        home.Close();
        home=openHome();
        await Click("个人模型榜");
        Check(Shows("近 30 天") && Shows("数据不足 · 1/5") && Shows("4.0 分") && Shows("成本未知") &&
            !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(index)).Contains("gpt-5"),"encrypted rating reopens below five-task threshold with unknown cost");
        await Click("返回项目");
        async Task Launch()
        {
            var previous=home.CurrentRequest(project)?.Attempt;
            await Wait(()=> {
                if(Action("继续项目") is {} launch && home.CurrentRequest(project)?.Attempt==previous)Fire(launch);
                return Shows("首条请求待验证") && home.CurrentRequest(project)?.Attempt!=previous;
            },"new task launch unavailable");
        }
        await Launch();
        Respond("gpt-5",503);
        await Task.Delay(260);
        await Click("个人模型榜");
        Check(Shows("请求失败") && Action("分类评分")!=null,"attributable failed task is available to classify");
        await Click("分类评分");
        await Click("保存评价");
        Check(Shows("成功率 50%") && Shows("数据不足 · 2/5"),"failure contributes to task denominator once");
        await Click("返回项目");
        await Click("重新核对下一次请求");
        Respond("gpt-5");
        await Click("验收任务");
        await Click("确认完成");
        await Click("个人模型榜");
        Check(Shows("成功率 100%") && Shows("人工 2") && Shows("自动 0") && Shows("数据不足 · 2/5") &&
            Shows("尝试 2") && Shows("响应 250 ms"),"retry replaces failure and retains type without duplicating task");
        var original=File.ReadAllBytes(index);
        await Click("编辑评价");
        TextBox Cost()=>Find<TextBox>(home).Single(t=>t.ToolTip as string=="任务总成本（USD）");
        Check(Find<TextBox>(home).Any(t=>t.ToolTip as string=="任务总成本（USD）"),"optional billing input available");
        Picker("个人评分").SelectedItem="2 分";
        Cost().Text="-1";
        await Click("保存评价");
        Check(Shows("请输入") && original.SequenceEqual(File.ReadAllBytes(index)),"reject malformed cost without writes");
        await Click("取消");
        Check(original.SequenceEqual(File.ReadAllBytes(index)),"cancel preserves project file");
        await Click("编辑评价");
        Picker("个人评分").SelectedItem="2 分";
        Cost().Text="1.25";
        using(var locked=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))await Click("保存评价");
        Check(Shows("保存失败") && original.SequenceEqual(File.ReadAllBytes(index)) && Cost().Text=="1.25",
            "failed write keeps draft available for retry");
        var save=Action("保存评价")!;
        Fire(save);
        home.UpdateLayout();
        var saved=File.ReadAllBytes(index);
        Fire(save);
        Check(saved.SequenceEqual(File.ReadAllBytes(index)) && Shows("3.0 分") && Shows("USD 1.25") && Shows("成本 1/2"),
            "one known bill, two ratings and idempotent submit");
        await Click("编辑评价");
        Picker("个人评分").SelectedItem="5 分";
        await Click("保存评价");
        Check(Shows("4.5 分") && Shows("USD 1.25"),"correcting a rating recalculates quality");
        await Click("编辑评价");
        await Click("删除评分");
        await Click("确认删除评分");
        Check(Shows("4.0 分") && Shows("评分 1/2") && Shows("USD 1.25"),"rating removal recalculates without discarding task cost or outcome");
        await Click("编辑评价");
        await Click("删除记录");
        await Click("确认删除记录");
        home.Close();
        home=openHome();
        await Click("个人模型榜");
        Check(Shows("成本未知") && Shows("数据不足 · 1/5") && Shows("4.0 分"),"removing task persists after restart");
        Check(Action("质量")!=null && Action("速度")!=null && Action("成本")!=null,"separate ranking controls");
        await Click("返回项目");
        await Click("任务要求");
        await Click("测试由失败转通过");
        await Click("保存要求");
        async Task Sample(string model,string kind,int stars,string cost,int wait)
        {
            await Launch();
            Respond(model);
            var request=home.CurrentRequest(project)!;
            var target=Guid.NewGuid();
            await Task.Delay(wait);
            home.PublishTaskAssertion(new(Guid.NewGuid(),request.Attempt,request.RequestId!.Value,SessionSource.Native,target,request.Start!.At,false));
            home.PublishTaskAssertion(new(Guid.NewGuid(),request.Attempt,request.RequestId.Value,SessionSource.Native,target,DateTimeOffset.UtcNow,true));
            await Click("个人模型榜");
            await Click("分类评分");
            Picker("任务类型").SelectedItem=kind;
            Picker("个人评分").SelectedIndex=stars;
            Cost().Text=cost;
            await Click("保存评价");
            await Click("返回项目");
        }
        await Sample("gpt-5","写作",1,"100",280);
        for(int i=0;i<4;i++)await Sample("gpt-5","编程",4,"1.25",280);
        for(int i=0;i<5;i++)await Sample("gpt-4","编程",3,"0.25",1400);
        await Click("个人模型榜");
        Check(Shows("第 1 名 · gpt-5") && Shows("第 2 名 · gpt-4") && Shows("人工 1 · 自动 4") && Shows("评分 5/5") &&
            Shows("成本 4/5") && Shows("USD 1.25") && !Shows("100.00"),"quality ranks five programming tasks per model and splits acceptance sources");
        await Click("编辑评价");
        Cost().Text="987.654";
        await Click("删除记录");
        var staleDelete=Action("确认删除记录")!;
        home.HideProjects=true;
        Fire(staleDelete);
        bool Hidden()=>PrivateSurface(home,"gpt-5","gpt-4","USD","987.654","项目 "+project.Id.ToString("N")[..4]) &&
            Action("编辑评价")==null && Action("确认删除记录")==null;
        Check(Hidden(),"privacy invalidates rating input and deletion confirmation");
        await Click("返回项目");
        await Click("个人模型榜");
        home.SetTheme(true);
        home.Render();
        Check(Hidden(),"private ranking hides models, project identifiers and costs on reentry");
        home.HideProjects=false;
        Check(PrivateSurface(home,"987.654") && Shows("评分 5/5") && Shows("USD 1.25"),"leaving privacy restores saved ratings only");
        await Click("成本");
        Check(Shows("第 1 名 · gpt-4") && Shows("第 2 名 · gpt-5"),"cost ranks by known expense only");
        await Click("速度");
        Check(Shows("第 1 名 · gpt-5") && Shows("第 2 名 · gpt-4") && Shows("总耗时"),"speed compares observed total task time");
        await Click("写作");
        Check(Shows("数据不足 · 1/5") && Shows("USD 100.00") && !Shows("gpt-4") && !Shows("第 1 名"),"writing samples isolated and withheld below threshold");
        await Click("编程");
        await Click("质量");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=830;
            home.SetTheme(dark);
            await Task.Delay(100);
            home.UpdateLayout();
            Check(Shows("第 1 名 · gpt-5") && Action("返回项目") is {Focusable:true} && !Shows(root),"responsive keyboard and privacy view");
            Snapshot((FrameworkElement)home.Content,$"rank-{width}-{(dark?"dark":"light")}");
        }
        await Click("编辑评价");
        Cost().Text="5.25";
        await Click("保存评价");
        await Click("成本");
        Check(Shows("第 1 名 · gpt-4") && Shows("第 2 名 · gpt-5"),"equal costs default to latest success");
        await Click("固定 gpt-5");
        home.Close();
        home=openHome();
        await Click("个人模型榜");
        await Click("成本");
        Check(Shows("第 1 名 · gpt-5") && Shows("第 2 名 · gpt-4"),"saved project pin breaks cost tie ahead of latest success");
        await Click("取消固定");
        Check(Shows("第 1 名 · gpt-4"),"unpin restores latest success");
        await Click("固定 gpt-4");
        await Click("质量");
        Check(Shows("第 1 名 · gpt-5"),"pin never overrides the selected metric");
        await Click("编辑评价");
        await Click("删除记录");
        await Click("确认删除记录");
        Check(Shows("数据不足 · 4/5") && !Shows("第 2 名"),"deleting a fifth sample immediately withdraws its rank");
        await Click("返回项目");
        await Launch();
        Respond("gpt-3",503);
        await Task.Delay(260);
        await Click("个人模型榜");
        await Click("分类评分");
        await Click("删除记录");
        await Click("确认删除记录");
        await Click("返回项目");
        var failed=home.CurrentRequest(project)!;
        home.PublishSessionEvent(new(Guid.NewGuid(),failed.Attempt,failed.RequestId!.Value,SessionSource.Native,
            SessionStage.Tool,DateTimeOffset.UtcNow,ToolStarted:failed.Start!.At));
        await Click("个人模型榜");
        Check(!Shows("gpt-3"),"late tool event cannot recreate a deleted failed task");
        await Click("返回项目");
        var lateTool=new SessionEvent(Guid.NewGuid(),failed.Attempt,failed.RequestId.Value,SessionSource.Native,
            SessionStage.Tool,failed.Start.At.AddMilliseconds(850),ToolStarted:failed.Start.At.AddMilliseconds(350),ToolFailed:true);
        using(var locked=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))home.PublishSessionEvent(lateTool);
        await Wait(()=>Action("重试保存")!=null,"late diagnostic write must offer retry when locked");
        var retry=Action("重试保存")!;
        Fire(retry);
        home.UpdateLayout();
        Check(!Shows("请求摘要保存失败"),"late diagnostic retry clears the save error");
        var retried=File.ReadAllBytes(index);
        Fire(retry);
        Check(retried.SequenceEqual(File.ReadAllBytes(index)),"replaying a completed diagnostic retry does not rewrite the index");
        home.Close();
        home=openHome();
        await Click("请求时间线");
        Check(Shows("工具失败 · 500 ms"),"late tool diagnostic persists after retry and reopen");
        await Click("返回项目");
        await Click("个人模型榜");
        Check(!Shows("gpt-3"),"retrying a locked late diagnostic preserves deletion of the failed task");
        await Click("返回项目");
        await Launch();
        Respond("gpt-3",503);
        await Task.Delay(260);
        await Click("重新核对下一次请求");
        Respond("unverified@example.invalid");
        await Click("验收任务");
        await Click("确认完成");
        await Click("个人模型榜");
        Check(!Shows("gpt-3") && !Shows("@example.invalid") && Action("分类评分")==null,
            "unknown final model retires prior failure without attributing success to another model");
        await Click("返回项目");
        await Launch();
        using(var locked=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))Respond("gpt-3",503);
        await Task.Delay(260);
        await Click("重试保存");
        await Click("个人模型榜");
        Check(Shows("gpt-3") && Action("分类评分")!=null && !Shows("保存失败"),"retry saving a locked request recovers model evidence");
    }
}
