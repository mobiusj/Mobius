namespace Mobius;

public partial class Shell
{
    internal Action<ScopePhase,int>? ScopeEvent {get;set;}
    internal bool HideProjects
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (value)
            {
                InvalidateProjectReviews();
                CloseScope();
                sceneQuery = resourceQuery = presetFilter = localFilter = nodeQuery = "";
                if (workspace.Visibility == Visibility.Visible || browser != null) HideWorkspace();
                presetOffset = 0;
                Notify("");
                foreach (Window dialog in OwnedWindows.OfType<Window>().Where(w => w.IsVisible).ToArray())
                    dialog.Close();
            }
            UpdatePrivacyButton();
            if (IsLoaded) Render();
            refreshPanelPrivacy?.Invoke();
        }
    }
    internal ProjectCatalog Projects=>new(Vault);
    internal ProjectWorkspace? CurrentProject=>Projects.Recent.FirstOrDefault();
    readonly Dictionary<ProjectWorkspace,ProjectClient.Capabilities> capabilities=[];
    ProjectWorkspace? showingCapabilities;
    bool editingProject,choosingProject,openingProject;
    ProjectWorkspace? relocating,missingDirectory;
    ProjectDirectory? proposedDirectory;
    static string DirectoryLabel(ProjectDirectory directory)=>directory.Root==directory.Target?directory.Root:directory.Root+" → "+directory.Target;
    string projectPath="",projectMessage="",launchLabel="继续项目";
    string projectClient="codex";
    TextBox? projectPathBox;
    ProjectWorkspace? confirmFreshSession;
    ProjectClient.Instance? confirmStop;
    CancellationTokenSource? checkingSession,launchCheck;
    ProjectWorkspace? assigningSession;
    string sessionText="";

    void InvalidateProjectReviews()
    {
        editingRating=null;
        rankingStatus="";
        confirmFreshSession=null;
        confirmStop=null;
        proposedDirectory=null;
        selectedPoint=null;
        reviewReply=reportingInterruption=null;
        acceptingTask=reviewingToolResult=null;
        reviewTool=null;
        reviewData=null;
        choosingTool=null;
        if(repair!=null)repair.Preview=null;
        launchReview?.Choice.TrySetResult(LaunchState.ResourcesInterrupted);
    }

    void LeaveProjectPage()
    {
        InvalidateProjectReviews();
        CloseInterruption();
        CloseToolCheck();
        CloseProjectPrivacy();
        CloseAccount();
        matrixProject=null;
        launchCheck?.Cancel();
        checkingSession?.Cancel();
        if(scopePlan!=null)
        {
            if(scopePlan.SharedClient!=null || scopePlan.Advice!=null)CloseScope();
            else
            {
                scopePlan=null;
                scopeMessage="上次确认已中止，请重新预览变更。";
            }
        }
    }

    void RefreshProjects()
    {
        if(page is "总览" or "项目")Render();
    }

    DateTimeOffset checkCleanupDue;

    void ProjectHome()
    {
        if(PreviewData && IsolatedDirectory==null)return;
        if((editingProject || assigningSession!=null) && HideProjects)
        {
            Add(Frame(Line("项目草稿已隐藏","退出隐私模式后可继续编辑。",Btn("显示项目",()=> {
                HideProjects=false;
            }))));
            return;
        }
        IReadOnlyList<ProjectWorkspace> recent;
        Guid[] cleanup,checks;
        try {(recent,cleanup,checks)=Projects.HomeIndex();}
        catch(NotSupportedException)
        {
            Add(Frame(Txt("项目索引版本不兼容，已切换为只读。请使用对应版本打开。")));
            return;
        }
        catch(Exception)
        {
            Add(Frame(Txt("无法读取本机项目，当前只读。请检查 Windows 用户和文件访问权限。")));
            return;
        }
        if(checkCleanupDue<=DateTimeOffset.UtcNow)
        {
            try
            {
                if(!Projects.ExpireChecks())throw new IOException();
                checkCleanupDue=DateTimeOffset.UtcNow.AddDays(1);
            }
            catch(Exception){Add(Frame(Txt("部分启动记录无法核对保留期，请检查本机文件权限后重试。")));}
        }
        if(checks.Length>0)
            Add(Frame(Line($"{checks.Length} 份启动记录清理待完成","请关闭占用文件的程序并核对本机文件权限。",
                Btn("重试清理启动记录",()=>_=LocalAction(async ()=> {
                    int cleared=await Task.Run(()=>checks.Count(Projects.CleanupCheck));
                    projectMessage=$"已清理 {cleared} 份启动记录。";
                    RefreshProjects();
                }),"link"))));
        if(cleanup.Length>0)
            Add(Frame(Line($"{cleanup.Length} 份专用副本已解除关联，文件清理待完成","请关闭占用文件的程序，核对文件权限与外部改动。",
                Btn("重试清理",()=>_=LocalAction(async ()=> {
                    int cleared=await Task.Run(()=>cleanup.Count(Projects.CleanupTool));
                    projectMessage=$"已清理 {cleared} 份专用副本。";
                    RefreshProjects();
                }),"link"))));
        if(ShowInterruption(recent.FirstOrDefault()))return;
        if(recoveryProject!=null && recoveryProject==recent.FirstOrDefault())
        {
            RecoveryHome(recoveryProject);
            return;
        }
        recoveryProject=null;
        if(scopeProject!=null && scopeProject==recent.FirstOrDefault())
        {
            ScopeHome(scopeProject);
            return;
        }
        if(scopeProject!=null)CloseScope();
        if(privacyProject!=null && privacyProject==recent.FirstOrDefault())
        {
            ProjectPrivacy(privacyProject);
            return;
        }
        if(privacyProject!=null)CloseProjectPrivacy();
        if(ShowRepair(recent.FirstOrDefault()))return;
        if(toolProject!=null && recent.FirstOrDefault()==toolProject)
        {
            ToolPanel(toolProject);
            return;
        }
        if(toolProject!=null)CloseToolCheck();
        if(timelineProject!=null && timelineProject==recent.FirstOrDefault())
        {
            ProjectTimeline(timelineProject);
            return;
        }
        timelineProject=null;
        if(launchReview is {} reviewResources)
        {
            if(recent.FirstOrDefault()==reviewResources.Project)ResourceLaunchPanel(reviewResources);
            else reviewResources.Choice.TrySetResult(LaunchState.ResourcesInterrupted);
            return;
        }
        if(matrixProject!=null && recent.FirstOrDefault()==matrixProject)
        {
            ProjectMatrix(matrixProject);
            return;
        }
        matrixProject=null;
        if(rankingProject!=null && rankingProject==recent.FirstOrDefault())
        {
            ModelRanking();
            return;
        }
        rankingProject=null;
        if(advisor!=null && advisor.Project==recent.FirstOrDefault())
        {
            if(HideProjects)
            {
                Add(Frame(Txt("任务方案已隐藏，退出隐私模式后请重新预览。")));
                return;
            }
            AdvisorHome(advisor);
            return;
        }
        advisor=null;
        if(checkingReport is {} report && recent.FirstOrDefault() is {} owner && report.Request==CurrentRequest(owner))
        {
            ReportPanel(Card("本次任务 · "+(HideProjects?"私密项目":owner.Alias)),owner,report);
            return;
        }
        CancelReport();
        var actions=Row();
        var title=editingProject?(relocating==null?"添加项目":"重新定位"):recent.Count==0?"开始使用":"当前项目";
        var panel=Stack(Pair(Txt(title,16,"Ink",true),actions));
        Add(Frame(panel,"Field",18,21));
        if(checkingSession is {} checking)
        {
            panel.Children.Add(Line(recent.FirstOrDefault()?.ClientName??"客户端","正在核对项目目录和续接支持…",Btn("取消检查",()=>checking.Cancel(),"link")));
            return;
        }
        if(assigningSession is {} binding && binding==recent.FirstOrDefault() && !HideProjects)
        {
            panel.Children.Add(Txt(binding.Alias+" · 指定 "+binding.ClientName+" 会话",15,"Ink",true));
            panel.Children.Add(Txt("粘贴客户端提供的会话 UUID。核对目录后替换本机加密引用，点击继续项目即可恢复该会话。",13,"Muted"));
            var input=new TextBox {Text=sessionText,Padding=new Thickness(8,5,8,5)};
            System.Windows.Automation.AutomationProperties.SetName(input,"会话 UUID");
            input.TextChanged+=(_,_)=>sessionText=input.Text;
            input.Loaded+=(_,_)=>input.Focus();
            panel.Children.Add(input);
            panel.Children.Add(Pair(Btn("取消",()=>{assigningSession=null;sessionText=projectMessage="";RefreshProjects();},"link"),
                Btn("确认关联",()=>_=AssignSession(binding),"primary")));
            if(projectMessage.Length>0)panel.Children.Add(Txt(projectMessage,13,"Blue"));
            return;
        }
        assigningSession=null;
        sessionText="";
        panel.IsEnabled=!openingProject || loginAttempt!=null;
        if(requirementEdit is {} edit && edit.Project==recent.FirstOrDefault())
        {
            RequirementsPanel(panel,edit);
            return;
        }
        if(choosingTool is {} choice && choice.Project==recent.FirstOrDefault())
        {
            ToolChoicePanel(panel,choice);
            return;
        }
        if(confirmFreshSession is {} target && recent.FirstOrDefault()==target)
        {
            panel.Children.Add(Txt("在当前项目新建 "+target.ClientName+" 会话？启动后会替换 Mobius 的续接引用，原对话仍由客户端管理。"));
            panel.Children.Add(Pair(Btn("取消",()=> {confirmFreshSession=null;RefreshProjects();},"link"),
                Btn("确认新建",()=>_=ContinueProjectAsync(target,new(Fresh:true)),"primary")));
        }
        else if(proposedDirectory is {} proposal && relocating is {} original)
        {
            panel.Children.Add(Txt("原目录　"+DirectoryLabel(original.Directory)));
            panel.Children.Add(Txt("新目录　"+DirectoryLabel(proposal)));
            bool same=proposal.SameIdentity(original.Directory);
            if(recent.Any(p=>p!=original && p.Client==original.Client && p.Directory.SameIdentity(proposal)))
            {
                panel.Children.Add(Txt("此目录身份已绑定其他项目。请取消后切换项目，或重新选择目录。",13,"Blue"));
                panel.Children.Add(Btn("取消",()=>EditProject(false),"link"));
                return;
            }
            try {panel.Children.Add(Txt(Projects.ReviewRecovery(original).Summary,13,"Muted"));}
            catch(Exception)
            {
                panel.Children.Add(Txt("无法核对原项目记录，请检查加密存储权限与版本后重试。"));
                panel.Children.Add(Btn("取消",()=>EditProject(false),"link"));
                return;
            }
            panel.Children.Add(Txt(same?"目录身份一致。更新绑定与可核对的恢复点，数据权限需重新授予。":
                "目录身份已改变。原项目与恢复记录保留在切换项目中。新项目需重新授权并在项目资源中核对分配。",13,"Blue"));
            panel.Children.Add(Pair(Btn("取消",()=>EditProject(false),"link"),
                Btn(same?"确认重新定位":"保留原记录并新建项目",()=> {
                    if(ReferenceEquals(proposal,proposedDirectory) && original==relocating)_=SaveProjectAsync();
                },"primary")));
        }
        else if(editingProject)
        {
            var path=new TextBox {Text=projectPath,Padding=new Thickness(8,5,8,5),VerticalContentAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(path,"项目根目录");
            path.TextChanged+=(_,_)=>projectPath=path.Text;
            projectPathBox=path;
            if(relocating==null)
            {
                Button ClientChoice(string key,string name)=>Btn(name,()=> {
                    projectClient=key;
                    RefreshProjects();
                    projectPathBox?.Focus();
                },projectClient==key?"primary":"link");
                panel.Children.Add(Row(ClientChoice("codex","Codex"),ClientChoice("claude","Claude Code")));
            }
            var selected=projectClient=="claude"?"Claude Code":"Codex";
            panel.Children.Add(Txt(selected+" 项目根目录 · 仅在本机加密保存",12,"Muted"));
            panel.Children.Add(Pair(path,Btn("选择目录",()=> {
                var picker=new Microsoft.Win32.OpenFolderDialog {Title="选择项目根目录"};
                if(picker.ShowDialog(this)==true)path.Text=picker.FolderName;
            },"link")));
            if(relocating==null)
            {
                try
                {
                    var suggestions=SavedScenes().Where(s=>!string.IsNullOrWhiteSpace(s.Project))
                        .DistinctBy(s=>s.Project,StringComparer.OrdinalIgnoreCase);
                    foreach(var scene in suggestions)
                        panel.Children.Add(Line(scene.Name,scene.Project,Btn("使用场景目录",()=>path.Text=scene.Project,"link")));
                }
                catch(Exception) {panel.Children.Add(Txt("历史场景读取失败，可手动选择目录。",12,"Muted"));}
            }
            panel.Children.Add(Pair(Btn("取消",()=>EditProject(false),"link"),Btn(relocating==null?"保存项目":"核对目录",()=>_=SaveProjectAsync(),"primary")));
        }
        else if(recent.FirstOrDefault() is {} project)
        {
            var live=ProjectClient.Live(project);
            if(live!=null && confirmStop==live)
            {
                panel.Children.Add(Txt("停止"+(HideProjects?"当前项目":project.Alias)+" 的 "+project.ClientName+"？",15,"Ink",true));
                panel.Children.Add(Txt("将强制结束本次启动的客户端进程，未保存的工作可能丢失。请先在终端保存进度并核对工具的执行结果。"));
                panel.Children.Add(Pair(Btn("取消",()=>{confirmStop=null;RefreshProjects();},"link"),
                    Btn("确认停止",()=>StopProject(project,live),"primary")));
                return;
            }
            confirmStop=null;
            actions.Children.Add(Btn(HideProjects?"显示项目":"隐藏项目",()=> {
                HideProjects=!HideProjects;
            },"link"));
            if(!HideProjects)actions.Children.Add(Btn("添加项目",()=>EditProject(true),"link"));
            if(recent.Count>1)actions.Children.Add(Btn(choosingProject?"收起":"切换项目",()=> {
                choosingProject=!choosingProject;
                RefreshProjects();
            },"link"));

            ProjectBaseline? baseline;
            try {baseline=Projects.Baseline(project);}
            catch(Exception){panel.Children.Add(Txt("读取成功基线失败，请核对项目记录和本机权限。"));return;}
            var request=CurrentRequest(project);
            if(reviewingToolResult is {} toolReview && toolReview==request)
            {
                ShowToolReview(panel,project,toolReview);
                return;
            }
            reviewingToolResult=null;
            if(acceptingTask is {} review && review==request)
            {
                ShowTaskReview(panel,project,review);
                if(projectMessage.Length>0)panel.Children.Add(Txt(projectMessage,13,"Muted"));
                return;
            }
            acceptingTask=null;
            bool pending=request is {Succeeded:true} or {Manual:true} && !request.Cancelled && request.Attempt!=baseline?.Attempt;
            Button next;
            if(missingDirectory==project)
                next=Btn("重新定位",()=>{if(!HideProjects)EditProject(true,project);else projectMessage="请先显示项目，核对目录后再重新定位。";RefreshProjects();},"primary");
            else
            {
                next=Btn(launchLabel,()=>{},pending || editingAccount!=null?"link":"primary");
                next.Click+=(_,_)=> {
                    if(next.IsVisible && next.IsEnabled)_=ContinueProjectAsync(project,showProgress:ShowProgress);
                };
            }
            void ShowProgress()
            {
                panel.IsEnabled=false;
                next.Content=Txt(projectMessage,13,"Blue",true);
                System.Windows.Automation.AutomationProperties.SetName(next,projectMessage);
            }
            next.IsEnabled=loginAttempt==null;
            string Name(ProjectWorkspace item,int number)
            {
                if(HideProjects)return "私密项目 "+number;
                bool repeated=recent.Any(p=>p!=item && p.Client==item.Client && p.Root.Equals(item.Root,StringComparison.OrdinalIgnoreCase));
                return repeated?item.Alias+" · "+item.Id.ToString("N")[..6]:item.Alias;
            }
            string Location(ProjectWorkspace item)=>HideProjects?"目录已隐藏":DirectoryLabel(item.Directory);
            var identity=ProjectHeading(Name(project,1),Location(project),project.ClientName);
            next.MinWidth=108;
            next.MinHeight=38;
            panel.Children.Add(Pair(identity,next));
            if(live==null && request!=null && clientExits.TryGetValue(project,out var exit))
                panel.Children.Add(Txt(exit,12,"Muted"));
            if(live!=null && loginAttempt==null)
            {
                if(live.Stopping)panel.Children.Add(Txt("正在等待客户端退出…",13,"Muted"));
                else panel.Children.Add(Pair(Txt(project.ClientName+" · 运行中",13,"Success",true),
                    Btn("停止项目",()=>{confirmStop=live;RefreshProjects();},"link")));
            }
            if(openingProject || missingDirectory==project)ProjectAccountLine(panel,project);
            else
            {
                try {ProjectResults(panel,project,baseline);}
                catch(Exception){panel.Children.Add(Txt("项目设置读取失败，请核对本机权限后重试。"));}
            }
            var projectOptions=ProjectActions(panel,"环境", "\uE713");
            if(capabilities.TryGetValue(project,out var details))
            {
                projectOptions.Children.Add(Btn(showingCapabilities==project?"收起能力":"客户端能力",()=> {
                    showingCapabilities=showingCapabilities==project?null:project;
                    RefreshProjects();
                },"link"));
                if(showingCapabilities==project)panel.Children.Add(Txt(details.Summary(request?.Start!=null,request?.Tools.Any()==true),13,"Muted"));
            }
            if(loginAttempt==null)projectOptions.Children.Add(Btn("验证工具",()=> {CloseAccount();OpenToolCheck(project);},"link"));
            if(loginAttempt==null)projectOptions.Children.Add(Btn("项目资源",()=> {CloseAccount();matrixProject=project;RefreshProjects();},"link"));
            if(loginAttempt==null)projectOptions.Children.Add(Btn("作用范围",()=> {
                CloseAccount();
                scopeProject=project;
                RefreshProjects();
            },"link"));
            if(loginAttempt==null)RecoveryButton(projectOptions,project);
            if(loginAttempt==null)projectOptions.Children.Add(Btn("线路比较",()=> {
                CloseAccount();
                Go("延迟测试");
            },"link"));
            projectOptions.Children.Add(Btn("数据权限",()=> {
                CloseAccount();
                privacyProject=project;
                RefreshProjects();
            },"link"));
            if(loginAttempt==null)
            {
                projectOptions=ProjectActions(panel,"任务", "\uE9D5");
                projectOptions.Children.Add(Btn("任务要求",()=>EditRequirements(project),"link"));
                projectOptions.Children.Add(RankingButton(project));
                if(!HideProjects)projectOptions.Children.Add(AdvisorButton(project));
            }
            if(live==null && missingDirectory!=project && loginAttempt==null)
            {
                if(!HideProjects)projectOptions.Children.Add(Btn("指定会话",()=> {
                    CloseAccount();
                    assigningSession=project;
                    projectMessage="";
                    RefreshProjects();
                },"link"));
                projectOptions.Children.Add(Btn("新建会话",()=> {confirmFreshSession=project;RefreshProjects();},"link"));
            }
            if(choosingProject)
            {
                var list=Stack(Txt("切换项目",17,"Ink",true));
                list.Margin=new Thickness(4,6,4,0);
                list.IsEnabled=panel.IsEnabled;
                Add(list);
                int number=1;
                foreach(var other in recent.Skip(1))
                {
                    string name=Name(other,++number);
                    var select=Btn("选用",()=>_=RunProjectCommand(other,returnOnly:true),"soft");
                    System.Windows.Automation.AutomationProperties.SetName(select,$"选用 {name} · {other.ClientName} · {Location(other)}");
                    var client=other.ClientName+(ProjectClient.Live(other)!=null?" · 运行中":"");
                    list.Children.Add(Line(name+"　/　"+client,Location(other),select));
                }
            }
        }
        else if(HideProjects)panel.Children.Add(Line("隐私模式","显示项目后可选择本机目录。",Btn("显示项目",()=>HideProjects=false,"soft")));
        else panel.Children.Add(Pair(ProjectHeading("添加第一个项目","选择工作目录，本机加密保存。","Codex 或 Claude Code"),
            Btn("添加项目",()=>EditProject(true),"primary")));
        if(projectMessage.Length>0)
        {
            bool resultKnown=recent.FirstOrDefault() is {} item && CurrentRequest(item) is {} active && ToolSource(item,active)!=null;
            var status=resultKnown?projectMessage.Replace("，实际加载待验证",""):projectMessage;
            var message=Txt(status,13,"Blue");
            message.Margin=new Thickness(0,8,0,0);
            panel.Children.Add(message);
        }
    }

    static DockPanel ProjectHeading(string name,string path,string client)
    {
        var heading=new DockPanel {Margin=new Thickness(0,10,16,14)};
        var folder=Frame(Glyph("\uE838",27,"Primary"),"Soft",12,16);
        folder.VerticalAlignment=VerticalAlignment.Center;
        folder.Margin=new Thickness(0,0,14,0);
        if(!SystemParameters.HighContrast)
            folder.Background=new LinearGradientBrush(darkTheme?Color.FromRgb(44,70,118):Color.FromRgb(201,226,255),
                darkTheme?Color.FromRgb(67,55,113):Color.FromRgb(225,216,255),50);
        heading.Children.Add(folder);
        var label=Txt(name,21,"Ink",true);
        var badge=Tag(client);
        badge.Margin=new Thickness(10,0,0,0);
        var title=new WrapPanel {Children={label,badge}};
        heading.Children.Add(Stack(title,Txt(path,12,"Muted")));
        return heading;
    }

    static WrapPanel ProjectActions(Panel panel,string label,string glyph)
    {
        var controls=new WrapPanel();
        var group=new DockPanel();
        var name=Row(Glyph(glyph,15,label=="任务"?"#D34978":"Blue"),Txt("  "+label,13,"Ink",true));
        name.Width=80;
        group.Children.Add(name);
        group.Children.Add(controls);
        panel.Children.Add(new Border {Child=group,Margin=new Thickness(0,6,0,0),Padding=new Thickness(0,6,0,0),
            BorderBrush=ColorOf("Separator"),BorderThickness=new Thickness(0,1,0,0)});
        return controls;
    }

    ProjectWorkspace? lastOpened;
    long lastOpenedAt;
    readonly Dictionary<ProjectWorkspace,string> clientExits=[];

    async Task AssignSession(ProjectWorkspace project)
    {
        if(assigningSession!=project || checkingSession!=null)return;
        if(!Guid.TryParseExact(sessionText.Trim(),"D",out var id) || id==Guid.Empty)
        {
            projectMessage="请填写完整的会话 UUID。";
            RefreshProjects();
            return;
        }
        using var check=new CancellationTokenSource();
        checkingSession=check;
        RefreshProjects();
        try
        {
            await Task.Run(()=>ProjectClient.BindSession(Projects,project,id,check.Token));
            assigningSession=null;
            launchLabel="继续项目";
            projectMessage="已关联本项目会话，继续项目时将再次核对。";
        }
        catch(OperationCanceledException){projectMessage="已取消检查。";}
        catch(Exception){projectMessage="无法核对项目会话或保存引用，请检查目录、客户端版本与存储权限，或取消后新建会话。";}
        finally {checkingSession=null;RefreshProjects();}
    }

    void StopProject(ProjectWorkspace project,ProjectClient.Instance instance)
    {
        if(confirmStop!=instance)return;
        confirmStop=null;
        try
        {
            if(CurrentProject==project && instance.Stop())projectMessage="";
        }
        catch(Exception){projectMessage="停止失败，请在终端中退出本次会话后重试。";}
        RefreshProjects();
    }

    async Task WatchProject(ProjectWorkspace project,ProjectClient.Instance instance,Guid instanceId)
    {
        int? code;
        try {code=await instance.Exit;}
        catch(Exception){code=null;}
        if(evidenceClosed)return;
        if(CurrentRequest(project) is not {} request || request.Attempt.InstanceId!=instanceId)
        {
            RefreshRequest(project);
            return;
        }
        clientExits[project]=instance.Stopping?"已停止本次启动的客户端。":code switch {
            0=>"客户端已退出，可重新打开或人工核对上次回复。",
            null=>"无法确认客户端状态，请检查原终端。",
            _=>"客户端异常退出，请检查原终端。"
        };
        if(instance.Stopping || code is not (0 or null))
        {
            if(lastOpened==project)lastOpened=null;
            var stage=instance.Stopping?SessionStage.Cancelled:SessionStage.Crashed;
            PublishSessionEvent(new(Guid.NewGuid(),request.Attempt,Guid.Empty,SessionSource.Desktop,stage,DateTimeOffset.UtcNow));
        }
        RefreshRequest(project);
    }

    internal async Task ContinueProjectAsync(ProjectWorkspace project,LaunchChoice? selection=null,ProjectTools.Launch? tools=null,bool skipOptional=false,RequestEvidence? retry=null,bool fromPanel=false,Action? showProgress=null)
    {
        if(openingProject || writing || loginAttempt!=null || assigningSession!=null || checkingSession!=null)return;
        selection??=new();
        var (fresh,plan,keep)=selection;
        if(retry!=null && !CanResume(project,retry))return;
        if(fresh && confirmFreshSession!=project)return;
        if(retry==null && plan==null && !fresh && lastOpened==project && Environment.TickCount64-lastOpenedAt<System.Windows.Forms.SystemInformation.DoubleClickTime)return;
        confirmFreshSession=null;
        openingProject=true;
        using var check=new CancellationTokenSource();
        launchCheck=check;
        launchLabel="继续项目";
        projectMessage="正在检查项目目录…";
        LaunchCheck? intent=null;
        var outcome=LaunchState.Blocked;
        static LaunchState AccountOutcome(AccountCheck result)=>result switch {
            AccountCheck.Cancelled=>LaunchState.AccountCancelled,
            AccountCheck.TimedOut=>LaunchState.AccountTimeout,
            _=>LaunchState.Blocked
        };
        try
        {
            if(showProgress==null)RefreshProjects();else showProgress();
            await Task.Run(()=> {
                if(CurrentProject!=project)throw new InvalidDataException();
                var pending=new LaunchCheck(project.Id,retry?.Attempt.RunId??Guid.NewGuid(),(retry?.Attempt.Number??0)+1,
                    DateTimeOffset.UtcNow,null,plan?.Revision,LaunchState.Checking);
                Projects.SaveCheck(pending);
                intent=pending;
            });
            check.Token.ThrowIfCancellationRequested();
            if(ProjectClient.Live(project)!=null)
            {
                projectMessage="本项目已在运行，请回到对应终端继续。应用新设置前请先停止项目。";
                return;
            }
            if(await Task.Run(()=>ProjectDirectory.Inspect(project.Root))!=project.Directory)throw new DirectoryNotFoundException();
            var environment=ProjectEnvironment.Read(Projects,project,IsolatedDirectory,preferredGroup);
            intent=intent! with {Account=environment.ExpectedAccount};
            if(intent.Account!=null)await Task.Run(()=>Projects.SaveCheck(intent));
            if(plan?.Advice is {} selected)await RecheckAdvice(selected);
            check.Token.ThrowIfCancellationRequested();
            capabilities.Remove(project);
            if(skipOptional && environment.Requirement==TaskTool.Optional)environment=environment with {Skipped=true};
            var authorization=CheckExpectedAccount(project);
            var inspect=Task.Run(()=>ProjectClient.Probe(project,check.Token));
            var dependencies=Task.Run(()=>ResourceLaunch.Check(Projects,project));
            var toolCheck=environment.Requirement!=TaskTool.None && tools==null && !environment.Skipped
                ?InspectTaskTool(project):null;
            var local=Task.WhenAll(inspect,dependencies,toolCheck??Task.CompletedTask);
            var account=AccountCheck.Blocked;
            try {account=await authorization;}
            finally
            {
                if(account!=AccountCheck.Matched)check.Cancel();
                else if(!local.IsCompleted)
                {
                    checkingSession=check;
                    RefreshProjects();
                }
                // Observe every probe, then surface failures in account, tool, client and resource order.
                await local.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
                checkingSession=null;
            }
            if(account!=AccountCheck.Matched)
            {
                outcome=AccountOutcome(account);
                if(editingAccount==project && environment.ExpectedAccount!=null && !HideProjects && account==AccountCheck.Blocked)
                    resumeAfterLogin=new(project,environment.ExpectedAccount,()=> {
                        if(fresh)confirmFreshSession=project;
                        _=ContinueProjectAsync(project,selection,tools,skipOptional,retry);
                    });
                return;
            }
            check.Token.ThrowIfCancellationRequested();
            if(CurrentProject!=project)throw new InvalidDataException();
            var sharedContext=toolCheck==null?null:await toolCheck;
            if(toolCheck!=null && !await CheckTaskTool(new(project,selection,environment.Requirement,retry),environment.Copy,sharedContext))return;
            var details=await inspect;
            var resources=(await dependencies) with {SharedContext=sharedContext};
            check.Token.ThrowIfCancellationRequested();
            if(fromPanel && resources.NeedsReview)
            {
                Reveal();
                if(page!="项目")Go("项目");
            }
            if(await ConfirmResources(project,resources) is {} stopped)
            {
                outcome=stopped;
                projectMessage=stopped switch {
                    LaunchState.ResourcesCancelled=>"已取消资源启动。",
                    LaunchState.ResourcesTimeout=>"资源确认超时，请重新核对。",
                    _=>"资源确认中断，请重新核对。"
                };
                return;
            }
            if(project.Client=="claude" || !fresh && ProjectClient.HasSession(Projects,project))
            {
                checkingSession=check;
                RefreshProjects();
            }
            if(plan?.Advice is {} latest)await RecheckAdvice(latest);
            bool observe=observeNextTool==project && environment.Requirement==TaskTool.Required;
            var launch=await Task.Run(async ()=> {
                if(resources.NeedsReview && ResourceLaunch.Check(Projects,project).Stamp!=resources.Stamp)
                    throw new ScopeFailure("项目资源或权限已变化，请重新核对。");
                void VerifyEnvironment()
                {
                    if(CurrentProject!=project || ProjectEnvironment.Read(Projects,project,IsolatedDirectory,preferredGroup)!=(environment with {Skipped=false}))
                        throw new ScopeFailure("项目设置或账号已变化，请重新核对。");
                }
                VerifyEnvironment();
                async Task FinalCheck()
                {
                    check.Token.ThrowIfCancellationRequested();
                    if(environment.ExpectedAccount!=null)
                    {
                        await RequireExpectedAccount(project);
                        check.Token.ThrowIfCancellationRequested();
                    }
                    VerifyEnvironment();
                    if(plan!=null && !keep && plan.Scope!=ModelScope.Instance)resources.VerifySharedContext(Projects,project);
                }
                return await ProjectClient.StartAsync(project,Projects,details,PreviewData,selection,check.Token,FinalCheck,IsolatedDirectory,tools,ScopeEvent,resources,observe);
            });
            projectMessage=launch.Message;
            if(!launch.Opened)
            {
                launchLabel="重新检测";
                return;
            }
            if(plan!=null && !keep && plan.Scope!=ModelScope.Instance)projectMessage="配置已回读 · "+projectMessage;
            if(fresh && CurrentRequest(project) is {Cancelled:false} previous)
                PublishSessionEvent(new(Guid.NewGuid(),previous.Attempt,Guid.Empty,SessionSource.Desktop,SessionStage.Reset,DateTimeOffset.UtcNow));
            capabilities[project]=details with {Help=details.Help.Contains("--model")?"--model":details.Help.Length>0?"limited":"",Revision=""};
            if(observeNextTool==project)observeNextTool=null;
            BeginRequest(project,launch.Observation,retry,intent);
            intent=null;

            launchedEnvironments[project]=environment with {
                SkippedResources=resources.SkippedSummary,
                RequiredVersions=resources.Required.Count>0?JsonSerializer.Serialize(resources.Required):null,
                Budget=plan?.Advice?.Query.Budget,RequestedModel=keep?null:plan?.Desired,
                ConfiguredModel=!keep && plan!=null && plan.Scope!=ModelScope.Instance?plan.Desired:environment.ConfiguredModel
            };
            RememberAction("继续项目",project.Id.ToString("N"));
            lastOpened=project;
            lastOpenedAt=Environment.TickCount64;
            if(launch.Client!=null && CurrentRequest(project) is {} request)
                _=WatchProject(project,launch.Client,request.Attempt.InstanceId);
        }
        catch(AccountMismatch mismatch){outcome=AccountOutcome(mismatch.Result);}
        catch(OperationCanceledException)
        {
            launchLabel="重新检测";
            outcome=LaunchState.Cancelled;
            projectMessage="已取消检查。";
        }
        catch(ScopeFailure failure)
        {
            projectMessage=failure.Message;
            if(plan?.Advice is {} choice)ReturnToAdvisor(choice,failure.Message);
        }
        catch(Exception) when(tools!=null)
        {
            projectMessage="请在验证工具中重新核对依赖、客户端及数据权限后重试。";
        }
        catch(Exception) when(plan!=null)
        {
            if(plan.Advice is {} choice)
            {
                ReturnToAdvisor(choice,"配置或客户端已变化，请核对后重新预览。");
                return;
            }
            scopeProject=project;
            scopeModel=plan.Desired;
            scopeMessage="操作未完成，请核对客户端、目录、配置与本地权限后重新预览。";
        }
        catch(DirectoryNotFoundException)
        {
            outcome=LaunchState.DirectoryBlocked;
            missingDirectory=project;
            projectMessage="目录已移动、身份已变更或访问受限，请重新定位。";
        }
        catch(FileNotFoundException)
        {
            launchLabel="重新检测";
            projectMessage=$"未找到 {project.ClientName}。请按官方指南安装 {project.ClientName} CLI，将 {project.Client}.exe 或 npm 与 Node 所在目录加入 PATH 后重试。";
        }
        catch(Exception)
        {
            launchLabel="重试启动";
            projectMessage=$"无法启动 {project.ClientName}，请检查程序版本、目录和执行权限。";
        }
        finally
        {
            if(intent!=null)
            {
                try {Projects.SaveCheck(intent with {State=outcome});}
                catch(Exception){projectMessage+=" · 启动记录保存失败。";}
            }
            openingProject=false;
            launchCheck=null;
            checkingSession=null;
            RefreshProjects();
        }
    }

    void EditProject(bool editing,ProjectWorkspace? original=null)
    {
        launchLabel="继续项目";
        acceptingTask=reviewingToolResult=null;
        CloseAccount();
        relocating=original;
        confirmFreshSession=null;
        projectClient=original?.Client??"codex";
        projectPathBox=null;
        proposedDirectory=null;
        choosingProject=false;
        reviewReply=null;
        editingProject=editing;
        projectPath=projectMessage="";
        RefreshProjects();
    }

    async Task SaveProjectAsync()
    {
        string path=projectPath;
        await LocalAction(async ()=> {
            try
            {
                if(relocating!=null && proposedDirectory==null)
                {
                    proposedDirectory=await Task.Run(()=>ProjectDirectory.Inspect(path));
                    RefreshProjects();
                    return;
                }
                await Task.Run(()=>Projects.Bind(proposedDirectory??ProjectDirectory.Inspect(path),relocating,projectClient));
                if(relocating!=null && proposedDirectory!=null && relocating.Directory.SameIdentity(proposedDirectory))ForgetRequest(relocating);
                missingDirectory=null;
                EditProject(false);
            }
            catch(Exception)
            {
                projectMessage="保存失败，请核对本机完整目录、访问权限和加密存储。";
                RefreshProjects();
            }
        });
    }
}
