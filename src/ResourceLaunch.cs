namespace Mobius;

internal sealed record ResourceLaunch(string Stamp,Dictionary<string,string> Commands,List<string> Skipped)
{
    internal Dictionary<string,string> Required {get;init;}=[];
    internal bool NeedsReview=>Commands.Count>0 || Skipped.Count>0;
    internal ProjectTools? SharedContext {get;init;}
    internal string? SkippedSummary {get;init;}

    internal void VerifySharedContext(ProjectCatalog projects,ProjectWorkspace project)
    {
        if(SharedContext==null)return;
        try {if(ProjectTools.Inspect(project,projects)==SharedContext)return;}
        catch(Exception) { /* Unreadable evidence also invalidates the launch. */ }
        throw new ScopeFailure("Context7 来源或依赖已变化，请在验证工具中重新核对后继续。");
    }

    internal static ResourceLaunch Check(ProjectCatalog projects,ProjectWorkspace project)
    {
        var state=projects.Resources(project);
        if(state.History.FirstOrDefault()?.Pending==true)throw new ScopeFailure("项目资源有未完成的恢复点，请打开项目资源并撤销上次分配。");
        var commands=new Dictionary<string,string>();
        var skipped=new List<string>();
        var skippedKinds=new Dictionary<string,int>();
        var items=state.Items.Where(p=>!ProjectResource.IsContext(p.Key)).ToArray();
        if(items.Length==0)return new("",commands,skipped);
        ProjectResource.CheckRoot(project);
        Dictionary<string,ProjectResource> rows;
        try {rows=ProjectResource.Read().ToDictionary(r=>r.Key);}
        catch(Exception){throw new ScopeFailure("项目资源读取失败，请核对本机资源库和读取权限。");}
        var permissions=projects.Permissions(project);
        foreach(var (key,binding) in items)
        {
            var failure="来源、依赖或项目文件已变化";
            if(rows.TryGetValue(key,out var item) && item.Revision==binding.Revision && item.Problem.Length==0 && item.Matches(project,binding))
            {
                if(item.Kind!="MCP")continue;
                if(permissions.Contains(ProjectPermission.StartTool) && permissions.Contains(ProjectPermission.ExternalSend))
                {
                    commands.Add(item.Name,item.Command!);
                    continue;
                }
                failure="请在数据权限中允许启动新工具和外部发送";
            }
            if(binding.Need==TaskTool.Required)throw new ScopeFailure($"必需资源 {key} · {failure}。请在项目资源核对分配后重试。");
            if(binding.File!=null && ProjectResource.Occupied(project,key))
                throw new ScopeFailure($"可选资源 {key} · {failure}。客户端仍可能自动发现该文件，请核对项目文件并恢复原内容或移出自动发现目录后重试。");
            skipped.Add(key+" · "+failure);
            string kind=key.Split(':')[0] switch {"MCP"=>"MCP","技能"=>"技能","子代理"=>"子代理",_=>"其他"};
            skippedKinds[kind]=skippedKinds.GetValueOrDefault(kind)+1;
        }
        var stamp=ProjectResource.Hash(JsonSerializer.SerializeToUtf8Bytes(new{items,commands,skipped}));
        return new(stamp,commands,skipped) {
            SkippedSummary=skipped.Count==0?null:string.Join("、",skippedKinds.Select(row=>$"{row.Key} {row.Value} 项")),
            Required=items.Where(p=>p.Value.Need==TaskTool.Required).ToDictionary(p=>p.Key,p=>p.Value.Revision)
        };
    }

    internal void Apply(ProcessStartInfo start,string client,string help)
    {
        if(Commands.Count==0)return;
        if(client=="claude" && help.Contains("--mcp-config"))
        {
            start.ArgumentList.Add("--mcp-config");
            start.ArgumentList.Add(JsonSerializer.Serialize(new{mcpServers=Commands.ToDictionary(p=>p.Key,p=>new{command=p.Value,args=Array.Empty<string>()})}));
        }
        else if(client=="codex" && help.Contains("--config"))
        {
            foreach(var (name,exe) in Commands)
            {
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add($"mcp_servers.{name}.command={JsonSerializer.Serialize(exe)}");
                start.ArgumentList.Add("-c");
                start.ArgumentList.Add($"mcp_servers.{name}.args=[]");
            }
        }
        else throw new ScopeFailure("客户端缺少项目 MCP 参数，请更新客户端或在项目资源中调整分配。");
    }
}

public partial class Shell
{
    sealed record ResourceReview(ProjectWorkspace Project,ResourceLaunch Plan,TaskCompletionSource<LaunchState?> Choice);
    ResourceReview? launchReview;
    internal TimeSpan ResourceReviewTimeout {get;set;}=TimeSpan.FromMinutes(2);

    async Task<LaunchState?> ConfirmResources(ProjectWorkspace project,ResourceLaunch plan)
    {
        if(!plan.NeedsReview)return null;
        if(HideProjects || page!="项目" || CurrentProject!=project)return LaunchState.ResourcesInterrupted;
        var review=new ResourceReview(project,plan,new(TaskCreationOptions.RunContinuationsAsynchronously));
        launchReview=review;
        RefreshProjects();
        try {return await review.Choice.Task.WaitAsync(ResourceReviewTimeout);}
        catch(TimeoutException){return LaunchState.ResourcesTimeout;}
        finally {launchReview=null;}
    }

    void ResourceLaunchPanel(ResourceReview review)
    {
        if(HideProjects || review.Choice.Task.IsCompleted)
        {
            Add(Frame(Txt("资源确认已中止，请显示项目后重新核对。")));
            return;
        }
        var plan=review.Plan;
        var panel=Card("核对本次项目资源 · "+review.Project.ClientName,Btn("取消",()=>review.Choice.TrySetResult(LaunchState.ResourcesCancelled),"link"));
        if(plan.Commands.Count>0)
        {
            panel.Children.Add(Txt("仅本次把以下本机 MCP 程序交给客户端。程序可以读写项目文件、访问网络和发送工具数据，可能产生额外费用。关闭会话后可在项目资源中停用。"));
            foreach(var (name,exe) in plan.Commands)panel.Children.Add(Txt(name+" · "+exe,13,"Blue"));
        }
        foreach(var item in plan.Skipped)panel.Children.Add(Txt("本次跳过可选资源 · "+item));
        panel.Children.Add(Btn(plan.Skipped.Count>0?"跳过可选并继续":"确认启动资源",()=>review.Choice.TrySetResult(null),"primary"));
    }
}
