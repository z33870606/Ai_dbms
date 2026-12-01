using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.JobRoles;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Application.Dashboards;

// 「頁面」（原儀表板，資料表仍叫 dashboards）只保存「看哪張表、怎麼算、怎麼列」的設定；
// 數字與清單一律在讀取時由後端沿用報表與共用檢視的查詢重新計算，不快取也不寫回資料。
//
// 區塊類型：kpi 數字卡、bar 長條圖、list 清單（篩選＋排序＋顯示欄位，同共用檢視）、detail 明細（單筆詳情）。
// FollowWidgetId：跟著同頁另一個清單選的那筆。清單以本表的連結欄（FollowFieldId）篩選；
// 明細沒有 FollowFieldId 時就是那一筆（同一張表），有的話是那一筆的連結欄（在對方清單的表上）指到的資料（例如品項的商品）。
// LinkedColumns：清單直接顯示連結對方表的欄位（例如「商品 › 現有庫存」），不必先在資料表加帶入欄。
// DetailMode：明細是 form（完整表單，預設）或 summary（唯讀摘要，只顯示 VisibleFieldIds 選的欄位，要改再點「修改」）。
// Labels：清單欄名或摘要欄名改短（例如「商品 › 現有庫存」→「庫存」）；Key 是欄位 Id，連結帶來的欄位是「連結欄 Id/對方欄位 Id」。
// Highlights：清單依條件標色（沿用檢視醒目顯示的「大於／小於」，可和固定數字或同一列的另一欄比，例如數量大於庫存）。
// Actions：唯讀摘要上的按鈕。Kind＝set（預設）把這筆的某個單選欄改成指定的值（例如「標為已出貨」）；
//   Kind＝create 在另一張表新增一筆並帶入欄位（例如「請購」），對應沿用規則的跨表新增（AutomationCreate 與相容檢查）。都走一般的驗證與交易。
// Source：數字卡的資料來源；null＝資料表（TableId），inbox＝收件匣待確認的訊息數（只算目前工作區）。
// 資料表來源的數字卡點下去，用 QueryListAsync 列出同條件的資料。
public sealed record DashboardWidget(Guid Id, string Type, string Title, Guid TableId, IReadOnlyList<ViewFilter>? Filters,
    string Metric, Guid? ValueFieldId = null, Guid? GroupFieldId = null, string Size = "small",
    IReadOnlyList<ViewSort>? Sorts = null, IReadOnlyList<Guid>? VisibleFieldIds = null,
    Guid? FollowWidgetId = null, Guid? FollowFieldId = null, bool? Alert = null,
    IReadOnlyList<LinkedColumn>? LinkedColumns = null, string? DetailMode = null,
    IReadOnlyList<ColumnLabel>? Labels = null, IReadOnlyList<ListHighlight>? Highlights = null,
    IReadOnlyList<BlockAction>? Actions = null, string? Source = null, string? Unit = null, bool? NewestFirst = null, string? EmptyText = null,
    string? GroupBy = null, int? RowLimit = null, IReadOnlyList<string>? ApprovalStates = null);
// ApprovalStates：只算或只列這些簽核狀態的資料（draft／pending／approved／rejected），例如老闆頁「待我核准」＝pending；沒填就不限。
public sealed record ColumnLabel(string Key, string Label);
/// <param name="Operator">gt（大於）或 lt（小於）。</param>
/// <param name="Threshold">和固定數字比；與 <paramref name="CompareKey"/> 二選一。</param>
/// <param name="CompareKey">和同一列的另一欄比（欄的 Key 同 <see cref="ColumnLabel.Key"/>）。</param>
/// <param name="Today">日期欄和今天比（例如出貨日期早於今天＝延遲）；與 Threshold、CompareKey 都不填。</param>
public sealed record ListHighlight(string Key, string Operator, decimal? Threshold = null, string? CompareKey = null, bool? Today = null);
/// <param name="FieldId">要改的單選欄（Kind＝set）。</param>
/// <param name="Value">改成哪個選項（選項的 value；Kind＝set）。</param>
/// <param name="Kind">set（預設，改單選欄）或 create（在另一張表新增一筆）。</param>
/// <param name="Create">Kind＝create：目標表與欄位對應（同規則的跨表新增；record＝連到這筆、field＝這筆的欄位、today、value）。</param>
public sealed record BlockAction(Guid Id, string Label, Guid FieldId, string Value, string? Kind = null, AutomationCreate? Create = null);
/// <param name="ExpectedVersion">畫面上看到的那筆資料版本；別人剛改過回 409。</param>
public sealed record RunBlockActionRequest(Guid RecordId, int ExpectedVersion);
/// <param name="LinkFieldId">清單這張表的連結欄。</param>
/// <param name="FieldId">連結對方表要顯示的欄位。</param>
public sealed record LinkedColumn(Guid LinkFieldId, Guid FieldId);
// Size：quarter／small／medium／wide／large＝四分之一／三分之一／一半／三分之二／整列。Unit：數字卡數字後面的單位（例如「項低於最低庫存」），沒填＝「筆數」。
// 清單也可以放按鈕（每一列一個，例如「入庫」），規則同摘要上的按鈕。NewestFirst：清單在排序條件之後依建立時間新到舊（例如「最近出貨」）。
// EmptyText：清單沒有資料時顯示的一句話（例如「今天沒有要進的貨」），沒填用預設。
// GroupBy：長條圖的分組欄是日期時，month＝依月份分組、依月份排（趨勢）。RowLimit：清單先只列最近幾筆（1–20），旁邊「看全部」。Alert：數字卡「大於 0 時標示為提醒」。
/// <param name="RoleIds">給哪些職務看；空的代表全部成員。</param>
/// <param name="Position">工作區共用的頁面順序（管理者排）；也決定成員先進哪一頁。新頁面排最後。</param>
public sealed record Dashboard(Guid Id, Guid TenantId, string Name, IReadOnlyList<DashboardWidget> Widgets, int Version, IReadOnlyList<Guid> RoleIds, int Position = 0);
public sealed record ReorderDashboardsRequest(IReadOnlyList<Guid>? PageIds);
/// <param name="RoleIds">null：新增時為全部人，修改時維持原設定。</param>
public sealed record SaveDashboardRequest(string? Name, IReadOnlyList<DashboardWidget>? Widgets, int ExpectedVersion = 0, IReadOnlyList<Guid>? RoleIds = null);
public sealed record DashboardDataRequest(IReadOnlyList<DashboardWidget>? Widgets);
public sealed record WidgetGroup(string? Key, long Count, decimal? Value);
public sealed record WidgetResult(Guid WidgetId, long? Count, decimal? Value, IReadOnlyList<WidgetGroup>? Groups, string? ErrorCode = null, string? Error = null);
/// <param name="FollowRecordId">跟著的清單目前選的那筆；清單有設定「跟著」但還沒選時回空清單。</param>
public sealed record ListBlockRequest(Guid? FollowRecordId = null, int Page = 1, int PageSize = 20);

public interface IDashboardRepository
{
    Task<IReadOnlyList<Dashboard>> ListAsync(Guid tenantId, CancellationToken token);
    Task<Dashboard?> GetAsync(Guid tenantId, Guid id, CancellationToken token);
    Task SaveAsync(Dashboard dashboard, bool create, CancellationToken token);
    Task DeleteAsync(Guid tenantId, Guid id, int version, CancellationToken token);
    /// <summary>依清單順序寫入 Position；清單必須剛好是工作區全部頁面，否則回 409 page_order_changed。</summary>
    Task ReorderAsync(Guid tenantId, IReadOnlyList<Guid> ids, CancellationToken token);
}

public sealed class DashboardManagement(
    IDashboardRepository dashboards, ITableRepository tables, IReportRepository reports, ITenantContext tenant,
    RecordManagement records, IJobRoleRepository jobRoles, IPageViewerContext viewers, ListHighlighting highlighting,
    TableMint.Application.Inbox.IInboxRepository? inbox = null)
{
    public const string InboxSource = "inbox";
    private static readonly string[] Sizes = ["quarter", "small", "medium", "wide", "large"];
    private const int MaxUnit = 20;
    public const int MaxWidgets = 24;
    public const int MaxLinkedColumns = 8;
    public const int MaxHighlights = 5;
    public const int MaxActions = 3;
    private const int MaxLabel = 40;
    private const int MaxActionLabel = 20;
    // 連結帶來的欄位只顯示使用者填的或算好存起來的值（帶入欄本身也是讀取時才算，不再往下串）。
    private static readonly FieldType[] LinkedColumnTypes = [FieldType.Text, FieldType.Number, FieldType.Date, FieldType.SingleSelect, FieldType.Formula];
    private const int MaxText = 100;

    /// <summary>目前的人看得到的頁面。管理者帶 asRoleId 時只列這個職務看得到的（預覽）。</summary>
    public async Task<IReadOnlyList<Dashboard>> ListAsync(Guid? asRoleId, CancellationToken token)
    {
        var viewer = await viewers.GetAsync(token);
        if (asRoleId is not null)
        {
            if (!viewer.IsAdmin) throw new ForbiddenException("admin_required", "Only admins can preview job roles.");
            var role = await jobRoles.GetAsync(tenant.TenantId, asRoleId.Value, token)
                ?? throw new NotFoundException("job_role_not_found", "Job role was not found.");
            viewer = viewer.As(role);
        }
        return (await dashboards.ListAsync(tenant.TenantId, token)).Where(d => viewer.CanSee(d.RoleIds)).ToArray();
    }

    /// <summary>讀一個頁面；沒給這個人看的頁面回 403 page_forbidden（直接開網址也一樣）。</summary>
    public async Task<Dashboard> GetAsync(Guid id, CancellationToken token)
    {
        var dashboard = await LoadAsync(id, token);
        var viewer = await viewers.GetAsync(token);
        if (!viewer.CanSee(dashboard.RoleIds)) throw new ForbiddenException("page_forbidden", "This page is not shared with your job roles.");
        return dashboard;
    }

    private async Task<Dashboard> LoadAsync(Guid id, CancellationToken token) =>
        await dashboards.GetAsync(tenant.TenantId, id, token) ?? throw new NotFoundException("dashboard_not_found", "Dashboard was not found.");

    public async Task<Dashboard> SaveAsync(Guid? id, SaveDashboardRequest request, CancellationToken token)
    {
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxText)
            throw new RequestValidationException("invalid_dashboard_name", "Dashboard name must contain 1 to 100 characters.");
        var widgets = request.Widgets ?? [];
        if (widgets.Count > MaxWidgets) throw Invalid($"A dashboard can contain at most {MaxWidgets} widgets.");
        if (widgets.Any(w => w is null || w.Id == Guid.Empty) || widgets.Select(w => w.Id).Distinct().Count() != widgets.Count)
            throw Invalid("Widgets need distinct ids.");
        var normalized = new List<DashboardWidget>();
        var schemas = new Dictionary<Guid, Table>();
        foreach (var widget in widgets)
        {
            if (widget.Source is not null) { normalized.Add(NormalizeSourced(widget)); continue; }
            var resolved = await ResolveAsync(widget, token);
            normalized.Add(resolved.Widget);
            schemas[resolved.Table.Id] = resolved.Table;
        }
        ValidateFollows(normalized, schemas);

        Dashboard? existing = null;
        if (id is not null)
        {
            existing = await LoadAsync(id.Value, token);
            if (existing.Version != request.ExpectedVersion) throw new ConflictException("dashboard_version_conflict", "Dashboard has changed.");
        }
        var roleIds = request.RoleIds is null ? existing?.RoleIds ?? [] : await ValidateRolesAsync(request.RoleIds, token);
        var dashboard = new Dashboard(id ?? Guid.NewGuid(), tenant.TenantId, name, normalized, id is null ? 1 : request.ExpectedVersion + 1, roleIds);
        await dashboards.SaveAsync(dashboard, id is null, token);
        return dashboard;
    }

    public async Task DeleteAsync(Guid id, int version, CancellationToken token)
    {
        _ = await LoadAsync(id, token);
        await dashboards.DeleteAsync(tenant.TenantId, id, version, token);
    }

    /// <summary>管理者排頁面順序：送整個工作區的頁面 Id（每頁一次）。別人剛新增或刪除頁面時回 409，前端重讀再排。</summary>
    public async Task<IReadOnlyList<Dashboard>> ReorderAsync(ReorderDashboardsRequest request, CancellationToken token)
    {
        var ids = request.PageIds ?? [];
        if (ids.Distinct().Count() != ids.Count)
            throw new RequestValidationException("invalid_page_order", "Each page must appear once.");
        await dashboards.ReorderAsync(tenant.TenantId, ids, token);
        return await dashboards.ListAsync(tenant.TenantId, token);
    }

    /// <summary>已保存頁面的數字卡與長條圖（先檢查這個人看得到這頁）。</summary>
    public async Task<IReadOnlyList<WidgetResult>> ComputePageAsync(Guid id, CancellationToken token)
    {
        var dashboard = await GetAsync(id, token);
        return await ComputeAsync(new DashboardDataRequest(dashboard.Widgets), token);
    }

    // 已保存或編輯中的元件都走這裡；單一元件失效（表被刪、欄位停用、分組過多）只標記該元件，不讓整頁失敗。
    // 清單與明細不在這裡算（清單走 QueryListAsync，明細讀單筆資料）。
    public async Task<IReadOnlyList<WidgetResult>> ComputeAsync(DashboardDataRequest request, CancellationToken token)
    {
        var widgets = request.Widgets ?? [];
        if (widgets.Count > MaxWidgets) throw Invalid($"At most {MaxWidgets} widgets can be calculated at once.");
        var results = new List<WidgetResult>();
        foreach (var widget in widgets)
        {
            if (widget is null) throw Invalid("Widget cannot be null.");
            if (widget.Type is "list" or "detail") continue;
            try
            {
                if (widget.Source is not null)
                {
                    NormalizeSourced(widget);
                    if (inbox is null) throw new NotFoundException("inbox_unavailable", "Inbox is not available.");
                    var pending = await inbox.CountPendingAsync(tenant.TenantId, token);
                    results.Add(new(widget.Id, pending, pending, null));
                    continue;
                }
                var resolved = await ResolveAsync(widget, token);
                var report = await reports.AggregateAsync(tenant.TenantId, widget.TableId, resolved.Query, resolved.ValueKey, resolved.GroupKey, token,
                    resolved.Widget.GroupBy == "month");
                var metric = resolved.Widget.Metric;
                results.Add(new(widget.Id, report.Count, Value(metric, report.Count, report.Sum),
                    resolved.GroupKey is null ? null : report.Groups.Select(g => new WidgetGroup(g.Key, g.Count, Value(metric, g.Count, g.Sum))).ToArray()));
            }
            catch (Exception error) when (error is RequestValidationException or NotFoundException)
            {
                var (code, message) = error switch
                {
                    RequestValidationException v => (v.Code, v.Message),
                    NotFoundException n => (n.Code, n.Message),
                    _ => ("error", error.Message),
                };
                results.Add(new(widget.Id, null, null, null, code, message));
            }
        }
        return results;
    }

    /// <summary>
    /// 頁面上的清單：先檢查頁面權限，再把區塊的篩選、排序、顯示欄位（加上「跟著」的連結條件）交給共用檢視同一條查詢
    /// （RecordManagement.QueryViewAsync），所以篩選、排序、筆數與分頁都在後端。
    /// 有標紅條件時，同一個查詢的全部資料也在後端套規則（ListHighlighting），回傳這一頁哪幾列標紅與全部的標紅筆數。
    /// </summary>
    public async Task<ListBlockPage> QueryListAsync(Guid id, Guid widgetId, ListBlockRequest request, CancellationToken token)
    {
        var dashboard = await GetAsync(id, token);
        // 清單，或資料表來源的數字卡（點數字卡看同條件的資料）。
        var widget = dashboard.Widgets.SingleOrDefault(w => w.Id == widgetId && (w.Type == "list" || (w.Type == "kpi" && w.Source is null)))
            ?? throw new NotFoundException("widget_not_found", "List block was not found.");
        var filters = (widget.Filters ?? []).ToList();
        if (widget.Type == "kpi")
        {
            // 平均只算有值的資料（同 ResolveAsync），列出的筆數才會和數字卡下方的筆數一致。
            if (widget.Metric == "avg" && widget.ValueFieldId is { } valueField) filters.Add(new ViewFilter(valueField, "notEmpty"));
            widget = widget with { Sorts = null, VisibleFieldIds = null, Highlights = null, FollowWidgetId = null, FollowFieldId = null };
        }
        if (widget.FollowWidgetId is not null && widget.FollowFieldId is { } followField)
        {
            if (request.FollowRecordId is not { } selected)
                return new ListBlockPage([], request.Page, request.PageSize, 0, widget.Highlights is { Count: > 0 } ? new ListFlags(new Dictionary<Guid, IReadOnlyList<string>>(), 0) : null);
            filters.Add(new ViewFilter(followField, "eq", JsonSerializer.SerializeToElement(selected.ToString("D"))));
        }
        var definition = new ViewDefinition(filters, widget.Sorts, widget.VisibleFieldIds, ApprovalStates: widget.ApprovalStates, NewestFirst: widget.Type == "list" && widget.NewestFirst == true);
        var page = await records.QueryViewAsync(widget.TableId, new ViewQueryRequest(definition, request.Page, request.PageSize), token);
        ListFlags? flags = null;
        if (widget.Highlights is { Count: > 0 })
        {
            var table = await tables.GetAsync(tenant.TenantId, widget.TableId, token)
                ?? throw new NotFoundException("table_not_found", "Table was not found.");
            flags = await highlighting.FlagAsync(widget, table, ViewQueryRules.Validate(table, definition), page.TotalCount, page.Items, token);
        }
        return new ListBlockPage(page.Items, page.Page, page.PageSize, page.TotalCount, flags);
    }

    /// <summary>
    /// 唯讀摘要上的按鈕：先檢查這個人看得到這頁，再照區塊保存的設定（哪個欄位改成哪個值）呼叫一般的更新
    /// （RecordManagement.UpdateAsync：驗證、版本、計算、規則、修改紀錄都相同）。前端只送哪一筆與看到的版本。
    /// </summary>
    public async Task<RecordView> RunActionAsync(Guid id, Guid widgetId, Guid actionId, RunBlockActionRequest request, CancellationToken token)
    {
        var dashboard = await GetAsync(id, token);
        var widget = dashboard.Widgets.SingleOrDefault(w => w.Id == widgetId && w.Type is "detail" or "list")
            ?? throw new NotFoundException("widget_not_found", "Block was not found.");
        var action = widget.Actions?.SingleOrDefault(a => a.Id == actionId)
            ?? throw new NotFoundException("block_action_not_found", "Button was not found.");
        var table = await tables.GetAsync(tenant.TenantId, widget.TableId, token)
            ?? throw new NotFoundException("table_not_found", "The widget's table was not found.");
        if (action.Kind == "create") return await RunCreateAsync(table, action.Create!, request.RecordId, token);
        var field = table.Fields.SingleOrDefault(f => f.Id == action.FieldId && f.IsActive && f.Type == FieldType.SingleSelect && f.SelectOptions.Any(o => o.IsActive && o.Value == action.Value))
            ?? throw new RequestValidationException("block_action_invalid", "The button's field or option no longer exists.");
        var data = JsonSerializer.SerializeToElement(new Dictionary<string, string> { [field.FieldKey] = action.Value });
        return await records.UpdateAsync(widget.TableId, request.RecordId, new UpdateRecordRequest(data, request.ExpectedVersion), token);
    }

    /// <summary>
    /// 「新增一筆〔另一張表〕並帶入欄位」：照保存的對應（沿用規則的跨表新增檢查，以目前的欄位重新檢查一次）組出資料，
    /// 再呼叫一般的新增（RecordManagement.CreateAsync：預設值、驗證、連結、計算、規則、修改紀錄都相同）。
    /// </summary>
    private async Task<RecordView> RunCreateAsync(Table table, AutomationCreate create, Guid recordId, CancellationToken token)
    {
        var source = await records.GetAsync(table.Id, recordId, token)
            ?? throw new NotFoundException("record_not_found", "Record was not found.");
        IReadOnlyList<Table> targets;
        try { targets = await AutomationRules.ValidateCreatesAsync(tables, table, new AutomationDefinition("create", null, null, null, [create]), token); }
        catch (Exception error) when (error is RequestValidationException or RecordValidationException)
        {
            throw new RequestValidationException("block_action_invalid", "The button's table or fields no longer match.");
        }
        var target = targets[0];
        var today = JsonSerializer.SerializeToElement(FormRules.Today(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var mapping in create.Values!)
        {
            var field = target.Fields.Single(f => f.Id == mapping.FieldId);
            JsonElement? value = mapping.Source switch
            {
                "value" => mapping.Value,
                "today" => today,
                "record" => JsonSerializer.SerializeToElement(recordId.ToString("D")),
                _ => AutomationRules.ConvertValue(table.Fields.Single(f => f.Id == mapping.SourceFieldId), field, source.Data),
            };
            if (value is JsonElement element && element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) values[field.FieldKey] = element.Clone();
        }
        return await records.CreateAsync(target.Id, new CreateRecordRequest(JsonSerializer.SerializeToElement(values)), token);
    }

    private static string? Unit(DashboardWidget widget) => Short(widget.Unit, MaxUnit, "A unit");
    private static int? RowLimit(int? limit) => limit is null ? null : limit is >= 1 and <= 20 ? limit : throw Invalid("A list can show 1 to 20 rows first.");

    private static string? Short(string? value, int max, string what)
    {
        var text = value?.Trim();
        if (text?.Length > max) throw Invalid($"{what} can have at most {max} characters.");
        return string.IsNullOrEmpty(text) ? null : text;
    }

    // 收件匣來源的數字卡：只有數字卡、只算筆數，沒有資料表的設定。
    private static DashboardWidget NormalizeSourced(DashboardWidget widget)
    {
        if (widget.Source != InboxSource) throw Invalid("A number card source must be a table or the inbox.");
        if (widget.Type != "kpi") throw Invalid("Only number cards can count the inbox.");
        var title = widget.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > MaxText) throw Invalid("Widget title must contain 1 to 100 characters.");
        if (!Sizes.Contains(widget.Size)) throw Invalid("Widget size must be quarter, small, medium, wide or large.");
        if (widget.Filters is { Count: > 0 } || widget.Sorts is { Count: > 0 } || widget.VisibleFieldIds is { Count: > 0 } || widget.ValueFieldId is not null || widget.GroupFieldId is not null
            || widget.FollowWidgetId is not null || widget.FollowFieldId is not null || widget.LinkedColumns is { Count: > 0 } || widget.DetailMode is not null
            || widget.Labels is { Count: > 0 } || widget.Highlights is { Count: > 0 } || widget.Actions is { Count: > 0 } || widget.Metric is not (null or "count")
            || widget.GroupBy is not null || widget.RowLimit is not null)
            throw Invalid("The inbox card only counts messages waiting to be confirmed.");
        return widget with { Title = title, TableId = Guid.Empty, Metric = "count", Filters = null, Alert = widget.Alert == true ? true : null, Unit = Unit(widget), EmptyText = null };
    }

    private async Task<IReadOnlyList<Guid>> ValidateRolesAsync(IReadOnlyList<Guid> ids, CancellationToken token)
    {
        var distinct = ids.Distinct().ToArray();
        var known = (await jobRoles.ListAsync(tenant.TenantId, token)).Select(r => r.Id).ToHashSet();
        if (distinct.Any(r => !known.Contains(r))) throw new NotFoundException("job_role_not_found", "Job role was not found.");
        return distinct;
    }

    // 「跟著」只能指向同頁的清單；清單用本表指向對方資料表的連結欄，明細必須和對方同一張表；不能互相跟成一圈。
    private static void ValidateFollows(IReadOnlyList<DashboardWidget> widgets, IReadOnlyDictionary<Guid, Table> schemas)
    {
        var byId = widgets.ToDictionary(w => w.Id);
        foreach (var widget in widgets)
        {
            if (widget.FollowWidgetId is not { } targetId)
            {
                if (widget.Type == "detail") throw Invalid("A detail block must follow a list block.");
                continue;
            }
            if (targetId == widget.Id || !byId.TryGetValue(targetId, out var target) || target.Type != "list")
                throw Invalid("A block can only follow another list block on the same page.");
            if (widget.Type == "detail")
            {
                if (widget.FollowFieldId is null)
                {
                    if (target.TableId != widget.TableId) throw Invalid("A detail block shows a record of the list it follows.");
                    continue;
                }
                // 跟著選的那筆「連到的」資料：連結欄在對方清單的表上，指向明細這張表。
                var source = schemas[target.TableId].Fields.SingleOrDefault(f => f.Id == widget.FollowFieldId && f.IsActive && f.Type == FieldType.Link);
                if (source?.LinkedTableId != widget.TableId) throw Invalid("A detail block can follow a link of the followed list to this table.");
                continue;
            }
            var link = schemas[widget.TableId].Fields.SingleOrDefault(f => f.Id == widget.FollowFieldId && f.IsActive && f.Type == FieldType.Link);
            if (link?.LinkedTableId != target.TableId) throw Invalid("Following a list needs a link field to the followed table.");
        }
        foreach (var widget in widgets)
        {
            var current = widget;
            for (var steps = 0; current.FollowWidgetId is { } next; steps++)
            {
                if (steps >= widgets.Count) throw Invalid("Blocks cannot follow each other in a loop.");
                current = byId[next];
            }
        }
    }

    private static decimal? Value(string metric, long count, decimal? sum) => metric switch
    {
        "count" => count,
        "sum" => sum ?? 0,
        _ => count == 0 ? null : decimal.Round((sum ?? 0) / count, 4),
    };

    private async Task<(DashboardWidget Widget, Table Table, ValidatedQuery Query, string? ValueKey, string? GroupKey)> ResolveAsync(DashboardWidget widget, CancellationToken token)
    {
        if (widget.Type is not ("kpi" or "bar" or "list" or "detail")) throw Invalid("Widget type must be kpi, bar, list or detail.");
        var title = widget.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > MaxText) throw Invalid("Widget title must contain 1 to 100 characters.");
        if (!Sizes.Contains(widget.Size)) throw Invalid("Widget size must be quarter, small, medium, wide or large.");
        if (widget.Alert == true && widget.Type != "kpi") throw Invalid("Only number cards can be marked as alerts.");
        var table = await tables.GetAsync(tenant.TenantId, widget.TableId, token)
            ?? throw new NotFoundException("table_not_found", "The widget's table was not found.");
        var filters = widget.Filters ?? [];

        if (widget.Type is "list" or "detail")
        {
            if (widget.ValueFieldId is not null || widget.GroupFieldId is not null) throw Invalid("List and detail blocks do not calculate values.");
            var summary = widget.Type == "detail" && widget.DetailMode == "summary";
            if (widget.DetailMode is not (null or "form" or "summary") || (widget.Type == "list" && widget.DetailMode is not null))
                throw Invalid("Only a detail block can be a form or a summary.");
            if (widget.Type == "detail" && (filters.Count > 0 || widget.Sorts is { Count: > 0 } || (widget.VisibleFieldIds is { Count: > 0 } && !summary)
                || widget.LinkedColumns is { Count: > 0 } || widget.Highlights is { Count: > 0 }))
                throw Invalid("A detail block only follows a list.");
            if (widget.Actions is { Count: > 0 } && !summary && widget.Type != "list") throw Invalid("Buttons are only on a summary detail block or a list.");
            if (!string.IsNullOrWhiteSpace(widget.Unit)) throw Invalid("Only number cards have a unit.");
            var sorts = widget.Type == "list" && widget.Sorts is { Count: > 0 } s ? s : null;
            // 顯示的欄位之後被刪除（找不到或停用）時略過，同連結帶來的欄位，不讓整個頁面存不了；重複仍由 ViewQueryRules 拒絕。
            var visible = widget.VisibleFieldIds is { Count: > 0 } v
                ? v.Where(id => table.Fields.Any(f => f.Id == id && f.IsActive)).ToArray()
                : null;
            if (visible is { Length: 0 }) visible = null;
            if (summary && visible is null) throw Invalid("A summary shows at least one field.");
            var listQuery = ViewQueryRules.Validate(table, new ViewDefinition(filters, sorts, visible, ApprovalStates: widget.ApprovalStates));
            if (widget.FollowWidgetId is null && widget.FollowFieldId is not null) throw Invalid("A link filter needs a followed list.");
            var linked = widget.Type == "list" ? await ValidateLinkedColumnsAsync(table, widget.LinkedColumns, token) : null;
            var columns = await ColumnsAsync(table, visible, linked, token);
            return (widget with
            {
                Title = title, Filters = filters, Sorts = sorts, VisibleFieldIds = visible, Metric = "count", Alert = null, LinkedColumns = linked,
                ApprovalStates = widget.Type == "list" ? listQuery.ApprovalStates : (widget.ApprovalStates is { Count: > 0 } ? throw Invalid("A detail block only follows a list.") : null),
                DetailMode = widget.Type == "detail" ? (summary ? "summary" : "form") : null,
                Labels = ValidateLabels(widget.Labels, columns),
                Highlights = widget.Type == "list" ? ValidateHighlights(widget.Highlights, columns) : null,
                Actions = summary || widget.Type == "list" ? await ValidateActionsAsync(widget.Actions, table, token) : null,
                Unit = null,
                NewestFirst = widget.Type == "list" && widget.NewestFirst == true ? true : null,
                RowLimit = widget.Type == "list" ? RowLimit(widget.RowLimit) : null,
                GroupBy = widget.GroupBy is null ? null : throw Invalid("Only bar charts can group by month."),
                EmptyText = widget.Type == "list" ? Short(widget.EmptyText, MaxLabel, "An empty list message") : null,
            }, table, listQuery, null, null);
        }

        if (widget.Metric is not ("count" or "sum" or "avg")) throw Invalid("Widget metric must be count, sum or avg.");
        if (widget.Sorts is { Count: > 0 } || widget.VisibleFieldIds is { Count: > 0 } || widget.FollowWidgetId is not null || widget.FollowFieldId is not null || widget.LinkedColumns is { Count: > 0 })
            throw Invalid("Charts do not list or follow records.");
        if (widget.DetailMode is not null || widget.Labels is { Count: > 0 } || widget.Highlights is { Count: > 0 } || widget.Actions is { Count: > 0 })
            throw Invalid("Charts do not have columns or buttons.");
        var query = ViewQueryRules.Validate(table, new ViewDefinition(filters, ApprovalStates: widget.ApprovalStates));

        string? valueKey = null;
        if (widget.Metric == "count")
        {
            if (widget.ValueFieldId is not null) throw Invalid("Count widgets do not use a value field.");
        }
        else
        {
            var field = table.Fields.SingleOrDefault(f => f.Id == widget.ValueFieldId && f.IsActive && f.Type is FieldType.Number or FieldType.Formula)
                ?? throw Invalid("Sum and average need an active number or formula field of this table.");
            valueKey = field.FieldKey;
            // 平均只算有值的資料；空白不當 0，否則會把平均拉低。
            if (widget.Metric == "avg") query = query with { Filters = [.. query.Filters, new QueryFilter(field.FieldKey, field.Type, "notEmpty", null)] };
        }

        string? groupKey = null, groupBy = null;
        if (widget.Type == "kpi")
        {
            if (widget.GroupFieldId is not null || widget.GroupBy is not null) throw Invalid("KPI widgets do not use a grouping field.");
        }
        else
        {
            var field = table.Fields.SingleOrDefault(f => f.Id == widget.GroupFieldId && f.IsActive && f.Type is FieldType.Text or FieldType.SingleSelect or FieldType.Link or FieldType.Date)
                ?? throw Invalid("Bar charts need an active text, select, link or date field of this table to group by.");
            groupKey = field.FieldKey;
            if (widget.GroupBy is not null)
            {
                if (widget.GroupBy != "month" || field.Type != FieldType.Date) throw Invalid("Only a date field can be grouped by month.");
                groupBy = "month";
            }
        }
        if (widget.Type != "kpi" && !string.IsNullOrWhiteSpace(widget.Unit)) throw Invalid("Only number cards have a unit.");
        return (widget with { Title = title, Filters = filters, Sorts = null, VisibleFieldIds = null, LinkedColumns = null, Alert = widget.Type == "kpi" && widget.Alert == true ? true : null,
            Unit = Unit(widget), NewestFirst = null, EmptyText = null, RowLimit = widget.RowLimit is null ? null : throw Invalid("Only lists show a few rows."),
            GroupBy = groupBy, ApprovalStates = query.ApprovalStates }, table, query, valueKey, groupKey);
    }

    // 區塊顯示的欄（Key → 是不是數字）：選定的欄位（沒選＝這張表全部啟用的欄位），加上連結帶來的欄位。
    private async Task<IReadOnlyDictionary<string, FieldType>> ColumnsAsync(Table table, IReadOnlyList<Guid>? visible, IReadOnlyList<LinkedColumn>? linked, CancellationToken token)
    {
        static FieldType Numeric(FieldDefinition field) => field.Type;
        var columns = new Dictionary<string, FieldType>();
        var active = table.Fields.Where(f => f.IsActive).ToDictionary(f => f.Id);
        foreach (var fieldId in visible ?? [.. active.Keys])
            if (active.TryGetValue(fieldId, out var field)) columns[fieldId.ToString("D")] = Numeric(field);
        var targets = new Dictionary<Guid, Table?>();
        foreach (var column in linked ?? [])
        {
            var targetId = active[column.LinkFieldId].LinkedTableId!.Value;
            if (!targets.TryGetValue(targetId, out var target)) targets[targetId] = target = await tables.GetAsync(tenant.TenantId, targetId, token);
            var field = target?.Fields.Single(f => f.Id == column.FieldId);
            if (field is not null) columns[$"{column.LinkFieldId:D}/{column.FieldId:D}"] = Numeric(field);
        }
        return columns;
    }

    // 欄名改短：欄已不在區塊上（被取消顯示或欄位刪除）就略過；名稱空白代表用原名。
    private static IReadOnlyList<ColumnLabel>? ValidateLabels(IReadOnlyList<ColumnLabel>? labels, IReadOnlyDictionary<string, FieldType> columns)
    {
        if (labels is not { Count: > 0 }) return null;
        if (labels.Any(l => l is null) || labels.Select(l => l.Key).Distinct().Count() != labels.Count) throw Invalid("Each column can be renamed once.");
        var kept = new List<ColumnLabel>();
        foreach (var label in labels)
        {
            var text = label.Label?.Trim() ?? "";
            if (text.Length > MaxLabel) throw Invalid($"A column name can have at most {MaxLabel} characters.");
            if (text.Length > 0 && label.Key is not null && columns.ContainsKey(label.Key)) kept.Add(new ColumnLabel(label.Key, text));
        }
        return kept.Count > 0 ? kept : null;
    }

    // 標色：只比數字欄；比較的欄不在區塊上就略過這條（同連結帶來的欄位被刪），欄不是數字才拒絕。
    private static IReadOnlyList<ListHighlight>? ValidateHighlights(IReadOnlyList<ListHighlight>? highlights, IReadOnlyDictionary<string, FieldType> columns)
    {
        if (highlights is not { Count: > 0 }) return null;
        if (highlights.Count > MaxHighlights) throw Invalid($"A list can have at most {MaxHighlights} highlight rules.");
        var kept = new List<ListHighlight>();
        foreach (var rule in highlights)
        {
            if (rule is null || rule.Operator is not ("gt" or "lt")) throw Invalid("A highlight compares with greater than or less than.");
            static bool Numeric(FieldType type) => type is FieldType.Number or FieldType.Formula;
            if (rule.Today == true)
            {
                // 日期欄和今天比（例如出貨日期早於今天＝延遲）。
                if (rule.Threshold is not null || rule.CompareKey is not null) throw Invalid("A date highlight compares with today only.");
                if (rule.Key is null || !columns.TryGetValue(rule.Key, out var type)) continue;
                if (type != FieldType.Date) throw Invalid("Only a date column can be compared with today.");
                kept.Add(rule with { Today = true });
                continue;
            }
            if ((rule.Threshold is null) == (rule.CompareKey is null)) throw Invalid("A highlight compares with a number or another column.");
            var keys = rule.CompareKey is null ? [rule.Key] : new[] { rule.Key, rule.CompareKey };
            if (keys.Any(key => key is null || !columns.ContainsKey(key))) continue;
            if (keys.Any(key => !Numeric(columns[key]))) throw Invalid("A highlight can only compare number or formula columns.");
            if (rule.CompareKey == rule.Key) throw Invalid("A highlight compares two different columns.");
            kept.Add(rule with { Today = null });
        }
        return kept.Count > 0 ? kept : null;
    }

    // 按鈕：改這張表的一個單選欄成某個啟用中的選項，或在另一張表新增一筆並帶入欄位。
    private async Task<IReadOnlyList<BlockAction>?> ValidateActionsAsync(IReadOnlyList<BlockAction>? actions, Table table, CancellationToken token)
    {
        if (actions is not { Count: > 0 }) return null;
        if (actions.Count > MaxActions) throw Invalid($"A block can have at most {MaxActions} buttons.");
        if (actions.Any(a => a is null || a.Id == Guid.Empty) || actions.Select(a => a.Id).Distinct().Count() != actions.Count) throw Invalid("Buttons need distinct ids.");
        var kept = new List<BlockAction>();
        foreach (var action in actions)
        {
            var label = action.Label?.Trim() ?? "";
            if (label.Length is 0 or > MaxActionLabel) throw Invalid($"A button label must contain 1 to {MaxActionLabel} characters.");
            if (action.Kind == "create")
            {
                if (await ValidateCreateActionAsync(action.Create, table, token) is { } create)
                    kept.Add(action with { Label = label, FieldId = Guid.Empty, Value = "", Create = create });
                continue;
            }
            if (action.Kind is not (null or "set") || action.Create is not null) throw Invalid("A button changes a field or creates a record.");
            var field = table.Fields.SingleOrDefault(f => f.Id == action.FieldId);
            // 欄位之後被刪除、或選項被停用：略過這個按鈕（同欄名與標色），不讓整個頁面存不了。
            if (field is null || !field.IsActive) continue;
            if (field.Type != FieldType.SingleSelect) throw Invalid("A button changes an active single select field of this table.");
            if (!field.SelectOptions.Any(o => o.Value == action.Value)) throw Invalid("A button sets an option of the field.");
            if (!field.SelectOptions.Any(o => o.IsActive && o.Value == action.Value)) continue;
            kept.Add(action with { Label = label, Kind = null });
        }
        return kept.Count > 0 ? kept : null;
    }

    // 新增一筆的按鈕：同規則的跨表新增檢查（目標表在同工作區、欄位可寫不重複、來源與目標型別相容）。
    // 目標表被刪、或對應的欄位之後被刪除／停用時略過那一項（同其他舊設定），全部沒了就略過這個按鈕。
    private async Task<AutomationCreate?> ValidateCreateActionAsync(AutomationCreate? create, Table table, CancellationToken token)
    {
        if (create?.Values is not { Count: > 0 and <= AutomationRules.MaxMappings } values)
            throw Invalid($"A button that creates a record needs 1 to {AutomationRules.MaxMappings} field values.");
        if (create.TableId == table.Id) throw Invalid("A button creates a record in another table.");
        var target = await tables.GetAsync(tenant.TenantId, create.TableId, token);
        if (target is null) return null;
        static bool Alive(Table owner, Guid? id) => owner.Fields.Any(f => f.Id == id && f.IsActive);
        var kept = values.Where(v => v is not null && Alive(target, v.FieldId) && (v.Source != "field" || Alive(table, v.SourceFieldId))).ToArray();
        if (kept.Length == 0) return null;
        create = create with { Values = kept };
        try { await AutomationRules.ValidateCreatesAsync(tables, table, new AutomationDefinition("create", null, null, null, [create]), token); }
        catch (RequestValidationException error) { throw Invalid(error.Message); }
        catch (RecordValidationException error) { throw Invalid(string.Join("; ", error.Errors.Select(e => e.Message))); }
        return create;
    }



    // 清單顯示連結對方表的欄位：連結欄要是這張表的連結，對方欄位要是可直接顯示的類型。
    // 連結欄或對方欄位之後被刪除（停用或找不到）時直接略過，不讓整個頁面存不了；類型不對才拒絕。
    private async Task<IReadOnlyList<LinkedColumn>?> ValidateLinkedColumnsAsync(Table table, IReadOnlyList<LinkedColumn>? columns, CancellationToken token)
    {
        if (columns is not { Count: > 0 }) return null;
        if (columns.Count > MaxLinkedColumns) throw Invalid($"A list can show at most {MaxLinkedColumns} fields from linked tables.");
        if (columns.Any(c => c is null) || columns.Distinct().Count() != columns.Count) throw Invalid("Linked columns must be distinct.");
        var kept = new List<LinkedColumn>();
        var targets = new Dictionary<Guid, Table?>();
        foreach (var column in columns)
        {
            var link = table.Fields.SingleOrDefault(f => f.Id == column.LinkFieldId && f.IsActive);
            if (link is null) continue;
            if (link.Type != FieldType.Link || link.LinkedTableId is not { } targetId) throw Invalid("A linked column needs a link field of this table.");
            if (!targets.TryGetValue(targetId, out var target))
                targets[targetId] = target = await tables.GetAsync(tenant.TenantId, targetId, token);
            var field = target?.Fields.SingleOrDefault(f => f.Id == column.FieldId && f.IsActive);
            if (field is null) continue;
            if (!LinkedColumnTypes.Contains(field.Type))
                throw Invalid("A linked column must show a text, number, date, select or formula field of the linked table.");
            kept.Add(column);
        }
        return kept.Count > 0 ? kept : null;
    }

    private static RequestValidationException Invalid(string message) => new("invalid_dashboard_widget", message);
}
