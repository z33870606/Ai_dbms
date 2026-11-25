using TableMint.Application.Abstractions;
using TableMint.Application.Errors;

namespace TableMint.Application.JobRoles;

// 職務（倉管、出貨……）只決定看得到哪些頁面；能改什麼仍由權限等級（admin／editor／viewer）決定，兩者分開。
public sealed record JobRole(Guid Id, Guid TenantId, string Name, bool CanOpenTables, int Version);
public sealed record SaveJobRoleRequest(string? Name, bool CanOpenTables = false, int ExpectedVersion = 0);
public sealed record SetMemberJobRolesRequest(IReadOnlyList<Guid>? JobRoleIds);

public interface IJobRoleRepository
{
    Task<IReadOnlyList<JobRole>> ListAsync(Guid tenantId, CancellationToken token);
    Task<JobRole?> GetAsync(Guid tenantId, Guid id, CancellationToken token);
    Task AddAsync(JobRole role, CancellationToken token);
    /// <summary>以 Version 條件更新；版本不符回 409 job_role_version_conflict。</summary>
    Task UpdateAsync(JobRole role, CancellationToken token);
    Task DeleteAsync(Guid tenantId, Guid id, int version, CancellationToken token);
    /// <summary>每位成員的職務 Id（userId → 職務），只含有職務的成員。</summary>
    Task<IReadOnlyDictionary<string, Guid[]>> ListMemberRolesAsync(Guid workspaceId, CancellationToken token);
    Task<Guid[]> GetMemberRolesAsync(Guid workspaceId, string userId, CancellationToken token);
    /// <summary>整組取代成員的職務；成員不存在回 404 member_not_found。</summary>
    Task SetMemberRolesAsync(Guid workspaceId, string userId, IReadOnlyList<Guid> roleIds, CancellationToken token);
    /// <summary>用到這個職務的頁面名稱（刪除前檢查）。</summary>
    Task<IReadOnlyList<string>> PagesUsingAsync(Guid tenantId, Guid id, CancellationToken token);
}

public sealed class JobRoleManagement(IJobRoleRepository roles, ITenantContext tenant)
{
    public const int MaxRoles = 50;
    public const int MaxName = 50;

    public Task<IReadOnlyList<JobRole>> ListAsync(CancellationToken token) => roles.ListAsync(tenant.TenantId, token);

    public async Task<JobRole> SaveAsync(Guid? id, SaveJobRoleRequest request, CancellationToken token)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxName)
            throw new RequestValidationException("invalid_job_role_name", $"Job role name must contain 1 to {MaxName} characters.");
        var existing = await roles.ListAsync(tenant.TenantId, token);
        if (existing.Any(r => r.Id != id && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new ConflictException("job_role_name_taken", "Another job role already uses this name.");
        if (id is null)
        {
            if (existing.Count >= MaxRoles) throw new RequestValidationException("too_many_job_roles", $"A workspace can have at most {MaxRoles} job roles.");
            var created = new JobRole(Guid.NewGuid(), tenant.TenantId, name, request.CanOpenTables, 1);
            await roles.AddAsync(created, token);
            return created;
        }
        var current = existing.SingleOrDefault(r => r.Id == id) ?? throw NotFound();
        if (current.Version != request.ExpectedVersion) throw new ConflictException("job_role_version_conflict", "Job role has changed.");
        var updated = current with { Name = name, CanOpenTables = request.CanOpenTables, Version = current.Version + 1 };
        await roles.UpdateAsync(updated, token);
        return updated;
    }

    /// <summary>範本用：工作區已有同名職務（忽略大小寫與前後空白）就沿用，沒有才建立。</summary>
    public async Task<JobRole> EnsureAsync(string name, CancellationToken token)
    {
        var existing = (await roles.ListAsync(tenant.TenantId, token))
            .FirstOrDefault(role => string.Equals(role.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
        return existing ?? await SaveAsync(null, new SaveJobRoleRequest(name), token);
    }

    public async Task DeleteAsync(Guid id, int version, CancellationToken token)
    {
        _ = await roles.GetAsync(tenant.TenantId, id, token) ?? throw NotFound();
        // 頁面只給這個職務看時，刪掉職務會讓頁面變成「全部人可看」，所以先擋下。
        var pages = await roles.PagesUsingAsync(tenant.TenantId, id, token);
        if (pages.Count > 0)
            throw new ConflictException("job_role_in_use", "Pages are limited to this job role.",
                new Dictionary<string, object?> { ["pages"] = pages });
        await roles.DeleteAsync(tenant.TenantId, id, version, token);
    }

    /// <summary>成員面板指派職務。workspaceId 來自路由，由呼叫端先確認是該工作區的管理者。</summary>
    public async Task<Guid[]> SetMemberRolesAsync(Guid workspaceId, string userId, SetMemberJobRolesRequest request, CancellationToken token)
    {
        var ids = (request.JobRoleIds ?? []).Distinct().ToArray();
        if (ids.Length > MaxRoles) throw new RequestValidationException("too_many_job_roles", "Too many job roles.");
        var known = (await roles.ListAsync(workspaceId, token)).Select(r => r.Id).ToHashSet();
        if (ids.Any(r => !known.Contains(r))) throw NotFound();
        await roles.SetMemberRolesAsync(workspaceId, userId, ids, token);
        return ids;
    }

    private static NotFoundException NotFound() => new("job_role_not_found", "Job role was not found.");
}

/// <summary>目前看頁面的人：管理者看得到全部；其他人只看沒限定職務、或限定職務有自己的頁面。</summary>
public sealed record PageViewer(bool IsAdmin, IReadOnlyList<Guid> JobRoleIds, bool CanOpenTables)
{
    public bool CanSee(IReadOnlyList<Guid> pageRoleIds) =>
        IsAdmin || pageRoleIds.Count == 0 || pageRoleIds.Any(JobRoleIds.Contains);

    /// <summary>管理者「以〔職務〕預覽」：當成只有這個職務的一般成員。</summary>
    public PageViewer As(JobRole role) => new(false, [role.Id], role.CanOpenTables);
}

public interface IPageViewerContext
{
    Task<PageViewer> GetAsync(CancellationToken token);
}
