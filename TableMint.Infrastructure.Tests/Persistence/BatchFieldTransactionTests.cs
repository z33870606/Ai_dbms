using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class BatchFieldTransactionTests
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ??
        "Host=localhost;Database=tablemint_test;Username=hui";

    [Fact]
    public async Task Link_and_lookups_are_created_together()
    {
        var (tenantId, parent, child) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId);
        var nameId = parent.Fields.Single().Id;

        var result = await management.AddFieldsAsync(
            child.Id,
            child.Version,
            [
                new BatchFieldSpec(AddFieldRequest.Link("customer", "客戶", false, 0, parent.Id), null),
                new BatchFieldSpec(AddFieldRequest.Lookup("customer_name", "客戶名稱", false, 0, null, nameId), "customer"),
            ]);

        Assert.Equal(["title", "customer", "customer_name"], result.Fields.Select(field => field.FieldKey));
        await using var read = CreateContext();
        var stored = await new PostgresTableRepository(read).GetAsync(tenantId, child.Id, default);
        Assert.Equal(3, stored!.Fields.Count);
    }

    [Fact]
    public async Task Failing_field_rolls_back_fields_created_earlier_in_the_batch()
    {
        var (tenantId, parent, child) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId);

        await Assert.ThrowsAsync<RequestValidationException>(() => management.AddFieldsAsync(
            child.Id,
            child.Version,
            [
                new BatchFieldSpec(AddFieldRequest.Link("customer", "客戶", false, 0, parent.Id), null),
                new BatchFieldSpec(AddFieldRequest.Text("note", "備註", false, 0), null),
                new BatchFieldSpec(AddFieldRequest.Lookup("broken", "壞掉的帶入", false, 0, null, Guid.NewGuid()), "customer"),
            ]));

        await using var read = CreateContext();
        var stored = await new PostgresTableRepository(read).GetAsync(tenantId, child.Id, default);
        Assert.Equal(["title"], stored!.Fields.Select(field => field.FieldKey));
        Assert.Equal(child.Version, stored.Version);
    }

    [Fact]
    public async Task Display_field_is_persisted_and_cleared_when_the_field_is_removed()
    {
        var (tenantId, parent, _) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId);
        var nameId = parent.Fields.Single().Id;

        var updated = await management.UpdateAsync(
            parent.Id,
            new UpdateTableRequest(null, parent.Version, nameId));
        Assert.Equal(nameId, updated.DisplayFieldId);
        Assert.Equal(parent.Name, updated.Name);

        await using (var read = CreateContext())
        {
            var stored = await new PostgresTableRepository(read).GetAsync(tenantId, parent.Id, default);
            Assert.Equal(nameId, stored!.DisplayFieldId);
        }

        await Assert.ThrowsAsync<RequestValidationException>(() => management.UpdateAsync(
            parent.Id,
            new UpdateTableRequest(null, updated.Version, Guid.NewGuid())));
    }

    [Fact]
    public async Task Layout_persists_without_changing_fields_or_record_data_and_uses_version_lock()
    {
        var (tenantId, parent, _) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId);
        var records = new PostgresRecordRepository(context);
        var record = TableMint.Domain.Tables.Record.Create(Guid.NewGuid(), tenantId, parent.Id,
            System.Text.Json.JsonSerializer.SerializeToElement(new { name = "unchanged" }), parent.SchemaVersion, DateTimeOffset.UtcNow);
        await records.AddAsync(record, default);
        var request = new UpdateFormLayoutRequest([new(null, 2, "基本資訊"), new(parent.Fields[0].Id, 2)], parent.Version);
        var updated = await management.UpdateFormLayoutAsync(parent.Id, request);
        Assert.Equal(parent.SchemaVersion, updated.SchemaVersion);
        await Assert.ThrowsAsync<ConflictException>(() => management.UpdateFormLayoutAsync(parent.Id, request));
        await using var read = CreateContext();
        Assert.False(read.Database.HasPendingModelChanges());
        var saved = await new PostgresTableRepository(read).GetAsync(tenantId, parent.Id, default);
        Assert.Equal(request.Items, saved!.FormLayout);
        Assert.Equal(parent.Fields[0].FieldKey, saved.Fields[0].FieldKey);
        Assert.Equal(parent.Fields[0].Position, saved.Fields[0].Position);
        var storedRecord = await new PostgresRecordRepository(read).GetAsync(tenantId, parent.Id, record.Id, default);
        Assert.Equal(record.Version, storedRecord!.Version);
        Assert.Equal("unchanged", storedRecord.Data.GetProperty("name").GetString());
        Assert.Null(await new PostgresTableRepository(read).GetAsync(Guid.NewGuid(), parent.Id, default));
    }

    [Fact]
    public async Task Layout_rejects_foreign_duplicate_inactive_fields_and_invalid_headings()
    {
        var (tenantId, parent, child) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId);
        var fieldId = parent.Fields[0].Id;
        IReadOnlyList<FormLayoutItem>?[] invalid = [null, [new(child.Fields[0].Id)],
            [new(fieldId), new(fieldId)], [new(fieldId, 3)], [new(null, 2, " ")],
            [new(null, 1, "heading")], [new(fieldId, 1, "both")], [null!]];
        foreach (var items in invalid)
            await Assert.ThrowsAsync<RequestValidationException>(() => management.UpdateFormLayoutAsync(parent.Id, new(items, parent.Version)));
        var stored = await management.GetAsync(parent.Id);
        Assert.Equal(parent.Version, stored!.Version);
        Assert.Null(stored.FormLayout);
    }

    private static TableManagement Management(AppDbContext context, Guid tenantId) =>
        new(
            new PostgresTableRepository(context),
            new PostgresRecordRepository(context),
            new FixedTenant(tenantId),
            new FixedClock(),
            new EfUnitOfWork(context));

    private static async Task<(Guid TenantId, Table Parent, Table Child)> SeedAsync()
    {
        var tenantId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var parent = Table.Create(Guid.NewGuid(), tenantId, "被連結的表", now);
        parent.AddField(FieldDefinition.CreateText(Guid.NewGuid(), "name", "名稱", required: true, position: 0), now);
        var child = Table.Create(Guid.NewGuid(), tenantId, "連結別人的表", now);
        child.AddField(FieldDefinition.CreateText(Guid.NewGuid(), "title", "標題", required: false, position: 0), now);

        await using var context = CreateContext();
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO workspaces ("Id", "Name", "CreatedAt")
            VALUES ({tenantId}, {"批次建欄測試"}, {now})
            ON CONFLICT ("Id") DO NOTHING;
            """);
        var repository = new PostgresTableRepository(context);
        await repository.AddAsync(parent, default);
        await repository.AddAsync(child, default);
        return (tenantId, parent, child);
    }

    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    private sealed class FixedTenant(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow { get; } = DateTimeOffset.UtcNow;
    }
}
