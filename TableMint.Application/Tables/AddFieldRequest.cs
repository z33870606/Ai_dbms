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
        Guid? rollupSourceFieldId = null,
        bool isDetail = false,
        RollupOptions? rollup = null)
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
        IsDetail = isDetail;
        Rollup = rollup;
    }

    /// <summary>統計明細表的統計方式、條件與期間；null＝加總全部。</summary>
    public RollupOptions? Rollup { get; }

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

    /// <summary>Link 欄位是否為「明細」（屬於被連到的那一筆）。非 Link 欄位送 true 會被拒絕。</summary>
    public bool IsDetail { get; }

    public AddFieldRequest WithDetail(bool isDetail) =>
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
            LookupSourceFieldId,
            LookupTargetFieldId,
            Expression,
            RollupLinkFieldId,
            RollupSourceFieldId,
            isDetail,
            Rollup);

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
            RollupSourceFieldId,
            IsDetail,
            Rollup);

    /// <summary>換成驗證整理過的統計設定（預設統計方式、連結值統一格式；沒有進階設定時為 null）。</summary>
    public AddFieldRequest WithRollup(RollupOptions? rollup) =>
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
            LookupSourceFieldId,
            LookupTargetFieldId,
            Expression,
            RollupLinkFieldId,
            RollupSourceFieldId,
            IsDetail,
            rollup);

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
            RollupSourceFieldId,
            IsDetail,
            Rollup);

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
        JsonElement? defaultValue = null,
        bool isDetail = false) =>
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
            linkedTableId,
            isDetail: isDetail);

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
        Guid? rollupSourceFieldId = null,
        RollupOptions? rollup = null) =>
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
            rollupSourceFieldId,
            rollup: rollup);
}
