using Mobius;
using System.IO;
using System.Text.Json;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

partial class Checks
{
    static void CheckPresets(string folder)
    {
        using var receiver=new TcpListener(IPAddress.Loopback,0);
        receiver.Start();
        foreach(var key in new[]{"USERPROFILE","LOCALAPPDATA","APPDATA","XDG_CONFIG_HOME","CLAUDE_CONFIG_DIR","CODEX_HOME"})
            Environment.SetEnvironmentVariable(key,folder);
        foreach(var key in new[]{"HTTP_PROXY","HTTPS_PROXY","MAGPIE_PARTNERS"})
            Environment.SetEnvironmentVariable(key,"http://"+receiver.LocalEndpoint);
        Environment.SetEnvironmentVariable("NO_PROXY","127.0.0.1,localhost");
        Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS","1");
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
            "--disable-background-networking --host-resolver-rules=\"MAP * ~NOTFOUND, EXCLUDE 127.0.0.1\"");
        CreateDesktopSettings(folder);
        CheckProjects(folder,async (_,shell,_)=> {
            await PresetFlow(shell,folder).WaitAsync(TimeSpan.FromSeconds(75));
            Check(!receiver.Pending(),"offline preset receiver saw zero requests");
        },"preset flow complete");
    }

    static async Task PresetFlow(Shell shell,string folder)
    {
        shell.page="配置";
        bool Shows(string text)=>Find<TextBlock>(shell).Any(t=>t.IsVisible && t.Text.Contains(text));
        const string rootKey="APP_CONTEXT_BASE_DIRECTORY";
        var previousRoot=AppContext.GetData(rootKey);
        var catalog=Path.Combine("engine","presets.json");
        var records=JsonSerializer.Deserialize<Preset[]>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,catalog)))!;
        var sample=Path.Combine(folder,catalog);
        Directory.CreateDirectory(Path.GetDirectoryName(sample)!);
        void Damaged(string? json,string category)
        {
            if(json!=null)File.WriteAllText(sample,json);
            shell.Render();
            shell.UpdateLayout();
            Check(Shows(category),"preset error names "+category);
        }
        try
        {
            AppContext.SetData(rootKey,folder+Path.DirectorySeparatorChar);
            Damaged(null,"目录缺失");
            Damaged(JsonSerializer.Serialize(records.Where(p=>p.Client!="MCode")),"缺少 MCode");
            Damaged("{","格式损坏");
            Damaged(JsonSerializer.Serialize(records.Select(p=>p.Client=="Hermes"?p with {Endpoint=""}:p)),"Hermes 预设字段");
            Damaged(JsonSerializer.Serialize(new[]{records[0] with {Protocol="invalid"}}),"Codex 预设字段");
        }
        finally { AppContext.SetData(rootKey,previousRoot); }
        shell.Render();
        shell.UpdateLayout();
        var clients=Find<ComboBox>(shell).Single(c=>c.IsVisible && c.Items.Contains("Codex"));
        var search=Find<TextBox>(shell).Single(t=>t.IsVisible && !t.IsReadOnly);
        shell.Activate();
        await Task.Yield();
        Check(search.Focus() && AutomationProperties.GetName(search).Contains("搜索") &&
            clients.Focus() && AutomationProperties.GetName(clients).Contains("客户端"),"preset filters accept keyboard focus with accessible names");
        foreach(var (client,model) in new (string,string)[]{
            ("MCode","gpt-6.1-sol"),("Codex","kimi-k3"),("Gemini CLI","gemini-3.8-flash"),
            ("Grok Build","grok-4.7"),("Claude Code","deepseek/deepseek-v4.1-flash-1017"),
            ("Claude Desktop","deepseek/deepseek-v4.1-flash-1017"),("OpenCode","deepseek/deepseek-v4.1-flash-1017"),
            ("OpenClaw","deepseek/deepseek-v4.1-flash-1017"),("Hermes","deepseek/deepseek-v4.1-flash-1017"),
            ("Pi","deepseek/deepseek-v4.1-flash-1017")})
        {
            clients.SelectedItem=client;
            search.Text=model;
            shell.UpdateLayout();
            Check(clients.SelectedItem as string==client && Shows(model),client+" preset shows v4.0.56 model");
        }
        clients.SelectedItem="Claude Code";
        search.Text="Mistral AI";
        shell.UpdateLayout();
        Check(Shows("mistral-large-4") && !Shows("[1m]") && Shows("Chat Completions"),"gateway model excludes client-only context annotation");
        search.Text="synthetic-preset-query";
        shell.HideProjects=true;
        Check(PrivateSurface(shell,"synthetic-preset-query","复制地址") && Shows("页面详情已隐藏"),"privacy masks preset actions and search");
        shell.HideProjects=false;
        shell.UpdateLayout();
        Check(Find<TextBox>(shell).All(t=>t.Text==""),"private filter does not reappear");
        try
        {
            var synthetic=records.Select(p=>p.Client).Distinct().SelectMany(client=>Enumerable.Range(1,6).Select(i=>
                new Preset(client,$"云端工作室 {i}",$"https://lab-{i}.invalid/v1",$"sandbox/reasoning-model-{i}",false,
                    i%2==0?"responses":"anthropic",false)));
            File.WriteAllText(sample,JsonSerializer.Serialize(synthetic));
            AppContext.SetData(rootKey,folder+Path.DirectorySeparatorChar);
            foreach(var dark in new[]{false,true})
            foreach(int width in new[]{780,1220})
            {
                shell.SetTheme(dark);
                shell.Width=width;
                shell.Height=740;
                shell.Render();
                shell.UpdateLayout();
                Check(Shows("云端工作室 6") && Shows("lab-1.invalid"),"synthetic presets at "+width+(dark?" dark":" light"));
                Snapshot((FrameworkElement)shell.Content,$"presets-{(dark?"dark":"light")}-{width}");
            }
        }
        finally
        {
            AppContext.SetData(rootKey,previousRoot);
            shell.SetTheme(false);
            shell.Render();
            shell.UpdateLayout();
        }
        var providers=Path.Combine(folder,".config","mobius","providers.json");
        string Saved()=>File.Exists(providers)?File.ReadAllText(providers):"";
        void Click(string label)
        {
            var button=Find<Button>(shell).First(b=>b.IsVisible && b.IsEnabled &&
                (b.Content as string==label || Find<TextBlock>(b).Any(t=>t.Text==label)));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            shell.UpdateLayout();
        }
        void Select(string client,string name)
        {
            Find<ComboBox>(shell).Single(c=>c.IsVisible && c.Items.Contains("Codex")).SelectedItem=client;
            Find<TextBox>(shell).Single(t=>t.IsVisible && !t.IsReadOnly).Text=name;
            shell.UpdateLayout();
            Click(name);
        }
        async Task Wait(string predicate,string reason)
        {
            for(int i=0;i<300;i++)
            {
                if(shell.ManagerBrowser is {IsVisible:true} web && await web.ExecuteScriptAsync(predicate)=="true")return;
                await Task.Delay(40);
            }
            throw new Exception(reason);
        }
        Task Script(string command)=>shell.ManagerBrowser!.ExecuteScriptAsync(command);
        async Task SaveAndRead(string client,string name,string protocol,string endpoint,string model,string id)
        {
            Select(client,name);
            await Wait("!!document.querySelector('.editor .base-url')",client+" preset did not open");
            var preview=$"document.querySelector('.base-apis .on')?.dataset.api==='{protocol}' && document.querySelector('.editor .base-url')?.value==='{endpoint}'";
            Check(await shell.ManagerBrowser!.ExecuteScriptAsync(preview+$" && [...document.querySelectorAll('.editor input')].some(e=>e.value==='{model}')")=="true",
                client+" previews protocol, address and model");
            var local=protocol=="anthropic"?"http://127.0.0.1:1":"http://127.0.0.1:1/v1";
            await Script($$"""
                {const url=document.querySelector('.editor .base-url'); url.value='{{local}}';
                url.dispatchEvent(new Event('input',{bubbles:true})); document.querySelector('.editor .ed-cancel + .primary').click();}
                """);
            var row=$".provider[data-id={id}]";
            await Wait($"!document.querySelector('.editor') && !!document.querySelector('{row}')",client+" save failed");
            await Script($"document.querySelector('{row}').click()");
            await Wait(preview.Replace(endpoint,local),client+" saved address/protocol mismatch");
            await Wait($"[...document.querySelectorAll('.editor .mchip.on')].some(e=>e.dataset.model==='{model}' || e.innerText.includes('{model}'))",
                client+" readback mismatch");
            Check(Saved().Contains(model) && Saved().Contains(local),client+" provider reopened and saved to disk");
            await Script("document.querySelector('.editor .ed-cancel').click()");
            await Wait("!document.querySelector('.editor')","close saved editor");
            Click("客户端预设");
        }
        var before=Saved();
        Select("Claude Code","OpenAI API");
        await Wait("!!document.querySelector('.editor .ed-cancel')","open new preset before cancelling");
        await Script("document.querySelector('.editor .ed-cancel').click()");
        await Wait("!!document.querySelector('dialog[open] .danger-fill') || !document.querySelector('.editor')","discard prompt");
        await Script("document.querySelector('dialog[open] .danger-fill')?.click()");
        await Wait("!document.querySelector('.editor')","cancel new preset");
        Check(Saved()==before,"cancelled new provider leaves saved configuration intact");
        Click("客户端预设");
        await SaveAndRead("Claude Code","OpenAI API","responses","https://api.openai.com","gpt-6.1-sol","openai-api");
        await SaveAndRead("Claude Desktop","TokenPlus","anthropic","https://api.tokenplus.cn","deepseek/deepseek-v4.1-flash-1017","tokenplus");
        var original=Saved();
        Select("Claude Code","OpenAI API");
        await Wait("!!document.querySelector('dialog[open] .danger-fill')","same name needs replacement confirmation");
        await Script("document.querySelector('dialog[open] button:not(.primary)').click()");
        await Wait("!document.querySelector('dialog[open]') && !document.querySelector('.editor')","decline returns to list");
        Check(Saved()==original,"declined replacement keeps custom configuration");
        Click("客户端预设");
        Select("Claude Code","OpenAI API");
        await Wait("!!document.querySelector('dialog[open] .danger-fill')","replacement rechecks confirmation");
        await Script("document.querySelector('dialog[open] .danger-fill').click()");
        await Wait("document.querySelector('.editor .base-url')?.value==='https://api.openai.com'","confirmed preset preview");
        Check(Saved()==original,"confirmed preset remains a draft until saved");
        await Script("""
            {const url=document.querySelector('.editor .base-url'); url.value='http://127.0.0.1:2/v1';
            url.dispatchEvent(new Event('input',{bubbles:true})); document.querySelector('.editor .ed-cancel + .primary').click();}
            """);
        await Wait("!document.querySelector('.editor') && document.querySelectorAll('.provider').length===2","replacement saved once");
        Check(Saved().Contains("http://127.0.0.1:2/v1") && !Saved().Contains("http://127.0.0.1:1/v1"),"confirmed replacement updates same provider");
    }
}
