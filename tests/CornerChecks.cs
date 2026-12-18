using Mobius;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

partial class Checks
{
    [DllImport("user32.dll")]
    static extern nint WindowFromPoint(Drawing.Point point);

    [DllImport("user32.dll")]
    static extern nint SendMessage(nint window,int message,nint wParam,nint lParam);

    static void TrayPicture(Forms.ToolStrip menu,Forms.ToolStrip sub,string name)
    {
        // Read only the two owned windows. Use their actual relative screen coordinates.
        var bounds=Drawing.Rectangle.Union(menu.Bounds,sub.Bounds);
        using var picture=new Drawing.Bitmap(bounds.Width,bounds.Height);
        using var graphics=Drawing.Graphics.FromImage(picture);
        foreach(var strip in new[]{menu,sub})
        {
            using var layer=new Drawing.Bitmap(strip.Width,strip.Height);
            strip.DrawToBitmap(layer,strip.ClientRectangle);
            graphics.ResetTransform();
            graphics.TranslateTransform(strip.Left-bounds.Left,strip.Top-bounds.Top);
            graphics.Clip=strip.Region!;
            graphics.DrawImageUnscaled(layer,0,0);
        }
        picture.Save($".build/corners-{name}.png",Drawing.Imaging.ImageFormat.Png);
    }

    [DllImport("user32.dll")]
    static extern int GetWindowRgn(nint window,nint region);
    [DllImport("gdi32.dll")]
    static extern nint CreateRectRgn(int x,int y,int right,int bottom);
    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(nint handle);
    [DllImport("gdi32.dll")]
    static extern bool PtInRegion(nint region,int x,int y);

    static void CheckOutline(Window window,string label)
    {
        window.UpdateLayout();
        var corner=window.PointToScreen(new Point(window.ActualWidth,window.ActualHeight))-window.PointToScreen(new Point());
        int right=(int)Math.Round(corner.X)-1, bottom=(int)Math.Round(corner.Y)-1;
        var region=CreateRectRgn(0,0,0,0);
        try
        {
            int type=GetWindowRgn(new WindowInteropHelper(window).Handle,region);
            bool Hit(int x,int y)=>PtInRegion(region,x,y);
            Check(type>0 && !Hit(1,1) && !Hit(right-1,1) && !Hit(1,bottom-1) && !Hit(right-1,bottom-1) &&
                Hit(1,bottom/2) && Hit(right-1,bottom/2) && Hit(right/2,1) && Hit(right/2,bottom-1),
                $"{label} has four rounded native corners with intact edges");
        }
        finally { DeleteObject(region); }
    }

    static async Task CornerFlow(string folder, Shell shell, Func<Shell> reopen)
    {
        CheckOutline(shell,"shell");
        shell.Width=780;
        shell.Height=640;
        await Task.Delay(75);
        CheckOutline(shell,"resized shell");
        shell.WindowState=WindowState.Maximized;
        await Task.Delay(75);
        var surface=(FrameworkElement)shell.Content;
        Check(surface.InputHitTest(new Point(1,1))!=null,"maximized page fills the work area at the corner");
        shell.WindowState=WindowState.Normal;
        await Task.Delay(75);
        CheckOutline(shell,"restored shell");
        Check(surface.InputHitTest(new Point(1,1))==null,"page background respects window corners after restore");
        // Send WM_NCHITTEST only to this HWND, using a point inside its actual curved edge.
        var hwnd=new WindowInteropHelper(shell).Handle;
        int HitTest(double x,double y)
        {
            var point=shell.PointToScreen(new Point(x,y));
            return (int)SendMessage(hwnd,0x84,0,((int)point.Y<<16)|((int)point.X&65535));
        }
        Check(HitTest(2,200)==10 && HitTest(300,22)==2,"left resize grip and draggable title bar remain available");
        Check(Enumerable.Range(1,14).Any(d=>surface.InputHitTest(new Point(d,d))!=null && HitTest(d,d)==13),
            "diagonal resize is reachable inside the rounded top-left edge");
        PressAction(shell,"设置");
        PressAction(shell,"关于 Mobius");
        shell.UpdateLayout();
        var bar=Find<System.Windows.Controls.Primitives.ScrollBar>(shell).First(b=>b.IsVisible &&
            b.TranslatePoint(new Point(),surface).X>surface.ActualWidth-14);
        var center=bar.TranslatePoint(new Point(bar.ActualWidth/2,bar.ActualHeight/2),surface);
        Check(HitTest(center.X,center.Y)==1,"vertical page scrollbar is draggable next to the resize grip");
        var search=FastAction(shell,"搜索");
        var hint=new System.Windows.Controls.ToolTip {PlacementTarget=search,Content=search.ToolTip,IsOpen=true};
        try
        {
            await Task.Delay(100);
            hint.UpdateLayout();
            var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)hint.ActualWidth,(int)hint.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(hint);
            var pixels=new byte[image.PixelWidth*image.PixelHeight*4];
            image.CopyPixels(pixels,image.PixelWidth*4,0);
            Snapshot(hint,"corners-tooltip");
            Check(hint.IsVisible && pixels[3]==0 && pixels[(image.PixelHeight/2*image.PixelWidth+image.PixelWidth/2)*4+3]>0,
                "desktop tooltip has transparent corners and visible content");
        }
        finally { hint.IsOpen=false; }
        using var menu=shell.BuildTrayMenu();
        Check(menu.Items.Cast<Forms.ToolStripItem>().Any(i=>i.Text==$"关于与更新    ·    {Updates.Current}") &&
            System.IO.File.ReadLines(System.IO.Path.Combine(AppContext.BaseDirectory,"licenses","Components.txt")).First()==$"Mobius {Updates.Current} · Windows x64",
            $"tray and bundled license identify Mobius {Updates.Current}");
        var more=menu.Items.OfType<Forms.ToolStripMenuItem>().Single(item=>item.Text=="常用页面");
        var sub=more.DropDown;
        void Press(Forms.Keys key)
        {
            var message=new MSG {hwnd=new WindowInteropHelper(shell).Handle,message=0x100,wParam=(nint)key};
            ComponentDispatcher.RaiseThreadMessage(ref message);
        }
        foreach(var screen in Forms.Screen.AllScreens)
        foreach(bool right in new[]{true,false})
        {
            var area=screen.WorkingArea;
            shell.SetTheme(!right);
            menu.Show(right?area.Left+2:area.Right-2,area.Bottom-2);
            for(int i=0;i<menu.Items.Count && !more.Selected;i++)Press(Forms.Keys.Down);
            Press(Forms.Keys.Right);
            await Task.Delay(100);
            Check(sub.Visible && area.Contains(sub.Bounds) && sub.Items[0].Selected,"keyboard opens submenu inside the working area");
            int gap=right?sub.Left-menu.Right:menu.Left-sub.Right;
            Console.WriteLine($"{(right?"right":"left")} {menu.DeviceDpi} DPI gap {gap}px");
            Check(gap is >= -2 and <= 0,"submenu touches parent edge");
            int y=menu.Top+more.Bounds.Top+more.Height/2;
            int start=right?menu.Right-15:menu.Left+15;
            for(int i=0;i<34;i++)
            {
                var point=new Drawing.Point(start+(right?i:-i),y);
                var hit=WindowFromPoint(point);
                if(hit!=menu.Handle && hit!=sub.Handle)throw new Exception("desktop exposed in pointer path");
                var local=(hit==menu.Handle?menu:sub).PointToClient(point);
                SendMessage(hit,0x0200,0,(local.Y<<16)|local.X); // WM_MOUSEMOVE only on our menu
            }
            await Task.Delay(50);
            Check(sub.Visible && sub.Items.Cast<Forms.ToolStripItem>().Any(i=>i.Selected),"continuous pointer path into the open submenu");
            foreach(var strip in new Forms.ToolStrip[]{menu,sub})
                Check(WindowFromPoint(strip.Location)!=strip.Handle && WindowFromPoint(new Drawing.Point(strip.Left+20,strip.Top+14))==strip.Handle,
                    "menu window has rounded corners and visible interior");
            TrayPicture(menu,sub,right?"right-day":"left-night");
            Press(Forms.Keys.Left);
            Check(!sub.Visible && more.Selected,"Left returns focus to common pages");
            Press(Forms.Keys.Escape);
            Check(!menu.Visible,"Escape closes the menu");
        }
    }
}
