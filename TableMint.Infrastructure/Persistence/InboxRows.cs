using System.Text.Json;

namespace TableMint.Infrastructure.Persistence;

/// <summary>收件匣設定：哪些表是客戶、訂單、明細、商品（一個工作區一份）。</summary>
internal sealed class InboxSettingsRow
{
    public Guid TenantId { get; set; }
    public JsonElement Definition { get; set; }
}

/// <summary>收件匣的一則訊息：原文、分析出的提案、處理狀態，以及確認後寫入了哪些資料。</summary>
internal sealed class InboxItemRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Source { get; set; }
    public required string Text { get; set; }
    public required string Status { get; set; }
    public JsonElement? Proposal { get; set; }
    public JsonElement? Written { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? ResolvedBy { get; set; }
    public int Version { get; set; }
}

/// <summary>有範圍的別名規則：說法 → 某張表的某筆資料，可限定只在某個往來對象適用。</summary>
internal sealed class InboxAliasRuleRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Term { get; set; }
    public Guid TargetTableId { get; set; }
    public Guid TargetRecordId { get; set; }
    public Guid? ScopeTableId { get; set; }
    public Guid? ScopeRecordId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public Guid? SourceItemId { get; set; }
}
