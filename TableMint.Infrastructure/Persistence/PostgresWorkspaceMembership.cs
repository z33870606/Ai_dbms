using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresWorkspaceMembership(AppDbContext dbContext, IClock clock)
    : IWorkspaceMembership
{
    private const int TokenBytes = 32;
    private const int DisplayNameMaxLength = 200;

    public async Task<IReadOnlyList<WorkspaceMember>> ListMembersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken) =>
        await dbContext.WorkspaceMembers.AsNoTracking()
            .Where(member => member.WorkspaceId == workspaceId)
            .OrderBy(member => member.JoinedAt)
            .ThenBy(member => member.UserId)
            .Select(member => new WorkspaceMember(
                member.UserId,
                member.DisplayName,
                member.Role,
                member.JoinedAt))
            .ToArrayAsync(cancellationToken);

    public async Task<WorkspaceInvitation> CreateInvitationAsync(
        Guid workspaceId,
        string role,
        string createdByUserId,
        CancellationToken cancellationToken,
        string? note = null,
        IReadOnlyList<Guid>? jobRoleIds = null)
    {
        EnsureValidRole(role);
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));
        var now = clock.UtcNow;
        var row = new WorkspaceInvitationRow
        {
            Id = Guid.NewGuid(),
            WorkspaceId = workspaceId,
            Role = role,
            TokenHash = HashToken(token),
            CreatedByUserId = createdByUserId,
            CreatedAt = now,
            ExpiresAt = now + WorkspaceRoles.InvitationLifetime,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            JobRoleIds = (jobRoleIds ?? []).Distinct().ToArray(),
        };
        dbContext.WorkspaceInvitations.Add(row);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new WorkspaceInvitation(row.Id, workspaceId, role, row.ExpiresAt, token, row.Note, row.JobRoleIds);
    }

    public async Task<IReadOnlyList<PendingInvitation>> ListInvitationsAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return await dbContext.WorkspaceInvitations.AsNoTracking()
            .Where(row => row.WorkspaceId == workspaceId && row.AcceptedAt == null && row.ExpiresAt > now)
            .OrderBy(row => row.CreatedAt)
            .Select(row => new PendingInvitation(row.Id, row.Role, row.CreatedAt, row.ExpiresAt, row.Note, row.JobRoleIds))
            .ToListAsync(cancellationToken);
    }

    public async Task RevokeInvitationAsync(
        Guid workspaceId,
        Guid invitationId,
        CancellationToken cancellationToken)
    {
        var removed = await dbContext.WorkspaceInvitations
            .Where(row => row.Id == invitationId && row.WorkspaceId == workspaceId && row.AcceptedAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed == 0)
            throw new NotFoundException("invitation_not_found", "Invitation was not found.");
    }

    public async Task<WorkspaceAccess> AcceptInvitationAsync(
        string token,
        string userId,
        string? displayName,
        CancellationToken cancellationToken)
    {
        var tokenHash = HashToken(token);
        var now = clock.UtcNow;
        var invitation = await dbContext.WorkspaceInvitations.AsNoTracking()
            .SingleOrDefaultAsync(item => item.TokenHash == tokenHash, cancellationToken);
        // 不存在、過期、已使用都回同一個錯誤，避免外人藉錯誤訊息猜測 Token 狀態。
        if (invitation is null || invitation.AcceptedAt is not null || invitation.ExpiresAt <= now
            || await dbContext.Workspaces.AnyAsync(
                workspace => workspace.Id == invitation.WorkspaceId && workspace.DeletedAt != null,
                cancellationToken))
        {
            throw InvitationNotFound();
        }

        // 已經是成員時不消耗邀請，也不改動原本的角色。
        var existing = await FindAccessAsync(userId, invitation.WorkspaceId, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // 以條件式 UPDATE 搶占邀請，兩個人同時接受時只有一人成功。
        var claimed = await dbContext.WorkspaceInvitations
            .Where(item => item.Id == invitation.Id && item.AcceptedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(item => item.AcceptedAt, now)
                    .SetProperty(item => item.AcceptedByUserId, userId),
                cancellationToken);
        if (claimed == 0)
        {
            throw InvitationNotFound();
        }

        dbContext.WorkspaceMembers.Add(new WorkspaceMemberRow
        {
            WorkspaceId = invitation.WorkspaceId,
            UserId = userId,
            Role = invitation.Role,
            DisplayName = NormalizeDisplayName(displayName),
            JoinedAt = now,
        });
        // 邀請一起帶的職務：同一個交易指派，只給這個工作區還存在的職務（邀請之後被刪的略過）。
        if (invitation.JobRoleIds.Length > 0)
        {
            var alive = await dbContext.JobRoles.AsNoTracking()
                .Where(role => role.TenantId == invitation.WorkspaceId && invitation.JobRoleIds.Contains(role.Id))
                .Select(role => role.Id)
                .ToListAsync(cancellationToken);
            foreach (var jobRoleId in alive)
                dbContext.MemberJobRoles.Add(new MemberJobRoleRow { WorkspaceId = invitation.WorkspaceId, UserId = userId, JobRoleId = jobRoleId });
        }
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
            })
        {
            // 同一使用者並行接受兩張邀請：回滾這次搶占，沿用已建立的成員資格。
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            var winner = await FindAccessAsync(userId, invitation.WorkspaceId, cancellationToken);
            if (winner is null)
            {
                throw;
            }

            return winner;
        }

        await transaction.CommitAsync(cancellationToken);
        return (await FindAccessAsync(userId, invitation.WorkspaceId, cancellationToken))!;
    }

    public async Task<WorkspaceMember> UpdateRoleAsync(
        Guid workspaceId,
        string userId,
        string role,
        CancellationToken cancellationToken)
    {
        EnsureValidRole(role);
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var members = await LockMembersAsync(workspaceId, cancellationToken);
        var target = members.SingleOrDefault(member => member.UserId == userId)
            ?? throw MemberNotFound();

        if (target.Role == WorkspaceRoles.Admin && role != WorkspaceRoles.Admin)
        {
            EnsureAnotherAdminRemains(members, target);
        }

        target.Role = role;
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new WorkspaceMember(target.UserId, target.DisplayName, target.Role, target.JoinedAt);
    }

    public async Task RemoveMemberAsync(
        Guid workspaceId,
        string userId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var members = await LockMembersAsync(workspaceId, cancellationToken);
        var target = members.SingleOrDefault(member => member.UserId == userId)
            ?? throw MemberNotFound();

        // 個人工作區的擁有者若被移除，下次登入時會無法重建個人工作區。
        var isPersonalOwner = await dbContext.Workspaces.AsNoTracking()
            .AnyAsync(
                workspace => workspace.Id == workspaceId && workspace.PersonalOwnerUserId == userId,
                cancellationToken);
        if (isPersonalOwner)
        {
            throw new ConflictException(
                "personal_workspace_owner",
                "The owner cannot be removed from their personal Workspace.");
        }

        if (target.Role == WorkspaceRoles.Admin)
        {
            EnsureAnotherAdminRemains(members, target);
        }

        dbContext.WorkspaceMembers.Remove(target);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<WorkspaceMember> FillDisplayNameIfEmptyAsync(
        Guid workspaceId,
        string userId,
        string? displayName,
        CancellationToken cancellationToken)
    {
        var row = await dbContext.WorkspaceMembers
            .SingleOrDefaultAsync(
                member => member.WorkspaceId == workspaceId && member.UserId == userId,
                cancellationToken)
            ?? throw MemberNotFound();
        var normalized = NormalizeDisplayName(displayName);
        if (string.IsNullOrWhiteSpace(row.DisplayName) && normalized is not null)
        {
            row.DisplayName = normalized;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return new WorkspaceMember(row.UserId, row.DisplayName, row.Role, row.JoinedAt);
    }

    internal static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    internal static string? NormalizeDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return null;
        }

        var trimmed = displayName.Trim();
        return trimmed.Length > DisplayNameMaxLength ? trimmed[..DisplayNameMaxLength] : trimmed;
    }

    /// <summary>
    /// 鎖住這個 Workspace 的所有成員列，直到交易結束。
    /// 兩個管理員同時降級彼此時，第二個交易會等第一個提交後看到最新角色，因此不會兩個都成功。
    /// </summary>
    private Task<List<WorkspaceMemberRow>> LockMembersAsync(
        Guid workspaceId,
        CancellationToken cancellationToken) =>
        dbContext.WorkspaceMembers
            .FromSqlInterpolated(
                $"""SELECT * FROM workspace_members WHERE "WorkspaceId" = {workspaceId} FOR UPDATE""")
            .ToListAsync(cancellationToken);

    private static void EnsureAnotherAdminRemains(
        IReadOnlyList<WorkspaceMemberRow> members,
        WorkspaceMemberRow target)
    {
        if (!members.Any(member => member != target && member.Role == WorkspaceRoles.Admin))
        {
            throw new ConflictException(
                "last_admin",
                "A Workspace must keep at least one admin.");
        }
    }

    private static void EnsureValidRole(string role)
    {
        if (!WorkspaceRoles.IsValid(role))
        {
            throw new RequestValidationException(
                "invalid_role",
                $"Role must be one of: {string.Join(", ", WorkspaceRoles.All)}.");
        }
    }

    private Task<WorkspaceAccess?> FindAccessAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken) =>
        (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId && member.WorkspaceId == workspaceId && workspace.DeletedAt == null
            select new WorkspaceAccess(workspace.Id, workspace.Name, member.Role, workspace.PersonalOwnerUserId != null))
        .SingleOrDefaultAsync(cancellationToken);

    private static NotFoundException InvitationNotFound() =>
        new("invitation_not_found", "The invitation does not exist, has expired, or was already used.");

    private static NotFoundException MemberNotFound() =>
        new("member_not_found", "The user is not a member of this Workspace.");
}
