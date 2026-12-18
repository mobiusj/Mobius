namespace Mobius;

public partial class Shell
{
    ProjectWorkspace? recoveryProject;
    ProjectScope.Point? selectedPoint;
    string recoveryMessage="";

    void RecoveryButton(Panel options,ProjectWorkspace project)
    {
        try
        {
            var history=ProjectScope.History(Projects,project);
            if(history.Count==0)return;
            options.Children.Add(Btn(history.Any(p=>p.Pending)?"继续恢复":"恢复点",()=> {
                CloseAccount();
                selectedPoint=null;
                recoveryProject=project;
                recoveryMessage="";
                RefreshProjects();
            },"link"));
        }
        catch(Exception){options.Children.Add(Txt("恢复记录只读",12,"Muted"));}
    }

    void RecoveryHome(ProjectWorkspace project)
    {
        var scope=new ProjectScope(Projects,IsolatedDirectory);
        void Back()
        {
            recoveryMessage="";
            if(selectedPoint==null)recoveryProject=null;
            selectedPoint=null;
            RefreshProjects();
        }
        var backLabel=selectedPoint!=null?"取消":timelineProject==project?"返回时间线":"返回项目";
        var panel=Card("恢复点　/　"+ProjectScope.Name(selectedPoint?.Client??project.Client),Btn(backLabel,Back,"link"));
        if(recoveryMessage!="")panel.Children.Add(Txt(recoveryMessage,13,"Blue"));
        try
        {
            if(selectedPoint is not {} point)
            {
                foreach(var entry in ProjectScope.History(Projects,project).OrderByDescending(p=>p.Pending))
                {
                    var date=entry.Created==default?"旧版记录":entry.Created.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
                    var state=entry.Resolved?"已处理":!entry.Complete?"未完成 · 待核对":entry.Pending?"手动冲突 · 待核对":"已应用";
                    var details=ProjectScope.Name(entry.Client)+" · "+state+"　"+string.Join("、",entry.Fields.Select(f=>f.Label));
                    panel.Children.Add(Line(date,details,entry.Resolved && entry.Complete?Txt("已核对",12,"Muted"):Btn("预览恢复",()=> {
                        selectedPoint=entry;
                        recoveryMessage="";
                        RefreshProjects();
                    },"soft")));
                }
                return;
            }
            Button Confirm(string label,ScopePlan? preview,bool keep=false)=>Btn(label,()=>_=LocalAction(async ()=> {
                if(selectedPoint!=point)return;
                try
                {
                    bool done=await Task.Run(()=>scope.Restore(project,point,preview,keep));
                    selectedPoint=done?null:ProjectScope.History(Projects,project).Single(p=>p.Operation==point.Operation);
                    recoveryMessage=keep?"已保留外部值，恢复点已处理。":done?"恢复完成 · 已回读，请重开会话核实。":
                        "其他字段已回读，手动冲突仍待处理。";
                }
                catch(InvalidDataException){recoveryMessage="恢复未完成，配置或恢复点已变更。请重新预览并核对外部编辑。";}
                catch(Exception){recoveryMessage="恢复未完成，请重新核对变更、磁盘空间和访问权限后重试。";}
                RefreshProjects();
            }),"primary");
            ScopePlan plan;
            try
            {
                (point,plan)=scope.PreviewRestore(project,point);
                selectedPoint=point;
            }
            catch(ScopeFailure failure)
            {
                panel.Children.Add(Txt(failure.Message,13,"Blue"));
                return;
            }
            catch(Exception)
            {
                panel.Children.Add(Txt("无法核对管理方、目录或客户端。请检查配置后返回重试，或保留现值并结束此恢复点。",13,"Blue"));
                panel.Children.Add(Confirm("保留外部值",null,true));
                return;
            }
            if(!point.Complete)panel.Children.Add(Txt("上次操作中断 · 请核对各字段的当前值和可恢复项。",14,"Blue",true));
            panel.Children.Add(Txt((plan.Scope==ModelScope.Global?"共享配置":"项目配置")+" · 影响 "+
                (plan.SharedClient!=null?plan.ClientName+" 的全部会话":HideProjects?plan.Affected.Length+" 个项目":string.Join("、",plan.Affected.Select(p=>p.Alias))),14,"Blue",true));
            panel.Children.Add(Txt((plan.Running.Length>0?"检测到运行中的会话。":"")+"恢复后请重新打开客户端会话，核对模型和推理强度。",13,"Muted"));
            foreach(var field in point.Fields)
            {
                var before=field.Before switch {
                    null=>"移除新增字段",""=>"空值",
                    "none" or "minimal" or "low" or "medium" or "high" or "xhigh"=>field.Before,
                    _=>ProjectScope.ValidModel(field.Before,plan.SharedClient)?field.Before:"自定义（已隐藏）"
                };
                var detail=ProjectScope.State(field,plan.Target) switch {
                    ProjectScope.Step.Applied=>HideProjects?"可恢复":field.Desired+" → "+before,
                    ProjectScope.Step.Conflict=>"手动冲突 · 保留外部值",
                    _=>"无需写入"
                };
                panel.Children.Add(Txt(field.Label+"　"+detail));
            }
            var states=point.Fields.Select(f=>ProjectScope.State(f,plan.Target)).ToArray();
            if(states.Contains(ProjectScope.Step.Conflict) && !states.Contains(ProjectScope.Step.Applied))
                panel.Children.Add(Confirm("保留外部值",plan,true));
            else panel.Children.Add(Confirm("确认恢复",plan));
        }
        catch(Exception){panel.Children.Add(Txt("无法核对管理方、目录或客户端。请检查配置后返回重试。",13,"Blue"));}
    }
}
