using Mobius;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static int ToolFixture(string[] args)
    {
        var bin=AppContext.BaseDirectory;
        if(args is ["-c",var command,"-c",var toolArgs] && command.StartsWith("mcp_servers.context7.command=") &&
            toolArgs.StartsWith("mcp_servers.context7.args=") && toolArgs.Contains("index.js"))
        {
            File.AppendAllLines(Path.Combine(bin,"events"),["continue-"+ProjectReport(Directory.GetCurrentDirectory())]);
            return 0;
        }
        if(args is ["app-server"])
        {
            var trace=Path.Combine(bin,"events");
            var config=File.ReadAllText(Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME")!,"config.toml"));
            if(!config.Contains("[mcp_servers.context7]") || !config.Contains("index.js"))return 2;
            File.AppendAllLines(trace,["app-server"]);
            int count=0;
            while(Console.ReadLine() is {} line)
            {
                using var json=JsonDocument.Parse(line);
                var request=json.RootElement;
                var method=request.GetProperty("method").GetString()!;
                if(method=="initialized")continue;
                File.AppendAllLines(trace,[method]);
                int id=request.GetProperty("id").GetInt32();
                var body=request.GetProperty("params");
                if(method=="initialize" && File.Exists(Path.Combine(bin,"unsupported")))
                {
                    Console.WriteLine(JsonSerializer.Serialize(new{id,error=new{code=-32601,message="sk-fake-secret"}}));
                    continue;
                }
                object result=method switch {
                    "initialize"=>new{userAgent="codex-cli/0.0.1 (fixture)"},
                    "thread/start" when body.GetProperty("ephemeral").GetBoolean()=>new{thread=new{id="fixture-thread"}},
                    "mcpServerStatus/list" when body.GetProperty("threadId").GetString()=="fixture-thread" && body.GetProperty("serverName").GetString()=="context7"=>
                        new{data=new[]{new{name="context7",serverCapabilities=new{},tools=++count==1?new Dictionary<string,object>():
                            new Dictionary<string,object>{{"mcp__context7__resolve-library-id",new{name="resolve-library-id"}}}}}},
                    "mcpServer/tool/call" when body.GetProperty("threadId").GetString()=="fixture-thread" &&
                        body.GetProperty("server").GetString()=="context7" && body.GetProperty("tool").GetString()=="resolve-library-id" &&
                        body.GetProperty("arguments").GetProperty("libraryName").GetString()=="React" &&
                        body.GetProperty("arguments").GetProperty("query").GetString()=="React useState"=>
                        new{isError=++count==3,content=new[]{new{type="text",text=count==3?"Denied sk-fake-secret":"Library ID: /websites/react_dev"}}},
                    _=>throw new InvalidDataException()
                };
                var response=JsonSerializer.Serialize(new{id,result});
                if(method=="thread/start")
                {
                    Console.Write(response+"\n{\"method\":\"thread/started\",");
                    Thread.Sleep(50);
                    Console.WriteLine("\"params\":{}}");
                }
                else Console.WriteLine(response);
            }
            return 0;
        }
        if(args.Length<2 || !args[0].EndsWith("npm-cli.js") || args[1]!="install" || !args.Contains("--ignore-scripts") ||
            !args.Contains("--registry=https://registry.npmjs.org/") || !args.Contains("@upstash/context7-mcp@4.9.5"))return 1;
        if(File.Exists(Path.Combine(bin,"broken")))return 5;
        if(File.Exists(Path.Combine(bin,"slow")))
        {
            File.WriteAllText(Path.Combine(bin,"started"),"");
            Thread.Sleep(12000);
        }
        File.AppendAllLines(Path.Combine(bin,"events"),["install"]);
        var target=Directory.CreateDirectory("node_modules/@upstash/context7-mcp/dist").FullName;
        File.WriteAllText(Path.Combine(target,"index.js"),"fixture");
        if(File.Exists(Path.Combine(bin,"large-package")))
        {
            using var bundle=File.Create("bundle.bin");
            bundle.SetLength(64*1024*1024);
        }
        File.WriteAllText(Path.Combine(target,"..","package.json"),"""{"name":"@upstash/context7-mcp","version":"4.9.5","bin":{"context7-mcp":"dist/index.js"}}""");
        return 0;
    }

    static async Task ToolFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string label)=>Find<Button>(home).FirstOrDefault(b=>b.Content as string==label && b.IsVisible && b.IsEnabled);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<250;i++)
            {
                home.UpdateLayout();
                if(done())return;
                await Task.Delay(20);
            }
            throw new Exception(reason);
        }
        static void Fire(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Click(string label)
        {
            await Wait(()=>Action(label)!=null,"missing action: "+label);
            Fire(Action(label)!);
            home.UpdateLayout();
        }
        var root=Directory.CreateDirectory(Path.Combine(folder,"项目 & 模拟")).FullName;
        var bin=Directory.CreateDirectory(Path.Combine(folder,"CLI 模拟")).FullName;
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("USERPROFILE",folder);
        var library=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName,"library.json");
        const string assigned="""{"mcp":[{"name":"context7","transport":"stdio","command":"npx","args":["-y","@upstash/context7-mcp"],"agents":["codex"]}]}""";
        File.WriteAllText(library,assigned);
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Click("验证工具");
        await Wait(()=>Shows("缺少命令"),"missing command not reported");
        Check(Shows("已配置") && Shows("npx") && Shows("待验证") && Shows("@upstash/context7-mcp") && Shows("Node.js") &&
            !Shows("已启动") && !Shows("调用成功"),"assigned Context7 with missing command only confirms configuration");
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),Path.Combine(bin,"node.exe"));
        var npm=Directory.CreateDirectory(Path.Combine(bin,"node_modules","npm","bin"));
        File.WriteAllText(Path.Combine(npm.FullName,"npm-cli.js"),"fixture");
        var events=Path.Combine(bin,"events");
        File.WriteAllText(events,"");
        string[] Log()
        {
            try {return File.ReadAllLines(events);}
            catch(IOException){return [];}
        }
        File.WriteAllText(library,assigned.Replace("\"command\"","\"disabledTools\":[\"resolve-library-id\"],\"command\""));
        await Click("重新检查");
        await Wait(()=>Shows("待验证") && Action("重新检查")!=null,"disabled resolver not reported");
        Check(Action("修复依赖")==null && Log().Length==0,"disabled tools cannot be re-enabled via repair");
        File.WriteAllText(library,assigned);
        await Click("重新检查");
        await Click("修复依赖");
        Check(Shows("请先允许") && Log().Length==0,"repair requires install and external access");
        var project=home.CurrentProject!;
        void Grant(ProjectPermission item,bool allow=true)=>home.Projects.SetPermission(project,item,allow);
        Grant(ProjectPermission.Install);
        Grant(ProjectPermission.ExternalSend);
        await Click("修复依赖");
        Check(Shows("registry.npmjs.org") && Shows("4.9.5") && Shows("依赖") && Shows("仅当前项目"),"review shows scoped source and version");
        var hidden=Action("确认修复依赖")!;
        Check(!PrivateSurface(home,bin),"repair review includes installation source");
        TogglePrivacy(home,true);
        Check(PrivateSurface(home,bin,root,folder) && Action("确认修复依赖")==null,"privacy removes open repair preview and paths");
        TogglePrivacy(home,false);
        Fire(hidden);
        Check(Action("确认修复依赖")==null && Log().Length==0,"privacy requires a fresh repair review");
        await Click("修复依赖");
        var stale=Action("确认修复依赖")!;
        await Click("取消");
        Fire(stale);
        await Click("修复依赖");
        Grant(ProjectPermission.Install,false);
        await Click("确认修复依赖");
        await Wait(()=>Shows("请先允许"),"revocation not reported");
        Check(Log().Length==0,"cancelled and revoked repair cannot run");
        Grant(ProjectPermission.Install);
        await Click("修复依赖");
        File.WriteAllText(Path.Combine(npm.FullName,"npm-cli.js"),"changed");
        await Click("确认修复依赖");
        await Wait(()=>Shows("已变更"),"npm source changed after preview but ran");
        Check(Log().Length==0,"installer changed after preview invalidates confirmation");
        File.WriteAllText(Path.Combine(npm.FullName,"npm-cli.js"),"fixture");
        await Click("修复依赖");
        var slow=Path.Combine(bin,"slow");
        File.WriteAllText(slow,"");
        await Click("确认修复依赖");
        await Wait(()=>File.Exists(Path.Combine(bin,"started")),"scripted npm startup missing");
        await Click("取消");
        await Wait(()=>Shows("已取消"),"running cancellation missing");
        File.Delete(slow);
        var broken=Path.Combine(bin,"broken");
        File.WriteAllText(broken,"");
        await Click("修复依赖");
        await Click("确认修复依赖");
        await Wait(()=>Shows("操作未完成"),"failed install was accepted");
        File.Delete(broken);
        Check(Log().Length==0 && !Directory.EnumerateFileSystemEntries(Path.Combine(folder,"Mobius","Private","Tools")).Any(),
            "cancelled or failed installs leave no files and permit retry");
        await Click("修复依赖");
        var install=Action("确认修复依赖")!;
        Fire(install);
        Fire(install);
        await Wait(()=>Shows("依赖已就绪"),"repair did not finish");
        Check(Log() is ["install"] && File.ReadAllText(library)==assigned && !Directory.EnumerateFileSystemEntries(root).Any(),
            "double confirm installs once in private location without editing project or library");
        home.Close();
        home=openHome();
        await Click("验证工具");
        await Wait(()=>Shows("依赖已就绪"),"repair not retained");
        Check(!Shows("已启动") && Log().Length==1,"reopened project rechecks installation without starting tools");
        File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),Path.Combine(bin,"codex.exe"));
        await Click("启动验证会话");
        Check(Shows("请先允许") && Log().Length==1,"startup requires per-project permission");
        Grant(ProjectPermission.StartTool);
        await Click("启动验证会话");
        await Click("取消");
        Check(Log().Length==1,"cancelled startup creates no client");
        var unsupported=Path.Combine(bin,"unsupported");
        File.WriteAllText(unsupported,"");
        await Click("启动验证会话");
        await Click("确认启动");
        await Wait(()=>Shows("客户端能力待验证"),"unsupported client misreported");
        Check(!Shows("已启动") && !Shows("sk-fake-secret"),"unsupported client stays pending with safe message");
        File.Delete(unsupported);
        await Click("启动验证会话");
        await Click("确认启动");
        await Wait(()=>Shows("清单缺少"),"missing inventory not reported");
        Check(Shows("已启动") && !Shows("客户端已识别") && !Shows("调用成功"),"server capabilities prove startup only");
        await Click("刷新工具清单");
        await Wait(()=>Shows("客户端已识别"),"updated tool inventory not shown");
        Check(Log() is ["install","app-server","initialize","app-server","initialize","thread/start","mcpServerStatus/list","mcpServerStatus/list"] &&
            !Shows("调用成功"),"refresh reuses client thread with no extra launch or tool invocation");
        await Click("验证调用");
        Check(Shows("请先允许") && !Log().Contains("mcpServer/tool/call"),"call requires separate active test permission");
        Grant(ProjectPermission.ActiveTest);
        await Click("验证调用");
        Check(Shows("Upstash") && Shows("React useState") && Shows("额度"),"probe preview shows complete payload and recipient");
        await Click("取消");
        await Click("验证调用");
        Grant(ProjectPermission.ExternalSend,false);
        await Click("确认发送");
        await Wait(()=>Shows("请先允许"),"revoked call not blocked");
        Check(!Log().Contains("mcpServer/tool/call"),"cancel and late revocation send no call");
        Grant(ProjectPermission.ExternalSend);
        await Click("验证调用");
        await Click("确认发送");
        await Wait(()=>Shows("调用被拒"),"denial not shown");
        Check(Shows("客户端已识别") && !Shows("调用成功") && !Shows("sk-fake-secret"),"tool error keeps recognition and hides raw content");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=820;
            home.HideProjects=true;
            home.SetTheme(dark);
            home.Render();
            home.UpdateLayout();
            Check(!Shows(root) && Action("重试调用")!.Focusable,"private tool verification and keyboard action");
            Snapshot((FrameworkElement)home.Content,$"tools-{width}-{(dark?"dark":"light")}");
        }
        await Click("重试调用");
        var invoke=Action("确认发送")!;
        Fire(invoke);
        Fire(invoke);
        await Wait(()=>Shows("调用成功"),"explicit retry did not reach success");
        Check(Log().Length==10 && Log()[8..] is ["mcpServer/tool/call","mcpServer/tool/call"] && Shows("主动测试") && !Shows("任务已完成"),
            "retry only reissues denied call once on same thread and stays separate from task evidence");
        await Click("携工具继续项目");
        await Click("取消");
        Check(Log().Length==10,"cancel keeps current verification thread and does not launch Codex");
        await Click("携工具继续项目");
        await Click("确认继续");
        await Wait(()=>Log().Length==11 && Shows("已打开 Codex"),"repaired project not opened");
        Check(Log().Last()=="continue-"+ProjectReport(root) && Shows("Context7") && Shows("待验证") && File.ReadAllText(library)==assigned,
            "real continue entry opens project with instance-only repaired command and distinct task evidence");
        await Wait(()=>ProjectClient.Active("codex").Length==0,"client fixture did not exit");
        home.HideProjects=false;
        home.Render();
        await Click("验证工具");
        await Click("移除专用副本");
        await Click("取消");
        Check(Shows("依赖已就绪"),"cancel removal preserves copy");
        File.WriteAllText(library,"{}");
        await Click("重新检查");
        await Wait(()=>Shows("配置待验证"),"missing source not detected");
        Check(Action("移除专用副本")!=null && Action("启动验证会话")==null,"revoked source still permits removal but blocks execution");
        await Click("移除专用副本");
        await Click("确认移除");
        await Wait(()=>Shows("已移除专用副本"),"revoked copy removal failed");
        File.WriteAllText(library,assigned);
        await Click("重新检查");
        await Wait(()=>Action("修复依赖")!=null,"removal did not restore prior state");
        var tools=Path.Combine(folder,"Mobius","Private","Tools");
        Check(!Directory.EnumerateFileSystemEntries(tools).Any(),"removal cleans up private runtime and verification directory");
        File.WriteAllText(Path.Combine(bin,"large-package"),"");
        await Click("修复依赖");
        await Click("确认修复依赖");
        await Wait(()=>Shows("依赖已就绪"),"reinstall failed");
        var bundle=Path.Combine(Directory.GetDirectories(tools).Single(),"bundle.bin");
        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        var before=File.ReadAllBytes(index);
        await Click("移除专用副本");
        await Click("确认移除");
        // Wait for the installer payload to be open for verification, past the queued task stage.
        await Wait(()=> {
            try
            {
                using var probe=File.Open(bundle,FileMode.Open,FileAccess.Read,FileShare.None);
                return false;
            }
            catch(IOException ex) when(ex.HResult==unchecked((int)0x80070020)) {return true;}
        },"removal did not start reading the package");
        await Click("取消");
        await Wait(()=>Action("重新检查")!=null,"removal did not settle");
        Check(Shows("已取消") && File.Exists(bundle) && before.SequenceEqual(File.ReadAllBytes(index)),
            "cancelling removal during verification preserves the private copy and project index");
        await Click("重新检查");
        await Wait(()=>Shows("依赖已就绪"),"cancelled copy not available on recheck");
        await Click("移除专用副本");
        await Click("确认移除");
        await Wait(()=>Shows("已移除专用副本"),"retry removal failed");
        await Click("重新检查");
        await Wait(()=>Action("修复依赖")!=null,"removed copy still registered");
        Check(!Directory.EnumerateFileSystemEntries(tools).Any() && File.ReadAllText(library)==assigned,
            "retry after cancellation removes only the private copy and clears its registration");
        File.Delete(Path.Combine(bin,"large-package"));
        await Click("修复依赖");
        await Click("确认修复依赖");
        await Wait(()=>Shows("依赖已就绪"),"reinstall after retry failed");
        var entry=Directory.EnumerateFiles(tools,"index.js",SearchOption.AllDirectories).Single();
        File.SetAttributes(entry,FileAttributes.ReadOnly);
        await Click("移除专用副本");
        await Click("确认移除");
        await Wait(()=>Action("重新检查")!=null,"direct removal did not settle");
        Check(Shows("清理待完成") && !Shows("已移除专用副本") && Action("移除专用副本")==null && File.Exists(entry),
            "read-only runtime detaches without reporting a completed removal");
        File.SetAttributes(entry,FileAttributes.Normal);
        var extra=Path.Combine(Path.GetDirectoryName(entry)!,"manual.txt");
        File.WriteAllText(extra,"later edit");
        await Click("修复依赖");
        await Click("确认修复依赖");
        await Wait(()=>Shows("依赖已就绪"),"reinstall after direct removal failed");
        var second=Directory.EnumerateFiles(tools,"index.js",SearchOption.AllDirectories).Single(path=>path!=entry);
        var interrupted=new LaunchCheck(project.Id,Guid.NewGuid(),1,DateTimeOffset.UtcNow,null,null,LaunchState.Opened,Guid.NewGuid());
        home.Projects.SaveCheck(interrupted);
        var original=File.ReadAllText(second);
        File.WriteAllText(second,"user edit");
        await Click("数据权限");
        await Click("删除项目");
        await Click("确认删除");
        home.Close();
        home=openHome();
        Check(home.CurrentProject==project && Shows("上次请求中断") && home.Projects.RecoveryRequest(project)?.Attempt.RunId==interrupted.Run &&
            File.ReadAllText(second)=="user edit","changed private tool blocks deletion and preserves the interrupted launch after restart");
        File.WriteAllText(second,original);
        File.SetAttributes(second,FileAttributes.ReadOnly);
        await Click("数据权限");
        await Click("删除项目");
        await Click("确认删除");
        await Wait(()=>Action("添加项目")!=null,"delete project failed");
        home.Close();
        home=openHome();
        Check(Action("重试清理")!=null && File.Exists(entry) && File.Exists(second),"unfinished runtime deletion remains discoverable after restart");
        File.SetAttributes(second,FileAttributes.Normal);
        await Click("重试清理");
        await Wait(()=>Action("重试清理")!=null,"unexpected file should retain cleanup record");
        Check(File.ReadAllText(extra)=="later edit" && File.Exists(entry),"cleanup keeps external additions");
        Check(!File.Exists(second) && Directory.GetDirectories(tools).Length==1,
            "a conflict in the first copy does not block cleanup of the second copy");
        File.Delete(extra);
        await Click("重试清理");
        await Wait(()=>Action("重试清理")==null && !Directory.EnumerateFileSystemEntries(tools).Any(),"retry did not complete");
        Check(!Directory.EnumerateFileSystemEntries(tools).Any() && File.ReadAllText(library)==assigned,"delete clears installed runtime and preserves global library");
    }
}
