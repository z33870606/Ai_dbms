using System.Text.Json;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>流程七批次一：欄位類型建錯可以改、計算欄可設小數位數。</summary>
public sealed class FieldConversionTests
{
    private static FieldConversion Conversion(AppDbContext db, Guid tenant) =>
        new(new PostgresTableRepository(db), new PostgresRecordRepository(db), new PostgresViewRepository(db),
            new PostgresDashboardRepository(db), new PostgresAutomationStore(db), new Tenant(tenant), new Clock(), new EfUnitOfWork(db));

    [Fact]
    public async Task Text_becomes_number_after_a_dry_run_and_unconvertible_values_need_consent()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var table = await tables.CreateAsync(new("改類型", [
            AddFieldRequest.Text("name", "名稱", false, 1),
            AddFieldRequest.Text("qty", "數量", true, 1)]));
        var qty = table.Fields[1];
        var a = await records.CreateAsync(table.Id, new(J(new { name = "甲", qty = "1,200" })));
        var b = await records.CreateAsync(table.Id, new(J(new { name = "乙", qty = " 3.5 " })));
        var c = await records.CreateAsync(table.Id, new(J(new { name = "丙", qty = "很多" })));
        var conversion = Conversion(db, tenant);

        var preview = await conversion.ConvertAsync(table.Id, qty.Id, new(FieldType.Number, table.Version, DryRun: true));
        Assert.Null(preview.Table);
        Assert.Equal(3, preview.Total);
        Assert.Equal(1, preview.Failed);
        Assert.Equal(["很多"], preview.Samples);
        Assert.True(preview.RequiredDropped);
        Assert.Equal(FieldType.Text, (await tables.GetAsync(table.Id))!.Fields[1].Type);

        var lossy = await Assert.ThrowsAsync<ConflictException>(() => conversion.ConvertAsync(table.Id, qty.Id, new(FieldType.Number, table.Version)));
        Assert.Equal("field_conversion_lossy", lossy.Code);
        await Assert.ThrowsAsync<ConflictException>(() => conversion.ConvertAsync(table.Id, qty.Id, new(FieldType.Number, table.Version - 1, ClearInvalid: true)));

        var done = await conversion.ConvertAsync(table.Id, qty.Id, new(FieldType.Number, table.Version, ClearInvalid: true));
        var field = done.Table!.Fields[1];
        Assert.Equal(FieldType.Number, field.Type);
        Assert.Equal(qty.Id, field.Id);
        Assert.Equal(qty.FieldKey, field.FieldKey);
        Assert.False(field.Required);
        Assert.Equal(table.Version + 1, done.Table.Version);
        Assert.Equal(1200m, (await records.GetAsync(table.Id, a.Id))!.Data.GetProperty("qty").GetDecimal());
        Assert.Equal(3.5m, (await records.GetAsync(table.Id, b.Id))!.Data.GetProperty("qty").GetDecimal());
        Assert.False((await records.GetAsync(table.Id, c.Id))!.Data.TryGetProperty("qty", out _));
        // 新類型立刻照數字規則驗證。
        await Assert.ThrowsAsync<RecordValidationException>(() => records.CreateAsync(table.Id, new(J(new { qty = "十" }))));
        await records.CreateAsync(table.Id, new(J(new { qty = 7 })));
    }

    [Fact]
    public async Task Text_becomes_single_select_with_one_option_per_value_and_back_to_text()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var table = await tables.CreateAsync(new("轉單選", [AddFieldRequest.Text("status", "狀態", false, 1), AddFieldRequest.Text("day", "日期", false, 1)]));
        var status = table.Fields[0];
        var first = await records.CreateAsync(table.Id, new(J(new { status = "處理中", day = "2026/11/1" })));
        await records.CreateAsync(table.Id, new(J(new { status = "完成" })));
        await records.CreateAsync(table.Id, new(J(new { status = "處理中" })));
        var conversion = Conversion(db, tenant);

        var select = await conversion.ConvertAsync(table.Id, status.Id, new(FieldType.SingleSelect, table.Version));
        Assert.Equal(["處理中", "完成"], select.Options);
        var options = select.Table!.Fields[0].Options;
        Assert.Equal(2, options.Count);
        var stored = (await records.GetAsync(table.Id, first.Id))!.Data.GetProperty("status").GetString();
        Assert.Equal(options.Single(o => o.Label == "處理中").Value, stored);

        var date = await conversion.ConvertAsync(table.Id, table.Fields[1].Id, new(FieldType.Date, select.Table.Version));
        Assert.Equal(0, date.Failed);
        Assert.Equal("2026-11-01", (await records.GetAsync(table.Id, first.Id))!.Data.GetProperty("day").GetString());

        var back = await conversion.ConvertAsync(table.Id, status.Id, new(FieldType.Text, date.Table!.Version));
        Assert.Equal(FieldType.Text, back.Table!.Fields[0].Type);
        Assert.Equal("處理中", (await records.GetAsync(table.Id, first.Id))!.Data.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Fields_used_elsewhere_or_of_other_types_cannot_change_type()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant);
        var table = await tables.CreateAsync(new("被用到", [
            AddFieldRequest.Number("price", "單價", false, 1, NumberMode.Decimal),
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer),
            AddFieldRequest.Text("note", "備註", false, 1)]));
        table = await tables.AddFieldAsync(table.Id, AddFieldRequest.Formula("total", "小計", table.Version, "{price} * {qty}"));
        var conversion = Conversion(db, tenant);

        var used = await Assert.ThrowsAsync<ConflictException>(() => conversion.ConvertAsync(table.Id, table.Fields[0].Id, new(FieldType.Text, table.Version)));
        Assert.Equal("field_in_use", used.Code);
        var usages = JsonSerializer.SerializeToElement(used.Details["usages"]);
        Assert.Equal("formula", usages[0].GetProperty("kind").GetString());
        Assert.Equal("小計", usages[0].GetProperty("name").GetString());

        var views = new SavedViewManagement(new PostgresViewRepository(db), new PostgresTableRepository(db), new Tenant(tenant));
        await views.SaveAsync(table.Id, null, new("有備註", new(Filters: [new(table.Fields[2].Id, "notEmpty")])), default);
        var byView = await Assert.ThrowsAsync<ConflictException>(() => conversion.ConvertAsync(table.Id, table.Fields[2].Id, new(FieldType.Number, table.Version)));
        Assert.Equal("view", JsonSerializer.SerializeToElement(byView.Details["usages"])[0].GetProperty("kind").GetString());

        var formula = await Assert.ThrowsAsync<RequestValidationException>(() => conversion.ConvertAsync(table.Id, table.Fields[3].Id, new(FieldType.Number, table.Version)));
        Assert.Equal("field_type_not_convertible", formula.Code);
    }

    [Fact]
    public async Task Decimals_round_stored_results_and_recompute_existing_records()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var table = await tables.CreateAsync(new("小數位數", [
            AddFieldRequest.Number("a", "金額", false, 1, NumberMode.Decimal),
            AddFieldRequest.Number("b", "人數", false, 1, NumberMode.Integer)]));
        table = await tables.AddFieldAsync(table.Id, AddFieldRequest.Formula("avg", "平均", table.Version, "{a} / {b}"));
        var avg = table.Fields[2];
        var record = await records.CreateAsync(table.Id, new(J(new { a = 10, b = 3 })));
        Assert.Equal(3.3333333333333333333333333333m, record.Data.GetProperty("avg").GetDecimal());

        var changed = await tables.ChangeDecimalsAsync(table.Id, avg.Id, new(2, table.Version));
        Assert.Equal(1, changed.Recomputed);
        Assert.Equal(2, changed.Table.Fields[2].Decimals);
        Assert.Equal(3.33m, (await records.GetAsync(table.Id, record.Id))!.Data.GetProperty("avg").GetDecimal());
        var half = await records.CreateAsync(table.Id, new(J(new { a = 1, b = 8 })));
        Assert.Equal(0.13m, half.Data.GetProperty("avg").GetDecimal());
        Assert.Equal(2, (await tables.GetAsync(table.Id))!.Fields[2].Decimals);

        await Assert.ThrowsAsync<RequestValidationException>(() => tables.ChangeDecimalsAsync(table.Id, avg.Id, new(11, changed.Table.Version)));
        await Assert.ThrowsAsync<RequestValidationException>(() => tables.ChangeDecimalsAsync(table.Id, table.Fields[0].Id, new(1, changed.Table.Version)));
        var cleared = await tables.ChangeDecimalsAsync(table.Id, avg.Id, new(null, changed.Table.Version));
        Assert.Null(cleared.Table.Fields[2].Decimals);
        Assert.Equal(3.3333333333333333333333333333m, (await records.GetAsync(table.Id, record.Id))!.Data.GetProperty("avg").GetDecimal());
    }
}
