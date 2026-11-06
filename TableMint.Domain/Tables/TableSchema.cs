namespace TableMint.Domain.Tables;

public sealed class TableSchema
{
    public TableSchema(int version, IReadOnlyList<FieldDefinition> fields, IReadOnlyList<FormLayoutItem>? formLayout = null)
    {
        Version = version;
        Fields = fields;
        FormLayout = formLayout;
    }

    public int Version { get; }

    public IReadOnlyList<FieldDefinition> Fields { get; }

    /// <summary>表單設定；驗證時用來判斷哪些欄位被條件隱藏（隱藏時不檢查必填）。</summary>
    public IReadOnlyList<FormLayoutItem>? FormLayout { get; }
}
