using Mobius;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics.Tracing;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

partial class Checks
{
    sealed class NetworkObservation : EventListener
    {
        int connects;
        public int Connects => Volatile.Read(ref connects);
        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "System.Net.Sockets") EnableEvents(source, EventLevel.Informational);
        }
        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventName == "ConnectStart") Interlocked.Increment(ref connects);
        }
    }

    static void CheckOfflineShell(string folder, Func<string, Shell, Func<Shell>, Task> flow, string marker)
    {
        foreach (var key in new[] { "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "CLAUDE_CONFIG_DIR" })
            Environment.SetEnvironmentVariable(key, folder);
        Environment.SetEnvironmentVariable("MAGPIE_NO_ACCOUNTS", "1");
        using var network = new NetworkObservation();
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        using (var control = new TcpClient())
        {
            listener.Start();
            control.Connect((IPEndPoint)listener.LocalEndpoint);
            Check(network.Connects > 0, "managed socket observation detects a loopback control");
        }
        int baseline = network.Connects;
        CheckProjects(folder, async (lab, home, reopen) => {
            await flow(lab, home, reopen);
            Check(network.Connects == baseline, "zero managed socket connections during offline shell flow");
        }, marker);
    }

    static Task ReopenAppearance(string folder, Shell home, Func<Shell> openHome)
    {
        var settings = Find<Button>(home).Single(b => AutomationProperties.GetName(b) == "设置");
        settings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        home.UpdateLayout();
        Check(Find<TextBlock>(home).Any(t => t.IsVisible && t.Text == "当前主题 · 深色") &&
            Find<CheckBox>(home).Any(t => AutomationProperties.GetName(t) == "减少动效" && t.IsChecked == true),
            "cold process reads both saved choices");
        return Task.CompletedTask;
    }

    static void CheckNoKeyHints(Window window, string surface)
    {
        var labels = Find<FrameworkElement>(window).Where(item => item.IsVisible)
            .SelectMany(item => new[] { item.ToolTip as string, item switch {
                TextBlock text => text.Text, ContentControl control => control.Content as string,
                TextBox box => box.Tag as string, _ => null } });
        Check(!labels.Any(label => label != null && System.Text.RegularExpressions.Regex.IsMatch(label,
            @"(?i)\b(?:Ctrl|Shift|Alt|F5|Esc(?:ape)?|Enter)\b|热键|快捷键|回车|⌘|⇧")),
            surface + " shows actions without keyboard hints");
    }

    static async Task ShellFlow(string folder, Shell home, Func<Shell> openHome)
    {
        Button? Action(Window window, string title) => Find<Button>(window).FirstOrDefault(button =>
            button.IsVisible && button.IsEnabled && (button.Content as string == title || AutomationProperties.GetName(button) == title));
        void Click(string title, Window? owner = null)
        {
            var window = owner ?? home;
            window.UpdateLayout();
            var button = Action(window, title) ?? throw new Exception("missing action " + title);
            button.Focus();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        bool Shows(string text) => Find<TextBlock>(home).Any(t => t.IsVisible && t.Text.Trim() == text);
        home.Activate();
        await Task.Yield();
        CheckNoKeyHints(home, "desktop toolbar");
        foreach (int width in new[] { 1220, 780 })
        {
            home.Width = width;
            home.UpdateLayout();
            string[] destinations = ["Home", "项目", "Agent", "官方订阅", "资源库", "会话", "供应商", "路由", "网关", "Clash 线路", "用量", "脱敏", "插件", "设置"];
            Check(destinations.All(title => Action(home, title)?.Focusable == true), "named keyboard destinations at " + width);
            var railRight = width == 1220 ? 180 : 68;
            var settings = Action(home, "设置")!;
            double Right(FrameworkElement item) => item.TranslatePoint(new Point(item.ActualWidth, 0), home).X;
            Check(Right(settings) <= railRight && Right(settings) >= railRight - 12 &&
                destinations.All(title => Action(home, title) is { ActualWidth: >= 42, ActualHeight: >= 34 }),
                $"navigation fits {railRight} DIP rail with usable targets at {width}, settings edge {Right(settings):F1}");
            Click("用量");
            Click("设置");
            CheckNoKeyHints(home, "appearance");
            Check(Shows("桌面外观") && Action(home, "偏好与备份") != null && Action(home, "关于 Mobius") != null,
                "local appearance, backup and about from Settings at " + width);
            Click("返回用量");
            Check(Shows("趋势"), "settings returns to usage at " + width);
        }

        Click("搜索");
        var popup = Application.Current.Windows.OfType<Window>().Single(window => window.IsVisible && window != home);
        popup.UpdateLayout();
        var query = Find<TextBox>(popup).Single(t => t.IsVisible);
        Check(query.IsKeyboardFocused, "search focuses the command field");
        CheckOutline(popup,"search");
        CheckNoKeyHints(popup, "search panel");
        Snapshot((FrameworkElement)popup.Content,"shell-search");
        query.Text = "设置";
        popup.UpdateLayout();
        query.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(popup), Environment.TickCount, Key.Enter)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        home.UpdateLayout();
        Check(!popup.IsVisible && Shows("桌面外观") && Action(home, "返回用量")?.IsKeyboardFocused == true,
            "exact Settings command opens local appearance with keyboard return focus");

        CheckBox Motion() => Find<CheckBox>(home).Single(t => t.IsVisible && AutomationProperties.GetName(t) == "减少动效");
        Click("浅色");
        var day = home.Background;
        Click("深色");
        Check(home.Background != day && Action(home, "深色")?.IsKeyboardFocused == true, "dark palette with keyboard focus retained");
        Motion().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        home.UpdateLayout();
        Check(Motion().IsChecked == true && Motion().IsKeyboardFocused, "reduced motion selected without moving focus");
        home.Close();
        Check(await Finish(Launch(folder, false, "--shell-reopen")) == 0, "isolated process reopened without workspace services");
        home = openHome();
        home.Activate();
        Click("设置");
        Check(home.Background != day && Shows("当前主题 · 深色") && Motion().IsChecked == true,
            "desktop restores the theme and motion choice from the isolated workspace");
        static byte[] Pixels(FrameworkElement surface)
        {
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)surface.ActualWidth,
                (int)surface.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(surface);
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            return pixels;
        }
        foreach (string theme in new[] { "深色", "浅色" })
        {
            Click(theme);
            foreach (int width in new[] { 780, 1220 })
            {
                home.Width = width;
                home.Height = 740;
                home.UpdateLayout();
                // Let activation, layout and the keyboard focus adorner settle before frame one.
                await home.Dispatcher.InvokeAsync(() => home.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ContextIdle);
                var surface = (FrameworkElement)home.Content;
                var focused = Keyboard.FocusedElement;
                var frame = Pixels(surface);
                await Task.Delay(180);
                var after = Pixels(surface);
                bool still = frame.SequenceEqual(after);
                if (!still && frame.Length == after.Length)
                {
                    int stride = (int)surface.ActualWidth;
                    int x0 = stride, x1 = 0, y0 = frame.Length, y1 = 0, changed = 0;
                    for (int i = 0; i < frame.Length; i += 4)
                    {
                        if (frame.AsSpan(i, 4).SequenceEqual(after.AsSpan(i, 4))) continue;
                        int x = i / 4 % stride, y = i / 4 / stride;
                        x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                        y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                        changed++;
                    }
                    Console.WriteLine($"changed {changed} pixels at {x0},{y0} to {x1},{y1}, focus changed {focused != Keyboard.FocusedElement}");
                }
                Check(still, $"reduced motion keeps the settings surface still at {theme} {width}");
                Check(Shows("搜索") && Action(home, "搜索") is { ActualWidth: <= 90 } search &&
                    AutomationProperties.GetAcceleratorKey(search) == "Ctrl+K" &&
                    AutomationProperties.GetAcceleratorKey(Action(home, "刷新")!) == "F5" &&
                    AutomationProperties.GetAcceleratorKey(Action(home, "快捷面板")!) == "Ctrl+Shift+M",
                    "compact search and nonvisual accelerator metadata");
                Snapshot(surface, $"shell-{theme}-{width}");
                foreach (var scale in new[] { 1.25, 1.5 })
                {
                    var frameAtScale = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(surface.ActualWidth * scale),
                        (int)(surface.ActualHeight * scale), 96 * scale, 96 * scale, System.Windows.Media.PixelFormats.Pbgra32);
                    frameAtScale.Render(surface);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(frameAtScale));
                    using var file = File.Create($".build/shell-{theme}-{width}-{scale * 100}.png");
                    png.Save(file);
                }
            }
        }
        home.Close();
        home = openHome();
        home.Activate();
        Click("设置");
        Check(Shows("当前主题 · 浅色") && Motion().IsChecked == true, "light theme also survives reopen");

        var preferences = Path.Combine(folder, "Mobius", "Private", "appearance.dat");
        using (File.Open(preferences, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Click("深色");
            Check(Shows("当前主题 · 浅色") && Shows("外观未保存，请检查本机存储权限后重试。"),
                "failed save keeps the active palette and offers retry");
        }
        Click("深色");
        Check(Shows("当前主题 · 深色"), "retry succeeds after the storage lock is released");
        Click("浅色");
        Click("返回首页");
        const string marker = "合成资料甲";
        var longName = marker + string.Concat(Enumerable.Repeat("年度计划与多项目资源调度", 4));
        Desk.Save(Path.Combine(folder, "Mobius", "Private", "scenes.dat"),
            new[] { new Scene(longName, "", DateTimeOffset.UnixEpoch, new(new(), [], [], "")) });
        home.Width = 780;
        Click("项目");
        Click("场景工作台");
        Check(Shows(longName) && !PrivateSurface(home, marker), "long synthetic scene visible at narrow width");
        Snapshot((FrameworkElement)home.Content, "shell-long");
        Exception? modalFailure = null;
        bool visited = false;
        _ = home.Dispatcher.BeginInvoke(new Action(() => {
            var modal = home.OwnedWindows.OfType<Window>().FirstOrDefault(w => w.IsVisible);
            if (modal == null) return;
            try
            {
                visited = true;
                modal.UpdateLayout();
                Check(Find<TextBox>(modal).Any(box => box.Text == longName), "modal includes the synthetic scene before privacy");
                Snapshot((FrameworkElement)modal.Content, "shell-modal");
                CheckOutline(modal,"review dialog");
                CheckNoKeyHints(modal, "review dialog");
                Click("隐私模式", modal);
                Check(!modal.IsVisible && PrivateSurface(home, marker) && Action(home, "删除") == null,
                    "privacy removes the modal and masks the owner immediately");
            }
            catch (Exception ex) { modalFailure = ex; }
            finally { if (modal.IsVisible) modal.Close(); }
        }));
        Click("删除");
        if (modalFailure != null) throw modalFailure;
        Check(visited, "scene deletion was reviewed");
        Click("退出隐私模式");
        Check(Shows(longName), "private review was cancelled without deleting the scene");
        home.data.Items = [new("技能", marker, "Codex")];
        Window SearchFor(string term)
        {
            Click("搜索");
            var panel = Application.Current.Windows.OfType<Window>().Single(w => w.IsVisible && w != home);
            panel.UpdateLayout();
            var box = Find<TextBox>(panel).Single(t => t.IsVisible);
            box.Text = term;
            panel.UpdateLayout();
            return panel;
        }
        popup = SearchFor(marker);
        Click("资源 1", popup);
        Check(!PrivateSurface(home, marker), "resource query and name visible before privacy");
        popup = SearchFor(marker);
        Click("隐私模式", popup);
        popup.UpdateLayout();
        Check(PrivateSurface(home, marker) && Find<TextBox>(popup).All(t => t.Text.Length == 0) &&
            Find<FrameworkElement>(popup).All(c => !AutomationProperties.GetName(c).Contains(marker)),
            "privacy scrubs active page, search, tips and accessible names");
        popup.Close();
        Click("设置");
        Click("深色");
        Click("返回资源库");
        Check(PrivateSurface(home, marker), "theme and return keep the page private");
        Click("退出隐私模式");
        Check(!PrivateSurface(home, marker) && Find<TextBox>(home).All(t => t.Text.Length == 0),
            "leaving privacy restores results without replaying a private search");
        home.data.Stats = new(6, 0, 0, 0, 0, [], [new("临时模型甲", 5), new("临时模型乙", 1)], []);
        var sampleTime = new DateTime(2026, 4, 2, 16, 30, 0, DateTimeKind.Local);
        home.WalletNow = () => sampleTime;
        var config = Directory.CreateDirectory(WorkspaceImport.Current).FullName;
        File.WriteAllText(Path.Combine(config, "settings.json"), "{}");
        File.WriteAllLines(Path.Combine(config, "usage.jsonl"), Enumerable.Range(1, 6).Select(i =>
            System.Text.Json.JsonSerializer.Serialize(new { t = sampleTime.AddMinutes(-i), provider = "local",
                model = i <= 5 ? "临时模型甲" : "临时模型乙", status = 200, @in = 4, @out = 2 })));
        Task WaitForModel() => Until(home, () => Shows("今天 · 请求 5 次 · 30 Token"), "selected usage snapshot did not load");
        popup = SearchFor("临时模型甲");
        Click("模型 1", popup);
        await WaitForModel();
        Check(Shows("所选模型 · 临时模型甲"), "usage filter is active before opening settings");
        Click("设置");
        Click("关于 Mobius");
        CheckNoKeyHints(home, "about");
        Check(Shows("工作区") && Shows("搜索功能和资源"), "about opens offline");
        Click("桌面外观");
        Click("返回用量");
        await WaitForModel();
        Check(Shows("所选模型 · 临时模型甲"), "settings and about preserve the original usage filter");
        home.Width = 780;
        home.UpdateLayout();
        Click("展开或收起侧栏");
        Check(Shows("官方订阅") && Action(home, "展开或收起侧栏")?.IsKeyboardFocused == true,
            "narrow rail temporarily expands and keeps keyboard focus");
        Click("设置");
        Check(!Shows("官方订阅"), "narrow rail automatically folds after navigation");
        home.data.Port = 65535;
        home.data.Time = new DateTime(2026, 4, 2, 16, 30, 0);
        home.Width = 1220;
        home.Render();
        home.UpdateLayout();
        foreach (string label in new[] { "Mobius", "网关 127.0.0.1:65535" })
        {
            var text = Find<TextBlock>(home).Single(t => t.IsVisible && t.Text.Trim() == label && t.TranslatePoint(new Point(), home).X < 180);
            var end = text.TranslatePoint(new Point(text.ActualWidth, 0), home).X;
            Check(end < 178 && text.ActualWidth + 1 >= text.DesiredSize.Width && text.ActualHeight < 32,
                $"complete single-line sidebar label {label} at {end:F1}");
        }
        Snapshot((FrameworkElement)home.Content, "shell-gateway");
    }
}
