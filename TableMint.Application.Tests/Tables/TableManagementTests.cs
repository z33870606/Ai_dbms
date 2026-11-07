using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Application.Validation;
using TableMint.Domain.Tables;
using DomainRecord = TableMint.Domain.Tables.Record;

namespace TableMint.Application.Tests.Tables;

public sealed class TableManagementTests
{
    [Fact]
    public async Task Link_fields_remember_whether_they_are_details_and_can_switch_later()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var orders = await management.CreateAsync(new CreateTableRequest("訂單"));
        var lines = await management.CreateAsync(new CreateTableRequest(
            "訂單明細",
            [
                AddFieldRequest.Link("order", "所屬訂單", false, 1, orders.Id, isDetail: true),
                AddFieldRequest.Text("item", "品項", false, 1),
            ]));
        var link = lines.Fields.Single(field => field.FieldKey == "order");
        Assert.True(link.IsDetail);
        Assert.False(lines.Fields.Single(field => field.FieldKey == "item").IsDetail);

        var switched = await management.UpdateFieldAsync(
            lines.Id, link.Id, new UpdateFieldRequest(null, lines.Version, IsDetail: false));
        Assert.False(switched.Fields.Single(field => field.Id == link.Id).IsDetail);
        Assert.Equal(lines.Version + 1, switched.Version);
        Assert.Equal(lines.SchemaVersion, switched.SchemaVersion);

        var stale = await Assert.ThrowsAsync<ConflictException>(() => management.UpdateFieldAsync(
            lines.Id, link.Id, new UpdateFieldRequest(null, lines.Version, IsDetail: true)));
        Assert.Equal("table_version_conflict", stale.Code);
    }

    [Fact]
    public async Task Only_link_fields_can_be_marked_as_details()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest(
            "客戶", [AddFieldRequest.Text("name", "姓名", false, 1)]));

        var onCreate = await Assert.ThrowsAsync<RequestValidationException>(() => management.AddFieldAsync(
            table.Id, AddFieldRequest.Text("phone", "電話", false, table.Version).WithDetail(true)));
        Assert.Equal("detail_requires_link", onCreate.Code);

        var name = table.Fields.Single();
        var onUpdate = await Assert.ThrowsAsync<RequestValidationException>(() => management.UpdateFieldAsync(
            table.Id, name.Id, new UpdateFieldRequest(null, table.Version, IsDetail: true)));
        Assert.Equal("detail_requires_link", onUpdate.Code);
    }

    [Fact]
    public async Task Created_table_can_be_retrieved_for_the_current_tenant()
    {
        var tenantId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 9, 17, 1, 2, 3, TimeSpan.Zero);
        var tables = new InMemoryTableRepository();
        var management = new TableManagement(
            tables,
            new FixedTenantContext(tenantId),
            new FixedClock(now));

        var created = await management.CreateAsync(
            new CreateTableRequest("專案追蹤"));
        var retrieved = await management.GetAsync(created.Id);

        Assert.NotNull(retrieved);
        Assert.Equal(tenantId, retrieved.TenantId);
        Assert.Equal("專案追蹤", retrieved.Name);
        Assert.Equal(1, retrieved.SchemaVersion);
        Assert.Equal(1, retrieved.Version);
        Assert.Equal(now, retrieved.CreatedAt);
    }

    [Fact]
    public async Task Table_name_cannot_be_blank()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));

        var error = await Assert.ThrowsAsync<RequestValidationException>(
            () => management.CreateAsync(new CreateTableRequest("   ")));

        Assert.Equal("table_name_required", error.Code);
    }

    [Theory]
    [InlineData("1st_column")]
    [InlineData("客戶")]
    [InlineData("due-date")]
    [InlineData("due date")]
    public async Task Field_key_must_start_with_a_letter_and_use_only_letters_digits_or_underscores(
        string fieldKey)
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案"));

        var error = await Assert.ThrowsAsync<RequestValidationException>(
            () => management.AddFieldAsync(
                table.Id,
                AddFieldRequest.Text(fieldKey, "欄位", false, expectedVersion: 1)));

        Assert.Equal("invalid_field_key", error.Code);
    }

    [Fact]
    public async Task Text_maximum_length_cannot_exceed_the_platform_limit()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案"));

        var error = await Assert.ThrowsAsync<RequestValidationException>(
            () => management.AddFieldAsync(
                table.Id,
                AddFieldRequest.Text(
                    "note",
                    "備註",
                    false,
                    expectedVersion: 1,
                    maxLength: DynamicValidator.TextMaxLengthLimit + 1)));

        Assert.Equal("invalid_field_rules", error.Code);
    }

    [Fact]
    public async Task Record_larger_than_the_size_limit_is_rejected_on_create_and_patch()
    {
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(Guid.NewGuid());
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records, tables, tenant, clock, new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("專案"));
        // 每個欄位 10,000 個中文字約 30 KB，9 個欄位合計超過 256 KB。
        for (var index = 0; index < 9; index++)
        {
            table = await tableManagement.AddFieldAsync(
                table.Id,
                AddFieldRequest.Text($"note_{index}", $"備註 {index}", false, table.Version));
        }

        var longText = new string('字', DynamicValidator.TextMaxLengthLimit);
        var oversized = JsonSerializer.SerializeToElement(
            Enumerable.Range(0, 9).ToDictionary(index => $"note_{index}", _ => longText));
        var createError = await Assert.ThrowsAsync<RequestValidationException>(
            () => recordManagement.CreateAsync(table.Id, new CreateRecordRequest(oversized)));
        Assert.Equal("record_too_large", createError.Code);

        var almostFull = JsonSerializer.SerializeToElement(
            Enumerable.Range(0, 8).ToDictionary(index => $"note_{index}", _ => longText));
        var record = await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(almostFull));
        var patch = JsonSerializer.SerializeToElement(new Dictionary<string, string>
        {
            ["note_8"] = longText,
        });
        var patchError = await Assert.ThrowsAsync<RequestValidationException>(
            () => recordManagement.UpdateAsync(
                table.Id,
                record.Id,
                new UpdateRecordRequest(patch, record.Version)));
        Assert.Equal("record_too_large", patchError.Code);
    }

    [Fact]
    public async Task Schema_change_scan_reaches_records_beyond_the_first_batch()
    {
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(Guid.NewGuid());
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records, tables, tenant, clock, new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("代碼"));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("code", "代碼", false, expectedVersion: 1));
        var shortCode = JsonSerializer.SerializeToElement(new { code = "ok" });
        // 超過兩批，且唯一不符合新規則的 Record 放在最後一批。
        for (var index = 0; index < TableManagement.ScanBatchSize * 2; index++)
        {
            await recordManagement.CreateAsync(table.Id, new CreateRecordRequest(shortCode));
        }

        await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(JsonSerializer.SerializeToElement(new { code = "too-long" })));

        var error = await Assert.ThrowsAsync<SchemaChangeRejectedException>(
            () => tableManagement.UpdateFieldAsync(
                table.Id,
                Assert.Single(table.Fields).Id,
                new UpdateFieldRequest(Label: null, ExpectedVersion: table.Version, MaxLength: 3)));

        Assert.Equal(1, error.AffectedRecordCount);
    }

    [Fact]
    public async Task Required_field_backfill_reaches_records_beyond_the_first_batch()
    {
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(Guid.NewGuid());
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records, tables, tenant, clock, new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("專案"));
        var empty = JsonSerializer.SerializeToElement(new { });
        var count = TableManagement.ScanBatchSize + 1;
        for (var index = 0; index < count; index++)
        {
            await recordManagement.CreateAsync(table.Id, new CreateRecordRequest(empty));
        }

        await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text(
                "name",
                "名稱",
                required: true,
                expectedVersion: 1,
                defaultValue: JsonSerializer.SerializeToElement("未命名")));

        var withDefault = await recordManagement.ListAsync(
            table.Id,
            new RecordListRequest(PageSize: 1, FilterField: "name", FilterValue: "未命名"));
        Assert.Equal(count, withDefault.TotalCount);
    }

    [Fact]
    public async Task Required_link_field_default_must_reference_an_existing_record()
    {
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(Guid.NewGuid());
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records, tables, tenant, clock, new DynamicValidator());
        var customers = await tableManagement.CreateAsync(new CreateTableRequest("客戶"));
        var orders = await tableManagement.CreateAsync(new CreateTableRequest("訂單"));
        await recordManagement.CreateAsync(
            orders.Id,
            new CreateRecordRequest(JsonSerializer.SerializeToElement(new { })));

        var error = await Assert.ThrowsAsync<RequestValidationException>(
            () => tableManagement.AddFieldAsync(
                orders.Id,
                AddFieldRequest.Link(
                    "customer",
                    "客戶",
                    required: true,
                    expectedVersion: 1,
                    customers.Id,
                    JsonSerializer.SerializeToElement(Guid.NewGuid().ToString()))));

        Assert.Equal("invalid_default_value", error.Code);
    }

    [Fact]
    public async Task Tables_are_listed_only_for_the_current_tenant()
    {
        var currentTenant = Guid.NewGuid();
        var otherTenant = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var current = new TableManagement(tables, new FixedTenantContext(currentTenant), clock);
        var other = new TableManagement(tables, new FixedTenantContext(otherTenant), clock);
        await current.CreateAsync(new CreateTableRequest("專案追蹤"));
        await other.CreateAsync(new CreateTableRequest("其他租戶"));

        var result = await current.ListAsync();

        var table = Assert.Single(result);
        Assert.Equal("專案追蹤", table.Name);
        Assert.Equal(currentTenant, table.TenantId);
    }

    [Fact]
    public async Task Table_can_be_renamed_with_its_current_version()
    {
        var now = new DateTimeOffset(2026, 9, 17, 5, 0, 0, TimeSpan.Zero);
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(now));
        var table = await management.CreateAsync(new CreateTableRequest("舊名稱"));

        var renamed = await management.UpdateAsync(
            table.Id,
            new UpdateTableRequest("新名稱", ExpectedVersion: 1));

        Assert.Equal("新名稱", renamed.Name);
        Assert.Equal(2, renamed.Version);
        Assert.Equal(1, renamed.SchemaVersion);
        Assert.Equal(now, renamed.UpdatedAt);
    }

    [Fact]
    public async Task Deleted_table_is_hidden_from_reads_and_lists()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案追蹤"));

        await management.DeleteAsync(table.Id, expectedVersion: 1);

        Assert.Null(await management.GetAsync(table.Id));
        Assert.Empty(await management.ListAsync());
    }

    [Fact]
    public async Task Adding_a_text_field_updates_the_table_schema()
    {
        var now = new DateTimeOffset(2026, 9, 17, 2, 0, 0, TimeSpan.Zero);
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(now));
        var table = await management.CreateAsync(new CreateTableRequest("專案追蹤"));

        var updated = await management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text(
                fieldKey: "project_name",
                label: "專案名稱",
                required: true,
                expectedVersion: 1,
                minLength: 2,
                maxLength: 100));

        Assert.Equal(2, updated.SchemaVersion);
        Assert.Equal(2, updated.Version);
        var field = Assert.Single(updated.Fields);
        Assert.Equal("project_name", field.FieldKey);
        Assert.Equal(FieldType.Text, field.Type);
        Assert.Equal(0, field.Position);
        Assert.True(field.IsActive);
        Assert.Equal(2, field.MinLength);
        Assert.Equal(100, field.MaxLength);
    }

    [Fact]
    public async Task Adding_a_field_with_a_stale_table_version_is_rejected()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案追蹤"));

        var error = await Assert.ThrowsAsync<ConflictException>(
            () => management.AddFieldAsync(
                table.Id,
                AddFieldRequest.Text(
                    fieldKey: "project_name",
                    label: "專案名稱",
                    required: true,
                    expectedVersion: 0)));

        Assert.Equal("table_version_conflict", error.Code);
        Assert.Empty((await management.GetAsync(table.Id))!.Fields);
    }

    [Fact]
    public async Task Required_field_with_a_default_value_backfills_existing_records()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records, tables, tenant, clock, new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("專案"));
        using var emptyData = JsonDocument.Parse("{}");
        var record = await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(emptyData.RootElement));
        using var defaultValue = JsonDocument.Parse("\"未命名\"");

        var updatedTable = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text(
                "name",
                "名稱",
                required: true,
                expectedVersion: 1,
                defaultValue: defaultValue.RootElement));
        var updatedRecord = await recordManagement.GetAsync(table.Id, record.Id);

        Assert.Equal(2, updatedTable.SchemaVersion);
        Assert.NotNull(updatedRecord);
        Assert.Equal("未命名", updatedRecord.Data.GetProperty("name").GetString());
        Assert.Equal(2, updatedRecord.SchemaVersion);
        Assert.Equal(2, updatedRecord.Version);
    }

    [Fact]
    public async Task Field_key_must_be_unique_within_a_table()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案追蹤"));
        await management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text(
                "project_name",
                "專案名稱",
                required: true,
                expectedVersion: 1));

        var error = await Assert.ThrowsAsync<RequestValidationException>(
            () => management.AddFieldAsync(
                table.Id,
                AddFieldRequest.Text(
                    "project_name",
                    "另一個名稱",
                    required: false,
                    expectedVersion: 2)));

        Assert.Equal("duplicate_field_key", error.Code);
        Assert.Single((await management.GetAsync(table.Id))!.Fields);
    }

    [Fact]
    public async Task Field_rules_reject_an_inverted_range()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案"));

        var error = await Assert.ThrowsAsync<RequestValidationException>(() =>
            management.AddFieldAsync(
                table.Id,
                AddFieldRequest.Text(
                    "code",
                    "代碼",
                    false,
                    expectedVersion: 1,
                    minLength: 10,
                    maxLength: 2)));

        Assert.Equal("invalid_field_rules", error.Code);
    }

    [Fact]
    public async Task Updating_one_end_of_a_field_range_cannot_invert_the_existing_range()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest(
            "專案",
            [AddFieldRequest.Number(
                "budget", "預算", false, expectedVersion: 1,
                NumberMode.Decimal, min: 0, max: 100)]));
        var field = Assert.Single(table.Fields);

        var error = await Assert.ThrowsAsync<RequestValidationException>(() =>
            management.UpdateFieldAsync(
                table.Id,
                field.Id,
                new UpdateFieldRequest(null, table.Version, Min: 200)));

        Assert.Equal("invalid_field_rules", error.Code);
    }

    [Fact]
    public async Task Field_label_can_change_without_changing_its_key_or_schema_version()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案追蹤"));
        table = await management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("project_name", "專案名稱", true, expectedVersion: 1));
        var fieldId = Assert.Single(table.Fields).Id;

        var updated = await management.UpdateFieldAsync(
            table.Id,
            fieldId,
            new UpdateFieldRequest("計畫名稱", ExpectedVersion: 2));

        var field = Assert.Single(updated.Fields);
        Assert.Equal("project_name", field.FieldKey);
        Assert.Equal("計畫名稱", field.Label);
        Assert.Equal(2, updated.SchemaVersion);
        Assert.Equal(3, updated.Version);
    }

    [Fact]
    public async Task Field_can_be_deactivated_and_advances_the_schema_version()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案追蹤"));
        table = await management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("legacy_code", "舊代碼", false, expectedVersion: 1));
        var fieldId = Assert.Single(table.Fields).Id;

        var updated = await management.UpdateFieldAsync(
            table.Id,
            fieldId,
            new UpdateFieldRequest(Label: null, ExpectedVersion: 2, IsActive: false));

        Assert.False(Assert.Single(updated.Fields).IsActive);
        Assert.Equal(3, updated.SchemaVersion);
        Assert.Equal(3, updated.Version);
    }

    [Fact]
    public async Task Tightening_a_text_rule_is_rejected_when_existing_records_would_be_invalid()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records,
            tables,
            tenant,
            clock,
            new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("專案追蹤"));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("name", "名稱", true, expectedVersion: 1));
        using var data = JsonDocument.Parse("""{"name":"TableMint"}""");
        await recordManagement.CreateAsync(table.Id, new CreateRecordRequest(data.RootElement));
        var fieldId = Assert.Single(table.Fields).Id;

        var error = await Assert.ThrowsAsync<SchemaChangeRejectedException>(
            () => tableManagement.UpdateFieldAsync(
                table.Id,
                fieldId,
                new UpdateFieldRequest(
                    Label: null,
                    ExpectedVersion: 2,
                    MaxLength: 3)));

        Assert.Equal(1, error.AffectedRecordCount);
        Assert.Equal(2, (await tableManagement.GetAsync(table.Id))!.SchemaVersion);
    }

    [Fact]
    public async Task Used_select_option_can_be_deactivated_without_breaking_existing_record_updates()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records, tables, tenant, clock, new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("案件"));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.SingleSelect(
                "status",
                "狀態",
                true,
                expectedVersion: 1,
                [new SelectOption("open", "開啟", true)]));
        using var data = JsonDocument.Parse("""{"status":"open"}""");
        var record = await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(data.RootElement));
        var fieldId = Assert.Single(table.Fields).Id;

        var updatedTable = await tableManagement.UpdateFieldAsync(
            table.Id,
            fieldId,
            new UpdateFieldRequest(
                Label: null,
                ExpectedVersion: 2,
                Options: [new SelectOption("open", "開啟", false)]));
        using var emptyPatch = JsonDocument.Parse("{}");
        var updatedRecord = await recordManagement.UpdateAsync(
            table.Id,
            record.Id,
            new UpdateRecordRequest(emptyPatch.RootElement, ExpectedVersion: 1));

        Assert.False(Assert.Single(updatedTable.Fields).Options.Single().IsActive);
        Assert.Equal("open", updatedRecord.Data.GetProperty("status").GetString());
        await Assert.ThrowsAsync<RecordValidationException>(() =>
            recordManagement.CreateAsync(
                table.Id,
                new CreateRecordRequest(data.RootElement)));
    }

    [Fact]
    public async Task Optional_field_cannot_become_required_when_existing_record_has_no_value()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records, tables, tenant, clock, new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("客戶"));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("email", "信箱", false, expectedVersion: 1));
        using var data = JsonDocument.Parse("{}");
        await recordManagement.CreateAsync(table.Id, new CreateRecordRequest(data.RootElement));
        var fieldId = Assert.Single(table.Fields).Id;

        var error = await Assert.ThrowsAsync<SchemaChangeRejectedException>(() =>
            tableManagement.UpdateFieldAsync(
                table.Id,
                fieldId,
                new UpdateFieldRequest(
                    Label: null,
                    ExpectedVersion: 2,
                    Required: true)));

        Assert.Equal(1, error.AffectedRecordCount);
        Assert.False(Assert.Single((await tableManagement.GetAsync(table.Id))!.Fields).Required);
    }

    [Fact]
    public async Task Fields_can_be_reordered_by_providing_the_complete_id_order()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案追蹤"));
        table = await management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("name", "名稱", true, expectedVersion: 1));
        table = await management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Date("due_date", "到期日", false, expectedVersion: 2));
        var nameId = table.Fields.Single(field => field.FieldKey == "name").Id;
        var dueDateId = table.Fields.Single(field => field.FieldKey == "due_date").Id;

        var reordered = await management.ReorderFieldsAsync(
            table.Id,
            new ReorderFieldsRequest([dueDateId, nameId], ExpectedVersion: 3));

        Assert.Equal(["due_date", "name"], reordered.Fields.Select(field => field.FieldKey));
        Assert.Equal([0, 1], reordered.Fields.Select(field => field.Position));
        Assert.Equal(3, reordered.SchemaVersion);
        Assert.Equal(4, reordered.Version);
    }

    [Fact]
    public async Task Field_reorder_rejects_an_incomplete_id_order()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("專案追蹤"));
        table = await management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("name", "名稱", true, expectedVersion: 1));

        var error = await Assert.ThrowsAsync<RequestValidationException>(
            () => management.ReorderFieldsAsync(
                table.Id,
                new ReorderFieldsRequest([], ExpectedVersion: 2)));

        Assert.Equal("field_order_must_be_complete", error.Code);
    }

    [Fact]
    public async Task Deleting_a_field_removes_its_values_and_keeps_the_other_columns()
    {
        var tenantId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 10, 12, 9, 0, 0, TimeSpan.Zero);
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(now);
        var tableManagement = new TableManagement(tables, records, tenant, clock);
        var recordManagement = new RecordManagement(
            records,
            tables,
            tenant,
            clock,
            new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("客戶名單"));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("name", "姓名", true, expectedVersion: 1));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Number("age", "年齡", false, expectedVersion: 2, NumberMode.Integer));
        var ageId = table.Fields.Single(field => field.FieldKey == "age").Id;
        using var document = JsonDocument.Parse("""{"name":"溫立誠","age":20}""");
        var created = await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(document.RootElement));

        var updated = await tableManagement.DeleteFieldAsync(table.Id, ageId, expectedVersion: 3);

        Assert.Equal(["name"], updated.Fields.Select(field => field.FieldKey));
        Assert.Equal([0], updated.Fields.Select(field => field.Position));
        Assert.Equal(4, updated.SchemaVersion);
        Assert.Equal(4, updated.Version);
        var stored = await recordManagement.GetAsync(table.Id, created.Id);
        Assert.False(stored!.Data.TryGetProperty("age", out _));
        Assert.Equal("溫立誠", stored.Data.GetProperty("name").GetString());
        Assert.Equal(2, stored.Version);

        using var renamed = JsonDocument.Parse("""{"name":"溫小誠"}""");
        var edited = await recordManagement.UpdateAsync(
            table.Id,
            created.Id,
            new UpdateRecordRequest(renamed.RootElement, ExpectedVersion: stored.Version));
        Assert.Equal("溫小誠", edited.Data.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Deleting_a_missing_field_is_rejected()
    {
        var management = new TableManagement(
            new InMemoryTableRepository(),
            new FixedTenantContext(Guid.NewGuid()),
            new FixedClock(DateTimeOffset.UtcNow));
        var table = await management.CreateAsync(new CreateTableRequest("客戶名單"));
        table = await management.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("name", "姓名", true, expectedVersion: 1));

        var error = await Assert.ThrowsAsync<NotFoundException>(() =>
            management.DeleteFieldAsync(table.Id, Guid.NewGuid(), expectedVersion: 2));

        Assert.Equal("field_not_found", error.Code);
        Assert.Equal(["name"], (await management.GetAsync(table.Id))!.Fields.Select(field => field.FieldKey));
    }

    [Fact]
    public async Task Valid_record_can_be_created_and_retrieved_from_its_table()
    {
        var tenantId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 9, 17, 3, 0, 0, TimeSpan.Zero);
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(now);
        var tableManagement = new TableManagement(tables, tenant, clock);
        var recordManagement = new RecordManagement(
            records,
            tables,
            tenant,
            clock,
            new DynamicValidator());
        var table = await tableManagement.CreateAsync(
            new CreateTableRequest("專案追蹤"));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text(
                "project_name",
                "專案名稱",
                required: true,
                expectedVersion: 1));
        using var document = JsonDocument.Parse(
            """{"project_name":"TableMint"}""");

        var created = await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(document.RootElement));
        var retrieved = await recordManagement.GetAsync(table.Id, created.Id);

        Assert.NotNull(retrieved);
        Assert.Equal(tenantId, retrieved.TenantId);
        Assert.Equal(table.Id, retrieved.TableId);
        Assert.Equal(table.SchemaVersion, retrieved.SchemaVersion);
        Assert.Equal(1, retrieved.Version);
        Assert.Equal(now, retrieved.CreatedAt);
        Assert.Equal(
            "TableMint",
            retrieved.Data.GetProperty("project_name").GetString());
    }

    [Fact]
    public async Task Record_cannot_be_read_or_listed_from_another_tenant_context()
    {
        var ownerId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var owner = new FixedTenantContext(ownerId);
        var ownerTables = new TableManagement(tables, owner, clock);
        var ownerRecords = new RecordManagement(
            records, tables, owner, clock, new DynamicValidator());
        var table = await ownerTables.CreateAsync(new CreateTableRequest("私人資料"));
        using var data = JsonDocument.Parse("{}");
        var record = await ownerRecords.CreateAsync(
            table.Id,
            new CreateRecordRequest(data.RootElement));
        var outsiderRecords = new RecordManagement(
            records,
            tables,
            new FixedTenantContext(Guid.NewGuid()),
            clock,
            new DynamicValidator());

        Assert.Null(await outsiderRecords.GetAsync(table.Id, record.Id));
        var error = await Assert.ThrowsAsync<NotFoundException>(() =>
            outsiderRecords.ListAsync(table.Id, new RecordListRequest()));
        Assert.Equal("table_not_found", error.Code);
    }

    [Fact]
    public async Task Record_patch_merges_with_existing_data_before_validation()
    {
        var tenantId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 9, 17, 4, 0, 0, TimeSpan.Zero);
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(now);
        var tableManagement = new TableManagement(tables, tenant, clock);
        var recordManagement = new RecordManagement(
            records,
            tables,
            tenant,
            clock,
            new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("專案追蹤"));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("code", "代碼", true, expectedVersion: 1));
        table = await tableManagement.AddFieldAsync(
            table.Id,
            AddFieldRequest.Text("name", "名稱", true, expectedVersion: 2));
        using var original = JsonDocument.Parse("""{"code":"RL","name":"舊名稱"}""");
        var record = await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(original.RootElement));
        using var patch = JsonDocument.Parse("""{"name":"新名稱"}""");

        var updated = await recordManagement.UpdateAsync(
            table.Id,
            record.Id,
            new UpdateRecordRequest(patch.RootElement, ExpectedVersion: 1));

        Assert.Equal(2, updated.Version);
        Assert.Equal("RL", updated.Data.GetProperty("code").GetString());
        Assert.Equal("新名稱", updated.Data.GetProperty("name").GetString());
        Assert.Equal(now, updated.UpdatedAt);
    }

    [Fact]
    public async Task Record_patch_rejects_non_object_data_as_validation_error()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, tenant, clock);
        var recordManagement = new RecordManagement(
            records, tables, tenant, clock, new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("專案"));
        using var original = JsonDocument.Parse("{}");
        var record = await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(original.RootElement));
        using var invalidPatch = JsonDocument.Parse("[]");

        var error = await Assert.ThrowsAsync<RecordValidationException>(() =>
            recordManagement.UpdateAsync(
                table.Id,
                record.Id,
                new UpdateRecordRequest(invalidPatch.RootElement, record.Version)));

        Assert.Equal("invalid_record_data", Assert.Single(error.Errors).Code);
    }

    [Fact]
    public async Task Deleted_record_is_hidden_from_normal_reads()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var records = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var tableManagement = new TableManagement(tables, tenant, clock);
        var recordManagement = new RecordManagement(
            records,
            tables,
            tenant,
            clock,
            new DynamicValidator());
        var table = await tableManagement.CreateAsync(new CreateTableRequest("專案追蹤"));
        using var document = JsonDocument.Parse("{}");
        var record = await recordManagement.CreateAsync(
            table.Id,
            new CreateRecordRequest(document.RootElement));

        await recordManagement.DeleteAsync(
            table.Id,
            record.Id,
            expectedVersion: 1);

        Assert.Null(await recordManagement.GetAsync(table.Id, record.Id));
    }

    [Fact]
    public async Task Lookup_reads_the_linked_record_and_is_not_stored()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var recordRepository = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 14, 0, 0, 0, TimeSpan.Zero));
        var tableManagement = new TableManagement(tables, recordRepository, tenant, clock);
        var recordManagement = new RecordManagement(
            recordRepository,
            tables,
            tenant,
            clock,
            new DynamicValidator());

        var customers = await tableManagement.CreateAsync(new CreateTableRequest(
            "客戶",
            [
                AddFieldRequest.Text("address", "地址", true, 1),
                AddFieldRequest.SingleSelect(
                    "city",
                    "城市",
                    true,
                    1,
                    [new SelectOption("tpe", "台北", true)]),
            ]));
        var address = customers.Fields.Single(field => field.FieldKey == "address");
        var city = customers.Fields.Single(field => field.FieldKey == "city");

        var orders = await tableManagement.CreateAsync(new CreateTableRequest("訂單"));
        orders = await tableManagement.AddFieldAsync(
            orders.Id,
            AddFieldRequest.Link("customer", "客戶", false, orders.Version, customers.Id));
        var customerField = orders.Fields.Single(field => field.FieldKey == "customer");
        orders = await tableManagement.AddFieldAsync(
            orders.Id,
            AddFieldRequest.Lookup(
                "customer_address",
                "地址",
                false,
                orders.Version,
                customerField.Id,
                address.Id));
        orders = await tableManagement.AddFieldAsync(
            orders.Id,
            AddFieldRequest.Lookup(
                "customer_city",
                "城市",
                false,
                orders.Version,
                customerField.Id,
                city.Id));

        using var customerJson = JsonDocument.Parse("""{"address":"台北市中山區","city":"tpe"}""");
        var customer = await recordManagement.CreateAsync(
            customers.Id,
            new CreateRecordRequest(customerJson.RootElement));
        using var orderJson = JsonDocument.Parse(
            $$"""{"customer":"{{customer.Id}}"}""");
        var order = await recordManagement.CreateAsync(
            orders.Id,
            new CreateRecordRequest(orderJson.RootElement));

        Assert.False(order.Data.TryGetProperty("customer_address", out _));
        Assert.Equal("台北市中山區", order.Lookups["customer_address"]);
        Assert.Equal("台北", order.Lookups["customer_city"]);

        using var moved = JsonDocument.Parse("""{"address":"新北市","city":"tpe"}""");
        await recordManagement.UpdateAsync(
            customers.Id,
            customer.Id,
            new UpdateRecordRequest(moved.RootElement, customer.Version));
        var reread = await recordManagement.GetAsync(orders.Id, order.Id);
        Assert.NotNull(reread);
        Assert.Equal(order.Version, reread.Version);
        Assert.Equal("新北市", reread.Lookups["customer_address"]);

        using var secondJson = JsonDocument.Parse("""{"address":"高雄市","city":"tpe"}""");
        var second = await recordManagement.CreateAsync(
            customers.Id,
            new CreateRecordRequest(secondJson.RootElement));
        using var relink = JsonDocument.Parse($$"""{"customer":"{{second.Id}}"}""");
        var relinked = await recordManagement.UpdateAsync(
            orders.Id,
            order.Id,
            new UpdateRecordRequest(relink.RootElement, reread.Version));
        Assert.Equal("高雄市", relinked.Lookups["customer_address"]);

        using var stored = JsonDocument.Parse(
            $$"""{"customer":"{{customer.Id}}","customer_address":"手改"}""");
        var rejected = await Assert.ThrowsAsync<RecordValidationException>(() =>
            recordManagement.CreateAsync(orders.Id, new CreateRecordRequest(stored.RootElement)));
        Assert.Contains(
            rejected.Errors,
            error => error.Code == "unknown_field" && error.FieldKey == "customer_address");

        var filter = await Assert.ThrowsAsync<RequestValidationException>(() =>
            recordManagement.ListAsync(
                orders.Id,
                new RecordListRequest(FilterField: "customer_address", FilterValue: "高雄市")));
        Assert.Equal("invalid_filter_field", filter.Code);

        customers = await tableManagement.UpdateFieldAsync(
            customers.Id,
            address.Id,
            new UpdateFieldRequest(null, customers.Version, IsActive: false));
        var hidden = await recordManagement.GetAsync(orders.Id, order.Id);
        Assert.Null(hidden!.Lookups["customer_address"]);
        Assert.Equal("台北", hidden.Lookups["customer_city"]);

        var blocked = await Assert.ThrowsAsync<ConflictException>(() =>
            tableManagement.DeleteFieldAsync(orders.Id, customerField.Id, orders.Version));
        Assert.Equal("lookup_source_in_use", blocked.Code);
        var deactivated = await Assert.ThrowsAsync<ConflictException>(() =>
            tableManagement.UpdateFieldAsync(
                orders.Id,
                customerField.Id,
                new UpdateFieldRequest(null, orders.Version, IsActive: false)));
        Assert.Equal("lookup_source_in_use", deactivated.Code);

        var projects = await tableManagement.CreateAsync(new CreateTableRequest("專案"));
        customers = await tableManagement.AddFieldAsync(
            customers.Id,
            AddFieldRequest.Link("project", "專案", false, customers.Version, projects.Id));
        var projectLink = customers.Fields.Single(field => field.FieldKey == "project");
        var notReadable = await Assert.ThrowsAsync<RequestValidationException>(() =>
            tableManagement.AddFieldAsync(
                orders.Id,
                AddFieldRequest.Lookup(
                    "customer_project",
                    "專案",
                    false,
                    orders.Version,
                    customerField.Id,
                    projectLink.Id)));
        Assert.Equal("invalid_lookup_field", notReadable.Code);
    }

    [Fact]
    public async Task AddFields_creates_a_link_and_its_lookups_in_one_request()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 15, 0, 0, 0, TimeSpan.Zero));
        var tableManagement = new TableManagement(tables, new InMemoryRecordRepository(), tenant, clock);

        var customers = await tableManagement.CreateAsync(new CreateTableRequest(
            "客戶",
            [
                AddFieldRequest.Text("phone", "電話", false, 1),
                AddFieldRequest.Text("address", "地址", false, 1),
            ]));
        var phone = customers.Fields.Single(field => field.FieldKey == "phone");
        var address = customers.Fields.Single(field => field.FieldKey == "address");
        var orders = await tableManagement.CreateAsync(new CreateTableRequest("訂單"));

        orders = await tableManagement.AddFieldsAsync(
            orders.Id,
            orders.Version,
            [
                new BatchFieldSpec(
                    AddFieldRequest.Link("customer", "客戶", false, orders.Version, customers.Id),
                    null),
                new BatchFieldSpec(
                    AddFieldRequest.Lookup("phone", "電話", false, orders.Version, null, phone.Id),
                    "customer"),
                new BatchFieldSpec(
                    AddFieldRequest.Lookup("address", "地址", false, orders.Version, null, address.Id),
                    "customer"),
            ]);

        var link = orders.Fields.Single(field => field.FieldKey == "customer");
        Assert.Equal(customers.Id, link.LinkedTableId);
        Assert.Equal(2, orders.Fields.Count(field => field.Type == FieldType.Lookup));
        Assert.All(
            orders.Fields.Where(field => field.Type == FieldType.Lookup),
            field => Assert.Equal(link.Id, field.LookupSourceFieldId));
    }

    [Fact]
    public async Task Formula_values_are_calculated_and_rolled_up_when_child_records_change()
    {
        var tenantId = Guid.NewGuid();
        var tables = new InMemoryTableRepository();
        var recordRepository = new InMemoryRecordRepository();
        var tenant = new FixedTenantContext(tenantId);
        var clock = new FixedClock(new DateTimeOffset(2026, 10, 15, 1, 0, 0, TimeSpan.Zero));
        var tableManagement = new TableManagement(tables, recordRepository, tenant, clock);
        var recordManagement = new RecordManagement(
            recordRepository,
            tables,
            tenant,
            clock,
            new DynamicValidator());

        var orders = await tableManagement.CreateAsync(new CreateTableRequest(
            "訂單",
            [AddFieldRequest.Text("order_no", "訂單編號", true, 1)]));
        var order = await recordManagement.CreateAsync(
            orders.Id,
            new CreateRecordRequest(JsonSerializer.SerializeToElement(new { order_no = "A-1" })));

        var lines = await tableManagement.CreateAsync(new CreateTableRequest(
            "明細",
            [AddFieldRequest.Link("order_id", "訂單", true, 1, orders.Id)]));
        lines = await tableManagement.AddFieldAsync(
            lines.Id,
            AddFieldRequest.Number("quantity", "數量", true, lines.Version, NumberMode.Integer));
        lines = await tableManagement.AddFieldAsync(
            lines.Id,
            AddFieldRequest.Number("unit_price", "單價", true, lines.Version, NumberMode.Decimal));
        lines = await tableManagement.AddFieldAsync(
            lines.Id,
            AddFieldRequest.Formula("subtotal", "小計", lines.Version, "{quantity} * {unit_price}"));
        var orderLink = lines.Fields.Single(field => field.FieldKey == "order_id");
        var subtotal = lines.Fields.Single(field => field.FieldKey == "subtotal");
        await tableManagement.AddFieldAsync(
            orders.Id,
            AddFieldRequest.Formula(
                "total_amount",
                "總金額",
                orders.Version,
                rollupLinkFieldId: orderLink.Id,
                rollupSourceFieldId: subtotal.Id));

        var line = await recordManagement.CreateAsync(
            lines.Id,
            new CreateRecordRequest(JsonSerializer.SerializeToElement(new
            {
                order_id = order.Id.ToString("D"),
                quantity = 2,
                unit_price = 10.5m,
            })));
        Assert.Equal(21.0m, line.Data.GetProperty("subtotal").GetDecimal());
        var rolled = await recordManagement.GetAsync(orders.Id, order.Id);
        Assert.Equal(21.0m, rolled!.Data.GetProperty("total_amount").GetDecimal());

        var rejected = await Assert.ThrowsAsync<RecordValidationException>(() =>
            recordManagement.UpdateAsync(
                lines.Id,
                line.Id,
                new UpdateRecordRequest(
                    JsonSerializer.SerializeToElement(new { subtotal = 1 }),
                    line.Version)));
        Assert.Contains(rejected.Errors, error => error.Code == "formula_readonly");

        var updated = await recordManagement.UpdateAsync(
            lines.Id,
            line.Id,
            new UpdateRecordRequest(
                JsonSerializer.SerializeToElement(new { quantity = 4 }),
                line.Version));
        Assert.Equal(42.0m, updated.Data.GetProperty("subtotal").GetDecimal());
        rolled = await recordManagement.GetAsync(orders.Id, order.Id);
        Assert.Equal(42.0m, rolled!.Data.GetProperty("total_amount").GetDecimal());

        await recordManagement.DeleteAsync(lines.Id, line.Id, updated.Version);
        rolled = await recordManagement.GetAsync(orders.Id, order.Id);
        Assert.Equal(0m, rolled!.Data.GetProperty("total_amount").GetDecimal());
    }

    private sealed class InMemoryTableRepository : ITableRepository
    {
        private readonly Dictionary<(Guid TenantId, Guid TableId), Table> _tables = [];

        public Task AddAsync(Table table, CancellationToken cancellationToken)
        {
            _tables.Add((table.TenantId, table.Id), table);
            return Task.CompletedTask;
        }

        public Task<Table?> GetAsync(
            Guid tenantId,
            Guid tableId,
            CancellationToken cancellationToken)
        {
            _tables.TryGetValue((tenantId, tableId), out var table);
            return Task.FromResult(table);
        }

        public Task<IReadOnlyList<Table>> ListAsync(
            Guid tenantId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Table>>(
                _tables.Values
                    .Where(table => table.TenantId == tenantId && table.DeletedAt is null)
                    .OrderBy(table => table.Name)
                    .ToArray());

        public Task UpdateAsync(Table table, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class FixedTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }

    private sealed class InMemoryRecordRepository : IRecordRepository
    {
        private readonly Dictionary<(Guid TenantId, Guid RecordId), DomainRecord> _records = [];

        public Task AddAsync(DomainRecord record, CancellationToken cancellationToken)
        {
            _records.Add((record.TenantId, record.Id), record);
            return Task.CompletedTask;
        }

        public Task<DomainRecord?> GetAsync(
            Guid tenantId,
            Guid tableId,
            Guid recordId,
            CancellationToken cancellationToken)
        {
            _records.TryGetValue((tenantId, recordId), out var record);
            return Task.FromResult(
                record?.TableId == tableId ? record : null);
        }

        public Task<RecordPage> QueryAsync(
            Guid tenantId,
            Guid tableId,
            RecordQuery query,
            CancellationToken cancellationToken)
        {
            IEnumerable<DomainRecord> matching = _records.Values
                .Where(record =>
                    record.TenantId == tenantId &&
                    record.TableId == tableId &&
                    record.DeletedAt is null);
            if (query.FilterFieldKey is not null && query.FilterValue is not null)
            {
                matching = matching.Where(record =>
                    record.Data.TryGetProperty(query.FilterFieldKey, out var value) &&
                    JsonElement.DeepEquals(value, query.FilterValue.Value));
            }
            if (query.Ids is { Count: > 0 } ids)
            {
                matching = matching.Where(record => ids.Contains(record.Id));
            }
            if (query.SearchFieldKey is not null && query.SearchText is not null)
            {
                matching = matching.Where(record =>
                    record.Data.TryGetProperty(query.SearchFieldKey, out var value) &&
                    value.ValueKind is JsonValueKind.String &&
                    value.GetString()!.Contains(query.SearchText, StringComparison.OrdinalIgnoreCase));
            }
            matching = (query.SortBy, query.SortDirection) switch
            {
                (RecordSortBy.CreatedAt, SortDirection.Ascending) => matching.OrderBy(x => x.CreatedAt),
                (RecordSortBy.UpdatedAt, SortDirection.Ascending) => matching.OrderBy(x => x.UpdatedAt),
                (RecordSortBy.UpdatedAt, SortDirection.Descending) => matching.OrderByDescending(x => x.UpdatedAt),
                _ => matching.OrderByDescending(x => x.CreatedAt),
            };
            var matched = matching.ToArray();
            return Task.FromResult(new RecordPage(
                matched.Skip((query.Page - 1) * query.PageSize)
                    .Take(query.PageSize)
                    .ToArray(),
                matched.Length));
        }

        public Task UpdateAsync(
            DomainRecord record,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
