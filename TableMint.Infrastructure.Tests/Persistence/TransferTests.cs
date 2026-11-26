using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TableMint.Application.Errors;
using TableMint.Application.Imports;
using TableMint.Application.Tables;
using TableMint.Infrastructure.Imports;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class TransferTests
{
    private sealed class FailSecondRecordSave : SaveChangesInterceptor
    {
        private int writes;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries().Any(entry => entry.State == EntityState.Added && entry.Metadata.GetTableName() == "records") && ++writes == 2)
                throw new InvalidOperationException("Simulated second record write failure");
            return ValueTask.FromResult(result);
        }
    }

    [Fact]
    public async Task Import_second_write_failure_leaves_no_table_fields_or_records()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        await using var failing = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(db.Database.GetConnectionString()).AddInterceptors(new FailSecondRecordSave()).Options);
        var importer = new TableImport(Tables(failing, tenant), Records(failing, tenant), new EfUnitOfWork(failing));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => importer.ImportAsync(new("Rollback", [new("Text", TableMint.Domain.Tables.FieldType.Text, false, null, null)], [["first"], ["second"]])));
        Assert.Equal("Simulated second record write failure", error.Message);
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM tables WHERE \"TenantId\" = {tenant}").SingleAsync());
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT COUNT(*)::int AS \"Value\" FROM records WHERE \"TenantId\" = {tenant}").SingleAsync());
    }

    [Fact]
    public async Task Import_validation_failure_rolls_back_table_and_retry_saves_all_rows()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var tables = Tables(db, tenant);
        var importer = new TableImport(tables, Records(db, tenant), new EfUnitOfWork(db));
        var fields = new ImportFieldRequest[] { new("Amount", TableMint.Domain.Tables.FieldType.Number, true, TableMint.Domain.Tables.NumberMode.Integer, null) };
        await Assert.ThrowsAsync<RecordValidationException>(() => importer.ImportAsync(new("Rejected import", fields, [["1"], ["invalid"]])));
        Assert.Empty(await tables.ListAsync());
        var imported = await importer.ImportAsync(new("Retry import", fields, [["1"], ["2"]]));
        var rows = await ImportRelations.ReadAllAsync(Records(db, tenant), imported.Id, 500, default);
        Assert.Equal(2, rows.Count);
        Assert.Single(await tables.ListAsync());
    }

    [Fact]
    public async Task Relation_checks_duplicates_stale_preview_and_persists_links_atomically()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var tables = Tables(db, tenant);
        var records = Records(db, tenant);
        var source = await tables.CreateAsync(new("Orders", [AddFieldRequest.Text("code", "Code", false, 1)]));
        var target = await tables.CreateAsync(new("Customers", [AddFieldRequest.Text("code", "Code", false, 1)]));
        var customer = await records.CreateAsync(target.Id, new(J(new { code = "001" })));
        var order = await records.CreateAsync(source.Id, new(J(new { code = "001" })));
        var relations = new ImportRelations(tables, records, new PostgresRecordRepository(db), new Tenant(tenant), new EfUnitOfWork(db));
        var request = new RelationRequest(source.Id, source.Fields[0].Id, target.Id, target.Fields[0].Id);
        var preview = await relations.PreviewAsync(request, default);
        Assert.Equal(1, preview.Matched);
        await records.UpdateAsync(source.Id, order.Id, new(J(new { code = "001" }), order.Version));
        await Assert.ThrowsAsync<ConflictException>(() => relations.ApplyAsync(new(request, "Customer", preview.Fingerprint), default));
        preview = await relations.PreviewAsync(request, default);
        var result = await relations.ApplyAsync(new(request, "Customer", preview.Fingerprint), default);
        var link = result.Fields.Single(field => field.Label == "Customer");
        var saved = await records.GetAsync(source.Id, order.Id);
        Assert.Equal(customer.Id, saved!.Data.GetProperty(link.FieldKey).GetGuid());
        Assert.Equal("001", saved.Data.GetProperty("code").GetString());
        await records.CreateAsync(target.Id, new(J(new { code = "001" })));
        preview = await relations.PreviewAsync(request, default);
        Assert.Equal(1, preview.DuplicateKeys);
        await Assert.ThrowsAsync<RequestValidationException>(() => relations.ApplyAsync(new(request, "Another", preview.Fingerprint), default));
        Assert.Equal(2, (await tables.GetAsync(source.Id))!.Fields.Count);
    }

    [Fact]
    public async Task Locked_target_rolls_back_new_field_and_cross_workspace_preview_is_rejected()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var tables = Tables(db, tenant);
        var records = Records(db, tenant);
        var source = await tables.CreateAsync(new("Orders", [AddFieldRequest.Text("code", "Code", false, 1)]));
        var target = await tables.CreateAsync(new("Customers", [AddFieldRequest.Text("code", "Code", false, 1)]));
        var customer = await records.CreateAsync(target.Id, new(J(new { code = "001" })));
        await records.CreateAsync(source.Id, new(J(new { code = "001" })));
        await new PostgresApprovalRepository(db).TransitionAsync(tenant, target.Id, customer.Id, new("submit", customer.Version), "tester", true, default);
        var relations = new ImportRelations(tables, records, new PostgresRecordRepository(db), new Tenant(tenant), new EfUnitOfWork(db));
        var request = new RelationRequest(source.Id, source.Fields[0].Id, target.Id, target.Fields[0].Id);
        var preview = await relations.PreviewAsync(request, default);
        await Assert.ThrowsAsync<ConflictException>(() => relations.ApplyAsync(new(request, "Customer", preview.Fingerprint), default));
        Assert.Single((await tables.GetAsync(source.Id))!.Fields);
        var anotherTenant = Guid.NewGuid();
        var isolated = new ImportRelations(Tables(db, anotherTenant), Records(db, anotherTenant), new PostgresRecordRepository(db), new Tenant(anotherTenant), new EfUnitOfWork(db));
        await Assert.ThrowsAsync<NotFoundException>(() => isolated.PreviewAsync(request, default));
    }

    [Fact]
    public async Task Export_includes_all_pages_and_rejects_another_workspace()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var tables = Tables(db, tenant);
        var records = Records(db, tenant);
        var table = await tables.CreateAsync(new("Export/Test", [AddFieldRequest.Text("code", "Code", false, 1)]));
        for (var index = 0; index < 101; index++)
            await records.CreateAsync(table.Id, new(J(new { code = index == 0 ? "=1+1" : $"00{index}" })));
        var export = new WorkbookExport(tables, records, db, new PostgresTableRepository(db), new Tenant(tenant));
        var bytes = await export.ExportAsync([table.Id], default);
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet(1);
        Assert.Equal(102, sheet.LastRowUsed()!.RowNumber());
        Assert.Contains(sheet.Column(1).CellsUsed(), cell => cell.GetString() == "=1+1" && !cell.HasFormula);
        var outsider = Guid.NewGuid();
        var other = new WorkbookExport(Tables(db, outsider), records, db, new PostgresTableRepository(db), new Tenant(outsider));
        await Assert.ThrowsAsync<NotFoundException>(() => other.ExportAsync([table.Id], default));
    }
}
