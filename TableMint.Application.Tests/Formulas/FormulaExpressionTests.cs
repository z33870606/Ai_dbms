using TableMint.Application.Formulas;

namespace TableMint.Application.Tests.Formulas;

public sealed class FormulaExpressionTests
{
    private static decimal? Run(string text, Func<string, decimal?> resolve, out FormulaFailure failure) =>
        FormulaExpression.Parse(text).Evaluate(resolve, out failure);

    [Fact]
    public void Evaluates_field_references_and_arithmetic()
    {
        var value = Run(
            "({quantity} * {unit_price}) + 5",
            key => key switch
            {
                "quantity" => 2,
                "unit_price" => 10.5m,
                _ => null,
            },
            out var failure);

        Assert.Equal(FormulaFailure.None, failure);
        Assert.Equal(26.0m, value);
    }

    [Fact]
    public void Missing_input_yields_null_and_division_by_zero_is_reported()
    {
        Assert.Null(Run("{quantity} * {unit_price}", _ => null, out var failure));
        Assert.Equal(FormulaFailure.None, failure);

        Run("{amount} / {count}", key => key == "count" ? 0 : 8, out failure);
        Assert.Equal(FormulaFailure.DivideByZero, failure);
    }

    [Theory]
    [InlineData("IF({qty} > 10, 1, 2)", 1)]
    [InlineData("IF({qty} <= 10, 1, 2)", 2)]
    [InlineData("IF({qty} = 12, 100, 0) + 1", 101)]
    [InlineData("if({qty} <> 12, 1, 0)", 0)]
    [InlineData("IF({qty} != 12, 1, 0)", 0)]
    [InlineData("({qty} >= 12) * 5", 5)]
    [InlineData("ROUND(10 / 3, 2)", 3.33)]
    [InlineData("ROUND(2.5, 0)", 3)]
    [InlineData("ROUND(-2.5, 0)", -3)]
    public void Supports_comparisons_if_and_round(string text, double expected)
    {
        var value = Run(text, key => key == "qty" ? 12 : null, out var failure);

        Assert.Equal(FormulaFailure.None, failure);
        Assert.Equal((decimal)expected, value);
    }

    [Fact]
    public void If_only_evaluates_the_chosen_branch()
    {
        var value = Run("IF({count} = 0, 0, {amount} / {count})", key => key == "count" ? 0 : 8, out var failure);

        Assert.Equal(FormulaFailure.None, failure);
        Assert.Equal(0m, value);
    }

    [Fact]
    public void Blank_condition_gives_a_blank_result()
    {
        Assert.Null(Run("IF({missing} > 1, 1, 2)", _ => null, out var failure));
        Assert.Equal(FormulaFailure.None, failure);
    }

    [Fact]
    public void Overflow_is_reported_instead_of_crashing()
    {
        Run("{big} * {big}", _ => decimal.MaxValue, out var failure);

        Assert.Equal(FormulaFailure.Overflow, failure);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{1bad} * 2")]
    [InlineData("(1 + 2")]
    [InlineData("IF({a} > 1, 2)")]
    [InlineData("SUM({a})")]
    [InlineData("1 < 2 < 3")]
    [InlineData("System.IO.File.Delete(1)")]
    public void Rejects_an_unusable_expression(string expression)
    {
        Assert.Throws<FormulaSyntaxException>(() => FormulaExpression.Parse(expression));
    }

    [Fact]
    public void Rejects_expressions_nested_too_deeply()
    {
        var deep = new string('(', 60) + "1" + new string(')', 60);

        Assert.Throws<FormulaSyntaxException>(() => FormulaExpression.Parse(deep));
    }
}
