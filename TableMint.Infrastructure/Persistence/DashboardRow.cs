using System.Text.Json;

namespace TableMint.Infrastructure.Persistence;

/// <summary>畫面上叫「頁面」；資料表沿用 dashboards，既有儀表板就是頁面。</summary>
internal sealed class DashboardRow
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public required string Name { get; set; }
    public JsonElement Widgets { get; set; }
    public int Version { get; set; }
    /// <summary>給哪些職務看（job_roles.Id）；空陣列＝全部成員。</summary>
    public Guid[] RoleIds { get; set; } = [];
    /// <summary>頁面順序（工作區共用）；新頁面排最後。</summary>
    public int Position { get; set; }
}
