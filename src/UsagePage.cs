using System.Windows.Automation;
using System.Net.Http;

namespace Mobius;

public partial class Shell
{
    static readonly HttpClient UsageClient = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 24 * 1024 * 1024 };
    internal HttpMessageHandler? UsageReceiver { get; set; }
    int trendFocus = -1;
    UsageRange? usageSelection;
    UsageHistory? trendHistory;
    bool trendTokens, clientShare;
    string trendPeriod = "today";
    string TrendPeriodName => trendPeriod switch { "7d" => "近 7 天", "30d" => "近 30 天", _ => "今天" };

    void AddTrend(bool home = false) => Add(TrendPanel(home));

    FrameworkElement TrendPanel(bool home = false)
    {
        var panel = Stack();
        if (HideProjects || PreviewData && IsolatedDirectory == null) return panel;
        Border Message(string text)
        {
            var message = Frame(Pair(Txt(text), Ranges()));
            if (home) message.MinHeight = 387;
            return message;
        }
        bool costView = !home && page=="费用日历";
        CancellationTokenSource? reading = null;
        bool Current() => panel.IsVisible && !HideProjects && page == (home ? "总览" : costView ? "费用日历" : "用量");
        void Draw(UsageHistory history, string status)
        {
            panel.Children.Clear();
            if (!home && !costView && usageSelection is {} selection && history.Range.Contains(selection.Start))
            {
                var back = Btn("返回趋势", () => { usageSelection = null; Draw(history, status); }, "primary");
                var text = $"{TrendPeriodName}   /   {selection.Start:yyyy-MM-dd}";
                if (selection.End - selection.Start == TimeSpan.FromHours(1)) text += $"   {selection.Start:HH:mm}–{selection.End:HH:mm}";
                panel.Children.Add(Pair(Txt(text, 16, "Ink", true), back));
                panel.Children.Add(Txt(status,12,"Muted"));
                panel.Children.Add(UsageDetails(history.Slice(selection)));
                back.Loaded += (_, _) => back.Focus();
                return;
            }
            var ranges = Ranges();
            void Open(int index, UsageRange range)
            {
                if (!Current()) return;
                trendFocus = index;
                usageSelection = range;
                if (home) Go("用量");
                else { Draw(history, status); scroll.ScrollToHome(); }
            }
            if (costView)
            {
                panel.Children.Add(CostPanel(history, status, ranges, () => Draw(history,status),
                    month => { costMonth=month; _=Load(); }));
                return;
            }
            if (!home && commandModel!=null)panel.Children.Add(SelectedModel(commandModel, history));
            var chart = TrendCard(history, ranges, status, Open, () => Draw(history, status), home);
            if (home) { panel.Children.Add(chart); return; }
            var distribution = Distribution(history, () => Draw(history, status));
            panel.Children.Add(UsageLayout(chart, distribution));
            panel.Children.Add(UsageDetails(history));
        }
        StackPanel Ranges()
        {
            var options = Row();
            foreach (var (key, label) in new[] { ("today","今天"), ("7d","近 7 天"), ("30d","近 30 天") })
                options.Children.Add(TrendChoice(label, (!costView || costMonth == null) && trendPeriod == key, () => {
                    if (!Current() || (!costView || costMonth == null) && trendPeriod == key) return;
                    costMonth=null;
                    trendPeriod = key;
                    usageSelection = null;
                    trendFocus = -1;
                    _ = Load();
                }));
            return options;
        }
        async Task Load()
        {
            reading?.Cancel();
            using var request = reading = new CancellationTokenSource();
            var now = WalletNow();
            var range = UsageRange.For(trendPeriod, now.LocalDateTime);
            if (costView && costMonth is {} month && month < range.End)
                range = new(month,month.AddMonths(1) > range.End ? range.End : month.AddMonths(1));
            var file = Path.Combine(WorkspaceImport.Current, "usage.jsonl");
            var port = data.Port;
            bool online = port > 0 && !gatewayPaused && (!PreviewData || UsageReceiver != null);
            panel.Children.Clear();
            panel.Children.Add(Message("正在读取本机用量…"));
            try
            {
                using var fixture = PreviewData && UsageReceiver != null ? new HttpClient(UsageReceiver, false) : null;
                var history = await Task.Run(async () => online
                    ? await UsageHistory.ReadLedger(fixture ?? UsageClient, port, range, now, request.Token)
                    : UsageHistory.ReadLocal(file, range, now, request.Token));
                if (request.IsCancellationRequested || !Current()) return;
                trendHistory = history;
                Draw(history, online ? "本机用量" : "网关离线");
            }
            catch (Exception e)
            {
                if (request.IsCancellationRequested || !Current()) return;
                if (e is UnauthorizedAccessException or HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden })
                {
                    trendHistory = null;
                    panel.Children.Clear();
                    panel.Children.Add(Message("用量读取权限不足，请核对授权。"));
                    return;
                }
                try
                {
                    if (e is UsageClears.Unverified) throw;
                    if (trendHistory is {} prior && prior.Range == range && await Task.Run(() => UsageClears.Read().Empty))
                    {
                        if (request.IsCancellationRequested || !Current()) return;
                        Draw(prior, $"刷新失败 · 数据时间 {prior.AsOf:MM-dd HH:mm}");
                        return;
                    }
                    if (!online) throw new IOException();
                    var local = await Task.Run(() => UsageHistory.ReadLocal(file, range, now, request.Token));
                    if (request.IsCancellationRequested || !Current()) return;
                    trendHistory = local;
                    Draw(local, $"网关离线或刷新失败 · 本机记录 {local.AsOf:MM-dd HH:mm}");
                }
                catch (Exception failure)
                {
                    if (request.IsCancellationRequested || !Current()) return;
                    trendHistory = null;
                    panel.Children.Clear();
                    panel.Children.Add(Message(failure is UsageClears.Unverified ? "无法核实清除范围，已隐藏用量。请恢复网关后重试。" : "刷新失败，请检查本机记录并重试。"));
                }
            }
            finally { if (reading == request) reading = null; }
        }
        panel.Loaded += (_, _) => { if (Current() && reading == null && panel.Children.Count == 0) _ = Load(); };
        panel.IsVisibleChanged += (_, _) => {
            if (!panel.IsVisible)
            {
                if (reading != null) panel.Children.Clear();
                reading?.Cancel();
                if (HideProjects || page is not ("用量" or "总览" or "费用日历")) trendHistory = null;
            }
            else if (panel.IsLoaded && Current() && panel.Children.Count == 0) _ = Load();
        };
        panel.Unloaded += (_, _) => { reading?.Cancel(); panel.Children.Clear(); };
        return panel;
    }

    static Grid UsageLayout(FrameworkElement chart, FrameworkElement distribution)
    {
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new());
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.Children.Add(chart);
        layout.Children.Add(distribution);
        layout.SizeChanged += (_, _) => {
            bool narrow = layout.ActualWidth < 850;
            Grid.SetColumnSpan(chart, narrow ? 2 : 1);
            Grid.SetColumnSpan(distribution, narrow ? 2 : 1);
            Grid.SetColumn(distribution, narrow ? 0 : 1);
            Grid.SetRow(distribution, narrow ? 1 : 0);
            distribution.Margin = narrow ? new Thickness(0,12,0,0) : new Thickness(14,0,0,0);
        };
        return layout;
    }

    static Button TrendChoice(string label, bool active, Action select)
    {
        var button = Btn(label, select, active ? "primary" : "link");
        button.Padding = new Thickness(10,4,10,4);
        button.MinHeight = 29;
        if (active) AutomationProperties.SetItemStatus(button, "已选中");
        return button;
    }

    Border TrendCard(UsageHistory history, StackPanel ranges, string status, Action<int, UsageRange> open, Action draw, bool home)
    {
        bool hourly = trendPeriod == "today";
        var panel = Stack(Pair(Txt(home ? "用量趋势" : "请求与 Token",17,"Ink",true), ranges));
        var summary = new UniformGrid { Rows = 1, Margin = new Thickness(0,12,0,10) };
        var noData = history.Rows.Length == 0;
        void Metric(string name, string value)
        {
            var label = Txt(noData ? "—" : value, value.Length > 10 ? 15 : 19, "Ink", true);
            summary.Children.Add(Stack(label, Txt(name, 12, "Muted")));
        }
        Metric("请求次数", Number(history.Calls));
        Metric(history.HasSubtotal ? "Token 已知小计" : "Token 总量",
            history.CompleteTokens || history.HasSubtotal ? Number(history.Tokens) : "未知");
        Metric("估算费用", history.Estimate);
        Metric("平均首字响应", history.FirstResponse);
        panel.Children.Add(summary);
        var modes = Row();
        foreach (bool tokens in new[] { false, true })
            modes.Children.Add(TrendChoice(tokens ? "Token" : "请求数", trendTokens == tokens, () => { trendTokens = tokens; draw(); }));
        var dates = new List<UsageRange>();
        var points = new List<PlotPoint>();
        var buckets = history.Rows.ToLookup(r => hourly ? r.Local.Date.AddHours(r.Local.Hour) : r.Local.Date);
        for (var start = history.Range.Start; start < history.Range.End;)
        {
            var end = hourly ? start.AddHours(1) : start.AddDays(1);
            var span = new UsageRange(start, end);
            dates.Add(span);
            var slice = history with { Range = span, Rows = buckets[start].ToArray() };
            long? value = slice.Rows.Length == 0 || trendTokens && !slice.CompleteTokens ? null : trendTokens ? slice.Tokens : slice.Calls;
            var periodLabel = hourly ? $"{start:MM-dd HH:mm}–{end:HH:mm}" : $"{start:MM-dd}";
            string desc = slice.HasSubtotal && trendTokens ? slice.TokenSummary : value == null ? "无样本" : $"{value:N0} {(trendTokens ? "Token" : "次请求")}";
            points.Add(new(start.ToString(hourly ? "HH:mm" : "MM-dd"), periodLabel + " · " + desc, value));
            start = end;
        }
        var chart = new Grid();
        if (!noData) chart.Children.Add(AreaPlot(points.ToArray(), i => open(i, dates[i]), home ? 137 : 156, home ? -1 : trendFocus));
        if (!home) trendFocus = -1;
        modes.VerticalAlignment = VerticalAlignment.Top;
        modes.HorizontalAlignment = HorizontalAlignment.Left;
        modes.Margin = new Thickness(0,-6,0,0);
        chart.Children.Add(modes);
        if (noData)
        {
            var empty = Stack(Glyph("\uE9D2",25,"Blue"),Txt("该时段暂无请求。接入客户端后可在这里查看趋势。",13,"Muted"));
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(0,56,0,36);
            chart.Children.Add(empty);
        }
        panel.Children.Add(chart);
        var stats = new UniformGrid { Rows = 1 };
        void Stat(string label, string value) => stats.Children.Add(Stack(Txt(value,17,"Ink",true),
            Row(Glyph("\uE915",12,"#D34978"), Txt("  "+label,12,"Muted"))));
        Stat("请求成功率",history.SuccessRate);
        Stat("缓存读取占比",history.ReadShare);
        Stat("活跃客户端",noData ? "无样本" : history.ActiveClients.ToString());
        var band = Frame(stats, "Selected", 10, 13);
        band.Margin = new Thickness(0,8,0,6);
        panel.Children.Add(band);
        var last = history.Rows.FirstOrDefault();
        var time = last == null ? "" : $"   ·   最近记录 {last.Local:MM-dd HH:mm}";
        if (last != null && last.Local.Date < history.AsOf.Date) time += "（非今日）";
        string unknown = history.Unpriced > 0 ? $"   ·   {history.Unpriced} 次未计价" : "";
        unknown += history.TokenGaps;
        var active=Txt("实时 · 进行中 未知",12,"Muted");
        if(data.Port>0 && !gatewayPaused && engine.Alive)
            WhileVisible(active,async ()=> {
                int? count=null;
                int port=data.Port;
                try { count=await Task.Run(()=>Gateway.Port()==port ? Desk.Trace().Active : (int?)null); }
                catch(Exception) { }
                if(HideProjects || !active.IsVisible)return;
                active.Text=!gatewayPaused && data.Port==port && count>=0 ? $"实时 · 进行中 {count}" : "实时 · 进行中 未知";
            });
        panel.Children.Add(Pair(Txt($"{status}{time}{unknown}" + (history.Invalid == 0 ? "" : $"   ·   {history.Invalid} 条异常记录已略过"),12,"Muted"),active));
        var card = Frame(panel, "Field", 18, 20);
        if (home) card.MinHeight = 387;
        return card;
    }

    Border Distribution(UsageHistory history, Action draw)
    {
        var options = Row(TrendChoice("模型", !clientShare, () => { clientShare = false; draw(); }),
            TrendChoice("客户端", clientShare, () => { clientShare = true; draw(); }));
        var panel = Stack(Pair(Txt("分布",17,"Ink",true),options));
        var groups = history.Rows.GroupBy(r => clientShare ? r.Agent : r.Model)
            .Select(g => (g.Key, Value: trendTokens ? g.Sum(r => r.Tokens) : g.LongCount(r => !r.HandedOn),
                Partial: trendTokens && g.Any(r => !r.Complete)))
            .OrderByDescending(g => g.Value).ToArray();
        var total = groups.Sum(g => g.Value);
        foreach (var (name, value, partial) in groups.Take(5))
        {
            string label = partial ? value>0 ? $"已知小计 {Number(value)} Token" : "Token 未知" : $"{Number(value)} {(trendTokens ? "Token" : "次")}";
            var line = Pair(Single(name.Length == 0 ? "未知" : name,13,"Ink",true), Txt(label,12,"Muted"));
            line.Margin = new Thickness(0,16,0,4);
            panel.Children.Add(line);
            if(!partial || value>0)panel.Children.Add(Meter(value/(double)Math.Max(1,total),clientShare ? Plum : Azure));
        }
        if (groups.Length == 0) panel.Children.Add(Txt("暂无可用记录",13,"Muted"));
        if (groups.Length > 5) panel.Children.Add(Txt($"前 5 项，共 {groups.Length} 项",12,"Muted"));
        var link = Btn(clientShare ? "管理客户端" : "管理供应商", () => Go(clientShare ? "客户端模型" : "供应商"), "soft");
        link.Margin = new Thickness(0,16,0,0);
        panel.Children.Add(link);
        return Frame(panel,"Field",18,20);
    }

    FrameworkElement UsageDetails(UsageHistory history)
    {
        var panel = Stack();

        const int count = 20;
        void Show(int offset)
        {
            panel.Children.Clear();
            string tokens = history.TokenSummary;
            string totals = history.Rows.Length == 0 ? "无样本" : $"{history.Calls:N0} 次请求   /   {tokens}";
            var heading = Pair(Txt("请求明细",17,"Ink",true),Txt(totals,13,"Muted"));
            heading.Margin = Gap(8);
            panel.Children.Add(heading);
            if(history.TokenGaps.Length>0)panel.Children.Add(Txt("分项缺失"+history.TokenGaps,12,"Muted"));
            Grid RowOf(params string[] columns)
            {
                var grid = new Grid();
                double[] widths = [1.35,1.12,1.46,.85,1,.9,1.1];
                for (int i=0; i<columns.Length; i++)
                {
                    grid.ColumnDefinitions.Add(new() { Width = new GridLength(widths[i], GridUnitType.Star) });
                    var text = Txt(columns[i],12.5, i==3 && columns[i]=="失败" ? Rose.Ink : "Ink", i==2);
                    text.Margin = new Thickness(0,0,6,0);
                    Grid.SetColumn(text,i);
                    grid.Children.Add(text);
                }
                return grid;
            }
            panel.Children.Add(RowOf("本地时间","客户端","模型","结果","Token","首字","估算费用"));
            foreach (var row in history.Rows.Skip(offset).Take(count))
            {
                string outcome = row.HandedOn ? "转交" : row.Canceled ? "已取消" : row.Failed ? "失败" : row.Success ? "成功" : "未知";
                var item = RowOf(row.Local.ToString("MM-dd HH:mm:ss"),row.Agent,row.Model,outcome,row.TokenCell,
                    row.First > 0 && row.Success ? $"{row.First} ms" : "—", row.Amount);
                panel.Children.Add(new Border { Child = item, BorderThickness = new Thickness(0,0,0,1),
                    BorderBrush = ColorOf("Separator"), Padding = new Thickness(0,10,0,10) });
            }
            if (history.Rows.Length == 0) panel.Children.Add(Txt("该时段没有记录",13,"Muted"));
            if (history.Rows.Length <= count) return;
            var next = Btn("下一页", () => Show(offset + count), "soft");
            var prev = Btn("上一页", () => Show(offset - count), "link");
            next.IsEnabled = offset + count < history.Rows.Length;
            prev.IsEnabled = offset > 0;
            panel.Children.Add(Pair(Txt($"第 {offset/count+1} 页 · 共 {history.Rows.Length} 条记录"), Row(prev,next)));
        }
        Show(0);
        var card = Frame(panel,"Field",18,20);
        card.Margin = new Thickness(0,14,0,0);
        return card;
    }
}
