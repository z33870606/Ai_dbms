using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Application.Dashboards;

/// <summary>清單區塊的一頁資料，加上標紅結果（沒有標紅條件時 Flags 是 null）。欄位名稱同 RecordPageView，前端照舊讀。</summary>
public sealed record ListBlockPage(IReadOnlyList<RecordView> Items, int Page, int PageSize, int TotalCount, ListFlags? Flags);

/// <param name="Rows">這一頁被標紅的列：資料 Id → 標紅的欄（欄 Key）。</param>
/// <param name="Count">符合區塊篩選與跟著條件的全部資料裡，有幾筆標紅；資料太多算不了時是 null。</param>
/// <param name="Error">too_many＝超過 <see cref="ListHighlighting.MaxRows"/> 筆，不計算全部（不拿這一頁的數字代替）。</param>
public sealed record ListFlags(IReadOnlyDictionary<Guid, IReadOnlyList<string>> Rows, int? Count, string? Error = null);

/// <summary>
/// 清單標紅在後端算：對符合區塊篩選（含跟著條件）的全部資料套同一套規則，連結帶來的欄位讀對方那筆存好的值
/// （例如數量 &gt; 商品的現有庫存）。每次讀取時算，不存成計算欄，所以庫存變了下一次讀取就跟著變。
/// </summary>
/// <param name="maxRows">最多算幾筆（預設 <see cref="MaxRows"/>；測試可以調小）。</param>
public sealed class ListHighlighting(ITableRepository tables, IRecordRepository records, ITenantContext tenant, int maxRows = ListHighlighting.MaxRows)
{
    public const int MaxRows = 1000;
    private const int IdChunk = 500;

    private sealed record Column(FieldDefinition Field, FieldDefinition? Link);

    /// <summary>
    /// <paramref name="query"/> 是清單實際用的查詢（區塊篩選加上跟著條件），<paramref name="pageRows"/> 是要回傳的這一頁。
    /// </summary>
    public async Task<ListFlags?> FlagAsync(DashboardWidget widget, Table table, ValidatedQuery query, int total, IReadOnlyList<RecordView> pageRows, CancellationToken token)
    {
        if (widget.Highlights is not { Count: > 0 } highlights) return null;
        var columns = await ColumnsAsync(widget, table, token);
        // 存檔後欄位才被刪除或改類型的規則略過（同存檔時的檢查）。
        var rules = highlights.Where(rule => columns.ContainsKey(rule.Key) && (rule.CompareKey is null || columns.ContainsKey(rule.CompareKey))).ToArray();
        if (rules.Length == 0) return new ListFlags(new Dictionary<Guid, IReadOnlyList<string>>(), 0);

        var page = pageRows.Select(r => (r.Id, r.Data)).ToArray();
        if (total > maxRows)
            return new ListFlags(await FlagRowsAsync(page, rules, columns, token), null, "too_many");

        var all = await records.QueryAsync(tenant.TenantId, table.Id, new RecordQuery(1, maxRows, Advanced: query), token);
        var flagged = await FlagRowsAsync(all.Items.Select(r => (r.Id, r.Data)).ToArray(), rules, columns, token);
        var pageFlags = page.Where(r => flagged.ContainsKey(r.Id)).ToDictionary(r => r.Id, r => flagged[r.Id]);
        return new ListFlags(pageFlags, flagged.Count);
    }

    // 區塊上的數字欄（Key → 欄位）：本表選定的欄位（沒選＝全部啟用的欄位）與連結帶來的欄位，只留數字與計算欄。
    private async Task<IReadOnlyDictionary<string, Column>> ColumnsAsync(DashboardWidget widget, Table table, CancellationToken token)
    {
        static bool Numeric(FieldDefinition field) => field.IsActive && field.Type is FieldType.Number or FieldType.Formula or FieldType.Date;
        var active = table.Fields.Where(f => f.IsActive).ToDictionary(f => f.Id);
        var columns = new Dictionary<string, Column>();
        foreach (var id in widget.VisibleFieldIds is { Count: > 0 } visible ? visible : [.. active.Keys])
            if (active.TryGetValue(id, out var field) && Numeric(field)) columns[id.ToString("D")] = new(field, null);
        var targets = new Dictionary<Guid, Table?>();
        foreach (var linked in widget.LinkedColumns ?? [])
        {
            if (!active.TryGetValue(linked.LinkFieldId, out var link) || link.Type != FieldType.Link || link.LinkedTableId is not { } targetId) continue;
            if (!targets.TryGetValue(targetId, out var target)) targets[targetId] = target = await tables.GetAsync(tenant.TenantId, targetId, token);
            var field = target?.Fields.SingleOrDefault(f => f.Id == linked.FieldId);
            if (field is not null && Numeric(field)) columns[$"{linked.LinkFieldId:D}/{linked.FieldId:D}"] = new(field, link);
        }
        return columns;
    }

    private async Task<Dictionary<Guid, IReadOnlyList<string>>> FlagRowsAsync(IReadOnlyList<(Guid Id, JsonElement Data)> rows, IReadOnlyList<ListHighlight> rules,
        IReadOnlyDictionary<string, Column> columns, CancellationToken token)
    {
        // 連結帶來的欄位：每個連結欄把這些列連到的資料一次讀出來（分批），不逐筆查。
        var linked = new Dictionary<Guid, Dictionary<Guid, JsonElement>>();
        foreach (var link in columns.Values.Select(c => c.Link).OfType<FieldDefinition>().DistinctBy(l => l.Id))
        {
            var ids = rows.Select(r => LinkId(r.Data, link)).OfType<Guid>().Distinct().ToArray();
            var found = new Dictionary<Guid, JsonElement>();
            foreach (var chunk in ids.Chunk(IdChunk))
            {
                var page = await records.QueryAsync(tenant.TenantId, link.LinkedTableId!.Value, new RecordQuery(1, chunk.Length, Ids: chunk), token);
                foreach (var record in page.Items) found[record.Id] = record.Data;
            }
            linked[link.Id] = found;
        }

        decimal? Value(JsonElement data, string key)
        {
            var column = columns[key];
            if (column.Link is { } link)
            {
                if (LinkId(data, link) is not { } target || !linked[link.Id].TryGetValue(target, out var other)) return null;
                data = other;
            }
            return column.Field.Type == FieldType.Date ? DayNumber(data, column.Field.FieldKey) : Number(data, column.Field.FieldKey);
        }

        var today = FormRules.Today(DateTimeOffset.UtcNow).DayNumber;
        var result = new Dictionary<Guid, IReadOnlyList<string>>();
        foreach (var (id, data) in rows)
        {
            var keys = Flagged(rules, key => Value(data, key), today);
            if (keys.Count > 0) result[id] = keys;
        }
        return result;
    }

    /// <summary>一列被哪些欄標紅：左邊或右邊沒有數字就不標（同前端以前的判斷）。日期欄以日數比，和今天比時 <paramref name="today"/> 是今天的日數。</summary>
    public static IReadOnlyList<string> Flagged(IReadOnlyList<ListHighlight> rules, Func<string, decimal?> value, decimal? today = null)
    {
        var flagged = new List<string>();
        foreach (var rule in rules)
        {
            var left = value(rule.Key);
            var right = rule.Today == true ? today : rule.CompareKey is null ? rule.Threshold : value(rule.CompareKey);
            if (left is null || right is null) continue;
            if ((rule.Operator == "gt" ? left > right : rule.Operator == "lt" && left < right) && !flagged.Contains(rule.Key)) flagged.Add(rule.Key);
        }
        return flagged;
    }

    private static Guid? LinkId(JsonElement data, FieldDefinition link) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(link.FieldKey, out var value) && value.ValueKind == JsonValueKind.String
        && Guid.TryParse(value.GetString(), out var id) ? id : null;

    private static decimal? DayNumber(JsonElement data, string key) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
        && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)
            ? date.DayNumber : null;

    private static decimal? Number(JsonElement data, string key) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetDecimal(out var number) ? number : null;
}
