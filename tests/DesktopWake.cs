using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Mobius;

partial class Checks
{
    const string WakeLab="MOBIUS_CHECKS_WAKE";
    // Only the process that completes every UI assertion returns this distinct exit code.
    const int OwnerPassed=42;

    static Process Launch(string folder,bool exercise=false,params string[] args)
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe")) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(var arg in args)start.ArgumentList.Add(arg);
        var env=start.Environment;
        env.Clear();
        foreach(var key in new[]{"SystemRoot","WINDIR","SystemDrive","DOTNET_ROOT","DOTNET_ROOT_X64"})
            env[key]=Environment.GetEnvironmentVariable(key);
        env["PATH"]=Environment.SystemDirectory;
        foreach(var key in new[]{"USERPROFILE","HOME","APPDATA","LOCALAPPDATA","XDG_CONFIG_HOME","TEMP","TMP"})env[key]=folder;
        env["CODEX_HOME"]=Path.Combine(folder,".codex");
        env["MAGPIE_NO_ACCOUNTS"]=env["MAGPIE_NO_INSTALL"]=env["MAGPIE_NO_STATS"]="1";
        env["MAGPIE_PARTNERS"]="off";
        env["HTTP_PROXY"]=env["HTTPS_PROXY"]="http://127.0.0.1:1";
        env["NO_PROXY"]="localhost,127.0.0.1";
        env["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"]="--disable-background-networking --proxy-server=http://127.0.0.1:1 --proxy-bypass-list=localhost;127.0.0.1";
        if(args is ["--consent-workspace", var port] && int.TryParse(port, out var localPort) && localPort is >0 and <=65535)
        {
            var proxy="http://127.0.0.1:"+localPort;
            env["HTTP_PROXY"]=env["HTTPS_PROXY"]=env["ALL_PROXY"]=proxy;
            env["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"]="--disable-background-networking --proxy-server="+proxy+" --proxy-bypass-list=localhost;127.0.0.1";
            env["WEBVIEW2_USER_DATA_FOLDER"]=Path.Combine(folder,"Mobius","Browser");
        }
        env[WakeLab]=Path.GetFileName(folder);
        if(exercise)env[WakeLab+"_DRIVE"]="1";
        return Process.Start(start)!;
    }

    static async Task<int> Finish(Process child,int seconds=15)
    {
        using(child)
        {
            try
            {
                var output=child.StandardOutput.ReadToEndAsync();
                var errors=child.StandardError.ReadToEndAsync();
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(seconds));
                Console.Write(await output);
                await errors; // Keep native diagnostics and local paths out of the evidence.
                return child.ExitCode;
            }
            finally { if(!child.HasExited)child.Kill(); }
        }
    }

    static async Task WakeRun(string folder)
    {
        var source=Directory.CreateDirectory(Path.Combine(folder,".config","magpie")).FullName;
        File.WriteAllText(Path.Combine(source,"settings.json"),"{}");
        var codes=await Task.WhenAll(Enumerable.Range(0,5).Select(_=>Finish(Launch(folder,true),35)));
        Check(codes.Count(c=>c==OwnerPassed)==1 && codes.Count(c=>c==0)==4,"five ordinary starts yield one first-run window");
        Check(!Directory.Exists(Path.Combine(folder,".config","mobius")),"cancelling import leaves no workspace");
        CreateDesktopSettings(folder);
        var starts=await Task.WhenAll(Enumerable.Range(0,5).Select(_=>Finish(Launch(folder,true),100)));
        Check(starts.Count(c=>c==OwnerPassed)==1 && starts.Count(c=>c==0)==4,"five cold starts run one desktop gateway");
    }

    static void CreateDesktopSettings(string folder)
    {
        var current=Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName;
        using var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        listener.Start();
        var port=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        File.WriteAllText(Path.Combine(current,"settings.json"),System.Text.Json.JsonSerializer.Serialize(new{port,noAccountDiscovery=true,theme="light"}));
    }

    static async Task ExerciseShell(App app,Window window,string folder)
    {
        var original=new WindowInteropHelper(window).Handle;
        using var settings=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,".config","mobius","settings.json")));
        int port=settings.RootElement.GetProperty("port").GetInt32();
        bool Online()=>Find<TextBlock>(window).Any(t=>t.Text.Contains($"网关 127.0.0.1:{port}"));
        for(int i=0;i<400 && !Online();i++)await Task.Delay(50);
        Check(Online(),"main window serves the isolated gateway");
        var before=await Gateway.GetUsage(port,"today");
        void Click(string name)=>Find<Button>(window).First(b=>b.Content as string==name || b.ToolTip as string==name)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("项目");
        window.UpdateLayout();
        Click("场景工作台");
        window.UpdateLayout();
        var draft=Find<TextBox>(window).First();
        draft.Text="unsaved scene";
        async Task Wake(string state,int count=1)
        {
            var exits=await Task.WhenAll(Enumerable.Range(0,count).Select(_=>Finish(Launch(folder))));
            for(int i=0;i<60 && (!window.IsVisible || window.WindowState==WindowState.Minimized);i++)await Task.Delay(40);
            Check(exits.All(c=>c==0) && app.Windows.Count==1 && new WindowInteropHelper(app.MainWindow).Handle==original &&
                window.IsVisible && window.WindowState!=WindowState.Minimized && Online() &&
                Find<TextBox>(window).Any(box=>box.Text=="unsaved scene" && box.IsVisible) &&
                Find<Button>(window).Any(b=>b.Content as string=="保存当前环境"),
                state+" wake preserves the original workspace, draft and gateway");
        }
        await Wake("visible");
        Click("收起到托盘");
        Check(!window.IsVisible,"close hides the main window");
        await CheckIndependentCommands(folder,window);
        await Wake("hidden");
        Click("最小化");
        Check(window.WindowState==WindowState.Minimized,"minimized from title bar");
        await Wake("minimized x5",5);
        var after=await Gateway.GetUsage(port,"today");
        Check(before.Calls==after.Calls,"same isolated gateway still responds without new model calls");
    }

    static async Task CheckIndependentCommands(string folder,Window owner)
    {
        var update=Launch(folder,false,"--apply-release","invalid","invalid","invalid");
        for(int i=0;i<100 && !update.HasExited;i++)
        {
            update.Refresh();
            if(update.MainWindowHandle!=0 && update.MainWindowTitle=="Mobius" && update.CloseMainWindow())break;
            await Task.Delay(50);
        }
        Check(await Finish(update)==1 && !owner.IsVisible,"invalid release rejected independently of hidden desktop");
        Check(await Finish(Launch(folder,false,"agent-disconnect-dry-run","missing-fixture"))==1 && !owner.IsVisible,
            "unsupported client rejected independently of hidden desktop");
        int result=await Finish(Launch(folder,false,"--self-test"),60);
        Check(result==0 && !owner.IsVisible,"self-test completed independently");
        var workspace=Directory.GetDirectories(folder,"MobiusCheck-*").Single();
        var path=Path.Combine(workspace,".config","mobius","settings.json");
        Check(File.Exists(path),"self-test has independent gateway settings");
        using var settings=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
        var prefs=settings.RootElement;
        var port=prefs.GetProperty("port").GetInt32();
        Check(port is >=1024 and <=65535 and not (3425 or 13426 or 17897) && port!=Gateway.Port() &&
            prefs.GetProperty("noAccountDiscovery").GetBoolean() && prefs.GetProperty("noWSLAgents").GetBoolean(),
            "self-test uses a separate ephemeral gateway with account and WSL discovery off");
        using var released=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,port);
        released.Start();
        released.Stop();
    }

    static int WakeDesktop(string id)
    {
        var folder=Path.GetFullPath(Path.Combine(".build","lab",id));
        if(folder!=Environment.GetEnvironmentVariable("USERPROFILE"))return 1;
        var app=new App(true,folder);
        app.InitializeComponent();
        if(Environment.GetEnvironmentVariable(WakeLab+"_DRIVE")=="1")
        {
            app.Startup+=(_,_)=>app.Dispatcher.BeginInvoke(new Action(async ()=> {
                if(app.Dispatcher.HasShutdownStarted || app.MainWindow==null)return;
                try
                {
                    if(app.MainWindow is Shell window)
                    {
                        if(Environment.GetCommandLineArgs() is [_,"--gateway-pause",var action])
                            await ExerciseGatewayPause(window,folder,action);
                        else if(Environment.GetCommandLineArgs() is [_,"--tray-actions"])
                            await ExerciseTray(app,window,folder);
                        else await ExerciseShell(app,window,folder);
                        app.Shutdown(OwnerPassed);
                        return;
                    }
                    var dialog=app.MainWindow;
                    Check(dialog.Title=="Mobius · 独立工作区" && app.Windows.Count==1,"first-run import is the only window");
                    var original=new WindowInteropHelper(dialog).Handle;
                    var option=Find<CheckBox>(dialog).Single(box=>box.ToolTip as string=="供应商");
                    option.IsChecked=false;
                    dialog.WindowState=WindowState.Minimized;
                    Check(await Finish(Launch(folder))==0,"ordinary start exits after wake");
                    for(int i=0;i<60 && dialog.WindowState==WindowState.Minimized;i++)await Task.Delay(40);
                    Check(dialog.IsVisible && dialog.WindowState!=WindowState.Minimized && app.Windows.Count==1 &&
                        original!=0 && new WindowInteropHelper(app.MainWindow).Handle==original && option.IsChecked==false,
                        "ordinary start restores original minimized import dialog and pending option");
                    dialog.Close();
                    Environment.ExitCode=OwnerPassed;
                }
                catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);Environment.ExitCode=1;app.Shutdown(1);}
            }));
        }
        int result=app.Run();
        return result==0 ? Environment.ExitCode : result;
    }
}
