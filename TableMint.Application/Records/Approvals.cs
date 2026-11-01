using TableMint.Application.Errors;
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
