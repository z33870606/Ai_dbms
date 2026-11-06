using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Formulas;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

public sealed record AutomationAction(Guid FieldId, JsonElement Value);
public sealed record AutomationDefinition(string Trigger, Guid? TriggerFieldId, IReadOnlyList<ViewFilter>? Conditions, IReadOnlyList<AutomationAction>? Actions);
public sealed record AutomationRule(Guid Id, Guid TenantId, Guid TableId, string Name, bool Enabled, AutomationDefinition Definition, int Version);
public sealed record SaveAutomationRequest(string Name, bool Enabled, AutomationDefinition? Definition, int ExpectedVersion = 0);
public sealed record AutomationLog(Guid Id, Guid RuleId, Guid TenantId, Guid TableId, Guid RecordId, string Outcome, string? Error, DateTimeOffset At);
public interface IAutomationStore
{
    Task<IReadOnlyList<AutomationRule>> ListAsync(Guid tenant, Guid table, CancellationToken token);
    Task SaveAsync(AutomationRule rule, bool create, CancellationToken token);
    Task LogAsync(AutomationLog log, CancellationToken token);
    Task<IReadOnlyList<AutomationLog>> LogsAsync(Guid tenant, Guid table, CancellationToken token);
}
public interface IAutomationEngine
{
    Task<JsonElement> ApplyAsync(Table table, Guid recordId, JsonElement? before, JsonElement candidate, CancellationToken token);
}
public static class AutomationRules
{
    public static FieldDefinition Writable(Table table, Guid id) => table.Fields.SingleOrDefault(f => f.Id == id && f.IsActive && f.Type is not (FieldType.Formula or FieldType.Lookup))
        ?? throw new RequestValidationException("invalid_automation_field", "Automation fields must be ordinary active writable fields of this table.");
    public static ValidatedQuery Validate(Table table, AutomationDefinition? definition)
    {
        if (definition is null || definition.Trigger is not ("create" or "update") || definition.Actions is null || definition.Actions.Count is < 1 or > 10 || definition.Conditions?.Count > 10)
            throw new RequestValidationException("invalid_automation", "Use create/update, at most 10 conditions and 1 to 10 actions.");
        if (definition.Trigger == "update") Writable(table, definition.TriggerFieldId ?? Guid.Empty);
        else if (definition.TriggerFieldId is not null) throw new RequestValidationException("invalid_automation", "Create triggers cannot specify a changed field.");
        if ((definition.Conditions ?? []).Any(c => c is null || c.Operator is not ("eq" or "gt" or "lt" or "empty")))
            throw new RequestValidationException("invalid_automation", "Conditions support eq, gt, lt and empty.");
        foreach (var condition in definition.Conditions ?? []) Writable(table, condition.FieldId);
        var ids = new HashSet<Guid>();
        var validator = new DynamicValidator();
        foreach (var action in definition.Actions)
        {
            if (action is null || !ids.Add(action.FieldId)) throw new RequestValidationException("invalid_automation", "Actions must target distinct fields.");
            var field = Writable(table, action.FieldId);
            if (action.Value.ValueKind == JsonValueKind.Undefined) throw new RequestValidationException("invalid_automation", "Action value is required.");
            var data = JsonSerializer.SerializeToElement(new Dictionary<string, JsonElement> { [field.FieldKey] = action.Value });
            var result = validator.Validate(new TableSchema(table.SchemaVersion, [field]), data);
            if (!result.IsValid) throw new RecordValidationException(result.Errors);
        }
        return ViewQueryRules.Validate(table, new(definition.Conditions));
    }
    public static bool Matches(QueryFilter filter, JsonElement data)
    {
        var exists = data.TryGetProperty(filter.Key, out var value) && value.ValueKind != JsonValueKind.Null;
        if (filter.Operator == "empty") return !exists || value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString());
        if (!exists) return false;
        int comparison;
        if (filter.Value is decimal number)
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var actual)) return false;
            comparison = actual.CompareTo(number);
        }
        else comparison = string.Compare(value.GetString(), (string?)filter.Value, StringComparison.Ordinal);
        return filter.Operator switch { "eq" => comparison == 0, "gt" => comparison > 0, "lt" => comparison < 0, _ => false };
    }
}
public sealed class AutomationManagement(IAutomationStore store, ITableRepository tables, ITenantContext tenant)
{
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
        if (request.Enabled || previous is null) AutomationRules.Validate(table, request.Definition);
        var rule = new AutomationRule(id ?? Guid.NewGuid(), tenant.TenantId, tableId, request.Name.Trim(), request.Enabled,
            request.Definition ?? previous!.Definition, previous is null ? 1 : previous.Version + 1);
        await store.SaveAsync(rule, previous is null, token); return rule;
    }
}
public sealed class AutomationEngine(IAutomationStore store, ITableRepository tables, IRecordRepository records, IClock clock) : IAutomationEngine
{
    public async Task<JsonElement> ApplyAsync(Table table, Guid recordId, JsonElement? before, JsonElement candidate, CancellationToken token)
    {
        var userInput = candidate.Clone(); // Conditions and triggers never see rule-generated changes.
        foreach (var rule in (await store.ListAsync(table.TenantId, table.Id, token)).Where(r => r.Enabled).OrderBy(r => r.Id))
        {
            if ((before is null) != (rule.Definition.Trigger == "create")) continue;
            string outcome = "skipped"; string? error = null;
            try
            {
                var query = AutomationRules.Validate(table, rule.Definition);
                if (before is not null)
                {
                    var key = AutomationRules.Writable(table, rule.Definition.TriggerFieldId!.Value).FieldKey;
                    before.Value.TryGetProperty(key, out var oldValue); userInput.TryGetProperty(key, out var newValue);
                    if (oldValue.ValueKind == newValue.ValueKind && (oldValue.ValueKind == JsonValueKind.Undefined || JsonElement.DeepEquals(oldValue, newValue))) continue;
                }
                if (query.Filters.All(f => AutomationRules.Matches(f, userInput)))
                {
                    var values = candidate.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
                    foreach (var action in rule.Definition.Actions!) values[AutomationRules.Writable(table, action.FieldId).FieldKey] = action.Value;
                    var proposed = JsonSerializer.SerializeToElement(values);
                    var errors = new DynamicValidator().Validate(new TableSchema(table.SchemaVersion, table.Fields, table.FormLayout), proposed, before).Errors.ToList();
                    errors.AddRange(await LinkTargetValidator.FindMissingTargetsAsync(records, table.TenantId, table.Fields, proposed, before, token));
                    if (errors.Count > 0) throw new RecordValidationException(errors);
                    if (System.Text.Encoding.UTF8.GetByteCount(proposed.GetRawText()) > RecordManagement.RecordDataMaxBytes) throw new RequestValidationException("record_too_large", "Rule result is too large.");
                    await FormulaApplier.ApplyAsync(tables, records, table.TenantId, table, recordId, proposed, token);
                    candidate = proposed;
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
        return candidate;
    }
}
