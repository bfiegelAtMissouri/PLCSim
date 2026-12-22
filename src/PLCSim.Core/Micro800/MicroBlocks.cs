// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Text.RegularExpressions;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Micro800;

public enum MicroUsage
{
    Input,
    Output,
    Local,
}

/// <summary>A parameter or local variable of a user-defined function or function block.</summary>
public sealed record MicroMember(string Name, MicroUsage Usage, DataType Type, int Length = 0, string Initial = "", string Description = "");

/// <summary>
/// A user-defined function block (UDFB) or function (UDF), with a body in ladder or structured text (2080-RM001, Functions and
/// Function blocks). A function block works on an instance, which keeps its variables from one call to the next. A function
/// has one output, with the function's own name, keeps nothing, and cannot call function blocks.
/// </summary>
public sealed class MicroBlockDefinition
{
    /// <summary>How deep blocks may call each other (2080-UM005, Execution).</summary>
    public const int DeepestNesting = 5;

    public MicroBlockDefinition(string name, bool isFunction, IEnumerable<MicroMember> members, Routine body, string description = "")
    {
        if (!Tag.IsValidName(name) || null != MicroInstructionSet.Find(name) || null != MicroTypes.Find(name))
        {
            throw new FormatException($"\"{name}\" cannot be the name of a function or function block.");
        }
        Name = name;
        IsFunction = isFunction;
        Description = description;
        Members = [.. members];
        if (Members.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            throw new FormatException($"{twice.Key} is there twice.");
        }
        var outputs = Members.Where(m => MicroUsage.Output == m.Usage).ToList();
        if (isFunction && (1 != outputs.Count || !string.Equals(name, outputs[0].Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new FormatException($"A function has one output, with the function's own name: write Output {name} : REAL, or another type.");
        }
        if (isFunction && Members.FirstOrDefault(m => MicroTypes.IsInstance(m.Type)) is { } instance)
        {
            throw new FormatException($"{instance.Name} is a function block instance, which a function cannot have. Make a function block instead.");
        }
        Type = MicroTypes.Layout(name, Members.Select(m => (m.Name, m.Type, m.Length, false)), SetDefaults);
        Body = new Program(name) { MainRoutineName = body.Name, Scheduled = false, Block = this };
        Body.Routines.Add(body);
        foreach (var member in Members)
        {
            var tag = Body.Tags.AddModuleTag(new Tag(member.Type, member.Length, member.Name));
            tag.Description = member.Description;
            tag.SetInitial(member.Initial);
        }
        Instruction = new UserBlockInstruction(this);
    }

    public string Name { get; }

    public bool IsFunction { get; }

    public string Description { get; }

    public IReadOnlyList<MicroMember> Members { get; }

    /// <summary>The type of the block's instances (for a function, of what it works on during a call).</summary>
    public StructType Type { get; }

    /// <summary>The body, with variables that stand for the parameters and local variables while it is edited and
    /// verified.</summary>
    public Program Body { get; }

    public Routine Routine => Body.Routines[0];

    public UserBlockInstruction Instruction { get; }

    private void SetDefaults(DataRef instance)
    {
        foreach (var member in Members)
        {
            var tag = new Tag(member.Type, member.Length, member.Name);
            tag.SetInitial(member.Initial);
            tag.Data.CopyTo(instance.Buffer, instance.Offset + Type.Find(member.Name)!.Offset);
        }
    }

    /// <summary>The names the body can use, each bound to its place in an instance.</summary>
    internal TagScope Frame(DataRef instance)
    {
        var scope = new TagScope();
        foreach (var member in Type.Members)
        {
            scope.Bind(member.Name, new TagBinding(instance.Buffer, instance.Offset + member.Offset, member.Type, -1, 0 == member.Length ? [] : [member.Length]));
        }
        return scope;
    }

    // Uses --------------------------------------------------------------------------------------------------------

    /// <summary>The user-defined blocks a definition calls or has instances of.</summary>
    private IEnumerable<MicroBlockDefinition> Uses(IReadOnlyList<MicroBlockDefinition> all)
    {
        var names = Members.Select(m => m.Type.Name)
            .Concat(Routine.Rungs.SelectMany(rung => rung.Instructions).Select(element => element.Mnemonic))
            .Concat(Routine.Diagram.Nodes.Select(node => node.Kind))
            .Concat(RoutineLanguage.StructuredText == Routine.Language ? Regex.Matches(Routine.Text, @"[A-Za-z_]\w*(?=\s*\()").Select(match => match.Value) : [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Where(block => names.Contains(block.Name));
    }

    /// <summary>Blocks that call themselves, or that call each other too deeply; and function blocks a function calls.</summary>
    internal static IEnumerable<string> CheckUses(IReadOnlyList<MicroBlockDefinition> all)
    {
        int Depth(MicroBlockDefinition block, List<MicroBlockDefinition> path) => path.Contains(block) ? DeepestNesting + 1
            : 1 + block.Uses(all).Select(used => Depth(used, [.. path, block])).DefaultIfEmpty(0).Max();
        foreach (var block in all)
        {
            if (Depth(block, []) > DeepestNesting)
            {
                yield return $"{block.Name} calls itself, or calls blocks more than {DeepestNesting} deep.";
            }
            if (block.IsFunction && block.Uses(all).FirstOrDefault(used => !used.IsFunction) is { } called)
            {
                yield return $"{block.Name} is a function, so it cannot call the function block {called.Name}.";
            }
        }
    }

    // Changes -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Puts a new or changed definition in a project. The definitions that have instances of it, and every instance, follow; an
    /// instance keeps the values of variables that keep their names and types.
    /// </summary>
    public static void Set(Controller controller, MicroBlockDefinition block)
    {
        if (null == controller.UserTypes.FindBlock(block.Name) && null != controller.FindInstruction(block.Name))
        {
            throw new FormatException($"{block.Name} is an instruction already.");
        }
        var now = controller.UserTypes.Blocks.ToList();
        var changed = new Dictionary<DataType, DataType>();
        int at = now.FindIndex(b => string.Equals(b.Name, block.Name, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
        {
            now.Add(block);
        }
        else
        {
            changed[now[at].Type] = block.Type;
            now[at] = block;
        }
        // Those with a member of a changed type are made again, until none is left.
        while (now.FindIndex(b => b.Members.Any(m => changed.ContainsKey(m.Type))) is var next and >= 0)
        {
            var old = now[next];
            if (ReferenceEquals(old, block))
            {
                throw new FormatException($"{block.Name} cannot have an instance of itself in it.");
            }
            var again = new MicroBlockDefinition(old.Name, old.IsFunction,
                old.Members.Select(m => changed.TryGetValue(m.Type, out var type) ? m with { Type = type } : m), old.Routine, old.Description);
            changed[old.Type] = again.Type;
            now[next] = again;
        }
        controller.UserTypes.SetBlocks(now);
        foreach (var scope in controller.Programs.Select(program => program.Tags).Prepend(controller.Tags))
        {
            foreach (var tag in scope.Tags.Where(tag => changed.ContainsKey(tag.Type)).ToList())
            {
                TagEdit.ChangeType(scope, tag.Name, changed[tag.Type], tag.Dimensions);
            }
        }
    }

    public static void Remove(Controller controller, MicroBlockDefinition block) =>
        controller.UserTypes.SetBlocks(controller.UserTypes.Blocks.Where(b => !ReferenceEquals(b, block)));

    /// <summary>What uses a definition: variables of its type, and routines that call it.</summary>
    public static List<string> UsersOf(Controller controller, MicroBlockDefinition block)
    {
        var users = controller.Programs.Select(program => program.Tags).Prepend(controller.Tags).SelectMany(scope => scope.Tags)
            .Where(tag => ReferenceEquals(tag.Type, block.Type)).Select(tag => tag.Name).ToList();
        var word = new Regex($@"\b{Regex.Escape(block.Name)}\s*\(", RegexOptions.IgnoreCase);
        foreach (var program in controller.Programs.Concat(controller.UserTypes.Blocks.Where(b => !ReferenceEquals(b, block)).Select(b => b.Body)))
        {
            if (program.Routines.Any(routine => routine.Diagram.Nodes.Any(node => string.Equals(node.Kind, block.Name, StringComparison.OrdinalIgnoreCase)) || word.IsMatch(routine.Text) || routine.Rungs.Any(rung => rung.Instructions.Any(e => string.Equals(e.Mnemonic, block.Name, StringComparison.OrdinalIgnoreCase))))
                || true == program.Block?.Members.Any(m => ReferenceEquals(m.Type, block.Type)))
            {
                users.Add(program.Name);
            }
        }
        return users;
    }

    // Text --------------------------------------------------------------------------------------------------------

    /// <summary>The parameters and local variables as text, one to a line: <c>Input Speed : REAL</c>,
    /// <c>Local Wait : TON</c>. After the type may come an initial value after =, and a description after two
    /// slashes.</summary>
    public string FormatMembers() => string.Join(Environment.NewLine, Members.Select(m => $"{m.Usage} {m.Name} : {m.Type.Name}{(m.Length > 0 ? $"[{m.Length}]" : "")}"
        + (0 == m.Initial.Length ? "" : $" = {m.Initial}") + (0 == m.Description.Length ? "" : $"  // {m.Description.ReplaceLineEndings(" ")}")));

    public static List<MicroMember> ParseMembers(string text, UserTypes types)
    {
        var members = new List<MicroMember>();
        foreach (string line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var match = Regex.Match(line, @"^(input|output|local)\s+(\w+)\s*:\s*(\w+)\s*(?:\[\s*([0-9]{1,5})\s*\])?\s*(?::?=\s*([^/\s]+))?\s*(?://\s*(.*))?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success || !Tag.IsValidName(match.Groups[2].Value))
            {
                throw new FormatException($"\"{line}\" is not a parameter or local variable: write, for example, Input Speed : REAL");
            }
            var type = types.Find(match.Groups[3].Value) ?? throw new FormatException($"There is no data type named {match.Groups[3].Value}.");
            var usage = Enum.Parse<MicroUsage>(match.Groups[1].Value, ignoreCase: true);
            int length = match.Groups[4].Success ? int.Parse(match.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
            if (MicroUsage.Local != usage && (type is not AtomicType || length > 0))
            {
                throw new FormatException($"{line}: PLCSim's parameters are single values, such as a BOOL, DINT, REAL, or TIME.");
            }
            var member = new MicroMember(match.Groups[2].Value, usage, type, length, match.Groups[5].Value, match.Groups[6].Value.Trim());
            if (new Tag(type, length, member.Name).SetInitial(member.Initial) is { } problem)
            {
                throw new FormatException($"{line}: {problem}");
            }
            members.Add(member);
        }
        return members;
    }
}

/// <summary>
/// A user-defined function or function block on a rung. As for the ones that come with the controller, the rung is its first
/// input when that is a BOOL and otherwise an added EN, and goes on with its first output when that is a BOOL and otherwise
/// with ENO.
/// </summary>
public sealed class UserBlockInstruction : MicroInstruction
{
    private readonly MicroBlockDefinition definition;
    private readonly MicroMember[] inputs;
    private readonly MicroMember[] outputs;
    private readonly bool rungIsInput;
    private readonly bool rungIsOutput;

    internal UserBlockInstruction(MicroBlockDefinition definition)
        : base(definition.Name, definition.Description.Length > 0 ? definition.Description : definition.Name, definition.Name, Describe(definition))
    {
        this.definition = definition;
        inputs = [.. definition.Members.Where(m => MicroUsage.Input == m.Usage)];
        outputs = [.. definition.Members.Where(m => MicroUsage.Output == m.Usage)];
        rungIsInput = inputs.Length > 0 && ReferenceEquals(inputs[0].Type, AtomicType.Bool);
        rungIsOutput = outputs.Length > 0 && ReferenceEquals(outputs[0].Type, AtomicType.Bool);
        ShownMembers = definition.IsFunction ? [] : [.. outputs.Skip(rungIsOutput ? 1 : 0).Select(m => (m.Name, m.Name))];
    }

    public MicroBlockDefinition Definition => definition;

    /// <summary>The inputs in order, the first of which the rung may be.</summary>
    internal IReadOnlyList<MicroMember> Inputs => inputs;

    public override StructType? StructureType => definition.IsFunction ? null : definition.Type;

    public override (string Label, string Member)[] ShownMembers { get; }

    private static (string, OperandKind)[] Describe(MicroBlockDefinition definition)
    {
        var inputs = definition.Members.Where(m => MicroUsage.Input == m.Usage).ToList();
        var list = new List<(string, OperandKind)>();
        if (!definition.IsFunction)
        {
            list.Add(("Instance", OperandKind.Structure));
        }
        bool skip = inputs.Count > 0 && ReferenceEquals(inputs[0].Type, AtomicType.Bool);
        list.AddRange(inputs.Skip(skip ? 1 : 0).Select(m => (m.Name, ReferenceEquals(m.Type, AtomicType.Bool) ? OperandKind.BitSource : OperandKind.Source)));
        if (definition.IsFunction && definition.Members.First(m => MicroUsage.Output == m.Usage) is { } output && !ReferenceEquals(output.Type, AtomicType.Bool))
        {
            list.Add((output.Name, OperandKind.Destination));
        }
        return [.. list];
    }

    private IEnumerable<MicroMember> Given => inputs.Skip(rungIsInput ? 1 : 0);

    public override DataType VariableType(int operand)
    {
        int first = definition.IsFunction ? 0 : 1;
        return operand < first ? definition.Type : Given.ElementAtOrDefault(operand - first)?.Type ?? outputs[0].Type;
    }

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => operands
        .Select((operand, i) => OperandKind.Structure == Operands[i] || OperandKind.BitSource == Operands[i] ? null : Mismatch(operand, VariableType(i), resolve))
        .FirstOrDefault(problem => null != problem);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        int first = definition.IsFunction ? 0 : 1;
        var values = element.Operands.Skip(first).Take(Given.Count()).Select(context.GetNumber).ToList();
        if (rungIsInput)
        {
            values.Insert(0, Number.FromInteger(rungIn ? 1 : 0));
        }
        else if (!rungIn)
        {
            return false;
        }
        var instance = definition.IsFunction ? NewCall() : context.Resolve(element.Operands[0]);
        Call(context, instance, values);
        if (definition.IsFunction && !rungIsOutput)
        {
            Store(context, element.Operands[^1], Read(instance));
        }
        return rungIsOutput ? instance.Member(outputs[0].Name)!.Value.GetBool() : rungIn;
    }

    /// <summary>What a function works on during one call.</summary>
    internal DataRef NewCall() => new Tag(definition.Type, 0, definition.Name).Ref;

    /// <summary>The first output, which for a function is its result.</summary>
    internal Number Read(DataRef instance)
    {
        var place = instance.Member(outputs[0].Name)!.Value;
        return place.IsReal ? Number.FromReal(place.GetReal()) : Number.FromInteger(place.GetInteger());
    }

    /// <summary>Stores the inputs and runs the body on an instance.</summary>
    internal void Call(ScanContext context, DataRef instance, IReadOnlyList<Number> values)
    {
        for (int i = 0; i < values.Count; ++i)
        {
            Put(instance.Member(inputs[i].Name)!.Value, values[i]);
        }
        var (program, outer) = (context.Program, context.Instance);
        context.Program = definition.Body.WithTags(definition.Frame(instance));
        // An edge contact in a function has nothing to be kept in, so all of its calls share one memory.
        context.Instance = definition.IsFunction ? null : (instance.Buffer, instance.Offset);
        ++context.AddOnDepth;
        try
        {
            context.Controller.RunSubroutine(context.Program, definition.Routine, []);
        }
        finally
        {
            --context.AddOnDepth;
            context.Program = program;
            context.Instance = outer;
        }
    }
}
