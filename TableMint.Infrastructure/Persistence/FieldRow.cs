using System.Text.Json;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

internal sealed class FieldRow
{
    public Guid Id { get; set; }

    public Guid TableId { get; set; }

    public required string FieldKey { get; set; }

    public required string Label { get; set; }

    public FieldType Type { get; set; }

    public bool Required { get; set; }

    public int? MinLength { get; set; }

    public int? MaxLength { get; set; }

    public TextFormat? TextFormat { get; set; }

    public NumberMode? NumberMode { get; set; }

    public decimal? NumberMin { get; set; }

    public decimal? NumberMax { get; set; }

    public JsonElement SelectOptions { get; set; }

    public int Position { get; set; }

    public bool IsActive { get; set; }

    public Guid? LinkedTableId { get; set; }

    public Guid? LookupSourceFieldId { get; set; }

    public Guid? LookupTargetFieldId { get; set; }

    public string? Expression { get; set; }

    public Guid? RollupLinkFieldId { get; set; }

    public Guid? RollupSourceFieldId { get; set; }

    /// <summary>Link 欄位是否為明細（見 FieldDefinition.IsDetail）。</summary>
    public bool IsDetail { get; set; }

    /// <summary>計算欄結果的小數位數（見 FieldDefinition.Decimals）。</summary>
    public int? Decimals { get; set; }

    /// <summary>統計明細表的統計方式、條件與期間（見 FieldDefinition.Rollup）；null＝加總全部。</summary>
    public JsonElement? RollupOptions { get; set; }
}
