using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.Records;
namespace TableMint.WebApi.Tests;

// 記憶體工廠只驗證 API 授權與工作區隔離；實際聚合數字由 Infrastructure 的 DashboardTests 對 PostgreSQL 驗證。
internal sealed class InMemoryDashboardRepository : IDashboardRepository
{
    private readonly Dictionary<Guid, Dashboard> dashboards = [];
    public Task<IReadOnlyList<Dashboard>> ListAsync(Guid tenantId, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<Dashboard>>(dashboards.Values.Where(d => d.TenantId == tenantId).OrderBy(d => d.Name).ToArray());
    public Task<Dashboard?> GetAsync(Guid tenantId, Guid id, CancellationToken token) =>
        Task.FromResult(dashboards.TryGetValue(id, out var d) && d.TenantId == tenantId ? d : null);
    public Task SaveAsync(Dashboard dashboard, bool create, CancellationToken token)
    {
        if (!create && (!dashboards.TryGetValue(dashboard.Id, out var previous) || previous.Version != dashboard.Version - 1))
            throw new ConflictException("dashboard_version_conflict", "Dashboard has changed.");
        dashboards[dashboard.Id] = dashboard; return Task.CompletedTask;
    }
    public Task DeleteAsync(Guid tenantId, Guid id, int version, CancellationToken token)
    {
        if (!dashboards.TryGetValue(id, out var d) || d.TenantId != tenantId || d.Version != version)
            throw new ConflictException("dashboard_version_conflict", "Dashboard has changed.");
        dashboards.Remove(id); return Task.CompletedTask;
    }
    public Task ReorderAsync(Guid tenantId, IReadOnlyList<Guid> ids, CancellationToken token)
    {
        var mine = dashboards.Values.Where(d => d.TenantId == tenantId).Select(d => d.Id).ToHashSet();
        if (ids.Count != mine.Count || !ids.All(mine.Contains))
            throw new ConflictException("page_order_changed", "Pages have changed.");
        for (var i = 0; i < ids.Count; i++) dashboards[ids[i]] = dashboards[ids[i]] with { Position = i };
        return Task.CompletedTask;
    }
}

internal sealed class FixedReportRepository : IReportRepository
{
    public Task<ReportResult> AggregateAsync(Guid tenantId, Guid tableId, ValidatedQuery query, string? sumKey, string? groupKey, CancellationToken token, bool groupByMonth = false) =>
        Task.FromResult(new ReportResult(3, sumKey is null ? null : 30, groupKey is null ? [] : [new ReportGroup { Key = "a", Count = 3, Sum = 30 }]));
    public Task<ReportTotals> TotalsAsync(Guid tenantId, Guid tableId, ValidatedQuery query, IReadOnlyList<string> sumKeys, CancellationToken token) =>
        Task.FromResult(new ReportTotals(3, sumKeys.Select(_ => 30m).ToList()));
}
