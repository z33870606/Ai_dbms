using System.Text.Json;

namespace TableMint.Domain.Tables;

/// <summary>
/// 表單設定的一個項目：欄位或整列的群組標題。
/// 欄位可設定顯示條件與新增時的預設值；群組標題可設定顯示條件與預設收合，
/// 群組範圍是此標題到下一個標題之間的欄位。
/// </summary>
public sealed record FormLayoutItem(
    Guid? FieldId = null,
    int Width = 1,
    string? Title = null,
    FormCondition? VisibleWhen = null,
    JsonElement? DefaultValue = null,
    bool DefaultToday = false,
    bool Collapsed = false);

/// <summary>「當〔來源欄位〕〔運算〕〔值〕時才顯示」。來源必須排在被控制的項目之前。</summary>
public sealed record FormCondition(Guid FieldId, string Operator, string? Value = null)
{
    public const string EqualsOperator = "equals";
    public const string NotEqualsOperator = "notEquals";
    public const string FilledOperator = "filled";
    public const string EmptyOperator = "empty";

    public static bool IsKnown(string? op) =>
        op is EqualsOperator or NotEqualsOperator or FilledOperator or EmptyOperator;

    public bool NeedsValue => Operator is EqualsOperator or NotEqualsOperator;
}
