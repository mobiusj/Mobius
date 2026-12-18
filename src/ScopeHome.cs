namespace Mobius;

public partial class Shell
{
    ProjectWorkspace? scopeProject;
    ScopePlan? scopePlan;
    string scopeModel="",scopeMessage="";

    bool scopeFromScene,scopeUnbound;
    string? scopeEffort;

    void PreviewBoundScene(Scene scene,string? sharedClient=null)
    {
        if(openingProject || writing || loginAttempt!=null)return;
        try
        {
            var project=CurrentProject;
            if(project==null || !string.IsNullOrWhiteSpace(scene.Project) && !project.Root.Equals(Path.TrimEndingDirectorySeparator(scene.Project),StringComparison.OrdinalIgnoreCase))
            {
                Notify("请先在项目页选择或绑定这个目录，再按项目预览。");
                return;
            }
            var model=scene.State.Fields.GetValueOrDefault((sharedClient??project.Client)+".model","");
            if(sharedClient=="opencode" && (ProjectScope.ValidModel(model) || ProjectScope.ValidModel(model,"gemini")))model="mobius/"+model;
            var effort=scene.State.Fields.GetValueOrDefault("codex.effort");
            var hasEffort=sharedClient==null && project.Client=="codex" && effort is "none" or "minimal" or "low" or "medium" or "high" or "xhigh";
            var effortOnly=model.Length==0 && hasEffort;
            if(!effortOnly && !ProjectScope.ValidModel(model,sharedClient))
            {
                Notify("此场景缺少当前客户端的兼容模型，请在项目页选择对应项目和客户端。");
                return;
            }
            CloseScope();
            recoveryProject=null;
            CloseAccount();
            CloseProjectPrivacy();
            scopeProject=project;
            if(sharedClient!=null)scopePlan=new ProjectScope(Projects,IsolatedDirectory).PreviewShared(project,sharedClient,model);
            scopeModel=model;
            scopeFromScene=true;
            scopeUnbound=string.IsNullOrWhiteSpace(scene.Project);
            if(hasEffort)scopeEffort=effort;
            if(effortOnly)scopeMessage="旧场景仅含推理强度，请输入并核对本次模型。";
            Go("项目");
        }
        catch(Exception){CloseScope();Notify("无法核对场景，请检查客户端模型设置、目录绑定与本地项目索引。");}
    }

    void CloseScope()
    {
        scopeFromScene=scopeUnbound=false;
        scopeEffort=null;
        scopeProject=null;
        scopePlan=null;
        scopeMessage=scopeModel="";
    }

    void ScopeHome(ProjectWorkspace project)
    {
        if(HideProjects)
        {
            Add(Frame(Line("作用范围已隐藏","退出隐私模式后请重新预览。",Btn("返回项目",()=>{CloseScope();RefreshProjects();},"link"))));
            return;
        }
        static string Name(ProjectWorkspace p)=>p.Alias;
        if(scopePlan is {} expired && expired.Expires<=DateTimeOffset.UtcNow)
        {
            scopePlan=null;
            scopeMessage="确认已过期，请重新预览变更。";
        }
        var panel=Card("作用范围　/　"+(scopePlan?.ClientName??project.ClientName),Btn("取消",()=>{CloseScope();RefreshProjects();},"link"));
        if(scopeFromScene)panel.Children.Add(Txt((scopeUnbound?"项目待确认 · 本次选用 ":"本次选用 ")+Name(project)+
            "，请核对后确认。账号、工具和资源分配待另行确认。",13,"Muted"));
        if(scopePlan is {} plan)
        {
            var config=plan.Target.Config;
            var target=plan.Scope switch {ModelScope.Instance=>"独立实例",ModelScope.Project=>"项目级",_=>"全局配置"};
            var owner=plan.Owner switch {
                ""=>"未识别管理方",
                "管理方待核对"=>"管理方待核对",
                _=>plan.Owner+(plan.ProjectOwner?" 管理项目配置":" 管理共享配置")
            };
            panel.Children.Add(Txt($"{target} · {owner} · {plan.Expires.LocalDateTime:HH:mm:ss} 前有效",14,"Blue",true));
            var before=plan.Custom?"自定义（已隐藏）":config.Model switch {null=>"默认",""=>"空值",_=>config.Model};
            panel.Children.Add(Txt($"模型　{before} → {plan.Desired}"));
            if(plan.Effort!=null)
            {
                var old=config.Effort switch {null=>"默认",""=>"空值","none" or "minimal" or "low" or "medium" or "high" or "xhigh"=>config.Effort,_=>"自定义（已隐藏）"};
                panel.Children.Add(Txt($"推理强度　{old} → {plan.Effort}"));
            }
            if(plan.SharedClient!=null)panel.Children.Add(Txt("影响　"+plan.ClientName+" 的全部会话，恢复点保存在当前项目。"));
            else panel.Children.Add(Txt("影响　"+string.Join("、",plan.Affected.Select(Name))+(plan.Scope switch {
                ModelScope.Instance=>" · 关闭实例后失效，共享配置保留。",
                ModelScope.Project=>" · 项目目录与子目录中的会话。",
                _=>" 以及其他共用此配置的会话。"})));
            if(plan.Advice is {} choice)
            {
                var query=choice.Query;
                var login=query.Account==null?"登录待核实":"固定账号 · "+query.Account.Alias;
                panel.Children.Add(Txt($"固定供应商 · {query.Provider} · {login} · {query.Kind} {query.Minutes} 分钟",13,"Blue"));
                panel.Children.Add(Txt("启动前核对期望登录，可能连接官方服务。仅将模型交给客户端，实际接收方、模型资格与费用待核实。",12,"Muted"));
            }
            var buttons=plan.SharedClient==null && plan.Advice==null?Row(Btn("沿用当前配置",()=>Launch(true),"soft")):Row();
            void Launch(bool keep)
            {
                if(scopePlan!=plan)return;
                CloseScope();
                advisor=null;
                _=ContinueProjectAsync(project,new(Plan:plan,Keep:keep));
            }
            if(plan.Running.Length>0)
            {
                panel.Children.Add(Txt("运行中　"+string.Join("、",plan.Running.Select(Name))+" · 关闭会话后可重新核对。",13,"Blue"));
                buttons.Children.Add(Btn("等待",()=> {
                    scopePlan=null;
                    scopeMessage="等待会话结束 · 关闭后请重新核对。";
                    RefreshProjects();
                },"link"));
            }
            else if(plan.Custom && plan.Scope!=ModelScope.Instance)
                panel.Children.Add(Txt("请先在客户端核对自定义模型，或沿用当前配置。",12,"Muted"));
            else if(plan.Peer && plan.ProjectOwner)
                panel.Children.Add(Txt("请在项目配置中核对接入地址与管理方，调整后重新预览，或沿用当前配置。",12,"Muted"));
            else if(plan.Peer)
            {
                panel.Children.Add(Txt("接管需要在 Agent 页核对接入差异，完成后请返回重新预览。",12,"Muted"));
                buttons.Children.Add(Btn("前往确认接管",()=>{CloseScope();Go("客户端模型");},"link"));
            }
            else if(plan.CanApply)
            {
                if(plan.Scope!=ModelScope.Instance)panel.Children.Add(Txt("变更前保存加密恢复点，仅修改上方预览的字段。请重开会话后在客户端核实。",12,"Muted"));
                if(scopeFromScene && plan.Scope!=ModelScope.Instance)buttons.Children.Add(Btn("确认应用",()=>_=LocalAction(async ()=> {
                    if(scopePlan!=plan || CurrentProject!=project)return;
                    try
                    {
                        var scope=new ProjectScope(Projects,IsolatedDirectory,ScopeEvent);
                        await Task.Run(()=>scope.Commit(plan,false,default,()=>RequireExpectedAccount(project)));
                        projectMessage="配置已回读 · 请重开会话核实。";
                        CloseScope();
                    }
                    catch(AccountMismatch){CloseScope();}
                    catch(ScopeFailure failure){projectMessage=failure.Message;CloseScope();}
                    catch(Exception){CloseScope();projectMessage="配置或客户端已变化，请重新预览。";}
                    RefreshProjects();
                }),"soft"));
                if(plan.SharedClient==null)buttons.Children.Add(Btn("确认应用并启动",()=>Launch(false),"primary"));
            }
            panel.Children.Add(buttons);
        }
        else
        {
            var model=new TextBox {Text=scopeModel,MaxLength=64,Padding=new Thickness(8,5,8,5)};
            System.Windows.Automation.AutomationProperties.SetName(model,"模型标识");
            model.TextChanged+=(_,_)=>scopeModel=model.Text;
            panel.Children.Add(Txt(Name(project)+"　·　输入希望本次使用的模型标识",13,"Muted"));
            panel.Children.Add(Pair(model,Btn(scopeMessage.StartsWith("等待")?"重新核对":"预览变更",()=>_=LocalAction(async ()=> {
                try
                {
                    var scope=new ProjectScope(Projects,IsolatedDirectory);
                    if(!ProjectScope.ValidModel(scopeModel.Trim()))scopeMessage=project.Client=="claude"?"请输入公开模型标识，如 sonnet。":"请输入公开模型标识，如 gpt-5。";
                    else
                    {
                        scopePlan=await Task.Run(()=>scope.Preview(project,scopeModel.Trim()));
                        if(scopePlan.Scope!=ModelScope.Instance)scopePlan=scopePlan with {Effort=scopeEffort};
                        scopeMessage=scopeEffort!=null && scopePlan.Scope==ModelScope.Instance?"独立实例仅传递模型，推理强度待确认。":"";
                    }
                }
                catch(Exception){scopeMessage="无法读取配置，请核对格式、客户端、项目目录与访问权限。";}
                RefreshProjects();
            }),"primary")));
        }
        if(scopeMessage!="")panel.Children.Add(Txt(scopeMessage,13,"Blue"));
    }
}
