using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Formulas;
using TableMint.Application.History;
using TableMint.Domain.Tables;

namespace TableMint.Application.Records;

public sealed record ApprovalRequest(string Action, int ExpectedVersion, string? Comment = null);
public interface IApprovalRepository
{
    Task<ApprovalInfo> TransitionAsync(Guid tenantId, Guid tableId, Guid recordId, ApprovalRequest request, string actor, bool canReview, CancellationToken token);
}
public static class ApprovalRules
{
    public static ApprovalInfo Transition(ApprovalInfo? current, ApprovalRequest request, string actor, bool canReview, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(actor) || request.Comment?.Length > 2000)
            throw new RequestValidationException("invalid_approval", "Actor is required and comments are limited to 2000 characters.");
        var state = current?.State ?? "draft";
        var next = request.Action switch
        {
            "submit" when state is "draft" or "rejected" => "pending",
            "approve" when canReview && state == "pending" => "approved",
            "reject" when canReview && state == "pending" => "rejected",
            _ => throw new ConflictException("invalid_approval_transition", "Action is not allowed for the current state or role."),
        };
        if (next == "rejected" && string.IsNullOrWhiteSpace(request.Comment))
            throw new RequestValidationException("approval_comment_required", "A rejection requires a comment.");
        return new(next, [.. current?.History ?? [], new(next, actor, now, request.Comment?.Trim())]);
    }
}

/// <summary>
/// 簽核狀態轉換與「送審／核准／退回時」規則在同一交易：先轉換狀態，再執行規則改這一筆、新增其他表資料。
/// 規則寫入屬於這次簽核動作，暫時不受本筆的簽核鎖限制；規則失敗照常略過並記錄，不影響簽核本身。
/// </summary>
public sealed class ApprovalManagement(
    IApprovalRepository approvals,
    IRecordRepository records,
    ITableRepository tables,
    ITenantContext tenant,
    IClock clock,
    IUnitOfWork? unitOfWork = null,
    IAutomationEngine? automations = null)
{
    private readonly IUnitOfWork transaction = unitOfWork ?? ImmediateUnitOfWork.Instance;

    public Task<ApprovalInfo> TransitionAsync(Guid tableId, Guid recordId, ApprovalRequest request, string actor, bool canReview, CancellationToken cancellationToken) =>
        transaction.ExecuteAsync(async token =>
        {
            await records.LockWorkspaceWritesAsync(tenant.TenantId, token);
            var approval = await approvals.TransitionAsync(tenant.TenantId, tableId, recordId, request, actor, canReview, token);
            if (automations is null || !AutomationRules.IsApprovalTrigger(request.Action)) return approval;
            var table = await tables.GetAsync(tenant.TenantId, tableId, token) ?? throw new NotFoundException("table_not_found", "Table was not found.");
            var record = await records.GetAsync(tenant.TenantId, tableId, recordId, token) ?? throw new NotFoundException("record_not_found", "Record was not found.");
            using var exemption = records.ExemptFromApprovalLock(recordId);
            using var source = ChangeAmbient.Use(ChangeSources.Automation);
            var before = record.Data.Clone();
            var (data, creates) = await automations.ApplyAsync(table, recordId, request.Action, before, before, token);
            if (!JsonElement.DeepEquals(data, before))
            {
                var computed = await FormulaApplier.ApplyAsync(tables, records, tenant.TenantId, table, recordId, data, token);
                record.Update(computed, table.SchemaVersion, clock.UtcNow);
                await records.UpdateAsync(record, token);
                await FormulaApplier.RefreshParentsAsync(tables, records, tenant.TenantId, table, before, computed, clock.UtcNow, token);
            }
            await automations.CommitAsync(creates, token);
            return approval;
        }, cancellationToken);
}
