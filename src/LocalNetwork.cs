using YamlDotNet.RepresentationModel;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace Mobius;

static class LocalNetwork
{
    static Process? child;
    internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mobius","Network");
    internal static string Pipe { get; private set; } = "";
    internal static string Profile => Path.Combine(Folder,"profile.yaml");
    internal static string CoreFile => Path.Combine(AppContext.BaseDirectory,"engine","mihomo.exe");
    internal static bool HasCore => File.Exists(CoreFile);
    internal const string CoreHash="91252A65F22B21FE9185872F38B58E793C994BD2A3749DF2327612C827EEF292";
    internal static bool Running => child is {HasExited:false};
    internal static int Generation {get;private set;}
    internal static string ProfileDigest {get;private set;}="";
    internal static long Memory
    {
        get { var current=child; current?.Refresh(); return current?.WorkingSet64??0; }
    }
    internal static ProxyLease Proxy => new(Folder);
    internal static bool Elevated => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    internal static string StackName="mixed";
    internal static int Port=17897;
    internal static bool IPv6=true, Unified=true;
    internal static string Level="info";
    static string Preferences=>Path.Combine(Folder,"network.json");
    record Options(int Port,string StackName,bool IPv6,bool Unified,string Level);
    internal static void LoadOptions()
    {
        if(!File.Exists(Preferences))return;
        var settings=JsonSerializer.Deserialize<Options>(File.ReadAllBytes(Preferences));
        if(settings==null || settings.Port is <1024 or >65535 || settings.StackName is not ("mixed" or "system" or "gvisor") ||
            settings.Level is not ("info" or "warning" or "error" or "debug" or "silent")) throw new InvalidDataException();
        (Port,StackName,IPv6,Unified,Level)=(settings.Port,settings.StackName,settings.IPv6,settings.Unified,settings.Level);
    }
    internal static void SaveOptions()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(Preferences+".tmp",JsonSerializer.SerializeToUtf8Bytes(new Options(Port,StackName,IPv6,Unified,Level)));
        File.Move(Preferences+".tmp",Preferences,true);
    }
    internal static void RecoverProxy()
    {
        try { Proxy.Restore(); }
        catch { Record("系统代理恢复失败，请检查 Windows 代理设置"); }
    }
    static readonly object processGate=new();
    static readonly Queue<NetworkEntry> events=new();

    internal static void Record(string message,string source="操作")
    {
        lock(events)
        {
            if(events.Count>=1500) events.Dequeue();
            events.Enqueue(new(message,DateTime.Now.ToString("HH:mm:ss")+" · "+source));
        }
    }

    internal static void ClearLog() { lock(events)events.Clear(); }

    internal static string SafeLog(string line)
    {
        if(line.Contains("Start initial compatible provider ",StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Start initial provider ",StringComparison.OrdinalIgnoreCase))return "正在初始化线路来源";
        line=Regex.Replace(line,@"\x1B\[[0-9;]*m","");
        line=Regex.Replace(line,@"(?i)\b[a-z][a-z0-9+.-]*://\S+","[地址]");
        line=Regex.Replace(line,@"(?i)(?:[a-z]:[\\/]|\\\\)[^\r\n]+","[本地路径]");
        line=Regex.Replace(line,@"(?i)\b[\w.+-]+@[\w.-]+\.[a-z]{2,}\b","[邮箱]");
        line=Regex.Replace(line,@"(?i)\b(?:sk-|ghp_|bearer\s+)\S+","[已隐藏]");
        return Regex.Replace(line,@"(?i)(password|authorization|token|secret|uuid|api[-_]?key)\s*[:=].*","$1=[已隐藏]");
    }

    internal static NetworkEntry[] Events()
    {
        lock(events) return events.Reverse().ToArray();
    }

    internal static FileStream VerifiedCore()
    {
        if(!HasCore)throw new IOException("缺少内置线路内核，请重新安装 Mobius。");
        var file=File.Open(CoreFile,FileMode.Open,FileAccess.Read,FileShare.Read);
        try
        {
            if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file))!=CoreHash)
                throw new IOException("内置线路内核校验失败，请重新安装 Mobius。");
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    internal static ProcessStartInfo CoreStart(string folder,string file)
    {
        var info=new ProcessStartInfo(CoreFile) {
            WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(var key in info.Environment.Keys.Where(k=>k.StartsWith("CLASH_",StringComparison.OrdinalIgnoreCase)).ToArray()) info.Environment.Remove(key);
        var sid=WindowsIdentity.GetCurrent().User!.Value;
        info.Environment["LISTEN_NAMEDPIPE_SDDL"]=$"D:P(A;;GA;;;SY)(A;;GA;;;{sid})";
        foreach(var arg in new[]{"-d",folder,"-f",file})info.ArgumentList.Add(arg);
        return info;
    }

    static Process Launch(string file,bool test)
    {
        using var fileLock=VerifiedCore();
        var info=CoreStart(Folder,file);
        if(test)info.ArgumentList.Add("-t");
        var process=Process.Start(info) ?? throw new IOException("内置线路服务启动失败");
        process.EnableRaisingEvents=true;
        if(!test)process.Exited+=(_,_)=> {
            lock(processGate)
            {
                if(child!=process)return;
                DiscoveryRoute.ClearDiscoveryProxy();
                Record("线路进程已退出");
                RecoverProxy();
            }
        };
        void Log(object sender,DataReceivedEventArgs e)
        {
            if(!string.IsNullOrWhiteSpace(e.Data)) Record(SafeLog(e.Data),test?"校验":"内核");
        }
        process.OutputDataReceived+=Log;
        process.ErrorDataReceived+=Log;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    static string Sanitize(string input)
    {
        if(new FileInfo(input).Length>16*1024*1024)throw new InvalidDataException();
        var yaml=new YamlStream();
        using(var reader=File.OpenText(input)) yaml.Load(reader);
        if(yaml.Documents.Count!=1 || yaml.Documents[0].RootNode is not YamlMappingNode root)
            throw new InvalidDataException();
        foreach(string key in new[]{"external-controller","external-controller-tls","external-controller-unix","external-controller-pipe","external-ui","external-ui-url","external-doh-server","secret","listeners","tun","tunnels","redir-port","tproxy-port","port","socks-port","routing-mark","interface-name","authentication","dns","find-process-mode"})
            root.Children.Remove(key);
        root.Children["allow-lan"]=new YamlScalarNode("false");
        root.Children["bind-address"]=new YamlScalarNode("127.0.0.1");
        root.Children["mixed-port"]=new YamlScalarNode(Port.ToString());
        root.Children["ipv6"]=new YamlScalarNode(IPv6?"true":"false");
        root.Children["unified-delay"]=new YamlScalarNode(Unified?"true":"false");
        root.Children["log-level"]=new YamlScalarNode(Level);
        root.Children["tun"]=new YamlMappingNode { {"enable","false"},{"device","Mobius"},{"auto-detect-interface","true"},{"auto-route","true"},{"stack",StackName} };
        root.Children["external-controller-pipe"]=new YamlScalarNode(Pipe);
        using var output=new StringWriter();
        yaml.Save(output,false);
        return output.ToString();
    }

    static async Task Run(string runtime)
    {
        using(var config=File.OpenRead(runtime))ProfileDigest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(config));
        child=Launch(runtime,false);
        try
        {
            var startup=Stopwatch.StartNew();
            while(startup.Elapsed<TimeSpan.FromSeconds(10))
            {
                await Task.Delay(160);
                if(!Running)break;
                try
                {
                    using var api=Clash.ConnectPipe(Pipe);
                    var network=await api.Read();
                    if(network.Port==Port)
                    {
                        using var probe=new System.Net.Sockets.TcpClient();
                        await probe.ConnectAsync(System.Net.IPAddress.Loopback,Port);
                        return;
                    }
                }
                catch(Exception e) when(e is System.Net.Http.HttpRequestException or System.Net.Sockets.SocketException or TaskCanceledException)
                {
                    // The controller and mixed listener can become available at different times.
                }
            }
            throw new IOException($"线路启动失败，请检查配置和端口 {Port}");
        }
        catch { StopChild(); throw; }
    }

    internal static async Task<string> Start(string input,Guid? id=null,bool activate=true)
    {
        Record("校验线路配置");
        Directory.CreateDirectory(Folder);
        if(Pipe.Length==0) Pipe=@"\\.\pipe\mobius-"+Guid.NewGuid().ToString("N");
        string candidate=Path.Combine(Folder,"candidate.yaml");
        try
        {
            if(id==null && (input==Profile || input==Profile+".bak"))
            {
                using var reader=File.OpenText(input);
                if(Guid.TryParse(reader.ReadLine()?.Replace("# Mobius: ",""),out var previousId))id=previousId;
            }
            if(activate && !Running && Port==17897)
            {
                using var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,Port);
                try { listener.Start(); }
                catch(System.Net.Sockets.SocketException)
                {
                    using var free=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
                    free.Start();
                    Port=((System.Net.IPEndPoint)free.LocalEndpoint).Port;
                    Record($"默认端口被占用，已改用 {Port}");
                }
            }
            var yaml=Sanitize(input);
            File.WriteAllText(candidate,id.HasValue?$"# Mobius: {id}\n{yaml}":yaml);
            return await StartCandidate(input,candidate,activate);
        }
        finally { File.Delete(candidate); }
    }

    static async Task<string> StartCandidate(string input,string candidate,bool activate)
    {
        using(var validation=Launch(candidate,true))
        {
            try {await validation.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));}
            catch(TimeoutException) { if(!validation.HasExited)validation.Kill(); throw new IOException("校验超时，请检查引用的资源和规则文件"); }
            if(validation.ExitCode!=0)throw new IOException("无法读取线路，请使用服务商提供的完整 Clash 线路文件。");
        }
        if(!activate)return "订阅已更新并通过校验";
        var previous=Running;
        var tun=false;
        if(previous)
        {
            using var core=Clash.Connect();
            tun=(await core.Read()).Tun;
            StopChild();
        }
        try
        {
            var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,Port);
            try { listener.Start(); } finally { listener.Stop(); }
            await Run(candidate);
            if(tun) { using var core=Clash.Connect(); await core.SetTun(true,StackName); }
            if(File.Exists(Profile)) File.Replace(candidate,Profile,input==Profile?null:Profile+".bak");
            else File.Move(candidate,Profile);
            Generation++;
            return $"内置线路已启动 · 127.0.0.1:{Port}";
        }
        catch
        {
            StopChild();
            if(previous)
            {
                try
                {
                    await Run(Profile);
                    if(tun) { using var core=Clash.Connect(); await core.SetTun(true,StackName); }
                }
                catch { Stop();throw; }
                Record("已恢复原线路");
            }
            throw;
        }
    }

    internal static void Stop()
    {
        RecoverProxy();
        StopChild();
    }

    static void StopChild()
    {
        DiscoveryRoute.ClearDiscoveryProxy();
        Process? old;
        lock(processGate) { old=child; child=null; Generation++; }
        if(old==null)return;
        try { if(!old.HasExited) {old.Kill(); old.WaitForExit(3000);} }
        catch(InvalidOperationException) { }
        finally {old.Dispose();}
    }
}
