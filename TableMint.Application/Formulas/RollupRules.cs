using System.Globalization;
using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Application.Formulas;

/// <summary>
/// 統計明細表的條件與期間：存檔時驗證（形狀同檢視篩選），計算時逐筆比對明細。
/// 條件欄位可以是明細表的帶入欄（例如出貨明細的「出貨狀態」帶自出貨單），比對的是來源欄位的原始值（單選比選項值）。
/// </summary>
public static class RollupRules
{
    /// <summary>驗證並整理統計設定；沒有任何進階設定時回傳 null（以舊的加總／筆數保存）。</summary>
    public static RollupOptions? Validate(
        RollupOptions? options,
        Table child,
        IReadOnlyList<Table> tenantTables,
        FieldDefinition link,
        FieldDefinition source)
    {
        if (options is null)
        {
            return null;
        }

        var function = options.Function;
        if (function is not (RollupOptions.Sum or RollupOptions.Average))
        {
            throw Invalid("Rollup function must be sum or avg.");
        }

        if (function == RollupOptions.Average && source.Id == link.Id)
        {
            throw Invalid("Average needs a number field, not the row count.");
        }

        var filters = options.Filters;
        if (filters.Count > RollupOptions.MaxFilters)
        {
            throw Invalid($"At most {RollupOptions.MaxFilters} rollup conditions are supported.");
        }

        var normalized = new List<RollupCondition>();
        foreach (var filter in filters)
        {
            if (filter is null)
            {
                throw Invalid("Rollup condition cannot be null.");
            }

            var target = Resolve(child, tenantTables, filter.FieldId)
                ?? throw Invalid("Rollup condition field must be an active field of the child table.");
            if (filter.CompareFieldId is Guid compareId)
            {
                // 兩個數字欄互相比（例如數量 > 帶入的商品現有庫存），同一列的兩個值都要有。
                var other = Resolve(child, tenantTables, compareId)
                    ?? throw Invalid("Rollup comparison field must be an active field of the child table.");
                if (!Numeric(target) || !Numeric(other) || compareId == filter.FieldId)
                    throw Invalid("A rollup comparison needs two different number fields.");
                if (filter.Operator is not ("eq" or "ne" or "gt" or "gte" or "lt" or "lte") || filter.Value is { ValueKind: not JsonValueKind.Null })
                    throw Invalid("A rollup comparison uses eq, ne, gt, gte, lt or lte without a value.");
                normalized.Add(filter with { Value = null });
                continue;
            }

            normalized.Add(filter with { Value = ValidateValue(target, filter.Operator, filter.Value) });
        }

        if ((options.PeriodFieldId is null) != (options.PeriodDays is null))
        {
            throw Invalid("A rollup period needs both a date field and a number of days.");
        }

        if (options.PeriodDays is int days)
        {
            if (days is < 1 or > RollupOptions.MaxPeriodDays)
            {
                throw Invalid($"Rollup period must be between 1 and {RollupOptions.MaxPeriodDays} days.");
            }

            var period = Resolve(child, tenantTables, options.PeriodFieldId!.Value);
            if (period?.Type is not FieldType.Date)
            {
                throw Invalid("Rollup period must use a date field of the child table.");
            }
        }

        var result = new RollupOptions(function, normalized, options.PeriodFieldId, options.PeriodDays);
        return result.IsPlain ? null : result;
    }

    /// <summary>條件與期間用到的帶入欄所經過的明細表連結（改連到的那筆時，統計要重算）。</summary>
    public static IEnumerable<FieldDefinition> LookupLinks(Table child, RollupOptions options) =>
        options.FieldIds
            .Select(id => child.Fields.SingleOrDefault(field => field.Id == id && field.IsActive && field.Type is FieldType.Lookup))
            .Where(field => field is not null)
            .Select(field => child.Fields.SingleOrDefault(candidate =>
                candidate.Id == field!.LookupSourceFieldId && candidate.IsActive && candidate.Type is FieldType.Link))
            .Where(field => field is not null)
            .Select(field => field!)
            .DistinctBy(field => field.Id);

    /// <summary>
    /// 依設定挑出要統計的明細。帶入欄的值一次讀出整批連到的資料，不逐筆查詢。
    /// 期間是「今天往前 N 天內」：含今天，不含未來。
    /// </summary>
    public static async Task<IReadOnlyList<Record>> FilterAsync(
        IRecordRepository records,
        Guid tenantId,
        IReadOnlyList<Table> tenantTables,
        Table child,
        RollupOptions options,
        IReadOnlyList<Record> items,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0 || (options.Filters.Count == 0 && options.PeriodDays is null))
        {
            return items;
        }

        var resolved = options.Filters
            .Select(filter => (Filter: filter, Target: Resolve(child, tenantTables, filter.FieldId),
                Other: filter.CompareFieldId is Guid compareId ? Resolve(child, tenantTables, compareId) : null))
            .ToArray();
        var period = options.PeriodFieldId is Guid periodId ? Resolve(child, tenantTables, periodId) : null;
        var targets = resolved.SelectMany(item => new[] { item.Target, item.Other }).Append(period).Where(target => target?.Via is not null).ToArray();
        var linked = new Dictionary<(Guid TableId, Guid RecordId), Record>();
        foreach (var group in targets.GroupBy(target => target!.Via!.Id))
        {
            var target = group.First()!;
            var ids = items
                .Select(item => ReadId(item.Data, target.Via!.FieldKey))
                .Where(id => id is not null)
                .Select(id => id!.Value)
                .Distinct()
                .Where(id => !linked.ContainsKey((target.TableId, id)))
                .ToArray();
            foreach (var chunk in ids.Chunk(RecordManagement.MaxIdsPerQuery))
            {
                var page = await records.QueryAsync(
                    tenantId,
                    target.TableId,
                    new RecordQuery(Page: 1, PageSize: chunk.Length, Ids: chunk),
                    cancellationToken);
                foreach (var record in page.Items)
                {
                    linked[(target.TableId, record.Id)] = record;
                }
            }
        }

        var todayText = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var fromText = options.PeriodDays is int days
            ? today.AddDays(1 - days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;
        return items.Where(item =>
        {
            foreach (var (filter, target, other) in resolved)
            {
                if (filter.CompareFieldId is not null)
                {
                    // 兩個數字欄互相比：任一邊沒有數字就不算。
                    if (target?.Read(item, linked) is not { ValueKind: JsonValueKind.Number } left || other?.Read(item, linked) is not { ValueKind: JsonValueKind.Number } right ||
                        !left.TryGetDecimal(out var a) || !right.TryGetDecimal(out var b) || !Compare(a.CompareTo(b), filter.Operator))
                    {
                        return false;
                    }

                    continue;
                }

                if (!Matches(target is null ? null : target.Read(item, linked), target, filter, todayText))
                {
                    return false;
                }
            }

            if (fromText is not null)
            {
                var date = period?.Read(item, linked);
                if (date is not { ValueKind: JsonValueKind.String } value ||
                    string.CompareOrdinal(value.GetString(), fromText) < 0 ||
                    string.CompareOrdinal(value.GetString(), todayText) > 0)
                {
                    return false;
                }
            }

            return true;
        }).ToArray();
    }

    /// <summary>條件比對，與檢視篩選的 SQL 同義：空值除了「空白」以外都不成立。</summary>
    private static bool Matches(JsonElement? value, Target? target, RollupCondition filter, string todayText)
    {
        var numeric = target?.Type is FieldType.Number or FieldType.Formula;
        var present = value is { } element && element.ValueKind switch
        {
            JsonValueKind.Number => true,
            JsonValueKind.String => numeric ? false : element.GetString() != "",
            _ => false,
        };
        if (filter.Operator is "empty" or "notEmpty")
        {
            return filter.Operator == "empty" ? !present : present;
        }

        if (!present || target is null || filter.Value is not { } expected)
        {
            return false;
        }

        if (numeric)
        {
            if (!value!.Value.TryGetDecimal(out var number) || !expected.TryGetDecimal(out var limit))
            {
                return false;
            }

            return Compare(number.CompareTo(limit), filter.Operator);
        }

        if (value!.Value.ValueKind is not JsonValueKind.String)
        {
            return false;
        }

        var text = value.Value.GetString()!;
        var wanted = expected.GetString()!;
        if (target.Type is FieldType.Date && wanted == ViewQueryRules.TodayValue)
        {
            wanted = todayText;
        }

        return filter.Operator == "contains"
            ? text.Contains(wanted, StringComparison.OrdinalIgnoreCase)
            : Compare(string.CompareOrdinal(text, wanted), filter.Operator);
    }

    private static bool Numeric(Target target) => target.Type is FieldType.Number or FieldType.Formula;

    private static bool Compare(int order, string op) => op switch
    {
        "eq" => order == 0,
        "ne" => order != 0,
        "gt" => order > 0,
        "gte" => order >= 0,
        "lt" => order < 0,
        "lte" => order <= 0,
        _ => false,
    };

    private static JsonElement? ValidateValue(Target target, string? op, JsonElement? value)
    {
        var numeric = target.Type is FieldType.Number or FieldType.Formula;
        if (op is "empty" or "notEmpty")
        {
            if (value is { ValueKind: not JsonValueKind.Null })
            {
                throw Invalid("Empty checks do not accept a value.");
            }

            return null;
        }

        if (op is not ("eq" or "ne") &&
            !(op is "gt" or "gte" or "lt" or "lte" && (numeric || target.Type is FieldType.Date)) &&
            !(op == "contains" && target.Type is FieldType.Text))
        {
            throw Invalid("Operator is not supported for this field type.");
        }

        if (numeric)
        {
            if (value is not { ValueKind: JsonValueKind.Number } number || !number.TryGetDecimal(out _))
            {
                throw Invalid("Expected a JSON number.");
            }

            return number.Clone();
        }

        if (value is not { ValueKind: JsonValueKind.String } element || element.GetString()!.Length > 500)
        {
            throw Invalid("Expected text of at most 500 characters.");
        }

        var text = element.GetString()!;
        if (target.Type is FieldType.Date && text != ViewQueryRules.TodayValue &&
            !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw Invalid("Expected an ISO date.");
        }

        if (target.Type is FieldType.Link)
        {
            if (!Guid.TryParse(text, out var id))
            {
                throw Invalid("Expected a record id.");
            }

            return JsonSerializer.SerializeToElement(id.ToString("D"));
        }

        if (target.Type is FieldType.SingleSelect && !target.Field.SelectOptions.Any(option => option.Value == text))
        {
            throw Invalid("Unknown option value.");
        }

        return element.Clone();
    }

    /// <summary>
    /// 條件欄位實際比對的值：明細表自己的欄位，或帶入欄所讀的連到那筆的欄位。
    /// </summary>
    private sealed record Target(FieldDefinition Field, FieldDefinition? Via, Guid TableId)
    {
        public FieldType Type => Field.Type;

        public JsonElement? Read(Record item, IReadOnlyDictionary<(Guid, Guid), Record> linked)
        {
            if (Via is null)
            {
                return item.Data.ValueKind is JsonValueKind.Object && item.Data.TryGetProperty(Field.FieldKey, out var own)
                    ? own
                    : null;
            }

            return ReadId(item.Data, Via.FieldKey) is Guid id &&
                linked.TryGetValue((TableId, id), out var record) &&
                record.Data.ValueKind is JsonValueKind.Object &&
                record.Data.TryGetProperty(Field.FieldKey, out var value)
                ? value
                : null;
        }
    }

    private static Target? Resolve(Table child, IReadOnlyList<Table> tenantTables, Guid fieldId)
    {
        var field = child.Fields.SingleOrDefault(candidate => candidate.Id == fieldId && candidate.IsActive);
        if (field is null)
        {
            return null;
        }

        if (field.Type is not FieldType.Lookup)
        {
            return new Target(field, null, child.Id);
        }

        var via = child.Fields.SingleOrDefault(candidate =>
            candidate.Id == field.LookupSourceFieldId && candidate.IsActive && candidate.Type is FieldType.Link);
        var table = tenantTables.SingleOrDefault(candidate => candidate.Id == via?.LinkedTableId);
        var target = table?.Fields.SingleOrDefault(candidate =>
            candidate.Id == field.LookupTargetFieldId &&
            candidate.IsActive &&
            candidate.Type is FieldType.Text or FieldType.Number or FieldType.Date or FieldType.SingleSelect or FieldType.Formula);
        return target is null ? null : new Target(target, via, table!.Id);
    }

    private static Guid? ReadId(JsonElement data, string fieldKey) =>
        data.ValueKind is JsonValueKind.Object &&
        data.TryGetProperty(fieldKey, out var value) &&
        value.ValueKind is JsonValueKind.String &&
        Guid.TryParse(value.GetString(), out var id)
            ? id
            : null;

    private static RequestValidationException Invalid(string message) => new("invalid_rollup", message);
}
