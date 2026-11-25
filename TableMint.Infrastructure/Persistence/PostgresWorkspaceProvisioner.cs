using Microsoft.EntityFrameworkCore;
using Npgsql;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;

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
            newMember.Role,
            IsPersonal: true);
    }

    public async Task<IReadOnlyList<WorkspaceAccess>> ListAsync(
        string userId,
        CancellationToken cancellationToken)
    {
        var rows = await (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId && workspace.DeletedAt == null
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
                row.Role,
                row.PersonalOwnerUserId is not null))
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
            where member.UserId == userId && member.WorkspaceId == workspaceId && workspace.DeletedAt == null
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
            row.Role,
            row.PersonalOwnerUserId is not null);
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

        return new WorkspaceAccess(workspace.Id, workspace.Name, member.Role, false);
    }

    public async Task DeleteAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        var workspace = await RequireAdminAsync(userId, workspaceId, cancellationToken);
        if (workspace.DeletedAt is not null)
        {
            return;
        }

        // 每個人登入都會用到自己的個人工作區，刪掉會馬上被重建成空的，所以不給刪。
        if (workspace.PersonalOwnerUserId is not null)
        {
            throw new ConflictException(
                "personal_workspace_delete",
                "A personal Workspace cannot be deleted.");
        }

        await dbContext.Workspaces
            .Where(row => row.Id == workspaceId && row.DeletedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.DeletedAt, DateTimeOffset.UtcNow)
                    .SetProperty(row => row.DeletedByUserId, userId),
                cancellationToken);
    }

    public async Task<IReadOnlyList<DeletedWorkspace>> ListDeletedAsync(
        string userId,
        CancellationToken cancellationToken) =>
        await (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId
                && member.Role == WorkspaceRoles.Admin
                && workspace.DeletedAt != null
            orderby workspace.DeletedAt descending
            select new DeletedWorkspace(workspace.Id, workspace.Name, workspace.DeletedAt!.Value))
        .ToArrayAsync(cancellationToken);

    public async Task<WorkspaceAccess> RestoreAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        await RequireAdminAsync(userId, workspaceId, cancellationToken);
        await dbContext.Workspaces
            .Where(row => row.Id == workspaceId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.DeletedAt, (DateTimeOffset?)null)
                    .SetProperty(row => row.DeletedByUserId, (string?)null),
                cancellationToken);
        return (await GetAccessAsync(userId, workspaceId, cancellationToken))!;
    }

    public async Task PurgeAsync(
        string userId,
        Guid workspaceId,
        string confirmName,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // 鎖住工作區列：同時有人還原或永久刪除時，後到的會等前一個結束再判斷。
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""SELECT 1 FROM workspaces WHERE "Id" = {workspaceId} FOR UPDATE""",
            cancellationToken);
        var workspace = await RequireAdminAsync(userId, workspaceId, cancellationToken);
        if (workspace.DeletedAt is null)
        {
            throw new ConflictException(
                "workspace_not_deleted",
                "Only a deleted Workspace can be permanently deleted.");
        }

        if (!string.Equals(confirmName?.Trim(), workspace.Name, StringComparison.Ordinal))
        {
            throw new RequestValidationException(
                "workspace_name_mismatch",
                "The confirmation does not match the Workspace name.");
        }

        // 先清掉掛在資料表上的東西，最後刪工作區列；成員、邀請、職務、常用欄位隨外鍵一起刪除。
        // 欄位之間互相參照（連結、帶入、加總），先斷開再刪。任何一步失敗，整個交易回滾。
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DELETE FROM automation_logs WHERE "TenantId" = {workspaceId};
            DELETE FROM automation_rules WHERE "TenantId" = {workspaceId};
            DELETE FROM record_changes WHERE "TenantId" = {workspaceId};
            DELETE FROM transfer_receipts WHERE "TenantId" = {workspaceId};
            DELETE FROM views WHERE "TenantId" = {workspaceId};
            DELETE FROM dashboards WHERE "TenantId" = {workspaceId};
            DELETE FROM records WHERE "TenantId" = {workspaceId}
                OR "TableId" IN (SELECT "Id" FROM tables WHERE "TenantId" = {workspaceId});
            UPDATE fields SET "LinkedTableId" = NULL, "LookupSourceFieldId" = NULL,
                "RollupLinkFieldId" = NULL, "RollupSourceFieldId" = NULL
                WHERE "TableId" IN (SELECT "Id" FROM tables WHERE "TenantId" = {workspaceId});
            DELETE FROM fields WHERE "TableId" IN (SELECT "Id" FROM tables WHERE "TenantId" = {workspaceId});
            DELETE FROM tables WHERE "TenantId" = {workspaceId};
            DELETE FROM workspaces WHERE "Id" = {workspaceId};
            """,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// 以路由上的工作區判斷（含已刪除的）：不是成員回 404，不透露工作區是否存在；不是管理者回 403。
    /// </summary>
    private async Task<WorkspaceRow> RequireAdminAsync(
        string userId,
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        var found = await (
            from member in dbContext.WorkspaceMembers.AsNoTracking()
            join workspace in dbContext.Workspaces.AsNoTracking()
                on member.WorkspaceId equals workspace.Id
            where member.UserId == userId && member.WorkspaceId == workspaceId
            select new { Workspace = workspace, member.Role })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("workspace_not_found", "Workspace was not found.");
        if (found.Role != WorkspaceRoles.Admin)
        {
            throw new ForbiddenException("admin_required", "Only admins can delete or restore a Workspace.");
        }

        return found.Workspace;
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
            select new WorkspaceAccess(workspace.Id, workspace.Name, member.Role, true))
        .FirstOrDefaultAsync(cancellationToken);
}
