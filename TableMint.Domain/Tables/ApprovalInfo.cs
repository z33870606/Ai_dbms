namespace TableMint.Domain.Tables;

public sealed record ApprovalEvent(string State, string Actor, DateTimeOffset At, string? Comment);
public sealed record ApprovalInfo(string State, IReadOnlyList<ApprovalEvent> History);
