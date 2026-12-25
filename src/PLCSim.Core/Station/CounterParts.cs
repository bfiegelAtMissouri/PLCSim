// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.IO;

namespace PLCSim.Core.Station;

/// <summary>A module with the inputs A, B, and Z of a counter. Each has two terminals, and is on with +24 V on the first and
/// 0 V on the second.</summary>
public abstract class PulseTerminals(string id, string label) : Part(id, label)
{
    public override bool HasPulses => true;

    /// <summary>The two terminals of each input, in the order A, B, Z.</summary>
    protected abstract (Terminal Plus, Terminal Minus)[] Pairs { get; }

    /// <summary>What the inputs do in a step.</summary>
    protected List<(bool, List<(double, bool)>)> Signals(Station station) => [.. Pairs.Select(pair =>
        Potential.Zero != station.PotentialOf(pair.Minus) ? (false, [])
            : station.PulsesAt(pair.Plus) is { } train ? (train.IsOnAt(train.From), train.Edges())
            : (Potential.Plus24 == station.PotentialOf(pair.Plus), new List<(double, bool)>()))];
}

/// <summary>
/// The terminals of a 1734-IK counter module (1734-UM006, Wire the Modules), on the expansion bus of the lab station's
/// controller. Its name ends in its slot (CT4), which is also in the names of its tags (Local:4:I).
/// </summary>
public sealed class CounterTerminals : PulseTerminals
{
    public const string Prefix = "CT";

    private Controller? controller;

    public CounterTerminals(string id)
        : base(id, id)
    {
        Module = new CounterModule(SlotOf(id) ?? throw new ArgumentException($"{id} does not end in the number of a slot."));
        foreach (string name in new[] { "A", "Aret", "B", "Bret", "Z", "Zret" })
        {
            AddTerminal(name, JackColor.Screw);
        }
        Pairs = [.. Terminals.Chunk(2).Select(pair => (pair[0], pair[1]))];
    }

    public CounterModule Module { get; }

    protected override (Terminal Plus, Terminal Minus)[] Pairs { get; }

    public override string Settings
    {
        get => Module.Settings.ToWord();
        set => Module.Settings = CounterSettings.FromWord(value) ?? Module.Settings;
    }

    private static int? SlotOf(string id) => id.StartsWith(Prefix, StringComparison.Ordinal)
        && int.TryParse(id[Prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int slot) && slot is >= LabStation.FirstFreeSlot and <= LabStation.LastSlot ? slot : null;

    /// <summary>The name of the next module: the first free slot's, or null when there is none.</summary>
    internal static string? NextName(Station station) => Enumerable.Range(LabStation.FirstFreeSlot, LabStation.LastSlot - LabStation.FirstFreeSlot + 1)
        .Select(slot => $"{Prefix}{slot}").FirstOrDefault(station.IsFree);

    internal static string? WhyNot(Station station) => null == station.LogixController ? "A 1734-IK goes on the lab station's controller; a Micro820 takes a 2080-MOT-HSC."
        : null == NextName(station) ? "The controller has no free slot for another module." : null;

    internal override bool MayStand(Station station) => null != station.LogixController && null != SlotOf(Id);

    internal override void Attach(Station station)
    {
        controller = station.LogixController!;
        controller.AddModule(Module);
    }

    internal override string? WhyNotRemove() => ControllerMode.Run == controller?.Mode ? $"Click Program before you remove {Id}: the running program may use its tags." : null;

    internal override void Detach(Station station) => controller?.RemoveModule(Module);

    internal override void Count(Station station, double seconds)
    {
        if (true == controller?.IsPowered)
        {
            Module.Count(seconds, Signals(station));
        }
        else
        {
            Module.LosePower();
        }
    }
}

/// <summary>
/// The terminals of a 2080-MOT-HSC, the high-speed counter plug-in module (2080-UM004, appendix A), in one of the two plug-in
/// slots of a Micro820. Its name is the controller's with the slot (PLC1-1). Its output cannot be used by a program.
/// </summary>
public sealed class HighSpeedCounterTerminals : PulseTerminals
{
    private readonly string host;

    public HighSpeedCounterTerminals(string id)
        : base(id, id)
    {
        int dash = id.LastIndexOf('-');
        Slot = dash > 0 && int.TryParse(id[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int slot) && slot is >= 1 and <= Micro800.Micro820Io.PlugInSlots ? slot
            : throw new ArgumentException($"{id} does not end in the number of a plug-in slot.");
        host = id[..dash];
        foreach (string name in new[] { "A+", "A-", "B+", "B-", "Z+", "Z-", "O+", "O-" })
        {
            AddTerminal(name, JackColor.Screw);
        }
        Pairs = [.. Terminals.Take(6).Chunk(2).Select(pair => (pair[0], pair[1]))];
    }

    public int Slot { get; }

    public HighSpeedCounter Counter { get; } = new();

    protected override (Terminal Plus, Terminal Minus)[] Pairs { get; }

    private Micro820Terminals? HostIn(Station station) => station.Micro820s.FirstOrDefault(micro => micro.Id == host);

    internal static string? NextName(Station station) => station.Micro820s
        .SelectMany(micro => Enumerable.Range(1, Micro800.Micro820Io.PlugInSlots).Select(slot => $"{micro.Id}-{slot}")).FirstOrDefault(station.IsFree);

    internal static string? WhyNot(Station station) => !station.Micro820s.Any() ? "Add a Micro820 controller first: this module plugs into it."
        : null == NextName(station) ? "Both plug-in slots of the Micro820 are in use." : null;

    internal override bool MayStand(Station station) => null != HostIn(station);

    internal override bool GoesWith(Part removed) => removed is Micro820Terminals && removed.Id == host;

    internal override void Detach(Station station)
    {
        if (HostIn(station) is { } micro)
        {
            micro.Io.PlugIns[Slot - 1] = null;
        }
    }

    public override bool Update(Station station)
    {
        // The controller may have been given another program since, with I/O of its own.
        if (HostIn(station) is { } micro)
        {
            micro.Io.PlugIns[Slot - 1] = Counter;
        }
        return false;
    }

    internal override void Count(Station station, double seconds)
    {
        if (true == HostIn(station)?.Controller.IsPowered)
        {
            Counter.Count(seconds, Signals(station));
        }
        else
        {
            Counter.Clear();
        }
    }
}
