// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;

namespace PLCSim.Core.Data;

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
        order.Add(tag);
        return tag;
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

    public bool IsConstant => Constant.HasValue;

    /// <summary>The tag name the reference starts with, or null for an immediate value.</summary>
    public string? BaseName => path.Length > 0 ? path[0].Name : null;

    public override string ToString() => Text;

    private readonly record struct Segment(string Name, Operand? Index, int Bit);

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
                var index = Parse(text[(position + 1)..close]);
                var last = segments[^1];
                if (null != last.Index)
                {
                    throw new OperandException($"{text}: only one-dimensional arrays are supported so far.");
                }
                segments[^1] = last with { Index = index };
                position = close + 1;
            }
            else if ('.' == c)
            {
                ++position;
                if (position < text.Length && char.IsAsciiDigit(text[position]))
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
            catch (FormatException)
            {
                return false;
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
    public DataRef Resolve(TagScope? program, TagScope controller)
    {
        if (IsConstant)
        {
            throw new OperandException($"{Text} is an immediate value, not a tag.");
        }
        var first = path[0];
        var tag = program?.Find(first.Name) ?? controller.Find(first.Name);
        DataRef place;
        if (null == tag)
        {
            // An alias tag: resolve what it stands for, then the rest of the reference from there.
            string alias = program?.FindAlias(first.Name) ?? controller.FindAlias(first.Name)
                ?? throw new OperandException($"The tag {first.Name} does not exist.");
            if (null != first.Index)
            {
                throw new OperandException($"{Text}: indexing an alias tag is not supported yet.");
            }
            place = Parse(alias).Resolve(program, controller);
        }
        else if (null != first.Index)
        {
            place = Element(tag.Data, 0, tag.Type, tag.Length, first.Index, program, controller);
        }
        else
        {
            place = tag.IsArray ? throw new OperandException($"{tag.Name} is an array; give an element: {tag.Name}[0].")
                : tag.Ref;
        }
        for (int i = 1; i < path.Length; ++i)
        {
            var segment = path[i];
            if (segment.Bit >= 0)
            {
                if (place.IsBit || place.Type is not AtomicType { Bits: > 0 } atomic)
                {
                    throw new OperandException($"{Text}: {place.Type} has no bits to address.");
                }
                if (segment.Bit >= atomic.Bits)
                {
                    throw new OperandException($"{Text}: a {atomic} has bits 0 to {atomic.Bits - 1}.");
                }
                place = place with { Bit = segment.Bit };
                continue;
            }
            if (place.Type is not StructType structure || structure.Find(segment.Name) is not { } member || member.Hidden)
            {
                throw new OperandException($"{Text}: {place.Type} has no member {segment.Name}.");
            }
            if (member.Length > 0)
            {
                // An array member, such as a STRING's .DATA[0].
                place = null != segment.Index
                    ? Element(place.Buffer, place.Offset + member.Offset, member.Type, member.Length, segment.Index, program, controller)
                    : throw new OperandException($"{Text}: {member.Name} is an array; give an element: {member.Name}[0].");
                continue;
            }
            if (null != segment.Index)
            {
                throw new OperandException($"{Text}: {member.Name} is not an array.");
            }
            place = place.Member(member);
        }
        return place;
    }

    private static DataRef Element(byte[] data, int offset, DataType type, int length, Operand index,
        TagScope? program, TagScope controller)
    {
        long i = index.IsConstant ? (long)index.Constant!.Value : index.Resolve(program, controller).GetInteger();
        if (i < 0 || i >= length)
        {
            // Major fault type 4, code 20: array subscript too large or negative.
            throw new OperandException($"The array index {i} is outside 0 to {length - 1}.", 4, 20);
        }
        return new DataRef(data, offset + (int)i * type.Size, type);
    }
}
