using System.Text.Json;
using TableMint.Domain.Tables;

namespace TableMint.Application.Tests.Validation;

/// <summary>與前端 formLayout.test.js 的 hiddenFieldIds 案例對應，兩邊語意必須一致。</summary>
public sealed class FormRulesTests
{
    private static readonly FieldDefinition Kind = FieldDefinition.CreateSingleSelect(Guid.NewGuid(), "kind", "類型", false,
        [new("a", "A", true), new("b", "B", true)]);
    private static readonly FieldDefinition Part = FieldDefinition.CreateText(Guid.NewGuid(), "part", "零件", true);
    private static readonly FieldDefinition Cost = FieldDefinition.CreateNumber(Guid.NewGuid(), "cost", "費用", true, NumberMode.Decimal);
    private static readonly FieldDefinition Note = FieldDefinition.CreateText(Guid.NewGuid(), "note", "備註", false);
    private static readonly FieldDefinition Old = FieldDefinition.CreateText(Guid.NewGuid(), "old", "舊", false, isActive: false);
    private static readonly FieldDefinition[] Fields = [Kind, Part, Cost, Note, Old];

    private static readonly FormLayoutItem[] Layout =
    [
        new(Kind.Id),
        new(null, 2, "群組", VisibleWhen: new(Kind.Id, "equals", "b")),
        new(Part.Id),
        new(Cost.Id, VisibleWhen: new(Part.Id, "filled")),
        new(null, 2, "其他"),
        new(Note.Id, VisibleWhen: new(Old.Id, "equals", "x")),
    ];

    [Theory]
    [InlineData("""{}""", "part,cost")]
    [InlineData("""{"kind":"a","part":"p"}""", "part,cost")]
    [InlineData("""{"kind":"b"}""", "cost")]
    [InlineData("""{"kind":"b","part":"  "}""", "cost")]
    [InlineData("""{"kind":"b","part":"p"}""", "")]
    public void Groups_chains_and_inactive_sources(string data, string expected)
    {
        var hidden = FormRules.HiddenFieldIds(Fields, Layout, JsonDocument.Parse(data).RootElement);
        var labels = Fields.Where(f => hidden.Contains(f.Id)).Select(f => f.FieldKey);
        Assert.Equal(expected, string.Join(",", labels));
    }

    [Fact]
    public void Number_equality_ignores_formatting_and_not_equals_includes_blank()
    {
        FormLayoutItem[] layout = [new(Cost.Id), new(Part.Id, VisibleWhen: new(Cost.Id, "equals", "10")), new(Note.Id, VisibleWhen: new(Cost.Id, "notEquals", "10"))];
        var shown = FormRules.HiddenFieldIds(Fields, layout, JsonDocument.Parse("""{"cost":10.0}""").RootElement);
        Assert.DoesNotContain(Part.Id, shown);
        Assert.Contains(Note.Id, shown);
        var blank = FormRules.HiddenFieldIds(Fields, layout, JsonDocument.Parse("""{"cost":null}""").RootElement);
        Assert.Contains(Part.Id, blank);
        Assert.DoesNotContain(Note.Id, blank);
    }

    [Fact]
    public void Today_uses_taiwan_date()
    {
        Assert.Equal(new DateOnly(2026, 11, 7), FormRules.Today(new DateTimeOffset(2026, 11, 6, 16, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 11, 6), FormRules.Today(new DateTimeOffset(2026, 11, 6, 15, 59, 0, TimeSpan.Zero)));
    }
}
