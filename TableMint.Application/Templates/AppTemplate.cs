using TableMint.Application.Tables;

namespace TableMint.Application.Templates;

/// <summary>
/// 應用範本的宣告式定義。套用時仍逐一呼叫 TableManagement／RecordManagement／SavedViewManagement，
/// 不直接寫資料庫，因此欄位、公式與檢視都經過與手動建立相同的驗證。
/// </summary>
public sealed record AppTemplate(
    string Key,
    string Name,
    string Description,
    string MainTable,
    IReadOnlyList<TemplateTable> Tables,
    IReadOnlyList<TemplateView> Views,
    IReadOnlyList<TemplateRow> SampleRows,
    IReadOnlyList<TemplateWidget>? Dashboard = null,
    IReadOnlyList<string>? Roles = null,
    IReadOnlyList<TemplatePage>? Pages = null,
    TemplateInbox? Inbox = null,
    IReadOnlyList<TemplateRule>? Rules = null);

/// <summary>
/// 範本附帶的規則（「流程」裡的當 → 如果 → 就），欄位以範本代號表示，套用時換成實際 Id，
/// 走「＋ 新增規則」同一條驗證（AutomationManagement.SaveAsync）。範例資料建好之後才建規則，範例資料不會觸發。
/// <paramref name="Trigger"/>：create、update（<paramref name="TriggerField"/> 被修改時）、submit、approve、reject。
/// </summary>
public sealed record TemplateRule(string Table, string Name, string Trigger, string? TriggerField = null,
    IReadOnlyList<TemplateFilter>? Conditions = null, IReadOnlyList<TemplateRuleAction>? Actions = null,
    IReadOnlyList<TemplateCreate>? Creates = null);

/// <summary>規則把本筆的欄位 <paramref name="Field"/> 設成 <paramref name="Value"/>；<paramref name="Today"/> 時設成今天（日期欄）。</summary>
public sealed record TemplateRuleAction(string Field, object? Value = null, bool Today = false);

/// <summary>
/// 範本附帶的收件匣設定：以範本的表與欄位代號表示哪張是客戶、訂單、明細、商品，套用時換成實際 Id。
/// 工作區還沒有收件匣設定（或原本設定的表已刪除）時才寫入，不覆蓋既有的。
/// </summary>
public sealed record TemplateInbox(
    string PartyTable, string PartyNameField,
    string OrderTable, string OrderPartyField, string OrderNoField, string OrderDateField, string OrderStatusField,
    string OpenStatus, string? CancelStatus,
    string LineTable, string LineOrderField, string LineItemField, string LineQtyField, string? LineNoteField,
    string ItemTable, string ItemNameField, string? ItemAliasField, string? ItemStockField,
    IReadOnlyList<TableMint.Application.Inbox.InboxSample> Samples);

/// <summary>
/// 範本附帶的頁面。<paramref name="Roles"/> 是職務名稱（工作區已有同名職務就沿用）；沒有＝全部人都看得到（共用）。
/// </summary>
public sealed record TemplatePage(string Name, IReadOnlyList<string>? Roles, IReadOnlyList<TemplateWidget> Widgets);

/// <param name="Key">範本內部代號，只用來互相引用。</param>
/// <param name="Name">預設資料表名稱；與工作區衝突時整組加相同編號。</param>
/// <param name="Fields">依顯示順序；連結目標必須是排在前面的表，加總欄位在所有表建立後才補上。</param>
/// <param name="Layout">表單版面（同「調整版面」）：依序列出欄位代號；以「# 標題」開頭的是群組標題，「#- 標題」是預設收合的群組。沒列到的欄位接在最後。</param>
/// <param name="HiddenTotals">格線底部不顯示合計的數字欄（例如單價，加起來沒有意義）。</param>
/// <param name="Approval">開啟簽核（表單上有「送審」，管理者核准或退回）。</param>
public sealed record TemplateTable(string Key, string Name, IReadOnlyList<TemplateField> Fields, IReadOnlyList<string>? Layout = null,
    IReadOnlyList<string>? HiddenTotals = null, bool Approval = false);

public enum TemplateFieldKind { Plain, Link, Lookup, Formula, Rollup }

public sealed record TemplateField(
    string Key,
    string Label,
    TemplateFieldKind Kind,
    AddFieldRequest? Plain = null,
    bool Required = false,
    string? TargetTable = null,
    string? ViaLink = null,
    string? SourceField = null,
    string? Expression = null,
    string? ChildTable = null,
    bool IsDetail = false,
    TemplateRollup? RollupOptions = null)
{
    public static TemplateField Of(AddFieldRequest request) =>
        new(request.FieldKey, request.Label, TemplateFieldKind.Plain, request, request.Required);

    /// <param name="detail">true 表示這張表是 <paramref name="targetTable"/> 的明細（例如訂單明細屬於訂單）。</param>
    public static TemplateField Link(string key, string label, string targetTable, bool required = true, bool detail = false) =>
        new(key, label, TemplateFieldKind.Link, Required: required, TargetTable: targetTable, IsDetail: detail);

    /// <summary>經由本表連結 <paramref name="viaLink"/> 讀取目標表的 <paramref name="sourceField"/>。</summary>
    public static TemplateField Lookup(string key, string label, string viaLink, string sourceField) =>
        new(key, label, TemplateFieldKind.Lookup, ViaLink: viaLink, SourceField: sourceField);

    public static TemplateField Formula(string key, string label, string expression) =>
        new(key, label, TemplateFieldKind.Formula, Expression: expression);

    /// <summary>加總子表 <paramref name="childTable"/> 的欄位；<paramref name="sourceField"/> 等於連結欄位時代表計數。<paramref name="options"/> 是統計方式、條件與期間（欄位為子表的代號）。</summary>
    public static TemplateField Rollup(string key, string label, string childTable, string viaLink, string sourceField, TemplateRollup? options = null) =>
        new(key, label, TemplateFieldKind.Rollup, ViaLink: viaLink, SourceField: sourceField, ChildTable: childTable, RollupOptions: options);
}

/// <summary>範本統計欄的進階設定：<paramref name="Function"/> sum／avg；條件與期間的欄位是子表的欄位代號。</summary>
public sealed record TemplateRollup(
    string Function = "sum",
    IReadOnlyList<TemplateFilter>? Filters = null,
    string? PeriodField = null,
    int? PeriodDays = null);

/// <param name="Compare">統計條件和明細表的另一個數字欄比（例如數量 &gt; 商品現有庫存）；有它就不填 Value。</param>
public sealed record TemplateFilter(string Field, string Operator, object? Value = null, string? Compare = null);
public sealed record TemplateSort(string Field, string Direction = "asc");
public sealed record TemplateFormat(string Field, string Operator, decimal Threshold);

public sealed record TemplateView(
    string Table,
    string Name,
    IReadOnlyList<TemplateFilter>? Filters = null,
    IReadOnlyList<TemplateSort>? Sorts = null,
    IReadOnlyList<TemplateFormat>? Formats = null);

/// <summary>
/// 範本頁面上的區塊；欄位以範本欄位代號表示，套用時換成實際 Id，經頁面相同驗證。
/// <paramref name="Key"/> 供同頁其他區塊以 <paramref name="Follow"/> 跟著；<paramref name="FollowField"/> 是清單本表指向對方表的連結欄；明細不填＝顯示選的那筆，填了＝對方清單那張表的連結欄指到的資料。<paramref name="Linked"/> 是清單顯示連結對方表的欄位。
/// <paramref name="Summary"/>：明細是唯讀摘要，顯示 <paramref name="Columns"/>。<paramref name="Labels"/>：欄名改短，鍵是欄位代號，連結帶來的欄位寫「連結欄代號/對方欄位代號」。
/// <paramref name="Highlights"/>：清單標色。<paramref name="Actions"/>：摘要或清單每一列的按鈕。
/// <paramref name="Source"/>：數字卡算收件匣（inbox）時 <paramref name="Table"/> 不用。<paramref name="Unit"/>：數字卡的單位。
/// <paramref name="Newest"/>：清單其餘依建立時間新到舊（「最近出貨」）。
/// </summary>
public sealed record TemplateWidget(
    string Table,
    string Type,
    string Title,
    string Metric = "count",
    string? Value = null,
    string? Group = null,
    IReadOnlyList<TemplateFilter>? Filters = null,
    string Size = "small",
    string? Key = null,
    IReadOnlyList<TemplateSort>? Sorts = null,
    IReadOnlyList<string>? Columns = null,
    string? Follow = null,
    string? FollowField = null,
    bool Alert = false,
    IReadOnlyList<TemplateLinkedColumn>? Linked = null,
    bool Summary = false,
    IReadOnlyDictionary<string, string>? Labels = null,
    IReadOnlyList<TemplateHighlight>? Highlights = null,
    IReadOnlyList<TemplateAction>? Actions = null,
    string? Source = null,
    string? Unit = null,
    bool Newest = false,
    string? Empty = null,
    string? GroupBy = null,
    int? Limit = null,
    IReadOnlyList<string>? Approval = null);

/// <summary>清單標色：欄（代號，連結帶來的寫「連結欄/對方欄位」）大於或小於固定數字或另一欄。</summary>
public sealed record TemplateHighlight(string Column, string Operator, decimal? Threshold = null, string? Compare = null, bool Today = false);

/// <summary>
/// 按鈕：把本表的單選欄 <paramref name="Field"/> 改成選項 <paramref name="Value"/>；
/// 或 <paramref name="Create"/>：在另一張表新增一筆並帶入欄位（Field、Value 不用）。
/// </summary>
public sealed record TemplateAction(string Label, string Field = "", string Value = "", TemplateCreate? Create = null);

/// <summary>新增一筆的按鈕：目標表代號與欄位對應。</summary>
public sealed record TemplateCreate(string Table, IReadOnlyList<TemplateMapping> Values);

/// <summary>帶入一個欄位：Source＝value（固定值 <paramref name="Value"/>）、field（本筆的 <paramref name="From"/>）、today、record（連到本筆）。</summary>
public sealed record TemplateMapping(string Field, string Source, object? Value = null, string? From = null);


/// <summary>清單顯示連結對方表的欄位：本表的連結欄代號與對方表的欄位代號。</summary>
public sealed record TemplateLinkedColumn(string Link, string Field);

/// <summary>範例資料的日期：套用當天（台灣時間）往前或往後幾天，讓「今天的出貨單」一套用就有資料。</summary>
public sealed record TemplateDays(int FromToday);

/// <summary>範例資料中的連結值，指向同一範本裡先建立的另一筆範例資料。</summary>
public sealed record TemplateRef(string Table, string Row);

/// <param name="Ref">供其他列以 <see cref="TemplateRef"/> 引用；不需要時為 null。</param>
public sealed record TemplateRow(string Table, string? Ref, IReadOnlyDictionary<string, object?> Data);
