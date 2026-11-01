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
public sealed class ApprovalTests
{
    internal static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ?? "Host=localhost;Database=tablemint_test;Username=hui").Options);
    internal sealed record Tenant(Guid TenantId) : ITenantContext;
    internal sealed class Clock : IClock { public DateTimeOffset UtcNow => DateTimeOffset.UtcNow; }
    internal static JsonElement J(object value) => JsonSerializer.SerializeToElement(value);
    internal static RecordManagement Records(AppDbContext db, Guid tenant) => new(new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new DynamicValidator(), new EfUnitOfWork(db));
    internal static TableManagement Tables(AppDbContext db, Guid tenant) => new(new PostgresTableRepository(db), new PostgresRecordRepository(db), new Tenant(tenant), new Clock(), new EfUnitOfWork(db));
    internal static async Task<Guid> Seed(AppDbContext db)
    {
        await db.Database.MigrateAsync(); var tenant = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO workspaces (\"Id\", \"Name\", \"CreatedAt\") VALUES ({tenant}, {"Workflow tests"}, {DateTimeOffset.UtcNow})");
        return tenant;
    }
    [Fact]
    public async Task Pending_locks_parent_and_details_and_rejection_allows_changes_then_resubmission()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var parent = await tables.CreateAsync(new("Parent", [AddFieldRequest.Text("name", "Name", false, 1)]));
        var child = await tables.CreateAsync(new("Child", [AddFieldRequest.Link("parent", "Parent", false, 1, parent.Id), AddFieldRequest.Number("n", "N", false, 1, NumberMode.Integer)]));
        var p = await records.CreateAsync(parent.Id, new(J(new { name = "One" })));
        var p2 = await records.CreateAsync(parent.Id, new(J(new { name = "Two" })));
        var c = await records.CreateAsync(child.Id, new(J(new { parent = p.Id, n = 1 })));
        var approvals = new PostgresApprovalRepository(db);
        await approvals.TransitionAsync(tenant, parent.Id, p.Id, new("submit", p.Version), "editor", false, default);
        await Assert.ThrowsAsync<ConflictException>(() => records.UpdateAsync(parent.Id, p.Id, new(J(new { name = "No" }), p.Version + 1)));
        await Assert.ThrowsAsync<ConflictException>(() => records.UpdateAsync(child.Id, c.Id, new(J(new { parent = p2.Id }), c.Version)));
        await Assert.ThrowsAsync<ConflictException>(() => records.DeleteAsync(child.Id, c.Id, c.Version));
        await Assert.ThrowsAsync<ConflictException>(() => records.CreateAsync(child.Id, new(J(new { parent = p.Id, n = 2 }))));
        await Assert.ThrowsAsync<ConflictException>(() => tables.AddFieldAsync(child.Id, AddFieldRequest.Text("extra", "Extra", false, child.Version)));
        await Assert.ThrowsAsync<ConflictException>(() => approvals.TransitionAsync(tenant, parent.Id, p.Id, new("approve", p.Version + 1), "editor", false, default));
        await Assert.ThrowsAsync<RequestValidationException>(() => approvals.TransitionAsync(tenant, parent.Id, p.Id, new("reject", p.Version + 1), "admin", true, default));
        var rejected = await approvals.TransitionAsync(tenant, parent.Id, p.Id, new("reject", p.Version + 1, "Revise"), "admin", true, default);
        Assert.Equal("rejected", rejected.State); Assert.Equal(2, rejected.History.Count);
        await records.UpdateAsync(child.Id, c.Id, new(J(new { n = 3 }), c.Version));
        var current = await records.GetAsync(parent.Id, p.Id);
        await approvals.TransitionAsync(tenant, parent.Id, p.Id, new("submit", current!.Version), "editor", false, default);
        var final = await approvals.TransitionAsync(tenant, parent.Id, p.Id, new("approve", current.Version + 1, "OK"), "admin", true, default);
        Assert.Equal(4, final.History.Count);
        Assert.Equal("approved", (await records.GetAsync(parent.Id, p.Id))!.Approval!.State);
        await Assert.ThrowsAsync<ConflictException>(() => records.UpdateAsync(parent.Id, p.Id, new(J(new { name = "No" }), current.Version + 2)));
        Assert.False(db.Database.HasPendingModelChanges());
    }
    [Fact]
    public async Task Self_link_does_not_block_review_of_the_record_itself()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant);
        var table = await tables.CreateAsync(new("Self", [AddFieldRequest.Text("name", "Name", false, 1)]));
        table = await tables.AddFieldAsync(table.Id, AddFieldRequest.Link("self", "Self", false, table.Version, table.Id));
        var records = Records(db, tenant);
        var record = await records.CreateAsync(table.Id, new(J(new { name = "Self" })));
        record = await records.UpdateAsync(table.Id, record.Id, new(J(new { self = record.Id }), record.Version));
        var approvals = new PostgresApprovalRepository(db);
        await approvals.TransitionAsync(tenant, table.Id, record.Id, new("submit", record.Version), "editor", false, default);
        var result = await approvals.TransitionAsync(tenant, table.Id, record.Id, new("approve", record.Version + 1), "admin", true, default);
        Assert.Equal("approved", result.State);
    }

    [Fact]
    public async Task Concurrent_reviews_only_allow_one_transition_and_isolate_workspaces()
    {
        await using var db = Db(); var tenant = await Seed(db);
        var table = await Tables(db, tenant).CreateAsync(new("Approval", [AddFieldRequest.Text("name", "Name", false, 1)]));
        var record = await Records(db, tenant).CreateAsync(table.Id, new(J(new { name = "Test" })));
        var repo = new PostgresApprovalRepository(db);
        await repo.TransitionAsync(tenant, table.Id, record.Id, new("submit", 1), "submitter", false, default);
        await Assert.ThrowsAsync<NotFoundException>(() => repo.TransitionAsync(Guid.NewGuid(), table.Id, record.Id, new("approve", 2), "admin", true, default));
        async Task<bool> Review(string action)
        {
            await using var connection = Db();
            try { await new PostgresApprovalRepository(connection).TransitionAsync(tenant, table.Id, record.Id, new(action, 2, "Review"), action, true, default); return true; }
            catch (ConflictException) { return false; }
        }
        var results = await Task.WhenAll(Review("approve"), Review("reject"));
        Assert.Single(results, r => r);
        var latest = await Records(db, tenant).GetAsync(table.Id, record.Id);
        Assert.Equal(3, latest!.Version); Assert.Equal(2, latest.Approval!.History.Count);
    }
}
