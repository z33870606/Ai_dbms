namespace TableMint.Domain.Tables;

/// <param name="Action">造成這個狀態的動作；舊資料沒有（可由 State 推得）。撤回、重新開啟都回到草稿，靠它分辨。</param>
public sealed record ApprovalEvent(string State, string Actor, DateTimeOffset At, string? Comment, string? Action = null);
public sealed record ApprovalInfo(string State, IReadOnlyList<ApprovalEvent> History);
