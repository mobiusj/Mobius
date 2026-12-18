namespace Mobius;
internal static class DiscoveryRoute
{
    internal static volatile bool discoveryProxy;
    internal static void SetDiscoveryProxy(bool enabled)
    {
        if(enabled && !LocalNetwork.Running)throw new IOException();
        discoveryProxy=Desk.Ask<bool>(new {Action="proxy",Port=enabled?LocalNetwork.Port:0}) && enabled;
    }
    internal static void ClearDiscoveryProxy(){if(discoveryProxy)SetDiscoveryProxy(false);}
}
public partial class Shell
{
    void GatewayMonitor()
    {
        var route=Txt("选择客户端  →  Mobius 网关  →  选择供应商",15,"Ink",true);
        var status=Txt("等待首个模型请求",13,"Muted");
        var list=Stack();
        var flow=new TrafficPlot{MinimumScale=1,Height=85};
        var timing=new TrafficPlot{MinimumScale=1,Height=85,SingleSeries=true};
        var copy=Btn("复制地址",()=>{
            try {Clipboard.SetText($"http://127.0.0.1:{data.Port}/v1");Notify("已复制网关地址");}
            catch(Exception){Notify("剪贴板暂不可用");}
        },"soft");
        copy.IsEnabled=data.Port>0;
        var probe=Btn("检测网关",()=>_=LocalAction(async ()=> {
            var timer=Stopwatch.StartNew();
            try {await Gateway.GetUsage(Gateway.Port(),"today");Notify($"本机网关响应 {timer.ElapsedMilliseconds} ms");}
            catch(Exception){Notify("网关未响应，请检查接入设置和运行诊断。");}
        }),"link");
        var panel=Block("实时请求路径",Pair(route,Row(probe,copy)),status);
        Add(panel);
        Add(Columns(Block("近 60 秒 · 请求与错误",flow),Block("平均首字响应 · 毫秒",timing)));
        Add(Block("最近请求",list));
        if(PreviewData)return;
        using var process=Process.GetCurrentProcess();
        var start=process.StartTime;
        DateTimeOffset last=DateTimeOffset.Now;
        WhileVisible(panel,async ()=> {
            TraceInfo info;
            try{info=await Task.Run(Desk.Trace);}catch(Exception){status.Text="网关尚未就绪";return;}
            if(!panel.IsVisible)return;
            var now=DateTimeOffset.Now;
            var minute=info.Rows.Where(r=>r.Time>now.AddMinutes(-1)).ToArray();
            var capped=minute.Length==200?"+":"";
            var delta=minute.Where(r=>r.Time>last).ToArray();
            last=now;
            flow.Sample(DateTime.UtcNow,delta.Count(r=>r.Code>=400),delta.Length);
            timing.Sample(DateTime.UtcNow,0,(long)minute.Where(r=>r.First>0).Select(r=>r.First).DefaultIfEmpty().Average());
            var rate=minute.Length==0?"暂无样本":$"成功 {minute.Count(r=>r.Code is >=200 and <300)/(double)minute.Length:P1}";
            status.Text=$"运行 {(DateTime.Now-start).TotalHours:0.0} 小时   ·   并发 {info.Active}   ·   近一分钟 {minute.Length}{capped} 次   ·   {rate}   ·   {Number(minute.Sum(r=>r.Tokens))} Token";
            list.Children.Clear();
            if(info.Rows.FirstOrDefault() is TraceRow recent)route.Text=$"{recent.Agent}   →   Mobius   →   {recent.Provider}   →   {recent.Model}";
            else list.Children.Add(Target(Azure,"客户端模型","接入首个客户端","选择模型后发送一次请求，在这里查看请求详情"));
            foreach(var row in info.Rows.Take(6)){
                var first=row.First>0?row.First+" ms":"—";
                var hint=$"首字 {first} · 总计 {row.Ms} ms · {Number(row.Tokens)} Token · HTTP {row.Code}";
                list.Children.Add(Jump(row.Code>=400?Rose:Azure,"\uE8AB",$"{row.Time.LocalDateTime:HH:mm:ss}   {row.Agent}   →   {row.Model}",hint,()=>Review("请求追踪",$"{row.Agent} → Mobius → {row.Provider} → {row.Model}\n\n{hint}\n\n脱敏替换   {(row.Masked?"有":"无")}\n故障切换   {(row.Retry?"有":"无")}\n首字后耗时   {(row.First>0?Math.Max(0,row.Ms-row.First)+" ms":"暂无样本")}","完成")));
            }
        },3);
    }
}
