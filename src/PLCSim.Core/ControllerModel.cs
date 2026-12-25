// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.IO;

namespace PLCSim.Core;

/// <summary>The controller families PLCSim simulates, which have different languages, scans, and data types.</summary>
public enum ControllerFamily
{
    /// <summary>CompactLogix, programmed in Studio 5000 Logix Designer.</summary>
    Logix,

    /// <summary>Micro800, programmed in Connected Components Workbench.</summary>
    Micro800,
}

/// <summary>A controller catalog number and what comes with it: its embedded I/O and limits.</summary>
public sealed record ControllerModel(string Catalog, string Description, int EmbeddedInputs, int EmbeddedOutputs, long UserMemoryBytes,
    ControllerFamily Family = ControllerFamily.Logix)
{
    /// <summary>
    /// CompactLogix 5370 L1, 1769-L16ER-BB1B: 16 sinking 24 V DC inputs, 16 sourcing 24 V DC outputs, 384 KB of user
    /// memory, two EtherNet/IP ports, and up to six 1734 POINT I/O modules (Rockwell configurator cut sheet).
    /// </summary>
    public static readonly ControllerModel L16ER = new("1769-L16ER-BB1B", "CompactLogix 5370 L1 controller", 16, 16, 384 * 1024);

    /// <summary>Micro820, 2080-LC20-20QWB: 12 inputs for 24 V DC, four of them also analog, 7 relay outputs, an analog output,
    /// and 20 KB of data memory (2080-UM005).</summary>
    public static readonly ControllerModel Micro820 =
        new("2080-LC20-20QWB", "Micro820 controller", Micro800.Micro820Io.InputCount, Micro800.Micro820Io.OutputCount, 20 * 1024, ControllerFamily.Micro800);

    /// <summary>Micro820, 2080-LC20-20QBB: as the 2080-LC20-20QWB, but its outputs are transistors that supply 24 V DC, and
    /// output 6 can switch at a set frequency (2080-UM005; 2080-RM001, PWM).</summary>
    public static readonly ControllerModel Micro820Transistor = Micro820 with { Catalog = "2080-LC20-20QBB", Description = "Micro820 controller with transistor outputs" };

    public static IReadOnlyList<ControllerModel> All { get; } = [L16ER, Micro820, Micro820Transistor];

    /// <summary>
    /// The modules that are part of the controller. The embedded inputs and outputs are one module in slot 1,
    /// "Embedded Discrete_IO", with the tags Local:1:I (Fault, Data) and Local:1:O (Data) and an RPI of 20 ms, as a
    /// project exported from a lab controller shows it.
    /// </summary>
    public IEnumerable<IoModule> CreateModules()
    {
        if (ControllerFamily.Micro800 == Family)
        {
            yield break; // its I/O is part of the scan (Micro820Io)
        }
        if (EmbeddedInputs > 0 || EmbeddedOutputs > 0)
        {
            yield return new DiscreteModule("Embedded Discrete_IO", $"{Catalog} embedded discrete I/O", 1, EmbeddedInputs, EmbeddedOutputs, 20_000);
        }
    }
}
