using TableMint.Application.Abstractions;
using TableMint.Application.Errors;

namespace TableMint.Application.Records;

public sealed record SavedView(Guid Id, Guid TenantId, Guid TableId, string Name, ViewDefinition Definition, int Version);
public sealed record SaveViewRequest(string Name, ViewDefinition? Definition, int ExpectedVersion = 0);
public interface IViewRepository
{
    Task<IReadOnlyList<SavedView>> ListAsync(Guid tenantId, Guid tableId, CancellationToken token);
    Task SaveAsync(SavedView view, bool create, CancellationToken token);
    Task DeleteAsync(Guid tenantId, Guid tableId, Guid id, int version, CancellationToken token);
}

public sealed class SavedViewManagement(IViewRepository views, ITableRepository tables, ITenantContext tenant)
{
    private async Task<TableMint.Domain.Tables.Table> Table(Guid tableId, CancellationToken token) =>
        await tables.GetAsync(tenant.TenantId, tableId, token) ?? throw new NotFoundException("table_not_found", "Table was not found.");

    public async Task<IReadOnlyList<SavedView>> ListAsync(Guid tableId, CancellationToken token)
    {
        await Table(tableId, token);
        return await views.ListAsync(tenant.TenantId, tableId, token);
    }
    public async Task<SavedView> SaveAsync(Guid tableId, Guid? id, SaveViewRequest request, CancellationToken token)
    {
        var table = await Table(tableId, token);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200)
            throw new RequestValidationException("invalid_view_name", "View name must contain 1 to 200 characters.");
        ViewQueryRules.Validate(table, request.Definition);
        if (id is not null)
        {
            var existing = (await views.ListAsync(tenant.TenantId, tableId, token)).SingleOrDefault(v => v.Id == id)
                ?? throw new NotFoundException("view_not_found", "View was not found.");
            if (existing.Version != request.ExpectedVersion) throw new ConflictException("view_version_conflict", "View has changed.");
        }
        // 搜尋文字只在當下的畫面，不存進檢視。
        var view = new SavedView(id ?? Guid.NewGuid(), tenant.TenantId, tableId, request.Name.Trim(), request.Definition! with { Search = null }, id is null ? 1 : request.ExpectedVersion + 1);
        await views.SaveAsync(view, id is null, token);
        return view;
    }
    public async Task DeleteAsync(Guid tableId, Guid id, int version, CancellationToken token)
    {
        await Table(tableId, token);
        await views.DeleteAsync(tenant.TenantId, tableId, id, version, token);
    }
}
