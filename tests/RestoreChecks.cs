using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static async Task InterruptRestore(string folder,Shell home,string checkpoint)
    {
        Environment.SetEnvironmentVariable("PATH",Path.Combine(folder,"cli"));
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",Path.Combine(folder,"reports"));
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_SCOPE",folder);
        Environment.SetEnvironmentVariable("MAGPIE_ADDR","127.0.0.1:16271");
        home.ScopeEvent=(phase,ordinal)=> {
            if(checkpoint=="prepared" && phase==ScopePhase.Prepared ||
               checkpoint=="first" && phase==ScopePhase.Verified && ordinal==1 ||
               checkpoint=="before-read" && phase==ScopePhase.Replaced && ordinal==2)Environment.Exit(73);
        };
        foreach(var label in new[]{"场景工作台","按项目预览","预览变更","确认应用并启动"})
        {
            for(int i=0;i<250;i++)
            {
                home.UpdateLayout();
                if(Find<Button>(home).FirstOrDefault(b=>b.IsEnabled && b.IsVisible && b.Content as string==label) is {} action)
                {
                    action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    break;
                }
                await Task.Delay(20);
            }
        }
        await Task.Delay(5000);
        throw new Exception("interrupt was not reached");
    }

    static async Task RestoreFlow(string folder,Shell home,Func<Shell> openHome)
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
        async Task Click(string label)
        {
            await Wait(()=>Action(label)!=null,"missing action: "+label);
            Action(label)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),Path.Combine(bin,"codex.exe"));
        var reports=Path.Combine(folder,"reports");
        File.WriteAllText(Path.Combine(folder,"help"),"Usage: codex [OPTIONS]");
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",reports);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_SCOPE",folder);
        Environment.SetEnvironmentVariable("MAGPIE_ADDR","127.0.0.1:16271");
        var first=Directory.CreateDirectory(Path.Combine(folder,"项目甲")).FullName;
        var shared=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".codex")).FullName,"config.toml");
        string trusted="[projects.'"+first+"']\ntrust_level='trusted'\n";
        File.WriteAllText(shared,trusted);
        var local=Path.Combine(Directory.CreateDirectory(Path.Combine(first,".codex")).FullName,"config.toml");
        const string original="model = 'gpt-4' # keep\nmodel_reasoning_effort = ''\n";
        File.WriteAllText(local,original);
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=first;
        await Click("保存项目");
        await Wait(()=>Action("继续项目")!=null,"project not saved");
        var vault=Path.Combine(folder,"Mobius","Private");
        var sceneFile=Path.Combine(vault,"scenes.dat");
        var history=new DeskState(new(){["codex.model"]="gpt-5",["codex.effort"]="high",["claude.model"]="opus",["unknown"]="private-flag"},
            [new("MCP","sample",["codex"])],["claude","codex"],"old");
        Desk.Save(sceneFile,new[]{new Scene("自动恢复点","",DateTimeOffset.UtcNow,history)});
        var previous=File.ReadAllBytes(sceneFile);
        async Task Preview()
        {
            await Click("场景工作台");
            await Click("按项目预览");
            await Click("预览变更");
            await Wait(()=>Action("确认应用并启动")!=null,"legacy scene unavailable");
        }
        await Preview();
        Check(Shows("项目甲") && Shows("项目待确认") && Shows("账号") && Shows("工具") && Shows("gpt-4 → gpt-5") &&
              Shows("空值 → high") && !Shows("private-flag") && !Shows("opus"),"legacy scene limits preview to compatible Codex fields, with unverified references pending");
        await Click("取消");
        Check(File.ReadAllText(local)==original && File.ReadAllBytes(sceneFile).SequenceEqual(previous) && !File.Exists(reports),"cancel preserves legacy backup, client configuration and process count");

        await Preview();
        File.WriteAllText(Path.Combine(folder,"hold-report"),"");
        await Click("确认应用并启动");
        var done=Path.Combine(folder,ProjectReport(first)+".done");
        bool CompleteReport()
        {
            if(!Shows("回读") || !File.Exists(done))return false;
            try { return File.ReadAllLines(reports) is [var line] && line.StartsWith(ProjectReport(first)+" ",StringComparison.Ordinal); }
            catch(IOException){return false;}
        }
        await Wait(CompleteReport,"missing complete single launch report after readback");
        const string applied="model = \"gpt-5\" # keep\nmodel_reasoning_effort = \"high\"\n";
        Check(File.ReadAllText(local)==applied && File.ReadAllText(shared)==trusted && File.ReadAllLines(reports).Length==1,
            "two fields written and read back before one launch");
        var encrypted=File.ReadAllBytes(Path.Combine(vault,"projects.dat"));
        Check(!System.Text.Encoding.UTF8.GetString(encrypted).Contains("gpt-") && File.ReadAllBytes(sceneFile).SequenceEqual(previous),
            "private project persistence excludes plaintext models and preserves the old scene");
        const string sibling="[projects.'sibling']\ntrust_level='trusted'\n";
        File.AppendAllText(local,sibling);
        home.Close();
        home=openHome();
        await Click("请求时间线");
        Check(Action("恢复点")!.Focus(),"timeline offers keyboard access to this project's restore points");
        await Click("恢复点");
        await Click("预览恢复");
        const string changed="# local change after preview\n";
        File.AppendAllText(local,changed);
        await Click("确认恢复");
        await Wait(()=>Shows("恢复未完成"),"changed preview was accepted");
        Check(Shows("重新预览") && File.ReadAllText(local)==applied+sibling+changed,
            "conflict requires a new preview and preserves the external edit");
        await Click("取消");
        await Click("返回时间线");
        await Click("返回项目");
        File.WriteAllText(local,applied+sibling);
        await Click("恢复点");
        await Click("预览恢复");
        Check(Shows("gpt-5 → gpt-4") && Shows("high → 空值"),"after restart the user can review both original field values");
        await Click("取消");
        Check(File.ReadAllText(local)==applied+sibling,"restore cancellation leaves later project binding in place");
        await Click("预览恢复");
        var restore=Action("确认恢复")!;
        restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>Shows("恢复完成") && Action("确认恢复")==null,"recovery incomplete");
        Check(File.ReadAllText(local)==original+sibling && File.ReadAllLines(reports).Length==1,"repeated restore preserves comments, empty value, new bindings and running state");

        await Click("返回项目");
        await Preview();
        home.ScopeEvent=(phase,ordinal)=> {
            if(phase==ScopePhase.Verified && ordinal==2)
                File.WriteAllText(local,applied.Replace("gpt-5","gpt-4.1")+sibling);
        };
        await Click("确认应用并启动");
        await Wait(()=>Action("继续恢复")!=null || File.ReadAllLines(reports).Length>1,"missing final verification");
        Check(Action("继续恢复")!=null && File.ReadAllText(local)==original.Replace("'gpt-4'","\"gpt-4.1\"")+sibling && File.ReadAllLines(reports).Length==1,
            "external edit after last field verification stops launch, restores effort and keeps external model");
        await Click("继续恢复");
        await Click("预览恢复");
        await Click("保留外部值");
        await Click("返回项目");
        File.WriteAllText(local,original+sibling);
        await Preview();
        home.ScopeEvent=(phase,ordinal)=> {
            if(phase==ScopePhase.Writing && ordinal==2)throw new IOException("second target unavailable");
        };
        await Click("确认应用并启动");
        await Wait(()=>Shows("已回滚") || Shows("重新预览"),"no failure indication");
        Check(Shows("已回滚") && File.ReadAllText(local)==original+sibling && File.ReadAllLines(reports).Length==1,
            "second write failure restores the first field in place without launch");

        var manual=original.Replace("gpt-4","gpt-4.1")+sibling;
        await Preview();
        home.ScopeEvent=(phase,ordinal)=> {
            if(phase==ScopePhase.Writing && ordinal==2)
            {
                File.WriteAllText(local,manual);
                throw new IOException("second target unavailable");
            }
        };
        await Click("确认应用并启动");
        await Wait(()=>Action("继续恢复")!=null,"external conflict not offered");
        var conflictBytes=File.ReadAllBytes(Path.Combine(vault,"projects.dat"));
        await Click("数据权限");
        await Click("删除项目");
        Check(Shows("模型恢复点") && Shows("待处理 1") && Action("确认删除")==null && Action("放弃恢复并删除")!=null,
            "unresolved model conflict requires explicit abandonment before deletion");
        await Click("取消");
        home.Close();
        home=openHome();
        Check(File.ReadAllBytes(Path.Combine(vault,"projects.dat")).SequenceEqual(conflictBytes) && File.ReadAllText(local)==manual,
            "cancelling deletion keeps the encrypted journal and manual configuration across restart");
        await Click("继续恢复");
        await Click("预览恢复");
        Check(Shows("手动冲突") && Action("保留外部值")!=null && File.ReadAllText(local)==manual,
            "failed second write retains manual edits and presents a field conflict");
        await Click("保留外部值");
        await Wait(()=>Shows("已保留外部值"),"conflict not resolved");
        await Click("返回项目");
        Check(Action("继续恢复")==null && File.ReadAllText(local)==manual,"acknowledged external edit is never retried");

        await Preview();
        home.ScopeEvent=(phase,_)=> {
            if(phase==ScopePhase.Saving)throw new IOException("disk full",unchecked((int)0x80070070));
        };
        await Click("确认应用并启动");
        await Wait(()=>Shows("磁盘空间"),"disk full not shown");
        Check(File.ReadAllText(local)==manual && File.ReadAllLines(reports).Length==1 && Action("继续恢复")==null,
            "simulated full volume stops before configuration or launch");
        foreach(var checkpoint in new[]{"prepared","first","before-read"})
        {
            home.Close();
            File.WriteAllText(local,"# keep\n");
            var code=await Finish(Launch(folder,false,"--interrupt-restore",checkpoint),30);
            Check(code==73,"desktop process interrupted at "+checkpoint);
            var partial=checkpoint switch {
                "prepared"=>"# keep\n",
                "first"=>"model = \"gpt-5\"\n# keep\n",
                _=>"model_reasoning_effort = \"high\"\nmodel = \"gpt-5\"\n# keep\n"
            };
            Check(File.ReadAllText(local)==partial && File.ReadAllLines(reports).Length==1,"interrupted file and launch state at "+checkpoint);
            if(checkpoint=="before-read")File.WriteAllText(local,partial.Replace("gpt-5","gpt-4.1"));
            File.AppendAllText(local,sibling);
            home=openHome();
            if(checkpoint=="before-read")
            {
                var moved=Path.Combine(folder,"移动甲");
                Directory.Move(first,moved);
                trusted=trusted.Replace(first,moved);
                File.WriteAllText(shared,trusted);
                await Click("继续项目");
                await Click("重新定位");
                Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=moved;
                await Click("核对目录");
                await Click("确认重新定位");
                await Wait(()=>Shows(moved) && Action("继续恢复")!=null,"moved project lost pending model operation");
                home.Close();
                home=openHome();
                first=moved;
                local=Path.Combine(first,".codex","config.toml");
            }
            await Click("继续恢复");
            await Click("预览恢复");
            Check(Shows("中断") && (checkpoint=="prepared"?Shows("无需写入"):Shows("移除新增字段")),"reopen explains interrupted progress at "+checkpoint);
            if(checkpoint=="before-read")
            {
                Check(Shows("手动冲突"),"model conflict visible beside recoverable effort");
                foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
                {
                    home.Width=width;
                    home.Height=780;
                    home.SetTheme(dark);
                    await Task.Delay(200);
                    home.UpdateLayout();
                    Snapshot((FrameworkElement)home.Content,$"restore-{width}-{(dark?"dark":"light")}");
                }
            }
            await Click("确认恢复");
            if(checkpoint=="before-read")
            {
                await Wait(()=>Action("保留外部值")!=null,"conflict not carried through restore");
                await Click("保留外部值");
            }
            await Click("返回项目");
            var restored=checkpoint=="before-read"?"model = \"gpt-4.1\"\n# keep\n":"# keep\n";
            Check(File.ReadAllText(local)==restored+sibling && Action("继续恢复")==null && File.ReadAllLines(reports).Length==1,
                "resume removes only fields actually added at "+checkpoint);
        }

        var template=Path.Combine(folder,"fixture.mobius");
        var imported=new ShareTemplate(1,[],new(){["codex.model"]="gpt-5.1",["codex.effort"]="medium",["gemini.model"]="gemini-2.5-pro",["opencode.model"]="gpt-5"});
        File.WriteAllBytes(template,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(imported));
        home.PickTemplate=()=>template;
        await Click("场景工作台");
        await Click("导入模板");
        await Wait(()=>Action("取消导入")!=null,"template summary unavailable");
        await Click("按项目预览");
        await Click("预览变更");
        await Wait(()=>Action("确认应用")!=null,"template missing scoped confirmation without launch");
        Check(Shows("gpt-4.1 → gpt-5.1") && Shows("默认 → medium") && !Shows("gemini-2.5-pro"),"template scoped to selected project and client");
        await Click("确认应用");
        await Wait(()=>Shows("已回读") && Action("作用范围")!=null,"template not committed");
        Check(File.ReadAllText(local)=="model_reasoning_effort = \"medium\"\nmodel = \"gpt-5.1\"\n# keep\n"+sibling && File.ReadAllLines(reports).Length==1,
            "template applies selected fields without launching");

        var gemini=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".gemini")).FullName,"settings.json");
        File.WriteAllText(gemini,"{\"model\":{\"name\":\"gemini-2.5-flash\"},\"permissions\":{}}");
        File.WriteAllText(Path.Combine(folder,".gemini",".env"),"GOOGLE_GEMINI_BASE_URL=http://127.0.0.1:16271\n");
        await Click("场景工作台");
        await Click("预览 Gemini CLI");
        await Wait(()=>Action("确认应用")!=null,"Gemini CLI preview unavailable");
        Check(Shows("共享配置") && Shows("gemini-2.5-flash → gemini-2.5-pro"),"Gemini CLI requires its own shared confirmation");
        await Click("确认应用");
        await Wait(()=>Action("恢复点")!=null,"Gemini CLI not applied");
        var renamed=Path.Combine(folder,"改名甲");
        Directory.Move(first,renamed);
        trusted=trusted.Replace(first,renamed);
        File.WriteAllText(shared,trusted);
        await Click("继续项目");
        await Click("重新定位");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=renamed;
        await Click("核对目录");
        await Click("确认重新定位");
        await Wait(()=>Shows(renamed) && Action("恢复点")!=null,"renamed project lost shared operation");
        first=renamed;
        Check(File.ReadAllText(gemini)=="{\"model\":{\"name\":\"gemini-2.5-pro\"},\"permissions\":{}}","Gemini CLI application changes only existing model.name");
        await Click("恢复点");
        await Click("预览恢复");
        Check(Shows("共享配置") && Action("确认恢复")!=null,"shared model remains restorable after project rename");
        await Click("确认恢复");
        await Wait(()=>Shows("恢复完成"),"Gemini CLI restore failed");
        Check(File.ReadAllText(gemini).Contains("gemini-2.5-flash"),"Gemini CLI recovered through project journal");

        await Click("返回项目");
        var openCode=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"opencode")).FullName,"opencode.json");
        const string sharedJson="{\"provider\":{\"mobius\":{\"options\":{\"baseURL\":\"http://127.0.0.1:16271/v1\"}}},\"model\":\"mobius/gpt-4\"}";
        File.WriteAllText(openCode,sharedJson);
        await Click("场景工作台");
        await Click("预览 OpenCode");
        await Wait(()=>Action("确认应用")!=null,"OpenCode preview unavailable");
        Check(Shows("mobius/gpt-4 → mobius/gpt-5"),"OpenCode template shows exact shared provider and model");
        File.WriteAllText(openCode,sharedJson.Replace("16271","3425"));
        await Click("确认应用");
        await Wait(()=>Shows("重新预览"),"OpenCode stale preview accepted");
        Check(File.ReadAllText(openCode)==sharedJson.Replace("16271","3425"),"OpenCode provider substitution cancels write");
        File.WriteAllText(openCode,sharedJson);
        await Click("场景工作台");
        await Click("预览 OpenCode");
        await Click("确认应用");
        await Wait(()=>Action("恢复点")!=null,"OpenCode application failed");
        Check(File.ReadAllText(openCode)==sharedJson.Replace("gpt-4","gpt-5"),"OpenCode application retains verified provider");
        await Click("恢复点");
        await Click("预览恢复");
        await Click("确认恢复");
        await Wait(()=>Shows("恢复完成"),"OpenCode restore failed");
        Check(File.ReadAllText(openCode)==sharedJson,"OpenCode recovery preserves other clients");

        await Click("返回项目");
        var claude=Path.Combine(Directory.CreateDirectory(Path.Combine(first,".claude")).FullName,"settings.local.json");
        File.WriteAllText(claude,"{\"permissions\":{}}");
        File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),Path.Combine(bin,"claude.exe"));
        await Click("添加项目");
        await Click("Claude Code");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=first;
        await Click("保存项目");
        await Wait(()=>Action("继续项目")!=null,"Claude project not saved");
        await Click("场景工作台");
        await Click("取消导入");
        await Click("按项目预览");
        await Click("预览变更");
        await Click("确认应用");
        await Wait(()=>Action("恢复点")!=null,"Claude model not applied");
        Check(File.ReadAllText(claude)=="{\"permissions\":{},\"model\":\"opus\"}","Claude Code writes only its model");
        await Click("恢复点");
        await Click("预览恢复");
        File.WriteAllText(claude,"{\"model\":\"opus\",\"permissions\":{\"allow\":[]}}");
        await Click("确认恢复");
        await Wait(()=>Shows("恢复未完成"),"stale Claude restore accepted");
        await Click("确认恢复");
        await Wait(()=>Shows("恢复完成"),"Claude restore not rechecked");
        Check(File.ReadAllText(claude)=="{\"permissions\":{\"allow\":[]}}", "Claude restore removes only the inserted key after an external reorder");

        home.Close();
        var projectFile=Path.Combine(vault,"projects.dat");
        var index=Desk.Load<System.Text.Json.Nodes.JsonObject>(projectFile);
        var projectId=index["Items"]![0]!["Id"]!.ToString();
        var oldPoints=Enumerable.Range(0,21).Select(n=>new {
            Operation=Guid.NewGuid(),Client="claude",Path=claude,Before="sonnet",Desired=n is 18 or 20?"haiku":"opus",Complete=n!=20
        }).ToArray();
        index["Private"]![projectId]!["scope.points.v1"]=System.Text.Json.JsonSerializer.SerializeToNode(oldPoints);
        Desk.Save(projectFile,index);
        home=openHome();
        await Preview();
        await Click("确认应用");
        await Click("继续恢复");
        Check(Find<Button>(home).Count(b=>b.IsVisible && b.Content as string=="预览恢复")==21 && Shows("旧版记录"),
            "retain twenty complete points and the interrupted legacy point");
        await Click("预览恢复");
        Check(Shows("手动冲突") && Action("保留外部值")!=null && File.ReadAllText(claude).Contains("opus"),
            "old journal with a differing value remains a manual conflict after rotation");
        await Click("保留外部值");
        await Click("返回项目");
        await Click("恢复点");
        await Click("预览恢复");
        Check(Shows("移除新增字段"),"most recent operation stays recoverable after legacy cleanup");
        await Click("取消");

        // Preview the oldest completed point just before the next write would rotate it out.
        Button[] Previews()=>Find<Button>(home).Where(b=>b.IsVisible && b.Content as string=="预览恢复").ToArray();
        Previews().Last().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>Shows("手动冲突"),"external edit on completed point was not detected");
        await Click("取消");
        home.Close();
        home=openHome();
        const string external="{\"permissions\":{\"allow\":[]},\"model\":\"opus\"}";
        Check(File.ReadAllText(claude)==external && File.ReadAllLines(reports).Length==1,
            "cancelled conflict preview leaves the client and launches untouched");
        File.WriteAllText(claude,"{\"permissions\":{\"allow\":[]}}");
        await Preview();
        await Click("确认应用");
        await Wait(()=>Action("继续恢复")!=null || Action("恢复点")!=null,"recovery history missing after rotation");
        Check(Action("继续恢复")!=null,"cancelled preview conflict survives restart and rotation");
        await Click("继续恢复");
        Check(Previews().Length==21,"pending conflict is retained in addition to twenty completed points");
        await Click("预览恢复");
        Check(Shows("手动冲突") && Action("保留外部值")!=null,"reopened conflict remains actionable");
        await Click("保留外部值");
        await Wait(()=>Shows("已保留外部值"),"preview conflict not resolved");
        await Click("返回项目");
        home.Close();
        home=openHome();
        await Click("恢复点");
        Check(Previews().Length==20 && !Shows("已处理") && File.ReadAllText(claude)==external,
            "user resolution releases the oldest point for rotation and keeps the external value");
    }
}
