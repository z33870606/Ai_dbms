namespace TableMint.Infrastructure.Persistence;

internal sealed class WorkspaceRow
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public string? PersonalOwnerUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>刪除（可還原）的時間。有值時所有成員都看不到，只出現在管理者的「已刪除的工作區」。</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    public string? DeletedByUserId { get; set; }
}
