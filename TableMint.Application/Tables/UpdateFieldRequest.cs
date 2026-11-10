using TableMint.Domain.Tables;

namespace TableMint.Application.Tables;

/// <param name="ReplaceLimits">true 時字數與數字上下限照送來的值整組取代（null＝不限）；false 時 null 表示不改。</param>
public sealed record UpdateFieldRequest(
    string? Label,
    int ExpectedVersion,
    bool? IsActive = null,
    int? MinLength = null,
    int? MaxLength = null,
    decimal? Min = null,
    decimal? Max = null,
    IReadOnlyList<SelectOption>? Options = null,
    bool? Required = null,
    TextFormat? Format = null,
    bool? IsDetail = null,
    bool ReplaceLimits = false);
