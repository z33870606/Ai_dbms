namespace TableMint.Application.Tables;

public sealed record ChangeFormulaRequest(string? Expression, int ExpectedVersion);

/// <param name="Recomputed">結果有變動而重新寫入的資料筆數。</param>
public sealed record FormulaChangeResult(TableView Table, int Recomputed);

public sealed record ChangeDecimalsRequest(int? Decimals, int ExpectedVersion);
