using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Errors;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController]
[Route("api/demo")]
public sealed class DemoController(DemoDataSeeder seeder) : ControllerBase
{
    [HttpPost("orders")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SeedOrders(CancellationToken cancellationToken)
    {
        if (!await seeder.SeedAsync(cancellationToken))
        {
            throw new ConflictException(
                "demo_already_present",
                "This workspace already has the order demo tables.");
        }

        return NoContent();
    }
}
