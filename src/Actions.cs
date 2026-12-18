namespace Mobius;

public partial class Shell
{

    async Task Perform(Func<Task<string>> operation)
    {
        if (writing || loading) { Notify("正在刷新，请稍后重试"); return; }
        writing = true;
        layout.IsEnabled = false;
        Notify("正在执行并核对结果…");
        try
        {
            var message=await Task.Run(operation);
            Notify(message);
            LocalNetwork.Record(message);
        }
        catch (Exception error)
        {
            var text = error.GetType()==typeof(IOException) ? error.Message : Report.Error(error);
            Notify($"操作未完成 · {text}");
            LocalNetwork.Record("操作失败 · "+Report.Error(error));
        }
        finally { writing = false; layout.IsEnabled = true; }
        await RefreshNetwork();
    }

    async Task RefreshNetwork()
    {
        loading=true;
        try
        {
            data.Network=LocalNetwork.Running?await Task.Run(async ()=> {
                using var core=Clash.Connect();
                return await core.Read();
            }):null;
            data.NetworkError="";
        }
        catch(Exception ex)
        {
            data.Network=null;
            data.NetworkError=Report.Error(ex);
        }
        finally {loading=false;}
        if(workspace.Visibility!=Visibility.Visible && (Area(page)==Area("Clash") || page is "总览" or "网关" or "诊断"))
        {
            Render();
            if(Area(page)==Area("Clash"))stamp.Text=$"更新于 {DateTime.Now:HH:mm:ss}   ";
        }
    }

    static ComboBox Picker(IEnumerable<string> values,string? current=null)
    {
        var box = new ComboBox { ItemsSource = values.ToList(), MaxDropDownHeight = 310, MinWidth = 100 };
        if (current != null) box.SelectedItem = current;
        else box.SelectedIndex = 0;
        return box;
    }

    void ImportNetwork()
    {
        var picker=new Microsoft.Win32.OpenFileDialog { Title="导入线路文件", Filter="Clash 线路文件|*.yaml;*.yml" };
        if(picker.ShowDialog(this)==true) _=Perform(()=>SubscriptionFile.Import(picker.FileName));
    }

    async void OpenNetworkSettings()
    {
        try
        {
            await NavigateManager("settings");
            if(page=="网关设置") await browser!.ExecuteScriptAsync("openSettingsAt(null,'network')");
        }
        catch(Exception) { Notify("无法打开网络设置，请刷新后重试。"); }
    }

    static Task<string> StartSavedNetwork()
    {
        var id=SubscriptionFile.Active;
        if(id!=Guid.Empty && SubscriptionFile.List().Any(entry=>entry.Id==id))
            return SubscriptionFile.Load(id).Apply();
        return LocalNetwork.Start(LocalNetwork.Profile);
    }

    async Task ChangeLocalNetwork(string? file)
    {
        if(writing || loading)return;
        await Perform(async ()=> {
            if(file==LocalNetwork.Profile)return await StartSavedNetwork();
            if(file!=null)return await LocalNetwork.Start(file);
            LocalNetwork.Stop();
            return "内置线路已停止";
        });
    }

}

