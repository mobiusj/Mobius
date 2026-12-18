using System.Runtime.InteropServices;
using System.Windows.Interop;
namespace Mobius;

public partial class Shell
{
    static bool darkTheme;
    static readonly Dictionary<string,Brush> dayColors=new();
    static readonly Dictionary<string,string> nightColors=new() {
        ["Ink"]="#EEF2FF",["Muted"]="#B7C4DD",["Blue"]="#AAC2FF",["Paper"]="#121929",
        ["Side"]="#A3212C44",["Edge"]="#405070",["White"]="#394665",["Hover"]="#2B4067",
        ["Primary"]="#B6C9FF",["Soft"]="#2B395F",["Separator"]="#354362",["Success"]="#68E0BA",
        ["SuccessFill"]="#153D3B",["Caption"]="#A5B5CE",["SkyBackground"]="#101728",
        ["Field"]="#1E293F",["Selected"]="#35466B",["Action"]="#BED0FF",["OnAction"]="#101F47"
    };
    static string NightColor(string hex)
    {
        if(hex.Length!=7)return "#334858";
        var c=(Color)ColorConverter.ConvertFromString(hex);
        if(c.R+c.G+c.B>570)return "#253D50";
        if(c.R>c.B && c.R>c.G)return "#FFAB99";
        if(c.G>c.B)return "#75DFC6";
        return c.R>65?"#BEB6FF":"#82D1FF";
    }
    static bool ReadTheme()
    {
        string? mode=null;
        try {
            using var settings=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(WorkspaceImport.Current,"settings.json")));
            if(settings.RootElement.TryGetProperty("theme",out var theme))mode=theme.GetString();
        } catch(Exception) { }
        return mode=="dark" || (mode!="light" && Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1) is 0);
    }
    internal void SetTheme(bool dark)
    {
        if(darkTheme==dark)return;
        var res=Application.Current.Resources;
        foreach(var (key,hex) in nightColors)
        {
            dayColors.TryAdd(key,(Brush)res[key]);
            res[key]=dark?new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)):dayColors[key];
        }
        darkTheme=dark;
        lastNavigation=null;
        layout.Background=Background=ColorOf(SystemParameters.HighContrast ? "Paper" : "SkyBackground");
        side.Background=ColorOf(SystemParameters.HighContrast ? "Paper" : "Side");
        side.BorderBrush=ColorOf("Edge");
        Foreground=heading.Foreground=ColorOf("Ink");
        stamp.Foreground=workspaceMessage.Foreground=ColorOf("Muted");
        notice.Foreground=ColorOf("Blue");
        refreshPanelTheme?.Invoke();
        if(!IsLoaded)return;
        // Only the chrome survives Render. Inventory uses dynamic theme resources.
        RefreshInk(brand);
        RefreshInk((DependencyObject)refresh.Parent);
        if(workspace.Visibility==Visibility.Visible || page=="本机资源")DrawNav();else Render();
    }
    static void RefreshInk(DependencyObject node)
    {
        if(node is TextBlock t)t.SetCurrentValue(TextBlock.ForegroundProperty,ColorOf("Ink"));
        if(node is System.Windows.Shapes.Path p && p.Stroke!=null)p.Stroke=ColorOf("Muted");
        if(node is Microsoft.Web.WebView2.Wpf.WebView2)return;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)RefreshInk(VisualTreeHelper.GetChild(node,i));
    }
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    bool commandsRegistered;

    internal void EnableCommands()
    {
        if(commandsRegistered)return;
        var handle=new WindowInteropHelper(this).Handle;
        var source=HwndSource.FromHwnd(handle);
        if(source==null || !RegisterHotKey(handle,331,0x4006,0x4D))return;
        commandsRegistered=true;
        source.AddHook(Handle);
        Closed+=(_,_)=>{UnregisterHotKey(handle,331);source.RemoveHook(Handle);};
        IntPtr Handle(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled)
        {
            if(msg==0x312 && wParam.ToInt32()==331){handled=true;Dispatcher.BeginInvoke(Search);}
            return IntPtr.Zero;
        }
    }
}
