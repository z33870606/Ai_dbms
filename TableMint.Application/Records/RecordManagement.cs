using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Globalization;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

public sealed class RecordManagement(
    IRecordRepository records,
    ITableRepository tables,
    ITenantContext tenantContext,
    IClock clock,
    DynamicValidator validator)
{
    /// <summary>單筆 Record 寫入 jsonb 前的 UTF-8 大小上限。</summary>
    public const int RecordDataMaxBytes = 256 * 1024;

    public async Task EnsureAcceptableAsync(
        Guid tableId,
        JsonElement data,
        CancellationToken cancellationToken = default)
    {
        await LoadValidTableAsync(tableId, data, cancellationToken);
    }

    public async Task<RecordView> CreateAsync(
        Guid tableId,
        CreateRecordRequest request,
        CancellationToken cancellationToken = default)
    {
        var table = await LoadValidTableAsync(tableId, request.Data, cancellationToken);

        var record = Record.Create(
            Guid.NewGuid(),
            tenantContext.TenantId,
            table.Id,
            request.Data,
            table.SchemaVersion,
            clock.UtcNow);

        await records.AddAsync(record, cancellationToken);

        return await ToViewAsync(table, record, cancellationToken);
    }

    public async Task<RecordView?> GetAsync(
        Guid tableId,
        Guid recordId,
        CancellationToken cancellationToken = default)
    {
        var record = await records.GetAsync(
            tenantContext.TenantId,
            tableId,
            recordId,
            cancellationToken);

        if (record is null || record.DeletedAt is not null)
        {
            return null;
        }

        var table = await tables.GetAsync(
            tenantContext.TenantId,
            tableId,
            cancellationToken);
        return table is null
            ? ToView(record, new Dictionary<string, string?>())
            : await ToViewAsync(table, record, cancellationToken);
    }

    public async Task<RecordPageView> ListAsync(
        Guid tableId,
        RecordListRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Page < 1 || request.PageSize is < 1 or > 100)
        {
            throw new RequestValidationException(
                "invalid_pagination",
                "Page must be at least 1 and page size must be between 1 and 100.");
        }

        var table = await tables.GetAsync(
            tenantContext.TenantId,
            tableId,
            cancellationToken);
        if (table is null)
        {
            throw new NotFoundException("table_not_found", "Table was not found.");
        }

        if ((request.FilterField is null) != (request.FilterValue is null))
        {
            throw new RequestValidationException(
                "incomplete_filter",
                "Filter field and filter value must be provided together.");
        }

        string? filterFieldKey = null;
        JsonElement? filterValue = null;
        if (request.FilterField is not null)
        {
            var field = table.Fields.SingleOrDefault(candidate =>
                candidate.FieldKey == request.FilterField);
            if (field is null || !field.IsActive || field.Type is FieldType.Lookup)
            {
                throw new RequestValidationException(
                    "invalid_filter_field",
                    "Filter field does not exist, is inactive, or is a lookup field.");
            }

            filterFieldKey = field.FieldKey;
            filterValue = ParseFilterValue(field, request.FilterValue!);
        }

        var ids = request.Ids is null ? null : ParseIds(request.Ids);
        var (searchFieldKey, searchText) = ParseSearch(table, request);

        var page = await records.QueryAsync(
            tenantContext.TenantId,
            tableId,
            new RecordQuery(
                request.Page,
                request.PageSize,
                request.SortBy,
                request.SortDirection,
                filterFieldKey,
                filterValue,
                ids,
                searchFieldKey,
                searchText),
            cancellationToken);

        var lookups = await LookupReader.ReadAsync(
            tables,
            records,
            tenantContext.TenantId,
            table,
            page.Items,
            cancellationToken);
        return new RecordPageView(
            page.Items.Select(item => ToView(item, LookupsOf(lookups, item.Id))).ToArray(),
            request.Page,
            request.PageSize,
            page.TotalCount);
    }

    private static JsonElement ParseFilterValue(
        FieldDefinition field,
        string value)
    {
        if (field.Type is FieldType.Number && field.NumberMode is NumberMode.Integer)
        {
            if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
            {
                return JsonSerializer.SerializeToElement(integer);
            }

            throw InvalidFilterValue(field);
        }

        if (field.Type is FieldType.Number)
        {
            if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
            {
                return JsonSerializer.SerializeToElement(number);
            }

            throw InvalidFilterValue(field);
        }

        if (field.Type is FieldType.Link)
        {
            // 接受任何大小寫的 Guid，再轉成儲存時使用的標準小寫格式比對。
            if (Guid.TryParse(value, out var recordId))
            {
                return JsonSerializer.SerializeToElement(recordId.ToString("D"));
            }

            throw InvalidFilterValue(field);
        }

        if (field.Type is FieldType.Date &&
            !DateOnly.TryParseExact(
                value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _))
        {
            throw InvalidFilterValue(field);
        }

        return JsonSerializer.SerializeToElement(value);
    }

    private static RequestValidationException InvalidFilterValue(FieldDefinition field) =>
        new(
            "invalid_filter_value",
            $"Filter value is not valid for {field.Label}.");

    public const int MaxIdsPerQuery = 100;

    public const int MaxSearchLength = 200;

    private static IReadOnlyList<Guid> ParseIds(string value)
    {
        var parts = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ids = new List<Guid>(parts.Length);
        foreach (var part in parts)
        {
            if (!Guid.TryParse(part, out var id))
            {
                throw new RequestValidationException(
                    "invalid_ids",
                    "Ids must be a comma-separated list of record ids.");
            }

            ids.Add(id);
        }

        if (ids.Count is 0 or > MaxIdsPerQuery)
        {
            throw new RequestValidationException(
                "invalid_ids",
                $"Ids must contain between 1 and {MaxIdsPerQuery} record ids.");
        }

        return ids.Distinct().ToArray();
    }

    private static (string? FieldKey, string? Text) ParseSearch(
        Table table,
        RecordListRequest request)
    {
        if (request.SearchField is null && request.Search is null)
        {
            return (null, null);
        }

        if (request.SearchField is null || string.IsNullOrWhiteSpace(request.Search))
        {
            throw new RequestValidationException(
                "incomplete_search",
                "Search field and search text must be provided together.");
        }

        var text = request.Search.Trim();
        if (text.Length > MaxSearchLength)
        {
            throw new RequestValidationException(
                "invalid_search",
                $"Search text must contain at most {MaxSearchLength} characters.");
        }

        var field = table.Fields.SingleOrDefault(candidate =>
            candidate.FieldKey == request.SearchField);
        if (field is null || !field.IsActive || field.Type is not FieldType.Text)
        {
            throw new RequestValidationException(
                "invalid_search_field",
                "Search field must be an active text field.");
        }

        return (field.FieldKey, text);
    }

    /// <summary>
    /// 若任何 Link 欄位（含已停用欄位，避免日後重新啟用時懸空）指向這筆 Record，拒絕刪除。
    /// </summary>
    private async Task EnsureNotReferencedAsync(
        Guid tableId,
        Guid recordId,
        CancellationToken cancellationToken)
    {
        var referenceValue = JsonSerializer.SerializeToElement(recordId.ToString("D"));
        var tenantTables = await tables.ListAsync(tenantContext.TenantId, cancellationToken);
        foreach (var referencingTable in tenantTables)
        {
            foreach (var field in referencingTable.Fields.Where(field =>
                         field.Type is FieldType.Link && field.LinkedTableId == tableId))
            {
                var references = await records.QueryAsync(
                    tenantContext.TenantId,
                    referencingTable.Id,
                    new RecordQuery(
                        Page: 1,
                        PageSize: 1,
                        FilterFieldKey: field.FieldKey,
                        FilterValue: referenceValue),
                    cancellationToken);
                if (references.TotalCount > 0)
                {
                    throw new ConflictException(
                        "record_referenced",
                        $"The record is referenced by {references.TotalCount} record(s) in {referencingTable.Name}.");
                }
            }
        }
    }

    public async Task DeleteAsync(
        Guid tableId,
        Guid recordId,
        int expectedVersion,
        CancellationToken cancellationToken = default)
    {
        var record = await records.GetAsync(
            tenantContext.TenantId,
            tableId,
            recordId,
            cancellationToken);

        if (record is null || record.DeletedAt is not null)
        {
            throw new NotFoundException(
                "record_not_found",
                "Record was not found.");
        }

        if (record.Version != expectedVersion)
        {
            throw new ConflictException(
                "record_version_conflict",
                "The record was modified by another request.");
        }

        await EnsureNotReferencedAsync(tableId, recordId, cancellationToken);

        record.Delete(clock.UtcNow);
        await records.UpdateAsync(record, cancellationToken);
    }

    public async Task<RecordView> UpdateAsync(
        Guid tableId,
        Guid recordId,
        UpdateRecordRequest request,
        CancellationToken cancellationToken = default)
    {
        var record = await records.GetAsync(
            tenantContext.TenantId,
            tableId,
            recordId,
            cancellationToken);

        if (record is null)
        {
            throw new NotFoundException(
                "record_not_found",
                "Record was not found.");
        }

        if (record.Version != request.ExpectedVersion)
        {
            throw new ConflictException(
                "record_version_conflict",
                "The record was modified by another request.");
        }

        var table = await tables.GetAsync(
            tenantContext.TenantId,
            tableId,
            cancellationToken);

        if (table is null)
        {
            throw new NotFoundException(
                "table_not_found",
                "Table was not found.");
        }

        if (request.Data.ValueKind is not JsonValueKind.Object)
        {
            var shapeResult = validator.Validate(
                new TableSchema(table.SchemaVersion, table.Fields),
                request.Data,
                record.Data);
            throw new RecordValidationException(shapeResult.Errors);
        }

        var mergedData = Merge(record.Data, request.Data);
        EnsureWithinSizeLimit(mergedData);
        var result = validator.Validate(
            new TableSchema(table.SchemaVersion, table.Fields),
            mergedData,
            record.Data);
        var linkErrors = await LinkTargetValidator.FindMissingTargetsAsync(
            records,
            tenantContext.TenantId,
            table.Fields,
            mergedData,
            record.Data,
            cancellationToken);

        if (!result.IsValid || linkErrors.Count > 0)
        {
            throw new RecordValidationException([.. result.Errors, .. linkErrors]);
        }

        record.Update(mergedData, table.SchemaVersion, clock.UtcNow);
        await records.UpdateAsync(record, cancellationToken);

        return await ToViewAsync(table, record, cancellationToken);
    }

    private async Task<Table> LoadValidTableAsync(
        Guid tableId,
        JsonElement data,
        CancellationToken cancellationToken)
    {
        EnsureWithinSizeLimit(data);

        var table = await tables.GetAsync(
            tenantContext.TenantId,
            tableId,
            cancellationToken);

        if (table is null)
        {
            throw new NotFoundException(
                "table_not_found",
                "Table was not found.");
        }

        var result = validator.Validate(
            new TableSchema(table.SchemaVersion, table.Fields),
            data);
        var linkErrors = await LinkTargetValidator.FindMissingTargetsAsync(
            records,
            tenantContext.TenantId,
            table.Fields,
            data,
            existingData: null,
            cancellationToken);

        if (!result.IsValid || linkErrors.Count > 0)
        {
            throw new RecordValidationException([.. result.Errors, .. linkErrors]);
        }

        return table;
    }

    private static void EnsureWithinSizeLimit(JsonElement data)
    {
        // 以不跳脫非 ASCII 的方式量測，讓中文以實際 UTF-8 位元組計算，而非 \uXXXX 的 6 位元組。
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(
                   buffer,
                   new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            data.WriteTo(writer);
        }

        if (buffer.WrittenCount > RecordDataMaxBytes)
        {
            throw new RequestValidationException(
                "record_too_large",
                $"Record data must not exceed {RecordDataMaxBytes} bytes.");
        }
    }

    private static JsonElement Merge(JsonElement current, JsonElement patch)
    {
        var values = current
            .EnumerateObject()
            .ToDictionary(
                property => property.Name,
                property => property.Value.Clone(),
                StringComparer.Ordinal);

        foreach (var property in patch.EnumerateObject())
        {
            values[property.Name] = property.Value.Clone();
        }

        return JsonSerializer.SerializeToElement(values);
    }

    private async Task<RecordView> ToViewAsync(
        Table table,
        Record record,
        CancellationToken cancellationToken)
    {
        var lookups = await LookupReader.ReadAsync(
            tables,
            records,
            tenantContext.TenantId,
            table,
            [record],
            cancellationToken);
        return ToView(record, LookupsOf(lookups, record.Id));
    }

    private static IReadOnlyDictionary<string, string?> LookupsOf(
        IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, string?>> lookups,
        Guid recordId) =>
        lookups.TryGetValue(recordId, out var values)
            ? values
            : new Dictionary<string, string?>();

    private static RecordView ToView(
        Record record,
        IReadOnlyDictionary<string, string?> lookups) =>
        new(
            record.Id,
            record.TenantId,
            record.TableId,
            record.Data.Clone(),
            record.SchemaVersion,
            record.Version,
            record.CreatedAt,
            record.UpdatedAt,
            lookups);
}
