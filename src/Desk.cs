using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
namespace Mobius;

internal record Assignment(string Kind,string Name,string[] Agents);
internal record DeskState(Dictionary<string,string> Fields,Assignment[] Items,string[] Clients,string Revision);
internal record SharedChange(Guid Id,Assignment[] Planned,Dictionary<string,string> Sources,bool Pending=true);
internal record Scene(string Name,string Project,DateTimeOffset Created,DeskState State,Assignment[]? Added=null,SharedChange? Change=null);
internal record ShareTemplate(int Version,Assignment[] Resources,Dictionary<string,string> Preferences)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public TemplateRequirements? Requirements {get;init;}
}
internal record TraceRow(DateTimeOffset Time,string Agent,string Provider,string Model,int Code,long Ms,long First,long Tokens,bool Retry,bool Masked);
internal record TraceInfo(int Active,TraceRow[] Rows);
internal static class Desk
{
    [DllImport("Mobius.Core.dll",ExactSpelling=true)]
    static extern int MobiusDesk([MarshalAs(UnmanagedType.LPUTF8Str)] string request,[Out] byte[] buffer,int capacity);
    internal static T Ask<T>(object input)
    {
        var buffer=System.Buffers.ArrayPool<byte>.Shared.Rent(2*1024*1024);
        try
        {
            int size=MobiusDesk(JsonSerializer.Serialize(input),buffer,buffer.Length);
            if(size<=0 || size>buffer.Length)throw new InvalidDataException();
            return JsonSerializer.Deserialize<T>(buffer.AsSpan(0,size))??throw new IOException();
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer,true); }
    }
    internal static DeskState Read()=>Ask<DeskState>(new {Action="read"});
    internal static TraceInfo Trace()=>Ask<TraceInfo>(new {Action="trace"});
    internal static void Save<T>(string file,T value)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);
        var pending=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                output.Write(ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
                output.Flush(true);
            }
            File.Move(pending,file,true);
        } finally {CryptographicOperations.ZeroMemory(bytes); File.Delete(pending);}
    }
    internal static T Load<T>(string file)
    {
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
        try {return JsonSerializer.Deserialize<T>(bytes)??throw new InvalidDataException();}
        finally {CryptographicOperations.ZeroMemory(bytes);}
    }
    static bool PublicName(string? name)=>name!=null && Regex.IsMatch(name,@"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,49}\z") &&
        !Regex.IsMatch(name,@"(?i)(token|secret|password|api.key|(?:^|[-_.])sk-|ghp_|\.\.|\.(?:ps1|exe|bat|cmd|js|mjs|vbs|sh|py|dll|msi|com|hta|lnk)$|[a-z0-9]{24})");
    static bool Preference(string key,string value)=>PublicName(value) && Regex.IsMatch(key,@"\A(codex|claude|opencode|gemini)\.(model|effort)\z") &&
        Regex.IsMatch(value,@"\A(low|medium|high|xhigh|none|(?:gpt-|claude-|gemini-|o[134])[a-z0-9.-]{0,30})\z");
    internal static ShareTemplate Share(DeskState state,ProjectResource[]? library=null)
    {
        var items=state.Items.Where(x=>PublicName(x.Name))
            .Select(x=>x with {Agents=x.Agents.Intersect(new[]{"codex","claude","gemini","opencode"}).ToArray()})
            .Where(x=>x.Agents.Length>0).ToArray();
        var share=new ShareTemplate(2,items,state.Fields.Where(p=>Preference(p.Key,p.Value)).ToDictionary());
        return share with {Requirements=TemplateRequirements.Create(share,library??[])};
    }
    internal const int TemplateLimit=262144;
    internal static ShareTemplate Parse(byte[] content)
    {
        if(content.Length>TemplateLimit)throw new InvalidDataException("模板超过 256 KiB");
        ShareTemplate? template;
        try
        {
            template=JsonSerializer.Deserialize<ShareTemplate>(content,new JsonSerializerOptions {
                UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=8,AllowDuplicateProperties=false});
        }
        catch(JsonException){throw new InvalidDataException("请检查陌生字段、重复字段和格式");}
        if(template is not {Version:1 or 2})throw new InvalidDataException("模板版本不支持");
        if(template.Resources==null || template.Preferences==null || template.Preferences.Any(p=>!Preference(p.Key,p.Value)))
            throw new InvalidDataException("清单缺失或模型偏好不安全");
        if(template.Resources.Length>1000)throw new InvalidDataException("资源超过 1000 项");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var item in template.Resources)
        {
            if(item==null || !PublicName(item.Name) || item.Kind is not ("MCP" or "技能" or "子代理") || item.Agents is not {Length:>0} ||
               item.Agents.Any(a=>a is not ("codex" or "claude" or "gemini" or "opencode")))
                throw new InvalidDataException("资源名称不安全或客户端不受支持");
            if(!names.Add(item.Kind+":"+item.Name))throw new InvalidDataException("重复资源");
            if(item.Agents.Distinct().Count()!=item.Agents.Length)throw new InvalidDataException("重复客户端");
        }
        TemplateRequirements.Validate(template);
        return template;
    }
}
