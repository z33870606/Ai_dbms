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
public sealed record ExpressionPreviewRequest(string? Expression, Guid? FieldId = null, int SampleSize = 5);

public sealed record ExpressionSample(Guid RecordId, decimal? Value, string Failure);

public sealed record ExpressionPreview(bool Valid, string? Error, IReadOnlyList<ExpressionSample> Samples);
