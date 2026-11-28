using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.History;

namespace TableMint.Infrastructure.Persistence;

internal static class HistoryJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

public sealed class PostgresRecordHistoryStore(AppDbContext db) : IRecordHistoryStore
{
    public async Task<IReadOnlyList<RecordChangeView>> ListAsync(Guid tenantId, Guid tableId, Guid recordId, int limit, CancellationToken token)
    {
        var rows = await db.RecordChanges.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.TableId == tableId && r.RecordId == recordId)
            .OrderByDescending(r => r.At).ThenByDescending(r => r.Version)
            .Take(limit)
            .ToListAsync(token);
        return rows.Select(r => new RecordChangeView(
            r.Id, r.Kind, r.Source, r.ActorId, r.ActorName, r.At, r.Version,
            r.Changes.Deserialize<List<FieldChange>>(HistoryJson.Options) ?? [], r.SourceRef)).ToArray();
    }

    public async Task<DeletedRecordPage> ListDeletedAsync(Guid tenantId, Guid tableId, int page, int pageSize, CancellationToken token)
    {
        var deleted = db.Records.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.TableId == tableId && r.DeletedAt != null);
        var total = await deleted.CountAsync(token);
        var rows = await deleted
            .OrderByDescending(r => r.DeletedAt).ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(token);
        var ids = rows.Select(r => r.Id).ToArray();
        var deletions = await db.RecordChanges.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.TableId == tableId && ids.Contains(c.RecordId) && c.Kind == ChangeKinds.Deleted)
            .Select(c => new { c.RecordId, c.Version, Name = c.ActorName ?? c.ActorId })
            .ToListAsync(token);
        // 刪除後版本固定，用版本對到「這一次」刪除，避免拿到先前刪除又還原的舊紀錄。
        var by = deletions.ToDictionary(d => (d.RecordId, d.Version), d => d.Name);
        var items = rows.Select(r => new DeletedRecordView(
            r.Id, r.Version, r.Data.Clone(), r.DeletedAt!.Value,
            by.TryGetValue((r.Id, r.Version), out var name) ? name : null)).ToArray();
        return new DeletedRecordPage(items, total, page, pageSize);
    }
}
