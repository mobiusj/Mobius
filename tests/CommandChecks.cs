using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

partial class Checks
{
    static void TogglePrivacy(Shell home,bool enable)
    {
        static void Fire(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        home.UpdateLayout();
        Fire(Find<Button>(home).Single(b=>b.ToolTip as string=="快捷面板"));
        var panel=Application.Current.Windows.OfType<Window>().Single(w=>w.IsVisible && w!=home);
        panel.UpdateLayout();
        Fire(Find<Button>(panel).Single(b=>b.Content as string==(enable?"隐私模式":"退出隐私")));
        home.UpdateLayout();
        panel.Close();
    }

    static bool PrivateSurface(Shell home,params string[] samples)
    {
        home.UpdateLayout();
        return Find<FrameworkElement>(home).Where(c=>c.IsVisible).All(c=> {
            var value=c switch {TextBlock t=>t.Text,TextBox box=>box.Text,_=>""};
            value+=" "+System.Windows.Automation.AutomationProperties.GetName(c)+" "+c.ToolTip;
            return !samples.Any(s=>value.Contains(s,StringComparison.OrdinalIgnoreCase));
        });
    }

    static async Task ExerciseTrayProject(App app,Shell shell,string folder,int delay)
    {
        var root=Directory.CreateDirectory(Path.Combine(folder,"tray-user@example.invalid")).FullName;
        var bin=Directory.CreateDirectory(Path.Combine(folder,"bin")).FullName;
        var log=Path.Combine(folder,"launches");
        Environment.SetEnvironmentVariable(WakeLab,null);
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",log);
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll","MobiusChecks.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name.EndsWith(".exe")?"codex.exe":name));
        void Click(Window window,string label)
        {
            window.UpdateLayout();
            var button=Find<Button>(window).FirstOrDefault(b=>b.IsVisible && b.IsEnabled && b.Content as string==label)
                ??throw new Exception("tray project action unavailable: "+label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
        }
        PressAction(shell,"项目");
        Check(shell.page=="项目","tray returns to a navigable project page");
        Click(shell,"添加项目");
        Find<TextBox>(shell).First(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        Click(shell,"保存项目");
        for(int i=0;i<200 && !Find<Button>(shell).Any(b=>b.IsEnabled && b.Content as string=="继续项目");i++)await Task.Delay(25);
        Check(ShowsFast(shell,root),"project saved before switching to tray");
        shell.Close();
        shell.TrayLeftClick(1);
        await Task.Delay(delay);
        var panel=app.Windows.OfType<Window>().Single(w=>w!=shell);
        Check(!Find<TextBlock>(panel).Any(t=>t.Text.Contains("tray-user")),"left click hides the directory alias");
        Click(panel,"继续项目");
        for(int i=0;i<200 && (!File.Exists(log) || !Find<TextBlock>(shell).Any(t=>t.Text.Contains("首条请求待验证")));i++)await Task.Delay(25);
        Check(!shell.IsVisible && app.Windows.Count==1 && File.ReadAllLines(log).SequenceEqual([ProjectReport(root)]),
            "one tray click and one continue open the selected project while Home stays hidden");
        shell.TrayLeftClick(1);
        await Task.Delay(delay);
        panel=app.Windows.OfType<Window>().Single(w=>w!=shell);
        Click(panel,"隐私模式");
        Check(await Finish(Launch(folder))==0,"ordinary start signals existing desktop");
        for(int i=0;i<100 && !shell.IsVisible;i++)await Task.Delay(25);
        Check(shell.IsVisible && app.Windows.Count==1 && Find<TextBlock>(shell).Any(t=>t.Text.Contains("首条请求待验证")) &&
            !Find<TextBlock>(shell).Any(t=>t.Text.Contains("tray-user")) && File.ReadAllLines(log).Length==1,
            "wake from panel preserves privacy and pending task without relaunch");
    }

    static async Task CommandFlow(string folder,Shell home,Func<Shell> openHome)
    {
        static string Visible(Window window)=>string.Join(" ",Find<TextBlock>(window).Where(t=>t.IsVisible).Select(t=>t.Text));
        static Button? Action(Window window,string label)=>Find<Button>(window).FirstOrDefault(b=>b.IsVisible && b.IsEnabled &&
            (b.Content as string==label || b.ToolTip as string==label));
        static void Fire(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Click(Window window,string label)
        {
            window.UpdateLayout();
            Fire(Action(window,label)??throw new Exception("missing command "+label));
            window.UpdateLayout();
        }
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<200;i++)
            {
                home.UpdateLayout();
                if(done())return;
                await Task.Delay(25);
            }
            throw new Exception(reason);
        }
        var root=Directory.CreateDirectory(Path.Combine(folder,"private@example.invalid")).FullName;
        var bin=Directory.CreateDirectory(Path.Combine(folder,"bin")).FullName;
        var launches=Path.Combine(folder,"launches");
        string[] Launches()
        {
            try{return File.ReadAllLines(launches);}
            catch(IOException){return [];}
        }
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",launches);
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll","MobiusChecks.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name.EndsWith(".exe")?"codex.exe":name));
        Click(home,"添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        Click(home,"保存项目");
        await Wait(()=>Action(home,"继续项目")!=null,"project not saved");
        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        var before=File.ReadAllBytes(index);
        Window Panel()
        {
            Click(home,"快捷面板");
            var panel=Application.Current.Windows.OfType<Window>().Single(w=>w!=home);
            panel.UpdateLayout();
            return panel;
        }
        var panel=Panel();
        Check(Visible(panel).Contains("最近项目") && !Visible(panel).Contains("private@") && !Visible(panel).Contains(folder),
            "default quick panel shows a safe project alias only");
        var resume=Action(panel,"继续项目")??throw new Exception("missing quick continue");
        Fire(resume);
        Fire(resume);
        await Wait(()=>Visible(home).Contains("首条请求待验证") && Launches().Length>0,"quick launch missing");
        Check(File.ReadAllLines(launches).SequenceEqual([ProjectReport(root)]) && before.SequenceEqual(File.ReadAllBytes(index)),
            "one direct launch in the bound directory without rewriting the index");
        panel=Panel();
        Check(Visible(panel).Contains("首条请求待验证") && Action(panel,"继续项目")==null,"active task offers return instead of relaunch");
        Click(panel,"回到任务");
        Click(home,"人工核对");
        Click(home,"已收到完整回复");
        panel=Panel();
        Check(Visible(panel).Contains("任务待验收"),"manual response visible in commands");
        Click(panel,"回到任务");
        Click(home,"验收任务");
        Click(home,"确认完成");
        await Wait(()=>Visible(home).Contains("任务已完成"),"task acceptance missing");
        panel=Panel();
        Check(Visible(panel).Contains("任务已完成") && Action(panel,"继续项目")!=null && File.ReadAllLines(launches).Length==1,
            "returning to the same task and accepting updates the quick action without relaunch");
        panel.Close();
        var second=Directory.CreateDirectory(Path.Combine(folder,"notes")).FullName;
        Click(home,"添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=second;
        Click(home,"保存项目");
        await Wait(()=>Visible(home).Contains(second) && Action(home,"继续项目")!=null,"second project not saved");
        panel=Panel();
        static TextBox Search(Window window)=>Find<TextBox>(window).FirstOrDefault(t=>t.IsVisible)??throw new Exception("missing keyboard search");
        static void Type(Window window,string text)
        {
            var box=Search(window);
            box.Focus();
            box.Text=text;
            window.UpdateLayout();
        }
        static void Press(Window window,Key key)
        {
            var target=Keyboard.FocusedElement as UIElement??window;
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),Environment.TickCount,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
            window.UpdateLayout();
        }
        Type(panel,"private@");
        Check(Visible(panel).Contains("任务已完成") && !Visible(panel).Contains("private@") && !Visible(panel).Contains(second),"bound project search returns a safe alias");
        Press(panel,Key.Down);
        Check(Action(panel,"继续项目")?.IsKeyboardFocused==true,"Down focuses matched project");
        Press(panel,Key.Up);
        Check(Search(panel).IsKeyboardFocused,"Up returns to query");
        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime+10);
        Press(panel,Key.Enter);
        await Wait(()=>Visible(home).Contains(root) && Launches().Length==2,"keyboard selection did not resume the earlier project");
        Check(Launches().All(l=>l==ProjectReport(root)),"keyboard selection reuses target by project identity");
        home.data.Subscriptions=[new("OpenAI","private@example.invalid","test",true)];
        home.data.Items=[new("MCP","fixture-tool","Codex")];
        home.data.Stats=new(0,0,0,0,0,[],[new("fixture-model",1)],[]);
        panel=Panel();
        Type(panel,"private@");
        Click(panel,"隐私模式");
        Check(Search(panel).Text.Length==0 && Visible(panel).Contains("私密项目") && !Visible(panel).Contains("private@") &&
            !Visible(home).Contains(root),"screen share clears the query and hides identifiers in panel and Home");
        Type(panel,"private@");
        Check(!Visible(panel).Contains("私密项目") && !Visible(panel).Contains("private@"),"hidden fields cannot be discovered by matching");
        foreach(var label in new[]{"额度","Agent","路由","用量","Clash"})
        {
            Click(panel,label);
            Check(Visible(panel).Contains("已隐藏") && !Visible(panel).Contains("private@") && !Visible(panel).Contains("fixture-"),"private panel suppresses "+label);
        }
        Click(home,"搜索");
        Check(Search(panel).IsKeyboardFocused,"search switches from a protected tab to the command field");
        Type(panel,"fixture-");
        Check(!Visible(panel).Contains("fixture-"),"Ctrl+K uses the same privacy policy");
        Click(panel,"退出隐私");
        Check(Visible(home).Contains(root),"privacy switch restores Home");
        panel.Close();
        panel=Panel();
        foreach(var (term,category) in new[]{("example.invalid","账号"),("fixture-model","模型"),("fixture-tool","资源"),("最近动作","继续项目")})
        {
            Type(panel,term);
            Check(Visible(panel).Contains(category) && !Visible(panel).Contains("example.invalid") && !Visible(panel).Contains("fixture-"),
                "local search finds a masked command for "+category);
        }
        Type(panel,"fixture-tool");
        Press(panel,Key.Enter);
        Check(home.page=="资源库" && Find<TextBox>(home).Any(t=>t.Text=="fixture-tool"),"resource command selects its matching local result");
        panel=Panel();
        Type(panel,"最近动作");
        var history=Visible(panel);
        Check(history.Contains("查看资源") && history.IndexOf("查看资源")<history.IndexOf("继续项目") && !history.Contains("fixture-") && !history.Contains("private@"),
            "recent navigation precedes launch, aliases mask both targets");
        Type(panel,"查看资源 fixture-tool");
        Press(panel,Key.Enter);
        Check(!panel.IsVisible && home.page=="资源库" && Find<TextBox>(home).Any(t=>t.Text=="fixture-tool"),"action and target search returns to filtered resource");
        panel=Panel();
        Click(panel,"隐私模式");
        Type(panel,"最近动作");
        Check(!Visible(panel).Contains("查看资源") && !Visible(panel).Contains("继续项目"),"recent actions hidden in privacy mode");
        Click(panel,"退出隐私");
        Type(panel,"继续项目 private@");
        Press(panel,Key.Enter);
        await Wait(()=>!panel.IsVisible && home.page=="项目" && Visible(home).Contains(root),"recent launch did not return to exact project");
        Check(Launches().Length==2,"opening recent launch does not replay it");
        home.data.Subscriptions=[new("codex","ChatGPT","work",true,"target","a••• · 118800"),new("codex","ChatGPT","other",true,"other","b••• · 661122")];
        panel=Panel();
        Type(panel,"118800");
        home.data.Subscriptions=home.data.Subscriptions.Reverse().ToArray();
        Press(panel,Key.Enter);
        Check(home.page=="账号" && Visible(home).Contains("所选账号 · ChatGPT · a••• · 118800") && Action(home,"管理此平台")!=null,
            "masked account search targets the correct wallet entry even after reorder");
        panel=Panel();
        Type(panel,"查看账号");
        home.data.Subscriptions=home.data.Subscriptions.Take(1).ToArray();
        Press(panel,Key.Enter);
        Check(Visible(home).Contains("账号已变化") && Action(home,"管理此平台")==null,"missing command target cannot fall through to a different account");
        home.data.Stats=new(6,0,0,0,0,[],[new("gpt-4",5),new("gpt-5",1)],[]);
        var beforePreview=File.ReadAllBytes(index);
        var now=new DateTime(2026,4,2,13,0,0,DateTimeKind.Local);
        home.WalletNow=()=>now;
        string call(int days,int tokens)=>System.Text.Json.JsonSerializer.Serialize(new {t=now.AddDays(-days),provider="local",model="gpt-5",status=200,@in=tokens,@out=0});
        var config=Directory.CreateDirectory(WorkspaceImport.Current).FullName;
        var usageFile=Path.Combine(config,"usage.jsonl");
        File.WriteAllText(Path.Combine(config,"settings.json"),"{}");
        File.WriteAllLines(usageFile,[call(0,30),call(10,60)]);
        panel=Panel();
        Type(panel,"gpt-5");
        Press(panel,Key.Enter);
        await Wait(()=>Action(home,"预览项目模型")!=null,"selected model not loaded");
        Check(home.page=="用量" && Visible(home).Contains("所选模型 · gpt-5") && Action(home,"预览项目模型")!=null,
            "model search selects exact local usage and the preview entry");
        await Wait(()=>Visible(home).Contains("今天 · 请求 1 次 · 30 Token"),"selected model must share today's trend data");
        Click(home,"近 30 天");
        await Wait(()=>Visible(home).Contains("近 30 天 · 请求 2 次 · 90 Token"),"selected model failed to follow 30 day trend");
        File.WriteAllText(usageFile,"");
        Click(home,"今天");
        await Wait(()=>Visible(home).Contains("所选时段缺少此模型记录"),"empty model range retained stale metrics");
        Check(!Visible(home).Contains("90 Token") && Action(home,"预览项目模型")==null,"empty model range has no stale value or preview action");
        File.WriteAllLines(usageFile,[call(0,30),call(10,60)]);
        Click(home,"近 30 天");
        await Wait(()=>Action(home,"预览项目模型")!=null,"model preview after range change");
        TogglePrivacy(home,true);
        Check(PrivateSurface(home,"gpt-5") && Action(home,"预览项目模型")==null,"privacy hides selected usage and model history");
        TogglePrivacy(home,false);
        await Wait(()=>Action(home,"预览项目模型")!=null,"model missing after reread");
        Click(home,"预览项目模型");
        Check(Action(home,"预览变更")!=null && Find<TextBox>(home).Any(t=>t.IsVisible && t.Text=="gpt-5"),"preview carries only the chosen model");
        Click(home,"取消");
        Check(beforePreview.SequenceEqual(File.ReadAllBytes(index)) && Launches().Length==2,"model preview cancel makes no project change or launch");
        Click(home,"项目");
        home.SetTheme(false);
        Click(home,"添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text="unsaved example";
        panel=Panel();
        Type(panel,"Codex");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{true,false})
        {
            home.Width=width;
            home.SetTheme(dark);
            panel.UpdateLayout();
            Check(panel.IsVisible && Search(panel).IsKeyboardFocused && Search(panel).Text=="Codex" &&
                panel.Background==Application.Current.Resources["SkyBackground"],"theme and query at "+width+" dark="+dark);
            Snapshot((FrameworkElement)panel.Content,"commands-"+width+(dark?"-night":"-day"));
        }
        Press(panel,Key.Escape);
        Check(!panel.IsVisible && Find<TextBox>(home).Any(t=>t.IsVisible && t.Text=="unsaved example"),"Escape preserves the project draft");
        panel=Panel();
        Click(panel,"隐私模式");
        Check(!Find<TextBox>(home).Any(t=>t.IsVisible && t.Text.Length>0),"privacy hides an unfinished project path");
        Click(panel,"退出隐私");
        Check(Find<TextBox>(home).Any(t=>t.IsVisible && t.Text=="unsaved example"),"draft restored when leaving private mode");
        panel.Close();
        Click(home,"取消");
        var scenePath=Path.Combine(folder,"Mobius","Private","scenes.dat");
        Desk.Save(scenePath,new[]{new Scene("private-scene",root,DateTimeOffset.Now,new(new(),[],[],""))});
        Click(home,"场景工作台");
        var search=Find<TextBox>(home).Single(t=>t.Tag as string=="搜索场景或项目");
        search.Text=root;
        Check(!PrivateSurface(home,"private-scene"),"bound scene visible before privacy");
        TogglePrivacy(home,true);
        Check(PrivateSurface(home,"private-scene","private@example",root) && Action(home,"绑定目录")==null,"privacy hides bound scene and directory query");
        home.Hide();
        home.Reveal();
        home.SetTheme(true);
        Check(PrivateSurface(home,"private-scene","private@example",root),"wake and theme keep scene private");
        TogglePrivacy(home,false);
        Check(Find<TextBox>(home).Single(t=>t.Tag as string=="搜索场景或项目").Text=="" && !PrivateSurface(home,"private-scene"),"exit restores scenes without sensitive query");
        Click(home,"项目");
        var owner=openHome();
        owner.EnableCommands();
        home.EnableCommands();
        owner.Close();
        panel=Panel();
        CheckNoKeyHints(panel, "command panel");
        Check(Visible(panel).Contains("主窗口或托盘"),"occupied global shortcut names a local fallback");
        panel.Close();
        Click(home,"搜索");
        panel=Application.Current.Windows.OfType<Window>().Single(w=>w!=home);
        Check(Search(panel).IsKeyboardFocused,"local shortcut focuses search when hotkey is occupied");
        panel.Close();
        panel=Panel();
        Type(panel,"notes");
        Directory.Move(second,Path.Combine(folder,"moved"));
        home.Hide();
        Click(panel,"继续项目");
        await Wait(()=>home.IsVisible && Action(home,"重新定位")!=null,"hidden launch failed to reveal relocation");
        Check(Launches().Length==2,"moved directory cannot start the client");
        panel=Panel();
        Check(Visible(panel).Contains("需重新定位") && !Visible(panel).Contains(second),"tray shows the same directory blocker safely");
        Click(panel,"回到任务");
        var movedIndex=File.ReadAllBytes(index);
        Click(home,"重新定位");
        Click(home,"取消");
        Check(movedIndex.SequenceEqual(File.ReadAllBytes(index)),"cancel after tray redirect preserves encrypted index");
        panel=Panel();
        Type(panel,"private@");
        var first=home.Projects.Recent.Single(p=>p.Root==root);
        var attempt=home.CurrentRequest(first)!.Attempt;
        home.PublishSessionEvent(new(Guid.NewGuid(),attempt,Guid.Empty,SessionSource.Desktop,SessionStage.Manual,DateTimeOffset.UtcNow));
        panel.UpdateLayout();
        Check(Visible(panel).Contains("任务待验收") && Search(panel).IsKeyboardFocused && Search(panel).Text=="private@",
            "live session event updates the open search and keeps its focus");
        panel.Close();
        var third=Directory.CreateDirectory(Path.Combine(folder,"review")).FullName;
        Click(home,"添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=third;
        Click(home,"保存项目");
        await Wait(()=>Visible(home).Contains(third) && Action(home,"继续项目")!=null,"review project not saved");
        var project=home.CurrentProject!;
        var library=Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName;
        File.WriteAllText(Path.Combine(library,"library.json"),"{}");
        home.Projects.SavePrivate(project,ProjectCatalog.MatrixKey,new ResourceState(project.Directory,
            new(){["MCP · optional"]=new("missing",TaskTool.Optional,null)},[]));
        panel=Panel();
        Type(panel,"review");
        home.Hide();
        Click(panel,"继续项目");
        await Wait(()=>home.IsVisible && Action(home,"跳过可选并继续")!=null,"hidden resource confirmation did not surface");
        Click(home,"取消");
        await Wait(()=>Action(home,"继续项目")!=null,"resource review did not cancel");
        Check(Launches().Length==2,"cancelling the visible review prevents client launch");
        panel=Panel();
        using(var locked=new FileStream(index,FileMode.Open,FileAccess.Read,FileShare.None))
        {
            Type(panel,"private@");
            Check(Visible(panel).Contains("刷新") && Action(panel,"继续项目")==null,"locked project data gives a recoverable error");
        }
        Click(panel,"刷新项目");
        Check(Action(panel,"回到任务")!=null,"refresh recovers after temporary index failure");
        panel.Close();
    }
}
