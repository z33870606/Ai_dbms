using System.Globalization;
using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Formulas;
using TableMint.Application.History;
using TableMint.Application.Records;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;

namespace TableMint.Application.Tables;

public sealed class TableManagement
{
    // 須與 AppDbContext 的 HasMaxLength 一致，超過時資料庫會拒絕寫入。
    public const int TableNameMaxLength = 200;
    public const int FieldKeyMaxLength = 100;
    public const int FieldLabelMaxLength = 200;

    private readonly ITableRepository tables;
    private readonly IRecordRepository? records;
    private readonly ITenantContext tenantContext;
    private readonly IClock clock;
    private readonly IUnitOfWork transaction;

    public TableManagement(
        ITableRepository tables,
        ITenantContext tenantContext,
        IClock clock)
        : this(tables, null, tenantContext, clock)
    {
    }

    public TableManagement(
        ITableRepository tables,
        IRecordRepository? records,
        ITenantContext tenantContext,
        IClock clock,
        IUnitOfWork? unitOfWork = null)
    {
        this.tables = tables;
        this.records = records;
        this.tenantContext = tenantContext;
        this.clock = clock;
        transaction = unitOfWork ?? ImmediateUnitOfWork.Instance;
    }
    public async Task<TableView> CreateAsync(
        CreateTableRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateTableName(request.Name);

        var table = Table.Create(
            Guid.NewGuid(),
            tenantContext.TenantId,
            request.Name,
            clock.UtcNow);

        foreach (var requested in request.Fields ?? [])
        {
            var fieldRequest = requested;
            if (fieldRequest.Type is FieldType.Lookup)
            {
                throw new RequestValidationException(
                    "lookup_requires_link",
                    "Lookup fields can only be added after the table has a link field.");
            }

            ValidateAddFieldRequest(fieldRequest);
            await EnsureLinkTargetExistsAsync(fieldRequest, owningTableId: null, cancellationToken);
            fieldRequest = await EnsureFormulaAsync(table, fieldRequest, cancellationToken);

            if (table.Fields.Any(field => field.FieldKey == fieldRequest.FieldKey))
            {
                throw new RequestValidationException(
                    "duplicate_field_key",
                    "Field key must be unique within a table.");
            }

            table.AddField(
                CreateFieldDefinition(fieldRequest, table.Fields.Count),
                clock.UtcNow);
        }

        await tables.AddAsync(table, cancellationToken);

        return ToView(table);
    }

    public async Task<TableView?> GetAsync(
        Guid tableId,
        CancellationToken cancellationToken = default)
    {
        var table = await tables.GetAsync(
            tenantContext.TenantId,
            tableId,
            cancellationToken);

        return table is null || table.DeletedAt is not null ? null : ToView(table);
    }

    public async Task<IReadOnlyList<TableView>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        var tenantTables = await tables.ListAsync(
            tenantContext.TenantId,
            cancellationToken);

        return tenantTables.Select(ToView).ToArray();
    }

    /// <summary>資料區清單頁的摘要欄位上限（加上名稱欄共 9 欄）。</summary>
    public const int MaxSummaryFields = 8;

    public async Task<TableView> UpdateAsync(
        Guid tableId,
        UpdateTableRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Name is null && request.DisplayFieldId is null && !request.ClearDisplayField && request.ApprovalEnabled is null && request.HiddenTotalFieldIds is null
            && request.SummaryFieldIds is null)
        {
            throw new RequestValidationException(
                "empty_table_update",
                "Provide a new name, a display field or the approval setting.");
        }

        if (request.Name is not null)
        {
            ValidateTableName(request.Name);
        }

        var table = await GetTableOrThrowAsync(tableId, cancellationToken);
        EnsureCurrentVersion(table, request.ExpectedVersion);

        if (request.DisplayFieldId is Guid displayFieldId)
        {
            var field = table.Fields.SingleOrDefault(candidate => candidate.Id == displayFieldId);
            if (field is null || !field.IsActive ||
                field.Type is not (FieldType.Text or FieldType.Number or FieldType.Date or FieldType.SingleSelect or FieldType.Formula))
            {
                throw new RequestValidationException(
                    "invalid_display_field",
                    "Display field must be an active text, number, date, single select or formula field of this table.");
            }
        }

        if (request.HiddenTotalFieldIds is { } hidden)
        {
            if (hidden.Count > 100 || hidden.Any(id => !table.Fields.Any(field => field.Id == id && field.IsActive && field.Type is FieldType.Number or FieldType.Formula)))
                throw new RequestValidationException("invalid_hidden_totals", "Hidden totals must be active number or formula fields of this table.");
        }

        if (request.SummaryFieldIds is { } summary)
        {
            if (summary.Count > MaxSummaryFields || summary.Distinct().Count() != summary.Count || summary.Any(id => !table.Fields.Any(field => field.Id == id && field.IsActive)))
                throw new RequestValidationException("invalid_summary_fields", $"Summary fields must be at most {MaxSummaryFields} distinct active fields of this table.");
        }

        var configure = request.Name is not null || request.DisplayFieldId is not null || request.ClearDisplayField;
        if (configure)
            table.Configure(
                request.Name ?? table.Name,
                request.ClearDisplayField ? null : request.DisplayFieldId ?? table.DisplayFieldId,
                clock.UtcNow);
        else
            table.MarkChanged(clock.UtcNow);
        if (request.ApprovalEnabled is bool approval) table.RestoreApproval(approval);
        if (request.HiddenTotalFieldIds is { } hiddenTotals) table.RestoreHiddenTotals(hiddenTotals);
        if (request.SummaryFieldIds is { } summaryFields) table.RestoreSummaryFields(summaryFields);
        await tables.UpdateAsync(table, cancellationToken);

        return ToView(table);
    }

    public async Task<TableView> UpdateFormLayoutAsync(Guid tableId, UpdateFormLayoutRequest request,
        CancellationToken cancellationToken = default)
    {
        var table = await GetTableOrThrowAsync(tableId, cancellationToken);
        EnsureCurrentVersion(table, request.ExpectedVersion);
        if (request.Items is null || request.Items.Count > table.Fields.Count + 50)
            throw new RequestValidationException("invalid_form_layout", "Provide layout items with at most 50 headings.");
        var items = request.Items.Select(NormalizeLayoutItem).ToArray();
        ValidateFormLayout(table, items);
        table.SetFormLayout(items, clock.UtcNow);
        await tables.UpdateAsync(table, cancellationToken);
        return ToView(table);
    }

    private static FormLayoutItem NormalizeLayoutItem(FormLayoutItem? item) =>
        item is null ? throw new RequestValidationException("invalid_form_layout", "Layout items cannot be empty.")
        : item.DefaultValue is { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } ? item with { DefaultValue = null } : item;

    /// <summary>
    /// 表單設定只在這裡驗證：欄位唯一且啟用、群組標題、顯示條件（來源須排在前面、型別與值合法）及預設值。
    /// 條件與預設值不改變權限；必填只在欄位被條件隱藏時略過，其他驗證照常由 DynamicValidator 執行。
    /// </summary>
    private static void ValidateFormLayout(Table table, IReadOnlyList<FormLayoutItem> items)
    {
        var earlier = new HashSet<Guid>();
        var headings = 0;
        foreach (var item in items)
        {
            if (item.Width is not (1 or 2))
                throw LayoutError("Width must be 1 or 2.");
            if (item.FieldId is Guid id)
            {
                var field = table.Fields.FirstOrDefault(f => f.Id == id && f.IsActive);
                if (item.Title is not null || item.Collapsed || field is null || earlier.Contains(id))
                    throw LayoutError("Fields must be distinct active fields of this table.");
                ValidateCondition(table, item.VisibleWhen, earlier);
                ValidateDefault(field, item);
                earlier.Add(id);
            }
            else
            {
                if (item.Width != 2 || string.IsNullOrWhiteSpace(item.Title) || item.Title.Length > 200 || ++headings > 50)
                    throw LayoutError("Headings require a title of at most 200 characters and width 2.");
                if (item.DefaultValue is not null || item.DefaultToday)
                    throw LayoutError("Headings cannot have default values.");
                ValidateCondition(table, item.VisibleWhen, earlier);
            }
        }
    }

    private static void ValidateCondition(Table table, FormCondition? condition, IReadOnlySet<Guid> earlier)
    {
        if (condition is null) return;
        if (!FormCondition.IsKnown(condition.Operator))
            throw LayoutError("Condition operator must be equals, notEquals, filled or empty.");
        var source = table.Fields.FirstOrDefault(f => f.Id == condition.FieldId && f.IsActive);
        if (source is null || !earlier.Contains(source.Id))
            throw LayoutError("A condition must use an active field placed before it.");
        if (source.Type is FieldType.Lookup or FieldType.Formula)
            throw LayoutError("Conditions cannot use lookup or formula fields.");
        if (!condition.NeedsValue)
        {
            if (condition.Value is not null) throw LayoutError("Filled and empty conditions take no value.");
            return;
        }

        var value = condition.Value?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > 200)
            throw LayoutError("Equals conditions need a value of at most 200 characters.");
        var valid = source.Type switch
        {
            FieldType.Number => decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            FieldType.Date => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            FieldType.SingleSelect => source.SelectOptions.Any(option => option.Value == value),
            FieldType.Link => false,
            _ => true,
        };
        if (!valid)
            throw LayoutError($"The condition value does not match field {source.Label}.");
    }

    private static void ValidateDefault(FieldDefinition field, FormLayoutItem item)
    {
        if (item.DefaultValue is null && !item.DefaultToday) return;
        if (!FormDefaults.Supports(field))
            throw LayoutError("Defaults are only available for text, number, date and single select fields.");
        if (item.DefaultToday)
        {
            if (field.Type is not FieldType.Date || item.DefaultValue is not null)
                throw LayoutError("Only date fields can default to today, without a fixed value.");
            return;
        }

        if (!FormDefaults.IsValid(field, item.DefaultValue!.Value) ||
            item.DefaultValue.Value.ValueKind is JsonValueKind.String && string.IsNullOrWhiteSpace(item.DefaultValue.Value.GetString()))
            throw LayoutError($"The default value does not satisfy the rules of field {field.Label}.");
    }

    private static RequestValidationException LayoutError(string message) => new("invalid_form_layout", message);

    public async Task DeleteAsync(
        Guid tableId,
        int expectedVersion,
        CancellationToken cancellationToken = default)
    {
        var table = await GetTableOrThrowAsync(tableId, cancellationToken);
        EnsureCurrentVersion(table, expectedVersion);

        // 其他 Table 的 Link 欄位（含停用）仍指向這張表時拒絕刪除，避免連結懸空。
        var referencingTables = (await tables.ListAsync(tenantContext.TenantId, cancellationToken))
            .Where(candidate =>
                candidate.Id != tableId &&
                candidate.Fields.Any(field =>
                    field.Type is FieldType.Link && field.LinkedTableId == tableId))
            .Select(candidate => candidate.Name)
            .ToArray();
        if (referencingTables.Length > 0)
        {
            throw new ConflictException(
                "table_referenced",
                $"The table is linked from {string.Join(", ", referencingTables)}.");
        }

        table.Delete(clock.UtcNow);
        await tables.UpdateAsync(table, cancellationToken);
    }

    /// <summary>
    /// 新增一個欄位。改 Schema、回填預設值與回填公式在同一個交易：任何一筆回填失敗（版本衝突、簽核鎖、
    /// 公式除以零）就整個回復，不會留下「欄位已建、資料只回填一半」。
    /// </summary>
    public Task<TableView> AddFieldAsync(
        Guid tableId,
        AddFieldRequest request,
        CancellationToken cancellationToken = default) =>
        transaction.ExecuteAsync(token => AddFieldInTransactionAsync(tableId, request, token), cancellationToken);

    private async Task<TableView> AddFieldInTransactionAsync(
        Guid tableId,
        AddFieldRequest request,
        CancellationToken cancellationToken)
    {
        ValidateAddFieldRequest(request);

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

        if (table.Version != request.ExpectedVersion)
        {
            throw new ConflictException(
                "table_version_conflict",
                "The table was modified by another request.");
        }

        if (table.Fields.Any(field =>
                string.Equals(
                    field.FieldKey,
                    request.FieldKey,
                    StringComparison.Ordinal)))
        {
            throw new RequestValidationException(
                "duplicate_field_key",
                "Field key must be unique within a table.");
        }

        await EnsureLookupSourceAsync(table, request, cancellationToken);
        request = await EnsureFormulaAsync(table, request, cancellationToken);
        var field = CreateFieldDefinition(request, table.Fields.Count);
        await EnsureLinkTargetExistsAsync(request, owningTableId: tableId, cancellationToken);

        var hasRecords = records is not null &&
            (await records.QueryAsync(
                tenantContext.TenantId,
                tableId,
                new RecordQuery(Page: 1, PageSize: 1),
                cancellationToken)).TotalCount > 0;
        if (hasRecords && request.Required && request.DefaultValue is null)
        {
            throw new RequestValidationException(
                "default_value_required",
                "A default value is required when adding a required field to existing records.");
        }

        if (request.DefaultValue is not null)
        {
            var proposedSchema = new TableSchema(
                table.SchemaVersion + 1,
                [.. table.Fields, field]);
            var dynamicValidator = new DynamicValidator();
            var sample = AddValue(
                JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement>()),
                field.FieldKey,
                request.DefaultValue.Value);
            if (!dynamicValidator.Validate(
                    new TableSchema(proposedSchema.Version, [field]),
                    sample).IsValid)
            {
                throw new RequestValidationException(
                    "invalid_default_value",
                    "Default value does not satisfy the field rules.");
            }

            if (field.Type is FieldType.Link)
            {
                var recordRepository = records ?? throw new InvalidOperationException(
                    "Record repository is required for link default values.");
                var missing = await LinkTargetValidator.FindMissingTargetsAsync(
                    recordRepository,
                    tenantContext.TenantId,
                    [field],
                    sample,
                    existingData: null,
                    cancellationToken);
                if (missing.Count > 0)
                {
                    throw new RequestValidationException(
                        "invalid_default_value",
                        "Default value must reference an existing record.");
                }
            }

            // 第一輪只驗證，全部通過才改 Schema，避免回填到一半才發現衝突。
            if (hasRecords)
            {
                await foreach (var record in EnumerateRecordsAsync(tableId, cancellationToken))
                {
                    var data = AddValue(record.Data, field.FieldKey, request.DefaultValue.Value);
                    if (!dynamicValidator.Validate(proposedSchema, data, record.Data).IsValid)
                    {
                        throw new RequestValidationException(
                            "invalid_default_value",
                            "Default value does not satisfy the table schema.");
                    }
                }
            }
        }

        table.AddField(field, clock.UtcNow);
        await tables.UpdateAsync(table, cancellationToken);

        if (request.DefaultValue is not null && hasRecords)
        {
            await foreach (var record in EnumerateRecordsAsync(tableId, cancellationToken))
            {
                var data = AddValue(record.Data, field.FieldKey, request.DefaultValue.Value);
                record.Update(data, table.SchemaVersion, clock.UtcNow);
                await records!.UpdateAsync(record, cancellationToken);
            }
        }

        if (field.Type is FieldType.Formula && records is not null && hasRecords)
        {
            await BackfillFormulasAsync(table, cancellationToken);
        }

        return ToView(table);
    }

    public async Task<TableView> AddFieldsAsync(
        Guid tableId,
        int expectedVersion,
        IReadOnlyList<BatchFieldSpec> fields,
        CancellationToken cancellationToken = default)
    {
        if (fields is null || fields.Count == 0)
        {
            throw new RequestValidationException(
                "fields_required",
                "At least one field is required.");
        }

        if (fields.Count > MaxBatchFields)
        {
            throw new RequestValidationException(
                "too_many_fields",
                $"At most {MaxBatchFields} fields can be added at once.");
        }

        // 逐欄沿用單欄的完整驗證；整批包在同一個交易，任何一欄失敗就全部不建立。
        return await transaction.ExecuteAsync(async token =>
        {
            var version = expectedVersion;
            TableView? current = null;
            var created = new Dictionary<string, Guid>(StringComparer.Ordinal);
            foreach (var field in fields)
            {
                var request = BindLookupSource(field, created).AtVersion(version);
                current = await AddFieldAsync(tableId, request, token);
                version = current.Version;
                var added = current.Fields.Single(item => item.FieldKey == request.FieldKey);
                created[request.FieldKey] = added.Id;
            }

            return current!;
        }, cancellationToken);
    }

    public const int MaxBatchFields = 50;

    public const int RecomputePageSize = 200;

    /// <summary>
    /// 修改運算式公式並重算整張表。驗證規則與建立時相同（語法、引用、循環）；
    /// 任一筆重算失敗（例如除以零）就整批回復，舊公式與舊結果都保留。
    /// </summary>
    public async Task<FormulaChangeResult> ChangeFormulaAsync(
        Guid tableId,
        Guid fieldId,
        ChangeFormulaRequest request,
        CancellationToken cancellationToken = default)
    {
        if (records is null)
        {
            throw new InvalidOperationException("Changing a formula requires record access.");
        }

        var expression = request.Expression?.Trim() ?? string.Empty;
        return await transaction.ExecuteAsync(async token =>
        {
            using var source = ChangeAmbient.Use(ChangeSources.Schema);
            var table = await GetTableOrThrowAsync(tableId, token);
            EnsureCurrentVersion(table, request.ExpectedVersion);
            var field = table.Fields.SingleOrDefault(candidate => candidate.Id == fieldId)
                ?? throw new NotFoundException("field_not_found", "Field was not found.");
            if (field.Type is not FieldType.Formula || field.Expression is null)
            {
                throw new RequestValidationException(
                    "formula_not_editable",
                    "Only expression formulas can be changed; rollups must be recreated.");
            }

            await EnsureFormulaAsync(
                table,
                AddFieldRequest.Formula(field.FieldKey, field.Label, request.ExpectedVersion, expression),
                token);

            table.ChangeFormula(field.Id, expression, clock.UtcNow);
            await tables.UpdateAsync(table, token);
            var recomputed = await RecomputeAllAsync(table, token);
            return new FormulaChangeResult(ToView(table), recomputed);
        }, cancellationToken);
    }

    /// <summary>
    /// 設定計算欄（含加總／筆數）結果的小數位數並重算整張表；null 表示不限。
    /// 任一筆重算失敗就整批回復。
    /// </summary>
    public async Task<FormulaChangeResult> ChangeDecimalsAsync(
        Guid tableId,
        Guid fieldId,
        ChangeDecimalsRequest request,
        CancellationToken cancellationToken = default)
    {
        if (records is null)
        {
            throw new InvalidOperationException("Changing decimals requires record access.");
        }

        if (request.Decimals is < 0 or > FieldDefinition.MaxDecimals)
        {
            throw new RequestValidationException(
                "invalid_decimals",
                "Decimals must be between 0 and 10.");
        }

        return await transaction.ExecuteAsync(async token =>
        {
            using var source = ChangeAmbient.Use(ChangeSources.Schema);
            var table = await GetTableOrThrowAsync(tableId, token);
            EnsureCurrentVersion(table, request.ExpectedVersion);
            var field = table.Fields.SingleOrDefault(candidate => candidate.Id == fieldId)
                ?? throw new NotFoundException("field_not_found", "Field was not found.");
            if (field.Type is not FieldType.Formula)
            {
                throw new RequestValidationException(
                    "decimals_require_formula",
                    "Only formula fields have decimals.");
            }

            table.SetDecimals(field.Id, request.Decimals, clock.UtcNow);
            await tables.UpdateAsync(table, token);
            var recomputed = await RecomputeAllAsync(table, token);
            return new FormulaChangeResult(ToView(table), recomputed);
        }, cancellationToken);
    }

    /// <summary>
    /// 重算整張表的計算欄（含統計明細表）；在既有交易內執行。範本建完範例資料後依序呼叫（見 FormulaApplier.SuspendParentRefresh）。
    /// </summary>
    public Task<int> RecomputeAsync(Guid tableId, CancellationToken cancellationToken = default)
    {
        if (records is null)
        {
            throw new InvalidOperationException("Recomputing requires record access.");
        }

        return transaction.ExecuteAsync(async token =>
        {
            using var source = ChangeAmbient.Use(ChangeSources.Formula);
            return await RecomputeAllAsync(await GetTableOrThrowAsync(tableId, token), token);
        }, cancellationToken);
    }

    /// <summary>逐頁重算整張表的計算欄並連帶更新母表；任一筆失敗丟出 formula_recompute_failed。</summary>
    private async Task<int> RecomputeAllAsync(Table table, CancellationToken token)
    {
        var recordRepository = records!;
        var recomputed = 0;
        for (var page = 1; ; page++)
        {
            var batch = await recordRepository.QueryAsync(
                tenantContext.TenantId,
                table.Id,
                new RecordQuery(page, RecomputePageSize, RecordSortBy.CreatedAt, SortDirection.Ascending),
                token);
            foreach (var record in batch.Items)
            {
                var before = record.Data.Clone();
                JsonElement computed;
                try
                {
                    computed = await FormulaApplier.ApplyAsync(
                        tables, recordRepository, tenantContext.TenantId, table, record.Id, before, token);
                }
                catch (RecordValidationException error)
                {
                    throw new RequestValidationException(
                        "formula_recompute_failed",
                        $"Existing record {record.Id:D} cannot be recalculated: {error.Errors.First().Message}");
                }

                if (JsonElement.DeepEquals(before, computed))
                {
                    continue;
                }

                record.Update(computed, table.SchemaVersion, clock.UtcNow);
                await recordRepository.UpdateAsync(record, token);
                await FormulaApplier.RefreshParentsAsync(
                    tables, recordRepository, tenantContext.TenantId, table, before, computed, clock.UtcNow, token, recordId: record.Id);
                recomputed++;
            }

            if (batch.Items.Count < RecomputePageSize)
            {
                return recomputed;
            }
        }
    }

    private static AddFieldRequest BindLookupSource(
        BatchFieldSpec field,
        IReadOnlyDictionary<string, Guid> createdInBatch)
    {
        var request = field.Request;
        if (request.Type is not FieldType.Lookup || request.LookupSourceFieldId is not null)
        {
            return request;
        }

        if (string.IsNullOrWhiteSpace(field.LookupSourceFieldKey) ||
            !createdInBatch.TryGetValue(field.LookupSourceFieldKey, out var sourceId))
        {
            throw new RequestValidationException(
                "invalid_lookup_source",
                "Lookup fields must use an active link field on this table.");
        }

        return request.WithLookupSource(sourceId);
    }

    /// <summary>每批讀取的 Record 數，避免 Schema 檢查一次把整張表的 jsonb 載入記憶體。</summary>
    public const int ScanBatchSize = 500;

    /// <summary>
    /// 依建立時間與 Id 遞增分批讀取。回填只改 data／updatedAt，不影響排序，
    /// 所以邊讀邊寫不會跳過或重複 Record。
    /// </summary>
    private async IAsyncEnumerable<Record> EnumerateRecordsAsync(
        Guid tableId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var recordRepository = records ?? throw new InvalidOperationException(
            "Record repository is required to scan records.");
        for (var page = 1; ; page++)
        {
            var batch = await recordRepository.QueryAsync(
                tenantContext.TenantId,
                tableId,
                new RecordQuery(
                    page,
                    ScanBatchSize,
                    RecordSortBy.CreatedAt,
                    SortDirection.Ascending),
                cancellationToken);
            foreach (var record in batch.Items)
            {
                yield return record;
            }

            if (batch.Items.Count < ScanBatchSize)
            {
                yield break;
            }
        }
    }

    private async Task EnsureLinkTargetExistsAsync(
        AddFieldRequest request,
        Guid? owningTableId,
        CancellationToken cancellationToken)
    {
        if (request.Type is not FieldType.Link || request.LinkedTableId == owningTableId)
        {
            return;
        }

        var target = await tables.GetAsync(
            tenantContext.TenantId,
            request.LinkedTableId!.Value,
            cancellationToken);
        if (target is null || target.DeletedAt is not null)
        {
            throw new RequestValidationException(
                "invalid_link_target",
                "Linked table was not found in this workspace.");
        }
    }

    private async Task EnsureLookupSourceAsync(
        Table table,
        AddFieldRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Type is not FieldType.Lookup)
        {
            return;
        }

        var source = table.Fields.SingleOrDefault(field => field.Id == request.LookupSourceFieldId);
        if (source is null ||
            !source.IsActive ||
            source.Type is not FieldType.Link ||
            source.LinkedTableId is null)
        {
            throw new RequestValidationException(
                "invalid_lookup_source",
                "Lookup fields must use an active link field on this table.");
        }

        var targetTable = await tables.GetAsync(
            tenantContext.TenantId,
            source.LinkedTableId.Value,
            cancellationToken);
        var targetField = targetTable?.Fields.SingleOrDefault(field =>
            field.Id == request.LookupTargetFieldId);
        if (targetTable is null ||
            targetTable.DeletedAt is not null ||
            targetField is null ||
            !targetField.IsActive ||
            targetField.Type is not (
                FieldType.Text or FieldType.Number or FieldType.Date or FieldType.SingleSelect or FieldType.Formula))
        {
            // 計算欄的值算好存在資料裡，帶入時直接讀（例如明細帶入商品的「可出貨」）；帶入欄本身不能再被帶入。
            throw new RequestValidationException(
                "invalid_lookup_field",
                "Lookup fields must read an active text, number, date, single-select or formula field.");
        }
    }

    private static void EnsureLinkNotUsedByLookup(Table table, FieldDefinition field)
    {
        if (field.Type is not FieldType.Link)
        {
            return;
        }

        var labels = table.Fields
            .Where(candidate =>
                candidate.Type is FieldType.Lookup &&
                candidate.LookupSourceFieldId == field.Id)
            .Select(candidate => candidate.Label)
            .ToArray();
        if (labels.Length == 0)
        {
            return;
        }

        throw new ConflictException(
            "lookup_source_in_use",
            $"Lookup fields still read this link: {string.Join(", ", labels)}.");
    }

    private static FieldDefinition CreateFieldDefinition(
        AddFieldRequest request,
        int position)
    {
        var fieldId = Guid.NewGuid();
        return request.Type switch
        {
            FieldType.Text => FieldDefinition.CreateText(
                fieldId,
                request.FieldKey,
                request.Label,
                request.Required,
                request.MinLength,
                request.MaxLength,
                request.TextFormat,
                position),
            FieldType.Number => FieldDefinition.CreateNumber(
                fieldId,
                request.FieldKey,
                request.Label,
                request.Required,
                request.NumberMode ?? NumberMode.Decimal,
                request.NumberMin,
                request.NumberMax,
                position),
            FieldType.Date => FieldDefinition.CreateDate(
                fieldId,
                request.FieldKey,
                request.Label,
                request.Required,
                position),
            FieldType.SingleSelect => FieldDefinition.CreateSingleSelect(
                fieldId,
                request.FieldKey,
                request.Label,
                request.Required,
                request.SelectOptions,
                position),
            FieldType.Link => FieldDefinition.CreateLink(
                fieldId,
                request.FieldKey,
                request.Label,
                request.Required,
                request.LinkedTableId!.Value,
                position,
                isDetail: request.IsDetail),
            FieldType.Lookup => FieldDefinition.CreateLookup(
                fieldId,
                request.FieldKey,
                request.Label,
                request.LookupSourceFieldId!.Value,
                request.LookupTargetFieldId!.Value,
                position),
            FieldType.Formula => FieldDefinition.CreateFormula(
                fieldId,
                request.FieldKey,
                request.Label,
                request.Expression,
                request.RollupLinkFieldId,
                request.RollupSourceFieldId,
                position,
                rollup: request.Rollup),
            _ => throw new RequestValidationException(
                "unsupported_field_type",
                "The field type is not supported."),
        };
    }

    private static void ValidateTableName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new RequestValidationException(
                "table_name_required",
                "Table name is required.");
        }

        if (name.Length > TableNameMaxLength)
        {
            throw new RequestValidationException(
                "table_name_too_long",
                $"Table name must contain at most {TableNameMaxLength} characters.");
        }
    }

    private static void ValidateFieldLabelLength(string label)
    {
        if (label.Length > FieldLabelMaxLength)
        {
            throw new RequestValidationException(
                "field_label_too_long",
                $"Field label must contain at most {FieldLabelMaxLength} characters.");
        }
    }

    /// <summary>
    /// Field Key 會成為 Record JSON 的屬性名稱，且建立後不可修改，
    /// 因此限定為英文字母開頭、其後為英數或底線。
    /// 工作台由前端產生符合這個規則的代號，API 仍接收 fieldKey。
    /// </summary>
    private static bool IsValidFieldKey(string fieldKey) =>
        char.IsAsciiLetter(fieldKey[0]) &&
        fieldKey.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    private static void ValidateTextLengthRules(int? minLength, int? maxLength)
    {
        if (minLength is < 0 || maxLength is < 0 ||
            minLength is not null && maxLength is not null && minLength > maxLength)
        {
            throw new RequestValidationException(
                "invalid_field_rules",
                "Text length rules must be non-negative and minimum cannot exceed maximum.");
        }
    }

    /// <summary>只檢查本次請求帶入的值，避免既有欄位的舊規則阻擋無關的修改。</summary>
    private static void ValidateRequestedTextLengthLimit(int? minLength, int? maxLength)
    {
        if (minLength > DynamicValidator.TextMaxLengthLimit ||
            maxLength > DynamicValidator.TextMaxLengthLimit)
        {
            throw new RequestValidationException(
                "invalid_field_rules",
                $"Text length rules cannot exceed {DynamicValidator.TextMaxLengthLimit} characters.");
        }
    }

    private static void ValidateAddFieldRequest(AddFieldRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FieldKey))
        {
            throw new RequestValidationException(
                "field_key_required",
                "Field key is required.");
        }

        if (request.FieldKey.Length > FieldKeyMaxLength)
        {
            throw new RequestValidationException(
                "field_key_too_long",
                $"Field key must contain at most {FieldKeyMaxLength} characters.");
        }

        if (!IsValidFieldKey(request.FieldKey))
        {
            throw new RequestValidationException(
                "invalid_field_key",
                "Field key must start with a letter and contain only letters, digits or underscores.");
        }

        if (string.IsNullOrWhiteSpace(request.Label))
        {
            throw new RequestValidationException(
                "field_label_required",
                "Field label is required.");
        }

        ValidateFieldLabelLength(request.Label);

        if (request.Type is FieldType.Text)
        {
            ValidateTextLengthRules(request.MinLength, request.MaxLength);
            ValidateRequestedTextLengthLimit(request.MinLength, request.MaxLength);
        }

        if (request.IsDetail && request.Type is not FieldType.Link)
        {
            throw new RequestValidationException(
                "detail_requires_link",
                "Only link fields can be detail links.");
        }

        if (request.Type is FieldType.Link && request.LinkedTableId is null)
        {
            throw new RequestValidationException(
                "link_target_required",
                "Link fields must specify the linked table.");
        }

        if (request.Type is not FieldType.Link && request.LinkedTableId is not null)
        {
            throw new RequestValidationException(
                "invalid_field_rules",
                "Only link fields can specify a linked table.");
        }

        if (request.Type is FieldType.Lookup)
        {
            if (request.Required || request.DefaultValue is not null)
            {
                throw new RequestValidationException(
                    "lookup_not_writable",
                    "Lookup fields cannot be required and cannot have a default value.");
            }

            if (request.LookupSourceFieldId is null || request.LookupTargetFieldId is null)
            {
                throw new RequestValidationException(
                    "invalid_lookup_source",
                    "Lookup fields must identify the link field and the field to read.");
            }
        }

        if (request.Type is FieldType.Formula)
        {
            if (request.Required || request.DefaultValue is not null)
            {
                throw new RequestValidationException(
                    "formula_not_writable",
                    "Formula fields cannot be required and cannot have a default value.");
            }

            var hasExpression = !string.IsNullOrWhiteSpace(request.Expression);
            var hasRollup = request.RollupLinkFieldId is not null || request.RollupSourceFieldId is not null;
            if (hasExpression == hasRollup)
            {
                throw new RequestValidationException(
                    "invalid_formula",
                    "A formula field needs an expression or a subtable rollup, but not both.");
            }
        }

        if (request.Type is FieldType.Number &&
            request.NumberMin is not null && request.NumberMax is not null &&
            request.NumberMin > request.NumberMax)
        {
            throw new RequestValidationException(
                "invalid_field_rules",
                "Number minimum cannot exceed maximum.");
        }

        if (request.Type is FieldType.SingleSelect &&
            (request.SelectOptions.Count == 0 ||
             request.SelectOptions.Any(option =>
                 string.IsNullOrWhiteSpace(option.Value) ||
                 string.IsNullOrWhiteSpace(option.Label)) ||
             request.SelectOptions.Select(option => option.Value)
                 .Distinct(StringComparer.Ordinal).Count() != request.SelectOptions.Count))
        {
            throw new RequestValidationException(
                "invalid_select_options",
                "Select options must have unique, non-empty values and labels.");
        }
    }

    private static JsonElement AddValue(
        JsonElement data,
        string fieldKey,
        JsonElement value)
    {
        var values = data.EnumerateObject().ToDictionary(
            property => property.Name,
            property => property.Value.Clone(),
            StringComparer.Ordinal);
        values[fieldKey] = value.Clone();
        return JsonSerializer.SerializeToElement(values);
    }

    private static JsonElement RemoveValue(JsonElement data, string fieldKey)
    {
        var values = data.EnumerateObject()
            .Where(property => !string.Equals(property.Name, fieldKey, StringComparison.Ordinal))
            .ToDictionary(
                property => property.Name,
                property => property.Value.Clone(),
                StringComparer.Ordinal);
        return JsonSerializer.SerializeToElement(values);
    }

    public async Task<TableView> UpdateFieldAsync(
        Guid tableId,
        Guid fieldId,
        UpdateFieldRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Label is not null && string.IsNullOrWhiteSpace(request.Label))
        {
            throw new RequestValidationException(
                "field_label_required",
                "Field label is required.");
        }

        if (request.Label is not null)
        {
            ValidateFieldLabelLength(request.Label);
        }

        var hasRuleChanges = request.MinLength is not null ||
            request.MaxLength is not null ||
            request.Min is not null ||
            request.Max is not null ||
            request.Options is not null ||
            request.Required is not null ||
            request.Format is not null ||
            request.ReplaceLimits;
        if (request.Label is null && request.IsActive is null && request.IsDetail is null && !hasRuleChanges)
        {
            throw new RequestValidationException(
                "field_update_required",
                "At least one field change is required.");
        }

        var table = await GetTableOrThrowAsync(tableId, cancellationToken);
        EnsureCurrentVersion(table, request.ExpectedVersion);

        var field = table.Fields.SingleOrDefault(candidate => candidate.Id == fieldId);
        if (field is null)
        {
            throw new NotFoundException("field_not_found", "Field was not found.");
        }

        if (request.IsDetail is true && field.Type is not FieldType.Link)
        {
            throw new RequestValidationException(
                "detail_requires_link",
                "Only link fields can be detail links.");
        }

        if (field.Type is FieldType.Lookup && request.Required is true)
        {
            throw new RequestValidationException(
                "lookup_not_writable",
                "Lookup fields cannot be required.");
        }

        if (field.Type is FieldType.Formula && request.Required is true)
        {
            throw new RequestValidationException(
                "formula_not_writable",
                "Formula fields cannot be required.");
        }

        if (request.IsActive is false)
        {
            EnsureLinkNotUsedByLookup(table, field);
            await EnsureNotUsedByFormulaAsync(table, field, cancellationToken);
        }

        ValidateRuleRequest(field, request);
        if (hasRuleChanges)
        {
            _ = records ?? throw new InvalidOperationException(
                "Record repository is required for schema rule changes.");
            var proposedField = CreateProposedField(field, request);
            var proposedSchema = new TableSchema(
                table.SchemaVersion + 1,
                table.Fields
                    .Select(candidate => candidate.Id == fieldId ? proposedField : candidate)
                    .ToArray(),
                table.FormLayout);
            var validator = new DynamicValidator();
            var affectedCount = 0;
            await foreach (var record in EnumerateRecordsAsync(tableId, cancellationToken))
            {
                if (!validator.Validate(proposedSchema, record.Data, record.Data).IsValid)
                {
                    affectedCount++;
                }
            }

            if (affectedCount > 0)
            {
                throw new SchemaChangeRejectedException(affectedCount);
            }
        }

        if (!table.UpdateField(
                fieldId,
                request.Label,
                request.IsActive,
                request.Required,
                request.Format,
                request.MinLength,
                request.MaxLength,
                request.Min,
                request.Max,
                request.Options,
                clock.UtcNow,
                request.IsDetail,
                request.ReplaceLimits))
        {
            throw new NotFoundException(
                "field_not_found",
                "Field was not found.");
        }

        await tables.UpdateAsync(table, cancellationToken);
        return ToView(table);
    }

    private static void ValidateRuleRequest(
        FieldDefinition field,
        UpdateFieldRequest request)
    {
        if ((request.MinLength is not null || request.MaxLength is not null) &&
            field.Type is not FieldType.Text)
        {
            throw new RequestValidationException(
                "invalid_field_rules",
                "Text length rules can only be applied to text fields.");
        }

        if (field.Type is FieldType.Text)
        {
            ValidateTextLengthRules(
                request.ReplaceLimits ? request.MinLength : request.MinLength ?? field.MinLength,
                request.ReplaceLimits ? request.MaxLength : request.MaxLength ?? field.MaxLength);
            ValidateRequestedTextLengthLimit(request.MinLength, request.MaxLength);
        }

        if ((request.Min is not null || request.Max is not null) &&
            field.Type is not FieldType.Number)
        {
            throw new RequestValidationException(
                "invalid_field_rules",
                "Number range rules can only be applied to number fields.");
        }

        if (field.Type is FieldType.Number)
        {
            var min = request.ReplaceLimits ? request.Min : request.Min ?? field.NumberMin;
            var max = request.ReplaceLimits ? request.Max : request.Max ?? field.NumberMax;
            if (min is not null && max is not null && min > max)
            {
                throw new RequestValidationException(
                    "invalid_field_rules",
                    "Number minimum cannot exceed maximum.");
            }
        }


        if (request.Options is not null)
        {
            if (field.Type is not FieldType.SingleSelect)
            {
                throw new RequestValidationException(
                    "invalid_field_rules",
                    "Options can only be applied to single-select fields.");
            }

            if (request.Options.Count == 0 ||
                request.Options.Any(option =>
                    string.IsNullOrWhiteSpace(option.Value) ||
                    string.IsNullOrWhiteSpace(option.Label)) ||
                request.Options.Select(option => option.Value)
                    .Distinct(StringComparer.Ordinal).Count() !=
                    request.Options.Count)
            {
                throw new RequestValidationException(
                    "invalid_select_options",
                    "Select options must have unique, non-empty values.");
            }
        }

        if (request.Format is not null && field.Type is not FieldType.Text)
        {
            throw new RequestValidationException(
                "invalid_field_rules",
                "Text format can only be applied to text fields.");
        }
    }

    private static FieldDefinition CreateProposedField(
        FieldDefinition field,
        UpdateFieldRequest request) =>
        field.Type switch
        {
            FieldType.Text => FieldDefinition.CreateText(
                field.Id,
                field.FieldKey,
                request.Label ?? field.Label,
                request.Required ?? field.Required,
                request.ReplaceLimits ? request.MinLength : request.MinLength ?? field.MinLength,
                request.ReplaceLimits ? request.MaxLength : request.MaxLength ?? field.MaxLength,
                request.Format ?? field.TextFormat ?? TextFormat.Plain,
                field.Position,
                request.IsActive ?? field.IsActive),
            FieldType.Number => FieldDefinition.CreateNumber(
                field.Id,
                field.FieldKey,
                request.Label ?? field.Label,
                request.Required ?? field.Required,
                field.NumberMode ?? NumberMode.Decimal,
                request.ReplaceLimits ? request.Min : request.Min ?? field.NumberMin,
                request.ReplaceLimits ? request.Max : request.Max ?? field.NumberMax,
                field.Position,
                request.IsActive ?? field.IsActive),
            FieldType.Date => FieldDefinition.CreateDate(
                field.Id,
                field.FieldKey,
                request.Label ?? field.Label,
                request.Required ?? field.Required,
                field.Position,
                request.IsActive ?? field.IsActive),
            FieldType.SingleSelect => FieldDefinition.CreateSingleSelect(
                field.Id,
                field.FieldKey,
                request.Label ?? field.Label,
                request.Required ?? field.Required,
                request.Options ?? field.SelectOptions,
                field.Position,
                request.IsActive ?? field.IsActive),
            FieldType.Link => FieldDefinition.CreateLink(
                field.Id,
                field.FieldKey,
                request.Label ?? field.Label,
                request.Required ?? field.Required,
                field.LinkedTableId!.Value,
                field.Position,
                request.IsActive ?? field.IsActive,
                request.IsDetail ?? field.IsDetail),
            FieldType.Lookup => FieldDefinition.CreateLookup(
                field.Id,
                field.FieldKey,
                request.Label ?? field.Label,
                field.LookupSourceFieldId!.Value,
                field.LookupTargetFieldId!.Value,
                field.Position,
                request.IsActive ?? field.IsActive),
            FieldType.Formula => FieldDefinition.CreateFormula(
                field.Id,
                field.FieldKey,
                request.Label ?? field.Label,
                field.Expression,
                field.RollupLinkFieldId,
                field.RollupSourceFieldId,
                field.Position,
                request.IsActive ?? field.IsActive,
                field.Decimals,
                field.Rollup),
            _ => field,
        };

    public async Task<TableView> ReorderFieldsAsync(
        Guid tableId,
        ReorderFieldsRequest request,
        CancellationToken cancellationToken = default)
    {
        var table = await GetTableOrThrowAsync(tableId, cancellationToken);
        EnsureCurrentVersion(table, request.ExpectedVersion);

        var currentIds = table.Fields.Select(field => field.Id).ToHashSet();
        if (request.FieldIds.Count != currentIds.Count ||
            request.FieldIds.Distinct().Count() != request.FieldIds.Count ||
            request.FieldIds.Any(fieldId => !currentIds.Contains(fieldId)))
        {
            throw new RequestValidationException(
                "field_order_must_be_complete",
                "Field order must contain every field exactly once.");
        }

        table.ReorderFields(request.FieldIds, clock.UtcNow);
        await tables.UpdateAsync(table, cancellationToken);
        return ToView(table);
    }

    /// <summary>
    /// 刪除欄位。逐筆移除資料裡的鍵與刪除欄位定義在同一個交易：中途失敗（例如欄位定義更新時版本衝突、
    /// 某筆資料被簽核鎖定）就整個回復，不會出現「欄位還在、值卻被清掉」。
    /// </summary>
    public Task<TableView> DeleteFieldAsync(
        Guid tableId,
        Guid fieldId,
        int expectedVersion,
        CancellationToken cancellationToken = default) =>
        transaction.ExecuteAsync(token => DeleteFieldInTransactionAsync(tableId, fieldId, expectedVersion, token), cancellationToken);

    private async Task<TableView> DeleteFieldInTransactionAsync(
        Guid tableId,
        Guid fieldId,
        int expectedVersion,
        CancellationToken cancellationToken)
    {
        var table = await GetTableOrThrowAsync(tableId, cancellationToken);
        EnsureCurrentVersion(table, expectedVersion);
        var field = table.Fields.SingleOrDefault(candidate => candidate.Id == fieldId);
        if (field is null)
        {
            throw new NotFoundException(
                "field_not_found",
                "Field was not found.");
        }

        EnsureLinkNotUsedByLookup(table, field);
        await EnsureNotUsedByFormulaAsync(table, field, cancellationToken);

        var fieldKey = field.FieldKey;
        using var source = ChangeAmbient.Use(ChangeSources.Schema);
        // 先從每筆資料拿掉這個鍵，再刪欄位定義。若順序相反，驗證器會把留下的舊鍵當成 unknown_field。
        if (records is not null)
        {
            await foreach (var record in EnumerateRecordsAsync(tableId, cancellationToken))
            {
                if (!record.Data.TryGetProperty(fieldKey, out _))
                {
                    continue;
                }

                record.Update(
                    RemoveValue(record.Data, fieldKey),
                    table.SchemaVersion + 1,
                    clock.UtcNow);
                await records.UpdateAsync(record, cancellationToken);
            }
        }

        if (!table.RemoveField(fieldId, clock.UtcNow))
        {
            throw new NotFoundException(
                "field_not_found",
                "Field was not found.");
        }

        await tables.UpdateAsync(table, cancellationToken);
        return ToView(table);
    }

    private async Task<Table> GetTableOrThrowAsync(
        Guid tableId,
        CancellationToken cancellationToken)
    {
        var table = await tables.GetAsync(
            tenantContext.TenantId,
            tableId,
            cancellationToken);

        if (table is null || table.DeletedAt is not null)
        {
            throw new NotFoundException(
                "table_not_found",
                "Table was not found.");
        }

        return table;
    }

    private static void EnsureCurrentVersion(Table table, int expectedVersion)
    {
        if (table.Version != expectedVersion)
        {
            throw new ConflictException(
                "table_version_conflict",
                "The table was modified by another request.");
        }
    }

    internal static TableView ToView(Table table) =>
        new(
            table.Id,
            table.TenantId,
            table.Name,
            table.SchemaVersion,
            table.Version,
            table.CreatedAt,
            table.UpdatedAt,
            table.Fields
                .OrderBy(field => field.Position)
                .Select(field => new FieldView(
                    field.Id,
                    field.FieldKey,
                    field.Label,
                    field.Type,
                    field.Required,
                    field.Position,
                    field.IsActive,
                    field.MinLength,
                    field.MaxLength,
                    field.TextFormat,
                    field.NumberMode,
                    field.NumberMin,
                    field.NumberMax,
                    field.SelectOptions,
                    field.LinkedTableId,
                    field.LookupSourceFieldId,
                    field.LookupTargetFieldId,
                    field.Expression,
                    field.RollupLinkFieldId,
                    field.RollupSourceFieldId,
                    field.IsDetail,
                    field.Decimals,
                    field.Rollup))
                .ToArray(),
            table.DisplayFieldId,
            table.FormLayout,
            table.ApprovalEnabled,
            table.HiddenTotalFieldIds,
            table.SummaryFieldIds);

    /// <returns>驗證過的請求；統計明細表的設定換成整理過的版本。</returns>
    private async Task<AddFieldRequest> EnsureFormulaAsync(
        Table table,
        AddFieldRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Type is not FieldType.Formula)
        {
            return request;
        }

        if (!string.IsNullOrWhiteSpace(request.Expression))
        {
            FormulaExpression expression;
            try
            {
                expression = FormulaExpression.Parse(request.Expression);
            }
            catch (FormulaSyntaxException exception)
            {
                throw new RequestValidationException("invalid_formula", exception.Message);
            }

            if (expression.References.Contains(request.FieldKey, StringComparer.Ordinal))
            {
                throw new RequestValidationException(
                    "formula_cycle",
                    "A formula field cannot reference itself.");
            }

            foreach (var key in expression.References)
            {
                var referenced = table.Fields.SingleOrDefault(field =>
                    field.IsActive && field.FieldKey == key);
                if (referenced is null ||
                    referenced.Type is not (FieldType.Number or FieldType.Formula or FieldType.Lookup))
                {
                    throw new RequestValidationException(
                        "invalid_formula",
                        $"Formula expression references unknown field {key}.");
                }

                if (referenced.Type is FieldType.Lookup)
                {
                    await EnsureLookupReadsNumberAsync(table, referenced, cancellationToken);
                }
            }

            if (ExpressionCycle(table, request.FieldKey, expression.References))
            {
                throw new RequestValidationException(
                    "formula_cycle",
                    "Formula fields cannot reference each other in a cycle.");
            }

            return request;
        }

        if (request.RollupLinkFieldId is null || request.RollupSourceFieldId is null)
        {
            throw new RequestValidationException(
                "invalid_rollup",
                "A rollup field must identify the child link and the field to sum.");
        }

        var tenantTables = await tables.ListAsync(tenantContext.TenantId, cancellationToken);
        Table? childTable = null;
        FieldDefinition? link = null;
        foreach (var candidate in tenantTables)
        {
            var found = candidate.Fields.SingleOrDefault(field => field.Id == request.RollupLinkFieldId);
            if (found is null)
            {
                continue;
            }

            childTable = candidate;
            link = found;
            break;
        }

        var source = childTable?.Fields.SingleOrDefault(field => field.Id == request.RollupSourceFieldId);
        if (childTable is null ||
            link is null ||
            !link.IsActive ||
            link.Type is not FieldType.Link ||
            link.LinkedTableId != table.Id ||
            source is null ||
            !source.IsActive ||
            (source.Id != link.Id && source.Type is not (FieldType.Number or FieldType.Formula)))
        {
            // 來源就是 Link 本身代表 COUNT（數子表筆數）；其他情況是 SUM。
            throw new RequestValidationException(
                "invalid_rollup",
                "A rollup field must sum a number or formula, or count rows, on a child table that links here.");
        }

        return request.WithRollup(RollupRules.Validate(request.Rollup, childTable, tenantTables, link, source));
    }

    private async Task EnsureLookupReadsNumberAsync(
        Table table,
        FieldDefinition lookup,
        CancellationToken cancellationToken)
    {
        var source = table.Fields.SingleOrDefault(field => field.Id == lookup.LookupSourceFieldId);
        if (source?.LinkedTableId is not Guid linkedTableId)
        {
            throw new RequestValidationException(
                "invalid_formula",
                "Formula expression can only multiply a lookup of a number.");
        }

        var targetTable = await tables.GetAsync(
            tenantContext.TenantId,
            linkedTableId,
            cancellationToken);
        var target = targetTable?.Fields.SingleOrDefault(field => field.Id == lookup.LookupTargetFieldId);
        if (target is null || !target.IsActive || target.Type is not FieldType.Number)
        {
            throw new RequestValidationException(
                "invalid_formula",
                "Formula expression can only read a lookup of a number.");
        }
    }

    private static bool ExpressionCycle(
        Table table,
        string fieldKey,
        IReadOnlyList<string> references)
    {
        var graph = table.Fields
            .Where(field => field.IsActive && field.Type is FieldType.Formula && field.Expression is not null)
            .ToDictionary(
                field => field.FieldKey,
                field => FormulaExpression.Parse(field.Expression!).References.ToArray(),
                StringComparer.Ordinal);
        graph[fieldKey] = references.ToArray();
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);

        bool Walk(string key)
        {
            if (!graph.TryGetValue(key, out var next))
            {
                return false;
            }

            if (!visiting.Add(key))
            {
                return true;
            }

            if (!visited.Contains(key))
            {
                foreach (var child in next)
                {
                    if (Walk(child))
                    {
                        return true;
                    }
                }
            }

            visiting.Remove(key);
            visited.Add(key);
            return false;
        }

        return graph.Keys.Any(Walk);
    }

    private async Task EnsureNotUsedByFormulaAsync(
        Table table,
        FieldDefinition field,
        CancellationToken cancellationToken)
    {
        var labels = table.Fields
            .Where(candidate =>
                candidate.Type is FieldType.Formula &&
                candidate.Expression is not null &&
                FormulaExpression.Parse(candidate.Expression).References.Contains(
                    field.FieldKey,
                    StringComparer.Ordinal))
            .Select(candidate => candidate.Label)
            .ToArray();
        if (labels.Length > 0)
        {
            throw new ConflictException(
                "formula_source_in_use",
                $"Formula fields still use this field: {string.Join(", ", labels)}.");
        }

        var rollupLabels = (await tables.ListAsync(tenantContext.TenantId, cancellationToken))
            .SelectMany(candidate => candidate.Fields)
            .Where(candidate =>
                candidate.Type is FieldType.Formula &&
                (candidate.RollupLinkFieldId == field.Id || candidate.RollupSourceFieldId == field.Id ||
                 candidate.Rollup?.FieldIds.Contains(field.Id) == true))
            .Select(candidate => candidate.Label)
            .ToArray();
        if (rollupLabels.Length > 0)
        {
            throw new ConflictException(
                "rollup_source_in_use",
                $"Rollup fields still use this field: {string.Join(", ", rollupLabels)}.");
        }
    }

    private async Task BackfillFormulasAsync(Table table, CancellationToken cancellationToken)
    {
        await foreach (var record in EnumerateRecordsAsync(table.Id, cancellationToken))
        {
            var before = record.Data.Clone();
            var computed = await FormulaApplier.ApplyAsync(
                tables,
                records!,
                tenantContext.TenantId,
                table,
                record.Id,
                before,
                cancellationToken);
            if (JsonElement.DeepEquals(computed, before))
            {
                continue;
            }

            record.Update(computed, table.SchemaVersion, clock.UtcNow);
            await records!.UpdateAsync(record, cancellationToken);
            await FormulaApplier.RefreshParentsAsync(
                tables,
                records!,
                tenantContext.TenantId,
                table,
                before,
                computed,
                clock.UtcNow,
                cancellationToken);
        }
    }
}
