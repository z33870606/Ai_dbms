using System.Text.Json.Serialization;

namespace TableMint.Application.Inbox;

/// <summary>
/// 收件匣要對到的業務對象：哪張表是往來對象（客戶）、訂單、訂單明細、品項（商品），各用哪些欄位。
/// 由範本或管理者設定；程式只認這份設定，不寫死任何業務表。
/// </summary>
/// <param name="OpenStatus">訂單狀態欄「還沒出貨」的選項代號，只有這些單可以改。</param>
/// <param name="CancelStatus">取消時改成的選項代號；沒有就不提議取消。</param>
/// <param name="ItemAliasField">品項的別名欄（文字，以、或逗號分隔），找候選時一起比對。</param>
/// <param name="ItemStockField">確認前要顯示影響的數字欄（例如可出貨數量）。</param>
/// <param name="Samples">示範用的訊息，貼上框可一鍵填入。</param>
public sealed record InboxSettings(
    Guid PartyTableId,
    string PartyNameField,
    Guid OrderTableId,
    string OrderPartyField,
    string OrderNoField,
    string OrderDateField,
    string OrderStatusField,
    string OpenStatus,
    string? CancelStatus,
    Guid LineTableId,
    string LineOrderField,
    string LineItemField,
    string LineQtyField,
    string? LineNoteField,
    Guid ItemTableId,
    string ItemNameField,
    string? ItemAliasField,
    string? ItemStockField,
    IReadOnlyList<InboxSample>? Samples = null);

public sealed record InboxSample(string Source, string Text);

public static class InboxStatuses
{
    public const string Pending = "pending";
    public const string Confirmed = "confirmed";
    public const string Dismissed = "dismissed";
}

public static class InboxActionKinds
{
    /// <summary>在既有訂單或新訂單加一個品項（下單、補送）。</summary>
    public const string AddLine = "add_line";
    /// <summary>改既有明細的數量（改單）。</summary>
    public const string SetQuantity = "set_qty";
    /// <summary>把訂單狀態改成取消。</summary>
    public const string CancelOrder = "cancel_order";
    /// <summary>不需要處理的句子（無關、閒聊、「不變」）。</summary>
    public const string Ignore = "ignore";
    /// <summary>看不懂或資訊不足，只提問、不寫入。</summary>
    public const string Clarify = "clarify";
}

/// <summary>一個要人決定或已決定的對象。<see cref="Chosen"/> 有值代表已對到；否則從 <see cref="Options"/> 讓人選。</summary>
/// <param name="Why">怎麼對到的（或為什麼要人選），白話。</param>
/// <param name="RuleId">由別名規則對到時的規則。</param>
public sealed record InboxSlot(
    Guid? Chosen,
    IReadOnlyList<InboxOption> Options,
    string? Why,
    Guid? RuleId = null);

/// <param name="Reason">為什麼是候選，例如「別名：白紙」。</param>
/// <param name="Detail">輔助判斷的資訊，例如訂單的品項。</param>
public sealed record InboxOption(Guid Id, string Label, string Reason, string? Detail = null);

/// <summary>新訂單：同一則訊息裡 <see cref="Ref"/> 相同的品項開在同一張單。</summary>
/// <param name="Date">送貨日期（yyyy-MM-dd）；訊息沒寫時為 null，要人填。</param>
public sealed record InboxNewOrder(string Ref, string? Date);

/// <summary>分析當下看到的明細，確認時比對版本，被別人改過就要求重新分析。</summary>
public sealed record InboxKnownLine(Guid OrderId, Guid ItemId, Guid LineId, int Version, decimal Quantity);

/// <summary>
/// 提案中的一項：依據哪一句話、要對哪筆資料做什麼。由 AI（目前是模擬）產生，程式只依此組成寫入，人確認後才寫。
/// </summary>
/// <param name="Evidence">依據的原文。</param>
/// <param name="Term">訊息裡對品項的說法（例如「白紙」），人選定後可存成規則。</param>
/// <param name="Quantity">改單：改成的數量；加單：加的數量。<see cref="Delta"/> 為 true 時是「多加／減少」的差額。</param>
/// <param name="Known">改單時候選明細的快照（分析當下的數量與版本）。</param>
/// <param name="Question">要問人的事；有值且沒有可寫入的內容時，這一項不會寫入。</param>
public sealed record InboxAction(
    string Id,
    string Kind,
    string Evidence,
    string? Term = null,
    InboxSlot? Item = null,
    InboxSlot? Order = null,
    InboxNewOrder? NewOrder = null,
    decimal? Quantity = null,
    bool Delta = false,
    string? Note = null,
    IReadOnlyList<InboxKnownLine>? Known = null,
    string? Question = null);

/// <param name="Interpreter">做判斷的是誰（例如「模擬 AI（規則）」），畫面照實顯示。</param>
public sealed record InboxProposal(
    string Interpreter,
    InboxSlot Party,
    string? PartyTerm,
    IReadOnlyList<InboxAction> Actions,
    DateTimeOffset AnalyzedAt);

public sealed record InboxItem(
    Guid Id,
    Guid TenantId,
    string Source,
    string Text,
    string Status,
    InboxProposal? Proposal,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    DateTimeOffset? ResolvedAt,
    string? ResolvedBy,
    int Version,
    IReadOnlyList<InboxWritten>? Written = null);

/// <summary>確認後實際寫入的資料，讓收件匣能連到帳本。</summary>
public sealed record InboxWritten(Guid TableId, Guid RecordId, string Kind, string? ActionId, string? Label = null);

/// <summary>
/// 有範圍的別名規則：某個說法（<see cref="Term"/>）＝某張表的某筆資料；<see cref="ScopeRecordId"/> 有值時只在這個往來對象（客戶、供應商…）適用。
/// 由人在提案上選定後存下，下次找候選時先套用。
/// </summary>
public sealed record InboxAliasRule(
    Guid Id,
    Guid TenantId,
    string Term,
    Guid TargetTableId,
    Guid TargetRecordId,
    Guid? ScopeTableId,
    Guid? ScopeRecordId,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    Guid? SourceItemId);

public sealed record InboxAliasRuleView(
    Guid Id,
    string Term,
    Guid TargetTableId,
    string TargetTable,
    Guid TargetRecordId,
    string TargetLabel,
    Guid? ScopeTableId,
    Guid? ScopeRecordId,
    string? ScopeLabel,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    Guid? SourceItemId,
    int Uses = 0,
    DateTimeOffset? LastUsedAt = null);

/// <summary>一條規則自動對上的次數：全部、最後一次（訊息的時間）、<c>since</c> 之後幾次。</summary>
public sealed record InboxRuleUsage(Guid RuleId, int Uses, DateTimeOffset LastUsedAt, int Recent);

/// <summary>說法規則頁上方的摘要：近 7 天有幾項提案靠規則自動對上（含之後被刪的規則）。</summary>
public sealed record InboxRulesSummary(int MatchedThisWeek, int Rules);

public sealed record SubmitInboxRequest(string? Source, string? Text);

/// <summary>人在提案上的決定：每一項選哪筆、填什麼，以及要不要記住。</summary>
public sealed record InboxChoices(
    Guid? Party = null,
    IReadOnlyDictionary<string, InboxActionChoice>? Actions = null);

/// <param name="Remember">把這次選的品項存成規則（只在這個往來對象適用）。</param>
public sealed record InboxActionChoice(
    Guid? Item = null,
    Guid? Order = null,
    string? Date = null,
    decimal? Quantity = null,
    bool Skip = false,
    bool Remember = false);

public sealed record AnalyzeInboxRequest(Guid? Party, int ExpectedVersion);

public sealed record PreviewInboxRequest(InboxChoices? Choices);

public sealed record ConfirmInboxRequest(InboxChoices? Choices, int ExpectedVersion);

public sealed record DismissInboxRequest(int ExpectedVersion);

/// <summary>試寫的結果：要寫哪些、影響什麼、哪裡還要人決定或驗證不過。</summary>
public sealed record InboxPreview(
    bool Ready,
    IReadOnlyList<InboxPlannedChange> Changes,
    IReadOnlyList<InboxImpact> Impacts,
    IReadOnlyList<InboxIssue> Issues);

/// <param name="Fields">逐欄「從什麼改成什麼」，給人看的文字。</param>
public sealed record InboxPlannedChange(
    string? ActionId,
    string Kind,
    Guid TableId,
    string Table,
    Guid? RecordId,
    string Label,
    IReadOnlyList<InboxFieldChange> Fields);

public sealed record InboxFieldChange(string Field, string? Before, string? After);

/// <param name="Warning">例如可出貨數量變負的。</param>
public sealed record InboxImpact(Guid RecordId, string Label, string Field, decimal? Before, decimal? After, bool Warning);

public sealed record InboxIssue(string? ActionId, string Code, string Message);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum InboxListFilter { Pending, All }
