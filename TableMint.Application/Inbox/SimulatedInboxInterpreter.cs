using System.Globalization;
using System.Text.RegularExpressions;

namespace TableMint.Application.Inbox;

/// <summary>
/// 以規則模擬的「AI」：用關鍵字與數量格式拆句、辨識事件，再依程式給的候選做最保守的判斷——
/// 候選只有一個才直接對到，多個就列出讓人選，找不到或缺資訊就提問，從不猜。
/// 用途是在還沒決定怎麼導入模型前，先把整條流程（理解 → 候選 → 提案 → 試寫 → 人確認）做出來；
/// 換成真正的模型只要另寫一個 <see cref="IInboxInterpreter"/>。
/// </summary>
public sealed partial class SimulatedInboxInterpreter : IInboxInterpreter
{
    public string Name => "模擬 AI（規則）";

    public Task<MessageUnderstanding> UnderstandAsync(InboxMessage message, CancellationToken token) =>
        Task.FromResult(Understand(message));

    public Task<InboxDecision> DecideAsync(InboxMessage message, MessageUnderstanding understanding, InboxCandidates candidates, CancellationToken token) =>
        Task.FromResult(Decide(understanding, candidates));

    // ---- 第一步：理解（只看訊息） ----

    public static MessageUnderstanding Understand(InboxMessage message)
    {
        var events = new List<UnderstoodEvent>();
        foreach (var sentence in Sentences(message.Text))
        {
            var type = Classify(sentence);
            var date = ParseDate(sentence, message.Today);
            var mentions = type is InboxEventTypes.Irrelevant or InboxEventTypes.Unknown ? [] : Mentions(sentence, type);
            // 「明天送白紙 10 箱，原子筆 2 盒」：逗號後只有品項的句子接在前一張新單裡。
            if (type == InboxEventTypes.Order && date is null && events.Count > 0 && events[^1].Type == InboxEventTypes.Order &&
                !OrderVerb().IsMatch(sentence))
            {
                var previous = events[^1];
                events[^1] = previous with { Evidence = previous.Evidence + "，" + sentence, Items = [.. previous.Items, .. mentions] };
                continue;
            }
            events.Add(new UnderstoodEvent(type, sentence, mentions, date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }
        return new MessageUnderstanding(string.IsNullOrWhiteSpace(message.Source) ? null : message.Source.Trim(), events);
    }

    private static IEnumerable<string> Sentences(string text) =>
        SentenceBreak().Split(text).Select(part => part.Trim()).Where(part => part.Length > 0);

    private static string Classify(string sentence)
    {
        if (Courtesy().Replace(sentence, "").Trim().Length == 0) return InboxEventTypes.Irrelevant;
        var hasQuantity = Quantity().IsMatch(sentence);
        if (CancelWords().IsMatch(sentence)) return InboxEventTypes.Cancel;
        if (!hasQuantity && UnchangedWords().IsMatch(sentence)) return InboxEventTypes.Unchanged;
        if (!hasQuantity) return InboxEventTypes.Unknown;
        if (ResupplyWords().IsMatch(sentence)) return InboxEventTypes.Resupply;
        if (AmendWords().IsMatch(sentence)) return InboxEventTypes.Amend;
        return InboxEventTypes.Order;
    }

    private static IReadOnlyList<ItemMention> Mentions(string sentence, string type)
    {
        if (type is InboxEventTypes.Cancel or InboxEventTypes.Unchanged)
        {
            var term = Clean(sentence);
            return term.Length == 0 ? [] : [new ItemMention(term, null, false, sentence)];
        }

        var mentions = new List<ItemMention>();
        foreach (var segment in ItemSeparator().Split(sentence).Select(part => part.Trim()).Where(part => part.Length > 0))
        {
            var match = ItemQuantity().Match(segment);
            if (!match.Success) continue;
            var op = match.Groups["op"].Value;
            var quantity = ParseNumber(match.Groups["qty"].Value);
            if (quantity is null) continue;
            var delta = op is "多加" or "加" or "再加" or "減" or "減少" or "少";
            if (op is "減" or "減少" or "少") quantity = -quantity;
            mentions.Add(new ItemMention(Clean(match.Groups["term"].Value), quantity, delta, segment));
        }
        return mentions;
    }

    /// <summary>去掉時間、語氣、動作等字，只留下對品項的說法。</summary>
    public static string Clean(string text)
    {
        var cleaned = Filler().Replace(text, "");
        return Punctuation().Replace(cleaned, "").Trim();
    }

    public static decimal? ParseNumber(string text)
    {
        if (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)) return number;
        int Digit(char c) => "零一二三四五六七八九".IndexOf(c) is var index and >= 0 ? index : c == '兩' ? 2 : -1;
        var tens = text.IndexOf('十');
        if (tens < 0) return text.Length == 1 && Digit(text[0]) >= 0 ? Digit(text[0]) : null;
        var high = tens == 0 ? 1 : Digit(text[tens - 1]);
        var low = tens == text.Length - 1 ? 0 : Digit(text[tens + 1]);
        return high < 0 || low < 0 ? null : high * 10 + low;
    }

    public static DateOnly? ParseDate(string sentence, DateOnly today)
    {
        if (sentence.Contains("大後天", StringComparison.Ordinal)) return today.AddDays(3);
        if (sentence.Contains("後天", StringComparison.Ordinal)) return today.AddDays(2);
        if (sentence.Contains("明天", StringComparison.Ordinal)) return today.AddDays(1);
        if (sentence.Contains("今天", StringComparison.Ordinal)) return today;
        var weekday = Weekday().Match(sentence);
        if (!weekday.Success) return null;
        var target = "日一二三四五六天".IndexOf(weekday.Groups["day"].Value[0]) % 7;
        if (!weekday.Groups["next"].Success) return today.AddDays((target - (int)today.DayOfWeek + 7) % 7);
        // 下週X：下週一起算（週一為一週的開始，週日是那週最後一天）。
        var toNextMonday = (1 - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays((toNextMonday == 0 ? 7 : toNextMonday) + (target == 0 ? 6 : target - 1));
    }

    // ---- 第二步：判斷（只看候選） ----

    public static InboxDecision Decide(MessageUnderstanding understanding, InboxCandidates candidates)
    {
        var party = candidates.Party is Guid partyId
            ? new InboxSlot(partyId, candidates.Parties, candidates.PartyWhy, candidates.PartyRuleId)
            : new InboxSlot(null, candidates.Parties, candidates.PartyWhy ?? "認不出是哪個客戶，請選");
        var actions = new List<InboxAction>();
        var number = 0;
        string Next() => $"a{++number}";

        if (candidates.Party is null)
        {
            actions.Add(new InboxAction(Next(), InboxActionKinds.Clarify, understanding.Events.FirstOrDefault()?.Evidence ?? "",
                Question: "先選這則訊息是哪個客戶的，才能對到他的訂單。"));
            return new InboxDecision(party, understanding.PartyTerm, actions);
        }

        var newOrders = 0;
        foreach (var e in understanding.Events)
        {
            switch (e.Type)
            {
                case InboxEventTypes.Irrelevant:
                    actions.Add(new InboxAction(Next(), InboxActionKinds.Ignore, e.Evidence, Note: "問候或回覆，不用處理"));
                    break;
                case InboxEventTypes.Unchanged:
                    actions.Add(new InboxAction(Next(), InboxActionKinds.Ignore, e.Evidence, Term: e.Items.FirstOrDefault()?.Term, Note: "說不變，不用處理"));
                    break;
                case InboxEventTypes.Unknown:
                    actions.Add(new InboxAction(Next(), InboxActionKinds.Clarify, e.Evidence, Question: "看不出這句要做什麼（沒有品項或數量），需要時請直接修改帳本。"));
                    break;
                case InboxEventTypes.Order:
                {
                    var newOrder = new InboxNewOrder($"n{++newOrders}", e.Date);
                    foreach (var mention in e.Items)
                        actions.Add(AddLine(Next(), mention, candidates, null, newOrder,
                            e.Date is null ? "訊息沒寫哪天送，請填送貨日期。" : null, null));
                    if (e.Items.Count == 0)
                        actions.Add(new InboxAction(Next(), InboxActionKinds.Clarify, e.Evidence, Question: "看得出要訂貨，但認不出品項。"));
                    break;
                }
                case InboxEventTypes.Resupply:
                    foreach (var mention in e.Items)
                    {
                        // 補送加到下一張還沒出貨的單；沒有就開新單（要人填日期）。
                        var open = candidates.OpenOrders;
                        var slot = open.Count == 0 ? null : new InboxSlot(open[0].Id, open.Select(OrderOption).ToArray(),
                            $"加到下一張還沒出貨的單 {open[0].Label}");
                        var newOrder = open.Count == 0 ? new InboxNewOrder($"n{++newOrders}", e.Date) : null;
                        actions.Add(AddLine(Next(), mention, candidates, slot, newOrder,
                            newOrder is { Date: null } ? "沒有還沒出貨的單可以一起送，請填補送日期。" : null,
                            ResupplyNote(mention, candidates)));
                    }
                    break;
                case InboxEventTypes.Amend:
                    foreach (var mention in e.Items) actions.Add(Amend(Next(), mention, candidates));
                    break;
                case InboxEventTypes.Cancel:
                    actions.Add(Cancel(Next(), e, candidates));
                    break;
            }
        }
        return new InboxDecision(party, understanding.PartyTerm, actions);
    }

    private static InboxAction AddLine(string id, ItemMention mention, InboxCandidates candidates, InboxSlot? order, InboxNewOrder? newOrder, string? question, string? note)
    {
        var item = ItemSlot(mention, candidates);
        if (item is null)
            return new InboxAction(id, InboxActionKinds.Clarify, mention.Evidence, mention.Term,
                Question: mention.Term.Length == 0 ? "沒說是哪個品項。" : $"找不到「{mention.Term}」這個品項，請確認或先新增商品。");
        if (mention.Quantity is not > 0)
            return new InboxAction(id, InboxActionKinds.Clarify, mention.Evidence, mention.Term, Item: item, Question: "沒有寫數量。");
        return new InboxAction(id, InboxActionKinds.AddLine, mention.Evidence, mention.Term, item, order, newOrder, mention.Quantity, Note: note, Question: question);
    }

    private static InboxAction Amend(string id, ItemMention mention, InboxCandidates candidates)
    {
        var item = ItemSlot(mention, candidates);
        if (item is null)
            return new InboxAction(id, InboxActionKinds.Clarify, mention.Evidence, mention.Term,
                Question: mention.Term.Length == 0 ? "沒說要改哪個品項，請直接到訂單修改。" : $"找不到「{mention.Term}」這個品項。");

        var itemIds = item.Chosen is Guid chosen ? [chosen] : item.Options.Select(option => option.Id).ToHashSet();
        var known = candidates.OpenOrders
            .SelectMany(order => order.Lines.Where(line => line.ItemId is Guid lineItem && itemIds.Contains(lineItem))
                .Select(line => new InboxKnownLine(order.Id, line.ItemId!.Value, line.Id, line.Version, line.Quantity)))
            .ToArray();
        var orders = candidates.OpenOrders.Where(order => known.Any(line => line.OrderId == order.Id)).ToArray();
        if (orders.Length == 0)
            return new InboxAction(id, InboxActionKinds.Clarify, mention.Evidence, mention.Term, Item: item,
                Question: $"還沒出貨的單裡沒有「{mention.Term}」，要改哪一張？若是要加訂，請直接回覆對方確認。");
        var slot = orders.Length == 1
            ? new InboxSlot(orders[0].Id, orders.Select(OrderOption).ToArray(), $"還沒出貨的單裡只有 {orders[0].Label} 有這個品項")
            : new InboxSlot(null, orders.Select(OrderOption).ToArray(), $"有 {orders.Length} 張還沒出貨的單都有這個品項，請選要改哪一張");
        return new InboxAction(id, InboxActionKinds.SetQuantity, mention.Evidence, mention.Term, item, slot,
            Quantity: mention.Quantity, Delta: mention.Delta, Known: known);
    }

    private static InboxAction Cancel(string id, UnderstoodEvent e, InboxCandidates candidates)
    {
        IReadOnlyList<CandidateOrder> orders = candidates.OpenOrders;
        var how = "這個客戶還沒出貨的單";
        var term = e.Items.FirstOrDefault()?.Term;
        HashSet<Guid>? mentioned = null;
        if (term is not null && candidates.Items.TryGetValue(term, out var items) && items.Options.Count > 0)
        {
            mentioned = items.Options.Select(option => option.Id).ToHashSet();
            orders = orders.Where(order => order.Lines.Any(line => line.ItemId is Guid item && mentioned.Contains(item))).ToArray();
            how = $"還沒出貨、有「{term}」的單";
        }
        else if (e.Date is not null)
        {
            orders = orders.Where(order => order.Date == e.Date).ToArray();
            how = $"{e.Date} 還沒出貨的單";
        }
        if (orders.Count == 0)
            return new InboxAction(id, InboxActionKinds.Clarify, e.Evidence, term, Question: "找不到要取消的單（可能已出貨），請確認。");
        // 訊息只提到某個品項，但那張單還有別的品項：取消整張單可能多取消了，不自己決定，讓人看過再選。
        if (mentioned is not null && orders.Count == 1 && orders[0].Lines.Any(line => line.ItemId is not Guid item || !mentioned.Contains(item)))
        {
            var others = string.Join("、", orders[0].Lines.Where(line => line.ItemId is not Guid item || !mentioned.Contains(item))
                .Select(line => $"{line.ItemLabel} {line.Quantity.ToString("0.##", CultureInfo.InvariantCulture)}"));
            return new InboxAction(id, InboxActionKinds.CancelOrder, e.Evidence, term,
                Order: new InboxSlot(null, orders.Select(OrderOption).ToArray(), $"{how}只有 {orders[0].Label}，但它還有其他品項"),
                Question: $"{orders[0].Label} 除了「{term}」還有：{others}。選了會取消整張單；只取消「{term}」請到訂單刪除那一項，這項勾「不處理」。");
        }
        var slot = orders.Count == 1
            ? new InboxSlot(orders[0].Id, orders.Select(OrderOption).ToArray(), $"{how}只有 {orders[0].Label}")
            : new InboxSlot(null, orders.Select(OrderOption).ToArray(), $"{how}有 {orders.Count} 張，請選要取消哪一張");
        return new InboxAction(id, InboxActionKinds.CancelOrder, e.Evidence, term, Order: slot);
    }

    private static InboxSlot? ItemSlot(ItemMention mention, InboxCandidates candidates)
    {
        if (mention.Term.Length == 0 || !candidates.Items.TryGetValue(mention.Term, out var found) || found.Options.Count == 0) return null;
        if (found.RuleId is Guid rule) return new InboxSlot(found.Options[0].Id, found.Options, found.RuleWhy, rule);
        return found.Options.Count == 1
            ? new InboxSlot(found.Options[0].Id, found.Options, $"「{mention.Term}」只對到 {found.Options[0].Label}")
            : new InboxSlot(null, found.Options, $"「{mention.Term}」可能是 {found.Options.Count} 樣品項，請選");
    }

    private static string ResupplyNote(ItemMention mention, InboxCandidates candidates)
    {
        var ids = candidates.Items.TryGetValue(mention.Term, out var items) ? items.Options.Select(option => option.Id).ToHashSet() : [];
        var last = candidates.RecentOrders.FirstOrDefault(order => order.Lines.Any(line => line.ItemId is Guid item && ids.Contains(item)));
        return last is null ? "補送（上次少送）" : $"補送：上次 {last.Label} 少送";
    }

    private static InboxOption OrderOption(CandidateOrder order) =>
        new(order.Id, order.Label, order.Date is null ? "還沒出貨" : $"{order.Date} 送",
            string.Join("、", order.Lines.Select(line => $"{line.ItemLabel} {line.Quantity.ToString("0.##", CultureInfo.InvariantCulture)}")));

    // ---- 規則 ----

    [GeneratedRegex(@"[\r\n。！!？?；;，,]+")]
    private static partial Regex SentenceBreak();

    [GeneratedRegex(@"、|^還有|^另外")]
    private static partial Regex ItemSeparator();

    [GeneratedRegex(@"謝謝|感謝|好的|好喔|好|OK|ok|Ok|收到|了解|辛苦了|老闆|早安|午安|晚安|早|嗨|哈囉|您好|你好|麻煩了|拜託|[\s～~!！。.、，,？?…👍🙏😊]|\p{So}|\p{Cs}")]
    private static partial Regex Courtesy();

    [GeneratedRegex(@"\d+(?:\.\d+)?\s*(?:箱|盒|包|個|支|本|捲|件|台|組|打|瓶|罐|張|份|條|袋|片|顆)|[一二兩三四五六七八九十]+\s*(?:箱|盒|包|個|支|本|捲|件|台|組|打|瓶|罐|張|份|條|袋|片|顆)")]
    private static partial Regex Quantity();

    [GeneratedRegex(@"^(?<term>.*?)(?<op>改成|改為|改|再加|多加|加|減少|減|少)?\s*(?<qty>\d+(?:\.\d+)?|[一二兩三四五六七八九十]+)\s*(?<unit>箱|盒|包|個|支|本|捲|件|台|組|打|瓶|罐|張|份|條|袋|片|顆)")]
    private static partial Regex ItemQuantity();

    [GeneratedRegex(@"取消|不用了|不要了|先不要|作廢|不用送")]
    private static partial Regex CancelWords();

    [GeneratedRegex(@"不變|照舊|一樣")]
    private static partial Regex UnchangedWords();

    [GeneratedRegex(@"少送|補送|一起補|補給|補上|補")]
    private static partial Regex ResupplyWords();

    [GeneratedRegex(@"改成|改為|改|多加|再加|加|減")]
    private static partial Regex AmendWords();

    [GeneratedRegex(@"送|訂|叫貨|要")]
    private static partial Regex OrderVerb();

    [GeneratedRegex(@"(?<next>下)?(?:週|禮拜|星期)(?<day>[一二三四五六日天])")]
    private static partial Regex Weekday();

    [GeneratedRegex(@"上次少送的|上次少送|少送的|少送|上次|剛剛那張|剛剛那批|剛剛|那張|那批|這張|這批|一起補|補送|補給|補上|補|大後天|後天|明天|今天|下?(?:週|禮拜|星期)[一二三四五六日天]|下週|再幫我們|幫我們|再幫我|幫我|麻煩|請|我們|再|送|訂|叫貨|也|還有|另外|先|不用了|不要了|先不要|取消|作廢|不變|照舊|一樣|了|的|喔|唷|哦|嗎|要")]
    private static partial Regex Filler();

    [GeneratedRegex(@"[\s～~!！。.、，,？?…:：「」\p{So}\p{Cs}]+")]
    private static partial Regex Punctuation();
}
