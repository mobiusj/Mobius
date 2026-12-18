using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Mobius;

internal sealed partial record ProjectResource(string Kind,string Name,string Revision,bool Known,string Problem,JsonElement Definition)
{
    static bool ValidName(string name)=>Regex.IsMatch(name,@"\A[a-zA-Z0-9_-][a-zA-Z0-9_-]{0,79}\z") &&
        !Regex.IsMatch(name,@"(?i)\A(?:con|prn|aux|nul|com\d|lpt\d)\z");
    internal string Key=>Kind+":"+Name;
    internal bool Context=>IsContext(Key);
    string? ContextPackage {get;init;}
    internal bool PinnedContext=>ContextPackage==ProjectTools.Package+"@"+ProjectTools.Version;
    internal Guid? VerifiedCopyProject {get;init;}
    internal static bool IsContext(string key)=>key.Equals("MCP:context7",StringComparison.OrdinalIgnoreCase);
    internal bool Changed(ResourceState state)
    {
        var prior=state.Items.GetValueOrDefault(Key)?.Revision??state.DisabledRevisions.GetValueOrDefault(Key.ToUpperInvariant());
        return prior!=null && prior!=Revision;
    }
    internal bool Trusted(ResourceState state,IReadOnlyDictionary<string,string> reviewed)=>
        reviewed.GetValueOrDefault(Key)==Revision || !Changed(state) && (Known || state.Items.ContainsKey(Key));
    internal byte[]? Skill {get;init;}
    internal string? ProgramHash {get;init;}
    internal string? Command {get;init;}
    internal string Review=>Kind switch {
        "技能"=>Skill==null?"请检查技能文件。":Encoding.UTF8.GetString(Skill),
        "子代理"=>Definition.TryGetProperty("prompt",out var text)?text.ToString():"缺少提示词",
        _ when Context=>ContextPackage+" · "+(PinnedContext?"配置已锁定":"版本未锁定")+"，npx 加载的包实际版本待核实"+
            (VerifiedCopyProject!=null?"\n本项目专用副本已核实 · "+ProjectTools.Version:""),
        _=>Command??"未找到可启动的本地程序"
    };

    ProjectResource Inspect()
    {
        if(Problem.Length>0 || Kind=="子代理")return this;
        try
        {
            if(Kind=="技能")
            {
                var folder=Path.Combine(WorkspaceImport.Current,"library","skills",Name);
                var directory=ProjectDirectory.Inspect(folder);
                if(!directory.Root.Equals(directory.Target,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                var path=Path.Combine(folder,"SKILL.md");
                if(File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) || new FileInfo(path).Length is 0 or >524288)
                    throw new InvalidDataException();
                var body=File.ReadAllBytes(path);
                return this with {Skill=body,Revision=Hash([..Encoding.ASCII.GetBytes(Revision),..body])};
            }
            if(Context)return ProjectTools.StandardPackage(Definition) is {} package?
                this with {ContextPackage=package}:this with {Problem="请核对标准 Context7 包来源与参数"};
            if(Definition.EnumerateObject().Any(x=>x.Name is not ("name" or "command" or "transport" or "agents" or "args" or "hidden")) ||
                Definition.TryGetProperty("transport",out var transport) && transport.ToString()!="stdio" ||
                Definition.TryGetProperty("args",out var args) && args.ValueKind!=JsonValueKind.Null && args.GetArrayLength()>0 ||
                !Definition.TryGetProperty("command",out var command) ||
                !Regex.IsMatch(command.ToString(),@"(?i)\A[a-z0-9_-]+\.exe\z"))
                return this with {Problem="请使用本机无参数 stdio 程序或标准 Context7"};
            foreach(var dir in ProjectClient.LocalDirectories())
            {
                var exe=Path.GetFullPath(Path.Combine(dir,command.ToString()));
                if(!File.Exists(exe))continue;
                var digest=ProjectScope.ClientRevision(new(exe));
                return this with {Command=exe,ProgramHash=digest[^64..],Revision=Hash(Encoding.UTF8.GetBytes(Revision+digest))};
            }
            return this;
        }
        catch(Exception){return this with {Problem="请核对来源、依赖、链接和本地读取权限"};}
    }
    internal static string Proof(string key,string revision)=>Hash(Encoding.UTF8.GetBytes(key+"\n"+revision));
    internal static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    internal static JsonDocument? Library()
    {
        var file=Path.Combine(WorkspaceImport.Current,"library.json");
        if(!File.Exists(file))return null;
        if(new FileInfo(file).Length>16*1024*1024 || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException();
        return JsonDocument.Parse(File.ReadAllBytes(file),new JsonDocumentOptions{AllowDuplicateProperties=false});
    }

    internal static ProjectResource[] Read()
    {
        using var doc=Library();
        if(doc==null)return [];
        var rows=new Dictionary<string,ProjectResource>(StringComparer.OrdinalIgnoreCase);
        foreach(var (field,kind) in new[]{("mcp","MCP"),("skills","技能"),("subagents","子代理")})
        {
            if(!doc.RootElement.TryGetProperty(field,out var items) || items.ValueKind==JsonValueKind.Null)continue;
            foreach(var entry in items.EnumerateArray())
            {
                string name=entry.GetProperty("name").GetString()??throw new InvalidDataException();
                string key=kind+":"+name;
                if(rows.TryGetValue(key,out var prior))
                {
                    rows[key]=prior with {Problem="同名异源冲突 · 请在资源管理中改名",Known=false};
                    continue;
                }
                var known=entry.TryGetProperty("agents",out var assigned) && assigned.ValueKind==JsonValueKind.Array &&
                    assigned.EnumerateArray().Any(a=>a.GetString() is "codex" or "claude" or "gemini" or "opencode");
                string problem=ValidName(name)?"":"名称不兼容，请在资源管理中改名";
                var revision=Hash(Encoding.UTF8.GetBytes(entry.GetRawText()));
                rows.Add(key,new(kind,name,revision,known,problem,entry.Clone()));
            }
        }
        return rows.Values.Select(r=>r.Inspect()).ToArray();
    }
}
