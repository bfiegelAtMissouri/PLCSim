// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Micro800;

/// <summary>An input or the result of a function: a number (a BOOL is 0 or 1, a TIME its milliseconds), the characters of a
/// STRING, or the place of a structure.</summary>
internal readonly record struct MicroValue(Number Number, string? Text = null, DataRef Place = default)
{
    public long Integer => Number.IsReal ? (long)Number.Real : Number.Integer;

    public bool IsTrue => 0 != Number.Integer;

    public static implicit operator MicroValue(long value) => new(Number.FromInteger(value));

    public static implicit operator MicroValue(bool value) => new(Number.FromInteger(value ? 1 : 0));

    public static implicit operator MicroValue(string value) => new(default, value);
}

/// <summary>
/// A function whose inputs each have a type of their own: the string functions, multiplexers, clock ranges, and interrupt
/// functions. On a rung, the rung is its first input when that is a BOOL and otherwise an EN, and goes on with the result when
/// that is a BOOL and otherwise with ENO. Structured text gives it every input in order.
/// </summary>
public sealed class MicroNamedFunction : MicroInstruction
{
    private readonly Func<MicroValue[], ScanContext, MicroValue> compute;
    private readonly bool rungIsInput;
    private readonly bool rungIsResult;

    internal MicroNamedFunction(string mnemonic, string title, (string Name, DataType Type)[] inputs, DataType result, Func<MicroValue[], ScanContext, MicroValue> compute)
        : base(mnemonic, title, mnemonic, Describe(mnemonic, inputs, result))
    {
        Inputs = inputs;
        Result = result;
        this.compute = compute;
        rungIsInput = ReferenceEquals(inputs[0].Type, AtomicType.Bool);
        rungIsResult = ReferenceEquals(result, AtomicType.Bool);
    }

    /// <summary>Every input, with the one the rung may be.</summary>
    public IReadOnlyList<(string Name, DataType Type)> Inputs { get; }

    public DataType Result { get; }

    private static (string, OperandKind)[] Describe(string mnemonic, (string Name, DataType Type)[] inputs, DataType result)
    {
        var operands = inputs.Skip(ReferenceEquals(inputs[0].Type, AtomicType.Bool) ? 1 : 0).Select(input => (input.Name,
            ReferenceEquals(input.Type, AtomicType.Bool) ? OperandKind.BitSource : MicroTypes.IsText(input.Type) || input.Type is AtomicType ? OperandKind.Source : OperandKind.AnyTag));
        return ReferenceEquals(result, AtomicType.Bool) ? [.. operands] : [.. operands, (mnemonic, OperandKind.Destination)];
    }

    public override DataType VariableType(int operand) => Inputs.Skip(rungIsInput ? 1 : 0).ElementAtOrDefault(operand).Type ?? Result;

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => operands
        .Select((operand, i) => OperandKind.BitSource == Operands[i] ? null : Mismatch(operand, VariableType(i), resolve)).FirstOrDefault(problem => null != problem);

    internal MicroValue Compute(MicroValue[] inputs, ScanContext context) => compute(inputs, context);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn && !rungIsInput)
        {
            return false;
        }
        int given = Inputs.Count - (rungIsInput ? 1 : 0);
        var values = element.Operands.Take(given).Select(operand => Read(context, operand));
        var result = compute(rungIsInput ? [rungIn, .. values] : [.. values], context);
        if (rungIsResult)
        {
            return result.IsTrue;
        }
        Write(context.Resolve(element.Operands[given]), result);
        return rungIn;
    }

    /// <summary>The value of an operand of any type.</summary>
    internal static MicroValue Read(ScanContext context, Operand operand)
    {
        if (operand.IsConstant)
        {
            return null != operand.TextConstant ? operand.TextConstant : new MicroValue(context.GetNumber(operand));
        }
        return Read(context.Resolve(operand));
    }

    internal static MicroValue Read(DataRef place) => place.IsString ? new MicroValue(default, place.GetText() ?? "")
        : place.Type is StructType && !place.IsBoolean ? new MicroValue(default, null, place)
        : new MicroValue(place.IsReal ? Number.FromReal(place.GetReal()) : Number.FromInteger(place.GetInteger()));

    /// <summary>Stores a value. Characters past the size of a STRING are left out (GAPS.md).</summary>
    internal static void Write(DataRef place, MicroValue value)
    {
        if (place.IsString)
        {
            place.SetText(value.Text ?? "");
        }
        else
        {
            Put(place, value.Number);
        }
    }
}

/// <summary>The functions and blocks for strings, choices, the clock, the timed interrupts, and the end of a cycle.</summary>
internal static class MicroFunctions
{
    private static readonly DataType Text = MicroTypes.String, Whole = AtomicType.Dint, Flag = AtomicType.Bool, Byte = AtomicType.Usint;

    /// <summary>Characters from a position counted from 1, as many as there are.</summary>
    private static string Part(string text, long position, long count) =>
        position < 1 || count <= 0 || position > text.Length ? "" : text.Substring((int)position - 1, (int)Math.Min(count, text.Length - position + 1));

    private static MicroNamedFunction Make(string name, string title, (string, DataType)[] inputs, DataType result, Func<MicroValue[], ScanContext, MicroValue> compute) =>
        new(name, title, inputs, result, compute);

    private static MicroNamedFunction Choose(int count) => Make($"MUX{count}B", $"Choose One of {count} BOOLs",
        [("Selector", Byte), .. Enumerable.Range(0, count).Select(i => ($"IN{i}", Flag))], Flag,
        (v, _) => v[0].Integer < count && v[(int)v[0].Integer + 1].IsTrue);

    public static IEnumerable<Instruction> All() =>
    [
        Make("ASCII", "Code of a Character", [("IN", Text), ("Pos", Whole)], Whole, (v, _) => Part(v[0].Text!, v[1].Integer, 1) is { Length: 1 } c ? c[0] : 0L),
        Make("CHAR", "Character of a Code", [("Code", Whole)], Text, (v, _) => ((char)(v[0].Integer & 0xFF)).ToString()),
        Make("DELETE", "Delete Characters", [("IN", Text), ("NbC", Whole), ("Pos", Whole)], Text, (v, _) =>
        {
            var (text, count, at) = (v[0].Text!, v[1].Integer, v[2].Integer);
            return at < 1 ? "" : at > text.Length || count <= 0 ? text : text.Remove((int)at - 1, (int)Math.Min(count, text.Length - at + 1));
        }),
        Make("FIND", "Find Characters", [("In", Text), ("Pat", Text)], Whole, (v, _) => 0 == v[1].Text!.Length ? 0L : v[0].Text!.IndexOf(v[1].Text!, StringComparison.Ordinal) + 1L),
        Make("INSERT", "Insert Characters", [("IN", Text), ("Str", Text), ("Pos", Whole)], Text,
            (v, _) => v[2].Integer <= 0 ? "" : v[0].Text!.Insert((int)Math.Min(v[2].Integer - 1, v[0].Text!.Length), v[1].Text!)),
        Make("LEFT", "Left Part of a String", [("IN", Text), ("NbC", Whole)], Text, (v, _) => Part(v[0].Text!, 1, v[1].Integer)),
        Make("MID", "Middle Part of a String", [("IN", Text), ("NbC", Whole), ("Pos", Whole)], Text, (v, _) => Part(v[0].Text!, v[2].Integer, v[1].Integer)),
        Make("MLEN", "Length of a String", [("IN", Text)], Whole, (v, _) => (long)v[0].Text!.Length),
        Make("REPLACE", "Replace Characters", [("IN", Text), ("Str", Text), ("NbC", Whole), ("Pos", Whole)], Text, (v, _) =>
        {
            var (text, put, count, at) = (v[0].Text!, v[1].Text!, v[2].Integer, v[3].Integer);
            return at <= 0 ? "" : at > text.Length ? text + put : count <= 0 ? text
                : text.Remove((int)at - 1, (int)Math.Min(count, text.Length - at + 1)).Insert((int)at - 1, put);
        }),
        Make("RIGHT", "Right Part of a String", [("IN", Text), ("NbC", Whole)], Text,
            (v, _) => v[1].Integer <= 0 ? "" : v[0].Text![(int)Math.Max(0, v[0].Text!.Length - v[1].Integer)..]),
        Choose(4), Choose(8),
        Make("TTABLE", "Truth Table", [("Table", AtomicType.Uint), ("IN0", Flag), ("IN1", Flag), ("IN2", Flag), ("IN3", Flag)], Flag,
            (v, _) => 0 != ((v[0].Integer >> (int)(v[1].Integer + 2 * v[2].Integer + 4 * v[3].Integer + 8 * v[4].Integer)) & 1)),
        Make("TDF", "Time Difference", [("TimeA", AtomicType.Time), ("TimeB", AtomicType.Time)], AtomicType.Time, (v, _) => (long)unchecked((uint)(v[1].Integer - v[0].Integer))),
        Make("DOY", "Within Days of the Year", [.. "ABCD".Select(c => ($"Time{c}", (DataType)MicroTypes.DoyData))], Flag, (v, context) => v.Any(channel => InDays(channel.Place, context))),
        Make("TOW", "Within Times of the Week", [.. "ABCD".Select(c => ($"Time{c}", (DataType)MicroTypes.TowData))], Flag, (v, context) => v.Any(channel => InTimes(channel.Place, context))),
        Make("TND", "End This Cycle", [("Enable", Flag)], Flag, (v, context) =>
        {
            context.EndingCycle |= v[0].IsTrue;
            return v[0].IsTrue;
        }),
        Make("STIS", "Start a Timed Interrupt", [("Enable", Flag), ("IRQType", AtomicType.Udint), ("SetPoint", AtomicType.Uint)], Flag,
            (v, context) => Interrupts(context, v, task => task.StartEvery(v[2].Integer * 1000, context.Now))),
        Make("UID", "Disable an Interrupt", [("Enable", Flag), ("IRQType", AtomicType.Udint)], Flag, (v, context) => Interrupts(context, v, task => task.IsMasked = true)),
        Make("UIE", "Enable an Interrupt", [("Enable", Flag), ("IRQType", AtomicType.Udint)], Flag, (v, context) => Interrupts(context, v, task => task.IsMasked = false)),

        new MicroBlock(MicroTypes.StackInt, "Stack of Integers", ["POP", "R1", "IN", "N"], ["OFLO", "OUT"], Stack),
        new MicroBlock(MicroTypes.Suspend, "Suspend the Controller", ["SusID"], [], (block, context, rungIn) =>
        {
            if (rungIn)
            {
                context.Controller.Suspend(block.Member("SusID")!.Value.GetInteger());
                context.EndingCycle = true;
            }
            return rungIn;
        }),
        new MicroBlock(MicroTypes.Pwm, "Pulse Width Modulation", ["On", "Freq", "DutyCycle", "ChType", "ChSlot", "ChNum"], ["Sts"], (block, context, rungIn) =>
        {
            block.Member("Sts")!.Value.SetInteger(rungIn ? SetPulses(block, context.Controller) : 0);
            return rungIn;
        }),
        new MicroBlock(MicroTypes.HscPlugIn, "High-Speed Counter Plug-In", ["SlotID", "NoiseFilter", "HSCMode", "Start", "Stop"], ["IDCheck", "Initialized", "Accumulator", "Rate"], CountPlugIn),
        new MicroBlock(MicroTypes.ImmediateInput, "Read the Inputs Now", ["InputType", "InputSlot"], ["Sts"], (block, context, rungIn) => Immediate(block, "Input", rungIn, context.Controller.Micro820!.ReadInputs)),
        new MicroBlock(MicroTypes.ImmediateOutput, "Write the Outputs Now", ["OutputType", "OutputSlot"], ["Sts"], (block, context, rungIn) => Immediate(block, "Output", rungIn, context.Controller.Micro820!.WriteOutputs)),
        new MicroBlock(MicroTypes.RtcRead, "Read the Clock", [], ["RTCPresent", "RTCEnabled", "RTCBatLow"], (block, context, rungIn) =>
        {
            if (rungIn)
            {
                WriteClock(block.Member("RTCData")!.Value, LocalTime(context.Controller));
                ShowClock(block, context.Controller);
            }
            return rungIn;
        }),
        new MicroBlock(MicroTypes.RtcSet, "Set the Clock", ["RTCEnable", "RTCData"], ["RTCPresent", "RTCEnabled", "RTCBatLow", "Sts"], (block, context, rungIn) =>
        {
            long status = 0;
            if (rungIn)
            {
                status = SetClock(block, context.Controller) ? 1 : 2;
                ShowClock(block, context.Controller);
            }
            block.Member("Sts")!.Value.SetInteger(status);
            return rungIn;
        }),
    ];

    // Pulses ------------------------------------------------------------------------------------------------------

    /// <summary>PWM's work, and its status: 1 for done, or what is wrong (2080-RM001, PWM status codes). Output 6 then switches
    /// until On is false; with EN off the block does nothing, so the output goes on as it was.</summary>
    private static long SetPulses(DataRef block, Controller controller)
    {
        long M(string name) => block.Member(name)!.Value.GetInteger();
        if (!ReferenceEquals(ControllerModel.Micro820Transistor, controller.Model))
        {
            return 7;
        }
        long problem = M("DutyCycle") > 1000 ? 2 : M("Freq") is < 1 or > 5000 ? 3 : 0 != M("ChType") ? 4 : 0 != M("ChSlot") ? 5 : 0 != M("ChNum") ? 6 : 0;
        if (0 == problem)
        {
            controller.Micro820!.Pulsing = 0 != M("On") ? ((int)M("Freq"), M("DutyCycle") / 1000.0) : null;
        }
        return Math.Max(1, problem);
    }

    /// <summary>
    /// RA_HSCPlugIn: FBEN, the rung, sets the counter up as it turns on; then a rising Start begins to count, and a rising Stop
    /// holds the count. With FBEN off, the outputs and the count are cleared (2080-UM004, Operation Sequence).
    /// </summary>
    private static bool CountPlugIn(DataRef block, ScanContext context, bool rungIn)
    {
        DataRef M(string name) => block.Member(name)!.Value;
        long slot = M("SlotID").GetInteger();
        var plugIns = context.Controller.Micro820!.PlugIns;
        var counter = slot >= 1 && slot <= plugIns.Length ? plugIns[slot - 1] : null;
        bool starting = M("Start").GetBool() && !M("WasStart").GetBool();
        bool stopping = M("Stop").GetBool() && !M("WasStop").GetBool();
        M("WasStart").SetBool(M("Start").GetBool());
        M("WasStop").SetBool(M("Stop").GetBool());
        bool rising = rungIn && !M("FBEN").GetBool();
        M("FBEN").SetBool(rungIn);
        M("FBENO").SetBool(rungIn);
        M("IDCheck").SetBool(rungIn && null != counter);
        long mode = M("HSCMode").GetInteger(), filter = M("NoiseFilter").GetInteger();
        if (!rungIn || null == counter || !IO.HighSpeedCounter.IsMode(mode) || filter >= IO.HighSpeedCounter.Filters.Length)
        {
            if (M("Initialized").GetBool())
            {
                counter?.Clear();
            }
            M("Initialized").SetBool(false);
            M("Accumulator").SetInteger(0);
            M("Rate").SetReal(0);
            return rungIn;
        }
        if (rising || !M("Initialized").GetBool())
        {
            counter.Initialize((int)mode, (int)filter);
            M("Initialized").SetBool(true);
        }
        else if (stopping)
        {
            counter.Stop();
        }
        else if (starting)
        {
            counter.Start();
        }
        M("Accumulator").SetInteger(counter.Accumulator);
        M("Rate").SetReal((float)counter.Rate);
        return rungIn;
    }

    // Strings -----------------------------------------------------------------------------------------------------

    /// <summary>A value as ANY_TO_STRING writes it. The manual gives TRUE and FALSE, 125, and 0s13 for 13 ms; the form of a
    /// longer time and of a REAL is PLCSim's (GAPS.md).</summary>
    public static string ToText(Number value, DataType from)
    {
        if (ReferenceEquals(from, AtomicType.Bool))
        {
            return 0 != value.Integer ? "TRUE" : "FALSE";
        }
        if (!ReferenceEquals(from, AtomicType.Time))
        {
            return value.IsReal ? ((float)value.Real).ToString("0.0#####", CultureInfo.InvariantCulture) : value.Integer.ToString(CultureInfo.InvariantCulture);
        }
        long all = value.Integer;
        string text = $"{all / 1000 % 60}s{all % 1000}";
        return all >= 3_600_000 ? $"{all / 3_600_000}h{all / 60_000 % 60}m{text}" : all >= 60_000 ? $"{all / 60_000}m{text}" : text;
    }

    /// <summary>The number a string holds, for a conversion from it: 1 for TRUE, and 0 for one that is not a number
    /// (GAPS.md).</summary>
    public static Number FromText(string text)
    {
        string t = text.Trim();
        return "TRUE".Equals(t, StringComparison.OrdinalIgnoreCase) ? Number.FromInteger(1)
            : !Operand.TryParseNumber(t, out double value, out bool isReal) ? Number.FromInteger(0)
            : isReal ? Number.FromReal(value) : Number.FromInteger((long)value);
    }

    // The clock ---------------------------------------------------------------------------------------------------

    private static DateTime LocalTime(Controller controller) => DateTime.UnixEpoch.AddMicroseconds(controller.WallClock + controller.LocalOffset);

    private static void WriteClock(DataRef into, DateTime time)
    {
        foreach (var (name, value) in new[] { ("Year", time.Year), ("Month", time.Month), ("Day", time.Day), ("Hour", time.Hour), ("Minute", time.Minute), ("Second", time.Second),
            ("DayOfWeek", (int)time.DayOfWeek) })
        {
            into.Member(name)!.Value.SetInteger(value);
        }
    }

    private static void ShowClock(DataRef block, Controller controller)
    {
        block.Member("RTCPresent")!.Value.SetBool(true);
        block.Member("RTCEnabled")!.Value.SetBool(controller.IsClockEnabled);
        block.Member("RTCBatLow")!.Value.SetBool(false);
    }

    private static bool SetClock(DataRef block, Controller controller)
    {
        controller.IsClockEnabled = block.Member("RTCEnable")!.Value.GetBool();
        if (!controller.IsClockEnabled)
        {
            return true;
        }
        var data = block.Member("RTCData")!.Value;
        int[] v = [.. new[] { "Year", "Month", "Day", "Hour", "Minute", "Second" }.Select(name => (int)data.Member(name)!.Value.GetInteger())];
        if (v[0] is < 2000 or > 2098 || v[1] is < 1 or > 12 || v[2] < 1 || v[2] > DateTime.DaysInMonth(v[0], v[1]) || v[3] > 23 || v[4] > 59 || v[5] > 59)
        {
            return false;
        }
        var time = new DateTime(v[0], v[1], v[2], v[3], v[4], v[5], DateTimeKind.Utc);
        controller.WallClock = (time - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond - controller.LocalOffset;
        return true;
    }

    /// <summary>DOY: from the On day through the Off day, each year or once.</summary>
    private static bool InDays(DataRef channel, ScanContext context)
    {
        int Get(string name) => (int)channel.Member(name)!.Value.GetInteger();
        if (0 == Get("Enable") || !context.Controller.IsClockEnabled)
        {
            return false;
        }
        bool once = 0 != Get("YearlyCenturial");
        foreach (string end in new[] { "On", "Off" })
        {
            int month = Get("Month" + end);
            int year = once ? Get("Year" + end) : 2000; // a leap year, so that 29 February is a day
            if (year is < 2000 or > 2098 || month is < 1 or > 12 || Get("Day" + end) < 1 || Get("Day" + end) > DateTime.DaysInMonth(year, month))
            {
                throw context.Major(0, 0, "A DOY channel that is enabled has a date that does not exist.");
            }
        }
        var now = LocalTime(context.Controller);
        int Day(string end) => (once ? 10_000 * Get("Year" + end) : 0) + 100 * Get("Month" + end) + Get("Day" + end);
        int today = (once ? 10_000 * now.Year : 0) + 100 * now.Month + now.Day;
        return Within(today, Day("On"), Day("Off") + 1);
    }

    /// <summary>TOW: from the On time until the Off time, each day or each week. Sunday is day 0.</summary>
    private static bool InTimes(DataRef channel, ScanContext context)
    {
        int Get(string name) => (int)channel.Member(name)!.Value.GetInteger();
        if (0 == Get("Enable") || !context.Controller.IsClockEnabled)
        {
            return false;
        }
        bool weekly = 0 != Get("DailyWeekly");
        foreach (string end in new[] { "On", "Off" })
        {
            if (Get("Hour" + end) > 23 || Get("Min" + end) > 59 || (weekly && Get("Day" + end) > 6))
            {
                throw context.Major(0, 0, "A TOW channel that is enabled has a time that does not exist.");
            }
        }
        var now = LocalTime(context.Controller);
        int Minute(string end) => (weekly ? 1440 * Get("Day" + end) : 0) + 60 * Get("Hour" + end) + Get("Min" + end);
        return Within((weekly ? 1440 * (int)now.DayOfWeek : 0) + 60 * now.Hour + now.Minute, Minute("On"), Minute("Off"));
    }

    /// <summary>Whether a time is in a range that may go past the end of the day, week, or year.</summary>
    private static bool Within(int now, int on, int off) => on <= off ? now >= on && now < off : now >= on || now < off;

    // Interrupts and I/O ------------------------------------------------------------------------------------------

    /// <summary>Does something to the timed interrupts that an IRQType names, when Enable is on. The result is Enable.</summary>
    private static MicroValue Interrupts(ScanContext context, MicroValue[] inputs, Action<ControllerTask> change)
    {
        if (inputs[0].IsTrue)
        {
            for (int i = 0; i < Micro820Io.TimedInterrupts; ++i)
            {
                if (0 != (inputs[1].Integer & Micro820Io.InterruptWord(i)) && context.Controller.TimedInterrupt(i) is { } task)
                {
                    change(task);
                }
            }
        }
        return inputs[0].IsTrue;
    }

    private static bool Immediate(DataRef block, string what, bool rungIn, Action exchange)
    {
        long status = 0;
        if (rungIn)
        {
            // Only the embedded I/O is there: type 0, slot 0.
            status = 0 != block.Member(what + "Type")!.Value.GetInteger() ? 2 : 0 != block.Member(what + "Slot")!.Value.GetInteger() ? 3 : 1;
            if (1 == status)
            {
                exchange();
            }
        }
        block.Member("Sts")!.Value.SetInteger(status);
        return rungIn;
    }

    /// <summary>STACKINT: pushes IN when the rung (PUSH) turns on, and drops the top when POP does. It goes on with EMPTY.</summary>
    private static bool Stack(DataRef block, ScanContext context, bool rungIn)
    {
        DataRef M(string name) => block.Member(name)!.Value;
        int values = block.Offset + ((StructType)block.Type).Find("Values")!.Offset;
        DataRef Value(long i) => new(block.Buffer, values + 4 * (int)i, AtomicType.Dint);
        long size = Math.Clamp(M("N").GetInteger(), 1, MicroTypes.StackSize);
        long count = Math.Min(size, M("Count").GetInteger());
        bool push = rungIn && !M("PUSH").GetBool();
        bool pop = M("POP").GetBool() && !M("WasPop").GetBool();
        if (M("R1").GetBool())
        {
            count = 0;
        }
        else
        {
            if (push && count < size)
            {
                Value(count++).SetInteger(M("IN").GetInteger());
            }
            count -= pop && count > 0 ? 1 : 0;
        }
        M("PUSH").SetBool(rungIn);
        M("WasPop").SetBool(M("POP").GetBool());
        M("Count").SetInteger(count);
        M("EMPTY").SetBool(0 == count);
        M("OFLO").SetBool(count == size);
        M("OUT").SetInteger(0 == count || count == size ? 0 : Value(count - 1).GetInteger());
        return 0 == count;
    }
}
