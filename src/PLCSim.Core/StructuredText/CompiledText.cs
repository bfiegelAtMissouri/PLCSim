// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.StructuredText;

/// <summary>Structured text that has been checked and can run, in the language of either controller family.</summary>
internal interface ICompiledText
{
    /// <summary>The text this was made from.</summary>
    string Source { get; }

    void Prescan(ScanContext context);

    /// <summary>Runs the text once.</summary>
    void Run(ScanContext context, string where);
}

/// <summary>
/// A structured text routine ready to run. Statements run in order; the ones inside a construct run only when its
/// condition chooses them, and an instruction runs as if its rung were true (1756-RM018, Structured Text Programming).
/// The math status flags are not changed. A loop that does not end is the watchdog fault.
/// </summary>
internal sealed class CompiledText : ICompiledText
{
    /// <summary>The instructions structured text may use, besides Add-On Instructions. The others are only for ladder, or
    /// PLCSim does not have their structured text form (GAPS.md).</summary>
    public static readonly HashSet<string> Instructions =
    [
        "COP", "CPS", "SIZE", "SRT", "JSR", "SBR", "RET", "TND", "EVENT", "GSV", "SSV", "IOT", "UID", "UIE", "PID", "SWPB", "CONCAT", "DELETE", "FIND",
        "INSERT", "MID", "DTOS", "RTOS", "STOD", "STOR", "UPPER", "LOWER", "TONR", "TOFR", "RTOR", "CTUD", "OSRI", "OSFI",
        "ALMA", "ALMD", "BTDT", "MVMT",
    ];

    private readonly IReadOnlyList<Statement> statements;

    private CompiledText(IReadOnlyList<Statement> statements, string source)
    {
        this.statements = statements;
        Source = source;
    }

    /// <summary>The text this was made from.</summary>
    public string Source { get; }

    // Checking ----------------------------------------------------------------------------------------------------

    /// <summary>Reads and checks a routine's text. Returns null with the errors when it has any.</summary>
    public static CompiledText? Compile(string source, Program program, Controller controller, List<(int Line, string Message)> errors)
    {
        IReadOnlyList<Statement> statements;
        try
        {
            statements = Parser.Parse(source);
        }
        catch (StructuredTextException exception)
        {
            errors.Add((exception.Line, exception.Message));
            return null;
        }
        int before = errors.Count;
        new Checker(program, controller, errors).Check(statements);
        return errors.Count == before ? new CompiledText(statements, source) : null;
    }

    private sealed class Checker(Program program, Controller controller, List<(int Line, string Message)> errors)
    {
        public void Check(IEnumerable<Statement> list)
        {
            foreach (var statement in list)
            {
                try
                {
                    Check(statement);
                }
                catch (StructuredTextException exception)
                {
                    errors.Add((exception.Line, exception.Message));
                }
            }
        }

        private void Check(Statement statement)
        {
            switch (statement)
            {
                case Assignment assignment:
                    var target = Place(assignment.Line, assignment.Target);
                    var wanted = KindOf(assignment.Line, assignment.Target.Text, target);
                    var given = KindOf(assignment.Expression);
                    bool oneOrZero = ValueKind.Bool == wanted && assignment.Expression is Literal { Value: { Kind: ValueKind.Number, Number: { IsReal: false, Integer: 0 or 1 } } };
                    if (wanted != given && !oneOrZero)
                    {
                        throw new StructuredTextException(assignment.Line, $"{assignment.Target.Text} is a {Name(wanted)}, and the expression is a {Name(given)}.");
                    }
                    break;
                case If choice:
                    foreach (var (condition, body) in choice.Arms)
                    {
                        Condition(condition);
                        Check(body);
                    }
                    Check(choice.Else);
                    break;
                case Case choice:
                    Numeric(choice.Selector);
                    choice.Arms.ToList().ForEach(arm => Check(arm.Body));
                    Check(choice.Else);
                    break;
                case ForLoop loop:
                    if (Place(loop.Line, loop.Index) is not { IsBoolean: false, Type: AtomicType { IsInteger: true } })
                    {
                        throw new StructuredTextException(loop.Line, $"{loop.Index.Text} must be a SINT, INT, or DINT to count a FOR loop.");
                    }
                    Numeric(loop.From);
                    Numeric(loop.To);
                    if (null != loop.By)
                    {
                        Numeric(loop.By);
                    }
                    Check(loop.Body);
                    break;
                case WhileLoop loop:
                    Condition(loop.Condition);
                    Check(loop.Body);
                    break;
                case RepeatLoop loop:
                    Check(loop.Body);
                    Condition(loop.Until);
                    break;
                case Call call:
                    var element = call.Element;
                    if (!Instructions.Contains(element.Mnemonic) && null == controller.UserTypes.FindAddOn(element.Mnemonic))
                    {
                        throw new StructuredTextException(call.Line, $"{element.Mnemonic} is not an instruction PLCSim has for structured text.");
                    }
                    if ("SRT" == element.Mnemonic && 3 == element.OperandTexts.Count)
                    {
                        element.OperandTexts.AddRange(["0", "0"]); // ladder's Length and Position, which are the control's members
                    }
                    if (Verifier.Check(element, program, controller, inStructuredText: true) is { } problem)
                    {
                        throw new StructuredTextException(call.Line, problem);
                    }
                    break;
            }
        }

        private void Condition(Node node)
        {
            if (ValueKind.Bool != KindOf(node))
            {
                throw new StructuredTextException(node.Line, "The condition must be a BOOL expression.");
            }
        }

        private void Numeric(Node node)
        {
            if (ValueKind.Number != KindOf(node))
            {
                throw new StructuredTextException(node.Line, "This must be a numeric expression.");
            }
        }

        private static string Name(ValueKind kind) => kind switch { ValueKind.Bool => "BOOL", ValueKind.Text => "string", _ => "number" };

        private DataRef Place(int line, Operand operand)
        {
            try
            {
                return operand.Resolve(program.Tags, controller.VisibleTo(program));
            }
            catch (OperandException exception) when (0 != exception.FaultType)
            {
                // An index out of range now may be in range when the routine runs; the element's type is what matters here.
                return Operand.Parse(System.Text.RegularExpressions.Regex.Replace(operand.Text, @"\[[^\[\]]*(\[[^\[\]]*\][^\[\]]*)*\]",
                    index => "[" + string.Join(',', index.Value.Split(',').Select(_ => "0")) + "]")).Resolve(program.Tags, controller.VisibleTo(program));
            }
            catch (OperandException exception)
            {
                throw new StructuredTextException(line, exception.Message);
            }
        }

        private static ValueKind KindOf(int line, string text, DataRef place) => place.IsBoolean ? ValueKind.Bool
            : place.IsString ? ValueKind.Text
            : place.Type is AtomicType ? ValueKind.Number
            : throw new StructuredTextException(line, $"{text} is a {place.Type}, which has no single value.");

        private ValueKind KindOf(Node node)
        {
            switch (node)
            {
                case Literal literal:
                    return literal.Value.Kind;
                case Reference reference:
                    return KindOf(reference.Line, reference.Operand.Text, Place(reference.Line, reference.Operand));
                case Unary { Operator: "NOT" } unary:
                    var argument = KindOf(unary.Argument);
                    return ValueKind.Text != argument ? argument : throw new StructuredTextException(node.Line, "NOT does not work on strings.");
                case Unary unary:
                    Numeric(unary.Argument);
                    return ValueKind.Number;
                case Binary binary:
                    var left = KindOf(binary.Left);
                    var right = KindOf(binary.Right);
                    bool logical = binary.Operator is "AND" or "OR" or "XOR";
                    bool compares = binary.Operator is "=" or "<>" or "<" or "<=" or ">" or ">=";
                    if (left != right && compares && (IsBit(binary.Left, left) && IsBit(binary.Right, right)))
                    {
                        return ValueKind.Bool; // Flag = 1
                    }
                    if (left != right || (logical && ValueKind.Text == left) || (!logical && !compares && ValueKind.Number != left))
                    {
                        throw new StructuredTextException(node.Line, $"{binary.Operator} does not work on a {Name(left)} and a {Name(right)}.");
                    }
                    return compares ? ValueKind.Bool : left;
                default:
                    throw new InvalidOperationException();
            }
        }

        private static bool IsBit(Node node, ValueKind kind) =>
            ValueKind.Bool == kind || node is Literal { Value: { Kind: ValueKind.Number, Number: { IsReal: false, Integer: 0 or 1 } } };
    }

    // Running -----------------------------------------------------------------------------------------------------

    /// <summary>Prescan: every instruction prescans, whatever conditions it stands in, and the targets of non-retentive
    /// assignments are cleared.</summary>
    public void Prescan(ScanContext context) => Prescan(context, statements);

    private static void Prescan(ScanContext context, IEnumerable<Statement> list)
    {
        foreach (var statement in list)
        {
            try
            {
                switch (statement)
                {
                    case Assignment { Retentive: false } assignment:
                        var place = context.Resolve(assignment.Target);
                        if (place.IsString)
                        {
                            place.SetText("");
                        }
                        else if (place.IsReal)
                        {
                            place.SetReal(0);
                        }
                        else
                        {
                            place.SetInteger(0);
                        }
                        break;
                    case Call call:
                        call.Element.Definition!.Prescan(context, call.Element);
                        break;
                    case If choice:
                        choice.Arms.ToList().ForEach(arm => Prescan(context, arm.Body));
                        Prescan(context, choice.Else);
                        break;
                    case Case choice:
                        choice.Arms.ToList().ForEach(arm => Prescan(context, arm.Body));
                        Prescan(context, choice.Else);
                        break;
                    case ForLoop loop:
                        Prescan(context, loop.Body);
                        break;
                    case WhileLoop loop:
                        Prescan(context, loop.Body);
                        break;
                    case RepeatLoop loop:
                        Prescan(context, loop.Body);
                        break;
                }
            }
            catch (MajorFaultException exception) when (exception.Fault is { Type: 4, Code: 20 or 83 })
            {
                // Array faults are ignored during prescan, as in ladder.
            }
        }
    }

    /// <summary>Runs the routine once.</summary>
    public void Run(ScanContext context, string where)
    {
        var status = context.Controller.Status;
        var flags = (status.N, status.Z, status.V, status.C);
        try
        {
            Run(context, statements, where);
        }
        finally
        {
            (status.N, status.Z, status.V, status.C) = flags;
        }
    }

    /// <summary>Runs statements. Returns true when an EXIT left the innermost loop.</summary>
    private static bool Run(ScanContext context, IReadOnlyList<Statement> list, string where)
    {
        int addOns = context.AddOnDepth;
        foreach (var statement in list)
        {
            context.Where = $"{where} line {statement.Line}";
            try
            {
                if (Run(context, statement, where))
                {
                    return true;
                }
            }
            catch (MajorFaultException exception) when (0 == addOns && !exception.Offered)
            {
                if (!context.Controller.Clears(exception))
                {
                    throw;
                }
                // A fault routine cleared the fault: go on with the next statement.
            }
            if (context.Returning || context.Breaking)
            {
                return false;
            }
        }
        return false;
    }

    private static bool Run(ScanContext context, Statement statement, string where)
    {
        switch (statement)
        {
            case Assignment assignment:
                Assign(context, assignment);
                return false;
            case Call call:
                if ("SRT" == call.Element.Mnemonic)
                {
                    // Ladder's SRT sorts when its rung goes true; structured text sorts each time.
                    call.Element.Definition!.Execute(context, call.Element, false);
                }
                call.Element.Definition!.Execute(context, call.Element, true);
                return false;
            case Exit:
                return true;
            case If choice:
                foreach (var (condition, body) in choice.Arms)
                {
                    if (Evaluate(context, condition).IsTrue)
                    {
                        return Run(context, body, where);
                    }
                }
                return Run(context, choice.Else, where);
            case Case choice:
                double selector = Evaluate(context, choice.Selector).Number.AsReal;
                foreach (var (values, body) in choice.Arms)
                {
                    if (values.Any(range => selector >= range.From && selector <= range.To))
                    {
                        return Run(context, body, where);
                    }
                }
                return Run(context, choice.Else, where);
            case ForLoop loop:
                context.Resolve(loop.Index).SetInteger(Integer(context, loop.From));
                while (true)
                {
                    context.Controller.CountRung();
                    long step = null == loop.By ? 1 : Integer(context, loop.By);
                    long last = Integer(context, loop.To);
                    long index = context.Resolve(loop.Index).GetInteger();
                    if ((step < 0 ? index < last : index > last) || Run(context, loop.Body, where) || context.Returning || context.Breaking)
                    {
                        return false;
                    }
                    var place = context.Resolve(loop.Index);
                    place.SetInteger(place.GetInteger() + step);
                }
            case WhileLoop loop:
                while (Evaluate(context, loop.Condition).IsTrue)
                {
                    context.Controller.CountRung();
                    if (Run(context, loop.Body, where) || context.Returning || context.Breaking)
                    {
                        break;
                    }
                }
                return false;
            case RepeatLoop loop:
                do
                {
                    context.Controller.CountRung();
                    if (Run(context, loop.Body, where) || context.Returning || context.Breaking)
                    {
                        break;
                    }
                }
                while (!Evaluate(context, loop.Until).IsTrue);
                return false;
            default:
                throw new InvalidOperationException();
        }
    }

    private static long Integer(ScanContext context, Node node)
    {
        var value = Evaluate(context, node).Number;
        return value.IsReal ? ToDint(value.Real) : value.Integer;
    }

    private static void Assign(ScanContext context, Assignment assignment)
    {
        var value = Evaluate(context, assignment.Expression);
        var place = context.Resolve(assignment.Target);
        if (ValueKind.Text == value.Kind)
        {
            if (value.Text!.Length > place.StringSize)
            {
                context.Minor(4, 51, $"{assignment.Target.Text} holds {place.StringSize} characters, not {value.Text.Length}.");
            }
            place.SetText(value.Text);
            return;
        }
        if (place.IsBoolean)
        {
            place.SetBool(value.IsTrue);
            return;
        }
        context.Store(assignment.Target, value.Number);
    }

    private static Value Evaluate(ScanContext context, Node node)
    {
        switch (node)
        {
            case Literal literal:
                return literal.Value;
            case Reference reference:
                var place = context.Resolve(reference.Operand);
                return place.IsBoolean ? Value.Of(place.GetBool())
                    : place.IsString ? Value.Of(place.GetText() ?? "")
                    : Value.Of(place.IsReal ? Number.FromReal(place.GetReal()) : Number.FromInteger(place.GetInteger()));
            case Unary { Operator: "NOT" } unary:
                var operand = Evaluate(context, unary.Argument);
                return ValueKind.Bool == operand.Kind ? Value.Of(!operand.IsTrue) : Value.Of(Number.FromInteger(~AsDint(operand.Number)));
            case Unary unary:
                return Value.Of(Function(context, unary.Operator, Evaluate(context, unary.Argument).Number));
            case Binary binary:
                return Operate(context, binary.Operator, Evaluate(context, binary.Left), Evaluate(context, binary.Right));
            default:
                throw new InvalidOperationException();
        }
    }

    private static int ToDint(double value) => unchecked((int)(long)Math.Round(value, MidpointRounding.ToEven));

    private static int AsDint(Number value) => value.IsReal ? ToDint(value.Real) : unchecked((int)value.Integer);

    private static Number Function(ScanContext context, string name, Number x)
    {
        double value = x.AsReal;
        switch (name)
        {
            case "-":
                return x.IsReal ? Number.FromReal(-value) : Wrap(context, -x.Integer, "negation");
            case "ABS":
                return x.IsReal ? Number.FromReal(Math.Abs(value)) : Wrap(context, Math.Abs(x.Integer), "ABS");
            case "TRUNC" or "TRN":
                return x.IsReal ? Wrap(context, (long)Math.Truncate(value), "TRUNC") : x;
            case "SQRT" or "SQR":
                return x.IsReal ? Number.FromReal(Math.Sqrt(Math.Abs(value))) : Number.FromInteger((long)Math.Sqrt(Math.Abs(value)));
        }
        double result = name switch
        {
            "ACOS" or "ACS" => Math.Acos(value),
            "ASIN" or "ASN" => Math.Asin(value),
            "ATAN" or "ATN" => Math.Atan(value),
            "COS" => Math.Cos(value),
            "DEG" => value * 180.0 / Math.PI,
            "LN" => Math.Log(value),
            "LOG" => Math.Log10(value),
            "RAD" => value * Math.PI / 180.0,
            "SIN" => Math.Sin(value),
            _ => Math.Tan(value),
        };
        if (!double.IsFinite(result))
        {
            context.Overflow($"{name}({x}) has no finite value");
        }
        return Number.FromReal(result);
    }

    private static Number Wrap(ScanContext context, long value, string what)
    {
        int wrapped = unchecked((int)value);
        if (wrapped != value)
        {
            context.Overflow($"{what} gives {value}, outside the DINT range");
        }
        return Number.FromInteger(wrapped);
    }

    /// <summary>One operation. It is done with REAL values when either side is a REAL, and with DINT values
    /// otherwise.</summary>
    private static Value Operate(ScanContext context, string op, Value a, Value b)
    {
        if (op is "=" or "<>" or "<" or "<=" or ">" or ">=")
        {
            int order = ValueKind.Text == a.Kind ? string.CompareOrdinal(a.Text, b.Text) : 0;
            double x = a.Number.AsReal;
            double y = b.Number.AsReal;
            if (ValueKind.Text == a.Kind)
            {
                (x, y) = (order, 0);
            }
            return Value.Of(op switch { "=" => x == y, "<>" => x != y, "<" => x < y, "<=" => x <= y, ">" => x > y, _ => x >= y });
        }
        if (ValueKind.Bool == a.Kind)
        {
            return Value.Of(op switch { "AND" => a.IsTrue && b.IsTrue, "OR" => a.IsTrue || b.IsTrue, _ => a.IsTrue != b.IsTrue });
        }
        if (op is "AND" or "OR" or "XOR")
        {
            int left = AsDint(a.Number);
            int right = AsDint(b.Number);
            return Value.Of(Number.FromInteger(op switch { "AND" => left & right, "OR" => left | right, _ => left ^ right }));
        }
        if (a.Number.IsReal || b.Number.IsReal)
        {
            double x = a.Number.AsReal;
            double y = b.Number.AsReal;
            double result = op switch
            {
                "+" => x + y,
                "-" => x - y,
                "*" => x * y,
                "/" => x / y,
                "MOD" => x - Math.Truncate(x / y) * y,
                _ => Expression.RealPower(x, y),
            };
            if (!double.IsFinite(result))
            {
                context.Overflow($"{a.Number} {op} {b.Number} has no finite value");
            }
            return Value.Of(Number.FromReal(result));
        }
        long i = a.Number.Integer;
        long j = b.Number.Integer;
        if (op is "/" or "MOD" && 0 == j)
        {
            context.Overflow($"division by 0 ({op})");
            return a; // as in CPT (lab check T14)
        }
        return Value.Of(Wrap(context, op switch
        {
            "+" => i + j,
            "-" => i - j,
            "*" => i * j,
            "/" => i / j,
            "MOD" => i % j,
            _ => Expression.IntegerPower(i, j),
        }, op));
    }
}
