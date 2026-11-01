using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

public sealed record ReportRequest(ViewDefinition? Definition, Guid? SumFieldId = null, Guid? GroupFieldId = null);
public sealed class ReportGroup
{
    public string? Key { get; set; }
    public long Count { get; set; }
    public decimal? Sum { get; set; }
}
public sealed record ReportResult(long Count, decimal? Sum, IReadOnlyList<ReportGroup> Groups);
public interface IReportRepository
{
    Task<ReportResult> AggregateAsync(Guid tenantId, Guid tableId, ValidatedQuery query, string? sumKey, string? groupKey, CancellationToken token);
}
public sealed class ReportManagement(ITableRepository tables, IReportRepository reports, ITenantContext tenant)
{
    public async Task<ReportResult> RunAsync(Guid tableId, ReportRequest request, CancellationToken token)
    {
        var table = await tables.GetAsync(tenant.TenantId, tableId, token) ?? throw new NotFoundException("table_not_found", "Table was not found.");
        var query = ViewQueryRules.Validate(table, request.Definition);
        string? Key(Guid? id, bool numeric)
        {
            if (id is null) return null;
            var field = table.Fields.SingleOrDefault(f => f.Id == id && f.IsActive);
            if (field is null || (numeric ? field.Type is not (FieldType.Number or FieldType.Formula) : field.Type is not (FieldType.Text or FieldType.SingleSelect or FieldType.Link or FieldType.Date)))
                throw new RequestValidationException("invalid_report_field", "Invalid aggregate or grouping field.");
            return field.FieldKey;
        }
        return await reports.AggregateAsync(tenant.TenantId, tableId, query, Key(request.SumFieldId, true), Key(request.GroupFieldId, false), token);
    }
}
