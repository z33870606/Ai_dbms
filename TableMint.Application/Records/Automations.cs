using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Formulas;
using TableMint.Application.History;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

/// <summary>同筆動作：Source 省略或 "value" 為固定值；"today" 為台灣時間今天（只限日期欄）。</summary>
public sealed record AutomationAction(Guid FieldId, JsonElement Value, string? Source = null);
/// <summary>跨表新增的一個欄位對應。Source：value 固定值、field 本筆欄位、today 今天、record 連結到本筆、
/// created 連到同一條規則前面新增的那筆（例如先新增進貨單，再新增連到它的進貨明細；2026-12-01）。</summary>
public sealed record AutomationMapping(Guid FieldId, string Source, JsonElement? Value = null, Guid? SourceFieldId = null);
public sealed record AutomationCreate(Guid TableId, IReadOnlyList<AutomationMapping>? Values);
public sealed record AutomationDefinition(string Trigger, Guid? TriggerFieldId, IReadOnlyList<ViewFilter>? Conditions, IReadOnlyList<AutomationAction>? Actions, IReadOnlyList<AutomationCreate>? Creates = null);
public sealed record AutomationRule(Guid Id, Guid TenantId, Guid TableId, string Name, bool Enabled, AutomationDefinition Definition, int Version);
public sealed record SaveAutomationRequest(string Name, bool Enabled, AutomationDefinition? Definition, int ExpectedVersion = 0);
public sealed record AutomationLog(Guid Id, Guid RuleId, Guid TenantId, Guid TableId, Guid RecordId, string Outcome, string? Error, DateTimeOffset At);
/// <summary>規則評估通過、等本筆寫入後才新增的另一張表資料（已補預設值並驗證）。</summary>
public sealed record PendingCreate(Guid RuleId, Table Table, Guid RecordId, JsonElement Data);
public sealed record AutomationOutcome(JsonElement Data, IReadOnlyList<PendingCreate> Creates);
public interface IAutomationStore
{
    Task<IReadOnlyList<AutomationRule>> ListAsync(Guid tenant, Guid table, CancellationToken token);
    Task SaveAsync(AutomationRule rule, bool create, CancellationToken token);
    Task LogAsync(AutomationLog log, CancellationToken token);
    Task<IReadOnlyList<AutomationLog>> LogsAsync(Guid tenant, Guid table, CancellationToken token);
}
public interface IAutomationEngine
{
    /// <summary>trigger：create、update、submit、approve、reject。簽核觸發時 before 與 candidate 都是目前資料。</summary>
    Task<AutomationOutcome> ApplyAsync(Table table, Guid recordId, string trigger, JsonElement? before, JsonElement candidate, CancellationToken token);
    /// <summary>本筆寫入後，新增各規則產生的另一張表資料；不再觸發目標表的規則（防迴圈）。</summary>
    Task CommitAsync(IReadOnlyList<PendingCreate> creates, CancellationToken token);
}
public static class AutomationRules
{
    public static readonly string[] Triggers = ["create", "update", "submit", "approve", "reject"];
    public static bool IsApprovalTrigger(string trigger) => trigger is "submit" or "approve" or "reject";
    public const int MaxCreates = 3;
    public const int MaxMappings = 20;
    public static FieldDefinition Writable(Table table, Guid id) => table.Fields.SingleOrDefault(f => f.Id == id && f.IsActive && f.Type is not (FieldType.Formula or FieldType.Lookup))
        ?? throw new RequestValidationException("invalid_automation_field", "Automation fields must be ordinary active writable fields of this table.");
    public static ValidatedQuery Validate(Table table, AutomationDefinition? definition)
    {
        var actions = definition?.Actions ?? [];
        var creates = definition?.Creates ?? [];
        if (definition is null || !Triggers.Contains(definition.Trigger) || actions.Count > 10 || creates.Count > MaxCreates || actions.Count + creates.Count < 1 || definition.Conditions?.Count > 10)
            throw new RequestValidationException("invalid_automation", "Use a supported trigger, at most 10 conditions, at most 10 field actions and 3 record creations, and at least one action.");
        if (definition.Trigger == "update") Writable(table, definition.TriggerFieldId ?? Guid.Empty);
        else if (definition.TriggerFieldId is not null) throw new RequestValidationException("invalid_automation", "Only update triggers can specify a changed field.");
        if ((definition.Conditions ?? []).Any(c => c is null || c.Operator is not ("eq" or "ne" or "gt" or "lt" or "empty" or "notEmpty")))
            throw new RequestValidationException("invalid_automation", "Conditions support eq, ne, gt, lt, empty and notEmpty.");
        foreach (var condition in definition.Conditions ?? []) Writable(table, condition.FieldId);
        var ids = new HashSet<Guid>();
        var validator = new DynamicValidator();
        foreach (var action in actions)
        {
            if (action is null || !ids.Add(action.FieldId)) throw new RequestValidationException("invalid_automation", "Actions must target distinct fields.");
            var field = Writable(table, action.FieldId);
            if (action.Source is "today")
            {
                if (field.Type != FieldType.Date) throw new RequestValidationException("invalid_automation", "Today can only be set on date fields.");
                continue;
            }
            if (action.Source is not (null or "value")) throw new RequestValidationException("invalid_automation", "Action source must be value or today.");
            if (action.Value.ValueKind == JsonValueKind.Undefined) throw new RequestValidationException("invalid_automation", "Action value is required.");
            var data = JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement> { [field.FieldKey] = action.Value });
            var result = validator.Validate(new TableSchema(table.SchemaVersion, [field]), data);
            if (!result.IsValid) throw new RecordValidationException(result.Errors);
        }
        foreach (var create in creates)
        {
            if (create is null || create.Values is null || create.Values.Count is < 1 or > MaxMappings)
                throw new RequestValidationException("invalid_automation", "Each record creation needs 1 to 20 field values.");
            if (create.TableId == table.Id) throw new RequestValidationException("invalid_automation_target", "A rule cannot create records in its own table.");
        }
        return ViewQueryRules.Validate(table, new(definition.Conditions));
    }

    /// <summary>檢查跨表新增：目標表在同工作區、欄位可寫且不重複、來源與目標型別相容。依序回傳已載入的目標表。</summary>
    public static async Task<IReadOnlyList<Table>> ValidateCreatesAsync(ITableRepository tables, Table table, AutomationDefinition definition, CancellationToken token)
    {
        var targets = new List<Table>();
        var validator = new DynamicValidator();
        foreach (var create in definition.Creates ?? [])
        {
            var target = await tables.GetAsync(table.TenantId, create.TableId, token)
                ?? throw new RequestValidationException("invalid_automation_target", "Target table was not found in this workspace.");
            var ids = new HashSet<Guid>();
            foreach (var mapping in create.Values!)
            {
                if (mapping is null || !ids.Add(mapping.FieldId)) throw new RequestValidationException("invalid_automation", "Each target field can be set once.");
                var field = target.Fields.SingleOrDefault(f => f.Id == mapping.FieldId && f.IsActive && f.Type is not (FieldType.Formula or FieldType.Lookup))
                    ?? throw new RequestValidationException("invalid_automation_target_field", "Target fields must be ordinary active writable fields of the target table.");
                switch (mapping.Source)
                {
                    case "value":
                        if (mapping.Value is not JsonElement value || value.ValueKind == JsonValueKind.Undefined) throw new RequestValidationException("invalid_automation", "Fixed values are required.");
                        var data = JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement> { [field.FieldKey] = value });
                        var result = validator.Validate(new TableSchema(target.SchemaVersion, [field]), data);
                        if (!result.IsValid) throw new RecordValidationException(result.Errors);
                        break;
                    case "today":
                        if (field.Type != FieldType.Date) throw new RequestValidationException("invalid_automation", "Today can only be set on date fields.");
                        break;
                    case "record":
                        if (field.Type != FieldType.Link || field.LinkedTableId != table.Id)
                            throw new RequestValidationException("invalid_automation", "Linking to this record needs a link field that points to this table.");
                        break;
                    case "created":
                        if (field.Type != FieldType.Link || !targets.Any(earlier => earlier.Id == field.LinkedTableId))
                            throw new RequestValidationException("invalid_automation", "Linking to a created record needs a link field that points to a table created earlier by this rule.");
                        break;
                    case "field":
                        var source = table.Fields.SingleOrDefault(f => f.Id == mapping.SourceFieldId && f.IsActive && f.Type != FieldType.Lookup)
                            ?? throw new RequestValidationException("invalid_automation_field", "Source fields must be active fields of this table (lookups are not supported).");
                        if (!Compatible(source, field)) throw new RequestValidationException("invalid_automation_mapping", "Source and target field types do not match.");
                        break;
                    default:
                        throw new RequestValidationException("invalid_automation", "Value source must be value, field, today, record or created.");
                }
            }
            targets.Add(target);
        }
        return targets;
    }

    public static bool Compatible(FieldDefinition source, FieldDefinition target) => (source.Type, target.Type) switch
    {
        (FieldType.Link, FieldType.Link) => source.LinkedTableId == target.LinkedTableId,
        (FieldType.Formula, FieldType.Number) => true,
        (FieldType.SingleSelect, FieldType.Text) => true,
        var (s, t) => s == t && s is not (FieldType.Link or FieldType.Lookup or FieldType.Formula),
    };

    /// <summary>把本筆欄位值轉成目標欄位可接受的值；單選依選項名稱對應。沒有值回 null（不送該欄，讓預設值補上）。</summary>
    public static JsonElement? ConvertValue(FieldDefinition source, FieldDefinition target, JsonElement data)
    {
        if (!data.TryGetProperty(source.FieldKey, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        if (source.Type != FieldType.SingleSelect) return value.Clone();
        var raw = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        var label = source.SelectOptions.FirstOrDefault(o => o.Value == raw)?.Label ?? raw ?? "";
        if (target.Type == FieldType.Text) return JsonSerializer.SerializeToElement(label);
        var option = target.SelectOptions.FirstOrDefault(o => o.IsActive && o.Label == label)
            ?? throw new RequestValidationException("automation_option_missing", $"Target field \"{target.Label}\" has no option \"{label}\".");
        return JsonSerializer.SerializeToElement(option.Value);
    }

    public static bool Matches(QueryFilter filter, JsonElement data)
    {
        var exists = data.TryGetProperty(filter.Key, out var value) && value.ValueKind != JsonValueKind.Null;
        var blank = !exists || value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString());
        if (filter.Operator == "empty") return blank;
        if (filter.Operator == "notEmpty") return !blank;
        if (!exists) return filter.Operator == "ne";
        int comparison;
        if (filter.Value is decimal number)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var actual)) return false;
            comparison = actual.CompareTo(number);
        }
        else comparison = string.Compare(value.GetString(), (string?)filter.Value, StringComparison.Ordinal);
        return filter.Operator switch { "eq" => comparison == 0, "ne" => comparison != 0, "gt" => comparison > 0, "lt" => comparison < 0, _ => false };
    }
}
public sealed class AutomationManagement(IAutomationStore store, ITableRepository tables, ITenantContext tenant)
{
    private static readonly JsonElement Null = JsonSerializer.SerializeToElement<object?>(null);
    private async Task<Table> Table(Guid id, CancellationToken token) => await tables.GetAsync(tenant.TenantId, id, token) ?? throw new NotFoundException("table_not_found", "Table was not found.");
    public async Task<IReadOnlyList<AutomationRule>> ListAsync(Guid id, CancellationToken token) { await Table(id, token); return await store.ListAsync(tenant.TenantId, id, token); }
    public async Task<IReadOnlyList<AutomationLog>> LogsAsync(Guid id, CancellationToken token) { await Table(id, token); return await store.LogsAsync(tenant.TenantId, id, token); }
    public async Task<AutomationRule> SaveAsync(Guid tableId, Guid? id, SaveAutomationRequest request, CancellationToken token)
    {
        var table = await Table(tableId, token);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200) throw new RequestValidationException("invalid_automation_name", "Name must contain 1 to 200 characters.");
        var existing = await store.ListAsync(tenant.TenantId, tableId, token);
        var previous = existing.SingleOrDefault(r => r.Id == id);
        if (id is not null && previous is null) throw new NotFoundException("automation_not_found", "Rule was not found.");
        if (previous is not null && previous.Version != request.ExpectedVersion) throw new ConflictException("automation_version_conflict", "Rule was modified.");
        if (id is null && existing.Count >= 50) throw new RequestValidationException("automation_limit", "At most 50 rules per table.");
        // Disabling an old rule remains possible after its fields were removed.
        if (request.Enabled || previous is null)
        {
            AutomationRules.Validate(table, request.Definition);
            await AutomationRules.ValidateCreatesAsync(tables, table, request.Definition!, token);
        }
        var definition = request.Definition is { Actions: { } actions } given
            ? given with { Actions = actions.Select(a => a is not null && a.Value.ValueKind == JsonValueKind.Undefined ? a with { Value = Null } : a).ToArray() }
            : request.Definition;
        var rule = new AutomationRule(id ?? Guid.NewGuid(), tenant.TenantId, tableId, request.Name.Trim(), request.Enabled,
            definition ?? previous!.Definition, previous is null ? 1 : previous.Version + 1);
        await store.SaveAsync(rule, previous is null, token); return rule;
    }
}
/// <summary>
/// 依 Id 順序執行觸發相符的啟用規則。規則失敗（驗證、型別、鎖定）整條略過並記錄，不影響使用者這次的寫入。
/// 跨表新增在評估時就完整檢查（預設值、驗證、連結、簽核鎖、公式試算），等本筆寫入後才由 CommitAsync 新增。
/// </summary>
public sealed class AutomationEngine(IAutomationStore store, ITableRepository tables, IRecordRepository records, IClock clock) : IAutomationEngine
{
    public async Task<AutomationOutcome> ApplyAsync(Table table, Guid recordId, string trigger, JsonElement? before, JsonElement candidate, CancellationToken token)
    {
        var userInput = candidate.Clone(); // Conditions and triggers never see rule-generated changes.
        var pending = new List<PendingCreate>();
        var today = JsonSerializer.SerializeToElement(FormRules.Today(clock.UtcNow).ToString("yyyy-MM-dd"));
        foreach (var rule in (await store.ListAsync(table.TenantId, table.Id, token)).Where(r => r.Enabled).OrderBy(r => r.Id))
        {
            if (rule.Definition.Trigger != trigger) continue;
            string outcome = "skipped"; string? error = null;
            try
            {
                var query = AutomationRules.Validate(table, rule.Definition);
                if (trigger == "update" && before is not null)
                {
                    var key = AutomationRules.Writable(table, rule.Definition.TriggerFieldId!.Value).FieldKey;
                    before.Value.TryGetProperty(key, out var oldValue); userInput.TryGetProperty(key, out var newValue);
                    if (oldValue.ValueKind == newValue.ValueKind && (oldValue.ValueKind == JsonValueKind.Undefined || JsonElement.DeepEquals(oldValue, newValue))) continue;
                }
                if (query.Filters.All(f => AutomationRules.Matches(f, userInput)))
                {
                    var targets = await AutomationRules.ValidateCreatesAsync(tables, table, rule.Definition, token);
                    var values = candidate.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
                    foreach (var action in rule.Definition.Actions ?? [])
                        values[AutomationRules.Writable(table, action.FieldId).FieldKey] = action.Source == "today" ? today : action.Value;
                    var proposed = JsonSerializer.SerializeToElement(values);
                    var errors = new DynamicValidator().Validate(new TableSchema(table.SchemaVersion, table.Fields, table.FormLayout), proposed, before).Errors.ToList();
                    errors.AddRange(await LinkTargetValidator.FindMissingTargetsAsync(records, table.TenantId, table.Fields, proposed, before, token));
                    if (errors.Count > 0) throw new RecordValidationException(errors);
                    if (System.Text.Encoding.UTF8.GetByteCount(proposed.GetRawText()) > RecordManagement.RecordDataMaxBytes) throw new RequestValidationException("record_too_large", "Rule result is too large.");
                    var computed = await FormulaApplier.ApplyAsync(tables, records, table.TenantId, table, recordId, proposed, token);
                    var creates = new List<PendingCreate>();
                    for (var i = 0; i < targets.Count; i++)
                        creates.Add(await PrepareCreateAsync(rule, table, recordId, computed, targets[i], rule.Definition.Creates![i], today, creates, token));
                    candidate = proposed;
                    pending.AddRange(creates);
                    outcome = "success";
                }
            }
            catch (Exception caught) when (caught is RequestValidationException or RecordValidationException or ConflictException)
            {
                outcome = "error";
                error = caught is RecordValidationException validation ? string.Join("; ", validation.Errors.Select(e => e.Message)) : caught.Message;
                if (error.Length > 2000) error = error[..2000];
            }
            await store.LogAsync(new(Guid.NewGuid(), rule.Id, table.TenantId, table.Id, recordId, outcome, error, clock.UtcNow), token);
        }
        return new(candidate, pending);
    }

    private async Task<PendingCreate> PrepareCreateAsync(AutomationRule rule, Table source, Guid recordId, JsonElement sourceData, Table target, AutomationCreate create, JsonElement today,
        IReadOnlyList<PendingCreate> earlier, CancellationToken token)
    {
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var selfLinks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mapping in create.Values!)
        {
            var field = target.Fields.Single(f => f.Id == mapping.FieldId);
            JsonElement? value = mapping.Source switch
            {
                "value" => mapping.Value,
                "today" => today,
                "record" => JsonSerializer.SerializeToElement(recordId.ToString()),
                // 前面新增的那筆已預先給了 Id，依序寫入，所以這筆寫入時它已經存在。
                "created" => JsonSerializer.SerializeToElement(earlier.First(item => item.Table.Id == field.LinkedTableId).RecordId.ToString()),
                _ => AutomationRules.ConvertValue(source.Fields.Single(f => f.Id == mapping.SourceFieldId), field, sourceData),
            };
            if (mapping.Source is "record" or "created") selfLinks.Add(field.FieldKey);
            if (value is JsonElement element && element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) values[field.FieldKey] = element.Clone();
        }
        var data = FormDefaults.Apply(target, JsonSerializer.SerializeToElement(values), clock.UtcNow);
        var errors = new DynamicValidator().Validate(new TableSchema(target.SchemaVersion, target.Fields, target.FormLayout), data).Errors.ToList();
        // 連到本筆的連結不檢查存在：新增觸發時本筆尚未寫入，會在本筆寫入後才新增這筆。
        var withoutSelf = JsonSerializer.SerializeToElement(data.EnumerateObject().Where(p => !selfLinks.Contains(p.Name)).ToDictionary(p => p.Name, p => p.Value));
        errors.AddRange(await LinkTargetValidator.FindMissingTargetsAsync(records, target.TenantId, target.Fields, withoutSelf, null, token));
        if (errors.Count > 0) throw new RecordValidationException(errors.Select(e => e with { Message = $"[{target.Name}] {e.Message}" }).ToList());
        if (System.Text.Encoding.UTF8.GetByteCount(data.GetRawText()) > RecordManagement.RecordDataMaxBytes) throw new RequestValidationException("record_too_large", "Rule result is too large.");
        var newId = Guid.NewGuid();
        await records.EnsureCanAddAsync(target.TenantId, target.Id, data, token);
        await FormulaApplier.ApplyAsync(tables, records, target.TenantId, target, newId, withoutSelf, token);
        return new(rule.Id, target, newId, data);
    }

    public async Task CommitAsync(IReadOnlyList<PendingCreate> creates, CancellationToken token)
    {
        using var source = ChangeAmbient.Use(ChangeSources.Automation);
        foreach (var create in creates)
        {
            var data = await FormulaApplier.ApplyAsync(tables, records, create.Table.TenantId, create.Table, create.RecordId, create.Data, token);
            var now = clock.UtcNow;
            await records.AddAsync(Record.Create(create.RecordId, create.Table.TenantId, create.Table.Id, data, create.Table.SchemaVersion, now), token);
            await FormulaApplier.RefreshParentsAsync(tables, records, create.Table.TenantId, create.Table, before: null, data, now, token);
        }
    }
}
