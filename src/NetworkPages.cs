namespace Mobius;

public partial class Shell
{
    void NetworkOffline()
    {
        var saved=File.Exists(LocalNetwork.Profile);
        var title=LocalNetwork.Running ? "控制器暂时无法访问" : "线路服务已停止";
        var panel=Card(title,IconButton("\uE72C","重新检测",()=>_=Reload()));
        if(saved && !LocalNetwork.Running)
            panel.Children.Add(Jump(Azure,"\uE768","启动已保存的配置",$"本机混合代理 · 127.0.0.1:{LocalNetwork.Port}",()=>_=ChangeLocalNetwork(LocalNetwork.Profile)));
        panel.Children.Add(Target(Sky,"线路订阅","添加线路","导入线路文件或粘贴订阅链接"));
        panel.Children.Add(Target(Indigo,"线路日志","运行日志","查看最近的操作结果"));
    }

    static string TrafficSize(long bytes) => bytes switch {
        >=1073741824=>$"{bytes/1073741824d:N2} GB", >=1048576=>$"{bytes/1048576d:N2} MB",
        >=1024=>$"{bytes/1024d:N1} KB", _=>$"{bytes} B"
    };

    void NetworkTable()
    {
        var target=page;
        bool log=target=="线路日志", live=target=="连接";
        if(!log && !LocalNetwork.Running) { NetworkOffline();return; }
        var filter=new TextBox { Tag="搜索"+target,MinHeight=32,Margin=new Thickness(0,0,8,0) };
        var panel=Card(log?"内核与操作日志":target);
        var status=Single("正在读取…");
        var actions=Row();
        var auto=Switch("自动刷新",true);
        bool paused=false;
        auto.Click+=(_,_)=>paused=auto.IsChecked!=true;
        if(live || log)actions.Children.Add(Row(Single("自动刷新  "),auto));
        if(log)actions.Children.Add(Btn("清空",()=> {LocalNetwork.ClearLog();Go(target);},"link"));
        void CloseConnection(string? id)
        {
            if(id==null && MessageBox.Show(this,"断开当前所有代理连接？","Mobius",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            _=Perform(async ()=> {using var core=Clash.Connect();await core.Disconnect(id);return "连接已断开";});
        }
        if(live)actions.Children.Add(Btn("断开全部",()=>CloseConnection(null),"link"));
        var bar=Pair(filter,actions);
        bar.Margin=new Thickness(0,8,0,6);
        panel.Children.Add(bar);
        panel.Children.Add(status);
        var list=Stack();
        var more=Btn("加载更多",()=>{},"soft");
        panel.Children.Add(list);
        panel.Children.Add(more);
        more.Visibility=Visibility.Collapsed;
        int limit=50;
        NetworkEntry[] rows=[];
        NetworkEntry[] visible=[];
        void Draw()
        {
            var text=filter.Text.Trim();
            var items=rows.Where(r=>text=="" || (r.Title+" "+r.Detail).Contains(text,StringComparison.OrdinalIgnoreCase)).Take(limit+1).ToArray();
            var old=visible;
            visible=items.Take(limit).ToArray();
            if(old.Length==0)list.Children.Clear();
            while(list.Children.Count>visible.Length)list.Children.RemoveAt(list.Children.Count-1);
            for(int i=0;i<visible.Length;i++)
            {
                var entry=visible[i];
                if(i<old.Length && old[i]==entry)continue;
                var title=Single(entry.Title,12.5,"Ink");
                title.ToolTip=entry.Title;
                var detail=Single(entry.Detail,12,"Muted");
                detail.ToolTip=entry.Detail;
                FrameworkElement row=live ? Pair(Stack(title,detail),Btn("断开",()=>CloseConnection(entry.Id),"link")) :
                    Pair(title,detail);
                if(!live)detail.MaxWidth=185;
                var container=new Border {Child=row,BorderThickness=new Thickness(0,0,0,1),BorderBrush=ColorOf("Separator"),Padding=new Thickness(3,8,3,8)};
                if(i<list.Children.Count)list.Children[i]=container;
                else list.Children.Add(container);
            }
            if(items.Length==0)list.Children.Add(Txt(text!=""?"没有匹配项":live?"当前没有活跃连接":"暂无记录",13,"Muted"));
            more.Visibility=items.Length>limit?Visibility.Visible:Visibility.Collapsed;
        }
        more.Click+=(_,_)=>{limit+=50;Draw();};
        filter.TextChanged+=(_,_)=>{limit=50;Draw();};
        bool pending=false;
        async Task Update()
        {
            if(paused || pending)return;
            pending=true;
            try
            {
                NetworkEntry[] next;
                if(log)
                {
                    next=LocalNetwork.Events();
                    status.Text=$"内存中保留最近 1,500 条 · 当前 {next.Length} 条";
                }
                else
                {
                    using var core=Clash.Connect();
                    if(live)
                    {
                        var traffic=await core.Connections();
                        next=traffic.Connections;
                        status.Text=$"{next.Length} 个连接    ↑ {TrafficSize(traffic.Up)}    ↓ {TrafficSize(traffic.Down)}";
                    }
                    else
                    {
                        next=await core.Rules();
                        status.Text=$"{next.Length:N0} 条规则 · 按匹配顺序排列";
                    }
                }
                if(paused || rows.SequenceEqual(next) && list.Children.Count>0)return;
                rows=next;
                Draw();
            }
            catch(Exception ex){status.Text=Report.Error(ex);}
            finally {pending=false;}
        }
        if(live || log)WhileVisible(panel,Update,2);
        else
        {
            actions.Children.Add(IconButton("\uE72C","刷新规则",()=>_=Update()));
            _=Update();
        }
    }

}
