// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;
using PLCSim.Core.StructuredText;

namespace PLCSim.Core.Micro800;

/// <summary>
/// Structured text of a Micro800 program: assignments, IF, CASE, FOR, WHILE, REPEAT, EXIT, RETURN, calls of function block
/// instances with their inputs in order (<c>Wait(Go, T#3s);</c>, then <c>Wait.Q</c>), and functions in expressions
/// (<c>ANY_TO_REAL(Count)</c>). Unlike Logix's, it does not convert types: both sides of an operator, and of an assignment,
/// must have one. Operations are done in this order: parentheses, functions, negation and NOT, * / MOD, + -, the comparisons
/// &lt; &lt;= &gt; &gt;=, = &lt;&gt;, AND, XOR, OR. 2080-RM001 gives the calls but not the order (GAPS.md).
/// </summary>
internal sealed class MicroText : ICompiledText
{
    private enum Flow
    {
        Next,
        Exit,
        Return,
    }

    private delegate Flow Step(ScanContext context);

    /// <summary>An expression: its type, or null for a whole number that takes the type of what it is used with.</summary>
    private sealed record Term(int Line, DataType? Type, Func<ScanContext, Number> Value, Number? Constant = null, Operand? Place = null)
    {
        /// <summary>The characters of a STRING expression.</summary>
        public Func<ScanContext, string>? Text { get; init; }

        /// <summary>The variable or whole array given to a block that works on the variable itself (COP).</summary>
        public string? Name { get; init; }
    }

    private readonly Step body;

    private MicroText(string source, Step body)
    {
        Source = source;
        this.body = body;
    }

    public string Source { get; }

    /// <summary>A Micro800 has no prescan.</summary>
    public void Prescan(ScanContext context)
    {
    }

    public void Run(ScanContext context, string where)
    {
        string outer = this.where;
        this.where = where;
        body(context);
        this.where = outer;
    }

    private string where = "";

    public static ICompiledText? Compile(string source, Program program, Controller controller, List<(int Line, string Message)> errors)
    {
        try
        {
            MicroText? text = null;
            var reader = new Reader(source, program, controller, errors, () => text!.where);
            var body = reader.All();
            text = new MicroText(source, body);
            return 0 == errors.Count ? text : null;
        }
        catch (StructuredTextException exception)
        {
            errors.Add((exception.Line, exception.Message));
            return null;
        }
    }

    /// <summary>The type of an expression, or null when it has an error or is a whole number of no certain type.</summary>
    public static DataType? TypeOf(string expression, Program program, Controller controller)
    {
        try
        {
            return new Reader(expression, program, controller, [], () => "").Only().Type;
        }
        catch (StructuredTextException)
        {
            return null;
        }
    }

    /// <summary>Works out an expression now, to show its value: null when it has none. Its text must change nothing.</summary>
    public static Func<string?>? Watch(string expression, Program program, Controller controller)
    {
        try
        {
            var term = new Reader(expression, program, controller, [], () => "").Only();
            var type = term.Type;
            return () =>
            {
                var (outer, where) = (controller.Context.Program, controller.Context.Where);
                controller.Context.Program = program;
                try
                {
                    var value = term.Value(controller.Context);
                    return null != term.Text ? StringText.Quote(term.Text(controller.Context)) : ReferenceEquals(type, AtomicType.Bool) ? (0 != value.Integer ? "TRUE" : "FALSE") : ReferenceEquals(type, AtomicType.Time) ? TimeText.Format(value.Integer)
                        : value.IsReal ? ((float)value.Real).ToString("G5", CultureInfo.InvariantCulture) : value.Integer.ToString(CultureInfo.InvariantCulture);
                }
                catch (MajorFaultException)
                {
                    return null;
                }
                finally
                {
                    (controller.Context.Program, controller.Context.Where) = (outer, where);
                }
            };
        }
        catch (StructuredTextException)
        {
            return null;
        }
    }

    private readonly record struct Token(string Text, int Line)
    {
        public string Upper => Text.ToUpperInvariant();
    }

    private sealed class Reader
    {
        private static readonly HashSet<string> Words =
        [
            "IF", "THEN", "ELSIF", "ELSE", "END_IF", "CASE", "OF", "END_CASE", "FOR", "TO", "BY", "DO", "END_FOR", "WHILE", "END_WHILE", "REPEAT", "UNTIL",
            "END_REPEAT", "EXIT", "RETURN", "AND", "OR", "XOR", "NOT", "MOD", "TRUE", "FALSE",
        ];

        private static readonly HashSet<string> Ends = ["ELSIF", "ELSE", "END_IF", "END_CASE", "END_FOR", "END_WHILE", "UNTIL", "END_REPEAT"];

        private readonly Program program;
        private readonly Controller controller;
        private readonly List<(int Line, string Message)> errors;
        private readonly Func<string> where;
        private readonly List<Token> tokens;
        private int next;
        private int loops;
        private int cases;

        public Reader(string source, Program program, Controller controller, List<(int Line, string Message)> errors, Func<string> where)
        {
            (this.program, this.controller, this.errors, this.where) = (program, controller, errors, where);
            tokens = Tokenize(Parser.StripComments(source));
        }

        private static List<Token> Tokenize(string t)
        {
            var tokens = new List<Token>();
            int line = 1;
            int i = 0;
            while (i < t.Length)
            {
                char c = t[i];
                if (char.IsWhiteSpace(c))
                {
                    line += '\n' == c ? 1 : 0;
                    ++i;
                    continue;
                }
                int start = i;
                char At(int ahead) => i + ahead < t.Length ? t[i + ahead] : '\0';
                bool time = 't' == char.ToLowerInvariant(c) && ('#' == At(1) || t.AsSpan(i).StartsWith("TIME#", StringComparison.OrdinalIgnoreCase));
                if (time || char.IsAsciiDigit(c) || ('.' == c && char.IsAsciiDigit(At(1))))
                {
                    while (i < t.Length && (char.IsAsciiLetterOrDigit(t[i]) || t[i] is '_' or '#' || ('.' == t[i] && '.' != At(1))))
                    {
                        bool exponent = !time && t[i] is 'e' or 'E' && At(1) is '+' or '-' && !t[start..i].Contains('#', StringComparison.Ordinal);
                        i += exponent ? 2 : 1;
                    }
                }
                else if (char.IsAsciiLetter(c) || '_' == c)
                {
                    int depth = 0;
                    while (i < t.Length && (depth > 0 || char.IsAsciiLetterOrDigit(t[i]) || t[i] is '_' or '[' || ('.' == t[i] && '.' != At(1))))
                    {
                        depth += '[' == t[i] ? 1 : ']' == t[i] ? -1 : 0;
                        line += '\n' == t[i] ? 1 : 0;
                        ++i;
                    }
                    if (depth > 0)
                    {
                        throw new StructuredTextException(line, "A [ has no ].");
                    }
                }
                else if ('\'' == c)
                {
                    i = Parser.EndOfString(t, i, line);
                }
                else if (new[] { ":=", "<>", "<=", ">=", ".." }.Any(pair => t.AsSpan(i).StartsWith(pair)))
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
                tokens.Add(new Token(t[start..i], line));
            }
            return tokens;
        }

        // Reading -------------------------------------------------------------------------------------------------

        private int Line => next < tokens.Count ? tokens[next].Line : tokens.Count > 0 ? tokens[^1].Line : 1;

        private string? Peek => next < tokens.Count ? tokens[next].Upper : null;

        private StructuredTextException Error(string message) => new(Line, message);

        private bool Accept(string token)
        {
            bool match = Peek == token;
            next += match ? 1 : 0;
            return match;
        }

        private void Expect(string token)
        {
            if (!Accept(token))
            {
                throw new StructuredTextException(next > 0 ? tokens[next - 1].Line : 1, $"{token} is missing{(next < tokens.Count ? $" before \"{tokens[next].Text}\"" : " at the end")}.");
            }
        }

        public Step All()
        {
            var all = Block();
            return next < tokens.Count ? throw Error($"\"{tokens[next].Text}\" is not expected here.") : all;
        }

        /// <summary>The whole text as one expression.</summary>
        public Term Only()
        {
            var term = Expression();
            return next < tokens.Count ? throw Error($"\"{tokens[next].Text}\" is not expected here.") : term;
        }

        private bool StartsArm => cases > 0 && next < tokens.Count && (char.IsAsciiDigit(tokens[next].Text[0]) || "-" == tokens[next].Text);

        /// <summary>Statements up to the word that ends them. After an error in one, reading goes on with the next, so that
        /// several errors show at once.</summary>
        private Step Block()
        {
            var steps = new List<(int Line, Step Run)>();
            while (Peek is { } word && !Ends.Contains(word) && !StartsArm)
            {
                if (Accept(";"))
                {
                    continue;
                }
                int line = Line;
                int start = next;
                try
                {
                    steps.Add((line, Statement()));
                }
                catch (StructuredTextException exception) when (tokens[start].Upper is not ("IF" or "CASE" or "FOR" or "WHILE" or "REPEAT"))
                {
                    errors.Add((exception.Line, exception.Message));
                    next = start;
                    while (next < tokens.Count && ";" != tokens[next].Text)
                    {
                        ++next;
                    }
                }
            }
            var list = steps.ToArray();
            return context =>
            {
                foreach (var (line, run) in list)
                {
                    context.Where = $"{where()} line {line}";
                    var flow = run(context);
                    if (Flow.Next != flow || context.EndingCycle)
                    {
                        return context.EndingCycle ? Flow.Return : flow;
                    }
                }
                return Flow.Next;
            };
        }

        private Step Inner(bool loop)
        {
            int outer = cases;
            cases = 0;
            loops += loop ? 1 : 0;
            var body = Block();
            loops -= loop ? 1 : 0;
            cases = outer;
            return body;
        }

        private Step Statement()
        {
            switch (Peek)
            {
                case "IF":
                    return If();
                case "CASE":
                    return Case();
                case "FOR":
                    return For();
                case "WHILE":
                {
                    ++next;
                    var condition = Condition();
                    Expect("DO");
                    var body = Inner(loop: true);
                    Expect("END_WHILE");
                    Expect(";");
                    return context =>
                    {
                        while (0 != condition(context).Integer)
                        {
                            context.Controller.CountRung();
                            var flow = body(context);
                            if (Flow.Next != flow)
                            {
                                return Flow.Return == flow ? flow : Flow.Next;
                            }
                        }
                        return Flow.Next;
                    };
                }
                case "REPEAT":
                {
                    ++next;
                    var body = Inner(loop: true);
                    Expect("UNTIL");
                    var condition = Condition();
                    Accept(";");
                    Expect("END_REPEAT");
                    Expect(";");
                    return context =>
                    {
                        do
                        {
                            context.Controller.CountRung();
                            var flow = body(context);
                            if (Flow.Next != flow)
                            {
                                return Flow.Return == flow ? flow : Flow.Next;
                            }
                        }
                        while (0 == condition(context).Integer);
                        return Flow.Next;
                    };
                }
                case "EXIT":
                    ++next;
                    Expect(";");
                    return loops > 0 ? _ => Flow.Exit : throw new StructuredTextException(tokens[next - 1].Line, "EXIT belongs inside a FOR, WHILE, or REPEAT loop.");
                case "RETURN":
                    ++next;
                    Expect(";");
                    return _ => Flow.Return;
            }
            if (next + 1 < tokens.Count && "(" == tokens[next + 1].Text)
            {
                return CallStatement();
            }
            int line = Line;
            var (target, type) = Variable(forWriting: true);
            Expect(":=");
            var term = Expression();
            if (MicroTypes.IsText(type))
            {
                var characters = TakeText(term, target.Text);
                Expect(";");
                return context =>
                {
                    string text = characters(context);
                    context.Resolve(target).SetText(text);
                    return Flow.Next;
                };
            }
            var value = Take(term, type, target.Text);
            Expect(";");
            return context =>
            {
                var number = value(context);
                context.Where = $"{where()} line {line}";
                MicroInstruction.Put(context.Resolve(target), number);
                return Flow.Next;
            };
        }

        private Func<ScanContext, Number> Condition()
        {
            var term = Expression();
            return ReferenceEquals(term.Type, AtomicType.Bool) ? term.Value : throw new StructuredTextException(term.Line, "The condition must be a BOOL expression.");
        }

        private Step If()
        {
            ++next;
            var arms = new List<(Func<ScanContext, Number> Condition, Step Body)>();
            do
            {
                var condition = Condition();
                Expect("THEN");
                arms.Add((condition, Inner(loop: false)));
            }
            while (Accept("ELSIF"));
            var otherwise = Accept("ELSE") ? Inner(loop: false) : _ => Flow.Next;
            Expect("END_IF");
            Expect(";");
            return context =>
            {
                foreach (var (condition, body) in arms)
                {
                    if (0 != condition(context).Integer)
                    {
                        return body(context);
                    }
                }
                return otherwise(context);
            };
        }

        private Step Case()
        {
            ++next;
            var selector = Expression();
            if (selector.Type is not AtomicType { IsInteger: true })
            {
                throw new StructuredTextException(selector.Line, "CASE needs an integer variable or expression.");
            }
            Expect("OF");
            var arms = new List<(List<(long From, long To)> Values, Step Body)>();
            ++cases;
            while (StartsArm)
            {
                var values = new List<(long, long)>();
                do
                {
                    long from = Label();
                    values.Add((from, Accept("..") ? Label() : from));
                }
                while (Accept(","));
                Expect(":");
                arms.Add((values, Block()));
            }
            var otherwise = Accept("ELSE") ? Block() : _ => Flow.Next;
            --cases;
            Expect("END_CASE");
            Expect(";");
            return context =>
            {
                long value = selector.Value(context).Integer;
                return (arms.FirstOrDefault(arm => arm.Values.Any(range => value >= range.From && value <= range.To)).Body ?? otherwise)(context);
            };
        }

        private long Label()
        {
            bool negative = Accept("-");
            if (next < tokens.Count && Operand.TryParseNumber(tokens[next].Text, out double value, out bool isReal) && !isReal)
            {
                ++next;
                return (long)(negative ? -value : value);
            }
            throw Error("A CASE value must be a whole number.");
        }

        private Step For()
        {
            ++next;
            int line = Line;
            var (index, type) = Variable(forWriting: true);
            if (type is not AtomicType { IsInteger: true })
            {
                throw new StructuredTextException(line, $"{index.Text} must be an integer to count a FOR loop.");
            }
            Expect(":=");
            var from = Take(Expression(), type, index.Text);
            Expect("TO");
            var to = Take(Expression(), type, index.Text);
            var by = Accept("BY") ? Take(Expression(), type, index.Text) : _ => Number.FromInteger(1);
            Expect("DO");
            var body = Inner(loop: true);
            Expect("END_FOR");
            Expect(";");
            return context =>
            {
                context.Resolve(index).SetInteger(from(context).Integer);
                while (true)
                {
                    context.Controller.CountRung();
                    long step = by(context).Integer;
                    long at = context.Resolve(index).GetInteger();
                    if (step < 0 ? at < to(context).Integer : at > to(context).Integer)
                    {
                        return Flow.Next;
                    }
                    var flow = body(context);
                    if (Flow.Next != flow)
                    {
                        return Flow.Return == flow ? flow : Flow.Next;
                    }
                    var place = context.Resolve(index);
                    long after = place.GetInteger() + step;
                    if (after > ((AtomicType)type).Maximum || after < ((AtomicType)type).Minimum)
                    {
                        return Flow.Next; // the count cannot go past the end of its type
                    }
                    place.SetInteger(after);
                }
            };
        }

        // Calls ---------------------------------------------------------------------------------------------------

        /// <summary>A variable, or an array by its name, for an input that works on the variable itself. The verifier checks
        /// it.</summary>
        private Term Named(string what)
        {
            int line = Line;
            if (next >= tokens.Count || Words.Contains(tokens[next].Upper) || !(char.IsAsciiLetter(tokens[next].Text[0]) || '_' == tokens[next].Text[0]))
            {
                throw Error($"{what} needs a variable or an array.");
            }
            return new Term(line, AtomicType.Bool, _ => default) { Name = tokens[next++].Text };
        }

        /// <summary>The inputs of a call. Those with a name in <paramref name="named"/> are variables, not values.</summary>
        private List<Term> Arguments(IReadOnlyList<string?>? named = null)
        {
            Expect("(");
            var arguments = new List<Term>();
            if (Accept(")"))
            {
                return arguments;
            }
            do
            {
                if (next + 1 < tokens.Count && ":=" == tokens[next + 1].Text)
                {
                    throw Error("Give the inputs in order, without their names: Wait(Go, T#3s).");
                }
                arguments.Add(named?.ElementAtOrDefault(arguments.Count) is { } what ? Named(what) : Expression());
            }
            while (Accept(","));
            Expect(")");
            return arguments;
        }

        private Step CallStatement()
        {
            int line = Line;
            string name = tokens[next].Text;
            if (controller.FindInstruction(name) is MicroFunction { HasName: true } or MicroNamedFunction or MicroConvert or UserBlockInstruction { Definition.IsFunction: true })
            {
                throw Error($"{name} is a function: use its result, as in X := {name}(...);");
            }
            var (instance, type) = Variable(forWriting: false);
            if (type is not StructType block || controller.FindInstruction(block.Name) is not MicroInstruction definition)
            {
                throw new StructuredTextException(line, $"{name} is a {type.Name}, not an instance of a function block.");
            }
            if (definition is UserBlockInstruction user)
            {
                var arguments = Arguments();
                Expect(";");
                var given = Match(line, name, arguments, [.. user.Inputs.Select(m => (m.Name, m.Type))]);
                return context =>
                {
                    var values = given.Select(value => value(context)).ToList();
                    user.Call(context, context.Resolve(instance), values);
                    return Flow.Next;
                };
            }
            // A block of the controller runs as it does on a rung, from inputs stored in its instance. Its first input is the
            // rung, unless it has none that is a BOOL.
            bool enabled = definition.OperandLabels.Length > 1 && block.Members[0].Name == definition.OperandLabels[1];
            var inputs = definition.OperandLabels.Skip(1).Prepend(enabled ? "" : block.Members[0].Name).Where(label => label.Length > 0)
                .Select(label => (label, block.Find(label)?.Type ?? AtomicType.Bool)).ToArray();
            var supplied = Arguments([.. inputs.Select(input => null == block.Find(input.label) ? $"{name}'s {input.label}" : null)]);
            Expect(";");
            var values = Match(line, name, supplied, inputs);
            var element = new InstructionElement(block.Name, [instance.Text, .. definition.OperandLabels.Skip(1)
                .Select(label => supplied[Array.FindIndex(inputs, input => input.label == label)].Name ?? $"{instance.Text}.{label}")]);
            if (Verifier.Check(element, program, controller) is { } problem)
            {
                throw new StructuredTextException(line, problem);
            }
            var structures = supplied.Select((argument, i) => inputs[i].Item2 is StructType ? argument.Place : null).ToArray();
            return context =>
            {
                var numbers = values.Select(value => value(context)).ToArray();
                var place = context.Resolve(instance);
                for (int i = enabled ? 0 : 1; i < numbers.Length; ++i)
                {
                    if (null != supplied[i].Name)
                    {
                        continue;
                    }
                    var into = place.Member(inputs[i].label)!.Value;
                    if (structures[i] is { } structure)
                    {
                        var from = context.Resolve(structure);
                        Array.Copy(from.Buffer, from.Offset, into.Buffer, into.Offset, from.Type.Size);
                        continue;
                    }
                    MicroInstruction.Put(into, numbers[i]);
                }
                element.Definition!.Execute(context, element, enabled || 0 != numbers[0].Integer);
                return Flow.Next;
            };
        }

        private Func<ScanContext, Number>[] Match(int line, string name, List<Term> arguments, (string Name, DataType Type)[] inputs) =>
            arguments.Count == inputs.Length ? [.. arguments.Select((argument, i) => Take(argument, inputs[i].Type, $"{name}'s {inputs[i].Name}"))]
                : throw new StructuredTextException(line, $"{name} takes {inputs.Length} input{(1 == inputs.Length ? "" : "s")} ({string.Join(", ", inputs.Select(i => i.Name))}), not {arguments.Count}.");

        private Term Function(int line, string name)
        {
            ++next;
            var definition = controller.FindInstruction(name);
            if (definition is not (MicroFunction { HasName: true } or MicroNamedFunction or MicroConvert or UserBlockInstruction))
            {
                throw new StructuredTextException(line, $"{name} is not a function{(null != Place(name) ? "; call a block on a line of its own, and then use its outputs, as in Wait.Q" : " PLCSim has for a Micro820")}.");
            }
            var arguments = Arguments();
            switch (definition)
            {
                case MicroConvert convert:
                    if (1 != arguments.Count)
                    {
                        throw new StructuredTextException(line, $"{name} takes 1 input.");
                    }
                    var from = arguments[0];
                    if (ReferenceEquals(from.Type, convert.To))
                    {
                        throw new StructuredTextException(line, $"{name} is given a {convert.To.Name} already.");
                    }
                    if (null == from.Text && from.Type is StructType)
                    {
                        throw new StructuredTextException(line, $"{name} needs a single value.");
                    }
                    MicroValue Converted(ScanContext context) => convert.Convert(null != from.Text ? from.Text(context) : new MicroValue(from.Value(context)), from.Type ?? AtomicType.Dint);
                    return MicroTypes.IsText(convert.To) ? new Term(line, convert.To, _ => default) { Text = context => Converted(context).Text! }
                        : new Term(line, convert.To, context => Fit(Converted(context).Number, convert.To));
                case MicroNamedFunction named:
                    if (arguments.Count != named.Inputs.Count)
                    {
                        Match(line, name, arguments, [.. named.Inputs]); // says what is wrong
                    }
                    var readers = arguments.Select((argument, i) => AnyValue(argument, named.Inputs[i].Type, $"{name}'s {named.Inputs[i].Name}")).ToArray();
                    MicroValue Result(ScanContext context) => named.Compute([.. readers.Select(read => read(context))], context);
                    return MicroTypes.IsText(named.Result) ? new Term(line, named.Result, _ => default) { Text = context => Result(context).Text! }
                        : new Term(line, named.Result, context => Result(context).Number);
                case UserBlockInstruction { Definition.IsFunction: true } user:
                    var given = Match(line, name, arguments, [.. user.Inputs.Select(m => (m.Name, m.Type))]);
                    return new Term(line, user.Definition.Members.First(m => MicroUsage.Output == m.Usage).Type, context =>
                    {
                        var values = given.Select(value => value(context)).ToList();
                        var call = user.NewCall();
                        user.Call(context, call, values);
                        return user.Read(call);
                    });
                case UserBlockInstruction:
                    throw new StructuredTextException(line, $"{name} is a function block: make an instance of it, call that on a line of its own, and then use its outputs.");
                default:
                    var function = (MicroFunction)definition;
                    var inputs = function.OperandLabels.SkipLast(1).Select((label, i) => (label, function.VariableType(i))).ToArray();
                    var matched = Match(line, name, arguments, inputs);
                    return new Term(line, function.VariableType(inputs.Length), context => function.Compute([.. matched.Select(value => value(context))], context));
            }
        }

        /// <summary>A value as a type holds it, which for a number too large is the bits that fit.</summary>
        private static Number Fit(Number value, DataType type)
        {
            if (ReferenceEquals(type, AtomicType.Bool))
            {
                return Number.FromInteger(0 != value.AsReal ? 1 : 0);
            }
            var place = new DataRef(new byte[8], 0, type);
            MicroInstruction.Put(place, value);
            return place.IsReal ? Number.FromReal(place.GetReal()) : Number.FromInteger(place.GetInteger());
        }

        // Expressions ---------------------------------------------------------------------------------------------

        private Term Expression() => Logic(() => Logic(() => Logic(() => Compare(() => Compare(Sum, "<", "<=", ">", ">="), "=", "<>"), "AND", "&"), "XOR"), "OR");

        private Term Logic(Func<Term> inner, params string[] operators)
        {
            var left = inner();
            while (Peek is { } op && operators.Contains(op))
            {
                int line = Line;
                ++next;
                var a = left;
                var b = inner();
                if (!ReferenceEquals(a.Type, AtomicType.Bool) || !ReferenceEquals(b.Type, AtomicType.Bool))
                {
                    throw new StructuredTextException(line, $"{op} works on BOOL values; for the bits of a DINT use {("OR" == op ? "OR_MASK" : "XOR" == op ? "XOR_MASK" : "AND_MASK")}.");
                }
                // Both sides are worked out, so that a function on the right always runs.
                left = new Term(line, AtomicType.Bool, context =>
                {
                    long x = a.Value(context).Integer;
                    long y = b.Value(context).Integer;
                    return Number.FromInteger(op switch { "OR" => x | y, "XOR" => x ^ y, _ => x & y });
                });
            }
            return left;
        }

        private Term Compare(Func<Term> inner, params string[] operators)
        {
            var left = inner();
            while (Peek is { } op && operators.Contains(op))
            {
                int line = Line;
                ++next;
                var other = inner();
                var (type, a, b) = Same(line, op, left, other);
                if (ReferenceEquals(type, AtomicType.Bool) && !MicroCompare.TakesBool(op))
                {
                    throw new StructuredTextException(line, $"{op} does not compare BOOL values; only = and <> do.");
                }
                if (type is StructType && !MicroTypes.IsText(type))
                {
                    throw new StructuredTextException(line, $"{op} does not compare function block instances.");
                }
                if (null != type && MicroTypes.IsText(type))
                {
                    var (p, q) = (left.Text!, other.Text!);
                    left = new Term(line, AtomicType.Bool, context =>
                    {
                        int order = string.CompareOrdinal(p(context), q(context));
                        return Number.FromInteger(op switch { "=" => 0 == order, "<>" => 0 != order, "<" => order < 0, "<=" => order <= 0, ">" => order > 0, _ => order >= 0 } ? 1 : 0);
                    });
                    continue;
                }
                left = new Term(line, AtomicType.Bool, context =>
                {
                    var x = a(context);
                    var y = b(context);
                    double order = x.IsReal || y.IsReal ? (float)x.AsReal - (double)(float)y.AsReal : x.Integer.CompareTo(y.Integer);
                    return Number.FromInteger(op switch { "=" => 0 == order, "<>" => 0 != order, "<" => order < 0, "<=" => order <= 0, ">" => order > 0, _ => order >= 0 } ? 1 : 0);
                });
            }
            return left;
        }

        private Term Sum() => Arithmetic(() => Arithmetic(Sign, "*", "/", "MOD"), "+", "-");

        private Term Arithmetic(Func<Term> inner, params string[] operators)
        {
            var left = inner();
            while (Peek is { } op && operators.Contains(op))
            {
                int line = Line;
                ++next;
                var other = inner();
                var (type, a, b) = Same(line, op, left, other);
                if ("+" == op && null != type && MicroTypes.IsText(type))
                {
                    var (p, q) = (left.Text!, other.Text!);
                    left = new Term(line, type, _ => default) { Text = context => p(context) + q(context) };
                    continue;
                }
                bool time = ReferenceEquals(type, AtomicType.Time);
                if (ReferenceEquals(type, AtomicType.Bool) || type is StructType || (time && op is not ("+" or "-")) || ("MOD" == op && ReferenceEquals(type, AtomicType.Real)))
                {
                    throw new StructuredTextException(line, $"{op} does not work on {type!.Name} values.");
                }
                left = new Term(line, type, context =>
                {
                    var x = a(context);
                    var y = b(context);
                    if (op is "/" or "MOD" && 0 == y.AsReal)
                    {
                        if ("MOD" == op)
                        {
                            return Number.FromInteger(-1); // as the MOD function
                        }
                        throw context.Major(0, 0, "Division by zero. What a Micro800 does then is not documented; PLCSim stops.");
                    }
                    var result = x.IsReal ? Number.FromReal(op switch { "+" => x.Real + y.Real, "-" => x.Real - y.Real, "*" => x.Real * y.Real, _ => x.Real / y.Real })
                        : Number.FromInteger(unchecked(op switch
                        {
                            "+" => x.Integer + y.Integer,
                            "-" => x.Integer - y.Integer,
                            "*" => x.Integer * y.Integer,
                            "/" => -1 == y.Integer ? -x.Integer : x.Integer / y.Integer,
                            _ => -1 == y.Integer ? 0 : x.Integer % y.Integer,
                        }));
                    return null == type ? result : Fit(result, type);
                });
            }
            return left;
        }

        private Term Sign()
        {
            int line = Line;
            if (Accept("NOT"))
            {
                var term = Sign();
                return ReferenceEquals(term.Type, AtomicType.Bool) ? new Term(line, term.Type, context => Number.FromInteger(0 == term.Value(context).Integer ? 1 : 0))
                    : throw new StructuredTextException(line, "NOT works on a BOOL; for the bits of a DINT use NOT_MASK.");
            }
            if (Accept("-"))
            {
                var term = Sign();
                if (term.Constant is { } number)
                {
                    var negative = number.IsReal ? Number.FromReal(-number.Real) : Number.FromInteger(-number.Integer);
                    return new Term(line, term.Type, _ => negative, negative);
                }
                return term.Type is AtomicType { IsUnsigned: false, Kind: not (AtomicKind.Bool or AtomicKind.Time) }
                    ? new Term(line, term.Type, context => term.Value(context) is var x && x.IsReal ? Number.FromReal(-x.Real) : Fit(Number.FromInteger(-x.Integer), term.Type))
                    : throw new StructuredTextException(line, $"A {term.Type?.Name} cannot be negative.");
            }
            Accept("+");
            return Primary();
        }

        private Term Primary()
        {
            int line = Line;
            if (Accept("("))
            {
                var inner = Expression();
                Expect(")");
                return inner;
            }
            if (next >= tokens.Count)
            {
                throw Error("The text ends where a value is expected.");
            }
            string text = tokens[next].Text;
            if (text.StartsWith('\''))
            {
                ++next;
                string characters = StringText.Unquote(text);
                return new Term(line, MicroTypes.String, _ => default) { Text = _ => characters };
            }
            if (Peek is "TRUE" or "FALSE")
            {
                var flag = Number.FromInteger("TRUE" == Peek ? 1 : 0);
                ++next;
                return new Term(line, AtomicType.Bool, _ => flag);
            }
            if (TimeText.TryParse(text, out long milliseconds))
            {
                ++next;
                var time = Number.FromInteger(milliseconds);
                return new Term(line, AtomicType.Time, _ => time);
            }
            if (Operand.TryParseNumber(text, out double value, out bool isReal))
            {
                ++next;
                var number = isReal ? Number.FromReal(value) : Number.FromInteger((long)value);
                return new Term(line, isReal ? AtomicType.Real : null, _ => number, number);
            }
            if (next + 1 < tokens.Count && "(" == tokens[next + 1].Text && ("MOD" == Peek || !Words.Contains(tokens[next].Upper)))
            {
                return Function(line, text);
            }
            var (operand, type) = Variable(forWriting: false);
            return new Term(line, type, context =>
            {
                var place = context.Resolve(operand);
                return place.Type is StructType ? default : place.IsReal ? Number.FromReal(place.GetReal()) : Number.FromInteger(place.GetInteger());
            }, Place: operand)
            {
                Text = MicroTypes.IsText(type) ? context => context.Resolve(operand).GetText() ?? "" : null,
            };
        }

        /// <summary>Both sides of an operator, which must have one type.</summary>
        private static (DataType? Type, Func<ScanContext, Number> A, Func<ScanContext, Number> B) Same(int line, string op, Term a, Term b)
        {
            if (null != a.Type && null != b.Type && !ReferenceEquals(a.Type, b.Type))
            {
                throw new StructuredTextException(line, $"{op} is given a {a.Type.Name} and a {b.Type.Name}; both sides need one type (an ANY_TO function converts).");
            }
            var type = a.Type ?? b.Type;
            return null == type ? (null, a.Value, b.Value) : (type, Take(a, type, op), Take(b, type, op));
        }

        /// <summary>An expression where a STRING is needed.</summary>
        private static Func<ScanContext, string> TakeText(Term term, string what) =>
            term.Text ?? throw new StructuredTextException(term.Line, $"{what} needs a STRING: write characters in single quotes, or use ANY_TO_STRING.");

        /// <summary>An expression where a type of any sort is needed: a number, a STRING, or a structure.</summary>
        private static Func<ScanContext, MicroValue> AnyValue(Term term, DataType type, string what)
        {
            if (MicroTypes.IsText(type))
            {
                var text = TakeText(term, what);
                return context => text(context);
            }
            var number = Take(term, type, what);
            return type is StructType && term.Place is { } place ? context => new MicroValue(default, null, context.Resolve(place)) : context => new MicroValue(number(context));
        }

        /// <summary>An expression where a type is needed.</summary>
        private static Func<ScanContext, Number> Take(Term term, DataType type, string what)
        {
            if (ReferenceEquals(term.Type, type))
            {
                return term.Value;
            }
            if (null != term.Type)
            {
                throw new StructuredTextException(term.Line, $"{what} needs a {type.Name}, and is given a {term.Type.Name}{(type is AtomicType ? $" (ANY_TO_{type.Name} converts)" : "")}.");
            }
            if (type is not AtomicType { IsInteger: true } integer)
            {
                throw new StructuredTextException(term.Line, ReferenceEquals(type, AtomicType.Real) ? $"{what} needs a REAL: write the number with a decimal point, such as 5.0."
                    : ReferenceEquals(type, AtomicType.Time) ? $"{what} needs a TIME: write it as T#3s or T#500ms."
                    : ReferenceEquals(type, AtomicType.Bool) ? $"{what} needs a BOOL: write TRUE or FALSE." : $"{what} needs a {type.Name}.");
            }
            if (term.Constant is { } number && (number.Integer < integer.Minimum || number.Integer > integer.Maximum))
            {
                throw new StructuredTextException(term.Line, $"{number} is outside a {type.Name}'s range, {integer.Minimum} to {integer.Maximum}.");
            }
            return term.Value;
        }

        // Variables -----------------------------------------------------------------------------------------------

        private DataRef? Place(string name)
        {
            try
            {
                return Operand.Parse(name).Resolve(program.Tags, controller.Tags);
            }
            catch (OperandException)
            {
                return null;
            }
        }

        private (Operand Operand, DataType Type) Variable(bool forWriting)
        {
            int line = Line;
            if (next >= tokens.Count || Words.Contains(tokens[next].Upper) || !(char.IsAsciiLetter(tokens[next].Text[0]) || '_' == tokens[next].Text[0]))
            {
                throw Error($"A variable is expected{(next < tokens.Count ? $", not \"{tokens[next].Text}\"" : "")}.");
            }
            DataRef place;
            Operand operand;
            try
            {
                operand = Operand.Parse(tokens[next].Text);
                if (operand.IsConstant || true == operand.BaseName?.Contains(':', StringComparison.Ordinal))
                {
                    throw new OperandException($"{operand.Text} is not a variable.");
                }
                place = operand.ResolveToCheck(program.Tags, controller.Tags);
            }
            catch (OperandException exception)
            {
                throw new StructuredTextException(line, exception.Message);
            }
            if (forWriting && true == controller.Micro820?.IsReadOnly(place.Buffer))
            {
                throw new StructuredTextException(line, $"{operand.Text} is an input or a system variable, which a program cannot write.");
            }
            if (forWriting && place.Type is StructType && !place.IsString && !place.IsBoolean)
            {
                throw new StructuredTextException(line, $"{operand.Text} is a function block instance; call it, or set one of its members.");
            }
            ++next;
            return (operand, place.IsBoolean ? AtomicType.Bool : place.Type);
        }
    }
}
