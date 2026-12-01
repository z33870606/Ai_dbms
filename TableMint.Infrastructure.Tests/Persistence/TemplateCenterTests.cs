using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Dashboards;
using TableMint.Application.Imports;
using TableMint.Application.JobRoles;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Templates;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class TemplateCenterTests
{
    internal static TemplateCenter Center(AppDbContext db, Guid tenant, ITransferReceiptStore? store = null)
    {
        var tables = Tables(db, tenant);
        var records = Records(db, tenant);
        var transaction = new EfUnitOfWork(db);
        var repository = new PostgresRecordRepository(db);
        var execution = new TransferExecution(new(tables, records, transaction),
            new(tables, records, repository, new Tenant(tenant), transaction),
            tables, store ?? new PostgresTransferReceiptStore(db), repository, new Tenant(tenant), transaction);
        var views = new SavedViewManagement(new PostgresViewRepository(db), new PostgresTableRepository(db), new Tenant(tenant));
        var jobRoles = new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(tenant));
        return new(tables, records, views, Pages(db, tenant), new PostgresDashboardRepository(db), jobRoles, execution, repository, new Tenant(tenant), transaction, new Clock(), new PostgresInboxRepository(db),
            new AutomationManagement(new PostgresAutomationStore(db), new PostgresTableRepository(db), new Tenant(tenant)));
    }

    internal static DashboardManagement Pages(AppDbContext db, Guid tenant, Application.JobRoles.IPageViewerContext? viewer = null) =>
        new(new PostgresDashboardRepository(db), new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(tenant),
            Records(db, tenant), new PostgresJobRoleRepository(db), viewer ?? FixedViewer.Admin,
            new ListHighlighting(new PostgresTableRepository(db), new PostgresRecordRepository(db), new Tenant(tenant)), new PostgresInboxRepository(db));

    private static Task<int> Count(AppDbContext db, string table, Guid tenant) => (table switch
    {
        "tables" => db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM tables WHERE \"TenantId\" = {tenant}"),
        "records" => db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM records WHERE \"TenantId\" = {tenant}"),
        "views" => db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM views WHERE \"TenantId\" = {tenant}"),
        "dashboards" => db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM dashboards WHERE \"TenantId\" = {tenant}"),
        _ => throw new ArgumentOutOfRangeException(nameof(table)),
    }).SingleAsync();

    private static async Task<IReadOnlyList<RecordView>> Rows(AppDbContext db, Guid tenant, TableView table) =>
        await ImportRelations.ReadAllAsync(Records(db, tenant), table.Id, 500, default);

    private static TableView Named(IReadOnlyList<TableView> tables, string name) => tables.Single(table => table.Name == name);

    [Fact]
    public async Task Templates_mark_only_ownership_links_as_details_and_the_flag_round_trips()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var center = Center(db, tenant);
        foreach (var template in TemplateCatalog.All)
            await center.ApplyAsync(template.Key, new(Guid.NewGuid()), default);
        var management = Tables(db, tenant);
        var tables = await management.ListAsync();
        var details = tables
            .SelectMany(table => table.Fields
                .Where(field => field.Type is Domain.Tables.FieldType.Link && field.IsDetail)
                .Select(field => $"{table.Name}.{field.FieldKey}"))
            .ToHashSet();
        Assert.Equal(new HashSet<string> { "出貨明細.shipment_id", "報名紀錄.event_id", "維修項目.ticket_id", "訂單明細.order_id", "進貨明細.purchase_id" }, details);
        Assert.All(tables.SelectMany(table => table.Fields).Where(field => field.Type is not Domain.Tables.FieldType.Link),
            field => Assert.False(field.IsDetail));

        // 關掉其中一個再重新讀取：存進 PostgreSQL 後仍是新的值。
        var items = Named(tables, "維修項目");
        var link = items.Fields.Single(field => field.FieldKey == "ticket_id");
        await management.UpdateFieldAsync(items.Id, link.Id, new UpdateFieldRequest(null, items.Version, IsDetail: false));
        db.ChangeTracker.Clear();
        var reloaded = await Tables(db, tenant).GetAsync(items.Id);
        Assert.False(reloaded!.Fields.Single(field => field.Id == link.Id).IsDetail);
    }

    [Fact]
    public async Task Each_template_builds_tables_formulas_views_and_samples_in_one_go()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var center = Center(db, tenant);
        foreach (var template in TemplateCatalog.All)
            await center.ApplyAsync(template.Key, new(Guid.NewGuid()), default);
        var tables = await Tables(db, tenant).ListAsync();
        Assert.Equal(TemplateCatalog.All.Sum(template => template.Tables.Count), tables.Count);
        Assert.Equal(TemplateCatalog.All.Sum(template => template.Views.Count), await Count(db, "views", tenant));
        Assert.Equal(TemplateCatalog.All.Sum(template => template.SampleRows.Count), await Count(db, "records", tenant));

        var order = (await Rows(db, tenant, Named(tables, "訂單主檔"))).Single(row => row.Data.GetProperty("order_no").GetString() == "ORD20260100");
        Assert.Equal(2689m, order.Data.GetProperty("total_amount").GetDecimal());

        var tickets = Named(tables, "維修工單");
        Assert.Equal(["ticket_no", "reported_on", "customer_id", "customer_phone", "equipment_id", "equipment_model", "issue", "priority", "technician", "status", "total_cost"],
            tickets.Fields.Select(field => field.FieldKey));
        var ticket = (await Rows(db, tenant, tickets)).Single(row => row.Data.GetProperty("ticket_no").GetString() == "WO-2026-001");
        Assert.Equal(2000m, ticket.Data.GetProperty("total_cost").GetDecimal());
        Assert.Equal("商用冷藏櫃 RC-500", ticket.Lookups["equipment_model"]);

        var events = Named(tables, "活動");
        Assert.Equal(["title", "event_date", "venue", "capacity", "fee", "registered", "remaining", "paid_total"], events.Fields.Select(field => field.FieldKey));
        var workshop = (await Rows(db, tenant, events)).Single(row => row.Data.GetProperty("title").GetString() == "資料整理工作坊");
        Assert.Equal(3m, workshop.Data.GetProperty("registered").GetDecimal());
        Assert.Equal(17m, workshop.Data.GetProperty("remaining").GetDecimal());
        Assert.Equal(1000m, workshop.Data.GetProperty("paid_total").GetDecimal());

        var savedViews = await new SavedViewManagement(new PostgresViewRepository(db), new PostgresTableRepository(db), new Tenant(tenant)).ListAsync(tickets.Id, default);
        Assert.Equal(["未完修工單", "高優先待處理"], savedViews.Select(view => view.Name).Order(StringComparer.Ordinal));

        // 每個範本附一個「○○總覽」頁面（進銷存另有總覽、倉管頁、出貨頁），卡片指向剛建立的表與欄位，且能照常計算。
        var management = Pages(db, tenant);
        var boards = await management.ListAsync(null, default);
        Assert.Equal(["倉管頁", "出貨頁", "業務頁", "活動報名總覽", "維修工單總覽", "總覽", "老闆頁", "訂單總覽"], boards.Select(board => board.Name).Order(StringComparer.Ordinal));
        var repairs = boards.Single(board => board.Name == "維修工單總覽");
        Assert.All(repairs.Widgets, widget => Assert.Equal(tickets.Id, widget.TableId));
        var results = await management.ComputeAsync(new(repairs.Widgets), default);
        Assert.All(results, result => Assert.Null(result.ErrorCode));
        Assert.Equal(1, results[0].Value); // 待派工：WO-2026-003
        Assert.Equal(6300m, results[2].Groups!.Sum(group => group.Value));
    }

    [Fact]
    public async Task Conflicting_names_get_one_shared_suffix_and_preview_reports_it()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var center = Center(db, tenant);
        await Tables(db, tenant).CreateAsync(new("參加者"));
        Assert.Equal("2", (await center.ListAsync(default)).Single(template => template.Key == "events").NameSuffix);
        Assert.Null((await center.ListAsync(default)).Single(template => template.Key == "repairs").NameSuffix);

        var main = await center.ApplyAsync("events", new(Guid.NewGuid(), IncludeSampleData: false), default);
        Assert.Equal("報名紀錄 2", main.Name);
        var names = (await Tables(db, tenant).ListAsync()).Select(table => table.Name).ToHashSet();
        Assert.Superset(new HashSet<string> { "參加者", "活動 2", "參加者 2", "報名紀錄 2" }, names);
        Assert.Equal(0, await Count(db, "records", tenant));
        Assert.Equal(3, await Count(db, "views", tenant));

        var preview = (await center.ListAsync(default)).Single(template => template.Key == "events");
        Assert.Equal("3", preview.NameSuffix);
        Assert.Equal("報名紀錄 3", preview.MainTable);
    }

    [Fact]
    public async Task Replay_returns_first_result_and_changed_retry_conflicts()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var key = Guid.NewGuid();
        async Task<TableView> Run()
        {
            await using var separate = Db();
            return await Center(separate, tenant).ApplyAsync("repairs", new(key), default);
        }
        var results = await Task.WhenAll(Run(), Run());
        Assert.Equal(results[0].Id, results[1].Id);
        Assert.Equal(4, (await Tables(db, tenant).ListAsync()).Count);
        Assert.Equal(1, await Count(db, "dashboards", tenant));
        var changed = await Assert.ThrowsAsync<ConflictException>(() => Center(db, tenant).ApplyAsync("repairs", new(key, false), default));
        Assert.Equal("transfer_operation_changed", changed.Code);
        var missing = await Assert.ThrowsAsync<RequestValidationException>(() => Center(db, tenant).ApplyAsync("repairs", new(null), default));
        Assert.Equal("template_operation_required", missing.Code);
        await Assert.ThrowsAsync<NotFoundException>(() => Center(db, tenant).ApplyAsync("nope", new(Guid.NewGuid()), default));
    }

    private sealed class FailReceiptSave(AppDbContext db) : ITransferReceiptStore
    {
        public Task<TransferReceipt?> FindAsync(Guid tenant, Guid key, CancellationToken token) =>
            new PostgresTransferReceiptStore(db).FindAsync(tenant, key, token);
        public Task SaveAsync(Guid tenant, TransferReceipt receipt, CancellationToken token) =>
            throw new InvalidOperationException("Simulated receipt failure");
    }

    [Fact]
    public async Task Failure_after_all_writes_rolls_back_everything_and_same_key_can_retry()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var key = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Center(db, tenant, new FailReceiptSave(db)).ApplyAsync("orders", new(key), default));
        Assert.Equal(0, await Count(db, "tables", tenant));
        Assert.Equal(0, await Count(db, "records", tenant));
        Assert.Equal(0, await Count(db, "views", tenant));
        Assert.Equal(0, await Count(db, "dashboards", tenant));
        var main = await Center(db, tenant).ApplyAsync("orders", new(key), default);
        Assert.Equal("訂單主檔", main.Name);
        Assert.Equal(4, await Count(db, "tables", tenant));
        Assert.Equal(1, await Count(db, "dashboards", tenant));
    }

    [Fact]
    public async Task Invalid_step_midway_rolls_back_earlier_tables_and_rows()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var orders = TemplateCatalog.Find("orders")!;
        var broken = orders with { Views = [new("orders", "壞掉的檢視", [new("order_date", "contains", "2026")])] };
        var error = await Assert.ThrowsAsync<RequestValidationException>(() => Center(db, tenant).CreateAsync(broken, true, default));
        Assert.Equal("invalid_view_query", error.Code);
        Assert.Equal(0, await Count(db, "tables", tenant));
        Assert.Equal(0, await Count(db, "records", tenant));
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Invalid_dashboard_card_rolls_back_the_whole_template()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var orders = TemplateCatalog.Find("orders")!;
        var broken = orders with { Dashboard = [new("orders", "kpi", "壞掉的卡片", "sum", "order_no")] };
        var error = await Assert.ThrowsAsync<RequestValidationException>(() => Center(db, tenant).CreateAsync(broken, true, default));
        Assert.Equal("invalid_dashboard_widget", error.Code);
        Assert.Equal(0, await Count(db, "tables", tenant));
        Assert.Equal(0, await Count(db, "views", tenant));
        Assert.Equal(0, await Count(db, "dashboards", tenant));
    }
}
