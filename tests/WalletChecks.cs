using Mobius;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static async Task WalletFlow(string folder,Shell home,Func<Shell> openHome)
    {
        using var site=new TcpListener(IPAddress.Loopback,0);
        site.Start();
        var now=new DateTimeOffset(new DateTime(2026,3,8,10,0,0,DateTimeKind.Local));
        var sample=now.AddMinutes(-10);
        var reset=now.AddHours(3);
        object Account(string id)=>new {provider="codex",providerName="ChatGPT",kind="account",on=true,pin="codex/"+id,user=id+"@example.invalid",plan="Plus"};
        object Window(string name,double remaining,DateTimeOffset resetsAt)=>new {name,remaining,resetsAt};
        object Card(string id,params object[] windows)=>new {provider="codex",name="ChatGPT",kind="subscription",pin="codex/"+id,readAt=sample,windows};
        object[] cards=[Card("alpha",Window("5 小时",80,reset)),Card("bravo",Window("每周",50,reset.AddDays(1)))];
        bool externalRefresh=false;
        var pending = new TaskCompletionSource();
        var resume = new TaskCompletionSource();
        bool delayed = false, denied = false;
        int refreshes=0;
        async Task Serve()
        {
            while(true)
            {
                using var client=await site.AcceptTcpClientAsync();
                using var stream=client.GetStream();
                using var reader=new StreamReader(stream);
                string? path=(await reader.ReadLineAsync())?.Split(' ')[1];
                while(await reader.ReadLineAsync() is {Length:>0}){}
                externalRefresh=path=="/v1/magpie/quotas";
                if(externalRefresh)refreshes++;
                if (delayed && path?.StartsWith("/v1/magpie/quotas") == true)
                {
                    pending.SetResult();
                    await resume.Task;
                }
                if (denied)
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"));
                    continue;
                }
                object[] data=path switch {
                    "/v1/magpie/accounts"=>[Account("alpha"),Account("bravo")],
                    "/v1/magpie/quotas?kept=1&holds=0" or "/v1/magpie/quotas"=>cards,
                    _=>throw new Exception("unexpected wallet request")
                };
                var body=JsonSerializer.SerializeToUtf8Bytes(new {data});
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n"));
                await stream.WriteAsync(body);
            }
        }
        var server=Serve();
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> condition,string reason)
        {
            for(int i=0;i<150;i++)
            {
                home.UpdateLayout();
                if(server.IsCompleted)await server;
                if(condition())return;
                await Task.Delay(20);
            }
            throw new Exception(reason);
        }
        async Task Click(string name)
        {
            Button? FindAction()=>Find<Button>(home).FirstOrDefault(b=>b.IsVisible && b.IsEnabled && (b.Content as string==name || b.ToolTip as string==name));
            await Wait(()=>FindAction()!=null,"missing wallet action "+name);
            FindAction()!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        async Task Open()
        {
            home.WalletNow=()=>now;
            home.data=new Report {Time=now.LocalDateTime,Port=((IPEndPoint)site.LocalEndpoint).Port};
            home.Render();
            await Click("账号与额度");
            await Wait(()=>Shows("个额度窗口"),"account page did not load");
        }
        await Open();
        Check(!externalRefresh, "initial read uses local cache without vendor refresh");
        Check(Shows("a•••") && Shows("b•••") && Shows($"更新 {sample.LocalDateTime:MM-dd HH:mm}") && Shows("后重置") && !Shows("@example.invalid") && !Shows("估计可用"),
            "two verified wallet identities with actual sample time and reset, no early forecast");
        async Task Read(params object[] rows)
        {
            cards=rows;
            await Click("刷新额度");
            await Wait(()=>Shows("个额度窗口"),"refresh not completed");
        }
        sample=now.AddMinutes(-5);
        await Read(Card("bravo",Window("5 小时",42,reset)),Card("alpha",Window("5 小时",75,reset),Window("每周",80,reset)));
        await Read(cards);
        Check(!Shows("估计可用"),"two points and cached repeats cannot forecast");
        now=now.AddMinutes(5);
        sample=now;
        await Read(Card("alpha",Window("每周",70,reset),Window("5 小时",45,reset)),Card("bravo",Window("5 小时",24,reset)));
        Check(Find<TextBlock>(home).Count(t=>t.Text.Contains("估计可用"))==1 && Shows("估计可用 22.5 分钟") && Shows("15–45 分钟") && Shows("3 个样本") && Shows("预计不足"),
            "only alpha five-hour quota has 15 minutes of consumption at median 2 points/minute");
        Find<TextBox>(home).Single(t=>t.ToolTip as string=="预计任务时长（分钟）").Text="10";
        Check(Shows("预计够用"),"task duration updates risk");
        Find<TextBox>(home).Single(t=>t.ToolTip as string=="预计任务时长（分钟）").Text="180";
        Check(Shows("任务跨重置") && Shows("预计不足"),"crossing reset does not hide early exhaustion");
        now=sample.AddMinutes(16);
        home.Render();
        await Wait(()=>Shows("个额度窗口"),"clock refresh did not settle");
        Check(!Shows("估计可用") && Shows("已过期") && Shows("45%"),"expired data retains only current reading");
        async Task Measure(double amount,int elapsed=8)
        {
            now=now.AddMinutes(elapsed);
            sample=now;
            await Read(Card("alpha",Window("5 小时",amount,reset)));
        }
        await Measure(90);
        Check(!Shows("估计可用"),"refill discards old slope");
        await Measure(80);
        await Measure(70,6);
        Check(!Shows("估计可用"),"fourteen-minute trace too short");
        await Measure(65,1);
        Check(Shows("估计可用 39 分钟"),"median suppresses single fast interval");
        await Measure(62,-1);
        Check(!Shows("估计可用") && Shows("倒退"),"clock rollback invalidates estimate");
        reset=now.AddHours(6);
        await Measure(62);
        await Measure(62);
        await Measure(62);
        Check(!Shows("估计可用"),"new cycle without consumption cannot forecast");
        await Read(new {provider="codex",name="ChatGPT",kind="subscription",readAt=sample,windows=new[]{Window("5 小时",59,reset)}});
        Check(Shows("账号待确认") && !Shows("估计可用"),"platform-only reading cannot borrow a subscription");
        await Measure(50);
        await Measure(40);
        await Measure(30);
        Check(Shows("估计可用 24 分钟"),"fresh cycle recovered");
        home.Close();
        home=openHome();
        await Open();
        Check(Shows("估计可用 24 分钟"),"fresh forecast remains after reopening");
        var vault=Path.Combine(folder,"Mobius","Private");
        var store=Path.Combine(vault,"wallet.dat");
        Check(File.Exists(store) && !Encoding.UTF8.GetString(File.ReadAllBytes(store)).Contains("alpha"),"private sample ledger");
        var notices=new List<(string Message,Action Open)>();
        home.WalletNotice=(message,open)=>notices.Add((message,open));
        now=sample=now.AddMinutes(3);
        await Read(Card("alpha",Window("5 小时",15,reset),Window("每周",10,reset)),Card("bravo",Window("5 小时",9,reset)));
        Check(notices.Count==3 && notices.All(n=>!n.Message.Contains('%') && !n.Message.Contains("•••")),"one discreet notice for each low account window");
        notices[2].Open();
        await Wait(()=>Shows("提醒定位 · b•••") && Shows("5 小时"),"wrong account after notification click");
        await Read(cards);
        await Measure(21);
        await Measure(12);
        Check(notices.Count==3,"no repeat on cached result or refill in same cycle");
        home.Close();
        home=openHome();
        home.WalletNotice=(message,open)=>notices.Add((message,open));
        await Open();
        Check(notices.Count==3,"notice survives restart");
        reset=reset.AddHours(5);
        await Measure(15);
        Check(notices.Count==4,"new reset permits one fresh notice");
        await Click("关闭额度提醒");
        reset=reset.AddHours(5);
        await Measure(9);
        Check(notices.Count==4 && Shows("已关闭"),"disabled alerts remain off after refresh");
        var usage=Path.Combine(Directory.CreateDirectory(WorkspaceImport.Current).FullName,"usage.jsonl");
        string Call(int day,string? account,int tries=1,bool handoff=false)=>JsonSerializer.Serialize(new {
            t=now.AddDays(day-8),provider="codex",providerAccount=account,tries,handed_on=handoff
        });
        File.WriteAllLines(usage,[Call(1,"alpha"),Call(1,"bravo"),Call(4,"alpha",3),Call(4,"alpha",1,true),
            Call(5,""),Call(7,null),Call(0,"alpha"),"{"]);
        await Read(cards);
        await Wait(()=>Shows("3 次调用") && Shows("2 个活跃日"),"incorrect monthly attributable calls or platform active days");
        Check(Shows("重试 2 次") && Shows("未归属 2 次") && Shows("缺少样本 6 天") && Shows("解析失败 1 条") && Shows("日均待登记"),
            "retries, unassigned records, malformed records and missing dates are explicit");
        TextBox Amount()=>Find<TextBox>(home).Single(t=>t.ToolTip as string=="平台月费");
        ComboBox Currency()=>Find<ComboBox>(home).Single(t=>t.ToolTip as string=="月费币种");
        var previous=File.ReadAllBytes(store);
        Check(Find<TextBox>(home).Any(t=>t.ToolTip as string=="平台月费"),"editable monthly fee");
        Currency().SelectedItem="CNY";
        Amount().Text="90";
        await Click("取消编辑");
        Check(Amount().Text=="" && previous.SequenceEqual(File.ReadAllBytes(store)),"cancel leaves no price");
        Currency().SelectedItem="CNY";
        Amount().Text="-3";
        await Click("保存月费");
        Check(Shows("有效月费") && previous.SequenceEqual(File.ReadAllBytes(store)),"invalid fee rejected");
        Amount().Text="90";
        await Click("保存月费");
        await Click("保存月费");
        Check(Shows("CNY 45.00 / 活跃日") && Shows("CNY 90.00") && !Encoding.UTF8.GetString(File.ReadAllBytes(store)).Contains("CNY"),"price and exact active-day denominator confirmed on repeat");
        await Click("上月");
        await Wait(()=>Shows("2026-02") && Shows("1 次调用"),"billing month did not change");
        Check(!Shows("CNY 45.00") && Amount().Text=="","fees never leak across months");
        Amount().Text="20";
        await Click("保存月费");
        Check(Shows("USD 20.00 / 活跃日"),"independent monthly currency");
        await Click("上月");
        await Wait(()=>Shows("0 个活跃日"),"missing month empty state");
        Amount().Text="20";
        await Click("保存月费");
        Check(Shows("日均待核实") && !Shows("USD 0.00 / 活跃日"),"no active days yields no daily cost");
        home.Close();
        home=openHome();
        await Open();
        await Wait(()=>Shows("CNY 45.00 / 活跃日"),"monthly fee not restored after restart");
        var legacy=Path.Combine(vault,"subscriptions.dat");
        Desk.Save(legacy,new {codex=new {Monthly=19.99m,Seen=now}});
        var original=File.ReadAllBytes(legacy);
        await Click("上月");
        await Click("上月");
        await Click("上月");
        await Wait(()=>Shows("2025-12") && Shows("0 个活跃日"),"month navigation race");
        Check(Shows("旧版月费 USD 19.99") && Amount().Text=="" && original.SequenceEqual(File.ReadAllBytes(legacy)),"legacy monthly fee is visible but requires billing period confirmation");
        home.HideProjects=true;
        home.Render();
        home.UpdateLayout();
        Check(Shows("账号与额度已隐藏") && !Shows("9%") && !Shows("a•••"),"hidden account identifiers and balances");
        home.HideProjects=false;
        home.Render();
        var beforeVersion=File.ReadAllBytes(store);
        Desk.Save(store,new {Version=22});
        var future=File.ReadAllBytes(store);
        await Measure(6);
        Check(Shows("钱包版本较新") && future.SequenceEqual(File.ReadAllBytes(store)),"unknown wallet version read only");
        File.WriteAllBytes(store,beforeVersion);
        reset=now.AddHours(4);
        await Measure(92);
        Check(!Shows("钱包版本较新"),"wallet read recovers after a supported file is restored");
        await Measure(83);
        await Measure(75);
        now=sample=now.AddMinutes(8);
        await Read(Card("alpha",Window("5 小时",65,reset),Window("每周",30,reset.AddDays(1))),
            Card("bravo",Window("5 小时",12,reset),Window("每周",25,reset.AddDays(2))));
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=840;
            home.SetTheme(dark);
            var selected=Find<Button>(home).Single(b=>b.ToolTip as string=="官方订阅");
            Check(selected.Background==Application.Current.FindResource("Selected"),"wallet navigation follows theme");
            await Wait(()=>Shows("CNY 45.00 / 活跃日"),"missing price after theme change");
            Find<ScrollViewer>(home).First(s=>s.ScrollableHeight>30).ScrollToEnd();
            await Task.Delay(100);
            Snapshot((FrameworkElement)home.Content,$"wallet-{width}-{(dark?"dark":"light")}");
        }
        Check(Shows("估计可用") && !Shows("@example.invalid"),"wallet visible in light and dark themes");
        Amount().Text="28";
        now=sample=now.AddMinutes(1);
        cards=[Card("alpha",Window("5 小时",58,reset))];
        await home.PollWallet();
        await Wait(()=>Shows("58%"),"automatic local quota cache poll did not update account display");
        Check(Amount().Text=="28" && !externalRefresh,"local cache poll preserves fee draft without a vendor refresh");
        await Click("开启额度提醒");
        home.page="用量";
        home.Render();
        home.WalletNotice=(message,open)=>notices.Add((message,open));
        now=sample=now.AddMinutes(2);
        cards=[Card("bravo",Window("每周",8,reset.AddDays(3)))];
        await home.PollWallet();
        Check(notices.Count==5 && home.page=="用量","background cache warning without leaving current page");
        notices[^1].Open();
        await Wait(()=>Shows("提醒定位 · b•••") && Shows("8%"),"background click must use new account snapshot");
        now=sample=now.AddMinutes(2);
        await Read(Card("bravo",Window("每周",5,reset.AddDays(3))),Card("bravo",Window("每周",4,reset.AddDays(3))));
        Check(Shows("窗口重复") && !Shows("估计可用") && notices.Count==5,"ambiguous duplicate windows never predict or alert");
        await Read(Card("unknown",Window("每周",1,reset.AddDays(3))));
        Check(Shows("账号待确认") && notices.Count==5,"unmatched account never alerts");
        await Read(Card("alpha",new {name="每周",remaining=100,notReadSince=now,resetsAt=reset}));
        Check(Shows("等待刷新") && !Shows("100%"),"unread reset never exposes fabricated full balance");
        var file=File.ReadAllBytes(store);
        using(var occupied=new FileStream(store,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            await Measure(35);
            Check(Shows("钱包记录未能核实"),"file conflict explained");
        }
        Check(file.SequenceEqual(File.ReadAllBytes(store)),"locked wallet is preserved");
        await Measure(30);
        Check(!Shows("钱包记录未能核实"),"file unlock recovery");
        await Read(Card("alpha",Window("5 小时",30,reset)),Card("bravo",Window("每周",60,reset)));
        delayed = true;
        cards = [Card("alpha",Window("5 小时",31,reset)),Card("bravo",Window("每周",61,reset))];
        int before=refreshes;
        await Click("刷新额度");
        await pending.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Button SelectWindow(string name)=>Find<Button>(home).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("查看窗口 · ChatGPT · "+name));
        SelectWindow("b•••").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        home.UpdateLayout();
        Check(Shows("正在读取账号与额度") && !Find<Button>(home).Any(b=>b.IsEnabled && b.ToolTip as string=="刷新额度"),
            "window selection keeps an explicit refresh busy");
        resume.SetResult();
        await Wait(()=>Shows("个额度窗口"),"refresh stuck after selection");
        Check(refreshes==before+1 && Find<Button>(home).Any(b=>System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("剩余额度 61%")),
            "one refresh updates the newly selected account");
        delayed=false;
        SelectWindow("a•••").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Read(Card("alpha",Window("5 小时",30,reset)),Card("bravo",Window("每周",60,reset)));
        pending=new();
        resume=new();
        delayed=true;
        cards = [Card("alpha",Window("5 小时",97,reset))];
        var poll = home.PollWallet();
        await pending.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var choose = Find<Button>(home).Single(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("查看窗口 · ChatGPT · b•••"));
        choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        resume.SetResult();
        await poll;
        home.UpdateLayout();
        Check(!Shows("97%") && Find<Button>(home).Any(b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("剩余额度 60%")),
            "late cache response cannot replace another selected account");
        delayed = false;
        denied = true;
        await home.PollWallet();
        home.UpdateLayout();
        Check(Shows("接口拒绝") && !Shows("60%") && !Shows("b•••"), "denial removes old account data");
    }
}
