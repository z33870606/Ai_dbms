namespace TableMint.Infrastructure.Tests;

/// <summary>連線防呆：只要不是獨立的 tablemint_test，就在連線前拒絕。</summary>
public sealed class TestDatabaseGuardTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Host=localhost;Port=5432;Database=tablemint;Username=tablemint;Password=tablemint")]   // 8080 使用中的資料庫
    [InlineData("Host=postgres;Database=tablemint_verify;Username=tablemint")]                         // 5090 驗證資料庫
    [InlineData("Host=postgres;Database=tablemint_test;Username=tablemint")]                           // 名稱對但主機是共用的 postgres
    [InlineData("Host=tests-postgres;Database=tablemint_test_copy;Username=tablemint")]
    public void Anything_but_the_isolated_test_database_is_refused(string? connection) =>
        Assert.Throws<InvalidOperationException>(() => TestDatabase.Validate(connection));

    [Fact]
    public void The_isolated_test_database_is_accepted() =>
        Assert.Contains("tablemint_test", TestDatabase.Validate("Host=tests-postgres;Database=tablemint_test;Username=tablemint"));
}
