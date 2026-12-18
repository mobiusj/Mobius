namespace Mobius;

public partial class Shell
{
    Border? pluginConsent;
    bool directoryAllowed;
    string DirectoryPreference => Path.Combine(Vault,"plugin-directory.dat");

    void ShowPluginConsent()
    {
        if(page!="插件" || HideProjects)return;
        bool remember=false;
        try
        {
            if(File.Exists(DirectoryPreference))remember=Desk.Load<bool>(DirectoryPreference);
        }
        catch(Exception){Notify("未能读取在线目录授权，已暂停访问。");}
        RenderPluginConsent(remember,remember);
    }

    void RenderPluginConsent(bool allowed,bool remember)
    {
        if(pluginConsent!=null)workspace.Children.Remove(pluginConsent);
        pluginConsent=null;
        if(page!="插件" || HideProjects || browser==null)return;
        var title=remember?(allowed?"在线插件目录 · 一直允许":"在线插件目录 · 本页已暂停"):allowed?"在线插件目录 · 离页后关闭":"本地插件 · 在线目录未授权";
        var detail="在线查询会向 GitHub、插件社区和 npm 或所选镜像发送插件名、仓库和搜索词。对方可见出口 IP。";
        var actions=Row();
        var revoke=allowed || remember;
        actions.Children.Add(Btn(revoke?"撤回访问":"本次允许",()=>Change(!revoke,false),"link"));
        if(!remember)actions.Children.Add(Btn("一直允许",()=>Change(true,true),"primary"));
        pluginConsent=Frame(Pair(Stack(Txt(title,13,"Ink",true),Txt(detail,12,"Muted")),actions));
        pluginConsent.Margin=new Thickness(0,0,0,12);
        DockPanel.SetDock(pluginConsent,Dock.Top);
        workspace.Children.Insert(0,pluginConsent);
        if(directoryAllowed!=allowed)
        {
            directoryAllowed=allowed;
            _=ApplyDirectoryAccess(browser,pluginConsent,allowed);
        }

        void Change(bool enable,bool persist)
        {
            if(!actions.IsVisible || browser?.IsVisible!=true || HideProjects || requested!="plugins" || page!="插件")return;
            if(remember!=persist)
            {
                try { Desk.Save(DirectoryPreference,persist); }
                catch(Exception)
                {
                    if(!persist)RenderPluginConsent(false,true);
                    Notify(persist?"未能保存授权，请检查本机存储。":"本页已停用，撤回设置未保存，请检查本机存储后重试。");
                    return;
                }
            }
            RenderPluginConsent(enable,persist);
        }
    }

    async Task ApplyDirectoryAccess(Microsoft.Web.WebView2.Wpf.WebView2 web,Border panel,bool allowed)
    {
        try {await web.ExecuteScriptAsync(allowed?"window.mobiusPluginAccess(true)":"window.mobiusPluginAccess(false)");}
        catch(Exception) when(web!=browser || panel!=pluginConsent) { }
        catch(Exception)
        {
            directoryAllowed=false;
            RenderPluginConsent(false,false);
            Notify("目录状态未确认，请刷新插件页重试。");
        }
    }

    void EndPluginConsent()
    {
        if(pluginConsent!=null)workspace.Children.Remove(pluginConsent);
        pluginConsent=null;
        if(!directoryAllowed)return;
        directoryAllowed=false;
        if(browser!=null)_=ClearDirectory(browser);
        static async Task ClearDirectory(Microsoft.Web.WebView2.Wpf.WebView2 web)
        {
            try {await web.ExecuteScriptAsync("window.mobiusPluginAccess?.(false)");}
            catch(Exception) { } // The host has already stopped subsequent requests.
        }
    }
}
