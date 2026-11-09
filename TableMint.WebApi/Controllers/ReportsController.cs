using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Records;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController, Route("api/tables/{tableId:guid}/reports")]
public sealed class ReportsController(ReportManagement reports) : ControllerBase
{
    [HttpPost, Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> Run(Guid tableId, ReportRequest request, CancellationToken token) =>
        Ok(await reports.RunAsync(tableId, request, token));

    [HttpPost("totals"), Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<IActionResult> Totals(Guid tableId, TotalsRequest request, CancellationToken token) =>
        Ok(await reports.TotalsAsync(tableId, request, token));
}
