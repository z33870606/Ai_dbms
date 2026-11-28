using System.Globalization;

namespace TableMint.Application.Formulas;

/// <summary>
/// 同一筆 Record 上的計算。欄位以 <c>{field_key}</c> 引用，支援括號、小數、比較、
/// <c>IF(條件, 成立時, 不成立時)</c>、<c>ROUND(數值, 小數位數)</c>、
/// <c>IFBLANK(值, 空白時改用)</c> 與 <c>BLANK()</c>（空白）。
/// 自己解析成語法樹再計算，不使用任何 eval，所以使用者輸入不能執行程式。
/// </summary>
/// <remarks>
/// 規則：引用欄位空白時結果為空白（null）；比較成立為 1、不成立為 0；
/// IFBLANK 讓空白的引用改用替代值，BLANK() 讓 IF 的一邊留空（例如資料不足時不給數字）；
/// IF 只計算被選到的那一邊，所以 <c>IF({b}=0, 0, {a}/{b})</c> 不會除以零；
/// 數值用 decimal（約 28 位有效數字），不自動四捨五入，ROUND 採「四捨五入」（遠離零）。
/// </remarks>
public sealed class FormulaExpression
{
    public const int MaxLength = 500;

    public const int MaxRoundDigits = 10;

    private readonly Node _root;

    private FormulaExpression(Node root, IReadOnlyList<string> references)
    {
        _root = root;
        References = references;
    }

    public IReadOnlyList<string> References { get; }

    public static FormulaExpression Parse(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new FormulaSyntaxException("Formula expression is required.");
        }

        if (expression.Length > MaxLength)
        {
            throw new FormulaSyntaxException(
                $"Formula expression must contain at most {MaxLength} characters.");
        }

        var parser = new Parser(expression);
        var root = parser.ParseExpression();
        parser.ExpectEnd();
        return new FormulaExpression(root, parser.References);
    }

    /// <summary>
    /// 任一用到的引用缺少數值時回傳 null。<paramref name="failure"/> 不是 None 時結果無意義。
    /// </summary>
    public decimal? Evaluate(Func<string, decimal?> resolve, out FormulaFailure failure)
    {
        var state = new State(resolve);
        try
        {
            var result = state.Evaluate(_root);
            failure = state.Failure;
            return failure is FormulaFailure.None ? result : null;
        }
        catch (OverflowException)
        {
            failure = FormulaFailure.Overflow;
            return null;
        }
    }

    private sealed class State(Func<string, decimal?> resolve)
    {
        public FormulaFailure Failure { get; private set; }

        public decimal? Evaluate(Node node)
        {
            if (Failure is not FormulaFailure.None)
            {
                return null;
            }

            switch (node)
            {
                case NumberNode number:
                    return number.Value;
                case ReferenceNode reference:
                    return resolve(reference.FieldKey);
                case UnaryNode unary:
                    return -Evaluate(unary.Inner);
                case IfNode conditional:
                {
                    var condition = Evaluate(conditional.Condition);
                    if (condition is null)
                    {
                        return null;
                    }

                    return Evaluate(condition.Value != 0 ? conditional.WhenTrue : conditional.WhenFalse);
                }
                case BlankNode:
                    return null;
                case IfBlankNode ifBlank:
                    return Evaluate(ifBlank.Value) ?? Evaluate(ifBlank.Fallback);
                case RoundNode round:
                {
                    var value = Evaluate(round.Value);
                    var digits = Evaluate(round.Digits);
                    if (value is null || digits is null)
                    {
                        return null;
                    }

                    var places = (int)Math.Clamp(decimal.Truncate(digits.Value), 0, MaxRoundDigits);
                    return Math.Round(value.Value, places, MidpointRounding.AwayFromZero);
                }
                case CompareNode compare:
                {
                    var left = Evaluate(compare.Left);
                    var right = Evaluate(compare.Right);
                    if (left is null || right is null)
                    {
                        return null;
                    }

                    var holds = compare.Operator switch
                    {
                        "=" => left == right,
                        "<>" => left != right,
                        "<" => left < right,
                        "<=" => left <= right,
                        ">" => left > right,
                        ">=" => left >= right,
                        _ => throw new FormulaSyntaxException("Formula expression has an unknown comparison."),
                    };
                    return holds ? 1 : 0;
                }
                case BinaryNode binary:
                {
                    var left = Evaluate(binary.Left);
                    var right = Evaluate(binary.Right);
                    if (left is null || right is null)
                    {
                        return null;
                    }

                    if (binary.Operator is '/' && right.Value == 0)
                    {
                        Failure = FormulaFailure.DivideByZero;
                        return null;
                    }

                    return binary.Operator switch
                    {
                        '+' => left.Value + right.Value,
                        '-' => left.Value - right.Value,
                        '*' => left.Value * right.Value,
                        '/' => left.Value / right.Value,
                        _ => throw new FormulaSyntaxException("Formula expression has an unknown operator."),
                    };
                }
                default:
                    throw new FormulaSyntaxException("Formula expression could not be evaluated.");
            }
        }
    }

    private abstract record Node;

    private sealed record NumberNode(decimal Value) : Node;

    private sealed record ReferenceNode(string FieldKey) : Node;

    private sealed record UnaryNode(Node Inner) : Node;

    private sealed record BinaryNode(Node Left, char Operator, Node Right) : Node;

    private sealed record CompareNode(Node Left, string Operator, Node Right) : Node;

    private sealed record IfNode(Node Condition, Node WhenTrue, Node WhenFalse) : Node;

    private sealed record RoundNode(Node Value, Node Digits) : Node;

    private sealed record BlankNode : Node;

    private sealed record IfBlankNode(Node Value, Node Fallback) : Node;

    private sealed class Parser(string text)
    {
        private const int MaxDepth = 50;

        private int _index;
        private int _depth;

        public List<string> References { get; } = [];

        public Node ParseExpression()
        {
            if (++_depth > MaxDepth)
            {
                throw new FormulaSyntaxException("Formula expression is nested too deeply.");
            }

            var left = ParseAdditive();
            var op = TakeComparison();
            if (op is not null)
            {
                left = new CompareNode(left, op, ParseAdditive());
                if (TakeComparison() is not null)
                {
                    throw new FormulaSyntaxException("Use IF to combine comparisons; a < b < c is not supported.");
                }
            }

            _depth--;
            return left;
        }

        public void ExpectEnd()
        {
            Skip();
            if (_index < text.Length)
            {
                throw new FormulaSyntaxException("Formula expression has unexpected text.");
            }
        }

        private string? TakeComparison()
        {
            Skip();
            foreach (var op in new[] { "<=", ">=", "<>", "!=", "=", "<", ">" })
            {
                if (string.CompareOrdinal(text, _index, op, 0, op.Length) == 0)
                {
                    _index += op.Length;
                    return op == "!=" ? "<>" : op;
                }
            }

            return null;
        }

        private Node ParseAdditive()
        {
            var left = ParseTerm();
            while (TryTake('+') || TryTake('-'))
            {
                var op = text[_index - 1];
                left = new BinaryNode(left, op, ParseTerm());
            }

            return left;
        }

        private Node ParseTerm()
        {
            var left = ParseFactor();
            while (TryTake('*') || TryTake('/'))
            {
                var op = text[_index - 1];
                left = new BinaryNode(left, op, ParseFactor());
            }

            return left;
        }

        private Node ParseFactor()
        {
            Skip();
            if (TryTake('-'))
            {
                if (++_depth > MaxDepth)
                {
                    throw new FormulaSyntaxException("Formula expression is nested too deeply.");
                }

                var inner = ParseFactor();
                _depth--;
                return new UnaryNode(inner);
            }

            if (TryTake('('))
            {
                var inner = ParseExpression();
                Expect(')', "Formula expression is missing a closing parenthesis.");
                return inner;
            }

            if (TryTake('{'))
            {
                return ParseReference();
            }

            if (_index < text.Length && char.IsAsciiLetter(text[_index]))
            {
                return ParseFunction();
            }

            return ParseNumber();
        }

        private Node ParseFunction()
        {
            var start = _index;
            while (_index < text.Length && char.IsAsciiLetter(text[_index]))
            {
                _index++;
            }

            var name = text[start.._index].ToUpperInvariant();
            Expect('(', $"Formula function {name} must be followed by '('.");
            switch (name)
            {
                case "IF":
                {
                    var condition = ParseExpression();
                    Expect(',', "IF needs three parts: IF(condition, then, else).");
                    var whenTrue = ParseExpression();
                    Expect(',', "IF needs three parts: IF(condition, then, else).");
                    var whenFalse = ParseExpression();
                    Expect(')', "IF is missing a closing parenthesis.");
                    return new IfNode(condition, whenTrue, whenFalse);
                }
                case "ROUND":
                {
                    var value = ParseExpression();
                    Expect(',', "ROUND needs two parts: ROUND(value, digits).");
                    var digits = ParseExpression();
                    Expect(')', "ROUND is missing a closing parenthesis.");
                    return new RoundNode(value, digits);
                }
                case "IFBLANK":
                {
                    var value = ParseExpression();
                    Expect(',', "IFBLANK needs two parts: IFBLANK(value, fallback).");
                    var fallback = ParseExpression();
                    Expect(')', "IFBLANK is missing a closing parenthesis.");
                    return new IfBlankNode(value, fallback);
                }
                case "BLANK":
                    Expect(')', "BLANK takes nothing: BLANK().");
                    return new BlankNode();
                default:
                    throw new FormulaSyntaxException($"Formula function {name} is not supported. Use IF, ROUND, IFBLANK or BLANK.");
            }
        }

        private ReferenceNode ParseReference()
        {
            Skip();
            var start = _index;
            if (_index >= text.Length || !char.IsAsciiLetter(text[_index]))
            {
                throw new FormulaSyntaxException("Formula field reference must start with a letter.");
            }

            _index++;
            while (_index < text.Length &&
                   (char.IsAsciiLetterOrDigit(text[_index]) || text[_index] == '_'))
            {
                _index++;
            }

            var key = text[start.._index];
            Expect('}', "Formula field reference is missing a closing brace.");

            if (!References.Contains(key, StringComparer.Ordinal))
            {
                References.Add(key);
            }

            return new ReferenceNode(key);
        }

        private NumberNode ParseNumber()
        {
            Skip();
            var start = _index;
            while (_index < text.Length && char.IsAsciiDigit(text[_index]))
            {
                _index++;
            }

            if (_index < text.Length && text[_index] == '.')
            {
                _index++;
                var fraction = _index;
                while (_index < text.Length && char.IsAsciiDigit(text[_index]))
                {
                    _index++;
                }

                if (fraction == _index)
                {
                    throw new FormulaSyntaxException("Formula expression has an incomplete number.");
                }
            }

            if (start == _index)
            {
                throw new FormulaSyntaxException("Formula expression must contain numbers or field references.");
            }

            var literal = text[start.._index];
            if (!decimal.TryParse(literal, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
            {
                throw new FormulaSyntaxException("Formula expression has a number that is out of range.");
            }

            return new NumberNode(number);
        }

        private void Expect(char expected, string message)
        {
            if (!TryTake(expected))
            {
                throw new FormulaSyntaxException(message);
            }
        }

        private bool TryTake(char expected)
        {
            Skip();
            if (_index >= text.Length || text[_index] != expected)
            {
                return false;
            }

            _index++;
            return true;
        }

        private void Skip()
        {
            while (_index < text.Length && char.IsWhiteSpace(text[_index]))
            {
                _index++;
            }
        }
    }
}

public enum FormulaFailure
{
    None,
    DivideByZero,
    Overflow,
}

public sealed class FormulaSyntaxException(string message) : Exception(message);
