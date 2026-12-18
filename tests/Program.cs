using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Mobius;
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0.17763")]

partial class Checks
{
    internal static IEnumerable<T> Find<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T item)yield return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            foreach(var child in Find<T>(VisualTreeHelper.GetChild(parent,i)))yield return child;
    }
    static void Snapshot(FrameworkElement root,string name)
    {
        root.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create($".build/{name}.png");
        encoder.Save(file);
    }

    static void Check(bool ok,string title)
    {
        if(!ok) throw new Exception(title);
        Console.WriteLine("PASS " + title);
    }

    [STAThread]
    static void Main()
    {
        var argsForProbe=Environment.GetCommandLineArgs();
        if((Path.GetFileName(Environment.ProcessPath)=="codex.exe" && argsForProbe is [_,"--version" or "--help"] ||
            Path.GetFileName(Environment.ProcessPath)=="node.exe" && argsForProbe is [_,var scriptFile,"--version" or "--help"] && scriptFile.EndsWith("codex.js")) &&
            (argsForProbe[^1]=="--version" || Environment.GetEnvironmentVariable("MOBIUS_CHECK_SCOPE")==null &&
            Environment.GetEnvironmentVariable("MOBIUS_PARALLEL_FIXTURE")==null && Environment.GetEnvironmentVariable("MOBIUS_MATRIX_FIXTURE")==null))
        {
            if(argsForProbe[^1]=="--help" && Environment.GetEnvironmentVariable("MOBIUS_LOGIN_MODE")=="pause-account")
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"help-started"),"ok");
            if(argsForProbe[^1]=="--help" && Environment.GetEnvironmentVariable("MOBIUS_LOGIN_MODE")=="pause-help")
            {
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"help-started"),"ok");
                SpinWait.SpinUntil(()=>File.Exists(Path.Combine(AppContext.BaseDirectory,"switched")),3000);
            }
            Console.WriteLine(argsForProbe[^1]=="--version"?"codex-cli 0.120.0":"Usage: codex [OPTIONS]");
            return;
        }
        if(Path.GetFileName(Environment.ProcessPath)=="codex.exe" && int.TryParse(Environment.GetEnvironmentVariable("MOBIUS_CHECK_TIMING"),out var timingPort))
        {
            Environment.ExitCode=TimingClient(timingPort);
            return;
        }
        if(Environment.GetEnvironmentVariable("MOBIUS_PARALLEL_FIXTURE") is {} parallel &&
            Path.GetFileName(Environment.ProcessPath) is "codex.exe" or "claude.exe")
        {
            Environment.ExitCode=ParallelClient(parallel,Environment.GetCommandLineArgs()[1..]);
            return;
        }
        if(Path.GetFileName(Environment.ProcessPath)=="codex.exe" && Environment.GetCommandLineArgs() is [_,"app-server"] &&
            Environment.GetEnvironmentVariable("MOBIUS_CHECK_SCOPE") is {} advisorLab)
        {
            Environment.ExitCode=AccountClient(advisorLab);
            return;
        }
        if(Path.GetFileName(Environment.ProcessPath)=="codex.exe" && int.TryParse(Environment.GetEnvironmentVariable("MOBIUS_EVIDENCE_PORT"),out var port))
        {
            Environment.ExitCode=EvidenceClient(port).GetAwaiter().GetResult();
            return;
        }
        if(Path.GetFileName(Environment.ProcessPath)=="codex.exe" && Environment.GetEnvironmentVariable("MOBIUS_ACCOUNT_FIXTURE")!=null &&
            File.Exists(Path.Combine(AppContext.BaseDirectory,"events")) && Environment.GetCommandLineArgs() is [_,"-c",..])
        {
            Environment.ExitCode=ToolFixture(Environment.GetCommandLineArgs()[1..]);
            return;
        }
        if(Environment.GetEnvironmentVariable("MOBIUS_ACCOUNT_FIXTURE") is {} lab && Path.GetFileName(Environment.ProcessPath) is "codex.exe" or "claude.exe")
        {
            Environment.ExitCode=AccountClient(lab);
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--interrupt-request"] &&
            Environment.GetEnvironmentVariable(WakeLab) is string labId && Guid.TryParseExact(labId,"N",out _))
        {
            CheckProjectDesktop(Path.GetFullPath(Path.Combine(".build","lab",labId)),InterruptRequest,"interrupt request flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--interrupt-restore",var checkpoint] &&
            Environment.GetEnvironmentVariable(WakeLab) is string restoreId && Guid.TryParseExact(restoreId,"N",out _))
        {
            var restoreRoot=Path.GetFullPath(Path.Combine(".build","lab",restoreId));
            CheckProjectDesktop(restoreRoot,(folder,home,_)=>InterruptRestore(folder,home,checkpoint),"interrupt restore flow complete");
            return;
        }
        if(Path.GetFileName(Environment.ProcessPath) is "node.exe" or "codex.exe" && File.Exists(Path.Combine(AppContext.BaseDirectory,"events")))
        {
            Environment.ExitCode=ToolFixture(Environment.GetCommandLineArgs()[1..]);
            return;
        }
        if (argsForProbe is [_, "--consent-workspace", _] && Environment.GetEnvironmentVariable(WakeLab) is string workspaceId &&
            Guid.TryParseExact(workspaceId,"N",out _))
        {
            var isolated = Path.GetFullPath(Path.Combine(".build", "lab", workspaceId));
            if (isolated!=Environment.GetEnvironmentVariable("USERPROFILE")) { Environment.ExitCode=1; return; }
            LocalNetwork.Folder=Path.Combine(isolated,"network");
            CheckProjects(isolated,ConsentWorkspace,"workspace observation complete");
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--shell-reopen"] &&
            Environment.GetEnvironmentVariable(WakeLab) is string shellId && Guid.TryParseExact(shellId, "N", out _))
        {
            var labRoot = Path.GetFullPath(Path.Combine(".build", "lab", shellId));
            LocalNetwork.Folder = Path.Combine(labRoot, "network");
            CheckOfflineShell(labRoot, ReopenAppearance, "shell restart complete");
            return;
        }
        if(Environment.GetEnvironmentVariable(WakeLab) is string id && Guid.TryParseExact(id,"N",out _))
        {
            Environment.ExitCode=WakeDesktop(id);
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--signal",var signalId] && Guid.TryParseExact(signalId,"N",out _))
        {
            using var sender=new DesktopActivation("Mobius.Check."+signalId);
            if(sender.First)Environment.ExitCode=2;
            else sender.Request();
            return;
        }
        if(Path.GetFileName(Environment.ProcessPath)=="claude.exe" && Environment.GetEnvironmentVariable("MOBIUS_CHECK_CWD") is {} claudeReport)
        {
            if(int.TryParse(Environment.GetEnvironmentVariable("MOBIUS_EVIDENCE_PORT"),out int gatewayPort) &&
                Environment.GetCommandLineArgs() is [_,"--session-id",var session])
                Environment.ExitCode=ClaudeEvidence(gatewayPort,session).GetAwaiter().GetResult();
            else Environment.ExitCode=ClaudeFixture(claudeReport,Environment.GetCommandLineArgs()[1..]);
            return;
        }
        if(Environment.GetEnvironmentVariable("MOBIUS_CHECK_CWD") is {} reportFile &&
            (Path.GetFileName(Environment.ProcessPath)=="codex.exe" ||
             Path.GetFileName(Environment.ProcessPath)=="node.exe" && Environment.GetCommandLineArgs() is [_,var script] &&
             script==Path.Combine(AppContext.BaseDirectory,"node_modules","@openai","codex","bin","codex.js")))
        {
            if(Environment.GetEnvironmentVariable("MOBIUS_MATRIX_FIXTURE")=="yes")
            {
                var args=Environment.GetCommandLineArgs()[1..];
                if(args is ["--help"]){Console.WriteLine("  -c, --config <key=value>");return;}
                var expected="mcp_servers.reader.command="+JsonSerializer.Serialize(Path.Combine(AppContext.BaseDirectory,"reader.exe"));
                string result=args.Length==0?" empty":args is ["-c",var config,"-c","mcp_servers.reader.args=[]"] && config==expected?" reader":" unexpected";
                File.AppendAllLines(reportFile,[ProjectReport(Directory.GetCurrentDirectory())+result]);
                return;
            }
            if(Environment.GetEnvironmentVariable("MOBIUS_CHECK_SCOPE") is {} scopeLab)
            {
                ScopeClient(scopeLab,reportFile);
                return;
            }
            File.AppendAllLines(reportFile,[ProjectReport(Directory.GetCurrentDirectory())]);
            if(Environment.GetEnvironmentVariable("MOBIUS_CHECK_HOLD")=="1")Thread.Sleep(2200);
            return;
        }
        var folder=Path.GetFullPath(Path.Combine(".build","lab",Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(folder);
        if(Environment.GetCommandLineArgs() is [_,"--gateway-pause"])
        {
            try { GatewayPauseRun(folder).GetAwaiter().GetResult(); }
            catch { Environment.ExitCode=1; }
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--tray-actions"])
        {
            try { TrayRun(folder).GetAwaiter().GetResult(); }
            catch(Exception ex){Console.Error.WriteLine(ex.Message);Environment.ExitCode=1;}
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--wake"])
        {
            try { WakeRun(folder).GetAwaiter().GetResult(); }
            catch(Exception ex){Console.Error.WriteLine(ex.Message);Environment.ExitCode=1;}
            return;
        }
        LocalNetwork.Folder=Path.Combine(folder,"network");
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER",Path.Combine(folder,"Mobius","Browser"));
        if(argsForProbe.Any(a=>a is "--workspace" or "--embedded" or "--workspace-ui"))
        {
            foreach(var key in new[]{"USERPROFILE","HOME","APPDATA","LOCALAPPDATA","XDG_CONFIG_HOME","CLAUDE_CONFIG_DIR","OPENCODE_CONFIG_DIR"})
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(folder,".codex"));
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            CreateDesktopSettings(folder);
            if(argsForProbe.Contains("--workspace-ui"))
            {
                CheckProjects(folder,WorkspaceUI,"workspace UI complete");
                return;
            }
        }
        if(Environment.GetCommandLineArgs() is [_,"--presets"])
        {
            CheckPresets(folder);
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--gallery"))
        {
            Environment.ExitCode = GalleryChecks.Run(folder);
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--signed"))
        {
            var stage=Path.GetFullPath(Environment.GetEnvironmentVariable("MOBIUS_OUTPUT") ?? "dist");
            var target=Path.Combine(folder,"Mobius.exe");
            File.WriteAllText(target,"original");
            try {Updates.Replace(stage,target,Updates.Current,_=>throw new IOException("simulated failure"));}
            catch(IOException){Check(File.ReadAllText(target)=="original","rollback on failed relaunch");}
            bool launched=false;
            Updates.Replace(stage,target,Updates.Current,path=>launched=System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductVersion==Updates.Current.ToString());
            Check(launched,"signed file replacement and relaunch callback");
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--resources"))
        {
            TestResources(folder);
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--engine"])
        {
            foreach(var key in new[]{"USERPROFILE","HOME","APPDATA","LOCALAPPDATA","XDG_CONFIG_HOME"})
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(folder,".codex"));
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",Path.Combine(folder,".claude"));
            Environment.SetEnvironmentVariable("OPENCODE_CONFIG_DIR",Path.Combine(folder,"opencode"));
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            CreateDesktopSettings(folder);
            CheckProjectDesktop(folder,EngineFlow,"engine flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--advisor"])
        {
            Environment.SetEnvironmentVariable("OPENAI_BASE_URL",null);
            Environment.SetEnvironmentVariable("ANTHROPIC_BASE_URL",null);
            foreach(var key in new[]{"USERPROFILE","HOME","LOCALAPPDATA","APPDATA","XDG_CONFIG_HOME","CLAUDE_CONFIG_DIR"})
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(folder,".codex"));
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            CheckProjectDesktop(folder,AdvisorFlow,"advisor flow complete");
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--trend-engine"])
        {
            foreach (var key in new[] { "USERPROFILE", "HOME", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "CLAUDE_CONFIG_DIR", "CODEX_HOME" })
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            CreateDesktopSettings(folder);
            CheckProjects(folder, TrendEngineFlow, "trend engine flow complete");
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--cost"])
        {
            CheckOfflineShell(folder, CostFlow, "cost flow complete");
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--trend"])
        {
            CheckOfflineShell(folder, TrendFlow, "trend flow complete");
            return;
        }
        if (argsForProbe is [_, "--consent-process" or "--consent-idle"])
        {
            try { ConsentProcess(folder,argsForProbe[1]=="--consent-idle").GetAwaiter().GetResult(); }
            catch(Exception ex) {Console.Error.WriteLine(ex.GetType()==typeof(Exception)?ex.Message:ex.GetType().Name);Environment.ExitCode=1;}
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--consent"])
        {
            CheckOfflineShell(folder, ConsentFlow, "consent flow complete");
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--corners"])
        {
            CheckOfflineShell(folder, CornerFlow, "corners flow complete");
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--shell"])
        {
            CheckOfflineShell(folder, ShellFlow, "shell flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--launch" or "--rank" or "--commands"])
        {
            foreach(var key in new[]{"USERPROFILE","LOCALAPPDATA","APPDATA","XDG_CONFIG_HOME","CLAUDE_CONFIG_DIR"})
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            (Func<string,Shell,Func<Shell>,Task> flow,string marker) test=Environment.GetCommandLineArgs()[1] switch {
                "--rank"=>(RankFlow,"rank flow complete"),
                "--commands"=>(CommandFlow,"commands flow complete"),
                _=>(LaunchFlow,"launch flow complete")
            };
            CheckProjectDesktop(folder,test.flow,test.marker);
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--acceptance" or "--parallel" or "--resume" or "--repair" or "--timeline"])
        {
            foreach(var key in new[]{"USERPROFILE","LOCALAPPDATA","APPDATA","XDG_CONFIG_HOME","CLAUDE_CONFIG_DIR","CODEX_HOME"})
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            Environment.SetEnvironmentVariable("CLAUDE_CODE_PROJECT_DIR_NAME",null);
            Environment.SetEnvironmentVariable("HOME",folder);
            (Func<string,Shell,Func<Shell>,Task> flow,string marker) test=Environment.GetCommandLineArgs()[1] switch {
                "--acceptance"=>(AcceptanceFlow,"acceptance flow complete (simulated clients)"),
                "--repair"=>(RepairFlow,"repair flow complete"),
                "--timeline"=>(TimelineFlow,"timeline flow complete"),
                "--resume"=>(ResumeFlow,"resume flow complete"),
                _=>(ParallelFlow,"parallel flow complete")
            };
            CheckProjectDesktop(folder,test.flow,test.marker);
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--evidence"])
        {
            foreach(var key in new[]{"USERPROFILE","LOCALAPPDATA","APPDATA","XDG_CONFIG_HOME","CLAUDE_CONFIG_DIR"})
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            CheckProjectDesktop(folder,EvidenceFlow,"evidence flow complete");
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--home"])
        {
            CheckOfflineShell(folder, HomeFlow, "home flow complete");
            return;
        }
        if (Environment.GetCommandLineArgs() is [_, "--allowance"])
        {
            CheckOfflineShell(folder, AllowanceFlow, "allowance flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--wallet"])
        {
            foreach(var key in new[]{"USERPROFILE","APPDATA","LOCALAPPDATA","XDG_CONFIG_HOME"})
                Environment.SetEnvironmentVariable(key,folder);
            CheckProjects(folder,WalletFlow,"wallet flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--accounts"])
        {
            CheckProjectDesktop(folder,AccountFlow,"account flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--matrix" or "--templates"])
        {
            foreach(var key in new[]{"USERPROFILE","HOME","APPDATA","LOCALAPPDATA","XDG_CONFIG_HOME"})
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(folder,".codex"));
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",Path.Combine(folder,".claude"));
            Environment.SetEnvironmentVariable("OPENCODE_CONFIG_DIR",Path.Combine(folder,"opencode"));
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            (Func<string,Shell,Func<Shell>,Task> flow,string marker) test=Environment.GetCommandLineArgs()[1]=="--templates"?(TemplateFlow,"template flow complete"):(MatrixFlow,"matrix flow complete");
            CheckProjectDesktop(folder,test.flow,test.marker);
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--tools"])
        {
            CheckProjectDesktop(folder,ToolFlow,"tool flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--network"])
        {
            CheckProjectDesktop(folder,NetworkFlow,"network flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--privacy"))
        {
            CheckProjectDesktop(folder,PrivacyFlow,"privacy flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--restore"])
        {
            foreach(var name in new[]{"USERPROFILE","APPDATA","LOCALAPPDATA","XDG_CONFIG_HOME","HOME"})Environment.SetEnvironmentVariable(name,folder);
            Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(folder,".codex"));
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",Path.Combine(folder,".claude"));
            Environment.SetEnvironmentVariable("OPENCODE_CONFIG_DIR",Path.Combine(folder,"opencode"));
            CheckProjectDesktop(folder,RestoreFlow,"restore flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--scope"))
        {
            CheckProjectDesktop(folder,ScopeFlow,"scope flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--fast" or "--measure" or "--measure-normal"])
        {
            foreach(var key in new[]{"USERPROFILE","HOME","APPDATA","LOCALAPPDATA","XDG_CONFIG_HOME","CLAUDE_CONFIG_DIR"})
                Environment.SetEnvironmentVariable(key,folder);
            Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(folder,".codex"));
            Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
            CheckProjectDesktop(folder,FastFlow,"fast flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs() is [_,"--project-page"])
        {
            CheckOfflineShell(folder,ProjectPageFlow,"project page flow complete");
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--projects"))
        {
            CheckProjectDesktop(folder,ProjectFlow,"project flow complete");
            return;
        }
        var profileSample=new DeskState(new(){["codex.model"]="gpt-5",["private.account"]="fixture-private@invalid"},
            [new("技能","context7",["codex"]),new("MCP","https://example.invalid/private",["claude"]),new("MCP","sk-private",["codex"])],
            ["codex"],"fixture-revision");
        var shared=JsonSerializer.SerializeToUtf8Bytes(Desk.Share(profileSample));
        var checkedShare=Desk.Parse(shared);
        try {
            Desk.Parse(JsonSerializer.SerializeToUtf8Bytes(checkedShare with {Resources=[checkedShare.Resources[0],checkedShare.Resources[0]]}));
            throw new Exception("duplicate template items should fail");
        } catch(InvalidDataException){Check(true,"duplicate template items rejected");}
        Check(checkedShare.Resources.Length==1 && checkedShare.Preferences.Count==1 && !System.Text.Encoding.UTF8.GetString(shared).Contains("private"),"template filters account, address and key");
        Check(!LocalNetwork.SafeLog(@"route test@example.invalid Bearer fixture-key C:\Users\example\private").Contains("example") && !LocalNetwork.SafeLog("Bearer fixture-key").Contains("fixture-key"),"log hides address, bearer value and user path");
        var vaultPath=Path.Combine(folder,"local.dat");
        Desk.Save(vaultPath,new Scene("PrivateHome",@"C:\PrivateFolder",DateTimeOffset.UtcNow,profileSample));
        Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(vaultPath)).Contains("PrivateHome") && Desk.Load<Scene>(vaultPath).Name=="PrivateHome","protected scene round trip");
        var usageFixture=Path.Combine(folder,"usage.jsonl");
        var sampleTime=new DateTime(2026,1,12,13,0,0,DateTimeKind.Local);
        var sampleCall=JsonSerializer.Serialize(new {t=sampleTime,provider="demo",providerAccount="fixture"});
        File.WriteAllLines(usageFixture,[sampleCall,sampleCall,"{}","{"]);
        Check(Shell.MonthSummary(usageFixture,sampleTime)["demo"]==(2,1),"subscription month totals");
        var toolsFixture=Path.Combine(folder,"tools.json");
        File.WriteAllText(toolsFixture,"""{"mcp":[{"name":"test","command":"missing-mobius-tool-327"}]}""");
        Check(Shell.MissingTools(toolsFixture).SequenceEqual(["test"]),"missing dependency detected");
        foreach(var template in Directory.GetFiles("templates","*.mobius"))Check(Desk.Parse(File.ReadAllBytes(template)).Resources.Length>0,"public template parses");
        var legacy=Directory.CreateDirectory(Path.Combine(folder,"old")).FullName;
        var targetDir=Path.Combine(folder,"new");
        File.WriteAllText(Path.Combine(legacy,"providers.json"),"""{"providers":[{"id":"demo"}],"groups":[{"id":"group"}]}""");
        File.WriteAllText(Path.Combine(legacy,"settings.json"),"""{"port":3425,"lang":"zh"}""");
        File.WriteAllText(Path.Combine(legacy,"logins.json"),"{}");
        WorkspaceImport.Initialize(legacy,targetDir,false,false,true,false);
        Check(!File.Exists(Path.Combine(targetDir,"logins.json")) && !File.ReadAllText(Path.Combine(targetDir,"settings.json")).Contains("3425") && !File.ReadAllText(Path.Combine(targetDir,"providers.json")).Contains("demo") && File.ReadAllText(Path.Combine(targetDir,"providers.json")).Contains("group"),"selective workspace import");
        var series=Enumerable.Range(0,20).Select(i=>new CountRow($"{i:00}:00",(i*131+17)%47,900+i*20)).ToArray();
        var report=new Report {Time=DateTime.Now, Port=3425,
            Items=new() { new("MCP","Local","Codex"), new("技能","文档处理","Claude Code"), new("子代理","代码审查","") },
            Subscriptions=[new("codex","ChatGPT","Plus",true),new("copilot","GitHub Copilot","Pro",true)],
            Quotas=[new("codex","ChatGPT","Plus",[new("5 小时",75,"75%",DateTimeOffset.Now.AddHours(3)),new("每周",46,"46%",DateTimeOffset.Now.AddDays(2))],false),
                new("copilot","GitHub Copilot","Pro",[new("每月",82,"82%",DateTimeOffset.Now.AddDays(8))],false)],
            Stats=new Usage(series.Sum(p=>p.Calls),2,15200,6500,18,series,
                [new("gpt-5",224,14500),new("Claude Sonnet",135,8800),new("Gemini Pro",87,2700)],
                [new("Codex",224,14500),new("Claude Code",135,8800),new("Gemini CLI",87,2700)],
                3800,500,0.6302m,0,180,74200,"hour")};
        using var sample=JsonDocument.Parse("""{"data":[{"provider":"ChatGPT","kind":"subscription","plan":"Plus","windows":[{"name":"5 h","remaining":75}]},{"kind":"balance"}]}""");
        Check(Gateway.ParseQuotas(sample.RootElement).Single().Windows.Single().Value=="75%","subscription quota");
        using var accounts=JsonDocument.Parse("""{"data":[{"provider":"codex","kind":"account","on":true,"plan":"Plus"},{"kind":"key"}]}""");
        Check(Gateway.ParseAccounts(accounts.RootElement).Single().Enabled,"official account filter");
        var application=new App(startDesktop:false) {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        application.InitializeComponent();
        var shell = new Shell(false) { PreviewData=true,ShowInTaskbar=false,ShowActivated=false,Left=-10000,Top=-10000,WindowStartupLocation=WindowStartupLocation.Manual };
        shell.Closing+=(_,_)=>Console.WriteLine("Main test window closing");
        shell.Show();
        var root = (FrameworkElement)shell.Content;
        if(Environment.GetCommandLineArgs().Contains("--tray"))
        {
            var suffix=Guid.NewGuid().ToString("N");
            var channel="Mobius.Check."+suffix;
            using var owner=new DesktopActivation(channel);
            shell.IsolatedDirectory=folder;
            shell.page="场景";
            shell.Hide();
            using(var second=new DesktopActivation(channel))
            {
                Check(owner.First && !second.First,"single window owner");
                second.Request();
            }
            owner.Listen(shell.Dispatcher,shell.Reveal);
            bool completed=false;
            shell.Dispatcher.BeginInvoke(new Action(async ()=> {
                try
                {
                    for(int i=0;i<60 && !shell.IsVisible;i++)await Task.Delay(40);
                    Check(shell.IsVisible && shell.page=="场景","activation preserves current page");
                    var draft=new TextBox {Text="unsaved fixture"};
                    shell.Content=draft;
                    async Task Signal()
                    {
                        var info=new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=false,CreateNoWindow=true};
                        if(Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet",StringComparison.OrdinalIgnoreCase))
                            info.ArgumentList.Add(typeof(Checks).Assembly.Location);
                        info.ArgumentList.Add("--signal");
                        info.ArgumentList.Add(suffix);
                        using var child=System.Diagnostics.Process.Start(info)!;
                        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                        Check(child.ExitCode==0,"secondary process requested activation");
                    }
                    shell.WindowState=WindowState.Minimized;
                    await Task.WhenAll(Enumerable.Range(0,5).Select(_=>Signal()));
                    for(int i=0;i<60 && shell.WindowState==WindowState.Minimized;i++)await Task.Delay(40);
                    Check(shell.IsVisible && shell.WindowState!=WindowState.Minimized && shell.Content==draft && draft.Text=="unsaved fixture","concurrent wake preserves draft");
                    shell.Content=root;
                    var modal=new Window {Owner=shell,Title="fixture",Left=-10000,Top=-10000,ShowInTaskbar=false};
                    var modalDraft=new TextBox {Text="dialog draft"};
                    modal.Content=modalDraft;
                    var restored=new TaskCompletionSource<bool>();
                    modal.ContentRendered+=async (_,_)=> {
                        try
                        {
                            modal.WindowState=WindowState.Minimized;
                            await Signal();
                            for(int i=0;i<60 && modal.WindowState==WindowState.Minimized;i++)await Task.Delay(40);
                            restored.TrySetResult(modal.IsVisible && modal.WindowState!=WindowState.Minimized &&
                                modalDraft.Text=="dialog draft" && draft.Text=="unsaved fixture");
                        }
                        catch(Exception ex){restored.TrySetException(ex);}
                        finally {modal.Close();}
                    };
                    modal.ShowDialog();
                    Check(await restored.Task.WaitAsync(TimeSpan.FromSeconds(5)),"wake restores minimized modal and preserves its draft");
                    using var tray=shell.BuildTrayMenu();
                    foreach(var dark in new[]{false,true})
                    {
                        shell.SetTheme(dark);
                        tray.Show(-6000,-6000);
                        await Task.Delay(100);
                        using var shot=new System.Drawing.Bitmap(tray.Width,tray.Height);
                        tray.DrawToBitmap(shot,new System.Drawing.Rectangle(0,0,shot.Width,shot.Height));
                        shot.Save(dark?".build/tray-night.png":".build/tray-day.png",System.Drawing.Imaging.ImageFormat.Png);
                        tray.Close();
                    }
                    completed=true;
                }
                catch(Exception ex){Console.Error.WriteLine(ex.Message);}
                finally {shell.Close();application.Shutdown(completed?0:1);}
            }));
            application.Run();
            Environment.ExitCode=completed?0:1;
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--workspace"))
        {
            shell.IsolatedDirectory=folder;
            shell.Width=780;
            shell.Height=670;
            shell.data=report;

            shell.Dispatcher.BeginInvoke(new Action(async ()=> {
                try
                {
                    await shell.StartWorkspace();
                    await shell.NavigateManager("agents");
                    var browser=shell.ManagerBrowser!;
                    Check(await browser.ExecuteScriptAsync("view==='agents'")=="true","narrow agent");
                    await shell.NavigateManager("settings");
                    for(int i=0;i<60;i++)
                    {
                        var clicked=await browser.ExecuteScriptAsync("(()=>{const b=document.querySelector('#themeSegs [data-seg=dark]');if(!b)return false;b.click();return true})()");
                        if(clicked=="true")break;
                        await Task.Delay(80);
                    }
                    for(int i=0;i<60 && ((SolidColorBrush)application.Resources["Paper"]).Color.R>=40;i++)await Task.Delay(80);
                    Check(await browser.ExecuteScriptAsync("document.documentElement.dataset.theme==='dark'")=="true","dark preference selected");
                    Check(((SolidColorBrush)application.Resources["Paper"]).Color.R<40,"web to desktop night theme");
                    var state=await Task.Run(Desk.Read);
                    Check(state.Revision.Length==64,"revision captured");
                    var stale=await Task.Run(()=>Desk.Ask<string>(new {Action="apply",State=state with {Revision="obsolete"}}));
                    Check(stale=="conflict","stale revision rejected");
                    Check((await Task.Run(Desk.Trace)).Rows!=null,"live gateway summary");
                    foreach(var key in new[]{"settings","library","plugins","groups","gateway","agents"})
                    {
                        var watch=System.Diagnostics.Stopwatch.StartNew();
                        await shell.NavigateManager(key);
                        Check(await browser.ExecuteScriptAsync("view")==JsonSerializer.Serialize(key),$"narrow {key} {watch.ElapsedMilliseconds}ms");
                    }
                }
                catch(Exception error){Console.Error.WriteLine(error.GetType().Name+" "+error.Message);Environment.ExitCode=1;}
                finally {shell.Close();application.Shutdown(Environment.ExitCode);}
            }));
            Environment.ExitCode=application.Run();
            Console.WriteLine("Workspace closed");
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--updates"))
        {
            Check(Updates.Repository("https://github.com/demo/app/")=="demo/app","repository URL");
            Check(Updates.Repository("https://other.invalid/demo/app")==null && Updates.Repository("demo/..")==null,"invalid source");
            var sampleRelease=Updates.Parse("""{"tag_name":"v2.10.0","draft":false,"prerelease":false}""");
            Check(sampleRelease.Version>new Version(2,9,9),"numeric version ordering");
            foreach(var bad in new[]{"v2.3.0-beta","v2.3.0/details","latest"})
            {
                try {Updates.Parse(JsonSerializer.Serialize(new{tag_name=bad,draft=false,prerelease=false}));throw new Exception("invalid tag accepted");}
                catch(InvalidDataException) { }
            }
            shell.IsolatedDirectory=folder;
            shell.Width=780;
            shell.data=report;
            shell.page="关于";
            shell.Render();
            shell.UpdateLayout();
            var defaultRepo=File.ReadAllText("src/UpdateSource.txt").Trim();
            Check(Updates.Source(Path.Combine(folder,"Mobius","update-source.txt"))==defaultRepo,"embedded release source for fresh installs");
            Snapshot(root,"update-default");
            Button Action(string text)=>Find<Button>(root).First(b=>b.Content as string==text);
            void Click(string text)=>Action(text).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var field=Find<TextBox>(root).First(t=>t.Tag?.ToString()?.Contains("GitHub")==true);
            if(!field.IsVisible)Click("更新源");
            field.Text="demo/app";
            Click("保存");
            Check(Updates.Source(Path.Combine(folder,"Mobius","update-source.txt"))=="demo/app","save local source");
            shell.CheckRelease=(_,_)=>Task.FromResult((new Version(99,0,0),"v99.0.0"));
            Click("检查更新");
            shell.UpdateLayout();
            Check(Action("查看新版").IsVisible,"new version link");
            Check(Action("下载并更新").IsVisible,"in-app download control");
            Check(Action("开源许可").IsVisible && File.Exists(Path.Combine(AppContext.BaseDirectory,"licenses","Go-Notices.txt")),"license browser and notices");
            Find<CheckBox>(root).Single(box=>System.Windows.Automation.AutomationProperties.GetName(box)=="自动检查更新").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            int background=0;
            shell.CheckRelease=(_,_)=>{background++;return Task.FromResult((new Version(99,0,0),"v99.0.0"));};
            shell.CheckForUpdates(true).GetAwaiter().GetResult();
            Check(background==1,"background check uses configured source");
            try {Updates.VerifyManifest([1],[2],new Version(99,0,0));throw new Exception("invalid signature accepted");}
            catch(InvalidDataException){Check(true,"reject invalid signature");}
            Snapshot(root,"update-preview");
            shell.CheckRelease=(_,_)=>Task.FromResult((Updates.Current,"v"+Updates.Current));
            Click("检查更新");
            Check(!Action("查看新版").IsVisible,"clear stale link");
            shell.CheckRelease=(_,_)=>Task.FromException<(Version,string)>(new System.Net.Http.HttpRequestException());
            Click("检查更新");
            Check(Action("检查更新").IsEnabled && Find<TextBlock>(root).Any(t=>t.Text.Contains("连接 GitHub 失败")),"retry after network error");
            shell.Close();
            application.Shutdown();
            return;
        }
        if(Environment.GetCommandLineArgs().Contains("--perf"))
        {
            shell.Width=1220;
            shell.Height=830;
            shell.page="代理";
            var names=Enumerable.Range(1,80).Select(i=>$"香港 | 家庭宽带 {i:00}").ToArray();
            var groups=new[]{"示例代理组","自动选择","故障转移"}.Select(n=>new Mobius.Selector(n,names[0],names)).ToArray();
            report.Network=new NetworkInfo("test","rule",17897,"test",groups) {
                Nodes=names.ToDictionary(n=>n,n=>new NodeInfo("Hysteria2",true,false,176))};
            shell.data=report;
            shell.Render();
            shell.UpdateLayout();
            var filter=Find<TextBox>(root).First(t=>t.Tag?.ToString()?.Contains("查找节点")==true);
            var times=new List<double>();
            foreach(var text in new[]{"香","香港","香港 |","香港","香"})
            {
                var watch=System.Diagnostics.Stopwatch.StartNew();
                filter.Text=text;
                shell.UpdateLayout();
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            Console.WriteLine($"Search median {times.Order().ElementAt(2):F1}ms, buttons {Find<Button>(root).Count()}");
            Snapshot(root,"perf-nodes");
            Check(times.Order().ElementAt(2)<32,"typing should not block the UI for two frames");
            var list=Find<ListBox>(root).Single();
            Check(Find<Button>(list).Count(b=>b.ToolTip?.ToString()?.StartsWith("单独测速")!=true)<60,"only visible node rows are realized");
            var single=Find<Button>(list).First(b=>b.ToolTip as string=="单独测速 · "+names[1]);
            shell.MeasureDelay=(node,_)=>Task.FromResult(node==names[1]?52:0);
            single.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(report.Network.Nodes[names[1]].Delay==52 && groups[0].Current==names[0],"measure unselected node without switching");
            list.ScrollIntoView(list.Items[list.Items.Count-1]);
            shell.UpdateLayout();
            Check(Find<TextBlock>(list).Any(t=>t.Text==names[^1]),"last node accessible after recycling");
            times.Clear();
            foreach(var text in new[]{"0","01","0","02","0"})
            {
                var watch=System.Diagnostics.Stopwatch.StartNew();
                filter.Text=text;
                shell.UpdateLayout();
                times.Add(watch.Elapsed.TotalMilliseconds);
                var match=names.First(n=>n.Contains(text));
                Check(Find<TextBlock>(list).Any(t=>t.Text==match),"refresh filtered nodes "+text);
            }
            Console.WriteLine($"Changed results median {times.Order().ElementAt(2):F1}ms");
            shell.page="Clash";
            shell.Render();
            shell.UpdateLayout();
            var picker=Find<ComboBox>(root).Last();
            picker.IsDropDownOpen=true;
            shell.UpdateLayout();
            Check(picker.SelectedValue as string==names[0] && picker.Items.Count==80,"node selection and list");
            picker.IsDropDownOpen=false;
            var measure=Find<Button>(root).First(b=>b.ToolTip?.ToString()?.StartsWith("测试当前节点延迟")==true);
            shell.MeasureDelay=(name,token)=>Task.FromResult(name==names[0]?83:999);
            measure.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            shell.UpdateLayout();
            Check(report.Network.Nodes[names[0]].Delay==83 && Find<TextBlock>(root).Any(t=>t.Text=="83 ms"),"current node delay in place");
            Snapshot(root,"direct-delay");
            shell.page="本机资源";
            shell.localRows=Enumerable.Range(1,2000).Select(i=>new LocalResource(i%3==0?"子代理":i%3==1?"技能":"MCP",$"demo-{i:0000}",i%2==0?"codex":"claude",i%5==0,i%9==0 && i%5!=0)).ToArray();
            shell.Width=780;
            shell.Render();
            shell.UpdateLayout();
            var inventory=Find<ListBox>(root).Single();
            Check(inventory.Items.Count==2000 && Find<ListBoxItem>(inventory).Count()<80,"virtualized local inventory");
            Snapshot(root,"local-resources");
            var input=Find<TextBox>(root).Single(t=>t.Tag?.ToString()=="搜索资源名称或来源");
            var filterTimer=System.Diagnostics.Stopwatch.StartNew();
            input.Text="demo-1999";
            shell.UpdateLayout();
            Check(inventory.Items.Count==1,"local inventory filter");
            Console.WriteLine($"Filter 2000 resources {filterTimer.Elapsed.TotalMilliseconds:F1}ms");
            shell.Close();
            application.Shutdown();
            return;
        }
        foreach(var width in new[]{1220,780})
        {
            shell.Width=width;
            shell.Height=830;
            shell.UpdateLayout();
            foreach(var snapshot in new[]{new Report {Time=DateTime.Now},report})
            foreach(var title in new[]{"总览","网关","Clash","代理","线路订阅","连接","规则","线路日志","延迟测试","网络设置","配置","账号","资源库","用量","诊断","关于"})
            {
                shell.data=snapshot;
                shell.page=title;
                shell.Render();
                shell.UpdateLayout();
                if(report!=snapshot)continue;
                var bitmap=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create($".build/{title}-{width}.png");
                encoder.Save(file);
            }
            Console.WriteLine($"PASS 16 pages offline and fixture at {width}");
        }
        var previewWindow=new Window();
        var panel=new Border {Width=440, Height=520, Background=(Brush)application.Resources["SkyBackground"],
            Child=shell.CreatePanel(previewWindow,report)};
        panel.Measure(new Size(440,520));
        panel.Arrange(new Rect(0,0,440,520));
        panel.UpdateLayout();
        var preview=new RenderTargetBitmap(440,520,96,96,PixelFormats.Pbgra32);
        preview.Render(panel);
        var output=new PngBitmapEncoder();
        output.Frames.Add(BitmapFrame.Create(preview));
        using(var file=File.Create(".build/quick.png"))output.Save(file);
        previewWindow.Close();
        if(Environment.GetCommandLineArgs().Contains("--embedded"))
        {
            bool completed=false;
            shell.Dispatcher.BeginInvoke(new Action(async ()=>
            {
                try { await Embedded(shell,folder); completed=true; }
                catch(Exception ex)
                {
                    Console.Error.WriteLine(ex.GetType().Name+" "+ex.Message+" "+ex.StackTrace);
                    Environment.ExitCode=1;
                }
                finally { shell.Close(); application.Shutdown(Environment.ExitCode); }
            }));
            Environment.ExitCode=application.Run();
            if(!completed)Environment.ExitCode=1;
            if(Environment.ExitCode==0)Console.WriteLine("PASS shutdown");
            return;
        }
        Console.WriteLine("Closing shell");
        shell.Close();
        application.Shutdown();
        Console.WriteLine("PASS shutdown");
    }

    static void InstallCodexFixture(string bin,string report)
    {
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",report);
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll","MobiusChecks.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name.EndsWith(".exe")?"codex.exe":name));
    }

    static void TestResources(string folder)
    {
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        InstallCodexFixture(bin,Path.Combine(folder,"launches"));
        foreach(string name in new[]{"USERPROFILE","HOME","APPDATA","LOCALAPPDATA","XDG_CONFIG_HOME"})
            Environment.SetEnvironmentVariable(name,folder);
        Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(folder,".codex"));
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",Path.Combine(folder,".claude"));
        Environment.SetEnvironmentVariable("OPENCODE_CONFIG_DIR",Path.Combine(folder,"opencode"));
        var source=Directory.CreateDirectory(Path.Combine(folder,".agents","skills","lab-skill")).FullName;
        File.WriteAllText(Path.Combine(source,"SKILL.md"),"---\nname: lab-skill\ndescription: Preview\n---\nDemo");
        File.WriteAllText(Path.Combine(source,"guide.md"),"Lab guide");
        File.WriteAllText(Path.Combine(source,".env"),"OMIT_FIXTURE");
        var codex=Directory.CreateDirectory(Path.Combine(folder,".codex")).FullName;
        var agents=Directory.CreateDirectory(Path.Combine(codex,"agents")).FullName;
        File.WriteAllText(Path.Combine(agents,"lab-agent.toml"),"name='lab-agent'\ndescription='Preview'\ndeveloper_instructions='Demo'");
        var config=Path.Combine(codex,"config.toml");
        const string definition="[mcp_servers.lab-mcp]\ncommand='fixture'\n[mcp_servers.lab-mcp.env]\nLAB_VAR='OMIT_FIXTURE'";
        File.WriteAllText(config,definition);
        var rows=ResourceTransfer.Run("scan").Rows!;
        string[] wanted=["技能:lab-skill","MCP:lab-mcp","子代理:lab-agent"];
        foreach(var key in wanted)Check(rows.Any(r=>r.Key==key && !r.Saved),"found "+key);
        string zip=Path.Combine(folder,"测试资源包.zip");
        Check(ResourceTransfer.Run("export",wanted,zip).Done==3,"export local items");
        using(var pack=System.IO.Compression.ZipFile.OpenRead(zip))
        {
            using var reader=new StreamReader(pack.GetEntry("mobius.json")!.Open());
            Check(!reader.ReadToEnd().Contains("OMIT_FIXTURE") && pack.GetEntry("skills/lab-skill/.env")==null,"exclude environment values and .env");
        }
        Check(ResourceTransfer.Run("import",[wanted[0]]).Done==1,"copy local skill");
        var result=ResourceTransfer.Run("restore",file:zip);
        Check(result.Done==2 && result.Skipped==1,"merge pack and skip duplicate");
        Check(ResourceTransfer.Run("restore",file:zip).Skipped==3,"repeat import");
        Check(File.Exists(Path.Combine(source,"SKILL.md")) && File.ReadAllText(config)==definition,"original client files preserved");
        Check(File.ReadAllText(Path.Combine(folder,".config","mobius","library","skills","lab-skill","guide.md"))=="Lab guide","skill attachments");
        var after=ResourceTransfer.Run("scan").Rows!;
        Check(wanted.All(k=>after.Any(r=>r.Key==k && r.Saved)),"library re-read");
        var before=Desk.Read();
        Check(before.Clients.Contains("codex"),"detected local Codex fixture");
        const string redirected="model_provider='mobius'\nmodel='gpt-4'\n[model_providers.mobius]\nbase_url='https://other.invalid/v1'\n";
        File.WriteAllText(config,redirected+definition);
        var peer=Desk.Read();
        var changedModel=Desk.Ask<string>(new {Action="apply",State=peer with {Fields=new(){["codex.model"]="gpt-5"}}});
        Check(changedModel is "owner" or "conflict" && File.ReadAllText(config)==redirected+definition,
            "legacy apply cannot write models outside the project confirmation");
        var assignment=peer.Items.Select(item=>item.Name=="lab-skill"?item with {Agents=["codex"]}:item).ToArray();
        Check(Desk.Ask<string>(new {Action="apply",State=peer with {Fields=new(),Items=assignment}})=="owner" &&
            !Desk.Read().Items.Single(i=>i.Name=="lab-skill").Agents.Contains("codex"),"redirected gateway blocks old assignment writes");
        File.WriteAllText(config,definition);
        before=Desk.Read();
        var fixtures=before.Items.Select(x=>x.Name=="lab-agent" ? x with {Agents=["codex"]}:x).ToArray();
        var apply=Desk.Ask<string>(new {Action="apply",State=before with {Items=fixtures,Fields=new()}});
        var existingFile=Path.Combine(agents,"lab-agent.toml");
        Check(apply=="failed" && File.ReadAllText(existingFile).Contains("developer_instructions='Demo'"),"existing user subagent protected");
        File.Move(existingFile,Path.Combine(folder,"fixture-original.toml"));
        before=Desk.Read();
        fixtures=before.Items.Select(x=>x.Name=="lab-agent" ? x with {Agents=["codex"]}:x).ToArray();
        apply=Desk.Ask<string>(new {Action="apply",State=before with {Items=fixtures,Fields=new()}});
        Check(apply=="ok" && File.Exists(existingFile),"assign to Codex fixture "+apply);
        var assigned=Desk.Read();
        Check(assigned.Items.Any(x=>x.Name=="lab-agent" && x.Agents.Contains("codex")),"re-read assignment");
        var restore=Desk.Ask<string>(new {Action="apply",State=assigned with {Items=before.Items,Fields=new()}});
        Check(restore=="ok" && !Desk.Read().Items.Single(x=>x.Name=="lab-agent").Agents.Contains("codex"),"restore original assignment");
        var large=Directory.CreateDirectory(Path.Combine(folder,".agents","skills","lab-large")).FullName;
        File.WriteAllText(Path.Combine(large,"SKILL.md"),"Demo");
        using(var file=File.Create(Path.Combine(large,"large.bin")))file.SetLength(8*1024*1024+1);
        Check(ResourceTransfer.Run("import",["技能:lab-large"]).Skipped==1,"oversize resource skipped");
        var saved=File.ReadAllBytes(zip);
        try {ResourceTransfer.Run("export",["技能:lab-large"],zip);throw new Exception("oversized export accepted");}
        catch(InvalidDataException) {Check(saved.SequenceEqual(File.ReadAllBytes(zip)),"failed export preserves previous archive");}
    }

    static async Task Embedded(Shell shell,string folder)
    {
        LocalNetwork.Folder=Path.Combine(folder,"network");
        Directory.CreateDirectory(LocalNetwork.Folder);
        using(LocalNetwork.VerifiedCore()) Check(LocalNetwork.HasCore,"bundled core hash");
        string input=Path.Combine(folder,"test.yaml");
        File.WriteAllText(input,"mode: rule\nproxy-groups:\n  - name: Lab\n    type: select\n    proxies: [DIRECT, REJECT]\nrules: [\"MATCH,DIRECT\"]\n");
        shell.IsolatedDirectory=folder;
        using var occupied=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,17897);
        try {occupied.Start();}catch(System.Net.Sockets.SocketException) { }
        await Task.Run(()=>SubscriptionFile.Import(input));
        Check(LocalNetwork.Port!=17897,"occupied default port avoided");
        var demo=new SubscriptionFile(Guid.NewGuid(),"示例订阅",DateTimeOffset.Now,"https://example.invalid/demo",145L<<30,500L<<30,DateTimeOffset.Now.AddDays(20).ToUnixTimeSeconds(),File.ReadAllText(input));
        demo.Save();
        Check(SubscriptionFile.List().Count==2 && SubscriptionFile.Active!=Guid.Empty,"saved profile and active reference");
        Check(SubscriptionFile.Load(demo.Id).Name==demo.Name,"encrypted subscription round trip");
        var original=new ProxyLease.Settings(9,"example.invalid:3128","localhost");
        var settings=original;
        var lease=new ProxyLease(folder,()=>settings,value=>settings=value);
        lease.Enable(17897,settings);
        Check(lease.Active && settings.Flags==3,"isolated proxy ownership");
        lease.Restore();
        Check(settings==original && !lease.Active,"proxy restoration");
        lease.Enable(17897,settings);
        settings=new(1,"","");
        Check(!lease.Active,"external proxy takeover reflected");
        lease.Restore();
        Check(settings.Flags==1,"external change preserved");
        Check(SubscriptionFile.ParseUsage("upload=100; download=200; total=500; expire=1799999999").Used==300,"subscription usage");
        using(var net=Clash.ConnectPipe(LocalNetwork.Pipe))
        {
            var info=await net.Read();
            Check((await net.Rules()).Length>0,"read runtime rules");
            Check((await net.Connections()).Up>=0,"read connection snapshot");
            var sampleNodes=Enumerable.Range(1,15).Select(i=>$"示例线路 {i:00}").ToArray();
            var preview=info with {Groups=[new("自动选择",sampleNodes[0],sampleNodes)],Nodes=new()};
            for(int i=0;i<sampleNodes.Length;i++)preview.Nodes[sampleNodes[i]]=new(i%2==0?"VLESS":"Hysteria2",true,i%2==0,35+i*17);
            shell.data.Network=preview;
            shell.Width=1220;
            foreach(var title in new[]{"Clash","代理","线路订阅","连接","规则","线路日志","延迟测试","网络设置"})
            {
                shell.page=title;
                shell.Render();
                shell.UpdateLayout();
                if(title=="Clash")
                {
                    var plot=Find<TrafficPlot>(shell).First();
                    var now=DateTime.UtcNow;
                    for(int i=0;i<=60;i++)plot.Sample(now.AddSeconds(i-60),i*1511%14000,i*9981%100000);
                }
                Snapshot((FrameworkElement)shell.Content,"sample-"+title);
            }
            shell.data.Network=info;
            shell.page="Clash";
            shell.Render();
            shell.UpdateLayout();
            var pending=new TaskCompletionSource<int>();
            CancellationToken request=default;
            shell.MeasureDelay=(_,token)=>{request=token;return pending.Task;};
            var measure=Find<Button>(shell).First(b=>b.ToolTip?.ToString()?.StartsWith("测试当前节点延迟")==true);
            measure.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(!measure.IsEnabled,"busy delay control");
            var groupPicker=Find<ComboBox>(shell).First();
            Check(groupPicker.Items.Count>=2,"multiple proxy groups available");
            groupPicker.SelectedIndex=groupPicker.SelectedIndex==0?1:0;
            shell.UpdateLayout();
            await Task.Delay(60);
            pending.SetResult(9876);
            await Task.Delay(60);
            Check(request.IsCancellationRequested && !Find<TextBlock>(shell).Any(t=>t.Text=="9876 ms"),"discard stale delay after group change");
            Check(info.Port==LocalNetwork.Port && info.Groups.Any(g=>g.Name=="Lab"),"bundled mihomo controller");
            await net.Change("Lab","REJECT");
            Check((await net.Read()).Groups.Any(g=>g.Name=="Lab" && g.Current=="REJECT"),"bundled selector change");
            await net.SetMode("direct");
            await net.SetMode("rule");
            Check(LocalNetwork.Events().Any(e=>e.Detail.Contains("内核")),"core log stream");
            await CheckPanel(shell,net);
        }
        LocalNetwork.Stop();
        Check(!LocalNetwork.Running,"bundled mihomo stop");
        shell.IsolatedDirectory=folder;
        foreach(var width in new[]{1220,780})
        foreach(var section in Shell.Sections)
        {
            shell.Width=width;
            shell.UpdateLayout();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            await shell.NavigateManager(section.Key);
            if(section.Key=="agents")Console.WriteLine($"Agent transition {width} {clock.ElapsedMilliseconds}ms");
            var active="";
            string expected=section.Key=="subscriptions"?"providers":section.Key;
            for(int i=0;i<30;i++)
            {
                active=await shell.ManagerBrowser!.ExecuteScriptAsync("typeof view==='string' && document.querySelector('#view-'+view)?.getClientRects().length ? view : ''");
                if(active==JsonSerializer.Serialize(expected))break;
                await Task.Delay(100);
            }
            Console.WriteLine($"{section.Key} => {active}");
            Check(active==JsonSerializer.Serialize(expected),"embedded "+section.Key);
            Check(shell.page==section.Title,"navigation sync "+section.Key);
            var audit=await shell.ManagerBrowser!.ExecuteScriptAsync(@"(()=>{
                const panel=document.querySelector('#view-'+view);
                return document.querySelector('header.top').offsetHeight===0 &&
                    panel.scrollWidth<=panel.clientWidth+2 && !document.body.innerText.includes('Cannot read properties');
            })()");
            Check(audit=="true",$"single toolbar and fitted view {section.Key} at {width}");
            if(section.Key=="plugins")
            {
                await shell.ManagerBrowser.ExecuteScriptAsync("""
                    (() => {
                        const sample = document.createElement('div');
                        sample.hidden = true;
                        sample.id = 'community-sample';
                        sample.innerHTML =
                            '<div class="pm-card"><span title="由 magpie 社区编写">magpie 社区</span></div>' +
                            '<div class="mk-card"><b>Magpie Image</b><span>magpie-image</span></div>' +
                            '<div class="mk-sheet" aria-label="magpie-setup">magpie-community/plugins</div>' +
                            '<div class="pm-detail">Use magpie models</div>' +
                            '<a href="https://github.com/magpie-community/plugins">magpie</a>' +
                            '<span>来自 github.com/magpie-community/plugins</span>' +
                            '<span>Open magpie settings</span>';
                        document.body.append(sample);
                    })()
                    """);
                var attribution=await shell.ManagerBrowser.ExecuteScriptAsync("""
                    (() => {
                        const sample = document.querySelector('#community-sample');
                        const nodes = sample.children;
                        sample.remove();
                        return nodes[0].textContent === 'magpie 社区' && nodes[0].firstChild.title === '由 magpie 社区编写' &&
                            nodes[1].firstChild.textContent === 'Magpie Image' && nodes[1].lastChild.textContent === 'magpie-image' &&
                            nodes[2].getAttribute('aria-label') === 'magpie-setup' && nodes[2].textContent === 'magpie-community/plugins' &&
                            nodes[3].textContent === 'Use magpie models' && nodes[4].textContent === 'magpie' &&
                            nodes[4].href === 'https://github.com/magpie-community/plugins' &&
                            nodes[5].textContent === '来自 github.com/magpie-community/plugins' && nodes[6].textContent === 'Open Mobius settings';
                    })()
                    """);
                Check(attribution=="true","Magpie plugin, MCP, skill and link attribution with local Mobius branding");
            }
            if(section.Key=="subscriptions")
            {
                Check(await shell.ManagerBrowser.ExecuteScriptAsync("!document.body.innerText.includes('Cannot read properties')")=="true","cold subscription load");
                // The providers panel becomes visible before its cold add sheet is populated.
                var check="";
                for(int i=0;i<30;i++)
                {
                    check=await shell.ManagerBrowser.ExecuteScriptAsync(@"
                        !!document.querySelector('#addSheet [data-subscriptions]')?.offsetWidth &&
                        ![...document.querySelectorAll('#addSheet .grid:not([data-subscriptions])')].some(grid=>grid.offsetWidth)");
                    if(check=="true")break;
                    await Task.Delay(100);
                }
                Check(check=="true","subscription choices only");
                await shell.ManagerBrowser.ExecuteScriptAsync(@"window.logoProbe=new Image();logoProbe.src=new DOMParser().parseFromString(BIRD,'image/svg+xml').querySelector('image').getAttribute('href')");
                await Task.Delay(150);
                Check(await shell.ManagerBrowser.ExecuteScriptAsync("logoProbe.naturalWidth>0")=="true","loading icon decodes");
            }
            if(section.Key=="agents")
            {
                var branded=await shell.ManagerBrowser.ExecuteScriptAsync(@"!!document.querySelector('#bird[data-mobius]') && !!document.querySelector('#mobius-first-paint') && document.documentElement.hasAttribute('data-mobius-ready')");
                Check(branded=="true","first paint and SVG branding");
            }
            if(section.Key=="settings")
            {
                var switches=await shell.ManagerBrowser.ExecuteScriptAsync(@"(()=>{
                    const boxes = [...document.querySelectorAll('.segs[data-kind=""off|on""]')];
                    return boxes.length>0 && boxes.every(b=>b.getAttribute('role')==='switch' &&
                        b.getAttribute('aria-checked')===String(b.querySelector('.on')?.dataset.seg==='on'));
                })()");
                Check(switches=="true","binary settings use switches with correct state");
                var interaction=await shell.ManagerBrowser.ExecuteScriptAsync(@"(async()=>{
                    let value;
                    const box=segs([['off','Off'],['on','On']], 'off', state=>value=state);
                    document.body.append(box);
                    try {
                        await Promise.resolve();
                        box.click();
                        await Promise.resolve();
                        if(value!=='on' || box.getAttribute('aria-checked')!=='true')return false;
                        box.dispatchEvent(new KeyboardEvent('keydown',{key:' '}));
                        await Promise.resolve();
                        return value==='off' && box.getAttribute('aria-checked')==='false';
                    } finally { box.remove(); }
                })().then(result=>window.switchResult=result)");
                Check(await shell.ManagerBrowser.ExecuteScriptAsync("window.switchResult")=="true","click and keyboard operate original settings handlers");
            }
            if(Environment.GetCommandLineArgs().Contains("--screenshots"))
            {
                using var screen=File.Create($".build/{section.Key}-{width}.png");
                await shell.ManagerBrowser.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,screen);
            }
        }
        shell.Width=1220;
        await Task.WhenAll(shell.NavigateManager("agents"),shell.NavigateManager("settings"),shell.NavigateManager("library"));
        Check(shell.page=="资源编辑" && await shell.ManagerBrowser!.ExecuteScriptAsync("view==='library'")=="true","latest navigation wins");
        await shell.NavigateManager("providers");
        await Task.Delay(600);
        var result=await shell.ManagerBrowser!.ExecuteScriptAsync(@"(()=>{
            if(!adding)document.getElementById('addProvider').click();
            const ok=window.mobiusPreset({Name:'Test Lab',Endpoint:'https://demo.invalid/v1',Model:'sample-model',Protocol:'responses'});
            return ok && draft.name==='Test Lab' && draft.responses==='https://demo.invalid/v1' && draft.extra.includes('sample-model') &&
                document.querySelector('#modal .base-url')?.value===draft.responses;
        })()");
        Check(result=="true","provider preset populates editable form");
        var captured=await Task.Run(Desk.Read);
        Check(captured.Revision.Length==64,"snapshot revision");
        var conflict=await Task.Run(()=>Desk.Ask<string>(new {Action="apply",State=captured with {Revision="obsolete"}}));
        Check(conflict=="conflict","stale snapshot rejected");
        Check((await Task.Run(Desk.Trace)).Rows!=null,"gateway live summary");
        shell.SetTheme(true);
        Check(((SolidColorBrush)applicationBrush("Paper")).Color.R<40,"native night theme");
        shell.SetTheme(false);
        static Brush applicationBrush(string key)=>(Brush)Application.Current.Resources[key];

    }

    static async Task CheckPanel(Shell shell,Clash net)
    {
        var original=shell.page;
        var popup=new Window {ShowInTaskbar=false,ShowActivated=false,Width=440,Height=520,WindowStyle=WindowStyle.None,
            Left=-10000,Top=-10000,Background=(Brush)Application.Current.Resources["SkyBackground"]};
        popup.Content=new Border {Background=popup.Background,Child=shell.CreatePanel(popup,shell.data)};
        popup.Show();
        var root=(FrameworkElement)popup.Content;
        void Click(string name)
        {
            root.UpdateLayout();
            var button=Find<Button>(root).First(b=>b.Content as string==name);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        try
        {
            Click("用量");
            Click("近 7 天");
            Snapshot(root,"quick-usage");
            Click("Clash");
            Snapshot(root,"quick-clash");
            Check(Find<CheckBox>(root).Count()==2,"separate local and Windows proxy switches");
            Click("直连模式");
            for(int i=0;i<80 && (await net.Read()).Mode!="direct";i++)await Task.Delay(80);
            Check((await net.Read()).Mode=="direct" && shell.page==original && popup.IsVisible,"panel mode change in place");
            await Task.Delay(600);
            foreach(var (title,key) in new[]{("Agent","agents"),("路由","routing")})
            {
                Click(title);
                for(int i=0;i<160 && shell.PanelBrowser?.IsVisible!=true;i++)await Task.Delay(100);
                Check(shell.PanelBrowser?.IsVisible==true,"panel visible "+key);
                await Task.Delay(600);
                var tab=await shell.PanelBrowser!.ExecuteScriptAsync("panelTab");
                Check(tab==JsonSerializer.Serialize(key) && shell.page==original,"panel tab "+key);
                using var image=File.Create($".build/quick-{key}.png");
                await shell.PanelBrowser.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,image);
            }
            Click("额度");
            Check(shell.PanelBrowser?.IsVisible==false,"panel returns to native quota");
        }
        finally {popup.Close();}
    }
}
