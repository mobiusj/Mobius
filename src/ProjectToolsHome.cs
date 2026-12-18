namespace Mobius;

public partial class Shell
{
    ProjectWorkspace? toolProject;
    ProjectTools? tool;
    ToolSession? session;
    ProjectTools.Install? installed;
    string toolStatus="";
    CancellationTokenSource? toolWork;
    sealed record ToolReview(string Title,string Preview,Action Confirm);
    ToolReview? reviewTool;

    void CloseToolCheck()
    {
        toolWork?.Cancel();
        session?.Dispose();
        session=null;
        reviewTool=null;
        toolProject=null;
        repairingTool=null;
    }

    internal void OpenToolCheck(ProjectWorkspace project)
    {
        if(toolWork!=null)return;
        var pending=repairingTool;
        CloseToolCheck();
        if(pending?.Project==project)repairingTool=pending;
        toolProject=project;
        tool=null;
        installed=null;
        _=ToolWork(project,"正在检查本机依赖…",async token=> {
            var saved=await Task.Run(()=>Projects.RegisteredTool(project));
            token.ThrowIfCancellationRequested();
            installed=saved;
            var found=await Task.Run(()=>ProjectTools.Inspect(project,Projects));
            if(saved!=null && (found?.Revision!=saved.Revision || found.Node==null))
                return "配置待验证。来源或依赖已变化，可移除专用副本后重新检查。";
            token.ThrowIfCancellationRequested();
            tool=found;
            return tool==null?"配置待验证。请在资源库核对唯一的 Context7 分配和来源。支持启用的 npx -y @upstash/context7-mcp，带自定义环境的工具请在客户端手动核对。":"";
        });
    }

    async Task ToolWork(ProjectWorkspace project,string status,Func<CancellationToken,Task<string>> run)
    {
        if(toolWork!=null || toolProject!=project)return;
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        toolWork=stop;
        toolStatus=status;
        RefreshProjects();
        try {toolStatus=await run(stop.Token);}
        catch(NotSupportedException){toolStatus="客户端能力待验证，请核对 Codex CLI 版本并重开会话。";}
        catch(OperationCanceledException){toolStatus="已取消或超时，请重新检查。";}
        catch(UnauthorizedAccessException){toolStatus="请先允许本项目对应的数据权限并核对本机访问。";}
        catch(InvalidDataException){toolStatus="项目、工具来源或文件已变更，已保留当前值。请重新检查。";}
        catch(Exception){toolStatus="操作未完成，请核对依赖、目录与网络后重试。";}
        finally
        {
            toolWork=null;
            RefreshProjects();
        }
    }

    void ReviewTool(ProjectWorkspace project,string title,string preview,Action confirm,params ProjectPermission[] required)
    {
        if(toolProject!=project || toolWork!=null || reviewTool!=null)return;
        try
        {
            var grants=Projects.Permissions(project);
            if(required.Any(r=>!grants.Contains(r)))
            {
                var missing=required.Where(r=>!grants.Contains(r)).Select(r=>r switch {
                    ProjectPermission.StartTool=>"启动新工具",ProjectPermission.Install=>"安装依赖",
                    ProjectPermission.ActiveTest=>"主动测试",_=>"外部发送"
                });
                toolStatus="请先允许"+string.Join("、",missing)+"。可在下方打开数据权限。";
            }
            else
            {
                toolStatus="";
                reviewTool=new(title,preview,confirm);
            }
        }
        catch(Exception){toolStatus="项目已变更，请返回项目后重试。";}
        RefreshProjects();
    }

    void VerifyTool(ProjectWorkspace project,ProjectTools current,ProjectTools.Install install,ToolSession? prior)
    {
        _=ToolWork(project,"正在核对客户端清单…",async token=> {
            if(prior==null)session?.Dispose();
            session=null;
            var checking=prior??new ToolSession(Projects,project,current,install);
            try
            {
                var result=await Task.Run(async ()=> {
                    if(prior==null)await checking.Start(token);
                    return await checking.Refresh(token);
                });
                token.ThrowIfCancellationRequested();
                session=checking;
                return result;
            }
            finally {if(session!=checking)checking.Dispose();}
        });
    }

    void ReviewToolLaunch(ProjectWorkspace project,ProjectTools current,ProjectTools.Install installed)=>
        ReviewTool(project,"确认继续",
        "在项目目录打开 Codex。仅本次将 Context7 命令替换为项目专用副本。客户端沿用自身权限和其他配置。"+
        "工具可读取项目文件、联网访问 Upstash 并消耗服务额度。关闭此客户端实例即可恢复原命令。",
        ()=> {
            var pending=repairingTool;
            CloseToolCheck();
            bool fresh=pending?.Launch.Fresh==true;
            if(fresh)confirmFreshSession=project;
            _=ContinueProjectAsync(project,pending?.Launch,new(current,installed),retry:pending?.Retry);
        },ProjectPermission.StartTool,ProjectPermission.ExternalSend);

    void ToolPanel(ProjectWorkspace project)
    {
        var panel=Card("验证工具 · Context7",Btn("返回项目",()=> {CloseToolCheck();RefreshProjects();},"link"));
        panel.Children.Add(Txt(project.ClientName+" · "+(HideProjects?"目录已隐藏":DirectoryLabel(project.Directory)),12,"Muted"));
        if(toolStatus.Length>0)panel.Children.Add(Txt(toolStatus,13,"Blue"));
        if(toolWork is {} running)
        {
            panel.Children.Add(Btn("取消",()=>running.Cancel()));
            return;
        }
        if(HideProjects && installed==null)
        {
            reviewTool=null;
            panel.Children.Add(Txt("依赖修复路径已隐藏，退出隐私模式后请重新预览。"));
            return;
        }
        if(reviewTool is {} review)
        {
            panel.Children.Add(Txt(review.Preview));
            panel.Children.Add(Pair(Btn("取消",()=> {
                if(repairingTool!=null && session==null && review.Title=="确认继续")CloseToolCheck();
                reviewTool=null;
                RefreshProjects();
            },"link"),Btn(review.Title,()=> {
                if(!ReferenceEquals(review,reviewTool) || toolProject!=project)return;
                reviewTool=null;
                review.Confirm();
            },"primary")));
            return;
        }
        if(installed is {} copy)
        {
            panel.Children.Add(Btn("移除专用副本",()=>ReviewTool(project,"确认移除",
                "关闭本次验证会话并删除仅当前项目使用的 Context7 专用副本。原资源分配保留，稍后可重新安装。",
                ()=>_=ToolWork(project,"正在移除…",async token=> {
                    session?.Dispose();
                    session=null;
                    bool removed=await Task.Run(()=>Projects.RemoveTool(project,copy,token),token);
                    installed=null;
                    return removed?"已移除专用副本。":"已解除专用副本关联。";
                })),"link"));
        }
        if(tool is {} current)
        {
            panel.Children.Add(Txt("已配置 · MCP · @upstash/context7-mcp"));
            if(session==null)panel.Children.Add(Txt("启动、客户端识别与实际调用待验证",13,"Muted"));
            if(current.Missing && installed==null)panel.Children.Add(Txt("缺少命令 npx，客户端无法使用原分配。",13,"Blue"));
            if(current.Node==null || current.Missing && installed==null)
                panel.Children.Add(CompareButton(project,dependency:current));
            if(current.Node==null || current.Npm==null && installed==null)panel.Children.Add(Txt("请从 nodejs.org 安装 Node.js 与 npm，更新 PATH 后重新检查。"));
            else if(project.Client!="codex")
            {
                if(!current.ProjectOnly)panel.Children.Add(Txt("客户端清单待验证，请重开 Claude Code 会话后用 /mcp 核对。"));
            }
            else if(installed==null)
            {
                panel.Children.Add(Txt("使用本机 Node.js 修复为项目专用副本，需安装依赖与外部发送权限。"));
                panel.Children.Add(Btn("修复依赖",()=>ReviewTool(project,"确认修复依赖",
                    $"仅当前项目 · 从 registry.npmjs.org 下载 {ProjectTools.Package}@{ProjectTools.Version} 和运行依赖。\n"+
                    "以 npm 安装到 Mobius 私有目录 Tools 下的新目录，禁用安装脚本。消耗网络流量，站点可见出口 IP。可移除专用副本。"+
                    "\nNode.js · "+current.Node+"\nnpm · "+current.Npm+"\n安装位置 · "+Path.Combine(Vault,"Tools"),
                    ()=>_=ToolWork(project,"正在安装并核对依赖…",async token=> {
                        installed=await Task.Run(()=>current.Repair(Projects,project,token));
                        return "已修复依赖，请确认启动。";
                    }),ProjectPermission.Install,ProjectPermission.ExternalSend),"primary"));
            }
            else
            {
                panel.Children.Add(Txt("依赖已就绪 · 专用副本 "+ProjectTools.Version));
                var controls=new WrapPanel {Margin=new Thickness(0,6,0,0)};
                if(session is {} active)
                {
                    panel.Children.Add(Txt("Codex 验证会话 · "+active.Checked.ToString("HH:mm:ss"),12,"Muted"));
                    panel.Children.Add(Txt((active.Started?"已启动":"启动待验证")+" · "+(active.Recognized?"客户端已识别":"识别待验证"),14,"Blue",true));
                    if(active.Recognized)
                        panel.Children.Add(Btn("携工具继续项目",()=>ReviewToolLaunch(project,current,installed),active.Called==true?"primary":"soft"));
                    if(active.Recognized && active.Called!=true)
                        panel.Children.Add(Btn(active.Called==false?"重试调用":"验证调用",()=>ReviewTool(project,"确认发送",
                            "主动测试 · 向 Upstash Context7 发送 resolve-library-id 请求。\nlibraryName = React\nquery = React useState\n"+
                            "可能消耗服务额度并产生网络费用，发送后无法撤回。",
                            ()=>_=ToolWork(project,"等待 Context7 返回…",async token=> {
                                try {return await Task.Run(()=>active.Call(token));}
                                catch(UnauthorizedAccessException){throw;}
                                catch {active.Dispose();session=null;throw;}
                            }),ProjectPermission.ActiveTest,ProjectPermission.ExternalSend,ProjectPermission.StartTool),"primary"));
                    controls.Children.Add(Btn("刷新工具清单",()=>VerifyTool(project,current,installed,active)));
                }
                controls.Children.Add(Btn(session==null?"启动验证会话":"重开会话",()=>ReviewTool(project,"确认启动",
                    "仅当前项目 · 在临时目录启动 Codex 与 Context7，读取清单。客户端及工具可访问本机文件、联网并向 OpenAI、Upstash 暴露出口 IP。"+
                    "无模型请求，可能产生网络费用。返回项目即结束验证会话。",
                    ()=>VerifyTool(project,current,installed,null),ProjectPermission.StartTool,ProjectPermission.ExternalSend),session==null?"primary":"link"));
                panel.Children.Add(controls);
            }
        }
        if(project.Client=="claude" && tool is {ProjectOnly:true})
        {
            panel.Children.Add(Txt("Claude Code 暂不支持 Context7 仅项目分配。可在资源库核对共享分配，或调整本项目的任务要求后继续。",13,"Blue"));
            panel.Children.Add(Btn("调整任务要求",()=> {
                CloseToolCheck();
                EditRequirements(project);
            },"primary"));
        }
        panel.Children.Add(Row(Btn("重新检查",()=>OpenToolCheck(project)),Btn("数据权限",()=> {
            permissionReturn=repairingTool;
            CloseToolCheck();
            privacyProject=project;
            RefreshProjects();
        },"link")));
    }
}
