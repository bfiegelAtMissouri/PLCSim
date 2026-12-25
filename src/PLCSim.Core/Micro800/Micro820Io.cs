// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Data;

namespace PLCSim.Core.Micro800;

/// <summary>
/// The embedded I/O and the system variables of a Micro820 with 20 points: 12 digital inputs, of which the first four are
/// also 0 to 10 V analog inputs, 7 outputs (relays or transistors), and a 0 to 10 V analog output (2080-UM005). Unlike Logix I/O, it is tied to
/// the scan: the inputs are read before the programs run, and the outputs are written after them.
/// </summary>
public sealed class Micro820Io
{
    public const int InputCount = 12;
    public const int OutputCount = 7;
    public const int AnalogInputCount = 4;

    /// <summary>The largest count of the 12-bit converters, at 10 V.</summary>
    public const int FullScaleCounts = 4095;

    public const double FullScaleVolts = 10;

    private readonly Tag[] inputs = Variables("_IO_EM_DI_", InputCount, AtomicType.Bool);
    private readonly Tag[] outputs = Variables("_IO_EM_DO_", OutputCount, AtomicType.Bool);
    private readonly Tag[] analogInputs = Variables("_IO_EM_AI_", AnalogInputCount, AtomicType.Uint);
    private readonly Tag[] analogOutput = Variables("_IO_EM_AO_", 1, AtomicType.Uint);
    private readonly Tag firstScan = new(AtomicType.Bool, 0, "_SYSVA_FIRST_SCAN");
    private readonly Tag powerUp = new(AtomicType.Bool, 0, "_SYSVA_POWER_UP_BIT");
    private readonly Tag cycles = new(AtomicType.Dint, 0, "__SYSVA_CYCLECNT");
    private readonly Tag cycleTime = new(AtomicType.Time, 0, "__SYSVA_TCYCURRENT");
    private readonly Tag longestCycle = new(AtomicType.Time, 0, "__SYSVA_TCYMAXIMUM");

    /// <summary>The number of plug-in modules a Micro820 takes.</summary>
    public const int PlugInSlots = 2;

    /// <summary>The high-speed counter in each plug-in slot, or null for an empty one.</summary>
    public IO.HighSpeedCounter?[] PlugIns { get; } = new IO.HighSpeedCounter?[PlugInSlots];

    /// <summary>The output that can switch at a set frequency (2080-RM001, PWM).</summary>
    public const int PulseOutput = 6;

    /// <summary>What PWM has output 6 do: its frequency in hertz, and the share of the time it is on. Null while PWM is off and
    /// the output follows its variable.</summary>
    public (int Hertz, double Share)? Pulsing { get; internal set; }

    /// <summary>The number of selectable timed interrupts, STI0 and STI1.</summary>
    public const int TimedInterrupts = 2;

    /// <summary>The value of IRQ_STI0 or IRQ_STI1. The numbers are PLCSim's (GAPS.md); a program uses the words.</summary>
    public static uint InterruptWord(int index) => 1u << index;

    private readonly Tag[] interruptWords = [.. Enumerable.Range(0, TimedInterrupts).Select(i => new Tag(AtomicType.Udint, 0, $"IRQ_STI{i}"))];

    internal Micro820Io(TagScope tags)
    {
        for (int i = 0; i < TimedInterrupts; ++i)
        {
            interruptWords[i].Ref.SetInteger(InterruptWord(i));
        }
        foreach (var tag in new[] { inputs, analogInputs, outputs, analogOutput, [firstScan, powerUp, cycles, cycleTime, longestCycle], interruptWords }.SelectMany(t => t))
        {
            tags.AddModuleTag(tag);
        }
    }

    private static Tag[] Variables(string stem, int count, DataType type) =>
        [.. Enumerable.Range(0, count).Select(i => new Tag(type, 0, stem + i.ToString("00", CultureInfo.InvariantCulture)))];

    /// <summary>Whether each digital input's circuit is on.</summary>
    public bool[] FieldInputs { get; } = new bool[InputCount];

    /// <summary>The voltage at each analog input.</summary>
    public double[] FieldVolts { get; } = new double[AnalogInputCount];

    /// <summary>Whether each output is on. While PWM switches output 6, this holds what its variable asks for.</summary>
    public bool[] FieldOutputs { get; } = new bool[OutputCount];

    /// <summary>The voltage at the analog output.</summary>
    public double OutputVolts { get; private set; }

    /// <summary>True for a variable a program cannot write: an input or a system variable.</summary>
    internal bool IsReadOnly(byte[] data) =>
        inputs.Concat(analogInputs).Concat(interruptWords).Concat([firstScan, powerUp, cycles, cycleTime, longestCycle]).Any(tag => ReferenceEquals(tag.Data, data));

    internal void ReadInputs()
    {
        for (int i = 0; i < InputCount; ++i)
        {
            inputs[i].Ref.SetBool(FieldInputs[i]);
        }
        for (int i = 0; i < AnalogInputCount; ++i)
        {
            analogInputs[i].Ref.SetInteger((long)Math.Round(Math.Clamp(FieldVolts[i] / FullScaleVolts, 0, 1) * FullScaleCounts));
        }
    }

    internal void WriteOutputs()
    {
        for (int i = 0; i < OutputCount; ++i)
        {
            FieldOutputs[i] = outputs[i].Ref.GetBool();
        }
        OutputVolts = Math.Min(analogOutput[0].Ref.GetInteger(), FullScaleCounts) * FullScaleVolts / FullScaleCounts;
    }

    /// <summary>Leaving Run turns the outputs off; the analog output holds (2080-UM005, Power Up and First Scan).</summary>
    internal void OutputsOff()
    {
        Array.Clear(FieldOutputs);
        Pulsing = null;
    }

    /// <summary>Going to Run clears the digital output variables; the analog one keeps its value.</summary>
    internal void Start()
    {
        foreach (var tag in outputs)
        {
            Array.Clear(tag.Data);
        }
        cycles.Ref.SetInteger(0);
        longestCycle.Ref.SetInteger(0);
    }

    /// <summary>Without power the relays drop out and the analog output is at 0 V.</summary>
    internal void LosePower()
    {
        OutputsOff();
        OutputVolts = 0;
        foreach (var tag in outputs.Concat(analogOutput))
        {
            Array.Clear(tag.Data);
        }
    }

    internal void BeginCycle(bool first, bool afterPowerUp)
    {
        firstScan.Ref.SetBool(first);
        powerUp.Ref.SetBool(afterPowerUp);
    }

    internal void EndCycle(long microseconds)
    {
        cycles.Ref.SetInteger(cycles.Ref.GetInteger() + 1);
        cycleTime.Ref.SetInteger(microseconds / 1000);
        longestCycle.Ref.SetInteger(Math.Max(longestCycle.Ref.GetInteger(), microseconds / 1000));
    }
}
