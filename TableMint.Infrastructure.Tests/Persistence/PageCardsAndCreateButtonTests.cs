using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.Inbox;
using TableMint.Application.JobRoles;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>
/// 頁面的三個平台能力：數字卡點下去列出同條件的資料（後端查詢）、數字卡可以算收件匣待確認、
/// 摘要上的按鈕可以「新增一筆〔另一張表〕並帶入欄位」（沿用規則的跨表新增對應，走一般的新增）。
/// </summary>
public sealed class PageCardsAndCreateButtonTests
{
    private sealed record Fixture(Guid Tenant, TableView Products, TableView Requests);

    // 商品（名稱、現有庫存、缺口）← 請購單（商品、數量、日期、狀態、備註）。
    private static async Task<Fixture> SeedAsync(AppDbContext db)
    {
        var tenant = await Seed(db);
        var tables = Tables(db, tenant);
        var products = await tables.CreateAsync(new("商品", [
            AddFieldRequest.Text("name", "名稱", true, 1),
            AddFieldRequest.Number("on_hand", "現有庫存", false, 1, NumberMode.Integer),
            AddFieldRequest.Number("shortage", "缺口", false, 1, NumberMode.Integer)]));
        var requests = await tables.CreateAsync(new("請購單", [
            AddFieldRequest.Number("qty", "數量", true, 1, NumberMode.Integer),
            AddFieldRequest.Date("asked_on", "日期", false, 1),
            AddFieldRequest.SingleSelect("status", "狀態", true, 1, [new("open", "待處理", true), new("done", "已下單", true)]),
            AddFieldRequest.Text("note", "備註", false, 1)]));
        requests = await tables.AddFieldAsync(requests.Id, AddFieldRequest.Link("product", "商品", true, requests.Version, products.Id));
        return new(tenant, products, requests);
    }

    private static Guid F(TableView table, string key) => table.Fields.Single(f => f.FieldKey == key).Id;

    private static BlockAction Request(Fixture f, IReadOnlyList<AutomationMapping>? values = null) =>
        new(Guid.NewGuid(), "請購", Guid.Empty, "", "create", new AutomationCreate(f.Requests.Id, values ??
        [
            new(F(f.Requests, "product"), "record"),
            new(F(f.Requests, "qty"), "field", SourceFieldId: F(f.Products, "shortage")),
            new(F(f.Requests, "asked_on"), "today"),
            new(F(f.Requests, "status"), "value", J("open")),
        ]));

    private static (DashboardWidget List, DashboardWidget Summary) Blocks(Fixture f, IReadOnlyList<BlockAction> actions)
    {
        var list = new DashboardWidget(Guid.NewGuid(), "list", "快沒了", f.Products.Id, null, "count");
        var summary = new DashboardWidget(Guid.NewGuid(), "detail", "來龍去脈", f.Products.Id, null, "count", Size: "wide",
            VisibleFieldIds: [F(f.Products, "name"), F(f.Products, "on_hand")], FollowWidgetId: list.Id, DetailMode: "summary", Actions: actions);
        return (list, summary);
    }

    private static DashboardManagement Pages(AppDbContext db, Guid tenant, IPageViewerContext? viewer = null) =>
        new(new PostgresDashboardRepository(db), new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(tenant),
            Records(db, tenant), new PostgresJobRoleRepository(db), viewer ?? FixedViewer.Admin,
            new ListHighlighting(new PostgresTableRepository(db), new PostgresRecordRepository(db), new Tenant(tenant)), new PostgresInboxRepository(db));

    [Fact]
    public async Task A_button_creates_a_record_in_another_table_with_the_mapped_values()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var roles = new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(f.Tenant));
        var warehouse = await roles.SaveAsync(null, new("倉管"), default);
        var shipping = await roles.SaveAsync(null, new("出貨"), default);
        var action = Request(f);
        var (list, summary) = Blocks(f, [action]);
        var page = await Pages(db, f.Tenant).SaveAsync(null, new("倉管頁", [list, summary], RoleIds: [warehouse.Id]), default);
        var saved = Assert.Single(page.Widgets[1].Actions!);
        Assert.Equal(("create", Guid.Empty, 4), (saved.Kind, saved.FieldId, saved.Create!.Values!.Count));

        var records = Records(db, f.Tenant);
        var paper = await records.CreateAsync(f.Products.Id, new(J(new { name = "A4", on_hand = 3, shortage = 17 })));

        // 看不到這頁的職務按不了。
        var asShipping = Pages(db, f.Tenant, FixedViewer.Member(shipping.Id));
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() =>
            asShipping.RunActionAsync(page.Id, summary.Id, action.Id, new(paper.Id, paper.Version), default))).Code);

        // 倉管按了：在請購單新增一筆，連到這個商品、數量＝缺口、日期＝今天、狀態＝待處理；商品本身不變。
        var created = await Pages(db, f.Tenant, FixedViewer.Member(warehouse.Id)).RunActionAsync(page.Id, summary.Id, action.Id, new(paper.Id, paper.Version), default);
        Assert.Equal(f.Requests.Id, created.TableId);
        Assert.Equal(paper.Id.ToString("D"), created.Data.GetProperty("product").GetString());
        Assert.Equal(17, created.Data.GetProperty("qty").GetInt32());
        Assert.Equal("open", created.Data.GetProperty("status").GetString());
        Assert.Equal(FormRules.Today(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd"), created.Data.GetProperty("asked_on").GetString());
        Assert.Equal(paper.Version, (await records.GetAsync(f.Products.Id, paper.Id))!.Version);

        // 走一般的新增驗證：缺口空白時數量（必填）沒有值，回驗證錯誤，不寫入。
        var blank = await records.CreateAsync(f.Products.Id, new(J(new { name = "空白" })));
        await Assert.ThrowsAsync<RecordValidationException>(() => Pages(db, f.Tenant).RunActionAsync(page.Id, summary.Id, action.Id, new(blank.Id, blank.Version), default));
        Assert.Equal(1, (await records.ListAsync(f.Requests.Id, new(PageSize: 10))).TotalCount);
    }

    [Fact]
    public async Task Create_buttons_are_checked_like_rule_creations()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = Pages(db, f.Tenant);
        async Task Rejected(BlockAction action)
        {
            var (list, summary) = Blocks(f, [action]);
            Assert.Equal("invalid_dashboard_widget", (await Assert.ThrowsAsync<RequestValidationException>(() =>
                pages.SaveAsync(null, new("頁", [list, summary]), default))).Code);
        }

        // 不能新增到自己這張表；文字欄不能帶進數字欄；連到這筆要是連到這張表的連結欄；固定值要合法；同一欄只能帶一次；至少一欄。
        await Rejected(Request(f) with { Create = new(f.Products.Id, [new(F(f.Products, "name"), "value", J("x"))]) });
        await Rejected(Request(f, [new(F(f.Requests, "qty"), "field", SourceFieldId: F(f.Products, "name"))]));
        await Rejected(Request(f, [new(F(f.Requests, "note"), "record")]));
        await Rejected(Request(f, [new(F(f.Requests, "status"), "value", J("nope"))]));
        await Rejected(Request(f, [new(F(f.Requests, "note"), "value", J("a")), new(F(f.Requests, "note"), "value", J("b"))]));
        await Rejected(Request(f, []));
        await Rejected(Request(f) with { Kind = "delete" });

        // 目標表或帶入的欄位之後被刪除：略過那一項（或整個按鈕），頁面照樣能存。
        var gone = Request(f, [new(F(f.Requests, "product"), "record"), new(Guid.NewGuid(), "value", J(1))]);
        var (list, summary) = Blocks(f, [gone, Request(f) with { Create = new(Guid.NewGuid(), [new(Guid.NewGuid(), "today")]) }]);
        var page = await pages.SaveAsync(null, new("頁", [list, summary]), default);
        Assert.Single(Assert.Single(page.Widgets[1].Actions!).Create!.Values!);
    }

    [Fact]
    public async Task A_number_card_lists_the_same_records_on_the_server_and_can_count_the_inbox()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var records = Records(db, f.Tenant);
        for (var i = 0; i < 25; i++)
            await records.CreateAsync(f.Products.Id, new(J(new { name = $"商品{i}", on_hand = i, shortage = i % 2 == 0 ? 5 : 0 })));
        var low = new DashboardWidget(Guid.NewGuid(), "kpi", "快沒了", f.Products.Id, [new(F(f.Products, "shortage"), "gt", J(0))], "count");
        var avg = new DashboardWidget(Guid.NewGuid(), "kpi", "平均庫存", f.Products.Id, null, "avg", ValueFieldId: F(f.Products, "on_hand"));
        var inbox = new DashboardWidget(Guid.NewGuid(), "kpi", "  收件匣待確認 ", Guid.NewGuid(), null, "count", Source: "inbox", Alert: true);
        var pages = Pages(db, f.Tenant);
        var page = await pages.SaveAsync(null, new("總覽", [low, avg, inbox]), default);
        Assert.Equal(("收件匣待確認", Guid.Empty), (page.Widgets[2].Title, page.Widgets[2].TableId));

        // 點數字卡：同條件（缺口 > 0）的 13 筆，分頁由後端處理。
        var first = await pages.QueryListAsync(page.Id, low.Id, new(null, 1, 10), default);
        Assert.Equal((13, 10), (first.TotalCount, first.Items.Count));
        Assert.All(first.Items, r => Assert.True(r.Data.GetProperty("shortage").GetInt32() > 0));
        Assert.Equal(3, (await pages.QueryListAsync(page.Id, low.Id, new(null, 2, 10), default)).Items.Count);
        // 平均只算有值的資料：沒有庫存的那筆不列。
        await records.CreateAsync(f.Products.Id, new(J(new { name = "沒填庫存" })));
        Assert.Equal(25, (await pages.QueryListAsync(page.Id, avg.Id, new(), default)).TotalCount);
        // 收件匣的數字卡沒有資料可列。
        Assert.Equal("widget_not_found", (await Assert.ThrowsAsync<NotFoundException>(() => pages.QueryListAsync(page.Id, inbox.Id, new(), default))).Code);

        // 收件匣待確認：只算這個工作區待處理的訊息。
        var store = new PostgresInboxRepository(db);
        var other = await Seed(db);
        foreach (var (tenant, status) in new[] { (f.Tenant, InboxStatuses.Pending), (f.Tenant, InboxStatuses.Pending), (f.Tenant, InboxStatuses.Confirmed), (other, InboxStatuses.Pending) })
            await store.AddItemAsync(new(Guid.NewGuid(), tenant, "LINE", "白紙 10 箱", status, null, DateTimeOffset.UtcNow, "u", null, null, 1), default);
        var results = await pages.ComputePageAsync(page.Id, default);
        Assert.Equal(2m, results.Single(r => r.WidgetId == inbox.Id).Value);
        Assert.Equal(13m, results.Single(r => r.WidgetId == low.Id).Value);

        // 收件匣數字卡只能是筆數、不能有篩選，也只有數字卡能用。
        async Task Rejected(DashboardWidget widget) => Assert.Equal("invalid_dashboard_widget",
            (await Assert.ThrowsAsync<RequestValidationException>(() => pages.SaveAsync(null, new("頁", [widget]), default))).Code);
        await Rejected(inbox with { Filters = [new(F(f.Products, "shortage"), "gt", J(0))] });
        await Rejected(inbox with { Metric = "sum" });
        await Rejected(inbox with { Type = "bar" });
        await Rejected(inbox with { Source = "orders" });
    }

    [Fact]
    public async Task Lists_can_have_row_buttons_newest_first_an_empty_message_and_cards_a_unit()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var roles = new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(f.Tenant));
        var buyer = await roles.SaveAsync(null, new("採購"), default);
        var other = await roles.SaveAsync(null, new("出貨"), default);
        var records = Records(db, f.Tenant);
        var product = await records.CreateAsync(f.Products.Id, new(J(new { name = "A4", on_hand = 1 })));
        var thisMonth = FormRules.Today(DateTimeOffset.UtcNow) is var today ? new DateOnly(today.Year, today.Month, 1) : default;
        var old = await records.CreateAsync(f.Requests.Id, new(J(new { qty = 1, status = "open", product = product.Id, asked_on = thisMonth.AddDays(-1).ToString("yyyy-MM-dd") })));
        var recent = await records.CreateAsync(f.Requests.Id, new(J(new { qty = 2, status = "open", product = product.Id, asked_on = thisMonth.ToString("yyyy-MM-dd") })));

        var done = new BlockAction(Guid.NewGuid(), "已下單", F(f.Requests, "status"), "done");
        var list = new DashboardWidget(Guid.NewGuid(), "list", "請購", f.Requests.Id, [new(F(f.Requests, "status"), "eq", J("open"))], "count",
            Actions: [done], NewestFirst: true, EmptyText: "  沒有待處理的請購  ");
        var month = new DashboardWidget(Guid.NewGuid(), "kpi", "本月請購", f.Requests.Id, [new(F(f.Requests, "asked_on"), "gte", J("monthStart"))], "count",
            Size: "quarter", Unit: " 張請購單 ");
        var pages = Pages(db, f.Tenant);
        var page = await pages.SaveAsync(null, new("採購頁", [list, month], RoleIds: [buyer.Id]), default);
        Assert.Equal(("沒有待處理的請購", true, "張請購單", "quarter"), (page.Widgets[0].EmptyText, page.Widgets[0].NewestFirst, page.Widgets[1].Unit, page.Widgets[1].Size));

        // 新的排前面；本月 1 日起的只有一張。
        var rows = await pages.QueryListAsync(page.Id, list.Id, new(), default);
        Assert.Equal([recent.Id, old.Id], rows.Items.Select(r => r.Id));
        Assert.Equal(1m, (await pages.ComputePageAsync(page.Id, default)).Single(r => r.WidgetId == month.Id).Value);

        // 每一列的按鈕：看得到這頁的職務按了改這一列；看不到的職務被拒絕。
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() =>
            Pages(db, f.Tenant, FixedViewer.Member(other.Id)).RunActionAsync(page.Id, list.Id, done.Id, new(old.Id, old.Version), default))).Code);
        var changed = await Pages(db, f.Tenant, FixedViewer.Member(buyer.Id)).RunActionAsync(page.Id, list.Id, done.Id, new(old.Id, old.Version), default);
        Assert.Equal("done", changed.Data.GetProperty("status").GetString());
        Assert.Single((await pages.QueryListAsync(page.Id, list.Id, new(), default)).Items);

        // 單位只給數字卡、最多 20 字；空清單的文字只給清單；四分之一寬也是合法寬度。
        async Task Rejected(DashboardWidget widget) => Assert.Equal("invalid_dashboard_widget",
            (await Assert.ThrowsAsync<RequestValidationException>(() => pages.SaveAsync(null, new("頁", [widget]), default))).Code);
        await Rejected(month with { Unit = new string('字', 21) });
        await Rejected(list with { Unit = "張" });
        await Rejected(list with { EmptyText = new string('字', 41) });
        await Rejected(month with { Size = "tiny" });
        Assert.Null((await pages.SaveAsync(null, new("頁", [month with { EmptyText = "x" }]), default)).Widgets[0].EmptyText);
    }

    [Fact]
    public async Task A_lookup_can_read_a_stored_formula_value()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var tables = Tables(db, f.Tenant);
        var products = await tables.AddFieldAsync(f.Products.Id, AddFieldRequest.Formula("left", "剩下", f.Products.Version, "{on_hand} - {shortage}"));
        var requests = await tables.AddFieldAsync(f.Requests.Id, AddFieldRequest.Lookup("product_left", "商品剩下", false, f.Requests.Version, F(f.Requests, "product"), F(products, "left")));
        var records = Records(db, f.Tenant);
        var paper = await records.CreateAsync(f.Products.Id, new(J(new { name = "A4", on_hand = 3, shortage = 5 })));
        var request = await records.CreateAsync(f.Requests.Id, new(J(new { qty = 1, status = "open", product = paper.Id })));
        Assert.Equal("-2", (await records.GetAsync(f.Requests.Id, request.Id))!.Lookups["product_left"]);
    }

    [Fact]
    public async Task Month_grouping_first_rows_and_today_highlights_are_checked_on_the_server()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = Pages(db, f.Tenant);
        async Task Rejected(DashboardWidget widget) => Assert.Equal("invalid_dashboard_widget",
            (await Assert.ThrowsAsync<RequestValidationException>(() => pages.SaveAsync(null, new("頁", [widget]), default))).Code);
        var list = new DashboardWidget(Guid.NewGuid(), "list", "請購", f.Requests.Id, null, "count",
            VisibleFieldIds: [F(f.Requests, "qty"), F(f.Requests, "asked_on")]);
        var bar = new DashboardWidget(Guid.NewGuid(), "bar", "每月請購", f.Requests.Id, null, "count", GroupFieldId: F(f.Requests, "asked_on"), GroupBy: "month");

        // 先列幾筆只給清單、1–20；依月份只給長條圖的日期分組；和今天比只給日期欄、不能再帶數字或另一欄。
        await Rejected(list with { RowLimit = 0 });
        await Rejected(list with { RowLimit = 21 });
        await Rejected(bar with { RowLimit = 5 });
        await Rejected(bar with { GroupFieldId = F(f.Requests, "status") });
        await Rejected(bar with { GroupBy = "week" });
        await Rejected(list with { GroupBy = "month" });
        await Rejected(list with { Highlights = [new(F(f.Requests, "qty").ToString("D"), "lt", Today: true)] });
        await Rejected(list with { Highlights = [new(F(f.Requests, "asked_on").ToString("D"), "lt", 1m, Today: true)] });

        var page = await pages.SaveAsync(null, new("頁", [list with { RowLimit = 5, Highlights = [new(F(f.Requests, "asked_on").ToString("D"), "lt", Today: true)] }, bar]), default);
        Assert.Equal((5, true, "month"), (page.Widgets[0].RowLimit, page.Widgets[0].Highlights![0].Today == true, page.Widgets[1].GroupBy));

        // 和今天比：昨天的那筆標紅、今天的不標。
        var records = Records(db, f.Tenant);
        var product = await records.CreateAsync(f.Products.Id, new(J(new { name = "A4" })));
        var today = FormRules.Today(DateTimeOffset.UtcNow);
        var late = await records.CreateAsync(f.Requests.Id, new(J(new { qty = 1, status = "open", product = product.Id, asked_on = today.AddDays(-1).ToString("yyyy-MM-dd") })));
        await records.CreateAsync(f.Requests.Id, new(J(new { qty = 1, status = "open", product = product.Id, asked_on = today.ToString("yyyy-MM-dd") })));
        var flags = (await pages.QueryListAsync(page.Id, list.Id, new(), default)).Flags!;
        Assert.Equal([late.Id], flags.Rows.Keys);
    }
}
