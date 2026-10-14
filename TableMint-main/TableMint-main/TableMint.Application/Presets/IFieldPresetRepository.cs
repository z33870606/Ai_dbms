namespace TableMint.Application.Presets;

public interface IFieldPresetRepository
{
    Task<IReadOnlyList<FieldPreset>> ListAsync(
        Guid workspaceId,
        CancellationToken cancellationToken);

    Task AddAsync(
        Guid workspaceId,
        FieldPreset preset,
        CancellationToken cancellationToken);

    Task<bool> DeleteAsync(
        Guid workspaceId,
        Guid presetId,
        CancellationToken cancellationToken);
}
