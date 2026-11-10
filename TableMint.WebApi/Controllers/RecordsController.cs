using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TableMint.Application.History;
using TableMint.Application.Records;
using TableMint.WebApi.Runtime;

namespace TableMint.WebApi.Controllers;

[ApiController]
[Route("api/tables/{tableId:guid}/records")]
public sealed class RecordsController(RecordManagement records, RecordHistoryManagement history) : ControllerBase
{
    /// <summary>一筆資料的修改紀錄（新到舊，最多 200 筆）；已刪除的資料也可查。</summary>
    [HttpGet("{recordId:guid}/history")]
    [Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<ActionResult<IReadOnlyList<RecordChangeView>>> History(Guid tableId, Guid recordId, CancellationToken cancellationToken) =>
        Ok(await history.ListAsync(tableId, recordId, cancellationToken));

    /// <summary>回收區：已刪除的資料，最近刪除的在前。能刪除的角色才能查看與還原。</summary>
    [HttpGet("deleted")]
    [Authorize(Policy = AuthorizationPolicies.EditRecords)]
    public async Task<ActionResult<DeletedRecordPage>> Deleted(Guid tableId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default) =>
        Ok(await history.ListDeletedAsync(tableId, page, pageSize, cancellationToken));

    /// <summary>從回收區還原。目前規則不合格回 422（例如連到的資料已刪除），已被還原或版本不符回 409。</summary>
    [HttpPost("{recordId:guid}/restore")]
    [Authorize(Policy = AuthorizationPolicies.EditRecords)]
    [ProducesResponseType<RecordView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<RecordView>> Restore(Guid tableId, Guid recordId, RestoreRecordRequest request, CancellationToken cancellationToken) =>
        Ok(await records.RestoreAsync(tableId, recordId, request.ExpectedVersion, cancellationToken));

    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ReadData)]
    [ProducesResponseType<RecordPageView>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RecordPageView>> List(
        Guid tableId,
        [FromQuery] RecordListRequest request,
        CancellationToken cancellationToken) =>
        Ok(await records.ListAsync(tableId, request, cancellationToken));

    [HttpPost("query")]
    [Authorize(Policy = AuthorizationPolicies.ReadData)]
    public async Task<ActionResult<RecordPageView>> Query(Guid tableId, ViewQueryRequest request, CancellationToken cancellationToken) =>
        Ok(await records.QueryViewAsync(tableId, request, cancellationToken));

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.EditRecords)]
    [ProducesResponseType<RecordView>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<RecordView>> Create(
        Guid tableId,
        CreateRecordRequest request,
        CancellationToken cancellationToken)
    {
        var record = await records.CreateAsync(
            tableId,
            request,
            cancellationToken);

        return CreatedAtAction(
            nameof(Get),
            new { tableId, recordId = record.Id },
            record);
    }

    /// <summary>
    /// 批次建立／更新（最多 200 列），全部成功或全部失敗。dryRun=true 時只驗證。
    /// 422 batch_validation_failed、409 batch_version_conflict 會帶回 rows[].index 與欄位錯誤。
    /// </summary>
    [HttpPost("batch")]
    [Authorize(Policy = AuthorizationPolicies.EditRecords)]
    [ProducesResponseType<BatchRecordsResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<BatchRecordsResult>> Batch(
        Guid tableId,
        BatchRecordsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await records.BatchAsync(tableId, request, cancellationToken));

    /// <summary>表單即時預覽公式結果，與正式儲存用同一套計算；不寫入資料庫。</summary>
    [HttpPost("preview")]
    [Authorize(Policy = AuthorizationPolicies.EditRecords)]
    [ProducesResponseType<FormulaPreview>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FormulaPreview>> Preview(
        Guid tableId,
        RecordPreviewRequest request,
        CancellationToken cancellationToken) =>
        Ok(await records.PreviewAsync(tableId, request, cancellationToken));

    /// <summary>設計公式時檢查語法並用前幾筆資料試算；不建立欄位。</summary>
    [HttpPost("~/api/tables/{tableId:guid}/formulas/preview")]
    [Authorize(Policy = AuthorizationPolicies.ManageSchema)]
    [ProducesResponseType<ExpressionPreview>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ExpressionPreview>> PreviewExpression(
        Guid tableId,
        ExpressionPreviewRequest request,
        CancellationToken cancellationToken) =>
        Ok(await records.PreviewExpressionAsync(tableId, request, cancellationToken));

    [HttpGet("{recordId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.ReadData)]
    [ProducesResponseType<RecordView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RecordView>> Get(
        Guid tableId,
        Guid recordId,
        CancellationToken cancellationToken)
    {
        var record = await records.GetAsync(
            tableId,
            recordId,
            cancellationToken);

        return record is null ? NotFound() : Ok(record);
    }

    [HttpPatch("{recordId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.EditRecords)]
    [ProducesResponseType<RecordView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<RecordView>> Update(
        Guid tableId,
        Guid recordId,
        UpdateRecordRequest request,
        CancellationToken cancellationToken)
    {
        var record = await records.UpdateAsync(
            tableId,
            recordId,
            request,
            cancellationToken);

        return Ok(record);
    }

    /// <summary>刪除前檢查：可以刪回 204；被其他資料連到時回 409 record_referenced（與刪除相同）。</summary>
    [HttpGet("{recordId:guid}/delete-check")]
    [Authorize(Policy = AuthorizationPolicies.EditRecords)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteCheck(Guid tableId, Guid recordId, CancellationToken cancellationToken)
    {
        await records.CheckDeleteAsync(tableId, recordId, cancellationToken);
        return NoContent();
    }

    [HttpDelete("{recordId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.EditRecords)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(
        Guid tableId,
        Guid recordId,
        [FromQuery] int expectedVersion,
        CancellationToken cancellationToken)
    {
        await records.DeleteAsync(
            tableId,
            recordId,
            expectedVersion,
            cancellationToken);

        return NoContent();
    }
}
