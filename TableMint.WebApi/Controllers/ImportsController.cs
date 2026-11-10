using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Errors;
using TableMint.Application.Imports;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Imports;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController]
[Authorize(Policy = AuthorizationPolicies.ManageSchema)]
public sealed class ImportsController(TransferExecution imports) : ControllerBase
{
    internal const long MaxBytes = 5 * 1024 * 1024;

    [HttpPost("api/imports/xlsx")]
    [RequestSizeLimit(MaxBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxBytes)]
    [ProducesResponseType<SpreadsheetPreview>(StatusCodes.Status200OK)]
    public async Task<ActionResult<SpreadsheetPreview>> Preview(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            throw new RequestValidationException(
                "spreadsheet_file_required",
                "Choose an .xlsx file.");
        }

        if (file.Length > MaxBytes)
        {
            throw new RequestValidationException(
                "spreadsheet_too_large",
                "The workbook must be 5 MB or smaller.");
        }

        if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            throw new RequestValidationException(
                "spreadsheet_unreadable",
                "Only .xlsx files can be imported.");
        }

        await using var stream = file.OpenReadStream();
        var (sheetName, grid) = XlsxGridReader.Read(stream);
        cancellationToken.ThrowIfCancellationRequested();
        return Ok(SpreadsheetPreviewBuilder.Build(sheetName, grid));
    }

    [HttpPost("api/imports/preview")]
    [RequestSizeLimit(MaxBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxBytes)]
    public IActionResult PreviewFile(IFormFile file, CancellationToken cancellationToken) =>
        Ok(ReadPreviews(file, cancellationToken));

    /// <summary>讀 .xlsx（每個有資料的工作表）或 UTF-8 .csv，回傳各工作表的欄位建議與資料列。</summary>
    internal static IReadOnlyList<SpreadsheetPreview> ReadPreviews(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0 || file.Length > MaxBytes)
            throw new RequestValidationException("spreadsheet_too_large", "Choose a file up to 5 MB.");
        using var stream = file.OpenReadStream();
        if (file.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
            return [SpreadsheetPreviewBuilder.Build(Path.GetFileNameWithoutExtension(file.FileName), CsvGridReader.Read(stream))];
        if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new RequestValidationException("spreadsheet_unreadable", "Choose .xlsx or UTF-8 .csv files.");
        var previews = new List<SpreadsheetPreview>();
        try
        {
            using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
            if (workbook.Worksheets.Count > 20)
                throw new RequestValidationException("spreadsheet_too_large", "Choose at most 20 worksheets per workbook.");
            foreach (var sheet in workbook.Worksheets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (sheet.RangeUsed() is null) continue;
                stream.Position = 0;
                var (_, grid) = XlsxGridReader.Read(stream, sheet.Name);
                previews.Add(SpreadsheetPreviewBuilder.Build(sheet.Name, grid));
            }
        }
        catch (RequestValidationException) { throw; }
        catch (Exception error) when (error is not OutOfMemoryException and not OperationCanceledException)
        {
            throw new RequestValidationException("spreadsheet_unreadable", "The workbook cannot be read.");
        }
        if (previews.Count == 0)
            throw new RequestValidationException("spreadsheet_empty", "The workbook has no data.");
        return previews;
    }

    [HttpPost("api/tables/import")]
    [ProducesResponseType<TableView>(StatusCodes.Status201Created)]
    public async Task<ActionResult<TableView>> Import(
        ImportTableContract request,
        CancellationToken cancellationToken)
    {
        var table = await imports.ImportAsync(
            new ImportTableRequest(
                request.Name,
                request.Fields?.Select(field => new ImportFieldRequest(
                    field.Label,
                    field.Type,
                    field.Required,
                    field.NumberMode,
                    field.Options)).ToArray(),
                request.Rows), request.OperationId,
            cancellationToken);
        return Created($"/api/tables/{table.Id}", table);
    }
}

public sealed record ImportFieldContract(
    string? Label,
    FieldType Type,
    bool Required,
    NumberMode? NumberMode = null,
    IReadOnlyList<string>? Options = null);

public sealed record ImportTableContract(
    string? Name,
    IReadOnlyList<ImportFieldContract>? Fields,
    IReadOnlyList<IReadOnlyList<string?>>? Rows,
    Guid? OperationId = null);
