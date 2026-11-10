using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresApprovalRepository(AppDbContext db) : IApprovalRepository
{
    public async Task<ApprovalInfo> TransitionAsync(Guid tenantId, Guid tableId, Guid recordId, ApprovalRequest request, string actor, bool canReview, CancellationToken token, bool enabled = true)
    {
        // 由 ApprovalManagement 在交易內呼叫（與簽核觸發規則同一交易）；單獨使用時自行開交易。
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(token) : null;
        await ApprovalGuard.Lock(db, tenantId, token);
        var row = await db.Records.AsNoTracking().SingleOrDefaultAsync(r => r.TenantId == tenantId && r.TableId == tableId && r.Id == recordId && r.DeletedAt == null, token)
            ?? throw new NotFoundException("record_not_found", "Record was not found.");
        if (!await db.Tables.AnyAsync(t => t.Id == tableId && t.TenantId == tenantId && t.DeletedAt == null, token))
            throw new NotFoundException("table_not_found", "Table was not found.");
        if (row.Version != request.ExpectedVersion) throw new ConflictException("record_version_conflict", "Record has changed.");
        // A detail cannot transition while an ancestor is locked, but review of this row itself is allowed.
        await ApprovalGuard.EnsureWritable(db, tenantId, tableId, row.Id, row.Data, null, token, checkOwn: false);
        var now = DateTimeOffset.UtcNow;
        var approval = ApprovalRules.Transition(row.Approval?.Deserialize<ApprovalInfo>(), request, actor, canReview, now, enabled);
        var json = JsonSerializer.SerializeToElement(approval);
        var affected = await db.Records.Where(r => r.Id == recordId && r.TenantId == tenantId && r.Version == request.ExpectedVersion)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Approval, json).SetProperty(r => r.Version, row.Version + 1).SetProperty(r => r.UpdatedAt, now), token);
        if (affected == 0) throw new ConflictException("record_version_conflict", "Record has changed.");
        if (transaction is not null) await transaction.CommitAsync(token);
        return approval;
    }
}
