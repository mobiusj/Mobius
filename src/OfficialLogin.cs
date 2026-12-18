using System.Security.Cryptography;
using System.Text;

namespace Mobius;

internal sealed record ClientIdentity(string? Reference,string Mask,string Plan);

internal enum AccountAction {Login,Check,Logout}

internal static class OfficialLogin
{
    static string? Field(JsonElement row,string key)=>row.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.String?value.GetString():null;

    internal static ClientIdentity Identity(string provider,string? email,string? plan)
    {
        plan=plan is "free" or "plus" or "pro" or "team" or "business" or "enterprise" or "edu" or "max" ? plan : "套餐未知";
        if(email==null || email.IndexOf('@')<1 || email.Length>320)return new(null,"",plan);
        var key=provider+"\n"+email.Trim().ToLowerInvariant();
        var reference=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        var initial=char.IsAsciiLetterOrDigit(email[0])?email[..1]:"";
        return new(reference,initial+"•••  ·  "+reference[..6],plan);
    }

    internal static async Task<ClientIdentity?> Claude(AccountAction action,string? expected,CancellationToken cancel)
    {
        async Task<ClientIdentity?> Run(string verb)
        {
            var start=ProjectClient.Claude();
            start.ArgumentList.Add("auth");
            start.ArgumentList.Add(verb);
            start.WorkingDirectory=AppContext.BaseDirectory;
            start.UseShellExecute=false;
            start.CreateNoWindow=true;
            start.RedirectStandardOutput=start.RedirectStandardError=true;
            start.StandardOutputEncoding=Encoding.UTF8;
            cancel.ThrowIfCancellationRequested();
            using var child=Process.Start(start)??throw new IOException();
            child.BeginErrorReadLine();
            try
            {
                var output=child.StandardOutput.ReadToEndAsync();
                await child.WaitForExitAsync(cancel);
                var json=await output.WaitAsync(cancel);
                if(verb!="status")
                {
                    if(child.ExitCode!=0)throw new InvalidDataException();
                    return null;
                }
                using var doc=JsonDocument.Parse(json);
                var account=doc.RootElement;
                bool active=account.GetProperty("loggedIn").GetBoolean();
                if(!active && child.ExitCode==1)return null;
                if(!active || child.ExitCode!=0 || Field(account,"authMethod")!="claude.ai")throw new InvalidDataException();
                return Identity("claude",Field(account,"email"),Field(account,"subscriptionType"));
            }
            finally {if(!child.HasExited)child.Kill();}
        }
        if(action==AccountAction.Login)await Run("login");
        var current=await Run("status");
        if(action!=AccountAction.Logout)return current;
        if(expected==null || current?.Reference!=expected)throw new InvalidDataException();
        await Run("logout");
        if(await Run("status")!=null)throw new InvalidDataException();
        return null;
    }

    internal static async Task<ClientIdentity?> Codex(AccountAction action,string? expected,Action<Uri> browse,CancellationToken cancel)
    {
        await using var server=new CodexServer(ProjectClient.Codex(),cancel);
        string? loginId=null;
        async Task Login()
        {
            var result=await server.Request(2,"account/login/start",new {type="chatgpt"});
            loginId=Field(result,"loginId");
            if(Field(result,"type")!="chatgpt" || string.IsNullOrEmpty(loginId) ||
                !Uri.TryCreate(Field(result,"authUrl"),UriKind.Absolute,out var uri) || uri.Scheme!="https" ||
                uri.Host is not ("auth.openai.com" or "chatgpt.com") || !uri.IsDefaultPort || uri.UserInfo.Length!=0)
                throw new InvalidDataException();
            cancel.ThrowIfCancellationRequested();
            browse(uri);
            while(true)
            {
                var notice=await server.Receive();
                if(Field(notice,"method")!="account/login/completed")continue;
                var payload=notice.GetProperty("params");
                if(Field(payload,"loginId")!=loginId)continue;
                if(!payload.GetProperty("success").GetBoolean())throw new InvalidDataException();
                break;
            }
            loginId=null;
        }
        async Task<ClientIdentity?> Read(int id)
        {
            var account=(await server.Request(id,"account/read",new {refreshToken=false})).GetProperty("account");
            if(account.ValueKind==JsonValueKind.Null)return null;
            if(Field(account,"type")!="chatgpt")throw new InvalidDataException();
            return Identity("codex",Field(account,"email"),Field(account,"planType"));
        }
        try
        {
            await server.Initialize();
            if(action==AccountAction.Login)await Login();
            var current=await Read(3);
            if(action!=AccountAction.Logout)return current;
            if(expected==null || current?.Reference!=expected)throw new InvalidDataException();
            await server.Request(5,"account/logout",null);
            if(await Read(6)!=null)throw new InvalidDataException();
            return null;
        }
        finally {if(loginId!=null)await server.CancelLogin(loginId);}
    }
}

internal sealed class CodexServer : IAsyncDisposable
{
    readonly Process child;
    readonly CancellationToken cancel;

    internal CodexServer(ProcessStartInfo start,CancellationToken cancel)
    {
        this.cancel=cancel;
        start.ArgumentList.Add("app-server");
        start.WorkingDirectory=AppContext.BaseDirectory;
        start.UseShellExecute=false;
        start.CreateNoWindow=true;
        start.RedirectStandardInput=start.RedirectStandardOutput=start.RedirectStandardError=true;
        start.StandardOutputEncoding=Encoding.UTF8;
        cancel.ThrowIfCancellationRequested();
        child=Process.Start(start)??throw new IOException();
        child.BeginErrorReadLine();
    }

    Task Send(object message)=>child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(),cancel);

    internal async Task Initialize()
    {
        await Request(1,"initialize",new {clientInfo=new {name="mobius",title="Mobius",version=Updates.Current.ToString()}});
        await Send(new {method="initialized",@params=new {}});
    }

    internal async Task<JsonElement> Receive()
    {
        var line=await child.StandardOutput.ReadLineAsync(cancel)??throw new EndOfStreamException();
        return JsonSerializer.Deserialize<JsonElement>(line,new JsonSerializerOptions{AllowDuplicateProperties=false});
    }

    internal async Task<JsonElement> Request(int id,string method,object? args)
    {
        cancel.ThrowIfCancellationRequested();
        if(args==null)await Send(new {id,method});
        else await Send(new {id,method,@params=args});
        while(true)
        {
            var message=await Receive();
            if(!message.TryGetProperty("method",out _) && message.TryGetProperty("id",out var response) &&
                response.ValueKind==JsonValueKind.Number && response.GetInt32()==id)
                return message.GetProperty("result");
        }
    }

    internal async Task CancelLogin(string loginId)
    {
        if(child.HasExited)return;
        var stop=new {id=4,method="account/login/cancel",@params=new {loginId}};
        try {await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(stop));}
        catch(IOException) { /* Client already closed its pipe. */ }
    }

    public async ValueTask DisposeAsync()
    {
        using(child)
        {
            child.StandardInput.Close();
            using var timeout=new CancellationTokenSource(1000);
            try {await child.WaitForExitAsync(timeout.Token);}
            catch(OperationCanceledException) {if(!child.HasExited)child.Kill();}
        }
    }
}
