using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Application.Tests.Records;

public sealed class ApprovalRuleTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static ApprovalInfo Go(ApprovalInfo? current, string action, string actor, bool review = false, bool enabled = true, string? comment = null) =>
        ApprovalRules.Transition(current, new(action, 1, comment), actor, review, Now, enabled);

    [Fact]
    public void Submit_is_blocked_when_the_table_does_not_use_approval()
    {
        var error = Assert.Throws<ConflictException>(() => Go(null, "submit", "amy", enabled: false));
        Assert.Equal("approval_disabled", error.Code);
        var pending = Go(null, "submit", "amy");
        // 已在簽核中的資料關閉簽核後仍可完成。
        Assert.Equal("approved", Go(pending, "approve", "boss", review: true, enabled: false).State);
    }

    [Fact]
    public void Submitter_or_reviewer_can_withdraw_but_not_someone_else()
    {
        var pending = Go(null, "submit", "amy");
        var withdrawn = Go(pending, "withdraw", "amy");
        Assert.Equal("draft", withdrawn.State);
        Assert.Equal("withdraw", withdrawn.History[^1].Action);
        Assert.Equal("draft", Go(pending, "withdraw", "boss", review: true).State);
        Assert.Throws<ConflictException>(() => Go(pending, "withdraw", "bob"));
        Assert.Throws<ConflictException>(() => Go(withdrawn, "withdraw", "amy"));
    }

    [Fact]
    public void Only_reviewers_reopen_an_approved_record()
    {
        var approved = Go(Go(null, "submit", "amy"), "approve", "boss", review: true);
        Assert.Throws<ConflictException>(() => Go(approved, "reopen", "amy"));
        var reopened = Go(approved, "reopen", "boss", review: true, comment: "要改金額");
        Assert.Equal("draft", reopened.State);
        Assert.Equal(["pending", "approved", "draft"], reopened.History.Select(e => e.State));
        Assert.Equal("reopen", reopened.History[^1].Action);
        Assert.Equal("要改金額", reopened.History[^1].Comment);
        Assert.Throws<ConflictException>(() => Go(Go(null, "submit", "amy"), "reopen", "boss", review: true));
    }
}
