using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Domain.Tables;

namespace TableMint.Application.Validation;

/// <summary>
/// 檢查 Link 欄位指向的 Record 是否存在於同一個 Tenant 且未刪除。
/// 形狀錯誤由 <see cref="DynamicValidator"/> 回報，這裡略過不重複回報。
/// </summary>
internal static class LinkTargetValidator
{
    public static async Task<IReadOnlyList<ValidationError>> FindMissingTargetsAsync(
        IRecordRepository records,
        Guid tenantId,
        IEnumerable<FieldDefinition> fields,
        JsonElement data,
        JsonElement? existingData,
        CancellationToken cancellationToken)
    {
        var errors = new List<ValidationError>();
        if (data.ValueKind is not JsonValueKind.Object)
        {
            return errors;
        }

        foreach (var field in fields)
        {
            if (field.Type is not FieldType.Link ||
                !field.IsActive ||
                field.LinkedTableId is not Guid linkedTableId ||
                !data.TryGetProperty(field.FieldKey, out var value) ||
                value.ValueKind is not JsonValueKind.String ||
                !DynamicValidator.TryParseRecordId(value.GetString(), out var targetId))
            {
                continue;
            }

            // 未修改的舊值不重查：被引用的 Record 不允許刪除，舊值不會懸空。
            if (existingData is { ValueKind: JsonValueKind.Object } existing &&
                existing.TryGetProperty(field.FieldKey, out var existingValue) &&
                JsonElement.DeepEquals(value, existingValue))
            {
                continue;
            }

            var target = await records.GetAsync(
                tenantId,
                linkedTableId,
                targetId,
                cancellationToken);
            if (target is null || target.DeletedAt is not null)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "link_target_not_found",
                    $"{field.Label} must reference an existing record."));
            }
        }

        return errors;
    }
}
