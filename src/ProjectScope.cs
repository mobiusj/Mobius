using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Mobius;

internal sealed record ModelConfig(string? Model,string Owner,bool Trusted,int Offset,int Length,int Key=0,
    string? Effort=null,int EffortOffset=0,int EffortLength=0,int EffortKey=0);
internal enum ScopePhase { Saving, Prepared, Writing, Replaced, Verified }
internal enum ModelScope { Global, Instance, Project }
internal sealed record ScopePlan(Guid Operation,ProjectWorkspace Project,ModelScope Scope,string Desired,
    string Revision,DateTimeOffset Expires,ProjectWorkspace[] Affected,ProjectWorkspace[] Running,ModelDocument Target,string Owner,bool SupportsInstance,string ClientRevision)
{
    internal string? SharedClient {get;init;}
    internal string? EffectiveModel {get;init;}
    internal AdvisorChoice? Advice {get;init;}
    internal string Client=>SharedClient??Project.Client;
    internal string ClientName=>ProjectScope.Name(Client);
    internal string? Effort {get;init;}
    internal string Guard {get;init;}="";
    internal bool ProjectOwner=>Scope==ModelScope.Project && Target.Config.Owner.Length!=0;
    internal bool Peer=>(Scope==ModelScope.Global || ProjectOwner) && Target.Config.Owner!="Mobius";
    internal bool Custom=>Target.Config.Model is {Length:>0} model && !ProjectScope.ValidModel(model,SharedClient);
    internal bool CanApply=>!Peer && Running.Length==0 && (!Custom || Scope==ModelScope.Instance);
}

internal sealed record ModelDocument(string Path,ProjectDirectory? Directory,byte[] Bytes,ModelConfig Config)
{
    internal static ModelDocument Read(string path,ProjectWorkspace project,byte[]? shared=null,string? sharedClient=null)
    {
        var parent=ProjectDirectory.Inspect(System.IO.Path.GetDirectoryName(path)!);
        if(!parent.Root.Equals(parent.Target,StringComparison.OrdinalIgnoreCase) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException();
        if(new FileInfo(path).Length>8*1024*1024)throw new InvalidDataException();
        var data=File.ReadAllBytes(path);
        var config=sharedClient!=null || project.Client=="claude"?ReadJson(data,sharedClient):Desk.Ask<ModelConfig>(new {Action="codex-scope",Document=data,Shared=shared,Root=project.Directory.Target});
        return new(path,parent,data,config);
    }

    static ModelConfig ReadJson(byte[] data,string? sharedClient)
    {
        using var json=JsonDocument.Parse(data,new JsonDocumentOptions{AllowDuplicateProperties=false});
        var root=json.RootElement;
        var owner="";
        if(sharedClient==null && root.TryGetProperty("env",out var env) && env.TryGetProperty("ANTHROPIC_BASE_URL",out var url))
            owner=Desk.Ask<string>(new {Action="claude-scope",Endpoint=url.GetString()});
        var reader=new Utf8JsonReader(data);
        while(reader.Read())
        {
            if(reader.CurrentDepth!=1 || reader.TokenType!=JsonTokenType.PropertyName || !reader.ValueTextEquals("model"))continue;
            if(sharedClient=="gemini")
            {
                if(!reader.Read() || reader.TokenType!=JsonTokenType.StartObject)throw new InvalidDataException();
                while(reader.Read() && reader.CurrentDepth>1)
                    if(reader.CurrentDepth==2 && reader.TokenType==JsonTokenType.PropertyName && reader.ValueTextEquals("name"))break;
                if(reader.TokenType!=JsonTokenType.PropertyName)throw new InvalidDataException();
            }
            var key=(int)reader.TokenStartIndex;
            if(!reader.Read() || reader.TokenType!=JsonTokenType.String)throw new InvalidDataException();
            return new(reader.GetString(),owner,true,(int)reader.TokenStartIndex,(int)(reader.BytesConsumed-reader.TokenStartIndex),key);
        }
        return new(null,owner,true,0,0);
    }

    internal string? Value(bool effort)=>effort?Config.Effort:Config.Model;

    (int Key,int Offset,int Length) Span(bool effort)=>effort?(Config.EffortKey,Config.EffortOffset,Config.EffortLength):
        (Config.Key,Config.Offset,Config.Length);

    internal byte[]? Original(bool effort)
    {
        if(Value(effort)==null)return null;
        var (_,offset,length)=Span(effort);
        if(length==0)throw new InvalidDataException();
        return Bytes.AsSpan(offset,length).ToArray();
    }

    internal byte[] Set(bool effort,byte[]? literal)
    {
        bool json=Path.EndsWith(".json",StringComparison.OrdinalIgnoreCase);
        if(Value(effort)==null)
        {
            if(literal==null)return Bytes;
            if(!json)return [..(effort?"model_reasoning_effort = "u8:"model = "u8),..literal,10,..Bytes];
            int end=Array.LastIndexOf(Bytes,(byte)'}');
            var key=Bytes.AsSpan().Contains((byte)':')?",\"model\":"u8:"\"model\":"u8;
            return [..Bytes.AsSpan(0,end),..key,..literal,..Bytes.AsSpan(end)];
        }
        var (start,offset,length)=Span(effort);
        if(length==0)throw new InvalidDataException();
        int after=offset+length;
        if(literal!=null)return [..Bytes.AsSpan(0,offset),..literal,..Bytes.AsSpan(after)];
        if(json)
        {
            int prior=start-1;
            while(prior>=0 && char.IsWhiteSpace((char)Bytes[prior]))prior--;
            if(prior>=0 && Bytes[prior]==',')start=prior;
            else
            {
                int next=after;
                while(next<Bytes.Length && char.IsWhiteSpace((char)Bytes[next]))next++;
                if(next<Bytes.Length && Bytes[next]==',')after=next+1;
            }
        }
        else if(after<Bytes.Length && Bytes[after]=='\n')after++;
        return [..Bytes.AsSpan(0,start),..Bytes.AsSpan(after)];
    }
}

internal sealed partial class ProjectScope(ProjectCatalog projects,string? isolated,Action<ScopePhase,int>? progress=null)
{
    internal const string HistoryKey="scope.points.v1";
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,Lock> Locks=new(StringComparer.OrdinalIgnoreCase);

    internal static string Name(string client)=>client switch {
        "gemini"=>"Gemini CLI","opencode"=>"OpenCode","claude"=>"Claude Code",_=>"Codex"
    };

    internal static bool ValidModel(string model,string? sharedClient=null)
    {
        var prefix=sharedClient switch {
            "gemini"=>"gemini-[a-z0-9]","opencode"=>"mobius/[a-z0-9]",_=>"(?:gpt-|o[134]|claude-|sonnet|haiku|opus)"
        };
        return Regex.IsMatch(model,@"\A"+prefix+@"[a-z0-9.-]{0,40}\z") &&
            !Regex.IsMatch(model,@"token|secret|password|api.key|[a-z0-9]{24}");
    }

    sealed record SharedSettings(string Path,string Owner);

    internal ScopePlan PreviewShared(ProjectWorkspace project,string client,string model)
    {
        if(client is not ("gemini" or "opencode") || !ValidModel(model,client) || ProjectDirectory.Inspect(project.Root)!=project.Directory)
            throw new InvalidDataException();
        var settings=Desk.Ask<SharedSettings>(new {Action="shared-scope",Root=client});
        if(isolated!=null && !Path.GetFullPath(settings.Path).StartsWith(isolated+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        var doc=ModelDocument.Read(settings.Path,project,sharedClient:client);
        if(string.IsNullOrEmpty(doc.Config.Model))throw new InvalidDataException();
        doc=doc with {Config=doc.Config with {Owner=settings.Owner}};
        var guard=SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {project,client,settings,doc.Directory,model,Grants=projects.Permissions(project)}));
        return new(Guid.NewGuid(),project,ModelScope.Global,model,Convert.ToHexString(SHA256.HashData([..guard,..doc.Bytes])),
            DateTimeOffset.UtcNow.AddMinutes(2),[],[],doc,settings.Owner,false,"") {SharedClient=client,Guard=Convert.ToHexString(guard)};
    }

    internal static string ClientRevision(ProcessStartInfo client)
    {
        static string Digest(string path)
        {
            using var file=File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(file));
        }
        return string.Join("|",client.ArgumentList.Prepend(client.FileName).Select(path=>path+":"+Digest(path)));
    }

    internal async Task<ScopePlan> Preview(ProjectWorkspace project,string model,CancellationToken cancel=default)
    {
        if(!ValidModel(model))throw new InvalidDataException();
        var client=Client(project);
        var clientRevision=ClientRevision(client);
        var help=await ProjectClient.ProbeAsync(client,"--help",cancel);
        bool instance=Regex.IsMatch(help,@"(?m)^\s*(?:-m,\s*)?--model\s+<[^>]+>");
        return Read(project,model,instance,clientRevision);
    }

    static ProcessStartInfo Client(ProjectWorkspace project)=>project.Client switch {
        "claude"=>ProjectClient.Claude(),
        "codex"=>ProjectClient.Codex(),
        _=>throw new NotSupportedException()
    };

    internal bool HasServiceOverride(ProjectWorkspace project)
    {
        Client(project);
        var endpoint=project.Client=="claude"?"ANTHROPIC_BASE_URL":"OPENAI_BASE_URL";
        if(!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(endpoint)))return true;
        return Read(project,"",true,"").Owner.Length!=0;
    }

    internal (string? Model,string Route) Preferences(ProjectWorkspace project)
    {
        var snapshot=Read(project,"",false,"");
        var model=snapshot.EffectiveModel;
        var safe=model==null?null:ValidModel(model) && !model.Contains("sk-")?model:"自定义";
        return (safe,snapshot.Owner);
    }

    ScopePlan Read(ProjectWorkspace project,string model,bool instance,string clientRevision)
    {
        if(ProjectDirectory.Inspect(project.Root)!=project.Directory)throw new DirectoryNotFoundException();
        bool claude=project.Client=="claude";
        var folder=claude?".claude":".codex";
        var root=isolated!=null?Path.Combine(isolated,folder):
            Environment.GetEnvironmentVariable(claude?"CLAUDE_CONFIG_DIR":"CODEX_HOME")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),folder);
        if(!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\") || root.StartsWith("//"))throw new InvalidDataException();
        var path=Path.Combine(root,claude?"settings.json":"config.toml");
        ModelDocument current;
        try {current=ModelDocument.Read(path,project);}
        catch(IOException e) when(e is FileNotFoundException or DirectoryNotFoundException)
        {
            if(File.Exists(path))throw;
            current=new(path,null,[],new(null,"",claude,0,0));
        }
        var local=Path.Combine(project.Directory.Target,folder,claude?"settings.local.json":"config.toml");
        var target=current.Config.Trusted && File.Exists(local) && !local.Equals(current.Path,StringComparison.OrdinalIgnoreCase)
            ?ModelDocument.Read(local,project,current.Bytes):current;
        var scope=target!=current?ModelScope.Project:instance?ModelScope.Instance:ModelScope.Global;
        bool Affected(ProjectWorkspace p)=>p.Client==project.Client && (scope==ModelScope.Global ||
            p.Directory.Target.StartsWith(project.Directory.Target+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
            project.Directory.Volume==p.Directory.Volume && project.Directory.FileId==p.Directory.FileId);
        var affected=scope==ModelScope.Instance?[project]:projects.Recent.Where(Affected).ToArray();
        var running=scope==ModelScope.Instance?[]:ProjectClient.Active(project.Client).Where(Affected).ToArray();
        var revision=SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
            Policy=2,project,model,clientRevision,instance,affected,running,scope,
            Shared=scope==ModelScope.Project?current:null,target.Path,target.Directory,target.Config.Owner,
            Account=ProjectAccounts.Read(projects,project),Grants=projects.Permissions(project)
        }));
        var owner=target.Config.Owner.Length==0?current.Config.Owner:target.Config.Owner;
        return new(Guid.NewGuid(),project,scope,model,
            Convert.ToHexString(SHA256.HashData([..revision,..target.Bytes])),DateTimeOffset.UtcNow.AddMinutes(2),affected,running,target,owner,instance,clientRevision)
            {Guard=Convert.ToHexString(revision),EffectiveModel=target.Config.Model??current.Config.Model};
    }

    internal async Task<bool> Commit(ScopePlan plan,bool keep,CancellationToken cancel,Func<Task> verifyAccount,Action? open=null)
    {
        void Validate(ScopePlan current)
        {
            if(current.Revision!=plan.Revision || plan.Expires<DateTimeOffset.UtcNow || (!keep && !current.CanApply))
                throw new InvalidDataException();
        }
        var fresh=plan.SharedClient!=null?Recheck(plan):await Preview(plan.Project,plan.Desired,cancel);
        cancel.ThrowIfCancellationRequested();
        Validate(fresh);
        await verifyAccount();
        cancel.ThrowIfCancellationRequested();
        fresh=Recheck(plan);
        Validate(fresh);
        if(keep || fresh.Scope==ModelScope.Instance)
        {
            open?.Invoke();
            return true;
        }
        lock(Locks.GetOrAdd(fresh.Target.Path,_=>new()))return Apply(plan,cancel,open);
    }
}
