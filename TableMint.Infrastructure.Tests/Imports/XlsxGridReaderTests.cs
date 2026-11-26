using ClosedXML.Excel;
using TableMint.Application.Imports;
using TableMint.Infrastructure.Imports;

namespace TableMint.Infrastructure.Tests.Imports;

public sealed class XlsxGridReaderTests
{
    [Fact]
    public void Reads_the_first_sheet_and_keeps_blank_cells()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("客戶");
        sheet.Cell(1, 1).Value = "姓名";
        sheet.Cell(1, 3).Value = "金額";
        sheet.Cell(2, 1).Value = "王小明";
        sheet.Cell(2, 3).Value = 12;
        sheet.Cell(3, 1).Value = "林小華";
        sheet.Cell(3, 3).Value = new DateTime(2026, 10, 13);
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        var (name, rows) = XlsxGridReader.Read(stream);

        Assert.Equal("客戶", name);
        Assert.Equal(3, rows.Count);
        Assert.Equal(SpreadsheetValueKind.Blank, rows[0][1].Kind);
        Assert.Equal(SpreadsheetValueKind.Number, rows[1][2].Kind);
        Assert.Equal("12", rows[1][2].Text);
        Assert.Equal(SpreadsheetValueKind.Date, rows[2][2].Kind);
        Assert.Equal("2026-10-13", rows[2][2].Text);
    }
}
