using System.Text.Json;
using TableMint.Application.Validation;

namespace TableMint.Application.Records;

/// <summary>
/// 批次中的一列。<see cref="RecordId"/> 為 null 時建立新資料；否則以 <see cref="ExpectedVersion"/> 更新既有資料。
/// </summary>
public sealed record BatchRecordOperation(
    Guid? RecordId,
    int? ExpectedVersion,
    JsonElement Data);

/// <param name="DryRun">true 時只驗證並回傳逐列錯誤，不寫入。</param>
public sealed record BatchRecordsRequest(
    IReadOnlyList<BatchRecordOperation>? Operations,
    bool DryRun = false);

public sealed record BatchRowError(
    int Index,
    Guid? RecordId,
    IReadOnlyList<ValidationError> Errors);

public sealed record BatchRecordsResult(
    bool DryRun,
    int Created,
    int Updated,
    IReadOnlyList<RecordView> Items);

/// <summary>批次裡任一列不合法時整批拒絕，帶回每一列的錯誤。</summary>
public sealed class BatchValidationException(
    string code,
    IReadOnlyList<BatchRowError> rows) : Exception("One or more batch rows are invalid.")
{
    public string Code { get; } = code;

    public IReadOnlyList<BatchRowError> Rows { get; } = rows;
}
