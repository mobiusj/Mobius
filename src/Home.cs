using System.Windows.Automation;

namespace Mobius;

public partial class Shell
{
    void Overview()
    {
        var trend = HomeTrend();
        trend.MinHeight = 387;
        var actions = Row();
        var table = Stack();
        Button primary;
        string current;
        void AddProject()
        {
            if (page != "总览" || DesktopBusy) return;
            Go("项目");
            if (!HideProjects && !editingProject) EditProject(true);
        }
        try
        {
            var recent = PreviewData && IsolatedDirectory == null ? [] : Projects.Recent.Take(3).ToArray();
            string Name(int i)
            {
                if (HideProjects) return $"私密项目 {i+1}";
                var project = recent[i];
                if (recent.Count(p => p.Alias == project.Alias) == 1) return project.Alias;
                return $"{project.Alias} · {Directory.GetParent(project.Root)?.Name} ({i+1})";
            }
            if (recent.Length == 0)
            {
                current = "尚未添加项目";
                primary = Btn("添加项目", AddProject, "primary");
                table.Children.Add(Frame(Line(current,"选择本机目录，绑定客户端后即可从这里继续工作。",
                    Btn("选择目录", AddProject, "soft"))));
            }
            else
            {
                current = Name(0);
                var step = ProjectStep(recent[0]);
                string label = step.Return ? "回到任务" : "继续项目";
                var selected = Single(current,13,"OnAction",true);
                selected.Margin = new Thickness(0,0,9,0);
                primary = Btn(Pair(selected,Txt(label+"   ›",13,"OnAction",true)), () => _ = RunProjectCommand(recent[0]), "primary");
                primary.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                primary.ToolTip = label;
                AutomationProperties.SetName(primary, label + "，" + current);
                actions.Children.Add(Btn("添加项目", AddProject, "link"));
                var history = HideProjects ? [] : Projects.ModelHistory();
                var detail = Txt("", 13, "Blue");
                detail.Visibility = Visibility.Collapsed;
                detail.Margin = new Thickness(0, 8, 0, 0);
                table.Children.Add(HomeRow(Single("项目名称"), Single("客户端"), Single("任务状态"), Single("回复耗时 · 近 30 天"), Single("操作"), true));
                for (int i = 0; i < recent.Length; i++)
                {
                    var project = recent[i];
                    var state = i == 0 ? step : ProjectStep(project);
                    var name = Name(i);
                    var run = Btn(state.Return ? "回到任务" : "继续", () => _ = RunProjectCommand(project), "link");
                    AutomationProperties.SetName(run, (state.Return ? "回到任务" : "继续项目") + " · " + name);
                    var status = HideProjects ? "已隐藏" : state.Status == project.ClientName ? "可继续" : state.Status;
                    var tone = i switch { 0 => Azure, 1 => Plum, 2 => Rose, _ => Cyan };
                    var icon = Frame(Glyph(Area("项目").Icon, 16, tone.Ink), tone.Paper, 7, 10);
                    icon.Margin = new Thickness(0, 0, 10, 0);
                    var identity = new DockPanel();
                    identity.Children.Add(icon);
                    identity.Children.Add(Single(name, 14, "Ink", true));
                    table.Children.Add(HomeRow(identity, Single(HideProjects ? "—" : project.ClientName,13,"Ink"),
                        Row(Txt("●  ", 11, state.Return ? "Blue" : "Success"), Single(status,13,"Ink")),
                        HideProjects ? Single("—") : ResponseTrend(history, project, name, detail, tone), run));
                }
                table.Children.Add(detail);
            }
        }
        catch (Exception)
        {
            current = "项目暂时不可用";
            primary = Btn("查看项目", () => Go("项目"), "primary");
            table.Children.Clear();
            table.Children.Add(Txt("请检查项目索引与本机权限。",13,"Muted"));
        }
        actions.Children.Add(Btn("全部项目", () => Go("项目"), "link"));
        var service = gatewayPaused ? "网关已暂停" : data.Time == default ? "正在检测" : data.Stats == null ? "网关离线" : "网关在线";
        var statusLink = Btn(service, () => Go("网关"), "link");
        var account = SubscriptionSummary();
        var title = Pair(Txt("工作空间",17,"Ink",true), statusLink);
        var art = WorkspaceSilk();
        var card = new Grid();
        card.RowDefinitions.Add(new() { Height = GridLength.Auto });
        card.RowDefinitions.Add(new());
        card.RowDefinitions.Add(new() { Height = GridLength.Auto });
        card.RowDefinitions.Add(new() { Height = GridLength.Auto });
        card.ColumnDefinitions.Add(new());
        card.ColumnDefinitions.Add(new());
        account.MinHeight = 103;
        account.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(art,1);
        Grid.SetColumnSpan(title,2);
        Grid.SetColumnSpan(account,2);
        Grid.SetColumnSpan(art,2);
        Grid.SetRow(account,2);
        card.Children.Add(title);
        card.Children.Add(art);
        card.Children.Add(account);
        var summary = Frame(card,"Field",17,20);
        var panel = UsageLayout(trend, summary);
        Grid.SetColumnSpan(primary,2);
        Grid.SetRow(primary,3);
        primary.MinHeight = 36;
        var top = new Border();
        Add(top);
        Add(panel);
        void ArrangeHome()
        {
            bool narrow = panel.ActualWidth < 850;
            if (narrow == (top.Child != null) && primary.Parent != null) return;
            top.Child = null;
            card.Children.Remove(primary);
            top.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
            Grid.SetColumnSpan(title,narrow ? 1 : 2);
            Grid.SetColumnSpan(account,narrow ? 1 : 2);
            Grid.SetColumnSpan(art,narrow ? 1 : 2);
            Grid.SetRowSpan(art,narrow ? 3 : 1);
            Grid.SetRow(art,narrow ? 0 : 1);
            Grid.SetColumn(art,narrow ? 1 : 0);
            art.Height = narrow ? 126 : 151;
            primary.Margin = new Thickness(0,narrow ? 0 : 9,0,0);
            if (narrow) top.Child = primary;
            else card.Children.Add(primary);
        }
        panel.SizeChanged += (_,_) => ArrangeHome();
        ArrangeHome();
        Add(Pair(Txt("最近项目", 17, "Ink", true), actions));
        Add(table);
        if (HideProjects) return;
        body.Children.Add(HomeShortcuts());
    }

    FrameworkElement HomeShortcuts()
    {
        // The two groups keep a common pitch on wide screens. When stacked, each
        // distributes its own cells across the full width without an empty slot.
        var cards = new Grid { Margin = new Thickness(-5, 5, -5, 4) };
        var resources = new UniformGrid { Rows = 1 };
        var connections = new UniformGrid { Rows = 1 };
        cards.ColumnDefinitions.Add(new() { Width = new GridLength(4, GridUnitType.Star) });
        cards.ColumnDefinitions.Add(new() { Width = new GridLength(3, GridUnitType.Star) });
        cards.RowDefinitions.Add(new() { Height = GridLength.Auto });
        cards.RowDefinitions.Add(new() { Height = GridLength.Auto });
        cards.Children.Add(resources);
        cards.Children.Add(connections);
        Grid.SetColumn(connections, 1);
        cards.SizeChanged += (_,_) => {
            bool wrap = cards.ActualWidth < 860;
            Grid.SetColumnSpan(resources, wrap ? 2 : 1);
            Grid.SetColumnSpan(connections, wrap ? 2 : 1);
            Grid.SetColumn(connections, wrap ? 0 : 1);
            Grid.SetRow(connections, wrap ? 1 : 0);
            connections.Margin = new Thickness(0,wrap ? 10 : 0,0,0);
        };
        Action<int?> Shortcut(string title, string icon, Tone tone, int? count, string unit, Action open, string? hint = null)
        {
            var caption = Single(title, 13, "Ink", true);
            caption.Margin = new Thickness(6,0,0,0);
            var heading = Row(Glyph(icon, 15, tone.Ink), caption);
            var number = Single("", 17, "Ink", true);
            var suffix = Single("");
            suffix.Margin = new Thickness(4,3,0,0);
            var total = Row(number, suffix);
            total.Margin = new Thickness(0,1,0,0);
            heading.HorizontalAlignment = total.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Btn(Stack(heading,total), open);
            button.ToolTip = hint ?? title;
            button.Margin = new Thickness(5,0,5,0);
            button.Padding = new Thickness(4,8,4,8);
            if (SystemParameters.HighContrast) button.Background = ColorOf("Paper");
            (resources.Children.Count < 4 ? resources : connections).Children.Add(button);
            void Display(int? value)
            {
                number.Text = value?.ToString("N0") ?? "—";
                suffix.Text = value.HasValue ? unit : "未读取";
                AutomationProperties.SetName(button, title + (value.HasValue ? $"，{value:N0} {unit}" : "，未读取"));
            }
            Display(count);
            return Display;
        }
        foreach (var (kind, icon, tone) in new[] {("MCP", "\uE968", Azure), ("技能", "\uE945", Plum), ("子代理", "\uE716", Cyan)})
            Shortcut(kind, icon, tone, data.Items?.Count(x => x.Kind == kind), "项", () => OpenCategory(kind), kind + " · 打开资源库");
        var scenes = Shortcut("场景工作台", "\uE8B7", Indigo, null, "份记录", () => Go("场景"));
        var targets = data.Items?.SelectMany(item => item.Targets.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();
        Shortcut("Agent 接入", Area("客户端模型").Icon, Azure, targets, "个分配目标", () => Go("客户端模型"));
        var providers = Shortcut("添加供应商", Area("供应商").Icon, Plum, null, "个已配置", () => ChooseProvider(""));
        var groups = Shortcut("请求路由", Area("请求路由").Icon, Cyan, null, "个路由组", () => Go("请求路由"));
        if (!PreviewData || IsolatedDirectory != null) cards.Loaded += async (_,_) => {
            if (HideProjects || !cards.IsVisible) return;
            var counts = await Task.Run(() => {
                int? saved = null, configured = null, routes = null;
                try { saved = SavedScenes().Count; } catch (Exception) { }
                try { (configured,routes) = Gateway.ConfigurationCounts(); } catch (Exception) { }
                return (saved,configured,routes);
            });
            if (HideProjects || page != "总览" || !cards.IsVisible) return;
            scenes(counts.saved);
            providers(counts.configured);
            groups(counts.routes);
        };
        return cards;
    }

    FrameworkElement HomeTrend()
    {
        if (!HideProjects) return TrendPanel(true);
        var hidden = Stack(Glyph("", 28, "Blue"), Txt("用量已隐藏", 16, "Muted"));
        hidden.VerticalAlignment = VerticalAlignment.Center;
        hidden.HorizontalAlignment = HorizontalAlignment.Center;
        return Frame(hidden, "Field", 18, 20);
    }

    static FrameworkElement ResponseTrend(ModelTask[] history, ProjectWorkspace project, string name, TextBlock detail, Tone tone)
    {
        var samples = history.Where(t => t.ProjectId == project.Id && t.RunId != Guid.Empty && t.Attempt > 0 &&
            double.IsFinite(t.ResponseMs) && t.ResponseMs >= 0).DistinctBy(t => t.RunId).Take(10)
            .Reverse().Select(t => t.ResponseMs).ToArray();
        if (samples.Length == 0) return Single("无样本");
        var label = $"{name} · 最近 {samples.Length} 次回复耗时";
        string last = $"{samples[^1]:0.##} ms";
        var text = label + "（从早到晚）  " + string.Join("、", samples.Select(n => n.ToString("0.##"))) + " ms";
        var content = new DockPanel();
        var value = Single(last, 12, "Ink");
        DockPanel.SetDock(value, Dock.Right);
        content.Children.Add(value);
        if (samples.Length > 1)
        {
            var peak = Math.Max(1, samples.Max());
            var line = new StreamGeometry();
            using (var path = line.Open())
            {
                Point At(int i) => new(i * 82d / (samples.Length - 1), 23 - samples[i] / peak * 21);
                path.BeginFigure(At(0),false,false);
                for (int i = 1; i < samples.Length; i++) path.LineTo(At(i),true,true);
            }
            var chart = new Canvas { Width = 82, Height = 25 };
            chart.Children.Add(new System.Windows.Shapes.Path { Data = line, Stroke = ColorOf(tone.Ink),
                StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
            content.Children.Add(new Viewbox { Child = chart, Height = 25, Margin = new Thickness(1,0,9,0) });
        }
        var button = Btn(content, () => {
            detail.Visibility = detail.Text == text && detail.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            detail.Text = text;
        }, "link");
        button.Padding = new Thickness(2,0,3,0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.MaxWidth = 165;
        button.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(button, label + " · " + last);
        return button;
    }

    static Border HomeRow(FrameworkElement name, FrameworkElement client, FrameworkElement state,
        FrameworkElement history, FrameworkElement action, bool header = false)
    {
        var grid = new Grid();
        foreach (double weight in new[] { 2.4, 1.3, 1.6, 1.65, 1.0 })
            grid.ColumnDefinitions.Add(new() { Width = new GridLength(weight, GridUnitType.Star) });
        foreach (var cell in new[] {name, client, state, history, action})
        {
            Grid.SetColumn(cell, grid.Children.Count);
            cell.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(cell);
        }
        action.HorizontalAlignment = HorizontalAlignment.Right;
        if (header) action.Margin = new Thickness(0,0,12,0);
        return new Border { Child = grid, Padding = new Thickness(0,header ? 0 : 9,0,9),
            BorderBrush = ColorOf("Separator"), BorderThickness = new Thickness(0,0,0,1) };
    }
}
