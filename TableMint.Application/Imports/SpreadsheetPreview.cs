using TableMint.Application.Errors;
using TableMint.Application.Tables;

namespace TableMint.Application.Imports;

public sealed record SpreadsheetColumn(string Label, string Type, string? NumberMode);

public sealed record SpreadsheetPreview(
    string SuggestedName,
    IReadOnlyList<SpreadsheetColumn> Fields,
    IReadOnlyList<IReadOnlyList<string>> Rows);

public static class SpreadsheetPreviewBuilder
{
    public const int MaxColumns = 40;
    public const int MaxDataRows = 2000;

    public static SpreadsheetPreview Build(
        string? suggestedName,
        IReadOnlyList<IReadOnlyList<SpreadsheetCell>> grid)
    {
        if (grid.Count == 0)
        {
            throw Empty();
        }

        var width = grid.Max(row => row.Count);
        var kept = new List<int>();
        for (var column = 0; column < width; column++)
        {
            if (Header(grid[0], column).Length > 0)
            {
                kept.Add(column);
            }
        }

        if (kept.Count == 0)
        {
            throw Empty();
        }

        if (kept.Count > MaxColumns)
        {
            throw new RequestValidationException(
                "spreadsheet_too_wide",
                $"A workbook can have at most {MaxColumns} columns.");
        }

        var dataRows = new List<IReadOnlyList<SpreadsheetCell>>();
        for (var rowIndex = 1; rowIndex < grid.Count; rowIndex++)
        {
            if (kept.Any(column => !IsBlank(grid[rowIndex], column)))
            {
                dataRows.Add(grid[rowIndex]);
            }
        }

        if (dataRows.Count > MaxDataRows)
        {
            throw new RequestValidationException(
                "spreadsheet_too_tall",
                $"A workbook can have at most {MaxDataRows} data rows.");
        }

        var fields = kept.Select(column => Describe(grid[0], dataRows, column)).ToArray();
        var rows = dataRows
            .Select(row => (IReadOnlyList<string>)kept.Select(column => Display(row, column)).ToArray())
            .ToArray();

        return new SpreadsheetPreview(TableName(suggestedName), fields, rows);
    }

    private static SpreadsheetColumn Describe(
        IReadOnlyList<SpreadsheetCell> header,
        IReadOnlyList<IReadOnlyList<SpreadsheetCell>> rows,
        int column)
    {
        var values = rows
            .Select(row => CellAt(row, column))
            .Where(cell => cell.Kind is not SpreadsheetValueKind.Blank)
            .ToArray();
        var numberMode = values.Length > 0 && values.All(cell => cell.Kind is SpreadsheetValueKind.Number)
            ? values.All(cell => cell.WholeNumber) ? "integer" : "decimal"
            : null;
        var type = numberMode is not null
            ? "number"
            : values.Length > 0 && values.All(cell => cell.Kind is SpreadsheetValueKind.Date)
                ? "date"
                : "text";

        return new SpreadsheetColumn(Header(header, column), type, numberMode);
    }

    private static string Display(IReadOnlyList<SpreadsheetCell> row, int column) =>
        CellAt(row, column).Text;

    private static string Header(IReadOnlyList<SpreadsheetCell> row, int column)
    {
        var text = CellAt(row, column).Text.Trim();
        return text.Length <= TableManagement.FieldLabelMaxLength
            ? text
            : text[..TableManagement.FieldLabelMaxLength];
    }

    private static SpreadsheetCell CellAt(IReadOnlyList<SpreadsheetCell> row, int column) =>
        column < row.Count ? row[column] : SpreadsheetCell.Blank;

    private static bool IsBlank(IReadOnlyList<SpreadsheetCell> row, int column) =>
        string.IsNullOrWhiteSpace(CellAt(row, column).Text);

    private static string TableName(string? suggestedName)
    {
        var name = suggestedName?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return "匯入的 Table";
        }

        return name.Length <= TableManagement.TableNameMaxLength
            ? name
            : name[..TableManagement.TableNameMaxLength];
    }

    private static RequestValidationException Empty() =>
        new(
            "spreadsheet_empty",
            "The first worksheet needs a header row with at least one column name.");
}
