namespace TableMint.WebApi.Runtime;

public static class AuthorizationPolicies
{
    public const string RoleClaimType = "https://authgear.com/claims/user/roles";
    public const string ReadData = "read:data";
    public const string EditRecords = "edit:records";
    public const string ManageSchema = "manage:schema";

    public static readonly string[] Readers = ["admin", "editor", "viewer"];
    public static readonly string[] Editors = ["admin", "editor"];
    public static readonly string[] Administrators = ["admin"];
}
