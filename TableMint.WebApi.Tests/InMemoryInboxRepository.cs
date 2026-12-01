using TableMint.Application.Errors;
using TableMint.Application.Inbox;

namespace TableMint.WebApi.Tests;

// 記憶體版收件匣：API 測試只驗證授權與錯誤格式；提案、試寫與確認對 PostgreSQL 的驗證在 Infrastructure 的 InboxTests。
internal sealed class InMemoryInboxRepository : IInboxRepository
{
    private readonly Dictionary<Guid, InboxSettings> settings = [];
    private readonly Dictionary<Guid, InboxItem> items = [];
    private readonly Dictionary<Guid, InboxAliasRule> rules = [];

    public Task<InboxSettings?> GetSettingsAsync(Guid tenantId, CancellationToken token) =>
        Task.FromResult(settings.TryGetValue(tenantId, out var value) ? value : null);

    public Task SaveSettingsAsync(Guid tenantId, InboxSettings value, CancellationToken token) { settings[tenantId] = value; return Task.CompletedTask; }

    public Task AddItemAsync(InboxItem item, CancellationToken token) { items[item.Id] = item; return Task.CompletedTask; }

    public Task<InboxItem?> GetItemAsync(Guid tenantId, Guid id, CancellationToken token) =>
        Task.FromResult(items.TryGetValue(id, out var item) && item.TenantId == tenantId ? item : null);

    public Task<IReadOnlyList<InboxItem>> ListItemsAsync(Guid tenantId, bool pendingOnly, int limit, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<InboxItem>>(items.Values.Where(i => i.TenantId == tenantId && (!pendingOnly || i.Status == InboxStatuses.Pending))
            .OrderByDescending(i => i.CreatedAt).Take(limit).ToArray());

    public Task<int> CountPendingAsync(Guid tenantId, CancellationToken token) =>
        Task.FromResult(items.Values.Count(i => i.TenantId == tenantId && i.Status == InboxStatuses.Pending));

    public Task UpdateItemAsync(InboxItem item, CancellationToken token)
    {
        if (!items.TryGetValue(item.Id, out var current) || current.Version != item.Version - 1)
            throw new ConflictException("inbox_item_changed", "Inbox item has changed.");
        items[item.Id] = item;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<InboxAliasRule>> ListRulesAsync(Guid tenantId, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<InboxAliasRule>>(rules.Values.Where(r => r.TenantId == tenantId).ToArray());

    public Task AddRuleAsync(InboxAliasRule rule, CancellationToken token) { rules[rule.Id] = rule; return Task.CompletedTask; }

    public Task<bool> DeleteRuleAsync(Guid tenantId, Guid id, CancellationToken token) =>
        Task.FromResult(rules.TryGetValue(id, out var rule) && rule.TenantId == tenantId && rules.Remove(id));

    // 和 PostgreSQL 版一樣：提案 JSON 裡任何一層的 ruleId。
    public Task<IReadOnlyList<InboxRuleUsage>> RuleUsageAsync(Guid tenantId, DateTimeOffset since, CancellationToken token)
    {
        var hits = items.Values.Where(item => item.TenantId == tenantId && item.Proposal is not null)
            .SelectMany(item => RuleIds(System.Text.Json.JsonSerializer.SerializeToElement(item.Proposal, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))
                .Select(rule => (Rule: rule, item.CreatedAt)));
        return Task.FromResult<IReadOnlyList<InboxRuleUsage>>(hits.GroupBy(hit => hit.Rule)
            .Select(group => new InboxRuleUsage(group.Key, group.Count(), group.Max(hit => hit.CreatedAt), group.Count(hit => hit.CreatedAt >= since))).ToArray());
    }

    private static IEnumerable<Guid> RuleIds(System.Text.Json.JsonElement element)
    {
        if (element.ValueKind == System.Text.Json.JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name == "ruleId" && property.Value.ValueKind == System.Text.Json.JsonValueKind.String) yield return property.Value.GetGuid();
                foreach (var nested in RuleIds(property.Value)) yield return nested;
            }
        else if (element.ValueKind == System.Text.Json.JsonValueKind.Array)
            foreach (var entry in element.EnumerateArray())
                foreach (var nested in RuleIds(entry)) yield return nested;
    }
}
