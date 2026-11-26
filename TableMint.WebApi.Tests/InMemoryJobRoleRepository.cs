using TableMint.Application.Errors;
using TableMint.Application.JobRoles;

namespace TableMint.WebApi.Tests;

// 記憶體版職務：API 測試只需要「職務與成員職務」的存取行為；頁面可見範圍對 PostgreSQL 的驗證在 Infrastructure 的 PageRoleTests。
internal sealed class InMemoryJobRoleRepository : IJobRoleRepository
{
    private readonly Dictionary<Guid, JobRole> roles = [];
    private readonly Dictionary<(Guid WorkspaceId, string UserId), Guid[]> members = [];

    public Task<IReadOnlyList<JobRole>> ListAsync(Guid tenantId, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<JobRole>>(roles.Values.Where(r => r.TenantId == tenantId).OrderBy(r => r.Name).ToArray());

    public Task<JobRole?> GetAsync(Guid tenantId, Guid id, CancellationToken token) =>
        Task.FromResult(roles.TryGetValue(id, out var r) && r.TenantId == tenantId ? r : null);

    public Task AddAsync(JobRole role, CancellationToken token) { roles[role.Id] = role; return Task.CompletedTask; }

    public Task UpdateAsync(JobRole role, CancellationToken token)
    {
        if (!roles.TryGetValue(role.Id, out var current) || current.Version != role.Version - 1)
            throw new ConflictException("job_role_version_conflict", "Job role has changed.");
        roles[role.Id] = role; return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid tenantId, Guid id, int version, CancellationToken token)
    {
        if (!roles.TryGetValue(id, out var r) || r.TenantId != tenantId || r.Version != version)
            throw new ConflictException("job_role_version_conflict", "Job role has changed.");
        roles.Remove(id); return Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<string, Guid[]>> ListMemberRolesAsync(Guid workspaceId, CancellationToken token) =>
        Task.FromResult<IReadOnlyDictionary<string, Guid[]>>(members.Where(m => m.Key.WorkspaceId == workspaceId && m.Value.Length > 0)
            .ToDictionary(m => m.Key.UserId, m => m.Value));

    public Task<Guid[]> GetMemberRolesAsync(Guid workspaceId, string userId, CancellationToken token) =>
        Task.FromResult(members.TryGetValue((workspaceId, userId), out var ids) ? ids : []);

    public Task SetMemberRolesAsync(Guid workspaceId, string userId, IReadOnlyList<Guid> roleIds, CancellationToken token)
    {
        members[(workspaceId, userId)] = roleIds.ToArray(); return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> PagesUsingAsync(Guid tenantId, Guid id, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<string>>([]);
}
