using System.Runtime.InteropServices;

namespace Mobius;

internal record LocalResource(string Kind,string Name,string Source,bool Saved,bool Conflict)
{
    public string Key => Kind+":"+Name;
    public string Status => Conflict?"同名冲突":Saved?"已入库":"可导入";
}
internal record TransferResult(LocalResource[]? Rows,int Done,int Skipped);

internal static class ResourceTransfer
{
    [DllImport("Mobius.Core.dll",ExactSpelling=true)]
    static extern int MobiusResources(byte[] request,[Out] byte[] output,int capacity);

    internal static byte[] Preview(string[] keys)
    {
        var payload=JsonSerializer.SerializeToUtf8Bytes(new {Action="preview",Keys=keys});
        Array.Resize(ref payload,payload.Length+1);
        // 96 MiB of entries plus ZIP headers and compressed stream overhead.
        var output=new byte[108*1024*1024];
        int size=MobiusResources(payload,output,output.Length);
        if(size<=0)throw new InvalidDataException();
        return output[..size];
    }

    internal static TransferResult Run(string action,string[]? keys=null,string file="")
    {
        var payload=JsonSerializer.SerializeToUtf8Bytes(new {Action=action,Keys=keys,File=file});
        Array.Resize(ref payload,payload.Length+1);
        var output=new byte[action=="scan"?4*1024*1024:1024];
        int size=MobiusResources(payload,output,output.Length);
        if(size<=0)throw new InvalidDataException();
        return JsonSerializer.Deserialize<TransferResult>(output.AsSpan(0,size))??throw new InvalidDataException();
    }
}

public partial class Shell
{
    internal LocalResource[]? localRows;
    string localFilter="",localType="全部",localState="全部状态";
    bool transferBusy,transferWriting;
    string transferStatus="";
    DateTime lastScan;
    Action? refreshInventory;

    async Task RunTransfer(string action,string[]? keys=null,string path="")
    {
        if(transferBusy)return;
        transferBusy=true;
        transferWriting=action!="scan";
        transferStatus=action switch {
            "scan"=>"正在检测本机资源…", "export"=>"正在打包…", _=>"正在导入资源…"
        };
        refreshInventory?.Invoke();
        try
        {
            var result=await Task.Run(()=>ResourceTransfer.Run(action,keys,path));
            if(action=="scan")
            {
                localRows=result.Rows??[];
                lastScan=DateTime.Now;
                transferStatus="";
            }
            else
            {
                transferStatus=(action=="export"?"已导出 ":"已导入 ")+result.Done+" 项";
                if(result.Skipped>0)transferStatus+=$"，跳过 {result.Skipped} 项";
                if(action!="export")
                {
                    var summary=transferStatus;
                    try
                    {
                        localRows=(await Task.Run(()=>ResourceTransfer.Run("scan"))).Rows??[];
                        lastScan=DateTime.Now;
                        data.Items=await Task.Run(Gateway.Library);
                        data.LibraryError="";
                    }
                    catch {transferStatus=summary+"，请刷新列表";}
                }
            }
        }
        catch(Exception)
        {
            transferStatus=action switch {
                "scan"=>"读取失败，请检查资源库文件后重试。",
                "export"=>"导出失败，请检查保存位置。单文件上限 8 MiB，总计 96 MiB，可筛选后分批导出。",
                "restore"=>"导入失败，请选择有效的 Mobius 资源包并检查写入权限。",
                _=>"导入失败，请检查资源目录和写入权限。"
            };
        }
        finally
        {
            transferBusy=transferWriting=false;
            refreshInventory?.Invoke();
        }
    }

    void LocalResourcePage()
    {
        var panel=new DockPanel();
        scroll.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
        scroll.Content=panel;
        var search=new TextBox {Text=localFilter,Tag="搜索资源名称或来源",Margin=new Thickness(0,0,10,0),MinHeight=34};
        System.Windows.Automation.AutomationProperties.SetName(search,(string)search.Tag);
        var type=Picker(["全部","技能","MCP","子代理"],localType);
        var state=Picker(["全部状态","可导入","已入库","同名冲突"],localState);
        System.Windows.Automation.AutomationProperties.SetName(type,"资源类别");
        System.Windows.Automation.AutomationProperties.SetName(state,"资源状态");
        type.Margin=new Thickness(0,0,8,0);
        state.Margin=new Thickness(0);
        var list=new ListBox {
            Background=Brushes.Transparent,BorderThickness=new Thickness(0),
            ItemContainerStyle=(Style)FindResource("ResourceRowStyle"),
            ItemTemplate=(DataTemplate)FindResource("LocalResourceRow")
        };
        System.Windows.Automation.AutomationProperties.SetName(list,"本机资源筛选结果");
        VirtualizingPanel.SetIsVirtualizing(list,true);
        VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        var visible=Array.Empty<LocalResource>();
        var status=Single("",12,"Muted");
        var count=Single("",14,"Ink",true);
        var empty=Txt("",13,"Muted");
        empty.HorizontalAlignment=HorizontalAlignment.Center;
        var area=new Grid();
        area.Children.Add(list);
        area.Children.Add(empty);
        var scan=IconButton("\uE72C","重新检测本机资源",()=>_=RunTransfer("scan"));
        var import=Btn("一键导入",()=> {
            var keys=visible.Where(r=>!r.Saved && !r.Conflict).Select(r=>r.Key).ToArray();
            if(keys.Length>0)_=RunTransfer("import",keys);
        },"primary");
        var export=Btn("一键导出",()=> {
            var keys=visible.Where(r=>!r.Conflict).Select(r=>r.Key).ToArray();
            if(keys.Length==0)return;
            SelectArchive(keys);
        },"soft");
        var restore=Btn("导入资源包",()=> {
            var dialog=new Microsoft.Win32.OpenFileDialog {Title="选择 Mobius 资源包",Filter="Mobius 资源包|*.zip"};
            if(dialog.ShowDialog(this)==true)_=RunTransfer("restore",path:dialog.FileName);
        },"link");
        export.Margin=new Thickness(6,0,6,0);
        scan.Margin=new Thickness(0,0,5,0);
        var toolbar=Pair(count,Row(scan,restore,export,import));
        toolbar.Margin=Gap(10);
        var filters=Pair(search,Row(type,state));
        filters.Margin=Gap(9);
        var note=Txt("按筛选结果批量操作，跳过同名冲突。导入后在资源管理中分配，MCP 默认停用。",12,"Muted");
        var head=Frame(Stack(toolbar,filters,note),"Field",12);
        head.Margin=Gap(9);
        var top=Stack(head,status);
        top.Margin=Gap(8);
        DockPanel.SetDock(top,Dock.Top);
        panel.Children.Add(top);
        var results=Frame(area,"Field",6);
        panel.Children.Add(results);
        // Keep the live editor and recycled rows mounted during a theme change.
        foreach(var frame in new[]{head,results})
        {
            frame.SetResourceReference(Border.BackgroundProperty,"Field");
            frame.SetResourceReference(Border.BorderBrushProperty,"White");
        }
        foreach(var label in new[]{note,status,empty})label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        count.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
        import.SetResourceReference(Button.BackgroundProperty,"Selected");
        export.SetResourceReference(Button.BackgroundProperty,"Soft");
        foreach(var button in new[]{import,export,restore})
            button.SetResourceReference(Button.ForegroundProperty,button==restore?"Blue":"Primary");
        if(scan.Content is Viewbox {Child:System.Windows.Shapes.Path icon})
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"Muted");
        void Filter()
        {
            localFilter=search.Text.Trim();
            localType=(string)type.SelectedItem;
            localState=(string)state.SelectedItem;
            var next=(localRows??[]).Where(r=>(localType=="全部" || localType==r.Kind) &&
                (localState=="全部状态" || localState==r.Status) &&
                (r.Name.Contains(localFilter,StringComparison.OrdinalIgnoreCase) || r.Source.Contains(localFilter,StringComparison.OrdinalIgnoreCase))).ToArray();
            if(!visible.SequenceEqual(next))
            {
                visible=next;
                list.ItemsSource=visible;
                if(visible.Length>0)list.ScrollIntoView(visible[0]);
            }
            int ready=visible.Count(r=>!r.Saved && !r.Conflict);
            int available=visible.Count(r=>!r.Conflict);
            count.Text=$"共 {visible.Length} 项  ·  可导入 {ready} 项";
            import.IsEnabled=!transferBusy && ready>0;
            export.IsEnabled=!transferBusy && available>0;
            restore.IsEnabled=scan.IsEnabled=!transferBusy;
            import.ToolTip=$"复制当前筛选中的 {ready} 项到资源库";
            export.ToolTip=$"导出当前筛选中的 {available} 项，含技能附带文件。MCP 环境变量和请求头的值会清空。";
            status.Text=transferStatus.Length>0?transferStatus:$"技能 {visible.Count(r=>r.Kind=="技能")}    MCP {visible.Count(r=>r.Kind=="MCP")}    子代理 {visible.Count(r=>r.Kind=="子代理")}    同名冲突 {visible.Length-available}";
            empty.Text=transferBusy?"":localRows is {Length:>0}?"没有匹配项，请调整筛选条件。":"未找到可用资源，点击圆箭头重新检测。";
            empty.Visibility=visible.Length==0?Visibility.Visible:Visibility.Collapsed;
            if(lastScan!=default && page=="本机资源")stamp.Text=$"检测于 {lastScan:HH:mm:ss}   ";
        }
        search.TextChanged+=(_,_)=>Filter();
        type.SelectionChanged+=(_,_)=>Filter();
        state.SelectionChanged+=(_,_)=>Filter();
        refreshInventory=Filter;
        Filter();
        if(!PreviewData && (localRows==null || DateTime.Now-lastScan>TimeSpan.FromSeconds(30)))_=RunTransfer("scan");
    }
}
