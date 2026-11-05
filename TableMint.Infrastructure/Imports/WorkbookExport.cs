using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Errors;
using TableMint.Application.Imports;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Infrastructure.Persistence;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Imports;

public sealed class WorkbookExport(TableManagement tables, RecordManagement records, AppDbContext db)
{
    public async Task<byte[]> ExportAsync(IReadOnlyList<Guid> ids, CancellationToken token)
    {
        if (ids.Count is < 1 or > 20 || ids.Distinct().Count() != ids.Count)
            throw new RequestValidationException("export_selection", "請選擇 1 至 20 張不同資料表。");
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token);
        using var workbook = new XLWorkbook();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var total = 0;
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
                    if (!row.Data.TryGetProperty(field.FieldKey, out var value)) continue;
                    // Text is assigned as a value, never as an Excel formula.
                    var text = value.ToString();
                    if (field.Type == FieldType.SingleSelect) text = field.Options.FirstOrDefault(option => option.Value == text)?.Label ?? text;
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
