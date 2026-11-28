namespace TableMint.Application.Inbox;

/// <summary>
/// 收件匣的「理解與判斷」。分兩步，中間由程式找候選紀錄（<see cref="InboxCandidateSearch"/>）：
/// <list type="number">
/// <item><see cref="UnderstandAsync"/> 只看訊息本身，辨識事件（下單、改單、補送、取消、無關）與提到的品項、數量、日期。</item>
/// <item><see cref="DecideAsync"/> 只看程式找出的少量候選，選出要對到哪筆、要人選或提問，產生提案。</item>
/// </list>
/// 不把整個資料庫交給它，它也不能寫入；寫入一律由程式在人確認後走一般的驗證與交易。
/// 目前的實作是 <see cref="SimulatedInboxInterpreter"/>（以規則模擬），之後可換成真正的模型。
/// </summary>
public interface IInboxInterpreter
{
    /// <summary>畫面上顯示的名稱，照實寫出是誰在判斷。</summary>
    string Name { get; }

    Task<MessageUnderstanding> UnderstandAsync(InboxMessage message, CancellationToken token);

    Task<InboxDecision> DecideAsync(InboxMessage message, MessageUnderstanding understanding, InboxCandidates candidates, CancellationToken token);
}

/// <param name="Today">台灣時間的今天，用來把「明天」「週五」換成日期。</param>
public sealed record InboxMessage(string Source, string Text, DateOnly Today);

/// <param name="PartyTerm">訊息或來源裡對往來對象的稱呼（例如群組名稱）。</param>
public sealed record MessageUnderstanding(string? PartyTerm, IReadOnlyList<UnderstoodEvent> Events);

public static class InboxEventTypes
{
    public const string Order = "order";
    public const string Amend = "amend";
    public const string Resupply = "resupply";
    public const string Cancel = "cancel";
    public const string Unchanged = "unchanged";
    public const string Irrelevant = "irrelevant";
    public const string Unknown = "unknown";
}

/// <param name="Evidence">這個事件依據的原文（一句）。</param>
/// <param name="Date">提到的日期（yyyy-MM-dd）；沒提到為 null。</param>
public sealed record UnderstoodEvent(string Type, string Evidence, IReadOnlyList<ItemMention> Items, string? Date);

/// <param name="Term">對品項的說法，例如「白紙」。</param>
/// <param name="Quantity">數量；沒寫為 null。</param>
/// <param name="Delta">true＝「多加／減少」的差額，false＝改成的數量。</param>
public sealed record ItemMention(string Term, decimal? Quantity, bool Delta, string Evidence);

/// <summary>程式找出的候選：交給 AI 判斷的只有這些。</summary>
/// <param name="Party">已確定的往來對象（唯一候選或人選定）；null 時 <see cref="Parties"/> 是要人選的候選。</param>
/// <param name="OpenOrders">這個對象還沒出貨的訂單（附明細），依日期排序。</param>
/// <param name="RecentOrders">這個對象最近已出貨的單，補送時用來說明「上次」是哪一張。</param>
/// <param name="Items">每個說法的品項候選（已先套用別名規則）。</param>
public sealed record InboxCandidates(
    Guid? Party,
    IReadOnlyList<InboxOption> Parties,
    string? PartyWhy,
    Guid? PartyRuleId,
    IReadOnlyList<CandidateOrder> OpenOrders,
    IReadOnlyList<CandidateOrder> RecentOrders,
    IReadOnlyDictionary<string, TermCandidates> Items,
    string? PartyLabel = null);

/// <param name="RuleId">由別名規則直接對到時的規則（此時 <see cref="Options"/> 只有一個）。</param>
public sealed record TermCandidates(IReadOnlyList<InboxOption> Options, Guid? RuleId, string? RuleWhy);

public sealed record CandidateOrder(Guid Id, string Label, string? Date, int Version, IReadOnlyList<CandidateLine> Lines);

public sealed record CandidateLine(Guid Id, int Version, Guid? ItemId, string ItemLabel, decimal Quantity);

public sealed record InboxDecision(InboxSlot Party, string? PartyTerm, IReadOnlyList<InboxAction> Actions);
