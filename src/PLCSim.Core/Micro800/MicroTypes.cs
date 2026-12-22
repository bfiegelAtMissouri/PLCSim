// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using System.Text.RegularExpressions;
using PLCSim.Core.Data;

namespace PLCSim.Core.Micro800;

/// <summary>TIME values: milliseconds in 32 bits, written T#1h2m3s4ms.</summary>
public static partial class TimeText
{
    /// <summary>The longest TIME the timers take, 1193h2m47s294ms (2080-RM001); one more marks an invalid time.</summary>
    public const long Longest = uint.MaxValue - 1L;

    [GeneratedRegex(@"^(?:T|TIME)#(?=\d)(?:(\d+)d)?(?:(\d+)h)?(?:(\d+)m(?!s))?(?:(\d+(?:\.\d+)?)s)?(?:(\d+)ms)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    /// <summary>Reads T#3s, T#1m30s, or T#250ms. Returns false for anything else, and for a time too long to hold.</summary>
    public static bool TryParse(string text, out long milliseconds)
    {
        milliseconds = 0;
        var match = Pattern().Match(text.Trim().Replace("_", "", StringComparison.Ordinal));
        if (!match.Success)
        {
            return false;
        }
        double Part(int group, double scale) =>
            match.Groups[group].Success ? double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) * scale : 0;
        double total = Part(1, 86_400_000) + Part(2, 3_600_000) + Part(3, 60_000) + Part(4, 1000) + Part(5, 1);
        if (total > Longest)
        {
            return false;
        }
        milliseconds = (long)Math.Round(total);
        return true;
    }

    public static string Format(long milliseconds)
    {
        var text = new System.Text.StringBuilder("T#");
        foreach (var (unit, size) in new[] { ("h", 3_600_000L), ("m", 60_000L), ("s", 1000L), ("ms", 1L) })
        {
            if (milliseconds >= size)
            {
                text.Append(milliseconds / size).Append(unit);
                milliseconds %= size;
            }
        }
        return 2 == text.Length ? "T#0s" : text.ToString();
    }
}

/// <summary>
/// The data types of a Micro800 project that PLCSim has: elementary types, and the types of the function blocks, whose
/// instances hold what a block keeps from scan to scan. The members have the parameter names 2080-RM001 gives; the hidden
/// ones are PLCSim's.
/// </summary>
public static class MicroTypes
{
    private static StructType Block(string name, params (string Name, DataType Type, bool Hidden)[] members)
    {
        // Each member starts at a multiple of 8 bytes: the layout cannot be seen from a program.
        return new StructType(name, 8 * members.Length, members.Select((m, i) => new Member(m.Name, m.Type, 8 * i, Hidden: m.Hidden)).ToList());
    }

    private static StructType Timer(string name) => Block(name, ("IN", AtomicType.Bool, false), ("PT", AtomicType.Time, false),
        ("Q", AtomicType.Bool, false), ("ET", AtomicType.Time, false), ("Start", AtomicType.Lint, true), ("Timing", AtomicType.Bool, true));

    public static readonly StructType Ton = Timer("TON");
    public static readonly StructType Tof = Timer("TOF");
    public static readonly StructType Tp = Timer("TP");

    public static readonly StructType Ctu = Block("CTU", ("CU", AtomicType.Bool, false), ("RESET", AtomicType.Bool, false),
        ("PV", AtomicType.Dint, false), ("Q", AtomicType.Bool, false), ("CV", AtomicType.Dint, false));

    public static readonly StructType Ctd = Block("CTD", ("CD", AtomicType.Bool, false), ("LOAD", AtomicType.Bool, false),
        ("PV", AtomicType.Dint, false), ("Q", AtomicType.Bool, false), ("CV", AtomicType.Dint, false));

    public static readonly StructType Ctud = Block("CTUD", ("CU", AtomicType.Bool, false), ("CD", AtomicType.Bool, false),
        ("RESET", AtomicType.Bool, false), ("LOAD", AtomicType.Bool, false), ("PV", AtomicType.Dint, false), ("QU", AtomicType.Bool, false),
        ("QD", AtomicType.Bool, false), ("CV", AtomicType.Dint, false));

    public static readonly StructType RTrig = Block("R_TRIG", ("CLK", AtomicType.Bool, false), ("Q", AtomicType.Bool, false));
    public static readonly StructType FTrig = Block("F_TRIG", ("CLK", AtomicType.Bool, false), ("Q", AtomicType.Bool, false));

    public static readonly StructType Sr = Block("SR", ("SET1", AtomicType.Bool, false), ("RESET", AtomicType.Bool, false), ("Q1", AtomicType.Bool, false));
    public static readonly StructType Rs = Block("RS", ("SET", AtomicType.Bool, false), ("RESET1", AtomicType.Bool, false), ("Q1", AtomicType.Bool, false));

    public static readonly StructType Scaler = Block("SCALER", ("Input", AtomicType.Real, false), ("InputMin", AtomicType.Real, false),
        ("InputMax", AtomicType.Real, false), ("OutputMin", AtomicType.Real, false), ("OutputMax", AtomicType.Real, false), ("Output", AtomicType.Real, false));

    /// <summary>Every type, in the order a list of them shows.</summary>
    public static IReadOnlyList<DataType> All { get; } =
    [
        AtomicType.Bool, AtomicType.Dint, AtomicType.Int, AtomicType.Uint, AtomicType.Udint, AtomicType.Sint, AtomicType.Usint, AtomicType.Lint,
        AtomicType.Real, AtomicType.Time, Ton, Tof, Tp, Ctu, Ctd, Ctud, RTrig, FTrig, Sr, Rs, Scaler,
    ];

    public static DataType? Find(string name) => All.FirstOrDefault(type => string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase));
}
