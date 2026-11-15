using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using DomainRecord = TableMint.Domain.Tables.Record;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>
/// 單欄新增與刪除欄位會同時改 Schema 與既有資料；中途失敗時兩者必須一起回復。
/// </summary>
public sealed class FieldTransactionTests
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ??
        "Host=localhost;Database=tablemint_test;Username=hui";

    [Fact]
    public async Task Adding_a_field_rolls_back_when_backfilling_a_later_record_fails()
    {
        var (tenantId, table, first, _) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId, new FailOnSecondUpdate(new PostgresRecordRepository(context)));

        await Assert.ThrowsAsync<InvalidOperationException>(() => management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("note", "備註", required: true, table.Version, defaultValue: Json("\"預設\""))));

        await using var read = CreateContext();
        var stored = await new PostgresTableRepository(read).GetAsync(tenantId, table.Id, default);
        Assert.Equal(["a", "b"], stored!.Fields.Select(field => field.FieldKey));
        Assert.Equal(table.Version, stored.Version);
        var firstStored = await new PostgresRecordRepository(read).GetAsync(tenantId, table.Id, first.Id, default);
        Assert.False(firstStored!.Data.TryGetProperty("note", out _));
        Assert.Equal(first.Version, firstStored.Version);
    }

    [Fact]
    public async Task Adding_a_formula_that_cannot_be_computed_for_existing_data_leaves_nothing_behind()
    {
        var (tenantId, table, first, _) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId, new PostgresRecordRepository(context));

        var error = await Assert.ThrowsAsync<RecordValidationException>(() => management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Formula("ratio", "比例", table.Version, "{a} / {b}")));

        Assert.Contains(error.Errors, item => item.Code == "formula_divide_by_zero");
        await using var read = CreateContext();
        var stored = await new PostgresTableRepository(read).GetAsync(tenantId, table.Id, default);
        Assert.Equal(["a", "b"], stored!.Fields.Select(field => field.FieldKey));
        var firstStored = await new PostgresRecordRepository(read).GetAsync(tenantId, table.Id, first.Id, default);
        Assert.False(firstStored!.Data.TryGetProperty("ratio", out _));
        Assert.Equal(first.Version, firstStored.Version);
    }

    [Fact]
    public async Task Deleting_a_field_keeps_values_when_a_later_record_fails()
    {
        var (tenantId, table, first, _) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId, new FailOnSecondUpdate(new PostgresRecordRepository(context)));
        var fieldB = table.Fields.Single(field => field.FieldKey == "b");

        await Assert.ThrowsAsync<InvalidOperationException>(() => management.DeleteFieldAsync(
            table.Id,
            fieldB.Id,
            table.Version));

        await using var read = CreateContext();
        var stored = await new PostgresTableRepository(read).GetAsync(tenantId, table.Id, default);
        Assert.Contains(stored!.Fields, field => field.FieldKey == "b");
        var firstStored = await new PostgresRecordRepository(read).GetAsync(tenantId, table.Id, first.Id, default);
        Assert.Equal(1, firstStored!.Data.GetProperty("b").GetInt32());
        Assert.Equal(first.Version, firstStored.Version);
    }

    [Fact]
    public async Task Deleting_a_field_removes_the_values_from_every_record()
    {
        var (tenantId, table, first, second) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId, new PostgresRecordRepository(context));
        var fieldB = table.Fields.Single(field => field.FieldKey == "b");

        var result = await management.DeleteFieldAsync(table.Id, fieldB.Id, table.Version);

        Assert.Equal(["a"], result.Fields.Select(field => field.FieldKey));
        await using var read = CreateContext();
        var repository = new PostgresRecordRepository(read);
        foreach (var id in new[] { first.Id, second.Id })
        {
            var stored = await repository.GetAsync(tenantId, table.Id, id, default);
            Assert.False(stored!.Data.TryGetProperty("b", out _));
        }
    }

    private static TableManagement Management(AppDbContext context, Guid tenantId, IRecordRepository records) =>
        new(
            new PostgresTableRepository(context),
            records,
            new FixedTenant(tenantId),
            new FixedClock(),
            new EfUnitOfWork(context));

    /// <summary>一張有 a、b 兩個數字欄的表與兩筆資料；第二筆的 b 是 0。</summary>
    private static async Task<(Guid TenantId, Table Table, DomainRecord First, DomainRecord Second)> SeedAsync()
    {
        var tenantId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var table = Table.Create(Guid.NewGuid(), tenantId, "欄位交易測試", now);
        table.AddField(FieldDefinition.CreateNumber(Guid.NewGuid(), "a", "甲", required: false, NumberMode.Integer, position: 0), now);
        table.AddField(FieldDefinition.CreateNumber(Guid.NewGuid(), "b", "乙", required: false, NumberMode.Integer, position: 1), now);
        var first = DomainRecord.Create(Guid.NewGuid(), tenantId, table.Id, Json("""{"a":2,"b":1}"""), table.SchemaVersion, now);
        var second = DomainRecord.Create(Guid.NewGuid(), tenantId, table.Id, Json("""{"a":3,"b":0}"""), table.SchemaVersion, now.AddSeconds(1));

        await using var context = CreateContext();
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO workspaces ("Id", "Name", "CreatedAt")
            VALUES ({tenantId}, {"欄位交易測試"}, {now})
            ON CONFLICT ("Id") DO NOTHING;
            """);
        await new PostgresTableRepository(context).AddAsync(table, default);
        var records = new PostgresRecordRepository(context);
        await records.AddAsync(first, default);
        await records.AddAsync(second, default);
        return (tenantId, table, first, second);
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
        public DateTimeOffset UtcNow { get; } = DateTimeOffset.UtcNow;
    }

    /// <summary>模擬第二筆資料寫入時出錯，用來確認先前的寫入會一起回復。</summary>
    private sealed class FailOnSecondUpdate(IRecordRepository inner) : IRecordRepository
    {
        private int updates;

        public Task AddAsync(DomainRecord record, CancellationToken cancellationToken) =>
            inner.AddAsync(record, cancellationToken);

        public Task<DomainRecord?> GetAsync(Guid tenantId, Guid tableId, Guid recordId, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, tableId, recordId, cancellationToken);

        public Task<RecordPage> QueryAsync(Guid tenantId, Guid tableId, RecordQuery query, CancellationToken cancellationToken) =>
            inner.QueryAsync(tenantId, tableId, query, cancellationToken);

        public async Task UpdateAsync(DomainRecord record, CancellationToken cancellationToken)
        {
            if (++updates == 2)
            {
                throw new InvalidOperationException("simulated failure");
            }

            await inner.UpdateAsync(record, cancellationToken);
        }
    }
}
