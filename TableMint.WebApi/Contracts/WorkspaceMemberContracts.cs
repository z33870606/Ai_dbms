namespace TableMint.WebApi.Contracts;

/// <param name="Note">給管理者看的備註名稱（例如「小陳」），最多 60 字。</param>
/// <param name="JobRoleIds">加入時一起給的職務（這個工作區的職務）。</param>
public sealed record CreateInvitationContract(string? Role, string? Note = null, IReadOnlyList<Guid>? JobRoleIds = null);

public sealed record UpdateMemberRoleContract(string? Role);

public sealed record AcceptInvitationContract(string? Token);

public sealed record FillDisplayNameContract(string? DisplayName);
