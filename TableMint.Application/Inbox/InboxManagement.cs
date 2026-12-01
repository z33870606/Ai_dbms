using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.History;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Application.Inbox;

/// <summary>
/// 收件匣：員工照原本的方式貼上訊息，系統整理成「對既有紀錄的變更提案」，人確認後才寫入帳本。
/// <list type="bullet">
/// <item>理解與判斷交給 <see cref="IInboxInterpreter"/>（只看訊息與少量候選），候選由 <see cref="InboxCandidateSearch"/> 找。</item>
/// <item>試寫：在交易裡照確認時的同一條路徑（<see cref="RecordManagement.BatchAsync"/>：驗證、版本、計算）真的寫一次，讀出影響後整筆回復。</item>
/// <item>確認：同一條路徑寫入、同一個交易裡把這則標成已處理與存規則；修改紀錄的來源記成「收件匣」並連回這則訊息。</item>
/// </list>
/// 誰能貼上、確認由 API 授權決定（可編輯以上），與一般寫入相同。
/// </summary>
public sealed partial class InboxManagement(
    IInboxRepository inbox,
    InboxCandidateSearch search,
    IInboxInterpreter interpreter,
    RecordManagement records,
    IRecordRepository repository,
    ITableRepository tables,
    ITenantContext tenant,
    IClock clock,
    IUnitOfWork transaction)
{
    public const int MaxTextLength = 4000;
    public const int MaxSourceLength = 100;
    public const int MaxTermLength = 50;

    // ---- 設定 ----

    public async Task<InboxSettings?> GetSettingsAsync(CancellationToken token)
    {
        var settings = await inbox.GetSettingsAsync(tenant.TenantId, token);
        if (settings is null) return null;
        // 設定指到的表被刪掉時視為沒有設定，收件匣不出現。
        foreach (var id in new[] { settings.PartyTableId, settings.OrderTableId, settings.LineTableId, settings.ItemTableId })
            if (await tables.GetAsync(tenant.TenantId, id, token) is not { DeletedAt: null }) return null;
        return settings;
    }

    public async Task<InboxSettings> SaveSettingsAsync(InboxSettings settings, CancellationToken token)
    {
        var party = await TableAsync(settings.PartyTableId, token);
        var order = await TableAsync(settings.OrderTableId, token);
        var line = await TableAsync(settings.LineTableId, token);
        var item = await TableAsync(settings.ItemTableId, token);
        Require(party, settings.PartyNameField, FieldType.Text);
        Require(order, settings.OrderPartyField, FieldType.Link, party.Id);
        Require(order, settings.OrderNoField, FieldType.Text);
        Require(order, settings.OrderDateField, FieldType.Date);
        var status = Require(order, settings.OrderStatusField, FieldType.SingleSelect);
        if (!status.SelectOptions.Any(option => option.Value == settings.OpenStatus) ||
            (settings.CancelStatus is { } cancel && !status.SelectOptions.Any(option => option.Value == cancel)))
            throw new RequestValidationException("inbox_settings_invalid", "訂單狀態欄沒有設定的選項。");
        Require(line, settings.LineOrderField, FieldType.Link, order.Id);
        Require(line, settings.LineItemField, FieldType.Link, item.Id);
        Require(line, settings.LineQtyField, FieldType.Number);
        if (settings.LineNoteField is { } note) Require(line, note, FieldType.Text);
        Require(item, settings.ItemNameField, FieldType.Text);
        if (settings.ItemAliasField is { } alias) Require(item, alias, FieldType.Text);
        if (settings.ItemStockField is { } stock && !item.Fields.Any(field => field.FieldKey == stock && field.IsActive))
            throw new RequestValidationException("inbox_settings_invalid", $"找不到欄位 {stock}。");
        await inbox.SaveSettingsAsync(tenant.TenantId, settings, token);
        return settings;
    }

    private async Task<Table> TableAsync(Guid id, CancellationToken token) =>
        await tables.GetAsync(tenant.TenantId, id, token) is { DeletedAt: null } table
            ? table
            : throw new RequestValidationException("inbox_settings_invalid", "設定指到的資料表不存在。");

    private static FieldDefinition Require(Table table, string key, FieldType type, Guid? linked = null)
    {
        var field = table.Fields.FirstOrDefault(candidate => candidate.FieldKey == key && candidate.IsActive);
        if (field is null || field.Type != type || (linked is Guid target && field.LinkedTableId != target))
            throw new RequestValidationException("inbox_settings_invalid", $"「{table.Name}」的欄位 {key} 不存在或類型不對。");
        return field;
    }

    private async Task<InboxSettings> RequireSettingsAsync(CancellationToken token) =>
        await GetSettingsAsync(token) ?? throw new NotFoundException("inbox_not_configured", "這個工作區還沒有設定收件匣。");

    // ---- 收件匣項目 ----

    public async Task<IReadOnlyList<InboxItem>> ListAsync(bool pendingOnly, CancellationToken token) =>
        await inbox.ListItemsAsync(tenant.TenantId, pendingOnly, 100, token);

    public async Task<InboxItem> GetAsync(Guid id, CancellationToken token) =>
        await inbox.GetItemAsync(tenant.TenantId, id, token) ?? throw new NotFoundException("inbox_item_not_found", "找不到這則訊息。");

    public async Task<InboxItem> SubmitAsync(SubmitInboxRequest request, CancellationToken token)
    {
        var text = request.Text?.Trim() ?? "";
        var source = request.Source?.Trim() ?? "";
        if (text.Length == 0) throw new RequestValidationException("inbox_text_required", "請貼上訊息內容。");
        if (text.Length > MaxTextLength) throw new RequestValidationException("inbox_text_too_long", $"訊息最多 {MaxTextLength} 字。");
        if (source.Length > MaxSourceLength) throw new RequestValidationException("inbox_source_too_long", $"來源最多 {MaxSourceLength} 字。");
        var settings = await RequireSettingsAsync(token);
        var proposal = await AnalyzeCoreAsync(settings, source, text, null, token);
        var item = new InboxItem(Guid.NewGuid(), tenant.TenantId, source, text, InboxStatuses.Pending, proposal,
            clock.UtcNow, Actor(), null, null, 1);
        await inbox.AddItemAsync(item, token);
        return item;
    }

    /// <summary>重新分析（資料變了、存了新規則，或人選定了往來對象）。</summary>
    public async Task<InboxItem> AnalyzeAsync(Guid id, AnalyzeInboxRequest request, CancellationToken token)
    {
        var item = await PendingAsync(id, request.ExpectedVersion, token);
        var settings = await RequireSettingsAsync(token);
        var proposal = await AnalyzeCoreAsync(settings, item.Source, item.Text, request.Party, token);
        var updated = item with { Proposal = proposal, Version = item.Version + 1 };
        await inbox.UpdateItemAsync(updated, token);
        return updated;
    }

    public async Task<InboxItem> DismissAsync(Guid id, DismissInboxRequest request, CancellationToken token)
    {
        var item = await PendingAsync(id, request.ExpectedVersion, token);
        var updated = item with { Status = InboxStatuses.Dismissed, ResolvedAt = clock.UtcNow, ResolvedBy = Actor(), Version = item.Version + 1 };
        await inbox.UpdateItemAsync(updated, token);
        return updated;
    }

    private async Task<InboxItem> PendingAsync(Guid id, int expectedVersion, CancellationToken token)
    {
        var item = await GetAsync(id, token);
        if (item.Status != InboxStatuses.Pending)
            throw new ConflictException("inbox_item_resolved", "這則訊息已經處理過了。");
        if (item.Version != expectedVersion)
            throw new ConflictException("inbox_item_changed", "這則訊息剛被別人處理或重新分析，請重新整理。");
        return item;
    }

    private async Task<InboxProposal> AnalyzeCoreAsync(InboxSettings settings, string source, string text, Guid? party, CancellationToken token)
    {
        var message = new InboxMessage(source, text, FormRules.Today(clock.UtcNow));
        var understanding = await interpreter.UnderstandAsync(message, token);
        var candidates = await search.FindAsync(settings, message, understanding, party, token);
        var decision = await interpreter.DecideAsync(message, understanding, candidates, token);
        return new InboxProposal(interpreter.Name, decision.Party, decision.PartyTerm, decision.Actions, clock.UtcNow);
    }

    // ---- 試寫與確認 ----

    /// <summary>照人的選擇組成寫入，在交易裡真的寫一次（同一條驗證、版本、計算），讀出影響後整筆回復。</summary>
    public async Task<InboxPreview> PreviewAsync(Guid id, PreviewInboxRequest request, CancellationToken token)
    {
        var item = await GetAsync(id, token);
        if (item.Status != InboxStatuses.Pending) throw new ConflictException("inbox_item_resolved", "這則訊息已經處理過了。");
        var settings = await RequireSettingsAsync(token);
        var plan = await PlanAsync(settings, item, request.Choices ?? new InboxChoices(), token);
        if (plan.Issues.Count > 0 || plan.Writes.Count == 0)
            return new InboxPreview(false, plan.Changes(), [], plan.Issues.Count > 0 ? plan.Issues
                : [new InboxIssue(null, "inbox_nothing_to_write", "這則訊息沒有要寫入的內容，可以標成不處理。")]);
        try
        {
            await transaction.ExecuteAsync<bool>(async cancellation =>
            {
                using var source = ChangeAmbient.Use(ChangeSources.Inbox, Reference(item.Id));
                var (_, impacts) = await WriteAsync(settings, plan, cancellation);
                throw new TrialRollback(impacts);
            }, token);
        }
        catch (TrialRollback rollback)
        {
            return new InboxPreview(true, plan.Changes(), rollback.Impacts, []);
        }
        catch (InboxWriteRejected rejected)
        {
            return new InboxPreview(false, plan.Changes(), [], rejected.Issues);
        }
        throw new InvalidOperationException("Trial write did not roll back.");
    }

    public async Task<InboxItem> ConfirmAsync(Guid id, ConfirmInboxRequest request, CancellationToken token)
    {
        var settings = await RequireSettingsAsync(token);
        try
        {
            return await transaction.ExecuteAsync(async cancellation =>
            {
                await repository.LockWorkspaceWritesAsync(tenant.TenantId, cancellation);
                var item = await PendingAsync(id, request.ExpectedVersion, cancellation);
                var plan = await PlanAsync(settings, item, request.Choices ?? new InboxChoices(), cancellation);
                if (plan.Issues.Count > 0) throw new InboxWriteRejected(plan.Issues);
                if (plan.Writes.Count == 0)
                    throw new RequestValidationException("inbox_nothing_to_write", "這則訊息沒有要寫入的內容，可以標成不處理。");

                using var source = ChangeAmbient.Use(ChangeSources.Inbox, Reference(item.Id));
                var (written, _) = await WriteAsync(settings, plan, cancellation);
                foreach (var remember in plan.Remember)
                    await SaveRuleAsync(remember.Term, settings.ItemTableId, remember.Item, settings.PartyTableId, plan.Party, item.Id, cancellation);
                var updated = item with
                {
                    Status = InboxStatuses.Confirmed, ResolvedAt = clock.UtcNow, ResolvedBy = Actor(),
                    Version = item.Version + 1, Written = written,
                };
                await inbox.UpdateItemAsync(updated, cancellation);
                return updated;
            }, token);
        }
        catch (InboxWriteRejected rejected)
        {
            var first = rejected.Issues[0];
            throw new ConflictException(first.Code == "inbox_stale" ? "inbox_stale" : "inbox_not_ready", first.Message,
                new Dictionary<string, object?> { ["issues"] = rejected.Issues });
        }
    }

    private static string Reference(Guid id) => $"inbox:{id:D}";

    private sealed class TrialRollback(IReadOnlyList<InboxImpact> impacts) : Exception("Trial write rolled back.")
    {
        public IReadOnlyList<InboxImpact> Impacts { get; } = impacts;
    }

    private sealed class InboxWriteRejected(IReadOnlyList<InboxIssue> issues) : Exception(issues[0].Message)
    {
        public IReadOnlyList<InboxIssue> Issues { get; } = issues;
    }

    private sealed record PlannedWrite(
        string? ActionId,
        string Kind,
        Guid TableId,
        Guid? RecordId,
        int? Version,
        Dictionary<string, object?> Data,
        string? NewOrderRef,
        string Label,
        List<InboxFieldChange> Fields);

    private sealed class Plan(Guid party, string tableOrder, string tableLine)
    {
        public Guid Party { get; } = party;
        public List<PlannedWrite> Writes { get; } = [];
        public List<InboxIssue> Issues { get; } = [];
        public List<(string Term, Guid Item)> Remember { get; } = [];
        public HashSet<Guid> AffectedItems { get; } = [];
        public string OrderTable { get; } = tableOrder;
        public string LineTable { get; } = tableLine;

        public IReadOnlyList<InboxPlannedChange> Changes() => Writes.Select(write => new InboxPlannedChange(
            write.ActionId, write.Kind, write.TableId, write.Kind.StartsWith("order", StringComparison.Ordinal) ? OrderTable : LineTable,
            write.RecordId, write.Label, write.Fields)).ToArray();
    }

    private async Task<Plan> PlanAsync(InboxSettings settings, InboxItem item, InboxChoices choices, CancellationToken token)
    {
        var proposal = item.Proposal ?? throw new ConflictException("inbox_stale", "這則訊息還沒分析，請重新分析。");
        var orderTable = await TableAsync(settings.OrderTableId, token);
        var lineTable = await TableAsync(settings.LineTableId, token);
        var plan = new Plan(proposal.Party.Chosen ?? Guid.Empty, orderTable.Name, lineTable.Name);
        if (proposal.Party.Chosen is null)
        {
            plan.Issues.Add(new InboxIssue(null, "inbox_party_required", "先選這則訊息是哪個客戶的，再重新分析。"));
            return plan;
        }

        string F(Table table, string key) => table.Fields.FirstOrDefault(field => field.FieldKey == key)?.Label ?? key;
        var statusField = orderTable.Fields.First(field => field.FieldKey == settings.OrderStatusField);
        string StatusLabel(string? value) => statusField.SelectOptions.FirstOrDefault(option => option.Value == value)?.Label ?? value ?? "";
        string Qty(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        var itemLabels = new Dictionary<Guid, string>();
        async Task<string> ItemLabelAsync(Guid id)
        {
            if (itemLabels.TryGetValue(id, out var cached)) return cached;
            var record = await repository.GetAsync(tenant.TenantId, settings.ItemTableId, id, token);
            return itemLabels[id] = record is { DeletedAt: null } ? InboxCandidateSearch.Text(record.Data, settings.ItemNameField) ?? "（沒有名稱）" : "（已刪除）";
        }

        var newOrders = new Dictionary<string, (string Date, string No)>(StringComparer.Ordinal);
        string? nextNo = null;
        var choiceMap = choices.Actions ?? new Dictionary<string, InboxActionChoice>();
        foreach (var action in proposal.Actions)
        {
            var choice = choiceMap.TryGetValue(action.Id, out var picked) ? picked : new InboxActionChoice();
            if (choice.Skip || action.Kind is InboxActionKinds.Ignore or InboxActionKinds.Clarify) continue;
            void Issue(string code, string message) => plan.Issues.Add(new InboxIssue(action.Id, code, message));

            Guid? Pick(InboxSlot? slot, Guid? chosen, string what)
            {
                if (slot is null) return null;
                var value = chosen ?? slot.Chosen;
                if (value is null) { Issue("inbox_choice_required", $"請選{what}。"); return null; }
                if (!slot.Options.Any(option => option.Id == value)) { Issue("inbox_choice_invalid", $"選的{what}不在候選裡。"); return null; }
                return value;
            }

            switch (action.Kind)
            {
                case InboxActionKinds.AddLine:
                {
                    var itemId = Pick(action.Item, choice.Item, "品項");
                    var quantity = choice.Quantity ?? action.Quantity;
                    if (quantity is not > 0) Issue("inbox_quantity_invalid", "數量要大於 0。");
                    Guid? orderId = null;
                    string orderLabel;
                    if (action.Order is not null)
                    {
                        orderId = Pick(action.Order, choice.Order, "要加到哪一張單");
                        orderLabel = action.Order.Options.FirstOrDefault(option => option.Id == orderId)?.Label ?? "";
                        if (orderId is Guid existing && !await IsOpenAsync(settings, existing, token))
                            Issue("inbox_stale", $"{orderLabel} 已經不是還沒出貨的單，請重新分析。");
                    }
                    else if (action.NewOrder is { } newOrder)
                    {
                        var date = choice.Date ?? newOrder.Date;
                        if (date is null || !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                        {
                            Issue("inbox_date_required", "請填送貨日期。");
                            orderLabel = "新訂單";
                        }
                        else
                        {
                            if (!newOrders.TryGetValue(newOrder.Ref, out var created))
                            {
                                nextNo = await NextNumberAsync(settings, nextNo, token);
                                created = (date, nextNo);
                                newOrders[newOrder.Ref] = created;
                                plan.Writes.Add(new PlannedWrite(action.Id, "order_create", settings.OrderTableId, null, null,
                                    new()
                                    {
                                        [settings.OrderNoField] = created.No,
                                        [settings.OrderDateField] = created.Date,
                                        [settings.OrderPartyField] = plan.Party.ToString("D"),
                                        [settings.OrderStatusField] = settings.OpenStatus,
                                    }, newOrder.Ref, $"新訂單 {created.No}",
                                    [
                                        new(F(orderTable, settings.OrderNoField), null, created.No),
                                        new(F(orderTable, settings.OrderDateField), null, created.Date),
                                        new(F(orderTable, settings.OrderPartyField), null, proposal.Party.Options.FirstOrDefault(o => o.Id == plan.Party)?.Label),
                                        new(F(orderTable, settings.OrderStatusField), null, StatusLabel(settings.OpenStatus)),
                                    ]));
                            }
                            orderLabel = $"新訂單 {created.No}";
                        }
                    }
                    else { Issue("inbox_choice_required", "請選要加到哪一張單。"); continue; }

                    if (itemId is not Guid chosenItem || quantity is not > 0) continue;
                    plan.AffectedItems.Add(chosenItem);
                    var data = new Dictionary<string, object?>
                    {
                        [settings.LineOrderField] = orderId?.ToString("D"),
                        [settings.LineItemField] = chosenItem.ToString("D"),
                        [settings.LineQtyField] = quantity,
                    };
                    var fields = new List<InboxFieldChange>
                    {
                        new(F(lineTable, settings.LineItemField), null, await ItemLabelAsync(chosenItem)),
                        new(F(lineTable, settings.LineQtyField), null, Qty(quantity.Value)),
                    };
                    if (settings.LineNoteField is { } note && action.Note is { Length: > 0 })
                    {
                        data[note] = action.Note;
                        fields.Add(new(F(lineTable, note), null, action.Note));
                    }
                    plan.Writes.Add(new PlannedWrite(action.Id, "line_create", settings.LineTableId, null, null, data,
                        orderId is null ? action.NewOrder?.Ref : null, $"{orderLabel} 加一項", fields));
                    Remember(plan, action, choice, chosenItem);
                    break;
                }
                case InboxActionKinds.SetQuantity:
                {
                    var itemId = Pick(action.Item, choice.Item, "品項");
                    var orderId = Pick(action.Order, choice.Order, "要改哪一張單");
                    if (itemId is not Guid chosenItem || orderId is not Guid chosenOrder) continue;
                    var known = action.Known?.FirstOrDefault(line => line.OrderId == chosenOrder && line.ItemId == chosenItem);
                    var orderLabel = action.Order?.Options.FirstOrDefault(option => option.Id == chosenOrder)?.Label ?? "";
                    if (known is null) { Issue("inbox_line_missing", $"{orderLabel} 沒有這個品項，請改選或重新分析。"); continue; }
                    var current = await repository.GetAsync(tenant.TenantId, settings.LineTableId, known.LineId, token);
                    if (current is not { DeletedAt: null } || current.Version != known.Version)
                    {
                        Issue("inbox_stale", $"{orderLabel} 的這一項剛被改過，請重新分析。");
                        continue;
                    }
                    if (!await IsOpenAsync(settings, chosenOrder, token)) { Issue("inbox_stale", $"{orderLabel} 已經不是還沒出貨的單，請重新分析。"); continue; }
                    var target = choice.Quantity ?? (action.Delta ? known.Quantity + (action.Quantity ?? 0) : action.Quantity);
                    if (target is not > 0) { Issue("inbox_quantity_invalid", "改完的數量要大於 0（不要了請直接刪除那一項）。"); continue; }
                    plan.AffectedItems.Add(chosenItem);
                    plan.Writes.Add(new PlannedWrite(action.Id, "line_update", settings.LineTableId, known.LineId, known.Version,
                        new() { [settings.LineQtyField] = target }, null, $"{orderLabel} · {await ItemLabelAsync(chosenItem)}",
                        [new(F(lineTable, settings.LineQtyField), Qty(known.Quantity), Qty(target.Value))]));
                    Remember(plan, action, choice, chosenItem);
                    break;
                }
                case InboxActionKinds.CancelOrder:
                {
                    var orderId = Pick(action.Order, choice.Order, "要取消哪一張單");
                    if (orderId is not Guid chosenOrder) continue;
                    if (settings.CancelStatus is null) { Issue("inbox_cancel_unsupported", "訂單沒有「取消」狀態，不能取消。"); continue; }
                    var order = await repository.GetAsync(tenant.TenantId, settings.OrderTableId, chosenOrder, token);
                    var orderLabel = action.Order?.Options.FirstOrDefault(option => option.Id == chosenOrder)?.Label ?? "";
                    if (order is not { DeletedAt: null } || InboxCandidateSearch.Text(order.Data, settings.OrderStatusField) != settings.OpenStatus)
                    {
                        Issue("inbox_stale", $"{orderLabel} 已經不是還沒出貨的單，請重新分析。");
                        continue;
                    }
                    var lines = (await repository.QueryAsync(tenant.TenantId, settings.LineTableId,
                        new RecordQuery(1, 200, FilterFieldKey: settings.LineOrderField, FilterValue: JsonSerializer.SerializeToElement(chosenOrder.ToString("D"))), token)).Items;
                    foreach (var line in lines)
                        if (Guid.TryParse(InboxCandidateSearch.Text(line.Data, settings.LineItemField), out var lineItem)) plan.AffectedItems.Add(lineItem);
                    plan.Writes.Add(new PlannedWrite(action.Id, "order_update", settings.OrderTableId, chosenOrder, order.Version,
                        new() { [settings.OrderStatusField] = settings.CancelStatus }, null, orderLabel,
                        [new(F(orderTable, settings.OrderStatusField), StatusLabel(settings.OpenStatus), StatusLabel(settings.CancelStatus))]));
                    break;
                }
            }
        }
        return plan;
    }

    private static void Remember(Plan plan, InboxAction action, InboxActionChoice choice, Guid item)
    {
        if (!choice.Remember || string.IsNullOrWhiteSpace(action.Term) || action.Item?.RuleId is not null) return;
        if (!plan.Remember.Any(entry => entry.Term == action.Term)) plan.Remember.Add((action.Term!, item));
    }

    private async Task<bool> IsOpenAsync(InboxSettings settings, Guid orderId, CancellationToken token) =>
        await repository.GetAsync(tenant.TenantId, settings.OrderTableId, orderId, token) is { DeletedAt: null } order &&
        InboxCandidateSearch.Text(order.Data, settings.OrderStatusField) == settings.OpenStatus;

    /// <summary>新訂單的單號：沿用現有單號的格式（例如 SH-0123 → SH-0124），沒有就用「IN-001」。</summary>
    private async Task<string> NextNumberAsync(InboxSettings settings, string? previous, CancellationToken token)
    {
        if (previous is not null) return Increment(previous);
        var orders = (await repository.QueryAsync(tenant.TenantId, settings.OrderTableId, new RecordQuery(1, 5000), token)).Items;
        var numbers = orders.Select(order => InboxCandidateSearch.Text(order.Data, settings.OrderNoField))
            .Select(no => no is null ? Match.Empty : NumberPattern().Match(no)).Where(match => match.Success).ToArray();
        if (numbers.Length == 0) return "IN-001";
        var prefix = numbers.GroupBy(match => match.Groups["prefix"].Value).OrderByDescending(group => group.Count()).First();
        var highest = prefix.OrderByDescending(match => long.Parse(match.Groups["num"].Value, CultureInfo.InvariantCulture)).First();
        return Increment(highest.Value);
    }

    private static string Increment(string number)
    {
        var match = NumberPattern().Match(number);
        if (!match.Success) return number + "-1";
        var digits = match.Groups["num"].Value;
        var next = (long.Parse(digits, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture).PadLeft(digits.Length, '0');
        return match.Groups["prefix"].Value + next;
    }

    [GeneratedRegex(@"^(?<prefix>.*?)(?<num>\d+)$")]
    private static partial Regex NumberPattern();

    /// <summary>照計畫寫入：先寫訂單表（新單、取消），再寫明細表（新明細連到剛建的單、改數量），都走一般批次寫入。</summary>
    private async Task<(List<InboxWritten> Written, IReadOnlyList<InboxImpact> Impacts)> WriteAsync(
        InboxSettings settings, Plan plan, CancellationToken token)
    {
        var before = await StockAsync(settings, plan.AffectedItems, token);
        var written = new List<InboxWritten>();
        var orderRefs = new Dictionary<string, Guid>(StringComparer.Ordinal);

        async Task RunAsync(Guid tableId, IReadOnlyList<PlannedWrite> writes)
        {
            if (writes.Count == 0) return;
            var operations = writes.Select(write =>
            {
                var data = new Dictionary<string, object?>(write.Data);
                if (write.Kind == "line_create" && write.NewOrderRef is { } reference)
                    data[settings.LineOrderField] = orderRefs[reference].ToString("D");
                return new BatchRecordOperation(write.RecordId, write.Version, JsonSerializer.SerializeToElement(data));
            }).ToArray();
            BatchRecordsResult result;
            try
            {
                result = await records.BatchAsync(tableId, new BatchRecordsRequest(operations), token);
            }
            catch (BatchValidationException error)
            {
                throw new InboxWriteRejected(error.Rows.SelectMany(row => row.Errors.Select(detail => new InboxIssue(
                    writes[row.Index].ActionId,
                    error.Code == "batch_version_conflict" ? "inbox_stale" : detail.Code,
                    error.Code == "batch_version_conflict" ? "資料剛被別人改過，請重新分析。" : $"{writes[row.Index].Label}：{detail.Message}"))).ToArray());
            }
            catch (ConflictException error)
            {
                throw new InboxWriteRejected([new InboxIssue(null, error.Code, error.Message)]);
            }
            for (var index = 0; index < writes.Count; index++)
            {
                var record = result.Items[index];
                if (writes[index].Kind == "order_create" && writes[index].NewOrderRef is { } reference) orderRefs[reference] = record.Id;
                var fields = string.Join("，", writes[index].Fields.Select(field => field.Before is null ? $"{field.Field} {field.After}" : $"{field.Field} {field.Before} → {field.After}"));
                written.Add(new InboxWritten(tableId, record.Id, writes[index].Kind, writes[index].ActionId, $"{writes[index].Label}：{fields}"));
            }
        }

        await RunAsync(settings.OrderTableId, plan.Writes.Where(write => write.Kind.StartsWith("order", StringComparison.Ordinal)).ToArray());
        await RunAsync(settings.LineTableId, plan.Writes.Where(write => write.Kind.StartsWith("line", StringComparison.Ordinal)).ToArray());

        var after = await StockAsync(settings, plan.AffectedItems, token);
        var impacts = new List<InboxImpact>();
        if (settings.ItemStockField is { } stockField)
        {
            var itemTable = await TableAsync(settings.ItemTableId, token);
            var label = itemTable.Fields.FirstOrDefault(field => field.FieldKey == stockField)?.Label ?? stockField;
            foreach (var (id, (name, value)) in before)
            {
                var next = after.TryGetValue(id, out var changed) ? changed.Value : null;
                if (value == next) continue;
                impacts.Add(new InboxImpact(id, name, label, value, next, next < 0));
            }
        }
        return (written, impacts);
    }

    private async Task<Dictionary<Guid, (string Name, decimal? Value)>> StockAsync(InboxSettings settings, IEnumerable<Guid> items, CancellationToken token)
    {
        var result = new Dictionary<Guid, (string, decimal?)>();
        if (settings.ItemStockField is not { } stockField) return result;
        foreach (var id in items)
        {
            var record = await repository.GetAsync(tenant.TenantId, settings.ItemTableId, id, token);
            if (record is not { DeletedAt: null }) continue;
            result[id] = (InboxCandidateSearch.Text(record.Data, settings.ItemNameField) ?? "", InboxCandidateSearch.Number(record.Data, stockField));
        }
        return result;
    }

    // ---- 別名規則 ----

    public async Task<IReadOnlyList<InboxAliasRuleView>> ListRulesAsync(CancellationToken token)
    {
        var rules = await inbox.ListRulesAsync(tenant.TenantId, token);
        var usage = (await inbox.RuleUsageAsync(tenant.TenantId, WeekStart(), token)).ToDictionary(item => item.RuleId);
        var views = new List<InboxAliasRuleView>();
        var tableCache = new Dictionary<Guid, Table?>();
        async Task<(string Table, string Label)> DescribeAsync(Guid tableId, Guid recordId)
        {
            if (!tableCache.TryGetValue(tableId, out var table))
                tableCache[tableId] = table = await tables.GetAsync(tenant.TenantId, tableId, token) is { DeletedAt: null } found ? found : null;
            if (table is null) return ("（已刪除的資料表）", "（已刪除）");
            var record = await repository.GetAsync(tenant.TenantId, tableId, recordId, token);
            var label = record is { DeletedAt: null } ? RecordLabels.Label(table, RecordLabels.LabelField(table), record.Data) ?? "（沒有名稱）" : "（已刪除）";
            return (table.Name, label);
        }
        foreach (var rule in rules)
        {
            var target = await DescribeAsync(rule.TargetTableId, rule.TargetRecordId);
            string? scope = null;
            if (rule.ScopeTableId is Guid scopeTable && rule.ScopeRecordId is Guid scopeRecord)
                scope = (await DescribeAsync(scopeTable, scopeRecord)).Label;
            views.Add(new InboxAliasRuleView(rule.Id, rule.Term, rule.TargetTableId, target.Table, rule.TargetRecordId, target.Label,
                rule.ScopeTableId, rule.ScopeRecordId, scope, rule.CreatedAt, rule.CreatedBy, rule.SourceItemId,
                usage.GetValueOrDefault(rule.Id)?.Uses ?? 0, usage.GetValueOrDefault(rule.Id)?.LastUsedAt));
        }
        return views;
    }

    /// <summary>說法規則頁上方：近 7 天有幾項提案靠規則自動對上。</summary>
    public async Task<InboxRulesSummary> RulesSummaryAsync(CancellationToken token)
    {
        var usage = await inbox.RuleUsageAsync(tenant.TenantId, WeekStart(), token);
        var rules = await inbox.ListRulesAsync(tenant.TenantId, token);
        return new InboxRulesSummary(usage.Sum(item => item.Recent), rules.Count);
    }

    private DateTimeOffset WeekStart() => clock.UtcNow.AddDays(-7);

    public async Task DeleteRuleAsync(Guid id, CancellationToken token)
    {
        if (!await inbox.DeleteRuleAsync(tenant.TenantId, id, token))
            throw new NotFoundException("inbox_rule_not_found", "找不到這條規則，可能已被刪除。");
    }

    /// <summary>同一個說法、同一張表、同一個適用範圍只留一條（新的取代舊的）。</summary>
    private async Task SaveRuleAsync(string term, Guid targetTable, Guid targetRecord, Guid? scopeTable, Guid? scopeRecord, Guid sourceItem, CancellationToken token)
    {
        term = term.Trim();
        if (term.Length is 0 or > MaxTermLength) return;
        var key = InboxCandidateSearch.Normalize(term);
        foreach (var existing in (await inbox.ListRulesAsync(tenant.TenantId, token)).Where(rule =>
                     InboxCandidateSearch.Normalize(rule.Term) == key && rule.TargetTableId == targetTable && rule.ScopeRecordId == scopeRecord))
            await inbox.DeleteRuleAsync(tenant.TenantId, existing.Id, token);
        await inbox.AddRuleAsync(new InboxAliasRule(Guid.NewGuid(), tenant.TenantId, term, targetTable, targetRecord,
            scopeRecord is null ? null : scopeTable, scopeRecord, clock.UtcNow, Actor(), sourceItem), token);
    }

    private static string? Actor() => ChangeAmbient.Actor is { } actor ? actor.Name ?? actor.Id : null;
}
