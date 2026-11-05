using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Application.Dashboards;

// 儀表板只保存「看哪張表、怎麼算」的設定；數字一律在讀取時由後端沿用報表查詢重新計算，不快取也不寫回資料。
public sealed record DashboardWidget(Guid Id, string Type, string Title, Guid TableId, IReadOnlyList<ViewFilter>? Filters,
    string Metric, Guid? ValueFieldId = null, Guid? GroupFieldId = null, string Size = "small");
public sealed record Dashboard(Guid Id, Guid TenantId, string Name, IReadOnlyList<DashboardWidget> Widgets, int Version);
public sealed record SaveDashboardRequest(string? Name, IReadOnlyList<DashboardWidget>? Widgets, int ExpectedVersion = 0);
public sealed record DashboardDataRequest(IReadOnlyList<DashboardWidget>? Widgets);
public sealed record WidgetGroup(string? Key, long Count, decimal? Value);
public sealed record WidgetResult(Guid WidgetId, long? Count, decimal? Value, IReadOnlyList<WidgetGroup>? Groups, string? ErrorCode = null, string? Error = null);

public interface IDashboardRepository
{
    Task<IReadOnlyList<Dashboard>> ListAsync(Guid tenantId, CancellationToken token);
    Task<Dashboard?> GetAsync(Guid tenantId, Guid id, CancellationToken token);
    Task SaveAsync(Dashboard dashboard, bool create, CancellationToken token);
    Task DeleteAsync(Guid tenantId, Guid id, int version, CancellationToken token);
}

public sealed class DashboardManagement(IDashboardRepository dashboards, ITableRepository tables, IReportRepository reports, ITenantContext tenant)
{
    public const int MaxWidgets = 24;
    private const int MaxText = 100;

    public Task<IReadOnlyList<Dashboard>> ListAsync(CancellationToken token) => dashboards.ListAsync(tenant.TenantId, token);

    public async Task<Dashboard> GetAsync(Guid id, CancellationToken token) =>
        await dashboards.GetAsync(tenant.TenantId, id, token) ?? throw new NotFoundException("dashboard_not_found", "Dashboard was not found.");

    public async Task<Dashboard> SaveAsync(Guid? id, SaveDashboardRequest request, CancellationToken token)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxText)
            throw new RequestValidationException("invalid_dashboard_name", "Dashboard name must contain 1 to 100 characters.");
        var widgets = request.Widgets ?? [];
        if (widgets.Count > MaxWidgets) throw Invalid($"A dashboard can contain at most {MaxWidgets} widgets.");
        if (widgets.Any(w => w is null || w.Id == Guid.Empty) || widgets.Select(w => w.Id).Distinct().Count() != widgets.Count)
            throw Invalid("Widgets need distinct ids.");
        var normalized = new List<DashboardWidget>();
        foreach (var widget in widgets) normalized.Add((await ResolveAsync(widget, token)).Widget);
        if (id is not null)
        {
            var existing = await dashboards.GetAsync(tenant.TenantId, id.Value, token)
                ?? throw new NotFoundException("dashboard_not_found", "Dashboard was not found.");
            if (existing.Version != request.ExpectedVersion) throw new ConflictException("dashboard_version_conflict", "Dashboard has changed.");
        }
        var dashboard = new Dashboard(id ?? Guid.NewGuid(), tenant.TenantId, name, normalized, id is null ? 1 : request.ExpectedVersion + 1);
        await dashboards.SaveAsync(dashboard, id is null, token);
        return dashboard;
    }

    public async Task DeleteAsync(Guid id, int version, CancellationToken token)
    {
        _ = await GetAsync(id, token);
        await dashboards.DeleteAsync(tenant.TenantId, id, version, token);
    }

    // 已保存或編輯中的元件都走這裡；單一元件失效（表被刪、欄位停用、分組過多）只標記該元件，不讓整頁失敗。
    public async Task<IReadOnlyList<WidgetResult>> ComputeAsync(DashboardDataRequest request, CancellationToken token)
    {
        var widgets = request.Widgets ?? [];
        if (widgets.Count > MaxWidgets) throw Invalid($"At most {MaxWidgets} widgets can be calculated at once.");
        var results = new List<WidgetResult>();
        foreach (var widget in widgets)
        {
            if (widget is null) throw Invalid("Widget cannot be null.");
            try
            {
                var resolved = await ResolveAsync(widget, token);
                var report = await reports.AggregateAsync(tenant.TenantId, widget.TableId, resolved.Query, resolved.ValueKey, resolved.GroupKey, token);
                var metric = resolved.Widget.Metric;
                results.Add(new(widget.Id, report.Count, Value(metric, report.Count, report.Sum),
                    resolved.GroupKey is null ? null : report.Groups.Select(g => new WidgetGroup(g.Key, g.Count, Value(metric, g.Count, g.Sum))).ToArray()));
            }
            catch (Exception error) when (error is RequestValidationException or NotFoundException)
            {
                var (code, message) = error switch
                {
                    RequestValidationException v => (v.Code, v.Message),
                    NotFoundException n => (n.Code, n.Message),
                    _ => ("error", error.Message),
                };
                results.Add(new(widget.Id, null, null, null, code, message));
            }
        }
        return results;
    }

    private static decimal? Value(string metric, long count, decimal? sum) => metric switch
    {
        "count" => count,
        "sum" => sum ?? 0,
        _ => count == 0 ? null : decimal.Round((sum ?? 0) / count, 4),
    };

    private async Task<(DashboardWidget Widget, ValidatedQuery Query, string? ValueKey, string? GroupKey)> ResolveAsync(DashboardWidget widget, CancellationToken token)
    {
        if (widget.Type is not ("kpi" or "bar")) throw Invalid("Widget type must be kpi or bar.");
        var title = widget.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > MaxText) throw Invalid("Widget title must contain 1 to 100 characters.");
        if (widget.Size is not ("small" or "medium" or "large")) throw Invalid("Widget size must be small, medium or large.");
        if (widget.Metric is not ("count" or "sum" or "avg")) throw Invalid("Widget metric must be count, sum or avg.");
        var table = await tables.GetAsync(tenant.TenantId, widget.TableId, token)
            ?? throw new NotFoundException("table_not_found", "The widget's table was not found.");
        var filters = widget.Filters ?? [];
        var query = ViewQueryRules.Validate(table, new ViewDefinition(filters));

        string? valueKey = null;
        if (widget.Metric == "count")
        {
            if (widget.ValueFieldId is not null) throw Invalid("Count widgets do not use a value field.");
        }
        else
        {
            var field = table.Fields.SingleOrDefault(f => f.Id == widget.ValueFieldId && f.IsActive && f.Type is FieldType.Number or FieldType.Formula)
                ?? throw Invalid("Sum and average need an active number or formula field of this table.");
            valueKey = field.FieldKey;
            // 平均只算有值的資料；空白不當 0，否則會把平均拉低。
            if (widget.Metric == "avg") query = query with { Filters = [.. query.Filters, new QueryFilter(field.FieldKey, field.Type, "notEmpty", null)] };
        }

        string? groupKey = null;
        if (widget.Type == "kpi")
        {
            if (widget.GroupFieldId is not null) throw Invalid("KPI widgets do not use a grouping field.");
        }
        else
        {
            var field = table.Fields.SingleOrDefault(f => f.Id == widget.GroupFieldId && f.IsActive && f.Type is FieldType.Text or FieldType.SingleSelect or FieldType.Link or FieldType.Date)
                ?? throw Invalid("Bar charts need an active text, select, link or date field of this table to group by.");
            groupKey = field.FieldKey;
        }
        return (widget with { Title = title, Filters = filters }, query, valueKey, groupKey);
    }

    private static RequestValidationException Invalid(string message) => new("invalid_dashboard_widget", message);
}
