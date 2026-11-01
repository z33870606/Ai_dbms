using System.Text.Json;
using TableMint.Domain.Tables;

namespace TableMint.Application.Tables;

public sealed class AddFieldRequest
{
    private AddFieldRequest(
        string fieldKey,
        string label,
        FieldType type,
        bool required,
        int expectedVersion,
        int? minLength,
        int? maxLength,
        TextFormat textFormat,
        NumberMode? numberMode,
        decimal? numberMin,
        decimal? numberMax,
        IReadOnlyList<SelectOption> selectOptions,
        JsonElement? defaultValue,
        Guid? linkedTableId = null,
        Guid? lookupSourceFieldId = null,
        Guid? lookupTargetFieldId = null,
        string? expression = null,
        Guid? rollupLinkFieldId = null,
        Guid? rollupSourceFieldId = null)
    {
        FieldKey = fieldKey;
        Label = label;
        Type = type;
        Required = required;
        ExpectedVersion = expectedVersion;
        MinLength = minLength;
        MaxLength = maxLength;
        TextFormat = textFormat;
        NumberMode = numberMode;
        NumberMin = numberMin;
        NumberMax = numberMax;
        SelectOptions = selectOptions;
        DefaultValue = defaultValue?.Clone();
        LinkedTableId = linkedTableId;
        LookupSourceFieldId = lookupSourceFieldId;
        LookupTargetFieldId = lookupTargetFieldId;
        Expression = expression;
        RollupLinkFieldId = rollupLinkFieldId;
        RollupSourceFieldId = rollupSourceFieldId;
    }

    public string FieldKey { get; }

    public string Label { get; }

    public FieldType Type { get; }

    public bool Required { get; }

    public int ExpectedVersion { get; }

    public int? MinLength { get; }

    public int? MaxLength { get; }

    public TextFormat TextFormat { get; }

    public NumberMode? NumberMode { get; }

    public decimal? NumberMin { get; }

    public decimal? NumberMax { get; }

    public IReadOnlyList<SelectOption> SelectOptions { get; }

    public JsonElement? DefaultValue { get; }

    public Guid? LinkedTableId { get; }

    public Guid? LookupSourceFieldId { get; }

    public Guid? LookupTargetFieldId { get; }

    public string? Expression { get; }

    public Guid? RollupLinkFieldId { get; }

    public Guid? RollupSourceFieldId { get; }

    public AddFieldRequest AtVersion(int expectedVersion) =>
        new(
            FieldKey,
            Label,
            Type,
            Required,
            expectedVersion,
            MinLength,
            MaxLength,
            TextFormat,
            NumberMode,
            NumberMin,
            NumberMax,
            SelectOptions,
            DefaultValue,
            LinkedTableId,
            LookupSourceFieldId,
            LookupTargetFieldId,
            Expression,
            RollupLinkFieldId,
            RollupSourceFieldId);

    public AddFieldRequest WithLookupSource(Guid lookupSourceFieldId) =>
        new(
            FieldKey,
            Label,
            Type,
            Required,
            ExpectedVersion,
            MinLength,
            MaxLength,
            TextFormat,
            NumberMode,
            NumberMin,
            NumberMax,
            SelectOptions,
            DefaultValue,
            LinkedTableId,
            lookupSourceFieldId,
            LookupTargetFieldId,
            Expression,
            RollupLinkFieldId,
            RollupSourceFieldId);

    public static AddFieldRequest Text(
        string fieldKey,
        string label,
        bool required,
        int expectedVersion,
        int? minLength = null,
        int? maxLength = null,
        TextFormat format = global::TableMint.Domain.Tables.TextFormat.Plain,
        JsonElement? defaultValue = null) =>
        new(
            fieldKey,
            label,
            FieldType.Text,
            required,
            expectedVersion,
            minLength,
            maxLength,
            format,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            defaultValue);

    public static AddFieldRequest Number(
        string fieldKey,
        string label,
        bool required,
        int expectedVersion,
        NumberMode mode,
        decimal? min = null,
        decimal? max = null,
        JsonElement? defaultValue = null) =>
        new(
            fieldKey,
            label,
            FieldType.Number,
            required,
            expectedVersion,
            minLength: null,
            maxLength: null,
            textFormat: global::TableMint.Domain.Tables.TextFormat.Plain,
            numberMode: mode,
            numberMin: min,
            numberMax: max,
            selectOptions: [],
            defaultValue);

    public static AddFieldRequest Date(
        string fieldKey,
        string label,
        bool required,
        int expectedVersion,
        JsonElement? defaultValue = null) =>
        new(
            fieldKey,
            label,
            FieldType.Date,
            required,
            expectedVersion,
            minLength: null,
            maxLength: null,
            textFormat: global::TableMint.Domain.Tables.TextFormat.Plain,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            defaultValue);

    public static AddFieldRequest SingleSelect(
        string fieldKey,
        string label,
        bool required,
        int expectedVersion,
        IReadOnlyList<SelectOption> options,
        JsonElement? defaultValue = null) =>
        new(
            fieldKey,
            label,
            FieldType.SingleSelect,
            required,
            expectedVersion,
            minLength: null,
            maxLength: null,
            textFormat: global::TableMint.Domain.Tables.TextFormat.Plain,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: options,
            defaultValue);

    public static AddFieldRequest Link(
        string fieldKey,
        string label,
        bool required,
        int expectedVersion,
        Guid? linkedTableId,
        JsonElement? defaultValue = null) =>
        new(
            fieldKey,
            label,
            FieldType.Link,
            required,
            expectedVersion,
            minLength: null,
            maxLength: null,
            textFormat: global::TableMint.Domain.Tables.TextFormat.Plain,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            defaultValue,
            linkedTableId);

    public static AddFieldRequest Lookup(
        string fieldKey,
        string label,
        bool required,
        int expectedVersion,
        Guid? lookupSourceFieldId,
        Guid? lookupTargetFieldId,
        JsonElement? defaultValue = null) =>
        new(
            fieldKey,
            label,
            FieldType.Lookup,
            required,
            expectedVersion,
            minLength: null,
            maxLength: null,
            textFormat: global::TableMint.Domain.Tables.TextFormat.Plain,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            defaultValue,
            linkedTableId: null,
            lookupSourceFieldId,
            lookupTargetFieldId);

    public static AddFieldRequest Formula(
        string fieldKey,
        string label,
        int expectedVersion,
        string? expression = null,
        Guid? rollupLinkFieldId = null,
        Guid? rollupSourceFieldId = null) =>
        new(
            fieldKey,
            label,
            FieldType.Formula,
            required: false,
            expectedVersion,
            minLength: null,
            maxLength: null,
            textFormat: global::TableMint.Domain.Tables.TextFormat.Plain,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            defaultValue: null,
            linkedTableId: null,
            lookupSourceFieldId: null,
            lookupTargetFieldId: null,
            expression,
            rollupLinkFieldId,
            rollupSourceFieldId);
}
