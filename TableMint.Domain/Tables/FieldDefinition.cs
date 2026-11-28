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
        Guid? lookupTargetFieldId = null,
        string? expression = null,
        Guid? rollupLinkFieldId = null,
        Guid? rollupSourceFieldId = null,
        bool isDetail = false,
        int? decimals = null,
        RollupOptions? rollup = null)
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
        Expression = expression;
        RollupLinkFieldId = rollupLinkFieldId;
        RollupSourceFieldId = rollupSourceFieldId;
        IsDetail = type is FieldType.Link && isDetail;
        Decimals = type is FieldType.Formula ? decimals : null;
        Rollup = type is FieldType.Formula && rollupLinkFieldId is not null && rollup is { IsPlain: false } ? rollup : null;
    }

    /// <summary>統計明細表的統計方式、條件與期間；null＝加總全部（來源是連結時為筆數）。</summary>
    public RollupOptions? Rollup { get; }

    /// <summary>計算結果四捨五入到幾位小數（0–10）；null 表示不限。只對計算欄（含加總）有意義。</summary>
    public int? Decimals { get; private set; }

    public const int MaxDecimals = 10;

    public void SetDecimals(int? decimals)
    {
        if (Type is not FieldType.Formula)
        {
            throw new InvalidOperationException("Only formula fields have decimals.");
        }

        Decimals = decimals;
    }

    /// <summary>以同一個 Id、FieldKey、名稱與位置建立另一種一般欄位，用於「改欄位類型」。</summary>
    public FieldDefinition ConvertTo(FieldType type, bool required, IReadOnlyList<SelectOption> options) =>
        type switch
        {
            FieldType.Text => CreateText(Id, FieldKey, Label, required, position: Position, isActive: IsActive),
            FieldType.Number => CreateNumber(Id, FieldKey, Label, required, global::TableMint.Domain.Tables.NumberMode.Decimal, position: Position, isActive: IsActive),
            FieldType.Date => CreateDate(Id, FieldKey, Label, required, Position, IsActive),
            FieldType.SingleSelect => CreateSingleSelect(Id, FieldKey, Label, required, options, Position, IsActive),
            _ => throw new InvalidOperationException($"Fields cannot be converted to {type}."),
        };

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

    /// <summary>同一筆 Record 上的四則運算式，例如 {quantity} * {unit_price}。彙總欄位為 null。</summary>
    public string? Expression { get; private set; }

    /// <summary>只有運算式公式能換運算式；子表彙總與其他型態不行。</summary>
    public void ReplaceExpression(string expression)
    {
        if (Type is not FieldType.Formula || Expression is null)
        {
            throw new InvalidOperationException("Only expression formulas can change their expression.");
        }

        Expression = expression;
    }

    /// <summary>彙總所使用的子表 Link 欄位。該 Link 必須指向這張表。</summary>
    public Guid? RollupLinkFieldId { get; }

    /// <summary>彙總要加總的子表欄位，可以是 Number 或 Formula。</summary>
    public Guid? RollupSourceFieldId { get; }

    /// <summary>
    /// 只對 Link 有意義：true 表示「明細」（這筆屬於被連到的那一筆，例如訂單明細屬於訂單），
    /// false 表示「關聯」（只是參考，例如訂單選客戶）。不影響資料驗證，只決定介面呈現。
    /// </summary>
    public bool IsDetail { get; private set; }

    public void SetDetail(bool isDetail)
    {
        if (Type is not FieldType.Link && isDetail)
        {
            throw new InvalidOperationException("Only link fields can be detail links.");
        }

        IsDetail = isDetail;
    }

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
        bool isActive = true,
        bool isDetail = false) =>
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
            linkedTableId,
            isDetail: isDetail);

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

    /// <summary>
    /// 系統計算後寫進 Record 的欄位。運算式與子表加總二擇一，不能由使用者直接寫入。
    /// </summary>
    public static FieldDefinition CreateFormula(
        Guid id,
        string fieldKey,
        string label,
        string? expression,
        Guid? rollupLinkFieldId = null,
        Guid? rollupSourceFieldId = null,
        int position = 0,
        bool isActive = true,
        int? decimals = null,
        RollupOptions? rollup = null) =>
        new(
            id,
            fieldKey,
            label,
            required: false,
            FieldType.Formula,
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
            lookupSourceFieldId: null,
            lookupTargetFieldId: null,
            expression,
            rollupLinkFieldId,
            rollupSourceFieldId,
            decimals: decimals,
            rollup: rollup);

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
