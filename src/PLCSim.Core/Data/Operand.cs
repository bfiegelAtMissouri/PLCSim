// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;

namespace PLCSim.Core.Data;

/// <summary>A name in an Add-On Instruction's logic, bound to a place in the tag of one use of the instruction or to an
/// InOut argument. Dimensions are those of an array, which starts at the place.</summary>
internal readonly record struct TagBinding(byte[] Buffer, int Offset, DataType Type, int Bit, IReadOnlyList<int> Dimensions);

/// <summary>A set of tags with case-insensitive names, as Logix compares tag names.</summary>
public sealed class TagScope
{
    private readonly Dictionary<string, Tag> tags = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Tag> order = [];
    private readonly Dictionary<string, string> aliases = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<Tag> Tags => order;

    /// <summary>Alias tags: each name stands for another tag reference (Start for Local:1:I.Data.2).</summary>
    public IReadOnlyDictionary<string, string> Aliases => aliases;

    /// <summary>Adds an alias tag, a second name for another tag or part of one.</summary>
    public void AddAlias(string name, string target)
    {
        if (!Tag.IsValidName(name))
        {
            throw new ArgumentException($"\"{name}\" is not a valid tag name.");
        }
        if (tags.ContainsKey(name) || !aliases.TryAdd(name, target))
        {
            throw new ArgumentException($"A tag named {name} already exists.");
        }
    }

    private readonly HashSet<Tag> systemTags = [];

    /// <summary>True for a tag the controller makes itself (an I/O point, a status value), which a project does not save and
    /// a student cannot rename or delete.</summary>
    public bool IsSystem(Tag tag) => systemTags.Contains(tag);

    private Dictionary<string, TagBinding>? bindings;

    internal void Bind(string name, TagBinding binding) => (bindings ??= new(StringComparer.OrdinalIgnoreCase))[name] = binding;

    internal TagBinding? FindBinding(string name) => null != bindings && bindings.TryGetValue(name, out var binding) ? binding : null;

    public string? FindAlias(string name) => aliases.GetValueOrDefault(name);

    public Tag Add(Tag tag)
    {
        if (aliases.ContainsKey(tag.Name) || !tags.TryAdd(tag.Name, tag))
        {
            throw new ArgumentException($"A tag named {tag.Name} already exists.");
        }
        order.Add(tag);
        return tag;
    }

    /// <summary>Adds an I/O module's tag (Local:1:I), whose name has colons and so is not a valid user tag name.</summary>
    internal Tag AddModuleTag(Tag tag)
    {
        tags.Add(tag.Name, tag);
        systemTags.Add(tag);
        order.Add(tag);
        return tag;
    }

    /// <summary>Takes away the tag of a module that is removed.</summary>
    internal void RemoveModuleTag(Tag tag)
    {
        systemTags.Remove(tag);
        Remove(tag.Name);
    }

    /// <summary>True when the scope has a tag or alias tag of this name.</summary>
    public bool Contains(string name) => tags.ContainsKey(name) || aliases.ContainsKey(name);

    /// <summary>Renames a tag or alias tag, keeping its place. An ArgumentException says why the name was refused.</summary>
    internal void Rename(string from, string to)
    {
        if (!Tag.IsValidName(to))
        {
            throw new ArgumentException($"\"{to}\" is not a valid tag name.");
        }
        if (!string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && Contains(to))
        {
            throw new ArgumentException($"A tag named {to} already exists.");
        }
        if (tags.Remove(from, out var tag))
        {
            tag.Name = to;
            tags.Add(to, tag);
        }
        else if (aliases.Remove(from, out string? target))
        {
            aliases.Add(to, target);
        }
        else
        {
            throw new ArgumentException($"There is no tag named {from}.");
        }
    }

    /// <summary>Changes what the alias tags stand for, to follow a renamed tag.</summary>
    internal void ChangeAliasTargets(Func<string, string> change)
    {
        foreach (string name in aliases.Keys.ToList())
        {
            aliases[name] = change(aliases[name]);
        }
    }

    /// <summary>Puts a tag in the place of the one with its name.</summary>
    internal void Replace(Tag tag)
    {
        order[order.IndexOf(tags[tag.Name])] = tag;
        tags[tag.Name] = tag;
    }

    public Tag? Find(string name) => tags.GetValueOrDefault(name);

    /// <summary>Deletes a tag or an alias tag. Rungs that use it then fail to verify until it is created again.</summary>
    public bool Remove(string name)
    {
        if (tags.Remove(name, out var tag))
        {
            order.Remove(tag);
            return true;
        }
        return aliases.Remove(name);
    }
}

/// <summary>Raised when an operand does not name a valid place: the controller reports this as a fault.</summary>
public sealed class OperandException(string message, int faultType = 0, int faultCode = 0) : Exception(message)
{
    /// <summary>The major fault type and code the controller takes for this, or 0 when the program is simply
    /// not valid (an error Studio 5000 reports when verifying, before the program could run).</summary>
    public int FaultType { get; } = faultType;

    public int FaultCode { get; } = faultCode;
}

/// <summary>
/// An instruction operand as written in the rung: an immediate number (5, 2.5, 16#FF) or a tag reference
/// (Start, Timer1.DN, Count.3, Values[2], Values[Index].ACC, Local:1:I.Data.0).
/// </summary>
public sealed class Operand
{
    private readonly Segment[] path;

    private Operand(string text, double? constant, bool isRealConstant, Segment[] path)
    {
        Text = text;
        Constant = constant;
        IsRealConstant = isRealConstant;
        this.path = path;
    }

    public string Text { get; }

    /// <summary>The value of an immediate operand, or null for a tag reference.</summary>
    public double? Constant { get; }

    public bool IsRealConstant { get; }

    /// <summary>True for a TIME written as T#3s, whose value is in milliseconds (Micro800 only).</summary>
    public bool IsTimeConstant { get; private init; }

    /// <summary>The characters of a STRING written as 'text' (Micro800 only), or null.</summary>
    public string? TextConstant { get; private init; }

    public bool IsConstant => Constant.HasValue;

    /// <summary>The tag name the reference starts with, or null for an immediate value.</summary>
    public string? BaseName => path.Length > 0 ? path[0].Name : null;

    public override string ToString() => Text;

    /// <summary>A part of a reference: a name with its array indexes, or a bit number (which may be worked out as the
    /// rung runs: Word.[Index]).</summary>
    private readonly record struct Segment(string Name, Index[]? Indexes, int Bit, Index? BitIndex = null);

    /// <summary>An array index: a number or tag, or an expression of them (Position + 1).</summary>
    private sealed record Index(Operand? Value, Instructions.Expression? Expression)
    {
        public static Index Parse(string text)
        {
            try
            {
                return new Index(Operand.Parse(text), null);
            }
            catch (OperandException) when (text.AsSpan().IndexOfAny(" +-*/(") >= 0)
            {
                return new Index(null, Instructions.Expression.Parse(text, allowComparisons: false));
            }
        }

        /// <summary>True for an index written as a number, not a tag or an expression.</summary>
        public bool IsNumber => true == Value?.IsConstant;

        public long Resolve(TagScope? program, TagScope controller) => null != Expression
            ? Expression.EvaluateIndex(operand => Number(operand, program, controller))
            : Number(Value!, program, controller);

        private static long Number(Operand operand, TagScope? program, TagScope controller)
        {
            if (operand.IsConstant)
            {
                return (long)operand.Constant!.Value;
            }
            var place = operand.Resolve(program, controller);
            return place.Type is AtomicType && !place.IsReal
                ? place.GetInteger()
                : throw new OperandException($"The array index {operand.Text} must be a SINT, INT, or DINT.");
        }
    }

    /// <summary>True when the reference ends in an array index (Values[2], Station.Values[2]).</summary>
    public bool IsElement => path.Length > 0 && null != path[^1].Indexes;

    public static Operand Parse(string text)
    {
        text = text.Trim();
        if (0 == text.Length || "?" == text)
        {
            throw new OperandException("An operand is missing.");
        }
        if (TryParseNumber(text, out double value, out bool isReal))
        {
            return new Operand(text, value, isReal, []);
        }
        if (Micro800.TimeText.TryParse(text, out long milliseconds))
        {
            return new Operand(text, milliseconds, false, []) { IsTimeConstant = true };
        }
        if (text.Length >= 2 && text.StartsWith('\'') && text.EndsWith('\''))
        {
            return new Operand(text, 0, false, []) { TextConstant = StringText.Unquote(text) };
        }
        var segments = new List<Segment>();
        int position = 0;
        // The first name may hold colons (Local:1:I); later names may not.
        segments.Add(new Segment(ReadName(text, ref position, allowColons: true), null, -1));
        while (position < text.Length)
        {
            char c = text[position];
            if ('[' == c)
            {
                int close = FindClose(text, position);
                var last = segments[^1];
                if (null != last.Indexes || last.Bit >= 0 || null != last.BitIndex)
                {
                    throw new OperandException($"\"{text}\" is not a valid operand.");
                }
                segments[^1] = last with { Indexes = [.. SplitIndexes(text[(position + 1)..close]).Select(Index.Parse)] };
                position = close + 1;
            }
            else if ('.' == c)
            {
                ++position;
                if (position < text.Length && '[' == text[position])
                {
                    int close = FindClose(text, position);
                    segments.Add(new Segment("", null, -1, Index.Parse(text[(position + 1)..close])));
                    position = close + 1;
                }
                else if (position < text.Length && char.IsAsciiDigit(text[position]))
                {
                    int start = position;
                    while (position < text.Length && char.IsAsciiDigit(text[position]))
                    {
                        ++position;
                    }
                    segments.Add(new Segment("", null, int.Parse(text[start..position], CultureInfo.InvariantCulture)));
                }
                else
                {
                    segments.Add(new Segment(ReadName(text, ref position, allowColons: false), null, -1));
                }
            }
            else
            {
                throw new OperandException($"\"{text}\" is not a valid operand.");
            }
        }
        return new Operand(text, null, false, [.. segments]);
    }

    private static string ReadName(string text, ref int position, bool allowColons)
    {
        int start = position;
        while (position < text.Length
               && (char.IsAsciiLetterOrDigit(text[position]) || '_' == text[position] || (allowColons && ':' == text[position])))
        {
            ++position;
        }
        if (start == position)
        {
            throw new OperandException($"\"{text}\" is not a valid operand.");
        }
        return text[start..position];
    }

    /// <summary>The indexes of a two- or three-dimensional element, split at the commas that are not inside another
    /// index.</summary>
    private static IEnumerable<string> SplitIndexes(string text)
    {
        int depth = 0;
        int start = 0;
        for (int i = 0; i < text.Length; ++i)
        {
            depth += text[i] is '[' or '(' ? 1 : text[i] is ']' or ')' ? -1 : 0;
            if (',' == text[i] && 0 == depth)
            {
                yield return text[start..i];
                start = i + 1;
            }
        }
        yield return text[start..];
    }

    private static int FindClose(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; ++i)
        {
            if ('[' == text[i])
            {
                ++depth;
            }
            else if (']' == text[i] && 0 == --depth)
            {
                return i;
            }
        }
        throw new OperandException($"\"{text}\" has a [ without a ].");
    }

    /// <summary>
    /// Reads an immediate value: decimal integers, IEC radix integers (2#0101, 8#17, 16#FF, with optional
    /// underscores between digits), and REAL values (1.5, 2.0e-3).
    /// </summary>
    public static bool TryParseNumber(string text, out double value, out bool isReal)
    {
        value = 0;
        isReal = false;
        string t = text.Replace("_", "", StringComparison.Ordinal);
        if (0 == t.Length || !(char.IsAsciiDigit(t[0]) || '-' == t[0] || '+' == t[0] || '.' == t[0]))
        {
            return false;
        }
        int hash = t.IndexOf('#', StringComparison.Ordinal);
        if (hash > 0)
        {
            int radix = t[..hash] switch { "2" => 2, "8" => 8, "16" => 16, _ => 0 };
            if (0 == radix)
            {
                return false;
            }
            try
            {
                value = Convert.ToInt64(t[(hash + 1)..], radix);
                return true;
            }
            catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException)
            {
                return false; // not digits of that base, or more of them than any data type holds
            }
        }
        if (long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer))
        {
            value = integer;
            return true;
        }
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            isReal = true;
            return true;
        }
        return false;
    }

    /// <summary>Finds the place a tag reference names, looking in the program's tags first and then the
    /// controller's, as Logix does.</summary>
    public DataRef Resolve(TagScope? program, TagScope controller) => Resolve(program, controller, out _);

    /// <summary>True while a program is checked rather than run.</summary>
    [ThreadStatic]
    private static bool isChecking;

    /// <summary>
    /// Finds a place of the type the reference names, to check a program before it runs. The value a tag has now says nothing about
    /// the value it will have, so an index held in a tag counts as 0 when it is out of range now. An index written as a number
    /// must be in the array.
    /// </summary>
    public DataRef ResolveToCheck(TagScope? program, TagScope controller, out IReadOnlyList<int> dimensions)
    {
        bool before = isChecking;
        isChecking = true;
        try
        {
            return Resolve(program, controller, out dimensions);
        }
        finally
        {
            isChecking = before;
        }
    }

    public DataRef ResolveToCheck(TagScope? program, TagScope controller) => ResolveToCheck(program, controller, out _);

    /// <summary>The same, with the dimensions of the array the reference ends in an element of (empty when it does
    /// not).</summary>
    public DataRef Resolve(TagScope? program, TagScope controller, out IReadOnlyList<int> dimensions)
    {
        dimensions = [];
        if (IsConstant)
        {
            throw new OperandException($"{Text} is an immediate value, not a tag.");
        }
        var first = path[0];
        var binding = program?.FindBinding(first.Name);
        var tag = null != binding ? null : program?.Find(first.Name) ?? controller.Find(first.Name);
        if (null == tag && null == binding)
        {
            // An alias tag: resolve what it stands for, with the rest of the reference after it.
            string alias = program?.FindAlias(first.Name) ?? controller.FindAlias(first.Name)
                ?? throw new OperandException($"The tag {first.Name} does not exist.");
            return Parse(alias + Text[first.Name.Length..]).Resolve(program, controller, out dimensions);
        }
        DataRef place;
        if (binding is { } bound)
        {
            if (null != first.Indexes != bound.Dimensions.Count > 0)
            {
                throw new OperandException($"{Text}: {first.Name} is {(null == first.Indexes ? "an array; give an element" : "not an array")}.");
            }
            place = null == first.Indexes
                ? new DataRef(bound.Buffer, bound.Offset, bound.Type, bound.Bit)
                : ElementAt(bound.Buffer, bound.Offset, bound.Type, bound.Dimensions, first.Name, first.Indexes, program, controller);
            dimensions = bound.Dimensions;
        }
        else if (null != first.Indexes)
        {
            if (!tag!.IsArray)
            {
                throw new OperandException($"{Text}: {tag.Name} is not an array.");
            }
            place = ElementAt(tag.Data, 0, tag.Type, tag.Dimensions, tag.Name, first.Indexes, program, controller);
            dimensions = tag.Dimensions;
        }
        else
        {
            place = tag!.IsArray
                ? throw new OperandException($"{tag.Name} is an array; give an element: {tag.Name}[{string.Join(',', tag.Dimensions.Select(_ => "0"))}].")
                : tag.Ref;
        }
        for (int i = 1; i < path.Length; ++i)
        {
            var segment = path[i];
            dimensions = [];
            if (segment.Bit >= 0 || null != segment.BitIndex)
            {
                if (place.IsBit || place.Type is not AtomicType { Bits: > 0 } atomic)
                {
                    throw new OperandException($"{Text}: {(place.IsBoolean ? "a BOOL" : place.Type.Name)} has no bits to address.");
                }
                long bit = segment.BitIndex?.Resolve(program, controller) ?? segment.Bit;
                if (isChecking && null != segment.BitIndex && (bit < 0 || bit >= atomic.Bits))
                {
                    bit = 0;
                }
                if (bit < 0 || bit >= atomic.Bits)
                {
                    string message = $"{Text}: {(atomic.Name.StartsWith('I') ? "an" : "a")} {atomic} has bits 0 to {atomic.Bits - 1}, not {bit}.";
                    throw null == segment.BitIndex ? new OperandException(message) : new OperandException(message, 4, 20);
                }
                place = place with { Bit = (int)bit };
                continue;
            }
            if (place.IsBit || place.Type is not StructType structure || structure.Find(segment.Name) is not { Hidden: false } member)
            {
                throw new OperandException($"{Text}: {(place.IsBoolean ? "a BOOL" : place.Type.Name)} has no member {segment.Name}.");
            }
            if (member.Length > 0)
            {
                // An array member, such as a STRING's .DATA[0].
                dimensions = [member.Length];
                place = null != segment.Indexes
                    ? ElementAt(place.Buffer, place.Offset + member.Offset, member.Type, dimensions, member.Name, segment.Indexes, program, controller)
                    : throw new OperandException($"{Text}: {member.Name} is an array; give an element: {member.Name}[0].");
                continue;
            }
            if (null != segment.Indexes)
            {
                throw new OperandException($"{Text}: {member.Name} is not an array.");
            }
            place = place.Member(member);
        }
        return place;
    }

    private static DataRef ElementAt(byte[] data, int offset, DataType type, IReadOnlyList<int> dimensions, string name, Index[] indexes,
        TagScope? program, TagScope controller)
    {
        if (indexes.Length != dimensions.Count)
        {
            throw new OperandException($"{name} has {dimensions.Count} dimension{(1 == dimensions.Count ? "" : "s")}, not {indexes.Length}.");
        }
        int flat = 0;
        int length = 1;
        for (int d = 0; d < indexes.Length; ++d)
        {
            long i = indexes[d].Resolve(program, controller);
            if (isChecking && (i < 0 || i >= dimensions[d]))
            {
                i = indexes[d].IsNumber ? throw new OperandException($"The array index {i} is outside 0 to {dimensions[d] - 1}.") : 0;
            }
            if (i < 0 || i >= dimensions[d])
            {
                // Major fault type 4, code 20: array subscript too large or negative.
                throw new OperandException($"The array index {i} is outside 0 to {dimensions[d] - 1}.", 4, 20);
            }
            flat = flat * dimensions[d] + (int)i;
            length *= dimensions[d];
        }
        return DataRef.ElementOf(data, offset, type, length, flat);
    }
}
