using System.Security.Cryptography;
using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.History;
using TableMint.Application.Tables;

namespace TableMint.Application.Imports;

public sealed record TransferReceipt(Guid OperationId, string Kind, string RequestHash, Guid TableId);

public interface ITransferReceiptStore
{
    Task<TransferReceipt?> FindAsync(Guid tenantId, Guid operationId, CancellationToken token);
    Task SaveAsync(Guid tenantId, TransferReceipt receipt, CancellationToken token);
}

// The receipt and the existing use case share one transaction and workspace lock.
public sealed class TransferExecution(TableImport imports, ImportRelations relations, TableManagement tables,
    ITransferReceiptStore receipts, IRecordRepository records, ITenantContext tenant, IUnitOfWork transaction)
{
    public Task<TableView> ImportAsync(ImportTableRequest request, Guid? operationId, CancellationToken token) =>
        ExecuteAsync(operationId, "import", request, async cancellation =>
        {
            using var source = ChangeAmbient.Use(ChangeSources.Import);
            return await imports.ImportAsync(request, cancellation);
        }, token);

    public Task<TableView> ApplyAsync(ApplyRelationRequest request, CancellationToken token) =>
        ExecuteAsync(request.OperationId, "relation", request with { OperationId = null }, async cancellation =>
        {
            using var source = ChangeAmbient.Use(ChangeSources.Import);
            return await relations.ApplyAsync(request, cancellation);
        }, token);

    /// <summary>
    /// 以 operationId 收據保證同一操作只執行一次；有 key 時整段在單一交易與工作區鎖內完成。
    /// 範本中心也用這條路徑，kind 區分不同操作。
    /// </summary>
    public Task<TableView> ExecuteAsync<T>(Guid? operationId, string kind, T request,
        Func<CancellationToken, Task<TableView>> action, CancellationToken token)
    {
        // Preserve the existing API for callers without a key; only keyed requests are replayable.
        if (operationId is null) return action(token);
        if (operationId == Guid.Empty)
            throw new RequestValidationException("transfer_operation_invalid", "操作識別碼不可為空。請重新開啟匯入面板。");
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        return transaction.ExecuteAsync(async cancellation =>
        {
            await records.LockWorkspaceWritesAsync(tenant.TenantId, cancellation);
            var receipt = await receipts.FindAsync(tenant.TenantId, operationId.Value, cancellation);
            if (receipt is not null)
            {
                if (receipt.Kind != kind || receipt.RequestHash != hash)
                    throw new ConflictException("transfer_operation_changed", "這次操作已完成，但重試內容不同。請先確認已建立的資料。");
                return await tables.GetAsync(receipt.TableId, cancellation)
                    ?? throw new ConflictException("transfer_result_removed", "這次操作已完成，但資料表已移除，不會重新建立。");
            }
            var result = await action(cancellation);
            await receipts.SaveAsync(tenant.TenantId, new(operationId.Value, kind, hash, result.Id), cancellation);
            return result;
        }, token);
    }
}
