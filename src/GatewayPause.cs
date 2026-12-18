namespace Mobius;

public partial class Shell
{
    sealed record ListenerState(bool Owned,int Active,bool Blocked,int Port);
    sealed record ClientOwnership(string[] Clients,string Revision);
    sealed record PendingGateway(int Version,int Port,ClientOwnership Ownership);
    bool gatewayPaused;
    internal Action<string>? PausePublished {get;set;}
    internal Action<string> RemovePause {get;set;}=File.Delete;
    string PauseJournal=>Path.Combine(Vault,"gateway-pause.dat");
    static ListenerState Listener(string action="gateway-status",int port=0)=>
        Desk.Ask<ListenerState>(new {Action=action,Port=port});
    static ClientOwnership GatewayClients()=>Desk.Ask<ClientOwnership>(new {Action="gateway-clients"});

    void HoldPendingGateway()
    {
        // Install the admission barrier before the embedded web host starts either listener.
        try { File.GetAttributes(PauseJournal); }
        catch(FileNotFoundException) { return; }
        catch(DirectoryNotFoundException) { return; }
        if(!Listener("gateway-hold").Blocked)throw new IOException();
        gatewayPaused=true;
    }

    string GatewayTitle()
    {
        try
        {
            if(engine.Alive)
            {
                var state=Listener();
                if(state.Blocked && gatewayPaused)return "恢复网关…";
                if(state.Owned && !state.Blocked)return "暂停网关…";
            }
        }
        catch { }
        return "管理网关";
    }

    PendingGateway ReadPending()
    {
        var saved=Desk.Load<PendingGateway>(PauseJournal);
        if(saved is not {Version:1, Port:>0 and <=65535,Ownership:{Clients:not null,Revision:{Length:64}}})throw new InvalidDataException();
        return saved;
    }

    void SavePause(PendingGateway plan)
    {
        var temp=PauseJournal+"."+Guid.NewGuid().ToString("N");
        try
        {
            Desk.Save(temp,plan);
            File.Move(temp,PauseJournal);
            gatewayPaused=true; // Publication commits the pause even if readback fails.
            PausePublished?.Invoke(PauseJournal);
            var saved=ReadPending();
            if(saved.Port!=plan.Port || saved.Ownership.Revision!=plan.Ownership.Revision)throw new IOException();
        }
        finally { File.Delete(temp); }
    }

    void ResumeGateway(PendingGateway plan)
    {
        var saved=ReadPending();
        if(saved.Port!=plan.Port || saved.Ownership.Revision!=plan.Ownership.Revision)throw new IOException();
        if(Listener() is not {Owned:true,Blocked:true} live || live.Port!=plan.Port)throw new IOException();
        // Keep the barrier in place through deletion. If the listener changed
        // during the disk operation, restore the pending plan for another try.
        RemovePause(PauseJournal);
        try
        {
            if(Listener("gateway-resume",plan.Port).Blocked)throw new IOException();
            gatewayPaused=false;
        }
        catch
        {
            Listener("gateway-hold");
            SavePause(saved);
            throw;
        }
    }

    void GatewayDialog()
    {
        if(GatewayTitle()=="管理网关"){Restore("网关");return;}
        Reveal();
        if(DesktopBusy || !IsEnabled)return;
        bool resume=gatewayPaused;
        var dialog=new Window {Owner=this,Title="Mobius · 本机网关",WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=470,SizeToContent=SizeToContent.Height,MaxHeight=520,Background=ColorOf("SkyBackground"),
            FontFamily=UiFont,ResizeMode=ResizeMode.NoResize};
        var heading=Txt(resume?"恢复网关？":"暂停网关？",19,"Ink",true);
        var status=Txt("正在核对本机监听与客户端接入…",14,"Blue",true);
        var clients=Txt("");
        var detail=Txt(resume?"确认后核对原端口和客户端接入，再接收新请求。Clash 线路独立运行。":
            "排空时拒绝新请求，等待在途请求结束。暂停期间保留端口，客户端配置与 Clash 线路保持原样。退出后会释放端口，请先停止客户端。重开后仍暂停，需核对原端口和接入才能恢复。",13,"Muted");
        var manage=Btn("管理网关",()=>{dialog.Close();Restore("网关");},"link");
        var cancel=Btn("取消",dialog.Close);
        var confirm=Btn(resume?"确认恢复":"排空并暂停",()=>{},"primary");
        confirm.IsEnabled=false;
        confirm.Margin=new Thickness(10,0,0,0);
        var body=Stack(heading,status,clients,detail,Pair(manage,Row(cancel,confirm)));
        foreach(FrameworkElement element in body.Children)element.Margin=Gap();
        body.Margin=new Thickness(22,8,22,10);
        manage.HorizontalAlignment=HorizontalAlignment.Left;
        DialogSurface(dialog,new ScrollViewer {Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        dialog.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape)dialog.Close();};
        bool draining=false;
        PendingGateway? plan=null;
        void Finish(string title,string message)
        {
            heading.Text=title;
            status.Text=message;
            cancel.Content="关闭";
            manage.IsEnabled=true;
            confirm.Visibility=Visibility.Collapsed;
            DrawNav();
        }
        confirm.Click+=async (_,_)=> {
            if(plan==null || !confirm.IsEnabled)return;
            confirm.IsEnabled=false;
            try
            {
                status.Text="正在复核客户端接入…";
                var current=await Task.Run(GatewayClients);
                if(!dialog.IsVisible || confirm.Visibility!=Visibility.Visible)return;
                if(current.Revision!=plan.Ownership.Revision)
                {
                    Finish(resume?"恢复失败":"暂停失败","客户端接入已变化或由其他应用接管，请核对后重试。"+(resume?"已保留待恢复清单。":""));
                    return;
                }
                if(resume)
                {
                    ResumeGateway(plan);
                    Finish("网关已恢复","已允许新请求。");
                    return;
                }
                draining=Listener("gateway-drain",plan.Port).Blocked;
                if(!draining)throw new IOException();
                confirm.Content="排空中…";
                manage.IsEnabled=false;
            }
            catch { Finish(resume?"恢复失败":"暂停失败","请重新核对端口、客户端接入和本机存储权限。"); }
        };
        dialog.Closing+=(_,e)=> {
            if(!draining)return;
            try { Listener("gateway-cancel");draining=false; }
            catch { e.Cancel=true;status.Text="取消失败，请重试。"; }
        };
        dialog.Loaded+=async (_,_)=> {
            cancel.Focus();
            try
            {
                plan=await Task.Run(()=>resume?ReadPending():new PendingGateway(1,Listener().Port,GatewayClients()));
                if(!dialog.IsVisible)return;
                clients.Text=(resume?"待恢复 · ":"受影响的客户端 · ")+
                    (plan.Ownership.Clients.Length>0?string.Join("、",plan.Ownership.Clients):"未检测到已接入的客户端")+
                    "。其他使用该端口的应用也会受影响。";
                if(resume && Listener() is var live && (!live.Blocked || !live.Owned || live.Port!=plan.Port))
                {
                    Finish("恢复失败",$"原端口 {plan.Port} 被占用、已更改或尚未就绪。已保留待恢复清单，请核对后重试。");
                    return;
                }
                confirm.IsEnabled=true;
                if(resume){status.Text=$"暂停时端口 {plan.Port}";return;}
                while(dialog.IsVisible && confirm.Visibility==Visibility.Visible)
                {
                    var state=Listener();
                    if(!state.Owned || state.Port!=plan.Port)throw new IOException();
                    status.Text=(draining?"正在排空 · ":"")+$"在途请求 {state.Active} · 端口 {state.Port}";
                    if(draining && state is { Active:0,Blocked:true })
                    {
                        var current=await Task.Run(GatewayClients);
                        if(!dialog.IsVisible || !draining)return;
                        if(current.Revision!=plan.Ownership.Revision || Listener() is not {Owned:true,Blocked:true,Active:0} final || final.Port!=plan.Port)
                            throw new IOException();
                        SavePause(plan);
                        draining=false;
                        Finish("网关已暂停","在途请求 0 · 请从托盘恢复网关。");
                        return;
                    }
                    await Task.Delay(250);
                }
            }
            catch
            {
                if(!dialog.IsVisible)return;
                if(draining && gatewayPaused)
                {
                    draining=false;
                    Finish("网关已暂停","无法核对已保存的清单。请检查存储权限，再从托盘恢复网关。");
                    return;
                }
                if(draining)
                {
                    try { Listener("gateway-cancel");draining=false; }
                    catch { status.Text="取消失败，请重试。";return; }
                }
                Finish(resume?"恢复失败":"暂停失败","请重新核对端口、客户端接入和本机存储权限。");
            }
        };
        dialog.ShowDialog();
    }
}
