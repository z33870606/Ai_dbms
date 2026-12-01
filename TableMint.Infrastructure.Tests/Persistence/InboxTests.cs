using System.Globalization;
using System.Text.Json;
using TableMint.Application.Errors;
using TableMint.Application.History;
using TableMint.Application.Inbox;
using TableMint.Application.Records;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>
/// 收件匣的完整情境（進銷存範本）：貼上客戶的 LINE 訊息 → 對到正確的訂單 → 歧義的「白紙」讓人選並存成規則 →
/// 確認後帳本與可出貨數量更新、修改紀錄連回原訊息 → 下一則類似訊息自動套用規則；別的客戶不受規則影響。
/// </summary>
public sealed class InboxTests
{
    internal static InboxManagement Inbox(AppDbContext db, Guid tenant)
    {
        var repository = new PostgresRecordRepository(db);
        var store = new PostgresInboxRepository(db);
        return new(store, new InboxCandidateSearch(repository, store, new Tenant(tenant)), new SimulatedInboxInterpreter(),
            Records(db, tenant), repository, new PostgresTableRepository(db), new Tenant(tenant), new Clock(), new EfUnitOfWork(db));
    }

    private static string Day(int fromToday) =>
        FormRules.Today(DateTimeOffset.UtcNow).AddDays(fromToday).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<(InboxManagement Inbox, InboxSettings Settings, RecordManagement Records, Func<string, Task<RecordView>> Product)> SetupAsync(AppDbContext db, Guid tenant)
    {
        await TemplateCenterTests.Center(db, tenant).ApplyAsync("inventory", new(Guid.NewGuid()), default);
        var inbox = Inbox(db, tenant);
        var settings = (await inbox.GetSettingsAsync(default))!;
        var records = Records(db, tenant);
        async Task<RecordView> Product(string name) =>
            (await records.ListAsync(settings.ItemTableId, new(PageSize: 100))).Items.Single(r => r.Data.GetProperty("product_name").GetString() == name);
        return (inbox, settings, records, Product);
    }

    [Fact]
    public async Task Pasted_message_is_matched_to_the_right_orders_confirmed_into_the_ledger_and_traceable()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var (inbox, settings, records, product) = await SetupAsync(db, tenant);
        Assert.Equal(5, settings.Samples!.Count);

        var a4 = await product("A4 影印紙（箱）");
        var b4 = await product("B4 影印紙（箱）");
        var pen = await product("原子筆（盒）");
        var a4Before = a4.Data.GetProperty("available").GetDecimal();
        var item = await inbox.SubmitAsync(new(settings.Samples[0].Source, settings.Samples[0].Text), default);

        var proposal = item.Proposal!;
        Assert.Equal("模擬 AI（規則）", proposal.Interpreter);
        Assert.Equal("晨光設計工作室", proposal.Party.Options.Single(o => o.Id == proposal.Party.Chosen).Label);
        Assert.Equal(["ignore", "add_line", "add_line", "add_line", "set_qty", "ignore", "ignore"], proposal.Actions.Select(a => a.Kind));

        // 「白紙」：A4 和 B4 都叫白紙，列出來讓人選，不猜。
        var paper = proposal.Actions[1];
        Assert.Null(paper.Item!.Chosen);
        Assert.Equal(new[] { a4.Id, b4.Id }.Order(), paper.Item.Options.Select(o => o.Id).Order());
        Assert.Equal(Day(1), paper.NewOrder!.Date);
        Assert.Equal("明天再幫我們送白紙 10 箱", paper.Evidence);
        Assert.Equal(pen.Id, proposal.Actions[2].Item!.Chosen);
        Assert.Equal(paper.NewOrder.Ref, proposal.Actions[2].NewOrder!.Ref);

        // 補送：加到這個客戶下一張還沒出貨的單，備註寫明是補送。
        var resupply = proposal.Actions[3];
        Assert.NotNull(resupply.Order!.Chosen);
        Assert.StartsWith("補送", resupply.Note);

        // 改單：對到還沒出貨、有原子筆的那張單（10 盒 → 5 盒）。
        var amend = proposal.Actions[4];
        Assert.NotNull(amend.Order!.Chosen);
        var known = amend.Known!.Single(k => k.OrderId == amend.Order.Chosen && k.ItemId == pen.Id);
        Assert.Equal((10m, 5m, false), (known.Quantity, amend.Quantity!.Value, amend.Delta));

        // 沒選白紙就不能寫；選了以後試寫，看得到可出貨數量的影響，資料不留下。
        var notReady = await inbox.PreviewAsync(item.Id, new(null), default);
        Assert.False(notReady.Ready);
        Assert.Equal((paper.Id, "inbox_choice_required"), (notReady.Issues.Single().ActionId, notReady.Issues.Single().Code));
        var choices = new InboxChoices(Actions: new Dictionary<string, InboxActionChoice> { [paper.Id] = new(Item: a4.Id, Remember: true) });
        var preview = await inbox.PreviewAsync(item.Id, new(choices), default);
        Assert.True(preview.Ready, string.Join("; ", preview.Issues.Select(i => i.Message)));
        var a4Impact = preview.Impacts.Single(i => i.RecordId == a4.Id);
        Assert.Equal((a4Before, a4Before - 10), (a4Impact.Before, a4Impact.After));
        Assert.Equal(a4Before, (await product("A4 影印紙（箱）")).Data.GetProperty("available").GetDecimal());
        Assert.Equal(["order_create", "line_create", "line_create", "line_create", "line_update"], preview.Changes.Select(c => c.Kind));

        var confirmed = await inbox.ConfirmAsync(item.Id, new(choices, item.Version), default);
        Assert.Equal(InboxStatuses.Confirmed, confirmed.Status);
        Assert.Equal(5, confirmed.Written!.Count);

        // 帳本：新訂單（明天、晨光、待出貨）兩個品項；原子筆那張改成 5 盒；A4 的可出貨少 10。
        var newOrderId = confirmed.Written.Single(w => w.Kind == "order_create").RecordId;
        var newOrder = (await records.GetAsync(settings.OrderTableId, newOrderId))!;
        Assert.Equal((Day(1), "pending", proposal.Party.Chosen!.Value.ToString("D")),
            (newOrder.Data.GetProperty("ship_date").GetString(), newOrder.Data.GetProperty("status").GetString(), newOrder.Data.GetProperty("customer_id").GetString()));
        var newLines = (await records.ListAsync(settings.LineTableId, new(PageSize: 10, FilterField: "shipment_id", FilterValue: newOrderId.ToString("D")))).Items;
        Assert.Equal(new[] { (a4.Id.ToString("D"), 10m), (pen.Id.ToString("D"), 2m) }.Order(),
            newLines.Select(l => (l.Data.GetProperty("product_id").GetString()!, l.Data.GetProperty("quantity").GetDecimal())).Order());
        var penLine = (await records.GetAsync(settings.LineTableId, known.LineId))!;
        Assert.Equal(5m, penLine.Data.GetProperty("quantity").GetDecimal());
        Assert.Equal(a4Before - 10, (await product("A4 影印紙（箱）")).Data.GetProperty("available").GetDecimal());
        var resupplied = (await records.GetAsync(settings.LineTableId, confirmed.Written.Single(w => w.ActionId == resupply.Id).RecordId))!;
        Assert.StartsWith("補送", resupplied.Data.GetProperty("note").GetString());

        // 修改紀錄：來源是收件匣，連回這則訊息。
        var history = await new PostgresRecordHistoryStore(db).ListAsync(tenant, settings.LineTableId, known.LineId, 10, default);
        Assert.Equal((ChangeSources.Inbox, $"inbox:{item.Id:D}"), (history[0].Source, history[0].SourceRef));

        // 規則：晨光說的「白紙」＝A4。下一則晨光的訊息直接套用；向陽說的白紙仍要人選。
        var rule = (await inbox.ListRulesAsync(default)).Single();
        Assert.Equal(("白紙", "A4 影印紙（箱）", "晨光設計工作室"), (rule.Term, rule.TargetLabel, rule.ScopeLabel));
        var again = await inbox.SubmitAsync(new(settings.Samples[1].Source, settings.Samples[1].Text), default);
        var applied = again.Proposal!.Actions.Single(a => a.Kind == "add_line");
        Assert.Equal((a4.Id, rule.Id, Day(2)), (applied.Item!.Chosen!.Value, applied.Item.RuleId!.Value, applied.NewOrder!.Date));
        var school = await inbox.SubmitAsync(new(settings.Samples[2].Source, settings.Samples[2].Text), default);
        Assert.Equal("向陽補習班", school.Proposal!.Party.Options.Single(o => o.Id == school.Proposal.Party.Chosen).Label);
        Assert.Null(school.Proposal.Actions.Single(a => a.Kind == "add_line").Item!.Chosen);

        // 說法規則頁：這條用過 1 次（晨光的第二則），最後一次是那則訊息的時間；近 7 天 1 項靠規則對上。
        var used = (await inbox.ListRulesAsync(default)).Single();
        Assert.Equal(1, used.Uses);
        Assert.InRange((used.LastUsedAt!.Value - again.CreatedAt).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1)); // PostgreSQL 存到微秒
        Assert.Equal(new InboxRulesSummary(1, 1), await inbox.RulesSummaryAsync(default));

        // 同一則不能確認兩次。
        Assert.Equal("inbox_item_resolved", (await Assert.ThrowsAsync<ConflictException>(() =>
            inbox.ConfirmAsync(item.Id, new(choices, confirmed.Version), default))).Code);

        // 刪除規則後，晨光的白紙又回到要人選。
        await inbox.DeleteRuleAsync(rule.Id, default);
        var reanalyzed = await inbox.AnalyzeAsync(again.Id, new(null, again.Version), default);
        Assert.Null(reanalyzed.Proposal!.Actions.Single(a => a.Kind == "add_line").Item!.Chosen);
    }

    [Fact]
    public async Task Cancel_and_greetings_and_changed_data_are_handled_without_guessing()
    {
        await using var db = Db();
        var tenant = await Seed(db);
        var (inbox, settings, records, product) = await SetupAsync(db, tenant);

        // 取消：對到綠野咖啡還沒出貨、有便利貼的那張單，確認後狀態改成已取消，便利貼的可出貨數量回來。
        var sticky = await product("便利貼");
        var cancel = await inbox.SubmitAsync(new(settings.Samples[3].Source, settings.Samples[3].Text), default);
        var action = cancel.Proposal!.Actions.Single(a => a.Kind == "cancel_order");
        Assert.NotNull(action.Order!.Chosen);
        var order = (await records.GetAsync(settings.OrderTableId, action.Order.Chosen!.Value))!;
        var done = await inbox.ConfirmAsync(cancel.Id, new(null, cancel.Version), default);
        Assert.Equal("cancelled", (await records.GetAsync(settings.OrderTableId, order.Id))!.Data.GetProperty("status").GetString());
        Assert.True((await product("便利貼")).Data.GetProperty("available").GetDecimal() > sticky.Data.GetProperty("available").GetDecimal());
        Assert.Equal(InboxStatuses.Confirmed, done.Status);

        // 只說取消某一項，但那張單還有別的品項：不自己決定取消整張，提問並要人選。
        var partial = await inbox.SubmitAsync(new("LINE 群組：向陽補習班", "白板筆先不用了"), default);
        var partialAction = partial.Proposal!.Actions.Single(a => a.Kind == "cancel_order");
        Assert.Null(partialAction.Order!.Chosen);
        Assert.Contains("B4 影印紙", partialAction.Question);

        // 問候：沒有要寫的，試寫說明可以標成不處理；不處理後從待處理清單消失。
        var hello = await inbox.SubmitAsync(new(settings.Samples[4].Source, settings.Samples[4].Text), default);
        Assert.All(hello.Proposal!.Actions, a => Assert.Equal("ignore", a.Kind));
        var nothing = await inbox.PreviewAsync(hello.Id, new(null), default);
        Assert.Equal((false, "inbox_nothing_to_write"), (nothing.Ready, nothing.Issues.Single().Code));
        await inbox.DismissAsync(hello.Id, new(hello.Version), default);
        Assert.DoesNotContain(await inbox.ListAsync(true, default), i => i.Id == hello.Id);

        // 分析之後那一項被別人改了：確認時擋下來，要求重新分析，不蓋掉別人的修改。
        var amend = await inbox.SubmitAsync(new("LINE 群組：晨光設計工作室", "原子筆改 3 盒"), default);
        var known = amend.Proposal!.Actions.Single().Known!.Single();
        var line = (await records.GetAsync(settings.LineTableId, known.LineId))!;
        await records.UpdateAsync(settings.LineTableId, line.Id, new(J(new { quantity = 7 }), line.Version));
        Assert.Equal("inbox_stale", (await Assert.ThrowsAsync<ConflictException>(() =>
            inbox.ConfirmAsync(amend.Id, new(null, amend.Version), default))).Code);
        Assert.Equal(7m, (await records.GetAsync(settings.LineTableId, line.Id))!.Data.GetProperty("quantity").GetDecimal());

        // 認不出客戶：先要人選客戶，選了重新分析才對得到訂單。
        var unknown = await inbox.SubmitAsync(new("", "原子筆改 4 盒"), default);
        Assert.Null(unknown.Proposal!.Party.Chosen);
        Assert.Equal("clarify", unknown.Proposal.Actions.Single().Kind);
        var studio = (await records.ListAsync(settings.PartyTableId, new(PageSize: 10))).Items.Single(r => r.Data.GetProperty("name").GetString() == "晨光設計工作室");
        var picked = await inbox.AnalyzeAsync(unknown.Id, new(studio.Id, unknown.Version), default);
        Assert.Equal("set_qty", picked.Proposal!.Actions.Single().Kind);
    }
}
