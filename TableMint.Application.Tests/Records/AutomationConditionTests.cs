using System.Text.Json;
using TableMint.Application.Records;
using TableMint.Domain.Tables;

namespace TableMint.Application.Tests.Records;

public sealed class AutomationConditionTests
{
    private static JsonElement Data(object value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public void Not_equals_matches_other_values_and_blank()
    {
        var filter = new QueryFilter("s", FieldType.SingleSelect, "ne", "high");
        Assert.True(AutomationRules.Matches(filter, Data(new { s = "low" })));
        Assert.True(AutomationRules.Matches(filter, Data(new { })));
        Assert.False(AutomationRules.Matches(filter, Data(new { s = "high" })));
    }

    [Fact]
    public void Not_empty_is_the_opposite_of_empty()
    {
        var notEmpty = new QueryFilter("t", FieldType.Text, "notEmpty", null);
        var empty = notEmpty with { Operator = "empty" };
        foreach (var data in new[] { Data(new { t = "x" }), Data(new { t = "  " }), Data(new { }), Data(new { t = (string?)null }) })
            Assert.NotEqual(AutomationRules.Matches(empty, data), AutomationRules.Matches(notEmpty, data));
        Assert.True(AutomationRules.Matches(notEmpty, Data(new { t = "x" })));
    }
}
