using TableMint.Application.Abstractions;
using TableMint.Application.Formulas;
using TableMint.Domain.Tables;

namespace TableMint.WebApi.Runtime;

/// <summary>
/// 台灣時間換日後重算「近 N 天」這類統計（見 <see cref="DailyRecompute"/>）。啟動時先跑一次，之後每 10 分鐘檢查是否換日。
/// 只在單一程序內記住上次跑的日期；重啟後再跑一次，值沒變就不寫。
/// </summary>
public sealed class DailyRecomputeService(
    IServiceScopeFactory scopes,
    IClock clock,
    ILogger<DailyRecomputeService> logger) : BackgroundService
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateOnly? lastRun = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            var today = FormRules.Today(clock.UtcNow);
            if (lastRun != today)
            {
                try
                {
                    await RunAsync(stoppingToken);
                    lastRun = today;
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    logger.LogError(error, "Daily recompute failed; it will retry at the next check.");
                }
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        IReadOnlyList<Guid> tenants;
        await using (var scope = scopes.CreateAsyncScope())
        {
            tenants = await scope.ServiceProvider.GetRequiredService<IDateDependentTenants>().ListAsync(token);
        }

        foreach (var tenantId in tenants)
        {
            await using var scope = scopes.CreateAsyncScope();
            try
            {
                var changed = await scope.ServiceProvider.GetRequiredService<DailyRecompute>().RunAsync(tenantId, token);
                if (changed > 0)
                {
                    logger.LogInformation("Daily recompute updated {Count} records in workspace {TenantId}.", changed, tenantId);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogError(error, "Daily recompute failed for workspace {TenantId}.", tenantId);
            }
        }
    }
}
