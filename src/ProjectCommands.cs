using System.Windows.Input;

namespace Mobius;

public partial class Shell
{
    TextBox? commandQuery;
    static string CommandAlias(ProjectWorkspace project)=>"项目 "+project.Id.ToString("N")[..6];

    (string Status,bool Return) ProjectStep(ProjectWorkspace project)
    {
        if(missingDirectory==project)return ("需重新定位",true);
        if(editingAccount==project)return ("核对账号",true);
        if(toolProject==project || choosingTool?.Project==project)return ("核对工具",true);
        var task=CurrentRequest(project);
        if(task==null || task.Cancelled)return (project.ClientName,false);
        if(task.Attempt==Projects.Baseline(project)?.Attempt)return ("任务已完成",false);
        if(task.Manual || task.Succeeded)return ("任务待验收",true);
        if(task.Reply!=null)return ("请求需核对",true);
        return (task.RequestId!=null?"已关联本次请求":"首条请求待验证",true);
    }

    readonly List<(string Action,string Key)> recentActions=[];

    void RememberAction(string action,string key)
    {
        if(HideProjects)return;
        recentActions.Remove((action,key));
        recentActions.Insert(0,(action,key));
        if(recentActions.Count>12)recentActions.RemoveAt(12);
    }

    async Task RunProjectCommand(ProjectWorkspace project,bool returnOnly=false)
    {
        if(DesktopBusy)return;
        try
        {
            if(!Projects.Recent.Contains(project))throw new InvalidDataException();
            if(editingProject || requirementEdit!=null || acceptingTask!=null || confirmFreshSession!=null ||
                assigningSession!=null || scopeProject!=null || advisor!=null || checkingReport!=null)
            {
                Restore("项目");
                Notify("请先完成或取消当前编辑。");
                return;
            }
            if(IsVisible && page!="项目")Go("项目");
            if(CurrentProject!=project)
            {
                await LocalAction(async ()=> {
                    await Task.Run(()=>Projects.Select(project));
                    LeaveProjectPage();
                    EditProject(false);
                });
                if(CurrentProject!=project)throw new InvalidDataException();
            }
            if(returnOnly || ProjectStep(project).Return || privacyProject!=null || recoveryProject!=null ||
                interruption!=null || repair!=null || matrixProject!=null || confirmStop!=null)
            {
                Restore("项目");
                return;
            }
            var previous=CurrentRequest(project)?.Attempt;
            await ContinueProjectAsync(project,fromPanel:true);
            if(CurrentRequest(project)?.Attempt==previous && !quitting && (!IsVisible || page=="项目"))Restore("项目");
        }
        catch(Exception){Reveal();Notify("项目已变更或读取失败，请在项目页核对后重试。");}
    }

    sealed record QuickCommand(string Label,string Match,string Target,string Filter="",string Action="",string Key="",ProjectWorkspace? Project=null);

    IEnumerable<QuickCommand> CommandTargets(IReadOnlyList<ProjectWorkspace> recent)
    {
        foreach(var project in recent)
            yield return new(CommandAlias(project),project.Alias+" "+project.ClientName,"项目","","继续项目",project.Id.ToString("N"),project);
        foreach(var (title,page) in SearchTargets())yield return new(title,title+page,page);
        int i=0;
        foreach(var item in data.Items??[])yield return new($"资源 {++i}",item.Name+" 资源"+item.Kind,"资源库",item.Name,"查看资源",item.Name);
        i=0;
        foreach(var item in data.Subscriptions??[])
            yield return new($"账号 {++i}",$"{item.Mask} 账号 订阅 {item.Name} {item.Provider}","账号",item.Reference??"","查看账号",item.Reference??"");
        i=0;
        foreach(var item in data.Stats?.Models??[])
            yield return new($"模型 {++i}",item.Name+" 模型","用量",item.Name,"查看模型",item.Name);
        i=0;
        if(!PreviewData || IsolatedDirectory!=null)
            foreach(var (name,target) in SceneSearch())yield return new($"场景 {++i}",name+" 场景",target,name,"查看场景",name);
    }

    void ProjectCommands(Window popup,StackPanel content)
    {
        content.Children.Add(Txt("最近项目",14,"Ink",true));
        var recent=PreviewData && IsolatedDirectory==null?[]:Projects.Recent;
        var query=new TextBox {Tag=HideProjects?"搜索页面、私密项目编号或客户端":"搜索设置、项目、账号、模型或资源",MinHeight=36,MaxLength=128};
        System.Windows.Automation.AutomationProperties.SetName(query,(string)query.Tag);
        commandQuery=query;
        var results=Stack();

        var targets = HideProjects ? SearchTargets().Select(t => new QuickCommand(t.Name, t.Name + t.Target, t.Target)).ToArray() : CommandTargets(recent).ToArray();
        var history=recentActions.Select(entry=>targets.FirstOrDefault(c=>c.Action==entry.Action && c.Key==entry.Key)).OfType<QuickCommand>().ToArray();
        var actions=new List<Button>();
        void Filter()
        {
            results.Children.Clear();
            actions.Clear();
            var term=query.Text.Trim();
            var exact = destinations.FirstOrDefault(area => area.Title.Equals(term, StringComparison.OrdinalIgnoreCase));
            if (exact != null) AddCommand(new QuickCommand(exact.Title, exact.Title, exact.Tabs[0].Key), exact.Title);
            int number=0;
            foreach(var project in recent)
            {
                var alias=HideProjects?"私密项目 "+(++number):CommandAlias(project);
                if(!(alias+project.ClientName+(HideProjects?"":project.Alias)).Contains(term,StringComparison.OrdinalIgnoreCase))continue;
                var step=ProjectStep(project);
                var resume=Btn(step.Return?"回到任务":"继续项目",()=> {
                    if(!popup.IsVisible || DesktopBusy)return;
                    popup.Close();
                    _=RunProjectCommand(project);
                },actions.Count==0?"primary":"link");
                results.Children.Add(Line(alias,step.Status,resume));
                actions.Add(resume);
                if(actions.Count>=12)break;
            }
            void AddCommand(QuickCommand command,string label)
            {
                var button=Btn(label,()=> {
                    if(!popup.IsVisible || DesktopBusy || (HideProjects && command.Action.Length > 0))return;
                    if(command.Project is {} owner)
                    {
                        popup.Close();
                        _=RunProjectCommand(owner,returnOnly:true);
                        return;
                    }
                    if(command.Target=="账号")commandAccount=command.Action=="查看账号"?command.Filter:null;
                    if(command.Target=="用量")
                    {
                        usageSelection=null;
                        commandModel=command.Action=="查看模型"?command.Filter:null;
                    }
                    if(command.Target=="场景")sceneQuery=command.Filter;
                    if(command.Target=="资源库"){resourceKind="全部";resourceQuery=command.Filter;}
                    popup.Close();
                    Reveal();
                    Go(command.Target);
                    if(command.Key!="")RememberAction(command.Action,command.Key);
                },"link");
                button.HorizontalContentAlignment=HorizontalAlignment.Left;
                results.Children.Add(button);
                actions.Add(button);
            }
            if(term.Length>0)
            {
                foreach(var command in history)
                {
                    var label=$"最近动作 · {command.Action} · {command.Label}";
                    if((label+" "+command.Action+" "+command.Match).Contains(term,StringComparison.OrdinalIgnoreCase))AddCommand(command,label);
                }
                foreach(var command in targets)
                {
                    if(actions.Count>=24)break;
                    if(command.Project==null && (exact==null || command.Target!=exact.Tabs[0].Key) &&
                        command.Match.Contains(term,StringComparison.OrdinalIgnoreCase) && !history.Contains(command))
                        AddCommand(command,command.Label);
                }
            }
            if(recent.Count==0 && term.Length==0)results.Children.Add(Line("尚未添加项目","在项目页绑定工作目录",Btn("打开项目页",()=>Restore("项目"))));
            else if(actions.Count==0)results.Children.Add(Txt("没有匹配的命令"));
        }
        var search=Stack(query,results);
        content.Children.Add(search);
        search.PreviewKeyDown+=(_,e)=> {
            if(actions.Count==0)return;
            int index=actions.FindIndex(button=>button.IsKeyboardFocused);
            if(e.Key==Key.Enter && query.IsKeyboardFocused)actions[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else if(e.Key==Key.Down && index+1<actions.Count)actions[index+1].Focus();
            else if(e.Key==Key.Up && index==0)query.Focus();
            else if(e.Key==Key.Up && index>0)actions[index-1].Focus();
            else return;
            e.Handled=true;
        };
        void RefreshResults()
        {
            try {Filter();}
            catch(Exception)
            {
                actions.Clear();
                results.Children.Clear();
                results.Children.Add(Txt("暂时无法读取项目，请检查本机权限后刷新。"));
            }
        }
        query.TextChanged+=(_,_)=>RefreshResults();
        RefreshResults();
    }
}
