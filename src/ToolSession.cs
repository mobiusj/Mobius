using System.Text;

namespace Mobius;

// A dedicated Codex connection owns exactly one ephemeral thread. Never start a model turn.
internal sealed class ToolSession(ProjectCatalog projects,ProjectWorkspace project,ProjectTools tool,ProjectTools.Install install):IDisposable
{
    readonly string folder=Path.Combine(Path.GetDirectoryName(projects.ToolFolder(install.Id))!,Guid.NewGuid().ToString("N"));
    Process? process;
    string? thread;
    int id;
    readonly char[] buffer=new char[4096];
    int position,available;
    internal bool Started {get;private set;}
    internal bool Recognized {get;private set;}
    internal bool? Called {get;private set;}
    internal DateTimeOffset Checked {get;private set;}

    void CheckAccess(bool call=false)
    {
        if(projects.CheckedTool(project,tool)!=install)throw new InvalidDataException();
        projects.CheckToolAccess(project,tool,false,call);
    }

    internal async Task Start(CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        string entry=ProjectTools.Entry(projects.ToolFolder(install.Id));
        File.WriteAllText(Path.Combine(folder,"config.toml"),
            $"[mcp_servers.{tool.Name}]\ncommand={JsonSerializer.Serialize(tool.Node)}\nargs=[{JsonSerializer.Serialize(entry)}]\n");
        var start=ProjectTools.Isolate(ProjectClient.Codex(),folder);
        start.ArgumentList.Add("app-server");
        start.RedirectStandardInput=true;
        start.StandardInputEncoding=new UTF8Encoding(false);
        start.StandardOutputEncoding=Encoding.UTF8;
        CheckAccess();
        token.ThrowIfCancellationRequested();
        process=Process.Start(start)??throw new IOException();
        _=process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await Request("initialize",new{clientInfo=new{name="mobius",version=Updates.Current.ToString()},capabilities=new{experimentalApi=true}},token);
        await process.StandardInput.WriteLineAsync("{\"method\":\"initialized\"}".AsMemory(),token);
        var reply=await Request("thread/start",new{cwd=folder,ephemeral=true},token);
        thread=reply.GetProperty("thread").GetProperty("id").GetString();
        if(string.IsNullOrEmpty(thread))throw new NotSupportedException();
    }

    internal async Task<string> Refresh(CancellationToken token)
    {
        projects.CheckToolAccess(project,tool,false);
        var result=await Request("mcpServerStatus/list",new{threadId=thread,serverName=tool.Name},token);
        var server=result.GetProperty("data").EnumerateArray().SingleOrDefault(s=>s.GetProperty("name").GetString()==tool.Name);
        Called=null;
        Started=server.ValueKind==JsonValueKind.Object && server.TryGetProperty("serverCapabilities",out var capabilities) && capabilities.ValueKind==JsonValueKind.Object;
        Recognized=Started && server.TryGetProperty("tools",out var list) && list.ValueKind==JsonValueKind.Object &&
            list.EnumerateObject().Any(entry=>entry.Value.ValueKind==JsonValueKind.Object &&
                entry.Value.TryGetProperty("name",out var name) && name.GetString()=="resolve-library-id");
        Checked=DateTimeOffset.Now;
        if(!Started)return "启动待验证，请核对客户端版本或重开会话。";
        return Recognized?"已找到 resolve-library-id，实际调用待验证。":"清单缺少 resolve-library-id，请刷新工具清单或重开会话。";
    }

    internal async Task<string> Call(CancellationToken token)
    {
        if(!Recognized)throw new InvalidOperationException();
        CheckAccess(true);
        Called=null;
        var reply=await Request("mcpServer/tool/call",new{threadId=thread,server=tool.Name,tool="resolve-library-id",
            arguments=new{libraryName="React",query="React useState"}},token);
        Checked=DateTimeOffset.Now;
        Called=(!reply.TryGetProperty("isError",out var error) || error.ValueKind is JsonValueKind.False or JsonValueKind.Null) &&
            reply.TryGetProperty("content",out var content) && content.ValueKind==JsonValueKind.Array &&
            content.EnumerateArray().Any(item=>item.TryGetProperty("text",out var text) && text.GetString() is {} value &&
                System.Text.RegularExpressions.Regex.IsMatch(value,@"(?i)library id:\s*/(facebook/react|websites/react_dev)\b"));
        return Called.Value?"主动测试 · 调用成功，已核对 React 库标识。项目任务待验证。":"调用被拒或结果未通过，请核对服务权限和额度后重试调用。";
    }

    async Task<JsonElement> Request(string method,object body,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var client=process??throw new IOException();
        var message=JsonSerializer.Serialize(new{id=++id,method,@params=body});
        await client.StandardInput.WriteLineAsync(message.AsMemory(),token);
        var line=new StringBuilder();
        while(line.Length<4*1024*1024)
        {
            if(position==available)
            {
                available=await client.StandardOutput.ReadAsync(buffer.AsMemory(),token);
                if(available==0)throw new NotSupportedException();
                position=0;
            }
            while(position<available)
            {
                var next=buffer[position++];
                if(next!='\n'){line.Append(next);continue;}
                using var json=JsonDocument.Parse(line.ToString());
                line.Clear();
                var value=json.RootElement;
                if(value.TryGetProperty("method",out _) || !value.TryGetProperty("id",out var number) ||
                    number.ValueKind!=JsonValueKind.Number || !number.TryGetInt32(out int received) || received!=id)continue;
                if(value.TryGetProperty("error",out var error))
                {
                    if(method=="mcpServer/tool/call" && error.TryGetProperty("code",out var code) && code.GetInt32()!=-32601)
                        return JsonSerializer.SerializeToElement(new{isError=true});
                    throw new NotSupportedException();
                }
                return value.GetProperty("result").Clone();
            }
        }
        throw new InvalidDataException();
    }

    public void Dispose()
    {
        if(process!=null)
        {
            try {if(!process.HasExited){process.Kill(true);process.WaitForExit(500);}}
            catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
            process=null;
        }
        try {if(Directory.Exists(folder))Directory.Delete(folder,true);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
    }
}
