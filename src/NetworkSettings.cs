namespace Mobius;

public partial class Shell
{
    static StackPanel SubscriptionSummary(SubscriptionFile item)
    {
        var title=Pair(Single(item.Name,15,"Ink",true),Tag(item.Address==null?"本地":"远程",true));
        var expiry=item.Expiry>0?DateTimeOffset.FromUnixTimeSeconds(item.Expiry).LocalDateTime.ToString("yyyy-MM-dd 到期"):"";
        var detail=Pair(Single($"{item.Updated.LocalDateTime:MM-dd HH:mm} 更新"),Single(expiry));
        detail.Margin=new Thickness(0,4,0,5);
        var panel=Stack(title,detail);
        if(item.Total>0)
        {
            double percent=(double)item.Used/item.Total;
            panel.Children.Add(Pair(Single($"{TrafficSize(item.Used)} / {TrafficSize(item.Total)}"),Single($"{percent:P0}",12,"Blue",true)));
            panel.Children.Add(Meter(percent,percent>.9?Rose:Sky));
        }
        else panel.Children.Add(Single(item.Address==null?"本地线路文件":"服务商未提供流量上限"));
        return panel;
    }

    void NetworkProfiles()
    {
        var entries=SubscriptionFile.List();
        var remote=entries.Where(e=>e.Address!=null).ToArray();
        var active=SubscriptionFile.Active;
        var name=new TextBox { Tag="名称（可选）",MaxLength=64,Width=145,MinHeight=34,Margin=new Thickness(0,0,8,0) };
        var address=new PasswordBox {MinHeight=34,Margin=new Thickness(0,0,8,0),Padding=new Thickness(8,5,8,5),ToolTip="服务商提供的订阅链接"};
        var hint=Single("粘贴订阅链接");
        hint.Margin=new Thickness(10,0,8,0);
        hint.IsHitTestVisible=false;
        address.PasswordChanged+=(_,_)=>hint.Visibility=address.Password.Length==0?Visibility.Visible:Visibility.Collapsed;
        var field=new Grid();
        field.Children.Add(address);
        field.Children.Add(hint);
        var import=Btn("导入",()=> {
            if(!Uri.TryCreate(address.Password.Trim(),UriKind.Absolute,out var url) || url.Scheme!="https" || url.UserInfo!="")
            { Notify("请粘贴以 https:// 开头的订阅链接。");return; }
            var label=name.Text;
            _=Perform(()=>SubscriptionFile.Download(url,label));
        },"primary");
        var title=Txt($"订阅与配置   {entries.Count}",16,"Ink",true);
        var update=IconButton("\uE72C","更新全部远程订阅",()=>_=Perform(async ()=> {
            int success=0;
            foreach(var item in remote)
            {
                try {await SubscriptionFile.Update(item.Id);success++;}
                catch(Exception ex) {LocalNetwork.Record($"{item.Name} · 更新失败 · {Report.Error(ex)}");}
            }
            return $"已更新 {success} 份，失败 {remote.Length-success} 份";
        }));
        update.IsEnabled=remote.Length>0;
        Add(Pair(title,Row(update,Btn("导入线路文件",ImportNetwork,"link"))));
        var bar=new DockPanel();
        bar.Children.Add(name);
        bar.Children.Add(Pair(field,import));
        Add(Frame(bar,"Field",10));
        var grid=Cards();
        foreach(var item in entries)
        {
            var selected=item.Id==active;
            var main=Clickable(SubscriptionSummary(item),"启用 "+item.Name,()=>_=Perform(()=>SubscriptionFile.Load(item.Id).Apply()),6);
            main.Background=Brushes.Transparent;
            main.BorderThickness=new Thickness(0);
            var buttons=Row();
            if(item.Address!=null) buttons.Children.Add(IconButton("\uE72C","更新订阅 · "+item.Name,()=>_=Perform(()=>SubscriptionFile.Update(item.Id))));
            if(!selected) buttons.Children.Add(Btn("移除",()=> {
                if(MessageBox.Show(this,$"移除配置“{item.Name}”？","Mobius",MessageBoxButton.OKCancel)==MessageBoxResult.OK)
                    _=Perform(()=> {SubscriptionFile.Remove(item.Id);return Task.FromResult("已移除配置");});
            },"link"));
            var card=Frame(Stack(main,Pair(Tag(selected?LocalNetwork.Running?"使用中":"已选择":"点击启用",selected),buttons)),"Field",10);
            card.Margin=new Thickness(5);
            if(selected)card.BorderBrush=ColorOf("#619BEA");
            grid.Children.Add(card);
        }
        if(entries.Count>0)body.Children.Add(grid);
        if(entries.Count==0)
            Add(Columns(Tile(Azure,"\uE8E5","已有文件","导入线路文件","选择服务商发来的文件",ImportNetwork),
                Tile(Cyan,"\uE71B","已有链接","添加订阅","粘贴服务商发来的链接",()=>address.Focus())));
        if(File.Exists(LocalNetwork.Profile))
        {
            var history=Section(Sky,"\uE777","配置恢复",null,
                Line("当前配置",$"应用于 {File.GetLastWriteTime(LocalNetwork.Profile):yyyy-MM-dd HH:mm}",Btn("重新启动",()=>_=ChangeLocalNetwork(LocalNetwork.Profile),"soft")));
            if(File.Exists(LocalNetwork.Profile+".bak"))
                ((StackPanel)history.Child).Children.Add(Line("上一份配置","切换回上次可用的配置",Btn("恢复",()=>_=ChangeLocalNetwork(LocalNetwork.Profile+".bak"),"link")));
            Add(history);
        }
    }

    void NetworkOptions()
    {
        Add(CorePicker());
        Add(Frame(SwitchLine("在线路由组使用本地代理","仅本次线路运行期间有效",DiscoveryRoute.discoveryProxy,()=> {
            try { DiscoveryRoute.SetDiscoveryProxy(!DiscoveryRoute.discoveryProxy);Render(); }catch(Exception){ Notify("请先启动本地代理服务。"); }
        })));
        var running=LocalNetwork.Running;
        var port=new TextBox { Text=LocalNetwork.Port.ToString(),Width=88,MaxLength=5,IsEnabled=!running };
        var stack=Picker(["mixed","system","gvisor"],LocalNetwork.StackName);
        stack.IsEnabled=data.Network?.Tun!=true;
        var level=Picker(["info","warning","error","debug","silent"],LocalNetwork.Level);
        var ipv6=Switch("IPv6",LocalNetwork.IPv6);
        var unified=Switch("统一延迟",LocalNetwork.Unified,enabled:!running);
        var save=Btn("应用设置",()=> {
            if(!int.TryParse(port.Text,out var selectedPort) || selectedPort is <1024 or >65535)
            {Notify("端口范围为 1024 至 65535");return;}
            var selectedLevel=(string)level.SelectedItem;
            var selectedStack=(string)stack.SelectedItem;
            bool useIPv6=ipv6.IsChecked==true, useUnified=unified.IsChecked==true;
            _=Perform(async ()=> {
                if(running)
                {
                    using var core=Clash.Connect();
                    await core.Configure("log-level",selectedLevel);
                    await core.Configure("ipv6",useIPv6);
                }
                LocalNetwork.Port=selectedPort;
                LocalNetwork.StackName=selectedStack;
                LocalNetwork.Level=selectedLevel;
                LocalNetwork.IPv6=useIPv6;
                LocalNetwork.Unified=useUnified;
                LocalNetwork.SaveOptions();
                return "线路偏好已保存";
            });
        },"primary");
        var system=Section(Sky,"\uE770","系统设置",null,TunSwitch(),ProxySwitch());
        var kernel=Section(Indigo,"\uE950","Clash 内核",save,
            Line("混合端口",running?"停止服务后可编辑":"HTTP / SOCKS5",port),Line("TUN 协议栈","关闭虚拟网卡后可选",stack),
            Line("IPv6","启用 IPv6 解析",ipv6),Line("统一延迟",running?"停止服务后可编辑":"统一测速口径",unified),Line("日志等级","",level));
        var advanced=Section(Plum,"\uE713","管理",null,
            Jump(Azure,"\uE8B7","配置与备份","切换订阅或恢复配置",()=>Go("线路订阅")),
            Jump(Sky,"\uE9D5","内核日志",data.Network?.Version??"查看近期操作",()=>Go("线路日志")),
            Jump(Cyan,"\uE838","网络与共享","设置模型网关出站代理",OpenNetworkSettings),
            Jump(Indigo,"\uE8B7","配置目录","查看本机线路文件",()=> {Directory.CreateDirectory(LocalNetwork.Folder);Open(LocalNetwork.Folder);}));
        system.Margin=Gap();
        Add(Columns(Stack(system,advanced),Stack(kernel)));
    }
}
