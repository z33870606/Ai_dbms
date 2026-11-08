using TableMint.Domain.Tables;

namespace TableMint.Application.Abstractions;

public interface IRecordRepository
{
    /// <summary>在交易內序列化同工作區的檢查與寫入。記憶體儲存不需要資料庫鎖。</summary>
    Task LockWorkspaceWritesAsync(Guid tenantId, CancellationToken cancellationToken) => Task.CompletedTask;

    Task AddAsync(Record record, CancellationToken cancellationToken);

    Task<Record?> GetAsync(
        Guid tenantId,
        Guid tableId,
        Guid recordId,
        CancellationToken cancellationToken);

    Task<RecordPage> QueryAsync(
        Guid tenantId,
        Guid tableId,
        RecordQuery query,
        CancellationToken cancellationToken);

    Task UpdateAsync(Record record, CancellationToken cancellationToken);

    /// <summary>回收區還原用：讀取已刪除的資料（未刪除或不存在回傳 null）。不支援的儲存回傳 null。</summary>
    Task<Record?> GetDeletedAsync(Guid tenantId, Guid tableId, Guid recordId, CancellationToken cancellationToken) =>
        Task.FromResult<Record?>(null);

    /// <summary>
    /// 連同還原用：列出連到 <paramref name="parentId"/>、且與它同一次刪除（DeletedAt 相同）的已刪除資料。不支援的儲存回傳空清單。
    /// </summary>
    Task<IReadOnlyList<Record>> ListDeletedLinkedAsync(
        Guid tenantId,
        Guid tableId,
        string linkFieldKey,
        Guid parentId,
        DateTimeOffset deletedAt,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Record>>([]);

    /// <summary>新增前先檢查連結祖先是否被簽核鎖定（規則評估用，失敗丟 ConflictException）。記憶體儲存不檢查。</summary>
    Task EnsureCanAddAsync(Guid tenantId, Guid tableId, System.Text.Json.JsonElement data, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// 簽核觸發的規則屬於簽核動作的一部分：在同一交易內允許改寫這一筆、以及新增連到它的資料，即使它已待審或核准。
    /// 釋放後恢復鎖定。只能在持有工作區寫入鎖的交易內使用。
    /// </summary>
    IDisposable ExemptFromApprovalLock(Guid recordId) => NoExemption.Instance;
}

internal sealed class NoExemption : IDisposable
{
    public static readonly NoExemption Instance = new();
    public void Dispose() { }
}
