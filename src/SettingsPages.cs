namespace Mobius;

record Preset(string Client,string Name,string Endpoint,string Model,bool Official,string Protocol,bool RequiresLogin);

public partial class Shell
{
    string selectedClient="Codex", presetFilter="";
    int presetOffset;
    static readonly string[] PresetClients=["Codex","Claude Code","Claude Desktop","Gemini CLI","Grok Build",
        "OpenCode","OpenClaw","Hermes","Pi","MCode"];

    static (Preset[] Rows,string? Error) ReadPresets()
    {
        var file=Path.Combine(AppContext.BaseDirectory,"engine","presets.json");
        if(!File.Exists(file))return ([],"预设目录缺失，请完整解压。");
        try
        {
            var rows=JsonSerializer.Deserialize<Preset[]>(File.ReadAllBytes(file));
            if(rows==null)return ([],"预设目录格式损坏，请重新安装。");
            var found=new HashSet<string>();
            foreach(var row in rows)
            {
                if(row==null || !PresetClients.Contains(row.Client))return ([],"预设客户端类别异常，请重新安装。");
                if(string.IsNullOrWhiteSpace(row.Name) || row.Model==null || row.Endpoint==null ||
                    (!row.Official && !row.RequiresLogin && row.Protocol!="manual" &&
                     (!Uri.TryCreate(row.Endpoint,UriKind.Absolute,out var url) || url.UserInfo!="" || url.Query!="" ||
                      url.Fragment!="" || !(url.Scheme=="https" || (url.Scheme=="http" && url.IsLoopback)))) ||
                    row.Protocol is not ("responses" or "openai" or "anthropic" or "gemini" or "manual"))
                    return ([],row.Client+" 预设字段损坏，请重新安装。");
                found.Add(row.Client);
            }
            var missing=PresetClients.Except(found).ToArray();
            if(missing.Length>0)return ([],"缺少 "+string.Join("、",missing)+" 预设，请重新安装。");
            return (rows,null);
        }
        catch(JsonException) {return ([],"预设目录格式损坏，请重新安装。");}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {return ([],"预设目录读取失败，请检查文件权限。");}
    }

    void ConfigPage()
    {
        var header=Card("供应商预设",Btn("添加供应商",()=>ChooseProvider(""),"primary"));
        var (list,error)=ReadPresets();
        if(error!=null)
        {
            header.Children.Add(Txt(error));
            return;
        }
        var count=Txt("",12,"Muted");
        var catalog=header;
        var client=Picker(list.Select(p=>p.Client).Distinct().Prepend("全部客户端"),selectedClient);
        client.Width=165;
        client.Margin=new Thickness(12,0,0,0);
        var search=new TextBox { Text=presetFilter,MinHeight=35,VerticalContentAlignment=VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(search,"搜索供应商、接口或模型");
        System.Windows.Automation.AutomationProperties.SetName(client,"选择预设客户端");
        var bar=Pair(search,client);
        bar.Margin=new Thickness(0,4,0,8);
        var label=Txt("搜索供应商、接口或模型",12,"Muted");
        label.Margin=new Thickness(0,11,0,0);
        catalog.Children.Add(Pair(label,count));
        catalog.Children.Add(bar);
        var rows=Stack();
        catalog.Children.Add(rows);
        void Draw()
        {
            var filtered=list.Where(p=>(selectedClient=="全部客户端" || p.Client==selectedClient) &&
                $"{p.Name} {p.Model} {p.Endpoint}".Contains(presetFilter,StringComparison.OrdinalIgnoreCase)).ToArray();
            count.Text=$"{filtered.Length:N0} 条 · 全部 {list.Length:N0} 条";
            rows.Children.Clear();
            foreach(var preset in filtered.Skip(presetOffset).Take(10))
            {
                var options=Row();
                if(preset.Endpoint.Length>0) options.Children.Add(Btn("复制地址",()=> {
                    try { Clipboard.SetText(preset.Endpoint); Notify("接口地址已复制"); }
                    catch(System.Runtime.InteropServices.COMException) { Notify("剪贴板正忙，请重试。"); }
                },"link"));
                var protocol=preset.Protocol switch {
                    "openai"=>"Chat Completions", "responses"=>"Responses", "anthropic"=>"Anthropic Messages",
                    "gemini"=>"Gemini", _=>"手动配置"
                };
                var detail=string.Join("   ·   ",new[]{preset.Client,protocol,preset.Model,preset.Endpoint}.Where(t=>t.Length>0));
                var lines=Stack(Txt(preset.Name,13,"Ink",true),Txt(detail,11.5,"Muted"));
                var entry=Clickable(Pair(WithIcon(preset.Official?Azure:Sky,"\uE8D7",lines),Glyph("\uE76C",11,"Muted")),
                    $"{preset.Name} · {detail}",()=>ChooseProvider(preset.Name,preset),8);
                entry.Background=Brushes.Transparent;
                entry.BorderThickness=new Thickness(0);
                rows.Children.Add(Pair(entry,options));
            }
            if(filtered.Length==0) rows.Children.Add(Txt("没有匹配的预设。",13,"Muted"));
            if(filtered.Length<=10)return;
            var back=Btn("上一页",()=>{presetOffset-=10;Draw();scroll.ScrollToTop();},"link");
            var next=Btn("下一页",()=>{presetOffset+=10;Draw();scroll.ScrollToTop();},"link");
            back.IsEnabled=presetOffset>0;
            next.IsEnabled=presetOffset+10<filtered.Length;
            rows.Children.Add(Pair(Txt($"第 {presetOffset/10+1} / {(filtered.Length+9)/10} 页",12,"Muted"),Row(back,next)));
        }
        client.SelectionChanged+=(_,_)=> { selectedClient=(string)client.SelectedItem;presetOffset=0;Draw(); };
        search.TextChanged+=(_,_)=> { presetFilter=search.Text.Trim();presetOffset=0;Draw(); };
        Draw();
    }

    async void ChooseProvider(string name,Preset? preset=null)
    {
        try
        {
            await NavigateManager("providers");
            var query=JsonSerializer.Serialize(name.Replace(" Official",""));
            var payload=JsonSerializer.Serialize(preset);
            var request=generation;
            for(int i=0;i<40 && page=="供应商";i++)
            {
                if(request!=generation)return;
                string state=await browser!.ExecuteScriptAsync(@"(()=>{
                    if(typeof providers==='undefined'||!providers||providers.last||view!=='providers')return false;
                    if(editing!==null||importing||importingApps)return 'busy';
                    if(!adding)document.querySelector('#addProvider')?.click();
                    const preset="+payload+@";
                    if(preset && window.mobiusPreset(preset)) return true;
                    const input=document.querySelector('#addSheet input.find');
                    if(!input)return false;
                    input.value="+query+@";input.dispatchEvent(new Event('input',{bubbles:true}));
                    input.focus();return true;
                })()");
                if(state=="true")return;
                if(state=="\"busy\"") { Notify("请先保存或取消正在编辑的供应商，再选择预设。");return; }
                await Task.Delay(125);
            }
            if(page=="供应商") Notify("请在供应商页选择添加并搜索预设。");
        }
        catch (Exception) { Notify("供应商页面暂时不可用，请刷新后重试。"); }
    }

    async void ManageSubscription(string provider)
    {
        try
        {
            await NavigateManager("providers");
            var current=generation;
            var id=JsonSerializer.Serialize(provider);
            for(int i=0;i<60 && page=="供应商" && generation==current;i++)
            {
                var result=await browser!.ExecuteScriptAsync(@"(()=>{
                    if(!providers || view!=='providers') return false;
                    if(editing!==null || importing || importingApps) return 'busy';
                    const entry=providers.providers.find(p=>p.id==="+id+@");
                    if(!entry) return false;
                    reEdit(entry.id);
                    return true;
                })()");
                if(result=="true")return;
                if(result=="\"busy\"") { Notify("请先完成当前编辑。"); return; }
                await Task.Delay(100);
            }
            if(current==generation) Notify("请在供应商列表中选择对应订阅。");
        }
        catch(Exception) { Notify("暂时无法打开订阅，请刷新后重试。"); }
    }

    string? commandAccount;

    async void AccountsPage()
    {
        if(HideProjects)
        {
            Add(Block("账号与额度已隐藏",Txt("退出隐私模式后可查看订阅记录。"),Btn("返回总览",()=>Go("总览"),"link")));
            return;
        }
        var snapshot=data;
        var region=Stack();
        body.Children.Add(region);
        var busy=false;
        var revision=0;
        var selection=0;
        string? failure=null;
        FrameworkElement? monthly=null;
        void Draw()
        {
            region.Children.Clear();
            var accounts=snapshot.Subscriptions;
            if(commandAccount is {} reference)
            {
                var selected=(accounts??[]).Where(a=>reference.Length>0 && a.Reference==reference).Take(2).ToArray();
                if(selected.Length==1 && snapshot.AccountError.Length==0)
                {
                    var account=selected[0];
                    var state=account.Enabled?"已启用":"已停用";
                    region.Children.Add(Frame(Line($"所选账号 · {account.Name} · {account.Mask}",$"{account.Plan} · {state}",
                        Btn("管理此平台",()=>ManageSubscription(account.Provider),"link"))));
                }
                else region.Children.Add(Txt("账号已变化或标识待确认，请重新核对账号列表。",13,"Blue"));
            }
            var refreshQuota = IconButton("\uE72C", busy ? "正在刷新额度" : "刷新额度", () => _ = Refresh(true));
            refreshQuota.IsEnabled = !busy && snapshot.Port > 0;
            var actions = Row(Btn("月费记录", () => monthly?.BringIntoView(), "link"), refreshQuota,
                Btn("添加订阅", () => Go("订阅平台"), "primary"));
            var windows = Allowances(snapshot).ToArray();
            var status = failure ?? (busy ? "正在读取账号与额度" :
                (snapshot.Port == 0 ? "网关离线   ·   " : "") + $"{accounts?.Length ?? 0} 个账号   /   {windows.Length} 个额度窗口");
            var bar = Pair(Txt(status, 13, failure == null ? "Muted" : Rose.Ink), actions);
            bar.Margin = Gap();
            region.Children.Add(bar);
            void Select(Allowance allowance)
            {
                selection++;
                selectedAllowance = allowance.Key;
                commandAccount = null;
                Draw();
                scroll.ScrollToHome();
            }
            var ledger = busy ? null : ObserveWallet(snapshot);
            DrawAllowances(snapshot, region, windows, ledger, busy, Select);
            if((!PreviewData || IsolatedDirectory!=null) && !busy && monthly==null)
            {
                monthly=Wallet(snapshot);
                body.Children.Add(monthly);
            }
        }
        void ApplyRead(Report cached)
        {
            snapshot.Subscriptions=cached.Subscriptions;
            snapshot.Quotas=cached.Quotas;
            snapshot.AccountError=cached.AccountError;
            snapshot.QuotaError=cached.QuotaError;
            var errors=new[]{cached.AccountError,cached.QuotaError}.Where(s=>s.Length>0).Distinct().ToArray();
            failure=errors.Length>0?"读取失败 · "+string.Join(" / ",errors):null;
            Draw();
        }
        async Task Refresh(bool force)
        {
            if(busy)return;
            busy=true;
            ++revision;
            var selected = selection;
            if(monthly!=null)body.Children.Remove(monthly);
            monthly=null;
            failure=null;
            Draw();
            var cached=new Report {Port=snapshot.Port};
            await cached.LoadSubscriptions(force);
            busy=false;
            if(snapshot!=data || page!="账号" || region.Parent==null || HideProjects)return;
            // A refresh covers every account. Never replace a newly selected window
            // with a partial reply containing only the previous account.
            if(selected!=selection && cached.AccountError.Length==0 && cached.QuotaError.Length==0 &&
                !Allowances(cached).Any(a=>a.Key==selectedAllowance && a.Unique && a.Owner!=null))
            {
                failure="刷新结果缺少当前窗口，请重新核对。";
                Draw();
                return;
            }
            ApplyRead(cached);
        }
        pollAccounts=async ()=> {
            if(busy || region.Parent==null)return;
            int requested=revision, selected=selection;
            var cached=new Report {Port=snapshot.Port};
            await cached.LoadSubscriptions();
            if(requested!=revision || selected!=selection || snapshot!=data || page!="账号" || region.Parent==null || HideProjects)return;
            bool sameErrors=cached.AccountError==snapshot.AccountError && cached.QuotaError==snapshot.QuotaError;
            bool sameAccounts=Enumerable.SequenceEqual(snapshot.Subscriptions??[],cached.Subscriptions??[]);
            if(sameAccounts && sameErrors && JsonSerializer.Serialize(snapshot.Quotas)==JsonSerializer.Serialize(cached.Quotas))return;
            if(!sameAccounts && monthly!=null)
            {
                body.Children.Remove(monthly);
                monthly=null;
            }
            ApplyRead(cached);
        };
        if(snapshot.Port>0 && snapshot.Subscriptions==null) await Refresh(false);
        else Draw();
    }
}
