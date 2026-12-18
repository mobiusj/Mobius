using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static string ProjectReport(string path)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)));

    static int ClaudeFixture(string reports,string[] arguments)
    {
        string? mode=Environment.GetEnvironmentVariable("MOBIUS_CHECK_CLAUDE");
        if(arguments is ["--version"])
        {
            if(mode=="slow")Thread.Sleep(2500);
            Console.WriteLine(mode=="unknown"?"unexpected sensitive output":"2.1.211 (Claude Code)");
            return 0;
        }
        if(arguments is ["--help"])
        {
            Console.WriteLine("Usage: claude [options] [command] [prompt]");
            if(mode=="native")Console.WriteLine("  --session-id <uuid>  Use a specific session ID\n  -r, --resume [value]  Resume a conversation");
            return 0;
        }
        if(arguments is ["--session-id" or "--resume",var id] && Guid.TryParseExact(id,"D",out _))
        {
            var cwd=Directory.GetCurrentDirectory();
            var encoded=string.Concat(cwd.Select(c=>char.IsAsciiLetterOrDigit(c)?c:'-'));
            var storage=Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")!;
            var dir=Directory.CreateDirectory(Path.Combine(storage,"projects",encoded));
            string transcript=Path.Combine(dir.FullName,id+".jsonl");
            if(arguments[0]=="--session-id")
                File.WriteAllText(transcript,System.Text.Json.JsonSerializer.Serialize(new{cwd,sessionId=id,type="user"}));
            else if(!File.Exists(transcript))return 1;
            File.AppendAllLines(reports,[arguments[0]+" "+ProjectReport(cwd)+" "+ProjectReport(id)]);
            return 0;
        }
        File.AppendAllLines(reports,["claude "+ProjectReport(Directory.GetCurrentDirectory())+" "+arguments.Length]);
        return 0;
    }

    static void CheckProjectDesktop(string folder,Func<string,Shell,Func<Shell>,Task> flow,string marker)
        =>CheckProjects(folder,flow,marker,enterProjects:true);

    static void CheckProjects(string folder,Func<string,Shell,Func<Shell>,Task> flow,string marker,bool enterProjects=false)
    {
        var app=new App(false) {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.InitializeComponent();
        Shell OpenHome()
        {
            var home=new Shell(false) {PreviewData=true,IsolatedDirectory=folder,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000,
                ShowInTaskbar=false,ShowActivated=false};
            home.Show();
            home.Render();
            home.UpdateLayout();
            if(enterProjects)PressAction(home,"项目");
            return home;
        }
        var window=OpenHome();
        int result=1;
        window.Dispatcher.BeginInvoke(new Action(async ()=> {
            try
            {
                await flow(folder,window,OpenHome);
                ArgumentException.ThrowIfNullOrWhiteSpace(marker);
                Console.WriteLine("PASS "+marker);
                result=0;
            }
            catch(Exception e){Console.Error.WriteLine(e.GetType()==typeof(Exception)?e.Message:e.GetType().Name);}
            finally {app.Shutdown();}
        }));
        app.Run();
        Environment.ExitCode=result;
    }

    static async Task ProjectFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string label)=>Find<Button>(home).FirstOrDefault(b=>b.Content as string==label && b.IsVisible && b.IsEnabled);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<150;i++)
            {
                home.UpdateLayout();
                if(done())return;
                await Task.Delay(20);
            }
            throw new Exception(reason);
        }
        async Task Click(string label)
        {
            await Wait(()=>Action(label)!=null,"missing action: "+label);
            Action(label)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        async Task Add(string root)
        {
            await Click("添加项目");
            Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
            await Click("保存项目");
            await Wait(()=>Shows(root) && Action("继续项目")!=null,"saved directory unavailable on Home");
        }
        var first=Directory.CreateDirectory(Path.Combine(folder,"研发 A","购物车")).FullName;
        await Add(first);
        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        var encrypted=File.ReadAllBytes(index);
        home.Close();
        home=openHome();
        await Wait(()=>Shows(first),"Home lost the project after restart");
        Check(!System.Text.Encoding.UTF8.GetString(encrypted).Contains("Root") && Shows("Codex"),"encrypted project reopened on Home before gateway data");
        var second=Directory.CreateDirectory(Path.Combine(folder,"研发 B","购物车")).FullName;
        await Add(second);
        var reports=Path.Combine(folder,"launches.txt");
        string[] Launches()
        {
            try {return File.ReadAllLines(reports);}
            catch(IOException) {return [];}
        }
        var bin=Directory.CreateDirectory(Path.Combine(folder,"CLI 模拟")).FullName;
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",reports);
        var exe=Path.Combine(bin,"codex.exe");
        void Install()
        {
            foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll"})
                File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name),true);
            File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),exe,true);
        }
        Install();
        var author=Directory.CreateDirectory(Path.Combine(folder,"文稿 & 写作 (甲)")).FullName;
        var saved=File.ReadAllBytes(index);
        await Click("添加项目");
        await Click("Claude Code");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=author;
        await Click("取消");
        Check(saved.SequenceEqual(File.ReadAllBytes(index)),"cancelling Claude selection preserves Codex projects");
        await Click("添加项目");
        await Click("Claude Code");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=author;
        await Click("保存项目");
        await Wait(()=>Shows(author) && Shows("Claude Code") && Action("继续项目")!=null,"Claude not saved");
        home.Close();
        home=openHome();
        await Click("继续项目");
        await Wait(()=>Shows("未找到 Claude Code") && Action("重新检测")!=null,"missing Claude must offer retry");
        var claude=Path.Combine(bin,"claude.exe");
        var storage=Directory.CreateDirectory(Path.Combine(folder,"simulated-config")).FullName;
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",storage);
        Environment.SetEnvironmentVariable("CLAUDE_CODE_PROJECT_DIR_NAME",null);
        File.Copy(exe,claude);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","unknown");
        await Click("重新检测");
        await Wait(()=>Shows("版本未知") && Action("重新检测")!=null,"unrecognized client version accepted");
        Check(Launches().Length==0 && !Shows("sensitive"),"unknown Claude version neither launches nor exposes raw output");
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","slow");
        await Click("重新检测");
        await Click("取消检查");
        await Wait(()=>Shows("已取消") && Action("重新检测")!=null,"cancel probe failed");
        Check(Launches().Length==0,"cancel inspection prevents late launch");
        home.Close();
        home=openHome();
        Check(Shows("上次启动检查已取消"),"cancelled preflight survives desktop restart");
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","limited");
        await Click("继续项目");
        await Wait(()=>Launches().Length>0 && Shows("已打开 Claude Code") && Shows("待验证"),"Claude launch failed");
        Check(Shows("2.1.211") && Shows("续接受限") && Launches().SequenceEqual(["claude "+ProjectReport(author)+" 0"]),"old Claude in selected directory receives no session or command text");
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","native");
        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime+100);
        await Click("继续项目");
        await Wait(()=>Launches().Length==2 && Shows("支持续接"),"no native Claude session");
        string Transcript()=>Directory.GetFiles(storage,"*.jsonl",SearchOption.AllDirectories).Single();
        var id=Path.GetFileNameWithoutExtension(Transcript());
        var identity=ProjectReport(author)+" "+ProjectReport(id);
        Check(Launches()[1]=="--session-id "+identity && !Shows(id) && !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(index)).Contains(id),"native UUID for current Claude project kept private");
        home.Close();
        home=openHome();
        await Click("继续项目");
        await Wait(()=>Launches().Length==3 && Shows("待验证"),"resume after reopening failed");
        Check(Launches()[2]=="--resume "+identity,"resume only saved UUID in the bound directory after restart");
        await Click("隐藏项目");
        home.data.Time=DateTime.Now;
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=780;
            home.SetTheme(dark);
            home.UpdateLayout();
            Snapshot((FrameworkElement)home.Content,$"claude-{width}-{(dark?"dark":"light")}");
        }
        await Click("显示项目");
        var savedSession=File.ReadAllBytes(index);
        var transcript=Transcript();
        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime+100);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","limited");
        await Click("继续项目");
        await Wait(()=>Shows("续接受限") && Action("重新检测")!=null,"downgrade ignored saved UUID");
        Check(Launches().Length==3 && savedSession.SequenceEqual(File.ReadAllBytes(index)),"downgrade requires explicit new session");
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","native");
        File.AppendAllText(transcript,Environment.NewLine+System.Text.Json.JsonSerializer.Serialize(new{sessionId=Guid.NewGuid(),type="assistant"}));
        await Click("重新检测");
        await Wait(()=>Shows("无法核对项目会话") && Action("重新检测")!=null,"mixed session transcript accepted");
        Check(Launches().Length==3,"mixed session IDs block native resume");
        File.WriteAllText(transcript,System.Text.Json.JsonSerializer.Serialize(new{cwd=first,sessionId=id,type="user"}));
        await Click("重新检测");
        await Wait(()=>Shows("无法核对项目会话") && Action("新建会话")!=null,"wrong project could resume");
        Check(Launches().Length==3,"different directory in same UUID transcript blocks resume");
        File.Delete(transcript);
        await Click("重新检测");
        await Wait(()=>Shows("无法核对项目会话") && Action("新建会话")!=null,"deleted Claude session not detected");
        await Click("新建会话");
        await Click("取消");
        Check(Launches().Length==3 && savedSession.SequenceEqual(File.ReadAllBytes(index)),"cancel new session keeps previous private reference");
        await Click("新建会话");
        await Click("确认新建");
        await Wait(()=>Launches().Length==4 && Shows("待验证"),"cannot create session after stale reference");
        Check(Launches()[3].StartsWith("--session-id "+ProjectReport(author)+" ") && Launches()[3]!=Launches()[1],"stale session replaced with a fresh native UUID");
        File.Delete(Transcript());
        File.Delete(reports);
        await Click("切换项目");
        Check(Shows(author) && Shows("Claude Code") && Shows(first) && Shows(second) && Shows("Codex"),"Claude and Codex directories reopened together");
        await Click("选用");
        await Wait(()=>Shows(second) && !Shows(author),"Codex entry lost after Claude selection");
        await Click("切换项目");
        Check(Shows(first) && Shows(second),"same name distinguished by parent directory");
        Find<Button>(home).Last(b=>b.Content as string=="选用" && b.IsVisible).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>Shows(first) && !Shows(second),"incorrect project selected");
        var launch=Action("继续项目")!;
        launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>Shows("待验证"),"expected client launch with pending verification");
        await Task.Delay(60);
        await Click("继续项目");
        await Wait(()=>Launches().Length>0,"fixture client did not report directory");
        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime+100);
        Check(Launches().SequenceEqual([ProjectReport(first)]) && Shows(first),"rapid clicks launch once in selected Codex directory (simulated), verification still pending");
        Check(Action("客户端能力")!=null,"normal Codex launch exposes local capabilities");
        await Click("客户端能力");
        Check(Shows("0.120.0") && Shows("请求关联") && Shows("工具结果") && Shows("工具清单") && Shows("隔离") && Shows("核对时间"),"capability evidence has a version, timestamp and bounded status");
        var moved=Path.Combine(folder,"移动 后");
        await Wait(()=>Shows("客户端已退出"),"previous client still running before relocation");
        Directory.Move(first,moved);
        Directory.CreateDirectory(first);
        var before=File.ReadAllBytes(index);
        await Click("继续项目");
        await Wait(()=>Action("重新定位")!=null,"replacement directory accepted");
        async Task PreviewMove()
        {
            await Click("重新定位");
            Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=moved;
            await Click("核对目录");
            await Wait(()=>Shows(first) && Shows(moved) && Action("确认重新定位")!=null,"missing relocation diff");
        }
        await PreviewMove();
        await Click("取消");
        Check(before.SequenceEqual(File.ReadAllBytes(index)) && Shows(first) && Launches().Length==1,"cancel relocation keeps original binding and blocks replaced folder");
        await PreviewMove();
        await Click("确认重新定位");
        await Wait(()=>Shows(moved) && Action("继续项目")!=null,"move not saved");
        await Click("继续项目");
        await Wait(()=>Shows("待验证") && Launches().Length>=2,"new directory did not open");
        Check(Launches().SequenceEqual([ProjectReport(first),ProjectReport(moved)]),"confirmed directory opens at new location");
        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime+100);
        await Wait(()=>Shows("客户端已退出"),"previous client still running before removal");
        File.Delete(exe);
        await Click("继续项目");
        await Wait(()=>Shows("未找到 Codex") && Action("重新检测")!=null,"missing installer guidance");
        File.WriteAllText(exe,"bad image");
        await Click("重新检测");
        await Wait(()=>Shows("无法启动") && Action("重试启动")!=null,"denied launch has no retry");
        Install();
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_HOLD","1");
        await Click("重试启动");
        await Wait(()=>Shows("待验证") && Launches().Length==3,"retry after client replacement failed");
        Check(Launches().Last()==ProjectReport(moved),"missing CLI, rejected launch and retry recover in place");
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_HOLD",null);
        await Click("隐藏项目");
        home.data.Time=DateTime.Now;
        await Click("切换项目");
        Check(!Shows(moved) && !Shows(second) && !Shows("购物车") && !Shows("移动 后"),"anonymous Home and recent list mask names and paths");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=780;
            home.SetTheme(dark);
            home.UpdateLayout();
            Snapshot((FrameworkElement)home.Content,$"project-{width}-{(dark?"dark":"light")}");
        }
        await Click("显示项目");
        Check(Shows(moved),"reveal selected project");
        await Click("收起");
        var npm=Path.Combine(bin,"node_modules","@openai","codex","bin");
        Directory.CreateDirectory(npm);
        var entry=Path.Combine(npm,"codex.js");
        File.WriteAllText(entry,"// local script fixture");
        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime+100);
        await Wait(()=>Shows("客户端已退出"),"previous client still running before npm replacement");
        File.Move(exe,Path.Combine(bin,"node.exe"));
        await Click("继续项目");
        await Wait(()=>Shows("待验证") && Launches().Length==4,"npm CLI not found");
        Check(Launches().Last()==ProjectReport(moved),"npm CLI via node uses separate argument and selected directory");
        var link=Path.Combine(folder,"linked-project");
        void Junction(string target)
        {
            var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"))
                {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                 WorkingDirectory=folder,ArgumentList={"/d","/c","mklink","/J","linked-project",target}};
            using var child=System.Diagnostics.Process.Start(start)!;
            if(!child.WaitForExit(5000) || child.ExitCode!=0)throw new Exception("fixture junction unavailable");
        }
        Junction("移动 后");
        await Add(link);
        Directory.Delete(link);
        Junction(@"研发 B\购物车");
        await Click("继续项目");
        await Wait(()=>Action("重新定位")!=null,"junction retargeting not detected");
        Check(Launches().Length==4,"junction target changed, blocked before process launch");
        var legacy=Directory.CreateDirectory(Path.Combine(folder,"历史目录")).FullName;
        var scenes=Path.Combine(folder,"Mobius","Private","scenes.dat");
        Desk.Save(scenes,new[]{new Scene("历史场景",legacy,DateTimeOffset.UtcNow,new DeskState(new(),[],[],"sample"))});
        var oldScenes=File.ReadAllBytes(scenes);
        var oldIndex=File.ReadAllBytes(index);
        await Click("添加项目");
        await Click("使用场景目录");
        Check(Find<TextBox>(home).Any(t=>t.Text==legacy) && oldIndex.SequenceEqual(File.ReadAllBytes(index)),"legacy scene path is only a suggestion");
        await Click("取消");
        Check(oldIndex.SequenceEqual(File.ReadAllBytes(index)),"cancel suggestion keeps original index");
        await Click("添加项目");
        await Click("使用场景目录");
        await Click("保存项目");
        await Wait(()=>Shows(legacy) && Action("继续项目")!=null,"suggestion not saved on confirmation");
        Check(oldScenes.SequenceEqual(File.ReadAllBytes(scenes)),"confirmed binding preserves old scene bytes");
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=first;
        Desk.Save(index,new {Version=999,Items=Array.Empty<string>(),Unknown="private"});
        var future=File.ReadAllBytes(index);
        await Click("保存项目");
        await Wait(()=>Shows("只读"),"newer version not read-only");
        Check(future.SequenceEqual(File.ReadAllBytes(index)) && Action("添加项目")==null,"future version read-only even for open editor");
    }
}
