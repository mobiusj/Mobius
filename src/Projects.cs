namespace Mobius;

internal sealed record ProjectWorkspace(Guid Id,string Root,string Client,string Alias,ProjectDirectory Directory)
{
    internal string ClientName=>Client=="claude"?"Claude Code":"Codex";
}

internal enum ProjectPermission { ActiveTest, ExternalSend, Install, StartTool }

internal sealed partial class ProjectCatalog(string vault)
{
    // Several Shell operations create separate catalog instances for the same user.
    static readonly Lock Gate=new();
    sealed record Index(int Version,ProjectWorkspace[] Items)
    {
        public Dictionary<Guid,Dictionary<string,JsonElement>> Private {get;init;}=new();
        public Dictionary<Guid,ProjectDiagnostics> Diagnostics {get;init;}=new();
        public Dictionary<Guid,PendingCheck> CheckCleanup {get;init;}=new();
        public Dictionary<Guid,Dictionary<string,string>> ToolCleanup {get;init;}=new();
        public Dictionary<Guid,HashSet<ProjectPermission>> Grants {get;init;}=new();
    }
    internal IReadOnlySet<ProjectPermission> Permissions(ProjectWorkspace project)
    {
        var index=Read();
        if(!index.Items.Contains(project))throw new InvalidDataException();
        return index.Grants.GetValueOrDefault(project.Id)??[];
    }

    internal bool Allows(ProjectWorkspace project,ProjectPermission permission)=>Permissions(project).Contains(permission);

    internal void SetPermission(ProjectWorkspace project,ProjectPermission permission,bool allowed)
    {
        lock(Gate)
        {
            var index=Read();
            if(!index.Items.Contains(project))throw new InvalidDataException();
            var grants=index.Grants.GetValueOrDefault(project.Id)??[];
            if(grants.Contains(permission)==allowed)return;
            if(allowed)grants.Add(permission);
            else grants.Remove(permission);
            index.Grants[project.Id]=grants;
            Save(index);
        }
    }
    readonly string file=Path.Combine(vault,"projects.dat");
    Index Read()
    {
        lock(Gate)
        {
            var index=ReadFile();
            bool changed=false;
            foreach(var diagnostic in index.Diagnostics.Values)changed|=diagnostic.Expire();
            if(changed)Save(index);
            return index;
        }
    }
    Index ReadFile()
    {
        if(!File.Exists(file))return new(1,[]);
        var index=Desk.Load<Index>(file);
        if(index.Version!=1)throw new NotSupportedException();
        if(index.Items==null || index.Items.Any(p=>p?.Directory==null || p.Id==Guid.Empty || p.Directory.Root!=p.Root || p.Client is not ("claude" or "codex")))
            throw new InvalidDataException();
        return index;
    }
    internal IReadOnlyList<ProjectWorkspace> Recent=>Read().Items;
    internal (ProjectWorkspace[] Items,Guid[] Cleanup,Guid[] Checks) HomeIndex()
    {
        var index=Read();
        return (index.Items,index.ToolCleanup.Keys.ToArray(),index.CheckCleanup.Keys.ToArray());
    }

    // Project-owned references, statistics and snapshots share the index's lifetime.
    internal T? LoadPrivate<T>(ProjectWorkspace project,string key) where T:class
    {
        var index=Read();
        if(!index.Items.Contains(project))throw new InvalidDataException();
        if(index.Private.TryGetValue(project.Id,out var values) && values.TryGetValue(key,out var value))
            return value.Deserialize<T>();
        return null;
    }

    internal void SavePrivate<T>(ProjectWorkspace project,string key,T? value) where T:class
    {
        lock(Gate)
        {
            var index=Read();
            if(!index.Items.Contains(project))throw new InvalidDataException();
            var values=index.Private.GetValueOrDefault(project.Id)??new();
            if(value==null)values.Remove(key);
            else values[key]=JsonSerializer.SerializeToElement(value);
            index.Private[project.Id]=values;
            Save(index);
        }
    }

    // Hold the catalog lock until the running instance is registered. A delete or
    // relocation and the final launch check must agree on the same binding.
    internal void StartBound(ProjectWorkspace project,Action start)
    {
        lock(Gate)
        {
            if(Read().Items.FirstOrDefault()!=project)throw new InvalidDataException();
            start();
        }
    }

    internal sealed record RecoveryImpact(string Revision,int Models,int PendingModels,int Resources,int PendingResources,int Assigned)
    {
        internal bool CanRecover=>Models>0 || Resources>0 || Assigned>0;
        internal string Summary=>$"模型恢复点 {Models} 个（待处理 {PendingModels} 个），资源恢复点 {Resources} 个（待处理 {PendingResources} 个），已分配 {Assigned} 项。";
    }

    internal RecoveryImpact ReviewRecovery(ProjectWorkspace project)
    {
        lock(Gate)
        {
            var models=ProjectScope.History(this,project);
            var resources=LoadPrivate<ResourceState>(project,MatrixKey);
            var revision=System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {models,resources}));
            return new(Convert.ToHexString(revision),models.Count(p=>!p.Resolved || p.Pending),models.Count(p=>p.Pending),
                resources?.History.Count??0,resources?.History.Count(p=>p.Pending)??0,resources?.Items.Count??0);
        }
    }

    internal void Delete(ProjectWorkspace project,RecoveryImpact expected)
    {
        lock(Gate)
        {
            var index=Read();
            if(index.Items.FirstOrDefault()!=project || ReviewRecovery(project)!=expected)throw new InvalidDataException();
            var tool=LoadPrivate<ProjectTools.Install>(project,ProjectTools.Key);
            RetireCheck(index,project.Id);
            index.Private.Remove(project.Id);
            index.Diagnostics.Remove(project.Id);
            index.Grants.Remove(project.Id);
            SaveWithoutTool(index with {Items=index.Items.Where(item=>item!=project).ToArray()},project,tool);
            if(index.CheckCleanup.ContainsKey(project.Id))CleanupCheck(project.Id);
        }
    }

    internal void Select(ProjectWorkspace project)
    {
        lock(Gate)
        {
            var index=Read();
            if(!index.Items.Contains(project))throw new InvalidDataException();
            if(index.Items[0]!=project)Save(index with {Items=[project,..index.Items.Where(item=>item!=project)]});
        }
    }

    void Save(Index next)
    {
        Desk.Save(file,next);
        if(JsonSerializer.Serialize(ReadFile())!=JsonSerializer.Serialize(next))throw new IOException();
    }

    internal ProjectWorkspace Bind(ProjectDirectory directory,ProjectWorkspace? previous=null,string client="codex")
    {
        if(client is not ("codex" or "claude") || previous!=null && previous.Client!=client)throw new InvalidDataException();
        if(ProjectDirectory.Inspect(directory.Root)!=directory)throw new DirectoryNotFoundException();
        lock(Gate)return BindVerified(directory,previous,client);
    }

    ProjectWorkspace BindVerified(ProjectDirectory directory,ProjectWorkspace? previous,string client)
    {
        var index=Read();
        if(previous!=null)
        {
            if(index.Items.FirstOrDefault()!=previous || ProjectClient.Live(previous)!=null ||
                index.Items.Any(p=>p!=previous && p.Client==client && p.Directory.SameIdentity(directory)))throw new InvalidDataException();
            // A replacement may occupy exactly the old path. Retain the old project
            // so that it can be reconnected to its original directory later.
            if(!previous.Directory.SameIdentity(directory))previous=null;
        }
        var existing=index.Items.FirstOrDefault(p=>p.Client==client && p.Directory.SameIdentity(directory) &&
            p.Root.Equals(directory.Root,StringComparison.OrdinalIgnoreCase));
        if(existing!=null && previous!=existing)
        {
            if(previous!=null || existing.Directory!=directory)throw new InvalidDataException();
            Select(existing);
            return existing;
        }
        var project=new ProjectWorkspace(previous?.Id??Guid.NewGuid(),directory.Root,client,new DirectoryInfo(directory.Root).Name,directory);
        if(previous!=null)
        {
            index.Grants.Remove(previous.Id);
            var resources=LoadPrivate<ResourceState>(previous,MatrixKey);
            if(resources!=null && resources.Directory.SameIdentity(directory))
                index.Private[project.Id][MatrixKey]=JsonSerializer.SerializeToElement(resources with {Directory=directory});
            var history=ProjectScope.History(this,previous);
            if(history.Count>0)
                index.Private[project.Id][ProjectScope.HistoryKey]=JsonSerializer.SerializeToElement(history.Select(point=>point.Relocate(project)));
        }
        Save(index with {Items=[project,..index.Items.Where(item=>item!=previous)]});
        return project;
    }
}
