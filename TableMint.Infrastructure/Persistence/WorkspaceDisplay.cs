namespace TableMint.Infrastructure.Persistence;

public static class WorkspaceDisplay
{
    public const string DefaultPersonalName = "我的工作區";

    public static string PersonalName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return DefaultPersonalName;
        }

        var owner = displayName.Trim();
        var at = owner.IndexOf('@');
        if (at > 0)
        {
            owner = owner[..at];
        }

        owner = owner.Trim();
        if (owner.Length == 0)
        {
            return DefaultPersonalName;
        }

        if (owner.Length > 196)
        {
            owner = owner[..196];
        }

        return $"{owner}的工作區";
    }

    /// <summary>
    /// 自己的個人工作區維持儲存的名稱。加入別人、而對方仍是預設名稱時，改顯示擁有者名稱。
    /// </summary>
    public static string NameForViewer(
        string storedName,
        string? personalOwnerUserId,
        string viewerUserId,
        string? ownerDisplayName)
    {
        if (personalOwnerUserId is null || personalOwnerUserId == viewerUserId)
        {
            return storedName;
        }

        if (storedName != DefaultPersonalName)
        {
            return storedName;
        }

        return PersonalName(ownerDisplayName);
    }
}
