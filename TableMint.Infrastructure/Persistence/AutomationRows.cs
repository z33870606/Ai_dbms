using System.Text.Json;
namespace TableMint.Infrastructure.Persistence;
internal sealed class AutomationRuleRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid TableId { get; set; }
    public required string Name { get; set; }
    public bool Enabled { get; set; }
    public JsonElement Definition { get; set; }
    public int Version { get; set; }
}
internal sealed class AutomationLogRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid TableId { get; set; }
    public Guid RuleId { get; set; }
    public Guid RecordId { get; set; }
    public required string Outcome { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset At { get; set; }
}
