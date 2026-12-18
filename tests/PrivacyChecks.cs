using Mobius;
using System.Net.Http;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    sealed class Receiver:HttpMessageHandler
    {
        internal List<HttpRequestMessage> Requests {get;}=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        }
    }
    static async Task PrivacyFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string label)=>Find<Button>(home).FirstOrDefault(b=>b.Content as string==label && b.IsVisible && b.IsEnabled);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<150;i++)
            {
                home.UpdateLayout();
                if(done())return;
                await Task.Delay(20);
            }
            throw new Exception(reason);
        }
        async Task Click(string label)
        {
            await Wait(()=>Action(label)!=null,"missing action: "+label);
            Action(label)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        var root=Directory.CreateDirectory(Path.Combine(folder,"私有项目 sk-fixture-secret")).FullName;
        home.data.Items=[new("MCP","context7","codex"),new("技能","other-client","claude")];
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Click("数据权限");
        Check(Shows(root) && Shows("chatgpt.com") && Shows("context7") && !Shows("other-client") && Shows("30 天") &&
            new[]{"主动测试","外部发送","安装依赖","启动新工具"}.All(name=>Action("允许"+name)!=null),
            "new project discloses client assignments, site and local retention with every optional access off");
        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        var before=File.ReadAllBytes(index);
        async Task Grant(string name)
        {
            await Click("允许"+name);
            await Click("确认允许");
            await Wait(()=>Action("撤回"+name)!=null,"grant not saved");
        }
        foreach(var name in new[]{"主动测试","外部发送","安装依赖","启动新工具"})
        {
            await Click("允许"+name);
            await Click("取消");
            Check(Action("允许"+name)!=null && before.SequenceEqual(File.ReadAllBytes(index)),"cancel keeps "+name+" off");
        }
        await Grant("主动测试");
        await Grant("安装依赖");
        await Click("撤回安装依赖");
        await Wait(()=>Action("允许安装依赖")!=null,"revoke failed");
        home.Close();
        home=openHome();
        await Click("数据权限");
        Check(Action("撤回主动测试")!=null && Action("允许安装依赖")!=null && Action("允许外部发送")!=null,
            "permissions independent across revoke and restart");
        using var receiver=new Receiver();
        home.ProjectProbeReceiver=receiver;
        await Click("测试连接");
        Check(Shows("请先允许") && receiver.Requests.Count==0,"missing external consent blocks probe");
        await Grant("外部发送");
        await Click("测试连接");
        Check(Shows("https://chatgpt.com/") && Shows("HEAD") && Shows("额度"),"probe discloses recipient, method and fees");
        await Click("取消");
        Check(receiver.Requests.Count==0,"cancelled probe sends nothing");
        var project=home.CurrentProject!;
        await Click("测试连接");
        home.Projects.SetPermission(project,ProjectPermission.ExternalSend,false);
        await Click("确认发送");
        Check(Shows("请先允许") && receiver.Requests.Count==0,"revocation invalidates pending preview");
        await Grant("外部发送");
        await Click("测试连接");
        var send=Action("确认发送")!;
        send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>Shows("HTTP 200"),"missing probe outcome");
        Check(receiver.Requests is [{Method.Method:"HEAD",RequestUri.AbsoluteUri:"https://chatgpt.com/",Content:null} request] &&
            !request.Headers.Any(),"confirmed probe sends one empty HEAD to previewed site without private headers (simulated)");
        await Click("撤回主动测试");
        await Click("测试连接");
        Check(Shows("请先允许") && receiver.Requests.Count==1,"missing test consent blocks probe even with external grant");
        await Click("预览诊断");
        var preview=Find<TextBlock>(home).Single(t=>t.IsVisible && t.Text.StartsWith("Mobius · 项目诊断")).Text;
        Check(preview=="Mobius · 项目诊断\n公开首页响应 1 次\n最近 HTTP 状态 200","full preview uses only fixed fields and numeric aggregates");
        await Click("取消");
        Check(Directory.GetFiles(folder,"*.txt").Length==0,"cancel export writes nothing");
        await Click("预览诊断");
        await Click("保存摘要");
        await Wait(()=>Shows("已保存"),"missing export confirmation");
        Check(File.ReadAllText(Directory.GetFiles(folder,"*.txt").Single())==preview,"diagnostic file matches preview exactly");
        await Click("缩短为 7 天");
        await Click("确认缩短");
        await Click("清除诊断");
        await Click("确认清除");
        home.Close();
        home=openHome();
        await Click("数据权限");
        Check(Shows("保留 7 天") && Shows("0 次响应") && Action("撤回外部发送")!=null,"shorter retention and cleared diagnostics persist independently");
        var source=Path.Combine(root,"source.md");
        File.WriteAllText(source,"private@example.invalid sk-fixture-secret");
        await Click("返回项目");
        await Click("隐藏项目");
        await Click("数据权限");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=820;
            home.SetTheme(dark);
            home.UpdateLayout();
            Check(!Shows(root) && Shows("目录已隐藏"),"anonymous permission view");
            Snapshot((FrameworkElement)home.Content,$"privacy-{width}-{(dark?"dark":"light")}");
        }
        await Click("返回项目");
        await Click("显示项目");
        await Click("数据权限");
        home.Projects.SavePrivate(project,"statistics",new[]{"simulated-private-value"});
        Check(home.Projects.LoadPrivate<string[]>(project,"statistics")?.Single()=="simulated-private-value" &&
            !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(index)).Contains("simulated-private-value"),
            "project statistics use encrypted storage");
        before=File.ReadAllBytes(index);
        await Click("删除项目");
        await Click("取消");
        Check(before.SequenceEqual(File.ReadAllBytes(index)),"cancel delete preserves encrypted index");
        await Click("删除项目");
        await Click("确认删除");
        home.Close();
        home=openHome();
        Check(Action("添加项目")!=null && !Shows(root) && File.ReadAllText(source)=="private@example.invalid sk-fixture-secret",
            "project removed on reopen, source preserved");
        var deleted=File.ReadAllBytes(index);
        try
        {
            home.Projects.SavePrivate(project,"statistics",new[]{"late"});
            throw new Exception("late write accepted");
        }
        catch(InvalidDataException) { }
        Check(deleted.SequenceEqual(File.ReadAllBytes(index)) && !Desk.Load<System.Text.Json.JsonElement>(index).ToString().Contains("simulated-private-value"),
            "deleted statistics purged and late event rejected");
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Click("数据权限");
        Check(home.CurrentProject!.Id!=project.Id && home.Projects.LoadPrivate<string[]>(home.CurrentProject,"statistics")==null &&
            Action("允许外部发送")!=null && Shows("30 天"),"rebinding the same folder starts a clean project");
        var rebound=home.CurrentProject!;
        home.Projects.SavePrivate(rebound,"statistics",new[]{"retained"});
        home.Projects.UpdateDiagnostics(rebound,log=> {
            log.Responses.Add(new(DateTimeOffset.UtcNow.AddDays(-31),200));
            log.Responses.Add(new(DateTimeOffset.UtcNow.AddDays(-10),403));
        });
        home.Render();
        Check(Shows("1 次响应"),"expired diagnostics removed on access");
        var launchPath=Path.Combine(Path.GetDirectoryName(index)!,"launch-"+rebound.Id.ToString("N")+".dat");
        var prior=new LaunchCheck(rebound.Id,Guid.NewGuid(),1,DateTimeOffset.UtcNow.AddDays(-10),null,null,LaunchState.Checking);
        home.Projects.SaveCheck(prior);
        await Click("缩短为 7 天");
        using(var held=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))await Click("确认缩短");
        Check(Shows("操作未完成") && Shows("保留 30 天") && Desk.Load<LaunchCheck>(launchPath)==prior,
            "failed retention change preserves the current launch journal");
        await Click("缩短为 7 天");
        await Click("确认缩短");
        Check(Shows("0 次响应") && !File.Exists(launchPath),"shorter retention immediately purges expired responses and launch journal");
        await Click("删除项目");
        var alternate=Directory.CreateDirectory(Path.Combine(folder,"另一个项目")).FullName;
        home.Projects.Bind(ProjectDirectory.Inspect(alternate));
        await Click("确认删除");
        Check(home.Projects.Recent.Contains(rebound),"active project changed before confirmation, stale delete rejected");
        await Click("数据权限");
        Check(Action("确认删除")==null && Action("允许安装依赖")!=null,"changing selected project discards previous pending action");
        home.Projects.SaveCheck(prior);
        home.Close();
        home=openHome();
        Check(home.CurrentProject!=rebound && !File.Exists(launchPath),"startup expires launch journals for unselected projects");
        await Click("数据权限");
        await Grant("外部发送");
        await Click("删除项目");
        await Click("确认删除");
        Check(home.CurrentProject==rebound && home.Projects.LoadPrivate<string[]>(rebound,"statistics")?.Single()=="retained" &&
            !home.Projects.Allows(rebound,ProjectPermission.ExternalSend),"deleting one project preserves another project's data and permissions");
        await Click("数据权限");
        await Click("允许安装依赖");
        var stale=Action("确认允许")!;
        await Click("取消");
        stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!home.Projects.Allows(rebound,ProjectPermission.Install),"delayed confirmation after cancellation cannot authorize an install");
        await Click("允许启动新工具");
        using(var held=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await Click("确认允许");
            Check(Shows("无法核实变更") && !home.Projects.Allows(rebound,ProjectPermission.StartTool),"write failure keeps prior grant state");
        }
        await Grant("启动新工具");
        Check(home.Projects.Allows(rebound,ProjectPermission.StartTool),"retry after storage recovery succeeds");

        var opened=prior with {At=DateTimeOffset.UtcNow,State=LaunchState.Opened,Instance=Guid.NewGuid()};
        home.Projects.SaveCheck(opened);
        await Click("清除诊断");
        using(var held=File.Open(launchPath,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await Click("确认清除");
            home.Close();
            home=openHome();
            Check(Shows("启动记录清理待完成") && Action("重试清理启动记录")!=null && !Shows("上次请求中断") &&
                Action("安全续接")==null && File.Exists(launchPath),"locked launch journal stays retired after clearing and restart");
        }
        await Click("重试清理启动记录");
        await Wait(()=>!File.Exists(launchPath) && Action("重试清理启动记录")==null,"journal cleanup retry did not persist");
        Check(home.Projects.RecoveryRequest(rebound)==null,"cleanup retry cannot revive a cleared launch");

        await Click("数据权限");
        await Click("延长为 30 天");
        await Click("确认延长");
        home.Projects.SaveCheck(opened with {At=prior.At});
        home.Projects.SaveCheck(prior with {Run=Guid.NewGuid(),At=DateTimeOffset.UtcNow,State=LaunchState.AccountTimeout});
        await Click("缩短为 7 天");
        using(var held=File.Open(launchPath,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await Click("确认缩短");
            home.Close();
            home=openHome();
            Check(Shows("授权超时") && !Shows("上次请求中断") && Action("重试清理启动记录")!=null,
                "pending retention cleanup hides expired attempt and preserves recent check");
        }
        using(var held=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await Click("重试清理启动记录");
            await Wait(()=>Shows("已清理 0 份启动记录") && Action("重试清理启动记录")!=null,"locked cleanup index lost retry");
        }
        await Click("重试清理启动记录");
        await Wait(()=>!Shows("启动记录清理待完成"),"could not trim expired attempt");
        Check(Desk.Load<LaunchCheck>(launchPath) is {PreviousOpened:null,State:LaunchState.AccountTimeout},
            "retention retry trims only the expired attempt");
        await Click("数据权限");
        await Click("删除项目");
        using(var held=File.Open(launchPath,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await Click("确认删除");
            home.Close();
            home=openHome();
            Check(Action("添加项目")!=null && Action("重试清理启动记录")!=null && File.Exists(launchPath),
                "deleted project still offers cleanup for its locked launch journal");
        }
        await Click("重试清理启动记录");
        await Wait(()=>Action("重试清理启动记录")==null && !File.Exists(launchPath),"deleted project left a launch journal");
    }
}
