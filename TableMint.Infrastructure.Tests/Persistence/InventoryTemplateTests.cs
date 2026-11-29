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

/// <summary>進銷存範本：一次建好表、計算欄、職務與三個頁面；每個職務看到自己的頁面，數字由後端依今天計算。</summary>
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
        Assert.Equal(["供應商", "出貨單", "出貨明細", "商品", "客戶", "進貨單", "進貨明細"], tables.Select(t => t.Name).Order(StringComparer.Ordinal));
        var products = tables.Single(t => t.Name == "商品");
        Assert.Equal(["product_name", "aliases", "unit_price", "main_supplier", "lead_days", "opening_stock", "safety_days",
                "received_total", "shipped_total", "pending_total", "ship_qty_90", "ship_count_90", "avg_cost",
                "on_hand", "available", "daily_usage", "safety_stock", "reorder_point", "shortage", "days_left"],
            products.Fields.Select(f => f.FieldKey));
        Assert.Equal(90, products.Fields.Single(f => f.FieldKey == "ship_qty_90").Rollup!.PeriodDays);
        Assert.Equal("avg", products.Fields.Single(f => f.FieldKey == "avg_cost").Rollup!.Function);

        var roles = await new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(tenant)).ListAsync(default);
        Assert.Equal(["倉管", "出貨"], roles.Select(r => r.Name).Order(StringComparer.Ordinal));
        var warehouse = roles.Single(r => r.Name == "倉管");
        var shipping = roles.Single(r => r.Name == "出貨");

        var pages = await TemplateCenterTests.Pages(db, tenant).ListAsync(null, default);
        Assert.Empty(pages.Single(p => p.Name == "總覽").RoleIds);
        Assert.Equal([warehouse.Id], pages.Single(p => p.Name == "倉管頁").RoleIds);
        Assert.Equal([shipping.Id], pages.Single(p => p.Name == "出貨頁").RoleIds);

        // 模擬歷史以套用當天推算：今天待出貨 2、今天要補 3（A4 影印紙、碳粉匣、便利貼）、逾期未出貨 1。
        var overview = pages.Single(p => p.Name == "總覽");
        var numbers = await TemplateCenterTests.Pages(db, tenant).ComputePageAsync(overview.Id, default);
        var byTitle = overview.Widgets.Where(w => w.Type == "kpi").ToDictionary(w => w.Title, w => numbers.Single(n => n.WidgetId == w.Id).Count);
        Assert.Equal(2, byTitle["今天待出貨"]);
        Assert.Equal(3, byTitle["今天要補"]);
        Assert.Equal(1, byTitle["逾期未出貨"]);

        // 倉管看得到總覽與倉管頁，看不到出貨頁；「今天要補」最快撐不住的排前面，「資料不足」是出貨少於 10 筆的三樣（B4 沒有模擬歷史）。
        var asWarehouse = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(warehouse.Id));
        Assert.Equal(["倉管頁", "總覽"], (await asWarehouse.ListAsync(null, default)).Select(p => p.Name).Order(StringComparer.Ordinal));
        var shippingPage = pages.Single(p => p.Name == "出貨頁");
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => asWarehouse.ComputePageAsync(shippingPage.Id, default))).Code);
        var warehousePage = pages.Single(p => p.Name == "倉管頁");
        var restock = warehousePage.Widgets.Single(w => w.Title == "今天要補" && w.Type == "list");
        var restockRows = await asWarehouse.QueryListAsync(warehousePage.Id, restock.Id, new(), default);
        Assert.Equal(["便利貼", "A4 影印紙（箱）", "碳粉匣"], restockRows.Items.Select(r => r.Data.GetProperty("product_name").GetString()));
        var lacking = warehousePage.Widgets.Single(w => w.Type == "list" && w.Title.StartsWith("資料不足", StringComparison.Ordinal));
        Assert.Equal(["B4 影印紙（箱）", "標籤貼紙", "釘書機"], (await asWarehouse.QueryListAsync(warehousePage.Id, lacking.Id, new(), default)).Items
            .Select(r => r.Data.GetProperty("product_name").GetString()).Order(StringComparer.Ordinal));

        // A4 影印紙：期初＋已入庫－已出貨；建議最低庫存＝日均用量 × 交期＋安全量，附依據（近 90 天 27 筆）。
        var records = Records(db, tenant);
        var all = (await records.ListAsync(products.Id, new(PageSize: 100))).Items;
        var paper = all.Single(r => r.Data.GetProperty("product_name").GetString() == "A4 影印紙（箱）");
        Assert.Equal(N(paper, "opening_stock") + N(paper, "received_total") - N(paper, "shipped_total"), N(paper, "on_hand"));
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
        Assert.Equal(["要出貨的單", "撿貨單", "今天已出貨", "品項"], shippingPage.Widgets.Select(w => w.Title));
        var todo = shippingPage.Widgets[0];
        var pick = shippingPage.Widgets[1];
        var items = shippingPage.Widgets[3];
        var product = lines.Fields.Single(f => f.FieldKey == "product_id").Id;
        var onHand = products.Fields.Single(f => f.FieldKey == "on_hand").Id;
        Assert.Equal([new LinkedColumn(product, onHand)], items.LinkedColumns);
        Assert.Equal([new ColumnLabel($"{product:D}/{onHand:D}", "庫存")], items.Labels);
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
        var tonerLine = tonerOrder.Items.Single(r => r.Lookups!["product_name"] == "碳粉匣");
        var toner = all.Single(r => r.Data.GetProperty("product_name").GetString() == "碳粉匣");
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
        Assert.Equal(2, roles.Count);
        Assert.Equal(14, (await Tables(db, tenant).ListAsync()).Count);
    }
}
