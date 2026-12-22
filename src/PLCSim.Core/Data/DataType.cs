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

    /// <summary>The bytes an array of <paramref name="length"/> values takes (0 for a single value). A BOOL array takes
    /// a DINT for each 32 elements.</summary>
    public static int ArraySize(DataType type, int length) => 0 == length ? type.Size
        : ReferenceEquals(type, AtomicType.Bool) ? 4 * ((length + 31) / 32)
        : checked(type.Size * length);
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
    Usint,
    Uint,
    Udint,
    Time,
}

/// <summary>An atomic type: BOOL, SINT, INT, DINT, LINT, or REAL, and for a Micro800 also USINT, UINT, UDINT, and
/// TIME.</summary>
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

    public bool IsInteger => Kind is AtomicKind.Sint or AtomicKind.Int or AtomicKind.Dint or AtomicKind.Lint || IsUnsigned;

    public bool IsUnsigned => Kind is AtomicKind.Usint or AtomicKind.Uint or AtomicKind.Udint;

    /// <summary>The smallest value an integer type or BOOL holds.</summary>
    public double Minimum => IsInteger && !IsUnsigned ? -Math.Pow(2, Bits - 1) : 0;

    /// <summary>The largest value an integer type or BOOL holds.</summary>
    public double Maximum => !IsInteger ? 1 : Math.Pow(2, IsUnsigned ? Bits : Bits - 1) - 1;

    public static readonly AtomicType Bool = new("BOOL", 1, AtomicKind.Bool, 0);
    public static readonly AtomicType Sint = new("SINT", 1, AtomicKind.Sint, 8);
    public static readonly AtomicType Int = new("INT", 2, AtomicKind.Int, 16);
    public static readonly AtomicType Dint = new("DINT", 4, AtomicKind.Dint, 32);
    public static readonly AtomicType Lint = new("LINT", 8, AtomicKind.Lint, 64);
    public static readonly AtomicType Real = new("REAL", 4, AtomicKind.Real, 0);
    public static readonly AtomicType Usint = new("USINT", 1, AtomicKind.Usint, 8);
    public static readonly AtomicType Uint = new("UINT", 2, AtomicKind.Uint, 16);
    public static readonly AtomicType Udint = new("UDINT", 4, AtomicKind.Udint, 32);

    /// <summary>TIME: milliseconds, 0 to 1193h2m47s294ms.</summary>
    public static readonly AtomicType Time = new("TIME", 4, AtomicKind.Time, 0);
}

/// <summary>A member of a structure. A BOOL member may be a single bit of a hidden integer (the TIMER's .DN is bit
/// 29 of its first DINT), so it has a bit number as well as a byte offset.</summary>
/// <param name="Length">The number of elements for an array member (a STRING's .DATA), or 0 for a single value.</param>
public sealed record Member(string Name, DataType Type, int Offset, int Bit = -1, bool Hidden = false, int Length = 0,
    string Description = "")
{
    /// <summary>True for a second name of another member's place (an alias parameter of an Add-On Instruction), which has no
    /// value of its own in a file.</summary>
    public bool IsAlias { get; init; }
}

/// <summary>A structure: TIMER, COUNTER, CONTROL, PID, or a user-defined type.</summary>
public sealed class StructType : DataType
{
    private readonly Dictionary<string, Member> byName;

    public StructType(string name, int size, IReadOnlyList<Member> members, Action<DataRef>? defaults = null)
        : base(name, size)
    {
        Members = members;
        Defaults = defaults;
        byName = members.ToDictionary(member => member.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Sets the values a new tag of this type starts with, when they are not all 0.</summary>
    public Action<DataRef>? Defaults { get; }

    public IReadOnlyList<Member> Members { get; }

    /// <summary>For a string type (STRING, or one with another length), the most characters it holds; 0 for another
    /// type.</summary>
    public int StringSize { get; init; }

    /// <summary>True for a type made in the project, false for one that comes with the controller.</summary>
    public bool IsUserDefined { get; init; }

    public string Description { get; init; } = "";

    /// <summary>For the type of an Add-On Instruction, its definition; null for another type.</summary>
    public Instructions.AddOnDefinition? AddOn { get; init; }

    /// <summary>True when an L5X file gives the type's values by member name: the types of Add-On Instructions, and of
    /// structured text's timers, counters, and one-shots.</summary>
    public bool WritesMembers { get; init; }

    /// <summary>False when PLCSim does not know the order of the type's values in an L5X file's L5K form.</summary>
    public bool HasKnownLayout { get; init; } = true;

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
    /// status word are not in the instruction reference (GAPS.md). EX is the internal bit of FAL's and FSC's flow charts;
    /// its place, bit 23, is PLCSim's.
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
        new("EX", AtomicType.Bool, 0, 23, Hidden: true),
        new("LEN", AtomicType.Dint, 4),
        new("POS", AtomicType.Dint, 8),
    });

    /// <summary>The PID structure's REAL members, in the order 1756-RM018 lists them, after the .CTL DINT.</summary>
    public static readonly string[] PidReals =
    [
        "SP", "KP", "KI", "KD", "BIAS", "MAXS", "MINS", "DB", "SO", "MAXO", "MINO", "UPD", "PV", "ERR", "OUT", "PVH", "PVL",
        "DVP", "DVN", "PVDB", "DVDB", "MAXI", "MINI", "TIE", "MAXCV", "MINCV", "MINTIE", "MAXTIE",
    ];

    /// <summary>The number of REAL elements in the PID structure's .DATA member, the instruction's working values.</summary>
    public const int PidDataLength = 17;

    /// <summary>The byte offset of the PID structure's .DATA[0].</summary>
    public static readonly int PidDataOffset = 4 + 4 * PidReals.Length;

    /// <summary>
    /// PID, used by the PID instruction (1756-RM018): .CTL, a DINT whose bits are the status and configuration bits
    /// (.EN 31, .CT 30, .CL 29, .PVT 28, .DOE 27, .SWM 26, .CA 25, .MO 24, .PE 23, .NDF 22, .NOBC 21, .NOZC 20, .INI 15,
    /// .SPOR 14, .OLL 13, .OLH 12, .EWD 11, .DVNA 10, .DVPA 9, .PVLA 8, .PVHA 7), then the REAL members, then .DATA, 17
    /// REALs of working values. The byte layout after .CTL is PLCSim's (GAPS.md). A new PID tag starts with every
    /// member 0, including .UPD, as a tag made in Studio 5000 38 does on a lab 1769-L16ER; a PID with .UPD 0 does not
    /// compute until the program sets it.
    /// </summary>
    public static readonly StructType Pid = new("PID", 4 + 4 * (PidReals.Length + PidDataLength),
        [
            new("CTL", AtomicType.Dint, 0),
            .. new (string Name, int Bit)[]
            {
                ("EN", 31), ("CT", 30), ("CL", 29), ("PVT", 28), ("DOE", 27), ("SWM", 26), ("CA", 25), ("MO", 24),
                ("PE", 23), ("NDF", 22), ("NOBC", 21), ("NOZC", 20), ("INI", 15), ("SPOR", 14), ("OLL", 13), ("OLH", 12),
                ("EWD", 11), ("DVNA", 10), ("DVPA", 9), ("PVLA", 8), ("PVHA", 7),
            }.Select(b => new Member(b.Name, AtomicType.Bool, 0, b.Bit)),
            .. PidReals.Select((name, i) => new Member(name, AtomicType.Real, 4 + 4 * i)),
            .. Enumerable.Range(0, PidDataLength).Select(i => new Member($"DATA{i}", AtomicType.Real, PidDataOffset + 4 * i, Hidden: true)),
        ]);

    /// <summary>The most characters a STRING holds; other string types hold their own number.</summary>
    public const int StringCapacity = 82;

    /// <summary>STRING: .LEN, a DINT with the number of characters, and .DATA, a SINT[82] with their ASCII codes
    /// (1756-RM018, ASCII String Instructions), in 88 bytes.</summary>
    public static readonly StructType String = new("STRING", 88, new Member[]
    {
        new("LEN", AtomicType.Dint, 0),
        new("DATA", AtomicType.Sint, 4, Length: StringCapacity),
    })
    {
        StringSize = StringCapacity,
    };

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
        "PID" => Pid,
        "STRING" => String,
        "FBD_TIMER" => Instructions.FunctionTypes.Timer,
        "FBD_COUNTER" => Instructions.FunctionTypes.Counter,
        "ALARM_DIGITAL" => Instructions.AlarmTypes.Digital,
        "ALARM_ANALOG" => Instructions.AlarmTypes.Analog,
        "FBD_BIT_FIELD_DISTRIBUTE" => Instructions.FunctionTypes.BitField,
        "FBD_MASKED_MOVE" => Instructions.FunctionTypes.MaskedMove,
        "FBD_ONESHOT" => Instructions.FunctionTypes.OneShot,
        _ => null,
    };
}
