using System.Security.Cryptography;
using System.Text;

namespace Mobius;

internal sealed record ProjectTools(string Name,string Revision,string? Node,string? Npm,bool Missing)
{
    internal const string Package="@upstash/context7-mcp";
    internal const string Version="4.9.5";
    internal const string Key=nameof(ProjectTools)+".v1";
    internal sealed record Install(Guid Id,string Digest,string Revision);
    internal bool ProjectOnly {get;init;}
    string? NodeRevision {get;init;}
    string? NpmRevision {get;init;}
    string? LauncherRevision {get;init;}
    internal static string? StandardPackage(JsonElement server)
    {
        if(server.TryGetProperty("transport",out var mode) && mode.GetString()!="stdio" ||
            server.TryGetProperty("disabledTools",out var disabled) && disabled.GetArrayLength()>0 ||
            server.TryGetProperty("url",out _) || server.TryGetProperty("env",out _) || server.TryGetProperty("headers",out _))return null;
        if(!server.TryGetProperty("command",out var command) || command.GetString() is not ("npx" or "npx.cmd") ||
            !server.TryGetProperty("args",out var args))return null;
        var values=args.EnumerateArray().Select(a=>a.GetString()).ToArray();
        if(values is not ([_] or ["-y",_]))return null;
        return values[^1] is (Package or Package+"@latest" or Package+"@"+Version)?values[^1]:null;
    }

    internal static ProjectTools? Inspect(ProjectWorkspace project,ProjectCatalog? projects=null)
    {
        if(ProjectDirectory.Inspect(project.Root)!=project.Directory)throw new DirectoryNotFoundException();
        using var doc=ProjectResource.Library();
        if(doc==null)return null;
        if(!doc.RootElement.TryGetProperty("mcp",out var servers))return null;
        var matches=servers.EnumerateArray().Where(s=>s.GetProperty("name").GetString()?.Equals("context7",StringComparison.OrdinalIgnoreCase)==true).ToArray();
        if(matches.Length!=1)return null;
        var server=matches.Single();
        if(StandardPackage(server)==null)return null;
        bool shared=server.TryGetProperty("agents",out var agents) && agents.ValueKind==JsonValueKind.Array && agents.EnumerateArray().Any(a=>a.GetString()==project.Client);
        var dirs=ProjectClient.LocalDirectories();
        string? Find(string path)=>dirs.Select(d=>Path.Combine(d,path)).FirstOrDefault(File.Exists);
        var revision=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(server.GetRawText())));
        var binding=projects?.Resources(project).Items.GetValueOrDefault("MCP:"+server.GetProperty("name").GetString());
        if(binding==null?!shared:binding.Revision!=revision)return null;
        var node=Find("node.exe");
        var npm=Find(Path.Combine("node_modules","npm","bin","npm-cli.js"));
        var npx=Find("npx.cmd")??(server.GetProperty("command").GetString()=="npx"?Find("npx.exe"):null);
        return new(server.GetProperty("name").GetString()!,revision,node,npm,npx==null) {
            ProjectOnly=!shared,
            NodeRevision=node!=null?ProjectScope.ClientRevision(new(node)):null,
            NpmRevision=node!=null && npm!=null?ProjectScope.ClientRevision(new(npm)):null,
            LauncherRevision=shared && npx!=null?ProjectScope.ClientRevision(new(npx)):null
        };
    }

    internal sealed record Launch(ProjectTools Tool,Install Installed)
    {
        internal void Apply(ProcessStartInfo start,ProjectCatalog projects,ProjectWorkspace project)
        {
            if(project.Client!="codex" || Tool.Node==null || projects.CheckedTool(project,Tool)!=Installed)throw new InvalidDataException();
            projects.CheckToolAccess(project,Tool,false);
            string entry=Entry(projects.ToolFolder(Installed.Id));
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add($"mcp_servers.{Tool.Name}.command={JsonSerializer.Serialize(Tool.Node)}");
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add($"mcp_servers.{Tool.Name}.args=[{JsonSerializer.Serialize(entry)}]");
        }
    }

    internal static ProcessStartInfo Isolate(ProcessStartInfo start,string folder)
    {
        start.CreateNoWindow=true;
        start.WorkingDirectory=folder;
        start.UseShellExecute=false;
        start.RedirectStandardOutput=true;
        start.RedirectStandardError=true;
        start.Environment.Clear();
        foreach(var key in new[]{"SystemRoot","WINDIR","PATH","PATHEXT","DOTNET_ROOT","DOTNET_ROOT_X64"})
            start.Environment[key]=Environment.GetEnvironmentVariable(key);
        foreach(var key in new[]{"HOME","USERPROFILE","APPDATA","LOCALAPPDATA","TEMP","TMP","CODEX_HOME"})start.Environment[key]=folder;
        return start;
    }

    internal static string Entry(string folder)
    {
        var package=Path.Combine(folder,"node_modules","@upstash","context7-mcp");
        using var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(package,"package.json")));
        var item=json.RootElement;
        var bin=item.GetProperty("bin");
        var file=(bin.ValueKind==JsonValueKind.String?bin:bin.EnumerateObject().Single().Value).GetString();
        if(item.GetProperty("name").GetString()!=Package || item.GetProperty("version").GetString()!=Version ||
            file is not ("dist/index.js" or "./dist/index.js"))throw new InvalidDataException();
        var path=Path.Combine(package,"dist","index.js");
        if(!File.Exists(path))throw new FileNotFoundException();
        return path;
    }

    internal static string Digest(string folder,CancellationToken token=default,Dictionary<string,string>? manifest=null)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Read(string path)
        {
            token.ThrowIfCancellationRequested();
            var attr=File.GetAttributes(path);
            if(attr.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException();
            var relative=Path.GetRelativePath(folder,path);
            var name=Encoding.UTF8.GetBytes(relative);
            hash.AppendData(BitConverter.GetBytes(name.Length));
            hash.AppendData(name);
            if(attr.HasFlag(FileAttributes.Directory))
            {
                hash.AppendData([0]);
                if(manifest!=null)manifest[relative]="";
                foreach(var next in Directory.EnumerateFileSystemEntries(path).Order(StringComparer.Ordinal))Read(next);
                return;
            }
            hash.AppendData([1]);
            using var stream=File.OpenRead(path);
            var digest=SHA256.HashData(stream);
            hash.AppendData(digest);
            if(manifest!=null)manifest[relative]=Convert.ToHexString(digest);
        }
        Read(folder);
        token.ThrowIfCancellationRequested();
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal async Task<Install> Repair(ProjectCatalog projects,ProjectWorkspace project,CancellationToken token)
    {
        if(Node==null || Npm==null)throw new FileNotFoundException();
        projects.CheckToolAccess(project,this,true);
        var id=Guid.NewGuid();
        string folder=projects.ToolFolder(id);
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder,"package.json"),"{}");
            var start=Isolate(new(Node),folder);
            foreach(var arg in new[]{Npm,"install",Package+"@"+Version,"--ignore-scripts","--no-bin-links","--no-audit","--no-fund",
                "--registry=https://registry.npmjs.org/","--cache=./cache","--userconfig=./user.cfg","--globalconfig=./global.cfg",
                "--logs-max=0","--no-update-notifier","--strict-ssl"})start.ArgumentList.Add(arg);
            projects.CheckToolAccess(project,this,true);
            token.ThrowIfCancellationRequested();
            using var process=Process.Start(start)??throw new IOException();
            try
            {
                await Task.WhenAll(process.StandardOutput.BaseStream.CopyToAsync(Stream.Null),process.StandardError.BaseStream.CopyToAsync(Stream.Null),
                    process.WaitForExitAsync()).WaitAsync(token);
                if(process.ExitCode!=0)throw new IOException();
            }
            finally {if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync();}}
            var digest=Digest(folder);
            Entry(folder);
            var install=new Install(id,digest,Revision);
            projects.CommitTool(project,this,install,token);
            return install;
        }
        catch
        {
            if(projects.Recent.Contains(project) && projects.LoadPrivate<Install>(project,Key)?.Id==id)throw;
            Directory.Delete(folder,true);
            throw;
        }
    }
}

internal sealed partial class ProjectCatalog
{
    internal string ToolFolder(Guid id)=>Path.Combine(Path.GetDirectoryName(file)!,"Tools",id.ToString("N"));

    internal void CheckToolAccess(ProjectWorkspace project,ProjectTools tool,bool install,bool call=false)
    {
        var grants=Permissions(project);
        if(!grants.Contains(ProjectPermission.ExternalSend) || !grants.Contains(install?ProjectPermission.Install:ProjectPermission.StartTool) ||
            call && !grants.Contains(ProjectPermission.ActiveTest))throw new UnauthorizedAccessException();
        if(Recent.FirstOrDefault()!=project || ProjectTools.Inspect(project,this)!=tool)throw new InvalidDataException();
    }

    internal void CommitTool(ProjectWorkspace project,ProjectTools tool,ProjectTools.Install install,CancellationToken token)
    {
        lock(Gate)
        {
            CheckToolAccess(project,tool,true);
            if(LoadPrivate<ProjectTools.Install>(project,ProjectTools.Key)!=null)throw new InvalidDataException();
            token.ThrowIfCancellationRequested();
            SavePrivate(project,ProjectTools.Key,install);
        }
    }

    internal bool RemoveTool(ProjectWorkspace project,ProjectTools.Install expected,CancellationToken token)
    {
        lock(Gate)
        {
            token.ThrowIfCancellationRequested();
            var index=Read();
            if(index.Items.FirstOrDefault()!=project || LoadPrivate<ProjectTools.Install>(project,ProjectTools.Key)!=expected)
                throw new InvalidDataException();
            return SaveWithoutTool(index,project,expected,token);
        }
    }

    // Commit the cleanup manifest and detach the registration in one encrypted save.
    bool SaveWithoutTool(Index index,ProjectWorkspace project,ProjectTools.Install? saved,CancellationToken token=default)
    {
        if(ProjectClient.Live(project)!=null)throw new IOException();
        if(saved==null){Save(index);return true;}
        index.Private.GetValueOrDefault(project.Id)?.Remove(ProjectTools.Key);
        var folder=ToolFolder(saved.Id);
        if(!Directory.Exists(folder))
        {
            token.ThrowIfCancellationRequested();
            Save(index);
            return true;
        }
        var manifest=new Dictionary<string,string>();
        if(ProjectTools.Digest(folder,token,manifest)!=saved.Digest)throw new InvalidDataException();
        index.ToolCleanup.Add(saved.Id,manifest);
        token.ThrowIfCancellationRequested();
        Save(index);
        return CleanupTool(saved.Id);
    }

    internal bool CleanupTool(Guid id)
    {
        lock(Gate)
        {
            try
            {
                var index=Read();
                if(!index.ToolCleanup.TryGetValue(id,out var expected))return true;
                var folder=ToolFolder(id);
                if(Directory.Exists(folder))
                {
                    var existing=new Dictionary<string,string>();
                    ProjectTools.Digest(folder,manifest:existing);
                    if(existing.Any(pair=>expected.GetValueOrDefault(pair.Key)!=pair.Value))return false;
                    // Walk only the verified entries. New files prevent an empty-directory delete.
                    foreach(var (name,digest) in existing.Reverse())
                    {
                        var path=name=="."?folder:Path.Combine(folder,name);
                        if(digest.Length==0)Directory.Delete(path);
                        else
                        {
                            using var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
                            if(Convert.ToHexString(SHA256.HashData(input))!=digest)return false;
                            File.Delete(path);
                        }
                    }
                }
                index.ToolCleanup.Remove(id);
                Save(index);
                return true;
            }
            catch(Exception){return false;}
        }
    }

    internal ProjectTools.Install? CheckedTool(ProjectWorkspace project,ProjectTools tool)
    {
        var saved=RegisteredTool(project);
        if(saved!=null && saved.Revision!=tool.Revision)throw new InvalidDataException();
        return saved;
    }

    internal ProjectTools.Install? RegisteredTool(ProjectWorkspace project)
    {
        var saved=LoadPrivate<ProjectTools.Install>(project,ProjectTools.Key);
        if(saved==null)return null;
        var folder=ToolFolder(saved.Id);
        if(ProjectTools.Digest(folder)!=saved.Digest)throw new InvalidDataException();
        ProjectTools.Entry(folder);
        return saved;
    }
}
