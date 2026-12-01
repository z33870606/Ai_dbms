using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Formulas;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>
/// 統計明細表的條件、期間與平均：條件可以用明細的帶入欄（狀態、日期帶自單頭），
/// 改單頭時母表跟著重算；「近 N 天」每天重算，且不寫修改紀錄。
/// </summary>
public sealed class RollupOptionsTests
{
    private static string Day(int fromToday) =>
        FormRules.Today(DateTimeOffset.UtcNow).AddDays(fromToday).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed record Shop(TableView Products, TableView Orders, TableView Lines);

    /// <summary>商品 ← 明細 → 單頭（狀態、日期）；明細帶入單頭的狀態與日期。</summary>
    private static async Task<Shop> CreateShopAsync(AppDbContext db, Guid tenant)
    {
        var tables = Tables(db, tenant);
        var products = await tables.CreateAsync(new("商品", [AddFieldRequest.Text("name", "名稱", true, 1)]));
        var orders = await tables.CreateAsync(new("單頭",
        [
            AddFieldRequest.Date("date", "日期", true, 1),
            AddFieldRequest.SingleSelect("status", "狀態", true, 1, [new("pending", "待出貨", true), new("shipped", "已出貨", true)]),
        ]));
        var lines = await tables.CreateAsync(new("明細",
        [
            AddFieldRequest.Link("order", "單頭", true, 1, orders.Id, isDetail: true),
            AddFieldRequest.Link("product", "商品", true, 1, products.Id),
            AddFieldRequest.Number("qty", "數量", true, 1, NumberMode.Integer),
        ]));
        var order = lines.Fields.Single(f => f.FieldKey == "order").Id;
        lines = await tables.AddFieldAsync(lines.Id, AddFieldRequest.Lookup("status", "出貨狀態", false, lines.Version, order, orders.Fields.Single(f => f.FieldKey == "status").Id));
        lines = await tables.AddFieldAsync(lines.Id, AddFieldRequest.Lookup("date", "出貨日期", false, lines.Version, order, orders.Fields.Single(f => f.FieldKey == "date").Id));
        return new(products, orders, lines);
    }

    private static Guid F(TableView table, string key) => table.Fields.Single(f => f.FieldKey == key).Id;

    private static RollupOptions Shipped(Shop shop, int? days = null, string function = "sum") =>
        new(function, [new RollupCondition(F(shop.Lines, "status"), "eq", J("shipped"))],
            days is null ? null : F(shop.Lines, "date"), days);

    private static async Task<decimal?> ValueAsync(AppDbContext db, Guid tenant, Guid tableId, Guid recordId, string key)
    {
        var record = await Records(db, tenant).GetAsync(tableId, recordId);
        var value = record!.Data.GetProperty(key);
        return value.ValueKind is System.Text.Json.JsonValueKind.Null ? null : value.GetDecimal();
    }

    [Fact]
    public async Task Conditions_on_lookups_period_and_average_follow_changes_to_the_header()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var shop = await CreateShopAsync(db, tenant);
        var tables = Tables(db, tenant);
        var products = shop.Products;
        var link = F(shop.Lines, "product");
        var qty = F(shop.Lines, "qty");
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("shipped", "已出貨", products.Version, rollupLinkFieldId: link, rollupSourceFieldId: qty, rollup: Shipped(shop)));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("qty30", "近30天", products.Version, rollupLinkFieldId: link, rollupSourceFieldId: qty, rollup: Shipped(shop, 30)));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("count30", "近30天筆數", products.Version, rollupLinkFieldId: link, rollupSourceFieldId: link, rollup: Shipped(shop, 30)));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("avg", "平均", products.Version, rollupLinkFieldId: link, rollupSourceFieldId: qty, rollup: Shipped(shop, function: "avg")));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("all", "全部", products.Version, rollupLinkFieldId: link, rollupSourceFieldId: qty));
        Assert.Null(products.Fields.Single(f => f.FieldKey == "all").Rollup);
        Assert.Equal(30, products.Fields.Single(f => f.FieldKey == "qty30").Rollup!.PeriodDays);

        var records = Records(db, tenant);
        var pen = await records.CreateAsync(products.Id, new(J(new { name = "筆" })));
        var old = await records.CreateAsync(shop.Orders.Id, new(J(new { date = Day(-40), status = "shipped" })));
        var recent = await records.CreateAsync(shop.Orders.Id, new(J(new { date = Day(-3), status = "shipped" })));
        var waiting = await records.CreateAsync(shop.Orders.Id, new(J(new { date = Day(0), status = "pending" })));
        var future = await records.CreateAsync(shop.Orders.Id, new(J(new { date = Day(2), status = "shipped" })));
        await records.CreateAsync(shop.Lines.Id, new(J(new { order = old.Id, product = pen.Id, qty = 10 })));
        await records.CreateAsync(shop.Lines.Id, new(J(new { order = recent.Id, product = pen.Id, qty = 4 })));
        await records.CreateAsync(shop.Lines.Id, new(J(new { order = waiting.Id, product = pen.Id, qty = 7 })));
        await records.CreateAsync(shop.Lines.Id, new(J(new { order = future.Id, product = pen.Id, qty = 1 })));

        Assert.Equal(15, await ValueAsync(db, tenant, products.Id, pen.Id, "shipped"));
        Assert.Equal(4, await ValueAsync(db, tenant, products.Id, pen.Id, "qty30"));
        Assert.Equal(1, await ValueAsync(db, tenant, products.Id, pen.Id, "count30"));
        Assert.Equal(5, await ValueAsync(db, tenant, products.Id, pen.Id, "avg"));
        Assert.Equal(22, await ValueAsync(db, tenant, products.Id, pen.Id, "all"));

        // 改單頭（明細本身沒變）：待出貨改已出貨、日期搬進近 30 天，商品的統計跟著變。
        var current = await records.GetAsync(shop.Orders.Id, waiting.Id);
        await records.UpdateAsync(shop.Orders.Id, waiting.Id, new(J(new { status = "shipped" }), current!.Version));
        current = await records.GetAsync(shop.Orders.Id, old.Id);
        await records.UpdateAsync(shop.Orders.Id, old.Id, new(J(new { date = Day(-29) }), current!.Version));
        Assert.Equal(22, await ValueAsync(db, tenant, products.Id, pen.Id, "shipped"));
        Assert.Equal(21, await ValueAsync(db, tenant, products.Id, pen.Id, "qty30"));
        Assert.Equal(3, await ValueAsync(db, tenant, products.Id, pen.Id, "count30"));
        Assert.Equal(5.5m, await ValueAsync(db, tenant, products.Id, pen.Id, "avg"));

        // 沒有符合的明細：加總與筆數是 0，平均是空白。
        var empty = await records.CreateAsync(products.Id, new(J(new { name = "空" })));
        Assert.Equal(0, await ValueAsync(db, tenant, products.Id, empty.Id, "qty30"));
        Assert.Null(await ValueAsync(db, tenant, products.Id, empty.Id, "avg"));

        // 條件用到的欄位不能刪。
        var linesVersion = (await tables.GetAsync(shop.Lines.Id))!.Version;
        Assert.Equal("rollup_source_in_use", (await Assert.ThrowsAsync<ConflictException>(() =>
            tables.DeleteFieldAsync(shop.Lines.Id, F(shop.Lines, "date"), linesVersion))).Code);
    }

    /// <summary>
    /// 庫存（期初－已出貨）的邊界：狀態改回、改數量、刪除與還原明細、明細改成另一個商品、日期跨出期間又搬回來。
    /// </summary>
    [Fact]
    public async Task Stock_stays_correct_when_status_reverts_lines_are_deleted_restored_or_moved_and_dates_cross_the_period()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var shop = await CreateShopAsync(db, tenant);
        var tables = Tables(db, tenant);
        var link = F(shop.Lines, "product");
        var qty = F(shop.Lines, "qty");
        var products = await tables.AddFieldAsync(shop.Products.Id, AddFieldRequest.Number("opening", "期初", false, shop.Products.Version, NumberMode.Integer));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("shipped", "已出貨", products.Version, rollupLinkFieldId: link, rollupSourceFieldId: qty, rollup: Shipped(shop)));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("qty30", "近30天", products.Version, rollupLinkFieldId: link, rollupSourceFieldId: qty, rollup: Shipped(shop, 30)));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("stock", "現有庫存", products.Version, "IFBLANK({opening}, 0) - {shipped}"));

        var records = Records(db, tenant);
        var pen = await records.CreateAsync(products.Id, new(J(new { name = "筆", opening = 100 })));
        var cup = await records.CreateAsync(products.Id, new(J(new { name = "杯" })));
        var order = await records.CreateAsync(shop.Orders.Id, new(J(new { date = Day(-5), status = "shipped" })));
        var a = await records.CreateAsync(shop.Lines.Id, new(J(new { order = order.Id, product = pen.Id, qty = 10 })));
        var b = await records.CreateAsync(shop.Lines.Id, new(J(new { order = order.Id, product = pen.Id, qty = 4 })));
        async Task<(decimal? Stock, decimal? Qty30)> Pen() =>
            (await ValueAsync(db, tenant, products.Id, pen.Id, "stock"), await ValueAsync(db, tenant, products.Id, pen.Id, "qty30"));
        Assert.Equal((86m, 14m), await Pen());

        // 已出貨改回待出貨：庫存加回來；再改成已出貨又扣掉。
        async Task SetOrderAsync(object change)
        {
            var current = await records.GetAsync(shop.Orders.Id, order.Id);
            await records.UpdateAsync(shop.Orders.Id, order.Id, new(J(change), current!.Version));
        }
        await SetOrderAsync(new { status = "pending" });
        Assert.Equal((100m, 0m), await Pen());
        await SetOrderAsync(new { status = "shipped" });
        Assert.Equal((86m, 14m), await Pen());

        // 改數量。
        var current = await records.GetAsync(shop.Lines.Id, a.Id);
        await records.UpdateAsync(shop.Lines.Id, a.Id, new(J(new { qty = 12 }), current!.Version));
        Assert.Equal((84m, 16m), await Pen());

        // 刪除明細庫存加回來，從回收區還原又扣掉。
        current = await records.GetAsync(shop.Lines.Id, b.Id);
        await records.DeleteAsync(shop.Lines.Id, b.Id, current!.Version);
        Assert.Equal((88m, 12m), await Pen());
        await records.RestoreAsync(shop.Lines.Id, b.Id, current.Version + 1);
        Assert.Equal((84m, 16m), await Pen());

        // 明細改成另一個商品：原商品加回、新商品扣掉（期初空白當 0）。
        current = await records.GetAsync(shop.Lines.Id, b.Id);
        await records.UpdateAsync(shop.Lines.Id, b.Id, new(J(new { product = cup.Id }), current!.Version));
        Assert.Equal((88m, 12m), await Pen());
        Assert.Equal(-4, await ValueAsync(db, tenant, products.Id, cup.Id, "stock"));

        // 日期跨出近 30 天：庫存不變、近 30 天變少；搬回期間內又算進來。今天算在內、明天不算。
        await SetOrderAsync(new { date = Day(-30) });
        Assert.Equal((88m, 0m), await Pen());
        await SetOrderAsync(new { date = Day(-29) });
        Assert.Equal((88m, 12m), await Pen());
        await SetOrderAsync(new { date = Day(0) });
        Assert.Equal((88m, 12m), await Pen());
        await SetOrderAsync(new { date = Day(1) });
        Assert.Equal((88m, 0m), await Pen());
    }

    [Fact]
    public async Task Invalid_rollup_options_are_rejected()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var shop = await CreateShopAsync(db, tenant);
        var tables = Tables(db, tenant);
        var link = F(shop.Lines, "product");
        var qty = F(shop.Lines, "qty");
        var status = F(shop.Lines, "status");
        RollupOptions[] invalid =
        [
            new("median"),
            new("avg"), // 平均不能用在筆數（來源是連結）
            new("sum", [new RollupCondition(status, "eq", J("cancelled"))]),
            new("sum", [new RollupCondition(status, "gt", J("shipped"))]),
            new("sum", [new RollupCondition(qty, "gt", J("3"))]),
            new("sum", [new RollupCondition(Guid.NewGuid(), "eq", J("x"))]),
            new("sum", [], qty, 30),
            new("sum", [], F(shop.Lines, "date"), 0),
            new("sum", [], F(shop.Lines, "date")),
            new("sum", [new RollupCondition(qty, "gt", CompareFieldId: status)]),        // 和另一欄比只限數字欄
            new("sum", [new RollupCondition(qty, "gt", J(1), CompareFieldId: qty)]),      // 不能和自己比、不能再帶值
            new("sum", [new RollupCondition(qty, "contains", CompareFieldId: Guid.NewGuid())]),
        ];
        for (var i = 0; i < invalid.Length; i++)
        {
            var source = i == 1 ? link : qty;
            var error = await Assert.ThrowsAsync<RequestValidationException>(() => tables.AddFieldAsync(shop.Products.Id,
                AddFieldRequest.Formula("r", "統計", shop.Products.Version, rollupLinkFieldId: link, rollupSourceFieldId: source, rollup: invalid[i])));
            Assert.Equal("invalid_rollup", error.Code);
        }

        // 連結條件的值統一存成小寫 Id，大寫送來也比得到；改單頭「狀態」的類型會被擋（條件經帶入欄用到它）。
        var records = Records(db, tenant);
        var pen = await records.CreateAsync(shop.Products.Id, new(J(new { name = "筆" })));
        var order = await records.CreateAsync(shop.Orders.Id, new(J(new { date = Day(0), status = "shipped" })));
        await records.CreateAsync(shop.Lines.Id, new(J(new { order = order.Id, product = pen.Id, qty = 3 })));
        var byOrder = await tables.AddFieldAsync(shop.Products.Id, AddFieldRequest.Formula("byorder", "這張單", shop.Products.Version,
            rollupLinkFieldId: link, rollupSourceFieldId: qty,
            rollup: new("sum", [new RollupCondition(F(shop.Lines, "order"), "eq", J(order.Id.ToString("D").ToUpperInvariant()))])));
        Assert.Equal(order.Id.ToString("D"), byOrder.Fields.Single(f => f.FieldKey == "byorder").Rollup!.Filters[0].Value!.Value.GetString());
        Assert.Equal(3, await ValueAsync(db, tenant, byOrder.Id, pen.Id, "byorder"));
        var shipped = await tables.AddFieldAsync(byOrder.Id, AddFieldRequest.Formula("shipped", "已出貨", byOrder.Version,
            rollupLinkFieldId: link, rollupSourceFieldId: qty, rollup: Shipped(shop)));
        var conversion = new FieldConversion(new PostgresTableRepository(db), new PostgresRecordRepository(db), new PostgresViewRepository(db),
            new PostgresDashboardRepository(db), new PostgresAutomationStore(db), new Tenant(tenant), new Clock(), new EfUnitOfWork(db));
        var orders = (await tables.GetAsync(shop.Orders.Id))!;
        Assert.Equal("field_in_use", (await Assert.ThrowsAsync<ConflictException>(() => conversion.ConvertAsync(
            orders.Id, F(orders, "status"), new ConvertFieldRequest(FieldType.Text, orders.Version, ClearInvalid: true)))).Code);
        var products = shipped;

        // 日期條件可以用「今天」，數字條件用數字。
        var ok = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("r", "統計", products.Version,
            rollupLinkFieldId: link, rollupSourceFieldId: qty,
            rollup: new("sum", [new RollupCondition(F(shop.Lines, "date"), "lte", J("today")), new RollupCondition(qty, "gte", J(2))])));
        Assert.True(ok.Fields.Single(f => f.FieldKey == "r").Rollup!.DependsOnToday);
    }

    private static Task<int> HistoryCountAsync(AppDbContext db, Guid tenant) =>
        db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM record_changes WHERE \"TenantId\" = {tenant}").SingleAsync();

    [Fact]
    public async Task Daily_recompute_refreshes_stale_period_rollups_without_writing_history()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var shop = await CreateShopAsync(db, tenant);
        var tables = Tables(db, tenant);
        var link = F(shop.Lines, "product");
        var products = await tables.AddFieldAsync(shop.Products.Id, AddFieldRequest.Formula("qty30", "近30天", shop.Products.Version,
            rollupLinkFieldId: link, rollupSourceFieldId: F(shop.Lines, "qty"), rollup: Shipped(shop, 30)));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Formula("daily", "日均", products.Version, "{qty30} / 30"));
        var records = Records(db, tenant);
        var pen = await records.CreateAsync(products.Id, new(J(new { name = "筆" })));
        var order = await records.CreateAsync(shop.Orders.Id, new(J(new { date = Day(-10), status = "shipped" })));
        await records.CreateAsync(shop.Lines.Id, new(J(new { order = order.Id, product = pen.Id, qty = 30 })));
        Assert.Equal(30, await ValueAsync(db, tenant, products.Id, pen.Id, "qty30"));

        // 模擬「昨天算好、今天已過期」的值：直接改資料庫裡存的結果。
        var key = "qty30";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE records SET \"Data\" = jsonb_set(jsonb_set(\"Data\", ARRAY[{key}], '99'), ARRAY['daily'], '3.3') WHERE \"Id\" = {pen.Id}");
        var historyBefore = await HistoryCountAsync(db, tenant);

        var recompute = new DailyRecompute(new PostgresTableRepository(db), new PostgresRecordRepository(db), new EfUnitOfWork(db), new Clock());
        Assert.Equal(1, await recompute.RunAsync(tenant, default));
        Assert.Equal(30, await ValueAsync(db, tenant, products.Id, pen.Id, "qty30"));
        Assert.Equal(1, await ValueAsync(db, tenant, products.Id, pen.Id, "daily"));
        Assert.Equal(historyBefore, await HistoryCountAsync(db, tenant));

        // 值沒變就不寫；背景服務列得到這個工作區。
        Assert.Equal(0, await recompute.RunAsync(tenant, default));
        Assert.Contains(tenant, await new PostgresDateDependentTenants(db).ListAsync(default));
    }

    [Fact]
    public async Task A_condition_can_compare_two_number_fields_through_a_lookup_and_follows_the_product()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var shop = await CreateShopAsync(db, tenant);
        var tables = Tables(db, tenant);
        var products = await tables.AddFieldAsync(shop.Products.Id, AddFieldRequest.Number("stock", "現有庫存", false, shop.Products.Version, NumberMode.Integer));
        var lines = await tables.AddFieldAsync(shop.Lines.Id, AddFieldRequest.Lookup("stock", "商品現有庫存", false, shop.Lines.Version, F(shop.Lines, "product"), F(products, "stock")));
        // 單頭：數量比商品現有庫存多的明細有幾筆（出貨頁的「庫存不夠」）。
        var over = new RollupOptions("sum", [new RollupCondition(F(lines, "qty"), "gt", CompareFieldId: F(lines, "stock"))]);
        var orders = await tables.AddFieldAsync(shop.Orders.Id, AddFieldRequest.Formula("over", "庫存不夠", shop.Orders.Version,
            rollupLinkFieldId: F(lines, "order"), rollupSourceFieldId: F(lines, "order"), rollup: over));
        Assert.Equal(F(lines, "stock"), orders.Fields.Single(f => f.FieldKey == "over").Rollup!.Filters[0].CompareFieldId);

        var records = Records(db, tenant);
        var toner = await records.CreateAsync(shop.Products.Id, new(J(new { name = "碳粉匣", stock = 2 })));
        var order = await records.CreateAsync(shop.Orders.Id, new(J(new { date = Day(0), status = "pending" })));
        await records.CreateAsync(shop.Lines.Id, new(J(new { order = order.Id, product = toner.Id, qty = 3 })));
        await records.CreateAsync(shop.Lines.Id, new(J(new { order = order.Id, product = toner.Id, qty = 1 })));
        Assert.Equal(1m, await ValueAsync(db, tenant, shop.Orders.Id, order.Id, "over"));

        // 商品進貨後庫存變 5：沒有明細改，單頭照樣跟著重算成 0。
        var current = (await records.GetAsync(shop.Products.Id, toner.Id))!;
        await records.UpdateAsync(shop.Products.Id, toner.Id, new(J(new { stock = 5 }), current.Version));
        Assert.Equal(0m, await ValueAsync(db, tenant, shop.Orders.Id, order.Id, "over"));
    }
}
