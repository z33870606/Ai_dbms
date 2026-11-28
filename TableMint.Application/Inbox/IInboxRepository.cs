namespace TableMint.Application.Inbox;

public interface IInboxRepository
{
    Task<InboxSettings?> GetSettingsAsync(Guid tenantId, CancellationToken token);

    Task SaveSettingsAsync(Guid tenantId, InboxSettings settings, CancellationToken token);

    Task AddItemAsync(InboxItem item, CancellationToken token);

    Task<InboxItem?> GetItemAsync(Guid tenantId, Guid id, CancellationToken token);

    /// <summary>新到舊。<paramref name="pendingOnly"/> 只列待處理的。</summary>
    Task<IReadOnlyList<InboxItem>> ListItemsAsync(Guid tenantId, bool pendingOnly, int limit, CancellationToken token);

    /// <summary>以版本做條件更新（<paramref name="item"/> 的 Version 已加 1）；版本不符丟 ConflictException（inbox_item_changed）。</summary>
    Task UpdateItemAsync(InboxItem item, CancellationToken token);

    Task<IReadOnlyList<InboxAliasRule>> ListRulesAsync(Guid tenantId, CancellationToken token);

    Task AddRuleAsync(InboxAliasRule rule, CancellationToken token);

    Task<bool> DeleteRuleAsync(Guid tenantId, Guid id, CancellationToken token);
}
