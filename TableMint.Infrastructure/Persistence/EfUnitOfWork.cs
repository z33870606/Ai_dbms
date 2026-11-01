using Microsoft.EntityFrameworkCore;
using TableMint.Application.Abstractions;

namespace TableMint.Infrastructure.Persistence;

public sealed class EfUnitOfWork(AppDbContext dbContext) : IUnitOfWork
{
    public async Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is not null)
        {
            return await work(cancellationToken);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var result = await work(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            // 回復後，追蹤中的新增列已不存在於資料庫；清掉才不會在同一 scope 的下一次 SaveChanges 再送出。
            dbContext.ChangeTracker.Clear();
            throw;
        }
    }
}
