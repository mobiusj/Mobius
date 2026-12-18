namespace Mobius;

public partial class Shell
{
    ProjectWorkspace? timelineProject;
    (Guid Run,int Number)? selectedAttempt;
    Button? timelineLink;

    Button TimelineButton(ProjectWorkspace project)
    {
        timelineLink=Btn("请求时间线",()=> {
            if(CurrentProject!=project || page!="项目")return;
            selectedAttempt=null;
            timelineProject=project;
            scroll.ScrollToHome();
            RefreshProjects();
        },"link");
        timelineLink.HorizontalAlignment=HorizontalAlignment.Left;
        return timelineLink;
    }

    void ProjectTimeline(ProjectWorkspace project)
    {
        var back=Btn("返回项目",()=> {
            timelineProject=null;
            scroll.ScrollToHome();
            RefreshProjects();
            timelineLink?.Focus();
        },"link");
        var title=Txt("任务时间线",21,"Ink",true);
        Add(Pair(Stack(title,Txt((HideProjects?"私密项目":project.Alias)+"　/　"+project.ClientName,13,"Muted")),back));
        var panel=Stack();
        var main=Frame(panel,"Field",18,21);
        var actions=Stack(Txt("环境与恢复",17,"Ink",true));
        var sidePanel=Frame(actions,"Field",18,21);
        var layoutGrid=Columns(main,sidePanel,1.85);
        layoutGrid.RowDefinitions.Add(new());
        layoutGrid.RowDefinitions.Add(new());
        layoutGrid.SizeChanged+=(_,_)=> {
            bool narrow=layoutGrid.ActualWidth<750;
            Grid.SetColumn(sidePanel,narrow?0:1);
            Grid.SetRow(sidePanel,narrow?1:0);
            layoutGrid.ColumnDefinitions[1].Width=new GridLength(narrow?0:1,GridUnitType.Star);
            main.Margin=narrow?Gap():new Thickness(0,0,7,0);
            sidePanel.Margin=narrow?new Thickness(0):new Thickness(7,0,0,0);
        };
        Add(layoutGrid);
        var evidence=CurrentRequest(project);
        bool history=evidence==null;
        if(evidence==null)
        {
            try {evidence=Projects.RecoveryRequest(project);}
            catch(Exception){panel.Children.Add(Txt("读取失败，请返回项目重试。"));return;}
            if(evidence==null || evidence.Attempt.ProjectId!=project.Id || evidence.Attempt.Client!=project.Client)
            {
                panel.Children.Add(Txt("没有可核对的历史记录。"));
                return;
            }
        }
        var current=evidence.Attempt;
        var previous=evidence.Previous??[];
        var prior=selectedAttempt is {} choice && choice.Run==current.RunId?
            previous.FirstOrDefault(row=>row.Number==choice.Number):null;
        var tabs=new WrapPanel {Margin=Gap(10)};
        Button? activeTab=null;
        foreach(var number in previous.Select(row=>row.Number).Append(current.Number))
        {
            var active=(prior?.Number??current.Number)==number;
            var tab=Btn($"第 {number} 次尝试",()=> {
                selectedAttempt=(current.RunId,number);
                RefreshProjects();
            },active?"primary":"soft");
            if(active)activeTab=tab;
            System.Windows.Automation.AutomationProperties.SetName(tab,tab.Content+(active?"，已选中":""));
            tab.Margin=new Thickness(0,0,6,4);
            tabs.Children.Add(tab);
        }
        panel.Children.Add(tabs);
        if(selectedAttempt==null)back.Loaded+=(_,_)=>back.Focus();
        else if(activeTab!=null)activeTab.Loaded+=(_,_)=>activeTab.Focus();
        var time=prior==null?evidence.Opened:prior.Opened;
        panel.Children.Add(Txt((history?"上次核对 · 本机历史":prior==null?"当前尝试":"历史尝试 · 只读")+
            (time is {} at?$"　{at.LocalDateTime:yyyy-MM-dd HH:mm:ss}":""),12,"Muted"));
        if(prior!=null)
        {
            actions.Children.Add(Txt("历史尝试只保留结果摘要，请选择最新尝试核对环境和恢复操作。",13,"Muted"));
            var result=prior switch {
                {Interrupted:true}=>"人工报告中断",
                {Truncated:true}=>"响应样本已截断",
                {Status:200}=>"响应中断或结束未证实",
                {Status:429}=>"限流或额度不足",
                {Status:>=100 and <=599}=>$"请求失败 · HTTP {prior.Status}",
                _=>"回复状态未知"
            };
            panel.Children.Add(ProgressLine(result,false,prior.Actions,false,"未验收",false));
            panel.Children.Add(Txt(prior.Steps+" · 仅保留进度摘要",13,"Muted"));
            return;
        }
        var reply=evidence.Reply;
        ProjectBaseline? baseline;
        try {baseline=Projects.Baseline(project);}
        catch(Exception){panel.Children.Add(Txt("读取验收记录失败，请返回项目核对本机存储。"));return;}
        var accepted=baseline!=null && baseline.Attempt==current && baseline.RequestId==evidence.RequestId;
        var verifiedTool=accepted?baseline!.ToolResult:ToolSource(project,evidence);
        string toolState=verifiedTool switch {
            SessionSource.Desktop=>"人工核对工具",
            SessionSource.Native=>"Context7 成功",
            _ when ContextResult(evidence)?.ToolFailed==true=>"Context7 失败",
            _ when evidence.Tools.Any(t=>t.ToolFailed)=>"工具失败",
            _ when evidence.Tools.Any()=>"已返回结果",
            _ when launchedEnvironments.GetValueOrDefault(project)?.Requirement==TaskTool.Required=>"等待 Context7",
            _=>"暂无证据"
        };
        var acceptance=accepted?(baseline!.Acceptance==SessionSource.Desktop?"人工验收":"自动验收"):
            evidence.Cancelled || history || evidence.Interrupted?"未验收":
            failedTests.GetValueOrDefault(project)?.Attempt==current?"测试未通过":
            evidence.Manual || evidence.Succeeded?"任务待验收":"未验收";
        var state=evidence switch {
            {Cancelled:true} when evidence.Events.Last().Stage==SessionStage.Crashed=>"异常退出",
            {Cancelled:true}=>"已取消",
            {Interrupted:true}=>"人工报告中断",
            {Manual:true}=>"人工核对回复",
            {Succeeded:true}=>"已收到完整回复",
            {Reply:null} when history=>"结果未知",
            {Reply:null, Start:null}=>"待验证",
            {Reply:null}=>"等待响应结束",
            _=>reply?.Status==200?"响应中断":"请求失败"
        };
        panel.Children.Add(ProgressLine(state,!evidence.Cancelled && (evidence.Succeeded || evidence.Manual),
            toolState,verifiedTool!=null,acceptance,accepted));
        if(accepted)panel.Children.Add(Txt($"成功基线已更新　{baseline!.Accepted.LocalDateTime:MM-dd HH:mm}",13,"Success"));
        else if(evidence.Start==null && !evidence.Terminal)
            panel.Children.Add(Txt("直连或缺少证据，等待可归属的请求。",13,"Muted"));
        else if(evidence.Reply!=null && !evidence.Succeeded || evidence.Interrupted || evidence.Events.LastOrDefault()?.Stage==SessionStage.Crashed)
        {
            var issue=evidence.Failure;
            var code=reply?.Status is >=100 and <=599?$" · HTTP {reply.Status}":"";
            panel.Children.Add(Frame(Stack(Txt(issue.Category+code,14,"Ink",true),
                Txt("影响 · 当前项目的这次请求",12,"Muted"),Txt("下一步 · "+issue.Next)),"Soft",10));
        }
        if(HideProjects)
        {
            actions.Children.Add(Txt("项目详情已隐藏，请退出隐私模式后重新核对。",13,"Muted"));
            return;
        }
        var note=Txt(baseline==null?"尚无成功基线":$"上次成功　{baseline.Accepted.LocalDateTime:MM-dd HH:mm}",13,"Muted");
        note.Margin=new Thickness(0,6,0,8);
        actions.Children.Add(note);
        var compare=CompareButton(project,evidence);
        compare.Padding=new Thickness(0,6,10,6);
        actions.Children.Add(compare);
        var links=new WrapPanel();
        var advice=AdvisorButton(project);
        advice.Padding=new Thickness(0,6,10,6);
        advice.ToolTip="按任务类型和预算查看模型建议";
        links.Children.Add(Txt("模型建议　",13,"Muted"));
        links.Children.Add(advice);
        RecoveryButton(links,project);
        actions.Children.Add(links);
        RecoveryLink(actions,project,evidence);
        if(unsavedReplies.Contains(project.Id))actions.Children.Add(Txt("进度保存失败，请返回项目重试。",13,"Blue"));
        RequestPhases(project,evidence);
    }

    void RequestPhases(ProjectWorkspace project,RequestEvidence evidence)
    {
        var reply=evidence.Reply;
        double? total=reply?.Finished is {} end?(end-reply.Started).TotalMilliseconds:null;
        var elapsedTime=Txt(total==null?"总耗时 · 未知":$"总耗时 · {total:0.##} ms",17,"Blue",true);
        var panel=Stack(Pair(Txt("请求阶段",17,"Ink",true),elapsedTime));
        Add(Frame(panel,"Field",18,21));
        bool gateway=evidence.Start?.Source==SessionSource.Gateway;
        var source=gateway?"本机网关":"客户端";
        var service=GatewayObservation.PublicService(reply?.Service);
        var path=gateway?$"{project.ClientName} → 本机网关 → {service}":$"{project.ClientName} · {service} · 路径未知";
        var masking=reply?.Masked==true?"已观察到脱敏替换":"脱敏未知";
        var retries=gateway && reply is {Tries:>0}?$"网关重试 {reply.Tries-1} 次":"网关重试未知";
        var pathLine=Pair(Txt(path,14,"Ink",true),Txt($"{retries} · {masking}",12,"Muted"));
        pathLine.Margin=new Thickness(0,6,0,6);
        panel.Children.Add(pathLine);
        if(reply is {CaptureLimit:>0})
            panel.Children.Add(Txt($"响应样本{(reply.Truncated?"已截断":"")} · 上限 {reply.CaptureLimit/1024} KiB",12,"Muted"));
        long? first=reply is {FirstText:>0} && reply.FirstText<=total?reply.FirstText:null;
        var spans=reply?.Spans??[];
        var tools=evidence.Tools.ToArray();
        var window=Math.Max(total??0,tools.Select(e=>(e.At-evidence.Start!.At).TotalMilliseconds).DefaultIfEmpty().Max());
        if(evidence.Start is {} start)
            panel.Children.Add(Txt($"{start.At.LocalDateTime:MM-dd HH:mm:ss.fff} 起 · {source} · 相对起点"+
                (window>0?$"　观察窗口 0 – {window:0.###} ms":""),12,"Muted"));
        if(tools.Any(t=>t.ToolFailed))
            panel.Children.Add(Txt("影响 · 本次工具调用失败 · 下一步请检查工具依赖及已执行的操作。",13,"Ink",true));
        if(!spans.Any(s=>s.Kind=="queue"))
        {
            var queue=reply is {Queue:>0} && reply.Queue<=total?$"{reply.Queue} ms · {source}末次汇总，起止未知":"未知";
            panel.Children.Add(Txt("排队 · "+queue,13,"Muted"));
        }
        if(reply is {SpanCount:>0})
        {
            var cut=reply.SpanCount>32?" · 已截断":reply.SpanCount>spans.Length?" · 已忽略无效阶段":"";
            panel.Children.Add(Txt($"阶段样本 {spans.Length}/{reply.SpanCount}{cut} · 上限 32 条",12,"Muted"));
        }
        if(first is {} ms)panel.Children.Add(PhaseBar("首字",0,ms,window,source));
        else panel.Children.Add(Txt("首字 · 未知",13,"Muted"));
        int attempt=0;
        foreach(var span in spans.OrderBy(s=>s.Start))
        {
            string name=span.Kind switch {
                "try"=>$"尝试 {++attempt} · {span.Service}"+(span.Status>0?$" · HTTP {span.Status}":""),
                "tool"=>"工具",
                "queue"=>"排队",
                "reuse"=>"连接 · 复用",
                _=>"连接"
            };
            panel.Children.Add(PhaseBar(name,span.Start,span.End,window,source));
        }
        if(!spans.Any(s=>s.Kind is "connect" or "reuse"))panel.Children.Add(Txt("连接 · 未知",13,"Muted"));
        if(evidence.Succeeded && total is {} elapsed)
            panel.Children.Add(Txt($"流结束 · 已确认 · +{elapsed:0.##} ms · {source}",13,"Success"));
        else panel.Children.Add(Txt("流结束 · 未知",13,"Muted"));
        if(tools.Length>0)
        {
            panel.Children.Add(Txt($"客户端工具 · {tools.Length} 条 · 最多保留 32 条 · 单独计时",12,"Muted"));
            foreach(var tool in tools.OrderBy(t=>t.ToolStarted))
            {
                var origin=evidence.Start!.At;
                var label=tool.ToolFailed?"工具失败":"工具";
                if(tool.ObservedWindow)label+=" · 回复结束至结果回传";
                panel.Children.Add(PhaseBar(label,(tool.ToolStarted!.Value-origin).TotalMilliseconds,
                    (tool.At-origin).TotalMilliseconds,window,"客户端"));
            }
        }
        else if(!spans.Any(s=>s.Kind=="tool"))panel.Children.Add(Txt("工具 · 未知",13,"Muted"));
    }

    static Grid ProgressLine(string response,bool replied,string tools,bool verified,string task,bool accepted)
    {
        var grid=new Grid {Margin=new Thickness(0,14,0,16)};
        var steps=new[]{("模型回复",response,replied),("工具验证",tools,verified),("任务验收",task,accepted)};
        foreach(var (label,status,done) in steps)
        {
            grid.ColumnDefinitions.Add(new());
            var color=done?"Blue":status.Contains("中断") || status.Contains("失败") || status.Contains("异常")?"#D34978":"Muted";
            var rail=Frame(new Border(),done?"Blue":"Separator",0,2);
            rail.Height=4;
            rail.Margin=new Thickness(0,0,14,0);
            var dot=Frame(new Border(),done?"Blue":"Soft",0,9);
            dot.Width=dot.Height=16;
            dot.BorderBrush=ColorOf(color);
            dot.BorderThickness=new Thickness(2);
            dot.HorizontalAlignment=HorizontalAlignment.Left;
            var marker=new Grid {Margin=Gap(8)};
            marker.Children.Add(rail);
            marker.Children.Add(dot);
            var step=Stack(marker,Txt(label,12,"Muted"),Txt(status,15,done?"Blue":"Ink",true));
            Grid.SetColumn(step,grid.Children.Count);
            grid.Children.Add(step);
        }
        return grid;
    }

    static FrameworkElement PhaseBar(string name,double start,double end,double total,string source)
    {
        var track=new Grid {Height=7};
        foreach(var span in new[]{start,end-start,total-end})
            track.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(span,GridUnitType.Star) });
        var bar=new Border {Background=new LinearGradientBrush(((SolidColorBrush)ColorOf("#447EF5")).Color,
            ((SolidColorBrush)ColorOf("#7255EA")).Color,0),CornerRadius=new CornerRadius(4)};
        Grid.SetColumn(bar,1);
        track.Children.Add(bar);
        var rail=Frame(track,"Separator",0,4);
        rail.Margin=new Thickness(0,5,0,8);
        var text=$"{name} · {end-start:0.###} ms　+{start:0.###} → +{end:0.###} ms · {source}";
        var row=Stack(Txt(text),rail);
        row.Focusable=true;
        row.GotKeyboardFocus+=(_,_)=>row.Background=ColorOf("Selected");
        row.LostKeyboardFocus+=(_,_)=>row.Background=null;
        row.ToolTip=text;
        row.Unloaded+=(_,_)=>row.ToolTip=null;
        System.Windows.Automation.AutomationProperties.SetName(row,text);
        return row;
    }
}
