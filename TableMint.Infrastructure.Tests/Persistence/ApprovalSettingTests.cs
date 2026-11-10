using System.Text.Json;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>流程六批次二：每張表的簽核開關、撤回、重新開啟、依簽核狀態篩選，以及刪除前檢查。</summary>
public sealed class ApprovalSettingTests
{
    private static ApprovalManagement Approvals(AppDbContext db, Guid tenant) =>
        new(new PostgresApprovalRepository(db), new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new EfUnitOfWork(db));

    [Fact]
    public async Task Toggle_withdraw_and_reopen_keep_locks_and_history_consistent()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var table = await tables.CreateAsync(new("簽核開關", [AddFieldRequest.Text("name", "名稱", false, 1)]));
        Assert.False(table.ApprovalEnabled);
        var record = await records.CreateAsync(table.Id, new(J(new { name = "一" })));
        var approvals = Approvals(db, tenant);
        var disabled = await Assert.ThrowsAsync<ConflictException>(() => approvals.TransitionAsync(table.Id, record.Id, new("submit", record.Version), "amy", false, default));
        Assert.Equal("approval_disabled", disabled.Code);

        table = await tables.UpdateAsync(table.Id, new(null, table.Version, ApprovalEnabled: true));
        Assert.True(table.ApprovalEnabled);
        Assert.True((await tables.GetAsync(table.Id))!.ApprovalEnabled);
        await approvals.TransitionAsync(table.Id, record.Id, new("submit", record.Version), "amy", false, default);
        await Assert.ThrowsAsync<ConflictException>(() => records.UpdateAsync(table.Id, record.Id, new(J(new { name = "鎖住" }), record.Version + 1)));
        await Assert.ThrowsAsync<ConflictException>(() => approvals.TransitionAsync(table.Id, record.Id, new("withdraw", record.Version + 1), "bob", false, default));
        var withdrawn = await approvals.TransitionAsync(table.Id, record.Id, new("withdraw", record.Version + 1), "amy", false, default);
        Assert.Equal("draft", withdrawn.State);
        var edited = await records.UpdateAsync(table.Id, record.Id, new(J(new { name = "撤回後可改" }), record.Version + 2));

        await approvals.TransitionAsync(table.Id, record.Id, new("submit", edited.Version), "amy", false, default);
        // 關掉簽核：已在待審的資料仍可核准；之後不能再送審。
        table = await tables.UpdateAsync(table.Id, new(null, table.Version, ApprovalEnabled: false));
        await approvals.TransitionAsync(table.Id, record.Id, new("approve", edited.Version + 1), "boss", true, default);
        await Assert.ThrowsAsync<ConflictException>(() => records.UpdateAsync(table.Id, record.Id, new(J(new { name = "核准後鎖住" }), edited.Version + 2)));
        var reopened = await approvals.TransitionAsync(table.Id, record.Id, new("reopen", edited.Version + 2, "補資料"), "boss", true, default);
        Assert.Equal("draft", reopened.State);
        Assert.Equal(["pending", "draft", "pending", "approved", "draft"], reopened.History.Select(e => e.State));
        Assert.Equal(["submit", "withdraw", "submit", "approve", "reopen"], reopened.History.Select(e => e.Action));
        var after = await records.UpdateAsync(table.Id, record.Id, new(J(new { name = "重新開啟後可改" }), edited.Version + 3));
        Assert.Equal("重新開啟後可改", after.Data.GetProperty("name").GetString());
        var again = await Assert.ThrowsAsync<ConflictException>(() => approvals.TransitionAsync(table.Id, record.Id, new("submit", after.Version), "amy", false, default));
        Assert.Equal("approval_disabled", again.Code);
    }

    [Fact]
    public async Task Views_and_totals_filter_by_approval_state_on_the_server()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var table = await tables.CreateAsync(new("簽核篩選", [AddFieldRequest.Text("name", "名稱", false, 1), AddFieldRequest.Number("n", "金額", false, 1, Domain.Tables.NumberMode.Integer)]));
        table = await tables.UpdateAsync(table.Id, new(null, table.Version, ApprovalEnabled: true));
        var approvals = Approvals(db, tenant);
        var draft = await records.CreateAsync(table.Id, new(J(new { name = "草稿", n = 1 })));
        var pending = await records.CreateAsync(table.Id, new(J(new { name = "待審", n = 10 })));
        var approved = await records.CreateAsync(table.Id, new(J(new { name = "已核准", n = 100 })));
        await approvals.TransitionAsync(table.Id, pending.Id, new("submit", pending.Version), "amy", false, default);
        await approvals.TransitionAsync(table.Id, approved.Id, new("submit", approved.Version), "amy", false, default);
        await approvals.TransitionAsync(table.Id, approved.Id, new("approve", approved.Version + 1), "boss", true, default);

        async Task<string[]> Names(params string[] states) =>
            (await records.QueryViewAsync(table.Id, new(new(ApprovalStates: states), 1, 50))).Items.Select(r => r.Data.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(["待審"], await Names("pending"));
        Assert.Equal(["草稿"], await Names("draft"));
        Assert.Equal(["待審", "已核准"], await Names("pending", "approved"));
        var report = new ReportManagement(new PostgresTableRepository(db), new PostgresReportRepository(db), new Tenant(tenant));
        var totals = await report.TotalsAsync(table.Id, new(new(ApprovalStates: ["approved"]), [table.Fields[1].Id]), default);
        Assert.Equal(1L, totals.Count);
        await Assert.ThrowsAsync<RequestValidationException>(() => records.QueryViewAsync(table.Id, new(new(ApprovalStates: ["closed"]), 1, 50)));
        Assert.NotNull(draft);
    }

    [Fact]
    public async Task Delete_check_reports_references_before_anyone_confirms()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var vendors = await tables.CreateAsync(new("供應商", [AddFieldRequest.Text("name", "名稱", false, 1)]));
        var items = await tables.CreateAsync(new("商品", [AddFieldRequest.Link("vendor", "供應商", false, 1, vendors.Id)]));
        var used = await records.CreateAsync(vendors.Id, new(J(new { name = "甲" })));
        var free = await records.CreateAsync(vendors.Id, new(J(new { name = "乙" })));
        await records.CreateAsync(items.Id, new(J(new { vendor = used.Id })));
        var blocked = await Assert.ThrowsAsync<ConflictException>(() => records.CheckDeleteAsync(vendors.Id, used.Id));
        Assert.Equal("record_referenced", blocked.Code);
        Assert.Equal(1, Convert.ToInt32(blocked.Details["referencingCount"]));
        await records.CheckDeleteAsync(vendors.Id, free.Id);
        Assert.NotNull(await records.GetAsync(vendors.Id, free.Id)); // 只檢查，不刪除
        await Assert.ThrowsAsync<NotFoundException>(() => records.CheckDeleteAsync(vendors.Id, Guid.NewGuid()));
    }
}
