using System.Globalization;
using System.Text.Json;
using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.JobRoles;
using TableMint.Application.Records;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>進銷存範本：一次建好表、計算欄、職務與頁面；每個職務看到自己的頁面，數字由後端依今天計算。</summary>
public sealed class InventoryTemplateTests
{
    [Fact]
    public async Task Inventory_builds_tables_roles_and_pages_and_each_role_sees_its_own_numbers()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var main = await TemplateCenterTests.Center(db, tenant).ApplyAsync("inventory", new(Guid.NewGuid()), default);
        Assert.Equal("商品", main.Name);

        var tables = await Tables(db, tenant).ListAsync();
        Assert.Equal(["供應商", "出貨單", "出貨明細", "商品", "客戶", "庫存調整", "請購單", "進貨單", "進貨明細"], tables.Select(t => t.Name).Order(StringComparer.Ordinal));
        var products = tables.Single(t => t.Name == "商品");
        Assert.Equal(["product_name", "aliases", "unit_price", "main_supplier", "lead_days", "opening_stock", "safety_days", "max_stock",
                "received_total", "shipped_total", "pending_total", "ship_qty_90", "ship_count_90", "avg_cost", "on_order", "adjust_total",
                "on_hand", "available", "daily_usage", "safety_stock", "reorder_point", "shortage", "days_left", "suggest_order"],
            products.Fields.Select(f => f.FieldKey));
        Assert.Equal(90, products.Fields.Single(f => f.FieldKey == "ship_qty_90").Rollup!.PeriodDays);
        Assert.Equal("avg", products.Fields.Single(f => f.FieldKey == "avg_cost").Rollup!.Function);

        var roles = await new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(tenant)).ListAsync(default);
        Assert.Equal(["倉管", "出貨", "業務", "老闆"], roles.Select(r => r.Name).Order(StringComparer.Ordinal));
        var warehouse = roles.Single(r => r.Name == "倉管");
        var shipping = roles.Single(r => r.Name == "出貨");

        var pages = await TemplateCenterTests.Pages(db, tenant).ListAsync(null, default);
        Assert.Empty(pages.Single(p => p.Name == "總覽").RoleIds);
        Assert.Equal([warehouse.Id], pages.Single(p => p.Name == "倉管頁").RoleIds);
        Assert.Equal([shipping.Id], pages.Single(p => p.Name == "出貨頁").RoleIds);
        Assert.Equal([roles.Single(r => r.Name == "業務").Id], pages.Single(p => p.Name == "業務頁").RoleIds);
        Assert.Equal([roles.Single(r => r.Name == "老闆").Id], pages.Single(p => p.Name == "老闆頁").RoleIds);

        // 模擬歷史以套用當天推算：今天待出貨 2、今天要補 3（A4 影印紙、碳粉匣、便利貼）、逾期未出貨 1。
        var overview = pages.Single(p => p.Name == "總覽");
        var numbers = await TemplateCenterTests.Pages(db, tenant).ComputePageAsync(overview.Id, default);
        var byTitle = overview.Widgets.Where(w => w.Type == "kpi").ToDictionary(w => w.Title, w => numbers.Single(n => n.WidgetId == w.Id).Count);
        Assert.Equal(2, byTitle["今天待出貨"]);
        Assert.Equal(3, byTitle["今天要補"]);
        Assert.Equal(1, byTitle["逾期未出貨"]);

        // 倉管看得到總覽與倉管頁，看不到出貨頁；「快沒了」還沒叫貨的排前面（A4），已叫的排後面（碳粉匣已叫 8、便利貼已叫 30）。
        var asWarehouse = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(warehouse.Id));
        Assert.Equal(["倉管頁", "總覽"], (await asWarehouse.ListAsync(null, default)).Select(p => p.Name).Order(StringComparer.Ordinal));
        var shippingPage = pages.Single(p => p.Name == "出貨頁");
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => asWarehouse.ComputePageAsync(shippingPage.Id, default))).Code);
        var warehousePage = pages.Single(p => p.Name == "倉管頁");
        var restock = warehousePage.Widgets.Single(w => w.Title == "快沒了" && w.Type == "list");
        var restockRows = await asWarehouse.QueryListAsync(warehousePage.Id, restock.Id, new(), default);
        Assert.Equal(["A4 影印紙（箱）", "碳粉匣", "便利貼"], restockRows.Items.Select(r => r.Data.GetProperty("product_name").GetString()));

        // A4 影印紙：期初＋已入庫－已出貨；建議最低庫存＝日均用量 × 交期＋安全量，附依據（近 90 天 27 筆）。
        var records = Records(db, tenant);
        var all = (await records.ListAsync(products.Id, new(PageSize: 100))).Items;
        var paper = all.Single(r => r.Data.GetProperty("product_name").GetString() == "A4 影印紙（箱）");
        Assert.Equal(N(paper, "opening_stock") + N(paper, "received_total") - N(paper, "shipped_total") + N(paper, "adjust_total"), N(paper, "on_hand"));
        Assert.Equal(9, N(paper, "on_hand"));
        Assert.Equal(27, N(paper, "ship_count_90"));
        Assert.Equal(1.49m, N(paper, "daily_usage"));
        Assert.Equal("5", paper.Lookups!["lead_days"]);
        Assert.Equal(Math.Round(1.49m * 5 + N(paper, "safety_stock"), 0, MidpointRounding.AwayFromZero), N(paper, "reorder_point"));
        Assert.Equal(6, N(paper, "days_left"));
        var stapler = all.Single(r => r.Data.GetProperty("product_name").GetString() == "釘書機");
        Assert.True(N(stapler, "ship_count_90") < 10);
        Assert.Equal(JsonValueKind.Null, stapler.Data.GetProperty("reorder_point").ValueKind);

        // 出貨頁是出貨人員的工作畫面：左邊是要出的單（今天與逾期的待出貨，逾期的排前面；已出貨的另外列），
        // 右邊是選中那張的撿貨單（唯讀摘要＋「標為已出貨」）與品項（庫存從商品表帶來，數量比庫存多的標紅）；沒有建議最低庫存與商品明細。
        var lines = tables.Single(t => t.Name == "出貨明細");
        var shipments = tables.Single(t => t.Name == "出貨單");
        Assert.Equal(["要出貨", "庫存不夠", "延遲", "今天已出", "要出貨的單", "撿貨單", "今天已出貨", "品項"], shippingPage.Widgets.Select(w => w.Title));
        var todo = shippingPage.Widgets[4];
        var pick = shippingPage.Widgets[5];
        var items = shippingPage.Widgets[7];
        var product = lines.Fields.Single(f => f.FieldKey == "product_id").Id;
        var onHand = products.Fields.Single(f => f.FieldKey == "on_hand").Id;
        var pendingTotal = products.Fields.Single(f => f.FieldKey == "pending_total").Id;
        Assert.Equal([new LinkedColumn(product, onHand), new LinkedColumn(product, pendingTotal)], items.LinkedColumns);
        Assert.Equal([new ColumnLabel($"{product:D}/{onHand:D}", "庫存"), new ColumnLabel($"{product:D}/{pendingTotal:D}", "所有未出的單共要")], items.Labels);
        Assert.Equal([new ListHighlight(lines.Fields.Single(f => f.FieldKey == "quantity").Id.ToString("D"), "gt", null, $"{product:D}/{onHand:D}")], items.Highlights);
        Assert.Equal(("summary", todo.Id), (pick.DetailMode, pick.FollowWidgetId!.Value));
        var markShipped = Assert.Single(pick.Actions!);
        Assert.Equal(("標為已出貨", shipments.Fields.Single(f => f.FieldKey == "status").Id, "shipped"), (markShipped.Label, markShipped.FieldId, markShipped.Value));
        Assert.DoesNotContain(shippingPage.Widgets, w => w.TableId == products.Id);

        var asShipping = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(shipping.Id));
        var todoRows = (await asShipping.QueryListAsync(shippingPage.Id, todo.Id, new(), default)).Items;
        Assert.Equal([Today(-2), Today(), Today()], todoRows.Select(r => r.Data.GetProperty("ship_date").GetString()));
        var todayPending = todoRows[1];
        Assert.Equal(2, (await asShipping.QueryListAsync(shippingPage.Id, items.Id, new(todayPending.Id), default)).TotalCount);
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => asWarehouse.QueryListAsync(shippingPage.Id, items.Id, new(todayPending.Id), default))).Code);
        // 第二張今天的單有碳粉匣 3 個，庫存只有 2 個（出貨頁會標紅）。
        var tonerOrder = await asShipping.QueryListAsync(shippingPage.Id, items.Id, new(todoRows[2].Id), default);
        var toner = all.Single(r => r.Data.GetProperty("product_name").GetString() == "碳粉匣");
        var tonerLine = tonerOrder.Items.Single(r => r.Data.GetProperty("product_id").GetString() == toner.Id.ToString("D"));
        Assert.True(N(tonerLine, "quantity") > N(toner, "on_hand"));
        // 標紅由後端算：這張單只有碳粉匣那一列，標的是數量欄。
        Assert.Equal(1, tonerOrder.Flags!.Count);
        Assert.Equal([tonerLine.Id], tonerOrder.Flags.Rows.Keys);
        Assert.Equal(0, (await asShipping.QueryListAsync(shippingPage.Id, items.Id, new(todayPending.Id), default)).Flags!.Count);

        // 情境一：出貨人員在撿貨單按「標為已出貨」（A4 影印紙 3 箱），現有庫存跟著減少、近 90 天出貨多一筆；倉管按不了。
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() =>
            asWarehouse.RunActionAsync(shippingPage.Id, pick.Id, markShipped.Id, new(todayPending.Id, todayPending.Version), default))).Code);
        await asShipping.RunActionAsync(shippingPage.Id, pick.Id, markShipped.Id, new(todayPending.Id, todayPending.Version), default);
        Assert.Equal(2, (await asShipping.QueryListAsync(shippingPage.Id, todo.Id, new(), default)).TotalCount);

        paper = (await records.GetAsync(products.Id, paper.Id))!;
        Assert.Equal(6, N(paper, "on_hand"));
        Assert.Equal(28, N(paper, "ship_count_90"));

        // 情境二：新增一張已入庫的進貨（A4 影印紙 20 箱），庫存跟著增加。
        var purchases = tables.Single(t => t.Name == "進貨單");
        var purchaseLines = tables.Single(t => t.Name == "進貨明細");
        var po = await records.CreateAsync(purchases.Id, new(J(new { po_no = "PO-NEW", po_date = Today(), supplier_id = paper.Data.GetProperty("main_supplier").GetString(), status = "received" })));
        await records.CreateAsync(purchaseLines.Id, new(J(new { purchase_id = po.Id, product_id = paper.Id, quantity = 20, unit_cost = 390 })));
        paper = (await records.GetAsync(products.Id, paper.Id))!;
        Assert.Equal(26, N(paper, "on_hand"));

        // 情境三：把一筆近 90 天內的出貨日期改到 90 天以前，近 90 天出貨量與日均用量跟著變，現有庫存不變。
        var paperLines = (await records.ListAsync(lines.Id, new(PageSize: 100, FilterField: "product_id", FilterValue: paper.Id.ToString("D")))).Items;
        var recentLine = paperLines.First(line => line.Lookups!["ship_status"] == "已出貨" &&
            string.CompareOrdinal(line.Lookups!["ship_date"], Today(-80)) > 0);
        var moved = (await records.GetAsync(shipments.Id, Guid.Parse(recentLine.Data.GetProperty("shipment_id").GetString()!)))!;
        var before = (Qty: N(paper, "ship_qty_90"), Daily: N(paper, "daily_usage"));
        await records.UpdateAsync(shipments.Id, moved.Id, new(J(new { ship_date = Today(-100) }), moved.Version));
        paper = (await records.GetAsync(products.Id, paper.Id))!;
        Assert.Equal(before.Qty - recentLine.Data.GetProperty("quantity").GetDecimal(), N(paper, "ship_qty_90"));
        Assert.Equal(Math.Round(N(paper, "ship_qty_90") / 90, 2, MidpointRounding.AwayFromZero), N(paper, "daily_usage"));
        Assert.NotEqual(before.Daily, N(paper, "daily_usage"));
        Assert.Equal(26, N(paper, "on_hand"));
    }

    private static decimal N(RecordView record, string key) => record.Data.GetProperty(key).GetDecimal();

    private static string Today(int fromToday = 0) =>
        FormRules.Today(DateTimeOffset.UtcNow).AddDays(fromToday).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Applying_inventory_twice_reuses_same_named_roles_and_suffixes_the_tables()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var center = TemplateCenterTests.Center(db, tenant);
        await center.ApplyAsync("inventory", new(Guid.NewGuid()), default);
        var second = await center.ApplyAsync("inventory", new(Guid.NewGuid()), default);

        Assert.Equal("商品 2", second.Name);
        var roles = await new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(tenant)).ListAsync(default);
        Assert.Equal(4, roles.Count);
        Assert.Equal(18, (await Tables(db, tenant).ListAsync()).Count);
    }

    private static async Task<IReadOnlyDictionary<string, long?>> CardsAsync(DashboardManagement pages, Dashboard page)
    {
        var numbers = await pages.ComputePageAsync(page.Id, default);
        return page.Widgets.Where(w => w.Type == "kpi").ToDictionary(w => w.Title, w => numbers.Single(n => n.WidgetId == w.Id).Count);
    }

    [Fact]
    public async Task Each_role_page_answers_its_first_questions_and_the_buttons_go_through_the_normal_writes()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        await TemplateCenterTests.Center(db, tenant).ApplyAsync("inventory", new(Guid.NewGuid()), default);
        var roles = (await new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(tenant)).ListAsync(default)).ToDictionary(r => r.Name, r => r.Id);
        var admin = TemplateCenterTests.Pages(db, tenant);
        var pages = (await admin.ListAsync(null, default)).ToDictionary(p => p.Name);
        var tables = (await Tables(db, tenant).ListAsync()).ToDictionary(t => t.Name);
        var records = Records(db, tenant);
        async Task<RecordView> Product(string name) => (await records.ListAsync(tables["商品"].Id, new(PageSize: 100))).Items.Single(r => r.Data.GetProperty("product_name").GetString() == name);

        // 業務：收件匣有什麼要確認、哪些單缺貨或延遲。缺貨＝單裡有商品的可出貨是負的（便利貼、碳粉匣），延遲＝過了出貨日還沒出。
        var asSales = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(roles["業務"]));
        var sales = pages["業務頁"];
        var salesCards = await CardsAsync(asSales, sales);
        Assert.Equal((0L, 7L, 2L, 1L), (salesCards["收件匣待確認"]!.Value, salesCards["未出貨訂單"]!.Value, salesCards["缺貨要跟客戶說"]!.Value, salesCards["延遲"]!.Value));
        Assert.Equal(DashboardManagement.InboxSource, sales.Widgets[0].Source);
        var progress = await asSales.QueryListAsync(sales.Id, sales.Widgets.Single(w => w.Title == "訂單進度").Id, new(), default);
        Assert.Equal([2m, 1m, 0m], progress.Items.Take(3).Select(r => r.Data.GetProperty("short_items").GetDecimal()));
        // 標紅：兩張缺貨的單，加上延遲的那張（出貨日早於今天）。
        Assert.Equal(3, progress.Flags!.Count);
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => asSales.ComputePageAsync(pages["老闆頁"].Id, default))).Code);

        // 出貨頁：四張卡；要出貨的單逾期的日期與庫存不夠出標紅。
        var asShipper = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(roles["出貨"]));
        var shippingCards = await CardsAsync(asShipper, pages["出貨頁"]);
        Assert.Equal((3L, 1L, 1L, 2L), (shippingCards["要出貨"]!.Value, shippingCards["庫存不夠"]!.Value, shippingCards["延遲"]!.Value, shippingCards["今天已出"]!.Value));
        // 出貨頁的「庫存不夠」＝數量比現有庫存多：今天第二張單碳粉匣 3 > 2 算，便利貼 4 ≤ 6 不算（雖然可出貨是負的，業務頁算缺貨）。
        var todaySecond = (await asShipper.QueryListAsync(pages["出貨頁"].Id, pages["出貨頁"].Widgets.Single(w => w.Title == "要出貨的單").Id, new(), default)).Items
            .Single(r => N(r, "short_items") == 2);
        Assert.Equal(1m, N(todaySecond, "over_items"));
        Assert.Contains(tables["出貨明細"].Fields.Single(f => f.FieldKey == "unit_price").Id, tables["出貨明細"].HiddenTotalFieldIds!);
        var todo = pages["出貨頁"].Widgets.Single(w => w.Title == "要出貨的單");
        var todoFlags = (await asShipper.QueryListAsync(pages["出貨頁"].Id, todo.Id, new(), default)).Flags!;
        Assert.Equal(2, todoFlags.Count);

        // 老闆：本月出貨金額（已出貨、出貨日期 ≥ 本月 1 日的金額合計）、延遲、缺貨品項、今天的異常。
        var asBoss = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(roles["老闆"]));
        var boss = pages["老闆頁"];
        var monthStart = FormRules.Today(DateTimeOffset.UtcNow) is var today ? new DateOnly(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        var shipped = (await records.ListAsync(tables["出貨單"].Id, new(PageSize: 100, FilterField: "status", FilterValue: "shipped"))).TotalCount;
        var allShipments = new List<RecordView>();
        for (var page = 1; allShipments.Count < shipped || page == 1; page++)
        {
            var batch = (await records.ListAsync(tables["出貨單"].Id, new(Page: page, PageSize: 100, FilterField: "status", FilterValue: "shipped"))).Items;
            if (batch.Count == 0) break;
            allShipments.AddRange(batch);
        }
        // 庫存不夠出只算還沒出貨的單：已出貨的單一律是 0。
        Assert.All(allShipments, r => Assert.Equal(0m, N(r, "short_items")));
        var expected = allShipments.Where(r => string.CompareOrdinal(r.Data.GetProperty("ship_date").GetString(), monthStart) >= 0).Sum(r => N(r, "amount"));
        var bossNumbers = await asBoss.ComputePageAsync(boss.Id, default);
        Assert.Equal(expected, bossNumbers.Single(n => n.WidgetId == boss.Widgets[0].Id).Value);
        Assert.True(expected > 0);
        var bossCards = await CardsAsync(asBoss, boss);
        Assert.Equal((1L, 2L), (bossCards["延遲出貨"]!.Value, bossCards["缺貨品項"]!.Value));
        Assert.Equal(2, (await asBoss.QueryListAsync(boss.Id, boss.Widgets.Single(w => w.Title == "庫存不夠出的單").Id, new(), default)).TotalCount);
        // 近 6 個月出貨金額（不含本月）：依月份由舊到新，6 個完整的月份，最後是上個月；每個月都不會比平均少一半以上（模擬資料補過）。
        var trend = boss.Widgets.Single(w => w.Type == "bar");
        Assert.Equal("month", trend.GroupBy);
        var months = bossNumbers.Single(n => n.WidgetId == trend.Id).Groups!;
        Assert.Equal(6, months.Count);
        Assert.Equal(months.Select(g => g.Key).Order(StringComparer.Ordinal), months.Select(g => g.Key));
        var lastMonth = DateOnly.ParseExact(monthStart, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddMonths(-1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        Assert.Equal(lastMonth, months[^1].Key);
        var monthAverage = months.Average(g => g.Value!.Value);
        Assert.All(months, g => Assert.True(g.Value > monthAverage * 0.6m, $"{g.Key} {g.Value} / {monthAverage}"));

        // 倉管：今天要進 1、今天要出 3（含逾期）、快沒了 3、逾期未到 1。
        var asWarehouse = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(roles["倉管"]));
        var warehouse = pages["倉管頁"];
        // 快沒了：還沒叫貨的排前面，已叫的（便利貼已叫 30）排後面。
        var restockRows = (await asWarehouse.QueryListAsync(warehouse.Id, warehouse.Widgets.Single(w => w.Title == "快沒了" && w.Type == "list").Id, new(), default)).Items;
        Assert.Equal("便利貼", restockRows[^1].Data.GetProperty("product_name").GetString());
        Assert.Equal(5, warehouse.Widgets.Single(w => w.Title.StartsWith("最近出貨", StringComparison.Ordinal)).RowLimit);
        var cards = await CardsAsync(asWarehouse, warehouse);
        Assert.Equal((1L, 3L, 3L, 1L), (cards["今天要進"]!.Value, cards["今天要出"]!.Value, cards["快沒了"]!.Value, cards["逾期未到"]!.Value));
        Assert.Equal(["quarter", "quarter", "quarter", "quarter"], warehouse.Widgets.Take(4).Select(w => w.Size));
        Assert.Equal("項低於最低庫存", warehouse.Widgets[2].Unit);
        var overdue = await asWarehouse.QueryListAsync(warehouse.Id, warehouse.Widgets.Single(w => w.Title == "逾期未到" && w.Type == "list").Id, new(), default);
        Assert.Equal("0722110003", Assert.Single(overdue.Items).Lookups!["supplier_phone"]);

        // 選便利貼：最近出貨新的排前面（還沒出的單在最前面）；請購建一筆請購單（數量＝缺口），調整庫存建一筆調整再填數量，現有庫存跟著變。
        var sticky = await Product("便利貼");
        var recent = await asWarehouse.QueryListAsync(warehouse.Id, warehouse.Widgets.Single(w => w.Title.StartsWith("最近出貨", StringComparison.Ordinal)).Id, new(sticky.Id), default);
        Assert.Equal("待出貨", recent.Items[0].Lookups!["ship_status"]);
        var context = warehouse.Widgets.Single(w => w.Title == "來龍去脈");
        Assert.Equal(["請購", "調整庫存"], context.Actions!.Select(a => a.Label));
        // 請購數量＝建議訂購＝最高 − 現有 − 已叫未到（便利貼有一張今天要到的 30 個，要扣掉，才不會重複請購）。
        Assert.Equal(30, N(sticky, "on_order"));
        var suggested = N(sticky, "max_stock") - N(sticky, "on_hand") - N(sticky, "on_order");
        Assert.True(suggested > 0);
        Assert.Equal(suggested, N(sticky, "suggest_order"));
        var request = await asWarehouse.RunActionAsync(warehouse.Id, context.Id, context.Actions![0].Id, new(sticky.Id, sticky.Version), default);
        Assert.Equal((tables["請購單"].Id, suggested, "open"), (request.TableId, N(request, "quantity"), request.Data.GetProperty("status").GetString()));
        var adjustment = await asWarehouse.RunActionAsync(warehouse.Id, context.Id, context.Actions![1].Id, new(sticky.Id, sticky.Version), default);
        await records.UpdateAsync(tables["庫存調整"].Id, adjustment.Id, new(J(new { quantity = -2 }), adjustment.Version));
        Assert.Equal(N(sticky, "on_hand") - 2, N(await Product("便利貼"), "on_hand"));
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() =>
            asSales.RunActionAsync(warehouse.Id, context.Id, context.Actions![0].Id, new(sticky.Id, sticky.Version), default))).Code);

        // 今天要進的進貨單按「入庫」：便利貼現有庫存 +30，今天要進變 0；便利貼不再缺，業務頁的缺貨單只剩碳粉匣那張。
        var incoming = warehouse.Widgets.Single(w => w.Title == "今天要進" && w.Type == "list");
        var po = Assert.Single((await asWarehouse.QueryListAsync(warehouse.Id, incoming.Id, new(), default)).Items);
        var before = N(await Product("便利貼"), "on_hand");
        await asWarehouse.RunActionAsync(warehouse.Id, incoming.Id, Assert.Single(incoming.Actions!).Id, new(po.Id, po.Version), default);
        Assert.Equal(before + 30, N(await Product("便利貼"), "on_hand"));
        Assert.Equal(0L, (await CardsAsync(asWarehouse, warehouse))["今天要進"]!.Value);
        Assert.Equal(1L, (await CardsAsync(asSales, sales))["缺貨要跟客戶說"]!.Value);

        // 入庫後已叫未到歸 0，建議訂購＝最高 − 現有；庫存調整到超過最高時給 0，不會是負數。
        var stocked = await Product("便利貼");
        Assert.Equal((0m, N(stocked, "max_stock") - N(stocked, "on_hand")), (N(stocked, "on_order"), N(stocked, "suggest_order")));
        await records.CreateAsync(tables["庫存調整"].Id, new(J(new { product_id = sticky.Id, quantity = 500, adjusted_on = Today() })));
        Assert.Equal(0m, N(await Product("便利貼"), "suggest_order"));
    }
}
