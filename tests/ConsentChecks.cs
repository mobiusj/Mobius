using Mobius;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

partial class Checks
{
    sealed class DelayedProbe : HttpMessageHandler
    {
        public readonly TaskCompletionSource<HttpResponseMessage> Reply = new();
        public CancellationToken Token;
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            Token = token;
            return Reply.Task;
        }
    }

    sealed class ReleaseReceiver : HttpMessageHandler
    {
        public bool Timeout, Matches;
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            Matches = request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == "https://api.github.com/repos/demo/fixture/releases/latest" &&
                request.Headers.Count() == 2 && request.Headers.UserAgent.ToString() == "Mobius/" + Updates.Current &&
                request.Headers.Accept.ToString() == "application/vnd.github+json" && request.Content == null;
            if (Timeout) throw new TaskCanceledException();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { draft = false, prerelease = false, tag_name = "v" + Updates.Current }))
            });
        }
    }

    static async Task ConsentFlow(string folder, Shell home, Func<Shell> reopen)
    {
        int contacts = 0;
        async Task Tick()
        {
            home.CheckRelease = (_, _) => { contacts++; return Task.FromResult((Updates.Current, "v" + Updates.Current)); };
            await home.CheckForUpdates(true);
        }
        await Tick();
        Check(contacts == 0, "fresh install waits for explicit update choice");
        void Click(string title)
        {
            home.UpdateLayout();
            var button = Find<Button>(home).FirstOrDefault(b => b.IsVisible && b.IsEnabled &&
                (b.Content as string == title || AutomationProperties.GetName(b) == title));
            if (button == null) throw new Exception("missing action " + title);
            button.Focus();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        bool Shows(string value) => Find<TextBlock>(home).Any(t => t.IsVisible && t.Text.Contains(value));
        void Settings()
        {
            Click("用量");
            Click("设置");
            Click("外部访问");
        }
        void Restart()
        {
            home.Close();
            home = reopen();
        }
        var store = Directory.CreateDirectory(Path.Combine(folder, "Mobius")).FullName;
        var preference = Path.Combine(store, "automatic-updates.txt");
        var source = Path.Combine(store, "update-source.txt");
        File.WriteAllText(source, "demo/fixture");
        Restart();
        await Tick();
        Settings();
        Check(contacts == 0 && Shows("等待选择") && Shows("出口 IP") && Shows("demo/fixture"), "missing legacy preference waits and discloses recipient");
        Click("保持关闭");
        Check(File.ReadAllText(preference)=="off" && Shows("已关闭"),"declining before first check persists explicit off");
        File.WriteAllText(preference, "unknown");
        Restart();
        await Tick();
        Settings();
        Check(contacts == 0 && Shows("读取更新偏好失败"), "unknown preference fails closed with warning");
        File.WriteAllText(preference, "on");
        using (File.Open(preference, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Restart();
            await Tick();
            Settings();
            Check(contacts == 0 && Shows("读取更新偏好失败"), "locked preference fails closed with warning");
        }
        Restart();
        await Tick();
        Settings();
        Check(contacts == 1 && Shows("已开启"), "explicit opt-in preserved");
        CheckBox Automatic() => Find<CheckBox>(home).Single(b => b.IsVisible && AutomationProperties.GetName(b) == "自动检查更新");
        Automatic().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Restart();
        await Tick();
        Settings();
        Check(contacts == 1 && Shows("已关闭") && Automatic().IsChecked == false, "explicit opt-out survives restart");
        File.WriteAllText(source, "https://example.invalid/demo/fixture");
        File.WriteAllText(preference, "on");
        Restart();
        await Tick();
        Settings();
        Check(contacts == 1 && Shows("读取更新源失败"), "invalid saved source cannot fall back to a different recipient");
        Click("保持关闭");
        File.WriteAllText(source, "demo/fixture");
        File.WriteAllText(preference, "on");
        Restart();
        Settings();
        var late = new TaskCompletionSource<(Version, string)>();
        CancellationToken pending = default;
        home.CheckRelease = (_, token) => { pending = token; return late.Task; };
        var underway = home.CheckForUpdates(true);
        Automatic().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        late.SetResult((new Version(99, 1, 0), "v99.1.0"));
        await underway;
        Check(pending.IsCancellationRequested && !Shows("99.1.0") && Shows("已关闭"), "opt-out cancels outstanding background request and drops late release");
        await Tick();
        Check(contacts == 1, "disabled check cannot contact source again");
        using var receiver = new ReleaseReceiver();
        using var client = new HttpClient(receiver);
        home.CheckRelease = (repo, token) => Updates.Latest(repo, token, client);
        Click("检查更新");
        Check(receiver.Count == 1 && receiver.Matches && Shows("当前已是最新版本"), "one manual GET to selected public release endpoint, only version and Accept headers, no body");
        receiver.Timeout = true;
        Click("检查更新");
        Check(Shows("检查超时") && receiver.Count == 2, "timed-out release check does not retry");
        receiver.Timeout = false;
        using (File.Open(preference, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Automatic().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Shows("保存失败") && Automatic().IsChecked == false, "failed preference write cannot accidentally enable checks");
        }
        Automatic().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Shows("已开启"), "preference write can be retried");
        home.StartUpdates(TimeSpan.FromMilliseconds(80));
        Check(receiver.Count == 3, "enabled startup checks immediately");
        for(int i = 0; i < 100 && receiver.Count == 3; i++) await Task.Delay(20);
        Check(receiver.Count >= 4, "enabled periodic timer checks again");
        Automatic().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        int disabled = receiver.Count;
        await Task.Delay(240);
        Check(receiver.Count == disabled, "disabled timer sends nothing across three intervals");
        Restart();
        home.CheckRelease = (repo, token) => Updates.Latest(repo, token, client);
        home.StartUpdates(TimeSpan.FromMilliseconds(80));
        await Task.Delay(240);
        Check(receiver.Count == disabled, "restart and elapsed intervals still respect previous opt-out");
        var root = Directory.CreateDirectory(Path.Combine(folder, "示例工作台")).FullName;
        var project = home.Projects.Bind(ProjectDirectory.Inspect(root));
        home.Projects.SetPermission(project, ProjectPermission.ExternalSend, true);
        home.Projects.SetPermission(project, ProjectPermission.ActiveTest, true);
        home.Render();
        Click("项目");
        Click("数据权限");
        using var delayed = new DelayedProbe();
        home.ProjectProbeReceiver = delayed;
        Click("测试连接");
        Click("确认发送");
        Check(delayed.Count == 1, "confirmed project probe reaches controlled recipient");
        Settings();
        Check(delayed.Token.IsCancellationRequested, "leaving project cancels pending connection");
        Check(Shows("示例工作台") && Shows("官方授权") && Shows("模型调用") && Shows("在线发现") && Shows("订阅刷新") && Shows("线路测速") && Shows("外部工具"), "access page discloses recipients and purposes");
        foreach (var width in new[] {780, 1220}) foreach (bool dark in new[] {false, true})
        {
            home.Width = width;
            home.Height = 836;
            home.SetTheme(dark);
            home.UpdateLayout();
            Check(Automatic().Focusable && Find<Button>(home).Any(b => b.Content as string == "撤回外部发送" && b.Focusable), "keyboard access to consent controls");
            Snapshot((FrameworkElement)home.Content, $"consent-{width}-{(dark ? "dark" : "light")}");
        }
        var staleCheck=Find<Button>(home).Single(button=>button.Content as string=="检查更新");
        home.HideProjects = true;
        home.UpdateLayout();
        Check(!Shows("示例工作台") && !Shows("demo/fixture") && !Find<TextBox>(home).Any(t => t.Text.Contains("demo/fixture")), "mid-view privacy hides source and project");
        staleCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(receiver.Count==disabled,"hidden update button cannot start an external request");
        home.HideProjects = false;
        Click("撤回外部发送");
        Check(!home.Projects.Allows(project, ProjectPermission.ExternalSend) && home.Projects.Allows(project, ProjectPermission.ActiveTest), "settings revokes only project external sends");
        Click("撤回主动测试");
        delayed.Reply.SetResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        await Task.Delay(60);
        Restart();
        Click("项目");
        Click("数据权限");
        home.ProjectProbeReceiver = delayed;
        Click("测试连接");
        Check(delayed.Count == 1 && Shows("请先允许") && Shows("0 次响应") && !home.Projects.Allows(project, ProjectPermission.ActiveTest), "revoked probe sends nothing after restart and late response leaves no diagnostic");
    }
}
