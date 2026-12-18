namespace Mobius;

public partial class Shell
{
    sealed record PendingLogin(ProjectWorkspace Project,string Expected,Action Resume);
    PendingLogin? resumeAfterLogin;
    bool signedOut;
    ProjectWorkspace? editingAccount;
    CancellationTokenSource? loginAttempt;
    ClientIdentity? identity;
    AccountBinding? logout,unlink;
    bool reviewingLogout;
    string accountNote="",accountAlias="";
    internal TimeSpan LoginTimeout {get;set;}=TimeSpan.FromMinutes(5);
    internal Action<Uri> LaunchLoginPage {get;set;}=uri=>Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true})?.Dispose();

    void CloseAccount()
    {
        signedOut=false;
        resumeAfterLogin=null;
        loginAttempt?.Cancel();
        loginAttempt=null;
        editingAccount=null;
        accountNote=accountAlias="";
        identity=null;
        logout=unlink=null;
        reviewingLogout=false;
    }

    void ProjectAccountLine(StackPanel panel,ProjectWorkspace project)
    {
        if(editingAccount!=project || HideProjects && !openingProject)CloseAccount();
        if(HideProjects)
        {
            var hidden=Row(Glyph("\uEA18",15,"Blue"),Txt("  账号已隐藏",13,"Muted",true));
            hidden.Margin=new Thickness(0,10,0,4);
            panel.Children.Add(hidden);
            if(loginAttempt!=null)panel.Children.Add(Btn("取消核对",()=>loginAttempt?.Cancel(),"link"));
            return;
        }
        if(project.Client is not ("codex" or "claude"))return;
        ProjectAccounts accounts;
        try {accounts=ProjectAccounts.Read(Projects,project);}
        catch(Exception)
        {
            panel.Children.Add(Txt("项目账号记录不可读，请核对版本与本机权限后重试。",12,"Muted"));
            return;
        }
        var selected=accounts.Selected;
        string details=selected==null?"":$"上次核对 {selected.CheckedAt.LocalDateTime:MM-dd HH:mm} · {selected.Plan} · 当前登录待验证";
        panel.Children.Add(Line("期望账号 · "+(selected?.Alias??"未设置"),details,Btn(editingAccount==null?"项目账号":"收起账号",()=> {
            if(editingAccount==project)CloseAccount();
            else editingAccount=project;
            RefreshProjects();
        },"link")));
        if(editingAccount!=project)return;
        if(resumeAfterLogin?.Project==project)
            panel.Children.Add(Txt("重新授权并核对期望账号后将继续本次启动。收起账号可取消。",13,"Blue"));
        string service=project.Client=="codex"?"OpenAI · ChatGPT":"Anthropic · Claude";
        panel.Children.Add(Txt($"{service} 订阅 · 登录和核对可能连接官方服务。授权会打开官方登录页，可能切换本机共享登录，影响其他项目。仅交给客户端处理登录，不发起模型请求。",12,"Muted"));
        if(loginAttempt!=null)
        {
            panel.Children.Add(Pair(Txt("正在等待官方客户端…"),Btn("取消授权",()=>loginAttempt?.Cancel(),"link")));
            return;
        }
        if(accountNote.Length>0)panel.Children.Add(Txt(accountNote,13,"Blue"));
        if(signedOut && selected!=null && !openingProject)panel.Children.Add(CompareButton(project,expected:selected.Reference));
        if(identity is {} found)
        {
            panel.Children.Add(Pair(Txt("客户端回读 · "+found.Mask+" · "+found.Plan,13,"Ink",true),
                Btn("官方授权",()=>{identity=null;_=LoginAsync(project,AccountAction.Login);},"link")));
            panel.Children.Add(Txt("本地别名 · 保存后设为本项目期望账号。继续时会通过客户端核对，可能连接官方服务。",12,"Muted"));
            var alias=new TextBox {MaxLength=30,Text=accountAlias,Padding=new Thickness(8,5,8,5)};
            System.Windows.Automation.AutomationProperties.SetName(alias,"本地别名");
            alias.TextChanged+=(_,_)=>accountAlias=alias.Text;
            panel.Children.Add(Pair(alias,Row(Btn("取消绑定",()=>{CloseAccount();RefreshProjects();},"link"),
                Btn("确认绑定",()=>_=LoginAsync(project,AccountAction.Check,found),"primary"))));
            return;
        }
        if(reviewingLogout && logout is {} signedIn)
        {
            panel.Children.Add(Txt($"确认退出 {signedIn.Alias}？这将退出本机客户端的共享登录，影响其他项目，并解除此项目的该账号绑定。",13,"Ink"));
            panel.Children.Add(Pair(Btn("取消退出",()=>{reviewingLogout=false;RefreshProjects();},"link"),
                Btn("确认退出",()=>_=LoginAsync(project,AccountAction.Logout),"primary")));
            return;
        }
        if(unlink is {} remove)
        {
            panel.Children.Add(Txt("仅解除本项目的账号绑定 · "+remove.Alias));
            panel.Children.Add(Pair(Btn("取消解除",()=>{unlink=null;RefreshProjects();},"link"),
                Btn("确认解除",()=>SaveAccount(project,accounts.Remove(remove)),"primary")));
            return;
        }
        foreach(var item in accounts.Items)
            panel.Children.Add(Line(item.Alias+" · "+item.Reference[..6],item.Plan,Row(
                item==selected?Txt("期望账号",12,"Blue"):Btn("设为期望",()=>SaveAccount(project,accounts with {Expected=item.Reference}),"link"),
                Btn("解除绑定",()=>{unlink=item;RefreshProjects();},"link"))));
        var actions=Row(Btn("官方授权",()=>_=LoginAsync(project,AccountAction.Login),"primary"),
            Btn("核对登录",()=>_=LoginAsync(project,AccountAction.Check),"link"));
        if(logout!=null)actions.Children.Add(Btn("退出登录",()=>{reviewingLogout=true;RefreshProjects();},"link"));
        panel.Children.Add(actions);
    }

    void ConfirmAccount(ProjectWorkspace project,ClientIdentity found)
    {
        if(editingAccount!=project || identity!=found || found.Reference==null)return;
        var name=accountAlias.Trim();
        try
        {
            var accounts=ProjectAccounts.Read(Projects,project);
            var others=accounts.Items.Where(item=>item.Reference!=found.Reference).ToArray();
            if(name.Length is <1 or >30 || name.Any(char.IsControl) || others.Any(item=>item.Alias.Equals(name,StringComparison.OrdinalIgnoreCase)))
            {
                accountNote="请填写 1 至 30 字的独立别名。";
                RefreshProjects();
                return;
            }
            var binding=new AccountBinding(project.Client,found.Reference,name,found.Plan,DateTimeOffset.UtcNow);
            SaveAccount(project,new(1,found.Reference,[binding,..others]),binding.CheckedAt);
        }
        catch(Exception) {AccountFailure();}
    }

    void AccountFailure()
    {
        accountNote="保存失败，请核对项目和加密存储后重试。";
        RefreshProjects();
    }

    void SaveAccount(ProjectWorkspace project,ProjectAccounts next,DateTimeOffset? confirmed=null)
    {
        try
        {
            next.Save(Projects,project);
            CloseAccount();
            if(confirmed!=null)
            {
                try {Projects.UpdateDiagnostics(project,log=>log.AccountConfirmedAt=confirmed);}
                catch(Exception) {projectMessage="项目账号已保存，诊断写入失败。";}
            }
            RefreshProjects();
        }
        catch(Exception) {AccountFailure();}
    }

    enum AccountCheck { Matched, Blocked, Cancelled, TimedOut }
    sealed class AccountMismatch(AccountCheck result):Exception
    {
        internal AccountCheck Result=>result;
    }

    Task RequireExpectedAccount(ProjectWorkspace project)=>Dispatcher.InvokeAsync(async ()=> {
        if(CurrentProject!=project)throw new InvalidDataException();
        var result=await CheckExpectedAccount(project);
        if(result!=AccountCheck.Matched)throw new AccountMismatch(result);
        if(CurrentProject!=project)throw new InvalidDataException();
    }).Task.Unwrap();

    async Task<AccountCheck> CheckExpectedAccount(ProjectWorkspace project)
    {
        var binding=ProjectAccounts.Read(Projects,project).Selected;
        if(binding==null)return AccountCheck.Matched;
        CloseAccount();
        editingAccount=project;
        projectMessage="";
        var result=await LoginAsync(project,AccountAction.Check);
        if(result!=AccountCheck.Matched || editingAccount!=project || logout?.Reference!=binding.Reference)
        {
            if(HideProjects)projectMessage="登录待核实，请显示项目后核对账号。";
            return result==AccountCheck.Matched?AccountCheck.Blocked:result;
        }
        CloseAccount();
        return AccountCheck.Matched;
    }

    async Task<AccountCheck> LoginAsync(ProjectWorkspace project,AccountAction action,ClientIdentity? confirming=null,Repair? check=null)
    {
        if(loginAttempt!=null || editingAccount!=project)return AccountCheck.Blocked;
        bool change=action is AccountAction.Login or AccountAction.Logout;
        if(change && !ProjectClient.BeginLoginChange(project.Client))
        {
            reviewingLogout=false;
            var affected=ProjectClient.Active(project.Client);
            string detail=HideProjects || affected.Length==0?"":string.Join("、",affected.Select(item=>item.Alias))+" · ";
            accountNote=$"全局登录冲突 · {project.ClientName} 共享账号。{detail}请先停止该客户端的运行项目或等待授权结束，再重试。";
            RefreshProjects();
            return AccountCheck.Blocked;
        }
        using var timeout=new CancellationTokenSource(action==AccountAction.Login || LoginTimeout<TimeSpan.FromSeconds(15)?LoginTimeout:TimeSpan.FromSeconds(15));
        using var attempt=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        AccountCheck CancelReason()=>timeout.IsCancellationRequested?AccountCheck.TimedOut:AccountCheck.Cancelled;
        var result=AccountCheck.Blocked;
        PendingLogin? resume=null;
        var signingOut=logout;
        logout=null;
        reviewingLogout=false;
        loginAttempt=attempt;
        signedOut=false;
        accountNote="";
        RefreshProjects();
        try
        {
            var found=await Task.Run(()=>project.Client=="codex"
                ?OfficialLogin.Codex(action,signingOut?.Reference,LaunchLoginPage,attempt.Token)
                :OfficialLogin.Claude(action,signingOut?.Reference,attempt.Token));
            if(loginAttempt!=attempt || attempt.IsCancellationRequested)return CancelReason();
            var accounts=ProjectAccounts.Read(Projects,project);
            if(check!=null)
            {
                if(repair!=check || CurrentProject!=project || accounts.Expected!=check.Expected)return AccountCheck.Blocked;
                signedOut=found==null;
                check.Outcome=found switch {
                    {Reference:null}=>"无法验证",
                    _ when found?.Reference==check.Expected=>"已修复",
                    _=>"仍失败"
                };
                accountNote=check.Outcome switch {
                    "已修复"=>"已核对期望账号，请返回项目继续。",
                    "仍失败"=>signedOut?"当前未登录，请重新授权。":"当前账号与期望不符。",
                    _=>"归属待验证，请在客户端核对后重试。"
                };
            }
            else if(confirming!=null)
            {
                if(found==confirming)ConfirmAccount(project,confirming);
                else
                {
                    identity=null;
                    accountNote="登录已变化，请重新核对账号和套餐。";
                }
            }
            else if(action==AccountAction.Logout && signingOut!=null)
            {
                accounts.Remove(signingOut).Save(Projects,project);
                accountNote="已退出登录并解除该账号绑定。";
            }
            else if(found==null)
            {
                signedOut=true;
                accountNote="当前未登录，请重新授权。";
            }
            else if(found.Reference==null)accountNote="平台已授权，账号待确认 · 归属待验证，请在客户端核对后重试。";
            else
            {
                var known=accounts.Items.SingleOrDefault(item=>item.Reference==found.Reference);
                if(action==AccountAction.Login && resumeAfterLogin is {} pending && pending.Project==project &&
                    found.Reference==pending.Expected && known!=null && known==accounts.Selected && CurrentProject==project)
                    resume=pending;
                else if(action==AccountAction.Check && known!=null)
                {
                    logout=known;
                    if(known==accounts.Selected)result=AccountCheck.Matched;
                    string match=known==accounts.Selected?"与期望一致":"与期望不符，请切换登录或调整期望账号";
                    accountNote=$"本次核对 · {known.Alias} · {found.Plan} · {match}";
                }
                else
                {
                    accountAlias=known?.Alias??"";
                    identity=found;
                    if(accounts.Selected!=null && accounts.Selected!=known)accountNote="登录与期望不符，请核对后再绑定。";
                }
            }
        }
        catch(Exception)
        {
            if(loginAttempt==attempt)accountNote=action==AccountAction.Logout?"退出或解除绑定未能证实，请重新核对登录和本地记录。":
                "授权未完成，请检查官方客户端版本与网络后重试。";
        }
        finally
        {
            if(change)ProjectClient.EndLoginChange(project.Client);
            if(loginAttempt==attempt)
            {
                loginAttempt=null;
                if(attempt.IsCancellationRequested)
                {
                    identity=null;
                    resumeAfterLogin=null;
                    accountNote=timeout.IsCancellationRequested?"授权超时，请重新授权。":"已取消授权，项目绑定保留。";
                }
                if(resume!=null && resumeAfterLogin==resume)
                {
                    CloseAccount();
                    resume.Resume();
                }
                else RefreshProjects();
            }
        }
        return attempt.IsCancellationRequested?CancelReason():result;
    }
}
