using Mobius;
using System.Net.Http;
using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    sealed class HandoffReceiver : HttpMessageHandler
    {
        internal readonly List<string> Bodies=[],Urls=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            Urls.Add(request.RequestUri!.AbsoluteUri);
            Bodies.Add(await request.Content!.ReadAsStringAsync(cancel));
            if(request.RequestUri.Host=="api.openai.com")return new(System.Net.HttpStatusCode.OK) {
                Content=new StringContent("""{"status":"completed","output":[{"type":"message","content":[{"type":"output_text","text":"模拟建议"}]}]}""")};
            return new(System.Net.HttpStatusCode.OK) {Content=new StringContent("""{"type":"message","role":"assistant","stop_reason":"end_turn","content":[{"type":"text","text":"模拟建议"}]}""")};
        }
    }

    static async Task ResumeFlow(string folder,Shell home,Func<Shell> openHome)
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
        var path=Directory.CreateDirectory(Path.Combine(folder,"workspace")).FullName;
        var file=Path.Combine(path,"result");
        try
        {
            await Click("添加项目");
            Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=path;
            await Click("保存项目");
            await Wait(()=>Shows(path),"project not saved");
            await Click("项目账号");
            await Click("核对登录");
            await Wait(()=>Action("确认绑定")!=null,"login check failed");
            Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text="模拟账号";
            await Click("确认绑定");
            await Wait(()=>Shows("期望账号 · 模拟账号"),"account not bound");
            await Click("继续项目");
            await Wait(()=>Shows("首条请求待验证") && ReadLaunchLog(Path.Combine(folder,"commands")).Length==1,"launch failed");
            var project=home.CurrentProject!;
            var original=home.CurrentRequest(project)!.Attempt;
            void Interrupt(ProjectAttempt attempt,int code)
            {
                var start=new SessionEvent(Guid.NewGuid(),attempt,Guid.NewGuid(),SessionSource.Native,SessionStage.Started,DateTimeOffset.UtcNow);
                home.PublishSessionEvent(start);
                var end=start.At.AddMilliseconds(200);
                if(code==200)
                {
                    File.AppendAllText(file,"once");
                    var tool=new SessionEvent(Guid.NewGuid(),attempt,start.RequestId,SessionSource.Native,SessionStage.Tool,end,
                        ToolStarted:start.At.AddMilliseconds(30),ToolName:"write_file");
                    home.PublishSessionEvent(tool);
                    home.PublishSessionEvent(tool);
                }
                home.PublishSessionEvent(new(Guid.NewGuid(),attempt,start.RequestId,SessionSource.Native,SessionStage.Returned,end,
                    new(start.At,end,code,false,code==200?10:0,0,1,"OpenAI","gpt-5",false)));
                home.UpdateLayout();
            }
            Interrupt(original,200);
            await Click("安全续接");
            Check(Shows("首字") && Shows("写入文件 · 已返回成功") && Shows("不会自动重放"),"interruption shows progress and side effects");
            await Click("只保存进度");
            await Wait(()=>Shows("已保存"),"progress not confirmed");
            await Click("停止项目");
            await Click("确认停止");
            await Wait(()=>Shows("已停止"),"client did not stop");
            home.Close();
            home=openHome();
            await Click("安全续接");
            Check(Shows("写入文件 · 已返回成功") && home.Projects.Diagnostics(project).LastRequest?.Attempt==original,
                "local recovery survives restart with tool evidence and run identity");
            await Click("重试并继续项目");
            await Wait(()=>Shows("首条请求待验证"),"launch after interruption");
            await Wait(()=>ReadLaunchLog(Path.Combine(folder,"commands")).Length==2,"script did not start");
            var retry=home.CurrentRequest(project)!.Attempt;
            Check(retry.RunId==original.RunId && retry.Number==2 && retry.InstanceId!=original.InstanceId && File.ReadAllText(file)=="once" &&
                ReadLaunchLog(Path.Combine(folder,"commands")).SequenceEqual(new[]{"new","new"}),"reopen creates second attempt without replay");
            Interrupt(retry,429);
            await Click("安全续接");
            Check(Shows("额度不足") && Shows("写入文件 · 已返回成功") && Shows("工具状态未知"),"quota interruption keeps earlier side effects");
            await Click("等待重置");
            Check(Shows("等待重置") && home.CurrentRequest(project)?.Attempt==retry,"wait leaves attempt paused");
            await Click("停止项目");
            await Click("确认停止");
            await Wait(()=>Shows("已停止"),"retry client did not stop");
            home.LaunchLoginPage=_=>{};
            await Click("安全续接");
            await Click("重新授权");
            await Click("官方授权");
            await Wait(()=>home.CurrentRequest(project)?.Attempt.Number==3 && Shows("首条请求待验证"),"authorization did not restore interrupted task");
            var third=home.CurrentRequest(project)!.Attempt;
            Check(third.RunId==original.RunId && File.ReadAllText(file)=="once" && File.ReadAllLines(Path.Combine(folder,"events")).Count(s=>s=="account/login/start")==1,
                "successful official reauthorization resumes once with same task");
            Interrupt(third,503);
            await Click("安全续接");
            await Click("手动交接");
            Check(Shows("仅在本机") && Find<TextBox>(home).Any(box=>box.IsVisible && box.IsReadOnly && box.Text.Contains("写入文件") && !box.Text.Contains(path)),
                "manual handoff available offline with status only");
            await Click("返回续接");
            Check(Shows("外部发送未允许") && Action("交给 Anthropic")==null,"project permissions required for external handoff");
            await Click("数据权限");
            await Click("允许外部发送");
            await Click("确认允许");
            await Click("返回项目");
            await Click("安全续接");
            await Click("交给 Anthropic");
            foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
            {
                home.Width=width;
                home.Height=780;
                home.SetTheme(dark);
                home.UpdateLayout();
                Snapshot((FrameworkElement)home.Content,$"resume-{width}-{(dark?"dark":"light")}");
            }
            Check(Shows("api.anthropic.com") && Shows("计费") && Shows("凭证") && Find<CheckBox>(home).Count(c=>c.IsVisible && c.IsChecked==false)==3,
                "official destination and charges precede field consent, no preselection");
            await Click("取消交接");
            Check(home.CurrentRequest(project)?.Attempt==third,"cancelled handoff keeps task");
            async Task<Button> Preview(string destination="Anthropic")
            {
                await Click("交给 "+destination);
                var boxes=Find<CheckBox>(home).Where(c=>c.IsVisible).ToArray();
                Check(boxes.All(c=>c.IsChecked==false),"new handoff requires fresh consent");
                boxes.Single(c=>c.Content as string=="摘要").IsChecked=true;
                var inputs=Find<TextBox>(home).Where(t=>t.IsVisible && !t.IsReadOnly).ToArray();
                Check(inputs.Length==3,"handoff takes editable summary, account and credential validity");
                inputs[0].Text="仅核对间距";
                inputs[1].Text="模拟服务";
                inputs[2].Text=DateTime.UtcNow.AddMinutes(6).ToString("yyyy-MM-dd HH:mm");
                Find<PasswordBox>(home).Single(t=>t.IsVisible).Password=(destination=="Anthropic"?"sk-ant-":"sk-proj-")+"fixtureOnly";
                home.Render();
                home.UpdateLayout();
                Check(Find<CheckBox>(home).Count(c=>c.IsVisible && c.IsChecked==true)==1 && Find<TextBox>(home).Any(t=>t.Text=="仅核对间距"),
                    "background render preserves reviewed field choices");
                await Click("预览发送");
                Check(Shows("仅核对间距") && Shows("模拟服务") && !Shows("写入文件"),"preview includes only selected fields");
                return Action("确认计费并发送")!;
            }
            var receiver=new HandoffReceiver();
            home.ProjectProbeReceiver=receiver;
            var cancelled=await Preview();
            await Click("取消交接");
            Fire(cancelled);
            Check(receiver.Bodies.Count==0,"cancel invalidates stale send action");
            var confirm=await Preview();
            Fire(confirm);
            Fire(confirm);
            await Wait(()=>Shows("模拟建议") && Shows("任务待验收"),"missing one-shot result");
            Check(receiver.Bodies.Count==1 && File.ReadAllText(file)=="once" && home.Projects.Baseline(project)==null,
                "repeated confirmation spends once and never replays the task");
            var body=receiver.Bodies.Single();
            var sent=JsonDocument.Parse(body).RootElement;
            Check(sent.EnumerateObject().Count()==3 && sent.GetProperty("messages").GetArrayLength()==1 &&
                sent.GetProperty("messages")[0].GetProperty("content").GetString()=="仅核对间距" &&
                sent.GetProperty("messages")[0].EnumerateObject().Count()==2 && receiver.Urls.Single()=="https://api.anthropic.com/v1/messages",
                "only selected summary plus protocol data reaches selected recipient");
            await Click("返回续接");
            var expired=await Preview();
            home.WalletNow=()=>DateTimeOffset.UtcNow.AddMinutes(8);
            Fire(expired);
            home.UpdateLayout();
            Check(Shows("已过期") && receiver.Bodies.Count==1,"expiry between preview and send blocks all traffic");
            home.WalletNow=()=>DateTimeOffset.UtcNow;
            await Click("返回续接");
            var revoked=await Preview();
            home.Projects.SetPermission(project,ProjectPermission.ExternalSend,false);
            Fire(revoked);
            home.UpdateLayout();
            Check(Shows("未发送") && receiver.Bodies.Count==1,"revocation after preview blocks all traffic");
            home.Projects.SetPermission(project,ProjectPermission.ExternalSend,true);
            await Click("返回续接");
            var another=await Preview("OpenAI");
            Fire(another);
            await Wait(()=>Shows("模拟建议"),"second recipient");
            Check(receiver.Bodies.Count==2 && receiver.Urls.Last()=="https://api.openai.com/v1/responses" &&
                JsonDocument.Parse(receiver.Bodies.Last()).RootElement.GetProperty("input").GetString()=="仅核对间距",
                "second recipient requires new approval");
            await Click("返回续接");
            await Click("重试并核对");
            var fourth=home.CurrentRequest(project)!.Attempt;
            Check(fourth.Number==4 && fourth.RunId==original.RunId && Action("安全续接")==null,
                "pending retry cannot be handed off as interrupted without evidence");
            var delayed=new TaskCompletionSource<GatewayObservation>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int retryPolls=0;
            home.ReadGateway=watch=> {
                var began=DateTimeOffset.UtcNow;
                if(delayed.TrySetResult(watch))release.Task.Wait(TimeSpan.FromSeconds(10));
                else if(Interlocked.Increment(ref retryPolls)==1)began=began.AddMinutes(-1);
                return new(began,began.AddMilliseconds(10),200,true,1,0,1,"OpenAI","gpt-5",false);
            };
            await delayed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Click("报告断线");
            await Click("确认中断");
            await Click("安全续接");
            Check(Shows("人工报告中断") && Shows("工具状态未知") && Shows("写入文件 · 已返回成功"),
                "direct clients can report interruption without claiming a successful tool result");
            await Click("重试并核对");
            release.TrySetResult();
            await Wait(()=>Shows("首条请求成功"),"late result ended retry polling before the current response");
            var completed=home.CurrentRequest(project)!;
            Check(completed.Attempt.Number==5 && completed.Attempt.InstanceId==fourth.InstanceId && completed.Start!.At>=completed.Opened,
                "delayed gateway response cannot steal the retry on the same terminal");
            var history=JsonSerializer.Serialize(home.Projects.Diagnostics(project));
            Check(!history.Contains("fixtureOnly") && !history.Contains("\\u4EC5\\u6838") && File.ReadAllText(file)=="once",
                "handoff content and credentials excluded from request diagnostics");
        }
        finally {File.WriteAllText(Path.Combine(folder,"end"),"done");}
    }
}
