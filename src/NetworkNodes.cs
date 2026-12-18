using System.Net;
using System.Net.Http;

namespace Mobius;

public partial class Shell
{
    static string Protocol(NodeInfo? info) => info==null?"未知协议":
        info.Protocol+(info.Udp?"  ·  UDP":"")+(info.Xudp?"  ·  XUDP":"");

    static void SetDelay(TextBlock label,int? delay)
    {
        label.Text=delay switch {null=>"未测速",0=>"超时",_=>$"{delay} ms"};
        label.Foreground=ColorOf(delay switch {null=>"Caption",0 or >500=>Rose.Ink,<=200=>"#087D62",_=>Sky.Ink});
    }
    static TextBlock DelayLabel(int? delay)
    {
        var label=Single("",12,"Caption",true);
        SetDelay(label,delay);
        return label;
    }

    static string GroupKind(string kind) => kind switch {
        "Selector"=>"手动选择", "URLTest"=>"自动测速", "Fallback"=>"故障转移", "LoadBalance"=>"负载均衡", _=>kind
    };

    sealed class NodeChoice(string name,string delay,Brush ink) : System.ComponentModel.INotifyPropertyChanged
    {
        public string Name {get;}=name;
        public string Delay {get;private set;}=delay;
        public Brush Ink {get;private set;}=ink;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public void Update(int ms)
        {
            var value=Choice(Name,ms);
            Delay=value.Delay;
            Ink=value.Ink;
            PropertyChanged?.Invoke(this,new System.ComponentModel.PropertyChangedEventArgs(null));
        }
    }
    static NodeChoice Choice(string name,int? delay) => new(name,
        delay switch {null=>"—",0=>"超时",_=>$"{delay} ms"},
        ColorOf(delay switch {null=>"Muted",0 or >500=>Rose.Ink,<=200=>"#087D62",_=>"Blue"}));

    internal Func<string,CancellationToken,Task<int>> MeasureDelay { get; set; } = async (node,token)=> {
        using var api=Clash.Connect();
        return await api.Delay(node,token);
    };

    Button MeasureNode(NetworkInfo network,string node,ComboBox picker,TextBlock? delay=null,CancellationToken group=default)
    {
        var test=IconButton("\uE9D9","测试当前节点延迟 · "+node,()=>{});
        test.Background=ColorOf("Soft");
        test.Content=Glyph("\uE9D9",20,"Primary");
        test.Margin=new Thickness(7,0,0,0);
        test.IsEnabled=!string.IsNullOrEmpty(node);
        test.Click+=async (_,_)=> {
            if(!test.IsEnabled)return;
            using var cancel=CancellationTokenSource.CreateLinkedTokenSource(group);
            void Stop(object sender,RoutedEventArgs args)=>cancel.Cancel();
            test.Unloaded+=Stop;
            test.IsEnabled=false;
            var icon=test.Content;
            test.Content="…";
            if(delay!=null)delay.Text="测速中…";
            try
            {
                int ms;
                try { ms=await MeasureDelay(node,cancel.Token); }
                catch(OperationCanceledException) when(cancel.IsCancellationRequested) { return; }
                catch(Exception) { ms=0; }
                if(cancel.IsCancellationRequested || picker.SelectedValue as string!=node)return;
                if(network.Nodes.TryGetValue(node,out var info))network.Nodes[node]=info with {Delay=ms};
                if(delay!=null)SetDelay(delay,ms);
                if(picker.SelectedItem is NodeChoice item)item.Update(ms);
            }
            finally
            {
                test.Unloaded-=Stop;
                test.Content=icon;
                test.IsEnabled=true;
            }
        };
        return test;
    }

    static ComboBox NodePicker(NetworkInfo network,IEnumerable<string> options,string? current=null)
    {
        var choices=options.Select(name=>Choice(name,network.Nodes.GetValueOrDefault(name)?.Delay)).ToArray();
        var picker=new ComboBox {ItemsSource=choices,MinWidth=100,MaxDropDownHeight=310,
            SelectedValuePath="Name",ItemTemplate=(DataTemplate)Application.Current.FindResource("NodeOption")};
        TextSearch.SetTextPath(picker,"Name");
        if(current!=null)picker.SelectedValue=current;
        else picker.SelectedIndex=0;
        return picker;
    }

    // Only materialize controls for rows within the scrolling viewport.
    sealed class NodeList : ListBox
    {
        readonly Stack<UniformGrid> spareRows=new();
        public UniformGrid GetRow() => spareRows.TryPop(out var row)?row:new UniformGrid {Rows=1};

        public NodeList()
        {
            BorderThickness=new Thickness(0);
            Background=Brushes.Transparent;
            ItemContainerStyle=(Style)FindResource("NodeRowStyle");
            ScrollViewer.SetHorizontalScrollBarVisibility(this,ScrollBarVisibility.Disabled);
            ScrollViewer.SetCanContentScroll(this,true);
            VirtualizingPanel.SetIsVirtualizing(this,true);
            VirtualizingPanel.SetVirtualizationMode(this,VirtualizationMode.Recycling);
            VirtualizingPanel.SetScrollUnit(this,ScrollUnit.Pixel);
            VirtualizingPanel.SetCacheLength(this,new VirtualizationCacheLength(0.15));
        }
        protected override void PrepareContainerForItemOverride(DependencyObject element,object item)
        {
            base.PrepareContainerForItemOverride(element,item);
            ((ListBoxItem)element).Content=((Func<FrameworkElement>)item)();
        }
        protected override void ClearContainerForItemOverride(DependencyObject element,object item)
        {
            var container=(ListBoxItem)element;
            if(container.Content is UniformGrid row && spareRows.Count<32)
            {
                container.Content=null;
                spareRows.Push(row);
            }
            base.ClearContainerForItemOverride(element,item);
        }
    }

    sealed class NodeCard
    {
        readonly TextBlock name=Single("",13.5);
        readonly TextBlock protocol=Single("",11.5);
        readonly TextBlock delay=Single("",12,"Caption",true);
        public Button Button {get;}
        readonly Button measure;
        int binding;
        public NodeCard(Shell shell,NetworkInfo network,Border review)
        {
            protocol.Margin=new Thickness(0,3,0,0);
            delay.Margin=new Thickness(7,0,0,0);
            measure=Btn(Row(Glyph("\uE9D9",15),delay),()=>{},"soft");
            measure.Padding=new Thickness(6,3,6,3);
            measure.Click+=async (_,e)=> {
                e.Handled=true;
                if(shell.data.Network is not NetworkInfo net)return;
                var version=binding;
                var node=name.Text;
                measure.IsEnabled=false;
                delay.Text="测试中";
                int ms;
                try { ms=await shell.MeasureDelay(node,CancellationToken.None); }
                catch(Exception){ms=0;}
                if(net.Nodes.TryGetValue(node,out var value))net.Nodes[node]=value with {Delay=ms};
                if(version!=binding)return;
                SetDelay(delay,ms);
                measure.IsEnabled=true;
            };
            Button=Clickable(Pair(Stack(name,protocol),measure),"",Select,10);
            Button.Margin=new Thickness(3);
            Button.Tag=this;
            void Select()
            {
                if(Group?.Kind is "Selector" or "URLTest" or "Fallback")shell.ReviewRoute(review,network,Group,name.Text,shell.Perform);
            }
        }
        Selector? Group;
        public void Set(Selector group,string node,NodeInfo? info)
        {
            binding++;
            measure.IsEnabled=true;
            measure.ToolTip="单独测速 · "+node;
            Group=group;
            bool selected=group.Current==node;
            name.Text=node;
            name.Foreground=ColorOf(selected?"Blue":"Ink");
            name.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
            protocol.Text=Protocol(info);
            SetDelay(delay,info?.Delay);
            var description=node+" · "+protocol.Text+" · "+delay.Text;
            Button.ToolTip=description;
            System.Windows.Automation.AutomationProperties.SetName(Button,description);
            Button.Background=ColorOf(selected?"#DFEEFF":"#F7FBFF");
            Button.BorderBrush=ColorOf(selected?"#4688DE":"White");
            Button.IsEnabled=true;
        }
    }

    readonly HashSet<string> foldedGroups=new();
    string nodeQuery="";
    bool sortByDelay;
    void ProxyPage()
    {
        if(data.Network is not NetworkInfo network) {NetworkOffline();return;}
        var mode=ModeBar();
        mode.Width=210;
        var filter=new TextBox {Tag="查找节点、代理组或协议",Text=nodeQuery,MinHeight=34,Margin=new Thickness(0,0,12,0)};
        var results=new NodeList();
        var sort=Switch("按延迟排序",sortByDelay);
        var title=Pair(Txt("代理组",17,"Ink",true),mode);
        title.Margin=Gap(9);
        var review=new Border();
        var header=Stack(title,Pair(filter,Row(Single("按延迟排序  "),sort)),review);
        header.Margin=Gap(10);
        var panel=new DockPanel();
        DockPanel.SetDock(header,Dock.Top);
        panel.Children.Add(header);
        panel.Children.Add(results);
        scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
        scroll.Content=panel;
        int columns=ActualWidth-side.Width-52<805?2:3;
        var cancel=new CancellationTokenSource();
        panel.Unloaded+=(_,_)=>cancel.Cancel();
        var progress=new Dictionary<string,string>();
        var groupHeaders=new Dictionary<string,Button>();
        var previous=new List<(Selector Group,string[] Options)>();
        async Task Test(Selector group,string[] options)
        {
            if(progress.ContainsKey(group.Name))return;
            void Update(string value)
            {
                progress[group.Name]=value;
                if(!groupHeaders.TryGetValue(group.Name,out var button))return;
                button.IsEnabled=false;
                button.Width=72;
                button.Content=value;
            }
            Update($"0/{options.Length}");
            int completed=0;
            try
            {
                using var api=Clash.Connect();
                await Parallel.ForEachAsync(options,new ParallelOptions {MaxDegreeOfParallelism=4,CancellationToken=cancel.Token},async (node,token)=> {
                    int delay;
                    try {delay=await api.Delay(node,token);}
                    catch(Exception) when(!token.IsCancellationRequested) {delay=0;}
                    await Dispatcher.InvokeAsync(()=> {
                        if(cancel.IsCancellationRequested)return;
                        if(network.Nodes.TryGetValue(node,out var info)) network.Nodes[node]=info with {Delay=delay};
                        completed++;
                        if(completed%4==0 || completed==options.Length)Update($"{completed}/{options.Length}");
                    },System.Windows.Threading.DispatcherPriority.Background);
                });
            }
            catch(OperationCanceledException) { }
            catch(Exception ex) {Notify(Report.Error(ex));}
            finally
            {
                progress.Remove(group.Name);
                if(!cancel.IsCancellationRequested)Draw(true);
            }
        }
        FrameworkElement Heading(Selector group,string[] options)
        {
            var open=!foldedGroups.Contains(group.Name);
            var chevron=Glyph("\uE70D",16,"Primary");
            chevron.RenderTransformOrigin=new Point(.5,.5);
            chevron.RenderTransform=new RotateTransform(open?180:0);
            chevron.Margin=new Thickness(10,0,6,0);
            var info=Stack(Single(group.Name,15,"Ink",true),Single($"{GroupKind(group.Kind)}  ·  {group.Current}"));
            var toggle=Clickable(Pair(info,chevron),(open?"收起 ":"展开 ")+group.Name,()=> {
                if(!foldedGroups.Add(group.Name))foldedGroups.Remove(group.Name);
                Draw(true);
            },8);
            toggle.Background=Brushes.Transparent;
            toggle.BorderBrush=Brushes.Transparent;
            var test=IconButton("\uE9D9",options.Length==group.Options.Length?"整组测速":"测试匹配的节点",()=>_=Test(group,options));
            groupHeaders[group.Name]=test;
            if(progress.TryGetValue(group.Name,out var value))
            {
                test.Content=value;
                test.IsEnabled=false;
                test.Width=72;
            }
            var count=Tag($"{options.Length} 个节点");
            count.VerticalAlignment=VerticalAlignment.Center;
            count.Margin=new Thickness(6,0,8,0);
            var frame=Frame(Pair(toggle,Row(count,test)),"Field",4);
            frame.Margin=new Thickness(3,5,3,4);
            return frame;
        }
        FrameworkElement CardsRow(Selector group,string[] options,int offset)
        {
            var row=results.GetRow();
            row.Columns=columns;
            int count=Math.Min(columns,options.Length-offset);
            while(row.Children.Count<count)row.Children.Add(new NodeCard(this,network,review).Button);
            while(row.Children.Count>count)row.Children.RemoveAt(count);
            for(int i=0;i<count;i++)
            {
                var node=options[offset+i];
                var card=(NodeCard)((Button)row.Children[i]).Tag;
                card.Set(group,node,network.Nodes.GetValueOrDefault(node));
            }
            return row;
        }
        void Draw(bool force=false)
        {
            var matches=new List<(Selector Group,string[] Options)>();
            foreach(var group in network.Groups)
            {
                var options=group.Options;
                if(!group.Name.Contains(nodeQuery,StringComparison.OrdinalIgnoreCase))
                    options=options.Where(n=>n.Contains(nodeQuery,StringComparison.OrdinalIgnoreCase) ||
                        Protocol(network.Nodes.GetValueOrDefault(n)).Contains(nodeQuery,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(options.Length==0)continue;
                if(sortByDelay)options=options.OrderBy(n=>network.Nodes.GetValueOrDefault(n)?.Delay is >0 and int d ? d:int.MaxValue).ToArray();
                matches.Add((group,options));
            }
            if(!force && matches.Count==previous.Count && matches.Zip(previous).All(p=>
                p.First.Group==p.Second.Group && p.First.Options.SequenceEqual(p.Second.Options)))return;
            previous=matches;
            groupHeaders.Clear();
            var rows=new List<Func<FrameworkElement>>();
            foreach(var (group,options) in matches)
            {
                rows.Add(()=>Heading(group,options));
                if(foldedGroups.Contains(group.Name))continue;
                for(int i=0;i<options.Length;i+=columns)
                {
                    int start=i;
                    rows.Add(()=>CardsRow(group,options,start));
                }
            }
            if(rows.Count==0)rows.Add(()=>Txt("没有匹配的代理组或节点。"));
            results.ItemsSource=rows;
        }
        sort.Click+=(_,_)=>{sortByDelay=sort.IsChecked==true;Draw(true);};
        results.SizeChanged+=(_,_)=> {
            int desired=results.ActualWidth<540?1:results.ActualWidth<805?2:3;
            if(columns==desired)return;
            columns=desired;
            Draw(true);
        };
        filter.TextChanged+=(_,_)=> {
            review.Child=null;
            nodeQuery=filter.Text.Trim();
            Draw();
            if(results.Items.Count>0)results.ScrollIntoView(results.Items[0]);
        };
        Draw(true);
    }

    static readonly (string Name,string Url)[] Sites = [
        ("哔哩哔哩","https://www.bilibili.com/"),("巴哈姆特","https://ani.gamer.com.tw/"),
        ("ChatGPT Web","https://chatgpt.com/"),("Claude","https://claude.ai/"),
        ("Disney+","https://www.disneyplus.com/"),("Gemini","https://gemini.google.com/"),
        ("Netflix","https://www.netflix.com/"),("Prime Video","https://www.primevideo.com/"),
        ("Spotify","https://open.spotify.com/"),("TikTok","https://www.tiktok.com/"),
        ("YouTube Premium","https://www.youtube.com/premium"),("GitHub","https://github.com/")];

    void DelayPage()
    {
        if(data.Network==null)
        {
            Add(Block("线路比较",Txt("请先启动本地代理服务，再刷新线路。"),
                Row(Btn("线路订阅",()=>Go("线路订阅"),"soft"),Btn("刷新线路",()=>_=Reload(),"link"),Btn("返回项目",()=>Go("项目"),"link"))));
            return;
        }
        var network=data.Network;
        Add(ServiceChecks(network));
        var nodes=network.Groups.SelectMany(group=>group.Options).Distinct().ToArray();
        var picker=NodePicker(network,nodes);
        var status=Single("等待测速");
        var test=Btn("测延迟",()=>{},"soft");
        test.IsEnabled=nodes.Length>0;
        test.Click+=async (_,_)=> {
            if(picker.SelectedValue is not string node)return;
            test.IsEnabled=picker.IsEnabled=false;
            status.Text="测试中…";
            try
            {
                using var core=Clash.Connect();
                var elapsed=await core.Delay(node);
                status.Text=elapsed>0?$"{elapsed} ms":"不可用";
            }
            catch(Exception){status.Text="超时或不可用";}
            finally {test.IsEnabled=picker.IsEnabled=true;}
        };
        picker.Margin=new Thickness(12,0,12,0);
        status.Margin=new Thickness(0,0,8,0);
        Add(Frame(Columns(Pair(picker,Row(status,test)),Target(Sky,"代理","代理组","批量测试节点延迟")),"Field",8));
        var grid=Cards();
        var all=Btn("测试全部",()=>{},"primary");
        bool ready=LocalNetwork.Running;
        all.IsEnabled=ready;
        Add(Pair(Stack(Txt("站点连通性",16,"Ink",true),Single(ready?"使用当前代理模式 · 仅检测公开页面响应":"启动线路后可测试公开页面")),all));
        var cancel=new CancellationTokenSource();
        grid.Unloaded+=(_,_)=>cancel.Cancel();
        var checks=new List<Func<Task>>();
        foreach(var site in Sites)
        {
            var label=Single("待检测",13);
            var timing=Single("—",12);
            var content=Stack(Pair(Single(site.Name,15,"Ink",true),Glyph("\uE72C",15)),Pair(label,timing));
            label.Margin=new Thickness(0,12,0,0);
            var tile=Clickable(content,site.Name+" · 测试",()=>{},15);
            tile.IsEnabled=ready;
            tile.Margin=new Thickness(5);
            grid.Children.Add(tile);
            async Task Check()
            {
                if(!tile.IsEnabled || cancel.IsCancellationRequested)return;
                tile.IsEnabled=false;
                label.Text="检测中…";
                timing.Text="—";
                var clock=Stopwatch.StartNew();
                try
                {
                    using var http=new HttpClient(new HttpClientHandler { UseCookies=false,AllowAutoRedirect=false,
                        Proxy=new WebProxy("http://127.0.0.1:"+LocalNetwork.Port) }) { Timeout=TimeSpan.FromSeconds(8) };
                    using var response=await http.GetAsync(site.Url,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
                    int code=(int)response.StatusCode;
                    label.Text=code<300?"可访问":code<400?$"重定向 {code}":$"HTTP {code}";
                    label.Foreground=ColorOf(code<300?"#007A61":code<400?"Blue":Rose.Ink);
                    timing.Text=$"{clock.ElapsedMilliseconds} ms";
                }
                catch(Exception) {label.Text="超时或不可达";label.Foreground=ColorOf(Rose.Ink);}
                finally {tile.IsEnabled=true;}
            }
            checks.Add(Check);
            tile.Click+=async (_,_)=>await Check();
        }
        all.Click+=async (_,_)=> {
            all.IsEnabled=false;
            foreach(var batch in checks.Chunk(3))await Task.WhenAll(batch.Select(check=>check()));
            all.IsEnabled=true;
        };
        body.Children.Add(grid);
    }
}
