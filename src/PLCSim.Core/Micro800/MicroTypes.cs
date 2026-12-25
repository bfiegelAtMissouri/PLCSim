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

    /// <summary>The time a conversion gives for a number that cannot be one (2080-RM001, ANY_TO_TIME).</summary>
    public const long Invalid = Longest + 1;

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
        return Layout(name, members.Select(m => (m.Name, m.Type, 0, m.Hidden)));
    }

    /// <summary>Lays out a block's instance. Each member starts at a multiple of 8 bytes: the layout cannot be seen from a
    /// program.</summary>
    internal static StructType Layout(string name, IEnumerable<(string Name, DataType Type, int Length, bool Hidden)> members, Action<DataRef>? defaults = null)
    {
        var placed = new List<Member>();
        int offset = 0;
        foreach (var (member, type, length, hidden) in members)
        {
            placed.Add(new Member(member, type, offset, Hidden: hidden, Length: length));
            offset = checked(offset + (DataType.ArraySize(type, length) + 7) / 8 * 8);
        }
        return new StructType(name, Math.Max(8, offset), placed, defaults);
    }

    public static readonly StructType Tonoff = Block("TONOFF", ("IN", AtomicType.Bool, false), ("PT", AtomicType.Time, false),
        ("PTOF", AtomicType.Time, false), ("Q", AtomicType.Bool, false), ("ET", AtomicType.Time, false), ("Start", AtomicType.Lint, true), ("Timing", AtomicType.Bool, true));

    public static readonly StructType Hyster = Block("HYSTER", ("XIN1", AtomicType.Real, false), ("XIN2", AtomicType.Real, false),
        ("EPS", AtomicType.Real, false), ("Q", AtomicType.Bool, false));

    public static readonly StructType LimitAlarm = Block("LIM_ALRM", ("H", AtomicType.Real, false), ("X", AtomicType.Real, false),
        ("L", AtomicType.Real, false), ("EPS", AtomicType.Real, false), ("QH", AtomicType.Bool, false), ("Q", AtomicType.Bool, false), ("QL", AtomicType.Bool, false));

    /// <summary>The most values AVERAGE stores.</summary>
    public const int AverageSamples = 128;

    public static readonly StructType Average = Layout("AVERAGE", [("RUN", AtomicType.Bool, 0, false), ("XIN", AtomicType.Real, 0, false),
        ("N", AtomicType.Dint, 0, false), ("XOUT", AtomicType.Real, 0, false), ("Samples", AtomicType.Real, AverageSamples, true),
        ("Next", AtomicType.Dint, 0, true), ("Stored", AtomicType.Dint, 0, true), ("Size", AtomicType.Dint, 0, true)]);

    public static readonly StructType Copy = Block("COP", ("Enable", AtomicType.Bool, false), ("SrcOffset", AtomicType.Uint, false), ("DestOffset", AtomicType.Uint, false),
        ("Length", AtomicType.Uint, false), ("Swap", AtomicType.Bool, false), ("Sts", AtomicType.Uint, false));

    public static readonly StructType Derivate = Block("DERIVATE", ("RUN", AtomicType.Bool, false), ("XIN", AtomicType.Real, false),
        ("CYCLE", AtomicType.Time, false), ("XOUT", AtomicType.Real, false), ("Last", AtomicType.Real, true), ("Sampled", AtomicType.Lint, true), ("Started", AtomicType.Bool, true));

    public static readonly StructType Integral = Block("INTEGRAL", ("RUN", AtomicType.Bool, false), ("R1", AtomicType.Bool, false),
        ("XIN", AtomicType.Real, false), ("X0", AtomicType.Real, false), ("CYCLE", AtomicType.Time, false), ("Q", AtomicType.Bool, false),
        ("XOUT", AtomicType.Real, false), ("Sampled", AtomicType.Lint, true), ("Started", AtomicType.Bool, true));

    /// <summary>PWM. 2080-RM001 lists Freq as a USINT, which cannot hold its range of 1 to 5000, and DutyCycle as a String, which is
    /// a number from 0 to 1000; both are UINT here (GAPS.md).</summary>
    public static readonly StructType Pwm = Block("PWM", ("Enable", AtomicType.Bool, false), ("On", AtomicType.Bool, false), ("Freq", AtomicType.Uint, false),
        ("DutyCycle", AtomicType.Uint, false), ("ChType", AtomicType.Usint, false), ("ChSlot", AtomicType.Uint, false), ("ChNum", AtomicType.Uint, false),
        ("Sts", AtomicType.Uint, false));

    /// <summary>The block Rockwell publishes for the high-speed counter plug-in module (2080-UM004, appendix A).</summary>
    public static readonly StructType HscPlugIn = Block("RA_HSCPlugIn", ("FBEN", AtomicType.Bool, false), ("SlotID", AtomicType.Uint, false), ("NoiseFilter", AtomicType.Usint, false),
        ("HSCMode", AtomicType.Usint, false), ("Start", AtomicType.Bool, false), ("Stop", AtomicType.Bool, false), ("FBENO", AtomicType.Bool, false),
        ("IDCheck", AtomicType.Bool, false), ("Initialized", AtomicType.Bool, false), ("Accumulator", AtomicType.Lint, false), ("Rate", AtomicType.Real, false),
        ("WasStart", AtomicType.Bool, true), ("WasStop", AtomicType.Bool, true));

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

    /// <summary>The gains of IPIDCONTROLLER.</summary>
    public static readonly StructType GainPid = Block("GAIN_PID", ("DirectActing", AtomicType.Bool, false), ("ProportionalGain", AtomicType.Real, false),
        ("TimeIntegral", AtomicType.Real, false), ("TimeDerivative", AtomicType.Real, false), ("DerivativeGain", AtomicType.Real, false));

    /// <summary>The settings of IPIDCONTROLLER's automatic tuning, which PLCSim does not do.</summary>
    public static readonly StructType AtParam = Block("AT_PARAM", ("Load", AtomicType.Real, false), ("Deviation", AtomicType.Real, false),
        ("Step", AtomicType.Real, false), ("ATDynamSet", AtomicType.Real, false), ("ATReset", AtomicType.Bool, false));

    public static readonly StructType Pid = Block("IPIDCONTROLLER", ("Process", AtomicType.Real, false), ("SetPoint", AtomicType.Real, false),
        ("FeedBack", AtomicType.Real, false), ("Auto", AtomicType.Bool, false), ("Initialize", AtomicType.Bool, false), ("Gains", GainPid, false),
        ("AutoTune", AtomicType.Bool, false), ("ATParameters", AtParam, false), ("Output", AtomicType.Real, false), ("AbsoluteError", AtomicType.Real, false),
        ("ATWarnings", AtomicType.Dint, false), ("OutGains", GainPid, false), ("Lagged", AtomicType.Real, true), ("Reset", AtomicType.Real, true),
        ("WasInitialize", AtomicType.Bool, true), ("Sampled", AtomicType.Lint, true), ("Started", AtomicType.Bool, true));

    /// <summary>The most characters a STRING holds. CCW lets a project choose it for each variable (GAPS.md).</summary>
    public const int StringCapacity = 80;

    public static readonly StructType String = new("STRING", 4 + StringCapacity,
        [new Member("LEN", AtomicType.Dint, 0), new Member("DATA", AtomicType.Sint, 4, Length: StringCapacity)]) { StringSize = StringCapacity };

    public static bool IsText(DataType type) => type is StructType { StringSize: > 0 };

    /// <summary>The date and time RTC_READ gives and RTC_SET takes.</summary>
    public static readonly StructType Rtc = Block("RTC", [.. new[] { "Year", "Month", "Day", "Hour", "Minute", "Second", "DayOfWeek" }.Select(n => (n, (DataType)AtomicType.Uint, false))]);

    public static readonly StructType DoyData = Block("DOYDATA", ("Enable", AtomicType.Bool, false), ("YearlyCenturial", AtomicType.Bool, false),
        ("YearOn", AtomicType.Uint, false), ("MonthOn", AtomicType.Usint, false), ("DayOn", AtomicType.Usint, false), ("YearOff", AtomicType.Uint, false),
        ("MonthOff", AtomicType.Usint, false), ("DayOff", AtomicType.Usint, false));

    public static readonly StructType TowData = Block("TOWDATA", ("Enable", AtomicType.Bool, false), ("DailyWeekly", AtomicType.Bool, false),
        ("DayOn", AtomicType.Usint, false), ("HourOn", AtomicType.Usint, false), ("MinOn", AtomicType.Usint, false), ("DayOff", AtomicType.Usint, false),
        ("HourOff", AtomicType.Usint, false), ("MinOff", AtomicType.Usint, false));

    public static readonly StructType RtcRead = Block("RTC_READ", ("Enable", AtomicType.Bool, false), ("RTCData", Rtc, false), ("RTCPresent", AtomicType.Bool, false),
        ("RTCEnabled", AtomicType.Bool, false), ("RTCBatLow", AtomicType.Bool, false));

    public static readonly StructType RtcSet = Block("RTC_SET", ("Enable", AtomicType.Bool, false), ("RTCEnable", AtomicType.Bool, false), ("RTCData", Rtc, false),
        ("RTCPresent", AtomicType.Bool, false), ("RTCEnabled", AtomicType.Bool, false), ("RTCBatLow", AtomicType.Bool, false), ("Sts", AtomicType.Usint, false));

    public static readonly StructType ImmediateInput = Block("IIM", ("Enable", AtomicType.Bool, false), ("InputType", AtomicType.Usint, false),
        ("InputSlot", AtomicType.Usint, false), ("Sts", AtomicType.Usint, false));

    public static readonly StructType ImmediateOutput = Block("IOM", ("Enable", AtomicType.Bool, false), ("OutputType", AtomicType.Usint, false),
        ("OutputSlot", AtomicType.Usint, false), ("Sts", AtomicType.Usint, false));

    public static readonly StructType Suspend = Block("SUS", ("Enable", AtomicType.Bool, false), ("SusID", AtomicType.Uint, false));

    /// <summary>The most values STACKINT holds.</summary>
    public const int StackSize = 128;

    public static readonly StructType StackInt = Layout("STACKINT", [("PUSH", AtomicType.Bool, 0, false), ("POP", AtomicType.Bool, 0, false), ("R1", AtomicType.Bool, 0, false),
        ("IN", AtomicType.Dint, 0, false), ("N", AtomicType.Dint, 0, false), ("EMPTY", AtomicType.Bool, 0, false), ("OFLO", AtomicType.Bool, 0, false),
        ("OUT", AtomicType.Dint, 0, false), ("Values", AtomicType.Dint, StackSize, true), ("Count", AtomicType.Dint, 0, true), ("WasPop", AtomicType.Bool, 0, true)]);

    /// <summary>True for the type of a function block's instances, which are cleared at power-up and by a download; false for
    /// a type that holds a program's own data.</summary>
    public static bool IsInstance(DataType type) => type is StructType && !IsText(type) && type != GainPid && type != AtParam && type != Rtc
        && type != DoyData && type != TowData;

    /// <summary>Every type, in the order a list of them shows.</summary>
    public static IReadOnlyList<DataType> All { get; } =
    [
        AtomicType.Bool, AtomicType.Dint, AtomicType.Int, AtomicType.Uint, AtomicType.Udint, AtomicType.Sint, AtomicType.Usint, AtomicType.Lint,
        AtomicType.Real, AtomicType.Time, String, Ton, Tof, Tp, Tonoff, Ctu, Ctd, Ctud, RTrig, FTrig, Sr, Rs, Scaler, Hyster, LimitAlarm, Average, Copy, Derivate, Integral,
        Pid, GainPid, AtParam, Pwm, HscPlugIn, StackInt, Suspend, ImmediateInput, ImmediateOutput, RtcRead, RtcSet, Rtc, DoyData, TowData,
    ];

    public static DataType? Find(string name) => All.FirstOrDefault(type => string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase));
}
