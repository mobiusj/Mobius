using System.Security.Cryptography;

namespace Mobius;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<LaunchState>))]
internal enum LaunchState { Checking, Opened, Cancelled, Blocked, DirectoryBlocked, AccountCancelled, AccountTimeout, ResourcesCancelled, ResourcesTimeout, ResourcesInterrupted }

internal sealed record LaunchCheck(Guid ProjectId,Guid Run,int Attempt,DateTimeOffset At,string? Account,string? Preview,LaunchState State,Guid? Instance=null)
{
    public LaunchCheck? PreviousOpened {get;init;}
}

internal sealed class ProjectDiagnostics
{
    internal sealed record Sample(DateTimeOffset At,int Status);
    public DateTimeOffset? AccountConfirmedAt {get;set;}
    public RequestEvidence? LastRequest {get;set;}
    public int Days {get;set;}=30;
    public List<Sample> Responses {get;init;}=[];
    public Dictionary<string,List<RouteSample>> Routes {get;init;}=new();
    internal string Summary=>"Mobius · 项目诊断\n公开首页响应 "+Responses.Count+" 次"+
        (Responses.LastOrDefault() is {} last?"\n最近 HTTP 状态 "+last.Status:"")+
        (AccountConfirmedAt!=null?"\n账号核对 · 已确认":"");

    internal bool Expire()
    {
        var cutoff=DateTimeOffset.UtcNow.AddDays(-Days);
        bool expired=AccountConfirmedAt<cutoff;
        if(expired)AccountConfirmedAt=null;
        if(LastRequest?.Opened<cutoff){LastRequest=null;expired=true;}
        foreach(var (key,samples) in Routes)
        {
            expired|=samples.RemoveAll(sample=>sample.At<cutoff)>0;
            if(samples.Count==0)expired|=Routes.Remove(key);
        }
        return Responses.RemoveAll(item=>item.At<cutoff)>0 || expired;
    }

    internal void Record(int status)
    {
        Responses.Add(new(DateTimeOffset.UtcNow,status));
        if(Responses.Count>100)Responses.RemoveAt(0);
    }
}

internal sealed partial class ProjectCatalog
{
    string CheckPath(Guid project)=>Path.Combine(Path.GetDirectoryName(file)!,"launch-"+project.ToString("N")+".dat");
    internal void SaveCheck(LaunchCheck check)
    {
        lock(Gate)
        {
            var path=CheckPath(check.ProjectId);
            var index=Read();
            if(!index.Items.Any(project=>project.Id==check.ProjectId))throw new InvalidDataException();
            if(index.CheckCleanup.ContainsKey(check.ProjectId))
            {
                if(!CleanupCheck(check.ProjectId))throw new IOException();
                index=Read();
            }
            if(check.State!=LaunchState.Opened)
            {
                // A failed check must preserve the previous opened run without rewriting project settings.
                var prior=ReadCheck(index,check.ProjectId);
                var opened=prior?.State==LaunchState.Opened?prior:prior?.PreviousOpened;
                check=check with {PreviousOpened=opened};
            }
            Desk.Save(path,check);
            if(Desk.Load<LaunchCheck>(path)!=check)throw new IOException();
        }
    }

    // Persist the identity of the encrypted file in the same commit that retires it.
    sealed record PendingCheck(string Digest,string? TrimmedDigest);
    static string CheckDigest(LaunchCheck check)=>ProjectResource.Hash(JsonSerializer.SerializeToUtf8Bytes(check));
    void RetireCheck(Index index,Guid id,int? days=null)
    {
        var path=CheckPath(id);
        if(!File.Exists(path))return;
        using var input=File.OpenRead(path);
        string? trimmed=null;
        if(days is {} retention)
        {
            var check=Desk.Load<LaunchCheck>(path);
            var cutoff=DateTimeOffset.UtcNow.AddDays(-retention);
            if(check.At>=cutoff)
            {
                if(check.PreviousOpened is not {} prior || prior.At>=cutoff)return;
                trimmed=CheckDigest(check with {PreviousOpened=null});
            }
        }
        index.CheckCleanup[id]=new(Convert.ToHexString(SHA256.HashData(input)),trimmed);
    }

    internal bool CleanupCheck(Guid id)
    {
        lock(Gate)
        {
            try
            {
                var index=Read();
                if(!index.CheckCleanup.TryGetValue(id,out var pending))return true;
                var path=CheckPath(id);
                if(File.Exists(path))
                {
                    bool same;
                    using(var input=File.OpenRead(path))
                        same=Convert.ToHexString(SHA256.HashData(input))==pending.Digest;
                    if(pending.TrimmedDigest is {} trimmed)
                    {
                        // A retry can follow a successful rewrite and a failed index save.
                        if(same)Desk.Save(path,Desk.Load<LaunchCheck>(path) with {PreviousOpened=null});
                        if(CheckDigest(Desk.Load<LaunchCheck>(path))!=trimmed)return false;
                    }
                    else if(same)File.Delete(path);
                    else return false;
                }
                index.CheckCleanup.Remove(id);
                Save(index);
                return true;
            }
            catch(Exception){return false;}
        }
    }

    LaunchCheck? ReadCheck(Index index,Guid id)
    {
        var days=index.Diagnostics.GetValueOrDefault(id)?.Days??30;
        var pending=index.CheckCleanup.GetValueOrDefault(id);
        if(pending is {TrimmedDigest:null})return null;
        var path=CheckPath(id);
        if(!File.Exists(path))return null;
        var check=Desk.Load<LaunchCheck>(path);
        if(check.ProjectId!=id)throw new InvalidDataException();
        var cutoff=DateTimeOffset.UtcNow.AddDays(-days);
        if(pending!=null)return check.At>=cutoff?check with {PreviousOpened=null}:null;
        if(check.PreviousOpened?.At<cutoff)
        {
            check=check with {PreviousOpened=null};
            Desk.Save(path,check);
        }
        if(check.At>=cutoff)return check;
        File.Delete(path);
        return null;
    }

    internal bool ExpireChecks()
    {
        lock(Gate)
        {
            var index=Read();
            bool complete=true;
            foreach(var project in index.Items)
            {
                try {ReadCheck(index,project.Id);}
                catch(Exception){complete=false;}
            }
            return complete;
        }
    }

    internal RequestEvidence? RecoveryRequest(ProjectWorkspace project)
    {
        lock(Gate)
        {
            var index=Read();
            if(!index.Items.Contains(project))throw new InvalidDataException();
            var log=index.Diagnostics.GetValueOrDefault(project.Id)??new();
            var journal=ReadCheck(index,project.Id);
            var check=journal?.State==LaunchState.Opened?journal:journal?.PreviousOpened;
            if(check?.Instance is not {} instance || check.ProjectId!=project.Id)return log.LastRequest;
            var attempt=new ProjectAttempt(project.Id,project.Client,instance,check.Run,check.Attempt);
            // A committed reply retires the corresponding journal. A different live journal
            // belongs to the next launch, even when the local clock has moved backwards.
            if(log.LastRequest is {} prior && prior.Attempt==attempt)return prior;
            return new(attempt,check.At,[]) {Launch=check};
        }
    }

    internal string? CheckStatus(ProjectWorkspace project)
    {
        lock(Gate)return ReadCheck(Read(),project.Id)?.State switch {
            null=>null,
            LaunchState.Opened=>null,
            LaunchState.Cancelled=>"上次启动检查已取消 · 用户取消检查",
            LaunchState.AccountCancelled=>"上次启动检查已取消 · 用户取消账号核对",
            LaunchState.ResourcesInterrupted=>"上次启动检查未完成 · 资源确认中断，请重新核对。",
            LaunchState.ResourcesTimeout=>"上次启动检查未完成 · 资源确认超时，请重新核对。",
            LaunchState.ResourcesCancelled=>"上次启动检查已取消 · 用户取消资源启动",
            LaunchState.AccountTimeout=>"上次启动检查未完成 · 授权超时，请重新核对。",
            LaunchState.DirectoryBlocked=>"上次启动检查未完成 · 项目目录已移动、身份已变更或访问受限。",
            LaunchState.Blocked=>"上次启动检查未完成，请核对后继续。",
            _=>"上次启动检查中断，请先确认终端状态。"
        };
    }

    internal ProjectDiagnostics Diagnostics(ProjectWorkspace project)
    {
        var index=Read();
        if(!index.Items.Contains(project))throw new InvalidDataException();
        return index.Diagnostics.GetValueOrDefault(project.Id)??new();
    }

    internal void UpdateDiagnostics(ProjectWorkspace project,Action<ProjectDiagnostics> update,bool retireCheck=false)
    {
        lock(Gate)
        {
            var index=Read();
            if(!index.Items.Contains(project))throw new InvalidDataException();
            var log=index.Diagnostics.GetValueOrDefault(project.Id)??new();
            var previousDays=log.Days;
            update(log);
            log.Expire();
            index.Diagnostics[project.Id]=log;
            if(retireCheck)RetireCheck(index,project.Id);
            else if(log.Days<previousDays && !index.CheckCleanup.ContainsKey(project.Id))RetireCheck(index,project.Id,log.Days);
            Save(index);
            if(index.CheckCleanup.ContainsKey(project.Id))CleanupCheck(project.Id);
        }
    }
}

public partial class Shell
{
    sealed record DataReview(string Details,string Confirm,Action Apply);
    DataReview? reviewData;

    void ReviewProjectData(string details,string confirm,Action apply)
    {
        privacyStatus="";
        reviewData=new(details,confirm,apply);
        RefreshProjects();
    }

    bool ReviewData(StackPanel panel,ProjectWorkspace project)
    {
        if(reviewData is not {} review)return false;
        panel.Children.Add(Txt(review.Details));
        panel.Children.Add(Pair(Btn("取消",()=> {reviewData=null;RefreshProjects();},"link"),
            Btn(review.Confirm,()=> {
                if(privacyProject!=project || !ReferenceEquals(review,reviewData))return;
                reviewData=null;
                try
                {
                    if(project!=CurrentProject)throw new InvalidDataException();
                    review.Apply();
                }
                catch(Exception){privacyStatus="操作未完成，请核对目录、文件权限与项目状态后重试。";}
                RefreshProjects();
            },"primary")));
        return true;
    }

    void DiagnosticsControls(StackPanel panel,ProjectWorkspace project)
    {
        ProjectDiagnostics log;
        try {log=Projects.Diagnostics(project);}
        catch(Exception){panel.Children.Add(Txt("读取诊断失败，请返回项目重试。"));return;}
        if(log.Responses.LastOrDefault() is {} probe)
            panel.Children.Add(Txt($"主动测试 · 公开首页 HTTP {probe.Status} · {probe.At.LocalDateTime:MM-dd HH:mm}",12,"Muted"));
        var days=log.Days==30?7:30;
        string change=days==7?"缩短":"延长";
        panel.Children.Add(Line($"本机加密诊断 · 保留 {log.Days} 天 · {log.Responses.Count} 次响应",
            "保存最近 100 次公开首页响应、各线路与站点最近 5 次采样、最近的账号核对和首条请求摘要。",
            Btn($"{change}为 {days} 天",()=>ReviewProjectData(
                $"保留期从 {log.Days} 天调整到 {days} 天。过期记录会立即删除。","确认"+change,()=> {
                    Projects.UpdateDiagnostics(project,data=>data.Days=days);
                    privacyStatus="已调整诊断保留期。";
                }),"link")));
        panel.Children.Add(Row(Btn("预览诊断",()=>ReviewProjectData(log.Summary,"保存摘要",()=>ExportSummary(project,log.Summary))),
            Btn("清除诊断",()=>ReviewProjectData("清除本项目的连接、请求与账号诊断？清除后无法恢复。","确认清除",()=> {
                Projects.UpdateDiagnostics(project,data=>{data.Responses.Clear();data.Routes.Clear();data.LastRequest=null;data.AccountConfirmedAt=null;},retireCheck:true);
                ForgetRequest(project);
                privacyStatus="已清除连接诊断。";
            }),"link")));
    }

    void ExportSummary(ProjectWorkspace project,string summary)
    {
        privacyStatus=SaveSummary(summary,()=>Projects.Diagnostics(project).Summary==summary);
    }

    string SaveSummary(string summary,Func<bool> valid)
    {
        string path;
        if(PreviewData && IsolatedDirectory!=null)path=Path.Combine(IsolatedDirectory,"summary.txt");
        else
        {
            var picker=new Microsoft.Win32.SaveFileDialog {Title="保存脱敏诊断到新文件",Filter="文本文件|*.txt",FileName="Mobius-项目诊断.txt"};
            if(picker.ShowDialog(this)!=true)return "已取消保存。";
            path=picker.FileName;
        }
        if(!valid())throw new InvalidDataException();
        if(File.Exists(path))return "文件已存在，请重新预览并另选新文件。";
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
            file.Write(System.Text.Encoding.UTF8.GetBytes(summary));
        if(File.ReadAllText(path)!=summary)throw new IOException();
        return "已保存脱敏摘要。";
    }
}
