using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class DashboardTests
{
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(
        TestDatabase.ConnectionString).Options);
    private sealed record Tenant(Guid TenantId) : ITenantContext;
    private sealed class Clock : IClock { public DateTimeOffset UtcNow => DateTimeOffset.UtcNow; }
    private static JsonElement J(object value) => JsonSerializer.SerializeToElement(value);

    // 12 筆工單：狀態 open／done 交錯，費用 100..1100（第 12 筆空白），用來核對全量統計、平均略過空白與分組。
    private static async Task<(Guid TenantId, TableView Table)> Seed()
    {
        await using var db = Db();
        await db.Database.MigrateAsync();
        var tenant = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO workspaces (\"Id\", \"Name\", \"CreatedAt\") VALUES ({tenant}, {"Dashboard tests"}, {DateTimeOffset.UtcNow})");
        var tables = new TableManagement(new PostgresTableRepository(db), new Tenant(tenant), new Clock());
        var table = await tables.CreateAsync(new CreateTableRequest("Work orders", [
            AddFieldRequest.Text("title", "Title", false, 1),
            AddFieldRequest.SingleSelect("status", "Status", false, 1, [new("open", "處理中", true), new("done", "已完成", true)]),
            AddFieldRequest.Number("fee", "Fee", false, 1, NumberMode.Decimal)]));
        var records = new RecordManagement(new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new DynamicValidator(), new EfUnitOfWork(db));
        for (var i = 1; i <= 12; i++)
            await records.CreateAsync(table.Id, new CreateRecordRequest(i == 12
                ? J(new { title = $"WO-{i}", status = "open" })
                : J(new { title = $"WO-{i}", status = i % 2 == 0 ? "done" : "open", fee = i * 100 })));
        return (tenant, table);
    }

    private static DashboardManagement Management(AppDbContext db, Guid tenant) =>
        new(new PostgresDashboardRepository(db), new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(tenant),
            new RecordManagement(new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new DynamicValidator(), new EfUnitOfWork(db)),
            new PostgresJobRoleRepository(db), FixedViewer.Admin,
            new ListHighlighting(new PostgresTableRepository(db), new PostgresRecordRepository(db), new Tenant(tenant)));

    private static DashboardWidget Kpi(Guid tableId, string metric = "count", Guid? value = null, IReadOnlyList<ViewFilter>? filters = null) =>
        new(Guid.NewGuid(), "kpi", "  KPI  ", tableId, filters, metric, value);

    [Fact]
    public async Task Widgets_aggregate_all_matching_rows_on_the_server_and_average_skips_blanks()
    {
        var (tenant, table) = await Seed();
        await using var db = Db();
        var status = table.Fields[1].Id; var fee = table.Fields[2].Id;
        var open = new ViewFilter(status, "eq", J("open"));
        var count = Kpi(table.Id, filters: [open]);
        var sum = Kpi(table.Id, "sum", fee);
        var avg = Kpi(table.Id, "avg", fee);
        var bar = new DashboardWidget(Guid.NewGuid(), "bar", "By status", table.Id, null, "sum", fee, status, "medium");
        var none = Kpi(table.Id, "avg", fee, [new(fee, "gt", J(5000))]);

        var results = await Management(db, tenant).ComputeAsync(new([count, sum, avg, bar, none]), default);

        Assert.Equal(7, results[0].Value); // 6 筆奇數＋1 筆空白費用，都是 open
        Assert.Equal(6600, results[1].Value);
        Assert.Equal(600, results[2].Value); // 6600 / 11，空白那筆不算
        Assert.Equal(11, results[2].Count);
        var groups = results[3].Groups!.ToDictionary(g => g.Key!);
        Assert.Equal(3600, groups["open"].Value);
        Assert.Equal(7, groups["open"].Count);
        Assert.Equal(3000, groups["done"].Value);
        Assert.Null(results[4].Value); // 沒有資料時平均是「無」，不是 0
        Assert.All(results, r => Assert.Null(r.ErrorCode));
    }

    // 老闆頁「待我核准」（第三批第 15 項）：數字卡與清單可以只算某個簽核狀態，點下去的清單是同樣那幾筆。
    [Fact]
    public async Task Number_cards_and_lists_can_count_only_one_approval_state()
    {
        var (tenant, table) = await Seed();
        await using var db = Db();
        var records = new RecordManagement(new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new DynamicValidator(), new EfUnitOfWork(db));
        var rows = (await records.ListAsync(table.Id, new(PageSize: 20))).Items.OrderBy(r => r.Data.GetProperty("title").GetString()).ToArray();
        var approvals = new PostgresApprovalRepository(db);
        foreach (var row in rows.Take(3))
            await approvals.TransitionAsync(tenant, table.Id, row.Id, new("submit", row.Version), "editor", false, default);
        var pending = Kpi(table.Id) with { ApprovalStates = ["pending"] };
        var all = Kpi(table.Id);
        var management = Management(db, tenant);

        var results = await management.ComputeAsync(new([pending, all]), default);
        Assert.Equal((3m, 12m), (results[0].Value!.Value, results[1].Value!.Value));

        // 存在頁面上照樣保留；點數字卡展開的清單也只有那 3 筆。
        var page = await management.SaveAsync(null, new SaveDashboardRequest("老闆", [pending]), default);
        Assert.Equal(["pending"], page.Widgets[0].ApprovalStates);
        Assert.Equal(3, (await management.QueryListAsync(page.Id, page.Widgets[0].Id, new(), default)).TotalCount);
        // 不認得的狀態照檢視的規則拒絕。
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            management.SaveAsync(null, new SaveDashboardRequest("錯的", [pending with { Id = Guid.NewGuid(), ApprovalStates = ["waiting"] }]), default));
    }

    [Fact]
    public async Task One_broken_widget_reports_its_own_error_without_failing_the_dashboard()
    {
        var (tenant, table) = await Seed();
        await using var db = Db();
        var tables = new TableManagement(new PostgresTableRepository(db), new Tenant(tenant), new Clock());
        var fee = table.Fields[2].Id;
        var good = Kpi(table.Id);
        var feeSum = Kpi(table.Id, "sum", fee);
        var (_, foreignTable) = await Seed();
        var foreign = Kpi(foreignTable.Id);
        var latest = await tables.GetAsync(table.Id);
        await tables.DeleteFieldAsync(table.Id, fee, latest!.Version);

        var results = await Management(db, tenant).ComputeAsync(new([good, feeSum, foreign]), default);

        Assert.Equal(12, results[0].Value);
        Assert.Equal("invalid_dashboard_widget", results[1].ErrorCode);
        Assert.Equal("table_not_found", results[2].ErrorCode); // 別的工作區的表等同不存在
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            Management(db, tenant).ComputeAsync(new(Enumerable.Range(0, 25).Select(_ => Kpi(table.Id)).ToArray()), default));
    }

    [Fact]
    public async Task Saving_validates_widgets_and_uses_versions_per_workspace()
    {
        var (tenant, table) = await Seed();
        await using var db = Db();
        var management = Management(db, tenant);
        var title = table.Fields[0].Id; var status = table.Fields[1].Id; var fee = table.Fields[2].Id;
        DashboardWidget[] invalid = [
            Kpi(table.Id) with { Type = "pie" },
            Kpi(table.Id) with { Title = " " },
            Kpi(table.Id) with { Size = "huge" },
            Kpi(table.Id, "sum"),
            Kpi(table.Id, "sum", title),
            Kpi(table.Id, "count", fee),
            Kpi(table.Id) with { GroupFieldId = status },
            new(Guid.NewGuid(), "bar", "No group", table.Id, null, "count"),
            new(Guid.NewGuid(), "bar", "Number group", table.Id, null, "count", null, fee),
            Kpi(table.Id, filters: [new(fee, "contains", J("1"))]),
        ];
        foreach (var widget in invalid)
            await Assert.ThrowsAsync<RequestValidationException>(() => management.SaveAsync(null, new("Bad", [widget]), default));
        await Assert.ThrowsAsync<NotFoundException>(() => management.SaveAsync(null, new("Bad", [Kpi(Guid.NewGuid())]), default));
        await Assert.ThrowsAsync<RequestValidationException>(() => management.SaveAsync(null, new(" ", []), default));
        var duplicate = Kpi(table.Id);
        await Assert.ThrowsAsync<RequestValidationException>(() => management.SaveAsync(null, new("Dup", [duplicate, duplicate]), default));

        var bar = new DashboardWidget(Guid.NewGuid(), "bar", "By status", table.Id, [new(fee, "gt", J(0))], "count", null, status, "large");
        var created = await management.SaveAsync(null, new("  工單總覽 ", [Kpi(table.Id), bar]), default);
        Assert.Equal("工單總覽", created.Name);
        Assert.Equal("KPI", created.Widgets[0].Title);

        await using var read = Db();
        var loaded = await Management(read, tenant).GetAsync(created.Id, default);
        Assert.Equal(new[] { "kpi", "bar" }, loaded.Widgets.Select(w => w.Type));
        Assert.Equal(status, loaded.Widgets[1].GroupFieldId);
        Assert.Equal("gt", loaded.Widgets[1].Filters!.Single().Operator);
        Assert.Empty(await Management(read, Guid.NewGuid()).ListAsync(null, default));
        await Assert.ThrowsAsync<NotFoundException>(() => Management(read, Guid.NewGuid()).GetAsync(created.Id, default));

        var reordered = new SaveDashboardRequest("工單總覽", [loaded.Widgets[1], loaded.Widgets[0]], 1);
        var updated = await management.SaveAsync(created.Id, reordered, default);
        Assert.Equal(2, updated.Version);
        await Assert.ThrowsAsync<ConflictException>(() => management.SaveAsync(created.Id, reordered, default));
        Assert.Equal("bar", (await Management(read, tenant).GetAsync(created.Id, default)).Widgets[0].Type);
        await Assert.ThrowsAsync<ConflictException>(() => management.DeleteAsync(created.Id, 1, default));
        await management.DeleteAsync(created.Id, 2, default);
        Assert.Empty(await management.ListAsync(null, default));
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
