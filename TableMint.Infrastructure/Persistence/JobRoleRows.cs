namespace TableMint.Infrastructure.Persistence;

/// <summary>職務（倉管、出貨……），屬於工作區；決定成員看得到哪些頁面。</summary>
internal sealed class JobRoleRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    /// <summary>勾了才讓這個職務的成員在側欄看到資料表與關聯圖（只影響畫面，不是資料權限）。</summary>
    public bool CanOpenTables { get; set; }
    public int Version { get; set; }
}

/// <summary>成員與職務：一個成員可以有多個職務。成員或職務刪除時一起刪。</summary>
internal sealed class MemberJobRoleRow
{
    public Guid WorkspaceId { get; set; }
    public required string UserId { get; set; }
    public Guid JobRoleId { get; set; }
}
