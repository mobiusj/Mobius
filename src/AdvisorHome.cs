using System.Globalization;

namespace Mobius;

public partial class Shell
{
    sealed class AdvisorDraft(ProjectWorkspace project,AccountBinding? account)
    {
        internal ProjectWorkspace Project=project;
        internal AccountBinding? Account=account;
        internal string Minutes="60";
        internal TaskKind Kind;
        internal RankMetric Metric;
        internal string Budget="";
        internal string Manual="";
        internal Advice? Result;
        internal string Error="";
    }
    AdvisorDraft? advisor;
    Button? advisorLink;

    void ReturnToAdvisor(AdvisorChoice choice,string error)
    {
        var query=choice.Query;
        advisor=new(query.Project,query.Account) {
            Minutes=query.Minutes.ToString(),Kind=query.Kind,Metric=query.Metric,
            Budget=query.Budget?.ToString(CultureInfo.InvariantCulture)??"",Manual=choice.Manual?choice.Model:"",Error=error
        };
    }

    async Task<Advice> EvaluateAdvice(AdvisorQuery query)
    {
        var report=data;
        if(report.Port>0)
        {
            var fresh=new Report {Port=report.Port,Network=report.Network};
            await fresh.LoadSubscriptions();
            if(fresh.AccountError.Length>0 || fresh.QuotaError.Length>0 || report.Port!=data.Port)
                throw new ScopeFailure("钱包状态无法核对，请在账号页刷新后重试。");
            report=fresh;
        }
        return await Task.Run(()=>query.Evaluate(Projects,report,WalletFile,WalletNow(),IsolatedDirectory,preferredGroup));
    }

    async Task RecheckAdvice(AdvisorChoice choice)=>choice.Check(await EvaluateAdvice(choice.Query));

    Button AdvisorButton(ProjectWorkspace project)
    {
        advisorLink=Btn("任务助手",()=> {
            if(HideProjects || page!="项目" || CurrentProject!=project)return;
            timelineProject=null;
            CloseAccount();
            try {advisor=new(project,ProjectAccounts.Read(Projects,project).Selected);}
            catch(Exception){projectMessage="无法核对项目账号，请检查本地存储权限后重试。";}
            scroll.ScrollToHome();
            RefreshProjects();
        },"link");
        return advisorLink;
    }

    void AdvisorHome(AdvisorDraft draft)
    {
        var panel=Card("任务助手",Btn("返回项目",()=> {
            advisor=null;
            RefreshProjects();
            advisorLink?.Focus();
        },"link"));
        var label=draft.Account==null?"账号未固定 · 请在项目账号设置期望账号":
            $"固定账号 · {draft.Account.Alias} · 上次核对 {draft.Account.CheckedAt.LocalDateTime:MM-dd HH:mm}";
        var provider=draft.Project.Client=="claude"?"Anthropic":"OpenAI";
        panel.Children.Add(Txt(draft.Project.ClientName+" · 固定供应商 · "+provider+" · "+label,13,"Ink",true));
        var inputs=new WrapPanel();
        panel.Children.Add(inputs);
        var output=Stack();
        void Reset()
        {
            draft.Result=null;
            draft.Error="";
            output.Children.Clear();
        }
        void Input(string label,Control control)
        {
            control.ToolTip=label;
            System.Windows.Automation.AutomationProperties.SetName(control,label);
            var group=Stack(Txt(label,12,"Muted"),control);
            group.Margin=new Thickness(0,4,12,8);
            inputs.Children.Add(group);
        }
        var kind=Picker(Enum.GetNames<TaskKind>(),draft.Kind.ToString());
        kind.SelectionChanged+=(_,_)=>{draft.Kind=(TaskKind)kind.SelectedIndex;Reset();};
        Input("任务类型",kind);
        var preference=Picker(["质量","速度","节余"]);
        preference.SelectedIndex=(int)draft.Metric;
        preference.SelectionChanged+=(_,_)=>{draft.Metric=(RankMetric)preference.SelectedIndex;Reset();};
        Input("偏好",preference);
        var duration=new TextBox {Text=draft.Minutes,Width=110,MaxLength=6,Padding=new Thickness(7,5,7,5)};
        duration.TextChanged+=(_,_)=>{draft.Minutes=duration.Text;Reset();};
        Input("预计时长（分钟）",duration);
        var budget=new TextBox {Text=draft.Budget,Width=120,MaxLength=14,Padding=new Thickness(7,5,7,5)};
        budget.TextChanged+=(_,_)=>{draft.Budget=budget.Text;Reset();};
        Input("预算上限（USD）",budget);
        panel.Children.Add(Txt("近 30 天 · 本机同类任务，至少 5 项入榜。预算留空不限，按登记的平均成本估计，实际费用待核实。",12,"Muted"));
        void Review(string? selected=null,bool manual=false)=>_=LocalAction(async ()=> {
            if(advisor!=draft || scopePlan!=null)return;
            var previous=draft.Result;
            Reset();
            if(!int.TryParse(draft.Minutes,out int minutes) || minutes<=0)
            {
                output.Children.Add(Txt("请输入正整数分钟。"));
                duration.Focus();
                return;
            }
            decimal? amount=null;
            if(!string.IsNullOrWhiteSpace(draft.Budget))
            {
                if(!decimal.TryParse(draft.Budget.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value) ||
                    value>1000000 || decimal.Round(value,6)!=value)
                {
                    output.Children.Add(Txt("请输入 0 至 1000000 美元，最多六位小数。"));
                    budget.Focus();
                    return;
                }
                amount=value;
            }
            var query=new AdvisorQuery(draft.Project,draft.Kind,draft.Metric,amount,minutes,draft.Account);
            output.Children.Add(Txt("正在核对本机记录…"));
            try
            {
                var result=await EvaluateAdvice(query);
                draft.Result=result;
                if(selected!=null)
                {
                    var choice=new AdvisorChoice(query,selected,manual,(manual?result:previous)?.Find(selected)?.Rank);
                    choice.Check(result);
                    var scope=new ProjectScope(Projects,IsolatedDirectory);
                    var plan=await Task.Run(()=>scope.Preview(draft.Project,selected));
                    if(plan.Owner!="")throw new ScopeFailure("客户端接入由网关或其他供应商管理，无法保证固定账号与服务。请先核对客户端接入。");
                    if(!plan.CanApply)throw new ScopeFailure("当前配置无法安全应用，请核对作用范围与运行中的会话。");
                    if(advisor==draft && CurrentProject==draft.Project && page=="项目" && !HideProjects)
                    {
                        CloseScope();
                        scopeProject=draft.Project;
                        scopePlan=plan with {Advice=choice};
                        scroll.ScrollToHome();
                    }
                }
            }
            catch(ScopeFailure failure){draft.Error=failure.Message;}
            catch(Exception){draft.Error="无法核对项目记录，请检查存储权限后重试。";}
            if(advisor==draft)RefreshProjects();
        });
        var manualModel=new TextBox {Text=draft.Manual,MaxLength=48,Width=142,Padding=new Thickness(7,5,7,5)};
        manualModel.TextChanged+=(_,_)=>draft.Manual=manualModel.Text;
        Input("手选模型",manualModel);
        panel.Children.Add(Row(Btn("查看方案",()=>Review(),"primary"),Btn("预览手选",()=>Review(draft.Manual.Trim(),true),"link")));
        panel.Children.Add(output);
        if(draft.Error.Length>0)output.Children.Add(Txt(draft.Error,13,"Blue"));
        if(draft.Result is not {} result)return;
        var rule=draft.Metric switch {
            RankMetric.Speed=>"按成功任务平均总耗时从短到长排序",
            RankMetric.Cost=>"按已登记的任务平均成本从低到高排序",
            _=>"按成功率、平均评分从高到低排序"
        };
        output.Children.Add(Txt(rule+" · 并列时先看固定模型，再看最近成功时间",13,"Ink",true));
        output.Children.Add(Txt("待核实 · 当前登录、模型使用资格和实际费用",12,"Muted"));
        output.Children.Add(Txt(result.Evidence,13,"Blue"));
        if(result.Block!=null)output.Children.Add(Txt(result.Block,13,"Blue",true));
        int rank=0;
        foreach(var row in result.Rows.OrderBy(r=>r.Excluded!=null))
        {
            var title=row.Excluded!=null?"排除 · ":rank++==0?"推荐 · ":"备用 · ";
            FrameworkElement action=row.Excluded!=null?Txt(result.Block==null?row.Excluded:"已排除",12,"Muted"):
                Btn(rank==1?"预览推荐":"预览备用",()=>Review(row.Rank.Model),rank==1?"primary":"link");
            if(row.Excluded!=null)action.MaxWidth=144;
            output.Children.Add(Line(title+row.Rank.Model,row.Details,action));
        }
        if(rank==0)output.Children.Add(Txt("没有可推荐方案"+(result.Rows.Count==0?" · 暂无同类任务":"")+"，请核对条件或手选模型。"));
        var fixes=new WrapPanel();
        var project=draft.Project;
        void Link(string text,Action open)=>fixes.Children.Add(Btn(text,()=> {
            if(advisor!=draft)return;
            advisor=null;
            open();
            RefreshProjects();
        },"link"));
        if(result.Block!=null)
        {
            Link("数据权限",()=>privacyProject=project);
            Link("验证工具",()=>OpenToolCheck(project));
            Link("项目资源",()=>matrixProject=project);
        }
        Link("项目账号",()=>editingAccount=project);
        Link("线路比较",()=>Go("延迟测试"));
        output.Children.Add(fixes);
    }
}
