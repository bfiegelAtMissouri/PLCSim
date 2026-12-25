// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core.Station;

/// <summary>
/// A device that needs 24 V between its 24V and 0V jacks. Its inputs work at +24 V, and its sensors put +24 V on their
/// jacks, as sensors with PNP outputs do. Without power it does nothing. The sizes, speeds, and connections of these
/// devices are PLCSim's (GAPS.md).
/// </summary>
public abstract class PoweredPart : Fixture
{
    private List<string> outputs = [];
    private double? volts;

    protected PoweredPart(string id, string label, params (string Name, JackColor Color)[] jacks)
        : base(id, label)
    {
        foreach (var (name, color) in new[] { ("24V", JackColor.Red), ("0V", JackColor.Black) }.Concat(jacks))
        {
            AddTerminal(name, color);
        }
    }

    public bool HasPower { get; private set; }

    /// <summary>The names of the output jacks that are on now.</summary>
    protected virtual IEnumerable<string> OutputsOn => [];

    /// <summary>The device's analog output, 0 to 10 V, or null when it has none.</summary>
    protected virtual (string Jack, double Volts)? AnalogOutput => null;

    /// <summary>Reads the inputs. While the device has no power, every input is off.</summary>
    protected virtual void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts)
    {
    }

    public override IEnumerable<(Terminal, Potential)> Sources() => outputs.Select(name => (Terminal(name), Potential.Plus24));

    public override IEnumerable<(Terminal, double)> Voltages() => volts is { } v && AnalogOutput is { } output ? [(Terminal(output.Jack), v)] : [];

    public override bool Update(Station station)
    {
        HasPower = Potential.Plus24 == station.PotentialOf(Terminal("24V")) && Potential.Zero == station.PotentialOf(Terminal("0V"));
        ReadInputs(name => HasPower && Potential.Plus24 == station.PotentialOf(Terminal(name)), name => HasPower ? station.VoltsAt(Terminal(name)) : null);
        List<string> outputsNow = HasPower ? [.. OutputsOn] : [];
        double? voltsNow = HasPower ? AnalogOutput?.Volts : null;
        bool changed = voltsNow != volts || !outputsNow.SequenceEqual(outputs);
        outputs = outputsNow;
        volts = voltsNow;
        return changed;
    }
}

/// <summary>A sensor with three wires: OUT is on while something stands in front of it.</summary>
public sealed class ProximitySensor(string id, string label) : PoweredPart(id, label, ("OUT", JackColor.Blue))
{
    /// <summary>Whether something stands in front of the sensor.</summary>
    public bool HasTarget { get; set; }

    public bool Senses => HasPower && HasTarget;

    protected override IEnumerable<string> OutputsOn => HasTarget ? ["OUT"] : [];
}

/// <summary>A 24 V DC motor with two jacks: it turns forward with +24 V on M+ and 0 V on M-, and in reverse the other way
/// round.</summary>
public sealed class DcMotor : Part
{
    public const double DegreesPerSecond = 360;

    public DcMotor(string id, string label)
        : base(id, label)
    {
        AddTerminal("M+", JackColor.Red);
        AddTerminal("M-", JackColor.Black);
    }

    /// <summary>1 forward, -1 in reverse, 0 while it stands.</summary>
    public int Direction { get; private set; }

    /// <summary>The shaft's angle in degrees.</summary>
    public double Angle { get; private set; }

    public override void Advance(double seconds) => Angle = (Angle + Direction * DegreesPerSecond * seconds) % 360;

    public override bool Update(Station station)
    {
        Direction = (station.PotentialOf(Terminal("M+")), station.PotentialOf(Terminal("M-"))) switch
        {
            (Potential.Plus24, Potential.Zero) => 1,
            (Potential.Zero, Potential.Plus24) => -1,
            _ => 0,
        };
        return false;
    }
}

/// <summary>
/// A motor with a speed controller. FWD or REV runs it (both together stop it). SPD sets the speed, 0 to 10 V for 0 to 100%;
/// with nothing on SPD, the knob sets it. TACH gives the speed as 0 to 10 V, in either direction. The motor takes time to
/// change speed, and turns slower with a load, so that a PID loop has something to correct.
/// </summary>
public sealed class MotorDrive(string id, string label) : PoweredPart(id, label, ("FWD", JackColor.Yellow), ("REV", JackColor.Yellow),
    ("SPD", JackColor.Yellow), ("TACH", JackColor.Blue))
{
    /// <summary>The time constant of a change in speed, in seconds.</summary>
    public const double TimeConstant = 0.6;

    /// <summary>The share of its speed the motor keeps with the load on.</summary>
    public const double SpeedWithLoad = 0.7;

    private double target;

    /// <summary>Whether the load is on the shaft.</summary>
    public bool Loaded { get; set; }

    /// <summary>The speed, -1 to 1, negative in reverse.</summary>
    public double Speed { get; private set; }

    public double Angle { get; private set; }

    protected override (string, double)? AnalogOutput => ("TACH", 10 * Math.Abs(Speed));

    protected override void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts) =>
        target = ((isOn("FWD") ? 1 : 0) - (isOn("REV") ? 1 : 0)) * Math.Clamp((volts("SPD") ?? 10 * Knob) / 10, 0, 1) * (Loaded ? SpeedWithLoad : 1);

    public override void Advance(double seconds)
    {
        Speed += (target - Speed) * (1 - Math.Exp(-seconds / TimeConstant));
        if (0 == target && Math.Abs(Speed) < 0.002)
        {
            Speed = 0;
        }
        Angle = (Angle + Speed * 540 * seconds) % 360;
    }
}

/// <summary>An air cylinder with a spring return and its solenoid valve: the rod moves out while SOL is on and back while it is
/// off. RET is on with the rod all the way in, EXT with it all the way out.</summary>
public sealed class AirCylinder(string id, string label) : PoweredPart(id, label, ("SOL", JackColor.Yellow), ("RET", JackColor.Blue), ("EXT", JackColor.Blue))
{
    /// <summary>The time of a stroke.</summary>
    public const double StrokeSeconds = 0.8;

    /// <summary>How far out the rod is, 0 to 1.</summary>
    public double Position { get; private set; }

    /// <summary>Whether the solenoid is on.</summary>
    public bool Extending { get; private set; }

    protected override IEnumerable<string> OutputsOn => Position <= 0 ? ["RET"] : Position >= 1 ? ["EXT"] : [];

    protected override void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts) => Extending = isOn("SOL");

    public override void Advance(double seconds) => Position = Math.Clamp(Position + (Extending ? 1 : -1) * seconds / StrokeSeconds, 0, 1);
}

/// <summary>
/// A tank with a fill valve and a drain valve, open while FILL and DRAIN are on. LOW and HIGH are on while the water covers
/// their sensors, and LVL gives the level as 0 to 10 V.
/// </summary>
public sealed class Tank(string id, string label) : PoweredPart(id, label, ("FILL", JackColor.Yellow), ("DRAIN", JackColor.Yellow),
    ("LOW", JackColor.Blue), ("HIGH", JackColor.Blue), ("LVL", JackColor.Blue))
{
    public const double LowAt = 0.15, HighAt = 0.85;

    /// <summary>The time to fill the tank, and the time to empty it.</summary>
    public const double FillSeconds = 10, DrainSeconds = 14;

    /// <summary>The level, 0 to 1. It stays at 1 when the tank runs over.</summary>
    public double Level { get; private set; }

    public bool Filling { get; private set; }

    public bool Draining { get; private set; }

    public bool RunsOver => Filling && !Draining && Level >= 1;

    protected override IEnumerable<string> OutputsOn
    {
        get
        {
            if (Level >= LowAt)
            {
                yield return "LOW";
            }
            if (Level >= HighAt)
            {
                yield return "HIGH";
            }
        }
    }

    protected override (string, double)? AnalogOutput => ("LVL", 10 * Level);

    protected override void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts) => (Filling, Draining) = (isOn("FILL"), isOn("DRAIN"));

    public override void Advance(double seconds) =>
        Level = Math.Clamp(Level + (Filling ? seconds / FillSeconds : 0) - (Draining ? seconds / DrainSeconds : 0), 0, 1);
}
