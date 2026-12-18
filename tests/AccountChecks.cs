using Mobius;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    // Scripted official client boundary. No real browser, gateway or user account.
    static int AccountClient(string lab)
    {
        if(Path.GetFileName(Environment.ProcessPath)=="claude.exe" && Environment.GetCommandLineArgs() is [_,"auth",var command])
        {
            File.AppendAllLines(Path.Combine(lab,"events"),["claude "+command]);
            switch(command)
            {
                case "login":return 0;
                case "status":
                    bool active=!File.Exists(Path.Combine(lab,"claude-out"));
                    string email=Environment.GetEnvironmentVariable("MOBIUS_LOGIN_MODE")=="changed"?"other@example.invalid":"writer@example.invalid";
                    Console.WriteLine(JsonSerializer.Serialize(new {loggedIn=active,authMethod=active?"claude.ai":"none",email,subscriptionType="max"}));
                    return active?0:1;
                case "logout":File.WriteAllText(Path.Combine(lab,"claude-out"),"OK");return 0;
            }
        }
        if(Path.GetFileName(Environment.ProcessPath)=="claude.exe")
        {
            var args=Environment.GetCommandLineArgs()[1..];
            if(args is ["--version" or "--help"])return ClaudeFixture(Path.Combine(lab,"events"),args);
            File.AppendAllLines(Path.Combine(lab,"events"),["claude launch"]);
        }
        if(Environment.GetCommandLineArgs().Length==1)
        {
            File.WriteAllText(Path.Combine(lab,"started"),"OK");
            return 0;
        }
        if(Environment.GetCommandLineArgs() is not [_,"app-server"])return 2;
        Console.Error.WriteLine("fixture@example.invalid fixture-key");
        string mode=Environment.GetEnvironmentVariable("MOBIUS_LOGIN_MODE")??"default";
        while(Console.ReadLine() is {} line)
        {
            using var doc=JsonDocument.Parse(line);
            var request=doc.RootElement;
            string method=request.GetProperty("method").GetString()!;
            File.AppendAllLines(Path.Combine(lab,"events"),[method]);
            if(method=="initialized")continue;
            int id=request.GetProperty("id").GetInt32();
            void Reply(object result)=>Console.WriteLine(JsonSerializer.Serialize(new {id,result}));
            switch(method)
            {
                case "initialize": Reply(new {userAgent="fixture"});break;
                case "thread/read":
                    var parameters=request.GetProperty("params");
                    var thread=JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(lab,"thread.json")));
                    if(parameters.GetProperty("includeTurns").GetBoolean() ||
                        parameters.GetProperty("threadId").GetString()!=thread.GetProperty("id").GetString())return 6;
                    Reply(new {thread});
                    break;
                case "account/login/start":
                    if(request.GetProperty("params").GetProperty("type").GetString()!="chatgpt")return 3;
                    Reply(new {type="chatgpt",loginId=mode=="pending"?"first":"sample",authUrl="https://auth.openai.com/fixture"});
                    if(mode=="pending")break;
                    Console.WriteLine("""{"method":"account/login/completed","params":{"loginId":"first","success":false}}""");
                    Console.WriteLine("""{"method":"account/login/completed","params":{"loginId":"sample","success":true}}""");
                    Console.WriteLine("""{"method":"account/login/completed","params":{"loginId":"first","success":true}}""");
                    Console.WriteLine("""{"method":"account/login/completed","params":{"loginId":"sample","success":true}}""");
                    break;
                case "account/login/cancel":
                    if(request.GetProperty("params").GetProperty("loginId").GetString()!="first")return 5;
                    File.WriteAllText(Path.Combine(lab,"cancelled"),"OK");
                    return 0;
                case "account/logout":
                    File.WriteAllText(Path.Combine(lab,"signed-out"),"OK");
                    Reply(new {});
                    break;
                case "account/read":
                    if(mode=="pause-account")
                    {
                        File.WriteAllText(Path.Combine(lab,"account-started"),"ok");
                        Thread.Sleep(5000);
                    }
                    if(mode=="pause-help")
                    {
                        if(File.Exists(Path.Combine(lab,"switched")))mode="third";
                        else File.WriteAllText(Path.Combine(lab,"initial-login"),"ok");
                    }
                    if(File.Exists(Path.Combine(lab,"signed-out")))
                    {
                        Reply(new {account=(string?)null});
                        break;
                    }
                    Reply(new {account=new {type=mode=="foreign"?"apiKey":"chatgpt",email=mode=="platform"?null:mode=="third"?"other@example.invalid":"fixture@example.invalid",planType="plus"}});
                    break;
                default:return 4;
            }
        }
        return 0;
    }

    static async Task AccountFlow(string folder,Shell home,Func<Shell> openHome)
    {
        var bin=Directory.CreateDirectory(Path.Combine(folder,"fixture")).FullName;
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll","MobiusChecks.exe"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name.EndsWith(".exe")?"codex.exe":name));
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_ACCOUNT_FIXTURE",bin);
        Button? Action(string label)=>Find<Button>(home).FirstOrDefault(b=>b.Content as string==label && b.IsVisible && b.IsEnabled);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<130;i++)
            {
                home.UpdateLayout();
                if(done())return;
                await Task.Delay(25);
            }
            throw new Exception(reason);
        }
        async Task Click(string label)
        {
            await Wait(()=>Action(label)!=null,"missing account action: "+label);
            Action(label)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        var pages=new List<Uri>();
        home.LaunchLoginPage=pages.Add;
        await Click("添加项目");
        var root=Directory.CreateDirectory(Path.Combine(folder,"checkout")).FullName;
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Click("项目账号");
        Check(Shows("OpenAI") && !File.Exists(Path.Combine(bin,"events")),"authorization preview before external client use");
        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        var before=File.ReadAllBytes(index);
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","pending");
        await Click("官方授权");
        await Wait(()=>pages.Count==1,"browser not requested");
        await Click("取消授权");
        await Wait(()=>File.Exists(Path.Combine(bin,"cancelled")),"missing official cancellation");
        await Wait(()=>Shows("已取消"),"missing cancellation feedback");
        Check(before.SequenceEqual(File.ReadAllBytes(index)),"cancelled first attempt leaves binding unchanged");
        home.LoginTimeout=TimeSpan.FromSeconds(1);
        await Click("官方授权");
        await Wait(()=>Shows("超时"),"timeout feedback missing");
        Check(before.SequenceEqual(File.ReadAllBytes(index)),"timeout keeps original project");
        home.LoginTimeout=TimeSpan.FromMinutes(5);
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","foreign");
        await Click("官方授权");
        await Wait(()=>Shows("授权未完成"),"accepted an unrelated login");
        Check(Action("确认绑定")==null,"foreign authorization rejected");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","platform");
        await Click("官方授权");
        await Wait(()=>Shows("平台已授权，账号待确认"),"platform-only identity incorrectly verified");
        Check(Action("确认绑定")==null && Shows("待验证"),"platform-only approval remains pending");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","second");
        pages.Clear();
        await Click("官方授权");
        await Wait(()=>Action("确认绑定")!=null,"no confirmation after login");
        Check(pages.Single().Host=="auth.openai.com" && Shows(root) && Shows("plus") && !Shows("@example.invalid") && File.ReadAllLines(Path.Combine(bin,"events")).Count(x=>x=="account/read")==3,"simulated ChatGPT login returns to original project with plan and masked identity");
        TextBox Alias()=>Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly);
        await Wait(()=>Find<TextBox>(home).Any(t=>t.IsVisible && !t.IsReadOnly),"missing local alias");
        Alias().Text="测试乙";
        var confirm=Action("确认绑定")!;
        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Wait(()=>Shows("期望账号 · 测试乙") && Action("继续项目")!=null,"alias not saved");
        var saved=File.ReadAllBytes(index);
        Check(!saved.SequenceEqual(before) && !System.Text.Encoding.UTF8.GetString(saved).Contains("测试乙"),"binding persisted privately");
        home.Close();
        home=openHome();
        home.LaunchLoginPage=pages.Add;
        Check(Shows("期望账号 · 测试乙") && Shows(root) && Shows("待验证"),"only second alias survives restart, current session remains unverified");
        await Click("数据权限");
        await Click("预览诊断");
        Check(Shows("账号核对 · 已确认") && !Shows("测试乙") && !Shows("@example.invalid") && !Shows("fixture-key"),"diagnostics report only a redacted result");
        await Click("取消");
        await Click("返回项目");
        await Click("隐藏项目");
        Check(!Shows("测试乙") && Action("项目账号")==null,"privacy masks account");
        await Click("显示项目");
        var moved=root+"-moved";
        Directory.Move(root,moved);
        var beforeMove=File.ReadAllLines(Path.Combine(bin,"events"));
        await Click("继续项目");
        await Wait(()=>Action("重新定位")!=null,"moved directory not blocked");
        Check(beforeMove.SequenceEqual(File.ReadAllLines(Path.Combine(bin,"events"))),"directory mismatch blocks account check before contacting client");
        Directory.Move(moved,root);
        home.Close();
        home=openHome();
        home.LaunchLoginPage=pages.Add;
        Check(Shows("上次启动检查未完成 · 项目目录"),"directory blocker is recorded before reading the environment");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","pause-help");
        await Click("继续项目");
        await Wait(()=>File.Exists(Path.Combine(bin,"help-started")) && File.Exists(Path.Combine(bin,"initial-login")),"login and help probe missing");
        File.WriteAllText(Path.Combine(bin,"switched"),"ok");
        await Wait(()=>Shows("与期望不符") || File.Exists(Path.Combine(bin,"started")),"account recheck missing");
        Check(Shows("与期望不符") && !File.Exists(Path.Combine(bin,"started")) && saved.SequenceEqual(File.ReadAllBytes(index)),
            "plain launch rejects login switched during help probe before opening or writing");
        await Click("收起账号");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","third");
        await Click("继续项目");
        await Wait(()=>Shows("与期望不符") && Action("官方授权")!=null,"continue allowed wrong account");
        Check(!File.Exists(Path.Combine(bin,"started")),"continue blocks a mismatched client account");
        await Click("官方授权");
        await Wait(()=>Action("确认绑定")!=null,"second account not offered");
        Alias().Text="测试丙";
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","second");
        await Click("确认绑定");
        await Wait(()=>Shows("登录已变化"),"confirmation accepted stale identity");
        Check(saved.SequenceEqual(File.ReadAllBytes(index)),"external login switch invalidates preview");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","third");
        await Click("官方授权");
        await Wait(()=>Action("确认绑定")!=null,"second login could not retry");
        Alias().Text="测试丙";
        await Click("确认绑定");
        await Wait(()=>Shows("期望账号 · 测试丙"),"second account binding failed");
        await Click("项目账号");
        Check(Shows("测试乙") && Shows("测试丙"),"same-platform identities have distinct aliases");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=780;
            home.SetTheme(dark);
            home.UpdateLayout();
            foreach(var text in Find<TextBlock>(home).Where(t=>t.Text.Contains(folder)))
                text.Text=text.Text.Replace(folder,"临时测试区");
            Snapshot((FrameworkElement)home.Content,$"account-{width}-{(dark?"dark":"light")}");
        }
        await Click("收起账号");
        await Click("隐藏项目");
        await Click("继续项目");
        await Wait(()=>File.Exists(Path.Combine(bin,"started")) && Shows("已打开"),"matching official account did not resume original project");
        Check(!Shows("测试丙") && !Shows(root),"anonymous continue verifies binding without disclosing identity");
        await Click("显示项目");
        await Click("项目账号");
        await Click("设为期望");
        await Wait(()=>Shows("期望账号 · 测试乙"),"unable to select former account");
        await Click("项目账号");
        await Click("核对登录");
        await Wait(()=>Shows("与期望不符") && Shows("测试丙"),"mismatch not reported");
        await Click("退出登录");
        await Wait(()=>Shows("影响") && Shows("测试丙"),"missing shared logout scope");
        await Click("取消退出");
        Check(!File.ReadAllLines(Path.Combine(bin,"events")).Contains("account/logout"),"cancel shared logout has no effect");
        await Click("退出登录");
        await Click("确认退出");
        await Wait(()=>Shows("已退出登录"),"logout unverified");
        home.Close();
        home=openHome();
        home.LaunchLoginPage=pages.Add;
        await Click("项目账号");
        Check(Shows("测试乙") && !Shows("测试丙"),"logout revokes actual binding, preserves other account");
        await Click("解除绑定");
        await Click("确认解除");
        Check(Shows("期望账号 · 未设置"),"unlink without shared login change");
        File.Copy(Path.Combine(bin,"codex.exe"),Path.Combine(bin,"claude.exe"));
        await Click("添加项目");
        await Click("Claude Code");
        Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=root;
        await Click("保存项目");
        await Wait(()=>Shows("Claude Code") && Action("继续项目")!=null,"Claude project not saved");
        home.Close();
        home=openHome();
        home.LaunchLoginPage=pages.Add;
        await Click("项目账号");
        Check(Shows("Anthropic") && !Shows("OpenAI ·"),"Claude project targets Anthropic login");
        await Click("官方授权");
        await Wait(()=>Action("确认绑定")!=null,"Claude subscription not confirmed");
        Check(Shows("max") && !Shows("@example.invalid"),"Claude CLI login and auth status display subscription plan");
        Alias().Text="测试作者";
        await Click("确认绑定");
        await Wait(()=>Shows("期望账号 · 测试作者"),"Claude alias missing");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","changed");
        await Click("新建会话");
        await Click("确认新建");
        await Wait(()=>Shows("与期望不符") && Action("收起账号")!=null,"new Claude session skipped expected account");
        Check(Shows("期望账号 · 测试作者") && !File.ReadAllLines(Path.Combine(bin,"events")).Contains("claude launch"),
            "new Claude session blocked when login differs from bound account");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","default");
        await Click("收起账号");
        await Click("项目账号");
        await Click("核对登录");
        await Click("退出登录");
        await Click("确认退出");
        await Wait(()=>Shows("已退出登录"),"Claude logout not verified");
        Check(!Shows("测试作者") && File.ReadAllLines(Path.Combine(bin,"events")).Contains("claude logout"),"Claude CLI logout and readback remove binding");
        await Click("收起账号");
        await Click("切换项目");
        await Click("选用");
        await Wait(()=>Shows("Codex") && Action("项目账号")!=null,"Codex fixture missing");
        File.Delete(Path.Combine(bin,"signed-out"));
        await Click("项目账号");
        await Click("核对登录");
        await Wait(()=>Action("确认绑定")!=null,"Codex login missing");
        Alias().Text="测试甲";
        await Click("确认绑定");
        await Wait(()=>Shows("期望账号 · 测试甲"),"Codex fixture binding missing");
        Environment.SetEnvironmentVariable("MOBIUS_LOGIN_MODE","pause-account");
        await Click("继续项目");
        await Wait(()=>File.Exists(Path.Combine(bin,"account-started")),"delayed account check missing");
        await Click("取消授权");
        await Wait(()=>Shows("已取消授权") && Action("收起账号")!=null,"launch account check was not cancelled");
        await Click("收起账号");
        await Click("切换项目");
        await Click("选用");
        await Wait(()=>Shows("Claude Code") && Action("继续项目")!=null,"Claude fixture missing");
        Environment.SetEnvironmentVariable("PATH",folder);
        await Click("继续项目");
        await Wait(()=>Shows("未找到 Claude Code"),"missing Claude client not detected");
        home.Close();
        home=openHome();
        Check(Shows("上次启动检查未完成") && !Shows("上次启动检查已取消"),"prior project cancellation cannot label a missing client as cancelled");
        Environment.SetEnvironmentVariable("PATH",bin);
        await Click("切换项目");
        await Click("选用");
        await Wait(()=>Shows("上次启动检查已取消 · 用户取消账号核对"),"account cancellation reason missing");
        home.LoginTimeout=TimeSpan.FromMilliseconds(500);
        await Click("继续项目");
        await Wait(()=>Shows("授权超时") && Action("收起账号")!=null,"account timeout did not end the check");
        home.Close();
        home=openHome();
        Check(Shows("上次启动检查未完成 · 授权超时") && !Shows("上次启动检查已取消"),"login deadline is distinct from user cancellation");
    }
}
