namespace TableMint.Application.Tables;

/// <summary>
/// 同一張表一次新增多個欄位。Lookup 可以用同一批裡剛建立的 Link 欄位代碼，不必先知道它的 Id。
/// </summary>
public sealed record BatchFieldSpec(AddFieldRequest Request, string? LookupSourceFieldKey);
