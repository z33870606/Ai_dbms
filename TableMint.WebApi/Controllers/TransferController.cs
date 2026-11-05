using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Imports;
using TableMint.Infrastructure.Imports;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController]
public sealed class TransferController(ImportRelations relations, WorkbookExport export, TransferExecution execution) : ControllerBase
{
    [HttpPost("api/imports/relations/preview")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Preview(RelationRequest request, CancellationToken token) => Ok(await relations.PreviewAsync(request, token));

    [HttpPost("api/imports/relations/apply")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Apply(ApplyRelationRequest request, CancellationToken token) => Ok(await execution.ApplyAsync(request, token));

    [HttpPost("api/exports/xlsx")]
    [Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> Export(ExportRequest request, CancellationToken token) =>
        File(await export.ExportAsync(request.TableIds ?? [], token), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "TableMint.xlsx");
}
public sealed record ExportRequest(IReadOnlyList<Guid>? TableIds);
