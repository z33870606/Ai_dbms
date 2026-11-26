using Npgsql;

namespace TableMint.Infrastructure.Tests;

/// <summary>
/// 資料庫測試唯一的連線來源。只接受名為 tablemint_test 的資料庫，而且主機不能是 8080／5090 共用的 postgres 服務，
/// 避免測試寫進使用中的資料。每個測試自己產生新的工作區 Id，不依賴、也不清除其他資料。
/// </summary>
internal static class TestDatabase
{
    public const string RequiredDatabase = "tablemint_test";

    private static readonly Lazy<string> Value = new(Resolve);

    public static string ConnectionString => Value.Value;

    private static string Resolve() => Validate(Environment.GetEnvironmentVariable("TABLEMINT_TEST_CONNECTION"));

    internal static string Validate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException(
                "TABLEMINT_TEST_CONNECTION 沒有設定。請用 docker compose -f compose.verify.yaml run --rm tests 執行。");
        }

        var builder = new NpgsqlConnectionStringBuilder(raw);
        if (!string.Equals(builder.Database, RequiredDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"測試只允許連到 {RequiredDatabase}，目前是 {builder.Database}。");
        }

        if (string.Equals(builder.Host, "postgres", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "主機 postgres 是 8080／5090 使用中的資料庫，測試必須連到獨立的 tests-postgres。");
        }

        return builder.ConnectionString;
    }
}
