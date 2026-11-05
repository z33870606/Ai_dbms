using Microsoft.EntityFrameworkCore;
using TableMint.Application.Imports;

namespace TableMint.Infrastructure.Persistence;

internal sealed class TransferReceiptRow
{
    public Guid TenantId { get; set; }
    public Guid OperationId { get; set; }
    public string Kind { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public Guid TableId { get; set; }
}

public sealed class PostgresTransferReceiptStore(AppDbContext db) : ITransferReceiptStore
{
    public async Task<TransferReceipt?> FindAsync(Guid tenantId, Guid operationId, CancellationToken token)
    {
        var row = await db.Set<TransferReceiptRow>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.TenantId == tenantId && row.OperationId == operationId, token);
        return row is null ? null : new(row.OperationId, row.Kind, row.RequestHash, row.TableId);
    }

    public async Task SaveAsync(Guid tenantId, TransferReceipt receipt, CancellationToken token)
    {
        db.Set<TransferReceiptRow>().Add(new() { TenantId = tenantId, OperationId = receipt.OperationId,
            Kind = receipt.Kind, RequestHash = receipt.RequestHash, TableId = receipt.TableId });
        await db.SaveChangesAsync(token);
    }
}
