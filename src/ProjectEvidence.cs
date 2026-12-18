namespace Mobius;

internal sealed record ProjectAttempt(Guid ProjectId,string Client,Guid InstanceId,Guid RunId,int Number);
internal enum SessionSource { Unknown, Cache, ActiveTest, Native, Gateway, Desktop, JUnit }
internal enum SessionStage { Started, Returned, Cancelled, Crashed, Reset, Manual, Tool, Interrupted }
internal sealed record SessionEvent(Guid Id,ProjectAttempt Attempt,Guid RequestId,SessionSource Source,
    SessionStage Stage,DateTimeOffset At,GatewayObservation.Reply? Reply=null,
    DateTimeOffset? ToolStarted=null,bool ToolFailed=false,string? ToolName=null,bool ObservedWindow=false,string? ResourceRevision=null);

internal sealed record RequestEvidence(ProjectAttempt Attempt,DateTimeOffset Opened,SessionEvent[] Events,AttemptProgress[]? Previous=null)
{
    public LaunchCheck? Launch {get;init;}
    internal SessionEvent? Start=>Events.FirstOrDefault(e=>e.Stage==SessionStage.Started);
    internal Guid? RequestId=>Start?.RequestId;
    internal bool Manual=>Events.Any(e=>e.Stage==SessionStage.Manual);
    internal bool Cancelled=>Events.Any(e=>e.Stage is SessionStage.Cancelled or SessionStage.Crashed or SessionStage.Reset);
    internal GatewayObservation.Reply? Reply=>Start is {} start ? Events.FirstOrDefault(e=>e.Stage==SessionStage.Returned &&
        e.RequestId==start.RequestId && e.Source==start.Source && e.Reply?.Started==start.At && e.At>=start.At)?.Reply : null;
    internal bool Succeeded=>Reply is {Complete:true,Status:200,Finished:not null};
    internal bool Interrupted=>Events.Any(e=>e.Stage==SessionStage.Interrupted);
    internal bool Terminal=>Manual || Cancelled || Interrupted || Reply!=null;
    internal IEnumerable<SessionEvent> Tools=>Events.Where(e=>e.Stage==SessionStage.Tool && e.ToolStarted!=null);

    internal (string Category,string Next) Failure=>Reply switch {
        null when Interrupted=>("人工报告中断","客户端的响应与工具结果需自行核实。"),
        null when Events.LastOrDefault()?.Stage==SessionStage.Crashed=>("本地环境 · 客户端异常退出","检查客户端运行状态，重新启动后核对上次进度。"),
        {Truncated:true}=>("网关 · 响应样本已截断","在客户端核对原始回复及完成状态。"),
        {Status:401 or 403}=>("授权 · 访问被拒绝","核对当前项目使用的账号与服务权限。"),
        {Status:408 or 504}=>("网络或供应商 · 响应超时","检查网络连通性和供应商服务状态，先核对已执行的操作。"),
        {Status:429}=>("限流或额度不足","检查网关排队限制和服务额度，等待可用后再重试。"),
        {Status:502}=>("网关 · 上游响应异常","核对网关状态和上游连接。"),
        {Status:>=500 and <=599}=>("网关或供应商 · 服务异常","检查供应商服务状态及网关可用性。"),
        {Status:200}=>("响应中断或结束未证实","先检查客户端收到的内容与工具执行结果，再决定是否重试。"),
        _=>("原因未知","先核对客户端状态，再检查本机网关和网络。")
    };

    internal RequestEvidence Append(SessionEvent message)
    {
        if(message.At<Opened || message.Id==Guid.Empty || message.Attempt!=Attempt || Events.Any(e=>e.Id==message.Id))return this;
        message=message with {ToolName=message.Stage!=SessionStage.Tool?null:message.ToolName?.ToLowerInvariant() switch {
            "context7"=>"Context7","write_file"=>"write_file",_=>null
        }};
        if(message.Stage==SessionStage.Tool)
        {
            // Tools may finish after the model has replied. They never establish ownership or model success.
            if(Cancelled || Interrupted || message.Source!=SessionSource.Native || Start is not {} start || start.RequestId!=message.RequestId ||
               message.ToolStarted is not {} began || began<start.At || began>=message.At || Tools.Count()>=32)return this;
            return this with {Events=[..Events,message with {Reply=null}]};
        }
        // A complete reply may still have outstanding tool checks or task acceptance.
        if(!Cancelled && message.Source==SessionSource.Desktop && message.Stage is SessionStage.Cancelled or SessionStage.Crashed or SessionStage.Reset)
            return this with {Events=[..Events,message with {Reply=null}]};
        if(Terminal)return this;
        if(message.Source==SessionSource.Desktop)
        {
            if(message.Stage!=SessionStage.Interrupted && (message.Stage!=SessionStage.Manual || Start!=null))return this;
            return this with {Events=[..Events,message with {Reply=null}]};
        }
        if(message.Source is not (SessionSource.Native or SessionSource.Gateway) || message.RequestId==Guid.Empty ||
           Events.Any(e=>e.RequestId==message.RequestId && e.Source==message.Source && e.Stage==message.Stage))return this;
        if(message.Stage==SessionStage.Started && Start==null)
        {
            var pending=Events.Where(e=>e.RequestId==message.RequestId && e.Source==message.Source && e.Reply?.Started==message.At);
            return this with {Events=[message with {Reply=null},..pending]};
        }
        if(message.Stage!=SessionStage.Returned || (Start==null && Events.Length>=16) || message.Reply is not {Finished:{} end} reply ||
            end!=message.At || end<reply.Started || reply.Started<Opened ||
            Start is {} first && (first.RequestId!=message.RequestId || first.Source!=message.Source || first.At!=reply.Started))return this;
        var service=GatewayObservation.PublicService(reply.Service);
        var spans=reply.Spans?.Where(span=>span!=null && span.Kind is "try" or "connect" or "reuse" or "queue" or "tool" &&
            span.Start>=0 && span.End>span.Start && span.End<=(end-reply.Started).TotalMilliseconds)
            .Take(32).Select(span=>span with {Service=GatewayObservation.PublicService(span.Service)}).ToArray();
        var model=reply.Model is {Length:<=48} name && ProjectScope.ValidModel(name) && !name.Contains("sk-")?name:"模型未知";
        var safe=message with {Reply=reply with {
            Model=model,Service=service,Spans=spans,SpanCount=Math.Max(reply.SpanCount,reply.Spans?.Length??0),
            Complete=reply.Complete && !reply.Truncated
        }};
        return this with {Events=[..Events,safe]};
    }
}

internal sealed record GatewayObservation(int PID,long Birth,string Client,string Session,Guid Id,bool ObserveContext=false)
{
    internal static GatewayObservation? Start(Process process,string client,string session,bool observeContext)
    {
        try
        {
            var launch=new GatewayObservation(process.Id,(process.StartTime.ToUniversalTime()-DateTime.UnixEpoch).Ticks,client,session,Guid.NewGuid(),observeContext);
            return Desk.Ask<bool>(new {Action="observe",Launch=launch})?launch:null;
        }
        catch(Exception){return null;}
    }

    internal static string PublicService(string? service)=>service is "OpenAI" or "Anthropic" or "Google" or "本机服务"?service:"服务未知";
    internal sealed record Span(string Kind,double Start,double End,string Service="",int Status=0);
    internal sealed record Reply(DateTimeOffset Started,DateTimeOffset? Finished,int Status,bool Complete,
        long FirstText,long Queue,int Tries,string Service,string Model,bool Masked,
        int CaptureLimit=0,bool Truncated=false,Span[]? Spans=null,int SpanCount=0,bool ContextPending=false,DateTimeOffset? ContextEnded=null,bool ContextFailed=false);

    internal bool Resume()
    {
        try {return ProjectClient.IsActive(PID) && Desk.Ask<bool>(new {Action="observe",Launch=this});}
        catch(Exception){return false;}
    }

    internal Reply Poll()=>Desk.Ask<Reply>(new {Action="evidence",Launch=this});
    internal void Release()
    {
        try {Desk.Ask<bool>(new {Action="release",Launch=this});}
        catch(Exception) { }
    }
}

public partial class Shell
{
    readonly Dictionary<ProjectWorkspace,RequestEvidence> requests=[];
    ProjectAttempt? reviewReply;
    internal RequestEvidence? CurrentRequest(ProjectWorkspace project)=>requests.GetValueOrDefault(project);

    bool evidenceClosed;
    readonly Dictionary<ProjectWorkspace,GatewayObservation> observing=[];
    readonly Dictionary<ProjectWorkspace,GatewayObservation> retryable=[];

    void BeginRequest(ProjectWorkspace project,GatewayObservation? observation,RequestEvidence? prior,LaunchCheck intent)
    {
        if(evidenceClosed){observation?.Release();return;}
        ForgetRequest(project);
        var attempt=new ProjectAttempt(project.Id,project.Client,observation?.Id??Guid.NewGuid(),intent.Run,intent.Attempt);
        var opened=observation==null?DateTimeOffset.UtcNow:new DateTimeOffset(DateTime.UnixEpoch.AddTicks(observation.Birth));
        requests[project]=prior==null?new(attempt,opened,[]):AttemptProgress.Next(prior,attempt.InstanceId,opened);
        var check=intent with {State=LaunchState.Opened,Instance=attempt.InstanceId,At=opened};
        requests[project]=requests[project] with {Launch=check};
        if(prior!=null)SaveReply(project,requests[project]);
        else
        {
            try {Projects.SaveCheck(check);}
            catch(Exception){unsavedReplies.Add(project.Id);}
        }
        reviewReply=null;
        if(observation!=null)
        {
            observing[project]=observation;
            _=ObserveRequest(project,observation);
        }
    }

    void ForgetRequest(ProjectWorkspace project)
    {
        if(checkingReport?.Request.Attempt.ProjectId==project.Id)checkingReport=null;
        retryable.Remove(project);
        clientExits.Remove(project);
        requests.Remove(project);
        launchedEnvironments.Remove(project);
        manualResources.RemoveWhere(row=>row.Attempt.ProjectId==project.Id);
        manualToolResults.Remove(project);
        failedTests.Remove(project);
        assertionIds.Remove(project);
        unsavedReplies.Remove(project.Id);
        pendingFailedTasks.Remove(project.Id);
        unsavedTasks.Remove(project);
        unsavedRatings.Remove(project);
        if(observing.Remove(project,out var observation))observation.Release();
    }

    void CloseEvidence()
    {
        evidenceClosed=true;
        foreach(var project in requests.Keys.ToArray())ForgetRequest(project);
    }

    internal Func<GatewayObservation,GatewayObservation.Reply> ReadGateway {get;set;}=watch=>watch.Poll();

    async Task ObserveRequest(ProjectWorkspace project,GatewayObservation observation)
    {
        try
        {
            var attempt=CurrentRequest(project)?.Attempt;
            while(observing.GetValueOrDefault(project)==observation && CurrentRequest(project)?.Attempt==attempt)
            {
                await Task.Delay(600);
                if(observing.GetValueOrDefault(project)!=observation || CurrentRequest(project)?.Attempt!=attempt)return;
                var reply=await Task.Run(()=>ReadGateway(observation));
                if(observing.GetValueOrDefault(project)!=observation || CurrentRequest(project) is not {} current || current.Attempt!=attempt)return;
                if(reply.Started==default || reply.Started<current.Opened)
                {
                    if(!ProjectClient.IsActive(observation.PID))return;
                    continue;
                }
                var request=current.RequestId??Guid.NewGuid();
                if(current.RequestId==null)
                    PublishSessionEvent(new(Guid.NewGuid(),current.Attempt,request,SessionSource.Gateway,SessionStage.Started,reply.Started));
                if(reply.Finished is not {} end)continue;
                if(current.Reply==null)
                {
                    var summary=reply with {ContextPending=false,ContextEnded=null,ContextFailed=false};
                    PublishSessionEvent(new(Guid.NewGuid(),current.Attempt,request,SessionSource.Gateway,SessionStage.Returned,end,summary));
                }
                if(!observation.ObserveContext || !reply.Complete || CurrentRequest(project) is not {Succeeded:true} active ||
                    active.Attempt!=current.Attempt || active.RequestId!=request || active.Reply?.Finished!=end ||
                    active.Start?.At!=reply.Started || observing.GetValueOrDefault(project)!=observation)return;
                if(reply.ContextEnded is {} ended && ended>end && ended<=end.AddMinutes(5))
                    PublishSessionEvent(new(Guid.NewGuid(),current.Attempt,request,SessionSource.Native,SessionStage.Tool,ended,
                        ToolStarted:end,ToolFailed:reply.ContextFailed,ToolName:"Context7",ObservedWindow:true));
                if(!reply.ContextPending || DateTimeOffset.UtcNow>end.AddMinutes(5) || !ProjectClient.IsActive(observation.PID))return;
            }
        }
        catch(Exception)
        {
            if(!evidenceClosed && observing.GetValueOrDefault(project)==observation)
            {
                projectMessage="本次请求证据读取失败，请在客户端核对。";
                RefreshProjects();
            }
        }
        finally
        {
            if(observing.GetValueOrDefault(project)==observation)
            {
                observing.Remove(project);
                observation.Release();
                if(CurrentRequest(project)?.Succeeded==true)RefreshRequest(project);
            }
        }
    }

    internal event Action<ProjectWorkspace,RequestEvidence>? RequestChanged;

    // Called on the desktop dispatcher by client adapters. No external event endpoint.
    internal void PublishSessionEvent(SessionEvent message)
    {
        var project=requests.FirstOrDefault(row=>row.Value.Attempt==message.Attempt).Key;
        if(project==null)return;
        var previous=requests[project];
        if(previous.Terminal && message.Source==SessionSource.Desktop && message.Stage is SessionStage.Cancelled or SessionStage.Crashed or SessionStage.Reset)
        {
            if(previous.Interrupted || previous.Cancelled || previous.Reply!=null && !previous.Succeeded)return;
            try {if(Projects.Baseline(project)?.Attempt==previous.Attempt)return;}
            catch(Exception){return;}
        }
        // Keep only a digest of a known version in diagnostics, never the adapter's raw name.
        string? proof=null;
        if(message.Stage==SessionStage.Tool && message.ToolName is {} key &&
            launchedEnvironments.GetValueOrDefault(project)?.Required?.GetValueOrDefault(key) is {} revision &&
            message.ResourceRevision==revision)proof=ProjectResource.Proof(key,revision);
        var current=previous.Append(message with {ResourceRevision=proof});
        if(current==previous)return;
        requests[project]=current;
        if(!current.Terminal && current.Start!=null)SaveReply(project,current);
        if(current.Terminal)
        {
            if(!(current.Succeeded && !current.Cancelled && observing.GetValueOrDefault(project)?.ObserveContext==true) &&
                observing.Remove(project,out var observation))
            {
                observation.Release();
                if(current.Interrupted || !current.Succeeded && current.Reply!=null)retryable[project]=observation;
            }
            if(previous.Reply==null && current.Reply is {Status:>=400 and <600})pendingFailedTasks.Add(project.Id);
            SaveReply(project,current);
        }
        RequestChanged?.Invoke(project,current);
        RefreshRequest(project);
    }

    void RefreshRequest(ProjectWorkspace project)
    {
        if(toolProject==null && !editingProject && !choosingProject && editingAccount==null && privacyProject==null && scopeProject==null &&
            !openingProject && page=="项目")
        {
            try {if(CurrentProject==project)RefreshProjects();}
            catch(Exception){RefreshProjects();}
        }
    }

    readonly HashSet<Guid> unsavedReplies=[];
    readonly HashSet<Guid> pendingFailedTasks=[];
    void SaveReply(ProjectWorkspace project,RequestEvidence evidence)
    {
        if(CurrentRequest(project)!=evidence)return;
        try
        {
            Projects.UpdateDiagnostics(project,log=>log.LastRequest=evidence,retireCheck:true);
            if(pendingFailedTasks.Contains(project.Id))
            {
                Projects.RecordModelTask(project,evidence,null);
                pendingFailedTasks.Remove(project.Id);
            }
            unsavedReplies.Remove(project.Id);
        }
        catch(Exception){unsavedReplies.Add(project.Id);}
    }

    void RetryRequest(ProjectWorkspace project,RequestEvidence prior)
    {
        if(CurrentRequest(project)!=prior)return;
        var next=AttemptProgress.Next(prior,prior.Attempt.InstanceId,DateTimeOffset.UtcNow);
        requests[project]=next;
        SaveReply(project,next);
        assertionIds.Remove(project);
        failedTests.Remove(project);
        var observation=retryable.Remove(project,out var previous)
            ?previous with {Id=Guid.NewGuid(),ObserveContext=false}:null;
        if(observation!=null && observation.Resume())
        {
            observing[project]=observation;
            _=ObserveRequest(project,observation);
            projectMessage="请在客户端重试，Mobius 只核对下一次请求。";
        }
        else projectMessage="无法继续自动观察，请重新启动客户端或人工核对。";
        RequestChanged?.Invoke(project,next);
        RefreshProjects();
    }

    void RequestLine(StackPanel panel,ProjectWorkspace project)
    {
        var current=CurrentRequest(project);
        if(current==null)
        {
            try
            {
                if(!openingProject && Projects.CheckStatus(project) is {} status)panel.Children.Add(Txt(status,12,"Muted"));
                if(Projects.RecoveryRequest(project) is {} last)
                {
                    RecoveryLink(panel,project,last);
                    var result=last.Events.LastOrDefault()?.Stage switch {
                        _ when !last.Terminal=>"上次请求中断 · 结果未知",
                        SessionStage.Interrupted=>"人工报告中断",
                        SessionStage.Crashed=>"客户端异常退出",
                        SessionStage.Reset=>"会话已重置",
                        _=>last.Cancelled?"已取消":last.Manual?"人工确认":last.Succeeded?"已收到完整回复":"未核实完整回复"
                    };
                    panel.Children.Add(Pair(Txt($"上次核对 · {result} · {last.Opened.LocalDateTime:MM-dd HH:mm}",12,"Muted"),TimelineButton(project)));
                }
            }
            catch(Exception){panel.Children.Add(Txt("上次请求记录读取失败，请检查本机存储。"));}
            return;
        }
        if(unsavedReplies.Contains(project.Id))panel.Children.Add(Line("请求摘要保存失败","请检查加密存储后重试。",
            Btn("重试保存",()=> {
                if(!unsavedReplies.Contains(project.Id))return;
                SaveReply(project,current);
                RefreshProjects();
            },"link")));
        var stop=Btn("停止核对",()=>PublishSessionEvent(new(Guid.NewGuid(),current.Attempt,Guid.Empty,SessionSource.Desktop,
            SessionStage.Cancelled,DateTimeOffset.UtcNow)),"link");
        RecoveryLink(panel,project,current);
        if(current.Interrupted)
        {
            panel.Children.Add(Txt("人工报告中断 · 请核对已执行的操作",13,"Blue"));
            return;
        }
        ReportInterruption(panel,project,current);
        if(current.Cancelled)
        {
            var reason=current.Events.Last().Stage switch {
                SessionStage.Crashed=>"客户端异常退出",
                SessionStage.Reset=>"本次会话已重置",
                _=>"已取消本次核对"
            };
            panel.Children.Add(Txt(reason+" · 重新启动后可再次验证",13,"Muted"));
            return;
        }
        if(current.Reply is {} reply)
        {
            var outcome=current.Succeeded?"首条请求成功 · 任务待验收":reply.Status==200?"响应中断或结束未证实 · 请在客户端核对":"请求失败 · 请核对网关和客户端后重试";
            panel.Children.Add(Txt(outcome,13,"Blue",true));
            string source=current.Start?.Source==SessionSource.Native?"客户端":"本机网关";
            var status=reply.Status>0?"HTTP "+reply.Status:"状态未知";
            panel.Children.Add(Txt(HideProjects?$"{source} · {status}":$"{source} · {reply.Service} · {reply.Model} · {status}",12,"Muted"));
            if(!current.Succeeded && !unsavedReplies.Contains(project.Id))
                panel.Children.Add(Btn("重新核对下一次请求",()=>RetryRequest(project,current),"link"));
            return;
        }
        if(current.RequestId!=null)
        {
            panel.Children.Add(Line("已关联本次请求","等待响应完整结束。停止核对后，客户端仍会运行。",stop));
            return;
        }
        if(current.Manual)
        {
            panel.Children.Add(Txt("已收到回复 · 人工确认 · 服务未知 · 任务待验收",13,"Blue"));
            return;
        }
        if(reviewReply==current.Attempt)
        {
            panel.Children.Add(Txt($"本次 {project.ClientName} 首条请求是否完整返回？仅保存人工结果，任务仍需验收。",13,"Ink",true));
            panel.Children.Add(Row(Btn("继续等待",()=>{reviewReply=null;RefreshProjects();},"link"),
                Btn("已收到完整回复",()=> {
                    if(reviewReply!=current.Attempt || CurrentRequest(project)!=current)return;
                    try {if(CurrentProject!=project)return;}
                    catch(Exception){RefreshProjects();return;}
                    reviewReply=null;
                    PublishSessionEvent(new(Guid.NewGuid(),current.Attempt,Guid.Empty,SessionSource.Desktop,SessionStage.Manual,DateTimeOffset.UtcNow));
                })));
            return;
        }
        panel.Children.Add(Line("首条请求待验证 · 服务未知","直连或缺少关联时可人工核对。主动测试单列在数据权限。",
            Row(Btn("人工核对",()=>{reviewReply=current.Attempt;RefreshProjects();},"link"),stop)));
    }
}
