using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Mobius;

public partial class Shell
{
    StackPanel ArchivePage(string title)
    {
        refreshInventory=null;
        scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        scroll.Content=body;
        body.Children.Clear();
        scroll.ScrollToHome();
        return Card(title,Btn("取消导出",Render,"link"));
    }

    void SelectArchive(string[] keys)
    {
        var panel=ArchivePage("完整 ZIP · 选择要分享的资源");
        panel.Children.Add(Txt("包含技能正文和附件、子代理提示词、MCP 命令和参数。请仅选择允许分享的资源。仅需名称和模型偏好可在场景工作台分享模板。"));
        var chosen=new HashSet<string>();
        var status=Txt("请选择资源",13,"Muted");
        var preview=Btn("预览所选内容",()=>_=LocalAction(async ()=> {
            var selected=chosen.ToArray();
            if(selected.Length==0 || !panel.IsVisible)return;
            status.Text="正在检查内容…";
            try
            {
                var archive=await Task.Run(()=>ArchiveSnapshot.Scan(selected));
                if(panel.IsVisible)ShowArchive(archive);
            }
            catch(Exception){status.Text="请检查来源与权限，单文件上限 8 MiB，总计 96 MiB。";}
        }),"primary");
        preview.IsEnabled=false;
        panel.Children.Add(Pair(status,preview));
        foreach(var key in keys)
        {
            var choice=Switch(key,false);
            choice.Content=key;
            void Update(object sender,RoutedEventArgs args)
            {
                if(choice.IsChecked==true)chosen.Add(key);
                else chosen.Remove(key);
                preview.IsEnabled=chosen.Count>0;
                status.Text=$"已选择 {chosen.Count} 项";
            }
            choice.Checked+=Update;
            choice.Unchecked+=Update;
            panel.Children.Add(choice);
        }
    }

    sealed record ArchiveSnapshot(byte[] Bytes,string[] Keys,string Digest,string[] Files,string[] Warnings,string[] Binary)
    {
        static readonly Regex Risk=new(@"(?i)(?:\b(?:sk-|ghp_|github_pat_|Bearer\s+|-----BEGIN [A-Z ]*PRIVATE KEY)|\b[a-z]:[\\/]|\\\\|/(?:Users|home|root)/|\S@\S+\.\w+|(?:password|token|secret|authorization|api[-_]?key)\s*[:=\s]+\S|https?://(?:localhost|127\.|10\.|192\.168\.|172\.(?:1[6-9]|2\d|3[01])\.))",
            RegexOptions.NonBacktracking,TimeSpan.FromSeconds(3));

        static readonly Regex SensitiveKey=new(@"(?i)(?:password|passwd|token|secret|authorization|api[-_]?key|private[-_]?key|access[-_]?key|cookie|credentials?)\z",
            RegexOptions.NonBacktracking|RegexOptions.CultureInvariant);
        static readonly Regex QuotedValue=new(@"(?i)(?:password|passwd|token|secret|authorization|api[-_]?key|private[-_]?key|access[-_]?key|cookie|credentials?)['""]?\s*[:=]\s*(?:['""][^'""]|[^'""\s])",
            RegexOptions.NonBacktracking|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(3));

        static bool UnsafeJson(JsonElement element)
        {
            switch(element.ValueKind)
            {
                case JsonValueKind.Array:
                    return element.EnumerateArray().Any(UnsafeJson);
                case JsonValueKind.Object:
                    foreach(var property in element.EnumerateObject())
                    {
                        var value=property.Value;
                        if(SensitiveKey.IsMatch(property.Name) && value.ValueKind!=JsonValueKind.Null &&
                            !(value.ValueKind==JsonValueKind.String && value.GetString()==""))return true;
                        if(Risk.IsMatch(property.Name) || UnsafeJson(value))return true;
                    }
                    return false;
                case JsonValueKind.String:
                    var text=element.GetString()!;
                    return Risk.IsMatch(text) || QuotedValue.IsMatch(text);
                default:return false;
            }
        }

        static bool UnsafeAttachment(string name,string? text)
        {
            if(Risk.IsMatch(name) || Path.GetFileName(name).ToLowerInvariant() is ".netrc" or "_netrc" or ".pypirc" or
                "credentials" or "credentials.json" or "auth.json" or "id_rsa" or "id_ed25519" or ".git-credentials")return true;
            if(name.EndsWith(".json",StringComparison.OrdinalIgnoreCase))
            {
                if(text==null)return true;
                try
                {
                    using var document=JsonDocument.Parse(text.TrimStart('\uFEFF'));
                    return UnsafeJson(document.RootElement);
                }
                catch(JsonException){return true;}
            }
            return text!=null && (Risk.IsMatch(text) || QuotedValue.IsMatch(text));
        }

        internal static ArchiveSnapshot Scan(string[] keys)
        {
            var bytes=ResourceTransfer.Preview(keys);
            using var pack=new ZipArchive(new MemoryStream(bytes));
            var warnings=new List<string>();
            var binary=new List<string>();
            foreach(var entry in pack.Entries)
            {
                string? text=Text(entry);
                if(text==null)binary.Add(entry.FullName);
                if(UnsafeAttachment(entry.FullName,text))warnings.Add(entry.FullName);
            }
            return new(bytes,keys,ProjectResource.Hash(bytes),pack.Entries.Select(e=>e.FullName).ToArray(),warnings.ToArray(),binary.ToArray());
        }

        static byte[] Read(ZipArchiveEntry entry)
        {
            using var source=entry.Open();
            var data=new byte[entry.Length];
            source.ReadExactly(data);
            return data;
        }
        static string? Text(ZipArchiveEntry entry)
        {
            var data=Read(entry);
            try
            {
                var text=new UTF8Encoding(false,true).GetString(data);
                return text.Contains('\0')?null:text;
            }
            catch(DecoderFallbackException){return null;}
        }
        internal string View(string file)
        {
            using var archive=new ZipArchive(new MemoryStream(Bytes));
            var entry=archive.GetEntry(file)??throw new InvalidDataException();
            return Text(entry)??$"二进制附件 · {entry.Length} 字节 · 无法自动检查隐私，请先自行核对\nSHA-256 {ProjectResource.Hash(Read(entry))}";
        }
    }

    void ShowArchive(ArchiveSnapshot archive)
    {
        var panel=ArchivePage("完整 ZIP · 核对正文和附件");
        panel.Children.Add(Txt("ZIP SHA-256 "+archive.Digest,12,"Muted"));
        var files=Picker(archive.Files,"mobius.json");
        var viewer=new TextBox {IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Height=245,
            VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        async void Read()
        {
            if(files.SelectedItem is not string file)return;
            viewer.Text="正在读取…";
            try
            {
                var text=await Task.Run(()=>archive.View(file));
                if(file==files.SelectedItem as string)viewer.Text=text;
            }
            catch(Exception){viewer.Text="读取失败，请重新预览。";}
        }
        files.SelectionChanged+=(_,_)=>Read();
        Read();
        panel.Children.Add(files);
        panel.Children.Add(viewer);
        if(archive.Warnings.Length>0)
        {
            panel.Children.Add(Txt("隐私风险 · 疑似凭证、邮箱、私人路径或无法检查的 JSON。请取消并移除敏感内容后重新预览。\n"+string.Join("、",archive.Warnings)));
            return;
        }
        panel.Children.Add(Txt("已过滤环境变量与请求头值、.env 和常见密钥文件。请逐个检查命令、正文与附件，确认可分享。",12,"Muted"));
        var save=Btn("保存完整 ZIP",()=>_=LocalAction(async ()=> {
            if(!panel.IsVisible)return;
            var dialog=new Microsoft.Win32.SaveFileDialog {Title="保存到新文件",Filter="Mobius 资源包|*.zip",FileName=$"Mobius-资源-{DateTime.Now:yyyyMMdd-HHmmss}.zip"};
            string? path=PreviewData && IsolatedDirectory!=null?Path.Combine(IsolatedDirectory,"resources.zip"):dialog.ShowDialog(this)==true?dialog.FileName:null;
            if(path==null)return;
            if(File.Exists(path)){Notify("文件已存在，请另选新文件。");return;}
            var current=await Task.Run(()=>ResourceTransfer.Preview(archive.Keys).SequenceEqual(archive.Bytes));
            if(!current){Notify("来源已变化，请取消并重新预览。");return;}
            await Task.Run(()=>SaveExport(path,archive.Bytes));
            transferStatus=$"已导出 {archive.Keys.Length} 项 · 已核对 ZIP 内容";
            if(page=="本机资源")Render();
        }),"primary");
        if(archive.Binary.Length>0)
        {
            save.IsEnabled=false;
            panel.Children.Add(Txt("二进制附件无法自动检查隐私，请先自行核对。\n"+string.Join("、",archive.Binary)));
            panel.Children.Add(Btn("允许包含二进制附件",()=>save.IsEnabled=true,"soft"));
        }
        panel.Children.Add(save);
    }
}
