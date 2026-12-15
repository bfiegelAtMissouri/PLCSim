// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Buffers.Binary;

namespace PLCSim.Core.Data;

/// <summary>A tag: a name, a type, an optional array size, and the bytes that hold its value.</summary>
public sealed class Tag
{
    public Tag(string name, DataType type, int length = 0)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException($"\"{name}\" is not a valid tag name.", nameof(name));
        }
        Name = name;
        Type = type;
        Length = length;
        Data = new byte[type.Size * Math.Max(1, length)];
        if (type is StructType { Defaults: { } defaults })
        {
            for (int i = 0; i < Math.Max(1, length); ++i)
            {
                defaults(new DataRef(Data, i * type.Size, type));
            }
        }
    }

    /// <summary>A system or module tag (S:FS, Local:1:I), whose name is not a valid user tag name.</summary>
    internal Tag(DataType type, int length, string name)
    {
        Name = name;
        Type = type;
        Length = length;
        Data = new byte[type.Size * Math.Max(1, length)];
        if (type is StructType { Defaults: { } defaults })
        {
            for (int i = 0; i < Math.Max(1, length); ++i)
            {
                defaults(new DataRef(Data, i * type.Size, type));
            }
        }
    }

    public string Name { get; }

    public DataType Type { get; }

    /// <summary>The number of elements for a one-dimensional array tag, or 0 for a single value.</summary>
    public int Length { get; }

    public bool IsArray => Length > 0;

    public byte[] Data { get; }

    public string Description { get; set; } = "";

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
                span[0] = (byte)value;
                break;
            case AtomicKind.Int:
                BinaryPrimitives.WriteInt16LittleEndian(span, (short)value);
                break;
            case AtomicKind.Dint:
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

    /// <summary>The value as a double, for comparisons and display.</summary>
    public double GetNumber() => IsReal ? GetReal() : GetInteger();

    /// <summary>A member of a structure value.</summary>
    public DataRef Member(Member member) =>
        new(Buffer, Offset + member.Offset, member.Type, member.Bit);

    /// <summary>A member of a structure value by name, or null when the type has no such member.</summary>
    public DataRef? Member(string name) =>
        Type is StructType structure && structure.Find(name) is { } member ? Member(member) : null;

    /// <summary>The value as the tag list shows it: 0 or 1, an integer, or a REAL; empty for a structure.</summary>
    public string Format() =>
        IsBoolean ? (GetBool() ? "1" : "0")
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
        if (Type is not AtomicType atomic)
        {
            return $"A {Type.Name} has no single value: choose one of its members or elements.";
        }
        string trimmed = text.Trim();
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
        long min = bits >= 64 ? long.MinValue : -(1L << (bits - 1));
        long max = bits >= 64 ? long.MaxValue : (1L << (bits - 1)) - 1;
        long largestPattern = bits >= 64 ? long.MaxValue : (1L << bits) - 1;
        if (radix ? integer < 0 || integer > largestPattern : integer < min || integer > max)
        {
            return $"{atomic.Name} values are {min} to {max}.";
        }
        SetInteger(integer);
        return null;
    }
}
