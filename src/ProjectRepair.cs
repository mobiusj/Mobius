namespace Mobius;

public partial class Shell
{
    sealed class Repair(ProjectWorkspace project,RequestEvidence? failure,string? expected,ProjectTools? dependency)
    {
        internal readonly ProjectWorkspace Project=project;
        internal readonly RequestEvidence? Failure=failure;
        internal readonly string? Expected=expected;
        internal readonly ProjectTools? Dependency=dependency;
        internal bool Checking;
        internal ProjectAttempt? Retest;
        internal string Outcome="未复测",Notice="";
        internal Dictionary<string,string>? Preview;
    }
    Repair? repair;
    Button? compareLink;

    Button CompareButton(ProjectWorkspace project,RequestEvidence? evidence=null,string? expected=null,ProjectTools? dependency=null)
    {
        compareLink=Btn("对比上次成功环境",()=> {
            if(expected!=null)resumeAfterLogin=null;
            repair=new(project,evidence,expected,dependency);
            scroll.ScrollToHome();
            RefreshProjects();
        },"link");
        compareLink.HorizontalAlignment=HorizontalAlignment.Left;
        return compareLink;
    }

    static bool ProviderTimeout(GatewayObservation.Reply? reply)=>
        reply is {Status:408 or 504,Truncated:false,Service:"OpenAI" or "Anthropic" or "Google"} &&
        reply.Spans?.LastOrDefault(s=>s.Kind=="try") is {} span && span.Status==reply.Status && span.Service==reply.Service;

    void RepairPreview(StackPanel panel,Repair item,Dictionary<string,string> fields)
    {
        string summary="Mobius · 故障诊断\n"+string.Join("\n",fields.Select(pair=>pair.Key+" · "+pair.Value));
        panel.Children.Add(Txt("以下为导出全文，可移除字段。仅保存到本机新文件。",13,"Muted"));
        panel.Children.Add(Frame(Txt(summary),"Soft",12));
        var remove=new WrapPanel();
        foreach(var name in fields.Keys)
            remove.Children.Add(Btn("移除"+name,()=> {
                if(repair!=item || item.Preview!=fields)return;
                item.Preview=new(fields);
                item.Preview.Remove(name);
                RefreshProjects();
            },"link"));
        panel.Children.Add(remove);
        var save=Btn("保存摘要",()=> {
            if(repair!=item || item.Preview!=fields || fields.Count==0)return;
            item.Preview=null;
            try {item.Notice=SaveSummary(summary,()=>repair==item && CurrentProject==item.Project);}
            catch(Exception){item.Notice="保存未完成，请检查目标目录、权限与项目状态后重试。";}
            RefreshProjects();
        },"primary");
        save.IsEnabled=fields.Count>0;
        panel.Children.Add(Pair(Btn("取消",()=>{item.Preview=null;RefreshProjects();},"link"),save));
    }

    async Task RecheckDependency(Repair item,ProjectTools original)
    {
        if(repair!=item || item.Checking)return;
        item.Checking=true;
        item.Notice="";
        RefreshProjects();
        try
        {
            var latest=await Task.Run(()=>ProjectTools.Inspect(item.Project,Projects));
            if(repair!=item || CurrentProject!=item.Project)return;
            if(latest==null || latest.Revision!=original.Revision)item.Outcome="无法验证";
            else
            {
                tool=latest;
                item.Outcome=(original.Node==null?latest.Node==null:latest.Missing)?"仍失败":"已修复";
            }
        }
        catch(Exception){item.Outcome="无法验证";}
        finally
        {
            item.Checking=false;
            if(repair==item)RefreshProjects();
        }
    }

    void RepairDependency(StackPanel panel,Repair item,ProjectTools dependency)
    {
        var name=dependency.Node==null?"Node.js":"npx";
        panel.Children.Add(Txt("Context7 · 缺少命令 "+name,15,"Ink",true));
        panel.Children.Add(Txt("从 nodejs.org 修复本机 Node.js 与 npm，检查 PATH。系统安装可能影响其他项目。也可返回验证工具查看项目专用副本方案。"));
        if(item.Checking){panel.Children.Add(Txt("正在检查命令…"));return;}
        string next=item.Outcome switch {
            "已修复"=>name+" 已找到，客户端识别与调用待验证。",
            "无法验证"=>"请返回验证工具核对当前分配和来源。",
            _=>"仅检查当前分配的 "+name+" 是否可用。"
        };
        panel.Children.Add(Txt(item.Outcome+" · "+next,13,"Blue",true));
        panel.Children.Add(Btn("复测依赖",()=>_=RecheckDependency(item,dependency),"primary"));
    }

    void RepairLogin(StackPanel panel,Repair item)
    {
        var project=item.Project;
        panel.Children.Add(Txt("授权失效 · 期望账号未登录",15,"Ink",true));
        panel.Children.Add(Txt("通过 "+project.ClientName+" 官方客户端核对登录，可能连接官方服务。授权会打开登录页并可能更换本机共享登录，影响同客户端项目。仅复测期望账号。"));
        if(loginAttempt is {} running)
        {
            panel.Children.Add(Line("正在等待官方客户端…","",Btn("取消授权",()=>running.Cancel(),"link")));
            return;
        }
        panel.Children.Add(Txt(item.Outcome+" · "+accountNote,13,"Blue",true));
        if(item.Outcome=="已修复")return;
        void Check(AccountAction action)
        {
            if(repair!=item || loginAttempt!=null)return;
            try
            {
                if(CurrentProject!=project || ProjectAccounts.Read(Projects,project).Expected!=item.Expected)throw new InvalidDataException();
                item.Outcome="无法验证";
                _=LoginAsync(project,action,check:item);
            }
            catch(Exception){accountNote="账号已变更，请返回项目重新检查。";RefreshProjects();}
        }
        panel.Children.Add(Row(Btn("官方授权并复测",()=>Check(AccountAction.Login),"primary"),Btn("复测登录",()=>Check(AccountAction.Check),"link")));
    }

    bool ShowRepair(ProjectWorkspace? selected)
    {
        if(repair is not {} item)return false;
        if(item.Project!=selected){repair=null;return false;}
        var back=Btn(item.Dependency!=null?"返回验证工具":item.Expected==null?"返回时间线":"返回项目",()=> {
            if(item.Expected!=null)CloseAccount();
            repair=null;
            scroll.ScrollToHome();
            RefreshProjects();
            compareLink?.Focus();
        },"link");
        var panel=Card(selected.ClientName+" · 环境差异与修复",back);
        back.Loaded+=(_,_)=>back.Focus();
        if(HideProjects)
        {
            panel.Children.Add(Txt("环境差异已隐藏，请退出隐私模式后重新预览。",13,"Muted"));
            return true;
        }
        if(item.Preview is {} fields)
        {
            RepairPreview(panel,item,fields);
            return true;
        }
        try
        {
            var baseline=Projects.Baseline(selected);
            string delta="无基线";
            if(baseline==null)panel.Children.Add(Txt("没有已验收的成功基线。",13,"Muted"));
            else
            {
                var environment=ProjectEnvironment.Read(Projects,selected,IsolatedDirectory,preferredGroup);
                var changes=baseline.Environment.Changes(environment,includeModel:false).ToArray();
                var source=baseline.Acceptance==SessionSource.Desktop?"人工验收":"自动验收";
                panel.Children.Add(Txt($"上次成功 · {baseline.Accepted.LocalDateTime:MM-dd HH:mm} · {source}",13,"Muted"));
                delta=changes.Length>0?string.Join(" · ",changes):"项目设置无变化";
                panel.Children.Add(Txt(changes.Length>0?string.Join(" · ",baseline.Environment.Changes(environment)):delta));
            }
            var failure=item.Failure;
            if(item.Dependency is {} dependency)
            {
                RepairDependency(panel,item,dependency);
                if(item.Checking)return true;
            }
            else if(item.Expected!=null)
            {
                RepairLogin(panel,item);
                if(loginAttempt!=null)return true;
            }
            else if(failure!=null && ProviderTimeout(failure.Reply))
            {
                panel.Children.Add(Frame(Stack(Txt($"供应商超时 · {failure.Reply!.Service} · HTTP {failure.Reply.Status}",15,"Ink",true),
                    Txt("仅核对本项目下次响应。请先核实工具操作，等待服务恢复后在同一会话手动重试，可能消耗额度。Mobius 不发送请求。")),"Soft",12));
                var current=CurrentRequest(selected);
                if(current==null || current.Attempt!=(item.Retest??failure.Attempt))
                    panel.Children.Add(Txt("无法验证 · 请在当前项目重新启动，核对同一服务的请求。"));
                else
                {
                    if(item.Retest!=null)
                    {
                        var result=current switch {
                            {Terminal:false} when observing.ContainsKey(selected) || current.Start!=null=>
                                ("等待响应","请在客户端手动重试并等待本次响应结束。"),
                            {Terminal:false}=>("无法验证","正在等待关联事件，网关观察不可用，请返回项目人工核对。"),
                            _ when current.Reply?.Service!=failure.Reply.Service=>("无法验证","未收到同一供应商的响应。"),
                            {Succeeded:true}=>("已修复","同一供应商已完整响应，请返回项目验收任务。"),
                            _=>("仍失败","请核对最新响应与已执行的操作后再试。")
                        };
                        item.Outcome=result.Item1;
                        panel.Children.Add(Txt(item.Outcome+" · "+result.Item2,14,"Blue",true));
                    }
                    if(current.Reply!=null && !current.Succeeded && !current.Cancelled)
                        panel.Children.Add(Btn("复测供应商响应",()=> {
                            if(repair!=item || !CanResume(selected,current))return;
                            item.Retest=current.Attempt with {Number=current.Attempt.Number+1};
                            RetryRequest(selected,current);
                        },"primary"));
                }
            }
            else if(failure?.Reply?.Status is 401 or 403)
                panel.Children.Add(Txt("访问被拒绝 · 登录状态待验证。排查顺序为返回项目核对登录、确认服务权限，再检查网关授权。"));
            else panel.Children.Add(Txt("无法验证 · 缺少故障归属证据。排查顺序为客户端与工具依赖、登录状态、本机网关、网络与服务状态。"));
            if(item.Notice.Length>0)panel.Children.Add(Txt(item.Notice,13,"Blue"));
            panel.Children.Add(Btn("预览诊断",()=> {
                if(repair!=item)return;
                item.Notice="";
                item.Preview=new(){["客户端"]=selected.ClientName,["设置差异"]=delta,["复测"]=item.Outcome};
                item.Preview["故障"]=item.Dependency!=null?"Context7 依赖缺失":item.Expected!=null?"登录失效":ProviderTimeout(failure?.Reply)?"上游响应超时":"归属待核对";
                if(failure?.Reply is {Status:>=100 and <=599} reply)
                {
                    item.Preview["HTTP"]=reply.Status.ToString();
                    item.Preview["供应商"]=GatewayObservation.PublicService(reply.Service);
                }
                RefreshProjects();
            },"link"));
        }
        catch(Exception){panel.Children.Add(Txt("无法核对项目记录，请返回后检查本机存储权限。"));}
        return true;
    }
}
