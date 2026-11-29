using System.Globalization;
using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.Formulas;
using TableMint.Application.History;
using TableMint.Application.Imports;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Application.Tables;

/// <param name="DryRun">true 只試算轉換結果，不寫入。</param>
/// <param name="ClearInvalid">有資料轉不過去時，true 表示清空那些值；false 時回 409 field_conversion_lossy。</param>
public sealed record ConvertFieldRequest(FieldType Type, int ExpectedVersion, bool DryRun = false, bool ClearInvalid = false);

/// <param name="Table">正式轉換後的資料表；試算時為 null。</param>
/// <param name="Total">這欄有值的資料筆數。</param>
/// <param name="Failed">轉不過去、會被清空的筆數。</param>
/// <param name="Samples">轉不過去的原始值（最多 5 個，不重複）。</param>
/// <param name="Options">轉成單選時會建立的選項名稱。</param>
/// <param name="RequiredDropped">必填欄位有值會被清空時，轉換後改為選填。</param>
public sealed record ConvertFieldResult(
    TableView? Table,
    int Total,
    int Failed,
    IReadOnlyList<string> Samples,
    IReadOnlyList<string> Options,
    bool RequiredDropped);

/// <summary>
/// 改欄位類型（文字、數字、日期、單選之間）：同一個欄位 Id 與 FieldKey，逐筆把既有值換成新類型。
/// 被計算欄、檢視條件、儀表板、規則或表單條件用到時拒絕，避免那些設定靜默失效；
/// 整個轉換（欄位定義、每筆資料、修改紀錄）在同一交易。
/// </summary>
public sealed class FieldConversion(
    ITableRepository tables,
    IRecordRepository records,
    IViewRepository views,
    IDashboardRepository dashboards,
    IAutomationStore automations,
    ITenantContext tenant,
    IClock clock,
    IUnitOfWork transaction)
{
    public const int MaxOptions = 200;
    private const int ScanPageSize = 500;

    private static readonly FieldType[] Convertible =
        [FieldType.Text, FieldType.Number, FieldType.Date, FieldType.SingleSelect];

    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "yyyy-M-d", "yyyy/M/d", "yyyy/MM/dd", "yyyy.M.d", "yyyyMMdd"];

    public async Task<ConvertFieldResult> ConvertAsync(
        Guid tableId,
        Guid fieldId,
        ConvertFieldRequest request,
        CancellationToken cancellationToken = default) =>
        await transaction.ExecuteAsync(async token =>
        {
            using var source = ChangeAmbient.Use(ChangeSources.Schema);
            var table = await tables.GetAsync(tenant.TenantId, tableId, token);
            if (table is null || table.DeletedAt is not null)
                throw new NotFoundException("table_not_found", "Table was not found.");
            if (table.Version != request.ExpectedVersion)
                throw new ConflictException("table_version_conflict", "The table was modified by another request.");
            var field = table.Fields.SingleOrDefault(candidate => candidate.Id == fieldId)
                ?? throw new NotFoundException("field_not_found", "Field was not found.");
            if (!Convertible.Contains(field.Type) || !Convertible.Contains(request.Type))
                throw new RequestValidationException(
                    "field_type_not_convertible",
                    "Only text, number, date and single-select fields can change type.");
            if (field.Type == request.Type)
                throw new RequestValidationException("field_type_unchanged", "The field already has this type.");

            await EnsureNotUsedAsync(table, field, token);

            // 第一次掃描：試算每筆的新值，統計轉不過去的筆數，轉單選時收集選項名稱。
            var total = 0;
            var failed = 0;
            var samples = new List<string>();
            var labels = new List<string>();
            var seenLabels = new HashSet<string>(StringComparer.Ordinal);
            await foreach (var record in EnumerateAsync(table.Id, token))
            {
                if (!record.Data.TryGetProperty(field.FieldKey, out var value) || value.ValueKind is JsonValueKind.Null)
                    continue;
                total++;
                var text = AsText(field, value);
                if (request.Type is FieldType.SingleSelect)
                {
                    if (text is not null && seenLabels.Add(text)) labels.Add(text);
                    if (text is null) failed++;
                    continue;
                }

                if (Convert(text, request.Type) is null)
                {
                    failed++;
                    var sample = text ?? value.ToString();
                    if (samples.Count < 5 && !samples.Contains(sample)) samples.Add(sample);
                }
            }

            if (labels.Count > MaxOptions)
                throw new RequestValidationException(
                    "too_many_options",
                    $"This field has {labels.Count} different values; single select allows at most {MaxOptions}.");
            if (request.Type is FieldType.SingleSelect && labels.Count == 0)
                labels.Add("選項 1");

            var options = request.Type is FieldType.SingleSelect ? OptionLabels.ToOptions(labels) : [];
            var requiredDropped = field.Required && failed > 0;
            if (request.DryRun)
                return new ConvertFieldResult(null, total, failed, samples, options.Select(o => o.Label).ToArray(), requiredDropped);

            if (failed > 0 && !request.ClearInvalid)
                throw new ConflictException(
                    "field_conversion_lossy",
                    $"{failed} records cannot be converted.",
                    new Dictionary<string, object?> { ["failed"] = failed });

            var replacement = field.ConvertTo(request.Type, field.Required && !requiredDropped, options);
            var optionByLabel = options.ToDictionary(o => o.Label, o => o.Value, StringComparer.Ordinal);
            var now = clock.UtcNow;
            table.ReplaceField(replacement, now);
            // 先改定義：資料表版本與簽核鎖在這裡檢查，失敗就不會動到任何資料。
            await tables.UpdateAsync(table, token);

            await foreach (var record in EnumerateAsync(table.Id, token))
            {
                if (!record.Data.TryGetProperty(field.FieldKey, out var value) || value.ValueKind is JsonValueKind.Null)
                    continue;
                var text = AsText(field, value);
                JsonElement? next = request.Type is FieldType.SingleSelect
                    ? text is not null && optionByLabel.TryGetValue(text, out var optionValue)
                        ? JsonSerializer.SerializeToElement(optionValue)
                        : null
                    : Convert(text, request.Type);
                var data = Replace(record.Data, field.FieldKey, next);
                if (JsonElement.DeepEquals(data, record.Data)) continue;
                record.Update(data, table.SchemaVersion, now);
                await records.UpdateAsync(record, token);
            }

            var view = TableManagement.ToView(table);
            return new ConvertFieldResult(view, total, failed, samples, options.Select(o => o.Label).ToArray(), requiredDropped);
        }, cancellationToken);

    /// <summary>被其他設定用到時拒絕，Details.usages 列出 {kind, name}，前端組成白話訊息。</summary>
    private async Task EnsureNotUsedAsync(Table table, FieldDefinition field, CancellationToken token)
    {
        var usages = new List<Dictionary<string, object?>>();
        void Add(string kind, string name)
        {
            if (!usages.Any(usage => Equals(usage["kind"], kind) && Equals(usage["name"], name)))
                usages.Add(new() { ["kind"] = kind, ["name"] = name });
        }

        var tenantTables = await tables.ListAsync(tenant.TenantId, token);
        foreach (var formula in table.Fields.Where(f => f.Type is FieldType.Formula && f.Expression is not null))
        {
            if (FormulaExpression.Parse(formula.Expression!).References.Contains(field.FieldKey, StringComparer.Ordinal))
                Add("formula", formula.Label);
        }

        foreach (var other in tenantTables)
        {
            foreach (var candidate in other.Fields)
            {
                if (candidate.Type is FieldType.Formula && candidate.RollupSourceFieldId == field.Id)
                    Add("formula", $"{other.Name}．{candidate.Label}");
                // 帶入這欄的數字又被計算欄用到：改類型會讓那個計算欄失效。
                if (candidate.Type is FieldType.Lookup && candidate.LookupTargetFieldId == field.Id &&
                    other.Fields.Any(f => f.Type is FieldType.Formula && f.Expression is not null &&
                        FormulaExpression.Parse(f.Expression).References.Contains(candidate.FieldKey, StringComparer.Ordinal)))
                    Add("formula", $"{other.Name}．{candidate.Label}");
            }
        }

        // 統計明細表的條件或期間用到這欄，或用到帶入這欄的帶入欄（例如出貨明細的「出貨狀態」帶自出貨單的狀態）：
        // 改類型後條件的值對不上，統計會默默變成 0。
        var conditionFields = tenantTables.SelectMany(other => other.Fields)
            .Where(candidate => candidate.Type is FieldType.Formula && candidate.Rollup is not null)
            .SelectMany(candidate => candidate.Rollup!.FieldIds.Select(id => (Rollup: candidate, FieldId: id)));
        foreach (var (rollup, fieldId) in conditionFields)
        {
            var used = tenantTables.SelectMany(other => other.Fields).FirstOrDefault(candidate => candidate.Id == fieldId);
            if (used is not null && (used.Id == field.Id || (used.Type is FieldType.Lookup && used.LookupTargetFieldId == field.Id)))
                Add("formula", $"{tenantTables.First(other => other.Fields.Contains(rollup)).Name}．{rollup.Label}");
        }

        if (table.FormLayout?.Any(item =>
                (item.FieldId == field.Id && (item.DefaultValue is not null || item.DefaultToday == true)) ||
                item.VisibleWhen?.FieldId == field.Id) == true)
            Add("form", table.Name);

        foreach (var view in await views.ListAsync(tenant.TenantId, table.Id, token))
        {
            var definition = view.Definition;
            if (definition.Filters?.Any(f => f.FieldId == field.Id) == true ||
                definition.Formats?.Any(f => f.FieldId == field.Id) == true)
                Add("view", view.Name);
        }

        foreach (var dashboard in await dashboards.ListAsync(tenant.TenantId, token))
        {
            // 明細跟著的連結欄在對方清單的表上；連結帶來的欄位在對方表上：欄位 Id 全域唯一，直接比對。
            if (dashboard.Widgets.Any(w => (w.TableId == table.Id &&
                    (w.ValueFieldId == field.Id || w.GroupFieldId == field.Id ||
                     w.Filters?.Any(f => f.FieldId == field.Id) == true || w.Sorts?.Any(s => s.FieldId == field.Id) == true)) ||
                    w.FollowFieldId == field.Id ||
                    w.LinkedColumns?.Any(c => c.LinkFieldId == field.Id || c.FieldId == field.Id) == true ||
                    // 摘要上的按鈕改的單選欄或新增一筆帶入的欄位（來源與目標）、清單標色比的數字欄（Key 是欄位 Id 或「連結欄 Id/對方欄位 Id」）。
                    w.Actions?.Any(a => a.FieldId == field.Id || a.Create?.Values?.Any(v => v.FieldId == field.Id || v.SourceFieldId == field.Id) == true) == true ||
                    w.Highlights?.Any(h => UsesField(h.Key, field.Id) || (h.CompareKey is not null && UsesField(h.CompareKey, field.Id))) == true))
                Add("dashboard", dashboard.Name);
        }

        foreach (var other in tenantTables)
        {
            foreach (var rule in await automations.ListAsync(tenant.TenantId, other.Id, token))
            {
                var definition = rule.Definition;
                var uses = other.Id == table.Id &&
                    (definition.TriggerFieldId == field.Id ||
                     definition.Conditions?.Any(c => c.FieldId == field.Id) == true ||
                     definition.Actions?.Any(a => a.FieldId == field.Id) == true ||
                     definition.Creates?.Any(c => c.Values?.Any(v => v.SourceFieldId == field.Id) == true) == true);
                uses |= definition.Creates?.Any(c => c.TableId == table.Id && c.Values?.Any(v => v.FieldId == field.Id) == true) == true;
                if (uses) Add("automation", rule.Name);
            }
        }

        if (usages.Count > 0)
            throw new ConflictException(
                "field_in_use",
                "Other settings use this field.",
                new Dictionary<string, object?> { ["usages"] = usages });
    }

    private async IAsyncEnumerable<Record> EnumerateAsync(
        Guid tableId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        for (var page = 1; ; page++)
        {
            var batch = await records.QueryAsync(
                tenant.TenantId,
                tableId,
                new RecordQuery(page, ScanPageSize, RecordSortBy.CreatedAt, SortDirection.Ascending),
                token);
            foreach (var record in batch.Items) yield return record;
            if (batch.Items.Count < ScanPageSize) yield break;
        }
    }

    /// <summary>舊值的文字形式：數字用一般寫法，單選用選項名稱；空白字串視為沒有值。</summary>
    public static string? AsText(FieldDefinition field, JsonElement value)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetDecimal().ToString(CultureInfo.InvariantCulture),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => value.ToString(),
        };
        if (field.Type is FieldType.SingleSelect && text is not null)
            text = field.SelectOptions.FirstOrDefault(o => o.Value == text)?.Label ?? text;
        text = text?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    /// <summary>把文字換成目標類型的 JSON 值；轉不過去回 null。</summary>
    public static JsonElement? Convert(string? text, FieldType type)
    {
        if (text is null) return null;
        switch (type)
        {
            case FieldType.Text:
                return JsonSerializer.SerializeToElement(text);
            case FieldType.Number:
                var cleaned = text.Replace(",", "", StringComparison.Ordinal).Replace("，", "", StringComparison.Ordinal);
                if (!decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                    return null;
                return number == decimal.Truncate(number) && number is >= long.MinValue and <= long.MaxValue
                    ? JsonSerializer.SerializeToElement(decimal.ToInt64(number))
                    : JsonSerializer.SerializeToElement(number);
            case FieldType.Date:
                var head = text.Split([' ', 'T'], 2)[0];
                return DateOnly.TryParseExact(head, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? JsonSerializer.SerializeToElement(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                    : null;
            default:
                return null;
        }
    }

    private static JsonElement Replace(JsonElement data, string fieldKey, JsonElement? value)
    {
        var values = data.EnumerateObject()
            .Where(property => !string.Equals(property.Name, fieldKey, StringComparison.Ordinal))
            .ToDictionary(property => property.Name, property => property.Value.Clone(), StringComparer.Ordinal);
        if (value is JsonElement next) values[fieldKey] = next.Clone();
        return JsonSerializer.SerializeToElement(values);
    }

    private static bool UsesField(string key, Guid fieldId) =>
        key.Split('/').Any(part => Guid.TryParse(part, out var id) && id == fieldId);
}
