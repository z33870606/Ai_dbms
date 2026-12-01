using TableMint.Application.Errors;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;
using static TableMint.Infrastructure.Tests.Persistence.ApprovalTests;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>流程六批次三：底部合計可逐欄關閉，存在資料表上、所有人共用。</summary>
public sealed class TableSettingsTests
{
    [Fact]
    public async Task Hidden_totals_are_saved_on_the_table_and_only_accept_number_fields()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant);
        var table = await tables.CreateAsync(new("合計設定", [
            AddFieldRequest.Text("name", "名稱", false, 1),
            AddFieldRequest.Number("price", "單價", false, 1, NumberMode.Decimal),
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer)]));
        var price = table.Fields[1].Id;
        Assert.Empty(table.HiddenTotalFieldIds!);

        var updated = await tables.UpdateAsync(table.Id, new(null, table.Version, HiddenTotalFieldIds: [price]));
        Assert.Equal([price], updated.HiddenTotalFieldIds);
        Assert.Equal(table.Version + 1, updated.Version);
        Assert.Equal([price], (await tables.GetAsync(table.Id))!.HiddenTotalFieldIds);
        Assert.Equal("合計設定", updated.Name);

        await Assert.ThrowsAsync<RequestValidationException>(() => tables.UpdateAsync(table.Id, new(null, updated.Version, HiddenTotalFieldIds: [table.Fields[0].Id])));
        await Assert.ThrowsAsync<ConflictException>(() => tables.UpdateAsync(table.Id, new(null, table.Version, HiddenTotalFieldIds: [])));
        var cleared = await tables.UpdateAsync(table.Id, new(null, updated.Version, HiddenTotalFieldIds: []));
        Assert.Empty(cleared.HiddenTotalFieldIds!);
    }

    [Fact]
    public async Task Summary_fields_for_the_data_list_are_saved_on_the_table_in_order()
    {
        await using var db = Db(); var tenant = await Seed(db); var tables = Tables(db, tenant);
        var table = await tables.CreateAsync(new("摘要設定", [
            AddFieldRequest.Text("name", "名稱", false, 1),
            AddFieldRequest.Date("due", "日期", false, 1),
            AddFieldRequest.Number("qty", "數量", false, 1, NumberMode.Integer),
            .. "abcdefg".Select(c => AddFieldRequest.Text(c.ToString(), c.ToString().ToUpperInvariant(), false, 1))]));
        var ids = table.Fields.Select(f => f.Id).ToArray();
        Assert.Empty(table.SummaryFieldIds!);

        // 依勾選的順序保存（例如先數量再日期），所有人共用；空清單＝改回自動挑選。
        var updated = await tables.UpdateAsync(table.Id, new(null, table.Version, SummaryFieldIds: [ids[2], ids[1]]));
        Assert.Equal([ids[2], ids[1]], updated.SummaryFieldIds);
        Assert.Equal([ids[2], ids[1]], (await tables.GetAsync(table.Id))!.SummaryFieldIds);

        // 最多 8 個、不重複、必須是這張表啟用中的欄位。
        await Assert.ThrowsAsync<RequestValidationException>(() => tables.UpdateAsync(table.Id, new(null, updated.Version, SummaryFieldIds: ids[1..])));
        Assert.Equal(8, (await tables.UpdateAsync(table.Id, new(null, updated.Version, SummaryFieldIds: ids[1..9]))).SummaryFieldIds!.Count);
        updated = (await tables.GetAsync(table.Id))!;
        await Assert.ThrowsAsync<RequestValidationException>(() => tables.UpdateAsync(table.Id, new(null, updated.Version, SummaryFieldIds: [ids[1], ids[1]])));
        await Assert.ThrowsAsync<RequestValidationException>(() => tables.UpdateAsync(table.Id, new(null, updated.Version, SummaryFieldIds: [Guid.NewGuid()])));
        var cleared = await tables.UpdateAsync(table.Id, new(null, updated.Version, SummaryFieldIds: []));
        Assert.Empty(cleared.SummaryFieldIds!);
    }
}
