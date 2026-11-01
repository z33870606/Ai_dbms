using System.Text.Json;

namespace TableMint.Application.Abstractions;

public enum RecordSortBy
{
    CreatedAt,
    UpdatedAt,
}

public enum SortDirection
{
    Ascending,
    Descending,
}

/// <param name="SearchText">原始搜尋文字；萬用字元跳脫由 Repository 負責。</param>
public sealed record RecordQuery(
    int Page,
    int PageSize,
    RecordSortBy SortBy = RecordSortBy.CreatedAt,
    SortDirection SortDirection = SortDirection.Descending,
    string? FilterFieldKey = null,
    JsonElement? FilterValue = null,
    IReadOnlyList<Guid>? Ids = null,
    string? SearchFieldKey = null,
    string? SearchText = null,
    TableMint.Application.Records.ValidatedQuery? Advanced = null);
