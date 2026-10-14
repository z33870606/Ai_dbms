namespace TableMint.Domain.Tables;

public sealed class FieldDefinition
{
    private FieldDefinition(
        Guid id,
        string fieldKey,
        string label,
        bool required,
        FieldType type,
        int? minLength,
        int? maxLength,
        TextFormat? textFormat,
        NumberMode? numberMode,
        decimal? numberMin,
        decimal? numberMax,
        IReadOnlyList<SelectOption> selectOptions,
        int position,
        bool isActive,
        Guid? linkedTableId = null,
        Guid? lookupSourceFieldId = null,
        Guid? lookupTargetFieldId = null)
    {
        Id = id;
        FieldKey = fieldKey;
        Label = label;
        Required = required;
        Type = type;
        MinLength = minLength;
        MaxLength = maxLength;
        TextFormat = textFormat;
        NumberMode = numberMode;
        NumberMin = numberMin;
        NumberMax = numberMax;
        SelectOptions = selectOptions;
        Position = position;
        IsActive = isActive;
        LinkedTableId = linkedTableId;
        LookupSourceFieldId = lookupSourceFieldId;
        LookupTargetFieldId = lookupTargetFieldId;
    }

    public Guid Id { get; }

    public string FieldKey { get; }

    public string Label { get; private set; }

    public bool Required { get; private set; }

    public FieldType Type { get; }

    public int? MinLength { get; private set; }

    public int? MaxLength { get; private set; }

    public TextFormat? TextFormat { get; private set; }

    public NumberMode? NumberMode { get; }

    public decimal? NumberMin { get; private set; }

    public decimal? NumberMax { get; private set; }

    public IReadOnlyList<SelectOption> SelectOptions { get; private set; }

    public int Position { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Link 欄位指向的 Table；建立後不可修改，其他型別為 null。</summary>
    public Guid? LinkedTableId { get; }

    /// <summary>Lookup 欄位讀取的本表 Link 欄位；建立後不可修改。</summary>
    public Guid? LookupSourceFieldId { get; }

    /// <summary>Lookup 欄位在目標 Table 上要讀的欄位；建立後不可修改。</summary>
    public Guid? LookupTargetFieldId { get; }

    public static FieldDefinition CreateText(
        Guid id,
        string fieldKey,
        string label,
        bool required,
        int? minLength = null,
        int? maxLength = null,
        TextFormat format = global::TableMint.Domain.Tables.TextFormat.Plain,
        int position = 0,
        bool isActive = true) =>
        new(
            id,
            fieldKey,
            label,
            required,
            FieldType.Text,
            minLength,
            maxLength,
            format,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            position,
            isActive);

    public static FieldDefinition CreateNumber(
        Guid id,
        string fieldKey,
        string label,
        bool required,
        NumberMode mode,
        decimal? min = null,
        decimal? max = null,
        int position = 0,
        bool isActive = true) =>
        new(
            id,
            fieldKey,
            label,
            required,
            FieldType.Number,
            minLength: null,
            maxLength: null,
            textFormat: null,
            numberMode: mode,
            numberMin: min,
            numberMax: max,
            selectOptions: [],
            position,
            isActive);

    public static FieldDefinition CreateDate(
        Guid id,
        string fieldKey,
        string label,
        bool required,
        int position = 0,
        bool isActive = true) =>
        new(
            id,
            fieldKey,
            label,
            required,
            FieldType.Date,
            minLength: null,
            maxLength: null,
            textFormat: null,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            position,
            isActive);

    public static FieldDefinition CreateSingleSelect(
        Guid id,
        string fieldKey,
        string label,
        bool required,
        IReadOnlyList<SelectOption> options,
        int position = 0,
        bool isActive = true) =>
        new(
            id,
            fieldKey,
            label,
            required,
            FieldType.SingleSelect,
            minLength: null,
            maxLength: null,
            textFormat: null,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: options,
            position,
            isActive);

    /// <summary>連結到另一張 Table 的一筆 Record，Record data 存放目標 Record Id 字串。</summary>
    public static FieldDefinition CreateLink(
        Guid id,
        string fieldKey,
        string label,
        bool required,
        Guid linkedTableId,
        int position = 0,
        bool isActive = true) =>
        new(
            id,
            fieldKey,
            label,
            required,
            FieldType.Link,
            minLength: null,
            maxLength: null,
            textFormat: null,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            position,
            isActive,
            linkedTableId);

    /// <summary>
    /// 從本表某個 Link 所指的 Record 讀出一個欄位。值不寫進 Record，也不能設成必填。
    /// </summary>
    public static FieldDefinition CreateLookup(
        Guid id,
        string fieldKey,
        string label,
        Guid lookupSourceFieldId,
        Guid lookupTargetFieldId,
        int position = 0,
        bool isActive = true) =>
        new(
            id,
            fieldKey,
            label,
            required: false,
            FieldType.Lookup,
            minLength: null,
            maxLength: null,
            textFormat: null,
            numberMode: null,
            numberMin: null,
            numberMax: null,
            selectOptions: [],
            position,
            isActive,
            linkedTableId: null,
            lookupSourceFieldId,
            lookupTargetFieldId);

    public void Rename(string label) => Label = label;

    public void MoveTo(int position) => Position = position;

    public void SetActive(bool isActive) => IsActive = isActive;

    public void UpdateTextRules(int? minLength, int? maxLength)
    {
        MinLength = minLength;
        MaxLength = maxLength;
    }

    public void UpdateNumberRules(decimal? min, decimal? max)
    {
        NumberMin = min;
        NumberMax = max;
    }

    public void UpdateSelectOptions(IReadOnlyList<SelectOption> options) =>
        SelectOptions = options;

    public void SetRequired(bool required) => Required = required;

    public void SetTextFormat(TextFormat format) => TextFormat = format;
}
