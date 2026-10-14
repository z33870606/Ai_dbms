using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Infrastructure.Persistence;
using TableMint.Domain.Tables;
using DomainRecord = TableMint.Domain.Tables.Record;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class PostgresRecordRepositoryTests
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ??
        "Host=localhost;Database=tablemint_test;Username=hui";

    [Fact]
    public async Task Json_record_can_be_written_and_read_through_the_repository()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(
            Guid.NewGuid(),
            tenantId,
            "專案追蹤",
            DateTimeOffset.UtcNow);
        using var document = JsonDocument.Parse(
            """{"project_name":"TableMint","score":98.5}""");
        var record = DomainRecord.Create(
            Guid.NewGuid(),
            tenantId,
            table.Id,
            document.RootElement,
            schemaVersion: 1,
            DateTimeOffset.UtcNow);

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            await new PostgresTableRepository(writeContext).AddAsync(table, default);
            await new PostgresRecordRepository(writeContext).AddAsync(record, default);
        }

        await using var readContext = CreateContext();
        var retrieved = await new PostgresRecordRepository(readContext).GetAsync(
            tenantId,
            table.Id,
            record.Id,
            default);

        Assert.NotNull(retrieved);
        Assert.Equal(
            "TableMint",
            retrieved.Data.GetProperty("project_name").GetString());
        Assert.Equal(98.5m, retrieved.Data.GetProperty("score").GetDecimal());
    }

    [Fact]
    public async Task Table_schema_can_be_written_and_read_through_the_repository()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(
            Guid.NewGuid(),
            tenantId,
            "專案追蹤",
            DateTimeOffset.UtcNow);
        table.AddField(
            FieldDefinition.CreateText(
                Guid.NewGuid(),
                "project_name",
                "專案名稱",
                required: true,
                minLength: 2,
                maxLength: 100,
                position: 0),
            DateTimeOffset.UtcNow);

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            await new PostgresTableRepository(writeContext).AddAsync(table, default);
        }

        await using var readContext = CreateContext();
        var retrieved = await new PostgresTableRepository(readContext).GetAsync(
            tenantId,
            table.Id,
            default);

        Assert.NotNull(retrieved);
        Assert.Equal(2, retrieved.SchemaVersion);
        Assert.Equal(2, retrieved.Version);
        var field = Assert.Single(retrieved.Fields);
        Assert.Equal("project_name", field.FieldKey);
        Assert.Equal(2, field.MinLength);
        Assert.Equal(100, field.MaxLength);
    }

    [Fact]
    public async Task Records_can_be_sorted_by_creation_time()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(Guid.NewGuid(), tenantId, "排序測試", DateTimeOffset.UtcNow);
        using var data = JsonDocument.Parse("{}");
        var older = DomainRecord.Create(
            Guid.NewGuid(), tenantId, table.Id, data.RootElement, 1,
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var newer = DomainRecord.Create(
            Guid.NewGuid(), tenantId, table.Id, data.RootElement, 1,
            new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            var repository = new PostgresRecordRepository(writeContext);
            await new PostgresTableRepository(writeContext).AddAsync(table, default);
            await repository.AddAsync(newer, default);
            await repository.AddAsync(older, default);
        }

        await using var readContext = CreateContext();
        var page = await new PostgresRecordRepository(readContext).QueryAsync(
            tenantId,
            table.Id,
            new RecordQuery(1, 10, RecordSortBy.CreatedAt, SortDirection.Ascending),
            default);

        Assert.Equal([older.Id, newer.Id], page.Items.Select(record => record.Id));
    }

    [Fact]
    public async Task Number_filter_uses_json_number_equality_not_text_equality()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(Guid.NewGuid(), tenantId, "篩選測試", DateTimeOffset.UtcNow);
        using var numberData = JsonDocument.Parse("""{"score":12}""");
        using var textData = JsonDocument.Parse("""{"score":"12"}""");
        var numberRecord = DomainRecord.Create(
            Guid.NewGuid(), tenantId, table.Id, numberData.RootElement, 1, DateTimeOffset.UtcNow);
        var textRecord = DomainRecord.Create(
            Guid.NewGuid(), tenantId, table.Id, textData.RootElement, 1, DateTimeOffset.UtcNow);

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            var repository = new PostgresRecordRepository(writeContext);
            await new PostgresTableRepository(writeContext).AddAsync(table, default);
            await repository.AddAsync(numberRecord, default);
            await repository.AddAsync(textRecord, default);
        }

        await using var readContext = CreateContext();
        var page = await new PostgresRecordRepository(readContext).QueryAsync(
            tenantId,
            table.Id,
            new RecordQuery(
                1,
                10,
                FilterFieldKey: "score",
                FilterValue: JsonSerializer.SerializeToElement(12m)),
            default);

        Assert.Equal(numberRecord.Id, Assert.Single(page.Items).Id);
    }

    [Fact]
    public async Task Link_filter_matches_the_stored_record_id_string()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(Guid.NewGuid(), tenantId, "明細篩選", DateTimeOffset.UtcNow);
        var parentId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        var otherId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        using var matchData = JsonDocument.Parse(
            $$"""{"order":"{{parentId:D}}","note":"這一筆"}""");
        using var otherData = JsonDocument.Parse(
            $$"""{"order":"{{otherId:D}}"}""");
        using var wrongKeyData = JsonDocument.Parse(
            $$"""{"note":"{{parentId:D}}"}""");
        var match = DomainRecord.Create(
            Guid.NewGuid(), tenantId, table.Id, matchData.RootElement, 1, DateTimeOffset.UtcNow);
        var other = DomainRecord.Create(
            Guid.NewGuid(), tenantId, table.Id, otherData.RootElement, 1, DateTimeOffset.UtcNow);
        var wrongKey = DomainRecord.Create(
            Guid.NewGuid(), tenantId, table.Id, wrongKeyData.RootElement, 1, DateTimeOffset.UtcNow);

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            var repository = new PostgresRecordRepository(writeContext);
            await new PostgresTableRepository(writeContext).AddAsync(table, default);
            await repository.AddAsync(match, default);
            await repository.AddAsync(other, default);
            await repository.AddAsync(wrongKey, default);
        }

        await using var readContext = CreateContext();
        var page = await new PostgresRecordRepository(readContext).QueryAsync(
            tenantId,
            table.Id,
            new RecordQuery(
                1,
                10,
                FilterFieldKey: "order",
                FilterValue: JsonSerializer.SerializeToElement(parentId.ToString("D"))),
            default);

        Assert.Equal(match.Id, Assert.Single(page.Items).Id);
    }

    [Fact]
    public async Task Text_search_is_case_insensitive_and_treats_wildcards_literally()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(Guid.NewGuid(), tenantId, "搜尋測試", DateTimeOffset.UtcNow);
        DomainRecord NewRecord(string name)
        {
            using var data = JsonDocument.Parse(JsonSerializer.Serialize(new { name }));
            return DomainRecord.Create(
                Guid.NewGuid(), tenantId, table.Id, data.RootElement, 1, DateTimeOffset.UtcNow);
        }

        var mixedCase = NewRecord("TableMint Pro");
        var percent = NewRecord("100% 完成");
        var plain = NewRecord("1000 完成");
        var underscore = NewRecord("a_b");
        var letter = NewRecord("axb");

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            var repository = new PostgresRecordRepository(writeContext);
            await new PostgresTableRepository(writeContext).AddAsync(table, default);
            foreach (var record in new[] { mixedCase, percent, plain, underscore, letter })
            {
                await repository.AddAsync(record, default);
            }
        }

        await using var readContext = CreateContext();
        var reader = new PostgresRecordRepository(readContext);
        async Task<Guid[]> SearchAsync(string text) =>
            (await reader.QueryAsync(
                tenantId,
                table.Id,
                new RecordQuery(1, 10, SearchFieldKey: "name", SearchText: text),
                default)).Items.Select(record => record.Id).ToArray();

        Assert.Equal([mixedCase.Id], await SearchAsync("tablemint"));
        // % 與 _ 必須被當成一般字元，不能變成 LIKE 萬用字元。
        Assert.Equal([percent.Id], await SearchAsync("0%"));
        Assert.Equal([underscore.Id], await SearchAsync("a_b"));
    }

    [Fact]
    public async Task Records_can_be_queried_by_id_list()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(Guid.NewGuid(), tenantId, "Id 測試", DateTimeOffset.UtcNow);
        using var data = JsonDocument.Parse("{}");
        var records = Enumerable.Range(0, 3)
            .Select(_ => DomainRecord.Create(
                Guid.NewGuid(), tenantId, table.Id, data.RootElement, 1, DateTimeOffset.UtcNow))
            .ToArray();

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            var repository = new PostgresRecordRepository(writeContext);
            await new PostgresTableRepository(writeContext).AddAsync(table, default);
            foreach (var record in records)
            {
                await repository.AddAsync(record, default);
            }
        }

        await using var readContext = CreateContext();
        var page = await new PostgresRecordRepository(readContext).QueryAsync(
            tenantId,
            table.Id,
            new RecordQuery(1, 10, Ids: [records[0].Id, records[2].Id, Guid.NewGuid()]),
            default);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(
            new[] { records[0].Id, records[2].Id }.Order(),
            page.Items.Select(record => record.Id).Order());
    }

    [Fact]
    public async Task Link_field_target_is_persisted_and_protected_by_a_foreign_key()
    {
        var tenantId = Guid.NewGuid();
        var customers = Table.Create(Guid.NewGuid(), tenantId, "客戶", DateTimeOffset.UtcNow);
        var orders = Table.Create(Guid.NewGuid(), tenantId, "訂單", DateTimeOffset.UtcNow);
        orders.AddField(
            FieldDefinition.CreateLink(Guid.NewGuid(), "customer", "客戶", false, customers.Id),
            DateTimeOffset.UtcNow);

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            var repository = new PostgresTableRepository(writeContext);
            await repository.AddAsync(customers, default);
            await repository.AddAsync(orders, default);
        }

        await using var readContext = CreateContext();
        var retrieved = await new PostgresTableRepository(readContext).GetAsync(
            tenantId, orders.Id, default);
        var field = Assert.Single(retrieved!.Fields);
        Assert.Equal(FieldType.Link, field.Type);
        Assert.Equal(customers.Id, field.LinkedTableId);

        var addressId = Guid.NewGuid();
        var linkId = Guid.NewGuid();
        var lookupOrders = Table.Create(Guid.NewGuid(), tenantId, "訂單查找", DateTimeOffset.UtcNow);
        lookupOrders.AddField(
            FieldDefinition.CreateLink(linkId, "customer", "客戶", false, customers.Id),
            DateTimeOffset.UtcNow);
        var lookupRepository = new PostgresTableRepository(readContext);
        await lookupRepository.AddAsync(lookupOrders, default);
        var storedLookupTable = await lookupRepository.GetAsync(tenantId, lookupOrders.Id, default);
        storedLookupTable!.AddField(
            FieldDefinition.CreateLookup(
                Guid.NewGuid(),
                "customer_address",
                "地址",
                linkId,
                addressId),
            DateTimeOffset.UtcNow);
        await lookupRepository.UpdateAsync(storedLookupTable, default);
        var withLookup = await lookupRepository.GetAsync(tenantId, lookupOrders.Id, default);
        var lookup = withLookup!.Fields.Single(item => item.Type == FieldType.Lookup);
        Assert.Equal(linkId, lookup.LookupSourceFieldId);
        Assert.Equal(addressId, lookup.LookupTargetFieldId);
        await Assert.ThrowsAnyAsync<Exception>(
            () => readContext.Database.ExecuteSqlInterpolatedAsync(
                $"""DELETE FROM fields WHERE "Id" = {linkId}"""));

        // 資料庫層的外鍵是最後一道防線：即使繞過應用層，也不能直接刪掉被連結的 Table。
        await Assert.ThrowsAnyAsync<Exception>(
            () => readContext.Database.ExecuteSqlInterpolatedAsync(
                $"""DELETE FROM tables WHERE "Id" = {customers.Id}"""));
    }

    [Fact]
    public async Task Removing_a_field_drops_the_row_and_the_json_key()
    {
        var tenantId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var table = Table.Create(Guid.NewGuid(), tenantId, "客戶名單", now);
        var ageId = Guid.NewGuid();
        table.AddField(FieldDefinition.CreateText(Guid.NewGuid(), "name", "姓名", true), now);
        table.AddField(
            FieldDefinition.CreateNumber(ageId, "age", "年齡", false, NumberMode.Integer),
            now);
        var recordId = Guid.NewGuid();

        await using (var writeContext = CreateContext())
        {
            await writeContext.Database.MigrateAsync();
            await EnsureWorkspaceAsync(writeContext, tenantId);
            await new PostgresTableRepository(writeContext).AddAsync(table, default);
            using var document = JsonDocument.Parse("""{"name":"溫立誠","age":20}""");
            await new PostgresRecordRepository(writeContext).AddAsync(
                DomainRecord.Create(recordId, tenantId, table.Id, document.RootElement, table.SchemaVersion, now),
                default);
        }

        await using (var updateContext = CreateContext())
        {
            var repository = new PostgresTableRepository(updateContext);
            var stored = await repository.GetAsync(tenantId, table.Id, default);
            Assert.True(stored!.RemoveField(ageId, now.AddMinutes(1)));
            await repository.UpdateAsync(stored, default);
        }

        await using var readContext = CreateContext();
        var retrieved = await new PostgresTableRepository(readContext).GetAsync(tenantId, table.Id, default);
        Assert.Equal(["name"], retrieved!.Fields.Select(field => field.FieldKey));
        var saved = await new PostgresRecordRepository(readContext).GetAsync(tenantId, table.Id, recordId, default);
        Assert.False(saved!.Data.TryGetProperty("age", out _));
        Assert.Equal("溫立誠", saved.Data.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Record_json_data_is_indexed_with_gin()
    {
        await using var context = CreateContext();
        await context.Database.MigrateAsync();
        var found = await context.Database
            .SqlQueryRaw<string>("""SELECT indexname AS "Value" FROM pg_indexes WHERE indexname = 'IX_records_Data'""")
            .ToListAsync();
        Assert.Contains("IX_records_Data", found);
    }

    [Fact]
    public async Task Stale_record_update_is_rejected_by_postgres_concurrency_control()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(Guid.NewGuid(), tenantId, "並行測試", DateTimeOffset.UtcNow);
        using var initialData = JsonDocument.Parse("""{"value":"initial"}""");
        var record = DomainRecord.Create(
            Guid.NewGuid(), tenantId, table.Id, initialData.RootElement, 1, DateTimeOffset.UtcNow);
        await using (var setup = CreateContext())
        {
            await setup.Database.MigrateAsync();
            await EnsureWorkspaceAsync(setup, tenantId);
            await new PostgresTableRepository(setup).AddAsync(table, default);
            await new PostgresRecordRepository(setup).AddAsync(record, default);
        }

        await using var staleContext = CreateContext();
        var staleRepository = new PostgresRecordRepository(staleContext);
        var stale = (await staleRepository.GetAsync(tenantId, table.Id, record.Id, default))!;
        await using (var winningContext = CreateContext())
        {
            var winningRepository = new PostgresRecordRepository(winningContext);
            var winning = (await winningRepository.GetAsync(
                tenantId, table.Id, record.Id, default))!;
            using var winningData = JsonDocument.Parse("""{"value":"winner"}""");
            winning.Update(winningData.RootElement, 1, DateTimeOffset.UtcNow);
            await winningRepository.UpdateAsync(winning, default);
        }
        using var staleData = JsonDocument.Parse("""{"value":"stale"}""");
        stale.Update(staleData.RootElement, 1, DateTimeOffset.UtcNow);

        var error = await Assert.ThrowsAsync<ConflictException>(
            () => staleRepository.UpdateAsync(stale, default));

        Assert.Equal("record_version_conflict", error.Code);
    }

    [Fact]
    public async Task Stale_table_update_is_rejected_by_postgres_concurrency_control()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(Guid.NewGuid(), tenantId, "原名稱", DateTimeOffset.UtcNow);
        await using (var setup = CreateContext())
        {
            await setup.Database.MigrateAsync();
            await EnsureWorkspaceAsync(setup, tenantId);
            await new PostgresTableRepository(setup).AddAsync(table, default);
        }

        await using var staleContext = CreateContext();
        var staleRepository = new PostgresTableRepository(staleContext);
        var stale = (await staleRepository.GetAsync(tenantId, table.Id, default))!;
        await using (var winningContext = CreateContext())
        {
            var winningRepository = new PostgresTableRepository(winningContext);
            var winning = (await winningRepository.GetAsync(tenantId, table.Id, default))!;
            winning.Rename("winner", DateTimeOffset.UtcNow);
            await winningRepository.UpdateAsync(winning, default);
        }
        stale.Rename("stale", DateTimeOffset.UtcNow);

        var error = await Assert.ThrowsAsync<ConflictException>(
            () => staleRepository.UpdateAsync(stale, default));

        Assert.Equal("table_version_conflict", error.Code);
    }

#pragma warning disable EF1002 // Schema name is generated from Guid and cannot contain SQL syntax.
    [Fact]
    public async Task Migration_rebuilds_an_empty_postgres_schema()
    {
        var schema = $"migration_{Guid.NewGuid():N}";
        await using var administration = CreateContext();
        await administration.Database.ExecuteSqlRawAsync($"CREATE SCHEMA \"{schema}\"");

        try
        {
            var options = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql($"{ConnectionString};Search Path={schema}")
                .Options;
            await using var isolated = new AppDbContext(options);
            await isolated.Database.MigrateAsync();
            var tenantId = Guid.NewGuid();
            await EnsureWorkspaceAsync(isolated, tenantId);
            var table = Table.Create(
                Guid.NewGuid(), tenantId, "Migration 驗收", DateTimeOffset.UtcNow);

            var repository = new PostgresTableRepository(isolated);
            await repository.AddAsync(table, default);
            var retrieved = await repository.GetAsync(tenantId, table.Id, default);

            Assert.NotNull(retrieved);
            Assert.Equal("Migration 驗收", retrieved.Name);
        }
        finally
        {
            await administration.Database.ExecuteSqlRawAsync(
                $"DROP SCHEMA \"{schema}\" CASCADE");
        }
    }
#pragma warning restore EF1002

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new AppDbContext(options);
    }

    private static Task EnsureWorkspaceAsync(
        AppDbContext context,
        Guid workspaceId) =>
        context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO workspaces ("Id", "Name", "CreatedAt")
            VALUES ({workspaceId}, {"測試工作區"}, {DateTimeOffset.UtcNow})
            ON CONFLICT ("Id") DO NOTHING;
            """);
}
