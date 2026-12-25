// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Data;

namespace PLCSim.Core.IO;

/// <summary>What a 1734-IK counts. The numbers are those of its configuration (1734-UM006).</summary>
public enum CounterKind
{
    Counter = 0,
    EncoderX1 = 1,
    EncoderX2 = 2,
    EncoderX4 = 4,
    RateMeasurement = 7,
}

/// <summary>
/// The configuration of a 1734-IK, with its defaults (1734-UM006, Default Configuration): a counter, with 50 Hz filters on its
/// inputs, that goes back to 0 at 16,777,215.
/// </summary>
/// <param name="Kind">What it counts.</param>
/// <param name="FilterHertz">The filter on A, B, and Z: 0 (none), 50000, 5000, 500, or 50.</param>
/// <param name="StoreMode">What the Z input does to the count: 0 nothing; 1 stores it; 2 also stops counting while Z is on; 3
/// stores and clears it, and stops counting while Z is on; 4 stores and clears it.</param>
/// <param name="InvertZ">Whether Z works while it is off.</param>
/// <param name="Rollover">The number of counts from 0 to 0 again.</param>
/// <param name="Preset">What the preset bit sets the count to.</param>
/// <param name="SampleMilliseconds">How long rate measurement counts for each result.</param>
/// <param name="RpiMilliseconds">The requested packet interval, how often the module sends its data.</param>
public sealed record CounterSettings(CounterKind Kind = CounterKind.Counter, int FilterHertz = 50, int StoreMode = 0, bool InvertZ = false,
    long Rollover = CounterSettings.LargestCount, long Preset = 0, int SampleMilliseconds = 1000, int RpiMilliseconds = 80)
{
    /// <summary>The largest count of the module's 24-bit counter.</summary>
    public const long LargestCount = 0xFF_FFFF;

    public static readonly int[] Filters = [50, 500, 5000, 50_000, 0];

    /// <summary>What is wrong with the settings, or null.</summary>
    public string? Problem => !Enum.IsDefined(Kind) ? "That is not a kind of counter."
        : !Filters.Contains(FilterHertz) ? "The filter is 50 Hz, 500 Hz, 5 kHz, 50 kHz, or none."
        : StoreMode is < 0 or > 4 ? "The store mode is 0 to 4."
        : Rollover is < 1 or > LargestCount + 1 ? "The rollover value is 1 to 16777216."
        : Preset is < 0 or > LargestCount ? "The preset is 0 to 16777215."
        : SampleMilliseconds is < 10 or > 3000 || 0 != SampleMilliseconds % 10 ? "The sample period is 10 to 3000 ms, in steps of 10 ms."
        : RpiMilliseconds is < 2 or > 750 ? "The RPI is 2 to 750 ms."
        : null;

    /// <summary>The settings as one word, for a saved project.</summary>
    public string ToWord() => string.Create(CultureInfo.InvariantCulture, $"{(int)Kind},{FilterHertz},{StoreMode},{(InvertZ ? 1 : 0)},{Rollover},{Preset},{SampleMilliseconds},{RpiMilliseconds}");

    /// <summary>Reads what <see cref="ToWord"/> wrote, or gives null for anything else.</summary>
    public static CounterSettings? FromWord(string word)
    {
        var numbers = word.Split(',').Select(part => long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out long n) && n <= int.MaxValue ? n : -1).ToList();
        if (8 != numbers.Count || numbers.Contains(-1))
        {
            return null;
        }
        var settings = new CounterSettings((CounterKind)numbers[0], (int)numbers[1], (int)numbers[2], 0 != numbers[3], numbers[4], numbers[5], (int)numbers[6], (int)numbers[7]);
        return null == settings.Problem ? settings : null;
    }
}

/// <summary>
/// A 1734-IK, a POINT I/O module with one 24-bit counter for a 15 to 24 V encoder or pulse source (1734-UM006). It counts by
/// itself, whatever the controller's scan and mode are, and sends the count at its RPI. Its input tag holds the present count,
/// the stored count, and the status word; its output tag, the control bits: 0 clears the count, 1 presets it, 2 clears the
/// stored count. The names of the members are PLCSim's until a project exported from Studio 5000 shows them (GAPS.md).
/// </summary>
public sealed class CounterModule : IoModule
{
    /// <summary>The bits of the status word: no pulses in the last sample, the two bits that count the stored values, and whether
    /// A, B, and Z are on.</summary>
    public const int ZeroFrequency = 1 << 1, StoredCount = 1 << 2, InputA = 1 << 4, InputB = 1 << 5, InputZ = 1 << 6;

    private readonly Tag inputTag;
    private readonly Tag outputTag;
    private readonly PulseInputs inputs = new();
    private CounterSettings settings = new();
    private long control;
    private int storedTimes;
    private long pulses;
    private double sampled;
    private bool zero;

    public CounterModule(int slot)
        : base($"Counter_{slot}", "1734-IK", slot, new CounterSettings().RpiMilliseconds * 1000L)
    {
        inputTag = new Tag(new StructType($"Local:{slot}:I", 12, [new Member("PresentData", AtomicType.Dint, 0), new Member("StoredData", AtomicType.Dint, 4),
            new Member("Status", AtomicType.Int, 8)]), 0, $"Local:{slot}:I");
        outputTag = new Tag(new StructType($"Local:{slot}:O", 4, [new Member("Control", AtomicType.Sint, 0)]), 0, $"Local:{slot}:O");
        inputs.FilterHertz = settings.FilterHertz;
    }

    public override Tag InputTag => inputTag;

    public override Tag? OutputTag => outputTag;

    public override bool IsExpansion => true;

    /// <summary>The configuration. New settings start the count from 0; the stored count stays.</summary>
    public CounterSettings Settings
    {
        get => settings;
        set
        {
            settings = null == value.Problem ? value : throw new ArgumentException(value.Problem);
            inputs.FilterHertz = value.FilterHertz;
            RpiMicroseconds = value.RpiMilliseconds * 1000L;
            Present = pulses = 0;
            sampled = 0;
            zero = false;
        }
    }

    /// <summary>The present count, or in rate measurement the frequency in hertz.</summary>
    public long Present { get; private set; }

    /// <summary>The count stored by Z, or in rate measurement the pulses of the last sample.</summary>
    public long Stored { get; private set; }

    /// <summary>Whether an input's circuit is on.</summary>
    public bool IsOn(int input) => inputs.IsOn(input);

    private bool GateIsOn => inputs.IsOnAfterFilter(PulseInputs.Z) != settings.InvertZ;

    /// <summary>What the module does without power: the counts are lost.</summary>
    internal void LosePower()
    {
        Present = Stored = pulses = 0;
        storedTimes = 0;
        sampled = 0;
        zero = false;
    }

    /// <summary>Counts through a step of the simulation.</summary>
    internal void Count(double seconds, IReadOnlyList<(bool, List<(double, bool)>)> signals)
    {
        inputs.Step(seconds, signals, Change);
        if (CounterKind.RateMeasurement == settings.Kind)
        {
            FinishSamples(seconds);
            sampled += seconds;
        }
    }

    /// <summary>Ends each sample that is over by a time in the step.</summary>
    private void FinishSamples(double time)
    {
        double period = settings.SampleMilliseconds / 1000.0;
        while (sampled + time >= period - 1e-9)
        {
            sampled -= period;
            Present = (long)Math.Round(pulses / period);
            zero = 0 == pulses;
            Store(pulses);
            pulses = 0;
        }
    }

    private void Store(long value)
    {
        Stored = value;
        storedTimes = (storedTimes + 1) % 4;
    }

    private void Change(int input, double time)
    {
        bool on = inputs.IsOnAfterFilter(input);
        if (CounterKind.RateMeasurement == settings.Kind)
        {
            FinishSamples(time);
            pulses += PulseInputs.A == input && on ? 1 : 0;
            return;
        }
        if (PulseInputs.Z == input)
        {
            if (GateIsOn && settings.StoreMode > 0)
            {
                Store(Present);
                Present = settings.StoreMode >= 3 ? 0 : Present;
            }
            return;
        }
        if (settings.StoreMode is 2 or 3 && GateIsOn)
        {
            return;
        }
        int by = CounterKind.Counter == settings.Kind ? PulseInputs.A != input || !on ? 0 : inputs.IsOnAfterFilter(PulseInputs.B) ? -1 : 1
            : inputs.QuadratureCount(input, (int)settings.Kind);
        if (0 != by)
        {
            Present = (Present + by + settings.Rollover) % settings.Rollover;
            Control();
        }
    }

    /// <summary>Does what the control bits ask for, for as long as they are on.</summary>
    private void Control()
    {
        if (CounterKind.RateMeasurement != settings.Kind)
        {
            Present = 0 != (control & 1) ? 0 : 0 != (control & 2) ? settings.Preset : Present;
        }
        Stored = 0 != (control & 4) ? 0 : Stored;
    }

    protected override void ExchangeInputs()
    {
        inputTag.Ref.Member("PresentData")!.Value.SetInteger(Present);
        inputTag.Ref.Member("StoredData")!.Value.SetInteger(Stored);
        inputTag.Ref.Member("Status")!.Value.SetInteger((zero ? ZeroFrequency : 0) | storedTimes * StoredCount
            | (IsOn(PulseInputs.A) ? InputA : 0) | (IsOn(PulseInputs.B) ? InputB : 0) | (IsOn(PulseInputs.Z) ? InputZ : 0));
    }

    /// <summary>Takes the control bits. Outside Run they have their safe state, which is 0 by default, so the module goes on
    /// counting.</summary>
    protected override void ExchangeOutputs(bool running)
    {
        control = running ? outputTag.Ref.Member("Control")!.Value.GetInteger() : 0;
        Control();
    }
}
