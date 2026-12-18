using System.Text;

namespace Mobius;

internal sealed record ResourceBinding(string Revision,TaskTool Need,byte[]? File);
internal sealed record ResourceChange(string Key,ResourceBinding? Before,ResourceBinding? After);
internal sealed record ResourcePoint(Guid Id,ResourceChange[] Changes,bool Pending,TaskTool PreviousContext)
{
    public bool KeepContext {get;init;}
    internal TaskTool RestoredContext(TaskTool current)
    {
        var change=Changes.FirstOrDefault(c=>ProjectResource.IsContext(c.Key));
        return KeepContext || change==null || current!=(change.After?.Need??TaskTool.None)?current:PreviousContext;
    }
    internal ResourceBinding? Restore(ResourceChange change,TaskTool current)
    {
        if(!ProjectResource.IsContext(change.Key) || change.Before==null)return change.Before;
        var need=RestoredContext(current);
        return need==TaskTool.None?null:change.Before with {Need=need};
    }
}
internal sealed record ResourceState(ProjectDirectory Directory,Dictionary<string,ResourceBinding> Items,List<ResourcePoint> History)
{
    public Dictionary<string,string> DisabledRevisions {get;init;}=new();
    internal TaskTool Need(string key)=>Items.GetValueOrDefault(key)?.Need??TaskTool.None;
    internal void SetBinding(string key,ResourceBinding? binding)
    {
        var identity=key.ToUpperInvariant();
        if(binding!=null)
        {
            Items[key]=binding;
            DisabledRevisions.Remove(identity);
        }
        else if(Items.Remove(key,out var removed))DisabledRevisions[identity]=removed.Revision;
    }
    internal void UpdateContext(TaskTool requirement)
    {
        foreach(var key in Items.Keys.Where(ProjectResource.IsContext).ToArray())
        {
            if(requirement==TaskTool.None)SetBinding(key,null);
            else Items[key]=Items[key] with {Need=requirement};
        }
        // A later task edit owns the requirement, even if it eventually returns to the same value.
        for(int i=0;i<History.Count;i++)
            if(History[i].Changes.Any(c=>ProjectResource.IsContext(c.Key)))History[i]=History[i] with {KeepContext=true};
    }
}
internal sealed record ResourceResult(string Key,TaskTool Need,string Error);

internal sealed partial class ProjectCatalog
{
    internal const string MatrixKey="project.resources.v1";
    void SaveResources(ProjectWorkspace project,ResourceState state,TaskTool requirement)
    {
        var index=Read();
        var values=index.Private.GetValueOrDefault(project.Id)??new();
        values[MatrixKey]=JsonSerializer.SerializeToElement(state);
        if(requirement==TaskTool.None)values.Remove(RequirementKey);
        else values[RequirementKey]=JsonSerializer.SerializeToElement(requirement.ToString());
        index.Private[project.Id]=values;
        Save(index);
    }
    internal ResourceState Resources(ProjectWorkspace project)
    {
        var state=LoadPrivate<ResourceState>(project,MatrixKey)??new(project.Directory,new(),[]);
        if(ProjectDirectory.Inspect(project.Root)!=project.Directory)throw new DirectoryNotFoundException();
        if(state.Directory.Volume!=project.Directory.Volume || state.Directory.FileId!=project.Directory.FileId)
            throw new ScopeFailure("资源属于其他目录，请重新核对原项目后再继续。");
        // Older project records only retained disabled versions in recovery points.
        foreach(var change in state.History.SelectMany(point=>point.Changes))
            if(change.After==null && change.Before!=null && !state.Items.ContainsKey(change.Key))
                state.DisabledRevisions.TryAdd(change.Key.ToUpperInvariant(),change.Before.Revision);
        if(state.Items.Keys.Any(ProjectResource.IsContext))
        {
            var context=TaskRequirement(project);
            if(state.Items.Any(p=>ProjectResource.IsContext(p.Key) && p.Value.Need!=context))state.UpdateContext(context);
        }
        return state with {Directory=project.Directory};
    }

    internal void KeepExternal(ProjectWorkspace project,ResourceState expected,string key)
    {
        lock(Gate)
        {
            var state=Resources(project);
            if(Recent.FirstOrDefault()!=project || JsonSerializer.Serialize(state)!=JsonSerializer.Serialize(expected) ||
                state.History.FirstOrDefault() is not {Pending:true} point || !point.Changes.Any(x=>x.Key==key))throw new InvalidDataException();
            state.SetBinding(key,null);
            for(int i=state.History.Count-1;i>=0;i--)
            {
                var previous=state.History[i];
                var changes=previous.Changes.Where(c=>c.Key!=key).ToArray();
                if(changes.Length==0)state.History.RemoveAt(i);
                else state.History[i]=previous with {Changes=changes};
            }
            SavePrivate(project,MatrixKey,state);
        }
    }

    internal ResourceResult[] Assign(ProjectWorkspace project,ResourceState expected,ProjectResource[] rows,
        IReadOnlyDictionary<string,string> trusted,Dictionary<string,TaskTool> pending,bool undo,DateTimeOffset expires,string? account,TaskTool context)
    {
        lock(Gate)
        {
            var state=Resources(project);
            ProjectResource.CheckRoot(project);
            if(Recent.FirstOrDefault()!=project || TaskRequirement(project)!=context || ProjectAccounts.Read(this,project).Expected!=account || DateTimeOffset.UtcNow>expires ||
                JsonSerializer.Serialize(state)!=JsonSerializer.Serialize(expected))throw new InvalidDataException();
            var current=ProjectResource.Read().ToDictionary(x=>x.Key);
            var originals=rows.ToDictionary(x=>x.Key);
            var results=new List<ResourceResult>();
            var changes=new List<ResourceChange>();
            var last=state.History.FirstOrDefault();
            if(!undo && last?.Pending==true)throw new InvalidDataException();
            foreach(var (key,need) in pending)
            {
                var prior=state.Items.GetValueOrDefault(key);
                ResourceBinding? desired=null;
                if(undo)
                {
                    var entry=last!.Changes.Single(x=>x.Key==key);
                    prior=entry.After;
                    desired=last.Restore(entry,context);
                }
                else if(need!=TaskTool.None)
                {
                    if(!current.TryGetValue(key,out var row) || row.Revision!=originals[key].Revision || row.Problem.Length>0 || !row.Trusted(state,trusted))
                        throw new InvalidDataException();
                    try {desired=row.Bind(project,need);}
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        results.Add(new(key,need,"依赖缺失或资源格式不支持，请核对来源和文件权限"));
                        continue;
                    }
                }
                if(!undo && prior!=null && desired!=null && prior.Revision==desired.Revision && prior.Need==desired.Need &&
                    (current[key].Context || current[key].Matches(project,prior)))
                {
                    results.Add(new(key,need,""));
                    continue;
                }
                if(!undo && prior==null && desired?.File!=null && ProjectResource.Occupied(project,key))
                {
                    results.Add(new(key,need,"目标已有文件，请核对所有权和读写权限"));
                    continue;
                }
                changes.Add(new(key,prior,desired));
            }
            if(changes.Count==0)return results.ToArray();
            var point=new ResourcePoint(Guid.NewGuid(),changes.ToArray(),true,context);
            if(undo)state.History[0]=last! with {Pending=true};
            else state.History.Insert(0,point);
            SavePrivate(project,MatrixKey,state);
            var applied=new List<ResourceChange>();
            foreach(var change in changes)
            {
                try
                {
                    ProjectResource.Write(project,change);
                    state.SetBinding(change.Key,change.After);
                    if(ProjectResource.IsContext(change.Key))context=undo?last!.RestoredContext(context):pending[change.Key];
                    applied.Add(change);
                    results.Add(new(change.Key,pending[change.Key],""));
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    results.Add(new(change.Key,pending[change.Key],"目标已存在、只读或被改动，请核对权限与所有权"));
                }
            }
            state.History.RemoveAt(0);
            if(undo)
            {
                var remaining=last!.Changes.Where(x=>applied.All(a=>a.Key!=x.Key)).ToArray();
                if(remaining.Length>0)state.History.Insert(0,last with {Changes=remaining,Pending=true});
            }
            else if(applied.Count>0)state.History.Insert(0,point with {Changes=applied.ToArray(),Pending=false});
            if(state.History.Count>20)state.History.RemoveRange(20,state.History.Count-20);
            SaveResources(project,state,context);
            return results.ToArray();
        }
    }
}

internal sealed partial record ProjectResource
{
    internal static void CheckRoot(ProjectWorkspace project)
    {
        string root=project.Directory.Target;
        bool Same(string? path,string expected)=>path!=null && Path.IsPathFullyQualified(path) &&
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)).Equals(expected,StringComparison.OrdinalIgnoreCase);
        if(Same(Environment.GetEnvironmentVariable("USERPROFILE"),root) || Same(Environment.GetEnvironmentVariable("HOME"),root) ||
            Same(Environment.GetEnvironmentVariable("CODEX_HOME"),Path.Combine(root,".codex")) ||
            Same(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"),Path.Combine(root,".claude")))
            throw new ScopeFailure("项目配置与共享用户目录重合，请选择独立项目子目录。");
    }

    internal ResourceBinding Bind(ProjectWorkspace project,TaskTool need)
    {
        if(Kind=="技能")return new(Revision,need,Skill??throw new InvalidDataException());
        if(Kind=="MCP")
        {
            if(!Context && Command==null)throw new InvalidDataException();
            return new(Revision,need,null);
        }
        string Text(string field)=>Definition.TryGetProperty(field,out var value) && value.ValueKind==JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(value.GetString())?value.GetString()!:throw new InvalidDataException();
        if(new[]{"skills","mcp","tools","disallowedTools","front","model","effort"}.Any(key=>Definition.TryGetProperty(key,out _)))
            throw new InvalidDataException();
        string name=JsonSerializer.Serialize(Name);
        string description=JsonSerializer.Serialize(Text("description"));
        string prompt=Text("prompt");
        string body=project.Client=="claude"?$"---\nname: {name}\ndescription: {description}\n---\n{prompt}\n":
            $"name = {name}\ndescription = {description}\ndeveloper_instructions = {JsonSerializer.Serialize(prompt)}\n";
        return new(Revision,need,Encoding.UTF8.GetBytes(body));
    }

    static string Target(ProjectWorkspace project,string key)
    {
        CheckRoot(project);
        var name=key[(key.IndexOf(':')+1)..];
        if(!ValidName(name))throw new InvalidDataException();
        bool claude=project.Client=="claude";
        string folder=project.Directory.Target;
        bool skill=key.StartsWith("技能:",StringComparison.Ordinal);
        var parts=skill?new[]{claude?".claude":".agents","skills",name}:new[]{claude?".claude":".codex","agents"};
        foreach(var part in parts)
        {
            folder=Path.Combine(folder,part);
            if(Directory.Exists(folder) && File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException();
        }
        return Path.Combine(folder,skill?"SKILL.md":name+(claude?".md":".toml"));
    }

    internal static bool Occupied(ProjectWorkspace project,string key)
    {
        try
        {
            File.GetAttributes(Target(project,key));
            return true;
        }
        catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException){return false;}
        catch(Exception){return true;}
    }

    internal bool Matches(ProjectWorkspace project,ResourceBinding binding)
    {
        if(Kind=="MCP")return Command!=null;
        try
        {
            var path=Target(project,Key);
            return binding.File is {} bytes && File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) &&
                new FileInfo(path).Length==bytes.Length && File.ReadAllBytes(path).SequenceEqual(bytes);
        }
        catch(Exception){return false;}
    }

    internal static void Write(ProjectWorkspace project,ResourceChange change)
    {
        if(ProjectDirectory.Inspect(project.Root)!=project.Directory)throw new InvalidDataException();
        var before=change.Before?.File;
        var after=change.After?.File;
        if(before==null && after==null)return;
        var path=Target(project,change.Key);
        if(File.Exists(path))
        {
            if(before==null || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
                new FileInfo(path).Length!=before.Length || !File.ReadAllBytes(path).SequenceEqual(before))throw new InvalidDataException();
            if(after==null)
            {
                File.Delete(path);
                if(File.Exists(path))throw new IOException();
                return;
            }
            if(!after.SequenceEqual(before))throw new InvalidDataException();
            return;
        }
        if(after==null)return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                file.Write(after);
                file.Flush(true);
            }
            if(Target(project,change.Key)!=path || ProjectDirectory.Inspect(project.Root)!=project.Directory)throw new InvalidDataException();
            File.Move(temp,path);
            if(!File.ReadAllBytes(path).SequenceEqual(after))throw new InvalidDataException();
        }
        finally {File.Delete(temp);}
    }
}
