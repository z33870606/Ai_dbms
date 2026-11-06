using TableMint.Application.History;
namespace TableMint.WebApi.Tests;

/// <summary>API 權限測試用：紀錄內容由基礎設施測試以 PostgreSQL 驗證，這裡只回空清單。</summary>
internal sealed class InMemoryRecordHistoryStore : IRecordHistoryStore
{
    public Task<IReadOnlyList<RecordChangeView>> ListAsync(Guid tenantId, Guid tableId, Guid recordId, int limit, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<RecordChangeView>>([]);

    public Task<DeletedRecordPage> ListDeletedAsync(Guid tenantId, Guid tableId, int page, int pageSize, CancellationToken token) =>
        Task.FromResult(new DeletedRecordPage([], 0, page, pageSize));
}
