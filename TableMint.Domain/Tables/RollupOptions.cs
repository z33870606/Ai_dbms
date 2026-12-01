using System.Text.Json;

namespace TableMint.Domain.Tables;

/// <summary>
/// 統計明細表的進階設定：統計方式、條件與期間。沒有設定（null）＝加總全部明細（來源是連結本身時為筆數）。
/// </summary>
/// <param name="Function"><c>sum</c>（加總，來源是連結時為筆數）或 <c>avg</c>（平均，沒有符合的明細時空白）。</param>
/// <param name="Filters">明細要符合的條件（全部成立才算），形狀同檢視篩選；欄位可以是明細表的帶入欄。</param>
/// <param name="PeriodFieldId">期間用的日期欄（明細表的日期欄或帶出日期的帶入欄）。</param>
/// <param name="PeriodDays">只算日期在「台灣時間今天往前 N 天內」（含今天、不含未來）的明細。</param>
public sealed record RollupOptions(
    string? Function = null,
    IReadOnlyList<RollupCondition>? Filters = null,
    Guid? PeriodFieldId = null,
    int? PeriodDays = null)
{
    public string Function { get; init; } = Function ?? "sum";

    public IReadOnlyList<RollupCondition> Filters { get; init; } = Filters ?? [];

    public const string Sum = "sum";
    public const string Average = "avg";
    public const int MaxFilters = 10;
    public const int MaxPeriodDays = 3650;

    /// <summary>結果會隨日期改變（有期間或「今天」條件），需要每天重算。</summary>
    public bool DependsOnToday =>
        PeriodDays is not null ||
        Filters.Any(filter => filter.Value is { ValueKind: JsonValueKind.String } value && value.GetString() == "today");

    /// <summary>沒有任何進階設定時以 null 保存，舊的加總欄位不受影響。</summary>
    public bool IsPlain => Function == Sum && Filters.Count == 0 && PeriodDays is null;

    public IEnumerable<Guid> FieldIds =>
        Filters.Select(filter => filter.FieldId)
            .Concat(Filters.Select(filter => filter.CompareFieldId).OfType<Guid>())
            .Concat(PeriodFieldId is Guid period ? [period] : []);
}

/// <summary>統計明細表的一個條件；運算與值的規則同檢視篩選（eq、ne、gt、gte、lt、lte、contains、empty、notEmpty）。</summary>
/// <param name="CompareFieldId">和明細表的另一個數字欄比（例如數量 &gt; 帶入的商品現有庫存）；有它就不填 Value，兩邊都要是數字。</param>
public sealed record RollupCondition(Guid FieldId, string Operator, JsonElement? Value = null, Guid? CompareFieldId = null);
