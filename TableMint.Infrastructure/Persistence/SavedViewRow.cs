using System.Text.Json;

namespace TableMint.Infrastructure.Persistence;

internal sealed class SavedViewRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid TableId { get; set; }
    public required string Name { get; set; }
    public JsonElement Definition { get; set; }
    public int Version { get; set; }
}
