using System.Text.Json;
using TableMint.Application.Validation;

namespace TableMint.Application.Records;

/// <param name="RecordId">修改既有資料時帶入，未送出的欄位沿用資料庫的值。</param>
public sealed record RecordPreviewRequest(Guid? RecordId, JsonElement Data);

/// <summary>公式欄試算結果；<see cref="Errors"/> 有內容時（例如除以零）<see cref="Values"/> 為空。</summary>
public sealed record FormulaPreview(
    IReadOnlyDictionary<string, JsonElement> Values,
    IReadOnlyList<ValidationError> Errors);

/// <param name="FieldId">修改既有公式時帶入，避免公式引用自己。</param>
/// <param name="RecordIds">格線上建計算欄時帶入目前頁面的資料（最多 100 筆）；未帶時用最早的 SampleSize 筆。</param>
public sealed record ExpressionPreviewRequest(
    string? Expression,
    Guid? FieldId = null,
    int SampleSize = 5,
    IReadOnlyList<Guid>? RecordIds = null);

/// <param name="Inputs">可用欄位（<see cref="ExpressionPreview.Columns"/>）在這筆的數值；空白為 null。</param>
public sealed record ExpressionSample(
    Guid RecordId,
    decimal? Value,
    string Failure,
    IReadOnlyDictionary<string, decimal?> Inputs);

/// <param name="Columns">公式可以引用的欄位識別碼（數字、公式、帶入數字），依欄位順序。語法錯誤時仍會回傳，方便畫面顯示試算表。</param>
public sealed record ExpressionPreview(
    bool Valid,
    string? Error,
    IReadOnlyList<ExpressionSample> Samples,
    IReadOnlyList<string> Columns);
