using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using TableMint.Infrastructure.Persistence;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>表單設計器第一批：條件顯示、群組與預設值的保存規則，以及它們對實際寫入的影響。</summary>
public sealed class FormDesignerTests
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION") ??
        "Host=localhost;Database=tablemint_test;Username=hui";

    // 2026-11-06 20:30 UTC 在台灣已是 11-07，用來確認「今天」依台灣時間。
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 20, 30, 0, TimeSpan.Zero);

    private readonly Guid KindId = Guid.NewGuid();
    private readonly Guid PartId = Guid.NewGuid();
    private readonly Guid CostId = Guid.NewGuid();
    private readonly Guid NoteId = Guid.NewGuid();
    private readonly Guid DateId = Guid.NewGuid();
    private readonly Guid QtyId = Guid.NewGuid();

    [Fact]
    public async Task Layout_with_conditions_groups_and_defaults_round_trips_and_keeps_version_rules()
    {
        var (tenantId, table) = await SeedAsync();
        await using var context = CreateContext();
        var management = Tables(context, tenantId);
        var layout = FullLayout();

        var updated = await management.UpdateFormLayoutAsync(table.Id, new(layout, table.Version));

        Assert.Equal(table.Version + 1, updated.Version);
        await Assert.ThrowsAsync<ConflictException>(() => management.UpdateFormLayoutAsync(table.Id, new(layout, table.Version)));
        await using var read = CreateContext();
        var saved = (await new PostgresTableRepository(read).GetAsync(tenantId, table.Id, default))!.FormLayout!;
        var heading = saved.Single(item => item.Title == "維修資訊");
        Assert.True(heading.Collapsed);
        Assert.Equal(new FormCondition(KindId, "equals", "repair"), heading.VisibleWhen);
        Assert.Equal("standard", saved.Single(item => item.FieldId == KindId).DefaultValue!.Value.GetString());
        Assert.True(saved.Single(item => item.FieldId == DateId).DefaultToday);
        Assert.Equal(new FormCondition(PartId, "filled"), saved.Single(item => item.FieldId == CostId).VisibleWhen);
        Assert.Equal(1, saved.Single(item => item.FieldId == QtyId).DefaultValue!.Value.GetInt32());
    }

    [Fact]
    public async Task Layout_rejects_invalid_conditions_and_defaults_without_saving()
    {
        var (tenantId, table) = await SeedAsync();
        await using var context = CreateContext();
        var management = Tables(context, tenantId);
        FormLayoutItem[][] invalid =
        [
            // 條件來源排在後面（含自己）
            [new(PartId, VisibleWhen: new(KindId, "equals", "repair")), new(KindId)],
            [new(KindId, VisibleWhen: new(KindId, "filled"))],
            // 未知運算、缺值、多餘值、選項不存在、數字格式錯
            [new(KindId), new(PartId, VisibleWhen: new(KindId, "contains", "re"))],
            [new(KindId), new(PartId, VisibleWhen: new(KindId, "equals", " "))],
            [new(KindId), new(PartId, VisibleWhen: new(KindId, "empty", "x"))],
            [new(KindId), new(PartId, VisibleWhen: new(KindId, "equals", "missing"))],
            [new(QtyId), new(PartId, VisibleWhen: new(QtyId, "equals", "abc"))],
            // 別張表的欄位當來源
            [new(KindId), new(PartId, VisibleWhen: new(Guid.NewGuid(), "filled"))],
            // 預設值：選項不存在、型別錯、今天只限日期、日期不能同時有固定值、標題不能有預設、欄位不能收合
            [new(KindId, DefaultValue: Json("\"missing\""))],
            [new(QtyId, DefaultValue: Json("\"abc\""))],
            [new(QtyId, DefaultValue: Json("1.5"))],
            [new(PartId, DefaultToday: true)],
            [new(DateId, DefaultToday: true, DefaultValue: Json("\"2026-01-01\""))],
            [new(null, 2, "群組", DefaultValue: Json("\"x\""))],
            [new(KindId, Collapsed: true)],
            [new(PartId, DefaultValue: Json("\"  \""))],
        ];

        foreach (var items in invalid)
        {
            var error = await Assert.ThrowsAsync<RequestValidationException>(
                () => management.UpdateFormLayoutAsync(table.Id, new(items, table.Version)));
            Assert.Equal("invalid_form_layout", error.Code);
        }

        var stored = await management.GetAsync(table.Id);
        Assert.Equal(table.Version, stored!.Version);
        Assert.Null(stored.FormLayout);
    }

    [Fact]
    public async Task Hidden_required_fields_are_skipped_but_visible_ones_are_enforced()
    {
        var (tenantId, table) = await SeedAsync();
        await using (var setup = CreateContext())
            await Tables(setup, tenantId).UpdateFormLayoutAsync(table.Id, new(FullLayout(), table.Version));

        await using var context = CreateContext();
        var records = Records(context, tenantId);

        // 一般保養：維修群組整組隱藏，必填的零件與費用都不需要。
        var standard = await records.CreateAsync(table.Id, new(Json("""{"kind":"standard"}""")));
        Assert.False(standard.Data.TryGetProperty("part", out _));

        // 維修：群組顯示，零件必填；零件有填之後費用也必填。
        var missingPart = await Assert.ThrowsAsync<RecordValidationException>(
            () => records.CreateAsync(table.Id, new(Json("""{"kind":"repair"}"""))));
        Assert.Contains(missingPart.Errors, error => error.FieldKey == "part" && error.Code == "required");
        Assert.DoesNotContain(missingPart.Errors, error => error.FieldKey == "cost");
        var missingCost = await Assert.ThrowsAsync<RecordValidationException>(
            () => records.CreateAsync(table.Id, new(Json("""{"kind":"repair","part":"馬達"}"""))));
        Assert.Contains(missingCost.Errors, error => error.FieldKey == "cost" && error.Code == "required");
        var repair = await records.CreateAsync(table.Id, new(Json("""{"kind":"repair","part":"馬達","cost":500}""")));

        // 改回一般保養：隱藏欄位的既有值保留，不被清空；必填也不再檢查。
        var switched = await records.UpdateAsync(table.Id, repair.Id, new(Json("""{"kind":"standard","part":null}"""), repair.Version));
        Assert.Equal(JsonValueKind.Null, switched.Data.GetProperty("part").ValueKind);
        Assert.Equal(500, switched.Data.GetProperty("cost").GetInt32());

        // 隱藏欄位仍要通過型別等其他驗證。
        var badType = await Assert.ThrowsAsync<RecordValidationException>(
            () => records.CreateAsync(table.Id, new(Json("""{"kind":"standard","cost":"abc"}"""))));
        Assert.Contains(badType.Errors, error => error.FieldKey == "cost" && error.Code == "invalid_type");

        // 批次（格線貼上）走同一規則：第二列缺零件整批拒絕。
        var batch = await Assert.ThrowsAsync<BatchValidationException>(() => records.BatchAsync(table.Id, new(
        [
            new BatchRecordOperation(null, null, Json("""{"kind":"standard"}""")),
            new BatchRecordOperation(null, null, Json("""{"kind":"repair"}""")),
        ])));
        Assert.Equal(1, Assert.Single(batch.Rows).Index);
    }

    [Fact]
    public async Task Defaults_fill_only_missing_keys_on_create_for_single_and_batch_writes()
    {
        var (tenantId, table) = await SeedAsync();
        await using (var setup = CreateContext())
            await Tables(setup, tenantId).UpdateFormLayoutAsync(table.Id, new(FullLayout(), table.Version));

        await using var context = CreateContext();
        var records = Records(context, tenantId);

        var created = await records.CreateAsync(table.Id, new(Json("""{"note":"x"}""")));
        Assert.Equal("standard", created.Data.GetProperty("kind").GetString());
        Assert.Equal("2026-11-07", created.Data.GetProperty("visit").GetString());
        Assert.Equal(1, created.Data.GetProperty("qty").GetInt32());

        // 刻意送 null 代表清空，不套用預設；有送值就用送的值。
        var cleared = await records.CreateAsync(table.Id, new(Json("""{"qty":null,"kind":"repair","part":"p","cost":1}""")));
        Assert.Equal(JsonValueKind.Null, cleared.Data.GetProperty("qty").ValueKind);
        Assert.Equal("repair", cleared.Data.GetProperty("kind").GetString());

        // 批次：新增列補預設，修改既有資料不補。
        var result = await records.BatchAsync(table.Id, new(
        [
            new BatchRecordOperation(null, null, Json("""{"note":"新列"}""")),
            new BatchRecordOperation(cleared.Id, cleared.Version, Json("""{"note":"改"}""")),
        ]));
        Assert.Equal(1, result.Items[0].Data.GetProperty("qty").GetInt32());
        Assert.Equal(JsonValueKind.Null, result.Items[1].Data.GetProperty("qty").ValueKind);
    }

    [Fact]
    public async Task Stale_default_is_skipped_instead_of_blocking_new_records()
    {
        var (tenantId, table) = await SeedAsync();
        await using (var setup = CreateContext())
        {
            // 模擬欄位規則改過：保存的預設值已不是合法選項。
            var stored = (await new PostgresTableRepository(setup).GetAsync(tenantId, table.Id, default))!;
            stored.SetFormLayout([new(KindId, DefaultValue: Json("\"retired\"")), new(QtyId, DefaultValue: Json("2"))], Now);
            await new PostgresTableRepository(setup).UpdateAsync(stored, default);
        }

        await using var context = CreateContext();
        var created = await Records(context, tenantId).CreateAsync(table.Id, new(Json("""{"part":"p","cost":1}""")));
        Assert.False(created.Data.TryGetProperty("kind", out _));
        Assert.Equal(2, created.Data.GetProperty("qty").GetInt32());
    }

    private FormLayoutItem[] FullLayout() =>
    [
        new(KindId, DefaultValue: Json("\"standard\"")),
        new(DateId, DefaultToday: true),
        new(QtyId, DefaultValue: Json("1")),
        new(null, 2, "維修資訊", VisibleWhen: new(KindId, "equals", "repair"), Collapsed: true),
        new(PartId),
        new(CostId, VisibleWhen: new(PartId, "filled")),
        new(null, 2, "其他"),
        new(NoteId, 2),
    ];

    private async Task<(Guid TenantId, Table Table)> SeedAsync()
    {
        var tenantId = Guid.NewGuid();
        var table = Table.Create(Guid.NewGuid(), tenantId, "表單設計測試", Now);
        table.AddField(FieldDefinition.CreateSingleSelect(KindId, "kind", "類型", required: false,
            [new("standard", "一般保養", true), new("repair", "維修", true), new("retired", "停用", false)], position: 0), Now);
        table.AddField(FieldDefinition.CreateText(PartId, "part", "零件", required: true, position: 1), Now);
        table.AddField(FieldDefinition.CreateNumber(CostId, "cost", "費用", required: true, NumberMode.Integer, position: 2), Now);
        table.AddField(FieldDefinition.CreateText(NoteId, "note", "備註", required: false, position: 3), Now);
        table.AddField(FieldDefinition.CreateDate(DateId, "visit", "到場日", required: false, position: 4), Now);
        table.AddField(FieldDefinition.CreateNumber(QtyId, "qty", "數量", required: false, NumberMode.Integer, position: 5), Now);

        await using var context = CreateContext();
        await context.Database.MigrateAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO workspaces ("Id", "Name", "CreatedAt")
            VALUES ({tenantId}, {"表單設計測試"}, {Now})
            ON CONFLICT ("Id") DO NOTHING;
            """);
        await new PostgresTableRepository(context).AddAsync(table, default);
        return (tenantId, table);
    }

    private static TableManagement Tables(AppDbContext context, Guid tenantId) =>
        new(new PostgresTableRepository(context), new PostgresRecordRepository(context),
            new FixedTenant(tenantId), new FixedClock(), new EfUnitOfWork(context));

    private static RecordManagement Records(AppDbContext context, Guid tenantId) =>
        new(new PostgresRecordRepository(context), new PostgresTableRepository(context),
            new FixedTenant(tenantId), new FixedClock(), new DynamicValidator(), new EfUnitOfWork(context));

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    private sealed class FixedTenant(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }
}
