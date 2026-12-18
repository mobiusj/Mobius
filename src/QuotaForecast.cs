namespace Mobius;

internal sealed record QuotaPoint(DateTimeOffset Time,double Remaining);
internal sealed record QuotaCycle(DateTimeOffset Reset,List<QuotaPoint> Samples)
{
    public DateTimeOffset? Conflict {get;set;}

    internal bool Observe(QuotaPoint point)
    {
        var last=Samples.LastOrDefault();
        if(last==point || point.Time<=Conflict)return false;
        Conflict=null;
        if(last!=null && (last.Time>=point.Time || last.Remaining<point.Remaining))
        {
            Samples.Clear();
            if(last.Time>=point.Time)
            {
                Conflict=last.Time;
                return true;
            }
        }
        Samples.Add(point);
        if(Samples.Count>128)Samples.RemoveAt(0);
        return true;
    }

    internal string Forecast(DateTimeOffset now,int minutes)=>Forecast(now,minutes,out _);

    internal string Forecast(DateTimeOffset now,int minutes,out bool insufficient)
    {
        insufficient=false;
        if(Reset<=now || Samples.Count==0)return "";
        if(now<Samples[^1].Time)return "时间倒退，请核对时钟";
        if(now-Samples[^1].Time>TimeSpan.FromMinutes(15))return "样本已过期，请刷新额度";
        if(Samples.Count<3 || Samples[^1].Time-Samples[0].Time<TimeSpan.FromMinutes(15))return "";
        var rates=new List<double>();
        for(int i=1;i<Samples.Count;i++)
        {
            var first=Samples[i-1];
            var next=Samples[i];
            rates.Add((first.Remaining-next.Remaining)/(next.Time-first.Time).TotalMinutes);
        }
        rates.Sort();
        double median=(rates[(rates.Count-1)/2]+rates[rates.Count/2])/2;
        if(median<=0)return "";
        var latest=Samples[^1];
        double Duration(double rate)=>Math.Max(0,latest.Remaining/rate-(now-latest.Time).TotalMinutes);
        double estimate=Duration(median);
        string high=rates[0]==0?"上限未知":$"{Duration(rates[0]):0.#} 分钟";
        double untilReset=(Reset-now).TotalMinutes;
        insufficient=estimate<Math.Min(minutes,untilReset);
        string risk=minutes>=untilReset?
            (estimate<untilReset?"重置前预计不足 · 任务跨重置":"任务跨重置，届时复核"):
            minutes>estimate?"预计不足":"预计够用";
        var ending = estimate < untilReset ? $"预计耗尽 {now.AddMinutes(estimate).LocalDateTime:MM-dd HH:mm}" : "预计可用至重置";
        return $"估计可用 {estimate:0.#} 分钟 · {risk}\n{Samples.Count} 个样本 · {Duration(rates[^1]):0.#}–{high} · {ending}";
    }
}

public partial class Shell
{
    internal Func<DateTimeOffset> WalletNow {get;set;}=()=>DateTimeOffset.Now;
    internal Action<string,Action>? WalletNotice {get;set;}
    string WalletFile=>Path.Combine(Vault,"wallet.dat");

    WalletLedger? ObserveWallet(Report report)
    {
        if(PreviewData && IsolatedDirectory==null)return null;
        try
        {
            var ledger=WalletLedger.Read(WalletFile);
            var alerts=new List<string>();
            if(ledger.Observe(report,WalletNow(),alerts))ledger.Save(WalletFile);
            if(notice.Text.StartsWith("钱包版本较新") || notice.Text.StartsWith("钱包记录未能核实"))Notify("");
            foreach(var key in alerts)AlertQuota(key);
            return ledger;
        }
        catch(NotSupportedException){Notify("钱包版本较新，当前只读。请使用对应版本打开。");}
        catch(Exception){Notify("钱包记录未能核实，请检查本机加密与文件访问权限后重试。");}
        return null;
    }
    string taskMinutes="60";
}
