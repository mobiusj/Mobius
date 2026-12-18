namespace Mobius;

public partial class Shell
{
    Guid? accessSelection;

    void ExternalAccessPage()
    {
        Add(UpdateCard());
        DirectorySettings();
        var panel=Card("项目权限");
        try
        {
            var items=Projects.Recent;
            if(items.Count==0)panel.Children.Add(Txt("尚无项目。添加后可在项目的数据权限中逐项授权。",13,"Muted"));
            else
            {
                var project=items.FirstOrDefault(p=>p.Id==accessSelection)??items[0];
                var grants=Projects.Permissions(project);
                var selector=Picker(items.Select((p,i)=>$"{i+1}  ·  {p.ClientName}  ·  {p.Alias}"));
                selector.SelectedIndex=items.ToList().IndexOf(project);
                selector.Margin=new Thickness(0,10,0,5);
                System.Windows.Automation.AutomationProperties.SetName(selector,"选择要撤回权限的项目");
                selector.SelectionChanged+=(_,_)=> {
                    if(!selector.IsVisible || selector.SelectedIndex<0)return;
                    accessSelection=items[selector.SelectedIndex].Id;
                    Render();
                };
                panel.Children.Add(selector);
                if(items.Count(p=>p.Client==project.Client && p.Alias==project.Alias)>1)
                    panel.Children.Add(Txt(DirectoryLabel(project.Directory),12,"Muted"));
                void Permission(ProjectPermission permission,string name,string detail)
                {
                    var allowed=grants.Contains(permission);
                    var action=Btn("撤回"+name,()=> {
                        if(HideProjects || page!="外部访问" || !selector.IsVisible)return;
                        try
                        {
                            Projects.SetPermission(project,permission,false);
                            Render();
                            Notify("已撤回"+name+"。已发出的数据无法收回。");
                        }
                        catch(Exception){Notify("未能撤回，请检查本机存储权限后重试。");}
                    },"link");
                    panel.Children.Add(Line(name+(allowed?" · 已允许":" · 未允许"),detail,allowed?action:new Border()));
                }
                Permission(ProjectPermission.ExternalSend,"外部发送","只发送当次确认的内容。已发送的数据无法收回。");
                Permission(ProjectPermission.ActiveTest,"主动测试","需同时允许外部发送，并在操作前确认目标。模型测试可能计费。");
            }
        }
        catch(Exception){panel.Children.Add(Txt("暂时无法读取权限，请检查本机存储后重试。"));}
        var info=Card("谁会收到数据");
        info.Children.Add(Txt("浏览本地统计无需联网。项目权限仅控制 Mobius 的项目操作，独立客户端沿用自己的设置。",12,"Muted"));
        var details=new UniformGrid {Columns=2,Margin=new Thickness(-6,6,-6,0)};
        details.SizeChanged+=(_,_)=>details.Columns=details.ActualWidth<730?1:2;
        info.Children.Add(details);
        void Detail(string title,string note)
        {
            var item=Line(title,note,new Border());
            item.Margin=new Thickness(6,0,6,0);
            details.Children.Add(item);
        }
        Detail("官方授权","官方客户端向 OpenAI 或 Anthropic 提交登录凭证以核实账号，授权本身不调用模型。");
        Detail("模型调用","选定的供应商接收认证信息、模型和输入内容，可能消耗订阅额度或产生费用。");
        Detail("在线发现","插件目录、共享路由目录和 models.dev 可见查询和出口 IP。刷新模型时，供应商可能收到凭证和自定义请求头，按其规则计费。");
        Detail("订阅刷新","官方平台接收授权信息并返回额度。线路订阅方收到订阅地址和访问参数，消耗网络流量。");
        Detail("线路测速","选定的节点转发测试请求，目标站点可见出口 IP。消耗网络流量，不调用模型。");
        Detail("外部工具","安装依赖时 npm 接收包名。Context7 测试时 Upstash 接收预览的查询，可能消耗服务额度。");
    }
}
