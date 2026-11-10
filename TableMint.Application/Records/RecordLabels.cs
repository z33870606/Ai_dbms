using System.Globalization;
using System.Text.Json;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

/// <summary>
/// 一筆資料的名稱（連結選單、匯出與依名稱匯入共用）：資料表指定的「代表一筆資料的欄位」，
/// 沒指定或已停用時用第一個啟用中的文字欄；都沒有值時回 null。
/// </summary>
public static class RecordLabels
{
    public static FieldDefinition? LabelField(Table table)
    {
        var chosen = table.DisplayFieldId is Guid id ? table.Fields.FirstOrDefault(f => f.Id == id && f.IsActive) : null;
        return chosen ?? table.Fields.OrderBy(f => f.Position).FirstOrDefault(f => f.IsActive && f.Type is FieldType.Text);
    }

    public static string? Label(Table table, FieldDefinition? field, JsonElement data)
    {
        if (field is null || data.ValueKind is not JsonValueKind.Object || !data.TryGetProperty(field.FieldKey, out var value))
            return null;
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetDecimal().ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
        if (field.Type is FieldType.SingleSelect && text is not null)
            text = field.SelectOptions.FirstOrDefault(o => o.Value == text)?.Label ?? text;
        text = text?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }
}
