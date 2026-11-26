using Microsoft.EntityFrameworkCore;
using Npgsql;
using TableMint.Application.Errors;
using TableMint.Application.Tables;
using TableMint.Infrastructure.Persistence;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class LinkConcurrencyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deleting_a_target_and_linking_to_it_cannot_both_commit(bool deleteFirst)
    {
        await using var setup = ApprovalTests.Db();
        var tenant = await ApprovalTests.Seed(setup);
        var tables = ApprovalTests.Tables(setup, tenant);
        var target = await tables.CreateAsync(new("Target", [AddFieldRequest.Text("name", "Name", true, 1)]));
        var source = await tables.CreateAsync(new("Source", [AddFieldRequest.Link("target", "Target", true, 1, target.Id)]));
        var record = await ApprovalTests.Records(setup, tenant).CreateAsync(target.Id, new(ApprovalTests.J(new { name = "Example" })));

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        await using var owner = ApprovalTests.Db();
        await using var transaction = await owner.Database.BeginTransactionAsync(token);
        await using var waiter = ApprovalTests.Db();
        await waiter.Database.OpenConnectionAsync(token);
        var waiterPid = ((NpgsqlConnection)waiter.Database.GetDbConnection()).ProcessID;

        async Task Link(AppDbContext db) =>
            await ApprovalTests.Records(db, tenant).CreateAsync(source.Id, new(ApprovalTests.J(new { target = record.Id })), token);
        Task Delete(AppDbContext db) =>
            ApprovalTests.Records(db, tenant).DeleteAsync(target.Id, record.Id, record.Version, token);

        await (deleteFirst ? Delete(owner) : Link(owner));
        var competingWrite = deleteFirst ? Link(waiter) : Delete(waiter);
        // Release only after the other session is actually waiting for the workspace advisory lock.
        while (!await setup.Database.SqlQuery<bool>(
            $"""SELECT EXISTS (SELECT 1 FROM pg_locks WHERE pid = {waiterPid} AND locktype = 'advisory' AND NOT granted) AS "Value" """)
            .SingleAsync(token))
        {
            Assert.False(competingWrite.IsCompleted);
            await Task.Delay(20, token);
        }
        await transaction.CommitAsync(token);

        if (deleteFirst)
        {
            var error = await Assert.ThrowsAsync<RecordValidationException>(() => competingWrite);
            Assert.Contains(error.Errors, item => item.Code == "link_target_not_found");
        }
        else
        {
            var error = await Assert.ThrowsAsync<ConflictException>(() => competingWrite);
            Assert.Equal("record_referenced", error.Code);
        }

        var records = ApprovalTests.Records(setup, tenant);
        Assert.Equal(!deleteFirst, await records.GetAsync(target.Id, record.Id, token) is not null);
        Assert.Equal(deleteFirst ? 0 : 1, (await records.ListAsync(source.Id, new(), token)).TotalCount);
    }
}
