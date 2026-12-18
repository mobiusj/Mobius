using Mobius;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static async Task AdvisorFlow(string folder,Shell home,Func<Shell> openHome)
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
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_SCOPE",folder);
        File.WriteAllText(Path.Combine(folder,"help"),"  -m, --model <MODEL>  Model");
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll","MobiusChecks.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name.EndsWith(".exe")?"codex.exe":name));
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Wait(()=>Action("继续项目")!=null,"project not saved");
        var before=File.ReadAllBytes(index);
        Check(Action("任务助手") is {Focusable:true},"Home exposes keyboard-accessible task advisor");
        await Click("任务助手");
        await Click("查看方案");
        await Wait(()=>Shows("没有可推荐方案"),"cold start should not invent model samples");
        Check(Shows("暂无同类任务") && Shows("手选模型") && !Shows("推荐 · ") && !File.Exists(report),"cold start offers manual choice without fabricating data or launching CLI");
        await Click("返回项目");
        Check(before.SequenceEqual(File.ReadAllBytes(index)),"leaving advisor keeps project index unchanged");
        var project=home.CurrentProject!;
        ComboBox Choice(string name)=>Find<ComboBox>(home).Single(t=>t.ToolTip as string==name);
        TextBox Field(string name)=>Find<TextBox>(home).Single(t=>t.ToolTip as string==name);
        async Task Sample(string model,int stars,string cost)
        {
            var previous=home.CurrentRequest(project)?.Attempt;
            await Wait(()=> {
                if(Action("继续项目") is {} launch && home.CurrentRequest(project)?.Attempt==previous)Fire(launch);
                return Shows("首条请求待验证") && home.CurrentRequest(project)?.Attempt!=previous;
            },"launch did not start");
            var attempt=home.CurrentRequest(project)!.Attempt;
            var request=Guid.NewGuid();
            var start=DateTimeOffset.UtcNow;
            var reply=new GatewayObservation.Reply(start,start,200,true,0,0,1,"OpenAI",model,false);
            home.PublishSessionEvent(new(Guid.NewGuid(),attempt,request,SessionSource.Native,SessionStage.Started,start));
            home.PublishSessionEvent(new(Guid.NewGuid(),attempt,request,SessionSource.Native,SessionStage.Returned,start,reply));
            await Click("验收任务");
            await Click("确认完成");
            await Click("个人模型榜");
            await Click("分类评分");
            Choice("个人评分").SelectedIndex=stars;
            Field("任务总成本（USD）").Text=cost;
            await Click("保存评价");
            await Click("返回项目");
        }
        for(int i=0;i<5;i++)await Sample("gpt-5",5,"1.25");
        for(int i=0;i<5;i++)await Sample("gpt-4",3,"0.25");
        await Click("个人模型榜");
        await Click("固定 gpt-5");
        await Click("编辑评价");
        Field("任务总成本（USD）").Text="5.25";
        await Click("保存评价");
        await Click("返回项目");
        await Click("数据权限");
        await Click("允许外部发送");
        await Click("确认允许");
        await Click("返回项目");
        await Click("任务助手");
        await Click("查看方案");
        await Wait(()=>Shows("推荐 · gpt-5"),"ranked recommendation missing");
        Check(Shows("备用 · gpt-4") && Shows("5.0 分") && Shows("USD 1.25") && Shows("近 30 天") && Shows("总耗时") && Shows("额度待核实"),
            "quality sorts attributable tasks and exposes dates, expense, duration and unknown quota");
        Choice("偏好").SelectedItem="节余";
        await Click("查看方案");
        await Wait(()=>Shows("推荐 · gpt-5") && Shows("并列优先 · gpt-5") && Shows("备用 · gpt-4"),"advisor must use project pin for equal costs");
        await Click("返回项目");
        await Click("个人模型榜");
        await Click("编辑评价");
        Field("任务总成本（USD）").Text="0.25";
        await Click("保存评价");
        await Click("返回项目");
        await Click("任务助手");
        Choice("偏好").SelectedItem="节余";
        await Click("查看方案");
        await Wait(()=>Shows("推荐 · gpt-4"),"cost preference failed");
        Field("预算上限（USD）").Text="0.5";
        await Click("查看方案");
        await Wait(()=>Shows("超出预算"),"over-budget model not excluded");
        Check(Shows("推荐 · gpt-4") && !Shows("备用 · gpt-5"),"budget excludes expensive candidate");
        Field("预算上限（USD）").Text="0";
        await Click("查看方案");
        await Wait(()=>Shows("没有可推荐方案"),"zero budget must reject both");
        Choice("任务类型").SelectedItem="写作";
        await Click("查看方案");
        await Wait(()=>Shows("暂无同类任务"),"writing must not borrow programming samples");
        Check(!Shows("USD 0.25"),"missing same-kind evidence remains unknown");
        await Click("返回项目");
        Environment.SetEnvironmentVariable("MOBIUS_ACCOUNT_FIXTURE",bin);
        await Click("项目账号");
        await Click("核对登录");
        await Wait(()=>Action("确认绑定")!=null,"login not recognized");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text="工作";
        await Click("确认绑定");
        await Wait(()=>Shows("期望账号 · 工作"),"expected account absent");
        var now=DateTimeOffset.Now;
        home.WalletNow=()=>now;
        var ledger=new WalletLedger(1,new());
        var wallet=Path.Combine(folder,"Mobius","Private","wallet.dat");
        object Account(string id,string user,bool enabled)=>new {provider="codex",kind="account",pin="codex/"+id,user=user+"@example.invalid",on=enabled};
        var work=Account("alpha","fixture",true);
        var personal=Account("bravo","fixture-two",true);
        var disabled=Account("alpha","fixture",false);
        void Accounts(params object[] accounts)=>home.data.Subscriptions=Gateway.ParseAccounts(JsonSerializer.SerializeToElement(new {data=accounts}));
        Accounts(work,personal,new {provider="claude",kind="account",pin="claude/b",on=false});
        void Observe(int ago,int amount)
        {
            object Card(string id,int value)=>new {provider="codex",kind="subscription",pin="codex/"+id,readAt=now.AddMinutes(-ago),
                windows=new[]{new {name="5 小时",remaining=value,resetsAt=now.AddHours(4)}}};
            home.data.Quotas=Gateway.ParseQuotas(JsonSerializer.SerializeToElement(new {data=new[]{Card("bravo",0),Card("alpha",amount)}}));
            ledger.Observe(home.data,now.AddMinutes(-ago),[]);
            ledger.Save(wallet);
        }
        Observe(20,80);
        Observe(10,60);
        Observe(0,40);
        await Click("任务助手");
        await Click("查看方案");
        await Wait(()=>Shows("预计不足"),"60 minute task should exceed 20 minute forecast");
        Check(Shows("固定账号 · 工作") && Shows("估计可用 20 分钟") && Shows("没有可推荐方案") && !Shows("@example.invalid"),
            "fixed account uses matching wallet pin and denies overlong task");
        Field("预计时长（分钟）").Text="10";
        await Click("查看方案");
        await Wait(()=>Shows("推荐 · gpt-5"),"short task should fit");
        Check(Shows("40%") && Shows("预计够用") && Shows("Claude · 已禁用") && !Shows("额度已用尽"),"disabled other service and other account cannot supply quota");
        Accounts(personal,disabled);
        await Click("查看方案");
        await Wait(()=>Shows("固定账号已禁用"),"disabled work account not excluded");
        Check(Shows("没有可推荐方案") && !Shows("备用 · "),"no substitution for disabled fixed account");
        Accounts(work,Account("echo","fixture",true));
        await Click("查看方案");
        await Wait(()=>Shows("额度待核实"),"ambiguous match must stay unknown");
        Check(!Shows("估计可用"),"duplicate official identity cannot borrow wallet history");
        Accounts(work,personal);
        home.WalletNow=()=>now.AddMinutes(16);
        await Click("查看方案");
        await Wait(()=>Shows("样本已过期"),"stale sample not labeled");
        Check(!Shows("估计可用"),"stale forecast not used");
        home.WalletNow=()=>now;
        var launches=File.ReadAllLines(report).Length;
        Environment.SetEnvironmentVariable("MOBIUS_ACCOUNT_FIXTURE",null);
        var shared=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".codex")).FullName,"config.toml");
        var local=Path.Combine(Directory.CreateDirectory(Path.Combine(root,".codex")).FullName,"config.toml");
        File.WriteAllText(shared,"[projects.'"+root+"']\ntrust_level='trusted'\n");
        const string original="model='gpt-3' # keep\n";
        File.WriteAllText(local,original);
        await Click("查看方案");
        await Click("预览备用");
        await Wait(()=>Action("确认应用并启动")!=null,"assistant preview did not reach scope");
        Check(Shows("gpt-3 → gpt-4") && Shows("固定账号 · 工作") && Shows("OpenAI") && Action("沿用当前配置")==null,
            "alternate keeps fixed account and provider in protected preview");
        await Click("取消");
        Check(Shows("固定账号 · 工作") && Field("预计时长（分钟）").Text=="10" && File.ReadAllText(local)==original && File.ReadAllLines(report).Length==launches,
            "preview cancel preserves pins, inputs, config and launch count");
        await Click("预览备用");
        await Wait(()=>Action("确认应用并启动")!=null,"repeat alternate preview");
        var hidden=Action("确认应用并启动")!;
        TogglePrivacy(home,true);
        Check(PrivateSurface(home,root,"固定账号 · 工作") && Action("确认应用并启动")==null,"privacy removes open account preview");
        TogglePrivacy(home,false);
        Fire(hidden);
        Check(Action("确认应用并启动")==null && Action("预览备用")!=null && File.ReadAllText(local)==original && File.ReadAllLines(report).Length==launches,
            "privacy keeps assistant draft and requires fresh confirmation");
        Field("手选模型").Text="claude-3";
        await Click("预览手选");
        await Wait(()=>Shows("固定供应商不匹配"),"manual choice escaped provider");
        Field("预算上限（USD）").Text="0.5";
        Field("手选模型").Text="gpt-5";
        await Click("预览手选");
        await Wait(()=>Shows("超出预算"),"manual choice bypassed cap");
        Field("手选模型").Text="gpt-3.5";
        await Click("预览手选");
        await Wait(()=>Shows("成本待核实"),"missing cost under budget cannot be considered free");
        Field("预算上限（USD）").Text="";
        await Click("预览手选");
        await Wait(()=>Action("确认应用并启动")!=null,"manual model without budget should be previewable");
        Check(Shows("gpt-3 → gpt-3.5") && Shows("待核实"),"manual candidate with no attributable history carries uncertainty");
        await Click("取消");
        await Click("查看方案");
        await Click("预览推荐");
        await Wait(()=>Action("确认应用并启动")!=null,"recommendation did not reach preview");
        Accounts(personal,disabled);
        await Click("确认应用并启动");
        await Wait(()=>Shows("固定账号已禁用"),"service changed after preview not blocked");
        Check(File.ReadAllText(local)==original && File.ReadAllLines(report).Length==launches,"recheck on confirmation blocks stale recommendation before client use");
        Accounts(work,personal);
        await Click("查看方案");
        await Click("预览推荐");
        await Wait(()=>Action("确认应用并启动")!=null,"retry preview missing");
        var confirm=Action("确认应用并启动")!;
        Fire(confirm);
        Fire(confirm);
        bool ClientReported()
        {
            try {return File.ReadAllLines(report).Length==launches+1;}
            catch(IOException ex) when(ex.HResult==unchecked((int)0x80070020)){return false;}
        }
        await Wait(()=>Shows("配置已回读") && ClientReported(),"assistant launch did not reach readback");
        Check(File.ReadAllText(local)=="model=\"gpt-5\" # keep\n" && File.ReadAllLines(report).Last()==ProjectReport(root)+" "+ProjectReport("") && Shows("期望账号 · 工作"),
            "explicit repeat confirmation applies only selected field once to the correct project after official login check");
        home.Close();
        home=openHome();
        Check(Shows("期望账号 · 工作") && File.ReadAllText(local).Contains("gpt-5"),"project account and selected model survive reopen");
        home.data.Subscriptions=[new("codex","ChatGPT","",true)];
        var subscription=Guid.NewGuid();
        Directory.CreateDirectory(LocalNetwork.Folder);
        File.WriteAllText(LocalNetwork.Profile,"# Mobius: "+subscription+"\n");
        home.data.Network=new("fixture","global",0,"",[new("GLOBAL","sample-a",["sample-a","sample-b"])]) {Generation=LocalNetwork.Generation};
        home.Projects.UpdateDiagnostics(project,log=> {
            log.Routes[RouteProbe.Key(subscription,"sample-a","ChatGPT")]=[new(now,43,RouteResult.Accepted),new(now,0,RouteResult.Timeout)];
            log.Routes[RouteProbe.Key(subscription,"sample-b","ChatGPT")]=[new(now,155,RouteResult.Accepted)];
            log.Routes[RouteProbe.Key(subscription,"sample-a","Claude")]=[new(now,345,RouteResult.Accepted)];
        });
        await Click("任务助手");
        Field("预计时长（分钟）").Text="0";
        await Click("查看方案");
        Check(Shows("请输入正整数分钟"),"invalid duration keeps the draft editable");
        Field("预计时长（分钟）").Text="60";
        Field("预算上限（USD）").Text="-1";
        await Click("查看方案");
        Check(Shows("最多六位小数"),"malformed budget is rejected");
        Field("预算上限（USD）").Text="";
        await Click("查看方案");
        await Wait(()=>Shows("43 ms"),"matching target history missing");
        Check(Shows("失败率 50%") && !Shows("345 ms") && !Shows("155 ms") && Shows("样本 2"),"node and service history scoped to active subscription without active probe");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=830;
            home.SetTheme(dark);
            await Task.Delay(100);
            home.UpdateLayout();
            Check(Action("预览推荐") is {Focusable:true} && Action("预览备用") is {Focusable:true} && !Shows(root),"keyboard and privacy across widths and themes");
            Snapshot((FrameworkElement)home.Content,$"advisor-{width}-{(dark?"dark":"light")}");
        }
        Accounts(work,personal);
        now=DateTimeOffset.Now;
        Observe(0,0);
        await Click("查看方案");
        await Wait(()=>Shows("额度已用尽"),"zero wallet balance missing");
        Check(Action("预览推荐")==null && Shows("没有可推荐方案"),"known exhausted account blocks even a short task");
        now=now.AddSeconds(1);
        home.WalletNow=()=>now;
        Observe(0,30);
        Environment.SetEnvironmentVariable("OPENAI_BASE_URL","https://other.invalid/v1");
        await Click("查看方案");
        await Wait(()=>Shows("无法保证固定账号"),"endpoint override escaped pinned provider");
        Check(Action("预览推荐")==null && !Shows("other.invalid"),"unknown endpoint prevents advice without disclosing its address");
        Environment.SetEnvironmentVariable("OPENAI_BASE_URL",null);
        var trusted=File.ReadAllText(shared);
        File.WriteAllText(shared,"model_provider='magpie'\n"+trusted);
        await Click("查看方案");
        await Wait(()=>Shows("无法保证固定账号"),"peer gateway escaped pinned provider");
        Check(Action("预览推荐")==null && File.ReadAllLines(report).Length==launches+1,"peer-managed route offers no unverified automatic recommendation");
        File.WriteAllText(shared,trusted);
        await Click("返回项目");
        await Click("任务要求");
        await Click("必需");
        await Click("保存要求");
        await Click("任务助手");
        await Click("查看方案");
        await Wait(()=>Shows("缺少必需工具"),"missing Context7 not filtered");
        Check(Action("验证工具")!=null && Action("预览推荐")==null,"required tool blocks advice with repair action");
        await Click("返回项目");
        await Click("任务要求");
        await Click("不需要");
        await Click("保存要求");
        await Click("数据权限");
        await Click("撤回外部发送");
        await Click("返回项目");
        await Click("任务助手");
        Field("手选模型").Text="gpt-5";
        await Click("预览手选");
        await Wait(()=>Shows("外部发送未允许"),"manual selection escaped revoked permission");
        Check(Action("数据权限")!=null && Action("预览推荐")==null && Action("确认应用并启动")==null && File.ReadAllLines(report).Length==launches+1,
            "no automatic or manual bypass after revocation");
        await Click("返回项目");
        await Click("隐藏项目");
        Check(Action("任务助手")==null && !Shows("工作 · 上次核对"),"privacy mode hides advisor and alias");
    }
}
