namespace TableMint.Infrastructure.Persistence;

internal sealed class WorkspaceMemberRow
{
    public Guid WorkspaceId { get; set; }

    public required string UserId { get; set; }

    public required string Role { get; set; }

    public string? DisplayName { get; set; }

    public DateTimeOffset JoinedAt { get; set; }
}
