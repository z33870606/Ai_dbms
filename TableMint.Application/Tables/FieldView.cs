using TableMint.Domain.Tables;

namespace TableMint.Application.Tables;

public sealed record FieldView(
    Guid Id,
    string FieldKey,
    string Label,
    FieldType Type,
    bool Required,
    int Position,
    bool IsActive,
    int? MinLength,
    int? MaxLength,
    TextFormat? TextFormat,
    NumberMode? NumberMode,
    decimal? Min,
    decimal? Max,
    IReadOnlyList<SelectOption> Options,
    Guid? LinkedTableId = null,
    Guid? LookupSourceFieldId = null,
    Guid? LookupTargetFieldId = null,
    string? Expression = null,
    Guid? RollupLinkFieldId = null,
    Guid? RollupSourceFieldId = null,
    bool IsDetail = false,
    int? Decimals = null,
    RollupOptions? Rollup = null);
