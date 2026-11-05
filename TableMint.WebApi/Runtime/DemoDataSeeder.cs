using TableMint.Application.Tables;
using TableMint.Application.Templates;

namespace TableMint.WebApi.Runtime;

/// <summary>
/// 在目前 Workspace 建立「訂單管理」範本與範例資料。供啟動種子資料與新工作區勾選範例使用；
/// 與範本中心不同，已有同名表時不自動加編號，而是不重複建立。
/// </summary>
public sealed class DemoDataSeeder(TableManagement tables, TemplateCenter templates)
{
    private static readonly AppTemplate Orders = TemplateCatalog.Find("orders")!;
    public static readonly string[] TableNames = Orders.Tables.Select(table => table.Name).ToArray();

    /// <returns>已建立時為 true；這組表已經在工作區裡則為 false。</returns>
    public async Task<bool> SeedAsync(CancellationToken cancellationToken = default)
    {
        var existing = await tables.ListAsync(cancellationToken);
        if (existing.Any(table => TableNames.Contains(table.Name)))
        {
            return false;
        }

        await templates.CreateAsync(Orders, includeSampleData: true, cancellationToken);
        return true;
    }
}
