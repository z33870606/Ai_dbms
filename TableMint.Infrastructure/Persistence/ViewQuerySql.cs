using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

// All user values and keys are parameters. SQL tokens come only from fixed switches.
internal sealed class ViewQuerySql
{
    public List<object> Parameters { get; } = [];
    public string Where { get; }
    public string Order { get; }
    public string Parameter(object value) { Parameters.Add(value); return "{" + (Parameters.Count - 1) + "}"; }
    public string Expression(string key, FieldType type)
    {
        var text = $"(\"Data\" ->> {Parameter(key)})";
        return type is FieldType.Number or FieldType.Formula ? $"({text})::numeric" : text;
    }
    public ViewQuerySql(Guid tenantId, Guid tableId, ValidatedQuery query)
    {
        var parts = new List<string> { $"\"TenantId\" = {Parameter(tenantId)}", $"\"TableId\" = {Parameter(tableId)}", "\"DeletedAt\" IS NULL" };
        foreach (var filter in query.Filters)
        {
            var expr = Expression(filter.Key, filter.Type);
            if (filter.Operator is "empty" or "notEmpty")
            {
                var blank = filter.Type is FieldType.Number or FieldType.Formula ? $"{expr} IS NULL" : $"({expr} IS NULL OR {expr} = '')";
                parts.Add(filter.Operator == "empty" ? blank : $"NOT ({blank})");
            }
            else if (filter.Operator == "contains")
            {
                var pattern = "%" + ((string)filter.Value!).Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
                parts.Add($"{expr} ILIKE {Parameter(pattern)} ESCAPE '\\'");
            }
            else
            {
                var op = filter.Operator switch { "eq" => "=", "ne" => "<>", "gt" => ">", "gte" => ">=", "lt" => "<", "lte" => "<=", _ => throw new InvalidOperationException("Unvalidated operator") };
                parts.Add($"{expr} {op} {Parameter(filter.Value!)}");
            }
        }
        if (query.Search is { } search)
        {
            var pattern = Parameter("%" + search.Text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
            var any = search.TextKeys.Select(key => $"(\"Data\" ->> {Parameter(key)}) ILIKE {pattern} ESCAPE '\\'")
                .Concat(search.Selects.Select(match => $"(\"Data\" ->> {Parameter(match.Key)}) = ANY({Parameter(match.Values.ToArray())})"))
                .ToArray();
            parts.Add(any.Length == 0 ? "FALSE" : string.Join(" OR ", any));
        }
        // 沒送審過的資料沒有簽核紀錄，算草稿。
        if (query.ApprovalStates is { Count: > 0 } states)
            parts.Add($"COALESCE(\"Approval\" ->> 'State', 'draft') = ANY({Parameter(states.ToArray())})");
        Where = string.Join(" AND ", parts.Select(p => $"({p})"));
        var orders = query.Sorts.Select(s => $"{Expression(s.Key, s.Type)} {(s.Direction == "desc" ? "DESC" : "ASC")} NULLS LAST").ToList();
        var direction = query.NewestFirst ? "DESC" : "ASC";
        orders.Add($"\"CreatedAt\" {direction}");
        orders.Add($"\"Id\" {direction}");
        Order = string.Join(", ", orders);
    }
}
