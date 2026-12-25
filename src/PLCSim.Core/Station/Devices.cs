// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Station;

/// <summary>A switch with a changeover contact, such as a limit switch: COM is joined to NC at rest and to NO while the
/// switch is actuated.</summary>
public sealed class ChangeoverSwitch : Part
{
    public ChangeoverSwitch(string id, string label)
        : base(id, label)
    {
        Com = AddTerminal("COM", JackColor.Yellow);
        Nc = AddTerminal("NC", JackColor.Blue);
        No = AddTerminal("NO", JackColor.White);
    }

    public Terminal Com { get; }

    public Terminal Nc { get; }

    public Terminal No { get; }

    public bool Actuated { get; set; }

    public override IEnumerable<(Terminal, Terminal)> Connections() => [(Com, Actuated ? No : Nc)];
}

/// <summary>A selector switch with three positions, such as Hand, Off, and Auto: COM is joined to L on the left, to R on the
/// right, and to neither in the middle.</summary>
public sealed class ThreePositionSwitch : Part
{
    public ThreePositionSwitch(string id, string label)
        : base(id, label)
    {
        Left = AddTerminal("L", JackColor.Yellow);
        Com = AddTerminal("COM", JackColor.Yellow);
        Right = AddTerminal("R", JackColor.Yellow);
    }

    public Terminal Left { get; }

    public Terminal Com { get; }

    public Terminal Right { get; }

    /// <summary>-1 on the left, 0 in the middle, 1 on the right.</summary>
    public int Position { get; private set; }

    /// <summary>Turns the switch one position to the left (-1) or to the right (1).</summary>
    public void Turn(int by) => Position = Math.Clamp(Position + Math.Sign(by), -1, 1);

    public override IEnumerable<(Terminal, Terminal)> Connections() => 0 == Position ? [] : [(Com, Position < 0 ? Left : Right)];
}

/// <summary>A 24 V buzzer: on when + is at +24 V and - at 0 V. It is drawn, not heard.</summary>
public sealed class Buzzer : Part
{
    public Buzzer(string id, string label)
        : base(id, label)
    {
        Plus = AddTerminal("+", JackColor.Red);
        Minus = AddTerminal("-", JackColor.Black);
    }

    public Terminal Plus { get; }

    public Terminal Minus { get; }

    public bool Sounding { get; private set; }

    public override bool Update(Station station)
    {
        Sounding = Potential.Plus24 == station.PotentialOf(Plus) && Potential.Zero == station.PotentialOf(Minus);
        return false;
    }
}

/// <summary>A stack light: red, amber, and green 24 V lamps with one common, 0V.</summary>
public sealed class StackLight : Part
{
    /// <summary>The lamps' jacks, from the top lamp down.</summary>
    public static readonly string[] Lamps = ["RED", "AMB", "GRN"];

    private readonly bool[] lit = new bool[Lamps.Length];

    public StackLight(string id, string label)
        : base(id, label)
    {
        foreach (string lamp in Lamps)
        {
            AddTerminal(lamp, JackColor.Yellow);
        }
        AddTerminal("0V", JackColor.Black);
    }

    /// <summary>Which lamps are lit, in the order of <see cref="Lamps"/>.</summary>
    public IReadOnlyList<bool> Lit => lit;

    public override bool Update(Station station)
    {
        bool grounded = Potential.Zero == station.PotentialOf(Terminal("0V"));
        for (int i = 0; i < lit.Length; ++i)
        {
            lit[i] = grounded && Potential.Plus24 == station.PotentialOf(Terminal(Lamps[i]));
        }
        return false;
    }
}

/// <summary>Jacks joined inside: all to each other (a distribution block), or in pairs (a terminal strip).</summary>
public sealed class JoinedJacks : Part
{
    private readonly (Terminal, Terminal)[] joined;

    private JoinedJacks(string id, string label, IEnumerable<string> jacks, Func<JoinedJacks, IEnumerable<(Terminal, Terminal)>> join)
        : base(id, label)
    {
        foreach (string jack in jacks)
        {
            AddTerminal(jack, JackColor.Yellow);
        }
        joined = [.. join(this)];
    }

    /// <summary>A distribution block: every jack is joined to the others.</summary>
    public static JoinedJacks Block(string id, int count) => new(id, id, Enumerable.Range(1, count).Select(i => $"{i}"),
        part => part.Terminals.Skip(1).Select(jack => (part.Terminals[0], jack)));

    /// <summary>A terminal strip: numbered terminals, each with two jacks (1A and 1B) that are joined.</summary>
    public static JoinedJacks Strip(string id, int count) => new(id, id, Enumerable.Range(1, count).SelectMany(i => new[] { $"{i}A", $"{i}B" }),
        part => part.Terminals.Chunk(2).Select(pair => (pair[0], pair[1])));

    public override IEnumerable<(Terminal, Terminal)> Connections() => joined;
}

/// <summary>A module of several switches, lights, or relays that is added and removed as one part. Its devices are parts of the
/// station too, named after the module (BL1_PB1).</summary>
public sealed class DeviceModule : Part
{
    private readonly List<(Terminal, Terminal)> joined = [];

    private DeviceModule(string id, IReadOnlyList<Part> inside)
        : base(id, id) => Inside = inside;

    public override IReadOnlyList<Part> Inside { get; }

    public override IEnumerable<(Terminal, Terminal)> Connections() => joined;

    /// <summary>The device with a short name (PB1).</summary>
    public T Device<T>(string name) where T : Part => (T)Inside.First(part => part.Id == $"{Id}_{name}");

    /// <summary>Three pushbuttons, the third normally closed, and three lights, each on jacks of its own.</summary>
    public static DeviceModule ButtonsAndLights(string id) => new(id,
    [
        .. Enumerable.Range(1, 3).Select(i => new Switch($"{id}_PB{i}", $"{id} button {i}", SwitchKind.Pushbutton, 3 == i, JackColor.Yellow)),
        .. new[] { LightColor.Red, LightColor.Amber, LightColor.Green }.Select((color, i) =>
            new Light($"{id}_L{i + 1}", $"{id} light {i + 1}", color, JackColor.Red, JackColor.Black)),
    ]);

    /// <summary>A two-pole relay and a 24 V light, on jacks.</summary>
    public static DeviceModule RelayPanel(string id) => new(id,
    [
        new Relay($"{id}_K", $"{id} relay", 2, JackColor.Red, jackContacts: true),
        new Light($"{id}_LED", $"{id} light", LightColor.Green, JackColor.Red, JackColor.Black),
    ]);

    /// <summary>
    /// Two selector switches, four pushbuttons, and nine lights in one box, wired inside to two common jacks: the switches
    /// put +24 V from the 24V jack on DI0 to DI5, and the lights are between DO0 to DO8 and the 0V jack.
    /// </summary>
    public static DeviceModule SwitchAndLightBox(string id)
    {
        var switches = Enumerable.Range(0, 6).Select(i =>
            new Switch($"{id}_DI{i}", $"{id} DI {i}", i < 2 ? SwitchKind.Selector : SwitchKind.Pushbutton)).ToList();
        var lights = Enumerable.Range(0, 9).Select(i =>
            new Light($"{id}_DO{i}", $"{id} DO {i}", i < 5 ? LightColor.Green : LightColor.Red)).ToList();
        var box = new DeviceModule(id, [.. switches, .. lights]);
        var plus = box.AddTerminal("24V", JackColor.Red);
        var minus = box.AddTerminal("0V", JackColor.Black);
        for (int i = 0; i < switches.Count; ++i)
        {
            box.joined.Add((plus, switches[i].A));
            box.joined.Add((switches[i].B, box.AddTerminal($"DI{i}", JackColor.Yellow)));
        }
        for (int i = 0; i < lights.Count; ++i)
        {
            box.joined.Add((box.AddTerminal($"DO{i}", JackColor.Blue), lights[i].Plus));
            box.joined.Add((lights[i].Minus, minus));
        }
        return box;
    }
}
