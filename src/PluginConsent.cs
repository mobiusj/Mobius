namespace Mobius;

public partial class Shell
{
    bool directoryAllowed;
    int directoryGeneration;
    string DirectoryPreference => Path.Combine(Vault,"plugin-directory.dat");

    bool ReadDirectoryPreference()
    {
        try { return Desk.Load<bool>(DirectoryPreference); }
        catch(FileNotFoundException) { return true; }
        catch(DirectoryNotFoundException) { return true; }
        catch(Exception) { Notify("无法读取在线目录设置，访问已暂停。"); return false; }
    }

    void DirectorySettings()
    {
        var enabled=ReadDirectoryPreference();
        var panel=Card("在线目录");
        panel.Children.Add(SwitchLine("一直允许在线插件目录",
            "打开插件页时向 GitHub、插件社区和 npm 或镜像查询插件。资源库可通过 Magpie 加载项目图标。关闭后仅显示本地图标或分类图形。",
            enabled,()=> {
                if(HideProjects || page!="外部访问")return;
                try { Desk.Save(DirectoryPreference,!enabled); }
                catch(Exception) { Notify("无法保存目录设置，请检查本机存储。"); return; }
                directoryIcons=!enabled;
                if(enabled)EndPluginConsent();
                Render();
            }));
    }

    async void RestorePluginAccess()
    {
        if(page!="插件" || HideProjects || browser is not {IsVisible:true} web || !ReadDirectoryPreference())return;
        var current=++directoryGeneration;
        directoryAllowed=true;
        try { await web.ExecuteScriptAsync("window.mobiusPluginAccess(true)"); }
        catch(Exception)
        {
            if(current!=directoryGeneration)return;
            directoryAllowed=false;
            Notify("目录状态未确认，请刷新插件页重试。");
        }
    }

    void EndPluginConsent()
    {
        directoryGeneration++;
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
