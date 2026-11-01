namespace TableMint.Domain.Tables;

/// <summary>Presentation metadata only: a field or a full-width section heading.</summary>
public sealed record FormLayoutItem(Guid? FieldId = null, int Width = 1, string? Title = null);
