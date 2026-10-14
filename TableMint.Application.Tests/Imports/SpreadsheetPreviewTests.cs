using TableMint.Application.Errors;
using TableMint.Application.Imports;

namespace TableMint.Application.Tests.Imports;

public sealed class SpreadsheetPreviewTests
{
    [Fact]
    public void Skips_blank_headers_and_infers_number_and_date()
    {
        var grid = new IReadOnlyList<SpreadsheetCell>[]
        {
            [
                SpreadsheetCell.FromText("姓名"),
                SpreadsheetCell.Blank,
                SpreadsheetCell.FromText("金額"),
                SpreadsheetCell.FromText("日期"),
            ],
            [
                SpreadsheetCell.FromText("王小明"),
                SpreadsheetCell.FromText("略過"),
                SpreadsheetCell.FromNumber(12m),
                SpreadsheetCell.FromDate(new DateOnly(2026, 10, 13)),
            ],
            [
                SpreadsheetCell.Blank,
                SpreadsheetCell.Blank,
                SpreadsheetCell.Blank,
                SpreadsheetCell.Blank,
            ],
            [
                SpreadsheetCell.FromText("林小華"),
                SpreadsheetCell.Blank,
                SpreadsheetCell.FromNumber(3.5m),
                SpreadsheetCell.FromDate(new DateOnly(2026, 1, 2)),
            ],
        };

        var preview = SpreadsheetPreviewBuilder.Build(" 客戶 ", grid);

        Assert.Equal("客戶", preview.SuggestedName);
        Assert.Equal(["姓名", "金額", "日期"], preview.Fields.Select(field => field.Label).ToArray());
        Assert.Equal("text", preview.Fields[0].Type);
        Assert.Equal("number", preview.Fields[1].Type);
        Assert.Equal("decimal", preview.Fields[1].NumberMode);
        Assert.Equal("date", preview.Fields[2].Type);
        Assert.Equal(2, preview.Rows.Count);
        Assert.Equal(["王小明", "12", "2026-10-13"], preview.Rows[0]);
        Assert.Equal(["林小華", "3.5", "2026-01-02"], preview.Rows[1]);
    }

    [Fact]
    public void Whole_numbers_are_integers()
    {
        var grid = new IReadOnlyList<SpreadsheetCell>[]
        {
            [SpreadsheetCell.FromText("數量")],
            [SpreadsheetCell.FromNumber(2m)],
            [SpreadsheetCell.FromNumber(10m)],
        };

        var preview = SpreadsheetPreviewBuilder.Build("庫存", grid);

        Assert.Equal("integer", preview.Fields[0].NumberMode);
    }

    [Fact]
    public void Blank_header_row_is_rejected()
    {
        var error = Assert.Throws<RequestValidationException>(() =>
            SpreadsheetPreviewBuilder.Build("空", [[SpreadsheetCell.Blank]]));

        Assert.Equal("spreadsheet_empty", error.Code);
    }
}
