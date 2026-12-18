using System.Threading;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

namespace Mobius;

// The event carries only a wake request. AutoReset retains a request during first-run setup.
internal sealed class DesktopActivation : IDisposable
{
    readonly Mutex singleton;
    readonly EventWaitHandle wake;
    RegisteredWaitHandle? listener;
    internal bool First {get;}

    internal DesktopActivation(string name)
    {
        var local=@"Local\"+name;
        wake=new EventWaitHandle(false,EventResetMode.AutoReset,local+".Reveal");
        singleton=new Mutex(false,local,out var first);
        First=first;
    }
    internal void Request()=>wake.Set();
    internal void Listen(System.Windows.Threading.Dispatcher dispatcher,Action reveal)
    {
        listener=ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=> {
            if(!dispatcher.HasShutdownStarted)dispatcher.BeginInvoke(reveal);
        },null,Timeout.Infinite,false);
    }
    public void Dispose()
    {
        listener?.Unregister(null);
        singleton.Dispose();
        wake.Dispose();
    }
}

internal static class TrayDisplay
{
    [DllImport("user32.dll")]
    static extern int GetDpiForWindow(nint handle);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(nint handle,nint insertAfter,int x,int y,int width,int height,uint flags);

    internal static Drawing.Rectangle PanelBounds(Drawing.Rectangle area,int dpi)
    {
        int Pixels(int units)=>(int)Math.Round(units*dpi/96d);
        int width=Math.Min(Pixels(440),area.Width),height=Math.Min(Pixels(520),area.Height);
        return new(Math.Max(area.Left,area.Right-width-Pixels(12)),
            Math.Max(area.Top,area.Bottom-height-Pixels(12)),width,height);
    }

    internal static void Place(Window panel,Forms.Screen screen)
    {
        // WorkArea and SetWindowPos share screen pixels, including negative monitor origins.
        var handle=new WindowInteropHelper(panel).Handle;
        void Move(int dpi)
        {
            var bounds=PanelBounds(screen.WorkingArea,dpi);
            const uint noZOrder=4,noActivate=16;
            SetWindowPos(handle,0,bounds.X,bounds.Y,bounds.Width,bounds.Height,noZOrder|noActivate);
        }
        int initial=GetDpiForWindow(handle);
        Move(initial);
        int target=GetDpiForWindow(handle);
        if(target!=initial)Move(target);
    }
}

public partial class Shell
{
    sealed class TrayRenderer : Forms.ToolStripProfessionalRenderer
    {
        static Drawing.Drawing2D.GraphicsPath Outline(Forms.ToolStrip strip,int inset=0)
        {
            var path=new Drawing.Drawing2D.GraphicsPath();
            int r=Math.Min(12*strip.DeviceDpi/96,(Math.Min(strip.Width,strip.Height)-inset)/2);
            path.AddRoundedRectangle(new Drawing.Rectangle(0,0,strip.Width-inset,strip.Height-inset),new Drawing.Size(r,r));
            return path;
        }
        internal static void Round(Forms.ToolStrip strip)
        {
            void UpdateShape(object? sender,EventArgs args)
            {
                if(strip.Width<4 || strip.Height<4)return;
                using var shape=Outline(strip);
                strip.Region=new Drawing.Region(shape);
            }
            strip.SizeChanged+=UpdateShape;
            strip.HandleCreated+=UpdateShape;
        }
        static Drawing.Color Shade(string key)=>Drawing.ColorTranslator.FromHtml(key);
        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if(!e.Item.Selected || !e.Item.Enabled)return;
            var area=new Drawing.Rectangle(4,1,e.Item.Width-8,e.Item.Height-2);
            using var fill=new Drawing.SolidBrush(Shade(darkTheme?"#234459":"#DCF2FC"));
            e.Graphics.SmoothingMode=Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var shape=new Drawing.Drawing2D.GraphicsPath();
            shape.AddRoundedRectangle(area,new Drawing.Size(6,6));
            e.Graphics.FillPath(fill,shape);
        }
        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            using var pen=new Drawing.Pen(Shade(darkTheme?"#344959":"#DCE8EE"));
            e.Graphics.DrawLine(pen,14,e.Item.Height/2,e.Item.Width-14,e.Item.Height/2);
        }
        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
        {
            using var pen=new Drawing.Pen(Shade(darkTheme?"#435B6B":"#C5D9E4"));
            using var shape=Outline(e.ToolStrip,1);
            e.Graphics.SmoothingMode=Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.DrawPath(pen,shape);
        }
        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor=Shade(darkTheme?"#ACC3D1":"#577184");
            base.OnRenderArrow(e);
        }
        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            var color=!e.Item.Enabled?(darkTheme?"#9CB3C0":"#546F7D"):e.Item.Name switch {
                "exit"=>darkTheme?"#FFA9A1":"#A63B36",
                "version"=>darkTheme?"#ACC3D1":"#577184",
                _=>darkTheme?"#E5EFF7":"#18394D"
            };
            var inset=(int)Math.Round(14*(e.ToolStrip?.DeviceDpi??96)/96d);
            var rect=new Drawing.Rectangle(inset,0,e.Item.Width-2*inset,e.Item.Height);
            var font=e.TextFont??Forms.Control.DefaultFont;
            Forms.TextRenderer.DrawText(e.Graphics,e.Text,font,rect,Shade(color),
                Forms.TextFormatFlags.VerticalCenter|Forms.TextFormatFlags.SingleLine|Forms.TextFormatFlags.NoPrefix);
        }
    }
    internal Forms.ContextMenuStrip BuildTrayMenu()
    {
        var menu=new Forms.ContextMenuStrip {
            ShowImageMargin=false,ShowCheckMargin=false,Renderer=new TrayRenderer(),
            Padding=new Forms.Padding(2,6,2,6),AccessibleName="Mobius 快捷操作"
        };
        var font=new Drawing.Font("Microsoft YaHei UI",10f);
        var bold=new Drawing.Font(font,Drawing.FontStyle.Bold);
        menu.Font=font;
        menu.Disposed+=(_,_)=>{bold.Dispose();font.Dispose();};
        Forms.ToolStripMenuItem Item(string id,string text,Action run)
        {
            // The renderer owns horizontal insets. WinForms adds item padding to the
            // submenu anchor, which would leave a gap beyond the visible parent edge.
            var item=new Forms.ToolStripMenuItem(text){Name=id,Padding=new Forms.Padding(0,7,0,7)};
            item.Click+=(_,_)=>Dispatcher.BeginInvoke(run);
            menu.Items.Add(item);
            return item;
        }
        var open=Item("open","打开 Mobius",Reveal);
        open.Font=bold;
        var display=Forms.Screen.FromPoint(Forms.Cursor.Position);
        Item("quick","快捷面板",()=>QuickOn(display));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var gateway=Item("gateway","管理网关",GatewayDialog);
        menu.Opening+=(_,_)=>gateway.Text=GatewayTitle();
        Item("network","Clash 线路",()=>Restore("Clash"));
        var more=Item("more","常用页面",()=>{});
        foreach(var key in new[]{"总览","场景","客户端模型","账号","资源编辑"})
        {
            var title=key=="场景"?"场景工作台":Area(key).Title;
            more.DropDownItems.Add(title,null,(_,_)=>Dispatcher.BeginInvoke(()=>Restore(key)));
        }
        menu.Opened+=(_,_)=> {
            display=Forms.Screen.FromRectangle(menu.Bounds);
            open.Select();
            ComponentDispatcher.ThreadFilterMessage+=MenuKey;
        };
        menu.Closed+=(_,_)=>ComponentDispatcher.ThreadFilterMessage-=MenuKey;
        menu.Disposed+=(_,_)=>ComponentDispatcher.ThreadFilterMessage-=MenuKey;
        // WPF owns the message loop, so route navigation through the active WinForms menu.
        void MenuKey(ref MSG message,ref bool handled)
        {
            const int keyDown=0x100;
            if(handled || message.message!=keyDown || !menu.Visible)return;
            var active=more.DropDown.Visible?more.DropDown:menu;
            var input=Forms.Message.Create(active.Handle,keyDown,message.wParam,message.lParam);
            handled=active.PreProcessMessage(ref input);
        }
        TrayRenderer.Round(menu);
        TrayRenderer.Round(more.DropDown);
        more.DropDown.Renderer=menu.Renderer;
        if(more.DropDown is Forms.ToolStripDropDownMenu sub)sub.ShowImageMargin=false;
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item("version",$"关于与更新    ·    {Updates.Current}",()=>Restore("关于"));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var exit=Item("exit","退出 Mobius",()=>_=ExitDesktop());
        menu.Opening+=(_,_)=> {
            trayClick.Stop();
            bool busy=DesktopBusy;
            foreach(var item in menu.Items.OfType<Forms.ToolStripMenuItem>())
                item.Enabled=item==open || !busy;
            exit.Text=busy?"请等待操作完成后再退出":"退出 Mobius";
            menu.BackColor=more.DropDown.BackColor=Drawing.ColorTranslator.FromHtml(darkTheme?"#192A37":"#FBFDFF");
            menu.ForeColor=more.DropDown.ForeColor=Drawing.ColorTranslator.FromHtml(darkTheme?"#E5EFF7":"#18394D");
        };
        return menu;
    }
}
