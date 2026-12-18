using Microsoft.Web.WebView2.Wpf;

namespace Mobius;

public partial class Shell
{
    string quickTab="项目";
    string quickRange="today";
    Action? refreshPanelTheme, refreshPanelPrivacy, focusPanelSearch;
    internal WebView2? PanelBrowser {get;private set;}
    internal async Task VerifyPanel(string expectedFolder)
    {
        var popup = new Window {
            Width=440, Height=520, ShowInTaskbar=false, ShowActivated=false,
            WindowStartupLocation=WindowStartupLocation.Manual, Left=-10000, Top=-10000
        };
        quickTab="Agent";
        popup.Content=CreatePanel(popup);
        try
        {
            popup.Show();
            for(int i=0;i<200 && PanelBrowser?.IsVisible!=true;i++) await Task.Delay(100);
            if(PanelBrowser?.IsVisible!=true ||
                !string.Equals(PanelBrowser.CoreWebView2.Environment.UserDataFolder,expectedFolder,StringComparison.OrdinalIgnoreCase) ||
                await PanelBrowser.ExecuteScriptAsync("panelTab==='agents'")!="true")
                throw new InvalidDataException("快捷面板未就绪");
        }
        finally { popup.Close(); }
    }

    internal FrameworkElement CreatePanel(Window popup,Report? fixture=null)
    {
        var root=new DockPanel {Margin=new Thickness(10,6,10,8)};
        var tabs=new UniformGrid {Rows=1,Margin=Gap(7)};
        var pages=new Dictionary<string,string> { ["项目"]="项目",["Agent"]="客户端模型",["额度"]="账号",["用量"]="用量",["路由"]="请求路由",["Clash"]="Clash" };
        var content=Stack();
        var scrollPanel=new ScrollViewer {Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var host=new Grid();
        host.Children.Add(scrollPanel);
        var message=Single("",11.5,"Muted");
        var footer=Pair(message,Btn("打开主窗口  ›",()=>{popup.Close();Restore(HideProjects?"项目":pages[quickTab]);},"soft"));
        DockPanel.SetDock(footer,Dock.Bottom);
        footer.Margin=new Thickness(4,6,0,0);
        var report=fixture??data;
        WebView2? web=null;
        Task? startup=null;
        int ticket=0;
        bool closed=false;
        var brand=Row(Infinity(30),Txt("  Mobius",16,"Ink",true));
        var reload=IconButton("\uE72C","刷新当前栏目",()=>{});
        reload.Click+=(_,_)=>_=ShowTab(quickTab,true);
        var commands=Btn(HideProjects?"退出隐私":"隐私模式",()=>{},"soft");
        commands.Click += (_, _) => HideProjects = !HideProjects;
        refreshPanelPrivacy = () => {
            commandQuery?.Clear();
            commands.Content=HideProjects?"退出隐私":"隐私模式";
            _=ShowTab("项目");
            commandQuery?.Focus();
        };
        var top=Pair(brand,Row(commands,reload,
            IconButton("\uE8BB","收起",popup.Close)));
        top.Margin=Gap(5);
        DockPanel.SetDock(top,Dock.Top);
        root.Children.Add(top);
        DockPanel.SetDock(tabs,Dock.Top);
        root.Children.Add(tabs);
        root.Children.Add(footer);
        root.Children.Add(host);
        void RefreshTheme()
        {
            popup.Background=ColorOf("SkyBackground");
            RefreshInk(top);
            RefreshInk(footer);
            commands.Background=ColorOf("Soft");
            commands.Foreground=ColorOf("Primary");
            if(quickTab!="项目")return;
            string text=commandQuery?.Text??"";
            int caret=commandQuery?.CaretIndex??0;
            bool focused=commandQuery?.IsKeyboardFocused==true;
            _=ShowTab("项目");
            if(commandQuery==null)return;
            commandQuery.Text=text;
            commandQuery.CaretIndex=caret;
            if(focused)commandQuery.Focus();
        }
        void RequestUpdate(ProjectWorkspace project,RequestEvidence evidence)=>RefreshTasks();
        void Accepted(ProjectWorkspace project,ProjectBaseline baseline)=>RefreshTasks();
        void RefreshTasks()
        {
            if(quickTab=="项目" && commandQuery!=null)RefreshTheme();
        }
        RequestChanged+=RequestUpdate;
        TaskAccepted+=Accepted;
        focusPanelSearch=()=> {
            if(quickTab!="项目")_=ShowTab("项目");
            commandQuery?.Focus();
        };
        refreshPanelTheme=RefreshTheme;
        popup.Closed+=(_,_)=> {
            RequestChanged-=RequestUpdate;
            TaskAccepted-=Accepted;
            focusPanelSearch=refreshPanelTheme=refreshPanelPrivacy=null;
            closed=true;
            commandQuery=null;
            ticket++;
            web?.Dispose();
            if(PanelBrowser==web)PanelBrowser=null;
        };
        foreach(var label in pages.Keys)
        {
            var tab=Btn(label,()=>{if(label!=quickTab)_=ShowTab(label);},"link");
            tab.Padding=new Thickness(3,6,3,6);
            tab.Margin=new Thickness(2,0,2,0);
            tabs.Children.Add(tab);
        }
        void DrawUsage()
        {
            var ranges=new UniformGrid {Rows=1,Margin=Gap(6)};
            foreach(var (key,label) in new[]{("today","今天"),("7d","近 7 天"),("30d","近 30 天")})
                ranges.Children.Add(Btn(label,()=>{quickRange=key;_=ShowTab("用量",true);},key==quickRange?"primary":"link"));
            content.Children.Add(ranges);
            if(report.Stats is not Usage stats) { content.Children.Add(Txt("暂无用量统计，稍后可刷新。"));return; }
            var counters=new UniformGrid {Rows=1,Margin=Gap(5)};
            foreach(var (label,value) in new[]{("请求",stats.Calls),("Token",stats.Tokens),("会话",stats.Sessions),("错误",stats.Errors)})
                counters.Children.Add(Stack(Single(Number(value),17,"Primary",true),Single(label)));
            content.Children.Add(Frame(Stack(counters,Chart(stats.Series,65,false)),"Field",10));
            var models=Stack();
            foreach(var item in stats.Models.OrderByDescending(m=>m.Calls).Take(12))
            {
                models.Children.Add(Pair(Single(item.Name,13,"Ink"),Single(Number(item.Calls)+" 次")));
                models.Children.Add(Meter((double)item.Calls/Math.Max(1,stats.Calls),Azure));
            }
            if(models.Children.Count>0)content.Children.Add(Block("模型请求",models));
        }
        void DrawQuota()
        {
            if(HideProjects){content.Children.Add(Txt("账号与额度已隐藏"));return;}
            var rows=report.Quotas??[];
            var line=Single($"额度与余额  ·  {rows.Length}",13,"Ink",true);
            line.Margin=new Thickness(9,4,0,9);
            content.Children.Add(line);
            if(rows.Length==0) content.Children.Add(Frame(Txt(report.QuotaError.Length>0?report.QuotaError:"暂未读取到额度。添加账号后可在这里刷新。",13,"Muted")));
            foreach(var q in rows)
            {
                var name=Single(q.Name,14,"Ink",true);
                name.ToolTip=q.Name;
                var plan=q.Plan.Length>0?q.Plan:q.Windows.Any(w=>w.Name=="余额")?"":"订阅";
                var item=Stack(plan.Length==0?name:Pair(name,Tag(plan,true)));
                if(q.Failed)item.Children.Add(Txt("查询失败，请检查登录状态。",12,Rose.Ink));
                foreach(var w in q.Windows)
                {
                    var reset=w.Reset is {} date?$"  ·  {date.LocalDateTime:MM-dd HH:mm} 重置":"";
                    var tone=w.Remaining is <=20?Rose:Azure;
                    var row=Pair(Single(w.Name+reset),Single(w.Value,13,tone.Ink,true));
                    row.Margin=new Thickness(0,8,0,0);
                    item.Children.Add(row);
                    if(w.Remaining is double pct)item.Children.Add(Meter(pct/100,tone));
                }
                if(q.Windows.Length==0 && !q.Failed)item.Children.Add(Txt("服务商暂无额度数据",12,"Muted"));
                var card=Frame(item,"Field",12);
                card.Margin=Gap(7);
                content.Children.Add(card);
            }
        }
        void DrawClash()
        {
            var running=LocalNetwork.Running;
            var saved=File.Exists(LocalNetwork.Profile);
            var toggle=Switch("本地代理服务",running,()=>_=RunClash(async ()=> {
                if(running) {LocalNetwork.Stop();return "已停止";}
                return await StartSavedNetwork();
            }),running || saved);
            var service=Line("本地代理服务",running?LocalAddress:saved?"开启后可手动配置应用代理":"请先在主窗口添加线路订阅",toggle);
            content.Children.Add(Frame(Stack(service,ProxySwitch(RunClash)),"Field",10));
            if(report.Network is not NetworkInfo net)return;
            var modes=new UniformGrid {Rows=1,Margin=new Thickness(0,8,0,8)};
            foreach(var mode in new[]{"rule","global","direct"})
                modes.Children.Add(Btn(Mode(mode),()=>_=RunClash(async ()=>{
                    using var api=Clash.Connect();
                    await api.SetMode(mode);
                    return "已切换至"+Mode(mode);
                }),net.Mode==mode?"primary":"normal"));
            content.Children.Add(modes);
            foreach(var group in net.Groups.Where(g=>g.Kind is "Selector" or "URLTest" or "Fallback"))
            {
                var picker=NodePicker(net,group.Options,group.Current);
                picker.Margin=new Thickness(0,5,0,0);
                var review=new Border();
                PreviewSelection(picker,review,net,group,RunClash);
                var groupRow=Frame(Stack(Single(group.Name,13,"Ink",true),Pair(picker,MeasureNode(net,group.Current,picker)),review),"Field",10);
                groupRow.Margin=Gap(6);
                content.Children.Add(groupRow);
            }
        }
        async Task RunClash(Func<Task<string>> command)
        {
            if(writing || loading) {message.Text="正在刷新，请稍后重试";return;}
            host.IsEnabled=false;
            reload.IsEnabled=false;
            message.Text="正在应用…";
            try
            {
                await Perform(command);
                if(!closed && quickTab=="Clash")
                {
                    report=data;
                    content.Children.Clear();
                    DrawClash();
                    message.Text=notice.Text;
                }
            }
            finally {host.IsEnabled=true; if(!closed && quickTab=="Clash")reload.IsEnabled=true;}
        }
        async Task ShowTab(string label,bool refresh=false)
        {
            int current=++ticket;
            commandQuery=null;
            bool keep=label==quickTab && content.Children.Count>0;
            quickTab=label;
            reload.IsEnabled=false;
            reload.ToolTip="刷新"+label;
            System.Windows.Automation.AutomationProperties.SetName(reload,(string)reload.ToolTip);
            foreach(Button b in tabs.Children)
            {
                bool active=(string)b.Content==label;
                b.Background=active?ColorOf("Selected"):Brushes.Transparent;
                b.BorderBrush=active?ColorOf("Edge"):Brushes.Transparent;
                b.Foreground=ColorOf(active?"Primary":"Muted");
                b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            }
            if(!keep && !(refresh && web?.IsVisible==true))
            {
                if(web!=null)web.Visibility=Visibility.Collapsed;
                scrollPanel.Visibility=Visibility.Visible;
                scrollPanel.ScrollToTop();
                content.Children.Clear();
            }
            message.ToolTip=null;
            message.Text="正在读取…";
            try
            {
                if(label=="项目")
                {
                    content.Children.Clear();
                    try {ProjectCommands(popup,content);}
                    catch(Exception)
                    {
                        content.Children.Add(Txt("暂时无法读取项目，请检查本机权限后刷新。"));
                        message.Text="等待刷新";
                        return;
                    }
                    message.Text=commandsRegistered ? "可直接搜索项目和页面" : "可从主窗口或托盘打开面板";
                    return;
                }
                if(HideProjects)
                {
                    content.Children.Clear();
                    content.Children.Add(Frame(Txt("隐私模式 · 账号、额度与配置详情已隐藏")));
                    message.Text="已隐藏";
                    return;
                }
                if(label is "Agent" or "路由")
                {
                    if(web==null || startup?.IsFaulted==true)
                    {
                        if(web!=null) {host.Children.Remove(web);web.Dispose();}
                        PanelBrowser=web=NewBrowser();
                        host.Children.Add(web);
                        startup=InitializeManager(web,"agents",true);
                    }
                    await startup!;
                    if(current!=ticket)return;
                    var tab=label=="Agent"?"agents":"routing";
                    var result=await web.ExecuteScriptAsync($"(()=>{{setPanelTab('{tab}');document.documentElement.dataset.mobiusReady='true';return panelTab;}})()");
                    if(current!=ticket)return;
                    if(result!=JsonSerializer.Serialize(tab))throw new InvalidDataException();
                    scrollPanel.Visibility=Visibility.Collapsed;
                    web.Visibility=Visibility.Visible;
                    if(refresh)await web.ExecuteScriptAsync("window.mobiusRefresh()");
                }
                else
                {
                    if(fixture==null)
                    {
                        var snapshot=new Report {Time=DateTime.Now};
                        if(label!="Clash")snapshot.Port=await Task.Run(Gateway.Port);
                        if(current!=ticket)return;
                        if(label=="额度")snapshot.Quotas=await Gateway.Quotas(snapshot.Port,refresh,true);
                        if(label=="用量")snapshot.Stats=await Gateway.GetUsage(snapshot.Port,quickRange);
                        if(label=="Clash" && LocalNetwork.Running)
                            snapshot.Network=await Task.Run(async ()=> {using var api=Clash.Connect();return await api.Read();});
                        if(current!=ticket)return;
                        report=snapshot;
                    }
                    content.Children.Clear();
                    if(label=="额度")DrawQuota();
                    else if(label=="用量")DrawUsage();
                    else DrawClash();
                }
                if(current==ticket)message.Text=$"更新于 {DateTime.Now:HH:mm:ss}";
            }
            catch(Exception ex)
            {
                if(current!=ticket)return;
                message.Text=Report.Error(ex);
                message.ToolTip=message.Text;
            }
            finally { if(current==ticket)reload.IsEnabled=true; }
        }
        if(fixture!=null)_=ShowTab(quickTab);
        else popup.Loaded+=(_,_)=> {
            _=ShowTab(quickTab);
            tabs.Children.OfType<Button>().First(b=>(string)b.Content==quickTab).Focus();
        };
        var surface=new Border {Child=root};
        surface.SetResourceReference(Border.BackgroundProperty,"SkyBackground");
        return surface;
    }
}
