using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>流程七批次三：欄位設定的規則（限制可整組取代與清除）、工具列搜尋比對所有欄位。</summary>
public sealed class FieldRulesTests
{
    [Fact]
    public async Task Limits_are_replaced_as_a_whole_checked_against_existing_data_and_can_be_cleared()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var table = await tables.CreateAsync(new("規則", [
            AddFieldRequest.Text("name", "名稱", false, 1, minLength: 1, maxLength: 20),
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer, 0, 100)]));
        await records.CreateAsync(table.Id, new(J(new { name = "六個字的名稱", qty = 50 })));
        var name = table.Fields[0]; var qty = table.Fields[1];

        var rejected = await Assert.ThrowsAsync<SchemaChangeRejectedException>(() =>
            tables.UpdateFieldAsync(table.Id, name.Id, new(null, table.Version, MaxLength: 5, ReplaceLimits: true)));
        Assert.Equal(1, rejected.AffectedRecordCount);

        table = await tables.UpdateFieldAsync(table.Id, name.Id, new(null, table.Version, MaxLength: 10, ReplaceLimits: true, Required: true));
        var updated = table.Fields[0];
        Assert.Null(updated.MinLength);
        Assert.Equal(10, updated.MaxLength);
        Assert.True(updated.Required);

        table = await tables.UpdateFieldAsync(table.Id, qty.Id, new(null, table.Version, ReplaceLimits: true));
        Assert.Null(table.Fields[1].Min);
        Assert.Null(table.Fields[1].Max);
        await records.CreateAsync(table.Id, new(J(new { name = "可以", qty = 500 })));
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            tables.UpdateFieldAsync(table.Id, qty.Id, new(null, table.Version, Min: 10, Max: 1, ReplaceLimits: true)));
    }

    [Fact]
    public async Task Toolbar_search_matches_text_numbers_dates_and_option_names_but_is_not_saved_in_views()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var table = await tables.CreateAsync(new("搜尋", [
            AddFieldRequest.Text("name", "名稱", false, 1),
            AddFieldRequest.Text("note", "備註", false, 1),
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer),
            AddFieldRequest.Date("day", "日期", false, 1),
            AddFieldRequest.SingleSelect("status", "狀態", false, 1, [new("open", "處理中", true), new("done", "完成", true)])]));
        await records.CreateAsync(table.Id, new(J(new { name = "甲", note = "急件 100%", qty = 1200, day = "2026-11-01", status = "open" })));
        await records.CreateAsync(table.Id, new(J(new { name = "乙", qty = 7, day = "2026-12-24", status = "done" })));

        async Task<string[]> Find(string text) =>
            (await records.QueryViewAsync(table.Id, new(new(Search: text), 1, 50))).Items.Select(r => r.Data.GetProperty("name").GetString()!).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(["甲"], await Find("急件"));
        Assert.Equal(["甲"], await Find("1200"));
        Assert.Equal(["乙"], await Find("12-24"));
        Assert.Equal(["甲"], await Find("處理"));
        Assert.Equal(["甲"], await Find("100%"));
        Assert.Empty(await Find("不存在"));
        Assert.Equal(["乙", "甲"], await Find("  "));

        var report = new ReportManagement(new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(tenant));
        var totals = await report.TotalsAsync(table.Id, new(new(Search: "完成"), [table.Fields[2].Id]), default);
        Assert.Equal(1L, totals.Count);

        var views = new SavedViewManagement(new PostgresViewRepository(db), new PostgresTableRepository(db), new Tenant(tenant));
        var saved = await views.SaveAsync(table.Id, null, new("含搜尋", new(Search: "甲")), default);
        Assert.Null(saved.Definition.Search);
    }
}
