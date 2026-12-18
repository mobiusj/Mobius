using System.Windows.Threading;

namespace Mobius;

sealed class TrafficPlot : FrameworkElement
{
    public static readonly Color Upload=Color.FromRgb(211,123,25),Download=Color.FromRgb(35,117,223);
    readonly Queue<(DateTime Time,long Up,long Down)> history=new();
    public long MinimumScale {get;init;}=1024;
    public bool SingleSeries {get;init;}
    public event Action? FirstSample;

    public void Sample(DateTime time,long up,long down)
    {
        while(history.Count>0 && (time-history.Peek().Time).TotalSeconds>60) history.Dequeue();
        history.Enqueue((time,up,down));
        if(history.Count==1)FirstSample?.Invoke();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        double width=ActualWidth,height=ActualHeight-6;
        if(height<=0 || width<=0)return;
        var guide=new Pen((Brush)Application.Current.FindResource("Separator"),1);
        for(int line=0;line<=4;line++)
        {
            var y=3+line*height/4;
            context.DrawLine(guide,new Point(0,y),new Point(width,y));
        }
        if(history.Count==0)return;
        var last=history.Last().Time;
        var scale=Math.Max(MinimumScale,history.Max(s=>Math.Max(s.Up,s.Down)))*1.1;
        void Series(Color color,bool upload)
        {
            var path=new StreamGeometry();
            var bottom=height+3;
            var point=new Point();
            using(var pen=path.Open())
            {
                bool first=true;
                foreach(var sample in history)
                {
                    var x=width*(1-(last-sample.Time).TotalSeconds/60);
                    var y=bottom-height*(upload?sample.Up:sample.Down)/scale;
                    if(first)pen.BeginFigure(new Point(x,bottom),true,true);
                    point=new Point(x,y);
                    pen.LineTo(point,!first,false);
                    first=false;
                }
                pen.LineTo(new Point(width,bottom),false,false);
            }
            var ink=new SolidColorBrush(color);
            var fill=new LinearGradientBrush(Color.FromArgb(55,color.R,color.G,color.B),Color.FromArgb(3,color.R,color.G,color.B),90);
            context.DrawGeometry(fill,new Pen(ink,2){LineJoin=PenLineJoin.Round},path);
            context.DrawEllipse(ink,null,point,3,3);
        }
        Series(Download,false);
        if(!SingleSeries)Series(Upload,true);
    }
}

public partial class Shell
{
    static void WhileVisible(FrameworkElement owner,Func<Task> update,int seconds=1)
    {
        var ticker=new DispatcherTimer {Interval=TimeSpan.FromSeconds(seconds)};
        bool busy=false;
        async void Tick(object? sender,EventArgs args)
        {
            if(busy || !owner.IsVisible || Window.GetWindow(owner)?.WindowState==WindowState.Minimized)return;
            busy=true;
            try { await update(); }
            catch(Exception ex) { owner.ToolTip=Report.Error(ex); }
            finally { busy=false; }
        }
        ticker.Tick+=Tick;
        owner.Loaded+=(_,_)=> {ticker.Start();Tick(null,EventArgs.Empty);};
        owner.Unloaded+=(_,_)=>ticker.Stop();
    }

    Border TrafficDashboard()
    {
        var plot=new TrafficPlot {Height=128,Margin=new Thickness(6,7,6,2)};
        var up=Single("—",18,"#A15B0C",true);
        var down=Single("—",18,"Primary",true);
        var count=Single("—",18,"#087C73",true);
        var memory=Single("—",18,Indigo.Ink,true);
        var total=Single("最近 60 秒");
        var numbers=new UniformGrid {Rows=1,Margin=new Thickness(0,10,0,0)};
        foreach(var (name,field) in new[]{("↑  上传速度",up),("↓  下载速度",down),("活跃连接",count),("内核内存",memory)})
        {
            var button=Clickable(Stack(Single(name),field),name,()=>Go("连接"),9);
            button.Background=ColorOf("#EDF5FF");
            button.Margin=new Thickness(3,0,3,0);
            numbers.Children.Add(button);
        }
        var caption=Pair(Single("流量统计",15,"Ink",true),Row(Single("●  上传    ",12,"#A15B0C"),Single("●  下载",12,"Primary")));
        var chart=new Grid();
        chart.Children.Add(plot);
        var empty=Txt(LocalNetwork.Running?"正在采样…":"启动线路后显示实时流量",13,"Muted");
        empty.HorizontalAlignment=HorizontalAlignment.Center;
        plot.FirstSample+=()=>empty.Visibility=Visibility.Collapsed;
        chart.Children.Add(empty);
        var panel=Frame(Stack(caption,chart,Pair(total,Single("现在")),numbers));
        (long Up,long Down,int Count)? previous=null;
        DateTime time=default;
        if(LocalNetwork.Running) WhileVisible(panel,async ()=> {
            using var api=Clash.Connect();
            var sample=await api.TrafficTotals();
            var now=DateTime.UtcNow;
            count.Text=sample.Count.ToString("N0");
            memory.Text=TrafficSize(LocalNetwork.Memory);
            total.Text=$"近 60 秒     累计上传 {TrafficSize(sample.Up)}     累计下载 {TrafficSize(sample.Down)}";
            if(previous is {} last)
            {
                var seconds=Math.Max(.1,(now-time).TotalSeconds);
                var sent=(long)(Math.Max(0,sample.Up-last.Up)/seconds);
                var received=(long)(Math.Max(0,sample.Down-last.Down)/seconds);
                plot.Sample(now,sent,received);
                up.Text=TrafficSize(sent)+"/s";
                down.Text=TrafficSize(received)+"/s";
            }
            previous=sample;
            time=now;
        });
        return panel;
    }
}
