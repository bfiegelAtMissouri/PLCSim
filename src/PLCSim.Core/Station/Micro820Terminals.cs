// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.IO;
using PLCSim.Core.Micro800;

namespace PLCSim.Core.Station;

/// <summary>
/// The terminals of a Micro820 with 20 points, as they are printed on it, with the wiring rules of 2080-UM005. The
/// controller has power when +DC24 is at +24 V and -DC24 at 0 V. Inputs 0 to 3 are measured against -DC24, so they turn on
/// only at +24 V (sinking). Inputs 4 to 11 share COM0 and work either way round. Each output of a 2080-LC20-20QWB is a relay
/// contact from its common (CM0 to CM3), which supplies nothing itself. Those of a 2080-LC20-20QBB are transistors in two
/// groups, each of which needs +24 V and 0 V on its own +CM and -CM, and then puts +24 V on an output that is on. +DC10 supplies 10 V for the analog inputs.
/// </summary>
public sealed class Micro820Terminals : Part
{
    /// <summary>The input terminal block, left to right.</summary>
    public static readonly string[] InputBlock =
        ["+DC10", "-DC24", "I-00", "I-01", "I-02", "I-03", "COM0", "I-04", "I-05", "I-06", "I-07", "I-08", "I-09", "I-10", "I-11", "NU"];

    /// <summary>The power and output terminal block of a 2080-LC20-20QBB, left to right (2080-UM005, figure 27).</summary>
    private static readonly string[] TransistorBlock =
        ["+DC24", "-DC24(2)", "-DC24(3)", "VO-0", "NU(2)", "+CM0", "O-00", "O-01", "O-02", "O-03", "-CM0", "+CM1", "O-04", "O-05", "O-06", "-CM1"];

    /// <summary>The power and output terminal block of a 2080-LC20-20QWB, left to right.</summary>
    private static readonly string[] RelayBlock =
        ["+DC24", "-DC24(2)", "-DC24(3)", "VO-0", "NU(2)", "CM0", "O-00", "CM1", "O-01", "CM2", "O-02", "O-03", "CM3", "O-04", "O-05", "O-06"];

    /// <summary>The common of each output.</summary>
    private static readonly string[] Commons = ["CM0", "CM1", "CM2", "CM2", "CM3", "CM3", "CM3"];

    private readonly bool[] last = new bool[Micro820Io.OutputCount];
    private double lastVolts;
    private (int, double)? lastPulsing;
    private bool started;
    private Micro820Io io;
    private readonly bool[] groupHasPower = new bool[2];
    private double pulseFrom;
    private double pulseTo;

    /// <summary>A Micro820 with an empty program.</summary>
    public Micro820Terminals(string id, ControllerModel? model = null)
        : base(id, id)
    {
        Model = model ?? ControllerModel.Micro820;
        Controller = MicroProjects.Create(id);
        Controller.ChangeModel(Model);
        io = Controller.Micro820!;
        foreach (string name in InputBlock.Concat(OutputBlock))
        {
            AddTerminal(name, JackColor.Screw);
        }
    }

    /// <summary>Its catalog number.</summary>
    public ControllerModel Model { get; }

    public bool HasTransistors => ReferenceEquals(ControllerModel.Micro820Transistor, Model);

    /// <summary>The power and output terminal block, left to right.</summary>
    public string[] OutputBlock => HasTransistors ? TransistorBlock : RelayBlock;

    /// <summary>The controller behind the terminals, which holds its program and variables.</summary>
    public Controller Controller { get; private set; }

    public Micro820Io Io => io;

    /// <summary>Puts another program in the controller, in place of the one it has, as a download does. The wires stay. A program
    /// for the other Micro820 becomes one for this.</summary>
    public void Load(Controller program)
    {
        io = program.Micro820 ?? throw new ArgumentException($"The program is for a {program.Model.Catalog}, not for a Micro820.");
        Controller = program;
        program.ChangeModel(Model);
        program.Name = Id;
        started = false;
    }

    public override IEnumerable<(Terminal, Terminal)> Connections()
    {
        yield return (Terminal("-DC24"), Terminal("-DC24(2)"));
        yield return (Terminal("-DC24"), Terminal("-DC24(3)"));
        for (int i = 0; !HasTransistors && i < Commons.Length; ++i)
        {
            if (io.FieldOutputs[i])
            {
                yield return (Terminal(Commons[i]), Terminal($"O-0{i}"));
            }
        }
    }

    /// <summary>The group of a transistor output: 0 for outputs 0 to 3, and 1 for 4 to 6.</summary>
    private static int GroupOf(int output) => output < 4 ? 0 : 1;

    public override IEnumerable<(Terminal, Potential)> Sources()
    {
        for (int i = 0; HasTransistors && i < io.FieldOutputs.Length; ++i)
        {
            bool on = Micro820Io.PulseOutput == i && null != io.Pulsing ? Train.IsOnAt(pulseTo) : io.FieldOutputs[i];
            if (on && groupHasPower[GroupOf(i)])
            {
                yield return (Terminal($"O-0{i}"), Potential.Plus24);
            }
        }
    }

    private PulseTrain Train => new(pulseFrom, pulseTo, 0, io.Pulsing?.Share ?? 0);

    public override bool HasPulses => null != io.Pulsing;

    public override IEnumerable<(Terminal, PulseTrain)> Pulses() =>
        HasTransistors && null != io.Pulsing && groupHasPower[1] ? [(Terminal("O-06"), Train)] : [];

    public override void Advance(double seconds)
    {
        pulseFrom = pulseTo - Math.Floor(pulseTo);
        pulseTo = pulseFrom + (io.Pulsing?.Hertz ?? 0) * seconds;
    }

    public override IEnumerable<(Terminal, double)> Voltages() =>
        Controller.IsPowered ? [(Terminal("+DC10"), Micro820Io.FullScaleVolts), (Terminal("VO-0"), io.OutputVolts)] : [];

    public override bool Update(Station station)
    {
        Potential At(string name) => station.PotentialOf(Terminal(name));
        bool grounded = Potential.Zero == At("-DC24");
        bool power = grounded && Potential.Plus24 == At("+DC24");
        bool changed = power != Controller.IsPowered;
        if (!started)
        {
            // The bench has just been set up: a controller with no power yet has not lost any.
            started = true;
            Controller.StartWithPower(power);
        }
        else if (power)
        {
            Controller.PowerOn();
        }
        else
        {
            Controller.PowerOff();
        }
        var common = At("COM0");
        for (int i = 0; i < Micro820Io.InputCount; ++i)
        {
            var here = At($"I-{i:00}");
            io.FieldInputs[i] = i < Micro820Io.AnalogInputCount ? grounded && Potential.Plus24 == here
                : (Potential.Plus24 == here && Potential.Zero == common) || (Potential.Zero == here && Potential.Plus24 == common);
            if (i < Micro820Io.AnalogInputCount)
            {
                io.FieldVolts[i] = grounded ? station.VoltsAt(Terminal($"I-{i:00}")) ?? 0 : 0;
            }
        }
        for (int group = 0; HasTransistors && group < groupHasPower.Length; ++group)
        {
            bool now = Potential.Plus24 == At($"+CM{group}") && Potential.Zero == At($"-CM{group}");
            changed |= now != groupHasPower[group];
            groupHasPower[group] = now;
        }
        changed |= lastPulsing != io.Pulsing;
        lastPulsing = io.Pulsing;
        for (int i = 0; i < last.Length; ++i)
        {
            changed |= last[i] != io.FieldOutputs[i];
            last[i] = io.FieldOutputs[i];
        }
        changed |= lastVolts != io.OutputVolts;
        lastVolts = io.OutputVolts;
        return changed;
    }
}

/// <summary>An empty bench: a 24 V supply, and the parts and controllers a student adds.</summary>
public static class Bench
{
    public static Station Create()
    {
        var station = new Station();
        station.Add(new Supply24("PS", "Supply", JackColor.Red, JackColor.Black));
        return station;
    }
}
