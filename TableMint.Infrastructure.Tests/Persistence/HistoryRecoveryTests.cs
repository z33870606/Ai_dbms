using TableMint.Application.Errors;
using TableMint.Application.History;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;
namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>第 8 階段第一批：修改紀錄（各寫入路徑、操作者、逐欄前後值）、回收區與還原規則。</summary>
public sealed class HistoryRecoveryTests
{
    private sealed record Setup(Guid Tenant, TableView Customers, TableView Orders, Guid OrderLink, Guid Qty, Guid Price);

    private static RecordManagement Records(AppDbContext db, Guid tenant) =>
        new(new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new DynamicValidator(), new EfUnitOfWork(db),
            new AutomationEngine(new PostgresAutomationStore(db), new PostgresTableRepository(db), new PostgresRecordRepository(db), new Clock()));
    private static RecordHistoryManagement History(AppDbContext db, Guid tenant) =>
        new(new PostgresRecordHistoryStore(db), new PostgresTableRepository(db), new Tenant(tenant));

    /// <summary>客戶（訂單筆數＝計數）← 訂單（客戶連結、數量、單價、小計＝公式）。</summary>
    private static async Task<Setup> Build(AppDbContext db)
    {
        var tenant = await Seed(db); var tables = Tables(db, tenant);
        var customers = await tables.CreateAsync(new("客戶", [AddFieldRequest.Text("name", "名稱", true, 1)]));
        var orders = await tables.CreateAsync(new("訂單", [
            AddFieldRequest.Link("customer", "客戶", false, 1, customers.Id),
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer), AddFieldRequest.Number("price", "單價", false, 1, NumberMode.Integer)]));
        orders = await tables.AddFieldAsync(orders.Id, AddFieldRequest.Formula("subtotal", "小計", orders.Version, "{qty} * {price}"));
        var link = orders.Fields[0].Id;
        customers = await tables.AddFieldAsync(customers.Id, AddFieldRequest.Formula("count", "訂單筆數", customers.Version, null, link, link));
        return new(tenant, customers, orders, link, orders.Fields[1].Id, orders.Fields[2].Id);
    }

    [Fact]
    public async Task Every_write_path_is_recorded_with_source_actor_and_field_changes()
    {
        await using var db = Db(); var s = await Build(db);
        using var actor = ChangeAmbient.As("user-1", "小王");
        var records = Records(db, s.Tenant); var history = History(db, s.Tenant);
        var customer = await records.CreateAsync(s.Customers.Id, new(J(new { name = "甲公司" })));
        var order = await records.CreateAsync(s.Orders.Id, new(J(new { customer = customer.Id.ToString(), qty = 2, price = 100 })));
        var edited = await records.UpdateAsync(s.Orders.Id, order.Id, new(J(new { qty = 3 }), order.Version));
        // 沒有實際變動的儲存不留紀錄。
        var same = await records.UpdateAsync(s.Orders.Id, order.Id, new(J(new { qty = 3 }), edited.Version));
        await records.BatchAsync(s.Orders.Id, new([new(order.Id, same.Version, J(new { price = 120 }))]));

        var entries = await history.ListAsync(s.Orders.Id, order.Id, default);
        Assert.Equal(["updated", "updated", "created"], entries.Select(e => e.Kind));
        Assert.Equal(["batch", "manual", "manual"], entries.Select(e => e.Source));
        Assert.All(entries, e => { Assert.Equal("user-1", e.ActorId); Assert.Equal("小王", e.ActorName); });
        var manual = entries[1];
        var qty = Assert.Single(manual.Changes, c => c.Field == "qty");
        Assert.Equal(2, qty.Before!.Value.GetInt32()); Assert.Equal(3, qty.After!.Value.GetInt32());
        // 公式欄跟著變也記下，使用者看得到小計怎麼變。
        var subtotal = Assert.Single(manual.Changes, c => c.Field == "subtotal");
        Assert.Equal(200, subtotal.Before!.Value.GetDecimal()); Assert.Equal(300, subtotal.After!.Value.GetDecimal());
        Assert.Contains(entries[2].Changes, c => c.Field == "customer" && c.Before is null);

        // 母表計數因子表新增而重算：來源是公式重算。
        var parent = await history.ListAsync(s.Customers.Id, customer.Id, default);
        Assert.Equal(["formula", "manual"], parent.Select(e => e.Source));
        Assert.Equal(1, Assert.Single(parent[0].Changes).After!.Value.GetInt32());
    }

    [Fact]
    public async Task Deleted_records_go_to_the_recycle_bin_and_restore_recalculates_parents()
    {
        await using var db = Db(); var s = await Build(db);
        var records = Records(db, s.Tenant); var history = History(db, s.Tenant);
        var customer = await records.CreateAsync(s.Customers.Id, new(J(new { name = "甲公司" })));
        var first = await records.CreateAsync(s.Orders.Id, new(J(new { customer = customer.Id.ToString(), qty = 1, price = 10 })));
        var second = await records.CreateAsync(s.Orders.Id, new(J(new { customer = customer.Id.ToString(), qty = 2, price = 10 })));
        using (ChangeAmbient.As("user-2", "小李"))
            await records.DeleteAsync(s.Orders.Id, first.Id, first.Version);
        await records.DeleteAsync(s.Orders.Id, second.Id, second.Version);
        Assert.Equal(0, (await records.GetAsync(s.Customers.Id, customer.Id))!.Data.GetProperty("count").GetInt32());

        var bin = await history.ListDeletedAsync(s.Orders.Id, 1, 20, default);
        Assert.Equal(2, bin.TotalCount);
        Assert.Equal([second.Id, first.Id], bin.Items.Select(i => i.Id)); // 最近刪除的在前
        Assert.Equal("小李", bin.Items[1].DeletedBy);
        Assert.Null(bin.Items[0].DeletedBy); // 未登入時沒有操作者
        Assert.Equal(2, (await history.ListDeletedAsync(s.Orders.Id, 2, 1, default)).Page);

        var item = bin.Items[1];
        var restored = await records.RestoreAsync(s.Orders.Id, item.Id, item.Version);
        Assert.Equal(item.Version + 1, restored.Version);
        Assert.Equal(10, restored.Data.GetProperty("subtotal").GetDecimal());
        Assert.Equal(1, (await records.GetAsync(s.Customers.Id, customer.Id))!.Data.GetProperty("count").GetInt32());
        Assert.Equal(1, (await history.ListDeletedAsync(s.Orders.Id, 1, 20, default)).TotalCount);
        var entries = await history.ListAsync(s.Orders.Id, first.Id, default);
        Assert.Equal(["restored", "deleted", "created"], entries.Select(e => e.Kind));
        Assert.Equal("restore", entries[0].Source);
        Assert.Empty(entries[1].Changes);

        // 已還原再還原、或拿舊版本號還原 → 409，不會重複寫入。
        var again = await Assert.ThrowsAsync<ConflictException>(() => records.RestoreAsync(s.Orders.Id, item.Id, restored.Version));
        Assert.Equal("record_not_deleted", again.Code);
        var stale = await Assert.ThrowsAsync<ConflictException>(() => records.RestoreAsync(s.Orders.Id, second.Id, second.Version));
        Assert.Equal("record_version_conflict", stale.Code);
        await Assert.ThrowsAsync<NotFoundException>(() => records.RestoreAsync(s.Orders.Id, Guid.NewGuid(), 1));
    }

    [Fact]
    public async Task Restore_is_blocked_when_the_linked_record_is_gone_and_succeeds_after_restoring_it_first()
    {
        await using var db = Db(); var s = await Build(db);
        var records = Records(db, s.Tenant);
        var customer = await records.CreateAsync(s.Customers.Id, new(J(new { name = "甲公司" })));
        var order = await records.CreateAsync(s.Orders.Id, new(J(new { customer = customer.Id.ToString(), qty = 1, price = 5 })));
        await records.DeleteAsync(s.Orders.Id, order.Id, order.Version);
        var parent = (await records.GetAsync(s.Customers.Id, customer.Id))!;
        await records.DeleteAsync(s.Customers.Id, customer.Id, parent.Version);

        var deletedOrder = (await History(db, s.Tenant).ListDeletedAsync(s.Orders.Id, 1, 20, default)).Items.Single();
        var blocked = await Assert.ThrowsAsync<RecordValidationException>(() => records.RestoreAsync(s.Orders.Id, order.Id, deletedOrder.Version));
        Assert.Equal("link_target_not_found", Assert.Single(blocked.Errors).Code);
        Assert.Equal(1, (await History(db, s.Tenant).ListDeletedAsync(s.Orders.Id, 1, 20, default)).TotalCount);

        var deletedCustomer = (await History(db, s.Tenant).ListDeletedAsync(s.Customers.Id, 1, 20, default)).Items.Single();
        await records.RestoreAsync(s.Customers.Id, customer.Id, deletedCustomer.Version);
        await records.RestoreAsync(s.Orders.Id, order.Id, deletedOrder.Version);
        Assert.Equal(1, (await records.GetAsync(s.Customers.Id, customer.Id))!.Data.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Restore_drops_values_of_removed_fields_and_respects_approval_locks()
    {
        await using var db = Db(); var s = await Build(db);
        var records = Records(db, s.Tenant); var tables = Tables(db, s.Tenant);
        var withMemo = await tables.AddFieldAsync(s.Orders.Id, AddFieldRequest.Text("memo", "備註", false, (await tables.GetAsync(s.Orders.Id))!.Version));
        var memo = withMemo.Fields.Single(f => f.FieldKey == "memo").Id;
        var customer = await records.CreateAsync(s.Customers.Id, new(J(new { name = "甲公司" })));
        var order = await records.CreateAsync(s.Orders.Id, new(J(new { customer = customer.Id.ToString(), qty = 4, price = 5, memo = "舊備註" })));
        await records.DeleteAsync(s.Orders.Id, order.Id, order.Version);
        await tables.DeleteFieldAsync(s.Orders.Id, memo, withMemo.Version);

        // 母筆送審後鎖定：還原一筆連到它的明細等同新增明細，被簽核鎖擋下。
        var parent = (await records.GetAsync(s.Customers.Id, customer.Id))!;
        var approvals = new ApprovalManagement(new PostgresApprovalRepository(db), new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(s.Tenant), new Clock(), new EfUnitOfWork(db));
        await tables.UpdateAsync(s.Customers.Id, new(null, (await tables.GetAsync(s.Customers.Id))!.Version, ApprovalEnabled: true));
        await approvals.TransitionAsync(s.Customers.Id, customer.Id, new("submit", parent.Version), "editor", false, default);
        var item = (await History(db, s.Tenant).ListDeletedAsync(s.Orders.Id, 1, 20, default)).Items.Single();
        Assert.False(item.Data.TryGetProperty("memo", out _)); // 刪除欄位時已從回收區資料一併移除
        var locked = await Assert.ThrowsAsync<ConflictException>(() => records.RestoreAsync(s.Orders.Id, order.Id, item.Version));
        Assert.Equal("approval_parent_locked", locked.Code);
        await approvals.TransitionAsync(s.Customers.Id, customer.Id, new("reject", parent.Version + 1, "退回"), "admin", true, default);

        var restored = await records.RestoreAsync(s.Orders.Id, order.Id, item.Version);
        Assert.False(restored.Data.TryGetProperty("memo", out _));
        Assert.Equal(20, restored.Data.GetProperty("subtotal").GetDecimal());
    }

    [Fact]
    public async Task Concurrent_restores_of_the_same_record_succeed_once()
    {
        await using var setupDb = Db(); var s = await Build(setupDb);
        var records = Records(setupDb, s.Tenant);
        var customer = await records.CreateAsync(s.Customers.Id, new(J(new { name = "甲公司" })));
        var order = await records.CreateAsync(s.Orders.Id, new(J(new { customer = customer.Id.ToString(), qty = 1, price = 1 })));
        await records.DeleteAsync(s.Orders.Id, order.Id, order.Version);
        var version = order.Version + 1;

        var attempts = Enumerable.Range(0, 3).Select(async _ =>
        {
            await using var db = Db();
            try { await Records(db, s.Tenant).RestoreAsync(s.Orders.Id, order.Id, version); return true; }
            catch (ConflictException) { return false; }
        }).ToArray();
        var results = await Task.WhenAll(attempts);
        Assert.Equal(1, results.Count(ok => ok));
        Assert.Equal(1, (await records.GetAsync(s.Customers.Id, customer.Id))!.Data.GetProperty("count").GetInt32());
        await using var check = Db();
        Assert.Single(await History(check, s.Tenant).ListAsync(s.Orders.Id, order.Id, default), e => e.Kind == "restored");
    }

    [Fact]
    public async Task Automation_creates_are_tagged_and_other_workspaces_cannot_read_history()
    {
        await using var db = Db(); var s = await Build(db);
        var rules = new AutomationManagement(new PostgresAutomationStore(db), new PostgresTableRepository(db), new Tenant(s.Tenant));
        await rules.SaveAsync(s.Customers.Id, null, new("新客戶自動開單", true, new("create", null, [], [],
            [new(s.Orders.Id, [new(s.OrderLink, "record"), new(s.Qty, "value", J(1))])])), default);
        var records = Records(db, s.Tenant);
        var customer = await records.CreateAsync(s.Customers.Id, new(J(new { name = "乙公司" })));
        var created = Assert.Single((await records.ListAsync(s.Orders.Id, new())).Items);
        var entry = Assert.Single(await History(db, s.Tenant).ListAsync(s.Orders.Id, created.Id, default));
        Assert.Equal(("created", "automation"), (entry.Kind, entry.Source));

        // 還原不觸發規則：刪掉客戶的訂單與客戶後還原客戶，不會再自動開單。
        await records.DeleteAsync(s.Orders.Id, created.Id, created.Version);
        var current = (await records.GetAsync(s.Customers.Id, customer.Id))!;
        await records.DeleteAsync(s.Customers.Id, customer.Id, current.Version);
        await records.RestoreAsync(s.Customers.Id, customer.Id, current.Version + 1);
        Assert.Equal(0, (await records.ListAsync(s.Orders.Id, new())).TotalCount);

        var other = await Seed(db);
        await Assert.ThrowsAsync<NotFoundException>(() => History(db, other).ListAsync(s.Orders.Id, created.Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => History(db, other).ListDeletedAsync(s.Orders.Id, 1, 20, default));
        await Assert.ThrowsAsync<NotFoundException>(() => Records(db, other).RestoreAsync(s.Orders.Id, created.Id, created.Version + 1));
        await Assert.ThrowsAsync<RequestValidationException>(() => History(db, s.Tenant).ListDeletedAsync(s.Orders.Id, 0, 20, default));
    }

    /// <summary>訂單（加總明細金額）← 子表格「項目」（IsDetail）← 子表格「備註」；另有一般關聯「出貨」連到訂單。</summary>
    [Fact]
    public async Task Deleting_a_parent_moves_its_sub_table_rows_to_the_bin_and_restoring_brings_them_back()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var history = History(db, tenant);
        var orders = await tables.CreateAsync(new("訂單", [AddFieldRequest.Text("no", "單號", true, 1)]));
        var items = await tables.CreateAsync(new("項目", [
            AddFieldRequest.Link("order", "訂單", true, 1, orders.Id, isDetail: true),
            AddFieldRequest.Number("amount", "金額", false, 1, NumberMode.Integer)]));
        var notes = await tables.CreateAsync(new("備註", [
            AddFieldRequest.Link("item", "項目", true, 1, items.Id, isDetail: true),
            AddFieldRequest.Text("text", "內容", false, 1)]));
        var link = items.Fields[0].Id;
        orders = await tables.AddFieldAsync(orders.Id, AddFieldRequest.Formula("total", "合計", orders.Version, null, link, items.Fields[1].Id));

        var order = await records.CreateAsync(orders.Id, new(J(new { no = "A-1" })));
        var other = await records.CreateAsync(orders.Id, new(J(new { no = "A-2" })));
        var first = await records.CreateAsync(items.Id, new(J(new { order = order.Id.ToString(), amount = 40 })));
        var earlier = await records.CreateAsync(items.Id, new(J(new { order = order.Id.ToString(), amount = 5 })));
        await records.CreateAsync(items.Id, new(J(new { order = other.Id.ToString(), amount = 7 })));
        var note = await records.CreateAsync(notes.Id, new(J(new { item = first.Id.ToString(), text = "急件" })));
        // 先單獨刪掉的一列不屬於之後那次刪除，還原上層時不會跟著回來。
        await records.DeleteAsync(items.Id, earlier.Id, (await records.GetAsync(items.Id, earlier.Id))!.Version);

        var current = (await records.GetAsync(orders.Id, order.Id))!;
        await records.DeleteAsync(orders.Id, order.Id, current.Version);
        Assert.Null(await records.GetAsync(orders.Id, order.Id));
        Assert.Null(await records.GetAsync(items.Id, first.Id));
        Assert.Null(await records.GetAsync(notes.Id, note.Id));
        Assert.Equal(2, (await history.ListDeletedAsync(items.Id, 1, 20, default)).TotalCount);
        Assert.Equal(7, (await records.GetAsync(orders.Id, other.Id))!.Data.GetProperty("total").GetInt32());

        var binItem = (await history.ListDeletedAsync(orders.Id, 1, 20, default)).Items.Single();
        var restored = await records.RestoreAsync(orders.Id, order.Id, binItem.Version);
        Assert.Equal(40, restored.Data.GetProperty("total").GetInt32());
        Assert.NotNull(await records.GetAsync(items.Id, first.Id));
        Assert.NotNull(await records.GetAsync(notes.Id, note.Id));
        Assert.Null(await records.GetAsync(items.Id, earlier.Id));
        Assert.Equal(1, (await history.ListDeletedAsync(items.Id, 1, 20, default)).TotalCount);
    }

    [Fact]
    public async Task A_plain_reference_to_a_sub_table_row_still_blocks_deleting_the_parent()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant); var records = Records(db, tenant);
        var orders = await tables.CreateAsync(new("訂單", [AddFieldRequest.Text("no", "單號", true, 1)]));
        var items = await tables.CreateAsync(new("項目", [AddFieldRequest.Link("order", "訂單", true, 1, orders.Id, isDetail: true)]));
        var shipments = await tables.CreateAsync(new("出貨", [AddFieldRequest.Link("item", "項目", false, 1, items.Id)]));
        var order = await records.CreateAsync(orders.Id, new(J(new { no = "A-1" })));
        var item = await records.CreateAsync(items.Id, new(J(new { order = order.Id.ToString() })));
        await records.CreateAsync(shipments.Id, new(J(new { item = item.Id.ToString() })));

        var current = (await records.GetAsync(orders.Id, order.Id))!;
        var blocked = await Assert.ThrowsAsync<ConflictException>(() => records.DeleteAsync(orders.Id, order.Id, current.Version));
        Assert.Equal("record_referenced", blocked.Code);
        Assert.Equal("出貨", blocked.Details["referencingTableName"]);
        Assert.NotNull(await records.GetAsync(orders.Id, order.Id));
        Assert.NotNull(await records.GetAsync(items.Id, item.Id));
    }
}
