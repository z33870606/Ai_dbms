using System.Globalization;
using System.Text.Json;

namespace TableMint.Domain.Tables;

/// <summary>
/// 表單條件顯示的判斷規則。前端 formLayout.js 的 hiddenFieldIds 必須維持相同語意：
/// 依排版順序處理；群組標題條件不成立時，整個群組的欄位隱藏；
/// 來源欄位本身被隱藏時，依賴它的項目也隱藏；來源欄位已停用或不存在時，條件視為不存在（顯示）。
/// </summary>
public static class FormRules
{
    /// <summary>新增資料時「今天」所用的時區（台灣，無日光節約）。</summary>
    public static readonly TimeSpan TodayOffset = TimeSpan.FromHours(8);

    public static DateOnly Today(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(TodayOffset).DateTime);

    public static IReadOnlySet<Guid> HiddenFieldIds(
        IReadOnlyList<FieldDefinition> fields,
        IReadOnlyList<FormLayoutItem>? layout,
        JsonElement data)
    {
        var hidden = new HashSet<Guid>();
        if (layout is null || data.ValueKind is not JsonValueKind.Object) return hidden;

        var active = fields.Where(field => field.IsActive).ToDictionary(field => field.Id);
        var groupVisible = true;
        foreach (var item in layout)
        {
            if (item.FieldId is not Guid fieldId)
            {
                groupVisible = Holds(item.VisibleWhen, active, hidden, data);
                continue;
            }

            if (!active.ContainsKey(fieldId)) continue;
            if (!groupVisible || !Holds(item.VisibleWhen, active, hidden, data)) hidden.Add(fieldId);
        }

        return hidden;
    }

    private static bool Holds(
        FormCondition? condition,
        IReadOnlyDictionary<Guid, FieldDefinition> active,
        IReadOnlySet<Guid> hidden,
        JsonElement data)
    {
        if (condition is null || !active.TryGetValue(condition.FieldId, out var source)) return true;
        if (hidden.Contains(source.Id)) return false;

        var text = ValueText(source, data);
        return condition.Operator switch
        {
            FormCondition.FilledOperator => text is not null,
            FormCondition.EmptyOperator => text is null,
            FormCondition.EqualsOperator => text is not null && SameValue(source, text, condition.Value),
            FormCondition.NotEqualsOperator => text is null || !SameValue(source, text, condition.Value),
            _ => true,
        };
    }

    /// <summary>空白（不存在、null、只有空白的字串）回傳 null。</summary>
    public static string? ValueText(FieldDefinition field, JsonElement data)
    {
        if (!data.TryGetProperty(field.FieldKey, out var value)) return null;
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null,
        };
        return string.IsNullOrEmpty(text) ? null : text;
    }

    public static bool SameValue(FieldDefinition field, string text, string? expected)
    {
        if (expected is null) return false;
        if (field.Type is FieldType.Number)
            return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var left) &&
                   decimal.TryParse(expected.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var right) &&
                   left == right;
        return string.Equals(text, expected.Trim(), StringComparison.Ordinal);
    }
}
