global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Controls.Primitives;
global using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shell;
using Forms = System.Windows.Forms;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MobiusChecks")]
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0.17763")]

namespace Mobius;

public partial class App : Application
{
#if MOBIUS_COMPAT
    internal static bool CompatibilityBuild => true;
#else
    internal static bool CompatibilityBuild => false;
#endif
    readonly bool startDesktop;
    readonly string? isolatedDirectory;
    public App() : this(true) { }
    internal App(bool startDesktop,string? isolatedDirectory=null)
    {
        this.startDesktop=startDesktop;
        this.isolatedDirectory=isolatedDirectory;
    }

    DesktopActivation? activation;
    protected override void OnExit(ExitEventArgs e)
    {
        activation?.Dispose();
        base.OnExit(e);
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(!startDesktop)return;
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,17763))
        {
            if(e.Args is not ["--self-test"])
                MessageBox.Show("Mobius 需要 64 位 Windows 10 1809（内部版本 17763）或更新版本。按 Win+R 输入 winver 可查看版本。","Mobius");
            Shutdown(3);
            return;
        }
        if(CompatibilityBuild)
            RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        if(e.Args is ["agent-disconnect-dry-run",var client])
        {
            Shutdown(DesktopEngine.Preview(client));
            return;
        }
        if(e.Args is ["--apply-release",var pid,var tag,var target])
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            _=ApplyRelease(pid,tag,target);
            return;
        }
        if(e.Args is ["--self-test"])
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            _=VerifyRelease();
            return;
        }
        var channel=isolatedDirectory==null ? "Mobius.Control.Desktop.2.Embedded" : "Mobius.Check."+Path.GetFileName(isolatedDirectory);
        activation = new DesktopActivation(channel);
        if (!activation.First)
        {
            activation.Request();
            Shutdown();
            return;
        }
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Path.Combine(
            isolatedDirectory??Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mobius","Browser"));
        if(isolatedDirectory!=null)LocalNetwork.Folder=Path.Combine(isolatedDirectory,"Network");
        ShutdownMode=ShutdownMode.OnExplicitShutdown;
        activation.Listen(Dispatcher,()=> {
            if(OperatingSystem.IsWindowsVersionAtLeast(10,0,17763) && MainWindow is Shell current)current.Reveal();
            else if(MainWindow is { IsVisible:true } setup)
            {
                if(setup.WindowState==WindowState.Minimized)setup.WindowState=WindowState.Normal;
                setup.Activate();
            }
        });
        if(!Shell.PrepareWorkspace()) { Shutdown();return; }
        ShutdownMode=ShutdownMode.OnMainWindowClose;
        var shell = new Shell { IsolatedDirectory=isolatedDirectory };
        MainWindow = shell;
        shell.Show();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.17763")]
    async Task VerifyRelease()
    {
        int code=18;
        Shell? window=null;
        try
        {
            var folder=Directory.CreateTempSubdirectory("MobiusCheck-").FullName;
            LocalNetwork.Folder=Path.Combine(folder,"Network");
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Path.Combine(folder,"Mobius","Browser"));
            code=10;
            window=new Shell(false) {IsolatedDirectory=folder,PreviewData=true,ShowInTaskbar=false,ShowActivated=false,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
            window.Show();
            if(CompatibilityBuild && RenderOptions.ProcessRenderMode!=System.Windows.Interop.RenderMode.SoftwareOnly)
                throw new InvalidOperationException();
            window.data.Time=DateTime.Now;
            window.page="配置";
            window.Render();
            if(!File.Exists(Path.Combine(AppContext.BaseDirectory,"engine","presets.json"))) throw new FileNotFoundException();
            code=14;
            int port;
            using(var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0))
            {
                listener.Start();
                port=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
                if(port is <1024 or 3425 or 13426 or 17897)throw new IOException();
                var config=Directory.CreateDirectory(Path.Combine(folder,".config","mobius"));
                using var file=new FileStream(Path.Combine(config.FullName,"settings.json"),FileMode.CreateNew,FileAccess.Write);
                JsonSerializer.Serialize(file,new {port,noAccountDiscovery=true,noWSLAgents=true});
            }
            code=17;
            var environment=await window.BrowserEnvironment();
            if(!Path.GetFullPath(environment.UserDataFolder).StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException();
            code=14;
            await window.StartGateway();
            code=11;
            await window.NavigateManager("agents");
            if(await window.ManagerBrowser!.ExecuteScriptAsync("view==='agents'")!="true")throw new InvalidDataException();
            code=13;
            var actual=window.ManagerBrowser.CoreWebView2.Environment.UserDataFolder;
            if(!Path.GetFullPath(actual).StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException();
            code=15;
            await window.VerifyPanel(actual);
            if(Gateway.Port()!=port)throw new IOException();
            code=12;
            using(LocalNetwork.VerifiedCore()) { }
            if(!File.Exists(Path.Combine(AppContext.BaseDirectory,"licenses","Go-Notices.txt")))throw new InvalidDataException();
            code=0;
        }
        catch(Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException) { code=16; }
        catch(Exception) { /* The exit code identifies the failed stage. */ }
        finally { window?.Close(); Shutdown(code); }
    }
}

public partial class Shell : Window
{
    readonly StackPanel nav = new(), body = new();
    readonly DockPanel layout = new();
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock heading = Txt("",22,"Ink",true), stamp = Txt("",12,"Muted"), notice = Txt("",13,"Blue");
    readonly Border side = new(), foot = new(), brand = new() { Height=58 };
    readonly Forms.NotifyIcon tray = new();
    readonly System.Windows.Threading.DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(45) };
    readonly Button refresh, privacy;
    void UpdatePrivacyButton()
    {
        privacy.ToolTip = HideProjects ? "退出隐私模式" : "隐私模式";
        System.Windows.Automation.AutomationProperties.SetName(privacy, (string)privacy.ToolTip);
        privacy.SetResourceReference(BackgroundProperty, HideProjects ? "Selected" : "Soft");
    }
    internal Report data = new();
    internal string page = "总览";
    bool folded, loading, writing;
    string period = "today";

    Window? quick;
    bool quitting, stoppingProbes;
    async Task ExitDesktop()
    {
        if(quitting || stoppingProbes)return;
        if(!DesktopBusy && routeProbes.Count>0)
        {
            stoppingProbes=true;
            var pending=routeProbes.ToArray();
            foreach(var probe in pending)probe.Key.Cancel();
            try { await Task.WhenAll(pending.Select(probe=>probe.Value)); }
            catch(OperationCanceledException) { }
            catch
            {
                Reveal();
                Notify("测速清理未完成，请检查线路状态和存储权限后重试退出。");
                return;
            }
            finally { stoppingProbes=false; }
        }
        quitting=true;
        Close();
    }
    bool DesktopBusy=>stoppingProbes || writing || transferWriting || openingProject || checkingSession!=null || toolWork!=null || loginAttempt!=null ||
        OwnedWindows.OfType<Window>().Any(dialog=>dialog.IsVisible);
    bool expandedRail;
    bool Narrow => ActualWidth is > 0 and < 960;
    bool Compact => Narrow ? !expandedRail : folded;
    double RailWidth => Compact ? 68 : 180;
    static readonly Dictionary<string,Brush> Palette=new();
    static Brush ColorOf(string key)
    {
        if (SystemParameters.HighContrast && key is "Field" or "Selected") key = "Paper";
        if(!key.StartsWith('#'))return (Brush)Application.Current.FindResource(key);
        if(darkTheme)key=NightColor(key);
        if(Palette.TryGetValue(key,out var brush))return brush;
        brush=(Brush)new BrushConverter().ConvertFromString(key)!;
        brush.Freeze();
        Palette.Add(key,brush);
        return brush;
    }
    static Thickness Gap(double bottom = 12) => new(0,0,0,bottom);
    static readonly FontFamily UiFont = new("Segoe UI, Microsoft YaHei UI");
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    static TextBlock Txt(string value, double size=13, string color="Ink", bool bold=false) => new() {
        Text = value, FontSize = size, Foreground = ColorOf(color), TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
        LineHeight = Math.Ceiling(size * 1.47), FontFamily = UiFont
    };
    static FrameworkElement Glyph(string glyph,double size=16,string color="Blue")
    {
        string? path=glyph switch {
            "\uE72C"=>"M20 5V11H14 M20 11A8 8 0 1 0 19 16",
            "\uE721"=>"M17 10A7 7 0 1 1 3 10A7 7 0 1 1 17 10 M15 15L21 21",
            "\uE700"=>"M3 5H21M3 12H21M3 19H21",
            "\uE921"=>"M4 12H20", "\uE922"=>"M5 5H19V19H5Z",
            "\uE923"=>"M8 8V4H20V16H16M4 8H16V20H4Z",
            "\uE8BB"=>"M5 5L19 19M19 5L5 19",
            "\uEE49"=>"M4 10V4H20V20H13M4 20L13 11M6 11H13V18",
            "\uE76C"=>"M9 5L16 12L9 19", "\uE70D"=>"M5 9L12 16L19 9",
            "\uE701"=>"M2 8Q12 -1 22 8M5.5 12Q12 6 18.5 12M9 16Q12 13 15 16M12 20V19.6",
            "\uE8AB"=>"M3 7H21L17 3M21 17H3L7 21",
            "\uE9D9"=>"M3 18A10 10 0 1 1 21 18M12 15L17 8M6 12L7 13M12 6V7",
            _=>null
        };
        if(path!=null)
        {
            var stroke=new System.Windows.Shapes.Path { Data=Geometry.Parse(path), Stroke=ColorOf(color),
                StrokeThickness=1.85, StrokeLineJoin=PenLineJoin.Round, StrokeStartLineCap=PenLineCap.Round,
                StrokeEndLineCap=PenLineCap.Round, Width=24,Height=24 };
            return new Viewbox {Child=stroke,Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center};
        }
        return new TextBlock {Text=glyph,FontFamily=IconFont,FontSize=size,Foreground=ColorOf(color),
            TextAlignment=TextAlignment.Center,Width=size+2,VerticalAlignment=VerticalAlignment.Center};
    }

    static StackPanel Stack(params UIElement[] items)
    {
        var panel = new StackPanel();
        foreach (var item in items) panel.Children.Add(item);
        return panel;
    }
    static StackPanel Row(params UIElement[] items)
    {
        var panel = Stack(items);
        panel.Orientation = Orientation.Horizontal;
        panel.VerticalAlignment = VerticalAlignment.Center;
        return panel;
    }
    static DockPanel Pair(UIElement main, FrameworkElement action)
    {
        var panel = new DockPanel();
        DockPanel.SetDock(action,Dock.Right);
        action.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.Add(action);
        panel.Children.Add(main);
        return panel;
    }
    static Button Btn(object label,Action action,string kind="normal")
    {
        var button = new Button { Content = label, Padding = new Thickness(12,7,12,7), Margin = new Thickness(0), MinHeight = 32 };
        if (kind != "normal")
        {
            button.Background = kind == "primary" ? ColorOf("Action") : kind == "soft" ? ColorOf("Soft") : Brushes.Transparent;
            button.BorderBrush = Brushes.Transparent;
            button.Foreground = ColorOf(kind=="primary" ? "OnAction" : kind=="link" ? "Blue" : "Primary");
            if(kind=="primary") button.FontWeight=FontWeights.SemiBold;
        }
        button.Click += (_,_) => action();
        return button;
    }
    static Border Frame(UIElement child,string fill="Field",double padding=14,double radius=17) => new() {
        Child = child, Padding = new Thickness(padding), BorderThickness = new Thickness(fill=="Field" ? 1 : 0),
        BorderBrush = ColorOf("White"), CornerRadius = new CornerRadius(radius), Background = ColorOf(fill)
    };
    new static Border Tag(string label,bool good=false)
    {
        var chip = Frame(Txt(label,11.5,good ? "Success" : "Muted"),good ? "SuccessFill" : "#EFF3F9",0,5);
        chip.Padding = new Thickness(8,3,8,3);
        chip.HorizontalAlignment = HorizontalAlignment.Left;
        return chip;
    }
    static Border Line(string title,string more,FrameworkElement action)
    {
        var info = Stack(Txt(title,13,"Ink",true));
        if (more.Length > 0) info.Children.Add(Txt(more,12,"Muted"));
        info.Margin = new Thickness(0,0,10,0);
        return new Border { Child = Pair(info,action), Padding = new Thickness(0,7,0,7),
            BorderBrush = ColorOf("Separator"), BorderThickness = new Thickness(0,0,0,1) };
    }
    static Grid Columns(FrameworkElement left, FrameworkElement right, double ratio = 1)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio,GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1,GridUnitType.Star) });
        left.Margin = new Thickness(0,0,7,0);
        right.Margin = new Thickness(7,0,0,0);
        Grid.SetColumn(right,1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
    void Add(FrameworkElement block)
    {
        block.Margin = Gap(12);
        body.Children.Add(block);
    }
    StackPanel Card(string title,FrameworkElement? action=null)
    {
        var content = Stack(Pair(Txt(title,15,"Ink",true),action ?? new Border()));
        Add(Frame(content));
        return content;
    }
    static Button IconButton(string symbol,string description,Action action)
    {
        var button = Btn(Glyph(symbol,18,"Muted"),action,"link");
        button.Width=36;
        button.Height=34;
        button.Padding=new Thickness(0);
        button.ToolTip = description;
        System.Windows.Automation.AutomationProperties.SetName(button,description);
        return button;
    }

    // Keep normal HWND composition for WebView2 and native resize hit testing.
    // WindowChrome shapes the HWND. Clip the painted content as well so child
    // backgrounds and off-screen renderings follow the same outline.
    static void ShapeWindow(Window window,FrameworkElement surface,double radius,double caption,double resize)
    {
        window.WindowStyle=WindowStyle.None;
        WindowChrome.SetWindowChrome(window,new WindowChrome {
            CaptionHeight=caption, ResizeBorderThickness=new Thickness(resize),
            GlassFrameThickness=new Thickness(0), UseAeroCaptionButtons=false,
            CornerRadius=new CornerRadius(radius)
        });
        void ClipSurface() => surface.Clip=window.WindowState==WindowState.Maximized ? null :
            new RectangleGeometry(new Rect(surface.RenderSize),radius,radius);
        surface.SizeChanged+=(_,_)=>ClipSurface();
        window.StateChanged+=(_,_)=>ClipSurface();
    }

    static void DialogSurface(Window dialog,FrameworkElement content)
    {
        bool resizable=dialog.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        dialog.FontFamily=UiFont;
        dialog.FontSize=13;
        dialog.UseLayoutRounding=true;
        var close=IconButton("\uE8BB","关闭窗口",dialog.Close);
        WindowChrome.SetIsHitTestVisibleInChrome(close,true);
        var header=Pair(Txt(dialog.Title,15,"Ink",true),close);
        header.Height=40;
        header.Margin=new Thickness(20,5,8,0);
        DockPanel.SetDock(header,Dock.Top);
        var surface=new DockPanel {Background=dialog.Background};
        surface.Children.Add(header);
        surface.Children.Add(content);
        ShapeWindow(dialog,surface,18,37,resizable?8:0);
        if(resizable)dialog.StateChanged+=(_,_)=>surface.Margin=new Thickness(
            dialog.WindowState==WindowState.Maximized?SystemParameters.WindowResizeBorderThickness.Left+4:0);
        dialog.Content=surface;
    }

    internal Shell(bool start = true)
    {
        Title = App.CompatibilityBuild ? "Mobius 兼容版" : "Mobius";
        Width = Math.Min(1220,SystemParameters.WorkArea.Width);
        Height = Math.Min(830,SystemParameters.WorkArea.Height);
        MinWidth = 780;
        MinHeight = 550;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        FontFamily = UiFont;
        FontSize = 13;
        // A 5-DIP diagonal grip would fall entirely outside a 22-DIP arc.
        ShapeWindow(this,layout,22,42,9);
        TaskAccepted+=CaptureRating;

        Loaded += (_, _) => LoadAppearance(start);
        Background = ColorOf(SystemParameters.HighContrast ? "Paper" : "SkyBackground");
        layout.Background = Background;
        Foreground = ColorOf("Ink");
        side.Background = ColorOf(SystemParameters.HighContrast ? "Paper" : "Side");
        side.BorderBrush = ColorOf("Edge");
        side.BorderThickness = new Thickness(0,0,1,0);
        side.Padding = new Thickness(8,0,8,8);
        DockPanel.SetDock(side,Dock.Left);
        layout.Children.Add(side);
        var rail = new DockPanel();
        DockPanel.SetDock(foot,Dock.Bottom);
        rail.Children.Add(foot);
        DockPanel.SetDock(brand,Dock.Top);
        rail.Children.Add(brand);
        rail.Children.Add(new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        side.Child = rail;
        var center = new DockPanel();
        layout.Children.Add(center);
        refresh = IconButton("\uE72C","刷新",()=>_ = Reload());
        var maximize=IconButton("\uE922","最大化",()=>WindowState=WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        StateChanged+=(_,_)=> {
            var full=WindowState==WindowState.Maximized;
            layout.Margin=new Thickness(full ? SystemParameters.WindowResizeBorderThickness.Left+4 : 0);
            maximize.Content=Glyph(full?"\uE923":"\uE922",18,"Muted");
            maximize.ToolTip=full?"还原":"最大化";
            System.Windows.Automation.AutomationProperties.SetName(maximize,(string)maximize.ToolTip);
        };
        var search = IconButton("\uE721", "搜索", Search);
        search.Content = Row(Glyph("\uE721", 17, "Muted"), Txt("  搜索", 13, "Muted"));
        search.Width = 84;
        var panelButton = IconButton("\uEE49", "快捷面板", Quick);
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(search,"Ctrl+K");
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(refresh,"F5");
        System.Windows.Automation.AutomationProperties.SetAcceleratorKey(panelButton,"Ctrl+Shift+M");
        search.Margin = new Thickness(7, 0, 7, 0);
        search.SetResourceReference(BackgroundProperty, "Field");
        search.SetResourceReference(BorderBrushProperty, "Edge");
        privacy = IconButton("\uEA18", "隐私模式", () => HideProjects = !HideProjects);
        UpdatePrivacyButton();
        var tools=Row(stamp,search,privacy,refresh,panelButton,
            IconButton("\uE921","最小化",()=>WindowState=WindowState.Minimized),maximize,IconButton("\uE8BB","收起到托盘",Close));
        WindowChrome.SetIsHitTestVisibleInChrome(tools,true);
        tools.Height=58;
        var top=Pair(heading,tools);
        top.Height=58;
        top.Margin=new Thickness(22,0,4,0);
        DockPanel.SetDock(top,Dock.Top);
        center.Children.Add(top);
        DockPanel.SetDock(tabs,Dock.Top);
        center.Children.Add(tabs);
        notice.Margin = new Thickness(24,0,24,12);
        notice.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(notice,Dock.Bottom);
        center.Children.Add(notice);
        scroll.Content = body;
        scroll.Margin = new Thickness(0,0,4,0);
        scroll.Padding = new Thickness(22,4,18,10);
        var surface = new Grid();
        surface.Children.Add(scroll);
        surface.Children.Add(workspace);
        center.Children.Add(surface);
        Content = layout;
        Closed += (_,_) => {LeaveProjectPage();CloseEvidence();CloseWorkspace();};
        SizeChanged += (_, _) => {
            if (!Narrow) expandedRail = false;
            stamp.Visibility = Narrow ? Visibility.Collapsed : Visibility.Visible;
            if (side.Width != RailWidth) DrawNav();
        };
        PreviewKeyDown += (_,e) => {
            if (e.Key == Key.F5) _ = Reload();
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K) Search();
            else if (Keyboard.Modifiers == (ModifierKeys.Control|ModifierKeys.Shift) && e.Key == Key.M) Quick();
            else return;
            e.Handled = true;
        };
        if (!start) return;
        Loaded += async (_,_) => {
            try { LocalNetwork.LoadOptions(); }
            catch { Notify("网络偏好读取失败，已采用默认值。"); }
            LocalNetwork.RecoverProxy();
            Render();
            SetupTray();
            if(IsolatedDirectory==null)
            {
                EnableCommands();
                StartUpdates();
            }
            try { await StartWorkspace(); }
            catch { Notify("内置网关启动失败，请进入接入设置重试。"); }
            if(workspace.Visibility==Visibility.Visible || page=="本机资源")
            {
                data=await Task.Run(()=>Report.Load(period));
                if(workspace.Visibility!=Visibility.Visible && page!="本机资源") Render();
            }
            else await Reload();
            timer.Tick += (_,_)=> {
                if(IsVisible && WindowState!=WindowState.Minimized && page is "总览" or "用量")_=Reload();
                if(!IsVisible || WindowState==WindowState.Minimized || page!="总览")_=PollWallet();
            };
            timer.Start();
        };
        Closing += (_,e)=> {
            if(!quitting)
            {
                e.Cancel=true;
                quick?.Close();
                Hide();
                return;
            }
            if(DesktopBusy)
            {
                quitting=false;
                e.Cancel=true;
                Reveal();
                Notify("请等待当前操作完成后再退出。");
            }
        };
        Closed += (_,_)=> { timer.Stop(); quick?.Close(); tray.Dispose(); };
    }

    internal async Task StartWorkspace()
    {
        // Establish the shared browser profile before the native runtime starts.
        try { await BrowserEnvironment().WaitAsync(TimeSpan.FromSeconds(20)); }
        catch(Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException) { Notify("管理页需要 Microsoft Edge WebView2 运行时，请安装后重启 Mobius。"); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or TimeoutException or System.Runtime.InteropServices.COMException)
        { Notify("内嵌网页初始化失败或超时。请检查 WebView2 和本机用户目录权限，稍后再打开管理页。"); }
        await StartGateway();
    }

    readonly System.Windows.Threading.DispatcherTimer trayClick=new();
    System.Drawing.Point trayPoint;
    long? panelLostFocus;
    internal void TrayLeftClick(int clicks)
    {
        trayClick.Stop();
        if(clicks==2)Reveal();
        else
        {
            var position=Forms.Cursor.Position;
            int interval=Forms.SystemInformation.DoubleClickTime;
            // The notification area can take focus on mouse down, before NotifyIcon sends Click.
            bool dismissed=panelLostFocus is long time && Environment.TickCount64-time<=interval && trayPoint==position;
            panelLostFocus=null;
            if(dismissed)return;
            if(quick!=null) { quick.Close();return; }
            trayPoint=position;
            trayClick.Interval=TimeSpan.FromMilliseconds(interval);
            trayClick.Start();
        }
    }
    internal Forms.ContextMenuStrip TrayMenu=>tray.ContextMenuStrip!;
    void SetupTray()
    {
        tray.Text = "Mobius";
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
        trayClick.Tick+=(_,_)=> {
            trayClick.Stop();
            if(!DesktopBusy)QuickOn(Forms.Screen.FromPoint(trayPoint));
        };
        Closed+=(_,_)=>trayClick.Stop();
        tray.MouseClick+=(_,e)=> {if(e.Button==Forms.MouseButtons.Left)TrayLeftClick(1);};
        tray.MouseDoubleClick+=(_,e)=> {if(e.Button==Forms.MouseButtons.Left)TrayLeftClick(2);};
        var menu=BuildTrayMenu();
        Closed+=(_,_)=>menu.Dispose();
        tray.BalloonTipClicked+=(_,_)=>EndBalloon(true);
        tray.BalloonTipClosed+=(_,_)=>EndBalloon(false);
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
    }
    internal void Reveal()
    {
        trayClick.Stop();
        if(quitting || Dispatcher.HasShutdownStarted)return;
        quick?.Close();
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        var dialog=OwnedWindows.OfType<Window>().LastOrDefault(w=>w.IsVisible && w.IsEnabled);
        if(dialog?.WindowState==WindowState.Minimized)dialog.WindowState=WindowState.Normal;
        (dialog??this).Activate();
    }
    void Restore(string name)
    {
        Reveal();
        if(!IsEnabled || DesktopBusy) { Notify("请等待当前操作完成后再切换页面。");return; }
        if(page!=name)Go(name);
    }
    void Quick()=>QuickOn(Forms.Screen.FromPoint(Forms.Cursor.Position));
    void QuickOn(Forms.Screen display)
    {
        if (quick != null) { quick.Close(); return; }
        if(DesktopBusy) { Reveal();Notify("请等待当前操作完成后再打开快捷面板。");return; }
        var popup = new Window { Title="Mobius",Width=440,Height=520,
            Topmost=true,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,
            FontFamily=FontFamily,FontSize=13,UseLayoutRounding=true,Background=ColorOf("SkyBackground") };
        quickTab="项目";
        quick = popup;
        popup.SourceInitialized+=(_,_)=>TrayDisplay.Place(popup,display);
        var surface=CreatePanel(popup);
        ShapeWindow(popup,surface,18,0,0);
        popup.Content=surface;
        panelLostFocus=null;
        popup.Deactivated+=(_,_)=> {
            if(!popup.IsVisible)return;
            panelLostFocus=Environment.TickCount64;
            trayPoint=Forms.Cursor.Position;
            popup.Close();
        };
        popup.Closed += (_,_)=>quick=null;
        popup.PreviewKeyDown+=(_,e)=> {
            if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.K)
            {
                Search();
                e.Handled=true;
                return;
            }
            if(e.Key!=Key.Escape)return;
            e.Handled=true;
            popup.Close();
        };
        popup.KeyDown += (_,e)=>{if(e.Key == Key.Escape) popup.Close();};
        popup.Show();
        popup.Activate();
    }
    void Search()
    {
        if(quick==null)Quick();
        focusPanelSearch?.Invoke();
    }
    (string Page,bool Compact,int Port,bool Live,bool Ready)? lastNavigation;
    void DrawNav()
    {
        var state=(page,Compact,data.Port,data.Stats!=null,data.Time!=default);
        if(lastNavigation==state)return;
        lastNavigation=state;
        DrawTabs();
        side.Width = RailWidth;
        nav.Children.Clear();
        if(brand.Tag is not bool previous || previous!=Compact)
        {
            brand.Tag=Compact;
            bool refocus = brand.IsKeyboardFocusWithin;
            var toggle=IconButton("\uE700","展开或收起侧栏",()=> {
                if (Narrow) expandedRail = !expandedRail;
                else folded = !folded;
                DrawNav();
            });
            WindowChrome.SetIsHitTestVisibleInChrome(toggle,true);
            toggle.HorizontalAlignment=HorizontalAlignment.Center;
            toggle.Margin=Compact?new Thickness(0):new Thickness(0,0,6,0);
            brand.Child=Compact ? toggle : Row(toggle,Infinity(37,true),Txt("  Mobius",18,"Ink",true));
            if (refocus) toggle.Focus();
        }
        var bottom=Stack();
        bottom.Margin=new Thickness(0,6,0,0);
        string last="";
        foreach (var (group,label,icon,children) in destinations)
        {
            if (group != last && group.Length>0)
            {
                var caption = Txt(Compact ? "" : group,12,"Caption");
                if(Compact)caption.Height=0;
                caption.Margin=new Thickness(12,Compact ? 0 : 10,0,5);
                nav.Children.Add(caption);
                last=group;
            }
            var selected = children.Any(tab=>tab.Key==page);
            var symbol=Glyph(icon,17,selected ? "Primary" : "Muted");
            symbol.Width=19;
            var content=Row(symbol);
            if(!Compact)
            {
                var text=Single(label,13.5,selected ? "Primary" : "Ink",selected);
                text.Margin=new Thickness(11,0,0,0);
                content.Children.Add(text);
            }
            var link = Btn(content,()=>Go(children[0].Key),"link");
            link.ToolTip=label;
            link.HorizontalContentAlignment=Compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            link.Margin=Gap(1);
            link.Padding=Compact?new Thickness(0):new Thickness(10,4,8,4);
            System.Windows.Automation.AutomationProperties.SetName(link,label);
            link.Height=35;
            if(selected)
            {
                link.Background = ColorOf("Selected");
                link.BorderBrush = ColorOf("White");
                System.Windows.Automation.AutomationProperties.SetItemStatus(link, "当前页面");
            }
            (group.Length==0 ? bottom : nav).Children.Add(link);
        }
        var live = !gatewayPaused && data.Stats!=null;
        var lamp = Row(Txt("●",12,live ? "Success" : "Caption"));
        if (!Compact) lamp.Children.Add(Txt(gatewayPaused ? "   网关已暂停" : data.Time==default ? "   正在检测" : live ? $"   网关 127.0.0.1:{data.Port}" : "   网关不可用",12,"Muted"));
        var status=Btn(lamp,()=>Go("诊断"),"link");
        status.Padding = Compact ? new Thickness(0,7,0,7) : new Thickness(8,7,4,7);
        status.ToolTip = "运行诊断";
        System.Windows.Automation.AutomationProperties.SetName(status, "查看网关状态");
        status.HorizontalContentAlignment = Compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        bottom.Children.Add(status);
        foot.Child=bottom;
        foot.BorderBrush=ColorOf("Edge");
        foot.BorderThickness=new Thickness(0,1,0,0);
    }
    void Notify(string message)
    {
        notice.Text = message;
        notice.Visibility = message.Length==0 ? Visibility.Collapsed : Visibility.Visible;
    }
    async Task Reload()
    {
        if (loading || writing || (HideProjects && PageNeedsReview)) return;
        if (workspace.Visibility==Visibility.Visible) { await RefreshWorkspace(); return; }
        if (page=="本机资源") {await RunTransfer("scan");return;}
        if (Area(page)==Area("Clash"))
        {
            refresh.IsEnabled=false;
            try { await RefreshNetwork(); }
            finally { refresh.IsEnabled=true; }
            return;
        }
        loading=true;
        refresh.IsEnabled=false;
        stamp.Text="正在检测…";
        try
        {
            data=await Task.Run(()=>Report.Load(period));
            stamp.Text=$"更新于 {data.Time:HH:mm:ss}   ";
            if (workspace.Visibility!=Visibility.Visible && page!="本机资源" && matrixProject==null) Render();
            else { stamp.Text=""; DrawNav(); }
        }
        catch (Exception e) { stamp.Text="更新失败"; Notify(Report.Error(e)); }
        finally { loading=false; refresh.IsEnabled=true; }
    }
    void Go(string name)
    {
        expandedRail = false;
        if (Area(name) == Area("桌面外观"))
        {
            if (Area(page) != Area(name)) previousPage = page;
        }
        else
        {
            if (name != "账号") commandAccount = null;
            if (name != "用量") commandModel = null;
        }
        if(page=="项目" && name!=page)LeaveProjectPage();
        bool returning=workspace.Visibility==Visibility.Visible;
        var target=Sections.FirstOrDefault(s=>s.Title==name);
        if (target.Key!=null && !HideProjects) { ShowManager(target.Key); return; }
        HideWorkspace();
        page=name;
        Notify("");
        scroll.ScrollToHome();
        if(returning && name=="账号") { data.Subscriptions=null; data.Quotas=null; }
        Render();
        if(returning && name is "总览" or "资源库" or "Clash" or "用量" or "网关" or "诊断") _=Reload();
    }
    // Until a page has a privacy-aware presentation, remove its entire surface (including UI Automation).
    bool PageNeedsReview => page is not ("总览" or "项目" or "场景" or "账号" or "用量" or "费用日历" or "桌面外观");

    internal void Render()
    {
        pollAccounts=null;
        refreshInventory=null;
        updateDisplay=null;
        if (data.Time != default) stamp.Text=$"更新于 {data.Time:HH:mm:ss}   ";
        DrawNav();
        if (workspace.Visibility==Visibility.Visible) return;
        scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        scroll.Content=body;
        body.Children.Clear();
        if (HideProjects && PageNeedsReview)
        {
            Add(Block("隐私模式", Txt("页面详情已隐藏。退出隐私模式后请重新核对。")));
            return;
        }
        if (Sections.Any(section => section.Title == page))
        {
            Add(Frame(Line("已关闭私密页面", "重新打开后可核对内容。", Btn("重新打开", () => Go(page), "primary"))));
            return;
        }
        switch (page)
        {
            case "总览": Overview(); break;
            case "项目": ProjectHome(); break;
            case "资源库": LibraryPage(); break;
            case "本机资源": LocalResourcePage(); break;
            case "Clash": NetworkPage(); break;
            case "代理": ProxyPage(); break;
            case "线路订阅": NetworkProfiles(); break;
            case "连接": case "规则": case "线路日志": NetworkTable(); break;
            case "延迟测试": DelayPage(); break;
            case "网络设置": NetworkOptions(); break;
            case "场景": ScenesPage(); break;
            case "网关": GatewayPage(); break;
            case "用量": case "费用日历": UsagePage(); break;
            case "配置": ConfigPage(); break;
            case "账号": AccountsPage(); break;
            case "诊断": Diagnostics(); break;
            case "桌面外观": AppearancePage(); break;
            case "外部访问": ExternalAccessPage(); break;
            case "关于": About(); break;
        }
    }
}
