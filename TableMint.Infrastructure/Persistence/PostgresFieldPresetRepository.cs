using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TableMint.Application.Presets;
using TableMint.Domain.Tables;

namespace TableMint.Infrastructure.Persistence;

public sealed class PostgresFieldPresetRepository(AppDbContext dbContext) : IFieldPresetRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<FieldPreset>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken)
    {
        var rows = await dbContext.FieldPresets
            .AsNoTracking()
            .Where(preset => preset.WorkspaceId == workspaceId)
            .OrderBy(preset => preset.CreatedAt)
            .ToListAsync(cancellationToken);
        return rows.Select(ToPreset).ToArray();
    }

    public async Task AddAsync(
        Guid workspaceId,
        FieldPreset preset,
        CancellationToken cancellationToken)
    {
        dbContext.FieldPresets.Add(new FieldPresetRow
        {
            Id = preset.Id,
            WorkspaceId = workspaceId,
            Label = preset.Label,
            Type = preset.Type,
            Required = preset.Required,
            NumberMode = preset.NumberMode,
            Options = JsonSerializer.SerializeToElement(preset.Options, JsonOptions),
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(
        Guid workspaceId,
        Guid presetId,
        CancellationToken cancellationToken)
    {
        var row = await dbContext.FieldPresets
            .SingleOrDefaultAsync(
                preset => preset.Id == presetId && preset.WorkspaceId == workspaceId,
                cancellationToken);
        if (row is null)
        {
            return false;
        }

        dbContext.FieldPresets.Remove(row);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static FieldPreset ToPreset(FieldPresetRow row)
    {
        var options = row.Options.ValueKind is JsonValueKind.Array
            ? row.Options.Deserialize<string[]>(JsonOptions) ?? []
            : [];
        return new FieldPreset(
            row.Id,
            row.Label,
            row.Type,
            row.Required,
            row.NumberMode,
            options);
    }
}
