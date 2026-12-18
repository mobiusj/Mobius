using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

partial class Checks
{
    static async Task WorkspaceUI(string folder, Shell home, Func<Shell> reopen)
    {
        var config=Path.Combine(folder,".config","mobius");
        var plugins=Path.Combine(config,"plugins.json");
        const string fixture="mobius-offline-fixture";
        File.WriteAllText(plugins,"""{"plugins":[{"spec":"./mobius-offline-fixture","off":true,"autoUpdate":"off"}]}""");
        File.WriteAllText(Path.Combine(config,"library.json"),"""{"skillRouter":true,"skills":[{"name":"fixture-direct","router":"direct","agents":[]},{"name":"fixture-routed","agents":[]}]}""");
        foreach(var name in new[]{"fixture-direct","fixture-routed"})
        {
            var dir=Directory.CreateDirectory(Path.Combine(config,"library","skills",name));
            File.WriteAllText(Path.Combine(dir.FullName,"SKILL.md"),$"---\nname: {name}\ndescription: 示例文档整理\n---\n合成技能");
        }
        Desk.Save(Path.Combine(folder,"Mobius","Private","plugin-directory.dat"),false);
        home.Width=1220;
        home.Height=820;
        await home.StartWorkspace();
        await home.NavigateManager("plugins");
        var web=home.ManagerBrowser!;
        void CheckBrowserCorners()
        {
            var size=web.PointToScreen(new Point(web.ActualWidth,web.ActualHeight))-web.PointToScreen(new Point());
            int w=(int)Math.Round(size.X), h=(int)Math.Round(size.Y);
            var region=CreateRectRgn(0,0,0,0);
            try
            {
                bool Hit(int x,int y)=>PtInRegion(region,x,y);
                Check(GetWindowRgn(web.Handle,region)>0 && !Hit(1,1) && !Hit(w-2,1) && !Hit(1,h-2) && !Hit(w-2,h-2)
                    && Hit(w/2,2) && Hit(w/2,h-3) && Hit(2,h/2) && Hit(w-3,h/2),"rounded WebView corners and intact edges at "+home.Width);
            }
            finally { DeleteObject(region); }
        }
        async Task Wait(string condition, string description)
        {
            for(int i=0;i<100;i++)
            {
                if(await web.ExecuteScriptAsync(condition)=="true") {Check(true,description); return;}
                await Task.Delay(30);
            }
            throw new Exception(description);
        }
        async Task Click(string selector)
        {
            await Wait($"!!document.querySelector('{selector}')?.offsetWidth", "action available " + selector);
            await web.ExecuteScriptAsync($"document.querySelector('{selector}').focus();document.querySelector('{selector}').click()");
        }
        async Task NoKeyHints(string surface)
        {
            bool clean=await web.ExecuteScriptAsync("""
                (()=>{
                    const key=/\b(?:Ctrl|Shift|Alt|F5|Esc(?:ape)?|Enter)\b|热键|快捷键|回车|⌘|⇧/i;
                    return [...document.body.querySelectorAll('*')].every(el=>{
                        if (!el.getClientRects().length || el.closest('#panelKeyRow,textarea,code,pre,[contenteditable]')) return true;
                        return ![el.title,el.placeholder,...[...el.childNodes].filter(n=>n.nodeType===3).map(n=>n.data)]
                            .some(text=>text && key.test(text));
                    });
                })()
                """)=="true";
            Check(clean,surface+" omits keyboard labels and tooltips");
        }
        async Task Capture(string name)
        {
            await NoKeyHints(name);
            if(!Environment.GetCommandLineArgs().Contains("--screenshots"))return;
            home.UpdateLayout();
            await Task.Delay(400);
            using var file=File.Create($".build/workspace-{name}.png");
            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
        }
        await Click(".uf-sheet .bar button:not(.primary)");
        await Wait("!document.querySelector('.uf-sheet')?.offsetWidth", "completed initial feature selection");
        await Capture("plugins-light");
        CheckBrowserCorners();
        const string remove="#view-plugins .pm-row button.text.quiet:last-child";
        await Click(remove);
        await Wait("document.activeElement.matches('dialog[open] button:not(.primary)')","cancel has keyboard focus");
        await Capture("confirm-light");
        await Wait("parseFloat(getComputedStyle(document.querySelector('dialog[open]')).borderRadius)>=18 && parseFloat(getComputedStyle(document.body).borderRadius)>=18", "workspace and dialog use the desktop corner radius");
        await Click("dialog[open] button:not(.primary)");
        Check(File.ReadAllText(plugins).Contains(fixture),"cancel keeps installed plugin");
        await Wait("document.activeElement.matches('"+remove+"')","cancel returns focus to remove");
        await Click(remove);
        home.HideProjects=true;
        home.UpdateLayout();
        Check(!web.IsVisible && Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains("页面详情已隐藏")),"privacy covers open dialog");
        home.HideProjects=false;
        await home.NavigateManager("plugins");
        web=home.ManagerBrowser!;
        await Wait("!document.querySelector('dialog[open]') && !!document.querySelector('.pm-row')?.offsetWidth","reopen requires fresh confirmation");
        await Click(remove);
        await Click("dialog[open] button.primary");
        await Wait("!document.querySelector('#view-plugins .pm-row')", "local plugin removed");
        Check(!File.ReadAllText(plugins).Contains(fixture), "local removal saved");
        await home.NavigateManager("library");
        await Click("#view-library [data-seg=instructions]");
        await Wait("!!document.querySelector('.lib-sets .lib-cardhead .note')?.offsetWidth", "instructions format visible");
        await NoKeyHints("instructions");
        await web.ExecuteScriptAsync("""
            (()=>{
                const fixture=document.createElement('div');
                fixture.id='hint-check';
                fixture.innerHTML='<div class="lib-pickbar"><span class="lib-pickn none">选择要分配的技能</span></div>'+
                    '<div class="lib-pickbar lib-mempickbar"><span class="lib-pickn none">Shift-click picks a range</span></div>'+
                    '<div class="markdown">Ctrl+K</div><textarea>Esc</textarea><div class="mk-card">Enter</div>'+
                    '<div class="row-menu"><span class="rm-key">Alt+Shift+↑</span></div>'+
                    '<button title="按住拖动调整位置 · Alt+↑/↓ 移动" aria-keyshortcuts="Alt+ArrowUp">排序</button>';
                document.querySelector('#view-library').append(fixture);
            })()
            """);
        Check(await web.ExecuteScriptAsync("""
            (()=>{
                const fixture=document.querySelector('#hint-check');
                const [normal,memory]=fixture.querySelectorAll('.lib-pickn');
                const sort=fixture.querySelector('button');
                const kept=normal.offsetWidth>0 && !memory.offsetWidth && fixture.querySelector('.markdown').textContent==='Ctrl+K' &&
                    fixture.querySelector('textarea').value==='Esc' && fixture.querySelector('.mk-card').textContent==='Enter' &&
                    !fixture.querySelector('.rm-key').offsetWidth && sort.title==='按住拖动调整位置' && sort.getAttribute('aria-keyshortcuts')==='Alt+ArrowUp';
                fixture.remove();
                return kept;
            })()
            """)=="true","bulk instructions, editable text, third-party content and accessibility metadata stay intact");
        await Click("#view-library [data-seg=mcp]");
        await Wait("!!document.querySelector('.mk[data-market=mcp] .mk-card:not(.mk-skel)')", "MCP cards available");
        await web.ExecuteScriptAsync("document.querySelector('.mk[data-market=mcp]').scrollIntoView()");
        await Capture("mcp-recommendations");
        await Click("#view-library [data-seg=skills]");
        await Wait("document.querySelectorAll('#view-library .lib-skillmore').length===1", "one advanced section on Skills");
        await Capture("skills-light");
        await web.ExecuteScriptAsync("document.querySelector('.mk[data-market=skills]').scrollIntoView()");
        await Capture("skills-recommendations");
        await Click(".lib-skillroute");
        await Click(".lib-routemenu button:last-child");
        await Wait("document.body.innerText.includes('fixture-direct') && !document.body.innerText.includes('fixture-routed')", "only direct skills");
        await Click(".lib-skillroute");
        await Click(".lib-routemenu button:nth-of-type(2)");
        await Wait("!document.body.innerText.includes('fixture-direct') && document.body.innerText.includes('fixture-routed')", "only routed skills");
        await home.NavigateManager("masking");
        await Capture("masking-light");
        await Click("#maskCard .msk-also button");
        await Click(".mask-try-in");
        await web.ExecuteScriptAsync("(()=>{const area=document.querySelector('.mask-try-in');area.value='OPENAI_API_KEY=sk-proj-'+ 'x9DkG4Zq'.repeat(6);area.dispatchEvent(new Event('input'))})()");

        await Wait("!!document.querySelector('.mask-try-text mark') && !document.querySelector('.mask-try-text').textContent.includes('x9DkG4Zq')", "native masking preview replaces synthetic credential");
        home.HideProjects=true;
        home.HideProjects=false;
        await home.NavigateManager("settings");
        web=home.ManagerBrowser!;
        await Click("#setTab-privacy");
        await Wait("document.querySelector('.mask-try-in')?.value==='' && !document.body.innerText.includes('x9DkG4Zq')", "private preview discarded on reopen");
        void Desktop(string label)
        {
            home.UpdateLayout();
            Find<Button>(home).First(b=>b.IsVisible && (b.Content as string==label || AutomationProperties.GetName(b)==label))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        await Capture("settings-light");
        Check(await web.ExecuteScriptAsync("performance.getEntriesByType('resource').every(r=>!/^https?:/.test(r.name) || new URL(r.name).origin===location.origin)")=="true", "offline settings resources remain local");
        await home.NavigateManager("plugins");
        Desktop("设置");
        Desktop("深色");
        Desktop("返回插件");
        for(int i=0;i<120 && !web.IsVisible;i++)await Task.Delay(20);
        Check(web.IsVisible && home.page=="插件", "desktop settings returns to the embedded plugin list");
        home.Width=780;
        home.Height=670;
        await Capture("plugins-dark");
        await Wait("getComputedStyle(document.documentElement).colorScheme==='dark'", "embedded view follows explicit desktop appearance");
        await Wait("!!document.querySelector('.pm-none') && !document.body.innerText.includes('mobius-offline-fixture')", "removed plugin stays absent after reopening");
        await home.NavigateManager("masking");
        await Capture("masking-dark");
        await home.NavigateManager("library");
        await Wait("!!document.querySelector('#view-library .lib-skillroute')?.offsetWidth", "narrow library restores Skills");
        await Capture("skills-dark");
        CheckBrowserCorners();
        await Wait("performance.getEntriesByType('resource').every(r=>!/^https?:/.test(r.name) || new URL(r.name).origin===location.origin)","offline plugins, masking and skills use local assets");
        await home.NavigateManager("plugins");
        var core=web.CoreWebView2;
        bool injected=false;
        core.WebResourceRequested+=(_,args)=> {
            if(new Uri(args.Request.Uri).AbsolutePath!="/api/plugins")return;
            injected=true;
            var body=new MemoryStream(System.Text.Encoding.UTF8.GetBytes("""{"error":"fixture-debug 127.0.0.1 C:/fixture-private"}"""));
            args.Response=core.Environment.CreateWebResourceResponse(body,503,"Unavailable","Content-Type: application/json");
        };
        await web.ExecuteScriptAsync("void window.loadPlugins()");
        await Capture("error-dark");
        await Wait("document.body.innerText.includes('读取插件失败') && !/fixture-debug|127[.]0[.]0[.]1|fixture-private/.test(document.body.innerText)","failed plugin load hides local diagnostics");
        Check(injected,"plugin error injected at browser boundary");
        Desktop("刷新");
        for(int i=0;i<160 && (home.ManagerBrowser==web || home.ManagerBrowser?.IsVisible!=true);i++)await Task.Delay(50);
        web=home.ManagerBrowser!;
        await Wait("!!document.querySelector('#view-plugins .pm-none')?.offsetWidth && !document.body.innerText.includes('读取插件失败')","refresh reopens installed plugins after failure");
    }
}
