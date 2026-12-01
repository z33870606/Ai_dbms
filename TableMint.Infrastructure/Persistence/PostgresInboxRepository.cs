using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Inbox;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresInboxRepository(AppDbContext db) : IInboxRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<InboxSettings?> GetSettingsAsync(Guid tenantId, CancellationToken token)
    {
        var row = await db.Set<InboxSettingsRow>().AsNoTracking().SingleOrDefaultAsync(r => r.TenantId == tenantId, token);
        return row?.Definition.Deserialize<InboxSettings>(Json);
    }

    public async Task SaveSettingsAsync(Guid tenantId, InboxSettings settings, CancellationToken token)
    {
        var json = JsonSerializer.SerializeToElement(settings, Json);
        var row = await db.Set<InboxSettingsRow>().SingleOrDefaultAsync(r => r.TenantId == tenantId, token);
        if (row is null) db.Add(new InboxSettingsRow { TenantId = tenantId, Definition = json });
        else row.Definition = json;
        await db.SaveChangesAsync(token);
    }

    public async Task AddItemAsync(InboxItem item, CancellationToken token)
    {
        db.Add(ToRow(item));
        await db.SaveChangesAsync(token);
    }

    public async Task<InboxItem?> GetItemAsync(Guid tenantId, Guid id, CancellationToken token)
    {
        var row = await db.Set<InboxItemRow>().AsNoTracking().SingleOrDefaultAsync(r => r.TenantId == tenantId && r.Id == id, token);
        return row is null ? null : Map(row);
    }

    // 提案裡任何一層的 ruleId（客戶、品項、訂單的對象）；strict + silent 避免 lax 模式的 .** 重複走訪陣列。
    public async Task<IReadOnlyList<InboxRuleUsage>> RuleUsageAsync(Guid tenantId, DateTimeOffset since, CancellationToken token)
    {
        var rows = await db.Database.SqlQuery<RuleUsageRow>($$"""
            SELECT (m.value #>> '{}')::uuid AS "RuleId", count(*)::int AS "Uses", max(i."CreatedAt") AS "LastUsedAt",
                   (count(*) FILTER (WHERE i."CreatedAt" >= {{since}}))::int AS "Recent"
            FROM inbox_items i
            CROSS JOIN LATERAL jsonb_path_query(i."Proposal", 'strict $.**.ruleId', '{}'::jsonb, true) AS m(value)
            WHERE i."TenantId" = {{tenantId}} AND i."Proposal" IS NOT NULL AND jsonb_typeof(m.value) = 'string'
            GROUP BY 1
            """).ToListAsync(token);
        return rows.Select(row => new InboxRuleUsage(row.RuleId, row.Uses, row.LastUsedAt, row.Recent)).ToArray();
    }

    private sealed class RuleUsageRow
    {
        public Guid RuleId { get; set; }
        public int Uses { get; set; }
        public DateTimeOffset LastUsedAt { get; set; }
        public int Recent { get; set; }
    }

    public async Task<IReadOnlyList<InboxItem>> ListItemsAsync(Guid tenantId, bool pendingOnly, int limit, CancellationToken token)
    {
        var query = db.Set<InboxItemRow>().AsNoTracking().Where(r => r.TenantId == tenantId);
        if (pendingOnly) query = query.Where(r => r.Status == InboxStatuses.Pending);
        var rows = await query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Take(limit).ToListAsync(token);
        return rows.Select(Map).ToArray();
    }

    public Task<int> CountPendingAsync(Guid tenantId, CancellationToken token) =>
        db.Set<InboxItemRow>().AsNoTracking().CountAsync(r => r.TenantId == tenantId && r.Status == InboxStatuses.Pending, token);

    public async Task UpdateItemAsync(InboxItem item, CancellationToken token)
    {
        var proposal = item.Proposal is null ? (JsonElement?)null : JsonSerializer.SerializeToElement(item.Proposal, Json);
        var written = item.Written is null ? (JsonElement?)null : JsonSerializer.SerializeToElement(item.Written, Json);
        var resolvedBy = Truncate(item.ResolvedBy);
        // 以版本做條件更新：兩個人同時處理同一則，後到的收到 409，不會重複寫入帳本。
        var affected = await db.Set<InboxItemRow>()
            .Where(r => r.TenantId == item.TenantId && r.Id == item.Id && r.Version == item.Version - 1)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, item.Status)
                .SetProperty(r => r.Proposal, proposal)
                .SetProperty(r => r.Written, written)
                .SetProperty(r => r.ResolvedAt, item.ResolvedAt)
                .SetProperty(r => r.ResolvedBy, resolvedBy)
                .SetProperty(r => r.Version, item.Version), token);
        if (affected == 0) throw new ConflictException("inbox_item_changed", "這則訊息剛被別人處理或重新分析，請重新整理。");
    }

    public async Task<IReadOnlyList<InboxAliasRule>> ListRulesAsync(Guid tenantId, CancellationToken token) =>
        (await db.Set<InboxAliasRuleRow>().AsNoTracking().Where(r => r.TenantId == tenantId)
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync(token))
        .Select(r => new InboxAliasRule(r.Id, r.TenantId, r.Term, r.TargetTableId, r.TargetRecordId, r.ScopeTableId, r.ScopeRecordId,
            r.CreatedAt, r.CreatedBy, r.SourceItemId)).ToArray();

    public async Task AddRuleAsync(InboxAliasRule rule, CancellationToken token)
    {
        db.Add(new InboxAliasRuleRow
        {
            Id = rule.Id, TenantId = rule.TenantId, Term = rule.Term, TargetTableId = rule.TargetTableId, TargetRecordId = rule.TargetRecordId,
            ScopeTableId = rule.ScopeTableId, ScopeRecordId = rule.ScopeRecordId, CreatedAt = rule.CreatedAt,
            CreatedBy = Truncate(rule.CreatedBy), SourceItemId = rule.SourceItemId,
        });
        await db.SaveChangesAsync(token);
    }

    public async Task<bool> DeleteRuleAsync(Guid tenantId, Guid id, CancellationToken token) =>
        await db.Set<InboxAliasRuleRow>().Where(r => r.TenantId == tenantId && r.Id == id).ExecuteDeleteAsync(token) > 0;

    private static InboxItemRow ToRow(InboxItem item) => new()
    {
        Id = item.Id, TenantId = item.TenantId, Source = item.Source, Text = item.Text, Status = item.Status,
        Proposal = item.Proposal is null ? null : JsonSerializer.SerializeToElement(item.Proposal, Json),
        Written = item.Written is null ? null : JsonSerializer.SerializeToElement(item.Written, Json),
        CreatedAt = item.CreatedAt, CreatedBy = Truncate(item.CreatedBy), ResolvedAt = item.ResolvedAt, ResolvedBy = Truncate(item.ResolvedBy),
        Version = item.Version,
    };

    private static InboxItem Map(InboxItemRow row) => new(
        row.Id, row.TenantId, row.Source, row.Text, row.Status,
        row.Proposal?.Deserialize<InboxProposal>(Json),
        row.CreatedAt, row.CreatedBy, row.ResolvedAt, row.ResolvedBy, row.Version,
        row.Written?.Deserialize<List<InboxWritten>>(Json));

    private static string? Truncate(string? value) => value is { Length: > 200 } ? value[..200] : value;
}
