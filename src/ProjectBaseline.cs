using System.Security.Cryptography;

namespace Mobius;

internal sealed record ProjectEnvironment(string DirectoryId,[property:System.Text.Json.Serialization.JsonPropertyName("VerifiedAccount")] string? ExpectedAccount,string Grants,TaskTool Requirement,Guid? Copy,bool TestGoal,bool Skipped=false)
{
    public string? ConfiguredModel {get;init;}
    public string? RankingModel {get;init;}
    public string? ResourceDigest {get;init;}
    public string? RouteDigest {get;init;}
    public decimal? Budget {get;init;}
    public string? RequestedModel {get;init;}
    public string? RequiredVersions {get;init;}
    public string? SkippedResources {get;init;}
    internal Dictionary<string,string>? Required=>RequiredVersions==null?null:JsonSerializer.Deserialize<Dictionary<string,string>>(RequiredVersions);
    internal static string RequirementName(TaskTool value)=>value switch {
        TaskTool.Required=>"必需",TaskTool.Optional=>"可选",_=>"不需要"
    };

    internal static ProjectEnvironment Read(ProjectCatalog projects,ProjectWorkspace project,string? isolated,string? group)
    {
        var directory=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(project.Directory)));
        var resources=projects.Resources(project).Items.OrderBy(pair=>pair.Key,StringComparer.Ordinal)
            .Select(pair=>new {pair.Key,pair.Value.Revision,pair.Value.Need});
        string? configured=null,route=null;
        try
        {
            var prefs=new ProjectScope(projects,isolated).Preferences(project);
            configured=prefs.Model;
            route=ProjectResource.Hash(JsonSerializer.SerializeToUtf8Bytes(new {prefs.Route,group}));
        }
        catch(Exception){ /* An unreadable external configuration remains unknown. */ }
        return new(directory,ProjectAccounts.Read(projects,project).Expected,string.Join(",",projects.Permissions(project).Order()),projects.TaskRequirement(project),
            projects.LoadPrivate<ProjectTools.Install>(project,ProjectTools.Key)?.Id,projects.TestGoal(project)) {
                ConfiguredModel=configured,RouteDigest=route,RankingModel=projects.FixedModel(project),
                ResourceDigest=ProjectResource.Hash(JsonSerializer.SerializeToUtf8Bytes(resources))
            };
    }

    internal IEnumerable<string> Changes(ProjectEnvironment current,bool includeModel=true)
    {
        if(ResourceDigest==null)yield return "旧基线的模型、资源和线路未知";
        else
        {
            if(ResourceDigest!=current.ResourceDigest)yield return "项目资源已变更";
            if(RankingModel!=current.RankingModel)yield return "固定模型偏好已变更";
            if(RouteDigest==null || current.RouteDigest==null)yield return "客户端模型与线路待核实";
            else
            {
                if(RouteDigest!=current.RouteDigest)yield return "服务或线路偏好已变更";
                if(ConfiguredModel!=current.ConfiguredModel)
                    yield return includeModel?"模型设置已变更 · 当前 "+(current.ConfiguredModel??"默认"):"模型设置已变更";
            }
            if(Budget!=current.Budget)yield return "任务预算已变更";
        }
        if(DirectoryId!=current.DirectoryId)yield return "项目目录已变更";
        if(ExpectedAccount!=current.ExpectedAccount)yield return "期望账号已变更";
        if(Requirement!=current.Requirement)yield return "Context7 变为"+RequirementName(current.Requirement);
        if(TestGoal!=current.TestGoal)yield return "任务验收目标已变更";
        if(Copy!=current.Copy)yield return "Context7 专用副本已变更";
        if(Grants!=current.Grants)yield return "数据权限已变更";
    }
}

internal sealed record ProjectBaseline(ProjectAttempt Attempt,DateTimeOffset Accepted,ProjectEnvironment Environment,
    SessionSource Response,string? Model,SessionSource? ToolResult,SessionSource Acceptance,Guid? RequestId)
{
    public string? ManualProofs {get;init;}
    internal const string Key="project.baseline.v1";
}

internal sealed partial class ProjectCatalog
{
    internal ProjectBaseline? Baseline(ProjectWorkspace project)
    {
        var saved=LoadPrivate<ProjectBaseline>(project,ProjectBaseline.Key);
        if(saved!=null && (saved.Attempt.ProjectId!=project.Id || saved.Attempt.Client!=project.Client))throw new InvalidDataException();
        return saved;
    }

    internal bool AcceptTask(ProjectWorkspace project,ProjectBaseline result)
    {
        lock(Gate)
        {
            var evidence=Diagnostics(project).LastRequest;
            if((result.Acceptance is SessionSource.Desktop or SessionSource.JUnit && Recent.FirstOrDefault()!=project) ||
               ProjectDirectory.Inspect(project.Root)!=project.Directory || evidence?.Attempt!=result.Attempt ||
               evidence.Cancelled || evidence.RequestId!=result.RequestId || !(evidence.Succeeded || evidence.Manual))throw new InvalidDataException();
            if(Baseline(project)?.Attempt==result.Attempt)return false;
            SavePrivate(project,ProjectBaseline.Key,result);
            if(Baseline(project)!=result)throw new IOException();
            return true;
        }
    }
}

public partial class Shell
{
    readonly Dictionary<ProjectWorkspace,ProjectEnvironment> launchedEnvironments=[];
    readonly Dictionary<ProjectWorkspace,ProjectAttempt> manualToolResults=[];
    RequestEvidence? acceptingTask,reviewingToolResult;
    ProjectWorkspace? showChanges;

    static SessionEvent? ContextResult(RequestEvidence request)=>request.Tools.Where(tool=>tool.ToolName=="Context7")
        .OrderBy(tool=>tool.At).ThenBy(tool=>tool.ToolFailed).LastOrDefault();

    void ShowToolReview(StackPanel panel,ProjectWorkspace project,RequestEvidence request)
    {
        panel.Children.Add(Txt("核对本次 Context7 调用",15,"Ink",true));
        panel.Children.Add(Txt("在本项目的 "+project.ClientName+" 会话中检查这次请求的工具名称与实际返回结果。仅当本次调用成功时确认。验证会话中的主动测试单独记录。"));
        panel.Children.Add(Pair(Btn("取消",()=>{reviewingToolResult=null;RefreshProjects();},"link"),Btn("已核实调用成功",()=> {
            if(reviewingToolResult!=request || CurrentRequest(project)!=request || ContextResult(request)!=null)return;
            reviewingToolResult=null;
            manualToolResults[project]=request.Attempt;
            RefreshProjects();
        },"primary")));
    }

    SessionSource? ToolSource(ProjectWorkspace project,RequestEvidence request)=>ContextResult(request) switch {
        {ToolFailed:false}=>SessionSource.Native,
        null when manualToolResults.GetValueOrDefault(project)==request.Attempt=>SessionSource.Desktop,
        _=>null
    };

    void ShowTaskReview(StackPanel panel,ProjectWorkspace project,RequestEvidence request)
    {
        panel.Children.Add(Txt("交付物已经符合本次任务的要求吗？",15,"Ink",true));
        panel.Children.Add(Txt("核对交付物和检查结果后确认。将在本机加密保存已核实的启动环境、响应来源和人工验收时间。",13,"Muted"));
        panel.Children.Add(Pair(Btn("取消",()=>{acceptingTask=null;RefreshProjects();},"link"),
            Btn("确认完成",()=>AcceptTask(project,request),"primary")));
    }

    readonly HashSet<ProjectWorkspace> unsavedTasks=[];
    internal event Action<ProjectWorkspace,ProjectBaseline>? TaskAccepted;

    readonly HashSet<(ProjectAttempt Attempt,string Key)> manualResources=[];

    bool CheckResources(ProjectWorkspace project,RequestEvidence request,StackPanel? panel=null,DateTimeOffset? automatic=null)
    {
        var required=launchedEnvironments.GetValueOrDefault(project)?.Required;
        if(required==null)return true;
        foreach(var (key,revision) in required)
        {
            var proof=ProjectResource.Proof(key,revision);
            var latest=request.Tools.Where(t=>t.ResourceRevision==proof).MaxBy(t=>t.At);
            if(latest!=null)
            {
                if(!latest.ToolFailed && (automatic==null || latest.At<=automatic))continue;
                panel?.Children.Add(Txt("必需资源使用失败，请在当前会话复测。",13,"Blue"));
                return false;
            }
            if(automatic==null && manualResources.Contains((request.Attempt,key)))continue;
            if(panel!=null)
            {
                if(HideProjects)
                {
                    panel.Children.Add(Txt("请显示项目后核对必需资源。",13,"Muted"));
                    return false;
                }
                var label=key+" · "+revision[..8];
                panel.Children.Add(Line("必需资源 · "+label,"请在客户端确认本次请求读取此版本并成功使用。",
                    Btn("已核实本次使用",()=> {
                        if(CurrentRequest(project)!=request || HideProjects)return;
                        manualResources.Add((request.Attempt,key));
                        RefreshProjects();
                    },"primary")));
            }
            return false;
        }
        return true;
    }

    void AcceptTask(ProjectWorkspace project,RequestEvidence request,TaskAssertion? assertion=null)
    {
        if(request.Cancelled || (assertion==null && acceptingTask!=request) || CurrentRequest(project)!=request || (!request.Manual && !request.Succeeded) ||
            !launchedEnvironments.TryGetValue(project,out var environment))return;
        if(!CheckResources(project,request,automatic:assertion?.At))return;
        if(acceptingTask==request)acceptingTask=null;
        var tool=ToolSource(project,request);
        if(environment.Requirement==TaskTool.Required && tool==null)return;
        var result=new ProjectBaseline(request.Attempt,DateTimeOffset.UtcNow,environment,
            request.Start?.Source??SessionSource.Desktop,request.Reply?.Model,tool,
            assertion?.Source??SessionSource.Desktop,request.RequestId) {
                ManualProofs=assertion!=null?null:string.Join(",",manualResources.Where(row=>row.Attempt==request.Attempt)
                    .Select(row=>ProjectResource.Proof(row.Key,environment.Required![row.Key])))
            };
        bool saved=false;
        try
        {
            saved=Projects.AcceptTask(project,result);
            unsavedTasks.Remove(project);
            if(assertion==null)projectMessage="";
        }
        catch(Exception){unsavedTasks.Add(project);}
        if(saved)TaskAccepted?.Invoke(project,result);
        if(assertion==null)RefreshProjects();
        else RefreshRequest(project);
    }

    void ProjectResults(StackPanel panel,ProjectWorkspace project,ProjectBaseline? baseline)
    {
        var current=CurrentRequest(project);
        var environment=Stack(Txt("项目环境",16,"Ink",true));
        if(baseline==null)environment.Children.Add(Txt("完成首次任务验收后，可在这里对比环境变化。",12,"Muted"));
        if(baseline is {} last)
        {
            var changes=last.Environment.Changes(ProjectEnvironment.Read(Projects,project,IsolatedDirectory,preferredGroup)).ToArray();
            string source=last.Response switch {SessionSource.Desktop=>"人工核对回复",SessionSource.Native=>"客户端响应",_=>"网关响应"};
            string acceptance=last.Acceptance switch {
                SessionSource.Native=>"自动验收 · 测试由失败转通过",
                SessionSource.JUnit=>"自动验收 · JUnit 报告 · 测试由失败转通过",
                _=>"人工验收"
            };
            if(!HideProjects && last.Model!=null)environment.Children.Add(Txt($"上次响应模型 · {last.Model} · 期望 {last.Environment.RequestedModel??last.Environment.ConfiguredModel??"未知"}",12,"Muted"));
            var summary=$"上次成功 · {last.Accepted.LocalDateTime:MM-dd HH:mm} · {source} · {acceptance}";
            if(changes.Length==0)environment.Children.Add(Txt(summary+" · 项目设置无变化",12,"Muted"));
            else
            {
                var expanded=showChanges==project;
                environment.Children.Add(Pair(Txt(summary,12,"Muted"),Btn(expanded?"收起变化":$"查看 {changes.Length} 项变化",()=> {
                    showChanges=expanded?null:project;
                    RefreshProjects();
                },"link")));
                if(expanded)environment.Children.Add(Txt(HideProjects?"环境变更详情已隐藏":string.Join(" · ",changes),13,"Blue"));
            }
            if(last.ToolResult==SessionSource.Native)environment.Children.Add(Txt("上次 Context7 调用成功 · 客户端结果",12,"Muted"));
            if(last.ToolResult==SessionSource.Desktop)environment.Children.Add(Txt("上次 Context7 调用成功 · 人工核对工具",12,"Muted"));
            if(last.ManualProofs is {Length:>0} proofs)environment.Children.Add(Txt($"上次人工核对资源 {proofs.Split(',').Length} 项",12,"Muted"));
            if(last.Environment.Skipped)environment.Children.Add(Txt("上次已跳过可选 Context7",12,"Muted"));
            if(last.Environment.SkippedResources is {} skipped)environment.Children.Add(Txt("上次已跳过可选资源 · "+skipped,12,"Muted"));
        }
        ProjectAccountLine(environment,project);
        var task=Stack();
        var surface=Frame(task,"Soft",15,16);
        var columns=Columns(environment,surface);
        columns.Margin=new Thickness(0,6,0,8);
        columns.RowDefinitions.Add(new());
        columns.RowDefinitions.Add(new());
        columns.SizeChanged+=(_,_)=> {
            bool narrow=columns.ActualWidth<780 || editingAccount!=null;
            columns.ColumnDefinitions[1].Width=narrow?new GridLength(0):new GridLength(1,GridUnitType.Star);
            Grid.SetColumn(surface,narrow?0:1);
            Grid.SetRow(surface,narrow?1:0);
            surface.Margin=narrow?new Thickness(0,8,0,0):new Thickness(7,0,0,0);
        };
        panel.Children.Add(columns);
        if(current==null)
        {
            task.Children.Add(Txt("本次任务",16,"Ink",true));
            var requirement=Projects.TaskRequirement(project);
            var goal=Projects.TestGoal(project)?"测试由失败转通过":"人工验收";
            task.Children.Add(Txt(requirement==TaskTool.None?"交付物 · "+goal:
                "Context7 · "+ProjectEnvironment.RequirementName(requirement)+"　/　"+goal,13,"Muted"));
            RequestLine(task,project);
            return;
        }
        task.Children.Add(Pair(Txt("本次任务",16,"Ink",true),TimelineButton(project)));
        if(current.Attempt==baseline?.Attempt)
        {
            task.Children.Add(Txt("任务已完成 · 成功基线已更新",14,"Success",true));
            if(unsavedRatings.Contains(project))task.Children.Add(Line("个人模型榜保存失败","检查本机存储权限后重试。",
                Btn("重试统计",()=> {CaptureRating(project,baseline);RefreshProjects();},"link")));
            task.Children.Add(Txt($"本次用时 {(baseline.Accepted-current.Opened).TotalSeconds:N0} 秒",12,"Muted"));
            return;
        }
        TaskResults(task,project,current);
    }

    void TaskResults(StackPanel panel,ProjectWorkspace project,RequestEvidence current)
    {
        if(launchedEnvironments.GetValueOrDefault(project)?.SkippedResources is {} skipped)
            panel.Children.Add(Txt("本次已跳过可选资源 · "+skipped,13,"Muted"));
        if(launchedEnvironments.GetValueOrDefault(project)?.Skipped==true)
            panel.Children.Add(Txt("本次已跳过可选 Context7",13,"Muted"));
        RequestLine(panel,project);
        if(unsavedTasks.Contains(project))panel.Children.Add(Txt("基线保存失败，请检查项目目录与加密存储，重新验收。",13,"Blue"));
        if(current.Cancelled || current is not ({Succeeded:true} or {Manual:true}) || unsavedReplies.Contains(project.Id) || editingAccount!=null)return;
        if(launchedEnvironments.GetValueOrDefault(project) is {Requirement:TaskTool.Required})
        {
            var result=ContextResult(current);
            if(result==null && ToolSource(project,current)==null)
            {
                if(observing.GetValueOrDefault(project) is {ObserveContext:true} watch)
                {
                    panel.Children.Add(Line("等待 Context7 调用结果","本机网关核对中，停止后可人工核对。",
                        Btn("停止工具核对",()=> {
                            if(CurrentRequest(project)!=current || observing.GetValueOrDefault(project)!=watch)return;
                            observing.Remove(project);
                            watch.Release();
                            RefreshProjects();
                        },"link")));
                    return;
                }
                panel.Children.Add(Line("等待 Context7 调用结果","客户端未上报时，可在本次会话中人工核对。",
                    Btn("核对工具结果",()=>{reviewingToolResult=current;RefreshProjects();},"primary")));
                return;
            }
            if(result?.ToolFailed==true)
            {
                panel.Children.Add(Line("Context7 调用失败","在客户端核对已执行的操作后重试。",
                    Btn("检查依赖",()=>OpenToolCheck(project),"primary")));
                return;
            }
            panel.Children.Add(Txt("Context7 调用成功 · "+(result==null?"人工核对工具":"客户端结果"),13,"Success",true));
        }
        if(!CheckResources(project,current,panel))return;
        if(launchedEnvironments.GetValueOrDefault(project) is {TestGoal:true} environment)
        {
            if(failedTests.GetValueOrDefault(project)?.Attempt==current.Attempt)
                panel.Children.Add(Txt("测试仍未通过 · 请复测同一目标或核对后人工验收。",13,"Blue"));
            else if(current.Succeeded && CheckResources(project,current,automatic:DateTimeOffset.MaxValue) && (environment.Requirement!=TaskTool.Required || ToolSource(project,current)==SessionSource.Native))
                panel.Children.Add(Line("测试由失败转通过","可用 pytest 单用例报告自动验收。",Btn("核对测试报告",()=> {
                    if(CurrentRequest(project)!=current || checkingReport!=null)return;
                    checkingReport=new(current);
                    RefreshProjects();
                },"link")));
            else panel.Children.Add(Txt("缺少自动关联的回复或工具结果，请核对同一测试由失败转通过后人工验收。",13,"Blue"));
        }
        panel.Children.Add(Pair(Txt("请核对本次交付物。",13,"Muted"),Btn("验收任务",()=> {
            if(CurrentRequest(project)!=current)return;
            acceptingTask=current;
            RefreshProjects();
        },"primary")));
    }
}
