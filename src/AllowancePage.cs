using System.Windows.Automation;
using System.Windows.Threading;

namespace Mobius;

public partial class Shell
{
    void DrawAllowances(Report report, StackPanel region, Allowance[] windows, WalletLedger? ledger,
        bool busy, Action<Allowance> select)
    {
        var now = WalletNow();
        var target = busy ? null : alertTarget;
        if (!busy) alertTarget = null;
        var reminder = target == null ? null : windows.FirstOrDefault(a => a.Unique && a.Owner != null && a.Key == target);
        if (target != null && reminder == null) Notify("提醒中的窗口已变化，请刷新并核对当前账号。");
        var picked = reminder ?? windows.FirstOrDefault(a => a.Owner?.Reference != null && a.Owner.Reference == commandAccount)
            ?? windows.FirstOrDefault(a => a.Key == selectedAllowance);
        if (picked == null && !busy) selectedAllowance = null;
        if (reminder != null) selectedAllowance = reminder.Key;
        var current = picked ?? windows.Where(a => a.Current(now) && ledger?.Cycles.GetValueOrDefault(a.Key)?.Samples.Count >= 3)
            .MinBy(a => a.Window.Remaining) ?? LowestAllowance(report, now) ?? windows.FirstOrDefault();
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        var rows = Stack();
        rows.Loaded += (_, _) => clock.Start();
        rows.Unloaded += (_, _) => clock.Stop();
        if (current != null)
        {
            var trend = AllowanceTrend(current, ledger, clock, busy);
            var balance = BalancePanel(current, clock, reminder != null);
            var chart = new Grid { Margin = Gap(14) };
            chart.ColumnDefinitions.Add(new() { Width = new GridLength(2, GridUnitType.Star) });
            chart.ColumnDefinitions.Add(new());
            chart.RowDefinitions.Add(new() { Height = GridLength.Auto });
            chart.RowDefinitions.Add(new() { Height = GridLength.Auto });
            chart.Children.Add(trend);
            chart.Children.Add(balance);
            chart.SizeChanged += (_, _) => {
                bool narrow = chart.ActualWidth < 825;
                Grid.SetColumnSpan(trend, narrow ? 2 : 1);
                Grid.SetColumnSpan(balance, narrow ? 2 : 1);
                Grid.SetColumn(balance, narrow ? 0 : 1);
                Grid.SetRow(balance, narrow ? 1 : 0);
                balance.Margin = narrow ? new Thickness(0,12,0,0) : new Thickness(14,0,0,0);
            };
            region.Children.Add(chart);
        }
        var header = Pair(Txt("账号与窗口", 17, "Ink", true), ledger == null ? new Border() : AlertSettings(ledger));
        header.Margin = Gap(6);
        rows.Children.Add(header);
        foreach (var entry in windows)
        {
            string title = entry.Title + (entry.Window.Pool.Length > 0 ? "   ·   共享池" : "");
            var value = Txt(entry.Window.Value, 15, entry.Window.Remaining <= 15 ? Rose.Ink : "Blue", true);
            var updated = entry.Card.ReadAt is {} at ? $"更新 {at.LocalDateTime:MM-dd HH:mm}" : "更新时间未知";
            var subtitle = !entry.Unique ? "窗口重复或缺少名称，请刷新核对。" : updated;
            var name = Stack(Txt(entry.Account, 13, "Ink", true), Txt(subtitle, 12, "Muted"));
            var label = Stack(Txt(title,13,"Ink",true), Txt(ResetLabel(entry.Window),12,"Muted"));
            var line = Pair(Columns(name, label), value);
            var button = Clickable(line, $"查看窗口 · {entry.Account} · {title} · {entry.Window.Value} · {subtitle}",
                () => select(entry), 10);
            button.ToolTip = null;
            button.Margin = new Thickness(0,1,0,1);
            button.Background = entry == current ? ColorOf("Selected") : Brushes.Transparent;
            button.BorderThickness = new Thickness(0);
            if (entry == current) AutomationProperties.SetItemStatus(button,"已选中");
            rows.Children.Add(button);
        }
        foreach (var account in report.Subscriptions ?? [])
        {
            string state = account.Enabled ? "已启用" : "已停用";
            var card = report.Quotas?.FirstOrDefault(q => q.Owner(report) == account);
            if (card is { Failed: false, Windows.Length: > 0 } && account.Enabled) continue;
            string hint = card?.Failed == true ? "查询失败，检查账号登录状态" : "暂无额度记录";
            rows.Children.Add(Jump(Azure, "\uE77B", $"{account.Name} · {account.Mask}   {account.Plan}",
                $"{state} · {hint}", () => ManageSubscription(account.Provider)));
        }
        if (windows.Length == 0)
        {
            if (busy) rows.Children.Add(Txt("正在读取额度…", 13, "Muted"));
            else if (report.Port < 1 || report.Quotas == null)
                rows.Children.Add(Target(Rose,"网关管理","检查网关","连接本机网关后可读取订阅额度"));
            else if (report.Subscriptions is not { Length: > 0 })
                rows.Children.Add(Target(Azure,"订阅平台","添加首个订阅","选择平台并登录"));
        }
        var detail = Frame(rows, "Field", 16, 20);
        detail.Margin = Gap();
        region.Children.Add(detail);
    }

    Border AllowanceTrend(Allowance entry, WalletLedger? ledger, DispatcherTimer clock, bool busy)
    {
        var window = entry.Window;
        var read = entry.Card.ReadAt;
        var cycle = ledger?.Cycles.GetValueOrDefault(entry.Key);
        if (cycle?.Reset != window.Reset || entry.Owner == null || !entry.Unique) cycle = null;
        var duration = new TextBox { Text = taskMinutes, Width = 58, MaxLength = 5, ToolTip = "预计任务时长（分钟）",
            VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(duration, (string)duration.ToolTip);
        var header = Pair(Txt("消耗趋势",17,"Ink",true), Row(Txt("任务  ",12,"Muted"),duration,Txt("  分钟",12,"Muted")));
        var caption = Txt($"{entry.Account}   /   {entry.Title}",13,"Muted");
        var message = Txt("",13,"Blue",true);
        string Prediction()
        {
            var now = WalletNow();
            if (busy) return "正在读取额度…";
            if (window.Remaining == null) return $"{window.Value} · 剩余比例未知";
            if (entry.Owner == null) return "账号待确认，无法预测";
            if (!entry.Unique) return "窗口重复或缺少名称，请刷新核对。";
            if (window.Reset <= now) return "已到重置时间，请刷新额度";
            if (read == null) return "更新时间未知，无法预测";
            if (read > now || cycle?.Conflict != null) return "采样时间倒退或冲突，等待新样本";
            if (now-read > TimeSpan.FromMinutes(15)) return "样本已过期，请刷新额度";
            if (window.Remaining == 0) return "本窗口额度已用尽";
            if (window.Reset == null) return "重置时间未知，无法预测";
            if (!int.TryParse(duration.Text, out int minutes) || minutes <= 0) return "请填写正整数分钟";
            if (cycle == null) return "本机样本不可读，无法预测";
            var estimate = cycle.Forecast(now, minutes);
            if (estimate.Length > 0) return estimate;
            if (cycle.Samples.Count >= 3 && cycle.Samples[^1].Time-cycle.Samples[0].Time >= TimeSpan.FromMinutes(15))
                return "未测得持续消耗，暂不预测";
            return "样本不足，需同周期至少 3 个样本，跨度至少 15 分钟";
        }
        message.Text = Prediction();
        duration.TextChanged += (_,_) => { taskMinutes = duration.Text; message.Text = Prediction(); };
        clock.Tick += (_,_) => message.Text = Prediction();
        var panel = Stack(header, caption);
        if (cycle is { Samples.Count: > 1 } && window.Remaining != null && cycle.Conflict == null)
        {
            var points = cycle.Samples.Select(p => new PlotPoint(p.Time.LocalDateTime.ToString("HH:mm"),
                $"{p.Time.LocalDateTime:MM-dd HH:mm} · 剩余 {p.Remaining:0.#}%", p.Remaining)).ToArray();
            var detail = Txt("按采样顺序显示余量，选择数据点查看区间消耗。",12,"Muted");
            void Inspect(int index)
            {
                var change = index == 0 ? "起始读数" : $"较上次消耗 {points[index-1].Value-points[index].Value:0.#} 个百分点";
                detail.Text = $"样本 {index+1} / {points.Length}   ·   {points[index].Description}   ·   {change}";
            }
            panel.Children.Add(AreaPlot(points, Inspect, 146));
            panel.Children.Add(detail);
        }
        else
        {
            var empty = Txt(window.Remaining == null ? "暂无可绘制的余量" : "等待同一窗口的下一次读数", 14, "Muted");
            empty.TextAlignment = TextAlignment.Center;
            empty.Margin = new Thickness(0,68,0,68);
            panel.Children.Add(empty);
        }
        var band = Frame(message, "Selected", 12, 13);
        band.Margin = new Thickness(0,8,0,0);
        panel.Children.Add(band);
        return Frame(panel, "Field", 18, 20);
    }

    static string ResetLabel(Gateway.WindowQuota window) => window.Reset is {} end
        ? $"{end.LocalDateTime:MM-dd HH:mm} 重置" : "重置时间未知";

    Border BalancePanel(Allowance entry, DispatcherTimer clock, bool reminder)
    {
        var window = entry.Window;
        var ring = AllowanceRing(window, 150);
        ring.Margin = new Thickness(0,10,0,8);
        var reset = Txt(ResetLabel(window), 14, "Ink", true);
        var left = Txt("", 12, "Muted");
        reset.TextAlignment = left.TextAlignment = TextAlignment.Center;
        void Countdown()
        {
            if (window.Reset is not {} end) return;
            var time = end - WalletNow();
            left.Text = time <= TimeSpan.Zero ? "已到重置时间" : $"{(int)time.TotalHours} 小时 {time.Minutes} 分后重置";
        }
        Countdown();
        clock.Tick += (_,_) => Countdown();
        var manage = Btn(ring, () => ManageSubscription(entry.Card.Provider), "link");
        manage.Padding = new Thickness(0);
        AutomationProperties.SetName(manage, $"剩余额度 {window.Value} · {entry.Account} · {entry.Title} · {reset.Text} · 管理订阅");
        var action = Btn("管理订阅", () => ManageSubscription(entry.Card.Provider), "soft");
        action.Margin = new Thickness(0,12,0,0);
        var info = Stack(reset, left, action);
        info.VerticalAlignment = VerticalAlignment.Center;
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new());
        layout.ColumnDefinitions.Add(new());
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.Children.Add(manage);
        layout.Children.Add(info);
        layout.SizeChanged += (_,_) => {
            var horizontal = layout.ActualWidth > 450;
            Grid.SetColumnSpan(manage, horizontal ? 1 : 2);
            Grid.SetColumnSpan(info, horizontal ? 1 : 2);
            Grid.SetColumn(info, horizontal ? 1 : 0);
            Grid.SetRow(info, horizontal ? 0 : 1);
        };
        var panel = Stack(Txt("剩余额度",17,"Ink",true), layout);
        if (reminder)
        {
            panel.Children.Insert(0, Txt($"提醒定位 · {entry.Owner?.Mask} · {entry.Title}", 13, "Blue", true));
            manage.Loaded += (_,_) => { manage.Focus(); manage.BringIntoView(); };
        }
        return Frame(panel, "Field", 18, 20);
    }
}
