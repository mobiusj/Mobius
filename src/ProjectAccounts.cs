using System.Text.Json.Serialization;

namespace Mobius;

// A project preference is evidence of a past login only. Never attribute a request from it.
internal sealed record AccountBinding(string Provider,string Reference,string Alias,string Plan,DateTimeOffset CheckedAt);
internal sealed record ProjectAccounts(int Version,string? Expected,AccountBinding[] Items)
{
    [JsonIgnore]
    internal AccountBinding? Selected=>Items.SingleOrDefault(item=>item.Reference==Expected);

    internal static ProjectAccounts Read(ProjectCatalog projects,ProjectWorkspace project)
    {
        var accounts=projects.LoadPrivate<ProjectAccounts>(project,"accounts")??new(1,null,[]);
        if(accounts.Version!=1 || accounts.Items==null || accounts.Items.Any(item=>item?.Provider!=project.Client ||
            item.Reference is not {Length:64} || string.IsNullOrWhiteSpace(item.Alias)) ||
            accounts.Expected!=null && accounts.Selected==null)throw new InvalidDataException();
        return accounts;
    }

    internal ProjectAccounts Remove(AccountBinding account)=>this with
    {
        Expected=Expected==account.Reference?null:Expected,
        Items=Items.Where(item=>item.Reference!=account.Reference).ToArray()
    };

    internal void Save(ProjectCatalog projects,ProjectWorkspace project)
    {
        projects.SavePrivate(project,"accounts",Items.Length==0?null:this);
        var saved=Read(projects,project);
        if(saved.Expected!=Expected || !saved.Items.SequenceEqual(Items))throw new IOException();
    }
}
