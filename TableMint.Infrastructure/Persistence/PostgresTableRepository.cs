using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresTableRepository(AppDbContext dbContext)
    : ITableRepository
{
    public async Task AddAsync(
        Table table,
        CancellationToken cancellationToken)
    {
        dbContext.Tables.Add(ToRow(table));
        dbContext.Fields.AddRange(table.Fields.Select(field => ToRow(table.Id, field)));
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<Table?> GetAsync(
        Guid tenantId,
        Guid tableId,
        CancellationToken cancellationToken)
    {
        var row = await dbContext.Tables
            .AsNoTracking()
            .SingleOrDefaultAsync(
                table =>
                    table.TenantId == tenantId &&
                    table.Id == tableId &&
                    table.DeletedAt == null,
                cancellationToken);

        if (row is null)
        {
            return null;
        }

        var fieldRows = await dbContext.Fields
            .AsNoTracking()
            .Where(field => field.TableId == tableId)
            .OrderBy(field => field.Position)
            .ToListAsync(cancellationToken);

        var table = Table.Rehydrate(
            row.Id,
            row.TenantId,
            row.Name,
            row.SchemaVersion,
            row.Version,
            row.CreatedAt,
            row.UpdatedAt,
            row.DeletedAt,
            fieldRows.Select(ToDomain).ToArray());
        table.RestoreDisplayField(row.DisplayFieldId);
        table.RestoreFormLayout(row.FormLayout?.Deserialize<FormLayoutItem[]>());
        table.RestoreApproval(row.ApprovalEnabled);
        table.RestoreHiddenTotals(row.HiddenTotalFieldIds);
        table.RestoreSummaryFields(row.SummaryFieldIds);
        return table;
    }

    public async Task<IReadOnlyList<Table>> ListAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.Tables
            .AsNoTracking()
            .Where(table => table.TenantId == tenantId && table.DeletedAt == null)
            .OrderBy(table => table.Name)
            .ToListAsync(cancellationToken);

        var tableIds = rows.Select(table => table.Id).ToArray();
        var fields = await dbContext.Fields
            .AsNoTracking()
            .Where(field => tableIds.Contains(field.TableId))
            .OrderBy(field => field.Position)
            .ToListAsync(cancellationToken);
        var fieldsByTable = fields.ToLookup(field => field.TableId);

        return rows.Select(row =>
            {
                var table = Table.Rehydrate(
                    row.Id,
                    row.TenantId,
                    row.Name,
                    row.SchemaVersion,
                    row.Version,
                    row.CreatedAt,
                    row.UpdatedAt,
                    row.DeletedAt,
                    fieldsByTable[row.Id].Select(ToDomain).ToArray());
                table.RestoreDisplayField(row.DisplayFieldId);
                table.RestoreFormLayout(row.FormLayout?.Deserialize<FormLayoutItem[]>());
        table.RestoreApproval(row.ApprovalEnabled);
        table.RestoreHiddenTotals(row.HiddenTotalFieldIds);
        table.RestoreSummaryFields(row.SummaryFieldIds);
                return table;
            })
            .ToArray();
    }

    public async Task UpdateAsync(
        Table table,
        CancellationToken cancellationToken)
    {
        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var expectedVersion = table.Version - 1;
        await ApprovalGuard.Lock(dbContext, table.TenantId, cancellationToken);
        var original = await dbContext.Tables.AsNoTracking().SingleOrDefaultAsync(t => t.Id == table.Id && t.TenantId == table.TenantId, cancellationToken);
        // Schema edits can rewrite record values (backfill, remove keys, formula recompute).
        if (original is not null && (original.SchemaVersion != table.SchemaVersion || table.DeletedAt is not null))
        {
            var affectedRecords = await dbContext.Records.AsNoTracking().Where(r => r.TenantId == table.TenantId && r.TableId == table.Id && r.DeletedAt == null).ToListAsync(cancellationToken);
            foreach (var row in affectedRecords)
                await ApprovalGuard.EnsureWritable(dbContext, table.TenantId, table.Id, row.Id, row.Data, null, cancellationToken);
        }
        var affected = await dbContext.Tables
            .Where(stored =>
                stored.Id == table.Id &&
                stored.TenantId == table.TenantId &&
                stored.Version == expectedVersion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(stored => stored.Name, table.Name)
                    .SetProperty(stored => stored.SchemaVersion, table.SchemaVersion)
                    .SetProperty(stored => stored.Version, table.Version)
                    .SetProperty(stored => stored.UpdatedAt, table.UpdatedAt)
                    .SetProperty(stored => stored.DeletedAt, table.DeletedAt)
                    .SetProperty(stored => stored.DisplayFieldId, table.DisplayFieldId)
                    .SetProperty(stored => stored.FormLayout, LayoutJson(table))
                    .SetProperty(stored => stored.ApprovalEnabled, table.ApprovalEnabled)
                    .SetProperty(stored => stored.HiddenTotalFieldIds, table.HiddenTotalFieldIds.ToArray())
                    .SetProperty(stored => stored.SummaryFieldIds, table.SummaryFieldIds.ToArray()),
                cancellationToken);

        if (affected == 0)
        {
            throw new ConflictException(
                "table_version_conflict",
                "The table was modified by another request.");
        }

        var storedFields = await dbContext.Fields
            .Where(field => field.TableId == table.Id)
            .ToListAsync(cancellationToken);

        foreach (var field in table.Fields)
        {
            var storedField = storedFields.SingleOrDefault(row => row.Id == field.Id);

            if (storedField is null)
            {
                dbContext.Fields.Add(ToRow(table.Id, field));
                continue;
            }

            storedField.Label = field.Label;
            storedField.Type = field.Type;
            storedField.Decimals = field.Decimals;
            storedField.Required = field.Required;
            storedField.MinLength = field.MinLength;
            storedField.MaxLength = field.MaxLength;
            storedField.TextFormat = field.TextFormat;
            storedField.NumberMode = field.NumberMode;
            storedField.NumberMin = field.NumberMin;
            storedField.NumberMax = field.NumberMax;
            storedField.SelectOptions = JsonSerializer.SerializeToElement(field.SelectOptions);
            storedField.Position = field.Position;
            storedField.IsActive = field.IsActive;
            storedField.LinkedTableId = field.LinkedTableId;
            storedField.LookupSourceFieldId = field.LookupSourceFieldId;
            storedField.LookupTargetFieldId = field.LookupTargetFieldId;
            storedField.Expression = field.Expression;
            storedField.RollupLinkFieldId = field.RollupLinkFieldId;
            storedField.RollupSourceFieldId = field.RollupSourceFieldId;
            storedField.IsDetail = field.IsDetail;
            storedField.RollupOptions = RollupJson(field);
        }

        var liveFieldIds = table.Fields.Select(field => field.Id).ToHashSet();
        foreach (var removed in storedFields.Where(row => !liveFieldIds.Contains(row.Id)))
        {
            // 與欄位列放在同一筆交易：資料裡若還留著這個鍵，一併拿掉，避免定義已刪、JSON 仍在。
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE records
                SET "Data" = "Data" - {removed.FieldKey},
                    "Version" = "Version" + 1,
                    "UpdatedAt" = {table.UpdatedAt},
                    "SchemaVersion" = {table.SchemaVersion}
                WHERE "TenantId" = {table.TenantId}
                  AND "TableId" = {table.Id}
                  AND jsonb_exists("Data", {removed.FieldKey})
                """,
                cancellationToken);
            dbContext.Fields.Remove(removed);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private static TableRow ToRow(Table table) =>
        new()
        {
            Id = table.Id,
            TenantId = table.TenantId,
            Name = table.Name,
            SchemaVersion = table.SchemaVersion,
            Version = table.Version,
            CreatedAt = table.CreatedAt,
            UpdatedAt = table.UpdatedAt,
            DeletedAt = table.DeletedAt,
            DisplayFieldId = table.DisplayFieldId,
            FormLayout = LayoutJson(table),
            ApprovalEnabled = table.ApprovalEnabled,
            HiddenTotalFieldIds = table.HiddenTotalFieldIds.ToArray(),
            SummaryFieldIds = table.SummaryFieldIds.ToArray(),
        };

    private static JsonElement? LayoutJson(Table table) => table.FormLayout is null
        ? null : JsonSerializer.SerializeToElement(table.FormLayout);

    private static FieldRow ToRow(Guid tableId, FieldDefinition field) =>
        new()
        {
            Id = field.Id,
            TableId = tableId,
            FieldKey = field.FieldKey,
            Label = field.Label,
            Type = field.Type,
            Required = field.Required,
            MinLength = field.MinLength,
            MaxLength = field.MaxLength,
            TextFormat = field.TextFormat,
            NumberMode = field.NumberMode,
            NumberMin = field.NumberMin,
            NumberMax = field.NumberMax,
            SelectOptions = JsonSerializer.SerializeToElement(field.SelectOptions),
            Position = field.Position,
            IsActive = field.IsActive,
            LinkedTableId = field.LinkedTableId,
            LookupSourceFieldId = field.LookupSourceFieldId,
            LookupTargetFieldId = field.LookupTargetFieldId,
            Expression = field.Expression,
            RollupLinkFieldId = field.RollupLinkFieldId,
            RollupSourceFieldId = field.RollupSourceFieldId,
            IsDetail = field.IsDetail,
            Decimals = field.Decimals,
            RollupOptions = RollupJson(field),
        };

    private static JsonElement? RollupJson(FieldDefinition field) => field.Rollup is null
        ? null : JsonSerializer.SerializeToElement(field.Rollup);

    private static FieldDefinition ToDomain(FieldRow field) =>
        field.Type switch
        {
            FieldType.Text => FieldDefinition.CreateText(
                field.Id,
                field.FieldKey,
                field.Label,
                field.Required,
                field.MinLength,
                field.MaxLength,
                field.TextFormat ?? TextFormat.Plain,
                field.Position,
                field.IsActive),
            FieldType.Number => FieldDefinition.CreateNumber(
                field.Id,
                field.FieldKey,
                field.Label,
                field.Required,
                field.NumberMode ?? NumberMode.Decimal,
                field.NumberMin,
                field.NumberMax,
                field.Position,
                field.IsActive),
            FieldType.Date => FieldDefinition.CreateDate(
                field.Id,
                field.FieldKey,
                field.Label,
                field.Required,
                field.Position,
                field.IsActive),
            FieldType.SingleSelect => FieldDefinition.CreateSingleSelect(
                field.Id,
                field.FieldKey,
                field.Label,
                field.Required,
                field.SelectOptions.Deserialize<SelectOption[]>() ?? [],
                field.Position,
                field.IsActive),
            FieldType.Link => FieldDefinition.CreateLink(
                field.Id,
                field.FieldKey,
                field.Label,
                field.Required,
                field.LinkedTableId ?? throw new InvalidOperationException(
                    $"Link field {field.Id} has no linked table."),
                field.Position,
                field.IsActive,
                field.IsDetail),
            FieldType.Lookup => FieldDefinition.CreateLookup(
                field.Id,
                field.FieldKey,
                field.Label,
                field.LookupSourceFieldId ?? throw new InvalidOperationException(
                    $"Lookup field {field.Id} has no source link."),
                field.LookupTargetFieldId ?? throw new InvalidOperationException(
                    $"Lookup field {field.Id} has no target field."),
                field.Position,
                field.IsActive),
            FieldType.Formula => FieldDefinition.CreateFormula(
                field.Id,
                field.FieldKey,
                field.Label,
                field.Expression,
                field.RollupLinkFieldId,
                field.RollupSourceFieldId,
                field.Position,
                field.IsActive,
                field.Decimals,
                field.RollupOptions is { ValueKind: JsonValueKind.Object } rollup ? rollup.Deserialize<RollupOptions>() : null),
            _ => throw new InvalidOperationException(
                $"Unsupported field type {field.Type}."),
        };
}
