namespace TableMint.Application.Abstractions;

public interface IWorkspaceMembership
{
    Task<IReadOnlyList<WorkspaceMember>> ListMembersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken);

    /// <summary>
    /// 建立一次性邀請。回傳的 Token 只在此時出現一次，資料庫只保存雜湊。
    /// <paramref name="note"/> 是給管理者看的備註名稱（例如「小陳」）；<paramref name="jobRoleIds"/> 是加入時一起給的職務（呼叫端先檢查屬於這個工作區）。
    /// </summary>
    Task<WorkspaceInvitation> CreateInvitationAsync(
        Guid workspaceId,
        string role,
        string createdByUserId,
        CancellationToken cancellationToken,
        string? note = null,
        IReadOnlyList<Guid>? jobRoleIds = null);

    /// <summary>還沒被接受、也還沒過期的邀請（不含 Token，連結只在建立時出現一次），附備註與職務。</summary>
    Task<IReadOnlyList<PendingInvitation>> ListInvitationsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken);

    /// <summary>作廢邀請：之後用這個連結加入會回 invitation_not_found。已接受或不存在回 404。</summary>
    Task RevokeInvitationAsync(
        Guid workspaceId,
        Guid invitationId,
        CancellationToken cancellationToken);

    Task<WorkspaceAccess> AcceptInvitationAsync(
        string token,
        string userId,
        string? displayName,
        CancellationToken cancellationToken);

    Task<WorkspaceMember> UpdateRoleAsync(
        Guid workspaceId,
        string userId,
        string role,
        CancellationToken cancellationToken);

    Task RemoveMemberAsync(
        Guid workspaceId,
        string userId,
        CancellationToken cancellationToken);

    /// <summary>
    /// 只在這個成員的 DisplayName 是空的時候寫入。已有名稱則原樣回傳。
    /// </summary>
    Task<WorkspaceMember> FillDisplayNameIfEmptyAsync(
        Guid workspaceId,
        string userId,
        string? displayName,
        CancellationToken cancellationToken);
}

public sealed record WorkspaceMember(
    string UserId,
    string? DisplayName,
    string Role,
    DateTimeOffset JoinedAt);

public sealed record WorkspaceInvitation(
    Guid Id,
    Guid WorkspaceId,
    string Role,
    DateTimeOffset ExpiresAt,
    string Token,
    string? Note = null,
    IReadOnlyList<Guid>? JobRoleIds = null);

public sealed record PendingInvitation(
    Guid Id,
    string Role,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    string? Note = null,
    IReadOnlyList<Guid>? JobRoleIds = null);

public static class WorkspaceRoles
{
    public const string Admin = "admin";
    public const string Editor = "editor";
    public const string Viewer = "viewer";

    public static readonly TimeSpan InvitationLifetime = TimeSpan.FromDays(7);

    public static readonly IReadOnlyList<string> All = [Admin, Editor, Viewer];

    // 角色以小寫字串存進 workspace_members.Role，比對時必須完全相同。
    public static bool IsValid(string? role) =>
        role is not null && All.Contains(role, StringComparer.Ordinal);
}
