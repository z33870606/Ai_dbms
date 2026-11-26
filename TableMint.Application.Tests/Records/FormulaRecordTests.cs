using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using DomainRecord = TableMint.Domain.Tables.Record;

namespace TableMint.Application.Tests.Records;

public sealed class FormulaRecordTests
{
    [Fact]
    public async Task Formula_is_calculated_on_write_and_rejects_a_client_value()
    {
        var harness = new Harness();
        var lines = await harness.Tables.CreateAsync(new CreateTableRequest(
            "明細",
            [
                AddFieldRequest.Number("quantity", "數量", true, 1, NumberMode.Integer, min: 1),
                AddFieldRequest.Number("unit_price", "單價", true, 1, NumberMode.Integer, min: 0),
            ]));
        lines = await harness.Tables.AddFieldAsync(
            lines.Id,
            AddFieldRequest.Formula("subtotal", "小計", lines.Version, "{quantity} * {unit_price}"));

        var created = await harness.Records.CreateAsync(
            lines.Id,
            new CreateRecordRequest(JsonSerializer.SerializeToElement(new
            {
                quantity = 2,
                unit_price = 199,
            })));

        Assert.Equal(398, created.Data.GetProperty("subtotal").GetInt32());

        var error = await Assert.ThrowsAsync<RecordValidationException>(() =>
            harness.Records.UpdateAsync(
                lines.Id,
                created.Id,
                new UpdateRecordRequest(
                    JsonSerializer.SerializeToElement(new { subtotal = 1 }),
                    created.Version)));
        Assert.Equal("formula_readonly", Assert.Single(error.Errors).Code);
    }

    [Fact]
    public async Task Child_changes_recalculate_the_parent_rollup()
    {
        var harness = new Harness();
        var orders = await harness.Tables.CreateAsync(new CreateTableRequest(
            "訂單",
            [AddFieldRequest.Text("order_no", "訂單編號", true, 1)]));
        var order = await harness.Records.CreateAsync(
            orders.Id,
            new CreateRecordRequest(JsonSerializer.SerializeToElement(new { order_no = "A" })));
        var lines = await harness.Tables.CreateAsync(new CreateTableRequest(
            "明細",
            [
                AddFieldRequest.Link("order_id", "訂單", true, 1, orders.Id),
                AddFieldRequest.Number("quantity", "數量", true, 1, NumberMode.Integer, min: 1),
                AddFieldRequest.Number("unit_price", "單價", true, 1, NumberMode.Decimal, min: 0),
            ]));
        lines = await harness.Tables.AddFieldAsync(
            lines.Id,
            AddFieldRequest.Formula("subtotal", "小計", lines.Version, "{quantity} * {unit_price}"));
        var link = lines.Fields.Single(field => field.FieldKey == "order_id");
        var subtotal = lines.Fields.Single(field => field.FieldKey == "subtotal");
        orders = await harness.Tables.GetAsync(orders.Id) ?? throw new InvalidOperationException();
        await harness.Tables.AddFieldAsync(
            orders.Id,
            AddFieldRequest.Formula(
                "total_amount",
                "總金額",
                orders.Version,
                rollupLinkFieldId: link.Id,
                rollupSourceFieldId: subtotal.Id));

        var first = await harness.Records.CreateAsync(
            lines.Id,
            new CreateRecordRequest(JsonSerializer.SerializeToElement(new
            {
                order_id = order.Id.ToString("D"),
                quantity = 2,
                unit_price = 10.5m,
            })));
        var parent = await harness.Records.GetAsync(orders.Id, order.Id);
        Assert.Equal(21.0m, parent!.Data.GetProperty("total_amount").GetDecimal());

        var updated = await harness.Records.UpdateAsync(
            lines.Id,
            first.Id,
            new UpdateRecordRequest(
                JsonSerializer.SerializeToElement(new { quantity = 3 }),
                first.Version));
        Assert.Equal(31.5m, updated.Data.GetProperty("subtotal").GetDecimal());
        parent = await harness.Records.GetAsync(orders.Id, order.Id);
        Assert.Equal(31.5m, parent!.Data.GetProperty("total_amount").GetDecimal());
        Assert.True(parent.Version > order.Version);

        await harness.Records.DeleteAsync(lines.Id, first.Id, updated.Version);
        parent = await harness.Records.GetAsync(orders.Id, order.Id);
        Assert.Equal(0, parent!.Data.GetProperty("total_amount").GetInt32());
    }

    private sealed class Harness
    {
        public Harness()
        {
            var tenant = new FixedTenant(Guid.NewGuid());
            var clock = new FixedClock(new DateTimeOffset(2026, 10, 15, 0, 0, 0, TimeSpan.Zero));
            var tables = new MemoryTables();
            var records = new MemoryRecords();
            Tables = new TableManagement(tables, records, tenant, clock);
            Records = new RecordManagement(records, tables, tenant, clock, new DynamicValidator());
        }

        public TableManagement Tables { get; }

        public RecordManagement Records { get; }
    }

    private sealed class FixedTenant(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }

    private sealed class MemoryTables : ITableRepository
    {
        private readonly Dictionary<(Guid TenantId, Guid TableId), Table> _tables = [];

        public Task AddAsync(Table table, CancellationToken cancellationToken)
        {
            _tables.Add((table.TenantId, table.Id), table);
            return Task.CompletedTask;
        }

        public Task<Table?> GetAsync(Guid tenantId, Guid tableId, CancellationToken cancellationToken)
        {
            _tables.TryGetValue((tenantId, tableId), out var table);
            return Task.FromResult(table);
        }

        public Task<IReadOnlyList<Table>> ListAsync(Guid tenantId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Table>>(
                _tables.Values.Where(table => table.TenantId == tenantId && table.DeletedAt is null).ToArray());

        public Task UpdateAsync(Table table, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class MemoryRecords : IRecordRepository
    {
        private readonly Dictionary<(Guid TenantId, Guid RecordId), DomainRecord> _records = [];

        public Task AddAsync(DomainRecord record, CancellationToken cancellationToken)
        {
            _records.Add((record.TenantId, record.Id), record);
            return Task.CompletedTask;
        }

        public Task<DomainRecord?> GetAsync(
            Guid tenantId,
            Guid tableId,
            Guid recordId,
            CancellationToken cancellationToken)
        {
            _records.TryGetValue((tenantId, recordId), out var record);
            return Task.FromResult(record?.TableId == tableId && record.DeletedAt is null ? record : null);
        }

        public Task<RecordPage> QueryAsync(
            Guid tenantId,
            Guid tableId,
            RecordQuery query,
            CancellationToken cancellationToken)
        {
            IEnumerable<DomainRecord> matching = _records.Values.Where(record =>
                record.TenantId == tenantId &&
                record.TableId == tableId &&
                record.DeletedAt is null);
            if (query.FilterFieldKey is not null && query.FilterValue is not null)
            {
                matching = matching.Where(record =>
                    record.Data.TryGetProperty(query.FilterFieldKey, out var value) &&
                    JsonElement.DeepEquals(value, query.FilterValue.Value));
            }

            var matched = matching.ToArray();
            return Task.FromResult(new RecordPage(
                matched.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArray(),
                matched.Length));
        }

        public Task UpdateAsync(DomainRecord record, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
