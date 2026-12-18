namespace Mobius;

public partial class Shell
{
    readonly Dictionary<CancellationTokenSource,Task> routeProbes=[];
    internal int ServiceTestPort {get;set;}
    internal ProxyLease? ServiceTestProxy {get;set;}
    static readonly Dictionary<string,string> ServiceSites=new() {
        ["ChatGPT"]="https://chatgpt.com/",["Claude"]="https://claude.ai/",
        ["Gemini"]="https://gemini.google.com/",["GitHub"]="https://github.com/" };

    FrameworkElement ServiceChecks(NetworkInfo network)
    {
        ProjectWorkspace? project;
        try {project=PreviewData && IsolatedDirectory==null?null:CurrentProject;}
        catch(Exception){return Block("线路比较",Txt("无法核对权限，请返回项目页检查本机记录。"));}
        var back=Btn("返回项目",()=>Go("项目"),"link");
        if(project==null || network.Groups.Length==0)
            return Block("线路比较",Txt(project==null?"请先添加项目，再选择测试目标。":"当前订阅没有可用代理组。"),back);
        var access=Btn("数据权限",()=> {
            privacyProject=project;
            Go("项目");
        },"link");
        var group=Picker(network.Groups.Select(g=>g.Name),network.Groups.FirstOrDefault(g=>g.Name==(network.Mode=="global"?"GLOBAL":preferredGroup))?.Name);
        var site=Picker(ServiceSites.Keys,project.Client=="claude"?"Claude":"ChatGPT");
        var choice=Picker([]);
        var progress=Txt("",13,"Blue");
        var current=Txt("",13,"Ink",true);
        var review=new Border();
        var output=Stack();
        Guid subscription;
        try {subscription=SubscriptionFile.Active;}
        catch(Exception){return Block("线路比较",Txt("无法读取订阅，请核对本地代理服务后刷新。"),back);}
        CancellationTokenSource? sampling=null;
        var stop=Btn("停止测速",()=>sampling?.Cancel(),"link");
        stop.Visibility=Visibility.Collapsed;
        var one=Btn("测所选节点",()=>{},"primary");
        var batch=Btn("测全部节点",()=>{},"soft");
        var change=Btn("预览切换",()=>{},"link");
        var actions=new WrapPanel {Children={one,batch,change}};
        var title=HideProjects?"私密项目":project.Alias;
        var box=Block("线路比较 · "+title,Pair(current,Row(access,Btn("刷新线路",()=>_=Reload(),"link"),back)),
            Columns(Stack(Single("目标服务"),site),Stack(Single("代理组"),group)),
            Single("候选节点"),choice,Pair(actions,stop),progress,review,
            Txt("仅检查公开首页。账号权限、额度和服务资格待验证。",12,"Muted"),
            Txt("最近五次 · 中位延迟仅计 2xx 和 3xx，其他响应及连接失败计入失败率。",12,"Muted"),output);
        bool Live()=>LocalNetwork.Running && network.Generation==LocalNetwork.Generation && subscription==SubscriptionFile.Active;
        bool Granted()
        {
            var grants=Projects.Permissions(project);
            return Live() && CurrentProject==project && grants.Contains(ProjectPermission.ActiveTest) && grants.Contains(ProjectPermission.ExternalSend);
        }
        bool Allowed()
        {
            try
            {
                if(!Live()){progress.Text="订阅已变更，请刷新线路。";return false;}
                if(Granted())return true;
                progress.Text="请核对项目并在数据权限中允许主动测试和外部发送。";
            }
            catch(Exception){progress.Text="无法核对项目或权限，请返回项目重试。";}
            return false;
        }
        void Reset()
        {
            sampling?.Cancel();
            review.Child=null;
            progress.Text="";
        }
        void DrawResults()
        {
            output.Children.Clear();
            ProjectDiagnostics history;
            try {history=Projects.Diagnostics(project);}
            catch(Exception){progress.Text="读取历史失败，请核对项目与存储权限。";return;}
            var summaries=choice.Items.Cast<string>().Select(node=>(Node:node,Stats:ProjectCatalog.RouteHistory(history,subscription,node,(string)site.SelectedItem)))
                .Where(row=>row.Stats!=null).OrderBy(row=>row.Stats!.FailureRate).ThenBy(row=>row.Stats!.MedianMs??double.MaxValue).ToList();
            if(summaries.Count==0)output.Children.Add(Txt("暂无样本，选择目标服务与候选节点后手动测速。",12,"Muted"));
            if(summaries.Count>40)output.Children.Add(Txt($"共 {summaries.Count} 条，按失败率与延迟展示前 40 条及所选节点。",12,"Muted"));
            foreach(var (node,stats) in summaries.Where((row,i)=>i<40 || row.Node==(choice.SelectedItem as string)))
            {
                var last=stats!.Latest;
                var outcome=last.Result switch {
                    RouteResult.Accepted=>"可达 · HTTP 2xx/3xx",
                    RouteResult.Declined=>"可达 · 平台拒绝或异常响应",
                    RouteResult.Timeout=>"超时",
                    _=>"不可达"
                };
                string latency=stats.MedianMs is {} ms?$"{ms:0.#} ms":"—";
                output.Children.Add(Line(node+" · "+outcome,$"样本 {stats.Count} · 失败率 {100*stats.FailureRate:0}% · 最近采样 {last.At.LocalDateTime:MM-dd HH:mm:ss}",
                    Single("中位延迟 "+latency,13,"Ink",true)));
            }
        }
        void DrawGroup()
        {
            Reset();
            var selected=network.Groups[group.SelectedIndex];
            current.Text="当前节点 · "+selected.Current+(selected.Kind=="Selector"?"":" · 请在手动组预览切换");
            var nodes=selected.Options.Except(network.Groups.Select(g=>g.Name)).ToArray();
            choice.ItemsSource=nodes;
            choice.SelectedIndex=Math.Max(0,Array.IndexOf(nodes,selected.Current));
            change.IsEnabled=selected.Kind=="Selector" && nodes.Length>0;
            one.IsEnabled=batch.IsEnabled=nodes.Length>0;
            if(nodes.Length==0)progress.Text="请选择包含独立节点的代理组。";
            DrawResults();
        }
        void PreviewSwitch()
        {
            Reset();
            var selected=network.Groups[group.SelectedIndex];
            if(choice.SelectedItem is not string node || selected.Kind!="Selector")return;
            if(node==selected.Current){progress.Text="已在使用此节点。";return;}
            try
            {
                if(!Live() || CurrentProject!=project){progress.Text="项目或订阅已变更，请刷新线路。";return;}
                ReviewRoute(review,network,selected,node,Perform,project);
            }
            catch(Exception){progress.Text="无法核对项目或系统代理，请检查权限后重试。";}
        }
        void Preview(bool all)
        {
            Reset();
            if(!Allowed() || choice.SelectedItem is not string node)return;
            string[] targets=all?choice.Items.Cast<string>().ToArray():[node];
            var url=ServiceSites[(string)site.SelectedItem];
            var preview=Stack(Txt($"本次经 {(all?group.SelectedItem:node)} · {targets.Length} 个节点访问 {url}，每个节点发送一次空 HEAD。"),
                Txt("站点可见出口 IP，消耗网络流量，不使用模型额度。请求不含账号或项目内容，发送后无法撤回。",12,"Muted"));
            var confirm=Btn("确认测速",()=> {
                if(quitting || stoppingProbes || review.Child!=preview || !box.IsVisible)return;
                Reset();
                if(!Allowed() || PreviewData && ServiceTestPort==0)return;
                _=Test(targets,PreviewData?$"http://127.0.0.1:{ServiceTestPort}/{site.SelectedItem}":url);
            },"primary");
            preview.Children.Add(Row(Btn("取消",Reset,"link"),confirm));
            review.Child=preview;
        }
        async Task Test(string[] targets,string url)
        {
            using var cancellation=new CancellationTokenSource();
            sampling=cancellation;
            stop.Visibility=Visibility.Visible;
            var service=(string)site.SelectedItem;
            var results=new System.Collections.Concurrent.ConcurrentDictionary<string,RouteSample>();
            var count=0;
            IProgress<int> updates=new Progress<int>(value=> {
                if(sampling==cancellation && !cancellation.IsCancellationRequested)progress.Text=$"正在测速 · {value}/{targets.Length}";
            });
            try
            {
                actions.IsEnabled=false;
                progress.Text="正在测速…";
                var probe=Task.Run(()=>RouteProbe.Run(targets,url,Granted,(node,sample)=> {
                    if(sample!=null)results[node]=sample;
                    var done=Interlocked.Increment(ref count);
                    if(done%4==0)updates.Report(done);
                },cancellation.Token));
                routeProbes.Add(cancellation,probe);
                await probe;
                cancellation.Token.ThrowIfCancellationRequested();
                if(!box.IsVisible || !Allowed())return;
                Projects.UpdateDiagnostics(project,log=> {
                    foreach(var (node,sample) in results)
                    {
                        var key=RouteProbe.Key(subscription,node,service);
                        if(!log.Routes.TryGetValue(key,out var samples))log.Routes[key]=samples=[];
                        samples.Add(sample);
                        if(samples.Count>5)samples.RemoveAt(0);
                    }
                });
                progress.Text=$"完成 {results.Count}/{targets.Length}"+(results.Count==targets.Length?"":" · 动态来源或链式节点无法独立核验，请选择静态节点。");
                DrawResults();
            }
            catch(OperationCanceledException){progress.Text="已取消，本轮未计入样本。";}
            catch(RouteProbe.ProfileChanged){progress.Text="本地配置已变更，请在订阅页核对后重新启用。";}
            catch(Exception)
            {
                progress.Text="测试未完成，请刷新线路并核对本地存储权限后重试。";
            }
            finally
            {
                routeProbes.Remove(cancellation);
                sampling=null;
                stop.Visibility=Visibility.Collapsed;
                actions.IsEnabled=true;
            }
        }
        box.Unloaded+=(_,_)=>Reset();
        DrawGroup();
        change.Click+=(_,_)=>PreviewSwitch();
        one.Click+=(_,_)=>Preview(false);
        batch.Click+=(_,_)=>Preview(true);
        group.SelectionChanged+=(_,_)=>DrawGroup();
        site.SelectionChanged+=(_,_)=>{Reset();DrawResults();};
        choice.SelectionChanged+=(_,_)=>{Reset();if(choice.Items.Count>40)DrawResults();};
        return box;
    }
}
