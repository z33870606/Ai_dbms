using System.Globalization;
using TableMint.Application.Abstractions;
using System.Text.Json;
using TableMint.Application.Errors;
using TableMint.Application.Records;
using TableMint.Application.Tables;
using TableMint.Domain.Tables;

namespace TableMint.Application.Imports;

public sealed record ImportFieldRequest(
    string? Label,
    FieldType Type,
    bool Required,
    NumberMode? NumberMode,
    IReadOnlyList<string>? Options);

public sealed record ImportTableRequest(
    string? Name,
    IReadOnlyList<ImportFieldRequest>? Fields,
    IReadOnlyList<IReadOnlyList<string?>>? Rows);

public sealed class TableImport(TableManagement tables, RecordManagement records, IUnitOfWork? unitOfWork = null)
{
    public Task<TableView> ImportAsync(
        ImportTableRequest request,
        CancellationToken cancellationToken = default) =>
        (unitOfWork ?? ImmediateUnitOfWork.Instance).ExecuteAsync(token => ImportCoreAsync(request, token), cancellationToken);

    private async Task<TableView> ImportCoreAsync(
        ImportTableRequest request,
        CancellationToken cancellationToken = default)
    {
        var fields = request.Fields ?? [];
        var rows = request.Rows ?? [];
        if (fields.Count == 0)
        {
            throw new RequestValidationException(
                "import_fields_required",
                "Import needs at least one field.");
        }

        if (fields.Count > SpreadsheetPreviewBuilder.MaxColumns)
        {
            throw new RequestValidationException(
                "spreadsheet_too_wide",
                $"A workbook can have at most {SpreadsheetPreviewBuilder.MaxColumns} columns.");
        }

        if (rows.Count > SpreadsheetPreviewBuilder.MaxDataRows)
        {
            throw new RequestValidationException(
                "spreadsheet_too_tall",
                $"A workbook can have at most {SpreadsheetPreviewBuilder.MaxDataRows} data rows.");
        }

        if (fields.Any(field => field.Type is FieldType.Link))
        {
            throw new RequestValidationException(
                "import_link_not_supported",
                "Imported fields cannot be links.");
        }

        if (fields.Any(field => field.Type is FieldType.Lookup))
        {
            throw new RequestValidationException(
                "import_lookup_not_supported",
                "Imported fields cannot be lookups.");
        }

        if (fields.Any(field => field.Type is FieldType.Formula))
        {
            throw new RequestValidationException(
                "import_formula_not_supported",
                "Imported fields cannot be formulas.");
        }

        var taken = new HashSet<string>(StringComparer.Ordinal);
        var fieldRequests = new List<AddFieldRequest>(fields.Count);
        var optionMaps = new List<Dictionary<string, string>?>(fields.Count);
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            var key = AllocateFieldKey(taken);
            if (field.Type is FieldType.SingleSelect)
            {
                var options = OptionLabels.ToOptions(field.Options);
                if (options.Count == 0)
                {
                    throw new RequestValidationException(
                        "import_options_required",
                        "A single-select field needs at least one option.");
                }

                fieldRequests.Add(AddFieldRequest.SingleSelect(
                    key,
                    field.Label ?? "",
                    field.Required,
                    index + 1,
                    options));
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var option in options)
                {
                    map.TryAdd(option.Label, option.Value);
                }

                optionMaps.Add(map);
            }
            else
            {
                fieldRequests.Add(field.Type switch
                {
                    FieldType.Number => AddFieldRequest.Number(
                        key,
                        field.Label ?? "",
                        field.Required,
                        index + 1,
                        field.NumberMode ?? NumberMode.Decimal),
                    FieldType.Date => AddFieldRequest.Date(
                        key,
                        field.Label ?? "",
                        field.Required,
                        index + 1),
                    _ => AddFieldRequest.Text(
                        key,
                        field.Label ?? "",
                        field.Required,
                        index + 1),
                });
                optionMaps.Add(null);
            }
        }

        var table = await tables.CreateAsync(
            new CreateTableRequest(request.Name ?? "", fieldRequests),
            cancellationToken);
        try
        {
            var orderedFields = table.Fields.OrderBy(field => field.Position).ToArray();
            var payloads = rows
                .Where(row => row.Any(cell => !string.IsNullOrWhiteSpace(cell)))
                .Select(row => ToData(orderedFields, optionMaps, row))
                .ToArray();
            foreach (var data in payloads)
            {
                await records.EnsureAcceptableAsync(table.Id, data, cancellationToken);
            }

            foreach (var data in payloads)
            {
                await records.CreateAsync(table.Id, new CreateRecordRequest(data), cancellationToken);
            }

            return table;
        }
        catch
        {
            try
            {
                await tables.DeleteAsync(table.Id, table.Version, cancellationToken);
            }
            catch (Exception cleanup) when (cleanup is not OutOfMemoryException)
            {
                // 保留原來的驗證錯誤。清不掉的表單仍可從清單之外的軟刪除路徑再處理。
            }

            throw;
        }
    }

    private static JsonElement ToData(
        IReadOnlyList<FieldView> fields,
        IReadOnlyList<Dictionary<string, string>?> optionMaps,
        IReadOnlyList<string?> row)
    {
        if (row.Count > fields.Count)
        {
            throw new RequestValidationException(
                "import_row_width",
                "A data row has more cells than fields.");
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            for (var index = 0; index < fields.Count; index++)
            {
                var raw = index < row.Count ? row[index]?.Trim() : null;
                if (string.IsNullOrEmpty(raw))
                {
                    continue;
                }

                writer.WritePropertyName(fields[index].FieldKey);
                WriteValue(writer, fields[index], optionMaps[index], raw);
            }

            writer.WriteEndObject();
        }

        stream.Position = 0;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    private static void WriteValue(
        Utf8JsonWriter writer,
        FieldView field,
        Dictionary<string, string>? options,
        string raw)
    {
        if (field.Type is FieldType.Number)
        {
            if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
            {
                writer.WriteStringValue(raw);
                return;
            }

            var whole = number == decimal.Truncate(number);
            if (whole && number is >= long.MinValue and <= long.MaxValue)
            {
                writer.WriteNumberValue((long)number);
                return;
            }

            writer.WriteNumberValue(number);
            return;
        }

        if (field.Type is FieldType.SingleSelect &&
            options is not null &&
            options.TryGetValue(raw, out var value))
        {
            writer.WriteStringValue(value);
            return;
        }

        writer.WriteStringValue(raw);
    }

    private static string AllocateFieldKey(HashSet<string> taken)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var key = "f" + Guid.NewGuid().ToString("N");
            if (taken.Add(key))
            {
                return key;
            }
        }

        throw new InvalidOperationException("Could not allocate a field key.");
    }
}

internal static class OptionLabels
{
    public static IReadOnlyList<string> Labels(IReadOnlyList<string>? labels)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var label in labels ?? [])
        {
            var trimmed = label?.Trim();
            if (string.IsNullOrEmpty(trimmed) || !seen.Add(trimmed))
            {
                continue;
            }

            result.Add(trimmed);
        }

        return result;
    }

    public static IReadOnlyList<SelectOption> ToOptions(IReadOnlyList<string>? labels)
    {
        var options = new List<SelectOption>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var trimmed in Labels(labels))
        {

            var ascii = new string(trimmed
                .ToLowerInvariant()
                .Select(character => char.IsAsciiLetterOrDigit(character) ? character : character == ' ' ? '_' : '\0')
                .Where(character => character != '\0')
                .ToArray());
            var key = string.IsNullOrEmpty(ascii) ? $"option_{options.Count + 1}" : ascii;
            var candidate = key;
            var suffix = 2;
            while (!used.Add(candidate))
            {
                candidate = $"{key}_{suffix}";
                suffix++;
            }

            options.Add(new SelectOption(candidate, trimmed, true));
        }

        return options;
    }
}
