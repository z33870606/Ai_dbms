using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.JobRoles;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresJobRoleRepository(AppDbContext db) : IJobRoleRepository
{
    public async Task<IReadOnlyList<JobRole>> ListAsync(Guid tenantId, CancellationToken token) =>
        await db.JobRoles.AsNoTracking().Where(r => r.TenantId == tenantId).OrderBy(r => r.Name).ThenBy(r => r.Id)
            .Select(r => new JobRole(r.Id, r.TenantId, r.Name, r.CanOpenTables, r.Version)).ToArrayAsync(token);

    public async Task<JobRole?> GetAsync(Guid tenantId, Guid id, CancellationToken token) =>
        await db.JobRoles.AsNoTracking().Where(r => r.TenantId == tenantId && r.Id == id)
            .Select(r => new JobRole(r.Id, r.TenantId, r.Name, r.CanOpenTables, r.Version)).SingleOrDefaultAsync(token);

    public async Task AddAsync(JobRole role, CancellationToken token)
    {
        db.JobRoles.Add(new JobRoleRow { Id = role.Id, TenantId = role.TenantId, Name = role.Name, CanOpenTables = role.CanOpenTables, Version = role.Version });
        await SaveUniqueAsync(token);
    }

    public async Task UpdateAsync(JobRole role, CancellationToken token)
    {
        int affected;
        try
        {
            affected = await db.JobRoles
                .Where(r => r.TenantId == role.TenantId && r.Id == role.Id && r.Version == role.Version - 1)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, role.Name).SetProperty(r => r.CanOpenTables, role.CanOpenTables)
                    .SetProperty(r => r.Version, role.Version), token);
        }
        catch (Exception error) when (IsUniqueViolation(error)) { throw NameTaken(); }
        if (affected == 0) throw new ConflictException("job_role_version_conflict", "Job role has changed.");
    }

    public async Task DeleteAsync(Guid tenantId, Guid id, int version, CancellationToken token)
    {
        var affected = await db.JobRoles.Where(r => r.TenantId == tenantId && r.Id == id && r.Version == version).ExecuteDeleteAsync(token);
        if (affected == 0) throw new ConflictException("job_role_version_conflict", "Job role has changed or was removed.");
    }

    public async Task<IReadOnlyDictionary<string, Guid[]>> ListMemberRolesAsync(Guid workspaceId, CancellationToken token) =>
        (await db.MemberJobRoles.AsNoTracking().Where(m => m.WorkspaceId == workspaceId).ToListAsync(token))
            .GroupBy(m => m.UserId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(m => m.JobRoleId).ToArray(), StringComparer.Ordinal);

    public async Task<Guid[]> GetMemberRolesAsync(Guid workspaceId, string userId, CancellationToken token) =>
        await db.MemberJobRoles.AsNoTracking().Where(m => m.WorkspaceId == workspaceId && m.UserId == userId)
            .Select(m => m.JobRoleId).ToArrayAsync(token);

    public async Task SetMemberRolesAsync(Guid workspaceId, string userId, IReadOnlyList<Guid> roleIds, CancellationToken token)
    {
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(token) : null;
        var member = await db.WorkspaceMembers.AnyAsync(m => m.WorkspaceId == workspaceId && m.UserId == userId, token);
        if (!member) throw new NotFoundException("member_not_found", "Member was not found.");
        await db.MemberJobRoles.Where(m => m.WorkspaceId == workspaceId && m.UserId == userId).ExecuteDeleteAsync(token);
        db.MemberJobRoles.AddRange(roleIds.Select(id => new MemberJobRoleRow { WorkspaceId = workspaceId, UserId = userId, JobRoleId = id }));
        await db.SaveChangesAsync(token);
        if (transaction is not null) await transaction.CommitAsync(token);
    }

    public async Task<IReadOnlyList<string>> PagesUsingAsync(Guid tenantId, Guid id, CancellationToken token) =>
        await db.Set<DashboardRow>().AsNoTracking().Where(d => d.TenantId == tenantId && d.RoleIds.Contains(id))
            .OrderBy(d => d.Name).Select(d => d.Name).ToArrayAsync(token);

    private async Task SaveUniqueAsync(CancellationToken token)
    {
        try { await db.SaveChangesAsync(token); }
        catch (Exception error) when (IsUniqueViolation(error)) { db.ChangeTracker.Clear(); throw NameTaken(); }
    }

    private static bool IsUniqueViolation(Exception error) =>
        (error.InnerException ?? error) is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation };

    private static ConflictException NameTaken() => new("job_role_name_taken", "Another job role already uses this name.");
}
