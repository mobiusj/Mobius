namespace Mobius;

internal enum TaskKind { 编程, 分析, 写作, 其他 }

internal sealed record ModelTask(Guid ProjectId,Guid RunId,int Attempt,string Model,DateTimeOffset Finished,
    SessionSource Acceptance,DateTimeOffset? Opened,double ResponseMs,TaskKind? Kind=null,int? Stars=null,decimal? CostUsd=null)
{
    internal bool Success=>Acceptance is SessionSource.Native or SessionSource.JUnit or SessionSource.Desktop;
    internal string Outcome=>Acceptance switch {
        SessionSource.Native or SessionSource.JUnit=>"自动验收",SessionSource.Desktop=>"人工验收",_=>"请求失败"
    };
}

internal enum RankMetric { Quality, Speed, Cost }

internal sealed record ModelRank(string Model,int Count,int Manual,int Automatic,int Rated,int Priced,
    double? Stars,double? Seconds,double ResponseMs,decimal? CostUsd,DateTimeOffset Earliest,
    DateTimeOffset Latest,DateTimeOffset? LastSuccess)
{
    internal const int Minimum=5;
    internal double SuccessRate=>(Manual+Automatic)/(double)Count;

    internal static ModelRank[] Summarize(IEnumerable<ModelTask> history,TaskKind kind)
    {
        return history.Where(t=>t.Kind==kind).GroupBy(t=>t.Model).Select(group=> {
            var completed=group.Where(t=>t.Success).ToArray();
            var seconds=completed.Where(t=>t.Finished>=t.Opened).Average(t=>(t.Finished-t.Opened)?.TotalSeconds);
            return new ModelRank(group.Key,group.Count(),group.Count(t=>t.Acceptance==SessionSource.Desktop),
                group.Count(t=>t.Acceptance is SessionSource.Native or SessionSource.JUnit),group.Count(t=>t.Stars!=null),group.Count(t=>t.CostUsd!=null),
                group.Average(t=>t.Stars),seconds,group.Average(t=>t.ResponseMs),group.Average(t=>t.CostUsd),
                group.Min(t=>t.Finished),group.Max(t=>t.Finished),completed.Max(t=>(DateTimeOffset?)t.Finished));
        }).ToArray();
    }

    internal static ModelRank[] Order(IEnumerable<ModelRank> summaries,RankMetric metric,string? fixedModel)
    {
        var eligible=summaries.Where(r=>r.Count>=Minimum);
        var ordered=metric switch {
            RankMetric.Cost=>eligible.Where(r=>r.CostUsd!=null).OrderBy(r=>r.CostUsd),
            RankMetric.Speed=>eligible.Where(r=>r.Seconds!=null).OrderBy(r=>r.Seconds),
            _=>eligible.OrderByDescending(r=>r.SuccessRate).ThenByDescending(r=>r.Stars)
        };
        return ordered.ThenByDescending(r=>r.Model==fixedModel).ThenByDescending(r=>r.LastSuccess)
            .ThenBy(r=>r.Model,StringComparer.Ordinal).ToArray();
    }
}

internal sealed partial class ProjectCatalog
{
    const string RatingsKey="model-tasks.v1";
    const string FixedModelKey="fixed-model.v1";

    internal string? FixedModel(ProjectWorkspace project)=>LoadPrivate<string>(project,FixedModelKey);

    internal void SetFixedModel(ProjectWorkspace project,string? previous,string? model)
    {
        lock(Gate)
        {
            if(FixedModel(project)!=previous || model!=null && (!ProjectScope.ValidModel(model) || model.Contains("sk-")))
                throw new InvalidDataException();
            SavePrivate(project,FixedModelKey,model);
        }
    }

    static List<ModelTask> Ratings(Index index,Guid projectId)
    {
        if(index.Private.TryGetValue(projectId,out var values) && values.TryGetValue(RatingsKey,out var saved))
            return saved.Deserialize<List<ModelTask>>()??throw new InvalidDataException();
        return [];
    }

    internal ModelTask[] ModelHistory()
    {
        var index=Read();
        var now=DateTimeOffset.UtcNow;
        return index.Items.SelectMany(project=>Ratings(index,project.Id).Where(task=>task.ProjectId==project.Id))
            .Where(t=>t.Finished>=now.AddDays(-30) && t.Finished<=now).OrderByDescending(t=>t.Finished).ToArray();
    }

    internal void RecordModelTask(ProjectWorkspace project,RequestEvidence request,ProjectBaseline? receipt)
    {
        var attempt=request.Attempt;
        if(attempt.ProjectId!=project.Id || attempt.Client!=project.Client ||
            receipt!=null && (receipt.Attempt!=attempt || receipt.RequestId!=request.RequestId))return;
        var reply=request.Reply;
        lock(Gate)
        {
            var items=LoadPrivate<List<ModelTask>>(project,RatingsKey)??[];
            var previous=items.SingleOrDefault(t=>t.RunId==attempt.RunId);
            if(previous!=null && previous.Attempt>=attempt.Number)return;
            if(previous!=null)items.Remove(previous);
            if(reply is {Finished:{} end} && ProjectScope.ValidModel(reply.Model))
            {
                DateTimeOffset? opened=attempt.Number==1?request.Opened:previous?.Opened;
                items.Add(new(project.Id,attempt.RunId,attempt.Number,reply.Model,receipt?.Accepted??end,
                    receipt?.Acceptance??SessionSource.Unknown,opened,(end-reply.Started).TotalMilliseconds,previous?.Kind));
            }
            else if(previous==null)return;
            items.RemoveAll(t=>t.Finished<DateTimeOffset.UtcNow.AddDays(-30));
            SavePrivate(project,RatingsKey,items);
        }
    }

    internal void UpdateRating(ModelTask current,ModelTask? replacement)
    {
        lock(Gate)
        {
            var project=Recent.Single(p=>p.Id==current.ProjectId);
            var items=LoadPrivate<List<ModelTask>>(project,RatingsKey)??throw new InvalidDataException();
            var position=items.IndexOf(current);
            if(position<0)throw new InvalidDataException();
            if(replacement==null)items.RemoveAt(position);
            else
            {
                if(replacement.Kind is not {} kind || !Enum.IsDefined(kind) || replacement.Stars is <1 or >5 ||
                    replacement.CostUsd is <0 or >1000000)throw new InvalidDataException();
                items[position]=current with {Kind=kind,Stars=replacement.Stars,CostUsd=replacement.CostUsd};
            }
            SavePrivate(project,RatingsKey,items);
        }
    }
}
