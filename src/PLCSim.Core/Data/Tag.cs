// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Buffers.Binary;

namespace PLCSim.Core.Data;

/// <summary>A tag: a name, a type, its array dimensions if any, and the bytes that hold its value.</summary>
public sealed class Tag
{
    public Tag(string name, DataType type, int length = 0)
        : this(name, type, 0 == length ? [] : [length])
    {
    }

    /// <summary>A tag with one to three array dimensions, or none for a single value.</summary>
    public Tag(string name, DataType type, IReadOnlyList<int> dimensions)
        : this(type, dimensions, name)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException($"\"{name}\" is not a valid tag name.", nameof(name));
        }
        if (dimensions.Count > 3 || dimensions.Any(d => d < 1))
        {
            throw new ArgumentException("An array has one, two, or three dimensions, each of 1 or more elements.", nameof(dimensions));
        }
        if (Elements(dimensions) * Math.Max(1, type.Size) > MaximumBytes)
        {
            throw new ArgumentException($"{name} would take more than {MaximumBytes / 1_000_000} MB.", nameof(dimensions));
        }
    }

    /// <summary>A system or module tag (S:FS, Local:1:I), whose name is not a valid user tag name.</summary>
    internal Tag(DataType type, int length, string name)
        : this(type, 0 == length ? [] : [length], name)
    {
    }

    private Tag(DataType type, IReadOnlyList<int> dimensions, string name)
    {
        Name = name;
        Type = type;
        Dimensions = dimensions;
        Length = 0 == dimensions.Count ? 0 : (int)Elements(dimensions);
        Data = new byte[Math.Min(DataType.ArraySize(type, Length), MaximumBytes)];
        if (type is StructType { Defaults: { } defaults })
        {
            for (int i = 0; i < Count; ++i)
            {
                defaults(Element(i));
            }
        }
    }

    /// <summary>The largest tag PLCSim makes. The lab controller's whole user memory is smaller than this.</summary>
    private const int MaximumBytes = 2_000_000;

    /// <summary>The number of elements, or just more than any tag may have: the product of three sizes can be too large for a
    /// number.</summary>
    private static long Elements(IReadOnlyList<int> dimensions) => dimensions.Aggregate(1L, (total, d) => Math.Min(total * Math.Max(0, d), MaximumBytes + 1L));

    public string Name { get; internal set; }

    public DataType Type { get; }

    /// <summary>The number of elements in each of the array's dimensions, first to last; empty for a single value.</summary>
    public IReadOnlyList<int> Dimensions { get; }

    /// <summary>The number of elements of an array tag in all its dimensions, or 0 for a single value.</summary>
    public int Length { get; }

    public bool IsArray => Length > 0;

    /// <summary>The number of values: the elements of an array, or 1.</summary>
    public int Count => Math.Max(1, Length);

    /// <summary>Element <paramref name="index"/> of an array, counted through its dimensions with the last one changing
    /// fastest, as they stand in memory; or the value of a tag that is not an array.</summary>
    public DataRef Element(int index) => IsArray ? DataRef.ElementOf(Data, 0, Type, Length, index) : Ref;

    /// <summary>The type as Studio 5000 writes it: DINT, or DINT[4,5] for an array.</summary>
    public string TypeText => IsArray ? $"{Type.Name}[{string.Join(',', Dimensions)}]" : Type.Name;

    public byte[] Data { get; }

    public string Description { get; set; } = "";

    /// <summary>For a Micro800 variable, the value it starts with, as typed (T#3s, TRUE, 2.5), or empty for 0.</summary>
    public string Initial { get; private set; } = "";

    /// <summary>For a Micro800 variable, whether it keeps its value without power.</summary>
    public bool IsRetained { get; set; }

    /// <summary>Sets the initial value, and the value with it. Returns why the text was refused, or null.</summary>
    public string? SetInitial(string text)
    {
        string t = text.Trim();
        if (Type is not AtomicType && !Ref.IsString)
        {
            return 0 == t.Length ? null : $"A {Type.Name} has no initial value.";
        }
        string value = t.ToUpperInvariant() switch { "TRUE" => "1", "FALSE" => "0", _ => t };
        var trial = new Tag(Type, Length, Name);
        if (t.Length > 0 && trial.Element(0).SetFromText(value) is { } problem)
        {
            return problem;
        }
        Initial = t;
        Initialize();
        return null;
    }

    /// <summary>Puts the variable at its initial value: every element of an array, and 0 where there is none.</summary>
    internal void Initialize()
    {
        Array.Clear(Data);
        if (Type is StructType { Defaults: { } defaults })
        {
            for (int i = 0; i < Count; ++i)
            {
                defaults(Element(i));
            }
        }
        if (Initial.Length > 0)
        {
            string value = Initial.ToUpperInvariant() switch { "TRUE" => "1", "FALSE" => "0", _ => Initial };
            for (int i = 0; i < Count; ++i)
            {
                Element(i).SetFromText(value);
            }
        }
    }

    /// <summary>For a tag whose values an L5X file held in a form PLCSim reads only in part: its bytes as they were read, and
    /// the file's own data, which is written back while the bytes have not changed.</summary>
    internal (byte[] Read, IReadOnlyList<System.Xml.Linq.XElement> Data)? FileData { get; set; }

    /// <summary>A reference to the whole tag (a single value, not an array).</summary>
    public DataRef Ref => new(Data, 0, Type);

    /// <summary>
    /// Logix tag names: up to 40 characters of letters, digits, and underscores, starting with a letter or an
    /// underscore, with no two underscores in a row and no underscore at the end (Logix 5000 Controllers Design
    /// Considerations, 1756-RM094).
    /// </summary>
    public static bool IsValidName(string name)
    {
        if (name.Length is 0 or > 40 || !(char.IsAsciiLetter(name[0]) || '_' == name[0]) || name.EndsWith('_')
            || name.Contains("__", StringComparison.Ordinal))
        {
            return false;
        }
        return name.All(c => char.IsAsciiLetterOrDigit(c) || '_' == c);
    }
}

/// <summary>
/// A place in a tag's bytes: a value of a given type at an offset, or (with Bit 0 or more) one bit of the integer
/// there. Values are little-endian, as on the controller.
/// </summary>
public readonly record struct DataRef(byte[] Buffer, int Offset, DataType Type, int Bit = -1)
{
    public bool IsBit => Bit >= 0;

    /// <summary>For an element of an array, where the array ends in the buffer; 0 otherwise.</summary>
    public int ArrayEnd { get; init; }

    /// <summary>Where an instruction that works on elements from this place must stop: the end of its array, or of the
    /// tag.</summary>
    public int End => ArrayEnd > 0 ? ArrayEnd : Buffer.Length;

    /// <summary>
    /// Element <paramref name="index"/> of an array that starts at <paramref name="offset"/>. The elements of a BOOL array
    /// are the bits of DINTs, 32 to each, as Logix stores them.
    /// </summary>
    public static DataRef ElementOf(byte[] buffer, int offset, DataType type, int length, int index)
    {
        int end = offset + DataType.ArraySize(type, length);
        return ReferenceEquals(type, AtomicType.Bool)
            ? new DataRef(buffer, offset + 4 * (index / 32), AtomicType.Dint, index % 32) { ArrayEnd = end }
            : new DataRef(buffer, offset + index * type.Size, type) { ArrayEnd = end };
    }

    /// <summary>True when this is a BOOL tag or member, or one bit of an integer.</summary>
    public bool IsBoolean => IsBit || ReferenceEquals(Type, AtomicType.Bool);

    public bool GetBool()
    {
        if (IsBit)
        {
            return 0 != ((Buffer[Offset + Bit / 8] >> (Bit % 8)) & 1);
        }
        if (ReferenceEquals(Type, AtomicType.Bool))
        {
            return 0 != Buffer[Offset];
        }
        throw new InvalidOperationException($"A {Type} is not a BOOL.");
    }

    public void SetBool(bool value)
    {
        if (IsBit)
        {
            int index = Offset + Bit / 8;
            byte mask = (byte)(1 << (Bit % 8));
            Buffer[index] = value ? (byte)(Buffer[index] | mask) : (byte)(Buffer[index] & ~mask);
        }
        else if (ReferenceEquals(Type, AtomicType.Bool))
        {
            // A BOOL holds 1 for true; Logix shows any BOOL as 0 or 1.
            Buffer[Offset] = value ? (byte)1 : (byte)0;
        }
        else
        {
            throw new InvalidOperationException($"A {Type} is not a BOOL.");
        }
    }

    /// <summary>The value as a signed 64-bit integer (a BOOL or bit as 0 or 1).</summary>
    public long GetInteger()
    {
        if (IsBoolean)
        {
            return GetBool() ? 1 : 0;
        }
        var span = Buffer.AsSpan(Offset);
        return ((AtomicType)Type).Kind switch
        {
            AtomicKind.Sint => (sbyte)span[0],
            AtomicKind.Int => BinaryPrimitives.ReadInt16LittleEndian(span),
            AtomicKind.Dint => BinaryPrimitives.ReadInt32LittleEndian(span),
            AtomicKind.Lint => BinaryPrimitives.ReadInt64LittleEndian(span),
            AtomicKind.Usint => span[0],
            AtomicKind.Uint => BinaryPrimitives.ReadUInt16LittleEndian(span),
            AtomicKind.Udint or AtomicKind.Time => BinaryPrimitives.ReadUInt32LittleEndian(span),
            _ => throw new InvalidOperationException($"A {Type} is not an integer."),
        };
    }

    /// <summary>Stores the low bits of an integer: a value too large for the type keeps only the bits that fit, as
    /// a two's complement store does.</summary>
    public void SetInteger(long value)
    {
        if (IsBoolean)
        {
            SetBool(0 != (value & 1));
            return;
        }
        var span = Buffer.AsSpan(Offset);
        switch (((AtomicType)Type).Kind)
        {
            case AtomicKind.Sint:
            case AtomicKind.Usint:
                span[0] = (byte)value;
                break;
            case AtomicKind.Int:
            case AtomicKind.Uint:
                BinaryPrimitives.WriteInt16LittleEndian(span, (short)value);
                break;
            case AtomicKind.Dint:
            case AtomicKind.Udint:
            case AtomicKind.Time:
                BinaryPrimitives.WriteInt32LittleEndian(span, (int)value);
                break;
            case AtomicKind.Lint:
                BinaryPrimitives.WriteInt64LittleEndian(span, value);
                break;
            default:
                throw new InvalidOperationException($"A {Type} is not an integer.");
        }
    }

    public float GetReal() => BinaryPrimitives.ReadSingleLittleEndian(Buffer.AsSpan(Offset));

    public void SetReal(float value) => BinaryPrimitives.WriteSingleLittleEndian(Buffer.AsSpan(Offset), value);

    public bool IsReal => !IsBit && Type is AtomicType { Kind: AtomicKind.Real };

    public bool IsTime => !IsBit && ReferenceEquals(Type, AtomicType.Time);

    public bool IsString => StringSize > 0;

    /// <summary>The most characters a string type holds, or 0 for another type.</summary>
    public int StringSize => !IsBit && Type is StructType { StringSize: var size } ? size : 0;

    /// <summary>The characters of a string, or null when its .LEN is outside 0 to the size of .DATA.</summary>
    public string? GetText()
    {
        int length = BinaryPrimitives.ReadInt32LittleEndian(Buffer.AsSpan(Offset));
        return length < 0 || length > StringSize
            ? null
            : System.Text.Encoding.Latin1.GetString(Buffer, Offset + 4, length);
    }

    /// <summary>Sets a STRING's characters and .LEN. The rest of .DATA is cleared. Characters past its size are left
    /// out.</summary>
    public void SetText(string text)
    {
        var bytes = System.Text.Encoding.Latin1.GetBytes(text.Length > StringSize ? text[..StringSize] : text);
        BinaryPrimitives.WriteInt32LittleEndian(Buffer.AsSpan(Offset), bytes.Length);
        var data = Buffer.AsSpan(Offset + 4, StringSize);
        data.Clear();
        bytes.CopyTo(data);
    }

    /// <summary>The value as a double, for comparisons and display.</summary>
    public double GetNumber() => IsReal ? GetReal() : GetInteger();

    /// <summary>A member of a structure value.</summary>
    public DataRef Member(Member member) =>
        new(Buffer, Offset + member.Offset, member.Type, member.Bit);

    /// <summary>A member of a structure value by name, or null when the type has no such member.</summary>
    public DataRef? Member(string name) =>
        Type is StructType structure && structure.Find(name) is { } member ? Member(member) : null;

    /// <summary>The value as the tag list shows it: 0 or 1, an integer, a REAL, or a STRING's characters in quotes;
    /// empty for another structure.</summary>
    public string Format() =>
        IsString ? StringText.Quote(GetText() ?? "")
        : IsBoolean ? (GetBool() ? "1" : "0")
        : IsTime ? Micro800.TimeText.Format(GetInteger())
        : IsReal ? GetReal().ToString("G7", System.Globalization.CultureInfo.InvariantCulture)
        : Type is AtomicType ? GetInteger().ToString(System.Globalization.CultureInfo.InvariantCulture)
        : "";

    /// <summary>
    /// Sets the value from text typed in the tag list, as Studio 5000's Value column takes it: 0 or 1 for a BOOL; for
    /// an integer, a decimal value in the type's range or a radix value (2#, 8#, 16#) that fits its bits; any number
    /// for a REAL. Returns why the text was refused, or null when the value was set.
    /// </summary>
    public string? SetFromText(string text)
    {
        if (IsString)
        {
            string characters = StringText.Unquote(text);
            if (characters.Length > StringSize)
            {
                return $"A STRING holds up to {StringSize} characters.";
            }
            if (characters.Any(c => c > 255))
            {
                return "A STRING holds ASCII characters only.";
            }
            SetText(characters);
            return null;
        }
        if (Type is not AtomicType atomic)
        {
            return $"A {Type.Name} has no single value: choose one of its members or elements.";
        }
        string trimmed = text.Trim();
        if (IsTime)
        {
            if (!Micro800.TimeText.TryParse(trimmed, out long milliseconds))
            {
                return $"\"{trimmed}\" is not a time: write it as T#3s, T#1m30s, or T#250ms.";
            }
            SetInteger(milliseconds);
            return null;
        }
        bool radix = trimmed.Contains('#', StringComparison.Ordinal);
        if (!Operand.TryParseNumber(trimmed, out double value, out bool isReal))
        {
            return $"\"{trimmed}\" is not a number.";
        }
        if (IsBoolean)
        {
            if (isReal || value is not (0 or 1))
            {
                return "A BOOL is 0 or 1.";
            }
            SetBool(1 == value);
            return null;
        }
        if (IsReal)
        {
            SetReal((float)value);
            return null;
        }
        if (isReal)
        {
            return $"{atomic.Name} values are whole numbers.";
        }
        long integer = (long)value;
        int bits = atomic.Bits;
        long largestPattern = bits >= 64 ? long.MaxValue : (1L << bits) - 1;
        long min = atomic.IsUnsigned ? 0 : bits >= 64 ? long.MinValue : -(1L << (bits - 1));
        long max = atomic.IsUnsigned ? largestPattern : bits >= 64 ? long.MaxValue : (1L << (bits - 1)) - 1;
        if (radix ? integer < 0 || integer > largestPattern : integer < min || integer > max)
        {
            return $"{atomic.Name} values are {min} to {max}.";
        }
        SetInteger(integer);
        return null;
    }
}

/// <summary>
/// Strings as Logix Designer shows and L5X files write them: in single quotes, with a dollar sign before a character
/// that needs one ($$, $'), for a control character ($L line feed, $N new line, $P form feed, $R carriage return, $T
/// tab), and with two hexadecimal digits for any other code ($06).
/// </summary>
public static class StringText
{
    public static string Quote(string text)
    {
        var quoted = new System.Text.StringBuilder("'");
        foreach (char c in text)
        {
            quoted.Append(c switch
            {
                '$' => "$$",
                '\'' => "$'",
                '\n' => "$L",
                '\f' => "$P",
                '\r' => "$R",
                '\t' => "$T",
                < ' ' or > '~' => $"${(int)c:X2}",
                _ => c.ToString(),
            });
        }
        return quoted.Append('\'').ToString();
    }

    /// <summary>The characters that text stands for, with or without its quotes.</summary>
    public static string Unquote(string text)
    {
        string t = text.Trim();
        t = t.Length >= 2 && t.StartsWith('\'') && t.EndsWith('\'') ? t[1..^1] : text;
        var characters = new System.Text.StringBuilder();
        for (int i = 0; i < t.Length; ++i)
        {
            if ('$' != t[i] || i + 1 == t.Length)
            {
                characters.Append(t[i]);
                continue;
            }
            char next = char.ToUpperInvariant(t[++i]);
            if (i + 1 < t.Length && char.IsAsciiHexDigit(next) && char.IsAsciiHexDigit(t[i + 1]))
            {
                characters.Append((char)Convert.ToInt32(t.Substring(i, 2), 16));
                ++i;
                continue;
            }
            characters.Append(next switch { 'L' => "\n", 'N' => "\r\n", 'P' => "\f", 'R' => "\r", 'T' => "\t", _ => t[i].ToString() });
        }
        return characters.ToString();
    }
}
