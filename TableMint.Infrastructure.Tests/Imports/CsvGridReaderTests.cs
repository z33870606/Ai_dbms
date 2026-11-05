using System.Text;
using TableMint.Application.Imports;
using TableMint.Infrastructure.Imports;

namespace TableMint.Infrastructure.Tests.Imports;

public sealed class CsvGridReaderTests
{
    [Fact]
    public void Preserves_quoted_lines_identifiers_and_infers_numbers()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("code,note,amount\r\n001,\"hello,\"\"world\"\"\nnext\",12.5"));
        var rows = CsvGridReader.Read(stream);
        Assert.Equal("001", rows[1][0].Text);
        Assert.Equal(SpreadsheetValueKind.Text, rows[1][0].Kind);
        Assert.Equal("hello,\"world\"\nnext", rows[1][1].Text);
        Assert.Equal(SpreadsheetValueKind.Number, rows[1][2].Kind);
        Assert.Equal(2, rows.Count);
    }
}
