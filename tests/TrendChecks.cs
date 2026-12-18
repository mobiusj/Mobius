using Mobius;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

partial class Checks
{
    sealed class UsageServer(Func<Uri,Task<HttpResponseMessage>> serve) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var target = request.RequestUri!;
            if (!target.IsLoopback || target.AbsolutePath != "/v1/magpie/usage/requests" || request.Method != HttpMethod.Get)
                throw new InvalidOperationException();
            return serve(target);
        }
    }

    static async Task TrendEngineFlow(string folder, Shell home, Func<Shell> openHome)
    {
        var now = DateTimeOffset.Now;
        var t = now.AddMinutes(-1);
        var record = new { t, agent="codex", provider="fixture", model="gpt-5", status=200,
            @in=60, @out=20, cache_read=15, cache_write=5, ttft_ms=80, ms=120 };
        File.WriteAllText(Path.Combine(WorkspaceImport.Current,"usage.jsonl"), JsonSerializer.Serialize(record)+"\n");
        await home.StartGateway();
        using var http = new HttpClient(new HttpClientHandler { UseProxy=false, AllowAutoRedirect=false });
        var range = UsageRange.For("7d", now.LocalDateTime);
        var history = await UsageHistory.ReadLedger(http, Gateway.Port(), range, now, CancellationToken.None);
        Check(history.Calls == 1 && history.Tokens == 100 && history.ReadShare == "15%" && history.FirstResponse == "80 ms",
            "real isolated engine reads synthetic final row with measured cache");
        Check(history.Rows[0].Cost > 0 && history.Rows[0].Currency == "USD", "engine applies a known model price locally");
        int port=Gateway.Port();
        using var pending=new System.Net.Sockets.TcpClient();
        await pending.ConnectAsync(IPAddress.Loopback,port);
        await pending.GetStream().WriteAsync(Encoding.ASCII.GetBytes(
            $"POST /v1/messages HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nContent-Length: 2\r\nContent-Type: application/json\r\n\r\n{{"));
        object Entry(int code)=>new {t=now, agent="codex",provider="fixture",model="sample",status=code,@in=0,@out=0};
        object[] rows=[Entry(200),Entry(200),Entry(503)];
        home.data=new Report{Port=port,Time=now.LocalDateTime};
        home.WalletNow=()=>now;
        home.UsageReceiver=new UsageServer(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
            Content=new StringContent(JsonSerializer.Serialize(new { offset=0, total=rows.Length, rows })) }));
        home.Render();
        await Until(home,()=>ShowsFast(home,"进行中 1") && ShowsFast(home,"66.7%"),"live sample missing on home");
        PressAction(home,"用量");
        await Until(home,()=>ShowsFast(home,"进行中 1") && ShowsFast(home,"66.7%") && ShowsFast(home,"3 次请求"),"in-flight count must not enter historical denominator");
        rows=[];
        home.Render();
        await Until(home,()=>ShowsFast(home,"进行中 1") && ShowsFast(home,"无样本") && !ShowsFast(home,"66.7%"),"only in-flight has no terminal sample");
        pending.Close();
        await Until(home,()=>ShowsFast(home,"进行中 0"),"live counter did not settle after request closed");
        Check(!ShowsFast(home,"3 次请求"),"live counts update without changing historical request totals");
    }

    static async Task TrendFlow(string folder, Shell home, Func<Shell> openHome)
    {
        var now = new DateTime(2026, 4, 2, 21, 30, 0, DateTimeKind.Local);
        home.WalletNow = () => now;
        home.data = new Report { Time = now };
        string log = Path.Combine(Directory.CreateDirectory(WorkspaceImport.Current).FullName, "usage.jsonl");
        string settings=Path.Combine(WorkspaceImport.Current,"settings.json");
        File.WriteAllText(settings,"{}");
        string Row(DateTime t, int status, int input, int output, int read, int write, int first, string model="atlas", string agent="codex") =>
            JsonSerializer.Serialize(new { t, provider="test", model, agent, status, @in=input, @out=output,
                cache_read=read, cache_write=write, ttft_ms=first, providerAccount="private@example.invalid", err="" });
        var day = now.Date;
        string[] rows = [Row(day.AddSeconds(-1),200,500,0,0,0,80), Row(day,200,60,20,15,5,120),
            Row(day.AddHours(3),503,0,0,0,0,0), Row(day.AddHours(3),200,0,0,0,0,180,"nova","claude")];
        File.WriteAllLines(log, rows);
        Button? Action(string label) => Find<Button>(home).FirstOrDefault(b => b.IsVisible && b.IsEnabled &&
            (b.Content as string == label || AutomationProperties.GetName(b) == label));
        void Click(string label)
        {
            home.UpdateLayout();
            var button = Action(label) ?? throw new Exception("missing usage action " + label);
            button.Focus();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        bool Shows(string label) => Find<TextBlock>(home).Any(t => t.IsVisible && t.Text.Contains(label));
        async Task Wait(Func<bool> condition, string title)
        {
            for (int i=0; i<100 && !condition(); i++) { await Task.Delay(20); home.UpdateLayout(); }
            Check(condition(), title);
        }
        home.Activate();
        Click("用量");
        await Wait(() => Shows("网关离线") && Shows("3 次请求") && Shows("100 Token") && Shows("66.7%") && Shows("15%") && Shows("150 ms"),
            "offline local day counts final calls, cache once and measured TTFT");
        Check(Shows("进行中 未知") && !Shows("进行中 0"),"offline gateway never claims no in-flight requests");
        Click("Token");
        string point = "04-02 03:00–04:00 · 0 Token";
        var zero = Action(point) ?? throw new Exception("absent measured zero in hourly trend");
        zero.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseEnterEvent });
        Check(Shows(point), "hover gives time and measured zero");
        var gap = Action("04-02 02:00–03:00 · 无样本")!;
        gap.Focus();
        Check(Shows("02:00–03:00 · 无样本"), "keyboard identifies missing hour");
        gap.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(home), Environment.TickCount, Key.Right)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Check(zero.IsKeyboardFocused && Shows(point), "arrow moves to same annotation as pointer");
        Click(point);
        Check(Shows("2 次请求") && Shows("nova") && !Shows("150 ms") && !Shows("private@"), "selected hour limits details and hides identity");
        Click("返回趋势");
        await Wait(() => Action(point)?.IsKeyboardFocused == true, "return keeps hour, metric and keyboard position");
        Click("近 7 天");
        await Wait(() => Shows("600 Token") && Action("04-01 · 500 Token") != null, "previous midnight included in week");
        Click("近 30 天");
        await Wait(() => Action("03-04 · 无样本") != null, "30 calendar days inclusive");
        home.data.Port = 56565;
        var delayed = new TaskCompletionSource<HttpResponseMessage>();
        bool lag = true, repeat = false;
        object Sample(int minute, int tokens, bool priced, decimal cost, string model, string currency="USD", bool handed=false) =>
            new { t = day.AddMinutes(minute), agent="codex", provider="local", model, status = handed ? 502 : 200,
                @in = tokens, @out = 0, cache_read=0, cache_write=0, ttft_ms = handed ? 0 : 140, handed_on=handed,
                route_id = minute, priced, cost, currency, providerAccount="private@example.invalid" };
        object[] first = [Sample(45,300,true,1.5m,"atlas"),Sample(44,200,true,2m,"nova","CNY")];
        object[] second = [Sample(43,100,false,0,"nova"), Sample(42,50,true,0.125m,"orbit",handed:true)];
        HttpResponseMessage Page(int offset, object[] rows) => new(HttpStatusCode.OK) {
            Content = new StringContent(JsonSerializer.Serialize(new { offset, total=4, rows }), Encoding.UTF8, "application/json") };
        home.UsageReceiver = new UsageServer(uri => {
            if (lag) return delayed.Task;
            return Task.FromResult(uri.Query.Contains("offset=0") ? Page(0, first) : Page(2,repeat ? first : second));
        });
        Click("今天");
        await Wait(() => Shows("正在读取本机用量"), "loading remains interactive");
        lag=false;
        Click("近 7 天");
        await Wait(() => Shows("650 Token") && Shows("1.625 USD") && Shows("2 CNY") && Shows("1 次未计价") && Shows("3 次请求"),
            "two complete pages, priced retry counted in spend only, separate currencies, unknown price");
        delayed.SetResult(Page(0, first));
        await Task.Delay(160);
        Check(Action("04-02 · 650 Token") != null && !Shows("private@"),"late hourly page cannot replace weekly data");
        repeat=true;
        home.Render();
        await Wait(() => Shows("刷新失败") && Shows("21:30") && Shows("650 Token"), "repeated page rejected with previous sample time");
        home.UsageReceiver = new UsageServer(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        home.Render();
        await Wait(() => Shows("权限不足") && !Shows("650 Token") && !Shows("nova"), "denied access clears old results and blocks disk fallback");
        home.data.Port = 0;
        string[] models = ["Atlas 3", "Lumen 2", "Nova", "Orbit Mini", "Lyra"];
        int[] volume = [48,32,55,73,46,86,64];
        var samples = new List<string>();
        for (int d = 0; d < 7; d++)
        for (int n = 0; n < volume[d]; n++)
        {
            int count = 600 + 23*n + d;
            samples.Add(JsonSerializer.Serialize(new { t = day.AddDays(d-6).AddHours(8).AddMinutes(7*n),
                @in=count, @out=184, cache_read=470, cache_write=40, cost=.0015m + n*.0005m, source="reported",
                provider="local", agent=n%2 == 0 ? "Codex" : "Claude Code", model=models[n%5], status=n%42 == 0 ? 502 : 200,
                ttft_ms=108+n, providerAccount="private@example.invalid", host="private.example.invalid", session="private-session" }));
        }
        File.WriteAllLines(log, samples);
        home.Render();
        await Wait(() => Shows("404 次请求"),"local snapshot beyond recent-request cap");
        Click("下一页");
        Check(Shows("第 2 页") && !Shows("15:21:00"), "second page is reachable");
        Click("上一页");
        Check(Shows("第 1 页") && Shows("15:21:00"), "first page restored");
        Click("请求数");
        Click("04-02 · 64 次请求");
        await Wait(() => Action("返回趋势")?.IsKeyboardFocused == true && Shows("64 次请求"), "request point opens filtered view");
        Snapshot((FrameworkElement)home.Content, "trend-details");
        Click("返回趋势");
        Click("Token");
        foreach (bool dark in new[] { false, true })
        foreach (int width in new[] {1220,780})
        {
            home.Width = width;
            home.Height = 820;
            home.SetTheme(dark);
            await Wait(() => Shows("404 次请求"), "theme reload retains period");
            await Task.Delay(230);
            var root = (FrameworkElement)home.Content;
            var name = $"trend-{(dark ? "dark" : "light")}-{width}";
            Snapshot(root,name);
            foreach (double scale in new[] {1.25,1.5})
            {
                var image = new RenderTargetBitmap((int)(root.ActualWidth*scale), (int)(root.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
                image.Render(root);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var file = File.Create($".build/{name}-{scale*100}.png");
                png.Save(file);
            }
            Click("隐私模式");
            Check(Shows("用量已隐藏") && !Shows("Atlas") && !Shows("Token") &&
                !Find<FrameworkElement>(home).Any(e => AutomationProperties.GetName(e).Contains("Token")), "privacy removes values and accessible names");
            Snapshot(root,name+"-private");
            Click("退出隐私模式");
            await Wait(() => Shows("404 次请求"), "privacy exit restores only after reread");
        }
        home.Width = 1220;
        File.WriteAllLines(log, [Row(day,200,0,0,0,0,0), "{", "{}"]);
        Click("今天");
        await Wait(() => Shows("2 条异常记录") && Action("04-02 00:00–01:00 · 0 Token") != null, "single zero value with malformed records flagged");
        Snapshot((FrameworkElement)home.Content, "trend-single");
        File.WriteAllText(log, "");
        home.Render();
        await Wait(() => Shows("该时段暂无请求") && !Shows("0 次请求"), "empty data has no invented zeros");
        Snapshot((FrameworkElement)home.Content, "trend-empty");
        home.data.Port = 56565;
        var privacyWait = new TaskCompletionSource<HttpResponseMessage>();
        home.UsageReceiver = new UsageServer(_ => privacyWait.Task);
        home.Render();
        await Wait(() => Shows("正在读取本机用量"), "read pending at privacy change");
        Click("隐私模式");
        privacyWait.SetResult(Page(0, first.Concat(second).ToArray()));
        await Task.Delay(100);
        Check(Shows("用量已隐藏") && !Shows("650 Token") && Action("返回趋势") == null, "late page hidden during privacy");
        var leaveWait = new TaskCompletionSource<HttpResponseMessage>();
        home.UsageReceiver = new UsageServer(_ => leaveWait.Task);
        Click("退出隐私模式");
        await Wait(() => Shows("正在读取本机用量"), "read pending at navigation");
        Click("设置");
        leaveWait.SetResult(Page(0, first.Concat(second).ToArray()));
        await Task.Delay(100);
        Check(Shows("桌面外观") && !Shows("650 Token"), "late page cannot render over settings");
        home.data.Port = 0;
        File.WriteAllLines(log, [Row(day.AddDays(-2),200,12,0,0,0,50)]);
        Click("返回用量");
        await Wait(() => Action("近 7 天") != null, "returned to usage");
        Click("近 7 天");
        await Wait(() => Shows("03-31 00:00") && Shows("非今日"), "prior local sample time is explicit");
        home.data.Port = 56565;
        var uncertain = new { t=day, provider="fixture", agent="codex", model="atlas", @in=0, @out=0, status=200,
            usage_unknown=true, cache_unknown=true, priced=false, cost=0 };
        home.UsageReceiver = new UsageServer(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(JsonSerializer.Serialize(new { offset=0, total=1, rows=new[] { uncertain } })) }));
        home.Render();
        await Wait(() => Shows("未知") && !Shows("0 Token") && Action("04-02 · 无样本") != null,
            "gateway marks unreported token counts as unknown in chart and details");
        home.UsageReceiver = new UsageServer(_ => Task.FromResult(Page(0, first.Concat(second).ToArray())));
        home.Render();
        await Wait(() => Shows("650 Token"), "valid ledger after earlier refusal");
        Click("04-02 · 650 Token");
        home.UsageReceiver = new UsageServer(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        home.Render();
        await Wait(() => Shows("刷新失败") && Shows("650 Token") && Shows("21:30"), "details also show stale snapshot time");
        long At(int minute)=>new DateTimeOffset(day.AddMinutes(minute)).ToUnixTimeMilliseconds();
        File.WriteAllText(settings,JsonSerializer.Serialize(new { usageCleared=new object[]{new {at=At(1)},
            new {at=At(8),provider="test",model="ORBIT"},new {at=At(9),provider="test",model="lumen"}},
            usageAliases=new Dictionary<string,string>{{"alias-1.2","bridge"},{"bridge","Lumen"}} }));
        File.WriteAllText(Path.Combine(WorkspaceImport.Current,"providers.json"),"""{"providers":[{"id":"test"},{"id":"other"}]}""");
        File.WriteAllLines(log,[Row(day.AddMinutes(1),200,100,0,0,0,0,"removed"), Row(day.AddMinutes(8),200,200,0,0,0,0,"orbit"),
            Row(day.AddMinutes(9),200,300,0,0,0,0,"vendor/Alias_1p2"), Row(day.AddMinutes(9).AddMilliseconds(1),200,7,0,0,0,0,"lumen"),
            Row(day.AddMinutes(2),200,11,0,0,0,0,"orbit").Replace("test","other")]);
        home.Render();
        await Wait(()=>Shows("18 Token") && Shows("2 次请求") && !Shows("650 Token") && !Shows("removed") && !Shows("Alias_"),
            "failed ledger discards pre-clear snapshot and honors global, model and chained alias cutoffs");
        home.data.Port=0;
        home.Render();
        await Wait(()=>Shows("网关离线") && Shows("18 Token"),"offline reread preserves only allowed rows across providers");
        File.WriteAllText(settings,"{");
        home.Render();
        await Wait(()=>Shows("清除范围") && !Shows("18 Token") && !Shows("lumen"),"unreadable clears suppress disk and snapshot");
        File.Delete(settings);
        home.Render();
        await Wait(()=>Shows("清除范围") && !Shows("lumen"),"missing settings cannot revive cleared log");
        File.WriteAllText(settings,JsonSerializer.Serialize(new {usageCleared=new[]{new {at=At(10)}}}));
        Click("Home");
        await Wait(()=>Shows("该时段暂无请求") && !Shows("18 Token"),"global inclusive cutoff also applies on home");
        Click("用量");
        Click("费用日历");
        await Wait(()=>Shows("该时段暂无记录"),"calendar respects global clear");
        home.data.Port=56565;
        home.UsageReceiver=new UsageServer(_=>Task.FromResult(Page(0,first.Concat(second).ToArray())));
        home.Render();
        await Wait(()=>Shows("1.625 USD"),"restored ledger supplies newer rows after clear");
        var partial = new {t=day,provider="fixture",agent="codex",model="atlas",@in=10,@out=20,status=200,cache_unknown=true};
        home.UsageReceiver=new UsageServer(_=>Task.FromResult(Page(0,[partial, uncertain, Sample(2,100,false,0,"nova"), Sample(3,0,false,0,"nova")])));
        Click("Home");
        await Wait(()=>Shows("Token 已知小计") && Shows("1 次缓存未知") && Shows("1 次 Token 未知") && !Shows("Token 总量"),
            "home distinguishes known subtotal from missing cache and usage");
        Click("用量");
        await Wait(()=>Shows("已知小计 130 Token") && Shows("缓存未知"),"selected day preserves missing component count");
        if(Action("返回趋势")!=null)Click("返回趋势");
        await Wait(()=>Shows("已知小计 130 Token") && Shows("缓存未知") && Action("04-02 · 130 Token")==null &&
            Action("04-02 · 已知小计 130 Token")!=null,"partial trend, distribution and details never assert a complete token total");
    }
}
