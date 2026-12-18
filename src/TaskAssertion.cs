namespace Mobius;

// Trusted client adapters provide an opaque identity for the same test within a request.
// Test names, command lines, output and source paths never enter the project index.
internal sealed record TaskAssertion(Guid Id,ProjectAttempt Attempt,Guid RequestId,SessionSource Source,
    Guid Target,DateTimeOffset At,bool Passed);

internal sealed partial class ProjectCatalog
{
    const string TestGoalKey="task.test-goal.v1";
    internal bool TestGoal(ProjectWorkspace project)=>LoadPrivate<string>(project,TestGoalKey)=="regression";

    internal void SetTaskGoal(ProjectWorkspace project,TaskTool previous,TaskTool requirement,bool wasTest,bool test)
    {
        lock(Gate)
        {
            var index=Read();
            if(index.Items.FirstOrDefault()!=project || TaskRequirement(project)!=previous || TestGoal(project)!=wasTest)
                throw new InvalidDataException();
            var values=index.Private.GetValueOrDefault(project.Id)??new();
            if(previous!=requirement && values.TryGetValue(MatrixKey,out var matrix))
            {
                var resources=matrix.Deserialize<ResourceState>()??throw new InvalidDataException();
                resources.UpdateContext(requirement);
                values[MatrixKey]=JsonSerializer.SerializeToElement(resources);
            }
            if(requirement==TaskTool.None)values.Remove(RequirementKey);
            else values[RequirementKey]=JsonSerializer.SerializeToElement(requirement.ToString());
            if(test)values[TestGoalKey]=JsonSerializer.SerializeToElement("regression");
            else values.Remove(TestGoalKey);
            index.Private[project.Id]=values;
            Save(index);
        }
    }
}

public partial class Shell
{
    readonly Dictionary<ProjectWorkspace,TaskAssertion> failedTests=[];
    readonly Dictionary<ProjectWorkspace,HashSet<Guid>> assertionIds=[];

    // Same dispatcher and attribution boundary as PublishSessionEvent. Only a failing
    // result identifies the target. A pass must follow the reply and required tool.
    internal void PublishTaskAssertion(TaskAssertion assertion)
    {
        if(assertion.Source is not (SessionSource.Native or SessionSource.JUnit) || assertion.Id==Guid.Empty || assertion.Target==Guid.Empty)return;
        var project=requests.FirstOrDefault(row=>row.Value.Attempt==assertion.Attempt).Key;
        if(project==null || CurrentRequest(project) is not {Start:{} start,Cancelled:false} request ||
            request.RequestId!=assertion.RequestId || assertion.At<start.At ||
            launchedEnvironments.GetValueOrDefault(project) is not {TestGoal:true} environment)return;
        if(!assertionIds.TryGetValue(project,out var seen))assertionIds[project]=seen=[];
        if(seen.Count>=128 || !seen.Add(assertion.Id) || request.Events.Any(e=>e.Id==assertion.Id))return;
        var failure=failedTests.GetValueOrDefault(project);
        if(failure?.Attempt!=assertion.Attempt)failure=null;
        if(failure!=null && (failure.Source!=assertion.Source || failure.RequestId!=assertion.RequestId || failure.Target!=assertion.Target || failure.At>=assertion.At))return;
        if(!assertion.Passed)
        {
            failedTests[project]=assertion;
            RefreshRequest(project);
            return;
        }
        if(failure==null || !request.Succeeded || request.Reply?.Finished is not {} end || assertion.At<end ||
            unsavedReplies.Contains(project.Id))return;
        if(environment.Requirement==TaskTool.Required && (ContextResult(request) is not {ToolFailed:false} tool || tool.At>assertion.At))return;
        AcceptTask(project,request,assertion);
    }
}
