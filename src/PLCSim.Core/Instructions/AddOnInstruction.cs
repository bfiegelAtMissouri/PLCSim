// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Text.RegularExpressions;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>How an Add-On Instruction uses a member (1756-PM010).</summary>
public enum AddOnUsage
{
    /// <summary>A value copied in before the logic runs.</summary>
    Input,

    /// <summary>A value copied out after the logic runs.</summary>
    Output,

    /// <summary>A tag the logic works on directly.</summary>
    InOut,

    /// <summary>A tag only the instruction's own logic can reach, kept for each use of the instruction.</summary>
    Local,
}

/// <summary>A parameter or local tag of an Add-On Instruction. Default is its first value as an L5X file writes it, and
/// AliasFor the local tag a parameter stands for, if any.</summary>
public sealed record AddOnMember(string Name, AddOnUsage Usage, DataType Type, int Length = 0, bool Required = true, string Description = "",
    string Default = "", string AliasFor = "")
{
    /// <summary>True when a call gives an argument for it.</summary>
    public bool IsArgument => AddOnUsage.InOut == Usage || (Required && AddOnUsage.Local != Usage);
}

/// <summary>
/// An Add-On Instruction: an instruction a project defines, with its parameters, local tags, and logic (1756-PM010). Its
/// data type has a member for each Input and Output parameter and each local tag, and each use of the instruction has a
/// tag of that type. The logic sees only the instruction's own parameters and tags.
/// </summary>
public sealed class AddOnDefinition
{
    /// <summary>The names of the routines a definition can have.</summary>
    public const string Logic = "Logic", Prescan = "Prescan", EnableInFalse = "EnableInFalse";

    public AddOnDefinition(string name, IEnumerable<AddOnMember> members, string description = "")
    {
        if (!Tag.IsValidName(name) || null != InstructionSet.Find(name))
        {
            throw new FormatException($"\"{name}\" cannot be the name of an Add-On Instruction.");
        }
        Name = name;
        Description = description;
        Members = [.. members.Where(m => m.Name.ToUpperInvariant() is not ("ENABLEIN" or "ENABLEOUT"))];
        Body = new Program(name) { MainRoutineName = Logic, Scheduled = false, AddOn = this };
        Type = BuildType();
        Instruction = new AddOnInstruction(this);
        FillBody();
    }

    public string Name { get; }

    public string Description { get; }

    /// <summary>The parameters and local tags, without EnableIn and EnableOut, which every definition has.</summary>
    public IReadOnlyList<AddOnMember> Members { get; }

    /// <summary>The routines (Logic, and Prescan and EnableInFalse when there are any), and tags that stand for the
    /// parameters and local tags while the logic is edited and verified.</summary>
    public Program Body { get; }

    public StructType Type { get; }

    public AddOnInstruction Instruction { get; }

    /// <summary>Whether the Prescan routine runs, after the logic's own prescan.</summary>
    public bool RunsPrescan { get; set; }

    /// <summary>Whether the EnableInFalse routine runs when the rung is false.</summary>
    public bool RunsEnableInFalse { get; set; }

    public Routine? Find(string routine) => Body.Routines.FirstOrDefault(r => string.Equals(r.Name, routine, StringComparison.OrdinalIgnoreCase));

    /// <summary>The parameters a call gives arguments for, in order.</summary>
    public IEnumerable<AddOnMember> Arguments => Members.Where(m => m.IsArgument);

    /// <summary>The Add-On Instructions this one's tags are of.</summary>
    internal IEnumerable<AddOnDefinition> Uses => Members.Select(m => m.Type).OfType<StructType>().Select(t => t.AddOn).OfType<AddOnDefinition>();

    /// <summary>
    /// Lays out the instruction's tag as 1756-RM084 (Import/Export, tag values of Add-On Instructions) describes it. All
    /// BOOLs, of parameters and local tags alike and EnableIn first, are bits of hidden DINTs; each such DINT stands where
    /// the first BOOL in it is listed. The other parameters follow in order, then the other local tags. A SINT or INT local
    /// tag may move ahead to fill the bytes left before a larger one. The manual does not say which one moves when there is
    /// a choice, so a type where one moves is marked as having no known layout.
    /// </summary>
    private StructType BuildType()
    {
        var members = new List<Member>();
        int offset = 0;
        int bools = 0;
        bool known = true;
        Member? word = null;

        static bool IsSmall(AddOnMember m) => ReferenceEquals(m.Type, AtomicType.Sint) || ReferenceEquals(m.Type, AtomicType.Int);
        static bool IsBit(AddOnMember m) => ReferenceEquals(m.Type, AtomicType.Bool) && 0 == m.Length;

        void Place(AddOnMember member, bool hidden)
        {
            int alignment = IsSmall(member) ? member.Type.Size : 4;
            offset = (offset + alignment - 1) / alignment * alignment;
            members.Add(new Member(member.Name, member.Type, offset, Hidden: hidden, Length: member.Length, Description: member.Description));
            offset = checked(offset + DataType.ArraySize(member.Type, member.Length));
        }

        void PlaceBit(AddOnMember member, bool hidden)
        {
            if (0 == bools % 32)
            {
                Place(new AddOnMember($"ZZZZZZZZZZBools{bools / 32}", AddOnUsage.Local, AtomicType.Dint), hidden: true);
                word = members[^1];
            }
            members.Add(new Member(member.Name, AtomicType.Bool, word!.Offset, bools++ % 32, hidden, Description: member.Description));
        }

        var enables = new[] { new AddOnMember("EnableIn", AddOnUsage.Input, AtomicType.Bool), new AddOnMember("EnableOut", AddOnUsage.Output, AtomicType.Bool) };
        var stored = Members.Where(m => AddOnUsage.InOut != m.Usage && 0 == m.AliasFor.Length).ToList();
        foreach (var parameter in enables.Concat(stored.Where(m => AddOnUsage.Local != m.Usage)))
        {
            if (IsBit(parameter))
            {
                PlaceBit(parameter, hidden: false);
            }
            else
            {
                Place(parameter, hidden: false);
            }
        }
        var locals = stored.Where(m => AddOnUsage.Local == m.Usage).ToList();
        // The manual aligns every larger type to 4 bytes, but predates LINT; an 8-byte alignment would leave another gap.
        known &= !stored.Any(m => ReferenceEquals(m.Type, AtomicType.Lint)) || !locals.Any(IsSmall);
        while (locals.Count > 0)
        {
            var next = locals[0];
            locals.RemoveAt(0);
            if ((!IsBit(next) || 0 == bools % 32) && !IsSmall(next) && 0 != offset % 4)
            {
                // Fill the bytes before a larger tag with the first small ones that fit.
                int end = (offset + 3) / 4 * 4;
                foreach (var small in locals.Where(IsSmall).ToList())
                {
                    known = false;
                    int at = (offset + small.Type.Size - 1) / small.Type.Size * small.Type.Size;
                    if (0 == small.Length && at + small.Type.Size <= end)
                    {
                        locals.Remove(small);
                        Place(small, hidden: true);
                    }
                }
            }
            if (IsBit(next))
            {
                PlaceBit(next, hidden: true);
            }
            else
            {
                Place(next, hidden: true);
            }
        }

        // A parameter that is an alias for a local tag, or a part of one, is a second name for its place.
        int size = Math.Max(4, (offset + 3) / 4 * 4);
        var plain = new StructType(Name, size, members);
        var names = Frame(plain, new DataRef(new byte[size], 0, plain));
        foreach (var member in Members.Where(m => m.AliasFor.Length > 0))
        {
            try
            {
                var place = Operand.Parse(member.AliasFor).Resolve(names, new TagScope());
                members.Add(new Member(member.Name, place.IsBoolean ? AtomicType.Bool : place.Type, place.Offset, place.Bit, Description: member.Description) { IsAlias = true });
            }
            catch (OperandException exception)
            {
                throw new FormatException($"{Name}.{member.Name} is an alias for {member.AliasFor}: {exception.Message}");
            }
        }
        // The members in the order the definition lists them, for display.
        var order = enables.Concat(Members).Select((m, i) => (m.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.OrdinalIgnoreCase);
        return new StructType(Name, size, [.. members.OrderBy(m => order.GetValueOrDefault(m.Name, -1))], SetDefaults)
        {
            AddOn = this,
            WritesMembers = true,
            HasKnownLayout = known && members.All(m => L5X.DecoratedData.IsLayoutKnown(m.Type)),
            Description = Description,
        };
    }

    private void SetDefaults(DataRef instance)
    {
        instance.Member("EnableIn")!.Value.SetBool(true);
        foreach (var member in Members.Where(m => AddOnUsage.InOut != m.Usage && 0 == m.AliasFor.Length))
        {
            var part = ((StructType)instance.Type).Find(member.Name)!;
            int count = Math.Max(1, part.Length);
            DataRef Element(int i) => part.Length > 0
                ? DataRef.ElementOf(instance.Buffer, instance.Offset + part.Offset, part.Type, part.Length, i)
                : instance.Member(part);
            if (part.Type is StructType { Defaults: { } defaults })
            {
                for (int i = 0; i < count; ++i)
                {
                    defaults(Element(i));
                }
            }
            if (member.Default.Length > 0)
            {
                L5X.L5kText.Read(Element, count, member.Default);
            }
        }
    }

    /// <summary>A tag in the body for each parameter and local tag.</summary>
    private void FillBody()
    {
        Body.Tags.Add(new Tag("EnableIn", AtomicType.Bool));
        Body.Tags.Add(new Tag("EnableOut", AtomicType.Bool));
        foreach (var member in Members.OrderBy(m => m.AliasFor.Length > 0))
        {
            if (member.AliasFor.Length > 0)
            {
                Body.Tags.AddAlias(member.Name, member.AliasFor);
                continue;
            }
            var tag = Body.Tags.Add(new Tag(member.Name, member.Type, member.Length) { Description = member.Description });
            if (member.Default.Length > 0)
            {
                L5X.L5kText.Read(tag.Element, tag.Count, member.Default);
            }
        }
    }

    /// <summary>The names the logic can use, each bound to its place in a tag of the instruction's type.</summary>
    internal static TagScope Frame(StructType type, DataRef instance)
    {
        var scope = new TagScope();
        foreach (var member in type.Members)
        {
            scope.Bind(member.Name, new TagBinding(instance.Buffer, instance.Offset + member.Offset, member.Type, member.Bit, 0 == member.Length ? [] : [member.Length]));
        }
        return scope;
    }

    // Text --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The parameters and local tags as text, one to a line: <c>Input Speed : REAL</c>, <c>InOut Queue : DINT[10]</c>,
    /// <c>Local Timer : TIMER</c>. After the type may come <c>optional</c> (for a parameter a call does not give), a first
    /// value after =, and a description after two slashes.
    /// </summary>
    public string FormatMembers() => string.Join(Environment.NewLine, Members.Select(m =>
        $"{m.Usage} {m.Name} : {m.Type.Name}{(m.Length > 0 ? $"[{m.Length}]" : "")}"
        + (m.Usage is AddOnUsage.Input or AddOnUsage.Output && !m.Required ? " optional" : "")
        + (m.AliasFor.Length > 0 ? $" alias {m.AliasFor}" : "")
        + (IsPlain(m) ? $" = {m.Default.Trim()}" : "")
        + (0 == m.Description.Length ? "" : $"  // {m.Description.ReplaceLineEndings(" ")}")));

    private static bool IsPlain(AddOnMember member) => member.Type is AtomicType && 0 == member.Length && member.Default.Trim() is not ("" or "0");

    /// <summary>Reads the members <see cref="FormatMembers"/> writes. A member that keeps its name and type keeps a first
    /// value the text does not show. A FormatException says what is wrong.</summary>
    public static List<AddOnMember> ParseMembers(string text, UserTypes types, AddOnDefinition? old = null)
    {
        var members = new List<AddOnMember>();
        foreach (string line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var match = Regex.Match(line, @"^(input|output|inout|local)\s+(\w+)\s*:\s*(\w+)\s*(?:\[\s*([0-9]{1,6})\s*\])?\s*(optional)?\s*(?:alias\s+([^=/\s]+))?\s*(?:=\s*([^/\s]+))?\s*(?://\s*(.*))?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success || !Tag.IsValidName(match.Groups[2].Value))
            {
                throw new FormatException($"\"{line}\" is not a parameter or local tag: write, for example, Input Speed : REAL");
            }
            string name = match.Groups[2].Value;
            var usage = Enum.Parse<AddOnUsage>(match.Groups[1].Value, ignoreCase: true);
            var type = types.Find(match.Groups[3].Value) ?? throw new FormatException($"There is no data type named {match.Groups[3].Value}.");
            int length = match.Groups[4].Success ? int.Parse(match.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
            string first = match.Groups[7].Value;
            if (members.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) || name.ToUpperInvariant() is "ENABLEIN" or "ENABLEOUT")
            {
                throw new FormatException($"{name} is there twice (EnableIn and EnableOut are always there).");
            }
            if (usage is AddOnUsage.Input or AddOnUsage.Output && (type is not AtomicType || length > 0))
            {
                throw new FormatException($"{line}: an {usage} parameter is a BOOL, SINT, INT, DINT, or REAL; use InOut for a structure or an array.");
            }
            if (first.Length > 0 && !Operand.TryParseNumber(first, out _, out _))
            {
                throw new FormatException($"{line}: {first} is not a number.");
            }
            var before = old?.Members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase) && ReferenceEquals(m.Type, type) && m.Length == length);
            if (0 == first.Length && null != before && !IsPlain(before))
            {
                first = before.Default;
            }
            members.Add(new AddOnMember(name, usage, type, length, !match.Groups[5].Success, match.Groups[8].Value.Trim(), first, match.Groups[6].Value));
        }
        return members;
    }
}

/// <summary>
/// An Add-On Instruction on a rung or in structured text: a tag of the instruction's type, then an argument for each
/// required parameter. With the rung true, the arguments of Input parameters are copied in, the Logic routine runs, and
/// Output parameters are copied out; EnableOut, which the logic may clear, is the rung-condition-out. With the rung false
/// the Logic does not run: the Input parameters are copied in, and if the definition has an EnableInFalse routine in use,
/// it runs and the Output parameters are copied out. Prescan prescans the Logic, then runs the Prescan routine if there is
/// one in use (1756-PM010, Scan Modes). A major fault in the logic ends the whole instruction (1756-PM014).
/// </summary>
public sealed class AddOnInstruction(AddOnDefinition definition) : Instruction
{
    /// <summary>Instructions an Add-On Instruction's logic cannot have (1756-PM010, Unavailable Instructions).</summary>
    internal static readonly HashSet<string> Unavailable = ["BRK", "EVENT", "FOR", "IOT", "JSR", "RET", "SBR"];

    public AddOnDefinition Definition => definition;

    public override string Mnemonic => definition.Name;
    public override string Title => definition.Description.Length > 0 ? definition.Description : definition.Name;
    public override StructType StructureType => definition.Type;

    /// <summary>False for an instruction with only Input parameters, which stands with the conditions.</summary>
    public override bool IsOutput => definition.Members.Any(m => m.Usage is AddOnUsage.Output or AddOnUsage.InOut);

    public override OperandKind[] Operands =>
    [
        OperandKind.Structure,
        .. definition.Arguments.Select(member => member.Usage switch
        {
            AddOnUsage.InOut => OperandKind.Reference,
            AddOnUsage.Input => ReferenceEquals(member.Type, AtomicType.Bool) ? OperandKind.BitSource : OperandKind.Source,
            _ => ReferenceEquals(member.Type, AtomicType.Bool) ? OperandKind.Bit : OperandKind.Destination,
        }),
    ];

    /// <summary>The names of the operands, for the instruction's box.</summary>
    public IEnumerable<string> Labels => definition.Arguments.Select(member => member.Name).Prepend(definition.Name);

    /// <summary>Why a tag cannot be the argument of an InOut parameter, or null when it can.</summary>
    internal string? CheckReference(int operand, DataRef place, IReadOnlyList<int> dimensions, bool isWholeArray)
    {
        var member = definition.Arguments.ElementAt(operand - 1);
        string wanted = member.Type.Name + (member.Length > 0 ? " array" : "");
        if (isWholeArray != member.Length > 0)
        {
            return $"must be a {wanted}";
        }
        bool sameType = ReferenceEquals(member.Type, AtomicType.Bool) ? place.IsBoolean : !place.IsBoolean && ReferenceEquals(place.Type, member.Type);
        return !sameType ? $"must be a {wanted}, not a {(place.IsBoolean ? "BOOL" : place.Type.Name)}"
            : member.Length > 0 && dimensions.Aggregate(1, (total, d) => total * d) < member.Length ? $"must have at least {member.Length} elements"
            : null;
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var instance = context.Resolve(element.Operands[0]);
        CopyIn(context, element, instance);
        var enableOut = instance.Member("EnableOut")!.Value;
        instance.Member("EnableIn")!.Value.SetBool(rungIn);
        enableOut.SetBool(rungIn);
        if (rungIn)
        {
            Run(context, element, instance, definition.Find(AddOnDefinition.Logic));
        }
        else if (definition.RunsEnableInFalse)
        {
            Run(context, element, instance, definition.Find(AddOnDefinition.EnableInFalse));
            enableOut.SetBool(false);
        }
        else
        {
            return false;
        }
        CopyOut(context, element, instance);
        return enableOut.GetBool();
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var instance = context.Resolve(element.Operands[0]);
        CopyIn(context, element, instance);
        instance.Member("EnableIn")!.Value.SetBool(false);
        instance.Member("EnableOut")!.Value.SetBool(false);
        InFrame(context, element, instance, body =>
        {
            if (definition.Find(AddOnDefinition.Logic) is { } logic)
            {
                context.Controller.PrescanSubroutine(body, logic);
            }
        });
        if (definition.RunsPrescan)
        {
            Run(context, element, instance, definition.Find(AddOnDefinition.Prescan));
        }
        CopyOut(context, element, instance);
    }

    private void Run(ScanContext context, InstructionElement element, DataRef instance, Routine? routine)
    {
        if (null != routine)
        {
            InFrame(context, element, instance, body => context.Controller.RunSubroutine(body, routine, []));
        }
    }

    /// <summary>Does something with the names of the logic bound to this use's tag and InOut arguments.</summary>
    private void InFrame(ScanContext context, InstructionElement element, DataRef instance, Action<Program> action)
    {
        var scope = AddOnDefinition.Frame(definition.Type, instance);
        int operand = 0;
        foreach (var member in definition.Arguments)
        {
            ++operand;
            if (AddOnUsage.InOut == member.Usage)
            {
                var place = context.Resolve(element.Operands[operand], out var dimensions);
                scope.Bind(member.Name, new TagBinding(place.Buffer, place.Offset, member.Length > 0 || !place.IsBoolean ? member.Type : place.Type,
                    member.Length > 0 ? -1 : place.Bit, member.Length > 0 ? dimensions : []));
            }
        }
        var (program, outer) = (context.Program, context.Instance);
        context.Program = definition.Body.WithTags(scope);
        context.Instance = (instance.Buffer, instance.Offset);
        ++context.AddOnDepth;
        try
        {
            action(context.Program);
        }
        finally
        {
            --context.AddOnDepth;
            context.Program = program;
            context.Instance = outer;
        }
    }

    private void CopyIn(ScanContext context, InstructionElement element, DataRef instance)
    {
        int operand = 0;
        foreach (var member in definition.Arguments)
        {
            ++operand;
            if (AddOnUsage.Input == member.Usage)
            {
                Copy(context.GetNumber(element.Operands[operand]), instance.Member(member.Name)!.Value);
            }
        }
    }

    private void CopyOut(ScanContext context, InstructionElement element, DataRef instance)
    {
        int operand = 0;
        foreach (var member in definition.Arguments)
        {
            ++operand;
            if (AddOnUsage.Output == member.Usage)
            {
                var value = instance.Member(member.Name)!.Value;
                Copy(value.IsReal ? Number.FromReal(value.GetReal()) : Number.FromInteger(value.GetInteger()), context.Resolve(element.Operands[operand]));
            }
        }
    }

    private static void Copy(Number value, DataRef into)
    {
        if (into.IsReal)
        {
            into.SetReal((float)value.AsReal);
        }
        else
        {
            into.SetInteger(value.IsReal ? (long)Math.Round(value.Real, MidpointRounding.ToEven) : value.Integer);
        }
    }
}

/// <summary>EVENT (Task): with rung-condition-in true, runs an event task once. A task that is not an event task does not
/// run. An event task already running, or waiting to, counts an overlap instead (1756-RM018, EVENT).</summary>
public sealed class TriggerEvent : Instruction
{
    public override string Mnemonic => "EVENT";
    public override string Title => "Trigger Event Task";
    public override OperandKind[] Operands => [OperandKind.TaskName];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.Controller.Trigger(context.Controller.Tasks.First(task =>
                string.Equals(task.Name, element.OperandTexts[0].Trim(), StringComparison.OrdinalIgnoreCase)));
        }
        return rungIn;
    }
}
