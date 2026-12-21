// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;

namespace PLCSim.Core.IO;

/// <summary>
/// The data of the two-channel POINT I/O voltage modules as 1734-UM001 gives it, with the modules' default
/// configuration (0 to 10 V mode, scalers 0 at 0 V and 10,000 at 10 V, alarms enabled and unlatched, no digital
/// filter). The input module produces six bytes: Channel 0 and Channel 1 data (2 bytes each), then a status byte for
/// each channel; the output module consumes the two channels' data and produces a status byte for each. The member
/// names (Ch0Data, Ch0Status) are PLCSim's until a project exported from the lab's controllers shows Studio 5000's
/// (GAPS.md).
/// </summary>
public static class AnalogLayout
{
    /// <summary>The default scalers: 0 counts at 0 V (Low Engineering) and 10,000 counts at 10 V (High Engineering).</summary>
    public const double CountsPerVolt = 1000;

    /// <summary>The input converter's step: 15 bits plus sign, 320 µV per count.</summary>
    public const double InputStepVolts = 0.000_32;

    /// <summary>The input's limits in 0 to 10 V mode: it reports underrange at -0.25 V and overrange at +10.25 V.</summary>
    public const double InputMinVolts = -0.25;

    /// <summary>The input's overrange limit.</summary>
    public const double InputMaxVolts = 10.25;

    /// <summary>The output converter's step: 14 bits (13 plus sign), 1.28 mV per count.</summary>
    public const double OutputStepVolts = 0.001_28;

    /// <summary>The output's range in 0 to 10 V mode; the default clamps hold it there (1734-UM001, Low and High
    /// Clamps: -32,768 counts is 0 V and +32,767 counts is +10 V).</summary>
    public const double OutputMaxVolts = 10;

    /// <summary>The input module's default real time sample (RTS) period: it reads its channels this often, and sends
    /// the latest reading at each RPI.</summary>
    public const long InputSampleMicroseconds = 100_000;

    /// <summary>The default RPI of a POINT I/O analog module with a direct connection.</summary>
    public const long RpiMicroseconds = 50_000;

    /// <summary>The default process alarm limits of a 1734-IE2V, in counts.</summary>
    public const long LowLowAlarm = 200, LowAlarm = 500, HighAlarm = 9_500, HighHighAlarm = 9_800;

    /// <summary>Input status bits (1734-UM001, Channel Status Byte).</summary>
    public const int ChannelFault = 1 << 0, LowAlarmBit = 1 << 2, HighAlarmBit = 1 << 3, LowLowAlarmBit = 1 << 4,
        HighHighAlarmBit = 1 << 5, Underrange = 1 << 6, Overrange = 1 << 7;

    /// <summary>Output status bits: Low Clamp and High Clamp.</summary>
    public const int LowClamp = 1 << 2, HighClamp = 1 << 3;

    internal static Tag DataTag(string name, int channels, bool status)
    {
        var members = new List<Member>();
        for (int i = 0; i < channels; ++i)
        {
            members.Add(new Member($"Ch{i}Data", AtomicType.Int, 2 * i));
        }
        if (status)
        {
            for (int i = 0; i < channels; ++i)
            {
                members.Add(new Member($"Ch{i}Status", AtomicType.Sint, 2 * channels + i));
            }
        }
        int size = 2 * channels + (status ? channels : 0);
        return new Tag(new StructType(name, size, members), 0, name);
    }

    /// <summary>The scaled value an input channel reports for a voltage: limited to the input's range, converted at
    /// 320 µV a step, then scaled.</summary>
    public static long InputCounts(double volts)
    {
        double limited = Math.Clamp(volts, InputMinVolts, InputMaxVolts);
        double converted = Math.Round(limited / InputStepVolts) * InputStepVolts;
        return (long)Math.Round(converted * CountsPerVolt, MidpointRounding.AwayFromZero);
    }

    /// <summary>The status byte of an input channel for a voltage, with the default alarm limits: each alarm, range,
    /// and the Channel Fault bit, which is set whenever any other is.</summary>
    public static int InputStatus(double volts)
    {
        long counts = InputCounts(volts);
        int status = 0;
        if (counts < LowAlarm)
        {
            status |= LowAlarmBit;
        }
        if (counts > HighAlarm)
        {
            status |= HighAlarmBit;
        }
        if (counts < LowLowAlarm)
        {
            status |= LowLowAlarmBit;
        }
        if (counts > HighHighAlarm)
        {
            status |= HighHighAlarmBit;
        }
        if (volts <= InputMinVolts)
        {
            status |= Underrange;
        }
        if (volts >= InputMaxVolts)
        {
            status |= Overrange;
        }
        return 0 == status ? 0 : status | ChannelFault;
    }

    /// <summary>The voltage an output channel drives for a scaled value: scaled, limited to 0 to 10 V, and converted
    /// at 1.28 mV a step.</summary>
    public static double OutputVolts(long counts)
    {
        double volts = Math.Clamp(counts / CountsPerVolt, 0, OutputMaxVolts);
        return Math.Round(volts / OutputStepVolts) * OutputStepVolts;
    }
}

/// <summary>
/// A 1734-IE2V: two voltage inputs. The module reads its channels every real time sample period (100 ms by default)
/// and sends the latest reading and the channels' status to its input tag (Local:slot:I) at its RPI (1734-UM001).
/// </summary>
public sealed class AnalogInputModule : IoModule
{
    private readonly Tag inputTag;
    private readonly DataRef[] data;
    private readonly DataRef[] status;
    private readonly double[] sampled;
    private long lastSample = long.MinValue;

    public AnalogInputModule(string name, string catalog, int slot, int channels, long rpiMicroseconds)
        : base(name, catalog, slot, rpiMicroseconds)
    {
        FieldVolts = new double[channels];
        sampled = new double[channels];
        inputTag = AnalogLayout.DataTag($"Local:{slot}:I", channels, status: true);
        data = Enumerable.Range(0, channels).Select(i => inputTag.Ref.Member($"Ch{i}Data")!.Value).ToArray();
        status = Enumerable.Range(0, channels).Select(i => inputTag.Ref.Member($"Ch{i}Status")!.Value).ToArray();
    }

    public override Tag InputTag => inputTag;

    public override bool IsExpansion => true;

    /// <summary>The voltage at each input channel.</summary>
    public double[] FieldVolts { get; }

    /// <summary>How often the module reads its channels (its real time sample period).</summary>
    public long SampleMicroseconds { get; set; } = AnalogLayout.InputSampleMicroseconds;

    protected override void ExchangeInputs()
    {
        if (long.MinValue == lastSample || Now - lastSample >= SampleMicroseconds)
        {
            Array.Copy(FieldVolts, sampled, sampled.Length);
            lastSample = Now;
        }
        for (int i = 0; i < data.Length; ++i)
        {
            data[i].SetInteger(AnalogLayout.InputCounts(sampled[i]));
            status[i].SetInteger(unchecked((sbyte)AnalogLayout.InputStatus(sampled[i])));
        }
    }
}

/// <summary>
/// A 1734-OE2V: two voltage outputs. While the controller is in Run the module drives each channel at the voltage its
/// output tag (Local:slot:O.Ch0Data) asks for; in Program mode or on a fault it goes to its default idle and fault
/// state, the low clamp, which is 0 V in 0 to 10 V mode (1734-UM001, Fault and Idle/Program Mode Action). A channel's
/// status reports the low or high clamp when its data reaches the default clamp, -32,768 or +32,767.
/// </summary>
public sealed class AnalogOutputModule : IoModule
{
    private readonly Tag inputTag;
    private readonly Tag outputTag;
    private readonly DataRef[] data;
    private readonly DataRef[] status;

    public AnalogOutputModule(string name, string catalog, int slot, int channels, long rpiMicroseconds)
        : base(name, catalog, slot, rpiMicroseconds)
    {
        FieldVolts = new double[channels];
        inputTag = new Tag(new StructType($"Local:{slot}:I", channels, Enumerable.Range(0, channels)
            .Select(i => new Member($"Ch{i}Status", AtomicType.Sint, i)).ToArray()), 0, $"Local:{slot}:I");
        outputTag = AnalogLayout.DataTag($"Local:{slot}:O", channels, status: false);
        data = Enumerable.Range(0, channels).Select(i => outputTag.Ref.Member($"Ch{i}Data")!.Value).ToArray();
        status = Enumerable.Range(0, channels).Select(i => inputTag.Ref.Member($"Ch{i}Status")!.Value).ToArray();
    }

    public override Tag InputTag => inputTag;

    public override Tag? OutputTag => outputTag;

    public override bool IsExpansion => true;

    /// <summary>The voltage each output channel drives.</summary>
    public double[] FieldVolts { get; }

    /// <summary>The module's only inputs are the status of its outputs, set with them.</summary>
    protected override void ExchangeInputs()
    {
    }

    protected override void ExchangeOutputs(bool running)
    {
        bool changed = false;
        for (int i = 0; i < data.Length; ++i)
        {
            long counts = data[i].GetInteger();
            double volts = running ? AnalogLayout.OutputVolts(counts) : 0;
            int clamp = !running ? 0
                : short.MinValue == counts ? AnalogLayout.LowClamp
                : short.MaxValue == counts ? AnalogLayout.HighClamp
                : 0;
            status[i].SetInteger(clamp);
            changed |= volts != FieldVolts[i];
            FieldVolts[i] = volts;
        }
        if (changed)
        {
            RaiseOutputsChanged();
        }
    }
}
