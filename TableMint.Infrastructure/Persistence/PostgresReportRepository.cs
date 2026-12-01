using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresReportRepository(AppDbContext db) : IReportRepository
{
    public async Task<ReportResult> AggregateAsync(Guid tenantId, Guid tableId, ValidatedQuery query, string? sumKey, string? groupKey, CancellationToken token, bool groupByMonth = false)
    {
        var sql = new ViewQuerySql(tenantId, tableId, query with { Sorts = [] });
        var sum = sumKey is null ? "NULL::numeric" : $"COALESCE(SUM({sql.Expression(sumKey, FieldType.Number)}),0)";
        var group = groupKey is null ? "NULL::text" : sql.Expression(groupKey, FieldType.Text);
        if (groupKey is not null && groupByMonth) group = $"substring({group} from 1 for 7)";
        // Totals and groups come from one PostgreSQL statement/snapshot and never use list pagination.
        var command = $"SELECT {group} AS \"Key\", COUNT(*) AS \"Count\", {sum} AS \"Sum\" FROM records WHERE {sql.Where}";
        if (groupKey is not null) command += groupByMonth
            ? $" GROUP BY {group} ORDER BY {group} ASC NULLS LAST LIMIT 201"
            : $" GROUP BY {group} ORDER BY COUNT(*) DESC, {group} ASC NULLS LAST LIMIT 201";
        var groups = await db.Database.SqlQueryRaw<ReportGroup>(command, sql.Parameters.ToArray()).ToListAsync(token);
        if (groups.Count > 200) throw new RequestValidationException("too_many_report_groups", "More than 200 groups. Add filters or choose another grouping field.");
        return new(groups.Sum(g => g.Count), sumKey is null ? null : groups.Sum(g => g.Sum ?? 0), groupKey is null ? [] : groups);
    }

    public async Task<ReportTotals> TotalsAsync(Guid tenantId, Guid tableId, ValidatedQuery query, IReadOnlyList<string> sumKeys, CancellationToken token)
    {
        if (sumKeys.Count == 0) return new((await AggregateAsync(tenantId, tableId, query, null, null, token)).Count, []);
        var sql = new ViewQuerySql(tenantId, tableId, query with { Sorts = [] });
        // One scan: each record is unpivoted into (column index, value) rows, then summed per column.
        var values = string.Join(", ", sumKeys.Select((key, index) => $"({sql.Parameter(index.ToString())}::text, {sql.Expression(key, FieldType.Number)})"));
        var command = $"SELECT x.k AS \"Key\", COUNT(*) AS \"Count\", COALESCE(SUM(x.v),0) AS \"Sum\" FROM records CROSS JOIN LATERAL (VALUES {values}) AS x(k, v) WHERE {sql.Where} GROUP BY x.k";
        var rows = await db.Database.SqlQueryRaw<ReportGroup>(command, sql.Parameters.ToArray()).ToListAsync(token);
        var sums = sumKeys.Select((_, index) => rows.FirstOrDefault(r => r.Key == index.ToString())?.Sum ?? 0).ToList();
        return new(rows.FirstOrDefault()?.Count ?? 0, sums);
    }
}
