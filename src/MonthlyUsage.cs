namespace Mobius;

internal sealed class MonthlyUsage
{
    internal sealed class Platform
    {
        internal int Calls,Unknown;
        internal long Retries;
        internal readonly HashSet<int> Days=new();
    }

    internal readonly Dictionary<string,Platform> Platforms=new();
    internal int Invalid;

    internal static string PlatformCode(string key)=>Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..6];

    internal static MonthlyUsage Read(string path,DateTime month,CancellationToken cancel=default,int? through=null)
    {
        var usage=new MonthlyUsage();
        if(!File.Exists(path))return usage;
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        using var reader=new StreamReader(input);
        while(reader.ReadLine() is string line)
        {
            cancel.ThrowIfCancellationRequested();
            if(line.Length>1024*1024){usage.Invalid++;continue;}
            try
            {
                using var record=JsonDocument.Parse(line);
                var row=record.RootElement;
                if(row.ValueKind!=JsonValueKind.Object || !row.TryGetProperty("t",out var stamp) ||
                    stamp.ValueKind!=JsonValueKind.String || !stamp.TryGetDateTimeOffset(out var date))
                {
                    usage.Invalid++;
                    continue;
                }
                var local=date.LocalDateTime;
                if(local.Year!=month.Year || local.Month!=month.Month || local.Day>through)continue;
                static bool Flag(JsonElement row,string field)=>row.TryGetProperty(field,out var value) && value.ValueKind==JsonValueKind.True;
                static string Field(JsonElement row,string field)=>row.TryGetProperty(field,out var value) && value.ValueKind==JsonValueKind.String?value.GetString()!.Trim():"";
                // A handed-on row is a failed attempt of the later final row; tries already includes it.
                if(Flag(row,"handed_on") || Flag(row,"rejected") || Field(row,"providerKeyId")!="")continue;
                string key=Field(row,"provider");
                if(!usage.Platforms.TryGetValue(key,out var stats))usage.Platforms[key]=stats=new();
                if(key.Length==0 || Field(row,"providerAccount")=="" || Field(row,"source")!="")
                {
                    stats.Unknown++;
                    continue;
                }
                stats.Calls++;
                stats.Days.Add(local.Day);
                if(row.TryGetProperty("tries",out var count) && count.ValueKind==JsonValueKind.Number && count.TryGetInt32(out int tries) && tries>1)
                    stats.Retries+=tries-1;
            }
            catch(JsonException){usage.Invalid++;}
        }
        return usage;
    }
}
