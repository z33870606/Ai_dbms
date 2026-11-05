using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Templates;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController]
[Route("api/templates")]
public sealed class TemplatesController(TemplateCenter templates) : ControllerBase
{
    /// <summary>範本目錄與預覽；名稱已依目前工作區算好衝突編號。</summary>
    [HttpGet, Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> List(CancellationToken token) => Ok(await templates.ListAsync(token));

    [HttpPost("{key}/apply"), Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    public async Task<IActionResult> Apply(string key, ApplyTemplateRequest request, CancellationToken token) =>
        Ok(await templates.ApplyAsync(key, request, token));
}
