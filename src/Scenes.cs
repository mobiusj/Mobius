namespace Mobius;

public partial class Shell
{
    string sceneQuery="";
    ShareTemplate? importedScene;
    ProjectResource[] templateRows=[];
    string Vault=>Path.Combine(IsolatedDirectory??Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mobius","Private");
    string SceneFile=>Path.Combine(Vault,"scenes.dat");
    List<Scene> SavedScenes()=>File.Exists(SceneFile)?Desk.Load<List<Scene>>(SceneFile):new();
    IEnumerable<(string Name,string Target)> SceneSearch()
    {
        try{return SavedScenes().Select(s=>(s.Name,"场景")).ToArray();}
        catch(Exception){return [];}
    }
    async Task LocalAction(Func<Task> work)
    {
        if(writing || transferWriting)return;
        writing=true;
        layout.IsEnabled=false;
        try {await work();}
        catch(Exception){Notify("操作未完成，请检查本地配置、文件格式与读取权限。");}
        finally {layout.IsEnabled=true;writing=false;}
    }
    bool Review(string title,string details,string confirm)
    {
        if (HideProjects) return false;
        var win=new Window{Owner=this,Title=title,Width=Math.Min(665,ActualWidth-30),Height=Math.Min(510,ActualHeight-30),
            Background=ColorOf("Paper"),WindowStartupLocation=WindowStartupLocation.CenterOwner};
        System.Windows.Automation.AutomationProperties.SetIsDialog(win, true);
        var panel = new DockPanel { Margin = new Thickness(20,8,20,20) };
        var cancel = Btn("取消", () => win.DialogResult = false, "link");
        cancel.IsCancel = true;
        var hide = Btn("隐私模式", () => HideProjects = true, "soft");
        hide.HorizontalAlignment = HorizontalAlignment.Left;
        cancel.Margin = new Thickness(0, 0, 6, 0);
        var buttons = Pair(hide, Row(cancel, Btn(confirm, () => win.DialogResult = true, "primary")));
        win.Loaded += (_, _) => cancel.Focus();
        DockPanel.SetDock(buttons,Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(new TextBox{Text=details,IsReadOnly=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,Padding=new Thickness(10),Margin=Gap()});
        DialogSurface(win,panel);
        return win.ShowDialog()==true && !HideProjects;
    }
    async Task SaveScene(Scene scene,bool discard=false)
    {
        var path=SceneFile;
        await Task.Run(()=> {
            var list=File.Exists(path)?Desk.Load<List<Scene>>(path):new();
            if(scene.Change is {} change)list.RemoveAll(s=>s.Change?.Id==change.Id);
            if(scene.Change is {Pending:false} completed)
            {
                // Consume prior rights to undo any affected binding, including remove then re-add.
                var before=scene.State.Items.ToDictionary(x=>(x.Kind,x.Name));
                var affected=completed.Planned.ToDictionary(x=>(x.Kind,x.Name),x=> {
                    var changed=x.Agents.ToHashSet();
                    changed.SymmetricExceptWith(before[(x.Kind,x.Name)].Agents);
                    return changed;
                });
                for(int i=0;i<list.Count;i++)
                {
                    if(list[i].Added is not {Length:>0} additions)continue;
                    var remaining=additions.Select(item=>affected.TryGetValue((item.Kind,item.Name),out var agents)
                        ?item with {Agents=item.Agents.Except(agents).ToArray()}:item).Where(x=>x.Agents.Length>0).ToArray();
                    list[i]=list[i] with {Added=remaining};
                }
            }
            if(!discard)list.Insert(0,scene);
            var old=list.Where(x=>x.Name=="自动恢复点" && x.Change?.Pending!=true).Skip(20).ToHashSet();
            list.RemoveAll(old.Contains);
            Desk.Save(path,list);
            if(JsonSerializer.Serialize(Desk.Load<List<Scene>>(path))!=JsonSerializer.Serialize(list))throw new IOException();
        });
    }
    static Dictionary<string,string> SharedSources(IEnumerable<Assignment> changed)
    {
        var keys=changed.Select(i=>i.Kind+":"+i.Name).ToHashSet();
        var sources=new Dictionary<string,string>();
        foreach(var row in ProjectResource.Read().Where(row=>keys.Contains(row.Key)))
        {
            var fields=row.Definition.EnumerateObject().Where(p=>p.Name!="agents")
                .OrderBy(p=>p.Name,StringComparer.Ordinal).ToDictionary(p=>p.Name,p=>p.Value);
            var skill=row.Skill==null?null:ProjectResource.Hash(row.Skill);
            sources.Add(row.Key,ProjectResource.Hash(JsonSerializer.SerializeToUtf8Bytes(new {fields,skill,row.ProgramHash,row.Problem})));
        }
        if(keys.Count!=sources.Count)throw new InvalidDataException();
        return sources;
    }

    async Task<string> CommitShared(DeskState current,Assignment[] items,SharedChange change)
    {
        var point=new Scene("自动恢复点","",DateTimeOffset.Now,current,[],change);
        await SaveScene(point);
        bool SameSources()
        {
            var sources=SharedSources(change.Planned);
            return change.Sources.All(entry=>sources.GetValueOrDefault(entry.Key)==entry.Value);
        }
        var next=current with {Items=items,Fields=new()};
        var result=await Task.Run(()=>SameSources()?Desk.Ask<string>(new {Action="apply",State=next}):"conflict");
        if(result is "conflict" or "failed" or "owner")await SaveScene(point,discard:true);
        if(result!="ok")return result;

        // Native success certifies the entire write and readback. A partial result cannot establish ownership.
        if(!await Task.Run(SameSources))return "partial";
        var added=items.Zip(current.Items,(item,before)=>item with {Agents=item.Agents.Except(before.Agents).ToArray()})
            .Where(item=>item.Agents.Length>0).ToArray();
        await SaveScene(point with {Added=added,Change=change with {Pending=false}});
        return result;
    }

    async Task ApplyScene(DeskState current,Assignment[] resources,bool merge,string title)
    {
        var changes=new List<string>();
        var missing=new List<string>();
        var items=current.Items.ToArray();
        var indexById=items.Select((item,index)=>(item.Kind,item.Name,index)).ToDictionary(x=>(x.Kind,x.Name),x=>x.index);
        foreach(var selected in resources)
        {
            if(!indexById.TryGetValue((selected.Kind,selected.Name),out var index)){missing.Add(selected.Name);continue;}
            var item=items[index];
            var wanted=selected.Agents.Intersect(current.Clients).ToArray();
            if(merge && wanted.Length!=selected.Agents.Length)missing.Add(selected.Name+" · 客户端未检测到");
            var keep=merge?item.Agents:item.Agents.Except(current.Clients);
            var next=keep.Union(wanted).ToArray();
            if(item.Agents.ToHashSet().SetEquals(next))continue;
            changes.Add(item.Name+"   "+string.Join(", ",item.Agents.DefaultIfEmpty("未分配"))+"  →  "+string.Join(", ",next.DefaultIfEmpty("未分配")));
            items[index]=item with {Agents=next};
        }
        if(missing.Count>0)changes.Add("跳过缺失的资源或客户端\n"+string.Join("、",missing));
        var planned=items.Where((item,i)=>item!=current.Items[i]).ToArray();
        var change=new SharedChange(Guid.NewGuid(),planned,await Task.Run(()=>SharedSources(planned)));
        if(!Review(title,changes.Count==0?"配置已经一致。":string.Join("\n\n",changes)+"\n\n应用前自动创建加密恢复点。仅分配可信的本地工具。","确认应用"))return;
        if(items.SequenceEqual(current.Items))return;
        var result=await CommitShared(current,items,change);
        if(result=="ok")
        {
            try{data.Items=await Task.Run(Gateway.Library);}catch(Exception){data.Items=null;}
        }
        if(page is "资源库" or "场景")Render();
        Notify(result switch {
            "ok"=>"已应用 · 重新打开客户端会话后使用新配置",
            "owner"=>"其他网关正在管理该客户端，请先在 Agent 页面确认接管。",
            "conflict"=>"本机配置已发生变化，请刷新并重新预览。",
            "partial"=>"部分写入未能还原，请在场景工作台检查自动恢复点。",
            _=>"应用失败，已尝试还原。请检查客户端是否已有同名资源，以及该目录的写入权限。"});
    }
    void ScenesPage()
    {
        if(HideProjects)
        {
            Add(Block("场景与恢复点",Txt("项目目录和场景已隐藏。请在快捷面板退出隐私模式后重新核对。")));
            return;
        }
        if(sharingTemplate is {} preview){TemplatePreview(preview);return;}
        var name=new TextBox{Tag="场景名称，例如科研分析",MaxLength=45,MinHeight=34};
        string project="";
        var bind=Btn("绑定目录",()=>{},"soft");
        bind.Click+=(_,_)=> {
            var picker=new Microsoft.Win32.OpenFolderDialog();
            if(picker.ShowDialog(this)==true){project=picker.FolderName;bind.Content=Path.GetFileName(project);}
        };
        var save=Btn("保存当前环境",()=>_=LocalAction(async ()=> {
            if(string.IsNullOrWhiteSpace(name.Text)){Notify("请填写场景名称");return;}
            var state=await Task.Run(Desk.Read);
            await SaveScene(new(name.Text.Trim(),project,DateTimeOffset.Now,state));
            if(page=="场景")Render();
        }),"primary");
        Add(Block("场景与恢复点",Txt("保存已检测客户端的模型、推理强度和资源分配。可绑定项目目录，以后按项目恢复。",13,"Muted"),Pair(name,Row(bind,save))));
        var search=new TextBox{Text=sceneQuery,Tag="搜索场景或项目",MinHeight=32};
        var scenes=Stack();
        var open=Btn("按项目查找",()=> {
            var picker=new Microsoft.Win32.OpenFolderDialog();
            if(picker.ShowDialog(this)==true)search.Text=picker.FolderName;
        },"soft");
        Add(Pair(search,Row(open,Btn("导入模板",()=>_=LocalAction(ImportTemplate),"primary"))));
        if(!HideProjects)
        {
            try
            {
                if(CurrentProject is {} selected)
                    Add(Line(selected.ClientName+" · 项目必需资源",DirectoryLabel(selected.Directory),
                        Btn("分享当前项目",()=>_=LocalAction(()=>ExportProject(selected)),"link")));
            }
            catch(Exception){Add(Txt("请先在项目页检查项目索引。"));}
        }
        if(importedScene is {} template)TemplateSummary(template);
        Add(scenes);
        List<Scene> saved;
        try {saved=SavedScenes();}catch(Exception){Notify("当前 Windows 账户无法读取场景文件。");return;}
        void Draw()
        {
            scenes.Children.Clear();
            sceneQuery=search.Text;
            foreach(var item in saved.Where(s=>(s.Name+" "+s.Project).Contains(sceneQuery,StringComparison.OrdinalIgnoreCase)))
            {
                var export=Btn("分享模板",()=>_=LocalAction(()=>ExportTemplate(item)),"link");
                var remove=Btn("删除",()=>_=LocalAction(()=> {
                    if(Review("删除场景",item.Name,"删除")){saved.Remove(item);Desk.Save(SceneFile,saved);Draw();}
                    return Task.CompletedTask;
                }),"link");
                var text=$"{item.Created:yyyy-MM-dd HH:mm}   ·   {item.State.Clients.Length} 个客户端   ·   {item.State.Items.Count(i=>i.Agents.Length>0)} 项已分配";
                scenes.Children.Add(Frame(Stack(Line(item.Name,text+"  "+Path.GetFileName(item.Project),Row(export,remove)),SceneActions(item))));
            }
            if(scenes.Children.Count==0)scenes.Children.Add(Txt("可在 Agent 和资源分配页配置环境后保存，或导入 .mobius 文件。",13,"Muted"));
        }
        search.TextChanged+=(_,_)=>{sceneQuery=search.Text;Draw();};
        Draw();
    }
    WrapPanel SceneActions(Scene scene)
    {
        var actions=new WrapPanel();
        if(scene.Change?.Pending==true || scene.Change==null && scene.Added is {Length:>0})
            actions.Children.Add(Txt("写入归属待核对，请在资源分配页检查现值。"));
        else if(scene.Name=="自动恢复点" && scene.State.Items.Length>0 && scene.Added is not {Length:0})
            actions.Children.Add(Btn(scene.Added==null?"核对旧分配":"撤销新增分配",()=>_=LocalAction(()=>ReviewAdditions(scene,actions)),"link"));
        if(scene.State.Fields.Keys.Any(k=>k is "codex.model" or "claude.model" or "codex.effort"))
            actions.Children.Add(Btn("按项目预览",()=>PreviewBoundScene(scene),"primary"));
        foreach(var client in new[]{"gemini","opencode"})
            if(scene.State.Fields.ContainsKey(client+".model"))actions.Children.Add(Btn("预览 "+ProjectScope.Name(client),()=>PreviewBoundScene(scene,client),"link"));
        if(scene.State.Items.Any(x=>x.Agents.Length>0))actions.Children.Add(Btn("核对资源",()=>_=LocalAction(async ()=> {
            await ApplyScene(await Task.Run(Desk.Read),scene.State.Items,true,"核对共享资源 · 仅追加已确认的分配");
        }),"link"));
        return actions;
    }

    async Task ReviewAdditions(Scene scene,WrapPanel actions)
    {
        var current=await Task.Run(Desk.Read);
        var sources=await Task.Run(()=>SharedSources(current.Items));
        var rows=Stack();
        void Close()=>actions.Children.Remove(rows);
        rows.Children.Add(Row(Txt(scene.Added==null?"旧记录缺少写入清单，请逐项确认归属。":"逐项移除本次新增的共享分配。"),Btn("取消",Close,"link")));
        foreach(var item in current.Items)
        {
            var before=scene.State.Items.SingleOrDefault(x=>x.Kind==item.Kind && x.Name==item.Name);
            if(before==null)continue;
            var key=item.Kind+":"+item.Name;
            if(scene.Change is {} journal && journal.Sources.TryGetValue(key,out var expected) && expected!=sources[key])
            {
                rows.Children.Add(Txt($"{item.Name} · 来源已变化，请在资源分配页核对。"));
                continue;
            }
            var candidates=scene.Added==null?scene.State.Clients:
                scene.Added.SingleOrDefault(x=>x.Kind==item.Kind && x.Name==item.Name)?.Agents??[];
            foreach(var id in item.Agents.Except(before.Agents).Intersect(candidates).Intersect(current.Clients))
            {
                var items=current.Items.Select(x=>x==item?x with {Agents=x.Agents.Except([id]).ToArray()}:x).ToArray();
                rows.Children.Add(Row(Txt($"{item.Kind} · {item.Name} · {ProjectScope.Name(id)} → 移除"),Btn("确认移除",()=>_=LocalAction(async ()=> {
                    if(!actions.Children.Contains(rows))return;
                    Close();
                    if((await Task.Run(Desk.Read)).Revision!=current.Revision){Notify("配置已变化，请重新核对。");return;}
                    var planned=items.Single(x=>x.Kind==item.Kind && x.Name==item.Name);
                    var result=await CommitShared(current,items,new(Guid.NewGuid(),[planned],new(){{key,sources[key]}}));
                    if(page=="场景")Render();
                    Notify(result=="ok"?"已回读共享分配，请重新打开客户端会话。":"移除未完成，请核对管理权、冲突及文件权限后重试。");
                }),"soft")));
            }
        }
        if(rows.Children.Count==1)rows.Children.Add(Txt("没有可移除的新增分配。"));
        foreach(var old in actions.Children.OfType<StackPanel>().ToArray())actions.Children.Remove(old);
        actions.Children.Add(rows);
    }

    byte[]? sharingTemplate;
    async Task ExportTemplate(Scene scene)
    {
        var share=await Task.Run(()=>Desk.Share(scene.State,ProjectResource.Read()));
        PreviewExport(share);
    }
    async Task ExportProject(ProjectWorkspace project)
    {
        var share=await Task.Run(()=> {
            var state=Projects.Resources(project);
            var rows=ReadTemplateResources(project).ToDictionary(row=>row.Key);
            var resources=new List<Assignment>();
            foreach(var (key,binding) in state.Items.Where(p=>p.Value.Need==TaskTool.Required))
            {
                if(!rows.TryGetValue(key,out var row) || binding.Revision!=row.Revision || row.Problem.Length>0 ||
                    !row.Context && !row.Matches(project,binding))return null;
                resources.Add(new(row.Kind,row.Name,[project.Client]));
            }
            var template=Desk.Share(new(new(),resources.ToArray(),[project.Client],""),rows.Values.ToArray());
            return template.Resources.Length==resources.Count?template:null;
        });
        if(share==null || CurrentProject!=project){Notify("请先在项目资源核对来源、名称与分配。");return;}
        if(share.Resources.Length==0){Notify("此项目还没有分配必需资源。");return;}
        PreviewExport(share);
    }
    void PreviewExport(ShareTemplate share)
    {
        if(share.Resources.Length==0 && share.Preferences.Count==0){Notify("此场景没有可分享的模型或资源，请先为客户端分配资源。");return;}
        var content=JsonSerializer.SerializeToUtf8Bytes(share,new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.BasicLatin,System.Text.Unicode.UnicodeRanges.CjkUnifiedIdeographs)});
        try {Desk.Parse(content);}
        catch(InvalidDataException e){Notify("无法分享 · "+e.Message);return;}
        sharingTemplate=content;
        if(page=="场景")Render();
    }
    void TemplatePreview(byte[] content)
    {
        var card=Card("分享前核对全部内容",Btn("取消分享",()=>{sharingTemplate=null;Render();},"link"));
        card.Children.Add(Txt("仅分享公开偏好和资源要求。请检查名称与当前资源库版本，unknown 表示来源未核实或版本未锁定。线路由接收方选择。",13,"Muted"));
        card.Children.Add(new TextBox {IsReadOnly=true,Text=System.Text.Encoding.UTF8.GetString(content),VerticalContentAlignment=VerticalAlignment.Top,
            TextWrapping=TextWrapping.Wrap,Height=260,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=Gap()});
        card.Children.Add(Btn("保存模板",()=>_=LocalAction(async ()=> {
            if(sharingTemplate!=content || !card.IsVisible)return;
            var picker=new Microsoft.Win32.SaveFileDialog{Filter="Mobius 模板|*.mobius",FileName="workspace.mobius"};
            string? path=PreviewData && IsolatedDirectory!=null?Path.Combine(IsolatedDirectory,picker.FileName):picker.ShowDialog(this)==true?picker.FileName:null;
            if(path==null)return;
            if(File.Exists(path)){Notify("文件已存在，请另选新文件。");return;}
            await Task.Run(()=>SaveExport(path,content));
            sharingTemplate=null;
            if(page=="场景"){Render();Notify("已保存模板 · 已核对文件内容");}
        }),"primary"));
    }
    static void SaveExport(string path,byte[] content)
    {
        var pending=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var output=new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                output.Write(content);
                output.Flush(true);
            }
            if(!File.ReadAllBytes(pending).SequenceEqual(content))throw new IOException();
            File.Move(pending,path);
        }
        finally {File.Delete(pending);}
    }
    internal Func<string?>? PickTemplate {get;set;}
    async Task ImportTemplate()
    {
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Mobius 模板|*.mobius"};
        string? path=PickTemplate!=null?PickTemplate():picker.ShowDialog(this)==true?picker.FileName:null;
        if(path==null)return;
        ClearTemplate();
        Notify("");
        try
        {
            var item=await Task.Run(()=> {
                using var input=File.OpenRead(path);
                if(input.Length>Desk.TemplateLimit)throw new InvalidDataException("模板超过 256 KiB");
                var bytes=new byte[input.Length];
                input.ReadExactly(bytes);
                return Desk.Parse(bytes);
            });
            templateRows=item.Resources.Length==0?[]:await Task.Run(()=>ReadTemplateResources(CurrentProject));
            importedScene=item;
        }
        catch(InvalidDataException e){Notify("未导入 · "+e.Message);}
        finally {if(page=="场景")Render();}
    }
}
