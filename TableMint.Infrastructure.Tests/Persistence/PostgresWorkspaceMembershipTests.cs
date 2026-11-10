using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Infrastructure.Persistence;

namespace TableMint.Infrastructure.Tests.Persistence;

public sealed class PostgresWorkspaceMembershipTests
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ??
        "Host=localhost;Database=tablemint_test;Username=hui";

    [Fact]
    public async Task Invitation_is_stored_as_a_hash_and_can_be_accepted_only_once()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var (alice, bob, carol) = (NewUserId(), NewUserId(), NewUserId());
        await using var context = await CreateMigratedContextAsync();
        var workspace = await new PostgresWorkspaceProvisioner(context)
            .CreateAsync(alice, "邀請測試", default);
        var membership = new PostgresWorkspaceMembership(context, clock);

        var invitation = await membership.CreateInvitationAsync(
            workspace.WorkspaceId, WorkspaceRoles.Editor, alice, default);
        var storedHash = await context.Database
            .SqlQuery<string>(
                $"""SELECT "TokenHash" AS "Value" FROM workspace_invitations WHERE "Id" = {invitation.Id}""")
            .SingleAsync();
        var joined = await membership.AcceptInvitationAsync(invitation.Token, bob, "Bob", default);
        var reuse = await Assert.ThrowsAsync<NotFoundException>(
            () => membership.AcceptInvitationAsync(invitation.Token, carol, "Carol", default));

        Assert.NotEqual(invitation.Token, storedHash);
        Assert.Equal(64, storedHash.Length);
        Assert.Equal(WorkspaceRoles.Editor, joined.Role);
        Assert.Equal("invitation_not_found", reuse.Code);
        var members = await membership.ListMembersAsync(workspace.WorkspaceId, default);
        Assert.Contains(members, member => member.UserId == bob && member.DisplayName == "Bob");
    }

    [Fact]
    public async Task Pending_invitations_are_listed_and_a_revoked_link_no_longer_works()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var (alice, bob) = (NewUserId(), NewUserId());
        await using var context = await CreateMigratedContextAsync();
        var workspace = await new PostgresWorkspaceProvisioner(context).CreateAsync(alice, "作廢測試", default);
        var other = await new PostgresWorkspaceProvisioner(context).CreateAsync(bob, "別的工作區", default);
        var membership = new PostgresWorkspaceMembership(context, clock);
        var keep = await membership.CreateInvitationAsync(workspace.WorkspaceId, WorkspaceRoles.Viewer, alice, default);
        var revoke = await membership.CreateInvitationAsync(workspace.WorkspaceId, WorkspaceRoles.Editor, alice, default);

        var pending = await membership.ListInvitationsAsync(workspace.WorkspaceId, default);
        Assert.Equal([keep.Id, revoke.Id], pending.Select(item => item.Id));
        Assert.Equal(WorkspaceRoles.Editor, pending[1].Role);

        // 別的工作區不能作廢這個邀請。
        await Assert.ThrowsAsync<NotFoundException>(() => membership.RevokeInvitationAsync(other.WorkspaceId, revoke.Id, default));
        await membership.RevokeInvitationAsync(workspace.WorkspaceId, revoke.Id, default);
        var error = await Assert.ThrowsAsync<NotFoundException>(() => membership.AcceptInvitationAsync(revoke.Token, bob, null, default));
        Assert.Equal("invitation_not_found", error.Code);
        Assert.Equal([keep.Id], (await membership.ListInvitationsAsync(workspace.WorkspaceId, default)).Select(item => item.Id));

        await membership.AcceptInvitationAsync(keep.Token, bob, "Bob", default);
        Assert.Empty(await membership.ListInvitationsAsync(workspace.WorkspaceId, default));
        await Assert.ThrowsAsync<NotFoundException>(() => membership.RevokeInvitationAsync(workspace.WorkspaceId, keep.Id, default));
    }

    [Fact]
    public async Task Expired_invitation_cannot_be_accepted()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var (alice, bob) = (NewUserId(), NewUserId());
        await using var context = await CreateMigratedContextAsync();
        var workspace = await new PostgresWorkspaceProvisioner(context)
            .CreateAsync(alice, "過期測試", default);
        var membership = new PostgresWorkspaceMembership(context, clock);
        var invitation = await membership.CreateInvitationAsync(
            workspace.WorkspaceId, WorkspaceRoles.Viewer, alice, default);

        clock.UtcNow += WorkspaceRoles.InvitationLifetime + TimeSpan.FromSeconds(1);

        var error = await Assert.ThrowsAsync<NotFoundException>(
            () => membership.AcceptInvitationAsync(invitation.Token, bob, null, default));
        Assert.Equal("invitation_not_found", error.Code);
    }

    [Fact]
    public async Task Last_admin_is_protected_but_can_step_down_after_promoting_someone()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var (alice, bob) = (NewUserId(), NewUserId());
        await using var context = await CreateMigratedContextAsync();
        var workspace = await new PostgresWorkspaceProvisioner(context)
            .CreateAsync(alice, "管理員測試", default);
        var membership = new PostgresWorkspaceMembership(context, clock);
        var invitation = await membership.CreateInvitationAsync(
            workspace.WorkspaceId, WorkspaceRoles.Viewer, alice, default);
        await membership.AcceptInvitationAsync(invitation.Token, bob, null, default);

        var demote = await Assert.ThrowsAsync<ConflictException>(
            () => membership.UpdateRoleAsync(workspace.WorkspaceId, alice, WorkspaceRoles.Viewer, default));
        var remove = await Assert.ThrowsAsync<ConflictException>(
            () => membership.RemoveMemberAsync(workspace.WorkspaceId, alice, default));
        await membership.UpdateRoleAsync(workspace.WorkspaceId, bob, WorkspaceRoles.Admin, default);
        await membership.RemoveMemberAsync(workspace.WorkspaceId, alice, default);

        Assert.Equal("last_admin", demote.Code);
        Assert.Equal("last_admin", remove.Code);
        var remaining = Assert.Single(await membership.ListMembersAsync(workspace.WorkspaceId, default));
        Assert.Equal(bob, remaining.UserId);
        Assert.Equal(WorkspaceRoles.Admin, remaining.Role);
    }

    [Fact]
    public async Task Two_admins_demoting_each_other_concurrently_leave_one_admin()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var (alice, bob) = (NewUserId(), NewUserId());
        Guid workspaceId;
        await using (var setup = await CreateMigratedContextAsync())
        {
            workspaceId = (await new PostgresWorkspaceProvisioner(setup)
                .CreateAsync(alice, "並行降級", default)).WorkspaceId;
            var membership = new PostgresWorkspaceMembership(setup, clock);
            var invitation = await membership.CreateInvitationAsync(
                workspaceId, WorkspaceRoles.Admin, alice, default);
            await membership.AcceptInvitationAsync(invitation.Token, bob, null, default);
        }

        await using var first = CreateContext();
        await using var second = CreateContext();
        var results = await Task.WhenAll(
            TryAsync(() => new PostgresWorkspaceMembership(first, clock)
                .UpdateRoleAsync(workspaceId, alice, WorkspaceRoles.Viewer, default)),
            TryAsync(() => new PostgresWorkspaceMembership(second, clock)
                .UpdateRoleAsync(workspaceId, bob, WorkspaceRoles.Viewer, default)));

        Assert.Single(results, succeeded => succeeded);
        await using var verify = CreateContext();
        var admins = (await new PostgresWorkspaceMembership(verify, clock)
                .ListMembersAsync(workspaceId, default))
            .Count(member => member.Role == WorkspaceRoles.Admin);
        Assert.Equal(1, admins);
    }

    [Fact]
    public async Task Personal_workspace_owner_cannot_be_removed()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var (alice, bob) = (NewUserId(), NewUserId());
        await using var context = await CreateMigratedContextAsync();
        var personal = await new PostgresWorkspaceProvisioner(context)
            .EnsurePersonalWorkspaceAsync(alice, "Alice", default);
        var membership = new PostgresWorkspaceMembership(context, clock);
        var invitation = await membership.CreateInvitationAsync(
            personal.WorkspaceId, WorkspaceRoles.Admin, alice, default);
        await membership.AcceptInvitationAsync(invitation.Token, bob, null, default);

        var error = await Assert.ThrowsAsync<ConflictException>(
            () => membership.RemoveMemberAsync(personal.WorkspaceId, alice, default));

        Assert.Equal("personal_workspace_owner", error.Code);
    }

    [Fact]
    public async Task Empty_display_name_is_filled_once()
    {
        var clock = new MutableClock(DateTimeOffset.UtcNow);
        var alice = NewUserId();
        await using var context = await CreateMigratedContextAsync();
        var personal = await new PostgresWorkspaceProvisioner(context)
            .EnsurePersonalWorkspaceAsync(alice, null, default);
        var membership = new PostgresWorkspaceMembership(context, clock);

        var filled = await membership.FillDisplayNameIfEmptyAsync(
            personal.WorkspaceId, alice, " Alice ", default);
        var kept = await membership.FillDisplayNameIfEmptyAsync(
            personal.WorkspaceId, alice, "其他人", default);
        var blank = await membership.FillDisplayNameIfEmptyAsync(
            personal.WorkspaceId, alice, "  ", default);

        Assert.Equal("Alice", filled.DisplayName);
        Assert.Equal("Alice", kept.DisplayName);
        Assert.Equal("Alice", blank.DisplayName);
    }

    private static async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action();
            return true;
        }
        catch (ConflictException error) when (error.Code == "last_admin")
        {
            return false;
        }
    }

    private static string NewUserId() => $"user-{Guid.NewGuid():N}";

    private static async Task<AppDbContext> CreateMigratedContextAsync()
    {
        var context = CreateContext();
        await context.Database.MigrateAsync();
        return context;
    }

    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    private sealed class MutableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }
}
