namespace Mobius;

public partial class Shell
{
    static string Number(long value) => value switch {
        >= 1000000000 => $"{value/1e9:0.##} B", >= 1000000 => $"{value/1e6:0.##} M",
        >= 10000 => $"{value/1e3:0.#} K", _ => value.ToString("N0")
    };
    static string Mode(string mode) => mode.ToLowerInvariant() switch { "rule"=>"规则模式", "direct"=>"直连模式", "global"=>"全局模式", _=>mode };
    static FrameworkElement Chart(CountRow[] series,int height,bool tokens)
    {
        if (series.Length==0) return Txt("该时段没有采样记录",13,"Muted");
        var chart = new Grid { Height=height, Margin=new Thickness(0,6,0,6) };
        var bars = new UniformGrid { Rows=1 };
        long Metric(CountRow row) => tokens ? row.Tokens : row.Calls;
        var scale=Math.Max(1,series.Max(Metric));
        for (int i=0;i<4;i++)
            chart.Children.Add(new Border { VerticalAlignment=VerticalAlignment.Top,Height=1,Background=ColorOf("Separator"),Margin=new Thickness(0,i*(height-1)/3d,0,0) });
        foreach (var point in series)
        {
            var column=new Grid { ToolTip=$"{point.Name}   ·   {Metric(point):N0} {(tokens ? "Token" : "次请求")}", Background=Brushes.Transparent };
            column.Children.Add(new Border { VerticalAlignment=VerticalAlignment.Bottom,CornerRadius=new CornerRadius(4,4,0,0),
                Height=Metric(point)>0 ? Math.Max(2,height*(double)Metric(point)/scale) : 0, Margin=new Thickness(2,0,2,0),MaxWidth=40,
                Background=new LinearGradientBrush(Color.FromRgb(37,84,232),Color.FromRgb(99,203,255),90) });
            bars.Children.Add(column);
        }
        chart.Children.Add(bars);
        var labels = new UniformGrid { Rows=1 };
        int count=Math.Min(5,series.Length);
        for (int i=0;i<count;i++)
        {
            var label=Txt(series[(int)Math.Round(i*(series.Length-1d)/Math.Max(count-1,1))].Name,11,"Caption");
            label.TextAlignment=i==0 ? TextAlignment.Left : i==count-1 ? TextAlignment.Right : TextAlignment.Center;
            labels.Children.Add(label);
        }
        return Stack(chart,labels);
    }
    string PeriodName => period switch { "7d"=>"近 7 天", "30d"=>"近 30 天", _=>"今天" };
    string StatusText(string key) => key switch {
        "网关" => data.Stats!=null ? $"已连接 · {data.Port}" : "等待连接",
        "Clash" => data.Network is NetworkInfo network ? Mode(network.Mode) : "待启动",
        "账号" => "查看订阅与额度",
        _ => "客户端模型预设"
    };

    static string Value(long? count) => count.HasValue ? Number(count.Value) : "—";
    string NoStats => data.GatewayError.Length==0?"暂无统计":data.GatewayError;

    bool tokenChart;
    void TimeBar()
    {
        var options=Row(Txt(" 时间范围   ",12,"Muted"));
        foreach(var (key,label) in new[]{("today","今天"),("7d","近 7 天"),("30d","近 30 天")})
        {
            var button=Btn(label,()=> {
                if(loading || period==key) return;
                period=key;
                _=Reload();
            },period==key?"soft":"link");
            options.Children.Add(button);
        }
        var group=data.Stats?.Bucket switch { "day"=>"按天", "hour"=>"按小时", "week"=>"按周", _=>"" };
        var metric=Row(Txt(group+"   ",12,"Muted"));
        foreach(var tokens in new[]{false,true})
            metric.Children.Add(Btn(tokens?"Token":"请求数",()=> { tokenChart=tokens; Render(); },tokenChart==tokens?"soft":"link"));
        Add(Frame(Pair(options,metric),"Field",7));
    }

    Button Trend()
    {
        var u=data.Stats;
        var title=tokenChart?"Token 使用趋势":"请求趋势";
        var content=Stack(Pair(Txt(title,14,"Ink",true),Single(PeriodName+"   ›")));
        if(u==null) content.Children.Add(Txt(NoStats+"，查看网关设置",12,"Muted"));
        else if(u.Series.Length==0 || u.Calls==0) content.Children.Add(Txt("该时段暂无请求",12,"Muted"));
        else content.Children.Add(Chart(u.Series,112,tokenChart));
        return Clickable(content,title,()=>Go(u==null?"网关管理":"请求明细"),15);
    }

    Button Ranking(string title,CountRow[]? rows,string target,int limit=4)
    {
        long Metric(CountRow row) => tokenChart?row.Tokens:row.Calls;
        var panel=Stack(Pair(Txt(title,14,"Ink",true),Single(tokenChart?"Token   ›":"请求数   ›")));
        if(rows==null || rows.Length==0) panel.Children.Add(Txt(rows==null?NoStats:"该时段暂无请求",12,"Muted"));
        else
        {
            double total=Math.Max(1,rows.Sum(Metric));
            int i=0;
            Tone[] colors={ Azure,Sky,Plum,Cobalt };
            foreach(var item in rows.OrderByDescending(Metric).Take(limit))
            {
                var line=Pair(Single(item.Name,12.5,"Ink"),Single(Number(Metric(item)),12.5,"Ink",true));
                line.Margin=new Thickness(0,5,0,0);
                line.ToolTip=item.Name;
                panel.Children.Add(line);
                panel.Children.Add(Meter(Metric(item)/total,colors[i++%colors.Length]));
            }
        }
        return Clickable(panel,title,()=>Go(target),15);
    }

    string? commandModel;

    FrameworkElement SelectedModel(string name, UsageHistory history)
    {
        var model=history with { Rows=history.Rows.Where(r=>r.Model==name).ToArray() };
        if(model.Rows.Length==0)return Txt($"{TrendPeriodName} · 所选时段缺少此模型记录，请重新搜索。",13,"Blue");
        var action=Btn("客户端模型",()=>Go("客户端模型"),"link");
        try
        {
            if((!PreviewData || IsolatedDirectory!=null) && CurrentProject is {} project &&
                AdvisorQuery.ModelExclusion(project,name)==null)
                action=Btn("预览项目模型",()=> {
                    if(HideProjects || DesktopBusy || commandModel!=name || !action.IsVisible)return;
                    try
                    {
                        if(CurrentProject!=project || scopeProject!=null || recoveryProject!=null || editingProject || editingAccount!=null || requirementEdit!=null)
                        {
                            Notify("请先在项目页核对当前项目并结束编辑。");
                            return;
                        }
                        scopeProject=project;
                        scopeModel=name;
                        Go("项目");
                    }
                    catch(Exception){Notify("请先在项目页核对项目与访问权限。");}
                },"link");
        }
        catch(Exception){Notify("请先在项目页核对项目与访问权限。");}
        return Frame(Line("所选模型 · "+name,$"{TrendPeriodName} · 请求 {model.Calls} 次 · {model.TokenSummary}{model.TokenGaps}",action));
    }

    void UsagePage()
    {
        if(HideProjects)
        {
            Add(Block("用量已隐藏",Btn("返回总览",()=>Go("总览"),"link")));
            return;
        }
        AddTrend();
    }
}
