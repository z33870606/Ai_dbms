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
/// <summary>資料修改紀錄：每次新增／修改／刪除／還原一筆資料寫一列，Changes 為逐欄前後值。</summary>
internal sealed class RecordChangeRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid TableId { get; set; }
    public Guid RecordId { get; set; }
    public required string Kind { get; set; }
    public required string Source { get; set; }
    public string? ActorId { get; set; }
    public string? ActorName { get; set; }
    public DateTimeOffset At { get; set; }
    public int Version { get; set; }
    public JsonElement Changes { get; set; }
    /// <summary>來源的出處，例如「inbox:{收件匣項目 Id}」；一般修改為 null。</summary>
    public string? SourceRef { get; set; }
}
