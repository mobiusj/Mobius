using Mobius;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Net;
using System.Net.Sockets;

partial class Checks
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out int pid);

    static async Task NetworkFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string label)=>Find<Button>(home).FirstOrDefault(b=>b.Content as string==label && b.IsVisible && b.IsEnabled);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> done,string reason)
        {
            for(int i=0;i<260;i++)
            {
                home.UpdateLayout();
                if(done())return;
                await Task.Delay(20);
            }
            throw new Exception(reason);
        }
        async Task Click(string label)
        {
            await Wait(()=>Action(label)!=null,"missing action: "+label);
            Action(label)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        var project=home.Projects.Bind(ProjectDirectory.Inspect(Directory.CreateDirectory(Path.Combine(folder,"demo")).FullName));
        home.Render();
        await Click("线路比较");
        Check(Shows("本地代理服务") && Action("线路订阅")!=null,"offline project can open line setup");
        using var site=new TcpListener(IPAddress.Loopback,0);
        site.Start();
        using(var free=new TcpListener(IPAddress.Loopback,0))
        {
            free.Start();
            LocalNetwork.Port=((IPEndPoint)free.LocalEndpoint).Port;
        }
        LocalNetwork.Unified=false;
        string input=Path.Combine(folder,"lines.yaml");
        File.WriteAllText(input,"""
            mode: rule
            proxies:
              - {name: Static, type: direct}
            proxy-groups:
              - name: Lab
                type: select
                proxies: [REJECT, DIRECT]
              - name: Other
                type: select
                proxies: [DIRECT, REJECT]
              - name: StaticLab
                type: select
                proxies: [Static]
            rules: ["MATCH,Lab"]
            """);
        try
        {
            await Task.Run(()=>SubscriptionFile.Import(input));
            using var core=Clash.Connect();
            var initial=(await core.Read()).Groups.Single(g=>g.Name=="Lab").Current;
            await Click("刷新线路");
            await Wait(()=>Action("测所选节点")!=null,"online services unavailable");
            if(Action("返回项目")==null)throw new Exception("missing project-linked service comparison and consent controls");
            await Click("测所选节点");
            Check(Shows("主动测试") && Shows("外部发送") && Action("数据权限")!=null && !site.Pending(),
                "missing project consent offers permissions and sends nothing");
            await Click("数据权限");
            await Click("允许主动测试");
            await Click("确认允许");
            await Click("返回项目");
            await Click("线路比较");
            await Click("测全部节点");
            Check(Shows("外部发送") && Action("确认测速")==null,"active testing alone grants no external send");
            home.Projects.SetPermission(project,ProjectPermission.ExternalSend,true);
            await Click("测全部节点");
            Check(Shows("https://chatgpt.com/") && Shows("HEAD") && Shows("2 个节点") && Shows("额度"),
                "preview discloses site, method, batch and cost");
            var stale=Action("确认测速")!;
            await Click("取消");
            stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Click("测所选节点");
            home.Projects.SetPermission(project,ProjectPermission.ActiveTest,false);
            await Click("确认测速");
            Check(Shows("主动测试"),"revocation prevents sending");
            Check(!site.Pending() && (await core.Read()).Groups.Single(g=>g.Name=="Lab").Current==initial,
                "cancel, stale confirmation and revocation preserve selection");
            home.Projects.SetPermission(project,ProjectPermission.ActiveTest,true);
            home.ServiceTestPort=((IPEndPoint)site.LocalEndpoint).Port;
            ComboBox Picker(string name)=>Find<ComboBox>(home).Single(c=>c.IsVisible && c.Items.Contains(name));
            Picker("Lab").SelectedItem="Lab";
            Picker("DIRECT").SelectedItem="DIRECT";
            async Task<TcpClient> Receive(string target)
            {
                var client=await site.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
                using var reader=new StreamReader(client.GetStream(),leaveOpen:true);
                var line=await reader.ReadLineAsync();
                var fields=new List<string>();
                while(await reader.ReadLineAsync() is {Length:>0} field)fields.Add(field.Split(':')[0]);
                Check(line=="HEAD /"+target+" HTTP/1.1" && fields.All(name=>name is "Host" or "User-Agent" or "Connection"),
                    "one empty HEAD reached only the chosen loopback service");
                return client;
            }
            async Task Send(TcpClient client,int status)=>await client.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status} Test\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"));
            async Task Start(string label="测所选节点")
            {
                await Click(label);
                await Click("确认测速");
            }
            await Start();
            if(Action("停止测速")==null)throw new Exception("missing cancellation during in-flight HEAD");
            using(var client=await Receive("ChatGPT"))await Send(client,403);
            await Wait(()=>Shows("平台拒绝") && Shows("样本 1"),"missing refusal sample");
            Check(Shows("可达") && Shows("账号权限、额度和服务资格待验证") && Shows("失败率 100%") && !site.Pending(),
                "refused public page does not imply account state");
            await Start("测全部节点");
            using(var client=await Receive("ChatGPT"))await Send(client,204);
            await Wait(()=>Shows("不可达") && Shows("样本 2") && Shows("失败率 50%"),"batch failure accounting");
            var after=await core.Read();
            Check(after.Groups.Single(g=>g.Name=="Lab").Current==initial && after.Nodes["DIRECT"].Delay==null && after.Nodes["REJECT"].Delay==null,
                "batch preserves selected node and live health checks");
            async Task Sample(int wait,int status)
            {
                await Start();
                using var client=await Receive("ChatGPT");
                if(status!=0)
                {
                    await Task.Delay(wait);
                    await Send(client,status);
                }
                await Wait(()=>Shows("完成 1/1"),"missing completion");
            }
            await Sample(70,200);
            await Sample(220,200);
            await Sample(400,200);
            await Sample(0,0);
            Check(Shows("超时") && Shows("样本 5") && Shows("失败率 20%") && Shows("中位延迟") && Shows("最近采样"),
                "only five samples survive; timeout counts and old refusal drops");
            var median=Find<TextBlock>(home).Single(t=>t.IsVisible && t.Text.Contains("中位延迟") && t.Text.Contains(" ms")).Text;
            var value=double.Parse(median.Split("中位延迟 ")[1].Split(' ')[0]);
            Check(value is >=135 and <=210,"median of four valid latencies averages the central pair");
            Picker("ChatGPT").SelectedItem="Claude";
            Check(Shows("暂无样本") && !Shows("样本 5"),"same node has separate service history");
            home.Close();
            home=openHome();
            home.ServiceTestPort=((IPEndPoint)site.LocalEndpoint).Port;
            await Task.Run(()=>LocalNetwork.Start(LocalNetwork.Profile));
            using var reopened=Clash.Connect();
            home.data.Network=await reopened.Read();
            await Click("线路比较");
            Picker("Lab").SelectedItem="Lab";
            Check(Shows("样本 5") && Shows("失败率 20%"),"project retains statistics across desktop restart");
            foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
            {
                home.Width=width;
                home.Height=820;
                home.SetTheme(dark);
                home.UpdateLayout();
                Picker("Lab").SelectedItem="Lab";
                Snapshot((FrameworkElement)home.Content,$"network-{width}-{(dark?"dark":"light")}");
            }
            var index=Path.Combine(folder,"Mobius","Private","projects.dat");
            var before=File.ReadAllBytes(index);
            Picker("DIRECT").SelectedItem="DIRECT";
            await Start();
            using(var delayed=await Receive("ChatGPT"))
            {
                await Click("停止测速");
                await Wait(()=>Shows("已取消") && Action("测所选节点")!=null,"cancel did not complete");
            }
            await Start();
            using(var delayed=await Receive("ChatGPT"))
            {
                Picker("Lab").SelectedItem="Other";
                try {await Send(delayed,200);}catch(IOException) { }
                await Wait(()=>Action("测所选节点")!=null,"switching group did not cancel");
            }
            Check(before.SequenceEqual(File.ReadAllBytes(index)) && (await reopened.Read()).Groups.Single(g=>g.Name=="Lab").Current==initial,
                "cancelled and late group replies preserve project and live route");
            Picker("Lab").SelectedItem="Lab";
            Picker("DIRECT").SelectedItem="DIRECT";
            await Start();
            using(var delayed=await Receive("ChatGPT"))
            {
                await Task.Run(()=>SubscriptionFile.Import(input));
                try {await Send(delayed,403);}catch(IOException) { }
                await Wait(()=>Action("测所选节点")!=null,"old batch never finished");
            }
            await Click("刷新线路");
            await Wait(()=>Shows("暂无样本"),"old response contaminated new subscription");
            Check(before.SequenceEqual(File.ReadAllBytes(index)) && !Directory.EnumerateDirectories(LocalNetwork.Folder,"probe-*").Any(),
                "same node after subscription change has no stale sample or leftover session");
            using var active=Clash.Connect();
            async Task<string> Current()=>(await active.Read()).Groups.Single(g=>g.Name=="Lab").Current;
            var original=await Current();
            var desired=original=="DIRECT"?"REJECT":"DIRECT";
            void Choose()
            {
                Picker("Lab").SelectedItem="Lab";
                Picker("DIRECT").SelectedItem=desired;
                home.UpdateLayout();
            }
            Choose();
            if(Action("预览切换")==null)throw new Exception("missing route change preview");
            var settings=new ProxyLease.Settings(3,"127.0.0.1:11223","");
            home.ServiceTestProxy=new ProxyLease(folder,()=>settings,_=>throw new Exception("unexpected system write"));
            home.data.Network=home.data.Network! with {Tun=true};
            home.Render();
            home.UpdateLayout();
            Choose();
            await Click("预览切换");
            Check(Shows("其他系统代理") && Shows("TUN 已开启") && Shows("冲突") && Shows("应用") && Shows(original+" → "+desired),
                "manual preview shows shared impact, TUN and conflicting owner");
            var cancelled=Action("确认切换")!;
            await Click("取消");
            cancelled.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(await Current()==original,"stale switch after cancel ignored");
            await Click("预览切换");
            await Click("确认切换");
            await Wait(()=>Shows("已变更") && home.data.Network?.Tun==false && Action("预览切换")!=null,"changed TUN not detected");
            Check(await Current()==original,"TUN mismatch prevents commit");
            Choose();
            await Click("预览切换");
            settings=new(1,"","");
            var beforeChange=home.data.Network;
            await Click("确认切换");
            await Wait(()=>Shows("已变更") && !ReferenceEquals(beforeChange,home.data.Network) && Action("预览切换")!=null,"changed system proxy not detected");
            Check(await Current()==original,"external proxy takeover preserves selector");
            Choose();
            await Click("预览切换");
            var confirm=Action("确认切换")!;
            await Click("确认切换");
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Wait(()=>Shows("已回读") && Shows("当前节点 · "+desired),"missing applied selection");
            Check(await Current()==desired && settings.Flags==1 && !site.Pending(),"explicit switch read back, no proxy writes or follow-up probes");
            Picker("Lab").SelectedItem="StaticLab";
            await Sample(30,204);
            Check(Shows("Static · 可达") && (await active.Read()).Nodes["Static"].Delay==null,"named static node tested outside the active controller");
            await Click("测所选节点");
            File.AppendAllText(LocalNetwork.Profile,"\n# simulated external edit\n");
            await Click("确认测速");
            await Wait(()=>Shows("已变更") || site.Pending(),"missing profile change feedback");
            Check(!site.Pending() && Shows("已变更"),"edited live profile rejects stale target before outgoing HEAD");
            var diagnostic=home.Projects.Diagnostics(project);
            Check(diagnostic.Routes.Count==3 && diagnostic.Routes.Keys.All(k=>k.Length==64) &&
                !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(index)).Contains("Routes"),"project route storage is encrypted");
            Check(!LocalNetwork.Events().Any(e=>e.Title.Contains("ChatGPT") || e.Title.Contains(folder)),"ordinary logs omit test target and path");
            Check(!LocalNetwork.Events().Any(e=>e.Title.Contains("StaticLab")),"ordinary logs omit route group");
            home.Projects.UpdateDiagnostics(project,log=> {
                var sample=log.Routes.Values.Single(samples=>samples.Count==5);
                sample[0]=sample[0] with {At=DateTimeOffset.UtcNow.AddDays(-10)};
            });
            await Click("数据权限");
            await Click("缩短为 7 天");
            await Click("确认缩短");
            Check(home.Projects.Diagnostics(project).Routes.Values.Max(samples=>samples.Count)==4,"shorter retention expires old route samples");
            await Click("清除诊断");
            await Click("确认清除");
            Check(home.Projects.Diagnostics(project).Routes.Count==0,"clear diagnostics removes route samples across subscriptions");
            await Click("返回项目");
            home.page="Clash";
            home.Render();
            home.UpdateLayout();
            Picker("Lab").SelectedItem="Lab";
            home.UpdateLayout();
            var livePicker=Find<ComboBox>(home).Single(c=>c.SelectedValue as string==desired);
            livePicker.SelectedValue=original;
            home.UpdateLayout();
            Check(Action("确认切换")!=null && await Current()==desired,"dashboard also previews changes before touching the selector");
            await Click("取消");
            Check(livePicker.SelectedValue as string==desired && await Current()==desired,"cancel restores live dashboard selection");
            var popup=new Window {ShowInTaskbar=false,ShowActivated=false,Width=440,Height=520,
                Left=-10000,Top=-10000,WindowStartupLocation=WindowStartupLocation.Manual};
            try
            {
                popup.Content=home.CreatePanel(popup,home.data);
                popup.Show();
                popup.UpdateLayout();
                void PanelClick(string label)=>Find<Button>(popup).First(b=>b.Content as string==label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                PanelClick("Clash");
                popup.UpdateLayout();
                var picker=Find<ComboBox>(popup).First(c=>c.SelectedValue as string==desired);
                picker.SelectedValue=original;
                popup.UpdateLayout();
                PanelClick("取消");
                Check(picker.SelectedValue as string==desired && await Current()==desired,"quick panel cancellation restores active selection");
            }
            finally {popup.Close();}

            await Task.Run(()=>SubscriptionFile.Import(input));
            using var running=Clash.Connect();
            home.data.Network=await running.Read();
            home.page="延迟测试";
            home.Render();
            home.UpdateLayout();
            Picker("Lab").SelectedItem="Lab";
            Picker("DIRECT").SelectedItem="DIRECT";
            await Start();
            using var waiting=await Receive("ChatGPT");
            var dir=Directory.EnumerateDirectories(LocalNetwork.Folder,"probe-*").Single();
            var pipeName="mobius-"+Path.GetFileName(dir)["probe-".Length..];
            using var pipe=new System.IO.Pipes.NamedPipeClientStream(".",pipeName);
            await pipe.ConnectAsync(1000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out int probeId))throw new IOException();
            using var probe=System.Diagnostics.Process.GetProcessById(probeId);
            Check(!probe.HasExited && LocalNetwork.Running,"slow response holds an isolated probe alongside the live controller");
            using var tray=home.BuildTrayMenu();
            bool cleaned=false;
            home.Closing+=(_,e)=> {
                if(!e.Cancel)cleaned=probe.HasExited && !Directory.Exists(dir) && LocalNetwork.Running;
            };
            tray.Show(20,20);
            tray.Items["exit"]!.PerformClick();
            tray.Close();
            await Wait(()=>!home.IsLoaded,"tray exit left the window open");
            await probe.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(6));
            Check(cleaned && !Directory.Exists(dir) && home.Projects.Diagnostics(project).Routes.Count==0,
                "tray exit waits for probe PID and directory cleanup before closing the live controller without recording a sample");
        }
        finally {LocalNetwork.Stop();}
    }
}
