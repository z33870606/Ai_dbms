using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using TableMint.Application.Abstractions;
using TableMint.Domain.Tables;

namespace TableMint.Application.Inbox;

/// <summary>
/// 程式找候選紀錄（不是 AI）：往來對象、這個對象還沒出貨的單（附明細）、最近出貨的單，以及每個說法可能指的品項。
/// 品項先套別名規則（這個對象的規則優先，再來是全部適用的），沒有規則才比對名稱與別名欄。
/// 交給 AI 的只有這些少量候選，不是整個資料庫。
/// </summary>
public sealed partial class InboxCandidateSearch(IRecordRepository records, IInboxRepository inbox, ITenantContext tenant)
{
    /// <summary>主檔（客戶、商品）一次最多讀的筆數；超過時只比對前面這些（示範規模足夠）。</summary>
    public const int MaxMasterRecords = 1000;

    public const int MaxOpenOrders = 10;

    public async Task<InboxCandidates> FindAsync(InboxSettings settings, InboxMessage message, MessageUnderstanding understanding,
        Guid? forcedParty, CancellationToken token)
    {
        var rules = await inbox.ListRulesAsync(tenant.TenantId, token);
        var parties = await AllAsync(settings.PartyTableId, token);
        var (party, partyOptions, partyWhy, partyRule) = MatchParty(settings, parties, rules, message, forcedParty);

        var items = await AllAsync(settings.ItemTableId, token);
        var itemNames = items.ToDictionary(item => item.Id, item => Text(item.Data, settings.ItemNameField) ?? "（沒有名稱）");
        var terms = understanding.Events.SelectMany(e => e.Items).Select(mention => mention.Term).Where(term => term.Length > 0)
            .Distinct(StringComparer.Ordinal);
        var byTerm = terms.ToDictionary(term => term, term => MatchItems(settings, items, rules, term, party, parties), StringComparer.Ordinal);

        IReadOnlyList<CandidateOrder> open = [], recent = [];
        if (party is Guid partyId)
        {
            var orders = (await records.QueryAsync(tenant.TenantId, settings.OrderTableId,
                new RecordQuery(1, 200, FilterFieldKey: settings.OrderPartyField, FilterValue: JsonSerializer.SerializeToElement(partyId.ToString("D"))), token)).Items;
            var openRows = orders.Where(order => Text(order.Data, settings.OrderStatusField) == settings.OpenStatus)
                .OrderBy(order => Text(order.Data, settings.OrderDateField) ?? "9999", StringComparer.Ordinal).Take(MaxOpenOrders).ToArray();
            var recentRows = orders.Where(order => Text(order.Data, settings.OrderStatusField) is { } status && status != settings.OpenStatus && status != settings.CancelStatus)
                .OrderByDescending(order => Text(order.Data, settings.OrderDateField) ?? "", StringComparer.Ordinal).Take(3).ToArray();
            open = await WithLinesAsync(settings, openRows, itemNames, token);
            recent = await WithLinesAsync(settings, recentRows, itemNames, token);
        }

        var partyLabel = party is Guid chosen ? parties.FirstOrDefault(p => p.Id == chosen) is { } row ? Text(row.Data, settings.PartyNameField) : null : null;
        return new InboxCandidates(party, partyOptions, partyWhy, partyRule, open, recent, byTerm, partyLabel);
    }

    private (Guid? Party, IReadOnlyList<InboxOption> Options, string? Why, Guid? RuleId) MatchParty(
        InboxSettings settings, IReadOnlyList<Record> parties, IReadOnlyList<InboxAliasRule> rules, InboxMessage message, Guid? forced)
    {
        InboxOption Option(Record party, string reason) => new(party.Id, Text(party.Data, settings.PartyNameField) ?? "（沒有名稱）", reason);
        if (forced is Guid forcedId && parties.FirstOrDefault(party => party.Id == forcedId) is { } picked)
            return (picked.Id, [Option(picked, "人選定")], "由人選定", null);

        var source = Normalize(message.Source);
        var all = Normalize(message.Source + " " + message.Text);
        foreach (var rule in rules.Where(rule => rule.TargetTableId == settings.PartyTableId && rule.ScopeRecordId is null))
        {
            if (!all.Contains(Normalize(rule.Term), StringComparison.Ordinal)) continue;
            if (parties.FirstOrDefault(party => party.Id == rule.TargetRecordId) is { } ruled)
                return (ruled.Id, [Option(ruled, $"規則：「{rule.Term}」")], $"依規則：「{rule.Term}」就是 {Text(ruled.Data, settings.PartyNameField)}", rule.Id);
        }

        var scored = parties.Select(party =>
        {
            var name = Normalize(Text(party.Data, settings.PartyNameField));
            if (name.Length == 0) return (party, score: 0, reason: "");
            if (source.Contains(name, StringComparison.Ordinal)) return (party, score: 4, reason: "來源是這個名稱");
            if (all.Contains(name, StringComparison.Ordinal)) return (party, score: 3, reason: "訊息提到這個名稱");
            // 簡稱：名稱的前幾個字（至少 2 個）出現在來源或訊息裡，例如「晨光」。
            for (var length = name.Length - 1; length >= 2; length--)
            {
                var prefix = name[..length];
                if (source.Contains(prefix, StringComparison.Ordinal)) return (party, score: 2, reason: $"來源提到「{prefix}」");
                if (all.Contains(prefix, StringComparison.Ordinal)) return (party, score: 1, reason: $"訊息提到「{prefix}」");
            }
            return (party, score: 0, reason: "");
        }).Where(match => match.score > 0).OrderByDescending(match => match.score).ToArray();

        if (scored.Length == 0)
            return (null, parties.Take(50).Select(party => Option(party, "")).ToArray(), "認不出是哪個客戶，請選", null);
        var best = scored.Where(match => match.score == scored[0].score).ToArray();
        if (best.Length == 1)
            return (best[0].party.Id, scored.Select(match => Option(match.party, match.reason)).ToArray(),
                $"{best[0].reason}：{Text(best[0].party.Data, settings.PartyNameField)}", null);
        return (null, scored.Select(match => Option(match.party, match.reason)).ToArray(), $"可能是 {best.Length} 個客戶，請選", null);
    }

    private static TermCandidates MatchItems(InboxSettings settings, IReadOnlyList<Record> items, IReadOnlyList<InboxAliasRule> rules,
        string term, Guid? party, IReadOnlyList<Record> parties)
    {
        var key = Normalize(term);
        var itemRules = rules.Where(rule => rule.TargetTableId == settings.ItemTableId && Normalize(rule.Term) == key).ToArray();
        var rule = itemRules.FirstOrDefault(rule => party is Guid p && rule.ScopeRecordId == p) ?? itemRules.FirstOrDefault(rule => rule.ScopeRecordId is null);
        if (rule is not null && items.FirstOrDefault(item => item.Id == rule.TargetRecordId) is { } ruled)
        {
            var label = Text(ruled.Data, settings.ItemNameField) ?? "（沒有名稱）";
            var scope = rule.ScopeRecordId is Guid s ? parties.FirstOrDefault(p => p.Id == s) is { } who ? Text(who.Data, settings.PartyNameField) : null : null;
            var why = scope is null ? $"依規則：「{rule.Term}」就是 {label}" : $"依規則：{scope}說的「{rule.Term}」就是 {label}";
            return new TermCandidates([new InboxOption(ruled.Id, label, "規則")], rule.Id, why);
        }

        var options = new List<InboxOption>();
        foreach (var item in items)
        {
            var label = Text(item.Data, settings.ItemNameField) ?? "";
            var name = Normalize(Core().Replace(label, ""));
            string? reason = null;
            if (name.Length > 0 && (name.Contains(key, StringComparison.Ordinal) || key.Contains(name, StringComparison.Ordinal)))
                reason = "名稱相符";
            else if (settings.ItemAliasField is { } aliasField && Text(item.Data, aliasField) is { } aliases)
            {
                var hit = AliasSplit().Split(aliases).Select(alias => alias.Trim()).FirstOrDefault(alias =>
                {
                    var normalized = Normalize(alias);
                    return normalized.Length > 0 && (normalized == key || (normalized.Length >= 2 && key.Contains(normalized, StringComparison.Ordinal)));
                });
                if (hit is not null) reason = $"別名：{hit}";
            }
            if (reason is not null) options.Add(new InboxOption(item.Id, label, reason));
        }
        return new TermCandidates(options.Take(8).ToArray(), null, null);
    }

    private async Task<IReadOnlyList<CandidateOrder>> WithLinesAsync(InboxSettings settings, IReadOnlyList<Record> orders,
        IReadOnlyDictionary<Guid, string> itemNames, CancellationToken token)
    {
        var result = new List<CandidateOrder>();
        foreach (var order in orders)
        {
            var lines = (await records.QueryAsync(tenant.TenantId, settings.LineTableId,
                new RecordQuery(1, 200, SortDirection: SortDirection.Ascending,
                    FilterFieldKey: settings.LineOrderField, FilterValue: JsonSerializer.SerializeToElement(order.Id.ToString("D"))), token)).Items;
            var date = Text(order.Data, settings.OrderDateField);
            var no = Text(order.Data, settings.OrderNoField) ?? "（沒有單號）";
            result.Add(new CandidateOrder(order.Id, date is null ? no : $"{no}（{ShortDate(date)}）", date, order.Version,
                lines.Select(line =>
                {
                    var itemId = Guid.TryParse(Text(line.Data, settings.LineItemField), out var parsed) ? parsed : (Guid?)null;
                    return new CandidateLine(line.Id, line.Version, itemId,
                        itemId is Guid id && itemNames.TryGetValue(id, out var name) ? name : "（沒有品項）",
                        Number(line.Data, settings.LineQtyField) ?? 0);
                }).ToArray()));
        }
        return result;
    }

    private async Task<IReadOnlyList<Record>> AllAsync(Guid tableId, CancellationToken token) =>
        (await records.QueryAsync(tenant.TenantId, tableId, new RecordQuery(1, MaxMasterRecords, SortDirection: SortDirection.Ascending), token)).Items;

    public static string ShortDate(string date) =>
        DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? $"{day.Month}/{day.Day}" : date;

    public static string Normalize(string? text) =>
        string.IsNullOrEmpty(text) ? "" : Space().Replace(text, "").ToLowerInvariant();

    public static string? Text(JsonElement data, string key) =>
        data.ValueKind is JsonValueKind.Object && data.TryGetProperty(key, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetDecimal().ToString(CultureInfo.InvariantCulture),
                _ => null,
            }
            : null;

    public static decimal? Number(JsonElement data, string key) =>
        data.ValueKind is JsonValueKind.Object && data.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.Number
            ? value.GetDecimal()
            : null;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();

    /// <summary>名稱裡括號內的單位說明，例如「（箱）」。</summary>
    [GeneratedRegex(@"[（(][^）)]*[）)]")]
    private static partial Regex Core();

    [GeneratedRegex(@"[、,，/／;；]")]
    private static partial Regex AliasSplit();
}
