using TableMint.Domain.Tables;

namespace TableMint.Application.Presets;

public sealed record FieldPreset(
    Guid Id,
    string Label,
    FieldType Type,
    bool Required,
    NumberMode? NumberMode,
    IReadOnlyList<string> Options);

public sealed record SaveFieldPresetRequest(
    string? Label,
    FieldType Type,
    bool Required,
    NumberMode? NumberMode,
    IReadOnlyList<string>? Options);
