using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.History;
using DomainRecord = TableMint.Domain.Tables.Record;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresRecordRepository(AppDbContext dbContext)
    : IRecordRepository
{
    public Task LockWorkspaceWritesAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Workspace write locks require an active transaction.");

        return ApprovalGuard.Lock(dbContext, tenantId, cancellationToken);
    }

    public async Task AddAsync(
        DomainRecord record,
        CancellationToken cancellationToken)
    {
        await using var writeTransaction = dbContext.Database.CurrentTransaction is null ? await dbContext.Database.BeginTransactionAsync(cancellationToken) : null;
        await ApprovalGuard.EnsureWritable(dbContext, record.TenantId, record.TableId, null, null, record.Data, cancellationToken);
        dbContext.Records.Add(ToRow(record));
        Track(record, ChangeKinds.Created, RecordDiff.Compute(null, record.Data));
        await dbContext.SaveChangesAsync(cancellationToken);
        if (writeTransaction is not null) await writeTransaction.CommitAsync(cancellationToken);
    }

    public async Task EnsureCanAddAsync(Guid tenantId, Guid tableId, JsonElement data, CancellationToken cancellationToken)
    {
        await using var checkTransaction = dbContext.Database.CurrentTransaction is null ? await dbContext.Database.BeginTransactionAsync(cancellationToken) : null;
        await ApprovalGuard.EnsureWritable(dbContext, tenantId, tableId, null, null, data, cancellationToken);
    }

    public IDisposable ExemptFromApprovalLock(Guid recordId)
    {
        if (dbContext.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Approval lock exemptions require an active transaction.");
        dbContext.ApprovalExemptions.Add(recordId);
        return new Exemption(dbContext, recordId);
    }

    private sealed class Exemption(AppDbContext db, Guid id) : IDisposable
    {
        public void Dispose() => db.ApprovalExemptions.Remove(id);
    }

    public async Task<DomainRecord?> GetDeletedAsync(Guid tenantId, Guid tableId, Guid recordId, CancellationToken cancellationToken)
    {
        var row = await dbContext.Records.AsNoTracking().SingleOrDefaultAsync(
            record => record.TenantId == tenantId && record.TableId == tableId && record.Id == recordId && record.DeletedAt != null,
            cancellationToken);
        return row is null ? null : ToDomain(row);
    }

    public async Task<IReadOnlyList<DomainRecord>> ListDeletedLinkedAsync(
        Guid tenantId,
        Guid tableId,
        string linkFieldKey,
        Guid parentId,
        DateTimeOffset deletedAt,
        CancellationToken cancellationToken)
    {
        var filter = JsonSerializer.SerializeToElement(new Dictionary<string, string> { [linkFieldKey] = parentId.ToString("D") });
        var rows = await dbContext.Records.AsNoTracking()
            .Where(record => record.TenantId == tenantId && record.TableId == tableId && record.DeletedAt == deletedAt &&
                EF.Functions.JsonContains(record.Data, filter))
            .OrderBy(record => record.CreatedAt).ThenBy(record => record.Id)
            .ToListAsync(cancellationToken);
        return rows.Select(ToDomain).ToArray();
    }

    /// <summary>與資料寫入同一交易記錄這次修改；來源與操作者取自目前請求（見 ChangeAmbient）。</summary>
    private void Track(DomainRecord record, string kind, IReadOnlyList<FieldChange> changes)
    {
        if (ChangeAmbient.Quiet) return;
        var actor = ChangeAmbient.Actor;
        dbContext.RecordChanges.Add(new RecordChangeRow
        {
            Id = Guid.NewGuid(),
            TenantId = record.TenantId,
            TableId = record.TableId,
            RecordId = record.Id,
            Kind = kind,
            Source = ChangeAmbient.Source,
            SourceRef = Truncate(ChangeAmbient.Reference),
            ActorId = Truncate(actor?.Id),
            ActorName = Truncate(actor?.Name),
            At = record.UpdatedAt,
            Version = record.Version,
            Changes = JsonSerializer.SerializeToElement(changes, HistoryJson.Options),
        });
    }

    private static string? Truncate(string? value) => value is { Length: > 200 } ? value[..200] : value;

    public async Task<DomainRecord?> GetAsync(
        Guid tenantId,
        Guid tableId,
        Guid recordId,
        CancellationToken cancellationToken)
    {
        var row = await dbContext.Records
            .AsNoTracking()
            .SingleOrDefaultAsync(
                record =>
                    record.TenantId == tenantId &&
                    record.TableId == tableId &&
                    record.Id == recordId &&
                    record.DeletedAt == null,
                cancellationToken);

        return row is null ? null : ToDomain(row);
    }

    public async Task<RecordPage> QueryAsync(
        Guid tenantId,
        Guid tableId,
        RecordQuery query,
        CancellationToken cancellationToken)
    {
        if (query.Advanced is not null)
        {
            var sql = new ViewQuerySql(tenantId, tableId, query.Advanced);
            var countCommand = $"SELECT COUNT(*)::int AS \"Value\" FROM records WHERE {sql.Where}";
            var count = await dbContext.Database.SqlQueryRaw<int>(countCommand, sql.Parameters.ToArray()).SingleAsync(cancellationToken);
            var limit = sql.Parameter(query.PageSize);
            var offset = sql.Parameter((query.Page - 1) * query.PageSize);
            var selectCommand = $"SELECT * FROM records WHERE {sql.Where} ORDER BY {sql.Order} LIMIT {limit} OFFSET {offset}";
            var selected = await dbContext.Records.FromSqlRaw(selectCommand, sql.Parameters.ToArray())
                .AsNoTracking().ToListAsync(cancellationToken);
            return new RecordPage(selected.Select(ToDomain).ToArray(), count);
        }
        IQueryable<RecordRow> source = dbContext.Records;
        if (query.SearchFieldKey is not null && query.SearchText is not null)
        {
            // Field Key 與搜尋文字都以參數傳入；EF 無法把 jsonb 屬性的 ILIKE 轉成 SQL，因此用 FromSql。
            var pattern = $"%{EscapeLikePattern(query.SearchText)}%";
            source = dbContext.Records.FromSqlInterpolated(
                $"""SELECT * FROM records WHERE "Data" ->> {query.SearchFieldKey} ILIKE {pattern} ESCAPE '\'""");
        }

        var records = source
            .AsNoTracking()
            .Where(record =>
                record.TenantId == tenantId &&
                record.TableId == tableId &&
                record.DeletedAt == null);
        if (query.Ids is { Count: > 0 })
        {
            var ids = query.Ids.ToArray();
            records = records.Where(record => ids.Contains(record.Id));
        }

        if (query.FilterFieldKey is not null && query.FilterValue is not null)
        {
            var filter = JsonSerializer.SerializeToElement(
                new Dictionary<string, JsonElement>
                {
                    [query.FilterFieldKey] = query.FilterValue.Value.Clone(),
                });
            records = records.Where(record =>
                EF.Functions.JsonContains(record.Data, filter));
        }

        var totalCount = await records.CountAsync(cancellationToken);
        var ordered = (query.SortBy, query.SortDirection) switch
        {
            (RecordSortBy.CreatedAt, SortDirection.Ascending) =>
                records.OrderBy(record => record.CreatedAt).ThenBy(record => record.Id),
            (RecordSortBy.CreatedAt, SortDirection.Descending) =>
                records.OrderByDescending(record => record.CreatedAt)
                    .ThenByDescending(record => record.Id),
            (RecordSortBy.UpdatedAt, SortDirection.Ascending) =>
                records.OrderBy(record => record.UpdatedAt).ThenBy(record => record.Id),
            (RecordSortBy.UpdatedAt, SortDirection.Descending) =>
                records.OrderByDescending(record => record.UpdatedAt)
                    .ThenByDescending(record => record.Id),
            _ => throw new ArgumentOutOfRangeException(nameof(query)),
        };
        var rows = await ordered
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new RecordPage(
            rows.Select(ToDomain).ToArray(),
            totalCount);
    }

    public async Task UpdateAsync(
        DomainRecord record,
        CancellationToken cancellationToken)
    {
        var data = record.Data.Clone();
        await using var writeTransaction = dbContext.Database.CurrentTransaction is null ? await dbContext.Database.BeginTransactionAsync(cancellationToken) : null;
        await ApprovalGuard.EnsureWritable(dbContext, record.TenantId, record.TableId, record.Id, null, data, cancellationToken);
        var expectedVersion = record.Version - 1;
        var stored = await dbContext.Records.AsNoTracking()
            .Where(row => row.Id == record.Id && row.TenantId == record.TenantId)
            .Select(row => new { row.Data, row.DeletedAt })
            .SingleOrDefaultAsync(cancellationToken);
        var affected = await dbContext.Records
            .Where(stored =>
                stored.Id == record.Id &&
                stored.TenantId == record.TenantId &&
                stored.Version == expectedVersion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(stored => stored.Data, data)
                    .SetProperty(stored => stored.SchemaVersion, record.SchemaVersion)
                    .SetProperty(stored => stored.Version, record.Version)
                    .SetProperty(stored => stored.UpdatedAt, record.UpdatedAt)
                    .SetProperty(stored => stored.DeletedAt, record.DeletedAt),
                cancellationToken);

        if (affected == 0)
        {
            throw new ConflictException(
                "record_version_conflict",
                "The record was modified by another request.");
        }

        if (stored is not null)
        {
            var kind = (stored.DeletedAt, record.DeletedAt) switch
            {
                (null, not null) => ChangeKinds.Deleted,
                (not null, null) => ChangeKinds.Restored,
                _ => ChangeKinds.Updated,
            };
            var changes = RecordDiff.Compute(stored.Data, data);
            if (kind != ChangeKinds.Updated || changes.Count > 0)
            {
                Track(record, kind, kind == ChangeKinds.Deleted ? [] : changes);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }
        if (writeTransaction is not null) await writeTransaction.CommitAsync(cancellationToken);
    }

    /// <summary>使用者輸入的 %、_ 與跳脫字元本身須當作一般文字比對。</summary>
    private static string EscapeLikePattern(string text) =>
        text.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);

    private static RecordRow ToRow(DomainRecord record) =>
        new()
        {
            Id = record.Id,
            TenantId = record.TenantId,
            TableId = record.TableId,
            Data = record.Data.Clone(),
            SchemaVersion = record.SchemaVersion,
            Version = record.Version,
            CreatedAt = record.CreatedAt,
            UpdatedAt = record.UpdatedAt,
            DeletedAt = record.DeletedAt,
        };

    private static DomainRecord ToDomain(RecordRow row)
    {
        var record = DomainRecord.Rehydrate(
            row.Id,
            row.TenantId,
            row.TableId,
            row.Data,
            row.SchemaVersion,
            row.Version,
            row.CreatedAt,
            row.UpdatedAt,
            row.DeletedAt);
        record.RestoreApproval(row.Approval?.Deserialize<TableMint.Domain.Tables.ApprovalInfo>());
        return record;
    }
}
