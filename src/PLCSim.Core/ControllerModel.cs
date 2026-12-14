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

    /// <summary>
    /// The modules that are part of the controller. The embedded inputs and outputs are one module in slot 1,
    /// "Embedded Discrete_IO", with the tags Local:1:I and Local:1:O, as Studio 5000's I/O configuration shows it for
    /// the lab's controllers. The members of those tags other than Data, and the RPI, are placeholders (GAPS.md).
    /// </summary>
    public IEnumerable<IoModule> CreateModules()
    {
        if (EmbeddedInputs > 0 || EmbeddedOutputs > 0)
        {
            yield return new DiscreteModule("Embedded Discrete_IO", $"{Catalog} embedded discrete I/O", 1, EmbeddedInputs, EmbeddedOutputs, 1000);
        }
    }
}
