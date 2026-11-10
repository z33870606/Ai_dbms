using System.Globalization;
using ClosedXML.Excel;
using TableMint.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Imports;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Infrastructure.Persistence;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Imports;

/// <summary>
/// 多表匯出成一個 Excel：數字與計算欄是數字格、日期是日期格、單選寫選項名稱、
/// 連結寫對方資料的名稱（同 RecordLabels，沒有名稱時寫 Id），可以直接再匯入。
/// </summary>
public sealed class WorkbookExport(TableManagement tables, RecordManagement records, AppDbContext db,
    ITableRepository repository, ITenantContext tenant)
{
    public async Task<byte[]> ExportAsync(IReadOnlyList<Guid> ids, CancellationToken token)
    {
        if (ids.Count is < 1 or > 20 || ids.Distinct().Count() != ids.Count)
            throw new RequestValidationException("export_selection", "請選擇 1 至 20 張不同資料表。");
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        using var workbook = new XLWorkbook();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = 0;
        var linkLabels = new Dictionary<Guid, Dictionary<string, string>>();
        async Task<Dictionary<string, string>> LabelsOf(Guid targetId)
        {
            if (linkLabels.TryGetValue(targetId, out var known)) return known;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var target = await repository.GetAsync(tenant.TenantId, targetId, token);
            if (target is not null)
            {
                var labelField = RecordLabels.LabelField(target);
                foreach (var record in await ImportRelations.ReadAllAsync(records, targetId, 100000, token))
                    if (RecordLabels.Label(target, labelField, record.Data) is { } label) map[record.Id.ToString("D")] = label;
            }
            return linkLabels[targetId] = map;
        }
        foreach (var id in ids)
        {
            var table = await tables.GetAsync(id, token) ?? throw new NotFoundException("table_not_found", "找不到資料表。");
            var rows = await ImportRelations.ReadAllAsync(records, id, 100000, token);
            total += rows.Count;
            if (total > 100000) throw new RequestValidationException("export_too_large", "每次匯出合計最多十萬筆。");
            var name = new string(table.Name.Select(c => "[]:*?/\\".Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim((char)39);
            if (name.Length == 0) name = "資料表";
            name = name[..Math.Min(name.Length, 25)];
            var candidate = name;
            var suffix = 1;
            while (!names.Add(candidate)) candidate = name + "_" + suffix++;
            var sheet = workbook.AddWorksheet(candidate);
            var fields = table.Fields.Where(field => field.IsActive).OrderBy(field => field.Position).ToArray();
            for (var column = 0; column < fields.Length; column++) sheet.Cell(1, column + 1).Value = fields[column].Label;
            for (var index = 0; index < rows.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                for (var column = 0; column < fields.Length; column++)
                {
                    var field = fields[column];
                    var row = rows[index];
                    var cell = sheet.Cell(index + 2, column + 1);
                    if (field.Type == FieldType.Lookup)
                    {
                        cell.Value = row.Lookups.GetValueOrDefault(field.FieldKey) ?? "";
                        continue;
                    }
                    if (!row.Data.TryGetProperty(field.FieldKey, out var value) || value.ValueKind is System.Text.Json.JsonValueKind.Null) continue;
                    if ((field.Type is FieldType.Number or FieldType.Formula) && value.ValueKind is System.Text.Json.JsonValueKind.Number)
                    {
                        cell.Value = (double)value.GetDecimal();
                        continue;
                    }
                    var text = value.ToString();
                    if (field.Type == FieldType.Date &&
                        DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    {
                        cell.Value = date;
                        cell.Style.DateFormat.Format = "yyyy-mm-dd";
                        continue;
                    }
                    if (field.Type == FieldType.SingleSelect) text = field.Options.FirstOrDefault(option => option.Value == text)?.Label ?? text;
                    if (field.Type == FieldType.Link && field.LinkedTableId is Guid targetId)
                        text = (await LabelsOf(targetId)).GetValueOrDefault(text) ?? text;
                    // Text is assigned as a value, never as an Excel formula.
                    cell.Value = text;
                }
            }
            sheet.SheetView.FreezeRows(1);
        }
        using var output = new MemoryStream();
        workbook.SaveAs(output);
        await snapshot.CommitAsync(token);
        return output.ToArray();
    }
}
