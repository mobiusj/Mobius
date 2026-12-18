using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Mobius;

sealed class DesktopEngine : IDisposable
{
    const string Library = "Mobius.Core.dll";
    [System.Runtime.InteropServices.DllImport(Library, ExactSpelling=true)]
    static extern int MobiusStart([System.Runtime.InteropServices.Out] byte[] buffer, int capacity);
    [System.Runtime.InteropServices.DllImport(Library, ExactSpelling=true)]
    static extern void MobiusStop();
    [System.Runtime.InteropServices.DllImport(Library,EntryPoint="MobiusPreview",ExactSpelling=true)]
    internal static extern int Preview([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string id);
    public bool Alive { get; private set; }
    public string? Version { get; private set; }
    bool disposed;

    public Task<Uri> Start(string? testDirectory)
    {
        Environment.SetEnvironmentVariable("MAGPIE_NO_INSTALL", "1");
        Environment.SetEnvironmentVariable("MAGPIE_NO_STATS", "1");
        Environment.SetEnvironmentVariable("DO_NOT_TRACK", "1");
        Environment.SetEnvironmentVariable("MAGPIE_ADDR",null);
        Environment.SetEnvironmentVariable("MAGPIE_GATEWAY",null);
        if(testDirectory != null)
        {
            foreach(var key in new[]{"USERPROFILE","LOCALAPPDATA","APPDATA","XDG_CONFIG_HOME"})
                Environment.SetEnvironmentVariable(key,testDirectory);
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(testDirectory,".codex"));
        }
        return Task.Run(() => {
            lock(this)
            {
                if(disposed) throw new ObjectDisposedException(nameof(DesktopEngine));
                var buffer = new byte[8192];
                using var manifest = typeof(DesktopEngine).Assembly.GetManifestResourceStream("Mobius.MagpiePin")!;
                using var pin = JsonDocument.Parse(manifest);
                var loaded = Desk.Ask<string>(new {Action="version"});
                if (loaded != pin.RootElement.GetProperty("tag").GetString()) throw new InvalidDataException();
                Version = loaded;
                int length = MobiusStart(buffer,buffer.Length);
                Alive = length > 0;
                if (!Alive || !Uri.TryCreate(System.Text.Encoding.UTF8.GetString(buffer,0,length), UriKind.Absolute, out var link)
                    || link.Scheme!="http" || link.Host!="127.0.0.1" || link.Port<=0 || link.UserInfo!="" || link.AbsolutePath!="/")
                    throw new InvalidDataException();
                return link;
            }
        });
    }

    public void Dispose()
    {
        lock(this)
        {
            disposed=true;
            if(Alive) MobiusStop();
            Alive=false;
        }
    }
}

[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.17763")]
public partial class Shell
{
    internal static readonly (string Key,string Title,string Hint,string Glyph)[] Sections = {
        ("subscriptions","订阅平台","登录订阅平台与添加账号","\uE77B"),
        ("agents","客户端模型","模型选择与推理参数","\uE756"),
        ("sessions","会话","历史记录与工作目录","\uE8BD"),
        ("library","资源编辑","MCP、技能、指令与子代理","\uE8B7"),
        ("artifacts","作品","浏览与分享生成内容","\uE8A5"),
        ("providers","供应商","导入、编辑与测试模型","\uE8D7"),
        ("routing","请求路由","查看转发路径与请求事件","\uE8AB"),
        ("groups","路由组","模型组合与故障切换","\uE80A"),
        ("gateway","网关管理","客户端接入与服务设置","\uE968"),
        ("usage","请求明细","调用记录、费用与统计","\uE9D2"),
        ("masking","隐私脱敏","脱敏规则与命中记录","\uEA18"),
        ("plugins","插件","发现、安装与管理扩展","\uEA86"),
        ("settings","网关设置","偏好、同步与备份","\uE713")
    };
    readonly DockPanel workspace=new() { Visibility=Visibility.Collapsed };
    readonly Grid slot=new();
    readonly TextBlock workspaceMessage=Txt("",14,"Muted");
    readonly DesktopEngine engine=new();
    Task<Uri>? engineStart;
    WebView2? browser;
    Task? initializing;
    int generation;
    int navigating;
    bool directoryIcons;
    TaskCompletionSource<string>? ready;

    string requested="agents";

    internal string? IsolatedDirectory { get; set; }
    internal WebView2? ManagerBrowser => browser;
    string BrowserFolder => Path.Combine(IsolatedDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mobius","Browser");
    Task<CoreWebView2Environment>? environmentTask;
    internal Task<CoreWebView2Environment> BrowserEnvironment()
    {
        if(environmentTask==null || environmentTask.IsFaulted)
        {
            var folder=Directory.CreateDirectory(BrowserFolder).FullName;
            var options=App.CompatibilityBuild ? new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments="--disable-gpu" } : null;
            environmentTask=CoreWebView2Environment.CreateAsync(null,folder,options);
        }
        return environmentTask;
    }
    WebView2 NewBrowser() => new() {
        CreationProperties = new CoreWebView2CreationProperties { UserDataFolder=BrowserFolder },
        Visibility=Visibility.Hidden, DefaultBackgroundColor=System.Drawing.Color.Transparent
    };

    string BrowserAppearance() =>
        $"window.mobiusAppearance?.({JsonSerializer.Serialize(prefs.Dark)},{JsonSerializer.Serialize(ReduceMotion)});";

    void BeginWorkspace(string title)
    {
        EndPluginConsent();
        CloseProjectPrivacy();
        refreshInventory=null;
        updateDisplay=null;
        var reuse=workspace.Visibility==Visibility.Visible && browser?.Visibility==Visibility.Visible && initializing?.IsCompletedSuccessfully==true;
        if(reuse)
        {
            generation++;
            ready?.TrySetCanceled();
            slot.Children.Remove(workspaceMessage);
        }
        else HideWorkspace();
        Notify("");
        page=title;
        stamp.Text="";
        DrawNav();
        if(slot.Parent==null) workspace.Children.Add(slot);
        workspace.Margin=new Thickness(22,4,22,14);
        workspaceMessage.Visibility=reuse?Visibility.Collapsed:Visibility.Visible;
        workspaceMessage.Text="正在打开"+Area(title).Title+"…";
        workspaceMessage.HorizontalAlignment=HorizontalAlignment.Center;
        slot.Children.Add(workspaceMessage);
        scroll.Visibility=Visibility.Collapsed;
        workspace.Visibility=Visibility.Visible;
    }

    void HideWorkspace()
    {
        EndPluginConsent();
        generation++;
        ready?.TrySetCanceled();

        if(browser!=null)
        {
            browser.Visibility=Visibility.Collapsed;
            if(HideProjects)
            {
                // Hidden documents retain unsaved text and modal confirmations. Drop them on privacy entry.
                slot.Children.Remove(browser);
                browser.Dispose();
                browser=null;
                initializing=null;
            }
        }
        slot.Children.Remove(workspaceMessage);
        workspace.Visibility=Visibility.Collapsed;
        scroll.Visibility=Visibility.Visible;
    }

    void CloseWorkspace()
    {
        HideWorkspace();
        browser?.Dispose();
        LocalNetwork.Stop();
        engine.Dispose();
    }

    async Task RefreshWorkspace()
    {
        if(initializing is { IsCompleted:false } || navigating!=0 || !refresh.IsEnabled)return;
        if(browser is {IsVisible:true} web && engine.Alive && initializing?.IsCompletedSuccessfully==true &&
            requested is "settings" or "agents" or "providers" or "gateway" or "usage" or "masking" or "routing" or "groups")
        {
            int current=generation;
            refresh.IsEnabled=false;
            try
            {
                var accepted=await web.ExecuteScriptAsync("window.mobiusRefresh?.() === true");
                if(accepted=="true" || current!=generation)return;
            }
            catch(Exception) { if(current!=generation)return; }
            finally { refresh.IsEnabled=true; }
        }
        initializing=null;
        ShowManager(requested);
    }

    internal async Task NavigateManager(string key)
    {
        if (HideProjects) throw new OperationCanceledException();
        var section=Sections.Single(s=>s.Key==key);
        requested=key;
        BeginWorkspace(section.Title);
        int current=generation;
        if(initializing==null || initializing.IsFaulted || (initializing.IsCompleted && !engine.Alive))
        {
            if(browser!=null) { slot.Children.Remove(browser); browser.Dispose(); }
            browser=NewBrowser();
            WorkspaceCorners.Attach(browser);
            slot.Children.Insert(0,browser);
            initializing=InitializeManager(browser,key=="subscriptions"?"providers":key);
        }
        var web=browser!;
        navigating=current;
        try
        {
            await initializing;
            if(current!=generation)return;
            var encoded=JsonSerializer.Serialize(key);
            ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending=ready.Task;
            directoryIcons=ReadDirectoryPreference();
            await web.ExecuteScriptAsync(BrowserAppearance()+$"window.mobiusDirectoryIcons={JsonSerializer.Serialize(directoryIcons)};void window.mobiusNavigate({encoded},{current})");
            var active=await pending.WaitAsync(TimeSpan.FromSeconds(12));
            if(current!=generation)return;
            if(active!=key && !(key=="subscriptions" && active=="providers"))
            {
                var actual=Sections.FirstOrDefault(s=>s.Key==active);
                if(actual.Key!=null) { requested=actual.Key; page=actual.Title; DrawNav(); }
            }
            workspaceMessage.Visibility=Visibility.Collapsed;
            web.Visibility=Visibility.Visible;
            RestorePluginAccess();
        }
        catch(Exception e)
        {
            if(current!=generation)return;
            web.Visibility=Visibility.Collapsed;
            workspaceMessage.Visibility=Visibility.Visible;
            workspaceMessage.Text=e is WebView2RuntimeNotFoundException ? "请安装 Microsoft Edge WebView2 运行时并重启 Mobius。" : "管理页载入失败，刷新后重试。";
            throw;
        }
        finally { if(navigating==current)navigating=0; }
    }

    async void ShowManager(string key)
    {
        try { await NavigateManager(key); }
        catch(Exception) { Notify("管理引擎连接失败，请检查运行时和引擎文件。"); }
    }

    static bool IsPluginDirectory(Uri url)=>Uri.UnescapeDataString(url.AbsolutePath) is
        "/api/plugins/agents" or "/api/plugins/listings" or "/api/plugins/github" or "/api/plugins/npm" or "/api/plugins/git" or
        "/api/plugins/check" or "/api/plugins/like" or "/api/plugins/changes" or "/api/plugins/market" or "/api/plugins/search" or "/api/plugins/page" or "/api/plugins/counts";

    async Task InitializeManager(WebView2 web,string first,bool panel=false)
    {
        var environment=await BrowserEnvironment();
        await web.EnsureCoreWebView2Async(environment);
        var link=await StartGateway();
        var core=web.CoreWebView2;
        core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested+=(_,args)=> {
            if(Uri.TryCreate(args.Request.Uri,UriKind.Absolute,out var icon) && icon.AbsolutePath=="/api/library/icon" &&
                (!directoryIcons || HideProjects || web!=browser))
            {
                args.Response=environment.CreateWebResourceResponse(null,403,"Offline","");
                return;
            }
            if(Uri.TryCreate(args.Request.Uri,UriKind.Absolute,out var target) && IsPluginDirectory(target) &&
                !(directoryAllowed && !HideProjects && browser==web && web.IsVisible && requested=="plugins" && page=="插件"))
            {
                args.Response=environment.CreateWebResourceResponse(null,403,"Offline","");
                return;
            }
            if(target!=null &&
                (target.Scheme is "data" or "blob" or "about" || target.Scheme==link.Scheme && target.Host==link.Host && target.Port==link.Port))return;
            args.Response=environment.CreateWebResourceResponse(null,403,"Forbidden","");
        };
        core.Settings.AreDevToolsEnabled=false;
        core.Settings.IsBuiltInErrorPageEnabled=false;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=true;
        core.Settings.IsStatusBarEnabled=false;
        if(!panel)core.WebMessageReceived+=(_,args)=> {
            if(HideProjects || browser!=web || !Uri.TryCreate(args.Source,UriKind.Absolute,out var source) ||
                source.GetLeftPart(UriPartial.Authority)!=link.GetLeftPart(UriPartial.Authority) || source.AbsolutePath!="/")return;
            string key;
            try { key=args.TryGetWebMessageAsString(); } catch(ArgumentException) { return; }
            if(key is "theme:dark" or "theme:light"){WorkspaceTheme(key=="theme:dark");return;}
            if(key=="load-failed")
            {
                if(workspace.Visibility==Visibility.Visible)Notify("页面加载失败，请刷新后重试。");
                return;
            }
            if(key=="subscription-ready"){if(web.IsVisible)WelcomeAccount();else {data.Subscriptions=null;data.Quotas=null;}return;}
            if(navigating!=0)
            {
                var prefix=$"ready:{navigating}:";
                if(key.StartsWith(prefix,StringComparison.Ordinal))ready?.TrySetResult(key[prefix.Length..]);
                return;
            }
            if(!web.IsVisible || workspace.Visibility!=Visibility.Visible)return;
            if (key == "gallery-network" && requested == "groups")
            {
                Go("网络设置");
                return;
            }
            var section=Sections.FirstOrDefault(item=>item.Key==key);
            if(section.Key==null || key==requested || (requested=="subscriptions" && key=="providers"))return;
            EndPluginConsent();
            requested=key;
            page=section.Title;
            DrawNav();
            RestorePluginAccess();
        };
        using var script=new StreamReader(typeof(Shell).Assembly.GetManifestResourceStream("Mobius.Workspace.js")!);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(await script.ReadToEndAsync());
        core.Settings.IsPasswordAutosaveEnabled=false;
        var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        core.NavigationStarting+=(_,args)=> {
            if(HideProjects || !Uri.TryCreate(args.Uri,UriKind.Absolute,out var url) || url.Scheme!=link.Scheme || url.Host!=link.Host || url.Port!=link.Port || url.AbsolutePath!="/")
            {
                args.Cancel=true;
                if(!HideProjects && web.IsVisible && args.IsUserInitiated && Uri.TryCreate(args.Uri,UriKind.Absolute,out var external) && external.Scheme=="https" && external.UserInfo.Length==0) Open(external.AbsoluteUri);
            }
        };
        core.NewWindowRequested+=(_,args)=> {
            args.Handled=true;
            if(HideProjects || !web.IsVisible || !Uri.TryCreate(args.Uri,UriKind.Absolute,out var url) || url.Scheme!="https" || url.UserInfo.Length>0)return;
            if(args.IsUserInitiated || (web.IsVisible && requested is ("providers" or "subscriptions") &&
                MessageBox.Show(this,"是否在默认浏览器中打开授权页面？\n"+url.IdnHost,"确认登录站点",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes))Open(url.AbsoluteUri);
        };
        core.NavigationCompleted+=(_,args)=> {
            bool ok=args.IsSuccess && args.HttpStatusCode is >=200 and <400;
            if(loaded.TrySetResult(ok) || ok || panel || web!=browser || !web.IsVisible || HideProjects ||
                args.WebErrorStatus==CoreWebView2WebErrorStatus.OperationCanceled)return;
            EndPluginConsent();
            web.Visibility=Visibility.Collapsed;
            initializing=null;
            workspaceMessage.Text="管理页载入失败，刷新后重试。";
            workspaceMessage.Visibility=Visibility.Visible;
        };
        core.Navigate(link.AbsoluteUri+(panel?"&mode=panel":"&view="+first));
        if(!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(35))) throw new IOException();
        if(panel)await web.ExecuteScriptAsync(BrowserAppearance());
        if(await web.ExecuteScriptAsync(panel?"typeof setPanelTab==='function'":"typeof show === 'function'")!="true") throw new InvalidDataException();
    }

    internal Task<Uri> StartGateway()
    {
        if(engineStart==null || engineStart.IsFaulted || (engineStart.IsCompleted && !engine.Alive))
        {
            HoldPendingGateway();
            engineStart=engine.Start(IsolatedDirectory);
        }
        return engineStart;
    }
}
