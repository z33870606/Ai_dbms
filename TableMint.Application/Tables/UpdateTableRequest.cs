namespace TableMint.Application.Tables;

/// <param name="Name">null 表示不改名稱。</param>
/// <param name="HiddenTotalFieldIds">有值時整份取代「底部不顯示合計」的數字欄清單。</param>
/// <param name="SummaryFieldIds">有值時整份取代資料區清單的摘要欄位（最多 4 個，加上名稱欄共 5 欄）；空清單＝改回自動挑選。</param>
/// <param name="ApprovalEnabled">有值時開啟或關閉這張表的簽核（關閉只擋新的送審）。</param>
/// <param name="DisplayFieldId">有值時改用這個欄位代表一筆資料；<paramref name="ClearDisplayField"/> 為 true 時改回預設。</param>
public sealed record UpdateTableRequest(
    string? Name,
    int ExpectedVersion,
    Guid? DisplayFieldId = null,
    bool ClearDisplayField = false,
    bool? ApprovalEnabled = null,
    IReadOnlyList<Guid>? HiddenTotalFieldIds = null,
    IReadOnlyList<Guid>? SummaryFieldIds = null);
