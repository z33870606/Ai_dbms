namespace TableMint.Domain.Tables;

public sealed class Table
{
    private readonly List<FieldDefinition> _fields = [];

    private Table(
        Guid id,
        Guid tenantId,
        string name,
        int schemaVersion,
        int version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? deletedAt,
        IReadOnlyList<FieldDefinition> fields)
    {
        Id = id;
        TenantId = tenantId;
        Name = name;
        SchemaVersion = schemaVersion;
        Version = version;
        CreatedAt = createdAt;
        UpdatedAt = updatedAt;
        DeletedAt = deletedAt;
        _fields.AddRange(fields);
    }

    public Guid Id { get; }

    public Guid TenantId { get; }

    public string Name { get; private set; }

    public int SchemaVersion { get; private set; }

    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public IReadOnlyList<FieldDefinition> Fields => _fields;

    /// <summary>代表一筆資料的欄位（Link 選單與徽章顯示它）。null 時沿用第一個文字欄。</summary>
    public Guid? DisplayFieldId { get; private set; }

    public IReadOnlyList<FormLayoutItem>? FormLayout { get; private set; }

    /// <summary>這張表需要簽核（詳情可送審）。預設關閉；已在簽核中的資料關閉後仍可完成審核或撤回。</summary>
    public bool ApprovalEnabled { get; private set; }

    public void RestoreApproval(bool enabled) => ApprovalEnabled = enabled;

    /// <summary>格線底部不顯示合計的數字欄（例如單價）。所有人共用，由管理者設定。</summary>
    public IReadOnlyList<Guid> HiddenTotalFieldIds { get; private set; } = [];

    public void RestoreHiddenTotals(IEnumerable<Guid>? fieldIds) => HiddenTotalFieldIds = fieldIds?.Distinct().ToArray() ?? [];

    /// <summary>資料區「清單＋表單」左欄清單在名稱欄後面顯示的摘要欄位（依順序）。空的＝自動挑必填、日期、單選。由管理者設定，所有人共用。</summary>
    public IReadOnlyList<Guid> SummaryFieldIds { get; private set; } = [];

    public void RestoreSummaryFields(IEnumerable<Guid>? fieldIds) => SummaryFieldIds = fieldIds?.Distinct().ToArray() ?? [];

    /// <summary>只改資料表設定（不改名稱、欄位）時遞增版本。</summary>
    public void MarkChanged(DateTimeOffset now)
    {
        Version++;
        UpdatedAt = now;
    }


    public void RestoreFormLayout(IReadOnlyList<FormLayoutItem>? items) => FormLayout = items?.ToArray();

    public void SetFormLayout(IReadOnlyList<FormLayoutItem> items, DateTimeOffset now)
    {
        RestoreFormLayout(items);
        Version++;
        UpdatedAt = now;
    }

    public void Configure(string name, Guid? displayFieldId, DateTimeOffset updatedAt)
    {
        Name = name;
        DisplayFieldId = displayFieldId;
        Version++;
        UpdatedAt = updatedAt;
    }

    public void RestoreDisplayField(Guid? fieldId) => DisplayFieldId = fieldId;

    public static Table Create(
        Guid id,
        Guid tenantId,
        string name,
        DateTimeOffset createdAt) =>
        new(
            id,
            tenantId,
            name,
            schemaVersion: 1,
            version: 1,
            createdAt,
            updatedAt: createdAt,
            deletedAt: null,
            fields: []);

    public static Table Rehydrate(
        Guid id,
        Guid tenantId,
        string name,
        int schemaVersion,
        int version,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? deletedAt,
        IReadOnlyList<FieldDefinition> fields) =>
        new(
            id,
            tenantId,
            name,
            schemaVersion,
            version,
            createdAt,
            updatedAt,
            deletedAt,
            fields);

    public void AddField(FieldDefinition field, DateTimeOffset updatedAt)
    {
        _fields.Add(field);
        SchemaVersion++;
        Version++;
        UpdatedAt = updatedAt;
    }

    public bool UpdateField(
        Guid fieldId,
        string? label,
        bool? isActive,
        bool? required,
        TextFormat? format,
        int? minLength,
        int? maxLength,
        decimal? min,
        decimal? max,
        IReadOnlyList<SelectOption>? options,
        DateTimeOffset updatedAt,
        bool? isDetail = null,
        bool replaceLimits = false)
    {
        var field = _fields.SingleOrDefault(candidate => candidate.Id == fieldId);
        if (field is null)
        {
            return false;
        }

        if (label is not null)
        {
            field.Rename(label);
        }

        var schemaChanged = false;
        if (isActive is not null && field.IsActive != isActive.Value)
        {
            field.SetActive(isActive.Value);
            schemaChanged = true;
        }

        if (required is not null && field.Required != required.Value)
        {
            field.SetRequired(required.Value);
            schemaChanged = true;
        }

        if (format is not null && field.TextFormat != format.Value)
        {
            field.SetTextFormat(format.Value);
            schemaChanged = true;
        }

        if (replaceLimits)
        {
            if (field.Type is FieldType.Text) field.UpdateTextRules(minLength, maxLength);
            if (field.Type is FieldType.Number) field.UpdateNumberRules(min, max);
            schemaChanged = true;
        }
        else if (minLength is not null || maxLength is not null)
        {
            field.UpdateTextRules(
                minLength ?? field.MinLength,
                maxLength ?? field.MaxLength);
            schemaChanged = true;
        }

        if (!replaceLimits && (min is not null || max is not null))
        {
            field.UpdateNumberRules(
                min ?? field.NumberMin,
                max ?? field.NumberMax);
            schemaChanged = true;
        }

        if (options is not null)
        {
            field.UpdateSelectOptions(options);
            schemaChanged = true;
        }

        // 明細／關聯只影響介面呈現，不改資料規則，因此不增加 SchemaVersion。
        if (isDetail is not null)
        {
            field.SetDetail(isDetail.Value);
        }

        if (schemaChanged)
        {
            SchemaVersion++;
        }

        Version++;
        UpdatedAt = updatedAt;
        return true;
    }

    /// <summary>
    /// 移除欄位並把剩下的 Position 重編成 0、1、2。Schema 改變，因此 SchemaVersion 與 Version 一起增加。
    /// </summary>
    public bool RemoveField(Guid fieldId, DateTimeOffset updatedAt)
    {
        var removed = _fields.RemoveAll(field => field.Id == fieldId);
        if (removed == 0)
        {
            return false;
        }

        if (DisplayFieldId == fieldId)
        {
            DisplayFieldId = null;
        }

        for (var position = 0; position < _fields.Count; position++)
        {
            _fields[position].MoveTo(position);
        }

        SchemaVersion++;
        Version++;
        UpdatedAt = updatedAt;
        return true;
    }

    public void ReorderFields(
        IReadOnlyList<Guid> fieldIds,
        DateTimeOffset updatedAt)
    {
        var fieldsById = _fields.ToDictionary(field => field.Id);
        for (var position = 0; position < fieldIds.Count; position++)
        {
            fieldsById[fieldIds[position]].MoveTo(position);
        }

        _fields.Sort((left, right) => left.Position.CompareTo(right.Position));
        Version++;
        UpdatedAt = updatedAt;
    }

    /// <summary>換公式等於換欄位定義，所以 SchemaVersion 與 Version 一起增加。</summary>
    public void ChangeFormula(Guid fieldId, string expression, DateTimeOffset updatedAt)
    {
        _fields.Single(field => field.Id == fieldId).ReplaceExpression(expression);
        SchemaVersion++;
        Version++;
        UpdatedAt = updatedAt;
    }

    /// <summary>改小數位數會改變存好的計算結果，所以 SchemaVersion 與 Version 一起增加。</summary>
    public void SetDecimals(Guid fieldId, int? decimals, DateTimeOffset updatedAt)
    {
        _fields.Single(field => field.Id == fieldId).SetDecimals(decimals);
        SchemaVersion++;
        Version++;
        UpdatedAt = updatedAt;
    }

    /// <summary>改欄位類型：以同 Id 的新定義取代舊定義（位置不變），不再是數字欄時也從「不顯示合計」移除。</summary>
    public void ReplaceField(FieldDefinition replacement, DateTimeOffset updatedAt)
    {
        var index = _fields.FindIndex(field => field.Id == replacement.Id);
        if (index < 0)
        {
            throw new InvalidOperationException("Field was not found.");
        }

        _fields[index] = replacement;
        if (replacement.Type is not (FieldType.Number or FieldType.Formula))
        {
            HiddenTotalFieldIds = HiddenTotalFieldIds.Where(id => id != replacement.Id).ToArray();
        }

        SchemaVersion++;
        Version++;
        UpdatedAt = updatedAt;
    }

    public void Rename(string name, DateTimeOffset updatedAt)
    {
        Name = name;
        Version++;
        UpdatedAt = updatedAt;
    }

    public void Delete(DateTimeOffset deletedAt)
    {
        DeletedAt = deletedAt;
        Version++;
        UpdatedAt = deletedAt;
    }
}
