namespace Mobius;

public partial class Shell
{
    Border? pluginConsent;
    bool directoryAllowed;

    void ShowPluginConsent()
    {
        if(pluginConsent!=null)workspace.Children.Remove(pluginConsent);
        pluginConsent=null;
        if(page!="插件" || HideProjects)return;
        var title=directoryAllowed?"在线插件目录 · 离页后关闭":"本地插件 · 在线目录未授权";
        var detail="允许后将向 GitHub、插件社区和 npm 或所选镜像查询插件名、仓库和搜索词。对方可见出口 IP，消耗网络流量。";
        var toggle=Btn(directoryAllowed?"撤回访问":"本次允许",()=>{},directoryAllowed?"link":"primary");
        pluginConsent=Frame(Pair(Stack(Txt(title,13,"Ink",true),Txt(detail,12,"Muted")),toggle));
        pluginConsent.Margin=new Thickness(0,0,0,12);
        DockPanel.SetDock(pluginConsent,Dock.Top);
        workspace.Children.Insert(0,pluginConsent);
        toggle.Click+=async (_,_)=> {
            if(!toggle.IsVisible || browser?.IsVisible!=true || HideProjects || requested!="plugins" || page!="插件")return;
            directoryAllowed=!directoryAllowed;
            ShowPluginConsent();
            try {await browser.ExecuteScriptAsync(directoryAllowed?"window.mobiusPluginAccess(true)":"window.mobiusPluginAccess(false)");}
            catch(Exception){directoryAllowed=false;ShowPluginConsent();Notify("目录状态未确认，请刷新插件页重试。");}
        };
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
