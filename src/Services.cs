global using System.IO;
global using System.Diagnostics;
global using System.Text.Json;
using System.Net.Http;

namespace Mobius;

record CountRow(string Name, long Calls, long Tokens=0);
record Usage(long Calls, long Errors, long Input, long Output, long Sessions, CountRow[] Series, CountRow[] Models, CountRow[] Agents,
    long CacheRead=0, long CacheWrite=0, decimal? Cost=null, long Unpriced=0, long Timed=0, long WaitMs=0, string Bucket="")
{
    public long Tokens => Input + Output + CacheRead + CacheWrite;
}
record ResourceItem(string Kind, string Name, string Targets);
static class Gateway
{
    internal record Subscription(string Provider,string Name,string Plan,bool Enabled,string? Reference=null,string Mask="")
    {
        internal string? LoginReference {get;init;}
    }

    // The gateway's pin is the only shared account identifier on accounts and quota cards.
    static string? AccountReference(JsonElement row,string provider)
    {
        if(provider.Length==0 || !row.TryGetProperty("pin",out var value) || value.ValueKind!=JsonValueKind.String)return null;
        string pin=value.GetString()!;
        if(!pin.StartsWith(provider+"/",StringComparison.Ordinal) || string.IsNullOrWhiteSpace(pin[(provider.Length+1)..]))return null;
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(pin)));
    }

    internal static async Task<Subscription[]> Accounts(int port)
    {
        using var document=JsonDocument.Parse(await Http.GetByteArrayAsync($"http://127.0.0.1:{port}/v1/magpie/accounts"));
        return ParseAccounts(document.RootElement);
    }

    internal static Subscription[] ParseAccounts(JsonElement response)
    {
        var rows=response.GetProperty("data");
        if(rows.ValueKind==JsonValueKind.Null) return Array.Empty<Subscription>();
        return rows.EnumerateArray()
            .Where(item=>item.GetProperty("kind").GetString()=="account")
            .Select(item=> {
                string provider=item.GetProperty("provider").ToString();
                string? reference=AccountReference(item,provider);
                string login=item.TryGetProperty("user",out var user)?user.ToString().Trim():"";
                string initial=login.Length>0 && char.IsAsciiLetterOrDigit(login[0])?login[..1]:"";
                return new Subscription(provider,item.TryGetProperty("providerName",out var name)?name.ToString():provider,
                    item.TryGetProperty("plan",out var plan)?plan.ToString():"",item.GetProperty("on").GetBoolean(),reference,
                    reference==null?"账号待确认":initial+"••• · "+reference[..6])
                    {LoginReference=OfficialLogin.Identity(provider,login,null).Reference};
            })
            .ToArray();
    }

    internal record WindowQuota(string Name, double? Remaining, string Value, DateTimeOffset? Reset,string Lane="",string Pool="")
    {
        internal string Key {get;}=JsonSerializer.Serialize(new[]{Name,Lane,Pool});
    }
    internal record Quota(string Provider,string Name,string Plan,WindowQuota[] Windows,bool Failed,
        string? Reference=null,DateTimeOffset? ReadAt=null)
    {
        internal Subscription? Owner(Report report)
        {
            if(Reference==null || report.AccountError.Length>0 || report.QuotaError.Length>0)return null;
            var matches=(report.Subscriptions??[]).Where(a=>a.Provider==Provider && a.Reference==Reference).Take(2).ToArray();
            return matches.Length==1?matches[0]:null;
        }
    }

    public static async Task<Quota[]> Quotas(int port,bool refresh,bool includeBalances=false)
    {
        if(port<1)throw new IOException();
        using var http=new HttpClient(new HttpClientHandler { UseProxy=false,AllowAutoRedirect=false }) { Timeout=TimeSpan.FromSeconds(17) };
        var suffix=refresh?"":"?kept=1&holds=0";
        using var doc=JsonDocument.Parse(await http.GetByteArrayAsync($"http://127.0.0.1:{port}/v1/magpie/quotas{suffix}"));
        return ParseQuotas(doc.RootElement,includeBalances);
    }

    internal static Quota[] ParseQuotas(JsonElement response,bool includeBalances=false)
    {
        var rows=response.GetProperty("data");
        if(rows.ValueKind==JsonValueKind.Null)return Array.Empty<Quota>();
        static string Field(JsonElement item,string name)=>item.TryGetProperty(name,out var value)?value.ToString():"";
        var results=new List<Quota>();
        foreach(var entry in rows.EnumerateArray())
        {
            if(!includeBalances && Field(entry,"kind") is "balance" or "plan") continue;
            var spans = new List<WindowQuota>();
            if(includeBalances && Field(entry,"balance") is {Length:>0} balance)
                spans.Add(new("余额",null,balance,null));
            if(entry.TryGetProperty("windows",out var windows) && windows.ValueKind==JsonValueKind.Array)
            foreach(var window in windows.EnumerateArray())
            {
                DateTimeOffset? reset = DateTimeOffset.TryParse(Field(window,"resetsAt"),out var at) ? at : null;
                string value = Field(window,"display");
                double? remaining = null;
                if(Field(window,"notReadSince").Length>0) value="等待刷新";
                else if(Field(window,"unlimited")=="True") value="不限量";
                else if(Field(window,"balance").Length>0) value=Field(window,"balanceText");
                else if(Field(window,"text")!="True" && window.TryGetProperty("remaining",out var amount) &&
                    amount.ValueKind==JsonValueKind.Number && amount.TryGetDouble(out var pct) && pct is >=0 and <=100)
                {
                    remaining=pct;
                    value=$"{pct:0.#}%";
                }
                var span = new WindowQuota(Field(window,"name"),remaining,value.Length==0?"未知":value,reset,
                    Field(window,"lane"),Field(window,"pool"));
                // The engine already folds per-model rows into their pool windows. Only collapse
                // identical repeats here. Conflicting readings must still fail the uniqueness check.
                if (span.Pool.Length == 0 || !spans.Contains(span)) spans.Add(span);
            }
            var provider=Field(entry,"provider");
            string name=Field(entry,"name");
            var reference=Field(entry,"kind")=="subscription" && Field(entry,"from")==""?AccountReference(entry,provider):null;
            DateTimeOffset? readAt=DateTimeOffset.TryParse(Field(entry,"readAt"),out var read) ||
                DateTimeOffset.TryParse(Field(entry,"asOf"),out read)?read:null;
            results.Add(new(provider,name.Length>0?name:provider,Field(entry,"plan"),spans.ToArray(),
                Field(entry,"error").Length>0 || Field(entry,"readError").Length>0,reference,readAt));
        }
        return results.ToArray();
    }
    static string Data => WorkspaceImport.Current;
    static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 24 * 1024 * 1024 };

    internal static JsonDocument Read(string file,string? directory=null)
    {
        using var stream = System.IO.File.OpenRead(Path.Combine(directory ?? Data,file));
        if (stream.Length > 32 * 1024 * 1024) throw new InvalidDataException();
        return JsonDocument.Parse(stream);
    }

    [System.Runtime.InteropServices.DllImport("Mobius.Core.dll",EntryPoint="MobiusPort",ExactSpelling=true)]
    static extern int EnginePort();
    public static int Port()
    {
        var port=EnginePort();
        return port>0?port:throw new IOException("Mobius 网关未运行");
    }

    public static async Task<Usage> GetUsage(int port,string period)
    {
        using var response = await Http.GetAsync($"http://127.0.0.1:{port}/v1/magpie/usage?period={period}");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync());
        return ParseUsage(doc.RootElement);
    }

    internal static Usage ParseUsage(JsonElement root)
    {
        static long ReadCount(JsonElement row,string key) => row.TryGetProperty(key, out var value) ? value.GetInt64() : 0;
        static long Tokens(JsonElement row) => ReadCount(row,"input") + ReadCount(row,"output") +
            ReadCount(row,"cache_read") + ReadCount(row,"cache_write");
        CountRow[] Rows(string key,string field)
        {
            if (!root.TryGetProperty(key,out var rows) || rows.ValueKind != JsonValueKind.Array) return Array.Empty<CountRow>();
            return rows.EnumerateArray().Select(r => new CountRow(r.TryGetProperty(field,out var name) ? name.ToString() : "其他", r.GetProperty("calls").GetInt64(), Tokens(r))).ToArray();
        }
        long Count(string field) => root.GetProperty(field).GetInt64();
        return new(Count("calls"),Count("errors"),Count("input"),Count("output"),Count("sessionCount"),Rows("series","label"),Rows("models","name"),Rows("agents","name"),
            ReadCount(root,"cache_read"),ReadCount(root,"cache_write"),
            root.TryGetProperty("cost",out var cost) && cost.TryGetDecimal(out var usd) ? usd : null,
            ReadCount(root,"unpriced"),ReadCount(root,"timed"),ReadCount(root,"ttft_ms"),
            root.TryGetProperty("bucket",out var bucket)?bucket.ToString():"");
    }

    internal static (int? Providers, int? Groups) ConfigurationCounts()
    {
        // Only counts leave this local read. The provider configuration may contain private fields.
        using var doc = Read("providers.json");
        int? Count(string key) => doc.RootElement.TryGetProperty(key, out var entries) && entries.ValueKind == JsonValueKind.Array &&
            entries.EnumerateArray().All(e => e.ValueKind == JsonValueKind.Object) ? entries.GetArrayLength() : null;
        int? providers = Count("providers");
        return (providers, providers.HasValue && !doc.RootElement.TryGetProperty("groups",out _) ? 0 : Count("groups"));
    }

    public static List<ResourceItem> Library()
    {
        using var doc = Read("library.json");
        var items = new List<ResourceItem>();
        foreach (var (key, kind) in new[] { ("mcp","MCP"), ("skills","技能"), ("subagents","子代理") })
        {
            if (!doc.RootElement.TryGetProperty(key,out var rows) || rows.ValueKind != JsonValueKind.Array) continue;
            foreach (var row in rows.EnumerateArray())
            {
                var agents = row.TryGetProperty("agents",out var targets) && targets.ValueKind == JsonValueKind.Array
                    ? string.Join(" · ",targets.EnumerateArray().Where(a=>a.ValueKind==JsonValueKind.String).Select(a => a.GetString())) : "";
                if (row.TryGetProperty("name",out var name)) items.Add(new(kind,name.ToString(),agents));
            }
        }
        return items;
    }

}

class Report
{
    public int Port;
    public Usage? Stats;
    public NetworkInfo? Network;
    public Gateway.Subscription[]? Subscriptions;
    public Gateway.Quota[]? Quotas;
    public string AccountError="", QuotaError="";

    public async Task LoadSubscriptions(bool refresh=false)
    {
        async Task ReadAccounts()
        {
            try { Subscriptions=await Gateway.Accounts(Port); AccountError=""; }
            catch(Exception ex) { AccountError=Error(ex); }
        }
        async Task ReadQuotas()
        {
            try { Quotas=await Gateway.Quotas(Port,refresh); QuotaError=""; }
            catch(Exception ex) { QuotaError=Error(ex); }
        }
        await Task.WhenAll(ReadAccounts(), ReadQuotas());
    }
    public List<ResourceItem>? Items;
    public string GatewayError = "", NetworkError = "", LibraryError = "";
    public DateTime Time;
    public static string Error(Exception e) => e switch {
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden } => "接口拒绝 · 检查授权",
        HttpRequestException { StatusCode: not null } http => $"接口响应 {(int)http.StatusCode}",
        HttpRequestException => "接口未连接", TimeoutException or OperationCanceledException => "连接超时",
        FileNotFoundException or DirectoryNotFoundException => "未找到本地配置", UnauthorizedAccessException => "读取权限不足",
        InvalidDataException or InvalidOperationException or JsonException or KeyNotFoundException => "数据格式不兼容",
        _ => "接口不可用"
    };
    public static async Task<Report> Load(string period)
    {
        var result = new Report();
        async Task ReadNetwork()
        {
            try { using var net = Clash.Connect(); result.Network = await net.Read(); }
            catch (Exception ex) { result.NetworkError = Report.Error(ex); }
        }
        async Task ReadGateway()
        {
            try
            {
                result.Port = Gateway.Port();
                result.Stats = await Gateway.GetUsage(result.Port,period);
            }
            catch (Exception ex) { result.GatewayError = Report.Error(ex); }
        }
        var ports = Task.WhenAll(ReadGateway(),ReadNetwork());
        try { result.Items = Gateway.Library(); } catch (Exception ex) { result.LibraryError = Error(ex); }
        await ports;
        result.Time = DateTime.Now;
        return result;
    }
}
