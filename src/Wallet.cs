namespace Mobius;
public partial class Shell
{
    internal static Dictionary<string,(int Calls,int Days)> MonthSummary(string path,DateTime month)=>
        MonthlyUsage.Read(path,month).Platforms.Where(p=>p.Value.Calls>0)
            .ToDictionary(p=>p.Key,p=>(p.Value.Calls,p.Value.Days.Count));

    Func<Task>? pollAccounts;
    bool readingWallet;
    internal async Task PollWallet()
    {
        if(readingWallet || data.Port<1 || quitting || HideProjects)return;
        readingWallet=true;
        try
        {
            if(page=="账号" && pollAccounts!=null)await pollAccounts();
            else
            {
                var snapshot=data;
                var cached=new Report {Port=snapshot.Port};
                await cached.LoadSubscriptions();
                if(snapshot.Port==data.Port && !quitting && page!="账号" && !HideProjects)ObserveWallet(cached);
            }
        }
        finally {readingWallet=false;}
    }

    void WelcomeAccount()
    {
        data.Quotas=null;
        data.Subscriptions=null;
        if(MessageBox.Show(this,"授权已完成。现在为本地客户端分配 MCP、技能和子代理吗？","选择资源",MessageBoxButton.YesNo)==MessageBoxResult.Yes)Go("资源库");
        else Go("账号");
    }
    FrameworkElement SubscriptionSummary()
    {
        if (HideProjects) return Txt("账号与额度已隐藏", 13, "Muted");
        var list = Stack();
        var snap = data;
        void Paint()
        {
            list.Children.Clear();
            var low = LowestAllowance(snap, WalletNow());
            list.Children.Add(Pair(Txt(low == null ? "订阅额度" : "最低余量", 14, "Ink", true),
                Btn("账号与额度", () => { selectedAllowance = low?.Key; Go("账号"); }, "link")));
            if (low == null)
            {
                string message = snap.AccountError.Length + snap.QuotaError.Length > 0 ? "读取失败，请检查本机网关" :
                    snap.Subscriptions is { Length: 0 } ? "尚未添加订阅" :
                    snap.Quotas is { Length: > 0 } ? "余量待核实，请检查窗口与更新时间" :
                    snap.Port < 1 ? "网关离线，暂无额度" : snap.Quotas == null ? "正在读取本机额度…" : "暂无额度记录";
                list.Children.Add(Txt(message, 12, "Muted"));
                return;
            }
            var lines = Stack(Single(low.Account, 12, "Ink", true), Txt(low.Title, 12),
                Txt(low.Window.Reset is {} end ? $"{end.LocalDateTime:MM-dd HH:mm} 重置" : "重置时间未知", 12, "Muted"));
            lines.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel();
            row.Children.Add(AllowanceRing(low.Window, 66));
            row.Children.Add(lines);
            list.Children.Add(row);
        }
        Paint();
        if (!PreviewData && snap.Port > 0 && snap.Quotas == null) list.Loaded += async (_, _) => {
            var cached = new Report { Port = snap.Port };
            await cached.LoadSubscriptions();
            if (snap != data || !list.IsVisible || page != "总览" || HideProjects) return;
            snap.Subscriptions = cached.Subscriptions;
            snap.Quotas = cached.Quotas;
            snap.AccountError = cached.AccountError;
            snap.QuotaError = cached.QuotaError;
            ObserveWallet(snap);
            Paint();
        };
        return list;
    }
    FrameworkElement FeeEditor(string period,string provider,MonthlyFee? saved,int days)
    {
        var amount=new TextBox {Width=88,MaxLength=10,VerticalContentAlignment=VerticalAlignment.Center,ToolTip="平台月费"};
        var currency=Picker(["USD","CNY","EUR","GBP","HKD","JPY","CAD","AUD","SGD","TWD","KRW","INR"],saved?.Currency??"USD");
        currency.ToolTip="月费币种";
        System.Windows.Automation.AutomationProperties.SetName(currency,"月费币种");
        System.Windows.Automation.AutomationProperties.SetName(amount,"平台月费");
        var summary=Txt("",13,"Blue",true);
        void Reset()
        {
            amount.Text=saved?.Amount.ToString("0.##")??"";
            currency.SelectedItem=saved?.Currency??"USD";
            summary.Text=saved==null?"日均待登记":$"月费 {saved.Currency} {saved.Amount:0.00} · "+
                (days==0?"日均待核实":$"{saved.Currency} {saved.Amount/days:0.00} / 活跃日");
        }
        Reset();
        var save=Btn("保存月费",()=> {
            if(!decimal.TryParse(amount.Text,System.Globalization.NumberStyles.AllowDecimalPoint,null,out decimal value) ||
                value<0 || value>9999999.99m || decimal.Round(value,2)!=value || currency.SelectedItem is not string code)
            {
                Notify("请填写有效月费，最多保留两位小数。");
                return;
            }
            try
            {
                var ledger=WalletLedger.Read(WalletFile);
                if(!ledger.Fees.TryGetValue(period,out var fees))ledger.Fees[period]=fees=new();
                if(fees.GetValueOrDefault(provider)!=saved){Notify("月费已变化，请刷新核对。");return;}
                var next=new MonthlyFee(value,code);
                if(next!=saved)
                {
                    fees[provider]=next;
                    ledger.Save(WalletFile);
                    saved=next;
                }
                Reset();
                Notify("月费已加密保存并核对。");
            }
            catch(Exception){Notify("月费保存未能核实，请检查本机存储后重试。");}
        },"soft");
        var input=Row(Txt("平台月费  ",12,"Muted"),currency,amount,save,Btn("取消编辑",()=>{Reset();Notify("");},"link"));
        return ActualWidth<900?Stack(summary,input):Pair(summary,input);
    }

    sealed record LegacyPlan(decimal Monthly);

    FrameworkElement Wallet(Report snap)
    {
        var today=WalletNow().LocalDateTime.Date;
        var month=new DateTime(today.Year,today.Month,1);
        var path=Path.Combine(WorkspaceImport.Current,"usage.jsonl");
        var providers=(snap.Subscriptions??[]).GroupBy(a=>a.Provider).ToDictionary(g=>g.Key,g=>g.First().Name);
        var report=Stack();
        var title=Txt("",14,"Ink",true);
        CancellationTokenSource? pending=null;
        var back=Btn("上月",()=>{},"link");
        var next=Btn("下月",()=>{},"link");
        back.Click+=(_,_)=>_=Load(-1);
        next.Click+=(_,_)=>_=Load(1);
        async Task Load(int delta)
        {
            pending?.Cancel();
            using var request=new CancellationTokenSource();
            pending=request;
            month=month.AddMonths(delta);
            string period=month.ToString("yyyy-MM",System.Globalization.CultureInfo.InvariantCulture);
            back.IsEnabled=month>DateTime.MinValue;
            next.IsEnabled=month.AddMonths(1)<=today;
            title.Text=period+"  ·  平台合计";
            report.Children.Clear();
            report.Children.Add(Txt("正在读取本机用量…",12,"Muted"));
            try
            {
                var selected=month;
                int through=Math.Min((today-selected).Days+1,DateTime.DaysInMonth(selected.Year,selected.Month));
                var usage=await Task.Run(()=>MonthlyUsage.Read(path,selected,request.Token,through));
                if(request.IsCancellationRequested || !report.IsLoaded)return;
                var fees=WalletLedger.Read(WalletFile).Fees.GetValueOrDefault(period)??new();
                report.Children.Clear();
                Dictionary<string,LegacyPlan> legacy=new();
                var old=Path.Combine(Vault,"subscriptions.dat");
                try { if(File.Exists(old))legacy=Desk.Load<Dictionary<string,LegacyPlan>>(old); }
                catch(Exception){report.Children.Add(Txt("旧版月费读取失败，可手动登记。",12,Rose.Ink));}
                var platforms=providers.Keys.Union(fees.Keys).Union(legacy.Keys).Union(usage.Platforms.Where(p=>p.Value.Calls>0).Select(p=>p.Key));
                foreach(var key in platforms)
                {
                    var stats=usage.Platforms.GetValueOrDefault(key)??new();
                    var name=providers.GetValueOrDefault(key)??"历史平台 · "+MonthlyUsage.PlatformCode(key);
                    var missing=Enumerable.Range(1,through).Except(stats.Days).ToArray();
                    string dates=missing.Length==0?"本月每日均有样本":$"缺少样本 {missing.Length} 天 · 日期 {string.Join("、",missing)}";
                    var row=Stack(Txt(name,14,"Ink",true),
                        Txt($"{stats.Calls} 次调用 · 重试 {stats.Retries} 次 · {stats.Days.Count} 个活跃日 · 未归属 {stats.Unknown} 次"),
                        Txt(dates,12,"Muted"),
                        FeeEditor(period,key,fees.GetValueOrDefault(key),stats.Days.Count));
                    if(!fees.ContainsKey(key) && legacy.GetValueOrDefault(key) is {Monthly:>0} plan)
                        row.Children.Add(Txt($"旧版月费 USD {plan.Monthly:0.00} · 原记录缺少账期，确认后可手动登记。",12,"Muted"));
                    row.Margin=new Thickness(6,6,6,10);
                    report.Children.Add(row);
                }
                if(report.Children.Count==0)report.Children.Add(Txt("该月暂无可归属的平台记录。"));
                report.Children.Add(Txt($"未归属合计 {usage.Platforms.Values.Sum(v=>v.Unknown)} 次 · 文件解析失败 {usage.Invalid} 条",12,"Muted"));
            }
            catch(OperationCanceledException){}
            catch(Exception)
            {
                if(request.IsCancellationRequested)return;
                report.Children.Clear();
                report.Children.Add(Pair(Txt("记录暂时不可读，请检查本机权限或钱包版本。",12,Rose.Ink),Btn("重试",()=>_=Load(0),"link")));
            }
            finally {if(pending==request)pending=null;}
        }
        report.Loaded+=(_,_)=>_=Load(0);
        report.Unloaded+=(_,_)=>pending?.Cancel();
        return Frame(Stack(Pair(Txt("月费记录",17,"Ink",true),Row(back,next)),title,report,
            Txt("日均费用按平台月费与活跃日计算，按量费用在用量页单独估算。",12,"Muted"),
            Row(Btn("查看按量费用",()=>Go("用量"),"link"), Btn("分配给客户端",()=>Go("资源库"),"link"))),"Field",16,20);
    }
}
