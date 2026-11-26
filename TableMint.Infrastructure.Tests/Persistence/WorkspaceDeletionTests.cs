using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>工作區刪除（可還原）與永久刪除：只有管理者能做，個人工作區不能刪，永久刪除只清掉那一個工作區。</summary>
public sealed class WorkspaceDeletionTests
{
    private static string NewUserId() => $"user-{Guid.NewGuid():N}";

    private sealed class Clock : IClock { public DateTimeOffset UtcNow => DateTimeOffset.UtcNow; }

    private static async Task<(PostgresWorkspaceProvisioner Workspaces, WorkspaceAccess Shared, string Admin, string Editor, string Outsider)> SeedAsync(AppDbContext db)
    {
        await db.Database.MigrateAsync();
        var (admin, editor, outsider) = (NewUserId(), NewUserId(), NewUserId());
        var workspaces = new PostgresWorkspaceProvisioner(db);
        var shared = await workspaces.CreateAsync(admin, "刪除測試", default);
        var membership = new PostgresWorkspaceMembership(db, new Clock());
        var invitation = await membership.CreateInvitationAsync(shared.WorkspaceId, WorkspaceRoles.Editor, admin, default);
        await membership.AcceptInvitationAsync(invitation.Token, editor, "Editor", default);
        await workspaces.EnsurePersonalWorkspaceAsync(outsider, "Outsider", default);
        return (workspaces, shared, admin, editor, outsider);
    }

    [Fact]
    public async Task Admin_delete_hides_the_workspace_from_every_member_and_restore_brings_it_back()
    {
        await using var db = Db();
        var (workspaces, shared, admin, editor, _) = await SeedAsync(db);

        await workspaces.DeleteAsync(admin, shared.WorkspaceId, default);

        Assert.Null(await workspaces.GetAccessAsync(admin, shared.WorkspaceId, default));
        Assert.Null(await workspaces.GetAccessAsync(editor, shared.WorkspaceId, default));
        Assert.DoesNotContain(await workspaces.ListAsync(editor, default), access => access.WorkspaceId == shared.WorkspaceId);
        Assert.Contains(await workspaces.ListDeletedAsync(admin, default), deleted => deleted.Id == shared.WorkspaceId);
        Assert.Empty(await workspaces.ListDeletedAsync(editor, default));

        var restored = await workspaces.RestoreAsync(admin, shared.WorkspaceId, default);
        Assert.Equal(WorkspaceRoles.Admin, restored.Role);
        Assert.Equal(WorkspaceRoles.Editor, (await workspaces.GetAccessAsync(editor, shared.WorkspaceId, default))?.Role);
        Assert.DoesNotContain(await workspaces.ListDeletedAsync(admin, default), deleted => deleted.Id == shared.WorkspaceId);
    }

    [Fact]
    public async Task Non_admins_and_outsiders_cannot_delete_restore_or_purge_and_personal_workspaces_stay()
    {
        await using var db = Db();
        var (workspaces, shared, admin, editor, outsider) = await SeedAsync(db);

        Assert.Equal("admin_required", (await Assert.ThrowsAsync<ForbiddenException>(() => workspaces.DeleteAsync(editor, shared.WorkspaceId, default))).Code);
        Assert.Equal("workspace_not_found", (await Assert.ThrowsAsync<NotFoundException>(() => workspaces.DeleteAsync(outsider, shared.WorkspaceId, default))).Code);
        Assert.NotNull(await workspaces.GetAccessAsync(editor, shared.WorkspaceId, default));

        await workspaces.DeleteAsync(admin, shared.WorkspaceId, default);
        Assert.Equal("admin_required", (await Assert.ThrowsAsync<ForbiddenException>(() => workspaces.RestoreAsync(editor, shared.WorkspaceId, default))).Code);
        Assert.Equal("admin_required", (await Assert.ThrowsAsync<ForbiddenException>(() => workspaces.PurgeAsync(editor, shared.WorkspaceId, "刪除測試", default))).Code);
        Assert.Equal("workspace_not_found", (await Assert.ThrowsAsync<NotFoundException>(() => workspaces.PurgeAsync(outsider, shared.WorkspaceId, "刪除測試", default))).Code);
        Assert.Contains(await workspaces.ListDeletedAsync(admin, default), deleted => deleted.Id == shared.WorkspaceId);

        var personal = await workspaces.EnsurePersonalWorkspaceAsync(admin, "Admin", default);
        Assert.Equal("personal_workspace_delete", (await Assert.ThrowsAsync<ConflictException>(() => workspaces.DeleteAsync(admin, personal.WorkspaceId, default))).Code);
        Assert.NotNull(await workspaces.GetAccessAsync(admin, personal.WorkspaceId, default));
    }

    [Fact]
    public async Task Purge_needs_a_deleted_workspace_and_its_exact_name_then_removes_only_that_workspaces_rows()
    {
        await using var db = Db();
        var (workspaces, shared, admin, _, _) = await SeedAsync(db);
        var other = await workspaces.CreateAsync(admin, "保留的工作區", default);
        // 兩個工作區都套用進銷存範本：資料表、欄位、資料、檢視、頁面、職務都有。
        foreach (var id in new[] { shared.WorkspaceId, other.WorkspaceId })
            await TemplateCenterTests.Center(db, id).ApplyAsync("inventory", new(Guid.NewGuid()), default);
        var before = await CountsAsync(db, shared.WorkspaceId);
        // 修改紀錄只在經過 API 的寫入才有，範本建立不一定產生；其餘每一類都要先有資料，清除的驗證才有意義。
        Assert.All(before.Where(pair => pair.Key != "record_changes"), pair => Assert.True(pair.Value > 0, $"{pair.Key} should have rows before purge"));

        Assert.Equal("workspace_not_deleted", (await Assert.ThrowsAsync<ConflictException>(
            () => workspaces.PurgeAsync(admin, shared.WorkspaceId, "刪除測試", default))).Code);
        await workspaces.DeleteAsync(admin, shared.WorkspaceId, default);
        Assert.Equal("workspace_name_mismatch", (await Assert.ThrowsAsync<RequestValidationException>(
            () => workspaces.PurgeAsync(admin, shared.WorkspaceId, "刪除測", default))).Code);
        Assert.Equal(before, await CountsAsync(db, shared.WorkspaceId));

        var otherBefore = await CountsAsync(db, other.WorkspaceId);
        await workspaces.PurgeAsync(admin, shared.WorkspaceId, " 刪除測試 ", default);

        Assert.All(await CountsAsync(db, shared.WorkspaceId), pair => Assert.True(pair.Value == 0, $"{pair.Key} still has rows after purge"));
        Assert.Equal(otherBefore, await CountsAsync(db, other.WorkspaceId));
        Assert.Empty(await workspaces.ListDeletedAsync(admin, default));
        Assert.Equal("workspace_not_found", (await Assert.ThrowsAsync<NotFoundException>(() => workspaces.RestoreAsync(admin, shared.WorkspaceId, default))).Code);
    }

    private static async Task<Dictionary<string, int>> CountsAsync(AppDbContext db, Guid workspace)
    {
        async Task<int> Count(FormattableString sql) => await db.Database.SqlQuery<int>(sql).SingleAsync();
        return new()
        {
            ["workspaces"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM workspaces WHERE \"Id\" = {workspace}"),
            ["workspace_members"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM workspace_members WHERE \"WorkspaceId\" = {workspace}"),
            ["tables"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM tables WHERE \"TenantId\" = {workspace}"),
            ["fields"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM fields WHERE \"TableId\" IN (SELECT \"Id\" FROM tables WHERE \"TenantId\" = {workspace})"),
            ["records"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM records WHERE \"TenantId\" = {workspace}"),
            ["views"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM views WHERE \"TenantId\" = {workspace}"),
            ["dashboards"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM dashboards WHERE \"TenantId\" = {workspace}"),
            ["job_roles"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM job_roles WHERE \"TenantId\" = {workspace}"),
            ["record_changes"] = await Count($"SELECT COUNT(*)::int AS \"Value\" FROM record_changes WHERE \"TenantId\" = {workspace}"),
        };
    }
}
