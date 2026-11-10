using ClosedXML.Excel;
using TableMint.Application.Errors;
using TableMint.Application.Imports;

namespace TableMint.Infrastructure.Imports;

public static class XlsxGridReader
{
    public static (string SheetName, IReadOnlyList<IReadOnlyList<SpreadsheetCell>> Rows) Read(Stream stream, string? sheetName = null)
    {
        try
        {
            using var workbook = new XLWorkbook(stream);
            var sheet = sheetName is null ? workbook.Worksheets.FirstOrDefault() : workbook.Worksheets.FirstOrDefault(item => item.Name == sheetName);
            if (sheet is null)
            {
                throw new RequestValidationException(
                    "spreadsheet_empty",
                    "The workbook has no worksheet.");
            }

            var used = sheet.RangeUsed();
            if (used is null)
            {
                throw new RequestValidationException(
                    "spreadsheet_empty",
                    "The first worksheet is empty.");
            }

            var lastRow = used.LastRow().RowNumber();
            var lastColumn = used.LastColumn().ColumnNumber();
            if (lastRow > SpreadsheetPreviewBuilder.MaxDataRows + 1 || lastColumn > SpreadsheetPreviewBuilder.MaxColumns)
                throw new RequestValidationException("spreadsheet_too_large", $"Each worksheet supports {SpreadsheetPreviewBuilder.MaxDataRows} data rows and {SpreadsheetPreviewBuilder.MaxColumns} columns.");
            var rows = new List<IReadOnlyList<SpreadsheetCell>>(lastRow);
            for (var rowNumber = 1; rowNumber <= lastRow; rowNumber++)
            {
                var cells = new List<SpreadsheetCell>(lastColumn);
                for (var columnNumber = 1; columnNumber <= lastColumn; columnNumber++)
                {
                    cells.Add(ReadCell(sheet.Cell(rowNumber, columnNumber)));
                }

                rows.Add(cells);
            }

            return (sheet.Name, rows);
        }
        catch (RequestValidationException)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new RequestValidationException(
                "spreadsheet_unreadable",
                "The file is not a readable .xlsx workbook.");
        }
    }

    private static SpreadsheetCell ReadCell(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return SpreadsheetCell.Blank;
        }

        return cell.DataType switch
        {
            XLDataType.Number => SpreadsheetCell.FromNumber(cell.GetValue<decimal>()),
            XLDataType.DateTime => SpreadsheetCell.FromDate(DateOnly.FromDateTime(cell.GetDateTime())),
            XLDataType.Boolean => SpreadsheetCell.FromText(cell.GetBoolean() ? "true" : "false"),
            _ => SpreadsheetCell.FromText(cell.GetFormattedString()),
        };
    }
}
