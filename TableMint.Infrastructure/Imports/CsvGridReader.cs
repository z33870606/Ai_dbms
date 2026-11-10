using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using TableMint.Application.Errors;
using TableMint.Application.Imports;

namespace TableMint.Infrastructure.Imports;

public static class CsvGridReader
{
    public static IReadOnlyList<IReadOnlyList<SpreadsheetCell>> Read(Stream stream)
    {
        try
        {
            using var parser = new TextFieldParser(stream, new UTF8Encoding(false, true));
            parser.SetDelimiters(",");
            parser.HasFieldsEnclosedInQuotes = true;
            parser.TrimWhiteSpace = false;
            var rows = new List<IReadOnlyList<SpreadsheetCell>>();
            while (!parser.EndOfData)
            {
                var values = parser.ReadFields() ?? [];
                if (values.Length > SpreadsheetPreviewBuilder.MaxColumns || rows.Count > SpreadsheetPreviewBuilder.MaxDataRows)
                    throw new RequestValidationException("spreadsheet_too_large", $"CSV supports {SpreadsheetPreviewBuilder.MaxDataRows} data rows and {SpreadsheetPreviewBuilder.MaxColumns} columns.");
                rows.Add(values.Select(value => rows.Count == 0 ? SpreadsheetCell.FromText(value) : Cell(value)).ToArray());
            }
            return rows;
        }
        catch (Exception error) when (error is MalformedLineException or DecoderFallbackException)
        {
            throw new RequestValidationException("spreadsheet_unreadable", "Use a valid UTF-8 comma-separated CSV file.");
        }
    }

    private static SpreadsheetCell Cell(string value)
    {
        // Preserve identifiers with leading zeroes as text.
        if (value.Length > 1 && value[0] == '0' && char.IsDigit(value[1]))
            return SpreadsheetCell.FromText(value);
        if (decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            return SpreadsheetCell.FromNumber(number);
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return SpreadsheetCell.FromDate(date);
        return SpreadsheetCell.FromText(value);
    }
}
