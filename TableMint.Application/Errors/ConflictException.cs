namespace TableMint.Application.Errors;

public sealed class ConflictException(
    string code,
    string message,
    IReadOnlyDictionary<string, object?>? details = null) : Exception(message)
{
    public string Code { get; } = code;

    /// <summary>額外資訊（例如被哪張表、哪個欄位、幾筆資料連到），會原樣放進 Problem Details 讓前端組白話訊息。</summary>
    public IReadOnlyDictionary<string, object?> Details { get; } = details ?? new Dictionary<string, object?>();
}
