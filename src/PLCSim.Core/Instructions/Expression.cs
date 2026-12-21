// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Data;

namespace PLCSim.Core.Instructions;

/// <summary>
/// An expression in a CPT or CMP instruction, such as <c>(Speed * 2) + Offset</c> or <c>Level &gt;= 50</c>. The
/// operators, functions, and order of operation are those of the Logix 5000 General Instructions reference
/// (1756-RM018, CPT and CMP): parentheses first, then functions (ABS, ACOS, ASIN, ATAN, COS, DEG, BCD_TO, LN, LOG,
/// RAD, SIN, SQRT, TAN, TO_BCD, TRUNC, also under their names before version 36: ACS, ASN, ATN, FRD, SQR, TOD, TRN),
/// then <c>**</c>, then negation and NOT, then <c>*</c>, <c>/</c>, and MOD, then <c>+</c> and <c>-</c>, then AND, XOR,
/// and OR, and last (CMP only) the comparisons <c>=</c>, <c>&lt;&gt;</c>, <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c>, and
/// <c>&gt;=</c>. Where the order is the same, the leftmost operation goes first. The operators RM018 lists that the
/// lab's controller does not offer (ATAN2, IsINF, IsNAN, and the logical <c>&amp;&amp;</c>, <c>||</c>, <c>^^</c>,
/// <c>!</c>) are left out (GAPS.md).
/// </summary>
public sealed class Expression
{
    /// <summary>Functions that make the whole expression REAL (1756-RM018, CPT and CMP: SIN, COS, TAN, ASIN, ACOS,
    /// ATAN, LN, LOG, DEG, RAD).</summary>
    private static readonly HashSet<string> RealFunctions =
        ["ACS", "ACOS", "ASN", "ASIN", "ATN", "ATAN", "COS", "DEG", "LN", "LOG", "RAD", "SIN", "TAN"];

    private static readonly HashSet<string> Functions =
    [
        "ABS", "ACS", "ACOS", "ASN", "ASIN", "ATN", "ATAN", "COS", "DEG", "LN", "LOG", "RAD", "SIN", "SQR", "SQRT", "TAN",
        "TRN", "TRUNC", "FRD", "TOD", "BCD_TO", "TO_BCD",
    ];


    private readonly Node root;
    private readonly bool usesRealFunction;

    private Expression(string text, Node root, List<Operand> operands)
    {
        Text = text;
        this.root = root;
        Operands = operands;
        usesRealFunction = Walk(root).Any(node => node is Call call && RealFunctions.Contains(call.Name));
    }

    public string Text { get; }

    /// <summary>True for one comparison between two operands (A = B), the only expression that can compare STRING
    /// tags.</summary>
    internal bool IsComparisonOfTwoOperands =>
        root is Binary { Left: Value, Right: Value, Operator: "=" or "<>" or "<" or "<=" or ">" or ">=" };

    /// <summary>Set by the verifier when the two operands are STRING tags.</summary>
    internal bool ComparesStrings { get; set; }

    /// <summary>The tags and immediate values in the expression, left to right.</summary>
    public IReadOnlyList<Operand> Operands { get; }

    /// <summary>Parses an expression. Comparisons are accepted only when <paramref name="allowComparisons"/> is
    /// true (CMP).</summary>
    public static Expression Parse(string text, bool allowComparisons)
    {
        var parser = new Parser(text, allowComparisons);
        var node = parser.ParseAll();
        return new Expression(text.Trim(), node, parser.Operands);
    }

    /// <summary>
    /// Evaluates the expression. Every operand converts to REAL when any operand is a REAL, when the expression uses
    /// SIN, COS, TAN, ASIN, ACOS, ATAN, LN, LOG, DEG, or RAD, or (CPT) when the destination is a REAL
    /// (<paramref name="realDestination"/>), as 1756-RM018 says for CPT and CMP; otherwise the expression is computed
    /// with DINT values. An integer result outside the
    /// DINT range, a division by zero, or a REAL result that is not a number sets the overflow status after the result
    /// is stored (<paramref name="overflow"/> receives the reason).
    /// </summary>
    public Number Evaluate(ScanContext context, out string? overflow, bool realDestination = false)
    {
        overflow = null;
        if (ComparesStrings)
        {
            bool match = StringInstruction.Read(context, Operands[0]) is { } a && StringInstruction.Read(context, Operands[1]) is { } b
                && Evaluator.Compare(((Binary)root).Operator, string.CompareOrdinal(a, b), 0);
            return Number.FromInteger(match ? 1 : 0);
        }
        bool real = usesRealFunction || realDestination;
        var values = new Dictionary<Operand, Number>(ReferenceEqualityComparer.Instance);
        foreach (var operand in Operands)
        {
            var value = context.GetNumber(operand);
            values[operand] = value;
            real |= value.IsReal;
        }
        var evaluator = new Evaluator(values);
        if (real)
        {
            double result = evaluator.Real(root);
            overflow = evaluator.Problem ?? (double.IsFinite(result) ? null : $"{Text} has no finite value");
            return Number.FromReal(result);
        }
        long integer = evaluator.Integer(root);
        overflow = evaluator.Problem;
        return Number.FromInteger(integer);
    }

    /// <summary>The value of the expression as an array index, computed with DINT values (1756-RM018, Index Through
    /// Arrays).</summary>
    internal long EvaluateIndex(Func<Operand, long> valueOf)
    {
        var values = new Dictionary<Operand, Number>(ReferenceEqualityComparer.Instance);
        foreach (var operand in Operands)
        {
            values[operand] = Number.FromInteger(valueOf(operand));
        }
        return new Evaluator(values).Integer(root);
    }

    private static IEnumerable<Node> Walk(Node node)
    {
        yield return node;
        var children = node switch
        {
            Unary unary => [unary.Argument],
            Call call => [call.Argument],
            Binary binary => [binary.Left, binary.Right],
            _ => Array.Empty<Node>(),
        };
        foreach (var child in children.SelectMany(Walk))
        {
            yield return child;
        }
    }

    private abstract record Node;

    private sealed record Value(Operand Operand) : Node;

    private sealed record Unary(string Operator, Node Argument) : Node;

    private sealed record Call(string Name, Node Argument) : Node;

    private sealed record Binary(string Operator, Node Left, Node Right) : Node;

    private sealed class Parser(string text, bool allowComparisons)
    {
        private readonly List<string> tokens = Tokenize(text);
        private int position;

        public List<Operand> Operands { get; } = [];

        public Node ParseAll()
        {
            if (0 == tokens.Count)
            {
                throw new OperandException("The expression is empty.");
            }
            var node = Comparison();
            if (position < tokens.Count)
            {
                throw new OperandException($"Unexpected \"{tokens[position]}\" in the expression.");
            }
            return node;
        }

        private string? Peek => position < tokens.Count ? tokens[position] : null;

        private bool Accept(string token)
        {
            if (null != Peek && string.Equals(Peek, token, StringComparison.OrdinalIgnoreCase))
            {
                ++position;
                return true;
            }
            return false;
        }

        /// <summary>The comparisons, last in the order of operation (1756-RM018, CMP), and allowed in CMP only.</summary>
        private Node Comparison()
        {
            var node = Or();
            while (Peek is "=" or "<>" or "<" or "<=" or ">" or ">=")
            {
                if (!allowComparisons)
                {
                    throw new OperandException($"A comparison ({Peek}) is allowed in CMP, not in CPT.");
                }
                string op = tokens[position++];
                node = new Binary(op, node, Or());
            }
            return node;
        }

        private Node Or() => LeftToRight(Xor, "OR");

        private Node Xor() => LeftToRight(And, "XOR");

        private Node And() => LeftToRight(Additive, "AND");

        private Node Additive() => LeftToRight(Multiplicative, "+", "-");

        private Node Multiplicative() => LeftToRight(Negation, "*", "/", "MOD");

        private Node Negation()
        {
            if (Accept("-"))
            {
                return new Unary("-", Negation());
            }
            if (Accept("NOT"))
            {
                return new Unary("NOT", Negation());
            }

            return Power();
        }

        private Node Power()
        {
            var node = Primary();
            while (Accept("**"))
            {
                node = new Binary("**", node, Primary());
            }
            return node;
        }

        private Node Primary()
        {
            string token = Peek ?? throw new OperandException("The expression ends where a value is expected.");
            if ("(" == token)
            {
                ++position;
                var inner = Comparison();
                Expect(")");
                return inner;
            }
            string upper = token.ToUpperInvariant();
            if (Functions.Contains(upper))
            {
                ++position;
                Expect("(");
                var argument = Comparison();
                Expect(")");
                return new Call(upper, argument);
            }
            if (token is "+" or "-" or "*" or "/" or "**" or ")" or "=" or "<>" or "<" or "<=" or ">" or ">="
                || upper is "MOD" or "AND" or "OR" or "XOR" or "NOT")
            {
                throw new OperandException($"A value is expected before \"{token}\" in the expression.");
            }
            ++position;
            var operand = Operand.Parse(token);
            Operands.Add(operand);
            return new Value(operand);
        }

        private Node LeftToRight(Func<Node> next, params string[] operators)
        {
            var node = next();
            while (true)
            {
                string? op = operators.FirstOrDefault(Accept);
                if (null == op)
                {
                    return node;
                }
                node = new Binary(op, node, next());
            }
        }

        private void Expect(string token)
        {
            if (!Accept(token))
            {
                throw new OperandException($"\"{token}\" is missing in the expression.");
            }
        }

        private static List<string> Tokenize(string text)
        {
            var tokens = new List<string>();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c))
                {
                    ++i;
                    continue;
                }
                int start = i;
                if (char.IsAsciiDigit(c) || ('.' == c && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1])))
                {
                    // A number: decimal, REAL with exponent, or radix (16#FF).
                    while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '.' or '_' or '#'))
                    {
                        if (text[i] is 'e' or 'E' && i + 1 < text.Length && text[i + 1] is '+' or '-'
                            && !text[start..i].Contains('#', StringComparison.Ordinal))
                        {
                            i += 2;
                            continue;
                        }
                        ++i;
                    }
                }
                else if (char.IsAsciiLetter(c) || '_' == c)
                {
                    // A name: a tag reference with members, bits, indexes, and module colons, or a keyword.
                    while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '_' or ':' or '.' or '['))
                    {
                        if ('[' == text[i])
                        {
                            int depth = 0;
                            do
                            {
                                depth += '[' == text[i] ? 1 : ']' == text[i] ? -1 : 0;
                                ++i;
                            }
                            while (i < text.Length && depth > 0);
                            continue;
                        }
                        ++i;
                    }
                }
                else if (new[] { "**", "<>", "<=", ">=" }.Any(pair => text[i..].StartsWith(pair, StringComparison.Ordinal)))
                {
                    i += 2;
                }
                else if ("+-*/()=<>".Contains(c, StringComparison.Ordinal))
                {
                    ++i;
                }
                else if (c is '!' || new[] { "&&", "||", "^^" }.Any(pair => text[i..].StartsWith(pair, StringComparison.Ordinal)))
                {
                    // Studio 5000 38 refuses these for the lab 1769-L16ER too (lab check T19).
                    throw new OperandException("This controller does not have the operators &&, ||, ^^, and !; use AND, OR, XOR, and NOT.");
                }
                else
                {
                    throw new OperandException($"\"{c}\" is not allowed in an expression.");
                }
                tokens.Add(text[start..i]);
            }
            return tokens;
        }
    }

    private sealed class Evaluator(Dictionary<Operand, Number> values)
    {
        /// <summary>The first overflow or division by zero met, for the overflow status.</summary>
        public string? Problem { get; private set; }

        private void Report(string problem) => Problem ??= problem;

        /// <summary>TO_BCD in an expression: as the TO_BCD instruction, a value outside 0 to 99,999,999 is an overflow,
        /// giving 0 for a negative value and 16#9999_9999 for one too large.</summary>
        private long BcdOf(long value)
        {
            if (value is < 0 or > Bcd.Largest)
            {
                Report($"TO_BCD({value.ToString(CultureInfo.InvariantCulture)}) is outside 0 to 99,999,999");
                return value < 0 ? 0 : unchecked((int)Bcd.AllNines);
            }
            return Bcd.From(value);
        }

        public long Integer(Node node)
        {
            switch (node)
            {
                case Value value:
                    // Immediate values are 32 bits (16#FFFF_FFFF is -1).
                    return unchecked((int)values[value.Operand].Integer);
                case Unary { Operator: "-" } unary:
                    return Wrap(-Integer(unary.Argument), "negation");
                case Unary unary:
                    return ~(int)Integer(unary.Argument);
                case Call call:
                    long argument = Integer(call.Argument);
                    return call.Name switch
                    {
                        "ABS" => Wrap(Math.Abs(argument), "ABS"),
                        "SQR" or "SQRT" => (long)Math.Sqrt(Math.Abs((double)argument)),
                        "DEG" => (long)(argument * 180.0 / Math.PI),
                        "RAD" => (long)(argument * Math.PI / 180.0),
                        "TOD" or "TO_BCD" => BcdOf(argument),
                        "FRD" or "BCD_TO" => Bcd.To(argument & 0xFFFF_FFFF),
                        _ => argument, // TRN and TRUNC of an integer
                    };
                case Binary binary:
                    long a = Integer(binary.Left);
                    long b = Integer(binary.Right);
                    switch (binary.Operator)
                    {
                        case "+": return Wrap(a + b, "+");
                        case "-": return Wrap(a - b, "-");
                        case "*": return Wrap(a * b, "*");
                        case "/" or "MOD" when 0 == b:
                            Report($"division by 0 ({binary.Operator})");
                            return a;
                        case "/": return Wrap(a / b, "/");
                        case "MOD": return a % b;
                        case "**": return Wrap(IntegerPower(a, b), "**");
                        case "AND": return (int)a & (int)b;
                        case "OR": return (int)a | (int)b;
                        case "XOR": return (int)a ^ (int)b;
                        default: return Compare(binary.Operator, a, b) ? 1 : 0;
                    }
                default:
                    throw new InvalidOperationException();
            }
        }

        public double Real(Node node)
        {
            switch (node)
            {
                case Value value:
                    return values[value.Operand].AsReal;
                case Unary { Operator: "-" } unary:
                    return -Real(unary.Argument);
                case Unary unary:
                    return ~ToDint(Real(unary.Argument));
                case Call call:
                    double x = Real(call.Argument);
                    double result = call.Name switch
                    {
                        "ABS" => Math.Abs(x),
                        "ACS" or "ACOS" => Math.Acos(x),
                        "ASN" or "ASIN" => Math.Asin(x),
                        "ATN" or "ATAN" => Math.Atan(x),
                        "COS" => Math.Cos(x),
                        "DEG" => x * 180.0 / Math.PI,
                        "LN" => x > 0 ? Math.Log(x) : double.NaN,
                        "LOG" => x > 0 ? Math.Log10(x) : double.NaN,
                        "RAD" => x * Math.PI / 180.0,
                        "SIN" => Math.Sin(x),
                        "SQR" or "SQRT" => Math.Sqrt(Math.Abs(x)),
                        "TAN" => Math.Tan(x),
                        "TOD" or "TO_BCD" => BcdOf(ToDint(x)),
                        "FRD" or "BCD_TO" => Bcd.To(ToDint(x) & 0xFFFF_FFFF),
                        _ => Math.Truncate(x), // TRN and TRUNC
                    };
                    if (double.IsNaN(result))
                    {
                        Report($"{call.Name}({x.ToString(CultureInfo.InvariantCulture)}) has no value");
                    }
                    return result;
                case Binary binary:
                    double a = Real(binary.Left);
                    double b = Real(binary.Right);
                    switch (binary.Operator)
                    {
                        case "+": return a + b;
                        case "-": return a - b;
                        case "*": return a * b;
                        case "/" or "MOD" when 0 == b:
                            Report($"division by 0 ({binary.Operator})");
                            return "/" == binary.Operator ? a / b : double.NaN;
                        case "/": return a / b;
                        case "MOD": return a - Math.Truncate(a / b) * b;
                        case "**":
                            double power = RealPower(a, b);
                            if (double.IsNaN(power))
                            {
                                Report("a negative number raised to a fractional power");
                            }
                            return power;
                        case "AND": return ToDint(a) & ToDint(b);
                        case "OR": return ToDint(a) | ToDint(b);
                        case "XOR": return ToDint(a) ^ ToDint(b);
                        default: return Compare(binary.Operator, a, b) ? 1 : 0;
                    }
                default:
                    throw new InvalidOperationException();
            }
        }

        private long Wrap(long value, string what)
        {
            int wrapped = unchecked((int)value);
            if (wrapped != value)
            {
                Report($"{what} gives {value}, outside the DINT range");
            }
            return wrapped;
        }

        private static int ToDint(double value) => unchecked((int)(long)Math.Round(value, MidpointRounding.ToEven));

        public static bool Compare<T>(string op, T a, T b) where T : IComparable<T> => op switch
        {
            "=" => 0 == a.CompareTo(b),
            "<>" => 0 != a.CompareTo(b),
            "<" => a.CompareTo(b) < 0,
            "<=" => a.CompareTo(b) <= 0,
            ">" => a.CompareTo(b) > 0,
            _ => a.CompareTo(b) >= 0,
        };
    }

    /// <summary>X to the power Y with integers, as XPY describes it: X**0 is 1 and 0**Y is 0. A negative exponent
    /// truncates the fractional result toward zero (see GAPS.md).</summary>
    internal static long IntegerPower(long x, long y)
    {
        if (0 == y)
        {
            return 1;
        }
        if (0 == x)
        {
            return 0;
        }
        double result = Math.Truncate(Math.Pow(x, y));
        return result is >= long.MinValue and <= long.MaxValue ? (long)result : long.MaxValue;
    }

    /// <summary>X to the power Y with REAL values: X**0 is 1, 0**Y is 0, and a negative X with a fractional Y has no
    /// value (NaN), which the caller reports as a minor fault.</summary>
    internal static double RealPower(double x, double y)
    {
        if (0 == y)
        {
            return 1;
        }
        if (0 == x)
        {
            return 0;
        }
        return x < 0 && y != Math.Truncate(y) ? double.NaN : Math.Pow(x, y);
    }
}
