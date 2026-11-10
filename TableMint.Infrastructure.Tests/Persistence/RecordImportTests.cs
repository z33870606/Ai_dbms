using ClosedXML.Excel;
using TableMint.Application.Imports;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Imports;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>流程七批次二：Excel／CSV 加到既有資料表（依名稱比對連結與選項），匯出寫名稱與真正的數字、日期。</summary>
public sealed class RecordImportTests
{
    private static RecordImport Import(AppDbContext db, Guid tenant)
    {
        var tables = Tables(db, tenant);
        var records = Records(db, tenant);
        var transaction = new EfUnitOfWork(db);
        var repository = new PostgresRecordRepository(db);
        var execution = new TransferExecution(new(tables, records, transaction), new(tables, records, repository, new Tenant(tenant), transaction),
            tables, new PostgresTransferReceiptStore(db), repository, new Tenant(tenant), transaction);
        return new RecordImport(new PostgresTableRepository(db), records, execution, new Tenant(tenant));
    }

    private static async Task<(TableView Customers, TableView Orders)> SeedAsync(AppDbContext db, Guid tenant)
    {
        var tables = Tables(db, tenant); var records = Records(db, tenant);
        var customers = await tables.CreateAsync(new("客戶", [AddFieldRequest.Text("name", "名稱", true, 1)]));
        foreach (var name in new[] { "甲公司", "乙公司", "丙公司", "丙公司" })
            await records.CreateAsync(customers.Id, new(J(new { name })));
        var orders = await tables.CreateAsync(new("訂單", [
            AddFieldRequest.Text("no", "編號", true, 1),
            AddFieldRequest.Link("customer", "客戶", false, 1, customers.Id),
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer),
            AddFieldRequest.Date("day", "日期", false, 1),
            AddFieldRequest.SingleSelect("status", "狀態", false, 1, [new("open", "處理中", true), new("done", "完成", true)])]));
        return (customers, orders);
    }

    [Fact]
    public async Task Rows_are_converted_by_name_and_every_problem_is_reported_before_anything_is_written()
    {
        await using var db = Db(); var tenant = await Seed(db); var (_, orders) = await SeedAsync(db, tenant);
        var records = Records(db, tenant); var import = Import(db, tenant);
        var ids = orders.Fields.Select(f => (Guid?)f.Id).ToArray();

        var bad = await Assert.ThrowsAsync<BatchValidationException>(() => import.ImportAsync(orders.Id, new(ids, [
            ["A1", "甲公司", "1,200", "2026/11/1", "處理中"],
            ["A2", "不存在", "很多", "昨天", "沒這選項"],
            ["", "", "", "", ""],
            ["A3", "丙公司", "3", "2026-11-02", "完成"],
            ["", "乙公司", "", "", ""]]), default));
        Assert.Equal([1, 3, 4], bad.Rows.Select(r => r.Index));
        Assert.Equal(["link_not_found", "invalid_type", "invalid_date", "invalid_option"], bad.Rows[0].Errors.Select(e => e.Code));
        Assert.Equal("很多", bad.Rows[0].Errors[1].Message);
        Assert.Equal("link_ambiguous", bad.Rows[1].Errors.Single().Code);
        Assert.Equal("required", bad.Rows[2].Errors.Single().Code);
        Assert.Equal(0, (await records.ListAsync(orders.Id, new RecordListRequest())).TotalCount);

        var good = new ImportRowsRequest(ids, [
            ["A1", "甲公司", "1,200", "2026/11/1", "處理中"],
            ["A2", "乙公司", "", "", "完成"]]);
        var dry = await import.ImportAsync(orders.Id, good with { DryRun = true }, default);
        Assert.Equal(2, dry.Rows);
        Assert.Equal(0, (await records.ListAsync(orders.Id, new RecordListRequest())).TotalCount);

        var key = Guid.NewGuid();
        var done = await import.ImportAsync(orders.Id, good with { OperationId = key }, default);
        Assert.Equal(2, done.Created);
        var replay = await import.ImportAsync(orders.Id, good with { OperationId = key }, default);
        Assert.Null(replay.Created);
        var saved = (await records.ListAsync(orders.Id, new RecordListRequest())).Items.OrderBy(r => r.Data.GetProperty("no").GetString()).ToArray();
        Assert.Equal(2, saved.Length);
        Assert.Equal(1200, saved[0].Data.GetProperty("qty").GetInt32());
        Assert.Equal("2026-11-01", saved[0].Data.GetProperty("day").GetString());
        Assert.Equal("open", saved[0].Data.GetProperty("status").GetString());
        Assert.False(saved[1].Data.TryGetProperty("qty", out _));
    }

    [Fact]
    public async Task Mapping_must_use_writable_fields_once()
    {
        await using var db = Db(); var tenant = await Seed(db); var (_, orders) = await SeedAsync(db, tenant);
        var import = Import(db, tenant);
        var no = orders.Fields[0].Id;
        await Assert.ThrowsAsync<TableMint.Application.Errors.RequestValidationException>(() => import.ImportAsync(orders.Id, new([no, no], [["a", "b"]]), default));
        await Assert.ThrowsAsync<TableMint.Application.Errors.RequestValidationException>(() => import.ImportAsync(orders.Id, new([null], [["a"]]), default));
        await Assert.ThrowsAsync<TableMint.Application.Errors.RequestValidationException>(() => import.ImportAsync(orders.Id, new([Guid.NewGuid()], [["a"]]), default));
    }

    [Fact]
    public async Task Export_writes_link_names_numbers_and_dates_that_import_back()
    {
        await using var db = Db(); var tenant = await Seed(db); var (_, orders) = await SeedAsync(db, tenant);
        var import = Import(db, tenant);
        var ids = orders.Fields.Select(f => (Guid?)f.Id).ToArray();
        await import.ImportAsync(orders.Id, new(ids, [["A1", "甲公司", "7", "2026-11-01", "完成"]]), default);

        var export = new WorkbookExport(Tables(db, tenant), Records(db, tenant), db, new PostgresTableRepository(db), new Tenant(tenant));
        using var workbook = new XLWorkbook(new MemoryStream(await export.ExportAsync([orders.Id], default)));
        var sheet = workbook.Worksheet(1);
        Assert.Equal("甲公司", sheet.Cell(2, 2).GetString());
        Assert.Equal(XLDataType.Number, sheet.Cell(2, 3).DataType);
        Assert.Equal(7, sheet.Cell(2, 3).GetDouble());
        Assert.Equal(XLDataType.DateTime, sheet.Cell(2, 4).DataType);
        Assert.Equal("完成", sheet.Cell(2, 5).GetString());

        // 匯出的檔案（名稱、數字、日期）可以直接再匯入同一張表。
        var (_, grid) = XlsxGridReader.Read(new MemoryStream(await export.ExportAsync([orders.Id], default)));
        var preview = SpreadsheetPreviewBuilder.Build("訂單", grid);
        var again = await import.ImportAsync(orders.Id, new(ids, preview.Rows.Select(r => (IReadOnlyList<string?>)r.ToArray()).ToArray(), DryRun: true), default);
        Assert.Equal(1, again.Rows);
    }
}
