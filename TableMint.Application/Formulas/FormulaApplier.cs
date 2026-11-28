using System.Globalization;
using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.History;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;

namespace TableMint.Application.Formulas;

/// <summary>
/// 把公式與子表加總寫進 Record。計算放在 Application，不放進 Table。
/// </summary>
public static class FormulaApplier
{
    public const int SumPageSize = 500;

    public const int MaxRefreshDepth = 8;

    private static readonly AsyncLocal<bool> refreshSuspended = new();

    /// <summary>
    /// 暫停「更新母表」：範本一次建立大量範例資料時，每建一筆明細就重算一次母表太慢，
    /// 改由呼叫端在同一交易內建完後依序重算母表（<see cref="TableManagement.RecomputeAsync"/>）。
    /// </summary>
    public static IDisposable SuspendParentRefresh()
    {
        var previous = refreshSuspended.Value;
        refreshSuspended.Value = true;
        return new Resume(() => refreshSuspended.Value = previous);
    }

    private sealed class Resume(Action resume) : IDisposable
    {
        public void Dispose() => resume();
    }

    public static void RejectClientValues(Table table, JsonElement data)
    {
        var errors = ClientValueErrors(table, data);
        if (errors.Count > 0)
        {
            throw new RecordValidationException(errors);
        }
    }

    public static IReadOnlyList<ValidationError> ClientValueErrors(Table table, JsonElement data)
    {
        if (data.ValueKind is not JsonValueKind.Object)
        {
            return [];
        }

        var errors = new List<ValidationError>();
        foreach (var property in data.EnumerateObject())
        {
            var field = table.Fields.FirstOrDefault(candidate =>
                candidate.FieldKey == property.Name &&
                candidate.Type is FieldType.Formula);
            if (field is not null)
            {
                errors.Add(Readonly(field));
            }
        }

        return errors;
    }

    public static async Task<JsonElement> ApplyAsync(
        ITableRepository tables,
        IRecordRepository records,
        Guid tenantId,
        Table table,
        Guid recordId,
        JsonElement data,
        CancellationToken cancellationToken)
    {
        var values = ToDictionary(data);
        var formulas = table.Fields
            .Where(field => field.IsActive && field.Type is FieldType.Formula)
            .ToArray();
        foreach (var formula in formulas)
        {
            values.Remove(formula.FieldKey);
        }

        var tenantTables = await tables.ListAsync(tenantId, cancellationToken);
        foreach (var formula in formulas.Where(field => field.RollupLinkFieldId is not null))
        {
            var total = await RollupAsync(
                records,
                tenantId,
                tenantTables,
                table.Id,
                recordId,
                formula,
                cancellationToken);
            values[formula.FieldKey] = total is decimal value
                ? NumberElement(RoundTo(formula, value))
                : JsonSerializer.SerializeToElement<decimal?>(null);
        }

        var lookupNumbers = await LookupNumbersAsync(
            tables,
            records,
            tenantId,
            table,
            recordId,
            JsonSerializer.SerializeToElement(values),
            cancellationToken);

        var ordered = OrderExpressions(formulas.Where(field => field.Expression is not null).ToArray());
        foreach (var formula in ordered)
        {
            var expression = FormulaExpression.Parse(formula.Expression!);
            var result = expression.Evaluate(
                key => Resolve(table, values, lookupNumbers, key),
                out FormulaFailure failure);
            if (failure is not FormulaFailure.None)
            {
                throw new RecordValidationException([FailureError(formula, failure)]);
            }

            values[formula.FieldKey] = result is null
                ? JsonSerializer.SerializeToElement<decimal?>(null)
                : NumberElement(RoundTo(formula, result.Value));
        }

        return JsonSerializer.SerializeToElement(values);
    }

    /// <summary>
    /// 用與寫入相同的取值規則（含帶入欄位）計算一個尚未存檔的運算式，並回傳 <paramref name="inputKeys"/> 各欄的值，
    /// 讓設計畫面列出「代入了什麼」。<paramref name="expression"/> 為 null 時只讀值不計算。
    /// </summary>
    public static async Task<(decimal? Value, FormulaFailure Failure, IReadOnlyDictionary<string, decimal?> Inputs)> PreviewAsync(
        ITableRepository tables,
        IRecordRepository records,
        Guid tenantId,
        Table table,
        Guid recordId,
        JsonElement data,
        FormulaExpression? expression,
        IReadOnlyCollection<string> inputKeys,
        CancellationToken cancellationToken)
    {
        var values = ToDictionary(data);
        var lookupNumbers = await LookupNumbersAsync(tables, records, tenantId, table, recordId, data, cancellationToken);
        var inputs = inputKeys.ToDictionary(
            key => key,
            key => Resolve(table, values, lookupNumbers, key),
            StringComparer.Ordinal);
        if (expression is null)
        {
            return (null, FormulaFailure.None, inputs);
        }

        var value = expression.Evaluate(key => Resolve(table, values, lookupNumbers, key), out FormulaFailure failure);
        return (value, failure, inputs);
    }

    public static async Task RefreshParentsAsync(
        ITableRepository tables,
        IRecordRepository records,
        Guid tenantId,
        Table childTable,
        JsonElement? before,
        JsonElement? after,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken,
        int depth = 0,
        Guid? recordId = null)
    {
        using var source = ChangeAmbient.Use(ChangeSources.Formula);
        if (depth >= MaxRefreshDepth || refreshSuspended.Value)
        {
            return;
        }

        var tenantTables = await tables.ListAsync(tenantId, cancellationToken);
        var targets = new List<(Guid TableId, Guid RecordId)>();
        foreach (var parent in tenantTables)
        {
            foreach (var formula in parent.Fields.Where(field =>
                         field.IsActive &&
                         field.Type is FieldType.Formula &&
                         field.RollupLinkFieldId is not null))
            {
                var link = childTable.Fields.SingleOrDefault(field =>
                    field.Id == formula.RollupLinkFieldId);
                if (link is null)
                {
                    continue;
                }

                foreach (var linkedId in new[] { ReadLink(before, link.FieldKey), ReadLink(after, link.FieldKey) })
                {
                    if (linkedId is Guid id &&
                        targets.All(target => target.TableId != parent.Id || target.RecordId != id))
                    {
                        targets.Add((parent.Id, id));
                    }
                }
            }
        }

        // 統計條件用到帶入欄時（例如出貨明細的「出貨狀態」帶自出貨單），改出貨單會改變統計結果，
        // 但連到它的明細本身沒有變，所以要從那些明細找到它們的母表一起重算。新增的資料還沒有明細連到它。
        if (recordId is Guid changedId && before is not null)
        {
            await AddLookupRollupTargetsAsync(records, tenantId, tenantTables, childTable, changedId, targets, cancellationToken);
        }

        foreach (var (tableId, targetId) in targets)
        {
            await RewriteParentAsync(
                tables,
                records,
                tenantId,
                tableId,
                targetId,
                updatedAt,
                cancellationToken,
                depth);
        }
    }

    private static async Task AddLookupRollupTargetsAsync(
        IRecordRepository records,
        Guid tenantId,
        IReadOnlyList<Table> tenantTables,
        Table changedTable,
        Guid changedId,
        List<(Guid TableId, Guid RecordId)> targets,
        CancellationToken cancellationToken)
    {
        foreach (var parent in tenantTables)
        {
            foreach (var formula in parent.Fields.Where(field =>
                         field.IsActive &&
                         field.Type is FieldType.Formula &&
                         field.RollupLinkFieldId is not null &&
                         field.Rollup is not null))
            {
                var child = tenantTables.FirstOrDefault(table => table.Fields.Any(field => field.Id == formula.RollupLinkFieldId));
                var rollupLink = child?.Fields.Single(field => field.Id == formula.RollupLinkFieldId);
                if (child is null || rollupLink is null)
                {
                    continue;
                }

                foreach (var via in RollupRules.LookupLinks(child, formula.Rollup!).Where(link => link.LinkedTableId == changedTable.Id))
                {
                    var filter = JsonSerializer.SerializeToElement(changedId.ToString("D"));
                    for (var page = 1; ; page++)
                    {
                        var batch = await records.QueryAsync(
                            tenantId,
                            child.Id,
                            new RecordQuery(page, SumPageSize, RecordSortBy.CreatedAt, SortDirection.Ascending, via.FieldKey, filter),
                            cancellationToken);
                        foreach (var item in batch.Items)
                        {
                            if (ReadLink(item.Data, rollupLink.FieldKey) is Guid id &&
                                targets.All(target => target.TableId != parent.Id || target.RecordId != id))
                            {
                                targets.Add((parent.Id, id));
                            }
                        }

                        if (batch.Items.Count < SumPageSize)
                        {
                            break;
                        }
                    }
                }
            }
        }
    }

    private static async Task RewriteParentAsync(
        ITableRepository tables,
        IRecordRepository records,
        Guid tenantId,
        Guid tableId,
        Guid recordId,
        DateTimeOffset updatedAt,
        CancellationToken cancellationToken,
        int depth)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var parentTable = await tables.GetAsync(tenantId, tableId, cancellationToken);
            var parent = parentTable is null
                ? null
                : await records.GetAsync(tenantId, tableId, recordId, cancellationToken);
            if (parentTable is null || parent is null || parent.DeletedAt is not null)
            {
                return;
            }

            var before = parent.Data.Clone();
            var computed = await ApplyAsync(
                tables,
                records,
                tenantId,
                parentTable,
                parent.Id,
                before,
                cancellationToken);
            if (JsonElement.DeepEquals(computed, before))
            {
                return;
            }

            parent.Update(computed, parentTable.SchemaVersion, updatedAt);
            try
            {
                await records.UpdateAsync(parent, cancellationToken);
                await RefreshParentsAsync(
                    tables,
                    records,
                    tenantId,
                    parentTable,
                    before,
                    computed,
                    updatedAt,
                    cancellationToken,
                    depth + 1,
                    parent.Id);
                return;
            }
            catch (ConflictException) when (attempt < 2)
            {
            }
        }
    }

    /// <summary>
    /// 統計明細表：加總（來源是連結本身時為筆數）或平均；有條件或期間時只算符合的明細。
    /// 平均沒有符合的明細時是空白，加總與筆數是 0。
    /// </summary>
    private static async Task<decimal?> RollupAsync(
        IRecordRepository records,
        Guid tenantId,
        IReadOnlyList<Table> tenantTables,
        Guid parentTableId,
        Guid parentRecordId,
        FieldDefinition formula,
        CancellationToken cancellationToken)
    {
        Table? childTable = null;
        FieldDefinition? link = null;
        foreach (var candidate in tenantTables)
        {
            var found = candidate.Fields.SingleOrDefault(field => field.Id == formula.RollupLinkFieldId);
            if (found is null)
            {
                continue;
            }

            childTable = candidate;
            link = found;
            break;
        }

        var source = childTable?.Fields.SingleOrDefault(field => field.Id == formula.RollupSourceFieldId);
        if (childTable is null ||
            link is null ||
            !link.IsActive ||
            link.Type is not FieldType.Link ||
            link.LinkedTableId != parentTableId ||
            source is null ||
            !source.IsActive)
        {
            return formula.Rollup?.Function == RollupOptions.Average ? null : 0;
        }

        var today = FormRules.Today(DateTimeOffset.UtcNow);
        var filter = JsonSerializer.SerializeToElement(parentRecordId.ToString("D"));
        decimal total = 0;
        var counted = 0;
        for (var page = 1; ; page++)
        {
            var batch = await records.QueryAsync(
                tenantId,
                childTable.Id,
                new RecordQuery(
                    page,
                    SumPageSize,
                    RecordSortBy.CreatedAt,
                    SortDirection.Ascending,
                    link.FieldKey,
                    filter),
                cancellationToken);
            var items = formula.Rollup is { } options
                ? await RollupRules.FilterAsync(records, tenantId, tenantTables, childTable, options, batch.Items, today, cancellationToken)
                : batch.Items;
            foreach (var child in items)
            {
                if (source.Id == link.Id)
                {
                    total += 1;
                }
                else if (TryReadDecimal(child.Data, source.FieldKey, out var number))
                {
                    total += number;
                    counted++;
                }
            }

            if (batch.Items.Count < SumPageSize)
            {
                return formula.Rollup?.Function == RollupOptions.Average
                    ? counted == 0 ? null : total / counted
                    : total;
            }
        }
    }

    private static async Task<Dictionary<string, decimal?>> LookupNumbersAsync(
        ITableRepository tables,
        IRecordRepository records,
        Guid tenantId,
        Table table,
        Guid recordId,
        JsonElement data,
        CancellationToken cancellationToken)
    {
        var probe = Record.Create(
            recordId,
            tenantId,
            table.Id,
            data,
            table.SchemaVersion,
            DateTimeOffset.UnixEpoch);
        var lookedUp = await LookupReader.ReadAsync(
            tables,
            records,
            tenantId,
            table,
            [probe],
            cancellationToken);
        var numbers = new Dictionary<string, decimal?>(StringComparer.Ordinal);
        if (!lookedUp.TryGetValue(recordId, out var values))
        {
            return numbers;
        }

        foreach (var (key, text) in values)
        {
            numbers[key] = decimal.TryParse(
                text,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var number)
                ? number
                : null;
        }

        return numbers;
    }

    private static decimal? Resolve(
        Table table,
        Dictionary<string, JsonElement> values,
        IReadOnlyDictionary<string, decimal?> lookupNumbers,
        string fieldKey)
    {
        var field = table.Fields.SingleOrDefault(candidate =>
            candidate.IsActive && candidate.FieldKey == fieldKey);
        if (field is null)
        {
            return null;
        }

        if (field.Type is FieldType.Lookup)
        {
            return lookupNumbers.TryGetValue(fieldKey, out var lookedUp) ? lookedUp : null;
        }

        return values.TryGetValue(fieldKey, out var stored) &&
            TryReadDecimal(stored, out var number)
            ? number
            : null;
    }

    private static FieldDefinition[] OrderExpressions(IReadOnlyList<FieldDefinition> formulas)
    {
        var byKey = formulas.ToDictionary(field => field.FieldKey, StringComparer.Ordinal);
        var pending = formulas.ToDictionary(
            field => field.FieldKey,
            field => FormulaExpression.Parse(field.Expression!).References
                .Where(byKey.ContainsKey)
                .ToArray(),
            StringComparer.Ordinal);
        var ordered = new List<FieldDefinition>(formulas.Count);
        while (pending.Count > 0)
        {
            var ready = pending
                .Where(item => item.Value.All(key => ordered.Any(field => field.FieldKey == key)))
                .Select(item => item.Key)
                .ToArray();
            if (ready.Length == 0)
            {
                throw new RecordValidationException(
                [
                    new ValidationError(
                        null,
                        pending.Keys.First(),
                        pending.Keys.First(),
                        "formula_cycle",
                        "Formula fields cannot reference each other in a cycle."),
                ]);
            }

            foreach (var key in ready)
            {
                ordered.Add(byKey[key]);
                pending.Remove(key);
            }
        }

        return ordered.ToArray();
    }

    private static Dictionary<string, JsonElement> ToDictionary(JsonElement data)
    {
        if (data.ValueKind is not JsonValueKind.Object)
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }

        return data.EnumerateObject().ToDictionary(
            property => property.Name,
            property => property.Value.Clone(),
            StringComparer.Ordinal);
    }

    private static Guid? ReadLink(JsonElement? data, string fieldKey)
    {
        if (data is not { ValueKind: JsonValueKind.Object } element ||
            !element.TryGetProperty(fieldKey, out var value) ||
            value.ValueKind is not JsonValueKind.String ||
            !Guid.TryParse(value.GetString(), out var recordId))
        {
            return null;
        }

        return recordId;
    }

    private static bool TryReadDecimal(JsonElement data, string fieldKey, out decimal number)
    {
        number = 0;
        return data.ValueKind is JsonValueKind.Object &&
            data.TryGetProperty(fieldKey, out var value) &&
            TryReadDecimal(value, out number);
    }

    private static bool TryReadDecimal(JsonElement value, out decimal number)
    {
        number = 0;
        return value.ValueKind is JsonValueKind.Number && value.TryGetDecimal(out number);
    }

    /// <summary>欄位設了小數位數時四捨五入（遠離零，與 ROUND 相同），存入的就是畫面看到的數字。</summary>
    public static decimal RoundTo(FieldDefinition formula, decimal value) =>
        formula.Decimals is int decimals ? Math.Round(value, decimals, MidpointRounding.AwayFromZero) : value;

    private static JsonElement NumberElement(decimal value) =>
        value == decimal.Truncate(value) && value is >= long.MinValue and <= long.MaxValue
            ? JsonSerializer.SerializeToElement(decimal.ToInt64(value))
            : JsonSerializer.SerializeToElement(value);

    public static ValidationError FailureError(FieldDefinition formula, FormulaFailure failure) =>
        failure is FormulaFailure.DivideByZero
            ? new(formula.Id, formula.FieldKey, formula.Label, "formula_divide_by_zero", $"{formula.Label} divides by zero.")
            : new(formula.Id, formula.FieldKey, formula.Label, "formula_overflow", $"{formula.Label} is too large to calculate.");

    private static ValidationError Readonly(FieldDefinition field) =>
        new(
            field.Id,
            field.FieldKey,
            field.Label,
            "formula_readonly",
            $"{field.Label} is calculated and cannot be set.");
}
