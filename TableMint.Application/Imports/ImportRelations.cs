using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;

namespace TableMint.Application.Imports;

public sealed record RelationRequest(Guid SourceTableId, Guid SourceFieldId, Guid TargetTableId, Guid TargetFieldId);
public sealed record ApplyRelationRequest(RelationRequest Relation, string Label, string Fingerprint, Guid? OperationId = null);
public sealed record RelationPreview(int Matched, int Missing, int DuplicateKeys, string Fingerprint, IReadOnlyList<string> MissingValues, IReadOnlyList<string> DuplicateValues);

public sealed class ImportRelations(TableManagement tables, RecordManagement records,
    IRecordRepository repository, ITenantContext tenant, IUnitOfWork transaction)
{
    public async Task<RelationPreview> PreviewAsync(RelationRequest request, CancellationToken token) =>
        (await InspectAsync(request, token)).Preview;

    public Task<TableView> ApplyAsync(ApplyRelationRequest request, CancellationToken token) =>
        transaction.ExecuteAsync(async cancellation =>
        {
            await repository.LockWorkspaceWritesAsync(tenant.TenantId, cancellation);
            var state = await InspectAsync(request.Relation, cancellation);
            if (state.Preview.Fingerprint != request.Fingerprint)
                throw new ConflictException("relation_changed", "資料已變更，請重新預覽關聯。");
            if (state.Preview.DuplicateKeys > 0 || state.Preview.Missing > 0 || state.Preview.Matched == 0)
                throw new RequestValidationException("relation_ambiguous", "請先處理重複或找不到的編號，再建立關聯。");
            var key = "f" + Guid.NewGuid().ToString("N");
            var result = await tables.AddFieldAsync(state.Source.Id,
                AddFieldRequest.Link(key, request.Label, false, state.Source.Version, request.Relation.TargetTableId), cancellation);
            foreach (var row in state.Rows)
            {
                var value = Value(row, state.Field);
                if (value.Length == 0) continue;
                var data = new Dictionary<string, JsonElement>();
                data[key] = JsonSerializer.SerializeToElement(state.Targets[value]);
                await records.UpdateAsync(state.Source.Id, row.Id,
                    new UpdateRecordRequest(JsonSerializer.SerializeToElement(data), row.Version), cancellation);
            }
            return result;
        }, token);

    private async Task<(TableView Source, FieldView Field, IReadOnlyList<RecordView> Rows,
        Dictionary<string, Guid> Targets, RelationPreview Preview)> InspectAsync(RelationRequest request, CancellationToken token)
    {
        if (request.SourceTableId == request.TargetTableId)
            throw new RequestValidationException("relation_same_table", "請選擇不同資料表。");
        var source = await tables.GetAsync(request.SourceTableId, token) ?? throw new NotFoundException("table_not_found", "找不到資料表。");
        var target = await tables.GetAsync(request.TargetTableId, token) ?? throw new NotFoundException("table_not_found", "找不到資料表。");
        var sourceField = Field(source, request.SourceFieldId);
        var targetField = Field(target, request.TargetFieldId);
        if (sourceField.Type != targetField.Type)
            throw new RequestValidationException("relation_type", "兩個欄位必須使用相同型別。");
        var sourceRows = await ReadAllAsync(records, source.Id, 500, token);
        var targetRows = await ReadAllAsync(records, target.Id, 500, token);
        var groups = targetRows.Where(row => Value(row, targetField).Length > 0).GroupBy(row => Value(row, targetField)).ToArray();
        var targets = groups.Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.First().Id);
        var values = sourceRows.Select(row => Value(row, sourceField)).Where(value => value.Length > 0).ToArray();
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new {
            request, source.Version, TargetVersion = target.Version,
            Source = sourceRows.Select(row => new { row.Id, row.Version }),
            Target = targetRows.Select(row => new { row.Id, row.Version })
        }))));
        return (source, sourceField, sourceRows, targets, new RelationPreview(
            values.Count(targets.ContainsKey), values.Count(value => !targets.ContainsKey(value)), groups.Count(group => group.Count() > 1), fingerprint,
            values.Where(value => !targets.ContainsKey(value)).Distinct().Take(10).ToArray(),
            groups.Where(group => group.Count() > 1).Select(group => group.Key).Take(10).ToArray()));
    }

    private static FieldView Field(TableView table, Guid id) =>
        table.Fields.FirstOrDefault(field => field.Id == id && field.IsActive && field.Type is FieldType.Text or FieldType.Number)
        ?? throw new RequestValidationException("relation_field", "關聯比對支援啟用的文字或數字欄位。");

    private static string Value(RecordView row, FieldView field)
    {
        if (!row.Data.TryGetProperty(field.FieldKey, out var value) || value.ValueKind == JsonValueKind.Null) return "";
        return value.ValueKind == JsonValueKind.Number ? value.GetDecimal().ToString("G29", System.Globalization.CultureInfo.InvariantCulture) : value.GetString() ?? "";
    }

    public static async Task<IReadOnlyList<RecordView>> ReadAllAsync(RecordManagement records, Guid tableId, int limit, CancellationToken token)
    {
        var result = new List<RecordView>();
        RecordPageView page;
        do
        {
            page = await records.ListAsync(tableId, new RecordListRequest(Page: result.Count / 100 + 1, PageSize: 100), token);
            if (page.TotalCount > limit) throw new RequestValidationException("table_too_large", $"本操作最多支援每表 {limit} 筆。");
            result.AddRange(page.Items);
        } while (result.Count < page.TotalCount && page.Items.Count > 0);
        return result;
    }
}
