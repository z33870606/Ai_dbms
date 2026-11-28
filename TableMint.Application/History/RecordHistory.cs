using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Domain.Tables;

namespace TableMint.Application.History;

/// <summary>修改紀錄的來源。前端依此顯示「手動修改」「批次貼上」等白話說明。</summary>
public static class ChangeSources
{
    public const string Manual = "manual";
    public const string Batch = "batch";
    public const string Import = "import";
    public const string Template = "template";
    public const string Automation = "automation";
    public const string Formula = "formula";
    public const string Schema = "schema";
    public const string Restore = "restore";
    public const string Inbox = "inbox";
}

public static class ChangeKinds
{
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
    public const string Restored = "restored";
}

public sealed record ChangeActor(string? Id, string? Name);

/// <summary>
/// 目前這次請求的寫入來源與操作者。寫入資料庫的地方（儲存層）在每次新增／修改／刪除資料時讀取，
/// 因此所有寫入路徑（格線、批次、匯入、範本、規則、公式重算、復原）都會留下紀錄，不必逐一傳參數。
/// 以 AsyncLocal 保存：內層設定的來源優先，離開範圍後恢復外層。
/// </summary>
public static class ChangeAmbient
{
    private static readonly AsyncLocal<string?> source = new();
    private static readonly AsyncLocal<ChangeActor?> actor = new();
    private static readonly AsyncLocal<bool> quiet = new();
    private static readonly AsyncLocal<string?> reference = new();

    /// <summary>來源的出處（例如收件匣的哪一則訊息，「inbox:{id}」），寫進修改紀錄讓人追回原始資料。</summary>
    public static string? Reference => reference.Value;

    public static IDisposable Use(string value, string? sourceReference)
    {
        var previousSource = source.Value;
        var previousReference = reference.Value;
        source.Value = value;
        reference.Value = sourceReference;
        return new Reset(() => { source.Value = previousSource; reference.Value = previousReference; });
    }

    /// <summary>不寫修改紀錄（只用於每天重算「近 N 天」這類隨日期變動的統計，避免紀錄每天被灌滿）。</summary>
    public static bool Quiet => quiet.Value;

    public static IDisposable Silence()
    {
        var previous = quiet.Value;
        quiet.Value = true;
        return new Reset(() => quiet.Value = previous);
    }

    public static string Source => source.Value ?? ChangeSources.Manual;

    public static ChangeActor? Actor => actor.Value;

    public static IDisposable Use(string value)
    {
        var previous = source.Value;
        source.Value = value;
        return new Reset(() => source.Value = previous);
    }

    /// <summary>外層沒指定來源時才設定（例如批次寫入被匯入呼叫時仍記為匯入）。</summary>
    public static IDisposable UseIfUnset(string value) =>
        source.Value is null ? Use(value) : new Reset(() => { });

    public static IDisposable As(string? id, string? name)
    {
        var previous = actor.Value;
        actor.Value = new ChangeActor(id, name);
        return new Reset(() => actor.Value = previous);
    }

    private sealed class Reset(Action reset) : IDisposable
    {
        public void Dispose() => reset();
    }
}

public sealed record FieldChange(string Field, JsonElement? Before, JsonElement? After);

public static class RecordDiff
{
    /// <summary>逐欄比較前後資料；缺少的鍵視為空值。新增時 before 為 null。</summary>
    public static IReadOnlyList<FieldChange> Compute(JsonElement? before, JsonElement? after)
    {
        var old = Values(before);
        var next = Values(after);
        var changes = new List<FieldChange>();
        foreach (var key in old.Keys.Concat(next.Keys).Distinct(StringComparer.Ordinal))
        {
            var hasOld = old.TryGetValue(key, out var a);
            var hasNew = next.TryGetValue(key, out var b);
            if (hasOld && hasNew && JsonElement.DeepEquals(a, b)) continue;
            if (!hasOld && !hasNew) continue;
            changes.Add(new FieldChange(key, hasOld ? a : null, hasNew ? b : null));
        }
        return changes;
    }

    private static Dictionary<string, JsonElement> Values(JsonElement? data)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (data is not { ValueKind: JsonValueKind.Object } element) return values;
        foreach (var property in element.EnumerateObject())
        {
            // 空值與沒填同義，避免「null → 沒有這個鍵」被當成修改。
            if (property.Value.ValueKind is JsonValueKind.Null) continue;
            values[property.Name] = property.Value.Clone();
        }
        return values;
    }
}

public sealed record RecordChangeView(
    Guid Id,
    string Kind,
    string Source,
    string? ActorId,
    string? ActorName,
    DateTimeOffset At,
    int Version,
    IReadOnlyList<FieldChange> Changes,
    string? SourceRef = null);

public sealed record DeletedRecordView(
    Guid Id,
    int Version,
    JsonElement Data,
    DateTimeOffset DeletedAt,
    string? DeletedBy);

public sealed record DeletedRecordPage(IReadOnlyList<DeletedRecordView> Items, int TotalCount, int Page, int PageSize);

public interface IRecordHistoryStore
{
    /// <summary>一筆資料的修改紀錄，新到舊。已刪除的資料也可查。</summary>
    Task<IReadOnlyList<RecordChangeView>> ListAsync(Guid tenantId, Guid tableId, Guid recordId, int limit, CancellationToken token);

    /// <summary>回收區：這張表已刪除的資料，最近刪除的在前，含刪除者。</summary>
    Task<DeletedRecordPage> ListDeletedAsync(Guid tenantId, Guid tableId, int page, int pageSize, CancellationToken token);
}

public sealed class RecordHistoryManagement(IRecordHistoryStore store, ITableRepository tables, ITenantContext tenant)
{
    public const int MaxEntries = 200;
    public const int MaxPageSize = 100;

    public async Task<IReadOnlyList<RecordChangeView>> ListAsync(Guid tableId, Guid recordId, CancellationToken token)
    {
        await RequireTableAsync(tableId, token);
        return await store.ListAsync(tenant.TenantId, tableId, recordId, MaxEntries, token);
    }

    public async Task<DeletedRecordPage> ListDeletedAsync(Guid tableId, int page, int pageSize, CancellationToken token)
    {
        if (page < 1 || pageSize < 1 || pageSize > MaxPageSize)
            throw new RequestValidationException("invalid_page", $"Page must be at least 1 and page size between 1 and {MaxPageSize}.");
        await RequireTableAsync(tableId, token);
        return await store.ListDeletedAsync(tenant.TenantId, tableId, page, pageSize, token);
    }

    private async Task<Table> RequireTableAsync(Guid tableId, CancellationToken token) =>
        await tables.GetAsync(tenant.TenantId, tableId, token) is { DeletedAt: null } table
            ? table
            : throw new NotFoundException("table_not_found", "Table was not found.");
}
