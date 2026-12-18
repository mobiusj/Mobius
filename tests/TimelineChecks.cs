using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Checks
{
    static async Task TimelineFlow(string folder,Shell home,Func<Shell> reopen)
    {
        InstallCodexFixture(Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName,Path.Combine(folder,"reports"));
        bool Shows(string label)=>ShowsFast(home,label);
        bool Has(string label)=>Find<Button>(home).Any(b=>b.IsVisible && b.IsEnabled && b.Content as string==label);
        void Click(string label)=>PressAction(home,label);
        async Task<ProjectWorkspace> Launch(string key)
        {
            await AddFastProject(home,Path.Combine(folder,key,"天文台"));
            Click("继续项目");
            await Until(home,()=>Shows("客户端已退出") && Has("请求时间线"),"fixture not ready");
            return home.CurrentProject!;
        }
        SessionEvent Begin(ProjectWorkspace project)
        {
            var start=new SessionEvent(Guid.NewGuid(),home.CurrentRequest(project)!.Attempt,Guid.NewGuid(),
                SessionSource.Native,SessionStage.Started,DateTimeOffset.UtcNow);
            home.PublishSessionEvent(start);
            return start;
        }
        void End(SessionEvent start,int status,bool complete=false)
        {
            var end=start.At.AddMilliseconds(1080);
            home.PublishSessionEvent(new(Guid.NewGuid(),start.Attempt,start.RequestId,start.Source,SessionStage.Returned,end,
                new(start.At,end,status,complete,status==200?220:0,0,1,"OpenAI","gpt-5",false)));
            home.UpdateLayout();
        }
        var a=await Launch("A");
        var first=Begin(a);
        var b=await Launch("B");
        var second=Begin(b);
        End(second,429);
        End(first,200);
        Click("重新核对下一次请求");
        Click("切换项目");
        Click("选用");
        await Until(home,()=>home.CurrentProject==a && Has("重新核对下一次请求"),"project not selected");
        Click("重新核对下一次请求");
        End(first,200,true);
        Click("请求时间线");
        Check(Shows("任务时间线") && Has("第 1 次尝试") && Has("第 2 次尝试") && Shows("直连") && Shows("待验证"),
            "unverified retry is separate from prior attempt and late completion");
        Click("第 1 次尝试");
        Check(Shows("响应中断") && Shows("已收到首字") && !Shows("限流") && !Has("安全续接"),
            "prior partial reply is read-only and belongs to selected project");
        Click("返回项目");
        Click("人工核对");
        Click("已收到完整回复");
        Click("请求时间线");
        Check(Shows("人工核对回复") && Shows("任务待验收") && Shows("工具验证") && home.Projects.Baseline(a)==null,
            "manual response does not imply tool or task acceptance");
        Click("返回项目");
        Click("验收任务");
        Click("确认完成");
        Click("切换项目");
        Click("选用");
        await Until(home,()=>home.CurrentProject==b && Has("停止核对"),"second retry missing");
        var cancelled=Begin(b);
        Click("停止核对");
        End(cancelled,200,true);
        Click("请求时间线");
        Check(Shows("已取消") && Shows("未验收") && home.Projects.Baseline(b)==null,"cancelled attempt rejects late reply");
        Click("第 1 次尝试");
        Check(Shows("限流") && !Shows("已收到首字"),"other project only shows its own failure");
        home.Close();
        home=reopen();
        Click("切换项目");
        Click("选用");
        await Until(home,()=>home.CurrentProject==a && Has("请求时间线"),"accepted project missing");
        Click("请求时间线");
        Check(Shows("人工核对回复") && Shows("人工验收") && Shows("成功基线已更新") && Has("第 1 次尝试") &&
            home.Projects.Baseline(a)?.Attempt==home.Projects.RecoveryRequest(a)?.Attempt,"only manual task acceptance persists a matching baseline");
        Click("第 1 次尝试");
        Check(Shows("响应中断") && !Shows("成功基线已更新"),"accepted retry does not promote earlier attempt");
        Click("返回项目");
        Click("任务要求");
        Click("测试由失败转通过");
        Click("保存要求");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".codex")).FullName,"config.toml"),
            "model = 'gpt-lab-sample'\n");
        Click("继续项目");
        await Until(home,()=>Shows("客户端已退出") && Has("停止核对"),"new launch missing");
        End(Begin(a),429);
        Click("重新核对下一次请求");
        var live=Begin(a);
        var finish=live.At.AddMilliseconds(1350);
        home.PublishSessionEvent(new(Guid.NewGuid(),live.Attempt,live.RequestId,live.Source,SessionStage.Returned,finish,
            new(live.At,finish,200,false,430,70,1,"OpenAI","gpt-5",false,Spans:[new("queue",0,70),new("connect",70,315),new("try",70,1350,"OpenAI",200)])));
        home.PublishSessionEvent(new(Guid.NewGuid(),live.Attempt,live.RequestId,SessionSource.Native,SessionStage.Tool,
            live.At.AddMilliseconds(1030),ToolStarted:live.At.AddMilliseconds(565),ToolName:"Context7"));
        Click("请求时间线");
        home.Activate();
        await Task.Yield();
        foreach(int width in new[]{1220,780})foreach(bool dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=820;
            home.SetTheme(dark);
            home.UpdateLayout();
            var root=(FrameworkElement)home.Content;
            var name=$"attempts-{width}-{(dark?"dark":"light")}";
            Snapshot(root,name);
            foreach(double scale in new[]{1.25,1.5})
            {
                var bitmap=new RenderTargetBitmap((int)(root.ActualWidth*scale),(int)(root.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
                bitmap.Render(root);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var output=File.Create($".build/{name}-{scale*100}.png");
                png.Save(output);
            }
        }
        Check(Shows("Context7 成功") && Shows("响应中断") && Shows("未验收") && Has("安全续接") && Has("任务助手"),
            "tool completion is independent of interrupted response with recovery and model advice");
        foreach(var label in new[]{"第 1 次尝试","第 2 次尝试","安全续接","对比上次成功环境","任务助手","返回项目"})
            Check(FastAction(home,label).Focus(),"keyboard reaches "+label);
        foreach(var name in new[]{"首字 · 430 ms","排队 · 70 ms","连接 · 245 ms","尝试 1 · OpenAI","工具 · 465 ms"})
        {
            var phase=Find<FrameworkElement>(home).Single(item=>item.IsVisible && item.ToolTip is string label && label.Contains(name));
            Check(phase.Focus() && System.Windows.Automation.AutomationProperties.GetName(phase)==phase.ToolTip as string,
                "phase focus matches hover for "+name);
        }
        Click("任务助手");
        Check(Has("查看方案"),"model advice opens for this project");
        Click("返回项目");
        Click("请求时间线");
        Click("对比上次成功环境");
        Check(Shows("任务验收目标已变更") && Shows("人工验收"),"baseline delta remains available after retry");
        Click("预览诊断");
        Check(Shows("模型设置已变更") && !Shows("gpt-lab-sample"),"diagnostic contains the change category without custom model names");
        Click("隐私模式");
        Check(!Has("保存摘要") && PrivateSurface(home,folder,"天文台","gpt-5","OpenAI"),"private view cancels preview and hides details");
        Click("退出隐私模式");
        Click("返回时间线");
        Click("隐私模式");
        Check(!Has("安全续接") && !Has("任务助手") && PrivateSurface(home,folder,"天文台","gpt-5","OpenAI"),"private timeline hides destinations and actions");
        Snapshot((FrameworkElement)home.Content,"attempts-private");
        Click("退出隐私模式");
        Click("安全续接");
        Check(Shows("Context7 · 已返回成功") && Shows("不会自动重放") && Has("只保存进度"),"recovery reviews this attempt without replay");
        Click("只保存进度");
        Check(Shows("进度已保存") && home.Projects.Baseline(a)?.Attempt.RunId==first.Attempt.RunId,"saved progress preserves previous baseline");
    }
}
