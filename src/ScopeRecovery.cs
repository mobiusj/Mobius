namespace Mobius;

internal sealed class ScopeFailure(string message):IOException(message);

internal sealed partial class ProjectScope
{
    internal enum Step { Prepared, Writing, Applied, Conflict, Restored, Kept }
    internal sealed record Field(bool Effort,string? Before,byte[]? Original,string Desired)
    {
        public Step Status {get;set;}
        internal string Label=>Effort?"推理强度":"模型";
        internal bool Done=>Status is Step.Restored or Step.Kept;
    }
    internal sealed record Point(Guid Operation,string Client,string Path,string? Before,string Desired,bool Complete)
    {
        public int Version {get;init;}
        public DateTimeOffset Created {get;init;}
        public ProjectDirectory? Directory {get;init;}
        public ProjectDirectory? Root {get;init;}
        public string? Owner {get;init;}
        public Field[] Fields {get;init;}=[];
        internal Point Relocate(ProjectWorkspace project)
        {
            if(Version!=1 || Root==null || Directory==null || !Root.SameIdentity(project.Directory))return this;
            var folder=Client=="claude"?".claude":".codex";
            // Shared configuration stays at its original path. Inspect still checks
            // the client, owner and parent identity on preview and every write.
            var local=Client==project.Client && Directory.Root==System.IO.Path.Combine(Root.Target,folder);
            var target=local?System.IO.Path.Combine(project.Directory.Target,folder):Directory.Root;
            try
            {
                var parent=ProjectDirectory.Inspect(target);
                if(!Directory.SameIdentity(parent) || parent.Root!=parent.Target)return this;
                return this with {Root=project.Directory,Directory=parent,Path=System.IO.Path.Combine(target,System.IO.Path.GetFileName(Path))};
            }
            catch(IOException){return this;}
            catch(UnauthorizedAccessException){return this;}
        }

        internal bool Resolved=>Fields.All(f=>f.Done);
        internal bool Pending=>!Complete || Fields.Any(f=>f.Status==Step.Conflict);
    }

    internal static List<Point> History(ProjectCatalog catalog,ProjectWorkspace project)
    {
        var list=catalog.LoadPrivate<List<Point>>(project,HistoryKey)??[];
        for(int i=0;i<list.Count;i++)
        {
            var old=list[i];
            if(old.Version is <0 or >1)throw new NotSupportedException();
            if(old.Version==0 && old.Fields.Length==0)
                list[i]=old with {Fields=[new(false,old.Before,old.Before==null?null:JsonSerializer.SerializeToUtf8Bytes(old.Before),old.Desired)
                    {Status=old.Complete?Step.Applied:Step.Writing}]};
        }
        return list;
    }

    void Save(ProjectWorkspace project,Point point,bool insert=false)
    {
        projects.UpdatePoints(project,list=> {
            int index=list.FindIndex(p=>p.Operation==point.Operation);
            if(insert && index<0)list.Insert(0,point);
            else if(!insert && index>=0)list[index]=point;
            else throw new InvalidDataException();
            var expired=list.Where(p=>!p.Pending).Skip(20).ToHashSet();
            list.RemoveAll(expired.Contains);
        });
    }

    ScopePlan Recheck(ScopePlan plan)=>plan.SharedClient is {} client?PreviewShared(plan.Project,client,plan.Desired):
        Read(plan.Project,plan.Desired,plan.SupportsInstance,ClientRevision(Client(plan.Project)));

    bool Apply(ScopePlan plan,CancellationToken cancel,Action? open)
    {
        var document=plan.Target;
        var fields=new List<Field>();
        if(document.Value(false)!=plan.Desired)fields.Add(new(false,document.Value(false),document.Original(false),plan.Desired));
        if(plan.Effort!=null && document.Value(true)!=plan.Effort)
            fields.Add(new(true,document.Value(true),document.Original(true),plan.Effort));
        if(fields.Count==0)
        {
            open?.Invoke();
            return true;
        }
        var point=new Point(plan.Operation,plan.Client,document.Path,document.Config.Model,plan.Desired,false) {
            Version=1,Created=DateTimeOffset.UtcNow,Directory=document.Directory,Root=plan.Project.Directory,
            Owner=document.Config.Owner,Fields=fields.ToArray()
        };
        try
        {
            progress?.Invoke(ScopePhase.Saving,0);
            Save(plan.Project,point,true);
        }
        catch(IOException)
        {
            throw new ScopeFailure("恢复点未能保存。请检查磁盘空间和访问权限，然后重新预览。");
        }
        try
        {
            WriteFields(plan,point,document,cancel);
            open?.Invoke();
            try {Save(plan.Project,point with {Complete=true});}
            // A live process may already be using the settings. Keep its pending point.
            catch(Exception) when(open!=null){return false;}
            return true;
        }
        catch(Exception)
        {
            bool restored;
            try
            {
                Save(plan.Project,point);
                restored=Restore(plan.Project,point);
            }
            catch(Exception){throw new ScopeFailure("应用中止，恢复未完成。请检查磁盘空间和访问权限，返回项目继续恢复。");}
            if(restored)throw new ScopeFailure("应用中止，已回滚并回读。请检查配置后重新预览。");
            throw new ScopeFailure("已保留外部值，存在手动冲突。请返回项目继续恢复。");
        }
    }

    void WriteFields(ScopePlan plan,Point point,ModelDocument document,CancellationToken cancel)
    {
        ScopePlan Current()
        {
            var actual=Recheck(plan);
            if(actual.Guard!=plan.Guard || plan.Expires<DateTimeOffset.UtcNow)throw new InvalidDataException();
            return actual;
        }
        progress?.Invoke(ScopePhase.Prepared,0);
        int ordinal=0;
        foreach(var field in point.Fields)
        {
            progress?.Invoke(ScopePhase.Writing,++ordinal);
            var next=document.Set(field.Effort,JsonSerializer.SerializeToUtf8Bytes(field.Desired));
            field.Status=Step.Writing;
            Save(plan.Project,point);
            // Until the atomic replacement succeeds an ordinary failure cannot
            // claim an external edit, even one equal to our proposed value.
            field.Status=Step.Prepared;
            document=Replace(document,next,Current,cancel,()=> {
                field.Status=Step.Writing;
                progress?.Invoke(ScopePhase.Replaced,ordinal);
            });
            if(document.Value(field.Effort)!=field.Desired)throw new IOException();
            progress?.Invoke(ScopePhase.Verified,ordinal);
            field.Status=Step.Applied;
            Save(plan.Project,point);
        }
        if(!Current().Target.Bytes.SequenceEqual(document.Bytes))throw new InvalidDataException();
        cancel.ThrowIfCancellationRequested();
    }

    static ModelDocument Replace(ModelDocument target,byte[] next,Func<ScopePlan> current,CancellationToken cancel,Action? replaced=null)
    {
        var temp=target.Path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                output.Write(next);
                output.Flush(true);
            }
            using var input=File.Open(target.Path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if(!current().Target.Bytes.SequenceEqual(target.Bytes))throw new InvalidDataException();
            cancel.ThrowIfCancellationRequested();
            File.Replace(temp,target.Path,null);
            replaced?.Invoke();
            var saved=current().Target;
            if(!saved.Bytes.SequenceEqual(next))throw new IOException();
            return saved;
        }
        finally {File.Delete(temp);}
    }

    internal (Point Point,ScopePlan Plan) PreviewRestore(ProjectWorkspace project,Point selected)
    {
        lock(Locks.GetOrAdd(selected.Path,_=>new()))
        {
            var point=History(projects,project).Single(p=>p.Operation==selected.Operation);
            var plan=Inspect(project,point);
            // Cancelling the preview must not discard a known conflict or commit a restoration.
            bool changed=false;
            foreach(var field in point.Fields)
            {
                if(field.Status==Step.Conflict || State(field,plan.Target)!=Step.Conflict)continue;
                field.Status=Step.Conflict;
                changed=true;
            }
            if(changed)
            {
                try {Save(project,point);}
                catch(Exception){throw new ScopeFailure("冲突记录未能保存。请检查磁盘空间和访问权限后重新预览。");}
            }
            return (point,plan);
        }
    }

    ScopePlan Inspect(ProjectWorkspace project,Point point)
    {
        var actual=point.Client is "gemini" or "opencode"?PreviewShared(project,point.Client,point.Desired):
            Read(project,point.Desired,false,ClientRevision(Client(project)));
        if(actual.Running.Any(active=>active!=project))
            throw new ScopeFailure("请等待其他项目关闭受影响的会话，再重新预览恢复。");
        if(actual.Peer || point.Client!=actual.Client || actual.Target.Path!=point.Path ||
           point.Version==1 && (actual.Target.Directory!=point.Directory || point.Root!=project.Directory || point.Owner!=actual.Target.Config.Owner))
            throw new InvalidDataException();
        return actual;
    }

    internal static Step State(Field field,ModelDocument document)
    {
        var value=document.Value(field.Effort);
        if(field.Done)return field.Status;
        if(field.Status==Step.Prepared || value==field.Before)return Step.Restored;
        return value==field.Desired?Step.Applied:Step.Conflict;
    }

    internal bool Restore(ProjectWorkspace project,Point selected,ScopePlan? preview=null,bool keep=false)
    {
        lock(Locks.GetOrAdd(selected.Path,_=>new()))
        {
            var point=History(projects,project).Single(p=>p.Operation==selected.Operation);
            if(point.Resolved)
            {
                if(!point.Complete)Save(project,point with {Complete=true});
                return true;
            }
            if(keep)
            {
                if(preview!=null && Inspect(project,point).Revision!=preview.Revision)throw new InvalidDataException();
                foreach(var field in point.Fields.Where(f=>!f.Done))field.Status=Step.Kept;
                Save(project,point with {Complete=true});
                return true;
            }
            if(preview!=null && (preview.Expires<DateTimeOffset.UtcNow || Inspect(project,point).Revision!=preview.Revision))
                throw new InvalidDataException();
            point=point with {Complete=false};
            Save(project,point);
            foreach(var field in point.Fields.Reverse().Where(f=>!f.Done))
            {
                ScopePlan Current()
                {
                    var current=Inspect(project,point);
                    if(preview!=null && current.Guard!=preview.Guard)throw new InvalidDataException();
                    return current;
                }
                var document=Current().Target;
                field.Status=State(field,document);
                if(field.Status==Step.Applied)
                {
                    if(preview!=null && State(field,preview.Target)!=Step.Applied)throw new InvalidDataException();
                    var saved=Replace(document,document.Set(field.Effort,field.Original),Current,default);
                    if(saved.Value(field.Effort)!=field.Before)throw new IOException();
                    field.Status=Step.Restored;
                }
                Save(project,point with {Complete=point.Resolved});
            }
            return point.Resolved;
        }
    }
}

internal sealed partial class ProjectCatalog
{
    internal void UpdatePoints(ProjectWorkspace project,Action<List<ProjectScope.Point>> update)
    {
        lock(Gate)
        {
            var history=ProjectScope.History(this,project);
            update(history);
            SavePrivate(project,ProjectScope.HistoryKey,history);
        }
    }
}
