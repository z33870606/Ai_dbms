using System.Text.Json;
using TableMint.Application.Abstractions;
using TableMint.Application.Errors;
using TableMint.Application.History;
using TableMint.Domain.Tables;

namespace TableMint.Application.Formulas;

/// <summary>列出有「隨日期變動的統計」的工作區（背景每天重算用）。</summary>
public interface IDateDependentTenants
{
    Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>
/// 每天重算「近 N 天」這類統計：計算欄是存檔時算好的，沒人改資料時，日子往前走結果就會過期。
/// 只重算有這類統計的資料表（與因此改變的母表），值沒變的不寫；
/// 重算不寫修改紀錄（<see cref="ChangeAmbient.Silence"/>），紀錄不會每天被灌滿。
/// 每張表一個交易並取工作區寫入鎖；單筆算不出來（例如已核准鎖定）就略過，不影響其他筆。
/// </summary>
public sealed class DailyRecompute(
    ITableRepository tables,
    IRecordRepository records,
    IUnitOfWork transaction,
    IClock clock)
{
    public const int PageSize = 200;

    /// <returns>改到的筆數。</returns>
    public async Task<int> RunAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        using var quiet = ChangeAmbient.Silence();
        using var source = ChangeAmbient.Use(ChangeSources.Formula);
        var changed = 0;
        var targets = (await tables.ListAsync(tenantId, cancellationToken))
            .Where(table => table.Fields.Any(field => field.IsActive && field.Rollup?.DependsOnToday == true))
            .Select(table => table.Id)
            .ToArray();
        foreach (var tableId in targets)
        {
            changed += await transaction.ExecuteAsync(async token =>
            {
                await records.LockWorkspaceWritesAsync(tenantId, token);
                var table = await tables.GetAsync(tenantId, tableId, token);
                return table is null ? 0 : await RecomputeTableAsync(tenantId, table, token);
            }, cancellationToken);
        }

        return changed;
    }

    private async Task<int> RecomputeTableAsync(Guid tenantId, Table table, CancellationToken token)
    {
        var changed = 0;
        for (var page = 1; ; page++)
        {
            var batch = await records.QueryAsync(
                tenantId,
                table.Id,
                new RecordQuery(page, PageSize, RecordSortBy.CreatedAt, SortDirection.Ascending),
                token);
            foreach (var record in batch.Items)
            {
                var before = record.Data.Clone();
                try
                {
                    var computed = await FormulaApplier.ApplyAsync(tables, records, tenantId, table, record.Id, before, token);
                    if (JsonElement.DeepEquals(before, computed))
                    {
                        continue;
                    }

                    record.Update(computed, table.SchemaVersion, clock.UtcNow);
                    await records.UpdateAsync(record, token);
                    await FormulaApplier.RefreshParentsAsync(
                        tables, records, tenantId, table, before, computed, clock.UtcNow, token, recordId: record.Id);
                    changed++;
                }
                catch (Exception error) when (error is RecordValidationException or ConflictException)
                {
                    // 已核准鎖定或公式算不出來：保留原值，等有人修改這筆時再算。
                }
            }

            if (batch.Items.Count < PageSize)
            {
                return changed;
            }
        }
    }
}
