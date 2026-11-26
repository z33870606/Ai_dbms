using System.Text.Json;
using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>
/// 頁面直接顯示連結表的資料：清單可列出「商品 › 現有庫存」而不必在資料表加帶入欄；
/// 明細可跟著清單選的那筆「連到的」資料（點品項看那個商品）。
/// </summary>
public sealed class LinkedBlockTests
{
    private sealed record Fixture(Guid Tenant, TableView Suppliers, TableView Products, TableView Lines);

    // 供應商 ← 商品（含一個帶入欄）← 出貨品項。
    private static async Task<Fixture> SeedAsync(AppDbContext db)
    {
        var tenant = await Seed(db);
        var tables = Tables(db, tenant);
        var suppliers = await tables.CreateAsync(new("供應商", [AddFieldRequest.Text("name", "名稱", false, 1)]));
        var products = await tables.CreateAsync(new("商品", [
            AddFieldRequest.Text("name", "名稱", false, 1),
            AddFieldRequest.Number("on_hand", "現有庫存", false, 1, NumberMode.Integer)]));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Link("supplier", "供應商", false, products.Version, suppliers.Id));
        products = await tables.AddFieldAsync(products.Id, AddFieldRequest.Lookup("supplier_name", "供應商名稱", false, products.Version,
            products.Fields.Single(f => f.FieldKey == "supplier").Id, suppliers.Fields[0].Id));
        var lines = await tables.CreateAsync(new("出貨品項", [AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer)]));
        lines = await tables.AddFieldAsync(lines.Id, AddFieldRequest.Link("product", "商品", false, lines.Version, products.Id));
        return new(tenant, suppliers, products, lines);
    }

    private static Guid F(TableView table, string key) => table.Fields.Single(f => f.FieldKey == key).Id;

    private static DashboardWidget List(Guid tableId, IReadOnlyList<LinkedColumn>? linked = null, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), "list", "清單", tableId, null, "count", Size: "large", LinkedColumns: linked);

    [Fact]
    public async Task A_list_shows_fields_of_the_linked_table_and_the_setting_round_trips()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = TemplateCenterTests.Pages(db, f.Tenant);
        var linked = new LinkedColumn(F(f.Lines, "product"), F(f.Products, "on_hand"));

        var page = await pages.SaveAsync(null, new("出貨頁", [List(f.Lines.Id, [linked])]), default);
        var saved = Assert.Single((await pages.GetAsync(page.Id, default)).Widgets);
        Assert.Equal([linked], saved.LinkedColumns);
    }

    [Fact]
    public async Task Linked_columns_need_a_link_of_this_table_and_a_plain_field_of_the_linked_table()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = TemplateCenterTests.Pages(db, f.Tenant);
        var link = F(f.Lines, "product");
        async Task Rejected(DashboardWidget widget)
        {
            var error = await Assert.ThrowsAsync<RequestValidationException>(() => pages.SaveAsync(null, new("頁", [widget]), default));
            Assert.Equal("invalid_dashboard_widget", error.Code);
        }

        // 不是連結欄、對方的帶入欄（讀取時才算，不再往下串）。
        await Rejected(List(f.Lines.Id, [new(F(f.Lines, "qty"), F(f.Products, "on_hand"))]));
        await Rejected(List(f.Lines.Id, [new(link, F(f.Products, "supplier_name"))]));
        // 找不到的連結欄或對方欄位（例如之後被刪掉）直接略過，頁面照樣能存。
        var stale = await pages.SaveAsync(null, new("頁", [List(f.Lines.Id, [
            new(F(f.Products, "supplier"), F(f.Suppliers, "name")), new(link, F(f.Suppliers, "name")), new(link, F(f.Products, "on_hand"))])]), default);
        Assert.Equal([new LinkedColumn(link, F(f.Products, "on_hand"))], stale.Widgets[0].LinkedColumns);
        // 重複、超過上限、圖表與明細不能帶。
        await Rejected(List(f.Lines.Id, [new(link, F(f.Products, "on_hand")), new(link, F(f.Products, "on_hand"))]));
        await Rejected(List(f.Lines.Id, Enumerable.Repeat(0, DashboardManagement.MaxLinkedColumns + 1).Select(_ => new LinkedColumn(link, Guid.NewGuid())).ToArray()));
        await Rejected(new(Guid.NewGuid(), "kpi", "數", f.Lines.Id, null, "count", LinkedColumns: [new(link, F(f.Products, "on_hand"))]));
        var list = List(f.Lines.Id);
        await Assert.ThrowsAsync<RequestValidationException>(() => pages.SaveAsync(null, new("頁", [list,
            new(Guid.NewGuid(), "detail", "明細", f.Lines.Id, null, "count", FollowWidgetId: list.Id, LinkedColumns: [new(link, F(f.Products, "on_hand"))])]), default));

        // 對方表的一般欄位、計算結果（公式）可以。
        var products = await Tables(db, f.Tenant).AddFieldAsync(f.Products.Id, AddFieldRequest.Formula("double", "兩倍", f.Products.Version, "{on_hand} * 2"));
        await pages.SaveAsync(null, new("頁", [List(f.Lines.Id, [new(link, F(products, "name")), new(link, F(products, "double"))])]), default);
    }

    [Fact]
    public async Task A_detail_follows_the_record_that_the_selected_row_links_to()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = TemplateCenterTests.Pages(db, f.Tenant);
        var items = List(f.Lines.Id);
        DashboardWidget Detail(Guid tableId, Guid? followField) =>
            new(Guid.NewGuid(), "detail", "明細", tableId, null, "count", FollowWidgetId: items.Id, FollowFieldId: followField);

        // 點品項 → 那個商品；不給連結欄時仍是選的那一筆（同一張表）。
        var page = await pages.SaveAsync(null, new("出貨頁", [items, Detail(f.Products.Id, F(f.Lines, "product")), Detail(f.Lines.Id, null)]), default);
        Assert.Equal(F(f.Lines, "product"), page.Widgets[1].FollowFieldId);

        async Task Rejected(DashboardWidget detail) => Assert.Equal("invalid_dashboard_widget",
            (await Assert.ThrowsAsync<RequestValidationException>(() => pages.SaveAsync(null, new("頁", [items, detail]), default))).Code);
        // 連結欄指向的不是明細這張表、連結欄不在對方清單的表上、不同表又沒給連結欄。
        await Rejected(Detail(f.Suppliers.Id, F(f.Lines, "product")));
        await Rejected(Detail(f.Suppliers.Id, F(f.Products, "supplier")));
        await Rejected(Detail(f.Products.Id, null));
    }

    [Fact]
    public async Task Fields_shown_through_a_link_on_a_page_cannot_change_type()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = TemplateCenterTests.Pages(db, f.Tenant);
        var items = List(f.Lines.Id, [new(F(f.Lines, "product"), F(f.Products, "on_hand"))]);
        await pages.SaveAsync(null, new("出貨頁", [items]), default);
        var conversion = new FieldConversion(new PostgresTableRepository(db), new PostgresRecordRepository(db), new PostgresViewRepository(db),
            new PostgresDashboardRepository(db), new PostgresAutomationStore(db), new Tenant(f.Tenant), new Clock(), new EfUnitOfWork(db));

        var used = await Assert.ThrowsAsync<ConflictException>(() =>
            conversion.ConvertAsync(f.Products.Id, F(f.Products, "on_hand"), new(FieldType.Text, f.Products.Version)));
        Assert.Equal("field_in_use", used.Code);
        Assert.Equal("dashboard", JsonSerializer.SerializeToElement(used.Details["usages"])[0].GetProperty("kind").GetString());
    }

    [Fact]
    public async Task A_page_still_saves_after_a_field_shown_through_a_link_is_deleted()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var pages = TemplateCenterTests.Pages(db, f.Tenant);
        var items = List(f.Lines.Id, [new(F(f.Lines, "product"), F(f.Products, "on_hand")), new(F(f.Lines, "product"), F(f.Products, "name"))]);
        var page = await pages.SaveAsync(null, new("出貨頁", [items]), default);
        var tables = Tables(db, f.Tenant);
        var products = await tables.GetAsync(f.Products.Id);
        await tables.DeleteFieldAsync(f.Products.Id, F(f.Products, "on_hand"), products!.Version);

        var renamed = await pages.SaveAsync(page.Id, new("出貨工作", page.Widgets, page.Version), default);
        Assert.Equal([new LinkedColumn(F(f.Lines, "product"), F(f.Products, "name"))], renamed.Widgets[0].LinkedColumns);
    }
}
