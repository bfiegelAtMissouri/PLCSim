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

/// <summary>What stands in front of a proximity sensor.</summary>
public enum SensorTarget
{
    None,
    Metal,
    Plastic,
}

/// <summary>A proximity sensor with three wires: OUT is on while it senses the object in front of it. An inductive sensor senses
/// metal only, a capacitive one any object.</summary>
public sealed class ProximitySensor(string id, string label, bool metalOnly) : PoweredPart(id, label, ("OUT", JackColor.Blue))
{
    public bool MetalOnly { get; } = metalOnly;

    public SensorTarget Target { get; set; }

    /// <summary>Puts the next object in front of the sensor: metal, plastic, and then none.</summary>
    public void ChangeTarget() => Target = (SensorTarget)(((int)Target + 1) % 3);

    public bool Senses => HasPower && (SensorTarget.Metal == Target || (!MetalOnly && SensorTarget.Plastic == Target));

    protected override IEnumerable<string> OutputsOn => Senses ? ["OUT"] : [];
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
    public int Direction => Math.Sign(Speed);

    /// <summary>The speed as a share of full speed, negative in reverse. An output that switches fast sets it by the share of
    /// the time it is on.</summary>
    public double Speed { get; private set; }

    /// <summary>The shaft's angle in degrees.</summary>
    public double Angle { get; private set; }

    public override void Advance(double seconds) => Angle = (Angle + Speed * DegreesPerSecond * seconds) % 360;

    public override bool Update(Station station)
    {
        Speed = DriveOf(station, Terminal("M+"), Terminal("M-"));
        return false;
    }

    /// <summary>How hard two jacks drive a motor, -1 to 1, negative in reverse.</summary>
    internal static double DriveOf(Station station, Terminal plus, Terminal minus) =>
        null != station.PulsesAt(plus) && Potential.Zero == station.PotentialOf(minus) ? station.ShareOn(plus)
            : null != station.PulsesAt(minus) && Potential.Zero == station.PotentialOf(plus) ? -station.ShareOn(minus)
            : DirectionOf(station.PotentialOf(plus), station.PotentialOf(minus));

    /// <summary>The way a motor turns with these potentials on its two jacks.</summary>
    internal static int DirectionOf(Potential plus, Potential minus) => (plus, minus) switch
    {
        (Potential.Plus24, Potential.Zero) => 1,
        (Potential.Zero, Potential.Plus24) => -1,
        _ => 0,
    };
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

/// <summary>
/// An air cylinder and its solenoid valve. RET is on with the rod all the way in, EXT with it all the way out. With one
/// solenoid, the rod moves out while SOL is on, and a spring moves it back. With two, a pulse on OUT sends the rod out and one
/// on BACK sends it back; the valve stays where it was last sent, also without power.
/// </summary>
public sealed class AirCylinder(string id, string label, bool hasTwoSolenoids) : PoweredPart(id, label,
    [.. hasTwoSolenoids ? [("OUT", JackColor.Yellow), ("BACK", JackColor.Yellow)] : new[] { ("SOL", JackColor.Yellow) }, ("RET", JackColor.Blue), ("EXT", JackColor.Blue)])
{
    /// <summary>The time of a stroke.</summary>
    public const double StrokeSeconds = 0.8;

    /// <summary>How far out the rod is, 0 to 1.</summary>
    public double Position { get; private set; }

    /// <summary>Whether the valve sends the rod out.</summary>
    public bool Extending { get; private set; }

    protected override IEnumerable<string> OutputsOn => Position <= 0 ? ["RET"] : Position >= 1 ? ["EXT"] : [];

    protected override void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts)
    {
        if (!hasTwoSolenoids)
        {
            Extending = isOn("SOL");
        }
        else if (isOn("OUT") != isOn("BACK"))
        {
            Extending = isOn("OUT");
        }
    }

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

/// <summary>A photoelectric sensor with a beam an object can block. LIGHT is on while the beam arrives, and DARK while it is
/// blocked.</summary>
public sealed class BeamSensor(string id, string label) : PoweredPart(id, label, ("LIGHT", JackColor.Blue), ("DARK", JackColor.Blue))
{
    public bool Blocked { get; set; }

    protected override IEnumerable<string> OutputsOn => [Blocked ? "DARK" : "LIGHT"];
}

/// <summary>A distance sensor: DIST gives 0 to 10 V for an object 0 to 100 cm away. The knob moves the object.</summary>
public sealed class DistanceSensor(string id, string label) : PoweredPart(id, label, ("DIST", JackColor.Blue))
{
    public double Centimeters => 100 * Knob;

    protected override (string, double)? AnalogOutput => ("DIST", 10 * Knob);
}

/// <summary>A heater with a fan and a temperature sensor: HEAT warms the block, FAN cools it, and TEMP gives 0 to 10 V for 0 to
/// 100 degrees Celsius. It warms and cools slowly, for temperature control.</summary>
public sealed class HeaterBlock(string id, string label) : PoweredPart(id, label, ("HEAT", JackColor.Yellow), ("FAN", JackColor.Yellow), ("TEMP", JackColor.Blue))
{
    /// <summary>The room's temperature.</summary>
    public const double Room = 22;

    /// <summary>The block's temperature in degrees Celsius.</summary>
    public double Celsius { get; private set; } = Room;

    public bool Heating => heat > 0;

    /// <summary>The share of the time HEAT is on, 0 to 1, for an output that switches fast.</summary>
    private double heat;

    public bool FanOn { get; private set; }

    /// <summary>The angle of the fan in degrees.</summary>
    public double FanAngle { get; private set; }

    protected override (string, double)? AnalogOutput => ("TEMP", Celsius / 10);

    protected override void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts) => FanOn = isOn("FAN");

    public override bool Update(Station station)
    {
        bool changed = base.Update(station);
        heat = HasPower ? station.ShareOn(Terminal("HEAT")) : 0;
        return changed;
    }

    public override void Advance(double seconds)
    {
        double settles = Room + heat * (FanOn ? 25 : 70);
        Celsius += (settles - Celsius) * (1 - Math.Exp(-seconds / (FanOn ? 8 : 20)));
        FanAngle = (FanAngle + (FanOn ? 500 * seconds : 0)) % 360;
    }
}

/// <summary>A display of one digit: 1, 2, 4, and 8 add up to it (binary-coded decimal). Above 9 it is dark.</summary>
public sealed class DigitDisplay(string id, string label) : PoweredPart(id, label, ("8", JackColor.Yellow), ("4", JackColor.Yellow), ("2", JackColor.Yellow), ("1", JackColor.Yellow))
{
    private int sum;

    /// <summary>The digit shown, or null while the display is dark.</summary>
    public int? Digit => HasPower && sum <= 9 ? sum : null;

    protected override void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts) =>
        sum = (isOn("8") ? 8 : 0) + (isOn("4") ? 4 : 0) + (isOn("2") ? 2 : 0) + (isOn("1") ? 1 : 0);
}
