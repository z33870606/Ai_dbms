using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;

namespace TableMint.Application.Imports;

/// <param name="FieldIds">檔案每一欄對應的欄位；null 表示這欄不匯入。</param>
/// <param name="Rows">檔案的資料列（文字）。空白列略過。</param>
/// <param name="OperationId">同一次匯入的重試鍵：已完成就不再寫一次。</param>
public sealed record ImportRowsRequest(
    IReadOnlyList<Guid?>? FieldIds,
    IReadOnlyList<IReadOnlyList<string?>>? Rows,
    bool DryRun = false,
    Guid? OperationId = null);

/// <param name="Created">新增的筆數；重試已完成的操作時為 null。</param>
public sealed record ImportRowsResult(bool DryRun, int Rows, int? Created);

/// <summary>
/// 把 Excel／CSV 的資料加到既有資料表：逐欄依欄位類型轉換（數字去千分位、日期接受常見寫法、
/// 單選比對選項名稱、連結比對對方資料的名稱），再走與批次貼上相同的驗證、規則、公式與單一交易。
/// 錯誤以 batch_validation_failed 回傳，Index 是請求中的列號（從 0 起），沒有任何一筆會寫入。
/// </summary>
public sealed class RecordImport(
    ITableRepository tables,
    RecordManagement records,
    TransferExecution transfers,
    ITenantContext tenant)
{
    private const int MaxLinkTargets = 20000;

    public async Task<ImportRowsResult> ImportAsync(Guid tableId, ImportRowsRequest request, CancellationToken token)
    {
        var table = await tables.GetAsync(tenant.TenantId, tableId, token);
        if (table is null || table.DeletedAt is not null)
            throw new NotFoundException("table_not_found", "Table was not found.");
        var columns = request.FieldIds ?? [];
        var rows = request.Rows ?? [];
        if (rows.Count == 0 || rows.Count > RecordManagement.MaxImportRows)
            throw new RequestValidationException("invalid_import_rows", $"Import between 1 and {RecordManagement.MaxImportRows} rows.");

        var mapped = new List<(int Column, FieldDefinition Field)>();
        for (var column = 0; column < columns.Count; column++)
        {
            if (columns[column] is not Guid fieldId) continue;
            var field = table.Fields.FirstOrDefault(f => f.Id == fieldId && f.IsActive);
            if (field is null || field.Type is FieldType.Lookup or FieldType.Formula)
                throw new RequestValidationException("invalid_import_mapping", "Columns must map to active, writable fields of this table.");
            if (mapped.Any(item => item.Field.Id == fieldId))
                throw new RequestValidationException("invalid_import_mapping", "Each field can receive only one column.");
            mapped.Add((column, field));
        }

        if (mapped.Count == 0)
            throw new RequestValidationException("invalid_import_mapping", "Map at least one column to a field.");

        var linkNames = new Dictionary<Guid, Dictionary<string, List<Guid>>>();
        foreach (var (_, field) in mapped.Where(item => item.Field.Type is FieldType.Link))
            linkNames[field.Id] = await LinkNamesAsync(field, token);

        var data = new List<JsonElement>();
        var sourceIndex = new List<int>();
        var conversionErrors = new List<BatchRowError>();
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index] ?? [];
            if (mapped.All(item => string.IsNullOrWhiteSpace(Cell(row, item.Column)))) continue;
            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            var errors = new List<ValidationError>();
            foreach (var (column, field) in mapped)
            {
                var text = Cell(row, column)?.Trim();
                if (string.IsNullOrEmpty(text)) continue;
                var (value, code) = ConvertCell(field, text, linkNames);
                if (value is JsonElement converted) values[field.FieldKey] = converted;
                else errors.Add(new ValidationError(field.Id, field.FieldKey, field.Label, code!, text));
            }

            if (errors.Count > 0) conversionErrors.Add(new BatchRowError(index, null, errors));
            else
            {
                data.Add(JsonSerializer.SerializeToElement(values));
                sourceIndex.Add(index);
            }
        }

        if (data.Count == 0 && conversionErrors.Count == 0)
            throw new RequestValidationException("invalid_import_rows", "Every row is empty.");

        // 先整批驗證（不寫入），把列號換回檔案裡的列號，與轉換錯誤一起回報。
        var validationErrors = new List<BatchRowError>();
        if (data.Count > 0)
        {
            try { await records.ImportRowsAsync(tableId, data, dryRun: true, token); }
            catch (BatchValidationException error) when (error.Code == "batch_validation_failed")
            {
                validationErrors.AddRange(error.Rows.Select(row => row with { Index = sourceIndex[row.Index] }));
            }
        }

        var allErrors = conversionErrors.Concat(validationErrors).OrderBy(row => row.Index).ToArray();
        if (allErrors.Length > 0) throw new BatchValidationException("batch_validation_failed", allErrors);
        if (request.DryRun) return new ImportRowsResult(true, data.Count, data.Count);

        int? created = null;
        await transfers.ExecuteAsync(request.OperationId, "rows", request with { DryRun = false, OperationId = null }, async cancellation =>
        {
            var result = await records.ImportRowsAsync(tableId, data, dryRun: false, cancellation);
            created = result.Items.Count;
            return TableManagement.ToView(table);
        }, token);
        return new ImportRowsResult(false, data.Count, created);
    }

    private static string? Cell(IReadOnlyList<string?> row, int column) => column < row.Count ? row[column] : null;

    private static (JsonElement? Value, string? Code) ConvertCell(
        FieldDefinition field,
        string text,
        IReadOnlyDictionary<Guid, Dictionary<string, List<Guid>>> linkNames)
    {
        switch (field.Type)
        {
            case FieldType.Text:
                return (JsonSerializer.SerializeToElement(text), null);
            case FieldType.Number:
                return FieldConversion.Convert(text, FieldType.Number) is { } number ? (number, null) : (null, "invalid_type");
            case FieldType.Date:
                return FieldConversion.Convert(text, FieldType.Date) is { } date ? (date, null) : (null, "invalid_date");
            case FieldType.SingleSelect:
                var option = field.SelectOptions.FirstOrDefault(o => o.IsActive && string.Equals(o.Label.Trim(), text, StringComparison.Ordinal))
                    ?? field.SelectOptions.FirstOrDefault(o => o.IsActive && o.Value == text);
                return option is null ? (null, "invalid_option") : (JsonSerializer.SerializeToElement(option.Value), null);
            case FieldType.Link:
                if (!linkNames[field.Id].TryGetValue(text, out var ids)) return (null, "link_not_found");
                return ids.Count == 1 ? (JsonSerializer.SerializeToElement(ids[0].ToString("D")), null) : (null, "link_ambiguous");
            default:
                return (null, "invalid_type");
        }
    }

    /// <summary>連結欄：對方資料表每筆的名稱（同 RecordLabels）對到 Id；同名多筆時無法判斷。</summary>
    private async Task<Dictionary<string, List<Guid>>> LinkNamesAsync(FieldDefinition field, CancellationToken token)
    {
        var target = await tables.GetAsync(tenant.TenantId, field.LinkedTableId!.Value, token)
            ?? throw new RequestValidationException("invalid_import_mapping", $"{field.Label} links to a table that no longer exists.");
        var labelField = RecordLabels.LabelField(target);
        var names = new Dictionary<string, List<Guid>>(StringComparer.Ordinal);
        foreach (var record in await ImportRelations.ReadAllAsync(records, target.Id, MaxLinkTargets, token))
        {
            var label = RecordLabels.Label(target, labelField, record.Data);
            if (label is null) continue;
            if (!names.TryGetValue(label, out var ids)) names[label] = ids = [];
            ids.Add(record.Id);
        }

        return names;
    }
}
