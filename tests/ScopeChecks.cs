using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static void ScopeClient(string lab,string reportFile)
    {
        var args=Environment.GetCommandLineArgs().Skip(1).ToArray();
        if(args is ["--version"])Console.WriteLine("codex-cli 0.100.0");
        else if(args is ["--help"])Console.WriteLine(File.ReadAllText(Path.Combine(lab,"help")));
        else
        {
            var cwd=ProjectReport(Directory.GetCurrentDirectory());
            if(File.Exists(Path.Combine(lab,"hold-report")))
            {
                using var output=new FileStream(reportFile,FileMode.Append,FileAccess.Write,FileShare.None);
                using var writer=new StreamWriter(output);
                // Exercise the interval between creating a report and closing its first complete line.
                Thread.Sleep(250);
                writer.WriteLine(cwd+" "+ProjectReport(string.Join("|",args)));
            }
            else File.AppendAllLines(reportFile,[cwd+" "+ProjectReport(string.Join("|",args))]);
            for(int i=0;i<1000 && File.Exists(Path.Combine(lab,cwd));i++)Thread.Sleep(30);
            File.WriteAllText(Path.Combine(lab,cwd+".done"),"");
        }
    }

    static async Task ScopeFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string label)=>Find<Button>(home).FirstOrDefault(b=>b.Content as string==label && b.IsVisible && b.IsEnabled);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<300;i++)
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
        void Enter(string text)=>Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=text;
        async Task Add(string root)
        {
            await Click("添加项目");
            Enter(root);
            await Click("保存项目");
            await Wait(()=>Shows(root) && Action("继续项目")!=null,"project not saved");
        }
        async Task Preview(string model="gpt-5")
        {
            await Click("作用范围");
            Enter(model);
            await Click("预览变更");
            await Wait(()=>Action("沿用当前配置")!=null,"scope preview missing");
        }
        Environment.SetEnvironmentVariable("MAGPIE_ADDR","127.0.0.1:16271");
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        var exe=Path.Combine(bin,"codex.exe");
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),exe);
        var reports=Path.Combine(folder,"reports");
        var help=Path.Combine(folder,"help");
        File.WriteAllText(help,"Usage: codex [OPTIONS]");
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",reports);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_SCOPE",folder);
        var first=Directory.CreateDirectory(Path.Combine(folder,"项目甲")).FullName;
        var second=Directory.CreateDirectory(Path.Combine(folder,"项目乙")).FullName;
        var shared=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".codex")).FullName,"config.toml");
        const string magpie="model_provider='magpie'\nmodel='gpt-4'\n";
        File.WriteAllText(shared,magpie);
        await Add(first);
        await Add(second);
        await Preview();
        Check(Shows("全局") && Shows("Magpie") && Shows("项目甲") && Shows("项目乙") && Shows("gpt-4 → gpt-5") &&
              Action("前往确认接管")!=null && Action("确认应用并启动")==null,"Magpie ownership and shared model impact visible before approval");
        await Click("取消");
        Check(Action("继续项目")!=null && File.ReadAllText(shared)==magpie && !File.Exists(reports),"cancel leaves peer configuration and processes alone");

        async Task Switch()
        {
            await Click("切换项目");
            await Click("选用");
            await Wait(()=>Action("切换项目")!=null && Action("选用")==null,"project selection failed");
        }
        string[] Launches()
        {
            try{return File.ReadAllLines(reports);}
            catch(IOException){return [];}
        }
        var holdFirst=Path.Combine(folder,ProjectReport(first));
        var holdSecond=Path.Combine(folder,ProjectReport(second));
        File.WriteAllText(help,"Usage: codex [OPTIONS]\n  -m, --model <MODEL>  Model the agent should use");
        File.WriteAllText(holdFirst,"");
        File.WriteAllText(holdSecond,"");
        await Switch();
        await Preview();
        Check(Shows("独立实例") && Shows("Magpie") && !Shows("项目乙"),"only the launching project receives --model");
        await Click("确认应用并启动");
        await Wait(()=>Shows("待验证") && Launches().Length==1,"first instance missing");
        await Switch();
        await Preview("gpt-5.1");
        await Click("确认应用并启动");
        await Wait(()=>Shows("待验证") && Launches().Length==2,"second instance missing");
        Check(Launches().SequenceEqual([ProjectReport(first)+" "+ProjectReport("--model|gpt-5"),
              ProjectReport(second)+" "+ProjectReport("--model|gpt-5.1")]) && !File.Exists(holdFirst+".done") &&
              File.ReadAllText(shared)==magpie,"parallel simulated clients get independent model and directory, Magpie untouched");
        File.Delete(holdFirst);
        File.Delete(holdSecond);
        await Wait(()=>File.Exists(holdFirst+".done") && File.Exists(holdSecond+".done"),"fixture clients did not exit");
        File.WriteAllText(help,"Usage: codex [OPTIONS]");
        File.Delete(holdFirst+".done");
        File.WriteAllText(holdFirst,"");
        await Switch();
        await Click("继续项目");
        await Wait(()=>Shows("待验证") && Launches().Length==3,"ordinary launch missing");
        await Switch();
        await Preview();
        Check(Shows("运行中") && Shows("项目甲") && Action("等待")!=null && Action("前往确认接管")==null,"shared owner change blocked by active project");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=780;
            home.SetTheme(dark);
            await Task.Delay(250);
            home.UpdateLayout();
            Snapshot((FrameworkElement)home.Content,$"scope-{width}-{(dark?"dark":"light")}");
        }
        await Click("等待");
        Check(Shows("等待") && Action("重新核对")!=null && Action("确认应用并启动")==null,"waiting avoids writes");
        await Click("重新核对");
        await Click("沿用当前配置");
        await Wait(()=>Launches().Length==4 && Shows("待验证"),"keep shared launch missing");
        Check(Launches().Last()==ProjectReport(second)+" "+ProjectReport("") && File.ReadAllText(shared)==magpie,"keep shared settings starts without override");
        File.Delete(holdFirst);
        await Wait(()=>!File.Exists(holdFirst) && File.Exists(holdFirst+".done"),"shared fixture did not exit");

        const string own="model_provider='mobius'\nmodel = 'gpt-4' # keep\n[projects.'elsewhere']\ntrust_level='trusted'\n";
        const string provider="[model_providers.mobius]\nbase_url='http://127.0.0.1:16271/v1'\n";
        foreach(var route in new[]{"",provider.Replace("16271","3425"),provider.Replace("/v1","/private"),
            provider.Replace("127.0.0.1","private.invalid"),"openai_base_url='http://127.0.0.1:3425/backend-api/codex'\n"})
        {
            var uncertain="model_provider='mobius'\nmodel='gpt-4'\n"+route;
            File.WriteAllText(shared,uncertain);
            await Preview();
            Check(!Shows("Mobius 管理共享配置") && !Shows("private.invalid") && Action("确认应用并启动")==null && File.ReadAllText(shared)==uncertain,
                "Codex shared writes require a verified local provider endpoint");
            await Click("取消");
        }
        File.WriteAllText(shared,own+provider);
        var firstConfig=Path.Combine(Directory.CreateDirectory(Path.Combine(first,".codex")).FullName,"config.toml");
        File.WriteAllText(firstConfig,"model='gpt-5.3'");
        await Preview();
        Check(Shows("全局") && Shows("恢复点") && Action("确认应用并启动")!=null,"owned shared configuration can be confirmed");
        var external=own.Replace("gpt-4","gpt-4.1")+provider+"# manual\n";
        File.WriteAllText(shared,external);
        await Click("确认应用并启动");
        await Wait(()=>Shows("重新预览"),"stale preview accepted");
        Check(Launches().Length==4 && File.ReadAllText(shared)==external,"manual edit blocks stale confirmation");
        await Click("取消");
        await Preview();
        Check(Shows("gpt-4.1 → gpt-5"),"fresh preview shows current external field value");
        home.ScopeEvent=(phase,_)=> {
            if(phase==ScopePhase.Verified)ProjectClient.BeginLoginChange("codex");
        };
        try
        {
            await Click("确认应用并启动");
            await Wait(()=>Shows("全局登录冲突") || Shows("已回滚"),"missing late failure feedback");
            Check(Launches().Length==4 && File.ReadAllText(shared)==external,"late launch refusal rolls back verified scope change");
        }
        finally
        {
            ProjectClient.EndLoginChange("codex");
            home.ScopeEvent=null;
        }
        await Preview();
        var confirm=Action("确认应用并启动")!;
        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>Shows("回读") && Launches().Length==5,"shared application did not reach readback");
        Check(File.ReadAllText(shared)=="model_provider='mobius'\nmodel = \"gpt-5\" # keep\n[projects.'elsewhere']\ntrust_level='trusted'\n"+provider+"# manual\n" &&
              File.ReadAllText(firstConfig)=="model='gpt-5.3'","one shared field written once preserving another project and comments");

        await Wait(()=>ProjectClient.Active("codex").Length==0,"second terminal still active");
        File.Delete(holdFirst+".done");
        File.WriteAllText(holdFirst,"");
        await Switch();
        await Click("继续项目");
        await Wait(()=>Launches().Length==6,"peer terminal missing");
        await Switch();
        await Click("恢复点");
        await Click("预览恢复");
        Check(Action("确认恢复")==null && Shows("等待其他项目"),"shared restore waits for peer terminal exit");
        File.Delete(holdFirst);
        await Wait(()=>File.Exists(holdFirst+".done"),"peer did not exit");
        await Click("取消");
        await Click("返回项目");

        var trusted=magpie+"[projects.'"+second+"']\ntrust_level='trusted'\n";
        File.WriteAllText(shared,trusted);
        var local=Path.Combine(Directory.CreateDirectory(Path.Combine(second,".codex")).FullName,"config.toml");
        File.WriteAllText(local,"# keep\n");
        File.WriteAllText(help,"-m, --model <MODEL>");
        await Preview();
        Check(Shows("项目级") && Shows("Magpie") && !Shows("项目甲") && Action("确认应用并启动")!=null,"trusted project configuration takes precedence over instance");
        await Click("确认应用并启动");
        await Wait(()=>Shows("回读") && Launches().Length==7,"project configuration missing");
        Check(File.ReadAllText(shared)==trusted && File.ReadAllText(local)=="model = \"gpt-5\"\n# keep\n" &&
              Launches().Last()==ProjectReport(second)+" "+ProjectReport(""),"project-only field added with sibling and global settings preserved");

        var before=File.ReadAllText(local);
        await Preview("gpt-5.2");
        var backup=exe+".saved";
        File.Move(exe,backup);
        await Click("确认应用并启动");
        await Wait(()=>Shows("重新预览"),"client disappeared after preview");
        Check(Launches().Length==7 && File.ReadAllText(local)==before,"missing client stops writing before launch");
        File.Move(backup,exe);
        await Click("取消");
        await Preview("gpt-5.2");
        Directory.Move(second,second+".moved");
        Directory.CreateDirectory(Path.GetDirectoryName(local)!);
        File.WriteAllText(local,before);
        await Click("确认应用并启动");
        await Wait(()=>Shows("重新预览"),"replacement directory accepted");
        Check(Launches().Length==7 && File.ReadAllText(local)==before,"same contents in a substituted directory are rejected");
        Directory.Move(second,second+".different");
        Directory.Move(second+".moved",second);
        await Click("取消");
        await Preview("gpt-5.2");
        using(var stream=File.Open(exe,FileMode.Append))stream.WriteByte(0);
        await Click("确认应用并启动");
        await Wait(()=>Shows("重新预览"),"client replacement accepted");
        Check(Launches().Length==7 && File.ReadAllText(local)==before,"same path CLI with altered bytes rejected");
        await Click("取消");

        var trustedOwn=own+provider+"[projects.'"+second+"']\ntrust_level='trusted'\n";
        const string signedIn="openai_base_url='http://127.0.0.1:16271/backend-api/codex'\n";
        File.WriteAllText(shared,trusted);
        File.WriteAllText(local,"model_provider='openai'\n"+signedIn);
        await Preview();
        Check(Shows("Mobius 管理项目配置") && Action("确认应用并启动")!=null,"Codex built-in provider matches Mobius backend path");
        await Click("取消");
        File.WriteAllText(shared,trustedOwn);
        File.WriteAllText(local,signedIn.Replace("16271","3425"));
        await Preview();
        Check(!Shows("Mobius 管理项目配置") && Action("确认应用并启动")==null,
            "conflicting project base URL cannot inherit Mobius write permission");
        await Click("取消");
        var redirected=provider.Replace("16271","3425");
        File.WriteAllText(local,redirected);
        await Preview();
        Check(Shows("Magpie 管理项目配置") && Action("确认应用并启动")==null,
            "project provider table can redirect an inherited Mobius provider to Magpie");
        await Click("取消");
        File.WriteAllText(local,"model_provider='mobius'\nmodel='gpt-4'\n");
        await Preview();
        Check(Shows("Mobius 管理项目配置") && Action("确认应用并启动")!=null,
            "project uses verified shared provider endpoint when only its selector is local");
        File.WriteAllText(shared,trustedOwn.Replace("16271","3425"));
        await Click("确认应用并启动");
        await Wait(()=>Shows("重新预览"),"changed inherited gateway accepted");
        Check(Launches().Length==7 && File.ReadAllText(local).Contains("gpt-4"),"changed inherited route blocks writes and launch");
        await Click("取消");
        File.WriteAllText(shared,trustedOwn);
        File.WriteAllText(local,magpie);
        await Preview();
        Check(Shows("Magpie 管理项目配置") && Action("确认应用并启动")==null,
            "trusted project Magpie overrides global owner and prevents local writes");
        await Click("沿用当前配置");
        await Wait(()=>Shows("待验证") && Launches().Length==8,"keep project launch missing");
        Check(Launches().Last()==ProjectReport(second)+" "+ProjectReport("") && File.ReadAllText(local)==magpie && File.ReadAllText(shared)==trustedOwn,
            "keep project settings starts without model override or configuration changes");
        File.WriteAllText(shared,trusted);

        var claude=Path.Combine(bin,"claude.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),claude);
        var settings=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".claude")).FullName,"settings.json");
        File.WriteAllText(settings,"{\"model\":\"haiku\",\"env\":{\"ANTHROPIC_BASE_URL\":\"http://127.0.0.1:3425\"}}");
        var privateSettings=Path.Combine(Directory.CreateDirectory(Path.Combine(first,".claude")).FullName,"settings.local.json");
        File.WriteAllText(privateSettings,"{\"model\":\"opus\", \"permissions\":{}}");
        await Click("添加项目");
        await Click("Claude Code");
        Enter(first);
        await Click("保存项目");
        await Preview("sonnet");
        Check(Shows("Claude Code") && Shows("项目级") && Shows("opus → sonnet") && Shows("Magpie"),"Claude local model scope and possible Magpie gateway");
        await Click("确认应用并启动");
        await Wait(()=>Shows("回读") && Launches().Length==9,"Claude project write unavailable");
        Check(Launches().Last()=="claude "+ProjectReport(first)+" 0" && File.ReadAllText(privateSettings)=="{\"model\":\"sonnet\", \"permissions\":{}}" &&
              File.ReadAllText(settings).Contains("haiku") && File.ReadAllText(firstConfig)=="model='gpt-5.3'","Claude launch preserves global, Codex and unrelated settings");
        var claudePeer=File.ReadAllText(settings);
        var claudeOwn=claudePeer.Replace("3425","16271/");
        File.WriteAllText(privateSettings,claudeOwn);
        await Preview("sonnet");
        Check(Shows("Mobius 管理项目配置") && !Shows("Magpie 管理") && Action("确认应用并启动")!=null,
            "Claude identifies the configured Mobius gateway in project settings");
        File.WriteAllText(privateSettings,claudePeer);
        await Click("确认应用并启动");
        await Wait(()=>Shows("重新预览"),"changed Claude project gateway accepted");
        Check(Launches().Length==9 && File.ReadAllText(privateSettings)==claudePeer,"Claude peer takeover blocks stale apply");
        await Click("取消");
        File.WriteAllText(settings,claudeOwn);
        await Preview("sonnet");
        Check(Shows("Magpie 管理项目配置") && Action("确认应用并启动")==null,
            "Claude project gateway takes precedence over the shared Mobius gateway");
        var other=claudePeer.Replace("127.0.0.1:3425","private.invalid:16271");
        File.WriteAllText(privateSettings,other);
        await Click("沿用当前配置");
        await Wait(()=>Shows("重新预览"),"changed Claude gateway accepted during keep");
        Check(Launches().Length==9 && File.ReadAllText(privateSettings)==other,"Claude stale keep cannot start a new gateway");
        await Click("取消");
        await Preview("sonnet");
        Check(Shows("其他网关 管理项目配置") && !Shows("private.invalid") && Action("确认应用并启动")==null,
            "Claude unknown local gateway is protected and hidden");
        await Click("沿用当前配置");
        await Wait(()=>Shows("待验证") && Launches().Length==10,"Claude keep launch missing");
        Check(Launches().Last()=="claude "+ProjectReport(first)+" 0" && File.ReadAllText(privateSettings)==other && File.ReadAllText(settings)==claudeOwn,
            "Claude keep launches without overrides or writes");
        File.Delete(privateSettings);
        await Preview("sonnet");
        Check(Shows("Mobius 管理共享配置") && Action("确认应用并启动")!=null,"Claude shared gateway matches configured local endpoint");
        await Click("确认应用并启动");
        await Wait(()=>Shows("回读") && Launches().Length==11,"Claude shared application unavailable");
        Check(File.ReadAllText(settings)==claudeOwn.Replace("haiku","sonnet"),"Claude shared application preserves gateway settings");
        File.WriteAllText(privateSettings,"{\"model\":\"sonnet\"}");
        File.Delete(settings);
        await Preview("haiku");
        Check(Shows("项目级") && Shows("sonnet → haiku"),"first-run client without user settings can preview local model");
        await Click("取消");

        var sceneFile=Path.Combine(folder,"Mobius","Private","scenes.dat");
        var history=new DeskState(new(){["codex.model"]="gpt-5.2",["claude.model"]="haiku"},
            [new("MCP","sample",["claude"])],["claude","codex"],"old");
        Desk.Save(sceneFile,new[]{new Scene("已绑定场景",first,DateTimeOffset.UtcNow,history)});
        await Click("场景工作台");
        await Click("按项目预览");
        await Click("预览变更");
        await Wait(()=>Action("确认应用并启动")!=null,"bound scene preview unavailable");
        Check(Shows("Claude Code") && Shows("sonnet → haiku") && Shows("资源") && !Shows("gpt-5.2"),"scene scopes model to selected client and discloses pending resources");
        await Click("取消");
        Check(Launches().Length==11 && File.ReadAllText(privateSettings).Contains("sonnet") && File.ReadAllText(shared)==trusted,"cancelled scene preserves both clients");

        await Wait(()=>Action("作用范围")!=null,"cancel did not return to project");
        File.WriteAllText(privateSettings,"{\"model\":\"sk-private-fixture\"}");
        await Preview("haiku");
        Check(!Shows("sk-private-fixture") && Shows("自定义") && Action("确认应用并启动")==null,
            "unknown model values kept private and require manual review");
        await Click("取消");
    }
}
