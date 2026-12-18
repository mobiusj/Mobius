using Microsoft.Web.WebView2.Wpf;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;

namespace Mobius;

// A WebView2 has its own child HWND. WPF Border.Clip cannot cut off its corners.
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.17763")]
internal static class WorkspaceCorners
{
    [DllImport("gdi32.dll")]
    static extern nint CreateRoundRectRgn(int left,int top,int right,int bottom,int width,int height);
    [DllImport("user32.dll")]
    static extern int SetWindowRgn(nint hwnd,nint region,bool redraw);
    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")]
    static extern bool GetClientRect(nint hwnd,out System.Drawing.Rectangle bounds);

    internal static void Attach(WebView2 web)
    {
        bool queued=false;
        void Update()
        {
            queued=false;
            if(!web.IsLoaded || !web.IsVisible || web.Handle==0 || !GetClientRect(web.Handle,out var size))return;
            if(size.Width<1 || size.Height<1)return;
            var dpi=VisualTreeHelper.GetDpi(web);
            var region=CreateRoundRectRgn(0,0,size.Width+1,size.Height+1,
                (int)Math.Round(40*dpi.DpiScaleX),(int)Math.Round(40*dpi.DpiScaleY));
            // Windows takes ownership only after a successful call.
            if(region!=0 && SetWindowRgn(web.Handle,region,true)==0)DeleteObject(region);
        }
        void Schedule()
        {
            if(queued)return;
            queued=true;
            web.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(Update));
        }
        web.Loaded+=(_,_)=>Schedule();
        web.SizeChanged+=(_,_)=>Schedule();
        web.IsVisibleChanged+=(_,_)=>Schedule();
        web.DpiChanged+=(_,_)=>Schedule();
    }
}
