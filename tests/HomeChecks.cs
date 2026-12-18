using Mobius;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class Checks
{
    static Image WorkspaceOrb(Shell home) => Find<Image>(home).Single(i => i.IsVisible && i.ActualHeight > 100);

    static byte[] OrbFrame(Image orb, string? file = null, ImageSource? source = null)
    {
        var frame = new RenderTargetBitmap((int)(orb.ActualWidth*2), (int)(orb.ActualHeight*2),192,192,PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen()) dc.DrawImage(source ?? orb.Source, new Rect(0,0,orb.ActualWidth,orb.ActualHeight));
        frame.Render(drawing);
        if (file != null)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(frame));
            using var output = File.Create($".build/{file}.png");
            png.Save(output);
        }
        int stride = frame.PixelWidth * 4;
        var pixels = new byte[frame.PixelHeight * stride];
        frame.CopyPixels(pixels,stride,0);
        return pixels;
    }

    static async Task CaptureOrbit(Image orb)
    {
        const string dir = ".build/orb-motion";
        Directory.CreateDirectory(dir);
        var frames = new List<(long Milliseconds,ImageSource Source)>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 60; i++)
        {
            int wait = (int)(i*80-clock.ElapsedMilliseconds);
            if (wait > 0) await Task.Delay(wait);
            frames.Add((clock.ElapsedMilliseconds,orb.Source));
        }
        File.WriteAllLines(Path.Combine(dir,"times-ms.txt"), frames.Select(f => f.Milliseconds.ToString()));
        for (int i = 0; i < frames.Count; i++) OrbFrame(orb,$"orb-motion/frame-{i:000}",frames[i].Source);
    }

    static async Task HomeFlow(string folder, Shell home, Func<Shell> openHome)
    {
        home.Activate();
        home.Width = 1220;
        home.Height = 800;
        home.SetTheme(false);
        home.UpdateLayout();
        bool Shows(string label) => ShowsFast(home, label);
        FrameworkElement surface = (FrameworkElement)home.Content;
        await Task.Delay(180);
        Check(Shows("最近项目") && Shows("订阅额度") && FastAction(home,"添加项目").Focusable,
            "empty home shows recent projects, subscription and a keyboard action before service discovery");
        await Until(home, () => Shows("该时段暂无请求") && Shows("网关离线"), "missing offline trend");
        Snapshot(surface,"home-empty");
        var orb = WorkspaceOrb(home);
        var still = OrbFrame(orb,"orb-start");
        await Task.Delay(520);
        var later = OrbFrame(orb,"orb-later");
        Check(SystemParameters.ClientAreaAnimation ? !still.SequenceEqual(later) : still.SequenceEqual(later),
            SystemParameters.ClientAreaAnimation ? "workspace ribbons move on the live desktop" : "system animation preference holds the orb still");
        if (SystemParameters.ClientAreaAnimation && Environment.GetEnvironmentVariable("MOBIUS_CAPTURE_ORB") == "1")
            await CaptureOrbit(orb);
        if (SystemParameters.ClientAreaAnimation)
        {
            var detached = new List<WeakReference>();
            var before = OrbFrame(orb,"orb-before-refresh");
            for (var i = 0; i < 3; i++)
            {
                detached.Add(new WeakReference(orb));
                home.Render();
                home.UpdateLayout();
                orb = WorkspaceOrb(home);
                Check(before.SequenceEqual(OrbFrame(orb)), "home refresh keeps the last visible orbit frame");
            }
            OrbFrame(orb,"orb-after-refresh");
            await Task.Delay(360);
            Check(!before.SequenceEqual(OrbFrame(orb,"orb-resumed")), "refreshed orbit keeps playing");
            async Task HoldAndResume(Action pause, Action play, string reason)
            {
                pause();
                await Task.Delay(140);
                var first = OrbFrame(orb);
                await Task.Delay(280);
                Check(first.SequenceEqual(OrbFrame(orb)), "orb paused " + reason);
                play();
                await Task.Delay(380);
                Check(!first.SequenceEqual(OrbFrame(orb)), "orb resumes " + reason);
            }
            await HoldAndResume(() => home.WindowState = WindowState.Minimized, () => home.WindowState = WindowState.Normal,"when minimized");
            await HoldAndResume(home.Hide, home.Show,"when hidden");
            home.Activate();
            for (int i = 0; i < 3; i++)
            {
                detached.Add(new WeakReference(orb));
                PressAction(home,"项目");
                await Task.Delay(100);
                var last = OrbFrame(orb);
                PressAction(home,"Home");
                await Task.Delay(230);
                Check(last.SequenceEqual(OrbFrame(orb)), "detached orb holds its frame after navigation");
                orb = WorkspaceOrb(home);
            }
            await home.Dispatcher.InvokeAsync(() => {}, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Check(detached.All(reference => !reference.IsAlive), "navigation releases prior workspace illustrations");
        }
        bool CardShows(string entry, string count) => Find<TextBlock>(FastAction(home, entry))
            .Any(t => t.IsVisible && t.Text == count);
        Check(CardShows("MCP · 打开资源库", "—") && CardShows("技能 · 打开资源库", "—") && CardShows("子代理 · 打开资源库", "—"),
            "unavailable library is distinct from three measured zeros");
        void Click(string label) => PressAction(home, label);
        Check(CardShows("请求路由","—"),"missing configuration is not a measured zero");
        var providerFile=Path.Combine(Directory.CreateDirectory(WorkspaceImport.Current).FullName,"providers.json");
        foreach(var (json,count) in new[]{("""{"providers":[],"groups":false}""","—"),("""{"providers":[],"groups":[]}""","0"),("""{"providers":[]}""","0")})
        {
            File.WriteAllText(providerFile,json);
            home.Render();
            home.UpdateLayout();
            await Until(home,()=>CardShows("添加供应商","0"),"provider file unavailable");
            Check(CardShows("请求路由",count),"route group count distinguishes malformed, empty and omitted array");
        }
        var paths = new[] {"晨曦工作室", "星图计划", "潮汐观测站"}.Select(s => Path.Combine(folder, s)).ToArray();
        foreach (var path in paths) await AddFastProject(home, path);
        var recent = home.Projects.Recent;
        void History(ProjectWorkspace project, params int[] samples)
        {
            var start = DateTimeOffset.UtcNow.AddDays(-2);
            foreach (int duration in samples)
            {
                var attempt = new ProjectAttempt(project.Id, project.Client, Guid.NewGuid(), Guid.NewGuid(), 1);
                var requestId = Guid.NewGuid();
                var end = start.AddMilliseconds(duration);
                var reply = new GatewayObservation.Reply(start,end,503,false,0,0,1,"local","gpt-5",false);
                var request = new RequestEvidence(attempt, start, [])
                    .Append(new(Guid.NewGuid(),attempt,requestId,SessionSource.Gateway,SessionStage.Started,start))
                    .Append(new(Guid.NewGuid(),attempt,requestId,SessionSource.Gateway,SessionStage.Returned,end,reply));
                home.Projects.RecordModelTask(project,request,null);
                start = start.AddHours(1);
            }
        }
        History(recent[0], 180,250,150,230,205,340,275,280,210,320);
        History(recent[1], 390,440,300,390,270,290,205,325,170,135);
        Click("Home");
        Check(paths.All(p => Shows(Path.GetFileName(p))) && FastAction(home, "继续项目").Focus() &&
            FastAction(home, "MCP · 打开资源库").Focusable, "all three project rows, keyboard continue and MCP shortcut");
        Button? Named(string label) => Find<Button>(home).FirstOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == label);
        var sample = Named("潮汐观测站 · 最近 10 次回复耗时 · 320 ms");
        Check(sample?.Focus() == true && Named("星图计划 · 最近 10 次回复耗时 · 135 ms") != null && Shows("无样本"),
            "only measured replies from the same project populate its accessible sparkline");
        sample!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        home.UpdateLayout();
        Check(Shows("180、250、150、230、205、340、275、280、210、320 ms") && !Shows("390、440"),
            "keyboard opens the chronological samples of just one project");
        sample.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var now = new DateTimeOffset(new DateTime(2026,4,2,22,40,0,DateTimeKind.Local));
        home.WalletNow = () => now;
        home.WalletNotice = (_,_) => {};
        var account = new {provider="studio",providerName="Studio",kind="account",on=true,pin="studio/demo",user="demo@example.invalid",plan="Pro"};
        var card = new {provider="studio",name="Studio",kind="subscription",pin="studio/demo",readAt=now,
            windows=new[]{new { name="Atlas · 5 小时",remaining=68,resetsAt=now.AddHours(3),pool="Atlas" }}};
        var config = Directory.CreateDirectory(WorkspaceImport.Current).FullName;
        File.WriteAllText(Path.Combine(config,"settings.json"),"{}");
        File.WriteAllText(Path.Combine(config,"library.json"), """
            {"mcp":[{"name":"demo-a","agents":["codex","claude"]},{"name":"demo-b"}],"skills":[{"name":"demo-c","agents":["codex"]}],"subagents":[]}
            """);
        File.WriteAllText(Path.Combine(config,"providers.json"), """
            {"providers":[{"id":"studio"},{"id":"local"},{"id":"demo"}],"groups":[{"id":"sky"}]}
            """);
        Desk.Save(Path.Combine(folder,"Mobius","Private","scenes.dat"), new[] { new Scene("demo-scene","",now,new(new(),[],[],"")) });
        home.data = new Report { Time = now.LocalDateTime, Items = Gateway.Library(),
            Subscriptions = Gateway.ParseAccounts(JsonSerializer.SerializeToElement(new {data=new[]{account}})),
            Quotas = Gateway.ParseQuotas(JsonSerializer.SerializeToElement(new {data=new[]{card}})) };
        int[] volume = [26,20,19,13,8,4,5,9,18,36,42,39,25,22,28,54,64,58,38,35,42,32,21];
        var lines = new List<string>();
        void Day(int offset, int hour, int count)
        {
            for (int i = 0; i < count; i++)
                lines.Add(JsonSerializer.Serialize(new { t=now.LocalDateTime.Date.AddDays(offset).AddHours(hour).AddSeconds(i),
                    model="gpt-5", agent=i%2==0 ? "codex" : "claude", provider="local", status=i==18?503:200,
                    @in=600,@out=200,cache_read=150,cache_write=50,cost=.004m,ttft_ms=146 }));
        }
        for (int i = 0; i < volume.Length; i++) Day(0,i,volume[i]);
        Day(-1,9,33);
        File.WriteAllLines(Path.Combine(Directory.CreateDirectory(WorkspaceImport.Current).FullName,"usage.jsonl"), lines);
        Click("设置");
        Find<CheckBox>(home).Single(b=>AutomationProperties.GetName(b)=="减少动效").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("返回首页");
        await Until(home, () => Shows("15%") && Shows("146 ms") && Shows("68%"), "missing summary");
        var reduced = WorkspaceOrb(home);
        var original = OrbFrame(reduced,"orb-static");
        home.Render();
        home.UpdateLayout();
        reduced = WorkspaceOrb(home);
        Check(original.SequenceEqual(OrbFrame(reduced)), "rebuilding a still dashboard never borrows a moving frame");
        await Task.Delay(540);
        Check(original.SequenceEqual(OrbFrame(reduced,"orb-static-later")), "reduced motion keeps the original drawing still");
        await Until(home, () => CardShows("场景工作台","1") && CardShows("Agent 接入","2") &&
            CardShows("添加供应商","3") && CardShows("请求路由","1"), "scene, unique allocation targets, providers and route groups must be separate totals");
        Click("技能 · 打开资源库");
        Check(home.page == "资源库" && Shows("demo-c") && !Shows("demo-a"), "shortcut opens the counted category");
        Click("Home");
        await Until(home, () => Shows("146 ms"), "home after library");
        Click("近 7 天");
        await Until(home, () => Named("04-01 · 33 次请求") != null, "previous date missing");
        Click("Token");
        var point = Named("04-01 · 33,000 Token")!;
        Check(point.Focus() && Shows("04-01 · 33,000 Token"), "home range and unit drive accessible point readout");
        point.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(home, () => home.page == "用量" && Shows("33 次请求") && Shows("33,000 Token"), "point detail mismatch");
        Click("返回趋势");
        Click("Home");
        await Until(home, () => Named("04-01 · 33,000 Token") != null, "home lost range");
        Click("请求数");
        Click("今天");
        Click("账号与额度");
        Check(Shows("68%") && Shows("Atlas"), "home opens the same subscription window");
        Click("Home");
        foreach (bool dark in new[] {false,true}) foreach (int width in new[] {1220,780,959,960,1080,1090,1100,1110})
        {
            home.Width = width;
            home.SetTheme(dark);
            await Until(home, () => Shows("146 ms") && Shows("68%"), "render failed");
            await Task.Delay(110);
            var name = $"home-{width}-{(dark ? "dark" : "light")}";
            Snapshot(surface, name);
            Check(CardShows("MCP · 打开资源库", "2") && CardShows("技能 · 打开资源库", "1") && CardShows("子代理 · 打开资源库", "0"),
                "category totals include unused resources and count each item once " + name);
            var cards = new[] {"MCP · 打开资源库", "技能 · 打开资源库", "子代理 · 打开资源库", "场景工作台", "Agent 接入", "添加供应商", "请求路由"}
                .Select(s => FastAction(home, s)).ToArray();
            double Left(FrameworkElement e) => e.TranslatePoint(new Point(),home).X;
            double Right(FrameworkElement e) => Left(e) + e.ActualWidth;
            var left = Left(Find<TextBlock>(home).First(t => t.IsVisible && t.Text == "最近项目"));
            var right = Right(FastAction(home,"全部项目"));
            var bands = cards.GroupBy(c => c.TranslatePoint(new Point(), home).Y).ToArray();
            var rows = bands.Length;
            Check(cards.All(c => c.Focusable && c.ActualWidth > 105 && c.ActualHeight >= 52) &&
                (width == 1220 ? rows == 1 && cards.Last().TranslatePoint(new Point(0,cards.Last().ActualHeight), home).Y <= home.ActualHeight - 15 : width != 780 || rows > 1),
                "keyboard shortcuts fit the wide viewport and wrap when narrow " + name);
            if (rows > 1)
            {
                cards.Last().BringIntoView();
                await Task.Delay(90);
                Snapshot(surface, name+"-shortcuts");
            }
            Check(bands.All(row => Math.Abs(Left(row.First())-left) <= 1 && Math.Abs(Right(row.Last())-right) <= 1 &&
                row.Max(c => c.ActualWidth)-row.Min(c => c.ActualWidth) <= 1 &&
                row.All(c => Find<TextBlock>(c).All(t => Left(t) >= Left(c) && Right(t) <= Right(c)))),
                "every shortcut row fills the content width with complete labels " + name);
            if (width != 1220 && width != 780)
            {
                Click("Home");
                continue;
            }
            if (rows > 1)
            {
                Click("Home");
                await Until(home, () => Shows("146 ms"), "home return failed");
            }
            foreach (double scale in new[] {1.25,1.5})
            {
                var frame = new RenderTargetBitmap((int)(surface.ActualWidth*scale),(int)(surface.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
                frame.Render(surface);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(frame));
                using var file = File.Create($".build/{name}-{scale*100}.png");
                png.Save(file);
            }
            var primary = FastAction(home, "继续项目");
            var top = primary.TranslatePoint(new Point(),home).Y;
            Check(top > 0 && top < (width == 780 ? 145 : 485), "primary action on first screen " + name);
            Named("潮汐观测站 · 最近 10 次回复耗时 · 320 ms")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click("隐私模式");
            Check(PrivateSurface(home,"潮汐观测站","晨曦工作室","星图计划","Atlas","68%","320 ms"," USD","146 ms",folder,"MCP · 打开资源库","技能 · 打开资源库") &&
                FastAction(home,"继续项目").Focusable, "private dashboard removes samples, balances and project names " + name);
            Snapshot(surface,name+"-private");
            if (width == 1220) Check(Math.Abs(FastAction(home,"继续项目").TranslatePoint(new Point(),home).Y-top) < 5,
                "primary action retains its position while private");
            Click("退出隐私模式");
        }
        var reports = Path.Combine(folder, "launches");
        InstallCodexFixture(Directory.CreateDirectory(Path.Combine(folder, "cli")).FullName, reports);
        var selected = Find<Button>(home).Single(b => AutomationProperties.GetName(b) == "继续项目 · 星图计划");
        for (var i = 0; i < 2; i++) selected.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(home, () => home.page == "项目" && Shows(paths[1]) && File.Exists(reports), "wrong row selected");
        Click("Home");
        Click("回到任务");
        Check(home.CurrentProject?.Root == paths[1] && File.ReadAllLines(reports).SequenceEqual([ProjectReport(paths[1])]),
            "an older row starts exactly once and returns to the same task");
    }
}
