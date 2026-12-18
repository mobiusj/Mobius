namespace Mobius;

public partial class Shell
{
    internal bool PreviewData {get;set;}

    Button Distribution()
    {
        var ring=new Grid {Width=104,Height=104,Margin=new Thickness(5,0,18,0)};
        var legend=Stack();
        var panel=Stack(Single("资源分布",14,"Ink",true));
        var row=new DockPanel {Margin=new Thickness(0,14,0,6)};
        row.Children.Add(ring);
        row.Children.Add(legend);
        panel.Children.Add(row);
        void Draw(List<ResourceItem>? items)
        {
            ring.Children.Clear();
            legend.Children.Clear();
            ring.Children.Add(new System.Windows.Shapes.Ellipse { Stroke=ColorOf("#DFEAF9"),StrokeThickness=10 });
            var total=items?.Count??0;
            double offset=0;
            foreach(var (kind,color) in new[]{("MCP",Sky),("技能",Plum),("子代理",Cyan)})
            {
                int count=items?.Count(i=>i.Kind==kind)??0;
                if(count>0)
                {
                    double length=Math.PI*94/10;
                    var slice=new System.Windows.Shapes.Ellipse { Stroke=ColorOf(color.Ink),StrokeThickness=10,
                        StrokeDashArray=new DoubleCollection {length*count/total,length},StrokeDashOffset=-offset,
                        RenderTransformOrigin=new Point(.5,.5),RenderTransform=new RotateTransform(-90) };
                    offset+=length*count/total;
                    ring.Children.Add(slice);
                }
                var label=Pair(Single("●  "+kind,13,color.Ink),Single(items==null?"—":count.ToString(),13,"Ink",true));
                label.Margin=Gap(6);
                legend.Children.Add(label);
            }
            var caption=Single(Value(items?.Count),22,"Ink",true);
            caption.HorizontalAlignment=HorizontalAlignment.Center;
            ring.Children.Add(caption);
            legend.Children.Add(Single(items==null?"索引不可用":$"已分配 {items.Count(i=>i.Targets.Length>0)} 项"));
        }
        Draw(data.Items);
        var button=Clickable(panel,"资源分布 · 查看分配",()=>Go("资源库"),14);
        if(!PreviewData)WhileVisible(button,async ()=> {
            try { Draw(await Task.Run(Gateway.Library)); }
            catch { Draw(null); }
        },10);
        return button;
    }

    Border MemoryPanel()
    {
        var time=Single("",12);
        var value=Single("",18,"Primary",true);
        var plot=new TrafficPlot {Height=74,SingleSeries=true,Margin=new Thickness(3,5,3,2)};
        var box=Frame(Stack(Pair(Single("应用内存",14,"Ink",true),time),value,plot,Single("最近 60 秒 · Mobius 主进程",11.5)));
        Task Update()
        {
            using var process=Process.GetCurrentProcess();
            var elapsed=DateTime.Now-process.StartTime;
            time.Text=$"运行 {(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
            value.Text=TrafficSize(process.WorkingSet64);
            plot.Sample(DateTime.UtcNow,0,process.WorkingSet64);
            return Task.CompletedTask;
        }
        _=Update();
        WhileVisible(box,Update);
        return box;
    }

    void LiveDiagnostics()
    {
        var cards=Tiles();
        body.Children.Add(cards);
        var requests=new TrafficPlot {MinimumScale=1,Height=85,Margin=new Thickness(3,7,3,6)};
        var wait=new TrafficPlot {MinimumScale=1,Height=85,SingleSeries=true,Margin=new Thickness(3,7,3,6)};
        var elapsed=Single("等待采样",12,"Blue");
        var changed=Single("每 3 秒采样 · 最近 60 秒",12);
        Add(Columns(Clickable(Stack(Pair(Single("新增请求",14,"Ink",true),Row(Single("● 请求   ",12,"Blue"),Single("● 错误",12,"#A15B0C"))),requests,changed),
            "查看请求明细",()=>Go("请求明细"),14),
            Clickable(Stack(Pair(Single("本机网关响应",14,"Ink",true),elapsed),wait,Single("用量接口往返时间 · 最近 60 秒")),"查看网关设置",()=>Go("网关管理"),14)));
        Add(Columns(MemoryPanel(),Distribution()));
        Add(Columns(Block("工作区",Target(Azure,"账号","官方订阅","账号与额度"),Target(Indigo,"配置","客户端预设","查询接口与模型")),
            Block("转发",Target(Sky,"请求路由","路由检查","查看转发记录"),Target(Cyan,"连接","活跃连接","查看流量与连接"))));
        if(LocalNetwork.Running)Add(TrafficDashboard());
        Usage? previous=data.Stats;
        void SummaryCards(Usage? stats,DateTime checkedAt)
        {
            cards.Children.Clear();
            var buttons=new[]{Tile(Azure,"\uE968","模型网关",stats==null?"未连接":"已连接",$"127.0.0.1:{data.Port}",()=>Go("网关管理")),
                Tile(Cyan,"\uE9D2","请求数",Value(stats?.Calls),PeriodName+" · 查看用量",()=>Go("用量")),
                Tile(Plum,"\uE7BA","请求错误",Value(stats?.Errors),PeriodName+" · 查看明细",()=>Go("请求明细")),
                Tile(Sky,"\uE72C","上次检测",checkedAt.ToString("HH:mm:ss"),"重新检测",()=>_=Reload())};
            foreach(var b in buttons) { b.Margin=new Thickness(5);cards.Children.Add(b); }
        }
        SummaryCards(previous,data.Time);
        if(!PreviewData)WhileVisible(cards,async ()=> {
            Usage? next=null;
            var clock=Stopwatch.StartNew();
            try { next=await Gateway.GetUsage(data.Port,period); }
            catch(Exception ex) {elapsed.Text=Report.Error(ex);}
            if(!cards.IsVisible || page!="诊断")return;
            var now=DateTime.UtcNow;
            if(next!=null)
            {
                elapsed.Text=$"{clock.ElapsedMilliseconds} ms";
                wait.Sample(now,0,clock.ElapsedMilliseconds);
                if(previous!=null)requests.Sample(now,Math.Max(0,next.Errors-previous.Errors),Math.Max(0,next.Calls-previous.Calls));
            }
            previous=next;
            SummaryCards(next,DateTime.Now);
            stamp.Text=$"更新于 {DateTime.Now:HH:mm:ss}   ";
        },3);
    }
}
