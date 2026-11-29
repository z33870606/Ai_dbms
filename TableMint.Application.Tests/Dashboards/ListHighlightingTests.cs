using TableMint.Application.Dashboards;

namespace TableMint.Application.Tests.Dashboards;

public sealed class ListHighlightingTests
{
    private static IReadOnlyList<string> Flag(ListHighlight rule, Dictionary<string, decimal?> values) =>
        ListHighlighting.Flagged([rule], key => values.GetValueOrDefault(key));

    [Fact]
    public void A_row_is_flagged_only_when_both_sides_have_numbers()
    {
        var aboveStock = new ListHighlight("qty", "gt", CompareKey: "product/stock");
        Assert.Equal(["qty"], Flag(aboveStock, new() { ["qty"] = 3, ["product/stock"] = 2 }));
        Assert.Empty(Flag(aboveStock, new() { ["qty"] = 2, ["product/stock"] = 2 }));
        // 空白不當成 0（同檢視的醒目顯示）。
        Assert.Empty(Flag(aboveStock, new() { ["qty"] = 3, ["product/stock"] = null }));
        Assert.Empty(Flag(aboveStock, new() { ["product/stock"] = 0 }));
        // 也可以和固定數字比。
        Assert.Equal(["qty"], Flag(new ListHighlight("qty", "lt", 1m), new() { ["qty"] = 0 }));
        Assert.Empty(Flag(new ListHighlight("qty", "lt", 1m), new() { ["qty"] = 1 }));
    }

    [Fact]
    public void Two_rules_on_the_same_column_flag_it_once()
    {
        var rules = new[] { new ListHighlight("qty", "gt", 5m), new ListHighlight("qty", "gt", 1m), new ListHighlight("price", "lt", 10m) };
        var values = new Dictionary<string, decimal?> { ["qty"] = 9, ["price"] = 3 };
        Assert.Equal(["qty", "price"], ListHighlighting.Flagged(rules, key => values.GetValueOrDefault(key)));
    }
}
