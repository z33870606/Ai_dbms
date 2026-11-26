using TableMint.Application.Errors;
using TableMint.Application.Imports;
using TableMint.Application.Records;
namespace TableMint.WebApi.Tests;

// 範本會建立預設檢視並寫入操作收據；記憶體測試工廠不能落到真的 PostgreSQL。
internal sealed class InMemoryViewRepository : IViewRepository
{
    private readonly Dictionary<Guid, SavedView> views = [];
    public Task<IReadOnlyList<SavedView>> ListAsync(Guid tenantId, Guid tableId, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<SavedView>>(views.Values.Where(v => v.TenantId == tenantId && v.TableId == tableId).OrderBy(v => v.Name).ToArray());
    public Task SaveAsync(SavedView view, bool create, CancellationToken token)
    {
        if (!create && (!views.TryGetValue(view.Id, out var previous) || previous.Version != view.Version - 1))
            throw new ConflictException("view_version_conflict", "View has changed.");
        views[view.Id] = view; return Task.CompletedTask;
    }
    public Task DeleteAsync(Guid tenantId, Guid tableId, Guid id, int version, CancellationToken token)
    {
        if (!views.TryGetValue(id, out var view) || view.Version != version) throw new ConflictException("view_version_conflict", "View has changed.");
        views.Remove(id); return Task.CompletedTask;
    }
}

internal sealed class InMemoryTransferReceiptStore : ITransferReceiptStore
{
    private readonly Dictionary<(Guid, Guid), TransferReceipt> receipts = [];
    public Task<TransferReceipt?> FindAsync(Guid tenantId, Guid operationId, CancellationToken token) =>
        Task.FromResult(receipts.GetValueOrDefault((tenantId, operationId)));
    public Task SaveAsync(Guid tenantId, TransferReceipt receipt, CancellationToken token)
    {
        receipts[(tenantId, receipt.OperationId)] = receipt; return Task.CompletedTask;
    }
}
