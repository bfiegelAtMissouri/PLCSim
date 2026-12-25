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
    public Voltmeter(string id, string label, bool hasNeedle = false)
        : base(id, label)
    {
        HasNeedle = hasNeedle;
        Plus = AddTerminal("+", JackColor.Red);
        Minus = AddTerminal("-", JackColor.Black);
    }

    /// <summary>Whether it is a panel meter with a needle and a scale of 0 to 10 V, not one with digits.</summary>
    public bool HasNeedle { get; }

    public Terminal Plus { get; }

    public Terminal Minus { get; }

    /// <summary>The reading, or null when a jack is connected to nothing.</summary>
    public double? Reading { get; private set; }

    public override bool Update(Station station)
    {
        // Of a signal that switches fast, a meter shows the average.
        Reading = (station.PulsesAt(Plus) is { } train ? 24 * train.Width : station.VoltsAt(Plus)) - station.VoltsAt(Minus);
        return false;
    }
}

/// <summary>A kind of part a student can add to a station.</summary>
/// <param name="Key">The name a saved project uses.</param>
/// <param name="Group">The menu it is in, or empty for a place of its own.</param>
/// <param name="Name">The name in the menu.</param>
/// <param name="Prefix">What the names of such parts start with (PB1, PB2).</param>
/// <param name="Create">Makes one with a name.</param>
/// <param name="Width">The width it takes in the drawing.</param>
/// <param name="Height">The height it takes in the drawing.</param>
public sealed record PartKind(string Key, string Group, string Name, string Prefix, Func<string, Part> Create, double Width = 92, double Height = 106)
{
    /// <summary>The name a new one gets, when that is not the first free number.</summary>
    internal Func<Station, string?>? NextName { get; init; }

    /// <summary>Why one cannot be added to a station, or null when it can.</summary>
    public Func<Station, string?> WhyNot { get; internal init; } = _ => null;

    /// <summary>Whether it is a controller, with a program that is given when it is added.</summary>
    public bool IsController => ReferenceEquals(this, Micro820) || ReferenceEquals(this, Micro820Transistor);

    private const string Switches = "Buttons and switches", Lights = "Lights and buzzer", Meters = "Knob, meters, and digits", Relays = "Relays and terminals",
        Sensors = "Sensors", Motion = "Encoders, stepper, and servo", Machines = "Motors and machines", Modules = "Lab station modules",
        Counters = "Counter modules";

    /// <summary>A Micro820 controller. It has a program of its own, given when it is added.</summary>
    public static readonly PartKind Micro820 = new("Micro820", "", "Micro820 controller...", "PLC", id => new Micro820Terminals(id), 520, 190);

    /// <summary>The Micro820 with transistor outputs, one of which can switch at up to 5 kHz.</summary>
    public static readonly PartKind Micro820Transistor = new("Micro820QBB", "", "Micro820, transistor outputs...", "PLC",
        id => new Micro820Terminals(id, ControllerModel.Micro820Transistor), 520, 190);

    /// <summary>The kind of part that has a model of controller.</summary>
    public static PartKind For(ControllerModel model) => ReferenceEquals(ControllerModel.Micro820Transistor, model) ? Micro820Transistor : Micro820;

    /// <summary>The parts, in the order of the menu.</summary>
    public static IReadOnlyList<PartKind> All { get; } =
    [
        Micro820,
        Micro820Transistor,
        new("ButtonOpen", Switches, "Pushbutton, normally open", "PB", id => new Switch(id, id, SwitchKind.Pushbutton, false, JackColor.Yellow)),
        new("ButtonClosed", Switches, "Pushbutton, normally closed", "PB", id => new Switch(id, id, SwitchKind.Pushbutton, true, JackColor.Yellow)),
        new("EmergencyStop", Switches, "Emergency stop", "ES", id => new Switch(id, id, SwitchKind.EmergencyStop, true, JackColor.Yellow)),
        new("Selector", Switches, "Selector switch", "SS", id => new Switch(id, id, SwitchKind.Selector, false, JackColor.Yellow)),
        new("Selector3", Switches, "Selector switch, three positions", "SS", id => new ThreePositionSwitch(id, id)),
        new("LimitSwitch", Switches, "Limit switch", "LS", id => new ChangeoverSwitch(id, id)),
        LightOf(LightColor.Green),
        LightOf(LightColor.Red),
        LightOf(LightColor.Amber),
        LightOf(LightColor.White),
        LightOf(LightColor.Blue),
        new("StackLight", Lights, "Stack light", "SL", id => new StackLight(id, id), 116, 136),
        new("Buzzer", Lights, "Buzzer", "BZ", id => new Buzzer(id, id)),
        new("Potentiometer", Meters, "Potentiometer (knob)", "POT", id => new Potentiometer(id, id) { Knob = 0.5 }),
        new("Voltmeter", Meters, "Voltmeter", "VM", id => new Voltmeter(id, id)),
        new("PanelMeter", Meters, "Panel meter, 0 to 10 V", "PM", id => new Voltmeter(id, id, hasNeedle: true), 144, 144),
        new("Relay", Relays, "Relay, 24 V coil", "CR", id => new Relay(id, id, 1, JackColor.Red, jackContacts: true)),
        new("Relay2", Relays, "Relay, 24 V coil, two poles", "CR", id => new Relay(id, id, 2, JackColor.Red, jackContacts: true), 164),
        new("Thumbwheel", Meters, "Thumbwheel switch, one digit", "TW", id => new Thumbwheel(id, id), 136, 116),
        new("Digit", Meters, "Digit display", "DD", id => new DigitDisplay(id, id), 170, 126),
        new("Strip", Relays, "Terminal strip", "TS", id => JoinedJacks.Strip(id, 8), 212, 92),
        new("Block", Relays, "Distribution block", "DB", id => JoinedJacks.Block(id, 6), 160, 60),
        new("DelayRelay", Relays, "Time delay relay", "TR", id => new DelayRelay(id, id) { Knob = 0.3 }, 164),
        new("Sensor", Sensors, "Capacitive sensor (any object)", "PX", id => new ProximitySensor(id, id, metalOnly: false), 104),
        new("Inductive", Sensors, "Inductive sensor (metal only)", "PX", id => new ProximitySensor(id, id, metalOnly: true), 104),
        new("Beam", Sensors, "Photoelectric sensor (beam)", "PE", id => new BeamSensor(id, id), 136),
        new("Distance", Sensors, "Distance sensor, 0 to 10 V", "DS", id => new DistanceSensor(id, id) { Knob = 0.5 }, 170, 116),
        new("Encoder", Motion, "Encoder with handwheel", "EN", id => new HandEncoder(id, id), 180, 130),
        new("EncoderMotor", Motion, "Motor with encoder", "ME", id => new EncoderMotor(id, id), 220, 126),
        new("FastEncoderMotor", Motion, "Motor with fast encoder", "ME", id => new EncoderMotor(id, id, isFast: true), 220, 126),
        new("Stepper", Motion, "Stepper motor with slide", "SM", id => new StepperSlide(id, id), 290, 130),
        new("Servo", Motion, "Servo motor with arm", "SV", id => new ServoArm(id, id) { Knob = 0.5 }, 230, 146),
        new("Motor", Machines, "Motor, 24 V", "M", id => new DcMotor(id, id), 92, 126),
        new("MotorDrive", Machines, "Motor with speed control", "MD", id => new MotorDrive(id, id) { Knob = 0.5 }, 210, 146),
        new("MotorStarter", Machines, "Motor starter with overload", "MS", id => new MotorStarter(id, id), 190, 126),
        new("Cylinder", Machines, "Air cylinder, spring return", "CY", id => new AirCylinder(id, id, hasTwoSolenoids: false), 220, 116),
        new("Cylinder2", Machines, "Air cylinder, two solenoids", "CY", id => new AirCylinder(id, id, hasTwoSolenoids: true), 220, 116),
        new("Heater", Machines, "Heater, fan, and temperature", "HT", id => new HeaterBlock(id, id), 190, 136),
        new("Tank", Machines, "Tank with valves", "TK", id => new Tank(id, id), 250, 186),
        new("Conveyor", Machines, "Sorting conveyor", "CV", id => new Conveyor(id, id), 440, 190),
        new("ButtonsAndLights", Modules, "Pushbuttons and lights", "BL", DeviceModule.ButtonsAndLights, 200, 260),
        new("SwitchBox", Modules, "Switch and light box", "BX", DeviceModule.SwitchAndLightBox, 370, 196),
        new("RelayPanel", Modules, "DC relay panel", "RP", DeviceModule.RelayPanel, 170, 226),
        new("Counter1734", Counters, "1734-IK, for the CompactLogix", CounterTerminals.Prefix, id => new CounterTerminals(id), 190, 176)
            { NextName = CounterTerminals.NextName, WhyNot = CounterTerminals.WhyNot },
        new("CounterPlugIn", Counters, "2080-MOT-HSC plug-in, for a Micro820", "PLC", id => new HighSpeedCounterTerminals(id), 220, 136)
            { NextName = HighSpeedCounterTerminals.NextName, WhyNot = HighSpeedCounterTerminals.WhyNot },
    ];

    private static PartKind LightOf(LightColor color) =>
        new($"Light{color}", Lights, $"Light, {color.ToString().ToLowerInvariant()}", "LT", id => new Light(id, id, color, JackColor.Red, JackColor.Black));
}

/// <summary>A part a student added, and where it stands in the drawing.</summary>
public sealed class AddedPart(PartKind kind, Part part, double x, double y)
{
    public PartKind Kind { get; } = kind;

    public Part Part { get; } = part;

    public double X { get; set; } = x;

    public double Y { get; set; } = y;
}
