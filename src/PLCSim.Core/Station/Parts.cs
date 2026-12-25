// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.IO;

namespace PLCSim.Core.Station;

/// <summary>A 24 V DC supply: +V and -V (0 V).</summary>
public sealed class Supply24 : Part
{
    public Supply24(string id, string label, JackColor plus = JackColor.None, JackColor minus = JackColor.None)
        : base(id, label)
    {
        Plus = AddTerminal("+V", plus);
        Minus = AddTerminal("-V", minus);
    }

    public Terminal Plus { get; }

    public Terminal Minus { get; }

    /// <summary>Whether the supply has power. While it is off, both terminals float.</summary>
    public bool On { get; set; } = true;

    public override IEnumerable<(Terminal, Potential)> Sources() =>
        On ? [(Plus, Potential.Plus24), (Minus, Potential.Zero)] : [];
}

/// <summary>
/// A switch with one contact between terminals A and B: a momentary pushbutton (closed while pressed for a normally
/// open contact, open while pressed for a normally closed one), or a maintained selector or toggle switch.
/// </summary>
public sealed class Switch : Part
{
    public Switch(string id, string label, SwitchKind kind, bool normallyClosed = false, JackColor jackA = JackColor.None,
        JackColor? jackB = null)
        : base(id, label)
    {
        Kind = kind;
        NormallyClosed = normallyClosed;
        A = AddTerminal("A", jackA);
        B = AddTerminal("B", jackB ?? jackA);
    }

    public SwitchKind Kind { get; }

    public bool NormallyClosed { get; }

    public Terminal A { get; }

    public Terminal B { get; }

    /// <summary>Pressed (a pushbutton held down) or on (a selector or toggle turned on).</summary>
    public bool Actuated { get; set; }

    public bool Closed => Actuated != NormallyClosed;

    public override IEnumerable<(Terminal, Terminal)> Connections() => Closed ? [(A, B)] : [];
}

public enum SwitchKind
{
    Pushbutton,
    Selector,
    Toggle,

    /// <summary>A pushbutton that stays in once pushed, until it is released.</summary>
    EmergencyStop,
}

/// <summary>A 24 V indicator light between + and -: lit when + is at +24 V and - at 0 V.</summary>
public sealed class Light : Part
{
    public Light(string id, string label, LightColor color, JackColor plus = JackColor.None, JackColor minus = JackColor.None)
        : base(id, label)
    {
        Color = color;
        Plus = AddTerminal("+", plus);
        Minus = AddTerminal("-", minus);
    }

    public LightColor Color { get; }

    public Terminal Plus { get; }

    public Terminal Minus { get; }

    public bool Lit => Brightness > 0;

    /// <summary>The share of the time it has power, 0 to 1, which the eye sees as brightness.</summary>
    public double Brightness { get; private set; }

    public override bool Update(Station station)
    {
        Brightness = Potential.Zero == station.PotentialOf(Minus) ? station.ShareOn(Plus) : 0;
        return false;
    }
}

public enum LightColor
{
    Red,
    Green,
    Amber,
    White,
    Blue,
}

/// <summary>
/// A relay with a 24 V coil (A1, A2) and changeover contacts: each pole has a common (COM), a normally closed contact
/// (NC), and a normally open contact (NO). The coil picks up when A1 is at +24 V and A2 at 0 V; the contacts change at
/// once (pickup and dropout times are not modeled).
/// </summary>
public sealed class Relay : Part
{
    private readonly (Terminal Com, Terminal Nc, Terminal No)[] poles;

    public Relay(string id, string label, int poleCount, JackColor coil = JackColor.None, bool jackContacts = false)
        : base(id, label)
    {
        A1 = AddTerminal("A1", JackColor.None == coil ? JackColor.None : JackColor.Red);
        A2 = AddTerminal("A2", JackColor.None == coil ? JackColor.None : JackColor.Black);
        poles = new (Terminal, Terminal, Terminal)[poleCount];
        for (int i = 0; i < poleCount; ++i)
        {
            poles[i] = (AddTerminal($"COM{i + 1}", jackContacts ? JackColor.Yellow : JackColor.None),
                AddTerminal($"NC{i + 1}", jackContacts ? JackColor.Blue : JackColor.None),
                AddTerminal($"NO{i + 1}", jackContacts ? JackColor.White : JackColor.None));
        }
    }

    public Terminal A1 { get; }

    public Terminal A2 { get; }

    public int PoleCount => poles.Length;

    public bool Energized { get; private set; }

    public override IEnumerable<(Terminal, Terminal)> Connections() =>
        poles.Select(pole => Energized ? (pole.Com, pole.No) : (pole.Com, pole.Nc));

    public override bool Update(Station station)
    {
        bool energized = Potential.Plus24 == station.PotentialOf(A1) && Potential.Zero == station.PotentialOf(A2);
        bool changed = energized != Energized;
        Energized = energized;
        return changed;
    }
}

/// <summary>
/// A controller's discrete input terminals (0 to n-1). The inputs are sinking: an input is on when its terminal is at
/// +24 V (the input common is taken to be at 0 V).
/// </summary>
public sealed class InputTerminals : Part
{
    private readonly Terminal[] points;

    public InputTerminals(string id, string label, DiscreteModule module)
        : base(id, label)
    {
        Module = module;
        points = Enumerable.Range(0, module.FieldInputs.Length).Select(i => AddTerminal(i.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray();
    }

    public DiscreteModule Module { get; }

    public Terminal Point(int index) => points[index];

    public override bool Update(Station station)
    {
        for (int i = 0; i < points.Length; ++i)
        {
            Module.FieldInputs[i] = Potential.Plus24 == station.PotentialOf(points[i]);
        }
        return false;
    }
}

/// <summary>
/// A controller's discrete output terminals (0 to n-1). The outputs are sourcing: an output that is on puts +24 V on
/// its terminal; one that is off leaves it floating.
/// </summary>
public sealed class OutputTerminals : Part
{
    private readonly Terminal[] points;
    private readonly bool[] last;

    public OutputTerminals(string id, string label, DiscreteModule module)
        : base(id, label)
    {
        Module = module;
        points = Enumerable.Range(0, module.FieldOutputs.Length).Select(i => AddTerminal(i.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        last = new bool[points.Length];
    }

    public DiscreteModule Module { get; }

    public Terminal Point(int index) => points[index];

    public override IEnumerable<(Terminal, Potential)> Sources()
    {
        for (int i = 0; i < points.Length; ++i)
        {
            if (Module.FieldOutputs[i])
            {
                yield return (points[i], Potential.Plus24);
            }
        }
    }

    /// <summary>Asks for another solve when an output has changed since the last one.</summary>
    public override bool Update(Station station)
    {
        bool changed = false;
        for (int i = 0; i < points.Length; ++i)
        {
            changed |= last[i] != Module.FieldOutputs[i];
            last[i] = Module.FieldOutputs[i];
        }
        return changed;
    }
}

/// <summary>A banana jack panel: jacks wired to other parts, with nothing inside (the 3205-00's numbered jacks).</summary>
public sealed class JackStrip : Part
{
    public JackStrip(string id, string label, IEnumerable<(string Name, JackColor Color)> jacks)
        : base(id, label)
    {
        foreach (var (name, color) in jacks)
        {
            AddTerminal(name, color);
        }
    }
}

/// <summary>
/// A part drawn on the station whose electrical behavior is not simulated yet (the operator panel and the motor),
/// with switches and knobs the user can still turn.
/// </summary>
public class Fixture : Part
{
    public Fixture(string id, string label)
        : base(id, label)
    {
    }

    /// <summary>The fixture's on/off switch.</summary>
    public bool On { get; set; }

    /// <summary>A knob's position, 0 to 1.</summary>
    public double Knob { get; set; }

    /// <summary>Turns the knob by notches of the mouse's wheel.</summary>
    public virtual void Turn(int notches) => Knob = Math.Clamp(Knob + 0.05 * notches, 0, 1);
}

/// <summary>
/// The analog panel: its Analog In knob sets the voltage at an analog input channel, 0 to 10 V across the knob's turn,
/// and its 0 to 10 V meter shows the voltage of an analog output channel. Which channels they are wired to is a
/// placeholder (GAPS.md). Its On/Off rocker is the station's power switch, as a trace at a lab station showed: off, the
/// 24 V supply and the controller have no power.
/// </summary>
public sealed class AnalogPanel : Fixture
{
    /// <summary>The knob's voltage with the knob turned fully clockwise.</summary>
    public const double FullScale = 10;

    private readonly Controller controller;
    private readonly Supply24 supply;

    public AnalogPanel(string id, string label, Controller controller, Supply24 supply, AnalogInputModule input,
        int inputChannel, AnalogOutputModule output, int outputChannel)
        : base(id, label)
    {
        this.controller = controller;
        this.supply = supply;
        On = true;
        Input = input;
        InputChannel = inputChannel;
        Output = output;
        OutputChannel = outputChannel;
    }

    public AnalogInputModule Input { get; }

    public int InputChannel { get; }

    public AnalogOutputModule Output { get; }

    public int OutputChannel { get; }

    /// <summary>The voltage the knob puts on its input channel.</summary>
    public double KnobVolts => On ? Knob * FullScale : 0;

    /// <summary>The voltage the meter reads.</summary>
    public double MeterVolts => Output.FieldVolts[OutputChannel];

    public override bool Update(Station station)
    {
        Input.FieldVolts[InputChannel] = KnobVolts;
        bool changed = supply.On != On;
        supply.On = On;
        if (On)
        {
            controller.PowerOn();
        }
        else
        {
            controller.PowerOff();
        }
        return changed;
    }
}
