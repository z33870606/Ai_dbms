using Microsoft.EntityFrameworkCore;
using Npgsql;
using TableMint.Application.Abstractions;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresWorkspaceProvisioner(AppDbContext dbContext)
    : IWorkspaceProvisioner
{
    public async Task<WorkspaceAccess> EnsurePersonalWorkspaceAsync(
        string userId,
        string? displayName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new ArgumentException("Authgear user ID is required.", nameof(userId));
        }

        var existing = await FindAccessAsync(userId, cancellationToken);

        if (existing is not null)
        {
            return existing;
        }

        var now = DateTimeOffset.UtcNow;
        var newWorkspace = new WorkspaceRow
        {
            Id = Guid.NewGuid(),
            Name = WorkspaceDisplay.PersonalName(displayName),
            PersonalOwnerUserId = userId,
            CreatedAt = now,
        };
        var newMember = new WorkspaceMemberRow
        {
            WorkspaceId = newWorkspace.Id,
            UserId = userId,
            Role = "admin",
            DisplayName = PostgresWorkspaceMembership.NormalizeDisplayName(displayName),
            JoinedAt = now,
        };

        dbContext.Workspaces.Add(newWorkspace);
        dbContext.WorkspaceMembers.Add(newMember);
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
            dbContext.ChangeTracker.Clear();
            var winner = await FindAccessAsync(userId, cancellationToken);
            if (winner is null)
            {
                throw;
            }

            return winner;
        }

        return new WorkspaceAccess(
            newWorkspace.Id,
            newWorkspace.Name,
            newMember.Role);
    }

    public async Task<IReadOnlyList<WorkspaceAccess>> ListAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var rows = await (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId
            orderby member.JoinedAt, workspace.Name
            select new WorkspaceRowView(
                workspace.Id,
                workspace.Name,
                workspace.PersonalOwnerUserId,
                member.Role))
            .ToArrayAsync(cancellationToken);
        var ownerNames = await OwnerDisplayNamesAsync(rows, userId, cancellationToken);
        return rows
            .Select(row => new WorkspaceAccess(
                row.Id,
                WorkspaceDisplay.NameForViewer(
                    row.Name,
                    row.PersonalOwnerUserId,
                    userId,
                    ownerNames.GetValueOrDefault(row.Id)),
                row.Role))
            .ToArray();
    }

    public async Task<WorkspaceAccess?> GetAccessAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        var row = await (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId && member.WorkspaceId == workspaceId
            select new WorkspaceRowView(
                workspace.Id,
                workspace.Name,
                workspace.PersonalOwnerUserId,
                member.Role))
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var ownerNames = await OwnerDisplayNamesAsync([row], userId, cancellationToken);
        return new WorkspaceAccess(
            row.Id,
            WorkspaceDisplay.NameForViewer(
                row.Name,
                row.PersonalOwnerUserId,
                userId,
                ownerNames.GetValueOrDefault(row.Id)),
            row.Role);
    }

    public async Task<WorkspaceAccess> CreateAsync(
        string userId,
        string name,
        CancellationToken cancellationToken)
    {
        var normalizedName = name.Trim();
        var now = DateTimeOffset.UtcNow;
        // 沿用使用者在其他 Workspace 的顯示名稱，成員列表才不會只看到 Authgear ID。
        var displayName = await dbContext.WorkspaceMembers.AsNoTracking()
            .Where(existing => existing.UserId == userId && existing.DisplayName != null)
            .Select(existing => existing.DisplayName)
            .FirstOrDefaultAsync(cancellationToken);
        var workspace = new WorkspaceRow
        {
            Id = Guid.NewGuid(),
            Name = normalizedName,
            PersonalOwnerUserId = null,
            CreatedAt = now,
        };
        var member = new WorkspaceMemberRow
        {
            WorkspaceId = workspace.Id,
            UserId = userId,
            Role = "admin",
            DisplayName = displayName,
            JoinedAt = now,
        };
        dbContext.Workspaces.Add(workspace);
        dbContext.WorkspaceMembers.Add(member);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new WorkspaceAccess(workspace.Id, workspace.Name, member.Role);
    }

    private async Task<Dictionary<Guid, string?>> OwnerDisplayNamesAsync(
        IReadOnlyList<WorkspaceRowView> rows,
        string viewerUserId,
        CancellationToken cancellationToken)
    {
        var foreign = rows
            .Where(row => row.PersonalOwnerUserId is not null
                && row.PersonalOwnerUserId != viewerUserId
                && row.Name == WorkspaceDisplay.DefaultPersonalName)
            .ToArray();
        if (foreign.Length == 0)
        {
            return [];
        }

        var ownerIds = foreign.Select(row => row.PersonalOwnerUserId!).Distinct().ToArray();
        var named = await dbContext.WorkspaceMembers.AsNoTracking()
            .Where(member => ownerIds.Contains(member.UserId) && member.DisplayName != null)
            .Select(member => new { member.WorkspaceId, member.UserId, member.DisplayName })
            .ToListAsync(cancellationToken);

        var names = new Dictionary<Guid, string?>();
        foreach (var row in foreign)
        {
            var onWorkspace = named.FirstOrDefault(member =>
                member.WorkspaceId == row.Id && member.UserId == row.PersonalOwnerUserId);
            var anywhere = named.FirstOrDefault(member => member.UserId == row.PersonalOwnerUserId);
            names[row.Id] = onWorkspace?.DisplayName ?? anywhere?.DisplayName;
        }

        return names;
    }

    private sealed record WorkspaceRowView(
        Guid Id,
        string Name,
        string? PersonalOwnerUserId,
        string Role);

    private Task<WorkspaceAccess?> FindAccessAsync(
        string userId,
        CancellationToken cancellationToken) =>
        (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId && workspace.PersonalOwnerUserId == userId
            orderby member.JoinedAt
            select new WorkspaceAccess(workspace.Id, workspace.Name, member.Role))
        .FirstOrDefaultAsync(cancellationToken);
}
