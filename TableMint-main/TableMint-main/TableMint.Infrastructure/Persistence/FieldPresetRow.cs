using System.Text.Json;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

internal sealed class FieldPresetRow
{
    public Guid Id { get; set; }

    public Guid WorkspaceId { get; set; }

    public required string Label { get; set; }

    public FieldType Type { get; set; }

    public bool Required { get; set; }

    public NumberMode? NumberMode { get; set; }

    public JsonElement Options { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
