using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Mobius;

record SubscriptionFile(Guid Id,string Name,DateTimeOffset Updated,string? Address,long Used,long Total,long Expiry,string Content)
{
    internal static string DirectoryName=>Path.Combine(LocalNetwork.Folder,"subscriptions");
    static string PathFor(Guid id)=>Path.Combine(DirectoryName,id.ToString("N")+".dat");
    internal static Guid Active
    {
        get
        {
            if(!File.Exists(LocalNetwork.Profile))return Guid.Empty;
            using var reader=File.OpenText(LocalNetwork.Profile);
            return Guid.TryParse(reader.ReadLine()?.Replace("# Mobius: ",""),out var id)?id:Guid.Empty;
        }
    }
    internal static List<SubscriptionFile> List()
    {
        var entries=new List<SubscriptionFile>();
        if(!Directory.Exists(DirectoryName))return entries;
        foreach(var file in Directory.EnumerateFiles(DirectoryName,"*.dat"))
        {
            try
            {
                var saved=Load(Guid.Parse(Path.GetFileNameWithoutExtension(file)));
                entries.Add(saved with {Content="",Address=saved.Address==null?null:"https"});
            }
            catch(Exception) {LocalNetwork.Record("配置无法解密或格式不兼容");}
        }
        return entries.OrderByDescending(s=>s.Updated).ToList();
    }
    internal static SubscriptionFile Load(Guid id)
    {
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(PathFor(id)),null,DataProtectionScope.CurrentUser);
        var result=JsonSerializer.Deserialize<SubscriptionFile>(bytes)??throw new InvalidDataException();
        if(result.Id!=id)throw new InvalidDataException();
        return result;
    }
    internal void Save()
    {
        Directory.CreateDirectory(DirectoryName);
        var encrypted=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(this),null,DataProtectionScope.CurrentUser);
        var file=PathFor(Id);
        File.WriteAllBytes(file+".tmp",encrypted);
        File.Move(file+".tmp",file,true);
    }
    public static void Remove(Guid id)
    {
        if(id==Active)throw new IOException("请先切换到其他配置。");
        File.Delete(PathFor(id));
    }
    internal static async Task<string> Import(string path)
    {
        if(new FileInfo(path).Length>16*1024*1024)throw new InvalidDataException();
        var item=new SubscriptionFile(Guid.NewGuid(),Path.GetFileNameWithoutExtension(path),DateTimeOffset.Now,
            null,0,0,0,await File.ReadAllTextAsync(path));
        return await item.Apply(true);
    }
    internal static (long Used,long Total,long Expiry) ParseUsage(string? info)
    {
        var values=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        foreach(var field in (info??"").Split(';'))
        {
            var pair=field.Split('=',2,StringSplitOptions.TrimEntries);
            if(pair.Length==2 && long.TryParse(pair[1],out var value) && value>=0) values[pair[0]]=value;
        }
        var used=(long)Math.Min(long.MaxValue,(decimal)values.GetValueOrDefault("upload")+values.GetValueOrDefault("download"));
        var expiry=values.GetValueOrDefault("expire");
        return (used,values.GetValueOrDefault("total"),expiry is >0 and <253402300799 ? expiry:0);
    }
    internal static async Task<string> Download(Uri address,string name,Guid? id=null)
    {
        if(address.Scheme!="https" || address.UserInfo.Length!=0)throw new InvalidDataException();
        using var client=new HttpClient(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false}) {
            MaxResponseContentBufferSize=16*1024*1024,Timeout=TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("clash.meta/1.19.35 Mobius/2.2");
        using var response=await client.GetAsync(address);
        response.EnsureSuccessStatusCode();
        var header=response.Headers.TryGetValues("subscription-userinfo",out var fields)?fields.FirstOrDefault():null;
        var usage=ParseUsage(header);
        var item=new SubscriptionFile(id??Guid.NewGuid(),string.IsNullOrWhiteSpace(name)?address.Host:name.Trim(),
            DateTimeOffset.Now,address.AbsoluteUri,usage.Used,usage.Total,usage.Expiry,await response.Content.ReadAsStringAsync());
        return await item.Apply(true,id==null || Active==id && LocalNetwork.Running);
    }
    public async Task<string> Apply(bool save=false,bool activate=true)
    {
        Directory.CreateDirectory(DirectoryName);
        var path=Path.Combine(DirectoryName,Guid.NewGuid().ToString("N")+".yaml");
        try
        {
            await File.WriteAllTextAsync(path,Content,Encoding.UTF8);
            string result=await LocalNetwork.Start(path,Id,activate);
            if(save) Save();
            return result;
        }
        finally { File.Delete(path); }
    }
    public static Task<string> Update(Guid id)
    {
        var item=Load(id);
        return Download(new Uri(item.Address??throw new InvalidDataException()),item.Name,id);
    }
}
