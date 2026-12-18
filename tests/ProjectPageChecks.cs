using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static async Task ProjectPageFlow(string folder,Shell home,Func<Shell> reopen)
    {
        home.Activate();
        await Task.Yield();
        void Click(string label)=>PressAction(home,label);
        bool Available(string label)=>Find<Button>(home).Any(b=>b.IsVisible && b.IsEnabled && b.Content as string==label);
        Check(home.page=="总览" && Available("添加项目"),"empty overview offers a local project before gateway data");
        var navigation=FastAction(home,"项目");
        Check(navigation.Focus(),"project destination reachable by keyboard");
        Click("项目");
        Check(home.page=="项目" && Available("添加项目") && Available("场景工作台"),"independent project and scene entry");
        Snapshot((FrameworkElement)home.Content,"projects-empty");
        Click("添加项目");
        var first=Directory.CreateDirectory(Path.Combine(folder,"甲","天文台")).FullName;
        TextBox DirectoryBox()=>Find<TextBox>(home).Single(b=>b.IsVisible && !b.IsReadOnly);
        DirectoryBox().Text=first;
        Click("Home");
        Check(!Find<TextBox>(home).Any(b=>b.IsVisible && b.Text==first),"overview does not host the project editor");
        Click("项目");
        Check(DirectoryBox().Text==first,"returning to the project restores the draft");
        Click("保存项目");
        await Until(home,()=>Available("继续项目") && ShowsFast(home,first),"project save missing");

        var reports=Path.Combine(folder,"launches");
        InstallCodexFixture(Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName,reports);
        var active=home.CurrentProject!;
        Click("作用范围");
        DirectoryBox().Text="gpt-5";
        Click("预览变更");
        await Until(home,()=>Available("沿用当前配置"),"scope preview unavailable");
        var stale=FastAction(home,"沿用当前配置");
        Click("设置");
        Click("返回项目");
        Check(!Available("沿用当前配置") && Available("预览变更") && DirectoryBox().Text=="gpt-5",
            "scope draft survives navigation but requires another preview");
        stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("取消");
        Click("数据权限");
        Click("允许主动测试");
        var grant=FastAction(home,"确认允许");
        Click("Home");
        Click("项目");
        grant.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Available("数据权限") && !home.Projects.Permissions(active).Contains(ProjectPermission.ActiveTest) && !File.Exists(reports),
            "abandoned actions cannot grant access or start a client");
        Click("新建会话");
        Click("Home");
        Click("项目");
        Check(!Available("确认新建") && Available("继续项目"),"new session confirmation is single-use across pages");

        var second=Directory.CreateDirectory(Path.Combine(folder,"乙","天文台")).FullName;
        Click("添加项目");
        DirectoryBox().Text=second;
        Click("保存项目");
        await Until(home,()=>Available("继续项目") && ShowsFast(home,second),"second project unavailable");
        var other=home.CurrentProject!;
        var staleLaunch=FastAction(home,"继续项目");
        Click("切换项目");
        Click("选用");
        await Until(home,()=>Available("继续项目") && !ShowsFast(home,second),"selection failed");
        staleLaunch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("Home");
        Check(home.CurrentProject==active && !Available("作用范围"),"overview returns to the selected identity without project controls");
        var run=FastAction(home,"继续项目");
        for(int i=0;i<2;i++)run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(home,()=>home.page=="项目" && ShowsFast(home,"首条请求待验证") && File.Exists(reports),"overview did not open selected project");
        Click("Home");
        Click("回到任务");
        Check(home.CurrentRequest(other)==null && home.CurrentRequest(active)?.Attempt.ProjectId==active.Id &&
            File.ReadAllLines(reports).SequenceEqual([ProjectReport(first)]),"double activation launches once in the chosen directory, stale selection cannot start");
        await Until(home,()=>ShowsFast(home,"客户端已退出"),"client did not exit");
        Environment.SetEnvironmentVariable("MOBIUS_ACCOUNT_FIXTURE",folder);
        async Task BindAccount(string account,string mode)
        {
            Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE",mode);
            Click("项目账号");
            Click("核对登录");
            await Until(home,()=>Available("确认绑定"),"scripted account missing");
            DirectoryBox().Text=account;
            Click("确认绑定");
            await Until(home,()=>ShowsFast(home,"期望账号 · "+account),"account binding unavailable");
        }
        await BindAccount("星河","default");
        Click("切换项目");
        Click("选用");
        await Until(home,()=>ShowsFast(home,second) && !ShowsFast(home,first),"second directory lost");
        await BindAccount("晨光","third");
        Click("切换项目");
        Check(ShowsFast(home,"晨光") && !ShowsFast(home,"星河") && ShowsFast(home,first),"same-name projects keep distinct account bindings");
        Click("隐藏项目");
        Check(PrivateSurface(home,folder,"天文台","晨光","星河","私密项目 "+active.Id.ToString("N")[..4],"私密项目 "+other.Id.ToString("N")[..4]) &&
            ShowsFast(home,"账号已隐藏") && ShowsFast(home,"私密项目 2"),"private list and environment omit identifiers, account and directory");
        foreach(int width in new[]{1220,780})foreach(bool dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=800;
            home.SetTheme(dark);
            home.UpdateLayout();
            Check(PrivateSurface(home,folder,"天文台","晨光","星河") && FastAction(home,"继续项目").Focusable,
                $"masked project and keyboard action at {width} dark={dark}");
            var surface=(FrameworkElement)home.Content;
            string file=$"projects-private-{width}-{(dark?"dark":"light")}";
            Snapshot(surface,file);
            foreach(double scale in new[]{1.25,1.5})
            {
                var frame=new System.Windows.Media.Imaging.RenderTargetBitmap((int)(surface.ActualWidth*scale),
                    (int)(surface.ActualHeight*scale),96*scale,96*scale,System.Windows.Media.PixelFormats.Pbgra32);
                frame.Render(surface);
                var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frame));
                using var output=File.Create($".build/{file}-{scale*100}.png");
                png.Save(output);
            }
        }
        Click("显示项目");
        Click("选用");
        await Until(home,()=>ShowsFast(home,"期望账号 · 星河") && !ShowsFast(home,"晨光"),"first account lost");
        home.Close();
        home=reopen();
        Click("项目");
        Check(ShowsFast(home,first) && ShowsFast(home,"期望账号 · 星河") && !ShowsFast(home,second),"selected identity and account survive reopening");
        Click("继续项目");
        await Until(home,()=>ShowsFast(home,"与期望不符") && Available("收起账号"),"other account accepted for same name");
        Check(!File.Exists(Path.Combine(folder,"started")),"same-name project rejects the other signed-in account before launch");
        Click("收起账号");
        string moved=Path.Combine(folder,"迁移");
        Directory.Move(first,moved);
        Click("继续项目");
        await Until(home,()=>Available("重新定位"),"missing folder accepted");
        Click("重新定位");
        DirectoryBox().Text=second;
        Click("核对目录");
        await Until(home,()=>ShowsFast(home,"已绑定其他项目"),"cross-project relocation not blocked");
        Click("取消");
        Click("重新定位");
        DirectoryBox().Text=moved;
        Click("核对目录");
        await Until(home,()=>Available("确认重新定位"),"directory preview missing");
        var relocate=FastAction(home,"确认重新定位");
        Click("隐私模式");
        Check(PrivateSurface(home,folder,"天文台","晨光","星河"),"relocation preview is masked immediately");
        Click("退出隐私模式");
        relocate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(home.CurrentProject==active && DirectoryBox().Text==moved && Available("核对目录") && !Available("确认重新定位"),
            "private relocation keeps the draft and invalidates the old consent");
        Click("核对目录");
        await Until(home,()=>Available("确认重新定位"),"replacement preview missing");
        Click("确认重新定位");
        await Until(home,()=>Available("继续项目") && ShowsFast(home,moved),"relocation failed");
        Check(home.CurrentProject?.Id==active.Id && ShowsFast(home,"期望账号 · 星河"),"confirmed relocation preserves the verified identity");
    }
}
