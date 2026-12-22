// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Text.RegularExpressions;

namespace PLCSim.Core.Data;

/// <summary>
/// Lays out a user-defined type as Logix does: members in order, each starting at a multiple of its size (2 bytes for an
/// INT, 4 for a DINT, REAL, structure, or array of BOOLs, 8 for a LINT), BOOLs side by side packed into hidden SINTs
/// from bit 0, and the whole type a multiple of 4 bytes long. L5X files list the hidden SINTs, so a type read from
/// one keeps the file's.
/// </summary>
public sealed class UserTypeBuilder(string name)
{
    private readonly List<Member> members = [];
    private int size;
    private Member? host;
    private int hostBits;
    private int hosts;

    /// <summary>Adds a member, with a number of elements for an array. A BOOL that is not an array becomes a bit of a
    /// hidden SINT.</summary>
    public UserTypeBuilder Add(string member, DataType type, int length = 0, string description = "", bool hidden = false)
    {
        if (ReferenceEquals(type, AtomicType.Bool) && 0 == length)
        {
            if (null == host || 8 == hostBits)
            {
                string stem = "ZZZZZZZZZZ" + name;
                Add((stem.Length > 36 ? stem[..36] : stem) + hosts++, AtomicType.Sint, hidden: true);
                host = members[^1];
                hostBits = 0;
            }
            return AddBit(member, host.Name, hostBits++, description, hidden);
        }
        host = null;
        int alignment = ReferenceEquals(type, AtomicType.Bool) || type is StructType ? 4 : Math.Min(8, type.Size);
        int offset = (size + alignment - 1) / alignment * alignment;
        Check(member);
        members.Add(new Member(member, type, offset, Hidden: hidden, Length: length, Description: description));
        size = checked(offset + DataType.ArraySize(type, length));
        return this;
    }

    /// <summary>Adds a BOOL that is one bit of a member already added.</summary>
    public UserTypeBuilder AddBit(string member, string target, int bit, string description = "", bool hidden = false)
    {
        var word = members.FirstOrDefault(m => string.Equals(m.Name, target, StringComparison.OrdinalIgnoreCase) && m.Bit < 0)
            ?? throw new FormatException($"{name}.{member} is a bit of {target}, which is not a member before it.");
        if (word.Type is not AtomicType { Bits: var bits } || bit < 0 || bit >= bits)
        {
            throw new FormatException($"{name}.{member}: {target} has no bit {bit}.");
        }
        Check(member);
        members.Add(new Member(member, AtomicType.Bool, word.Offset, bit, hidden, Description: description));
        return this;
    }

    private void Check(string member)
    {
        if (members.Any(m => string.Equals(m.Name, member, StringComparison.OrdinalIgnoreCase)))
        {
            throw new FormatException($"{name} has two members named {member}.");
        }
    }

    /// <summary>The finished type. A string type (Studio 5000's StringFamily) must have .LEN and .DATA.</summary>
    public StructType Build(string description = "", bool isString = false)
    {
        int characters = 0;
        if (isString)
        {
            characters = 2 == members.Count && members[0] is { Name: "LEN", Offset: 0 } && ReferenceEquals(members[0].Type, AtomicType.Dint)
                && members[1] is { Name: "DATA", Offset: 4 } && ReferenceEquals(members[1].Type, AtomicType.Sint) && members[1].Length > 0
                ? members[1].Length
                : throw new FormatException($"The string type {name} must have LEN (DINT) and DATA (SINT array).");
        }
        return new StructType(name, Math.Max(4, (size + 3) / 4 * 4), members)
        {
            IsUserDefined = true,
            Description = description,
            StringSize = characters,
        };
    }
}

/// <summary>The project's user-defined types, in an order where each type comes after the types its members use.</summary>
public sealed class UserTypes
{
    private readonly List<StructType> types = [];

    public IReadOnlyList<StructType> All => types;

    /// <summary>A type by name: one that comes with the controller, or one of the project's.</summary>
    public DataType? Find(string name) => IsMicro800 ? Micro800.MicroTypes.Find(name) ?? blocks.FirstOrDefault(b => !b.IsFunction && string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))?.Type
        : FindLogix(name);

    private readonly List<Micro800.MicroBlockDefinition> blocks = [];

    /// <summary>A Micro800 project's user-defined functions and function blocks, each after the ones it uses.</summary>
    public IReadOnlyList<Micro800.MicroBlockDefinition> Blocks => blocks;

    public Micro800.MicroBlockDefinition? FindBlock(string name) => blocks.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

    internal void SetBlocks(IEnumerable<Micro800.MicroBlockDefinition> now)
    {
        var list = now.ToList();
        blocks.Clear();
        blocks.AddRange(list);
    }

    /// <summary>What is wrong with how the user-defined functions and blocks use each other.</summary>
    internal IEnumerable<string> CheckBlocks() => Micro800.MicroBlockDefinition.CheckUses(blocks);

    /// <summary>True in a Micro800 project, which has that family's data types and no Add-On Instructions.</summary>
    internal bool IsMicro800 { get; init; }

    private DataType? FindLogix(string name) =>
        StructType.Predefined(name) ?? types.FirstOrDefault(type => string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? FindAddOn(name)?.Type;

    private readonly List<Instructions.AddOnDefinition> addOns = [];

    /// <summary>The project's Add-On Instructions, each after the ones it uses.</summary>
    public IReadOnlyList<Instructions.AddOnDefinition> AddOns => addOns;

    public Instructions.AddOnDefinition? FindAddOn(string name) =>
        addOns.FirstOrDefault(addOn => string.Equals(addOn.Name, name, StringComparison.OrdinalIgnoreCase));

    public void Add(Instructions.AddOnDefinition addOn)
    {
        if (null != Find(addOn.Name))
        {
            throw new ArgumentException($"A data type or Add-On Instruction named {addOn.Name} already exists.");
        }
        addOns.Add(addOn);
    }

    internal void Set(IEnumerable<Instructions.AddOnDefinition> all)
    {
        var next = all.ToList();
        addOns.Clear();
        addOns.AddRange(next);
    }

    public void Add(StructType type)
    {
        if (!Tag.IsValidName(type.Name) || null != Find(type.Name))
        {
            throw new ArgumentException(Tag.IsValidName(type.Name) ? $"A data type named {type.Name} already exists." : $"\"{type.Name}\" is not a valid data type name.");
        }
        types.Add(type);
    }

    internal void Set(IEnumerable<StructType> all)
    {
        var next = all.ToList();
        types.Clear();
        types.AddRange(next);
    }

    /// <summary>
    /// A type's members as text, one to a line: <c>Speed : REAL</c>, <c>Counts : DINT[10]</c>, with a description after
    /// two slashes. <see cref="Parse"/> reads it back.
    /// </summary>
    public static string Format(StructType type) => type.StringSize > 0
        ? $"STRING[{type.StringSize}]"
        : string.Join(Environment.NewLine, type.Members.Where(member => !member.Hidden).Select(member =>
            $"{member.Name} : {member.Type.Name}{(member.Length > 0 ? $"[{member.Length}]" : "")}"
            + (0 == member.Description.Length ? "" : $"  // {member.Description.ReplaceLineEndings(" ")}")));

    /// <summary>Reads a type from its members as text, or one line such as <c>STRING[20]</c> for a string type of another
    /// length. A FormatException says what is wrong.</summary>
    public StructType Parse(string name, string text)
    {
        if (!Tag.IsValidName(name) || null != StructType.Predefined(name))
        {
            throw new FormatException($"\"{name}\" cannot be the name of a data type.");
        }
        var builder = new UserTypeBuilder(name);
        var text1 = Regex.Match(text.Trim(), @"^STRING\s*\[\s*([0-9]{1,5})\s*\]$", RegexOptions.IgnoreCase);
        if (text1.Success)
        {
            return builder.Add("LEN", AtomicType.Dint).Add("DATA", AtomicType.Sint, int.Parse(text1.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
                .Build(isString: true);
        }
        int count = 0;
        foreach (string line in text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
        {
            var match = Regex.Match(line, @"^(\w+)\s*:\s*(\w+)\s*(?:\[\s*([0-9]{1,6})\s*\])?\s*(?://\s*(.*))?$");
            if (!match.Success || !Tag.IsValidName(match.Groups[1].Value))
            {
                throw new FormatException($"\"{line}\" is not a member: write Name : TYPE, or Name : TYPE[10] for an array.");
            }
            var type = Find(match.Groups[2].Value) ?? throw new FormatException($"There is no data type named {match.Groups[2].Value}.");
            if (string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                throw new FormatException($"{name} cannot have a member of its own type.");
            }
            int length = match.Groups[3].Success ? int.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
            if (match.Groups[3].Success && 0 == length)
            {
                throw new FormatException($"{line}: an array has 1 or more elements.");
            }
            if (length > 0 && ReferenceEquals(type, AtomicType.Bool) && 0 != length % 32)
            {
                throw new FormatException($"{line}: a BOOL array has a multiple of 32 elements.");
            }
            builder.Add(match.Groups[1].Value, type, length, match.Groups[4].Value.Trim());
            ++count;
        }
        return count > 0 ? builder.Build() : throw new FormatException("A data type has at least one member.");
    }
}
