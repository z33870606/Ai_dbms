using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Imports;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

/// <summary>把 Excel／CSV 的資料加到既有資料表。能新增資料的角色（editor、admin）都能用。</summary>
[ApiController]
[Route("api/tables/{tableId:guid}/import-rows")]
[Authorize(Policy = AuthorizationPolicies.EditRecords)]
public sealed class RecordImportController(RecordImport imports) : ControllerBase
{
    [HttpPost("file")]
    [RequestSizeLimit(ImportsController.MaxBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ImportsController.MaxBytes)]
    [ProducesResponseType<IReadOnlyList<SpreadsheetPreview>>(StatusCodes.Status200OK)]
    public IActionResult Read(Guid tableId, IFormFile? file, CancellationToken cancellationToken) =>
        Ok(ImportsController.ReadPreviews(file, cancellationToken));

    [HttpPost]
    [ProducesResponseType<ImportRowsResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ImportRowsResult>> Import(Guid tableId, ImportRowsRequest request, CancellationToken cancellationToken) =>
        Ok(await imports.ImportAsync(tableId, request, cancellationToken));
}
