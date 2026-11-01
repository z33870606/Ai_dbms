namespace TableMint.Application.Tables;

/// <param name="Name">null 表示不改名稱。</param>
/// <param name="DisplayFieldId">有值時改用這個欄位代表一筆資料；<paramref name="ClearDisplayField"/> 為 true 時改回預設。</param>
public sealed record UpdateTableRequest(
    string? Name,
    int ExpectedVersion,
    Guid? DisplayFieldId = null,
    bool ClearDisplayField = false);
