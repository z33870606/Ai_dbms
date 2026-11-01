namespace TableMint.Application.Abstractions;

/// <summary>
/// 把多個 repository 寫入包成一筆資料庫交易。已在交易中時直接沿用外層交易。
/// </summary>
public interface IUnitOfWork
{
    Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken);
}

/// <summary>沒有交易能力的儲存（記憶體測試）使用；只依序執行，不保證回復。</summary>
public sealed class ImmediateUnitOfWork : IUnitOfWork
{
    public static readonly ImmediateUnitOfWork Instance = new();

    public Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken) =>
        work(cancellationToken);
}
