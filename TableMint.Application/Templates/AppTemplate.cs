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
    IReadOnlyList<TemplateWidget>? Dashboard = null);

/// <param name="Key">範本內部代號，只用來互相引用。</param>
/// <param name="Name">預設資料表名稱；與工作區衝突時整組加相同編號。</param>
/// <param name="Fields">依顯示順序；連結目標必須是排在前面的表，加總欄位在所有表建立後才補上。</param>
public sealed record TemplateTable(string Key, string Name, IReadOnlyList<TemplateField> Fields);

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
    bool IsDetail = false)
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

    /// <summary>加總子表 <paramref name="childTable"/> 的欄位；<paramref name="sourceField"/> 等於連結欄位時代表計數。</summary>
    public static TemplateField Rollup(string key, string label, string childTable, string viaLink, string sourceField) =>
        new(key, label, TemplateFieldKind.Rollup, ViaLink: viaLink, SourceField: sourceField, ChildTable: childTable);
}

public sealed record TemplateFilter(string Field, string Operator, object? Value = null);
public sealed record TemplateSort(string Field, string Direction = "asc");
public sealed record TemplateFormat(string Field, string Operator, decimal Threshold);

public sealed record TemplateView(
    string Table,
    string Name,
    IReadOnlyList<TemplateFilter>? Filters = null,
    IReadOnlyList<TemplateSort>? Sorts = null,
    IReadOnlyList<TemplateFormat>? Formats = null);

/// <summary>範本附帶的「○○總覽」儀表板卡片；欄位以範本欄位代號表示，套用時換成實際 Id，經儀表板相同驗證。</summary>
public sealed record TemplateWidget(
    string Table,
    string Type,
    string Title,
    string Metric,
    string? Value = null,
    string? Group = null,
    IReadOnlyList<TemplateFilter>? Filters = null,
    string Size = "small");

/// <summary>範例資料中的連結值，指向同一範本裡先建立的另一筆範例資料。</summary>
public sealed record TemplateRef(string Table, string Row);

/// <param name="Ref">供其他列以 <see cref="TemplateRef"/> 引用；不需要時為 null。</param>
public sealed record TemplateRow(string Table, string? Ref, IReadOnlyDictionary<string, object?> Data);
