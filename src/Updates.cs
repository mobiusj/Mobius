using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace Mobius;

internal static partial class Updates
{
    internal static readonly Version Current = Version.Parse(typeof(Shell).Assembly.GetName().Version!.ToString(3));
    static readonly HttpClient Client = new(new HttpClientHandler {AllowAutoRedirect=false, UseCookies=false}) {
        Timeout=TimeSpan.FromSeconds(12), MaxResponseContentBufferSize=1024*1024
    };
    internal static string? Repository(string input)
    {
        var match=Regex.Match(input.Trim(),@"\A(?:https://github\.com/)?([a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_.-]{1,100})/?\z");
        if(!match.Success)return null;
        var repo=match.Groups[1].Value;
        return repo.EndsWith("/.") || repo.EndsWith("/..")?null:repo;
    }

    internal static string Source(string file)
    {
        try {return Repository(File.ReadAllText(file))??throw new InvalidDataException();}
        catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException) { }
        using var reader=new StreamReader(typeof(Shell).Assembly.GetManifestResourceStream("Mobius.UpdateSource")!);
        return Repository(reader.ReadToEnd())??"";
    }

    internal static (Version Version,string Tag) Parse(string json)
    {
        using var document=JsonDocument.Parse(json);
        var release=document.RootElement;
        if(release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException();
        string tag=release.GetProperty("tag_name").GetString()??"";
        if(!Regex.IsMatch(tag,@"\A[vV]?[0-9]+\.[0-9]+\.[0-9]+\z") ||
            !Version.TryParse(tag.TrimStart('v','V'),out var version))throw new InvalidDataException();
        return (version,tag);
    }

    internal static async Task<(Version Version,string Tag)> Latest(string repo,CancellationToken cancel,HttpClient? client=null)
    {
        if(Repository(repo)!=repo)throw new InvalidDataException();
        using var request=new HttpRequestMessage(HttpMethod.Get,$"https://api.github.com/repos/{repo}/releases/latest");
        request.Headers.UserAgent.ParseAdd($"Mobius/{Current}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response=await (client??Client).SendAsync(request,cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false));
    }
}

public partial class Shell
{
    internal Func<string,CancellationToken,Task<(Version Version,string Tag)>> CheckRelease {get;set;}=(repo,cancel)=>Updates.Latest(repo,cancel);

    readonly System.Windows.Threading.DispatcherTimer updateTimer=new() {Interval=TimeSpan.FromHours(12)};
    readonly CancellationTokenSource updateLifetime=new();
    string UpdateFolder=>Path.Combine(IsolatedDirectory??Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Mobius");
    string SourceFile=>Path.Combine(UpdateFolder,"update-source.txt");
    string PreferenceFile=>Path.Combine(UpdateFolder,"automatic-updates.txt");
    string? updateSource;
    string updateStatus="";
    (Version Version,string Tag)? available;
    Version? announced;
    Action? updateDisplay;
    bool updateBusy;
    bool? automatic;
    CancellationTokenSource? automaticRequest;
    string preferenceWarning="";

    void LoadUpdateSettings()
    {
        if(updateSource!=null)return;
        updateSource="";
        try {updateSource=Updates.Source(SourceFile);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {updateStatus="读取更新源失败，请重新保存公开仓库。";return;}
        try
        {
            automatic=File.ReadAllText(PreferenceFile) switch {
                "on"=>true, "off"=>false, _=>throw new InvalidDataException()
            };
        }
        catch(Exception ex) when(ex is FileNotFoundException or DirectoryNotFoundException) { }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {preferenceWarning="读取更新偏好失败，自动检查已关闭。请重新选择。";}
    }

    internal void StartUpdates(TimeSpan? interval=null)
    {
        if(updateTimer.IsEnabled)return;
        if(IsolatedDirectory==null)_=Task.Run(Updates.CleanOldDownloads);
        else if(interval.HasValue)updateTimer.Interval=interval.Value;
        Closed+=(_,_)=>StopUpdates();
        LoadUpdateSettings();
        updateTimer.Tick+=(_,_)=>_=CheckForUpdates(true);
        updateTimer.Start();
        _=CheckForUpdates(true);
    }
    void StopUpdates()
    {
        updateTimer.Stop();
        updateLifetime.Cancel();
    }
    internal async Task CheckForUpdates(bool background)
    {
        LoadUpdateSettings();
        if(updateLifetime.IsCancellationRequested || updateBusy || string.IsNullOrEmpty(updateSource) || (background && automatic!=true))return;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        if(background)automaticRequest=request;
        updateBusy=true;
        available=null;
        updateStatus="正在检查 GitHub 正式版…";
        updateDisplay?.Invoke();
        try
        {
            var latest=await CheckRelease(updateSource,request.Token).WaitAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            if(latest.Version>Updates.Current)
            {
                available=latest;
                updateStatus=$"发现新版本 {latest.Version}，更新前请保存工作。";
                if(background && announced!=latest.Version && tray.Visible)
                {
                    announced=latest.Version;
                    Balloon(8000,"Mobius 有新版本",$"已发布 {latest.Version}，点击查看更新。",()=>Restore("关于"));
                }
            }
            else updateStatus=latest.Version==Updates.Current ? "当前已是最新版本。" : $"当前版本高于 GitHub 正式版 {latest.Version}。";
        }
        catch(OperationCanceledException){updateStatus="检查超时，请稍后重试。";}
        catch(HttpRequestException ex)
        {
            updateStatus=ex.StatusCode switch {
                HttpStatusCode.NotFound=>"请确认仓库公开且已发布正式版。",
                HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests=>"GitHub 暂时限制访问，请稍后重试。",
                _=>"连接 GitHub 失败，请检查网络和更新源。"
            };
        }
        catch(Exception){updateStatus="无法识别正式版，请检查版本标签。";}
        finally
        {
            if(request.IsCancellationRequested)updateStatus="";
            automaticRequest=null;
            updateBusy=false;
            updateDisplay?.Invoke();
        }
    }

    async Task InstallLatest()
    {
        if(updateBusy || available is not {} release || string.IsNullOrEmpty(updateSource))return;
        if(LocalNetwork.Elevated){Notify("请使用普通权限打开 Mobius 后更新，或在发布页手动下载。");return;}
        if(MessageBox.Show(this,$"从 github.com/{updateSource} 下载 {release.Version}？校验通过后将退出并重启 Mobius，当前线路会停止。","确认更新",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        updateBusy=true;
        updateStatus="正在验证发布签名…";
        updateDisplay?.Invoke();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var progress=new Progress<int>(percent=> {
            if(!updateBusy)return;
            updateStatus=$"正在下载 {release.Version}   {percent}%";
            updateDisplay?.Invoke();
        });
        try
        {
            var stage=await Updates.Download(updateSource,release.Version,release.Tag,progress,timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            if(DesktopBusy || routeProbes.Count>0){updateStatus="请等当前操作结束后再更新。";return;}
            Updates.BeginInstall(stage,release.Version);
            quitting=true;
            Close();
        }
        catch(OperationCanceledException){updateStatus="下载已取消或超时。";}
        catch(Exception){updateStatus="下载或校验失败，请重试或查看发布页。";}
        finally {updateBusy=false;updateDisplay?.Invoke();}
    }

    Border UpdateCard()
    {
        LoadUpdateSettings();
        var status=Txt("",12,"Muted");
        var input=new TextBox {Text=updateSource,Tag="GitHub 用户名/仓库名，或粘贴公开仓库地址",MaxLength=180,
            MinHeight=34,Margin=new Thickness(0,0,8,0)};
        System.Windows.Automation.AutomationProperties.SetName(input,"GitHub 更新源");
        var edit=Btn("更新源",()=>{},"link");
        var save=Btn("保存",()=>{},"soft");
        var settings=Pair(input,save);
        settings.Margin=new Thickness(0,10,0,0);
        settings.Visibility=string.IsNullOrEmpty(updateSource)?Visibility.Visible:Visibility.Collapsed;
        var check=Btn("检查更新",()=>{},"primary");
        var view=Btn("查看新版",()=> {
            if(available is {} item)Open($"https://github.com/{updateSource}/releases/tag/{item.Tag}");
        },"link");
        var install=Btn("下载并更新",()=>_=InstallLatest(),"primary");
        // The single-file updater copies only the executable, without the folder runtime.
        if(App.CompatibilityBuild)
        {
            install.Visibility=Visibility.Collapsed;
            view.Content="查看新版（兼容版需整包更新）";
        }
        var actions=Row(view,install);
        var logo=Infinity(52);
        logo.Margin=new Thickness(0,0,12,0);
        var header=Pair(Row(logo,Single($"Mobius  {Updates.Current}  ·  Windows x64",16,"Ink",true)),Row(edit,check));
        var feedback=Pair(status,actions);
        feedback.Margin=new Thickness(0,8,0,3);
        var auto=Switch("自动检查更新",automatic==true);
        var choice=Txt("",13,"Ink",true);
        var decline=Btn("保持关闭",()=>{},"link");
        var recipient=Txt("",12,"Muted");
        var description=Stack(choice,Txt("开启后，每次启动和运行期间每 12 小时检查一次。",12,"Muted"));
        var card=Frame(Stack(header,recipient,feedback,settings,Pair(description,Row(decline,auto))),"Field",18);
        void Display()
        {
            actions.Visibility=available==null?Visibility.Collapsed:Visibility.Visible;
            edit.IsEnabled=save.IsEnabled=check.IsEnabled=install.IsEnabled=input.IsEnabled=!updateBusy;
            recipient.Text=$"GitHub · {updateSource}　检查正式版时，GitHub 可见出口 IP 和 Mobius 版本。无请求正文，不发送账号或项目。";
            status.Text=updateStatus;
            status.Visibility=updateStatus.Length==0?Visibility.Collapsed:Visibility.Visible;
            auto.IsChecked=automatic==true;
            auto.IsEnabled=automatic==true || check.IsEnabled && !string.IsNullOrEmpty(updateSource);
            choice.Text=preferenceWarning.Length!=0?preferenceWarning:"自动检查更新 · "+(automatic switch {true=>"已开启", false=>"已关闭", _=>"等待选择"});
            decline.Visibility=automatic==null || preferenceWarning.Length>0?Visibility.Visible:Visibility.Collapsed;
        }
        updateDisplay=Display;
        Display();
        bool Store(string file,string value)
        {
            try
            {
                Directory.CreateDirectory(UpdateFolder);
                File.WriteAllText(file+".tmp",value);
                File.Move(file+".tmp",file,true);
                return true;
            }
            catch(Exception)
            {
                try {File.Delete(file+".tmp");}catch(Exception) { }
                status.Visibility=Visibility.Visible;
                status.Text="保存失败，请检查本机配置目录。";
                return false;
            }
        }
        void SetAutomatic(bool enable)
        {
            if(!auto.IsVisible || HideProjects || (enable && !auto.IsEnabled))return;
            if(Store(PreferenceFile,enable?"on":"off"))
            {
                automatic=enable;
                preferenceWarning="";
            }
            else
            {
                if(!enable)automatic=null;
                preferenceWarning="保存失败，请检查本机权限后重试。重启时将沿用原偏好。";
            }
            if(!enable)automaticRequest?.Cancel();
            Display();
        }
        decline.Click+=(_,_)=>SetAutomatic(false);
        auto.Click+=(_,_)=>SetAutomatic(automatic!=true);
        edit.Click+=(_,_)=> {
            if(settings.IsVisible && !string.IsNullOrEmpty(updateSource)){input.Text=updateSource;settings.Visibility=Visibility.Collapsed;return;}
            settings.Visibility=Visibility.Visible;
            input.Focus();
        };
        bool Save()
        {
            var repo=Updates.Repository(input.Text??"");
            if(repo==null){status.Visibility=Visibility.Visible;status.Text="请填写有效的公开 GitHub 仓库地址。";return false;}
            if(!Store(SourceFile,repo))return false;
            updateSource=input.Text=repo;
            available=null;
            announced=null;
            updateStatus="";
            settings.Visibility=Visibility.Collapsed;
            Display();
            return true;
        }
        save.Click+=(_,_)=>Save();
        check.Click+=(_,_)=> {
            if(!HideProjects && check.IsVisible && check.IsEnabled && (settings.Visibility!=Visibility.Visible || Save()))_=CheckForUpdates(false);
        };
        return card;
    }
}
