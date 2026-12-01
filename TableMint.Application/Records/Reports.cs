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
// 格線底部合計列：同一組檢視條件下，一次算多個數字欄的全部資料合計。
public sealed record TotalsRequest(ViewDefinition? Definition, IReadOnlyList<Guid>? FieldIds);
public sealed record TotalsResult(long Count, IReadOnlyDictionary<Guid, decimal> Sums);
public sealed record ReportTotals(long Count, IReadOnlyList<decimal> Sums);
public interface IReportRepository
{
    /// <param name="groupByMonth">分組欄是日期時依月份（yyyy-MM）分組，依月份由舊到新排（頁面長條圖的趨勢）。</param>
    Task<ReportResult> AggregateAsync(Guid tenantId, Guid tableId, ValidatedQuery query, string? sumKey, string? groupKey, CancellationToken token, bool groupByMonth = false);
    /// <summary>Sums are returned in the same order as <paramref name="sumKeys"/>.</summary>
    Task<ReportTotals> TotalsAsync(Guid tenantId, Guid tableId, ValidatedQuery query, IReadOnlyList<string> sumKeys, CancellationToken token);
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

    public const int MaxTotalFields = 50;

    public async Task<TotalsResult> TotalsAsync(Guid tableId, TotalsRequest request, CancellationToken token)
    {
        var table = await tables.GetAsync(tenant.TenantId, tableId, token) ?? throw new NotFoundException("table_not_found", "Table was not found.");
        var query = ViewQueryRules.Validate(table, request.Definition ?? new ViewDefinition());
        var ids =(request.FieldIds ?? []).Distinct().ToList();
        if (ids.Count > MaxTotalFields)
            throw new RequestValidationException("too_many_total_fields", $"At most {MaxTotalFields} fields can be totaled at once.");
        var fields = ids.Select(id => table.Fields.SingleOrDefault(f => f.Id == id && f.IsActive && f.Type is (FieldType.Number or FieldType.Formula))
            ?? throw new RequestValidationException("invalid_report_field", "Only active number or formula fields can be totaled.")).ToList();
        var totals = await reports.TotalsAsync(tenant.TenantId, tableId, query, fields.Select(f => f.FieldKey).ToList(), token);
        return new(totals.Count, fields.Select((f, i) => (f.Id, totals.Sums[i])).ToDictionary(p => p.Id, p => p.Item2));
    }
}
