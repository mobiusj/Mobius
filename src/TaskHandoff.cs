using System.Globalization;
using System.Net.Http;
using System.Text;

namespace Mobius;

public partial class Shell
{
    sealed class HandoffPreview(string text,string owner,PasswordBox key,DateTimeOffset until)
    {
        internal readonly string Text=text,Owner=owner;
        internal readonly PasswordBox Key=key;
        internal readonly DateTimeOffset Until=until;
        internal readonly long Began=Environment.TickCount64;
    }

    void CloseInterruption()
    {
        interruption?.Sending?.Cancel();
        interruption?.Key?.Clear();
        interruption=null;
    }

    void HandoffPanel(Interruption draft)
    {
        var destination=draft.Destination!;
        var local=destination=="local";
        var backLabel=local || draft.Result!=null?"返回续接":draft.Sending!=null?"停止等待":"取消交接";
        var back=Btn(backLabel,()=> {
            if(interruption!=draft)return;
            CloseInterruption();
            interruption=new(draft.Project,draft.Evidence);
            RefreshProjects();
        },"link");
        var panel=Card(local?"手动交接 · 仅在本机":"本次交接 · "+destination,back);
        back.Loaded+=(_,_)=>back.Focus();
        var history=(draft.Evidence.Previous??[]).Append(AttemptProgress.From(draft.Evidence)).ToArray();
        string[] fields=["任务中断，请只建议下一步，不要重复操作。",string.Join("\n",history.Select(h=>h.Steps)),
            string.Join("\n",history.Select(h=>$"第 {h.Number} 次 · {h.Actions}"))];
        if(local)
        {
            panel.Children.Add(Txt("请在原终端检查文件与工具结果，再选取下方文字交给已授权的服务。使用新会话可从项目卡片选择「新建会话」。"));
            panel.Children.Add(new TextBox {Text=string.Join("\n",fields),IsReadOnly=true,TextWrapping=TextWrapping.Wrap});
            return;
        }
        var service=destination=="Anthropic"?HandoffApi.Anthropic:HandoffApi.OpenAI;
        panel.Children.Add(Txt(service.Endpoint+" · "+service.Model,14,"Ink",true));
        if(draft.Result!=null)
        {
            panel.Children.Add(Txt(draft.Result));
            return;
        }
        if(draft.Sending!=null)
        {
            panel.Children.Add(Txt("正在等待回复。请求发出后无法撤回，停止等待仍可能计费。"));
            return;
        }
        panel.Children.Add(Txt("单次 API 调用，输出上限 1024 token，按供应商费率另行计费，金额未知。对方可见出口 IP。发送后无法撤回。",13,"Blue"));
        if(draft.Preview is {} preview)
        {
            panel.Children.Add(Txt($"手动提供 API 凭证 · {preview.Owner} · 本次授权至 {preview.Until:yyyy-MM-dd HH:mm:ss} UTC"));
            panel.Children.Add(Txt("仅发送以下正文，另附模型参数与认证头。请检查是否包含隐私信息。",12,"Muted"));
            panel.Children.Add(Frame(Txt(preview.Text),"Soft",12,8));
            panel.Children.Add(Btn("确认计费并发送",()=>_=SendHandoff(draft,preview,service),"primary"));
            return;
        }
        if(draft.Fields==null)
        {
            draft.Fields=Stack();
            HandoffFields(draft,draft.Fields,fields,service);
        }
        if(draft.Fields.Parent is Panel former)former.Children.Remove(draft.Fields);
        panel.Children.Add(draft.Fields);
    }

    void HandoffFields(Interruption draft,StackPanel panel,string[] fields,HandoffApi service)
    {
        var labels=new[]{"摘要","已完成步骤","工具与副作用"};
        var choices=new List<CheckBox>();
        var summary=new TextBox {Text=fields[0],MaxLength=500,TextWrapping=TextWrapping.Wrap};
        System.Windows.Automation.AutomationProperties.SetName(summary,"编辑摘要");
        for(int i=0;i<fields.Length;i++)
        {
            var check=new CheckBox {Content=labels[i],Foreground=ColorOf("Ink"),Margin=new Thickness(0,6,0,2)};
            choices.Add(check);
            panel.Children.Add(check);
            panel.Children.Add(i==0?summary:Txt(fields[i],12,"Muted"));
        }
        panel.Children.Add(Txt("请输入已有 API 账号的凭证，仅本次使用。账号归属与有效期由你确认，本机无法识别服务端提前吊销。",12,"Muted"));
        var owner=new TextBox {MaxLength=40};
        var validity=new TextBox {MaxLength=16};
        var password=draft.Key=new PasswordBox {MaxLength=512};
        var inputs=new WrapPanel();
        void Input(string name,Control box)
        {
            System.Windows.Automation.AutomationProperties.SetName(box,name);
            box.Padding=new Thickness(6);
            var group=Stack(Txt(name,12,"Muted"),box);
            group.Width=210;
            group.Margin=new Thickness(0,4,8,6);
            inputs.Children.Add(group);
        }
        Input("账号别名 · 仅本机",owner);
        Input("到期 UTC · yyyy-MM-dd HH:mm",validity);
        Input("本次 API Key",password);
        panel.Children.Add(inputs);
        var error=Txt("",13,"Blue");
        panel.Children.Add(error);
        panel.Children.Add(Btn("预览发送",()=> {
            if(interruption!=draft || draft.Preview!=null || draft.Sending!=null || draft.Result!=null)return;
            fields[0]=summary.Text.Trim();
            var selected=fields.Where((_,i)=>choices[i].IsChecked==true).ToArray();
            if(selected.Length==0 || selected.Any(string.IsNullOrWhiteSpace))
            {
                error.Text="请逐项勾选至少一项非空内容。";
                return;
            }
            if(string.IsNullOrWhiteSpace(owner.Text) || !service.Accepts(password.Password))
            {
                error.Text="请填写账号别名与对应服务的 API 凭证。";
                return;
            }
            if(!DateTimeOffset.TryParseExact(validity.Text,"yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out var until) || until<=WalletNow())
            {
                error.Text="有效期缺失或已到期，请核对凭证到期时间。";
                return;
            }
            draft.Fields=null;
            var deadline=WalletNow().ToUniversalTime().AddMinutes(5);
            draft.Preview=new(string.Join("\n",selected),owner.Text.Trim(),password,until<deadline?until:deadline);
            scroll.ScrollToHome();
            RefreshProjects();
        },"primary"));
    }

    async Task SendHandoff(Interruption draft,HandoffPreview preview,HandoffApi service)
    {
        if(interruption!=draft || draft.Preview!=preview)return;
        draft.Preview=null;
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        draft.Sending=stop;
        var started=false;
        try
        {
            if(HideProjects || page!="项目" || !CanResume(draft.Project,draft.Evidence) ||
               !Projects.Allows(draft.Project,ProjectPermission.ExternalSend) || ProjectDirectory.Inspect(draft.Project.Root)!=draft.Project.Directory)
                throw new InvalidDataException();
            var key=preview.Key.Password;
            preview.Key.Clear();
            using var fixture=PreviewData?new HttpClient(ProjectProbeReceiver??throw new InvalidOperationException(),false):null;
            RefreshProjects();
            if(interruption!=draft || !service.Accepts(key))throw new InvalidDataException();
            if(WalletNow()>=preview.Until || Environment.TickCount64-preview.Began>=300_000)
            {
                draft.Result="凭证或本次确认已过期，未发送。请使用有效凭证重新预览。";
                return;
            }
            var reply=service.Send(fixture,preview.Text,key,stop.Token);
            started=true;
            draft.Result="已收到建议 · 原任务待验收。请先核对内容。\n"+await reply;
        }
        catch(Exception)
        {
            draft.Result=started?"未核实完整回复，请检查服务状态、凭证与账单。请求可能已计费。":"未发送，请重新核对项目、权限与进度。";
        }
        finally
        {
            preview.Key.Clear();
            draft.Sending=null;
            if(interruption==draft)RefreshProjects();
        }
    }
}

internal sealed record HandoffApi(string Endpoint,string Model)
{
    internal static readonly HandoffApi Anthropic=new("https://api.anthropic.com/v1/messages","claude-haiku-4-5");
    internal static readonly HandoffApi OpenAI=new("https://api.openai.com/v1/responses","gpt-4.1-mini");
    static readonly HttpClient Client=new(new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false}) {MaxResponseContentBufferSize=256*1024};

    internal bool Accepts(string key)=>key.StartsWith("sk-",StringComparison.Ordinal) && key.Length>=16 &&
        key.StartsWith("sk-ant-",StringComparison.Ordinal)==(this==Anthropic) && key.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    internal async Task<string> Send(HttpClient? fixture,string text,string key,CancellationToken cancel)
    {
        using var request=new HttpRequestMessage(HttpMethod.Post,Endpoint);
        object payload;
        if(this==Anthropic)
        {
            request.Headers.Add("x-api-key",key);
            request.Headers.Add("anthropic-version","2023-06-01");
            payload=new {model=Model,max_tokens=1024,messages=new[]{new {role="user",content=text}}};
        }
        else
        {
            request.Headers.Authorization=new("Bearer",key);
            payload=new {model=Model,max_output_tokens=1024,input=text,store=false};
        }
        request.Content=new StringContent(JsonSerializer.Serialize(payload),Encoding.UTF8,"application/json");
        using var response=await (fixture??Client).SendAsync(request,cancel);
        response.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel));
        var root=doc.RootElement;
        if(this==Anthropic)
        {
            if(root.GetProperty("stop_reason").GetString()!="end_turn")throw new InvalidDataException();
            return ReadText(root.GetProperty("content"),"text");
        }
        if(root.GetProperty("status").GetString()!="completed")throw new InvalidDataException();
        var message=root.GetProperty("output").EnumerateArray().Single(m=>m.GetProperty("type").GetString()=="message");
        return ReadText(message.GetProperty("content"),"output_text");
    }

    static string ReadText(JsonElement content,string type)
    {
        var values=content.EnumerateArray().Where(b=>b.GetProperty("type").GetString()==type).Select(b=>b.GetProperty("text").GetString());
        var text=string.Join("\n",values);
        return string.IsNullOrWhiteSpace(text)?throw new InvalidDataException():text;
    }
}
