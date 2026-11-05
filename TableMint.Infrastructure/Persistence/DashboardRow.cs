using System.Text.Json;

namespace TableMint.Infrastructure.Persistence;

internal sealed class DashboardRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public JsonElement Widgets { get; set; }
    public int Version { get; set; }
}
