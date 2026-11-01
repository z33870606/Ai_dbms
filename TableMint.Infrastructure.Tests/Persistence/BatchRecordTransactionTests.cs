using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Records;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using DomainRecord = TableMint.Domain.Tables.Record;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class BatchRecordTransactionTests
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ??
        "Host=localhost;Database=tablemint_test;Username=hui";

    [Fact]
    public async Task Valid_batch_creates_and_updates_in_one_commit()
    {
        var (tenantId, table, existing) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId, new PostgresRecordRepository(context));

        var result = await management.BatchAsync(
            table.Id,
            new BatchRecordsRequest(
            [
                new BatchRecordOperation(null, null, Json("""{"name":"新的一列","qty":3}""")),
                new BatchRecordOperation(existing.Id, existing.Version, Json("""{"qty":9}""")),
            ]));

        Assert.Equal(1, result.Created);
        Assert.Equal(1, result.Updated);
        await using var read = CreateContext();
        var stored = (await new PostgresRecordRepository(read).QueryAsync(
            tenantId,
            table.Id,
            new RecordQuery(1, 10),
            default)).Items;
        Assert.Equal(2, stored.Count);
        var updated = stored.Single(row => row.Id == existing.Id);
        Assert.Equal(9, updated.Data.GetProperty("qty").GetInt32());
        Assert.Equal(2, updated.Version);
    }

    [Fact]
    public async Task Invalid_row_rejects_the_whole_batch_before_writing()
    {
        var (tenantId, table, existing) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId, new PostgresRecordRepository(context));

        var error = await Assert.ThrowsAsync<BatchValidationException>(() => management.BatchAsync(
            table.Id,
            new BatchRecordsRequest(
            [
                new BatchRecordOperation(null, null, Json("""{"name":"合法","qty":1}""")),
                new BatchRecordOperation(null, null, Json("""{"name":"錯誤","qty":"abc"}""")),
            ])));

        var row = Assert.Single(error.Rows);
        Assert.Equal(1, row.Index);
        Assert.Contains(row.Errors, item => item.FieldKey == "qty");
        Assert.Equal(1, await CountAsync(tenantId, table.Id));
    }

    [Fact]
    public async Task Failure_while_writing_rolls_back_rows_already_written()
    {
        var (tenantId, table, _) = await SeedAsync();
        await using var context = CreateContext();
        var failing = new FailOnSecondAdd(new PostgresRecordRepository(context));
        var management = Management(context, tenantId, failing);

        await Assert.ThrowsAsync<InvalidOperationException>(() => management.BatchAsync(
            table.Id,
            new BatchRecordsRequest(
            [
                new BatchRecordOperation(null, null, Json("""{"name":"第一列","qty":1}""")),
                new BatchRecordOperation(null, null, Json("""{"name":"第二列","qty":2}""")),
            ])));

        Assert.Equal(1, await CountAsync(tenantId, table.Id));
    }

    [Fact]
    public async Task Stale_version_in_batch_returns_conflict_and_writes_nothing()
    {
        var (tenantId, table, existing) = await SeedAsync();
        await using var context = CreateContext();
        var management = Management(context, tenantId, new PostgresRecordRepository(context));

        var error = await Assert.ThrowsAsync<BatchValidationException>(() => management.BatchAsync(
            table.Id,
            new BatchRecordsRequest(
            [
                new BatchRecordOperation(null, null, Json("""{"name":"新的一列","qty":1}""")),
                new BatchRecordOperation(existing.Id, existing.Version + 5, Json("""{"qty":2}""")),
            ])));

        Assert.Equal("batch_version_conflict", error.Code);
        Assert.Equal(1, Assert.Single(error.Rows).Index);
        Assert.Equal(1, await CountAsync(tenantId, table.Id));
    }

    private static RecordManagement Management(
        AppDbContext context,
        Guid tenantId,
        IRecordRepository records) =>
        new(
            records,
            new PostgresTableRepository(context),
            new FixedTenant(tenantId),
            new FixedClock(),
            new DynamicValidator(),
            new EfUnitOfWork(context));

    private static async Task<(Guid TenantId, Table Table, DomainRecord Existing)> SeedAsync()
    {
        var tenantId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var table = Table.Create(Guid.NewGuid(), tenantId, "批次測試", now);
        table.AddField(FieldDefinition.CreateText(Guid.NewGuid(), "name", "名稱", required: true, position: 0), now);
        table.AddField(FieldDefinition.CreateNumber(Guid.NewGuid(), "qty", "數量", required: false, NumberMode.Integer, position: 1), now);
        var existing = DomainRecord.Create(
            Guid.NewGuid(),
            tenantId,
            table.Id,
            Json("""{"name":"既有","qty":1}"""),
            table.SchemaVersion,
            now);

        await using var context = CreateContext();
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO workspaces ("Id", "Name", "CreatedAt")
            VALUES ({tenantId}, {"批次測試"}, {now})
            ON CONFLICT ("Id") DO NOTHING;
            """);
        await new PostgresTableRepository(context).AddAsync(table, default);
        await new PostgresRecordRepository(context).AddAsync(existing, default);
        return (tenantId, table, existing);
    }

    private static async Task<int> CountAsync(Guid tenantId, Guid tableId)
    {
        await using var context = CreateContext();
        return (await new PostgresRecordRepository(context).QueryAsync(
            tenantId,
            tableId,
            new RecordQuery(1, 1),
            default)).TotalCount;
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

    /// <summary>模擬第二筆寫入時資料庫出錯，用來確認第一筆會一起回復。</summary>
    private sealed class FailOnSecondAdd(IRecordRepository inner) : IRecordRepository
    {
        private int adds;

        public async Task AddAsync(DomainRecord record, CancellationToken cancellationToken)
        {
            if (++adds == 2)
            {
                throw new InvalidOperationException("simulated failure");
            }

            await inner.AddAsync(record, cancellationToken);
        }

        public Task<DomainRecord?> GetAsync(Guid tenantId, Guid tableId, Guid recordId, CancellationToken cancellationToken) =>
            inner.GetAsync(tenantId, tableId, recordId, cancellationToken);

        public Task<RecordPage> QueryAsync(Guid tenantId, Guid tableId, RecordQuery query, CancellationToken cancellationToken) =>
            inner.QueryAsync(tenantId, tableId, query, cancellationToken);

        public Task UpdateAsync(DomainRecord record, CancellationToken cancellationToken) =>
            inner.UpdateAsync(record, cancellationToken);
    }
}
