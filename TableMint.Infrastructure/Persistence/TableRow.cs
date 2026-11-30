namespace TableMint.Infrastructure.Persistence;

internal sealed class TableRow
{
    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public required string Name { get; set; }

    public int SchemaVersion { get; set; }

    public int Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Guid? DisplayFieldId { get; set; }

    public System.Text.Json.JsonElement? FormLayout { get; set; }

    public bool ApprovalEnabled { get; set; }

    public Guid[] HiddenTotalFieldIds { get; set; } = [];
    public Guid[] SummaryFieldIds { get; set; } = [];
}
