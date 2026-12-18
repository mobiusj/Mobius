using Mobius;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;

partial class Checks
{
    static async Task<int> EvidenceClient(int port,string? session=null)
    {
        using var http=new System.Net.Http.HttpClient {Timeout=TimeSpan.FromSeconds(15)};
        http.DefaultRequestHeaders.Add("User-Agent","codex_cli_rs/0.120.0");
        http.DefaultRequestHeaders.Add("session_id",session??Guid.NewGuid().ToString());
        http.DefaultRequestHeaders.Add("X-Codex-Turn-Metadata",System.Text.Json.JsonSerializer.Serialize(new {turn_id=Guid.NewGuid(),thread_source="user"}));
        using var body=new System.Net.Http.StringContent("""{"model":"gpt-5","input":[{"role":"user","content":"fixture text"}],"stream":true}""",System.Text.Encoding.UTF8,"application/json");
        try
        {
            using var result=await http.PostAsync($"http://127.0.0.1:{port}/v1/responses",body);
            return result.IsSuccessStatusCode?0:1;
        }
        catch(Exception){return 2;}
    }

    static async Task<int> ClaudeEvidence(int port,string session)
    {
        using var http=new System.Net.Http.HttpClient {Timeout=TimeSpan.FromSeconds(10)};
        http.DefaultRequestHeaders.Add("User-Agent","claude-cli/2.1.211");
        foreach(string id in new[]{Guid.NewGuid().ToString(),session})
        {
            using var request=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post,$"http://127.0.0.1:{port}/v1/messages");
            request.Headers.Add("X-Claude-Code-Session-Id",id);
            request.Content=new System.Net.Http.StringContent("""{"model":"claude-sonnet-4","messages":[{"role":"user","content":"demo"}],"max_tokens":8192,"stream":true,"stop_sequences":["STOP"],"tools":[{"name":"mcp__context7__resolve-library-id","input_schema":{"type":"object"}}]}""",System.Text.Encoding.UTF8,"application/json");
            try {using var response=await http.SendAsync(request);}
            catch(Exception){return 1;}
        }
        if(Environment.GetEnvironmentVariable("MOBIUS_TOOL_RESULT") is {} mode)
        {
            if(mode=="cancel")
            {
                for(int i=0;i<200 && !File.Exists("allow-result");i++)await Task.Delay(25);
            }
            using var result=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post,$"http://127.0.0.1:{port}/v1/messages");
            result.Headers.Add("X-Claude-Code-Session-Id",mode=="session"?Guid.NewGuid().ToString():session);
            string toolId=mode=="different"?"toolu_other":"toolu_demo";
            const string toolName="mcp__context7__resolve-library-id";
            var payload=new {model="claude-sonnet-4",max_tokens=8192,stream=true,tools=new[]{new{name=toolName,input_schema=new{type="object"}}},
                messages=new object[]{new {role="user",content="demo"},
                    new {role="assistant",content=new[]{new {type="tool_use",id=toolId,name=toolName,input=new{}}}},
                    new {role="user",content=new[]{new {type="tool_result",tool_use_id=toolId,content="private-tool-text",is_error=mode=="failed"}}}}};
            result.Content=new System.Net.Http.StringContent(JsonSerializer.Serialize(payload),System.Text.Encoding.UTF8,"application/json");
            using var response=await http.SendAsync(result);
        }
        return 0;
    }

    static async Task InterruptRequest(string folder,Shell home,Func<Shell> openHome)
    {
        Environment.SetEnvironmentVariable("PATH",Path.Combine(folder,"cli"));
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",Path.Combine(folder,"launches.txt"));
        await home.ContinueProjectAsync(home.CurrentProject!);
        var pending=home.CurrentRequest(home.CurrentProject!)!;
        if(File.Exists(Path.Combine(folder,"before-association")))
        {
            File.WriteAllText(Path.Combine(folder,"attempt"),JsonSerializer.Serialize(pending.Attempt));
            Environment.Exit(73);
        }
        home.PublishSessionEvent(new(Guid.NewGuid(),pending.Attempt,Guid.NewGuid(),SessionSource.Native,SessionStage.Started,DateTimeOffset.UtcNow));
        Environment.Exit(74);
    }

    static async Task EvidenceFlow(string folder,Shell home,Func<Shell> openHome)
    {
        Button? Action(string name)=>Find<Button>(home).FirstOrDefault(b=>b.IsVisible && b.IsEnabled && b.Content as string==name);
        bool Shows(string text)=>Find<TextBlock>(home).Any(t=>t.IsVisible && t.Text.Contains(text));
        async Task Wait(Func<bool> ready,string reason)
        {
            for(int i=0;i<160;i++)
            {
                home.UpdateLayout();
                if(ready())return;
                await Task.Delay(25);
            }
            throw new Exception(reason);
        }
        async Task Click(string name)
        {
            await Wait(()=>Action(name)!=null,"missing action "+name);
            Action(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            home.UpdateLayout();
        }
        var bin=Directory.CreateDirectory(Path.Combine(folder,"cli")).FullName;
        foreach(var name in new[]{"MobiusChecks.dll","MobiusChecks.deps.json","MobiusChecks.runtimeconfig.json","Mobius.dll"})
            File.Copy(Path.Combine(AppContext.BaseDirectory,name),Path.Combine(bin,name));
        File.Copy(Path.Combine(AppContext.BaseDirectory,"MobiusChecks.exe"),Path.Combine(bin,"codex.exe"));
        Environment.SetEnvironmentVariable("PATH",bin);
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CWD",Path.Combine(folder,"launches.txt"));
        async Task Launch(string name,bool claude=false,bool tool=false,bool consent=false,bool regression=false)
        {
            var path=Directory.CreateDirectory(Path.Combine(folder,name)).FullName;
            await Click("添加项目");
            if(claude)await Click("Claude Code");
            Find<TextBox>(home).Single(t=>t.IsVisible && !t.IsReadOnly).Text=path;
            await Click("保存项目");
            await Wait(()=>Shows(path),"project missing");
            if(tool || regression)
            {
                await Click("任务要求");
                if(tool)await Click("必需");
                if(consent)await Click("仅下次核对工具");
                await Click("测试由失败转通过");
                await Click("保存要求");
            }
            await Click("继续项目");
            await Wait(()=>Shows(claude?"已打开 Claude Code":"已打开 Codex"),"launch failed");
        }
        await Launch("direct");
        Check(Shows("待验证") && Shows("直连") && !Shows("请求成功"),"direct client has no automatic evidence");
        var index=Path.Combine(folder,"Mobius","Private","projects.dat");
        var trace=home.CurrentRequest(home.CurrentProject!)!.Attempt;
        var origin=DateTimeOffset.UtcNow;
        var traceId=Guid.NewGuid();
        var sample=new GatewayObservation.Reply(origin,origin.AddMilliseconds(1000),401,false,600,20,2,"OpenAI","gpt-5",true,
            Spans:[new("queue",40,60),new("try",60,100,"sample@invalid",429),new("try",160,990,"OpenAI",401),
                   new("tool",210,810),new("tool",230,310),new("tool",900,1200),new("tool",700,150),
                   new("private argument",100,200)],SpanCount:8);
        home.PublishSessionEvent(new(Guid.NewGuid(),trace,traceId,SessionSource.Gateway,SessionStage.Started,origin));
        home.PublishSessionEvent(new(Guid.NewGuid(),trace,traceId,SessionSource.Gateway,SessionStage.Returned,sample.Finished!.Value,sample));
        await Click("请求时间线");
        Check(Shows("总耗时 · 1000 ms") && Shows("工具 · 600 ms") && Shows("工具 · 80 ms") && !Shows("工具 · 300 ms") &&
              Shows("+230 → +310 ms") && Shows("尝试 1 · 服务未知 · HTTP 429") && Shows("尝试 2 · OpenAI · HTTP 401") &&
              Shows("网关重试 1 次") && Shows("已观察到脱敏替换") && Shows("授权") && Shows("样本 5/8") && !Shows("sample@"),
              "nested tool spans share one clock, attempts, sample denominator and authorization error are explicit");
        var tool=new SessionEvent(Guid.NewGuid(),trace,traceId,SessionSource.Native,SessionStage.Tool,origin.AddMilliseconds(1800),
            ToolStarted:origin.AddMilliseconds(1300),ToolFailed:true);
        home.PublishSessionEvent(tool with {RequestId=Guid.NewGuid()});
        Check(!Shows("工具失败"),"tool timing must match the observed request");
        home.PublishSessionEvent(tool);
        var afterTool=File.ReadAllBytes(index);
        home.PublishSessionEvent(tool);
        Check(Shows("工具失败 · 500 ms") && Shows("+1300 → +1800 ms · 客户端") && Shows("总耗时 · 1000 ms") &&
              Shows("检查工具") && afterTool.SequenceEqual(File.ReadAllBytes(index)),"late client tool failure keeps request time and saves once");
        var persisted=JsonSerializer.Serialize(home.Projects.Diagnostics(home.CurrentProject!));
        Check(!persisted.Contains("sample@") && !persisted.Contains("private argument"),"private destinations and unknown phase labels dropped before storage");
        home.data.Time=DateTime.Now;
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=780;
            home.SetTheme(dark);
            home.UpdateLayout();
            Snapshot((FrameworkElement)home.Content,$"timeline-{width}-{(dark?"dark":"light")}");
        }
        await Click("返回项目");
        home.Close();
        home=openHome();
        Check(Action("请求时间线")!=null,"reopen last diagnostic from project");
        await Click("请求时间线");
        Check(Shows("上次核对") && Shows("工具失败 · 500 ms") && Shows("工具 · 80 ms") && Shows("授权") && !Shows(folder),"history reopens sanitized trace without implying current success");
        await Click("返回项目");
        foreach(var (status,expected) in new[]{(504,"超时"),(429,"限流"),(502,"网关"),(500,"供应商"),(0,"原因未知")})
        {
            await Launch("failure"+status);
            var failure=home.CurrentRequest(home.CurrentProject!)!.Attempt;
            var at=DateTimeOffset.UtcNow;
            var failedSample=sample with {Status=status,Started=at,Finished=at.AddMilliseconds(190),FirstText=0,Spans=null,SpanCount=0,Tries=1};
            home.PublishSessionEvent(new(Guid.NewGuid(),failure,traceId,SessionSource.Gateway,SessionStage.Started,at));
            home.PublishSessionEvent(new(Guid.NewGuid(),failure,traceId,SessionSource.Gateway,SessionStage.Returned,failedSample.Finished!.Value,failedSample));
            await Click("请求时间线");
            Check(Shows(expected) && Shows("下一步") && Shows("流结束 · 未知"),"failure guidance HTTP "+status);
            await Click("返回项目");
        }
        await Launch("capped");
        var bounded=home.CurrentRequest(home.CurrentProject!)!.Attempt;
        var clock=DateTimeOffset.UtcNow;
        var capSample=sample with {Started=clock,Finished=clock.AddMilliseconds(1000),SpanCount=0,
            Spans=Enumerable.Range(1,33).Select(i=>new GatewayObservation.Span("tool",i,i+1)).ToArray()};
        home.PublishSessionEvent(new(Guid.NewGuid(),bounded,traceId,SessionSource.Gateway,SessionStage.Started,clock));
        home.PublishSessionEvent(new(Guid.NewGuid(),bounded,traceId,SessionSource.Gateway,SessionStage.Returned,capSample.Finished!.Value,capSample));
        await Click("请求时间线");
        Check(Shows("阶段样本 32/33 · 已截断 · 上限 32 条") && !Shows("+33 → +34 ms"),"stage sample truncation is bounded and labeled");
        await Click("返回项目");
        await Launch("direct-review");
        var before=File.ReadAllBytes(index);
        Check(Action("请求时间线")!=null,"project opens a request timeline");
        await Click("请求时间线");
        Check(Shows("首字 · 未知") && Shows("流结束 · 未知") && Shows("排队 · 未知") && Shows("工具 · 未知") &&
              Shows("连接 · 未知") && Shows("总耗时 · 未知") && Shows("路径未知"),"direct observation never invents phases or timing");
        await Click("返回项目");
        await Click("人工核对");
        await Click("继续等待");
        Check(before.SequenceEqual(File.ReadAllBytes(index)),"cancel keeps observation open without writes");
        await Click("人工核对");
        await Click("已收到完整回复");
        Check(Shows("人工确认") && Shows("任务待验收") && !Shows("请求成功"),"manual reply separate from automatic and task success");
        home.Close();
        home=openHome();
        Check(Shows("上次") && Shows("人工确认") && !Shows("请求成功"),"reopen presents history separately");
        // The clock moved backwards between launches. The old reply looks newer by time alone.
        home.Projects.UpdateDiagnostics(home.CurrentProject!,log=>log.LastRequest=log.LastRequest! with {Opened=DateTimeOffset.UtcNow.AddMinutes(5)});
        home.Close();
        var marker=Path.Combine(folder,"before-association");
        File.WriteAllText(marker,"pause");
        Check(await Finish(Checks.Launch(folder,false,"--interrupt-request"),30)==73,"desktop exited before request association");
        File.Delete(marker);
        var opened=JsonSerializer.Deserialize<ProjectAttempt>(File.ReadAllText(Path.Combine(folder,"attempt")))!;
        home=openHome();
        Check(!Shows("人工确认") && Action("安全续接")!=null && Shows("上次请求中断"),
            "newly opened run supersedes former success before association");
        await Click("数据权限");
        await Click("删除项目");
        using(var held=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))await Click("确认删除");
        Check(Shows("操作未完成"),"locked project index must reject deletion");
        home.Close();
        home=openHome();
        Check(Shows("上次请求中断") && home.Projects.RecoveryRequest(home.CurrentProject!)?.Attempt==opened,
            "failed deletion preserves the interrupted launch before request association");
        await Click("数据权限");
        await Click("清除诊断");
        using(var held=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))await Click("确认清除");
        Check(Shows("操作未完成"),"locked project index must reject clearing diagnostics");
        home.Close();
        home=openHome();
        Check(Shows("上次请求中断") && home.Projects.RecoveryRequest(home.CurrentProject!)?.Attempt==opened,
            "failed clearing preserves the interrupted launch before request association");
        await Click("请求时间线");
        Check(Shows("等待可归属的请求") && !Shows("人工核对"),"unassociated run timeline excludes the previous reply");
        await Click("返回项目");
        await Click("安全续接");
        await Click("重试并继续项目");
        await Wait(()=>Shows("首条请求待验证"),"unassociated run could not resume");
        var resumed=home.CurrentRequest(home.CurrentProject!)!.Attempt;
        Check(resumed.RunId==opened.RunId && resumed.Number==2 && resumed.InstanceId!=opened.InstanceId,
            "retry follows interrupted run on a new client");
        await Wait(()=>ProjectClient.Live(home.CurrentProject!)==null,"retry client still running");
        home.Close();
        var exit=await Finish(Checks.Launch(folder,false,"--interrupt-request"),30);
        Check(exit==74,"interrupted desktop after first request association");
        home=openHome();
        Check(Shows("上次请求中断") && Shows("结果未知") && Action("安全续接")!=null &&
              home.Projects.Diagnostics(home.CurrentProject!).LastRequest is {RequestId:not null,Terminal:false},
              "desktop restart offers manual recovery of in-flight request instead of stale success");
        using var model=new TcpListener(IPAddress.Loopback,0);
        model.Start();
        using var reserved=new TcpListener(IPAddress.Loopback,0);
        reserved.Start();
        var port=((IPEndPoint)reserved.LocalEndpoint).Port;
        var config=Directory.CreateDirectory(Path.Combine(folder,".config","mobius")).FullName;
        File.WriteAllText(Path.Combine(config,"settings.json"),JsonSerializer.Serialize(new {port,hideRequestText=true}));
        var provider=new {maxConcurrency=2,id="fixture",name="fixture",key="dummy-local-only",responses="http://"+model.LocalEndpoint+"/v1",anthropic="http://"+model.LocalEndpoint,models=new[]{"gpt-5","claude-sonnet-4"}};
        File.WriteAllText(Path.Combine(config,"providers.json"),JsonSerializer.Serialize(new {providers=new[]{provider}}));
        reserved.Stop();
        await home.StartGateway();
        await Wait(()=>{try{return Gateway.Port()==port;}catch(IOException){return false;}},"isolated gateway did not start");
        Environment.SetEnvironmentVariable("MOBIUS_EVIDENCE_PORT",port.ToString());
        async Task<TcpClient> Ask(string name)
        {
            await Launch(name,regression:name=="second");
            var client=await model.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(6));
            using var reader=new StreamReader(client.GetStream(),leaveOpen:true);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Check((await reader.ReadLineAsync(timeout.Token))=="POST /v1/responses HTTP/1.1","scripted request reached loopback model");
            while(!string.IsNullOrEmpty(await reader.ReadLineAsync(timeout.Token))){}
            await Task.Delay(130);
            await client.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"demo\"}\n\n"u8.ToArray());
            return client;
        }
        using var a=await Ask("first");
        using var b=await Ask("second");
        await b.GetStream().WriteAsync("data: {\"type\":\"response.completed\",\"response\":{\"id\":\"resp_simulated\",\"model\":\"gpt-5\",\"status\":\"completed\",\"usage\":{\"input_tokens\":10,\"output_tokens\":1}}}\n\n"u8.ToArray());
        b.Close();
        await Wait(()=>Shows("首条请求成功"),"completed loopback response not attributed to second project");
        Check(Shows("任务待验收") && Shows("本机服务") && Shows("gpt-5"),"gateway service and model identified, task still open");
        var second=home.CurrentProject!;
        var done=home.CurrentRequest(second)!;
        Check(done.Succeeded && done.Reply!.FirstText>0 && done.Reply.Tries==1,"terminal snapshot includes observed first text and actual attempts");
        await Click("请求时间线");
        Check(done.Reply!.FirstText>=100 && Shows($"首字 · {done.Reply.FirstText} ms") && Shows("流结束 · 已确认") &&
              Shows("Codex → 本机网关 → 本机服务") && Shows("网关重试 0 次") && Shows("脱敏未知") &&
              !Shows("fixture text") && !Shows(folder),"gateway timeline shows observed first text, end, path and retry count only");
        await Click("返回项目");
        await Click("核对测试报告");
        var abandoned=Suite();
        var readFailure=Action("允许读取失败报告")!;
        var beforeCancel=File.ReadAllBytes(index);
        await Click("取消");
        readFailure.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(beforeCancel.SequenceEqual(File.ReadAllBytes(index)) && Shows("任务待验收"),"cancelled Codex report consent cannot be replayed");
        await Click("核对测试报告");
        var codexFailure=Suite();
        string codexFile=Path.Combine(second.Root,codexFailure+".xml");
        WriteReport(second,codexFailure,false);
        var valid=File.ReadAllText(codexFile);
        string[] rejected=[valid.Replace(codexFailure,abandoned),"<!DOCTYPE testsuites>"+valid,valid.Replace("<testsuites>","<testsuites xmlns='urn:unrelated'>")];
        foreach(var invalid in rejected)
        {
            File.WriteAllText(codexFile,invalid);
            await Click("允许读取失败报告");
            await Wait(()=>Shows("报告无法核实"),"old challenge, DTD or unrelated XML namespace accepted");
        }
        File.WriteAllText(codexFile,valid);
        await Click("允许读取失败报告");
        await Wait(()=>Shows("已核实失败"),"Codex failure target missing");
        var codexPass=Suite();
        WriteReport(second,codexPass,true,"other_target");
        await Click("允许读取复测报告");
        await Wait(()=>Shows("报告无法核实"),"wrong target counted");
        WriteReport(second,codexPass,true);
        var passFile=Path.Combine(second.Root,codexPass+".xml");
        var correct=File.ReadAllText(passFile);
        File.WriteAllText(passFile,correct.Replace("</testcase>","<skipped/></testcase>"));
        await Click("允许读取复测报告");
        await Wait(()=>Shows("报告无法核实"),"skipped target counted");
        File.WriteAllText(passFile,correct);
        using(var held=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await Click("允许读取复测报告");
            await Wait(()=>Shows("未能保存核验结果"),"locked report acceptance missing retry");
        }
        Check(home.Projects.Baseline(second)==null && beforeCancel.SequenceEqual(File.ReadAllBytes(index)),"invalid reports and disk error leave prior baseline untouched");
        var confirmReport=Action("允许读取复测报告")!;
        await Click("允许读取复测报告");
        await Wait(()=>Shows("任务已完成") && Shows("JUnit 报告"),"Codex report retry did not complete");
        var durable=File.ReadAllBytes(index);
        confirmReport.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(durable.SequenceEqual(File.ReadAllBytes(index)) && home.Projects.Baseline(second)?.RequestId==done.RequestId,
            "successful Codex report saves once against verified request");
        await Click("切换项目");
        await Click("选用");
        await Wait(()=>Shows("first") && !Shows("second"),"switch failed");
        Check(!Shows("请求成功"),"reply from second project never promoted first");
        a.Close();
        await Wait(()=>Shows("中断"),"200 without terminal event not marked interrupted");
        Check(!Shows("请求成功"),"200 plus first token never implies success");
        await Click("请求时间线");
        Check(Shows("流结束 · 未知") && Shows("首字 · ") && !Shows("首字 · 未知") && Shows("响应中断或结束未证实") &&
              Shows("影响 · 当前项目的这次请求") && Shows("下一步") && !Shows("fixture text"),"failed 200 distinguishes uncertain end, scoped impact and next action");
        await Click("返回项目");
        var first=home.CurrentProject!;
        var stopped=home.CurrentRequest(first)!;
        var bytes=File.ReadAllBytes(index);
        home.PublishSessionEvent(done.Events.Last());
        Check(stopped==home.CurrentRequest(first) && bytes.SequenceEqual(File.ReadAllBytes(index)),"redelivery after unrelated interruption is idempotent");
        using(var large=await Ask("oversized"))
        {
            // Distinct deltas avoid the gateway's repeated-output guard.
            var random=new Random(15);
            byte[] payload=new byte[6750];
            for(int i=0;i<30;i++)
            {
                random.NextBytes(payload);
                var chunk="data: {\"type\":\"response.output_text.delta\",\"delta\":\"trace-body-"+Convert.ToBase64String(payload)+"\"}\n\n";
                await large.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(chunk));
            }
            await large.GetStream().WriteAsync("data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n"u8.ToArray());
            large.Client.Shutdown(SocketShutdown.Send);
            await Wait(()=>Shows("HTTP 200"),"large response not received");
        }
        await Click("请求时间线");
        Check(Shows("已截断") && Shows("上限 256 KiB") && Shows("流结束 · 未知") && !Shows("trace-body-"),"gateway bounds response samples");
        Check(Shows("尝试 1 · 本机服务"),"gateway reports per-try destination");
        Check(Shows("连接 · ") && !Shows("连接 · 未知"),"gateway reports measured connection");
        await Click("返回项目");
        using(var slot1=await Ask("slot1"))
        using(var slot2=await Ask("slot2"))
        {
            await Launch("queued");
            await Wait(()=>Shows("已关联本次请求"),"missing concurrent queued request");
            await Click("请求时间线");
            Check(!model.Pending() && Shows("流结束 · 未知"),"occupied slots block the third request");
            slot1.Close();
            using var queued=await model.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(4));
            await queued.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n"u8.ToArray());
            queued.Close();
            await Wait(()=>Shows("尝试 1"),"timeline did not update after slot released");
            Check(Shows("排队 · ") && !Shows("排队 · 未知") && Shows("首字 · 未知"),"gateway reports observed queue and keeps absent first text unknown");
            await Click("返回项目");
        }
        File.Copy(Path.Combine(bin,"codex.exe"),Path.Combine(bin,"claude.exe"));
        Environment.SetEnvironmentVariable("MOBIUS_CHECK_CLAUDE","native");
        async Task ReplyClaude(string stopReason,bool checkOtherSession=false)
        {
            using var call=await model.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(6));
            using var reader=new StreamReader(call.GetStream(),leaveOpen:true);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Check((await reader.ReadLineAsync(timeout.Token))!.StartsWith("POST /v1/messages"),"Claude protocol reached local service");
            while(!string.IsNullOrEmpty(await reader.ReadLineAsync(timeout.Token))){}
            if(checkOtherSession)
            {
                await Task.Delay(800);
                Check(!Shows("请求成功"),"different Claude session on same process rejected");
            }
            var toolBlock=stopReason=="tool_use" ? """
                data: {"type":"content_block_start","index":1,"content_block":{"type":"tool_use","id":"toolu_demo","name":"mcp__context7__resolve-library-id","input":{}}}

                data: {"type":"content_block_stop","index":1}

                """+"\n" : "";
            var delta=JsonSerializer.Serialize(new {stop_reason=stopReason,stop_sequence=stopReason=="stop_sequence"?"STOP":null});
            var response=$$$$"""
                data: {"type":"message_start","message":{"type":"message","id":"msg_demo","role":"assistant","content":[],"model":"claude-sonnet-4","usage":{"input_tokens":3,"output_tokens":0}}}

                data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

                data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"demo"}}

                data: {"type":"content_block_stop","index":0}

                {{{{toolBlock}}}}data: {"type":"message_delta","delta":{{{{delta}}}},"usage":{"output_tokens":1}}

                data: {"type":"message_stop"}
                """+"\n\n";
            var header="HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n";
            await call.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(header+response));
        }
        async Task CheckClaudeReply(string reason,bool complete)
        {
            await Launch(reason,true);
            await ReplyClaude("end_turn"); // Same process, unrelated session.
            await ReplyClaude(reason,checkOtherSession:reason=="end_turn");
            await Wait(()=>Shows("HTTP 200") && Shows("claude-sonnet-4"),"missing Claude reply for "+reason);
            var saved=home.Projects.Diagnostics(home.CurrentProject!).LastRequest;
            Check(Shows("Claude Code") && saved?.Reply?.Complete==complete && saved.Succeeded==complete,
                  "Claude reply recorded with expected completion for "+reason);
            if(complete)
                Check(Shows("首条请求成功") && Shows("任务待验收"),"Claude "+reason+" completes only the model request");
            else
                Check(!Shows("首条请求成功") && Shows("响应中断或结束未证实") && Action("重新核对下一次请求")!=null,
                      "Claude message_stop with "+reason+" remains unverified and offers retry");
        }
        await CheckClaudeReply("end_turn",complete:true);
        await Click("隐藏项目");
        home.data.Time=DateTime.Now;
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=780;
            home.SetTheme(dark);
            home.UpdateLayout();
            Snapshot((FrameworkElement)home.Content,$"evidence-{width}-{(dark?"dark":"light")}");
        }
        await Click("显示项目");
        await CheckClaudeReply("stop_sequence",complete:true);
        await CheckClaudeReply("tool_use",complete:true);
        foreach(var reason in new[]{"unknown_stop","model_context_window_exceeded","pause_turn","max_tokens","refusal"})
            await CheckClaudeReply(reason,complete:false);
        File.WriteAllText(Path.Combine(config,"library.json"),"""{"mcp":[{"name":"context7","command":"npx","args":["-y","@upstash/context7-mcp"],"agents":["claude"]}]}""");
        File.Copy(Path.Combine(bin,"codex.exe"),Path.Combine(bin,"node.exe"));
        File.WriteAllText(Path.Combine(bin,"npx.cmd"),"fixture");
        Environment.SetEnvironmentVariable("MOBIUS_TOOL_RESULT","ok");
        await Launch("tool-ok",true,true,true);
        await ReplyClaude("end_turn");
        await ReplyClaude("tool_use");
        await ReplyClaude("end_turn");
        await Wait(()=>Shows("Context7 调用成功"),"matching Claude tool result was not observed");
        var toolEvidence=home.Projects.Diagnostics(home.CurrentProject!).LastRequest!;
        Check(toolEvidence.Tools.Single() is {ToolName:"Context7",ToolFailed:false} confirmed && confirmed.RequestId==toolEvidence.RequestId &&
            !JsonSerializer.Serialize(toolEvidence).Contains("private-tool-text") && Shows("任务待验收"),"Claude result bound to gateway reply without result content");
        var verifiedProject=home.CurrentProject!;
        await Click("隐藏项目");
        await Click("核对测试报告");
        foreach(var width in new[]{780,1220})foreach(var dark in new[]{false,true})
        {
            home.Width=width;
            home.Height=780;
            home.SetTheme(dark);
            home.Render();
            home.UpdateLayout();
            Check(!Shows(verifiedProject.Root) && !Shows(verifiedProject.Alias) && Action("允许读取失败报告") is {Focusable:true},
                "single report consent is keyboard accessible and hides project identity");
            Snapshot((FrameworkElement)home.Content,$"report-{width}-{(dark?"dark":"light")}");
        }
        string Suite()=>Find<TextBox>(home).Single(t=>t.IsVisible && t.IsReadOnly && t.Text.Contains("junit_suite_name=")).Text
            .Split("junit_suite_name=")[1].Split(' ')[0];
        static void WriteReport(ProjectWorkspace project,string suite,bool passed,string name="test_total")
        {
            var test=passed?"":"<failure>private-test-text</failure>";
            File.WriteAllText(Path.Combine(project.Root,suite+".xml"),$$"""<testsuites><testsuite name="{{suite}}" errors="0" failures="{{(passed?0:1)}}" skipped="0" tests="1"><testcase classname="shop" name="{{name}}">{{test}}</testcase></testsuite></testsuites>""");
        }
        var failureSuite=Suite();
        WriteReport(verifiedProject,failureSuite,false);
        await Click("允许读取失败报告");
        await Wait(()=>Shows("已核实失败"),"Home did not verify the failed report");
        var passingSuite=Suite();
        Check(failureSuite!=passingSuite && home.Projects.Baseline(verifiedProject)==null,"failed report issues a new challenge and keeps task pending");
        WriteReport(verifiedProject,passingSuite,true);
        await Click("允许读取复测报告");
        await Wait(()=>Shows("任务已完成") && Shows("JUnit 报告"),"verified report did not complete this task");
        var receipt=home.Projects.Baseline(verifiedProject)!;
        Check(receipt.Attempt==toolEvidence.Attempt && receipt.RequestId==toolEvidence.RequestId && receipt.ToolResult==SessionSource.Native &&
            receipt.Response==SessionSource.Gateway && Shows("自动验收") && !JsonSerializer.Serialize(receipt).Contains("test_total"),
            "same-case JUnit transition and required Claude tool persist against this gateway request");
        await Click("显示项目");
        foreach(var mode in new[]{"different","session","denied","cancel","failed"})
        {
            Environment.SetEnvironmentVariable("MOBIUS_TOOL_RESULT",mode);
            await Launch("tool-"+mode,true,true,mode!="denied");
            await ReplyClaude("end_turn");
            await ReplyClaude("tool_use");
            if(mode=="cancel")
            {
                await Click("停止工具核对");
                File.WriteAllText(Path.Combine(home.CurrentProject!.Root,"allow-result"),"ok");
            }
            await ReplyClaude("end_turn");
            await Wait(()=>Shows("首条请求成功") && Action("停止工具核对")==null,"Claude result not settled for "+mode);
            var observed=home.Projects.Diagnostics(home.CurrentProject!).LastRequest!;
            Check(Action("验收任务")==null && (mode=="failed" ? Shows("Context7 调用失败") && observed.Tools.Single().ToolFailed :
                Action("核对工具结果")!=null && !observed.Tools.Any()),"tool failure or missing attribution remains pending for "+mode);
            if(mode=="denied")
            {
                await Click("核对工具结果");
                await Click("已核实调用成功");
                Check(Action("核对测试报告")==null && Action("验收任务")!=null,"manual tool result requires manual goal acceptance");
            }
        }
        Environment.SetEnvironmentVariable("MOBIUS_TOOL_RESULT",null);
        Environment.SetEnvironmentVariable("MOBIUS_EVIDENCE_PORT",null);
        home.Close();
        home=openHome();
        Check(home.Projects.Baseline(verifiedProject)==receipt && home.Projects.Baseline(second)?.RequestId==done.RequestId &&
            home.Projects.ModelHistory().Count(t=>t.Outcome=="自动验收" && (t.ProjectId==second.Id || t.ProjectId==verifiedProject.Id))==2,
            "reopened Claude and Codex test receipts stay distinct in baseline and automatic model history");
        await Launch("locked");
        await Click("人工核对");
        using(var held=File.Open(index,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            await Click("已收到完整回复");
            Check(Action("重试保存")!=null,"locked storage exposes save retry");
        }
        await Click("重试保存");
        Check(home.Projects.Diagnostics(home.CurrentProject!).LastRequest?.Manual==true,"manual reply persisted after unlock");
        await Click("数据权限");
        await Click("清除诊断");
        await Click("确认清除");
        await Click("返回项目");
        Check(home.Projects.Diagnostics(home.CurrentProject!).LastRequest==null && !Shows("人工确认"),"clearing diagnostics removes the local request snapshot");
        await Launch("events");
        var events=home.CurrentProject!;
        var attempt=home.CurrentRequest(events)!.Attempt;
        var request=Guid.NewGuid();
        var now=DateTimeOffset.UtcNow;
        var reply=new GatewayObservation.Reply(now,now.AddSeconds(1),200,true,30,0,1,"sample@invalid","gpt-5-secret-token",false);
        var start=new SessionEvent(Guid.NewGuid(),attempt,request,SessionSource.Native,SessionStage.Started,now);
        var finish=new SessionEvent(Guid.NewGuid(),attempt,request,SessionSource.Native,SessionStage.Returned,now.AddSeconds(1),reply);
        foreach(var source in new[]{SessionSource.Unknown,SessionSource.Cache,SessionSource.ActiveTest})
        {
            home.PublishSessionEvent(start with {Source=source});
            home.PublishSessionEvent(finish with {Source=source});
        }
        Check(Shows("待验证") && Shows("主动测试") && !Shows("请求成功"),"unknown association, cache and active probe isolated");
        home.PublishSessionEvent(finish);
        foreach(var wrong in new[]{attempt with {InstanceId=Guid.NewGuid()},attempt with {Client="claude"},attempt with {RunId=Guid.NewGuid()},attempt with {Number=2}})
            home.PublishSessionEvent(start with {Attempt=wrong});
        Check(!Shows("请求成功"),"return alone or wrong launch cannot establish ownership");
        home.PublishSessionEvent(start);
        Check(Shows("首条请求成功") && !Shows("sample@") && !Shows("gpt-5-secret-token"),"out-of-order first request verified, service and model redacted");
        Check(!JsonSerializer.Serialize(home.Projects.Diagnostics(events)).Contains("sample@") &&
              !JsonSerializer.Serialize(home.Projects.Diagnostics(events)).Contains("gpt-5-secret-token"),"unknown provider and private identifier never enter diagnostic records");
        await Task.Delay(System.Windows.Forms.SystemInformation.DoubleClickTime+50);
        await Click("继续项目");
        await Wait(()=>Shows("首条请求待验证"),"new run did not replace attempt");
        home.PublishSessionEvent(start);
        home.PublishSessionEvent(finish);
        Check(!Shows("请求成功"),"superseded launch remains historical");
        var active=home.CurrentRequest(events)!.Attempt;
        var later=DateTimeOffset.UtcNow;
        home.PublishSessionEvent(start with {Attempt=active,At=later});
        home.PublishSessionEvent(new(Guid.NewGuid(),active,Guid.Empty,SessionSource.Desktop,SessionStage.Cancelled,DateTimeOffset.UtcNow));
        home.PublishSessionEvent(finish with {Attempt=active,At=later.AddSeconds(1),Reply=reply with {Started=later,Finished=later.AddSeconds(1)}});
        Check(Shows("已取消") && !Shows("请求成功"),"late success ignored after cancellation");
        await Launch("retry");
        var retry=home.CurrentProject!;
        var prior=home.CurrentRequest(retry)!;
        var started=DateTimeOffset.UtcNow;
        var failed=reply with {Complete=false,Started=started,Finished=started.AddSeconds(1)};
        home.PublishSessionEvent(start with {Attempt=prior.Attempt,At=started});
        home.PublishSessionEvent(finish with {Attempt=prior.Attempt,At=started.AddSeconds(1),Reply=failed});
        Check(Shows("中断") && Action("重新核对下一次请求")!=null,"interruption offers retry without replaying the task");
        await Click("重新核对下一次请求");
        var next=home.CurrentRequest(retry)!;
        Check(next.Attempt.RunId==prior.Attempt.RunId && next.Attempt.Number==2 && next.RequestId==null,"retry keeps run and increments attempt");
        home.PublishSessionEvent(finish with {Attempt=prior.Attempt,At=started.AddSeconds(1),Reply=failed with {Complete=true}});
        Check(!Shows("请求成功"),"prior attempt cannot finish retry");
        await Click("停止核对");
        Check(Shows("已取消"),"desktop cancellation ends only observation");
        await Launch("crash");
        var crashed=home.CurrentRequest(home.CurrentProject!)!;
        home.PublishSessionEvent(new(Guid.NewGuid(),crashed.Attempt,Guid.Empty,SessionSource.Desktop,SessionStage.Crashed,DateTimeOffset.UtcNow));
        Check(Shows("异常退出") && !Shows("请求成功"),"client crash distinct from intentional cancellation");
        await Click("请求时间线");
        Check(Shows("本地环境") && Shows("异常退出") && Shows("下一步") && Shows("影响"),"local crash guidance survives opening timeline");
    }
}
