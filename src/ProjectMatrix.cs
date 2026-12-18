namespace Mobius;

public partial class Shell
{
    ProjectWorkspace? matrixProject;
    static string Requirement(TaskTool value)=>value switch {TaskTool.Required=>"必需",TaskTool.Optional=>"可选",_=>"停用"};

    async void ProjectMatrix(ProjectWorkspace project)
    {
        var panel=Card("项目资源",Btn("返回项目",()=>{matrixProject=null;RefreshProjects();},"link"));
        panel.Children.Add(Txt(project.ClientName+" · "+(HideProjects?"私密项目":DirectoryLabel(project.Directory)),12,"Muted"));
        var content=Stack(Txt("正在核对本机资源…"));
        panel.Children.Add(content);
        ProjectResource[] rows;
        ResourceState state;
        string? account;
        TaskTool context;
        try
        {
            if(HideProjects)
            {
                int assigned=await Task.Run(()=>Projects.Resources(project).Items.Count);
                if(!HideProjects || matrixProject!=project || !panel.IsVisible)return;
                var hint=Txt("资源名称和来源已隐藏。",12,"Muted");
                content.Children.Clear();
                content.Children.Add(Line($"已分配 {assigned} 项","隐私模式下仅显示数量。",
                    Btn("预览分配",()=>hint.Text="退出隐私模式后，请重新选择并预览分配。","primary")));
                content.Children.Add(hint);
                return;
            }
            ProjectResource.CheckRoot(project);
            (rows,state,account)=await Task.Run(()=>(ProjectResource.Read(),Projects.Resources(project),ProjectAccounts.Read(Projects,project).Expected));
            context=Projects.TaskRequirement(project);
        }
        catch(ScopeFailure problem)
        {
            content.Children.Clear();
            content.Children.Add(Txt(HideProjects?"资源统计不可用。":problem.Message));
            return;
        }
        catch(Exception)
        {
            content.Children.Clear();
            content.Children.Add(Line("读取失败","请检查资源库格式与读取权限。",Btn("重试",RefreshProjects,"link")));
            return;
        }
        if(HideProjects || matrixProject!=project || !panel.IsVisible)return;
        const int pageSize=20;
        int offset=0;
        var pending=new Dictionary<string,TaskTool>();
        var trusted=new Dictionary<string,string>();
        foreach(var key in state.Items.Keys.Except(rows.Select(x=>x.Key)))
        {
            var parts=key.Split(':',2);
            rows=[..rows,new(parts[0],parts[1],"",false,"资源已缺失",default)];
        }
        bool Known(ProjectResource item)=>item.Trusted(state,trusted);
        var input=new TextBox{Tag="搜索项目资源",MinHeight=32,ToolTip="按名称筛选"};
        var type=Picker(["全部类型","MCP","技能","子代理"]);
        var table=Stack();
        var count=Txt("",12,"Muted");
        var controls=new WrapPanel();
        var pages=Row();
        var conflicts=Stack();
        var editor=Stack(conflicts,Pair(input,type),Txt("批量操作覆盖全部匹配页。跳过来源未知、冲突和不兼容项。",12,"Muted"),controls,Pair(count,pages),table);
        var visible=Array.Empty<ProjectResource>();
        var matched=Array.Empty<ProjectResource>();
        void Count()=>count.Text=$"匹配 {matched.Length} 项 · 已分配 {state.Items.Count} 项 · 待变更 {pending.Count} 项 · 第 {offset/pageSize+1} 页";
        void Set(string key,TaskTool need)
        {
            if(state.Need(key)==need)pending.Remove(key);
            else pending[key]=need;
            Count();
        }
        var restore=Btn("撤销上次分配",()=>{},"link");
        restore.Click+=(_,_)=> {
            if(state.History.FirstOrDefault() is {} point)
                Preview(point.Changes.ToDictionary(x=>x.Key,x=>point.Restore(x,context)?.Need??TaskTool.None),true);
        };
        void Draw()
        {
            restore.IsEnabled=state.History.Count>0;
            conflicts.Children.Clear();
            if(state.History.FirstOrDefault() is {Pending:true} point)
            {
                conflicts.Children.Add(Txt("上次写入或恢复未完成。请撤销上次分配，或保留当前文件并解除该项的管理。",13,"Blue"));
                foreach(var change in point.Changes)
                {
                    var key=change.Key;
                    conflicts.Children.Add(Line(key,"解除管理后该项不能再通过旧恢复点恢复。",Btn("保留外部文件",()=> {
                        content.Children.Clear();
                        content.Children.Add(Txt("保留当前内容并解除项目对该资源的管理及恢复记录？ · "+key));
                        content.Children.Add(Row(Btn("取消",Draw,"link"),Btn("确认保留",()=>_=LocalAction(async ()=> {
                            if(HideProjects || !content.IsVisible || matrixProject!=project || content.Children.Contains(editor))return;
                            await Task.Run(()=>Projects.KeepExternal(project,state,key));
                            RefreshProjects();
                        }),"primary")));
                    },"soft")));
                }
            }
            if(!content.Children.Contains(editor))
            {
                content.Children.Clear();
                content.Children.Add(editor);
            }
            table.Children.Clear();
            matched=rows.Where(r=>(type.SelectedIndex==0 || r.Kind==type.SelectedItem as string) &&
                r.Name.Contains(input.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
            visible=matched.Skip(offset).Take(pageSize).ToArray();
            foreach(var item in visible)
            {
                var choice=Picker(["停用","可选","必需"],Requirement(pending.GetValueOrDefault(item.Key,state.Need(item.Key))));
                var known=Known(item);
                choice.IsEnabled=item.Problem.Length==0 && known;
                choice.SelectionChanged+=(_,_)=> {
                    Set(item.Key,(TaskTool)choice.SelectedIndex);
                };
                var source=known && item.Revision.Length>=10?"本机资源库 · "+item.Revision[..10]:"未知来源 · 已停用";
                if(!known && item.Changed(state))source="来源已变化 · 需重新核对";
                if(item.Problem.Length>0)source+=" · "+item.Problem;
                var inspect=Btn("核对来源",()=> {
                    content.Children.Clear();
                    content.Children.Add(Txt(item.Key+" · 本机资源库 · SHA-256 "+item.Revision));
                    content.Children.Add(Row(Btn("取消",Draw,"link"),Btn("信任此版本",()=>{trusted[item.Key]=item.Revision;Draw();},"soft")));
                    content.Children.Add(Txt(HideProjects?"请先显示项目以核对内容。":item.Review));
                },"link");
                inspect.IsEnabled=!HideProjects && item.Problem.Length==0;
                var action=state.Items.ContainsKey(item.Key) && !choice.IsEnabled?
                    Btn("停用此项",()=>Set(item.Key,TaskTool.None),"soft"):inspect;
                table.Children.Add(Line(item.Kind+" · "+item.Name,source,Row(action,choice)));
            }
            if(visible.Length==0)table.Children.Add(Txt(rows.Length==0?"请在资源库添加资源。":"没有匹配项，请调整筛选。"));
            pages.Children.Clear();
            if(offset>0)pages.Children.Add(Btn("上一页",()=>{offset-=pageSize;Draw();},"link"));
            if(offset+pageSize<matched.Length)pages.Children.Add(Btn("下一页",()=>{offset+=pageSize;Draw();},"link"));
            Count();
        }
        void Batch(TaskTool requirement)
        {
            foreach(var item in matched.Where(r=>r.Problem.Length==0 && Known(r)))Set(item.Key,requirement);
            Draw();
        }
        void Preview(Dictionary<string,TaskTool> changes,bool undo=false)
        {
            if(changes.Count==0){count.Text="请先选择要调整的资源。";return;}
            content.Children.Clear();
            int hidden=changes.Count-visible.Count(r=>changes.ContainsKey(r.Key));
            var expires=DateTimeOffset.UtcNow.AddMinutes(2);
            content.Children.Add(Txt($"共 {changes.Count} 项 · 当前页外 {hidden} 项 · 仅本项目，新会话生效",14,"Blue",true));
            if(changes.Keys.Any(k=>k.StartsWith("子代理:")))content.Children.Add(Txt("子代理正文 · ."+project.Client+"/agents"));
            if(changes.Keys.Any(k=>k.StartsWith("技能:")))content.Children.Add(Txt("仅技能正文 SKILL.md · "+(project.Client=="claude"?".claude":".agents")+"/skills，附件需单独核对。"));
            if(changes.Keys.Any(k=>k.StartsWith("MCP:")))content.Children.Add(Txt("MCP 仅保存本项目的引用。启动前另行授权，Context7 同步任务要求。"));
            if(undo && changes.Keys.Any(ProjectResource.IsContext))
            {
                var restored=state.History[0].RestoredContext(context);
                var action=restored==context?"保留任务要求":"恢复任务要求";
                content.Children.Add(Txt($"Context7 · {action} · {ProjectEnvironment.RequirementName(restored)}"));
            }
            content.Children.Add(Txt("项目文件可能被版本控制收录。逐项提交，成功项可撤销。预览两分钟内有效。",12,"Muted"));
            if(changes.Values.Contains(TaskTool.Optional))content.Children.Add(Txt("确认后跳过无法应用的可选项，保留原值并可单项重试。"));
            var confirm=Btn("确认分配",()=>{},"primary");
            var bar=Row(Btn("取消",Draw,"link"),confirm);
            content.Children.Add(bar);
            foreach(var (key,need) in changes)content.Children.Add(Txt($"{key} · {Requirement(state.Need(key))} → {Requirement(need)}"));
            confirm.Click+=(_,_)=>_=LocalAction(async ()=> {
                if(HideProjects || !content.IsVisible || !content.Children.Contains(bar) || matrixProject!=project)return;
                content.Children.Clear();
                content.Children.Add(Txt("正在逐项写入和回读…"));
                try
                {
                    var results=await Task.Run(()=>Projects.Assign(project,state,rows,trusted,changes,undo,expires,account,context));
                    state=await Task.Run(()=>Projects.Resources(project));
                    if(HideProjects || matrixProject!=project || !content.IsVisible)return;
                    context=Projects.TaskRequirement(project);
                    pending.Clear();
                    Draw();
                    int ok=results.Count(r=>r.Error.Length==0);
                    int skipped=results.Count(r=>r.Error.Length>0 && r.Need==TaskTool.Optional && !undo);
                    var report=Stack(Txt($"已回读 {ok} 项 · 失败 {results.Length-ok-skipped} 项 · 可选跳过 {skipped} 项 · 已分配 {state.Items.Count} 项",13,"Blue",true));
                    foreach(var result in results.OrderBy(r=>r.Error.Length==0))
                    {
                        if(result.Error.Length==0)report.Children.Add(Txt(result.Key+" · "+Requirement(result.Need)+" · 已回读"));
                        else report.Children.Add(Line(result.Key,result.Error,Btn("重试此项",()=>Preview(new(){[result.Key]=result.Need},undo),"soft")));
                    }
                    content.Children.Insert(0,report);
                }
                catch(Exception)
                {
                    content.Children.Clear();
                    content.Children.Add(Line("分配中止","来源、目录或账号已变化，或读写失败。请重新核对分配和恢复点。",Btn("重新读取",RefreshProjects,"link")));
                }
            });
        }
        controls.Children.Add(Btn("全部设为必需",()=>Batch(TaskTool.Required),"soft"));
        controls.Children.Add(Btn("全部设为可选",()=>Batch(TaskTool.Optional),"link"));
        controls.Children.Add(Btn("预览分配",()=>Preview(new(pending)),"primary"));
        controls.Children.Add(restore);
        input.TextChanged+=(_,_)=>{offset=0;Draw();input.Focus();};
        type.SelectionChanged+=(_,_)=>{offset=0;Draw();};
        Draw();
    }
}
