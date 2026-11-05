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
}
