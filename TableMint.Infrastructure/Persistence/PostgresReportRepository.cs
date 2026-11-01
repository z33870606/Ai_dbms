using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresReportRepository(AppDbContext db) : IReportRepository
{
    public async Task<ReportResult> AggregateAsync(Guid tenantId, Guid tableId, ValidatedQuery query, string? sumKey, string? groupKey, CancellationToken token)
    {
        var sql = new ViewQuerySql(tenantId, tableId, query with { Sorts = [] });
        var sum = sumKey is null ? "NULL::numeric" : $"COALESCE(SUM({sql.Expression(sumKey, FieldType.Number)}),0)";
        var group = groupKey is null ? "NULL::text" : sql.Expression(groupKey, FieldType.Text);
        // Totals and groups come from one PostgreSQL statement/snapshot and never use list pagination.
        var command = $"SELECT {group} AS \"Key\", COUNT(*) AS \"Count\", {sum} AS \"Sum\" FROM records WHERE {sql.Where}";
        if (groupKey is not null) command += $" GROUP BY {group} ORDER BY COUNT(*) DESC, {group} ASC NULLS LAST LIMIT 201";
        var groups = await db.Database.SqlQueryRaw<ReportGroup>(command, sql.Parameters.ToArray()).ToListAsync(token);
        if (groups.Count > 200) throw new RequestValidationException("too_many_report_groups", "More than 200 groups. Add filters or choose another grouping field.");
        return new(groups.Sum(g => g.Count), sumKey is null ? null : groups.Sum(g => g.Sum ?? 0), groupKey is null ? [] : groups);
    }
}
