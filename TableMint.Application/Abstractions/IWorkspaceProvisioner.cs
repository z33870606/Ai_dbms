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
}

public sealed record WorkspaceAccess(
    Guid WorkspaceId,
    string WorkspaceName,
    string Role);
