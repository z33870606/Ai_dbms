using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.Formulas;
using TableMint.Application.History;
using TableMint.Application.Imports;
using TableMint.Application.JobRoles;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;

namespace TableMint.Application.Templates;

public sealed record ApplyTemplateRequest(Guid? OperationId, bool IncludeSampleData = true);

public sealed record TemplateFieldPreview(string Label, string Kind, string? Detail);
public sealed record TemplateTablePreview(string Key, string Name, IReadOnlyList<TemplateFieldPreview> Fields, int SampleRows);
public sealed record TemplateViewPreview(string Table, string Name);
public sealed record TemplateRelationPreview(string From, string To, string Label);
/// <param name="Roles">給哪些職務看；空＝全部人。</param>
public sealed record TemplatePagePreview(string Name, IReadOnlyList<string> Roles, IReadOnlyList<string> Blocks);
public sealed record TemplatePreview(
    string Key,
    string Name,
    string Description,
    string MainTable,
    string? NameSuffix,
    IReadOnlyList<TemplateTablePreview> Tables,
    IReadOnlyList<TemplateRelationPreview> Relations,
    IReadOnlyList<TemplateViewPreview> Views,
    IReadOnlyList<string> Roles,
    IReadOnlyList<TemplatePagePreview> Pages);

/// <summary>
/// 範本中心：列出範本預覽，並在單一交易內建立整組資料表、欄位、檢視與範例資料。
/// 任一步驗證失敗整組回復；同一 operationId 重送只回傳第一次的結果。
/// </summary>
public sealed class TemplateCenter(
    TableManagement tables,
    RecordManagement records,
    SavedViewManagement views,
    DashboardManagement dashboards,
    IDashboardRepository pages,
    JobRoleManagement jobRoles,
    TransferExecution execution,
    IRecordRepository repository,
    ITenantContext tenant,
    IUnitOfWork transaction,
    IClock clock,
    TableMint.Application.Inbox.IInboxRepository? inbox = null,
    AutomationManagement? automations = null)
{
    public async Task<IReadOnlyList<TemplatePreview>> ListAsync(CancellationToken token)
    {
        var existing = await ExistingNamesAsync(token);
        return TemplateCatalog.All.Select(template => Preview(template, NameSuffix(template, existing))).ToArray();
    }

    /// <returns>範本主表；前端開啟它並重新載入資料表清單。</returns>
    public Task<TableView> ApplyAsync(string key, ApplyTemplateRequest request, CancellationToken token)
    {
        var template = TemplateCatalog.Find(key)
            ?? throw new NotFoundException("template_not_found", "找不到這個範本。");
        if (request.OperationId is not Guid operationId || operationId == Guid.Empty)
            throw new RequestValidationException("template_operation_required", "缺少操作識別碼，請重新開啟範本面板。");
        return execution.ExecuteAsync(operationId, "template", new { key, request.IncludeSampleData },
            cancellation => BuildAsync(template, request.IncludeSampleData, cancellation), token);
    }

    /// <summary>不使用收據的建立路徑（啟動時種子資料）；仍在單一交易與工作區鎖內完成。</summary>
    public Task<TableView> CreateAsync(AppTemplate template, bool includeSampleData, CancellationToken token) =>
        transaction.ExecuteAsync(cancellation => BuildAsync(template, includeSampleData, cancellation), token);

    /// <summary>名稱衝突時整組加上同一個最小可用編號，例如「客戶名單 2」。比對時忽略前後空白與大小寫。</summary>
    public static string? NameSuffix(AppTemplate template, IReadOnlySet<string> existing)
    {
        if (!template.Tables.Any(table => existing.Contains(table.Name))) return null;
        for (var number = 2; ; number++)
        {
            var suffix = $" {number}";
            if (!template.Tables.Any(table => existing.Contains(table.Name + suffix))) return suffix;
        }
    }

    /// <summary>「訂單管理」→「訂單總覽」；名稱不是「○○管理」時加「總覽」。</summary>
    public static string DashboardName(AppTemplate template) =>
        (template.Name.EndsWith("管理", StringComparison.Ordinal) ? template.Name[..^2] : template.Name) + "總覽";

    private async Task<IReadOnlySet<string>> ExistingNamesAsync(CancellationToken token) =>
        (await tables.ListAsync(token)).Select(table => table.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private async Task<TableView> BuildAsync(AppTemplate template, bool includeSampleData, CancellationToken token)
    {
        using var source = ChangeAmbient.Use(ChangeSources.Template);
        await repository.LockWorkspaceWritesAsync(tenant.TenantId, token);
        var suffix = NameSuffix(template, await ExistingNamesAsync(token)) ?? "";
        var created = new Dictionary<string, TableView>(StringComparer.Ordinal);
        var deferred = new List<(TemplateTable Table, IReadOnlyList<TemplateField> Fields)>();
        // 帶入另一張表「延後才加的欄位」（例如明細帶入商品的可出貨）：等那個欄位建好再加，排在這張表最後。
        var late = new List<(string Table, TemplateField Field)>();
        bool Ready(TemplateTable owner, TemplateField lookup)
        {
            var link = owner.Fields.Single(field => field.Key == lookup.ViaLink);
            return created.TryGetValue(link.TargetTable!, out var target) && target.Fields.Any(field => field.FieldKey == lookup.SourceField);
        }
        async Task AddLateAsync()
        {
            foreach (var item in late.ToArray())
            {
                var owner = template.Tables.Single(table => table.Key == item.Table);
                if (!Ready(owner, item.Field)) continue;
                var view = (await tables.GetAsync(created[item.Table].Id, token))!;
                created[item.Table] = await tables.AddFieldAsync(view.Id, Request(item.Field, view, created, view.Version), token);
                late.Remove(item);
            }
        }

        foreach (var table in template.Tables)
        {
            // 第一個加總欄位之後的欄位都延後到子表建立後再加，保持定義中的欄位順序。
            var rollupAt = table.Fields.ToList().FindIndex(field => field.Kind == TemplateFieldKind.Rollup);
            var now = rollupAt < 0 ? table.Fields : table.Fields.Take(rollupAt).ToArray();
            if (rollupAt >= 0) deferred.Add((table, table.Fields.Skip(rollupAt).ToArray()));

            // 建表時只能帶不需讀取本表其他欄位設定的欄位；Lookup 必須等連結存在後再加。
            var initial = now.TakeWhile(field => field.Kind is not TemplateFieldKind.Lookup).ToArray();
            var view = await tables.CreateAsync(
                new CreateTableRequest(table.Name + suffix, initial.Select(field => Request(field, null, created, 1)).ToArray()),
                token);
            created[table.Key] = view;
            foreach (var field in now.Skip(initial.Length))
            {
                if (field.Kind == TemplateFieldKind.Lookup && !Ready(table, field)) { late.Add((table.Key, field)); continue; }
                view = await tables.AddFieldAsync(view.Id, Request(field, view, created, view.Version), token);
                created[table.Key] = view;
            }
        }

        foreach (var (table, fields) in deferred)
        {
            var view = (await tables.GetAsync(created[table.Key].Id, token))!;
            foreach (var field in fields)
                view = await tables.AddFieldAsync(view.Id, Request(field, view, created, view.Version), token);
            created[table.Key] = view;
            await AddLateAsync();
        }
        await AddLateAsync();
        if (late.Count > 0) throw new InvalidOperationException($"Template lookup {late[0].Table}.{late[0].Field.Key} points to a field that is never created.");

        foreach (var key in created.Keys.ToArray())
            created[key] = (await tables.GetAsync(created[key].Id, token))!;

        // 範本的表單版面走「調整版面」同一條驗證（TableManagement.UpdateFormLayoutAsync）。
        // 範本指定不顯示合計的數字欄（例如單價）。
        foreach (var table in template.Tables.Where(table => table.HiddenTotals is { Count: > 0 }))
        {
            var view = created[table.Key];
            created[table.Key] = await tables.UpdateAsync(view.Id,
                new UpdateTableRequest(null, view.Version, HiddenTotalFieldIds: table.HiddenTotals!.Select(key => Field(view, key).Id).ToArray()), token);
        }

        foreach (var table in template.Tables.Where(table => table.Approval))
        {
            var view = created[table.Key];
            created[table.Key] = await tables.UpdateAsync(view.Id, new UpdateTableRequest(null, view.Version, ApprovalEnabled: true), token);
        }

        foreach (var table in template.Tables.Where(table => table.Layout is { Count: > 0 }))
        {
            var view = created[table.Key];
            created[table.Key] = await tables.UpdateFormLayoutAsync(view.Id,
                new UpdateFormLayoutRequest(Layout(table.Layout!, view), view.Version), token);
        }

        foreach (var saved in template.Views)
        {
            var table = created[saved.Table];
            var definition = new ViewDefinition(
                saved.Filters?.Select(filter => new ViewFilter(Field(table, filter.Field).Id, filter.Operator,
                    filter.Value is null ? null : JsonSerializer.SerializeToElement(filter.Value))).ToArray(),
                saved.Sorts?.Select(sort => new ViewSort(Field(table, sort.Field).Id, sort.Direction)).ToArray(),
                Formats: saved.Formats?.Select(format => new ViewFormat(Field(table, format.Field).Id, format.Operator, format.Threshold)).ToArray());
            await views.SaveAsync(table.Id, null, new SaveViewRequest(saved.Name, definition), token);
        }

        if (template.Dashboard is { Count: > 0 } widgets)
            await dashboards.SaveAsync(null, new SaveDashboardRequest(DashboardName(template) + suffix, Widgets(widgets, created)), token);

        // 職務：工作區已有同名的就沿用，不重複建。頁面：名稱已被用掉時加最小可用編號，排在既有頁面之後。
        var roleIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var name in template.Roles ?? [])
            roleIds[name] = (await jobRoles.EnsureAsync(name, token)).Id;
        if (template.Pages is { Count: > 0 } templatePages)
        {
            var taken = (await pages.ListAsync(tenant.TenantId, token)).Select(page => page.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var page in templatePages)
            {
                var name = page.Name;
                for (var number = 2; taken.Contains(name); number++) name = $"{page.Name} {number}";
                taken.Add(name);
                await dashboards.SaveAsync(null, new SaveDashboardRequest(name, Widgets(page.Widgets, created), 0,
                    (page.Roles ?? []).Select(role => roleIds[role]).ToArray()), token);
            }
        }

        if (template.Inbox is { } inboxTemplate && inbox is not null)
            await SaveInboxAsync(inboxTemplate, created, token);

        if (includeSampleData)
        {
            var ids = new Dictionary<(string, string), Guid>();
            // 範例資料建立時不逐筆更新母表的加總（進銷存有數百筆明細），建完再由明細往上依序重算一次；同一交易，結果相同。
            using var suspended = FormulaApplier.SuspendParentRefresh();
            foreach (var row in template.SampleRows)
            {
                var data = row.Data.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value switch
                    {
                        TemplateRef reference => ids[(reference.Table, reference.Row)].ToString("D"),
                        TemplateDays days => FormRules.Today(clock.UtcNow).AddDays(days.FromToday).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                        var value => value,
                    },
                    StringComparer.Ordinal);
                var record = await records.CreateAsync(created[row.Table].Id,
                    new CreateRecordRequest(JsonSerializer.SerializeToElement(data)), token);
                if (row.Ref is not null) ids[(row.Table, row.Ref)] = record.Id;
            }

            // 範本的明細表排在母表後面，倒過來重算就是先明細、後母表（多層加總也成立）。
            foreach (var table in template.Tables.Reverse())
            {
                if (table.Fields.Any(field => field.Kind == TemplateFieldKind.Rollup))
                    await tables.RecomputeAsync(created[table.Key].Id, token);
            }
            // 統計條件用到「帶入另一張母表的計算欄」時（例如出貨單的缺貨品項＝明細帶入的商品可出貨 < 0），
            // 那張母表要等商品算完才準，所以再重算一次。
            foreach (var table in template.Tables.Where(table => table.Fields.Any(field => field.Kind == TemplateFieldKind.Rollup && field.RollupOptions?.Filters?.Any(filter => LooksUpComputed(template, field.ChildTable!, filter.Field)
                || (filter.Compare is not null && LooksUpComputed(template, field.ChildTable!, filter.Compare))) == true)))
                await tables.RecomputeAsync(created[table.Key].Id, token);
        }

        // 規則最後才建：範例資料（含「新增時」的規則）不會被觸發，和手動新增規則一樣只影響之後的操作。
        if (template.Rules is { Count: > 0 } && automations is not null)
            foreach (var rule in template.Rules)
                await automations.SaveAsync(created[rule.Table].Id, null, new SaveAutomationRequest(rule.Name, true, Rule(rule, created)), token);

        return (await tables.GetAsync(created[template.MainTable].Id, token))!;
    }

    private static AutomationDefinition Rule(TemplateRule rule, IReadOnlyDictionary<string, TableView> created)
    {
        var table = created[rule.Table];
        return new AutomationDefinition(rule.Trigger, rule.TriggerField is null ? null : Field(table, rule.TriggerField).Id,
            rule.Conditions?.Select(filter => new ViewFilter(Field(table, filter.Field).Id, filter.Operator,
                filter.Value is null ? null : JsonSerializer.SerializeToElement(filter.Value))).ToArray(),
            rule.Actions?.Select(action => action.Today
                ? new AutomationAction(Field(table, action.Field).Id, default, "today")
                : new AutomationAction(Field(table, action.Field).Id, JsonSerializer.SerializeToElement(action.Value))).ToArray(),
            rule.Creates?.Select(create =>
            {
                var target = created[create.Table];
                return new AutomationCreate(target.Id, create.Values.Select(mapping => new AutomationMapping(Field(target, mapping.Field).Id, mapping.Source,
                    mapping.Value is null ? null : JsonSerializer.SerializeToElement(mapping.Value),
                    mapping.From is null ? null : Field(table, mapping.From).Id)).ToArray());
            }).ToArray());
    }

    private async Task SaveInboxAsync(TemplateInbox definition, IReadOnlyDictionary<string, TableView> created, CancellationToken token)
    {
        var existing = await inbox!.GetSettingsAsync(tenant.TenantId, token);
        if (existing is not null)
        {
            var alive = true;
            foreach (var id in new[] { existing.PartyTableId, existing.OrderTableId, existing.LineTableId, existing.ItemTableId })
                alive &= await tables.GetAsync(id, token) is not null;
            if (alive) return;
        }
        await inbox.SaveSettingsAsync(tenant.TenantId, new TableMint.Application.Inbox.InboxSettings(
            created[definition.PartyTable].Id, definition.PartyNameField,
            created[definition.OrderTable].Id, definition.OrderPartyField, definition.OrderNoField, definition.OrderDateField, definition.OrderStatusField,
            definition.OpenStatus, definition.CancelStatus,
            created[definition.LineTable].Id, definition.LineOrderField, definition.LineItemField, definition.LineQtyField, definition.LineNoteField,
            created[definition.ItemTable].Id, definition.ItemNameField, definition.ItemAliasField, definition.ItemStockField,
            definition.Samples), token);
    }

    // 明細表的這個欄位是不是帶入另一張表的計算或統計欄。
    private static bool LooksUpComputed(AppTemplate template, string childTable, string fieldKey)
    {
        var child = template.Tables.Single(table => table.Key == childTable);
        var lookup = child.Fields.SingleOrDefault(field => field.Key == fieldKey && field.Kind == TemplateFieldKind.Lookup);
        if (lookup is null) return false;
        var link = child.Fields.Single(field => field.Key == lookup.ViaLink);
        var target = template.Tables.Single(table => table.Key == link.TargetTable);
        return target.Fields.Any(field => field.Key == lookup.SourceField && field.Kind is TemplateFieldKind.Formula or TemplateFieldKind.Rollup);
    }

    private static FieldView Field(TableView table, string key) =>
        table.Fields.Single(field => field.FieldKey == key);

    private static FormLayoutItem[] Layout(IReadOnlyList<string> layout, TableView table)
    {
        var items = new List<FormLayoutItem>();
        var collapsed = false;
        foreach (var entry in layout)
        {
            if (entry.StartsWith('#'))
            {
                collapsed = entry.StartsWith("#-", StringComparison.Ordinal);
                items.Add(new FormLayoutItem(Title: entry.TrimStart('#', '-', ' '), Width: 2, Collapsed: collapsed));
                continue;
            }
            var field = Field(table, entry);
            items.Add(new FormLayoutItem(field.Id, 1));
        }
        var listed = layout.Where(entry => !entry.StartsWith('#')).ToHashSet(StringComparer.Ordinal);
        items.AddRange(table.Fields.Where(field => field.IsActive && !listed.Contains(field.FieldKey)).Select(field => new FormLayoutItem(field.Id, 1)));
        return items.ToArray();
    }

    // 範本區塊 → 頁面區塊：代號換成實際 Id；「跟著」以同頁區塊的 Key 對應新產生的區塊 Id。
    // 明細的 FollowField 是對方清單那張表的連結欄（跟著選的那筆連到的資料）；清單的 FollowField 在自己這張表。
    private static DashboardWidget[] Widgets(IReadOnlyList<TemplateWidget> widgets, IReadOnlyDictionary<string, TableView> created)
    {
        var ids = widgets.Select(widget => (widget, id: Guid.NewGuid())).ToArray();
        Guid? FollowId(string? key) => key is null ? null : ids.Single(pair => pair.widget.Key == key).id;
        TableView FollowTable(TemplateWidget widget) => created[ids.Single(pair => pair.widget.Key == widget.Follow).widget.Table];
        LinkedColumn Linked(TableView table, TemplateLinkedColumn column)
        {
            var link = Field(table, column.Link);
            var target = created.Values.Single(candidate => candidate.Id == link.LinkedTableId);
            return new LinkedColumn(link.Id, Field(target, column.Field).Id);
        }
        // 欄的代號 → 區塊上的 Key：本表欄位是欄位 Id，連結帶來的欄位寫「連結欄/對方欄位」。
        string ColumnKey(TableView table, string code)
        {
            var parts = code.Split('/');
            if (parts.Length == 1) return Field(table, code).Id.ToString("D");
            var linked = Linked(table, new TemplateLinkedColumn(parts[0], parts[1]));
            return $"{linked.LinkFieldId:D}/{linked.FieldId:D}";
        }
        BlockAction Action(TableView table, TemplateAction action)
        {
            if (action.Create is not { } create) return new BlockAction(Guid.NewGuid(), action.Label, Field(table, action.Field).Id, action.Value);
            var target = created[create.Table];
            return new BlockAction(Guid.NewGuid(), action.Label, Guid.Empty, "", "create", new AutomationCreate(target.Id, create.Values.Select(mapping =>
                new AutomationMapping(Field(target, mapping.Field).Id, mapping.Source,
                    mapping.Value is null ? null : JsonSerializer.SerializeToElement(mapping.Value),
                    mapping.From is null ? null : Field(table, mapping.From).Id)).ToArray()));
        }
        return ids.Select(pair =>
        {
            var (widget, id) = pair;
            if (widget.Source is not null)
                return new DashboardWidget(id, "kpi", widget.Title, Guid.Empty, null, "count", Size: widget.Size, Alert: widget.Alert ? true : null,
                    Source: widget.Source, Unit: widget.Unit);
            var table = created[widget.Table];
            var followFieldTable = widget.Type == "detail" && widget.Follow is not null ? FollowTable(widget) : table;
            return new DashboardWidget(id, widget.Type, widget.Title, table.Id,
                widget.Filters?.Select(filter => new ViewFilter(Field(table, filter.Field).Id, filter.Operator,
                    filter.Value is null ? null : JsonSerializer.SerializeToElement(filter.Value))).ToArray(),
                widget.Metric,
                widget.Value is null ? null : Field(table, widget.Value).Id,
                widget.Group is null ? null : Field(table, widget.Group).Id,
                widget.Size,
                widget.Sorts?.Select(sort => new ViewSort(Field(table, sort.Field).Id, sort.Direction)).ToArray(),
                widget.Columns?.Select(column => Field(table, column).Id).ToArray(),
                FollowId(widget.Follow),
                widget.FollowField is null ? null : Field(followFieldTable, widget.FollowField).Id,
                widget.Alert ? true : null,
                widget.Linked?.Select(column => Linked(table, column)).ToArray(),
                widget.Type == "detail" ? (widget.Summary ? "summary" : "form") : null,
                widget.Labels?.Select(label => new ColumnLabel(ColumnKey(table, label.Key), label.Value)).ToArray(),
                widget.Highlights?.Select(rule => new ListHighlight(ColumnKey(table, rule.Column), rule.Operator, rule.Threshold,
                    rule.Compare is null ? null : ColumnKey(table, rule.Compare), rule.Today ? true : null)).ToArray(),
                widget.Actions?.Select(action => Action(table, action)).ToArray(),
                Unit: widget.Unit, NewestFirst: widget.Newest ? true : null, EmptyText: widget.Empty, GroupBy: widget.GroupBy, RowLimit: widget.Limit, ApprovalStates: widget.Approval);
        }).ToArray();

    }

    private static AddFieldRequest Request(TemplateField field, TableView? owner,
        IReadOnlyDictionary<string, TableView> created, int version) => field.Kind switch
    {
        TemplateFieldKind.Plain => field.Plain!.AtVersion(version),
        TemplateFieldKind.Link => AddFieldRequest.Link(field.Key, field.Label, field.Required, version, created[field.TargetTable!].Id, isDetail: field.IsDetail),
        TemplateFieldKind.Lookup => LookupRequest(field, owner!, created, version),
        TemplateFieldKind.Formula => AddFieldRequest.Formula(field.Key, field.Label, version, field.Expression),
        TemplateFieldKind.Rollup => AddFieldRequest.Formula(field.Key, field.Label, version,
            rollupLinkFieldId: Field(created[field.ChildTable!], field.ViaLink!).Id,
            rollupSourceFieldId: Field(created[field.ChildTable!], field.SourceField!).Id,
            rollup: RollupOptionsOf(field.RollupOptions, created[field.ChildTable!])),
        _ => throw new InvalidOperationException($"Unknown template field kind {field.Kind}."),
    };

    private static RollupOptions? RollupOptionsOf(TemplateRollup? options, TableView child) => options is null ? null : new(
        options.Function,
        (options.Filters ?? []).Select(filter => new RollupCondition(Field(child, filter.Field).Id, filter.Operator,
            filter.Value is null ? null : JsonSerializer.SerializeToElement(filter.Value),
            filter.Compare is null ? null : Field(child, filter.Compare).Id)).ToArray(),
        options.PeriodField is null ? null : Field(child, options.PeriodField).Id,
        options.PeriodDays);

    private static AddFieldRequest LookupRequest(TemplateField field, TableView owner,
        IReadOnlyDictionary<string, TableView> created, int version)
    {
        var link = Field(owner, field.ViaLink!);
        var target = created.Values.Single(table => table.Id == link.LinkedTableId);
        return AddFieldRequest.Lookup(field.Key, field.Label, false, version, link.Id, Field(target, field.SourceField!).Id);
    }

    private static TemplatePreview Preview(AppTemplate template, string? suffix)
    {
        string NameOf(string key) => template.Tables.Single(table => table.Key == key).Name + suffix;
        TemplateField FieldOf(string table, string key) =>
            template.Tables.Single(candidate => candidate.Key == table).Fields.Single(field => field.Key == key);

        TemplateFieldPreview Describe(TemplateTable table, TemplateField field)
        {
            switch (field.Kind)
            {
                case TemplateFieldKind.Link:
                    return new(field.Label, "link", NameOf(field.TargetTable!));
                case TemplateFieldKind.Lookup:
                    var target = FieldOf(table.Key, field.ViaLink!).TargetTable!;
                    return new(field.Label, "lookup", $"{NameOf(target)}．{FieldOf(target, field.SourceField!).Label}");
                case TemplateFieldKind.Formula:
                    var text = field.Expression!;
                    foreach (var other in table.Fields) text = text.Replace("{" + other.Key + "}", other.Label);
                    return new(field.Label, "formula", text.Replace("*", "×"));
                case TemplateFieldKind.Rollup:
                    var counts = field.SourceField == field.ViaLink;
                    var average = field.RollupOptions?.Function == RollupOptions.Average;
                    return new(field.Label, counts ? "count" : average ? "avg" : "sum",
                        (counts ? NameOf(field.ChildTable!) : $"{NameOf(field.ChildTable!)}．{FieldOf(field.ChildTable!, field.SourceField!).Label}") +
                        RollupScope(field.ChildTable!, field.RollupOptions));
                default:
                    return new(field.Label, field.Plain!.Type switch
                    {
                        FieldType.Number => "number",
                        FieldType.Date => "date",
                        FieldType.SingleSelect => "select",
                        _ => "text",
                    }, field.Plain.Type == FieldType.SingleSelect
                        ? string.Join("、", field.Plain.SelectOptions.Select(option => option.Label))
                        : null);
            }
        }

        // 「（出貨狀態＝已出貨、出貨日期近 90 天）」：條件寫成文字，單選值換成選項名稱。
        string RollupScope(string child, TemplateRollup? options)
        {
            if (options is null) return "";
            var parts = new List<string>();
            foreach (var filter in options.Filters ?? [])
            {
                var own = FieldOf(child, filter.Field);
                var shown = own.Kind == TemplateFieldKind.Lookup
                    ? FieldOf(FieldOf(child, own.ViaLink!).TargetTable!, own.SourceField!)
                    : own;
                var value = shown.Plain?.SelectOptions.FirstOrDefault(option => option.Value == filter.Value as string)?.Label ?? filter.Value?.ToString();
                parts.Add(filter.Operator == "eq" ? $"{own.Label}＝{value}" : $"{own.Label} {filter.Operator} {value}");
            }
            if (options.PeriodField is not null) parts.Add($"{FieldOf(child, options.PeriodField).Label}近 {options.PeriodDays} 天");
            return parts.Count == 0 ? "" : $"（{string.Join("、", parts)}）";
        }

        return new(
            template.Key,
            template.Name,
            template.Description,
            NameOf(template.MainTable),
            suffix?.Trim(),
            template.Tables.Select(table => new TemplateTablePreview(
                table.Key,
                NameOf(table.Key),
                table.Fields.Select(field => Describe(table, field)).ToArray(),
                template.SampleRows.Count(row => row.Table == table.Key))).ToArray(),
            template.Tables.SelectMany(table => table.Fields
                .Where(field => field.Kind == TemplateFieldKind.Link)
                .Select(field => new TemplateRelationPreview(NameOf(table.Key), NameOf(field.TargetTable!), field.Label))).ToArray(),
            template.Views.Select(view => new TemplateViewPreview(NameOf(view.Table), view.Name)).ToArray(),
            template.Roles ?? [],
            (template.Pages ?? []).Select(page => new TemplatePagePreview(page.Name, page.Roles ?? [],
                page.Widgets.Select(widget => widget.Title).ToArray())).ToArray());
    }
}
