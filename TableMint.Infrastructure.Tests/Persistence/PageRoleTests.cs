using System.Text.Json;
using TableMint.Application.Dashboards;
using TableMint.Application.Errors;
using TableMint.Application.JobRoles;
using TableMint.Application.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>頁面依職務的可見範圍：看得到才讀得到、算得出數字、列得出清單；看不到的一律 403。</summary>
public sealed class PageRoleTests
{
    private sealed record Fixture(Guid Tenant, Guid TableId, JobRole Warehouse, JobRole Shipping,
        Dashboard Everyone, Dashboard WarehouseOnly, Dashboard ShippingOnly);

    private static async Task<Fixture> SeedAsync(AppDbContext db)
    {
        var tenant = await Seed(db);
        var table = await Tables(db, tenant).CreateAsync(new("商品", [AddFieldRequest.Text("name", "名稱", false, 1)]));
        var records = Records(db, tenant);
        foreach (var name in new[] { "紙", "筆", "膠帶" })
            await records.CreateAsync(table.Id, new(J(new { name })));
        var roles = new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(tenant));
        var warehouse = await roles.SaveAsync(null, new("倉管"), default);
        var shipping = await roles.SaveAsync(null, new("出貨"), default);

        var admin = TemplateCenterTests.Pages(db, tenant);
        DashboardWidget Kpi() => new(Guid.NewGuid(), "kpi", "商品數", table.Id, null, "count");
        DashboardWidget List() => new(Guid.NewGuid(), "list", "商品清單", table.Id, null, "count", Size: "large");
        var everyone = await admin.SaveAsync(null, new("總覽", [Kpi()]), default);
        var warehouseOnly = await admin.SaveAsync(null, new("倉管頁", [Kpi(), List()], RoleIds: [warehouse.Id]), default);
        var shippingOnly = await admin.SaveAsync(null, new("出貨頁", [Kpi(), List()], RoleIds: [shipping.Id]), default);
        return new(tenant, table.Id, warehouse, shipping, everyone, warehouseOnly, shippingOnly);
    }

    [Fact]
    public async Task Members_see_unrestricted_pages_and_pages_of_their_own_roles_only()
    {
        await using var db = Db();
        var f = await SeedAsync(db);

        var admin = await TemplateCenterTests.Pages(db, f.Tenant).ListAsync(null, default);
        Assert.Equal(["倉管頁", "出貨頁", "總覽"], admin.Select(p => p.Name).Order(StringComparer.Ordinal));

        var warehouse = TemplateCenterTests.Pages(db, f.Tenant, FixedViewer.Member(f.Warehouse.Id));
        Assert.Equal(["倉管頁", "總覽"], (await warehouse.ListAsync(null, default)).Select(p => p.Name).Order(StringComparer.Ordinal));

        var noRole = TemplateCenterTests.Pages(db, f.Tenant, FixedViewer.Member());
        Assert.Equal(["總覽"], (await noRole.ListAsync(null, default)).Select(p => p.Name));

        var both = TemplateCenterTests.Pages(db, f.Tenant, FixedViewer.Member(f.Warehouse.Id, f.Shipping.Id));
        Assert.Equal(3, (await both.ListAsync(null, default)).Count);
    }

    [Fact]
    public async Task A_page_outside_the_members_roles_is_forbidden_for_reading_numbers_and_lists()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var warehouse = TemplateCenterTests.Pages(db, f.Tenant, FixedViewer.Member(f.Warehouse.Id));
        var listOnShipping = f.ShippingOnly.Widgets.Single(w => w.Type == "list").Id;
        var listOnWarehouse = f.WarehouseOnly.Widgets.Single(w => w.Type == "list").Id;

        // 拒絕：直接用網址開別的職務的頁面、算數字、列清單都擋下。
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => warehouse.GetAsync(f.ShippingOnly.Id, default))).Code);
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => warehouse.ComputePageAsync(f.ShippingOnly.Id, default))).Code);
        Assert.Equal("page_forbidden", (await Assert.ThrowsAsync<ForbiddenException>(() => warehouse.QueryListAsync(f.ShippingOnly.Id, listOnShipping, new(), default))).Code);

        // 允許：自己的職務頁面照常讀到全部資料（3 筆，後端計算）。
        var numbers = await warehouse.ComputePageAsync(f.WarehouseOnly.Id, default);
        Assert.Equal(3, numbers.Single().Count);
        var list = await warehouse.QueryListAsync(f.WarehouseOnly.Id, listOnWarehouse, new(), default);
        Assert.Equal(3, list.TotalCount);
        Assert.Equal(3, list.Items.Count);
        Assert.Equal(3, (await warehouse.ComputePageAsync(f.Everyone.Id, default)).Single().Count);
    }

    [Fact]
    public async Task Only_admins_can_preview_as_a_job_role_and_preview_follows_that_role()
    {
        await using var db = Db();
        var f = await SeedAsync(db);

        var preview = await TemplateCenterTests.Pages(db, f.Tenant).ListAsync(f.Shipping.Id, default);
        Assert.Equal(["出貨頁", "總覽"], preview.Select(p => p.Name).Order(StringComparer.Ordinal));

        var member = TemplateCenterTests.Pages(db, f.Tenant, FixedViewer.Member(f.Warehouse.Id));
        Assert.Equal("admin_required", (await Assert.ThrowsAsync<ForbiddenException>(() => member.ListAsync(f.Shipping.Id, default))).Code);
        Assert.Equal("job_role_not_found", (await Assert.ThrowsAsync<NotFoundException>(
            () => TemplateCenterTests.Pages(db, f.Tenant).ListAsync(Guid.NewGuid(), default))).Code);
    }

    [Fact]
    public async Task Roles_are_validated_and_a_role_used_by_a_page_cannot_be_deleted()
    {
        await using var db = Db();
        var f = await SeedAsync(db);
        var roles = new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(f.Tenant));

        // 頁面只能限定給這個工作區存在的職務。
        var admin = TemplateCenterTests.Pages(db, f.Tenant);
        await Assert.ThrowsAsync<NotFoundException>(() => admin.SaveAsync(null, new("壞頁面", [], RoleIds: [Guid.NewGuid()]), default));
        var foreignTenant = await Seed(db);
        var foreignRole = await new JobRoleManagement(new PostgresJobRoleRepository(db), new Tenant(foreignTenant)).SaveAsync(null, new("別人的職務"), default);
        await Assert.ThrowsAsync<NotFoundException>(() => admin.SaveAsync(null, new("借用別人的職務", [], RoleIds: [foreignRole.Id]), default));

        // 刪掉職務會讓頁面變成全部人可看，所以有頁面在用時擋下；頁面改成不限定後才能刪。
        var inUse = await Assert.ThrowsAsync<ConflictException>(() => roles.DeleteAsync(f.Shipping.Id, f.Shipping.Version, default));
        Assert.Equal("job_role_in_use", inUse.Code);
        await admin.SaveAsync(f.ShippingOnly.Id, new("出貨頁", f.ShippingOnly.Widgets, f.ShippingOnly.Version, RoleIds: []), default);
        await roles.DeleteAsync(f.Shipping.Id, f.Shipping.Version, default);
        Assert.DoesNotContain(await roles.ListAsync(default), r => r.Id == f.Shipping.Id);

        // 同名職務（忽略大小寫）不能重複建立。
        Assert.Equal("job_role_name_taken", (await Assert.ThrowsAsync<ConflictException>(() => roles.SaveAsync(null, new("倉管"), default))).Code);
    }
}
