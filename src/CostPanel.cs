using System.Windows.Automation;
using System.Windows.Input;

namespace Mobius;

public partial class Shell
{
    readonly bool[] tokenSeries = [true,true,true,true];
    DateTime? costMonth;


    string? costCurrency;
    int costFocus = -1;
    string? costSource;

    FrameworkElement CostPanel(UsageHistory history, string status, StackPanel ranges, Action draw, Action<DateTime> changeMonth)
    {
        var panel = Stack(Pair(Txt("用量与估算费用",18,"Ink",true),ranges));
        var buckets = history.Rows.ToLookup(row => row.Local.Date);
        var days = Enumerable.Range(0, (history.Range.End-history.Range.Start).Days).Select(i => {
            var day = history.Range.Start.AddDays(i);
            return history with { Range = new(day,day.AddDays(1)), Rows = buckets[day].ToArray() };
        }).ToArray();
        var samples = days.Where(d => d.Rows.Length != 0).ToArray();
        var summary = samples.Length == 0 ? "该时段暂无记录" :
            $"记录 {samples.First().Range.Start:MM-dd} 至 {samples.Last().Range.Start:MM-dd}  ·  {samples.Length} 天有样本";
        int covered = samples.Count(d=>d.CompleteTokens);
        if (covered < samples.Length) summary += $"  ·  完整分项 {covered} / {samples.Length} 天";
        var info = Txt(status+"   /   "+summary + (history.Invalid>0 ? $"  ·  {history.Invalid} 条异常记录已略过" : ""),12,"Muted");
        info.Margin = new Thickness(0,3,0,12);
        panel.Children.Add(info);
        int FocusFor(string source) => costSource == source ? costFocus : -1;
        void Details(string source, int index)
        {
            costSource = source;
            costFocus = index;
            var slice = index<0 ? history : days[index];
            var title = index<0 ? "未计价请求" : $"{slice.Range.Start:yyyy-MM-dd}";
            if (source=="price")
            {
                title += "   /   "+costCurrency;
                slice = slice with { Rows=slice.Rows.Where(r=>r.Cost.HasValue && r.Currency==costCurrency).ToArray() };
            }
            if (source=="unknown") slice = slice with { Rows=slice.Rows.Where(r=>r.Cost==null).ToArray() };
            var button = Btn("返回费用日历",draw,"primary");
            panel.Children.Clear();
            panel.Children.Add(Pair(Txt(title,17,"Ink",true),button));
            panel.Children.Add(Txt(status,12,"Muted"));
            if (index>=0 && slice.Unpriced>0)
            {
                var details = Stack();
                void Show(bool onlyUnpriced)
                {
                    details.Children.Clear();
                    var filter = Btn(onlyUnpriced ? "查看全部" : "只看未计价",()=>Show(!onlyUnpriced),"soft");
                    details.Children.Add(Pair(Txt($"未计价 {slice.Unpriced} 条",13,"Muted"),filter));
                    details.Children.Add(UsageDetails(onlyUnpriced
                        ? slice with { Rows=slice.Rows.Where(r=>r.Cost==null).ToArray() } : slice));
                    if (details.IsLoaded) filter.Loaded += (_,_)=>filter.Focus();
                }
                Show(false);
                panel.Children.Add(details);
            }
            else panel.Children.Add(UsageDetails(slice));
            button.Loaded += (_,_) => button.Focus();
            scroll.ScrollToHome();
        }
        var main = Stack();
        if (history.Rows.Length==0)
        {
            main.VerticalAlignment = VerticalAlignment.Center;
            main.HorizontalAlignment = HorizontalAlignment.Center;
            main.Children.Add(Glyph("\uE9D2",32,"Blue"));
            main.Children.Add(Txt("这段时间没有用量记录，试试其他日期。",14,"Muted"));
        }
        else main.Children.Add(TokenStack(days,i=>Details("tokens",i),FocusFor("tokens")));
        var totals = history.Costs;
        var prices = Stack();
        if (totals.Count==0)
            prices.Children.Add(Txt("没有已计价的记录",13,"Muted"));
        else
        {
            if (costCurrency == null || !totals.ContainsKey(costCurrency))
                costCurrency = totals.ContainsKey("USD") ? "USD" : totals.Keys.First();
            var currency = costCurrency;
            var modes = new WrapPanel { HorizontalAlignment=HorizontalAlignment.Right };
            if (totals.Count>1)
                foreach (var name in totals.Keys)
                    modes.Children.Add(TrendChoice(name,currency==name,()=>{costCurrency=name; draw();}));
            prices.Children.Add(Pair(Txt("每日估算费用",17,"Ink",true),modes));
            var points = days.Select(day => {
                string date = day.Range.Start.ToString("MM-dd");
                if (!day.Costs.TryGetValue(currency,out decimal amount)) return new PlotPoint(date,date+" · "+currency+" 无样本",null);
                return new PlotPoint(date,date+" · "+UsageHistory.Money(amount,currency),(double)amount);
            }).ToArray();
            prices.Children.Add(AreaPlot(points,i=>Details("price",i),137,FocusFor("price")));
        }
        prices.Margin = new Thickness(0,13,0,0);
        if (history.Rows.Length!=0) main.Children.Add(prices);
        var side = Stack(CalendarGrid(days,i=>Details("calendar",i),FocusFor("calendar"),changeMonth));
        var unknown = Btn($"未计价 {history.Unpriced} 条",()=>Details("unknown",-1),"link");
        unknown.IsEnabled = history.Unpriced > 0;
        if (costSource=="unknown") unknown.Loaded += (_,_)=>unknown.Focus();
        if (history.Rows.Length!=0) side.Children.Add(Pair(Txt($"已计价 {history.Rows.Length-history.Unpriced} / {history.Rows.Length}",13,"Muted"),unknown));
        if (totals.Count>0) side.Children.Add(Pair(Txt(history.Estimate,18,"Ink",true),Txt("已计价合计",12,"Muted")));
        panel.Children.Add(UsageLayout(Frame(main,"Field",18,20),Frame(side,"Field",18,20)));
        panel.Children.Add(UsageDetails(history));
        costSource=null;
        return panel;
    }

    FrameworkElement TokenStack(UsageHistory[] days, Action<int> open, int focus)
    {
        string[] names = ["输入","输出","缓存读","缓存写"];
        string[] colors = darkTheme ? ["#67BEFF","#AD95FF","#55D6C8","#FC96B4"] : ["#447EF5","#7255EA","#1DAFA6","#D34978"];
        var amounts = days.Select(day => new long[] { day.Rows.Sum(r => r.Input),day.Rows.Sum(r => r.Output),
            day.Rows.Sum(r => r.CacheRead),day.Rows.Sum(r => r.CacheWrite) }).ToArray();
        var plot = Stack();
        var legend = Row();
        var brushes = colors.Select(color=>new SolidColorBrush((Color)ColorConverter.ConvertFromString(color))).ToArray();
        var choices = new Button[4];
        for (int i=0; i<4; i++)
        {
            var dot = new Border { Background=brushes[i],
                Width=9, Height=9, CornerRadius=new(4), Margin=new Thickness(0,0,5,0) };
            int index=i;
            var choice = choices[i] = Btn(Row(dot,Txt(names[i],12,"Muted")),()=> {
                if (tokenSeries[index] && tokenSeries.Count(active=>active)==1) return;
                tokenSeries[index]=!tokenSeries[index];
                Update(-1);
            },"link");
            choice.Padding = new Thickness(5,1,5,1);
            choice.MinHeight = 26;
            AutomationProperties.SetName(choice,names[i]);
            legend.Children.Add(choice);
        }
        PlotPoint[] points = [];
        void Update(int restore)
        {
            for (int i=0; i<4; i++)
            {
                choices[i].Opacity=tokenSeries[i] ? 1 : .55;
                AutomationProperties.SetItemStatus(choices[i],tokenSeries[i] ? "显示" : "隐藏");
            }
            points = days.Select((day,i) => {
                var label = day.Range.Start.ToString("MM-dd");
                var date = label+" · ";
                if (day.Rows.Length==0) return new PlotPoint(label,date+"无样本",null);
                if (day.Rows.Any(r=>r.UsageUnknown)) return new PlotPoint(label,date+"Token 未知",null);
                if ((tokenSeries[2] || tokenSeries[3]) && day.Rows.Any(r=>r.CacheUnknown))
                    return new PlotPoint(label,date+"缓存未知",null);
                var enabled = Enumerable.Range(0,4).Where(j=>tokenSeries[j]);
                var values = string.Join("  ",enabled.Select(j => $"{names[j]} {amounts[i][j]:N0}"));
                return new PlotPoint(label,date+values+" Token",enabled.Sum(j=>amounts[i][j]));
            }).ToArray();
            plot.Children.Clear();
            plot.Children.Add(AreaPlot(points,open,158,restore,Bars));
        }
        void Bars(Canvas canvas, double step, double bottom, double scale)
        {
            for (int i=0; i<days.Length; i++)
            {
                if (points[i].Value == null) continue;
                double top=bottom, width=Math.Min(48, step*.66);
                if (points[i].Value == 0)
                {
                    var zero = new Border { Width=width,Height=3,CornerRadius=new(1.5),Background=ColorOf("Blue") };
                    Canvas.SetLeft(zero,(i+.5)*step-width/2);
                    Canvas.SetTop(zero,bottom-1.5);
                    canvas.Children.Add(zero);
                }
                for (int j=0; j<4; j++)
                {
                    if (!tokenSeries[j]) continue;
                    double height=(bottom-8)*amounts[i][j]/scale;
                    if (height==0) continue;
                    top-=height;
                    var bar=new Border { Width=width, Height=height, CornerRadius=new(Math.Min(3,height/3)),
                        Background=brushes[j] };
                    Canvas.SetLeft(bar,(i+.5)*step-width/2);
                    Canvas.SetTop(bar,top);
                    canvas.Children.Add(bar);
                }
            }
        }
        Update(focus);
        return Stack(Pair(Txt("Token 构成",17,"Ink",true),legend), plot);
    }

    FrameworkElement CalendarGrid(UsageHistory[] days, Action<int> select, int focus, Action<DateTime> changeMonth)
    {
        var first = days[0].Range.Start;
        var last = days[^1].Range.Start;
        var today = days[0].AsOf.Date;
        var month = last.AddDays(1-last.Day);
        Button Shift(int delta, string label)
        {
            var button = Btn(Glyph(delta<0 ? "\uE76B" : "\uE76C",13),()=>changeMonth(month.AddMonths(delta)),"link");
            button.Padding = new Thickness(7,3,7,3);
            button.IsEnabled = delta<0 ? month.Year>1 : month.AddMonths(1)<=today;
            AutomationProperties.SetName(button,label);
            return button;
        }
        var title = costMonth != null ? $"{last:yyyy 年 M 月}" : $"{first:MM-dd} 至 {last:MM-dd}";
        var panel = Stack(Pair(Txt("活动日历",17,"Ink",true), Row(Shift(-1,"上个月"), Shift(1,"下个月"))),Txt(title,13,"Muted"));
        var grid = new UniformGrid { Columns=7, Margin=new Thickness(0,8,0,10) };
        foreach (char week in "一二三四五六日")
        {
            var label = Txt(week.ToString(),12,"Muted");
            label.TextAlignment = TextAlignment.Center;
            grid.Children.Add(label);
        }
        int offset = ((int)first.DayOfWeek+6)%7;
        for (int i=0; i<offset; i++) grid.Children.Add(new Border());
        var readout = Txt("",12,"Ink",true);
        var estimate = Txt("",12,"Muted");
        var buttons = new Button[days.Length];
        var max = days.Where(d=>d.CompleteTokens).Select(day=>day.Tokens).DefaultIfEmpty().Max();
        for (int i=0; i<days.Length; i++)
        {
            int index=i;
            var day = days[i];
            var date = day.Range.Start;
            bool missing = day.Rows.Length == 0;
            bool known = day.CompleteTokens;
            string tokens = known ? $"{day.Tokens:N0} Token" : "Token 未知";
            string text = $"{date:yyyy-MM-dd} · "+(missing ? "无样本" : $"{day.Calls} 次请求 · {tokens}");
            string cost = missing ? "当天无记录" : day.Unpriced==day.Rows.Length ? $"未计价 {day.Unpriced} 条" :
                day.Estimate+(day.Unpriced>0 ? $"  ·  未计价 {day.Unpriced} 条" : "");
            void Inspect() { readout.Text=text; estimate.Text=cost; }
            var button = buttons[i] = Btn(date.Day.ToString(),()=>select(index),"link");
            button.Margin = new Thickness(2);
            button.MinHeight = 31;
            button.FontSize = 12;
            button.Padding = new Thickness(0);
            button.BorderThickness = new Thickness(1.5);
            button.Foreground = ColorOf(missing ? "Muted" : "Ink");
            if (known)
            {
                double ratio = Math.Sqrt(day.Tokens/(double)Math.Max(1,max));
                button.Background = new SolidColorBrush(Color.FromArgb((byte)(23+ratio*158),68,126,245));
                if (day.Tokens==0) button.BorderBrush=ColorOf("Edge");
            }
            else if (!missing) button.BorderBrush=ColorOf("Muted");
            AutomationProperties.SetName(button,text);
            AutomationProperties.SetHelpText(button,cost);
            button.MouseEnter += (_,_)=>Inspect();
            button.GotKeyboardFocus += (_,_)=> { Inspect(); panel.BringIntoView(); };
            button.PreviewKeyDown += (_,e)=> {
                int next = e.Key switch { Key.Right=>index+1, Key.Left=>index-1, Key.Up=>index-7, Key.Down=>index+7,
                    Key.Home=>0, Key.End=>days.Length-1, _=>index };
                if (next==index) return;
                buttons[Math.Clamp(next,0,days.Length-1)].Focus();
                e.Handled=true;
            };
            if (focus==index) button.Loaded += (_,_)=>button.Focus();
            if (!missing || index==0) Inspect();
            grid.Children.Add(button);
        }
        panel.Children.Add(grid);
        panel.Children.Add(Txt("蓝色越浓，Token 越多。无底色表示缺样。",12,"Muted"));
        var detail = Frame(Stack(readout,estimate),"Selected",10,13);
        detail.Margin = new Thickness(0,9,0,6);
        panel.Children.Add(detail);
        return panel;
    }
}
