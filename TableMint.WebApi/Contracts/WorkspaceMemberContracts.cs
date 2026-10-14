namespace TableMint.WebApi.Contracts;

public sealed record CreateInvitationContract(string? Role);

public sealed record UpdateMemberRoleContract(string? Role);

public sealed record AcceptInvitationContract(string? Token);

public sealed record FillDisplayNameContract(string? DisplayName);
