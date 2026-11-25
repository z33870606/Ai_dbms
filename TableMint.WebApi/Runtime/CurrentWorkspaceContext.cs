using TableMint.Application.Abstractions;

namespace TableMint.WebApi.Runtime;

public sealed class CurrentWorkspaceContext : ITenantContext
{
    private WorkspaceAccess? access;

    public Guid TenantId => Access.WorkspaceId;

    public WorkspaceAccess Access => access ?? throw new InvalidOperationException(
        "The current Workspace has not been resolved for this request.");

    public bool IsResolved => access is not null;

    public void Initialize(WorkspaceAccess workspaceAccess)
    {
        if (access is not null)
        {
            throw new InvalidOperationException(
                "The current Workspace has already been resolved for this request.");
        }

        access = workspaceAccess;
    }
}
