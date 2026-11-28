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
    public Task<BatchRecordsResult> BatchAsync(
        Guid tableId,
        BatchRecordsRequest request,
        CancellationToken cancellationToken = default) =>
        BatchCoreAsync(tableId, request, MaxBatchSize, cancellationToken);

    /// <summary>匯入到既有資料表一次最多的列數（全部同一交易，與批次相同的驗證）。</summary>
    public const int MaxImportRows = 2000;

    /// <summary>從檔案匯入多筆新資料：與批次貼上同一條驗證與交易，只是上限較大、紀錄來源為「匯入」。</summary>
    public async Task<BatchRecordsResult> ImportRowsAsync(
        Guid tableId,
        IReadOnlyList<JsonElement> rows,
        bool dryRun,
        CancellationToken cancellationToken = default)
    {
        using var source = ChangeAmbient.Use(ChangeSources.Import);
        return await BatchCoreAsync(
            tableId,
            new BatchRecordsRequest(rows.Select(row => new BatchRecordOperation(null, null, row)).ToArray(), dryRun),
            MaxImportRows,
            cancellationToken);
    }

    private async Task<BatchRecordsResult> BatchCoreAsync(
        Guid tableId,
        BatchRecordsRequest request,
        int maxRows,
        CancellationToken cancellationToken)
    {
        using var source = ChangeAmbient.UseIfUnset(ChangeSources.Batch);
        var operations = request.Operations ?? [];
        if (operations.Count == 0 || operations.Count > maxRows)
        {
            throw new RequestValidationException(
                "invalid_batch_size",
                $"A batch must contain between 1 and {maxRows} rows.");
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
            cancellationToken,
            recordId: record.Id);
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

    /// <summary>子表格連同刪除的上限，避免一次刪除拖垮交易。</summary>
    private const int MaxCascadeRecords = 2000;

    /// <summary>
    /// 刪除時連同的子表格資料：沿啟用中、標為子表格（IsDetail）的連結往下找，依「子先於母」排序。
    /// </summary>
    private async Task CollectCascadeAsync(
        IReadOnlyList<Table> tenantTables,
        Table table,
        Guid recordId,
        List<(Table Table, Guid RecordId)> plan,
        HashSet<Guid> deleting,
        CancellationToken cancellationToken)
    {
        deleting.Add(recordId);
        var referenceValue = JsonSerializer.SerializeToElement(recordId.ToString("D"));
        foreach (var child in tenantTables)
        {
            foreach (var link in child.Fields.Where(field =>
                         field.IsActive && field.Type is FieldType.Link && field.IsDetail && field.LinkedTableId == table.Id))
            {
                var found = new List<Guid>();
                for (var page = 1; ; page++)
                {
                    var rows = await records.QueryAsync(
                        tenantContext.TenantId,
                        child.Id,
                        new RecordQuery(page, 200, FilterFieldKey: link.FieldKey, FilterValue: referenceValue),
                        cancellationToken);
                    found.AddRange(rows.Items.Select(row => row.Id));
                    if (page * 200 >= rows.TotalCount) break;
                }

                foreach (var id in found.Where(id => !deleting.Contains(id)))
                {
                    if (deleting.Count >= MaxCascadeRecords)
                    {
                        throw new ConflictException(
                            "cascade_too_large",
                            $"Deleting this record would also delete more than {MaxCascadeRecords} sub-table rows.");
                    }

                    await CollectCascadeAsync(tenantTables, child, id, plan, deleting, cancellationToken);
                }
            }
        }

        plan.Add((table, recordId));
    }

    /// <summary>
    /// 若任何 Link 欄位（含已停用欄位，避免日後重新啟用時懸空）指向這筆 Record，且那筆資料不在這次一起刪除的範圍內，拒絕刪除。
    /// </summary>
    private async Task EnsureNotReferencedAsync(
        IReadOnlyList<Table> tenantTables,
        Guid tableId,
        Guid recordId,
        IReadOnlySet<Guid> deleting,
        CancellationToken cancellationToken)
    {
        var referenceValue = JsonSerializer.SerializeToElement(recordId.ToString("D"));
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
                        PageSize: 200,
                        FilterFieldKey: field.FieldKey,
                        FilterValue: referenceValue),
                    cancellationToken);
                var outside = references.Items.Where(item => !deleting.Contains(item.Id)).ToArray();
                var outsideCount = references.TotalCount - (references.Items.Count - outside.Length);
                if (outsideCount > 0)
                {
                    throw new ConflictException(
                        "record_referenced",
                        $"The record is referenced by {outsideCount} record(s) in {referencingTable.Name}.",
                        new Dictionary<string, object?>
                        {
                            ["referencingTableId"] = referencingTable.Id,
                            ["referencingTableName"] = referencingTable.Name,
                            ["referencingFieldLabel"] = field.Label,
                            ["referencingCount"] = outsideCount,
                            // 前端「查看」按鈕直接開這一筆。
                            ["referencingRecordId"] = outside.FirstOrDefault()?.Id,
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
                var tenantTables = await tables.ListAsync(tenantContext.TenantId, token);
                var table = tenantTables.SingleOrDefault(item => item.Id == tableId)
                    ?? throw new NotFoundException("table_not_found", "Table was not found.");
                // 子表格資料隸屬上層：一起移到回收區，並用同一個刪除時間標記，還原上層時一起回來。
                var plan = new List<(Table Table, Guid RecordId)>();
                var deleting = new HashSet<Guid>();
                await CollectCascadeAsync(tenantTables, table, recordId, plan, deleting, token);
                foreach (var (owner, id) in plan)
                {
                    await EnsureNotReferencedAsync(tenantTables, owner.Id, id, deleting, token);
                }

                var deletedAt = TruncateToMicroseconds(clock.UtcNow);
                foreach (var (owner, id) in plan)
                {
                    // 子先刪，母表加總會被重算而改版本，所以每筆都重新讀取。
                    var current = await records.GetAsync(tenantContext.TenantId, owner.Id, id, token);
                    if (current is null) continue;
                    var before = current.Data.Clone();
                    current.Delete(deletedAt);
                    await records.UpdateAsync(current, token);
                    await FormulaApplier.RefreshParentsAsync(
                        tables,
                        records,
                        tenantContext.TenantId,
                        owner,
                        before,
                        after: null,
                        deletedAt,
                        token,
                        recordId: id);
                }

                return true;
            },
            cancellationToken);
    }

    /// <summary>
    /// 刪除前先問一次：會被擋下時直接回 record_referenced（與刪除相同的範圍與訊息），使用者不必先確認才知道不能刪。
    /// 只讀不寫；真正刪除時仍在交易與工作區鎖內重查一次。
    /// </summary>
    public async Task CheckDeleteAsync(Guid tableId, Guid recordId, CancellationToken cancellationToken = default)
    {
        var tenantTables = await tables.ListAsync(tenantContext.TenantId, cancellationToken);
        var table = tenantTables.SingleOrDefault(item => item.Id == tableId)
            ?? throw new NotFoundException("table_not_found", "Table was not found.");
        if (await records.GetAsync(tenantContext.TenantId, tableId, recordId, cancellationToken) is null)
            throw new NotFoundException("record_not_found", "Record was not found.");
        var plan = new List<(Table Table, Guid RecordId)>();
        var deleting = new HashSet<Guid>();
        await CollectCascadeAsync(tenantTables, table, recordId, plan, deleting, cancellationToken);
        foreach (var (owner, id) in plan)
            await EnsureNotReferencedAsync(tenantTables, owner.Id, id, deleting, cancellationToken);
    }

    /// <summary>PostgreSQL 時間只到微秒；先截斷，連同還原比對刪除時間才會相等。</summary>
    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        value.AddTicks(-(value.Ticks % 10));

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

                var tenantTables = await tables.ListAsync(tenantContext.TenantId, token);
                await RestoreWithChildrenAsync(tenantTables, table, record, token);
                var fresh = await records.GetAsync(tenantContext.TenantId, tableId, recordId, token) ?? record;
                return (table, fresh);
            },
            cancellationToken);
        return await ToViewAsync(table, restored, cancellationToken);
    }

    /// <summary>還原一筆，並把和它同一次刪除的子表格資料一起還原（依序往下）。</summary>
    private async Task RestoreWithChildrenAsync(
        IReadOnlyList<Table> tenantTables,
        Table table,
        Record record,
        CancellationToken token)
    {
        var deletedAt = record.DeletedAt;
        await RestoreOneAsync(table, record, token);
        if (deletedAt is null) return;
        foreach (var child in tenantTables)
        {
            foreach (var link in child.Fields.Where(field =>
                         field.IsActive && field.Type is FieldType.Link && field.IsDetail && field.LinkedTableId == table.Id))
            {
                var rows = await records.ListDeletedLinkedAsync(
                    tenantContext.TenantId, child.Id, link.FieldKey, record.Id, deletedAt.Value, token);
                foreach (var row in rows)
                {
                    await RestoreWithChildrenAsync(tenantTables, child, row, token);
                }
            }
        }
    }

    /// <summary>還原單筆：檢查與新增相同，丟掉已刪除欄位的值、公式重算並更新母表加總。</summary>
    private async Task RestoreOneAsync(Table table, Record record, CancellationToken token)
    {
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
        var columns = await FormulaColumnsAsync(table, request.FieldId, cancellationToken);
        FormulaExpression? expression = null;
        string? error = null;
        try
        {
            expression = FormulaExpression.Parse(request.Expression ?? string.Empty);
            foreach (var key in expression.References)
            {
                // 與試算表的欄位一致：帶入文字的欄位雖然能存，但算出來永遠是空白，設計時就擋下。
                if (!columns.Contains(key, StringComparer.Ordinal))
                {
                    error = $"Field {key} cannot be used in a formula.";
                    expression = null;
                    break;
                }
            }
        }
        catch (FormulaSyntaxException syntax)
        {
            error = syntax.Message;
        }

        var ids = request.RecordIds?.Distinct().Take(100).ToArray();
        var query = ids is { Length: > 0 }
            ? new RecordQuery(1, ids.Length, RecordSortBy.CreatedAt, SortDirection.Ascending, Ids: ids)
            : new RecordQuery(1, Math.Clamp(request.SampleSize, 1, 10), RecordSortBy.CreatedAt, SortDirection.Ascending);
        var page = await records.QueryAsync(tenantContext.TenantId, tableId, query, cancellationToken);
        var samples = new List<ExpressionSample>();
        foreach (var record in page.Items)
        {
            var result = await FormulaApplier.PreviewAsync(
                tables, records, tenantContext.TenantId, table, record.Id, record.Data, expression, columns, cancellationToken);
            samples.Add(new ExpressionSample(record.Id, result.Value, result.Failure.ToString(), result.Inputs));
        }

        return new ExpressionPreview(error is null, error, samples, columns);
    }

    /// <summary>公式能引用的欄位：數字、公式（含加總／筆數），以及帶出數字或公式的帶入欄；排除正在編輯的欄位。</summary>
    private async Task<IReadOnlyList<string>> FormulaColumnsAsync(
        Table table,
        Guid? editingFieldId,
        CancellationToken cancellationToken)
    {
        var columns = new List<string>();
        var linkedTables = new Dictionary<Guid, Table?>();
        foreach (var field in table.Fields.Where(item => item.IsActive && item.Id != editingFieldId).OrderBy(item => item.Position))
        {
            if (field.Type is FieldType.Number or FieldType.Formula)
            {
                columns.Add(field.FieldKey);
                continue;
            }

            if (field.Type is not FieldType.Lookup)
            {
                continue;
            }

            var link = table.Fields.SingleOrDefault(item => item.Id == field.LookupSourceFieldId);
            if (link?.LinkedTableId is not { } linkedId)
            {
                continue;
            }

            if (!linkedTables.TryGetValue(linkedId, out var linked))
            {
                linked = await tables.GetAsync(tenantContext.TenantId, linkedId, cancellationToken);
                linkedTables[linkedId] = linked;
            }

            var target = linked?.Fields.SingleOrDefault(item => item.Id == field.LookupTargetFieldId);
            if (target is { IsActive: true, Type: FieldType.Number or FieldType.Formula })
            {
                columns.Add(field.FieldKey);
            }
        }

        return columns;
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
