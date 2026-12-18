namespace Mobius;
public partial class Shell
{
    internal static string[] MissingTools(string file)
    {
        if(!File.Exists(file))return [];
        using var doc=JsonDocument.Parse(File.ReadAllBytes(file));
        if(!doc.RootElement.TryGetProperty("mcp",out var servers)||servers.ValueKind!=JsonValueKind.Array)return [];
        var dirs=(Environment.GetEnvironmentVariable("PATH")??"").Split(';').Where(d=>Path.IsPathFullyQualified(d)&&!d.StartsWith(@"\\")).ToArray();
        var missing=new List<string>();
        foreach(var server in servers.EnumerateArray())
        {
            if(!server.TryGetProperty("command",out var command) || command.GetString() is not string exe || string.IsNullOrWhiteSpace(exe))continue;
            if(exe.Contains('/')||exe.Contains('\\')||exe.Contains(':'))continue;
            var extensions=Path.HasExtension(exe)?new[]{""}:new[]{".exe",".cmd",".bat",".com"};
            if(!dirs.Any(dir=>extensions.Any(ext=>File.Exists(Path.Combine(dir,exe+ext)))))missing.Add(server.GetProperty("name").ToString());
        }
        return missing.ToArray();
    }
    async void Matrix(StackPanel panel)
    {
        var status=Txt("正在读取本机客户端…",13,"Muted");
        panel.Children.Add(status);
        try {
            var state=await Task.Run(Desk.Read);
            var missing=await Task.Run(()=>MissingTools(Path.Combine(WorkspaceImport.Current,"library.json")));
            if(page!="资源库" || !body.Children.Contains(panel))return;
            if(state.Clients.Length==0){status.Text="请先安装并打开 Codex、Claude Code、Gemini CLI 或 OpenCode。";return;}
            if(missing.Length>0)panel.Children.Add(Line("MCP 启动命令未在本机 PATH 中找到",string.Join("、",missing),Btn("检查命令",()=>Go("资源编辑"),"link")));
            var pending=state.Items.ToDictionary(x=>x,x=>x.Agents.ToHashSet());
            var table=Stack();
            var input=new TextBox{Tag="搜索资源",Text=resourceQuery,MinHeight=32};
            var pick=Picker(["全部客户端",..state.Clients]);
            var type=Picker(["全部","MCP","技能","子代理"],resourceKind);
            var header=Row(type,pick);
            var note=Single("");
            var footer=Row();
            var current=Array.Empty<Assignment>();
            var offset=0;
            void Count()=>note.Text=$"{current.Length} 项匹配  ·  {pending.Count(x=>!x.Value.SetEquals(x.Key.Agents))} 项待应用";
            void Draw()
            {
                table.Children.Clear();
                current=state.Items.Where(i=>(type.SelectedIndex<1||i.Kind==(string)type.SelectedItem) && i.Name.Contains(input.Text.Trim(),StringComparison.OrdinalIgnoreCase)).ToArray();
                var columns=Row();
                var clients=pick.SelectedIndex<1?state.Clients:new[]{(string)pick.SelectedItem};
                foreach(var id in clients)
                {
                    var label=Single(id,12,"Blue",true);
                    label.Width=78;
                    columns.Children.Add(label);
                }
                table.Children.Add(Pair(Single("资源名称",13,"Ink",true),columns));
                foreach(var item in current.Skip(offset).Take(20))
                {
                    var checks=Row();
                    foreach(var id in clients)
                    {
                        var check=Switch(item.Name+" · "+id,pending[item].Contains(id));
                        check.Click+=(_,_)=>{if(check.IsChecked==true)pending[item].Add(id);else pending[item].Remove(id);Count();};
                        checks.Children.Add(new Border{Width=78,Child=check});
                    }
                    var title=Single(item.Kind+"   "+item.Name,13,"Ink");
                    title.ToolTip=item.Name;
                    table.Children.Add(Pair(title,checks));
                }
                footer.Children.Clear();
                if(offset>0)footer.Children.Add(Btn("上一页",()=>{offset-=20;Draw();},"link"));
                if(offset+20<current.Length)footer.Children.Add(Btn("下一页",()=>{offset+=20;Draw();},"link"));
                Count();
            }
            void Batch(bool give)
            {
                if(pick.SelectedIndex<1){Notify("请先选择目标客户端。");return;}
                foreach(var item in current)
                {
                    if(give)pending[item].Add((string)pick.SelectedItem);else pending[item].Remove((string)pick.SelectedItem);
                }
                Draw();
            }
            var controls=new WrapPanel();
            controls.Children.Add(Btn("批量分配",()=>Batch(true),"soft"));
            controls.Children.Add(Btn("批量取消",()=>Batch(false),"link"));
            controls.Children.Add(Btn("预览并应用",()=>_=LocalAction(()=>ApplyScene(state,state.Items.Select(i=>i with {Agents=pending[i].ToArray()}).ToArray(),false,"检查资源分配")),"primary"));
            status.Text="勾选客户端后预览并应用。批量操作作用于所选客户端及符合名称、类型的全部资源。";
            panel.Children.Add(Block("资源分配",Pair(input,header),Pair(note,controls),table,footer));
            input.TextChanged+=(_,_)=>{offset=0;Draw();};
            pick.SelectionChanged+=(_,_)=>{offset=0;Draw();};
            type.SelectionChanged+=(_,_)=>{offset=0;Draw();};
            Draw();
        }catch(Exception){status.Text="读取失败，请刷新工作区。";}
    }
}
