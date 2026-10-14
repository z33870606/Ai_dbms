using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Presets;
using TableMint.Domain.Tables;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController]
[Route("api/field-presets")]
[Authorize(Policy = AuthorizationPolicies.ManageSchema)]
public sealed class FieldPresetsController(FieldPresetManagement presets) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<FieldPreset>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FieldPreset>>> List(
        CancellationToken cancellationToken) =>
        Ok(await presets.ListAsync(cancellationToken));

    [HttpPost]
    [ProducesResponseType<FieldPreset>(StatusCodes.Status201Created)]
    public async Task<ActionResult<FieldPreset>> Create(
        SaveFieldPresetContract request,
        CancellationToken cancellationToken)
    {
        var preset = await presets.AddAsync(
            new SaveFieldPresetRequest(
                request.Label,
                request.Type,
                request.Required,
                request.NumberMode,
                request.Options),
            cancellationToken);
        return Created($"/api/field-presets/{preset.Id}", preset);
    }

    [HttpDelete("{presetId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(
        Guid presetId,
        CancellationToken cancellationToken)
    {
        await presets.DeleteAsync(presetId, cancellationToken);
        return NoContent();
    }
}

public sealed record SaveFieldPresetContract(
    string? Label,
    FieldType Type,
    bool Required,
    NumberMode? NumberMode = null,
    IReadOnlyList<string>? Options = null);
