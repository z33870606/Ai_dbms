using System.Text.Json;

namespace TableMint.Domain.Tables;

public sealed class Record
{
    private Record(
        Guid id,
        Guid tenantId,
        Guid tableId,
        JsonElement data,
        int schemaVersion,
        int version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? deletedAt)
    {
        Id = id;
        TenantId = tenantId;
        TableId = tableId;
        Data = data.Clone();
        SchemaVersion = schemaVersion;
        Version = version;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        DeletedAt = deletedAt;
    }

    public Guid Id { get; }

    public Guid TenantId { get; }

    public Guid TableId { get; }

    public JsonElement Data { get; private set; }

    public int SchemaVersion { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }
    public ApprovalInfo? Approval { get; private set; }
    public void RestoreApproval(ApprovalInfo? approval) => Approval = approval;

    public static Record Create(
        Guid id,
        Guid tenantId,
        Guid tableId,
        JsonElement data,
        int schemaVersion,
        DateTimeOffset createdAt) =>
        new(
            id,
            tenantId,
            tableId,
            data,
            schemaVersion,
            version: 1,
            createdAt,
            updatedAt: createdAt,
            deletedAt: null);

    public static Record Rehydrate(
        Guid id,
        Guid tenantId,
        Guid tableId,
        JsonElement data,
        int schemaVersion,
        int version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? deletedAt) =>
        new(
            id,
            tenantId,
            tableId,
            data,
            schemaVersion,
            version,
            createdAt,
            updatedAt,
            deletedAt);

    public void Update(
        JsonElement data,
        int schemaVersion,
        DateTimeOffset updatedAt)
    {
        Data = data.Clone();
        SchemaVersion = schemaVersion;
        Version++;
        UpdatedAt = updatedAt;
    }

    /// <summary>從回收區還原：放回（已依目前欄位整理並重算的）資料並清除刪除時間。</summary>
    public void Restore(JsonElement data, int schemaVersion, DateTimeOffset restoredAt)
    {
        Data = data.Clone();
        SchemaVersion = schemaVersion;
        DeletedAt = null;
        Version++;
        UpdatedAt = restoredAt;
    }

    public void Delete(DateTimeOffset deletedAt)
    {
        DeletedAt = deletedAt;
        Version++;
        UpdatedAt = deletedAt;
    }
}
