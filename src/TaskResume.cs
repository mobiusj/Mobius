namespace Mobius;

// Keep only outcomes across attempts. A prior operation is never an instruction for the client.
internal enum ToolEffect { Unknown, Write, Context7, Failed }
internal sealed record AttemptProgress(int Number,bool FirstText,ToolEffect[] Effects)
{
    public int? Status {get;init;}
    public bool Interrupted {get;init;}
    public bool Truncated {get;init;}
    public DateTimeOffset? Opened {get;init;}
    internal static AttemptProgress From(RequestEvidence request)=>new(request.Attempt.Number,request.Reply?.FirstText>0,
        request.Tools.Select(tool=>tool.ToolFailed?ToolEffect.Failed:tool.ToolName switch {
            "write_file"=>ToolEffect.Write,"Context7"=>ToolEffect.Context7,_=>ToolEffect.Unknown
        }).ToArray()) {
            Status=request.Reply?.Status,Interrupted=request.Interrupted,Truncated=request.Reply?.Truncated==true,
            Opened=request.Opened
        };

    internal static RequestEvidence Next(RequestEvidence prior,Guid instance,DateTimeOffset opened)=>
        new(prior.Attempt with {Number=prior.Attempt.Number+1,InstanceId=instance},opened,[],
            [..prior.Previous??[],From(prior)]) {Launch=prior.Launch is {} previous?previous with {Attempt=previous.Attempt+1,At=opened}:null};

    internal string Steps=>"第 "+Number+" 次尝试 · "+(FirstText?"已收到首字":"首字未证实");
    internal string Actions=>Effects.Length==0?"工具状态未知":string.Join("、",Effects.Select(effect=>effect switch {
        ToolEffect.Write=>"写入文件 · 已返回成功",ToolEffect.Context7=>"Context7 · 已返回成功",
        ToolEffect.Failed=>"工具失败 · 写入状态未知",_=>"工具已返回 · 写入状态未知"
    }));
}

public partial class Shell
{
    sealed class Interruption(ProjectWorkspace project,RequestEvidence evidence)
    {
        internal readonly ProjectWorkspace Project=project;
        internal readonly RequestEvidence Evidence=evidence;
        internal string? Destination;
        internal StackPanel? Fields;
        internal PasswordBox? Key;
        internal HandoffPreview? Preview;
        internal CancellationTokenSource? Sending;
        internal string? Result;
    }
    Interruption? interruption;

    bool CanResume(ProjectWorkspace project,RequestEvidence request)
    {
        try
        {
            if(CurrentProject!=project || request.Attempt.ProjectId!=project.Id || project.Client!=request.Attempt.Client ||
               unsavedReplies.Contains(project.Id) || CurrentRequest(project) is {} live && live!=request)return false;
            var saved=Projects.RecoveryRequest(project);
            return saved?.Attempt==request.Attempt && JsonSerializer.Serialize(saved)==JsonSerializer.Serialize(request);
        }
        catch(Exception){return false;}
    }

    ProjectAttempt? reportingInterruption;
    void ReportInterruption(StackPanel panel,ProjectWorkspace project,RequestEvidence request)
    {
        if(request.Terminal || editingAccount!=null || HideProjects)return;
        if(reportingInterruption!=request.Attempt)
        {
            panel.Children.Add(Btn("报告断线",()=> {
                reportingInterruption=request.Attempt;
                RefreshProjects();
            },"link"));
            return;
        }
        panel.Children.Add(Txt("客户端已中断？确认后停止本次核对并加密保存进度。请在客户端核实工具结果。"));
        panel.Children.Add(Row(Btn("取消",()=>{reportingInterruption=null;RefreshProjects();},"link"),Btn("确认中断",()=> {
            if(reportingInterruption!=request.Attempt || CurrentRequest(project)!=request)return;
            reportingInterruption=null;
            PublishSessionEvent(new(Guid.NewGuid(),request.Attempt,Guid.Empty,SessionSource.Desktop,SessionStage.Interrupted,DateTimeOffset.UtcNow));
        },"primary")));
    }

    void RecoveryLink(StackPanel panel,ProjectWorkspace project,RequestEvidence request)
    {
        if(HideProjects || editingAccount!=null || unsavedReplies.Contains(project.Id) || request.Manual || request.Succeeded ||
            request.Reply==null && request.Events.LastOrDefault()?.Stage is not (SessionStage.Crashed or SessionStage.Interrupted) &&
            (CurrentRequest(project)!=null || request.Cancelled))return;
        var resume=Btn("安全续接",()=> {
            if(HideProjects || page!="项目" || !CanResume(project,request))return;
            timelineProject=null;
            interruption=new(project,request);
            projectMessage="";
            scroll.ScrollToHome();
            RefreshProjects();
        },timelineProject==project?"primary":"soft");
        if(timelineProject==project)resume.Margin=new Thickness(0,12,0,0);
        panel.Children.Add(resume);
    }

    string ResetHint(AccountBinding? account)
    {
        const string unknown="重置时间待核实，请在账号页刷新钱包。";
        var matches=data.Subscriptions?.Where(s=>s.Enabled && account!=null && s.LoginReference==account.Reference).ToArray();
        if(matches is not [var owner] || data.QuotaError.Length>0 || data.AccountError.Length>0)return unknown;
        var now=WalletNow();
        var quotas=data.Quotas??[];
        var windows=from q in quotas where q.Owner(data)==owner && !q.Failed && q.ReadAt<=now && q.ReadAt>=now.AddMinutes(-15)
                    from w in q.Windows where w.Remaining==0 && w.Reset>now && WalletLedger.Unique(quotas,q,w)
                    select $"{w.Name} · {w.Reset!.Value.LocalDateTime:MM-dd HH:mm}";
        return windows.Any()?"期望账号钱包 · 重置参考时间　"+string.Join("、",windows):unknown;
    }

    bool ShowInterruption(ProjectWorkspace? selected)
    {
        if(interruption is not {} draft)return false;
        var project=draft.Project;
        var request=draft.Evidence;
        if(HideProjects || project!=selected || !CanResume(project,request))
        {
            CloseInterruption();
            projectMessage="任务或进度已变化，请重新核对。";
            return false;
        }
        void Leave(string note="")
        {
            interruption=null;
            projectMessage=note;
            RefreshProjects();
        }
        if(draft.Destination!=null)
        {
            HandoffPanel(draft);
            return true;
        }
        var back=Btn("返回项目",()=>Leave(),"link");
        var panel=Card(project.ClientName+" · 安全续接",back);
        back.Loaded+=(_,_)=>back.Focus();
        panel.Children.Add(Txt(request.Failure.Category,16,"Ink",true));
        panel.Children.Add(Txt(request.Failure.Next,13,"Muted"));
        var history=Stack();
        foreach(var step in (request.Previous??[]).Append(AttemptProgress.From(request)))
        {
            history.Children.Add(Txt(step.Steps,13,"Ink",true));
            history.Children.Add(Txt(step.Actions,13,"Muted"));
        }
        panel.Children.Add(Frame(history,"Soft",12,8));
        panel.Children.Add(Txt("Mobius 不会自动重放工具。请先核对客户端记录与已写文件，只继续未完成的步骤。",13,"Blue"));
        var live=ProjectClient.Live(project)!=null;
        panel.Children.Add(Txt(live?"请回到已打开的终端。重试仅观察下一次请求。":
            "按项目设置打开客户端，已关联的会话将重新核对。没有会话引用时打开空白会话。",12,"Muted"));
        AccountBinding? account;
        try {account=ProjectAccounts.Read(Projects,project).Selected;}
        catch(Exception){panel.Children.Add(Txt("请返回项目核对账号绑定和加密存储。"));return true;}
        if(request.Reply?.Status==429)panel.Children.Add(Txt(ResetHint(account),12,"Muted"));
        var actions=new WrapPanel();
        panel.Children.Add(actions);
        actions.Children.Add(Btn(live?"重试并核对":"重试并继续项目",()=> {
            if(interruption!=draft || !CanResume(project,request))return;
            interruption=null;
            if(live)RetryRequest(project,request);
            else _=ContinueProjectAsync(project,retry:request);
        },"primary"));
        actions.Children.Add(Btn("等待重置",()=>Leave("等待重置 · 进度保存在本机。额度恢复后请从安全续接手动重试。"),"link"));
        actions.Children.Add(Btn("重新授权",()=> {
            if(interruption!=draft || !CanResume(project,request))return;
            if(live){Leave("请先保存工作并停止本项目，再从安全续接重新授权。");return;}
            editingAccount=project;
            if(account!=null)resumeAfterLogin=new(project,account.Reference,()=>_=ContinueProjectAsync(project,retry:request));
            Leave(account==null?"请先核对并绑定账号，再从安全续接重试。":"");
        },"link"));
        actions.Children.Add(Btn("只保存进度",()=> {
            if(interruption==draft && CanResume(project,request))Leave("进度已保存到本机加密诊断。可从安全续接恢复。");
        },"link"));
        var transfer=new WrapPanel();
        panel.Children.Add(transfer);
        void Choose(string label,string service)=>transfer.Children.Add(Btn(label,()=> {
            if(interruption!=draft || !CanResume(project,request))return;
            draft.Destination=service;
            scroll.ScrollToHome();
            RefreshProjects();
        },"link"));
        Choose("手动交接","local");
        try
        {
            if(Projects.Allows(project,ProjectPermission.ExternalSend))
            {
                Choose("交给 Anthropic","Anthropic");
                Choose("交给 OpenAI","OpenAI");
            }
            else transfer.Children.Add(Line("外部发送未允许","",Btn("数据权限",()=> {
                privacyProject=project;
                Leave();
            },"link")));
        }
        catch(Exception){panel.Children.Add(Txt("请返回项目重新核对数据权限。"));}
        return true;
    }
}
