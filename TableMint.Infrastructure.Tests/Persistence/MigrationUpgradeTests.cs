using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class MigrationUpgradeTests
{
    [Fact]
    public async Task Initial_schema_data_survives_upgrade_to_current_schema()
    {
        await using var root = ApprovalTests.Db();
        var schema = $"upgrade_{Guid.NewGuid():N}";
        // PostgreSQL identifiers cannot be parameters. This name contains only a fixed prefix and a generated GUID.
        var createSchema = $"""CREATE SCHEMA "{schema}" """;
        await root.Database.ExecuteSqlRawAsync(createSchema);
        var connection = new NpgsqlConnectionStringBuilder(root.Database.GetConnectionString()) { SearchPath = schema };
        await using var legacy = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connection.ConnectionString).Options);

        await legacy.GetService<IMigrator>().MigrateAsync("20260916173812_InitialCreate");
        var tenant = Guid.NewGuid();
        var table = Guid.NewGuid();
        var nameField = Guid.NewGuid();
        var phoneField = Guid.NewGuid();
        var record = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        const string data = """{"name":"Legacy customer","phone":"0911000111"}""";
        await legacy.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO tables ("Id", "TenantId", "Name", "SchemaVersion", "Version", "CreatedAt", "UpdatedAt")
            VALUES ({table}, {tenant}, {"Legacy customers"}, 1, 3, {now}, {now});
            INSERT INTO fields ("Id", "TableId", "FieldKey", "Label", "Type", "Required", "SelectOptions", "Position", "IsActive")
            VALUES ({nameField}, {table}, 'name', 'Name', {(int)FieldType.Text}, TRUE, '[]'::jsonb, 0, TRUE),
                   ({phoneField}, {table}, 'phone', 'Phone', {(int)FieldType.Text}, FALSE, '[]'::jsonb, 1, TRUE);
            INSERT INTO records ("Id", "TenantId", "TableId", "Data", "SchemaVersion", "Version", "CreatedAt", "UpdatedAt")
            VALUES ({record}, {tenant}, {table}, CAST({data} AS jsonb), 1, 7, {now}, {now});
            """);

        await legacy.Database.MigrateAsync();
        Assert.Empty(await legacy.Database.GetPendingMigrationsAsync());
        Assert.False(legacy.Database.HasPendingModelChanges());
        var upgradedTable = await new PostgresTableRepository(legacy).GetAsync(tenant, table, default);
        Assert.NotNull(upgradedTable);
        Assert.Equal("Legacy customers", upgradedTable.Name);
        Assert.Equal(3, upgradedTable.Version);
        Assert.Equal(new[] { nameField, phoneField }, upgradedTable.Fields.OrderBy(field => field.Position).Select(field => field.Id));
        var saved = await ApprovalTests.Records(legacy, tenant).GetAsync(table, record);
        Assert.NotNull(saved);
        Assert.Equal(7, saved.Version);
        Assert.Equal("Legacy customer", saved.Data.GetProperty("name").GetString());
        Assert.Equal("0911000111", saved.Data.GetProperty("phone").GetString());
        Assert.Null(await ApprovalTests.Records(legacy, Guid.NewGuid()).GetAsync(table, record));
    }
}
