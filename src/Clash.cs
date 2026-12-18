using System.IO.Pipes;
using System.Net.Http;
using System.Net.Http.Json;

namespace Mobius;

record Selector(string Name, string Current, string[] Options, string Kind="Selector");
record NodeInfo(string Protocol,bool Udp,bool Xudp,int? Delay);
record NetworkInfo(string Version, string Mode, int Port, string Transport, Selector[] Groups)
{
    public Dictionary<string,NodeInfo> Nodes { get; init; } = new();
    public bool Tun { get; init; }
    internal int Generation {get;init;}
    public bool IPv6 { get; init; }
    public string LogLevel { get; init; } = "info";
}
record NetworkEntry(string Title,string Detail,string? Id=null);
record Traffic(long Up,long Down,NetworkEntry[] Connections);

sealed class Clash : IDisposable
{
    readonly HttpClient http;
    readonly string transport;

    internal Clash(HttpClient client, string transport)
    {
        http = client;
        this.transport = transport;
    }

    public static Clash Connect()
    {
        if(!LocalNetwork.Running) throw new IOException("线路未启动");
        return ConnectPipe(LocalNetwork.Pipe);
    }

    internal static Clash ConnectPipe(string pipe)
    {
        const string prefix = @"\\.\pipe\mobius-";
        if(!pipe.StartsWith(prefix,StringComparison.Ordinal) || !Guid.TryParseExact(pipe[prefix.Length..],"N",out _))
            throw new InvalidDataException();
        var handler = new SocketsHttpHandler { UseProxy=false, AllowAutoRedirect=false, UseCookies=false };
        handler.ConnectCallback = async (_, ct) => {
            var stream = new NamedPipeClientStream(".", pipe[9..], PipeDirection.InOut, PipeOptions.Asynchronous,
                System.Security.Principal.TokenImpersonationLevel.Identification);
            try { await stream.ConnectAsync(2500,ct); return stream; }
            catch { stream.Dispose(); throw; }
        };
        var client = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1"), Timeout = TimeSpan.FromSeconds(4),
            MaxResponseContentBufferSize = 16 * 1024 * 1024 };
        return new Clash(client,"Windows 命名管道");
    }

    async Task<JsonDocument> Get(string path) => JsonDocument.Parse(await http.GetByteArrayAsync(path).ConfigureAwait(false));

    public async Task<NetworkEntry[]> Rules()
    {
        using var doc=await Get("/rules").ConfigureAwait(false);
        return doc.RootElement.GetProperty("rules").EnumerateArray().Select(rule=>new NetworkEntry(
            $"{rule.GetProperty("type")}  {rule.GetProperty("payload")}",rule.GetProperty("proxy").ToString())).ToArray();
    }

    public async Task<(long Up,long Down,int Count)> TrafficTotals()
    {
        using var doc=await Get("/connections").ConfigureAwait(false);
        var root=doc.RootElement;
        var connections=root.GetProperty("connections");
        return (root.GetProperty("uploadTotal").GetInt64(),root.GetProperty("downloadTotal").GetInt64(),
            connections.ValueKind==JsonValueKind.Array?connections.GetArrayLength():0);
    }

    public async Task<Traffic> Connections()
    {
        using var doc=await Get("/connections").ConfigureAwait(false);
        var root=doc.RootElement;
        var rows=new List<NetworkEntry>();
        if(root.GetProperty("connections") is {ValueKind:JsonValueKind.Array} entries)
        foreach(var entry in entries.EnumerateArray())
        {
            var meta=entry.GetProperty("metadata");
            var host=meta.GetProperty("host").ToString();
            if(host.Length==0)host=meta.GetProperty("destinationIP").ToString();
            var route=string.Join(" → ",entry.GetProperty("chains").EnumerateArray().Select(c=>c.ToString()));
            rows.Add(new($"{host}:{meta.GetProperty("destinationPort")}",$"{meta.GetProperty("network")} · {route} · {entry.GetProperty("rule")}",entry.GetProperty("id").GetString()));
        }
        return new(root.GetProperty("uploadTotal").GetInt64(),root.GetProperty("downloadTotal").GetInt64(),rows.ToArray());
    }

    public async Task Disconnect(string? id)
    {
        if(id!=null && !Guid.TryParse(id,out _)) throw new InvalidDataException();
        using var response=await http.DeleteAsync(id==null?"/connections":"/connections/"+id);
        response.EnsureSuccessStatusCode();
    }

    public async Task<int> Delay(string name,CancellationToken cancellation=default,string site="https://www.gstatic.com/generate_204")
    {
        if(name is "" or "." or "..")throw new InvalidDataException();
        var target=Uri.EscapeDataString(site);
        var path=$"/proxies/{Uri.EscapeDataString(name)}/delay?url={target}&timeout=3000";
        using var doc=JsonDocument.Parse(await http.GetByteArrayAsync(path,cancellation));
        return doc.RootElement.GetProperty("delay").GetInt32();
    }

    internal async Task<RouteSample> SampleService(string node,string url,CancellationToken token)
    {
        if(node is "" or "." or "..")throw new InvalidDataException();
        var path="/proxies/"+Uri.EscapeDataString(node);
        var query=$"/delay?url={Uri.EscapeDataString(url)}&timeout=3000&expected=200-399";
        using var response=await http.GetAsync(path+query,token);
        if(response.StatusCode==System.Net.HttpStatusCode.GatewayTimeout)return new(DateTimeOffset.UtcNow,0,RouteResult.Timeout);
        if(response.StatusCode==System.Net.HttpStatusCode.ServiceUnavailable)return new(DateTimeOffset.UtcNow,0,RouteResult.Unreachable);
        response.EnsureSuccessStatusCode();
        using var value=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        int delay=value.RootElement.GetProperty("delay").GetInt32();
        // v1.19.35 reports transport delay even for an unexpected HTTP response.
        // Read the one request's expected-status match in the isolated controller.
        using var details=JsonDocument.Parse(await http.GetByteArrayAsync(path,token));
        var history=details.RootElement.GetProperty("extra").GetProperty(url).GetProperty("history");
        if(history.GetArrayLength()!=1 || delay<=0)throw new InvalidDataException();
        var accepted=history[0].GetProperty("delay").GetInt32()==delay;
        return new(DateTimeOffset.UtcNow,delay,accepted?RouteResult.Accepted:RouteResult.Declined);
    }

    public async Task<NetworkInfo> Read()
    {
        int generation=LocalNetwork.Generation;
        using var version = await Get("/version");
        using var settings = await Get("/configs");
        using var proxies = await Get("/proxies").ConfigureAwait(false);
        var groups=new List<Selector>();
        var nodes=new Dictionary<string,NodeInfo>();
        static bool Flag(JsonElement obj,string key) => obj.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.True;
        foreach(var row in proxies.RootElement.GetProperty("proxies").EnumerateObject())
        {
            var node=row.Value;
            var type=node.GetProperty("type").ToString();
            int? delay=null;
            if(node.TryGetProperty("history",out var history) && history.ValueKind==JsonValueKind.Array && history.GetArrayLength()>0)
            {
                var last=history[history.GetArrayLength()-1];
                if(last.TryGetProperty("delay",out var value) && value.TryGetInt32(out int ms)) delay=ms;
            }
            nodes[row.Name]=new(type,Flag(node,"udp"),Flag(node,"xudp"),delay);
            if(!node.TryGetProperty("all",out var options) || options.ValueKind!=JsonValueKind.Array || options.GetArrayLength()==0) continue;
            var current=node.TryGetProperty("now",out var selected)?selected.ToString():"";
            groups.Add(new(row.Name,current,options.EnumerateArray().Select(v=>v.ToString()).ToArray(),type));
        }
        var config=settings.RootElement;
        return new(version.RootElement.GetProperty("version").ToString(),config.GetProperty("mode").ToString(),
            config.GetProperty("mixed-port").GetInt32(),transport,groups.OrderBy(g=>g.Name=="GLOBAL").ThenBy(g=>g.Kind!="Selector").ToArray()) {
            Generation=generation,Nodes=nodes, IPv6=Flag(config,"ipv6"), LogLevel=config.GetProperty("log-level").ToString(),
            Tun=config.TryGetProperty("tun",out var tun) && tun.ValueKind==JsonValueKind.Object && Flag(tun,"enable")
        };
    }

    public async Task Configure(string option,object value)
    {
        if(option is not ("tun" or "ipv6" or "log-level")) throw new ArgumentException(nameof(option));
        using var message=new HttpRequestMessage(HttpMethod.Patch,"/configs") {
            Content=JsonContent.Create(new Dictionary<string,object>{{option,value}})
        };
        using var response=await http.SendAsync(message);
        response.EnsureSuccessStatusCode();
    }

    public async Task SetTun(bool enabled,string stack)
    {
        if(stack is not ("mixed" or "system" or "gvisor")) throw new InvalidDataException();
        var options=new Dictionary<string,object> {
            ["enable"]=enabled,["device"]="Mobius",["stack"]=stack,
            ["auto-route"]=true,["auto-detect-interface"]=true
        };
        await Configure("tun",options);
        try
        {
            if((await Read()).Tun!=enabled) throw new IOException("虚拟网卡状态未生效，请检查管理员权限与内核日志。");
        }
        catch
        {
            if(enabled) await Configure("tun",new {enable=false});
            throw;
        }
    }

    public async Task Change(string group,string target)
    {
        if (group is "." or ".." or "") throw new InvalidDataException();
        using var result = await http.PutAsJsonAsync("/proxies/" + Uri.EscapeDataString(group),new { name = target });
        result.EnsureSuccessStatusCode();
    }
    public async Task SetMode(string mode)
    {
        if(mode is not ("rule" or "global" or "direct"))throw new InvalidDataException();
        using var message=new HttpRequestMessage(HttpMethod.Patch,"/configs") { Content=JsonContent.Create(new {mode}) };
        using var response=await http.SendAsync(message);
        response.EnsureSuccessStatusCode();
        if((await Read()).Mode!=mode)throw new IOException("模式回读失败");
    }
    public void Dispose() => http.Dispose();
}
