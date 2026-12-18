namespace Mobius;

public partial class Shell
{
    string resourceQuery = "";
    string resourceKind = "全部";

    void OpenCategory(string category)
    {
        resourceQuery="";
        resourceKind=category;
        Go("资源库");
    }
    void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute=true }); }
        catch (Exception) { Notify("无法打开，请检查安装位置和系统关联。"); }
    }
    void LibraryPage()
    {
        if(data.Items==null)
        {
            Add(Block("共享资源",Target(Sky,"资源编辑","打开资源管理",data.LibraryError)));
            return;
        }
        var categories=new[]{"全部","MCP","技能","子代理"};
        Tone[] tones={Azure,Sky,Cobalt,Plum};
        var icons=new[]{"\uE8B7","\uE968","\uE945","\uE716"};
        var tiles=categories.Select((category,index)=> {
            var items=data.Items.Where(item=>index==0 || item.Kind==category).ToArray();
            return Tile(tones[index],icons[index],category,Number(items.Length),
                $"已分配 {items.Count(i=>i.Targets.Length>0)} 项",()=>OpenCategory(category));
        });
        body.Children.Add(Tiles(tiles.ToArray()));
        var assigned=data.Items.Count(i=>i.Targets.Length>0);
        var repeats=data.Items.GroupBy(x=>(x.Kind,x.Name)).Count(g=>g.Count()>1);
        Add(Block("资源检查",Line($"{assigned} 项已分配 · {data.Items.Count-assigned} 项未分配",$"同类重名 {repeats} 项。分配表示哪些本地客户端可以使用资源。",Btn("管理资源",()=>Go("资源编辑"),"soft"))));
        if(!PreviewData){var matrix=Stack();body.Children.Add(matrix);Matrix(matrix);return;}
        var header=Card("共享资源",Btn("编辑资源",()=>ShowManager("library"),"soft"));
        var kind=Picker(categories,resourceKind);
        kind.Width=135;
        kind.Margin=new Thickness(10,0,0,0);
        var search=new TextBox { Text=resourceQuery,VerticalContentAlignment=VerticalAlignment.Center,MinHeight=34,ToolTip="查找资源或目标客户端" };
        var filters=Pair(search,kind);
        filters.Margin=new Thickness(0,6,0,0);
        header.Children.Add(Txt("搜索名称或客户端",12,"Muted"));
        header.Children.Add(filters);
        var shown=Txt("",12,"Muted");
        var list=Card("分配明细",shown);
        void Filter()
        {
            resourceQuery=search.Text.Trim();
            resourceKind=kind.SelectedItem as string ?? "全部";
            var filtered=data.Items.Where(x=>(kind.SelectedIndex<1 || x.Kind==(kind.SelectedItem as string)) &&
                (x.Name+" "+x.Targets).Contains(resourceQuery,StringComparison.OrdinalIgnoreCase)).ToList();
            list.Children.RemoveRange(1,list.Children.Count-1);
            shown.Text=$"共 {filtered.Count} 项";
            if(filtered.Count==0) list.Children.Add(Txt("没有匹配的资源。",13,"Muted"));
            int offset=0;
            var more=Btn("加载更多",()=>{},"link");
            void AppendPage()
            {
                list.Children.Remove(more);
                foreach(var item in filtered.Skip(offset).Take(30))
                {
                    int index=Array.IndexOf(categories,item.Kind);
                    list.Children.Add(Jump(tones[index],icons[index],item.Name,
                        item.Kind+" · "+(item.Targets.Length>0?item.Targets:"未分配"),()=>Go("资源编辑")));
                }
                offset+=30;
                if(offset<filtered.Count)list.Children.Add(more);
            }
            more.Click+=(_,_)=>AppendPage();
            AppendPage();
        }
        kind.SelectionChanged+=(_,_)=>Filter();
        search.TextChanged+=(_,_)=>Filter();
        Filter();
    }
    void GatewayPage()
    {
        var usage=data.Stats;
        GatewayMonitor();
        TimeBar();
        body.Children.Add(Tiles(GatewayTile(),
            Tile(Sky, "\uE8D7","调用模型",Value(usage?.Models.Length),"管理供应商",()=>Go("供应商")),
            Tile(Plum,"\uE756","活跃 Agent",Value(usage?.Agents.Length),"分配客户端模型",()=>Go("客户端模型")),
            Tile(Cyan,"\uE8BD","会话数",Value(usage?.Sessions),PeriodName+" · 查看会话",()=>Go("会话"))));
        Add(Columns(Trend(),Ranking("客户端分布",usage?.Agents,"用量")));
        Add(Columns(Block("接入",Target(Ocean,"网关管理","接入设置",data.Port>0?$"http://127.0.0.1:{data.Port}/v1":"查看服务地址"),
            Target(Sky,"诊断","运行诊断",usage==null?NoStats:"网关已连接")),
            Block("转发",Target(Plum,"请求路由","请求路径","查看转发与重试记录"),Target(Cobalt,"路由组","路由组","配置模型组合与故障切换"))));
    }

    void Diagnostics()
    {
        LiveDiagnostics();
    }

    void About()
    {
        Add(UpdateCard());
        Add(Frame(Tiles(
            Jump(Sky,"\uE721","搜索功能和资源","查找项目或页面",Search),
            Jump(Azure,"\uEE49","快捷面板","查看常用操作",Quick),
            Jump(Plum,"\uE72C","刷新当前页面","重新读取状态",()=>_=Reload()),
            Jump(Cyan,"\uE713","运行诊断","检查网关与线路",()=>Go("诊断"))),"Field",10));
        var (presets,presetError)=ReadPresets();
        Add(Columns(MemoryPanel(),Distribution()));
        Add(Columns(Block("工作区",Target(Azure,"客户端模型","Agent 与资源",engine.Alive?$"工作区内核 · Magpie {engine.Version}":"工作区内核未运行"),
            Target(Indigo,"配置","供应商预设",presetError ?? $"v4.0.56 · {PresetClients.Length} 类客户端 · {presets.Length:N0} 条预设"),
            Target(Cyan,"Clash","Clash 线路",data.Network?.Version??(LocalNetwork.HasCore?"内置 mihomo v1.19.35":"内置内核缺失"))),
            Block("本机环境",Target(Azure,"网关管理","模型网关",StatusText("网关")),
            Target(Cyan,"资源库","资源分配",data.Items==null?"查看资源索引":$"已索引 {data.Items.Count} 项资源"),
            Target(Indigo,"网关设置","偏好与备份",$".NET {Environment.Version} · Windows {Environment.OSVersion.Version}"))));
        Add(AboutLinks());
    }
}
