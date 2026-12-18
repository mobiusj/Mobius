namespace Mobius;

internal sealed record MonthlyFee(decimal Amount,string Currency);

internal sealed record WalletLedger(int Version,Dictionary<string,QuotaCycle> Cycles)
{
    public Dictionary<string,Dictionary<string,MonthlyFee>> Fees {get;init;}=new();
    public bool Muted {get;set;}
    public Dictionary<string,DateTimeOffset> Notified {get;init;}=new();

    internal static WalletLedger Read(string path)
    {
        if(!File.Exists(path))return new(1,new());
        var data=Desk.Load<WalletLedger>(path);
        if(data.Version!=1)throw new NotSupportedException();
        if(data.Fees==null || data.Fees.Values.Any(month=>month==null || month.Values.Any(f=>f==null || f.Amount<0 || f.Currency==null)) ||
            data.Notified==null || data.Cycles==null || data.Cycles.Values.Any(c=>c?.Samples==null || c.Samples.Count>128 ||
            c.Samples.Any(p=>p==null || p.Remaining is <0 or >100)))throw new InvalidDataException();
        return data;
    }

    internal void Save(string path)
    {
        Desk.Save(path,this);
        var saved=Read(path);
        if(!JsonSerializer.SerializeToUtf8Bytes(this).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(saved)))
            throw new IOException();
    }

    internal static string Key(Gateway.Quota quota,Gateway.WindowQuota window)=>quota.Reference+"/"+window.Key;

    internal bool Observe(Report report,DateTimeOffset now,List<string> alerts)
    {
        bool changed=false;
        foreach(var old in Cycles.Where(pair=>pair.Value.Reset<=now).ToArray())changed|=Cycles.Remove(old.Key);
        foreach(var old in Notified.Where(pair=>pair.Value<=now).ToArray())changed|=Notified.Remove(old.Key);
        var quotas=report.Quotas??[];
        foreach(var quota in quotas)
        {
            if(quota.Failed || quota.Owner(report)==null || quota.ReadAt is not {} time || time>now || now-time>TimeSpan.FromMinutes(15))continue;
            foreach(var window in quota.Windows)
            {
                if(window.Remaining is not double value || window.Reset is not {} end || end<=now || !Unique(quotas,quota,window))continue;
                string key=Key(quota,window);
                if(!Cycles.TryGetValue(key,out var cycle) || cycle.Reset!=end)Cycles[key]=cycle=new(end,[]);
                changed|=cycle.Observe(new(time,value));
                if(!Muted && value<=15 && cycle.Conflict==null && Notified.TryAdd(key+"/"+end.UtcTicks,end))
                {
                    changed=true;
                    alerts.Add(key);
                }
            }
        }
        return changed;
    }

    internal static bool Unique(Gateway.Quota[] quotas,Gateway.Quota quota,Gateway.WindowQuota window)=>
        !string.IsNullOrWhiteSpace(window.Name) && quotas.Where(q=>q.Reference==quota.Reference)
            .SelectMany(q=>q.Windows).Count(w=>w.Key==window.Key)==1;
}
