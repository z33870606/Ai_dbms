using TableMint.Application.Records;
using TableMint.Application.Errors;
namespace TableMint.WebApi.Tests;
internal sealed class InMemoryAutomationStore : IAutomationStore
{
    private readonly Dictionary<Guid,AutomationRule> rules=[];
    private readonly List<AutomationLog> logs=[];
    public Task<IReadOnlyList<AutomationRule>> ListAsync(Guid tenant,Guid table,CancellationToken token) => Task.FromResult<IReadOnlyList<AutomationRule>>(rules.Values.Where(r=>r.TenantId==tenant&&r.TableId==table).ToArray());
    public Task SaveAsync(AutomationRule rule,bool create,CancellationToken token)
    {
        if(!create && (!rules.TryGetValue(rule.Id,out var previous)||previous.Version!=rule.Version-1)) throw new ConflictException("automation_version_conflict","Conflict");
        rules[rule.Id]=rule;return Task.CompletedTask;
    }
    public Task LogAsync(AutomationLog log,CancellationToken token){logs.Add(log);return Task.CompletedTask;}
    public Task<IReadOnlyList<AutomationLog>> LogsAsync(Guid tenant,Guid table,CancellationToken token)=>Task.FromResult<IReadOnlyList<AutomationLog>>(logs.Where(l=>l.TenantId==tenant&&l.TableId==table).ToArray());
}
