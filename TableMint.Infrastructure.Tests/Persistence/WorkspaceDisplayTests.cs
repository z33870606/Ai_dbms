using TableMint.Infrastructure.Persistence;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class WorkspaceDisplayTests
{
    [Fact]
    public void Own_personal_workspace_keeps_the_stored_name()
    {
        var name = WorkspaceDisplay.NameForViewer(
            "我的工作區",
            personalOwnerUserId: "owner",
            viewerUserId: "owner",
            ownerDisplayName: "8897yyuul@gmail.com");

        Assert.Equal("我的工作區", name);
    }

    [Fact]
    public void Joined_default_personal_workspace_uses_the_owner_name()
    {
        var name = WorkspaceDisplay.NameForViewer(
            "我的工作區",
            personalOwnerUserId: "owner",
            viewerUserId: "guest",
            ownerDisplayName: "mamaqwe487@gmail.com");

        Assert.Equal("mamaqwe487的工作區", name);
    }

    [Fact]
    public void Named_workspace_is_left_unchanged_for_a_guest()
    {
        var personal = WorkspaceDisplay.NameForViewer(
            "客戶組",
            personalOwnerUserId: "owner",
            viewerUserId: "guest",
            ownerDisplayName: "mamaqwe487@gmail.com");
        var shared = WorkspaceDisplay.NameForViewer(
            "畢業專題組",
            personalOwnerUserId: null,
            viewerUserId: "guest",
            ownerDisplayName: null);

        Assert.Equal("客戶組", personal);
        Assert.Equal("畢業專題組", shared);
    }
}
