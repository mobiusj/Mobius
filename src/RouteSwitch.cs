namespace Mobius;

internal sealed record RouteSwitch(NetworkInfo Network,Selector Group,string Node,Guid Subscription,
    ProxyLease Lease,ProxyLease.Settings Settings,bool Owned)
{
    internal static RouteSwitch Preview(NetworkInfo network,Selector group,string node,ProxyLease lease)=>
        new(network,group,node,SubscriptionFile.Active,lease,lease.Current,lease.Active);

    internal string Impact
    {
        get
        {
            string proxy=Owned?"系统代理由 Mobius 管理，遵循 Windows 代理的应用也会受影响。":
                ProxyLease.HasOtherProxy(Settings)?"检测到其他系统代理，可能与本地线路冲突。遵循 Windows 代理的应用仍受原设置管理。":"系统代理未启用。";
            string tun=Network.Tun?"TUN 已开启，系统路由覆盖的应用也可能受影响。请检查其他客户端的 TUN 冲突。":"Mobius TUN 已关闭，其他客户端的 TUN 状态未知。";
            string mode=Network.Mode switch {
                "direct"=>"当前为直连模式，切换只保存选择。",
                "global" when Group.Name!="GLOBAL"=>"全局模式由 GLOBAL 组决定实际线路。",
                _=>"所有通过本地代理服务命中此组的应用和项目，新连接都可能受影响。"
            };
            return $"{Group.Name}　{Group.Current} → {Node}\n{mode}\n{proxy} {tun}\n仅更改此组。可重新选回原节点。系统代理和 TUN 需在网络设置另行确认。";
        }
    }

    internal async Task<string> Apply(Func<bool> allowed)
    {
        using var api=Clash.Connect();
        var live=await api.Read();
        var group=live.Groups.FirstOrDefault(g=>g.Name==Group.Name);
        if(!allowed() || Network.Generation!=LocalNetwork.Generation || SubscriptionFile.Active!=Subscription ||
            Settings!=Lease.Current || Owned!=Lease.Active || live.Tun!=Network.Tun || live.Mode!=Network.Mode ||
            live.Port!=Network.Port || group==null || group.Current!=Group.Current || group.Kind!=Group.Kind ||
            !group.Options.SequenceEqual(Group.Options) || !group.Options.Contains(Node))
            throw new IOException("项目、线路或代理状态已变更，请刷新后重新预览。");
        await api.Change(Group.Name,Node);
        if(!(await api.Read()).Groups.Any(g=>g.Name==Group.Name && g.Current==Node) || LocalNetwork.Generation!=Network.Generation)
            throw new IOException("节点回读不一致，请刷新核对当前节点后再决定是否选回原节点。");
        return "已切换节点并已回读。";
    }
}
