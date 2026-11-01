using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Records;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresViewRepository(AppDbContext db) : IViewRepository
{
    public async Task<IReadOnlyList<SavedView>> ListAsync(Guid tenantId, Guid tableId, CancellationToken token) =>
        (await db.Set<SavedViewRow>().AsNoTracking().Where(v => v.TenantId == tenantId && v.TableId == tableId).OrderBy(v => v.Name).ThenBy(v => v.Id).ToListAsync(token))
        .Select(v => new SavedView(v.Id, v.TenantId, v.TableId, v.Name, v.Definition.Deserialize<ViewDefinition>()!, v.Version)).ToArray();

    public async Task SaveAsync(SavedView view, bool create, CancellationToken token)
    {
        var json = JsonSerializer.SerializeToElement(view.Definition);
        if (create)
        {
            db.Add(new SavedViewRow { Id = view.Id, TenantId = view.TenantId, TableId = view.TableId, Name = view.Name, Definition = json, Version = 1 });
            await db.SaveChangesAsync(token);
        }
        else
        {
            var affected = await db.Set<SavedViewRow>().Where(v => v.Id == view.Id && v.TenantId == view.TenantId && v.TableId == view.TableId && v.Version == view.Version - 1)
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.Name, view.Name).SetProperty(v => v.Definition, json).SetProperty(v => v.Version, view.Version), token);
            if (affected == 0) throw new ConflictException("view_version_conflict", "View has changed.");
        }
    }
    public async Task DeleteAsync(Guid tenantId, Guid tableId, Guid id, int version, CancellationToken token)
    {
        var affected = await db.Set<SavedViewRow>().Where(v => v.TenantId == tenantId && v.TableId == tableId && v.Id == id && v.Version == version).ExecuteDeleteAsync(token);
        if (affected == 0) throw new ConflictException("view_version_conflict", "View has changed or was removed.");
    }
}
