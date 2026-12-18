using System.Text.RegularExpressions;

namespace Mobius;

internal sealed record LaunchChoice(bool Fresh=false,ScopePlan? Plan=null,bool Keep=false);

internal static class ProjectClient
{
    static string SessionKey(ProjectWorkspace project)=>project.Client+".session.v1";
    sealed record Session(Guid Id,ulong Volume,Guid FileId)
    {
        internal bool OwnedBy(ProjectDirectory directory)=>Id!=Guid.Empty && Volume==directory.Volume && FileId==directory.FileId;
    }

    internal static bool HasSession(ProjectCatalog projects,ProjectWorkspace project)=>projects.LoadPrivate<Session>(project,SessionKey(project))!=null;

    internal static async Task BindSession(ProjectCatalog projects,ProjectWorkspace project,Guid id,CancellationToken cancel)
    {
        var directory=ProjectDirectory.Inspect(project.Root);
        if(directory!=project.Directory || id==Guid.Empty || Live(project)!=null)throw new InvalidDataException();
        var session=new Session(id,directory.Volume,directory.FileId);
        bool matches=project.Client=="claude"?Matches(directory,session):await CodexMatches(Codex(),directory,session,cancel);
        cancel.ThrowIfCancellationRequested();
        if(!matches || ProjectDirectory.Inspect(project.Root)!=directory || Live(project)!=null)throw new InvalidDataException();
        projects.SavePrivate(project,SessionKey(project),session);
    }

    static async Task<bool> CodexMatches(ProcessStartInfo client,ProjectDirectory directory,Session session,CancellationToken cancel)
    {
        if(!session.OwnedBy(directory))return false;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var help=await ProbeAsync(client,"--help",timeout.Token);
            if(!Regex.IsMatch(help,@"(?m)^\s*resume\s"))return false;
            var start=new ProcessStartInfo(client.FileName);
            foreach(var argument in client.ArgumentList)start.ArgumentList.Add(argument);
            await using var server=new CodexServer(start,timeout.Token);
            await server.Initialize();
            var result=await server.Request(2,"thread/read",new {threadId=session.Id,includeTurns=false});
            var thread=result.GetProperty("thread");
            return thread.GetProperty("id").GetGuid()==session.Id && !thread.GetProperty("ephemeral").GetBoolean() &&
                thread.GetProperty("cwd").GetString()==directory.Target;
        }
        catch(Exception){cancel.ThrowIfCancellationRequested();return false;}
    }
    internal sealed record Capabilities(string Version,string Help,DateTimeOffset Checked,bool Resume,string Revision)
    {
        internal string Summary(bool linked,bool results)
        {
            string helpState=Help.Length==0?"未知":"受限";
            string isolation=Help.Contains("--model")?"支持模型隔离":helpState;
            return $"版本 {Version} · 核对时间 {Checked.LocalDateTime:MM-dd HH:mm:ss}\n定位 支持 · 启动 支持 · 隔离 {isolation} · 续接 {(Resume?"支持":helpState)}\n工具清单 未知 · 工具结果 {(results?"支持":"未知")} · 请求关联 {(linked?"支持":"未知")}";
        }
    }

    internal static async Task<Capabilities> Probe(ProjectWorkspace project,CancellationToken cancel)
    {
        var client=project.Client=="claude"?Claude():Codex();
        var revision=ProjectScope.ClientRevision(client);
        var version=ProbeAsync(client,"--version",cancel);
        var help=ProbeAsync(client,"--help",cancel);
        await Task.WhenAll(version,help);
        var claude=project.Client=="claude";
        var match=Regex.Match(await version,claude?@"\A([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}) \(Claude Code\)\z":@"\Acodex-cli ([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\z");
        var text=await help;
        bool resume=claude?Regex.IsMatch(text,@"(?m)^\s*(?:-r,\s*)?--resume\s") && Regex.IsMatch(text,@"(?m)^\s*--session-id\s"):
            Regex.IsMatch(text,@"(?m)^\s*resume\s");
        return new(match.Success?match.Groups[1].Value:"未知",text,DateTimeOffset.UtcNow,resume,revision);
    }

    internal sealed record Launch(bool Opened,string Message,GatewayObservation? Observation=null,Instance? Client=null);

    // Recent CLIs also search other projects for a UUID. Check only our own transcript
    // before passing a reference. Never use global recency or inspect unrelated files.
    sealed record TranscriptMetadata(Guid? sessionId,string? cwd,string? type);
    static bool Matches(ProjectDirectory directory,Session session)
    {
        if(!session.OwnedBy(directory))return false;
        string config=Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR")??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude");
        if(!Path.IsPathFullyQualified(config) || config.StartsWith(@"\\") || config.StartsWith("//"))return false;
        var folder=Environment.GetEnvironmentVariable("CLAUDE_CODE_PROJECT_DIR_NAME")??
            Regex.Replace(directory.Target,"[^A-Za-z0-9]","-");
        if(!Regex.IsMatch(folder,@"\A[A-Za-z0-9_.-]{1,200}\z") || folder is "." or "..")return false;
        try
        {
            string path=Path.Combine(config,"projects",folder,session.Id+".jsonl");
            if(!File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return false;
            using var file=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(file.Length>32*1024*1024)return false;
            using var reader=new StreamReader(file);
            bool confirmed=false;
            while(reader.ReadLine() is {} line)
            {
                if(string.IsNullOrWhiteSpace(line))continue;
                var meta=JsonSerializer.Deserialize<TranscriptMetadata>(line);
                if(meta==null || meta.sessionId is {} other && other!=session.Id)return false;
                if(meta.cwd==null)continue;
                if(meta.sessionId!=session.Id || !directory.Target.Equals(meta.cwd,StringComparison.Ordinal))return false;
                if(meta.type is "user" or "assistant")confirmed=true;
            }
            return confirmed;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException) {return false;}
    }
    internal static ProcessStartInfo Codex()=>Locate("codex","@openai","codex","bin","codex.js");
    internal static ProcessStartInfo Claude()=>Locate("claude","@anthropic-ai","claude-code","cli.js");

    internal static string[] LocalDirectories()=>(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)
        .Select(p=>p.Trim('"')).Where(p=>Path.IsPathFullyQualified(p) && !p.StartsWith(@"\") && !p.StartsWith("//")).ToArray();

    static ProcessStartInfo Locate(string name,params string[] entry)
    {
        var directories=LocalDirectories();
        string? Find(string relative)=>directories.Select(p=>Path.Combine(p,relative)).FirstOrDefault(File.Exists);
        if(Find(name+".exe") is {} exe)return new(exe);
        if(Find(Path.Combine(["node_modules",..entry])) is {} script && Find("node.exe") is {} node)
            return new(node){ArgumentList={script}};
        throw new FileNotFoundException();
    }

    internal static async Task<string> ProbeAsync(ProcessStartInfo client,string option,CancellationToken cancel=default)
    {
        cancel.ThrowIfCancellationRequested();
        var start=new ProcessStartInfo(client.FileName) {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
            WorkingDirectory=Path.GetDirectoryName(client.FileName)!
        };
        foreach(var argument in client.ArgumentList)start.ArgumentList.Add(argument);
        start.ArgumentList.Add(option);
        using var process=Process.Start(start)??throw new IOException();
        var buffer=new char[64*1024];
        var output=process.StandardOutput.ReadBlockAsync(buffer,0,buffer.Length);
        var error=process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            await Task.WhenAll(output,error,process.WaitForExitAsync()).WaitAsync(TimeSpan.FromSeconds(4),cancel);
            return process.ExitCode==0 && output.Result<buffer.Length?new string(buffer,0,output.Result).Trim():"";
        }
        catch(Exception ex) when(ex is TimeoutException or OperationCanceledException)
        {
            if(!process.HasExited)process.Kill();
            cancel.ThrowIfCancellationRequested();
            return "";
        }
    }

    static readonly Dictionary<ProjectWorkspace,Instance> Running=[];
    static readonly HashSet<string> ChangingLogin=[];

    internal static bool BeginLoginChange(string client)
    {
        lock(Running)return !Running.Keys.Any(project=>project.Client==client) && ChangingLogin.Add(client);
    }

    internal static void EndLoginChange(string client)
    {
        lock(Running)ChangingLogin.Remove(client);
    }

    // A launch retains the original process handle through exit. Never reacquire
    // ownership by executable, PID, working directory or a saved session ID.
    internal sealed class Instance
    {
        readonly Process process;
        readonly ProjectWorkspace project;
        internal int Id {get;}
        internal bool Stopping {get;private set;}
        internal Task<int> Exit {get;}

        internal Instance(ProjectWorkspace project,Process process)
        {
            this.project=project;
            this.process=process;
            Id=process.Id;
            Running.Add(project,this);
            Exit=WaitForExit();
        }

        async Task<int> WaitForExit()
        {
            try
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
                return process.ExitCode;
            }
            finally
            {
                lock(Running)
                {
                    Running.Remove(project);
                    process.Dispose();
                }
            }
        }

        internal bool Stop()
        {
            lock(Running)
            {
                if(Running.GetValueOrDefault(project)!=this || Stopping || process.HasExited)return false;
                process.Kill();
                Stopping=true;
                return true;
            }
        }
    }

    internal static Instance? Live(ProjectWorkspace project)
    {
        lock(Running)return Running.GetValueOrDefault(project);
    }

    internal static bool IsActive(int id)
    {
        lock(Running)return Running.Values.Any(process=>process.Id==id);
    }

    internal static ProjectWorkspace[] Active(string client)
    {
        lock(Running)return Running.Keys.Where(p=>p.Client==client).ToArray();
    }

    internal static async Task<Launch> StartAsync(ProjectWorkspace project,ProjectCatalog projects,Capabilities capabilities,bool preview,LaunchChoice choice,CancellationToken cancel,Func<Task> verifyAccount,string? isolated=null,ProjectTools.Launch? tools=null,Action<ScopePhase,int>? progress=null,ResourceLaunch? resources=null,bool observeContext=false)
    {
        if(ProjectDirectory.Inspect(project.Root)!=project.Directory)throw new DirectoryNotFoundException();
        var (fresh,plan,keep)=choice;
        var start=project.Client switch {
            "claude"=>Claude(),
            "codex"=>Codex(),
            _=>throw new NotSupportedException()
        };
        if(plan!=null && (plan.Project!=project || ProjectScope.ClientRevision(start)!=plan.ClientRevision))throw new InvalidDataException();
        var support="";
        if(ProjectScope.ClientRevision(start)!=capabilities.Revision)throw new ScopeFailure("客户端已变化，请重新检查。");
        var help=capabilities.Help;
        Session? created=null;
        string nativeSession="";
        var session=fresh?null:projects.LoadPrivate<Session>(project,SessionKey(project));
        if(project.Client=="codex" && session!=null)
        {
            if(!await CodexMatches(start,project.Directory,session,cancel))
                return new(false,"Codex · 无法核对项目会话，请检查客户端版本与项目目录，重新检测或新建会话。");
            nativeSession=session.Id.ToString("D");
            support=" · 已请求恢复本项目会话";
        }
        if(project.Client=="claude")
        {
            if(capabilities.Version=="未知")return new(false,"Claude Code 版本未知，请检查官方 CLI 安装后重试。");
            bool resume=capabilities.Resume;
            var capability=resume?"支持续接":help.Length==0?"续接未知":"续接受限";
            support=$" {capabilities.Version} · {capability}";
            if(session!=null && (!resume || !Matches(project.Directory,session)))
                return new(false,"Claude Code"+support+" · 无法核对项目会话，请重新检测或新建会话。");
            if(resume)
            {
                if(session==null)created=new(Guid.NewGuid(),project.Directory.Volume,project.Directory.FileId);
                start.ArgumentList.Add(session==null?"--session-id":"--resume");
                nativeSession=(session??created!).Id.ToString("D");
                start.ArgumentList.Add(nativeSession);
                support+=session==null?" · 新会话":" · 已请求恢复本项目会话";
            }
        }
        var directory=ProjectDirectory.Inspect(project.Root);
        if(directory!=project.Directory)throw new DirectoryNotFoundException();
        start.UseShellExecute=false;
        start.CreateNoWindow=preview;
        start.WorkingDirectory=directory.Target;
        if(resources!=null && resources.Stamp.Length>0)
        {
            resources.Apply(start,project.Client,help);
            support+=" · 项目资源已核对，加载与使用待验证";
        }
        cancel.ThrowIfCancellationRequested();
        Instance? instance=null;
        GatewayObservation? observation=null;
        void Open()
        {
            if(ProjectDirectory.Inspect(project.Root)!=directory || ProjectScope.ClientRevision(project.Client=="claude"?Claude():Codex())!=capabilities.Revision)
                throw new ScopeFailure("客户端或项目目录已变化，请重新检查。");
            if(tools!=null)
            {
                tools.Apply(start,projects,project);
                support+=" · 已请求使用 Context7 专用副本，实际加载待验证";
            }
            cancel.ThrowIfCancellationRequested();
            if(ResourceLaunch.Check(projects,project).Stamp!=(resources?.Stamp??""))throw new ScopeFailure("项目资源或权限已变化，请重新核对。");
            resources?.VerifySharedContext(projects,project);
            if(project.Client=="codex" && nativeSession.Length>0)
            {
                start.ArgumentList.Add("resume");
                start.ArgumentList.Add(nativeSession);
            }
            projects.StartBound(project,()=> {
                lock(Running)
                {
                    if(Running.ContainsKey(project))throw new ScopeFailure("项目已在运行，请返回当前会话。");
                    if(ChangingLogin.Contains(project.Client))throw new ScopeFailure("全局登录冲突，请等待客户端完成账号切换后重试。");
                    var process=Process.Start(start)??throw new IOException();
                    observation=GatewayObservation.Start(process,project.Client,nativeSession,observeContext);
                    instance=new(project,process);
                }
            });
        }
        if(plan==null)
        {
            await verifyAccount();
            Open();
        }
        else
        {
            if(!keep && plan.Scope==ModelScope.Instance)
            {
                start.ArgumentList.Add("--model");
                start.ArgumentList.Add(plan.Desired);
            }
            var scope=new ProjectScope(projects,isolated,progress);
            if(!await scope.Commit(plan,keep,cancel,verifyAccount,Open))support+=" · 恢复点完成状态保存失败，请检查恢复记录";
        }
        if(created!=null || fresh)
        {
            try {projects.SavePrivate(project,SessionKey(project),created);}
            catch(Exception) {support+=" · 会话引用保存失败，请检查本机存储";}
        }
        return new(true,"已打开 "+project.ClientName+support,observation,instance);
    }
}
