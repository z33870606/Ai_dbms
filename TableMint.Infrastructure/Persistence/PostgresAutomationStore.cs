using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Records;
namespace TableMint.Infrastructure.Persistence;
public sealed class PostgresAutomationStore(AppDbContext db) : IAutomationStore
{
    public async Task<IReadOnlyList<AutomationRule>> ListAsync(Guid tenant, Guid table, CancellationToken token) =>
        (await db.Set<AutomationRuleRow>().AsNoTracking().Where(r => r.TenantId == tenant && r.TableId == table).OrderBy(r => r.Id).ToListAsync(token))
        .Select(r => new AutomationRule(r.Id, r.TenantId, r.TableId, r.Name, r.Enabled, r.Definition.Deserialize<AutomationDefinition>()!, r.Version)).ToArray();
    public async Task SaveAsync(AutomationRule rule, bool create, CancellationToken token)
    {
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(token) : null;
        await ApprovalGuard.Lock(db, rule.TenantId, token);
        var json = JsonSerializer.SerializeToElement(rule.Definition);
        if (create)
        {
            if (await db.Set<AutomationRuleRow>().CountAsync(r => r.TenantId == rule.TenantId && r.TableId == rule.TableId, token) >= 50)
                throw new RequestValidationException("automation_limit", "At most 50 rules per table.");
            db.Add(new AutomationRuleRow { Id = rule.Id, TenantId = rule.TenantId, TableId = rule.TableId, Name = rule.Name, Enabled = rule.Enabled, Definition = json, Version = 1 });
            await db.SaveChangesAsync(token);
        }
        else
        {
            var count = await db.Set<AutomationRuleRow>().Where(r => r.TenantId == rule.TenantId && r.TableId == rule.TableId && r.Id == rule.Id && r.Version == rule.Version - 1)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, rule.Name).SetProperty(r => r.Enabled, rule.Enabled).SetProperty(r => r.Definition, json).SetProperty(r => r.Version, rule.Version), token);
            if (count == 0) throw new ConflictException("automation_version_conflict", "Rule was modified.");
        }
        if (transaction is not null) await transaction.CommitAsync(token);
    }
    public async Task LogAsync(AutomationLog log, CancellationToken token)
    {
        db.Add(new AutomationLogRow { Id = log.Id, RuleId = log.RuleId, TenantId = log.TenantId, TableId = log.TableId, RecordId = log.RecordId, Outcome = log.Outcome, Error = log.Error, At = log.At });
        await db.SaveChangesAsync(token);
    }
    public async Task<IReadOnlyList<AutomationLog>> LogsAsync(Guid tenant, Guid table, CancellationToken token) =>
        (await db.Set<AutomationLogRow>().AsNoTracking().Where(r => r.TenantId == tenant && r.TableId == table).OrderByDescending(r => r.At).ThenByDescending(r => r.Id).Take(100).ToListAsync(token))
        .Select(r => new AutomationLog(r.Id, r.RuleId, r.TenantId, r.TableId, r.RecordId, r.Outcome, r.Error, r.At)).ToArray();
}
