// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.IO;

namespace PLCSim.Core;

/// <summary>A controller catalog number and what comes with it: its embedded I/O and limits.</summary>
public sealed record ControllerModel(string Catalog, string Description, int EmbeddedInputs, int EmbeddedOutputs, long UserMemoryBytes)
{
    /// <summary>
    /// CompactLogix 5370 L1, 1769-L16ER-BB1B: 16 sinking 24 V DC inputs, 16 sourcing 24 V DC outputs, 384 KB of user
    /// memory, two EtherNet/IP ports, and up to six 1734 POINT I/O modules (Rockwell configurator cut sheet).
    /// </summary>
    public static readonly ControllerModel L16ER = new("1769-L16ER-BB1B", "CompactLogix 5370 L1 controller", 16, 16, 384 * 1024);

    public static IReadOnlyList<ControllerModel> All { get; } = [L16ER];

    /// <summary>The modules that are part of the controller. The slot numbers and tag layout are placeholders until a
    /// lab project shows the real ones (GAPS.md).</summary>
    public IEnumerable<IoModule> CreateModules()
    {
        if (EmbeddedInputs > 0)
        {
            yield return new DiscreteModule("Embedded inputs", $"{Catalog} embedded inputs", 1, EmbeddedInputs, 0, 1000);
        }
        if (EmbeddedOutputs > 0)
        {
            yield return new DiscreteModule("Embedded outputs", $"{Catalog} embedded outputs", 2, 0, EmbeddedOutputs, 1000);
        }
    }
}
