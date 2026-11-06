using System.Text.Json;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

/// <summary>
/// 新增資料時補上表單設定的預設值：只補「沒有送這個欄位」的情況，送了 null 或空白代表使用者刻意清空。
/// 表單、格線新增列、明細與批次貼上都經過這裡；匯入與範本建立的是新表，沒有表單設定，不受影響。
/// 欄位規則改過而不再合法的預設值會略過（不阻擋新增），由設計器提示管理者修正。
/// </summary>
public static class FormDefaults
{
    public static bool Supports(FieldDefinition field) =>
        field.Type is FieldType.Text or FieldType.Number or FieldType.Date or FieldType.SingleSelect;

    public static JsonElement Apply(Table table, JsonElement submitted, DateTimeOffset now)
    {
        if (table.FormLayout is null || submitted.ValueKind is not JsonValueKind.Object) return submitted;

        Dictionary<string, JsonElement>? values = null;
        foreach (var item in table.FormLayout)
        {
            if (item.FieldId is not Guid fieldId || (item.DefaultValue is null && !item.DefaultToday)) continue;
            var field = table.Fields.FirstOrDefault(candidate => candidate.Id == fieldId && candidate.IsActive);
            if (field is null || !Supports(field) || submitted.TryGetProperty(field.FieldKey, out _)) continue;

            var value = item.DefaultToday && field.Type is FieldType.Date
                ? JsonSerializer.SerializeToElement(FormRules.Today(now).ToString("yyyy-MM-dd"))
                : item.DefaultValue;
            if (value is not JsonElement element || element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
            if (!IsValid(field, element)) continue;

            values ??= submitted.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
            values[field.FieldKey] = element.Clone();
        }

        return values is null ? submitted : JsonSerializer.SerializeToElement(values);
    }

    public static bool IsValid(FieldDefinition field, JsonElement value)
    {
        var data = JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement> { [field.FieldKey] = value });
        return new DynamicValidator().Validate(new TableSchema(0, [field]), data).IsValid;
    }
}
