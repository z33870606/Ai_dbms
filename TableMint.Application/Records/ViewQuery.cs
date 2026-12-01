using System.Globalization;
using System.Text.Json;
using TableMint.Application.Errors;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

public sealed record ViewFilter(Guid FieldId, string Operator, JsonElement? Value = null);
public sealed record ViewSort(Guid FieldId, string Direction = "asc");
public sealed record ViewFormat(Guid FieldId, string Operator, decimal Threshold);
/// <param name="ApprovalStates">只看這些簽核狀態（draft／pending／approved／rejected）；沒填就不限。</param>
/// <param name="NewestFirst">排序條件之後（或沒有排序時）依建立時間新到舊；預設舊到新。例如頁面上的「最近出貨」。</param>
public sealed record ViewDefinition(IReadOnlyList<ViewFilter>? Filters = null,
    IReadOnlyList<ViewSort>? Sorts = null, IReadOnlyList<Guid>? VisibleFieldIds = null,
    IReadOnlyList<ViewFormat>? Formats = null, IReadOnlyList<string>? ApprovalStates = null,
    string? Search = null, bool? NewestFirst = null);
public sealed record ViewQueryRequest(ViewDefinition? Definition, int Page = 1, int PageSize = 50);
public sealed record QueryFilter(string Key, FieldType Type, string Operator, object? Value);
public sealed record QuerySort(string Key, FieldType Type, string Direction);
public sealed record ValidatedQuery(IReadOnlyList<QueryFilter> Filters, IReadOnlyList<QuerySort> Sorts, IReadOnlyList<string>? ApprovalStates = null,
    QuerySearch? Search = null, bool NewestFirst = false);
/// <summary>工具列搜尋：文字、數字、日期、計算欄以文字包含比對；單選比對選項名稱（換成選項值）。任一欄符合即可。</summary>
public sealed record QuerySearch(string Text, IReadOnlyList<string> TextKeys, IReadOnlyList<QuerySelectMatch> Selects);
public sealed record QuerySelectMatch(string Key, IReadOnlyList<string> Values);

public static class ViewQueryRules
{
    /// <summary>日期篩選值「今天」（台灣時間），查詢時才換成日期。</summary>
    public const string TodayValue = "today";
    /// <summary>日期篩選值「本月 1 日」（台灣時間），查詢時才換成日期；例如「出貨日期 ≥ 本月 1 日」＝本月。</summary>
    public const string MonthStartValue = "monthStart";

    public static ValidatedQuery Validate(Table table, ViewDefinition? definition)
    {
        if (definition is null) throw Invalid("Query definition is required.");
        var filters = definition.Filters ?? [];
        if (definition.Formats is { } formats)
        {
            if (formats.Count > 20) throw Invalid("At most 20 formats are supported.");
            foreach (var format in formats)
                if (format is null || format.Operator is not ("lt" or "gt") || Field(table, format.FieldId).Type is not (FieldType.Number or FieldType.Formula))
                    throw Invalid("Formats require a numeric field and lt or gt.");
        }
        var sorts = definition.Sorts ?? [];
        if (filters.Count > 20 || sorts.Count > 10) throw Invalid("At most 20 filters and 10 sorts are supported.");
        if (definition.VisibleFieldIds is { } visible &&
            (visible.Count == 0 || visible.Distinct().Count() != visible.Count || visible.Any(id => !table.Fields.Any(f => f.Id == id && f.IsActive))))
            throw Invalid("Visible fields must be distinct active fields of this table.");
        var parsed = new List<QueryFilter>();
        foreach (var filter in filters)
        {
            if (filter is null) throw Invalid("Filter cannot be null.");
            var field = Field(table, filter.FieldId);
            var op = filter.Operator;
            var numeric = field.Type is FieldType.Number or FieldType.Formula;
            if (op is "empty" or "notEmpty")
            {
                if (filter.Value is { ValueKind: not JsonValueKind.Null }) throw Invalid("Empty checks do not accept a value.");
                parsed.Add(new(field.FieldKey, field.Type, op, null));
                continue;
            }
            if (op is not ("eq" or "ne") && !(op is "gt" or "gte" or "lt" or "lte" && (numeric || field.Type == FieldType.Date)) &&
                !(op == "contains" && field.Type == FieldType.Text)) throw Invalid("Operator is not supported for this field type.");
            var value = filter.Value;
            object normalized;
            if (numeric)
            {
                if (value is not { ValueKind: JsonValueKind.Number } || !value.Value.TryGetDecimal(out var number)) throw Invalid("Expected a JSON number.");
                normalized = number;
            }
            else
            {
                if (value is not { ValueKind: JsonValueKind.String } || value.Value.GetString()!.Length > 500) throw Invalid("Expected text of at most 500 characters.");
                var text = value.Value.GetString()!;
                // 日期條件可存「today」：每次查詢時換成台灣時間的今天，頁面上的「今天的出貨單」才會每天自動換。
                if (field.Type == FieldType.Date && text == TodayValue) text = FormRules.Today(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                // 「本月 1 日」，或往前 N 個月的 1 日（monthStart-5＝近 6 個月，頁面的趨勢圖）。
                if (field.Type == FieldType.Date && MonthsBack(text) is int back)
                {
                    var today = FormRules.Today(DateTimeOffset.UtcNow);
                    text = new DateOnly(today.Year, today.Month, 1).AddMonths(-back).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
                if (field.Type == FieldType.Date && !DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw Invalid("Expected an ISO date.");
                if (field.Type == FieldType.Link)
                {
                    if (!Guid.TryParse(text, out var id)) throw Invalid("Expected a record id.");
                    text = id.ToString("D");
                }
                if (field.Type == FieldType.SingleSelect && !field.SelectOptions.Any(o => o.Value == text)) throw Invalid("Unknown option value.");
                normalized = text;
            }
            parsed.Add(new(field.FieldKey, field.Type, op, normalized));
        }
        var ordered = new List<QuerySort>();
        var ids = new HashSet<Guid>();
        foreach (var sort in sorts)
        {
            if (sort is null || sort.Direction is not ("asc" or "desc") || !ids.Add(sort.FieldId)) throw Invalid("Invalid or duplicate sort.");
            var field = Field(table, sort.FieldId);
            ordered.Add(new(field.FieldKey, field.Type, sort.Direction));
        }
        var states = definition.ApprovalStates;
        if (states is { Count: > 0 } && (states.Count > 4 || states.Distinct().Count() != states.Count || states.Any(s => s is not ("draft" or "pending" or "approved" or "rejected"))))
            throw Invalid("Approval states must be distinct values of draft, pending, approved or rejected.");
        return new(parsed, ordered, states is { Count: > 0 } ? states.ToArray() : null, ParseSearch(table, definition.Search), definition.NewestFirst == true);
    }

    public const int MaxSearchLength = 200;

    private static QuerySearch? ParseSearch(Table table, string? search)
    {
        var text = search?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > MaxSearchLength) throw Invalid($"Search text must contain at most {MaxSearchLength} characters.");
        var active = table.Fields.Where(f => f.IsActive).ToArray();
        var keys = active.Where(f => f.Type is FieldType.Text or FieldType.Number or FieldType.Formula or FieldType.Date).Select(f => f.FieldKey).ToArray();
        var selects = active.Where(f => f.Type is FieldType.SingleSelect)
            .Select(f => new QuerySelectMatch(f.FieldKey, f.SelectOptions
                .Where(o => o.Label.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(o => o.Value).ToArray()))
            .Where(m => m.Values.Count > 0).ToArray();
        return new QuerySearch(text, keys, selects);
    }

    private static int? MonthsBack(string text)
    {
        if (text == MonthStartValue) return 0;
        return text.StartsWith(MonthStartValue + "-", StringComparison.Ordinal) && int.TryParse(text[(MonthStartValue.Length + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var back) && back is >= 1 and <= 24
            ? back : null;
    }

    private static FieldDefinition Field(Table table, Guid id) =>
        table.Fields.SingleOrDefault(f => f.Id == id && f.IsActive && f.Type != FieldType.Lookup)
        ?? throw Invalid("Query field must be active, belong to this table, and cannot be a lookup.");
    private static RequestValidationException Invalid(string message) => new("invalid_view_query", message);
}
