using TableMint.Application.Abstractions;

namespace TableMint.Application.Records;

/// <param name="Ids">以逗號分隔的 Record Id，最多 100 個；用於一次取回連結欄位指向的資料。</param>
/// <param name="SearchField">要做部分比對的文字欄位 Field Key，需與 <paramref name="Search"/> 一起提供。</param>
/// <param name="Search">不分大小寫的包含比對文字。</param>
public sealed record RecordListRequest(
    int Page = 1,
    int PageSize = 50,
    RecordSortBy SortBy = RecordSortBy.CreatedAt,
    SortDirection SortDirection = SortDirection.Descending,
    string? FilterField = null,
    string? FilterValue = null,
    string? Ids = null,
    string? SearchField = null,
    string? Search = null);
