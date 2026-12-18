using Mobius;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static async Task TemplateFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string label)=>Find<Button>(home).FirstOrDefault(b=>b.Content as string==label && b.IsVisible && b.IsEnabled);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<200;i++)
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
            await Wait(()=>Action(label)!=null,"missing template action: "+label);
            Fire(Action(label)!);
            home.UpdateLayout();
        }
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        Environment.SetEnvironmentVariable("PATH",bin);
        var library=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName,"library.json");
        var template=Path.Combine(folder,"workspace.mobius");
        var old=Path.Combine(folder,"old.mobius");
        var sample=new ShareTemplate(1,[new("子代理","guide",["codex"])],new());
        File.WriteAllBytes(old,JsonSerializer.SerializeToUtf8Bytes(sample));
        home.PickTemplate=()=>old;
        await Click("场景工作台");
        await Click("导入模板");
        await Wait(()=>Action("取消导入")!=null,"old template unavailable");
        Check(Shows("旧版") && Shows("仅作候选") && Shows("缺失") && Action("核对资源")==null,"v1 names are untrusted candidates, missing on blank machine");
        Check(Shows("缺少 Codex"),"missing client listed without launching a probe");
        await Click("取消导入");

        async Task Reject(string content,string reason)
        {
            File.WriteAllText(old,content);
            await Click("导入模板");
            await Wait(()=>Shows(reason) && Action("取消导入")==null,"missing rejection: "+reason);
        }
        var json=JsonSerializer.Serialize(sample);
        await Reject(JsonSerializer.Serialize(sample with {Resources=[sample.Resources[0],new("子代理","Guide",["codex"])]}),"重复资源");
        await Reject(json.Replace("\"Agents\":","\"Args\":[\"--install\"],\"Agents\":"),"陌生字段");
        await Reject(json.Replace("\"Version\":","\"Version\":1,\"Version\":"),"重复字段");
        await Reject(json.Replace("guide","setup.ps1"),"不安全");
        await Reject(json.Replace("guide","--command"),"不安全");
        await Reject(json.Replace("[\"codex\"]","[\"codex\",\"codex\"]"),"重复客户端");
        await Reject(JsonSerializer.Serialize(sample with {Version=3}),"版本不支持");
        await Reject(new string(' ',262145),"256 KiB");
        await Reject(JsonSerializer.Serialize(sample with {Resources=Enumerable.Repeat(sample.Resources[0],1001).ToArray()}),"1000 项");
        Check(!File.Exists(library),"malformed and excessive templates rejected without writes");

        const string prompt="Sample instructions";
        void Agent(string text,bool assigned=false)=>File.WriteAllText(library,JsonSerializer.Serialize(new {
            subagents=new[]{new {name="guide",description="Read",prompt=text,agents=assigned?new[]{"codex"}:Array.Empty<string>()}}
        }));
        Agent(prompt,true);
        var state=new DeskState(new(){["codex.model"]="gpt-5.1",["account"]="secret@example.invalid",["claude.model"]="sk-test"},
            [sample.Resources[0],new("MCP","sk-sample",["codex"]),new("技能","C:/personal",["claude"])],["codex"],"private");
        Check(Desk.Share(state).Version==2,"new exports include explicit v2 requirements");
        Desk.Save(Path.Combine(folder,"Mobius","Private","scenes.dat"),new[]{new Scene("Sample","C:/personal",DateTimeOffset.Now,state)});
        await Click("场景工作台");
        await Click("分享模板");
        await Click("取消分享");
        Check(!File.Exists(template),"cancel leaves template unwritten");
        await Click("分享模板");
        await Wait(()=>Action("保存模板")!=null,"missing export preview");
        home.Width=1220;
        home.SetTheme(false);
        home.UpdateLayout();
        Snapshot(home,"template-light-1220");
        var preview=Find<TextBox>(home).Single(t=>t.IsVisible && t.IsReadOnly).Text;
        await Click("保存模板");
        await Wait(()=>File.Exists(template) && Shows("已保存模板"),"export failed");
        string exported=File.ReadAllText(template);
        bool Clean(string content)=>!new[]{"personal","secret@","private","sk-",prompt,"--install",folder}.Any(s=>content.Contains(s,StringComparison.OrdinalIgnoreCase));
        Check(exported==preview && Clean(exported) && exported.Contains("gpt-5.1") && exported.Contains("guide") &&
            exported.Contains("Capabilities") && exported.Contains("Dependencies") && exported.Contains("Route") && exported.Contains("SHA256"),
            "exact reviewed template contains only portable requirements");

        await Reject(exported.Replace("local-choice","--install"),"依赖列表");
        var root=Directory.CreateDirectory(Path.Combine(folder,"sample-project")).FullName;
        var target=Path.Combine(root,".codex","agents","guide.toml");
        var report=Path.Combine(folder,"launches");
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",report);
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll","MobiusChecks.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name.EndsWith(".exe")?"codex.exe":name));
        File.Delete(library);
        home.Close();
        home=openHome();
        home.Width=780;
        home.PickTemplate=()=>template;
        await Click("添加项目");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Click("场景工作台");
        await Click("导入模板");
        await Wait(()=>Shows("缺失") && Shows("SHA-256") && Shows("Codex"),"blank receiver missing source/dependency summary");
        await Click("取消导入");
        const string package="@upstash/context7-mcp";
        void Context(string suffix)=>File.WriteAllText(library,JsonSerializer.Serialize(new {
            mcp=new[]{new {name="context7",command="npx",args=new[]{"-y",package+suffix},agents=new[]{"codex"}}}
        }));
        var shared=new DeskState(new(),[new("MCP","context7",["codex"])],["codex"],"");
        Desk.Save(Path.Combine(folder,"Mobius","Private","scenes.dat"),new[]{new Scene("Shared","",DateTimeOffset.Now,shared)});
        await Click("场景工作台");
        foreach(var suffix in new[]{"","@latest","@4.9.5"})
        {
            Context(suffix);
            await Click("分享模板");
            await Wait(()=>Action("保存模板")!=null,"Context7 export preview missing");
            var content=Find<TextBox>(home).Single(t=>t.IsVisible && t.IsReadOnly).Text;
            var source=JsonSerializer.Deserialize<ShareTemplate>(content)!.Requirements!.Sources.Single();
            Check(source.Source==package && source.Version==(suffix=="@4.9.5"?"4.9.5":"unknown") && Clean(content),
                "shared Context7 export preserves only an explicit version for "+package+suffix);
            await Click("取消分享");
            File.WriteAllText(old,content);
            home.PickTemplate=()=>old;
            await Click("导入模板");
            await Wait(()=>Action("取消导入")!=null,"Context7 template import failed");
            Check(Shows(suffix=="@4.9.5"?"本机 · "+package+"@4.9.5 · 配置已锁定":"本机 · "+package+suffix+" · 版本未锁定") &&
                Shows("实际版本待核实") && Action("核对来源")!=null && Action("验证首次任务")==null,
                "local package declaration is distinct from a verified runtime for "+package+suffix);
            await Click("取消导入");
        }
        var fixedTemplate=File.ReadAllText(old);
        await Reject(fixedTemplate.Replace("4.9.5","4.9.6"),"依赖列表");
        File.WriteAllText(old,fixedTemplate);
        Context("@latest");
        await Click("导入模板");
        await Wait(()=>Action("取消导入")!=null,"fixed Context7 import failed");
        Check(Shows("模板 · "+package+"@4.9.5") && Shows("版本未锁定") && Action("核对来源")==null && !File.Exists(report),
            "floating shared package cannot satisfy a fixed template requirement");
        Context("@4.9.5");
        await Click("复测此项");
        await Click("核对来源");
        await Wait(()=>Action("确认分配此项")!=null,"pinned source review missing");
        Check(Shows(package+"@4.9.5") && Shows("实际版本待核实"),"confirmation preserves the declared version and verification boundary");
        await Click("取消核对");
        await Click("取消导入");
        home.PickTemplate=()=>template;
        Agent("other");
        await Click("导入模板");
        await Wait(()=>Shows("同名异源"),"source collision not blocked");
        Check(Action("核对来源")==null && !File.Exists(report) && !File.Exists(target),"conflicting import cannot assign or start");
        Agent(prompt);
        await Click("复测此项");
        await Click("核对来源");
        await Wait(()=>Action("确认分配此项")!=null,"missing source review");
        Check(Shows(prompt) && Shows("停用 → 必需") && !File.Exists(target),"matching content despite client assignment differences requires local review");
        await Click("取消核对");
        await Click("核对来源");
        Agent("changed during review");
        await Click("确认分配此项");
        await Wait(()=>Shows("重新复测"),"stale trust accepted");
        Check(!File.Exists(target),"source change cancels pending confirmation");
        Agent(prompt);
        await Click("复测此项");
        await Click("核对来源");
        await Wait(()=>Action("确认分配此项")!=null,"missing refreshed review");
        var confirm=Action("确认分配此项")!;
        Fire(confirm);
        await Wait(()=>Shows("已回读"),"confirmed item not applied");
        var stamp=File.GetLastWriteTimeUtc(target);
        Fire(confirm);
        Check(File.ReadAllText(target).Contains(prompt) && !File.Exists(report) && stamp==File.GetLastWriteTimeUtc(target),"only project-local reviewed file applied once");

        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        var saved=File.ReadAllBytes(index);
        await Click("核对来源");
        await Click("确认分配此项");
        await Wait(()=>Action("验证首次任务")!=null,"repeat review failed");
        Check(saved.SequenceEqual(File.ReadAllBytes(index)),"repeat assignment does not create an empty undo point");
        await Click("分享当前项目");
        await Wait(()=>Action("保存模板")!=null,"project export missing");
        var projectPreview=Find<TextBox>(home).Single(t=>t.IsVisible && t.IsReadOnly).Text;
        Check(projectPreview.Contains("guide") && Clean(projectPreview),"project export includes local assignments without project contents");
        await Click("保存模板");
        await Wait(()=>Shows("文件已存在"),"existing template not protected");
        Check(File.ReadAllText(template)==exported,"previous template preserved");
        await Click("取消分享");
        await Click("验证首次任务");
        await Wait(()=>Shows("首条请求待验证") && File.Exists(report) && ProjectClient.Live(home.CurrentProject!)==null,
            "template did not reach actual Home launch and finish writing its report");
        Check(File.ReadAllLines(report).SequenceEqual([ProjectReport(root)]) && Action("验收任务")==null,"scripted client opened once in chosen project, task waits for evidence");
        await Click("人工核对");
        await Click("已收到完整回复");
        Check(Action("验收任务")==null && Shows("guide") && Shows("必需资源"),"template task needs proof of assigned agent use before acceptance");
        await Click("已核实本次使用");
        await Click("验收任务");
        await Click("确认完成");
        await Wait(()=>Shows("任务已完成") && Shows("人工核对资源 1 项"),"template task not accepted with manual evidence");
        await Click("数据权限");
        await Click("预览诊断");
        await Click("保存摘要");
        await Wait(()=>File.Exists(Path.Combine(folder,"summary.txt")),"diagnostic missing");
        Check(Clean(File.ReadAllText(Path.Combine(folder,"summary.txt"))),"template task diagnostic passes privacy scan");

        await Click("返回项目");
        await Click("任务要求");
        await Click("测试由失败转通过");
        await Click("保存要求");
        var settings=Path.Combine(root,".codex","config.toml");
        var configDir=Directory.CreateDirectory(Path.Combine(folder,".codex")).FullName;
        void SharedModel(string model)=>File.WriteAllText(Path.Combine(configDir,"config.toml"),"model='"+model+"'\n[projects.'"+root+"']\ntrust_level='trusted'\n");
        SharedModel("gpt-5");
        File.WriteAllText(settings,"model_reasoning_effort='high'\n");
        await Wait(()=>ProjectClient.Live(home.CurrentProject!)==null,"fixture still running");
        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime);
        await Click("继续项目");
        await Wait(()=>Shows("首条请求待验证"),"second template launch missing");
        var owner=home.CurrentProject!;
        var attempt=home.CurrentRequest(owner)!.Attempt;
        var id=Guid.NewGuid();
        var began=DateTimeOffset.UtcNow;
        var end=began.AddSeconds(1);
        var result=new TaskAssertion(Guid.NewGuid(),attempt,id,SessionSource.Native,Guid.NewGuid(),began,false);
        home.PublishSessionEvent(new(Guid.NewGuid(),attempt,id,SessionSource.Native,SessionStage.Started,began));
        home.PublishTaskAssertion(result);
        home.PublishSessionEvent(new(Guid.NewGuid(),attempt,id,SessionSource.Native,SessionStage.Returned,end,
            new(began,end,200,true,10,0,1,"OpenAI","gpt-5",false)));
        void Pass()=>home.PublishTaskAssertion(result with {Id=Guid.NewGuid(),Passed=true,At=end.AddSeconds(5)});
        Pass();
        Check(!Shows("任务已完成"),"test pass without required agent use cannot accept task");
        var revision=ProjectResource.Read().Single(r=>r.Name=="guide").Revision;
        var evidence=new SessionEvent(Guid.NewGuid(),attempt,id,SessionSource.Native,SessionStage.Tool,end.AddSeconds(1),
            ToolStarted:end,ToolName:"子代理:guide",ResourceRevision:revision);
        home.PublishSessionEvent(evidence with {ResourceRevision=new string('0',64)});
        Pass();
        Check(!Shows("任务已完成"),"unrelated revision cannot prove resource use");
        home.PublishSessionEvent(evidence with {Id=Guid.NewGuid(),ToolFailed=true});
        Pass();
        Check(!Shows("任务已完成") && Shows("使用失败") && Action("已核实本次使用")==null,"failed agent use cannot accept task");
        home.PublishSessionEvent(evidence with {Id=Guid.NewGuid(),At=end.AddSeconds(2)});
        Pass();
        await Wait(()=>Shows("任务已完成") && Shows("自动验收"),"matching agent result did not complete task");
        SharedModel("gpt-5.1");
        home.Render();
        home.UpdateLayout();
        Check(Action("查看 1 项变化")!=null && !Shows("项目设置无变化"),"inherited model changes when only the shared setting changes");
        await Click("查看 1 项变化");
        Check(Shows("模型设置已变更 · 当前 gpt-5.1"),"shared model identified for effort-only local settings");
        File.WriteAllText(settings,"model='gpt-5'\n");
        home.Render();
        home.UpdateLayout();
        Check(Shows("项目设置无变化"),"explicit local model overrides a changed shared model");
        File.WriteAllText(settings,"model='gpt-5.1'\n");
        home.Render();
        home.UpdateLayout();
        Check(Shows("模型设置已变更") && Shows("gpt-5.1"),"changed project model differs from verified response");
        await Click("项目资源");
        await Click("撤销上次分配");
        await Click("确认分配");
        await Wait(()=>Shows("已分配 0 项"),"resource change missing");
        await Click("返回项目");
        Check(Shows("项目资源已变更"),"removed assignment differs from successful environment");

        var skill=Directory.CreateDirectory(Path.Combine(folder,".agents","skills","lab-skill")).FullName;
        File.WriteAllText(Path.Combine(skill,"SKILL.md"),"---\nname: lab-skill\ndescription: Preview\n---\nDemo");
        File.WriteAllText(Path.Combine(skill,".env"),"OMIT_FIXTURE");
        var guide=Path.Combine(skill,"guide.md");
        File.WriteAllText(guide,"Lab guide");
        home.localRows=ResourceTransfer.Run("scan").Rows;
        await Click("场景工作台");
        home.SetTheme(true);
        await Click("补齐本机资源");
        await Click("一键导出");
        await Wait(()=>Shows("完整 ZIP") && Action("预览所选内容")==null,"explicit ZIP selection missing");
        var select=Find<CheckBox>(home).Single(t=>t.IsVisible && t.Content?.ToString()=="技能:lab-skill");
        Check(select.IsChecked==false,"full ZIP opt-in defaults off");
        select.IsChecked=true;
        await Click("预览所选内容");
        await Wait(()=>Action("保存完整 ZIP")!=null && Shows("SHA-256"),"ZIP bytes missing from preview");
        var zip=Path.Combine(folder,"resources.zip");
        await Click("取消导出");
        Check(!File.Exists(zip),"cancelled ZIP preview writes nothing");

        async Task PreviewPack()
        {
            await Click("一键导出");
            Find<CheckBox>(home).Single(t=>t.IsVisible && t.Content?.ToString()=="技能:lab-skill").IsChecked=true;
            await Click("预览所选内容");
        }
        async Task Risky(string name,string content,string label)
        {
            var path=Path.Combine(skill,name);
            File.WriteAllText(path,content);
            await PreviewPack();
            await Wait(()=>Shows("隐私风险") || Action("保存完整 ZIP")!=null,"risk check incomplete");
            Check(Shows("隐私风险") && Action("保存完整 ZIP")==null && !File.Exists(zip),label+" blocks complete archive");
            await Click("取消导出");
            File.Delete(path);
        }
        await Risky("settings.json","""{"nested":[{"password":"example"}]}""","JSON password");
        await Risky("settings.json","""{"api\u005fkey":"example"}""","escaped JSON field");
        await Risky("example.md","'access_token': 'example'","quoted field");
        await Risky(".netrc","machine demo","credentials file");
        await Risky("example.md","example@sample.invalid","email");
        await Risky("example.md","sk-test","key");
        await Risky("example.md","C:/personal/secret","private path");
        File.WriteAllText(Path.Combine(skill,"settings.json"),"""{"password":null,"env":{"API_KEY":""},"headers":{"Authorization":""}}""");
        File.WriteAllText(guide,"Lab guide");
        await PreviewPack();
        await Wait(()=>Action("保存完整 ZIP")!=null,"clean archive blocked");
        var files=Find<ComboBox>(home).Single(t=>t.IsVisible);
        files.SelectedItem="skills/lab-skill/guide.md";
        await Wait(()=>Find<TextBox>(home).Any(t=>t.IsVisible && t.Text=="Lab guide"),"attachment not previewable");
        Snapshot(home,"archive-dark-780");
        File.WriteAllText(guide,"new attachment");
        await Click("保存完整 ZIP");
        await Wait(()=>Shows("来源已变化"),"late source mutation undetected");
        Check(!File.Exists(zip),"ZIP source change invalidates reviewed snapshot");
        await Click("取消导出");
        await PreviewPack();
        await Wait(()=>Action("保存完整 ZIP")!=null,"re-preview blocked");
        var hash=Find<TextBlock>(home).Single(t=>t.IsVisible && t.Text.StartsWith("ZIP SHA-256 ")).Text;
        await Click("保存完整 ZIP");
        await Wait(()=>Shows("已导出") && File.Exists(zip),"ZIP save failed");
        using(var pack=System.IO.Compression.ZipFile.OpenRead(zip))
        {
            using var reader=new StreamReader(pack.GetEntry("skills/lab-skill/guide.md")!.Open());
            Check(pack.Entries.Count==4 && pack.GetEntry("skills/lab-skill/settings.json")!=null && reader.ReadToEnd()=="new attachment" && pack.GetEntry("skills/lab-skill/.env")==null &&
                hash.EndsWith(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(zip)))),
                "saved ZIP matches reviewed digest, only chosen skill and filtered attachments");
        }

        var before=File.ReadAllBytes(zip);
        await PreviewPack();
        await Click("保存完整 ZIP");
        await Wait(()=>Shows("文件已存在"),"existing destination not rejected");
        Check(before.SequenceEqual(File.ReadAllBytes(zip)),"existing archive preserved");
        await Click("取消导出");
        File.WriteAllBytes(Path.Combine(skill,"opaque.bin"),[0,255,41]);
        await PreviewPack();
        await Wait(()=>Shows("二进制附件") && Action("保存完整 ZIP")==null,"binary attachment lacks specific consent");
        await Click("允许包含二进制附件");
        Check(Action("保存完整 ZIP")!=null,"binary attachments require active opt-in");
        await Click("取消导出");
        using(var tooBig=File.Create(guide))tooBig.SetLength(8388609);
        await PreviewPack();
        await Wait(()=>Shows("8 MiB"),"size warning missing");
        Check(Action("保存完整 ZIP")==null && before.SequenceEqual(File.ReadAllBytes(zip)),"oversize source preserves prior destination");

        home.Close();
        home=openHome();
        Context("@latest");
        File.Copy(Path.Combine(bin,"codex.exe"),Path.Combine(bin,"node.exe"));
        var npm=Directory.CreateDirectory(Path.Combine(bin,"node_modules","npm","bin"));
        File.WriteAllText(Path.Combine(npm.FullName,"npm-cli.js"),"fixture");
        var events=Path.Combine(bin,"events");
        File.WriteAllText(events,"");
        home.Projects.SetPermission(owner,ProjectPermission.Install,true);
        home.Projects.SetPermission(owner,ProjectPermission.ExternalSend,true);
        await Click("验证工具");
        await Click("修复依赖");
        await Click("确认修复依赖");
        await Wait(()=>Shows("依赖已就绪"),"private Context7 install failed");
        await Click("返回项目");
        await Click("场景工作台");
        home.PickTemplate=()=>old;
        await Click("导入模板");
        await Wait(()=>Action("取消导入")!=null,"private Context7 import missing");
        Check(Shows("专用副本已核实 · 4.9.5") && Shows("@latest · 版本未锁定") && Action("核对来源")!=null,
            "verified Codex copy satisfies fixed requirement separately from the floating command");
        var entry=Directory.EnumerateFiles(Path.Combine(folder,"Mobius","Private","Tools"),"index.js",SearchOption.AllDirectories).Single();
        var original=File.ReadAllBytes(entry);
        var beforeCopy=File.ReadAllBytes(index);
        await Click("核对来源");
        await Wait(()=>Action("确认分配此项")!=null,"copy source review missing");
        File.WriteAllText(entry,"changed");
        await Click("确认分配此项");
        await Wait(()=>Action("复测此项")!=null,"stale copy confirmation did not settle");
        Check(Action("验证首次任务")==null && !Shows("专用副本已核实") && beforeCopy.SequenceEqual(File.ReadAllBytes(index)),
            "changed private copy invalidates the pending review before assignment");
        File.WriteAllBytes(entry,original);
        await Click("复测此项");
        await Click("核对来源");
        await Click("确认分配此项");
        await Wait(()=>Action("验证首次任务")!=null,"verified copy assignment failed");
        await Click("分享当前项目");
        await Wait(()=>Action("保存模板")!=null,"copy export preview missing");
        var copyPreview=Find<TextBox>(home).Single(t=>t.IsVisible && t.IsReadOnly).Text;
        Check(JsonSerializer.Deserialize<ShareTemplate>(copyPreview)!.Requirements!.Sources.Single().Version=="4.9.5" && Clean(copyPreview),
            "project export records the verified private package version");
        await Click("取消分享");
        File.WriteAllText(entry,"changed");
        await Click("验证首次任务");
        await Wait(()=>Shows("请重新核对来源"),"invalidated copy still granted access to first task");
        await Click("复测此项");
        await Wait(()=>Action("复测此项")!=null,"changed copy recheck missing");
        Check(!Shows("专用副本已核实") && Action("核对来源")==null && Action("验证首次任务")==null && File.ReadAllLines(events) is ["install"],
            "changed copy loses verification and approval without launching the client");
    }
}
