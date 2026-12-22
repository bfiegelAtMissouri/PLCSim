// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Micro800;

namespace PLCSim.Core.Station;

/// <summary>
/// The terminals of a Micro820 2080-LC20-20QWB, as they are printed on it, with the wiring rules of 2080-UM005. The
/// controller has power when +DC24 is at +24 V and -DC24 at 0 V. Inputs 0 to 3 are measured against -DC24, so they turn on
/// only at +24 V (sinking). Inputs 4 to 11 share COM0 and work either way round. Each output is a relay contact from its
/// common (CM0 to CM3), which supplies nothing itself. +DC10 supplies 10 V for the analog inputs.
/// </summary>
public sealed class Micro820Terminals : Part
{
    /// <summary>The input terminal block, left to right.</summary>
    public static readonly string[] InputBlock =
        ["+DC10", "-DC24", "I-00", "I-01", "I-02", "I-03", "COM0", "I-04", "I-05", "I-06", "I-07", "I-08", "I-09", "I-10", "I-11", "NU"];

    /// <summary>The power and output terminal block, left to right.</summary>
    public static readonly string[] OutputBlock =
        ["+DC24", "-DC24(2)", "-DC24(3)", "VO-0", "NU(2)", "CM0", "O-00", "CM1", "O-01", "CM2", "O-02", "O-03", "CM3", "O-04", "O-05", "O-06"];

    /// <summary>The common of each output.</summary>
    private static readonly string[] Commons = ["CM0", "CM1", "CM2", "CM2", "CM3", "CM3", "CM3"];

    private readonly bool[] last = new bool[Micro820Io.OutputCount];
    private double lastVolts;
    private bool started;
    private Micro820Io io;

    /// <summary>A Micro820 with an empty program.</summary>
    public Micro820Terminals(string id)
        : base(id, id)
    {
        Controller = MicroProjects.Create(id);
        io = Controller.Micro820!;
        foreach (string name in InputBlock.Concat(OutputBlock))
        {
            AddTerminal(name, JackColor.Screw);
        }
    }

    /// <summary>The controller behind the terminals, which holds its program and variables.</summary>
    public Controller Controller { get; private set; }

    public Micro820Io Io => io;

    /// <summary>Puts another program in the controller, in place of the one it has, as a download does. The wires stay.</summary>
    public void Load(Controller program)
    {
        io = program.Micro820 ?? throw new ArgumentException($"The program is for a {program.Model.Catalog}, not for a Micro820.");
        Controller = program;
        program.Name = Id;
        started = false;
    }

    public override IEnumerable<(Terminal, Terminal)> Connections()
    {
        yield return (Terminal("-DC24"), Terminal("-DC24(2)"));
        yield return (Terminal("-DC24"), Terminal("-DC24(3)"));
        for (int i = 0; i < Commons.Length; ++i)
        {
            if (io.FieldOutputs[i])
            {
                yield return (Terminal(Commons[i]), Terminal($"O-0{i}"));
            }
        }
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
