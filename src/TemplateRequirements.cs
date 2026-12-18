using System.Text.RegularExpressions;

namespace Mobius;

internal sealed record TemplateSource(string Key,string Source,string Version,string SHA256,string[] Dependencies)
{
    internal static TemplateSource Describe(string key,ProjectResource? row)
    {
        if(row is {Problem:""})
        {
            if(row.Context)return new(key,ProjectTools.Package,row.PinnedContext || row.VerifiedCopyProject!=null?ProjectTools.Version:"unknown","",["node","npm"]);
            if(row.Skill!=null)return Local(key,"skill",ProjectResource.Hash(row.Skill));
            if(row.Kind=="子代理")
            {
                // Exclude the device's assigned clients and formatting from the portable identity.
                var fields=row.Definition.EnumerateObject().Where(p=>p.Name is not ("agents" or "hidden"))
                    .OrderBy(p=>p.Name,StringComparer.Ordinal).ToDictionary(p=>p.Name,p=>p.Value);
                return Local(key,"agent",ProjectResource.Hash(JsonSerializer.SerializeToUtf8Bytes(fields)));
            }
            if(row.Command!=null && row.ProgramHash!=null)return Local(key,"stdio",row.ProgramHash);
        }
        return new(key,"unknown","unknown","",[]);
    }
    static TemplateSource Local(string key,string kind,string hash)=>new(key,kind,"sha256",hash,kind=="stdio"?["local-exe"]:[]);

    internal bool ValidFor(Assignment item)
    {
        if(Key!=item.Kind+":"+item.Name || Dependencies==null)return false;
        if(Source=="unknown")return Version=="unknown" && SHA256=="" && Dependencies.Length==0;
        if(ProjectResource.IsContext(Key))return Source==ProjectTools.Package && Version is (ProjectTools.Version or "unknown") && SHA256=="" && Dependencies.SequenceEqual(["node","npm"]);
        return Source==(item.Kind switch {"MCP"=>"stdio","技能"=>"skill",_=>"agent"}) && Version=="sha256" &&
            SHA256!=null && Regex.IsMatch(SHA256,@"\A[A-F0-9]{64}\z") && Dependencies.SequenceEqual(Source=="stdio"?["local-exe"]:Array.Empty<string>());
    }
}

internal sealed record TemplateRequirements(string Route,string[] Capabilities,TemplateSource[] Sources)
{
    static string[] CapabilitiesFor(ShareTemplate share)=>share.Resources.SelectMany(x=>x.Agents.Select(a=>a+"."+x.Kind))
        .Concat(share.Preferences.Keys).Distinct().Order(StringComparer.Ordinal).ToArray();

    internal static TemplateRequirements Create(ShareTemplate share,ProjectResource[] library)
    {
        var rows=library.ToDictionary(r=>r.Key);
        var keys=share.Resources.Select(i=>i.Kind+":"+i.Name);
        return new("local-choice",CapabilitiesFor(share),keys.Select(key=>TemplateSource.Describe(key,rows.GetValueOrDefault(key))).ToArray());
    }

    internal static void Validate(ShareTemplate share)
    {
        if(share.Version==1 && share.Requirements==null)return;
        if(share.Version!=2 || share.Requirements is not {Route:"local-choice",Capabilities:not null,Sources:not null} requirements ||
            !requirements.Capabilities.SequenceEqual(CapabilitiesFor(share)) || requirements.Sources.Length!=share.Resources.Length ||
            requirements.Sources.Where((source,i)=>source==null || !source.ValidFor(share.Resources[i])).Any())
            throw new InvalidDataException("请检查模板版本、能力、来源和依赖列表");
    }
}
