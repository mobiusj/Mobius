using System.Net.Http;
namespace Mobius;

public partial class Shell
{
    ProjectWorkspace? privacyProject;
    internal HttpMessageHandler? ProjectProbeReceiver {get;set;}

    static readonly HttpClient ProjectProbe=new(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false});
    CancellationTokenSource? runningProbe;
    string privacyStatus="";

    async Task Probe(ProjectWorkspace project,string site,bool confirm)
    {
        if(privacyProject!=project || runningProbe!=null)return;
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var status="";
        if(confirm)runningProbe=stop;
        try
        {
            var grants=Projects.Permissions(project);
            if(!grants.Contains(ProjectPermission.ActiveTest) || !grants.Contains(ProjectPermission.ExternalSend))
            {
                status="请先允许主动测试和外部发送。";
                return;
            }
            if(!confirm)
            {
                ReviewProjectData($"仅本次向 https://{site}/ 发送 HEAD 请求。站点可见出口 IP。请求为空，无登录信息，不跟随跳转。\n"+
                    "访问公开首页，使用网络流量，无模型额度消耗。发送后无法撤回。","确认发送",()=>_=Probe(project,site,true));
                return;
            }
            privacyStatus="正在连接…";
            RefreshProjects();
            using var request=new HttpRequestMessage(HttpMethod.Head,"https://"+site+"/");
            using var fixture=PreviewData?new HttpClient(ProjectProbeReceiver??throw new InvalidOperationException(),false):null;
            using var result=await (fixture??ProjectProbe).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            grants=Projects.Permissions(project);
            if(privacyProject!=project || project!=CurrentProject || !grants.Contains(ProjectPermission.ActiveTest) ||
                !grants.Contains(ProjectPermission.ExternalSend))return;
            try {Projects.UpdateDiagnostics(project,log=>log.Record((int)result.StatusCode));}
            catch(Exception)
            {
                status="已收到响应，诊断保存失败。请检查本机存储权限。";
                return;
            }
            status=$"{site} 返回 HTTP {(int)result.StatusCode}。账号权限和模型能力待验证。";
        }
        catch(OperationCanceledException){status="已取消或连接超时，可重新测试。";}
        catch(Exception){status="测试未完成，请返回项目核对权限和网络后重试。";}
        finally
        {
            if(!confirm || runningProbe==stop)
            {
                runningProbe=null;
                privacyStatus=status;
                RefreshProjects();
            }
        }
    }

    void ChangeAccess(ProjectWorkspace project,ProjectPermission permission,bool allowed)
    {
        try
        {
            Projects.SetPermission(project,permission,allowed);
            privacyStatus=allowed?"已允许。每次执行前仍需确认详情。":"已撤回。已完成的操作无法撤回。";
        }
        catch(Exception){privacyStatus="无法核实变更。请检查加密存储权限后重试。";}
        RefreshProjects();
    }

    void CloseProjectPrivacy()
    {
        var pending=runningProbe;
        runningProbe=null;
        pending?.Cancel();
        privacyStatus="";
        reviewData=null;
        privacyProject=null;
        permissionReturn=null;
    }

    void ProjectPrivacy(ProjectWorkspace project)
    {
        var panel=Card("项目数据权限",Btn("返回项目",()=> {
            var pending=permissionReturn;
            CloseProjectPrivacy();
            if(pending?.Project==project)OpenRequiredTool(pending);
            else RefreshProjects();
        },"link"));
        var site=project.Client=="claude"?"claude.ai":"chatgpt.com";
        var resources=data.Items?.Where(item=>item.Targets.Split(" · ").Contains(project.Client,StringComparer.OrdinalIgnoreCase))
            .Select(item=>item.Kind+" · "+item.Name).ToArray();
        string tools=resources switch {
            null=>"资源清单待核实",
            {Length:0}=>"暂无已分配工具",
            _ when HideProjects=>$"已隐藏 {resources.Length} 项",
            _=>string.Join("、",resources)
        };
        panel.Children.Add(Txt(HideProjects?"目录已隐藏":DirectoryLabel(project.Directory),13,"Ink",true));
        panel.Children.Add(Txt($"{project.Client} 已分配工具　{tools}。客户端实际读取和发送目标待验证。",12,"Muted"));
        panel.Children.Add(Txt("仅管理 Mobius 对此项目的操作。继续项目会将目录交给客户端，客户端沿用自身权限。",12,"Muted"));
        IReadOnlySet<ProjectPermission> permissions;
        try
        {
            permissions=Projects.Permissions(project);
            var bindings=Projects.LoadPrivate<ResourceState>(project,ProjectCatalog.MatrixKey)?.Items;
            if(bindings is {Count:>0})
            {
                var summary=HideProjects?"已隐藏名称":string.Join("、",bindings.Select(p=>p.Key+" · "+Requirement(p.Value.Need)));
                panel.Children.Add(Txt($"项目资源 {bindings.Count} 项 · {summary}",12,"Muted"));
            }
        }
        catch(Exception)
        {
            panel.Children.Add(Txt("项目已变更或读取失败，请返回项目重试。"));
            return;
        }
        if(privacyStatus.Length!=0)panel.Children.Add(Txt(privacyStatus,13,"Blue"));
        if(runningProbe!=null)
        {
            panel.Children.Add(Btn("停止测试",()=>runningProbe?.Cancel()));
            return;
        }
        if(ReviewData(panel,project))return;
        (ProjectPermission Kind,string Name,string Detail)[] choices=[
            (ProjectPermission.ActiveTest,"主动测试","允许额外探测。模型测试可能消耗额度。"),
            (ProjectPermission.ExternalSend,"外部发送","允许向当次确认的服务发送预览中的数据，发送后无法收回。"),
            (ProjectPermission.Install,"安装依赖","允许写入已确认的依赖，可能下载文件和运行安装脚本。"),
            (ProjectPermission.StartTool,"启动新工具","允许在本机启动所选程序，工具可能读写文件。")
        ];
        foreach(var (kind,name,detail) in choices)
        {
            bool allowed=permissions.Contains(kind);
            var action=allowed?Btn("撤回"+name,()=>ChangeAccess(project,kind,false),"link"):
                Btn("允许"+name,()=>ReviewProjectData($"仅对此项目允许{name}？可在此撤回后续许可。\n{detail}",
                    "确认允许",()=>ChangeAccess(project,kind,true)),"soft");
            panel.Children.Add(Line(name+(allowed?" · 已允许":" · 未允许"),detail,action));
        }
        panel.Children.Add(Line("公开测试目标　"+site,"只检查官网连接。",Btn("测试连接",()=>_=Probe(project,site,false))));
        DiagnosticsControls(panel,project);
        if(!HideProjects)panel.Children.Add(Line("移除本机记录","保留项目文件和独立保存的场景。",
            Btn("删除项目",()=> {
                if(ProjectClient.Live(project)!=null)
                {
                    privacyStatus="项目正在运行。请先保存进度，返回项目选择「停止项目」，等待退出后再删除。";
                    RefreshProjects();
                    return;
                }
                ProjectCatalog.RecoveryImpact impact;
                try {impact=Projects.ReviewRecovery(project);}
                catch(Exception)
                {
                    privacyStatus="无法核对恢复记录，请检查加密存储权限与版本后重试。";
                    RefreshProjects();
                    return;
                }
                var warning=impact.CanRecover?impact.Summary+"已应用的项目或共享配置仍会生效。取消后可返回项目，在恢复点或项目资源中先恢复。\n":"";
                ReviewProjectData(warning+"删除本机项目索引、许可、诊断、专用工具副本和关联记录？此操作无法撤回。项目文件、已导出文件和独立场景将保留。",
                    impact.CanRecover?"放弃恢复并删除":"确认删除",()=> {
                    if(HideProjects)throw new InvalidDataException();
                    Projects.Delete(project,impact);
                    ForgetRequest(project);
                    CloseProjectPrivacy();
                    if(lastOpened==project)lastOpened=null;
                    if(missingDirectory==project)missingDirectory=null;
                    choosingProject=false;
                    launchLabel="继续项目";
                    projectMessage="已删除本机项目记录。";
                });
            },"link")));
    }
}
