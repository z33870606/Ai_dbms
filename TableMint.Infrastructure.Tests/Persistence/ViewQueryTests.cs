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

public sealed class ViewQueryTests
{
    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(
        Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ?? "Host=localhost;Database=tablemint_test;Username=hui").Options);
    private sealed record Tenant(Guid TenantId) : ITenantContext;
    private sealed class Clock : IClock { public DateTimeOffset UtcNow => DateTimeOffset.UtcNow; }
    private static JsonElement J(object value) => JsonSerializer.SerializeToElement(value);
    private static async Task<(Guid TenantId, TableView Table)> Seed()
    {
        await using var db = Db();
        await db.Database.MigrateAsync();
        var tenant = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO workspaces (\"Id\", \"Name\", \"CreatedAt\") VALUES ({tenant}, {"View tests"}, {DateTimeOffset.UtcNow})");
        var tables = new TableManagement(new PostgresTableRepository(db), new Tenant(tenant), new Clock());
        var table = await tables.CreateAsync(new CreateTableRequest("Query", [AddFieldRequest.Text("name", "Name", false, 1), AddFieldRequest.Number("amount", "Amount", false, 1, NumberMode.Decimal), AddFieldRequest.Date("date", "Date", false, 1)]));
        var records = Records(db, tenant);
        for (var i = 1; i <= 65; i++)
            await records.CreateAsync(table.Id, new CreateRecordRequest(J(new { name = i % 2 == 0 ? "A%_ ' OR 1=1 --" : "B", amount = i, date = "2026-10-31" })));
        await records.CreateAsync(table.Id, new CreateRecordRequest(J(new { name = "empty" })));
        return (tenant, table);
    }
    private static RecordManagement Records(AppDbContext db, Guid tenant) => new(new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new DynamicValidator(), new EfUnitOfWork(db));

    [Fact]
    public async Task Filters_sort_all_rows_before_paging_and_do_not_leak_tenants()
    {
        var (tenant, table) = await Seed();
        await using var db = Db();
        var name = table.Fields[0].Id; var amount = table.Fields[1].Id;
        var definition = new ViewDefinition([new(name, "contains", J("%_ ' OR 1=1 --")), new(amount, "gte", J(10))], [new(amount, "asc")]);
        var records = Records(db, tenant);
        var first = await records.QueryViewAsync(table.Id, new(definition, 1, 5));
        var second = await records.QueryViewAsync(table.Id, new(definition, 2, 5));
        Assert.Equal(28, first.TotalCount);
        Assert.Equal(new[] { 10, 12, 14, 16, 18 }, first.Items.Select(r => r.Data.GetProperty("amount").GetInt32()));
        Assert.Equal(new[] { 20, 22, 24, 26, 28 }, second.Items.Select(r => r.Data.GetProperty("amount").GetInt32()));
        Assert.Empty((await records.QueryViewAsync(table.Id, new(definition, 99, 5))).Items);
        await Assert.ThrowsAsync<NotFoundException>(() => Records(db, Guid.NewGuid()).QueryViewAsync(table.Id, new(definition)));
        var empty = await records.QueryViewAsync(table.Id, new(new([new(amount, "empty")])));
        Assert.Single(empty.Items);
        var last = await records.QueryViewAsync(table.Id, new(new(Sorts: [new(amount, "desc")]), 2, 65));
        Assert.Equal("empty", last.Items.Single().Data.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Reports_aggregate_all_filtered_rows_and_validate_fields_and_isolation()
    {
        var (tenant, table) = await Seed();
        await using var db = Db();
        var management = new ReportManagement(new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(tenant));
        var request = new ReportRequest(new([new(table.Fields[1].Id, "gte", J(10))]), table.Fields[1].Id, table.Fields[0].Id);
        var report = await management.RunAsync(table.Id, request, default);
        Assert.Equal(56, report.Count);
        Assert.Equal(2100, report.Sum);
        Assert.Equal(2, report.Groups.Count);
        Assert.Equal(report.Count, report.Groups.Sum(g => g.Count));
        Assert.Equal(report.Sum, report.Groups.Sum(g => g.Sum));
        var empty = await management.RunAsync(table.Id, request with { Definition = new([new(table.Fields[1].Id, "gt", J(999))]) }, default);
        Assert.Equal(0, empty.Count); Assert.Equal(0, empty.Sum); Assert.Empty(empty.Groups);
        await Assert.ThrowsAsync<RequestValidationException>(() => management.RunAsync(table.Id, request with { SumFieldId = table.Fields[0].Id }, default));
        await Assert.ThrowsAsync<NotFoundException>(() => new ReportManagement(new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(Guid.NewGuid())).RunAsync(table.Id, request, default));
        await Assert.ThrowsAsync<RequestValidationException>(() => Records(db, tenant).QueryViewAsync(table.Id, new(new(Formats: [new(table.Fields[0].Id, "lt", 10)]))));
    }

    [Fact]
    public async Task Totals_sum_several_columns_over_all_filtered_rows_in_request_order()
    {
        var (tenant, _) = await Seed();
        await using var db = Db();
        var tables = new TableManagement(new PostgresTableRepository(db), new Tenant(tenant), new Clock());
        var table = await tables.CreateAsync(new CreateTableRequest("Totals", [AddFieldRequest.Text("name", "Name", false, 1), AddFieldRequest.Number("qty", "Qty", false, 1, NumberMode.Integer), AddFieldRequest.Number("price", "Price", false, 1, NumberMode.Decimal)]));
        var records = Records(db, tenant);
        for (var i = 1; i <= 60; i++)
            await records.CreateAsync(table.Id, new CreateRecordRequest(J(new { name = i % 3 == 0 ? "keep" : "skip", qty = i, price = 1.5m })));
        await records.CreateAsync(table.Id, new CreateRecordRequest(J(new { name = "keep" })));
        var (name, qty, price) = (table.Fields[0].Id, table.Fields[1].Id, table.Fields[2].Id);
        var management = new ReportManagement(new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(tenant));

        // Rows beyond any list page (60+) are included; blanks count as rows but add nothing.
        var all = await management.TotalsAsync(table.Id, new(null, [price, qty]), default);
        Assert.Equal(61, all.Count);
        Assert.Equal(1830, all.Sums[qty]);
        Assert.Equal(90m, all.Sums[price]);

        var kept = await management.TotalsAsync(table.Id, new(new([new(name, "eq", J("keep"))]), [qty, price, qty]), default);
        Assert.Equal(21, kept.Count);
        Assert.Equal(630, kept.Sums[qty]);
        Assert.Equal(30m, kept.Sums[price]);
        Assert.Equal(2, kept.Sums.Count);

        var none = await management.TotalsAsync(table.Id, new(new([new(qty, "gt", J(999))]), [qty]), default);
        Assert.Equal(0, none.Count); Assert.Equal(0, none.Sums[qty]);
        var countOnly = await management.TotalsAsync(table.Id, new(null, []), default);
        Assert.Equal(61, countOnly.Count); Assert.Empty(countOnly.Sums);

        await Assert.ThrowsAsync<RequestValidationException>(() => management.TotalsAsync(table.Id, new(null, [name]), default));
        await Assert.ThrowsAsync<RequestValidationException>(() => management.TotalsAsync(table.Id, new(null, [Guid.NewGuid()]), default));
        await Assert.ThrowsAsync<RequestValidationException>(() => management.TotalsAsync(table.Id, new(null, Enumerable.Range(0, ReportManagement.MaxTotalFields + 1).Select(_ => Guid.NewGuid()).ToList()), default));
        await Assert.ThrowsAsync<NotFoundException>(() => new ReportManagement(new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(Guid.NewGuid())).TotalsAsync(table.Id, new(null, [qty]), default));
    }

    [Fact]
    public async Task Invalid_conditions_are_rejected_before_query_and_saved_views_roundtrip_with_conflicts()
    {
        var (tenant, table) = await Seed();
        await using var db = Db();
        var records = Records(db, tenant);
        var number = table.Fields[1].Id;
        ViewDefinition[] invalid = [new([new(number, "contains", J("1"))]), new([new(number, "eq", J("1"))]),
            new([new(Guid.NewGuid(), "eq", J(1))]), new([new(table.Fields[2].Id, "gt", J("2026-02-30"))]),
            new(Sorts: [new(number, "evil")]), new(VisibleFieldIds: [number, number]), new([null!]), new([new(number, "empty", J(1))])];
        foreach (var definition in invalid) await Assert.ThrowsAsync<RequestValidationException>(() => records.QueryViewAsync(table.Id, new(definition)));
        await Assert.ThrowsAsync<RequestValidationException>(() => records.QueryViewAsync(table.Id, new(new(), 0)));
        var management = new SavedViewManagement(new PostgresViewRepository(db), new PostgresTableRepository(db), new Tenant(tenant));
        var saved = await management.SaveAsync(table.Id, null, new("High", new([new(number, "gt", J(10))], [new(number, "desc")], [number, table.Fields[0].Id])), default);
        await using var read = Db();
        var repository = new PostgresViewRepository(read);
        var loaded = (await repository.ListAsync(tenant, table.Id, default)).Single();
        Assert.Equal(saved.Definition.VisibleFieldIds, loaded.Definition.VisibleFieldIds);
        Assert.Equal("gt", loaded.Definition.Filters!.Single().Operator);
        Assert.Empty(await repository.ListAsync(Guid.NewGuid(), table.Id, default));
        var update = new SaveViewRequest("New name", loaded.Definition, 1);
        await management.SaveAsync(table.Id, saved.Id, update, default);
        await Assert.ThrowsAsync<ConflictException>(() => management.SaveAsync(table.Id, saved.Id, update, default));
        await Assert.ThrowsAsync<ConflictException>(() => repository.DeleteAsync(tenant, table.Id, saved.Id, 1, default));
        await repository.DeleteAsync(tenant, table.Id, saved.Id, 2, default);
        Assert.Empty(await repository.ListAsync(tenant, table.Id, default));
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
