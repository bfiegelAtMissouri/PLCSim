// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Station;

/// <summary>A knob with three jacks. The middle one (W) is at a voltage between those of the two ends, as far along as the knob
/// is turned. The current it would supply is not modeled.</summary>
public sealed class Potentiometer : Fixture
{
    private double? volts;

    public Potentiometer(string id, string label)
        : base(id, label)
    {
        High = AddTerminal("+", JackColor.Red);
        Wiper = AddTerminal("W", JackColor.Yellow);
        Low = AddTerminal("-", JackColor.Black);
    }

    public Terminal High { get; }

    public Terminal Wiper { get; }

    public Terminal Low { get; }

    public override IEnumerable<(Terminal, double)> Voltages() => volts is { } v ? [(Wiper, v)] : [];

    public override bool Update(Station station)
    {
        double? now = station.VoltsAt(High) is { } high && station.VoltsAt(Low) is { } low ? low + (high - low) * Knob : null;
        bool changed = now != volts;
        volts = now;
        return changed;
    }
}

/// <summary>A voltmeter: shows the voltage between its two jacks.</summary>
public sealed class Voltmeter : Part
{
    public Voltmeter(string id, string label)
        : base(id, label)
    {
        Plus = AddTerminal("+", JackColor.Red);
        Minus = AddTerminal("-", JackColor.Black);
    }

    public Terminal Plus { get; }

    public Terminal Minus { get; }

    /// <summary>The reading, or null when a jack is connected to nothing.</summary>
    public double? Reading { get; private set; }

    public override bool Update(Station station)
    {
        Reading = station.VoltsAt(Plus) - station.VoltsAt(Minus);
        return false;
    }
}

/// <summary>A kind of part a student can add to a station.</summary>
/// <param name="Key">The name a saved project uses.</param>
/// <param name="Name">The name in the menu.</param>
/// <param name="Prefix">What the names of such parts start with (PB1, PB2).</param>
/// <param name="Create">Makes one with a name.</param>
/// <param name="Width">The width it takes in the drawing.</param>
/// <param name="Height">The height it takes in the drawing.</param>
public sealed record PartKind(string Key, string Name, string Prefix, Func<string, Part> Create, double Width = 92, double Height = 106)
{
    /// <summary>A Micro820 controller. It has a program of its own, given when it is added.</summary>
    public static readonly PartKind Micro820 = new("Micro820", "Micro820 controller...", "PLC", id => new Micro820Terminals(id), 520, 190);

    public static IReadOnlyList<PartKind> All { get; } =
    [
        new("ButtonOpen", "Pushbutton, normally open", "PB", id => new Switch(id, id, SwitchKind.Pushbutton, false, JackColor.Yellow)),
        new("ButtonClosed", "Pushbutton, normally closed", "PB", id => new Switch(id, id, SwitchKind.Pushbutton, true, JackColor.Yellow)),
        new("Selector", "Selector switch", "SS", id => new Switch(id, id, SwitchKind.Selector, false, JackColor.Yellow)),
        new("LightGreen", "Light, green", "LT", id => new Light(id, id, LightColor.Green, JackColor.Red, JackColor.Black)),
        new("LightRed", "Light, red", "LT", id => new Light(id, id, LightColor.Red, JackColor.Red, JackColor.Black)),
        new("LightAmber", "Light, amber", "LT", id => new Light(id, id, LightColor.Amber, JackColor.Red, JackColor.Black)),
        new("Relay", "Relay, 24 V coil", "CR", id => new Relay(id, id, 1, JackColor.Red, jackContacts: true)),
        new("Potentiometer", "Potentiometer (knob)", "POT", id => new Potentiometer(id, id) { Knob = 0.5 }),
        new("Voltmeter", "Voltmeter", "VM", id => new Voltmeter(id, id)),
        new("Conveyor", "Sorting conveyor", "CV", id => new Conveyor(id, id), 440, 190),
        Micro820,
    ];
}

/// <summary>A part a student added, and where it stands in the drawing.</summary>
public sealed class AddedPart(PartKind kind, Part part, double x, double y)
{
    public PartKind Kind { get; } = kind;

    public Part Part { get; } = part;

    public double X { get; set; } = x;

    public double Y { get; set; } = y;
}
