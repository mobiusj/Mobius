namespace Mobius;

public partial class Shell
{
    string? alertTarget;
    readonly Queue<(int Delay,string Title,string Message,Action Open)> balloons=new();
    Action? openBalloon;

    void Balloon(int delay,string title,string message,Action open)
    {
        if(!tray.Visible)return;
        balloons.Enqueue((delay,title,message,open));
        NextBalloon();
    }

    void NextBalloon()
    {
        if(openBalloon!=null || !tray.Visible || !balloons.TryDequeue(out var item))return;
        openBalloon=item.Open;
        tray.ShowBalloonTip(item.Delay,item.Title,item.Message,System.Windows.Forms.ToolTipIcon.Info);
    }

    void EndBalloon(bool clicked)
    {
        var open=openBalloon;
        openBalloon=null;
        if(clicked)open?.Invoke();
        Dispatcher.BeginInvoke(NextBalloon);
    }

    void AlertQuota(string key)
    {
        void Open()
        {
            Reveal();
            if(DesktopBusy || !IsEnabled){Notify("请等待当前操作完成后查看账号与额度。");return;}
            alertTarget=key;
            if(page=="账号")Render();
            else
            {
                data.Subscriptions=null;
                data.Quotas=null;
                Go("账号");
            }
        }
        const string message="订阅额度提醒 · 点击查看对应账号与窗口";
        if(WalletNotice!=null)WalletNotice(message,Open);
        else Balloon(6000,"Mobius",message,Open);
    }

    FrameworkElement AlertSettings(WalletLedger ledger)
    {
        var caption=Txt(ledger.Muted?"额度提醒已关闭":"余量 ≤ 15% · 每周期提醒一次",12,"Muted");
        var toggle=Btn(ledger.Muted?"开启额度提醒":"关闭额度提醒",()=> {
            try
            {
                var current=WalletLedger.Read(WalletFile);
                if(current.Muted!=ledger.Muted){Notify("提醒设置已变化，请刷新后重试。");return;}
                current.Muted=!ledger.Muted;
                current.Save(WalletFile);
                Render();
            }
            catch(Exception){Notify("提醒设置保存失败，请检查本机存储后重试。");}
        },"link");
        return Pair(caption,toggle);
    }
}
