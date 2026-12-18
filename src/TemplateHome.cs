namespace Mobius;

public partial class Shell
{
    readonly Dictionary<(Guid Project,string Key),string> templateMessages=new();
    readonly Dictionary<(Guid Project,string Key),ProjectResource> templateApprovals=new();
    void ClearTemplate()
    {
        templateRows=[];
        importedScene=null;
        templateMessages.Clear();
        templateApprovals.Clear();
    }

    ProjectResource[] ReadTemplateResources(ProjectWorkspace? project)
    {
        var rows=ProjectResource.Read();
        if(project?.Client!="codex")return rows;
        int index=Array.FindIndex(rows,row=>row.Context && row.Problem.Length==0);
        if(index<0)return rows;
        if(VerifiedCopy(project,rows[index]))rows[index]=rows[index] with {VerifiedCopyProject=project.Id};
        return rows;
    }

    bool VerifiedCopy(ProjectWorkspace project,ProjectResource row)
    {
        try {return Projects.RegisteredTool(project)?.Revision==row.Revision;}
        catch(Exception) {return false;}
    }

    async Task<bool> RecheckTemplateCopy(ProjectWorkspace project,ProjectResource row)
    {
        if(row.VerifiedCopyProject==null)return true;
        var preview=importedScene;
        bool verified=await Task.Run(()=>VerifiedCopy(project,row));
        if(!ReferenceEquals(preview,importedScene))return false;
        if(verified)return true;
        templateApprovals.Remove((project.Id,row.Key));
        templateMessages[(project.Id,row.Key)]="专用副本已变化，请重新核对来源并复测。";
        int index=Array.FindIndex(templateRows,r=>r.Key==row.Key && r.VerifiedCopyProject==project.Id);
        if(index>=0)templateRows[index]=templateRows[index] with {VerifiedCopyProject=null};
        if(page=="场景")Render();
        return false;
    }

    void TemplateSummary(ShareTemplate template)
    {
        var panel=Card("导入模板 · 本次预览",Btn("取消导入",()=> {ClearTemplate();Render();},"link"));
        panel.Children.Add(Txt(template.Version==1?"旧版 v1 · 名称仅作候选，需逐项确认来源。":"v2 · 线路沿用本机选择，工具默认停用。请逐项核对本机内容，安装与启动另行确认。"));
        var clients=template.Resources.SelectMany(item=>item.Agents).Concat(template.Preferences.Keys.Select(k=>k.Split('.')[0])).Distinct();
        foreach(var client in clients)
        {
            var name=ProjectScope.Name(client);
            if(client is not ("codex" or "claude"))
            {
                panel.Children.Add(Txt(name+" · 请在现有客户端入口核对配置和实际运行。"));
                continue;
            }
            try
            {
                _=client=="codex"?ProjectClient.Codex():ProjectClient.Claude();
                panel.Children.Add(Txt(name+" · 已定位程序，运行能力待验证。",12,"Muted"));
            }
            catch(Exception)
            {
                panel.Children.Add(Line("缺少 "+name,"请按官方指南安装 CLI 并检查 PATH。",Btn("复测客户端",Render,"link")));
            }
        }
        if(template.Preferences.Count>0)
        {
            panel.Children.Add(Txt(string.Join("、",template.Preferences.Select(p=>p.Key+" = "+p.Value))));
            panel.Children.Add(SceneActions(new("导入模板","",DateTimeOffset.Now,new(template.Preferences,[],[],""))));
        }

        ProjectWorkspace? project=null;
        try {project=CurrentProject;}
        catch(Exception){panel.Children.Add(Txt("请检查项目索引。"));}
        panel.Children.Add(Txt(project==null?"在项目页添加项目后返回这里核对分配。":
            project.ClientName+" · "+(HideProjects?"私密项目":DirectoryLabel(project.Directory)),13,"Blue",true));
        if(project!=null && !HideProjects)
        {
            var required=template.Resources.Where(i=>i.Agents.Contains(project.Client)).Select(i=>i.Kind+":"+i.Name).ToArray();
            if(required.Length>0 || template.Preferences.Keys.Any(k=>k.StartsWith(project.Client+".")))
            {
                var verify=Btn("验证首次任务",()=>{},"primary");
                verify.IsEnabled=required.All(key=>templateApprovals.ContainsKey((project.Id,key)));
                verify.Click+=async (_,_)=> {
                    if(!verify.IsVisible || !verify.IsEnabled || writing || openingProject)return;
                    verify.IsEnabled=false;
                    try
                    {
                        var state=await Task.Run(()=>Projects.Resources(project));
                        if(!verify.IsVisible || CurrentProject!=project || importedScene!=template || HideProjects)return;
                        if(required.Any(key=>state.Need(key)!=TaskTool.Required || state.Items[key].Revision!=templateApprovals.GetValueOrDefault((project.Id,key))?.Revision))
                        {
                            Notify("项目分配已变化，请重新核对来源。");
                            return;
                        }
                        foreach(var key in required.Where(ProjectResource.IsContext))
                            if(!await RecheckTemplateCopy(project,templateApprovals[(project.Id,key)]))return;
                        if(!verify.IsVisible || CurrentProject!=project || importedScene!=template || HideProjects)return;
                        CloseProjectPrivacy();
                        CloseAccount();
                        CloseScope();
                        recoveryProject=null;
                        timelineProject=null;
                        Go("项目");
                        await ContinueProjectAsync(project);
                    }
                    catch(Exception){Notify("请核对项目目录和读取权限后重试。");}
                    finally {verify.IsEnabled=true;}
                };
                panel.Children.Add(Txt("逐项确认当前客户端的必需资源后打开项目，模型偏好可另行预览。首条请求与任务结果将在项目页核验。",12,"Muted"));
                panel.Children.Add(verify);
            }
        }
        panel.Children.Add(Btn("补齐本机资源",()=>Go("本机资源"),"link"));
        var rows=templateRows.ToDictionary(x=>x.Key,StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<template.Resources.Length;i++)
        {
            var item=template.Resources[i];
            var key=item.Kind+":"+item.Name;
            var expected=template.Requirements?.Sources[i];
            var local=rows.GetValueOrDefault(key);
            if(local?.VerifiedCopyProject is {} owner && (owner!=project?.Id || !item.Agents.Contains("codex")))
                local=local with {VerifiedCopyProject=null};
            var source=TemplateSource.Describe(key,local);
            var reason=TemplateProblem(local,expected,source);
            var detail=Stack(Txt(key+" → "+string.Join("、",item.Agents.Select(ProjectScope.Name)),14,"Ink",true));
            if(expected!=null)detail.Children.Add(Txt("模板 · "+SourceDescription(expected),12,"Muted"));
            if(local!=null)detail.Children.Add(Txt("本机 · "+(source.Source==ProjectTools.Package?local.Review:SourceDescription(source)),12,"Muted"));
            var actions=new WrapPanel();
            actions.Children.Add(Btn("复测此项",()=>_=LocalAction(async ()=> {
                templateRows=await Task.Run(()=>ReadTemplateResources(project));
                if(project!=null)templateMessages.Remove((project.Id,key));
                if(project!=null)templateApprovals.Remove((project.Id,key));
                if(page=="场景")Render();
            }),"link"));
            if(reason.Length>0)detail.Children.Add(Txt(reason));
            else if(project!=null && item.Agents.Contains(project.Client) && local!=null && !HideProjects)
            {
                actions.Children.Add(Btn("核对来源",()=>_=LocalAction(()=>ReviewTemplateSource(project,local,detail,template)),"soft"));
            }
            else detail.Children.Add(Txt("请在项目页显示并选择对应项目。其他客户端请在资源分配中手动核对。"));
            if(project!=null && templateMessages.TryGetValue((project.Id,key),out var message))detail.Children.Add(Txt(message,13,"Blue",true));
            detail.Children.Add(actions);
            panel.Children.Add(Frame(detail,"Field",10));
        }
    }

    static string SourceDescription(TemplateSource source)=>source.Source switch {
        "unknown"=>"来源未核实 · 仅作候选",
        ProjectTools.Package when source.Version=="unknown"=>source.Source+" · 版本未锁定 · 需要 node、npm",
        "stdio"=>"本机程序 · SHA-256 "+source.SHA256,
        "skill"=>"技能正文 · SHA-256 "+source.SHA256,
        "agent"=>"子代理定义 · SHA-256 "+source.SHA256,
        _=>source.Source+"@"+source.Version+" · 需要 "+string.Join("、",source.Dependencies)
    };

    static string TemplateProblem(ProjectResource? local,TemplateSource? expected,TemplateSource actual)
    {
        if(local==null)return "缺失 · 请在资源管理添加可信版本后复测。";
        if(local.Problem.Length>0)return local.Problem;
        if(expected is {Source:ProjectTools.Package,Version:ProjectTools.Version} && actual.Version=="unknown")
            return $"请锁定 {expected.Source}@{expected.Version} 或在验证工具中修复专用副本后复测。";
        if(local.Key!=actual.Key || expected!=null && expected.Source!="unknown" &&
            (actual.Source!=expected.Source || actual.SHA256!=expected.SHA256 || expected.Version!="unknown" && actual.Version!=expected.Version))
            return "同名异源 · 分配已阻止，请核对本机版本后复测。";
        if(local.Kind=="MCP" && !local.Context && local.Command==null)return "缺失本机程序，请安装并检查 PATH 后复测。";
        return "";
    }

    async Task ReviewTemplateSource(ProjectWorkspace project,ProjectResource item,StackPanel detail,ShareTemplate template)
    {
        if(!detail.IsVisible || importedScene!=template || HideProjects)return;
        var (state,account,context)=await Task.Run(()=>(Projects.Resources(project),ProjectAccounts.Read(Projects,project).Expected,Projects.TaskRequirement(project)));
        if(!detail.IsVisible || CurrentProject!=project || HideProjects)return;
        var expires=DateTimeOffset.UtcNow.AddMinutes(2);
        detail.Children.Clear();
        detail.Children.Add(Txt($"{item.Key} · {Requirement(state.Need(item.Key))} → 必需 · 仅本项目",14,"Blue",true));
        detail.Children.Add(Txt(item.Kind=="MCP"?"仅保存引用。Context7 同步任务要求，依赖需在验证工具中检查。":
            "写入项目下的 "+(item.Kind=="技能"?(project.Client=="claude"?".claude":".agents")+"/skills 下的 SKILL.md，附件需另行核对":"."+project.Client+"/agents 下的子代理文件")+"，可能由版本控制收录。"));
        detail.Children.Add(Txt("新会话生效，可在项目资源撤销上次分配。请核对以下本机来源及内容。",12,"Muted"));
        var confirm=Btn("确认分配此项",()=>{},"primary");
        detail.Children.Add(Row(Btn("取消核对",Render,"link"),confirm));
        detail.Children.Add(Txt(item.Review));
        bool submitted=false;
        confirm.Click+=(_,_)=>_=LocalAction(async ()=> {
            if(!detail.IsVisible || importedScene!=template || HideProjects || submitted)return;
            submitted=true;
            confirm.IsEnabled=false;
            try
            {
                if(!await RecheckTemplateCopy(project,item) || !detail.IsVisible || importedScene!=template || HideProjects)return;
                var trusted=new Dictionary<string,string>{{item.Key,item.Revision}};
                var result=await Task.Run(()=>Projects.Assign(project,state,[item],trusted,new(){{item.Key,TaskTool.Required}},false,expires,account,context));
                if(result.Single().Error.Length==0)templateApprovals[(project.Id,item.Key)]=item;
                templateMessages[(project.Id,item.Key)]=result.Single().Error is {Length:>0} error?error:"已回读 · 必需 · 可在项目资源撤销";
            }
            catch(Exception){templateMessages[(project.Id,item.Key)]="分配中止 · 请检查来源、恢复点和读写权限后重新复测。";}
            if(page=="场景")Render();
        });
    }
}
