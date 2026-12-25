// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.IO;

namespace PLCSim.Core.Station;

/// <summary>
/// The outputs of an incremental encoder. A and B are each on for half of a cycle, a quarter of a cycle apart: turning forward,
/// A comes on first, and in reverse, B. So a program counts the cycles of A and tells the direction from B. Z is on during one
/// cycle of each turn.
/// </summary>
internal static class Quadrature
{
    /// <summary>The signals of a move from one place to another.</summary>
    public static IEnumerable<(string, PulseTrain)> Trains(double from, double to, int cyclesPerTurn) =>
        [("A", new(from, to, 0, 0.5)), ("B", new(from, to, 0.25, 0.5)), ("Z", new(from / cyclesPerTurn, to / cyclesPerTurn, 0, 1.0 / cyclesPerTurn))];

    /// <summary>The outputs that are on at a place, in cycles from the start.</summary>
    public static IEnumerable<string> OutputsOn(double cycles, int cyclesPerTurn)
    {
        double whole = Math.Floor(cycles);
        int quarter = (int)((cycles - whole) * 4);
        if (quarter < 2)
        {
            yield return "A";
        }
        if (quarter is 1 or 2)
        {
            yield return "B";
        }
        if (0 == ((long)whole % cyclesPerTurn))
        {
            yield return "Z";
        }
    }
}

/// <summary>An incremental encoder with a handwheel. It turns slowly enough for a controller's ordinary inputs to see each
/// cycle.</summary>
public sealed class HandEncoder(string id, string label) : PoweredPart(id, label, ("A", JackColor.Blue), ("B", JackColor.Blue), ("Z", JackColor.Blue))
{
    public const int CyclesPerTurn = 20;

    /// <summary>The speed of the wheel in cycles each second.</summary>
    public const double CyclesPerSecond = 5;

    // At rest the wheel stands where A and B are both off, as the detents of a real one hold it.
    private const double Rest = 0.875;
    private double target = Rest;
    private double from = Rest;

    public override IEnumerable<(Terminal, PulseTrain)> Pulses() =>
        HasPower ? Quadrature.Trains(from, Cycles, CyclesPerTurn).Select(signal => (Terminal(signal.Item1), signal.Item2)) : [];

    /// <summary>Where the wheel is, in cycles.</summary>
    public double Cycles { get; private set; } = Rest;

    /// <summary>The angle of the wheel in degrees.</summary>
    public double Angle => 360 * (Cycles - Rest) / CyclesPerTurn % 360;

    public override bool HasPulses => true;

    protected override IEnumerable<string> OutputsOn => Quadrature.OutputsOn(Cycles, CyclesPerTurn);

    /// <summary>Turns the wheel by a number of cycles, which takes it a while.</summary>
    public override void Turn(int notches) => target = Math.Clamp(target + notches, Cycles - 2 * CyclesPerTurn, Cycles + 2 * CyclesPerTurn);

    public override void Advance(double seconds)
    {
        target = Math.Round(target - Rest) + Rest;
        double by = CyclesPerSecond * seconds;
        from = Cycles;
        Cycles = Math.Abs(target - Cycles) <= by ? target : Cycles + Math.Sign(target - Cycles) * by;
    }
}

/// <summary>
/// A 24 V DC gear motor with an incremental encoder on its shaft. The motor's jacks work as a plain motor's do; the encoder has
/// a supply of its own. The slow one has few enough cycles for ordinary inputs to count. The fast one makes 1000 cycles each
/// second at full speed, for a high-speed counter; it takes time to change speed, and turns slower with a load, so that a
/// program has something to control.
/// </summary>
public sealed class EncoderMotor : PoweredPart
{
    public const int CyclesPerTurn = 8;

    public const double TurnsPerSecond = 1;

    /// <summary>The cycles in a turn of the fast one, and its turns each second at full speed.</summary>
    public const int FastCyclesPerTurn = 250, FastTurnsPerSecond = 4;

    /// <summary>The time constant of a change in the fast one's speed, in seconds.</summary>
    public const double TimeConstant = 0.3;

    /// <summary>The share of its speed the fast one keeps with the load on.</summary>
    public const double SpeedWithLoad = 0.7;

    private double cycles = 0.875;
    private double from = 0.875;
    private double drive;

    public EncoderMotor(string id, string label, bool isFast = false)
        : base(id, label, ("M+", JackColor.Red), ("M-", JackColor.Black), ("A", JackColor.Blue), ("B", JackColor.Blue), ("Z", JackColor.Blue)) => IsFast = isFast;

    public bool IsFast { get; }

    /// <summary>Whether the load is on the shaft of the fast one.</summary>
    public bool Loaded { get; set; }

    /// <summary>1 forward, -1 in reverse, 0 while it stands.</summary>
    public int Direction => Math.Sign(Speed);

    /// <summary>The speed as a share of full speed, negative in reverse.</summary>
    public double Speed { get; private set; }

    /// <summary>The cycles the encoder makes in a second at this speed.</summary>
    public double Hertz => Speed * Turns * Cycles;

    private int Cycles => IsFast ? FastCyclesPerTurn : CyclesPerTurn;

    private double Turns => IsFast ? FastTurnsPerSecond : TurnsPerSecond;

    /// <summary>The angle of the shaft in degrees.</summary>
    public double Angle => 360 * cycles / Cycles % 360;

    public override bool HasPulses => true;

    protected override IEnumerable<string> OutputsOn => Quadrature.OutputsOn(cycles, Cycles);

    public override IEnumerable<(Terminal, PulseTrain)> Pulses() =>
        HasPower ? Quadrature.Trains(from, cycles, Cycles).Select(signal => (Terminal(signal.Item1), signal.Item2)) : [];

    public override void Advance(double seconds)
    {
        if (IsFast)
        {
            double target = drive * (Loaded ? SpeedWithLoad : 1);
            Speed += (target - Speed) * (1 - Math.Exp(-seconds / TimeConstant));
            Speed = 0 == target && Math.Abs(Speed) < 0.002 ? 0 : Speed;
        }
        from = cycles;
        cycles += Hertz * seconds;
    }

    public override bool Update(Station station)
    {
        drive = DcMotor.DriveOf(station, Terminal("M+"), Terminal("M-"));
        Speed = IsFast ? Speed : drive;
        return base.Update(station);
    }
}

/// <summary>
/// A stepper motor with its driver, on a screw that moves a slide. Each time PUL comes on, the motor makes one step, which moves
/// the slide 1 mm: away from home while DIR is on, toward it while DIR is off. HOME is on at the home end and END at the other.
/// A step against an end is lost, as on a real one: the program goes on counting, but the slide does not move.
/// </summary>
public sealed class StepperSlide(string id, string label) : PoweredPart(id, label, ("PUL", JackColor.Yellow), ("DIR", JackColor.Yellow),
    ("HOME", JackColor.Blue), ("END", JackColor.Blue))
{
    /// <summary>The slide's travel, in steps of 1 mm.</summary>
    public const int Travel = 100;

    public const int StepsPerTurn = 20;

    private bool pulse;
    private bool lastPulse;
    private bool awayFromHome;

    /// <summary>The slide's place in steps from home. It does not start at home, so a program must find home first.</summary>
    public int Position { get; private set; } = 25;

    /// <summary>The steps lost against an end.</summary>
    public int LostSteps { get; private set; }

    /// <summary>The angle of the motor's shaft in degrees.</summary>
    public double Angle => 360.0 * Position / StepsPerTurn % 360;

    public override bool HasPulses => true;

    protected override IEnumerable<string> OutputsOn => 0 == Position ? ["HOME"] : Travel == Position ? ["END"] : [];

    protected override void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts) => (pulse, awayFromHome) = (isOn("PUL"), isOn("DIR"));

    public override void Advance(double seconds)
    {
        if (pulse && !lastPulse)
        {
            int next = Position + (awayFromHome ? 1 : -1);
            if (next is < 0 or > Travel)
            {
                ++LostSteps;
            }
            else
            {
                Position = next;
            }
        }
        lastPulse = pulse;
    }
}

/// <summary>
/// A servo motor with its drive, which moves an arm to the angle its command asks for: 0 to 10 V on CMD for 0 to 180 degrees;
/// with nothing on CMD, the knob sets it. It moves only while ENA is on. It speeds up, runs, and slows down to stop at the
/// angle, where INPOS comes on. FB gives the angle the arm is at, as 0 to 10 V.
/// </summary>
public sealed class ServoArm(string id, string label) : PoweredPart(id, label, ("ENA", JackColor.Yellow), ("CMD", JackColor.Yellow),
    ("INPOS", JackColor.Blue), ("FB", JackColor.Blue))
{
    /// <summary>The highest speed in degrees each second, and the change of speed in degrees each second squared.</summary>
    public const double TopSpeed = 180, Acceleration = 600;

    /// <summary>How near the arm must be to the angle asked for to be in position, in degrees.</summary>
    public const double Window = 0.5;

    private double speed;

    public bool Enabled { get; private set; }

    /// <summary>The angle asked for, in degrees.</summary>
    public double Command { get; private set; }

    /// <summary>The arm's angle in degrees, 0 to 180.</summary>
    public double Angle { get; private set; }

    public bool InPosition => Enabled && 0 == speed && Math.Abs(Command - Angle) <= Window;

    protected override IEnumerable<string> OutputsOn => InPosition ? ["INPOS"] : [];

    protected override (string, double)? AnalogOutput => ("FB", Angle / 18);

    protected override void ReadInputs(Func<string, bool> isOn, Func<string, double?> volts)
    {
        Enabled = isOn("ENA");
        Command = 180 * Math.Clamp((volts("CMD") ?? 10 * Knob) / 10, 0, 1);
    }

    public override void Advance(double seconds)
    {
        // Small steps, so that the arm slows down at the same place whatever the time between frames is.
        for (double left = seconds; left > 1e-9; left -= 0.001)
        {
            double step = Math.Min(left, 0.001);
            double away = Command - Angle;
            // Slowing down starts a little early, so that the arm does not go past the angle.
            double wanted = !Enabled ? 0 : Math.Sign(away) * Math.Min(TopSpeed, Math.Sqrt(1.6 * Acceleration * Math.Abs(away)));
            speed += Math.Clamp(wanted - speed, -Acceleration * step, Acceleration * step);
            if (Enabled && Math.Abs(away) <= Math.Max(Math.Abs(speed) * step, 0.02) && Math.Abs(speed) < 10)
            {
                Angle = Command;
                speed = 0;
            }
            else
            {
                Angle = Math.Clamp(Angle + speed * step, 0, 180);
            }
        }
    }
}
