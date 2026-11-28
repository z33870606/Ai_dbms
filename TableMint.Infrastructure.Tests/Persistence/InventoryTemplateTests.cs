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

        // 出貨頁：出貨品項跟著今天的出貨單，直接顯示商品的現有庫存與建議最低庫存；點品項，商品庫存明細跟著那個商品。
        var lines = tables.Single(t => t.Name == "出貨明細");
        var items = shippingPage.Widgets.Single(w => w.Title == "出貨品項");
        var product = lines.Fields.Single(f => f.FieldKey == "product_id").Id;
        Assert.Equal([new LinkedColumn(product, products.Fields.Single(f => f.FieldKey == "on_hand").Id),
            new LinkedColumn(product, products.Fields.Single(f => f.FieldKey == "reorder_point").Id)], items.LinkedColumns);
        var stock = shippingPage.Widgets.Single(w => w.Title == "商品庫存");
        Assert.Equal((items.Id, product, products.Id), (stock.FollowWidgetId!.Value, stock.FollowFieldId!.Value, stock.TableId));
        var shipments = tables.Single(t => t.Name == "出貨單");
        var todayPending = (await records.ListAsync(shipments.Id, new(PageSize: 100, FilterField: "status", FilterValue: "pending"))).Items
            .Where(r => r.Data.GetProperty("status").GetString() == "pending" && r.Data.GetProperty("ship_date").GetString() == Today())
            .OrderBy(r => r.Data.GetProperty("ship_no").GetString(), StringComparer.Ordinal).First();
        var asShipping = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(shipping.Id));
        Assert.Equal(2, (await asShipping.QueryListAsync(shippingPage.Id, items.Id, new(todayPending.Id), default)).TotalCount);
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => asWarehouse.QueryListAsync(shippingPage.Id, items.Id, new(todayPending.Id), default))).Code);

        // 情境一：今天待出貨的單（A4 影印紙 3 箱）改成已出貨，現有庫存跟著減少、近 90 天出貨多一筆。
        await records.UpdateAsync(shipments.Id, todayPending.Id, new(J(new { status = "shipped" }), todayPending.Version));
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
