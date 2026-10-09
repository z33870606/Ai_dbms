namespace TableMint.Infrastructure.Persistence;

internal sealed class WorkspaceRow
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public string? PersonalOwnerUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
