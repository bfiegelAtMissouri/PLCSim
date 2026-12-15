// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Data;

/// <summary>
/// A Logix data type. Every tag's value lives in a byte array laid out the way the type says, so a member, an array
/// element, or a single bit of an integer is a place in those bytes, as it is in the controller.
/// </summary>
public abstract class DataType
{
    protected DataType(string name, int size)
    {
        Name = name;
        Size = size;
    }

    /// <summary>The name as Studio 5000 shows it (BOOL, DINT, TIMER).</summary>
    public string Name { get; }

    /// <summary>The number of bytes one value of the type takes.</summary>
    public int Size { get; }

    public override string ToString() => Name;
}

/// <summary>The kinds of atomic (single value) types.</summary>
public enum AtomicKind
{
    Bool,
    Sint,
    Int,
    Dint,
    Lint,
    Real,
}

/// <summary>An atomic type: BOOL, SINT, INT, DINT, LINT, or REAL.</summary>
public sealed class AtomicType : DataType
{
    private AtomicType(string name, int size, AtomicKind kind, int bits)
        : base(name, size)
    {
        Kind = kind;
        Bits = bits;
    }

    public AtomicKind Kind { get; }

    /// <summary>The number of bits a program can address one at a time (Tag.5): 8 for SINT, 32 for DINT, 0 for
    /// BOOL and REAL.</summary>
    public int Bits { get; }

    public bool IsInteger => Kind is AtomicKind.Sint or AtomicKind.Int or AtomicKind.Dint or AtomicKind.Lint;

    public static readonly AtomicType Bool = new("BOOL", 1, AtomicKind.Bool, 0);
    public static readonly AtomicType Sint = new("SINT", 1, AtomicKind.Sint, 8);
    public static readonly AtomicType Int = new("INT", 2, AtomicKind.Int, 16);
    public static readonly AtomicType Dint = new("DINT", 4, AtomicKind.Dint, 32);
    public static readonly AtomicType Lint = new("LINT", 8, AtomicKind.Lint, 64);
    public static readonly AtomicType Real = new("REAL", 4, AtomicKind.Real, 0);
}

/// <summary>A member of a structure. A BOOL member may be a single bit of a hidden integer (the TIMER's .DN is bit
/// 29 of its first DINT), so it has a bit number as well as a byte offset.</summary>
public sealed record Member(string Name, DataType Type, int Offset, int Bit = -1, bool Hidden = false);

/// <summary>A structure: TIMER, COUNTER, CONTROL, or a user-defined type.</summary>
public sealed class StructType : DataType
{
    private readonly Dictionary<string, Member> byName;

    public StructType(string name, int size, IReadOnlyList<Member> members)
        : base(name, size)
    {
        Members = members;
        byName = members.ToDictionary(member => member.Name, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<Member> Members { get; }

    public Member? Find(string name) => byName.GetValueOrDefault(name);

    // The predefined structures. Each starts with a hidden DINT whose high bits are the status bits, as the Logix 5000
    // Controllers I/O and Tag Data Programming Manual (1756-PM004) and the instruction help give them; .PRE and .ACC
    // follow as DINTs. See GAPS.md for what has not yet been checked on a controller.

    /// <summary>TIMER: .EN bit 31, .TT bit 30, .DN bit 29, .PRE, .ACC (milliseconds).</summary>
    public static readonly StructType Timer = new("TIMER", 12, new Member[]
    {
        new("Control", AtomicType.Dint, 0, Hidden: true),
        new("EN", AtomicType.Bool, 0, 31),
        new("TT", AtomicType.Bool, 0, 30),
        new("DN", AtomicType.Bool, 0, 29),
        new("PRE", AtomicType.Dint, 4),
        new("ACC", AtomicType.Dint, 8),
    });

    /// <summary>COUNTER: .CU bit 31, .CD bit 30, .DN bit 29, .OV bit 28, .UN bit 27, .PRE, .ACC.</summary>
    public static readonly StructType Counter = new("COUNTER", 12, new Member[]
    {
        new("Control", AtomicType.Dint, 0, Hidden: true),
        new("CU", AtomicType.Bool, 0, 31),
        new("CD", AtomicType.Bool, 0, 30),
        new("DN", AtomicType.Bool, 0, 29),
        new("OV", AtomicType.Bool, 0, 28),
        new("UN", AtomicType.Bool, 0, 27),
        new("PRE", AtomicType.Dint, 4),
        new("ACC", AtomicType.Dint, 8),
    });

    /// <summary>
    /// CONTROL, used by the bit shift, sequencer, and file instructions: .EN bit 31, .EU bit 30, .DN bit 29, .EM bit
    /// 28, .ER bit 27, .UL bit 26, .IN bit 25, .FD bit 24, then .LEN and .POS as DINTs. The bit numbers within the
    /// status word are not in the instruction reference (GAPS.md).
    /// </summary>
    public static readonly StructType Control = new("CONTROL", 12, new Member[]
    {
        new("Control", AtomicType.Dint, 0, Hidden: true),
        new("EN", AtomicType.Bool, 0, 31),
        new("EU", AtomicType.Bool, 0, 30),
        new("DN", AtomicType.Bool, 0, 29),
        new("EM", AtomicType.Bool, 0, 28),
        new("ER", AtomicType.Bool, 0, 27),
        new("UL", AtomicType.Bool, 0, 26),
        new("IN", AtomicType.Bool, 0, 25),
        new("FD", AtomicType.Bool, 0, 24),
        new("LEN", AtomicType.Dint, 4),
        new("POS", AtomicType.Dint, 8),
    });

    /// <summary>The built-in types by name.</summary>
    public static DataType? Predefined(string name) => name.ToUpperInvariant() switch
    {
        "BOOL" => AtomicType.Bool,
        "SINT" => AtomicType.Sint,
        "INT" => AtomicType.Int,
        "DINT" => AtomicType.Dint,
        "LINT" => AtomicType.Lint,
        "REAL" => AtomicType.Real,
        "TIMER" => Timer,
        "COUNTER" => Counter,
        "CONTROL" => Control,
        _ => null,
    };
}
