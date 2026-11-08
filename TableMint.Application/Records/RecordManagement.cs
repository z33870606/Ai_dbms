using System.Buffers;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Globalization;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Formulas;
using TableMint.Application.History;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

public sealed class RecordManagement(
    IRecordRepository records,
    ITableRepository tables,
    ITenantContext tenantContext,
    IClock clock,
    DynamicValidator validator,
    IUnitOfWork? unitOfWork = null,
    IAutomationEngine? automations = null)
{
    /// <summary>單筆 Record 寫入 jsonb 前的 UTF-8 大小上限。</summary>
    public const int RecordDataMaxBytes = 256 * 1024;

    /// <summary>一次批次最多處理的列數。貼上、匯入都受此限制。</summary>
    public const int MaxBatchSize = 200;

    private readonly IUnitOfWork transaction = unitOfWork ?? ImmediateUnitOfWork.Instance;

    private Task<T> WriteInWorkspaceAsync<T>(Func<CancellationToken, Task<T>> write, CancellationToken cancellationToken) =>
        transaction.ExecuteAsync(async token =>
        {
            await records.LockWorkspaceWritesAsync(tenantContext.TenantId, token);
            return await write(token);
        }, cancellationToken);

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
        var (table, record) = await WriteInWorkspaceAsync(
            async token =>
            {
                var (current, data) = await LoadValidTableAsync(tableId, request.Data, token);
                return (current, await WriteNewAsync(current, data, token));
            },
            cancellationToken);
        return await ToViewAsync(table, record, cancellationToken);
    }

    /// <summary>
    /// 一次建立或更新多筆 Record。先逐列驗證全部資料，任何一列不合法就整批拒絕；
    /// 驗證通過後在單一交易裡寫入，寫入中途發生版本衝突時整批回復。
    /// </summary>
    public async Task<BatchRecordsResult> BatchAsync(
        Guid tableId,
        BatchRecordsRequest request,
        CancellationToken cancellationToken = default)
    {
        using var source = ChangeAmbient.UseIfUnset(ChangeSources.Batch);
        var operations = request.Operations ?? [];
        if (operations.Count is 0 or > MaxBatchSize)
        {
            throw new RequestValidationException(
                "invalid_batch_size",
                $"A batch must contain between 1 and {MaxBatchSize} rows.");
        }

        var table = await tables.GetAsync(tenantContext.TenantId, tableId, cancellationToken)
            ?? throw new NotFoundException("table_not_found", "Table was not found.");

        var rowErrors = new List<BatchRowError>();
        var versionConflicts = new List<BatchRowError>();
        var seen = new HashSet<Guid>();
        for (var index = 0; index < operations.Count; index++)
        {
            var operation = operations[index];
            var errors = new List<ValidationError>();
            if (operation.Data.ValueKind is not JsonValueKind.Object)
            {
                errors.Add(RowError("invalid_record_data", "Row data must be a JSON object."));
                rowErrors.Add(new BatchRowError(index, operation.RecordId, errors));
                continue;
            }

            JsonElement? existing = null;
            var candidate = operation.RecordId is null ? FormDefaults.Apply(table, operation.Data, clock.UtcNow) : operation.Data;
            if (operation.RecordId is Guid recordId)
            {
                if (!seen.Add(recordId))
                {
                    errors.Add(RowError("duplicate_batch_record", "The same record appears more than once in the batch."));
                    rowErrors.Add(new BatchRowError(index, recordId, errors));
                    continue;
                }

                var stored = await records.GetAsync(tenantContext.TenantId, tableId, recordId, cancellationToken);
                if (stored is null)
                {
                    errors.Add(RowError("record_not_found", "Record was not found."));
                    rowErrors.Add(new BatchRowError(index, recordId, errors));
                    continue;
                }

                if (operation.ExpectedVersion != stored.Version)
                {
                    versionConflicts.Add(new BatchRowError(
                        index,
                        recordId,
                        [RowError("record_version_conflict", "The record was modified by another request.")]));
                    continue;
                }

                existing = stored.Data;
                candidate = Merge(stored.Data, operation.Data);
            }

            errors.AddRange(await CollectErrorsAsync(table, operation.Data, candidate, existing, cancellationToken));
            if (errors.Count == 0)
            {
                try
                {
                    await FormulaApplier.ApplyAsync(
                        tables,
                        records,
                        tenantContext.TenantId,
                        table,
                        operation.RecordId ?? Guid.Empty,
                        candidate,
                        cancellationToken);
                }
                catch (RecordValidationException formulaError)
                {
                    errors.AddRange(formulaError.Errors);
                }
            }

            if (errors.Count > 0)
            {
                rowErrors.Add(new BatchRowError(index, operation.RecordId, errors));
            }
        }

        if (versionConflicts.Count > 0)
        {
            throw new BatchValidationException("batch_version_conflict", versionConflicts);
        }

        if (rowErrors.Count > 0)
        {
            throw new BatchValidationException("batch_validation_failed", rowErrors);
        }

        if (request.DryRun)
        {
            return new BatchRecordsResult(
                DryRun: true,
                Created: operations.Count(operation => operation.RecordId is null),
                Updated: operations.Count(operation => operation.RecordId is not null),
                Items: []);
        }

        var written = await WriteInWorkspaceAsync(
            async token =>
            {
                var current = await RequireTableAsync(tableId, token);
                if (current.Version != table.Version)
                    throw new ConflictException("table_version_conflict", "Table settings changed after batch validation.");

                var results = new List<Record>(operations.Count);
                for (var index = 0; index < operations.Count; index++)
                {
                    var operation = operations[index];
                    try
                    {
                        if (operation.RecordId is null)
                            await EnsureLinkTargetsAsync(current, operation.Data, null, token);

                        results.Add(operation.RecordId is Guid recordId
                            ? await WriteUpdateAsync(current, recordId, operation.ExpectedVersion!.Value, operation.Data, token)
                            : await WriteNewAsync(current, FormDefaults.Apply(current, operation.Data, clock.UtcNow), token));
                    }
                    catch (RecordValidationException error)
                    {
                        throw new BatchValidationException(
                            "batch_validation_failed",
                            [new BatchRowError(index, operation.RecordId, error.Errors)]);
                    }
                    catch (ConflictException error) when (error.Code == "record_version_conflict")
                    {
                        throw new BatchValidationException(
                            "batch_version_conflict",
                            [new BatchRowError(
                                index,
                                operation.RecordId,
                                [RowError(error.Code, error.Message)])]);
                    }
                }

                return results;
            },
            cancellationToken);

        var lookups = await LookupReader.ReadAsync(
            tables,
            records,
            tenantContext.TenantId,
            table,
            written,
            cancellationToken);
        return new BatchRecordsResult(
            DryRun: false,
            Created: operations.Count(operation => operation.RecordId is null),
            Updated: operations.Count(operation => operation.RecordId is not null),
            Items: written.Select(record => ToView(record, LookupsOf(lookups, record.Id))).ToArray());
    }

    private async Task<IReadOnlyList<ValidationError>> CollectErrorsAsync(
        Table table,
        JsonElement submitted,
        JsonElement candidate,
        JsonElement? existing,
        CancellationToken cancellationToken)
    {
        var errors = new List<ValidationError>(FormulaApplier.ClientValueErrors(table, submitted));
        if (!IsWithinSizeLimit(candidate))
        {
            errors.Add(RowError("record_too_large", $"Record data must not exceed {RecordDataMaxBytes} bytes."));
        }

        errors.AddRange(validator.Validate(
            new TableSchema(table.SchemaVersion, table.Fields, table.FormLayout),
            candidate,
            existing).Errors);
        errors.AddRange(await LinkTargetValidator.FindMissingTargetsAsync(
            records,
            tenantContext.TenantId,
            table.Fields,
            candidate,
            existing,
            cancellationToken));
        return errors;
    }

    private static ValidationError RowError(string code, string message) =>
        new(null, string.Empty, string.Empty, code, message);

    private async Task EnsureLinkTargetsAsync(Table table, JsonElement data, JsonElement? existing, CancellationToken token)
    {
        var errors = await LinkTargetValidator.FindMissingTargetsAsync(
            records, tenantContext.TenantId, table.Fields, data, existing, token);
        if (errors.Count > 0)
            throw new RecordValidationException(errors);
    }

    private async Task<Record> WriteNewAsync(
        Table table,
        JsonElement submitted,
        CancellationToken cancellationToken)
    {
        var recordId = Guid.NewGuid();
        IReadOnlyList<PendingCreate> creates = [];
        if (automations is not null)
            (submitted, creates) = await automations.ApplyAsync(table, recordId, "create", null, submitted, cancellationToken);
        var data = await FormulaApplier.ApplyAsync(
            tables,
            records,
            tenantContext.TenantId,
            table,
            recordId,
            submitted,
            cancellationToken);
        EnsureWithinSizeLimit(data);

        var record = Record.Create(
            recordId,
            tenantContext.TenantId,
            table.Id,
            data,
            table.SchemaVersion,
            clock.UtcNow);

        await records.AddAsync(record, cancellationToken);
        await FormulaApplier.RefreshParentsAsync(
            tables,
            records,
            tenantContext.TenantId,
            table,
            before: null,
            data,
            clock.UtcNow,
            cancellationToken);
        return await CommitCreatesAsync(table, record, creates, cancellationToken);
    }

    /// <summary>新增規則產生的另一張表資料；若它們的加總回寫到本筆，重新讀取本筆讓回傳的版本正確。</summary>
    private async Task<Record> CommitCreatesAsync(Table table, Record record, IReadOnlyList<PendingCreate> creates, CancellationToken cancellationToken)
    {
        if (creates.Count == 0 || automations is null) return record;
        await automations.CommitAsync(creates, cancellationToken);
        return await records.GetAsync(tenantContext.TenantId, table.Id, record.Id, cancellationToken) ?? record;
    }

    /// <summary>在交易內重新讀取並檢查版本，避免驗證到寫入之間被別人改過。</summary>
    private async Task<Record> WriteUpdateAsync(
        Table table,
        Guid recordId,
        int expectedVersion,
        JsonElement patch,
        CancellationToken cancellationToken)
    {
        var record = await records.GetAsync(tenantContext.TenantId, table.Id, recordId, cancellationToken)
            ?? throw new NotFoundException("record_not_found", "Record was not found.");
        if (record.Version != expectedVersion)
        {
            throw new ConflictException(
                "record_version_conflict",
                "The record was modified by another request.");
        }

        var before = record.Data.Clone();
        var candidate = Merge(record.Data, patch);
        await EnsureLinkTargetsAsync(table, candidate, before, cancellationToken);
        IReadOnlyList<PendingCreate> creates = [];
        if (automations is not null)
            (candidate, creates) = await automations.ApplyAsync(table, recordId, "update", before, candidate, cancellationToken);
        var computed = await FormulaApplier.ApplyAsync(
            tables,
            records,
            tenantContext.TenantId,
            table,
            record.Id,
            candidate,
            cancellationToken);
        EnsureWithinSizeLimit(computed);
        record.Update(computed, table.SchemaVersion, clock.UtcNow);
        await records.UpdateAsync(record, cancellationToken);
        await FormulaApplier.RefreshParentsAsync(
            tables,
            records,
            tenantContext.TenantId,
            table,
            before,
            computed,
            clock.UtcNow,
            cancellationToken);
        return await CommitCreatesAsync(table, record, creates, cancellationToken);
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

    public async Task<RecordPageView> QueryViewAsync(Guid tableId, ViewQueryRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Page < 1 || request.PageSize is < 1 or > 100 || (long)(request.Page - 1) * request.PageSize > int.MaxValue)
            throw new RequestValidationException("invalid_pagination", "Invalid page or page size.");
        var table = await tables.GetAsync(tenantContext.TenantId, tableId, cancellationToken)
            ?? throw new NotFoundException("table_not_found", "Table was not found.");
        var query = ViewQueryRules.Validate(table, request.Definition);
        var page = await records.QueryAsync(tenantContext.TenantId, tableId,
            new RecordQuery(request.Page, request.PageSize, Advanced: query), cancellationToken);
        var lookups = await LookupReader.ReadAsync(tables, records, tenantContext.TenantId, table, page.Items, cancellationToken);
        return new RecordPageView(page.Items.Select(item => ToView(item, LookupsOf(lookups, item.Id))).ToArray(),
            request.Page, request.PageSize, page.TotalCount);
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

        if (field.Type is FieldType.Number || field.Type is FieldType.Formula)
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
                        $"The record is referenced by {references.TotalCount} record(s) in {referencingTable.Name}.",
                        new Dictionary<string, object?>
                        {
                            ["referencingTableId"] = referencingTable.Id,
                            ["referencingTableName"] = referencingTable.Name,
                            ["referencingFieldLabel"] = field.Label,
                            ["referencingCount"] = references.TotalCount,
                            // 前端「查看」按鈕直接開這一筆。
                            ["referencingRecordId"] = references.Items.FirstOrDefault()?.Id,
                        });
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

        await WriteInWorkspaceAsync(
            async token =>
            {
                await EnsureNotReferencedAsync(tableId, recordId, token);
                var table = await tables.GetAsync(tenantContext.TenantId, tableId, token);
                var before = record.Data.Clone();
                record.Delete(clock.UtcNow);
                await records.UpdateAsync(record, token);
                if (table is not null)
                {
                    await FormulaApplier.RefreshParentsAsync(
                        tables,
                        records,
                        tenantContext.TenantId,
                        table,
                        before,
                        after: null,
                        clock.UtcNow,
                        token);
                }

                return true;
            },
            cancellationToken);
    }

    /// <summary>
    /// 從回收區還原一筆資料。和新增一樣檢查：目前的必填、選項、連結對象仍存在（連結舊值也重查）與簽核鎖；
    /// 已刪除的欄位值丟掉、公式重算，母表加總／計數跟著更新。還原不觸發自動化規則。
    /// 任何不合格都整筆拒絕並留在回收區。
    /// </summary>
    public async Task<RecordView> RestoreAsync(
        Guid tableId,
        Guid recordId,
        int expectedVersion,
        CancellationToken cancellationToken = default)
    {
        using var source = ChangeAmbient.Use(ChangeSources.Restore);
        var (table, restored) = await WriteInWorkspaceAsync(
            async token =>
            {
                var table = await RequireTableAsync(tableId, token);
                var record = await records.GetDeletedAsync(tenantContext.TenantId, tableId, recordId, token);
                if (record is null)
                {
                    if (await records.GetAsync(tenantContext.TenantId, tableId, recordId, token) is not null)
                        throw new ConflictException("record_not_deleted", "The record has already been restored.");
                    throw new NotFoundException("record_not_found", "Record was not found.");
                }

                if (record.Version != expectedVersion)
                {
                    throw new ConflictException(
                        "record_version_conflict",
                        "The record was modified by another request.");
                }

                var known = table.Fields
                    .Where(field => field.Type is not (FieldType.Formula or FieldType.Lookup))
                    .Select(field => field.FieldKey)
                    .ToHashSet(StringComparer.Ordinal);
                var data = JsonSerializer.SerializeToElement(record.Data.EnumerateObject()
                    .Where(property => known.Contains(property.Name))
                    .ToDictionary(property => property.Name, property => property.Value.Clone()));
                var schema = new TableSchema(table.SchemaVersion, table.Fields, table.FormLayout);
                var errors = new List<ValidationError>(validator.Validate(schema, data, data).Errors);
                errors.AddRange(await LinkTargetValidator.FindMissingTargetsAsync(
                    records,
                    tenantContext.TenantId,
                    table.Fields,
                    data,
                    existingData: null,
                    token));
                if (errors.Count > 0)
                    throw new RecordValidationException(errors);

                var computed = await FormulaApplier.ApplyAsync(
                    tables,
                    records,
                    tenantContext.TenantId,
                    table,
                    record.Id,
                    data,
                    token);
                EnsureWithinSizeLimit(computed);
                record.Restore(computed, table.SchemaVersion, clock.UtcNow);
                await records.UpdateAsync(record, token);
                await FormulaApplier.RefreshParentsAsync(
                    tables,
                    records,
                    tenantContext.TenantId,
                    table,
                    before: null,
                    computed,
                    clock.UtcNow,
                    token);
                return (table, record);
            },
            cancellationToken);
        return await ToViewAsync(table, restored, cancellationToken);
    }

    /// <summary>
    /// 表單即時預覽：用和寫入完全相同的 <see cref="FormulaApplier"/> 算出公式欄，但不寫入。
    /// </summary>
    public async Task<FormulaPreview> PreviewAsync(
        Guid tableId,
        RecordPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var table = await RequireTableAsync(tableId, cancellationToken);
        if (request.Data.ValueKind is not JsonValueKind.Object)
        {
            throw new RequestValidationException("invalid_record_data", "Record data must be a JSON object.");
        }

        var data = WithoutFormulaValues(table, request.Data);
        var recordId = request.RecordId ?? Guid.NewGuid();
        if (request.RecordId is Guid existingId)
        {
            var existing = await records.GetAsync(tenantContext.TenantId, tableId, existingId, cancellationToken)
                ?? throw new NotFoundException("record_not_found", "Record was not found.");
            data = Merge(WithoutFormulaValues(table, existing.Data), data);
        }

        try
        {
            var computed = await FormulaApplier.ApplyAsync(
                tables, records, tenantContext.TenantId, table, recordId, data, cancellationToken);
            return new FormulaPreview(FormulaValues(table, computed), []);
        }
        catch (RecordValidationException error)
        {
            return new FormulaPreview(new Dictionary<string, JsonElement>(), error.Errors);
        }
    }

    /// <summary>
    /// 設計公式時的預覽：檢查語法，並用前幾筆既有資料試算。引用檢查與正式建立欄位相同。
    /// </summary>
    public async Task<ExpressionPreview> PreviewExpressionAsync(
        Guid tableId,
        ExpressionPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var table = await RequireTableAsync(tableId, cancellationToken);
        FormulaExpression expression;
        try
        {
            expression = FormulaExpression.Parse(request.Expression ?? string.Empty);
        }
        catch (FormulaSyntaxException error)
        {
            return new ExpressionPreview(false, error.Message, []);
        }

        foreach (var key in expression.References)
        {
            var field = table.Fields.SingleOrDefault(candidate => candidate.IsActive && candidate.FieldKey == key);
            if (field is null || field.Id == request.FieldId ||
                field.Type is not (FieldType.Number or FieldType.Formula or FieldType.Lookup))
            {
                return new ExpressionPreview(false, $"Field {key} cannot be used in a formula.", []);
            }
        }

        var page = await records.QueryAsync(
            tenantContext.TenantId,
            tableId,
            new RecordQuery(1, Math.Clamp(request.SampleSize, 1, 10), RecordSortBy.CreatedAt, SortDirection.Ascending),
            cancellationToken);
        var samples = new List<ExpressionSample>();
        foreach (var record in page.Items)
        {
            var value = await FormulaApplier.EvaluateAsync(
                tables, records, tenantContext.TenantId, table, record.Id, record.Data, expression, cancellationToken);
            samples.Add(new ExpressionSample(record.Id, value.Value, value.Failure.ToString()));
        }

        return new ExpressionPreview(true, null, samples);
    }

    private async Task<Table> RequireTableAsync(Guid tableId, CancellationToken cancellationToken) =>
        await tables.GetAsync(tenantContext.TenantId, tableId, cancellationToken)
        ?? throw new NotFoundException("table_not_found", "Table was not found.");

    private static JsonElement WithoutFormulaValues(Table table, JsonElement data)
    {
        var formulaKeys = table.Fields.Where(field => field.Type is FieldType.Formula).Select(field => field.FieldKey).ToHashSet();
        return JsonSerializer.SerializeToElement(data.EnumerateObject()
            .Where(property => !formulaKeys.Contains(property.Name))
            .ToDictionary(property => property.Name, property => property.Value.Clone()));
    }

    private static Dictionary<string, JsonElement> FormulaValues(Table table, JsonElement computed) =>
        table.Fields
            .Where(field => field.IsActive && field.Type is FieldType.Formula && computed.TryGetProperty(field.FieldKey, out _))
            .ToDictionary(field => field.FieldKey, field => computed.GetProperty(field.FieldKey).Clone());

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
                new TableSchema(table.SchemaVersion, table.Fields, table.FormLayout),
                request.Data,
                record.Data);
            throw new RecordValidationException(shapeResult.Errors);
        }

        FormulaApplier.RejectClientValues(table, request.Data);
        var mergedData = Merge(record.Data, request.Data);
        EnsureWithinSizeLimit(mergedData);
        var result = validator.Validate(
            new TableSchema(table.SchemaVersion, table.Fields, table.FormLayout),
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

        var updated = await WriteInWorkspaceAsync(
            async token =>
            {
                var current = await RequireTableAsync(tableId, token);
                if (current.Version != table.Version)
                    throw new ConflictException("table_version_conflict", "Table settings changed after record validation.");

                return await WriteUpdateAsync(current, recordId, request.ExpectedVersion, request.Data, token);
            },
            cancellationToken);
        return await ToViewAsync(table, updated, cancellationToken);
    }

    /// <summary>載入資料表並驗證新資料；回傳的資料已補上表單預設值。</summary>
    private async Task<(Table Table, JsonElement Data)> LoadValidTableAsync(
        Guid tableId,
        JsonElement submitted,
        CancellationToken cancellationToken)
    {
        EnsureWithinSizeLimit(submitted);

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

        FormulaApplier.RejectClientValues(table, submitted);
        var data = FormDefaults.Apply(table, submitted, clock.UtcNow);
        EnsureWithinSizeLimit(data);
        var result = validator.Validate(
            new TableSchema(table.SchemaVersion, table.Fields, table.FormLayout),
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

        return (table, data);
    }

    private static bool IsWithinSizeLimit(JsonElement data)
    {
        // 以不跳脫非 ASCII 的方式量測，讓中文以實際 UTF-8 位元組計算，而非 \uXXXX 的 6 位元組。
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(
                   buffer,
                   new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            data.WriteTo(writer);
        }

        return buffer.WrittenCount <= RecordDataMaxBytes;
    }

    private static void EnsureWithinSizeLimit(JsonElement data)
    {
        if (!IsWithinSizeLimit(data))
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
            lookups,
            record.Approval);
}
