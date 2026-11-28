using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.Errors;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using TableMint.WebApi.Contracts;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController]
[Route("api/tables/{tableId:guid}/fields")]
public sealed class FieldsController(TableManagement tables, FieldConversion conversion) : ControllerBase
{
    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<TableView>(StatusCodes.Status200OK)]
    public async Task<ActionResult<TableView>> Create(
        Guid tableId,
        CreateFieldRequest request,
        CancellationToken cancellationToken)
    {
        var table = await tables.AddFieldAsync(
            tableId,
            ToApplicationRequest(request),
            cancellationToken);

        return Ok(table);
    }

    [HttpPost("batch")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<TableView>(StatusCodes.Status200OK)]
    public async Task<ActionResult<TableView>> CreateMany(
        Guid tableId,
        CreateFieldsRequest request,
        CancellationToken cancellationToken)
    {
        var specs = (request.Fields ?? [])
            .Select(field => new BatchFieldSpec(
                ToApplicationRequest(field, request.ExpectedVersion),
                field.LookupSourceFieldKey))
            .ToArray();
        var table = await tables.AddFieldsAsync(
            tableId,
            request.ExpectedVersion,
            specs,
            cancellationToken);

        return Ok(table);
    }

    /// <summary>修改運算式公式，並在同一個交易重算所有既有資料。</summary>
    [HttpPut("{fieldId:guid}/formula")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<FormulaChangeResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<FormulaChangeResult>> ChangeFormula(
        Guid tableId,
        Guid fieldId,
        ChangeFormulaRequest request,
        CancellationToken cancellationToken) =>
        Ok(await tables.ChangeFormulaAsync(tableId, fieldId, request, cancellationToken));

    /// <summary>設定計算欄結果的小數位數（null＝不限），並在同一個交易重算所有既有資料。</summary>
    [HttpPut("{fieldId:guid}/decimals")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<FormulaChangeResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<FormulaChangeResult>> ChangeDecimals(
        Guid tableId,
        Guid fieldId,
        ChangeDecimalsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await tables.ChangeDecimalsAsync(tableId, fieldId, request, cancellationToken));

    /// <summary>改欄位類型（文字、數字、日期、單選之間）。dryRun 只試算；轉不過去的值須帶 clearInvalid 才會清空。</summary>
    [HttpPost("{fieldId:guid}/convert")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<ConvertFieldResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ConvertFieldResult>> Convert(
        Guid tableId,
        Guid fieldId,
        ConvertFieldRequest request,
        CancellationToken cancellationToken) =>
        Ok(await conversion.ConvertAsync(tableId, fieldId, request, cancellationToken));

    [HttpPatch("{fieldId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<TableView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TableView>> Update(
        Guid tableId,
        Guid fieldId,
        UpdateFieldRequest request,
        CancellationToken cancellationToken)
    {
        var table = await tables.UpdateFieldAsync(
            tableId,
            fieldId,
            request,
            cancellationToken);

        return Ok(table);
    }

    [HttpDelete("{fieldId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<TableView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TableView>> Delete(
        Guid tableId,
        Guid fieldId,
        [FromQuery] int expectedVersion,
        CancellationToken cancellationToken)
    {
        var table = await tables.DeleteFieldAsync(
            tableId,
            fieldId,
            expectedVersion,
            cancellationToken);

        return Ok(table);
    }

    [HttpPost("reorder")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<TableView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TableView>> Reorder(
        Guid tableId,
        ReorderFieldsRequest request,
        CancellationToken cancellationToken)
    {
        var table = await tables.ReorderFieldsAsync(
            tableId,
            request,
            cancellationToken);

        return Ok(table);
    }

    internal static AddFieldRequest ToApplicationRequest(
        CreateFieldRequest request,
        int? expectedVersion = null)
    {
        var built = ToTypedRequest(request, expectedVersion);
        // 非 Link 欄位帶 isDetail=true 時保留旗標，交給 TableManagement 回 detail_requires_link。
        return request.IsDetail ? built.WithDetail(true) : built;
    }

    private static AddFieldRequest ToTypedRequest(
        CreateFieldRequest request,
        int? expectedVersion) =>
        request.Type switch
        {
            FieldType.Text => AddFieldRequest.Text(
                request.FieldKey,
                request.Label,
                request.Required,
                expectedVersion ?? request.ExpectedVersion,
                request.MinLength,
                request.MaxLength,
                request.Format,
                request.DefaultValue),
            FieldType.Number => AddFieldRequest.Number(
                request.FieldKey,
                request.Label,
                request.Required,
                expectedVersion ?? request.ExpectedVersion,
                request.NumberMode ?? NumberMode.Decimal,
                request.Min,
                request.Max,
                request.DefaultValue),
            FieldType.Date => AddFieldRequest.Date(
                request.FieldKey,
                request.Label,
                request.Required,
                expectedVersion ?? request.ExpectedVersion,
                request.DefaultValue),
            FieldType.SingleSelect => AddFieldRequest.SingleSelect(
                request.FieldKey,
                request.Label,
                request.Required,
                expectedVersion ?? request.ExpectedVersion,
                request.Options ?? [],
                request.DefaultValue),
            FieldType.Link => AddFieldRequest.Link(
                request.FieldKey,
                request.Label,
                request.Required,
                expectedVersion ?? request.ExpectedVersion,
                request.LinkedTableId,
                request.DefaultValue),
            FieldType.Lookup => AddFieldRequest.Lookup(
                request.FieldKey,
                request.Label,
                request.Required,
                expectedVersion ?? request.ExpectedVersion,
                request.LookupSourceFieldId,
                request.LookupTargetFieldId,
                request.DefaultValue),
            FieldType.Formula => AddFieldRequest.Formula(
                request.FieldKey,
                request.Label,
                expectedVersion ?? request.ExpectedVersion,
                request.Expression,
                request.RollupLinkFieldId,
                request.RollupSourceFieldId,
                request.Rollup),
            _ => throw new RequestValidationException(
                "unsupported_field_type",
                "This field type is not available through the endpoint yet."),
        };
}
