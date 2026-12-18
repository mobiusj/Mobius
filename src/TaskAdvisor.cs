using System.Globalization;

namespace Mobius;

internal sealed record AdvisorQuery(ProjectWorkspace Project,TaskKind Kind,RankMetric Metric,decimal? Budget,int Minutes,AccountBinding? Account)
{
    internal string Provider=>Project.Client=="claude"?"Anthropic":"OpenAI";

    internal static string? ModelExclusion(ProjectWorkspace project,string model)
    {
        if(!ProjectScope.ValidModel(model) || model.Contains("sk-"))return "请输入公开模型标识";
        bool claude=model.StartsWith("claude-") || model.StartsWith("sonnet") || model.StartsWith("opus") || model.StartsWith("haiku");
        return claude!=(project.Client=="claude")?"固定供应商不匹配":null;
    }

    internal string? Exclusion(string model,ModelRank? rank)
    {
        if(ModelExclusion(Project,model) is {} problem)return problem;
        if(Budget!=null && rank?.CostUsd==null)return "成本待核实，无法核对预算";
        if(rank?.CostUsd>Budget)return "超出预算";
        return null;
    }

    internal Advice Evaluate(ProjectCatalog projects,Report report,string wallet,DateTimeOffset now,string? isolated,string? group)
    {
        var details=new List<string>();
        var block=CheckEnvironment(projects,isolated,details);
        details.Add(Route(projects,report.Network,group));
        var quota=CheckWallet(report,wallet,now,details);
        block??=quota;
        var fixedModel=projects.FixedModel(Project);
        if(fixedModel!=null)details.Add("并列优先 · "+fixedModel+"（在个人模型榜更改）");
        var history=ModelRank.Summarize(projects.ModelHistory(),Kind);
        var ranked=ModelRank.Order(history,Metric,fixedModel);
        var eligible=ranked.Select(r=>r.Model).ToHashSet();
        var rows=new List<AdviceRow>();
        foreach(var rank in ranked.Concat(history.Where(item=>!eligible.Contains(item.Model))))
        {
            string? reason=rank.Count<ModelRank.Minimum?"同类任务不足 5 项":!eligible.Contains(rank.Model)?"缺少偏好指标":null;
            rows.Add(new(rank,block??Exclusion(rank.Model,rank)??reason));
        }
        return new(rows,string.Join("\n",details),block);
    }

    string? CheckEnvironment(ProjectCatalog projects,string? isolated,List<string> details)
    {
        if(projects.Recent.FirstOrDefault()!=Project || ProjectAccounts.Read(projects,Project).Selected!=Account)
            return "项目或固定账号已变更，请返回项目重新选择";
        if(!projects.Allows(Project,ProjectPermission.ExternalSend))return "外部发送未允许，请先核对数据权限";
        if(ProjectDirectory.Inspect(Project.Root)!=Project.Directory)return "项目目录已变化，请重新定位";
        try
        {
            if(new ProjectScope(projects,isolated).HasServiceOverride(Project))
                return "客户端接入由网关或其他供应商管理，无法保证固定账号与服务。请先核对客户端接入。";
        }
        catch(FileNotFoundException){return "未找到 "+Project.ClientName+"，请先安装官方客户端";}
        var requirement=projects.TaskRequirement(Project);
        if(requirement!=TaskTool.None)details.Add("Context7 · "+ProjectEnvironment.RequirementName(requirement)+" · 客户端实际加载待核实");
        if(requirement==TaskTool.Required)
        {
            try
            {
                var tool=ProjectTools.Inspect(Project,projects);
                if(tool?.Node==null)return "缺少必需工具 Context7 或 Node，请验证工具";
                projects.CheckToolAccess(Project,tool,false);
                bool copy=Project.Client=="codex" && projects.CheckedTool(Project,tool)!=null;
                if(!copy && (tool.Missing || tool.ProjectOnly))return "缺少必需工具 Context7 依赖，请验证工具";
            }
            catch(UnauthorizedAccessException){return "必需工具缺少启动权限，请核对数据权限";}
            catch(Exception){return "必需工具来源或依赖已变化，请验证工具";}
        }
        try {ResourceLaunch.Check(projects,Project);}
        catch(ScopeFailure){return "项目资源或权限已变化，请核对必需资源与分配";}
        return null;
    }

    string Route(ProjectCatalog projects,NetworkInfo? network,string? preferred)
    {
        var site=Project.Client=="claude"?"Claude":"ChatGPT";
        var missing=site+" · 线路待核实，可在「线路比较」手动测速";
        try
        {
            if(network==null || network.Generation!=LocalNetwork.Generation || network.Mode=="direct")return missing;
            var group=network.Groups.FirstOrDefault(g=>g.Name==(network.Mode=="global"?"GLOBAL":preferred))??network.Groups.FirstOrDefault();
            if(group==null || network.Groups.Any(g=>g.Name==group.Current))return missing;
            var subscription=SubscriptionFile.Active;
            if(subscription==Guid.Empty)return missing;
            var route=ProjectCatalog.RouteHistory(projects.Diagnostics(Project),subscription,group.Current,site);
            if(route==null)return missing;
            var delay=route.MedianMs is {} ms?$"{ms:0.#} ms":"无成功样本";
            return $"{site} 首页 · 所选节点历史 {route.Latest.At.LocalDateTime:MM-dd HH:mm} · 样本 {route.Count} · 失败率 {100*route.FailureRate:0}% · 中位 {delay} · 实际路径待核实";
        }
        catch(IOException){return missing;}
        catch(UnauthorizedAccessException){return missing;}
    }

    string? CheckWallet(Report report,string wallet,DateTimeOffset now,List<string> details)
    {
        var services=(report.Subscriptions??[]).Where(a=>a.Provider==Project.Client).ToArray();
        var other=Project.Client=="codex"?"claude":"codex";
        var alternate=(report.Subscriptions??[]).Where(a=>a.Provider==other).ToArray();
        if(alternate.Length>0 && alternate.All(a=>!a.Enabled))details.Add((other=="claude"?"Claude":"ChatGPT")+" · 已禁用");
        var matches=services.Where(a=>Account!=null && a.LoginReference==Account.Reference).ToArray();
        if(matches.Any(a=>!a.Enabled))return "固定账号已禁用";
        if(services.Length>0 && services.All(a=>!a.Enabled))return "当前服务已禁用";
        if(matches.Length!=1 || matches[0].Reference==null || report.AccountError.Length>0 || report.QuotaError.Length>0)
        {
            details.Add("额度待核实 · 钱包账号未唯一匹配");
            return null;
        }
        var quotas=report.Quotas??[];
        var ledger=WalletLedger.Read(wallet);
        bool found=false;
        foreach(var quota in quotas.Where(q=>q.Owner(report)==matches[0]))
        {
            foreach(var window in quota.Windows)
            {
                found=true;
                if(quota.Failed || quota.ReadAt is not {} at || at>now || window.Reset is not {} end || end<=now ||
                    window.Remaining is not {} left || !WalletLedger.Unique(quotas,quota,window))
                {
                    details.Add("额度待核实 · 采样失败、重复或已重置");
                    continue;
                }
                var source=$"钱包 · {window.Name} · {at.LocalDateTime:MM-dd HH:mm}";
                if(now-at>TimeSpan.FromMinutes(15))
                {
                    details.Add(source+" · 样本已过期，额度待核实");
                    continue;
                }
                var cycle=ledger.Cycles.GetValueOrDefault(WalletLedger.Key(quota,window));
                if(cycle?.Conflict!=null || cycle?.Samples.LastOrDefault() is {} previous &&
                    (previous.Time>at || previous.Time==at && (previous.Remaining!=left || cycle.Reset!=end)))
                {
                    details.Add(source+" · 采样时间冲突，额度待核实");
                    continue;
                }
                details.Add(source+$" · 余量 {left:0.#}% · {end.LocalDateTime:MM-dd HH:mm} 重置");
                if(left<=0)return "额度已用尽";
                bool insufficient=false;
                string forecast=cycle!=null && cycle.Reset==end && cycle.Samples.LastOrDefault()==new QuotaPoint(at,left)
                    ?cycle.Forecast(now,Minutes,out insufficient):"";
                details.Add(forecast.Length>0?forecast:"可用时长待核实 · 同周期消耗样本不足或冲突");
                if(insufficient)return "预计不足，请缩短任务或等待重置";
            }
        }
        if(!found)details.Add("额度待核实 · 暂无对应窗口");
        return null;
    }
}

internal sealed record Advice(List<AdviceRow> Rows,string Evidence,string? Block)
{
    internal AdviceRow? Find(string model)=>Rows.FirstOrDefault(r=>r.Rank.Model==model);
}

internal sealed record AdvisorChoice(AdvisorQuery Query,string Model,bool Manual,ModelRank? Sample)
{
    internal void Check(Advice latest)
    {
        var row=latest.Find(Model);
        var reason=latest.Block??Query.Exclusion(Model,row?.Rank);
        if(reason!=null)throw new ScopeFailure(reason);
        if(Sample!=row?.Rank || !Manual && (row==null || row.Excluded!=null))
            throw new ScopeFailure("推荐依据已变化，请重新查看方案。");
    }
}
internal sealed record AdviceRow(ModelRank Rank,string? Excluded)
{
    internal string Details
    {
        get
        {
            var score=Rank.Stars==null?"未评分":$"{Rank.Stars:0.0} 分";
            var cost=Rank.CostUsd==null?"成本未知":"USD "+Rank.CostUsd.Value.ToString("0.00####",CultureInfo.InvariantCulture);
            var duration=Rank.Seconds==null?"未知":$"{Rank.Seconds:0.##} 秒";
            return $"{Rank.Earliest.LocalDateTime:MM-dd} 至 {Rank.Latest.LocalDateTime:MM-dd HH:mm} · {Rank.Count} 项 · 成功率 {Rank.SuccessRate:P0} · 人工 {Rank.Manual} / 自动 {Rank.Automatic}\n"+
                $"评分 {Rank.Rated}/{Rank.Count} · {score} · 平均总耗时 {duration} · 平均成本 {Rank.Priced}/{Rank.Count} · {cost}";
        }
    }
}
