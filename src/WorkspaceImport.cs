using System.Text.Json.Nodes;
namespace Mobius;

internal static class WorkspaceImport
{
    internal static string Current=>Path.Combine(Environment.GetEnvironmentVariable("USERPROFILE")!,".config","mobius");
    internal static string Old=>Path.Combine(Path.GetDirectoryName(Current)!,"magpie");
    internal static void Initialize(string source,string target,bool providers,bool resources,bool groups,bool accounts)
    {
        if(Directory.Exists(target))return;
        var stage=Directory.CreateDirectory(target+".import-"+Guid.NewGuid().ToString("N")).FullName;
        JsonObject Read(string file)
        {
            var path=Path.Combine(source,file);
            return File.Exists(path)?JsonNode.Parse(File.ReadAllBytes(path))!.AsObject():new();
        }
        void Save(string name,JsonObject obj)=>File.WriteAllBytes(Path.Combine(stage,name),JsonSerializer.SerializeToUtf8Bytes(obj));
        try
        {
            var prefs=new JsonObject { ["noAccountDiscovery"]=true };
            if(groups)
            {
                var prior=Read("settings.json");
                foreach(var key in new[]{"lang","theme","groupSink","groupFirstToken","groupPatience","hiddenModels","orderedModels"})
                    if(prior.ContainsKey(key))prefs[key]=prior[key]?.DeepClone();
            }
            Save("settings.json",prefs);
            if(groups || providers)
            {
                var data=Read("providers.json");
                if(!groups)data.Remove("groups");
                if(!providers)data=new JsonObject { ["groups"]=data["groups"]?.DeepClone(), ["providers"]=new JsonArray() };
                Save("providers.json",data);
            }
            if(resources)
            {
                var entries=Read("library.json");
                var library=new JsonObject();
                foreach(var key in new[]{"mcp","skills","subagents"})
                {
                    if(entries[key] is not JsonArray items)continue;
                    foreach(var item in items.OfType<JsonObject>())item.Remove("agents");
                    library[key]=items.DeepClone();
                }
                Save("library.json",library);
                var from=Path.Combine(source,"library");
                if(Directory.Exists(from))CopyTree(from,Path.Combine(stage,"library"));
            }
            if(accounts && File.Exists(Path.Combine(source,"logins.json")))
                File.Copy(Path.Combine(source,"logins.json"),Path.Combine(stage,"logins.json"));
            Directory.Move(stage,target);
        }
        finally { if(Directory.Exists(stage))Directory.Delete(stage,true); }
    }
    static void CopyTree(string from,string to)
    {
        if(File.GetAttributes(from).HasFlag(FileAttributes.ReparsePoint))return;
        Directory.CreateDirectory(to);
        foreach(var entry in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            if(entry.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
            var target=Path.Combine(to,entry.Name);
            if(entry is DirectoryInfo)CopyTree(entry.FullName,target);
            else File.Copy(entry.FullName,target);
        }
    }
}
public partial class Shell
{
    internal static bool PrepareWorkspace()
    {
        var source=WorkspaceImport.Old;
        var target=WorkspaceImport.Current;
        if(Directory.Exists(target))return true;
        var providers=Switch("供应商",true);
        var resources=Switch("资源库",true);
        var groups=Switch("路由组",true);
        var accounts=Switch("账号授权",false);
        bool copy=false;
        if(new[]{"settings.json","providers.json","library.json","logins.json"}.Any(name=>File.Exists(Path.Combine(source,name))))
        {
            var win=new Window {Title="Mobius · 独立工作区",Width=530,SizeToContent=SizeToContent.Height,
                Background=ColorOf("Paper"),WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize};
            var content=Stack(Txt("从旧工作区导入",21,"Ink",true),Txt("选择要从 Magpie 复制的内容。导入后，两个工作区各自保存。",13,"Muted"),
                Line("供应商与模型","包含已保存的接口密钥",providers),Line("资源库","技能、MCP 和子代理，导入后重新分配",resources),
                Line("路由组与偏好","包括语言和主题",groups),Line("账号授权","部分订阅可能需要重新登录",accounts),
                Pair(Btn("全新开始",()=>win.DialogResult=true,"soft"),Btn("导入所选配置",()=> {copy=true;win.DialogResult=true;},"primary")));
            content.Margin=new Thickness(23,8,23,23);
            DialogSurface(win,content);
            if(win.ShowDialog()!=true)return false;
        }
        try
        {
            WorkspaceImport.Initialize(source,target,copy && providers.IsChecked==true,copy && resources.IsChecked==true,
                copy && groups.IsChecked==true,copy && accounts.IsChecked==true);
            return true;
        }
        catch(Exception){MessageBox.Show("创建工作区失败，请检查配置文件和目录权限后重新打开 Mobius。","Mobius");return false;}
    }
}
