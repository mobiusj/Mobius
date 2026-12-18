namespace Mobius;

public partial class Shell
{
    static Border Section(Tone tone,string icon,string title,FrameworkElement? action,params UIElement[] contents)
    {
        var symbol=Glyph(icon,18,tone.Ink);
        symbol.Margin=new Thickness(0,0,8,0);
        var header=Pair(Row(symbol,Single(title,15,"Ink",true)),action??new Border());
        header.Margin=Gap(9);
        var panel=Stack(header);
        foreach(var content in contents)panel.Children.Add(content);
        return Frame(panel);
    }

    static UniformGrid Cards(int columns=3)
    {
        var grid=new UniformGrid { Columns=columns,Margin=new Thickness(-5,0,-5,6) };
        grid.SizeChanged+=(_,_)=>grid.Columns=grid.ActualWidth<560?1:grid.ActualWidth<815?2:columns;
        return grid;
    }

    static CheckBox Switch(string title,bool on,Action? toggle=null,bool enabled=true)
    {
        var control=new CheckBox {IsChecked=on,IsEnabled=enabled,ToolTip=title};
        System.Windows.Automation.AutomationProperties.SetName(control,title);
        if(toggle!=null)control.Click+=(_,_)=> {
            // Live settings reflect confirmed state. A failed operation must not leave the switch flipped.
            control.IsChecked=on;
            toggle();
        };
        return control;
    }

    static Border SwitchLine(string title,string detail,bool on,Action toggle,bool enabled=true) =>
        Line(title,detail,Switch(title,on,toggle,enabled));

    static async Task<string> ChangeProxy(bool active,ProxyLease.Settings? confirmed)
    {
        if(active) { LocalNetwork.Proxy.Restore(); return "已关闭系统代理"; }
        using var core=Clash.Connect();
        var current=await core.Read();
        LocalNetwork.Proxy.Enable(current.Port,confirmed!);
        if(!LocalNetwork.Running) { LocalNetwork.RecoverProxy();throw new IOException("线路已退出"); }
        return "已启用系统代理";
    }

    Border ProxySwitch(Func<Func<Task<string>>,Task>? apply=null)
    {
        bool active=LocalNetwork.Proxy.Active;
        bool running=LocalNetwork.Running;
        apply??=Perform;
        var detail=running || active?"使用 Windows 代理设置的应用将走此线路":"请先开启本地代理服务";
        return SwitchLine("系统代理",detail,active,()=> {
            ProxyLease.Settings? confirmed=null;
            if(!active)
            {
                try { confirmed=LocalNetwork.Proxy.Current; }
                catch(IOException ex) { Notify(ex.Message); return; }
                if(ProxyLease.HasOtherProxy(confirmed) && MessageBox.Show(
                    $"Windows 正在使用其他代理。切换到 Mobius（{LocalAddress}）后，遵循系统代理的应用都会改用此线路。继续吗？",
                    "切换系统代理",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            }
            _=apply(()=>ChangeProxy(active,confirmed));
        },active || running);
    }

    static string LocalAddress => $"127.0.0.1:{LocalNetwork.Port}";

    Border TunSwitch()
    {
        bool active=data.Network?.Tun==true;
        return SwitchLine("虚拟网卡 · TUN",LocalNetwork.Elevated?LocalNetwork.StackName:"需以管理员身份运行",active,()=> {
            if(!active && !LocalNetwork.Elevated) {Notify("请以管理员身份启动 Mobius，再开启虚拟网卡。");return;}
            if(!active && MessageBox.Show("TUN 会改变系统路由。请先关闭其他客户端的 TUN，再确认启用。",
                "启用 Mobius 虚拟网卡",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            _=Perform(async ()=> {
                using var api=Clash.Connect();
                await api.SetTun(!active,LocalNetwork.StackName);
                return active?"虚拟网卡已关闭":"虚拟网卡已开启";
            });
        },LocalNetwork.Running);
    }

    UniformGrid ModeBar()
    {
        var bar=new UniformGrid { Rows=1 };
        foreach(var (key,name) in new[]{("rule","规则"),("global","全局"),("direct","直连")})
        {
            bool selected=key==data.Network?.Mode;
            var button=Btn(name,()=> {
                if(selected)return;
                _=Perform(async ()=> {
                    using var api=Clash.Connect();
                    await api.SetMode(key);
                    return "已切换至"+Mode(key);
                });
            },selected?"primary":"normal");
            button.Margin=new Thickness(2);
            button.IsEnabled=data.Network!=null;
            if(selected) { button.Background=ColorOf("#246CCA");button.Foreground=Brushes.White; }
            bar.Children.Add(button);
        }
        return bar;
    }

    string? preferredGroup;
    void ReviewRoute(Border review,NetworkInfo network,Selector group,string node,
        Func<Func<Task<string>>,Task> apply,ProjectWorkspace? project=null)
    {
        review.Child=null;
        if(group.Current==node)return;
        try
        {
            var lease=PreviewData?ServiceTestProxy??throw new IOException():LocalNetwork.Proxy;
            var plan=RouteSwitch.Preview(network,group,node,lease);
            var preview=Stack(Txt(plan.Impact));
            preview.Children.Add(Row(Btn("取消",()=>review.Child=null,"link"),Btn("确认切换",()=> {
                if(review.Child!=preview || !review.IsVisible)return;
                review.Child=null;
                preferredGroup=group.Name;
                _=apply(()=>plan.Apply(()=>project==null || CurrentProject==project));
            },"primary")));
            review.Child=preview;
        }
        catch(Exception){review.Child=Txt("无法核对订阅或系统代理，请检查权限后重试。");}
    }

    void PreviewSelection(ComboBox picker,Border review,NetworkInfo network,Selector group,Func<Func<Task<string>>,Task> apply)
    {
        picker.SelectionChanged+=(_,_)=> {
            if(picker.SelectedValue is not string node || node==group.Current)return;
            picker.SelectedValue=group.Current;
            ReviewRoute(review,network,group,node,apply);
        };
    }

    Border CurrentNode()
    {
        var content=Stack();
        var network=data.Network;
        var groups=network?.Groups??[];
        var initial=groups.FirstOrDefault(g=>g.Name==(network?.Mode=="global"?"GLOBAL":preferredGroup))??groups.FirstOrDefault();
        if(network==null || initial==null)
            content.Children.Add(Jump(Cyan,"\uE701","暂无可用代理组","导入配置，或启动已保存的线路",()=>Go("线路订阅")));
        else
        {
            var select=Picker(groups.Select(g=>g.Name),initial.Name);
            select.IsEnabled=network.Mode!="global";
            var summary=new Border();
            var options=new Border();
            var review=new Border();
            CancellationTokenSource? activeGroup=null;
            void DrawGroup(Selector group)
            {
                activeGroup?.Cancel();
                activeGroup?.Dispose();
                activeGroup=new CancellationTokenSource();
                var nodes=NodePicker(network,group.Options,group.Current);
                nodes.IsEnabled=group.Kind is "Selector" or "URLTest" or "Fallback";
                var detail=network.Nodes.GetValueOrDefault(group.Current);
                var label=Stack(Single(group.Current,14,"Ink",true),Single(detail==null?GroupKind(group.Kind):Protocol(detail)));
                var delay=DelayLabel(detail?.Delay);
                summary.Child=Pair(label,Row(delay,MeasureNode(network,group.Current,nodes,delay,activeGroup.Token)));
                options.Child=nodes;
                review.Child=null;
                PreviewSelection(nodes,review,network,group,Perform);
            }
            DrawGroup(initial);
            select.SelectionChanged+=(_,_)=> {
                if(select.SelectedIndex<0)return;
                var group=groups[select.SelectedIndex];
                preferredGroup=group.Name;
                DrawGroup(group);
            };
            var choices=Columns(Stack(Single("代理组"),select),Stack(Single("节点"),options));
            choices.Margin=new Thickness(0,9,0,0);
            content.Children.Add(summary);
            content.Children.Add(choices);
            content.Children.Add(review);
        }
        return Section(Cyan,"\uE701","当前节点",Btn("代理  ›",()=>Go("代理"),"soft"),content);
    }

    void NetworkPage()
    {
        var running=LocalNetwork.Running;
        var active=SubscriptionFile.Active;
        SubscriptionFile? current=null;
        if(active!=Guid.Empty)
        {
            try {current=SubscriptionFile.Load(active);}
            catch(Exception) {LocalNetwork.Record("无法读取当前订阅");}
        }
        var saved=File.Exists(LocalNetwork.Profile);
        void Toggle()
        {
            if(!running && !saved) {Go("线路订阅");return;}
            _=ChangeLocalNetwork(running?null:LocalNetwork.Profile);
        }
        FrameworkElement state=running || saved?Switch("本地代理服务",running,Toggle):Btn("导入订阅",Toggle,"primary");
        var subscription=Section(Azure,"\uE8C7","订阅",Btn("管理  ›",()=>Go("线路订阅"),"soft"),
            current==null?Stack(Txt(saved?"本地配置":"尚未添加订阅",16,"Ink",true),
                Txt(saved?$"上次应用 {File.GetLastWriteTime(LocalNetwork.Profile):MM-dd HH:mm}":"粘贴订阅链接或导入线路文件",12,"Muted")):SubscriptionSummary(current),
            Line("本地代理服务",running?$"应用可手动连接 {LocalAddress}":saved?"开启后可手动配置应用代理":"添加配置后即可开启",state));
        Add(Columns(subscription,CurrentNode()));
        var settings=Section(Indigo,"\uE968","网络设置",Btn("设置  ›",()=>Go("网络设置"),"link"),ProxySwitch(),TunSwitch());
        string explanation=data.Network?.Mode switch {
            "rule"=>"按配置中的规则依次匹配，交给对应的代理组。",
            "global"=>"进入此服务的请求都使用 GLOBAL 组所选节点。",
            "direct"=>"进入此服务的请求均直接连接目标。",
            _=>"启动线路后即可选择规则、全局或直连。"
        };
        var mode=Section(Sky,"\uE8AB","代理模式",Btn("规则  ›",()=>Go("规则"),"link"),ModeBar(),
            new Border { Margin=new Thickness(3,14,3,0),Child=Txt(explanation,13,"Muted") },
            Jump(Sky,"\uE9D2","线路测试","节点延迟和站点连通性",()=>Go("延迟测试")));
        Add(Columns(settings,mode));
        Add(TrafficDashboard());
    }
}
