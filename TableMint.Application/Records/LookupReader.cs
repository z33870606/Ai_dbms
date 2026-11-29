using System.Globalization;
using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

/// <summary>
/// 讀取當下從 Link 指向的 Record 取出查找欄的顯示值。結果不寫回 records.data。
/// </summary>
public static class LookupReader
{
    public static async Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, string?>>> ReadAsync(
        ITableRepository tables,
        IRecordRepository records,
        Guid tenantId,
        Table table,
        IReadOnlyList<Record> items,
        CancellationToken cancellationToken)
    {
        var lookups = table.Fields
            .Where(field => field.IsActive && field.Type is FieldType.Lookup)
            .ToArray();
        if (lookups.Length == 0 || items.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyDictionary<string, string?>>();
        }

        var sources = lookups.ToDictionary(
            field => field.Id,
            field => table.Fields.SingleOrDefault(candidate =>
                candidate.Id == field.LookupSourceFieldId &&
                candidate.IsActive &&
                candidate.Type is FieldType.Link));

        var idsByTable = new Dictionary<Guid, HashSet<Guid>>();
        foreach (var item in items)
        {
            foreach (var lookup in lookups)
            {
                if (sources[lookup.Id] is not { LinkedTableId: Guid linkedTableId } source ||
                    !TryReadLink(item.Data, source.FieldKey, out var targetId))
                {
                    continue;
                }

                if (!idsByTable.TryGetValue(linkedTableId, out var ids))
                {
                    ids = [];
                    idsByTable[linkedTableId] = ids;
                }

                ids.Add(targetId);
            }
        }

        var targetTables = new Dictionary<Guid, Table?>();
        var targetRecords = new Dictionary<(Guid TableId, Guid RecordId), Record>();
        foreach (var (linkedTableId, ids) in idsByTable)
        {
            targetTables[linkedTableId] = await tables.GetAsync(
                tenantId,
                linkedTableId,
                cancellationToken);
            foreach (var chunk in ids.Chunk(RecordManagement.MaxIdsPerQuery))
            {
                var page = await records.QueryAsync(
                    tenantId,
                    linkedTableId,
                    new RecordQuery(Page: 1, PageSize: chunk.Length, Ids: chunk),
                    cancellationToken);
                foreach (var target in page.Items)
                {
                    targetRecords[(linkedTableId, target.Id)] = target;
                }
            }
        }

        var result = new Dictionary<Guid, IReadOnlyDictionary<string, string?>>();
        foreach (var item in items)
        {
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var lookup in lookups)
            {
                values[lookup.FieldKey] = Display(
                    item,
                    lookup,
                    sources[lookup.Id],
                    targetTables,
                    targetRecords);
            }

            result[item.Id] = values;
        }

        return result;
    }

    private static string? Display(
        Record item,
        FieldDefinition lookup,
        FieldDefinition? source,
        IReadOnlyDictionary<Guid, Table?> targetTables,
        IReadOnlyDictionary<(Guid TableId, Guid RecordId), Record> targetRecords)
    {
        if (source?.LinkedTableId is not Guid linkedTableId ||
            !TryReadLink(item.Data, source.FieldKey, out var targetId) ||
            !targetTables.TryGetValue(linkedTableId, out var targetTable) ||
            targetTable is null ||
            !targetRecords.TryGetValue((linkedTableId, targetId), out var targetRecord))
        {
            return null;
        }

        var targetField = targetTable.Fields.SingleOrDefault(field =>
            field.Id == lookup.LookupTargetFieldId);
        if (targetField is null ||
            !targetField.IsActive ||
            targetField.Type is not (FieldType.Text or FieldType.Number or FieldType.Date or FieldType.SingleSelect or FieldType.Formula) ||
            !targetRecord.Data.TryGetProperty(targetField.FieldKey, out var value) ||
            value.ValueKind is JsonValueKind.Null)
        {
            return null;
        }

        return targetField.Type switch
        {
            FieldType.Text => Text(value),
            FieldType.Number or FieldType.Formula => Number(value),
            FieldType.Date => Date(value),
            FieldType.SingleSelect => OptionLabel(targetField, value),
            _ => null,
        };
    }

    private static bool TryReadLink(JsonElement data, string fieldKey, out Guid recordId)
    {
        recordId = default;
        return data.ValueKind is JsonValueKind.Object &&
            data.TryGetProperty(fieldKey, out var value) &&
            value.ValueKind is JsonValueKind.String &&
            Guid.TryParse(value.GetString(), out recordId);
    }

    private static string? Text(JsonElement value)
    {
        if (value.ValueKind is not JsonValueKind.String)
        {
            return null;
        }

        var text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? Number(JsonElement value)
    {
        if (value.ValueKind is not JsonValueKind.Number || !value.TryGetDecimal(out var number))
        {
            return null;
        }

        return number.ToString("0.#############################", CultureInfo.InvariantCulture);
    }

    private static string? Date(JsonElement value)
    {
        if (value.ValueKind is not JsonValueKind.String)
        {
            return null;
        }

        var text = value.GetString();
        return DateOnly.TryParseExact(
            text,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _)
            ? text
            : null;
    }

    private static string? OptionLabel(FieldDefinition field, JsonElement value)
    {
        if (value.ValueKind is not JsonValueKind.String)
        {
            return null;
        }

        var option = field.SelectOptions.FirstOrDefault(candidate =>
            candidate.Value == value.GetString());
        return string.IsNullOrWhiteSpace(option?.Label) ? null : option.Label;
    }
}
