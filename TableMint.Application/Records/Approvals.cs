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
    /// <param name="enabled">資料表是否需要簽核；關閉時只擋送審。</param>
    Task<ApprovalInfo> TransitionAsync(Guid tenantId, Guid tableId, Guid recordId, ApprovalRequest request, string actor, bool canReview, CancellationToken token, bool enabled = true);
}
public static class ApprovalRules
{
    /// <summary>
    /// 送審（草稿／已退回 → 待審）只在這張表需要簽核時可用；撤回（待審 → 草稿）限送審者或管理者；
    /// 核准、退回、重新開啟（已核准 → 草稿）限管理者。
    /// </summary>
    public static ApprovalInfo Transition(ApprovalInfo? current, ApprovalRequest request, string actor, bool canReview, DateTimeOffset now, bool enabled = true)
    {
        if (string.IsNullOrWhiteSpace(actor) || request.Comment?.Length > 2000)
            throw new RequestValidationException("invalid_approval", "Actor is required and comments are limited to 2000 characters.");
        var state = current?.State ?? "draft";
        var next = request.Action switch
        {
            "submit" when !enabled => throw new ConflictException("approval_disabled", "This table does not use approval."),
            "submit" when state is "draft" or "rejected" => "pending",
            "withdraw" when state == "pending" && (canReview || LastSubmitter(current) == actor) => "draft",
            "approve" when canReview && state == "pending" => "approved",
            "reject" when canReview && state == "pending" => "rejected",
            "reopen" when canReview && state == "approved" => "draft",
            _ => throw new ConflictException("invalid_approval_transition", "Action is not allowed for the current state or role."),
        };
        if (next == "rejected" && string.IsNullOrWhiteSpace(request.Comment))
            throw new RequestValidationException("approval_comment_required", "A rejection requires a comment.");
        return new(next, [.. current?.History ?? [], new(next, actor, now, request.Comment?.Trim(), request.Action)]);
    }

    private static string? LastSubmitter(ApprovalInfo? current) =>
        current?.History.LastOrDefault(e => e.State == "pending")?.Actor;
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
            var table = await tables.GetAsync(tenant.TenantId, tableId, token) ?? throw new NotFoundException("table_not_found", "Table was not found.");
            if (request.Action == "submit" && !table.ApprovalEnabled)
                throw new ConflictException("approval_disabled", "This table does not use approval.");
            var approval = await approvals.TransitionAsync(tenant.TenantId, tableId, recordId, request, actor, canReview, token, table.ApprovalEnabled);
            if (automations is null || !AutomationRules.IsApprovalTrigger(request.Action)) return approval;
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
                await FormulaApplier.RefreshParentsAsync(tables, records, tenant.TenantId, table, before, computed, clock.UtcNow, token, recordId: recordId);
            }
            await automations.CommitAsync(creates, token);
            return approval;
        }, cancellationToken);
}
