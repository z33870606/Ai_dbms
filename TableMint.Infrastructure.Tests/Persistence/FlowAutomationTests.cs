using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;
namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>流程設計器第一批：送審／核准／退回觸發、今天、跨表新增（含連到本筆）、失敗略過與交易回復。</summary>
public sealed class FlowAutomationTests
{
    private sealed record Setup(Guid Tenant, TableView Orders, TableView Shipments, Guid Kind, Guid Title, Guid ClosedOn, Guid Note,
        Guid ShipOrder, Guid ShipKind, Guid ShipTitle, Guid ShipDate, Guid ShipStatus, Guid ShipCount);

    private static RecordManagement Records(AppDbContext db, Guid tenant) =>
        new(new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new DynamicValidator(), new EfUnitOfWork(db), Engine(db));
    private static AutomationEngine Engine(AppDbContext db) =>
        new(new PostgresAutomationStore(db), new PostgresTableRepository(db), new PostgresRecordRepository(db), new Clock());
    private static ApprovalManagement Approvals(AppDbContext db, Guid tenant) =>
        new(new PostgresApprovalRepository(db), new PostgresRecordRepository(db), new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new EfUnitOfWork(db), Engine(db));
    private static AutomationManagement Rules(AppDbContext db, Guid tenant) => new(new PostgresAutomationStore(db), new PostgresTableRepository(db), new Tenant(tenant));
    private static string Today => FormRules.Today(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd");

    private static async Task<Setup> Build(AppDbContext db)
    {
        var tenant = await Seed(db); var tables = Tables(db, tenant);
        var orders = await tables.CreateAsync(new("工單", [
            AddFieldRequest.SingleSelect("kind", "類型", false, 1, [new("repair", "維修", true), new("check", "檢查", true)]),
            AddFieldRequest.Text("title", "標題", false, 1), AddFieldRequest.Date("closed", "結案日期", false, 1), AddFieldRequest.Text("note", "備註", false, 1)]));
        var shipments = await tables.CreateAsync(new("出貨紀錄", [
            AddFieldRequest.Link("order", "工單", false, 1, orders.Id),
            AddFieldRequest.SingleSelect("kind", "類型", false, 1, [new("a", "檢查", true), new("b", "維修", true)]),
            AddFieldRequest.Text("title", "品項", true, 1), AddFieldRequest.Date("date", "出貨日", false, 1), AddFieldRequest.Text("status", "狀態", false, 1)]));
        var link = shipments.Fields[0].Id;
        orders = await tables.UpdateAsync(orders.Id, new(null, orders.Version, ApprovalEnabled: true));
        orders = await tables.AddFieldAsync(orders.Id, AddFieldRequest.Formula("ships", "出貨筆數", orders.Version, null, link, link));
        return new(tenant, orders, shipments, orders.Fields[0].Id, orders.Fields[1].Id, orders.Fields[2].Id, orders.Fields[3].Id,
            link, shipments.Fields[1].Id, shipments.Fields[2].Id, shipments.Fields[3].Id, shipments.Fields[4].Id, orders.Fields[4].Id);
    }

    private static AutomationCreate Ship(Setup s, params AutomationMapping[] extra) => new(s.Shipments.Id, [
        new(s.ShipOrder, "record"), new(s.ShipKind, "field", SourceFieldId: s.Kind), new(s.ShipTitle, "field", SourceFieldId: s.Title),
        new(s.ShipDate, "today"), .. extra]);

    [Fact]
    public async Task Approve_rule_sets_today_and_creates_linked_record_in_the_same_transaction()
    {
        await using var db = Db(); var s = await Build(db);
        var rules = Rules(db, s.Tenant);
        await rules.SaveAsync(s.Orders.Id, null, new("核准後出貨", true, new("approve", null, [new(s.Kind, "eq", J("repair"))],
            [new(s.ClosedOn, default, "today")], [Ship(s, new AutomationMapping(s.ShipStatus, "value", J("待出貨")))])), default);
        // 目標表自己的新增規則不能被連鎖觸發。
        await rules.SaveAsync(s.Shipments.Id, null, new("不該執行", true, new("create", null, [], [new(s.ShipStatus, J("連鎖"))])), default);
        var records = Records(db, s.Tenant); var approvals = Approvals(db, s.Tenant);
        var order = await records.CreateAsync(s.Orders.Id, new(J(new { kind = "repair", title = "壓縮機" })));
        await approvals.TransitionAsync(s.Orders.Id, order.Id, new("submit", order.Version), "editor", false, default);
        Assert.Empty(await Shipped(records, s));
        var approval = await approvals.TransitionAsync(s.Orders.Id, order.Id, new("approve", order.Version + 1), "admin", true, default);
        Assert.Equal("approved", approval.State);

        var after = (await records.GetAsync(s.Orders.Id, order.Id))!;
        Assert.Equal(Today, after.Data.GetProperty("closed").GetString());
        Assert.Equal(1, after.Data.GetProperty("ships").GetInt32()); // 母表計數回寫到已核准的本筆
        Assert.Equal("approved", after.Approval!.State);
        var ship = Assert.Single(await Shipped(records, s));
        Assert.Equal(order.Id.ToString(), ship.Data.GetProperty("order").GetString());
        Assert.Equal("b", ship.Data.GetProperty("kind").GetString()); // 依選項名稱「維修」對應
        Assert.Equal("壓縮機", ship.Data.GetProperty("title").GetString());
        Assert.Equal(Today, ship.Data.GetProperty("date").GetString());
        Assert.Equal("待出貨", ship.Data.GetProperty("status").GetString());
        Assert.Equal("success", Assert.Single(await new PostgresAutomationStore(db).LogsAsync(s.Tenant, s.Orders.Id, default)).Outcome);
        Assert.Empty(await new PostgresAutomationStore(db).LogsAsync(s.Tenant, s.Shipments.Id, default));
        // 核准後鎖定恢復：本筆與連到它的新資料都不能再改。
        await Assert.ThrowsAsync<ConflictException>(() => records.UpdateAsync(s.Orders.Id, order.Id, new(J(new { note = "x" }), after.Version)));
        await Assert.ThrowsAsync<ConflictException>(() => records.UpdateAsync(s.Shipments.Id, ship.Id, new(J(new { status = "x" }), ship.Version)));
    }

    [Fact]
    public async Task Submit_and_reject_triggers_run_only_on_their_transition_and_conditions()
    {
        await using var db = Db(); var s = await Build(db);
        var rules = Rules(db, s.Tenant);
        await rules.SaveAsync(s.Orders.Id, null, new("送審註記", true, new("submit", null, [new(s.Kind, "eq", J("repair"))], [new(s.Note, J("已送審"))])), default);
        await rules.SaveAsync(s.Orders.Id, null, new("退回註記", true, new("reject", null, [], [new(s.Note, J("請補件"))])), default);
        var records = Records(db, s.Tenant); var approvals = Approvals(db, s.Tenant);
        var check = await records.CreateAsync(s.Orders.Id, new(J(new { kind = "check" })));
        await approvals.TransitionAsync(s.Orders.Id, check.Id, new("submit", check.Version), "editor", false, default);
        Assert.False((await records.GetAsync(s.Orders.Id, check.Id))!.Data.TryGetProperty("note", out _));
        var repair = await records.CreateAsync(s.Orders.Id, new(J(new { kind = "repair" })));
        await approvals.TransitionAsync(s.Orders.Id, repair.Id, new("submit", repair.Version), "editor", false, default);
        var submitted = (await records.GetAsync(s.Orders.Id, repair.Id))!;
        Assert.Equal("已送審", submitted.Data.GetProperty("note").GetString());
        Assert.Equal(repair.Version + 2, submitted.Version); // 狀態 +1、規則改值 +1
        await approvals.TransitionAsync(s.Orders.Id, repair.Id, new("reject", submitted.Version, "缺照片"), "admin", true, default);
        var rejected = (await records.GetAsync(s.Orders.Id, repair.Id))!;
        Assert.Equal("請補件", rejected.Data.GetProperty("note").GetString());
        Assert.Equal("rejected", rejected.Approval!.State);
        // 退回後可再編輯，一般修改不觸發簽核規則。
        await records.UpdateAsync(s.Orders.Id, repair.Id, new(J(new { note = "補好了" }), rejected.Version));
        Assert.Equal(3, (await new PostgresAutomationStore(db).LogsAsync(s.Tenant, s.Orders.Id, default)).Count);
    }

    [Fact]
    public async Task Failing_rule_is_skipped_and_logged_while_the_approval_still_succeeds()
    {
        await using var db = Db(); var s = await Build(db);
        // 品項必填但來源標題空白 → 這條規則失敗，連同同筆動作一起略過。
        await Rules(db, s.Tenant).SaveAsync(s.Orders.Id, null, new("缺品項", true, new("approve", null, [], [new(s.Note, J("不該寫入"))], [Ship(s)])), default);
        var records = Records(db, s.Tenant); var approvals = Approvals(db, s.Tenant);
        var order = await records.CreateAsync(s.Orders.Id, new(J(new { kind = "repair" })));
        await approvals.TransitionAsync(s.Orders.Id, order.Id, new("submit", order.Version), "editor", false, default);
        var approval = await approvals.TransitionAsync(s.Orders.Id, order.Id, new("approve", order.Version + 1), "admin", true, default);
        Assert.Equal("approved", approval.State);
        var after = (await records.GetAsync(s.Orders.Id, order.Id))!;
        Assert.False(after.Data.TryGetProperty("note", out _));
        Assert.Equal(order.Version + 2, after.Version);
        Assert.Empty(await Shipped(records, s));
        var log = Assert.Single(await new PostgresAutomationStore(db).LogsAsync(s.Tenant, s.Orders.Id, default));
        Assert.Equal("error", log.Outcome); Assert.Contains("出貨紀錄", log.Error);
    }

    [Fact]
    public async Task Creating_under_a_locked_parent_or_unmatched_option_is_a_rule_error_not_a_failed_save()
    {
        await using var db = Db(); var s = await Build(db);
        var tables = Tables(db, s.Tenant);
        var notes = await tables.CreateAsync(new("聯絡紀錄", [AddFieldRequest.Link("order", "工單", false, 1, s.Orders.Id), AddFieldRequest.Text("text", "內容", false, 1)]));
        var records = Records(db, s.Tenant); var approvals = Approvals(db, s.Tenant);
        var locked = await records.CreateAsync(s.Orders.Id, new(J(new { title = "已送審" })));
        await approvals.TransitionAsync(s.Orders.Id, locked.Id, new("submit", locked.Version), "editor", false, default);
        // 新資料固定連到一筆待審工單 → 新增會被簽核鎖擋下，但使用者這次的修改照常成功。
        await Rules(db, s.Tenant).SaveAsync(s.Orders.Id, null, new("連鎖定", true, new("update", s.Title, [], [],
            [new(notes.Id, [new(notes.Fields[0].Id, "value", J(locked.Id.ToString())), new(notes.Fields[1].Id, "value", J("改標題"))])])), default);
        var child = await records.CreateAsync(s.Orders.Id, new(J(new { title = "子" })));
        var updated = await records.UpdateAsync(s.Orders.Id, child.Id, new(J(new { title = "子2" }), child.Version));
        Assert.Equal("子2", updated.Data.GetProperty("title").GetString());
        Assert.Equal(0, (await records.ListAsync(notes.Id, new())).TotalCount);
        var log = Assert.Single(await new PostgresAutomationStore(db).LogsAsync(s.Tenant, s.Orders.Id, default));
        Assert.Equal("error", log.Outcome);

        // 單選依名稱找不到對應選項 → 規則錯誤。
        var other = await tables.CreateAsync(new("其他", [AddFieldRequest.SingleSelect("k", "類型", false, 1, [new("x", "保養", true)])]));
        await Rules(db, s.Tenant).SaveAsync(s.Orders.Id, null, new("選項", true, new("create", null, [], [], [new(other.Id, [new(other.Fields[0].Id, "field", SourceFieldId: s.Kind)])])), default);
        await records.CreateAsync(s.Orders.Id, new(J(new { kind = "repair" })));
        Assert.Equal(0, (await records.ListAsync(other.Id, new())).TotalCount);
        Assert.Contains(await new PostgresAutomationStore(db).LogsAsync(s.Tenant, s.Orders.Id, default), l => l.Outcome == "error" && l.Error!.Contains("維修"));
    }

    [Fact]
    public async Task Create_trigger_links_new_record_and_batch_failure_rolls_back_created_records()
    {
        await using var db = Db(); var s = await Build(db);
        await Rules(db, s.Tenant).SaveAsync(s.Orders.Id, null, new("建單即出貨", true, new("create", null, [], [], [Ship(s)])), default);
        var records = Records(db, s.Tenant);
        var order = await records.CreateAsync(s.Orders.Id, new(J(new { kind = "check", title = "濾網" })));
        Assert.Equal(1, order.Data.GetProperty("ships").GetInt32()); // 回傳的是重新讀取後的本筆
        var ship = Assert.Single(await Shipped(records, s));
        Assert.Equal(order.Id.ToString(), ship.Data.GetProperty("order").GetString());
        Assert.Equal("a", ship.Data.GetProperty("kind").GetString());
        // 回傳版本正確：可直接再修改。
        var edited = await records.UpdateAsync(s.Orders.Id, order.Id, new(J(new { note = "ok" }), order.Version));

        // 批次中第二列寫入時撞到簽核鎖 → 第一列與它建立的出貨紀錄都回復。
        await Approvals(db, s.Tenant).TransitionAsync(s.Orders.Id, order.Id, new("submit", edited.Version), "editor", false, default);
        await Assert.ThrowsAsync<ConflictException>(() => records.BatchAsync(s.Orders.Id, new([
            new(null, null, J(new { title = "批次" })), new(order.Id, edited.Version + 1, J(new { note = "鎖定中" }))])));
        Assert.Single(await Shipped(records, s));
        Assert.Equal(1, (await records.ListAsync(s.Orders.Id, new())).TotalCount);
    }

    [Fact]
    public async Task Saving_rules_rejects_invalid_triggers_targets_and_mappings()
    {
        await using var db = Db(); var s = await Build(db);
        var rules = Rules(db, s.Tenant);
        async Task Rejects(AutomationDefinition definition) =>
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                try { await rules.SaveAsync(s.Orders.Id, null, new("bad", true, definition), default); }
                catch (Exception e) when (e is RequestValidationException or RecordValidationException) { throw; }
                catch (Exception e) { throw new Xunit.Sdk.XunitException($"Unexpected {e.GetType().Name}: {e.Message}"); }
            });
        await Rejects(new("approve", s.Title, [], [new(s.Note, J("x"))]));                       // 簽核觸發不能指定欄位
        await Rejects(new("closed", null, [], [new(s.Note, J("x"))]));                           // 不支援的觸發
        await Rejects(new("approve", null, [], [], []));                                         // 沒有任何動作
        await Rejects(new("approve", null, [], [new(s.Note, default, "today")]));                // 今天只能設日期欄
        await Rejects(new("approve", null, [], [], [new(s.Orders.Id, [new(s.Note, "value", J("x"))])])); // 不能新增到本表
        await Rejects(new("approve", null, [], [], [new(Guid.NewGuid(), [new(s.ShipTitle, "value", J("x"))])])); // 目標表不存在
        await Rejects(new("approve", null, [], [], [new(s.Shipments.Id, [new(s.ShipTitle, "value", J("x")), new(s.ShipTitle, "today")])])); // 重複欄位
        await Rejects(new("approve", null, [], [], [new(s.Shipments.Id, [new(s.ShipTitle, "today")])]));      // 今天給文字欄
        await Rejects(new("approve", null, [], [], [new(s.Shipments.Id, [new(s.ShipTitle, "record")])]));     // 連到本筆需要連結欄
        await Rejects(new("approve", null, [], [], [new(s.Shipments.Id, [new(s.ShipDate, "field", SourceFieldId: s.Title)])])); // 文字→日期
        await Rejects(new("approve", null, [], [], [new(s.Shipments.Id, [new(s.ShipTitle, "field", SourceFieldId: s.ShipCount)])])); // 公式→文字
        await Rejects(new("approve", null, [], [], [new(s.Shipments.Id, [new(s.ShipKind, "value", J("nope"))])])); // 不存在的選項
        await Rejects(new("approve", null, [], [], [new(s.Shipments.Id, [])]));                                // 沒有欄位
        await Rejects(new("approve", null, [], [], [Ship(s), Ship(s), Ship(s), Ship(s)]));                     // 超過 3 個新增
        // 另一工作區的表不可當目標。
        var foreignTenant = await Seed(db);
        var foreign = await Tables(db, foreignTenant).CreateAsync(new("外部", [AddFieldRequest.Text("t", "T", false, 1)]));
        await Rejects(new("approve", null, [], [], [new(foreign.Id, [new(foreign.Fields[0].Id, "value", J("x"))])]));
        Assert.Empty(await new PostgresAutomationStore(db).ListAsync(s.Tenant, s.Orders.Id, default));
        // 合法：選項→文字、公式→數字之外的一般組合可存，舊格式（沒有 Creates、Source）仍可讀寫。
        var ok = await rules.SaveAsync(s.Orders.Id, null, new("ok", true, new("approve", null, [], [new(s.ClosedOn, default, "today")], [Ship(s)])), default);
        var listed = Assert.Single(await new PostgresAutomationStore(db).ListAsync(s.Tenant, s.Orders.Id, default));
        Assert.Equal("today", listed.Definition.Actions![0].Source);
        Assert.Equal(4, listed.Definition.Creates![0].Values!.Count);
        await Assert.ThrowsAsync<ConflictException>(() => rules.SaveAsync(s.Orders.Id, ok.Id, new("ok", false, ok.Definition, ok.Version + 5), default));
    }

    [Fact]
    public async Task Concurrent_approvals_create_the_linked_record_only_once()
    {
        await using var db = Db(); var s = await Build(db);
        await Rules(db, s.Tenant).SaveAsync(s.Orders.Id, null, new("核准出貨", true, new("approve", null, [], [], [Ship(s)])), default);
        var records = Records(db, s.Tenant);
        var order = await records.CreateAsync(s.Orders.Id, new(J(new { kind = "repair", title = "馬達" })));
        await Approvals(db, s.Tenant).TransitionAsync(s.Orders.Id, order.Id, new("submit", order.Version), "editor", false, default);
        async Task<bool> Approve()
        {
            await using var own = Db();
            try { await Approvals(own, s.Tenant).TransitionAsync(s.Orders.Id, order.Id, new("approve", order.Version + 1), "admin", true, default); return true; }
            catch (ConflictException) { return false; }
        }
        var results = await Task.WhenAll(Approve(), Approve(), Approve());
        Assert.Equal(1, results.Count(ok => ok));
        Assert.Single(await Shipped(records, s));
        Assert.Single(await new PostgresAutomationStore(db).LogsAsync(s.Tenant, s.Orders.Id, default));
    }

    private static async Task<IReadOnlyList<RecordView>> Shipped(RecordManagement records, Setup s) =>
        (await records.ListAsync(s.Shipments.Id, new())).Items;
}
