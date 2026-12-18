using System.Text.RegularExpressions;

namespace Mobius;

// Usage clears are display rules. The raw log remains intact for budgets and allowances.
internal sealed class UsageClears
{
    internal sealed class Unverified : Exception;
    readonly Dictionary<string,string> aliases = new();
    readonly Dictionary<string,Dictionary<string,DateTimeOffset>> providers = new();
    DateTimeOffset all;
    internal bool Empty => all == default && providers.Count == 0;
    internal string Revision { get; private set; } = "";

    // Magpie catalog.SameModel, used only to look up configured usage aliases.
    static string AliasKey(string id)
    {
        string name=id.Trim().ToLowerInvariant();
        name=Regex.Replace(name[(name.LastIndexOf('/')+1)..],@"[\s_-]+","-").Trim('-');
        name=Regex.Replace(name,@"(?<=[0-9])[.p](?=[0-9])","-");
        return Regex.Replace(name,@"(?<=.)[-@](20[0-9]{6}|(2[3-9]|3[0-9])(0[1-9]|1[0-2])(0[1-9]|[12][0-9]|3[01]))$","");
    }
    string Alias(string id)
    {
        if(aliases.Count==0)return id;
        string current=id;
        for(int i=0;i<=aliases.Count;i++)
        {
            if(!aliases.TryGetValue(AliasKey(current),out var next))return current;
            current=next;
        }
        throw new Unverified();
    }
    static bool Group(string id)=>id.StartsWith("group/auto-",StringComparison.Ordinal) || id.StartsWith("auto/",StringComparison.Ordinal);
    internal bool Hides(UsageEntry row,DateTimeOffset stamp)
    {
        if(stamp<=all)return true;
        if(!providers.TryGetValue(row.Provider,out var models))return false;
        if(Group(row.Model) && stamp<=models.Values.Max())throw new Unverified();
        return stamp<=models.GetValueOrDefault(Alias(row.Model));
    }

    internal static UsageClears Read()
    {
        try
        {
            var rules=new UsageClears();
            using var settings=Gateway.Read("settings.json");
            var root=settings.RootElement;
            if(!root.TryGetProperty("usageCleared",out var marks))return rules;
            if(root.TryGetProperty("usageAliases",out var names))
                foreach(var pair in names.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal))
                {
                    var key=AliasKey(pair.Name);
                    var name=pair.Value.GetString()?.Trim() ?? throw new Unverified();
                    if(key.Length>0 && name.Length>0 && key!=AliasKey(name))rules.aliases.TryAdd(key,name);
                }
            foreach(var mark in marks.EnumerateArray())
            {
                string Field(string key)=>mark.TryGetProperty(key,out var value) ? value.GetString()?.Trim() ?? throw new Unverified() : "";
                var at=DateTimeOffset.FromUnixTimeMilliseconds(mark.GetProperty("at").GetInt64());
                string provider=Field("provider"), model=Field("model");
                if(at<=DateTimeOffset.UnixEpoch || Group(model))throw new Unverified();
                if(provider=="" && model=="")
                {
                    if(at>rules.all)rules.all=at;
                    continue;
                }
                if(model=="")throw new Unverified();
                if(!rules.providers.TryGetValue(provider,out var models))rules.providers[provider]=models=new(StringComparer.OrdinalIgnoreCase);
                string id=rules.Alias(model);
                if(at>models.GetValueOrDefault(id))models[id]=at;
            }
            if(rules.providers.Count>0)
            {
                // Historical renames, reused ids and merged providers need the live catalog.
                using var catalog=Gateway.Read("providers.json");
                if(catalog.RootElement.TryGetProperty("deleted",out var deleted) && deleted.GetArrayLength()>0)throw new Unverified();
                foreach(var item in catalog.RootElement.GetProperty("providers").EnumerateArray())
                    if(item.TryGetProperty("was",out _) || item.TryGetProperty("gave",out _))throw new Unverified();
            }
            rules.Revision=marks.GetRawText()+"/"+(names.ValueKind==JsonValueKind.Undefined ? "" : names.GetRawText());
            return rules;
        }
        catch(Exception){throw new Unverified();}
    }
}
