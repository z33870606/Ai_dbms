using TableMint.Application.Abstractions;

namespace TableMint.WebApi.Tests;

/// <summary>
/// 單一工作區的 API 測試用：免登入環境現在也走多工作區判斷（WorkspaceResolutionMiddleware），
/// 這個替身讓每個請求都是固定測試工作區的管理者，不碰資料庫。工作區的建立、刪除與權限由其他測試負責。
/// </summary>
internal sealed class FixedAdminWorkspaceProvisioner(Guid workspaceId) : IWorkspaceProvisioner
{
    private WorkspaceAccess Access => new(workspaceId, "測試工作區", WorkspaceRoles.Admin, IsPersonal: true);

    public Task<WorkspaceAccess> EnsurePersonalWorkspaceAsync(string userId, string? displayName, CancellationToken cancellationToken) =>
        Task.FromResult(Access);

    public Task<IReadOnlyList<WorkspaceAccess>> ListAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WorkspaceAccess>>([Access]);

    public Task<WorkspaceAccess?> GetAccessAsync(string userId, Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(id == workspaceId ? Access : null);

    public Task<WorkspaceAccess> CreateAsync(string userId, string name, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Single-workspace API tests do not create workspaces.");

    public Task DeleteAsync(string userId, Guid id, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Workspace deletion is covered by WorkspaceDeletionTests.");

    public Task<IReadOnlyList<DeletedWorkspace>> ListDeletedAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DeletedWorkspace>>([]);

    public Task<WorkspaceAccess> RestoreAsync(string userId, Guid id, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Workspace restore is covered by WorkspaceDeletionTests.");

    public Task PurgeAsync(string userId, Guid id, string confirmName, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Workspace purge is covered by WorkspaceDeletionTests.");
}
