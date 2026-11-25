namespace TableMint.Application.Abstractions;

public interface IWorkspaceProvisioner
{
    Task<WorkspaceAccess> EnsurePersonalWorkspaceAsync(
        string userId,
        string? displayName,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WorkspaceAccess>> ListAsync(
        string userId,
        CancellationToken cancellationToken);

    Task<WorkspaceAccess?> GetAccessAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken);

    Task<WorkspaceAccess> CreateAsync(
        string userId,
        string name,
        CancellationToken cancellationToken);

    /// <summary>
    /// 刪除（可還原）。只有這個工作區的管理者可以；個人工作區不能刪除。
    /// 刪除後所有成員都讀不到，也不會出現在 ListAsync。
    /// </summary>
    Task DeleteAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken);

    /// <summary>自己是管理者、已刪除的工作區。</summary>
    Task<IReadOnlyList<DeletedWorkspace>> ListDeletedAsync(
        string userId,
        CancellationToken cancellationToken);

    Task<WorkspaceAccess> RestoreAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken);

    /// <summary>
    /// 永久刪除已刪除的工作區：資料表、資料、頁面、職務、成員、修改紀錄在同一個交易裡全部清掉。
    /// confirmName 必須與工作區名稱相同。
    /// </summary>
    Task PurgeAsync(
        string userId,
        Guid workspaceId,
        string confirmName,
        CancellationToken cancellationToken);
}

public sealed record WorkspaceAccess(
    Guid WorkspaceId,
    string WorkspaceName,
    string Role,
    bool IsPersonal = false);

public sealed record DeletedWorkspace(
    Guid Id,
    string Name,
    DateTimeOffset DeletedAt);
