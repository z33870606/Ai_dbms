using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class FormulaRecomputeTests
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ??
        "Host=localhost;Database=tablemint_test;Username=hui";

    [Fact]
    public async Task Changing_a_formula_recomputes_existing_records()
    {
        var tenantId = await SeedTenantAsync();
        var table = await CreateTableAsync(tenantId, "{qty} * {price}");
        var first = await Records(tenantId).CreateAsync(table.Id, new CreateRecordRequest(Json("""{"qty":2,"price":3}""")));
        var second = await Records(tenantId).CreateAsync(table.Id, new CreateRecordRequest(Json("""{"qty":4,"price":5}""")));
        var total = table.Fields.Single(field => field.FieldKey == "total");

        var result = await Tables(tenantId).ChangeFormulaAsync(
            table.Id,
            total.Id,
            new ChangeFormulaRequest("IF({qty} > 3, {qty} * {price}, 0) + 1", table.Version));

        Assert.Equal(2, result.Recomputed);
        Assert.Equal("IF({qty} > 3, {qty} * {price}, 0) + 1", result.Table.Fields.Single(f => f.Id == total.Id).Expression);
        Assert.Equal(1, await TotalAsync(tenantId, table.Id, first.Id));
        Assert.Equal(21, await TotalAsync(tenantId, table.Id, second.Id));
    }

    [Fact]
    public async Task Failed_recompute_keeps_the_old_formula_and_values()
    {
        var tenantId = await SeedTenantAsync();
        var table = await CreateTableAsync(tenantId, "{qty} * {price}");
        await Records(tenantId).CreateAsync(table.Id, new CreateRecordRequest(Json("""{"qty":4,"price":5}""")));
        var broken = await Records(tenantId).CreateAsync(table.Id, new CreateRecordRequest(Json("""{"qty":2,"price":3}""")));
        var total = table.Fields.Single(field => field.FieldKey == "total");

        var error = await Assert.ThrowsAsync<RequestValidationException>(() => Tables(tenantId).ChangeFormulaAsync(
            table.Id,
            total.Id,
            new ChangeFormulaRequest("{qty} / ({price} - 3)", table.Version)));

        Assert.Equal("formula_recompute_failed", error.Code);
        await using var read = CreateContext();
        var stored = await new PostgresTableRepository(read).GetAsync(tenantId, table.Id, default);
        Assert.Equal("{qty} * {price}", stored!.Fields.Single(f => f.Id == total.Id).Expression);
        Assert.Equal(table.Version, stored.Version);
        Assert.Equal(6, await TotalAsync(tenantId, table.Id, broken.Id));
    }

    [Fact]
    public async Task Changing_a_formula_into_a_cycle_is_rejected()
    {
        var tenantId = await SeedTenantAsync();
        var table = await CreateTableAsync(tenantId, "{qty} * {price}");
        var withDouble = await Tables(tenantId).AddFieldAsync(
            table.Id,
            AddFieldRequest.Formula("double", "兩倍", table.Version, "{total} * 2"));
        var total = withDouble.Fields.Single(field => field.FieldKey == "total");

        var error = await Assert.ThrowsAsync<RequestValidationException>(() => Tables(tenantId).ChangeFormulaAsync(
            table.Id,
            total.Id,
            new ChangeFormulaRequest("{double} + 1", withDouble.Version)));

        Assert.Equal("formula_cycle", error.Code);
    }

    [Fact]
    public async Task Count_rollup_follows_create_delete_and_relink()
    {
        var tenantId = await SeedTenantAsync();
        var tables = Tables(tenantId);
        var parent = await tables.CreateAsync(new CreateTableRequest("訂單", [AddFieldRequest.Text("name", "名稱", false, 1)]));
        var child = await tables.CreateAsync(new CreateTableRequest("明細",
        [
            AddFieldRequest.Link("order", "訂單", false, 1, parent.Id),
            AddFieldRequest.Number("amount", "金額", false, 1, NumberMode.Decimal),
        ]));
        var link = child.Fields.Single(field => field.FieldKey == "order");
        var amount = child.Fields.Single(field => field.FieldKey == "amount");
        parent = await tables.AddFieldAsync(parent.Id, AddFieldRequest.Formula("lines", "明細筆數", parent.Version, null, link.Id, link.Id));
        await tables.AddFieldAsync(parent.Id, AddFieldRequest.Formula("sum", "金額合計", parent.Version, null, link.Id, amount.Id));

        var records = Records(tenantId);
        var a = await records.CreateAsync(parent.Id, new CreateRecordRequest(Json("""{"name":"A"}""")));
        var b = await records.CreateAsync(parent.Id, new CreateRecordRequest(Json("""{"name":"B"}""")));
        var one = await records.CreateAsync(child.Id, new CreateRecordRequest(Json($$"""{"order":"{{a.Id:D}}","amount":10}""")));
        await records.CreateAsync(child.Id, new CreateRecordRequest(Json($$"""{"order":"{{a.Id:D}}","amount":5}""")));
        Assert.Equal((2m, 15m), await RollupAsync(tenantId, parent.Id, a.Id));

        var moved = await records.UpdateAsync(child.Id, one.Id, new UpdateRecordRequest(Json($$"""{"order":"{{b.Id:D}}"}"""), one.Version));
        Assert.Equal((1m, 5m), await RollupAsync(tenantId, parent.Id, a.Id));
        Assert.Equal((1m, 10m), await RollupAsync(tenantId, parent.Id, b.Id));

        await records.DeleteAsync(child.Id, one.Id, moved.Version);
        Assert.Equal((0m, 0m), await RollupAsync(tenantId, parent.Id, b.Id));
    }

    private async Task<TableView> CreateTableAsync(Guid tenantId, string expression) =>
        await Tables(tenantId).CreateAsync(new CreateTableRequest("公式重算",
        [
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Decimal),
            AddFieldRequest.Number("price", "單價", false, 1, NumberMode.Decimal),
            AddFieldRequest.Formula("total", "小計", 1, expression),
        ]));

    private static async Task<decimal> TotalAsync(Guid tenantId, Guid tableId, Guid recordId)
    {
        await using var context = CreateContext();
        var record = await new PostgresRecordRepository(context).GetAsync(tenantId, tableId, recordId, default);
        return record!.Data.GetProperty("total").GetDecimal();
    }

    private static async Task<(decimal Lines, decimal Sum)> RollupAsync(Guid tenantId, Guid tableId, Guid recordId)
    {
        await using var context = CreateContext();
        var record = await new PostgresRecordRepository(context).GetAsync(tenantId, tableId, recordId, default);
        return (record!.Data.GetProperty("lines").GetDecimal(), record.Data.GetProperty("sum").GetDecimal());
    }

    private static TableManagement Tables(Guid tenantId)
    {
        var context = CreateContext();
        return new TableManagement(
            new PostgresTableRepository(context),
            new PostgresRecordRepository(context),
            new FixedTenant(tenantId),
            new FixedClock(),
            new EfUnitOfWork(context));
    }

    private static RecordManagement Records(Guid tenantId)
    {
        var context = CreateContext();
        return new RecordManagement(
            new PostgresRecordRepository(context),
            new PostgresTableRepository(context),
            new FixedTenant(tenantId),
            new FixedClock(),
            new DynamicValidator(),
            new EfUnitOfWork(context));
    }

    private static async Task<Guid> SeedTenantAsync()
    {
        var tenantId = Guid.NewGuid();
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO workspaces ("Id", "Name", "CreatedAt")
            VALUES ({tenantId}, {"公式測試"}, {DateTimeOffset.UtcNow})
            ON CONFLICT ("Id") DO NOTHING;
            """);
        return tenantId;
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    private sealed class FixedTenant(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
