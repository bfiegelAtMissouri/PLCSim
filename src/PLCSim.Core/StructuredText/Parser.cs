// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.StructuredText;

/// <summary>An error in structured text, with its line (the first is 1).</summary>
public sealed class StructuredTextException(int line, string message) : Exception(message)
{
    public int Line { get; } = line;
}

/// <summary>The kind of value an expression has.</summary>
internal enum ValueKind
{
    Bool,
    Number,
    Text,
}

/// <summary>A value while structured text runs: a BOOL, a number, or characters.</summary>
internal readonly record struct Value(ValueKind Kind, Number Number, string? Text = null)
{
    public static Value Of(bool value) => new(ValueKind.Bool, Number.FromInteger(value ? 1 : 0));

    public static Value Of(Number value) => new(ValueKind.Number, value);

    public static Value Of(string value) => new(ValueKind.Text, default, value);

    public bool IsTrue => 0 != Number.Integer;
}

internal abstract record Node(int Line);

/// <summary>A tag reference.</summary>
internal sealed record Reference(int Line, Operand Operand) : Node(Line);

/// <summary>A number or a string literal.</summary>
internal sealed record Literal(int Line, Value Value) : Node(Line);

/// <summary>An operator or function with one operand.</summary>
internal sealed record Unary(int Line, string Operator, Node Argument) : Node(Line);

internal sealed record Binary(int Line, string Operator, Node Left, Node Right) : Node(Line);

internal abstract record Statement(int Line);

internal sealed record Assignment(int Line, Operand Target, Node Expression, bool Retentive) : Statement(Line);

internal sealed record If(int Line, IReadOnlyList<(Node Condition, IReadOnlyList<Statement> Body)> Arms, IReadOnlyList<Statement> Else) : Statement(Line);

internal sealed record Case(int Line, Node Selector, IReadOnlyList<(IReadOnlyList<(double From, double To)> Values, IReadOnlyList<Statement> Body)> Arms,
    IReadOnlyList<Statement> Else) : Statement(Line);

internal sealed record ForLoop(int Line, Operand Index, Node From, Node To, Node? By, IReadOnlyList<Statement> Body) : Statement(Line);

internal sealed record WhileLoop(int Line, Node Condition, IReadOnlyList<Statement> Body) : Statement(Line);

internal sealed record RepeatLoop(int Line, IReadOnlyList<Statement> Body, Node Until) : Statement(Line);

internal sealed record Exit(int Line) : Statement(Line);

/// <summary>An instruction as a statement, held as the ladder instruction it runs.</summary>
internal sealed record Call(int Line, InstructionElement Element) : Statement(Line);

/// <summary>
/// Reads structured text as 1756-RM018 (Structured Text Programming) describes it: assignments (:= and the non-retentive
/// [:=]), IF, CASE, FOR, WHILE, REPEAT, EXIT, instructions, and the three kinds of comment. Case does not matter.
/// Operations are done in this order: parentheses, functions, **, negation, NOT, then * / MOD, + -, the comparisons
/// &lt; &lt;= &gt; &gt;=, then = &lt;&gt;, &amp; AND, XOR, and OR; equal ones from left to right.
/// </summary>
internal sealed class Parser
{
    private static readonly HashSet<string> Functions =
    [
        "ABS", "ACOS", "ACS", "ASIN", "ASN", "ATAN", "ATN", "COS", "DEG", "LN", "LOG", "RAD", "SIN", "SQRT", "SQR", "TAN", "TRUNC", "TRN",
    ];

    private static readonly HashSet<string> Words =
    [
        "IF", "THEN", "ELSIF", "ELSE", "END_IF", "CASE", "OF", "END_CASE", "FOR", "TO", "BY", "DO", "END_FOR", "WHILE", "END_WHILE", "REPEAT",
        "UNTIL", "END_REPEAT", "EXIT", "AND", "OR", "XOR", "NOT", "MOD", "GOTO", "RETURN",
    ];

    private readonly record struct Token(string Text, int Line, int Start, int End)
    {
        public string Upper => Text.ToUpperInvariant();
    }

    private readonly string text;
    private readonly List<Token> tokens;
    private int position;
    private int loops;

    private Parser(string source)
    {
        text = StripComments(source);
        tokens = Tokenize(text);
    }

    public static IReadOnlyList<Statement> Parse(string source)
    {
        var parser = new Parser(source);
        var statements = parser.Statements();
        return parser.position < parser.tokens.Count
            ? throw parser.Error($"\"{parser.tokens[parser.position].Text}\" is not expected here.")
            : statements;
    }

    /// <summary>Replaces comments by spaces, keeping the line ends, so lines and positions stay the same.</summary>
    internal static string StripComments(string source)
    {
        var result = new StringBuilder(source);
        int line = 1;
        for (int i = 0; i < source.Length; ++i)
        {
            char c = source[i];
            line += '\n' == c ? 1 : 0;
            if ('\'' == c)
            {
                i = EndOfString(source, i, line) - 1;
                continue;
            }
            string? close = source.AsSpan(i).StartsWith("//") ? "\n" : source.AsSpan(i).StartsWith("(*") ? "*)" : source.AsSpan(i).StartsWith("/*") ? "*/" : null;
            if (null == close)
            {
                continue;
            }
            int end = source.IndexOf(close, i + 2, StringComparison.Ordinal);
            if (end < 0 && "\n" != close)
            {
                throw new StructuredTextException(line, $"The comment has no {close}.");
            }
            end = end < 0 ? source.Length : "\n" == close ? end : end + 2;
            for (; i < end; ++i)
            {
                if ('\n' == source[i])
                {
                    ++line;
                }
                else
                {
                    result[i] = ' ';
                }
            }
            --i;
        }
        return result.ToString();
    }

    internal static int EndOfString(string t, int start, int line)
    {
        for (int i = start + 1; i < t.Length && '\n' != t[i]; ++i)
        {
            if ('$' == t[i])
            {
                ++i;
            }
            else if ('\'' == t[i])
            {
                return i + 1;
            }
        }
        throw new StructuredTextException(line, "The string has no closing quote.");
    }

    private static List<Token> Tokenize(string t)
    {
        var tokens = new List<Token>();
        int line = 1;
        int i = 0;
        while (i < t.Length)
        {
            char c = t[i];
            if ('\n' == c)
            {
                ++line;
            }
            if (char.IsWhiteSpace(c))
            {
                ++i;
                continue;
            }
            int start = i;
            char Next(int ahead) => i + ahead < t.Length ? t[i + ahead] : '\0';
            if ('\'' == c)
            {
                i = EndOfString(t, i, line);
            }
            else if (char.IsAsciiDigit(c) || ('.' == c && char.IsAsciiDigit(Next(1))))
            {
                while (i < t.Length && (char.IsAsciiLetterOrDigit(t[i]) || t[i] is '_' or '#' || ('.' == t[i] && '.' != Next(1))))
                {
                    bool exponent = t[i] is 'e' or 'E' && Next(1) is '+' or '-' && !t[start..i].Contains('#', StringComparison.Ordinal);
                    i += exponent ? 2 : 1;
                }
            }
            else if (char.IsAsciiLetter(c) || '_' == c)
            {
                while (i < t.Length)
                {
                    if ('[' == t[i] && !t.AsSpan(i).StartsWith("[:=]"))
                    {
                        int depth = 0;
                        do
                        {
                            depth += '[' == t[i] ? 1 : ']' == t[i] ? -1 : 0;
                            line += '\n' == t[i] ? 1 : 0;
                            ++i;
                        }
                        while (i < t.Length && depth > 0);
                        if (depth > 0)
                        {
                            throw new StructuredTextException(line, "A [ has no ].");
                        }
                    }
                    else if (char.IsAsciiLetterOrDigit(t[i]) || '_' == t[i] || ('.' == t[i] && '.' != Next(1)) || (':' == t[i] && char.IsAsciiLetterOrDigit(Next(1))))
                    {
                        ++i;
                    }
                    else
                    {
                        break;
                    }
                }
            }
            else if (t.AsSpan(i).StartsWith("[:=]"))
            {
                i += 4;
            }
            else if (new[] { ":=", "**", "<>", "<=", ">=", ".." }.Any(pair => t.AsSpan(i).StartsWith(pair)))
            {
                i += 2;
            }
            else if ("+-*/()=<>&,;:".Contains(c, StringComparison.Ordinal))
            {
                ++i;
            }
            else
            {
                throw new StructuredTextException(line, $"\"{c}\" is not allowed here.");
            }
            tokens.Add(new Token(t[start..i], line, start, i));
        }
        return tokens;
    }

    private int Line => position < tokens.Count ? tokens[position].Line : tokens.Count > 0 ? tokens[^1].Line : 1;

    private StructuredTextException Error(string message) => new(Line, message);

    private string? Peek => position < tokens.Count ? tokens[position].Upper : null;

    private bool Accept(string token)
    {
        if (Peek == token)
        {
            ++position;
            return true;
        }
        return false;
    }

    private void Expect(string token)
    {
        if (!Accept(token))
        {
            throw new StructuredTextException(position > 0 ? tokens[position - 1].Line : 1,
                $"{token} is missing{(position < tokens.Count ? $" before \"{tokens[position].Text}\"" : " at the end")}.");
        }
    }

    private List<Statement> Statements()
    {
        var statements = new List<Statement>();
        while (Peek is { } next && next is not ("ELSIF" or "ELSE" or "END_IF" or "END_CASE" or "END_FOR" or "END_WHILE" or "UNTIL" or "END_REPEAT")
            && !StartsCaseArm())
        {
            if (!Accept(";"))
            {
                statements.Add(Statement());
            }
        }
        return statements;
    }

    private int cases;

    /// <summary>True at the values of a CASE's next arm: a number inside a CASE, where no statement starts with one.</summary>
    private bool StartsCaseArm() => cases > 0 && position < tokens.Count && (char.IsAsciiDigit(tokens[position].Text[0]) || "-" == tokens[position].Text);

    private Statement Statement()
    {
        int line = Line;
        switch (Peek)
        {
            case "IF":
                return ParseIf(line);
            case "CASE":
                return ParseCase(line);
            case "FOR":
            {
                ++position;
                var index = Tag();
                Expect(":=");
                var from = Expression();
                Expect("TO");
                var to = Expression();
                var by = Accept("BY") ? Expression() : null;
                Expect("DO");
                var body = Loop();
                Expect("END_FOR");
                Expect(";");
                return new ForLoop(line, index, from, to, by, body);
            }
            case "WHILE":
            {
                ++position;
                var condition = Expression();
                Expect("DO");
                var body = Loop();
                Expect("END_WHILE");
                Expect(";");
                return new WhileLoop(line, condition, body);
            }
            case "REPEAT":
            {
                ++position;
                var body = Loop();
                Expect("UNTIL");
                var until = Expression();
                Accept(";");
                Expect("END_REPEAT");
                Expect(";");
                return new RepeatLoop(line, body, until);
            }
            case "EXIT":
                if (0 == loops)
                {
                    throw Error("EXIT belongs inside a FOR, WHILE, or REPEAT loop.");
                }
                ++position;
                Expect(";");
                return new Exit(line);
        }
        var token = tokens[position];
        if (!char.IsAsciiLetter(token.Text[0]) && '_' != token.Text[0])
        {
            throw Error($"A statement cannot start with \"{token.Text}\".");
        }
        if (position + 1 < tokens.Count && "(" == tokens[position + 1].Text)
        {
            return ParseCall(line);
        }
        var target = Tag();
        bool retentive = !Accept("[:=]");
        if (retentive)
        {
            Expect(":=");
        }
        var expression = Expression();
        Expect(";");
        return new Assignment(line, target, expression, retentive);
    }

    private List<Statement> Loop()
    {
        ++loops;
        int outer = cases;
        cases = 0;
        var body = Statements();
        cases = outer;
        --loops;
        return body;
    }

    private If ParseIf(int line)
    {
        ++position;
        int outer = cases;
        cases = 0;
        var arms = new List<(Node, IReadOnlyList<Statement>)>();
        do
        {
            var condition = Expression();
            Expect("THEN");
            arms.Add((condition, Statements()));
        }
        while (Accept("ELSIF"));
        var otherwise = Accept("ELSE") ? Statements() : [];
        cases = outer;
        Expect("END_IF");
        Expect(";");
        return new If(line, arms, otherwise);
    }

    private Case ParseCase(int line)
    {
        ++position;
        var selector = Expression();
        Expect("OF");
        ++cases;
        var arms = new List<(IReadOnlyList<(double, double)>, IReadOnlyList<Statement>)>();
        while (StartsCaseArm())
        {
            var values = new List<(double, double)>();
            do
            {
                double from = Constant();
                values.Add((from, Accept("..") ? Constant() : from));
            }
            while (Accept(","));
            Expect(":");
            arms.Add((values, Statements()));
        }
        var otherwise = Accept("ELSE") ? Statements() : [];
        --cases;
        Expect("END_CASE");
        Expect(";");
        return new Case(line, selector, arms, otherwise);
    }

    private double Constant()
    {
        bool negative = Accept("-");
        if (position < tokens.Count && TryNumber(tokens[position].Text, out var number))
        {
            ++position;
            return negative ? -number.AsReal : number.AsReal;
        }
        throw Error("A CASE value must be a number.");
    }

    private Call ParseCall(int line)
    {
        string mnemonic = tokens[position].Text;
        position += 2;
        int start = position < tokens.Count ? tokens[position].Start : text.Length;
        var operands = new List<string>();
        int depth = 0;
        for (; position < tokens.Count; ++position)
        {
            string token = tokens[position].Text;
            if (0 == depth && token is "," or ")" && 0 == depth)
            {
                string operand = text[start..tokens[position].Start].Trim();
                if ("," == token || operand.Length > 0 || operands.Count > 0)
                {
                    operands.Add(operand);
                }
                start = tokens[position].End;
                if (")" == token)
                {
                    ++position;
                    Expect(";");
                    return new Call(line, new InstructionElement(mnemonic, operands));
                }
                continue;
            }
            depth += "(" == token ? 1 : ")" == token ? -1 : 0;
        }
        throw new StructuredTextException(line, $"{mnemonic}( has no closing parenthesis.");
    }

    private Operand Tag()
    {
        if (position >= tokens.Count || Words.Contains(tokens[position].Upper) || (!char.IsAsciiLetter(tokens[position].Text[0]) && '_' != tokens[position].Text[0]))
        {
            throw Error($"A tag is expected{(position < tokens.Count ? $", not \"{tokens[position].Text}\"" : "")}.");
        }
        try
        {
            var operand = Operand.Parse(tokens[position].Text);
            ++position;
            return operand;
        }
        catch (OperandException exception)
        {
            throw Error(exception.Message);
        }
    }

    // Expressions, from the last operation done to the first.

    private Node Expression() => LeftToRight(ExclusiveOr, "OR");

    private Node ExclusiveOr() => LeftToRight(And, "XOR");

    private Node And() => LeftToRight(Equality, "AND", "&");

    private Node Equality() => LeftToRight(Relation, "=", "<>");

    private Node Relation() => LeftToRight(Sum, "<", "<=", ">", ">=");

    private Node Sum() => LeftToRight(Product, "+", "-");

    private Node Product() => LeftToRight(Complement, "*", "/", "MOD");

    private Node Complement()
    {
        int line = Line;
        return Accept("NOT") ? new Unary(line, "NOT", Complement()) : Negation();
    }

    private Node Negation()
    {
        int line = Line;
        if (!Accept("-"))
        {
            return LeftToRight(Primary, "**");
        }
        var argument = Negation();
        return argument is Literal { Value: { Kind: ValueKind.Number, Number: var n } }
            ? new Literal(line, Value.Of(n.IsReal ? Number.FromReal(-n.Real) : Number.FromInteger(-n.Integer)))
            : new Unary(line, "-", argument);
    }

    private Node LeftToRight(Func<Node> next, params string[] operators)
    {
        var node = next();
        while (Peek is { } op && operators.Contains(op))
        {
            int line = Line;
            ++position;
            node = new Binary(line, "&" == op ? "AND" : op, node, next());
        }
        return node;
    }

    private Node Primary()
    {
        int line = Line;
        if (Accept("("))
        {
            var inner = Expression();
            Expect(")");
            return inner;
        }
        if (position >= tokens.Count)
        {
            throw Error("The text ends where a value is expected.");
        }
        var token = tokens[position];
        if ('\'' == token.Text[0])
        {
            ++position;
            return new Literal(line, Value.Of(StringText.Unquote(token.Text)));
        }
        if (TryNumber(token.Text, out var number))
        {
            ++position;
            return new Literal(line, Value.Of(number));
        }
        if (Functions.Contains(token.Upper) && position + 1 < tokens.Count && "(" == tokens[position + 1].Text)
        {
            position += 2;
            var argument = Expression();
            Expect(")");
            return new Unary(line, token.Upper, argument);
        }
        if (position + 1 < tokens.Count && "(" == tokens[position + 1].Text && char.IsAsciiLetter(token.Text[0]) && !Words.Contains(token.Upper))
        {
            throw Error($"{token.Text} is not a function; an instruction must be a statement of its own.");
        }
        return new Reference(line, Tag());
    }

    /// <summary>Reads a number, with or without a suffix that gives its type (10L, 10U).</summary>
    private static bool TryNumber(string token, out Number number)
    {
        number = default;
        string t = token.Contains('#', StringComparison.Ordinal) ? token : token.TrimEnd('L', 'l', 'U', 'u');
        if (0 == t.Length || !(char.IsAsciiDigit(t[0]) || '.' == t[0]) || !Operand.TryParseNumber(t, out double value, out bool isReal))
        {
            return false;
        }
        number = isReal ? Number.FromReal(value) : Number.FromInteger(unchecked((int)(long)value));
        return true;
    }

    /// <summary>Changes a tag's name where structured text uses it, outside strings and comments.</summary>
    public static string Rename(string source, Regex use, string to) =>
        Regex.Replace(source, @"'(?:\$.|[^'$\n])*'|//[^\n]*|\(\*.*?\*\)|/\*.*?\*/|[^'/(]+|.", part =>
            part.Value.StartsWith('\'') || part.Value.StartsWith("//", StringComparison.Ordinal) || part.Value.StartsWith("(*", StringComparison.Ordinal)
                || part.Value.StartsWith("/*", StringComparison.Ordinal)
                ? part.Value
                : use.Replace(part.Value, to), RegexOptions.Singleline);
}
