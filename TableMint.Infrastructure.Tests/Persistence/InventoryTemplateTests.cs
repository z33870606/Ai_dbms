using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.JobRoles;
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
        Assert.Equal("出貨單", main.Name);

        var tables = await Tables(db, tenant).ListAsync();
        Assert.Equal(["出貨單", "出貨明細", "商品", "客戶"], tables.Select(t => t.Name).Order(StringComparer.Ordinal));
        var products = tables.Single(t => t.Name == "商品");
        Assert.Equal(["product_name", "unit_price", "on_hand", "min_stock", "max_stock", "shortage", "suggested", "suggested_amount"],
            products.Fields.Select(f => f.FieldKey));

        var roles = await new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(tenant)).ListAsync(default);
        Assert.Equal(["倉管", "出貨"], roles.Select(r => r.Name).Order(StringComparer.Ordinal));
        var warehouse = roles.Single(r => r.Name == "倉管");
        var shipping = roles.Single(r => r.Name == "出貨");

        var pages = await TemplateCenterTests.Pages(db, tenant).ListAsync(null, default);
        Assert.Empty(pages.Single(p => p.Name == "總覽").RoleIds);
        Assert.Equal([warehouse.Id], pages.Single(p => p.Name == "倉管頁").RoleIds);
        Assert.Equal([shipping.Id], pages.Single(p => p.Name == "出貨頁").RoleIds);

        // 範例資料以套用當天推算：今天待出貨 2、需要補貨 3、逾期未出貨 1（同 5090 畫面）。
        var overview = pages.Single(p => p.Name == "總覽");
        var numbers = await TemplateCenterTests.Pages(db, tenant).ComputePageAsync(overview.Id, default);
        var byTitle = overview.Widgets.Where(w => w.Type == "kpi").ToDictionary(w => w.Title, w => numbers.Single(n => n.WidgetId == w.Id).Count);
        Assert.Equal(2, byTitle["今天待出貨"]);
        Assert.Equal(3, byTitle["需要補貨品項"]);
        Assert.Equal(1, byTitle["逾期未出貨"]);

        // 倉管看得到總覽與倉管頁，看不到出貨頁。
        var asWarehouse = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(warehouse.Id));
        Assert.Equal(["倉管頁", "總覽"], (await asWarehouse.ListAsync(null, default)).Select(p => p.Name).Order(StringComparer.Ordinal));
        var shippingPage = pages.Single(p => p.Name == "出貨頁");
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => asWarehouse.ComputePageAsync(shippingPage.Id, default))).Code);
        var restock = pages.Single(p => p.Name == "倉管頁").Widgets.Single(w => w.Type == "list");
        Assert.Equal(3, (await asWarehouse.QueryListAsync(pages.Single(p => p.Name == "倉管頁").Id, restock.Id, new(), default)).TotalCount);

        // 出貨頁：出貨品項跟著今天的出貨單，直接顯示商品的現有與最低庫存；點品項，商品庫存明細跟著那個商品。
        var lines = tables.Single(t => t.Name == "出貨明細");
        var items = shippingPage.Widgets.Single(w => w.Title == "出貨品項");
        var product = lines.Fields.Single(f => f.FieldKey == "product_id").Id;
        Assert.Equal([new LinkedColumn(product, products.Fields.Single(f => f.FieldKey == "on_hand").Id),
            new LinkedColumn(product, products.Fields.Single(f => f.FieldKey == "min_stock").Id)], items.LinkedColumns);
        var stock = shippingPage.Widgets.Single(w => w.Title == "商品庫存");
        Assert.Equal((items.Id, product, products.Id), (stock.FollowWidgetId!.Value, stock.FollowFieldId!.Value, stock.TableId));

        var asShipping = TemplateCenterTests.Pages(db, tenant, FixedViewer.Member(shipping.Id));
        var sh001 = (await Records(db, tenant).ListAsync(main.Id, new())).Items
            .Single(r => r.Data.GetProperty("ship_no").GetString() == "SH-001");
        Assert.Equal(2, (await asShipping.QueryListAsync(shippingPage.Id, items.Id, new(sh001.Id), default)).TotalCount);
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => asWarehouse.QueryListAsync(shippingPage.Id, items.Id, new(sh001.Id), default))).Code);
    }

    [Fact]
    public async Task Applying_inventory_twice_reuses_same_named_roles_and_suffixes_the_tables()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var center = TemplateCenterTests.Center(db, tenant);
        await center.ApplyAsync("inventory", new(Guid.NewGuid()), default);
        var second = await center.ApplyAsync("inventory", new(Guid.NewGuid()), default);

        Assert.Equal("出貨單 2", second.Name);
        var roles = await new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(tenant)).ListAsync(default);
        Assert.Equal(2, roles.Count);
        Assert.Equal(8, (await Tables(db, tenant).ListAsync()).Count);
    }
}
