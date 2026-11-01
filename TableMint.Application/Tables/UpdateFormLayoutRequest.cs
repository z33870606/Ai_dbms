using TableMint.Domain.Tables;

namespace TableMint.Application.Tables;

public sealed record UpdateFormLayoutRequest(IReadOnlyList<FormLayoutItem>? Items, int ExpectedVersion);
