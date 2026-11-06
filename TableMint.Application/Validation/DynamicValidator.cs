using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using TableMint.Domain.Tables;

namespace TableMint.Application.Validation;

public sealed class DynamicValidator
{
    /// <summary>未設定 maxLength 的文字欄位採用的上限，也是欄位 maxLength 可設定的最大值。</summary>
    public const int TextMaxLengthLimit = 10_000;

    public ValidationResult Validate(
        TableSchema schema,
        JsonElement recordData,
        JsonElement? existingData = null)
    {
        var errors = new List<ValidationError>();

        if (recordData.ValueKind is not JsonValueKind.Object)
        {
            errors.Add(new ValidationError(
                null,
                "$",
                "Record data",
                "invalid_record_data",
                "Record data must be a JSON object."));

            return new ValidationResult(errors);
        }

        foreach (var property in recordData.EnumerateObject())
        {
            // Lookup 不佔 records.data。送進 data 的查找鍵與未定義欄位一樣拒絕。
            if (schema.Fields.All(field =>
                    field.Type is FieldType.Lookup || field.FieldKey != property.Name))
            {
                errors.Add(new ValidationError(
                    null,
                    property.Name,
                    property.Name,
                    "unknown_field",
                    $"{property.Name} is not defined in the table schema."));
            }
        }

        // 被表單條件隱藏的欄位不檢查必填；其他驗證照常（值保留，不清空）。
        var hidden = FormRules.HiddenFieldIds(schema.Fields, schema.FormLayout, recordData);

        foreach (var field in schema.Fields)
        {
            if (field.Type is FieldType.Lookup)
            {
                continue;
            }

            var isMissing = !recordData.TryGetProperty(field.FieldKey, out var value);
            if (!field.IsActive)
            {
                var preservesExistingValue =
                    !isMissing &&
                    existingData is not null &&
                    existingData.Value.ValueKind is JsonValueKind.Object &&
                    existingData.Value.TryGetProperty(field.FieldKey, out var existingValue) &&
                    JsonElement.DeepEquals(value, existingValue);

                if (!isMissing && !preservesExistingValue)
                {
                    errors.Add(new ValidationError(
                        field.Id,
                        field.FieldKey,
                        field.Label,
                        "inactive_field",
                        $"{field.Label} is inactive and cannot accept a value."));
                }

                continue;
            }

            if (field.Type is FieldType.Formula)
            {
                if (isMissing || PreservesExistingValue(field.FieldKey, value, existingData))
                {
                    continue;
                }

                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "formula_readonly",
                    $"{field.Label} is calculated and cannot be set."));
                continue;
            }

            var isBlank = !isMissing &&
                (value.ValueKind is JsonValueKind.Null ||
                 value.ValueKind is JsonValueKind.String &&
                 string.IsNullOrWhiteSpace(value.GetString()));

            if (field.Required && (isMissing || isBlank) && !hidden.Contains(field.Id))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "required",
                    $"{field.Label} is required."));

                continue;
            }

            if (!isMissing &&
                value.ValueKind is not JsonValueKind.Null &&
                field.Type is FieldType.Text &&
                value.ValueKind is not JsonValueKind.String)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_type",
                    $"{field.Label} must be text."));

                continue;
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.String &&
                field.MinLength is not null &&
                value.GetString()!.Length < field.MinLength)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "text_too_short",
                    $"{field.Label} must contain at least {field.MinLength} characters."));
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.String &&
                field.MaxLength is not null &&
                value.GetString()!.Length > field.MaxLength)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "text_too_long",
                    $"{field.Label} must contain at most {field.MaxLength} characters."));
            }

            // 沿用未修改的舊值，避免上限生效前存入的長文字讓整筆 Record 無法再編輯。
            if (!isMissing &&
                value.ValueKind is JsonValueKind.String &&
                field.MaxLength is null &&
                value.GetString()!.Length > TextMaxLengthLimit &&
                !PreservesExistingValue(field.FieldKey, value, existingData))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "text_too_long",
                    $"{field.Label} must contain at most {TextMaxLengthLimit} characters."));
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.String &&
                field.TextFormat is TextFormat.Email &&
                !new EmailAddressAttribute().IsValid(value.GetString()))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_email",
                    $"{field.Label} must be a valid email address."));
            }

            if (!isMissing &&
                value.ValueKind is not JsonValueKind.Null &&
                field.Type is FieldType.Number &&
                value.ValueKind is not JsonValueKind.Number)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_type",
                    $"{field.Label} must be a number."));

                continue;
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.Number &&
                field.Type is FieldType.Number &&
                field.NumberMode is NumberMode.Integer &&
                !value.TryGetInt64(out _))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_integer",
                    $"{field.Label} must be an integer."));
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.Number &&
                field.Type is FieldType.Number &&
                field.NumberMode is NumberMode.Decimal &&
                !value.TryGetDecimal(out _))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_decimal",
                    $"{field.Label} must be a decimal number."));
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.Number &&
                value.TryGetDecimal(out var numberValue) &&
                field.NumberMin is not null &&
                numberValue < field.NumberMin)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "number_below_minimum",
                    $"{field.Label} must be at least {field.NumberMin}."));
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.Number &&
                value.TryGetDecimal(out numberValue) &&
                field.NumberMax is not null &&
                numberValue > field.NumberMax)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "number_above_maximum",
                    $"{field.Label} must be at most {field.NumberMax}."));
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.String &&
                field.Type is FieldType.Date &&
                !DateOnly.TryParseExact(
                    value.GetString(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out _))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_date",
                    $"{field.Label} must be a valid date in YYYY-MM-DD format."));
            }

            if (!isMissing &&
                value.ValueKind is not JsonValueKind.Null &&
                field.Type is FieldType.Date &&
                value.ValueKind is not JsonValueKind.String)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_type",
                    $"{field.Label} must be a date string."));
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.String &&
                field.Type is FieldType.SingleSelect &&
                field.SelectOptions.All(option => option.Value != value.GetString()))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_option",
                    $"{field.Label} must contain a defined option value."));
            }

            if (!isMissing &&
                value.ValueKind is JsonValueKind.String &&
                field.Type is FieldType.SingleSelect &&
                field.SelectOptions.Any(option =>
                    option.Value == value.GetString() && !option.IsActive) &&
                !PreservesExistingValue(field.FieldKey, value, existingData))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "inactive_option",
                    $"{field.Label} cannot use an inactive option."));
            }

            if (!isMissing &&
                value.ValueKind is not JsonValueKind.Null &&
                field.Type is FieldType.SingleSelect &&
                value.ValueKind is not JsonValueKind.String)
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_type",
                    $"{field.Label} must be a select option value."));
            }

            // 目標是否存在需查詢資料庫，由 RecordManagement 另外檢查；這裡只驗證形狀。
            if (!isMissing &&
                value.ValueKind is not JsonValueKind.Null &&
                field.Type is FieldType.Link &&
                (value.ValueKind is not JsonValueKind.String ||
                 !TryParseRecordId(value.GetString(), out _)))
            {
                errors.Add(new ValidationError(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    "invalid_link",
                    $"{field.Label} must be a record id."));
            }
        }

        return new ValidationResult(errors);
    }

    /// <summary>
    /// 只接受小寫、含連字號的標準 Guid 格式。等值篩選以 JSON 字串比對，
    /// 允許大小寫或括號等變體會讓同一個 Id 篩選不到。
    /// </summary>
    public static bool TryParseRecordId(string? value, out Guid recordId) =>
        Guid.TryParseExact(value, "D", out recordId) &&
        string.Equals(recordId.ToString("D"), value, StringComparison.Ordinal);

    private static bool PreservesExistingValue(
        string fieldKey,
        JsonElement value,
        JsonElement? existingData) =>
        existingData is not null &&
        existingData.Value.ValueKind is JsonValueKind.Object &&
        existingData.Value.TryGetProperty(fieldKey, out var existingValue) &&
        JsonElement.DeepEquals(value, existingValue);
}
