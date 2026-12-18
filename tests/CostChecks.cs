using Mobius;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Checks
{
    static async Task CostFlow(string folder, Shell home, Func<Shell> openHome)
    {
        var now = new DateTime(2026, 4, 2, 21, 30, 0, DateTimeKind.Local);
        home.WalletNow = () => now;
        home.data = new Report { Time = now };
        string log = Path.Combine(Directory.CreateDirectory(WorkspaceImport.Current).FullName, "usage.jsonl");
        File.WriteAllText(Path.Combine(WorkspaceImport.Current,"settings.json"),"{}");
        string Record(DateTime t, string model, int input, decimal? cost, string currency = "USD") =>
            JsonSerializer.Serialize(new { t, provider="local", model, agent="Codex", status=200, @in=input,
                @out=input/3, cache_read=input/4, cache_write=input/12, cost, currency, providerAccount="private@example.invalid" });
        var today = now.Date;
        File.WriteAllLines(log, [Record(today.AddDays(-1).AddSeconds(-1),"Older",60,1m),
            Record(today.AddDays(-1),"Nova",0,0m), Record(today,"Atlas",60,1.75m),
            Record(today.AddHours(1),"Unknown",0,null), Record(today.AddHours(2),"Lumen",0,2m,"CNY")]);
        Button? FindAction(string name) => Find<Button>(home).FirstOrDefault(b => b.IsVisible && b.IsEnabled &&
            (b.Content as string == name || AutomationProperties.GetName(b) == name));
        void Click(string name)
        {
            home.UpdateLayout();
            var b = FindAction(name) ?? throw new Exception("missing action " + name);
            b.Focus();
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        bool Shows(string text) => Find<TextBlock>(home).Any(t => t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> ready, string title)
        {
            for (int i=0; i<100 && !ready(); i++) { await Task.Delay(25); home.UpdateLayout(); }
            Check(ready(), title);
        }
        home.Activate();
        Click("用量");
        await Wait(() => Shows("网关离线"), "local history loaded");
        Click("费用日历");
        await Wait(() => Shows("04-02 · 输入 60  输出 20  缓存读 15  缓存写 5 Token") && Shows("100 Token"),
            "daily stack counts cache exactly once");
        Click("近 7 天");
        await Wait(() => Shows("03-31 至 04-02") && Shows("已计价 4 / 5") && Shows("2.75 USD") && Shows("2 CNY"),
            "coverage and separate estimates match observed interval");
        Check(FindAction("04-01 · 0 USD") != null && FindAction("03-30 · USD 无样本") != null,
            "zero cost differs from missing day");
        Click("CNY");
        Click("04-02 · 2 CNY");
        Check(Shows("Lumen") && !Shows("Older") && !Shows("Atlas"), "currency point limits details to that day and currency");
        Click("返回费用日历");
        await Wait(() => FindAction("04-02 · 2 CNY")?.IsKeyboardFocused == true, "return restores currency and day");
        Click("2026-04-02 · 3 次请求 · 100 Token");
        Click("只看未计价");
        Check(Shows("Unknown") && !Shows("Lumen") && !Shows("Atlas"),"calendar day unpriced detail filter");
        Click("返回费用日历");
        Click("未计价 1 条");
        Check(Shows("Unknown") && !Shows("Atlas") && !Shows("Lumen"),"only unpriced details");
        Click("返回费用日历");
        const string march = "2026-03-31 · 1 次请求 · 100 Token";
        const string april = "2026-04-01 · 1 次请求 · 0 Token";
        var prior = FindAction(march) ?? throw new Exception("missing calendar day");
        prior.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount) { RoutedEvent=UIElement.MouseEnterEvent });
        Check(Shows(march) && Shows("1 USD"),"calendar hover gives local date, volume and daily spend");
        prior.Focus();
        prior.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(home),Environment.TickCount,Key.Right)
            { RoutedEvent=Keyboard.PreviewKeyDownEvent });
        Check(FindAction(april)?.IsKeyboardFocused==true && Shows(april) && FindAction("2026-03-30 · 无样本") != null,
            "arrow crosses local month from measured day to zero with gaps intact");
        Click(march);
        Check(Shows("Older") && !Shows("Atlas") && !Shows("Lumen"),"calendar opens matching day only");
        Click("返回费用日历");
        await Wait(()=>FindAction(march)?.IsKeyboardFocused==true && FindAction("04-02 · 2 CNY")!=null,"calendar retains focus and currency");
        Click("上个月");
        await Wait(()=>Shows("2026 年 3 月") && Shows("Older") && !Shows("Atlas"),"full previous local month excludes next midnight");
        Click("下个月");
        await Wait(()=>Shows("2026 年 4 月") && Shows("Atlas") && !Shows("Older") && FindAction("下个月")==null,"current month disables future navigation");
        var demo = new List<string>();
        int[] volume = [30,45,40,24,19,14,22,48,80,75,64,32,19,24,49,67,86,46,36,51,38,62,93,84,61,34,48,30,56,77];
        for (int i=0; i<volume.Length; i++)
        for (int j=0; j<volume[i]; j++)
        {
            int n=volume[i]+j*3;
            demo.Add(JsonSerializer.Serialize(new { t=today.AddDays(i-29).AddHours(8).AddMinutes(7*j),
                @in=3*n, @out=60+6*i, cache_read=n*3-i, cache_write=80+3*i,
                cost=j%21==0 ? (decimal?)null : .006m+j*.00003m, model=j%2==0 ? "Atlas" : "Nova", agent="Codex",
                provider="test",status=200,ttft_ms=110+j,providerAccount="private@example.invalid",session="secret-message" }));
        }
        File.WriteAllLines(log,demo);
        Click("近 30 天");
        await Wait(()=>Shows("30 天有样本"),"full rolling window after month");
        var root = (FrameworkElement)home.Content;
        foreach (bool dark in new[] { false,true })
        foreach (int width in new[] { 1220,780 })
        {
            home.Width=width;
            home.Height=840;
            home.SetTheme(dark);
            Click("费用日历");
            await Wait(()=>Shows("30 天有样本"),"calendar after resize or theme change");
            FindAction("近 30 天")!.Focus();
            await Task.Delay(260);
            var name=$"cost-{(dark ? "dark":"light")}-{width}";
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
            var day = Find<Button>(home).First(b=>AutomationProperties.GetName(b).StartsWith("2026-03-31 ·"));
            day.Focus();
            day.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount) { RoutedEvent=UIElement.MouseEnterEvent });
            await Task.Delay(100);
            if (width==780) Snapshot(root,name+"-calendar");
            Check(Shows("USD") && !Shows("private@") && !Shows("secret-message"),"visible estimate omits account and message");
            Click("隐私模式");
            Check(Shows("用量已隐藏") && !Shows("USD") && !Shows("Atlas") && !Shows("Token") &&
                !Find<FrameworkElement>(home).Any(t=>AutomationProperties.GetName(t).Contains("Token") ||
                    AutomationProperties.GetHelpText(t).Contains("USD") || t.ToolTip?.ToString()?.Contains("USD")==true),
                "privacy clears active annotation and accessible cost");
            Snapshot(root,name+"-private");
            Click("退出隐私模式");
            await Wait(()=>Shows("30 天有样本"),"calendar reloaded after privacy");
        }
        home.Width=1220;
        File.WriteAllText(log,"");
        home.Render();
        await Wait(()=>Shows("该时段暂无记录") && !Shows("USD"),"empty calendar has no inferred spend");
        Snapshot(root,"cost-empty");
        home.data.Port=56565;
        var page1=new { t=today, agent="Codex", provider="local", model="Atlas", status=200, @in=60, @out=20,
            cache_read=15, cache_write=5, priced=true, cost=.05m,providerAccount="private@example.invalid" };
        var page2=new { t=today.AddDays(-1),agent="Codex",provider="local",model="Nova",status=200, @in=10, @out=20,
            cache_unknown=true,cache_read=0, cache_write=0,priced=false,cost=0 };
        bool repeat=false;
        HttpResponseMessage Page(int offset,object item) => new(HttpStatusCode.OK) {
            Content = new StringContent(JsonSerializer.Serialize(new { offset,total=2,rows=new[]{item} })) };
        home.UsageReceiver=new UsageServer(uri=>Task.FromResult(uri.Query.Contains("offset=0") ? Page(0,page1) : Page(1,repeat ? page1 : page2)));
        home.Render();
        await Wait(()=>Shows("已计价 1 / 2") && Shows("0.05 USD") && FindAction("04-01 · 缓存未知")!=null,
            "two pages preserve priced flag and gaps in reported components");
        Check(FindAction("2026-04-01 · 1 次请求 · Token 未知")!=null && Shows("完整分项 1 / 2 天"),
            "missing cache does not produce false heat or complete component coverage");
        Click("2026-04-01 · 1 次请求 · Token 未知");
        Check(Shows("已知小计 30 Token") && Shows("缓存未知"),"day details distinguish partial tokens from measured totals");
        Click("返回费用日历");
        Click("缓存读");
        Check(Shows("04-02 · 输入 60  输出 20  缓存写 5 Token"),"legend removes a series from stack");
        Click("缓存读");
        Click("04-02 · 输入 60  输出 20  缓存读 15  缓存写 5 Token");
        Check(Shows("100 Token") && Shows("Atlas") && !Shows("Nova"),"stack opens single day");
        Click("返回费用日历");
        repeat=true;
        home.Render();
        await Wait(()=>Shows("刷新失败") && Shows("0.05 USD") && !Shows("0.1 USD"),"duplicate page rejected with last valid amount");
        home.UsageReceiver=new UsageServer(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        home.Render();
        await Wait(()=>Shows("权限不足") && !Shows("USD") && !Shows("Atlas"),"forbidden response clears calendar and blocks fallback");
    }
}
