namespace Mobius;

public partial class Shell
{
    sealed record RequirementEdit(ProjectWorkspace Project,TaskTool Previous,TaskTool Next,bool WasTest,bool Test,bool Observe=false);
    ProjectWorkspace? observeNextTool;
    RequirementEdit? requirementEdit;
    sealed record ToolChoice(ProjectWorkspace Project,LaunchChoice Launch,TaskTool Requirement,RequestEvidence? Retry=null);
    ToolChoice? choosingTool,repairingTool,permissionReturn;

    async Task<ProjectTools?> InspectTaskTool(ProjectWorkspace project)
    {
        ProjectTools? assigned;
        try {assigned=await Task.Run(()=>ProjectTools.Inspect(project,Projects));}
        catch(DirectoryNotFoundException) when(!Directory.Exists(project.Root)){throw;}
        catch(Exception){assigned=null;}
        if(loginAttempt!=null && editingAccount==project && !HideProjects && assigned is not {Missing:false,Node:not null})
        {
            projectMessage="Context7 依赖待核对 · 正在等待账号核对。";
            RefreshProjects();
        }
        return assigned;
    }

    async Task<bool> CheckTaskTool(ToolChoice choice,Guid? copyId,ProjectTools? assigned)
    {
        var project=choice.Project;
        projectMessage="正在检查 Context7 的分配和本机依赖…";
        RefreshProjects();
        try
        {
            if(choice.Requirement==TaskTool.Optional && copyId!=null &&
                !(Projects.Allows(project,ProjectPermission.StartTool) && Projects.Allows(project,ProjectPermission.ExternalSend)))
            {
                choosingTool=choice;
                projectMessage="";
                return false;
            }
            if(assigned is {Node:not null} && copyId!=null && project.Client=="codex")
            {
                var copy=await Task.Run(()=>Projects.CheckedTool(project,assigned));
                if(copy==null || copy.Id!=copyId)throw new InvalidDataException();
                CloseToolCheck();
                toolProject=project;
                tool=assigned;
                installed=copy;
                repairingTool=choice;
                projectMessage="";
                ReviewToolLaunch(project,assigned,copy);
                return false;
            }
            if(assigned is {Missing:false,Node:not null,ProjectOnly:false})return true;
        }
        catch(DirectoryNotFoundException) when(!Directory.Exists(project.Root)){throw;}
        catch(Exception){ /* Reopen the tool check to display the specific repair or permission failure. */ }
        projectMessage="";
        if(choice.Requirement==TaskTool.Optional)choosingTool=choice;
        else OpenRequiredTool(choice);
        return false;
    }

    void OpenRequiredTool(ToolChoice choice)
    {
        OpenToolCheck(choice.Project);
        repairingTool=choice;
    }

    void EditRequirements(ProjectWorkspace project)
    {
        CloseAccount();
        try
        {
            var previous=Projects.TaskRequirement(project);
            var test=Projects.TestGoal(project);
            requirementEdit=new(project,previous,previous,test,test,observeNextTool==project);
            projectMessage="";
        }
        catch(Exception){projectMessage="无法读取任务要求，请核对项目与加密存储。";}
        RefreshProjects();
    }

    void RequirementsPanel(StackPanel panel,RequirementEdit edit)
    {
        panel.Children.Add(Txt("任务要求 · "+edit.Project.ClientName+" · Context7",15,"Ink",true));
        panel.Children.Add(Txt("仅应用于本项目后续启动。必需工具须核对任务中的实际调用结果，可选工具可显式跳过。",13,"Muted"));
        var choices=Row();
        foreach(var value in Enum.GetValues<TaskTool>())
            choices.Children.Add(Btn(ProjectEnvironment.RequirementName(value),()=> {
                if(requirementEdit!=edit)return;
                requirementEdit=edit with {Next=value};
                RefreshProjects();
            },edit.Next==value?"soft":"link"));
        panel.Children.Add(choices);
        if(edit.Project.Client=="claude" && edit.Next==TaskTool.Required)
        {
            panel.Children.Add(Txt("仅下次启动 · 首条完整回复后 5 分钟内，本机网关匹配 Context7 调用标识和客户端返回状态，仅保存脱敏状态与时间。可在任务卡停止。",12,"Muted"));
            panel.Children.Add(Btn(edit.Observe?"取消下次核对":"仅下次核对工具",()=> {
                if(requirementEdit!=edit)return;
                requirementEdit=edit with {Observe=!edit.Observe};
                RefreshProjects();
            },edit.Observe?"soft":"link"));
        }
        Button Goal(string label,bool test)=>Btn(label,()=> {
            if(requirementEdit!=edit)return;
            requirementEdit=edit with {Test=test};
            RefreshProjects();
        },edit.Test==test?"soft":"link");
        panel.Children.Add(Row(Goal("人工验收",false),Goal("测试由失败转通过",true)));
        if(edit.Test)panel.Children.Add(Txt("首条请求自动核实后，可用 pytest 生成同一用例的失败和通过报告。缺少自动证据时，请在客户端核对后人工验收。",12,"Muted"));
        panel.Children.Add(Txt("Context7　"+ProjectEnvironment.RequirementName(edit.Previous)+" → "+ProjectEnvironment.RequirementName(edit.Next)));
        panel.Children.Add(Pair(Btn("取消",()=>{requirementEdit=null;RefreshProjects();},"link"),Btn("保存要求",()=> {
            if(requirementEdit!=edit)return;
            requirementEdit=null;
            try
            {
                Projects.SetTaskGoal(edit.Project,edit.Previous,edit.Next,edit.WasTest,edit.Test);
                if(edit.Observe && edit.Next==TaskTool.Required)observeNextTool=edit.Project;
                else if(observeNextTool==edit.Project)observeNextTool=null;
                projectMessage=observeNextTool==edit.Project?"已保存要求，仅下次启动核对 Context7 结果。":"已保存后续任务要求。";
            }
            catch(Exception){projectMessage="任务要求保存失败，请重新核对项目和本机权限。";}
            RefreshProjects();
        },"primary")));
    }

    void ToolChoicePanel(StackPanel panel,ToolChoice choice)
    {
        panel.Children.Add(Txt("Context7 · "+ProjectEnvironment.RequirementName(choice.Requirement),15,"Ink",true));
        panel.Children.Add(Txt("本次缺少已核实的工具。请检查资源分配和运行依赖。",13,"Muted"));
        var actions=Row(Btn("取消",()=>{choosingTool=null;RefreshProjects();},"link"));
        actions.Children.Add(Btn("跳过可选工具",()=> {
            if(choosingTool!=choice)return;
            choosingTool=null;
            confirmFreshSession=choice.Launch.Fresh?choice.Project:null;
            _=ContinueProjectAsync(choice.Project,choice.Launch,skipOptional:true,retry:choice.Retry);
        },"link"));
        panel.Children.Add(Pair(actions,Btn("检查工具",()=> {
            if(choosingTool!=choice)return;
            choosingTool=null;
            OpenRequiredTool(choice);
        },"primary")));
    }
}
