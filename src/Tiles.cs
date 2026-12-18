namespace Mobius;

public partial class Shell
{
    readonly record struct Tone(string Ink, string Paper);
    static readonly Tone Azure = new("#1558C5", "#D9EAFF"), Sky = new("#1262B0", "#DDF1FF"),
        Plum = new("#5740B8", "#E7E4FF"), Cobalt = new("#2245B6", "#DFE8FF"),
        Indigo = new("#3845B1", "#E1E5FF"), Rose = new("#BA3458", "#FFE5EA"),
        Cyan = new("#006E94", "#D1F3FF"), Ocean = new("#025DA1", "#D5EFFF");

    static TextBlock Single(string text,double size=12,string ink="Muted",bool bold=false)
    {
        var label=Txt(text,size,ink,bold);
        label.TextWrapping=TextWrapping.NoWrap;
        label.TextTrimming=TextTrimming.CharacterEllipsis;
        return label;
    }

    static Button Clickable(FrameworkElement content,string description,Action open,int padding=12)
    {
        var button=Btn(content,open);
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.Padding=new Thickness(padding);
        button.ToolTip=description;
        button.VerticalContentAlignment=VerticalAlignment.Top;
        System.Windows.Automation.AutomationProperties.SetName(button,description);
        return button;
    }

    static DockPanel WithIcon(Tone tone,string glyph,FrameworkElement text)
    {
        var icon=Frame(Glyph(glyph,17,tone.Ink),tone.Paper,0,9);
        icon.Width=icon.Height=36;
        icon.BorderBrush=ColorOf("White");
        icon.BorderThickness=new Thickness(1);
        icon.VerticalAlignment=VerticalAlignment.Center;
        icon.Margin=new Thickness(0,0,11,0);
        var content=new DockPanel();
        content.Children.Add(icon);
        content.Children.Add(text);
        return content;
    }

    static Button Tile(Tone tone,string glyph,string label,string value,string hint,Action open)
    {
        var lines=Stack(Single(label,12.5),Single(value,20,tone.Ink,true),Single(hint,11.5));
        var button=Clickable(WithIcon(tone,glyph,lines),$"{label} · {value} · {hint}",open);
        button.MinHeight=91;
        return button;
    }

    static Button Jump(Tone tone,string glyph,string label,string hint,Action open)
    {
        var lines=Stack(Single(label,13,"Ink",true),Single(hint,11.5));
        var button=Clickable(Pair(WithIcon(tone,glyph,lines),Glyph("\uE76C",11,"Muted")),
            $"{label} · {hint}",open,8);
        button.BorderThickness=new Thickness(0);
        button.Background=Brushes.Transparent;
        return button;
    }

    static UniformGrid Tiles(params Button[] tiles)
    {
        var grid=new UniformGrid { Columns=4, Margin=new Thickness(-5,-5,-5,7) };
        foreach(var tile in tiles)
        {
            tile.Margin=new Thickness(5);
            grid.Children.Add(tile);
        }
        grid.SizeChanged+=(_,_)=>grid.Columns=grid.ActualWidth<824 ? 2 : 4;
        return grid;
    }

    static Border Block(string title,params UIElement[] children)
    {
        var header=Txt(title,14,"Ink",true);
        header.Margin=new Thickness(6,0,0,5);
        var panel=Stack(header);
        foreach(var item in children) panel.Children.Add(item);
        return Frame(panel,"Field",10);
    }

    static Grid Meter(double fraction,Tone tone)
    {
        var grid=new Grid { Background=ColorOf("#DBE8FF"),Height=5,Margin=new Thickness(0,5,0,3) };
        fraction=Math.Clamp(fraction,0,1);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(fraction,GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(1-fraction,GridUnitType.Star) });
        grid.Children.Add(new Border { Background=ColorOf(tone.Ink), CornerRadius=new CornerRadius(3) });
        return grid;
    }

    Button Target(Tone tone,string pageKey,string title,string hint) =>
        Jump(tone,Area(pageKey).Icon,title,hint,()=>Go(pageKey));

    Button GatewayTile() => Tile(Ocean,Area("网关").Icon,"模型网关",data.Stats==null?"未连接":"已连接",
        data.Port>0 ? $"127.0.0.1:{data.Port}" : "查看接入设置",()=>Go("网关管理"));

    Button NetworkTile() => Tile(Indigo,Area("Clash").Icon,"Clash 线路",
        data.Network is NetworkInfo network?Mode(network.Mode):"待启动",
        data.Network==null?"导入或启动线路":$"{data.Network.Groups.Length} 个代理组",()=>Go("Clash"));

    Button ResourceTile() => Tile(Cobalt,Area("资源库").Icon,"共享资源",data.Items?.Count.ToString("N0")??"—",
        data.Items==null?"查看资源库":$"已分配 {data.Items.Count(x=>x.Targets.Length>0)} 项",()=>Go("资源编辑"));
}
