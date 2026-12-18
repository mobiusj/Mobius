namespace Mobius;

public partial class Shell
{
    record Destination(string Group, string Title, string Icon, params (string Key,string Label)[] Tabs);

    static readonly Destination[] destinations = {
        new("使用", "Home", "\uE80F", ("总览","Home")),
        new("使用", "项目", "\uE838", ("项目","项目空间"),("场景","场景工作台")),
        new("使用", "Agent", "\uE756", ("客户端模型","Agent")),
        new("使用", "官方订阅", "\uE77B", ("账号","账号与额度"), ("订阅平台","添加订阅")),
        new("使用", "资源库", "\uE8B7", ("资源编辑","资源管理"), ("本机资源","本机资源"), ("资源库","资源分配")),
        new("使用", "会话", "\uE8BD", ("会话","历史会话"), ("作品","作品")),
        new("模型与网络", "供应商", "\uE8D7", ("供应商","已配置"), ("配置","客户端预设")),
        new("模型与网络", "路由", "\uE8AB", ("请求路由","请求路径"), ("路由组","我的路由组")),
        new("模型与网络", "网关", "\uE968", ("网关","概览"), ("网关管理","接入设置")),
        new("模型与网络", "Clash 线路", "\uE774", ("Clash","首页"), ("代理","代理"), ("线路订阅","订阅"),
            ("连接","连接"), ("规则","规则"), ("线路日志","日志"), ("延迟测试","测试"), ("网络设置","设置")),
        new("观测与扩展", "用量", "\uE9D2", ("用量","趋势"), ("费用日历","费用日历"), ("请求明细","请求与费用")),
        new("观测与扩展", "脱敏", "\uEA18", ("隐私脱敏","脱敏")),
        new("观测与扩展", "插件", "\uEA86", ("插件","插件")),
        new("", "设置", "\uE713", ("桌面外观","桌面外观"), ("外部访问","外部访问"), ("网关设置","偏好与备份"), ("诊断","运行诊断"), ("关于","关于 Mobius"))
    };

    readonly WrapPanel tabs = new() { Margin = new Thickness(22,0,16,12) };
    static Destination Area(string key) => destinations.First(d => d.Tabs.Any(t => t.Key==key));

    string previousPage = "总览";

    void DrawTabs()
    {
        var area = Area(page);
        heading.Text = area.Title;
        heading.ToolTip = area.Group.Length==0 ? null : area.Group;
        tabs.Children.Clear();
        tabs.Visibility = area.Tabs.Length>1 ? Visibility.Visible : Visibility.Collapsed;
        string[] networkIcons=["\uE80F","\uE701","\uE8C7","\uE774","\uE8AB","\uE9D5","\uE9D2","\uE713"];
        foreach (var tab in area.Tabs)
        {
            bool active = tab.Key==page;
            var item = Btn(tab.Label,()=>Go(tab.Key),active?"soft":"link");
            if(area.Title=="Clash 线路")
            {
                var color=active?"Primary":"Muted";
                item.Content=Row(Glyph(networkIcons[tabs.Children.Count],14,color),Txt("  "+tab.Label,13,color,true));
                item.Background=ColorOf(active?"Selected":"Field");
                item.BorderBrush=ColorOf("White");
                item.Padding=new Thickness(10,7,10,7);
                System.Windows.Automation.AutomationProperties.SetName(item,tab.Label);
            }
            item.Foreground=ColorOf(active?"Primary":"Ink");
            item.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            item.Margin=new Thickness(0,0,5,3);
            if(active) { item.Background=ColorOf("Selected"); item.BorderBrush=ColorOf("#99FFFFFF"); }
            tabs.Children.Add(item);
        }
    }

    IEnumerable<(string Name,string Target)> SearchTargets()
    {
        foreach(var area in destinations)
        foreach(var tab in area.Tabs)
        {
            var title = area.Title==tab.Label ? area.Title : $"{area.Title}   /   {tab.Label}";
            yield return (title,tab.Key);
        }

    }
}
