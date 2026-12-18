using System.Globalization;
namespace Mobius;

public partial class Shell
{
    ProjectWorkspace? rankingProject;
    TaskKind rankingKind;
    RankMetric rankingMetric;
    int ratingPage;
    sealed class RatingDraft(ModelTask task,TaskKind kind)
    {
        internal ModelTask Task=task;
        internal TaskKind Kind=task.Kind??kind;
        internal int Stars=task.Stars??0;
        internal string Cost=task.CostUsd?.ToString(CultureInfo.InvariantCulture)??"";
        internal string? Deleting;
    }
    RatingDraft? editingRating;
    string rankingStatus="";
    Button? rankingLink;

    readonly HashSet<ProjectWorkspace> unsavedRatings=[];

    void CaptureRating(ProjectWorkspace project,ProjectBaseline receipt)
    {
        if(CurrentRequest(project) is not {} request)return;
        try
        {
            Projects.RecordModelTask(project,request,receipt);
            unsavedRatings.Remove(project);
        }
        catch(Exception){unsavedRatings.Add(project);}
    }

    Button RankingButton(ProjectWorkspace project)
    {
        rankingLink=Btn("个人模型榜",()=> {
            rankingProject=project;
            ratingPage=0;
            editingRating=null;
            scroll.ScrollToHome();
            RefreshProjects();
        },"link");
        return rankingLink;
    }

    void ModelRanking()
    {
        var back=Btn("返回项目",()=> {
            rankingProject=null;
            rankingStatus="";
            editingRating=null;
            scroll.ScrollToHome();
            RefreshProjects();
            rankingLink?.Focus();
        },"link");
        var panel=Card("个人模型榜",back);
        if(editingRating==null)back.Loaded+=(_,_)=>back.Focus();
        if(HideProjects)
        {
            panel.Children.Add(Txt("模型榜及评价已隐藏，退出隐私模式后可重新查看。",13,"Muted"));
            return;
        }
        if(rankingStatus.Length>0)panel.Children.Add(Txt(rankingStatus,13,"Blue"));
        if(editingRating is {} current)
        {
            RatingForm(panel,current);
            return;
        }
        var project=rankingProject!;
        ModelTask[] history;
        string? fixedModel;
        try
        {
            history=Projects.ModelHistory();
            fixedModel=Projects.FixedModel(project);
        }
        catch(Exception)
        {
            panel.Children.Add(Line("读取评价失败","检查加密存储权限后重试。",Btn("重试",RefreshProjects)));
            return;
        }
        panel.Children.Add(Txt("近 30 天 · 本机所有项目 · 每个模型至少 5 项同类任务入榜",12,"Muted"));
        var tabs=new WrapPanel {Margin=new Thickness(0,8,0,8)};
        foreach(var kind in Enum.GetValues<TaskKind>())
            tabs.Children.Add(Btn(kind.ToString(),()=> {rankingKind=kind;ratingPage=0;RefreshProjects();},rankingKind==kind?"primary":"link"));
        panel.Children.Add(tabs);
        var order=Row();
        foreach(var (label,metric) in new[]{("质量",RankMetric.Quality),("速度",RankMetric.Speed),("成本",RankMetric.Cost)})
            order.Children.Add(Btn(label,()=> {rankingMetric=metric;RefreshProjects();},rankingMetric==metric?"soft":"link"));
        panel.Children.Add(order);
        var rule=rankingMetric switch {
            RankMetric.Speed=>"按成功任务从打开到验收的平均总耗时升序，含重试。",
            RankMetric.Cost=>"按个人登记的平均任务成本升序，缺失金额跳过。",
            _=>"按成功率降序，同率时优先平均评分较高的模型。"
        };
        panel.Children.Add(Txt(rule,12,"Muted"));
        var summaries=ModelRank.Summarize(history,rankingKind);
        var ranked=ModelRank.Order(summaries,rankingMetric,fixedModel);
        void Pin(string? model)
        {
            if(rankingProject!=project || HideProjects || !panel.IsVisible)return;
            try
            {
                Projects.SetFixedModel(project,fixedModel,model);
                rankingStatus="";
            }
            catch(InvalidDataException){rankingStatus="项目偏好已变化，请重新选择。";}
            catch(Exception){rankingStatus="保存失败，请核对本机存储权限后重试。";}
            RefreshProjects();
        }
        if(!HideProjects && (ranked.Length>0 || fixedModel!=null))
        {
            panel.Children.Add(Txt("本项目榜单和任务助手并列时，优先固定模型，其次按最近成功排序。",12,"Muted"));
            var pins=new WrapPanel();
            if(fixedModel!=null)pins.Children.Add(Pair(Txt("已固定 · "+fixedModel),Btn("取消固定",()=>Pin(null),"link")));
            foreach(var rank in ranked.Where(r=>r.Model!=fixedModel && !r.Model.Contains("sk-")))
                pins.Children.Add(Btn("固定 "+rank.Model,()=>Pin(rank.Model),"link"));
            panel.Children.Add(pins);
        }
        if(summaries.Length==0)panel.Children.Add(Txt($"暂无{rankingKind}样本。继续项目后，可为已验收或请求失败且模型已知的任务分类。",13,"Muted"));
        for(int i=0;i<ranked.Length;i++)ShowRank(panel,ranked[i],$"第 {i+1} 名 · ");
        foreach(var item in summaries.Except(ranked))ShowRank(panel,item,"");
        var tasks=history.Where(t=>t.Kind==null || t.Kind==rankingKind).OrderBy(t=>t.Kind!=null).ToArray();
        if(tasks.Length==0)return;
        const int pageSize=8;
        ratingPage=Math.Min(ratingPage,(tasks.Length-1)/pageSize);
        var pager=Row();
        if(ratingPage>0)pager.Children.Add(Btn("上一页",()=> {ratingPage--;RefreshProjects();},"link"));
        if((ratingPage+1)*pageSize<tasks.Length)pager.Children.Add(Btn("下一页",()=> {ratingPage++;RefreshProjects();},"link"));
        var title=Txt($"任务记录 · {rankingKind}与待分类 · {tasks.Length} 项",14,"Ink",true);
        title.Margin=new Thickness(0,16,0,6);
        panel.Children.Add(Pair(title,pager));
        foreach(var task in tasks.Skip(ratingPage*pageSize).Take(pageSize))
        {
            var label=task.Kind?.ToString()??"待分类";
            var score=task.Stars==null?"未评分":$"{task.Stars} 分";
            var at=task.Finished.LocalDateTime;
            var projectTag=task.ProjectId.ToString("N")[..4];
            panel.Children.Add(Line($"{task.Model} · {label} · {score}",$"{at:MM-dd HH:mm:ss} · 项目 {projectTag} · {task.Outcome} · 尝试 {task.Attempt}",
                Btn(task.Kind==null?"分类评分":"编辑评价",()=> {
                    rankingStatus="";
                    if(HideProjects || !panel.IsVisible)return;
                    editingRating=new(task,rankingKind);
                    scroll.ScrollToHome();
                    RefreshProjects();
                },"link")));
        }
    }

    static void ShowRank(StackPanel panel,ModelRank model,string position)
    {
        var count=model.Count;
        var size=count<ModelRank.Minimum?$"数据不足 · {count}/{ModelRank.Minimum}":$"{count} 项";
        if(count>=ModelRank.Minimum && position=="")size+=" · 缺少此项数据";
        var grade=model.Stars==null?"未评分":$"{model.Stars:0.0} 分";
        var bill=model.CostUsd==null?"成本未知":$"USD {model.CostUsd:0.00####}";
        var duration=model.Seconds==null?"未知":$"{model.Seconds:0.00} 秒";
        var view=Frame(Stack(
            Pair(Txt($"{position}{model.Model} · {size}",14,"Ink",true),Txt($"成功率 {100*model.SuccessRate:0.#}%",14,"Blue",true)),
            Txt($"人工 {model.Manual} · 自动 {model.Automatic} · 失败 {count-model.Manual-model.Automatic}　{model.Earliest.LocalDateTime:MM-dd} 至 {model.Latest.LocalDateTime:MM-dd}",12,"Muted"),
            Txt($"平均总耗时 {duration} · 响应 {model.ResponseMs:0} ms"),
            Txt($"评分 {model.Rated}/{count} · {grade}　成本 {model.Priced}/{count} · {bill}")),"Soft",10,8);
        view.Margin=new Thickness(0,8,0,0);
        panel.Children.Add(view);
    }

    void RatingForm(StackPanel panel,RatingDraft draft)
    {
        var task=draft.Task;
        void Save(ModelTask? updated,string message)
        {
            if(HideProjects || !panel.IsVisible || editingRating!=draft)return;
            try
            {
                Projects.UpdateRating(task,updated);
                rankingKind=updated?.Kind??rankingKind;
                rankingStatus=message;
                editingRating=null;
            }
            catch(InvalidDataException)
            {
                rankingStatus="任务已变更，请核对最新结果后重新编辑。";
                editingRating=null;
            }
            catch(Exception){rankingStatus="保存失败，请核对本机存储权限后重试。";}
            RefreshProjects();
        }
        panel.Children.Add(Txt($"{task.Model} · {task.Outcome} · {task.Finished.LocalDateTime:MM-dd HH:mm:ss}",14,"Ink",true));
        if(draft.Deleting is {} deleting)
        {
            bool scoreOnly=deleting=="删除评分";
            panel.Children.Add(Txt(scoreOnly?"删除这项任务的个人评分？保留结果与成本。":"从个人模型榜删除整项任务及评分？此操作无法撤回。"));
            panel.Children.Add(Row(Btn("取消",()=>{draft.Deleting=null;RefreshProjects();},"link"),
                Btn("确认"+deleting,()=> {
                    if(draft.Deleting==deleting)Save(scoreOnly?task with {Stars=null}:null,scoreOnly?"已删除评分。":"已删除记录。");
                },"primary")));
            return;
        }
        var kind=Picker(Enum.GetNames<TaskKind>(),draft.Kind.ToString());
        kind.ToolTip="任务类型";
        kind.Loaded+=(_,_)=>kind.Focus();
        kind.SelectionChanged+=(_,_)=>draft.Kind=Enum.Parse<TaskKind>((string)kind.SelectedItem);
        var stars=Picker(["未评分","1 分","2 分","3 分","4 分","5 分"]);
        stars.SelectedIndex=draft.Stars;
        stars.ToolTip="个人评分";
        stars.SelectionChanged+=(_,_)=>draft.Stars=stars.SelectedIndex;
        var cost=new TextBox {Width=112,MaxLength=14,Text=draft.Cost,ToolTip="任务总成本（USD）",VerticalContentAlignment=VerticalAlignment.Center};
        cost.TextChanged+=(_,_)=>draft.Cost=cost.Text;
        panel.Children.Add(Row(Txt("任务类型　"),kind,Txt("　个人评分　"),stars));
        panel.Children.Add(Row(Txt("任务总成本（USD）　"),cost));
        panel.Children.Add(Txt("评分与成本选填。按账单填写含重试的总额，未知请留空。",12,"Muted"));
        var warning=Txt("",13,"Blue");
        panel.Children.Add(warning);
        var actions=new WrapPanel();
        actions.Children.Add(Btn("保存评价",()=> {
            if(draft.Deleting!=null)return;
            decimal? amount=null;
            if(!string.IsNullOrWhiteSpace(draft.Cost))
            {
                if(!decimal.TryParse(draft.Cost.Trim(),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value) ||
                    value>1000000 || decimal.Round(value,6)!=value)
                {
                    warning.Text="请输入 0 至 1000000 美元的金额，最多六位小数。";
                    cost.Focus();
                    return;
                }
                amount=value;
            }
            Save(task with {Kind=draft.Kind,Stars=draft.Stars==0?null:draft.Stars,CostUsd=amount},"已保存评价。");
        },"primary"));
        actions.Children.Add(Btn("取消",()=> {editingRating=null;rankingStatus="";RefreshProjects();},"link"));
        if(task.Stars!=null)actions.Children.Add(Btn("删除评分",()=> {draft.Deleting="删除评分";RefreshProjects();},"link"));
        actions.Children.Add(Btn("删除记录",()=> {draft.Deleting="删除记录";RefreshProjects();},"link"));
        panel.Children.Add(actions);
    }
}
