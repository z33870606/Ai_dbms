using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;
namespace TableMint.Infrastructure.Tests.Persistence;
public sealed class AutomationTests
{
    private static RecordManagement Automated(AppDbContext db, Guid tenant)
    {
        var records = new PostgresRecordRepository(db); var tables = new PostgresTableRepository(db);
        return new(records, tables, new Tenant(tenant), new Clock(), new DynamicValidator(), new EfUnitOfWork(db), new AutomationEngine(new PostgresAutomationStore(db), tables, records, new Clock()));
    }
    [Fact]
    public async Task Create_update_conditions_disabled_rules_and_no_recursive_trigger()
    {
        await using var db = Db(); var tenant = await Seed(db);
        var table = await Tables(db, tenant).CreateAsync(new("Rules", [AddFieldRequest.Number("n", "N", false, 1, NumberMode.Decimal), AddFieldRequest.Text("status", "Status", false, 1), AddFieldRequest.Formula("double", "Double", 1, "{n} * 2")]));
        var store = new PostgresAutomationStore(db); var management = new AutomationManagement(store, new PostgresTableRepository(db), new Tenant(tenant));
        var n = table.Fields[0].Id; var status = table.Fields[1].Id;
        await management.SaveAsync(table.Id, null, new("On create", true, new("create", null, [new(n,"gt",J(5))], [new(status,J("ready"))])), default);
        var updateRule = await management.SaveAsync(table.Id, null, new("On change", true, new("update",n,[],[new(n,J(20))])), default);
        var records = Automated(db,tenant);
        var record = await records.CreateAsync(table.Id,new(J(new{n=10})));
        Assert.Equal("ready",record.Data.GetProperty("status").GetString());
        record = await records.UpdateAsync(table.Id,record.Id,new(J(new{n=11}),record.Version));
        Assert.Equal(20,record.Data.GetProperty("n").GetInt32()); Assert.Equal(40,record.Data.GetProperty("double").GetInt32());
        Assert.Equal(2,(await store.LogsAsync(tenant,table.Id,default)).Count);
        await management.SaveAsync(table.Id,updateRule.Id,new(updateRule.Name,false,updateRule.Definition,updateRule.Version),default);
        record = await records.UpdateAsync(table.Id,record.Id,new(J(new{n=12}),record.Version));
        Assert.Equal(12,record.Data.GetProperty("n").GetInt32());
        Assert.Equal(2,(await store.LogsAsync(tenant,table.Id,default)).Count);
        Assert.Empty(await store.LogsAsync(Guid.NewGuid(),table.Id,default));
        await Assert.ThrowsAsync<RequestValidationException>(()=>management.SaveAsync(table.Id,null,new("Bad",true,new("create",null,[],[new(table.Fields[2].Id,J(1))])),default));
        await Assert.ThrowsAsync<NotFoundException>(()=>new AutomationManagement(store,new PostgresTableRepository(db),new Tenant(Guid.NewGuid())).SaveAsync(table.Id,null,new("Bad",true,updateRule.Definition),default));
        await new PostgresApprovalRepository(db).TransitionAsync(tenant,table.Id,record.Id,new("submit",record.Version),"editor",false,default);
        await Assert.ThrowsAsync<ConflictException>(()=>records.UpdateAsync(table.Id,record.Id,new(J(new{n=13}),record.Version+1)));
        Assert.Equal(12,(await records.GetAsync(table.Id,record.Id))!.Data.GetProperty("n").GetInt32());
    }
    [Fact]
    public async Task Failed_rule_is_logged_without_partial_actions_and_batch_rolls_back_logs()
    {
        await using var db=Db();var tenant=await Seed(db);
        var table=await Tables(db,tenant).CreateAsync(new("Failure",[AddFieldRequest.Number("n","N",false,1,NumberMode.Decimal),AddFieldRequest.Formula("inverse","Inverse",1,"10 / {n}")]));
        var store=new PostgresAutomationStore(db);var management=new AutomationManagement(store,new PostgresTableRepository(db),new Tenant(tenant));
        await management.SaveAsync(table.Id,null,new("Zero",true,new("create",null,[],[new(table.Fields[0].Id,J(0))])),default);
        var records=Automated(db,tenant);
        var created=await records.CreateAsync(table.Id,new(J(new{n=2})));
        Assert.Equal(2,created.Data.GetProperty("n").GetInt32()); Assert.Equal(5,created.Data.GetProperty("inverse").GetInt32());
        var log=Assert.Single(await store.LogsAsync(tenant,table.Id,default));Assert.Equal("error",log.Outcome);Assert.NotNull(log.Error);
        await new PostgresApprovalRepository(db).TransitionAsync(tenant,table.Id,created.Id,new("submit",created.Version),"editor",false,default);
        await Assert.ThrowsAsync<ConflictException>(()=>records.BatchAsync(table.Id,new([
            new(null,null,J(new{n=3})),new(created.Id,created.Version+1,J(new{n=4}))])));
        Assert.Single(await store.LogsAsync(tenant,table.Id,default));
        Assert.Equal(1,(await records.ListAsync(table.Id,new())).TotalCount);
    }
}
