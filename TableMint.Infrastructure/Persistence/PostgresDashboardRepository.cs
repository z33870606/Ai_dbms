using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Dashboards;
using TableMint.Application.Errors;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresDashboardRepository(AppDbContext db) : IDashboardRepository
{
    public async Task<IReadOnlyList<Dashboard>> ListAsync(Guid tenantId, CancellationToken token) =>
        (await db.Set<DashboardRow>().AsNoTracking().Where(d => d.TenantId == tenantId).OrderBy(d => d.Name).ThenBy(d => d.Id).ToListAsync(token))
        .Select(Map).ToArray();

    public async Task<Dashboard?> GetAsync(Guid tenantId, Guid id, CancellationToken token)
    {
        var row = await db.Set<DashboardRow>().AsNoTracking().SingleOrDefaultAsync(d => d.TenantId == tenantId && d.Id == id, token);
        return row is null ? null : Map(row);
    }

    public async Task SaveAsync(Dashboard dashboard, bool create, CancellationToken token)
    {
        var json = JsonSerializer.SerializeToElement(dashboard.Widgets);
        if (create)
        {
            db.Add(new DashboardRow { Id = dashboard.Id, TenantId = dashboard.TenantId, Name = dashboard.Name, Widgets = json, Version = 1, RoleIds = dashboard.RoleIds.ToArray() });
            await db.SaveChangesAsync(token);
            return;
        }
        var roleIds = dashboard.RoleIds.ToArray();
        // 以版本號做條件更新：兩位管理者同時編輯時，後存的一方收到 409，不會默默蓋掉別人的版面。
        var affected = await db.Set<DashboardRow>()
            .Where(d => d.Id == dashboard.Id && d.TenantId == dashboard.TenantId && d.Version == dashboard.Version - 1)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Name, dashboard.Name).SetProperty(d => d.Widgets, json)
                .SetProperty(d => d.RoleIds, roleIds).SetProperty(d => d.Version, dashboard.Version), token);
        if (affected == 0) throw new ConflictException("dashboard_version_conflict", "Dashboard has changed.");
    }

    public async Task DeleteAsync(Guid tenantId, Guid id, int version, CancellationToken token)
    {
        var affected = await db.Set<DashboardRow>().Where(d => d.TenantId == tenantId && d.Id == id && d.Version == version).ExecuteDeleteAsync(token);
        if (affected == 0) throw new ConflictException("dashboard_version_conflict", "Dashboard has changed or was removed.");
    }

    private static Dashboard Map(DashboardRow row) =>
        new(row.Id, row.TenantId, row.Name, row.Widgets.Deserialize<DashboardWidget[]>() ?? [], row.Version, row.RoleIds);
}
