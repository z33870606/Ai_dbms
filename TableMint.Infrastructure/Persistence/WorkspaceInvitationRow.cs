namespace TableMint.Infrastructure.Persistence;

internal sealed class WorkspaceInvitationRow
{
    public Guid Id { get; set; }

    public Guid WorkspaceId { get; set; }

    public required string Role { get; set; }

    /// <summary>邀請 Token 的 SHA-256（小寫十六進位），不保存明文。</summary>
    public required string TokenHash { get; set; }

    public required string CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? AcceptedAt { get; set; }

    public string? AcceptedByUserId { get; set; }

    /// <summary>給管理者看的備註名稱（例如「小陳」），待接受清單用。</summary>
    public string? Note { get; set; }

    /// <summary>加入時一起給的職務；接受時只指派還存在的職務。</summary>
    public Guid[] JobRoleIds { get; set; } = [];
}
