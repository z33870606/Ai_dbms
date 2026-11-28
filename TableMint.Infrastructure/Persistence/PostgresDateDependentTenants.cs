using Microsoft.EntityFrameworkCore;
using TableMint.Application.Formulas;

namespace TableMint.Infrastructure.Persistence;

/// <summary>有統計條件或期間（fields.RollupOptions 不是 null）的工作區；是否真的隨日期變動由 DailyRecompute 判斷。</summary>
public sealed class PostgresDateDependentTenants(AppDbContext dbContext) : IDateDependentTenants
{
    public async Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken) =>
        await (from field in dbContext.Fields.AsNoTracking()
               join table in dbContext.Tables.AsNoTracking() on field.TableId equals table.Id
               join workspace in dbContext.Workspaces.AsNoTracking() on table.TenantId equals workspace.Id
               where field.RollupOptions != null && field.IsActive && table.DeletedAt == null && workspace.DeletedAt == null
               select table.TenantId)
            .Distinct()
            .ToListAsync(cancellationToken);
}
