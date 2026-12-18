using Mobius;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

partial class Checks
{
    static Button FastAction(Window window,string label)=>Find<Button>(window).FirstOrDefault(b=>b.IsVisible && b.IsEnabled &&
        (b.Content as string==label || b.ToolTip as string==label))??throw new Exception("missing action "+label);

    static void PressAction(Window window,string name)
    {
        FastAction(window,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
    }

    static readonly LocalResource[] Inventory=Enumerable.Range(1,2000).Select(i=>
        new LocalResource(i%3==0?"子代理":i%3==1?"技能":"MCP",$"demo-{i:0000}",i%2==0?"codex":"claude",i%5==0,i%9==0 && i%5!=0)).ToArray();

    static TextBox SearchField(Window window)=>Find<TextBox>(window).Single(t=>t.IsVisible && t.Tag as string=="搜索资源名称或来源");
    static void InventoryPage(Window home)
    {
        PressAction(home,"Home");
        PressAction(home,"MCP · 打开资源库");
        PressAction(home,"本机资源");
    }

    sealed class LateReply:System.Net.Http.HttpMessageHandler
    {
        internal TaskCompletionSource<System.Net.Http.HttpResponseMessage> Result=new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken cancel)=>Result.Task;
    }

    static async Task LateProbe(string folder,Shell home)
    {
        await AddFastProject(home,Path.Combine(folder,"late"));
        PressAction(home,"数据权限");
        foreach(string name in new[]{"主动测试","外部发送"})
        {
            PressAction(home,"允许"+name);
            PressAction(home,"确认允许");
        }
        using var lag=new LateReply();
        home.ProjectProbeReceiver=lag;
        PressAction(home,"测试连接");
        PressAction(home,"确认发送");
        Check(ShowsFast(home,"正在连接"),"probe in flight");
        PressAction(home,"搜索");
        var panel=Application.Current.Windows.OfType<Window>().Single(w=>w!=home);
        panel.UpdateLayout();
        var query=Find<TextBox>(panel).Single(t=>t.IsVisible);
        query.Text="本机资源";
        query.CaretIndex=3;
        query.Focus();
        home.SetTheme(false);
        panel.UpdateLayout();
        query=Find<TextBox>(panel).Single(t=>t.IsVisible);
        Check(query.IsKeyboardFocused && query.CaretIndex==3 && query.Text=="本机资源" && AutomationProperties.GetName(query).Contains("搜索"),
            "keyboard quick search keeps text, caret and accessible name during a slow request");
        PressAction(panel,"资源库   /   本机资源");
        home.UpdateLayout();
        SearchField(home).Text="demo-2000";
        home.UpdateLayout();
        Check(ShowsFast(home,"demo-2000"),"local inventory reachable while probe is outstanding");
        PressAction(home,"项目");
        PressAction(home,"数据权限");
        lag.Result.SetResult(new(HttpStatusCode.OK));
        await home.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ContextIdle);
        home.UpdateLayout();
        Check(!ShowsFast(home,"已取消或连接超时") && !ShowsFast(home,"HTTP 200") && ShowsFast(home,"0 次响应"),
            "returning to permissions keeps stale probe out of the new view and diagnostics");
    }

    static async Task FastFlow(string folder,Shell home,Func<Shell> openHome)
    {
        if(Environment.GetCommandLineArgs() is [_,"--measure" or "--measure-normal"] args)
        {
            await Measure(folder,home,openHome,args[1]=="--measure-normal");
            return;
        }
        home.Close();
        home=OpenTimedWindow(openHome,true);
        Check(ThemeMatches(home,true),"cold performance window actually uses requested dark theme");
        home.SetTheme(false);
        home.localRows=Inventory;
        home.data.Time=DateTime.Now;
        home.Render();
        home.UpdateLayout();
        InventoryPage(home);
        var input=SearchField(home);
        home.Activate();
        input.Focus();
        input.Text="demo-19";
        input.CaretIndex=7;
        home.SetTheme(true);
        home.UpdateLayout();
        await home.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.Background);
        input=SearchField(home);
        Check(input.IsKeyboardFocused && input.Text=="demo-19" && input.CaretIndex==7 && AutomationProperties.GetName(input)=="搜索资源名称或来源",
            "night theme preserves named search, caret and keyboard focus");
        var list=Find<ListBox>(home).Single();
        var row=Find<ListBoxItem>(list).First();
        Check(row.Focus() && row.IsKeyboardFocused && AutomationProperties.GetName(row).Contains("demo-19"),
            "keyboard reaches a named result in the recycled inventory");
        foreach(var width in new[]{780,1220})
        foreach(var scale in new[]{125,150})
        foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=830;
            var root=(FrameworkElement)home.Content;
            var factor=scale*0.96/VisualTreeHelper.GetDpi(home).PixelsPerInchX;
            root.LayoutTransform=new ScaleTransform(factor,factor);
            home.SetTheme(dark);
            input.Focus();
            input.Text="demo-19";
            home.UpdateLayout();
            Snapshot(home,$"fast-{width}-{scale}-{(dark?"dark":"light")}");
            input.Text="demo-1999";
            home.UpdateLayout();
            Check(input.IsKeyboardFocused && input.ActualWidth>90 && list.Items.Count==1 && ShowsFast(list,"demo-1999"),
                $"search remains usable at {width} {scale}% dark={dark}");
        }
        PressAction(home,"项目");
        await LateProbe(folder,home);
        PressAction(home,"返回项目");
        Environment.SetEnvironmentVariable("PATH",Directory.CreateDirectory(Path.Combine(folder,"empty")).FullName);
        home.Width=780;
        home.Height=550;
        home.UpdateLayout();
        var entry=FastAction(home,"继续项目");
        var top=entry.TranslatePoint(new Point(),home).Y;
        PressAction(home,"继续项目");
        Check(Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains("正在检查项目目录") &&
            Math.Abs(t.TranslatePoint(new Point(),home).Y-top)<entry.ActualHeight+15),
            "continue reports progress beside its trigger at minimum window height");
        await Until(home,()=>ShowsFast(home,"未找到 Codex"),"missing recovery message");
    }

    // The local client accepts a command only after it has verified the selected directory.
    static int TimingClient(int port)
    {
        try
        {
            using var channel=new TcpClient();
            channel.ConnectAsync(IPAddress.Loopback,port).WaitAsync(TimeSpan.FromSeconds(6)).GetAwaiter().GetResult();
            using var stream=channel.GetStream();
            using var reader=new StreamReader(stream);
            using var writer=new StreamWriter(stream){AutoFlush=true};
            writer.WriteLine(ProjectReport(Directory.GetCurrentDirectory()));
            string Command()=>reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult()??"";
            if(Command()!="ping")return 1;
            writer.WriteLine("ready");
            var state=Command();
            if(state is not ("offline" or "online"))return 2;
            string file=state=="offline"?"local.txt":"reply.txt";
            writer.WriteLine(File.ReadAllText(file));
            return 0;
        }
        catch(Exception){return 3;}
    }

    static bool ShowsFast(DependencyObject window,string text)=>Find<TextBlock>(window).Any(t=>t.IsVisible && t.Text.Contains(text));
    static async Task Until(Shell home,Func<bool> done,string reason)
    {
        var timer=Stopwatch.StartNew();
        do
        {
            home.UpdateLayout();
            if(done())return;
            await Task.Delay(5);
        }while(timer.Elapsed.TotalSeconds<8);
        throw new Exception(reason);
    }

    static async Task AddFastProject(Shell home,string root)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root,"local.txt"),"local-answer");
        File.WriteAllText(Path.Combine(root,"reply.txt"),"online-answer");
        PressAction(home,"添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        PressAction(home,"保存项目");
        await Until(home,()=>ShowsFast(home,root),"binding missing");
    }

    static bool ThemeMatches(Shell home,bool dark)=>home.Foreground is SolidColorBrush brush && (brush.Color.R>128)==dark;

    static Shell OpenTimedWindow(Func<Shell> openHome,bool dark)
    {
        var home=openHome();
        home.SetTheme(dark);
        home.UpdateLayout();
        if(!ThemeMatches(home,dark))throw new Exception("wrong initial timing theme");
        return home;
    }

    static async Task Measure(string folder,Shell home,Func<Shell> openHome,bool normal)
    {
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        Environment.SetEnvironmentVariable("PATH",bin);
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll","MobiusChecks.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name.EndsWith(".exe")?"codex.exe":name));
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_TIMING",((IPEndPoint)listener.LocalEndpoint).Port.ToString());
        var roots=new[]{Path.Combine(folder,"first"),Path.Combine(folder,"second")};
        await AddFastProject(home,roots[1]);
        await AddFastProject(home,roots[0]);
        var dpi=VisualTreeHelper.GetDpi(home).PixelsPerInchX;
        Console.WriteLine($"Host DPI {dpi}");
        int current=0;
        var file=Path.Combine(".build","timing-"+Guid.NewGuid().ToString("N")+".csv");
        Console.WriteLine(file);
        using var output=new StreamWriter(file){AutoFlush=true};
        output.WriteLine("width,dark,scale,hostDpi,network,round,path,feedback,ready,response,task,page,filter,theme,status");
        int count=0;
        foreach(int width in new[]{780,1220})
        foreach(bool dark in new[]{false,true})
        foreach(int scale in new[]{125,150})
        foreach(string network in new[]{"weak",normal?"normal":"offline"})
        {
            Console.WriteLine($"{width} dark={dark} {scale}% {network}");
            for(int round=1;round<=30;round++)
            {
                home.Close();
                home=OpenTimedWindow(openHome,dark);
                home.Width=width;
                home.Height=830;
                var factor=scale*0.96/dpi;
                if(Math.Abs(factor-1)>0.001)((FrameworkElement)home.Content).LayoutTransform=new ScaleTransform(factor,factor);
                home.data.Time=DateTime.Now;
                home.localRows=Inventory;
                home.Render();
                home.UpdateLayout();
                foreach(var path in new[]{"cold","hot"})
                {
                    output.Write($"{width},{dark},{scale},{dpi},{network},{round},{path},");
                    if(path=="hot")
                    {
                        current=1-current;
                        PressAction(home,"切换项目");
                        PressAction(home,"选用");
                        await Until(home,()=>ShowsFast(home,roots[current]) && !ShowsFast(home,roots[1-current]),"project change missing");
                    }
                    if(!ShowsFast(home,roots[current]))throw new Exception("wrong home");
                    await TimeTask(home,listener,roots[current],network,output);
                    await TimeList(home,dark,output);
                    output.WriteLine("ok");
                    count++;
                }
            }
        }
        Check(count==960 && !listener.Pending(),"all samples and client handshakes complete");
    }

    static async Task TimeTask(Shell home,TcpListener listener,string root,string network,TextWriter output)
    {
        var button=FastAction(home,"继续项目");
        var timer=Stopwatch.StartNew();
        void Stamp()=>output.Write(FormattableString.Invariant($"{timer.Elapsed.TotalMilliseconds:F3},"));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        home.UpdateLayout();
        if(!ShowsFast(home,"正在检查项目目录"))throw new Exception("missing feedback");
        Stamp();
        using var client=await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
        using var stream=client.GetStream();
        using var reader=new StreamReader(stream);
        using var writer=new StreamWriter(stream){AutoFlush=true};
        async Task Expect(string text)
        {
            if(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8))!=text)throw new Exception("bad client handshake");
        }
        await Expect(ProjectReport(root));
        writer.WriteLine("ping");
        await Expect("ready");
        Stamp();
        // Network availability is a scripted input. Both paths finish a checked task.
        if(network=="weak")await Task.Delay(120);
        writer.WriteLine(network=="offline"?"offline":"online");
        await Expect(network=="offline"?"local-answer":"online-answer");
        Stamp();
        await Until(home,()=>ShowsFast(home,"客户端已退出") && ShowsFast(home,"首条请求待验证"),"missing exit");
        PressAction(home,"人工核对");
        PressAction(home,"已收到完整回复");
        PressAction(home,"验收任务");
        PressAction(home,"确认完成");
        if(!ShowsFast(home,"任务已完成"))throw new Exception("missing receipt");
        Stamp();
    }

    static async Task TimeList(Shell home,bool dark,TextWriter output)
    {
        PressAction(home,"Home");
        PressAction(home,"MCP · 打开资源库");
        var open=FastAction(home,"本机资源");
        var timer=Stopwatch.StartNew();
        void Stamp()=>output.Write(FormattableString.Invariant($"{timer.Elapsed.TotalMilliseconds:F3},"));
        open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        home.UpdateLayout();
        var input=SearchField(home);
        Stamp();
        input.Text="";
        home.UpdateLayout();
        var list=Find<ListBox>(home).Single();
        if(list.Items.Count!=2000 || Find<ListBoxItem>(list).Count()>=80)throw new Exception("inventory unavailable");
        timer.Restart();
        input.Text="demo-1999";
        home.UpdateLayout();
        if(list.Items.Count!=1 || !ShowsFast(list,"demo-1999"))throw new Exception("wrong match");
        Stamp();
        timer.Restart();
        home.SetTheme(!dark);
        home.UpdateLayout();
        if(!ThemeMatches(home,!dark))throw new Exception("timing theme did not switch");
        if(SearchField(home).Text!="demo-1999")throw new Exception("lost search");
        Stamp();
        home.SetTheme(dark);
        home.UpdateLayout();
        if(!ThemeMatches(home,dark))throw new Exception("timing theme did not reset");
        PressAction(home,"项目");
        await home.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.Background);
    }
}
