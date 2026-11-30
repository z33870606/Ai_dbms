namespace TableMint.Application.Tables;

public sealed record TableView(
    Guid Id,
    Guid TenantId,
    string Name,
    int SchemaVersion,
    int Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<FieldView> Fields,
    Guid? DisplayFieldId = null,
    IReadOnlyList<TableMint.Domain.Tables.FormLayoutItem>? FormLayout = null,
    bool ApprovalEnabled = false,
    IReadOnlyList<Guid>? HiddenTotalFieldIds = null,
    IReadOnlyList<Guid>? SummaryFieldIds = null);
