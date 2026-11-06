using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

internal static class ApprovalGuard
{
    // First version serializes writes within a workspace. Transaction-scoped and cross-process.
    public static Task Lock(AppDbContext db, Guid tenant, CancellationToken token) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({tenant.ToString()}, 0))", token);
    public static bool Locked(JsonElement? approval) => approval is { } a &&
        a.Deserialize<ApprovalInfo>()?.State is "pending" or "approved";

    public static async Task EnsureWritable(AppDbContext db, Guid tenant, Guid tableId, Guid? recordId,
        JsonElement? before, JsonElement? after, CancellationToken token, bool checkOwn = true)
    {
        await Lock(db, tenant, token);
        var seen = new HashSet<Guid>();
        if (recordId is Guid id)
        {
            var own = await db.Records.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.TenantId == tenant && r.TableId == tableId && r.DeletedAt == null, token);
            if (checkOwn && own is not null && Locked(own.Approval) && !db.ApprovalExemptions.Contains(id)) throw new ConflictException("approval_locked", "Pending and approved records cannot be changed.");
            if (own is not null) before = own.Data;
            seen.Add(id);
        }
        async Task Parents(Guid currentTable, JsonElement? data, int depth)
        {
            if (data is null) return;
            if (depth > 16) throw new ConflictException("approval_link_depth", "Too many linked ancestors to safely validate approval locks.");
            var links = await db.Fields.AsNoTracking().Where(f => f.TableId == currentTable && f.Type == FieldType.Link).ToListAsync(token);
            foreach (var link in links)
            {
                if (!data.Value.TryGetProperty(link.FieldKey, out var value) || value.ValueKind != JsonValueKind.String || !Guid.TryParse(value.GetString(), out var parentId) || !seen.Add(parentId)) continue;
                var parent = await db.Records.AsNoTracking().SingleOrDefaultAsync(r => r.TenantId == tenant && r.TableId == link.LinkedTableId && r.Id == parentId && r.DeletedAt == null, token);
                if (parent is null) continue;
                if (Locked(parent.Approval) && !db.ApprovalExemptions.Contains(parent.Id)) throw new ConflictException("approval_parent_locked", "A linked parent is pending or approved; its details cannot change.");
                await Parents(parent.TableId, parent.Data, depth + 1);
            }
        }
        await Parents(tableId, before, 0);
        await Parents(tableId, after, 0);
    }
}
