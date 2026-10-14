using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.Imports;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;

namespace TableMint.Application.Presets;

public sealed class FieldPresetManagement(
    IFieldPresetRepository presets,
    ITenantContext tenantContext)
{
    public Task<IReadOnlyList<FieldPreset>> ListAsync(CancellationToken cancellationToken) =>
        presets.ListAsync(tenantContext.TenantId, cancellationToken);

    public async Task<FieldPreset> AddAsync(
        SaveFieldPresetRequest request,
        CancellationToken cancellationToken)
    {
        var label = request.Label?.Trim() ?? "";
        if (label.Length is 0 or > TableManagement.FieldLabelMaxLength)
        {
            throw new RequestValidationException(
                "invalid_preset_label",
                "A preset needs a label of at most 200 characters.");
        }

        if (request.Type is FieldType.Link)
        {
            throw new RequestValidationException(
                "invalid_preset_type",
                "A preset cannot be a link field.");
        }

        if (request.Type is not (FieldType.Text or FieldType.Number or FieldType.Date or FieldType.SingleSelect))
        {
            throw new RequestValidationException(
                "invalid_preset_type",
                "This field type cannot be saved as a preset.");
        }

        IReadOnlyList<string> options = [];
        NumberMode? numberMode = null;
        if (request.Type is FieldType.Number)
        {
            numberMode = request.NumberMode ?? NumberMode.Decimal;
        }

        if (request.Type is FieldType.SingleSelect)
        {
            options = OptionLabels.Labels(request.Options);
            if (options.Count == 0)
            {
                throw new RequestValidationException(
                    "import_options_required",
                    "A single-select field needs at least one option.");
            }
        }

        var preset = new FieldPreset(
            Guid.NewGuid(),
            label,
            request.Type,
            request.Required,
            numberMode,
            options);
        await presets.AddAsync(tenantContext.TenantId, preset, cancellationToken);
        return preset;
    }

    public async Task DeleteAsync(Guid presetId, CancellationToken cancellationToken)
    {
        var deleted = await presets.DeleteAsync(
            tenantContext.TenantId,
            presetId,
            cancellationToken);
        if (!deleted)
        {
            throw new NotFoundException("preset_not_found", "Field preset was not found.");
        }
    }
}
