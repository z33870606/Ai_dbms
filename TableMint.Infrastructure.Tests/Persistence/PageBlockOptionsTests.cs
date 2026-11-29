using System.Text.Json;
using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.JobRoles;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>
/// 頁面只放工作需要的東西：明細可以是唯讀摘要（只顯示選定欄位）、清單欄名可以改短、可以依條件標色、
/// 摘要上可以有按鈕（例如「標為已出貨」），按了走一般的驗證、版本與交易。
/// </summary>
public sealed class PageBlockOptionsTests
{
    private sealed record Fixture(Guid Tenant, TableView Products, TableView Orders, TableView Lines);

    // 商品（庫存）← 出貨明細（數量）→ 出貨單（狀態）。
    private static async Task<Fixture> SeedAsync(AppDbContext db)
    {
        var tenant = await Seed(db);
        var tables = Tables(db, tenant);
        var products = await tables.CreateAsync(new("商品", [
            AddFieldRequest.Text("name", "名稱", false, 1),
            AddFieldRequest.Number("on_hand", "現有庫存", false, 1, NumberMode.Integer)]));
        var orders = await tables.CreateAsync(new("出貨單", [
            AddFieldRequest.Text("no", "單號", false, 1),
            AddFieldRequest.SingleSelect("status", "狀態", false, 1, [new("pending", "待出貨", true), new("shipped", "已出貨", true), new("old", "舊狀態", false)])]));
        var lines = await tables.CreateAsync(new("出貨明細", [
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer),
            AddFieldRequest.Text("note", "備註", false, 1)]));
        lines = await tables.AddFieldAsync(lines.Id, AddFieldRequest.Link("product", "商品", false, lines.Version, products.Id));
        lines = await tables.AddFieldAsync(lines.Id, AddFieldRequest.Link("order", "出貨單", false, lines.Version, orders.Id, isDetail: true));
        return new(tenant, products, orders, lines);
    }

    private static Guid F(TableView table, string key) => table.Fields.Single(f => f.FieldKey == key).Id;

    private static DashboardWidget OrdersList(Fixture f, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), "list", "要出貨的單", f.Orders.Id, null, "count", Size: "small");

    private static DashboardWidget Summary(Fixture f, Guid follow, IReadOnlyList<BlockAction>? actions = null, IReadOnlyList<Guid>? fields = null) =>
        new(Guid.NewGuid(), "detail", "撿貨單", f.Orders.Id, null, "count", Size: "wide", VisibleFieldIds: fields ?? [F(f.Orders, "no"), F(f.Orders, "status")],
            FollowWidgetId: follow, DetailMode: "summary", Actions: actions);

    private static DashboardWidget Items(Fixture f, Guid follow, IReadOnlyList<ListHighlight>? highlights = null, IReadOnlyList<ColumnLabel>? labels = null) =>
        new(Guid.NewGuid(), "list", "品項", f.Lines.Id, null, "count", Size: "wide", VisibleFieldIds: [F(f.Lines, "product"), F(f.Lines, "qty"), F(f.Lines, "note")],
            FollowWidgetId: follow, FollowFieldId: F(f.Lines, "order"), LinkedColumns: [new(F(f.Lines, "product"), F(f.Products, "on_hand"))],
            Labels: labels, Highlights: highlights);

    private static string StockKey(Fixture f) => $"{F(f.Lines, "product"):D}/{F(f.Products, "on_hand"):D}";

    [Fact]
    public async Task A_shipping_page_saves_a_summary_short_names_highlights_and_a_button()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = TemplateCenterTests.Pages(db, f.Tenant);
        var orders = OrdersList(f);
        var action = new BlockAction(Guid.NewGuid(), " 標為已出貨 ", F(f.Orders, "status"), "shipped");
        var highlight = new ListHighlight(F(f.Lines, "qty").ToString("D"), "gt", CompareKey: StockKey(f));
        var page = await pages.SaveAsync(null, new("出貨頁", [orders, Summary(f, orders.Id, [action]),
            Items(f, orders.Id, [highlight], [new(StockKey(f), " 庫存 "), new(F(f.Lines, "note").ToString("D"), "")])]), default);

        var saved = (await pages.GetAsync(page.Id, default)).Widgets;
        Assert.Equal("summary", saved[1].DetailMode);
        Assert.Equal([F(f.Orders, "no"), F(f.Orders, "status")], saved[1].VisibleFieldIds);
        Assert.Equal("標為已出貨", Assert.Single(saved[1].Actions!).Label);
        // 欄名去掉前後空白；空白的欄名＝用原名，不存。
        Assert.Equal([new ColumnLabel(StockKey(f), "庫存")], saved[2].Labels);
        Assert.Equal([highlight], saved[2].Highlights);
        // 舊的明細沒有 DetailMode 時當成表單。
        var form = await pages.SaveAsync(null, new("舊頁", [orders, new(Guid.NewGuid(), "detail", "明細", f.Orders.Id, null, "count", FollowWidgetId: orders.Id)]), default);
        Assert.Equal("form", form.Widgets[1].DetailMode);
    }

    [Fact]
    public async Task Block_options_are_checked_on_the_server()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = TemplateCenterTests.Pages(db, f.Tenant);
        var orders = OrdersList(f);
        async Task Rejected(DashboardWidget widget) => Assert.Equal("invalid_dashboard_widget",
            (await Assert.ThrowsAsync<RequestValidationException>(() => pages.SaveAsync(null, new("頁", [orders, widget]), default))).Code);
        var status = F(f.Orders, "status");
        var qty = F(f.Lines, "qty").ToString("D");

        // 摘要至少一個欄位；按鈕只在摘要上、只改單選欄、只能改成啟用中的選項；最多 3 個。
        await Rejected(Summary(f, orders.Id) with { VisibleFieldIds = null });
        await Rejected(Summary(f, orders.Id, [new(Guid.NewGuid(), "完成", status, "shipped")]) with { DetailMode = "form", VisibleFieldIds = null });
        await Rejected(Summary(f, orders.Id, [new(Guid.NewGuid(), "完成", F(f.Orders, "no"), "x")]));
        await Rejected(Summary(f, orders.Id, [new(Guid.NewGuid(), "完成", status, "nope")]));
        await Rejected(Summary(f, orders.Id, [new(Guid.NewGuid(), "", status, "shipped")]));
        await Rejected(Summary(f, orders.Id, Enumerable.Range(0, DashboardManagement.MaxActions + 1).Select(_ => new BlockAction(Guid.NewGuid(), "完成", status, "shipped")).ToArray()));
        // 標色只在清單、只比數字欄、要和數字或另一欄比（二選一）。
        await Rejected(Items(f, orders.Id, [new(F(f.Lines, "note").ToString("D"), "gt", 1)]));
        await Rejected(Items(f, orders.Id, [new(qty, "gt", 1, StockKey(f))]));
        await Rejected(Items(f, orders.Id, [new(qty, "gt")]));
        await Rejected(Items(f, orders.Id, [new(qty, "eq", 1)]));
        await Rejected(Summary(f, orders.Id) with { Highlights = [new(F(f.Orders, "no").ToString("D"), "gt", 1)] });
        // 欄名最多 40 字；圖表沒有欄名與按鈕；清單不能設成摘要。
        await Rejected(Items(f, orders.Id, labels: [new(qty, new string('長', 41))]));
        await Rejected(new(Guid.NewGuid(), "kpi", "數", f.Orders.Id, null, "count", Labels: [new(status.ToString("D"), "狀")]));
        await Rejected(OrdersList(f) with { DetailMode = "summary" });

        // 比較的欄不在區塊上（例如被取消顯示）就略過這條，頁面照樣能存。
        var page = await pages.SaveAsync(null, new("頁", [orders, Items(f, orders.Id, [new(qty, "gt", CompareKey: $"{Guid.NewGuid():D}/{Guid.NewGuid():D}")],
            [new(Guid.NewGuid().ToString("D"), "不見了")])]), default);
        Assert.Null(page.Widgets[1].Highlights);
        Assert.Null(page.Widgets[1].Labels);
        // 按鈕改的欄位被刪除、選項被停用，或顯示的欄位被刪除：略過那一項，頁面照樣能存（不會因為一個舊設定整頁卡住）。
        var stale = await pages.SaveAsync(null, new("頁", [orders,
            Summary(f, orders.Id, [new(Guid.NewGuid(), "舊", status, "old"), new(Guid.NewGuid(), "沒了", Guid.NewGuid(), "x")], [F(f.Orders, "no"), Guid.NewGuid()])]), default);
        Assert.Null(stale.Widgets[1].Actions);
        Assert.Equal([F(f.Orders, "no")], stale.Widgets[1].VisibleFieldIds);
    }

    [Fact]
    public async Task A_button_changes_the_configured_field_through_the_normal_update_and_checks_the_page()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var roles = new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(f.Tenant));
        var shipping = await roles.SaveAsync(null, new("出貨"), default);
        var warehouse = await roles.SaveAsync(null, new("倉管"), default);
        var admin = TemplateCenterTests.Pages(db, f.Tenant);
        var orders = OrdersList(f);
        var action = new BlockAction(Guid.NewGuid(), "標為已出貨", F(f.Orders, "status"), "shipped");
        var summary = Summary(f, orders.Id, [action]);
        var page = await admin.SaveAsync(null, new("出貨頁", [orders, summary], RoleIds: [shipping.Id]), default);
        var records = Records(db, f.Tenant);
        var order = await records.CreateAsync(f.Orders.Id, new(J(new { no = "SH-1", status = "pending" })));

        // 看不到這頁的職務按不了（同直接開網址）。
        var asWarehouse = TemplateCenterTests.Pages(db, f.Tenant, FixedViewer.Member(warehouse.Id));
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() =>
            asWarehouse.RunActionAsync(page.Id, summary.Id, action.Id, new(order.Id, order.Version), default))).Code);

        // 出貨的人按了：狀態變已出貨、版本加 1、其他欄位不動、留下修改紀錄；拿舊版本再按回 409。
        var asShipping = TemplateCenterTests.Pages(db, f.Tenant, FixedViewer.Member(shipping.Id));
        var shipped = await asShipping.RunActionAsync(page.Id, summary.Id, action.Id, new(order.Id, order.Version), default);
        Assert.Equal("shipped", shipped.Data.GetProperty("status").GetString());
        Assert.Equal("SH-1", shipped.Data.GetProperty("no").GetString());
        Assert.Equal(order.Version + 1, shipped.Version);
        Assert.Equal("record_version_conflict", (await Assert.ThrowsAsync<ConflictException>(() =>
            asShipping.RunActionAsync(page.Id, summary.Id, action.Id, new(order.Id, order.Version), default))).Code);
        Assert.Equal("block_action_not_found", (await Assert.ThrowsAsync<NotFoundException>(() =>
            asShipping.RunActionAsync(page.Id, summary.Id, Guid.NewGuid(), new(order.Id, shipped.Version), default))).Code);
        // 按鈕只改這個區塊那張表的資料。
        var line = await records.CreateAsync(f.Lines.Id, new(J(new { qty = 1, order = order.Id })));
        await Assert.ThrowsAsync<NotFoundException>(() => asShipping.RunActionAsync(page.Id, summary.Id, action.Id, new(line.Id, line.Version), default));
    }
    [Fact]
    public async Task Highlights_are_counted_on_the_server_over_every_matching_row_not_just_this_page()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var records = Records(db, f.Tenant);
        var orders = OrdersList(f);
        var qty = F(f.Lines, "qty").ToString("D");
        var items = Items(f, orders.Id, [new(qty, "gt", CompareKey: StockKey(f))]) with { Sorts = [new(F(f.Lines, "qty"), "asc")] };
        var page = await TemplateCenterTests.Pages(db, f.Tenant).SaveAsync(null, new("出貨頁", [orders, items]), default);
        var order = await records.CreateAsync(f.Orders.Id, new(J(new { no = "SH-1", status = "pending" })));
        var other = await records.CreateAsync(f.Orders.Id, new(J(new { no = "SH-2", status = "pending" })));
        var paper = await records.CreateAsync(f.Products.Id, new(J(new { name = "A4", on_hand = 22 })));
        // 25 筆明細依數量 1..25 排序，庫存 22：23、24、25 三筆標紅，都在第二頁。另一張單的明細不算。
        for (var i = 1; i <= 25; i++)
            await records.CreateAsync(f.Lines.Id, new(J(new { qty = i, order = order.Id, product = paper.Id })));
        await records.CreateAsync(f.Lines.Id, new(J(new { qty = 99, order = other.Id, product = paper.Id })));
        var pages = TemplateCenterTests.Pages(db, f.Tenant);

        var first = await pages.QueryListAsync(page.Id, items.Id, new(order.Id, 1, 20), default);
        Assert.Equal(25, first.TotalCount);
        Assert.Empty(first.Flags!.Rows);
        Assert.Equal(3, first.Flags.Count);
        Assert.Null(first.Flags.Error);
        var second = await pages.QueryListAsync(page.Id, items.Id, new(order.Id, 2, 20), default);
        var flaggedQty = second.Items.Where(r => second.Flags!.Rows.ContainsKey(r.Id)).Select(r => r.Data.GetProperty("qty").GetInt32());
        Assert.Equal([23, 24, 25], flaggedQty);
        Assert.Equal([qty], second.Flags!.Rows.Values.First());
        Assert.Equal(3, second.Flags.Count);

        // 每次讀取時算：庫存補到 24，只剩 25 那筆。
        var current = (await records.GetAsync(f.Products.Id, paper.Id))!;
        await records.UpdateAsync(f.Products.Id, paper.Id, new(J(new { on_hand = 24 }), current.Version));
        Assert.Equal(1, (await pages.QueryListAsync(page.Id, items.Id, new(order.Id, 1, 20), default)).Flags!.Count);

        // 沒選單（跟著的清單還沒選）是 0；沒有標紅條件的清單不回傳標紅。
        Assert.Equal(0, (await pages.QueryListAsync(page.Id, items.Id, new(null), default)).Flags!.Count);
        Assert.Null((await pages.QueryListAsync(page.Id, orders.Id, new(), default)).Flags);
    }

    [Fact]
    public async Task Too_many_rows_to_highlight_says_so_instead_of_counting_one_page()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var records = Records(db, f.Tenant);
        var orders = OrdersList(f);
        var qty = F(f.Lines, "qty").ToString("D");
        var items = Items(f, orders.Id, [new(qty, "gt", 5m)]) with { Sorts = [new(F(f.Lines, "qty"), "desc")] };
        var page = await TemplateCenterTests.Pages(db, f.Tenant).SaveAsync(null, new("出貨頁", [orders, items]), default);
        var order = await records.CreateAsync(f.Orders.Id, new(J(new { no = "SH-1", status = "pending" })));
        for (var i = 1; i <= 11; i++)
            await records.CreateAsync(f.Lines.Id, new(J(new { qty = i, order = order.Id })));
        // 上限調成 10 筆：11 筆超過，不給筆數（也不拿這一頁的 6 筆代替），這一頁的列照樣標色。
        var tenant = new Tenant(f.Tenant);
        var limited = new DashboardManagement(new PostgresDashboardRepository(db), new PostgresTableRepository(db), new PostgresReportRepository(db), tenant,
            records, new PostgresJobRoleRepository(db), FixedViewer.Admin, new ListHighlighting(new PostgresTableRepository(db), new PostgresRecordRepository(db), tenant, maxRows: 10));
        var result = await limited.QueryListAsync(page.Id, items.Id, new(order.Id, 1, 20), default);
        Assert.Equal(11, result.TotalCount);
        Assert.Null(result.Flags!.Count);
        Assert.Equal("too_many", result.Flags.Error);
        Assert.Equal(6, result.Flags.Rows.Count);
        // 剛好在上限內就算得出來。
        var withinLimit = new DashboardManagement(new PostgresDashboardRepository(db), new PostgresTableRepository(db), new PostgresReportRepository(db), tenant,
            records, new PostgresJobRoleRepository(db), FixedViewer.Admin, new ListHighlighting(new PostgresTableRepository(db), new PostgresRecordRepository(db), tenant, maxRows: 11));
        Assert.Equal(6, (await withinLimit.QueryListAsync(page.Id, items.Id, new(order.Id, 1, 5), default)).Flags!.Count);
    }
}
