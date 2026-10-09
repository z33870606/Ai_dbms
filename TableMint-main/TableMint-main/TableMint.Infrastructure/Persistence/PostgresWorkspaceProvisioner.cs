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
            Name = PersonalWorkspaceName(displayName),
            PersonalOwnerUserId = userId,
            CreatedAt = now,
        };
        var newMember = new WorkspaceMemberRow
        {
            WorkspaceId = newWorkspace.Id,
            UserId = userId,
            Role = "admin",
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
        CancellationToken cancellationToken) =>
        await (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId
            orderby member.JoinedAt, workspace.Name
            select new WorkspaceAccess(workspace.Id, workspace.Name, member.Role))
        .ToArrayAsync(cancellationToken);

    public Task<WorkspaceAccess?> GetAccessAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken) =>
        (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId && member.WorkspaceId == workspaceId
            select new WorkspaceAccess(workspace.Id, workspace.Name, member.Role))
        .SingleOrDefaultAsync(cancellationToken);

    public async Task<WorkspaceAccess> CreateAsync(
        string userId,
        string name,
        CancellationToken cancellationToken)
    {
        var normalizedName = name.Trim();
        if (normalizedName.Length > 200)
        {
            normalizedName = normalizedName[..200];
        }

        var now = DateTimeOffset.UtcNow;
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
            JoinedAt = now,
        };
        dbContext.Workspaces.Add(workspace);
        dbContext.WorkspaceMembers.Add(member);
        await dbContext.SaveChangesAsync(cancellationToken);

        return new WorkspaceAccess(workspace.Id, workspace.Name, member.Role);
    }

    private static string PersonalWorkspaceName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return "我的工作區";
        }

        var owner = displayName.Trim();
        if (owner.Length > 196)
        {
            owner = owner[..196];
        }

        return $"{owner}的工作區";
    }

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
