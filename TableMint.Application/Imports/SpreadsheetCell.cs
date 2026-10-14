namespace TableMint.Application.Imports;

public enum SpreadsheetValueKind
{
    Blank,
    Text,
    Number,
    Date,
}

public sealed record SpreadsheetCell(
    SpreadsheetValueKind Kind,
    string Text,
    bool WholeNumber = false)
{
    public static SpreadsheetCell Blank { get; } = new(SpreadsheetValueKind.Blank, "");

    public static SpreadsheetCell FromText(string? text) =>
        new(SpreadsheetValueKind.Text, text ?? "");

    public static SpreadsheetCell FromNumber(decimal number)
    {
        var whole = number == decimal.Truncate(number);
        var text = whole
            ? decimal.Truncate(number).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new SpreadsheetCell(SpreadsheetValueKind.Number, text, whole);
    }

    public static SpreadsheetCell FromDate(DateOnly date) =>
        new(
            SpreadsheetValueKind.Date,
            date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
}
