using YamlDotNet.RepresentationModel;
using System.Text;
using System.Security.Cryptography;

namespace Mobius;

internal enum RouteResult {Accepted,Declined,Unreachable,Timeout}
internal sealed record RouteSample(DateTimeOffset At,int Delay,RouteResult Result);
internal sealed record RouteSummary(RouteSample Latest,int Count,double FailureRate,double? MedianMs);

internal sealed partial class ProjectCatalog
{
    internal static RouteSummary? RouteHistory(ProjectDiagnostics log,Guid subscription,string node,string site)
    {
        var key=RouteProbe.Key(subscription,node,site);
        if(!log.Routes.TryGetValue(key,out var samples) || samples.Count==0)return null;
        var usable=samples.Where(s=>s.Result==RouteResult.Accepted).Select(s=>s.Delay).Order().ToArray();
        int count=usable.Length;
        double? median=count==0?null:(usable[(count-1)/2]+usable[count/2])/2d;
        return new(samples[^1],samples.Count,(samples.Count-count)/(double)samples.Count,median);
    }
}

internal static class RouteProbe
{
    internal sealed class ProfileChanged : IOException;

    internal static string Key(Guid subscription,string node,string site)=>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {subscription,node,site})));

    // The live controller's delay API mutates health and can change automatic groups.
    // Only direct node definitions are copied. No listeners, providers, rules or TUN.
    static string Configuration(string pipe,string[] targets)
    {
        var yaml=new YamlStream();
        using(var input=File.OpenRead(LocalNetwork.Profile))
        {
            if(Convert.ToHexString(SHA256.HashData(input))!=LocalNetwork.ProfileDigest)throw new ProfileChanged();
            input.Position=0;
            using var textReader=new StreamReader(input);
            yaml.Load(textReader);
        }
        var profile=(YamlMappingNode)yaml.Documents.Single().RootNode;
        var nodes=new YamlSequenceNode();
        var selected=targets.ToHashSet();
        if(profile.Children.TryGetValue("proxies",out var definitions) && definitions is YamlSequenceNode proxies)
            foreach(var node in proxies.Children.OfType<YamlMappingNode>())
                if(node.Children.TryGetValue("name",out var name) && selected.Contains(name.ToString()) && !node.Children.ContainsKey("dialer-proxy"))nodes.Add(node);
        var options=new YamlMappingNode {
            {"external-controller-pipe",pipe},{"log-level","silent"},{"unified-delay","false"},
            {"proxies",nodes},{"profile",new YamlMappingNode {{"store-selected","false"}}}
        };
        using var text=new StringWriter();
        new YamlStream(new YamlDocument(options)).Save(text,false);
        return text.ToString();
    }

    internal static async Task Run(string[] nodes,string url,Func<bool> allowed,Action<string,RouteSample?> completed,CancellationToken token)
    {
        var id=Guid.NewGuid().ToString("N");
        var pipe=@"\\.\pipe\mobius-"+id;
        var folder=Directory.CreateDirectory(Path.Combine(LocalNetwork.Folder,"probe-"+id)).FullName;
        try
        {
            var config=Configuration(pipe,nodes);
            using var verified=LocalNetwork.VerifiedCore();
            var start=LocalNetwork.CoreStart(folder,"-");
            start.RedirectStandardInput=true;
            start.StandardInputEncoding=new UTF8Encoding(false);
            token.ThrowIfCancellationRequested();
            using var process=Process.Start(start)??throw new IOException();
            try
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                await process.StandardInput.WriteLineAsync(config.AsMemory(),token);
                process.StandardInput.Close();
                using var api=Clash.ConnectPipe(pipe);
                NetworkInfo available;
                var startup=Stopwatch.StartNew();
                while(true)
                {
                    await Task.Delay(100,token);
                    if(process.HasExited)throw new IOException();
                    try
                    {
                        available=await api.Read().WaitAsync(token);
                        if(available.Nodes.ContainsKey("DIRECT"))break;
                    }
                    catch(System.Net.Http.HttpRequestException) when(startup.ElapsedMilliseconds<3500) { }
                    if(startup.ElapsedMilliseconds>=3500)throw new TimeoutException();
                }
                await Parallel.ForEachAsync(nodes,new ParallelOptions {MaxDegreeOfParallelism=4,CancellationToken=token},async (node,cancel)=> {
                    if(!allowed())throw new OperationCanceledException();
                    var sample=available.Nodes.ContainsKey(node)?await api.SampleService(node,url,cancel):null;
                    completed(node,sample);
                });
            }
            finally
            {
                if(!process.HasExited)process.Kill(true);
                await process.WaitForExitAsync();
            }
        }
        finally {Directory.Delete(folder,true);}
    }
}
