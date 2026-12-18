using Mobius;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Checks
{
    static async Task AllowanceFlow(string folder, Shell home, Func<Shell> openHome)
    {
        var now = new DateTimeOffset(new DateTime(2026, 4, 2, 10, 0, 0, DateTimeKind.Local));
        var reset = now.AddHours(3);
        object Account(string id) => new {provider="studio", providerName="Studio", kind="account", on=true,
            pin="studio/"+id, user=id+"@example.invalid", plan="Pro"};
        object Window(string pool, string window, double? remaining, DateTimeOffset resetsAt) =>
            new {name=pool+" · "+window, remaining, resetsAt, pool};
        object Card(string id, params object[] windows) => new {provider="studio", name="Studio", kind="subscription",
            pin="studio/"+id, readAt=now, windows};
        home.WalletNow = () => now;
        home.WalletNotice = (_,_) => {};
        home.data = new Report { Time=now.LocalDateTime,
            Subscriptions=Gateway.ParseAccounts(JsonSerializer.SerializeToElement(new {data=new[] {Account("alba"),Account("belle")}})) };
        void Read(params object[] data)
        {
            home.data.Quotas = Gateway.ParseQuotas(JsonSerializer.SerializeToElement(new {data}));
            home.Render();
            home.UpdateLayout();
        }
        bool Shows(string label) => Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(label));
        Button? Action(string label) => Find<Button>(home).FirstOrDefault(b=>b.IsVisible && b.IsEnabled &&
            (b.Content as string == label || AutomationProperties.GetName(b).Contains(label)));
        void Click(string label)
        {
            var button=Action(label) ?? throw new Exception("missing allowance action " + label);
            button.Focus();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        home.Activate();
        void Both(double first, double second) => Read(
            Card("alba",Window("Atlas","5 小时",first,reset),Window("Atlas","每周",85,reset.AddDays(1)),Window("Nova","5 小时",74,reset)),
            Card("belle",Window("Atlas","5 小时",second,reset)));
        Both(88,69);
        await Task.Delay(80);
        Check(Shows("最低余量") && Shows("69%") && Shows("b•••") && Shows("Atlas · 5 小时") && !Shows("88%"),
            "home singles out the lowest verified balance across accounts and pools");
        Click("账号与额度");
        Check(Shows("消耗趋势") && Shows("样本不足") && Shows("4 个额度窗口") && Shows("共享池") &&
            Action("剩余额度 69%") != null && Shows("04-02 13:00 重置"), "selected pooled window and insufficient samples");
        now = now.AddMinutes(10);
        Both(80,59);
        now = now.AddMinutes(10);
        Both(68,39);
        Check(Shows("预计耗尽 04-02 10:46") && Shows("估计可用 26 分钟") && Shows("3 个样本"),
            "median 1.5 percentage points per minute, exhaustion before reset");
        string first = "04-02 10:00 · 剩余 69%";
        var point = Action(first) ?? throw new Exception("missing sample action");
        point.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=UIElement.MouseEnterEvent});
        Check(Shows(first), "hover shows local sample time and remaining share");
        Click(first);
        Check(Shows("样本 1 / 3") && Shows("69%"), "activate sample to inspect observation");
        Click("查看窗口 · Studio · a•••");
        Check(Shows("估计可用 68 分钟") && !Shows("估计可用 26 分钟") && Action("剩余额度 68%") != null,
            "selecting the same pool in another account changes forecast and ring");
        foreach (int left in new[] {65,62,61,55,51,48,47,42})
        {
            now = now.AddMinutes(5);
            Both(left, 37);
        }
        foreach (var dark in new[] { false, true })
        foreach (int width in new[] {1220, 780})
        {
            home.Width = width;
            home.Height = 840;
            home.SetTheme(dark);
            home.UpdateLayout();
            var root = (FrameworkElement)home.Content;
            var name = $"allowance-{width}-{(dark ? "dark" : "light")}";
            await Task.Delay(360);
            Snapshot(root, name);
            foreach (double scale in new[] {1.25,1.5})
            {
                var bmp = new RenderTargetBitmap((int)(root.ActualWidth*scale),(int)(root.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
                bmp.Render(root);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using var file = File.Create($".build/{name}-{scale*100}.png");
                png.Save(file);
            }
            var sample = Action("04-02 10:00 · 剩余 88%")!;
            sample.Focus();
            sample.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(home),Environment.TickCount, Key.Right)
                { RoutedEvent=Keyboard.PreviewKeyDownEvent });
            Check(Shows("04-02 10:10 · 剩余 80%"),"keyboard advances to the next reading");
            Click("隐私模式");
            Check(Shows("账号与额度已隐藏") && !Shows("Atlas") && !Shows("a•••") && !Shows("42%") &&
                !Find<FrameworkElement>(home).Any(e => new[]{"42%","Atlas","a•••","剩余 88%"}.Any(marker =>
                    AutomationProperties.GetName(e).Contains(marker) || (e.ToolTip as string)?.Contains(marker) == true)),
                "privacy removes aliases, amounts, sample tooltip and accessible names");
            Snapshot(root, name+"-private");
            Click("退出隐私模式");
        }
        now = now.AddMinutes(1);
        Read(Card("alba",Window("Atlas","5 小时",0,reset),Window("Atlas","每周",null,reset.AddDays(1))));
        Check(Shows("已用尽") && Action("剩余额度 0%") != null && Shows("未知"),"measured zero differs from unknown");
        now = now.AddMinutes(16);
        home.Render();
        home.UpdateLayout();
        Check(Shows("样本已过期") && !Shows("估计可用"),"stale sample marks the whole chart");
        Read(Card("alba",Window("Atlas","5 小时",72,reset.AddHours(5))));
        Check(Shows("样本不足") && !Shows("估计可用") && Action("04-02 10:10 · 剩余 80%") == null,"reset removes previous sample series");
        Read();
        await Task.Delay(250);
        Check(Shows("网关离线") && Shows("暂无额度记录") && !Shows("预计耗尽"),"offline no data does not become a zero graph");
        Snapshot((FrameworkElement)home.Content,"allowance-empty");
        var shared = Window("Atlas","每周",51,reset.AddDays(1));
        Read(Card("alba",shared,shared,Window("Nova","每周",46,reset.AddDays(1))),Card("belle",shared));
        Check(Shows("3 个额度窗口") && !Shows("窗口重复"),"identical shared allowance is counted once per account and pool");
    }
}
