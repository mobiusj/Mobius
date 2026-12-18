using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

partial class Checks
{
    static async Task TrayRun(string folder)
    {
        CreateDesktopSettings(folder);
        Check(await Finish(Launch(folder,true,"--tray-actions"),90)==OwnerPassed,"tray actions complete");
    }

    static async Task ExerciseTray(App app,Shell shell,string folder)
    {
        for(int i=0;i<400 && !Find<TextBlock>(shell).Any(t=>t.Text.Contains("网关 127.0.0.1:"));i++)
            await Task.Delay(50);
        Check(Find<TextBlock>(shell).Any(t=>t.Text.Contains("网关 127.0.0.1:")),"isolated desktop ready");
        var menu=shell.TrayMenu;
        menu.Show(20,20);
        Check(menu.Visible && menu.Items[0].Selected && menu.Items[0].Text=="打开 Mobius","tray opens with keyboard focus on Open Mobius");
        void Key(Forms.Keys key)
        {
            var message=new MSG { hwnd=new WindowInteropHelper(shell).Handle, message=0x100, wParam=(nint)key };
            ComponentDispatcher.RaiseThreadMessage(ref message);
        }
        Key(Forms.Keys.Down);
        Check(menu.Items[1].Selected,"Down moves to quick panel in the WPF desktop loop");
        Key(Forms.Keys.Escape);
        Check(!menu.Visible,"Escape dismisses the menu");
        void SelectItem(int index)
        {
            menu.Show(20,20);
            for(int i=0;i<index;i++)Key(Forms.Keys.Down);
        }
        async Task OpenPage(int index,string page,int subIndex=-1)
        {
            SelectItem(index);
            if(subIndex>=0)
            {
                Key(Forms.Keys.Right);
                for(int i=0;i<subIndex;i++)Key(Forms.Keys.Down);
            }
            Key(Forms.Keys.Enter);
            if(page=="网关")
            {
                for(int i=0;i<80 && shell.OwnedWindows.Count==0;i++)await Task.Delay(25);
                var preview=shell.OwnedWindows.OfType<Window>().Single(w=>w.IsVisible);
                Find<Button>(preview).Single(b=>b.Content as string=="管理网关").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await shell.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            shell.UpdateLayout();
            Check(!menu.Visible && shell.IsVisible && shell.page==page,"keyboard opens menu item "+index+"/"+subIndex);
        }
        await OpenPage(2,"网关");
        await OpenPage(3,"Clash");
        await OpenPage(5,"关于");
        await OpenPage(4,"总览",0);
        await OpenPage(4,"场景",1);
        await OpenPage(4,"客户端模型",2);
        await OpenPage(4,"账号",3);
        await OpenPage(4,"资源编辑",4);
        await OpenPage(4,"场景",1);
        var draft=Find<TextBox>(shell).First(t=>t.IsVisible);
        draft.Text="tray fixture";
        shell.Close();
        await OpenPage(0,"场景");
        Check(draft.IsVisible && draft.Text=="tray fixture","keyboard reveal keeps the draft");
        // Exit was selected while idle, but the save wins the race with its dispatcher callback.
        SelectItem(6);
        Key(Forms.Keys.Enter);
        Find<Button>(shell).Single(b=>b.Content as string=="保存当前环境").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        menu.Show(20,20);
        var exit=menu.Items[^1];
        Check(!exit.Enabled && exit.Text!.Contains("等待") && !menu.Items[1].Enabled && !menu.Items[3].Enabled,
            "during save tray explains why exit must wait and blocks conflicting shortcuts");
        exit.PerformClick();
        exit.PerformClick();
        menu.Close();
        for(int i=0;i<200 && !((FrameworkElement)shell.Content).IsEnabled;i++)await Task.Delay(25);
        var file=Path.Combine(folder,"Mobius","Private","scenes.dat");
        Check(Find<TextBlock>(shell).Any(t=>t.IsVisible && t.Text.Contains("请等待当前操作完成后再退出")),
            "queued exit rechecks pending save and shows a visible warning");
        Check(shell.IsLoaded && File.Exists(file) && Desk.Load<Scene[]>(file) is [{Name:"tray fixture"}],
            "repeated exit requests leave one readable encrypted save");
        menu.Show(20,20);
        Check(exit.Enabled && menu.Items[1].Enabled,"shortcuts are restored after saving");
        menu.Close();
        SelectItem(6);
        Key(Forms.Keys.Escape);
        Check(shell.IsVisible && !menu.Visible,"Escape cancels exit and returns to the workspace");
        shell.Close();
        SelectItem(1);
        Key(Forms.Keys.Enter);
        await shell.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
        Check(!shell.IsVisible && app.Windows.Count==2,"keyboard quick panel leaves workspace hidden");
        var panel=app.Windows.OfType<Window>().Single(w=>w!=shell);
        var point=panel.PointToScreen(new Point(0,0));
        var corner=panel.PointToScreen(new Point(panel.ActualWidth,panel.ActualHeight));
        var workArea=Forms.Screen.FromPoint(new Drawing.Point(20,20)).WorkingArea;
        Check(point.X>=workArea.Left && point.Y>=workArea.Top && corner.X<=workArea.Right && corner.Y<=workArea.Bottom,
            "visible WPF panel fits the menu monitor");
        Check(panel.IsKeyboardFocusWithin && Find<Button>(panel).Any(b=>b.IsKeyboardFocused),"panel opens focused on a keyboard action");
        panel.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(panel),Environment.TickCount,System.Windows.Input.Key.Escape) {
            RoutedEvent=System.Windows.Input.Keyboard.KeyDownEvent });
        Check(!panel.IsVisible && !shell.IsVisible,"Escape dismisses only the panel");
        foreach(var (area,dpi,expected) in new[]{
            (new Drawing.Rectangle(-1920,-160,1920,1040),120,new Drawing.Rectangle(-565,215,550,650)),
            (new Drawing.Rectangle(1920,80,1600,900),144,new Drawing.Rectangle(2842,182,660,780)),
            (new Drawing.Rectangle(-500,-600,500,600),144,new Drawing.Rectangle(-500,-600,500,600))})
            Check(TrayDisplay.PanelBounds(area,dpi)==expected,"simulated working area and scale "+dpi+" DPI");
        var delay=Forms.SystemInformation.DoubleClickTime+130;
        shell.TrayLeftClick(1);
        await Task.Delay(delay);
        Check(!shell.IsVisible && app.Windows.Count==2,"single click opens one panel");
        shell.TrayLeftClick(1);
        await Task.Delay(delay);
        Check(!shell.IsVisible && app.Windows.Count==1,"single click toggles the panel off");
        shell.Reveal();
        shell.TrayLeftClick(1);
        await Task.Delay(delay);
        Check(app.Windows.Count==2,"panel opens above visible workspace");
        shell.Activate(); // Simulate notification area taking focus on mouse down.
        await Task.Delay(30);
        shell.TrayLeftClick(1);
        await Task.Delay(delay);
        Check(app.Windows.Count==1,"losing focus to the tray click does not reopen the panel");
        shell.Close();
        shell.TrayLeftClick(1);
        shell.TrayLeftClick(2);
        await Task.Delay(delay);
        Check(shell.IsVisible && shell.page=="场景" && app.Windows.Count==1,"double click only restores the workspace");
        shell.Close();
        shell.TrayLeftClick(1);
        menu.Show(20,20);
        await Task.Delay(delay);
        Check(!shell.IsVisible && app.Windows.Count==1 && menu.Visible,"right click supersedes a pending single click");
        menu.Close();
        foreach(var dark in new[]{false,true})
        {
            shell.Width=dark?780:1220;
            shell.SetTheme(dark);
            foreach(var screen in Forms.Screen.AllScreens)
            {
                var area=screen.WorkingArea;
                menu.Show(area.Right-1,area.Bottom-1);
                Check(area.Contains(menu.Bounds),"right-click menu fits real work area at "+menu.DeviceDpi+" DPI");
                for(int i=0;i<4;i++)Key(Forms.Keys.Down);
                Key(Forms.Keys.Right);
                var sub=menu.Items.OfType<Forms.ToolStripMenuItem>().Single(i=>i.HasDropDownItems).DropDown;
                Check(sub.Visible && area.Contains(sub.Bounds),"submenu remains inside edge");
                foreach(var strip in new Forms.ToolStrip[]{menu,sub})
                {
                    using var image=new Drawing.Bitmap(strip.Width,strip.Height);
                    strip.DrawToBitmap(image,new Drawing.Rectangle(0,0,image.Width,image.Height));
                    string name=(dark?"night":"day")+(strip==sub?"-more":"");
                    image.Save($".build/tray-focus-{name}.png",Drawing.Imaging.ImageFormat.Png);
                }
                Key(Forms.Keys.Left);
                Key(Forms.Keys.Escape);
                Check(!menu.Visible,"Left and Escape dismiss menus");
            }
        }
        using(var scaled=shell.BuildTrayMenu())
        {
            using var large=new Drawing.Font(scaled.Font.FontFamily,scaled.Font.Size*144/scaled.DeviceDpi);
            scaled.Font=large;
            scaled.Show(workArea.Right-1,workArea.Bottom-1);
            for(int i=0;i<4;i++)Key(Forms.Keys.Down);
            Key(Forms.Keys.Right);
            var sub=scaled.Items.OfType<Forms.ToolStripMenuItem>().Single(i=>i.HasDropDownItems).DropDown;
            Check(sub.Visible && new Forms.ToolStrip[]{scaled,sub}.All(strip=>strip.Items.OfType<Forms.ToolStripMenuItem>()
                .All(item=>Forms.TextRenderer.MeasureText(item.Text,item.Font).Width<=item.Width-28*strip.DeviceDpi/96)),
                "simulated 150 percent menu text fits including version and submenu");
            scaled.Close();
        }
        await OpenPage(4,"总览",0);
        await ExerciseTrayProject(app,shell,folder,delay);
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        SelectItem(6);
        Key(Forms.Keys.Enter);
        await Task.Delay(100);
        Check(!shell.IsLoaded && app.Windows.Count==0 && menu.IsDisposed,"keyboard exit disposes tray and closes all windows");
    }
}
