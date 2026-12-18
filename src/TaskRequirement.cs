namespace Mobius;

internal enum TaskTool { None, Optional, Required }

internal sealed partial class ProjectCatalog
{
    const string RequirementKey="task.requirement.v1";
    internal TaskTool TaskRequirement(ProjectWorkspace project)=>LoadPrivate<string>(project,RequirementKey) switch {
        null=>TaskTool.None,"Required"=>TaskTool.Required,"Optional"=>TaskTool.Optional,_=>throw new InvalidDataException()
    };

}
