using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Imports;
using TableMint.Application.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class TransferRetryTests
{
    private static TransferExecution Execution(AppDbContext db, Guid tenant, ITransferReceiptStore? store = null)
    {
        var tables = Tables(db, tenant);
        var records = Records(db, tenant);
        var transaction = new EfUnitOfWork(db);
        var repository = new PostgresRecordRepository(db);
        return new(new(tables, records, transaction), new(tables, records, repository, new Tenant(tenant), transaction),
            tables, store ?? new PostgresTransferReceiptStore(db), repository, new Tenant(tenant), transaction);
    }

    private static ImportTableRequest Request(string name = "Retry") =>
        new(name, [new("Code", TableMint.Domain.Tables.FieldType.Text, false, null, null)], [["001"], ["002"]]);

    [Fact]
    public async Task Concurrent_identical_imports_create_one_table_and_changed_payload_conflicts()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var key = Guid.NewGuid();
        async Task<TableView> Run()
        {
            await using var separate = Db();
            return await Execution(separate, tenant).ImportAsync(Request(), key, default);
        }
        var results = await Task.WhenAll(Run(), Run());
        Assert.Equal(results[0].Id, results[1].Id);
        Assert.Single(await Tables(db, tenant).ListAsync());
        Assert.Equal(2, (await ImportRelations.ReadAllAsync(Records(db, tenant), results[0].Id, 500, default)).Count);
        var error = await Assert.ThrowsAsync<ConflictException>(() => Execution(db, tenant).ImportAsync(Request("Changed"), key, default));
        Assert.Equal("transfer_operation_changed", error.Code);
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Receipts_are_workspace_scoped_and_deleted_result_is_not_recreated()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var otherTenant = await Seed(db);
        var key = Guid.NewGuid();
        var first = await Execution(db, tenant).ImportAsync(Request(), key, default);
        var second = await Execution(db, otherTenant).ImportAsync(Request(), key, default);
        Assert.NotEqual(first.Id, second.Id);
        await Tables(db, tenant).DeleteAsync(first.Id, first.Version);
        var error = await Assert.ThrowsAsync<ConflictException>(() => Execution(db, tenant).ImportAsync(Request(), key, default));
        Assert.Equal("transfer_result_removed", error.Code);
        Assert.Empty(await Tables(db, tenant).ListAsync());
        Assert.Single(await Tables(db, otherTenant).ListAsync());
    }

    private sealed class FailReceiptSave(AppDbContext db) : ITransferReceiptStore
    {
        public Task<TransferReceipt?> FindAsync(Guid tenant, Guid key, CancellationToken token) =>
            new PostgresTransferReceiptStore(db).FindAsync(tenant, key, token);
        public Task SaveAsync(Guid tenant, TransferReceipt receipt, CancellationToken token) =>
            throw new InvalidOperationException("Simulated receipt failure");
    }

    [Fact]
    public async Task Receipt_failure_rolls_back_import_and_same_key_can_retry()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var key = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Execution(db, tenant, new FailReceiptSave(db)).ImportAsync(Request(), key, default));
        Assert.Null(await new PostgresTransferReceiptStore(db).FindAsync(tenant, key, default));
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM tables WHERE \"TenantId\"={tenant}").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM records WHERE \"TenantId\"={tenant}").SingleAsync());
        var result = await Execution(db, tenant).ImportAsync(Request(), key, default);
        Assert.Equal(result.Id, (await new PostgresTransferReceiptStore(db).FindAsync(tenant, key, default))!.TableId);
    }

    [Fact]
    public async Task Relation_replay_returns_result_without_new_field_or_overwriting_later_changes()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var tables = Tables(db, tenant);
        var records = Records(db, tenant);
        var source = await tables.CreateAsync(new("Orders", [AddFieldRequest.Text("code", "Code", false, 1)]));
        var target = await tables.CreateAsync(new("Customers", [AddFieldRequest.Text("code", "Code", false, 1)]));
        var original = await records.CreateAsync(source.Id, new(J(new { code = "001" })));
        await records.CreateAsync(target.Id, new(J(new { code = "001" })));
        var relations = new ImportRelations(tables, records, new PostgresRecordRepository(db), new Tenant(tenant), new EfUnitOfWork(db));
        var relation = new RelationRequest(source.Id, source.Fields[0].Id, target.Id, target.Fields[0].Id);
        var preview = await relations.PreviewAsync(relation, default);
        var request = new ApplyRelationRequest(relation, "Customer", preview.Fingerprint, Guid.NewGuid());
        var first = await Execution(db, tenant).ApplyAsync(request, default);
        var linked = (await records.GetAsync(source.Id, original.Id))!;
        var changed = await records.UpdateAsync(source.Id, original.Id, new(J(new { code = "changed later" }), linked.Version));
        var replay = await Execution(db, tenant).ApplyAsync(request, default);
        Assert.Equal(first.Id, replay.Id);
        Assert.Equal(2, replay.Fields.Count);
        var saved = (await records.GetAsync(source.Id, original.Id))!;
        Assert.Equal(changed.Version, saved.Version);
        Assert.Equal("changed later", saved.Data.GetProperty("code").GetString());
    }
}
